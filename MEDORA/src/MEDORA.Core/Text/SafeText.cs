using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MEDORA.Core.Text;

/// <summary>
/// CMS içerikleri için güvenli işaretleme: içerik ÖNCE tamamen HTML-encode edilir, ardından
/// yalnızca sınırlı biçimlendirme (## başlık, - liste, **kalın**, *italik*, [metin](/yerel-yol)) uygulanır.
/// Ham HTML hiçbir zaman çıktıya geçmez; script/olay öznitelikleri metin olarak görünür.
/// </summary>
public static class SafeMarkup
{
    private static readonly Regex Bold = new(@"\*\*(.+?)\*\*", RegexOptions.Compiled);
    private static readonly Regex Italic = new(@"(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*(?!\*)", RegexOptions.Compiled);
    private static readonly Regex Link = new(@"\[([^\]]{1,120})\]\((/[A-Za-z0-9/_\-\.\?=&;%#]{0,200}|https?://[A-Za-z0-9\.\-]+(?:/[A-Za-z0-9/_\-\.\?=&;%#]*)?)\)", RegexOptions.Compiled);

    public static string ToHtml(string source)
    {
        if (string.IsNullOrEmpty(source)) return string.Empty;
        var sb = new StringBuilder();
        bool inList = false;
        var para = new List<string>();
        void FlushPara()
        {
            if (para.Count == 0) return;
            sb.Append("<p>").Append(string.Join("<br>", para.Select(Inline))).Append("</p>");
            para.Clear();
        }
        foreach (var raw in source.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                FlushPara();
                if (!inList) { sb.Append("<ul>"); inList = true; }
                sb.Append("<li>").Append(Inline(line[2..])).Append("</li>");
                continue;
            }
            if (inList) { sb.Append("</ul>"); inList = false; }
            if (line.StartsWith("### ")) { FlushPara(); sb.Append("<h4>").Append(Inline(line[4..])).Append("</h4>"); }
            else if (line.StartsWith("## ")) { FlushPara(); sb.Append("<h3>").Append(Inline(line[3..])).Append("</h3>"); }
            else if (line.Length == 0) FlushPara();
            else para.Add(line);
        }
        FlushPara();
        if (inList) sb.Append("</ul>");
        return sb.ToString();
    }

    private static string Inline(string text)
    {
        var enc = WebUtility.HtmlEncode(text);
        // Bağlantılar encode edilmiş metin üzerinde çalışır; & -> &amp; olduğu için URL'de &amp; kalır (geçerli HTML)
        enc = Link.Replace(enc, m =>
        {
            var url = m.Groups[2].Value;
            var external = url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
            return external
                ? $"<a href=\"{url}\" rel=\"noopener noreferrer nofollow\" target=\"_blank\">{m.Groups[1].Value}</a>"
                : $"<a href=\"{url}\">{m.Groups[1].Value}</a>";
        });
        enc = Bold.Replace(enc, "<strong>$1</strong>");
        enc = Italic.Replace(enc, "<em>$1</em>");
        return enc;
    }

    /// <summary>Düz metin özet (işaretleme kaldırılmış).</summary>
    public static string Plain(string source, int max = 200)
    {
        if (string.IsNullOrEmpty(source)) return string.Empty;
        var t = Regex.Replace(source, @"[#*\[\]]|\(/[^)]*\)", "").Replace("\n", " ").Trim();
        return t.Length > max ? t[..max].TrimEnd() + "…" : t;
    }
}

public static class CsvSafe
{
    /// <summary>CSV/Excel formül enjeksiyonu: =, +, -, @, tab, CR ile başlayan hücreler tek tırnakla nötralize edilir.</summary>
    public static string Cell(object value)
    {
        var s = value switch { null => "", DateTime dt => dt.ToString("yyyy-MM-dd HH:mm"), decimal d => d.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => value.ToString() };
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        if (s.Contains('"') || s.Contains(';') || s.Contains(',') || s.Contains('\n')) s = "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    public static string Formula(string s) => !string.IsNullOrEmpty(s) && "=+-@\t\r".Contains(s[0]) ? "'" + s : s;
}

public static class Slug
{
    public static string From(string text)
    {
        var f = MEDORA.Core.Security.UsernamePolicy.Fold(text);
        var s = Regex.Replace(f, @"\s+", "-").Trim('-');
        s = Regex.Replace(s, "-{2,}", "-");
        return s.Length > 80 ? s[..80].Trim('-') : s;
    }
}
