using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>
/// Şifreleme anahtarı sürekliliği. Belgeler, radyoloji görüntüleri ve hasta kimlik numaraları veri klasöründeki ana anahtarla
/// şifrelenir. Yeni bir sürüm başka bir klasöre açılıp aynı veritabanına bağlandığında o klasörde anahtar yoktur; eskiden
/// yeni anahtar üretiliyordu ve eski kayıtlar "Dosya bozuk veya okunamıyor" hatası veriyordu. Bu sınıf veritabanının hangi
/// anahtarla şifrelendiğini kayıtların başlığından okur, bu bilgisayardaki önceki MEDORA klasörlerinde o anahtarı arar,
/// bulursa anahtarı ve şifreli dosyaları yeni klasöre kopyalar. Anahtar hiçbir zaman veritabanına yazılmaz; yalnız kimliği yazılır.
/// </summary>
public static class KeyRecovery
{
    public const string SettingKey = "security.keyId";

    public sealed class Report
    {
        public string ExpectedKeyId { get; set; }
        public List<string> Imported { get; } = new();
        public List<string> Missing { get; } = new();
        public List<string> Sources { get; } = new();
        public int FilesCopied { get; set; }
        public bool Ok => Missing.Count == 0;
    }

    /// <summary>Anahtar yüklenmeden önce çağrılır. Veritabanı yoksa veya boşsa hiçbir şey yapmaz.</summary>
    public static Report Ensure(MedoraConfig cfg, Action<string> log = null)
    {
        var rep = new Report();
        Dictionary<string, int> used; string expected;
        try { (used, expected) = UsedKeys(cfg); }
        catch { return rep; }
        if (used.Count == 0 && expected == null) return rep;
        expected ??= used.OrderByDescending(kv => kv.Value).First().Key;
        rep.ExpectedKeyId = expected;
        var keysDir = cfg.KeysDirectory;
        Directory.CreateDirectory(keysDir);
        var previous = Environment.GetEnvironmentVariable("MEDORA_PREVIOUS_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(previous) && Directory.Exists(Path.Combine(previous, "keys")))
        {
            foreach (var (kid, path) in LocalKeys(Path.Combine(previous, "keys")))
                if (used.ContainsKey(kid) || kid == expected)
                    if (KeyStore.TryRead(path, out var key)) Import(keysDir, kid, key, kid == expected);
            rep.FilesCopied += CopyData(previous, cfg.ResolvedDataDirectory);
        }
        var have = LocalKeys(keysDir);
        var missing = used.Keys.Append(expected).Where(k => !have.ContainsKey(k)).ToHashSet();
        if (missing.Count > 0)
        {
            log?.Invoke("Şifreleme anahtarı bu klasörde yok; önceki MEDORA klasörleri aranıyor...");
            foreach (var (kid, path) in FindElsewhere(cfg, missing))
            {
                if (!missing.Contains(kid) || !KeyStore.TryRead(path, out var key)) continue;
                Import(keysDir, kid, key, kid == expected);
                rep.Imported.Add(kid);
                var srcData = Path.GetDirectoryName(Path.GetDirectoryName(path));
                rep.Sources.Add(srcData);
                rep.FilesCopied += CopyData(srcData, cfg.ResolvedDataDirectory);
                missing.Remove(kid);
                log?.Invoke($"Anahtar {kid} ve şifreli dosyalar taşındı: {srcData}");
            }
        }
        // Beklenen anahtar varsa ama ana anahtar değilse yer değiştir (arama özeti ve yeni kayıtlar bu anahtarla yapılmalı)
        have = LocalKeys(keysDir);
        if (have.TryGetValue(expected, out var ep) && !Path.GetFileName(ep).Equals("master.key", StringComparison.OrdinalIgnoreCase) && KeyStore.TryRead(ep, out var ek))
        {
            Import(keysDir, expected, ek, true);
            File.Delete(ep);
        }
        rep.Missing.AddRange(missing);
        if (!missing.Contains(expected)) Record(cfg, expected);
        return rep;
    }

    /// <summary>Kurulum sonunda ana anahtar kimliğini kaydeder (sonraki sürümler doğru anahtarı arayabilsin).</summary>
    public static void Record(MedoraConfig cfg, string keyId)
    {
        try
        {
            using var c = new SqlConnection(cfg.ConnectionString());
            c.Open();
            c.Execute("IF EXISTS(SELECT 1 FROM dbo.Settings WHERE [Key]=@k) UPDATE dbo.Settings SET [Value]=@v, UpdatedAt=SYSUTCDATETIME() WHERE [Key]=@k AND ISNULL([Value],N'')<>@v ELSE INSERT dbo.Settings([Key],[Value]) VALUES(@k,@v)", new { k = SettingKey, v = keyId });
        }
        catch { }
    }

    private static void Import(string keysDir, string kid, byte[] key, bool asMaster)
    {
        var master = Path.Combine(keysDir, "master.key");
        if (asMaster)
        {
            if (File.Exists(master))
            {
                if (KeyStore.TryRead(master, out var cur))
                {
                    var curId = KeyStore.KeyIdOf(cur);
                    if (curId == kid) return;
                    KeyStore.Write(Path.Combine(keysDir, $"older-{curId}.key"), cur);
                }
                File.Delete(master);
            }
            KeyStore.Write(master, key);
        }
        else KeyStore.Write(Path.Combine(keysDir, $"older-{kid}.key"), key);
    }

    private static (Dictionary<string, int> Used, string Expected) UsedKeys(MedoraConfig cfg)
    {
        using var c = new SqlConnection(cfg.ConnectionString());
        c.Open();
        var used = new Dictionary<string, int>();
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN (N'StoredFiles',N'Patients',N'Settings')") < 3) return (used, null);
        var expected = c.ExecuteScalar<string>("SELECT [Value] FROM dbo.Settings WHERE [Key]=@k", new { k = SettingKey });
        string patientKey = null;
        var byPatient = new Dictionary<string, int>();
        foreach (var enc in c.Query<byte[]>("SELECT TOP 3000 IdNumberEnc FROM dbo.Patients WHERE IdNumberEnc IS NOT NULL"))
            if (FileCrypto.KeyIdOfData(enc) is { } k) byPatient[k] = byPatient.GetValueOrDefault(k) + 1;
        if (byPatient.Count > 0) patientKey = byPatient.OrderByDescending(kv => kv.Value).First().Key;
        foreach (var (k, n) in byPatient) used[k] = used.GetValueOrDefault(k) + n;
        foreach (var r in c.Query<(string KeyId, int N)>("SELECT KeyId, COUNT(*) FROM dbo.StoredFiles WHERE IsDeleted=0 AND IsEncrypted=1 AND KeyId IS NOT NULL GROUP BY KeyId"))
            used[r.KeyId] = used.GetValueOrDefault(r.KeyId) + r.N;
        return (used, string.IsNullOrWhiteSpace(expected) ? patientKey : expected);
    }

    private static Dictionary<string, string> LocalKeys(string keysDir)
    {
        var d = new Dictionary<string, string>();
        if (!Directory.Exists(keysDir)) return d;
        foreach (var f in Directory.GetFiles(keysDir, "*.key"))
        {
            var n = Path.GetFileName(f);
            if (!n.Equals("master.key", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("older-", StringComparison.OrdinalIgnoreCase)) continue;
            if (KeyStore.TryRead(f, out var k)) d.TryAdd(KeyStore.KeyIdOf(k), f);
        }
        return d;
    }

    /// <summary>Önceki MEDORA klasörlerinde (aynı üst klasör, Masaüstü, İndirilenler, Belgeler, OneDrive) "data\keys" klasörlerini arar.</summary>
    private static IEnumerable<(string KeyId, string Path)> FindElsewhere(MedoraConfig cfg, HashSet<string> wanted)
    {
        var own = Path.GetFullPath(cfg.KeysDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var roots = new List<(string Dir, int Depth)>();
        var data = new DirectoryInfo(cfg.ResolvedDataDirectory);
        var up = data.Parent?.Parent?.Parent; // ...\<indirme klasörü>\<zip klasörü>\25BILP0030_ogrno2\data
        if (up != null) roots.Add((up.FullName, 4));
        else if (data.Parent?.Parent != null) roots.Add((data.Parent.Parent.FullName, 3));
        foreach (var sf in new[] { Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.UserProfile })
        {
            var p = Environment.GetFolderPath(sf);
            if (string.IsNullOrEmpty(p)) continue;
            roots.Add((p, sf == Environment.SpecialFolder.UserProfile ? 1 : 5));
            if (sf == Environment.SpecialFolder.UserProfile) { roots.Add((Path.Combine(p, "Downloads"), 5)); roots.Add((Path.Combine(p, "Desktop"), 5)); }
        }
        var od = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrEmpty(od)) roots.Add((od, 5));
        foreach (var sf in new[] { Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData })
        {
            var p = Environment.GetFolderPath(sf);
            if (!string.IsNullOrEmpty(p)) roots.Add((Path.Combine(p, "MEDORA"), 2));
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int visited = 0;
        foreach (var (root, depth) in roots)
        {
            if (!Directory.Exists(root)) continue;
            var stack = new Stack<(string, int)>(); stack.Push((root, 0));
            while (stack.Count > 0 && visited < 40000)
            {
                var (dir, d) = stack.Pop();
                if (!seen.Add(dir)) continue;
                visited++;
                string[] subs;
                try { subs = Directory.GetDirectories(dir); } catch { continue; }
                foreach (var s in subs)
                {
                    var name = Path.GetFileName(s);
                    if (name.Equals("keys", StringComparison.OrdinalIgnoreCase) && !s.TrimEnd(Path.DirectorySeparatorChar).Equals(own, StringComparison.OrdinalIgnoreCase))
                    {
                        string[] files;
                        try { files = Directory.GetFiles(s, "*.key"); } catch { continue; }
                        foreach (var f in files)
                            if (KeyStore.TryRead(f, out var k) && wanted.Contains(KeyStore.KeyIdOf(k))) yield return (KeyStore.KeyIdOf(k), f);
                        continue;
                    }
                    if (d + 1 > depth || name.StartsWith('.') || name is "node_modules" or "bin" or "obj" or "AppData" or "Windows" or "Program Files" or "src" or "Packages") continue;
                    stack.Push((s, d + 1));
                }
            }
        }
    }

    /// <summary>Şifreli dosyaları ve web görsellerini eski veri klasöründen yenisine kopyalar (var olanların üzerine yazmaz).</summary>
    private static int CopyData(string fromData, string toData)
    {
        if (string.IsNullOrEmpty(fromData) || Path.GetFullPath(fromData).Equals(Path.GetFullPath(toData), StringComparison.OrdinalIgnoreCase)) return 0;
        int n = 0;
        foreach (var sub in new[] { "files", "webimages" })
        {
            var src = Path.Combine(fromData, sub);
            if (!Directory.Exists(src)) continue;
            foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(src, f);
                var dst = Path.Combine(toData, sub, rel);
                if (File.Exists(dst)) continue;
                try { Directory.CreateDirectory(Path.GetDirectoryName(dst)!); File.Copy(f, dst); n++; } catch { }
            }
        }
        return n;
    }
}
