using System.Collections.Concurrent;
using System.Globalization;

namespace MEDORA.Core.Localization;

/// <summary>
/// Merkezi TR/EN kaynak sözlüğü. Masaüstü ve web aynı anahtarları kullanır.
/// Eksik anahtar geliştirmede "⟦anahtar⟧" olarak görünür ve testte yakalanır.
/// </summary>
public static partial class L
{
    private static volatile string _lang = "tr";
    public static string Lang { get => _lang; set => _lang = value == "en" ? "en" : "tr"; }
    public static bool IsEn => _lang == "en";
    public static event Action LanguageChanged;
    public static void SetLanguage(string lang) { Lang = lang; LanguageChanged?.Invoke(); }

    public static CultureInfo Culture(string lang = null) => CultureInfo.GetCultureInfo((lang ?? _lang) == "en" ? "en-GB" : "tr-TR");

    private static readonly ConcurrentDictionary<string, (string tr, string en)> Map = new(StringComparer.Ordinal);

    static L()
    {
        foreach (var (k, tr, en) in Common()) Map[k] = (tr, en);
        foreach (var (k, tr, en) in Statuses()) Map[k] = (tr, en);
        foreach (var (k, tr, en) in Desktop()) Map[k] = (tr, en);
        foreach (var (k, tr, en) in Workspace()) Map[k] = (tr, en);
        foreach (var (k, tr, en) in Web()) Map[k] = (tr, en);
        foreach (var (k, tr, en) in Modules()) Map[k] = (tr, en);
        Map["d.nav.search"] = ("Menü veya işlem ara…", "Find menu or action…");
        Map["d.nav.localSearch"] = ("Bu modülde ekran veya işlem ara…", "Find screen or action in this module…");
        Map["d.nav.results"] = ("Arama sonuçları", "Search results");
        Map["d.nav.noResults"] = ("Yetkili olduğunuz sonuç bulunamadı.", "No accessible results found.");
        Map["d.nav.form"] = ("Form aç", "Open form");
        Map["d.nav.record"] = ("İlgili ekrana git", "Go to screen");
        Map["d.nav.selectRecord"] = ("{0} işlemi için ilgili kaydı seçin ve işlemi açın.", "Select the relevant record and open the {0} action.");
        Map["d.nav.selectProfile"] = ("{0} işlemi için ilgili kullanıcının profilini açın.", "Open the relevant user's profile for the {0} action.");
        Map["d.acc.overrides"]=("Kullanıcıya özel yetkiler","Personal access overrides");
        Map["col.PermissionCode"]=("Yetki","Permission"); Map["col.Allowed"]=("İzin verildi","Allowed"); Map["col.ChangedAt"]=("Değişiklik tarihi","Changed at");
        Map["a.permanentGrant"]=("Kalıcı yetki düzenle","Edit permanent access");
        Map["f.OverrideMode"]=("Yetki kararı","Access decision");
        Map["st.Allow"]=("İzin ver","Allow"); Map["st.Deny"]=("Engelle","Deny"); Map["st.Inherit"]=("Rol/gruptan devral","Inherit role/group");
        Map["f.NewPassword"]=("Yeni parola","New password");Map["f.ConfirmPassword"]=("Parola tekrar","Confirm password");
        Map["a.activatePatient"]=("Hastayı aktifleştir","Reactivate patient");
        Map["a.requestPatientRemoval"]=("Hasta silme talebi","Request patient removal");
        Map["v.patientRemoval"]=("Hasta silme onayları","Patient removal approvals");
        Map["a.approvePatientRemoval"]=("Arşivlemeyi onayla","Approve archive");
        Map["a.rejectPatientRemoval"]=("Talebi reddet","Reject request");
    }

    public static string T(string key) => Get(_lang, key);
    public static string T(string key, params object[] args) => string.Format(Culture(), Get(_lang, key), args);
    public static string Get(string lang, string key) =>
        key != null && Map.TryGetValue(key, out var v) ? (lang == "en" ? v.en : v.tr) : $"⟦{key}⟧";
    public static string Get(string lang, string key, params object[] args) => string.Format(Culture(lang), Get(lang, key), args);
    public static bool Has(string key) => Map.ContainsKey(key);
    public static IReadOnlyCollection<string> Keys => Map.Keys.ToList();
    public static (string tr, string en) Pair(string key) => Map.TryGetValue(key, out var v) ? v : (key, key);

    /// <summary>Durum kodu için iki dilli etiket: "st.Scheduled" anahtarı yoksa kodun kendisi.</summary>
    public static string Status(string code) => code == null ? "" : Map.ContainsKey("st." + code) ? T("st." + code) : code;
    public static string Status(string lang, string code) => code == null ? "" : Map.ContainsKey("st." + code) ? Get(lang, "st." + code) : code;

    /// <summary>Çift dilli veritabanı alanı seçimi (NameTr/NameEn).</summary>
    public static string Pick(string tr, string en) => IsEn && !string.IsNullOrWhiteSpace(en) ? en : tr;
    public static string Pick(string lang, string tr, string en) => lang == "en" && !string.IsNullOrWhiteSpace(en) ? en : tr;

    public static string Money(decimal v, string lang = null) => v.ToString("#,##0.00", Culture(lang)) + " ₺";
    public static string Num(long v, string lang = null) => v.ToString("#,##0", Culture(lang));
    public static string Date(DateTime utcOrDate, bool isUtc = true, string lang = null) => (isUtc ? utcOrDate.ToLocalTime() : utcOrDate).ToString("dd.MM.yyyy", Culture(lang));
    public static string DateTimeText(DateTime utc, string lang = null) => utc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Culture(lang));
    public static string Time(DateTime utc, string lang = null) => utc.ToLocalTime().ToString("HH:mm", Culture(lang));
}
