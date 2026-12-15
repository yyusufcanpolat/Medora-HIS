using Microsoft.AspNetCore.Html;

namespace MEDORA.Web.Infrastructure;

/// <summary>Satır içi SVG simgeler (harici simge kütüphanesi/CDN gerekmez).</summary>
public static class Icons
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["calendar"] = "<rect x='3' y='5' width='18' height='16' rx='2'/><path d='M3 10h18M8 3v4M16 3v4'/>",
        ["user"] = "<circle cx='12' cy='8' r='4'/><path d='M4 21c0-4 4-6 8-6s8 2 8 6'/>",
        ["users"] = "<circle cx='9' cy='8' r='3.5'/><path d='M2 20c0-3.5 3-5.5 7-5.5s7 2 7 5.5'/><circle cx='17' cy='9' r='3'/><path d='M16 14.5c3 0 6 1.6 6 4.5'/>",
        ["building"] = "<rect x='4' y='3' width='16' height='18' rx='1'/><path d='M9 21v-4h6v4M8 7h2M14 7h2M8 11h2M14 11h2'/>",
        ["doc"] = "<path d='M6 3h9l4 4v14H6z'/><path d='M14 3v5h5M9 13h7M9 17h7'/>",
        ["heart"] = "<path d='M12 20s-7-4.4-7-10a4 4 0 0 1 7-2.6A4 4 0 0 1 19 10c0 5.6-7 10-7 10z'/><path d='M7 12h3l1.5-2 2 4 1.5-2H17'/>",
        ["shield"] = "<path d='M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z'/><path d='M9 12l2 2 4-4'/>",
        ["pin"] = "<path d='M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z'/><circle cx='12' cy='10' r='2.5'/>",
        ["phone"] = "<path d='M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2z'/>",
        ["mail"] = "<rect x='3' y='5' width='18' height='14' rx='2'/><path d='M3 7l9 6 9-6'/>",
        ["clock"] = "<circle cx='12' cy='12' r='9'/><path d='M12 7v5l3 2'/>",
        ["bed"] = "<path d='M3 18V8M3 14h18v4M21 14v-2a3 3 0 0 0-3-3h-7v5'/><circle cx='7' cy='11' r='2'/>",
        ["award"] = "<circle cx='12' cy='9' r='6'/><path d='M8.5 14l-1.5 7 5-3 5 3-1.5-7'/>",
        ["monitor"] = "<rect x='3' y='4' width='18' height='12' rx='2'/><path d='M8 20h8M12 16v4M7 10h2l1.5-2 2 4 1.5-2H17'/>",
        ["star"] = "<path d='M12 3l2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z'/>",
        ["megaphone"] = "<path d='M3 10v4h4l8 4V6L7 10z'/><path d='M18 9a4 4 0 0 1 0 6'/>",
        ["book"] = "<path d='M4 5a2 2 0 0 1 2-2h13v16H6a2 2 0 0 0-2 2z'/><path d='M4 19V5'/>",
        ["arrow"] = "<path d='M5 12h14M13 6l6 6-6 6'/>",
        ["flask"] = "<path d='M9 3h6M10 3v6L4 19a1.5 1.5 0 0 0 1.3 2h13.4A1.5 1.5 0 0 0 20 19L14 9V3'/><path d='M7 15h10'/>",
        ["image"] = "<rect x='3' y='4' width='18' height='16' rx='2'/><circle cx='9' cy='10' r='2'/><path d='M21 17l-5-5-9 8'/>",
        ["pill"] = "<rect x='3' y='9' width='18' height='6' rx='3' transform='rotate(-45 12 12)'/><path d='M9.5 9.5l5 5'/>",
        ["receipt"] = "<path d='M6 3h12v18l-3-2-3 2-3-2-3 2z'/><path d='M9 8h6M9 12h6'/>",
        ["chat"] = "<path d='M4 5h16v11H9l-5 4z'/>",
        ["home"] = "<path d='M3 11l9-7 9 7v9a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z'/>",
        ["stethoscope"] = "<path d='M6 3v6a4 4 0 0 0 8 0V3'/><path d='M10 13v3a5 5 0 0 0 10 0v-2'/><circle cx='20' cy='12' r='2'/>",
        ["logout"] = "<path d='M15 4h4v16h-4M10 8l-4 4 4 4M6 12h10'/>",
        ["or"] = "<rect x='3' y='12' width='18' height='4' rx='1'/><path d='M6 16v4M18 16v4M8 4h8l-2 5h-4z'/>",
    };

    public static IHtmlContent Get(string name, string cls = null) =>
        new HtmlString($"<svg aria-hidden=\"true\" viewBox=\"0 0 24 24\"{(cls != null ? $" class=\"{cls}\"" : "")}>{(Paths.TryGetValue(name, out var p) ? p : Paths["doc"])}</svg>");
}
