using System.Data;
using System.Text.RegularExpressions;
using MEDORA.Core.Imaging;
using MEDORA.Core.Localization;
using MEDORA.Core.Security;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;

namespace MEDORA.Tests;

/// <summary>
/// Masaüstü (WinForms) katmanının arayüzden bağımsız doğrulaması: kaynak koddaki her çeviri anahtarı TR/EN sözlükte,
/// özel ekranların gösterdiği her sütunun başlığı var, hasta sekmesi / muayene eylemleri test veritabanında gerçekten çalışıyor.
/// (WinForms pencerelerinin kendisi bu ortamda çalıştırılamaz; bkz. Test_Sonuclari.)
/// </summary>
[Collection("db")]
public class DesktopTests
{
    private readonly TestEnv E;
    public DesktopTests(TestEnv env) { E = env; }

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "MEDORA.sln"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("MEDORA.sln");
    }

    private static readonly Regex KeyLiteral = new("\"((?:d|msg|kpi|a|f|col|v|mod|common|err|web|st|opt|role|grp|set|health|perm|app|wiz)\\.[A-Za-z0-9_.]+)\"", RegexOptions.Compiled);

    private static readonly HashSet<string> Perm = Catalog.AllPermissions().ToHashSet();

    [Fact]
    public void Every_translation_key_in_desktop_source_exists_in_both_languages()
    {
        var missing = new SortedSet<string>();
        var files = Directory.EnumerateFiles(Path.Combine(Root(), "src", "MEDORA.Desktop"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(Root(), "src", "MEDORA.Data", "Workspace"), "*.cs"));
        foreach (var file in files)
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            foreach (Match m in KeyLiteral.Matches(File.ReadAllText(file)))
            {
                var k = m.Groups[1].Value;
                if (k.EndsWith(".") || Perm.Contains(k)) continue; // önek birleştirme ("mod." + kod) aşağıdaki testte ayrıca denetlenir
                if (!L.Has(k)) missing.Add($"{k}  ({Path.GetFileName(file)})");
            }
        }
        Assert.True(missing.Count == 0, "Eksik anahtarlar:\n" + string.Join("\n", missing));
        // iki dilde de boş olmayan karşılık
        var empty = L.Keys.Where(k => string.IsNullOrWhiteSpace(L.Get("tr", k)) || string.IsNullOrWhiteSpace(L.Get("en", k))).ToList();
        Assert.True(empty.Count == 0, string.Join("\n", empty));
    }

    [Fact]
    public void Dynamic_desktop_keys_are_localized()
    {
        var keys = new List<string>();
        keys.AddRange(new[] { "ImagesReady", "Reporting", "Approved", "Archived" }.Select(s => "d.wf." + s));
        keys.AddRange(new[] { "Database", "Web", "Disk", "Backup", "Encryption", "Errors24h" }.Select(s => "health." + s));
        keys.AddRange(SystemService.EditableSettings.Select(s => "set." + s));
        keys.AddRange(Catalog.Modules.SelectMany(m => m.Actions).Distinct().Select(a => "perm." + a));
        keys.AddRange(Catalog.Modules.Select(m => "mod." + m.Code));
        keys.AddRange(Catalog.Groups.Select(g => "grp." + g.Code));
        keys.AddRange(new[] { "patientsToday", "appointmentsToday", "occupancy", "erActive", "radPending", "labPending", "revenueToday", "openTickets", "criticalStock", "activeUsers" }.Select(s => "kpi." + s));
        keys.AddRange(new[] { "Doctor", "Nurse", "Technician", "Pharmacist", "Administrative", "Support", "IT", "Executive" }.Select(s => WorkspaceCatalogTests.ChoiceKey(s)));
        keys.AddRange(new[] { "Open", "Assigned", "Closed", "Active", "Inactive", "Locked", "Failed" }.Select(s => WorkspaceCatalogTests.ChoiceKey(s)));
        var missing = keys.Where(k => !L.Has(k)).ToList();
        Assert.True(missing.Count == 0, "Eksik:\n" + string.Join("\n", missing));
    }

    private static readonly HashSet<string> HiddenAlways = new() { "Id", "RowVer", "TotalCount" };
    private static void Columns(DataTable t, SortedSet<string> missing, string where, params string[] hidden)
    {
        foreach (DataColumn c in t.Columns)
        {
            var n = c.ColumnName;
            if (HiddenAlways.Contains(n) || hidden.Contains(n) || (n.EndsWith("Id") && n.Length > 2) || c.DataType == typeof(byte[])) continue;
            if (!L.Has("col." + n)) missing.Add($"col.{n}  ({where})");
        }
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli.")]
    public void Custom_desktop_screens_load_with_localized_columns_on_training_database()
    {
        var db = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATABASE");
        if (!string.IsNullOrEmpty(db)) throw new InvalidOperationException("Harici başlangıç veritabanında test yasak; yalıtılmış fixture kullanın.");
        var dir = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATA_DIR");
        if (string.IsNullOrEmpty(db) || string.IsNullOrEmpty(dir)) { Console.WriteLine("ATLANDI: MEDORA_SEEDED_DATABASE tanımlı değil"); return; }
        var cfg = MedoraConfig.Load(); cfg.Database = db; cfg.DataDirectory = dir;
        var s = new MedoraServices(cfg);
        var admin = s.Auth.LoadContext(s.Db.Scalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1"), Guid.Empty, "Test", "m", "127.0.0.1");
        admin.MustChangePassword = false;
        var m = new SortedSet<string>();

        // Genel bakış
        Assert.NotEmpty(s.Dashboard.Kpis(admin));
        Columns(s.Dashboard.UpcomingQueue(admin), m, "dashboard");
        Columns(s.Dashboard.RecentOperations(admin), m, "dashboard");
        var weekly = s.Dashboard.WeeklyActivity(admin); Assert.Equal(7, weekly.Rows.Count);
        var studies = s.Dashboard.RecentStudies(admin);
        Assert.True(studies.Rows.Count > 0);
        Assert.True(Png.IsPng(s.Radiology.Preview(admin, (int)studies.Rows[0]["FirstImageId"])) || s.Radiology.Preview(admin, (int)studies.Rows[0]["FirstImageId"]).Length > 0);
        Assert.True(s.Dashboard.UserDistribution(admin).Rows.Count > 0);
        Assert.Contains(s.System.Health(admin, false), h => h.Component == "Database" && h.Ok);

        // Hasta sekmesi: radyoloji tetkiki ve laboratuvar istemi olan bir hasta
        var pid = s.Db.Scalar<int>("SELECT TOP 1 o.PatientId FROM dbo.RadiologyOrders o WHERE EXISTS (SELECT 1 FROM dbo.LabOrders l WHERE l.PatientId=o.PatientId) AND EXISTS (SELECT 1 FROM dbo.Examinations e WHERE e.PatientId=o.PatientId) ORDER BY o.Id");
        Assert.NotNull(s.Patients.Get(admin, pid));
        Columns(s.Patients.Timeline(admin, pid), m, "patient.timeline", "Extra");
        Columns(s.Appointments.PatientAppointments(admin, pid), m, "patient.appointments");
        var exams = s.Clinical.PatientExams(admin, pid); Columns(exams, m, "patient.exams");
        Columns(s.Lab.PatientOrders(admin, pid), m, "patient.lab");
        var prior = s.Radiology.PriorStudies(admin, pid); Columns(prior, m, "patient.radiology");
        Columns(s.Clinical.PatientPrescriptions(admin, pid), m, "patient.rx");
        Columns(s.Finance.PatientInvoices(admin, pid), m, "patient.invoices");
        Columns(s.Patients.Documents(admin, pid), m, "patient.documents");
        Columns(s.Patients.Allergies(admin, pid), m, "patient.allergies");
        Columns(s.Patients.History(admin, pid), m, "patient.history");
        Columns(s.Clinical.Vitals(admin, pid, 20), m, "patient.vitals");

        // Muayene ekranı
        var examId = (int)exams.Rows[0]["Id"];
        var e = (IDictionary<string, object>)s.Clinical.GetExam(admin, examId);
        foreach (var k in new[] { "PatientId", "RowVer", "Status", "SpecTr", "SpecEn", "DoctorName", "StartedAt", "SignedAt", "SpecialtyId", "TemplateData", "Complaint", "History", "Findings", "DiagnosisCode", "DiagnosisText", "PlanText", "PatientSummary" })
            Assert.True(e.ContainsKey(k), "GetExam sütunu: " + k);
        Assert.NotNull(s.Clinical.TemplateFor((int)e["SpecialtyId"]));
        Columns(s.Clinical.Addenda(admin, examId), m, "exam.addenda", "Text");

        // PACS
        var orderId = s.Db.Scalar<int>("SELECT TOP 1 s.OrderId FROM dbo.RadiologySeries s JOIN dbo.RadiologyImages i ON i.SeriesId=s.Id WHERE i.Format=N'DICOM' ORDER BY s.OrderId");
        var o = (IDictionary<string, object>)s.Radiology.Order(admin, orderId);
        foreach (var k in new[] { "PatientId", "Status", "ArchivedAt", "AccessionNo", "LastName", "FirstName", "BirthDate", "PatientNo", "Gender", "ProcTr", "ProcEn", "Modality", "PerformedAt", "OrderedAt", "OrderedByName", "Priority", "BodyPart", "ClinicalInfo", "TechnicianName", "ApprovedByName" })
            Assert.True(o.ContainsKey(k), "Order sütunu: " + k);
        var imgs = s.Radiology.Images(admin, orderId);
        var dicom = imgs.First(i => i.Format == "DICOM");
        var frame = s.Radiology.Render(admin, dicom.Id, 0, dicom.WindowCenter, dicom.WindowWidth);
        Assert.True(frame.Width > 0 && frame.Pixels.Length == frame.Width * frame.Height * frame.Channels);
        var narrow = s.Radiology.Render(admin, dicom.Id, 0, dicom.WindowCenter, 1); // W/L değişince piksel değerleri değişir
        Assert.NotEqual(frame.Pixels, narrow.Pixels);
        Columns(s.Radiology.Reports(admin, orderId), m, "pacs.reports", "Findings", "Impression");
        Columns(s.Radiology.PriorStudies(admin, (int)o["PatientId"], orderId), m, "pacs.prior");

        // Laboratuvar sonuç ekranı
        var labId = s.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.LabOrders WHERE Status=N'Approved' ORDER BY Id");
        var lo = (IDictionary<string, object>)s.Lab.Order(admin, labId);
        foreach (var k in new[] { "Status", "SampleNo", "PatientName", "PatientNo", "Gender", "SampleType", "OrderedByName", "OrderedAt" }) Assert.True(lo.ContainsKey(k), "Lab sütunu: " + k);
        Columns(s.Lab.Results(admin, labId), m, "lab.results", "ValueNumeric", "ValueText", "RefLow", "RefHigh", "Version");
        Assert.True(L.Has("col.Value") && L.Has("col.Reference"));

        // Hesap yönetimi
        var sum = (IDictionary<string, object>)s.Accounts.Summary(admin);
        foreach (var k in new[] { "TotalStaff", "ActiveStaff", "InactiveStaff", "Groups", "Departments", "ClinicalDepartments", "SuperAdmins", "PendingRequests" }) Assert.True(sum.ContainsKey(k));
        Assert.Equal(1, Convert.ToInt32(sum["SuperAdmins"]));
        var org = s.Accounts.OrgTree(admin); Assert.True(org.Rows.Count > 50);
        var clinic = (int)org.Select("UnitType='Clinical'")[0]["Id"];
        var inOrg = s.Accounts.ListUsers(admin, null, clinic, null, null, "Staff", 1, 500);
        Assert.True(inOrg.Rows.Count > 0 && inOrg.Rows.Count < s.Accounts.ListUsers(admin, null, null, null, null, "Staff", 1, 500).Rows.Count);
        Columns(inOrg, m, "accounts", "TotalCount", "RoleCode", "PatientNo", "TitleEn");
        Columns(s.Accounts.Groups(admin), m, "accounts.groups");
        var uid = (int)inOrg.Rows[0]["Id"];
        var u = (IDictionary<string, object>)s.Accounts.GetUser(admin, uid);
        foreach (var k in new[] { "AcademicTitle", "FirstName", "LastName", "IsActive", "LockoutUntil", "IsSuperAdmin", "MustChangePassword", "Username", "Email", "SicilNo", "OrgTr", "OrgEn", "TitleTr", "TitleEn", "RoleTr", "RoleEn", "Phone", "PhoneExt", "CreatedAt", "LastLoginAt", "ExpiresAt" })
            Assert.True(u.ContainsKey(k), "GetUser sütunu: " + k);
        Columns(s.Accounts.EffectivePermissions(admin, uid), m, "accounts.perms", "ModuleCode", "ActionCode", "Code");
        Columns(s.Accounts.UserGroups(admin, uid), m, "accounts.userGroups");
        Columns(s.Accounts.Sessions(admin, uid), m, "accounts.sessions");

        // Rapor merkezi: her rapor çalışır, xlsx ve pdf üretilir
        var bad = new List<string>();
        foreach (var r in s.Reports.Available(admin))
        {
            try { Columns(s.Reports.Run(admin, r.Code, DateTime.UtcNow.AddDays(-60), DateTime.UtcNow.AddDays(1)), m, "report." + r.Code); }
            catch (Exception ex) { bad.Add($"{r.Code}: {ex.Message}"); }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
        var first = s.Reports.Available(admin).First().Code;
        var xlsx = s.Reports.ExportXlsx(admin, first, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow);
        Assert.Equal((byte)'P', xlsx[0]); Assert.Equal((byte)'K', xlsx[1]);
        var pdf = s.Reports.ExportPdf(admin, first, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));

        // Canlı destek ve sistem
        Columns(s.Support.Conversations(admin), m, "support");
        var conv = s.Support.Conversations(admin);
        if (conv.Rows.Count > 0) Columns(s.Support.Messages(admin, (int)conv.Rows[0]["Id"]), m, "support.messages", "Text", "SenderKind");
        var settings = s.System.Settings(admin);
        Assert.All(SystemService.EditableSettings, k => Assert.True(settings.ContainsKey(k), "ayar yok: " + k));

        Assert.True(m.Count == 0, "Eksik sütun başlıkları:\n" + string.Join("\n", m));
    }

    private ActionResult Run(UserContext u, string code, DataRow row, Dictionary<string, object> values, ActionDef[] set = null)
    {
        var a = (set ?? WorkspaceCatalog.PatientRecordActions()).Single(x => x.Code == code);
        Assert.True(u.Has(a.Permission), $"{code}: {a.Permission} yetkisi yok");
        return a.Run(new ActionContext { S = E.S, User = u, Row = row, Values = values, Lang = "tr" });
    }

    [Fact]
    public void Patient_tab_and_exam_actions_run_against_services()
    {
        var doc = E.Doctor; var nurse = E.Nurse; var reg = E.Registrar;
        var pid = E.NewPatient();
        var appt = E.Appointment(doc, pid, 6, 16, 45);
        var row = WorkspaceCatalog.ContextRow(pid, pid);

        // kayıt güncelleme (sürüm denetimli), dinamik alanlar mevcut değerlerle dolar
        var edit = WorkspaceCatalog.PatientRecordActions().Single(a => a.Code == "editPatient");
        var proto = new ActionContext { S = E.S, User = reg, Row = row };
        var fields = edit.DynamicFields(proto);
        var vals = new Dictionary<string, object>(proto.Values);
        foreach (var field in fields) vals[field.Name] = field.Default?.Invoke(row);
        vals["City"] = "Eskişehir";
        Run(reg, "editPatient", row, vals);
        Assert.Equal("Eskişehir", E.S.Patients.Get(reg, pid).City);
        vals["City"] = "Ankara";
        Assert.Throws<ConcurrencyException>(() => Run(reg, "editPatient", row, vals));
        Assert.Equal("Eskişehir", E.S.Patients.Get(reg, pid).City);

        // muayene: hekim kendi randevusu üzerinden başlatır, istemler muayeneye bağlanır
        var examId = E.S.Clinical.StartExam(doc, pid, appt);
        var erow = WorkspaceCatalog.ContextRow(examId, pid, examId);
        var orders = WorkspaceCatalog.ExamOrderActions();
        Run(doc, "vitals", erow, new() { ["Pulse"] = 78, ["Systolic"] = 120, ["Diastolic"] = 80, ["Temperature"] = 36.6m, ["SpO2"] = 98 }, orders);
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Vitals WHERE PatientId=@pid AND ExamId=@examId", new { pid, examId }));
        var tests = E.S.Lab.Tests().Rows.Cast<DataRow>().Take(2).Select(r => (int)r["Id"]).ToArray();
        Run(doc, "orderLab", erow, new() { ["TestIds"] = tests, ["Priority"] = "Routine" }, orders);
        Assert.Equal(examId, E.S.Db.Scalar<int>("SELECT TOP 1 ExamId FROM dbo.LabOrders WHERE PatientId=@pid", new { pid }));
        var proc = (int)E.S.Radiology.Procedures().Rows[0]["Id"];
        Run(doc, "orderRad", erow, new() { ["ProcedureId"] = proc, ["Priority"] = "Urgent", ["ClinicalInfo"] = "Kontrol" }, orders);
        if (E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Medications") < 2)
            E.S.Db.Exec(@"INSERT dbo.Medications(Code,Name,ActiveIngredient,Form,Strength,Unit,CriticalLevel,UnitPrice) VALUES
(N'TST-001',N'Test İlaç A',N'Etken A',N'Tablet',N'500 mg',N'Kutu',5,10),(N'TST-002',N'Test İlaç B',N'Etken B',N'Şurup',N'100 ml',N'Şişe',5,12)");
        var meds = E.S.Clinical.Medications().Rows.Cast<DataRow>().Take(2).Select(r => (int)r["Id"]).ToArray();
        var rx = Run(doc, "prescribe", erow, new() { ["MedicationId"] = meds[0], ["Dosage"] = "1 tablet", ["Frequency"] = "2x1", ["Days"] = 5, ["Quantity"] = 1, ["MedicationId2"] = meds[1], ["Dosage2"] = "5 ml", ["Frequency2"] = "3x1", ["Days2"] = 3, ["Quantity2"] = 1 }, orders);
        Assert.Equal("msg.rxCreated", rx.MessageKey);
        Assert.Equal(2, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.PrescriptionItems i JOIN dbo.Prescriptions p ON p.Id=i.PrescriptionId WHERE p.PatientId=@pid AND p.ExamId=@examId", new { pid, examId }));

        // hekim: alerji ve öykü; hemşire: vital (hasta kartından)
        Run(doc, "addAllergy", row, new() { ["Allergen"] = "Penisilin", ["Severity"] = "Severe" });
        Run(doc, "addHistory", row, new() { ["HistoryType"] = "Chronic", ["Description"] = "Hipertansiyon" });
        Assert.Equal(1, E.S.Patients.Allergies(doc, pid).Rows.Count);
        Assert.Equal(1, E.S.Patients.History(doc, pid).Rows.Count);

        // belge yükle → indir → sil
        var png = Png.Encode(new Png.Image { Width = 2, Height = 2, Channels = 1, Pixels = new byte[] { 0, 255, 255, 0 } });
        Run(doc, "uploadDocument", row, new() { ["Title"] = "Onam", ["Category"] = "Consent", ["File"] = ("onam.png", png), ["VisibleToPatient"] = false });
        var docs = E.S.Patients.Documents(doc, pid);
        var drow = docs.Rows[0];
        var dl = Run(doc, "downloadDocument", drow, new(), WorkspaceCatalog.DocumentActions());
        Assert.Equal(png, dl.File.Value.Data);
        Assert.False(doc.Has("documents.delete")); // hekim belge silemez; silme yetkili kullanıcıyla
        Run(E.Admin, "deleteDocument", drow, new(), WorkspaceCatalog.DocumentActions());
        Assert.Equal(0, E.S.Patients.Documents(doc, pid).Rows.Count);

        // randevu (hasta kartından) ve konsültasyon
        E.EnsureSchedule(doc.StaffId.Value);
        var day = DateTime.Today.AddDays(9); while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(1);
        var slot = E.S.Appointments.AvailableSlots(doc.StaffId.Value, day).First(x => x.Available);
        Run(reg, "bookForPatient", row, new() { ["DoctorId"] = doc.StaffId.Value, ["Day"] = day, ["Slot"] = slot.StartLocal });
        Run(doc, "consultFromRecord", erow, new() { ["SpecialtyId"] = E.Spec("DAH"), ["Question"] = "Değerlendirme", ["Urgency"] = "Routine" }, orders);

        // kimlik numarası görüntüleme: yalnız düzenleme yetkisiyle ve işlem geçmişine yazılarak
        Assert.Equal("msg.noIdNumber", Run(reg, "revealId", row, new()).MessageKey);
        var withId = E.S.Patients.Register(reg, new PatientInput { FirstName = "Kimlik", LastName = "Deneme" + pid, BirthDate = new DateTime(1990, 5, 5), Gender = "F", Phone = "05009998877", IdNumber = "10000000146" }, true);
        var reveal = Run(reg, "revealId", WorkspaceCatalog.ContextRow(withId, withId), new());
        Assert.Equal("10000000146", reveal.Secret);
        Assert.True(E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Action=N'RevealIdNumber' AND EntityId=@id", new { id = withId.ToString() }) >= 1);
    }

    [Fact]
    public void Quick_access_keeps_only_permitted_modules_and_persists()
    {
        var nurse = E.Nurse;
        E.S.Auth.SavePreferences(nurse, quickAccess: "patients,nursing,accounts,system,olmayan,nursing");
        Assert.Equal("patients,nursing", nurse.QuickAccess);
        var reloaded = E.S.Auth.LoadContext(E.UserId("nurse"), Guid.Empty, "Test", "test", "127.0.0.1");
        Assert.Equal("patients,nursing", reloaded.QuickAccess);
    }

    [Fact]
    public void Maintenance_jobs_create_local_reminders_once()
    {
        var doc = E.Doctor;
        var pid = E.NewPatient();
        E.EnsureSchedule(doc.StaffId.Value);
        E.S.Db.Exec("DELETE dbo.Notifications WHERE UserId=@u AND Kind=N'Reminder'", new { u = doc.UserId });
        var at = DateTime.UtcNow.AddHours(3);
        at = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute / 15 * 15, 7);
        // hatırlatma penceresi (24 saat) içinde, takvim dışında olabileceği için doğrudan kayıt
        E.S.Db.Exec(@"INSERT dbo.Appointments(PatientId,DoctorId,SpecialtyId,StartAt,EndAt,Status,Source,CreatedBy)
SELECT @pid, @d, s.SpecialtyId, @at, DATEADD(minute,15,@at), N'Scheduled', N'Desktop', 1 FROM dbo.Staff s WHERE s.Id=@d", new { pid, d = doc.StaffId, at });
        var first = MaintenanceJobs.RunOnce(E.S, "Test");
        Assert.True(first.Reminders >= 1);
        MaintenanceJobs.RunOnce(E.S, "Test");
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Notifications WHERE UserId=@u AND Kind=N'Reminder'", new { u = doc.UserId })); // hekime günde tek özet
    }
}
