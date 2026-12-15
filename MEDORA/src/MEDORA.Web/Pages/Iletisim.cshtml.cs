using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MEDORA.Web.Pages;

/// <summary>
/// İletişim: mesaj formu (seçilen birime yönlendirilir) ve "Bilgilerinizi bırakın, sizi arayalım" formu.
/// Her ikisi de yönetim panelindeki Web Mesajları ekranına ve ilgili birimin bildirimlerine düşer.
/// </summary>
[EnableRateLimiting("forms")]
public class IletisimModel : MedoraPage
{
    [BindProperty] public string Name { get; set; }
    [BindProperty] public string Email { get; set; }
    [BindProperty] public string Phone { get; set; }
    [BindProperty] public string Department { get; set; } = "General";
    [BindProperty] public string Subject { get; set; }
    [BindProperty] public string Message { get; set; }
    [BindProperty] public bool Consent { get; set; }

    [BindProperty] public string CbName { get; set; }
    [BindProperty] public string CbPhone { get; set; }
    [BindProperty] public string CbDepartment { get; set; } = "Appointments";
    [BindProperty] public string CbTime { get; set; } = "Any";
    [BindProperty] public string CbNote { get; set; }

    public string Error { get; private set; }
    public string CbError { get; private set; }

    public static IEnumerable<string> Departments => WebRequestService.Departments;
    public static IEnumerable<string> Times => WebRequestService.PreferredTimes;

    public void OnGet() => PageTitle = T("web.contact.title");

    public IActionResult OnPostContact()
    {
        PageTitle = T("web.contact.title");
        if (!Consent) { Error = T("web.form.consentRequired"); return Page(); }
        try
        {
            S.WebRequests.SubmitContact(Name, Email, Phone, Department, Subject, Message, WebContext.Ip(HttpContext));
            Flash = T("web.contact.sent", T("web.dept." + Department));
            return Redirect("/iletisim");
        }
        catch (ValidationException) { Error = T("web.contact.invalid"); }
        catch (MedoraException ex) { Error = ex.Key == "err.tooMany" ? T("web.form.tooMany") : ErrorText(ex); }
        return Page();
    }

    public IActionResult OnPostCallback()
    {
        PageTitle = T("web.contact.title");
        try
        {
            S.WebRequests.RequestCallback(CbName, CbPhone, CbDepartment, CbTime, CbNote, WebContext.Ip(HttpContext));
            Flash = T("web.callback.sent");
            return Redirect("/iletisim#geri-arama");
        }
        catch (ValidationException ex) { CbError = ex.Fields.Contains("FullName") ? T("web.form.nameInvalid") : T("web.form.phoneInvalid"); }
        catch (MedoraException ex) { CbError = ex.Key == "err.tooMany" ? T("web.form.tooMany") : ErrorText(ex); }
        return Page();
    }
}
