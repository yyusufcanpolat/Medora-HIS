using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>
/// Grafik kurulum sihirbazının arayüzden bağımsız mantığı (masaüstü uygulamasındaki sihirbaz yalnız bu sınıfı çağırır).
/// Adımlar: 1) SQL Server bağlantısı → 2) hedef veritabanı, veri klasörü, web portu, başlangıç verisi → 3) kurulum ve özet.
/// Güvenlik: SQL parolası yalnız bellekte ve bu işlemin ortam değişkeninde tutulur, ayar dosyasına yazılmaz;
/// mevcut olup MEDORA'ya ait olmayan veritabanlarına (ör. MedoraHISDemo) ve sistem veritabanlarına kurulum yapılmaz.
/// </summary>
public sealed class SetupWizardModel
{
    public string Server { get; set; } = @".\SQLEXPRESS";
    public bool RequireTrustedSqlCertificate { get; set; }
    public bool IntegratedSecurity { get; set; } = true;
    public string SqlUser { get; set; }
    public string SqlPassword { get; set; }
    public string Database { get; set; } = "MEDORA";
    public string DataDirectory { get; set; } = "";
    public int WebPort { get; set; } = 5080;
    public bool TrainingData { get; set; }

    private static readonly string[] SystemDatabases = { "master", "model", "msdb", "tempdb" };

    public MedoraConfig ToConfig() => new()
    {
        Server = Server?.Trim(), RequireTrustedSqlCertificate = RequireTrustedSqlCertificate, Database = Database?.Trim(), IntegratedSecurity = IntegratedSecurity,
        SqlUser = IntegratedSecurity ? null : SqlUser?.Trim(), DataDirectory = DataDirectory?.Trim() ?? "", WebPort = WebPort,
    };

    /// <summary>1. adım alan denetimi; hata anahtarları döner (boş liste = geçerli).</summary>
    public List<string> ValidateConnection()
    {
        var e = new List<string>();
        if (string.IsNullOrWhiteSpace(Server) || Server.Length > 200 || Server.IndexOfAny(new[] { ';', '=' }) >= 0) e.Add("wiz.err.server");
        if (!IntegratedSecurity)
        {
            if (string.IsNullOrWhiteSpace(SqlUser) || SqlUser.IndexOfAny(new[] { ';', '=' }) >= 0) e.Add("wiz.err.sqlUser");
            if (string.IsNullOrEmpty(SqlPassword)) e.Add("wiz.err.sqlPassword");
        }
        return e;
    }

    /// <summary>1. adım: bağlantıyı dener (yalnız master'a bağlanır, hiçbir şey değiştirmez).</summary>
    public ServerInfo TestConnection()
    {
        ApplySecret();
        return new DatabaseInstaller(ToConfig()).Probe();
    }

    /// <summary>2. adım denetimi: hedef veritabanı adı, mevcutsa MEDORA'ya ait olup olmadığı, port ve veri klasörü.</summary>
    public List<string> ValidateTarget()
    {
        var e = new List<string>();
        var db = Database?.Trim();
        if (!MedoraConfig.IsSafeDbName(db)) e.Add("wiz.err.dbName");
        else if (db.StartsWith("MedoraHIS", StringComparison.OrdinalIgnoreCase) || SystemDatabases.Contains(db, StringComparer.OrdinalIgnoreCase)) e.Add("wiz.err.dbProtected");
        if (WebPort is < 1024 or > 65535) e.Add("wiz.err.port");
        if (!string.IsNullOrWhiteSpace(DataDirectory))
        {
            var d = Environment.ExpandEnvironmentVariables(DataDirectory.Trim());
            if (!Path.IsPathRooted(d) || d.IndexOfAny(Path.GetInvalidPathChars()) >= 0) e.Add("wiz.err.dataDir");
        }
        if (e.Count > 0) return e;
        ApplySecret();
        using var m = new SqlConnection(ToConfig().ConnectionString("master"));
        m.Open();
        if (m.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.databases WHERE name=@db", new { db }) > 0)
        {
            // Var olan veritabanı yalnız boşsa veya bir MEDORA veritabanıysa kabul edilir (şema güncellenir, veri korunur)
            var tables = m.ExecuteScalar<int>($"SELECT COUNT(*) FROM [{db}].sys.tables");
            var medora = m.ExecuteScalar<int>($"SELECT COUNT(*) FROM [{db}].sys.tables WHERE name IN (N'Users', N'AuditLog', N'Patients', N'Settings')");
            if (tables > 0 && medora < 4) e.Add("wiz.err.foreignDb");
        }
        else if (m.ExecuteScalar<int>("SELECT CASE WHEN HAS_PERMS_BY_NAME(NULL, NULL, 'CREATE ANY DATABASE')=1 OR IS_SRVROLEMEMBER('dbcreator')=1 OR IS_SRVROLEMEMBER('sysadmin')=1 THEN 1 ELSE 0 END") != 1)
            e.Add("wiz.err.noCreate");
        return e;
    }

    /// <summary>3. adım: kurulum (+ isteğe bağlı başlangıç verisi) ve parolasız ayar dosyasının yazılması.</summary>
    public SetupOutcome Run(string settingsPath, Action<string> log = null)
    {
        if (!string.IsNullOrEmpty(settingsPath) && File.Exists(settingsPath))
        {
            var existing = MedoraConfig.Load(settingsPath);
            if (existing.RequireTrustedSqlCertificate) RequireTrustedSqlCertificate = true;
        }
        var errors = ValidateConnection().Concat(ValidateTarget()).ToList();
        if (errors.Count > 0) throw new MedoraException(errors[0]);
        var cfg = ToConfig();
        var install = new DatabaseInstaller(cfg).Install("Empty", log);
        var outcome = new SetupOutcome { Install = install };
        if (install.SuperAdminCreated) PasswordReset.ArchiveOldLists(cfg); // önceki kurulumların listeleri artık geçersiz
        if (TrainingData)
        {
            using var c = new SqlConnection(cfg.ConnectionString());
            var hasPatients = c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Patients") > 0;
            if (hasPatients) log?.Invoke("Başlangıç verisi zaten yüklü; tekrar yüklenmedi.");
            else outcome.Seed = new TrainingDataSeeder(cfg).Run(log);
        }
        var newDoctors=TrainingAssistants.EnsureDoctors(cfg);
        if(newDoctors.Count>0){outcome.Seed ??= new SeedResult(); outcome.Seed.Credentials=outcome.Seed.Credentials.Concat(newDoctors).ToArray();}
        PostInstall.Run(cfg, log, TrainingData);
        var newAssistants = TrainingAssistants.Ensure(cfg);
        if (newAssistants.Count > 0) { outcome.Seed ??= new SeedResult(); outcome.Seed.Credentials = outcome.Seed.Credentials.Concat(newAssistants).ToArray(); }
        outcome.CredentialTextFile = CredentialList.Write(cfg, install, outcome.Seed);
        if (install.SuperAdminCreated || newAssistants.Count > 0) CredentialList.WriteWorkbook(cfg, outcome.Seed?.Credentials ?? Array.Empty<SeedCredential>(), install.SuperAdminUsername, install.SuperAdminCreated ? install.SuperAdminTempPassword : null);
        else if (outcome.Seed == null) log?.Invoke("Mevcut kurulum: hiçbir parola değiştirilmedi. Giriş kabul edilmezse Araclar\\PAROLA_SIFIRLA.bat çalıştırın.");
        if (!string.IsNullOrEmpty(settingsPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!);
            cfg.Save(settingsPath); // SQL parolası yazılmaz (ConnectionString onu MEDORA_SQL_PASSWORD ortam değişkeninden okur)
            outcome.SettingsPath = Path.GetFullPath(settingsPath);
        }
        return outcome;
    }

    private void ApplySecret()
    {
        LocalDb.EnsureStarted(Server);
        if (!IntegratedSecurity) Environment.SetEnvironmentVariable("MEDORA_SQL_PASSWORD", SqlPassword ?? "", EnvironmentVariableTarget.Process);
    }
}

public sealed class SetupOutcome
{
    public InstallResult Install { get; init; }
    public SeedResult Seed { get; set; }
    public string SettingsPath { get; set; }
    public string CredentialTextFile { get; set; }
}
