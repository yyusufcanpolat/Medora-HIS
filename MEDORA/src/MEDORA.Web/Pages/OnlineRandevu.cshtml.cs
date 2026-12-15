using System.Data;
using System.Globalization;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MEDORA.Web.Pages;

/// <summary>
/// Online randevu talebi (giriş gerekmez): bölüm → hekim → gün → boş saat (yeşil) → ad ve telefon.
/// Talep "Arama bekliyor" durumunda yönetim paneline düşer ve saat tutulur; Hasta Kabul/sekreterlik hastayı arayıp
/// bilgilerini alarak onayladığında randevu kesinleşir. Uygunluk sunucuda yeniden doğrulanır.
/// </summary>
[EnableRateLimiting("forms")]
public class OnlineRandevuModel : MedoraPage
{
    public const int DaysAhead = 21;

    [BindProperty(SupportsGet = true)] public int? Brans { get; set; }
    [BindProperty(SupportsGet = true)] public int? Hekim { get; set; }
    [BindProperty(SupportsGet = true)] public string Gun { get; set; }
    [BindProperty(SupportsGet = true)] public string Saat { get; set; }
    [BindProperty] public string FullName { get; set; }
    [BindProperty] public string Phone { get; set; }
    [BindProperty] public string Note { get; set; }
    [BindProperty] public bool Consent { get; set; }

    [TempData] public string DoneDoctor { get; set; }
    [TempData] public string DoneWhen { get; set; }
    [TempData] public string DonePhone { get; set; }
    [TempData] public int DoneRef { get; set; }

    public DataTable Units { get; private set; }
    public DataTable Doctors { get; private set; }
    public DataRow Doctor { get; private set; }
    public DataRow Unit { get; private set; }
    public List<(DateTime Day, int Free)> Days { get; } = new();
    public DateTime? Day { get; private set; }
    public List<Slot> Slots { get; private set; } = new();
    public Slot Selected { get; private set; }
    public string Error { get; private set; }
    public bool Done => DoneRef > 0;

    private DateTime NowLocal => AppointmentService.ToLocal(DateTime.UtcNow);

    private void Load()
    {
        PageTitle = T("web.appt.title");
        Units = S.Appointments.Specialties(true);
        Unit = Brans.HasValue ? Units.Rows.Cast<DataRow>().FirstOrDefault(r => (int)r["Id"] == Brans) : null;
        if (Unit == null) { Brans = null; Hekim = null; }
        if (Brans.HasValue) Doctors = S.Appointments.Doctors(Brans, true);
        Doctor = Hekim.HasValue ? Doctors?.Rows.Cast<DataRow>().FirstOrDefault(r => (int)r["Id"] == Hekim) : null;
        if (Doctor == null) { Hekim = null; return; }

        var today = NowLocal.Date;
        for (var i = 0; i < DaysAhead; i++)
        {
            var d = today.AddDays(i);
            var free = S.Appointments.AvailableSlots(Hekim.Value, d).Count(s => s.Available);
            Days.Add((d, free));
        }
        if (DateTime.TryParseExact(Gun, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var g) && Days.Any(x => x.Day == g.Date)) Day = g.Date;
        else if (Days.Any(x => x.Free > 0)) Day = Days.First(x => x.Free > 0).Day;
        if (Day == null) return;
        Gun = Day.Value.ToString("yyyy-MM-dd");
        Slots = S.Appointments.AvailableSlots(Hekim.Value, Day.Value);
        if (TimeSpan.TryParseExact(Saat, "hh\\:mm", CultureInfo.InvariantCulture, out var t))
            Selected = Slots.FirstOrDefault(s => s.StartLocal == Day.Value + t && s.Available);
        if (Selected == null) Saat = null;
    }

    public void OnGet() { if (!Done) Load(); else PageTitle = T("web.appt.title"); }

    public IActionResult OnPost()
    {
        Load();
        if (Doctor == null || Selected == null) { Error = T("web.appt.slotGone"); return Page(); }
        if (!Consent) { Error = T("web.form.consentRequired"); return Page(); }
        try
        {
            var id = S.WebRequests.RequestAppointment(Hekim!.Value, Selected.StartLocal, FullName, Phone, Note, WebContext.Ip(HttpContext));
            DoneRef = id;
            DoneDoctor = $"{Doctor["AcademicTitle"]} {Doctor["FirstName"]} {Doctor["LastName"]} · {Pick(Unit["NameTr"], Unit["NameEn"])}".Trim();
            DoneWhen = Selected.StartLocal.ToString("d MMMM yyyy dddd, HH:mm", Culture);
            DonePhone = WebRequestService.NormalizePhone(Phone);
            return Redirect("/online-randevu#talep");
        }
        catch (ValidationException ex) { Error = ex.Fields.Contains("FullName") ? T("web.form.nameInvalid") : T("web.form.phoneInvalid"); }
        catch (MedoraException ex) when (ex.Key is "err.slotTaken" or "err.slotInvalid") { Error = T("web.appt.slotGone"); Load(); }
        catch (MedoraException ex) when (ex.Key == "err.tooMany") { Error = T("web.form.tooMany"); }
        catch (MedoraException ex) { Error = ErrorText(ex); }
        return Page();
    }

    public string StepUrl(int? brans, int? hekim = null, DateTime? gun = null, string saat = null) =>
        "/online-randevu?brans=" + brans + (hekim.HasValue ? "&hekim=" + hekim : "") + (gun.HasValue ? "&gun=" + gun.Value.ToString("yyyy-MM-dd") : "") + (saat != null ? "&saat=" + saat : "");
}
