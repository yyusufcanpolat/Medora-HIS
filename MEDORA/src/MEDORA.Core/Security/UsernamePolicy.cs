using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MEDORA.Core.Security;

/// <summary>
/// Personel kullanıcı adı / e-posta politikası: ilk ad + soyad, Türkçe karakterler ASCII'ye,
/// küçük harf, nokta ayraçlı; çakışmada sayı eki. Alan adı ayarlanabilir (varsayılan medora.com.tr).
/// </summary>
public static class UsernamePolicy
{
    public const string DefaultDomain = "medora.com.tr";
    private static readonly Regex Allowed = new("^[a-z][a-z0-9]*(\\.[a-z0-9]+)+$", RegexOptions.Compiled);

    public static string Fold(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Trim())
        {
            sb.Append(ch switch
            {
                'ı' or 'I' or 'İ' or 'i' => 'i',
                'ğ' or 'Ğ' => 'g',
                'ü' or 'Ü' => 'u',
                'ş' or 'Ş' => 's',
                'ö' or 'Ö' => 'o',
                'ç' or 'Ç' => 'c',
                _ => char.ToLowerInvariant(ch)
            });
        }
        // Kalan aksanları temizle (é -> e vb.)
        var normalized = sb.ToString().Normalize(NormalizationForm.FormD);
        var clean = new StringBuilder();
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') clean.Append(ch);
            else if (ch is ' ' or '-' or '\'') clean.Append(' ');
        }
        return clean.ToString();
    }

    /// <summary>"Ayşe Nur" + "Yılmaz Öztürk" => "ayse.ozturk" (ilk ad + son soyad).</summary>
    public static string Suggest(string firstName, string lastName)
    {
        var first = Fold(firstName).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var last = Fold(lastName).Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        if (first.Length == 0 || last.Length == 0) throw new ArgumentException("Ad ve soyad gerekli.");
        return $"{first}.{last}";
    }

    /// <summary>Çakışma varsa ayse.yilmaz2, ayse.yilmaz3 ... şeklinde ilk boş adı döndürür.</summary>
    public static string MakeUnique(string baseName, Func<string, bool> exists)
    {
        if (!exists(baseName)) return baseName;
        for (int i = 2; i < 1000; i++)
        {
            var candidate = baseName + i.ToString(CultureInfo.InvariantCulture);
            if (!exists(candidate)) return candidate;
        }
        throw new InvalidOperationException("Uygun kullanıcı adı bulunamadı.");
    }

    public static bool IsValid(string username) => !string.IsNullOrEmpty(username) && username.Length <= 60 && Allowed.IsMatch(username);

    public static string EmailFor(string username, string domain = DefaultDomain) => $"{username}@{(string.IsNullOrWhiteSpace(domain) ? DefaultDomain : domain.Trim().ToLowerInvariant())}";

    private static readonly Regex EmailRx = new(@"^[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9.-]{1,180}\.[A-Za-z]{2,24}$", RegexOptions.Compiled);
    public static bool IsValidEmail(string email) => !string.IsNullOrWhiteSpace(email) && email.Length <= 150 && EmailRx.IsMatch(email.Trim());
}
