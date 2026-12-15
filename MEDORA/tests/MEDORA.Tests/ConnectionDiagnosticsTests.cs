using MEDORA.Data.Infrastructure;
using MEDORA.Data.Setup;
using Microsoft.Data.SqlClient;
using Xunit;

namespace MEDORA.Tests;

/// <summary>Başlangıç bağlantı hatalarının gerçek SQL Server yanıtlarıyla sınıflandırılması.</summary>
[Collection("db")]
public class ConnectionDiagnosticsTests
{
    private readonly TestEnv E;
    public ConnectionDiagnosticsTests(TestEnv env) { E = env; }

    private static ConnectionReport Try(MedoraConfig cfg)
    {
        try { using var c = new SqlConnection(cfg.ConnectionString()); c.Open(); return ConnectionDiagnostics.Diagnose(cfg, null); }
        catch (Exception ex) { return ConnectionDiagnostics.Diagnose(cfg, ex); }
    }

    private MedoraConfig Cfg(string server, string db) { var c = MedoraConfig.Load(); c.Server = server; c.Database = db; c.ConnectTimeoutSeconds = 3; return c; }

    [Fact]
    public void LocalDb_server_names_are_recognized()
    {
        Assert.True(LocalDb.IsLocalDb(@"(localdb)\MSSQLLocalDB"));
        Assert.True(LocalDb.IsLocalDb(@"(LocalDB)\Ozel"));
        Assert.False(LocalDb.IsLocalDb(@".\SQLEXPRESS"));
        Assert.False(LocalDb.IsLocalDb("localhost"));
        Assert.Equal("MSSQLLocalDB", LocalDb.InstanceName(@"(localdb)\MSSQLLocalDB"));
        Assert.Equal("MSSQLLocalDB", LocalDb.InstanceName("(localdb)"));
        Assert.Null(LocalDb.InstanceName("localhost"));
        if (!OperatingSystem.IsWindows()) Assert.Null(LocalDb.EnsureStarted(@"(localdb)\MSSQLLocalDB")); // Windows dışında hiçbir şey yapılmaz
        Assert.Null(LocalDb.EnsureStarted(".\\SQLEXPRESS"));
    }

    [Fact]
    public void Missing_database_wrong_server_and_rejected_login_are_told_apart()
    {
        var noDb = Try(Cfg(E.Config.Server, "MEDORA_TestYokBoyleBirVeritabani"));
        Assert.Equal(ConnectionProblem.DatabaseMissing, noDb.Problem);
        Assert.Contains(4060, noDb.SqlNumbers);

        var badServer = Try(Cfg("127.0.0.1,1", "MEDORA"));
        Assert.Equal(ConnectionProblem.ServerNotFound, badServer.Problem);

        var old = Environment.GetEnvironmentVariable("MEDORA_SQL_PASSWORD");
        try
        {
            Environment.SetEnvironmentVariable("MEDORA_SQL_PASSWORD", "yanlis-parola-xyz");
            var login = Try(Cfg(E.Config.Server, E.Config.Database));
            Assert.Equal(ConnectionProblem.LoginFailed, login.Problem);
            Assert.DoesNotContain(login.LogLines(), l => l.Contains("yanlis-parola-xyz"));
        }
        finally { Environment.SetEnvironmentVariable("MEDORA_SQL_PASSWORD", old); }

        Assert.All(new[] { noDb, badServer }, r => Assert.StartsWith("d.conn.", r.MessageKey));
        Assert.DoesNotContain(noDb.LogLines(), l => l.Contains(old ?? "§§"));
    }
}
