using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>Yerel eğitim DB'sinin tablolarını SSMS'te incelemek için sınırlı SQL hesabı.</summary>
public static class ProjectSqlAccess
{
    public const string Login = "medora_reader";
    public static void Configure(MedoraConfig cfg, string password)
    {
        if (!cfg.ProjectDatabase || !cfg.IntegratedSecurity || cfg.Database != "medoraDB")
            throw new InvalidOperationException("Yalnız MEDORA proje veritabanı desteklenir.");
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8 || password.Length > 128 || password.Any(char.IsControl))
            throw new InvalidOperationException("Parola 8–128 karakter olmalıdır.");
        ProjectDatabaseFiles.Prepare(cfg, false);
        try
        {
            using var m = new SqlConnection(cfg.ConnectionString("master"));
            m.Open();
            if (m.ExecuteScalar<string>("SELECT DataMode FROM [medoraDB].dbo.SchemaInfo WHERE Id=1") != "Training")
                throw new InvalidOperationException("Parolalı tablo inceleme aracı yalnız eğitim veritabanında kullanılabilir.");
            if (m.ExecuteScalar<int>("SELECT CONVERT(int, SERVERPROPERTY('IsIntegratedSecurityOnly'))") != 0)
                throw new InvalidOperationException("Bu LocalDB örneği SQL kimlik doğrulamasını kabul etmiyor; Windows Authentication kullanılabilir.");
            // Dinamik DDL yalnız sabit login ve güvenli tırnaklanmış parola kullanır; parola loglanmaz.
            m.Execute(@"DECLARE @quoted nvarchar(258)=QUOTENAME(@password,CHAR(39));
DECLARE @ddl nvarchar(max);
IF EXISTS(SELECT 1 FROM sys.server_principals WHERE name=N'medora_reader' AND type<>'S')
 THROW 50001,N'MEDORA SQL login name conflict',1;
IF EXISTS(SELECT 1 FROM sys.sql_logins WHERE name=N'medora_reader')
 SET @ddl=N'ALTER LOGIN [medora_reader] WITH PASSWORD='+@quoted+N', DEFAULT_DATABASE=[medoraDB]';
ELSE SET @ddl=N'CREATE LOGIN [medora_reader] WITH PASSWORD='+@quoted+N', CHECK_POLICY=ON, CHECK_EXPIRATION=OFF, DEFAULT_DATABASE=[medoraDB]';
EXEC sys.sp_executesql @ddl;", new {password});
            using var db = new SqlConnection(cfg.ConnectionString());
            db.Open();
            db.Execute(@"IF DATABASE_PRINCIPAL_ID(N'medora_reader') IS NULL CREATE USER [medora_reader] FOR LOGIN [medora_reader];
ELSE ALTER USER [medora_reader] WITH LOGIN=[medora_reader];
IF IS_ROLEMEMBER(N'db_datareader',N'medora_reader')<>1 ALTER ROLE [db_datareader] ADD MEMBER [medora_reader];
DENY INSERT, UPDATE, DELETE, EXECUTE TO [medora_reader];");
            var b = new SqlConnectionStringBuilder(cfg.ConnectionString()) { IntegratedSecurity=false, UserID=Login, Password=password, Pooling=false };
            using var verify = new SqlConnection(b.ConnectionString);
            verify.Open();
            if (verify.ExecuteScalar<int>("SELECT CASE WHEN DB_NAME()=N'medoraDB' AND IS_ROLEMEMBER(N'db_datareader')=1 AND IS_SRVROLEMEMBER(N'sysadmin')=0 AND IS_ROLEMEMBER(N'db_owner')=0 THEN 1 ELSE 0 END") != 1)
                throw new InvalidOperationException("SQL hesabı beklenen sınırlı erişimle doğrulanamadı.");
        }
        catch (SqlException ex) { throw new InvalidOperationException("SQL hesabı hazırlanamadı (SQL " + ex.Number + "). Uygulama Windows kimlik doğrulamasıyla çalışmaya devam edebilir."); }
    }
}
