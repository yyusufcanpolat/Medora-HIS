using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

/// <summary>
/// İnsan kaynakları: personel kartı, belgeler, izin (çakışma ve yıllık bakiye), vardiya, işe giriş/çıkış.
/// İşe giriş kaydı BT birimine otomatik hesap/donanım talebi açar; işten çıkışta hesap kapatma talebi açılır.
/// </summary>
public sealed class HrService : ServiceBase
{
    private readonly FileStore _files;
    public HrService(Db db, AuditService audit, FileStore files) : base(db, audit) { _files = files; }

    public DataTable Staff(UserContext ctx, string search = null, int? orgUnitId = null, string status = null, string staffType = null, int top = 1000, ListPageRequest pageRequest = null)
    {
        Require(ctx, "hr.view");
        return ListPaging.Read(Db, @"WITH sub AS (SELECT Id FROM dbo.OrgUnits WHERE Id=@orgUnitId UNION ALL SELECT o.Id FROM dbo.OrgUnits o JOIN sub ON o.ParentId=sub.Id)
SELECT TOP (@top) s.Id, s.SicilNo, s.AcademicTitle, s.FirstName, s.LastName, s.TitleTr, s.TitleEn, s.StaffType, o.NameTr OrgTr, o.NameEn OrgEn, sp.NameTr SpecTr, s.HireDate, s.Status, s.PhoneExt,
 u.Username, u.Email, s.AnnualLeaveDays - ISNULL((SELECT SUM(Days) FROM dbo.LeaveRequests l WHERE l.StaffId=s.Id AND l.LeaveType=N'Annual' AND l.Status=N'Approved' AND YEAR(l.StartDate)=YEAR(SYSUTCDATETIME())),0) LeaveBalance
FROM dbo.Staff s JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId LEFT JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId LEFT JOIN dbo.Users u ON u.StaffId=s.Id
WHERE (@orgUnitId IS NULL OR s.OrgUnitId IN (SELECT Id FROM sub)) AND (@status IS NULL OR s.Status=@status) AND (@staffType IS NULL OR s.StaffType=@staffType)
 AND (@s IS NULL OR s.FirstName LIKE @s OR s.LastName LIKE @s OR s.SicilNo LIKE @s OR u.Username LIKE @s)
ORDER BY s.LastName, s.FirstName OPTION (MAXRECURSION 50)", new { top, orgUnitId, status, staffType, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "", "LastName, FirstName", false);
    }

    public dynamic Summary(UserContext ctx)
    {
        Require(ctx, "hr.view");
        return Db.One<dynamic>(@"SELECT (SELECT COUNT(*) FROM dbo.Staff WHERE Status IN (N'Active',N'OnLeave')) Active,
 (SELECT COUNT(*) FROM dbo.Staff WHERE StaffType=N'Doctor' AND Status<>N'Left') Doctors, (SELECT COUNT(*) FROM dbo.Staff WHERE StaffType=N'Nurse' AND Status<>N'Left') Nurses,
 (SELECT COUNT(*) FROM dbo.LeaveRequests WHERE Status=N'Pending') PendingLeaves,
 (SELECT COUNT(*) FROM dbo.LeaveRequests WHERE Status=N'Approved' AND CAST(SYSUTCDATETIME() AS date) BETWEEN StartDate AND EndDate) OnLeaveToday,
 (SELECT COUNT(*) FROM dbo.Staff WHERE Status=N'Pending') PendingOnboarding");
    }

    public static int WorkDays(DateTime start, DateTime end)
    {
        int n = 0;
        for (var d = start.Date; d <= end.Date; d = d.AddDays(1)) if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) n++;
        return n;
    }

    /// <summary>İzin talebi: personel kendisi için (veya İK adına). Çakışan bekleyen/onaylı izin ve yıllık bakiye kontrol edilir.</summary>
    public int RequestLeave(UserContext ctx, int staffId, string type, DateTime start, DateTime end, string reason)
    {
        if (ctx.StaffId != staffId) Require(ctx, "hr.create", "Staff", staffId);
        if (ctx.IsPatient) throw new ForbiddenException("hr.create");
        if (type is not ("Annual" or "Sick" or "Unpaid" or "Excuse" or "Maternity") || end.Date < start.Date || (end - start).TotalDays > 180) throw new ValidationException("err.validation", "LeaveType", "EndDate");
        var days = Math.Max(1, WorkDays(start, end));
        return Db.Tx((c, tx) =>
        {
            c.ExecuteScalar<int>("SELECT Id FROM dbo.Staff WITH (UPDLOCK) WHERE Id=@staffId", new { staffId }, tx);
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.LeaveRequests WHERE StaffId=@staffId AND Status IN (N'Pending',N'Approved') AND StartDate<=@e AND EndDate>=@s", new { staffId, s = start.Date, e = end.Date }, tx) > 0)
                throw new MedoraException("err.leave.overlap");
            if (type == "Annual")
            {
                var bal = c.ExecuteScalar<int>(@"SELECT s.AnnualLeaveDays - ISNULL((SELECT SUM(Days) FROM dbo.LeaveRequests l WHERE l.StaffId=s.Id AND l.LeaveType=N'Annual' AND l.Status IN (N'Approved',N'Pending') AND YEAR(l.StartDate)=@y),0)
FROM dbo.Staff s WHERE s.Id=@staffId", new { staffId, y = start.Year }, tx);
                if (days > bal) throw new MedoraException("err.leave.balance", Math.Max(0, bal));
            }
            var id = c.ExecuteScalar<int>("INSERT dbo.LeaveRequests(StaffId,LeaveType,StartDate,EndDate,Days,Reason) OUTPUT INSERTED.Id VALUES(@staffId,@type,@s,@e,@days,@reason)",
                new { staffId, type, s = start.Date, e = end.Date, days, reason }, tx);
            Audit.Write(ctx, "RequestLeave", "Leave", id, "Success", null, c, tx);
            return id;
        });
    }

    public DataTable Leaves(UserContext ctx, string status = null, int? staffId = null, ListPageRequest pageRequest = null)
    {
        if (staffId == null || staffId != ctx.StaffId) Require(ctx, "hr.view");
        return ListPaging.Read(Db, @"SELECT TOP 500 l.Id, s.SicilNo, s.FirstName+N' '+s.LastName StaffName, o.NameTr Unit, l.LeaveType, l.StartDate, l.EndDate, l.Days, l.Status, l.Reason, l.RequestedAt, COALESCE(ds.FirstName+N' '+ds.LastName,du.Username) DecidedBy, l.DecidedAt, l.DecisionNote
FROM dbo.LeaveRequests l JOIN dbo.Staff s ON s.Id=l.StaffId JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId LEFT JOIN dbo.Users du ON du.Id=l.DecidedBy LEFT JOIN dbo.Staff ds ON ds.Id=du.StaffId
WHERE (@status IS NULL OR l.Status=@status) AND (@staffId IS NULL OR l.StaffId=@staffId) ORDER BY l.StartDate DESC", new { status, staffId }, pageRequest, "RequestedAt", "StartDate DESC", true);
    }

    public void DecideLeave(UserContext ctx, int leaveId, bool approve, string note)
    {
        Require(ctx, "hr.approve", "Leave", leaveId);
        Db.Tx((c, tx) =>
        {
            var staffId = c.ExecuteScalar<int?>("SELECT StaffId FROM dbo.LeaveRequests WHERE Id=@leaveId",new {leaveId},tx) ?? throw new NotFoundException();
            c.ExecuteScalar<int>("SELECT Id FROM dbo.Staff WITH(UPDLOCK,HOLDLOCK) WHERE Id=@staffId",new {staffId},tx);
            var l = c.QueryFirstOrDefault<(int StaffId, string Status, DateTime StartDate, DateTime EndDate)>("SELECT StaffId, Status, StartDate, EndDate FROM dbo.LeaveRequests WITH (UPDLOCK) WHERE Id=@leaveId", new { leaveId }, tx);
            if (l.Status == null) throw new NotFoundException();
            if (l.Status != "Pending") throw new MedoraException("err.state", l.Status);
            if (l.StaffId == ctx.StaffId) throw new MedoraException("err.sameApprover");
            if (approve && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Shifts WHERE StaffId=@staffId AND ShiftDate BETWEEN @StartDate AND @EndDate",new {staffId,l.StartDate,l.EndDate},tx)>0) throw new MedoraException("err.leave.shiftConflict");
            if (approve && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Appointments WHERE DoctorId=@staffId AND Status IN(N'Scheduled',N'CheckedIn',N'InExam') AND StartAt<@endUtc AND EndAt>@startUtc",new {staffId,startUtc=AppointmentService.ToUtc(l.StartDate.Date),endUtc=AppointmentService.ToUtc(l.EndDate.Date.AddDays(1))},tx)>0) throw new MedoraException("err.leave.shiftConflict");
            c.Execute("UPDATE dbo.LeaveRequests SET Status=@st, DecidedBy=@UserId, DecidedAt=SYSUTCDATETIME(), DecisionNote=@note WHERE Id=@leaveId", new { st = approve ? "Approved" : "Rejected", ctx.UserId, note, leaveId }, tx);
            var u = c.ExecuteScalar<int?>("SELECT Id FROM dbo.Users WHERE StaffId=@s", new { s = l.StaffId }, tx);
            if (u.HasValue) c.Execute("INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId) VALUES(@u,N'Leave',@tr,@en,N'Leave',@leaveId)",
                new { u, tr = approve ? "İzin talebiniz onaylandı" : "İzin talebiniz reddedildi", en = approve ? "Your leave was approved" : "Your leave was rejected", leaveId }, tx);
            Audit.Write(ctx, approve ? "ApproveLeave" : "RejectLeave", "Leave", leaveId, "Success", null, c, tx);
        });
    }

    public DataTable Shifts(UserContext ctx, DateTime from, DateTime to, int? orgUnitId = null, ListPageRequest pageRequest = null, string search = null)
    {
        Require(ctx, "hr.view");
        return ListPaging.Read(Db, @"SELECT sh.Id, sh.ShiftDate, sh.ShiftType, sh.StartTime, sh.EndTime, s.FirstName+N' '+s.LastName StaffName, s.StaffType, o.NameTr Unit, sh.CheckIn, sh.CheckOut
FROM dbo.Shifts sh JOIN dbo.Staff s ON s.Id=sh.StaffId JOIN dbo.OrgUnits o ON o.Id=sh.OrgUnitId WHERE sh.ShiftDate BETWEEN @f AND @t AND (@orgUnitId IS NULL OR sh.OrgUnitId=@orgUnitId) ORDER BY sh.ShiftDate, o.NameTr, sh.ShiftType",
            new { f = from.Date, t = to.Date, orgUnitId, search = string.IsNullOrWhiteSpace(search) ? null : search.Trim() }, pageRequest, "", "ShiftDate, Unit, ShiftType", false,
            "(@search IS NULL OR CHARINDEX(@search, StaffName COLLATE Turkish_100_CI_AS)>0 OR CHARINDEX(@search, Unit COLLATE Turkish_100_CI_AS)>0)");
    }

    /// <summary>Vardiya ataması: onaylı izindeki personele vardiya yazılamaz; aynı gün aynı vardiya tipi benzersizdir.</summary>
    public int AssignShift(UserContext ctx, int staffId, DateTime date, string type, int orgUnitId)
    {
        Require(ctx, "hr.edit", "Staff", staffId);
        var (s, e) = type switch { "Day" => ("08:00", "16:00"), "Evening" => ("16:00", "23:59"), "Night" => ("00:00", "08:00"), "OnCall" => ("08:00", "23:59"), _ => throw new ValidationException("err.validation", "ShiftType") };
        try
        {
            return Db.Tx((c,tx)=>
            {
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Staff WITH(UPDLOCK,HOLDLOCK) WHERE Id=@staffId AND Status<>N'Left'",new {staffId},tx)!=1) throw new NotFoundException();
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.LeaveRequests WHERE StaffId=@staffId AND Status=N'Approved' AND @d BETWEEN StartDate AND EndDate", new { staffId, d = date.Date },tx)>0) throw new MedoraException("err.leave.overlap");
                var id = c.ExecuteScalar<int>("INSERT dbo.Shifts(StaffId,ShiftDate,ShiftType,StartTime,EndTime,OrgUnitId) OUTPUT INSERTED.Id VALUES(@staffId,@d,@type,@s,@e,@orgUnitId)", new { staffId, d = date.Date, type, s, e, orgUnitId },tx);
                Audit.Write(ctx, "AssignShift", "Shift", id,"Success",null,c,tx);
                return id;
            });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.duplicate"); }
    }

    /// <summary>İşe giriş: personel kaydı (Pending) + İK olayı + BT'ye hesap/donanım talebi (aynı transaction).</summary>
    public (int StaffId, int TicketId) Onboard(UserContext ctx, string firstName, string lastName, string staffType, int orgUnitId, int? specialtyId, string titleTr, string academicTitle, string gender, DateTime startDate)
    {
        Require(ctx, "hr.create");
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) || staffType is not ("Doctor" or "Nurse" or "Technician" or "Pharmacist" or "Administrative" or "Support" or "IT" or "Executive"))
            throw new ValidationException("err.validation", "FirstName", "LastName", "StaffType");
        var orgCode = Db.Scalar<string>("SELECT Code FROM dbo.OrgUnits WHERE Id=@orgUnitId AND IsActive=1 AND UnitType NOT IN(N'Root',N'Folder')", new {orgUnitId});
        if (AccountService.RolesForOrgCode(orgCode, staffType).Length == 0) throw new ValidationException("err.validation","OrgUnitId","StaffType");
        if (staffType != "Doctor") { specialtyId = null; academicTitle = null; }
        else
        {
            var ids = Db.Query<int>("SELECT Id FROM dbo.Specialties WHERE OrgUnitId=@orgUnitId AND IsActive=1",new {orgUnitId}).ToArray();
            if (specialtyId.HasValue && !ids.Contains(specialtyId.Value)) throw new ValidationException("err.validation","SpecialtyId");
            if (!specialtyId.HasValue && ids.Length == 1) specialtyId = ids[0];
        }
        return Db.Tx((c, tx) =>
        {
            var sicil = (c.ExecuteScalar<int?>("SELECT MAX(TRY_CAST(SicilNo AS int)) FROM dbo.Staff WITH (UPDLOCK, HOLDLOCK)", transaction: tx) ?? 100000) + 1;
            var staffId = c.ExecuteScalar<int>(@"INSERT dbo.Staff(SicilNo,FirstName,LastName,TitleTr,TitleEn,AcademicTitle,StaffType,OrgUnitId,SpecialtyId,Gender,HireDate,Status)
OUTPUT INSERTED.Id VALUES(@sicil,@firstName,@lastName,@titleTr,@titleTr,@academicTitle,@staffType,@orgUnitId,@specialtyId,@gender,@d,N'Pending')",
                new { sicil = sicil.ToString(), firstName = firstName.Trim(), lastName = lastName.Trim(), titleTr, academicTitle, staffType, orgUnitId, specialtyId, gender, d = startDate.Date }, tx);
            var org = c.ExecuteScalar<string>("SELECT NameTr FROM dbo.OrgUnits WHERE Id=@orgUnitId", new { orgUnitId }, tx);
            var ticketId = TicketService.CreateCore(c, tx, ctx.UserId, "Onboarding", "High", $"İşe giriş: {firstName} {lastName} ({org})",
                $"Başlangıç: {startDate:dd.MM.yyyy}. Kullanıcı hesabı (isim.soyad), e-posta, rol/grup ataması ve gerekli donanım zimmeti yapılmalıdır. Sicil: {sicil}", staffId, null);
            c.Execute("INSERT dbo.HrEvents(StaffId,EventType,EffectiveDate,Note,TicketId,CreatedBy) VALUES(@staffId,N'Onboarding',@d,NULL,@ticketId,@UserId)", new { staffId, d = startDate.Date, ticketId, ctx.UserId }, tx);
            Audit.Write(ctx, "Onboard", "Staff", staffId, "Success", "ticket=" + ticketId, c, tx);
            return (staffId, ticketId);
        });
    }

    /// <summary>İşten çıkış: ayrılış tarihi ve durumu; tarih bugün/geçmişse hesap hemen pasifleşir ve oturumlar kapanır; BT'ye zimmet iadesi/hesap kapatma talebi açılır.</summary>
    public int Offboard(UserContext ctx, int staffId, DateTime leaveDate, string note)
    {
        Require(ctx, "hr.approve", "Staff", staffId);
        return Db.Tx((c, tx) =>
        {
            var s = c.QueryFirstOrDefault<(string FirstName, string LastName, string Status)>("SELECT FirstName, LastName, Status FROM dbo.Staff WITH (UPDLOCK) WHERE Id=@staffId", new { staffId }, tx);
            if (s.FirstName == null) throw new NotFoundException();
            if (s.Status == "Left") throw new MedoraException("err.state", s.Status);
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE StaffId=@staffId AND IsSuperAdmin=1", new { staffId }, tx) > 0) throw new MedoraException("err.superAdmin.protect");
            var immediate = leaveDate.Date <= DateTime.UtcNow.Date;
            c.Execute("UPDATE dbo.Staff SET LeaveDate=@d, Status=CASE WHEN @immediate=1 THEN N'Left' ELSE Status END WHERE Id=@staffId", new { d = leaveDate.Date, immediate, staffId }, tx);
            if (immediate)
            {
                c.Execute("UPDATE dbo.Users SET IsActive=0, DeactivatedAt=SYSUTCDATETIME() WHERE StaffId=@staffId", new { staffId }, tx);
                c.Execute("UPDATE s SET EndedAt=SYSUTCDATETIME(), EndReason=N'Offboarding' FROM dbo.Sessions s JOIN dbo.Users u ON u.Id=s.UserId WHERE u.StaffId=@staffId AND s.EndedAt IS NULL", new { staffId }, tx);
            }
            else c.Execute("UPDATE dbo.Users SET ExpiresAt=@exp WHERE StaffId=@staffId", new { exp = leaveDate.Date.AddDays(1), staffId }, tx);
            var assets = c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.ItAssets WHERE AssignedStaffId=@staffId", new { staffId }, tx);
            var ticketId = TicketService.CreateCore(c, tx, ctx.UserId, "Offboarding", "High", $"İşten çıkış: {s.FirstName} {s.LastName}",
                $"Ayrılış: {leaveDate:dd.MM.yyyy}. Hesap kapatma ve {assets} adet zimmetli BT varlığının iadesi yapılmalıdır.", staffId, null);
            c.Execute("INSERT dbo.HrEvents(StaffId,EventType,EffectiveDate,Note,TicketId,CreatedBy) VALUES(@staffId,N'Offboarding',@d,@note,@ticketId,@UserId)", new { staffId, d = leaveDate.Date, note, ticketId, ctx.UserId }, tx);
            Audit.Write(ctx, "Offboard", "Staff", staffId, "Success", "ticket=" + ticketId, c, tx);
            return ticketId;
        });
    }

    public DataTable Documents(UserContext ctx, int staffId)
    {
        if (ctx.StaffId != staffId) Require(ctx, "hr.view", "Staff", staffId);
        return Db.Table("SELECT d.Id, d.DocType, d.Title, d.ValidUntil, d.UploadedAt, f.OriginalName FROM dbo.StaffDocuments d JOIN dbo.StoredFiles f ON f.Id=d.FileId WHERE d.StaffId=@staffId AND d.IsDeleted=0 ORDER BY d.UploadedAt DESC", new { staffId });
    }

    public int UploadDocument(UserContext ctx, int staffId, string docType, string title, string fileName, byte[] data, DateTime? validUntil)
    {
        Require(ctx, "hr.create", "Staff", staffId);
        if (docType is not ("Contract" or "Diploma" or "Certificate" or "Identity" or "Health" or "Other") || string.IsNullOrWhiteSpace(title)) throw new ValidationException();
        var fid = _files.Save(data, "StaffDocument", fileName, ctx.UserId);
        var id = Db.Scalar<int>("INSERT dbo.StaffDocuments(StaffId,FileId,DocType,Title,ValidUntil,UploadedBy) OUTPUT INSERTED.Id VALUES(@staffId,@fid,@docType,@title,@validUntil,@UserId)", new { staffId, fid, docType, title, validUntil, ctx.UserId });
        Audit.Write(ctx, "UploadStaffDoc", "Staff", staffId);
        return id;
    }

    public (string Name, string ContentType, byte[] Data) DownloadDocument(UserContext ctx, int documentId)
    {
        var d = Db.One<(int StaffId, Guid FileId)>("SELECT StaffId, FileId FROM dbo.StaffDocuments WHERE Id=@documentId AND IsDeleted=0", new { documentId });
        if (d.FileId == Guid.Empty) throw new NotFoundException();
        if (ctx.StaffId != d.StaffId) Require(ctx, "hr.view", "StaffDocument", documentId);
        var i = _files.Info(d.FileId) ?? throw new NotFoundException();
        Audit.Write(ctx, "DownloadStaffDoc", "StaffDocument", documentId);
        return (i.OriginalName, i.ContentType, _files.Read(d.FileId));
    }
}
