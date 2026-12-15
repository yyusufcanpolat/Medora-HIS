using System.Data;
using ClosedXML.Excel;
using MEDORA.Core.Imaging;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Tests;

/// <summary>
/// Başlangıç verisi kabul testi. Yalnızca MEDORA_SEEDED_DATABASE ve MEDORA_SEEDED_DATA_DIR ortam değişkenleri
/// başlangıç verisi yüklenmiş bir veritabanını gösterdiğinde çalışır (TEST.bat bunu kurulu sistem için ayarlar); aksi hâlde atlanır ve sonuç raporunda "atlandı" görünür.
/// Veri değiştirmez; yalnızca örnek bir giriş denemesinin oturum ve denetim kaydını yazar.
/// </summary>
public class SeedVerificationTests
{
    private static MedoraServices Open(out string dataDir)
    {
        var db = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATABASE");
        if (!string.IsNullOrEmpty(db)) throw new InvalidOperationException("Harici başlangıç veritabanında test yasak; yalıtılmış fixture kullanın.");
        dataDir = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATA_DIR");
        if (string.IsNullOrEmpty(db) || string.IsNullOrEmpty(dataDir)) return null;
        var cfg = MedoraConfig.Load();
        cfg.Database = db; cfg.DataDirectory = dataDir;
        return new MedoraServices(cfg);
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Seeded_database_has_no_demo_wording_and_realistic_calendar_and_profiles()
    {
        var s = Open(out _);
        if (s == null) { Console.WriteLine("ATLANDI: MEDORA_SEEDED_DATABASE tanımlı değil"); return; }
        // Veritabanındaki tüm metin sütunlarında "kurgusal / eğitim amaçlı / demo" türü ifade bulunmamalı
        var cols = s.Db.Query<(string T, string C)>(@"SELECT c.TABLE_NAME, c.COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS c JOIN INFORMATION_SCHEMA.TABLES t ON t.TABLE_NAME=c.TABLE_NAME AND t.TABLE_TYPE='BASE TABLE'
WHERE c.DATA_TYPE IN ('nvarchar','varchar') AND c.TABLE_NAME NOT IN ('AuditLog','SchemaInfo')").ToList();
        var hits = new List<string>();
        foreach (var (t, c) in cols)
            foreach (var w in MEDORA.Data.Setup.DatabaseInstaller.BannedWording.Append("%ornek.test%").Append("% hakkında kısa bilgilendirme.%"))
                if (s.Db.Scalar<int>($"SELECT COUNT(*) FROM dbo.[{t}] WHERE [{c}] LIKE @w", new { w }) > 0) hits.Add($"{t}.{c} ~ {w}");
        Assert.Empty(hits);
        // Takvim: önümüzdeki 7 günde web'de görünen hekimlerin saatlerinin anlamlı bir kısmı dolu
        var doc = s.Db.Scalar<int>("SELECT TOP 1 s.Id FROM dbo.Staff s WHERE s.WebVisible=1 AND s.StaffType=N'Doctor' AND EXISTS (SELECT 1 FROM dbo.DoctorSchedules d WHERE d.DoctorId=s.Id) ORDER BY s.Id");
        var slots = Enumerable.Range(1, 7).SelectMany(d => s.Appointments.AvailableSlots(doc, DateTime.Today.AddDays(d))).ToList();
        Assert.NotEmpty(slots);
        var busy = slots.Count(x => !x.Available) / (double)slots.Count;
        Assert.InRange(busy, 0.2, 0.95);
        // Hekim özgeçmişleri: mezuniyet, uzmanlık ve kariyer bilgisi içerir
        var bios = s.Db.Query<string>("SELECT BioTr FROM dbo.Staff WHERE WebVisible=1 AND StaffType=N'Doctor'").ToList();
        Assert.All(bios, b => { Assert.Contains("mezun oldu", b); Assert.Contains("MEDORA Hastanesi", b); Assert.True(b.Length > 400); });
        // Sağlık rehberi özetleri dolu ve uzun
        Assert.Equal(0, s.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.WebPosts WHERE Status=N'Published' AND LEN(SummaryTr) < 80"));
    }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Seeded_database_meets_targets_and_works()
    {
        var s = Open(out var dataDir);
        if (s == null) { Console.WriteLine("ATLANDI: MEDORA_SEEDED_DATABASE tanımlı değil"); return; }
        int C(string sql) => s.Db.Scalar<int>(sql);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Staff WHERE StaffType=N'Doctor'") >= 100);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Staff WHERE StaffType=N'Nurse'") >= 150);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Staff WHERE StaffType NOT IN (N'Doctor',N'Nurse')") >= 90);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Patients") >= 1000);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Appointments") >= 3000);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Examinations") >= 2000);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Prescriptions") >= 1000);
        Assert.True(C("SELECT COUNT(*) FROM dbo.LabOrders") >= 1500);
        Assert.True(C("SELECT COUNT(*) FROM dbo.RadiologyOrders") >= 300);
        Assert.True(C("SELECT COUNT(DISTINCT FileId) FROM dbo.RadiologyImages WHERE IsSimulation=0") >= 100);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Surgeries") >= 150);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Beds") >= 250);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Medications") >= 300);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Materials") >= 500);
        Assert.True(C("SELECT COUNT(*) FROM dbo.ItAssets") >= 250);
        Assert.True(C("SELECT COUNT(*) FROM dbo.MedicalDevices") >= 150);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Tickets") >= 200);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Suppliers") >= 50);
        Assert.True(C("SELECT COUNT(*) FROM dbo.PurchaseOrders") >= 200);
        Assert.True(C("SELECT COUNT(*) FROM dbo.Invoices") >= 2000);
        Assert.True(C("SELECT COUNT(*) FROM dbo.WebPosts WHERE Kind=N'Announcement'") >= 20);
        Assert.True(C("SELECT COUNT(*) FROM dbo.WebPosts WHERE Kind=N'Article'") >= 30);
        Assert.Equal(1, C("SELECT COUNT(*) FROM dbo.Users WHERE IsSuperAdmin=1"));
        Assert.Equal(0, C("SELECT COUNT(*) FROM dbo.Users WHERE UserType=N'Staff' AND Username NOT LIKE N'%.%'"));
        Assert.Equal(0, C("SELECT COUNT(*) FROM dbo.Users WHERE UserType=N'Staff' AND Email NOT LIKE N'%@medora.com.tr'"));
        Assert.Equal(0, C("SELECT COUNT(*) FROM dbo.Users WHERE PasswordIterations < 600000"));
        Assert.Equal(0, C("SELECT COUNT(*) FROM dbo.Patients WHERE Email IS NOT NULL AND Email NOT LIKE N'%@ornek.test'"));
        // bütünlük: onaylı radyoloji istemlerinde görüntü + onaylı rapor var
        Assert.Equal(0, C(@"SELECT COUNT(*) FROM dbo.RadiologyOrders o WHERE o.Status=N'Approved' AND (NOT EXISTS (SELECT 1 FROM dbo.RadiologySeries s JOIN dbo.RadiologyImages i ON i.SeriesId=s.Id WHERE s.OrderId=o.Id)
 OR NOT EXISTS (SELECT 1 FROM dbo.RadiologyReports r WHERE r.OrderId=o.Id AND r.Status=N'Approved'))"));
        Assert.Equal(0, C("SELECT COUNT(*) FROM dbo.Invoices WHERE InstitutionShare+PatientShare<>Total"));
        Assert.Equal(0, C("SELECT COUNT(*) FROM dbo.Beds b WHERE b.Status=N'Occupied' AND NOT EXISTS (SELECT 1 FROM dbo.Admissions a WHERE a.BedId=b.Id AND a.Status=N'Active')"));

        // gizli liste: parolalar veritabanında açık metin olarak yok; örnek bir hesapla gerçekten giriş yapılabiliyor
        var xlsx = Path.Combine(dataDir, "private", "MEDORA_Kullanici_Listesi.xlsx");
        Assert.True(File.Exists(xlsx));
        using var wb = new XLWorkbook(xlsx);
        var ws = wb.Worksheets.First();
        var username = ws.Cell(4, 3).GetString(); var pwd = ws.Cell(4, 7).GetString();
        Assert.False(string.IsNullOrEmpty(pwd));
        Assert.Equal(0, s.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE CAST(PasswordHash AS nvarchar(max)) LIKE @p", new { p = "%" + pwd + "%" }));
        var login = s.Auth.Login(username, pwd, "Staff", "Test", "m", "127.0.0.1");
        Assert.True(login.Success, login.ErrorKey);
        Assert.True(login.Context.MustChangePassword);

        // PACS: sentetik DICOM çözülüp işlenebiliyor (şifreli dosyadan)
        var rad = s.Db.Scalar<int>("SELECT TOP 1 u.Id FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE r.Code=N'RADIOLOGIST'");
        var ctx = s.Auth.LoadContext(rad, Guid.Empty, "Test", "m", "127.0.0.1");
        Assert.False(ctx.Has("radiology.view")); // geçici parola değiştirilmeden hiçbir yetki kullanılamaz
        ctx.MustChangePassword = false;            // parola değişimi sonrası durumu bellekte canlandır (veritabanına yazılmaz)
        var imageId = s.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.RadiologyImages ORDER BY Id");
        var img = s.Radiology.Render(ctx, imageId, 0);
        Assert.True(img.Width > 0 && img.Height > 0);
        Assert.True(Png.IsPng(s.Radiology.Preview(ctx, imageId)));

        // rapor merkezi gerçek veriyle çalışıyor
        var admin = s.Auth.LoadContext(s.Db.Scalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1"), Guid.Empty, "Test", "m", "127.0.0.1");
        admin.MustChangePassword = false;
        var t = s.Reports.Run(admin, "appointments", DateTime.UtcNow.AddDays(-120), DateTime.UtcNow.AddDays(40));
        Assert.True(t.Rows.Count > 0);
        Assert.NotEmpty(s.Dashboard.Kpis(admin));
    }
}
