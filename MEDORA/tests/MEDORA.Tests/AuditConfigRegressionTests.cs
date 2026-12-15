using MEDORA.Data.Infrastructure;
using Xunit;

namespace MEDORA.Tests;

public sealed class AuditConfigRegressionTests
{
    [Fact]
    public void Trusted_certificate_option_survives_save_and_reload()
    {
        var path = Path.Combine(Path.GetTempPath(), "medora-cfg-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            new MedoraConfig { RequireTrustedSqlCertificate = true }.Save(path);
            var cfg = MedoraConfig.Load(path);
            Assert.True(cfg.RequireTrustedSqlCertificate);
            var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cfg.ConnectionString());
            Assert.False(builder.TrustServerCertificate);
        }
        finally { File.Delete(path); }
    }
}
