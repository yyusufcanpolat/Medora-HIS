using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Data.App;

/// <summary>Uygulama bileşim kökü: masaüstü, web ve testler aynı servis örneklerini aynı şekilde kurar.</summary>
public sealed class MedoraServices
{
    public MedoraConfig Config { get; }
    public Db Db { get; }
    public FileCrypto Crypto { get; }
    public AuditService Audit { get; }
    public AuthService Auth { get; }
    public AccountService Accounts { get; }
    public FileStore Files { get; }
    public PatientService Patients { get; }
    public AppointmentService Appointments { get; }
    public NotificationService Notifications { get; }
    public ClinicalService Clinical { get; }
    public FinanceService Finance { get; }
    public LabService Lab { get; }
    public RadiologyService Radiology { get; }
    public OperationsService Operations { get; }
    public UnitsService Units { get; }
    public SupplyService Supply { get; }
    public PurchasingService Purchasing { get; }
    public TicketService Tickets { get; }
    public HrService Hr { get; }
    public AssetService Assets { get; }
    public AdminService Admin { get; }
    public WebCmsService Web { get; }
    public WebRequestService WebRequests { get; }
    public SupportService Support { get; }
    public SystemService System { get; }
    public ReportService Reports { get; }
    public DashboardService Dashboard { get; }
    public SearchService Search { get; }

    public MedoraServices(MedoraConfig config)
    {
        Config = config;
        Db = new Db(config);
        Directory.CreateDirectory(config.KeysDirectory);
        // Yeni bir klasöre açılmış sürüm mevcut veritabanına bağlanıyorsa önceki klasörün anahtarını ve dosyalarını devralır.
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEDORA_PREVIOUS_DATA_DIR")) || !File.Exists(Path.Combine(config.KeysDirectory, "master.key")) || !KeyIdRecorded(config)) Setup.KeyRecovery.Ensure(config);
        Crypto = KeyStore.LoadOrCreate(config.KeysDirectory);
        Audit = new AuditService(Db);
        Auth = new AuthService(Db, Audit);
        Accounts = new AccountService(Db, Audit, Auth);
        Files = new FileStore(Db, Crypto);
        Patients = new PatientService(Db, Audit, Files, Crypto);
        Appointments = new AppointmentService(Db, Audit);
        Notifications = new NotificationService(Db);
        Clinical = new ClinicalService(Db, Audit, Patients);
        Finance = new FinanceService(Db, Audit);
        Lab = new LabService(Db, Audit, Patients);
        Radiology = new RadiologyService(Db, Audit, Patients, Files);
        Operations = new OperationsService(Db, Audit, Patients);
        Units = new UnitsService(Db, Audit, Patients);
        Supply = new SupplyService(Db, Audit);
        Purchasing = new PurchasingService(Db, Audit);
        Tickets = new TicketService(Db, Audit, Files);
        Hr = new HrService(Db, Audit, Files);
        Assets = new AssetService(Db, Audit);
        Admin = new AdminService(Db, Audit, Files);
        Web = new WebCmsService(Db, Audit);
        WebRequests = new WebRequestService(Db, Audit, Appointments, Patients);
        Support = new SupportService(Db, Audit);
        System = new SystemService(Db, Audit, Files, Crypto);
        Reports = new ReportService(Db, Audit);
        Dashboard = new DashboardService(Db, Audit);
        Search = new SearchService(Db, Audit);
    }

    private static bool KeyIdRecorded(MedoraConfig config)
    {
        try
        {
            using var c = new Microsoft.Data.SqlClient.SqlConnection(config.ConnectionString());
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT [Value] FROM dbo.Settings WHERE [Key]=N'security.keyId'";
            var v = cmd.ExecuteScalar() as string;
            if (string.IsNullOrEmpty(v)) return false;
            var path = Path.Combine(config.KeysDirectory, "master.key");
            return KeyStore.TryRead(path, out var k) && KeyStore.KeyIdOf(k) == v;
        }
        catch { return true; }
    }
}
