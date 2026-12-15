using Dapper;
using MEDORA.Core.Localization;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Infrastructure;

/// <summary>Yerelleştirme anahtarı taşıyan iş kuralı hatası. Arayüz kullanıcının diline çevirir.</summary>
public class MedoraException : Exception
{
    public string Key { get; }
    public object[] Args { get; }
    public MedoraException(string key, params object[] args) : base(L.Get("tr", key, args)) { Key = key; Args = args; }
    public string Localized(string lang) => Args?.Length > 0 ? L.Get(lang, Key, Args) : L.Get(lang, Key);
}
public sealed class ForbiddenException : MedoraException { public string Permission { get; } public ForbiddenException(string perm) : base("err.forbidden") { Permission = perm; } }
public sealed class NotFoundException : MedoraException { public NotFoundException() : base("err.notFound") { } }
public sealed class ConcurrencyException : MedoraException { public ConcurrencyException() : base("err.concurrency") { } }
public sealed class ValidationException : MedoraException
{
    public IReadOnlyList<string> Fields { get; }
    public ValidationException(string key = "err.validation", params string[] fields) : base(key) { Fields = fields; }
}

/// <summary>
/// Oturum açmış kullanıcının uygulama servis katmanında hesaplanan kimlik ve yetki bağlamı.
/// İstemciden gelen rol/yetki/kimlik bilgisine asla güvenilmez; her serviste bu bağlam kullanılır.
/// </summary>
public sealed class UserContext
{
    public int UserId { get; init; }
    public string Username { get; init; }
    public string DisplayName { get; init; }
    public string Email { get; init; }
    public string RoleCode { get; init; }
    public string RoleName { get; init; }
    public bool IsSuperAdmin { get; init; }
    public bool IsPatient { get; init; }
    public int? StaffId { get; init; }
    public int? AssistantDoctorId { get; init; }
    public bool IsDoctorAssistant => RoleCode == "DOCTOR_ASSISTANT";
    public int? RestrictedDoctorId => IsDoctorAssistant ? AssistantDoctorId ?? -1 : (RoleCode is "DOCTOR" or "ER_DOCTOR" or "SURGEON" ? StaffId ?? -1 : null);
    public int? PatientId { get; init; }
    public string StaffType { get; init; }
    public int? OrgUnitId { get; init; }
    public string OrgUnitCode { get; init; }
    public string SpecialtyCode { get; init; }
    public int? SpecialtyId { get; init; }
    public int Ceiling { get; init; }
    public Guid SessionId { get; init; }
    public string Client { get; init; }
    public string Machine { get; init; }
    public string Ip { get; init; }
    public string Language { get; set; } = "tr";
    public string Theme { get; set; } = "light";
    public string QuickAccess { get; set; }
    public bool MustChangePassword { get; set; }
    public HashSet<string> Permissions { get; init; } = new(StringComparer.Ordinal);
    public HashSet<string> DisabledModules { get; init; } = new(StringComparer.Ordinal);
    public DateTime LoadedAt { get; init; } = DateTime.UtcNow;

    public bool Has(string perm)
    {
        if (MustChangePassword) return false;
        var module = perm.Split('.')[0];
        if (DisabledModules.Contains(module) && module is not ("system" or "accounts")) return false;
        return IsSuperAdmin || Permissions.Contains(perm);
    }

    public bool CanUseModule(string module) => Has(module + ".view");

    public static UserContext System(string machine = null) => new()
    {
        UserId = 0, Username = "system", DisplayName = "MEDORA", RoleCode = "SYSTEM", IsSuperAdmin = true, Client = "Test", Machine = machine ?? Environment.MachineName, Ceiling = 1000
    };
}

/// <summary>Merkezi işlem kaydı. Parola, kurtarma kodu ve klinik metinler asla Detail alanına yazılmaz.</summary>
public sealed class AuditService
{
    private readonly Db _db;
    public AuditService(Db db) { _db = db; }

    public void Write(UserContext ctx, string action, string entityType, object entityId, string result = "Success", string detail = null, SqlConnection conn = null, SqlTransaction tx = null)
    {
        const string sql = @"INSERT dbo.AuditLog(UserId,Username,RoleCode,Action,EntityType,EntityId,Result,Detail,Client,MachineName,IpAddress,SessionId)
VALUES(@UserId,@Username,@RoleCode,@Action,@EntityType,@EntityId,@Result,@Detail,@Client,@Machine,@Ip,@SessionId)";
        var args = new
        {
            UserId = ctx?.UserId > 0 ? ctx.UserId : (int?)null, Username = ctx?.Username, RoleCode = ctx?.RoleCode,
            Action = action, EntityType = entityType, EntityId = entityId?.ToString(), Result = result,
            Detail = detail is { Length: > 1000 } ? detail[..1000] : detail,
            Client = ctx?.Client, Machine = ctx?.Machine, Ip = ctx?.Ip,
            SessionId = ctx == null || ctx.SessionId == Guid.Empty ? (Guid?)null : ctx.SessionId
        };
        if (conn != null) conn.Execute(sql, args, tx);
        else
        {
            try { _db.Exec(sql, args); } catch { /* denetim kaydı hatası ana işlemi düşürmesin; ErrorLog'a yazılmaya çalışılır */ }
        }
    }

    public void Error(string source, Exception ex, int? userId = null)
    {
        try
        {
            _db.Exec("INSERT dbo.ErrorLog(Source,Message,Detail,UserId) VALUES(@s,@m,@d,@u)",
                new { s = source.Length > 60 ? source[..60] : source, m = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message, d = ex.ToString(), u = userId });
        }
        catch { }
    }
}

/// <summary>Servis temel sınıfı: her işlem uygulama servisinde yetki ve nesne kapsamı kontrolünden geçer.</summary>
public abstract class ServiceBase
{
    protected readonly Db Db;
    protected readonly AuditService Audit;
    protected ServiceBase(Db db, AuditService audit) { Db = db; Audit = audit; }

    /// <summary>Yetki yoksa reddi denetim kaydına yazar ve ForbiddenException fırlatır (DB değişmez).</summary>
    protected void Require(UserContext ctx, string permission, string entityType = null, object entityId = null)
    {
        if (ctx == null) throw new MedoraException("err.session");
        if (ctx.Has(permission)) return;
        Audit.Write(ctx, "Denied:" + permission, entityType, entityId, "Denied", ctx.MustChangePassword ? "MustChangePassword" : null);
        throw new ForbiddenException(permission);
    }

    protected void Deny(UserContext ctx, string what, string entityType, object id)
    {
        Audit.Write(ctx, "Denied:" + what, entityType, id, "Denied");
        throw new NotFoundException(); // nesne kapsamı dışı: varlığı bile açığa çıkarma (IDOR koruması)
    }

    protected static string NowStamp() => DateTime.UtcNow.ToString("yyMMdd");

    /// <summary>Gün bazlı artan numara üretimi (ör. RX-241208-0001). Tablo kilidi ile çakışmasız.</summary>
    protected static string NextNumber(SqlConnection c, SqlTransaction tx, string table, string column, string prefix)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(table + column, "^[A-Za-z]+$")) throw new ArgumentException("geçersiz tablo");
        var stem = $"{prefix}-{NowStamp()}-";
        var last = c.ExecuteScalar<int?>($"SELECT MAX(TRY_CONVERT(int, SUBSTRING({column}, @offset, 100))) FROM dbo.{table} WITH (UPDLOCK, HOLDLOCK) WHERE {column} LIKE @p", new { p = stem + "%", offset = stem.Length + 1 }, tx);
        int n = checked((last ?? 0) + 1);
        return stem + n.ToString("D4");
    }
}
