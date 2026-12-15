using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Infrastructure;

/// <summary>
/// Tek yapılandırma noktası: medora.settings.json. Aranma sırası:
/// 1) MEDORA_SETTINGS ortam değişkeni, 2) uygulama klasörü, 3) üst klasörlerde config/medora.settings.json.
/// Parola içermemesi için Windows Tümleşik Kimlik Doğrulaması varsayılandır.
/// </summary>
public sealed class MedoraConfig
{
    public string Server { get; set; } = @".\SQLEXPRESS";
    public bool RequireTrustedSqlCertificate { get; set; } = false;
    public string Database { get; set; } = "MEDORA";
    // Yalnız dağıtılan yerel proje ayarlarında etkin; diğer sunucu yapılandırmaları değişmez.
    public bool ProjectDatabase { get; set; }
    public string ProjectDatabaseDirectory => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(SourcePath ?? throw new InvalidOperationException("Proje ayar dosyası bulunamadı."))!, "..", "Database"));
    public string ProjectMdf => Path.Combine(ProjectDatabaseDirectory, "medoraDB.mdf");
    public string ProjectLdf => Path.Combine(ProjectDatabaseDirectory, "medoraDB_log.ldf");
    public string ProjectIdentityPath => Path.Combine(ProjectDatabaseDirectory, "medoraDB.instance");
    private string ProjectInstanceKey
    {
        get
        {
            if (!File.Exists(ProjectIdentityPath)) return ProjectDatabaseDirectory.ToUpperInvariant();
            var identity = File.ReadAllText(ProjectIdentityPath).Trim();
            if (!Guid.TryParseExact(identity, "N", out _)) throw new InvalidOperationException("medoraDB.instance geçersiz; dosyalar korunuyor.");
            return ProjectDatabaseDirectory.ToUpperInvariant() + "|" + identity;
        }
    }
    // Aynı Windows kullanıcısının farklı proje kopyaları birbirlerinin veritabanına bağlanmaz.
    // MEDORA2022_ eski kurulumlarla bağlantıyı koruyan örnek adı önekidir; motor sürümünü belirlemez.
    public string EffectiveServer => ProjectDatabase
        ? @"(localdb)\MEDORA2022_" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(ProjectInstanceKey)))[..16]
        : Server;
    public bool IntegratedSecurity { get; set; } = true;
    /// <summary>Yalnız SQL kimlik doğrulaması gerekiyorsa; parola dosyada değil MEDORA_SQL_PASSWORD ortam değişkeninde tutulur.</summary>
    public string SqlUser { get; set; }
    public string DataDirectory { get; set; } = "";
    public int WebPort { get; set; } = 5080;
    public int ConnectTimeoutSeconds { get; set; } = 8;
    public int BackupRetentionCount { get; set; } = 14;
    /// <summary>SQL Server'ın .bak dosyasını yazacağı klasör (sunucunun gördüğü yol). Boşsa yedek klasörü kullanılır (LocalDB/aynı makine).</summary>
    public string SqlBackupServerPath { get; set; } = "";
    /// <summary>Aynı klasörün bu uygulamadan görünen yolu. Boşsa SqlBackupServerPath ile aynıdır.</summary>
    public string SqlBackupLocalPath { get; set; } = "";
    public string SourcePath { get; private set; }

    public static MedoraConfig Current { get; set; }

    public string ConnectionString(string database = null)
    {
        var b = new SqlConnectionStringBuilder
        {
            DataSource = EffectiveServer,
            InitialCatalog = database ?? Database,
            TrustServerCertificate = !RequireTrustedSqlCertificate,
            Encrypt = RequireTrustedSqlCertificate ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
            ConnectTimeout = ConnectTimeoutSeconds,
            ApplicationName = "MEDORA",
            MultipleActiveResultSets = false,
            Pooling = true,
            MaxPoolSize = 200
        };
        if (IntegratedSecurity) b.IntegratedSecurity = true;
        else
        {
            b.UserID = SqlUser;
            b.Password = Environment.GetEnvironmentVariable("MEDORA_SQL_PASSWORD") ?? "";
        }
        return b.ConnectionString;
    }

    public string ResolvedDataDirectory
    {
        get
        {
            var d = string.IsNullOrWhiteSpace(DataDirectory)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolderOption.Create), "MEDORA")
                : Environment.ExpandEnvironmentVariables(DataDirectory);
            if (!Path.IsPathRooted(d) && SourcePath != null) d = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(SourcePath)!, d));
            return d;
        }
    }
    public string FilesDirectory => Path.Combine(ResolvedDataDirectory, "files");
    public string KeysDirectory => Path.Combine(ResolvedDataDirectory, "keys");
    public string BackupDirectory => Path.Combine(ResolvedDataDirectory, "backups");
    public string LogDirectory => Path.Combine(ResolvedDataDirectory, "logs");
    public string SqlBackupServerDir => string.IsNullOrWhiteSpace(SqlBackupServerPath) ? Path.Combine(BackupDirectory, "sql") : SqlBackupServerPath;
    public string SqlBackupLocalDir => string.IsNullOrWhiteSpace(SqlBackupLocalPath) ? SqlBackupServerDir : SqlBackupLocalPath;
    public string WebUrl => $"http://127.0.0.1:{WebPort}";

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true, WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static MedoraConfig Load(string explicitPath = null)
    {
        var path = explicitPath ?? Find();
        if (explicitPath != null && !File.Exists(explicitPath)) throw new FileNotFoundException("MEDORA ayar dosyası bulunamadı.", explicitPath);
        MedoraConfig cfg;
        if (path != null && File.Exists(path))
        {
            cfg = JsonSerializer.Deserialize<MedoraConfig>(File.ReadAllText(path), JsonOpts) ?? new MedoraConfig();
            cfg.SourcePath = Path.GetFullPath(path);
        }
        else cfg = new MedoraConfig();
        // Projeye özel dosya modunda ortam değişkenleri hedefi başka bir sunucuya yönlendiremez.
        if (cfg.ProjectDatabase)
        {
            if (!string.Equals(cfg.Database, "medoraDB", StringComparison.OrdinalIgnoreCase) || !cfg.IntegratedSecurity)
                throw new InvalidOperationException("Proje veritabanı medoraDB ve Windows kimlik doğrulaması gerektirir.");
            if (cfg.SourcePath == null) throw new InvalidOperationException("Proje ayar dosyası gerekli.");
            cfg.Database = "medoraDB";
            cfg.Server = @"(localdb)\MEDORA2022";
            cfg.DataDirectory = Path.Combine("..", "data");
            if (cfg.WebPort is < 1024 or > 65535) cfg.WebPort = 5080;
            cfg.SqlBackupServerPath = cfg.SqlBackupLocalPath = "";
            return cfg;
        }
        // Ortam değişkenleri dosyayı geçersiz kılabilir (test ve CI için)
        var env = Environment.GetEnvironmentVariable("MEDORA_SERVER"); if (!string.IsNullOrEmpty(env)) cfg.Server = env;
        env = Environment.GetEnvironmentVariable("MEDORA_DATABASE"); if (!string.IsNullOrEmpty(env)) cfg.Database = env;
        env = Environment.GetEnvironmentVariable("MEDORA_SQL_USER"); if (!string.IsNullOrEmpty(env)) { cfg.SqlUser = env; cfg.IntegratedSecurity = false; }
        env = Environment.GetEnvironmentVariable("MEDORA_DATA_DIR"); if (!string.IsNullOrEmpty(env)) cfg.DataDirectory = env;
        env = Environment.GetEnvironmentVariable("MEDORA_SQL_BACKUP_SERVER_PATH"); if (!string.IsNullOrEmpty(env)) cfg.SqlBackupServerPath = env;
        env = Environment.GetEnvironmentVariable("MEDORA_SQL_BACKUP_LOCAL_PATH"); if (!string.IsNullOrEmpty(env)) cfg.SqlBackupLocalPath = env;
        env = Environment.GetEnvironmentVariable("MEDORA_WEB_PORT"); if (int.TryParse(env, out var port)) cfg.WebPort = port;
        if (cfg.WebPort is < 1024 or > 65535) cfg.WebPort = 5080;
        if (!IsSafeDbName(cfg.Database)) throw new InvalidOperationException("Geçersiz veritabanı adı: " + cfg.Database);
        return cfg;
    }

    public void Save(string path)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(new { Server, RequireTrustedSqlCertificate, Database, ProjectDatabase, IntegratedSecurity, SqlUser, DataDirectory, WebPort, ConnectTimeoutSeconds, BackupRetentionCount, SqlBackupServerPath, SqlBackupLocalPath }, JsonOpts));
    }

    public static bool IsSafeDbName(string name) => !string.IsNullOrEmpty(name) && name.Length <= 100 && name.All(c => char.IsLetterOrDigit(c) || c == '_');

    private static string Find()
    {
        var env = Environment.GetEnvironmentVariable("MEDORA_SETTINGS");
        if (!string.IsNullOrEmpty(env)) return env;
        var dir = AppContext.BaseDirectory;
        var local = Path.Combine(dir, "medora.settings.json");
        if (File.Exists(local)) return local;
        var d = new DirectoryInfo(dir);
        for (int i = 0; i < 8 && d != null; i++, d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "config", "medora.settings.json");
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
