using MEDORA.Data.Infrastructure;
using MEDORA.Data.Setup;
using Xunit;

namespace MEDORA.Tests;

public sealed class FreshProjectIdentityTests
{
    [Fact]
    public void Fresh_package_uses_new_identity_but_existing_data_does_not()
    {
        var root = Path.Combine(Path.GetTempPath(), "medora-fresh-" + Guid.NewGuid().ToString("N"));
        try
        {
            var dir = Path.Combine(root, "config");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir,"medora.settings.json");
            new MedoraConfig { ProjectDatabase=true, Database="medoraDB", DataDirectory="../data" }.Save(path);
            var cfg = MedoraConfig.Load(path);
            var legacy = cfg.EffectiveServer;
            ProjectDatabaseFiles.InitializeFreshIdentity(cfg);
            Assert.NotEqual(legacy, cfg.EffectiveServer);
            var current = cfg.EffectiveServer;
            ProjectDatabaseFiles.InitializeFreshIdentity(cfg);
            Assert.Equal(current, cfg.EffectiveServer);
            Assert.Equal(current, MedoraConfig.Load(path).EffectiveServer);
            // If legacy database exists, it must not receive a fresh identity.
            File.Delete(cfg.ProjectIdentityPath);
            File.WriteAllText(cfg.ProjectMdf,"placeholder");
            ProjectDatabaseFiles.InitializeFreshIdentity(cfg);
            Assert.Equal(legacy,cfg.EffectiveServer);
            Assert.False(File.Exists(cfg.ProjectIdentityPath));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }
}
