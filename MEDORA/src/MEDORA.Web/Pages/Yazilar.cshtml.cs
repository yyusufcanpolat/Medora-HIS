using System.Data;
using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MEDORA.Web.Pages;

/// <summary>Sağlık rehberi (makale) ve duyurular: liste ve detay.</summary>
public class YazilarModel : MedoraPage
{
    public string Kind { get; private set; }
    public string Base { get; private set; }
    public DataTable Items { get; private set; }
    public dynamic Item { get; private set; }
    public DataTable Others { get; private set; }
    [BindProperty(SupportsGet = true)] public int P { get; set; } = 1;
    public bool HasMore { get; private set; }

    public IActionResult OnGet(string slug)
    {
        Base = Request.Path.StartsWithSegments("/duyurular") ? "/duyurular" : "/saglik-rehberi";
        Kind = Base == "/duyurular" ? "Announcement" : "Article";
        if (!string.IsNullOrEmpty(slug))
        {
            Item = S.Web.PublicPost(slug);
            if (Item == null || (string)Item.Kind != Kind) return NotFound();
            PageTitle = Pick(Item.TitleTr, Item.TitleEn);
            Others = S.Web.PublicPosts(Kind, 4);
            return Page();
        }
        if (!Request.Query.ContainsKey("pg") && P > 1) Pg = P;
        Items = ApplyPublicPage(S.Web.PublicPostsPage(Kind, PublicPageRequest("publicPosts")));
        P = Pg; HasMore = Pg < ListPages;
        PageTitle = Kind == "Announcement" ? T("web.news.title") : T("web.guide.title");
        return Page();
    }
}
