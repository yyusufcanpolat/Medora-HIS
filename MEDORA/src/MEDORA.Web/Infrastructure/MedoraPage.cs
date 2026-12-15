using System.Data;
using System.Globalization;
using MEDORA.Core.Localization;
using MEDORA.Core.Text;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MEDORA.Web.Infrastructure;

/// <summary>Tüm sayfalar için ortak taban: servisler, dil, tema ve yerelleştirme yardımcıları.</summary>
public abstract class MedoraPage : PageModel
{
    protected MedoraServices S => HttpContext.RequestServices.GetRequiredService<MedoraServices>();
    public string Lang => WebContext.Lang(HttpContext);
    public string Theme => WebContext.Theme(HttpContext);
    public bool IsEn => Lang == "en";
    public bool HasChat => WebContext.Chat(HttpContext) != null;
    public string PageTitle { get; set; }
    [BindProperty(SupportsGet = true)] public int Pg { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public int Rows { get; set; } = 25;
    public int ListTotal { get; private set; }
    public int ListPages => ListPaging.LastPage(ListTotal, Rows);
    protected ListPageRequest PublicPageRequest(string code)
    {
        Rows = ListPaging.Size(Rows); Pg = Math.Max(1, Pg);
        return new ListPageRequest(code, Pg, Rows);
    }
    protected DataTable ApplyPublicPage(DataTable table)
    {
        var info = ListPaging.Info(table);
        if (info != null) { ListTotal = info.Total; Pg = info.Page; }
        return table;
    }
    public string PublicPageUrl(int page, int size)
    {
        var values = Request.Query.Where(x => !x.Key.Equals("pg", StringComparison.OrdinalIgnoreCase) && !x.Key.Equals("rows", StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => x.Value.Select(v => new KeyValuePair<string,string>(x.Key, v))).ToList();
        values.Add(new("pg", page.ToString(CultureInfo.InvariantCulture)));
        values.Add(new("rows", ListPaging.Size(size).ToString(CultureInfo.InvariantCulture)));
        return Request.Path.ToString() + Microsoft.AspNetCore.Http.QueryString.Create(values).ToString();
    }

    [TempData] public string Flash { get; set; }
    [TempData] public string FlashError { get; set; }

    public string T(string key) => L.Get(Lang, key);
    public string T(string key, params object[] args) => L.Get(Lang, key, args);
    public string St(string code) => string.IsNullOrEmpty(code) ? "" : L.Has("st." + code) ? L.Get(Lang, "st." + code) : code;
    public string Pick(object tr, object en) => IsEn && en != null && en != DBNull.Value && !string.IsNullOrWhiteSpace(en.ToString()) ? en.ToString() : tr == DBNull.Value ? "" : tr?.ToString();
    public string Pick(DataRow r, string field) => Pick(r[field + "Tr"], r.Table.Columns.Contains(field + "En") ? r[field + "En"] : null);
    public CultureInfo Culture => L.Culture(Lang);
    public string Date(object utc) => utc is DateTime d ? MEDORA.Data.Services.AppointmentService.ToLocal(d).ToString("d MMMM yyyy", Culture) : "";
    public string DateTimeText(object utc) => utc is DateTime d ? MEDORA.Data.Services.AppointmentService.ToLocal(d).ToString("d MMM yyyy HH:mm", Culture) : "";
    public string Money(object v) => v is decimal m ? m.ToString("N2", Culture) + " ₺" : "";
    public IHtmlContent Markup(object text) => new HtmlString(SafeMarkup.ToHtml(text?.ToString() ?? ""));

    public string ErrorText(MedoraException ex) => L.Has(ex.Key) ? ex.Localized(Lang) : T("web.error.text");
    public string ErrorText(IReadOnlyList<string> keys) => keys.Count > 0 && L.Has(keys[0]) ? T(keys[0]) : T("err.validation");

    public Dictionary<string, string> Settings => _settings ??= S.Web.PublicSettings();
    private Dictionary<string, string> _settings;
    public string Setting(string key) => Settings.TryGetValue(key, out var v) ? v : "";
    public string SettingLang(string keyBase) => IsEn && !string.IsNullOrWhiteSpace(Setting(keyBase + "En")) ? Setting(keyBase + "En") : Setting(keyBase + "Tr");
    public string HospitalName => IsEn && !string.IsNullOrWhiteSpace(Setting("hospital.nameEn")) ? Setting("hospital.nameEn") : Setting("hospital.name");

    public DataTable Menu => _menu ??= S.Web.PublicMenu();
    private DataTable _menu;

    public string ReturnUrl => Request.Path + Request.QueryString;

    protected IActionResult NotFoundPage() => NotFound();

    /// <summary>Kısmi görünümler (ör. hekim kartı) yerelleştirme yardımcılarına buradan ulaşır.</summary>
    public const string ItemKey = "medora.page";
    public static MedoraPage Of(HttpContext h) => h.Items[ItemKey] as MedoraPage;

    public override void OnPageHandlerExecuting(Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext context)
    {
        HttpContext.Items[ItemKey] = this;
        base.OnPageHandlerExecuting(context);
    }
}
