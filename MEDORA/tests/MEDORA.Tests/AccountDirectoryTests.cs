using System.Data;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Tests;

[Collection("db")]
public sealed class AccountDirectoryTests
{
    private readonly TestEnv E;
    public AccountDirectoryTests(TestEnv env) { E=env; }

    [Fact]
    public void Batch_group_changes_are_atomic_and_recorded()
    {
        var u=E.Staff("directorygroup","NURSE","Nurse","SVC-SERV");var admin=E.Admin;
        var groups=E.S.Accounts.Groups(admin);
        int gid=(int)groups.Rows.Cast<DataRow>().First(r=>(bool)r["IsActive"])["Id"];
        bool initial=E.S.Accounts.UserGroups(admin,u.UserId).Rows.Cast<DataRow>().Any(r=>(int)r["Id"]==gid);
        Assert.Throws<ValidationException>(()=>E.S.Accounts.SetGroupMemberships(admin,u.UserId,new Dictionary<int,bool>{{gid,!initial},{-1,true}}));
        Assert.Equal(initial,E.S.Accounts.UserGroups(admin,u.UserId).Rows.Cast<DataRow>().Any(r=>(int)r["Id"]==gid));
        E.S.Accounts.SetGroupMemberships(admin,u.UserId,new Dictionary<int,bool>{{gid,!initial}});
        Assert.Equal(!initial,E.S.Accounts.UserGroups(admin,u.UserId).Rows.Cast<DataRow>().Any(r=>(int)r["Id"]==gid));
        Assert.Contains(E.S.Accounts.AccountHistory(admin,u.UserId).Rows.Cast<DataRow>(),r=>(string)r["Action"]==(!initial?"AddToGroup":"RemoveFromGroup"));
        E.S.Accounts.SetGroupMemberships(admin,u.UserId,new Dictionary<int,bool>{{gid,initial}});
    }

    [Fact]
    public void Account_session_can_be_ended_and_superadmin_is_protected()
    {
        var u=E.Staff("directorysession","NURSE","Nurse","SVC-SERV");var admin=E.Admin;
        var sid=Guid.NewGuid();E.S.Db.Exec("INSERT dbo.Sessions(Id,UserId,Client) VALUES(@sid,@uid,N'Desktop')",new{sid,uid=u.UserId});
        E.S.Accounts.EndUserSessions(admin,u.UserId);
        Assert.Equal("AdminRevoked",E.S.Db.Scalar<string>("SELECT EndReason FROM dbo.Sessions WHERE Id=@sid",new{sid}));
        Assert.Throws<ForbiddenException>(()=>E.S.Accounts.EndUserSessions(E.Nurse,u.UserId));
        Assert.Throws<MedoraException>(()=>E.S.Accounts.EndUserSessions(admin,admin.UserId));
    }

    [Fact]
    public void Unit_transfer_removes_previous_access_and_preserves_identity()
    {
        var admin=E.Admin;var u=E.Staff("directorytransfer","NURSE","Nurse","SVC-SERV");
        E.S.Accounts.SetPermanentPermission(admin,u.UserId,"finance.view","Allow");
        E.S.Accounts.MoveToOrgUnit(admin,u.UserId,E.Org("SVC-ACIL"),"NURSE");
        var after=E.S.Auth.LoadContext(u.UserId,Guid.Empty,"Test","test",null);
        Assert.Equal(u.Username,after.Username);Assert.Equal("SVC-ACIL",after.OrgUnitCode);Assert.False(after.Has("finance.view"));
        Assert.Empty(E.S.Accounts.PermissionOverrides(admin,u.UserId).Rows.Cast<DataRow>());
    }
}
