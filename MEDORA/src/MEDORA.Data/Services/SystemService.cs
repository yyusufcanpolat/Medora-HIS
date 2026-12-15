using System.Data;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using MEDORA.Core.Imaging;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed class HealthItem { public string Component { get; set; } public bool Ok { get; set; } public int? LatencyMs { get; set; } public string Detail { get; set; } }

/// <summary>
/// Sistem: kurum ayarları ve logo, modül aç/kapa (çekirdek modüller kapatılamaz), servis sağlığı, işlem geçmişi sorgusu,
/// şifreli yedekleme ve AYRI bir veritabanına geri yükleme testi. Canlı MEDORA veritabanının üzerine geri yükleme bu ekrandan yapılmaz.
/// </summary>
public sealed class SystemService : ServiceBase
{
    private readonly FileStore _files;
    private readonly FileCrypto _crypto;
    public SystemService(Db db, AuditService audit, FileStore files, FileCrypto crypto) : base(db, audit) { _files = files; _crypto = crypto; }

    // ---------------- Ayarlar ----------------
    public static readonly string[] EditableSettings =
    {
        "hospital.name", "hospital.nameEn", "hospital.sloganTr", "hospital.sloganEn", "hospital.address", "hospital.phone", "hospital.email", "hospital.hoursTr", "hospital.hoursEn",
        "hospital.colorPrimary", "hospital.colorDark", "hospital.colorAccent", "policy.lockoutThreshold", "policy.lockoutMinutes", "policy.sessionTimeoutMinutes", "policy.recoveryCodeMinutes",
        "policy.passwordHistory", "files.maxUploadMb", "backup.dailyEnabled", "backup.dailyHour", "tickets.slaHours.Critical", "tickets.slaHours.High", "tickets.slaHours.Normal", "tickets.slaHours.Low",
        "hospital.mapQuery"
    };

    public Dictionary<string, string> Settings(UserContext ctx)
    {
        Require(ctx, "system.view");
        return Db.Query<(string K, string V)>("SELECT [Key],[Value] FROM dbo.Settings").ToDictionary(x => x.K, x => x.V ?? "");
    }

    public string Setting(string key) => Db.Scalar<string>("SELECT [Value] FROM dbo.Settings WHERE [Key]=@key", new { key });

    public void SaveSetting(UserContext ctx, string key, string value) => SaveSettings(ctx, new Dictionary<string,string> { [key] = value });

    private static string ValidateSetting(string key, string value)
    {
        if (!EditableSettings.Contains(key)) throw new ValidationException("err.validation", key);
        value = value?.Trim() ?? "";
        if (key.StartsWith("policy.") || key.StartsWith("tickets.") || key.StartsWith("backup.") || key == "files.maxUploadMb")
        {
            if (!int.TryParse(value, out var n) || n < 0 || n > 10000) throw new ValidationException("err.validation", key);
            if (key == "policy.lockoutThreshold" && n is < 3 or > 20) throw new ValidationException("err.validation", key);
            if (key == "files.maxUploadMb" && n is < 1 or > 200) throw new ValidationException("err.validation", key);
        }
        if (key.StartsWith("hospital.color") && !System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9A-Fa-f]{6}$")) throw new ValidationException("err.validation", key);
        if (value.Length > 1000) throw new ValidationException("err.validation", key);
        return value;
    }

    public void SaveSettings(UserContext ctx, IReadOnlyDictionary<string,string> values)
    {
        Require(ctx, "system.edit");
        var validated = values.ToDictionary(k => k.Key, k => ValidateSetting(k.Key, k.Value));
        Db.Tx((c, tx) =>
        {
            foreach (var pair in validated)
            {
                c.Execute(@"MERGE dbo.Settings WITH (HOLDLOCK) AS t USING (SELECT @key k) s ON t.[Key]=s.k WHEN MATCHED THEN UPDATE SET [Value]=@value, UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UserId
WHEN NOT MATCHED THEN INSERT([Key],[Value],UpdatedBy) VALUES(@key,@value,@UserId);", new { key=pair.Key, value=pair.Value, ctx.UserId }, tx);
                Audit.Write(ctx, "SaveSetting", "Setting", pair.Key, "Success", null, c, tx);
            }
        });
    }

    public void UploadLogo(UserContext ctx, string fileName, byte[] data)
    {
        Require(ctx, "system.edit");
        var id = _files.Save(data, "Logo", fileName, ctx.UserId);
        Db.Exec("UPDATE dbo.Settings SET [Value]=@v, UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UserId WHERE [Key]=N'hospital.logoFileId'", new { v = id.ToString(), ctx.UserId });
        Audit.Write(ctx, "UploadLogo", "Setting", "hospital.logoFileId");
    }

    /// <summary>Logo yoksa null (arayüz yerleşik MEDORA amblemini çizer).</summary>
    public byte[] Logo()
    {
        var v = Setting("hospital.logoFileId");
        return Guid.TryParse(v, out var id) ? _files.Read(id) : null;
    }

    public DataTable Modules(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "system.view");
        return ListPaging.Read(Db, "SELECT Code, NameTr, NameEn, GroupCode, IsEnabled, IsCore FROM dbo.Modules ORDER BY SortOrder", null, pageRequest, "", "Code", false, key: "Code");
    }

    public void SetModuleEnabled(UserContext ctx, string code, bool enabled)
    {
        Require(ctx, "system.approve", "Module", code);
        var core = Db.Scalar<bool?>("SELECT IsCore FROM dbo.Modules WHERE Code=@code", new { code }) ?? throw new NotFoundException();
        if (core && !enabled) throw new MedoraException("err.coreContent");
        Db.Exec("UPDATE dbo.Modules SET IsEnabled=@enabled WHERE Code=@code", new { code, enabled });
        Audit.Write(ctx, enabled ? "EnableModule" : "DisableModule", "Module", code);
    }

    // ---------------- İşlem geçmişi ----------------
    public DataTable AuditLog(UserContext ctx, DateTime fromUtc, DateTime toUtc, string user = null, string action = null, string result = null, string entityType = null, int top = 2000, ListPageRequest pageRequest = null)
    {
        Require(ctx, "audit.view");
        return ListPaging.Read(Db, @"SELECT TOP (@top) Id, At, Username, RoleCode, Action, EntityType, EntityId, Result, Detail, Client, MachineName, IpAddress, IsSample FROM dbo.AuditLog
WHERE At>=@fromUtc AND At<@toUtc AND (@user IS NULL OR Username LIKE @user) AND (@action IS NULL OR Action LIKE @action) AND (@result IS NULL OR Result=@result) AND (@entityType IS NULL OR EntityType=@entityType)
ORDER BY Id DESC", new { top, fromUtc, toUtc, user = string.IsNullOrWhiteSpace(user) ? null : "%" + user + "%", action = string.IsNullOrWhiteSpace(action) ? null : "%" + action + "%", result, entityType }, pageRequest, "", "Id DESC", false);
    }

    public DataTable Errors(UserContext ctx, int top = 200, ListPageRequest pageRequest = null)
    {
        Require(ctx, "system.view");
        return ListPaging.Read(Db, "SELECT TOP (@top) Id, At, Source, Message, UserId FROM dbo.ErrorLog ORDER BY Id DESC", new { top }, pageRequest, "", "Id DESC", false);
    }

    // ---------------- Sağlık ----------------
    public List<HealthItem> Health(UserContext ctx, bool record = true)
    {
        Require(ctx, "system.view");
        var list = new List<HealthItem>();
        var sw = Stopwatch.StartNew();
        try { Db.Scalar<int>("SELECT 1"); list.Add(new HealthItem { Component = "Database", Ok = true, LatencyMs = (int)sw.ElapsedMilliseconds, Detail = Db.Config.Database }); }
        catch (Exception ex) { list.Add(new HealthItem { Component = "Database", Ok = false, Detail = ex.Message.Length > 200 ? ex.Message[..200] : ex.Message }); return list; }

        sw.Restart();
        bool webOk = false;
        try { using var tcp = new TcpClient(); webOk = tcp.ConnectAsync("127.0.0.1", Db.Config.WebPort).Wait(800) && tcp.Connected; } catch { }
        list.Add(new HealthItem { Component = "Web", Ok = webOk, LatencyMs = webOk ? (int)sw.ElapsedMilliseconds : null, Detail = Db.Config.WebUrl });

        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(Db.Config.ResolvedDataDirectory));
            var d = new DriveInfo(root!);
            var freeGb = d.AvailableFreeSpace / 1024d / 1024 / 1024;
            list.Add(new HealthItem { Component = "Disk", Ok = freeGb > 2, Detail = $"{freeGb:0.0} GB" });
        }
        catch (Exception ex) { list.Add(new HealthItem { Component = "Disk", Ok = false, Detail = ex.Message }); }

        var last = Db.One<(DateTime? At, string Result)>("SELECT TOP 1 CompletedAt, Result FROM dbo.BackupHistory ORDER BY Id DESC");
        list.Add(new HealthItem { Component = "Backup", Ok = last.Result == "Success" && last.At > DateTime.UtcNow.AddDays(-2), Detail = last.At?.ToString("u") ?? "-" });

        var keyOk = Directory.Exists(Db.Config.KeysDirectory) && Directory.GetFiles(Db.Config.KeysDirectory).Length > 0;
        list.Add(new HealthItem { Component = "Encryption", Ok = keyOk, Detail = _crypto.KeyId });

        var errs = Db.Scalar<int>("SELECT COUNT(*) FROM dbo.ErrorLog WHERE At > DATEADD(hour,-24,SYSUTCDATETIME())");
        list.Add(new HealthItem { Component = "Errors24h", Ok = errs < 50, Detail = errs.ToString() });

        if (record)
            foreach (var h in list) Db.Exec("INSERT dbo.HealthChecks(Component,Ok,LatencyMs,Detail) VALUES(@Component,@Ok,@LatencyMs,@Detail)", h);
        return list;
    }

    // ---------------- Yedekleme ----------------
    private const string ArchiveMagic = "MDRBAK01";

    /// <summary>
    /// Yedek: (1) SQL Server BACKUP DATABASE … WITH CHECKSUM, (2) şifreli dosya deposu ve anahtar klasörü, (3) bunların ZIP'i
    /// parola türevli anahtarla AES-256-GCM ile şifrelenir. Parola hiçbir yerde saklanmaz. Sonuç BackupHistory'ye yazılır.
    /// </summary>
    public string Backup(UserContext ctx, string passphrase, string kind = "Manual")
    {
        Require(ctx, "system.approve"); // yedek tüm veriyi içerir: otomatik yedek ve doğrulamayla aynı yetki
        if (string.IsNullOrEmpty(passphrase) || passphrase.Length < 12) throw new ValidationException("err.validation", "Passphrase");
        var cfg = Db.Config;
        var histId = Db.Scalar<int>("INSERT dbo.BackupHistory(StartedAt,Kind,Encrypted,Result,ByUserId) OUTPUT INSERTED.Id VALUES(SYSUTCDATETIME(),@kind,1,N'Running',@u)", new { kind, u = ctx.UserId > 0 ? ctx.UserId : (int?)null });
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var bakName = $"MEDORA_{stamp}.bak";
        var serverBak = cfg.SqlBackupServerDir.TrimEnd('/', '\\') + (cfg.SqlBackupServerDir.Contains('/') ? "/" : "\\") + bakName;
        var localBak = Path.Combine(cfg.SqlBackupLocalDir, bakName);
        try
        {
            Directory.CreateDirectory(cfg.SqlBackupLocalDir);
            Directory.CreateDirectory(cfg.BackupDirectory);
            using (var c = new SqlConnection(cfg.ConnectionString("master")))
            {
                c.Open();
                c.Execute($"BACKUP DATABASE [{cfg.Database}] TO DISK=@serverBak WITH COPY_ONLY, CHECKSUM, INIT, FORMAT, NAME=N'MEDORA'", new { serverBak }, commandTimeout: 1800);
            }
            var archivePath = Path.Combine(cfg.BackupDirectory, $"MEDORA_{stamp}.mdrbak");
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    zip.CreateEntryFromFile(localBak, "db/MEDORA.bak", CompressionLevel.Fastest);
                    foreach (var dir in new[] { (cfg.FilesDirectory, "files"), (cfg.KeysDirectory, "keys"), (Path.Combine(cfg.ResolvedDataDirectory, "webimages"), "webimages") })
                        if (Directory.Exists(dir.Item1))
                            foreach (var f in Directory.EnumerateFiles(dir.Item1, "*", SearchOption.AllDirectories))
                                zip.CreateEntryFromFile(f, dir.Item2 + "/" + Path.GetRelativePath(dir.Item1, f).Replace('\\', '/'), CompressionLevel.Fastest);
                    var manifest = zip.CreateEntry("manifest.txt");
                    using var w = new StreamWriter(manifest.Open(), Encoding.UTF8);
                    w.WriteLine($"MEDORA yedek arşivi\nOluşturma (UTC): {DateTime.UtcNow:u}\nVeritabanı: {cfg.Database}\nSunucu: {cfg.Server}");
                }
                var salt = RandomNumberGenerator.GetBytes(16);
                var enc = KeyStore.FromPassphrase(passphrase, salt).Encrypt(ms.ToArray(), Encoding.ASCII.GetBytes(ArchiveMagic));
                using var fs = File.Create(archivePath);
                fs.Write(Encoding.ASCII.GetBytes(ArchiveMagic)); fs.Write(salt); fs.Write(enc);
            }
            try { File.Delete(localBak); } catch { }
            var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archivePath)));
            Db.Exec("UPDATE dbo.BackupHistory SET CompletedAt=SYSUTCDATETIME(), ArchivePath=@archivePath, SizeBytes=@size, Sha256=@sha, Result=N'Success' WHERE Id=@histId",
                new { archivePath, size = new FileInfo(archivePath).Length, sha, histId });
            Audit.Write(ctx, "Backup", "Backup", histId);
            ApplyRetention();
            return archivePath;
        }
        catch (Exception ex)
        {
            Db.Exec("UPDATE dbo.BackupHistory SET CompletedAt=SYSUTCDATETIME(), Result=N'Failed', Detail=@d WHERE Id=@histId", new { d = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message, histId });
            Audit.Write(ctx, "Backup", "Backup", histId, "Failed");
            try { if (File.Exists(localBak)) File.Delete(localBak); } catch { }
            throw;
        }
    }

    // ---------------- Zamanlanmış (otomatik) yedek ----------------
    private string AutoSecretPath => Path.Combine(Db.Config.KeysDirectory, "backup-auto.sec");
    private const string AutoContext = "MEDORA.backup.auto";

    public int AutoBackupIntervalHours => int.TryParse(Setting("backup.autoIntervalHours"), out var h) && h > 0 ? h : 0;

    /// <summary>
    /// Otomatik yedeği açar. Rastgele bir yedek parolası üretilir, ana anahtarla (Windows'ta DPAPI korumalı) şifrelenerek
    /// anahtar klasörüne yazılır ve yöneticiye YALNIZCA BİR KEZ gösterilmek üzere döndürülür. Geri yükleme bu parolayla yapılır.
    /// </summary>
    public string EnableAutoBackup(UserContext ctx, int intervalHours)
    {
        Require(ctx, "system.approve");
        if (intervalHours is < 1 or > 168) throw new ValidationException("err.validation", "IntervalHours");
        var pass = PasswordGenerator.Temporary(24);
        Directory.CreateDirectory(Db.Config.KeysDirectory);
        File.WriteAllBytes(AutoSecretPath, _crypto.EncryptText(pass, AutoContext));
        SaveSettingInternal(ctx, "backup.autoIntervalHours", intervalHours.ToString());
        Audit.Write(ctx, "EnableAutoBackup", "Setting", "backup.autoIntervalHours", "Success", intervalHours + " saat");
        return pass;
    }

    public void DisableAutoBackup(UserContext ctx)
    {
        Require(ctx, "system.approve");
        SaveSettingInternal(ctx, "backup.autoIntervalHours", "0");
        Audit.Write(ctx, "DisableAutoBackup", "Setting", "backup.autoIntervalHours");
    }

    /// <summary>Süresi gelmişse otomatik yedek alır (bakım işi çağırır). Yedek alınmadıysa null döner.</summary>
    public string RunAutoBackupIfDue(DateTime? nowUtc = null)
    {
        var hours = AutoBackupIntervalHours;
        if (hours == 0 || !File.Exists(AutoSecretPath)) return null;
        var now = nowUtc ?? DateTime.UtcNow;
        var last = Db.Scalar<DateTime?>("SELECT MAX(StartedAt) FROM dbo.BackupHistory WHERE Kind=N'Scheduled' AND (Result=N'Success' OR (Result=N'Running' AND StartedAt>DATEADD(hour,-2,SYSUTCDATETIME())))");
        if (last != null && last.Value.AddHours(hours) > now) return null;
        var pass = _crypto.DecryptText(File.ReadAllBytes(AutoSecretPath), AutoContext);
        return Backup(UserContext.System(), pass, "Scheduled");
    }

    private void SaveSettingInternal(UserContext ctx, string key, string value) =>
        Db.Exec(@"MERGE dbo.Settings t USING (SELECT @key k) s ON t.[Key]=s.k WHEN MATCHED THEN UPDATE SET [Value]=@value, UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@u
WHEN NOT MATCHED THEN INSERT([Key],[Value],UpdatedBy) VALUES(@key,@value,@u);", new { key, value, u = ctx.UserId > 0 ? ctx.UserId : (int?)null });

    private void ApplyRetention()
    {
        var keep = Math.Max(3, Db.Config.BackupRetentionCount);
        var files = new DirectoryInfo(Db.Config.BackupDirectory).GetFiles("MEDORA_*.mdrbak").OrderByDescending(f => f.Name).Skip(keep);
        foreach (var f in files) try { f.Delete(); } catch { }
    }

    public DataTable BackupHistory(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "system.view");
        return ListPaging.Read(Db, "SELECT TOP 100 h.Id, h.StartedAt, h.CompletedAt, h.Kind, h.ArchivePath, h.SizeBytes, h.Result, h.Detail, h.VerifiedAt, h.VerifyResult, u.Username FROM dbo.BackupHistory h LEFT JOIN dbo.Users u ON u.Id=h.ByUserId ORDER BY h.Id DESC", null, pageRequest, "", "Id DESC", false);
    }

    public static byte[] DecryptArchive(string archivePath, string passphrase)
    {
        var all = File.ReadAllBytes(archivePath);
        if (all.Length < 24 || Encoding.ASCII.GetString(all, 0, 8) != ArchiveMagic) throw new MedoraException("err.backup.key");
        var salt = all[8..24];
        try { return KeyStore.FromPassphrase(passphrase, salt).Decrypt(all[24..], Encoding.ASCII.GetBytes(ArchiveMagic)); }
        catch (CryptographicException) { throw new MedoraException("err.backup.key"); }
    }

    /// <summary>
    /// Geri yükleme testi: arşiv çözülür, .bak dosyası AYRI bir veritabanına (MEDORA_RestoreTest… adıyla) geri yüklenir,
    /// temel tablo sayıları karşılaştırılır ve test veritabanı silinir. Canlı veritabanına dokunulmaz.
    /// </summary>
    /// <summary>Geri yükleme sihirbazı, 2. adım: parolayı ve arşiv bütünlüğünü (AES-GCM etiketi, veritabanı yedeği varlığı) hiçbir şeyi değiştirmeden doğrular.</summary>
    public BackupInspection InspectBackup(UserContext ctx, string archivePath, string passphrase)
    {
        Require(ctx, "system.approve");
        var zipBytes = DecryptArchive(archivePath, passphrase);
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var db = zip.GetEntry("db/MEDORA.bak") ?? throw new MedoraException("err.backup.key");
        string manifest = null;
        var m = zip.GetEntry("manifest.txt");
        if (m != null) { using var r = new StreamReader(m.Open(), Encoding.UTF8); manifest = r.ReadToEnd(); }
        Audit.Write(ctx, "InspectBackup", "Backup", Path.GetFileName(archivePath));
        return new BackupInspection(db.Length, zip.Entries.Count(e => e.FullName.StartsWith("files/")), manifest);
    }

    /// <summary>Geri yükleme hedefi: güvenli ad, canlı veritabanı değil, eski MedoraHIS veritabanları değil ve sunucuda henüz yok.</summary>
    public void ValidateRestoreTarget(UserContext ctx, string target)
    {
        Require(ctx, "system.approve");
        var cfg = Db.Config;
        if (!MedoraConfig.IsSafeDbName(target) || string.Equals(target, cfg.Database, StringComparison.OrdinalIgnoreCase) || target.StartsWith("MedoraHIS", StringComparison.OrdinalIgnoreCase)
            || target.Equals("master", StringComparison.OrdinalIgnoreCase) || target.Equals("model", StringComparison.OrdinalIgnoreCase) || target.Equals("msdb", StringComparison.OrdinalIgnoreCase) || target.Equals("tempdb", StringComparison.OrdinalIgnoreCase))
            throw new MedoraException("err.validation", "Database");
        using var chk = new SqlConnection(cfg.ConnectionString("master"));
        if (chk.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.databases WHERE name=@target", new { target }) > 0) throw new MedoraException("err.duplicate");
    }

    public string VerifyBackup(UserContext ctx, string archivePath, string passphrase, bool dropAfter = true, string targetDatabase = null)
    {
        Require(ctx, "system.approve");
        var cfg = Db.Config;
        var target = targetDatabase ?? "MEDORA_RestoreTest_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        if (targetDatabase != null)
        {
            dropAfter = false; // yalnızca YENİ bir veritabanı adına geri yüklenir; mevcut bir veritabanının üzerine asla yazılmaz
            ValidateRestoreTarget(ctx, target);
        }
        else if (!MedoraConfig.IsSafeDbName(target)) throw new MedoraException("err.validation", "Database");
        var zipBytes = DecryptArchive(archivePath, passphrase);
        var bakName = target + ".bak";
        var localBak = Path.Combine(cfg.SqlBackupLocalDir, bakName);
        var serverBak = cfg.SqlBackupServerDir.TrimEnd('/', '\\') + (cfg.SqlBackupServerDir.Contains('/') ? "/" : "\\") + bakName;
        string result;
        using (var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
        {
            var entry = zip.GetEntry("db/MEDORA.bak") ?? throw new MedoraException("err.backup.key");
            Directory.CreateDirectory(cfg.SqlBackupLocalDir);
            entry.ExtractToFile(localBak, true);
            // Linux/konteyner SQL Server farklı bir kullanıcıyla çalışır: geçici .bak dosyası okunabilir olmalı
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(localBak, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            var fileCount = zip.Entries.Count(e => e.FullName.StartsWith("files/"));
            if (targetDatabase != null)
            {
                // dosyalar, anahtarlar ve web görselleri ayrı bir klasöre çıkarılır; canlı veri klasörüne dokunulmaz
                var restoreDir = Path.Combine(cfg.ResolvedDataDirectory, "restored", target);
                foreach (var e in zip.Entries.Where(e => !e.FullName.StartsWith("db/") && !string.IsNullOrEmpty(e.Name)))
                {
                    var dest = Path.GetFullPath(Path.Combine(restoreDir, e.FullName));
                    if (!dest.StartsWith(Path.GetFullPath(restoreDir), StringComparison.OrdinalIgnoreCase)) continue; // zip slip koruması
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    e.ExtractToFile(dest, true);
                }
            }
            try
            {
                using var m = new SqlConnection(cfg.ConnectionString("master"));
                m.Open();
                var files = m.Query<(string LogicalName, string Type)>("RESTORE FILELISTONLY FROM DISK=@serverBak", new { serverBak }).ToList();
                var dataDir = m.ExecuteScalar<string>("SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(400))");
                var sep = dataDir.Contains('/') ? "/" : "\\";
                var moves = string.Join(", ", files.Select((f, i) => $"MOVE @l{i} TO @p{i}"));
                var dp = new DynamicParameters(); dp.Add("serverBak", serverBak);
                for (int i = 0; i < files.Count; i++) { dp.Add("l" + i, files[i].LogicalName); dp.Add("p" + i, dataDir.TrimEnd('/', '\\') + sep + target + "_" + i + (files[i].Type == "L" ? ".ldf" : ".mdf")); }
                m.Execute($"RESTORE DATABASE [{target}] FROM DISK=@serverBak WITH {moves}, CHECKSUM, RECOVERY", dp, commandTimeout: 1800);
                var restored = m.QueryFirst($"SELECT (SELECT COUNT(*) FROM [{target}].dbo.Users) Users, (SELECT COUNT(*) FROM [{target}].dbo.Patients) Patients, (SELECT COUNT(*) FROM [{target}].dbo.AuditLog) Audit");
                var live = Db.One<dynamic>("SELECT (SELECT COUNT(*) FROM dbo.Users) Users, (SELECT COUNT(*) FROM dbo.Patients) Patients");
                var schemaOk = m.ExecuteScalar<int>($"SELECT COUNT(*) FROM [{target}].sys.tables") >= 100;
                result = $"Geri yükleme başarılı → {target}: kullanıcı {restored.Users}, hasta {restored.Patients}, işlem kaydı {restored.Audit}, dosya {fileCount}. Canlı: kullanıcı {live.Users}, hasta {live.Patients}. Şema: {(schemaOk ? "tam" : "EKSİK")}.";
                if (dropAfter) m.Execute($"ALTER DATABASE [{target}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{target}];");
            }
            finally { try { File.Delete(localBak); } catch { } }
        }
        Db.Exec("UPDATE dbo.BackupHistory SET VerifiedAt=SYSUTCDATETIME(), VerifyResult=LEFT(@result,300) WHERE ArchivePath=@archivePath", new { result, archivePath });
        Audit.Write(ctx, "VerifyBackup", "Backup", Path.GetFileName(archivePath));
        return result;
    }
}

/// <summary>Şifreli yedeğin içeriği (geri yüklemeden önce): veritabanı yedeği boyutu, dosya sayısı, yedek bilgisi.</summary>
public sealed record BackupInspection(long DatabaseBytes, int FileCount, string Manifest);
