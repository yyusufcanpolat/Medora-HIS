using MEDORA.Data.Setup;
using Xunit;

namespace MEDORA.Tests;

public sealed class LocalDbVersionPolicyTests
{
    [Fact]
    public void Installed_versions_are_read_from_localdb_output()
    {
        var output = "Microsoft SQL Server 2014 (12.0.6024.0)\r\n" +
            "Microsoft SQL Server 2019 (15.0.4382.1)\r\n" +
            "Microsoft SQL Server 2025 (17.0.4025.3)\r\n";
        Assert.Equal(new[] { 12, 15, 17 }, LocalDb.ParseInstalledMajors(output));
        Assert.Equal(17, LocalDb.SelectProjectMajor(LocalDb.ParseInstalledMajors(output), null, false));
    }

    [Fact]
    public void Fresh_projects_prefer_2022_and_fall_back_to_2025()
    {
        Assert.Equal(16, LocalDb.SelectProjectMajor(new[] { 16, 17 }, null, false));
        Assert.Equal(16, LocalDb.SelectProjectMajor(new[] { 16 }, null, false));
        Assert.Equal(17, LocalDb.SelectProjectMajor(new[] { 17 }, null, false));
        Assert.Throws<InvalidOperationException>(() => LocalDb.SelectProjectMajor(new[] { 12, 15 }, null, false));
    }

    [Fact]
    public void Existing_database_engine_is_preserved()
    {
        Assert.Equal(17, LocalDb.SelectProjectMajor(new[] { 16, 17 }, 17, true));
        Assert.Equal(16, LocalDb.SelectProjectMajor(new[] { 16, 17 }, 16, true));
        Assert.Throws<InvalidOperationException>(() => LocalDb.SelectProjectMajor(new[] { 16 }, 17, true));
        Assert.Throws<InvalidOperationException>(() => LocalDb.SelectProjectMajor(new[] { 17 }, 16, true));
        Assert.Throws<InvalidOperationException>(() => LocalDb.SelectProjectMajor(new[] { 17 }, null, true));
        Assert.Equal(16, LocalDb.SelectProjectMajor(new[] { 16, 17 }, null, true));
    }
}
