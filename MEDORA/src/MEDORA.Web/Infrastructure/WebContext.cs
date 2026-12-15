using System.Net;
using System.Net.Sockets;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Web.Infrastructure;

/// <summary>
/// İstek bağlamı: dil/tema tercihi ve ziyaretçinin canlı sohbet çerezi.
/// Web sitesinde hasta hesabı veya oturum yoktur; sohbet çerezi yalnızca rastgele bir erişim anahtarı taşır
/// (veritabanında yalnızca SHA-256 özeti tutulur).
/// </summary>
public static class WebContext
{
    public const string LangCookie = "MEDORA.Dil";
    public const string ThemeCookie = "MEDORA.Tema";
    public const string ChatCookie = "MEDORA.Sohbet";

    public static string Lang(HttpContext h) => h.Request.Cookies.TryGetValue(LangCookie, out var v) && v == "en" ? "en" : "tr";

    public static string Theme(HttpContext h) => h.Request.Cookies.TryGetValue(ThemeCookie, out var v) && v == "dark" ? "dark" : "light";

    public static string Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";

    public static string SafeReturn(string r) => !string.IsNullOrEmpty(r) && r.StartsWith('/') && !r.StartsWith("//") && !r.StartsWith("/\\") ? r : "/";

    /// <summary>Ziyaretçinin açık sohbeti (çerezde "kimlik.anahtar"); biçim geçersizse null.</summary>
    public static (int Id, string Token)? Chat(HttpContext h)
    {
        if (!h.Request.Cookies.TryGetValue(ChatCookie, out var v) || string.IsNullOrEmpty(v)) return null;
        var parts = v.Split('.');
        return parts.Length == 2 && int.TryParse(parts[0], out var id) && parts[1].Length == 64 && parts[1].All(Uri.IsHexDigit) ? (id, parts[1]) : null;
    }

    public static void SetChat(HttpContext h, int id, string token) =>
        h.Response.Cookies.Append(ChatCookie, $"{id}.{token}", new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromHours(12), IsEssential = true });

    public static void ClearChat(HttpContext h) => h.Response.Cookies.Delete(ChatCookie);
}

public static class WebRuntime
{
    public static bool PortIsFree(int port)
    {
        try
        {
            var l = new TcpListener(IPAddress.Loopback, port);
            l.Start(); l.Stop();
            return true;
        }
        catch (SocketException) { return false; }
    }

    private static string PidPath(MedoraConfig cfg) => Path.Combine(cfg.ResolvedDataDirectory, "run", "web.pid");

    /// <summary>WEB_DURDUR.bat yalnızca bu dosyadaki ve adı MEDORA.Web olan süreci durdurur; başka süreçlere dokunmaz.</summary>
    public static void WritePidFile(MedoraConfig cfg)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PidPath(cfg))!);
            File.WriteAllText(PidPath(cfg), $"{Environment.ProcessId}\n{cfg.WebPort}\n{DateTime.UtcNow:O}\n");
        }
        catch { }
    }

    public static void DeletePidFile(MedoraConfig cfg)
    {
        try
        {
            var path = PidPath(cfg);
            if (File.Exists(path) && File.ReadAllLines(path).FirstOrDefault() == Environment.ProcessId.ToString()) File.Delete(path);
        }
        catch { }
    }
}
