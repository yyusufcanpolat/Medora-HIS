using Dapper;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

/// <summary>
/// Hasta klinik verisine nesne düzeyinde erişim kapsamı (IDOR koruması).
/// - Tam kapsam: Super Admin, Başhekim.
/// - Hekim: randevu/muayene/yatış/konsültasyon/ameliyat/acil/istem ilişkisi olan hastalar.
/// - Radyoloji / laboratuvar: kendi birimine istemi olan hastalar.
/// - Hemşire: kendi biriminde aktif yatışı olan, kendisine görev atanmış veya acil biriminde aktif acil kaydı olan hastalar.
/// - Hasta: yalnız kendisi.
/// Demografik bilgi (patients.view) ile klinik dosya (clinicalrecord.view) ayrı izinlerdir.
/// </summary>
public static class Scope
{
    public static bool FullClinical(UserContext ctx) => ctx.IsSuperAdmin || ctx.RoleCode is "CHIEF_PHYSICIAN";

    /// <summary>Verilen hasta takma adı için SQL koşulu üretir; parametreler @scStaff, @scOrg, @scPatient.</summary>
    public static string ClinicalPredicate(UserContext ctx, string alias)
    {
        if (ctx.IsPatient) return $"{alias}.Id = @scPatient";
        if (FullClinical(ctx)) return "1=1";
        if (ctx.IsDoctorAssistant) return $"(EXISTS (SELECT 1 FROM dbo.Appointments a WHERE a.PatientId={alias}.Id AND a.DoctorId=@scStaff AND a.Status<>N'Cancelled') OR EXISTS (SELECT 1 FROM dbo.Examinations e WHERE e.PatientId={alias}.Id AND e.DoctorId=@scStaff) OR EXISTS (SELECT 1 FROM dbo.EmergencyVisits e WHERE e.PatientId={alias}.Id AND e.DoctorId=@scStaff) OR EXISTS (SELECT 1 FROM dbo.Admissions e WHERE e.PatientId={alias}.Id AND e.DoctorId=@scStaff) OR EXISTS (SELECT 1 FROM dbo.LabOrders e WHERE e.PatientId={alias}.Id AND e.OrderedBy=@scStaff) OR EXISTS (SELECT 1 FROM dbo.RadiologyOrders e WHERE e.PatientId={alias}.Id AND e.OrderedBy=@scStaff))";
        if (ctx.StaffId == null) return "1=0";
        var p = new List<string>();
        switch (ctx.RoleCode)
        {
            case "RADIOLOGIST": case "RAD_TECH":
                p.Add($"EXISTS (SELECT 1 FROM dbo.RadiologyOrders x WHERE x.PatientId={alias}.Id)"); break;
            case "LAB_SPECIALIST": case "LAB_TECH":
                p.Add($"EXISTS (SELECT 1 FROM dbo.LabOrders x WHERE x.PatientId={alias}.Id)");
                p.Add($"EXISTS (SELECT 1 FROM dbo.PathologySpecimens x WHERE x.PatientId={alias}.Id)"); break;
            case "NURSE": case "HEAD_NURSE":
                p.Add($"EXISTS (SELECT 1 FROM dbo.Admissions a JOIN dbo.Beds b ON b.Id=a.BedId JOIN dbo.Wards w ON w.Id=b.WardId WHERE a.PatientId={alias}.Id AND a.Status=N'Active' AND w.OrgUnitId=@scOrg)");
                p.Add($"EXISTS (SELECT 1 FROM dbo.NursingTasks x WHERE x.PatientId={alias}.Id AND x.AssignedNurseId=@scStaff)");
                p.Add($"EXISTS (SELECT 1 FROM dbo.EmergencyVisits e JOIN dbo.OrgUnits o ON o.Id=@scOrg AND o.Code=N'SVC-ACIL' WHERE e.PatientId={alias}.Id AND e.Status IN (N'Waiting',N'InTreatment',N'Observation'))");
                p.Add($"EXISTS (SELECT 1 FROM dbo.DialysisSessions x WHERE x.PatientId={alias}.Id AND x.NurseId=@scStaff)");
                break;
            default:
                p.Add($"EXISTS (SELECT 1 FROM dbo.Appointments x WHERE x.PatientId={alias}.Id AND x.DoctorId=@scStaff)");
                p.Add($"EXISTS (SELECT 1 FROM dbo.Examinations x WHERE x.PatientId={alias}.Id AND x.DoctorId=@scStaff)");
                p.Add($"EXISTS (SELECT 1 FROM dbo.Admissions x WHERE x.PatientId={alias}.Id AND x.DoctorId=@scStaff)");
                p.Add($"EXISTS (SELECT 1 FROM dbo.Consultations x WHERE x.PatientId={alias}.Id AND (x.FromDoctorId=@scStaff OR x.ToDoctorId=@scStaff OR (x.ToDoctorId IS NULL AND x.ToSpecialtyId=(SELECT SpecialtyId FROM dbo.Staff WHERE Id=@scStaff))))");
                p.Add($"EXISTS (SELECT 1 FROM dbo.Surgeries x WHERE x.PatientId={alias}.Id AND (x.SurgeonId=@scStaff OR x.AnesthetistId=@scStaff))");
                p.Add($"EXISTS (SELECT 1 FROM dbo.EmergencyVisits x WHERE x.PatientId={alias}.Id AND (x.DoctorId=@scStaff OR (x.Status IN (N'Waiting',N'InTreatment',N'Observation') AND EXISTS (SELECT 1 FROM dbo.OrgUnits o WHERE o.Id=@scOrg AND o.Code=N'SVC-ACIL'))))");
                p.Add($"EXISTS (SELECT 1 FROM dbo.ChemoSessions x WHERE x.PatientId={alias}.Id AND x.OncologistId=@scStaff)");
                p.Add($"EXISTS (SELECT 1 FROM dbo.DeliveryRecords x WHERE x.PatientId={alias}.Id AND x.DoctorId=@scStaff)");
                p.Add($"EXISTS (SELECT 1 FROM dbo.PalliativeCarePlans x WHERE x.PatientId={alias}.Id AND x.DoctorId=@scStaff)");
                break;
        }
        return "(" + string.Join(" OR ", p) + ")";
    }

    public static object Params(UserContext ctx) => new { scStaff = (ctx.IsDoctorAssistant ? ctx.AssistantDoctorId : ctx.StaffId) ?? -1, scOrg = ctx.OrgUnitId ?? -1, scPatient = ctx.PatientId ?? -1 };

    public static DynamicParameters With(UserContext ctx, object extra = null)
    {
        var dp = new DynamicParameters(extra);
        dp.AddDynamicParams(Params(ctx));
        return dp;
    }

    public static bool CanAccessClinical(Db db, UserContext ctx, int patientId)
    {
        if (ctx.IsPatient) return ctx.PatientId == patientId;
        if (!ctx.Has("clinicalrecord.view")) return false;
        var dp = With(ctx, new { pid = patientId });
        return db.Scalar<int>($"SELECT COUNT(*) FROM dbo.Patients p WHERE p.Id=@pid AND {ClinicalPredicate(ctx, "p")}", dp) > 0;
    }
}
