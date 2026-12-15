using System.Data;
using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

/// <summary>
/// Web sitesinden gelen talepler (girişsiz):
/// 1) Randevu talebi: ziyaretçi bölüm, hekim ve boş saati seçip ad-soyad ve telefon bırakır; saat "Arama bekliyor" olarak tutulur.
///    Kayıt/sekreterlik hastayı arar, bilgilerini alır ve onaylar; onayla randevu kesinleşir ve saat dolu görünür.
/// 2) İletişim mesajı ve "Sizi arayalım" talebi: seçilen konuya göre ilgili birime düşer ve o birimin personeline bildirim gider.
/// Web tarafında hiçbir kişisel kayıt geri gösterilmez; yalnız "talebiniz alındı" bilgisi verilir.
/// </summary>
public sealed class WebRequestService : ServiceBase
{
    private readonly AppointmentService _appointments;
    private readonly PatientService _patients;
    public WebRequestService(Db db, AuditService audit, AppointmentService appointments, PatientService patients) : base(db, audit)
    {
        _appointments = appointments; _patients = patients;
    }

    /// <summary>Konu (birim) → bu birimin mesajlarını gören yetki.</summary>
    public static readonly IReadOnlyDictionary<string, string> DepartmentPermission = new Dictionary<string, string>
    {
        ["General"] = "support.view",
        ["Appointments"] = "appointments.create",
        ["PatientServices"] = "complaints.view",
        ["Billing"] = "finance.view",
        ["Medical"] = "management.view",
        ["HumanResources"] = "hr.view",
    };
    public static readonly string[] Departments = DepartmentPermission.Keys.ToArray();
    public static readonly string[] PreferredTimes = { "Any", "Morning", "Noon", "Evening" };

    /// <summary>Kullanıcının mesajlarını gördüğü birimler (support.view tümünü görür).</summary>
    public static string[] DepartmentsOf(UserContext ctx) =>
        ctx == null ? Array.Empty<string>() : ctx.Has("support.view") ? Departments : DepartmentPermission.Where(kv => ctx.Has(kv.Value)).Select(kv => kv.Key).ToArray();

    // ---------------- Randevu talebi ----------------

    public static string NormalizePhone(string phone)
    {
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.StartsWith("90") && digits.Length == 12) digits = "0" + digits[2..];
        if (digits.Length == 10 && digits[0] == '5') digits = "0" + digits;
        return digits.Length == 11 && digits[0] == '0' ? $"{digits[..4]} {digits[4..7]} {digits[7..9]} {digits[9..]}" : null;
    }

    private static string CleanName(string name)
    {
        name = string.Join(' ', (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name.Length is >= 3 and <= 120 && name.Contains(' ') && name.All(ch => char.IsLetter(ch) || ch is ' ' or '-' or '\'' or '.') ? name : null;
    }

    /// <summary>Ziyaretçi talebi. Saat geçerli ve boş olmalı; aynı telefon için en çok 3 bekleyen talep; aynı IP'den 10 dakikada en çok 5 talep.</summary>
    public int RequestAppointment(int doctorId, DateTime startLocal, string fullName, string phone, string note, string ip)
    {
        var name = CleanName(fullName);
        var tel = NormalizePhone(phone);
        if (name == null || tel == null || note is { Length: > 500 }) throw new ValidationException("err.validation", name == null ? "FullName" : "Phone");
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WHERE IpAddress=@ip AND RequestedAt > DATEADD(minute,-10,SYSUTCDATETIME())", new { ip }) >= 5) throw new MedoraException("err.tooMany");
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WHERE Phone=@tel AND Status=N'AwaitingCall' AND StartAt>SYSUTCDATETIME()", new { tel }) >= 3) throw new MedoraException("err.tooMany");
        var slot = _appointments.AvailableSlots(doctorId, startLocal.Date).FirstOrDefault(s => s.StartLocal == startLocal);
        if (slot == null) throw new MedoraException("err.slotInvalid");
        if (!slot.Available) throw new MedoraException("err.slotTaken");
        var startUtc = AppointmentService.ToUtc(slot.StartLocal); var endUtc = AppointmentService.ToUtc(slot.EndLocal);
        try
        {
            return Db.Tx((c, tx) =>
            {
                var spec = AppointmentService.ValidateSlotForCommit(c,tx,doctorId,startUtc,endUtc,true);
                if (c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Appointments WITH (UPDLOCK, HOLDLOCK) WHERE DoctorId=@doctorId AND StartAt<@endUtc AND EndAt>@startUtc AND Status IN (N'Scheduled',N'CheckedIn',N'InExam',N'Completed')", new { doctorId, startUtc, endUtc }, tx) > 0)
                    throw new MedoraException("err.slotTaken");
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WITH (UPDLOCK,HOLDLOCK) WHERE DoctorId=@doctorId AND StartAt<@endUtc AND EndAt>@startUtc AND Status=N'AwaitingCall'", new { doctorId, startUtc, endUtc }, tx)>0) throw new MedoraException("err.slotHeld");
                var id = c.ExecuteScalar<int>(@"INSERT dbo.AppointmentRequests(DoctorId,SpecialtyId,StartAt,EndAt,FullName,Phone,Note,IpAddress) OUTPUT INSERTED.Id
VALUES(@doctorId,@spec,@startUtc,@endUtc,@name,@tel,@note,@ip)", new { doctorId, spec, startUtc, endUtc, name, tel, note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), ip }, tx);
                NotifyPermission(c, tx, "appointments.create", "WebRequest", "Yeni web randevu talebi", "New web appointment request",
                    $"{name} · {slot.StartLocal:dd.MM.yyyy HH:mm} · arama bekliyor", $"{name} · {slot.StartLocal:dd.MM.yyyy HH:mm} · awaiting call", "AppointmentRequest", id);
                c.Execute("INSERT dbo.AuditLog(UserId,Username,Action,EntityType,EntityId,Result,Detail,Client,IpAddress) VALUES(NULL,N'web',N'WebAppointmentRequest',N'AppointmentRequest',@id,N'Success',@d,N'Web',@ip)",
                    new { id = id.ToString(), d = $"doctor={doctorId}", ip }, tx);
                return id;
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.slotTaken"); }
    }

    public DataTable AppointmentRequests(UserContext ctx, string status, DateTime fromUtc, DateTime toUtc, ListPageRequest pageRequest = null)
    {
        Require(ctx, "appointments.view");
        return ListPaging.Read(Db, @"SELECT r.Id, r.RequestedAt, r.Status, r.FullName, r.Phone, r.StartAt AppointmentAt, sp.NameTr SpecTr, sp.NameEn SpecEn,
 COALESCE(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName DoctorName, r.CallAttempts, r.LastCallAt, r.Note, r.HandlingNote,
 p.PatientNo, r.PatientId, r.AppointmentId, r.DoctorId, u.Username HandledByName, r.RowVer
FROM dbo.AppointmentRequests r JOIN dbo.Staff d ON d.Id=r.DoctorId JOIN dbo.Specialties sp ON sp.Id=r.SpecialtyId
LEFT JOIN dbo.Patients p ON p.Id=r.PatientId LEFT JOIN dbo.Users u ON u.Id=r.HandledBy
WHERE (@doctor IS NULL OR r.DoctorId=@doctor) AND (@status IS NULL OR r.Status=@status) AND (r.Status=N'AwaitingCall' OR r.RequestedAt>=@fromUtc AND r.RequestedAt<@toUtc)
ORDER BY CASE r.Status WHEN N'AwaitingCall' THEN 0 ELSE 1 END, r.StartAt", new { status, fromUtc, toUtc, doctor = ctx.RestrictedDoctorId }, pageRequest, "RequestedAt", "AppointmentAt", true);
    }

    public int PendingAppointmentRequests(UserContext ctx) => ctx.Has("appointments.view") ? Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WHERE Status=N'AwaitingCall' AND (@doctor IS NULL OR DoctorId=@doctor)", new { doctor = ctx.RestrictedDoctorId }) : 0;

    /// <summary>Arandı ama ulaşılamadı: deneme sayısı artar, talep beklemede kalır.</summary>
    public void LogCallAttempt(UserContext ctx, int requestId, string note)
    {
        Require(ctx, "appointments.create", "AppointmentRequest", requestId);
        if (note is { Length: > 300 }) throw new ValidationException("err.validation", "Note");
        if (Db.Exec("UPDATE dbo.AppointmentRequests SET CallAttempts=CallAttempts+1, LastCallAt=SYSUTCDATETIME(), HandlingNote=ISNULL(@note,HandlingNote), HandledBy=@UserId WHERE Id=@requestId AND Status=N'AwaitingCall' AND (@doctor IS NULL OR DoctorId=@doctor)",
            new { requestId, doctor=ctx.RestrictedDoctorId, note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), ctx.UserId }) == 0) throw new MedoraException("err.state", "Closed");
        Audit.Write(ctx, "CallAttempt", "AppointmentRequest", requestId);
    }

    /// <summary>Hasta arandı ve bilgileri alındı: kayıtlı hasta seçilir ya da yeni hasta dosyası açılır, ardından randevu kesinleşir.
    /// Talep ve randevu tek transaction'da işlenir; saat bu anda başka bir randevuya verilemez.</summary>
    public int Confirm(UserContext ctx, int requestId, int? patientId, PatientInput newPatient, string note)
    {
        Require(ctx, "appointments.create", "AppointmentRequest", requestId);
        if (patientId == null)
        {
            if (newPatient == null) throw new ValidationException("err.validation", "PatientId");
            Require(ctx, "patients.create", "Patient");
        }
        var r = Db.One<(int DoctorId, int SpecialtyId, DateTime StartAt, DateTime EndAt, string Status, string Phone)>(
            "SELECT DoctorId, SpecialtyId, StartAt, EndAt, Status, Phone FROM dbo.AppointmentRequests WHERE Id=@requestId", new { requestId });
        if (r.Status == null || (ctx.RestrictedDoctorId is int restricted && restricted != r.DoctorId)) throw new NotFoundException();
        if (r.Status != "AwaitingCall") throw new MedoraException("err.state", r.Status);
        if (r.StartAt <= DateTime.UtcNow) throw new MedoraException("err.appt.past");
        // New patient creation belongs to the same transaction as confirmation.
        try
        {
            return Db.Tx((c, tx) =>
            {
                var spec = AppointmentService.ValidateSlotForCommit(c,tx,r.DoctorId,r.StartAt,r.EndAt,true);
                if (spec != r.SpecialtyId) throw new MedoraException("err.slotInvalid");
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WITH(UPDLOCK,HOLDLOCK) WHERE Id=@requestId AND Status=N'AwaitingCall' AND DoctorId=@DoctorId AND StartAt=@StartAt AND EndAt=@EndAt",new {requestId,r.DoctorId,r.StartAt,r.EndAt},tx)!=1) throw new ConcurrencyException();
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WITH(UPDLOCK,HOLDLOCK) WHERE Id<>@requestId AND DoctorId=@DoctorId AND StartAt<@EndAt AND EndAt>@StartAt AND Status=N'AwaitingCall'",new {requestId,r.DoctorId,r.StartAt,r.EndAt},tx)>0) throw new MedoraException("err.slotHeld");
                var resolvedPatientId = patientId ?? _patients.RegisterCore(c,tx,ctx,newPatient);
                var n = c.Execute("UPDATE dbo.AppointmentRequests SET Status=N'Confirmed', PatientId=@patientId, HandledBy=@UserId, HandledAt=SYSUTCDATETIME(), HandlingNote=ISNULL(@note,HandlingNote) WHERE Id=@requestId AND Status=N'AwaitingCall'",
                    new { requestId, patientId=resolvedPatientId, ctx.UserId, note = string.IsNullOrWhiteSpace(note) ? null : note.Trim() }, tx);
                if (n == 0) throw new ConcurrencyException();
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Patients WHERE Id=@patientId AND IsActive=1", new { patientId=resolvedPatientId }, tx) == 0) throw new NotFoundException();
                if (c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Appointments WITH (UPDLOCK, HOLDLOCK) WHERE DoctorId=@DoctorId AND StartAt<@EndAt AND EndAt>@StartAt AND Status IN (N'Scheduled',N'CheckedIn',N'InExam',N'Completed')", new { r.DoctorId, r.StartAt, r.EndAt }, tx) > 0)
                    throw new MedoraException("err.slotTaken");
                if (c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Appointments WITH (UPDLOCK, HOLDLOCK) WHERE PatientId=@patientId AND Status IN (N'Scheduled',N'CheckedIn',N'InExam') AND StartAt<@EndAt AND EndAt>@StartAt", new { patientId=resolvedPatientId, r.StartAt, r.EndAt }, tx) > 0)
                    throw new MedoraException("err.appt.patientBusy");
                var apptId = c.ExecuteScalar<int>(@"INSERT dbo.Appointments(PatientId,DoctorId,SpecialtyId,StartAt,EndAt,Source,Notes,CreatedBy) OUTPUT INSERTED.Id
VALUES(@patientId,@DoctorId,@SpecialtyId,@StartAt,@EndAt,N'Web',@notes,@UserId)", new { patientId=resolvedPatientId, r.DoctorId, r.SpecialtyId, r.StartAt, r.EndAt, notes = "Web randevu talebi #" + requestId, ctx.UserId }, tx);
                c.Execute("UPDATE dbo.AppointmentRequests SET AppointmentId=@apptId WHERE Id=@requestId", new { apptId, requestId }, tx);
                var local = AppointmentService.ToLocal(r.StartAt);
                c.Execute(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,BodyTr,BodyEn,RefType,RefId)
SELECT u.Id, N'Appointment', N'Yeni randevu (web talebi)', N'New appointment (web request)', @tr, @en, N'Appointment', @apptId FROM dbo.Users u WHERE u.StaffId=@DoctorId AND u.IsActive=1",
                    new { r.DoctorId, apptId, tr = $"{local:dd.MM.yyyy HH:mm} randevusu onaylandı.", en = $"Appointment at {local:dd.MM.yyyy HH:mm} confirmed." }, tx);
                Audit.Write(ctx, "ConfirmWebRequest", "AppointmentRequest", requestId, "Success", "appt=" + apptId, c, tx);
                return apptId;
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.slotTaken"); }
    }

    /// <summary>Talep kapatılır (hasta vazgeçti, ulaşılamadı vb.); saat yeniden boş görünür.</summary>
    public void Reject(UserContext ctx, int requestId, string reason)
    {
        Require(ctx, "appointments.edit", "AppointmentRequest", requestId);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 300) throw new ValidationException("err.validation", "Reason");
        if (Db.Exec("UPDATE dbo.AppointmentRequests SET Status=N'Rejected', HandledBy=@UserId, HandledAt=SYSUTCDATETIME(), HandlingNote=@reason WHERE Id=@requestId AND Status=N'AwaitingCall' AND (@doctor IS NULL OR DoctorId=@doctor)",
            new { requestId, doctor=ctx.RestrictedDoctorId, ctx.UserId, reason = reason.Trim() }) == 0) throw new MedoraException("err.state", "Closed");
        Audit.Write(ctx, "RejectWebRequest", "AppointmentRequest", requestId);
    }

    /// <summary>Hasta kabulün eşleştirme yapabilmesi için aynı telefonla kayıtlı hastalar.</summary>
    public DataTable PatientsByPhone(UserContext ctx, int requestId)
    {
        Require(ctx, "patients.view");
        var phone = Db.Scalar<string>("SELECT Phone FROM dbo.AppointmentRequests WHERE Id=@requestId AND (@doctor IS NULL OR DoctorId=@doctor)", new { requestId, doctor=ctx.RestrictedDoctorId }) ?? throw new NotFoundException();
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return Db.Table(@"SELECT TOP 10 Id, PatientNo, FirstName+N' '+LastName PatientName, BirthDate, Phone FROM dbo.Patients
WHERE IsActive=1 AND REPLACE(REPLACE(REPLACE(ISNULL(Phone,N''),N' ',N''),N'(',N''),N')',N'') LIKE @p ORDER BY LastName", new { p = "%" + digits[^10..] });
    }

    // ---------------- İletişim ve "Sizi arayalım" ----------------

    public int SubmitContact(string name, string email, string phone, string department, string subject, string message, string ip)
    {
        email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        var tel = string.IsNullOrWhiteSpace(phone) ? null : NormalizePhone(phone);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length is < 3 or > 100 || (email != null && !UsernamePolicy.IsValidEmail(email)) || (email == null && tel == null)
            || (!string.IsNullOrWhiteSpace(phone) && tel == null) || !DepartmentPermission.ContainsKey(department ?? "")
            || string.IsNullOrWhiteSpace(subject) || subject.Length > 150 || string.IsNullOrWhiteSpace(message) || message.Length > 2000)
            throw new ValidationException("err.validation", "Name", "Email", "Phone", "Subject", "Message");
        return Insert("Contact", name.Trim(), email, tel, department, subject.Trim(), message.Trim(), null, ip);
    }

    public int RequestCallback(string name, string phone, string department, string preferredTime, string note, string ip)
    {
        var n = CleanName(name);
        var tel = NormalizePhone(phone);
        if (n == null || tel == null || !DepartmentPermission.ContainsKey(department ?? "") || !PreferredTimes.Contains(preferredTime ?? "") || note is { Length: > 1000 })
            throw new ValidationException("err.validation", n == null ? "FullName" : "Phone");
        var subject = "Geri arama talebi";
        return Insert("Callback", n, null, tel, department, subject, string.IsNullOrWhiteSpace(note) ? "—" : note.Trim(), preferredTime, ip);
    }

    private int Insert(string kind, string name, string email, string phone, string department, string subject, string message, string preferred, string ip)
    {
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.ContactMessages WHERE IpAddress=@ip AND ReceivedAt > DATEADD(minute,-10,SYSUTCDATETIME())", new { ip }) >= 5) throw new MedoraException("err.tooMany");
        return Db.Tx((c, tx) =>
        {
            var id = c.ExecuteScalar<int>(@"INSERT dbo.ContactMessages(Kind,Department,Name,Email,Phone,Subject,Message,PreferredTime,IpAddress) OUTPUT INSERTED.Id
VALUES(@kind,@department,@name,@email,@phone,@subject,@message,@preferred,@ip)", new { kind, department, name, email, phone, subject, message, preferred, ip }, tx);
            var perm = DepartmentPermission[department];
            var (tr, en) = kind == "Callback" ? ("Sizi arayalım talebi", "Callback request") : ("Yeni web mesajı", "New web message");
            NotifyPermission(c, tx, perm, "WebMessage", tr, en, $"{name} · {subject}", $"{name} · {subject}", "ContactMessage", id);
            if (perm != "support.view") NotifyPermission(c, tx, "support.view", "WebMessage", tr, en, $"{name} · {subject}", $"{name} · {subject}", "ContactMessage", id);
            return id;
        });
    }

    /// <summary>Gelen kutusu: kullanıcının birimlerine düşen mesaj ve geri arama talepleri.</summary>
    public DataTable Inbox(UserContext ctx, string kind = null, string status = null, string search = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "dashboard.view", "ContactMessage");
        var deps = DepartmentsOf(ctx);
        if (deps.Length == 0) { Audit.Write(ctx, "Denied:webinbox", "ContactMessage", null, "Denied"); throw new ForbiddenException("support.view"); }
        return ListPaging.Read(Db, @"SELECT TOP 500 m.Id, m.ReceivedAt, m.Kind, m.Department, m.Status, m.Name, m.Phone, m.Email, m.PreferredTime, m.Subject, m.Message, m.StaffNote, m.HandledAt, u.Username HandledByName
FROM dbo.ContactMessages m LEFT JOIN dbo.Users u ON u.Id=m.HandledBy
WHERE m.Department IN @deps AND (@kind IS NULL OR m.Kind=@kind) AND (@status IS NULL OR m.Status=@status)
  AND (@q IS NULL OR m.Name LIKE @like OR m.Phone LIKE @like OR m.Subject LIKE @like OR m.Message LIKE @like)
ORDER BY CASE m.Status WHEN N'New' THEN 0 WHEN N'Read' THEN 1 ELSE 2 END, m.ReceivedAt DESC",
            new { deps, kind, status, q = string.IsNullOrWhiteSpace(search) ? null : search, like = "%" + search + "%" }, pageRequest, "ReceivedAt", "ReceivedAt DESC", true);
    }

    public int InboxNewCount(UserContext ctx)
    {
        var deps = ctx.Has("dashboard.view") ? DepartmentsOf(ctx) : Array.Empty<string>();
        return deps.Length == 0 ? 0 : Db.Scalar<int>("SELECT COUNT(*) FROM dbo.ContactMessages WHERE Status=N'New' AND Department IN @deps", new { deps });
    }

    private void EnsureDepartment(UserContext ctx, int id)
    {
        Require(ctx, "dashboard.view", "ContactMessage");
        var dep = Db.Scalar<string>("SELECT Department FROM dbo.ContactMessages WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        if (!DepartmentsOf(ctx).Contains(dep)) Deny(ctx, "webinbox", "ContactMessage", id);
    }

    /// <summary>Durum: Okundu, Yanıtlandı (geri aramada "Arandı"), Arşiv. Not personel içindir.</summary>
    public void SetStatus(UserContext ctx, int id, string status, string note)
    {
        EnsureDepartment(ctx, id);
        if (status is not ("Read" or "Answered" or "Archived") || note is { Length: > 500 }) throw new ValidationException("err.validation", "Status");
        Db.Exec("UPDATE dbo.ContactMessages SET Status=@status, HandledBy=@UserId, HandledAt=SYSUTCDATETIME(), StaffNote=ISNULL(@note,StaffNote) WHERE Id=@id",
            new { id, status, ctx.UserId, note = string.IsNullOrWhiteSpace(note) ? null : note.Trim() });
        Audit.Write(ctx, "ContactStatus", "ContactMessage", id, "Success", status);
    }

    /// <summary>Mesajı başka bir birime yönlendirir (ör. genel kutudan muhasebeye).</summary>
    public void Forward(UserContext ctx, int id, string department)
    {
        EnsureDepartment(ctx, id);
        if (!DepartmentPermission.ContainsKey(department ?? "")) throw new ValidationException("err.validation", "Department");
        Db.Tx((c, tx) =>
        {
            c.Execute("UPDATE dbo.ContactMessages SET Department=@department, Status=N'New' WHERE Id=@id", new { id, department }, tx);
            var name = c.ExecuteScalar<string>("SELECT Name+N' · '+Subject FROM dbo.ContactMessages WHERE Id=@id", new { id }, tx);
            NotifyPermission(c, tx, DepartmentPermission[department], "WebMessage", "Birime yönlendirilen web mesajı", "Web message forwarded to your unit", name, name, "ContactMessage", id);
            Audit.Write(ctx, "ForwardContact", "ContactMessage", id, "Success", department, c, tx);
        });
    }

    /// <summary>Bir yetkiye sahip tüm etkin personele (rol, grup veya geçerli geçici yetki ile) yerel bildirim.</summary>
    internal static void NotifyPermission(SqlConnection c, SqlTransaction tx, string permission, string kind, string titleTr, string titleEn, string bodyTr, string bodyEn, string refType, int refId)
    {
        c.Execute(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,BodyTr,BodyEn,RefType,RefId)
SELECT u.Id, @kind, @titleTr, @titleEn, @bodyTr, @bodyEn, @refType, @refId FROM dbo.Users u
WHERE u.IsActive=1 AND u.UserType=N'Staff' AND (u.IsSuperAdmin=1
   OR EXISTS (SELECT 1 FROM dbo.RolePermissions rp WHERE rp.RoleId=u.RoleId AND rp.PermissionCode=@permission)
   OR EXISTS (SELECT 1 FROM dbo.GroupPermissions gp JOIN dbo.GroupMembers gm ON gm.GroupId=gp.GroupId JOIN dbo.SecurityGroups g ON g.Id=gp.GroupId AND g.IsActive=1 WHERE gm.UserId=u.Id AND gp.PermissionCode=@permission)
   OR EXISTS (SELECT 1 FROM dbo.TemporaryGrants tg WHERE tg.UserId=u.Id AND tg.PermissionCode=@permission AND tg.RevokedAt IS NULL AND tg.StartsAt<=SYSUTCDATETIME() AND tg.EndsAt>SYSUTCDATETIME()))",
            new { permission, kind, titleTr, titleEn, bodyTr = Cut(bodyTr), bodyEn = Cut(bodyEn), refType, refId }, tx);
    }

    private static string Cut(string s) => s is { Length: > 400 } ? s[..400] : s;
}
