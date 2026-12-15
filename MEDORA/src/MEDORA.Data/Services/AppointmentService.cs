using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed class Slot
{
    public DateTime StartLocal { get; set; }
    public DateTime EndLocal { get; set; }
    public bool Available { get; set; }
    /// <summary>Saat, web'den gelen ve arama bekleyen bir randevu talebiyle tutuluyor.</summary>
    public bool Held { get; set; }
    public string Label => StartLocal.ToString("HH:mm");
}

/// <summary>
/// Randevu, takvim ve sıramatik. Çifte rezervasyon üç katmanda engellenir: uygunluk kontrolü,
/// transaction içinde UPDLOCK/HOLDLOCK ile hekim satırları kilidi ve DB'de filtreli benzersiz indeks (UX_Appt_DoctorSlot).
/// Saatler yerel saatle girilir, UTC saklanır.
/// </summary>
public sealed class AppointmentService : ServiceBase
{
    public AppointmentService(Db db, AuditService audit) : base(db, audit) { }

    public static TimeZoneInfo Tz { get; set; } = TimeZoneInfo.Local;
    public static DateTime ToUtc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Tz);
    public static DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Tz);

    public DataTable Specialties(bool webOnly = false) => Db.Table(
        "SELECT Id, Code, NameTr, NameEn, ExamFee, SlotMinutes, IconKey, ImagePath, DescriptionTr, DescriptionEn FROM dbo.Specialties WHERE IsActive=1 AND (@webOnly=0 OR WebVisible=1) ORDER BY SortOrder", new { webOnly });

    public DataTable Doctors(int? specialtyId, bool webOnly = false) => Db.Table(@"SELECT s.Id, s.AcademicTitle, s.FirstName, s.LastName, s.SpecialtyId, sp.NameTr SpecTr, sp.NameEn SpecEn, s.PhotoPath, s.BioTr, s.BioEn, s.Gender
FROM dbo.Staff s JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId
WHERE s.StaffType=N'Doctor' AND s.Status IN (N'Active',N'OnLeave') AND (@specialtyId IS NULL OR s.SpecialtyId=@specialtyId) AND (@webOnly=0 OR s.WebVisible=1)
  AND EXISTS (SELECT 1 FROM dbo.DoctorSchedules ds WHERE ds.DoctorId=s.Id)
ORDER BY sp.SortOrder, s.LastName", new { specialtyId, webOnly });

    public List<Slot> AvailableSlots(int doctorId, DateTime dateLocal)
    {
        var date = dateLocal.Date;
        var slots = new List<Slot>();
        var sched = Db.One<(TimeSpan StartTime, TimeSpan EndTime, int SlotMinutes)>(
            "SELECT StartTime, EndTime, SlotMinutes FROM dbo.DoctorSchedules WHERE DoctorId=@doctorId AND DayOfWeek=@dow", new { doctorId, dow = (int)date.DayOfWeek });
        if (sched == default) return slots;
        var blocked = Db.Scalar<int>(@"SELECT (SELECT COUNT(*) FROM dbo.DoctorTimeOff WHERE DoctorId=@doctorId AND @date BETWEEN StartDate AND EndDate)
 + (SELECT COUNT(*) FROM dbo.Holidays WHERE HolidayDate=@date)
 + (SELECT COUNT(*) FROM dbo.LeaveRequests WHERE StaffId=@doctorId AND Status=N'Approved' AND @date BETWEEN StartDate AND EndDate)
 + (SELECT COUNT(*) FROM dbo.Staff WHERE Id=@doctorId AND (Status NOT IN (N'Active') OR (LeaveDate IS NOT NULL AND LeaveDate<@date)))", new { doctorId, date });
        if (blocked > 0) return slots;
        var dayStartUtc = ToUtc(date); var dayEndUtc = ToUtc(date.AddDays(1));
        var taken = Db.Query<(DateTime StartAt, DateTime EndAt)>(@"SELECT StartAt,EndAt FROM dbo.Appointments WHERE DoctorId=@doctorId AND EndAt>@dayStartUtc AND StartAt<@dayEndUtc AND Status IN (N'Scheduled',N'CheckedIn',N'InExam',N'Completed')",
            new { doctorId, dayStartUtc, dayEndUtc }).ToArray();
        var held = Db.Query<(DateTime StartAt, DateTime EndAt)>(@"SELECT StartAt,EndAt FROM dbo.AppointmentRequests WHERE DoctorId=@doctorId AND EndAt>@dayStartUtc AND StartAt<@dayEndUtc AND Status=N'AwaitingCall'",
            new { doctorId, dayStartUtc, dayEndUtc }).ToArray();
        var nowLocal = ToLocal(DateTime.UtcNow);
        for (var t = date + sched.StartTime; t + TimeSpan.FromMinutes(sched.SlotMinutes) <= date + sched.EndTime; t = t.AddMinutes(sched.SlotMinutes))
        {
            if (t.Hour == 12) continue; // öğle arası
            var end = t.AddMinutes(sched.SlotMinutes);
            var startUtc = ToUtc(t); var endUtc = ToUtc(end);
            bool busy = taken.Any(a => a.StartAt < endUtc && a.EndAt > startUtc);
            bool reserved = held.Any(a => a.StartAt < endUtc && a.EndAt > startUtc);
            slots.Add(new Slot { StartLocal = t, EndLocal = end, Held = reserved && !busy, Available = t > nowLocal && !busy && !reserved });
        }
        return slots;
    }

    internal static int ValidateSlotForCommit(SqlConnection c, SqlTransaction tx, int doctorId, DateTime startUtc, DateTime endUtc, bool webOnly = false)
    {
        var start = ToLocal(startUtc); var end = ToLocal(endUtc); var day = start.Date;
        var spec = c.ExecuteScalar<int?>("SELECT SpecialtyId FROM dbo.Staff WITH(UPDLOCK,HOLDLOCK) WHERE Id=@doctorId AND StaffType=N'Doctor' AND Status=N'Active' AND (@webOnly=0 OR WebVisible=1) AND (LeaveDate IS NULL OR LeaveDate>=@day)",new {doctorId,webOnly,day},tx) ?? throw new NotFoundException();
        var schedule = c.QueryFirstOrDefault<(TimeSpan StartTime, TimeSpan EndTime, int SlotMinutes)>("SELECT StartTime,EndTime,SlotMinutes FROM dbo.DoctorSchedules WITH(UPDLOCK,HOLDLOCK) WHERE DoctorId=@doctorId AND DayOfWeek=@dow",new {doctorId,dow=(int)day.DayOfWeek},tx);
        if (startUtc<=DateTime.UtcNow || schedule.SlotMinutes<=0 || start.Hour==12 || start<day+schedule.StartTime || end>day+schedule.EndTime || end!=start.AddMinutes(schedule.SlotMinutes) || (start-(day+schedule.StartTime)).Ticks % TimeSpan.FromMinutes(schedule.SlotMinutes).Ticks != 0)
            throw new MedoraException("err.slotInvalid");
        if (c.ExecuteScalar<int>(@"SELECT (SELECT COUNT(*) FROM dbo.DoctorTimeOff WITH(HOLDLOCK) WHERE DoctorId=@doctorId AND @day BETWEEN StartDate AND EndDate)
+(SELECT COUNT(*) FROM dbo.Holidays WITH(HOLDLOCK) WHERE HolidayDate=@day)
+(SELECT COUNT(*) FROM dbo.LeaveRequests WITH(HOLDLOCK) WHERE StaffId=@doctorId AND Status=N'Approved' AND @day BETWEEN StartDate AND EndDate)",new {doctorId,day},tx)>0) throw new MedoraException("err.slotInvalid");
        return spec;
    }

    public int Book(UserContext ctx, int patientId, int doctorId, DateTime startLocal, string source = "Desktop", string notes = null)
    {
        Require(ctx, "appointments.create", "Appointment");
        if (ctx.RestrictedDoctorId is int restricted && restricted != doctorId) Deny(ctx,"appointment-doctor","Staff",doctorId);
        if (source is not ("Desktop" or "Phone")) source = "Desktop";
        if (notes is { Length: > 500 }) throw new ValidationException();
        var slot = AvailableSlots(doctorId, startLocal.Date).FirstOrDefault(s => s.StartLocal == startLocal);
        if (slot == null) throw new MedoraException("err.slotInvalid");
        if (!slot.Available) throw new MedoraException(slot.Held ? "err.slotHeld" : "err.slotTaken");
        var startUtc = ToUtc(slot.StartLocal); var endUtc = ToUtc(slot.EndLocal);
        try
        {
            return Db.Tx((c, tx) =>
            {
                var spec = ValidateSlotForCommit(c, tx, doctorId, startUtc, endUtc);
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Patients WHERE Id=@patientId AND IsActive=1", new { patientId }, tx) == 0) throw new NotFoundException();
                var clash = c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Appointments WITH (UPDLOCK, HOLDLOCK)
WHERE DoctorId=@doctorId AND StartAt<@endUtc AND EndAt>@startUtc AND Status IN (N'Scheduled',N'CheckedIn',N'InExam',N'Completed')", new { doctorId, startUtc, endUtc }, tx);
                if (clash > 0) throw new MedoraException("err.slotTaken");
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WITH (UPDLOCK,HOLDLOCK) WHERE DoctorId=@doctorId AND StartAt<@endUtc AND EndAt>@startUtc AND Status=N'AwaitingCall'", new { doctorId, startUtc, endUtc }, tx)>0) throw new MedoraException("err.slotHeld");
                var busy = c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Appointments WITH (UPDLOCK, HOLDLOCK)
WHERE PatientId=@patientId AND Status IN (N'Scheduled',N'CheckedIn',N'InExam') AND StartAt<@endUtc AND EndAt>@startUtc", new { patientId, startUtc, endUtc }, tx);
                if (busy > 0) throw new MedoraException("err.appt.patientBusy");
                var id = c.ExecuteScalar<int>(@"INSERT dbo.Appointments(PatientId,DoctorId,SpecialtyId,StartAt,EndAt,Source,Notes,CreatedBy) OUTPUT INSERTED.Id
VALUES(@patientId,@doctorId,@spec,@startUtc,@endUtc,@source,@notes,@by)", new { patientId, doctorId, spec, startUtc, endUtc, source, notes, by = ctx.UserId }, tx);
                Audit.Write(ctx, "BookAppointment", "Appointment", id, "Success", source, c, tx);
                return id;
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex))
        {
            throw new MedoraException("err.slotTaken");
        }
    }

    private dynamic LoadForChange(SqlConnection c, SqlTransaction tx, UserContext ctx, int id)
    {
        var a = c.QueryFirstOrDefault("SELECT Id, PatientId, DoctorId, StartAt, Status FROM dbo.Appointments WITH (UPDLOCK) WHERE Id=@id", new { id }, tx);
        if (a == null) throw new NotFoundException();
        if (!ctx.Has("appointments.edit")) { Audit.Write(ctx, "Denied:appointments.edit", "Appointment", id, "Denied", null, c, tx); throw new ForbiddenException("appointments.edit"); }
        if (ctx.RestrictedDoctorId is int ownDoctor && (int)a.DoctorId != ownDoctor) { Audit.Write(ctx, "Denied:appt-scope", "Appointment", id, "Denied", null, c, tx); throw new NotFoundException(); }
        return a;
    }

    public void Cancel(UserContext ctx, int id, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 300) throw new ValidationException("err.validation", "Reason");
        Db.Tx((c, tx) =>
        {
            var a = LoadForChange(c, tx, ctx, id);
            if ((string)a.Status != "Scheduled") throw new MedoraException("err.state", (string)a.Status);
            c.Execute("UPDATE dbo.Appointments SET Status=N'Cancelled', CancelReason=@reason, UpdatedAt=SYSUTCDATETIME() WHERE Id=@id", new { id, reason }, tx);
            Audit.Write(ctx, "CancelAppointment", "Appointment", id, "Success", null, c, tx);
        });
    }

    public int Reschedule(UserContext ctx, int id, DateTime newStartLocal, int? newDoctorId = null)
    {
        Require(ctx, "appointments.create", "Appointment");
        var original = Db.One<(int DoctorId, DateTime StartAt)>("SELECT DoctorId,StartAt FROM dbo.Appointments WHERE Id=@id", new { id });
        if (original.DoctorId == 0) throw new NotFoundException();
        var doctorId = newDoctorId ?? original.DoctorId;
        if (ctx.RestrictedDoctorId is int restricted && restricted != doctorId) Deny(ctx,"appointment-doctor","Staff",doctorId);
        if (doctorId == original.DoctorId && ToUtc(newStartLocal) == original.StartAt) throw new MedoraException("err.slotTaken");
        var slot = AvailableSlots(doctorId, newStartLocal.Date).FirstOrDefault(x => x.StartLocal == newStartLocal);
        if (slot == null) throw new MedoraException("err.slotInvalid");
        if (!slot.Available) throw new MedoraException(slot.Held ? "err.slotHeld" : "err.slotTaken");
        var startUtc = ToUtc(slot.StartLocal); var endUtc = ToUtc(slot.EndLocal);
        try
        {
            return Db.Tx((c, tx) =>
            {
                var a = LoadForChange(c, tx, ctx, id);
                if ((string)a.Status != "Scheduled") throw new MedoraException("err.state", (string)a.Status);
                var patientId = (int)a.PatientId;
                var spec = ValidateSlotForCommit(c, tx, doctorId, startUtc, endUtc);
                if (c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Appointments WITH (UPDLOCK,HOLDLOCK) WHERE Id<>@id AND DoctorId=@doctorId AND StartAt<@endUtc AND EndAt>@startUtc AND Status IN (N'Scheduled',N'CheckedIn',N'InExam',N'Completed')", new { id, doctorId, startUtc, endUtc }, tx)>0) throw new MedoraException("err.slotTaken");
                if (c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Appointments WITH (UPDLOCK,HOLDLOCK) WHERE Id<>@id AND PatientId=@patientId AND StartAt<@endUtc AND EndAt>@startUtc AND Status IN (N'Scheduled',N'CheckedIn',N'InExam')", new { id, patientId, startUtc, endUtc }, tx)>0) throw new MedoraException("err.appt.patientBusy");
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WITH (UPDLOCK,HOLDLOCK) WHERE DoctorId=@doctorId AND StartAt<@endUtc AND EndAt>@startUtc AND Status=N'AwaitingCall'", new { doctorId, startUtc, endUtc }, tx)>0) throw new MedoraException("err.slotHeld");
                c.Execute("UPDATE dbo.Appointments SET Status=N'Cancelled',CancelReason=N'Yeniden planlandı / Rescheduled',UpdatedAt=SYSUTCDATETIME() WHERE Id=@id", new { id }, tx);
                var newId = c.ExecuteScalar<int>(@"INSERT dbo.Appointments(PatientId,DoctorId,SpecialtyId,StartAt,EndAt,Source,Notes,CreatedBy,RescheduledFromId) OUTPUT INSERTED.Id SELECT @patientId,@doctorId,@spec,@startUtc,@endUtc,N'Desktop',Notes,@by,@id FROM dbo.Appointments WHERE Id=@id", new { patientId,doctorId,spec,startUtc,endUtc,by=ctx.UserId,id }, tx);
                Audit.Write(ctx,"RescheduleAppointment","Appointment",newId,"Success",$"Previous: {id}",c,tx);
                return newId;
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.slotTaken"); }
    }

    public DataTable List(UserContext ctx, DateTime fromLocal, DateTime toLocal, int? doctorId = null, int? specialtyId = null, string status = null, string search = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "appointments.view");
        if (ctx.RestrictedDoctorId is int ownDoctor) doctorId = ownDoctor; // hekim yalnız kendi takvimini görür
        return ListPaging.Read(Db, @"SELECT a.Id, a.StartAt, a.EndAt, a.Status, a.Source, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName,
 DATEDIFF(year,p.BirthDate,GETDATE())-CASE WHEN DATEADD(year,DATEDIFF(year,p.BirthDate,GETDATE()),p.BirthDate)>GETDATE() THEN 1 ELSE 0 END Age, d.Id DoctorId, COALESCE(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName DoctorName, sp.NameTr SpecTr, sp.NameEn SpecEn, q.DisplayCode Ticket, q.Status QueueStatus, a.Notes
FROM dbo.Appointments a JOIN dbo.Patients p ON p.Id=a.PatientId JOIN dbo.Staff d ON d.Id=a.DoctorId JOIN dbo.Specialties sp ON sp.Id=a.SpecialtyId
LEFT JOIN dbo.QueueTickets q ON q.AppointmentId=a.Id
WHERE a.StartAt>=@f AND a.StartAt<@t AND (@doctorId IS NULL OR a.DoctorId=@doctorId) AND (@specialtyId IS NULL OR a.SpecialtyId=@specialtyId)
  AND (@status IS NULL OR a.Status=@status) AND (@q IS NULL OR p.FirstName+N' '+p.LastName LIKE @like OR p.PatientNo LIKE @like)
ORDER BY a.StartAt", new { f = ToUtc(fromLocal), t = ToUtc(toLocal), doctorId, specialtyId, status, q = string.IsNullOrWhiteSpace(search) ? null : search, like = "%" + search + "%" }, pageRequest, "StartAt", "StartAt", true);
    }

    public DataTable PatientAppointments(UserContext ctx, int patientId)
    {
        Require(ctx, "appointments.view");
        if (ctx.IsPatient && ctx.PatientId != patientId) Deny(ctx, "patient-appointments", "Patient", patientId);
        return Db.Table(@"SELECT a.Id, a.StartAt, a.Status, a.Source, sp.NameTr SpecTr, sp.NameEn SpecEn, COALESCE(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName DoctorName, a.DoctorId, a.CancelReason
FROM dbo.Appointments a JOIN dbo.Staff d ON d.Id=a.DoctorId JOIN dbo.Specialties sp ON sp.Id=a.SpecialtyId WHERE a.PatientId=@patientId AND (@doctor IS NULL OR a.DoctorId=@doctor) ORDER BY a.StartAt DESC", new { patientId, doctor = ctx.RestrictedDoctorId });
    }

    // ---- Sıramatik ----
    public string CheckIn(UserContext ctx, int appointmentId)
    {
        Require(ctx, "queue.edit", "Appointment", appointmentId);
        return Db.Tx((c, tx) =>
        {
            var a = c.QueryFirstOrDefault("SELECT Id, SpecialtyId, StartAt, Status, DoctorId FROM dbo.Appointments WITH (UPDLOCK) WHERE Id=@appointmentId", new { appointmentId }, tx) ?? throw new NotFoundException();
            if ((string)a.Status != "Scheduled") throw new MedoraException("err.state", (string)a.Status);
            if (ctx.RestrictedDoctorId is int ownDoctor && (int)a.DoctorId != ownDoctor) throw new NotFoundException();
            var localDate = ToLocal((DateTime)a.StartAt).Date;
            if (localDate != ToLocal(DateTime.UtcNow).Date) throw new MedoraException("err.state", "Date");
            int spec = a.SpecialtyId;
            var next = (c.ExecuteScalar<int?>("SELECT MAX(TicketNo) FROM dbo.QueueTickets WITH (UPDLOCK, HOLDLOCK) WHERE QueueDate=@localDate AND SpecialtyId=@spec", new { localDate, spec }, tx) ?? 0) + 1;
            var code = c.ExecuteScalar<string>("SELECT LEFT(Code,3) FROM dbo.Specialties WHERE Id=@spec", new { spec }, tx) + "-" + next.ToString("D3");
            c.Execute("INSERT dbo.QueueTickets(AppointmentId,SpecialtyId,QueueDate,TicketNo,DisplayCode) VALUES(@appointmentId,@spec,@localDate,@next,@code)", new { appointmentId, spec, localDate, next, code }, tx);
            c.Execute("UPDATE dbo.Appointments SET Status=N'CheckedIn', UpdatedAt=SYSUTCDATETIME() WHERE Id=@appointmentId", new { appointmentId }, tx);
            Audit.Write(ctx, "CheckIn", "Appointment", appointmentId, "Success", code, c, tx);
            return code;
        });
    }

    public DataTable Queue(UserContext ctx, int? specialtyId, DateTime dateLocal, int? doctorId = null, DateTime? endLocal = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "queue.view");
        if (ctx.RestrictedDoctorId is int ownDoctor) doctorId = ownDoctor;
        return ListPaging.Read(Db, @"SELECT q.Id, q.DisplayCode, q.Status, q.CalledCount, q.CalledAt, a.Id AppointmentId, a.StartAt, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName,
 COALESCE(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName DoctorName, sp.NameTr SpecTr, sp.NameEn SpecEn, ds.Room
FROM dbo.QueueTickets q JOIN dbo.Appointments a ON a.Id=q.AppointmentId JOIN dbo.Patients p ON p.Id=a.PatientId JOIN dbo.Staff d ON d.Id=a.DoctorId
JOIN dbo.Specialties sp ON sp.Id=q.SpecialtyId LEFT JOIN dbo.DoctorSchedules ds ON ds.DoctorId=d.Id AND ds.DayOfWeek=((DATEDIFF(day,'19000107',q.QueueDate)%7+7)%7)
WHERE q.QueueDate>=@d AND q.QueueDate<=@end AND (@specialtyId IS NULL OR q.SpecialtyId=@specialtyId) AND (@doctorId IS NULL OR a.DoctorId=@doctorId)
ORDER BY CASE q.Status WHEN N'Called' THEN 0 WHEN N'InExam' THEN 1 WHEN N'Waiting' THEN 2 WHEN N'OnHold' THEN 3 ELSE 4 END, q.TicketNo", new { specialtyId, d = dateLocal.Date, end = (endLocal ?? dateLocal).Date, doctorId }, pageRequest, "StartAt", "StartAt", true);
    }

    /// <summary>Bekleme salonu ekranı: kişisel veri içermez (yalnız sıra kodu, oda, durum).</summary>
    public DataTable WaitingRoomBoard(int specialtyId, DateTime dateLocal) => Db.Table(@"SELECT TOP 12 q.DisplayCode, q.Status, ds.Room
FROM dbo.QueueTickets q JOIN dbo.Appointments a ON a.Id=q.AppointmentId LEFT JOIN dbo.DoctorSchedules ds ON ds.DoctorId=a.DoctorId AND ds.DayOfWeek=((DATEDIFF(day,'19000107',q.QueueDate)%7+7)%7)
WHERE q.QueueDate=@d AND q.SpecialtyId=@specialtyId AND q.Status IN (N'Called',N'Waiting',N'InExam')
ORDER BY CASE q.Status WHEN N'Called' THEN 0 WHEN N'InExam' THEN 1 ELSE 2 END, q.TicketNo", new { specialtyId, d = dateLocal.Date });

    public void QueueAction(UserContext ctx, int ticketId, string action)
    {
        Require(ctx, "queue.edit", "QueueTicket", ticketId);
        if (ctx.IsDoctorAssistant && action is not ("call" or "hold" or "noshow")) throw new ForbiddenException("queue.edit");
        var (from, to, appt) = action switch
        {
            "call" => (new[] { "Waiting", "OnHold", "Called" }, "Called", (string)null),
            "hold" => (new[] { "Waiting", "Called" }, "OnHold", null),
            "start" => (new[] { "Called", "Waiting" }, "InExam", "InExam"),
            "done" => (new[] { "InExam" }, "Done", "Completed"),
            "noshow" => (new[] { "Waiting", "Called", "OnHold" }, "NoShow", "NoShow"),
            _ => throw new ValidationException()
        };
        Db.Tx((c, tx) =>
        {
            var t = c.QueryFirstOrDefault("SELECT q.Id, q.Status, q.AppointmentId, a.DoctorId FROM dbo.QueueTickets q WITH (UPDLOCK) JOIN dbo.Appointments a ON a.Id=q.AppointmentId WHERE q.Id=@ticketId", new { ticketId }, tx) ?? throw new NotFoundException();
            if (ctx.RestrictedDoctorId is int ownDoctor && (int)t.DoctorId != ownDoctor) throw new NotFoundException();
            if (!from.Contains((string)t.Status)) throw new MedoraException("err.state", (string)t.Status);
            if (action == "done" && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Examinations WHERE AppointmentId=@id AND Status=N'Signed'", new { id = (int)t.AppointmentId }, tx) == 0) throw new MedoraException("err.state", "InExam");
            c.Execute("UPDATE dbo.QueueTickets SET Status=@to, CalledAt=CASE WHEN @to=N'Called' THEN SYSUTCDATETIME() ELSE CalledAt END, CalledCount=CalledCount+CASE WHEN @to=N'Called' THEN 1 ELSE 0 END WHERE Id=@ticketId", new { to, ticketId }, tx);
            if (appt != null) c.Execute("UPDATE dbo.Appointments SET Status=@appt, UpdatedAt=SYSUTCDATETIME() WHERE Id=@id", new { appt, id = (int)t.AppointmentId }, tx);
            Audit.Write(ctx, "Queue:" + action, "QueueTicket", ticketId, "Success", null, c, tx);
        });
    }

    /// <summary>Otomatik randevu hatırlatması: önümüzdeki 24 saatte planlı randevusu olan her hekime günde bir yerel bildirim
    /// (randevu sayısı ve ilk randevu saati). E-posta/SMS gönderilmez. Tekrar çalıştırmak çift bildirim üretmez.</summary>
    public int GenerateReminders()
    {
        var off = (int)Tz.GetUtcOffset(DateTime.UtcNow).TotalMinutes;
        var day = ToLocal(DateTime.UtcNow).ToString("yyyyMMdd");
        return Db.Exec(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,BodyTr,BodyEn,RefType,RefId,DedupKey)
SELECT u.Id, N'Reminder', N'Yaklaşan randevular', N'Upcoming appointments',
  CONCAT(x.Cnt, N' planlı randevunuz var; ilki ', FORMAT(DATEADD(minute,@off,x.FirstAt), 'dd.MM.yyyy HH:mm'), N'.'),
  CONCAT(N'You have ', x.Cnt, N' scheduled appointments; the first at ', FORMAT(DATEADD(minute,@off,x.FirstAt), 'dd.MM.yyyy HH:mm'), N'.'),
  N'Staff', x.DoctorId, CONCAT(N'appt-day:', x.DoctorId, N':', @day)
FROM (SELECT DoctorId, COUNT(*) Cnt, MIN(StartAt) FirstAt FROM dbo.Appointments
      WHERE Status=N'Scheduled' AND StartAt BETWEEN SYSUTCDATETIME() AND DATEADD(hour,24,SYSUTCDATETIME()) GROUP BY DoctorId) x
JOIN dbo.Users u ON u.StaffId=x.DoctorId AND u.IsActive=1
WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications n WHERE n.UserId=u.Id AND n.DedupKey=CONCAT(N'appt-day:', x.DoctorId, N':', @day))", new { off, day });
    }

    // ---- Hekim takvimi yönetimi ----
    /// <summary>Çalışma takvimi yönetimi: aktif hekimler ve tanımlı çalışma günü sayısı (takvim düzenleme yetkisi gerekir).</summary>
    public DataTable ScheduleDoctors(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "appointments.edit");
        return ListPaging.Read(Db, @"SELECT s.Id, ISNULL(s.AcademicTitle+N' ',N'')+s.FirstName+N' '+s.LastName DoctorName, sp.NameTr SpecTr, sp.NameEn SpecEn,
 (SELECT COUNT(*) FROM dbo.DoctorSchedules d WHERE d.DoctorId=s.Id) WorkDays FROM dbo.Staff s JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId WHERE s.StaffType=N'Doctor' AND s.Status=N'Active' ORDER BY sp.SortOrder, s.LastName", null, pageRequest, "", "SpecTr, DoctorName", false);
    }

    public DataTable Schedule(UserContext ctx, int doctorId)
    {
        Require(ctx, "appointments.view");
        return Db.Table("SELECT Id, DayOfWeek, StartTime, EndTime, SlotMinutes, Room FROM dbo.DoctorSchedules WHERE DoctorId=@doctorId ORDER BY DayOfWeek", new { doctorId });
    }

    public void SetSchedule(UserContext ctx, int doctorId, int dayOfWeek, TimeSpan? start, TimeSpan? end, int slotMinutes, string room)
    {
        Require(ctx, "appointments.edit", "Staff", doctorId);
        if (dayOfWeek is < 0 or > 6 || slotMinutes is < 5 or > 120 || (start.HasValue && (!end.HasValue || end <= start))) throw new ValidationException();
        Db.Tx((c, tx) =>
        {
            c.Execute("DELETE dbo.DoctorSchedules WHERE DoctorId=@doctorId AND DayOfWeek=@dayOfWeek", new { doctorId, dayOfWeek }, tx);
            if (start.HasValue) c.Execute("INSERT dbo.DoctorSchedules(DoctorId,DayOfWeek,StartTime,EndTime,SlotMinutes,Room) VALUES(@doctorId,@dayOfWeek,@start,@end,@slotMinutes,@room)", new { doctorId, dayOfWeek, start, end, slotMinutes, room }, tx);
            Audit.Write(ctx, "SetSchedule", "Staff", doctorId, "Success", $"day {dayOfWeek}", c, tx);
        });
    }

    public int AddTimeOff(UserContext ctx, int doctorId, DateTime start, DateTime end, string reason)
    {
        Require(ctx, "appointments.edit", "Staff", doctorId);
        if (end < start) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.DoctorTimeOff(DoctorId,StartDate,EndDate,Reason) OUTPUT INSERTED.Id VALUES(@doctorId,@s,@e,@reason)", new { doctorId, s = start.Date, e = end.Date, reason });
        Audit.Write(ctx, "AddTimeOff", "Staff", doctorId);
        return id;
    }
}

public sealed class NotificationService
{
    private readonly Db _db;
    public NotificationService(Db db) { _db = db; }
    public int UnreadCount(UserContext ctx) => _db.Scalar<int>("SELECT COUNT(*) FROM dbo.Notifications WHERE UserId=@UserId AND ReadAt IS NULL", new { ctx.UserId });
    public DataTable List(UserContext ctx, int top = 30) => _db.Table("SELECT TOP (@top) Id, Kind, TitleTr, TitleEn, BodyTr, BodyEn, RefType, RefId, CreatedAt, ReadAt FROM dbo.Notifications WHERE UserId=@UserId ORDER BY CASE WHEN ReadAt IS NULL THEN 0 ELSE 1 END, CreatedAt DESC", new { ctx.UserId, top });
    public void MarkRead(UserContext ctx, long? id = null) => _db.Exec("UPDATE dbo.Notifications SET ReadAt=SYSUTCDATETIME() WHERE UserId=@UserId AND ReadAt IS NULL AND (@id IS NULL OR Id=@id)", new { ctx.UserId, id });
    public void Send(int userId, string kind, string titleTr, string titleEn, string bodyTr, string bodyEn, string refType = null, int? refId = null, string dedup = null) =>
        _db.Exec(@"IF @dedup IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.Notifications WHERE UserId=@userId AND DedupKey=@dedup)
INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,BodyTr,BodyEn,RefType,RefId,DedupKey) VALUES(@userId,@kind,@titleTr,@titleEn,@bodyTr,@bodyEn,@refType,@refId,@dedup)",
            new { userId, kind, titleTr, titleEn, bodyTr, bodyEn, refType, refId, dedup });
}
