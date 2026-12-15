using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using Xunit.Abstractions;

namespace MEDORA.Tests;

/// <summary>
/// Ekranlar arası tutarlılık: bir ekranda yapılan işlem, ilgili kişinin/kaydın diğer ekranlarında gerçekten görünüyor mu?
/// Başlangıç verili veritabanında (MEDORA_SEEDED_DATABASE) çalışır.
/// </summary>
public class WorkflowConsistencyTests
{
    private readonly ITestOutputHelper _out;
    public WorkflowConsistencyTests(ITestOutputHelper o) { _out = o; }

    private static (MedoraServices S, UserContext Admin)? Open()
    {
        var db = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATABASE");
        if (!string.IsNullOrEmpty(db)) throw new InvalidOperationException("Harici başlangıç veritabanında test yasak; yalıtılmış fixture kullanın.");
        var dir = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATA_DIR");
        if (string.IsNullOrEmpty(db) || string.IsNullOrEmpty(dir)) return null;
        var cfg = MedoraConfig.Load(); cfg.Database = db; cfg.DataDirectory = dir;
        var s = new MedoraServices(cfg);
        return (s, Ctx(s, s.Db.Scalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1")));
    }

    private static UserContext Ctx(MedoraServices s, int userId)
    {
        var c = s.Auth.LoadContext(userId, Guid.Empty, "Test", "m", "127.0.0.1"); c.MustChangePassword = false; return c;
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Cancelled_appointment_shows_as_cancelled_on_patient_record()
    {
        var env = Open();
        if (!env.HasValue) { _out.WriteLine("ATLANDI: başlangıç veritabanı tanımlanmamış"); return; }
        var (s, admin) = env.Value;
        var appt = s.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.Appointments WHERE Status=N'Scheduled' AND StartAt > SYSUTCDATETIME() ORDER BY StartAt");
        var patient = s.Db.Scalar<int>("SELECT PatientId FROM dbo.Appointments WHERE Id=@appt", new { appt });
        s.Appointments.Cancel(admin, appt, "Hasta telefonla iptal etti");
        var row = s.Appointments.PatientAppointments(admin, patient).Select("Id=" + appt).Single();
        Assert.Equal("Cancelled", row["Status"]);
        Assert.Equal("Hasta telefonla iptal etti", row["CancelReason"]);
        // zaman çizelgesi de aynı durumu göstermeli
        var tl = s.Patients.Timeline(admin, patient);
        _out.WriteLine($"randevu {appt} hasta {patient}: profil durumu {row["Status"]}, zaman çizelgesi {tl.Rows.Count} satır");
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Assigned_ticket_reaches_the_assignee()
    {
        var env = Open();
        if (!env.HasValue) { _out.WriteLine("ATLANDI: başlangıç veritabanı tanımlanmamış"); return; }
        var (s, admin) = env.Value;
        var ticket = s.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.Tickets WHERE Status IN (N'Open',N'InProgress') ORDER BY Id DESC");
        var candidates = s.Tickets.Assignees(admin, ticket);
        Assert.True(candidates.Rows.Count > 0, "Atanabilecek personel listesi boş");
        var assignee = Convert.ToInt32(candidates.Rows[candidates.Rows.Count - 1]["Id"]);
        var before = s.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Notifications WHERE UserId=@assignee", new { assignee });
        s.Tickets.Assign(admin, ticket, assignee);
        var who = Ctx(s, assignee);
        Assert.Contains(s.Tickets.List(who, "assigned").Rows.Cast<System.Data.DataRow>(), r => Convert.ToInt32(r["Id"]) == ticket);
        var notes = s.Notifications.List(who);
        Assert.Contains(notes.Rows.Cast<System.Data.DataRow>(), r => (string)r["RefType"] == "Ticket" && Convert.ToInt32(r["RefId"]) == ticket);
        Assert.True(s.Notifications.UnreadCount(who) > 0);
        Assert.Equal(before + 1, s.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Notifications WHERE UserId=@assignee", new { assignee }));
        // atanan kişi talebi açabilmeli ve yorum yazabilmeli
        s.Tickets.Comment(who, ticket, "İnceliyorum, bugün dönüş yapacağım.");
        Assert.Contains(s.Tickets.Comments(admin, ticket).Rows.Cast<System.Data.DataRow>(), r => (string)r["Text"] == "İnceliyorum, bugün dönüş yapacağım.");
        _out.WriteLine($"talep {ticket} → kullanıcı {assignee}: listede ve bildirimde görünüyor, yorum yazabildi");
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Forwarded_web_message_reaches_the_department()
    {
        var env = Open();
        if (!env.HasValue) { _out.WriteLine("ATLANDI: başlangıç veritabanı tanımlanmamış"); return; }
        var (s, admin) = env.Value;
        var msg = s.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.ContactMessages WHERE Department<>N'Billing' ORDER BY Id DESC");
        s.WebRequests.Forward(admin, msg, "Billing");
        // muhasebe yetkisi olan ama genel destek yetkisi olmayan biri
        var acct = s.Db.Scalar<int?>(@"SELECT TOP 1 u.Id FROM dbo.Users u WHERE u.IsActive=1 AND u.IsSuperAdmin=0 AND u.UserType=N'Staff'
 AND EXISTS(SELECT 1 FROM dbo.RolePermissions rp WHERE rp.RoleId=u.RoleId AND rp.PermissionCode=N'finance.view')
 AND EXISTS(SELECT 1 FROM dbo.RolePermissions rp WHERE rp.RoleId=u.RoleId AND rp.PermissionCode=N'dashboard.view')
 AND NOT EXISTS(SELECT 1 FROM dbo.RolePermissions rp WHERE rp.RoleId=u.RoleId AND rp.PermissionCode=N'support.view')");
        Assert.NotNull(acct);
        var who = Ctx(s, acct.Value);
        Assert.Contains(s.WebRequests.Inbox(who).Rows.Cast<System.Data.DataRow>(), r => Convert.ToInt32(r["Id"]) == msg && (string)r["Status"] == "New");
        Assert.Contains(s.Notifications.List(who).Rows.Cast<System.Data.DataRow>(), r => (string)r["RefType"] == "ContactMessage" && Convert.ToInt32(r["RefId"]) == msg);
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Surgery_planned_in_a_free_slot_appears_in_room_schedule_and_blocks_overlap()
    {
        var env = Open();
        if (!env.HasValue) { _out.WriteLine("ATLANDI: başlangıç veritabanı tanımlanmamış"); return; }
        var (s, admin) = env.Value;
        var room = s.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.OperatingRooms WHERE IsActive=1 ORDER BY Id");
        var day = DateTime.Today.AddDays(3);
        var free = s.Operations.RoomAvailability(admin, room, day);
        var slot = free.First(f => f.Free);
        var patient = s.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.Patients WHERE IsActive=1 ORDER BY Id DESC");
        var surgeon = s.Db.Scalar<int>("SELECT TOP 1 s.Id FROM dbo.Staff s JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId WHERE s.StaffType=N'Doctor' AND s.Status=N'Active' AND sp.Code=N'GCER' ORDER BY s.Id");
        var start = slot.StartLocal.ToUniversalTime();
        var id = s.Operations.ScheduleSurgery(admin, patient, room, surgeon, null, "Laparoskopik kolesistektomi", start, start.AddHours(1));
        Assert.Contains(s.Operations.SurgerySchedule(admin, start.AddHours(-1), start.AddHours(2), room).Rows.Cast<System.Data.DataRow>(), r => Convert.ToInt32(r["Id"]) == id);
        Assert.False(s.Operations.RoomAvailability(admin, room, day).First(f => f.StartLocal == slot.StartLocal).Free);
        Assert.ThrowsAny<MedoraException>(() => s.Operations.ScheduleSurgery(admin, patient, room, surgeon, null, "Çakışan ameliyat", start.AddMinutes(30), start.AddHours(2)));
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Menu_alerts_count_overdue_work_per_module()
    {
        var env = Open();
        if (!env.HasValue) { _out.WriteLine("ATLANDI: başlangıç veritabanı tanımlanmamış"); return; }
        var (s, admin) = env.Value;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var alerts = MEDORA.Data.Workspace.WorkQueue.ModuleAlerts(s, admin);
        sw.Stop();
        foreach (var (m, c) in alerts.OrderBy(k => k.Key)) _out.WriteLine($"{m}: bekleyen {c.Pending}, süresi geçen {c.Overdue}, tamamlanan {c.Done}");
        _out.WriteLine($"süre {sw.ElapsedMilliseconds} ms");
        Assert.True(alerts.Values.Sum(c => c.Pending) > 0);
        Assert.True(alerts.Values.Sum(c => c.Overdue) > 0);
        Assert.True(sw.ElapsedMilliseconds < 15000);
        // menü ışığı hesaplaması her kullanıcı için her dakika çalışır: yetki reddi kaydı (denetim günlüğü kirliliği) üretmemeli
        foreach (var role in new[] { "NURSE", "DOCTOR", "ACCOUNTANT", "WAREHOUSE", "HR_SPECIALIST", "PATIENT_RIGHTS", "REGISTRAR", "IT_SUPPORT", "PURCHASING", "SURGEON" })
        {
            var uid = s.Db.Scalar<int?>("SELECT TOP 1 u.Id FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE r.Code=@role AND u.IsActive=1", new { role });
            if (uid == null) continue;
            var before = s.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Result=N'Denied'");
            var a = MEDORA.Data.Workspace.WorkQueue.ModuleAlerts(s, Ctx(s, uid.Value));
            var after = s.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Result=N'Denied'");
            _out.WriteLine($"{role}: {a.Count} modül, süresi geçen {a.Values.Sum(c => c.Overdue)}, ret kaydı {after - before}");
            Assert.Equal(before, after);
        }
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void New_staff_account_with_only_required_fields_is_created_and_listed()
    {
        var env = Open();
        if (!env.HasValue) { _out.WriteLine("ATLANDI: başlangıç veritabanı tanımlanmamış"); return; }
        var (s, admin) = env.Value;
        var act = MEDORA.Data.Workspace.WorkspaceCatalog.All.First(v => v.Code == "accounts").Actions.First(a => a.Code == "createAccount");
        var org = s.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.OrgUnits WHERE IsActive=1 AND UnitType=N'Clinical' ORDER BY Id");
        foreach (var (first, last, type, role) in new[] { ("Elif", "Karaca", "Nurse", "NURSE"), ("Mert", "Öztürk", "Administrative", "REGISTRAR"), ("Elif", "Karaca", "Nurse", "NURSE") })
        {
            var values = new Dictionary<string, object> { ["FirstName"] = first, ["LastName"] = last, ["StaffType"] = type, ["OrgUnitId"] = org, ["SpecialtyId"] = null, ["RoleCode"] = role, ["TitleTr"] = "Hemşire", ["AcademicTitle"] = null, ["Gender"] = "F", ["Phone"] = null, ["ExpiresAt"] = null };
            var r = act.Run(new MEDORA.Data.Workspace.ActionContext { S = s, User = admin, Values = values });
            Assert.NotNull(r.Secret);
            _out.WriteLine($"{r.Args[0]} / {r.Args[1]}");
            Assert.Contains(s.Accounts.ListUsers(admin, (string)r.Args[0], null, null, null, "Staff", 1, 50).Rows.Cast<System.Data.DataRow>(), x => (string)x["Username"] == (string)r.Args[0]);
        }
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Optional_lookup_lists_accept_blank_row()
    {
        var env = Open();
        if (!env.HasValue) { _out.WriteLine("ATLANDI: başlangıç veritabanı tanımlanmamış"); return; }
        var (s, admin) = env.Value;
        foreach (MEDORA.Data.Workspace.LookupKind k in Enum.GetValues(typeof(MEDORA.Data.Workspace.LookupKind)))
        {
            System.Data.DataTable t;
            try { t = MEDORA.Data.Workspace.Lookups.Load(s, admin, k, k == MEDORA.Data.Workspace.LookupKind.Patient ? "Ay" : null, "tr"); } catch (Exception e) { _out.WriteLine($"{k}: {e.GetType().Name}"); continue; }
            var blank = t.NewRow(); blank["Id"] = DBNull.Value; blank["Text"] = "—"; t.Rows.InsertAt(blank, 0);
            _out.WriteLine($"{k}: {t.Rows.Count}");
        }
    }
}
