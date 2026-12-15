using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MEDORA.Web.Pages;

public class SayfaModel : MedoraPage
{
    public dynamic Item { get; private set; }
    public IActionResult OnGet(string slug)
    {
        Item = S.Web.PublicPage(slug ?? "");
        if (Item == null) return NotFound();
        PageTitle = Pick(Item.TitleTr, Item.TitleEn);
        return Page();
    }
}
