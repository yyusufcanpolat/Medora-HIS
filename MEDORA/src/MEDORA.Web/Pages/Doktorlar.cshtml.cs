using System.Data;
using MEDORA.Data.Services;
using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MEDORA.Web.Pages;

public class DoktorlarModel : MedoraPage
{
    [BindProperty(SupportsGet = true)] public int? Brans { get; set; }
    [BindProperty(SupportsGet = true)] public string Q { get; set; }
    public DataTable Units { get; private set; }
    public DataTable Doctors { get; private set; }
    public dynamic Doctor { get; private set; }
    public List<(DateTime Day, List<Slot> Slots)> Upcoming { get; } = new();

    public IActionResult OnGet(int? id)
    {
        Units = S.Web.PublicSpecialties();
        if (id != null)
        {
            Doctor = S.Web.PublicDoctor(id.Value);
            if (Doctor == null) return NotFound();
            PageTitle = $"{Doctor.AcademicTitle} {Doctor.FirstName} {Doctor.LastName}".Trim();
            var today = AppointmentService.ToLocal(DateTime.UtcNow).Date;
            for (int i = 0; i < 14 && Upcoming.Count < 4; i++)
            {
                var day = today.AddDays(i);
                var slots = S.Appointments.AvailableSlots(id.Value, day).Where(s => s.Available).ToList();
                if (slots.Count > 0) Upcoming.Add((day, slots.Take(8).ToList()));
            }
            return Page();
        }
        Q = Q?.Trim(); if (Q?.Length > 60) Q = Q[..60];
        Doctors = ApplyPublicPage(S.Web.PublicDoctors(Brans, Q, PublicPageRequest("publicDoctors")));
        PageTitle = T("web.doctors.title");
        return Page();
    }
}
