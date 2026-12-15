using Dapper;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Data.Setup;

/// <summary>
/// Başlangıç verisi: hekim takvimlerinin önümüzdeki 21 gününü gerçekçi bir dolulukla (yakın günler daha dolu) randevu ve
/// arama bekleyen web taleplerine ayırır. Yalnız kurulum aracından çağrılır; mevcut randevulara dokunmaz, yalnız eksik doluluğu tamamlar.
/// Hasta kaydı olmayan (boş) kurulumlarda hiçbir şey yapmaz.
/// </summary>
public static class ScheduleFiller
{
    public static (int Appointments, int Requests) TopUp(MedoraConfig cfg, Action<string> log = null, int seed = 0)
    {
        var s = new MedoraServices(cfg);
        var db = s.Db;
        var patients = db.Query<(int Id, string First, string Last)>("SELECT Id, FirstName, LastName FROM dbo.Patients WHERE IsActive=1").ToList();
        if (patients.Count == 0) return (0, 0);
        var creator = db.Scalar<int?>("SELECT TOP 1 u.Id FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE r.Code=N'REGISTRAR' AND u.IsActive=1 ORDER BY u.Id")
            ?? db.Scalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1");
        var doctors = db.Query<(int Id, int SpecialtyId)>(@"SELECT s.Id, s.SpecialtyId FROM dbo.Staff s WHERE s.StaffType=N'Doctor' AND s.Status=N'Active' AND s.SpecialtyId IS NOT NULL
 AND EXISTS (SELECT 1 FROM dbo.DoctorSchedules d WHERE d.DoctorId=s.Id)").ToList();
        var r = new Random(seed == 0 ? Environment.TickCount : seed);
        var today = AppointmentService.ToLocal(DateTime.UtcNow).Date;
        string Phone() => $"05{r.Next(30, 56)} {r.Next(100, 999)} {r.Next(10, 99)} {r.Next(10, 99)}";
        var notes = new[] { null, null, "Kontrol randevusu", "İlk muayene", "Tahlil sonuçlarını göstermek için", "Telefonla alındı" };
        var reqNotes = new[] { null, "Öğleden sonra aranmayı tercih ederim.", "Kontrol randevusu istiyorum.", "İlk kez başvuruyorum.", "Mümkünse aynı hafta içinde." };
        int appts = 0, reqs = 0;
        // Tekrar çalıştırıldığında aynı hedef doluluk kullanılır (hekim+gün için sabit), mevcut talepli günlere yeni talep eklenmez.
        var hasReq = db.Query<(int DoctorId, DateTime StartAt)>("SELECT DoctorId, StartAt FROM dbo.AppointmentRequests WHERE StartAt>=@f", new { f = AppointmentService.ToUtc(today) })
            .Select(x => (x.DoctorId, AppointmentService.ToLocal(x.StartAt).Date)).ToHashSet();
        static double Jitter(int doctor, DateTime date) { var h = (uint)(doctor * 73856093) ^ (uint)(date.DayOfYear * 19349663) ^ (uint)(date.Year * 83492791); h = (h ^ (h >> 15)) * 2246822519u; h ^= h >> 13; return (h % 10000) / 10000.0; }
        var rows = new List<object>(); var reqRows = new List<object>();
        var busyPatients = db.Query<(int PatientId,DateTime StartAt,DateTime EndAt)>("SELECT PatientId,StartAt,EndAt FROM dbo.Appointments WHERE EndAt>=@from AND Status IN(N'Scheduled',N'CheckedIn',N'InExam',N'Completed')",new {from=AppointmentService.ToUtc(today)}).GroupBy(x=>x.PatientId).ToDictionary(g=>g.Key,g=>g.Select(x=>(x.StartAt,x.EndAt)).ToList());
        foreach (var d in doctors)
        {
            for (var day = 0; day < 21; day++)
            {
                var date = today.AddDays(day);
                var slots = s.Appointments.AvailableSlots(d.Id, date);
                if (slots.Count == 0) continue;
                // Yakın günler daha dolu: bugün ~%70, ilk hafta ~%55, ikinci hafta ~%35, sonrası ~%20 (hekimden hekime ±%15)
                var target = (day == 0 ? .70 : day < 7 ? .55 : day < 14 ? .35 : .20) + (Jitter(d.Id, date) - .5) * .3;
                var busy = slots.Count(x => !x.Available);
                var want = Math.Min(8, (int)Math.Round(slots.Count * Math.Clamp(target, .05, .9))) - busy;
                var free = slots.Where(x => x.Available).OrderBy(_ => r.Next()).ToList();
                foreach (var slot in free.Take(Math.Max(0, want)))
                {
                    var su = AppointmentService.ToUtc(slot.StartLocal); var eu=AppointmentService.ToUtc(slot.EndLocal);
                    var candidates=patients.Where(p=>!busyPatients.TryGetValue(p.Id,out var times)||!times.Any(t=>t.StartAt<eu&&t.EndAt>su)).ToList();
                    if(candidates.Count==0) continue;
                    var p = candidates[r.Next(candidates.Count)];
                    if(!busyPatients.TryGetValue(p.Id,out var patientTimes)) busyPatients[p.Id]=patientTimes=new();
                    patientTimes.Add((su,eu));
                    rows.Add(new { p.Id, doc = d.Id, spec = d.SpecialtyId, su = AppointmentService.ToUtc(slot.StartLocal), eu = AppointmentService.ToUtc(slot.EndLocal),
                        src = r.NextDouble() < .45 ? "Phone" : "Desktop", note = notes[r.Next(notes.Length)], by = creator, at = DateTime.UtcNow.AddHours(-r.Next(2, 24 * 20)) });
                    appts++;
                }
                // Bazı günlerde arama bekleyen web talebi (sitede "Onay bekliyor" olarak görünür)
                if (day is > 0 and < 10 && Jitter(d.Id + 7919, date) < .18 && !hasReq.Contains((d.Id, date)) && free.Count > want + 1)
                {
                    var slot = free[Math.Max(0, want)];
                    var p = patients[r.Next(patients.Count)];
                    reqRows.Add(new { doc = d.Id, spec = d.SpecialtyId, su = AppointmentService.ToUtc(slot.StartLocal), eu = AppointmentService.ToUtc(slot.EndLocal),
                        n = p.First + " " + p.Last, ph = Phone(), note = reqNotes[r.Next(reqNotes.Length)], at = DateTime.UtcNow.AddMinutes(-r.Next(10, 60 * 30)) });
                    reqs++;
                }
            }
        }
        db.Tx((c, tx) =>
        {
            c.Execute(@"INSERT dbo.Appointments(PatientId,DoctorId,SpecialtyId,StartAt,EndAt,Status,Source,Notes,CreatedBy,CreatedAt)
VALUES(@Id,@doc,@spec,@su,@eu,N'Scheduled',@src,@note,@by,@at)", rows, tx);
            c.Execute(@"INSERT dbo.AppointmentRequests(DoctorId,SpecialtyId,StartAt,EndAt,FullName,Phone,Note,RequestedAt,IpAddress)
VALUES(@doc,@spec,@su,@eu,@n,@ph,@note,@at,N'127.0.0.1')", reqRows, tx);
        });
        log?.Invoke($"Hekim takvimleri: önümüzdeki 21 gün için {appts} randevu ve {reqs} arama bekleyen talep eklendi.");
        return (appts, reqs);
    }
}
