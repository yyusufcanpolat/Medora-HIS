using System.Data;
using System.Globalization;
using Dapper;
using MEDORA.Core.Imaging;
using MEDORA.Data.Infrastructure;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace MEDORA.Data.Services;

public sealed record LabValue(int LabTestId, string Value, int? ExpectedVersion = null);

/// <summary>
/// Laboratuvar (LIS): istem → numune barkodu (Code128) → numune alma → kabul/red → sonuç girişi (cinsiyete göre referans aralığı, H/L/N bayrağı)
/// → uzman onayı. Onaylanmamış sonuç hasta portalında görünmez. Sistem tanı koymaz; bayrak yalnız referans aralığı karşılaştırmasıdır.
/// </summary>
public sealed class LabService : ServiceBase
{
    private readonly PatientService _patients;
    public LabService(Db db, AuditService audit, PatientService patients) : base(db, audit) { _patients = patients; }

    public DataTable Tests(bool activeOnly = true) => Db.Table("SELECT Id, Code, NameTr, NameEn, Category, SampleType, Unit, RefLow, RefHigh, RefLowF, RefHighF, Price FROM dbo.LabTests WHERE (@activeOnly=0 OR IsActive=1) ORDER BY Category, Code", new { activeOnly });

    /// <summary>Değeri referans aralığıyla karşılaştırır: H yüksek, L düşük, N normal; sayısal değilse null.</summary>
    public static string Flag(decimal? value, decimal? low, decimal? high)
    {
        if (value == null) return null;
        if (high.HasValue && value > high) return "H";
        if (low.HasValue && value < low) return "L";
        return "N";
    }

    public static int[] Barcode(string sampleNo) => Code128.Encode(sampleNo);

    /// <summary>İstem: numune tipine göre ayrı tüpler (ayrı istem/barkod) oluşturulur. Ücret tek satır olarak faturaya bağlanır.</summary>
    public List<int> CreateOrder(UserContext ctx, int patientId, int? examId, IReadOnlyCollection<int> testIds, string priority = "Routine")
    {
        Require(ctx, "lab.create", "Patient", patientId);
        if (ctx.StaffId == null) throw new ForbiddenException("lab.create");
        _patients.EnsureClinical(ctx, patientId);
        if (testIds == null || testIds.Count == 0 || testIds.Count > 40) throw new ValidationException("err.validation", "Tests");
        if (priority is not ("Routine" or "Urgent")) throw new ValidationException("err.validation", "Priority");
        var tests = Db.Query<(int Id, string SampleType, decimal Price)>("SELECT Id, SampleType, Price FROM dbo.LabTests WHERE IsActive=1 AND Id IN @ids", new { ids = testIds.Distinct().ToArray() }).ToList();
        if (tests.Count != testIds.Distinct().Count()) throw new ValidationException("err.validation", "Tests");
        if (examId.HasValue && Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Examinations WHERE Id=@examId AND PatientId=@patientId", new { examId, patientId }) == 0) throw new MedoraException("err.wrongPatient");
        return Db.Tx((c, tx) =>
        {
            var ids = new List<int>();
            foreach (var g in tests.GroupBy(t => t.SampleType))
            {
                var no = NextNumber(c, tx, "LabOrders", "SampleNo", "L");
                var id = c.ExecuteScalar<int>(@"INSERT dbo.LabOrders(SampleNo,PatientId,ExamId,OrderedBy,Priority,SampleType) OUTPUT INSERTED.Id VALUES(@no,@patientId,@examId,@StaffId,@priority,@st)",
                    new { no, patientId, examId, ctx.StaffId, priority, st = g.Key }, tx);
                foreach (var t in g)
                    c.Execute(@"INSERT dbo.LabResults(LabOrderId,LabTestId,Unit,RefLow,RefHigh,Version) SELECT @id, Id, Unit, NULL, NULL, 0 FROM dbo.LabTests WHERE Id=@tid", new { id, tid = t.Id }, tx);
                FinanceService.AddCharge(c, tx, patientId, "LAB-GEN", g.Sum(x => x.Price), 1, "LabOrder", id, ctx.UserId, "Laboratuvar: " + no);
                ids.Add(id);
                Audit.Write(ctx, "CreateLabOrder", "LabOrder", id, "Success", null, c, tx);
            }
            return ids;
        });
    }

    /// <summary>Numune etiketi verisi: iş listesiyle aynı yetki ve hasta kapsamı denetimi.</summary>
    public (string SampleNo, string SampleType, DateTime OrderedAt) Label(UserContext ctx, int orderId)
    {
        Require(ctx, "lab.view", "LabOrder", orderId);
        var r = Db.One<(string SampleNo, string SampleType, DateTime OrderedAt, int PatientId)>("SELECT SampleNo, SampleType, OrderedAt, PatientId FROM dbo.LabOrders WHERE Id=@orderId", new { orderId });
        if (r.SampleNo == null) throw new NotFoundException();
        if (!(ctx.RoleCode is "LAB_TECH" or "LAB_SPECIALIST" || Scope.FullClinical(ctx) || Scope.CanAccessClinical(Db, ctx, r.PatientId))) Deny(ctx, "patient-scope", "LabOrder", orderId);
        return (r.SampleNo, r.SampleType, r.OrderedAt);
    }

    public DataTable Worklist(UserContext ctx, string status = null, string search = null, int top = 100000, ListPageRequest pageRequest = null)
    {
        Require(ctx, "lab.view");
        var dp = Scope.With(ctx, new { status, top, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" });
        var scope = ctx.RoleCode is "LAB_TECH" or "LAB_SPECIALIST" || Scope.FullClinical(ctx) ? "1=1" : Scope.ClinicalPredicate(ctx, "p");
        return ListPaging.Read(Db, $@"SELECT TOP (@top) o.Id, o.SampleNo, o.OrderedAt, o.Priority, o.SampleType, o.Status, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName,
 d.FirstName+N' '+d.LastName OrderedByName, ap.FirstName+N' '+ap.LastName ApprovedByName, o.ApprovedAt, (SELECT COUNT(*) FROM dbo.LabResults r WHERE r.LabOrderId=o.Id) TestCount,
 (SELECT COUNT(*) FROM dbo.LabResults r WHERE r.LabOrderId=o.Id AND r.Flag IN ('H','L')) AbnormalCount
FROM dbo.LabOrders o JOIN dbo.Patients p ON p.Id=o.PatientId JOIN dbo.Staff d ON d.Id=o.OrderedBy LEFT JOIN dbo.Staff ap ON ap.Id=o.ApprovedBy
WHERE (@status IS NULL OR o.Status=@status) AND (@s IS NULL OR o.SampleNo LIKE @s OR p.PatientNo LIKE @s OR p.LastName LIKE @s) AND {scope}
ORDER BY CASE WHEN o.Status IN (N'Approved',N'Rejected',N'Cancelled') THEN 1 ELSE 0 END, CASE o.Priority WHEN N'Urgent' THEN 0 ELSE 1 END, o.OrderedAt DESC", dp, pageRequest, "OrderedAt Priority", "OrderedAt DESC", true);
    }

    private (int PatientId, string Status, string Gender) Load(UserContext ctx, int orderId)
    {
        var o = Db.One<(int PatientId, string Status, string Gender)>("SELECT o.PatientId, o.Status, p.Gender FROM dbo.LabOrders o JOIN dbo.Patients p ON p.Id=o.PatientId WHERE o.Id=@orderId", new { orderId });
        if (o.Status == null) throw new NotFoundException();
        if (ctx.IsPatient) { if (ctx.PatientId != o.PatientId || o.Status != "Approved") Deny(ctx, "lab", "LabOrder", orderId); }
        else
        {
            Require(ctx, "lab.view", "LabOrder", orderId);
            if (ctx.RoleCode is not ("LAB_TECH" or "LAB_SPECIALIST")) _patients.EnsureClinical(ctx, o.PatientId);
        }
        return o;
    }

    public dynamic Order(UserContext ctx, int orderId)
    {
        Load(ctx, orderId);
        return Db.One<dynamic>(@"SELECT o.*, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, p.Gender, p.BirthDate, d.FirstName+N' '+d.LastName OrderedByName,
 a.FirstName+N' '+a.LastName ApprovedByName FROM dbo.LabOrders o JOIN dbo.Patients p ON p.Id=o.PatientId JOIN dbo.Staff d ON d.Id=o.OrderedBy LEFT JOIN dbo.Staff a ON a.Id=o.ApprovedBy WHERE o.Id=@orderId", new { orderId });
    }

    public DataTable Results(UserContext ctx, int orderId)
    {
        Load(ctx, orderId);
        return Db.Table(@"SELECT r.Id, t.Id LabTestId, t.Code, t.NameTr, t.NameEn, r.ValueNumeric, r.ValueText, r.Unit, r.RefLow, r.RefHigh, r.Flag, r.Version, r.EnteredAt
FROM dbo.LabResults r JOIN dbo.LabTests t ON t.Id=r.LabTestId WHERE r.LabOrderId=@orderId ORDER BY t.Category, t.Code", new { orderId });
    }

    private void Transition(UserContext ctx, int orderId, string perm, string[] from, string to, string extraSet, object extra, string action)
    {
        Require(ctx, perm, "LabOrder", orderId);
        if (perm=="nursing.edit") { var pid=Db.Scalar<int>("SELECT PatientId FROM dbo.LabOrders WHERE Id=@orderId",new {orderId}); _patients.EnsureClinical(ctx,pid); } else Load(ctx,orderId);
        Db.Tx((c, tx) =>
        {
            var st = c.ExecuteScalar<string>("SELECT Status FROM dbo.LabOrders WITH (UPDLOCK) WHERE Id=@orderId", new { orderId }, tx) ?? throw new NotFoundException();
            if (!from.Contains(st)) throw new MedoraException("err.state", st);
            var dp = new DynamicParameters(extra); dp.Add("orderId", orderId); dp.Add("to", to); dp.Add("uid", ctx.StaffId);
            c.Execute($"UPDATE dbo.LabOrders SET Status=@to{extraSet} WHERE Id=@orderId", dp, tx);
            Audit.Write(ctx, action, "LabOrder", orderId, "Success", null, c, tx);
        });
    }

    public void Collect(UserContext ctx, int orderId)
    {
        if (!ctx.Has("lab.edit") && !ctx.Has("nursing.edit")) Require(ctx, "lab.edit");
        Transition(ctx, orderId, ctx.Has("lab.edit") ? "lab.edit" : "nursing.edit", new[] { "Ordered" }, "Collected", ", CollectedAt=SYSUTCDATETIME(), CollectedBy=@uid", null, "CollectSample");
    }

    public void Accept(UserContext ctx, int orderId) =>
        Transition(ctx, orderId, "lab.edit", new[] { "Collected" }, "Accepted", ", AcceptedAt=SYSUTCDATETIME(), AcceptedBy=@uid", null, "AcceptSample");

    public void Reject(UserContext ctx, int orderId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("err.validation", "Reason");
        Transition(ctx, orderId, "lab.edit", new[] { "Ordered", "Collected", "Accepted" }, "Rejected", ", RejectReason=@reason", new { reason = reason.Trim() }, "RejectSample");
    }

    /// <summary>Sonuç girişi: sayısal değerler cinsiyete göre referans aralığıyla bayraklanır. Onaylanmış sonuçlar değiştirilemez; ayrı düzeltme akışı uygulanana kadar korunur.</summary>
    public void EnterResults(UserContext ctx, int orderId, IReadOnlyCollection<LabValue> values)
    {
        Require(ctx, "lab.edit", "LabOrder", orderId);
        Load(ctx,orderId);
        if (values == null || values.Count == 0) throw new ValidationException();
        Db.Tx((c, tx) =>
        {
            var o = c.QueryFirstOrDefault<(string Status, string Gender)>("SELECT o.Status, p.Gender FROM dbo.LabOrders o WITH (UPDLOCK) JOIN dbo.Patients p ON p.Id=o.PatientId WHERE o.Id=@orderId", new { orderId }, tx);
            if (o.Status == null) throw new NotFoundException();
            if (o.Status is not ("Accepted" or "Resulted")) throw new MedoraException("err.state", o.Status);
            foreach (var v in values)
            {
                var t = c.QueryFirstOrDefault<(decimal? L, decimal? H, decimal? LF, decimal? HF, int TestId, int Version)>(@"SELECT t.RefLow, t.RefHigh, t.RefLowF, t.RefHighF, t.Id, r.Version FROM dbo.LabResults r JOIN dbo.LabTests t ON t.Id=r.LabTestId WHERE r.LabOrderId=@orderId AND r.LabTestId=@id",
                    new { orderId, id = v.LabTestId }, tx);
                if (t.TestId == 0) throw new ValidationException("err.validation", v.LabTestId.ToString());
                if (v.ExpectedVersion.HasValue && v.ExpectedVersion != t.Version) throw new ConcurrencyException();
                if (string.IsNullOrWhiteSpace(v.Value)) continue;
                var raw = v.Value.Trim();
                if (raw.Length > 200) throw new ValidationException("err.validation", v.LabTestId.ToString());
                decimal? num = decimal.TryParse(raw.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : null;
                if (num is { } n && (n < -1_000_000m || n > 100_000_000m)) throw new ValidationException("err.validation", v.LabTestId.ToString());
                decimal? lo = o.Gender == "F" && t.LF.HasValue ? t.LF : t.L, hi = o.Gender == "F" && t.HF.HasValue ? t.HF : t.H;
                if ((lo.HasValue || hi.HasValue) && !num.HasValue) throw new ValidationException("err.validation", v.LabTestId.ToString());
                c.Execute(@"UPDATE dbo.LabResults SET ValueNumeric=@num, ValueText=@txt, RefLow=@lo, RefHigh=@hi, Flag=@flag, Version=Version+1, EnteredBy=@UserId, EnteredAt=SYSUTCDATETIME()
WHERE LabOrderId=@orderId AND LabTestId=@id", new { num, txt = num.HasValue ? null : raw, lo, hi, flag = Flag(num, lo, hi), ctx.UserId, orderId, id = v.LabTestId }, tx);
            }
            var missing = c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.LabResults WHERE LabOrderId=@orderId AND ValueNumeric IS NULL AND ValueText IS NULL", new { orderId }, tx);
            if (missing == 0)
                c.Execute("UPDATE dbo.LabOrders SET Status=N'Resulted', ResultedAt=SYSUTCDATETIME(), ApprovedAt=NULL, ApprovedBy=NULL WHERE Id=@orderId", new { orderId }, tx);
            Audit.Write(ctx, "EnterLabResult", "LabOrder", orderId, "Success", null, c, tx);
        });
    }

    public void Approve(UserContext ctx, int orderId)
    {
        Require(ctx, "lab.approve", "LabOrder", orderId);
        Load(ctx,orderId);
        if (ctx.StaffId == null) throw new ForbiddenException("lab.approve");
        Db.Tx((c, tx) =>
        {
            var o = c.QueryFirstOrDefault<(string Status, int PatientId, int OrderedBy)>("SELECT Status, PatientId, OrderedBy FROM dbo.LabOrders WITH (UPDLOCK) WHERE Id=@orderId", new { orderId }, tx);
            if (o.Status == null) throw new NotFoundException();
            if (o.Status != "Resulted")
            {
                if (o.Status == "Accepted") throw new MedoraException("err.lab.incomplete");
                throw new MedoraException("err.state", o.Status);
            }
            c.Execute("UPDATE dbo.LabOrders SET Status=N'Approved', ApprovedAt=SYSUTCDATETIME(), ApprovedBy=@StaffId WHERE Id=@orderId", new { ctx.StaffId, orderId }, tx);
            var doctorUser = c.ExecuteScalar<int?>("SELECT Id FROM dbo.Users WHERE StaffId=@s AND IsActive=1", new { s = o.OrderedBy }, tx);
            if (doctorUser.HasValue)
                c.Execute(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId,DedupKey) SELECT @u,N'LabResult',N'Laboratuvar sonucu onaylandı',N'Lab result approved',N'LabOrder',@orderId,@k WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications WHERE UserId=@u AND DedupKey=@k); UPDATE dbo.Notifications SET ReadAt=NULL WHERE UserId=@u AND DedupKey=@k",
                    new { u = doctorUser, orderId, k = "lab-approved-" + orderId }, tx);
            var patientUser = c.ExecuteScalar<int?>("SELECT Id FROM dbo.Users WHERE PatientId=@p AND IsActive=1", new { p = o.PatientId }, tx);
            if (patientUser.HasValue)
                c.Execute(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId,DedupKey) SELECT @u,N'LabResult',N'Tahlil sonucunuz hazır',N'Your test result is ready',N'LabOrder',@orderId,@k WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications WHERE UserId=@u AND DedupKey=@k); UPDATE dbo.Notifications SET ReadAt=NULL WHERE UserId=@u AND DedupKey=@k",
                    new { u = patientUser, orderId, k = "lab-approved-p-" + orderId }, tx);
            Audit.Write(ctx, "ApproveLab", "LabOrder", orderId, "Success", null, c, tx);
        });
    }

    public void Cancel(UserContext ctx, int orderId) =>
        Transition(ctx, orderId, "lab.create", new[] { "Ordered" }, "Cancelled", "", null, "CancelLabOrder");

    public DataTable PatientOrders(UserContext ctx, int patientId)
    {
        if (ctx.IsPatient) { if (ctx.PatientId != patientId) Deny(ctx, "lab", "Patient", patientId); }
        else { Require(ctx, "lab.view", "Patient", patientId); _patients.EnsureClinical(ctx, patientId); }
        return Db.Table(@"SELECT o.Id, o.SampleNo, o.OrderedAt, o.Status, o.SampleType, o.ApprovedAt,
 (SELECT COUNT(*) FROM dbo.LabResults r WHERE r.LabOrderId=o.Id AND r.Flag IN ('H','L')) AbnormalCount
FROM dbo.LabOrders o WHERE o.PatientId=@patientId AND (@pat=0 OR o.Status=N'Approved') ORDER BY o.OrderedAt DESC", new { patientId, pat = ctx.IsPatient ? 1 : 0 });
    }

    /// <summary>Aynı testin zaman içindeki onaylı değerleri (trend grafiği için).</summary>
    /// <summary>
    /// Laboratuvar sonuç raporu (PDF): kurum logosu, hasta ve numune bilgisi, sonuç/birim/referans/bayrak, onay bilgisi.
    /// Hasta yalnız kendi onaylı sonucunu alır; personel için sonuç girilmiş (Resulted) veya onaylı istem gerekir. Her çıktı işlem geçmişine yazılır.
    /// </summary>
    public byte[] ResultPdf(UserContext ctx, int orderId, byte[] logo, string hospitalName)
    {
        var (pid, status, _) = Load(ctx, orderId);
        if (status is not ("Resulted" or "Approved") || (ctx.IsPatient && status != "Approved")) throw new MedoraException("err.state", status);
        var o = (IDictionary<string, object>)Order(ctx, orderId);
        var r = Results(ctx, orderId);
        var en = ctx.Language == "en";
        string T(string tr, string e) => en ? e : tr;
        string Local(object v) => v is DateTime d ? AppointmentService.ToLocal(d).ToString("dd.MM.yyyy HH:mm") : "-";
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var bytes = QuestPDF.Fluent.Document.Create(doc => doc.Page(p =>
        {
            p.Size(QuestPDF.Helpers.PageSizes.A4); p.Margin(32);
            p.DefaultTextStyle(x => x.FontSize(10).FontFamily(QuestPDF.Helpers.Fonts.Arial));
            p.Header().Column(h =>
            {
                h.Item().Row(row =>
                {
                    if (logo != null && logo.Length > 0) { try { row.ConstantItem(46).Height(46).Image(logo); } catch { } row.ConstantItem(10); }
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(string.IsNullOrWhiteSpace(hospitalName) ? "MEDORA" : hospitalName).FontSize(15).Bold().FontColor("#087F73");
                        c.Item().Text(T("Laboratuvar Sonuç Raporu", "Laboratory Result Report")).FontSize(12).Bold();
                    });
                    row.ConstantItem(170).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text(T("Numune No: ", "Sample No: ") + o["SampleNo"]).Bold();
                        c.Item().AlignRight().Text(T("Durum: ", "Status: ") + (status == "Approved" ? T("Onaylı", "Approved") : T("Onay bekliyor", "Pending approval"))).FontColor(status == "Approved" ? "#005B52" : "#C98A12");
                    });
                });
                h.Item().PaddingVertical(6).LineHorizontal(0.8f).LineColor("#087F73");
                h.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.RelativeColumn(); cd.RelativeColumn(2); cd.RelativeColumn(); cd.RelativeColumn(2); });
                    void Pair(string k, object v) { t.Cell().Text(k).FontColor(QuestPDF.Helpers.Colors.Grey.Darken2); t.Cell().Text(Convert.ToString(v) ?? "-"); }
                    Pair(T("Hasta", "Patient"), o["PatientName"]); Pair(T("Hasta No", "Patient No"), o["PatientNo"]);
                    Pair(T("Doğum tarihi", "Birth date"), o["BirthDate"] is DateTime b ? b.ToString("dd.MM.yyyy") : "-"); Pair(T("Cinsiyet", "Sex"), (string)o["Gender"] == "F" ? T("Kadın", "Female") : T("Erkek", "Male"));
                    Pair(T("Numune türü", "Sample type"), o["SampleType"]); Pair(T("İsteyen hekim", "Ordering physician"), o["OrderedByName"]);
                    Pair(T("İstem zamanı", "Ordered"), Local(o["OrderedAt"])); Pair(T("Sonuç zamanı", "Resulted"), Local(o.TryGetValue("ResultedAt", out var ra) ? ra : null));
                });
            });
            p.Content().PaddingTop(10).Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.RelativeColumn(3); cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(2); cd.ConstantColumn(40); });
                t.Header(hh =>
                {
                    foreach (var c in new[] { T("Test", "Test"), T("Sonuç", "Result"), T("Birim", "Unit"), T("Referans", "Reference"), T("Bayrak", "Flag") })
                        hh.Cell().Background("#DDF3EC").Padding(4).Text(c).Bold();
                });
                foreach (DataRow x in r.Rows)
                {
                    var flag = x["Flag"] as string;
                    var abnormal = flag is "H" or "L";
                    var val = x["ValueNumeric"] is decimal d ? d.ToString("0.###") : x["ValueText"] as string ?? "-";
                    var refr = x["RefLow"] is decimal lo && x["RefHigh"] is decimal hi ? $"{lo:0.##} – {hi:0.##}" : "-";
                    t.Cell().BorderBottom(0.4f).BorderColor(QuestPDF.Helpers.Colors.Grey.Lighten2).Padding(4).Text($"{x["Code"]} · {(en ? x["NameEn"] : x["NameTr"])}");
                    var cell = t.Cell().BorderBottom(0.4f).BorderColor(QuestPDF.Helpers.Colors.Grey.Lighten2).Padding(4).Text(val);
                    if (abnormal) cell.Bold().FontColor("#C2413B");
                    t.Cell().BorderBottom(0.4f).BorderColor(QuestPDF.Helpers.Colors.Grey.Lighten2).Padding(4).Text(Convert.ToString(x["Unit"]));
                    t.Cell().BorderBottom(0.4f).BorderColor(QuestPDF.Helpers.Colors.Grey.Lighten2).Padding(4).Text(refr);
                    var f = t.Cell().BorderBottom(0.4f).BorderColor(QuestPDF.Helpers.Colors.Grey.Lighten2).Padding(4).Text(flag ?? "");
                    if (abnormal) f.Bold().FontColor("#C2413B");
                }
            });
            p.Footer().Column(c =>
            {
                c.Item().Text(status == "Approved"
                    ? T($"Onaylayan: {o["ApprovedByName"]} · {Local(o["ApprovedAt"])}", $"Approved by: {o["ApprovedByName"]} · {Local(o["ApprovedAt"])}")
                    : T("Bu rapor henüz uzman onayından geçmemiştir.", "This report has not yet been approved by a specialist.")).FontSize(9);
                c.Item().Text(T("H/L bayrağı yalnız referans aralığı karşılaştırmasıdır; tanı yerine geçmez.", "H/L flags only compare against the reference range and are not a diagnosis.")).FontSize(8).FontColor(QuestPDF.Helpers.Colors.Grey.Darken1);
            });
        })).GeneratePdf();
        Audit.Write(ctx, "LabReportPdf", "LabOrder", orderId);
        return bytes;
    }

    public DataTable Trend(UserContext ctx, int patientId, int labTestId)
    {
        if (ctx.IsPatient) { if (ctx.PatientId != patientId) Deny(ctx, "lab", "Patient", patientId); }
        else { Require(ctx, "lab.view", "Patient", patientId); _patients.EnsureClinical(ctx, patientId); }
        return Db.Table(@"SELECT o.ApprovedAt At, r.ValueNumeric, r.RefLow, r.RefHigh, r.Flag FROM dbo.LabResults r JOIN dbo.LabOrders o ON o.Id=r.LabOrderId
WHERE o.PatientId=@patientId AND r.LabTestId=@labTestId AND o.Status=N'Approved' AND r.ValueNumeric IS NOT NULL ORDER BY o.ApprovedAt", new { patientId, labTestId });
    }

    public dynamic Stats(UserContext ctx)
    {
        Require(ctx, "lab.view");
        return Db.One<dynamic>(@"SELECT SUM(CASE WHEN Status=N'Ordered' THEN 1 ELSE 0 END) Ordered, SUM(CASE WHEN Status IN (N'Collected',N'Accepted') THEN 1 ELSE 0 END) InProcess,
 SUM(CASE WHEN Status=N'Resulted' THEN 1 ELSE 0 END) PendingApproval, SUM(CASE WHEN Status=N'Approved' AND ApprovedAt>=CAST(SYSUTCDATETIME() AS date) THEN 1 ELSE 0 END) ApprovedToday
FROM dbo.LabOrders");
    }
}
