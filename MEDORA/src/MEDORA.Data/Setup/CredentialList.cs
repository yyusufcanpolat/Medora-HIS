using Dapper;
using MEDORA.Core.Security;
using System.Text;
using ClosedXML.Excel;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Setup;

/// <summary>
/// Kurulumu yapan kişi için düz metin hesap listesi: data\private\KULLANICILAR.txt (Not Defteri ile açılır).
/// En üstte Süper Yönetici, ardından rol sırasıyla personel hesapları (web sitesinde hasta hesabı yoktur). Dosya yalnız bu bilgisayarda, web kökü ve
/// Git dışındaki gizli klasörde durur (.gitignore: data/, private/); teslim ZIP'ine ve günlüklere girmez.
/// Tüm parolalar geçicidir; ilk girişte değiştirilmesi zorunludur. Veritabanında yalnız hash saklanır.
/// </summary>
public static class CredentialList
{
    public const string FileName = "KULLANICILAR.txt";

    public static string Write(MedoraConfig cfg, InstallResult install, SeedResult seed, string note = null, bool classroom = false)
    {
        var adminCreated = install?.SuperAdminCreated == true;
        var creds = seed?.Credentials ?? Array.Empty<SeedCredential>();
        if (!adminCreated && creds.Count == 0) return null; // yeni bilgi yok: var olan dosyaya dokunulmaz
        var dir = Path.Combine(cfg.ResolvedDataDirectory, "private");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName);
        // Yönetici bu kurulumda oluşturulmadıysa önceki dosyadaki yönetici parolası kaybolmasın: yeni adla yazılır
        if (!adminCreated && File.Exists(path)) File.Copy(path, Path.Combine(dir, $"KULLANICILAR_ONCEKI_{DateTime.Now:yyyyMMdd_HHmmssfff}.txt"));

        var sb = new StringBuilder();
        sb.AppendLine(classroom ? "MEDORA — SABİT EĞİTİM HESAPLARI" : "MEDORA — KULLANICI HESAPLARI VE GEÇİCİ PAROLALAR (GİZLİ)");
        sb.AppendLine("Bu dosya yalnız bu bilgisayardadır; GitHub'a yüklenmez, paylaşılmaz, teslim ZIP'ine konmaz.");
        sb.AppendLine(classroom ? "Yalnız yerel eğitim ve sunum veritabanı içindir. Gerçek hastane kullanımına uygun değildir." : "Tüm parolalar geçicidir; ilk girişte değiştirilmesi zorunludur. Değiştirdikten sonra bu dosyayı silebilirsiniz.");
        sb.AppendLine($"Oluşturma: {DateTime.Now:dd.MM.yyyy HH:mm}  |  Veritabanı: {cfg.Database}  |  Sunucu: {cfg.EffectiveServer}");
        if (note != null) sb.AppendLine(note);
        sb.AppendLine("Parolayı bilmiyorsanız veya giriş kabul edilmiyorsa: Araclar\\PAROLA_SIFIRLA.bat (yeni geçici parolalar üretir ve bu dosyayı yeniler).");
        sb.AppendLine();
        sb.AppendLine("==================== SÜPER YÖNETİCİ (tek tam yetkili hesap) ====================");
        sb.AppendLine("Ad Soyad       : Yusuf Can Polat");
        sb.AppendLine("Kullanıcı adı  : " + (install?.SuperAdminUsername ?? "yusuf.polat"));
        sb.AppendLine("E-posta        : yusuf.polat@medora.com.tr");
        sb.AppendLine((classroom ? "Eğitim parolası: " : "Geçici parola  : ") + (adminCreated ? install.SuperAdminTempPassword : "(bu kurulumda değiştirilmedi; önceki listede veya sizin belirlediğiniz parola geçerlidir)"));
        sb.AppendLine("Giriş          : Masaüstü uygulaması (BASLAT.bat). Web sitesinde personel girişi yoktur.");
        sb.AppendLine();
        var staff = OrderedStaff(cfg, creds);
        if (staff.Count > 0)
        {
            sb.AppendLine($"==================== PERSONEL ({staff.Count}) — masaüstü girişi: kullanıcı adı veya e-posta ====================");
            sb.AppendLine(Row("Rol", "Kullanıcı adı", classroom ? "Eğitim parolası" : "Geçici parola", "Ad Soyad", "Birim", "E-posta"));
            foreach (var c in staff) sb.AppendLine(Row(Catalog.Role(c.Role)?.NameTr ?? c.Role, c.Username, c.TempPassword, c.FullName, c.Unit, c.Email));
            sb.AppendLine();
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true)); // BOM: Not Defteri Türkçe karakterleri doğru gösterir
        return path;
    }

    /// <summary>Aynı listenin Excel kopyası (data\private\MEDORA_Kullanici_Listesi.xlsx). Süper Yönetici biliniyorsa en üstte yer alır.</summary>
    public static string WriteWorkbook(MedoraConfig cfg, IEnumerable<SeedCredential> creds, string adminUsername = null, string adminPassword = null, bool classroom = false)
    {
        var dir = Path.Combine(cfg.ResolvedDataDirectory, "private");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "MEDORA_Kullanici_Listesi.xlsx");
        if (adminPassword == null && File.Exists(path)) File.Copy(path,Path.Combine(dir,$"MEDORA_Kullanici_Listesi_ONCEKI_{DateTime.Now:yyyyMMdd_HHmmssfff}.xlsx"));
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Kullanıcılar");
        ws.Cell(1, 1).Value = classroom ? "Sabit eğitim hesapları — yalnız yerel eğitim veritabanı için." : "GİZLİ — Geçici giriş bilgileri. Bu dosya Git'e/GitHub'a yüklenmez, paylaşılmaz. İlk girişte parola değişimi zorunludur.";
        ws.Range(1, 1, 1, 7).Merge().Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.DarkRed;
        ws.Cell(2, 1).Value = $"Oluşturma: {DateTime.Now:dd.MM.yyyy HH:mm}  |  Veritabanı: {cfg.Database}  |  Giriş kabul edilmezse Araclar\\PAROLA_SIFIRLA.bat";
        ws.Range(2, 1, 2, 7).Merge();
        var headers = new[] { "Tür", "Ad Soyad", "Kullanıcı adı", "E-posta", "Rol", "Birim", classroom ? "Eğitim parolası" : "Geçici parola" };
        for (int i = 0; i < headers.Length; i++) { var c = ws.Cell(3, i + 1); c.Value = headers[i]; c.Style.Font.Bold = true; c.Style.Fill.BackgroundColor = XLColor.FromHtml("#0E1A2B"); c.Style.Font.FontColor = XLColor.White; }
        int r = 4;
        if (adminUsername != null || adminPassword != null)
        {
            ws.Cell(r, 1).Value = "Süper Yönetici"; ws.Cell(r, 2).Value = "Yusuf Can Polat"; ws.Cell(r, 3).Value = adminUsername ?? "yusuf.polat";
            ws.Cell(r, 4).Value = "yusuf.polat@medora.com.tr"; ws.Cell(r, 5).Value = "Sistem Yöneticisi"; ws.Cell(r, 6).Value = "ADM-BT"; ws.Cell(r, 7).Value = adminPassword ?? "(değişmedi)";
            ws.Row(r).Style.Font.Bold = true; r++;
        }
        foreach (var c in OrderedStaff(cfg, creds))
        {
            ws.Cell(r, 1).Value = c.Kind; ws.Cell(r, 2).Value = c.FullName; ws.Cell(r, 3).Value = c.Username; ws.Cell(r, 4).Value = c.Email;
            ws.Cell(r, 5).Value = Catalog.Role(c.Role)?.NameTr ?? c.Role; ws.Cell(r, 6).Value = c.Unit; ws.Cell(r, 7).Value = c.TempPassword; r++;
        }
        ws.Columns().AdjustToContents();
        ws.SheetView.FreezeRows(3);
        wb.SaveAs(path);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return path;
    }

    private static List<SeedCredential> OrderedStaff(MedoraConfig cfg, IEnumerable<SeedCredential> creds)
    {
        var passwords=creds.ToDictionary(c=>c.Username,c=>c.TempPassword,StringComparer.OrdinalIgnoreCase);
        var rows=new Db(cfg).Query<(int StaffId,string Username,string Email,string FullName,string Role,string Unit,int? DoctorId)>(@"SELECT s.Id StaffId,u.Username,u.Email,COALESCE(s.AcademicTitle+N' ',N'')+s.FirstName+N' '+s.LastName FullName,r.Code Role,o.NameTr Unit,da.DoctorId FROM dbo.Users u JOIN dbo.Staff s ON s.Id=u.StaffId JOIN dbo.Roles r ON r.Id=u.RoleId JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId LEFT JOIN dbo.DoctorAssistants da ON da.AssistantId=s.Id WHERE u.IsActive=1 AND u.IsSuperAdmin=0 ORDER BY o.NameTr, s.LastName,s.FirstName").ToList();
        var doctors=rows.Where(r=>r.Role is "DOCTOR" or "SURGEON" or "ER_DOCTOR" or "RADIOLOGIST" or "LAB_SPECIALIST").ToList();
        var paired=doctors.SelectMany(d=>new[]{d}.Concat(rows.Where(a=>a.DoctorId==d.StaffId))).ToList();
        var ids=paired.Select(r=>r.StaffId).ToHashSet();
        return paired.Concat(rows.Where(r=>!ids.Contains(r.StaffId))).Select(r=>new SeedCredential {Kind="Personel",Username=r.Username,Email=r.Email,FullName=r.FullName,Role=r.Role,Unit=r.Unit,TempPassword=passwords.GetValueOrDefault(r.Username)??"(değişmedi)"}).ToList();
    }

    private static string Row(string a, string b, string c, string d, string e, string f) =>
        $"{a,-22} {b,-34} {c,-22} {d,-34} {e,-14} {f}".TrimEnd();
}
