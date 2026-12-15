using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using ClosedXML.Excel;
using Dapper;
using MEDORA.Core.Imaging;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

public sealed class SeedCredential
{
    public string Kind { get; set; }
    public string FullName { get; set; }
    public string Username { get; set; }
    public string Email { get; set; }
    public string Role { get; set; }
    public string Unit { get; set; }
    public string TempPassword { get; set; }
}

public sealed class SeedResult
{
    public Dictionary<string, int> Counts { get; } = new();
    public string CredentialFile { get; set; }
    public string ImageSourcesFile { get; set; }
    /// <summary>Bu kurulumda üretilen hesaplar (yalnız bellekte; KULLANICILAR.txt ve Excel listesine yazılır).</summary>
    public IReadOnlyList<SeedCredential> Credentials { get; set; } = Array.Empty<SeedCredential>();
}

/// <summary>
/// Başlangıç verisi: kurulumla gelen örnek kayıtlar. Gerçek T.C. kimlik numarası veya gerçek e-posta kullanılmaz.
/// Tüm parolalar geçicidir, PBKDF2 ile özetlenir ve ilk girişte değiştirilmesi zorunludur.
/// Açık geçici parolalar yalnızca yerel, Git dışı tutulan MEDORA_Kullanici_Listesi.xlsx dosyasına yazılır.
/// Radyoloji arşivi görüntüleri kurulum sırasında yerel olarak üretilir.
/// </summary>
public sealed class TrainingDataSeeder
{
    private readonly MedoraConfig _cfg;
    private readonly bool _classroom;
    private readonly Db _db;
    private readonly FileStore _files;
    private readonly Random R = new(20261215);
    private readonly Dictionary<string, int> _seq = new();
    private Action<string> _log = _ => { };
    private readonly List<SeedCredential> _creds = new();
    private readonly List<string[]> _imageSources = new();
    private readonly List<string> _writtenFiles = new();
    private readonly DateTime _now = DateTime.UtcNow;
    private readonly DateTime _today;

    public TrainingDataSeeder(MedoraConfig cfg, bool classroom = false)
    {
        _cfg = cfg;
        _classroom = classroom;
        _db = new Db(cfg);
        KeyRecovery.Ensure(cfg);
        _files = new FileStore(_db, KeyStore.LoadOrCreate(cfg.KeysDirectory));
        _today = AppointmentService.ToLocal(_now).Date;
    }

    // ---------- ad havuzları ----------
    private static readonly string[] FemaleNames = { "Ayşe", "Elif", "Zeynep", "Merve", "Esra", "Selin", "Derya", "Ebru", "Gizem", "Hande", "İrem", "Kübra", "Leyla", "Melis", "Nazlı", "Özge", "Pınar", "Seda", "Tuba", "Yasemin", "Aslı", "Burcu", "Ceren", "Damla", "Ece", "Fatma", "Gamze", "Hilal", "Işıl", "Melike", "Nur", "Oya", "Rabia", "Sibel", "Şule", "Tülin", "Ümran", "Vildan", "Yeliz", "Zehra", "Buse", "Cansu", "Defne", "Eylül", "Feyza", "Gül", "Hatice", "Nehir", "Sevgi", "Songül" };
    private static readonly string[] MaleNames = { "Ahmet", "Mehmet", "Mustafa", "Ali", "Hüseyin", "Hasan", "İbrahim", "Murat", "Emre", "Burak", "Can", "Deniz", "Efe", "Fatih", "Gökhan", "Hakan", "İlker", "Kerem", "Levent", "Mert", "Nihat", "Oğuz", "Onur", "Serkan", "Sinan", "Tolga", "Umut", "Volkan", "Yiğit", "Barış", "Cem", "Doğan", "Erkan", "Ferhat", "Gürkan", "Halil", "Kaan", "Kemal", "Orhan", "Rıza", "Selim", "Tarık", "Uğur", "Yasin", "Zafer", "Arda", "Batuhan", "Cihan", "Eren", "Furkan" };
    private static readonly string[] Surnames = { "Yılmaz", "Kaya", "Demir", "Şahin", "Çelik", "Yıldız", "Yıldırım", "Öztürk", "Aydın", "Özdemir", "Arslan", "Doğan", "Kılıç", "Aslan", "Çetin", "Kara", "Koç", "Kurt", "Özkan", "Şimşek", "Polater", "Erdem", "Güneş", "Aksoy", "Bulut", "Karaca", "Tekin", "Ünal", "Acar", "Bozkurt", "Ceylan", "Duman", "Ekinci", "Erdoğan", "Gök", "Işık", "Kaplan", "Korkmaz", "Önal", "Sarı", "Taş", "Tunç", "Uysal", "Yalçın", "Yavuz", "Akın", "Altun", "Avcı", "Baş", "Bayram", "Coşkun", "Durmaz", "Eren", "Güler", "Karakaya", "Keskin", "Kocabaş", "Kurtuluş", "Metin", "Oral", "Özer", "Sezer", "Soylu", "Toprak", "Turan", "Uçar", "Vural", "Yaman", "Yücel", "Zengin", "Akbulut", "Balcı", "Cengiz", "Dinç", "Ergin", "Gündoğdu", "Haznedar", "İnce", "Karadağ", "Kalkan", "Mutlu", "Nalbant", "Okur", "Parlak", "Saygın", "Tan", "Uslu", "Yazıcı", "Yeşil", "Aktaş", "Bilgin", "Çakır", "Demirtaş", "Ergün", "Gürsoy", "Kahraman", "Kocaman", "Ölmez", "Sönmez", "Tatlı" };
    private static readonly string[] Cities = { "İstanbul", "Ankara", "İzmir", "Bursa", "Antalya", "Kocaeli", "Eskişehir", "Konya", "Kayseri", "Sakarya", "Tekirdağ", "Samsun" };

    private T Pick<T>(IReadOnlyList<T> list) => list[R.Next(list.Count)];
    private bool Chance(double p) => R.NextDouble() < p;
    private (string First, string Last, string Gender) Person(double femaleRatio = 0.5)
    {
        var f = Chance(femaleRatio);
        return (f ? Pick(FemaleNames) : Pick(MaleNames), Pick(Surnames), f ? "F" : "M");
    }
    private string Num(string prefix, DateTime local, int width = 4)
    {
        var key = prefix + "-" + local.ToString("yyMMdd");
        _seq.TryGetValue(key, out var n); _seq[key] = ++n;
        return $"{key}-{n.ToString("D" + width)}";
    }
    private static DateTime Utc(DateTime local) => AppointmentService.ToUtc(local);
    private string Phone() => $"0555 0{R.Next(10, 99)} {R.Next(10, 99)} {R.Next(10, 99)}";

    public SeedResult Run(Action<string> log = null)
    {
        _log = log ?? (_ => { });
        var res = new SeedResult();
        var mode = _db.One<(string Mode, DateTime? Seeded)>("SELECT DataMode, SeedCompletedAt FROM dbo.SchemaInfo WHERE Id=1");
        if (mode.Seeded != null || _db.Scalar<int>("SELECT COUNT(*) FROM dbo.Patients") > 0)
            throw new InvalidOperationException("Başlangıç verisi yalnızca boş bir MEDORA veritabanına yüklenebilir (bu veritabanında zaten kayıt var).");

        var plans = PlanStaff();
        _log($"Personel planı: {plans.Count} kişi. Geçici parolalar özetleniyor (PBKDF2, {PasswordHasher.DefaultIterations:N0} tur, paralel)...");
        var patientsPlan = PlanPatients(1200);
        var portalCount = 0; // web sitesinde hasta hesabı yoktur
        var hashJobs = plans.Select(p => p.Password).ToArray();
        var hashes = new PasswordHasher.HashResult[hashJobs.Length];
        Parallel.For(0, hashJobs.Length, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i => hashes[i] = PasswordHasher.Hash(hashJobs[i]));
        for (int i = 0; i < plans.Count; i++) plans[i].Hash = hashes[i];
        _log("Parola özetleri hazır.");

        try
        {
        _db.Tx((c, tx) =>
        {
            var ctx = new Ctx(c, tx);
            SeedInstitutions(ctx);
            SeedStaff(ctx, plans);
            SeedSchedules(ctx);
            SeedPatients(ctx, patientsPlan, portalCount);
            SeedCatalogs(ctx);
            SeedAppointmentsAndExams(ctx);
            SeedLab(ctx);
            SeedRadiology(ctx);
            SeedInpatient(ctx);
            SeedSurgery(ctx);
            SeedUnits(ctx);
            SeedPharmacyAndStock(ctx);
            SeedPurchasing(ctx);
            SeedFinance(ctx);
            SeedIt(ctx);
            SeedBiomed(ctx);
            SeedTickets(ctx);
            SeedHr(ctx);
            SeedAdministration(ctx);
            SeedWeb(ctx);
            SeedWebRequests(ctx);
            SeedNotificationsAndAudit(ctx);
            c.Execute("UPDATE dbo.SchemaInfo SET DataMode=N'Training', SeedCompletedAt=SYSUTCDATETIME() WHERE Id=1", transaction: tx);
            foreach (var t in new[] { "Staff", "Users", "Patients", "Appointments", "Examinations", "Prescriptions", "LabOrders", "RadiologyOrders", "RadiologyImages", "Surgeries", "Beds", "Admissions", "EmergencyVisits", "Medications", "Materials", "ItAssets", "MedicalDevices", "Tickets", "Suppliers", "PurchaseOrders", "Invoices", "Payments", "WebPosts", "WebImages" })
                res.Counts[t] = c.ExecuteScalar<int>($"SELECT COUNT(*) FROM dbo.[{t}]", transaction: tx);
            res.Counts["Announcements"] = c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.WebPosts WHERE Kind=N'Announcement'", transaction: tx);
            res.Counts["Articles"] = c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.WebPosts WHERE Kind=N'Article'", transaction: tx);
        });
        }
        catch
        {
            // veritabanı işlemi geri alındı: bu çalıştırmada yazılan dosyalar da temizlenir
            foreach (var f in _writtenFiles) try { File.Delete(f); } catch { }
            throw;
        }

        res.CredentialFile = WriteCredentialWorkbook();
        res.Credentials = _creds.ToList();
        res.ImageSourcesFile = WriteImageSources();
        _log("Başlangıç verisi yüklendi.");
        return res;
    }

    private sealed class Ctx
    {
        public readonly SqlConnection C; public readonly SqlTransaction T;
        public Ctx(SqlConnection c, SqlTransaction t) { C = c; T = t; }
        public int Id(string sql, object p = null) => C.ExecuteScalar<int>(sql, p, T, 600);
        public void Exec(string sql, object p = null) => C.Execute(sql, p, T, 600);
        public T1 Scalar<T1>(string sql, object p = null) => C.ExecuteScalar<T1>(sql, p, T, 600);
        public List<T1> Q<T1>(string sql, object p = null) => C.Query<T1>(sql, p, T, commandTimeout: 600).ToList();
        public Dictionary<string, int> Org = new();
        public Dictionary<string, int> Spec = new();
        public int AdminUserId, AdminStaffId;
        public List<StaffRow> Staff = new();
        public List<PatientRow> Patients = new();
        public List<int> Institutions = new();
        public Dictionary<int, int> UserOfStaff = new();
        public IEnumerable<StaffRow> ByRole(string role) => Staff.Where(s => s.Role == role);
        public StaffRow AnyRole(Random r, params string[] roles) { var l = Staff.Where(s => roles.Contains(s.Role)).ToList(); return l[r.Next(l.Count)]; }
    }
    private sealed class StaffRow { public int Id, UserId; public string Role, OrgCode, SpecCode, First, Last, Gender, StaffType; public int? SpecId; }
    private sealed class PatientRow { public int Id; public string No, First, Last, Gender; public DateTime Birth; }
    private sealed class StaffPlan
    {
        public string First, Last, Gender, Role, StaffType, Org, Spec, TitleTr, TitleEn, Academic, Password;
        public PasswordHasher.HashResult Hash;
    }
    private sealed class PatientPlan { public string First, Last, Gender, City; public DateTime Birth; }

    // ---------- PERSONEL ----------
    private static readonly HashSet<string> SurgicalSpecs = new() { "GCER", "ORT", "BSC", "KVC", "GCR", "PLS", "CCER", "URO", "KBB", "GOZ", "KAD" };

    private List<StaffPlan> PlanStaff()
    {
        var list = new List<StaffPlan>();
        var usedNames = new HashSet<string>();
        StaffPlan Make(string role, string type, string org, string spec, string tTr, string tEn, string academic = null, double female = 0.5)
        {
            (string F, string L, string G) p;
            do p = Person(female); while (!usedNames.Add(p.F + " " + p.L));
            var sp = new StaffPlan { First = p.F, Last = p.L, Gender = p.G, Role = role, StaffType = type, Org = org, Spec = spec, TitleTr = tTr, TitleEn = tEn, Academic = academic, Password = _classroom ? ClassroomCredentials.Staff(list.Count + 1) : PasswordGenerator.Temporary(14) };
            list.Add(sp); return sp;
        }
        string Acad(bool surgical)
        {
            var x = R.NextDouble();
            return x < 0.15 ? "Prof. Dr." : x < 0.32 ? "Doç. Dr." : x < 0.45 ? "Dr. Öğr. Üyesi" : surgical ? "Op. Dr." : "Uzm. Dr.";
        }
        foreach (var s in ReferenceData.Specialties)
        {
            var surgical = SurgicalSpecs.Contains(s.Code);
            for (int i = 0; i < 3; i++)
                Make(surgical ? "SURGEON" : "DOCTOR", "Doctor", "CLN-" + s.Code, s.Code, s.Tr + " Uzmanı", s.En + " Specialist", Acad(surgical));
        }
        for (int i = 0; i < 5; i++) Make("ER_DOCTOR", "Doctor", "SVC-ACIL", "DAH", "Acil Tıp Hekimi", "Emergency Physician", i < 3 ? "Uzm. Dr." : "Dr.");
        for (int i = 0; i < 4; i++) Make("RADIOLOGIST", "Doctor", "SVC-RAD", null, "Radyoloji Uzmanı", "Radiologist", i == 0 ? "Doç. Dr." : "Uzm. Dr.");
        for (int i = 0; i < 2; i++) Make("LAB_SPECIALIST", "Doctor", "SVC-LAB", null, "Tıbbi Biyokimya Uzmanı", "Clinical Biochemist", "Uzm. Dr.");
        var nurseUnits = new[] { ("SVC-SERV", 70), ("SVC-YB", 24), ("SVC-ACIL", 16), ("SVC-AMEL", 10), ("SVC-DOGH", 8), ("SVC-YYB", 8), ("SVC-DIY", 5), ("SVC-KEM", 5), ("SVC-PAL", 4) };
        foreach (var (org, n) in nurseUnits)
            for (int i = 0; i < n; i++)
                Make(i == 0 || (org == "SVC-SERV" && i % 20 == 0) ? "HEAD_NURSE" : "NURSE", "Nurse", org, null, i == 0 ? "Sorumlu Hemşire" : "Hemşire", i == 0 ? "Head Nurse" : "Nurse", null, 0.8);
        void Many(int n, string role, string type, string org, string tTr, string tEn) { for (int i = 0; i < n; i++) Make(role, type, org, null, tTr, tEn); }
        Many(14, "REGISTRAR", "Administrative", "ADM-HK", "Hasta Kabul Görevlisi", "Registration Officer");
        Many(6, "RAD_TECH", "Technician", "SVC-RAD", "Radyoloji Teknikeri", "Radiographer");
        Many(8, "LAB_TECH", "Technician", "SVC-LAB", "Laboratuvar Teknikeri", "Laboratory Technician");
        Many(5, "PHARMACIST", "Pharmacist", "SVC-ECZ", "Eczacı", "Pharmacist");
        Many(5, "ACCOUNTANT", "Administrative", "ADM-MUH", "Muhasebe Uzmanı", "Accountant");
        Many(1, "FINANCE_MANAGER", "Administrative", "ADM-FIN", "Finans Müdürü", "Finance Manager");
        Many(2, "ACCOUNTANT", "Administrative", "ADM-FIN", "Finans Uzmanı", "Finance Specialist");
        Many(4, "PURCHASING", "Administrative", "ADM-SAT", "Satın Alma Uzmanı", "Purchasing Specialist");
        Many(5, "WAREHOUSE", "Support", "ADM-DEPO", "Depo Sorumlusu", "Warehouse Officer");
        Many(1, "HR_MANAGER", "Administrative", "ADM-IK", "İK Müdürü", "HR Manager");
        Many(3, "HR_SPECIALIST", "Administrative", "ADM-IK", "İK Uzmanı", "HR Specialist");
        Many(1, "IT_MANAGER", "IT", "ADM-BT", "BT Müdürü", "IT Manager");
        Many(3, "IT_SPECIALIST", "IT", "ADM-BT", "BT Uzmanı", "IT Specialist");
        Many(5, "IT_SUPPORT", "IT", "ADM-BT", "BT Destek Uzmanı", "IT Support Specialist");
        Many(4, "BIOMED", "Technician", "ADM-BIO", "Biyomedikal Mühendisi", "Biomedical Engineer");
        Many(4, "TECH_SERVICES", "Support", "ADM-TEK", "Teknik Hizmetler Teknisyeni", "Facilities Technician");
        Many(1, "WEB_ADMIN", "Administrative", "ADM-KI", "Web Yöneticisi", "Web Administrator");
        Many(2, "COMMUNICATIONS", "Administrative", "ADM-KI", "Kurumsal İletişim Uzmanı", "Communications Specialist");
        Many(4, "SUPPORT_AGENT", "Administrative", "ADM-HH", "Hasta İletişim Temsilcisi", "Patient Support Agent");
        Many(3, "PATIENT_RIGHTS", "Administrative", "ADM-HH", "Hasta Hakları Sorumlusu", "Patient Rights Officer");
        Many(1, "AUDITOR", "Administrative", "ADM-KAL", "İç Denetçi", "Internal Auditor");
        Many(2, "QUALITY", "Administrative", "ADM-KAL", "Kalite Yöneticisi", "Quality Manager");
        Many(2, "LEGAL", "Administrative", "ADM-HUK", "Hukuk Müşaviri", "Legal Counsel");
        Many(4, "SECURITY_OFFICER", "Support", "ADM-GUV", "Güvenlik Amiri", "Security Supervisor");
        Many(4, "CLEANING_SUPERVISOR", "Support", "ADM-TEM", "Temizlik Sorumlusu", "Housekeeping Supervisor");
        Many(2, "CAFETERIA_MANAGER", "Support", "ADM-YEM", "Yemekhane Sorumlusu", "Cafeteria Manager");
        Make("CHIEF_PHYSICIAN", "Executive", "ADM-BAS", "KARD", "Başhekim", "Chief Physician", "Prof. Dr.");
        Make("GENERAL_MANAGER", "Executive", "ADM-GM", null, "Genel Müdür", "General Manager");
        Many(6, "STAFF", "Support", "ADM-TEK", "Destek Personeli", "Support Staff");
        return list;
    }

    private void SeedInstitutions(Ctx x)
    {
        foreach (var o in x.Q<(int Id, string Code)>("SELECT Id, Code FROM dbo.OrgUnits")) x.Org[o.Code] = o.Id;
        foreach (var s in x.Q<(int Id, string Code)>("SELECT Id, Code FROM dbo.Specialties")) x.Spec[s.Code] = s.Id;
        var admin = x.C.QueryFirst<(int Id, int StaffId)>("SELECT Id, StaffId FROM dbo.Users WHERE IsSuperAdmin=1", transaction: x.T);
        x.AdminUserId = admin.Id; x.AdminStaffId = admin.StaffId;
        var inst = new (string Name, string Type, decimal Cov, string Tr, string En)[]
        {
            ("Kuzey Yıldızı Sağlık Sigortası", "PrivateInsurance", 80, "Tamamlayıcı sağlık sigortası anlaşması: muayene ve tetkiklerde %80 kurum katkısı.", "Supplementary health insurance agreement: 80% institutional coverage."),
            ("Mavi Liman Sigorta", "PrivateInsurance", 70, "Özel sağlık sigortası anlaşması.", "Private health insurance agreement."),
            ("Akdeniz Vakıf Sağlık Fonu", "Foundation", 50, "Vakıf çalışanları için sağlık hizmeti anlaşması.", "Healthcare agreement for foundation employees."),
            ("Delta Enerji Kurumsal Sağlık", "Corporate", 100, "Kurumsal anlaşma: çalışanların poliklinik hizmetleri tam karşılanır.", "Corporate agreement: outpatient services fully covered."),
            ("Kamu Personeli Destek Programı", "Public", 60, "Kamu personeline yönelik katkı programı.", "Contribution programme for public employees."),
            ("Bilgi Teknoparkı Çalışanları", "Corporate", 90, "Teknopark firmaları çalışanları için anlaşma.", "Agreement for technopark employees."),
            ("Güneydoğu Eğitim Vakfı", "Foundation", 40, "Öğretmenler ve öğrenciler için indirim anlaşması.", "Discount agreement for teachers and students."),
            ("Atlas Lojistik Kurumsal", "Corporate", 75, "Lojistik sektörü çalışanlarına yönelik kurumsal anlaşma.", "Corporate agreement for logistics staff."),
        };
        foreach (var i in inst)
            x.Institutions.Add(x.Id(@"INSERT dbo.Institutions(Name,InstitutionType,CoveragePercent,ContactName,Phone,Email,DescriptionTr,DescriptionEn,ContractStart,ContractEnd,WebVisible)
OUTPUT INSERTED.Id VALUES(@Name,@Type,@Cov,N'Kurum İrtibat Sorumlusu',@ph,@em,@Tr,@En,@s,@e,1)", new { i.Name, i.Type, i.Cov, ph = Phone(), em = "anlasma" + x.Institutions.Count + "@medora.com.tr", i.Tr, i.En, s = _today.AddYears(-2), e = _today.AddYears(2) }));
        _log($"Anlaşmalı kurumlar: {x.Institutions.Count}");
    }

    private void SeedStaff(Ctx x, List<StaffPlan> plans)
    {
        var sicil = (x.Scalar<int?>("SELECT MAX(TRY_CAST(SicilNo AS int)) FROM dbo.Staff") ?? 100000) + 1;
        var roles = x.Q<(int Id, string Code)>("SELECT Id, Code FROM dbo.Roles").ToDictionary(r => r.Code, r => r.Id);
        var taken = new HashSet<string>(x.Q<string>("SELECT Username FROM dbo.Users WHERE Username IS NOT NULL"), StringComparer.OrdinalIgnoreCase);
        foreach (var p in plans)
        {
            int? specId = p.Spec != null ? x.Spec[p.Spec] : null;
            var hire = _today.AddDays(-R.Next(60, 6000));
            var spec = p.Spec != null ? ReferenceData.Specialties.First(z => z.Code == p.Spec) : null;
            var bioTr = p.StaffType == "Doctor" && spec != null ? $"{p.TitleTr}. {spec.Tr} alanında tanı, tedavi ve takip hizmeti vermektedir. {spec.DescTr}" : null;
            var bioEn = bioTr != null ? $"{p.TitleEn}. Provides diagnosis, treatment and follow-up in {spec.En}. {spec.DescEn}" : null;
            var id = x.Id(@"INSERT dbo.Staff(SicilNo,FirstName,LastName,TitleTr,TitleEn,AcademicTitle,StaffType,OrgUnitId,SpecialtyId,Gender,Phone,PhoneExt,HireDate,Status,AnnualLeaveDays,BioTr,BioEn,WebVisible)
OUTPUT INSERTED.Id VALUES(@s,@First,@Last,@TitleTr,@TitleEn,@Academic,@StaffType,@org,@specId,@Gender,@ph,@ext,@hire,N'Active',@leave,@bioTr,@bioEn,@web)",
                new { s = (sicil++).ToString(), p.First, p.Last, p.TitleTr, p.TitleEn, p.Academic, p.StaffType, org = x.Org[p.Org], specId, p.Gender, ph = Phone(), ext = R.Next(1000, 9999).ToString(), hire, leave = hire < _today.AddYears(-5) ? 20 : 14, bioTr, bioEn, web = bioTr != null });
            var username = UsernamePolicy.MakeUnique(UsernamePolicy.Suggest(p.First, p.Last), u => taken.Contains(u));
            taken.Add(username);
            var email = UsernamePolicy.EmailFor(username);
            var uid = x.Id(@"INSERT dbo.Users(UserType,Username,Email,PasswordHash,PasswordSalt,PasswordIterations,RoleId,StaffId,MustChangePassword,CreatedBy)
OUTPUT INSERTED.Id VALUES(N'Staff',@username,@email,@h,@s,@it,@role,@id,@mustChange,@by)", new { username, email, h = p.Hash.Hash, s = p.Hash.Salt, it = p.Hash.Iterations, role = roles[p.Role], id, by = x.AdminUserId, mustChange = !_classroom });
            x.Staff.Add(new StaffRow { Id = id, UserId = uid, Role = p.Role, OrgCode = p.Org, SpecCode = p.Spec, SpecId = specId, First = p.First, Last = p.Last, Gender = p.Gender, StaffType = p.StaffType });
            x.UserOfStaff[id] = uid;
            _creds.Add(new SeedCredential { Kind = "Personel", FullName = (p.Academic != null ? p.Academic + " " : "") + p.First + " " + p.Last, Username = username, Email = email, Role = p.Role, Unit = p.Org, TempPassword = p.Password });
            var group = p.Role switch { "DOCTOR" or "SURGEON" or "ER_DOCTOR" => "MEDORA-Doctors", "NURSE" or "HEAD_NURSE" => "MEDORA-Nurses", "RADIOLOGIST" or "RAD_TECH" => "MEDORA-Radiology", "LAB_TECH" or "LAB_SPECIALIST" => "MEDORA-Laboratory", "PHARMACIST" => "MEDORA-Pharmacy", "ACCOUNTANT" or "FINANCE_MANAGER" => "MEDORA-Finance", "WEB_ADMIN" or "COMMUNICATIONS" => "MEDORA-WebAdmins", "IT_SUPPORT" or "IT_SPECIALIST" => "MEDORA-HelpDesk", "AUDITOR" => "MEDORA-Auditors", _ => null };
            if (group != null) x.Exec("INSERT dbo.GroupMembers(GroupId,UserId,AddedBy) SELECT Id,@uid,@by FROM dbo.SecurityGroups WHERE Name=@group", new { uid, by = x.AdminUserId, group });
        }
        DoctorProfiles.UpgradeOld(x.C, x.T); // ayrıntılı özgeçmişler (mezuniyet, uzmanlık, kariyer)
        // birim yöneticileri: klinikte ilk hekim, serviste sorumlu hemşire, idari birimde en yetkili rol
        foreach (var g in x.Staff.GroupBy(s => s.OrgCode))
        {
            var mgr = g.FirstOrDefault(s => s.Role is "HEAD_NURSE" or "IT_MANAGER" or "HR_MANAGER" or "FINANCE_MANAGER" or "CHIEF_PHYSICIAN" or "GENERAL_MANAGER") ?? g.First();
            x.Exec("UPDATE dbo.OrgUnits SET ManagerStaffId=@m WHERE Id=@o", new { m = mgr.Id, o = x.Org[g.Key] });
            x.Exec("UPDATE dbo.Staff SET ManagerStaffId=@m WHERE OrgUnitId=@o AND Id<>@m", new { m = mgr.Id, o = x.Org[g.Key] });
        }
        x.Exec("UPDATE dbo.OrgUnits SET ManagerStaffId=@a WHERE Code=N'ADM-BT' AND ManagerStaffId IS NULL", new { a = x.AdminStaffId });
        _log($"Personel: {x.Staff.Count} (hekim {x.Staff.Count(s => s.StaffType == "Doctor")}, hemşire {x.Staff.Count(s => s.StaffType == "Nurse")})");
    }

    private void SeedSchedules(Ctx x)
    {
        foreach (var d in x.Staff.Where(s => s.SpecId != null && s.Role is "DOCTOR" or "SURGEON"))
        {
            var slot = x.Scalar<int>("SELECT SlotMinutes FROM dbo.Specialties WHERE Id=@SpecId", new { d.SpecId });
            var peers=x.Staff.Where(s=>s.SpecId==d.SpecId && s.Role is "DOCTOR" or "SURGEON").OrderBy(s=>s.Id).ToList();
            var idx=peers.FindIndex(s=>s.Id==d.Id);
            var days=new List<int>{1,2,3,4,5}; if(idx==0)days.Add(6);if(idx==1)days.Add(0);
            foreach (var day in days)
            {
                if (d.Role == "SURGEON" && day == (d.Id % 5) + 1) continue; // ameliyat günü
                x.Exec("INSERT dbo.DoctorSchedules(DoctorId,DayOfWeek,StartTime,EndTime,SlotMinutes,Room) VALUES(@Id,@day,'09:00','16:30',@slot,@room)",
                    new { d.Id, day, slot, room = "P-" + (100 + d.Id % 60) });
            }
        }
        foreach (var hol in new[] { (new DateTime(_today.Year, 1, 1), "Yılbaşı", "New Year's Day"), (new DateTime(_today.Year, 4, 23), "Ulusal Egemenlik ve Çocuk Bayramı", "National Sovereignty and Children's Day"), (new DateTime(_today.Year, 5, 1), "Emek ve Dayanışma Günü", "Labour Day"), (new DateTime(_today.Year, 5, 19), "Atatürk'ü Anma, Gençlik ve Spor Bayramı", "Youth and Sports Day"), (new DateTime(_today.Year, 7, 15), "Demokrasi ve Milli Birlik Günü", "Democracy Day"), (new DateTime(_today.Year, 8, 30), "Zafer Bayramı", "Victory Day"), (new DateTime(_today.Year, 10, 29), "Cumhuriyet Bayramı", "Republic Day") })
            x.Exec("IF NOT EXISTS (SELECT 1 FROM dbo.Holidays WHERE HolidayDate=@d) INSERT dbo.Holidays(HolidayDate,NameTr,NameEn) VALUES(@d,@tr,@en)", new { d = hol.Item1, tr = hol.Item2, en = hol.Item3 });
    }

    // ---------- HASTALAR ----------
    private List<PatientPlan> PlanPatients(int n)
    {
        var list = new List<PatientPlan>();
        for (int i = 0; i < n; i++)
        {
            var p = Person(0.52);
            var age = R.NextDouble() < 0.12 ? R.Next(0, 17) : R.Next(18, 90);
            list.Add(new PatientPlan { First = p.First, Last = p.Last, Gender = p.Gender, Birth = _today.AddYears(-age).AddDays(-R.Next(0, 364)), City = Pick(Cities) });
        }
        return list;
    }

    private void SeedPatients(Ctx x, List<PatientPlan> plans, int portalCount)
    {
        var no = 100000;
        var blood = new[] { "A+", "A-", "B+", "B-", "AB+", "AB-", "0+", "0-" };
        for (int i = 0; i < plans.Count; i++)
        {
            var p = plans[i];
            var pno = "H-" + (++no).ToString("D8");
            string email = null; // e-posta, randevu teyit aramasında hastadan alınır
            int? inst = Chance(0.45) ? Pick(x.Institutions) : null;
            var id = x.Id(@"INSERT dbo.Patients(PatientNo,FirstName,LastName,BirthDate,Gender,IdType,Phone,Email,City,BloodType,InstitutionId,EmergencyContact,CreatedBy,CreatedAt)
OUTPUT INSERTED.Id VALUES(@pno,@First,@Last,@Birth,@Gender,N'None',@ph,@email,@City,@bt,@inst,@ec,@by,@at)",
                new { pno, p.First, p.Last, p.Birth, p.Gender, ph = Phone(), email, p.City, bt = Chance(0.7) ? Pick(blood) : null, inst, ec = Chance(0.5) ? "Yakını: " + Pick(MaleNames) + " " + p.Last + " · " + Phone() : null, by = x.AdminUserId, at = _now.AddDays(-R.Next(1, 900)) });
            var row = new PatientRow { Id = id, No = pno, First = p.First, Last = p.Last, Gender = p.Gender, Birth = p.Birth };
            x.Patients.Add(row);
            if (Chance(0.18))
                x.Exec("INSERT dbo.PatientAllergies(PatientId,Allergen,Reaction,Severity,RecordedBy) VALUES(@id,@a,@r,@s,@u)",
                    new { id, a = Pick(new[] { "Penisilin", "Aspirin", "Lateks", "Fıstık", "İyotlu kontrast madde", "Sülfonamid", "Polen" }), r = Pick(new[] { "Döküntü", "Kaşıntı", "Nefes darlığı", "Ödem" }), s = Pick(new[] { "Mild", "Moderate", "Severe" }), u = x.AdminUserId });
            if (Chance(0.35))
                x.Exec("INSERT dbo.PatientHistory(PatientId,HistoryType,Description,SinceDate,RecordedBy) VALUES(@id,@t,@d,@since,@u)",
                    new { id, t = Pick(new[] { "Chronic", "Medical", "Surgical", "Family", "Habit" }), d = Pick(new[] { "Hipertansiyon", "Tip 2 diyabet", "Astım", "Hipotiroidi", "Apendektomi öyküsü", "Ailede koroner arter hastalığı", "Sigara kullanımı (10 paket-yıl)", "Migren" }), since = _today.AddYears(-R.Next(1, 15)), u = x.AdminUserId });
        }
        _log($"Hastalar: {x.Patients.Count}");
    }

    // ---------- KATALOGLAR ----------
    private static readonly (string Ing, string Form, string[] Strengths, string Unit)[] DrugBases =
    {
        ("Parasetamol","Tablet",new[]{"500 mg","1000 mg"},"tablet"),("İbuprofen","Tablet",new[]{"200 mg","400 mg","600 mg"},"tablet"),("Amoksisilin","Kapsül",new[]{"500 mg"},"kapsül"),
        ("Amoksisilin + Klavulanik asit","Tablet",new[]{"625 mg","1000 mg"},"tablet"),("Sefuroksim","Tablet",new[]{"250 mg","500 mg"},"tablet"),("Seftriakson","Flakon",new[]{"1 g"},"flakon"),
        ("Azitromisin","Tablet",new[]{"500 mg"},"tablet"),("Siprofloksasin","Tablet",new[]{"500 mg"},"tablet"),("Metformin","Tablet",new[]{"500 mg","850 mg","1000 mg"},"tablet"),
        ("Atorvastatin","Tablet",new[]{"10 mg","20 mg","40 mg"},"tablet"),("Rosuvastatin","Tablet",new[]{"10 mg","20 mg"},"tablet"),("Amlodipin","Tablet",new[]{"5 mg","10 mg"},"tablet"),
        ("Ramipril","Tablet",new[]{"2.5 mg","5 mg","10 mg"},"tablet"),("Losartan","Tablet",new[]{"50 mg","100 mg"},"tablet"),("Metoprolol","Tablet",new[]{"50 mg","100 mg"},"tablet"),
        ("Bisoprolol","Tablet",new[]{"5 mg","10 mg"},"tablet"),("Asetilsalisilik asit","Tablet",new[]{"100 mg"},"tablet"),("Klopidogrel","Tablet",new[]{"75 mg"},"tablet"),
        ("Varfarin","Tablet",new[]{"5 mg"},"tablet"),("Enoksaparin","Kullanıma hazır enjektör",new[]{"4000 IU","6000 IU"},"enjektör"),("Heparin","Flakon",new[]{"25000 IU"},"flakon"),
        ("Pantoprazol","Tablet",new[]{"20 mg","40 mg"},"tablet"),("Omeprazol","Kapsül",new[]{"20 mg","40 mg"},"kapsül"),("Ondansetron","Ampul",new[]{"4 mg","8 mg"},"ampul"),
        ("Metoklopramid","Ampul",new[]{"10 mg"},"ampul"),("Levotiroksin","Tablet",new[]{"50 mcg","75 mcg","100 mcg"},"tablet"),("İnsülin glarjin","Kalem",new[]{"100 IU/mL"},"kalem"),
        ("İnsülin aspart","Kalem",new[]{"100 IU/mL"},"kalem"),("Salbutamol","İnhaler",new[]{"100 mcg"},"inhaler"),("Budesonid + Formoterol","İnhaler",new[]{"160/4.5 mcg"},"inhaler"),
        ("Montelukast","Tablet",new[]{"10 mg"},"tablet"),("Setirizin","Tablet",new[]{"10 mg"},"tablet"),("Prednizolon","Tablet",new[]{"5 mg","20 mg"},"tablet"),
        ("Metilprednizolon","Flakon",new[]{"40 mg","250 mg"},"flakon"),("Deksametazon","Ampul",new[]{"8 mg"},"ampul"),("Furosemid","Ampul",new[]{"20 mg"},"ampul"),
        ("Spironolakton","Tablet",new[]{"25 mg","100 mg"},"tablet"),("Sertralin","Tablet",new[]{"50 mg","100 mg"},"tablet"),("Essitalopram","Tablet",new[]{"10 mg","20 mg"},"tablet"),
        ("Ketiapin","Tablet",new[]{"25 mg","100 mg"},"tablet"),("Levetirasetam","Tablet",new[]{"500 mg","1000 mg"},"tablet"),("Gabapentin","Kapsül",new[]{"300 mg"},"kapsül"),
        ("Tramadol","Kapsül",new[]{"50 mg"},"kapsül"),("Morfin","Ampul",new[]{"10 mg"},"ampul"),("Parasetamol","İnfüzyon",new[]{"1 g/100 mL"},"şişe"),
        ("Sodyum klorür %0.9","İnfüzyon",new[]{"100 mL","500 mL","1000 mL"},"torba"),("Dekstroz %5","İnfüzyon",new[]{"500 mL"},"torba"),("Ringer laktat","İnfüzyon",new[]{"500 mL"},"torba"),
        ("Potasyum klorür","Ampul",new[]{"10 mEq"},"ampul"),("Magnezyum sülfat","Ampul",new[]{"15%"},"ampul"),("Lidokain","Ampul",new[]{"2%"},"ampul"),
        ("Propofol","Ampul",new[]{"200 mg/20 mL"},"ampul"),("Midazolam","Ampul",new[]{"5 mg"},"ampul"),("Rokuronyum","Flakon",new[]{"50 mg"},"flakon"),
        ("Sefazolin","Flakon",new[]{"1 g"},"flakon"),("Meropenem","Flakon",new[]{"1 g"},"flakon"),("Vankomisin","Flakon",new[]{"500 mg","1 g"},"flakon"),
        ("Piperasilin + Tazobaktam","Flakon",new[]{"4.5 g"},"flakon"),("Flukonazol","Kapsül",new[]{"150 mg"},"kapsül"),("Asiklovir","Tablet",new[]{"400 mg","800 mg"},"tablet"),
        ("Demir sülfat","Tablet",new[]{"80 mg"},"tablet"),("Folik asit","Tablet",new[]{"5 mg"},"tablet"),("D vitamini","Damla",new[]{"400 IU/damla"},"şişe"),
        ("B12 vitamini","Ampul",new[]{"1000 mcg"},"ampul"),("Allopurinol","Tablet",new[]{"100 mg","300 mg"},"tablet"),("Kolşisin","Tablet",new[]{"0.5 mg"},"tablet"),
        ("Diklofenak","Ampul",new[]{"75 mg"},"ampul"),("Naproksen","Tablet",new[]{"275 mg","550 mg"},"tablet"),("Tiyokolşikosid","Kapsül",new[]{"4 mg"},"kapsül"),
        ("Hidroklorotiyazid","Tablet",new[]{"12.5 mg","25 mg"},"tablet"),("Digoksin","Tablet",new[]{"0.25 mg"},"tablet"),("Amiodaron","Tablet",new[]{"200 mg"},"tablet"),
        ("Nitrogliserin","Dil altı tablet",new[]{"0.5 mg"},"tablet"),("Adrenalin","Ampul",new[]{"1 mg"},"ampul"),("Atropin","Ampul",new[]{"0.5 mg"},"ampul"),
        ("Simetikon","Çiğneme tableti",new[]{"80 mg"},"tablet"),("Laktuloz","Şurup",new[]{"670 mg/mL"},"şişe"),("Loperamid","Kapsül",new[]{"2 mg"},"kapsül"),
        ("Klaritromisin","Tablet",new[]{"500 mg"},"tablet"),("Doksisiklin","Kapsül",new[]{"100 mg"},"kapsül"),("Nitrofurantoin","Kapsül",new[]{"100 mg"},"kapsül"),
        ("Trimetoprim + Sülfametoksazol","Tablet",new[]{"160/800 mg"},"tablet"),("Hidroksiklorokin","Tablet",new[]{"200 mg"},"tablet"),("Metotreksat","Tablet",new[]{"2.5 mg"},"tablet"),
        ("Tamsulosin","Kapsül",new[]{"0.4 mg"},"kapsül"),("Finasterid","Tablet",new[]{"5 mg"},"tablet"),("Alendronat","Tablet",new[]{"70 mg"},"tablet"),
        ("Kalsiyum karbonat + D3","Efervesan tablet",new[]{"1000 mg/880 IU"},"tablet"),("Siklofosfamid","Flakon",new[]{"500 mg","1 g"},"flakon"),("Karboplatin","Flakon",new[]{"150 mg","450 mg"},"flakon"),
        ("Paklitaksel","Flakon",new[]{"100 mg","300 mg"},"flakon"),("Oksaliplatin","Flakon",new[]{"50 mg","100 mg"},"flakon"),("5-Florourasil","Flakon",new[]{"500 mg"},"flakon"),
        ("Granisetron","Ampul",new[]{"3 mg"},"ampul"),("Fentanil","Ampul",new[]{"100 mcg"},"ampul"),("Ketamin","Flakon",new[]{"500 mg"},"flakon"),
        ("Klorheksidin","Gargara",new[]{"0.12%"},"şişe"),("Povidon iyot","Solüsyon",new[]{"10%"},"şişe"),("Mupirosin","Pomad",new[]{"2%"},"tüp"),
        ("Hidrokortizon","Krem",new[]{"1%"},"tüp"),("Fusidik asit","Krem",new[]{"2%"},"tüp"),("Gentamisin","Göz damlası",new[]{"0.3%"},"şişe"),
        ("Tropikamid","Göz damlası",new[]{"1%"},"şişe"),("Latanoprost","Göz damlası",new[]{"0.005%"},"şişe"),("Oksimetazolin","Burun spreyi",new[]{"0.05%"},"şişe"),
    };

    private static readonly (string Name, string Cat, string Unit, string[] Variants)[] MaterialBases =
    {
        ("Steril cerrahi eldiven","Sarf","kutu",new[]{"6.5","7","7.5","8","8.5"}),("Muayene eldiveni (nitril)","Sarf","kutu",new[]{"S","M","L","XL"}),("Enjektör","Sarf","adet",new[]{"2 mL","5 mL","10 mL","20 mL","50 mL"}),
        ("İntravenöz kanül","Sarf","adet",new[]{"16G","18G","20G","22G","24G"}),("Serum seti","Sarf","adet",new[]{"standart","ışık korumalı","pompa uyumlu"}),("Üriner kateter (Foley)","Sarf","adet",new[]{"12 Fr","14 Fr","16 Fr","18 Fr"}),
        ("Steril gazlı bez","Sarf","paket",new[]{"5x5","7.5x7.5","10x10"}),("Flaster","Sarf","rulo",new[]{"1.25 cm","2.5 cm","5 cm"}),("Elastik bandaj","Sarf","adet",new[]{"6 cm","8 cm","10 cm","15 cm"}),
        ("Cerrahi maske","Koruyucu","kutu",new[]{"3 katlı","FFP2","FFP3"}),("Tek kullanımlık önlük","Koruyucu","adet",new[]{"M","L","XL"}),("Bone","Koruyucu","paket",new[]{"standart"}),
        ("Galoş","Koruyucu","paket",new[]{"standart"}),("Sütür (emilebilir)","Cerrahi","kutu",new[]{"2-0","3-0","4-0","5-0"}),("Sütür (emilmeyen)","Cerrahi","kutu",new[]{"2-0","3-0","4-0","5-0"}),
        ("Bistüri ucu","Cerrahi","kutu",new[]{"No 10","No 11","No 15","No 20","No 23"}),("Cerrahi örtü seti","Cerrahi","set",new[]{"genel","ortopedi","kadın doğum","göz"}),("Dren","Cerrahi","adet",new[]{"10 Fr","12 Fr","15 Fr","19 Fr"}),
        ("Vakum tüp","Laboratuvar","kutu",new[]{"EDTA","Biyokimya (jel)","Sitrat","Heparin"}),("İdrar kabı","Laboratuvar","paket",new[]{"steril","non-steril"}),("Kan kültür şişesi","Laboratuvar","kutu",new[]{"aerob","anaerob","pediatrik"}),
        ("Pipet ucu","Laboratuvar","paket",new[]{"10 µL","200 µL","1000 µL"}),("Lam","Laboratuvar","kutu",new[]{"standart","pozitif yüklü"}),("Reaktif kiti","Laboratuvar","kit",new[]{"glukoz","kreatinin","ALT","AST","TSH","CRP","HbA1c","troponin"}),
        ("EKG elektrodu","Tıbbi cihaz sarfı","paket",new[]{"erişkin","pediatrik"}),("Oksijen maskesi","Solunum","adet",new[]{"erişkin","pediatrik","rezervuarlı"}),("Nazal kanül","Solunum","adet",new[]{"erişkin","pediatrik"}),
        ("Endotrakeal tüp","Solunum","adet",new[]{"6.0","6.5","7.0","7.5","8.0"}),("Aspirasyon kateteri","Solunum","adet",new[]{"10 Fr","12 Fr","14 Fr"}),("Ventilatör devresi","Solunum","adet",new[]{"erişkin","pediatrik","neonatal"}),
        ("Kontrast madde enjektörü","Radyoloji","adet",new[]{"BT","MR"}),("Ultrason jeli","Radyoloji","şişe",new[]{"250 mL","5 L"}),("Röntgen kurşun önlük kılıfı","Radyoloji","adet",new[]{"standart"}),
        ("Diyaliz filtresi","Diyaliz","adet",new[]{"1.4 m²","1.8 m²","2.1 m²"}),("Diyaliz kan hattı seti","Diyaliz","set",new[]{"standart"}),("Fistül iğnesi","Diyaliz","adet",new[]{"15G","16G","17G"}),
        ("Sterilizasyon poşeti","Sterilizasyon","rulo",new[]{"7.5 cm","10 cm","15 cm","25 cm"}),("Kimyasal indikatör","Sterilizasyon","kutu",new[]{"sınıf 4","sınıf 5","sınıf 6"}),("Bowie-Dick test paketi","Sterilizasyon","adet",new[]{"standart"}),
        ("Yüzey dezenfektanı","Temizlik","bidon",new[]{"1 L","5 L"}),("El antiseptiği","Temizlik","şişe",new[]{"500 mL","1 L"}),("Çöp poşeti (tıbbi atık)","Temizlik","rulo",new[]{"orta","büyük"}),
        ("Kesici-delici atık kutusu","Temizlik","adet",new[]{"1.5 L","5 L","10 L"}),("A4 fotokopi kağıdı","Ofis","koli",new[]{"80 g"}),("Barkod etiketi","Ofis","rulo",new[]{"50x25","38x25","hasta bilekliği"}),
        ("Yazıcı toneri","Ofis","adet",new[]{"siyah","renkli set"}),("Hasta bilekliği","Ofis","kutu",new[]{"erişkin","çocuk","alerji (kırmızı)"}),("Yatak çarşafı","Tekstil","adet",new[]{"tek","çift"}),
        ("Hasta önlüğü","Tekstil","adet",new[]{"M","L","XL"}),("Battaniye","Tekstil","adet",new[]{"standart"}),("Termometre kılıfı","Sarf","kutu",new[]{"standart"}),
        ("Glukometre stribi","Sarf","kutu",new[]{"50'li"}),("Lanset","Sarf","kutu",new[]{"standart","pediatrik"}),("Nebülizatör maskesi","Solunum","adet",new[]{"erişkin","pediatrik"}),
    };

    private void SeedCatalogs(Ctx x)
    {
        int code = 1;
        var meds = new List<int>();
        var expanded = new List<(string Name, string Ing, string Form, string Str, string Unit)>();
        foreach (var d in DrugBases) foreach (var s in d.Strengths) expanded.Add(($"{d.Ing} {s} {d.Form.ToLowerInvariant()}", d.Ing, d.Form, s, d.Unit));
        // paket büyüklüğü varyantlarıyla 300 kaleme tamamla
        var packs = new[] { "", " (10'lu)", " (20'li)", " (30'lu)", " (hastane ambalajı)" };
        int pi = 0;
        var all = new List<(string Name, string Ing, string Form, string Str, string Unit)>(expanded);
        while (all.Count < 300) { var e = expanded[pi % expanded.Count]; var suffix = packs[1 + (pi / expanded.Count) % (packs.Length - 1)]; all.Add((e.Name + suffix, e.Ing, e.Form, e.Str, e.Unit)); pi++; }
        foreach (var m in all.Take(300))
            meds.Add(x.Id(@"INSERT dbo.Medications(Code,Name,ActiveIngredient,Form,Strength,Unit,CriticalLevel,UnitPrice) OUTPUT INSERTED.Id VALUES(@c,@Name,@Ing,@Form,@Str,@Unit,@crit,@price)",
                new { c = "ILC-" + (code++).ToString("D4"), m.Name, m.Ing, m.Form, m.Str, m.Unit, crit = R.Next(10, 60), price = Math.Round((decimal)(R.NextDouble() * 400 + 5), 2) }));
        code = 1;
        var mats = new List<(string Name, string Cat, string Unit)>();
        foreach (var b in MaterialBases) foreach (var v in b.Variants) mats.Add(($"{b.Name} {v}", b.Cat, b.Unit));
        var brands = new[] { "Tip A", "Tip B", "Ekonomik", "Premium" };
        var basic = mats.ToList(); int bi = 0;
        while (mats.Count < 500) { var b = basic[bi % basic.Count]; mats.Add(($"{b.Name} ({brands[(bi / basic.Count) % brands.Length]})", b.Cat, b.Unit)); bi++; }
        foreach (var m in mats.Take(500))
            x.Exec("INSERT dbo.Materials(Code,Name,Category,Unit,CriticalLevel,LastUnitPrice) VALUES(@c,@Name,@Cat,@Unit,@crit,@price)",
                new { c = "MLZ-" + (code++).ToString("D4"), m.Name, m.Cat, m.Unit, crit = R.Next(5, 80), price = Math.Round((decimal)(R.NextDouble() * 900 + 2), 2) });
        _log("İlaç (300) ve malzeme (500) kataloğu oluşturuldu.");
    }

    // ---------- RANDEVU, MUAYENE, REÇETE ----------
    private static readonly (string Code, string Text)[] Diagnoses =
    {
        ("I10","Esansiyel (primer) hipertansiyon"),("E11.9","Tip 2 diabetes mellitus, komplikasyonsuz"),("J06.9","Akut üst solunum yolu enfeksiyonu"),("M54.5","Bel ağrısı"),
        ("K21.9","Gastroözofageal reflü hastalığı"),("J45.9","Astım"),("R51","Baş ağrısı"),("I25.1","Aterosklerotik kalp hastalığı"),("N39.0","İdrar yolu enfeksiyonu"),
        ("E03.9","Hipotiroidi"),("M17.1","Primer gonartroz"),("F41.1","Yaygın anksiyete bozukluğu"),("L20.9","Atopik dermatit"),("H52.1","Miyopi"),("J30.4","Alerjik rinit"),
        ("K29.7","Gastrit"),("R10.4","Karın ağrısı"),("D50.9","Demir eksikliği anemisi"),("M79.1","Miyalji"),("Z00.0","Genel sağlık muayenesi"),
    };

    private void SeedAppointmentsAndExams(Ctx x)
    {
        var doctors = x.Staff.Where(s => s.SpecId != null && s.Role is "DOCTOR" or "SURGEON").ToList();
        var registrars = x.ByRole("REGISTRAR").ToList();
        var meds = x.Q<int>("SELECT Id FROM dbo.Medications");
        var tariffs = x.Q<(string Code, decimal Price)>("SELECT Code, Price FROM dbo.ServiceTariffs").ToDictionary(t => t.Code, t => t.Price);
        var specFee = x.Q<(int Id, string Code, int Slot)>("SELECT Id, Code, SlotMinutes FROM dbo.Specialties").ToDictionary(s => s.Id);
        var used = new HashSet<(int, DateTime)>();
        var patientBusy = new HashSet<(int, DateTime)>();
        int appts = 0, exams = 0, rx = 0;
        var examIds = new List<(int ExamId, int PatientId, int DoctorId, DateTime At)>();
        while ((appts < 3000 || exams < 2000) && appts < 3600)
        {
            var d = Pick(doctors);
            var dayOffset = R.Next(-100, 26);
            var day = _today.AddDays(dayOffset);
            if (x.Scalar<int>("SELECT COUNT(*) FROM dbo.DoctorSchedules WHERE DoctorId=@Id AND DayOfWeek=@dow", new {d.Id,dow=(int)day.DayOfWeek})==0) continue;
            var slot = specFee[d.SpecId.Value].Slot;
            var slots = (int)((7.5 * 60) / slot);
            var startLocal = day.AddHours(9).AddMinutes(R.Next(slots) * slot);
            if (startLocal.Hour == 12 || !used.Add((d.Id, startLocal))) continue;
            var p = Pick(x.Patients);
            if (!patientBusy.Add((p.Id, startLocal))) continue;
            var start = Utc(startLocal);
            var past = start < _now.AddHours(-1);
            string status;
            if (past) { var r = R.NextDouble(); status = r < 0.84 ? "Completed" : r < 0.92 ? "NoShow" : "Cancelled"; }
            else { status = Chance(0.06) ? "Cancelled" : "Scheduled"; }
            var source = Pick(new[] { "Desktop", "Desktop", "Phone", "Web" });
            var id = x.Id(@"INSERT dbo.Appointments(PatientId,DoctorId,SpecialtyId,StartAt,EndAt,Status,Source,CancelReason,CreatedBy,CreatedAt) OUTPUT INSERTED.Id
VALUES(@pid,@did,@sid,@start,@end,@status,@source,@cr,@by,@created)",
                new { pid = p.Id, did = d.Id, sid = d.SpecId, start, end = start.AddMinutes(slot), status, source, cr = status == "Cancelled" ? Pick(new[] { "Hasta talebiyle iptal", "Hekim izni", "Hasta ulaşılamadı" }) : null, by = Pick(registrars).UserId, created = start.AddDays(-R.Next(1, 20)) });
            appts++;
            if (status == "Completed" && exams < 2000)
            {
                var dx = Pick(Diagnoses);
                var signed = start.AddMinutes(slot - 2);
                var tpl = x.Scalar<string>("SELECT TemplateCode FROM dbo.Specialties WHERE Id=@SpecId", new { d.SpecId }) ?? "GENERAL";
                var eid = x.Id(@"INSERT dbo.Examinations(PatientId,DoctorId,SpecialtyId,AppointmentId,TemplateCode,Complaint,History,Findings,DiagnosisCode,DiagnosisText,PlanText,PatientSummary,Status,StartedAt,SignedAt,SignedBy)
OUTPUT INSERTED.Id VALUES(@pid,@did,@sid,@id,@tpl,@comp,@hist,@find,@dc,@dt,@plan,@sum,N'Signed',@start,@signed,@du)",
                    new { pid = p.Id, did = d.Id, sid = d.SpecId, id, tpl, comp = Pick(new[] { "Kontrol muayenesi", "Son bir haftadır devam eden yakınma", "Halsizlik ve yorgunluk", "Ağrı şikâyeti", "Tetkik sonuçlarının değerlendirilmesi" }), hist = "Özgeçmişte belirgin özellik yok.", find = "Genel durum iyi, bilinç açık, koopere. Sistem muayenesi olağan.", dc = dx.Code, dt = dx.Text, plan = Pick(new[] { "Tedavi düzenlendi, 1 ay sonra kontrol.", "Tetkikler istendi, sonuçlarla kontrol.", "Yaşam tarzı önerileri verildi." }), sum = "Muayeneniz tamamlandı. Önerilen tedaviyi düzenli kullanınız; şikâyetleriniz artarsa hastanemize başvurunuz.", start, signed, du = d.UserId });
                exams++;
                examIds.Add((eid, p.Id, d.Id, signed));
                x.Exec("INSERT dbo.Vitals(PatientId,ExamId,RecordedBy,RecordedAt,Pulse,Systolic,Diastolic,Temperature,SpO2,WeightKg,HeightCm) VALUES(@pid,@eid,@u,@at,@pu,@sy,@di,@t,@sp,@w,@h)",
                    new { pid = p.Id, eid, u = d.UserId, at = start, pu = R.Next(60, 100), sy = R.Next(105, 150), di = R.Next(65, 95), t = Math.Round(36.2 + R.NextDouble() * 1.2, 1), sp = R.Next(94, 100), w = Math.Round(50 + R.NextDouble() * 45, 1), h = R.Next(150, 192) });
                var code = "MUA-" + specFee[d.SpecId.Value].Code;
                AddInvoiceLine(x, p.Id, code, tariffs.TryGetValue(code, out var fee) ? fee : 1000m, "Exam", eid, signed, d.UserId);
                if (rx < 1000 && Chance(0.6))
                {
                    var rxLocal = AppointmentService.ToLocal(signed);
                    var rid = x.Id("INSERT dbo.Prescriptions(PrescriptionNo,PatientId,ExamId,DoctorId,Status,Notes,CreatedAt) OUTPUT INSERTED.Id VALUES(@no,@pid,@eid,@did,N'Active',NULL,@at)",
                        new { no = Num("RX", rxLocal), pid = p.Id, eid, did = d.Id, at = signed });
                    rx++;
                    var count = R.Next(1, 4); var chosen = new HashSet<int>();
                    for (int k = 0; k < count; k++)
                    {
                        var med = Pick(meds); if (!chosen.Add(med)) continue;
                        var days = Pick(new[] { 5, 7, 10, 14, 30 }); var qty = Pick(new[] { 1, 2, 3 });
                        var dispensed = signed < _now.AddDays(-2) && Chance(0.7) ? qty : 0;
                        x.Exec("INSERT dbo.PrescriptionItems(PrescriptionId,MedicationId,Dosage,Frequency,Days,Quantity,DispensedQty) VALUES(@rid,@med,@dos,@fr,@days,@qty,@disp)",
                            new { rid, med, dos = Pick(new[] { "1x1", "2x1", "3x1", "1x2" }), fr = Pick(new[] { "Günde 1 kez", "Günde 2 kez, tok", "Günde 3 kez, aç", "Gerektiğinde" }), days, qty, disp = dispensed });
                    }
                    x.Exec(@"UPDATE dbo.Prescriptions SET Status=CASE WHEN NOT EXISTS (SELECT 1 FROM dbo.PrescriptionItems WHERE PrescriptionId=@rid AND DispensedQty<Quantity) THEN N'Dispensed'
 WHEN EXISTS (SELECT 1 FROM dbo.PrescriptionItems WHERE PrescriptionId=@rid AND DispensedQty>0) THEN N'PartiallyDispensed' ELSE N'Active' END WHERE Id=@rid", new { rid });
                }
            }
        }
        // bugünkü kuyruk: bugün için planlı randevuların bir kısmı kabul edilmiş
        var todays = x.Q<(int Id, int SpecialtyId, DateTime StartAt)>("SELECT Id, SpecialtyId, StartAt FROM dbo.Appointments WHERE Status=N'Scheduled' AND StartAt>=@a AND StartAt<@b ORDER BY StartAt", new { a = Utc(_today), b = Utc(_today.AddDays(1)) });
        var qn = new Dictionary<int, int>();
        foreach (var t in todays.Where(t=>t.StartAt>=_now.AddMinutes(-10)&&t.StartAt<=_now.AddMinutes(45)).Where((_, i) => i % 2 == 0))
        {
            qn.TryGetValue(t.SpecialtyId, out var n); qn[t.SpecialtyId] = ++n;
            var codeP = x.Scalar<string>("SELECT Code FROM dbo.Specialties WHERE Id=@SpecialtyId", new { t.SpecialtyId });
            x.Exec("INSERT dbo.QueueTickets(AppointmentId,SpecialtyId,QueueDate,TicketNo,DisplayCode) VALUES(@Id,@SpecialtyId,@d,@n,@code)", new { t.Id, t.SpecialtyId, d = _today, n, code = codeP[..Math.Min(3, codeP.Length)] + "-" + n.ToString("D3") });
            x.Exec("UPDATE dbo.Appointments SET Status=N'CheckedIn' WHERE Id=@Id", new { t.Id });
        }
        _examPool = examIds;
        _log($"Randevu: {appts}, muayene: {exams}, reçete: {rx}");
    }

    private List<(int ExamId, int PatientId, int DoctorId, DateTime At)> _examPool = new();
    private readonly Dictionary<int, (int Id, DateTime At, decimal Total)> _openInvoice = new();

    /// <summary>Geçmiş tarihli fatura satırı: aynı gün içindeki işlemler hastanın aynı faturasında toplanır; kurum payı ayrıca hesaplanır.</summary>
    private void AddInvoiceLine(Ctx x, int patientId, string tariffCode, decimal price, string refType, int? refId, DateTime atUtc, int userId, int qty = 1, string description = null)
    {
        var local = AppointmentService.ToLocal(atUtc);
        int invoiceId;
        if (_openInvoice.TryGetValue(patientId, out var inv) && AppointmentService.ToLocal(inv.At).Date == local.Date) invoiceId = inv.Id;
        else
        {
            var instId = x.Scalar<int?>("SELECT InstitutionId FROM dbo.Patients WHERE Id=@patientId", new { patientId });
            invoiceId = x.Id(@"INSERT dbo.Invoices(InvoiceNo,PatientId,InstitutionId,IssuedAt,Total,InstitutionShare,PatientShare,CreatedBy) OUTPUT INSERTED.Id VALUES(@no,@patientId,@instId,@atUtc,0,0,0,@userId)",
                new { no = Num("FT", local), patientId, instId, atUtc, userId });
            _openInvoice[patientId] = (invoiceId, atUtc, 0);
        }
        var tid = x.Scalar<int?>("SELECT Id FROM dbo.ServiceTariffs WHERE Code=@tariffCode", new { tariffCode });
        x.Exec("INSERT dbo.InvoiceLines(InvoiceId,TariffId,Description,Quantity,UnitPrice,RefType,RefId) VALUES(@invoiceId,@tid,@desc,@qty,@price,@refType,@refId)",
            new { invoiceId, tid, desc = description ?? x.Scalar<string>("SELECT NameTr FROM dbo.ServiceTariffs WHERE Code=@tariffCode", new { tariffCode }) ?? tariffCode, qty, price, refType, refId });
        FinanceService.Recalculate(x.C, x.T, invoiceId);
    }

    // ---------- LABORATUVAR ----------
    private void SeedLab(Ctx x)
    {
        var tests = x.Q<(int Id, string Code, string SampleType, string Unit, decimal? RefLow, decimal? RefHigh, decimal? RefLowF, decimal? RefHighF, decimal Price)>("SELECT Id, Code, SampleType, Unit, RefLow, RefHigh, RefLowF, RefHighF, Price FROM dbo.LabTests WHERE IsActive=1");
        var techs = x.ByRole("LAB_TECH").ToList(); var specs = x.ByRole("LAB_SPECIALIST").ToList(); var nurses = x.ByRole("NURSE").ToList();
        int n = 0;
        var pool = _examPool.OrderBy(_ => R.Next()).ToList();
        int pi = 0;
        while (n < 1500)
        {
            var e = pool[pi++ % pool.Count];
            var group = tests.GroupBy(t => t.SampleType).OrderBy(_ => R.Next()).First().OrderBy(_ => R.Next()).Take(R.Next(2, 6)).ToList();
            var ordered = e.At.AddMinutes(5);
            var local = AppointmentService.ToLocal(ordered);
            var recent = ordered > _now.AddDays(-1);
            var r = R.NextDouble();
            var status = recent ? Pick(new[] { "Ordered", "Collected", "Accepted", "Resulted" }) : r < 0.9 ? "Approved" : r < 0.95 ? "Resulted" : "Rejected";
            var doctorUser = x.UserOfStaff[e.DoctorId];
            var tech = Pick(techs); var spec = Pick(specs);
            var collected = status == "Ordered" ? (DateTime?)null : ordered.AddMinutes(20);
            var accepted = status is "Ordered" or "Collected" ? (DateTime?)null : ordered.AddMinutes(50);
            var resulted = status is "Resulted" or "Approved" ? ordered.AddHours(3) : (DateTime?)null;
            var approved = status == "Approved" ? ordered.AddHours(4) : (DateTime?)null;
            var oid = x.Id(@"INSERT dbo.LabOrders(SampleNo,PatientId,ExamId,OrderedBy,OrderedAt,Priority,SampleType,Status,CollectedAt,CollectedBy,AcceptedAt,AcceptedBy,RejectReason,ResultedAt,ApprovedAt,ApprovedBy)
OUTPUT INSERTED.Id VALUES(@no,@pid,@eid,@ob,@ordered,@prio,@st,@status,@collected,@cb,@accepted,@ab,@rr,@resulted,@approved,@apb)",
                new { no = Num("L", local, 5), pid = e.PatientId, eid = e.ExamId, ob = e.DoctorId, ordered, prio = Chance(0.15) ? "Urgent" : "Routine", st = group[0].SampleType, status, collected, cb = collected != null ? Pick(nurses).UserId : (int?)null, accepted, ab = accepted != null && status != "Rejected" ? tech.UserId : (int?)null, rr = status == "Rejected" ? "Hemolizli numune" : null, resulted, approved, apb = approved != null ? spec.Id : (int?)null });
            if (status is "Resulted" or "Approved")
            {
                var female = x.Patients.First(p => p.Id == e.PatientId).Gender == "F";
                foreach (var t in group)
                {
                    var lo = female && t.RefLowF != null ? t.RefLowF : t.RefLow; var hi = female && t.RefHighF != null ? t.RefHighF : t.RefHigh;
                    decimal? val = null; string flag = null;
                    if (lo != null && hi != null)
                    {
                        var span = hi.Value - lo.Value;
                        var roll = R.NextDouble();
                        val = roll < 0.12 ? lo.Value - span * (decimal)(R.NextDouble() * 0.3) : roll < 0.25 ? hi.Value + span * (decimal)(R.NextDouble() * 0.4) : lo.Value + span * (decimal)R.NextDouble();
                        val = Math.Round(Math.Max(0, val.Value), 2);
                        flag = LabService.Flag(val, lo, hi);
                    }
                    x.Exec("INSERT dbo.LabResults(LabOrderId,LabTestId,ValueNumeric,ValueText,Unit,RefLow,RefHigh,Flag,EnteredBy,EnteredAt) VALUES(@oid,@tid,@val,@txt,@Unit,@lo,@hi,@flag,@u,@at)",
                        new { oid, tid = t.Id, val, txt = val == null ? "Negatif" : null, t.Unit, lo, hi, flag, u = tech.UserId, at = resulted });
                }
            }
            else if (status is not "Rejected")
                foreach (var t in group) x.Exec("INSERT dbo.LabResults(LabOrderId,LabTestId,Unit,RefLow,RefHigh) VALUES(@oid,@Id,@Unit,@RefLow,@RefHigh)", new { oid, t.Id, t.Unit, t.RefLow, t.RefHigh });
            if (status != "Rejected") AddInvoiceLine(x, e.PatientId, "LAB-GEN", group.Sum(t => t.Price), "LabOrder", oid, ordered, doctorUser, 1, "Laboratuvar tetkikleri (" + string.Join(", ", group.Select(t => t.Code)) + ")");
            n++;
        }
        _log($"Laboratuvar istemi: {n}");
    }

    // ---------- RADYOLOJİ / PACS ----------
    private void SeedRadiology(Ctx x)
    {
        var procs = x.Q<(int Id, string Code, string Modality, string BodyPart, decimal Price, string NameTr)>("SELECT Id, Code, Modality, BodyPart, Price, NameTr FROM dbo.RadiologyProcedures");
        var rads = x.ByRole("RADIOLOGIST").ToList(); var techs = x.ByRole("RAD_TECH").ToList();
        var pool = _examPool.OrderBy(_ => R.Next()).Take(300).ToList();
        int images = 0;
        int idx = 0;
        foreach (var e in pool)
        {
            var ordered = e.At.AddMinutes(10);
            var local = AppointmentService.ToLocal(ordered);
            var withImages = images < 100 && ordered < _now.AddDays(-1);
            // Görüntülü çalışmalar yalnız arşivde gerçek görüntüsü bulunan tetkiklerden seçilir
            var withLib = procs.Where(p => RadiologyLibrary.Has(p.Modality, p.BodyPart)).ToList();
            var proc = withImages && withLib.Count > 0 ? withLib[idx % withLib.Count] : procs[idx % procs.Count];
            var status = withImages ? (Chance(0.75) ? "Approved" : Chance(0.5) ? "PendingApproval" : "ImagesReady") : ordered < _now.AddDays(-1) ? (Chance(0.5) ? "Cancelled" : "Scheduled") : Pick(new[] { "Requested", "Scheduled" });
            if (!withImages && status == "Scheduled" && ordered < _now.AddDays(-3)) status = "Requested";
            var tech = Pick(techs); var rad = Pick(rads);
            var accession = Num("RAD", local);
            x.Exec(@"INSERT dbo.RadiologyOrders(AccessionNo,PatientId,ExamId,ProcedureId,OrderedBy,OrderedAt,Priority,ClinicalInfo,Status,ScheduledAt,PerformedAt,TechnicianId)
VALUES(@accession,@pid,@eid,@proc,@ob,@ordered,@prio,@info,N'Requested',@sched,@perf,@tech)",
                new { accession, pid = e.PatientId, eid = e.ExamId, proc = proc.Id, ob = e.DoctorId, ordered, prio = Chance(0.1) ? "Urgent" : "Routine", info = "Klinik ön tanı doğrultusunda değerlendirme.", sched = status is "Scheduled" or "ImagesReady" or "PendingApproval" or "Approved" ? ordered.AddHours(R.Next(2, 48)) : (DateTime?)null, perf = withImages ? ordered.AddHours(3) : (DateTime?)null, tech = withImages ? tech.Id : (int?)null });
            var oid = x.Scalar<int>("SELECT Id FROM dbo.RadiologyOrders WHERE AccessionNo=@accession", new { accession });
            if (withImages)
            {
                var patient = x.Patients.First(p => p.Id == e.PatientId);
                var studyUid = "2.25." + new System.Numerics.BigInteger(Guid.NewGuid().ToByteArray().Concat(new byte[] { 0 }).ToArray());
                var seriesUid = studyUid + ".1";
                var seriesId = x.Id("INSERT dbo.RadiologySeries(OrderId,SeriesNo,Description,Modality,SeriesUid) OUTPUT INSERTED.Id VALUES(@oid,1,@d,@m,@seriesUid)",
                    new { oid, d = proc.NameTr, m = proc.Modality, seriesUid });
                var lib = RadiologyLibrary.Pick(proc.Modality, proc.BodyPart, images + idx);
                var built = RadiologyLibrary.BuildDicom(lib, patient.No, $"{UsernamePolicy.Fold(patient.Last).ToUpperInvariant()}^{UsernamePolicy.Fold(patient.First).ToUpperInvariant()}",
                    studyUid, seriesUid, lib.Description, local.Date);
                var dcm = built.Dicom; var bp = built.Px;
                var info = DicomTools.Inspect(dcm);
                var fid = _files.Save(dcm, "Radiology", accession + ".dcm", tech.UserId, x.C, x.T);
                var pid = _files.Save(built.Preview, "RadiologyPreview", accession + ".png", tech.UserId, x.C, x.T, skipValidation: true);
                _writtenFiles.Add(_files.PathFor(fid)); _writtenFiles.Add(_files.PathFor(pid));
                x.Exec("UPDATE dbo.RadiologySeries SET Description=@d WHERE Id=@seriesId", new { d = lib.Description, seriesId });
                x.Exec(@"INSERT dbo.RadiologyImages(SeriesId,InstanceNo,FileId,PreviewFileId,Format,Width,Height,FrameCount,PixelSpacingRow,PixelSpacingCol,WindowCenter,WindowWidth,SopInstanceUid,TransferSyntax,IsSimulation,SourceNote,UploadedBy,UploadedAt)
VALUES(@seriesId,1,@fid,@pid,N'DICOM',@w,@h,@frames,@psr,@psc,@wc,@ww,@sop,@ts,0,@note,@u,@at)",
                    new { seriesId, fid, pid, w = bp.Width, h = bp.Height, frames = bp.Frames.Count, psr = bp.SpacingRow, psc = bp.SpacingCol, wc = bp.WindowCenter, ww = bp.WindowWidth, sop = info.SopInstanceUid, ts = info.TransferSyntaxName, note = lib.Note.Length > 300 ? lib.Note[..300] : lib.Note, u = tech.UserId, at = ordered.AddHours(3) });
                _imageSources.Add(new[] { accession + ".dcm", "Radyoloji (DICOM) · " + lib.Description, lib.Source, lib.License, lib.Url });
                images++;
                var f = RadiologyFindings.For(lib, R);
                if (status != "ImagesReady")
                {
                    var approvedAt = ordered.AddHours(R.Next(5, 30));
                    x.Exec(@"INSERT dbo.RadiologyReports(OrderId,Version,Findings,Impression,Status,AuthorId,CreatedAt,ApprovedBy,ApprovedAt) VALUES(@oid,1,@F,@I,@st,@a,@c,@ab,@aa)",
                        new { oid, f.F, f.I, st = status == "Approved" ? "Approved" : "Submitted", a = rad.Id, c = ordered.AddHours(4), ab = status == "Approved" ? rad.Id : (int?)null, aa = status == "Approved" ? approvedAt : (DateTime?)null });
                    x.Exec("UPDATE dbo.RadiologyOrders SET Status=N'ImagesReady' WHERE Id=@oid", new { oid });
                    if (status == "Approved") x.Exec("UPDATE dbo.RadiologyOrders SET Status=N'Approved', ApprovedAt=@approvedAt, ApprovedBy=@u WHERE Id=@oid", new { oid, approvedAt, u = rad.Id });
                    else x.Exec("UPDATE dbo.RadiologyOrders SET Status=N'PendingApproval' WHERE Id=@oid", new { oid });
                }
                else x.Exec("UPDATE dbo.RadiologyOrders SET Status=N'ImagesReady' WHERE Id=@oid", new { oid });
                AddInvoiceLine(x, e.PatientId, "RAD-GEN", proc.Price, "RadiologyOrder", oid, ordered, tech.UserId, 1, proc.NameTr);
            }
            else if (status != "Requested")
                x.Exec("UPDATE dbo.RadiologyOrders SET Status=@status WHERE Id=@oid", new { status, oid });
            idx++;
        }
        _log($"Radyoloji istemi: {pool.Count}, görüntü: {images}");
    }

    // ---------- YATIŞ, ACİL ----------
    private void SeedInpatient(Ctx x)
    {
        var beds = x.Q<(int Id, int WardId, string WardType)>("SELECT b.Id, b.WardId, w.WardType FROM dbo.Beds b JOIN dbo.Wards w ON w.Id=b.WardId ORDER BY b.Id");
        var docs = x.Staff.Where(s => s.SpecId != null && s.Role is "DOCTOR" or "SURGEON").ToList();
        var nurses = x.Staff.Where(s => s.Role is "NURSE" or "HEAD_NURSE").ToList();
        var free = x.Patients.Where(p => p.Birth < _today.AddYears(-1)).OrderBy(_ => R.Next()).ToList();
        int pi = 0, active = 0, discharged = 0;
        foreach (var b in beds)
        {
            var roll = R.NextDouble();
            if (roll < 0.62)
            {
                var p = free[pi++]; var d = Pick(docs);
                var admitted = _now.AddHours(-R.Next(6, 24 * 12));
                var aid = x.Id(@"INSERT dbo.Admissions(PatientId,BedId,DoctorId,SpecialtyId,Source,Reason,AdmittedAt,Status) OUTPUT INSERTED.Id VALUES(@pid,@bid,@did,@sid,@src,@reason,@at,N'Active')",
                    new { pid = p.Id, bid = b.Id, did = d.Id, sid = d.SpecId, src = Pick(new[] { "Outpatient", "Emergency", "Surgery", "Transfer" }), reason = Pick(new[] { "Tetkik ve tedavi", "Ameliyat sonrası izlem", "Pnömoni tedavisi", "Kan şekeri regülasyonu", "Göğüs ağrısı izlemi", "Dehidratasyon" }), at = admitted });
                x.Exec("UPDATE dbo.Beds SET Status=N'Occupied' WHERE Id=@Id", new { b.Id });
                active++;
                if (b.WardType is "ICU" or "CCU" or "PICU" or "NICU")
                    for (int h = 0; h < 6; h++)
                        x.Exec("INSERT dbo.IcuObservations(AdmissionId,At,Pulse,Systolic,Diastolic,SpO2,Gcs,VentilationMode,FluidInMl,FluidOutMl,RecordedBy) VALUES(@aid,@at,@pu,@sy,@di,@sp,@gcs,@vm,@fi,@fo,@u)",
                            new { aid, at = _now.AddHours(-h * 2), pu = R.Next(60, 120), sy = R.Next(90, 160), di = R.Next(50, 95), sp = R.Next(88, 100), gcs = R.Next(9, 16), vm = Pick(new[] { "Spontan", "CPAP", "SIMV", "Nazal O2" }), fi = R.Next(50, 250), fo = R.Next(40, 220), u = Pick(nurses).UserId });
                for (int t = 0; t < 2; t++)
                    x.Exec("INSERT dbo.NursingTasks(PatientId,AdmissionId,AssignedNurseId,TaskType,Description,DueAt,Status,CompletedAt) VALUES(@pid,@aid,@n,@tt,@desc,@due,@st,@done)",
                        new { pid = p.Id, aid, n = Pick(nurses).Id, tt = Pick(new[] { "Vitals", "Medication", "WoundCare", "Mobilization", "Hygiene" }), desc = Pick(new[] { "Vital bulguların takibi", "Planlı ilaç uygulaması", "Pansuman", "Mobilizasyon desteği" }), due = _now.AddHours(R.Next(-4, 8)), st = t == 0 ? "Done" : "Pending", done = t == 0 ? _now.AddHours(-1) : (DateTime?)null });
            }
            else if (roll < 0.66) x.Exec("UPDATE dbo.Beds SET Status=N'Cleaning' WHERE Id=@Id", new { b.Id });
            else if (roll < 0.68) x.Exec("UPDATE dbo.Beds SET Status=N'OutOfService' WHERE Id=@Id", new { b.Id });
        }
        // geçmiş (taburcu) yatışlar
        for (int i = 0; i < 180; i++)
        {
            var p = free[pi++ % free.Count]; var d = Pick(docs); var b = Pick(beds);
            var at = _now.AddDays(-R.Next(15, 200)); var days = R.Next(1, 10);
            var aid = x.Id(@"INSERT dbo.Admissions(PatientId,BedId,DoctorId,SpecialtyId,Source,Reason,AdmittedAt,DischargedAt,DischargeSummary,Status) OUTPUT INSERTED.Id VALUES(@pid,@bid,@did,@sid,N'Outpatient',N'Tetkik ve tedavi',@at,@dis,@sum,N'Discharged')",
                new { pid = p.Id, bid = b.Id, did = d.Id, sid = d.SpecId, at, dis = at.AddDays(days), sum = "Genel durumu iyi olarak, önerilerle taburcu edildi." });
            AddInvoiceLine(x, p.Id, b.WardType is "ICU" or "CCU" or "PICU" or "NICU" ? "YAT-YB" : "YAT-GUN", b.WardType is "ICU" or "CCU" or "PICU" or "NICU" ? 12500m : 3500m, "Admission", aid, at.AddDays(days), d.UserId, days);
            discharged++;
        }
        // acil servis
        var erDocs = x.ByRole("ER_DOCTOR").ToList();
        for (int i = 0; i < 220; i++)
        {
            var p = Pick(x.Patients);
            var arrived = i < 18 ? _now.AddMinutes(-R.Next(5, 300)) : _now.AddHours(-R.Next(6, 24 * 60));
            var current = i < 18;
            var status = current ? Pick(new[] { "Waiting", "InTreatment", "Observation" }) : Pick(new[] { "Discharged", "Discharged", "Discharged", "Referred" });
            if (current && x.Scalar<int>("SELECT COUNT(*) FROM dbo.EmergencyVisits WHERE PatientId=@Id AND Status IN (N'Waiting',N'InTreatment',N'Observation')", new { p.Id }) > 0) continue;
            var vid = x.Id(@"INSERT dbo.EmergencyVisits(PatientId,ArrivedAt,ArrivalMode,TriageCategory,Complaint,Status,DoctorId,DispositionAt,DispositionNote) OUTPUT INSERTED.Id VALUES(@pid,@arrived,@mode,@tri,@comp,@status,@doc,@disp,@note)",
                new { pid = p.Id, arrived, mode = Pick(new[] { "WalkIn", "WalkIn", "Ambulance", "Referral" }), tri = Pick(new[] { "Green", "Green", "Yellow", "Red" }), comp = Pick(new[] { "Karın ağrısı", "Göğüs ağrısı", "Ateş", "Baş dönmesi", "Düşme sonrası ağrı", "Nefes darlığı", "Alerjik reaksiyon" }), status, doc = status == "Waiting" ? (int?)null : Pick(erDocs).Id, disp = current ? (DateTime?)null : arrived.AddHours(R.Next(1, 6)), note = current ? null : "Tedavi sonrası öneriler verildi." });
            if (!current) AddInvoiceLine(x, p.Id, "ACL-MUA", 1600m, "Emergency", vid, arrived, Pick(erDocs).UserId);
        }
        // taburcu sonrası temizlik görevleri ve hemşire devir teslim
        var cleaners = x.Staff.Where(s => s.Role is "CLEANING_SUPERVISOR" or "STAFF").ToList();
        foreach (var b in x.Q<int>("SELECT Id FROM dbo.Beds WHERE Status=N'Cleaning'"))
            x.Exec("INSERT dbo.CleaningTasks(Area,TaskType,PlannedAt,AssignedStaffId,BedId,Status) VALUES(N'Yatak '+CAST(@b AS nvarchar(10)),N'BedTurnover',@at,@s,@b,N'Planned')", new { b, at = _now.AddMinutes(R.Next(10, 120)), s = Pick(cleaners).Id });
        var wards = x.Q<int>("SELECT Id FROM dbo.Wards");
        foreach (var w in wards)
            x.Exec("INSERT dbo.ShiftHandovers(WardId,FromNurseId,ToNurseId,At,Note,AcknowledgedAt) VALUES(@w,@a,@b,@at,@n,@ack)", new { w, a = Pick(nurses).Id, b = Pick(nurses).Id, at = _now.AddHours(-R.Next(1, 10)), n = "Servis stabil. İki hastada ağrı takibi, bir hastada sabah açlık kan şekeri istendi.", ack = _now.AddHours(-1) });
        _log($"Yatış: aktif {active}, taburcu {discharged}; acil başvuru: {x.Scalar<int>("SELECT COUNT(*) FROM dbo.EmergencyVisits")}");
    }

    // ---------- AMELİYATHANE ----------
    private void SeedSurgery(Ctx x)
    {
        var rooms = x.Q<int>("SELECT Id FROM dbo.OperatingRooms WHERE IsActive=1");
        var surgeons = x.ByRole("SURGEON").ToList();
        var anes = x.Staff.Where(s => s.SpecCode == "ANE").ToList();
        var procs = new Dictionary<string, string[]>
        {
            ["GCER"] = new[] { "Laparoskopik kolesistektomi", "İnguinal herni onarımı", "Apendektomi" }, ["ORT"] = new[] { "Total diz protezi", "Artroskopik menisektomi", "Kalça protezi" },
            ["BSC"] = new[] { "Lomber mikrodiskektomi" }, ["KVC"] = new[] { "Koroner baypas", "Varis ameliyatı" }, ["GCR"] = new[] { "Video yardımlı torakoskopik cerrahi" },
            ["PLS"] = new[] { "Yara rekonstrüksiyonu" }, ["CCER"] = new[] { "Pediatrik herni onarımı" }, ["URO"] = new[] { "Transüretral rezeksiyon", "Üreteroskopi" },
            ["KBB"] = new[] { "Tonsillektomi", "Septoplasti" }, ["GOZ"] = new[] { "Katarakt (fakoemülsifikasyon)" }, ["KAD"] = new[] { "Sezaryen", "Laparoskopik histerektomi" },
        };
        var roomBusy = new List<(int Room, DateTime S, DateTime E)>(); var surgBusy = new List<(int S, DateTime St, DateTime E)>();
        int n = 0, tries = 0;
        while (n < 150 && tries++ < 5000)
        {
            var s = Pick(surgeons); var room = Pick(rooms);
            var day = _today.AddDays(R.Next(-45, 15)); if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            var startLocal = day.AddHours(8 + R.Next(0, 8)); var dur = R.Next(1, 4);
            var start = Utc(startLocal); var end = start.AddHours(dur);
            if (roomBusy.Any(b => b.Room == room && b.S < end && b.E > start) || surgBusy.Any(b => b.S == s.Id && b.St < end && b.E > start)) continue;
            roomBusy.Add((room, start, end)); surgBusy.Add((s.Id, start, end));
            var p = Pick(x.Patients.Where(pp => s.SpecCode != "KAD" || pp.Gender == "F").ToList());
            var past = end < _now;
            var status = past ? (Chance(0.93) ? "Completed" : "Cancelled") : start < _now ? "InProgress" : "Planned";
            var sid = x.Id(@"INSERT dbo.Surgeries(PatientId,OperatingRoomId,SurgeonId,AnesthetistId,SpecialtyId,ProcedureName,ScheduledStart,ScheduledEnd,ActualStart,ActualEnd,Status,ChecklistDone,Notes) OUTPUT INSERTED.Id
VALUES(@pid,@room,@sur,@an,@spec,@proc,@start,@end,@as,@ae,@status,@cl,@notes)",
                new { pid = p.Id, room, sur = s.Id, an = anes.Count > 0 ? Pick(anes).Id : (int?)null, spec = s.SpecId, proc = Pick(procs[s.SpecCode]), start, end, @as = status is "Completed" or "InProgress" ? start.AddMinutes(10) : (DateTime?)null, ae = status == "Completed" ? end.AddMinutes(-5) : (DateTime?)null, status, cl = status is "Completed" or "InProgress", notes = status == "Cancelled" ? "Hasta hazırlığı tamamlanamadı, yeniden planlanacak." : null });
            if (status == "Completed") AddInvoiceLine(x, p.Id, "AML-B", 18000m, "Surgery", sid, end, s.UserId);
            n++;
        }
        _log($"Ameliyat: {n}");
    }

    // ---------- ÖZEL BİRİMLER ----------
    private void SeedUnits(Ctx x)
    {
        var women = x.Patients.Where(p => p.Gender == "F" && p.Birth < _today.AddYears(-18) && p.Birth > _today.AddYears(-45)).ToList();
        var obs = x.Staff.Where(s => s.SpecCode == "KAD").ToList(); var nurses = x.ByRole("NURSE").ToList();
        for (int i = 0; i < 24; i++)
        {
            var delivered = i < 16; var at = delivered ? _now.AddDays(-R.Next(1, 60)) : _now.AddDays(R.Next(1, 40));
            x.Exec(@"INSERT dbo.DeliveryRecords(PatientId,DoctorId,MidwifeId,GestationWeeks,Status,DeliveryType,PlannedAt,DeliveredAt,BabyWeightGr,Apgar1,Apgar5,Note) VALUES(@p,@d,@m,@gw,@st,@dt,@pa,@da,@bw,@a1,@a5,@n)",
                new { p = Pick(women).Id, d = Pick(obs).Id, m = Pick(nurses).Id, gw = R.Next(36, 41), st = delivered ? "Delivered" : "Planned", dt = delivered ? Pick(new[] { "Vaginal", "Cesarean" }) : null, pa = at, da = delivered ? at : (DateTime?)null, bw = delivered ? R.Next(2600, 4100) : (int?)null, a1 = delivered ? R.Next(7, 10) : (int?)null, a5 = delivered ? R.Next(8, 11) : (int?)null, n = delivered ? "Anne ve bebeğin genel durumu iyi." : null });
        }
        var neph = x.Staff.Where(s => s.SpecCode == "NEF").ToList(); var dPatients = x.Patients.OrderBy(_ => R.Next()).Take(12).ToList();
        for (int i = 0; i < 36; i++)
        {
            var at = _today.AddDays(-12 + i / 3).AddHours(8 + (i % 3) * 4); var past = Utc(at) < _now;
            x.Exec("INSERT dbo.DialysisSessions(PatientId,MachineNo,NurseId,PlannedAt,DurationMin,PreWeightKg,PostWeightKg,Status,Note) VALUES(@p,@m,@n,@at,240,@pre,@post,@st,NULL)",
                new { p = dPatients[i % 12].Id, m = "HD-" + (1 + i % 3).ToString("D2"), n = Pick(nurses).Id, at = Utc(at), pre = past ? 72.4m : (decimal?)null, post = past ? 70.1m : (decimal?)null, st = past ? "Completed" : "Planned" });
        }
        var onc = x.Staff.Where(s => s.SpecCode == "ONK").ToList(); var cPatients = x.Patients.OrderBy(_ => R.Next()).Take(10).ToList();
        for (int i = 0; i < 30; i++)
        {
            var at = _now.AddDays(-30 + i * 2); var past = at < _now;
            x.Exec("INSERT dbo.ChemoSessions(PatientId,OncologistId,ProtocolName,CycleNo,PlannedAt,Chair,PharmacyVerified,Status) VALUES(@p,@o,@pr,@c,@at,@ch,@v,@st)",
                new { p = cPatients[i % 10].Id, o = Pick(onc).Id, pr = Pick(new[] { "FOLFOX", "Karboplatin + Paklitaksel", "AC-T" }), c = 1 + i / 10, at, ch = "K-" + (1 + i % 8), v = past || i % 2 == 0, st = past ? "Administered" : i % 2 == 0 ? "Verified" : "Planned" });
        }
        var nucResp = x.ByRole("RADIOLOGIST").First();
        for (int i = 0; i < 15; i++)
            x.Exec("INSERT dbo.NuclearMedicineStudies(PatientId,StudyType,Radiopharmaceutical,RecordedActivityMBq,PlannedAt,Status,ResponsibleId) VALUES(@p,@t,@r,@a,@at,@st,@resp)",
                new { p = Pick(x.Patients).Id, t = Pick(new[] { "Kemik sintigrafisi", "Miyokard perfüzyon sintigrafisi", "Tiroid sintigrafisi" }), r = Pick(new[] { "Tc-99m MDP", "Tc-99m MIBI", "Tc-99m perteknetat" }), a = i < 10 ? 740m : (decimal?)null, at = _now.AddDays(i < 10 ? -R.Next(1, 30) : R.Next(1, 20)), st = i < 10 ? "Reported" : "Planned", resp = nucResp.Id });
        var pal = x.Staff.Where(s => s.SpecCode is "ALG" or "ONK").ToList();
        for (int i = 0; i < 10; i++)
            x.Exec("INSERT dbo.PalliativeCarePlans(PatientId,DoctorId,Goals,PainScore,FamilyMeetingAt,Status,ReviewDate) VALUES(@p,@d,@g,@ps,@fm,N'Active',@rd)",
                new { p = Pick(x.Patients).Id, d = Pick(pal).Id, g = "Ağrı kontrolü, beslenme desteği ve aile eğitimi.", ps = R.Next(2, 7), fm = _now.AddDays(R.Next(1, 10)), rd = _today.AddDays(R.Next(3, 14)) });
        var surgeries = x.Q<(int Id, int PatientId, DateTime ScheduledEnd)>("SELECT TOP 30 Id, PatientId, ScheduledEnd FROM dbo.Surgeries WHERE Status=N'Completed' ORDER BY Id");
        var path = x.Staff.Where(s => s.Role == "LAB_SPECIALIST").ToList();
        foreach (var s in surgeries)
        {
            var rec = s.ScheduledEnd.AddHours(1); var reported = rec < _now.AddDays(-3);
            x.Exec("INSERT dbo.PathologySpecimens(SpecimenNo,PatientId,SurgeryId,SpecimenType,ReceivedAt,GrossDescription,Diagnosis,PathologistId,Status,ReportedAt) VALUES(@no,@p,@sid,@t,@rec,@g,@d,@pa,@st,@ra)",
                new { no = Num("PAT", AppointmentService.ToLocal(rec)), p = s.PatientId, sid = s.Id, t = "Cerrahi materyal", rec, g = "Toplam 3x2x1 cm boyutlarında doku örneği.", d = reported ? "Kronik inflamasyon; malignite saptanmadı." : null, pa = reported ? Pick(path).Id : (int?)null, st = reported ? "Reported" : "Grossing", ra = reported ? rec.AddDays(3) : (DateTime?)null });
        }
        var groups = new[] { "A+", "A-", "B+", "B-", "AB+", "AB-", "0+", "0-" };
        for (int i = 0; i < 70; i++)
        {
            var col = _now.AddDays(-R.Next(1, 40)); var type = Pick(new[] { "RBC", "RBC", "Plasma", "Platelet" });
            var exp = type == "Platelet" ? col.AddDays(5) : type == "Plasma" ? col.AddDays(365) : col.AddDays(42);
            var st = exp < _now ? "Expired" : i % 9 == 0 ? "Quarantine" : "Available";
            x.Exec("INSERT dbo.BloodProducts(UnitNo,ProductType,BloodGroup,VolumeMl,CollectedAt,ExpiresAt,Status) VALUES(@no,@t,@g,@v,@c,@e,@st)",
                new { no = Num("KAN", AppointmentService.ToLocal(col)), t = type, g = Pick(groups), v = type == "Platelet" ? 250 : type == "Plasma" ? 220 : 300, c = col, e = exp, st });
        }
        var sterOps = x.Staff.Where(s => s.OrgCode == "SVC-AMEL").ToList();
        for (int i = 0; i < 30; i++)
        {
            var at = _now.AddHours(-R.Next(1, 24 * 20)); var done = i > 3;
            var res = done ? (i % 15 == 0 ? "Fail" : "Pass") : null;
            x.Exec("INSERT dbo.SterilizationBatches(BatchNo,SetNames,Method,Autoclave,StartedAt,CompletedAt,IndicatorResult,Status,OperatorId) VALUES(@no,@sets,@m,@a,@at,@ca,@res,@st,@op)",
                new { no = Num("STR", AppointmentService.ToLocal(at)), sets = Pick(new[] { "Laparoskopi seti, Genel cerrahi seti", "Ortopedi seti", "Sezaryen seti", "Göz seti" }), m = Pick(new[] { "Steam", "Steam", "Plasma" }), a = "OTK-" + (1 + i % 3), at, ca = done ? at.AddHours(2) : (DateTime?)null, res, st = !done ? Pick(new[] { "Washing", "Packing", "Sterilizing" }) : res == "Pass" ? "Released" : "Recalled", op = Pick(sterOps).Id });
        }
        _log("Özel birim kayıtları oluşturuldu (doğum, diyaliz, kemoterapi, nükleer tıp, palyatif, patoloji, kan bankası, sterilizasyon).");
    }

    // ---------- ECZANE, STOK ----------
    private void SeedPharmacyAndStock(Ctx x)
    {
        var whs = x.Q<(int Id, string Code)>("SELECT Id, Code FROM dbo.Warehouses").ToDictionary(w => w.Code, w => w.Id);
        var meds = x.Q<(int Id, int CriticalLevel)>("SELECT Id, CriticalLevel FROM dbo.Medications");
        var pharm = x.ByRole("PHARMACIST").First(); var wh = x.ByRole("WAREHOUSE").First();
        foreach (var m in meds)
        {
            var lots = R.Next(1, 3);
            for (int l = 0; l < lots; l++)
            {
                var exp = Chance(0.06) ? _today.AddDays(R.Next(5, 60)) : _today.AddDays(R.Next(120, 900));
                var qty = Chance(0.08) ? R.Next(0, m.CriticalLevel) : R.Next(m.CriticalLevel, m.CriticalLevel * 8);
                var lid = x.Id("INSERT dbo.MedicationLots(MedicationId,WarehouseId,LotNo,ExpiryDate,Quantity,ReceivedAt) OUTPUT INSERTED.Id VALUES(@Id,@wh,@lot,@exp,@qty,@at)",
                    new { m.Id, wh = whs["ECZ"], lot = "LOT" + R.Next(100000, 999999), exp, qty, at = _now.AddDays(-R.Next(5, 120)) });
                if (qty > 0) x.Exec("INSERT dbo.StockMovements(ItemKind,ItemId,LotId,WarehouseId,MovementType,Quantity,RefType,Note,At,ByUserId) VALUES(N'Medication',@Id,@lid,@wh,N'Receipt',@qty,N'Opening',N'Açılış stoku',@at,@u)",
                    new { m.Id, lid, wh = whs["ECZ"], qty, at = _now.AddDays(-120), u = pharm.UserId });
            }
        }
        var mats = x.Q<(int Id, int CriticalLevel, string Category)>("SELECT Id, CriticalLevel, Category FROM dbo.Materials");
        foreach (var m in mats)
        {
            var whCode = m.Category switch { "Cerrahi" => "AML", "Laboratuvar" => "LABD", _ => "MRK" };
            var qty = Chance(0.07) ? R.Next(0, Math.Max(1, m.CriticalLevel)) : R.Next(m.CriticalLevel, m.CriticalLevel * 6 + 10);
            x.Exec("INSERT dbo.StockItems(WarehouseId,MaterialId,Quantity,ExpiryDate) VALUES(@w,@Id,@qty,@exp)", new { w = whs[whCode], m.Id, qty, exp = m.Category is "Laboratuvar" or "Sarf" ? _today.AddDays(R.Next(90, 700)) : (DateTime?)null });
            if (qty > 0) x.Exec("INSERT dbo.StockMovements(ItemKind,ItemId,WarehouseId,MovementType,Quantity,RefType,Note,At,ByUserId) VALUES(N'Material',@Id,@w,N'Receipt',@qty,N'Opening',N'Açılış stoku',@at,@u)",
                new { m.Id, w = whs[whCode], qty, at = _now.AddDays(-120), u = wh.UserId });
            if (whCode == "MRK" && Chance(0.25))
            {
                var iss = R.Next(1, 10);
                if (iss < qty)
                {
                    x.Exec("UPDATE dbo.StockItems SET Quantity=Quantity-@iss WHERE WarehouseId=@w AND MaterialId=@Id", new { iss, w = whs[whCode], m.Id });
                    x.Exec("INSERT dbo.StockMovements(ItemKind,ItemId,WarehouseId,MovementType,Quantity,RefType,Note,At,ByUserId) VALUES(N'Material',@Id,@w,N'Issue',@q,N'Department',N'Servis talebi',@at,@u)",
                        new { m.Id, w = whs[whCode], q = -iss, at = _now.AddDays(-R.Next(1, 60)), u = wh.UserId });
                }
            }
        }
        for (int i = 0; i < 12; i++)
        {
            var at = _now.AddDays(-R.Next(0, 20));
            x.Exec("INSERT dbo.StockTransfers(TransferNo,FromWarehouseId,ToWarehouseId,MaterialId,Quantity,Status,RequestedBy,RequestedAt,ShippedAt,ReceivedAt,ReceivedBy) VALUES(@no,@f,@t,@m,@q,@st,@u,@at,@sh,@rc,@rb)",
                new { no = Num("TRF", AppointmentService.ToLocal(at)), f = whs["MRK"], t = Pick(new[] { whs["ACL"], whs["AML"] }), m = Pick(mats).Id, q = R.Next(2, 20), st = i < 8 ? "Received" : i < 10 ? "Shipped" : "Requested", u = wh.UserId, at, sh = i < 10 ? at.AddHours(2) : (DateTime?)null, rc = i < 8 ? at.AddHours(5) : (DateTime?)null, rb = i < 8 ? wh.UserId : (int?)null });
        }
        _log("Eczane lotları ve depo stokları oluşturuldu.");
    }

    // ---------- SATIN ALMA ----------
    private void SeedPurchasing(Ctx x)
    {
        var prefixes = new[] { "Anka", "Ufuk", "Pera", "Derin", "Lale", "Toros", "Ege", "Kardelen", "Nova", "Mavi", "Akdeniz", "Yıldız", "Saye", "Lotus", "Kristal", "Çınar", "Atlas", "Doruk", "Pusula", "Selvi", "İnci", "Zirve", "Pınar", "Asya", "Gökkuşağı" };
        var kinds = new[] { ("Medikal", "Sarf"), ("Tıbbi Cihaz", "Cihaz"), ("Laboratuvar Sistemleri", "Laboratuvar"), ("Ecza Deposu", "İlaç"), ("Temizlik Ürünleri", "Temizlik"), ("Ofis Malzemeleri", "Ofis"), ("Tekstil", "Tekstil"), ("Bilişim", "BT") };
        var sups = new List<int>();
        for (int i = 0; i < 50; i++)
        {
            var k = kinds[i % kinds.Length];
            sups.Add(x.Id("INSERT dbo.Suppliers(Name,TaxNo,Category,ContactName,Phone,Email,City,Rating) OUTPUT INSERTED.Id VALUES(@n,@tax,@cat,@cn,@ph,@em,@city,@r)",
                new { n = $"{prefixes[i % prefixes.Length]} {k.Item1} Ltd. Şti.", tax = (9000000000L + i * 7919).ToString(), cat = k.Item2, cn = Pick(FemaleNames) + " " + Pick(Surnames), ph = Phone(), em = $"tedarikci{i + 1}@tedarik.medora.com.tr", city = Pick(Cities), r = R.Next(2, 6) }));
        }
        var mats = x.Q<(int Id, decimal Price)>("SELECT Id, ISNULL(LastUnitPrice,10) FROM dbo.Materials");
        var purch = x.ByRole("PURCHASING").ToList(); var fin = x.ByRole("FINANCE_MANAGER").First(); var chief = x.ByRole("CHIEF_PHYSICIAN").First(); var whU = x.ByRole("WAREHOUSE").First();
        var whId = x.Scalar<int>("SELECT Id FROM dbo.Warehouses WHERE Code=N'MRK'");
        var orgs = new[] { "ADM-SAT", "SVC-SERV", "SVC-AMEL", "SVC-LAB", "ADM-TEM", "SVC-ACIL" };
        int orders = 0;
        for (int i = 0; i < 240; i++)
        {
            var created = _now.AddDays(-R.Next(1, 150)); var local = AppointmentService.ToLocal(created);
            var p = Pick(purch);
            var stage = i < 200 ? (i % 10 < 6 ? "Closed" : i % 10 < 8 ? "Ordered" : "OrderedPartial") : Pick(new[] { "Submitted", "DeptApproved", "FinanceApproved", "Rejected" });
            var lines = mats.OrderBy(_ => R.Next()).Take(R.Next(1, 5)).Select(m => (m.Id, Qty: R.Next(5, 100), m.Price)).ToList();
            var est = lines.Sum(l => l.Qty * l.Price);
            var deptAt = stage != "Submitted" ? created.AddHours(5) : (DateTime?)null;
            var finAt = stage is not ("Submitted" or "DeptApproved" or "Rejected") ? created.AddHours(20) : (DateTime?)null;
            var status = stage switch { "OrderedPartial" => "Ordered", _ => stage };
            var rid = x.Id(@"INSERT dbo.PurchaseRequests(RequestNo,OrgUnitId,RequestedBy,Priority,Justification,Status,EstimatedTotal,CreatedAt,DeptApprovedBy,DeptApprovedAt,FinanceApprovedBy,FinanceApprovedAt,RejectedBy,RejectedAt,RejectReason)
OUTPUT INSERTED.Id VALUES(@no,@org,@u,@prio,@just,@status,@est,@created,@du,@deptAt,@fu,@finAt,@rb,@ra,@rr)",
                new { no = Num("STA", local), org = x.Org[Pick(orgs)], u = p.UserId, prio = Pick(new[] { "Normal", "Normal", "High", "Urgent", "Low" }), just = Pick(new[] { "Aylık sarf ihtiyacı", "Kritik stok seviyesinin altına düşen kalemler", "Yeni ünite açılışı ihtiyacı", "Yıllık planlı alım" }), status, est, created, du = deptAt != null ? chief.UserId : (int?)null, deptAt, fu = finAt != null ? fin.UserId : (int?)null, finAt, rb = stage == "Rejected" ? fin.UserId : (int?)null, ra = stage == "Rejected" ? created.AddDays(1) : (DateTime?)null, rr = stage == "Rejected" ? "Bütçe yetersiz, bir sonraki döneme ertelendi." : null });
            var lineIds = new List<(int LineId, int Mat, int Qty, decimal Price)>();
            foreach (var l in lines) lineIds.Add((x.Id("INSERT dbo.PurchaseRequestLines(RequestId,MaterialId,Quantity,EstimatedUnitPrice) OUTPUT INSERTED.Id VALUES(@rid,@Id,@Qty,@Price)", new { rid, l.Id, l.Qty, l.Price }), l.Id, l.Qty, l.Price));
            if (stage is "Closed" or "Ordered" or "OrderedPartial" or "FinanceApproved")
            {
                int? chosen = null; decimal chosenTotal = 0;
                foreach (var s in sups.OrderBy(_ => R.Next()).Take(3))
                {
                    var factor = 0.85m + (decimal)R.NextDouble() * 0.3m;
                    var total = Math.Round(lineIds.Sum(l => l.Qty * l.Price * factor), 2);
                    var qid = x.Id("INSERT dbo.SupplierQuotes(RequestId,SupplierId,TotalAmount,DeliveryDays,ValidUntil,IsSelected,ReceivedAt) OUTPUT INSERTED.Id VALUES(@rid,@s,@total,@dd,@vu,0,@at)",
                        new { rid, s, total, dd = R.Next(2, 20), vu = _today.AddDays(30), at = created.AddDays(1) });
                    foreach (var l in lineIds) x.Exec("INSERT dbo.SupplierQuoteLines(QuoteId,RequestLineId,UnitPrice) VALUES(@qid,@LineId,@p)", new { qid, l.LineId, p = Math.Round(l.Price * factor, 2) });
                    if (chosen == null || total < chosenTotal) { chosen = qid; chosenTotal = total; }
                }
                if (stage != "FinanceApproved")
                {
                    x.Exec("UPDATE dbo.SupplierQuotes SET IsSelected=1 WHERE Id=@chosen", new { chosen });
                    var sup = x.Scalar<int>("SELECT SupplierId FROM dbo.SupplierQuotes WHERE Id=@chosen", new { chosen });
                    var orderedAt = created.AddDays(2);
                    var oid = x.Id("INSERT dbo.PurchaseOrders(OrderNo,RequestId,SupplierId,WarehouseId,OrderedAt,OrderedBy,Status,Total) OUTPUT INSERTED.Id VALUES(@no,@rid,@sup,@wh,@at,@u,N'Open',@total)",
                        new { no = Num("SIP", AppointmentService.ToLocal(orderedAt)), rid, sup, wh = whId, at = orderedAt, u = p.UserId, total = chosenTotal });
                    orders++;
                    var pol = new List<(int Id, int Mat, int Qty, decimal Price)>();
                    foreach (var l in lineIds)
                    {
                        var up = x.Scalar<decimal>("SELECT UnitPrice FROM dbo.SupplierQuoteLines WHERE QuoteId=@chosen AND RequestLineId=@LineId", new { chosen, l.LineId });
                        pol.Add((x.Id("INSERT dbo.PurchaseOrderLines(OrderId,MaterialId,Quantity,UnitPrice) OUTPUT INSERTED.Id VALUES(@oid,@Mat,@Qty,@up)", new { oid, l.Mat, l.Qty, up }), l.Mat, l.Qty, up));
                    }
                    if (stage is "Closed" or "OrderedPartial")
                    {
                        var recAt = orderedAt.AddDays(R.Next(2, 10));
                        var partial = stage == "OrderedPartial";
                        var recLines = pol.Select(l => (l.Id, l.Mat, Qty: partial ? Math.Max(1, l.Qty / 2) : l.Qty, l.Price)).ToList();
                        var total = recLines.Sum(l => l.Qty * l.Price);
                        var grId = x.Id("INSERT dbo.GoodsReceipts(ReceiptNo,OrderId,DeliveryNoteNo,ReceivedAt,ReceivedBy,Total,IdempotencyKey) OUTPUT INSERTED.Id VALUES(@no,@oid,@dn,@at,@u,@total,@key)",
                            new { no = Num("MK", AppointmentService.ToLocal(recAt)), oid, dn = "IRS-" + R.Next(100000, 999999), at = recAt, u = whU.UserId, total, key = Guid.NewGuid() });
                        foreach (var l in recLines)
                        {
                            x.Exec("INSERT dbo.GoodsReceiptLines(ReceiptId,OrderLineId,Quantity) VALUES(@grId,@Id,@Qty)", new { grId, l.Id, l.Qty });
                            x.Exec("UPDATE dbo.PurchaseOrderLines SET ReceivedQty=@Qty WHERE Id=@Id", new { l.Qty, l.Id });
                            x.Exec(@"IF EXISTS (SELECT 1 FROM dbo.StockItems WHERE WarehouseId=@wh AND MaterialId=@Mat) UPDATE dbo.StockItems SET Quantity=Quantity+@Qty WHERE WarehouseId=@wh AND MaterialId=@Mat
ELSE INSERT dbo.StockItems(WarehouseId,MaterialId,Quantity) VALUES(@wh,@Mat,@Qty)", new { wh = whId, l.Mat, l.Qty });
                            x.Exec("INSERT dbo.StockMovements(ItemKind,ItemId,WarehouseId,MovementType,Quantity,RefType,RefId,At,ByUserId) VALUES(N'Material',@Mat,@wh,N'Receipt',@Qty,N'GoodsReceipt',@grId,@at,@u)", new { l.Mat, wh = whId, l.Qty, grId, at = recAt, u = whU.UserId });
                            x.Exec("UPDATE dbo.Materials SET LastUnitPrice=@Price WHERE Id=@Mat", new { l.Price, l.Mat });
                        }
                        x.Exec("UPDATE dbo.PurchaseOrders SET Status=@s WHERE Id=@oid", new { s = partial ? "PartiallyReceived" : "Received", oid });
                        x.Exec("INSERT dbo.SupplierLedger(SupplierId,EntryType,Amount,At,RefType,RefId,Note) VALUES(@sup,N'Receipt',@total,@at,N'GoodsReceipt',@grId,N'Mal kabul')", new { sup, total, at = recAt, grId });
                        x.Exec("INSERT dbo.Expenses(OrgUnitId,Category,Amount,At,Description,RefType,RefId,Status,CreatedBy) VALUES(@org,N'Satın alma',@total,@at,N'Mal kabul gideri',N'GoodsReceipt',@grId,N'Approved',@u)", new { org = x.Org["ADM-SAT"], total, at = recAt, grId, u = whU.UserId });
                        if (!partial)
                        {
                            x.Exec("UPDATE dbo.PurchaseRequests SET Status=N'Closed' WHERE Id=@rid", new { rid });
                            if (Chance(0.7)) x.Exec("INSERT dbo.SupplierLedger(SupplierId,EntryType,Amount,At,RefType,RefId,Note) VALUES(@sup,N'Payment',@total,@at,N'PurchaseOrder',@oid,N'Havale ile ödendi')", new { sup, total, at = recAt.AddDays(R.Next(5, 30)), oid });
                        }
                    }
                }
            }
        }
        _log($"Tedarikçi: {sups.Count}, satın alma siparişi: {orders}");
    }

    // ---------- FİNANS ----------
    private void SeedFinance(Ctx x)
    {
        var cashiers = x.ByRole("ACCOUNTANT").ToList();
        var invoices = x.Q<(int Id, decimal Total, decimal PatientShare, decimal InstitutionShare, DateTime IssuedAt)>("SELECT Id, Total, PatientShare, InstitutionShare, IssuedAt FROM dbo.Invoices");
        foreach (var inv in invoices)
        {
            if (inv.IssuedAt > _now.AddHours(-6) || Chance(0.12)) continue;
            var c = Pick(cashiers);
            var partial = Chance(0.1);
            if (inv.PatientShare > 0)
            {
                var amt = partial ? Math.Round(inv.PatientShare / 2, 2) : inv.PatientShare;
                if (amt > 0) x.Exec("INSERT dbo.Payments(InvoiceId,Amount,Method,At,ByUserId,IdempotencyKey) VALUES(@Id,@amt,@m,@at,@u,@k)", new { inv.Id, amt, m = Pick(new[] { "Cash", "Card", "Card", "Transfer" }), at = inv.IssuedAt.AddMinutes(30), u = c.UserId, k = Guid.NewGuid() });
            }
            if (inv.InstitutionShare > 0 && !partial && Chance(0.75))
                x.Exec("INSERT dbo.Payments(InvoiceId,Amount,Method,At,ByUserId,IdempotencyKey) VALUES(@Id,@amt,N'Institution',@at,@u,@k)", new { inv.Id, amt = inv.InstitutionShare, at = inv.IssuedAt.AddDays(R.Next(10, 40)), u = c.UserId, k = Guid.NewGuid() });
        }
        x.Exec(@"UPDATE v SET PaidAmount=ISNULL(p.S,0), Status=CASE WHEN ISNULL(p.S,0)=0 THEN N'Open' WHEN ISNULL(p.S,0)>=v.Total THEN N'Paid' ELSE N'PartiallyPaid' END
FROM dbo.Invoices v LEFT JOIN (SELECT InvoiceId, SUM(Amount) S FROM dbo.Payments GROUP BY InvoiceId) p ON p.InvoiceId=v.Id");
        var year = _today.Year;
        foreach (var o in x.Org.Where(o => o.Key.StartsWith("ADM-") || o.Key.StartsWith("SVC-")))
            x.Exec("INSERT dbo.Budgets(OrgUnitId,FiscalYear,Amount) VALUES(@Value,@year,@amt)", new { o.Value, year, amt = (decimal)(R.Next(5, 60) * 100000) });
        var cats = new[] { "Enerji", "Bakım-onarım", "Hizmet alımı", "Eğitim", "Kırtasiye", "Yemek", "Danışmanlık" };
        var acc = cashiers.First(); var finm = x.ByRole("FINANCE_MANAGER").First();
        for (int i = 0; i < 80; i++)
        {
            var org = Pick(x.Org.Where(o => o.Key.StartsWith("ADM-") || o.Key.StartsWith("SVC-")).ToList());
            var st = i < 65 ? "Approved" : i < 75 ? "Pending" : "Rejected";
            x.Exec("INSERT dbo.Expenses(OrgUnitId,Category,Amount,At,Description,Status,CreatedBy) VALUES(@org,@cat,@amt,@at,@d,@st,@u)",
                new { org = org.Value, cat = Pick(cats), amt = Math.Round((decimal)(R.NextDouble() * 80000 + 500), 2), at = _now.AddDays(-R.Next(1, 300)), d = "Dönemsel gider kaydı", st, u = acc.UserId });
        }
        _log($"Fatura: {invoices.Count}, tahsilat: {x.Scalar<int>("SELECT COUNT(*) FROM dbo.Payments")}");
    }

    // ---------- BT ----------
    private void SeedIt(Ctx x)
    {
        var cats = new (string Cat, string Brand, string[] Models, int Count)[]
        {
            ("Desktop","Kuzey Bilişim",new[]{"KB-D400","KB-D600"},80),("Laptop","Kuzey Bilişim",new[]{"KB-L14","KB-L15"},35),("Monitor","Panorama",new[]{"P24","P27"},45),
            ("Printer","Baskı Tek",new[]{"BT-200","BT-450 Barkod"},30),("Scanner","Tara",new[]{"T-10"},10),("Server","Çekirdek",new[]{"Ç-R2","Ç-R4"},8),
            ("Switch","Ağ Yolu",new[]{"AY-24","AY-48"},16),("AccessPoint","Ağ Yolu",new[]{"AY-AP6"},14),("Tablet","Kuzey Bilişim",new[]{"KB-T10"},7),("Phone","Sesli",new[]{"S-IP2"},5),
        };
        var staff = x.Staff.ToList(); var it = x.ByRole("IT_SPECIALIST").First();
        int n = 0;
        foreach (var c in cats)
            for (int i = 0; i < c.Count; i++)
            {
                n++;
                var assign = c.Cat is "Desktop" or "Laptop" or "Tablet" or "Phone" && Chance(0.75);
                var s = assign ? Pick(staff) : null;
                var st = assign ? "Assigned" : Chance(0.08) ? "InRepair" : Chance(0.04) ? "Retired" : "InStock";
                var aid = x.Id(@"INSERT dbo.ItAssets(AssetTag,Category,Brand,Model,SerialNo,IpAddress,MacAddress,Location,PurchaseDate,WarrantyEnd,Status,AssignedStaffId) OUTPUT INSERTED.Id
VALUES(@tag,@Cat,@Brand,@model,@sn,@ip,@mac,@loc,@pd,@we,@st,@sid)",
                    new { tag = "BT-" + n.ToString("D5"), c.Cat, c.Brand, model = Pick(c.Models), sn = "SN" + (700000 + n * 13), ip = c.Cat is "Printer" or "Server" or "Switch" or "AccessPoint" or "Desktop" ? $"10.20.{n / 250}.{n % 250 + 2}" : null, mac = string.Join(":", Enumerable.Range(0, 6).Select(_ => R.Next(256).ToString("X2"))), loc = s != null ? x.Scalar<string>("SELECT NameTr FROM dbo.OrgUnits WHERE Code=@OrgCode", new { s.OrgCode }) : Pick(new[] { "BT Deposu", "Sistem Odası", "Kat 1 Koridor", "Kat 3 Koridor" }), pd = _today.AddDays(-R.Next(60, 1800)), we = _today.AddDays(R.Next(-200, 900)), st, sid = s?.Id });
                if (s != null) x.Exec("INSERT dbo.AssetAssignments(AssetId,StaffId,AssignedAt,AssignedBy,Note) VALUES(@aid,@Id,@at,@u,N'Zimmet teslim')", new { aid, s.Id, at = _now.AddDays(-R.Next(10, 400)), u = it.UserId });
            }
        foreach (var l in new[] { ("Ofis Paketi", "Yazılım A.Ş.", 400, 352), ("Antivirüs", "Güvenli Yazılım", 300, 281), ("Görüntü İşleme İstasyonu", "Medikal Yazılım", 10, 6), ("Yedekleme Yazılımı", "Arşiv Ltd.", 5, 3), ("İstatistik Paketi", "Analiz Ltd.", 15, 15) })
            x.Exec("INSERT dbo.SoftwareLicenses(Name,Vendor,Seats,SeatsUsed,ExpiresAt) VALUES(@a,@b,@c,@d,@e)", new { a = l.Item1, b = l.Item2, c = l.Item3, d = l.Item4, e = _today.AddDays(R.Next(-10, 400)) });
        _log($"BT envanteri: {n}");
    }

    private void SeedBiomed(Ctx x)
    {
        var devs = new (string Name, string Org, string Risk, int Interval)[]
        {
            ("Hasta başı monitörü","SVC-YB","IIb",365),("Mekanik ventilatör","SVC-YB","IIb",180),("İnfüzyon pompası","SVC-SERV","IIb",365),("Defibrilatör","SVC-ACIL","III",180),
            ("EKG cihazı","CLN-KARD","IIa",365),("Ultrasonografi cihazı","SVC-RAD","IIa",365),("Anestezi cihazı","SVC-AMEL","IIb",180),("Elektrokoter","SVC-AMEL","IIb",365),
            ("Otoklav","SVC-STER","IIa",90),("Diyaliz makinesi","SVC-DIY","IIb",180),("Biyokimya analizörü","SVC-LAB","I",180),("Kan gazı cihazı","SVC-YB","IIa",180),
            ("Küvöz","SVC-YYB","IIb",180),("Ameliyat lambası","SVC-AMEL","I",365),("Hasta karyolası (elektrikli)","SVC-SERV","I",730),
        };
        var bio = x.ByRole("BIOMED").ToList();
        int n = 0;
        for (int i = 0; i < 150; i++)
        {
            var d = devs[i % devs.Length]; n++;
            var last = _today.AddDays(-R.Next(10, d.Interval + 60));
            var st = Chance(0.05) ? "Faulty" : Chance(0.04) ? "Maintenance" : "InService";
            var id = x.Id(@"INSERT dbo.MedicalDevices(AssetTag,Name,Brand,Model,SerialNo,OrgUnitId,RiskClass,InstalledAt,WarrantyEnd,LastCalibration,CalibrationIntervalDays,Status,ResponsibleStaffId) OUTPUT INSERTED.Id
VALUES(@tag,@Name,@brand,@model,@sn,@org,@Risk,@inst,@we,@last,@Interval,@st,@resp)",
                new { tag = "BMD-" + n.ToString("D5"), d.Name, brand = Pick(new[] { "Medika", "Vitalis", "Sanus" }), model = "M-" + R.Next(100, 999), sn = "BMS" + (500000 + n * 17), org = x.Org[d.Org], d.Risk, inst = _today.AddDays(-R.Next(200, 2500)), we = _today.AddDays(R.Next(-300, 700)), last, d.Interval, st, resp = Pick(bio).Id });
            x.Exec("INSERT dbo.DeviceMaintenance(DeviceId,MaintenanceType,PlannedAt,CompletedAt,Description,Result,Cost,TechnicianId,Status) VALUES(@id,N'Calibration',@at,@at,N'Periyodik kalibrasyon',N'Uygun',@cost,@t,N'Completed')",
                new { id, at = last, cost = (decimal)R.Next(500, 4000), t = Pick(bio).Id });
            if (i % 4 == 0)
                x.Exec("INSERT dbo.DeviceMaintenance(DeviceId,MaintenanceType,PlannedAt,Description,TechnicianId,Status) VALUES(@id,N'Preventive',@at,N'Planlı önleyici bakım',@t,N'Planned')", new { id, at = _today.AddDays(R.Next(1, 45)), t = Pick(bio).Id });
        }
        _log($"Biyomedikal cihaz: {n}");
    }

    // ---------- TALEPLER ----------
    private void SeedTickets(Ctx x)
    {
        var samples = new (string Cat, string Subject, string Desc)[]
        {
            ("Computer","Bilgisayar açılmıyor","Poliklinik odasındaki bilgisayar açılışta mavi ekran veriyor."),("Computer","Yazıcı kağıt sıkıştırıyor","Servis yazıcısı sürekli kağıt sıkıştırıyor."),
            ("Account","Parola sıfırlama talebi","Personelin hesabı kilitlendi, kurtarma kodu gerekiyor."),("Network","Kablosuz ağ bağlantı sorunu","3. kat koridorunda kablosuz ağ kopuyor."),
            ("MedicalDevice","İnfüzyon pompası alarm veriyor","Oklüzyon alarmı sürekli tekrar ediyor."),("MedicalDevice","Monitör SpO2 ölçmüyor","Yoğun bakım 4 numaralı yatak monitörü."),
            ("Material","Eldiven stoku azaldı","Acil servis için muayene eldiveni talebi."),("Warehouse","Transfer teslim alınmadı","Ameliyathane deposuna sevk edilen malzeme gelmedi."),
            ("Facility","Klima çalışmıyor","Bekleme salonundaki klima su damlatıyor."),("Facility","Kapı kartı okuyucu arızalı","Arşiv kapısı kart okuyucu tepki vermiyor."),
            ("Invoice","Fatura düzeltme","Anlaşmalı kurum payı hatalı görünüyor."),("Leave","İzin bakiyesi sorgusu","Yıllık izin bakiyem sistemde eksik görünüyor."),("Other","Telefon dahili hattı","Yeni dahili numara tanımlanması gerekiyor."),
        };
        var staff = x.Staff.ToList(); int n = 0;
        var slaHours = new Dictionary<string, int> { ["Low"] = 72, ["Normal"] = 24, ["High"] = 8, ["Critical"] = 4 };
        for (int i = 0; i < 200; i++)
        {
            var s = Pick(samples); var req = Pick(staff);
            var target = TicketService.RouteFor(s.Cat);
            var handlers = x.Staff.Where(t => t.OrgCode == target).ToList();
            var created = _now.AddHours(-R.Next(1, 24 * 90)); var prio = Pick(new[] { "Low", "Normal", "Normal", "High", "Critical" });
            var due = created.AddHours(slaHours[prio]);
            var old = created < _now.AddDays(-5);
            var status = old ? Pick(new[] { "Resolved", "Closed", "Closed", "Closed" }) : Pick(new[] { "Open", "InProgress", "InProgress", "WaitingApproval", "Resolved" });
            var asg = status == "Open" || handlers.Count == 0 ? null : Pick(handlers);
            var resolved = status is "Resolved" or "Closed" ? created.AddHours(R.Next(1, slaHours[prio] + 12)) : (DateTime?)null;
            var tid = x.Id(@"INSERT dbo.Tickets(TicketNo,Category,TargetOrgUnitId,Priority,Status,Subject,Description,RequesterUserId,AssigneeUserId,CreatedAt,DueAt,ResolvedAt,Resolution,EscalationLevel) OUTPUT INSERTED.Id
VALUES(@no,@Cat,@org,@prio,@status,@Subject,@Desc,@req,@asg,@created,@due,@resolved,@res,@esc)",
                new { no = Num("TLP", AppointmentService.ToLocal(created)), s.Cat, org = x.Org[target], prio, status, s.Subject, s.Desc, req = req.UserId, asg = asg?.UserId, created, due, resolved, res = resolved != null ? "Sorun giderildi, kullanıcı ile test edildi." : null, esc = status is "Open" or "InProgress" && due < _now ? 1 : 0 });
            x.Exec("INSERT dbo.TicketComments(TicketId,UserId,Text,IsSystem,At) VALUES(@tid,@u,N'Talep oluşturuldu.',1,@at)", new { tid, u = req.UserId, at = created });
            if (asg != null) x.Exec("INSERT dbo.TicketComments(TicketId,UserId,Text,IsSystem,At) VALUES(@tid,@u,N'İnceleniyor; gerekirse yerinde kontrol edilecek.',0,@at)", new { tid, u = asg.UserId, at = created.AddMinutes(40) });
            n++;
        }
        _log($"Talep: {n}");
    }

    // ---------- İK ----------
    private void SeedHr(Ctx x)
    {
        var hr = x.ByRole("HR_MANAGER").First();
        foreach (var s in x.Staff.Where(_ => Chance(0.25)))
        {
            var start = _today.AddDays(R.Next(-120, 60)); var days = R.Next(1, 8);
            var end = start.AddDays(days - 1);
            var wd = HrService.WorkDays(start, end);
            if (wd <= 0) continue;
            var status = start < _today ? "Approved" : Pick(new[] { "Pending", "Approved", "Rejected" });
            x.Exec("INSERT dbo.LeaveRequests(StaffId,LeaveType,StartDate,EndDate,Days,Reason,Status,RequestedAt,DecidedBy,DecidedAt) VALUES(@Id,@t,@start,@end,@wd,@r,@status,@ra,@db,@da)",
                new { s.Id, t = Pick(new[] { "Annual", "Annual", "Sick", "Excuse" }), start, end, wd, r = "Planlı izin", status, ra = _now.AddDays(-R.Next(1, 30)), db = status == "Pending" ? (int?)null : hr.UserId, da = status == "Pending" ? (DateTime?)null : _now.AddDays(-1) });
        }
        foreach (var s in x.Staff.Where(s => s.StaffType is "Nurse" or "Doctor").Take(200))
            for (int d = 0; d < 7; d++)
            {
                var date = _today.AddDays(d);
                var type = ((s.Id + d) % 4) switch { 0 => "Day", 1 => "Evening", 2 => "Night", _ => s.StaffType == "Doctor" ? "OnCall" : "Day" };
                var (st, en) = type switch { "Day" => ("08:00", "16:00"), "Evening" => ("16:00", "23:59"), "Night" => ("00:00", "08:00"), _ => ("08:00", "23:59") };
                x.Exec("INSERT dbo.Shifts(StaffId,ShiftDate,ShiftType,StartTime,EndTime,OrgUnitId) VALUES(@Id,@date,@type,@st,@en,@org)", new { s.Id, date, type, st, en, org = x.Org[s.OrgCode] });
            }
        // bekleyen işe giriş: İK kaydı açtı, BT talebi açık
        var bt = x.Org["ADM-BT"];
        for (int i = 0; i < 3; i++)
        {
            var p = Person();
            var sid = x.Id(@"INSERT dbo.Staff(SicilNo,FirstName,LastName,TitleTr,TitleEn,StaffType,OrgUnitId,Gender,HireDate,Status) OUTPUT INSERTED.Id VALUES(@s,@F,@L,N'Hemşire',N'Nurse',N'Nurse',@org,@G,@hd,N'Pending')",
                new { s = (900001 + i).ToString(), F = p.First, L = p.Last, org = x.Org["SVC-SERV"], G = p.Gender, hd = _today.AddDays(7 + i) });
            var created = _now.AddHours(-R.Next(2, 48));
            var tid = x.Id(@"INSERT dbo.Tickets(TicketNo,Category,TargetOrgUnitId,Priority,Status,Subject,Description,RequesterUserId,RelatedStaffId,CreatedAt,DueAt) OUTPUT INSERTED.Id
VALUES(@no,N'Onboarding',@bt,N'High',N'Open',@subj,N'Yeni personel için kullanıcı hesabı, e-posta ve cihaz hazırlığı.',@req,@sid,@created,@due)",
                new { no = Num("TLP", AppointmentService.ToLocal(created)), bt, subj = $"İşe giriş: {p.First} {p.Last}", req = hr.UserId, sid, created, due = created.AddHours(24) });
            x.Exec("INSERT dbo.HrEvents(StaffId,EventType,EffectiveDate,Note,TicketId,CreatedBy) VALUES(@sid,N'Onboarding',@d,N'İşe giriş kaydı',@tid,@u)", new { sid, d = _today.AddDays(7 + i), tid, u = hr.UserId });
        }
    }

    // ---------- İDARİ BİRİMLER ----------
    private void SeedAdministration(Ctx x)
    {
        var legal = x.ByRole("LEGAL").First();
        var types = new[] { ("Supplier", "Sarf malzeme tedarik sözleşmesi"), ("Service", "Temizlik hizmet alımı"), ("Service", "Yemek hizmet alımı"), ("Insurance", "Anlaşmalı kurum protokolü"), ("Lease", "Otopark kira sözleşmesi"), ("Service", "Asansör bakım sözleşmesi"), ("Other", "Gizlilik sözleşmesi") };
        for (int i = 0; i < 22; i++)
        {
            var t = types[i % types.Length]; var start = _today.AddDays(-R.Next(30, 700));
            x.Exec("INSERT dbo.LegalContracts(ContractNo,Title,CounterParty,ContractType,StartDate,EndDate,Amount,Status,OwnerStaffId,Note) VALUES(@no,@title,@cp,@type,@start,@end,@amt,@st,@o,NULL)",
                new { no = Num("SZL", start), title = t.Item2, cp = Pick(new[] { "Anadolu Tıbbi Cihaz A.Ş.", "Boğaziçi Teknik Servis Ltd. Şti.", "Marmara Laboratuvar Hizmetleri A.Ş.", "Kuzey Lojistik Ltd. Şti.", "Yıldız Temizlik Hizmetleri A.Ş.", "Ege Bilişim Çözümleri Ltd. Şti." }), type = t.Item1, start, end = start.AddYears(1 + i % 3), amt = (decimal)R.Next(20, 900) * 1000, st = start.AddYears(1 + i % 3) < _today ? "Expired" : i % 6 == 0 ? "InReview" : "Active", o = legal.Id });
        }
        var sec = x.ByRole("SECURITY_OFFICER").ToList();
        for (int i = 0; i < 20; i++)
        {
            var at = _now.AddDays(-R.Next(0, 120));
            x.Exec("INSERT dbo.SecurityIncidents(IncidentNo,OccurredAt,Location,IncidentType,Severity,Description,Status,ReportedBy,Resolution,ClosedAt) VALUES(@no,@at,@loc,@t,@sev,@d,@st,@u,@res,@ca)",
                new { no = Num("GVN", AppointmentService.ToLocal(at)), at, loc = Pick(new[] { "Acil servis girişi", "Otopark", "Poliklinik bekleme salonu", "Kat 4 koridor" }), t = Pick(new[] { "Access", "Lost", "Violence", "Theft", "Other" }), sev = Pick(new[] { "Low", "Low", "Medium", "High" }), d = "Olay yerinde tespit edildi, tutanak tutuldu.", st = i < 15 ? "Closed" : "Investigating", u = Pick(sec).UserId, res = i < 15 ? "Gerekli önlemler alındı." : null, ca = i < 15 ? at.AddHours(6) : (DateTime?)null });
        }
        var cleaners = x.Staff.Where(s => s.Role is "CLEANING_SUPERVISOR" or "STAFF").ToList();
        var sup = x.ByRole("CLEANING_SUPERVISOR").First();
        for (int i = 0; i < 60; i++)
        {
            var at = _now.AddHours(R.Next(-72, 24)); var done = at < _now;
            x.Exec("INSERT dbo.CleaningTasks(Area,TaskType,PlannedAt,AssignedStaffId,Status,CompletedAt,VerifiedBy) VALUES(@a,@t,@at,@s,@st,@ca,@vb)",
                new { a = Pick(new[] { "Acil servis", "Poliklinik koridoru", "Ameliyathane 2", "Yoğun bakım", "Yemekhane", "Bekleme salonu" }), t = Pick(new[] { "Routine", "Routine", "Terminal", "Spill" }), at, s = Pick(cleaners).Id, st = done ? (i % 3 == 0 ? "Done" : "Verified") : "Planned", ca = done ? at.AddMinutes(45) : (DateTime?)null, vb = done && i % 3 != 0 ? sup.UserId : (int?)null });
        }
        var menus = new[] { ("Mercimek çorbası, tavuk sote, pilav, mevsim salatası", "Lentil soup, chicken sauté, rice, seasonal salad"), ("Ezogelin çorbası, etli kuru fasulye, bulgur pilavı, cacık", "Ezogelin soup, beans with meat, bulgur, tzatziki"), ("Sebze çorbası, fırın köfte, patates püresi, meyve", "Vegetable soup, baked meatballs, mashed potatoes, fruit"), ("Yayla çorbası, zeytinyağlı taze fasulye, makarna, yoğurt", "Yogurt soup, green beans in olive oil, pasta, yogurt") };
        for (int d = -7; d <= 7; d++)
            foreach (var diet in new[] { "Standard", "Diabetic", "LowSalt", "Staff" })
            {
                var m = Pick(menus); var date = _today.AddDays(d);
                x.Exec("INSERT dbo.CafeteriaMenus(MenuDate,Meal,DietType,MenuTr,MenuEn,PlannedPortions,ServedPortions,Status) VALUES(@date,N'Lunch',@diet,@tr,@en,@pp,@sp,@st)",
                    new { date, diet, tr = m.Item1 + (diet == "Diabetic" ? " (şekersiz)" : diet == "LowSalt" ? " (az tuzlu)" : ""), en = m.Item2 + (diet == "Diabetic" ? " (sugar-free)" : diet == "LowSalt" ? " (low salt)" : ""), pp = diet == "Staff" ? 450 : 120, sp = d < 0 ? (diet == "Staff" ? 430 : 112) : (int?)null, st = d < 0 ? "Served" : d < 3 ? "Approved" : "Planned" });
            }
        var auditors = x.ByRole("QUALITY").ToList();
        for (int i = 0; i < 12; i++)
        {
            var date = _today.AddDays(-R.Next(-20, 200)); var done = date < _today;
            var aid = x.Id("INSERT dbo.QualityAudits(Title,Area,AuditDate,AuditorStaffId,Score,Status) OUTPUT INSERTED.Id VALUES(@t,@a,@d,@s,@sc,@st)",
                new { t = Pick(new[] { "El hijyeni uyum denetimi", "İlaç güvenliği denetimi", "Hasta kimlik doğrulama denetimi", "Atık yönetimi denetimi", "Düşme riski değerlendirmesi" }), a = Pick(new[] { "Yataklı servisler", "Acil servis", "Ameliyathane", "Eczane", "Yoğun bakım" }), d = date, s = Pick(auditors).Id, sc = done ? R.Next(62, 98) : (int?)null, st = done ? (i % 3 == 0 ? "Closed" : "Completed") : "Planned" });
            if (done)
                for (int k = 0; k < 2; k++)
                    x.Exec("INSERT dbo.QualityActions(AuditId,Description,OwnerStaffId,DueDate,Status,ClosedAt) VALUES(@aid,@d,@o,@due,@st,@ca)",
                        new { aid, d = Pick(new[] { "Personel eğitimi planlanacak", "Talimat güncellenecek", "Uyarı levhaları yenilenecek", "Kontrol listesi revize edilecek" }), o = Pick(x.Staff).Id, due = date.AddDays(30), st = k == 0 ? "Done" : date.AddDays(30) < _today ? "Overdue" : "Open", ca = k == 0 ? date.AddDays(10) : (DateTime?)null });
        }
        var rights = x.ByRole("PATIENT_RIGHTS").ToList();
        for (int i = 0; i < 30; i++)
        {
            var at = _now.AddDays(-R.Next(0, 120)); var st = i < 18 ? "Closed" : i < 24 ? "Resolved" : i < 28 ? "Investigating" : "New";
            x.Exec("INSERT dbo.PatientComplaints(ComplaintNo,PatientId,Channel,Subject,Description,ReceivedAt,Status,AssignedStaffId,Resolution,ResolvedAt) VALUES(@no,@p,@ch,@s,@d,@at,@st,@a,@res,@ra)",
                new { no = Num("HHB", AppointmentService.ToLocal(at)), p = Pick(x.Patients).Id, ch = Pick(new[] { "Web", "Desk", "Phone", "Form" }), s = Pick(new[] { "Randevu bekleme süresi", "Otopark yetersizliği", "Bilgilendirme eksikliği", "Teşekkür", "Fatura sorusu" }), d = "Başvuru sahibinin iletimi kayıt altına alındı.", at, st, a = st == "New" ? (int?)null : Pick(rights).Id, res = st is "Closed" or "Resolved" ? "Başvuru sahibi bilgilendirildi, ilgili birimle görüşüldü." : null, ra = st is "Closed" or "Resolved" ? at.AddDays(3) : (DateTime?)null });
        }
        var gm = x.ByRole("GENERAL_MANAGER").First(); var chief = x.ByRole("CHIEF_PHYSICIAN").First();
        var decisions = new[] { "Poliklinik çalışma saatlerinin 08.30'a çekilmesi", "Acil servis triyaj alanının genişletilmesi", "Yıllık hizmet içi eğitim planının onaylanması", "Atık ayrıştırma projesinin başlatılması", "Hasta memnuniyeti anketinin dijitalleştirilmesi", "Yeni diyaliz cihazı alımı", "Personel otoparkı düzenlemesi", "Yangın tatbikatı takvimi", "Enerji tasarrufu tedbirleri", "Kurum içi iletişim kanallarının sadeleştirilmesi", "Kalite göstergelerinin aylık raporlanması", "Bekleme salonlarına bilgilendirme ekranı", "Ameliyathane planlama kurallarının güncellenmesi", "İlaç güvenliği komitesi kurulması", "Gönüllü kan bağışı kampanyası" };
        for (int i = 0; i < decisions.Length; i++)
        {
            var d = _today.AddDays(-R.Next(5, 200));
            x.Exec("INSERT dbo.ManagementDecisions(DecisionNo,OrgUnitId,Title,Description,DecisionDate,OwnerStaffId,DueDate,Status) VALUES(@no,@org,@t,@desc,@d,@o,@due,@st)",
                new { no = Num("KRR", d), org = x.Org[i % 2 == 0 ? "ADM-GM" : "ADM-BAS"], t = decisions[i], desc = "Yönetim toplantısında görüşülerek karara bağlanmıştır.", d, o = i % 2 == 0 ? gm.Id : chief.Id, due = d.AddDays(60), st = Pick(new[] { "Approved", "InProgress", "InProgress", "Completed" }) });
        }
        _log("İdari birim kayıtları oluşturuldu (hukuk, güvenlik, temizlik, yemekhane, kalite, hasta hakları, yönetim).");
    }

    // ---------- WEB ----------
    private void SeedWeb(Ctx x)
    {
        var dir = Path.Combine(_cfg.ResolvedDataDirectory, "webimages");
        Directory.CreateDirectory(dir);
        var webAdmin = x.ByRole("WEB_ADMIN").First();
        // Bölüm ve hekim görselleri web sitesindeki lisanslı fotoğraf kitaplığından gelir (wwwroot/img/foto); hekimler için portre kullanılmaz.
        var docs = x.Staff.Where(s => s.SpecCode != null && s.StaffType == "Doctor").ToList();
        var ann = new (string Tr, string En, string Cat)[]
        {
            ("Yeni poliklinik çalışma saatleri","New outpatient clinic hours","Duyuru"),("Grip aşısı uygulamaları başladı","Flu vaccinations have started","Sağlık"),("Online randevu talebi hizmetinizde","Online appointment requests are available","Dijital"),
            ("Otopark düzenlemesi hakkında","About the car park arrangement","Ziyaretçi"),("Gönüllü kan bağışı kampanyası","Voluntary blood donation campaign","Etkinlik"),("Bayram döneminde acil servis hizmeti","Emergency services during the holiday","Duyuru"),
            ("Diyabet eğitim günleri","Diabetes education days","Etkinlik"),("Ziyaret saatleri güncellendi","Visiting hours updated","Ziyaretçi"),("Yeni yoğun bakım yatakları hizmette","New intensive care beds in service","Kurumsal"),
            ("Hasta hakları birimi iletişim kanalları","Patient rights unit contact channels","Kurumsal"),("Sigarayı bırakma polikliniği açıldı","Smoking cessation clinic opened","Sağlık"),("Anlaşmalı kurum listesi güncellendi","Contracted institutions list updated","Kurumsal"),
            ("Engelsiz erişim düzenlemeleri","Accessibility improvements","Ziyaretçi"),("Check-up paketlerimiz yenilendi","Our check-up packages have been renewed","Sağlık"),("Emzirme danışmanlığı hizmeti","Breastfeeding counselling service","Sağlık"),
            ("Hastane içi yönlendirme tabelaları yenilendi","In-hospital signage renewed","Ziyaretçi"),("Kalite belgelendirme hazırlıkları","Quality preparations","Kurumsal"),("Yaz dönemi sağlık önerileri","Summer health tips","Sağlık"),
            ("Web sitemizde canlı sohbet hizmeti","Live chat on our website","Dijital"),("Yeni yıl mesajı","New year message","Kurumsal"),
        };
        var art = new (string Tr, string En, string Cat)[]
        {
            ("Hipertansiyonla yaşamak","Living with hypertension","Kardiyoloji"),("Kalp sağlığı için 7 öneri","7 tips for heart health","Kardiyoloji"),("Diyabette ayak bakımı","Foot care in diabetes","Endokrinoloji"),
            ("Çocuklarda ateş ne zaman tehlikelidir?","When is fever dangerous in children?","Çocuk Sağlığı"),("Bel ağrısından korunma","Preventing low back pain","Fizik Tedavi"),("Migren tetikleyicileri","Migraine triggers","Nöroloji"),
            ("Mevsimsel alerjiler","Seasonal allergies","Alerji"),("Sağlıklı uyku alışkanlıkları","Healthy sleep habits","Genel"),("Böbrek taşı ve sıvı tüketimi","Kidney stones and fluid intake","Üroloji"),
            ("Göz sağlığı ve ekran kullanımı","Eye health and screen use","Göz"),("Astımda inhaler kullanımı","Using inhalers in asthma","Göğüs Hastalıkları"),("Gebelikte beslenme","Nutrition in pregnancy","Kadın Doğum"),
            ("Kolesterol nedir?","What is cholesterol?","Kardiyoloji"),("Spor yaralanmalarında ilk yardım","First aid for sports injuries","Spor Hekimliği"),("Kemik erimesine karşı önlemler","Preventing osteoporosis","Romatoloji"),
            ("Ağız ve diş sağlığı","Oral and dental health","Diş"),("Kronik ağrı yönetimi","Managing chronic pain","Algoloji"),("Sağlıklı yaşlanma","Healthy ageing","Geriatri"),
            ("Tiroid bezi ve metabolizma","Thyroid and metabolism","Endokrinoloji"),("Kansızlığın belirtileri","Signs of anaemia","Hematoloji"),("Güneşten korunma","Sun protection","Dermatoloji"),
            ("Mide yanması ve reflü","Heartburn and reflux","Gastroenteroloji"),("Kaygı ile başa çıkma","Coping with anxiety","Psikiyatri"),("El hijyeninin önemi","The importance of hand hygiene","Enfeksiyon"),
            ("Ameliyat öncesi hazırlık","Preparing for surgery","Genel Cerrahi"),("Bebeklerde aşı takvimi","Infant vaccination schedule","Çocuk Sağlığı"),("Fiziksel aktivite önerileri","Physical activity recommendations","Genel"),
            ("Kulak çınlaması","Tinnitus","KBB"),("Varis ve dolaşım","Varicose veins and circulation","Kalp Damar Cerrahisi"),("Dengeli beslenme tabağı","The balanced plate","Beslenme"),
        };
        int idx = 0;
        void Post(string kind, (string Tr, string En, string Cat) p, int i)
        {
            int? img = null; idx++;
            var bodyTr = $"## {p.Tr}\n\nBu yazı, MEDORA Hastanesi uzman hekimlerinin önerileri doğrultusunda genel bilgilendirme için hazırlanmıştır; tanı ve tedavi için hekiminize başvurunuz.\n\n- Düzenli kontrollerinizi aksatmayın.\n- Şikâyetleriniz artarsa web sitemizdeki **Online Randevu** sayfasından randevu talebi bırakabilir ya da **0535 054 4205** numaralı hattımızı arayabilirsiniz.\n- Acil durumlarda en yakın acil servise başvurunuz.";
            var bodyEn = $"## {p.En}\n\nThis article was prepared for general information based on the recommendations of MEDORA Hospital specialists; consult your physician for diagnosis and treatment.\n\n- Keep up with regular check-ups.\n- If your complaints increase, leave an appointment request on our **Online Appointment** page or call **+90 535 054 4205**.\n- In emergencies, go to the nearest emergency department.";
            var text = WebArticles.For(p.Tr);
            var slug = Core.Text.Slug.From(p.Tr);
            var published = _now.AddDays(-R.Next(1, 200));
            x.Exec(@"INSERT dbo.WebPosts(Kind,Slug,Category,TitleTr,TitleEn,SummaryTr,SummaryEn,BodyTr,BodyEn,ImageId,Status,PublishedAt,UpdatedBy) VALUES(@kind,@slug,@Cat,@Tr,@En,@sTr,@sEn,@bodyTr,@bodyEn,@img,@st,@published,@u)",
                new { kind, slug, p.Cat, p.Tr, p.En, sTr = text?.SummaryTr ?? p.Tr, sEn = text?.SummaryEn ?? p.En, bodyTr = text?.BodyTr ?? bodyTr, bodyEn = text?.BodyEn ?? bodyEn, img, st = i == 0 && kind == "Article" ? "Draft" : "Published", published, u = webAdmin.UserId });
        }
        for (int i = 0; i < ann.Length; i++) Post("Announcement", ann[i], i);
        for (int i = 0; i < art.Length; i++) Post("Article", art[i], i);
        _log($"Web: {ann.Length} duyuru, {art.Length} makale, {docs.Count} hekim profili");
    }

    // ---------- WEB TALEPLERİ (randevu talebi, iletişim, geri arama, canlı sohbet) ----------
    private void SeedWebRequests(Ctx x)
    {
        var registrar = x.ByRole("REGISTRAR").First();
        var agents = x.ByRole("SUPPORT_AGENT").ToList();
        // Arama bekleyen randevu talepleri: önümüzdeki günlerde boş saatlere
        var docs = x.Staff.Where(s => s.SpecCode != null && s.StaffType == "Doctor").ToList();
        int made = 0, guard = 0;
        while (made < 9 && guard++ < 400)
        {
            var d = Pick(docs);
            var day = _today.AddDays(R.Next(1, 8));
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            var start = day.AddHours(R.Next(9, 16)).AddMinutes(R.Next(0, 2) * 30);
            if (start.Hour == 12) continue;
            var su = Utc(start);
            if (x.Scalar<int>("SELECT COUNT(*) FROM dbo.Appointments WHERE DoctorId=@Id AND StartAt=@su AND Status<>N'Cancelled'", new { d.Id, su }) > 0) continue;
            if (x.Scalar<int>("SELECT COUNT(*) FROM dbo.AppointmentRequests WHERE DoctorId=@Id AND StartAt=@su", new { d.Id, su }) > 0) continue;
            if (x.Scalar<int>("SELECT COUNT(*) FROM dbo.DoctorSchedules WHERE DoctorId=@Id AND DayOfWeek=@dow AND StartTime<=@t AND EndTime>@t", new { d.Id, dow = (int)day.DayOfWeek, t = start.TimeOfDay }) == 0) continue;
            var slot = x.Scalar<int>("SELECT SlotMinutes FROM dbo.DoctorSchedules WHERE DoctorId=@Id AND DayOfWeek=@dow", new { d.Id, dow = (int)day.DayOfWeek });
            if (start.Minute % slot != 0) continue;
            var p = Person();
            x.Exec(@"INSERT dbo.AppointmentRequests(DoctorId,SpecialtyId,StartAt,EndAt,FullName,Phone,Note,RequestedAt,IpAddress,CallAttempts)
VALUES(@Id,@spec,@su,@eu,@n,@ph,@note,@at,N'127.0.0.1',@calls)", new { d.Id, spec = x.Spec[d.SpecCode], su, eu = Utc(start.AddMinutes(slot)), n = p.First + " " + p.Last, ph = Phone(),
                note = Chance(0.4) ? Pick(new[] { "Öğleden sonra aranmayı tercih ederim.", "Kontrol randevusu istiyorum.", "İlk kez başvuruyorum." }) : null, at = _now.AddHours(-R.Next(1, 30)), calls = made % 4 == 0 ? 1 : 0 });
            made++;
        }
        // İletişim mesajları ve geri arama talepleri: ilgili birimlere
        var topics = new (string Dep, string Subject, string Text)[]
        {
            ("Appointments", "Randevu saatini değiştirmek istiyorum", "Önümüzdeki hafta kardiyoloji randevumu bir gün ileri almak istiyorum, yardımcı olabilir misiniz?"),
            ("Billing", "Fatura bilgisi", "Geçen ayki muayene faturamın bir kopyasını e-posta ile alabilir miyim?"),
            ("PatientServices", "Teşekkür", "Fizik tedavi ekibinize ilgileri için çok teşekkür ederim."),
            ("General", "Otopark ve ulaşım", "Hastanenize toplu taşıma ile nasıl ulaşabilirim? Otopark ücretli mi?"),
            ("Medical", "Check-up programı", "Kapsamlı check-up programınızın içeriği hakkında bilgi almak istiyorum."),
            ("HumanResources", "İş başvurusu", "Hemşire kadronuz için açık pozisyon olup olmadığını öğrenmek istiyorum."),
            ("Billing", "Anlaşmalı sigorta", "Özel sağlık sigortam hastanenizle anlaşmalı mı?"),
            ("General", "Ziyaret saatleri", "Yoğun bakım ziyaret saatleri nedir?"),
        };
        for (int i = 0; i < topics.Length; i++)
        {
            var t = topics[i]; var p = Person();
            x.Exec(@"INSERT dbo.ContactMessages(Kind,Department,Name,Email,Phone,Subject,Message,ReceivedAt,IpAddress,Status,HandledBy,HandledAt)
VALUES(N'Contact',@Dep,@n,NULL,@ph,@Subject,@Text,@at,N'127.0.0.1',@st,@hb,@ha)", new { t.Dep, n = p.First + " " + p.Last, ph = Phone(), t.Subject, t.Text, at = _now.AddHours(-R.Next(2, 400)),
                st = i < 4 ? "Answered" : "New", hb = i < 4 ? registrar.UserId : (int?)null, ha = i < 4 ? _now.AddHours(-1) : (DateTime?)null });
        }
        var times = new[] { "Any", "Morning", "Noon", "Evening" };
        for (int i = 0; i < 6; i++)
        {
            var p = Person();
            x.Exec(@"INSERT dbo.ContactMessages(Kind,Department,Name,Phone,Subject,Message,PreferredTime,ReceivedAt,IpAddress,Status)
VALUES(N'Callback',@dep,@n,@ph,N'Geri arama talebi',@m,@pt,@at,N'127.0.0.1',@st)", new { dep = i % 3 == 0 ? "General" : "Appointments", n = p.First + " " + p.Last, ph = Phone(),
                m = Pick(new[] { "Ortopedi bölümü hakkında bilgi almak istiyorum.", "Çocuğum için göz muayenesi randevusu.", "—", "Check-up fiyatları hakkında." }), pt = times[i % 4], at = _now.AddHours(-R.Next(1, 48)), st = i < 2 ? "Answered" : "New" });
        }
        // Canlı sohbetler
        for (int i = 0; i < 6; i++)
        {
            var p = Person(); var at = _now.AddHours(-R.Next(1, 120));
            var st = i < 3 ? "Closed" : i < 5 ? "Assigned" : "Open";
            var agent = st == "Open" ? null : Pick(agents);
            var token = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            var cid = x.Id(@"INSERT dbo.WebChats(VisitorName,VisitorPhone,Topic,TokenHash,Status,AssignedUserId,IpAddress,CreatedAt,LastMessageAt,ClosedAt) OUTPUT INSERTED.Id
VALUES(@n,@ph,@t,@h,@st,@a,N'127.0.0.1',@at,@lm,@ca)", new { n = p.First + " " + p.Last, ph = Chance(0.6) ? Phone() : null, t = Pick(new[] { "Randevu", "Bölüm bilgisi", "Fiyat bilgisi", "Ulaşım" }),
                h = System.Security.Cryptography.SHA256.HashData(token), st, a = agent?.UserId, at, lm = at.AddMinutes(6), ca = st == "Closed" ? at.AddMinutes(20) : (DateTime?)null });
            x.Exec("INSERT dbo.WebChatMessages(ChatId,SenderKind,Text,At,ReadAt) VALUES(@cid,N'Visitor',N'Merhaba, bilgi alabilir miyim?',@at,@r)", new { cid, at, r = agent != null ? at.AddMinutes(1) : (DateTime?)null });
            if (agent != null) x.Exec("INSERT dbo.WebChatMessages(ChatId,SenderKind,StaffUserId,Text,At) VALUES(@cid,N'Staff',@u,N'Merhaba, MEDORA Hastanesi hasta iletişim ekibi. Size nasıl yardımcı olabiliriz?',@at)", new { cid, u = agent.UserId, at = at.AddMinutes(3) });
        }
        _log($"Web talepleri: {made} randevu talebi, {topics.Length} mesaj, 6 geri arama, 6 sohbet");
    }

    private void SeedNotificationsAndAudit(Ctx x)
    {
        foreach (var d in x.ByRole("DOCTOR").Take(40))
            x.Exec("INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,CreatedAt) VALUES(@UserId,N'Lab',N'Onaylanmış tahlil sonucu var',N'An approved lab result is available',N'LabOrder',@at)", new { d.UserId, at = _now.AddHours(-R.Next(1, 30)) });
        var users = x.Staff.Take(80).ToList();
        foreach (var u in users)
            x.Exec("INSERT dbo.AuditLog(At,UserId,Username,RoleCode,Action,EntityType,Result,Detail,Client,MachineName,IpAddress,IsSample) SELECT @at,@UserId,Username,@Role,N'Login',N'User',N'Success',N'Personel girişi',N'Desktop',N'MEDORA-PC',N'127.0.0.1',1 FROM dbo.Users WHERE Id=@UserId",
                new { at = _now.AddHours(-R.Next(1, 200)), u.UserId, u.Role });
    }

    // ---------- ÇIKTILAR ----------
    private string WriteCredentialWorkbook() => CredentialList.WriteWorkbook(_cfg, _creds);

    private string WriteImageSources()
    {
        var path = Path.Combine(_cfg.ResolvedDataDirectory, "Gorsel_Kaynaklari.csv");
        var lines = new List<string> { "Dosya;Kategori;Kaynak;Lisans;Not" };
        lines.AddRange(_imageSources.Select(s => string.Join(";", s.Select(v => v.Replace(";", ",")))));
        File.WriteAllLines(path, lines, new System.Text.UTF8Encoding(true));
        return path;
    }
}
