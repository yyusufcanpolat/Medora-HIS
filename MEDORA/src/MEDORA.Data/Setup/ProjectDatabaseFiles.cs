using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>Yerel eğitim projesinin MDF/LDF yaşam döngüsü. Başka DB hedeflerine dokunmaz.</summary>
public static class ProjectDatabaseFiles
{
    private const string Name = "medoraDB";
    private static string Literal(string s) => "N'" + s.Replace("'", "''") + "'";

    // Sadece gerçekten boş yeni paket: aynı klasör adına ait eski SQL kaydıyla çakışma önlenir.
    // Eski MDF/LDF veya çalışma verisi varsa kimlik değiştirilmez.
    public static void InitializeFreshIdentity(MedoraConfig cfg)
    {
        if (!cfg.ProjectDatabase || File.Exists(cfg.ProjectIdentityPath) || File.Exists(cfg.ProjectMdf) ||
            File.Exists(cfg.ProjectLdf) || File.Exists(EngineFile(cfg))) return;
        if (Directory.Exists(cfg.ResolvedDataDirectory) && Directory.EnumerateFiles(cfg.ResolvedDataDirectory, "*", SearchOption.AllDirectories).Any()) return;
        Directory.CreateDirectory(cfg.ProjectDatabaseDirectory);
        try
        {
            using var stream = new FileStream(cfg.ProjectIdentityPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream);
            writer.Write(Guid.NewGuid().ToString("N"));
        }
        catch (IOException) when (File.Exists(cfg.ProjectIdentityPath)) { }
    }

    public static void Start(MedoraConfig cfg)
    {
        if (!cfg.ProjectDatabase) { LocalDb.EnsureStarted(cfg.Server); return; }
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Bu proje SQL Server 2022 veya 2025 LocalDB ile Windows üzerinde çalışır.");
        if (!cfg.IntegratedSecurity || cfg.Database != Name) throw new InvalidOperationException("Proje veritabanı hedefi geçersiz.");
        CheckPair(cfg);
        var message = LocalDb.EnsureProjectStarted(cfg.EffectiveServer, ReadEngineMajor(cfg), File.Exists(cfg.ProjectMdf));
        try { using var m = OpenMaster(cfg); }
        catch (Exception ex) { throw new InvalidOperationException("SQL Server 2022/2025 Express LocalDB bağlantısı doğrulanamadı. " + message + " | " + ex.Message, ex); }
    }

    private static SqlConnection OpenMaster(MedoraConfig cfg)
    {
        var b = new SqlConnectionStringBuilder(cfg.ConnectionString("master")) { Pooling = false, ConnectTimeout = 30 };
        var c = new SqlConnection(b.ConnectionString);
        try
        {
            c.Open();
            var major = EngineMajor(c);
            if (major is not (16 or 17) ||
                c.ExecuteScalar<int>("SELECT CONVERT(int, SERVERPROPERTY('IsLocalDB'))") != 1)
                throw new InvalidOperationException("SQL Server 2022 (16.x) veya 2025 (17.x) LocalDB dışında işlem yapılmadı.");
            if (ReadEngineMajor(cfg) is int required && required != major)
                throw new InvalidOperationException($"medoraDB {required}.x motorunda oluşturulmuş; mevcut örnek {major}.x. Otomatik motor geçişi yapılmadı.");
            return c;
        }
        catch { c.Dispose(); throw; }
    }

    private static int EngineMajor(SqlConnection c) => c.ExecuteScalar<int>("SELECT CONVERT(int, SERVERPROPERTY('ProductMajorVersion'))");

    private static string EngineFile(MedoraConfig cfg) => Path.Combine(cfg.ProjectDatabaseDirectory, "medoraDB.engine");

    private static int? ReadEngineMajor(MedoraConfig cfg)
    {
        var path = EngineFile(cfg);
        if (!File.Exists(path)) return null;
        if (!int.TryParse(File.ReadAllText(path).Trim(), out var major) || major is not (16 or 17))
            throw new InvalidOperationException("medoraDB.engine sürüm bilgisi geçersiz; dosyalar korunuyor.");
        return major;
    }

    private static void RememberEngine(SqlConnection c, MedoraConfig cfg)
    {
        var major = EngineMajor(c);
        var existing = ReadEngineMajor(cfg);
        if (existing == major) return;
        if (existing != null) throw new InvalidOperationException("medoraDB motor sürümü değiştirilemez.");
        // Çağıran oturum proje veritabanı kilidini tutar.
        var path = EngineFile(cfg);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, major.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void Lock(SqlConnection c)
    {
        var code = c.ExecuteScalar<int>("DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource=N'MEDORA.ProjectFiles', @LockMode='Exclusive', @LockOwner='Session', @LockTimeout=30000; SELECT @r;", commandTimeout: 40);
        if (code < 0) throw new InvalidOperationException("Veritabanı hazırlama kilidi alınamadı. Tekrar deneyin.");
    }

    private static bool Registered(SqlConnection c) => c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.databases WHERE name=@n", new { n = Name }) != 0;

    private static void CheckPaths(SqlConnection c, MedoraConfig cfg)
    {
        var paths = c.Query<string>("SELECT physical_name FROM sys.master_files WHERE database_id=DB_ID(@n)", new { n = Name }).ToArray();
        var expected = new[] { cfg.ProjectMdf, cfg.ProjectLdf };
        if (paths.Length != 2 || !expected.All(x => paths.Any(y => string.Equals(Path.GetFullPath(y), x, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("medoraDB başka dosyalara bağlı. Hiçbir dosya değiştirilmedi; eski konumda güvenli ayırma yapın.");
    }

    private static void CheckPair(MedoraConfig cfg)
    {
        if (File.Exists(cfg.ProjectMdf) != File.Exists(cfg.ProjectLdf))
            throw new InvalidOperationException("MDF/LDF çiftinden biri eksik. Otomatik yeni veritabanı veya log oluşturulmadı; yedeği kullanın.");
    }

    private static bool IsMedora(SqlConnection c) => c.ExecuteScalar<int>(
        "SELECT COUNT(*) FROM [medoraDB].sys.tables WHERE name IN (N'SchemaInfo',N'Users',N'Patients',N'Settings')") == 4;

    // İlk kurulumda oluştur, taşınmış dosyaları bağla. Normal açılışta yoksa dur; boş DB üretme.
    public static bool Prepare(MedoraConfig cfg, bool allowCreate)
    {
        if (!cfg.ProjectDatabase) return false;
        if (allowCreate) InitializeFreshIdentity(cfg);
        Start(cfg);
        using var m = OpenMaster(cfg);
        Lock(m);
        CheckPair(cfg);
        bool created = false;
        if (Registered(m))
        {
            CheckPaths(m, cfg);
            if (!File.Exists(cfg.ProjectMdf) || !File.Exists(cfg.ProjectLdf))
                throw new InvalidOperationException("Eski SQL kaydı mevcut fakat MDF/LDF bulunamadı. Eski dosyaları yedekten geri getirin veya temiz ZIP'i farklı klasöre açın. Eski SQL kaydı silinmedi.");
        }
        else if (File.Exists(cfg.ProjectMdf))
        {
            if (ReadEngineMajor(cfg) == null && EngineMajor(m) != 16)
                throw new InvalidOperationException("Eski sürüm bilgisi olmayan MDF/LDF dosyaları 2025 motorunda otomatik yükseltilmez. Önce 2022 ile açıp güvenle ayırın veya yeni bir proje kurun.");
            m.Execute($"CREATE DATABASE [medoraDB] ON (FILENAME={Literal(cfg.ProjectMdf)}), (FILENAME={Literal(cfg.ProjectLdf)}) FOR ATTACH", commandTimeout: 180);
            CheckPaths(m, cfg);
        }
        else
        {
            if (ReadEngineMajor(cfg) != null) throw new InvalidOperationException("Sürüm bilgisi mevcut ancak MDF/LDF dosyaları yok. Yeni veritabanı oluşturulmadı; yedeği geri getirin.");
            if (!allowCreate) throw new InvalidOperationException("medoraDB bulunamadı. Önce KURULUM.bat çalıştırın veya mevcut MDF/LDF çiftini geri getirin.");
            // Var olan çalışma verisi bulunuyorsa yanlışlıkla boş DB oluşturma.
            if (Directory.Exists(cfg.ResolvedDataDirectory) && Directory.EnumerateFiles(cfg.ResolvedDataDirectory, "*", SearchOption.AllDirectories).Any())
                throw new InvalidOperationException("Veri klasörü dolu ancak medoraDB dosyaları yok. Eski veritabanı yedeğini geri getirin veya yeni boş proje klasörü kullanın.");
            Directory.CreateDirectory(cfg.ProjectDatabaseDirectory);
            m.Execute($"CREATE DATABASE [medoraDB] ON PRIMARY (NAME=N'medoraDB', FILENAME={Literal(cfg.ProjectMdf)}) LOG ON (NAME=N'medoraDB_log', FILENAME={Literal(cfg.ProjectLdf)})", commandTimeout: 180);
            created = true;
            CheckPaths(m, cfg);
        }
        if (!File.Exists(cfg.ProjectMdf) || !File.Exists(cfg.ProjectLdf)) throw new InvalidOperationException("Veritabanı dosyaları eksik veya erişilemiyor.");
        if (!created && !IsMedora(m))
        {
            var tables = m.ExecuteScalar<int>("SELECT COUNT(*) FROM [medoraDB].sys.tables WHERE is_ms_shipped=0");
            if (!allowCreate || tables != 0) throw new InvalidOperationException("Bu dosyalar geçerli bir MEDORA veritabanı değil. Kurulum durduruldu.");
            // Önceki kurulum şema uygulanmadan kesilmişse boş veritabanı yeniden kullanılabilir.
            if (EngineMajor(m) == 17) m.Execute("ALTER DATABASE [medoraDB] SET COMPATIBILITY_LEVEL = 160");
        }
        if (created && EngineMajor(m) == 17) m.Execute("ALTER DATABASE [medoraDB] SET COMPATIBILITY_LEVEL = 160");
        RememberEngine(m, cfg);
        return created;
    }

    public static void VerifyKey(MedoraConfig cfg)
    {
        if (!cfg.ProjectDatabase) return;
        using var c = new SqlConnection(cfg.ConnectionString());
        c.Open();
        var expected = c.ExecuteScalar<string>("SELECT [Value] FROM dbo.Settings WHERE [Key]=N'security.keyId'");
        var keyPath = Path.Combine(cfg.KeysDirectory, "master.key");
        if ((!string.IsNullOrEmpty(expected) || File.Exists(keyPath)) &&
            (!MEDORA.Core.Security.KeyStore.TryRead(keyPath, out var key) || (!string.IsNullOrEmpty(expected) && MEDORA.Core.Security.KeyStore.KeyIdOf(key) != expected)))
            throw new InvalidOperationException("Mevcut şifreleme anahtarı okunamıyor veya bu bilgisayara ait değil. Veritabanı ve data klasörünü koruyun; eski bilgisayarda anahtar kurtarma gerekir.");
    }

    public static void Detach(MedoraConfig cfg)
    {
        if (!cfg.ProjectDatabase) throw new InvalidOperationException("Ayırma yalnız proje veritabanı modunda kullanılabilir.");
        Start(cfg);
        SqlConnection.ClearAllPools();
        using var m = OpenMaster(cfg);
        Lock(m);
        CheckPair(cfg);
        if (!Registered(m))
        {
            if (!File.Exists(cfg.ProjectMdf)) throw new InvalidOperationException("Veritabanı dosyaları bulunamadı.");
            return;
        }
        CheckPaths(m, cfg);
        if (!IsMedora(m)) throw new InvalidOperationException("MEDORA şeması doğrulanamadı.");
        RememberEngine(m, cfg);
        // Aktif bağlantı varsa SQL işlemi reddeder. Zorla kapatma, DROP veya log yeniden oluşturma yok.
        m.Execute("EXEC master.sys.sp_detach_db @dbname=@n", new { n = Name }, commandTimeout: 60);
        if (Registered(m) || !File.Exists(cfg.ProjectMdf) || !File.Exists(cfg.ProjectLdf))
            throw new InvalidOperationException("Ayırma doğrulanamadı. Klasörü henüz taşımayın.");
    }
}
