using System.Data;

namespace MEDORA.Web.Infrastructure;

/// <summary>
/// Web sitesinde kullanılan fotoğraflar (wwwroot/img/foto; kaynak ve lisanslar Docs/Gorsel_Kaynaklari.md).
/// Bölüm için yönetim panelinden görsel yüklendiyse o görsel, yoksa bölüme uygun fotoğraf kullanılır.
/// </summary>
public static class Photos
{
    public const string Hero = "/img/foto/hasta-odasi-2.jpg";
    public const string Lobby = "/img/foto/lobi.jpg";
    public const string Consult = "/img/foto/poliklinik.jpg";
    public const string Contact = "/img/foto/danismanlik.jpg";
    public const string Doctors = "/img/foto/hekim-tablet.jpg";
    public const string Appointment = "/img/foto/muayene.jpg";

    private static readonly Dictionary<string, string> BySpecialty = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KARD"] = "kardiyoloji", ["DAH"] = "dahiliye", ["NOR"] = "noroloji", ["GCER"] = "cerrahi", ["ORT"] = "ortopedi",
        ["BSC"] = "mr-goruntuleme", ["KAD"] = "kadin-dogum", ["COC"] = "cocuk", ["GOZ"] = "goz", ["KBB"] = "kbb",
        ["DER"] = "dermatoloji", ["URO"] = "ultrason", ["PSI"] = "danismanlik", ["GOG"] = "gogus", ["KVC"] = "ameliyathane",
        ["GCR"] = "radyoloji", ["GAS"] = "gastroenteroloji", ["END"] = "laboratuvar", ["NEF"] = "nefroloji", ["HEM"] = "laboratuvar",
        ["ROM"] = "fizik-tedavi-2", ["ONK"] = "hasta-odasi", ["RONK"] = "radyoloji", ["ENF"] = "poliklinik", ["PLS"] = "muayene",
        ["FTR"] = "fizik-tedavi", ["DIS"] = "dis", ["CCER"] = "ameliyathane", ["ANE"] = "yogun-bakim", ["GER"] = "hasta-odasi",
        ["ALI"] = "muayene", ["BES"] = "danismanlik", ["SPOR"] = "fizik-tedavi-2", ["ALG"] = "fizik-tedavi",
    };

    /// <summary>Sağlık Rehberi ve duyuru kategorisine uygun fotoğraf.</summary>
    private static readonly Dictionary<string, string> ByCategory = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Kardiyoloji"] = "kardiyoloji", ["Endokrinoloji"] = "dahiliye", ["Çocuk Sağlığı"] = "cocuk", ["Fizik Tedavi"] = "fizik-tedavi", ["Nöroloji"] = "noroloji",
        ["Alerji"] = "muayene", ["Genel"] = "poliklinik", ["Üroloji"] = "nefroloji", ["Göz"] = "goz", ["Göğüs Hastalıkları"] = "gogus", ["Kadın Doğum"] = "kadin-dogum",
        ["Spor Hekimliği"] = "fizik-tedavi-2", ["Romatoloji"] = "ortopedi", ["Diş"] = "dis", ["Algoloji"] = "fizik-tedavi", ["Geriatri"] = "hasta-odasi",
        ["Hematoloji"] = "laboratuvar", ["Dermatoloji"] = "dermatoloji", ["Gastroenteroloji"] = "gastroenteroloji", ["Psikiyatri"] = "danismanlik",
        ["Enfeksiyon"] = "laboratuvar", ["Genel Cerrahi"] = "ameliyathane", ["KBB"] = "kbb", ["Kalp Damar Cerrahisi"] = "cerrahi", ["Beslenme"] = "danismanlik",
        ["Duyuru"] = "lobi", ["Sağlık"] = "poliklinik", ["Dijital"] = "hekim-tablet", ["Ziyaretçi"] = "lobi", ["Etkinlik"] = "danismanlik", ["Kurumsal"] = "hasta-odasi-2",
    };

    /// <summary>Kurumsal sayfalar için kapak fotoğrafı (yasal metinlerde kapak yok).</summary>
    public static string ForPage(string slug) => slug switch
    {
        "hakkimizda" => "/img/foto/lobi.jpg", "yonetim" => "/img/foto/hekim-tablet.jpg", "kalite" => "/img/foto/laboratuvar.jpg",
        "misyon-vizyon" => "/img/foto/hasta-odasi-2.jpg", "insan-kaynaklari" => "/img/foto/danismanlik.jpg", "ziyaret-kurallari" => "/img/foto/hasta-odasi.jpg",
        "yatis-bilgileri" => "/img/foto/hasta-odasi-2.jpg", "hasta-haklari" => "/img/foto/poliklinik.jpg", "check-up" => "/img/foto/muayene.jpg",
        _ => null,
    };

    public static string ForCategory(string category) => "/img/foto/" + (category != null && ByCategory.TryGetValue(category, out var f) ? f : "poliklinik") + ".jpg";

    private static readonly string[] Rotation = { "poliklinik", "laboratuvar", "muayene", "hekim-tablet", "danismanlik", "ultrason", "eczane", "hasta-odasi" };

    /// <summary>Yönetim panelinden yüklenen görselin diskte gerçekten bulunup bulunmadığı (Program.cs ayarlar).
    /// Veri klasörü taşınmış veya dosya silinmişse kırık görsel yerine yerel fotoğraf gösterilir.</summary>
    public static Func<string, bool> MediaExists { get; set; } = _ => true;

    public static string Media(object file) => file is string f && !string.IsNullOrWhiteSpace(f) && MediaExists(f) ? "/media/" + Uri.EscapeDataString(f) : null;

    public static string ForSpecialty(DataRow r)
    {
        if (r.Table.Columns.Contains("ImagePath") && Media(r["ImagePath"]) is string m) return m;
        return ForSpecialtyCode(r["Code"] as string);
    }

    public static string ForSpecialtyCode(string code) => "/img/foto/" + (code != null && BySpecialty.TryGetValue(code, out var f) ? f : "poliklinik") + ".jpg";

    /// <summary>Kendi görseli olmayan yazılar için sabit (her yüklemede aynı) fotoğraf.</summary>
    public static string ForPost(DataRow r)
    {
        if (Media(r["ImageFile"]) is string m) return m;
        if (r.Table.Columns.Contains("Category") && r["Category"] is string cat && ByCategory.TryGetValue(cat, out var byCat)) return "/img/foto/" + byCat + ".jpg";
        return "/img/foto/" + Rotation[Math.Abs((int)r["Id"]) % Rotation.Length] + ".jpg";
    }

    /// <summary>Hekim baş harfleri (fotoğraf yerine zarif monogram).</summary>
    public static string Initials(object first, object last) =>
        $"{(first as string)?.FirstOrDefault()}{(last as string)?.FirstOrDefault()}".ToUpper(new System.Globalization.CultureInfo("tr-TR"));
}
