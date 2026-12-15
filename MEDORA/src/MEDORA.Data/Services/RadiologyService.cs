using System.Data;
using Dapper;
using MEDORA.Core.Imaging;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed record UploadFile(string FileName, byte[] Data);

public sealed class RadImage
{
    public int Id { get; set; }
    public int SeriesId { get; set; }
    public int SeriesNo { get; set; }
    public string SeriesDescription { get; set; }
    public int InstanceNo { get; set; }
    public string Format { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int FrameCount { get; set; }
    public decimal? PixelSpacingRow { get; set; }
    public decimal? PixelSpacingCol { get; set; }
    public decimal? WindowCenter { get; set; }
    public decimal? WindowWidth { get; set; }
    public bool IsSimulation { get; set; }
    public string SourceNote { get; set; }
    public Guid FileId { get; set; }
    public Guid? PreviewFileId { get; set; }
}

/// <summary>
/// Radyoloji ve PACS: istem → planlama → görüntü yükleme (DICOM/PNG/JPEG, seri) → raporlama (sürümlü) → uzman onayı → arşiv.
/// Görüntüsüz tetkik tamamlanamaz, onaylı rapor olmadan tetkik onaylanamaz (servis + veritabanı tetikleyicisi).
/// Görüntüler şifreli depoda tutulur; her açılış yetki ve kapsam kontrolünden geçer.
/// </summary>
public sealed class RadiologyService : ServiceBase
{
    private readonly PatientService _patients;
    private readonly FileStore _files;
    public RadiologyService(Db db, AuditService audit, PatientService patients, FileStore files) : base(db, audit) { _patients = patients; _files = files; }

    public DataTable Procedures() => Db.Table("SELECT Id, Code, NameTr, NameEn, Modality, BodyPart, Price FROM dbo.RadiologyProcedures ORDER BY Modality, Code");

    private static bool IsRadStaff(UserContext ctx) => ctx.RoleCode is "RADIOLOGIST" or "RAD_TECH";

    public int CreateOrder(UserContext ctx, int patientId, int? examId, int procedureId, string priority, string clinicalInfo)
    {
        Require(ctx, "radiology.create", "Patient", patientId);
        if (ctx.StaffId == null) throw new ForbiddenException("radiology.create");
        _patients.EnsureClinical(ctx, patientId);
        if (priority is not ("Routine" or "Urgent")) throw new ValidationException("err.validation", "Priority");
        if (clinicalInfo?.Length > 500) throw new ValidationException("err.validation", "ClinicalInfo");
        if (examId.HasValue && Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Examinations WHERE Id=@examId AND PatientId=@patientId", new { examId, patientId }) == 0) throw new MedoraException("err.wrongPatient");
        return Db.Tx((c, tx) =>
        {
            var price = c.ExecuteScalar<decimal?>("SELECT Price FROM dbo.RadiologyProcedures WHERE Id=@procedureId", new { procedureId }, tx) ?? throw new ValidationException("err.validation", "Procedure");
            var acc = NextNumber(c, tx, "RadiologyOrders", "AccessionNo", "RAD");
            var id = c.ExecuteScalar<int>(@"INSERT dbo.RadiologyOrders(AccessionNo,PatientId,ExamId,ProcedureId,OrderedBy,Priority,ClinicalInfo)
VALUES(@acc,@patientId,@examId,@procedureId,@StaffId,@priority,@clinicalInfo); SELECT CAST(SCOPE_IDENTITY() AS int);", new { acc, patientId, examId, procedureId, ctx.StaffId, priority, clinicalInfo }, tx);
            FinanceService.AddCharge(c, tx, patientId, "RAD-GEN", price, 1, "RadiologyOrder", id, ctx.UserId, "Görüntüleme: " + acc);
            Audit.Write(ctx, "CreateRadOrder", "RadiologyOrder", id, "Success", null, c, tx);
            return id;
        });
    }

    public DataTable Worklist(UserContext ctx, string status = null, string modality = null, string search = null, bool includeArchived = false, int top = 100000, ListPageRequest pageRequest = null)
    {
        Require(ctx, "radiology.view");
        var scope = IsRadStaff(ctx) || Scope.FullClinical(ctx) ? "1=1" : Scope.ClinicalPredicate(ctx, "p");
        var dp = Scope.With(ctx, new { status, modality, top, arch = includeArchived ? 1 : 0, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" });
        return ListPaging.Read(Db, $@"SELECT TOP (@top) o.Id, o.AccessionNo, o.OrderedAt, o.Priority, o.Status, o.ScheduledAt, o.PerformedAt, o.ApprovedAt, o.ArchivedAt,
 rp.Code ProcCode, rp.NameTr ProcTr, rp.NameEn ProcEn, rp.Modality, rp.BodyPart, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName,
 d.FirstName+N' '+d.LastName OrderedByName, ap.FirstName+N' '+ap.LastName ApprovedByName,
 (SELECT COUNT(*) FROM dbo.RadiologySeries s JOIN dbo.RadiologyImages i ON i.SeriesId=s.Id WHERE s.OrderId=o.Id) ImageCount
FROM dbo.RadiologyOrders o JOIN dbo.RadiologyProcedures rp ON rp.Id=o.ProcedureId JOIN dbo.Patients p ON p.Id=o.PatientId JOIN dbo.Staff d ON d.Id=o.OrderedBy LEFT JOIN dbo.Staff ap ON ap.Id=o.ApprovedBy
WHERE (@status IS NULL OR o.Status=@status) AND (@modality IS NULL OR rp.Modality=@modality) AND (@arch=1 OR o.ArchivedAt IS NULL)
  AND (@s IS NULL OR o.AccessionNo LIKE @s OR p.PatientNo LIKE @s OR p.LastName LIKE @s OR p.FirstName LIKE @s) AND {scope}
ORDER BY CASE WHEN o.Status IN (N'Approved',N'Cancelled') THEN 1 ELSE 0 END, CASE o.Priority WHEN N'Urgent' THEN 0 ELSE 1 END, o.OrderedAt DESC", dp, pageRequest, "OrderedAt Priority ScheduledAt", "OrderedAt DESC", true);
    }

    private (int PatientId, string Status) Load(UserContext ctx, int orderId)
    {
        var o = Db.One<(int PatientId, string Status)>("SELECT PatientId, Status FROM dbo.RadiologyOrders WHERE Id=@orderId", new { orderId });
        if (o.Status == null) throw new NotFoundException();
        if (ctx.IsPatient) { if (ctx.PatientId != o.PatientId || o.Status != "Approved") Deny(ctx, "radiology", "RadiologyOrder", orderId); }
        else
        {
            Require(ctx, "radiology.view", "RadiologyOrder", orderId);
            if (!IsRadStaff(ctx)) _patients.EnsureClinical(ctx, o.PatientId);
        }
        return o;
    }

    public dynamic Order(UserContext ctx, int orderId)
    {
        Load(ctx, orderId);
        return Db.One<dynamic>(@"SELECT o.*, rp.Code ProcCode, rp.NameTr ProcTr, rp.NameEn ProcEn, rp.Modality, rp.BodyPart, p.PatientNo, p.FirstName, p.LastName, p.BirthDate, p.Gender,
 d.FirstName+N' '+d.LastName OrderedByName, t.FirstName+N' '+t.LastName TechnicianName, a.AcademicTitle+N' '+a.FirstName+N' '+a.LastName ApprovedByName
FROM dbo.RadiologyOrders o JOIN dbo.RadiologyProcedures rp ON rp.Id=o.ProcedureId JOIN dbo.Patients p ON p.Id=o.PatientId JOIN dbo.Staff d ON d.Id=o.OrderedBy
LEFT JOIN dbo.Staff t ON t.Id=o.TechnicianId LEFT JOIN dbo.Staff a ON a.Id=o.ApprovedBy WHERE o.Id=@orderId", new { orderId });
    }

    public void Schedule(UserContext ctx, int orderId, DateTime atUtc)
    {
        Require(ctx, "radiology.edit", "RadiologyOrder", orderId);
        Load(ctx,orderId);
        var n = Db.Exec("UPDATE dbo.RadiologyOrders SET Status=N'Scheduled', ScheduledAt=@atUtc WHERE Id=@orderId AND Status IN (N'Requested',N'Scheduled')", new { orderId, atUtc });
        if (n == 0) throw new MedoraException("err.state", Db.Scalar<string>("SELECT Status FROM dbo.RadiologyOrders WHERE Id=@orderId", new { orderId }) ?? "-");
        Audit.Write(ctx, "ScheduleRad", "RadiologyOrder", orderId);
    }

    public void Cancel(UserContext ctx, int orderId, string reason)
    {
        Require(ctx, "radiology.create", "RadiologyOrder", orderId);
        Load(ctx,orderId);
        if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("err.validation", "Reason");
        var n = Db.Exec("UPDATE dbo.RadiologyOrders SET Status=N'Cancelled', ClinicalInfo=LEFT(ISNULL(ClinicalInfo,N'')+N' | İptal: '+@reason,500) WHERE Id=@orderId AND Status IN (N'Requested',N'Scheduled')", new { orderId, reason });
        if (n == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "CancelRad", "RadiologyOrder", orderId);
    }

    /// <summary>
    /// Görüntüleri yeni bir seriye yükler. DICOM dosyası açılıp doğrulanır (sözdizimi, renk modeli, hasta kimliği eşleşmesi);
    /// önizleme PNG'si üretilip şifreli saklanır. PNG/JPEG için boyutlar dosyadan okunur. Tüm seri tek transaction'dadır.
    /// </summary>
    public int UploadSeries(UserContext ctx, int orderId, string description, IReadOnlyList<UploadFile> files, bool isSimulation, string sourceNote)
    {
        Require(ctx, "radiology.edit", "RadiologyOrder", orderId);
        Load(ctx,orderId);
        if (files == null || files.Count == 0 || files.Count > 500) throw new ValidationException("err.validation", "Files");
        if (string.IsNullOrWhiteSpace(description) || description.Length > 120) throw new ValidationException("err.validation", "Description");
        var o = Db.One<(string Status, string PatientNo, string Modality)>("SELECT o.Status, p.PatientNo, rp.Modality FROM dbo.RadiologyOrders o JOIN dbo.Patients p ON p.Id=o.PatientId JOIN dbo.RadiologyProcedures rp ON rp.Id=o.ProcedureId WHERE o.Id=@orderId", new { orderId });
        if (o.Status == null) throw new NotFoundException();
        if (o.Status is "Approved" or "Cancelled") throw new MedoraException("err.state", o.Status);

        // 1) Tüm dosyaları önce doğrula (biri bozuksa hiçbiri yazılmaz)
        var prepared = new List<(UploadFile F, string Format, int W, int H, int Frames, DicomInfo Info, byte[] Preview)>();
        foreach (var f in files)
        {
            var kind = _files.Validate(f.Data, "Radiology");
            switch (kind)
            {
                case FileSniffer.Kind.Dicom:
                    var info = DicomTools.Inspect(f.Data);
                    if (!string.IsNullOrWhiteSpace(info.PatientIdInFile) && !string.Equals(info.PatientIdInFile.Trim(), o.PatientNo, StringComparison.OrdinalIgnoreCase))
                    {
                        Audit.Write(ctx, "Denied:dicom-patient", "RadiologyOrder", orderId, "Denied");
                        throw new MedoraException("err.dicom.patient");
                    }
                    var img = DicomTools.RenderFrame(f.Data, 0);
                    prepared.Add((f, "DICOM", info.Columns, info.Rows, Math.Max(1, info.Frames), info, Png.Encode(Downscale(img, 512))));
                    break;
                case FileSniffer.Kind.Png:
                    var p = Png.Decode(f.Data);
                    prepared.Add((f, "PNG", p.Width, p.Height, 1, null, null));
                    break;
                case FileSniffer.Kind.Jpeg:
                    FileSniffer.TryJpegSize(f.Data, out var jw, out var jh);
                    prepared.Add((f, "JPEG", jw, jh, 1, null, null));
                    break;
            }
        }
        var written = new List<Guid>();
        try
        {
            return Db.Tx((c, tx) =>
            {
                var current=c.ExecuteScalar<string>("SELECT Status FROM dbo.RadiologyOrders WITH (UPDLOCK) WHERE Id=@orderId", new { orderId }, tx);
                if(current is null or "Approved" or "Cancelled") throw new MedoraException("err.state",current??"-");
                var seriesNo = c.ExecuteScalar<int>("SELECT ISNULL(MAX(SeriesNo),0)+1 FROM dbo.RadiologySeries WHERE OrderId=@orderId", new { orderId }, tx);
                var seriesId = c.ExecuteScalar<int>("INSERT dbo.RadiologySeries(OrderId,SeriesNo,Description,Modality,SeriesUid) OUTPUT INSERTED.Id VALUES(@orderId,@seriesNo,@description,@m,@uid)",
                    new { orderId, seriesNo, description, m = o.Modality, uid = prepared.FirstOrDefault(x => x.Info != null).Info?.SeriesInstanceUid }, tx);
                int inst = 1;
                foreach (var x in prepared.OrderBy(x => x.Info?.InstanceNumber ?? 0))
                {
                    var fid = _files.Save(x.F.Data, "Radiology", x.F.FileName, ctx.UserId, c, tx, skipValidation: true); written.Add(fid);
                    Guid? pid = null;
                    if (x.Preview != null) { pid = _files.Save(x.Preview, "RadiologyPreview", "preview.png", ctx.UserId, c, tx, skipValidation: true); written.Add(pid.Value); }
                    c.Execute(@"INSERT dbo.RadiologyImages(SeriesId,InstanceNo,FileId,PreviewFileId,Format,Width,Height,FrameCount,PixelSpacingRow,PixelSpacingCol,WindowCenter,WindowWidth,SopInstanceUid,TransferSyntax,IsSimulation,SourceNote,UploadedBy)
VALUES(@seriesId,@inst,@fid,@pid,@fmt,@w,@h,@fr,@psr,@psc,@wc,@ww,@sop,@ts,@isSimulation,@sourceNote,@UserId)",
                        new { seriesId, inst, fid, pid, fmt = x.Format, w = x.W, h = x.H, fr = x.Frames, psr = x.Info?.PixelSpacingRow, psc = x.Info?.PixelSpacingCol, wc = x.Info?.WindowCenter, ww = x.Info?.WindowWidth,
                              sop = x.Info?.SopInstanceUid, ts = x.Info?.TransferSyntaxName, isSimulation, sourceNote = sourceNote?.Length > 300 ? sourceNote[..300] : sourceNote, ctx.UserId }, tx);
                    inst++;
                }
                c.Execute(@"UPDATE dbo.RadiologyOrders SET Status=CASE WHEN Status IN (N'Requested',N'Scheduled') THEN N'ImagesReady' ELSE Status END,
 PerformedAt=ISNULL(PerformedAt,SYSUTCDATETIME()), TechnicianId=ISNULL(TechnicianId,@StaffId) WHERE Id=@orderId", new { orderId, ctx.StaffId }, tx);
                Audit.Write(ctx, "UploadSeries", "RadiologyOrder", orderId, "Success", $"series={seriesNo};images={prepared.Count}", c, tx);
                return seriesId;
            });
        }
        catch
        {
            foreach (var g in written) try { File.Delete(_files.PathFor(g)); } catch { }
            throw;
        }
    }

    public static Png.Image Downscale(Png.Image img, int max)
    {
        if (img.Width <= max && img.Height <= max) return img;
        double s = Math.Min((double)max / img.Width, (double)max / img.Height);
        int w = Math.Max(1, (int)(img.Width * s)), h = Math.Max(1, (int)(img.Height * s));
        var px = new byte[w * h * img.Channels];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Min(img.Width - 1, (int)(x / s)), sy = Math.Min(img.Height - 1, (int)(y / s));
                for (int ch = 0; ch < img.Channels; ch++) px[(y * w + x) * img.Channels + ch] = img.Pixels[(sy * img.Width + sx) * img.Channels + ch];
            }
        return new Png.Image { Width = w, Height = h, Channels = img.Channels, Pixels = px };
    }

    public List<RadImage> Images(UserContext ctx, int orderId)
    {
        Load(ctx, orderId);
        return Db.Query<RadImage>(@"SELECT i.Id, i.SeriesId, s.SeriesNo, s.Description SeriesDescription, i.InstanceNo, i.Format, i.Width, i.Height, i.FrameCount, i.PixelSpacingRow, i.PixelSpacingCol,
 i.WindowCenter, i.WindowWidth, i.IsSimulation, i.SourceNote, i.FileId, i.PreviewFileId
FROM dbo.RadiologyImages i JOIN dbo.RadiologySeries s ON s.Id=i.SeriesId WHERE s.OrderId=@orderId ORDER BY s.SeriesNo, i.InstanceNo", new { orderId }).ToList();
    }

    private (RadImage Img, int OrderId) LoadImage(UserContext ctx, int imageId)
    {
        var orderId = Db.Scalar<int?>("SELECT s.OrderId FROM dbo.RadiologyImages i JOIN dbo.RadiologySeries s ON s.Id=i.SeriesId WHERE i.Id=@imageId", new { imageId }) ?? throw new NotFoundException();
        var img = Images(ctx, orderId).First(x => x.Id == imageId);
        return (img, orderId);
    }

    /// <summary>Görüntüleyici için kareyi 8 bit görüntüye çevirir. DICOM için pencere seviyesi/genişliği uygulanır.</summary>
    public Png.Image Render(UserContext ctx, int imageId, int frame = 0, decimal? windowCenter = null, decimal? windowWidth = null)
    {
        var (img, orderId) = LoadImage(ctx, imageId);
        var data = _files.Read(img.FileId);
        Audit.Write(ctx, "ViewImage", "RadiologyImage", imageId, "Success", "order=" + orderId);
        return img.Format switch
        {
            "DICOM" => DicomTools.RenderFrame(data, Math.Clamp(frame, 0, img.FrameCount - 1), windowCenter, windowWidth),
            "PNG" => Png.Decode(data),
            _ => null // JPEG: istemci (WinForms/Tarayıcı) kendi çözücüsüyle açar → RawFile
        };
    }

    // ---------------- MPR / MIP ----------------
    private readonly object _volLock = new();
    private readonly List<(int SeriesId, Volume Vol)> _volCache = new();

    /// <summary>Serinin hacim olarak kullanılabilirliği. Kullanılamıyorsa Reason dolu döner (arayüz düğmeyi kapatır ve nedeni gösterir).</summary>
    public (bool Available, string Reason, int Axial, int Coronal, int Sagittal) MprInfo(UserContext ctx, int seriesId)
    {
        try
        {
            var v = LoadVolume(ctx, seriesId);
            return (true, null, v.Depth, v.Height, v.Width);
        }
        catch (MedoraException ex) when (ex.Key == "err.mpr.geometry") { return (false, ex.Args.FirstOrDefault()?.ToString(), 0, 0, 0); }
    }

    /// <summary>Koronal/sagital/eksenel yeniden yapılandırılmış kesit veya MIP (mip=true) görüntüsü.</summary>
    public Png.Image RenderMpr(UserContext ctx, int seriesId, MprPlane plane, int index, bool mip, decimal? windowCenter = null, decimal? windowWidth = null)
    {
        var v = LoadVolume(ctx, seriesId);
        var (px, w, h) = mip ? v.Mip(plane) : v.Slice(plane, Math.Clamp(index, 0, v.SliceCount(plane) - 1));
        Audit.Write(ctx, mip ? "ViewMip" : "ViewMpr", "RadiologySeries", seriesId, "Success", plane.ToString());
        return Volume.ToGray(px, w, h, (double?)windowCenter, (double?)windowWidth);
    }

    private Volume LoadVolume(UserContext ctx, int seriesId)
    {
        var orderId = Db.Scalar<int?>("SELECT OrderId FROM dbo.RadiologySeries WHERE Id=@seriesId", new { seriesId }) ?? throw new NotFoundException();
        var imgs = Images(ctx, orderId).Where(i => i.SeriesId == seriesId).ToList();   // yetki ve kapsam kontrolü burada
        lock (_volLock) { var hit = _volCache.FirstOrDefault(c => c.SeriesId == seriesId); if (hit.Vol != null) return hit.Vol; }
        if (imgs.Count == 0 || imgs.Any(i => i.Format != "DICOM")) throw new MedoraException("err.mpr.geometry", "not-dicom");
        var vol = DicomTools.BuildVolume(imgs.Select(i => _files.Read(i.FileId)).ToList());
        lock (_volLock) { _volCache.Insert(0, (seriesId, vol)); if (_volCache.Count > 3) _volCache.RemoveAt(3); }
        return vol;
    }

    public (string Name, string ContentType, byte[] Data) RawFile(UserContext ctx, int imageId)
    {
        var (img, _) = LoadImage(ctx, imageId);
        var info = _files.Info(img.FileId) ?? throw new NotFoundException();
        Audit.Write(ctx, "DownloadImage", "RadiologyImage", imageId);
        return (info.OriginalName, info.ContentType, _files.Read(img.FileId));
    }

    public byte[] Preview(UserContext ctx, int imageId)
    {
        var (img, _) = LoadImage(ctx, imageId);
        if (img.PreviewFileId.HasValue)
        {
            try { return _files.Read(img.PreviewFileId.Value); }
            catch (MedoraException ex) { Audit.Error("Radiology.Preview", ex, ctx.UserId); }
        }
        var raw = _files.Read(img.FileId);
        if (img.Format == "PNG") return Png.Encode(Downscale(Png.Decode(raw), 256));
        if (img.Format == "DICOM") return Png.Encode(Downscale(DicomTools.RenderFrame(raw, 0, img.WindowCenter, img.WindowWidth), 256));
        return raw;
    }

    public DataTable Reports(UserContext ctx, int orderId)
    {
        Load(ctx, orderId);
        return Db.Table(@"SELECT r.Id, r.Version, r.Findings, r.Impression, r.IsAddendum, r.Status, r.CreatedAt, r.ApprovedAt,
 COALESCE(a.AcademicTitle+N' ',N'')+a.FirstName+N' '+a.LastName Author, COALESCE(b.AcademicTitle+N' ',N'')+b.FirstName+N' '+b.LastName Approver
FROM dbo.RadiologyReports r JOIN dbo.Staff a ON a.Id=r.AuthorId LEFT JOIN dbo.Staff b ON b.Id=r.ApprovedBy
WHERE r.OrderId=@orderId AND (@pat=0 OR r.Status=N'Approved') ORDER BY r.Version DESC", new { orderId, pat = ctx.IsPatient ? 1 : 0 });
    }

    /// <summary>
    /// Rapor taslağı kaydı / onaya gönderme. Aynı yazarın son taslağı güncellenir; onaylı rapordan sonra yazılan metin ek rapor (addendum) olarak yeni sürümdür.
    /// </summary>
    public int SaveReport(UserContext ctx, int orderId, string findings, string impression, bool submit)
    {
        Require(ctx, "radiology.edit", "RadiologyOrder", orderId);
        Load(ctx,orderId);
        if (ctx.RoleCode != "RADIOLOGIST" && !ctx.IsSuperAdmin) { Audit.Write(ctx, "Denied:not-radiologist", "RadiologyOrder", orderId, "Denied"); throw new ForbiddenException("radiology.edit"); }
        if (string.IsNullOrWhiteSpace(findings) || string.IsNullOrWhiteSpace(impression) || findings.Length > 4000 || impression.Length > 2000) throw new ValidationException("err.validation", "Findings", "Impression");
        if (ctx.StaffId == null) throw new ForbiddenException("radiology.edit");
        return Db.Tx((c, tx) =>
        {
            var st = c.ExecuteScalar<string>("SELECT Status FROM dbo.RadiologyOrders WITH (UPDLOCK) WHERE Id=@orderId", new { orderId }, tx) ?? throw new NotFoundException();
            if (st is "Requested" or "Scheduled") throw new MedoraException("err.rad.noImage");
            if (st == "Cancelled") throw new MedoraException("err.state", st);
            var last = c.QueryFirstOrDefault<(int Id, int Version, string Status, int AuthorId)>("SELECT TOP 1 Id, Version, Status, AuthorId FROM dbo.RadiologyReports WHERE OrderId=@orderId ORDER BY Version DESC", new { orderId }, tx);
            var addendum = st == "Approved";
            int id;
            if (last.Id != 0 && last.Status == "Draft" && last.AuthorId == ctx.StaffId)
            {
                id = last.Id;
                c.Execute("UPDATE dbo.RadiologyReports SET Findings=@findings, Impression=@impression, Status=@s WHERE Id=@id", new { findings, impression, s = submit ? "Submitted" : "Draft", id }, tx);
            }
            else
            {
                if (last.Id != 0 && last.Status is "Draft" or "Submitted") c.Execute("UPDATE dbo.RadiologyReports SET Status=N'Superseded' WHERE Id=@Id", new { last.Id }, tx);
                id = c.ExecuteScalar<int>(@"INSERT dbo.RadiologyReports(OrderId,Version,Findings,Impression,IsAddendum,Status,AuthorId) OUTPUT INSERTED.Id VALUES(@orderId,@v,@findings,@impression,@addendum,@s,@StaffId)",
                    new { orderId, v = last.Version + 1, findings, impression, addendum, s = submit ? "Submitted" : "Draft", ctx.StaffId }, tx);
            }
            if (!addendum) c.Execute("UPDATE dbo.RadiologyOrders SET Status=@s WHERE Id=@orderId", new { s = submit ? "PendingApproval" : "Reporting", orderId }, tx);
            Audit.Write(ctx, submit ? "SubmitRadReport" : "SaveRadReport", "RadiologyOrder", orderId, "Success", "report=" + id, c, tx);
            return id;
        });
    }

    /// <summary>Uzman onayı: parola ile yeniden doğrulama. Onaylı rapor + görüntü şartı servis ve veritabanında denetlenir.</summary>
    public void Approve(UserContext ctx, int orderId, int reportId, int expectedVersion, string passwordConfirm)
    {
        Require(ctx, "radiology.approve", "RadiologyOrder", orderId);
        Load(ctx,orderId);
        if (ctx.RoleCode != "RADIOLOGIST" && !ctx.IsSuperAdmin) throw new ForbiddenException("radiology.approve");
        var u = Db.One<(byte[] H, byte[] S, int I)>("SELECT PasswordHash, PasswordSalt, PasswordIterations FROM dbo.Users WHERE Id=@UserId", new { ctx.UserId });
        if (u.H == null || !Core.Security.PasswordHasher.Verify(passwordConfirm ?? "", u.H, u.S, u.I)) { Audit.Write(ctx, "ApproveRad", "RadiologyOrder", orderId, "Failed", "password"); throw new MedoraException("err.password.current"); }
        Db.Tx((c, tx) =>
        {
            var o = c.QueryFirstOrDefault<(string Status, int PatientId, int OrderedBy)>("SELECT Status, PatientId, OrderedBy FROM dbo.RadiologyOrders WITH (UPDLOCK) WHERE Id=@orderId", new { orderId }, tx);
            if (o.Status == null) throw new NotFoundException();
            var images = c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.RadiologySeries s JOIN dbo.RadiologyImages i ON i.SeriesId=s.Id WHERE s.OrderId=@orderId", new { orderId }, tx);
            if (images == 0) throw new MedoraException("err.rad.noImage");
            var rep = c.QueryFirstOrDefault<(int Id, string Status, int Version, bool IsAddendum)>("SELECT TOP 1 Id, Status, Version, IsAddendum FROM dbo.RadiologyReports WITH (UPDLOCK,HOLDLOCK) WHERE OrderId=@orderId ORDER BY Version DESC", new { orderId }, tx);
            if (rep.Id == 0 || rep.Status != "Submitted") throw new MedoraException("err.rad.noReport");
            if (rep.Id != reportId || rep.Version != expectedVersion) throw new ConcurrencyException();
            if (!rep.IsAddendum) c.Execute("UPDATE dbo.RadiologyReports SET Status=N'Superseded' WHERE OrderId=@orderId AND Status=N'Approved'", new { orderId }, tx);
            c.Execute("UPDATE dbo.RadiologyReports SET Status=N'Approved', ApprovedBy=@StaffId, ApprovedAt=SYSUTCDATETIME() WHERE Id=@Id", new { ctx.StaffId, rep.Id }, tx);
            c.Execute("UPDATE dbo.RadiologyOrders SET Status=N'Approved', ApprovedAt=SYSUTCDATETIME(), ApprovedBy=@StaffId WHERE Id=@orderId", new { ctx.StaffId, orderId }, tx);
            var du = c.ExecuteScalar<int?>("SELECT Id FROM dbo.Users WHERE StaffId=@s AND IsActive=1", new { s = o.OrderedBy }, tx);
            if (du.HasValue)
                c.Execute(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId,DedupKey) SELECT @du,N'RadReport',N'Radyoloji raporu onaylandı',N'Radiology report approved',N'RadiologyOrder',@orderId,@k WHERE NOT EXISTS(SELECT 1 FROM dbo.Notifications WHERE UserId=@du AND DedupKey=@k)",
                    new { du, orderId, k = $"rad-approved-{orderId}-{rep.Id}" }, tx);
            Audit.Write(ctx, "ApproveRad", "RadiologyOrder", orderId, "Success", "report=" + rep.Id, c, tx);
        });
    }

    public void Archive(UserContext ctx, int orderId)
    {
        Require(ctx, "radiology.approve", "RadiologyOrder", orderId);
        Load(ctx,orderId);
        if (Db.Exec("UPDATE dbo.RadiologyOrders SET ArchivedAt=SYSUTCDATETIME() WHERE Id=@orderId AND Status=N'Approved' AND ArchivedAt IS NULL", new { orderId }) == 0)
            throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "ArchiveRad", "RadiologyOrder", orderId);
    }

    public DataTable PriorStudies(UserContext ctx, int patientId, int? excludeOrderId = null)
    {
        if (ctx.IsPatient) { if (ctx.PatientId != patientId) Deny(ctx, "radiology", "Patient", patientId); }
        else { Require(ctx, "radiology.view", "Patient", patientId); if (!IsRadStaff(ctx)) _patients.EnsureClinical(ctx, patientId); }
        return Db.Table(@"SELECT o.Id, o.AccessionNo, o.OrderedAt, o.PerformedAt, o.Status, rp.NameTr ProcTr, rp.NameEn ProcEn, rp.Modality,
 (SELECT TOP 1 i.Id FROM dbo.RadiologySeries s JOIN dbo.RadiologyImages i ON i.SeriesId=s.Id WHERE s.OrderId=o.Id ORDER BY s.SeriesNo, i.InstanceNo) FirstImageId
FROM dbo.RadiologyOrders o JOIN dbo.RadiologyProcedures rp ON rp.Id=o.ProcedureId
WHERE o.PatientId=@patientId AND (@ex IS NULL OR o.Id<>@ex) AND (@pat=0 OR o.Status=N'Approved') ORDER BY o.OrderedAt DESC", new { patientId, ex = excludeOrderId, pat = ctx.IsPatient ? 1 : 0 });
    }

    public dynamic Stats(UserContext ctx)
    {
        Require(ctx, "radiology.view");
        return Db.One<dynamic>(@"SELECT SUM(CASE WHEN Status IN (N'Requested',N'Scheduled') THEN 1 ELSE 0 END) Waiting, SUM(CASE WHEN Status IN (N'ImagesReady',N'Reporting') THEN 1 ELSE 0 END) ToReport,
 SUM(CASE WHEN Status=N'PendingApproval' THEN 1 ELSE 0 END) PendingApproval, SUM(CASE WHEN Status=N'Approved' AND ApprovedAt>=CAST(SYSUTCDATETIME() AS date) THEN 1 ELSE 0 END) ApprovedToday
FROM dbo.RadiologyOrders");
    }
}
