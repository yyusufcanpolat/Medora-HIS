using System.Diagnostics;
using System.Text.RegularExpressions;

namespace MEDORA.Data.Setup;

/// <summary>
/// SQL Server Express LocalDB desteği. Sunucu adı "(localdb)\Örnek" ise örnek SqlLocalDB aracıyla
/// gerekirse oluşturulur ve başlatılır (ilk bağlantıdaki zaman aşımlarını ve "örnek yok" hatalarını önler).
/// Yalnız Windows'ta çalışır; diğer sunucu adlarında hiçbir şey yapmaz. Veritabanlarına dokunmaz.
/// </summary>
public static class LocalDb
{
    public static bool IsLocalDb(string server) => server != null && server.Trim().StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase);

    public static string InstanceName(string server)
    {
        if (!IsLocalDb(server)) return null;
        var i = server.IndexOf('\\');
        var name = i < 0 ? "MSSQLLocalDB" : server[(i + 1)..].Trim();
        return name.Length == 0 ? "MSSQLLocalDB" : name;
    }

    /// <summary>Örneği hazırlar. Dönen metin günlük içindir (ör. "MSSQLLocalDB başlatıldı"); LocalDB değilse null.</summary>
    public static string EnsureStarted(string server, string version = null)
    {
        var name = InstanceName(server);
        if (name == null || !OperatingSystem.IsWindows()) return null;
        if (name.IndexOfAny(new[] { '"', '&', '|', '<', '>', '^', ' ' }) >= 0) return "LocalDB örnek adı geçersiz: " + name;
        var info = Run("info \"" + name + "\"");
        if (info.Code != 0 || info.Output.Contains("doesn't exist", StringComparison.OrdinalIgnoreCase) || info.Output.Contains("mevcut değil", StringComparison.OrdinalIgnoreCase))
        {
            var created = Run("create \"" + name + "\" " + (version ?? "") + " -s");
            return created.Code == 0 ? $"LocalDB örneği oluşturuldu ve başlatıldı: {name}" : $"LocalDB örneği oluşturulamadı ({name}): {created.Output}";
        }
        if (info.Output.Contains("Running", StringComparison.OrdinalIgnoreCase) || info.Output.Contains("Çalışıyor", StringComparison.OrdinalIgnoreCase))
            return $"LocalDB örneği çalışıyor: {name}";
        var started = Run("start \"" + name + "\"");
        return started.Code == 0 ? $"LocalDB örneği başlatıldı: {name}" : $"LocalDB örneği başlatılamadı ({name}): {started.Output}";
    }

    /// <summary>SqlLocalDB versions çıktısında dil bağımsız olarak parantez içindeki ana sürümleri bulur.</summary>
    public static int[] ParseInstalledMajors(string output) => Regex.Matches(output ?? "", @"\((\d+)\.\d+(?:\.\d+){0,2}\)")
        .Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).Distinct().OrderBy(v => v).ToArray();

    /// <summary>Yeni projede önce 2022; yalnız 2025 varsa 2025. Mevcut dosyaların motoru kendiliğinden yükseltilmez.</summary>
    public static int SelectProjectMajor(IEnumerable<int> installed, int? pinnedMajor, bool hasFiles)
    {
        var versions = installed.ToHashSet();
        if (pinnedMajor.HasValue && pinnedMajor.Value is not (16 or 17))
            throw new InvalidOperationException("medoraDB motor sürümü geçersiz.");
        var required = pinnedMajor ?? (hasFiles ? 16 : (int?)null);
        if (required.HasValue)
        {
            if (versions.Contains(required.Value)) return required.Value;
            throw new InvalidOperationException($"Mevcut medoraDB SQL Server LocalDB {required.Value}.x gerektiriyor. Veri dosyaları otomatik yükseltilmeyecek veya silinmeyecek.");
        }
        if (versions.Contains(16)) return 16;
        if (versions.Contains(17)) return 17;
        throw new InvalidOperationException("SQL Server 2022 (16.x) veya 2025 (17.x) Express LocalDB gerekli.");
    }

    // Yalnız proje için üretilen özel örneği yönetir. Başka örnekleri değiştirmez.
    public static string EnsureProjectStarted(string server, int? pinnedMajor, bool hasFiles)
    {
        var name = InstanceName(server);
        if (!OperatingSystem.IsWindows() || name == null || !Regex.IsMatch(name, @"^MEDORA2022_[0-9A-F]{16}$"))
            throw new InvalidOperationException("Proje LocalDB örnek adı veya çalışma ortamı geçersiz.");
        var instances = Run("info");
        if (instances.Code != 0) throw new InvalidOperationException("LocalDB örnekleri okunamadı: " + instances.Output);
        bool ContainsInstance(string output) => output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Any(line => string.Equals(line.Trim(), name, StringComparison.OrdinalIgnoreCase));
        string message;
        if (!ContainsInstance(instances.Output))
        {
            var versions = Run("versions");
            if (versions.Code != 0) throw new InvalidOperationException("LocalDB sürümleri okunamadı: " + versions.Output);
            var installed = ParseInstalledMajors(versions.Output);
            var major = SelectProjectMajor(installed, pinnedMajor, hasFiles);
            var created = Run($"create \"{name}\" {major}.0");
            // Bazı SqlLocalDB sürümleri hata mesajı olsa bile sıfır çıkış kodu döndürebilir.
            var check = Run("info");
            if (created.Code != 0 || check.Code != 0 || !ContainsInstance(check.Output))
                throw new InvalidOperationException($"LocalDB {major}.x örneği oluşturulamadı ({name}): {created.Output} {check.Output}");
            message = $"LocalDB {major}.x örneği oluşturuldu: {name}";
        }
        else message = "Mevcut proje örneği korunuyor: " + name;
        var started = Run($"start \"{name}\"");
        if (started.Code != 0) throw new InvalidOperationException("LocalDB başlatılamadı: " + started.Output);
        return message + " | " + started.Output;
    }

    private static (int Code, string Output) Run(string arguments)
    {
        try
        {
            var basePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft SQL Server");
            var executable = new[] { "170", "160", "150", "120" }
                .Select(v => Path.Combine(basePath, v, "Tools", "Binn", "SqlLocalDB.exe"))
                .FirstOrDefault(File.Exists) ?? "SqlLocalDB.exe";
            var psi = new ProcessStartInfo(executable, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p == null) return (-1, "SqlLocalDB başlatılamadı");
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } return (-1, "SqlLocalDB zaman aşımı"); }
            var output = stdout.GetAwaiter().GetResult() + "\n" + stderr.GetAwaiter().GetResult();
            return (p.ExitCode, output.Trim());
        }
        catch (Exception ex) { return (-1, "SqlLocalDB bulunamadı: " + ex.Message); }
    }
}
