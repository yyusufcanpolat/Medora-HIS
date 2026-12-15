using MEDORA.Data.Infrastructure;
using MEDORA.Data.Workspace;

namespace MEDORA.Tests;

public class NavigationSearchTests
{
    [Fact]
    public void Turkish_text_is_case_and_accent_insensitive()
    {
        Assert.Equal("hesap olusturma", NavigationSearch.Normalize("  HESAP OLUŞTURMA  "));
        Assert.Equal("siramatik", NavigationSearch.Normalize("Sıramatik"));
    }

    [Fact]
    public void Account_creation_synonym_opens_the_real_catalog_form()
    {
        var admin = UserContext.System();
        var hit = NavigationSearch.Find(admin, "hesap oluşturma", "tr").First();
        Assert.Equal("accounts", hit.Module);
        Assert.Equal("createAccount", hit.Action);
        Assert.True(hit.OpensForm);
    }

    [Fact]
    public void Search_never_lists_an_action_without_its_permission()
    {
        var u = new UserContext { Permissions = new() { "patients.view", "accounts.view" } };
        Assert.Contains(NavigationSearch.Find(u, "hastalar", "tr"), h => h.View == "patients" && h.Action == null);
        Assert.DoesNotContain(NavigationSearch.Find(u, "hesap", "tr"), h => h.Action == "createAccount");
        Assert.DoesNotContain(NavigationSearch.Find(u, "hasta", "tr"), h => h.Action == "registerPatient");
        u.DisabledModules.Add("patients");
        Assert.DoesNotContain(NavigationSearch.Find(u, "hasta", "tr"), h => h.Module == "patients");
    }

    [Fact]
    public void Local_search_only_returns_its_module_and_row_actions_are_not_direct()
    {
        var u = UserContext.System();
        var hits = NavigationSearch.Find(u, "hasta", "tr", "patients");
        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.Equal("patients", h.Module));
        Assert.Contains(hits, h => h.Action == "requestPatientRemoval" && !h.OpensForm);
    }

    [Fact]
    public void English_and_group_navigation_are_available_without_raw_codes()
    {
        var u = UserContext.System();
        Assert.Contains(NavigationSearch.Find(u, "create account", "en"), h => h.Action == "createAccount");
        Assert.Contains(NavigationSearch.Find(u, "security mail groups", "en", "accounts"), h => h.Section == "groups");
    }
}
