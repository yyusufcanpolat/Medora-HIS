using Dapper;
using MEDORA.Core.Imaging;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Tests;

[Collection("db")]
public class ClinicalFlowTests
{
    private readonly TestEnv E;
    public ClinicalFlowTests(TestEnv env) { E = env; }

    [Fact]
    public void Single_super_admin_enforced_by_database()
    {
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE IsSuperAdmin=1"));
        Assert.Equal("yusuf.polat@medora.com.tr", E.S.Db.Scalar<string>("SELECT Email FROM dbo.Users WHERE IsSuperAdmin=1"));
        var ex = Assert.ThrowsAny<Microsoft.Data.SqlClient.SqlException>(() => E.S.Db.Exec("UPDATE dbo.Users SET IsSuperAdmin=1 WHERE Id=(SELECT MIN(Id) FROM dbo.Users WHERE IsSuperAdmin=0)"));
        _ = E.Doctor; // en az bir ikinci kullanıcı olsun
        Assert.ThrowsAny<Microsoft.Data.SqlClient.SqlException>(() => E.S.Db.Exec("UPDATE dbo.Users SET IsSuperAdmin=1 WHERE Id=@id", new { id = E.UserId("doc1") }));
    }

    [Fact]
    public void Reference_counts_match_spec()
    {
        Assert.Equal(34, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Specialties"));
        Assert.Equal(16, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.OrgUnits WHERE UnitType=N'Service'"));
        Assert.Equal(18, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.OrgUnits WHERE UnitType=N'Administrative'"));
        Assert.Equal(250, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Beds"));
    }

    [Fact]
    public void Appointment_double_booking_is_prevented_under_concurrency()
    {
        var doc = E.Doctor;
        E.EnsureSchedule(doc.StaffId.Value);
        var p1 = E.NewPatient(); var p2 = E.NewPatient(); var p3 = E.NewPatient(); var p4 = E.NewPatient();
        var d = DateTime.UtcNow.Date.AddDays(3);
        while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
        var at = d.AddHours(14).AddMinutes(30);
        var reg = E.Registrar;
        int ok = 0, taken = 0;
        Parallel.ForEach(new[] { p1, p2, p3, p4 }, new ParallelOptions { MaxDegreeOfParallelism = 4 }, p =>
        {
            try { E.S.Appointments.Book(reg, p, doc.StaffId.Value, at); Interlocked.Increment(ref ok); }
            catch (MedoraException ex) when (ex.Key == "err.slotTaken") { Interlocked.Increment(ref taken); }
        });
        Assert.Equal(1, ok);
        Assert.Equal(3, taken);
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Appointments WHERE DoctorId=@d AND StartAt=@at AND Status<>N'Cancelled'", new { d = doc.StaffId, at }));
    }

    [Fact]
    public void Exam_sign_requires_password_and_charges_invoice_once()
    {
        var doc = E.Doctor;
        var pid = E.NewPatient();
        var appt = E.Appointment(doc, pid, 1, 10, 15);
        var exam = E.S.Clinical.StartExam(doc, pid, appt);
        Assert.Equal(exam, E.S.Clinical.StartExam(doc, pid, appt)); // randevu başına tek muayene
        var fields = E.S.Clinical.TemplateFor(E.Spec("KARD"));
        var vals = fields.Where(f => f.required).ToDictionary(f => f.key, f => f.type switch { "number" => ((f.min ?? 0) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "select" => f.options[0], "bool" => "true", _ => "test" });
        var x = new ExamInput { Id = exam, PatientId = pid, Complaint = "Göğüs ağrısı", DiagnosisText = "Gözlem", DiagnosisCode = "R07", TemplateValues = vals };
        // yanlış sekme: farklı hasta beklenirken kayıt reddedilir
        var other = E.NewPatient();
        Assert.Throws<MedoraException>(() => E.S.Clinical.SaveDraft(doc, x, other));
        E.S.Clinical.SaveDraft(doc, x, pid);
        var ex = Assert.Throws<MedoraException>(() => E.S.Clinical.Sign(doc, exam, "yanlis-parola", E.S.Auth));
        Assert.Equal("err.password.current", ex.Key);
        E.S.Clinical.Sign(doc, exam, TestEnv.TestPassword, E.S.Auth);
        Assert.Equal("Signed", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Examinations WHERE Id=@exam", new { exam }));
        Assert.Equal("Completed", E.S.Db.Scalar<string>("SELECT Status FROM dbo.Appointments WHERE Id=@appt", new { appt }));
        Assert.Equal(1, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.InvoiceLines WHERE RefType=N'Exam' AND RefId=@exam", new { exam }));
        // imzalı muayene değiştirilemez
        Assert.Equal("err.signed", Assert.Throws<MedoraException>(() => E.S.Clinical.SaveDraft(doc, x, pid)).Key);
        E.S.Clinical.AddAddendum(doc, exam, "Ek bilgi");
    }

    [Fact]
    public void Doctor_cannot_open_unrelated_patient_record_idor()
    {
        var doc2 = E.Doctor2;
        var pid = E.NewPatient();
        E.Appointment(E.Doctor, pid, 2, 11, 0);
        Assert.Throws<NotFoundException>(() => E.S.Patients.Allergies(doc2, pid));
        Assert.NotNull(E.S.Patients.Allergies(E.Doctor, pid));
        Assert.True(E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Result=N'Denied' AND UserId=@u", new { u = doc2.UserId }) > 0);
    }

    [Fact]
    public void Payment_is_idempotent_and_cannot_overpay()
    {
        var inst = E.S.Db.Scalar<int>("INSERT dbo.Institutions(Name,InstitutionType,CoveragePercent) OUTPUT INSERTED.Id VALUES(N'Test Sigorta '+CAST(NEWID() AS nvarchar(36)),N'PrivateInsurance',60)");
        var pid = E.NewPatient(institutionId: inst);
        var acc = E.Accountant;
        var inv = E.S.Finance.AddManualCharge(acc, pid, "MUA-KARD", 2, null);
        var v = E.S.Finance.Invoice(acc, inv);
        decimal total = v.Total, instShare = v.InstitutionShare, patShare = v.PatientShare;
        Assert.Equal(total, instShare + patShare);
        Assert.Equal(FinanceService.Share(total, 60), instShare);
        var key = Guid.NewGuid();
        var a = E.S.Finance.Pay(acc, inv, 10m, "Cash", key);
        var b = E.S.Finance.Pay(acc, inv, 10m, "Cash", key);
        Assert.Equal(a, b);
        Assert.Equal(10m, E.S.Db.Scalar<decimal>("SELECT PaidAmount FROM dbo.Invoices WHERE Id=@inv", new { inv }));
        Assert.Equal("err.overpay", Assert.Throws<MedoraException>(() => E.S.Finance.Pay(acc, inv, total, "Card", Guid.NewGuid())).Key);
        // iade yalnız onay yetkisiyle
        Assert.Throws<ForbiddenException>(() => E.S.Finance.Refund(acc, inv, 5m, "test", Guid.NewGuid()));
        E.S.Finance.Refund(E.FinanceManager, inv, 5m, "hatalı tahsilat", Guid.NewGuid());
        Assert.Equal(5m, E.S.Db.Scalar<decimal>("SELECT PaidAmount FROM dbo.Invoices WHERE Id=@inv", new { inv }));
    }

    [Fact]
    public void Lab_flow_flags_and_hides_unapproved_from_patient()
    {
        var doc = E.Doctor;
        var pid = E.NewPatient();
        E.Appointment(doc, pid, 1, 13, 0);
        var tests = E.S.Db.Query<int>("SELECT TOP 3 Id FROM dbo.LabTests WHERE SampleType=(SELECT TOP 1 SampleType FROM dbo.LabTests GROUP BY SampleType ORDER BY COUNT(*) DESC) AND RefHigh IS NOT NULL").ToList();
        var orders = E.S.Lab.CreateOrder(doc, pid, null, tests);
        Assert.Single(orders);
        var oid = orders[0];
        var no = E.S.Db.Scalar<string>("SELECT SampleNo FROM dbo.LabOrders WHERE Id=@oid", new { oid });
        Assert.Equal(no, MEDORA.Core.Imaging.Code128.Decode(LabService.Barcode(no)));
        var tech = E.LabTech;
        Assert.Throws<MedoraException>(() => E.S.Lab.EnterResults(tech, oid, new[] { new LabValue(tests[0], "1") })); // kabul edilmeden sonuç yok
        E.S.Lab.Collect(tech, oid);
        E.S.Lab.Accept(tech, oid);
        var hi = E.S.Db.Scalar<decimal>("SELECT RefHigh FROM dbo.LabTests WHERE Id=@t", new { t = tests[0] });
        E.S.Lab.EnterResults(tech, oid, new[] { new LabValue(tests[0], (hi * 2).ToString(System.Globalization.CultureInfo.InvariantCulture)) });
        Assert.Equal("err.lab.incomplete", Assert.Throws<MedoraException>(() => E.S.Lab.Approve(E.LabSpec, oid)).Key);
        E.S.Lab.EnterResults(tech, oid, tests.Skip(1).Select(t => new LabValue(t, "1")).ToArray());
        Assert.Equal("H", E.S.Db.Scalar<string>("SELECT Flag FROM dbo.LabResults WHERE LabOrderId=@oid AND LabTestId=@t", new { oid, t = tests[0] }));
        Assert.Throws<ForbiddenException>(() => E.S.Lab.Approve(tech, oid)); // teknisyen onaylayamaz
        var staffPdf = E.S.Lab.ResultPdf(doc, oid, null, "MEDORA");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(staffPdf, 0, 4));
        E.S.Lab.Approve(E.LabSpec, oid);
        Assert.Throws<MedoraException>(() => E.S.Lab.EnterResults(tech, oid, new[] { new LabValue(tests[0], "999") }));
        Assert.Equal(tests.Count, E.S.Lab.Results(doc, oid).Rows.Count);
        var logo = Png.Encode(new Png.Image { Width = 4, Height = 4, Channels = 3, Pixels = Enumerable.Repeat((byte)128, 48).ToArray() });
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(E.S.Lab.ResultPdf(doc, oid, logo, "MEDORA"), 0, 4));
        var trend = E.S.Lab.Trend(doc, pid, tests[0]);
        Assert.Single(trend.Rows.Cast<System.Data.DataRow>());
        Assert.Equal("H", trend.Rows[0]["Flag"]);
        Assert.True(E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Action=N'LabReportPdf' AND EntityId=@id", new { id = oid.ToString() }) >= 2);
    }

    [Fact]
    public void Radiology_cannot_complete_without_images_or_report()
    {
        var doc = E.Doctor;
        var pid = E.NewPatient();
        E.Appointment(doc, pid, 1, 15, 0);
        var proc = E.S.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.RadiologyProcedures WHERE Modality=N'CT'");
        var oid = E.S.Radiology.CreateOrder(doc, pid, null, proc, "Urgent", "Kontrol");
        var rad = E.Radiologist;
        Assert.Equal("err.rad.noImage", Assert.Throws<MedoraException>(() => E.S.Radiology.SaveReport(rad, oid, "Bulgu", "Sonuç", true)).Key);
        // DB tetikleyicisi de görüntüsüz durumu reddeder
        Assert.ThrowsAny<Microsoft.Data.SqlClient.SqlException>(() => E.S.Db.Exec("UPDATE dbo.RadiologyOrders SET Status=N'ImagesReady' WHERE Id=@oid", new { oid }));
        var pno = E.S.Db.Scalar<string>("SELECT PatientNo FROM dbo.Patients WHERE Id=@pid", new { pid });
        int w = 64, h = 64; var fr = new ushort[w * h]; for (int i = 0; i < fr.Length; i++) fr[i] = (ushort)((i * 7) % 4096);
        var wrong = DicomTools.CreateFromPixels(new[] { fr }, w, h, "CT", "H-99999999", "X", "1.2", "1.2.1", 1, 1, "AX", "CHEST", 0.5m, 2048, 4096, DateTime.Today);
        Assert.Equal("err.dicom.patient", Assert.Throws<MedoraException>(() => E.S.Radiology.UploadSeries(E.RadTech, oid, "Aksiyel", new[] { new UploadFile("a.dcm", wrong) }, true, "SIMULATION")).Key);
        var files = Enumerable.Range(1, 3).Select(i => new UploadFile($"i{i}.dcm", DicomTools.CreateFromPixels(new[] { fr }, w, h, "CT", pno, "TEST", "1.2", "1.2.2", 1, i, "AX", "CHEST", 0.5m, 2048, 4096, DateTime.Today))).ToList();
        E.S.Radiology.UploadSeries(E.RadTech, oid, "Aksiyel", files, true, "SIMULATION");
        var imgs = E.S.Radiology.Images(rad, oid);
        Assert.Equal(3, imgs.Count);
        Assert.All(imgs, i => Assert.Equal(0.5m, i.PixelSpacingRow));
        var r = E.S.Radiology.Render(rad, imgs[0].Id, 0, 40, 400);
        Assert.Equal(64, r.Width);
        // dosya diskte şifreli
        var raw = File.ReadAllBytes(E.S.Files.PathFor(imgs[0].FileId));
        Assert.True(MEDORA.Core.Security.FileCrypto.IsEncrypted(raw));
        Assert.Equal("err.rad.noReport", Assert.Throws<MedoraException>(() => E.S.Radiology.Approve(rad, oid, 0, 0, TestEnv.TestPassword)).Key);
        var reportId = E.S.Radiology.SaveReport(rad, oid, "Bulgular normal sınırlarda.", "Akut patoloji izlenmedi.", true);
        Assert.Throws<ConcurrencyException>(() => E.S.Radiology.Approve(rad, oid, reportId, 0, TestEnv.TestPassword));
        Assert.Throws<ForbiddenException>(() => E.S.Radiology.Approve(E.RadTech, oid, reportId, 1, TestEnv.TestPassword));
        E.S.Radiology.Approve(rad, oid, reportId, 1, TestEnv.TestPassword);
        Assert.Equal("Approved", E.S.Db.Scalar<string>("SELECT Status FROM dbo.RadiologyOrders WHERE Id=@oid", new { oid }));
        Assert.NotEmpty(E.S.Radiology.Reports(rad, oid).Rows.Cast<System.Data.DataRow>());
    }

    [Fact]
    public void Forced_password_change_blocks_all_permissions()
    {
        var ctx = E.Doctor;
        E.S.Db.Exec("UPDATE dbo.Users SET MustChangePassword=1 WHERE Id=@u", new { u = ctx.UserId });
        var c2 = E.S.Auth.LoadContext(ctx.UserId, Guid.Empty, "Test", "t", "127.0.0.1");
        Assert.False(c2.Has("exams.view"));
        Assert.Throws<ForbiddenException>(() => E.S.Lab.Worklist(c2));
        E.S.Db.Exec("UPDATE dbo.Users SET MustChangePassword=0 WHERE Id=@u", new { u = ctx.UserId });
    }

    [Fact]
    public void Login_lockout_after_failed_attempts()
    {
        _ = E.Doctor2;
        for (int i = 0; i < 5; i++) Assert.False(E.S.Auth.Login("t.doc2", "yanlis", "Staff", "Test", "m", "127.0.0.1").Success);
        var r = E.S.Auth.Login("t.doc2", TestEnv.TestPassword, "Staff", "Test", "m", "127.0.0.1");
        Assert.False(r.Success);
        Assert.Equal("err.login.locked", r.ErrorKey);
        E.S.Accounts.Unlock(E.Admin, E.UserId("doc2"));
        Assert.True(E.S.Auth.Login("t.doc2", TestEnv.TestPassword, "Staff", "Test", "m", "127.0.0.1").Success);
        Assert.False(E.S.Auth.Login("t.doc2", TestEnv.TestPassword, "Patient", "Test", "m", "127.0.0.1").Success);
    }

    [Fact]
    public void No_plaintext_password_in_database_or_audit()
    {
        _ = E.Doctor;
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Detail LIKE @p", new { p = "%" + TestEnv.TestPassword + "%" }));
        Assert.Equal(0, E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.ErrorLog WHERE Message LIKE @p OR Detail LIKE @p", new { p = "%" + TestEnv.TestPassword + "%" }));
    }
}
