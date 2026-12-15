using System.Data;
using MEDORA.Web.Infrastructure;

namespace MEDORA.Web.Pages;

public class AnlasmaliKurumlarModel : MedoraPage
{
    public DataTable Items { get; private set; }
    public void OnGet() { Items = ApplyPublicPage(S.Web.PublicInstitutions(PublicPageRequest("publicInstitutions"))); PageTitle = T("web.institutions.title"); }
}
