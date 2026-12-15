using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

/// <summary>Genel bakış: yalnız kullanıcının yetkili olduğu kartlar dolu gelir (yetkisiz veri hesaplanmaz bile).</summary>
public sealed class DashboardService : ServiceBase
{
    public DashboardService(Db db, AuditService audit) : base(db, audit) { }

    public sealed class Kpi { public string Key { get; set; } public decimal Value { get; set; } public decimal? Previous { get; set; } public string Module { get; set; } }

    public List<Kpi> Kpis(UserContext ctx)
    {
        Require(ctx, "dashboard.view");
        var list = new List<Kpi>();
        var today = AppointmentService.ToUtc(AppointmentService.ToLocal(DateTime.UtcNow).Date);
        var own = (ctx.StaffType == "Doctor" || ctx.IsDoctorAssistant) && !Scope.FullClinical(ctx);
        var ownSql=own ? " AND DoctorId=@s" : "";
        if (ctx.Has("patients.view"))
            list.Add(new Kpi { Key = "kpi.patientsToday", Module = "patients", Value = Db.Scalar<int>("SELECT COUNT(DISTINCT PatientId) FROM (SELECT PatientId FROM dbo.Appointments WHERE StartAt>=@t AND StartAt<DATEADD(day,1,@t) AND Status IN (N'CheckedIn',N'InExam',N'Completed')" + ownSql + " UNION ALL SELECT PatientId FROM dbo.EmergencyVisits WHERE ArrivedAt>=@t AND ArrivedAt<DATEADD(day,1,@t)" + ownSql + " UNION ALL SELECT PatientId FROM dbo.Admissions WHERE AdmittedAt>=@t AND AdmittedAt<DATEADD(day,1,@t)" + ownSql + ") visits", new { t = today, s=ctx.IsDoctorAssistant ? ctx.AssistantDoctorId ?? -1 : ctx.StaffId }),
                Previous = Db.Scalar<int>("SELECT COUNT(DISTINCT PatientId) FROM (SELECT PatientId FROM dbo.Appointments WHERE StartAt>=DATEADD(day,-1,@t) AND StartAt<@t AND Status IN (N'CheckedIn',N'InExam',N'Completed')" + ownSql + " UNION ALL SELECT PatientId FROM dbo.EmergencyVisits WHERE ArrivedAt>=DATEADD(day,-1,@t) AND ArrivedAt<@t" + ownSql + " UNION ALL SELECT PatientId FROM dbo.Admissions WHERE AdmittedAt>=DATEADD(day,-1,@t) AND AdmittedAt<@t" + ownSql + ") visits", new { t = today, s=ctx.IsDoctorAssistant ? ctx.AssistantDoctorId ?? -1 : ctx.StaffId }) });
        if (ctx.Has("appointments.view"))
            list.Add(new Kpi { Key = "kpi.appointmentsToday", Module = "appointments", Value = Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Appointments WHERE StartAt>=@t AND StartAt<DATEADD(day,1,@t) AND Status<>N'Cancelled'" + ownSql, new { t = today, s = ctx.IsDoctorAssistant ? ctx.AssistantDoctorId ?? -1 : ctx.StaffId }) });
        if (ctx.Has("inpatient.view"))
            list.Add(new Kpi { Key = "kpi.occupancy", Module = "inpatient", Value = Db.Scalar<decimal>("SELECT CAST(100.0*SUM(CASE WHEN Status=N'Occupied' THEN 1 ELSE 0 END)/NULLIF(COUNT(*),0) AS decimal(5,1)) FROM dbo.Beds") });
        if (ctx.Has("emergency.view"))
            list.Add(new Kpi { Key = "kpi.erActive", Module = "emergency", Value = Db.Scalar<int>("SELECT COUNT(*) FROM dbo.EmergencyVisits WHERE Status IN (N'Waiting',N'InTreatment',N'Observation')") });
        if (ctx.Has("radiology.view"))
            list.Add(new Kpi { Key = "kpi.radPending", Module = "radiology", Value = Db.Scalar<int>("SELECT COUNT(*) FROM dbo.RadiologyOrders WHERE Status IN (N'Requested',N'Scheduled',N'ImagesReady',N'Reporting',N'PendingApproval')" + (own && ctx.RoleCode!="RADIOLOGIST" ? " AND OrderedBy=@s" : ""),new {s=ctx.IsDoctorAssistant ? ctx.AssistantDoctorId ?? -1 : ctx.StaffId}) });
        if (ctx.Has("lab.view"))
            list.Add(new Kpi { Key = "kpi.labPending", Module = "lab", Value = Db.Scalar<int>("SELECT COUNT(*) FROM dbo.LabOrders WHERE Status IN (N'Ordered',N'Collected',N'Accepted',N'Resulted')" + (own && ctx.RoleCode!="LAB_SPECIALIST" ? " AND OrderedBy=@s" : ""),new {s=ctx.IsDoctorAssistant ? ctx.AssistantDoctorId ?? -1 : ctx.StaffId}) });
        if (ctx.Has("finance.view"))
            list.Add(new Kpi { Key = "kpi.revenueToday", Module = "finance", Value = Db.Scalar<decimal>("SELECT ISNULL(SUM(Amount),0) FROM dbo.Payments WHERE At>=@t", new { t = today }),
                Previous = Db.Scalar<decimal>("SELECT ISNULL(SUM(Amount),0) FROM dbo.Payments WHERE At>=DATEADD(day,-1,@t) AND At<@t", new { t = today }) });
        if (ctx.Has("tickets.view"))
            list.Add(new Kpi { Key = "kpi.openTickets", Module = "tickets", Value = Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Tickets WHERE Status IN (N'Open',N'InProgress',N'WaitingApproval') AND " + (ctx.IsSuperAdmin || ctx.RoleCode == "IT_MANAGER" ? "1=1" : ctx.Has("tickets.edit") ? "(TargetOrgUnitId=@o OR RequesterUserId=@u OR AssigneeUserId=@u)" : "RequesterUserId=@u"), new { o = ctx.OrgUnitId ?? -1, u = ctx.UserId }) });
        if (ctx.Has("stock.view") || ctx.Has("pharmacy.view"))
            list.Add(new Kpi { Key = "kpi.criticalStock", Module = ctx.Has("stock.view") ? "stock" : "pharmacy", Value = Db.Scalar<int>("SELECT (SELECT COUNT(*) FROM dbo.vMaterialStock WHERE TotalQty<=CriticalLevel)+(SELECT COUNT(*) FROM dbo.vMedicationStock WHERE UsableQty<=CriticalLevel)") });
        if (ctx.Has("accounts.view"))
            list.Add(new Kpi { Key = "kpi.activeUsers", Module = "accounts", Value = Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Users WHERE IsActive=1 AND UserType=N'Staff'") });
        return list;
    }

    /// <summary>Son 7 gün: randevu (çubuk) ve tamamlanan muayene (çizgi).</summary>
    public DataTable WeeklyActivity(UserContext ctx)
    {
        Require(ctx, "dashboard.view");
        if (!ctx.Has("appointments.view")) return new DataTable();
        var own=(ctx.StaffType=="Doctor" || ctx.IsDoctorAssistant) && !Scope.FullClinical(ctx);
        return Db.Table(@"WITH d AS (SELECT CAST(DATEADD(day,-n,CAST(SYSUTCDATETIME() AS date)) AS date) Day FROM (VALUES(0),(1),(2),(3),(4),(5),(6)) v(n))
SELECT d.Day, (SELECT COUNT(*) FROM dbo.Appointments a WHERE CAST(a.StartAt AS date)=d.Day AND a.Status<>N'Cancelled' AND (@own=0 OR a.DoctorId=@staff)) Appointments,
 (SELECT COUNT(*) FROM dbo.Examinations e WHERE e.Status=N'Signed' AND CAST(e.SignedAt AS date)=d.Day AND (@own=0 OR e.DoctorId=@staff)) Exams FROM d ORDER BY d.Day",new {own,staff=ctx.IsDoctorAssistant ? ctx.AssistantDoctorId ?? -1 : ctx.StaffId});
    }

    public DataTable UpcomingQueue(UserContext ctx, int top = 8)
    {
        if (!ctx.Has("appointments.view")) return new DataTable();
        var own = (ctx.StaffType == "Doctor" || ctx.IsDoctorAssistant) && !Scope.FullClinical(ctx);
        return Db.Table($@"SELECT TOP (@top) a.Id, a.StartAt, a.Status, p.FirstName+N' '+LEFT(p.LastName,1)+N'.' PatientShort, sp.NameTr SpecTr, sp.NameEn SpecEn, d.FirstName+N' '+d.LastName DoctorName
FROM dbo.Appointments a JOIN dbo.Patients p ON p.Id=a.PatientId JOIN dbo.Specialties sp ON sp.Id=a.SpecialtyId JOIN dbo.Staff d ON d.Id=a.DoctorId
WHERE a.StartAt>=DATEADD(hour,-1,SYSUTCDATETIME()) AND a.Status IN (N'Scheduled',N'CheckedIn',N'InExam') {(own ? "AND a.DoctorId=@s" : "")} ORDER BY a.StartAt", new { top, s = ctx.IsDoctorAssistant ? ctx.AssistantDoctorId ?? -1 : ctx.StaffId });
    }

    public DataTable RecentOperations(UserContext ctx, int top = 10)
    {
        if (!ctx.Has("audit.view")) return Db.Table("SELECT TOP (@top) At, Action, EntityType, Result FROM dbo.AuditLog WHERE UserId=@u ORDER BY Id DESC", new { top, u = ctx.UserId });
        return Db.Table("SELECT TOP (@top) At, Username, Action, EntityType, Result FROM dbo.AuditLog ORDER BY Id DESC", new { top });
    }

    public DataTable RecentStudies(UserContext ctx, int top = 4)
    {
        if (!ctx.Has("radiology.view")) return new DataTable();
        var scope = ctx.RoleCode is "RADIOLOGIST" or "RAD_TECH" || Scope.FullClinical(ctx) ? "1=1" : Scope.ClinicalPredicate(ctx, "p");
        return Db.Table($@"SELECT TOP (@top) o.Id, o.AccessionNo, o.Status, rp.Modality, rp.NameTr ProcTr, rp.NameEn ProcEn, o.PerformedAt,
 (SELECT TOP 1 i.Id FROM dbo.RadiologySeries s JOIN dbo.RadiologyImages i ON i.SeriesId=s.Id WHERE s.OrderId=o.Id ORDER BY s.SeriesNo, i.InstanceNo) FirstImageId
FROM dbo.RadiologyOrders o JOIN dbo.RadiologyProcedures rp ON rp.Id=o.ProcedureId JOIN dbo.Patients p ON p.Id=o.PatientId WHERE o.PerformedAt IS NOT NULL AND {scope} ORDER BY o.PerformedAt DESC", Scope.With(ctx, new { top }));
    }

    public DataTable UserDistribution(UserContext ctx)
    {
        if (!ctx.Has("accounts.view")) return new DataTable();
        return Db.Table("SELECT s.StaffType, COUNT(*) Users FROM dbo.Users u JOIN dbo.Staff s ON s.Id=u.StaffId WHERE u.IsActive=1 GROUP BY s.StaffType ORDER BY Users DESC");
    }
}

/// <summary>Ctrl+K evrensel arama: sonuçlar kullanıcının yetkisine ve nesne kapsamına göre süzülür.</summary>
public sealed class SearchService : ServiceBase
{
    public SearchService(Db db, AuditService audit) : base(db, audit) { }
    public sealed record Hit(string Kind, int Id, string Title, string Subtitle, string Module);

    public List<Hit> Search(UserContext ctx, string text, int max = 20)
    {
        var hits = new List<Hit>();
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2 || ctx.IsPatient) return hits;
        var s = "%" + text.Trim() + "%";
        if (ctx.Has("patients.view"))
        {
            var broad = ctx.Has("patients.create") || ctx.Has("finance.view") || Scope.FullClinical(ctx);
            var where = broad ? "1=1" : Scope.ClinicalPredicate(ctx, "p");
            hits.AddRange(Db.Query<Hit>($"SELECT TOP 8 N'patient' Kind, p.Id, p.FirstName+N' '+p.LastName Title, p.PatientNo Subtitle, N'patients' Module FROM dbo.Patients p WHERE (p.PatientNo LIKE @s OR p.LastName LIKE @s OR p.FirstName+N' '+p.LastName LIKE @s OR p.Phone LIKE @s) AND {where}", Scope.With(ctx, new { s })));
        }
        if (ctx.Has("hr.view") || ctx.Has("accounts.view"))
            hits.AddRange(Db.Query<Hit>("SELECT TOP 6 N'staff' Kind, s.Id, ISNULL(s.AcademicTitle+N' ',N'')+s.FirstName+N' '+s.LastName Title, o.NameTr Subtitle, N'hr' Module FROM dbo.Staff s JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId WHERE s.LastName LIKE @s OR s.FirstName+N' '+s.LastName LIKE @s OR s.SicilNo LIKE @s", new { s }));
        if (ctx.Has("tickets.view"))
            hits.AddRange(Db.Query<Hit>("SELECT TOP 5 N'ticket' Kind, Id, TicketNo+N' · '+Subject Title, Status Subtitle, N'tickets' Module FROM dbo.Tickets WHERE (TicketNo LIKE @s OR Subject LIKE @s) AND (RequesterUserId=@u OR @all=1 OR TargetOrgUnitId=@o)",
                new { s, u = ctx.UserId, all = ctx.IsSuperAdmin || ctx.RoleCode == "IT_MANAGER" ? 1 : 0, o = ctx.Has("tickets.edit") ? ctx.OrgUnitId ?? -1 : -1 }));
        if (ctx.Has("it.view"))
            hits.AddRange(Db.Query<Hit>("SELECT TOP 5 N'asset' Kind, Id, AssetTag+N' · '+Brand+N' '+Model Title, Location Subtitle, N'it' Module FROM dbo.ItAssets WHERE AssetTag LIKE @s OR SerialNo LIKE @s OR IpAddress LIKE @s", new { s }));
        if (ctx.Has("stock.view"))
            hits.AddRange(Db.Query<Hit>("SELECT TOP 5 N'material' Kind, Id, Code+N' · '+Name Title, Category Subtitle, N'stock' Module FROM dbo.Materials WHERE Code LIKE @s OR Name LIKE @s", new { s }));
        if (ctx.Has("pharmacy.view"))
            hits.AddRange(Db.Query<Hit>("SELECT TOP 5 N'medication' Kind, Id, Code+N' · '+Name Title, Strength Subtitle, N'pharmacy' Module FROM dbo.Medications WHERE Code LIKE @s OR Name LIKE @s OR ActiveIngredient LIKE @s", new { s }));
        if (ctx.Has("radiology.view") && (ctx.RoleCode is "RADIOLOGIST" or "RAD_TECH" || Scope.FullClinical(ctx)))
            hits.AddRange(Db.Query<Hit>("SELECT TOP 5 N'study' Kind, Id, AccessionNo Title, Status Subtitle, N'radiology' Module FROM dbo.RadiologyOrders WHERE AccessionNo LIKE @s", new { s }));
        foreach (var m in MEDORA.Core.Security.Catalog.Modules.Where(m => ctx.CanUseModule(m.Code) && (m.NameTr.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase) || m.NameEn.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))).Take(5))
            hits.Add(new Hit("module", 0, ctx.Language == "en" ? m.NameEn : m.NameTr, "", m.Code));
        return hits.Take(max).ToList();
    }
}
