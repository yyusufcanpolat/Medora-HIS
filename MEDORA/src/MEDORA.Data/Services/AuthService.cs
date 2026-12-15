using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed class LoginResult
{
    public bool Success { get; set; }
    public string ErrorKey { get; set; }
    public object[] ErrorArgs { get; set; } = Array.Empty<object>();
    public UserContext Context { get; set; }
}

/// <summary>
/// Kimlik doğrulama: personel (kullanıcı adı veya kurum e-postası) ve hasta (kişisel e-posta) girişleri ayrıdır.
/// Hatalı denemeler sayılır, eşik aşılınca süreli kilit uygulanır; tüm sonuçlar denetim kaydına yazılır.
/// </summary>
public sealed class AuthService
{
    private readonly Db _db;
    private readonly AuditService _audit;
    public AuthService(Db db, AuditService audit) { _db = db; _audit = audit; }

    private sealed class UserRow
    {
        public int Id { get; set; }
        public string UserType { get; set; }
        public string Username { get; set; }
        public string Email { get; set; }
        public byte[] PasswordHash { get; set; }
        public byte[] PasswordSalt { get; set; }
        public int PasswordIterations { get; set; }
        public bool IsActive { get; set; }
        public bool IsSuperAdmin { get; set; }
        public bool MustChangePassword { get; set; }
        public int FailedLoginCount { get; set; }
        public DateTime? LockoutUntil { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public string RoleCode { get; set; }
    }

    public int LockoutThreshold => int.TryParse(Setting("policy.lockoutThreshold"), out var v) && v > 0 ? v : 5;
    public int LockoutMinutes => int.TryParse(Setting("policy.lockoutMinutes"), out var v) && v > 0 ? v : 15;
    public int SessionTimeoutMinutes => int.TryParse(Setting("policy.sessionTimeoutMinutes"), out var v) && v > 0 ? v : 30;
    private string Setting(string key) => _db.Scalar<string>("SELECT [Value] FROM dbo.Settings WHERE [Key]=@key", new { key });

    /// <param name="portal">"Staff": yalnız personel girişi vardır (web sitesinde hasta girişi yoktur).</param>
    public LoginResult Login(string login, string password, string portal, string client, string machine, string ip, string userAgent = null)
    {
        login = (login ?? "").Trim();
        if (login.Length == 0 || login.Length > 150 || string.IsNullOrEmpty(password) || password.Length > 128)
            return Fail(null, login, "err.login.invalid", client, machine, ip);

        var u = _db.One<UserRow>(@"SELECT u.Id,u.UserType,u.Username,u.Email,u.PasswordHash,u.PasswordSalt,u.PasswordIterations,u.IsActive,u.IsSuperAdmin,
u.MustChangePassword,u.FailedLoginCount,u.LockoutUntil,u.ExpiresAt,r.Code AS RoleCode
FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId
WHERE u.UserType=N'Staff' AND (u.Username=@login OR u.Email=@login)", new { login });

        if (u == null)
        {
            PasswordHasher.DummyVerify(password); // zamanlama ile kullanıcı keşfini zorlaştır
            return Fail(null, login, "err.login.invalid", client, machine, ip);
        }
        if (u.LockoutUntil.HasValue && u.LockoutUntil > DateTime.UtcNow)
        {
            PasswordHasher.DummyVerify(password);
            var mins = (int)Math.Ceiling((u.LockoutUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Fail(u.Id, login, "err.login.locked", client, machine, ip, mins);
        }
        var ok = PasswordHasher.Verify(password, u.PasswordHash, u.PasswordSalt, u.PasswordIterations);
        if (!ok)
        {
            var lockUntil = _db.Scalar<DateTime?>(@"UPDATE dbo.Users SET
 FailedLoginCount=CASE WHEN LockoutUntil>SYSUTCDATETIME() THEN FailedLoginCount WHEN FailedLoginCount+1>=@threshold THEN 0 ELSE FailedLoginCount+1 END,
 LockoutUntil=CASE WHEN LockoutUntil>SYSUTCDATETIME() THEN LockoutUntil WHEN FailedLoginCount+1>=@threshold THEN DATEADD(minute,@minutes,SYSUTCDATETIME()) ELSE NULL END
 OUTPUT INSERTED.LockoutUntil WHERE Id=@Id",new {threshold=LockoutThreshold,minutes=LockoutMinutes,u.Id});
            return lockUntil.HasValue
                ? Fail(u.Id, login, "err.login.locked", client, machine, ip, LockoutMinutes)
                : Fail(u.Id, login, "err.login.invalid", client, machine, ip);
        }
        // Parola doğru: portal / durum kontrolleri (parola doğru olmadan durum bilgisi açıklanmaz)
        if (portal != "Staff")
            return Fail(u.Id, login, "err.login.wrongPortal", client, machine, ip);
        if (!u.IsActive || (u.ExpiresAt.HasValue && u.ExpiresAt < DateTime.UtcNow))
            return Fail(u.Id, login, "err.login.inactive", client, machine, ip);
        if (u.UserType == "Staff" && _db.Scalar<string>("SELECT s.Status FROM dbo.Staff s JOIN dbo.Users u ON u.StaffId=s.Id WHERE u.Id=@Id", new { u.Id }) == "Left")
            return Fail(u.Id, login, "err.login.inactive", client, machine, ip);

        var sessionId = Guid.NewGuid();
        _db.Tx((c, tx) =>
        {
            c.Execute("UPDATE dbo.Users SET FailedLoginCount=0, LockoutUntil=NULL, LastLoginAt=SYSUTCDATETIME() WHERE Id=@Id", new { u.Id }, tx);
            c.Execute("INSERT dbo.Sessions(Id,UserId,Client,MachineName,IpAddress,UserAgent) VALUES(@sessionId,@Id,@client,@machine,@ip,@ua)",
                new { sessionId, u.Id, client, machine = Trunc(machine, 100), ip = Trunc(ip, 64), ua = Trunc(userAgent, 300) }, tx);
        });
        var ctx = LoadContext(u.Id, sessionId, client, machine, ip);
        _audit.Write(ctx, "Login", "User", u.Id, "Success", u.MustChangePassword ? "MustChangePassword" : null);
        return new LoginResult { Success = true, Context = ctx };
    }

    private LoginResult Fail(int? userId, string login, string key, string client, string machine, string ip, params object[] args)
    {
        _audit.Write(new UserContext { UserId = userId ?? 0, Username = Trunc(login, 150), Client = client, Machine = machine, Ip = ip }, "Login", "User", userId, key == "err.login.locked" ? "Denied" : "Failed", key);
        return new LoginResult { Success = false, ErrorKey = key, ErrorArgs = args };
    }

    private static string Trunc(string s, int n) => s == null ? null : s.Length > n ? s[..n] : s;

    /// <summary>Kullanıcının etkin yetkileri: rol + güvenlik grupları + süresi geçerli geçici yetkiler; kapalı modüller.</summary>
    public UserContext LoadContext(int userId, Guid sessionId, string client, string machine, string ip)
    {
        using var c = _db.Open();
        var row = c.QueryFirstOrDefault(@"SELECT u.Id,u.Username,u.Email,u.IsSuperAdmin,u.UserType,u.StaffId,u.PatientId,u.MustChangePassword,u.Language,u.Theme,u.QuickAccess,
r.Code RoleCode, r.NameTr RoleTr, r.NameEn RoleEn, r.CeilingLevel,
COALESCE(s.FirstName + N' ' + s.LastName, p.FirstName + N' ' + p.LastName) DisplayName, s.StaffType, s.OrgUnitId, s.SpecialtyId, s.AcademicTitle, org.Code OrgUnitCode, sp.Code SpecialtyCode
FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId
LEFT JOIN dbo.Staff s ON s.Id=u.StaffId LEFT JOIN dbo.OrgUnits org ON org.Id=s.OrgUnitId LEFT JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId LEFT JOIN dbo.Patients p ON p.Id=u.PatientId WHERE u.Id=@userId", new { userId });
        if (row == null) throw new NotFoundException();
        var perms = c.Query<string>(@"SELECT rp.PermissionCode FROM dbo.RolePermissions rp JOIN dbo.Users u ON u.RoleId=rp.RoleId WHERE u.Id=@userId
UNION SELECT gp.PermissionCode FROM dbo.GroupPermissions gp JOIN dbo.GroupMembers gm ON gm.GroupId=gp.GroupId JOIN dbo.SecurityGroups g ON g.Id=gp.GroupId AND g.IsActive=1 WHERE gm.UserId=@userId
UNION SELECT tg.PermissionCode FROM dbo.TemporaryGrants tg WHERE tg.UserId=@userId AND tg.RevokedAt IS NULL AND tg.StartsAt<=SYSUTCDATETIME() AND tg.EndsAt>SYSUTCDATETIME()", new { userId });
        var effective = new HashSet<string>(perms, StringComparer.Ordinal);
        string unitCode = row.OrgUnitCode; string specCode=row.SpecialtyCode; string roleCode=row.RoleCode;
        if(roleCode is "NURSE" or "HEAD_NURSE") {
            if(unitCode!="SVC-ACIL") effective.RemoveWhere(p=>p.StartsWith("emergency."));
            if(unitCode!="SVC-AMEL") effective.RemoveWhere(p=>p.StartsWith("surgery."));
        }
        if(UnitsService.HasAssignedUnit(unitCode,specCode,roleCode)) {effective.Add("units.view");if(roleCode!="PHARMACIST")effective.Add("units.edit"); if(roleCode is "DOCTOR" or "SURGEON" or "HEAD_NURSE")effective.Add("units.create"); if(roleCode is "HEAD_NURSE" or "LAB_SPECIALIST")effective.Add("units.approve");}
        else if(roleCode!="CHIEF_PHYSICIAN" && !(bool)row.IsSuperAdmin) effective.RemoveWhere(p=>p.StartsWith("units."));
        foreach (var o in c.Query<(string Code, bool Allowed)>("SELECT PermissionCode,Allowed FROM dbo.UserPermissionOverrides WHERE UserId=@userId", new { userId }))
        { if (o.Allowed) effective.Add(o.Code); else effective.Remove(o.Code); }
        // Asistan, tıbbi karar/onay yetkisi almaz. Bağlantı yoksa tüm hasta kapsamı kapalıdır.
        int? assistantDoctorId = null;
        if (roleCode == "DOCTOR_ASSISTANT")
        {
            assistantDoctorId = c.ExecuteScalar<int?>(@"SELECT da.DoctorId FROM dbo.DoctorAssistants da JOIN dbo.Staff d ON d.Id=da.DoctorId JOIN dbo.Staff a ON a.Id=da.AssistantId WHERE da.AssistantId=@staff AND d.Status IN (N'Active',N'OnLeave') AND d.OrgUnitId=a.OrgUnitId", new { staff = (int?)row.StaffId });
            effective.IntersectWith(Catalog.Role("DOCTOR_ASSISTANT").Permissions);
        }
        // A module without view cannot be reached through an action or a shortcut.
        effective.RemoveWhere(p => !p.EndsWith(".view") && !effective.Contains(p.Split('.')[0]+".view"));
        var disabled = c.Query<string>("SELECT Code FROM dbo.Modules WHERE IsEnabled=0");
        string lang = row.Language;
        return new UserContext
        {
            UserId = row.Id, Username = row.Username ?? row.Email, Email = row.Email,
            DisplayName = string.IsNullOrEmpty((string)row.AcademicTitle) ? row.DisplayName : row.AcademicTitle + " " + row.DisplayName,
            RoleCode = row.RoleCode, RoleName = lang == "en" ? row.RoleEn : row.RoleTr,
            IsSuperAdmin = row.IsSuperAdmin, IsPatient = row.UserType == "Patient",
            StaffId = row.StaffId, AssistantDoctorId = assistantDoctorId, PatientId = row.PatientId, StaffType = row.StaffType, OrgUnitId = row.OrgUnitId, SpecialtyId = row.SpecialtyId, OrgUnitCode=unitCode, SpecialtyCode=specCode,
            Ceiling = row.IsSuperAdmin ? 1000 : row.CeilingLevel,
            SessionId = sessionId, Client = client, Machine = machine, Ip = ip,
            Language = lang, Theme = row.Theme, QuickAccess = row.QuickAccess, MustChangePassword = row.MustChangePassword,
            Permissions = effective,
            DisabledModules = new HashSet<string>(disabled, StringComparer.Ordinal),
        };
    }

    /// <summary>Oturum hâlâ geçerli mi? (çıkış, hesap kapatma, zaman aşımı). Geçerliyse son görülme güncellenir.</summary>
    public bool Touch(UserContext ctx)
    {
        if (ctx == null || ctx.SessionId == Guid.Empty) return false;
        var timeout = SessionTimeoutMinutes;
        var n = _db.Exec(@"UPDATE s SET LastSeenAt=SYSUTCDATETIME() FROM dbo.Sessions s JOIN dbo.Users u ON u.Id=s.UserId
WHERE s.Id=@SessionId AND s.EndedAt IS NULL AND u.IsActive=1 AND (u.ExpiresAt IS NULL OR u.ExpiresAt>SYSUTCDATETIME()) AND DATEDIFF(minute, s.LastSeenAt, SYSUTCDATETIME()) < @timeout", new { ctx.SessionId, timeout });
        if (n == 0)
        {
            _db.Exec("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(), EndReason=N'Timeout' WHERE Id=@SessionId AND EndedAt IS NULL", new { ctx.SessionId });
            return false;
        }
        return true;
    }

    /// <summary>Oturum hâlâ geçerli mi? Salt okunur kontrol: uzun süreli canlı bağlantılar oturumu kendiliğinden uzatmaz.</summary>
    public bool SessionActive(UserContext ctx)
    {
        if (ctx == null || ctx.SessionId == Guid.Empty) return false;
        var timeout = SessionTimeoutMinutes;
        return _db.Scalar<int>(@"SELECT COUNT(*) FROM dbo.Sessions s JOIN dbo.Users u ON u.Id=s.UserId
WHERE s.Id=@SessionId AND s.EndedAt IS NULL AND u.IsActive=1 AND (u.ExpiresAt IS NULL OR u.ExpiresAt>SYSUTCDATETIME()) AND DATEDIFF(minute, s.LastSeenAt, SYSUTCDATETIME()) < @timeout", new { ctx.SessionId, timeout }) == 1;
    }

    public void Logout(UserContext ctx)
    {
        if (ctx == null) return;
        _db.Exec("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(), EndReason=N'Logout' WHERE Id=@SessionId AND EndedAt IS NULL", new { ctx.SessionId });
        _audit.Write(ctx, "Logout", "User", ctx.UserId);
    }

    /// <summary>Parola değişimi: mevcut parola doğrulanır, politika ve son N parola kontrol edilir.</summary>
    public void ChangePassword(UserContext ctx, string current, string newPassword)
    {
        var u = _db.One<UserRow>("SELECT Id,Username,Email,PasswordHash,PasswordSalt,PasswordIterations FROM dbo.Users WHERE Id=@UserId", new { ctx.UserId }) ?? throw new NotFoundException();
        if (!PasswordHasher.Verify(current ?? "", u.PasswordHash, u.PasswordSalt, u.PasswordIterations))
        {
            _audit.Write(ctx, "ChangePassword", "User", ctx.UserId, "Failed", "current");
            throw new MedoraException("err.password.current");
        }
        SetPasswordInternal(ctx, ctx.UserId, newPassword, u.Username, u.Email, mustChange: false, action: "ChangePassword");
        ctx.MustChangePassword = false;
    }

    internal void SetPasswordInternal(UserContext actor, int userId, string newPassword, string username, string email, bool mustChange, string action)
    {
        var errors = PasswordPolicy.Validate(newPassword, username, email);
        if (errors.Count > 0) throw new MedoraException(errors[0]);
        var historyCount = int.TryParse(Setting("policy.passwordHistory"), out var hc) ? hc : 5;
        var history = _db.Query<(byte[] h, byte[] s, int i)>(@"SELECT TOP (@historyCount) PasswordHash,PasswordSalt,PasswordIterations FROM (
SELECT PasswordHash,PasswordSalt,PasswordIterations,SYSUTCDATETIME() ChangedAt FROM dbo.Users WHERE Id=@userId
UNION ALL SELECT PasswordHash,PasswordSalt,PasswordIterations,ChangedAt FROM dbo.PasswordHistory WHERE UserId=@userId) x ORDER BY ChangedAt DESC", new { userId, historyCount });
        if (history.Any(h => PasswordHasher.Verify(newPassword, h.h, h.s, h.i))) throw new MedoraException("err.password.reuse");
        var hash = PasswordHasher.Hash(newPassword);
        _db.Tx((c, tx) =>
        {
            c.Execute("INSERT dbo.PasswordHistory(UserId,PasswordHash,PasswordSalt,PasswordIterations) SELECT Id,PasswordHash,PasswordSalt,PasswordIterations FROM dbo.Users WHERE Id=@userId", new { userId }, tx);
            c.Execute(@"UPDATE dbo.Users SET PasswordHash=@Hash,PasswordSalt=@Salt,PasswordIterations=@Iterations,PasswordChangedAt=SYSUTCDATETIME(),
MustChangePassword=@mustChange, FailedLoginCount=0, LockoutUntil=NULL WHERE Id=@userId", new { hash.Hash, hash.Salt, hash.Iterations, mustChange, userId }, tx);
            _audit.Write(actor, action, "User", userId, "Success", null, c, tx);
        });
    }

    /// <summary>
    /// Hesap kurtarma (yerel): yetkili yönetici tek kullanımlık, süreli kod üretir; kod yalnız hash olarak saklanır.
    /// Kullanıcı kodu ve yeni parolayı girer. Kod tekrar kullanılamaz; 5 hatalı denemede geçersizleşir.
    /// </summary>
    public string IssueRecoveryCode(UserContext admin, int userId)
    {
        if (!admin.Has("accounts.edit")) { _audit.Write(admin, "Denied:accounts.edit", "User", userId, "Denied"); throw new ForbiddenException("accounts.edit"); }
        var target = _db.One<(bool IsSuperAdmin, string UserType)>("SELECT IsSuperAdmin,UserType FROM dbo.Users WHERE Id=@userId", new { userId });
        if (target == default) throw new NotFoundException();
        if (target.IsSuperAdmin && !admin.IsSuperAdmin) { _audit.Write(admin, "Denied:recovery-superadmin", "User", userId, "Denied"); throw new MedoraException("err.superAdmin.protect"); }
        if (userId == admin.UserId) throw new MedoraException("err.selfElevation");
        var code = PasswordGenerator.RecoveryCode();
        var minutes = int.TryParse(Setting("policy.recoveryCodeMinutes"), out var m) ? m : 30;
        _db.Tx((c, tx) =>
        {
            c.Execute("UPDATE dbo.RecoveryCodes SET UsedAt=SYSUTCDATETIME() WHERE UserId=@userId AND UsedAt IS NULL", new { userId }, tx);
            c.Execute("INSERT dbo.RecoveryCodes(UserId,CodeHash,ExpiresAt,IssuedBy) VALUES(@userId,@h,DATEADD(minute,@minutes,SYSUTCDATETIME()),@by)",
                new { userId, h = PasswordHasher.Sha256(code.Replace("-", "")), minutes, by = admin.UserId }, tx);
            _audit.Write(admin, "IssueRecoveryCode", "User", userId, "Success", $"{minutes} dk", c, tx);
        });
        return code;
    }

    public void RecoverWithCode(string login, string code, string newPassword, string client, string ip)
    {
        login = (login ?? "").Trim();
        var u = _db.One<UserRow>("SELECT Id,Username,Email FROM dbo.Users WHERE Username=@login OR Email=@login", new { login });
        var actor = new UserContext { UserId = u?.Id ?? 0, Username = login, Client = client, Ip = ip };
        if (u == null) { _audit.Write(actor, "Recover", "User", null, "Failed"); throw new MedoraException("err.recovery.invalid"); }
        var normalized = (code ?? "").Replace("-", "").Trim().ToUpperInvariant();
        var rc = _db.One<(int Id, byte[] CodeHash, DateTime ExpiresAt, int FailedAttempts)>(
            "SELECT TOP 1 Id,CodeHash,ExpiresAt,FailedAttempts FROM dbo.RecoveryCodes WHERE UserId=@Id AND UsedAt IS NULL ORDER BY CreatedAt DESC", new { u.Id });
        if (rc == default || rc.ExpiresAt < DateTime.UtcNow || rc.FailedAttempts >= 5 ||
            !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(rc.CodeHash, PasswordHasher.Sha256(normalized)))
        {
            if (rc != default) _db.Exec("UPDATE dbo.RecoveryCodes SET FailedAttempts=FailedAttempts+1 WHERE Id=@Id", new { rc.Id });
            _audit.Write(actor, "Recover", "User", u.Id, "Failed");
            throw new MedoraException("err.recovery.invalid");
        }
        // Önce parola politikası doğrulansın; kod ancak başarılı değişimde tüketilir
        SetPasswordInternal(actor, u.Id, newPassword, u.Username, u.Email, mustChange: false, action: "RecoverPassword");
        _db.Exec("UPDATE dbo.RecoveryCodes SET UsedAt=SYSUTCDATETIME() WHERE Id=@Id AND UsedAt IS NULL", new { rc.Id });
        _db.Exec("UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(), EndReason=N'PasswordRecovered' WHERE UserId=@Id AND EndedAt IS NULL", new { u.Id });
    }

    public void SavePreferences(UserContext ctx, string language = null, string theme = null, string quickAccess = null)
    {
        if (language != null && language is not ("tr" or "en")) throw new ValidationException();
        if (theme != null && theme is not ("light" or "dark")) throw new ValidationException();
        if (quickAccess != null)
        {
            // Yalnız erişebildiği modüller kaydedilir
            var allowed = quickAccess.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(m => Catalog.Module(m) != null && ctx.CanUseModule(m)).Distinct().Take(12);
            quickAccess = string.Join(",", allowed);
        }
        _db.Exec("UPDATE dbo.Users SET Language=COALESCE(@language,Language), Theme=COALESCE(@theme,Theme), QuickAccess=COALESCE(@quickAccess,QuickAccess) WHERE Id=@UserId",
            new { language, theme, quickAccess, ctx.UserId });
        if (language != null) ctx.Language = language;
        if (theme != null) ctx.Theme = theme;
        if (quickAccess != null) ctx.QuickAccess = quickAccess;
    }
}
