using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

public sealed class ServerInfo
{
    public bool Ok { get; set; }
    public string Version { get; set; }
    public string Edition { get; set; }
    public string Error { get; set; }
    public bool DatabaseExists { get; set; }
    public bool CanCreateDatabase { get; set; }
    public string[] OtherDatabases { get; set; } = Array.Empty<string>();
}

public sealed class InstallResult
{
    public bool CreatedDatabase { get; set; }
    public int SchemaBatches { get; set; }
    public bool SuperAdminCreated { get; set; }
    public string SuperAdminUsername { get; set; }
    public string SuperAdminTempPassword { get; set; }
    public string DataMode { get; set; }
    public List<string> Log { get; } = new();
}

/// <summary>
/// Güvenli kurulum: yalnız hedef MEDORA veritabanını oluşturur/günceller. Başka veritabanına
/// (ör. MedoraHISDemo) dokunmaz; DROP/TRUNCATE kullanmaz; şema betikleri tekrar çalıştırılabilir.
/// </summary>
public sealed class DatabaseInstaller
{
    private readonly MedoraConfig _cfg;
    public DatabaseInstaller(MedoraConfig cfg) { _cfg = cfg; }

    public ServerInfo Probe()
    {
        var info = new ServerInfo();
        try
        {
            using var c = new SqlConnection(_cfg.ConnectionString("master"));
            c.Open();
            info.Version = c.ExecuteScalar<string>("SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50))");
            info.Edition = c.ExecuteScalar<string>("SELECT CAST(SERVERPROPERTY('Edition') AS nvarchar(100))");
            info.DatabaseExists = c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.databases WHERE name=@n", new { n = _cfg.Database }) > 0;
            info.CanCreateDatabase = c.ExecuteScalar<int>("SELECT CASE WHEN HAS_PERMS_BY_NAME(NULL, NULL, 'CREATE ANY DATABASE')=1 OR IS_SRVROLEMEMBER('dbcreator')=1 OR IS_SRVROLEMEMBER('sysadmin')=1 THEN 1 ELSE 0 END") == 1;
            info.OtherDatabases = c.Query<string>("SELECT name FROM sys.databases WHERE database_id > 4 AND name <> @n ORDER BY name", new { n = _cfg.Database }).ToArray();
            info.Ok = true;
        }
        catch (Exception ex) { info.Error = ex.Message; }
        return info;
    }

    public InstallResult Install(string dataMode = "Empty", Action<string> log = null, bool classroom = false)
    {
        var result = new InstallResult();
        void Log(string m) { result.Log.Add(m); log?.Invoke(m); }
        if (dataMode is not ("Empty" or "Training")) throw new ArgumentException("dataMode");

        if (_cfg.ProjectDatabase)
        {
            result.CreatedDatabase = ProjectDatabaseFiles.Prepare(_cfg, true);
            Log($"Proje veritabanı: {_cfg.ProjectMdf}");
            // Mevcut şema varsa şifreleme anahtarını güncellemeden önce doğrula.
            if (!result.CreatedDatabase)
            {
                using var check = new SqlConnection(_cfg.ConnectionString());
                check.Open();
                if (check.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.tables WHERE name=N'Settings'") > 0)
                    ProjectDatabaseFiles.VerifyKey(_cfg);
            }
        }
        else using (var m = new SqlConnection(_cfg.ConnectionString("master")))
        {
            m.Open();
            var exists = m.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.databases WHERE name=@n", new { n = _cfg.Database }) > 0;
            if (!exists)
            {
                if (!MedoraConfig.IsSafeDbName(_cfg.Database)) throw new InvalidOperationException("Geçersiz veritabanı adı");
                m.Execute($"CREATE DATABASE [{_cfg.Database}]");
                result.CreatedDatabase = true;
                Log($"Veritabanı oluşturuldu: {_cfg.Database}");
            }
            else Log($"Mevcut veritabanı korunuyor: {_cfg.Database}");
        }
        SqlConnection.ClearAllPools();

        var script = LoadSchemaScript();
        var batches = SplitBatches(script);
        using (var c = new SqlConnection(_cfg.ConnectionString()))
        {
            c.Open();
            using var tx = c.BeginTransaction();
            try
            {
                foreach (var b in batches) c.Execute(b, transaction: tx, commandTimeout: 120);
                tx.Commit();
            }
            catch { tx.Rollback(); throw; }
        }
        result.SchemaBatches = batches.Count;
        Log($"Şema uygulandı ({batches.Count} komut grubu).");

        var db = new Db(_cfg);
        db.Tx((c, tx) =>
        {
            SyncCatalog(c, tx);
            SeedReference(c, tx);
            var currentMode = c.ExecuteScalar<string>("SELECT DataMode FROM dbo.SchemaInfo WHERE Id=1", transaction: tx);
            result.DataMode = currentMode;
        });
        Log("Modül, yetki, rol ve kurum tanımları senkronlandı.");

        var sa = EnsureSuperAdmin(db, classroom && result.CreatedDatabase && _cfg.ProjectDatabase);
        result.SuperAdminUsername = "yusuf.polat";
        if (sa != null) { result.SuperAdminCreated = true; result.SuperAdminTempPassword = sa; Log("Tek tam yetkili hesap oluşturuldu: yusuf.polat."); }
        else Log("Tam yetkili hesap zaten mevcut; parolası değiştirilmedi.");
        return result;
    }

    public static string LoadSchemaScript()
    {
        var asm = typeof(DatabaseInstaller).Assembly;
        using var s = asm.GetManifestResourceStream("MEDORA.Sql.01_Schema.sql") ?? throw new InvalidOperationException("Şema kaynağı bulunamadı");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    public static List<string> SplitBatches(string script) =>
        Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
             .Select(b => b.Trim()).Where(b => b.Length > 0 && !Regex.IsMatch(b, @"^(--[^\n]*\n?|/\*.*?\*/|\s)*$", RegexOptions.Singleline)).ToList();

    private static void SyncCatalog(SqlConnection c, SqlTransaction tx)
    {
        int sort = 0;
        foreach (var m in Catalog.Modules)
        {
            c.Execute(@"MERGE dbo.Modules AS t USING (SELECT @Code AS Code) s ON t.Code=s.Code
WHEN MATCHED THEN UPDATE SET NameTr=@NameTr, NameEn=@NameEn, GroupCode=@Group, SortOrder=@Sort, IsCore=@Core
WHEN NOT MATCHED THEN INSERT(Code,NameTr,NameEn,GroupCode,SortOrder,IsEnabled,IsCore) VALUES(@Code,@NameTr,@NameEn,@Group,@Sort,1,@Core);",
                new { m.Code, m.NameTr, m.NameEn, m.Group, Sort = sort++, Core = m.Code is "dashboard" or "accounts" or "system" or "audit" }, tx);
            foreach (var a in m.Actions)
            {
                c.Execute(@"MERGE dbo.Permissions AS t USING (SELECT @Code AS Code) s ON t.Code=s.Code
WHEN MATCHED THEN UPDATE SET ModuleCode=@Mod, ActionCode=@Act, NameTr=@Tr, NameEn=@En, Sensitivity=@Sens
WHEN NOT MATCHED THEN INSERT(Code,ModuleCode,ActionCode,NameTr,NameEn,Sensitivity) VALUES(@Code,@Mod,@Act,@Tr,@En,@Sens);",
                    new { Code = $"{m.Code}.{a}", Mod = m.Code, Act = a, Tr = $"{m.NameTr} - {Actions.Tr(a)}", En = $"{m.NameEn} - {Actions.En(a)}", Sens = m.Sensitivity }, tx);
            }
        }
        foreach (var r in Catalog.Roles)
        {
            c.Execute(@"MERGE dbo.Roles AS t USING (SELECT @Code AS Code) s ON t.Code=s.Code
WHEN MATCHED THEN UPDATE SET NameTr=@NameTr, NameEn=@NameEn, IsSuperAdmin=@IsSuperAdmin, IsPatient=@IsPatient, CeilingLevel=@Ceiling, StartModule=@StartModule, StaffType=@StaffType
WHEN NOT MATCHED THEN INSERT(Code,NameTr,NameEn,IsSuperAdmin,IsPatient,CeilingLevel,StartModule,StaffType) VALUES(@Code,@NameTr,@NameEn,@IsSuperAdmin,@IsPatient,@Ceiling,@StartModule,@StaffType);",
                new { r.Code, r.NameTr, r.NameEn, r.IsSuperAdmin, r.IsPatient, r.Ceiling, r.StartModule, r.StaffType }, tx);
            var roleId = c.ExecuteScalar<int>("SELECT Id FROM dbo.Roles WHERE Code=@Code", new { r.Code }, tx);
            c.Execute("DELETE FROM dbo.RolePermissions WHERE RoleId=@roleId", new { roleId }, tx);
            if (!r.IsSuperAdmin)
                foreach (var p in r.Permissions)
                    c.Execute("INSERT dbo.RolePermissions(RoleId,PermissionCode) VALUES(@roleId,@p)", new { roleId, p }, tx);
        }
        foreach (var g in Catalog.SecurityGroups)
        {
            c.Execute(@"IF NOT EXISTS (SELECT 1 FROM dbo.SecurityGroups WHERE Name=@Name)
INSERT dbo.SecurityGroups(Name,DescriptionTr,DescriptionEn) VALUES(@Name,@DescTr,@DescEn)", new { g.Name, g.DescTr, g.DescEn }, tx);
            var gid = c.ExecuteScalar<int>("SELECT Id FROM dbo.SecurityGroups WHERE Name=@Name", new { g.Name }, tx);
            foreach (var p in g.Permissions)
                c.Execute("IF NOT EXISTS (SELECT 1 FROM dbo.GroupPermissions WHERE GroupId=@gid AND PermissionCode=@p) INSERT dbo.GroupPermissions(GroupId,PermissionCode) VALUES(@gid,@p)", new { gid, p }, tx);
        }
    }

    private static int EnsureOrg(SqlConnection c, SqlTransaction tx, string code, string tr, string en, string type, int? parent, int sort, string email = null)
    {
        var id = c.ExecuteScalar<int?>("SELECT Id FROM dbo.OrgUnits WHERE Code=@code", new { code }, tx);
        if (id.HasValue) return id.Value;
        return c.ExecuteScalar<int>(@"INSERT dbo.OrgUnits(ParentId,Code,NameTr,NameEn,UnitType,Email,SortOrder) OUTPUT INSERTED.Id VALUES(@parent,@code,@tr,@en,@type,@email,@sort)",
            new { parent, code, tr, en, type, email = email == null ? null : email + "@" + UsernamePolicy.DefaultDomain, sort }, tx);
    }

    private static void SeedReference(SqlConnection c, SqlTransaction tx)
    {
        var root = EnsureOrg(c, tx, "ROOT", "MEDORA Hastanesi", "MEDORA Hospital", "Root", null, 0, "info");
        var med = EnsureOrg(c, tx, "F-MED", "Tıbbi Birimler (Poliklinikler)", "Medical Departments (Clinics)", "Folder", root, 1);
        var svc = EnsureOrg(c, tx, "F-SVC", "Tanı, Tedavi ve Hizmet Birimleri", "Diagnostic, Treatment & Service Units", "Folder", root, 2);
        var adm = EnsureOrg(c, tx, "F-ADM", "İdari Birimler", "Administrative Departments", "Folder", root, 3);
        var groupIds = new Dictionary<string, int>();
        int gi = 0;
        foreach (var g in ReferenceData.ClinicalGroups) groupIds[g.Code] = EnsureOrg(c, tx, "F-" + g.Code, g.Tr, g.En, "Folder", med, gi++);
        int si = 0;
        foreach (var s in ReferenceData.Specialties)
        {
            var org = EnsureOrg(c, tx, "CLN-" + s.Code, s.Tr + " Kliniği", s.En + " Clinic", "Clinical", groupIds[s.Group], si);
            c.Execute(@"IF NOT EXISTS (SELECT 1 FROM dbo.Specialties WHERE Code=@Code)
INSERT dbo.Specialties(Code,NameTr,NameEn,OrgUnitId,ExamFee,SlotMinutes,TemplateCode,DescriptionTr,DescriptionEn,IconKey,ImagePath,SortOrder)
VALUES(@Code,@Tr,@En,@org,@Fee,@Slot,@Code,@DescTr,@DescEn,@Icon,NULL,@si)",
                new { s.Code, s.Tr, s.En, org, s.Fee, s.Slot, s.DescTr, s.DescEn, s.Icon, si = si++ }, tx);
        }
        if (c.ExecuteScalar<string>("SELECT DataMode FROM dbo.SchemaInfo WHERE Id=1", transaction: tx) == "Training")
        {
        // Eski sürümlerin üretilmiş bölüm görselleri artık kullanılmaz; web sitesi bölüme uygun fotoğrafı kullanır.
        c.Execute("UPDATE dbo.Specialties SET ImagePath=NULL WHERE ImagePath IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.WebImages i WHERE i.FileName=dbo.Specialties.ImagePath AND i.IsActive=1)", transaction: tx);
        // Eski kurulumların üretilmiş (sentetik) web görselleri yerini lisanslı yerel fotoğraflara bırakır; kayıtlar silinmez, pasifleşir.
        c.Execute(@"UPDATE dbo.WebPosts SET ImageId=NULL WHERE ImageId IN (SELECT Id FROM dbo.WebImages WHERE IsSynthetic=1);
UPDATE dbo.WebPages SET ImageId=NULL WHERE ImageId IN (SELECT Id FROM dbo.WebImages WHERE IsSynthetic=1);
UPDATE dbo.Specialties SET ImagePath=NULL WHERE ImagePath IN (SELECT FileName FROM dbo.WebImages WHERE IsSynthetic=1);
UPDATE dbo.WebImages SET IsActive=0 WHERE IsSynthetic=1 AND IsActive=1;", transaction: tx);
        c.Execute("UPDATE dbo.Institutions SET Email=REPLACE(Email, N'@ornek.test', N'@medora.com.tr') WHERE Email LIKE N'%@ornek.test'", transaction: tx);
        c.Execute("UPDATE dbo.Suppliers SET Email=REPLACE(Email, N'@ornek.test', N'@tedarik.medora.com.tr') WHERE Email LIKE N'%@ornek.test'", transaction: tx);
        DoctorProfiles.UpgradeOld(c, tx); // eski kısa/şablon hekim özgeçmişleri
        WebArticles.UpgradeOld(c, tx);    // eski kısa yazı özetleri
        WordingSweep(c, tx);              // eski sürümlerden kalan "kurgusal / eğitim amaçlı / demo" ifadeleri
        c.Execute("UPDATE dbo.ItAssets SET Brand=N'Kuzey Bilişim' WHERE Brand=N'Kurgu Bilişim'", transaction: tx);
        c.Execute("UPDATE dbo.AuditLog SET Detail=N'Personel girişi' WHERE Detail=N'Eğitim verisi örnek kaydı'", transaction: tx);
        }
        int k = 0;
        foreach (var u in ReferenceData.ServiceUnits) EnsureOrg(c, tx, u.Code, u.Tr, u.En, "Service", svc, k++, u.Email);
        k = 0;
        foreach (var d in ReferenceData.AdminDepartments) EnsureOrg(c, tx, d.Code, d.Tr, d.En, "Administrative", adm, k++, d.Email);

        // Muayene şablonları: her branş için ayrı alan seti
        foreach (var (code, fields) in ReferenceData.TemplateFields)
        {
            var spec = ReferenceData.Specialties.FirstOrDefault(s => s.Code == code);
            var json = JsonSerializer.Serialize(fields.Select(ParseField));
            c.Execute(@"MERGE dbo.ExamTemplates AS t USING (SELECT @code AS Code) s ON t.Code=s.Code
WHEN MATCHED THEN UPDATE SET NameTr=@tr, NameEn=@en, FieldsJson=@json
WHEN NOT MATCHED THEN INSERT(Code,NameTr,NameEn,FieldsJson) VALUES(@code,@tr,@en,@json);",
                new { code, tr = spec?.Tr ?? "Genel muayene", en = spec?.En ?? "General examination", json }, tx);
        }

        foreach (var t in ReferenceData.LabTests)
            c.Execute(@"IF NOT EXISTS (SELECT 1 FROM dbo.LabTests WHERE Code=@Code)
INSERT dbo.LabTests(Code,NameTr,NameEn,Category,SampleType,Unit,RefLow,RefHigh,RefLowF,RefHighF,Price) VALUES(@Code,@Tr,@En,@Cat,@Sample,@Unit,@Lo,@Hi,@LoF,@HiF,@Price)", t, tx);
        foreach (var p in ReferenceData.RadiologyProcedures)
            c.Execute(@"IF NOT EXISTS (SELECT 1 FROM dbo.RadiologyProcedures WHERE Code=@Code)
INSERT dbo.RadiologyProcedures(Code,NameTr,NameEn,Modality,BodyPart,Price) VALUES(@Code,@Tr,@En,@Mod,@Body,@Price)", new { p.Code, p.Tr, p.En, p.Mod, p.Body, p.Price }, tx);

        // Tarife: muayene ücretleri + yatak günü + ameliyat grupları
        foreach (var s in ReferenceData.Specialties)
            c.Execute("IF NOT EXISTS (SELECT 1 FROM dbo.ServiceTariffs WHERE Code=@code) INSERT dbo.ServiceTariffs(Code,NameTr,NameEn,Category,Price) VALUES(@code,@tr,@en,N'Muayene',@price)",
                new { code = "MUA-" + s.Code, tr = s.Tr + " muayenesi", en = s.En + " consultation", price = s.Fee }, tx);
        foreach (var (code, tr, en, cat, price) in new[]
        {
            ("YAT-GUN","Yatak günü (standart oda)","Bed day (standard room)","Yatış",3500m), ("YAT-YB","Yoğun bakım günü","ICU day","Yatış",12500m),
            ("AML-A","Ameliyat - A grubu","Surgery - group A","Ameliyat",45000m), ("AML-B","Ameliyat - B grubu","Surgery - group B","Ameliyat",28000m),
            ("AML-C","Ameliyat - C grubu","Surgery - group C","Ameliyat",15000m), ("ACL-MUA","Acil muayene","Emergency consultation","Acil",1600m),
            ("LAB-GEN","Laboratuvar tetkiki","Laboratory test","Laboratuvar",0m), ("RAD-GEN","Radyoloji tetkiki","Radiology study","Radyoloji",0m),
            ("DIY-SEANS","Diyaliz seansı","Dialysis session","Diyaliz",4200m), ("KEM-UYG","Kemoterapi uygulaması","Chemotherapy administration","Kemoterapi",5200m), ("ECZ-ILAC","Hastane eczanesi ilaç bedeli","Hospital pharmacy medication","Eczane",0m),
        })
            c.Execute("IF NOT EXISTS (SELECT 1 FROM dbo.ServiceTariffs WHERE Code=@code) INSERT dbo.ServiceTariffs(Code,NameTr,NameEn,Category,Price) VALUES(@code,@tr,@en,@cat,@price)", new { code, tr, en, cat, price }, tx);

        foreach (var (code, name, type, org) in new[] { ("ECZ", "Hastane Eczanesi", "Pharmacy", "SVC-ECZ"), ("MRK", "Merkez Depo", "Central", "ADM-DEPO"), ("AML", "Ameliyathane Deposu", "Department", "SVC-AMEL"), ("ACL", "Acil Servis Deposu", "Department", "SVC-ACIL"), ("LABD", "Laboratuvar Deposu", "Department", "SVC-LAB") })
            c.Execute("IF NOT EXISTS (SELECT 1 FROM dbo.Warehouses WHERE Code=@code) INSERT dbo.Warehouses(Code,Name,WarehouseType,OrgUnitId) VALUES(@code,@name,@type,(SELECT Id FROM dbo.OrgUnits WHERE Code=@org))", new { code, name, type, org }, tx);
        for (int i = 1; i <= 8; i++)
            c.Execute("IF NOT EXISTS (SELECT 1 FROM dbo.OperatingRooms WHERE Name=@n) INSERT dbo.OperatingRooms(Name) VALUES(@n)", new { n = $"Salon {i}" }, tx);

        int w = 0;
        foreach (var ward in ReferenceData.Wards)
        {
            var code = $"W{++w:D2}";
            var wardId = c.ExecuteScalar<int?>("SELECT Id FROM dbo.Wards WHERE Code=@code", new { code }, tx)
                ?? c.ExecuteScalar<int>("INSERT dbo.Wards(Code,Name,WardType,OrgUnitId,Floor) OUTPUT INSERTED.Id VALUES(@code,@Name,@Type,(SELECT Id FROM dbo.OrgUnits WHERE Code=@Org),@Floor)",
                    new { code, ward.Name, ward.Type, ward.Org, ward.Floor }, tx);
            for (int r = 1; r <= ward.Rooms; r++)
                for (int b = 1; b <= ward.BedsPerRoom; b++)
                    c.Execute("IF NOT EXISTS (SELECT 1 FROM dbo.Beds WHERE WardId=@wardId AND RoomNo=@room AND BedNo=@bed) INSERT dbo.Beds(WardId,RoomNo,BedNo) VALUES(@wardId,@room,@bed)",
                        new { wardId, room = $"{ward.Floor}{r:D2}", bed = ((char)('A' + b - 1)).ToString() }, tx);
        }

        foreach (var (key, value) in DefaultSettings)
            c.Execute("IF NOT EXISTS (SELECT 1 FROM dbo.Settings WHERE [Key]=@key) INSERT dbo.Settings([Key],[Value]) VALUES(@key,@value)", new { key, value }, tx);
        // Önceki sürümün varsayılanları (yalnız hiç değiştirilmemişse) güncel kurum bilgileriyle değiştirilir; kullanıcı değişikliğine dokunulmaz.
        foreach (var (key, oldValue) in LegacyDefaults)
        {
            var current = DefaultSettings.FirstOrDefault(d => d.Item1 == key).Item2;
            if (current == null) c.Execute("DELETE dbo.Settings WHERE [Key]=@key AND [Value] LIKE @oldValue", new { key, oldValue }, tx);
            else c.Execute("UPDATE dbo.Settings SET [Value]=@current WHERE [Key]=@key AND [Value] LIKE @oldValue", new { key, oldValue, current }, tx);
        }

        WebReference.Seed(c, tx);
    }

    /// <summary>Önceki sürümün değiştirilmemiş varsayılanları (değer kalıbı) ve artık kullanılmayan ayarlar.</summary>
    private static readonly (string Key, string OldPattern)[] LegacyDefaults =
    {
        ("hospital.address", "Sağlık Bulvarı No: 1%"), ("hospital.phone", "0 (000) 000 00 00"),
        ("hospital.colorPrimary", "#087F73"), ("hospital.colorDark", "#18252E"), ("hospital.colorAccent", "#005B52"),
        ("hospital.mapNote", "%"), ("web.dataNoticeTr", "%"), ("web.dataNoticeEn", "%"),
    };

    /// <summary>Ürünün gerçek bir kuruma teslim edilmediğini ima eden eski ifadeleri (önceki kurulumlardan kalan) temizler.</summary>
    public static readonly string[] BannedWording = { "%kurgusal%", "%kurgu %", "%Eğitim modunda%", "%eğitim amaçlı%", "%eğitim sistemi%", "%eğitim ve sunum%", "%demo amaçlı%", "%gerçek veri içermez%", "%hayali%", "%fictional%" };

    private static void WordingSweep(SqlConnection c, SqlTransaction tx)
    {
        var like = string.Join(" OR ", BannedWording.Select((_, i) => $"{{0}} LIKE @w{i}"));
        var args = new DynamicParameters();
        for (var i = 0; i < BannedWording.Length; i++) args.Add("w" + i, BannedWording[i]);
        foreach (var (key, value) in DefaultSettings)
            c.Execute($"UPDATE dbo.Settings SET [Value]=@value WHERE [Key]=@key AND ({string.Format(like, "[Value]")})", MergeArgs(args, new { key, value }), tx);
        foreach (var sp in ReferenceData.Specialties)
            c.Execute($"UPDATE dbo.Specialties SET DescriptionTr=@DescTr, DescriptionEn=@DescEn WHERE Code=@Code AND ({string.Format(like, "DescriptionTr")} OR {string.Format(like, "DescriptionEn")})", MergeArgs(args, new { sp.Code, sp.DescTr, sp.DescEn }), tx);
        foreach (var r in c.Query<(int Id, string TitleTr)>($"SELECT Id, TitleTr FROM dbo.WebPosts WHERE {string.Format(like, "SummaryTr")} OR {string.Format(like, "BodyTr")}", args, tx).ToList())
            if (WebArticles.For(r.TitleTr) is WebArticles.Text t)
                c.Execute("UPDATE dbo.WebPosts SET SummaryTr=@SummaryTr, SummaryEn=@SummaryEn, BodyTr=@BodyTr, BodyEn=@BodyEn WHERE Id=@Id", new { t.SummaryTr, t.SummaryEn, t.BodyTr, t.BodyEn, r.Id }, tx);
    }

    private static DynamicParameters MergeArgs(DynamicParameters a, object extra) { var d = new DynamicParameters(a); d.AddDynamicParams(extra); return d; }

    public static readonly (string, string)[] DefaultSettings =
    {
        ("hospital.name", "MEDORA Hastanesi"), ("hospital.nameEn", "MEDORA Hospital"),
        ("hospital.sloganTr", "Sağlığınız İçin Daima Yanınızda"), ("hospital.sloganEn", "Always by Your Side for Your Health"),
        ("hospital.address", "Papatya Sokak, Çekmeköy / İstanbul"),
        ("hospital.phone", "0535 054 4205"), ("hospital.email", "info@medora.com.tr"),
        ("hospital.hoursTr", "Poliklinik: Hafta içi 08:00–17:00 · Acil: 7/24"), ("hospital.hoursEn", "Outpatient: Weekdays 08:00–17:00 · Emergency: 24/7"),
        ("hospital.colorPrimary", "#14243A"), ("hospital.colorDark", "#0E1A2B"), ("hospital.colorAccent", "#C9A24E"),
        ("hospital.logoFileId", ""),
        ("hospital.mapQuery", "Papatya Sokak, Çekmeköy, İstanbul"),
        ("policy.emailDomain", "medora.com.tr"), ("policy.usernamePattern", "isim.soyad"),
        ("policy.lockoutThreshold", "5"), ("policy.lockoutMinutes", "15"), ("policy.sessionTimeoutMinutes", "30"),
        ("policy.recoveryCodeMinutes", "30"), ("policy.passwordHistory", "5"),
        ("files.maxUploadMb", "25"), ("backup.dailyEnabled", "1"), ("backup.dailyHour", "2"),
        ("tickets.slaHours.Critical", "4"), ("tickets.slaHours.High", "8"), ("tickets.slaHours.Normal", "24"), ("tickets.slaHours.Low", "72"),
    };

    private static object ParseField(string f)
    {
        var p = f.Split('|');
        var type = p[1];
        if (type == "number") return new { key = p[0], type, tr = p[2], en = p[3], min = decimal.Parse(p[4], System.Globalization.CultureInfo.InvariantCulture), max = decimal.Parse(p[5], System.Globalization.CultureInfo.InvariantCulture), required = p[6] == "1" };
        if (type == "select") return new { key = p[0], type, tr = p[2], en = p[3], options = p[4].Split(';'), required = p[5] == "1" };
        return new { key = p[0], type, tr = p[2], en = p[3], required = p[5] == "1" };
    }

    /// <summary>Tek Super Admin. Mevcutsa dokunmaz. Oluşturulursa geçici parolayı yalnız bir kez döndürür.</summary>
    public static string EnsureSuperAdmin(Db db, bool classroom = false)
    {
        return db.Tx((c, tx) =>
        {
            var exists = c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE IsSuperAdmin=1", transaction: tx);
            if (exists > 0) return null;
            var itOrg = c.ExecuteScalar<int>("SELECT Id FROM dbo.OrgUnits WHERE Code='ADM-BT'", transaction: tx);
            var staffId = c.ExecuteScalar<int?>("SELECT Id FROM dbo.Staff WHERE SicilNo='100001'", transaction: tx)
                ?? c.ExecuteScalar<int>(@"INSERT dbo.Staff(SicilNo,FirstName,LastName,TitleTr,TitleEn,StaffType,OrgUnitId,Gender,PhoneExt,HireDate,Status)
OUTPUT INSERTED.Id VALUES('100001',N'Yusuf Can',N'Polat',N'Sistem Yöneticisi',N'System Administrator',N'IT',@itOrg,'M','1024','2021-03-01',N'Active')", new { itOrg }, tx);
            var pwd = classroom ? ClassroomCredentials.Administrator : PasswordGenerator.Temporary(14);
            var h = PasswordHasher.Hash(pwd);
            var roleId = c.ExecuteScalar<int>("SELECT Id FROM dbo.Roles WHERE Code='SUPER_ADMIN'", transaction: tx);
            c.Execute(@"INSERT dbo.Users(UserType,Username,Email,PasswordHash,PasswordSalt,PasswordIterations,RoleId,StaffId,IsSuperAdmin,MustChangePassword)
VALUES(N'Staff',N'yusuf.polat',N'yusuf.polat@medora.com.tr',@Hash,@Salt,@Iterations,@roleId,@staffId,1,@mustChange)", new { h.Hash, h.Salt, h.Iterations, roleId, staffId, mustChange = !classroom }, tx);
            c.Execute("UPDATE dbo.OrgUnits SET ManagerStaffId=@staffId WHERE Code='ADM-BT' AND ManagerStaffId IS NULL", new { staffId }, tx);
            return pwd;
        });
    }
}
