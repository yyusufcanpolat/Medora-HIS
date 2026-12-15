using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;
using Xunit;

namespace MEDORA.Tests;

public sealed class ProjectDatabaseConfigTests
{
    [Fact]
    public void Project_database_location_follows_config_and_copies_are_isolated()
    {
        var root = Path.Combine(Path.GetTempPath(), "medora-path-" + Guid.NewGuid().ToString("N"));
        try
        {
            MedoraConfig Make(string folder)
            {
                var dir = Path.Combine(root, folder, "config");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "medora.settings.json");
                new MedoraConfig { ProjectDatabase = true, Database = "medoraDB" }.Save(path);
                return MedoraConfig.Load(path);
            }
            var first = Make("Eski konum"); var second = Make("Yeni konum");
            Assert.Equal(Path.Combine(root, "Eski konum", "Database", "medoraDB.mdf"), first.ProjectMdf);
            Assert.Equal(Path.Combine(root, "Yeni konum", "Database", "medoraDB_log.ldf"), second.ProjectLdf);
            Assert.Equal(Path.Combine(root, "Yeni konum", "data"), second.ResolvedDataDirectory);
            Assert.NotEqual(first.EffectiveServer, second.EffectiveServer);
            Assert.Equal(first.EffectiveServer, MedoraConfig.Load(first.SourcePath).EffectiveServer);
            var b = new SqlConnectionStringBuilder(second.ConnectionString());
            Assert.Equal("medoraDB", b.InitialCatalog);
            Assert.Equal(second.EffectiveServer, b.DataSource);
            Assert.True(b.IntegratedSecurity);
            Assert.Equal("master", new SqlConnectionStringBuilder(second.ConnectionString("master")).InitialCatalog);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
