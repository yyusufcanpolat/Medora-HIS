using System.Data;
using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed class PatientInput
{
    public int Id { get; set; }
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public DateTime BirthDate { get; set; }
    public string Gender { get; set; }
    public string IdType { get; set; } = "National";
    public string IdNumber { get; set; }
    public string Phone { get; set; }
    public string Email { get; set; }
    public string City { get; set; }
    public string Address { get; set; }
    public string BloodType { get; set; }
    public int? InstitutionId { get; set; }
    public string EmergencyContact { get; set; }
    public byte[] RowVer { get; set; }
}

public sealed class PatientHeader
{
    public int Id { get; set; }
    public string PatientNo { get; set; }
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public DateTime BirthDate { get; set; }
    public string Gender { get; set; }
    public string Phone { get; set; }
    public string Email { get; set; }
    public string City { get; set; }
    public string Address { get; set; }
    public string BloodType { get; set; }
    public int? InstitutionId { get; set; }
    public string InstitutionName { get; set; }
    public string EmergencyContact { get; set; }
    public string IdType { get; set; }
    public bool IsActive { get; set; }
    public byte[] RowVer { get; set; }
    public string FullName => FirstName + " " + LastName;
    public int Age { get { var today=DateTime.Today; var years=today.Year-BirthDate.Year; return years-(BirthDate.AddYears(years).Date>today ? 1 : 0); } }
}

public sealed class PatientService : ServiceBase
{
    private readonly FileStore _files;
    private readonly FileCrypto _crypto;
    public PatientService(Db db, AuditService audit, FileStore files, FileCrypto crypto) : base(db, audit) { _files = files; _crypto = crypto; }

    private bool SeesAllDemographics(UserContext ctx) => ctx.IsSuperAdmin || ctx.Has("patients.create") || Scope.FullClinical(ctx) || ctx.Has("finance.view") || ctx.Has("complaints.view");

    public DataTable Search(UserContext ctx, string text, int page = 1, int pageSize = 50, bool includeInactive = false, string status = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "patients.view");
        pageSize = Math.Clamp(pageSize, 10, 500); page = Math.Max(1, page);
        var scope = SeesAllDemographics(ctx) ? "1=1" : Scope.ClinicalPredicate(ctx, "p");
        var dp = Scope.With(ctx, new { q = string.IsNullOrWhiteSpace(text) ? null : text.Trim(), like = "%" + text?.Trim() + "%", page, pageSize, includeInactive, status, requester=ctx.UserId });
        return ListPaging.Read(Db, $@"SELECT p.Id, p.PatientNo, p.FirstName, p.LastName, p.BirthDate, p.Gender, p.Phone, p.Email, p.City, i.Name Institution, p.IsActive,
  DATEDIFF(year, p.BirthDate, GETDATE()) - CASE WHEN DATEADD(year, DATEDIFF(year, p.BirthDate, GETDATE()), p.BirthDate) > GETDATE() THEN 1 ELSE 0 END AS Age,
  (SELECT MAX(a.StartAt) FROM dbo.Appointments a WHERE a.PatientId=p.Id) LastVisit, COUNT(*) OVER() TotalCount
FROM dbo.Patients p LEFT JOIN dbo.Institutions i ON i.Id=p.InstitutionId
WHERE ({scope}) AND (@includeInactive=1 OR p.IsActive=1) AND (@status IS NULL OR (@status=N'Active' AND p.IsActive=1) OR (@status=N'Inactive' AND p.IsActive=0))
 AND NOT EXISTS (SELECT 1 FROM dbo.PatientRemovalRequests rr WHERE rr.PatientId=p.Id AND rr.RequestedBy=@requester AND rr.Status=N'Pending')
  AND (@q IS NULL OR p.PatientNo LIKE @like OR p.FirstName+N' '+p.LastName LIKE @like OR p.LastName LIKE @like OR p.Phone LIKE @like OR p.Email LIKE @like)
ORDER BY p.Id DESC OFFSET (@page-1)*@pageSize ROWS FETCH NEXT @pageSize ROWS ONLY", dp, pageRequest, "", "Id DESC", false);
    }

    public DataTable ListAll(UserContext ctx,string text,string status, ListPageRequest pageRequest = null)
    {
        if(pageRequest != null) return Search(ctx,text,1,25,true,status,pageRequest);
        var all=Search(ctx,text,1,500,true);
        for(int page=2; all.Rows.Count > 0 && all.Rows.Count < Convert.ToInt32(all.Rows[0]["TotalCount"]);page++)
        { var next=Search(ctx,text,page,500,true); if(next.Rows.Count==0) break; all.Merge(next); }
        if(status is "Active" or "Inactive")
        { var filtered=all.Clone(); foreach(DataRow r in all.Rows) if((bool)r["IsActive"]==(status=="Active")) filtered.ImportRow(r); return filtered; }
        return all;
    }

    public void RequestRemoval(UserContext ctx,int id,string reason)
    {
        Require(ctx,"patients.delete","Patient",id); Get(ctx,id);
        if(string.IsNullOrWhiteSpace(reason)||reason.Length>300) throw new ValidationException();
        Db.Tx((c,tx)=> {
            if(c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.PatientRemovalRequests WITH (UPDLOCK,HOLDLOCK) WHERE PatientId=@id AND Status=N'Pending'",new {id},tx)>0) throw new MedoraException("err.duplicate");
            var request=c.ExecuteScalar<int>("INSERT dbo.PatientRemovalRequests(PatientId,RequestedBy,Reason) OUTPUT INSERTED.Id VALUES(@id,@by,@reason)",new {id,by=ctx.UserId,reason},tx);
            c.Execute(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId,DedupKey)
 SELECT u.Id,N'PatientRemoval',N'Hasta arşivleme onayı bekliyor',N'Patient archive approval pending',N'PatientRemoval',@request,CONCAT(N'patient-removal-',@request) FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId WHERE u.IsActive=1 AND (u.IsSuperAdmin=1 OR r.Code=N'IT_MANAGER') AND u.Id<>@by",new {request,by=ctx.UserId},tx);
            Audit.Write(ctx,"RequestPatientRemoval","Patient",id,"Success",request.ToString(),c,tx);
        });
    }
    public DataTable RemovalRequests(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx,"accounts.approve");
        if(!ctx.IsSuperAdmin && ctx.RoleCode!="IT_MANAGER") throw new ForbiddenException("accounts.approve");
        return ListPaging.Read(Db, "SELECT r.Id,p.PatientNo,p.FirstName+N' '+p.LastName PatientName,r.Status,r.Reason,r.RequestedAt,u.Username Requester,d.Username DecidedBy,r.DecidedAt FROM dbo.PatientRemovalRequests r JOIN dbo.Patients p ON p.Id=r.PatientId JOIN dbo.Users u ON u.Id=r.RequestedBy LEFT JOIN dbo.Users d ON d.Id=r.DecidedBy ORDER BY r.RequestedAt DESC", null, pageRequest, "RequestedAt", "RequestedAt DESC", true);
    }
    public void DecideRemoval(UserContext ctx,int id,bool approve)
    {
        Require(ctx,"accounts.approve");
        if(!ctx.IsSuperAdmin && ctx.RoleCode!="IT_MANAGER") throw new ForbiddenException("accounts.approve");
        Db.Tx((c,tx)=> {
            var r=c.QueryFirstOrDefault<(int PatientId,int RequestedBy)>("SELECT PatientId,RequestedBy FROM dbo.PatientRemovalRequests WITH (UPDLOCK) WHERE Id=@id AND Status=N'Pending'",new {id},tx);
            if(r.PatientId==0) throw new NotFoundException();
            if(r.RequestedBy==ctx.UserId && !ctx.IsSuperAdmin) throw new MedoraException("err.sameApprover");
            if(approve) c.Execute("UPDATE dbo.Patients SET IsActive=0 WHERE Id=@p; UPDATE dbo.Users SET IsActive=0 WHERE PatientId=@p; UPDATE dbo.Sessions SET EndedAt=SYSUTCDATETIME(),EndReason=N'PatientArchived' WHERE EndedAt IS NULL AND UserId IN (SELECT Id FROM dbo.Users WHERE PatientId=@p);",new {p=r.PatientId},tx);
            c.Execute("UPDATE dbo.PatientRemovalRequests SET Status=@st,DecidedBy=@by,DecidedAt=SYSUTCDATETIME() WHERE Id=@id",new {id,st=approve?"Approved":"Rejected",by=ctx.UserId},tx);
            c.Execute("UPDATE dbo.Notifications SET ReadAt=SYSUTCDATETIME() WHERE RefType=N'PatientRemoval' AND RefId=@id AND ReadAt IS NULL",new {id},tx);
            c.Execute(@"INSERT dbo.Notifications(UserId,Kind,TitleTr,TitleEn,RefType,RefId,DedupKey) VALUES(@u,N'PatientRemoval',@tr,@en,N'PatientRemoval',@id,CONCAT(N'patient-removal-result-',@id))",new {u=r.RequestedBy,id,tr=approve?"Hasta arşivleme onaylandı":"Hasta arşivleme reddedildi",en=approve?"Patient archive approved":"Patient archive rejected"},tx);
            Audit.Write(ctx,approve?"ApprovePatientArchive":"RejectPatientArchive","Patient",r.PatientId,"Success",null,c,tx);
        });
    }

    public PatientHeader Get(UserContext ctx, int id)
    {
        if (ctx.IsPatient) { if (ctx.PatientId != id) Deny(ctx, "patient", "Patient", id); }
        else
        {
            Require(ctx, "patients.view", "Patient", id);
            if (!SeesAllDemographics(ctx) && Db.Scalar<int>($"SELECT COUNT(*) FROM dbo.Patients p WHERE p.Id=@id AND {Scope.ClinicalPredicate(ctx, "p")}", Scope.With(ctx,new {id})) == 0) Deny(ctx, "patient-scope", "Patient", id);
        }
        return Db.One<PatientHeader>(@"SELECT p.Id,p.PatientNo,p.FirstName,p.LastName,p.BirthDate,p.Gender,p.Phone,p.Email,p.City,p.Address,p.BloodType,p.InstitutionId,i.Name InstitutionName,
p.EmergencyContact,p.IdType,p.IsActive,p.RowVer FROM dbo.Patients p LEFT JOIN dbo.Institutions i ON i.Id=p.InstitutionId WHERE p.Id=@id", new { id }) ?? throw new NotFoundException();
    }

    /// <summary>Kimlik numarası şifreli saklanır; yalnız yetkili kabul personeli düz metni görebilir.</summary>
    public string RevealIdNumber(UserContext ctx, int id)
    {
        Require(ctx, "patients.edit", "Patient", id);
        var enc = Db.Scalar<byte[]>("SELECT IdNumberEnc FROM dbo.Patients WHERE Id=@id", new { id });
        Audit.Write(ctx, "RevealIdNumber", "Patient", id);
        try { return _crypto.DecryptText(enc, "patient-id:" + id); }
        catch (System.Security.Cryptography.CryptographicException ex) { Audit.Error("Patient.Identity", ex, ctx.UserId); throw new MedoraException("err.file.key"); }
    }

    /// <summary>Benzer kayıt kontrolü: aynı ad-soyad + doğum tarihi, aynı telefon veya e-posta, aynı kimlik no.</summary>
    public DataTable FindDuplicates(UserContext ctx, PatientInput p)
    {
        Require(ctx, "patients.create");
        var idHash = string.IsNullOrWhiteSpace(p.IdNumber) ? null : _crypto.Hmac(p.IdNumber);
        return Db.Table(@"SELECT TOP 10 Id, PatientNo, FirstName, LastName, BirthDate, Phone, Email FROM dbo.Patients
WHERE Id<>@Id AND ((FirstName=@FirstName AND LastName=@LastName AND BirthDate=@BirthDate) OR (@Phone IS NOT NULL AND Phone=@Phone) OR (@Email IS NOT NULL AND Email=@Email) OR (@idHash IS NOT NULL AND IdNumberHash=@idHash))",
            new { p.Id, FirstName = p.FirstName?.Trim(), LastName = p.LastName?.Trim(), p.BirthDate, Phone = Nz(p.Phone), Email = Nz(p.Email), idHash });
    }

    private static string Nz(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static void Validate(PatientInput p)
    {
        var bad = new List<string>();
        if (string.IsNullOrWhiteSpace(p.FirstName) || p.FirstName.Length > 60) bad.Add("FirstName");
        if (string.IsNullOrWhiteSpace(p.LastName) || p.LastName.Length > 60) bad.Add("LastName");
        if (p.BirthDate < new DateTime(1900, 1, 1) || p.BirthDate > DateTime.Today) bad.Add("BirthDate");
        if (p.Gender is not ("F" or "M")) bad.Add("Gender");
        if (p.IdType is not ("National" or "Passport" or "Foreign" or "None")) bad.Add("IdType");
        if (!string.IsNullOrWhiteSpace(p.Email) && !UsernamePolicy.IsValidEmail(p.Email)) bad.Add("Email");
        if (!string.IsNullOrWhiteSpace(p.Phone) && (p.Phone.Length > 30 || p.Phone.Any(ch => !(char.IsDigit(ch) || " +()-".Contains(ch))))) bad.Add("Phone");
        if (p.BloodType != null && p.BloodType != "" && p.BloodType is not ("A+" or "A-" or "B+" or "B-" or "AB+" or "AB-" or "0+" or "0-")) bad.Add("BloodType");
        if (bad.Count > 0) throw new ValidationException("err.validation", bad.ToArray());
    }

    public static string NextPatientNo(SqlConnection c, SqlTransaction tx)
    {
        var max = c.ExecuteScalar<int?>("SELECT MAX(TRY_CAST(SUBSTRING(PatientNo,3,10) AS int)) FROM dbo.Patients WITH (UPDLOCK, HOLDLOCK)", transaction: tx) ?? 100000;
        return "H-" + (max + 1).ToString("D8");
    }

    public int Register(UserContext ctx, PatientInput p, bool ignoreDuplicates = false)
    {
        Require(ctx, "patients.create", "Patient");
        Validate(p);
        return Db.Tx((c, tx) => RegisterCore(c, tx, ctx, p, ignoreDuplicates));
    }

    internal int RegisterCore(SqlConnection c, SqlTransaction tx, UserContext ctx, PatientInput p, bool ignoreDuplicates = false)
    {
        Require(ctx, "patients.create", "Patient");
        Validate(p);
        // Allocate the number under the same serializing lock as the duplicate check.
        var no = NextPatientNo(c, tx);
        var idHash = string.IsNullOrWhiteSpace(p.IdNumber) ? null : _crypto.Hmac(p.IdNumber);
        if (!ignoreDuplicates && c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM dbo.Patients WITH(UPDLOCK,HOLDLOCK)
WHERE Id<>@Id AND ((FirstName=@FirstName AND LastName=@LastName AND BirthDate=@BirthDate) OR (@Phone IS NOT NULL AND Phone=@Phone) OR (@Email IS NOT NULL AND Email=@Email) OR (@idHash IS NOT NULL AND IdNumberHash=@idHash))",
            new { p.Id, FirstName=p.FirstName.Trim(), LastName=p.LastName.Trim(), p.BirthDate, Phone=Nz(p.Phone), Email=Nz(p.Email), idHash },tx)>0) throw new MedoraException("err.patient.duplicate");
            var id = c.ExecuteScalar<int>(@"INSERT dbo.Patients(PatientNo,FirstName,LastName,BirthDate,Gender,IdType,Phone,Email,City,Address,BloodType,InstitutionId,EmergencyContact,CreatedBy)
OUTPUT INSERTED.Id VALUES(@no,@FirstName,@LastName,@BirthDate,@Gender,@IdType,@Phone,@Email,@City,@Address,@BloodType,@InstitutionId,@EmergencyContact,@by)",
                new { no, FirstName = p.FirstName.Trim(), LastName = p.LastName.Trim(), p.BirthDate, p.Gender, p.IdType, Phone = Nz(p.Phone), Email = Nz(p.Email), City = Nz(p.City), Address = Nz(p.Address), BloodType = Nz(p.BloodType), p.InstitutionId, EmergencyContact = Nz(p.EmergencyContact), by = ctx.UserId }, tx);
            if (!string.IsNullOrWhiteSpace(p.IdNumber))
                c.Execute("UPDATE dbo.Patients SET IdNumberEnc=@enc, IdNumberHash=@h WHERE Id=@id", new { enc = _crypto.EncryptText(p.IdNumber.Trim(), "patient-id:" + id), h = _crypto.Hmac(p.IdNumber), id }, tx);
            Audit.Write(ctx, ignoreDuplicates ? "RegisterPatient(ack-duplicate)" : "RegisterPatient", "Patient", id, "Success", no, c, tx);
            return id;
    }

    public void Update(UserContext ctx, PatientInput p)
    {
        Require(ctx, "patients.edit", "Patient", p.Id);
        Validate(p);
        Db.Tx((c, tx) =>
        {
            var n = c.Execute(@"UPDATE dbo.Patients SET FirstName=@FirstName,LastName=@LastName,BirthDate=@BirthDate,Gender=@Gender,IdType=@IdType,Phone=@Phone,Email=@Email,City=@City,
Address=@Address,BloodType=@BloodType,InstitutionId=@InstitutionId,EmergencyContact=@EmergencyContact WHERE Id=@Id AND RowVer=@RowVer",
                new { p.Id, FirstName = p.FirstName.Trim(), LastName = p.LastName.Trim(), p.BirthDate, p.Gender, p.IdType, Phone = Nz(p.Phone), Email = Nz(p.Email), City = Nz(p.City), Address = Nz(p.Address), BloodType = Nz(p.BloodType), p.InstitutionId, EmergencyContact = Nz(p.EmergencyContact), p.RowVer }, tx);
            if (n == 0) throw c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Patients WHERE Id=@Id", new { p.Id }, tx) == 0 ? new NotFoundException() : new ConcurrencyException();
            if (!string.IsNullOrWhiteSpace(p.IdNumber))
                c.Execute("UPDATE dbo.Patients SET IdNumberEnc=@enc, IdNumberHash=@h WHERE Id=@Id", new { enc = _crypto.EncryptText(p.IdNumber.Trim(), "patient-id:" + p.Id), h = _crypto.Hmac(p.IdNumber), p.Id }, tx);
            Audit.Write(ctx, "UpdatePatient", "Patient", p.Id, "Success", null, c, tx);
        });
    }

    public void SetActive(UserContext ctx, int id, bool active)
    {
        Require(ctx, "patients.delete", "Patient", id);
        Get(ctx,id);
        if (Db.Exec("UPDATE dbo.Patients SET IsActive=@active WHERE Id=@id", new { id, active }) == 0) throw new NotFoundException();
        Audit.Write(ctx, active ? "ActivatePatient" : "DeactivatePatient", "Patient", id);
    }

    // ---- Klinik dosya ----
    public void EnsureClinical(UserContext ctx, int patientId)
    {
        if (ctx.IsPatient) { if (ctx.PatientId != patientId) Deny(ctx, "clinical", "Patient", patientId); return; }
        Require(ctx, "clinicalrecord.view", "Patient", patientId);
        if (!Scope.CanAccessClinical(Db, ctx, patientId)) Deny(ctx, "clinical-scope", "Patient", patientId);
    }

    public DataTable Allergies(UserContext ctx, int patientId)
    {
        EnsureClinical(ctx, patientId);
        return Db.Table("SELECT Id, Allergen, Reaction, Severity, RecordedAt FROM dbo.PatientAllergies WHERE PatientId=@patientId ORDER BY RecordedAt DESC", new { patientId });
    }

    public DataTable History(UserContext ctx, int patientId)
    {
        EnsureClinical(ctx, patientId);
        return Db.Table("SELECT Id, HistoryType, Description, SinceDate, IsActive, RecordedAt FROM dbo.PatientHistory WHERE PatientId=@patientId ORDER BY HistoryType, SinceDate DESC", new { patientId });
    }

    public int AddAllergy(UserContext ctx, int patientId, string allergen, string reaction, string severity)
    {
        EnsureClinical(ctx, patientId);
        if (!ctx.Has("exams.edit") && !ctx.Has("nursing.edit")) Require(ctx, "exams.edit");
        if (string.IsNullOrWhiteSpace(allergen) || allergen.Length > 100 || severity is not ("Mild" or "Moderate" or "Severe")) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.PatientAllergies(PatientId,Allergen,Reaction,Severity,RecordedBy) OUTPUT INSERTED.Id VALUES(@patientId,@allergen,@reaction,@severity,@by)",
            new { patientId, allergen = allergen.Trim(), reaction, severity, by = ctx.UserId });
        Audit.Write(ctx, "AddAllergy", "Patient", patientId);
        return id;
    }

    public int AddHistory(UserContext ctx, int patientId, string type, string description, DateTime? since)
    {
        EnsureClinical(ctx, patientId);
        Require(ctx, "exams.edit", "Patient", patientId);
        if (type is not ("Chronic" or "Medical" or "Surgical" or "Family" or "Medication" or "Habit") || string.IsNullOrWhiteSpace(description) || description.Length > 300) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.PatientHistory(PatientId,HistoryType,Description,SinceDate,RecordedBy) OUTPUT INSERTED.Id VALUES(@patientId,@type,@description,@since,@by)",
            new { patientId, type, description = description.Trim(), since, by = ctx.UserId });
        Audit.Write(ctx, "AddHistory", "Patient", patientId);
        return id;
    }

    /// <summary>Tarih sıralı birleşik zaman çizelgesi. Finans satırları yalnız finance.view yetkisi varsa eklenir.</summary>
    public DataTable Timeline(UserContext ctx, int patientId, string kind = null)
    {
        EnsureClinical(ctx, patientId);
        var finance = ctx.Has("finance.view") ? @"UNION ALL SELECT N'Invoice', i.Id, i.IssuedAt, i.InvoiceNo + N' · ' + FORMAT(i.Total,'N2') + N' ₺', i.Status, NULL FROM dbo.Invoices i WHERE i.PatientId=@patientId" : "";
        var t = Db.Table($@"SELECT * FROM (
 SELECT N'Appointment' Kind, a.Id, a.StartAt At, sp.NameTr + N' · ' + d.FirstName + N' ' + d.LastName Title, a.Status, sp.NameEn Extra FROM dbo.Appointments a JOIN dbo.Specialties sp ON sp.Id=a.SpecialtyId JOIN dbo.Staff d ON d.Id=a.DoctorId WHERE a.PatientId=@patientId
 UNION ALL SELECT N'Exam', e.Id, e.StartedAt, sp.NameTr + COALESCE(N' · ' + e.DiagnosisCode + N' ' + e.DiagnosisText, N''), e.Status, NULL FROM dbo.Examinations e JOIN dbo.Specialties sp ON sp.Id=e.SpecialtyId WHERE e.PatientId=@patientId
 UNION ALL SELECT N'Prescription', r.Id, r.CreatedAt, r.PrescriptionNo, r.Status, NULL FROM dbo.Prescriptions r WHERE r.PatientId=@patientId
 UNION ALL SELECT N'Lab', l.Id, l.OrderedAt, l.SampleNo + N' · ' + (SELECT STRING_AGG(t.Code, N', ') FROM dbo.LabResults lr JOIN dbo.LabTests t ON t.Id=lr.LabTestId WHERE lr.LabOrderId=l.Id), l.Status, NULL FROM dbo.LabOrders l WHERE l.PatientId=@patientId
 UNION ALL SELECT N'Radiology', o.Id, o.OrderedAt, o.AccessionNo + N' · ' + pr.NameTr, o.Status, pr.Modality FROM dbo.RadiologyOrders o JOIN dbo.RadiologyProcedures pr ON pr.Id=o.ProcedureId WHERE o.PatientId=@patientId
 UNION ALL SELECT N'Admission', a.Id, a.AdmittedAt, w.Name + N' ' + b.RoomNo + b.BedNo, a.Status, NULL FROM dbo.Admissions a JOIN dbo.Beds b ON b.Id=a.BedId JOIN dbo.Wards w ON w.Id=b.WardId WHERE a.PatientId=@patientId
 UNION ALL SELECT N'Emergency', e.Id, e.ArrivedAt, e.Complaint, e.Status, e.TriageCategory FROM dbo.EmergencyVisits e WHERE e.PatientId=@patientId
 UNION ALL SELECT N'Surgery', s.Id, s.ScheduledStart, s.ProcedureName, s.Status, NULL FROM dbo.Surgeries s WHERE s.PatientId=@patientId
 UNION ALL SELECT N'Consultation', c.Id, c.CreatedAt, sp.NameTr + N' konsültasyonu', c.Status, NULL FROM dbo.Consultations c JOIN dbo.Specialties sp ON sp.Id=c.ToSpecialtyId WHERE c.PatientId=@patientId
 UNION ALL SELECT N'Document', d.Id, d.UploadedAt, d.Title, d.Category, NULL FROM dbo.PatientDocuments d WHERE d.PatientId=@patientId AND d.IsDeleted=0
 {finance}
) x WHERE @kind IS NULL OR Kind=@kind ORDER BY At DESC", new { patientId, kind });
        Audit.Write(ctx, "ViewTimeline", "Patient", patientId);
        return t;
    }

    public DataTable Documents(UserContext ctx, int patientId)
    {
        EnsureClinical(ctx, patientId);
        Require(ctx, "documents.view", "Patient", patientId);
        return Db.Table(@"SELECT d.Id, d.Title, d.Category, f.OriginalName, f.ContentType, f.SizeBytes, d.UploadedAt, d.VisibleToPatient FROM dbo.PatientDocuments d JOIN dbo.StoredFiles f ON f.Id=d.FileId
WHERE d.PatientId=@patientId AND d.IsDeleted=0 ORDER BY d.UploadedAt DESC", new { patientId });
    }

    public int UploadDocument(UserContext ctx, int patientId, string title, string category, string fileName, byte[] content, bool visibleToPatient)
    {
        Require(ctx, "documents.create", "Patient", patientId);
        if (!SeesAllDemographics(ctx)) EnsureClinical(ctx, patientId);
        if (string.IsNullOrWhiteSpace(title) || title.Length > 150 || category is not ("Consent" or "Report" or "Referral" or "Identity" or "External" or "Other")) throw new ValidationException();
        if (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.Patients WHERE Id=@patientId", new { patientId }) == 0) throw new NotFoundException();
        _files.Validate(content, "PatientDocument");
        return Db.Tx((c, tx) =>
        {
            var fileId = _files.Save(content, "PatientDocument", fileName, ctx.UserId, c, tx);
            var id = c.ExecuteScalar<int>("INSERT dbo.PatientDocuments(PatientId,FileId,Category,Title,VisibleToPatient,UploadedBy) OUTPUT INSERTED.Id VALUES(@patientId,@fileId,@category,@title,@visibleToPatient,@by)",
                new { patientId, fileId, category, title = title.Trim(), visibleToPatient, by = ctx.UserId }, tx);
            Audit.Write(ctx, "UploadDocument", "PatientDocument", id, "Success", null, c, tx);
            return id;
        });
    }

    public (string Name, string ContentType, byte[] Data) DownloadDocument(UserContext ctx, int documentId)
    {
        var d = Db.One<(int PatientId, Guid FileId, bool VisibleToPatient, string OriginalName, string ContentType)>(
            "SELECT d.PatientId, d.FileId, d.VisibleToPatient, f.OriginalName, f.ContentType FROM dbo.PatientDocuments d JOIN dbo.StoredFiles f ON f.Id=d.FileId WHERE d.Id=@documentId AND d.IsDeleted=0", new { documentId });
        if (d == default) throw new NotFoundException();
        if (ctx.IsPatient) { if (ctx.PatientId != d.PatientId || !d.VisibleToPatient) Deny(ctx, "document", "PatientDocument", documentId); }
        else { Require(ctx, "documents.view", "PatientDocument", documentId); if (!SeesAllDemographics(ctx)) EnsureClinical(ctx, d.PatientId); }
        var data = _files.Read(d.FileId);
        Audit.Write(ctx, "DownloadDocument", "PatientDocument", documentId);
        return (d.OriginalName, d.ContentType, data);
    }

    public void DeleteDocument(UserContext ctx, int documentId)
    {
        Require(ctx, "documents.delete", "PatientDocument", documentId);
        if (Db.Exec("UPDATE dbo.PatientDocuments SET IsDeleted=1 WHERE Id=@documentId AND IsDeleted=0", new { documentId }) == 0) throw new NotFoundException();
        Audit.Write(ctx, "DeleteDocument", "PatientDocument", documentId);
    }

    public DataTable Institutions() => Db.Table("SELECT Id, Name, InstitutionType, CoveragePercent FROM dbo.Institutions WHERE IsActive=1 ORDER BY Name");
}
