using System.Data;
using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MEDORA.Web.Pages;

public class BirimlerModel : MedoraPage
{
    public DataTable Units { get; private set; }
    public DataRow Unit { get; private set; }
    public DataTable Doctors { get; private set; }

    public IActionResult OnGet(string code)
    {
        Units = string.IsNullOrEmpty(code) ? ApplyPublicPage(S.Web.PublicSpecialties(PublicPageRequest("publicSpecialties"))) : S.Web.PublicSpecialties();
        if (!string.IsNullOrEmpty(code))
        {
            Unit = Units.Rows.Cast<DataRow>().FirstOrDefault(r => string.Equals((string)r["Code"], code, StringComparison.OrdinalIgnoreCase));
            if (Unit == null) return NotFound();
            Doctors = ApplyPublicPage(S.Web.PublicDoctors((int)Unit["Id"], pageRequest: PublicPageRequest("publicDoctors")));
            PageTitle = Pick(Unit["NameTr"], Unit["NameEn"]);
        }
        else PageTitle = T("web.units.title");
        return Page();
    }
}
