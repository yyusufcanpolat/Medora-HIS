namespace MEDORA.Core.Security;

public static class Actions
{
    public const string View = "view", Create = "create", Edit = "edit", Delete = "delete", Approve = "approve", Export = "export";
    public static readonly string[] All = { View, Create, Edit, Delete, Approve, Export };
    public static string Tr(string a) => a switch { View => "Görüntüle", Create => "Oluştur", Edit => "Düzenle", Delete => "Sil/Pasifleştir", Approve => "Onayla", Export => "Dışa aktar", _ => a };
    public static string En(string a) => a switch { View => "View", Create => "Create", Edit => "Edit", Delete => "Delete/Deactivate", Approve => "Approve", Export => "Export", _ => a };
}

public sealed record ModuleDef(string Code, string Group, string NameTr, string NameEn, string Icon, string[] Actions, int Sensitivity = 1);
public sealed record MenuGroup(string Code, string NameTr, string NameEn, string Icon);
public sealed record RoleDef(string Code, string NameTr, string NameEn, string StaffType, string StartModule, int Ceiling, string[] Permissions, bool IsSuperAdmin = false, bool IsPatient = false);

/// <summary>Modül, yetki ve rol kataloğu. Veritabanı kurulumda bu katalogla senkronlanır (tek doğruluk kaynağı).</summary>
public static class Catalog
{
    static readonly string[] VCEDAX = Actions.All;
    static readonly string[] VCED = { "view", "create", "edit", "delete" };
    static readonly string[] VCE = { "view", "create", "edit" };
    static readonly string[] VCEA = { "view", "create", "edit", "approve" };
    static readonly string[] VCEAX = { "view", "create", "edit", "approve", "export" };
    static readonly string[] V = { "view" };
    static readonly string[] VX = { "view", "export" };
    static readonly string[] VE = { "view", "edit" };

    public static readonly MenuGroup[] Groups =
    {
        new("overview", "Genel Bakış", "Overview", "home"),
        new("patient", "Hasta Yönetimi", "Patient Management", "users"),
        new("appointment", "Randevular", "Appointments", "calendar"),
        new("clinical", "Klinik İşlemler", "Clinical", "stethoscope"),
        new("radiology", "Radyoloji ve PACS", "Radiology & PACS", "image"),
        new("lab", "Laboratuvar", "Laboratory", "flask"),
        new("operations", "Hastane Operasyonları", "Hospital Operations", "bed"),
        new("pharmacy", "Eczane ve Stok", "Pharmacy & Stock", "pill"),
        new("finance", "Finans ve Satın Alma", "Finance & Purchasing", "coins"),
        new("hr", "İnsan Kaynakları", "Human Resources", "badge"),
        new("it", "Bilgi Teknolojileri", "Information Technology", "monitor"),
        new("support", "Destek ve Teknik", "Support & Technical", "wrench"),
        new("admin", "İdari Birimler", "Administrative Units", "building"),
        new("web", "Web Sitesi Yönetimi", "Website Management", "globe"),
        new("reports", "Rapor Merkezi", "Report Center", "chart"),
        new("accounts", "Hesap ve Yetki", "Accounts & Access", "user"),
        new("system", "Sistem", "System", "gear"),
    };

    public static readonly ModuleDef[] Modules =
    {
        new("dashboard", "overview", "Genel Bakış", "Overview", "home", V),
        new("patients", "patient", "Hasta Listesi ve Kabul", "Patients & Registration", "users", VCEDAX, 3),
        new("clinicalrecord", "patient", "Klinik Dosya Erişimi", "Clinical Record Access", "file", V, 3),
        new("documents", "patient", "Hasta Belgeleri", "Patient Documents", "file", VCED, 3),
        new("appointments", "appointment", "Randevu ve Takvim", "Appointments & Calendar", "calendar", VCEDAX),
        new("queue", "appointment", "Sıramatik", "Queue", "list", VE),
        new("exams", "clinical", "Muayene", "Examinations", "stethoscope", VCEAX, 3),
        new("prescriptions", "clinical", "Reçete", "Prescriptions", "pill", VCED, 3),
        new("consultations", "clinical", "Konsültasyon", "Consultations", "chat", VCE, 3),
        new("nursing", "clinical", "Hemşirelik", "Nursing", "heart", VCE, 3),
        new("radiology", "radiology", "Radyoloji ve PACS", "Radiology & PACS", "image", VCEAX, 3),
        new("lab", "lab", "Laboratuvar (LIS)", "Laboratory (LIS)", "flask", VCEAX, 3),
        new("emergency", "operations", "Acil Servis", "Emergency", "alert", VCE, 3),
        new("inpatient", "operations", "Yatış ve Yatak", "Admissions & Beds", "bed", VCEA, 3),
        new("surgery", "operations", "Ameliyathane", "Operating Rooms", "scalpel", VCE, 3),
        new("units", "operations", "Özel Üniteler", "Special Units", "activity", VCEA, 3),
        new("pharmacy", "pharmacy", "Eczane", "Pharmacy", "pill", VCEAX),
        new("stock", "pharmacy", "Depo ve Stok", "Warehouse & Stock", "box", VCEAX),
        new("finance", "finance", "Finans ve Muhasebe", "Finance & Accounting", "coins", VCEDAX, 2),
        new("purchasing", "finance", "Satın Alma", "Purchasing", "cart", VCEAX),
        new("hr", "hr", "İnsan Kaynakları", "Human Resources", "badge", VCEDAX, 2),
        new("it", "it", "BT Envanter ve Zimmet", "IT Assets", "monitor", VCEDAX),
        new("tickets", "it", "Talep Yönetimi", "Service Desk", "ticket", VCEAX),
        new("biomed", "support", "Biyomedikal ve Teknik", "Biomedical & Technical", "wrench", VCEAX),
        new("legal", "admin", "Hukuk", "Legal", "scale", VCEDAX),
        new("security", "admin", "Güvenlik", "Security", "shield", VCE),
        new("cleaning", "admin", "Temizlik Hizmetleri", "Housekeeping", "sparkle", VCEA),
        new("cafeteria", "admin", "Yemekhane", "Cafeteria", "food", VCEA),
        new("quality", "admin", "Kalite Yönetimi", "Quality", "check", VCEA),
        new("complaints", "admin", "Hasta Hakları", "Patient Rights", "flag", VCEA),
        new("management", "admin", "Başhekimlik ve Genel Müdürlük", "Executive Office", "building", VCEA),
        new("web", "web", "Web Sitesi Yönetimi", "Website Management", "globe", VCEDAX),
        new("support", "web", "Canlı Sohbet ve Web Mesajları", "Live Chat & Web Messages", "chat", VE),
        new("reports", "reports", "Rapor Merkezi", "Report Center", "chart", VX, 2),
        new("accounts", "accounts", "Hesap ve Yetki Yönetimi", "Accounts & Access", "user", VCEDAX, 3),
        new("audit", "accounts", "İşlem Geçmişi", "Audit Trail", "history", VX, 2),
        new("system", "system", "Sistem ve Yedekleme", "System & Backup", "gear", VCEA, 3),
    };

    public static IEnumerable<string> AllPermissions() => Modules.SelectMany(m => m.Actions.Select(a => $"{m.Code}.{a}"));
    public static ModuleDef Module(string code) => Modules.FirstOrDefault(m => m.Code == code);

    static string[] P(params string[] items)
    {
        // "patients:view,create" veya "lab:*" sözdizimi
        var list = new List<string>();
        foreach (var item in items)
        {
            var parts = item.Split(':');
            var mod = Module(parts[0]) ?? throw new InvalidOperationException("Bilinmeyen modül " + parts[0]);
            var acts = parts.Length == 1 || parts[1] == "*" ? mod.Actions : parts[1].Split(',');
            foreach (var a in acts)
            {
                if (!mod.Actions.Contains(a)) throw new InvalidOperationException($"{mod.Code} modülünde {a} işlemi yok");
                list.Add($"{mod.Code}.{a}");
            }
        }
        return list.Distinct().ToArray();
    }

    static readonly string[] Base = { "dashboard:view", "tickets:view,create" };
    static string[] R(params string[] items) => P(Base.Concat(items).ToArray());
    static readonly string[] DoctorCore =
    {
        "patients:view", "clinicalrecord:view", "documents:view,create", "appointments:view,create,edit", "queue:view,edit",
        "exams:view,create,edit,approve", "prescriptions:view,create,delete", "consultations:*", "lab:view,create",
        "radiology:view,create", "inpatient:view,create", "nursing:view"
    };

    public static readonly RoleDef[] Roles =
    {
        new("SUPER_ADMIN", "Sistem Yöneticisi (Tam Yetki)", "System Administrator (Full Access)", "IT", "dashboard", 100, AllPermissions().ToArray(), IsSuperAdmin: true),
        new("IT_MANAGER", "BT Müdürü", "IT Manager", "IT", "it", 80, R("it:*", "tickets:*", "accounts:view,create,edit,delete,approve,export", "audit:view", "system:view,edit", "reports:view", "biomed:view")),
        new("IT_SPECIALIST", "BT Uzmanı", "IT Specialist", "IT", "it", 60, R("it:view,create,edit", "tickets:view,create,edit", "accounts:view,create,edit", "system:view")),
        new("IT_SUPPORT", "BT Destek", "IT Support", "IT", "tickets", 40, R("it:view", "tickets:view,create,edit")),
        new("CHIEF_PHYSICIAN", "Başhekim", "Chief Physician", "Executive", "dashboard", 70, R("patients:view", "clinicalrecord:view", "appointments:view", "exams:view", "lab:view", "radiology:view", "inpatient:view,approve", "emergency:view", "surgery:view", "units:view,approve", "management:*", "quality:view,approve", "complaints:view,approve", "reports:*", "purchasing:view,approve", "hr:view,approve")),
        new("GENERAL_MANAGER", "Genel Müdür", "General Manager", "Executive", "dashboard", 70, R("management:*", "reports:*", "finance:view,approve,export", "purchasing:view,approve", "hr:view,approve", "quality:view", "complaints:view", "legal:view,approve")),
        new("DOCTOR", "Hekim", "Physician", "Doctor", "exams", 30, R(DoctorCore)),
        new("ER_DOCTOR", "Acil Hekimi", "Emergency Physician", "Doctor", "emergency", 30, R(DoctorCore.Concat(new[] { "emergency:*", "patients:view,create" }).ToArray())),
        new("SURGEON", "Cerrah", "Surgeon", "Doctor", "surgery", 30, R(DoctorCore.Concat(new[] { "surgery:*" }).ToArray())),
        new("RADIOLOGIST", "Radyoloji Uzmanı", "Radiologist", "Doctor", "radiology", 35, R("patients:view", "clinicalrecord:view", "radiology:*")),
        new("RAD_TECH", "Radyoloji Teknisyeni", "Radiology Technician", "Technician", "radiology", 20, R("patients:view", "radiology:view,edit")),
        new("NURSE", "Hemşire", "Nurse", "Nurse", "nursing", 20, R("patients:view", "clinicalrecord:view", "nursing:*", "inpatient:view,edit", "emergency:view,edit", "units:view,edit", "queue:view", "appointments:view", "surgery:view")),
        new("HEAD_NURSE", "Sorumlu Hemşire", "Head Nurse", "Nurse", "nursing", 30, R("patients:view", "clinicalrecord:view", "nursing:*", "inpatient:*", "emergency:view,edit", "units:*", "queue:view", "appointments:view", "surgery:view,edit", "cleaning:view,create")),
        new("LAB_TECH", "Laboratuvar Teknisyeni", "Lab Technician", "Technician", "lab", 20, R("patients:view", "lab:view,edit")),
        new("LAB_SPECIALIST", "Laboratuvar Uzmanı", "Lab Specialist", "Doctor", "lab", 35, R("patients:view", "clinicalrecord:view", "lab:*")),
        new("PHARMACIST", "Eczacı", "Pharmacist", "Pharmacist", "pharmacy", 30, R("patients:view", "pharmacy:*", "stock:view,create,edit", "prescriptions:view")),
        new("DOCTOR_ASSISTANT", "Hekim Asistanı", "Physician Assistant (Administrative)", "Administrative", "queue", 15, R("patients:view", "clinicalrecord:view", "appointments:view", "queue:view,edit", "lab:view", "radiology:view")),
        new("REGISTRAR", "Hasta Kabul / Sekreter", "Patient Registration", "Administrative", "patients", 20, R("patients:view,create,edit,delete,export", "documents:view,create", "appointments:*", "queue:*", "finance:view,create")),
        new("ACCOUNTANT", "Muhasebe Uzmanı", "Accountant", "Administrative", "finance", 30, R("finance:view,create,edit,export", "purchasing:view", "reports:view")),
        new("FINANCE_MANAGER", "Finans Müdürü", "Finance Manager", "Administrative", "finance", 60, R("finance:*", "purchasing:view,approve", "reports:*", "stock:view")),
        new("PURCHASING", "Satın Alma Uzmanı", "Purchasing Specialist", "Administrative", "purchasing", 30, R("purchasing:view,create,edit,export", "stock:view", "legal:view")),
        new("WAREHOUSE", "Depo ve Lojistik Sorumlusu", "Warehouse & Logistics", "Support", "stock", 25, R("stock:*", "purchasing:view,edit", "pharmacy:view")),
        new("HR_SPECIALIST", "İK Uzmanı", "HR Specialist", "Administrative", "hr", 30, R("hr:view,create,edit,export", "accounts:view")),
        new("HR_MANAGER", "İK Müdürü", "HR Manager", "Administrative", "hr", 60, R("hr:*", "accounts:view", "reports:view")),
        new("BIOMED", "Biyomedikal Mühendisi", "Biomedical Engineer", "Technician", "biomed", 30, R("biomed:*", "tickets:view,create,edit")),
        new("TECH_SERVICES", "Teknik Hizmetler", "Technical Services", "Support", "tickets", 20, R("biomed:view,create,edit", "tickets:view,create,edit")),
        new("WEB_ADMIN", "Web Yöneticisi", "Web Administrator", "Administrative", "web", 40, R("web:*", "support:*")),
        new("COMMUNICATIONS", "Kurumsal İletişim", "Corporate Communications", "Administrative", "web", 30, R("web:view,create,edit,approve", "support:view")),
        new("SUPPORT_AGENT", "Hasta İletişim Temsilcisi", "Patient Support Agent", "Administrative", "support", 20, R("support:*", "web:view", "appointments:view")),
        new("AUDITOR", "Denetçi", "Auditor", "Administrative", "audit", 50, R("audit:*", "reports:view", "accounts:view")),
        new("QUALITY", "Kalite Yöneticisi", "Quality Manager", "Administrative", "quality", 40, R("quality:*", "complaints:view", "reports:view")),
        new("LEGAL", "Hukuk Müşaviri", "Legal Counsel", "Administrative", "legal", 40, R("legal:*")),
        new("SECURITY_OFFICER", "Güvenlik Amiri", "Security Supervisor", "Support", "security", 20, R("security:*")),
        new("CLEANING_SUPERVISOR", "Temizlik Sorumlusu", "Housekeeping Supervisor", "Support", "cleaning", 20, R("cleaning:*")),
        new("CAFETERIA_MANAGER", "Yemekhane Sorumlusu", "Cafeteria Manager", "Support", "cafeteria", 20, R("cafeteria:*")),
        new("PATIENT_RIGHTS", "Hasta Hakları Birimi", "Patient Rights Officer", "Administrative", "complaints", 30, R("complaints:*", "patients:view")),
        new("STAFF", "Personel", "Staff", "Support", "dashboard", 10, R()),
    };

    public static RoleDef Role(string code) => Roles.FirstOrDefault(r => r.Code == code);

    public sealed record GroupDef(string Name, string DescTr, string DescEn, string[] Permissions);
    public static readonly GroupDef[] SecurityGroups =
    {
        new("MEDORA-Doctors", "Hekimler: klinik kayıt ve hasta işlemleri", "Physicians: clinical records", P("exams:view", "patients:view")),
        new("MEDORA-Nurses", "Hemşireler: servis bakımı ve uygulamalar", "Nurses: ward care", P("nursing:view")),
        new("MEDORA-Radiology", "Radyoloji ekibi: PACS ve raporlar", "Radiology team: PACS", P("radiology:view")),
        new("MEDORA-Laboratory", "Laboratuvar ekibi", "Laboratory team", P("lab:view")),
        new("MEDORA-Pharmacy", "Eczane ekibi", "Pharmacy team", P("pharmacy:view", "stock:view")),
        new("MEDORA-Finance", "Finans ve muhasebe", "Finance & accounting", P("finance:view")),
        new("MEDORA-WebAdmins", "Web sitesi yönetimi", "Website administration", P("web:view")),
        new("MEDORA-HelpDesk", "BT yardım masası", "IT help desk", P("tickets:view", "tickets:edit")),
        new("MEDORA-Auditors", "Denetim ve raporlama (salt okuma)", "Audit & reporting (read-only)", P("audit:view", "reports:view")),
        new("MEDORA-Managers", "Birim yöneticileri: satın alma birim onayı", "Unit managers: purchase approvals", P("purchasing:view", "purchasing:approve", "hr:view")),
        new("MEDORA-Reports", "Rapor merkezi okuma ve dışa aktarma", "Report center view/export", P("reports:view", "reports:export")),
    };
}
