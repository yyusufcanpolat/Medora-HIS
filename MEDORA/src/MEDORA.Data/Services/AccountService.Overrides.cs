using System.Data;
using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
namespace MEDORA.Data.Services;
public sealed partial class AccountService
{
    public void SetPermanentPermission(UserContext ctx, int userId, string permission, string mode) =>
        SetPermanentPermissions(ctx, userId, new Dictionary<string,string> { [permission] = mode });

    // Atomic bulk update: only changed cells are persisted, role/group inheritance is preserved for untouched cells.
    public void SetPermanentPermissions(UserContext ctx, int userId, IReadOnlyDictionary<string,string> changes)
    {
        Require(ctx, "accounts.approve", "User", userId);
        if (!ctx.IsSuperAdmin) throw new ForbiddenException("accounts.approve");
        if (ctx.UserId == userId) throw new MedoraException("err.superAdmin.protect");
        var known = Catalog.AllPermissions().ToHashSet();
        if (changes.Any(x => !known.Contains(x.Key) || x.Value is not ("Allow" or "Deny" or "Inherit"))) throw new ValidationException();
        if (changes.Count == 0) return;
        Db.Tx((c,tx) => {
            var t = Target(c,tx,userId);
            if (t.IsSuperAdmin) throw new MedoraException("err.superAdmin.protect");
            if (t.UserType != "Staff") throw new ForbiddenException("accounts.approve");
            foreach (var change in changes)
            {
                var permission=change.Key; var mode=change.Value;
                c.Execute("DELETE dbo.UserPermissionOverrides WHERE UserId=@userId AND PermissionCode=@permission",new {userId,permission},tx);
                if (mode != "Inherit") c.Execute("INSERT dbo.UserPermissionOverrides(UserId,PermissionCode,Allowed,ChangedBy) VALUES(@userId,@permission,@allowed,@by)",new {userId,permission,allowed=mode=="Allow",by=ctx.UserId},tx);
                Audit.Write(ctx,"SetPermanentPermission","User",userId,"Success",permission+":"+mode,c,tx);
            }
            c.Execute("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(),EndReason=N'PermissionChanged' WHERE UserId=@userId AND EndedAt IS NULL",new {userId},tx);
        });
    }

    public DataTable PermissionOverrides(UserContext ctx,int userId)
    {
        Require(ctx,"accounts.view");
        return Db.Table("SELECT PermissionCode,Allowed,ChangedAt FROM dbo.UserPermissionOverrides WHERE UserId=@userId ORDER BY PermissionCode",new {userId});
    }
    public string[] RolesForUnit(int orgId, string staffType = null)
    {
        var code = Db.Scalar<string>("SELECT Code FROM dbo.OrgUnits WHERE Id=@orgId AND IsActive=1",new {orgId}) ?? "";
        return RolesForOrgCode(code, staffType);
    }

    public static string[] RolesForOrgCode(string code, string staffType = null)
    {
        string[] roles = (code ?? "") switch {
            "ADM-BT" => new[]{"IT_MANAGER","IT_SPECIALIST","IT_SUPPORT"},
            "ADM-IK" => new[]{"HR_MANAGER","HR_SPECIALIST"},
            "ADM-MUH" or "ADM-FIN" => new[]{"ACCOUNTANT","FINANCE_MANAGER"},
            "ADM-SAT" => new[]{"PURCHASING"}, "ADM-DEPO" => new[]{"WAREHOUSE"},
            "ADM-BAS" => new[]{"CHIEF_PHYSICIAN"}, "ADM-GM" => new[]{"GENERAL_MANAGER","AUDITOR"},
            "ADM-BIO" => new[]{"BIOMED"}, "ADM-TEK" => new[]{"TECH_SERVICES","STAFF"},
            "ADM-HK" => new[]{"REGISTRAR","SUPPORT_AGENT"}, "ADM-HH" => new[]{"PATIENT_RIGHTS","SUPPORT_AGENT"},
            "ADM-KI" => new[]{"COMMUNICATIONS","WEB_ADMIN","SUPPORT_AGENT"}, "ADM-KAL" => new[]{"QUALITY","AUDITOR"},
            "ADM-HUK" => new[]{"LEGAL"}, "ADM-GUV" => new[]{"SECURITY_OFFICER"}, "ADM-TEM" => new[]{"CLEANING_SUPERVISOR","STAFF"}, "ADM-YEM" => new[]{"CAFETERIA_MANAGER"},
            "SVC-RAD" => new[]{"RADIOLOGIST","RAD_TECH"}, "SVC-LAB" or "SVC-PAT" or "SVC-KAN" => new[]{"LAB_SPECIALIST","LAB_TECH"},
            "SVC-ECZ" => new[]{"PHARMACIST"}, "SVC-ACIL" => new[]{"ER_DOCTOR","NURSE","HEAD_NURSE","REGISTRAR"},
            "SVC-AMEL" => new[]{"SURGEON","NURSE","HEAD_NURSE"},
            "SVC-STER" => new[]{"NURSE","HEAD_NURSE","STAFF"},
            _ when code != null && code.StartsWith("CLN-") => new[]{new[]{"GCER","ORT","BSC","KVC","GCR","PLS","CCER","URO","KBB","GOZ","KAD"}.Contains(code[4..]) ? "SURGEON" : "DOCTOR","NURSE","HEAD_NURSE","REGISTRAR"},
            _ when code != null && code.StartsWith("SVC-") => new[]{"DOCTOR","NURSE","HEAD_NURSE","STAFF"},
            _ => Array.Empty<string>() };
        return roles.Where(r => staffType == null || Catalog.Role(r)?.StaffType == staffType).ToArray();
    }

    public static bool CanAssignRole(UserContext ctx, string code)
    {
        var role = Catalog.Role(code);
        return ctx != null && role != null && !role.IsSuperAdmin && !role.IsPatient &&
            (ctx.IsSuperAdmin || (role.Ceiling <= ctx.Ceiling && !role.Permissions.Any(p =>
                (p.StartsWith("accounts") || p.StartsWith("system")) && !ctx.Has(p))));
    }

    public (int Id, string Code)[] PlacementUnits(UserContext ctx, string staffType, bool checkGrant = true)
    {
        if (ctx == null || !(ctx.Has("accounts.create") || ctx.Has("accounts.edit") || ctx.Has("hr.create")))
            throw new ForbiddenException("accounts.create");
        if (string.IsNullOrWhiteSpace(staffType)) return Array.Empty<(int, string)>();
        return Db.Query<(int Id, string Code)>("SELECT Id,Code FROM dbo.OrgUnits WHERE IsActive=1 AND UnitType NOT IN(N'Root',N'Folder') ORDER BY SortOrder,Code")
            .Where(u => RolesForOrgCode(u.Code, staffType).Any(r => !checkGrant || CanAssignRole(ctx,r))).ToArray();
    }

    public int[] PlacementSpecialties(int orgUnitId)
    {
        return Db.Query<int>("SELECT Id FROM dbo.Specialties WHERE IsActive=1 AND OrgUnitId=@orgUnitId ORDER BY SortOrder", new {orgUnitId}).ToArray();
    }

    public (int OrgUnitId, string StaffType) ExistingStaffPlacement(UserContext ctx, int staffId)
    {
        Require(ctx,"accounts.create","Staff",staffId);
        var row = Db.One<(int OrgUnitId,string StaffType)>("SELECT OrgUnitId,StaffType FROM dbo.Staff WHERE Id=@staffId AND Status IN(N'Pending',N'Active') AND NOT EXISTS(SELECT 1 FROM dbo.Users WHERE StaffId=@staffId)",new {staffId});
        if (row.OrgUnitId == 0) throw new NotFoundException();
        return row;
    }
}
