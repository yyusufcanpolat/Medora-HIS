using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

/// <summary>
/// Merkezi talep yönetimi: kategoriye göre hedef birime yönlendirme, öncelikten SLA hesaplama, atama, yorum/dosya, çözüm/kapanış,
/// SLA aşımında üst seviyeye eskalasyon. Kullanıcı yalnız kendi taleplerini; birim personeli kendi birimine gelenleri görür.
/// </summary>
public sealed class TicketService : ServiceBase
{
    private readonly FileStore _files;
    public TicketService(Db db, AuditService audit, FileStore files) : base(db, audit) { _files = files; }

    public static string RouteFor(string category) => category switch
    {
        "Computer" or "Account" or "Network" or "Onboarding" or "Offboarding" or "Other" => "ADM-BT",
        "MedicalDevice" => "ADM-BIO",
        "Material" or "Warehouse" => "ADM-DEPO",
        "Leave" => "ADM-IK",
        "Invoice" => "ADM-MUH",
        "Facility" => "ADM-TEK",
        _ => throw new ValidationException("err.validation", "Category")
    };

    public static readonly string[] Categories = { "Computer", "Account", "Network", "MedicalDevice", "Material", "Leave", "Invoice", "Warehouse", "Facility", "Onboarding", "Offboarding", "Other" };

    private static bool SeesAll(UserContext ctx) => ctx.IsSuperAdmin || ctx.RoleCode is "IT_MANAGER";

    internal static int CreateCore(SqlConnection c, SqlTransaction tx, int requesterUserId, string category, string priority, string subject, string description, int? relatedStaffId, int? relatedAssetId)
    {
        var org = c.ExecuteScalar<int>("SELECT Id FROM dbo.OrgUnits WHERE Code=@code", new { code = RouteFor(category) }, tx);
        var hours = int.TryParse(c.ExecuteScalar<string>("SELECT [Value] FROM dbo.Settings WHERE [Key]=@k", new { k = "tickets.slaHours." + priority }, tx), out var h) ? h : 24;
        var no = NextNumber(c, tx, "Tickets", "TicketNo", "TLP");
        return c.ExecuteScalar<int>(@"INSERT dbo.Tickets(TicketNo,Category,TargetOrgUnitId,Priority,Subject,Description,RequesterUserId,RelatedStaffId,RelatedAssetId,DueAt) OUTPUT INSERTED.Id
VALUES(@no,@category,@org,@priority,@subject,@description,@requesterUserId,@relatedStaffId,@relatedAssetId,DATEADD(hour,@hours,SYSUTCDATETIME()))",
            new { no, category, org, priority, subject, description, requesterUserId, relatedStaffId, relatedAssetId, hours }, tx);
    }

    public int Create(UserContext ctx, string category, string priority, string subject, string description, int? relatedAssetId = null, (string Name, byte[] Data)? attachment = null)
    {
        Require(ctx, "tickets.create");
        if (!Categories.Contains(category) || priority is not ("Low" or "Normal" or "High" or "Critical")) throw new ValidationException("err.validation", "Category", "Priority");
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 200 || string.IsNullOrWhiteSpace(description) || description.Length > 2000) throw new ValidationException("err.validation", "Subject", "Description");
        Guid? fileId = null;
        if (attachment is { } a) fileId = _files.Save(a.Data, "TicketAttachment", a.Name, ctx.UserId);
        return Db.Tx((c, tx) =>
        {
            var id = CreateCore(c, tx, ctx.UserId, category, priority, subject.Trim(), description.Trim(), ctx.StaffId, relatedAssetId);
            if (fileId.HasValue) c.Execute("INSERT dbo.TicketComments(TicketId,UserId,Text,FileId) VALUES(@id,@UserId,N'Ek dosya',@fileId)", new { id, ctx.UserId, fileId }, tx);
            Audit.Write(ctx, "CreateTicket", "Ticket", id, "Success", category, c, tx);
            return id;
        });
    }

    /// <summary>scope: "mine" (açtıklarım), "assigned" (bana atanan), "unit" (birimime gelen), "all".</summary>
    public DataTable List(UserContext ctx, string scope = "mine", string status = null, string search = null, int top = 500, ListPageRequest pageRequest = null)
    {
        Require(ctx, "tickets.view");
        string where = scope switch
        {
            "assigned" => "t.AssigneeUserId=@UserId",
            "unit" when ctx.Has("tickets.edit") => SeesAll(ctx) ? "1=1" : "t.TargetOrgUnitId=@org",
            "all" when SeesAll(ctx) => "1=1",
            _ => "t.RequesterUserId=@UserId"
        };
        return ListPaging.Read(Db, $@"SELECT TOP (@top) t.Id, t.TicketNo, t.Category, t.Priority, t.Status, t.Subject, t.CreatedAt, t.DueAt, t.ResolvedAt, t.EscalationLevel,
 o.NameTr TargetTr, o.NameEn TargetEn, rq.Username Requester, asg.Username Assignee, COALESCE(NULLIF(rs.FirstName+N' '+rs.LastName,N' '), ru.Username) ResolvedByName, t.Resolution,
 CASE WHEN t.Status IN (N'Open',N'InProgress',N'WaitingApproval') AND t.DueAt < SYSUTCDATETIME() THEN 1 ELSE 0 END IsOverdue
FROM dbo.Tickets t JOIN dbo.OrgUnits o ON o.Id=t.TargetOrgUnitId JOIN dbo.Users rq ON rq.Id=t.RequesterUserId LEFT JOIN dbo.Users asg ON asg.Id=t.AssigneeUserId LEFT JOIN dbo.Users ru ON ru.Id=t.ResolvedBy LEFT JOIN dbo.Staff rs ON rs.Id=ru.StaffId
WHERE {where} AND (@status IS NULL OR t.Status=@status) AND (@s IS NULL OR t.TicketNo LIKE @s OR t.Subject LIKE @s)
ORDER BY CASE WHEN t.Status IN (N'Resolved',N'Closed',N'Cancelled') THEN 1 ELSE 0 END, CASE t.Priority WHEN N'Critical' THEN 0 WHEN N'High' THEN 1 WHEN N'Normal' THEN 2 ELSE 3 END, t.DueAt",
            new { top, ctx.UserId, org = ctx.OrgUnitId ?? -1, status, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "CreatedAt DueAt Priority IsOverdue", "DueAt", true);
    }

    private (int Requester, int? Assignee, int Org, string Status) Access(UserContext ctx, int ticketId, bool forEdit)
    {
        var t = Db.One<(int Requester, int? Assignee, int Org, string Status)>("SELECT RequesterUserId, AssigneeUserId, TargetOrgUnitId, Status FROM dbo.Tickets WHERE Id=@ticketId", new { ticketId });
        if (t.Status == null) throw new NotFoundException();
        var handler = ctx.Has("tickets.edit") && (SeesAll(ctx) || t.Org == ctx.OrgUnitId || t.Assignee == ctx.UserId);
        if (forEdit ? !handler : !(handler || t.Requester == ctx.UserId)) Deny(ctx, "ticket", "Ticket", ticketId);
        return t;
    }

    public dynamic Get(UserContext ctx, int ticketId)
    {
        Require(ctx, "tickets.view");
        Access(ctx, ticketId, false);
        return Db.One<dynamic>(@"SELECT t.*, o.NameTr TargetTr, o.NameEn TargetEn, rq.Username Requester, asg.Username Assignee FROM dbo.Tickets t JOIN dbo.OrgUnits o ON o.Id=t.TargetOrgUnitId
JOIN dbo.Users rq ON rq.Id=t.RequesterUserId LEFT JOIN dbo.Users asg ON asg.Id=t.AssigneeUserId WHERE t.Id=@ticketId", new { ticketId });
    }

    public DataTable Comments(UserContext ctx, int ticketId)
    {
        Require(ctx, "tickets.view");
        Access(ctx, ticketId, false);
        return Db.Table("SELECT c.Id, c.At, u.Username, c.Text, c.FileId, c.IsSystem FROM dbo.TicketComments c JOIN dbo.Users u ON u.Id=c.UserId WHERE c.TicketId=@ticketId ORDER BY c.At", new { ticketId });
    }

    public (string Name, string ContentType, byte[] Data) Attachment(UserContext ctx, int ticketId, Guid fileId)
    {
        Require(ctx, "tickets.view");
        Access(ctx, ticketId, false);
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.TicketComments WHERE TicketId=@ticketId AND FileId=@fileId", new { ticketId, fileId }) == 0) throw new NotFoundException();
        var i = _files.Info(fileId) ?? throw new NotFoundException();
        return (i.OriginalName, i.ContentType, _files.Read(fileId));
    }

    public void Comment(UserContext ctx, int ticketId, string text, (string Name, byte[] Data)? attachment = null)
    {
        Require(ctx, "tickets.view");
        var t = Access(ctx, ticketId, false);
        if (t.Status is "Closed" or "Cancelled") throw new MedoraException("err.state", t.Status);
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2000) throw new ValidationException("err.validation", "Text");
        Guid? fileId = attachment is { } a ? _files.Save(a.Data, "TicketAttachment", a.Name, ctx.UserId) : null;
        Db.Exec("INSERT dbo.TicketComments(TicketId,UserId,Text,FileId) VALUES(@ticketId,@UserId,@text,@fileId)", new { ticketId, ctx.UserId, text = text.Trim(), fileId });
        Audit.Write(ctx, "TicketComment", "Ticket", ticketId);
    }

    public void Assign(UserContext ctx, int ticketId, int assigneeUserId)
    {
        Require(ctx, "tickets.edit", "Ticket", ticketId);
        var t = Access(ctx, ticketId, true);
        var ok = Db.Scalar<int>(@"SELECT COUNT(*) FROM dbo.Users u JOIN dbo.Staff s ON s.Id=u.StaffId WHERE u.Id=@assigneeUserId AND u.IsActive=1 AND s.OrgUnitId=@org", new { assigneeUserId, org = t.Org });
        if (ok == 0) throw new ValidationException("err.validation", "Assignee");
        if (t.Status is "Closed" or "Cancelled" or "Resolved") throw new MedoraException("err.state", t.Status);
        Db.Tx((c, tx) =>
        {
            c.Execute("UPDATE dbo.Tickets SET AssigneeUserId=@assigneeUserId, Status=CASE WHEN Status=N'Open' THEN N'InProgress' ELSE Status END WHERE Id=@ticketId", new { assigneeUserId, ticketId }, tx);
            c.Execute("INSERT dbo.TicketComments(TicketId,UserId,Text,IsSystem) VALUES(@ticketId,@UserId,N'Atama yapıldı',1)", new { ticketId, ctx.UserId }, tx);
            c.Execute("INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId) VALUES(@assigneeUserId,N'Ticket',N'Size talep atandı',N'A ticket was assigned to you',N'Ticket',@ticketId)", new { assigneeUserId, ticketId }, tx);
            Audit.Write(ctx, "AssignTicket", "Ticket", ticketId, "Success", "to=" + assigneeUserId, c, tx);
        });
    }

    public DataTable Assignees(UserContext ctx, int ticketId)
    {
        var t = Access(ctx, ticketId, true);
        return Db.Table("SELECT u.Id, u.Username, s.FirstName+N' '+s.LastName Name FROM dbo.Users u JOIN dbo.Staff s ON s.Id=u.StaffId WHERE s.OrgUnitId=@org AND u.IsActive=1 ORDER BY s.FirstName", new { org = t.Org });
    }

    public void SetStatus(UserContext ctx, int ticketId, string status, string resolution = null)
    {
        var t = Access(ctx, ticketId, false);
        var handler = ctx.Has("tickets.edit") && (SeesAll(ctx) || t.Org == ctx.OrgUnitId || t.Assignee == ctx.UserId);
        var isRequester = t.Requester == ctx.UserId;
        if (status == "Resolved" && (string.IsNullOrWhiteSpace(resolution) || resolution.Length > 1000))
            throw new ValidationException("err.ticket.resolution", "Resolution");
        var ok = (t.Status, status) switch
        {
            ("Open" or "InProgress" or "WaitingApproval", "InProgress" or "WaitingApproval") => handler,
            ("Open" or "InProgress" or "WaitingApproval", "Resolved") => handler && !string.IsNullOrWhiteSpace(resolution),
            ("Resolved", "Closed") => isRequester || ctx.Has("tickets.approve"),
            ("Resolved", "InProgress") => isRequester || handler, // yeniden açma
            ("Open", "Cancelled") => isRequester || ctx.Has("tickets.approve"),
            _ => false
        };
        if (!ok) throw new MedoraException("err.state", Core.Localization.L.Status(ctx.Language ?? "tr", t.Status));
        Db.Tx((c, tx) =>
        {
            var changed = c.Execute(@"UPDATE dbo.Tickets SET Status=@status, Resolution=CASE WHEN @status=N'Resolved' THEN @resolution WHEN @status=N'InProgress' THEN NULL ELSE Resolution END,
 ResolvedAt=CASE WHEN @status=N'Resolved' THEN SYSUTCDATETIME() WHEN @status=N'InProgress' THEN NULL ELSE ResolvedAt END,
 ResolvedBy=CASE WHEN @status=N'Resolved' THEN @UserId WHEN @status=N'InProgress' THEN NULL ELSE ResolvedBy END WHERE Id=@ticketId AND Status=@old",
                new { status, resolution, ticketId, old=t.Status, ctx.UserId }, tx);
            if (changed != 1) throw new ConcurrencyException();
            if (status is "Resolved" or "Closed" or "Cancelled")
                c.Execute("UPDATE dbo.Notifications SET ReadAt=SYSUTCDATETIME() WHERE RefType=N'Ticket' AND RefId=@ticketId AND ReadAt IS NULL", new {ticketId}, tx);
            c.Execute("INSERT dbo.TicketComments(TicketId,UserId,Text,IsSystem) VALUES(@ticketId,@UserId,@txt,1)", new { ticketId, ctx.UserId, txt = (ctx.Language == "en" ? "Status: " : "Durum: ") + Core.Localization.L.Status(ctx.Language ?? "tr", status) + (resolution != null ? " — " + resolution : "") }, tx);
            if (status == "Resolved" && t.Requester != ctx.UserId)
                c.Execute("INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId) VALUES(@r,N'Ticket',N'Talebiniz çözüldü',N'Your ticket was resolved',N'Ticket',@ticketId)", new { r = t.Requester, ticketId }, tx);
            Audit.Write(ctx, "TicketStatus", "Ticket", ticketId, "Success", status, c, tx);
        });
    }

    /// <summary>SLA aşımı: süresi geçen açık talepler bir üst seviyeye taşınır ve hedef birim yöneticisine bildirilir. Aynı talep 4 saatte bir en fazla bir kez eskale olur.</summary>
    public int EscalateOverdue()
    {
        return Db.Tx((c, tx) =>
        {
            var list = c.Query<(int Id, int Org, int Level)>(@"SELECT Id, TargetOrgUnitId, EscalationLevel FROM dbo.Tickets WITH (UPDLOCK)
WHERE Status IN (N'Open',N'InProgress',N'WaitingApproval') AND DueAt < SYSUTCDATETIME() AND EscalationLevel < 3 AND (EscalatedAt IS NULL OR EscalatedAt < DATEADD(hour,-4,SYSUTCDATETIME()))", transaction: tx).ToList();
            foreach (var t in list)
            {
                c.Execute("UPDATE dbo.Tickets SET EscalationLevel=EscalationLevel+1, EscalatedAt=SYSUTCDATETIME(), Priority=CASE Priority WHEN N'Low' THEN N'Normal' WHEN N'Normal' THEN N'High' ELSE N'Critical' END WHERE Id=@Id", new { t.Id }, tx);
                var mgr = c.ExecuteScalar<int?>("SELECT u.Id FROM dbo.OrgUnits o JOIN dbo.Users u ON u.StaffId=o.ManagerStaffId WHERE o.Id=@Org AND u.IsActive=1", new { t.Org }, tx);
                if (mgr.HasValue)
                    c.Execute(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId,DedupKey) VALUES(@mgr,N'Escalation',N'SLA aşımı: talep eskale edildi',N'SLA breach: ticket escalated',N'Ticket',@Id,@k)",
                        new { mgr, t.Id, k = $"esc-{t.Id}-{t.Level + 1}" }, tx);
                var sys = c.ExecuteScalar<int>("SELECT TOP 1 Id FROM dbo.Users WHERE IsSuperAdmin=1", transaction: tx);
                c.Execute("INSERT dbo.TicketComments(TicketId,UserId,Text,IsSystem) VALUES(@Id,@sys,@txt,1)", new { t.Id, sys, txt = $"SLA aşıldı, eskalasyon seviyesi {t.Level + 1}" }, tx);
            }
            return list.Count;
        });
    }

    public dynamic Stats(UserContext ctx)
    {
        Require(ctx, "tickets.view");
        var where = SeesAll(ctx) ? "1=1" : ctx.Has("tickets.edit") ? "(TargetOrgUnitId=@org OR RequesterUserId=@UserId)" : "RequesterUserId=@UserId";
        return Db.One<dynamic>($@"SELECT SUM(CASE WHEN Status IN (N'Open',N'InProgress',N'WaitingApproval') THEN 1 ELSE 0 END) OpenCount,
 SUM(CASE WHEN Status IN (N'Open',N'InProgress',N'WaitingApproval') AND DueAt<SYSUTCDATETIME() THEN 1 ELSE 0 END) Overdue,
 SUM(CASE WHEN Status=N'Resolved' AND ResolvedAt>=DATEADD(day,-7,SYSUTCDATETIME()) THEN 1 ELSE 0 END) ResolvedWeek,
 AVG(CASE WHEN ResolvedAt IS NOT NULL THEN DATEDIFF(minute,CreatedAt,ResolvedAt)/60.0 END) AvgHours
FROM dbo.Tickets WHERE {where}", new { org = ctx.OrgUnitId ?? -1, ctx.UserId });
    }
}
