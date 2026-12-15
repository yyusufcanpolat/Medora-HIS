using System.Data;
using System.Security.Cryptography;
using Dapper;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

/// <summary>
/// Web sitesi canlı sohbeti (girişsiz). Ziyaretçi ad, telefon (isteğe bağlı) ve konu yazarak sohbet başlatır;
/// tarayıcıya yalnızca rastgele bir sohbet anahtarı verilir, veritabanında anahtarın SHA-256 özeti tutulur.
/// Ziyaretçi yalnız kendi anahtarıyla eşleşen sohbeti görür. Personel (support.view) tüm sohbetleri görür, üstlenir ve yanıtlar.
/// Web tarafında yeni mesajlar WebSocket ile anlık iletilir (merkezi değişiklik imzası); bağlanamayan tarayıcı kısa aralıklı yoklamaya düşer.
/// </summary>
public sealed class SupportService : ServiceBase
{
    public SupportService(Db db, AuditService audit) : base(db, audit) { }

    public const int PollIntervalSeconds = 4;
    /// <summary>Kapanmamış ve 12 saattir mesaj almamış sohbetler bakım işinde kapatılır.</summary>
    public const int IdleCloseHours = 12;

    public sealed record VisitorChat(int Id, string Token);

    /// <summary>Canlı bağlantı için değişiklik imzası: son mesaj kimliği + sohbet durumlarının sağlama toplamı.</summary>
    public string ChangeToken() => Db.Scalar<string>(@"SELECT CONCAT((SELECT ISNULL(MAX(Id),0) FROM dbo.WebChatMessages), N'|',
 (SELECT ISNULL(CHECKSUM_AGG(CHECKSUM(Id, Status, AssignedUserId)),0) FROM dbo.WebChats))");

    private static byte[] Hash(string token) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token ?? ""));

    // ---------------- Ziyaretçi ----------------

    public VisitorChat Start(string name, string phone, string topic, string firstMessage, string ip)
    {
        name = string.Join(' ', (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var tel = string.IsNullOrWhiteSpace(phone) ? null : WebRequestService.NormalizePhone(phone);
        if (name.Length is < 2 or > 100 || (!string.IsNullOrWhiteSpace(phone) && tel == null) || string.IsNullOrWhiteSpace(topic) || topic.Length > 150
            || string.IsNullOrWhiteSpace(firstMessage) || firstMessage.Length > 2000)
            throw new ValidationException("err.validation", "Name", "Phone", "Topic", "Text");
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.WebChats WHERE IpAddress=@ip AND CreatedAt > DATEADD(minute,-10,SYSUTCDATETIME())", new { ip }) >= 3) throw new MedoraException("err.tooMany");
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var id = Db.Tx((c, tx) =>
        {
            var chatId = c.ExecuteScalar<int>("INSERT dbo.WebChats(VisitorName,VisitorPhone,Topic,TokenHash,IpAddress) OUTPUT INSERTED.Id VALUES(@name,@tel,@topic,@h,@ip)",
                new { name, tel, topic = topic.Trim(), h = Hash(token), ip }, tx);
            c.Execute("INSERT dbo.WebChatMessages(ChatId,SenderKind,Text) VALUES(@chatId,N'Visitor',@t)", new { chatId, t = firstMessage.Trim() }, tx);
            WebRequestService.NotifyPermission(c, tx, "support.edit", "Support", "Yeni canlı sohbet", "New live chat", $"{name} · {topic.Trim()}", $"{name} · {topic.Trim()}", "WebChat", chatId);
            return chatId;
        });
        return new VisitorChat(id, token);
    }

    private (string Status, int? Assigned) VisitorAccess(int chatId, string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length != 64) throw new NotFoundException();
        var c = Db.One<(string Status, int? Assigned, byte[] TokenHash)>("SELECT Status, AssignedUserId, TokenHash FROM dbo.WebChats WHERE Id=@chatId", new { chatId });
        if (c.Status == null || !CryptographicOperations.FixedTimeEquals(c.TokenHash, Hash(token))) throw new NotFoundException();
        return (c.Status, c.Assigned);
    }

    public bool VisitorIsClosed(int chatId, string token) => VisitorAccess(chatId, token).Status == "Closed";

    public DataTable VisitorMessages(int chatId, string token, long afterId = 0)
    {
        VisitorAccess(chatId, token);
        Db.Exec("UPDATE dbo.WebChatMessages SET ReadAt=SYSUTCDATETIME() WHERE ChatId=@chatId AND SenderKind=N'Staff' AND ReadAt IS NULL", new { chatId });
        return MessagesCore(chatId, afterId);
    }

    public long VisitorSend(int chatId, string token, string text)
    {
        var a = VisitorAccess(chatId, token);
        if (a.Status == "Closed") throw new MedoraException("err.state", "Closed");
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2000) throw new ValidationException("err.validation", "Text");
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.WebChatMessages WHERE ChatId=@chatId AND SenderKind=N'Visitor' AND At > DATEADD(second,-30,SYSUTCDATETIME())", new { chatId }) >= 8) throw new MedoraException("err.tooMany");
        return Db.Tx((c, tx) =>
        {
            var id = c.ExecuteScalar<long>("INSERT dbo.WebChatMessages(ChatId,SenderKind,Text) OUTPUT INSERTED.Id VALUES(@chatId,N'Visitor',@t)", new { chatId, t = text.Trim() }, tx);
            c.Execute("UPDATE dbo.WebChats SET LastMessageAt=SYSUTCDATETIME() WHERE Id=@chatId", new { chatId }, tx);
            return id;
        });
    }

    public void VisitorClose(int chatId, string token)
    {
        VisitorAccess(chatId, token);
        Db.Exec("UPDATE dbo.WebChats SET Status=N'Closed', ClosedAt=SYSUTCDATETIME() WHERE Id=@chatId AND Status<>N'Closed'", new { chatId });
    }

    private DataTable MessagesCore(int chatId, long afterId) => Db.Table(@"SELECT m.Id, m.At, m.SenderKind, m.Text, m.ReadAt,
 CASE WHEN m.SenderKind=N'Staff' THEN ISNULL(s.FirstName, N'MEDORA') ELSE c.VisitorName END SenderName
FROM dbo.WebChatMessages m JOIN dbo.WebChats c ON c.Id=m.ChatId LEFT JOIN dbo.Users u ON u.Id=m.StaffUserId LEFT JOIN dbo.Staff s ON s.Id=u.StaffId
WHERE m.ChatId=@chatId AND m.Id>@afterId ORDER BY m.Id", new { chatId, afterId });

    // ---------------- Personel ----------------

    public DataTable Conversations(UserContext ctx, string status = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "support.view");
        return ListPaging.Read(Db, @"SELECT c.Id, c.Topic Subject, c.Status, c.CreatedAt, c.LastMessageAt, c.VisitorName, c.VisitorPhone, a.Username Agent,
 (SELECT COUNT(*) FROM dbo.WebChatMessages m WHERE m.ChatId=c.Id AND m.SenderKind=N'Visitor' AND m.ReadAt IS NULL) Unread
FROM dbo.WebChats c LEFT JOIN dbo.Users a ON a.Id=c.AssignedUserId
WHERE (@status IS NULL OR c.Status=@status) ORDER BY CASE c.Status WHEN N'Closed' THEN 1 ELSE 0 END, c.LastMessageAt DESC", new { status }, pageRequest, "", "CASE Status WHEN N'Closed' THEN 1 ELSE 0 END, LastMessageAt DESC", false);
    }

    /// <summary>Highest incoming visitor message visible to support staff; read-only, used by the desktop notification monitor.</summary>
    public long LatestVisitorMessageId(UserContext ctx)
    {
        Require(ctx, "support.view");
        return Db.Scalar<long>("SELECT ISNULL(MAX(Id), CONVERT(bigint,0)) FROM dbo.WebChatMessages WHERE SenderKind=N'Visitor'");
    }

    // Notification routing: responding agents receive unassigned conversations or their own;
    // the fully authorized administrator can oversee all open conversations. No message text is returned.
    public DataTable IncomingNotices(UserContext ctx, long afterId, long throughId)
    {
        Require(ctx, "support.view");
        Require(ctx, "support.edit");
        return Db.Table(@"SELECT TOP (20) c.Id ChatId, c.Topic Subject, COUNT(*) MessageCount, MAX(m.Id) LatestId
FROM dbo.WebChatMessages m JOIN dbo.WebChats c ON c.Id=m.ChatId
WHERE m.SenderKind=N'Visitor' AND m.Id>@afterId AND m.Id<=@throughId AND c.Status<>N'Closed'
AND (@all=1 OR c.AssignedUserId IS NULL OR c.AssignedUserId=@UserId)
GROUP BY c.Id,c.Topic ORDER BY MAX(m.Id) DESC", new { afterId, throughId, all = ctx.IsSuperAdmin, ctx.UserId });
    }

    private (string Status, int? Assigned) StaffAccess(UserContext ctx, int chatId)
    {
        Require(ctx, "support.view", "WebChat", chatId);
        var c = Db.One<(string Status, int? Assigned)>("SELECT Status, AssignedUserId FROM dbo.WebChats WHERE Id=@chatId", new { chatId });
        if (c.Status == null) throw new NotFoundException();
        return c;
    }

    public bool IsClosed(UserContext ctx, int chatId) => StaffAccess(ctx, chatId).Status == "Closed";

    /// <summary>Yoklama: afterId'den sonraki mesajlar; ziyaretçi mesajları okundu olarak işaretlenir.</summary>
    public DataTable Messages(UserContext ctx, int chatId, long afterId = 0)
    {
        StaffAccess(ctx, chatId);
        Db.Exec("UPDATE dbo.WebChatMessages SET ReadAt=SYSUTCDATETIME() WHERE ChatId=@chatId AND SenderKind=N'Visitor' AND ReadAt IS NULL", new { chatId });
        return MessagesCore(chatId, afterId);
    }

    public long Send(UserContext ctx, int chatId, string text)
    {
        var c = StaffAccess(ctx, chatId);
        Require(ctx, "support.edit", "WebChat", chatId);
        if (c.Status == "Closed") throw new MedoraException("err.state", c.Status);
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2000) throw new ValidationException("err.validation", "Text");
        return Db.Tx((cn, tx) =>
        {
            var id = cn.ExecuteScalar<long>("INSERT dbo.WebChatMessages(ChatId,SenderKind,StaffUserId,Text) OUTPUT INSERTED.Id VALUES(@chatId,N'Staff',@UserId,@t)", new { chatId, ctx.UserId, t = text.Trim() }, tx);
            cn.Execute(@"UPDATE dbo.WebChats SET LastMessageAt=SYSUTCDATETIME(), Status=CASE WHEN Status=N'Open' THEN N'Assigned' ELSE Status END,
 AssignedUserId=ISNULL(AssignedUserId,@UserId) WHERE Id=@chatId", new { chatId, ctx.UserId }, tx);
            return id;
        });
    }

    public void Assign(UserContext ctx, int chatId)
    {
        Require(ctx, "support.edit", "WebChat", chatId);
        if (Db.Exec("UPDATE dbo.WebChats SET AssignedUserId=@UserId, Status=N'Assigned' WHERE Id=@chatId AND Status<>N'Closed'", new { ctx.UserId, chatId }) == 0) throw new MedoraException("err.state", "Closed");
        Audit.Write(ctx, "AssignChat", "WebChat", chatId);
    }

    public void Close(UserContext ctx, int chatId)
    {
        StaffAccess(ctx, chatId);
        Require(ctx, "support.edit", "WebChat", chatId);
        Db.Exec("UPDATE dbo.WebChats SET Status=N'Closed', ClosedAt=SYSUTCDATETIME() WHERE Id=@chatId AND Status<>N'Closed'", new { chatId });
        Audit.Write(ctx, "CloseChat", "WebChat", chatId);
    }

    public int OpenCount(UserContext ctx)
    {
        Require(ctx, "support.view");
        return Db.Scalar<int>("SELECT COUNT(*) FROM dbo.WebChats WHERE Status<>N'Closed'");
    }

    /// <summary>Bakım: uzun süre mesajsız kalan açık sohbetleri kapatır.</summary>
    public int CloseIdle() => Db.Exec("UPDATE dbo.WebChats SET Status=N'Closed', ClosedAt=SYSUTCDATETIME() WHERE Status<>N'Closed' AND LastMessageAt < DATEADD(hour,-@h,SYSUTCDATETIME())", new { h = IdleCloseHours });
}
