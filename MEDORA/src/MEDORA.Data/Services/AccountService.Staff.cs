using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

public sealed partial class AccountService
{
    /// <summary>İK'nın işe giriş kaydı açtığı (Pending) personel için hesap oluşturur; bağlı işe giriş talebi kapanışa hazır hale gelir.</summary>
    public CreatedAccount CreateAccountForStaff(UserContext ctx, int staffId, string roleCode, string[] groups = null)
    {
        Require(ctx, "accounts.create", "Staff", staffId);
        CheckRoleGrant(ctx, roleCode);
        var pwd = PasswordGenerator.Temporary();
        var hash = PasswordHasher.Hash(pwd);
        return Db.Tx((c, tx) =>
        {
            var s = c.QueryFirstOrDefault<(string FirstName, string LastName, string Status, string SicilNo)>("SELECT FirstName, LastName, Status, SicilNo FROM dbo.Staff WITH (UPDLOCK) WHERE Id=@staffId", new { staffId }, tx);
            if (s.FirstName == null) throw new NotFoundException();
            if (s.Status == "Left") throw new MedoraException("err.state", s.Status);
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE StaffId=@staffId", new { staffId }, tx) > 0) throw new MedoraException("err.duplicate");
            var staff=c.QuerySingle<(int OrgId,string StaffType)>("SELECT OrgUnitId,StaffType FROM dbo.Staff WHERE Id=@staffId",new{staffId},tx);
            if(!RolesForUnit(staff.OrgId,staff.StaffType).Contains(roleCode))throw new ValidationException("err.validation","RoleCode");
            var username = SuggestUsername(s.FirstName, s.LastName, c, tx);
            var email = UsernamePolicy.EmailFor(username, EmailDomain);
            var userId = c.ExecuteScalar<int>(@"INSERT dbo.Users(UserType,Username,Email,PasswordHash,PasswordSalt,PasswordIterations,RoleId,StaffId,MustChangePassword,CreatedBy)
OUTPUT INSERTED.Id VALUES(N'Staff',@username,@email,@Hash,@Salt,@Iterations,(SELECT Id FROM dbo.Roles WHERE Code=@roleCode),@staffId,1,@by)",
                new { username, email, hash.Hash, hash.Salt, hash.Iterations, roleCode, staffId, by = ctx.UserId }, tx);
            foreach(var g in (groups??Array.Empty<string>()).Distinct()){
                var gid=c.QuerySingleOrDefault<int?>("SELECT Id FROM dbo.SecurityGroups WHERE Name=@g AND IsActive=1",new{g},tx);
                if(!gid.HasValue)throw new ValidationException();
                if(!ctx.IsSuperAdmin&&c.Query<string>("SELECT PermissionCode FROM dbo.GroupPermissions WHERE GroupId=@gid",new{gid},tx).Any(p=>!ctx.Has(p)))throw new MedoraException("err.ceiling");
                c.Execute("INSERT dbo.GroupMembers(GroupId,UserId,AddedBy) VALUES(@gid,@userId,@by)",new{gid,userId,by=ctx.UserId},tx);
            }
            c.Execute("UPDATE dbo.Staff SET Status=N'Active' WHERE Id=@staffId AND Status=N'Pending'", new { staffId }, tx);
            c.Execute(@"INSERT dbo.TicketComments(TicketId,UserId,Text,IsSystem) SELECT t.Id, @by, N'Kullanıcı hesabı oluşturuldu: '+@username, 1 FROM dbo.Tickets t
WHERE t.RelatedStaffId=@staffId AND t.Category=N'Onboarding' AND t.Status IN (N'Open',N'InProgress')", new { by = ctx.UserId, username, staffId }, tx);
            Audit.Write(ctx, "CreateAccount", "User", userId, "Success", $"{username} / {roleCode}", c, tx);
            return new CreatedAccount { UserId = userId, StaffId = staffId, Username = username, Email = email, TempPassword = pwd, SicilNo = s.SicilNo };
        });
    }

    public CreatedAccount CreateAccountForExistingStaff(UserContext ctx, int staffId, string roleCode = null)
    {
        Require(ctx,"accounts.create","Staff",staffId);
        var staff=Db.One<(int OrgUnitId,string StaffType)>("SELECT OrgUnitId,StaffType FROM dbo.Staff WHERE Id=@staffId AND Status IN(N'Pending',N'Active')",new {staffId});
        if(staff.OrgUnitId==0) throw new NotFoundException();
        var recommended=Recommend(staff.OrgUnitId,staff.StaffType);
        var allowed=RolesForUnit(staff.OrgUnitId,staff.StaffType);
        var chosen=string.IsNullOrWhiteSpace(roleCode)?(allowed.Contains(recommended.RoleCode)?recommended.RoleCode:allowed.FirstOrDefault()):roleCode;
        if(chosen==null||!allowed.Contains(chosen)) throw new ValidationException("err.validation","RoleCode");
        // Şablondan rol önerisi kullanılır; grup ekleme ayrı yetkili işlem olarak kalır.
        return CreateAccountForStaff(ctx,staffId,chosen);
    }

    public System.Data.DataTable StaffWithoutAccount(UserContext ctx)
    {
        Require(ctx, "accounts.create");
        return Db.Table(@"SELECT s.Id, s.SicilNo, s.FirstName, s.LastName, s.StaffType, o.Code OrgCode, o.NameTr OrgName, s.Status FROM dbo.Staff s JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId
WHERE s.Status IN (N'Pending',N'Active') AND NOT EXISTS (SELECT 1 FROM dbo.Users u WHERE u.StaffId=s.Id) ORDER BY s.CreatedAt DESC");
    }
}
