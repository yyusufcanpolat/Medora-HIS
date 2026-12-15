using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

/// <summary>
/// Özel üniteler: doğumhane, diyaliz, kemoterapi (eczane doğrulaması olmadan uygulama yok), nükleer tıp, palyatif bakım,
/// patoloji, kan merkezi (son kullanma ve rezervasyon), sterilizasyon (indikatör geçmeden serbest bırakma yok).
/// Klinik karar üretilmez; kayıtlar yetkili personelin girdiği bilgilerdir.
/// </summary>
public sealed class UnitsService : ServiceBase
{
    private readonly PatientService _patients;
    public UnitsService(Db db, AuditService audit, PatientService patients) : base(db, audit) { _patients = patients; }

    public static readonly string[] UnitKinds = { "delivery", "dialysis", "chemo", "nuclear", "palliative", "pathology", "blood", "sterilization" };

    public static bool HasAssignedUnit(string org,string spec,string role) => UnitKinds.Any(k=>Matches(k,org,spec,role));
    private static bool Matches(string kind,string org,string spec,string role) => kind switch {
      "delivery"=>org=="SVC-DOGH" || spec=="KAD" && role is "DOCTOR" or "SURGEON",
      "dialysis"=>org=="SVC-DIY" || spec=="NEF" && role=="DOCTOR",
      "chemo"=>org=="SVC-KEM" || role=="PHARMACIST",
      "nuclear"=>org=="SVC-NUK", "palliative"=>org=="SVC-PAL", "pathology"=>org=="SVC-PAT", "blood"=>org=="SVC-KAN", "sterilization"=>org=="SVC-STER", _=>false };
    public static bool CanAccessUnit(UserContext ctx,string kind) => Scope.FullClinical(ctx) || Matches(kind,ctx.OrgUnitCode,ctx.SpecialtyCode,ctx.RoleCode);
    private static void CheckUnit(UserContext ctx,string kind) { if(!CanAccessUnit(ctx,kind)) throw new ForbiddenException("units."+kind); }
    public DataTable List(UserContext ctx, string kind, int top = 100000, ListPageRequest pageRequest = null, string search = null)
    {
        Require(ctx, "units.view");
        CheckUnit(ctx,kind);
        var sql = kind switch
        {
            "delivery" => @"SELECT TOP (@top) x.Id, x.PlannedAt, x.Status, x.GestationWeeks, x.DeliveryType, x.DeliveredAt, x.BabyWeightGr, x.Apgar1, x.Apgar5, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, d.FirstName+N' '+d.LastName DoctorName
FROM dbo.DeliveryRecords x JOIN dbo.Patients p ON p.Id=x.PatientId JOIN dbo.Staff d ON d.Id=x.DoctorId ORDER BY x.PlannedAt DESC",
            "dialysis" => @"SELECT TOP (@top) x.Id, x.PlannedAt, x.MachineNo, x.DurationMin, x.PreWeightKg, x.PostWeightKg, x.Status, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, n.FirstName+N' '+n.LastName NurseName
FROM dbo.DialysisSessions x JOIN dbo.Patients p ON p.Id=x.PatientId JOIN dbo.Staff n ON n.Id=x.NurseId ORDER BY x.PlannedAt DESC",
            "chemo" => @"SELECT TOP (@top) x.Id, x.PlannedAt, x.ProtocolName, x.CycleNo, x.Chair, x.PharmacyVerified, x.Status, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, d.FirstName+N' '+d.LastName DoctorName
FROM dbo.ChemoSessions x JOIN dbo.Patients p ON p.Id=x.PatientId JOIN dbo.Staff d ON d.Id=x.OncologistId ORDER BY x.PlannedAt DESC",
            "nuclear" => @"SELECT TOP (@top) x.Id, x.PlannedAt, x.StudyType, x.Radiopharmaceutical, x.RecordedActivityMBq, x.Status, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, r.FirstName+N' '+r.LastName Responsible
FROM dbo.NuclearMedicineStudies x JOIN dbo.Patients p ON p.Id=x.PatientId JOIN dbo.Staff r ON r.Id=x.ResponsibleId ORDER BY x.PlannedAt DESC",
            "palliative" => @"SELECT TOP (@top) x.Id, x.ReviewDate, x.Goals, x.PainScore, x.FamilyMeetingAt, x.Status, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, d.FirstName+N' '+d.LastName DoctorName
FROM dbo.PalliativeCarePlans x JOIN dbo.Patients p ON p.Id=x.PatientId JOIN dbo.Staff d ON d.Id=x.DoctorId ORDER BY x.ReviewDate",
            "pathology" => @"SELECT TOP (@top) x.Id, x.SpecimenNo, x.ReceivedAt, x.SpecimenType, x.Status, x.ReportedAt, x.Diagnosis, p.PatientNo, p.FirstName+N' '+p.LastName PatientName
FROM dbo.PathologySpecimens x JOIN dbo.Patients p ON p.Id=x.PatientId ORDER BY x.ReceivedAt DESC",
            "blood" => @"SELECT TOP (@top) x.Id, x.UnitNo, x.ProductType, x.BloodGroup, x.VolumeMl, x.CollectedAt, x.ExpiresAt, x.Status, x.CrossmatchNote, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName
FROM dbo.BloodProducts x LEFT JOIN dbo.Patients p ON p.Id=x.ReservedForPatientId ORDER BY x.ExpiresAt",
            "sterilization" => @"SELECT TOP (@top) x.Id, x.BatchNo, x.SetNames, x.Method, x.Autoclave, x.StartedAt, x.CompletedAt, x.IndicatorResult, x.Status, o.FirstName+N' '+o.LastName Operator
FROM dbo.SterilizationBatches x JOIN dbo.Staff o ON o.Id=x.OperatorId ORDER BY ISNULL(x.StartedAt,'9999-12-31') DESC",
            _ => throw new ValidationException("err.validation", "Kind")
        };
        var columns = kind switch { "delivery" or "dialysis" or "chemo" or "nuclear" => "PlannedAt", "pathology" => "ReceivedAt", _ => "" };
        var order = kind switch { "palliative" => "ReviewDate", "pathology" => "ReceivedAt DESC", "blood" => "ExpiresAt", "sterilization" => "StartedAt DESC", _ => "PlannedAt DESC" };
        string filter = kind == "sterilization" ? "(@search IS NULL OR CHARINDEX(@search, Status COLLATE Turkish_100_CI_AS)>0)" : "(@search IS NULL OR CHARINDEX(@search, Status COLLATE Turkish_100_CI_AS)>0 OR CHARINDEX(@search, PatientName COLLATE Turkish_100_CI_AS)>0 OR CHARINDEX(@search, PatientNo COLLATE Turkish_100_CI_AS)>0)";
        return ListPaging.Read(Db, sql, new { top, search = string.IsNullOrWhiteSpace(search) ? null : search.Trim() }, pageRequest, columns, order, kind is not ("palliative" or "sterilization"), filter);
    }

    public dynamic Counters(UserContext ctx)
    {
        Require(ctx, "units.view");
        return Db.One<dynamic>(@"SELECT
 (SELECT COUNT(*) FROM dbo.DeliveryRecords WHERE Status IN (N'Planned',N'InLabor')) Delivery,
 (SELECT COUNT(*) FROM dbo.DialysisSessions WHERE Status=N'Planned' AND PlannedAt < DATEADD(day,1,CAST(SYSUTCDATETIME() AS date))) Dialysis,
 (SELECT COUNT(*) FROM dbo.ChemoSessions WHERE Status IN (N'Planned',N'Verified')) Chemo,
 (SELECT COUNT(*) FROM dbo.NuclearMedicineStudies WHERE Status IN (N'Planned',N'Injected',N'Imaged')) Nuclear,
 (SELECT COUNT(*) FROM dbo.PalliativeCarePlans WHERE Status<>N'Closed') Palliative,
 (SELECT COUNT(*) FROM dbo.PathologySpecimens WHERE Status NOT IN (N'Reported',N'Rejected')) Pathology,
 (SELECT COUNT(*) FROM dbo.BloodProducts WHERE Status=N'Available') BloodAvailable,
 (SELECT COUNT(*) FROM dbo.BloodProducts WHERE Status=N'Available' AND ExpiresAt <= DATEADD(day,3,CAST(SYSUTCDATETIME() AS date))) BloodExpiring,
 (SELECT COUNT(*) FROM dbo.SterilizationBatches WHERE Status IN (N'Washing',N'Packing',N'Sterilizing')) Sterilization");
    }

    private void Clinical(UserContext ctx, int patientId, string perm = "units.create")
    {
        Require(ctx, perm, "Patient", patientId);
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Patients WHERE Id=@patientId", new { patientId }) == 0) throw new NotFoundException();
    }

    // Doğumhane
    public int PlanDelivery(UserContext ctx, int patientId, int doctorId, int? midwifeId, int gestationWeeks, DateTime plannedUtc)
    {
        CheckUnit(ctx,"delivery");
        Clinical(ctx, patientId);
        if (Db.Scalar<string>("SELECT Gender FROM dbo.Patients WHERE Id=@patientId", new { patientId }) != "F") throw new ValidationException("err.validation", "PatientId");
        if (gestationWeeks is < 20 or > 44) throw new ValidationException("err.validation", "GestationWeeks");
        var id = Db.Scalar<int>("INSERT dbo.DeliveryRecords(PatientId,DoctorId,MidwifeId,GestationWeeks,Status,PlannedAt) OUTPUT INSERTED.Id VALUES(@patientId,@doctorId,@midwifeId,@gestationWeeks,N'Planned',@plannedUtc)",
            new { patientId, doctorId, midwifeId, gestationWeeks, plannedUtc });
        Audit.Write(ctx, "PlanDelivery", "Delivery", id);
        return id;
    }

    public void RecordDelivery(UserContext ctx, int id, string type, int weightGr, int apgar1, int apgar5, string note)
    {
        CheckUnit(ctx,"delivery");
        Require(ctx, "units.edit", "Delivery", id);
        if (type is not ("Vaginal" or "Cesarean") || weightGr is < 300 or > 6500 || apgar1 is < 0 or > 10 || apgar5 is < 0 or > 10) throw new ValidationException();
        if (Db.Exec(@"UPDATE dbo.DeliveryRecords SET Status=N'Delivered', DeliveryType=@type, DeliveredAt=SYSUTCDATETIME(), BabyWeightGr=@weightGr, Apgar1=@apgar1, Apgar5=@apgar5, Note=@note
WHERE Id=@id AND Status IN (N'Planned',N'InLabor')", new { id, type, weightGr, apgar1, apgar5, note }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "RecordDelivery", "Delivery", id);
    }

    // Diyaliz
    public int PlanDialysis(UserContext ctx, int patientId, string machineNo, int nurseId, DateTime plannedUtc, int durationMin)
    {
        CheckUnit(ctx,"dialysis");
        Clinical(ctx, patientId);
        if (string.IsNullOrWhiteSpace(machineNo) || durationMin is < 60 or > 480) throw new ValidationException();
        if (Db.Scalar<int>(@"SELECT COUNT(*) FROM dbo.DialysisSessions WHERE MachineNo=@machineNo AND Status IN (N'Planned',N'InProgress')
AND PlannedAt < DATEADD(minute,@durationMin,@plannedUtc) AND DATEADD(minute,DurationMin,PlannedAt) > @plannedUtc", new { machineNo, plannedUtc, durationMin }) > 0) throw new MedoraException("err.orConflict");
        var id = Db.Scalar<int>("INSERT dbo.DialysisSessions(PatientId,MachineNo,NurseId,PlannedAt,DurationMin,Status) OUTPUT INSERTED.Id VALUES(@patientId,@machineNo,@nurseId,@plannedUtc,@durationMin,N'Planned')",
            new { patientId, machineNo, nurseId, plannedUtc, durationMin });
        Audit.Write(ctx, "PlanDialysis", "Dialysis", id);
        return id;
    }

    public void CompleteDialysis(UserContext ctx, int id, decimal preKg, decimal postKg, string note)
    {
        CheckUnit(ctx,"dialysis");
        Require(ctx, "units.edit", "Dialysis", id);
        if (preKg is < 1 or > 400 || postKg is < 1 or > 400) throw new ValidationException();
        var pid = Db.Scalar<int?>("SELECT PatientId FROM dbo.DialysisSessions WHERE Id=@id AND Status IN (N'Planned',N'InProgress')", new { id }) ?? throw new MedoraException("err.state", "-");
        Db.Tx((c, tx) =>
        {
            c.Execute("UPDATE dbo.DialysisSessions SET Status=N'Completed', PreWeightKg=@preKg, PostWeightKg=@postKg, Note=@note WHERE Id=@id", new { id, preKg, postKg, note }, tx);
            FinanceService.AddCharge(c, tx, pid, "DIY-SEANS", null, 1, "Dialysis", id, ctx.UserId);
            Audit.Write(ctx, "CompleteDialysis", "Dialysis", id, "Success", null, c, tx);
        });
    }

    // Kemoterapi
    public int PlanChemo(UserContext ctx, int patientId, int oncologistId, string protocol, int cycle, DateTime plannedUtc, string chair)
    {
        CheckUnit(ctx,"chemo");
        Clinical(ctx, patientId);
        if (string.IsNullOrWhiteSpace(protocol) || cycle is < 1 or > 50) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.ChemoSessions(PatientId,OncologistId,ProtocolName,CycleNo,PlannedAt,Chair,Status) OUTPUT INSERTED.Id VALUES(@patientId,@oncologistId,@protocol,@cycle,@plannedUtc,@chair,N'Planned')",
            new { patientId, oncologistId, protocol, cycle, plannedUtc, chair });
        Audit.Write(ctx, "PlanChemo", "Chemo", id);
        return id;
    }

    /// <summary>Eczacı doğrulaması (pharmacy.approve). Uygulama ancak doğrulanmış seansa yapılabilir.</summary>
    public void VerifyChemo(UserContext ctx, int id)
    {
        CheckUnit(ctx,"chemo");
        Require(ctx, "pharmacy.approve", "Chemo", id);
        if (Db.Exec("UPDATE dbo.ChemoSessions SET PharmacyVerified=1, Status=N'Verified' WHERE Id=@id AND Status=N'Planned'", new { id }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "VerifyChemo", "Chemo", id);
    }

    public void AdministerChemo(UserContext ctx, int id, string note)
    {
        CheckUnit(ctx,"chemo");
        Require(ctx, "units.edit", "Chemo", id);
        var s = Db.One<(int PatientId, string Status, bool Verified)>("SELECT PatientId, Status, PharmacyVerified FROM dbo.ChemoSessions WHERE Id=@id", new { id });
        if (s.Status == null) throw new NotFoundException();
        if (!s.Verified || s.Status != "Verified") throw new MedoraException("err.state", s.Status);
        Db.Tx((c, tx) =>
        {
            c.Execute("UPDATE dbo.ChemoSessions SET Status=N'Administered', Note=@note WHERE Id=@id", new { id, note }, tx);
            FinanceService.AddCharge(c, tx, s.PatientId, "KEM-UYG", null, 1, "Chemo", id, ctx.UserId);
            Audit.Write(ctx, "AdministerChemo", "Chemo", id, "Success", null, c, tx);
        });
    }

    // Nükleer tıp
    public int PlanNuclear(UserContext ctx, int patientId, string studyType, string radiopharm, DateTime plannedUtc, int responsibleId)
    {
        CheckUnit(ctx,"nuclear");
        Clinical(ctx, patientId);
        if (string.IsNullOrWhiteSpace(studyType) || string.IsNullOrWhiteSpace(radiopharm)) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.NuclearMedicineStudies(PatientId,StudyType,Radiopharmaceutical,PlannedAt,Status,ResponsibleId) OUTPUT INSERTED.Id VALUES(@patientId,@studyType,@radiopharm,@plannedUtc,N'Planned',@responsibleId)",
            new { patientId, studyType, radiopharm, plannedUtc, responsibleId });
        Audit.Write(ctx, "PlanNuclear", "Nuclear", id);
        return id;
    }

    public void AdvanceNuclear(UserContext ctx, int id, decimal? activityMBq, string note)
    {
        CheckUnit(ctx,"nuclear");
        Require(ctx, "units.edit", "Nuclear", id);
        var st = Db.Scalar<string>("SELECT Status FROM dbo.NuclearMedicineStudies WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        var next = st switch { "Planned" => "Injected", "Injected" => "Imaged", "Imaged" => "Reported", _ => throw new MedoraException("err.state", st) };
        if (next == "Injected" && (activityMBq is null or <= 0 or > 2000)) throw new ValidationException("err.validation", "RecordedActivityMBq");
        Db.Exec("UPDATE dbo.NuclearMedicineStudies SET Status=@next, RecordedActivityMBq=ISNULL(@activityMBq,RecordedActivityMBq), Note=ISNULL(@note,Note) WHERE Id=@id", new { id, next, activityMBq, note });
        Audit.Write(ctx, "AdvanceNuclear", "Nuclear", id, "Success", next);
    }

    // Palyatif
    public int CreatePalliativePlan(UserContext ctx, int patientId, int doctorId, string goals, int? pain, DateTime reviewDate)
    {
        CheckUnit(ctx,"palliative");
        Clinical(ctx, patientId);
        if (string.IsNullOrWhiteSpace(goals) || goals.Length > 1000 || pain is < 0 or > 10) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.PalliativeCarePlans(PatientId,DoctorId,Goals,PainScore,Status,ReviewDate) OUTPUT INSERTED.Id VALUES(@patientId,@doctorId,@goals,@pain,N'Active',@reviewDate)",
            new { patientId, doctorId, goals, pain, reviewDate = reviewDate.Date });
        Audit.Write(ctx, "CreatePalliative", "Palliative", id);
        return id;
    }

    public void ReviewPalliative(UserContext ctx, int id, int? pain, DateTime? nextReview, bool close)
    {
        CheckUnit(ctx,"palliative");
        Require(ctx, "units.edit", "Palliative", id);
        if (Db.Exec("UPDATE dbo.PalliativeCarePlans SET PainScore=ISNULL(@pain,PainScore), ReviewDate=ISNULL(@nextReview,ReviewDate), Status=CASE WHEN @close=1 THEN N'Closed' ELSE N'Reviewed' END WHERE Id=@id AND Status<>N'Closed'",
            new { id, pain, nextReview = nextReview?.Date, close }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "ReviewPalliative", "Palliative", id);
    }

    // Patoloji
    public int ReceiveSpecimen(UserContext ctx, int patientId, int? surgeryId, string specimenType)
    {
        CheckUnit(ctx,"pathology");
        Clinical(ctx, patientId, "units.edit");
        if (string.IsNullOrWhiteSpace(specimenType)) throw new ValidationException();
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "PathologySpecimens", "SpecimenNo", "PAT");
            var id = c.ExecuteScalar<int>("INSERT dbo.PathologySpecimens(SpecimenNo,PatientId,SurgeryId,SpecimenType,ReceivedAt,Status) OUTPUT INSERTED.Id VALUES(@no,@patientId,@surgeryId,@specimenType,SYSUTCDATETIME(),N'Received')",
                new { no, patientId, surgeryId, specimenType }, tx);
            Audit.Write(ctx, "ReceiveSpecimen", "Pathology", id, "Success", null, c, tx);
            return id;
        });
    }

    public void ReportSpecimen(UserContext ctx, int id, string gross, string diagnosis)
    {
        CheckUnit(ctx,"pathology");
        Require(ctx, "units.approve", "Pathology", id);
        if (string.IsNullOrWhiteSpace(diagnosis)) throw new ValidationException("err.validation", "Diagnosis");
        if (Db.Exec("UPDATE dbo.PathologySpecimens SET GrossDescription=@gross, Diagnosis=@diagnosis, PathologistId=@StaffId, Status=N'Reported', ReportedAt=SYSUTCDATETIME() WHERE Id=@id AND Status NOT IN (N'Reported',N'Rejected')",
            new { id, gross, diagnosis, ctx.StaffId }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "ReportSpecimen", "Pathology", id);
    }

    // Kan merkezi
    public int AddBloodUnit(UserContext ctx, string productType, string bloodGroup, int volumeMl, DateTime collected, DateTime expires)
    {
        CheckUnit(ctx,"blood");
        Require(ctx, "units.edit", "Blood");
        if (expires.Date <= collected.Date) throw new ValidationException("err.validation", "ExpiresAt");
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "BloodProducts", "UnitNo", "KAN");
            var id = c.ExecuteScalar<int>("INSERT dbo.BloodProducts(UnitNo,ProductType,BloodGroup,VolumeMl,CollectedAt,ExpiresAt,Status) OUTPUT INSERTED.Id VALUES(@no,@productType,@bloodGroup,@volumeMl,@c1,@e1,N'Quarantine')",
                new { no, productType, bloodGroup, volumeMl, c1 = collected.Date, e1 = expires.Date }, tx);
            Audit.Write(ctx, "AddBlood", "Blood", id, "Success", null, c, tx);
            return id;
        });
    }

    /// <summary>Kan ürünü durum geçişi. Süresi geçmiş ürün rezerve/çıkış yapılamaz; çapraz uyum notu personel tarafından girilir.</summary>
    public void SetBloodStatus(UserContext ctx, int id, string status, int? patientId = null, string crossmatchNote = null)
    {
        CheckUnit(ctx,"blood");
        Require(ctx, status == "Issued" ? "units.approve" : "units.edit", "Blood", id);
        Db.Tx((c, tx) =>
        {
            var b = c.QueryFirstOrDefault<(string Status, DateTime ExpiresAt, int? ReservedForPatientId)>("SELECT Status, ExpiresAt, ReservedForPatientId FROM dbo.BloodProducts WITH (UPDLOCK) WHERE Id=@id", new { id }, tx);
            if (b.Status == null) throw new NotFoundException();
            if (status is "Reserved" or "Issued" && b.ExpiresAt.Date < DateTime.UtcNow.Date) throw new MedoraException("err.state", "Expired");
            var ok = (b.Status, status) switch
            {
                ("Quarantine", "Available") => true,
                ("Available", "Reserved") => patientId.HasValue && !string.IsNullOrWhiteSpace(crossmatchNote),
                ("Reserved", "Issued") => b.ReservedForPatientId.HasValue && (!patientId.HasValue || patientId == b.ReservedForPatientId),
                ("Reserved", "Available") => true,
                (_, "Discarded") => b.Status != "Issued",
                (_, "Expired") => b.Status != "Issued",
                _ => false
            };
            if (!ok) throw new MedoraException("err.state", b.Status);
            c.Execute("UPDATE dbo.BloodProducts SET Status=@status, ReservedForPatientId=CASE WHEN @status IN (N'Reserved',N'Issued') THEN CASE WHEN @status=N'Issued' THEN ReservedForPatientId ELSE @patientId END ELSE NULL END, CrossmatchNote=ISNULL(@crossmatchNote,CrossmatchNote), UpdatedAt=SYSUTCDATETIME() WHERE Id=@id",
                new { id, status, patientId, crossmatchNote }, tx);
            Audit.Write(ctx, "BloodStatus", "Blood", id, "Success", status, c, tx);
        });
    }

    public int ExpireBloodUnits() => Db.Exec("UPDATE dbo.BloodProducts SET Status=N'Expired', UpdatedAt=SYSUTCDATETIME() WHERE Status IN (N'Quarantine',N'Available',N'Reserved') AND ExpiresAt < CAST(SYSUTCDATETIME() AS date)");

    // Sterilizasyon
    public int StartSterilization(UserContext ctx, string sets, string method, string autoclave)
    {
        CheckUnit(ctx,"sterilization");
        Require(ctx, "units.edit", "Sterilization");
        if (string.IsNullOrWhiteSpace(sets) || method is not ("Steam" or "Plasma" or "EtO") || string.IsNullOrWhiteSpace(autoclave)) throw new ValidationException();
        if (ctx.StaffId == null) throw new ForbiddenException("units.edit");
        return Db.Tx((c, tx) =>
        {
            var no = NextNumber(c, tx, "SterilizationBatches", "BatchNo", "STR");
            var id = c.ExecuteScalar<int>("INSERT dbo.SterilizationBatches(BatchNo,SetNames,Method,Autoclave,StartedAt,Status,OperatorId) OUTPUT INSERTED.Id VALUES(@no,@sets,@method,@autoclave,SYSUTCDATETIME(),N'Washing',@StaffId)",
                new { no, sets, method, autoclave, ctx.StaffId }, tx);
            Audit.Write(ctx, "StartSterilization", "Sterilization", id, "Success", null, c, tx);
            return id;
        });
    }

    public void AdvanceSterilization(UserContext ctx, int id, string indicatorResult = null)
    {
        CheckUnit(ctx,"sterilization");
        Require(ctx, "units.edit", "Sterilization", id);
        var st = Db.Scalar<string>("SELECT Status FROM dbo.SterilizationBatches WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        if (st == "Sterilizing")
        {
            if (indicatorResult is not ("Pass" or "Fail")) throw new ValidationException("err.validation", "IndicatorResult");
            // indikatör başarısızsa parti geri çağrılır, serbest bırakılamaz
            Db.Exec("UPDATE dbo.SterilizationBatches SET IndicatorResult=@indicatorResult, CompletedAt=SYSUTCDATETIME(), Status=CASE WHEN @indicatorResult=N'Pass' THEN N'Released' ELSE N'Recalled' END WHERE Id=@id",
                new { id, indicatorResult });
        }
        else
        {
            var next = st switch { "Washing" => "Packing", "Packing" => "Sterilizing", _ => throw new MedoraException("err.state", st) };
            Db.Exec("UPDATE dbo.SterilizationBatches SET Status=@next WHERE Id=@id", new { id, next });
        }
        Audit.Write(ctx, "AdvanceSterilization", "Sterilization", id);
    }
}
