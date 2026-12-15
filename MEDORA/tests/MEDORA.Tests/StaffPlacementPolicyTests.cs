using MEDORA.Data.Services;
using MEDORA.Data.Infrastructure;
using Xunit;

namespace MEDORA.Tests;

public sealed class StaffPlacementPolicyTests
{
    [Fact]
    public void Pharmacy_and_it_are_never_interchangeable()
    {
        Assert.Equal(new[] { "PHARMACIST" }, AccountService.RolesForOrgCode("SVC-ECZ", "Pharmacist"));
        Assert.Empty(AccountService.RolesForOrgCode("ADM-BT", "Pharmacist"));
        Assert.Empty(AccountService.RolesForOrgCode("SVC-ECZ", "IT"));
        Assert.Contains("IT_MANAGER", AccountService.RolesForOrgCode("ADM-BT", "IT"));
    }
    [Fact]
    public void Clinical_and_administrative_roles_are_separate()
    {
        Assert.Equal(new[] { "SURGEON" }, AccountService.RolesForOrgCode("CLN-GCER", "Doctor"));
        Assert.Equal(new[] { "DOCTOR" }, AccountService.RolesForOrgCode("CLN-KARD", "Doctor"));
        Assert.Empty(AccountService.RolesForOrgCode("CLN-KARD", "IT"));
        Assert.Empty(AccountService.RolesForOrgCode(null, "Doctor"));
        Assert.False(AccountService.CanAssignRole(new UserContext { IsSuperAdmin = true }, "SUPER_ADMIN"));
        Assert.False(AccountService.CanAssignRole(new UserContext { Ceiling = 10 }, "IT_MANAGER"));
    }
}
