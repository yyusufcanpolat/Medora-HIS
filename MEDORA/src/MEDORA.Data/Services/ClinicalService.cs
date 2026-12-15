using System.Data;
using System.Text.Json;
using Dapper;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed class TemplateField
{
    public string key { get; set; }
    public string type { get; set; }
    public string tr { get; set; }
    public string en { get; set; }
    public decimal? min { get; set; }
    public decimal? max { get; set; }
    public string[] options { get; set; }
    public bool required { get; set; }
}

public sealed class ExamInput
{
    public int Id { get; set; }
    public int PatientId { get; set; }
    public int? AppointmentId { get; set; }
    public string Complaint { get; set; }
    public string History { get; set; }
    public string Findings { get; set; }
    public string DiagnosisCode { get; set; }
    public string DiagnosisText { get; set; }
    public string PlanText { get; set; }
    public string PatientSummary { get; set; }
    public Dictionary<string, string> TemplateValues { get; set; } = new();
    public byte[] RowVer { get; set; }
}

public sealed class VitalsInput
{
    public int PatientId { get; set; }
    public int? ExamId { get; set; }
    public int? AdmissionId { get; set; }
    public int? Pulse { get; set; }
    public int? Systolic { get; set; }
    public int? Diastolic { get; set; }
    public decimal? Temperature { get; set; }
    public int? SpO2 { get; set; }
    public int? RespRate { get; set; }
    public decimal? WeightKg { get; set; }
    public decimal? HeightCm { get; set; }
    public int? PainScore { get; set; }
}

public sealed record RxItem(int MedicationId, string Dosage, string Frequency, int Days, int Quantity);

/// <summary>
/// Muayene, branşa özel şablon, vital bulgu, klinik imza (yerel onay), ek kayıt, konsültasyon, reçete ve hemşirelik.
/// İmzalı muayene sessizce değiştirilemez; yalnız ek kayıt (addendum) eklenir. Sistem tanı/tedavi kararı üretmez.
/// </summary>
public sealed class ClinicalService : ServiceBase
{
    private readonly PatientService _patients;
    public ClinicalService(Db db, AuditService audit, PatientService patients) : base(db, audit) { _patients = patients; }

    public List<TemplateField> TemplateFor(int specialtyId)
    {
        var json = Db.Scalar<string>("SELECT t.FieldsJson FROM dbo.Specialties s JOIN dbo.ExamTemplates t ON t.Code=s.TemplateCode WHERE s.Id=@specialtyId", new { specialtyId })
                   ?? Db.Scalar<string>("SELECT FieldsJson FROM dbo.ExamTemplates WHERE Code=N'GENERAL'");
        return JsonSerializer.Deserialize<List<TemplateField>>(json ?? "[]");
    }

    public static List<string> ValidateTemplate(List<TemplateField> fields, Dictionary<string, string> values, bool forSigning)
    {
        var errors = new List<string>();
        values ??= new();
        foreach (var k in values.Keys) if (fields.All(f => f.key != k)) errors.Add(k);
        foreach (var f in fields)
        {
            values.TryGetValue(f.key, out var v);
            if (string.IsNullOrWhiteSpace(v)) { if (f.required && forSigning) errors.Add(f.key); continue; }
            switch (f.type)
            {
                case "number":
                    if (!decimal.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) || (f.min.HasValue && d < f.min) || (f.max.HasValue && d > f.max)) errors.Add(f.key);
                    break;
                case "select": if (f.options == null || !f.options.Contains(v)) errors.Add(f.key); break;
                case "bool": if (v is not ("true" or "false")) errors.Add(f.key); break;
                default: if (v.Length > 500) errors.Add(f.key); break;
            }
        }
        return errors;
    }

    private void RequireDoctor(UserContext ctx, string perm)
    {
        Require(ctx, perm);
        if (ctx.StaffType != "Doctor" && !ctx.IsSuperAdmin) { Audit.Write(ctx, "Denied:not-doctor", "Exam", null, "Denied"); throw new ForbiddenException(perm); }
    }

    /// <summary>Randevudan veya doğrudan muayene taslağı açar (randevu başına tek muayene).</summary>
    public int StartExam(UserContext ctx, int patientId, int? appointmentId)
    {
        RequireDoctor(ctx, "exams.create");
        if (ctx.StaffId == null) throw new ForbiddenException("exams.create");
        _patients.EnsureClinical(ctx, patientId);
        return Db.Tx((c, tx) =>
        {
            int doctorId = ctx.StaffId.Value;
            if (!appointmentId.HasValue && ctx.StaffType == "Doctor")
            {
                var day = AppointmentService.ToLocal(DateTime.UtcNow).Date;
                var f = AppointmentService.ToUtc(day); var t = AppointmentService.ToUtc(day.AddDays(1));
                var candidates = c.Query<int>(@"SELECT Id FROM dbo.Appointments WITH (UPDLOCK,HOLDLOCK) WHERE PatientId=@patientId AND DoctorId=@doctorId AND StartAt>=@f AND StartAt<@t AND Status IN (N'Scheduled',N'CheckedIn',N'InExam')", new {patientId,doctorId,f,t},tx).ToList();
                if (candidates.Count > 1) throw new MedoraException("err.exam.selectAppointment");
                if (candidates.Count == 1) appointmentId = candidates[0];
            }
            if (appointmentId.HasValue)
            {
                var a = c.QueryFirstOrDefault("SELECT PatientId, DoctorId, Status FROM dbo.Appointments WITH (UPDLOCK) WHERE Id=@appointmentId", new { appointmentId }, tx) ?? throw new NotFoundException();
                if ((int)a.PatientId != patientId) throw new MedoraException("err.wrongPatient");
                if ((int)a.DoctorId != ctx.StaffId && !ctx.IsSuperAdmin) throw new NotFoundException();
                var existing = c.ExecuteScalar<int?>("SELECT Id FROM dbo.Examinations WHERE AppointmentId=@appointmentId", new { appointmentId }, tx);
                if (existing.HasValue) return existing.Value;
                doctorId = (int)a.DoctorId;
                if ((string)a.Status is "Cancelled" or "NoShow" or "Completed") throw new MedoraException("err.state", (string)a.Status);
                c.Execute("UPDATE dbo.Appointments SET Status=N'InExam' WHERE Id=@appointmentId AND Status IN (N'Scheduled',N'CheckedIn')", new { appointmentId }, tx);
                c.Execute("UPDATE dbo.QueueTickets SET Status=N'InExam' WHERE AppointmentId=@appointmentId AND Status IN (N'Waiting',N'Called',N'OnHold')", new { appointmentId }, tx);
            }
            var spec = c.ExecuteScalar<int?>("SELECT SpecialtyId FROM dbo.Staff WHERE Id=@doctorId AND StaffType=N'Doctor'", new { doctorId }, tx) ?? throw new ValidationException();
            var tpl = c.ExecuteScalar<string>("SELECT TemplateCode FROM dbo.Specialties WHERE Id=@spec", new { spec }, tx);
            var id = c.ExecuteScalar<int>(@"INSERT dbo.Examinations(PatientId,DoctorId,SpecialtyId,AppointmentId,TemplateCode) OUTPUT INSERTED.Id VALUES(@patientId,@doctorId,@spec,@appointmentId,@tpl)",
                new { patientId, doctorId, spec, appointmentId, tpl }, tx);
            Audit.Write(ctx, "StartExam", "Exam", id, "Success", null, c, tx);
            return id;
        });
    }

    public dynamic GetExam(UserContext ctx, int examId)
    {
        var e = Db.One<dynamic>(@"SELECT e.*, sp.NameTr SpecTr, sp.NameEn SpecEn, COALESCE(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName DoctorName, sg.Username SignedByName
FROM dbo.Examinations e JOIN dbo.Specialties sp ON sp.Id=e.SpecialtyId JOIN dbo.Staff d ON d.Id=e.DoctorId LEFT JOIN dbo.Users sg ON sg.Id=e.SignedBy WHERE e.Id=@examId", new { examId }) ?? throw new NotFoundException();
        if (ctx.IsPatient) { if (ctx.PatientId != (int)e.PatientId || e.Status != "Signed") Deny(ctx, "exam", "Exam", examId); }
        else { Require(ctx, "exams.view", "Exam", examId); _patients.EnsureClinical(ctx, (int)e.PatientId); }
        return e;
    }

    public void SaveDraft(UserContext ctx, ExamInput x, int expectedPatientId)
    {
        RequireDoctor(ctx, "exams.edit");
        if (x.PatientId != expectedPatientId) { Audit.Write(ctx, "Denied:wrong-patient", "Exam", x.Id, "Denied"); throw new MedoraException("err.wrongPatient"); }
        Db.Tx((c, tx) =>
        {
            var e = c.QueryFirstOrDefault("SELECT Id, PatientId, DoctorId, Status, SpecialtyId FROM dbo.Examinations WITH (UPDLOCK) WHERE Id=@Id", new { x.Id }, tx) ?? throw new NotFoundException();
            if ((int)e.PatientId != expectedPatientId) { Audit.Write(ctx, "Denied:wrong-patient", "Exam", x.Id, "Denied", null, c, tx); throw new MedoraException("err.wrongPatient"); }
            if ((int)e.DoctorId != ctx.StaffId && !ctx.IsSuperAdmin) throw new NotFoundException();
            if ((string)e.Status == "Signed") throw new MedoraException("err.signed");
            var fields = TemplateFor((int)e.SpecialtyId);
            var errs = ValidateTemplate(fields, x.TemplateValues, false);
            if (errs.Count > 0) throw new ValidationException("err.validation", errs.ToArray());
            if (Too(x.Complaint, 1000) || Too(x.History, 2000) || Too(x.Findings, 2000) || Too(x.PlanText, 2000) || Too(x.DiagnosisText, 300) || Too(x.DiagnosisCode, 10) || Too(x.PatientSummary, 1000)) throw new ValidationException();
            var n = c.Execute(@"UPDATE dbo.Examinations SET Complaint=@Complaint, History=@History, Findings=@Findings, DiagnosisCode=@DiagnosisCode, DiagnosisText=@DiagnosisText,
PlanText=@PlanText, PatientSummary=@PatientSummary, TemplateData=@json WHERE Id=@Id AND (@RowVer IS NULL OR RowVer=@RowVer)",
                new { x.Complaint, x.History, x.Findings, x.DiagnosisCode, x.DiagnosisText, x.PlanText, x.PatientSummary, json = JsonSerializer.Serialize(x.TemplateValues ?? new()), x.Id, x.RowVer }, tx);
            if (n == 0) throw new ConcurrencyException();
            Audit.Write(ctx, "SaveExamDraft", "Exam", x.Id, "Success", null, c, tx);
        });
    }

    private static bool Too(string s, int n) => s != null && s.Length > n;

    /// <summary>Klinik imza: hekim parolasıyla yeniden doğrulama + zorunlu alan kontrolü; imza zamanı ve kimliği kaydedilir. Muayene ücreti faturaya bağlanır.</summary>
    public void Sign(UserContext ctx, int examId, string passwordConfirm, AuthService auth)
    {
        RequireDoctor(ctx, "exams.approve");
        var u = Db.One<(byte[] H, byte[] S, int I)>("SELECT PasswordHash, PasswordSalt, PasswordIterations FROM dbo.Users WHERE Id=@UserId", new { ctx.UserId });
        if (!Core.Security.PasswordHasher.Verify(passwordConfirm ?? "", u.H, u.S, u.I)) { Audit.Write(ctx, "SignExam", "Exam", examId, "Failed", "password"); throw new MedoraException("err.password.current"); }
        Db.Tx((c, tx) =>
        {
            var e = c.QueryFirstOrDefault("SELECT Id, PatientId, DoctorId, Status, SpecialtyId, Complaint, DiagnosisText, TemplateData, AppointmentId FROM dbo.Examinations WITH (UPDLOCK) WHERE Id=@examId", new { examId }, tx) ?? throw new NotFoundException();
            if ((int)e.DoctorId != ctx.StaffId && !ctx.IsSuperAdmin) throw new NotFoundException();
            if ((string)e.Status == "Signed") throw new MedoraException("err.signed");
            var vals = string.IsNullOrEmpty((string)e.TemplateData) ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>((string)e.TemplateData);
            var errs = ValidateTemplate(TemplateFor((int)e.SpecialtyId), vals, true);
            if (string.IsNullOrWhiteSpace((string)e.Complaint)) errs.Add("Complaint");
            if (string.IsNullOrWhiteSpace((string)e.DiagnosisText)) errs.Add("DiagnosisText");
            if (errs.Count > 0) throw new ValidationException("err.validation", errs.ToArray());
            c.Execute("UPDATE dbo.Examinations SET Status=N'Signed', SignedAt=SYSUTCDATETIME(), SignedBy=@UserId WHERE Id=@examId", new { ctx.UserId, examId }, tx);
            if (e.AppointmentId != null)
            {
                c.Execute("UPDATE dbo.Appointments SET Status=N'Completed', UpdatedAt=SYSUTCDATETIME() WHERE Id=@a AND Status IN (N'CheckedIn',N'InExam',N'Scheduled')", new { a = (int)e.AppointmentId }, tx);
                c.Execute("UPDATE dbo.QueueTickets SET Status=N'Done' WHERE AppointmentId=@a AND Status IN (N'Waiting',N'Called',N'OnHold',N'InExam')", new { a = (int)e.AppointmentId }, tx);
            }
            FinanceService.AddCharge(c, tx, (int)e.PatientId, "MUA-" + c.ExecuteScalar<string>("SELECT Code FROM dbo.Specialties WHERE Id=@s", new { s = (int)e.SpecialtyId }, tx), null, 1, "Exam", examId, ctx.UserId);
            Audit.Write(ctx, "SignExam", "Exam", examId, "Success", null, c, tx);
        });
    }

    public int AddAddendum(UserContext ctx, int examId, string text)
    {
        RequireDoctor(ctx, "exams.edit");
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2000) throw new ValidationException();
        var e = Db.One<(int PatientId, string Status)>("SELECT PatientId, Status FROM dbo.Examinations WHERE Id=@examId", new { examId });
        if (e == default) throw new NotFoundException();
        _patients.EnsureClinical(ctx, e.PatientId);
        if (e.Status != "Signed") throw new MedoraException("err.state", e.Status);
        var id = Db.Scalar<int>("INSERT dbo.ExamAddenda(ExamId,Text,CreatedBy) OUTPUT INSERTED.Id VALUES(@examId,@text,@UserId)", new { examId, text, ctx.UserId });
        Audit.Write(ctx, "AddAddendum", "Exam", examId);
        return id;
    }

    public DataTable Addenda(UserContext ctx, int examId)
    {
        GetExam(ctx, examId);
        return Db.Table("SELECT a.Id, a.Text, a.CreatedAt, u.Username FROM dbo.ExamAddenda a JOIN dbo.Users u ON u.Id=a.CreatedBy WHERE a.ExamId=@examId ORDER BY a.CreatedAt", new { examId });
    }

    public DataTable PatientExams(UserContext ctx, int patientId)
    {
        if (!ctx.IsPatient) Require(ctx, "exams.view");
        _patients.EnsureClinical(ctx, patientId);
        return Db.Table(@"SELECT e.Id, e.StartedAt, e.Status, sp.NameTr SpecTr, sp.NameEn SpecEn, COALESCE(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName DoctorName, e.DiagnosisCode, e.DiagnosisText,
 CASE WHEN @patient=1 THEN e.PatientSummary ELSE e.Complaint END Summary
FROM dbo.Examinations e JOIN dbo.Specialties sp ON sp.Id=e.SpecialtyId JOIN dbo.Staff d ON d.Id=e.DoctorId
WHERE e.PatientId=@patientId AND (@patient=0 OR e.Status=N'Signed') ORDER BY e.StartedAt DESC", new { patientId, patient = ctx.IsPatient });
    }

    public DataTable DoctorWorklist(UserContext ctx, DateTime dateLocal) => DoctorWorklist(ctx, dateLocal, dateLocal, null);

    public DataTable DoctorWorklist(UserContext ctx, DateTime fromLocal, DateTime toLocal, string search, ListPageRequest pageRequest = null)
    {
        Require(ctx, "exams.view");
        // Hekim kendi listesini görür; başhekim ve sistem yöneticisi (hekim değilse) tüm hekimlerin günlük listesini hekim sütunuyla görür.
        var all = Scope.FullClinical(ctx);
        return ListPaging.Read(Db, @"SELECT a.Id, a.Id AppointmentId, a.StartAt, a.Status, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, DATEDIFF(year,p.BirthDate,GETDATE())-CASE WHEN DATEADD(year,DATEDIFF(year,p.BirthDate,GETDATE()),p.BirthDate)>GETDATE() THEN 1 ELSE 0 END Age, p.Gender,
 ISNULL(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName DoctorName, q.DisplayCode QueueNo, q.Status QueueStatus, e.Id ExamId, e.Status ExamStatus
FROM dbo.Appointments a JOIN dbo.Patients p ON p.Id=a.PatientId JOIN dbo.Staff d ON d.Id=a.DoctorId LEFT JOIN dbo.QueueTickets q ON q.AppointmentId=a.Id LEFT JOIN dbo.Examinations e ON e.AppointmentId=a.Id
WHERE (@all=1 OR a.DoctorId=@StaffId) AND a.StartAt>=@f AND a.StartAt<@t AND (@search IS NULL OR p.PatientNo LIKE @like OR p.FirstName+N' '+p.LastName LIKE @like OR d.FirstName+N' '+d.LastName LIKE @like) ORDER BY a.StartAt DESC, d.LastName",
            new { all, ctx.StaffId, f = AppointmentService.ToUtc(fromLocal.Date), t = AppointmentService.ToUtc(toLocal.Date.AddDays(1)), search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(), like = "%" + search?.Trim() + "%" }, pageRequest, "StartAt ExamStatus", "StartAt DESC", true);
    }

    // ---- Vital bulgular ----
    public int RecordVitals(UserContext ctx, VitalsInput v)
    {
        if (!ctx.Has("exams.edit") && !ctx.Has("nursing.edit")) Require(ctx, "nursing.edit");
        _patients.EnsureClinical(ctx, v.PatientId);
        try
        {
            var id = Db.Tx((c, tx) =>
            {
                if (v.ExamId.HasValue && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Examinations WITH (UPDLOCK,HOLDLOCK) WHERE Id=@ExamId AND PatientId=@PatientId", new {v.ExamId,v.PatientId},tx)!=1) throw new ValidationException("err.validation","ExamId");
                if (v.AdmissionId.HasValue && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Admissions WITH (UPDLOCK,HOLDLOCK) WHERE Id=@AdmissionId AND PatientId=@PatientId", new {v.AdmissionId,v.PatientId},tx)!=1) throw new ValidationException("err.validation","AdmissionId");
                return c.ExecuteScalar<int>(@"INSERT dbo.Vitals(PatientId,ExamId,AdmissionId,RecordedBy,Pulse,Systolic,Diastolic,Temperature,SpO2,RespRate,WeightKg,HeightCm,PainScore)
OUTPUT INSERTED.Id VALUES(@PatientId,@ExamId,@AdmissionId,@by,@Pulse,@Systolic,@Diastolic,@Temperature,@SpO2,@RespRate,@WeightKg,@HeightCm,@PainScore)",
                new { v.PatientId, v.ExamId, v.AdmissionId, by = ctx.UserId, v.Pulse, v.Systolic, v.Diastolic, v.Temperature, v.SpO2, v.RespRate, v.WeightKg, v.HeightCm, v.PainScore }, tx);
            });
            Audit.Write(ctx, "RecordVitals", "Patient", v.PatientId);
            return id;
        }
        catch (SqlException ex) when (Db.IsCheckViolation(ex)) { throw new ValidationException(); }
    }

    public DataTable Vitals(UserContext ctx, int patientId, int top = 50)
    {
        _patients.EnsureClinical(ctx, patientId);
        return Db.Table("SELECT TOP (@top) RecordedAt, Pulse, Systolic, Diastolic, Temperature, SpO2, RespRate, WeightKg, HeightCm, PainScore FROM dbo.Vitals WHERE PatientId=@patientId ORDER BY RecordedAt DESC", new { patientId, top });
    }

    // ---- Konsültasyon ----
    public int RequestConsultation(UserContext ctx, int patientId, int? examId, int toSpecialtyId, int? toDoctorId, string question, string urgency)
    {
        RequireDoctor(ctx, "consultations.create");
        _patients.EnsureClinical(ctx, patientId);
        if (string.IsNullOrWhiteSpace(question) || question.Length > 1000 || urgency is not ("Routine" or "Urgent")) throw new ValidationException();
        var id = Db.Tx((c, tx) =>
        {
            if (examId.HasValue && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Examinations WITH(UPDLOCK,HOLDLOCK) WHERE Id=@examId AND PatientId=@patientId",new {examId,patientId},tx)!=1) throw new ValidationException("err.validation","ExamId");
            return c.ExecuteScalar<int>(@"INSERT dbo.Consultations(PatientId,ExamId,FromDoctorId,ToSpecialtyId,ToDoctorId,Question,Urgency) OUTPUT INSERTED.Id VALUES(@patientId,@examId,@StaffId,@toSpecialtyId,@toDoctorId,@question,@urgency)",
            new { patientId, examId, ctx.StaffId, toSpecialtyId, toDoctorId, question, urgency },tx);
        });
        Audit.Write(ctx, "RequestConsultation", "Consultation", id);
        return id;
    }

    public DataTable Consultations(UserContext ctx, bool incoming, ListPageRequest pageRequest = null)
    {
        Require(ctx, "consultations.view");
        return ListPaging.Read(Db, @"SELECT c.Id, c.CreatedAt, c.Status, c.Urgency, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName, sp.NameTr SpecTr, sp.NameEn SpecEn,
 f.FirstName+N' '+f.LastName FromDoctor, t.FirstName+N' '+t.LastName ToDoctor, c.Question, c.Answer, c.AnsweredAt
FROM dbo.Consultations c JOIN dbo.Patients p ON p.Id=c.PatientId JOIN dbo.Specialties sp ON sp.Id=c.ToSpecialtyId JOIN dbo.Staff f ON f.Id=c.FromDoctorId LEFT JOIN dbo.Staff t ON t.Id=c.ToDoctorId
WHERE (@incoming=1 AND (c.ToDoctorId=@StaffId OR (c.ToDoctorId IS NULL AND c.ToSpecialtyId=@SpecialtyId))) OR (@incoming=0 AND c.FromDoctorId=@StaffId) OR @all=1
ORDER BY CASE c.Status WHEN N'Requested' THEN 0 WHEN N'Accepted' THEN 1 ELSE 2 END, c.CreatedAt DESC", new { incoming, ctx.StaffId, ctx.SpecialtyId, all = Scope.FullClinical(ctx) }, pageRequest, "CreatedAt Urgency", "CreatedAt DESC", true);
    }

    public void AnswerConsultation(UserContext ctx, int id, string answer)
    {
        RequireDoctor(ctx, "consultations.edit");
        if (string.IsNullOrWhiteSpace(answer) || answer.Length > 2000) throw new ValidationException();
        var n = Db.Exec(@"UPDATE dbo.Consultations SET Answer=@answer, Status=N'Answered', AnsweredAt=SYSUTCDATETIME(), ToDoctorId=COALESCE(ToDoctorId,@StaffId)
WHERE Id=@id AND Status IN (N'Requested',N'Accepted') AND (ToDoctorId=@StaffId OR (ToDoctorId IS NULL AND ToSpecialtyId=@SpecialtyId) OR @all=1)", new { id, answer, ctx.StaffId, ctx.SpecialtyId, all = Scope.FullClinical(ctx) });
        if (n == 0) throw new NotFoundException();
        Audit.Write(ctx, "AnswerConsultation", "Consultation", id);
    }

    // ---- Reçete ----
    public DataTable Medications(string search = null) => Db.Table("SELECT TOP 200 Id, Code, Name, Form, Strength, Unit, UnitPrice FROM dbo.Medications WHERE IsActive=1 AND (@q IS NULL OR Name LIKE @like OR Code LIKE @like OR ActiveIngredient LIKE @like) ORDER BY Name", new { q = string.IsNullOrWhiteSpace(search) ? null : search, like = "%" + search + "%" });

    public int CreatePrescription(UserContext ctx, int patientId, int? examId, IReadOnlyList<RxItem> items, string notes)
    {
        RequireDoctor(ctx, "prescriptions.create");
        _patients.EnsureClinical(ctx, patientId);
        if (items == null || items.Count == 0 || items.Count > 20 || items.Any(i => i.Quantity <= 0 || i.Days is < 1 or > 365 || string.IsNullOrWhiteSpace(i.Dosage) || string.IsNullOrWhiteSpace(i.Frequency))) throw new ValidationException();
        if (items.Select(i => i.MedicationId).Distinct().Count() != items.Count) throw new MedoraException("err.duplicate");
        return Db.Tx((c, tx) =>
        {
            if (examId.HasValue && c.ExecuteScalar<int>("SELECT PatientId FROM dbo.Examinations WHERE Id=@examId", new { examId }, tx) != patientId) throw new MedoraException("err.wrongPatient");
            var no = NextNumber(c, tx, "Prescriptions", "PrescriptionNo", "RX");
            var id = c.ExecuteScalar<int>("INSERT dbo.Prescriptions(PrescriptionNo,PatientId,ExamId,DoctorId,Notes) OUTPUT INSERTED.Id VALUES(@no,@patientId,@examId,@StaffId,@notes)", new { no, patientId, examId, ctx.StaffId, notes }, tx);
            foreach (var i in items)
            {
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Medications WHERE Id=@MedicationId AND IsActive=1", new { i.MedicationId }, tx) == 0) throw new ValidationException();
                c.Execute("INSERT dbo.PrescriptionItems(PrescriptionId,MedicationId,Dosage,Frequency,Days,Quantity) VALUES(@id,@MedicationId,@Dosage,@Frequency,@Days,@Quantity)", new { id, i.MedicationId, i.Dosage, i.Frequency, i.Days, i.Quantity }, tx);
            }
            Audit.Write(ctx, "CreatePrescription", "Prescription", id, "Success", no, c, tx);
            return id;
        });
    }

    public void CancelPrescription(UserContext ctx, int id, string reason)
    {
        RequireDoctor(ctx, "prescriptions.delete");
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 300) throw new ValidationException("err.validation", "Reason");
        Db.Tx((c, tx) =>
        {
            var n = c.Execute("UPDATE dbo.Prescriptions SET Status=N'Cancelled' WHERE Id=@id AND Status=N'Active' AND (DoctorId=@StaffId OR @sa=1) AND NOT EXISTS(SELECT 1 FROM dbo.PrescriptionItems i WHERE i.PrescriptionId=@id AND i.DispensedQty>0)", new { id, ctx.StaffId, sa = ctx.IsSuperAdmin }, tx);
            if (n == 0) throw new MedoraException("err.state", "-");
            Audit.Write(ctx, "CancelPrescription", "Prescription", id, "Success", reason.Trim(), c, tx);
        });
    }

    public DataTable PatientPrescriptions(UserContext ctx, int patientId)
    {
        if (!ctx.IsPatient && !ctx.Has("pharmacy.view")) { Require(ctx, "prescriptions.view"); _patients.EnsureClinical(ctx, patientId); }
        if (ctx.IsPatient && ctx.PatientId != patientId) Deny(ctx, "rx", "Patient", patientId);
        return Db.Table(@"SELECT r.Id, r.PrescriptionNo, r.CreatedAt, r.Status, COALESCE(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName DoctorName,
 (SELECT STRING_AGG(m.Name + N' (' + i.Dosage + N', ' + i.Frequency + N', ' + CAST(i.Days AS nvarchar) + N' gün)', N'; ') FROM dbo.PrescriptionItems i JOIN dbo.Medications m ON m.Id=i.MedicationId WHERE i.PrescriptionId=r.Id) Items
FROM dbo.Prescriptions r JOIN dbo.Staff d ON d.Id=r.DoctorId WHERE r.PatientId=@patientId ORDER BY r.CreatedAt DESC", new { patientId });
    }

    // ---- Hemşirelik ----
    public DataTable NurseTasks(UserContext ctx, bool onlyMine = true, string status = "Pending", ListPageRequest pageRequest = null)
    {
        Require(ctx, "nursing.view");
        return ListPaging.Read(Db, @"SELECT t.Id, t.DueAt, t.TaskType, t.Description, t.Status, t.CompletedAt, p.Id PatientId, p.PatientNo, p.FirstName+N' '+p.LastName PatientName,
 w.Name Ward, b.RoomNo+b.BedNo Bed, n.FirstName+N' '+n.LastName Nurse
FROM dbo.NursingTasks t JOIN dbo.Patients p ON p.Id=t.PatientId JOIN dbo.Staff n ON n.Id=t.AssignedNurseId
LEFT JOIN dbo.Admissions a ON a.Id=t.AdmissionId LEFT JOIN dbo.Beds b ON b.Id=a.BedId LEFT JOIN dbo.Wards w ON w.Id=b.WardId
WHERE (@onlyMine=0 OR t.AssignedNurseId=@StaffId) AND (@status IS NULL OR t.Status=@status) AND (@status IS NOT NULL OR t.Status=N'Pending' OR t.DueAt > DATEADD(day,-3,SYSUTCDATETIME()))
  AND (@onlyMine=1 OR @full=1 OR w.OrgUnitId=@OrgUnitId OR t.AssignedNurseId=@StaffId)
ORDER BY t.DueAt", new { onlyMine, ctx.StaffId, status, full = Scope.FullClinical(ctx), ctx.OrgUnitId }, pageRequest, "DueAt", "DueAt", true);
    }

    public int AddNurseTask(UserContext ctx, int patientId, int? admissionId, int nurseId, string type, string description, DateTime dueUtc)
    {
        Require(ctx, "nursing.create");
        _patients.EnsureClinical(ctx, patientId);
        if (type is not ("Vitals" or "Medication" or "WoundCare" or "Mobilization" or "Hygiene" or "Education" or "Other") || string.IsNullOrWhiteSpace(description)) throw new ValidationException();
        if (Db.Scalar<string>("SELECT StaffType FROM dbo.Staff WHERE Id=@nurseId", new { nurseId }) != "Nurse") throw new ValidationException();
        return Db.Tx((c, tx) =>
        {
            if (admissionId.HasValue && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Admissions a WITH (UPDLOCK,HOLDLOCK) JOIN dbo.Beds b ON b.Id=a.BedId JOIN dbo.Wards w ON w.Id=b.WardId WHERE a.Id=@admissionId AND a.PatientId=@patientId AND a.Status=N'Active' AND (@full=1 OR @nurse=0 OR w.OrgUnitId=@OrgUnitId)", new { admissionId, patientId, full=Scope.FullClinical(ctx), nurse=ctx.StaffType=="Nurse", ctx.OrgUnitId }, tx) != 1)
                throw new ValidationException("err.validation", "AdmissionId");
            var id = c.ExecuteScalar<int>("INSERT dbo.NursingTasks(PatientId,AdmissionId,AssignedNurseId,TaskType,Description,DueAt) OUTPUT INSERTED.Id VALUES(@patientId,@admissionId,@nurseId,@type,@description,@dueUtc)",
            new { patientId, admissionId, nurseId, type, description, dueUtc }, tx);
            Audit.Write(ctx, "AddNurseTask", "NursingTask", id, "Success", null, c, tx);
            return id;
        });
    }

    public void CompleteNurseTask(UserContext ctx, int taskId, bool done, string note)
    {
        Require(ctx, "nursing.edit");
        var n = Db.Exec("UPDATE dbo.NursingTasks SET Status=@st, CompletedAt=SYSUTCDATETIME(), Note=@note WHERE Id=@taskId AND Status=N'Pending' AND (AssignedNurseId=@StaffId OR @head=1)",
            new { st = done ? "Done" : "Skipped", note, taskId, ctx.StaffId, head = ctx.RoleCode == "HEAD_NURSE" || ctx.IsSuperAdmin });
        if (n == 0) throw new NotFoundException();
        Audit.Write(ctx, done ? "CompleteNurseTask" : "SkipNurseTask", "NursingTask", taskId);
    }

    public int RecordMedicationAdministration(UserContext ctx, int patientId, int? admissionId, int medicationId, string dose, string route, string note)
    {
        Require(ctx, "nursing.create");
        if (ctx.StaffType != "Nurse" && !ctx.IsSuperAdmin) throw new ForbiddenException("nursing.create");
        _patients.EnsureClinical(ctx, patientId);
        if (string.IsNullOrWhiteSpace(dose) || string.IsNullOrWhiteSpace(route)) throw new ValidationException();
        return Db.Tx((c, tx) =>
        {
            if (admissionId.HasValue && c.ExecuteScalar<int>("SELECT COUNT(*) FROM dbo.Admissions a WITH (UPDLOCK,HOLDLOCK) JOIN dbo.Beds b ON b.Id=a.BedId JOIN dbo.Wards w ON w.Id=b.WardId WHERE a.Id=@admissionId AND a.PatientId=@patientId AND a.Status=N'Active' AND (@full=1 OR @nurse=0 OR w.OrgUnitId=@OrgUnitId)", new { admissionId, patientId, full=Scope.FullClinical(ctx), nurse=ctx.StaffType=="Nurse", ctx.OrgUnitId }, tx) != 1)
                throw new ValidationException("err.validation", "AdmissionId");
            var id = c.ExecuteScalar<int>("INSERT dbo.MedicationAdministrations(PatientId,AdmissionId,MedicationId,DoseText,Route,AdministeredBy,At,Note) OUTPUT INSERTED.Id VALUES(@patientId,@admissionId,@medicationId,@dose,@route,@StaffId,SYSUTCDATETIME(),@note)",
            new { patientId, admissionId, medicationId, dose, route, ctx.StaffId, note }, tx);
            Audit.Write(ctx, "MedicationAdministration", "Patient", patientId, "Success", null, c, tx);
            return id;
        });
    }

    public int Handover(UserContext ctx, int wardId, int toNurseId, string note)
    {
        Require(ctx, "nursing.create");
        if (string.IsNullOrWhiteSpace(note) || ctx.StaffId == null || toNurseId == ctx.StaffId) throw new ValidationException();
        var id = Db.Scalar<int>("INSERT dbo.ShiftHandovers(WardId,FromNurseId,ToNurseId,Note) OUTPUT INSERTED.Id VALUES(@wardId,@StaffId,@toNurseId,@note)", new { wardId, ctx.StaffId, toNurseId, note });
        Audit.Write(ctx, "ShiftHandover", "Ward", wardId);
        return id;
    }

    public DataTable Handovers(UserContext ctx, int? wardId = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "nursing.view");
        return ListPaging.Read(Db, @"SELECT TOP 100 h.Id, h.At, w.Name Ward, f.FirstName+N' '+f.LastName FromNurse, t.FirstName+N' '+t.LastName ToNurse, h.Note, h.AcknowledgedAt
FROM dbo.ShiftHandovers h JOIN dbo.Wards w ON w.Id=h.WardId JOIN dbo.Staff f ON f.Id=h.FromNurseId JOIN dbo.Staff t ON t.Id=h.ToNurseId
WHERE @wardId IS NULL OR h.WardId=@wardId ORDER BY h.At DESC", new { wardId }, pageRequest, "", "At DESC", false);
    }
}
