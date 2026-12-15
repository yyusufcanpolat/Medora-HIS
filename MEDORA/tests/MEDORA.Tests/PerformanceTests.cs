using Xunit.Abstractions;
using System.Diagnostics;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Tests;

/// <summary>
/// Başlangıç verili veritabanında (MEDORA_SEEDED_DATABASE) ölçülen yanıt süreleri ve eşzamanlı okuma.
/// Eşikler yerel bir geliştirme makinesi içindir; ölçülen değerler test çıktısına yazılır.
/// </summary>
[Collection("db")]
public class PerformanceTests
{
    private readonly ITestOutputHelper _out;
    public PerformanceTests(ITestOutputHelper output) { _out = output; }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Common_operations_respond_quickly_on_training_database()
    {
        var db = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATABASE");
        if (!string.IsNullOrEmpty(db)) throw new InvalidOperationException("Harici başlangıç veritabanında test yasak; yalıtılmış fixture kullanın.");
        var dir = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATA_DIR");
        if (string.IsNullOrEmpty(db) || string.IsNullOrEmpty(dir)) { _out.WriteLine("ATLANDI: MEDORA_SEEDED_DATABASE tanımlı değil"); return; }
        var cfg = MedoraConfig.Load(); cfg.Database = db; cfg.DataDirectory = dir;
        var s = new MedoraServices(cfg);
        var admin = s.Auth.LoadContext(s.Db.Scalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1"), Guid.Empty, "Test", "m", "127.0.0.1");
        admin.MustChangePassword = false;
        var pid = s.Db.Scalar<int>("SELECT TOP 1 PatientId FROM dbo.Examinations ORDER BY Id");

        var ops = new (string Name, Action Run)[]
        {
            ("Hasta arama (ad)", () => s.Patients.Search(admin, "Ay")),
            ("Merkezi arama", () => s.Search.Search(admin, "Demir")),
            ("Yönetim ekranı göstergeleri", () => s.Dashboard.Kpis(admin)),
            ("Haftalık aktivite", () => s.Dashboard.WeeklyActivity(admin)),
            ("Hasta zaman çizelgesi", () => s.Patients.Timeline(admin, pid)),
            ("Hasta laboratuvar istemleri", () => s.Lab.PatientOrders(admin, pid)),
            ("Rapor: randevu özeti (1 yıl)", () => s.Reports.Run(admin, "appointments", DateTime.UtcNow.AddYears(-1), DateTime.UtcNow.AddDays(1))),
            ("Rapor: hekim iş yükü (1 yıl)", () => s.Reports.Run(admin, "doctorload", DateTime.UtcNow.AddYears(-1), DateTime.UtcNow.AddDays(1))),
        };
        foreach (var (name, run) in ops)
        {
            run(); // ısınma
            var times = new List<double>();
            for (int i = 0; i < 5; i++) { var sw = Stopwatch.StartNew(); run(); times.Add(sw.Elapsed.TotalMilliseconds); }
            times.Sort();
            _out.WriteLine($"{name}: medyan {times[2]:0.0} ms, en kötü {times[4]:0.0} ms");
            Assert.True(times[2] < 1500, $"{name} medyan {times[2]:0} ms");
        }

        // 20 eşzamanlı okuma (ayrı bağlantılar): hata yok, toplam süre ölçülür
        var total = Stopwatch.StartNew();
        var errors = 0;
        Parallel.For(0, 20, new ParallelOptions { MaxDegreeOfParallelism = 20 }, i =>
        {
            try { s.Patients.Search(admin, i % 2 == 0 ? "Ay" : "Ka"); s.Dashboard.Kpis(admin); }
            catch { Interlocked.Increment(ref errors); }
        });
        _out.WriteLine($"20 eşzamanlı kullanıcı (arama + göstergeler): {total.Elapsed.TotalMilliseconds:0} ms, hata {errors}");
        Assert.Equal(0, errors);
        Assert.True(total.Elapsed.TotalSeconds < 15);
    }
}
