using System.Globalization;
using System.Text;
using MEDORA.Core.Localization;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Workspace;

/// <summary>Veritabanına sorgu göndermeyen, yalnız etkin menü ve işlem tanımlarını arayan katalog.</summary>
public static class NavigationSearch
{
    public sealed record Hit(string Module, string View, string Action, string Section, string Title, string Path, bool OpensForm);

    public static bool CanSee(UserContext user, ViewDef view) => user != null && view != null &&
        !user.DisabledModules.Contains(view.Module) && view.IsVisibleTo(user);

    public static bool CanUse(UserContext user, ViewDef view, ActionDef action) => CanSee(user, view) &&
        action != null && user.Has(action.Permission) && view.Actions.Any(a => a.Code == action.Code);

    public static bool CanOpenForm(ActionDef action) => action != null && action.Selection == Selection.None &&
        action.OpensView == null && (action.Fields.Length > 0 || action.Confirm);

    // Türkçe noktalı/noktasız i ve aksan farklılıkları, büyük/küçük harf ve fazla boşluklar aramayı bozmaz.
    public static string Normalize(string text)
    {
        var b = new StringBuilder();
        foreach (var c in (text ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            b.Append(c == 'ı' ? 'i' : char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(" ", b.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Aliases(string view, string action, string lang) => (view, action, lang == "en") switch
    {
        ("patients", null, false) => "hastalar hasta listesi hasta dosyaları hasta kabul",
        ("patients", "registerPatient", false) => "hasta oluştur hasta ekle yeni hasta kayıt",
        ("accounts", null, false) => "hesaplar kullanıcılar personel hesapları kullanıcı yönetimi",
        ("accounts", "createAccount", false) => "hesap oluşturma hesap açma hesap oluştur yeni kullanıcı kullanıcı ekle personel hesabı oluştur kullanıcı oluşturma",
        ("accounts", "createExistingAccount", false) => "ik personeli mevcut personel hesap açma",
        ("accounts", "permanentGrant", false) => "yetki matrisi kalıcı yetki izin verme erişim yönetimi",
        ("accounts", "resetPassword", false) => "şifre sıfırlama parola değiştirme",
        ("appointments", "book", false) => "randevu al randevu oluşturma yeni randevu",
        ("queue", null, false) => "hasta sırası sıra çağırma",
        ("worklist", null, false) => "muayene hasta muayene listesi",
        ("lab", null, false) => "kan tahlili laboratuvar tetkik",
        ("accounts", "createAccount", true) => "create account add user new employee",
        ("patients", null, true) => "patients patient list admission",
        _ => ""
    };

    public static IReadOnlyList<Hit> Find(UserContext user, string text, string lang, string module = null)
    {
        var q = Normalize(text);
        if (q.Length == 0 || user == null) return Array.Empty<Hit>();
        var words = q.Split(' ');
        var matches = new List<(Hit Hit, int Score)>();
        var modules = new HashSet<string>(StringComparer.Ordinal);
        string T(string key) => L.Get(lang, key);
        void Add(Hit h, string aliases = "")
        {
            var title = Normalize(h.Title);
            var extra = Normalize(h.Path + " " + aliases);
            var all = title + " " + extra;
            if (!words.All(w => all.Contains(w, StringComparison.Ordinal))) return;
            var score = title == q ? 0 : title.StartsWith(q, StringComparison.Ordinal) ? 1 : title.Contains(q, StringComparison.Ordinal) ? 2 :
                Normalize(aliases).Contains(q, StringComparison.Ordinal) ? 3 : words.All(w => title.Contains(w, StringComparison.Ordinal)) ? 4 : 5;
            matches.Add((h, score));
        }
        foreach (var v in WorkspaceCatalog.All.Where(v => (module == null || v.Module == module) && CanSee(user, v)))
        {
            var mod = T("mod." + v.Module);
            var group = Catalog.Module(v.Module)?.Group;
            var path = group == null ? mod : T("grp." + group) + " / " + mod;
            var title = T(v.TitleKey);
            if (module == null && modules.Add(v.Module) && !WorkspaceCatalog.ForModule(v.Module).Any(w => CanSee(user, w) && T(w.TitleKey) == mod))
                Add(new Hit(v.Module, null, null, null, mod, path, false));
            Add(new Hit(v.Module, v.Code, null, null, title, path, false), Aliases(v.Code, null, lang));
            if (v.Custom == "accounts")
            {
                Add(new Hit(v.Module, v.Code, null, "users", T("d.acc.tabAccounts"), mod, false), lang == "en" ? "users staff accounts" : "kullanıcılar hesaplar personel");
                Add(new Hit(v.Module, v.Code, null, "groups", T("d.acc.tabGroups"), mod, false), lang == "en" ? "security email groups" : "güvenlik mail eposta grupları");
            }
            foreach (var a in v.Actions.Where(a => CanUse(user, v, a)))
            {
                // Eski kalıcı yetki formuna yönlendirmeyin; profil içindeki yetki matrisi kullanılır.
                var direct = CanOpenForm(a) && (v.Custom == null || v.Custom == "accounts");
                Add(new Hit(v.Module, v.Code, a.Code, null, T(a.LabelKey), mod + (title == mod ? "" : " / " + title), direct), Aliases(v.Code, a.Code, lang));
            }
        }
        return matches.OrderBy(x => x.Score).ThenBy(x => x.Hit.Action == null ? 0 : 1)
            .ThenBy(x => x.Hit.Title, StringComparer.Create(L.Culture(lang), true)).Select(x => x.Hit).Distinct().ToArray();
    }
}
