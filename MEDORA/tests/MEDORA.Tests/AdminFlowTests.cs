using System.Data;
using System.IO;
using ClosedXML.Excel;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Tests;

[Collection("db")]
public class AdminFlowTests
{
    private readonly TestEnv E;
    public AdminFlowTests(TestEnv env) { E = env; }

    [Fact]
    public void Hr_onboarding_opens_it_ticket_and_it_creates_account()
    {
        var hr = E.HrSpecialist; var it = E.ItManager;
        var (staffId, ticketId) = E.S.Hr.Onboard(hr, "Deniz", "Kaya", "Nurse", E.Org("SVC-SERV"), null, "Hemşire", null, "F", DateTime.Today);
        Assert.Equal("Pending", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Staff WHERE Id=@staffId", new { staffId }));
        var t = E.S.Tickets.Get(it, ticketId);
        Assert.Equal("Onboarding", (string)t.Category);
        Assert.Equal(E.Org("ADM-BT"), (int)t.TargetOrgUnitId);
        // İK uzmanı hesap açamaz
        Assert.Throws<ForbiddenException>(() => E.S.Accounts.CreateAccountForStaff(hr, staffId, "NURSE"));
        var acc = E.S.Accounts.CreateAccountForStaff(it, staffId, "NURSE");
        Assert.StartsWith("deniz.kaya", acc.Username);
        Assert.EndsWith("@medora.com.tr", acc.Email);
        Assert.Equal("Active", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Staff WHERE Id=@staffId", new { staffId }));
        Assert.True(E.S.Db.Scalar<bool>("SELECT MustChangePassword FROM dbo.Users WHERE Id=@UserId", new { acc.UserId }));
        Assert.Contains(E.S.Tickets.Comments(it, ticketId).Rows.Cast<DataRow>(), r => ((string)r["Text"]).Contains(acc.Username));
        Assert.Equal("err.duplicate", Assert.Throws<MedoraException>(() => E.S.Accounts.CreateAccountForStaff(it, staffId, "NURSE")).Key);
        // Geçici parola veritabanında açık metin olarak yok
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE PasswordHash LIKE @p", new { p = "%" + acc.TempPassword + "%" }));
    }

    [Fact]
    public void Ticket_visibility_is_scoped_and_status_rules_apply()
    {
        var nurse = E.Nurse; var doc = E.Doctor; var sup = E.ItSupport; var bio = E.Biomed;
        var id = E.S.Tickets.Create(nurse, "Computer", "Normal", "Yazıcı çalışmıyor", "Servis yazıcısı kağıt sıkıştırıyor");
        Assert.NotNull(E.S.Tickets.Get(nurse, id));
        Assert.NotNull(E.S.Tickets.Get(sup, id));
        Assert.Throws<NotFoundException>(() => E.S.Tickets.Get(doc, id));        // başka kullanıcı: IDOR engeli
        Assert.Throws<NotFoundException>(() => E.S.Tickets.Get(bio, id));        // başka birim
        Assert.DoesNotContain(E.S.Tickets.List(doc, "all").Rows.Cast<DataRow>(), r => (int)r["Id"] == id);
        Assert.Equal("err.ticket.resolution", Assert.Throws<ValidationException>(() => E.S.Tickets.SetStatus(sup, id, "Resolved", null)).Key);
        E.S.Tickets.SetStatus(sup, id, "InProgress");
        E.S.Tickets.SetStatus(sup, id, "Resolved", "Kağıt yolu temizlendi");
        Assert.Equal(sup.UserId,E.S.Db.Scalar<int>("SELECT ResolvedBy FROM dbo.Tickets WHERE Id=@id",new {id}));
        E.S.Tickets.SetStatus(nurse, id, "Closed");
        Assert.Equal("Closed", (string)E.S.Tickets.Get(nurse, id).Status);
        // SLA aşımı eskalasyonu
        var late = E.S.Tickets.Create(nurse, "Network", "Low", "Ağ yavaş", "Serviste ağ yavaş");
        E.S.Db.Exec("UPDATE dbo.Tickets SET DueAt=DATEADD(hour,-1,SYSUTCDATETIME()) WHERE Id=@late", new { late });
        Assert.True(E.S.Tickets.EscalateOverdue() >= 1);
        var row = E.S.Tickets.Get(sup, late);
        Assert.Equal(1, (int)row.EscalationLevel);
        Assert.Equal("Normal", (string)row.Priority);
        E.S.Tickets.EscalateOverdue();
        Assert.Equal(1, (int)E.S.Tickets.Get(sup, late).EscalationLevel); // 4 saat içinde tekrar eskale olmaz
    }

    [Fact]
    public void Cms_draft_publish_core_page_and_safe_markup()
    {
        var web = E.WebAdmin; var comm = E.Communications;
        var title = "Test Sayfa " + Guid.NewGuid().ToString("N")[..6];
        var id = E.S.Web.SavePage(web, null, null, "Visitor", title, "Test page", "Merhaba <script>alert(1)</script> **kalın**", "Hello", null, null);
        var slug = E.S.Db.Scalar<string>("SELECT Slug FROM dbo.WebPages WHERE Id=@id", new { id });
        Assert.Null(E.S.Web.PublicPage(slug));                       // taslak yayında görünmez
        Assert.Throws<ForbiddenException>(() => E.S.Web.PublishPage(E.Doctor, id, true)); // web yetkisi olmayan kullanıcı yayınlayamaz
        E.S.Web.PublishPage(comm, id, true);
        Assert.NotNull(E.S.Web.PublicPage(slug));
        var html = E.S.Web.Preview("Merhaba <script>alert(1)</script> **kalın** [x](javascript:alert(1))");
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("href=\"javascript", html);
        Assert.Contains("<strong>kalın</strong>", html);
        // düzenleme yeni revizyon üretir ve yeniden onay ister
        E.S.Web.SavePage(web, id, slug, "Visitor", title, "Test page", "Yeni metin", "New text", null, null);
        Assert.Equal("Draft", E.S.Db.Scalar<string>("SELECT Status FROM dbo.WebPages WHERE Id=@id", new { id }));
        Assert.Equal(2, E.S.Web.PageRevisions(web, id).Rows.Count);
        // çekirdek sayfa yayından kaldırılamaz
        var core = E.S.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.WebPages WHERE IsCore=1");
        Assert.Equal("err.coreContent", Assert.Throws<MedoraException>(() => E.S.Web.PublishPage(comm, core, false)).Key);
        // eşzamanlı düzenleme: eski sürüm damgası reddedilir
        var rv = E.S.Db.Scalar<byte[]>("SELECT RowVer FROM dbo.WebPages WHERE Id=@id", new { id });
        E.S.Web.SavePage(web, id, slug, "Visitor", title, "Test page", "Bir", "One", null, rv);
        Assert.Throws<ConcurrencyException>(() => E.S.Web.SavePage(web, id, slug, "Visitor", title, "Test page", "İki", "Two", null, rv));
    }

    [Fact]
    public void Web_appointment_request_holds_slot_until_call_and_confirm()
    {
        var doc = E.Doctor; E.EnsureSchedule(doc.StaffId.Value);
        E.S.Db.Exec("UPDATE dbo.Staff SET WebVisible=1 WHERE Id=@d", new { d = doc.StaffId });
        var day = AppointmentService.ToLocal(DateTime.UtcNow).Date.AddDays(3);
        while (E.S.Appointments.AvailableSlots(doc.StaffId.Value, day).All(s => !s.Available)) day = day.AddDays(1);
        var slot = E.S.Appointments.AvailableSlots(doc.StaffId.Value, day).First(s => s.Available);
        var ip = "10.9." + Random.Shared.Next(1, 250) + "." + Random.Shared.Next(1, 250);
        var tel = "0532 " + Random.Shared.Next(100, 999) + " 11 22";
        // Giriş yok: yalnız ad soyad ve telefon; geçersiz bilgiler reddedilir
        Assert.Throws<ValidationException>(() => E.S.WebRequests.RequestAppointment(doc.StaffId.Value, slot.StartLocal, "Ali", tel, null, ip));
        Assert.Throws<ValidationException>(() => E.S.WebRequests.RequestAppointment(doc.StaffId.Value, slot.StartLocal, "Ali Kaya", "12", null, ip));
        var req = E.S.WebRequests.RequestAppointment(doc.StaffId.Value, slot.StartLocal, "Ali  Kaya", tel.Replace(" ", ""), "Kontrol", ip);
        Assert.Equal("AwaitingCall", E.S.Db.Scalar<string>("SELECT Status FROM dbo.AppointmentRequests WHERE Id=@req", new { req }));
        Assert.Equal(tel, E.S.Db.Scalar<string>("SELECT Phone FROM dbo.AppointmentRequests WHERE Id=@req", new { req })); // 05xx xxx xx xx biçimi
        // Saat "onay bekliyor" olarak tutulur: ikinci talep ve masaüstünden doğrudan randevu engellenir
        var held = E.S.Appointments.AvailableSlots(doc.StaffId.Value, day).Single(s => s.StartLocal == slot.StartLocal);
        Assert.True(held.Held); Assert.False(held.Available);
        Assert.Equal("err.slotTaken", Assert.Throws<MedoraException>(() => E.S.WebRequests.RequestAppointment(doc.StaffId.Value, slot.StartLocal, "Can Er", "05330000001", null, ip)).Key);
        var other = E.NewPatient();
        Assert.Equal("err.slotHeld", Assert.Throws<MedoraException>(() => E.S.Appointments.Book(E.Registrar, other, doc.StaffId.Value, slot.StartLocal)).Key);
        // Talep, randevu yetkisi olanlara bildirim olarak düşer; yetkisiz kullanıcı göremez/onaylayamaz
        Assert.Contains(E.S.WebRequests.AppointmentRequests(E.Registrar, "AwaitingCall", DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(60)).Rows.Cast<System.Data.DataRow>(), r => (int)r["Id"] == req);
        Assert.Throws<ForbiddenException>(() => E.S.WebRequests.Confirm(E.ItSupport, req, other, null, null));
        // Arama kaydı, ardından yeni hasta kaydıyla onay: randevu kesinleşir ve saat dolu görünür
        E.S.WebRequests.LogCallAttempt(E.Registrar, req, "Ulaşılamadı");
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT CallAttempts FROM dbo.AppointmentRequests WHERE Id=@req", new { req }));
        var newPatient = new PatientInput { FirstName = "Ali", LastName = "Kaya" + Guid.NewGuid().ToString("N")[..5], BirthDate = new DateTime(1985, 4, 2), Gender = "M", Phone = tel, Email = "ali.kaya@example.com" };
        var apptId = E.S.WebRequests.Confirm(E.Registrar, req, null, newPatient, "Telefonla teyit edildi");
        Assert.Equal("Confirmed", E.S.Db.Scalar<string>("SELECT Status FROM dbo.AppointmentRequests WHERE Id=@req", new { req }));
        Assert.Equal("Web", E.S.Db.Scalar<string>("SELECT Source FROM dbo.Appointments WHERE Id=@apptId", new { apptId }));
        var after = E.S.Appointments.AvailableSlots(doc.StaffId.Value, day).Single(s => s.StartLocal == slot.StartLocal);
        Assert.False(after.Available); Assert.False(after.Held); // artık kesin randevu (dolu)
        Assert.Equal("err.state", Assert.Throws<MedoraException>(() => E.S.WebRequests.Confirm(E.Registrar, req, other, null, null)).Key);
        // Reddedilen talep saati serbest bırakır
        var slot2 = E.S.Appointments.AvailableSlots(doc.StaffId.Value, day).First(s => s.Available);
        var req2 = E.S.WebRequests.RequestAppointment(doc.StaffId.Value, slot2.StartLocal, "Ece Tan", "05339998877", null, ip);
        E.S.WebRequests.Reject(E.Registrar, req2, "Hasta vazgeçti");
        Assert.True(E.S.Appointments.AvailableSlots(doc.StaffId.Value, day).Single(s => s.StartLocal == slot2.StartLocal).Available);
    }

    [Fact]
    public void Contact_and_callback_reach_department_inbox_only()
    {
        var acc = E.Accountant; // bildirim alacak kullanıcı gönderimden önce mevcut olmalı
        var ip = "10.8." + Random.Shared.Next(1, 250) + "." + Random.Shared.Next(1, 250);
        var subject = "Fatura sorusu " + Guid.NewGuid().ToString("N")[..6];
        Assert.Throws<ValidationException>(() => E.S.WebRequests.SubmitContact("Ayşe Yılmaz", null, null, "Billing", subject, "Mesaj", ip)); // e-posta veya telefon zorunlu
        Assert.Throws<ValidationException>(() => E.S.WebRequests.SubmitContact("Ayşe Yılmaz", "a@b.co", null, "Bilinmeyen", subject, "Mesaj", ip));
        var id = E.S.WebRequests.SubmitContact("Ayşe Yılmaz", null, "0544 111 22 33", "Billing", subject, "Anlaşmalı kurum faturası hakkında.", ip);
        var cb = E.S.WebRequests.RequestCallback("Mert Can Öz", "05441112234", "Appointments", "Morning", null, ip);
        bool Sees(UserContext u, int x) => E.S.WebRequests.Inbox(u).Rows.Cast<System.Data.DataRow>().Any(r => (int)r["Id"] == x);
        Assert.True(Sees(E.Accountant, id));          // muhasebe/finans birimi kendi mesajını görür
        Assert.False(Sees(E.Accountant, cb));         // randevu geri araması muhasebeye düşmez
        Assert.True(Sees(E.Registrar, cb));           // hasta kabul geri aramayı görür
        Assert.Throws<ForbiddenException>(() => E.S.WebRequests.Inbox(E.ItSupport)); // ilgisiz birim web mesajlarını göremez
        Assert.True(Sees(E.SupportAgent, id) && Sees(E.SupportAgent, cb)); // hasta iletişim merkezi tümünü görür
        Assert.Throws<NotFoundException>(() => E.S.WebRequests.SetStatus(E.Doctor, id, "Answered", "x")); // başka birimin mesajı: kayıt varlığı da gizlenir
        E.S.WebRequests.SetStatus(E.Accountant, id, "Answered", "Hasta arandı");
        Assert.Equal("Answered", E.S.Db.Scalar<string>("SELECT Status FROM dbo.ContactMessages WHERE Id=@id", new { id }));
        E.S.WebRequests.Forward(E.SupportAgent, cb, "PatientServices");
        Assert.Equal("PatientServices", E.S.Db.Scalar<string>("SELECT Department FROM dbo.ContactMessages WHERE Id=@cb", new { cb }));
        Assert.True(E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Notifications WHERE RefType=N'ContactMessage' AND RefId=@id AND UserId=@u", new { id, u = acc.UserId }) >= 1);
        // aynı IP'den kısa sürede çok sayıda gönderim sınırlanır
        Assert.Equal("err.tooMany", Assert.Throws<MedoraException>(() => { for (var i = 0; i < 6; i++) E.S.WebRequests.RequestCallback("Mert Can Öz", "05441112234", "General", "Any", null, ip); }).Key);
    }

    [Fact]
    public void Guest_live_chat_token_isolation_feed_and_close()
    {
        var agent = E.SupportAgent;
        var ip = "10.7." + Random.Shared.Next(1, 250) + "." + Random.Shared.Next(1, 250);
        var c1 = E.S.Support.Start("Ayla Demir", null, "Randevu", "Randevumu nasıl değiştirebilirim?", ip);
        var c2 = E.S.Support.Start("Bora Ak", "0532 000 00 01", "Diğer", "Merhaba", ip);
        Assert.Equal(64, c1.Token.Length);
        Assert.NotEqual(c1.Token, E.S.Db.Scalar<byte[]>("SELECT TokenHash FROM dbo.WebChats WHERE Id=@Id", new { c1.Id }).ToString()); // yalnız özet saklanır
        Assert.Throws<NotFoundException>(() => E.S.Support.VisitorMessages(c1.Id, c2.Token)); // başka ziyaretçinin anahtarıyla erişilemez
        Assert.Throws<NotFoundException>(() => E.S.Support.VisitorMessages(c1.Id, new string('0', 64)));
        Assert.Throws<ForbiddenException>(() => E.S.Support.Send(E.Doctor, c1.Id, "x")); // yetkisiz personel yanıt veremez
        var first = E.S.Support.VisitorMessages(c1.Id, c1.Token);
        Assert.Single(first.Rows);
        var last = Convert.ToInt64(first.Rows[0]["Id"]);
        var tokenBefore = E.S.Support.ChangeToken();
        var m2 = E.S.Support.Send(agent, c1.Id, "Randevu bölümümüz sizi arayacak.");
        Assert.NotEqual(tokenBefore, E.S.Support.ChangeToken()); // canlı akış yeni mesajı fark eder
        var poll = E.S.Support.VisitorMessages(c1.Id, c1.Token, last);
        Assert.Single(poll.Rows);
        Assert.Equal("Staff", poll.Rows[0]["SenderKind"]);
        Assert.Equal("Assigned", E.S.Db.Scalar<string>("SELECT Status FROM dbo.WebChats WHERE Id=@Id", new { c1.Id }));
        Assert.Contains(E.S.Support.Conversations(agent).Rows.Cast<System.Data.DataRow>(), r => (int)r["Id"] == c1.Id);
        E.S.Support.VisitorSend(c1.Id, c1.Token, "Teşekkürler");
        E.S.Support.Close(agent, c1.Id);
        Assert.True(E.S.Support.VisitorIsClosed(c1.Id, c1.Token));
        Assert.Equal("err.state", Assert.Throws<MedoraException>(() => E.S.Support.VisitorSend(c1.Id, c1.Token, "Ek bilgi")).Key);
        Assert.Throws<ValidationException>(() => E.S.Support.Start("A", null, "Diğer", "x", ip));
    }

    [Fact]
    public void Reports_export_valid_xlsx_and_pdf_and_respect_permissions()
    {
        E.Appointment(E.Doctor, E.NewPatient(), 1, 10, 0);
        var admin = E.Admin;
        var from = DateTime.UtcNow.AddDays(-30); var to = DateTime.UtcNow.AddDays(30);
        var xlsx = E.S.Reports.ExportXlsx(admin, "appointments", from, to);
        using (var wb = new XLWorkbook(new MemoryStream(xlsx)))
            Assert.True(wb.Worksheets.First().LastRowUsed().RowNumber() >= 2);
        var pdf = E.S.Reports.ExportPdf(admin, "appointments", from, to);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Throws<ForbiddenException>(() => E.S.Reports.Run(E.Nurse, "revenue", from, to));
        Assert.DoesNotContain(E.S.Reports.Available(E.Nurse), r => r.Code == "revenue");
        // formül enjeksiyonu nötrlenir
        var dt = new DataTable(); dt.Columns.Add("A"); dt.Rows.Add("=HYPERLINK(\"http://x\")");
        using var wb2 = new XLWorkbook(new MemoryStream(ReportService.ToXlsx(dt, "t", null)));
        var cell = wb2.Worksheets.First().Cell(5, 1);
        Assert.False(cell.HasFormula);
        Assert.True(cell.GetString().StartsWith("'") || cell.Style.IncludeQuotePrefix, cell.GetString());
    }

    [Fact]
    public void Search_is_scoped_by_role()
    {
        var pid = E.NewPatient("Zümrüt");
        var no = E.S.Db.Scalar<string>("SELECT PatientNo FROM dbo.Patients WHERE Id=@pid", new { pid });
        Assert.Contains(E.S.Search.Search(E.Registrar, no), h => h.Kind == "patient" && h.Id == pid);
        Assert.DoesNotContain(E.S.Search.Search(E.Doctor2, no), h => h.Kind == "patient" && h.Id == pid); // ilişkisi olmayan hekim
        Assert.DoesNotContain(E.S.Search.Search(E.ItSupport, no), h => h.Kind == "patient");
        var k = E.S.Dashboard.Kpis(E.Admin);
        Assert.NotEmpty(k);
        Assert.All(k, x => Assert.StartsWith("kpi.", x.Key));
    }

    [Fact]
    public void Encrypted_backup_restores_into_separate_database()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MEDORA_SQL_BACKUP_SERVER_PATH")) && !OperatingSystem.IsWindows())
            return; // Linux konteyner SQL Server için paylaşılan klasör gerekir (test betiği ayarlar)
        var admin = E.Admin;
        Assert.Throws<ForbiddenException>(() => E.S.System.Backup(E.ItSupport, "Yedek!Parola2026"));
        var path = E.S.System.Backup(admin, "Yedek!Parola2026");
        Assert.True(File.Exists(path));
        var head = File.ReadAllBytes(path).Take(8).ToArray();
        Assert.Equal("MDRBAK01", System.Text.Encoding.ASCII.GetString(head));
        Assert.ThrowsAny<Exception>(() => SystemService.DecryptArchive(path, "yanlis-parola-123"));
        var result = E.S.System.VerifyBackup(admin, path, "Yedek!Parola2026");
        Assert.Contains("MEDORA_RestoreTest_", result);
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM sys.databases WHERE name LIKE 'MEDORA_RestoreTest_%'"));
        Assert.Equal(E.Config.Database, E.S.Db.Scalar<string>("SELECT DB_NAME()"));
        Assert.True(E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.BackupHistory WHERE VerifiedAt IS NOT NULL") >= 1);

        // Geri yükleme sihirbazının adımları: 2) parola + içerik denetimi, 3) hedef ad denetimi, 4) ayrı veritabanına geri yükleme
        Assert.ThrowsAny<Exception>(() => E.S.System.InspectBackup(admin, path, "yanlis-parola-123"));
        Assert.Throws<ForbiddenException>(() => E.S.System.InspectBackup(E.ItSupport, path, "Yedek!Parola2026"));
        var info = E.S.System.InspectBackup(admin, path, "Yedek!Parola2026");
        Assert.True(info.DatabaseBytes > 0);
        Assert.Contains("MEDORA yedek arşivi", info.Manifest);
        foreach (var bad in new[] { E.Config.Database, "MedoraHISDemo", "master", "kötü ad", "" })
            Assert.Equal("err.validation", Assert.Throws<MedoraException>(() => E.S.System.ValidateRestoreTarget(admin, bad)).Key);
        var target = "MEDORA_TestRestoreWizard_" + Guid.NewGuid().ToString("N");
        try
        {
            E.S.System.ValidateRestoreTarget(admin, target);
            Assert.Contains(target, E.S.System.VerifyBackup(admin, path, "Yedek!Parola2026", false, target));
            Assert.True(E.S.Db.Scalar<int>($"SELECT COUNT(*) FROM [{target}].dbo.Users WHERE IsSuperAdmin=1") == 1);
            Assert.Equal("err.duplicate", Assert.Throws<MedoraException>(() => E.S.System.VerifyBackup(admin, path, "Yedek!Parola2026", false, target)).Key); // üzerine yazılmaz
        }
        finally { E.S.Db.Exec($"IF DB_ID(N'{target}') IS NOT NULL BEGIN ALTER DATABASE [{target}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{target}]; END"); }
    }

    [Fact]
    public void Scheduled_backup_runs_when_due_and_restores_with_shown_passphrase()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MEDORA_SQL_BACKUP_SERVER_PATH")) && !OperatingSystem.IsWindows())
            return;
        var admin = E.Admin;
        Assert.Throws<ForbiddenException>(() => E.S.System.EnableAutoBackup(E.ItSupport, 24));
        Assert.Throws<ValidationException>(() => E.S.System.EnableAutoBackup(admin, 0));
        var pass = E.S.System.EnableAutoBackup(admin, 24);
        try
        {
            Assert.True(pass.Length >= 24);
            Assert.DoesNotContain(pass, File.ReadAllText(Path.Combine(E.Config.KeysDirectory, "backup-auto.sec")));  // diskte açık metin yok
            Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Detail LIKE @p", new { p = "%" + pass + "%" }));
            E.S.Db.Exec("DELETE dbo.BackupHistory WHERE Kind=N'Scheduled'");
            var path = E.S.System.RunAutoBackupIfDue();
            Assert.NotNull(path);
            Assert.Null(E.S.System.RunAutoBackupIfDue());                                      // aralık dolmadan ikinci yedek yok
            Assert.NotNull(E.S.System.RunAutoBackupIfDue(DateTime.UtcNow.AddHours(25)) is string p2 ? p2 : null); // aralık dolunca yeniden
            Assert.Equal(2, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.BackupHistory WHERE Kind=N'Scheduled' AND Result=N'Success'"));
            // Gösterilen parola ile ayrı veritabanına geri yüklenir; yanlış parola reddedilir
            Assert.ThrowsAny<Exception>(() => SystemService.DecryptArchive(path, "yanlis-parola-123456"));
            Assert.Contains("MEDORA_RestoreTest_", E.S.System.VerifyBackup(admin, path, pass));
            // Kapatılınca alınmaz
            E.S.System.DisableAutoBackup(admin);
            Assert.Null(E.S.System.RunAutoBackupIfDue(DateTime.UtcNow.AddDays(30)));
        }
        finally { E.S.System.DisableAutoBackup(admin); }
    }
}
