using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Setup;

/// <summary>
/// Yerel kurulum kurtarması: hesapların parolalarını yeni geçici parolalarla değiştirir, kilitleri açar,
/// ilk girişte parola değişimini zorunlu kılar ve gizli hesap listelerini (KULLANICILAR.txt + Excel) veritabanıyla
/// birebir aynı olacak şekilde yeniden yazar. Eski listeler private\eski\ klasörüne taşınır.
/// Yalnız SQL Server'a kurulum yetkisiyle bağlanabilen (bu bilgisayardaki) kişi çalıştırabilir; denetim günlüğüne yazılır.
/// </summary>
public static class PasswordReset
{
    public sealed class Result
    {
        public string AdminUsername { get; set; } = "yusuf.polat";
        public string AdminPassword { get; set; }
        public int StaffReset { get; set; }
        public string TextFile { get; set; }
        public string Workbook { get; set; }
    }

    public static Result Run(MedoraConfig cfg, bool allStaff, Action<string> log = null)
    {
        log ??= _ => { };
        var db = new Db(cfg);
        var adminPwd = DatabaseInstaller.EnsureSuperAdmin(db); // hesap yoksa oluşturulur
        var rows = db.Tx((c, tx) => c.Query<(int Id, string Username, string Email, bool IsSuperAdmin, string Role, string Unit, string First, string Last)>(@"
SELECT u.Id, u.Username, u.Email, u.IsSuperAdmin, r.Code, o.Code, s.FirstName, s.LastName
FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId LEFT JOIN dbo.Staff s ON s.Id=u.StaffId LEFT JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId
WHERE u.UserType=N'Staff' AND u.IsActive=1 AND (u.IsSuperAdmin=1 OR @allStaff=1)
ORDER BY u.IsSuperAdmin DESC, r.Code, u.Username", new { allStaff }, tx).ToList());

        log($"{rows.Count} hesabın parolası yenileniyor (PBKDF2, {PasswordHasher.DefaultIterations:N0} tur, paralel)...");
        var pwds = rows.Select(r => r.IsSuperAdmin && adminPwd != null ? adminPwd : PasswordGenerator.Temporary(14)).ToArray();
        var hashes = new PasswordHasher.HashResult[rows.Count];
        Parallel.For(0, rows.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i => hashes[i] = PasswordHasher.Hash(pwds[i]));

        db.Tx((c, tx) =>
        {
            for (int i = 0; i < rows.Count; i++)
                c.Execute(@"UPDATE dbo.Users SET PasswordHash=@Hash, PasswordSalt=@Salt, PasswordIterations=@Iterations, PasswordChangedAt=SYSUTCDATETIME(),
 MustChangePassword=1, FailedLoginCount=0, LockoutUntil=NULL WHERE Id=@id", new { hashes[i].Hash, hashes[i].Salt, hashes[i].Iterations, id = rows[i].Id }, tx);
            c.Execute("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(), EndReason=N'PasswordReset' WHERE EndedAt IS NULL AND UserId IN @ids", new { ids = rows.Select(r => r.Id).ToArray() }, tx);
            var admin = rows.First(r => r.IsSuperAdmin);
            c.Execute(@"INSERT dbo.AuditLog(At,UserId,Username,RoleCode,Action,EntityType,Result,Detail,Client,MachineName,IpAddress)
VALUES(SYSUTCDATETIME(),@id,@Username,N'SUPER_ADMIN',N'PasswordReset',N'User',N'Success',@detail,N'Setup',@machine,N'127.0.0.1')",
                new { id = admin.Id, admin.Username, detail = $"Kurulum aracıyla parola sıfırlama: {rows.Count} hesap", machine = Environment.MachineName }, tx);
        });

        var res = new Result();
        var creds = new List<SeedCredential>();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.IsSuperAdmin) { res.AdminUsername = r.Username; res.AdminPassword = pwds[i]; continue; }
            creds.Add(new SeedCredential { Kind = "Personel", FullName = $"{r.First} {r.Last}".Trim(), Username = r.Username, Email = r.Email, Role = r.Role, Unit = r.Unit, TempPassword = pwds[i] });
        }
        res.StaffReset = creds.Count;

        ArchiveOldLists(cfg);
        res.TextFile = CredentialList.Write(cfg, new InstallResult { SuperAdminCreated = true, SuperAdminUsername = res.AdminUsername, SuperAdminTempPassword = res.AdminPassword },
            new SeedResult { Credentials = creds }, allStaff ? null : "Yalnız Süper Yönetici parolası sıfırlandı; diğer personelin parolaları değişmedi.");
        res.Workbook = CredentialList.WriteWorkbook(cfg, creds, res.AdminUsername, res.AdminPassword);
        log("Parolalar yenilendi; hesap listesi veritabanıyla eşleşiyor.");
        return res;
    }

    /// <summary>Önceki (artık geçersiz olabilecek) listeleri private\eski\ altına taşır; silmez.</summary>
    public static void ArchiveOldLists(MedoraConfig cfg)
    {
        var dir = Path.Combine(cfg.ResolvedDataDirectory, "private");
        if (!Directory.Exists(dir)) return;
        var old = Directory.GetFiles(dir, "KULLANICILAR*.txt").Concat(Directory.GetFiles(dir, "MEDORA_Kullanici_Listesi*.xlsx")).ToList();
        if (old.Count == 0) return;
        var arch = Path.Combine(dir, "eski", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        Directory.CreateDirectory(arch);
        foreach (var f in old) File.Move(f, Path.Combine(arch, Path.GetFileName(f)));
    }
}
