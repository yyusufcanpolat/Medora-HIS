using System.Data;
using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

/// <summary>
/// Yataklı servis (yatak panosu, yatış, nakil, taburcu, yoğun bakım gözlemi), acil servis (triyaj, hekim atama, sonuçlandırma)
/// ve ameliyathane (salon çakışma kontrolü, güvenli cerrahi kontrol listesi, durum akışı).
/// </summary>
public sealed class OperationsService : ServiceBase
{
    private readonly PatientService _patients;
    public OperationsService(Db db, AuditService audit, PatientService patients) : base(db, audit) { _patients = patients; }

    // ---------------- Yatak ve yatış ----------------
    public DataTable Wards(UserContext ctx)
    {
        Require(ctx, "inpatient.view");
        return Db.Table(@"SELECT w.Id, w.Code, w.Name, w.WardType, w.Floor, COUNT(b.Id) Beds,
 SUM(CASE WHEN b.Status=N'Occupied' THEN 1 ELSE 0 END) Occupied, SUM(CASE WHEN b.Status=N'Available' THEN 1 ELSE 0 END) Available,
 SUM(CASE WHEN b.Status=N'Cleaning' THEN 1 ELSE 0 END) Cleaning
FROM dbo.Wards w LEFT JOIN dbo.Beds b ON b.WardId=w.Id WHERE w.IsActive=1 GROUP BY w.Id, w.Code, w.Name, w.WardType, w.Floor ORDER BY w.Floor, w.Code");
    }

    public DataTable BedBoard(UserContext ctx, int? wardId, ListPageRequest pageRequest = null, string search = null, string status = null)
    {
        Require(ctx, "inpatient.view");
        return ListPaging.Read(Db, @"SELECT b.Id, w.Code WardCode, w.Name WardName, w.WardType, b.RoomNo, b.BedNo, b.Status, a.Id AdmissionId, a.AdmittedAt,
 p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, d.FirstName+N' '+d.LastName DoctorName, b.RowVer
FROM dbo.Beds b JOIN dbo.Wards w ON w.Id=b.WardId
LEFT JOIN dbo.Admissions a ON a.BedId=b.Id AND a.Status=N'Active' LEFT JOIN dbo.Patients p ON p.Id=a.PatientId LEFT JOIN dbo.Staff d ON d.Id=a.DoctorId
WHERE (@wardId IS NULL OR b.WardId=@wardId) ORDER BY w.Code, b.RoomNo, b.BedNo", new { wardId, search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(), status }, pageRequest, "", "WardCode, RoomNo, BedNo", false,
            "(@status IS NULL OR Status=@status) AND (@search IS NULL OR CHARINDEX(@search, WardCode COLLATE Turkish_100_CI_AS)>0 OR CHARINDEX(@search, WardName COLLATE Turkish_100_CI_AS)>0 OR CHARINDEX(@search, PatientName COLLATE Turkish_100_CI_AS)>0 OR CHARINDEX(@search, PatientNo COLLATE Turkish_100_CI_AS)>0 OR CHARINDEX(@search, RoomNo COLLATE Turkish_100_CI_AS)>0)");
    }

    /// <summary>Yatış: yatak ve hasta UPDLOCK ile kilitlenir; filtreli benzersiz indeksler eşzamanlı çifte atamayı veritabanında da engeller.</summary>
    public int Admit(UserContext ctx, int patientId, int bedId, int doctorId, string source, string reason)
    {
        Require(ctx, "inpatient.create", "Patient", patientId);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500) throw new ValidationException("err.validation", "Reason");
        if (source is not ("Outpatient" or "Emergency" or "Surgery" or "Transfer")) throw new ValidationException("err.validation", "Source");
        try
        {
            return Db.Tx((c, tx) => AdmitCore(ctx, c, tx, patientId, bedId, doctorId, source, reason));
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex))
        {
            throw ex.Message.Contains("UX_Adm_ActivePatient") ? new MedoraException("err.patientAdmitted") : new MedoraException("err.bedTaken");
        }
    }

    internal int AdmitCore(UserContext ctx, SqlConnection c, SqlTransaction tx, int patientId, int bedId, int doctorId, string source, string reason)
    {
        var bed = c.ExecuteScalar<string>("SELECT Status FROM dbo.Beds WITH (UPDLOCK, HOLDLOCK) WHERE Id=@bedId", new { bedId }, tx) ?? throw new NotFoundException();
        if (bed != "Available" && bed != "Reserved") throw new MedoraException("err.bedTaken");
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Admissions WITH (UPDLOCK, HOLDLOCK) WHERE PatientId=@patientId AND Status=N'Active'", new { patientId }, tx) > 0) throw new MedoraException("err.patientAdmitted");
        var spec = c.ExecuteScalar<int?>("SELECT SpecialtyId FROM dbo.Staff WHERE Id=@doctorId AND StaffType=N'Doctor' AND Status=N'Active'", new { doctorId }, tx) ?? throw new ValidationException("err.validation", "DoctorId");
        var id = c.ExecuteScalar<int>(@"INSERT dbo.Admissions(PatientId,BedId,DoctorId,SpecialtyId,Source,Reason,AdmittedAt) OUTPUT INSERTED.Id VALUES(@patientId,@bedId,@doctorId,@spec,@source,@reason,SYSUTCDATETIME())",
            new { patientId, bedId, doctorId, spec, source, reason }, tx);
        c.Execute("UPDATE dbo.Beds SET Status=N'Occupied' WHERE Id=@bedId", new { bedId }, tx);
        Audit.Write(ctx, "Admit", "Admission", id, "Success", "bed=" + bedId, c, tx);
        return id;
    }

    public void TransferBed(UserContext ctx, int admissionId, int toBedId, string reason)
    {
        Require(ctx, "inpatient.edit", "Admission", admissionId);
        try
        {
            Db.Tx((c, tx) =>
            {
                var a = c.QueryFirstOrDefault<(int BedId, string Status)>("SELECT BedId, Status FROM dbo.Admissions WITH (UPDLOCK) WHERE Id=@admissionId", new { admissionId }, tx);
                if (a.Status == null) throw new NotFoundException();
                if (a.Status != "Active") throw new MedoraException("err.state", a.Status);
                if (a.BedId == toBedId) throw new ValidationException("err.validation", "ToBedId");
                var st = c.ExecuteScalar<string>("SELECT Status FROM dbo.Beds WITH (UPDLOCK, HOLDLOCK) WHERE Id=@toBedId", new { toBedId }, tx) ?? throw new NotFoundException();
                if (st != "Available") throw new MedoraException("err.bedTaken");
                c.Execute("UPDATE dbo.Admissions SET BedId=@toBedId WHERE Id=@admissionId", new { toBedId, admissionId }, tx);
                c.Execute("UPDATE dbo.Beds SET Status=N'Cleaning' WHERE Id=@b", new { b = a.BedId }, tx);
                c.Execute("UPDATE dbo.Beds SET Status=N'Occupied' WHERE Id=@toBedId", new { toBedId }, tx);
                c.Execute("INSERT dbo.BedTransfers(AdmissionId,FromBedId,ToBedId,Reason,ByUserId) VALUES(@admissionId,@f,@toBedId,@reason,@UserId)", new { admissionId, f = a.BedId, toBedId, reason, ctx.UserId }, tx);
                CreateBedCleaning(c, tx, a.BedId);
                Audit.Write(ctx, "TransferBed", "Admission", admissionId, "Success", $"{a.BedId}->{toBedId}", c, tx);
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.bedTaken"); }
    }

    private static void CreateBedCleaning(SqlConnection c, SqlTransaction tx, int bedId)
    {
        var cleaner = c.ExecuteScalar<int?>(@"SELECT TOP 1 s.Id FROM dbo.Staff s JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId WHERE o.Code=N'ADM-TEM' AND s.Status=N'Active' ORDER BY NEWID()", transaction: tx);
        if (cleaner == null) return;
        c.Execute(@"INSERT dbo.CleaningTasks(Area,TaskType,PlannedAt,AssignedStaffId,BedId,Status)
SELECT w.Name+N' / Oda '+b.RoomNo+N' Yatak '+b.BedNo, N'BedTurnover', SYSUTCDATETIME(), @cleaner, b.Id, N'Planned' FROM dbo.Beds b JOIN dbo.Wards w ON w.Id=b.WardId WHERE b.Id=@bedId", new { cleaner, bedId }, tx);
    }

    /// <summary>Taburcu: yatış günü kadar yatak ücreti faturalanır, yatak temizliğe alınır (temizlik görevi açılır).</summary>
    public void Discharge(UserContext ctx, int admissionId, string summary)
    {
        Require(ctx, "inpatient.edit", "Admission", admissionId);
        if (string.IsNullOrWhiteSpace(summary) || summary.Length > 2000) throw new ValidationException("err.validation", "DischargeSummary");
        if (ctx.StaffType != "Doctor" && !ctx.IsSuperAdmin) throw new ForbiddenException("inpatient.edit");
        Db.Tx((c, tx) =>
        {
            var a = c.QueryFirstOrDefault<(int PatientId, int BedId, string Status, DateTime AdmittedAt, string WardType)>(@"SELECT a.PatientId, a.BedId, a.Status, a.AdmittedAt, w.WardType FROM dbo.Admissions a WITH (UPDLOCK)
JOIN dbo.Beds b ON b.Id=a.BedId JOIN dbo.Wards w ON w.Id=b.WardId WHERE a.Id=@admissionId", new { admissionId }, tx);
            if (a.Status == null) throw new NotFoundException();
            if (a.Status != "Active") throw new MedoraException("err.state", a.Status);
            c.Execute("UPDATE dbo.Admissions SET Status=N'Discharged', DischargedAt=SYSUTCDATETIME(), DischargeSummary=@summary WHERE Id=@admissionId", new { summary, admissionId }, tx);
            c.Execute("UPDATE dbo.Beds SET Status=N'Cleaning' WHERE Id=@b", new { b = a.BedId }, tx);
            CreateBedCleaning(c, tx, a.BedId);
            var days = Math.Max(1, (int)Math.Ceiling((DateTime.UtcNow - a.AdmittedAt).TotalDays));
            var tariff = a.WardType is "ICU" or "NICU" or "CCU" or "PICU" ? "YAT-YB" : "YAT-GUN";
            FinanceService.AddCharge(c, tx, a.PatientId, tariff, null, Math.Min(days, 365), "Admission", admissionId, ctx.UserId);
            Audit.Write(ctx, "Discharge", "Admission", admissionId, "Success", "days=" + days + "; billedDays=" + Math.Min(days,365), c, tx);
        });
    }

    public void SetBedStatus(UserContext ctx, int bedId, string status)
    {
        Require(ctx, "inpatient.edit", "Bed", bedId);
        if (status is not ("Available" or "Reserved" or "Cleaning" or "OutOfService")) throw new ValidationException("err.validation", "Status");
        var n = Db.Exec("UPDATE dbo.Beds SET Status=@status WHERE Id=@bedId AND Status<>N'Occupied' AND NOT EXISTS (SELECT 1 FROM dbo.Admissions WHERE BedId=@bedId AND Status=N'Active')", new { bedId, status });
        if (n == 0) throw new MedoraException("err.bedTaken");
        Audit.Write(ctx, "SetBedStatus", "Bed", bedId, "Success", status);
    }

    public DataTable ActiveAdmissions(UserContext ctx, int? wardId = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "inpatient.view");
        var scope = Scope.FullClinical(ctx) || ctx.RoleCode is "HEAD_NURSE" ? "1=1" : Scope.ClinicalPredicate(ctx, "p");
        return ListPaging.Read(Db, $@"SELECT a.Id, a.AdmittedAt, a.Source, a.Reason, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, w.Name WardName, b.RoomNo, b.BedNo,
 d.FirstName+N' '+d.LastName DoctorName, DATEDIFF(day,a.AdmittedAt,SYSUTCDATETIME()) Days
FROM dbo.Admissions a JOIN dbo.Patients p ON p.Id=a.PatientId JOIN dbo.Beds b ON b.Id=a.BedId JOIN dbo.Wards w ON w.Id=b.WardId JOIN dbo.Staff d ON d.Id=a.DoctorId
WHERE a.Status=N'Active' AND (@wardId IS NULL OR w.Id=@wardId) AND {scope} ORDER BY w.Code, b.RoomNo", Scope.With(ctx, new { wardId }), pageRequest, "", "WardName, RoomNo, BedNo", false);
    }

    public int AddIcuObservation(UserContext ctx, int admissionId, int? pulse, int? sys, int? dia, int? spo2, int? gcs, string vent, int? fin, int? fout, string note)
    {
        Require(ctx, "inpatient.edit", "Admission", admissionId);
        if (ctx.StaffId == null) throw new ForbiddenException("inpatient.edit");
        if (gcs is < 3 or > 15 || spo2 is < 40 or > 100 || pulse is < 20 or > 250) throw new ValidationException();
        var pid = Db.Scalar<int?>("SELECT PatientId FROM dbo.Admissions WHERE Id=@admissionId AND Status=N'Active'", new { admissionId }) ?? throw new NotFoundException();
        _patients.EnsureClinical(ctx, pid);
        var id = Db.Scalar<int>(@"INSERT dbo.IcuObservations(AdmissionId,At,Pulse,Systolic,Diastolic,SpO2,Gcs,VentilationMode,FluidInMl,FluidOutMl,Note,RecordedBy) OUTPUT INSERTED.Id
VALUES(@admissionId,SYSUTCDATETIME(),@pulse,@sys,@dia,@spo2,@gcs,@vent,@fin,@fout,@note,@StaffId)", new { admissionId, pulse, sys, dia, spo2, gcs, vent, fin, fout, note, ctx.StaffId });
        Audit.Write(ctx, "IcuObservation", "Admission", admissionId);
        return id;
    }

    public DataTable IcuObservations(UserContext ctx, int admissionId)
    {
        Require(ctx, "inpatient.view", "Admission", admissionId);
        var pid = Db.Scalar<int?>("SELECT PatientId FROM dbo.Admissions WHERE Id=@admissionId", new { admissionId }) ?? throw new NotFoundException();
        _patients.EnsureClinical(ctx, pid);
        return Db.Table("SELECT At, Pulse, Systolic, Diastolic, SpO2, Gcs, VentilationMode, FluidInMl, FluidOutMl, Note FROM dbo.IcuObservations WHERE AdmissionId=@admissionId ORDER BY At DESC", new { admissionId });
    }

    // ---------------- Acil servis ----------------
    public int RegisterEmergency(UserContext ctx, int patientId, string arrivalMode, string triage, string complaint)
    {
        Require(ctx, "emergency.create", "Patient", patientId);
        if (arrivalMode is not ("WalkIn" or "Ambulance" or "Referral") || triage is not ("Red" or "Yellow" or "Green") || string.IsNullOrWhiteSpace(complaint) || complaint.Length > 500)
            throw new ValidationException("err.validation", "Triage", "Complaint");
        var id = Db.Tx((c,tx) =>
        {
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Patients WITH(UPDLOCK,HOLDLOCK) WHERE Id=@patientId AND IsActive=1",new {patientId},tx)!=1) throw new NotFoundException();
            var active=c.QueryFirstOrDefault<(int Id,string ArrivalMode,string TriageCategory,string Complaint)>("SELECT TOP 1 Id,ArrivalMode,TriageCategory,Complaint FROM dbo.EmergencyVisits WITH(UPDLOCK,HOLDLOCK) WHERE PatientId=@patientId AND Status IN (N'Waiting',N'InTreatment',N'Observation') ORDER BY Id DESC",new {patientId},tx);
            if (active.Id!=0)
            {
                // An exact retry is permitted only when the original clinical acceptance has no charge.
                if (active.ArrivalMode==arrivalMode && active.TriageCategory==triage && active.Complaint==complaint && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.InvoiceLines WHERE RefType=N'Emergency' AND RefId=@Id",new {active.Id},tx)==0) return active.Id;
                throw new MedoraException("err.duplicate");
            }
            var visit=c.ExecuteScalar<int>("INSERT dbo.EmergencyVisits(PatientId,ArrivedAt,ArrivalMode,TriageCategory,Complaint) OUTPUT INSERTED.Id VALUES(@patientId,SYSUTCDATETIME(),@arrivalMode,@triage,@complaint)",new {patientId,arrivalMode,triage,complaint},tx);
            Audit.Write(ctx,"RegisterER","Emergency",visit,"Success",triage,c,tx);
            return visit;
        });
        try { Db.Tx((c, tx) => { c.ExecuteScalar<int>("SELECT Id FROM dbo.EmergencyVisits WITH(UPDLOCK,HOLDLOCK) WHERE Id=@id",new {id},tx); FinanceService.AddCharge(c, tx, patientId, "ACL-MUA", null, 1, "Emergency", id, ctx.UserId); }); }
        catch(Exception ex) { Audit.Error("Emergency.Charge",ex,ctx.UserId); throw new MedoraException("err.emergency.chargePending",id); }
        return id;
    }

    public DataTable EmergencyBoard(UserContext ctx, bool activeOnly = true, ListPageRequest pageRequest = null)
    {
        Require(ctx, "emergency.view");
        return ListPaging.Read(Db, @"SELECT e.Id, e.ArrivedAt, e.ArrivalMode, e.TriageCategory, e.Complaint, e.Status, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName,
 DATEDIFF(minute,e.ArrivedAt,SYSUTCDATETIME()) WaitMinutes, d.FirstName+N' '+d.LastName DoctorName, e.RowVer
FROM dbo.EmergencyVisits e JOIN dbo.Patients p ON p.Id=e.PatientId LEFT JOIN dbo.Staff d ON d.Id=e.DoctorId
WHERE (@activeOnly=0 OR e.Status IN (N'Waiting',N'InTreatment',N'Observation')) OR e.ArrivedAt >= DATEADD(hour,-24,SYSUTCDATETIME())
ORDER BY CASE e.TriageCategory WHEN N'Red' THEN 0 WHEN N'Yellow' THEN 1 ELSE 2 END, e.ArrivedAt", new { activeOnly }, pageRequest, "ArrivedAt TriageCategory WaitMinutes", "ArrivedAt", true);
    }

    public void TakeEmergency(UserContext ctx, int visitId)
    {
        Require(ctx, "emergency.edit", "Emergency", visitId);
        if (ctx.StaffType != "Doctor" && !ctx.IsSuperAdmin) throw new ForbiddenException("emergency.edit");
        if (Db.Exec("UPDATE dbo.EmergencyVisits SET Status=N'InTreatment', DoctorId=@StaffId WHERE Id=@visitId AND Status=N'Waiting'", new { ctx.StaffId, visitId }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "TakeER", "Emergency", visitId);
    }

    public void SetTriage(UserContext ctx, int visitId, string triage)
    {
        Require(ctx, "emergency.edit", "Emergency", visitId);
        if (triage is not ("Red" or "Yellow" or "Green")) throw new ValidationException();
        if (Db.Exec("UPDATE dbo.EmergencyVisits SET TriageCategory=@triage WHERE Id=@visitId AND Status IN (N'Waiting',N'InTreatment',N'Observation')", new { triage, visitId }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "ReTriage", "Emergency", visitId, "Success", triage);
    }

    /// <summary>Acil sonuçlandırma: gözlem, taburcu, sevk veya yatış (yatışta yatak ataması aynı transaction'da yapılır).</summary>
    public void Disposition(UserContext ctx, int visitId, string disposition, string note, int? bedId = null)
    {
        Require(ctx, "emergency.edit", "Emergency", visitId);
        if (disposition is not ("Observation" or "Discharged" or "Referred" or "Admitted")) throw new ValidationException("err.validation", "Disposition");
        if (disposition == "Admitted") Require(ctx, "inpatient.create", "Emergency", visitId);
        try
        {
            Db.Tx((c, tx) =>
            {
                var v = c.QueryFirstOrDefault<(int PatientId, string Status, int? DoctorId)>("SELECT PatientId, Status, DoctorId FROM dbo.EmergencyVisits WITH (UPDLOCK) WHERE Id=@visitId", new { visitId }, tx);
                if (v.Status == null) throw new NotFoundException();
                if (v.Status is "Admitted" or "Discharged" or "Referred") throw new MedoraException("err.state", v.Status);
                int? admissionId = null;
                if (disposition == "Admitted")
                {
                    if (bedId == null) throw new ValidationException("err.validation", "BedId");
                    admissionId = AdmitCore(ctx, c, tx, v.PatientId, bedId.Value, v.DoctorId ?? ctx.StaffId ?? throw new ValidationException(), "Emergency", note ?? "Acil servisten yatış");
                }
                c.Execute("UPDATE dbo.EmergencyVisits SET Status=@disposition, DispositionNote=@note, DispositionAt=CASE WHEN @disposition=N'Observation' THEN NULL ELSE SYSUTCDATETIME() END, AdmissionId=@admissionId, DoctorId=ISNULL(DoctorId,@StaffId) WHERE Id=@visitId",
                    new { disposition, note, admissionId, visitId, ctx.StaffId }, tx);
                Audit.Write(ctx, "ERDisposition", "Emergency", visitId, "Success", disposition, c, tx);
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.bedTaken"); }
    }

    // ---------------- Ameliyathane ----------------
    public DataTable OperatingRooms() => Db.Table("SELECT Id, Name, IsActive FROM dbo.OperatingRooms ORDER BY Name");

    public DataTable SurgerySchedule(UserContext ctx, DateTime fromUtc, DateTime toUtc, int? roomId = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "surgery.view");
        return ListPaging.Read(Db, @"SELECT s.Id, s.ScheduledStart, s.ScheduledEnd, s.ActualStart, s.ActualEnd, s.Status, s.ProcedureName, s.ChecklistDone, o.Name RoomName, o.Id RoomId,
 p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, d.AcademicTitle+N' '+d.FirstName+N' '+d.LastName SurgeonName, sp.NameTr SpecTr, sp.NameEn SpecEn
FROM dbo.Surgeries s JOIN dbo.OperatingRooms o ON o.Id=s.OperatingRoomId JOIN dbo.Patients p ON p.Id=s.PatientId JOIN dbo.Staff d ON d.Id=s.SurgeonId JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId
WHERE s.ScheduledStart < @toUtc AND s.ScheduledEnd > @fromUtc AND (@roomId IS NULL OR s.OperatingRoomId=@roomId) ORDER BY o.Name, s.ScheduledStart", new { fromUtc, toUtc, roomId }, pageRequest, "ScheduledStart", "ScheduledStart", true);
    }

    public sealed record RoomSlot(DateTime StartLocal, bool Free, bool Past, string Busy);

    /// <summary>Planlama ekranı için bir günün tüm salonlarındaki ameliyatlar (yerel saat, iptaller hariç).</summary>
    public DataTable RoomDay(UserContext ctx, DateTime dayLocal)
    {
        Require(ctx, "surgery.view");
        var from = AppointmentService.ToUtc(dayLocal.Date); var to = AppointmentService.ToUtc(dayLocal.Date.AddDays(1));
        return Db.Table(@"SELECT s.Id, s.OperatingRoomId RoomId, s.ScheduledStart, s.ScheduledEnd, s.Status, s.ProcedureName, s.SurgeonId,
 COALESCE(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName SurgeonName, p.FirstName+N' '+LEFT(p.LastName,1)+N'.' PatientShort
FROM dbo.Surgeries s JOIN dbo.Staff d ON d.Id=s.SurgeonId JOIN dbo.Patients p ON p.Id=s.PatientId
WHERE s.Status<>N'Cancelled' AND s.ScheduledStart<@to AND s.ScheduledEnd>@from ORDER BY s.ScheduledStart", new { from, to });
    }

    /// <summary>Bir salonun gün içi 30 dakikalık dilimleri (08:00–20:00): boş/dolu/geçmiş.</summary>
    public List<RoomSlot> RoomAvailability(UserContext ctx, int roomId, DateTime dayLocal)
    {
        var day = RoomDay(ctx, dayLocal).AsEnumerable().Where(r => Convert.ToInt32(r["RoomId"]) == roomId)
            .Select(r => (S: AppointmentService.ToLocal((DateTime)r["ScheduledStart"]), E: AppointmentService.ToLocal((DateTime)r["ScheduledEnd"]), T: (string)r["ProcedureName"])).ToList();
        var list = new List<RoomSlot>();
        var now = AppointmentService.ToLocal(DateTime.UtcNow);
        for (var t = dayLocal.Date.AddHours(8); t < dayLocal.Date.AddHours(20); t = t.AddMinutes(30))
        {
            var hit = day.FirstOrDefault(b => b.S < t.AddMinutes(30) && b.E > t);
            list.Add(new RoomSlot(t, hit.T == null && t > now, t <= now, hit.T));
        }
        return list;
    }

    /// <summary>Planlama: aynı salonda çakışan (iptal olmayan) ameliyat varsa reddedilir. Salon satırı kilitlenerek yarış durumu önlenir.</summary>
    public int ScheduleSurgery(UserContext ctx, int patientId, int roomId, int surgeonId, int? anesthetistId, string procedureName, DateTime startUtc, DateTime endUtc, string notes = null)
    {
        Require(ctx, "surgery.create", "Patient", patientId);
        if (string.IsNullOrWhiteSpace(procedureName) || procedureName.Length > 150 || endUtc <= startUtc || (endUtc - startUtc).TotalHours > 16) throw new ValidationException("err.validation", "ProcedureName", "ScheduledEnd");
        return Db.Tx((c, tx) =>
        {
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.OperatingRooms WITH (UPDLOCK, HOLDLOCK) WHERE Id=@roomId AND IsActive=1", new { roomId }, tx) == 0) throw new NotFoundException();
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Surgeries WITH (UPDLOCK, HOLDLOCK) WHERE OperatingRoomId=@roomId AND Status<>N'Cancelled' AND ScheduledStart<@endUtc AND ScheduledEnd>@startUtc", new { roomId, startUtc, endUtc }, tx) > 0)
                throw new MedoraException("err.orConflict");
            if (c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Surgeries WITH (UPDLOCK,HOLDLOCK)
WHERE Status<>N'Cancelled' AND ScheduledStart<@endUtc AND ScheduledEnd>@startUtc
AND (PatientId=@patientId OR SurgeonId=@surgeonId OR AnesthetistId=@surgeonId OR (@anesthetistId IS NOT NULL AND (SurgeonId=@anesthetistId OR AnesthetistId=@anesthetistId)))", new { patientId, surgeonId, anesthetistId, startUtc, endUtc }, tx) > 0)
                throw new MedoraException("err.orConflict");
            var spec = c.ExecuteScalar<int?>("SELECT SpecialtyId FROM dbo.Staff WHERE Id=@surgeonId AND StaffType=N'Doctor' AND Status=N'Active'", new { surgeonId }, tx) ?? throw new ValidationException("err.validation", "SurgeonId");
            if (anesthetistId.HasValue && (anesthetistId == surgeonId || c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Staff WHERE Id=@anesthetistId AND StaffType=N'Doctor' AND Status=N'Active'", new { anesthetistId }, tx) == 0)) throw new ValidationException("err.validation", "AnesthetistId");
            var id = c.ExecuteScalar<int>(@"INSERT dbo.Surgeries(PatientId,OperatingRoomId,SurgeonId,AnesthetistId,SpecialtyId,ProcedureName,ScheduledStart,ScheduledEnd,Notes) OUTPUT INSERTED.Id
VALUES(@patientId,@roomId,@surgeonId,@anesthetistId,@spec,@procedureName,@startUtc,@endUtc,@notes)", new { patientId, roomId, surgeonId, anesthetistId, spec, procedureName, startUtc, endUtc, notes }, tx);
            Audit.Write(ctx, "ScheduleSurgery", "Surgery", id, "Success", null, c, tx);
            return id;
        });
    }

    public void CompleteChecklist(UserContext ctx, int surgeryId)
    {
        Require(ctx, "surgery.edit", "Surgery", surgeryId);
        if (Db.Exec("UPDATE dbo.Surgeries SET ChecklistDone=1, Status=CASE WHEN Status=N'Planned' THEN N'Preparing' ELSE Status END WHERE Id=@surgeryId AND Status IN (N'Planned',N'Preparing')", new { surgeryId }) == 0) throw new MedoraException("err.state", "-");
        Audit.Write(ctx, "SurgeryChecklist", "Surgery", surgeryId);
    }

    /// <summary>Durum akışı: Planned → Preparing → InProgress (kontrol listesi şart) → Completed; iptal yalnız başlamadan.</summary>
    public void SetSurgeryStatus(UserContext ctx, int surgeryId, string status)
    {
        Require(ctx, "surgery.edit", "Surgery", surgeryId);
        Db.Tx((c, tx) =>
        {
            var s = c.QueryFirstOrDefault<(string Status, bool ChecklistDone, int PatientId)>("SELECT Status, ChecklistDone, PatientId FROM dbo.Surgeries WITH (UPDLOCK) WHERE Id=@surgeryId", new { surgeryId }, tx);
            if (s.Status == null) throw new NotFoundException();
            var ok = (s.Status, status) switch
            {
                ("Planned", "Preparing") => true,
                ("Preparing", "InProgress") => s.ChecklistDone,
                ("InProgress", "Completed") => true,
                ("Planned" or "Preparing", "Cancelled") => true,
                _ => false
            };
            if (!ok) throw new MedoraException("err.state", s.Status);
            c.Execute(@"UPDATE dbo.Surgeries SET Status=@status, ActualStart=CASE WHEN @status=N'InProgress' THEN SYSUTCDATETIME() ELSE ActualStart END,
 ActualEnd=CASE WHEN @status=N'Completed' THEN SYSUTCDATETIME() ELSE ActualEnd END WHERE Id=@surgeryId", new { status, surgeryId }, tx);
            if (status == "Completed") FinanceService.AddCharge(c, tx, s.PatientId, "AML-B", null, 1, "Surgery", surgeryId, ctx.UserId);
            Audit.Write(ctx, "SurgeryStatus", "Surgery", surgeryId, "Success", status, c, tx);
        });
    }
}
