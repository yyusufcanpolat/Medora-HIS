using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed partial class AccountService
{
    // Do not allow delegated administrators to manage accounts above their own authority.
    private void CheckManagedTarget(UserContext ctx, SqlConnection c, SqlTransaction tx, int userId)
    {
        if(userId==ctx.UserId) throw new MedoraException("err.selfElevation");
        var t=c.QuerySingleOrDefault<(bool IsSuperAdmin,string UserType,int Ceiling)>(@"SELECT u.IsSuperAdmin,u.UserType,r.CeilingLevel FROM dbo.Users u WITH (UPDLOCK) JOIN dbo.Roles r ON r.Id=u.RoleId WHERE u.Id=@userId",new{userId},tx);
        if(t==default) throw new NotFoundException();
        if(t.IsSuperAdmin) throw new MedoraException("err.superAdmin.protect");
        if(t.UserType!="Staff") throw new ValidationException();
        if(!ctx.IsSuperAdmin && t.Ceiling>=ctx.Ceiling) throw new MedoraException("err.ceiling");
    }

    public void SetGroupMemberships(UserContext ctx,int userId,IReadOnlyDictionary<int,bool> changes)
    {
        Require(ctx,"accounts.edit","User",userId);
        if(changes.Count==0)return;
        Db.Tx((c,tx)=>{
            CheckManagedTarget(ctx,c,tx,userId);
            foreach(var change in changes)
            {
                var groupId=change.Key;var member=change.Value;
                var active=c.QuerySingleOrDefault<bool?>("SELECT IsActive FROM dbo.SecurityGroups WITH (UPDLOCK) WHERE Id=@groupId",new{groupId},tx);
                if(!active.HasValue || member&&!active.Value)throw new ValidationException();
                var perms=c.Query<string>("SELECT PermissionCode FROM dbo.GroupPermissions WHERE GroupId=@groupId",new{groupId},tx);
                if(member&&!ctx.IsSuperAdmin&&perms.Any(p=>!ctx.Has(p)))throw new MedoraException("err.ceiling");
                int n=member?c.Execute("IF NOT EXISTS(SELECT 1 FROM dbo.GroupMembers WHERE GroupId=@groupId AND UserId=@userId) INSERT dbo.GroupMembers(GroupId,UserId,AddedBy) VALUES(@groupId,@userId,@by)",new{groupId,userId,by=ctx.UserId},tx):c.Execute("DELETE dbo.GroupMembers WHERE GroupId=@groupId AND UserId=@userId",new{groupId,userId},tx);
                if(n>0)Audit.Write(ctx,member?"AddToGroup":"RemoveFromGroup","User",userId,"Success","group:"+groupId,c,tx);
            }
            c.Execute("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(),EndReason=N'GroupChanged' WHERE UserId=@userId AND EndedAt IS NULL",new{userId},tx);
        });
    }

    public void EndUserSessions(UserContext ctx,int userId)
    {
        Require(ctx,"accounts.approve","User",userId);
        Db.Tx((c,tx)=>{
            CheckManagedTarget(ctx,c,tx,userId);
            var n=c.Execute("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(),EndReason=N'AdminRevoked' WHERE UserId=@userId AND EndedAt IS NULL",new{userId},tx);
            Audit.Write(ctx,"EndUserSessions","User",userId,"Success",n.ToString(),c,tx);
        });
    }

    public DataTable AccountHistory(UserContext ctx,int userId)
    {
        Require(ctx,"accounts.view","User",userId);
        return Db.Table("SELECT TOP (200) At,Username,Action,Result,Detail FROM dbo.AuditLog WHERE EntityType=N'User' AND EntityId=@id ORDER BY Id DESC",new{id=userId.ToString()});
    }
}
