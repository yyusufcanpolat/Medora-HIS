using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>Bağlantı hatasının türü: kullanıcıya neyi yapması gerektiğini söyleyen tek bir anahtar.</summary>
public enum ConnectionProblem { None, DatabaseMissing, LoginFailed, ServerNotFound, LocalDbMissing, Timeout, Certificate, Config, Other }

public sealed record ConnectionReport(ConnectionProblem Problem, string MessageKey, string Server, string Database, bool Integrated, int[] SqlNumbers, string Detail, string[] DetectedServers)
{
    /// <summary>Günlük satırları: parola veya bağlantı dizesi içermez.</summary>
    public IEnumerable<string> LogLines()
    {
        yield return $"Sunucu: {Server} | Veritabanı: {Database} | Kimlik: {(Integrated ? "Windows" : "SQL")}";
        yield return $"Tanı: {Problem} ({MessageKey}) | SQL hata no: {(SqlNumbers.Length == 0 ? "-" : string.Join(",", SqlNumbers))}";
        yield return "Ayrıntı: " + Detail;
        yield return "Bu bilgisayarda bulunan SQL Server örnekleri: " + (DetectedServers.Length == 0 ? "bulunamadı" : string.Join(", ", DetectedServers));
    }
}

/// <summary>
/// Başlangıçta veritabanına bağlanılamadığında nedeni sınıflandırır (veritabanı yok, sunucu adı yanlış, LocalDB kurulu değil,
/// oturum açma reddi, zaman aşımı…) ve bu bilgisayardaki SQL Server örneklerini kayıt defterinden listeler.
/// Kurulum sihirbazı aynı listeyi sunucu önerisi olarak kullanır.
/// </summary>
public static class ConnectionDiagnostics
{
    public static ConnectionReport Diagnose(MedoraConfig cfg, Exception ex)
    {
        var detected = DetectServers();
        if (ex == null) return new(ConnectionProblem.None, "", cfg?.EffectiveServer, cfg?.Database, cfg?.IntegratedSecurity ?? true, Array.Empty<int>(), "", detected);
        var sql = Find<SqlException>(ex);
        var numbers = sql?.Errors.Cast<SqlError>().Select(e => e.Number).Distinct().ToArray() ?? Array.Empty<int>();
        var msg = sql?.Message ?? ex.Message ?? "";
        var problem = Classify(ex, sql, numbers, msg);
        var key = "d.conn." + problem switch
        {
            ConnectionProblem.DatabaseMissing => "noDb",
            ConnectionProblem.LoginFailed => "login",
            ConnectionProblem.ServerNotFound => "server",
            ConnectionProblem.LocalDbMissing => "localdb",
            ConnectionProblem.Timeout => "timeout",
            ConnectionProblem.Certificate => "cert",
            ConnectionProblem.Config => "config",
            _ => "other",
        };
        return new(problem, key, cfg?.EffectiveServer, cfg?.Database, cfg?.IntegratedSecurity ?? true, numbers, $"{(sql ?? ex).GetType().Name}: {OneLine(msg)}", detected);
    }

    private static ConnectionProblem Classify(Exception ex, SqlException sql, int[] n, string msg)
    {
        if (sql == null)
        {
            if (ex is InvalidOperationException && msg.Contains("veritabanı adı", StringComparison.OrdinalIgnoreCase)) return ConnectionProblem.Config;
            if (ex is System.Text.Json.JsonException or FormatException) return ConnectionProblem.Config;
            if (msg.Contains("certificate", StringComparison.OrdinalIgnoreCase)) return ConnectionProblem.Certificate;
            return ConnectionProblem.Other;
        }
        if (n.Contains(4060)) return ConnectionProblem.DatabaseMissing;            // Cannot open database requested by the login
        if (n.Contains(18456) || n.Contains(18452)) return ConnectionProblem.LoginFailed;
        if (n.Contains(52) || n.Contains(50) || msg.Contains("Local Database Runtime", StringComparison.OrdinalIgnoreCase)) return ConnectionProblem.LocalDbMissing;
        if (msg.Contains("certificate", StringComparison.OrdinalIgnoreCase)) return ConnectionProblem.Certificate;
        if (n.Contains(-2) || n.Contains(258)) return ConnectionProblem.Timeout;
        if (n.Any(x => x is -1 or 2 or 26 or 40 or 53 or 1225 or 10060 or 10061 or 11001 or 0)) return ConnectionProblem.ServerNotFound;
        return ConnectionProblem.Other;
    }

    private static T Find<T>(Exception ex) where T : Exception
    {
        for (var e = ex; e != null; e = e.InnerException) if (e is T t) return t;
        return null;
    }

    private static string OneLine(string s)
    {
        var t = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return t.Length > 500 ? t[..500] : t;
    }

    /// <summary>Bu bilgisayarda kurulu SQL Server örnekleri (Windows kayıt defteri). Linux'ta boş liste.</summary>
    public static string[] DetectServers()
    {
        var list = new List<string>();
        if (!OperatingSystem.IsWindows()) return list.ToArray();
        try
        {
            foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
            {
                using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
                using (var inst = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL"))
                    if (inst != null)
                        foreach (var name in inst.GetValueNames())
                            list.Add(name.Equals("MSSQLSERVER", StringComparison.OrdinalIgnoreCase) ? "localhost" : @".\" + name);
                using (var ldb = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions"))
                    if (ldb != null && ldb.GetSubKeyNames().Length > 0) list.Add(@"(localdb)\MSSQLLocalDB");
            }
        }
        catch { /* kayıt defteri okunamazsa öneri listesi boş kalır */ }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Kurulum sihirbazı için önerilen sunucular: bulunan örnekler + yaygın varsayılanlar.</summary>
    public static string[] SuggestedServers() =>
        DetectServers().Concat(new[] { @"(localdb)\MSSQLLocalDB", @".\SQLEXPRESS", "localhost" }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
