using System.Data;
using MEDORA.Core.Imaging;
using MEDORA.Data.Services;

namespace MEDORA.Data.Workspace;

public static partial class WorkspaceCatalog
{
    private static IEnumerable<ViewDef> DiagnosticViews() => new[]
    {
        new ViewDef
        {
            Code = "radiology", Module = "radiology", TitleKey = "v.radWorklist", Permission = "radiology.view", HasSearch = true, PatientColumn = "PatientId",
            Statuses = new[] { "Requested", "Scheduled", "ImagesReady", "Reporting", "PendingApproval", "Approved", "Cancelled" },
            Load = c => c.S.Radiology.Worklist(c.User, c.Status, null, c.Search, pageRequest: c.PageRequest),
            Actions = new[]
            {
                new ActionDef { Code = "openPacs", LabelKey = "a.openPacs", Permission = "radiology.view", Style = ActionStyle.Primary, OpensView = "pacs" },
                New("newRadOrder", "radiology.create", x => { x.S.Radiology.CreateOrder(x.User, x.Int("PatientId"), null, x.Int("ProcedureId"), x.Str("Priority"), x.Str("ClinicalInfo")); return Ok(); },
                    Pick("PatientId", LookupKind.Patient), Pick("ProcedureId", LookupKind.RadProcedure), Ch("Priority", "Routine", "Urgent"), Memo("ClinicalInfo", true, 1000)) with { Style = ActionStyle.Normal },
                Act("uploadImages", "radiology.edit", x => { var files=x.Values["Files"] is List<(string Name, byte[] Data)> list ? list.Select(f=>new UploadFile(f.Name,f.Data)).ToList() : x.File("Files") is {} one ? new List<UploadFile>{new(one.Name,one.Data)} : new List<UploadFile>(); x.S.Radiology.UploadSeries(x.User,x.Id,x.Str("Description"),files,false,null); return Ok(); }, Txt("Description",true,120), new FieldDef {Name="Files",LabelKey="f.Files",Type=FieldType.File,Required=true,Multi=true,FileFilter="DICOM/PNG/JPEG|*.dcm;*.dicom;*.png;*.jpg;*.jpeg"}) with {EnabledFor=StatusIn("Requested","Scheduled","ImagesReady","Reporting","PendingApproval")},
                Act("scheduleRad", "radiology.edit", x => { x.S.Radiology.Schedule(x.User, x.Id, x.Utc("At")); return Ok(); }, When("At", def: _ => DateTime.Now.AddHours(2))) with { EnabledFor = StatusIn("Requested", "Scheduled") },
                Act("archiveRad", "radiology.approve", x => { x.S.Radiology.Archive(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Approved") },
                Act("cancelRad", "radiology.create", x => { x.S.Radiology.Cancel(x.User, x.Id, x.Str("Reason")); return Ok(); }, Memo("Reason", true, 300)) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Requested", "Scheduled") },
            },
            Details = new[] { new DetailDef { TitleKey = "v.radReports", Load = x => x.S.Radiology.Reports(x.User, x.Id) } },
        },
        new ViewDef
        {
            Code = "lab", Module = "lab", TitleKey = "v.labWorklist", Permission = "lab.view", HasSearch = true, PatientColumn = "PatientId",
            Statuses = new[] { "Ordered", "Collected", "Accepted", "Resulted", "Approved", "Rejected", "Cancelled" },
            Load = c => c.S.Lab.Worklist(c.User, c.Status, c.Search, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.labResults", Load = x => x.S.Lab.Results(x.User, x.Id) } },
            Actions = new[]
            {
                New("newLabOrder", "lab.create", x => { var ids = x.S.Lab.CreateOrder(x.User, x.Int("PatientId"), null, x.Ids("TestIds"), x.Str("Priority")); return Ok("msg.labOrders", ids.Count); },
                    Pick("PatientId", LookupKind.Patient), Many("TestIds", LookupKind.LabTest), Ch("Priority", "Routine", "Urgent")),
                Act("labReport", "lab.view", x => new ActionResult { MessageKey = "common.done", File = ($"MEDORA_Lab_{x.Row["SampleNo"]}.pdf", x.S.Lab.ResultPdf(x.User, x.Id, x.S.System.Logo(), x.Lang == "en" ? x.S.System.Setting("hospital.nameEn") : x.S.System.Setting("hospital.name"))) })
                    with { EnabledFor = StatusIn("Resulted", "Approved") },
                Act("barcode", "lab.view", x =>
                {
                    var l = x.S.Lab.Label(x.User, x.Id); // satırdaki değere güvenilmez; yetki ve kapsam serviste denetlenir
                    return new ActionResult { MessageKey = "msg.barcode", File = ($"{l.SampleNo}.png", BarcodeLabel.Render(l.SampleNo, $"{l.SampleType} {AppointmentService.ToLocal(l.OrderedAt):dd.MM.yyyy HH:mm}")) };
                }),
                Act("collect", "lab.edit", x => { x.S.Lab.Collect(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Ordered") },
                Act("accept", "lab.edit", x => { x.S.Lab.Accept(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Collected") },
                Act("rejectSample", "lab.edit", x => { x.S.Lab.Reject(x.User, x.Id, x.Str("Reason")); return Ok(); }, Memo("Reason", true, 300)) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Collected", "Accepted") },
                new ActionDef { Code = "enterResults", LabelKey = "a.enterResults", Permission = "lab.edit", Style = ActionStyle.Primary, OpensView = "labResults", EnabledFor = StatusIn("Accepted", "Resulted") },
                Act("approveLab", "lab.approve", x => { x.S.Lab.Approve(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Resulted") },
                Act("cancelLab", "lab.create", x => { x.S.Lab.Cancel(x.User, x.Id); return Ok(); }) with { Confirm = true, Style = ActionStyle.Danger, EnabledFor = StatusIn("Ordered") },
            },
        },
    };

    private static IEnumerable<ViewDef> OperationViews() => new[]
    {
        new ViewDef
        {
            Code = "emergency", Module = "emergency", TitleKey = "mod.emergency", Permission = "emergency.view", PatientColumn = "PatientId",
            Load = c => c.S.Operations.EmergencyBoard(c.User, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("registerEr", "emergency.create", x => { x.S.Operations.RegisterEmergency(x.User, x.Int("PatientId"), x.Str("ArrivalMode"), x.Str("Triage"), x.Str("Complaint")); return Ok(); },
                    Pick("PatientId", LookupKind.Patient), Ch("ArrivalMode", "WalkIn", "Ambulance", "Referral"), Ch("Triage", "Red", "Yellow", "Green"), Memo("Complaint", true, 500)),
                Act("takeEr", "emergency.edit", x => { x.S.Operations.TakeEmergency(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Waiting") },
                Act("triage", "emergency.edit", x => { x.S.Operations.SetTriage(x.User, x.Id, x.Str("Triage")); return Ok(); }, Ch("Triage", "Red", "Yellow", "Green")) with { EnabledFor = StatusIn("Waiting", "InTreatment", "Observation") },
                Act("disposition", "emergency.edit", x => { x.S.Operations.Disposition(x.User, x.Id, x.Str("Disposition"), x.Str("Note"), x.IntN("BedId")); return Ok(); },
                    Ch("Disposition", "Discharged", "Observation", "Admitted", "Referred"), Memo("Note", true, 1000), Pick("BedId", LookupKind.AvailableBed, false)) with { EnabledFor = StatusIn("InTreatment", "Observation", "Waiting") },
            },
        },
        new ViewDef
        {
            Code = "beds", Module = "inpatient", TitleKey = "v.bedBoard", Permission = "inpatient.view", HasSearch = true, PatientColumn = "PatientId", Hidden = new[] { "RowVer", "AdmissionId" },
            Statuses = new[] { "Available", "Occupied", "Reserved", "Cleaning", "OutOfService" },
            Load = c => { if (c.PageRequest != null) return c.S.Operations.BedBoard(c.User, null, c.PageRequest, c.Search, c.Status); var t = c.S.Operations.BedBoard(c.User, null); if (c.Status != null) t = Where(t, r => (string)r["Status"] == c.Status); return Filter(t, c.Search, "WardCode", "WardName", "PatientName", "PatientNo", "RoomNo"); },
            Actions = new[]
            {
                Act("admit", "inpatient.create", x => { x.S.Operations.Admit(x.User, x.Int("PatientId"), x.Id, x.Int("DoctorId"), x.Str("Source"), x.Str("Reason")); return Ok(); },
                    Pick("PatientId", LookupKind.Patient), Pick("DoctorId", LookupKind.Doctor), Ch("Source", "Outpatient", "Emergency", "Surgery", "Transfer"), Memo("Reason", true, 500)) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("Available") },
                Act("bedStatus", "inpatient.edit", x => { x.S.Operations.SetBedStatus(x.User, x.Id, x.Str("Status")); return Ok(); }, Ch("Status", "Available", "Reserved", "Cleaning", "OutOfService")) with { EnabledFor = r => r != null && (string)r["Status"] != "Occupied" },
            },
        },
        new ViewDef
        {
            Code = "admissions", Module = "inpatient", TitleKey = "v.admissions", Permission = "inpatient.view", PatientColumn = "PatientId",
            Load = c => c.S.Operations.ActiveAdmissions(c.User, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.icu", Load = x => x.S.Operations.IcuObservations(x.User, x.Id) } },
            Actions = new[]
            {
                Act("transfer", "inpatient.edit", x => { x.S.Operations.TransferBed(x.User, x.Id, x.Int("BedId"), x.Str("Reason")); return Ok(); }, Pick("BedId", LookupKind.AvailableBed), Memo("Reason", true, 300)),
                Act("discharge", "inpatient.edit", x => { x.S.Operations.Discharge(x.User, x.Id, x.Str("Summary")); return Ok(); }, Memo("Summary", true, 4000)) with { Style = ActionStyle.Primary },
                Act("icuObs", "inpatient.edit", x => { x.S.Operations.AddIcuObservation(x.User, x.Id, x.IntN("Pulse"), x.IntN("Systolic"), x.IntN("Diastolic"), x.IntN("SpO2"), x.IntN("Gcs"), NullIfEmpty(x.Str("Vent")), x.IntN("FluidIn"), x.IntN("FluidOut"), NullIfEmpty(x.Str("Note"))); return Ok(); },
                    Num("Pulse", false, 20, 250), Num("Systolic", false, 40, 280), Num("Diastolic", false, 20, 180), Num("SpO2", false, 40, 100), Num("Gcs", false, 3, 15), Txt("Vent", false, 50), Num("FluidIn", false, 0, 20000), Num("FluidOut", false, 0, 20000), Memo("Note", false, 500)),
            },
        },
        new ViewDef
        {
            Code = "surgery", Module = "surgery", TitleKey = "mod.surgery", Permission = "surgery.view", Dates = DateFilter.Around, DaysBack = 1, DaysForward = 7, PatientColumn = "PatientId", Hidden = new[] { "RoomId" },
            Load = c => c.S.Operations.SurgerySchedule(c.User, c.FromUtc, c.ToUtc, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("scheduleSurgery", "surgery.create", x => { var st = x.Date("Start"); x.S.Operations.ScheduleSurgery(x.User, x.Int("PatientId"), x.Int("RoomId"), x.Int("SurgeonId"), x.IntN("AnesthetistId"), x.Str("ProcedureName"), AppointmentService.ToUtc(st), AppointmentService.ToUtc(st.AddMinutes(x.Int("DurationMin"))), NullIfEmpty(x.Str("Notes"))); return Ok(); },
                    Pick("PatientId", LookupKind.Patient), Pick("RoomId", LookupKind.OperatingRoom), Pick("SurgeonId", LookupKind.Doctor), Pick("AnesthetistId", LookupKind.Doctor, false), Txt("ProcedureName", true, 150), When("Start", def: _ => DateTime.Today.AddDays(1).AddHours(9)), Num("DurationMin", true, 15, 720, _ => 90), Memo("Notes", false, 1000)),
                Act("checklist", "surgery.edit", x => { x.S.Operations.CompleteChecklist(x.User, x.Id); return Ok("msg.checklist"); }) with { EnabledFor = StatusIn("Planned", "Preparing") },
                Act("surgeryStatus", "surgery.edit", x => { x.S.Operations.SetSurgeryStatus(x.User, x.Id, x.Str("Status")); return Ok(); }, Ch("Status", "Preparing", "InProgress", "Completed", "Cancelled")).Transitions(Map(("Planned", new[] { "Preparing", "Cancelled" }), ("Preparing", new[] { "InProgress", "Cancelled" }), ("InProgress", new[] { "Completed" }))),
            },
        },
        Unit("delivery", x => new[]
        {
            New("planDelivery", "units.create", c => { c.S.Units.PlanDelivery(c.User, c.Int("PatientId"), c.Int("DoctorId"), c.IntN("MidwifeId"), c.Int("GestationWeeks"), c.Utc("Planned")); return Ok(); }, Pick("PatientId", LookupKind.Patient), Pick("DoctorId", LookupKind.Doctor), Pick("MidwifeId", LookupKind.Nurse, false), Num("GestationWeeks", true, 20, 44), When("Planned")),
            Act("recordDelivery", "units.edit", c => { c.S.Units.RecordDelivery(c.User, c.Id, c.Str("DeliveryType"), c.Int("WeightGr"), c.Int("Apgar1"), c.Int("Apgar5"), NullIfEmpty(c.Str("Note"))); return Ok(); }, Ch("DeliveryType", "Vaginal", "Cesarean"), Num("WeightGr", true, 300, 6500), Num("Apgar1", true, 0, 10), Num("Apgar5", true, 0, 10), Memo("Note", false, 500)) with { EnabledFor = StatusIn("Planned", "InLabor") },
        }),
        Unit("dialysis", x => new[]
        {
            New("planDialysis", "units.create", c => { c.S.Units.PlanDialysis(c.User, c.Int("PatientId"), c.Str("MachineNo"), c.Int("NurseId"), c.Utc("Planned"), c.Int("DurationMin")); return Ok(); }, Pick("PatientId", LookupKind.Patient), Txt("MachineNo", true, 20), Pick("NurseId", LookupKind.Nurse), When("Planned"), Num("DurationMin", true, 60, 480, _ => 240)),
            Act("completeDialysis", "units.edit", c => { c.S.Units.CompleteDialysis(c.User, c.Id, c.Dec("PreKg"), c.Dec("PostKg"), NullIfEmpty(c.Str("Note"))); return Ok(); }, Dec("PreKg", true, 20, 300), Dec("PostKg", true, 20, 300), Memo("Note", false, 500)) with { EnabledFor = StatusIn("Planned", "InProgress") },
        }),
        Unit("chemo", x => new[]
        {
            New("planChemo", "units.create", c => { c.S.Units.PlanChemo(c.User, c.Int("PatientId"), c.Int("DoctorId"), c.Str("Protocol"), c.Int("Cycle"), c.Utc("Planned"), c.Str("Chair")); return Ok(); }, Pick("PatientId", LookupKind.Patient), Pick("DoctorId", LookupKind.Doctor), Txt("Protocol", true, 100), Num("Cycle", true, 1, 50), When("Planned"), Txt("Chair", true, 20)),
            Act("verifyChemo", "pharmacy.approve", c => { c.S.Units.VerifyChemo(c.User, c.Id); return Ok(); }) with { EnabledFor = StatusIn("Planned") },
            Act("administerChemo", "units.edit", c => { c.S.Units.AdministerChemo(c.User, c.Id, NullIfEmpty(c.Str("Note"))); return Ok(); }, Memo("Note", false, 500)) with { EnabledFor = StatusIn("Verified") },
        }),
        Unit("nuclear", x => new[]
        {
            New("planNuclear", "units.create", c => { c.S.Units.PlanNuclear(c.User, c.Int("PatientId"), c.Str("StudyType"), c.Str("Radiopharm"), c.Utc("Planned"), c.Int("ResponsibleId")); return Ok(); }, Pick("PatientId", LookupKind.Patient), Txt("StudyType", true, 100), Txt("Radiopharm", true, 100), When("Planned"), Pick("ResponsibleId", LookupKind.Staff)),
            Act("advanceNuclear", "units.edit", c => { c.S.Units.AdvanceNuclear(c.User, c.Id, c.DecN("ActivityMBq"), NullIfEmpty(c.Str("Note"))); return Ok(); }, Dec("ActivityMBq", false, 0, 20000), Memo("Note", false, 500)) with { EnabledFor = StatusIn("Planned", "Injected", "Imaged") },
        }),
        Unit("palliative", x => new[]
        {
            New("planPalliative", "units.create", c => { c.S.Units.CreatePalliativePlan(c.User, c.Int("PatientId"), c.Int("DoctorId"), c.Str("Goals"), c.IntN("Pain"), c.Date("Review")); return Ok(); }, Pick("PatientId", LookupKind.Patient), Pick("DoctorId", LookupKind.Doctor), Memo("Goals", true, 1000), Num("Pain", false, 0, 10), Day("Review")),
            Act("reviewPalliative", "units.edit", c => { c.S.Units.ReviewPalliative(c.User, c.Id, c.IntN("Pain"), c.DateN("Review"), c.Bool("Close")); return Ok(); }, Num("Pain", false, 0, 10), Day("Review", false), Flag("Close")) with { EnabledFor = StatusIn("Active", "Reviewed") },
        }),
        Unit("pathology", x => new[]
        {
            New("receiveSpecimen", "units.edit", c => { c.S.Units.ReceiveSpecimen(c.User, c.Int("PatientId"), null, c.Str("SpecimenType")); return Ok(); }, Pick("PatientId", LookupKind.Patient), Txt("SpecimenType", true, 100)),
            Act("reportSpecimen", "units.approve", c => { c.S.Units.ReportSpecimen(c.User, c.Id, c.Str("Gross"), c.Str("Diagnosis")); return Ok(); }, Memo("Gross", true, 2000), Memo("Diagnosis", true, 2000)) with { EnabledFor = StatusIn("Received", "Grossing", "Microscopy") },
        }),
        Unit("blood", x => new[]
        {
            New("addBlood", "units.edit", c => { c.S.Units.AddBloodUnit(c.User, c.Str("ProductType"), c.Str("BloodGroup"), c.Int("VolumeMl"), c.Date("Collected"), c.Date("Expires")); return Ok(); }, Ch("ProductType", "WholeBlood", "RBC", "Plasma", "Platelet", "Cryo"), Ch("BloodGroup", "A+", "A-", "B+", "B-", "AB+", "AB-", "0+", "0-"), Num("VolumeMl", true, 20, 600, _ => 450), Day("Collected", def: _ => DateTime.Today), Day("Expires", def: _ => DateTime.Today.AddDays(35))),
            Act("bloodStatus", "units.edit", c => { c.S.Units.SetBloodStatus(c.User, c.Id, c.Str("Status"), c.IntN("PatientId"), NullIfEmpty(c.Str("Note"))); return Ok(); }, Ch("Status", "Available", "Reserved", "Issued", "Discarded"), Pick("PatientId", LookupKind.Patient, false), Memo("Note", false, 300)).Transitions(Map(("Quarantine", new[] { "Available", "Discarded" }), ("Available", new[] { "Reserved", "Discarded", "Expired" }), ("Reserved", new[] { "Issued", "Available", "Discarded" }), ("Expired", new[] { "Discarded" }))),
        }),
        Unit("sterilization", x => new[]
        {
            New("startSterile", "units.edit", c => { c.S.Units.StartSterilization(c.User, c.Str("Sets"), c.Str("Method"), c.Str("Autoclave")); return Ok(); }, Txt("Sets", true, 300), Ch("Method", "Steam", "Plasma", "EtO"), Txt("Autoclave", true, 30)),
            Act("advanceSterile", "units.edit", c => { c.S.Units.AdvanceSterilization(c.User, c.Id, NullIfEmpty(c.Str("Indicator"))); return Ok(); }, ChOpt("Indicator", "Pass", "Fail")) with { EnabledFor = StatusIn("Washing", "Packing", "Sterilizing") },
        }),
    };

    private static ViewDef Unit(string kind, Func<string, ActionDef[]> actions) => new()
    {
        Code = "unit." + kind, Module = "units", TitleKey = "v.unit." + kind, Permission = "units.view", Visible=u=>UnitsService.CanAccessUnit(u,kind), HasSearch = true, PatientColumn = "PatientId",
        Load = c => c.PageRequest == null ? Filter(c.S.Units.List(c.User, kind), c.Search, "PatientName", "PatientNo", "Status") : c.S.Units.List(c.User, kind, pageRequest: c.PageRequest, search: c.Search),
        Actions = actions(kind),
    };
}
