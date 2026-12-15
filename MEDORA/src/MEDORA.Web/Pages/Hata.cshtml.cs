using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MEDORA.Web.Pages;

[IgnoreAntiforgeryToken]
public class HataModel : MedoraPage
{
    public int Code { get; private set; }
    public IActionResult OnGet(int? code) { Code = code ?? 500; Response.StatusCode = Code is >= 400 and < 600 ? Code : 500; PageTitle = Code == 404 ? T("web.notFound.title") : T("web.error.title"); return Page(); }
    public IActionResult OnPost(int? code) => OnGet(code);
}
