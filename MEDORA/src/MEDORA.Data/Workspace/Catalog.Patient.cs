using System.Data;
using MEDORA.Data.Services;

namespace MEDORA.Data.Workspace;

/// <summary>
/// Hasta sekmesi ve muayene ekranı eylemleri. Satır sözleşmesi: Id = hasta kimliği (hasta eylemleri) veya muayene kimliği (muayene eylemleri),
/// PatientId = hasta kimliği. Yetki ve kapsam denetimi servis katmanındadır.
/// </summary>
public static partial class WorkspaceCatalog
{
    /// <summary>Tek satırlık bağlam tablosu üretir (WinForms ve testler aynı sözleşmeyi kullanır).</summary>
    public static DataRow ContextRow(int id, int patientId, int? examId = null, int? appointmentId = null)
    {
        var t = new DataTable();
        t.Columns.Add("Id", typeof(int)); t.Columns.Add("PatientId", typeof(int)); t.Columns.Add("ExamId", typeof(int)); t.Columns.Add("AppointmentId", typeof(int));
        return t.Rows.Add(id, patientId, (object)examId ?? DBNull.Value, (object)appointmentId ?? DBNull.Value);
    }

    private static FieldDef[] RxFields()
    {
        var l = new List<FieldDef>();
        for (int i = 1; i <= 3; i++)
        {
            var s = i == 1 ? "" : i.ToString();
            var req = i == 1;
            l.Add(Pick("MedicationId" + s, LookupKind.Medication, req) with { LabelKey = "f.MedicationId" + s });
            l.Add(Txt("Dosage" + s, req, 50) with { LabelKey = "f.Dosage" + s });
            l.Add(ChOpt("Frequency" + s, "1x1", "2x1", "3x1", "4x1", "1x2", "2x2", "PRN") with { LabelKey = "f.Frequency" + s, Required = req });
            l.Add(Num("Days" + s, req, 1, 180) with { LabelKey = "f.Days" + s });
            l.Add(Num("Quantity" + s, req, 1, 100) with { LabelKey = "f.Quantity" + s });
        }
        l.Add(Memo("Notes", false, 500));
        return l.ToArray();
    }

    private static List<RxItem> RxItems(ActionContext x)
    {
        var items = new List<RxItem>();
        for (int i = 1; i <= 3; i++)
        {
            var s = i == 1 ? "" : i.ToString();
            var med = x.IntN("MedicationId" + s);
            if (med == null) continue;
            items.Add(new RxItem(med.Value, x.Str("Dosage" + s), x.Str("Frequency" + s), x.IntN("Days" + s) ?? 0, x.IntN("Quantity" + s) ?? 0));
        }
        return items;
    }

    private static int? ExamOf(ActionContext x) => x.Row.Table.Columns.Contains("ExamId") && x.Row["ExamId"] is int e ? e : null;

    /// <summary>Hasta sekmesindeki eylemler (Id = hasta).</summary>
    public static ActionDef[] PatientRecordActions() => new[]
    {
        Act("editPatient", "patients.edit", x =>
        {
            if (!x.Values.TryGetValue("_patientVersion", out var version) || version is not byte[] rowVersion || rowVersion.Length != 8) throw new MEDORA.Data.Infrastructure.ConcurrencyException();
            var p = PatientFrom(x, x.Id); p.RowVer = rowVersion; p.IdType = x.Str("_patientIdType");
            x.S.Patients.Update(x.User, p); return Ok("msg.saved");
        }) with { DynamicFields = EditPatientFields },
        Act("vitals", "nursing.edit", x =>
        {
            x.S.Clinical.RecordVitals(x.User, new VitalsInput { PatientId = x.RowInt("PatientId"), ExamId = ExamOf(x), Pulse = x.IntN("Pulse"), Systolic = x.IntN("Systolic"), Diastolic = x.IntN("Diastolic"), Temperature = x.DecN("Temperature"), SpO2 = x.IntN("SpO2"), RespRate = x.IntN("RespRate"), WeightKg = x.DecN("WeightKg"), HeightCm = x.DecN("HeightCm"), PainScore = x.IntN("PainScore") });
            return Ok();
        }, Num("Pulse", false, 20, 250), Num("Systolic", false, 40, 280), Num("Diastolic", false, 20, 180), Dec("Temperature", false, 30, 45), Num("SpO2", false, 40, 100), Num("RespRate", false, 4, 80), Dec("WeightKg", false, 0.3m, 400), Dec("HeightCm", false, 20, 250), Num("PainScore", false, 0, 10)),
        Act("addAllergy", "exams.edit", x => { x.S.Patients.AddAllergy(x.User, x.RowInt("PatientId"), x.Str("Allergen"), NullIfEmpty(x.Str("Reaction")), x.Str("Severity")); return Ok(); },
            Txt("Allergen", true, 100), Txt("Reaction", false, 200), Ch("Severity", "Mild", "Moderate", "Severe")),
        Act("addHistory", "exams.edit", x => { x.S.Patients.AddHistory(x.User, x.RowInt("PatientId"), x.Str("HistoryType"), x.Str("Description"), x.DateN("Since")); return Ok(); },
            Ch("HistoryType", "Chronic", "Medical", "Surgical", "Family", "Medication", "Habit"), Memo("Description", true, 500), Day("Since", false)),
        Act("bookForPatient", "appointments.create", x => { x.S.Appointments.Book(x.User, x.RowInt("PatientId"), x.Int("DoctorId"), x.Date("Slot"), "Desktop", NullIfEmpty(x.Str("Notes"))); return Ok("msg.booked"); },
            Pick("DoctorId", LookupKind.Doctor), Day("Day", def: _ => DateTime.Today.AddDays(1)), SlotOf(), Memo("Notes", false, 500)),
        Act("orderLab", "lab.create", x => Ok("msg.labOrders", x.S.Lab.CreateOrder(x.User, x.RowInt("PatientId"), ExamOf(x), x.Ids("TestIds"), x.Str("Priority")).Count),
            Many("TestIds", LookupKind.LabTest), Ch("Priority", "Routine", "Urgent")),
        Act("orderRad", "radiology.create", x => { x.S.Radiology.CreateOrder(x.User, x.RowInt("PatientId"), ExamOf(x), x.Int("ProcedureId"), x.Str("Priority"), x.Str("ClinicalInfo")); return Ok(); },
            Pick("ProcedureId", LookupKind.RadProcedure), Ch("Priority", "Routine", "Urgent"), Memo("ClinicalInfo", true, 1000)),
        Act("prescribe", "prescriptions.create", x => Ok("msg.rxCreated", x.S.Clinical.CreatePrescription(x.User, x.RowInt("PatientId"), ExamOf(x), RxItems(x), NullIfEmpty(x.Str("Notes")))), RxFields()),
        Act("consultFromRecord", "consultations.create", x => { x.S.Clinical.RequestConsultation(x.User, x.RowInt("PatientId"), ExamOf(x), x.Int("SpecialtyId"), x.IntN("DoctorId"), x.Str("Question"), x.Str("Urgency")); return Ok(); },
            Pick("SpecialtyId", LookupKind.Specialty), Pick("DoctorId", LookupKind.Doctor, false), Memo("Question"), Ch("Urgency", "Routine", "Urgent")),
        Act("uploadDocument", "documents.create", x => { var f = x.File("File").Value; x.S.Patients.UploadDocument(x.User, x.RowInt("PatientId"), x.Str("Title"), x.Str("Category"), f.Name, f.Data, false); return Ok(); },
            Txt("Title", true, 150), Ch("Category", "Consent", "Report", "Referral", "Identity", "External", "Other"), Upload("File", true, "PDF/Görüntü|*.pdf;*.png;*.jpg;*.jpeg")),
        Act("revealId", "patients.edit", x => x.S.Patients.RevealIdNumber(x.User, x.RowInt("PatientId")) is { Length: > 0 } no
            ? new ActionResult { MessageKey = "msg.idRevealed", Secret = no, SecretLabelKey = "f.IdNumber" } : Ok("msg.noIdNumber")) with { Confirm = true },
    };

    private static FieldDef[] EditPatientFields(ActionContext x)
    {
        var p = x.S.Patients.Get(x.User, x.RowInt("PatientId"));
        x.Values["_patientVersion"] = p.RowVer.ToArray();
        x.Values["_patientIdType"] = p.IdType;
        object V(string n) => n switch
        {
            "FirstName" => p.FirstName, "LastName" => p.LastName, "BirthDate" => p.BirthDate, "Gender" => p.Gender, "Phone" => p.Phone, "Email" => p.Email,
            "City" => p.City, "Address" => p.Address, "BloodType" => p.BloodType, "InstitutionId" => p.InstitutionId, "EmergencyContact" => p.EmergencyContact, _ => null,
        };
        return PatientFields(false).Select(f => f with { Default = _ => V(f.Name), Required = f.Name is "FirstName" or "LastName" or "BirthDate" or "Gender" }).ToArray();
    }

    /// <summary>Belgeler sekmesindeki eylemler (Id = belge).</summary>
    public static ActionDef[] DocumentActions() => new[]
    {
        Act("downloadDocument", "documents.view", x => { var f = x.S.Patients.DownloadDocument(x.User, x.Id); return new ActionResult { MessageKey = "common.done", File = (f.Name, f.Data) }; }) with { Style = ActionStyle.Primary },
        Act("deleteDocument", "documents.delete", x => { x.S.Patients.DeleteDocument(x.User, x.Id); return Ok(); }) with { Confirm = true, Style = ActionStyle.Danger },
    };

    /// <summary>Muayene ekranındaki istem eylemleri (Id = muayene, PatientId, ExamId).</summary>
    public static ActionDef[] ExamOrderActions() =>
        PatientRecordActions().Where(a => a.Code is "vitals" or "orderLab" or "orderRad" or "prescribe" or "consultFromRecord")
            .Select(a => a.Code == "vitals" ? a with { Permission = "exams.edit" } : a).ToArray();
}
