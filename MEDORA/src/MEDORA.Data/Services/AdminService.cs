using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

/// <summary>
/// İdari birimlerin kendi iş alanları: hukuk (sözleşmeler, bitiş uyarısı), güvenlik (olay kaydı), temizlik (plan, tamamlama, kontrol),
/// yemekhane (diyet menüleri, onay, servis), kalite (denetim ve düzeltici faaliyet), hasta hakları (şikâyet süreci), başhekimlik/genel müdürlük (kararlar).
/// </summary>
public sealed class AdminService : ServiceBase
{
    private readonly FileStore _files;
    public AdminService(Db db, AuditService audit, FileStore files) : base(db, audit) { _files = files; }

    private static string Like(string s) => string.IsNullOrWhiteSpace(s) ? null : "%" + s.Trim() + "%";

    // ---- Hukuk ----
    public DataTable Contracts(UserContext ctx, string search = null, bool expiringOnly = false, ListPageRequest pageRequest = null)
    {
        Require(ctx, "legal.view");
        return ListPaging.Read(Db, @"SELECT c.Id, c.ContractNo, c.Title, c.CounterParty, c.ContractType, c.StartDate, c.EndDate, c.Amount, c.Status, s.FirstName+N' '+s.LastName Owner, c.FileId,
 DATEDIFF(day, CAST(SYSUTCDATETIME() AS date), c.EndDate) DaysLeft FROM dbo.LegalContracts c LEFT JOIN dbo.Staff s ON s.Id=c.OwnerStaffId
WHERE (@s IS NULL OR c.Title LIKE @s OR c.CounterParty LIKE @s OR c.ContractNo LIKE @s) AND (@exp=0 OR (c.Status=N'Active' AND c.EndDate <= DATEADD(day,60,CAST(SYSUTCDATETIME() AS date))))
ORDER BY c.EndDate", new { s = Like(search), exp = expiringOnly ? 1 : 0 }, pageRequest, "DaysLeft", "EndDate", true);
    }

    public int AddContract(UserContext ctx, string title, string party, string type, DateTime start, DateTime? end, decimal? amount, string note, (string Name, byte[] Data)? file = null)
    {
        Require(ctx, "legal.create");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(party) || type is not ("Supplier" or "Service" or "Lease" or "Employment" or "Insurance" or "Other") || (end.HasValue && end < start)) throw new ValidationException();
        Guid? fid = file is { } f ? _files.Save(f.Data, "Contract", f.Name, ctx.UserId) : null;
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "LegalContracts", "ContractNo", "SZL");
            var id = c.ExecuteScalar<int>(@"INSERT dbo.LegalContracts(ContractNo,Title,CounterParty,ContractType,StartDate,EndDate,Amount,Status,OwnerStaffId,FileId,Note) OUTPUT INSERTED.Id
VALUES(@no,@title,@party,@type,@s,@e,@amount,N'Draft',@StaffId,@fid,@note)", new { no, title, party, type, s = start.Date, e = end?.Date, amount, ctx.StaffId, fid, note }, tx);
            Audit.Write(ctx, "AddContract", "Contract", id, "Success", null, c, tx);
            return id;
        });
    }

    public void SetContractStatus(UserContext ctx, int id, string status)
    {
        Require(ctx, status == "Active" ? "legal.approve" : "legal.edit", "Contract", id);
        var cur = Db.Scalar<string>("SELECT Status FROM dbo.LegalContracts WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        var ok = (cur, status) switch { ("Draft", "InReview") => true, ("InReview", "Active") => true, ("InReview", "Draft") => true, ("Active", "Terminated") => true, ("Active", "Expired") => true, _ => false };
        if (!ok) throw new MedoraException("err.state", cur);
        Db.Exec("UPDATE dbo.LegalContracts SET Status=@status WHERE Id=@id", new { id, status });
        Audit.Write(ctx, "ContractStatus", "Contract", id, "Success", status);
    }

    /// <summary>Sözleşmeye imzalı PDF ekler veya mevcut dosyayı yenisiyle değiştirir.</summary>
    public void AttachContractFile(UserContext ctx, int id, string name, byte[] data)
    {
        Require(ctx, "legal.edit", "Contract", id);
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.LegalContracts WHERE Id=@id", new { id }) == 0) throw new NotFoundException();
        var fid = _files.Save(data, "Contract", name, ctx.UserId);
        Db.Exec("UPDATE dbo.LegalContracts SET FileId=@fid WHERE Id=@id", new { fid, id });
        Audit.Write(ctx, "AttachContract", "Contract", id);
    }

    public (string Name, string ContentType, byte[] Data) ContractFile(UserContext ctx, int id)
    {
        Require(ctx, "legal.view", "Contract", id);
        var row = Db.One<(int Id, Guid? FileId)>("SELECT Id,FileId FROM dbo.LegalContracts WHERE Id=@id", new { id });
        if (row.Id == 0) throw new NotFoundException();
        var fid = row.FileId ?? throw new MedoraException("err.file.missing");
        var i = _files.Info(fid) ?? throw new MedoraException("err.file.missing");
        Audit.Write(ctx, "DownloadContract", "Contract", id);
        return (i.OriginalName, i.ContentType, _files.Read(fid));
    }

    // ---- Güvenlik ----
    public DataTable Incidents(UserContext ctx, string status = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "security.view");
        return ListPaging.Read(Db, @"SELECT i.Id, i.IncidentNo, i.OccurredAt, i.Location, i.IncidentType, i.Severity, i.Status, i.Description, i.Resolution, s.FirstName+N' '+s.LastName ReportedBy
FROM dbo.SecurityIncidents i LEFT JOIN dbo.Staff s ON s.Id=i.ReportedBy WHERE (@status IS NULL OR i.Status=@status) ORDER BY i.OccurredAt DESC", new { status }, pageRequest, "OccurredAt Severity", "OccurredAt DESC", true);
    }

    public int ReportIncident(UserContext ctx, DateTime occurredUtc, string location, string type, string severity, string description)
    {
        Require(ctx, "security.create");
        if (string.IsNullOrWhiteSpace(location) || string.IsNullOrWhiteSpace(description) || type is not ("Theft" or "Violence" or "Access" or "Fire" or "Lost" or "Other") || severity is not ("Low" or "Medium" or "High")) throw new ValidationException();
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "SecurityIncidents", "IncidentNo", "GVN");
            var id = c.ExecuteScalar<int>("INSERT dbo.SecurityIncidents(IncidentNo,OccurredAt,Location,IncidentType,Severity,Description,Status,ReportedBy) OUTPUT INSERTED.Id VALUES(@no,@occurredUtc,@location,@type,@severity,@description,N'Open',@StaffId)",
                new { no, occurredUtc, location, type, severity, description, ctx.StaffId }, tx);
            Audit.Write(ctx, "ReportIncident", "Incident", id, "Success", severity, c, tx);
            return id;
        });
    }

    public void UpdateIncident(UserContext ctx, int id, string status, string resolution)
    {
        Require(ctx, "security.edit", "Incident", id);
        if (status is not ("Investigating" or "Closed") || (status == "Closed" && string.IsNullOrWhiteSpace(resolution))) throw new ValidationException("err.validation", "Resolution");
        if (Db.Exec("UPDATE dbo.SecurityIncidents SET Status=@status, Resolution=ISNULL(@resolution,Resolution), ClosedAt=CASE WHEN @status=N'Closed' THEN SYSUTCDATETIME() END WHERE Id=@id AND Status<>N'Closed'", new { id, status, resolution }) == 0)
            throw new MedoraException("err.state", "Closed");
        Audit.Write(ctx, "UpdateIncident", "Incident", id, "Success", status);
    }

    // ---- Temizlik ----
    public DataTable CleaningTasks(UserContext ctx, DateTime fromUtc, DateTime toUtc, string status = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "cleaning.view");
        return ListPaging.Read(Db, @"SELECT t.Id, t.Area, t.TaskType, t.PlannedAt, t.Status, t.CompletedAt, s.FirstName+N' '+s.LastName AssignedTo, v.FirstName+N' '+v.LastName VerifiedByName, t.BedId
FROM dbo.CleaningTasks t JOIN dbo.Staff s ON s.Id=t.AssignedStaffId LEFT JOIN dbo.Staff v ON v.Id=t.VerifiedBy
WHERE t.PlannedAt>=@fromUtc AND t.PlannedAt<@toUtc AND (@status IS NULL OR t.Status=@status) ORDER BY t.PlannedAt", new { fromUtc, toUtc, status }, pageRequest, "PlannedAt", "PlannedAt", true);
    }

    public int PlanCleaning(UserContext ctx, string area, string type, DateTime plannedUtc, int staffId)
    {
        Require(ctx, "cleaning.create");
        if (string.IsNullOrWhiteSpace(area) || type is not ("Routine" or "Terminal" or "Spill" or "BedTurnover")) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.CleaningTasks(Area,TaskType,PlannedAt,AssignedStaffId,Status) OUTPUT INSERTED.Id VALUES(@area,@type,@plannedUtc,@staffId,N'Planned')", new { area, type, plannedUtc, staffId });
        Audit.Write(ctx, "PlanCleaning", "Cleaning", id);
        return id;
    }

    /// <summary>Tamamlama (görevli) → kontrol (sorumlu, cleaning.approve). Yatak temizliği kontrol edilince yatak "Available" olur.</summary>
    public void CompleteCleaning(UserContext ctx, int id)
    {
        Require(ctx, "cleaning.edit", "Cleaning", id);
        if (Db.Exec("UPDATE dbo.CleaningTasks SET Status=N'Done', CompletedAt=SYSUTCDATETIME() WHERE Id=@id AND Status=N'Planned'", new { id }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "CompleteCleaning", "Cleaning", id);
    }

    public void VerifyCleaning(UserContext ctx, int id)
    {
        Require(ctx, "cleaning.approve", "Cleaning", id);
        Db.Tx((c, tx) =>
        {
            var t = c.QueryFirstOrDefault<(string Status, int? BedId)>("SELECT Status, BedId FROM dbo.CleaningTasks WITH (UPDLOCK) WHERE Id=@id", new { id }, tx);
            if (t.Status != "Done") throw new MedoraException("err.state", t.Status ?? "-");
            c.Execute("UPDATE dbo.CleaningTasks SET Status=N'Verified', VerifiedBy=@StaffId WHERE Id=@id", new { id, ctx.StaffId }, tx);
            if (t.BedId.HasValue) c.Execute("UPDATE dbo.Beds SET Status=N'Available' WHERE Id=@b AND Status=N'Cleaning'", new { b = t.BedId }, tx);
            Audit.Write(ctx, "VerifyCleaning", "Cleaning", id, "Success", null, c, tx);
        });
    }

    // ---- Yemekhane ----
    public DataTable Menus(UserContext ctx, DateTime from, DateTime to, ListPageRequest pageRequest = null)
    {
        Require(ctx, "cafeteria.view");
        return ListPaging.Read(Db, "SELECT Id, MenuDate, Meal, DietType, MenuTr, MenuEn, PlannedPortions, ServedPortions, Status FROM dbo.CafeteriaMenus WHERE MenuDate BETWEEN @f AND @t ORDER BY MenuDate, CASE Meal WHEN N'Breakfast' THEN 0 WHEN N'Lunch' THEN 1 ELSE 2 END, DietType",
            new { f = from.Date, t = to.Date }, pageRequest, "", "MenuDate, Meal, DietType", false);
    }

    /// <summary>Diyet menüsü kaydı; inpatient sayısına göre porsiyon önerisi: aktif yatış sayısı (personel menüsü hariç).</summary>
    public int SaveMenu(UserContext ctx, DateTime date, string meal, string diet, string menuTr, string menuEn, int? portions = null)
    {
        Require(ctx, "cafeteria.create");
        if (meal is not ("Breakfast" or "Lunch" or "Dinner") || diet is not ("Standard" or "Diabetic" or "LowSalt" or "Soft" or "Staff") || string.IsNullOrWhiteSpace(menuTr)) throw new ValidationException();
        var p = portions ?? (diet == "Staff" ? Db.Scalar<int>("SELECT COUNT(*)/2 FROM dbo.Staff WHERE Status=N'Active'") : Math.Max(1, Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Admissions WHERE Status=N'Active'") / 4));
        var id = Db.Scalar<int>(@"MERGE dbo.CafeteriaMenus t USING (SELECT @d d, @meal m, @diet x) s ON t.MenuDate=s.d AND t.Meal=s.m AND t.DietType=s.x
WHEN MATCHED AND t.Status=N'Planned' THEN UPDATE SET MenuTr=@menuTr, MenuEn=@menuEn, PlannedPortions=@p
WHEN NOT MATCHED THEN INSERT(MenuDate,Meal,DietType,MenuTr,MenuEn,PlannedPortions,Status) VALUES(@d,@meal,@diet,@menuTr,@menuEn,@p,N'Planned') OUTPUT INSERTED.Id;",
            new { d = date.Date, meal, diet, menuTr, menuEn = string.IsNullOrWhiteSpace(menuEn) ? menuTr : menuEn, p });
        if (id == 0) throw new MedoraException("err.state", "Approved");
        Audit.Write(ctx, "SaveMenu", "Menu", id);
        return id;
    }

    public void AdvanceMenu(UserContext ctx, int id, int? served = null)
    {
        var st = Db.Scalar<string>("SELECT Status FROM dbo.CafeteriaMenus WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        if (st == "Planned") { Require(ctx, "cafeteria.approve", "Menu", id); Db.Exec("UPDATE dbo.CafeteriaMenus SET Status=N'Approved' WHERE Id=@id", new { id }); }
        else if (st == "Approved")
        {
            Require(ctx, "cafeteria.edit", "Menu", id);
            if (served is null or < 0) throw new ValidationException("err.validation", "ServedPortions");
            Db.Exec("UPDATE dbo.CafeteriaMenus SET Status=N'Served', ServedPortions=@served WHERE Id=@id", new { id, served });
        }
        else throw new MedoraException("err.state", st);
        Audit.Write(ctx, "AdvanceMenu", "Menu", id);
    }

    // ---- Kalite ----
    public DataTable Audits(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "quality.view");
        return ListPaging.Read(Db, @"SELECT a.Id, a.Title, a.Area, a.AuditDate, a.Score, a.Status, s.FirstName+N' '+s.LastName Auditor,
 (SELECT COUNT(*) FROM dbo.QualityActions q WHERE q.AuditId=a.Id AND q.Status IN (N'Open',N'Overdue')) OpenActions
FROM dbo.QualityAudits a JOIN dbo.Staff s ON s.Id=a.AuditorStaffId ORDER BY a.AuditDate DESC", null, pageRequest, "", "AuditDate DESC", true);
    }

    public int PlanAudit(UserContext ctx, string title, string area, DateTime date)
    {
        Require(ctx, "quality.create");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(area) || ctx.StaffId == null) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.QualityAudits(Title,Area,AuditDate,AuditorStaffId,Status) OUTPUT INSERTED.Id VALUES(@title,@area,@d,@StaffId,N'Planned')", new { title, area, d = date.Date, ctx.StaffId });
        Audit.Write(ctx, "PlanAudit", "Audit", id);
        return id;
    }

    public void CompleteAudit(UserContext ctx, int id, int score)
    {
        Require(ctx, "quality.edit", "Audit", id);
        if (score is < 0 or > 100) throw new ValidationException("err.validation", "Score");
        if (Db.Exec("UPDATE dbo.QualityAudits SET Score=@score, Status=N'Completed' WHERE Id=@id AND Status=N'Planned'", new { id, score }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "CompleteAudit", "Audit", id, "Success", score.ToString());
    }

    public int AddAction(UserContext ctx, int auditId, string description, int ownerStaffId, DateTime due)
    {
        Require(ctx, "quality.create", "Audit", auditId);
        if (string.IsNullOrWhiteSpace(description)) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.QualityActions(AuditId,Description,OwnerStaffId,DueDate,Status) OUTPUT INSERTED.Id VALUES(@auditId,@description,@ownerStaffId,@d,N'Open')", new { auditId, description, ownerStaffId, d = due.Date });
        Audit.Write(ctx, "AddQualityAction", "Audit", auditId);
        return id;
    }

    public DataTable Actions(UserContext ctx, int? auditId = null)
    {
        Require(ctx, "quality.view");
        return Db.Table(@"SELECT q.Id, a.Title Audit, q.Description, s.FirstName+N' '+s.LastName Owner, q.DueDate, CASE WHEN q.Status=N'Open' AND q.DueDate<CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Turkey Standard Time' AS date) THEN N'Overdue' ELSE q.Status END Status, q.ClosedAt FROM dbo.QualityActions q JOIN dbo.QualityAudits a ON a.Id=q.AuditId JOIN dbo.Staff s ON s.Id=q.OwnerStaffId
WHERE (@auditId IS NULL OR q.AuditId=@auditId) ORDER BY q.DueDate", new { auditId });
    }

    /// <summary>Düzeltici faaliyet kapatma; açık faaliyeti kalmayan tamamlanmış denetim kapanır.</summary>
    public void CloseAction(UserContext ctx, int id)
    {
        Require(ctx, "quality.approve", "QualityAction", id);
        Db.Tx((c, tx) =>
        {
            var auditId = c.ExecuteScalar<int?>("SELECT AuditId FROM dbo.QualityActions WITH (UPDLOCK) WHERE Id=@id AND Status IN (N'Open',N'Overdue')", new { id }, tx) ?? throw new MedoraException("err.state", "-");
            c.Execute("UPDATE dbo.QualityActions SET Status=N'Done', ClosedAt=SYSUTCDATETIME() WHERE Id=@id", new { id }, tx);
            c.Execute("UPDATE dbo.QualityAudits SET Status=N'Closed' WHERE Id=@auditId AND Status=N'Completed' AND NOT EXISTS (SELECT 1 FROM dbo.QualityActions WHERE AuditId=@auditId AND Status IN (N'Open',N'Overdue'))", new { auditId }, tx);
            Audit.Write(ctx, "CloseQualityAction", "QualityAction", id, "Success", null, c, tx);
        });
    }

    // ---- Hasta hakları ----
    public DataTable Complaints(UserContext ctx, string status = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "complaints.view");
        return ListPaging.Read(Db, @"SELECT c.Id, c.ComplaintNo, c.ReceivedAt, c.Channel, c.Subject, c.Status, c.Description, c.Resolution, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, s.FirstName+N' '+s.LastName AssignedTo,
 DATEDIFF(day, c.ReceivedAt, ISNULL(c.ResolvedAt,SYSUTCDATETIME())) AgeDays
FROM dbo.PatientComplaints c LEFT JOIN dbo.Patients p ON p.Id=c.PatientId LEFT JOIN dbo.Staff s ON s.Id=c.AssignedStaffId WHERE (@status IS NULL OR c.Status=@status) ORDER BY c.ReceivedAt DESC", new { status }, pageRequest, "ReceivedAt", "ReceivedAt DESC", true);
    }

    /// <summary>Şikâyet kaydı: hasta portalından (kendi adına) veya hasta hakları masasından.</summary>
    public int AddComplaint(UserContext ctx, int? patientId, string channel, string subject, string description)
    {
        if (ctx.IsPatient) { patientId = ctx.PatientId; channel = "Web"; }
        else Require(ctx, "complaints.create");
        if (channel is not ("Desk" or "Web" or "Phone" or "Form") || string.IsNullOrWhiteSpace(subject) || subject.Length > 200 || string.IsNullOrWhiteSpace(description) || description.Length > 2000) throw new ValidationException("err.validation", "Subject", "Description");
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "PatientComplaints", "ComplaintNo", "HHB");
            var id = c.ExecuteScalar<int>("INSERT dbo.PatientComplaints(ComplaintNo,PatientId,Channel,Subject,Description,ReceivedAt,Status) OUTPUT INSERTED.Id VALUES(@no,@patientId,@channel,@subject,@description,SYSUTCDATETIME(),N'New')",
                new { no, patientId, channel, subject = subject.Trim(), description = description.Trim() }, tx);
            Audit.Write(ctx, "AddComplaint", "Complaint", id, "Success", channel, c, tx);
            return id;
        });
    }

    public DataTable MyComplaints(UserContext ctx)
    {
        if (!ctx.IsPatient) throw new ForbiddenException("complaints.view");
        return Db.Table("SELECT ComplaintNo, ReceivedAt, Subject, Status, Resolution FROM dbo.PatientComplaints WHERE PatientId=@PatientId ORDER BY ReceivedAt DESC", new { ctx.PatientId });
    }

    public void HandleComplaint(UserContext ctx, int id, string status, int? assignedStaffId, string resolution)
    {
        Require(ctx, status == "Closed" ? "complaints.approve" : "complaints.edit", "Complaint", id);
        var cur = Db.Scalar<string>("SELECT Status FROM dbo.PatientComplaints WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        var ok = (cur, status) switch { ("New", "Investigating") => true, ("Investigating", "Resolved") => !string.IsNullOrWhiteSpace(resolution), ("Resolved", "Closed") => true, ("Resolved", "Investigating") => true, _ => false };
        if (!ok) throw new MedoraException("err.state", cur);
        Db.Exec(@"UPDATE dbo.PatientComplaints SET Status=@status, AssignedStaffId=ISNULL(@assignedStaffId,AssignedStaffId), Resolution=ISNULL(@resolution,Resolution),
 ResolvedAt=CASE WHEN @status=N'Resolved' THEN SYSUTCDATETIME() ELSE ResolvedAt END WHERE Id=@id", new { id, status, assignedStaffId, resolution });
        Audit.Write(ctx, "ComplaintStatus", "Complaint", id, "Success", status);
    }

    // ---- Yönetim kararları ----
    public DataTable Decisions(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "management.view");
        return ListPaging.Read(Db, @"SELECT d.Id, d.DecisionNo, d.DecisionDate, o.NameTr Unit, d.Title, d.Description, d.Status, d.DueDate, s.FirstName+N' '+s.LastName Owner
FROM dbo.ManagementDecisions d JOIN dbo.OrgUnits o ON o.Id=d.OrgUnitId JOIN dbo.Staff s ON s.Id=d.OwnerStaffId ORDER BY d.DecisionDate DESC", null, pageRequest, "DueDate", "DecisionDate DESC", true);
    }

    public int AddDecision(UserContext ctx, int orgUnitId, string title, string description, int ownerStaffId, DateTime? due)
    {
        Require(ctx, "management.create");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(description)) throw new ValidationException();
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "ManagementDecisions", "DecisionNo", "KRR");
            var id = c.ExecuteScalar<int>("INSERT dbo.ManagementDecisions(DecisionNo,OrgUnitId,Title,Description,DecisionDate,OwnerStaffId,DueDate,Status) OUTPUT INSERTED.Id VALUES(@no,@orgUnitId,@title,@description,CAST(SYSUTCDATETIME() AS date),@ownerStaffId,@due,N'Draft')",
                new { no, orgUnitId, title, description, ownerStaffId, due = due?.Date }, tx);
            Audit.Write(ctx, "AddDecision", "Decision", id, "Success", null, c, tx);
            return id;
        });
    }

    public void SetDecisionStatus(UserContext ctx, int id, string status)
    {
        Require(ctx, status == "Approved" ? "management.approve" : "management.edit", "Decision", id);
        var cur = Db.Scalar<string>("SELECT Status FROM dbo.ManagementDecisions WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        var ok = (cur, status) switch { ("Draft", "Approved") => true, ("Approved", "InProgress") => true, ("InProgress", "Completed") => true, ("Draft" or "Approved", "Cancelled") => true, _ => false };
        if (!ok) throw new MedoraException("err.state", cur);
        Db.Exec("UPDATE dbo.ManagementDecisions SET Status=@status WHERE Id=@id", new { id, status });
        Audit.Write(ctx, "DecisionStatus", "Decision", id, "Success", status);
    }
}
