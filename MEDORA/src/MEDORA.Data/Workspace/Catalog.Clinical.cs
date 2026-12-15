using System.Data;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Data.Workspace;

public static partial class WorkspaceCatalog
{
    private static PatientInput PatientFrom(ActionContext x, int id = 0) => new()
    {
        Id = id, FirstName = x.Str("FirstName"), LastName = x.Str("LastName"), BirthDate = x.Date("BirthDate"), Gender = x.Str("Gender"),
        Phone = x.Str("Phone"), Email = NullIfEmpty(x.Str("Email")), City = x.Str("City"), Address = NullIfEmpty(x.Str("Address")),
        BloodType = NullIfEmpty(x.Str("BloodType")), InstitutionId = x.IntN("InstitutionId"), EmergencyContact = NullIfEmpty(x.Str("EmergencyContact")),
    };

    private static FieldDef[] PatientFields(bool withDup) => new[]
    {
        Txt("FirstName", max: 60), Txt("LastName", max: 60), Day("BirthDate"), Ch("Gender", "F", "M"), Txt("Phone", max: 30), Txt("Email", false, 150),
        Txt("City", max: 60), Txt("Address", false, 300), ChOpt("BloodType", "A+", "A-", "B+", "B-", "AB+", "AB-", "0+", "0-"),
        Pick("InstitutionId", LookupKind.Institution, false), Txt("EmergencyContact", false, 150),
    }.Concat(withDup ? new[] { Flag("IgnoreDuplicates") } : Array.Empty<FieldDef>()).ToArray();

    private static string FirstNameOf(DataRow r)
    {
        var n = (r?["FullName"] as string ?? "").Trim(); var i = n.LastIndexOf(' ');
        return i > 0 ? n[..i] : n;
    }
    private static string LastNameOf(DataRow r)
    {
        var n = (r?["FullName"] as string ?? "").Trim(); var i = n.LastIndexOf(' ');
        return i > 0 ? n[(i + 1)..] : "";
    }

    private static IEnumerable<ViewDef> PatientViews() => new[]
    {
        new ViewDef
        {
            Code = "patients", Module = "patients", TitleKey = "mod.patients", Permission = "patients.view", HasSearch = true, PatientColumn = "Id",
            Hidden = new[] { "TotalCount" },
            Statuses = new[] { "Active", "Inactive" },
            Load = c => c.S.Patients.ListAll(c.User, c.Search, c.Status, c.PageRequest),
            Actions = new[]
            {
                New("registerPatient", "patients.create", x => { var id = x.S.Patients.Register(x.User, PatientFrom(x), x.Bool("IgnoreDuplicates")); return new ActionResult { MessageKey = "msg.patientRegistered", OpenPatientId = id }; }, PatientFields(true)),
                new ActionDef { Code = "openPatient", LabelKey = "a.openPatient", Permission = "patients.view", Run = x => { x.S.Patients.Get(x.User, x.Id); return new ActionResult { MessageKey = "common.done", OpenPatientId = x.Id }; } }, // sekme açılmadan önce servis yetki ve kapsam denetimi
                Act("deactivatePatient", "patients.delete", x => { x.S.Patients.SetActive(x.User, x.Id, false); return Ok(); }) with { Confirm = true, Style = ActionStyle.Danger, EnabledFor = r => (bool)r["IsActive"] },
                Act("activatePatient", "patients.delete", x => { x.S.Patients.SetActive(x.User, x.Id, true); return Ok(); }) with { EnabledFor = r => !(bool)r["IsActive"] },
                Act("requestPatientRemoval", "patients.delete", x => { x.S.Patients.RequestRemoval(x.User,x.Id,x.Str("Reason")); return Ok(); }, Memo("Reason",true,300)) with { Style=ActionStyle.Danger },
            },
        },
    };

    private static IEnumerable<ViewDef> AppointmentViews() => new[]
    {
        new ViewDef
        {
            Code = "appointments", Module = "appointments", TitleKey = "mod.appointments", Permission = "appointments.view", HasSearch = true, Dates = DateFilter.Around, DaysBack = 7, DaysForward = 7,
            Statuses = new[] { "Scheduled", "CheckedIn", "InExam", "Completed", "Cancelled", "NoShow" }, PatientColumn = "PatientId",
            Load = c => c.S.Appointments.List(c.User, c.From.Date, c.To.Date.AddDays(1), null, null, c.Status, c.Search, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("book", "appointments.create", x => { x.S.Appointments.Book(x.User, x.Int("PatientId"), x.Int("DoctorId"), x.Date("Slot"), x.Str("Source") ?? "Desktop", NullIfEmpty(x.Str("Notes"))); return Ok("msg.booked"); },
                    Pick("PatientId", LookupKind.Patient), Pick("DoctorId", LookupKind.Doctor), Day("Day", def: _ => DateTime.Today.AddDays(1)), SlotOf(), Ch("Source", "Desktop", "Phone"), Memo("Notes", false, 500)),
                Act("reschedule", "appointments.edit", x => { x.S.Appointments.Reschedule(x.User, x.Id, x.Date("Slot"), x.Int("DoctorId")); return Ok(); },
                    Pick("DoctorId", LookupKind.Doctor, def: Col("DoctorId")), Day("Day", def: _ => DateTime.Today.AddDays(1)), SlotOf()) with { EnabledFor = StatusIn("Scheduled") },
                Act("checkIn", "queue.edit", x => Ok("msg.queueNo", x.S.Appointments.CheckIn(x.User, x.Id))) with { EnabledFor = r => StatusIn("Scheduled")(r) && r.Table.Columns.Contains("StartAt") && r["StartAt"] is DateTime st && AppointmentService.ToLocal(st).Date == AppointmentService.ToLocal(DateTime.UtcNow).Date },
                Act("cancelAppointment", "appointments.edit", x => { x.S.Appointments.Cancel(x.User, x.Id, x.Str("Reason")); return Ok(); }, Memo("Reason", true, 300)) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Scheduled") },
            },
        },
        new ViewDef
        {
            Code = "apptRequests", Module = "appointments", TitleKey = "v.apptRequests", Permission = "appointments.view", Visible = u => !u.IsDoctorAssistant && (u.StaffType != "Doctor" || Scope.FullClinical(u)), Dates = DateFilter.Past, DaysBack = 30,
            Statuses = new[] { "AwaitingCall", "Confirmed", "Rejected" }, PatientColumn = "PatientId", Hidden = new[] { "RowVer", "DoctorId", "AppointmentId" },
            Load = c => c.S.WebRequests.AppointmentRequests(c.User, c.Status, c.FromUtc, c.ToUtc, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "d.samePhone", Load = x => x.S.WebRequests.PatientsByPhone(x.User, x.Id) } },
            Actions = new[]
            {
                Act("confirmRequest", "appointments.create", x =>
                {
                    var pid = x.IntN("PatientId");
                    PatientInput np = null;
                    if (pid == null)
                    {
                        if (string.IsNullOrWhiteSpace(x.Str("FirstName")) || string.IsNullOrWhiteSpace(x.Str("LastName")) || x.DateN("BirthDate") == null || string.IsNullOrWhiteSpace(x.Str("Gender")))
                            throw new ValidationException("err.confirm.patient", "FirstName", "LastName", "BirthDate", "Gender");
                        np = new PatientInput { FirstName = x.Str("FirstName"), LastName = x.Str("LastName"), BirthDate = x.Date("BirthDate"), Gender = x.Str("Gender"), IdType = "None",
                            Phone = x.Str("Phone"), Email = NullIfEmpty(x.Str("Email")) };
                    }
                    var appt = x.S.WebRequests.Confirm(x.User, x.Id, pid, np, NullIfEmpty(x.Str("Note")));
                    return Ok("msg.requestConfirmed", appt);
                },
                    Pick("PatientId", LookupKind.Patient, false),
                    Txt("FirstName", false, 60) with { Default = r => FirstNameOf(r) }, Txt("LastName", false, 60) with { Default = r => LastNameOf(r) },
                    Day("BirthDate", false) with { Default = null }, ChOpt("Gender", "F", "M"),
                    Txt("Phone", false, 30) with { Default = Col("Phone") }, Txt("Email", false, 150), Memo("Note", false, 300)) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("AwaitingCall") },
                Act("callAttempt", "appointments.create", x => { x.S.WebRequests.LogCallAttempt(x.User, x.Id, NullIfEmpty(x.Str("Note"))); return Ok(); }, Memo("Note", false, 300)) with { EnabledFor = StatusIn("AwaitingCall") },
                Act("rejectRequest", "appointments.edit", x => { x.S.WebRequests.Reject(x.User, x.Id, x.Str("Reason")); return Ok(); }, Memo("Reason", true, 300)) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("AwaitingCall") },
            },
        },
        new ViewDef
        {
            Code = "queue", Module = "queue", TitleKey = "mod.queue", Permission = "queue.view", PatientColumn = "PatientId", Hidden = new[] { "AppointmentId" },
            Dates = DateFilter.Around, DaysBack = 0, DaysForward = 0,
            Load = c => c.S.Appointments.Queue(c.User, null, c.From.Date, endLocal: c.To.Date, pageRequest: c.PageRequest),
            Actions = new[]
            {
                Act("qCall", "queue.edit", x => { x.S.Appointments.QueueAction(x.User, x.Id, "call"); return Ok(); }) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("Waiting", "OnHold", "Called") },
                Act("qNoShow", "queue.edit", x => { x.S.Appointments.QueueAction(x.User, x.Id, "noshow"); return Ok(); }) with { EnabledFor = StatusIn("Waiting", "Called", "OnHold"), Confirm=true },
                Act("qHold", "queue.edit", x => { x.S.Appointments.QueueAction(x.User, x.Id, "hold"); return Ok(); }) with { EnabledFor = StatusIn("Waiting", "Called") },
                Act("qStart", "queue.edit", x => { x.S.Appointments.QueueAction(x.User, x.Id, "start"); return Ok(); }) with { EnabledFor = StatusIn("Called", "Waiting") },
                Act("qDone", "queue.edit", x => { x.S.Appointments.QueueAction(x.User, x.Id, "done"); return Ok(); }) with { EnabledFor = StatusIn("InExam") },
            },
        },
        new ViewDef
        {
            Code = "schedules", Module = "appointments", TitleKey = "v.schedules", Permission = "appointments.edit",
            Load = c => c.S.Appointments.ScheduleDoctors(c.User, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.schedules", Load = x => x.S.Appointments.Schedule(x.User, x.Id) } },
            Actions = new[]
            {
                Act("setSchedule", "appointments.edit", x =>
                {
                    TimeSpan? st = x.Bool("Off") ? null : TimeSpan.Parse(x.Str("StartTime")); TimeSpan? en = x.Bool("Off") ? null : TimeSpan.Parse(x.Str("EndTime"));
                    x.S.Appointments.SetSchedule(x.User, x.Id, x.Int("DayOfWeek"), st, en, x.Int("SlotMinutes"), NullIfEmpty(x.Str("Room"))); return Ok();
                }, Num("DayOfWeek", true, 0, 6), Ch("StartTime", "08:00", "08:30", "09:00", "10:00", "13:00"), Ch("EndTime", "12:00", "16:00", "16:30", "17:00", "18:00"), Num("SlotMinutes", true, 5, 120, _ => 15), Txt("Room", false, 30), Flag("Off")),
                Act("timeOff", "appointments.edit", x => { x.S.Appointments.AddTimeOff(x.User, x.Id, x.Date("Start"), x.Date("End"), x.Str("Reason")); return Ok(); }, Day("Start"), Day("End"), Txt("Reason", true, 200)),
            },
        },
    };

    private static IEnumerable<ViewDef> ClinicalViews() => new[]
    {
        new ViewDef
        {
            Code = "worklist", Module = "exams", TitleKey = "v.worklist", Permission = "exams.view", PatientColumn = "PatientId", Hidden = new[] { "AppointmentId", "ExamId" },
            HasSearch = true, Dates = DateFilter.Around, DaysBack = 7, DaysForward = 7,
            Load = c => c.S.Clinical.DoctorWorklist(c.User, c.From, c.To, c.Search, pageRequest: c.PageRequest),
            Actions = new[]
            {
                new ActionDef { Code = "startExam", LabelKey = "a.startExam", Permission = "exams.create", Style = ActionStyle.Primary, OpensView = "exam", EnabledFor = r => r["ExamId"] is int || (r["Status"] is "Scheduled" or "CheckedIn" or "InExam") },
            },
        },
        new ViewDef
        {
            Code = "consultations", Module = "consultations", TitleKey = "mod.consultations", Permission = "consultations.view", PatientColumn = "PatientId",
            Load = c => c.S.Clinical.Consultations(c.User, true, pageRequest: c.PageRequest),
            Actions = new[]
            {
                Act("answerConsult", "consultations.edit", x => { x.S.Clinical.AnswerConsultation(x.User, x.Id, x.Str("Answer")); return Ok(); }, Memo("Answer")) with { EnabledFor = StatusIn("Requested", "Accepted") },
            },
        },
        new ViewDef
        {
            Code = "consultationsOut", Module = "consultations", TitleKey = "v.consultationsOut", Permission = "consultations.view", PatientColumn = "PatientId",
            Load = c => c.S.Clinical.Consultations(c.User, false, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("requestConsult", "consultations.create", x => { x.S.Clinical.RequestConsultation(x.User, x.Int("PatientId"), null, x.Int("SpecialtyId"), x.IntN("DoctorId"), x.Str("Question"), x.Str("Urgency")); return Ok(); },
                    Pick("PatientId", LookupKind.Patient), Pick("SpecialtyId", LookupKind.Specialty), Pick("DoctorId", LookupKind.Doctor, false), Memo("Question"), Ch("Urgency", "Routine", "Urgent")),
            },
        },
        new ViewDef
        {
            Code = "nurseTasks", Module = "nursing", TitleKey = "v.nurseTasks", Permission = "nursing.view", PatientColumn = "PatientId", Statuses = new[] { "Pending", "Done", "Skipped" },
            Load = c => c.S.Clinical.NurseTasks(c.User, false, c.Status, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("addNurseTask", "nursing.create", x => { x.S.Clinical.AddNurseTask(x.User, x.Int("PatientId"), x.IntN("AdmissionId"), x.Int("NurseId"), x.Str("TaskType"), x.Str("Description"), x.Utc("Due")); return Ok(); },
                    Pick("PatientId", LookupKind.Patient), Pick("AdmissionId", LookupKind.ActiveAdmission, false), Pick("NurseId", LookupKind.Nurse), Ch("TaskType", "Vitals", "Medication", "WoundCare", "Mobilization", "Hygiene", "Education", "Other"), Memo("Description", true, 500), When("Due", def: _ => DateTime.Now.AddHours(1))),
                Act("completeTask", "nursing.edit", x => { x.S.Clinical.CompleteNurseTask(x.User, x.Id, true, NullIfEmpty(x.Str("Note"))); return Ok(); }, Memo("Note", false, 500)) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("Pending") },
                Act("skipTask", "nursing.edit", x => { x.S.Clinical.CompleteNurseTask(x.User, x.Id, false, x.Str("Note")); return Ok(); }, Memo("Note", true, 500)) with { EnabledFor = StatusIn("Pending") },
                Act("vitals", "nursing.edit", x =>
                {
                    x.S.Clinical.RecordVitals(x.User, new VitalsInput { PatientId = x.RowInt("PatientId"), Pulse = x.IntN("Pulse"), Systolic = x.IntN("Systolic"), Diastolic = x.IntN("Diastolic"), Temperature = x.DecN("Temperature"), SpO2 = x.IntN("SpO2"), RespRate = x.IntN("RespRate"), PainScore = x.IntN("PainScore") });
                    return Ok();
                }, Num("Pulse", false, 20, 250), Num("Systolic", false, 40, 280), Num("Diastolic", false, 20, 180), Dec("Temperature", false, 30, 45), Num("SpO2", false, 40, 100), Num("RespRate", false, 4, 80), Num("PainScore", false, 0, 10)),
                Act("administerMed", "nursing.create", x => { x.S.Clinical.RecordMedicationAdministration(x.User, x.RowInt("PatientId"), x.IntN("AdmissionId"), x.Int("MedicationId"), x.Str("Dose"), x.Str("Route"), NullIfEmpty(x.Str("Note"))); return Ok(); },
                    Pick("AdmissionId", LookupKind.ActiveAdmission, false), Pick("MedicationId", LookupKind.Medication), Txt("Dose", true, 50), Ch("Route", "PO", "IV", "IM", "SC", "Topical", "Inhaled"), Memo("Note", false, 300)),
            },
        },
        new ViewDef
        {
            Code = "handovers", Module = "nursing", TitleKey = "v.handovers", Permission = "nursing.view",
            Load = c => c.S.Clinical.Handovers(c.User, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("handover", "nursing.create", x => { x.S.Clinical.Handover(x.User, x.Int("WardId"), x.Int("NurseId"), x.Str("Note")); return Ok(); }, Pick("WardId", LookupKind.Ward), Pick("NurseId", LookupKind.Nurse), Memo("Note", true, 2000)),
            },
        },
    };
}
