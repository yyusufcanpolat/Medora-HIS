using Dapper;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Setup;
using Microsoft.Data.SqlClient;
using Xunit;

namespace MEDORA.Tests;

/// <summary>Grafik kurulum sihirbazının mantığı: adım doğrulamaları, korunan/yabancı veritabanı reddi, gerçek kurulum ve parolasız ayar dosyası.</summary>
[Collection("db")]
public class SetupWizardTests
{
    private readonly TestEnv E;
    public SetupWizardTests(TestEnv env) { E = env; }

    private SetupWizardModel Model(string db) => new()
    {
        Server = E.Config.Server, IntegratedSecurity = E.Config.IntegratedSecurity, SqlUser = E.Config.SqlUser,
        SqlPassword = Environment.GetEnvironmentVariable("MEDORA_SQL_PASSWORD"), Database = db, WebPort = 5099,
        DataDirectory = Path.Combine(Path.GetTempPath(), "medora-wiz-" + Guid.NewGuid().ToString("N")[..8]),
    };

    private void DropOwn(string db)
    {
        Assert.StartsWith("MEDORA_Test", db); // yalnız bu testin oluşturduğu veritabanları silinir
        using var m = new SqlConnection(E.Config.ConnectionString("master"));
        m.Execute($"IF DB_ID(@db) IS NOT NULL BEGIN ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{db}]; END", new { db });
    }

    [Fact]
    public void Wizard_steps_reject_invalid_and_protected_targets()
    {
        var w = Model("MEDORA_TestWizX");
        Assert.Empty(w.ValidateConnection());
        Assert.True(w.TestConnection().Ok);
        Assert.Contains("wiz.err.server", new SetupWizardModel { Server = "" }.ValidateConnection());
        Assert.Contains("wiz.err.sqlPassword", new SetupWizardModel { Server = "x", IntegratedSecurity = false, SqlUser = "sa" }.ValidateConnection());
        Assert.Contains("wiz.err.server", new SetupWizardModel { Server = "x;Database=master" }.ValidateConnection());
        foreach (var (db, key) in new[] { ("MedoraHISDemo", "wiz.err.dbProtected"), ("master", "wiz.err.dbProtected"), ("bad;name", "wiz.err.dbName"), ("", "wiz.err.dbName") })
        {
            w.Database = db;
            Assert.Contains(key, w.ValidateTarget());
        }
        w.Database = "MEDORA_TestWizX"; w.WebPort = 80; Assert.Contains("wiz.err.port", w.ValidateTarget());
        w.WebPort = 5099; w.DataDirectory = "goreli/klasor"; Assert.Contains("wiz.err.dataDir", w.ValidateTarget());

        // MEDORA'ya ait olmayan, tablo içeren veritabanı: üzerine kurulmaz
        var foreign = "MEDORA_TestWizForeign_" + Guid.NewGuid().ToString("N");
        using (var m = new SqlConnection(E.Config.ConnectionString("master")))
        {
            m.Execute($"CREATE DATABASE [{foreign}]");
            m.Execute($"CREATE TABLE [{foreign}].dbo.Baska(Id int)");
        }
        try
        {
            var f = Model(foreign);
            Assert.Contains("wiz.err.foreignDb", f.ValidateTarget());
            Assert.Equal("wiz.err.foreignDb", Assert.Throws<MedoraException>(() => f.Run(null)).Key);
            using var m = new SqlConnection(E.Config.ConnectionString(foreign));
            Assert.Equal(1, m.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.tables")); // hiçbir şey eklenmedi
        }
        finally { DropOwn(foreign); }
    }

    [Fact]
    public void Wizard_installs_new_database_and_writes_settings_without_password()
    {
        var db = "MEDORA_TestWizInstall_" + Guid.NewGuid().ToString("N");
        var w = Model(db);
        var settings = Path.Combine(w.DataDirectory, "config", "medora.settings.json");
        try
        {
            Assert.Empty(w.ValidateTarget());
            var r = w.Run(settings);
            Assert.True(r.Install.CreatedDatabase);
            Assert.True(r.Install.SuperAdminCreated);
            Assert.Equal("yusuf.polat", r.Install.SuperAdminUsername);
            Assert.False(string.IsNullOrEmpty(r.Install.SuperAdminTempPassword));
            var json = File.ReadAllText(settings);
            Assert.Contains(db, json);
            if (!string.IsNullOrEmpty(w.SqlPassword)) Assert.DoesNotContain(w.SqlPassword, json);
            Assert.DoesNotContain(r.Install.SuperAdminTempPassword, json);
            // Kurulumu yapan kişi için gizli hesap listesi: en üstte Süper Yönetici ve geçici parolası
            Assert.NotNull(r.CredentialTextFile);
            Assert.StartsWith(Path.Combine(w.DataDirectory, "private"), r.CredentialTextFile);
            var list = File.ReadAllLines(r.CredentialTextFile);
            var adminLine = Array.FindIndex(list, l => l.Contains("SÜPER YÖNETİCİ"));
            Assert.True(adminLine >= 0 && adminLine < 8);
            Assert.Contains(list, l => l.Contains("yusuf.polat") && l.StartsWith("Kullanıcı adı"));
            Assert.Contains(list, l => l.StartsWith("Geçici parola") && l.Contains(r.Install.SuperAdminTempPassword));
            var loaded = MedoraConfig.Load(settings);
            Assert.Equal(db, loaded.Database); Assert.Equal(5099, loaded.WebPort);
            using (var c = new SqlConnection(E.Config.ConnectionString(db)))
            {
                Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE IsSuperAdmin=1"));
                Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Patients")); // boş kurulum
            }
            // Mevcut MEDORA veritabanında yeniden çalıştırma: veri korunur, ikinci yönetici oluşmaz
            Assert.Empty(w.ValidateTarget());
            var again = w.Run(settings);
            Assert.False(again.Install.CreatedDatabase);
            Assert.False(again.Install.SuperAdminCreated);
            Assert.Null(again.CredentialTextFile); // yeni bilgi yok: var olan liste korunur
            Assert.Contains(r.Install.SuperAdminTempPassword, File.ReadAllText(r.CredentialTextFile));
        }
        finally
        {
            DropOwn(db);
            try { Directory.Delete(w.DataDirectory, true); } catch { }
        }
    }

    [Fact]
    public void Password_reset_unlocks_admin_and_rewrites_list_to_match_database()
    {
        var db = "MEDORA_TestPwReset_" + Guid.NewGuid().ToString("N");
        var w = Model(db);
        try
        {
            var first = w.Run(null);
            var cfg = w.ToConfig();
            var priv = Path.Combine(cfg.ResolvedDataDirectory, "private");
            // Eski kurulumdan kalmış, veritabanıyla eşleşmeyen liste ve kilitli hesap
            File.WriteAllText(Path.Combine(priv, "MEDORA_Kullanici_Listesi.xlsx"), "eski");
            using (var c = new SqlConnection(E.Config.ConnectionString(db)))
                c.Execute("UPDATE dbo.Users SET FailedLoginCount=9, LockoutUntil=DATEADD(hour,1,SYSUTCDATETIME()) WHERE IsSuperAdmin=1");
            var svc = new MEDORA.Data.App.MedoraServices(cfg);
            Assert.False(svc.Auth.Login("yusuf.polat", first.Install.SuperAdminTempPassword, "Staff", "Test", "PC", "127.0.0.1").Success); // kilitli

            var r = PasswordReset.Run(cfg, true);
            Assert.NotEqual(first.Install.SuperAdminTempPassword, r.AdminPassword);
            var login = svc.Auth.Login("yusuf.polat", r.AdminPassword, "Staff", "Test", "PC", "127.0.0.1");
            Assert.True(login.Success, login.ErrorKey);
            Assert.False(svc.Auth.Login("yusuf.polat", first.Install.SuperAdminTempPassword, "Staff", "Test", "PC", "127.0.0.1").Success); // eski parola geçersiz
            Assert.Contains(File.ReadAllLines(r.TextFile), l => l.StartsWith("Geçici parola") && l.Contains(r.AdminPassword));
            using (var wb = new ClosedXML.Excel.XLWorkbook(r.Workbook))
                Assert.Equal(r.AdminPassword, wb.Worksheet(1).Cell(4, 7).GetString());
            Assert.True(Directory.GetFiles(Path.Combine(priv, "eski"), "*", SearchOption.AllDirectories).Length >= 2); // eski listeler silinmedi, taşındı
            using (var c = new SqlConnection(E.Config.ConnectionString(db)))
            {
                Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE IsSuperAdmin=1 AND MustChangePassword=1"));
                Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Action=N'PasswordReset'"));
                Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Detail LIKE '%' + @p + '%'", new { p = r.AdminPassword }));
            }
        }
        finally { DropOwn(db); try { Directory.Delete(w.DataDirectory, true); } catch { } }
    }
}
