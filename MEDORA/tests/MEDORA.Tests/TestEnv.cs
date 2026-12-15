using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Data.Setup;
using Microsoft.Data.SqlClient;

namespace MEDORA.Tests;

/// <summary>
/// Her test oturumunda benzersiz MEDORA_Test_<GUID> veritabanı oluşturulur; yalnız bu oturumun oluşturduğu hedef temizlenir;
/// MEDORA, MedoraHISDemo veya başka bir veritabanına dokunulmaz.
/// </summary>
public sealed class TestEnv : IDisposable
{
    public MedoraServices S { get; }
    public MedoraConfig Config { get; }
    public string AdminTempPassword { get; }
    public string DataDir { get; }
    private readonly string _ownedDatabase;
    private readonly Dictionary<string, (int UserId, int StaffId, string Password)> _users = new();
    public const string TestPassword = "Egitim!Test2026x";

    public TestEnv()
    {
        var dbName = "MEDORA_Test_" + Guid.NewGuid().ToString("N");
        if (!dbName.StartsWith("MEDORA_Test", StringComparison.Ordinal) || !MedoraConfig.IsSafeDbName(dbName))
            throw new InvalidOperationException("Test veritabanı adı MEDORA_Test ile başlamalıdır.");
        DataDir = Path.Combine(Path.GetTempPath(), "medora-test-" + Guid.NewGuid().ToString("N")[..8]);
        Config = MedoraConfig.Load();
        if (Config.ProjectDatabase)
        {
            ProjectDatabaseFiles.Start(Config);
            Config.Server = Config.EffectiveServer;
            Config.ProjectDatabase = false; // test hiçbir zaman proje MDF/LDF dosyalarını kullanmaz
        }
        Config.Database = _ownedDatabase = dbName;
        Config.DataDirectory = DataDir;
        using (var m = new SqlConnection(Config.ConnectionString("master")))
        {
            m.Open();
            if (m.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.databases WHERE name=@dbName", new { dbName }) > 0)
                throw new InvalidOperationException("Test veritabanı zaten var; hiçbir kayıt silinmedi.");
        }
        SqlConnection.ClearAllPools();
        var r = new DatabaseInstaller(Config).Install("Empty");
        AdminTempPassword = r.SuperAdminTempPassword;
        S = new MedoraServices(Config);
        AppointmentService.Tz = TimeZoneInfo.Utc;
    }

    public UserContext Admin => Ctx("yusuf.polat");

    public int Org(string code) => S.Db.Scalar<int>("SELECT Id FROM dbo.OrgUnits WHERE Code=@code", new { code });
    public int Spec(string code) => S.Db.Scalar<int>("SELECT Id FROM dbo.Specialties WHERE Code=@code", new { code });

    /// <summary>Rolüyle personel hesabı oluşturur (önbellekli), parolayı test parolasına çevirir.</summary>
    public UserContext Staff(string key, string role, string staffType, string orgCode, string specCode = null)
    {
        lock (_users)
        {
            if (!_users.ContainsKey(key))
            {
                var sys = Ctx("yusuf.polat");
                var a = S.Accounts.CreateStaffAccount(sys, new NewStaffAccount
                {
                    FirstName = "Test" + key, LastName = "Kullanici", StaffType = staffType, OrgUnitId = Org(orgCode),
                    SpecialtyId = specCode == null ? null : Spec(specCode), RoleCode = role, Username = "t." + key.ToLowerInvariant()
                });
                SetPassword(a.UserId);
                _users[key] = (a.UserId, a.StaffId, TestPassword);
            }
            return S.Auth.LoadContext(_users[key].UserId, Guid.Empty, "Test", "test", "127.0.0.1");
        }
    }

    public int StaffId(string key) => _users[key].StaffId;
    public int UserId(string key) => _users[key].UserId;

    public void SetPassword(int userId)
    {
        var h = PasswordHasher.Hash(TestPassword, 10000);
        S.Db.Exec("UPDATE dbo.Users SET PasswordHash=@Hash, PasswordSalt=@Salt, PasswordIterations=@Iterations, MustChangePassword=0 WHERE Id=@userId", new { h.Hash, h.Salt, h.Iterations, userId });
    }

    public UserContext Ctx(string username)
    {
        var id = S.Db.Scalar<int>("SELECT Id FROM dbo.Users WHERE Username=@username OR Email=@username", new { username });
        if (username == "yusuf.polat") S.Db.Exec("UPDATE dbo.Users SET MustChangePassword=0 WHERE Id=@id", new { id });
        return S.Auth.LoadContext(id, Guid.Empty, "Test", "test", "127.0.0.1");
    }

    public UserContext Doctor => Staff("doc1", "DOCTOR", "Doctor", "CLN-KARD", "KARD");
    public UserContext Doctor2 => Staff("doc2", "DOCTOR", "Doctor", "CLN-DAH", "DAH");
    public UserContext Registrar => Staff("reg", "REGISTRAR", "Administrative", "ADM-HK");
    public UserContext Nurse => Staff("nurse", "NURSE", "Nurse", "SVC-SERV");
    public UserContext Radiologist => Staff("rad", "RADIOLOGIST", "Doctor", "SVC-RAD");
    public UserContext RadTech => Staff("radtech", "RAD_TECH", "Technician", "SVC-RAD");
    public UserContext LabTech => Staff("labtech", "LAB_TECH", "Technician", "SVC-LAB");
    public UserContext LabSpec => Staff("labspec", "LAB_SPECIALIST", "Doctor", "SVC-LAB");
    public UserContext Accountant => Staff("acc", "ACCOUNTANT", "Administrative", "ADM-MUH");
    public UserContext FinanceManager => Staff("finmgr", "FINANCE_MANAGER", "Administrative", "ADM-FIN");
    public UserContext ItManager => Staff("itmgr", "IT_MANAGER", "IT", "ADM-BT");
    public UserContext ItSupport => Staff("itsup", "IT_SUPPORT", "IT", "ADM-BT");
    public UserContext HeadNurse => Staff("hnurse", "HEAD_NURSE", "Nurse", "SVC-SERV");
    public UserContext ErDoctor => Staff("erdoc", "ER_DOCTOR", "Doctor", "SVC-ACIL", "DAH");
    public UserContext Surgeon => Staff("surg", "SURGEON", "Doctor", "CLN-GCER", "GCER");
    public UserContext Pharmacist => Staff("pharm", "PHARMACIST", "Pharmacist", "SVC-ECZ");
    public UserContext Warehouse => Staff("wh", "WAREHOUSE", "Support", "ADM-DEPO");
    public UserContext Purchaser => Staff("purch", "PURCHASING", "Administrative", "ADM-SAT");
    public UserContext ChiefPhysician => Staff("chief", "CHIEF_PHYSICIAN", "Executive", "ADM-BAS");
    public UserContext HrSpecialist => Staff("hrs", "HR_SPECIALIST", "Administrative", "ADM-IK");
    public UserContext HrManager => Staff("hrm", "HR_MANAGER", "Administrative", "ADM-IK");
    public UserContext WebAdmin => Staff("web", "WEB_ADMIN", "Administrative", "ADM-KI");
    public UserContext Communications => Staff("comm", "COMMUNICATIONS", "Administrative", "ADM-KI");
    public UserContext SupportAgent => Staff("agent", "SUPPORT_AGENT", "Administrative", "ADM-HH");
    public UserContext Biomed => Staff("bio", "BIOMED", "Technician", "ADM-BIO");
    public UserContext Auditor => Staff("aud", "AUDITOR", "Administrative", "ADM-KAL");
    public UserContext Cleaner => Staff("clean", "CLEANING_SUPERVISOR", "Support", "ADM-TEM");

    private int _seq;
    public int NewPatient(string first = null, int? institutionId = null)
    {
        var n = Interlocked.Increment(ref _seq);
        return S.Patients.Register(Registrar, new PatientInput
        {
            FirstName = first ?? "Hasta" + n, LastName = "Deneme" + Guid.NewGuid().ToString("N")[..6], BirthDate = new DateTime(1980, 1, 1).AddDays(n * 37),
            Gender = n % 2 == 0 ? "F" : "M", Phone = "0500000" + n.ToString("D4"), InstitutionId = institutionId
        }, ignoreDuplicates: true);
    }

    /// <summary>Doktor ile hasta arasında klinik ilişki (randevu) kurar ve randevu Id döndürür.</summary>
    public int Appointment(UserContext doctor, int patientId, int dayOffset = 1, int hour = 9, int minute = 0)
    {
        var d = DateTime.UtcNow.Date.AddDays(dayOffset);
        while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
        EnsureSchedule(doctor.StaffId.Value);
        return S.Appointments.Book(Registrar, patientId, doctor.StaffId.Value, d.AddHours(hour).AddMinutes(minute));
    }

    public void EnsureSchedule(int doctorId)
    {
        for (int dow = 1; dow <= 5; dow++)
            S.Db.Exec(@"IF NOT EXISTS (SELECT 1 FROM dbo.DoctorSchedules WHERE DoctorId=@doctorId AND DayOfWeek=@dow)
INSERT dbo.DoctorSchedules(DoctorId,DayOfWeek,StartTime,EndTime,SlotMinutes,Room) VALUES(@doctorId,@dow,'08:00','17:00',15,N'A-101')", new { doctorId, dow });
    }

    public void Dispose()
    {
        SqlConnection.ClearAllPools();
        using var m = new SqlConnection(Config.ConnectionString("master"));
        m.Open();
        var dbName = _ownedDatabase;
        if (!string.Equals(Config.Database, dbName, StringComparison.Ordinal)) throw new InvalidOperationException("Test hedefi değişti; temizleme yapılmadı.");
        if (!dbName.StartsWith("MEDORA_Test_", StringComparison.Ordinal) || !MedoraConfig.IsSafeDbName(dbName))
            throw new InvalidOperationException("Güvenli olmayan test hedefi.");
        m.Execute($"ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{dbName}];");
        Directory.Delete(DataDir, true);
    }
}

[CollectionDefinition("db")]
public sealed class DbCollection : ICollectionFixture<TestEnv> { }
