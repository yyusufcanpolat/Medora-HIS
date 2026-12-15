using System.Data;
using ClosedXML.Excel;
using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed class NewStaffAccount
{
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public string StaffType { get; set; }
    public int OrgUnitId { get; set; }
    public int? SpecialtyId { get; set; }
    public int? AssistantDoctorId { get; set; }
    public string RoleCode { get; set; }
    public string TitleTr { get; set; }
    public string TitleEn { get; set; }
    public string AcademicTitle { get; set; }
    public string Gender { get; set; }
    public string Phone { get; set; }
    public DateTime? HireDate { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string[] Groups { get; set; } = Array.Empty<string>();
    public string Username { get; set; }   // boşsa politika ile önerilir
}

public sealed class CreatedAccount { public int UserId; public int StaffId; public string Username; public string Email; public string TempPassword; public string SicilNo; }

public sealed class ImportRow
{
    public int Line { get; set; }
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public string DepartmentCode { get; set; }
    public string RoleCode { get; set; }
    public string StaffType { get; set; }
    public string Title { get; set; }
    public string SuggestedUsername { get; set; }
    public string Error { get; set; }
    public bool IsValid => Error == null;
}

/// <summary>
/// Merkezi hesap yönetimi (AD benzeri bağımsız yerel dizin). Kurallar:
/// tek Super Admin; kimse kendi yetkisini değiştiremez; rol/yetki verirken veren kişinin tavanı aşılmaz;
/// hesaplar kalıcı silinmez (pasifleştirilir, tüm oturumlar kapanır).
/// </summary>
public sealed partial class AccountService : ServiceBase
{
    private readonly AuthService _auth;
    public AccountService(Db db, AuditService audit, AuthService auth) : base(db, audit) { _auth = auth; }

    public string EmailDomain => Db.Scalar<string>("SELECT [Value] FROM dbo.Settings WHERE [Key]='policy.emailDomain'") ?? UsernamePolicy.DefaultDomain;

    public string SuggestUsername(string first, string last, SqlConnection c = null, SqlTransaction tx = null)
    {
        var baseName = UsernamePolicy.Suggest(first, last);
        bool Exists(string u)
        {
            const string q = "SELECT COUNT(*) FROM dbo.Users WHERE Username=@u OR Email=@e";
            var args = new { u, e = UsernamePolicy.EmailFor(u, EmailDomain) };
            return (c != null ? c.ExecuteScalar<int>(q, args, tx) : Db.Scalar<int>(q, args)) > 0;
        }
        return UsernamePolicy.MakeUnique(baseName, Exists);
    }

    public DataTable ListUsers(UserContext ctx, string search = null, int? orgUnitId = null, string roleCode = null, string status = null, string userType = "Staff", int page = 1, int pageSize = 50)
    {
        Require(ctx, "accounts.view");
        pageSize = Math.Clamp(pageSize, 10, 500); page = Math.Max(1, page);
        return Db.Table(@"WITH OrgTree AS (SELECT Id FROM dbo.OrgUnits WHERE Id=@orgUnitId UNION ALL SELECT o.Id FROM dbo.OrgUnits o JOIN OrgTree t ON o.ParentId=t.Id)
SELECT u.Id, COALESCE(s.FirstName+N' '+s.LastName, p.FirstName+N' '+p.LastName) AS FullName, u.Username, u.Email,
  r.Code AS RoleCode, r.NameTr AS RoleTr, r.NameEn AS RoleEn, o.NameTr AS OrgTr, o.NameEn AS OrgEn, s.SicilNo, p.PatientNo, s.TitleTr, s.TitleEn,
  CASE WHEN u.IsActive=0 THEN N'Inactive' WHEN u.LockoutUntil>SYSUTCDATETIME() THEN N'Locked' WHEN u.ExpiresAt<SYSUTCDATETIME() THEN N'Expired' ELSE N'Active' END AS Status,
  u.LastLoginAt, u.IsSuperAdmin, u.MustChangePassword, u.ExpiresAt, COUNT(*) OVER() AS TotalCount
FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId
LEFT JOIN dbo.Staff s ON s.Id=u.StaffId LEFT JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId LEFT JOIN dbo.Patients p ON p.Id=u.PatientId
WHERE u.UserType=@userType
  AND (@orgUnitId IS NULL OR s.OrgUnitId IN (SELECT Id FROM OrgTree))
  AND (@roleCode IS NULL OR r.Code=@roleCode)
  AND (@search IS NULL OR u.Username LIKE @like OR u.Email LIKE @like OR s.FirstName+N' '+s.LastName LIKE @like OR s.SicilNo LIKE @like OR p.FirstName+N' '+p.LastName LIKE @like OR p.PatientNo LIKE @like)
  AND (@status IS NULL OR @status=CASE WHEN u.IsActive=0 THEN N'Inactive' WHEN u.LockoutUntil>SYSUTCDATETIME() THEN N'Locked' WHEN u.ExpiresAt<SYSUTCDATETIME() THEN N'Expired' ELSE N'Active' END)
ORDER BY u.IsSuperAdmin DESC, FullName, u.Id
OFFSET (@page-1)*@pageSize ROWS FETCH NEXT @pageSize ROWS ONLY OPTION (MAXRECURSION 50)",
            new { search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(), like = "%" + search?.Trim() + "%", orgUnitId, roleCode, status, userType, page, pageSize });
    }

    public dynamic Summary(UserContext ctx)
    {
        Require(ctx, "accounts.view");
        return Db.One<dynamic>(@"SELECT
 (SELECT COUNT(*) FROM dbo.Users WHERE UserType=N'Staff') TotalStaff,
 (SELECT COUNT(*) FROM dbo.Users WHERE UserType=N'Staff' AND IsActive=1) ActiveStaff,
 (SELECT COUNT(*) FROM dbo.Users WHERE UserType=N'Staff' AND IsActive=0) InactiveStaff,
 (SELECT COUNT(*) FROM dbo.Users WHERE UserType=N'Patient') PatientAccounts,
 (SELECT COUNT(*) FROM dbo.SecurityGroups WHERE IsActive=1) Groups,
 (SELECT COUNT(*) FROM dbo.OrgUnits WHERE UnitType IN (N'Clinical',N'Service',N'Administrative')) Departments,
 (SELECT COUNT(*) FROM dbo.OrgUnits WHERE UnitType=N'Clinical') ClinicalDepartments,
 (SELECT COUNT(*) FROM dbo.Users WHERE IsSuperAdmin=1) SuperAdmins,
 (SELECT COUNT(*) FROM dbo.PermissionRequests WHERE Status=N'Pending') PendingRequests");
    }

    public dynamic GetUser(UserContext ctx, int userId)
    {
        Require(ctx, "accounts.view", "User", userId);
        return Db.One<dynamic>(@"SELECT u.Id,u.Username,u.Email,u.UserType,u.IsActive,u.IsSuperAdmin,u.MustChangePassword,u.LastLoginAt,u.CreatedAt,u.ExpiresAt,u.LockoutUntil,
r.Code RoleCode,r.NameTr RoleTr,r.NameEn RoleEn, s.Id StaffId, s.SicilNo, s.FirstName, s.LastName, s.TitleTr, s.TitleEn, s.AcademicTitle, s.Phone, s.PhoneExt, s.HireDate, s.StaffType,
s.OrgUnitId, o.NameTr OrgTr, o.NameEn OrgEn, s.PhotoPath, p.PatientNo, p.FirstName PFirst, p.LastName PLast
FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId LEFT JOIN dbo.Staff s ON s.Id=u.StaffId LEFT JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId LEFT JOIN dbo.Patients p ON p.Id=u.PatientId
WHERE u.Id=@userId", new { userId }) ?? throw new NotFoundException();
    }

    /// <summary>Kullanıcının etkin yetkileri ve kaynağı (rol/grup/geçici) — yetki raporu.</summary>
    public DataTable EffectivePermissions(UserContext ctx, int userId)
    {
        Require(ctx, "accounts.view", "User", userId);
        var table = Db.Table(@"SELECT p.ModuleCode, p.ActionCode, p.Code, src.Source, src.Detail, src.EndsAt FROM dbo.Permissions p JOIN (
 SELECT rp.PermissionCode, N'Rol' Source, r.NameTr Detail, CAST(NULL AS datetime2) EndsAt FROM dbo.RolePermissions rp JOIN dbo.Roles r ON r.Id=rp.RoleId JOIN dbo.Users u ON u.RoleId=r.Id WHERE u.Id=@userId
 UNION ALL SELECT p2.Code, N'Rol', r.NameTr, NULL FROM dbo.Permissions p2 CROSS JOIN dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE u.Id=@userId AND u.IsSuperAdmin=1
 UNION ALL SELECT gp.PermissionCode, N'Grup', g.Name, NULL FROM dbo.GroupPermissions gp JOIN dbo.SecurityGroups g ON g.Id=gp.GroupId JOIN dbo.GroupMembers gm ON gm.GroupId=g.Id WHERE gm.UserId=@userId AND g.IsActive=1
 UNION ALL SELECT tg.PermissionCode, N'Geçici', tg.Reason, tg.EndsAt FROM dbo.TemporaryGrants tg WHERE tg.UserId=@userId AND tg.RevokedAt IS NULL AND tg.EndsAt>SYSUTCDATETIME() AND tg.StartsAt<=SYSUTCDATETIME()
 UNION ALL SELECT o.PermissionCode, N'Kalıcı', N'Kullanıcıya özel', NULL FROM dbo.UserPermissionOverrides o WHERE o.UserId=@userId AND o.Allowed=1
) src ON src.PermissionCode=p.Code ORDER BY p.ModuleCode, p.ActionCode", new { userId });
        var effective = _auth.LoadContext(userId, Guid.Empty, "Desktop", null, null);
        foreach (DataRow row in table.Rows.Cast<DataRow>().ToArray())
            if (!effective.IsSuperAdmin && !effective.Permissions.Contains((string)row["Code"])) table.Rows.Remove(row);
        var displayed=table.AsEnumerable().Select(r=>(string)r["Code"]).ToHashSet();
        foreach(var code in effective.Permissions.Where(c=>!displayed.Contains(c))) { var parts=code.Split('.'); table.Rows.Add(parts[0],parts[1],code,"Birim","Birim/branş yetkisi",DBNull.Value); }
        return table;
    }

    public DataTable Groups(UserContext ctx)
    {
        Require(ctx, "accounts.view");
        var t = Db.Table(@"SELECT g.Id, g.Name, g.DescriptionTr, g.DescriptionEn, g.IsActive, (SELECT COUNT(*) FROM dbo.GroupMembers m WHERE m.GroupId=g.Id) Members,
 (SELECT COUNT(*) FROM dbo.GroupPermissions gp WHERE gp.GroupId=g.Id) Permissions FROM dbo.SecurityGroups g ORDER BY g.Name");
        AddMail(t);
        return t;
    }

    public DataTable UserGroups(UserContext ctx, int userId)
    {
        Require(ctx, "accounts.view", "User", userId);
        var t = Db.Table("SELECT g.Id, g.Name, g.DescriptionTr, g.DescriptionEn, m.AddedAt FROM dbo.GroupMembers m JOIN dbo.SecurityGroups g ON g.Id=m.GroupId WHERE m.UserId=@userId ORDER BY g.Name", new { userId });
        AddMail(t);
        return t;
    }

    /// <summary>
    /// Grupların dağıtım (e-posta grubu) adresi: grup adından kurum alan adıyla türetilir (MEDORA-Doctors → doctors@medora.com.tr).
    /// Bu adres rehber bilgisidir; sistem gerçek e-posta göndermez.
    /// </summary>
    public string GroupMail(string groupName) => (groupName ?? "").Replace("MEDORA-", "", StringComparison.OrdinalIgnoreCase).ToLowerInvariant() + "@" + EmailDomain;

    private void AddMail(DataTable t)
    {
        t.Columns.Add("MailAddress", typeof(string)).SetOrdinal(Math.Min(2, t.Columns.Count - 1));
        foreach (DataRow r in t.Rows) r["MailAddress"] = GroupMail(r["Name"] as string);
    }

    public DataTable GroupMembers(UserContext ctx, int groupId)
    {
        Require(ctx, "accounts.view");
        return Db.Table(@"SELECT u.Id, COALESCE(s.AcademicTitle+N' ',N'')+s.FirstName+N' '+s.LastName FullName, u.Username, u.Email, o.NameTr OrgTr, o.NameEn OrgEn, r.NameTr RoleTr, r.NameEn RoleEn, m.AddedAt
FROM dbo.GroupMembers m JOIN dbo.Users u ON u.Id=m.UserId LEFT JOIN dbo.Staff s ON s.Id=u.StaffId LEFT JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId JOIN dbo.Roles r ON r.Id=u.RoleId
WHERE m.GroupId=@groupId ORDER BY s.LastName, s.FirstName", new { groupId });
    }

    public DataTable GroupPermissions(UserContext ctx, int groupId)
    {
        Require(ctx, "accounts.view");
        return Db.Table("SELECT p.Code, p.NameTr, p.NameEn FROM dbo.GroupPermissions gp JOIN dbo.Permissions p ON p.Code=gp.PermissionCode WHERE gp.GroupId=@groupId ORDER BY p.ModuleCode, p.ActionCode", new { groupId });
    }

    public DataTable Sessions(UserContext ctx, int userId, int top = 10)
    {
        if (ctx.UserId != userId) Require(ctx, "accounts.view", "User", userId);
        return Db.Table(@"SELECT TOP (@top) CreatedAt, LastSeenAt, EndedAt, EndReason, Client, MachineName, IpAddress, UserAgent FROM dbo.Sessions WHERE UserId=@userId ORDER BY CreatedAt DESC", new { userId, top });
    }

    public DataTable OrgTree(UserContext ctx, bool accountsOnly = false)
    {
        if (!ctx.Has("accounts.view") && !ctx.Has("hr.view")) Require(ctx, "accounts.view");
        return Db.Table(@"WITH Descendants AS (
 SELECT Id RootId, Id UnitId FROM dbo.OrgUnits
 UNION ALL SELECT d.RootId, o.Id FROM Descendants d JOIN dbo.OrgUnits o ON o.ParentId=d.UnitId
), Counts AS (SELECT d.RootId, COUNT(CASE WHEN @accountsOnly=0 THEN s.Id ELSE u.Id END) StaffCount FROM Descendants d LEFT JOIN dbo.Staff s ON s.OrgUnitId=d.UnitId AND (@accountsOnly=1 OR s.Status<>N'Left') LEFT JOIN dbo.Users u ON u.StaffId=s.Id AND u.UserType=N'Staff' GROUP BY d.RootId)
SELECT o.Id, o.ParentId, o.Code, o.NameTr, o.NameEn, o.UnitType, o.Email, o.IsActive, o.SortOrder, o.ManagerStaffId,
 m.FirstName+N' '+m.LastName ManagerName, ISNULL(c.StaffCount,0) StaffCount
FROM dbo.OrgUnits o LEFT JOIN dbo.Staff m ON m.Id=o.ManagerStaffId LEFT JOIN Counts c ON c.RootId=o.Id ORDER BY o.ParentId, o.SortOrder, o.NameTr OPTION(MAXRECURSION 50)",new{accountsOnly});
    }

    private RoleDef RoleOrThrow(string code) => Catalog.Role(code) ?? throw new ValidationException("err.validation", "RoleCode");

    private void CheckRoleGrant(UserContext ctx, string roleCode)
    {
        var role = RoleOrThrow(roleCode);
        if (role.IsSuperAdmin) { Audit.Write(ctx, "Denied:second-superadmin", "Role", roleCode, "Denied"); throw new MedoraException("err.superAdmin.single"); }
        if (role.IsPatient) throw new ValidationException();
        if (!ctx.IsSuperAdmin && (role.Ceiling > ctx.Ceiling || role.Permissions.Any(p => (p.StartsWith("accounts") || p.StartsWith("system")) && !ctx.Has(p))))
        {
            Audit.Write(ctx, "Denied:ceiling", "Role", roleCode, "Denied");
            throw new MedoraException("err.ceiling");
        }
    }

    public CreatedAccount CreateStaffAccount(UserContext ctx, NewStaffAccount a)
    {
        Require(ctx, "accounts.create", "User");
        if (string.IsNullOrWhiteSpace(a.FirstName) || string.IsNullOrWhiteSpace(a.LastName) || a.FirstName.Length > 60 || a.LastName.Length > 60) throw new ValidationException("err.validation", "FirstName", "LastName");
        if (a.StaffType is not ("Doctor" or "Nurse" or "Technician" or "Pharmacist" or "Administrative" or "Support" or "IT" or "Executive")) throw new ValidationException("err.validation", "StaffType");
        if ((a.TitleTr?.Length ?? 0) > 60 || (a.TitleEn?.Length ?? 0) > 60) throw new ValidationException("err.validation", "TitleTr");
        CheckRoleGrant(ctx, a.RoleCode);
        if (a.RoleCode=="DOCTOR_ASSISTANT")
        {
            if(a.StaffType!="Administrative"||!a.AssistantDoctorId.HasValue) throw new ValidationException("err.validation","DoctorId");
        }
        else if (!RolesForUnit(a.OrgUnitId,a.StaffType).Contains(a.RoleCode)) throw new ValidationException("err.validation", "RoleCode", "OrgUnitId");
        if (a.StaffType != "Doctor" && a.RoleCode!="CHIEF_PHYSICIAN") { a.AcademicTitle = null; a.SpecialtyId = null; }
        var clinicSpecs = PlacementSpecialties(a.OrgUnitId);
        if (a.StaffType == "Doctor")
        {
            if (a.SpecialtyId.HasValue && !clinicSpecs.Contains(a.SpecialtyId.Value)) throw new ValidationException("err.validation","SpecialtyId","OrgUnitId");
            if (!a.SpecialtyId.HasValue && clinicSpecs.Length == 1) a.SpecialtyId = clinicSpecs[0];
        }
        else a.SpecialtyId = null;
        var assignedRole = RoleOrThrow(a.RoleCode);
        // Standart hesap formu rol unvanını otomatik doldurur; doğrudan servis çağrıları da boş unvan bırakmaz.
        a.TitleTr = string.IsNullOrWhiteSpace(a.TitleTr) ? assignedRole.NameTr : a.TitleTr;
        a.TitleEn = string.IsNullOrWhiteSpace(a.TitleEn) ? assignedRole.NameEn : a.TitleEn;
        if (a.Username != null && !UsernamePolicy.IsValid(a.Username)) throw new ValidationException("err.validation", "Username");
        var pwd = PasswordGenerator.Temporary();
        var hash = PasswordHasher.Hash(pwd);
        return Db.Tx((c, tx) =>
        {
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.OrgUnits WHERE Id=@OrgUnitId AND IsActive=1", new { a.OrgUnitId }, tx) == 0) throw new ValidationException("err.validation", "OrgUnitId");
            var username = a.Username ?? SuggestUsername(a.FirstName, a.LastName, c, tx);
            var email = UsernamePolicy.EmailFor(username, EmailDomain);
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE Username=@username OR Email=@email", new { username, email }, tx) > 0) throw new MedoraException("err.duplicate");
            var sicil = (c.ExecuteScalar<int?>("SELECT MAX(TRY_CAST(SicilNo AS int)) FROM dbo.Staff WITH (UPDLOCK, HOLDLOCK)", transaction: tx) ?? 100000) + 1;
            var staffId = c.ExecuteScalar<int>(@"INSERT dbo.Staff(SicilNo,FirstName,LastName,TitleTr,TitleEn,AcademicTitle,StaffType,OrgUnitId,SpecialtyId,Gender,Phone,HireDate,Status)
OUTPUT INSERTED.Id VALUES(@sicil,@FirstName,@LastName,@TitleTr,@TitleEn,@AcademicTitle,@StaffType,@OrgUnitId,@SpecialtyId,@Gender,@Phone,@hire,N'Active')",
                new { sicil = sicil.ToString(), a.FirstName, a.LastName, a.TitleTr, a.TitleEn, a.AcademicTitle, a.StaffType, a.OrgUnitId, a.SpecialtyId, a.Gender, a.Phone, hire = (a.HireDate ?? DateTime.Today).Date }, tx);
            var userId = c.ExecuteScalar<int>(@"INSERT dbo.Users(UserType,Username,Email,PasswordHash,PasswordSalt,PasswordIterations,RoleId,StaffId,MustChangePassword,ExpiresAt,CreatedBy)
OUTPUT INSERTED.Id VALUES(N'Staff',@username,@email,@Hash,@Salt,@Iterations,(SELECT Id FROM dbo.Roles WHERE Code=@RoleCode),@staffId,1,@ExpiresAt,@by)",
                new { username, email, hash.Hash, hash.Salt, hash.Iterations, a.RoleCode, staffId, a.ExpiresAt, by = ctx.UserId }, tx);
            foreach (var g in (a.Groups ?? Array.Empty<string>()).Distinct())
            {
                var gid=c.QuerySingleOrDefault<int?>("SELECT Id FROM dbo.SecurityGroups WHERE Name=@g AND IsActive=1",new{g},tx);
                if(!gid.HasValue)throw new ValidationException();
                if(!ctx.IsSuperAdmin && c.Query<string>("SELECT PermissionCode FROM dbo.GroupPermissions WHERE GroupId=@gid",new{gid},tx).Any(p=>!ctx.Has(p)))throw new MedoraException("err.ceiling");
                c.Execute("INSERT dbo.GroupMembers(GroupId,UserId,AddedBy) VALUES(@gid,@userId,@by)",new{gid,userId,by=ctx.UserId},tx);
            }
            if(a.RoleCode=="DOCTOR_ASSISTANT")
            {
                var doctor=a.AssistantDoctorId.Value;
                if(c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Staff WITH(UPDLOCK) WHERE Id=@doctor AND StaffType=N'Doctor' AND OrgUnitId=@OrgUnitId AND Status IN(N'Active',N'OnLeave')",new {doctor,a.OrgUnitId},tx)!=1) throw new ValidationException("err.validation","DoctorId");
                if(c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.DoctorAssistants WITH(UPDLOCK,HOLDLOCK) WHERE DoctorId=@doctor",new {doctor},tx)>0) throw new MedoraException("err.duplicate");
                c.Execute("INSERT dbo.DoctorAssistants(DoctorId,AssistantId) VALUES(@doctor,@staffId); UPDATE dbo.Staff SET ManagerStaffId=@doctor WHERE Id=@staffId",new {doctor,staffId},tx);
            }
            Audit.Write(ctx, "CreateAccount", "User", userId, "Success", $"{username} / {a.RoleCode}", c, tx);
            return new CreatedAccount { UserId = userId, StaffId = staffId, Username = username, Email = email, TempPassword = pwd, SicilNo = sicil.ToString() };
        });
    }

    public CreatedAccount CreateDoctorAssistant(UserContext ctx,int doctorId,string firstName,string lastName)
    {
        Require(ctx,"accounts.create","Staff",doctorId);
        var org=Db.Scalar<int?>("SELECT OrgUnitId FROM dbo.Staff WHERE Id=@doctorId AND StaffType=N'Doctor' AND Status IN(N'Active',N'OnLeave')",new {doctorId})??throw new NotFoundException();
        return CreateStaffAccount(ctx,new NewStaffAccount { FirstName=firstName,LastName=lastName,StaffType="Administrative",OrgUnitId=org,RoleCode="DOCTOR_ASSISTANT",AssistantDoctorId=doctorId,TitleTr="Hekim Asistanı",TitleEn="Physician Assistant",HireDate=DateTime.Today });
    }

    private dynamic Target(SqlConnection c, SqlTransaction tx, int userId) =>
        c.QueryFirstOrDefault("SELECT Id, IsSuperAdmin, UserType, Username, Email, RoleId FROM dbo.Users WITH (UPDLOCK) WHERE Id=@userId", new { userId }, tx) ?? throw new NotFoundException();

    public void ChangeRole(UserContext ctx, int userId, string roleCode)
    {
        Require(ctx, "accounts.edit", "User", userId);
        if (userId == ctx.UserId) { Audit.Write(ctx, "Denied:self-role", "User", userId, "Denied"); throw new MedoraException("err.selfElevation"); }
        CheckRoleGrant(ctx, roleCode);
        Db.Tx((c, tx) =>
        {
            CheckManagedTarget(ctx,c,tx,userId);
            var staff=c.QuerySingle<(int OrgId,string Type)>("SELECT s.OrgUnitId,s.StaffType FROM dbo.Users u JOIN dbo.Staff s ON s.Id=u.StaffId WHERE u.Id=@userId",new {userId},tx);
            if(!RolesForUnit(staff.OrgId,staff.Type).Contains(roleCode)) throw new ValidationException("err.validation","RoleCode");
            c.Execute("UPDATE dbo.Users SET RoleId=(SELECT Id FROM dbo.Roles WHERE Code=@roleCode) WHERE Id=@userId; UPDATE s SET TitleTr=r.NameTr,TitleEn=r.NameEn FROM dbo.Staff s JOIN dbo.Users u ON u.StaffId=s.Id JOIN dbo.Roles r ON r.Id=u.RoleId WHERE u.Id=@userId; UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(),EndReason=N'RoleChanged' WHERE UserId=@userId AND EndedAt IS NULL", new { roleCode, userId }, tx);
            Audit.Write(ctx, "ChangeRole", "User", userId, "Success", roleCode, c, tx);
        });
    }

    public void SetActive(UserContext ctx, int userId, bool active, string reason)
    {
        Require(ctx, active ? "accounts.edit" : "accounts.delete", "User", userId);
        if (userId == ctx.UserId) throw new MedoraException("err.selfElevation");
        Db.Tx((c, tx) =>
        {
            CheckManagedTarget(ctx,c,tx,userId);
            c.Execute("UPDATE dbo.Users SET IsActive=@active, DeactivatedAt=CASE WHEN @active=1 THEN NULL ELSE SYSUTCDATETIME() END WHERE Id=@userId", new { active, userId }, tx);
            if (!active) c.Execute("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(), EndReason=N'AccountDeactivated' WHERE UserId=@userId AND EndedAt IS NULL", new { userId }, tx);
            Audit.Write(ctx, active ? "ActivateAccount" : "DeactivateAccount", "User", userId, "Success", reason, c, tx);
        });
    }

    public void Unlock(UserContext ctx, int userId)
    {
        Require(ctx, "accounts.edit", "User", userId);
        Db.Exec("UPDATE dbo.Users SET LockoutUntil=NULL, FailedLoginCount=0 WHERE Id=@userId", new { userId });
        Audit.Write(ctx, "Unlock", "User", userId);
    }

    /// <summary>Yönetici parola sıfırlama: yeni geçici parola, ilk girişte değişim zorunlu, oturumlar kapanır.</summary>
    public string ResetPassword(UserContext ctx, int userId, string password = null)
    {
        Require(ctx, "accounts.edit", "User", userId);
        if (userId == ctx.UserId) throw new MedoraException("err.selfElevation");
        var t = Db.One<dynamic>("SELECT IsSuperAdmin, Username, Email FROM dbo.Users WHERE Id=@userId", new { userId }) ?? throw new NotFoundException();
        if (t.IsSuperAdmin) throw new MedoraException("err.superAdmin.protect");
        var pwd = password ?? PasswordGenerator.Temporary();
        if (!ctx.IsSuperAdmin && !ctx.Has("accounts.approve")) throw new ForbiddenException("accounts.approve");
        _auth.SetPasswordInternal(ctx, userId, pwd, (string)t.Username, (string)t.Email, mustChange: password == null, action: "ResetPassword");
        Db.Exec("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(), EndReason=N'PasswordReset' WHERE UserId=@userId AND EndedAt IS NULL", new { userId });
        return pwd;
    }

    public void SetGroupMembership(UserContext ctx, int userId, int groupId, bool member) =>
        SetGroupMemberships(ctx,userId,new Dictionary<int,bool>{{groupId,member}});

    public void MoveToOrgUnit(UserContext ctx, int userId, int orgUnitId, string roleCode = null)
    {
        Require(ctx, "accounts.edit", "User", userId);
        // Changing organizational scope is an access-policy change, not just a label edit.
        Db.Tx((c,tx)=>{
            CheckManagedTarget(ctx,c,tx,userId);
            var current=c.QuerySingle<(int OrgId,string RoleCode,string StaffType)>(@"SELECT s.OrgUnitId,r.Code,s.StaffType FROM dbo.Users u JOIN dbo.Staff s ON s.Id=u.StaffId JOIN dbo.Roles r ON r.Id=u.RoleId WHERE u.Id=@userId",new{userId},tx);
            var chosen=roleCode??current.RoleCode;
            CheckRoleGrant(ctx,chosen);
            if(!RolesForUnit(orgUnitId,current.StaffType).Contains(chosen))throw new ValidationException("err.validation","OrgUnitId","RoleCode");
            if(current.OrgId==orgUnitId&&current.RoleCode==chosen)return;
            var role=RoleOrThrow(chosen);
            var specialty=c.QuerySingleOrDefault<int?>("SELECT sp.Id FROM dbo.OrgUnits o JOIN dbo.Specialties sp ON o.Code=N'CLN-'+sp.Code WHERE o.Id=@orgUnitId",new{orgUnitId},tx);
            // Existing clinical history is not rewritten. New work follows the new unit/role.
            c.Execute(@"UPDATE s SET OrgUnitId=@orgUnitId, SpecialtyId=CASE WHEN s.StaffType=N'Doctor' THEN @specialty ELSE NULL END,
TitleTr=CASE WHEN @sameRole=1 THEN s.TitleTr ELSE @tr END,TitleEn=CASE WHEN @sameRole=1 THEN s.TitleEn ELSE @en END
FROM dbo.Staff s JOIN dbo.Users u ON u.StaffId=s.Id WHERE u.Id=@userId;
UPDATE dbo.Users SET RoleId=(SELECT Id FROM dbo.Roles WHERE Code=@chosen) WHERE Id=@userId;
DELETE FROM dbo.GroupMembers WHERE UserId=@userId;
DELETE FROM dbo.UserPermissionOverrides WHERE UserId=@userId;
UPDATE dbo.TemporaryGrants SET RevokedAt=SYSUTCDATETIME(),RevokedBy=@by WHERE UserId=@userId AND RevokedAt IS NULL;
UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(),EndReason=N'OrgChanged' WHERE UserId=@userId AND EndedAt IS NULL",new{orgUnitId,specialty,sameRole=current.RoleCode==chosen,tr=role.NameTr,en=role.NameEn,userId,chosen,by=ctx.UserId},tx);
            Audit.Write(ctx,"MoveOrgUnit","User",userId,"Success",$"{current.OrgId}/{current.RoleCode} -> {orgUnitId}/{chosen}; access reset",c,tx);
        });
    }

    /// <summary>Süreli işlem yetkisi / delegasyon. Veren kişi bu yetkiye sahip olmalı; kendine veremez.</summary>
    public int GrantTemporary(UserContext ctx, int userId, string permission, DateTime startsUtc, DateTime endsUtc, string reason, bool delegation = false)
    {
        Require(ctx, delegation ? permission.Split('.')[0] + ".approve" : "accounts.approve", "User", userId);
        if (userId == ctx.UserId) { Audit.Write(ctx, "Denied:self-grant", "User", userId, "Denied"); throw new MedoraException("err.selfElevation"); }
        if (!Catalog.AllPermissions().Contains(permission)) throw new ValidationException();
        if (!ctx.Has(permission)) { Audit.Write(ctx, "Denied:ceiling-grant", "Permission", permission, "Denied"); throw new MedoraException("err.ceiling"); }
        if (endsUtc <= startsUtc || (endsUtc - startsUtc).TotalDays > 90 || string.IsNullOrWhiteSpace(reason)) throw new ValidationException();
        // Sütun datetime2(0): yukarı yuvarlanan başlangıç, "hemen geçerli" yetkiyi bir saniyeye kadar geciktirebilirdi; saniyeye aşağı yuvarla.
        startsUtc = new DateTime(startsUtc.Ticks - startsUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        return Db.Tx((c, tx) =>
        {
            var t = Target(c, tx, userId);
            if (t.IsSuperAdmin || t.UserType != "Staff") throw new ValidationException();
            var id = c.ExecuteScalar<int>(@"INSERT dbo.TemporaryGrants(UserId,PermissionCode,StartsAt,EndsAt,Reason,GrantedBy,IsDelegation) OUTPUT INSERTED.Id
VALUES(@userId,@permission,@startsUtc,@endsUtc,@reason,@by,@delegation)", new { userId, permission, startsUtc, endsUtc, reason, by = ctx.UserId, delegation }, tx);
            Audit.Write(ctx, delegation ? "Delegate" : "GrantTemporary", "User", userId, "Success", $"{permission} → {endsUtc:yyyy-MM-dd HH:mm}Z", c, tx);
            return id;
        });
    }

    public void RevokeTemporary(UserContext ctx, int grantId)
    {
        Require(ctx, "accounts.approve", "TemporaryGrant", grantId);
        Db.Tx((c,tx)=>{
            var uid=c.QuerySingleOrDefault<int?>("SELECT UserId FROM dbo.TemporaryGrants WITH (UPDLOCK) WHERE Id=@grantId AND RevokedAt IS NULL",new{grantId},tx);
            if(!uid.HasValue)throw new NotFoundException();
            CheckManagedTarget(ctx,c,tx,uid.Value);
            c.Execute("UPDATE dbo.TemporaryGrants SET RevokedAt=SYSUTCDATETIME(), RevokedBy=@by WHERE Id=@grantId; UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(),EndReason=N'PermissionChanged' WHERE UserId=@uid AND EndedAt IS NULL",new{grantId,by=ctx.UserId,uid=uid.Value},tx);
            Audit.Write(ctx,"RevokeTemporary","TemporaryGrant",grantId,"Success",null,c,tx);
            Audit.Write(ctx,"RevokeTemporaryAccess","User",uid.Value,"Success","grant:"+grantId,c,tx);
        });
    }

    public DataTable TemporaryGrants(UserContext ctx, int? userId = null, ListPageRequest pageRequest = null)
    {
        if (userId != ctx.UserId) Require(ctx, "accounts.view");
        return ListPaging.Read(Db, @"SELECT tg.Id, tg.UserId, u.Username, tg.PermissionCode, tg.StartsAt, tg.EndsAt, tg.Reason, tg.IsDelegation, g.Username GrantedBy, tg.RevokedAt,
 CASE WHEN tg.RevokedAt IS NOT NULL THEN N'Cancelled' WHEN tg.EndsAt<=SYSUTCDATETIME() THEN N'Expired' WHEN tg.StartsAt>SYSUTCDATETIME() THEN N'Pending' ELSE N'Active' END Status
FROM dbo.TemporaryGrants tg JOIN dbo.Users u ON u.Id=tg.UserId JOIN dbo.Users g ON g.Id=tg.GrantedBy WHERE @userId IS NULL OR tg.UserId=@userId ORDER BY tg.GrantedAt DESC", new { userId }, pageRequest, "", "StartsAt DESC", false);
    }

    /// <summary>Kullanıcı kendi adına yetki talep eder (kendi yetkisini doğrudan yükseltemez).</summary>
    public int RequestPermission(UserContext ctx, string permission, string reason, int days)
    {
        if (ctx.IsPatient || ctx.StaffId == null) throw new ForbiddenException("accounts.request");
        if (!Catalog.AllPermissions().Contains(permission) || string.IsNullOrWhiteSpace(reason) || days is < 1 or > 90) throw new ValidationException();
        if (ctx.Has(permission)) throw new MedoraException("err.duplicate");
        var id = Db.Scalar<int>("INSERT dbo.PermissionRequests(UserId,PermissionCode,Reason,DurationDays) OUTPUT INSERTED.Id VALUES(@UserId,@permission,@reason,@days)", new { ctx.UserId, permission, reason, days });
        Audit.Write(ctx, "RequestPermission", "PermissionRequest", id, "Success", permission);
        return id;
    }

    public DataTable PermissionRequests(UserContext ctx, string status = "Pending", ListPageRequest pageRequest = null)
    {
        Require(ctx, "accounts.view");
        return ListPaging.Read(Db, @"SELECT pr.Id, u.Username, s.FirstName+N' '+s.LastName FullName, pr.PermissionCode, pr.Reason, pr.DurationDays, pr.Status, pr.RequestedAt, d.Username DecidedBy, pr.DecidedAt, pr.DecisionNote
FROM dbo.PermissionRequests pr JOIN dbo.Users u ON u.Id=pr.UserId LEFT JOIN dbo.Staff s ON s.Id=u.StaffId LEFT JOIN dbo.Users d ON d.Id=pr.DecidedBy
WHERE @status IS NULL OR pr.Status=@status ORDER BY pr.RequestedAt DESC", new { status }, pageRequest, "RequestedAt", "RequestedAt DESC", true);
    }

    public void DecidePermissionRequest(UserContext ctx, int requestId, bool approve, string note)
    {
        Require(ctx, "accounts.approve", "PermissionRequest", requestId);
        Db.Tx((c,tx)=>{
            var r=c.QuerySingleOrDefault<(int UserId,string PermissionCode,int DurationDays,string Status)>("SELECT UserId,PermissionCode,DurationDays,Status FROM dbo.PermissionRequests WITH (UPDLOCK,HOLDLOCK) WHERE Id=@requestId",new{requestId},tx);
            if(r==default)throw new NotFoundException();
            if(r.Status!="Pending")throw new MedoraException("err.state",r.Status);
            if(r.UserId==ctx.UserId)throw new MedoraException("err.sameApprover");
            int? grantId=null;
            if(approve){
                CheckManagedTarget(ctx,c,tx,r.UserId);
                if(!ctx.Has(r.PermissionCode))throw new MedoraException("err.ceiling");
                if(!Catalog.AllPermissions().Contains(r.PermissionCode)||r.DurationDays is <1 or >90)throw new ValidationException();
                grantId=c.ExecuteScalar<int>(@"INSERT dbo.TemporaryGrants(UserId,PermissionCode,StartsAt,EndsAt,Reason,GrantedBy,IsDelegation) OUTPUT INSERTED.Id
VALUES(@uid,@perm,SYSUTCDATETIME(),DATEADD(day,@days,SYSUTCDATETIME()),@reason,@by,0)",new{uid=r.UserId,perm=r.PermissionCode,days=r.DurationDays,reason="Permission request #"+requestId,by=ctx.UserId},tx);
                Audit.Write(ctx,"GrantTemporary","User",r.UserId,"Success",r.PermissionCode,c,tx);
            }
            c.Execute("UPDATE dbo.PermissionRequests SET Status=@st, DecidedBy=@by, DecidedAt=SYSUTCDATETIME(), DecisionNote=@note, GrantId=@grantId WHERE Id=@requestId",new{st=approve?"Approved":"Rejected",by=ctx.UserId,note,grantId,requestId},tx);
            Audit.Write(ctx,approve?"ApprovePermissionRequest":"RejectPermissionRequest","PermissionRequest",requestId,"Success",null,c,tx);
        });
    }

    public DataTable Templates(UserContext ctx)
    {
        Require(ctx, "accounts.view");
        return Db.Table("SELECT t.Id, t.NameTr, t.NameEn, r.Code RoleCode, t.StaffType, t.OrgUnitId, t.GroupNames FROM dbo.AccountTemplates t JOIN dbo.Roles r ON r.Id=t.RoleId WHERE t.IsActive=1 ORDER BY t.NameTr");
    }

    /// <summary>Departman + görev türüne göre önerilen rol ve gruplar (hesap şablonu veya varsayılan eşleme).</summary>
    public (string RoleCode, string[] Groups) Recommend(int orgUnitId, string staffType)
    {
        var t = Db.One<(string RoleCode, string GroupNames)>("SELECT TOP 1 r.Code RoleCode, t.GroupNames FROM dbo.AccountTemplates t JOIN dbo.Roles r ON r.Id=t.RoleId WHERE t.IsActive=1 AND t.StaffType=@staffType AND (t.OrgUnitId=@orgUnitId OR t.OrgUnitId IS NULL) ORDER BY CASE WHEN t.OrgUnitId IS NULL THEN 1 ELSE 0 END", new { orgUnitId, staffType });
        if (t.RoleCode != null && RolesForUnit(orgUnitId, staffType).Contains(t.RoleCode)) return (t.RoleCode, (t.GroupNames ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var code = Db.Scalar<string>("SELECT Code FROM dbo.OrgUnits WHERE Id=@orgUnitId", new { orgUnitId }) ?? "";
        return DefaultRoleFor(code, staffType);
    }

    public static (string, string[]) DefaultRoleFor(string orgCode, string staffType) => (orgCode, staffType) switch
    {
        ("SVC-RAD", "Doctor") => ("RADIOLOGIST", new[] { "MEDORA-Radiology", "MEDORA-Doctors" }),
        ("SVC-RAD", _) => ("RAD_TECH", new[] { "MEDORA-Radiology" }),
        ("SVC-LAB", "Doctor") or ("SVC-PAT", "Doctor") => ("LAB_SPECIALIST", new[] { "MEDORA-Laboratory", "MEDORA-Doctors" }),
        ("SVC-LAB", _) or ("SVC-PAT", _) or ("SVC-KAN", _) => ("LAB_TECH", new[] { "MEDORA-Laboratory" }),
        ("SVC-ACIL", "Doctor") => ("ER_DOCTOR", new[] { "MEDORA-Doctors" }),
        ("SVC-ECZ", _) => ("PHARMACIST", new[] { "MEDORA-Pharmacy" }),
        (_, "Nurse") => ("NURSE", new[] { "MEDORA-Nurses" }),
        (_, "Doctor") => ("DOCTOR", new[] { "MEDORA-Doctors" }),
        ("ADM-BT", _) => ("IT_SUPPORT", new[] { "MEDORA-HelpDesk" }),
        ("ADM-IK", _) => ("HR_SPECIALIST", Array.Empty<string>()),
        ("ADM-MUH", _) => ("ACCOUNTANT", new[] { "MEDORA-Finance" }),
        ("ADM-FIN", _) => ("ACCOUNTANT", new[] { "MEDORA-Finance" }),
        ("ADM-SAT", _) => ("PURCHASING", Array.Empty<string>()),
        ("ADM-DEPO", _) => ("WAREHOUSE", Array.Empty<string>()),
        ("ADM-BIO", _) => ("BIOMED", Array.Empty<string>()),
        ("ADM-TEK", _) => ("TECH_SERVICES", Array.Empty<string>()),
        ("ADM-HK", _) => ("REGISTRAR", Array.Empty<string>()),
        ("ADM-HH", _) => ("PATIENT_RIGHTS", Array.Empty<string>()),
        ("ADM-KI", _) => ("COMMUNICATIONS", new[] { "MEDORA-WebAdmins" }),
        ("ADM-KAL", _) => ("QUALITY", Array.Empty<string>()),
        ("ADM-HUK", _) => ("LEGAL", Array.Empty<string>()),
        ("ADM-GUV", _) => ("SECURITY_OFFICER", Array.Empty<string>()),
        ("ADM-TEM", _) => ("CLEANING_SUPERVISOR", Array.Empty<string>()),
        ("ADM-YEM", _) => ("CAFETERIA_MANAGER", Array.Empty<string>()),
        _ => ("STAFF", Array.Empty<string>())
    };

    /// <summary>Excel toplu kullanıcı aktarımı — önizleme: hatalı satırlar ve duplicate tespiti, DB değişmez.</summary>
    public List<ImportRow> PreviewImport(UserContext ctx, Stream xlsx)
    {
        Require(ctx, "accounts.create");
        var rows = new List<ImportRow>();
        using var wb = new XLWorkbook(xlsx);
        var ws = wb.Worksheets.First();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orgs = Db.Query<(string Code, int Id)>("SELECT Code, Id FROM dbo.OrgUnits WHERE IsActive=1").ToDictionary(x => x.Code, x => x.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var r in ws.RowsUsed().Skip(1).Take(2000))
        {
            var row = new ImportRow
            {
                Line = r.RowNumber(), FirstName = r.Cell(1).GetString().Trim(), LastName = r.Cell(2).GetString().Trim(),
                DepartmentCode = r.Cell(3).GetString().Trim(), StaffType = r.Cell(4).GetString().Trim(), RoleCode = r.Cell(5).GetString().Trim(), Title = r.Cell(6).GetString().Trim()
            };
            try
            {
                if (row.FirstName.Length == 0 || row.LastName.Length == 0) row.Error = "Ad/soyad boş";
                else if (!orgs.ContainsKey(row.DepartmentCode)) row.Error = "Departman kodu bulunamadı";
                else if (row.StaffType is not ("Doctor" or "Nurse" or "Technician" or "Pharmacist" or "Administrative" or "Support" or "IT" or "Executive")) row.Error = "Personel türü geçersiz";
                else
                {
                    if (string.IsNullOrEmpty(row.RoleCode)) row.RoleCode = DefaultRoleFor(row.DepartmentCode.ToUpperInvariant(), row.StaffType).Item1;
                    var role = Catalog.Role(row.RoleCode);
                    if (role == null || role.IsSuperAdmin || role.IsPatient) row.Error = "Rol geçersiz";
                    else if (!ctx.IsSuperAdmin && role.Ceiling > ctx.Ceiling) row.Error = "Rol yetki tavanınızı aşıyor";
                    else
                    {
                        var key = UsernamePolicy.Suggest(row.FirstName, row.LastName);
                        var candidate = key; int n = 2;
                        while (seen.Contains(candidate)) candidate = key + n++;
                        row.SuggestedUsername = UsernamePolicy.MakeUnique(candidate, u => seen.Contains(u) || Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE Username=@u", new { u }) > 0);
                        seen.Add(row.SuggestedUsername);
                        var dup = Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Staff s WHERE s.FirstName=@FirstName AND s.LastName=@LastName AND s.OrgUnitId=@org AND s.Status<>N'Left'", new { row.FirstName, row.LastName, org = orgs[row.DepartmentCode] });
                        if (dup > 0) row.Error = "Aynı ad-soyad bu departmanda zaten kayıtlı (olası duplicate)";
                    }
                }
            }
            catch (Exception ex) { row.Error = ex.Message; }
            rows.Add(row);
        }
        Audit.Write(ctx, "PreviewImport", "User", null, "Success", $"{rows.Count} satır, {rows.Count(x => !x.IsValid)} hatalı");
        return rows;
    }

    public List<CreatedAccount> CommitImport(UserContext ctx, IEnumerable<ImportRow> rows)
    {
        Require(ctx, "accounts.create");
        var created = new List<CreatedAccount>();
        foreach (var r in rows.Where(r => r.IsValid))
        {
            var org = Db.Scalar<int>("SELECT Id FROM dbo.OrgUnits WHERE Code=@c", new { c = r.DepartmentCode });
            created.Add(CreateStaffAccount(ctx, new NewStaffAccount
            {
                FirstName = r.FirstName, LastName = r.LastName, StaffType = r.StaffType, OrgUnitId = org, RoleCode = r.RoleCode,
                TitleTr = r.Title, TitleEn = r.Title, Groups = DefaultRoleFor(r.DepartmentCode.ToUpperInvariant(), r.StaffType).Item2
            }));
        }
        return created;
    }

    // ---- Organizasyon birimi yönetimi ----
    public int CreateOrgUnit(UserContext ctx, int parentId, string code, string nameTr, string nameEn, string unitType)
    {
        Require(ctx, "accounts.edit", "OrgUnit");
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(nameTr) || unitType is not ("Folder" or "Clinical" or "Service" or "Administrative")) throw new ValidationException();
        try
        {
            var id = Db.Scalar<int>("INSERT dbo.OrgUnits(ParentId,Code,NameTr,NameEn,UnitType) OUTPUT INSERTED.Id VALUES(@parentId,@code,@nameTr,@nameEn,@unitType)",
                new { parentId, code = code.Trim().ToUpperInvariant(), nameTr = nameTr.Trim(), nameEn = string.IsNullOrWhiteSpace(nameEn) ? nameTr.Trim() : nameEn.Trim(), unitType });
            Audit.Write(ctx, "CreateOrgUnit", "OrgUnit", id);
            return id;
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.duplicate"); }
    }

    public void UpdateOrgUnit(UserContext ctx, int id, string nameTr, string nameEn, int? parentId, int? managerStaffId, bool isActive)
    {
        Require(ctx, "accounts.edit", "OrgUnit", id);
        if (parentId == id) throw new ValidationException();
        Db.Tx((c, tx) =>
        {
            if (parentId.HasValue)
            {
                // döngü engeli: yeni üst birim, bu birimin altında olamaz
                var cycle = c.ExecuteScalar<int>(@"WITH T AS (SELECT Id FROM dbo.OrgUnits WHERE Id=@id UNION ALL SELECT o.Id FROM dbo.OrgUnits o JOIN T ON o.ParentId=T.Id)
SELECT COUNT(*) FROM T WHERE Id=@parentId OPTION (MAXRECURSION 50)", new { id, parentId }, tx);
                if (cycle > 0) throw new ValidationException();
            }
            if (!isActive && c.ExecuteScalar<string>("SELECT UnitType FROM dbo.OrgUnits WHERE Id=@id", new { id }, tx) == "Root") throw new ValidationException();
            var n = c.Execute("UPDATE dbo.OrgUnits SET NameTr=@nameTr, NameEn=@nameEn, ParentId=COALESCE(@parentId,ParentId), ManagerStaffId=@managerStaffId, IsActive=@isActive WHERE Id=@id AND UnitType<>N'Root' OR (Id=@id AND @parentId IS NULL)",
                new { id, nameTr, nameEn, parentId, managerStaffId, isActive }, tx);
            if (n == 0) throw new NotFoundException();
            Audit.Write(ctx, "UpdateOrgUnit", "OrgUnit", id, "Success", null, c, tx);
        });
    }
}
