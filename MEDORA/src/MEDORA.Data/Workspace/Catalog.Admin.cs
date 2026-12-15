using System.Data;
using MEDORA.Data.Infrastructure;
using MEDORA.Core.Security;
using MEDORA.Data.Services;

namespace MEDORA.Data.Workspace;

public static partial class WorkspaceCatalog
{
    internal static readonly string[] GrantableRoles = Catalog.Roles.Where(r => !r.IsPatient && !r.IsSuperAdmin).Select(r => r.Code).ToArray();

    private static IEnumerable<ViewDef> HrViews() => new[]
    {
        new ViewDef { Code = "hrHome", Module = "hr", TitleKey = "v.hrHome", Permission = "hr.view", Custom = "hr" },
        new ViewDef
        {
            Code = "staff", Module = "hr", TitleKey = "v.staff", Permission = "hr.view", HasSearch = true, Hidden = new[] { "Username", "Email", "TitleEn", "OrgEn" },
            Statuses = new[] { "Active", "OnLeave", "Pending", "Left" },
            Load = c => c.S.Hr.Staff(c.User, c.Search, null, c.Status, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.staffDocs", Load = x => x.S.Hr.Documents(x.User, x.Id),
                Actions = new[] { Act("downloadDoc", "hr.view", x => { var d = x.S.Hr.DownloadDocument(x.User, x.Id); return new ActionResult { MessageKey = "msg.saved", File = (d.Name, d.Data) }; }) } } },
            Actions = new[]
            {
                New("onboard", "hr.create", x => { var r = x.S.Hr.Onboard(x.User, x.Str("FirstName"), x.Str("LastName"), x.Str("StaffType"), x.Int("OrgUnitId"), x.IntN("SpecialtyId"), x.Str("TitleTr"), NullIfEmpty(x.Str("AcademicTitle")), x.Str("Gender"), x.Date("StartDate")); return Ok("msg.onboarded", r.TicketId); },
                    Txt("FirstName", true, 60), Txt("LastName", true, 60), Ch("StaffType", "Doctor", "Nurse", "Technician", "Pharmacist", "Administrative", "Support", "IT", "Executive"), Pick("OrgUnitId", LookupKind.OrgUnit), Pick("SpecialtyId", LookupKind.Specialty, false), Txt("TitleTr", true, 60), ChOpt("AcademicTitle", "Uzm. Dr.", "Op. Dr.", "Dr. Öğr. Üyesi", "Doç. Dr.", "Prof. Dr.", "Dr."), Ch("Gender", "F", "M"), Day("StartDate", def: _ => DateTime.Today)),
                Act("offboard", "hr.approve", x => { x.S.Hr.Offboard(x.User, x.Id, x.Date("LeaveDate"), x.Str("Note")); return Ok("msg.offboarded"); }, Day("LeaveDate", def: _ => DateTime.Today), Memo("Note", true, 500)) with { Style = ActionStyle.Danger, EnabledFor = r => r != null && (string)r["Status"] != "Left" },
                Act("uploadStaffDoc", "hr.create", x => { var f = x.File("File").Value; x.S.Hr.UploadDocument(x.User, x.Id, x.Str("DocType"), x.Str("Title"), f.Name, f.Data, x.DateN("ValidUntil")); return Ok(); },
                    Ch("DocType", "Contract", "Diploma", "Certificate", "Identity", "Health", "Other"), Txt("Title", true, 150), Upload("File", true, "PDF/PNG/JPEG|*.pdf;*.png;*.jpg;*.jpeg"), Day("ValidUntil", false)),
                Act("requestLeave", "hr.create", x => { x.S.Hr.RequestLeave(x.User, x.Id, x.Str("LeaveType"), x.Date("Start"), x.Date("End"), x.Str("Reason")); return Ok(); }, Ch("LeaveType", "Annual", "Sick", "Excuse", "Unpaid", "Maternity"), Day("Start"), Day("End"), Txt("Reason", true, 300)),
                Act("assignShift", "hr.edit", x => { x.S.Hr.AssignShift(x.User, x.Id, x.Date("Date"), x.Str("ShiftType"), x.Int("OrgUnitId")); return Ok(); }, Day("Date", def: _ => DateTime.Today.AddDays(1)), Ch("ShiftType", "Day", "Evening", "Night", "OnCall"), Pick("OrgUnitId", LookupKind.OrgUnit)),
            },
        },
        new ViewDef
        {
            Code = "leaves", Module = "hr", TitleKey = "v.leaves", Permission = "hr.view", Statuses = new[] { "Pending", "Approved", "Rejected", "Cancelled" },
            Load = c => c.S.Hr.Leaves(c.User, c.Status, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("newLeave", "hr.create", x => { x.S.Hr.RequestLeave(x.User, x.Int("StaffId"), x.Str("LeaveType"), x.Date("Start"), x.Date("End"), x.Str("Reason")); return Ok("msg.leaveRequested"); },
                    Pick("StaffId", LookupKind.Staff), Ch("LeaveType", "Annual", "Sick", "Excuse", "Unpaid", "Maternity"), Day("Start", def: _ => DateTime.Today.AddDays(1)), Day("End", def: _ => DateTime.Today.AddDays(1)), Txt("Reason", true, 300)),
                Act("approveLeave", "hr.approve", x => { x.S.Hr.DecideLeave(x.User, x.Id, true, NullIfEmpty(x.Str("Note"))); return Ok(); }, Txt("Note", false, 300)) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("Pending") },
                Act("rejectLeave", "hr.approve", x => { x.S.Hr.DecideLeave(x.User, x.Id, false, x.Str("Note")); return Ok(); }, Txt("Note", true, 300)) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Pending") },
            },
        },
        new ViewDef
        {
            Code = "shifts", Module = "hr", TitleKey = "v.shifts", Permission = "hr.view", HasSearch = true, Dates = DateFilter.Around, DaysBack = 0, DaysForward = 7,
            Load = c => c.PageRequest == null ? Filter(c.S.Hr.Shifts(c.User, c.From.Date, c.To.Date), c.Search, "StaffName", "Unit") : c.S.Hr.Shifts(c.User, c.From.Date, c.To.Date, pageRequest: c.PageRequest, search: c.Search),
            Actions = new[]
            {
                New("newShift", "hr.edit", x => { x.S.Hr.AssignShift(x.User, x.Int("StaffId"), x.Date("Date"), x.Str("ShiftType"), x.Int("OrgUnitId")); return Ok(); },
                    Pick("StaffId", LookupKind.Staff), Day("Date", def: _ => DateTime.Today.AddDays(1)), Ch("ShiftType", "Day", "Evening", "Night", "OnCall"), Pick("OrgUnitId", LookupKind.OrgUnit)),
            },
        },
    };

    private static IEnumerable<ViewDef> ItViews() => new[]
    {
        new ViewDef
        {
            Code = "itAssets", Module = "it", TitleKey = "v.itAssets", Permission = "it.view", HasSearch = true, Statuses = new[] { "InStock", "Assigned", "InRepair", "Retired" },
            Load = c => c.S.Assets.ItAssets(c.User, c.Search, null, c.Status, pageRequest: c.PageRequest), Hidden = new[] { "RowVer", "AssignedStaffId" },
            Details = new[] { new DetailDef { TitleKey = "v.assetHistory", Load = x => x.S.Assets.AssetHistory(x.User, x.Id) } },
            Actions = new[]
            {
                New("addAsset", "it.create", x => { x.S.Assets.AddItAsset(x.User, x.Str("AssetTag"), x.Str("Category"), x.Str("Brand"), x.Str("Model"), x.Str("SerialNo"), NullIfEmpty(x.Str("IpAddress")), NullIfEmpty(x.Str("MacAddress")), x.Str("Location"), x.Date("PurchaseDate"), x.DateN("WarrantyEnd")); return Ok(); },
                    Txt("AssetTag", true, 30), Ch("Category", "Desktop", "Laptop", "Monitor", "Printer", "Server", "Switch", "AccessPoint", "Phone", "Tablet", "Scanner"), Txt("Brand", true, 60), Txt("Model", true, 60), Txt("SerialNo", true, 60), Txt("IpAddress", false, 45), Txt("MacAddress", false, 17), Txt("Location", true, 100), Day("PurchaseDate", def: _ => DateTime.Today), Day("WarrantyEnd", false)),
                Act("assignAsset", "it.edit", x => { x.S.Assets.AssignAsset(x.User, x.Id, x.Int("StaffId"), x.Str("Note")); return Ok(); }, Pick("StaffId", LookupKind.Staff), Txt("Note", true, 200)) with { EnabledFor = StatusIn("InStock") },
                Act("returnAsset", "it.edit", x => { x.S.Assets.ReturnAsset(x.User, x.Id, x.Bool("ToRepair")); return Ok(); }, Flag("ToRepair")) with { EnabledFor = StatusIn("Assigned") },
                Act("assetStatus", "it.edit", x => { x.S.Assets.SetAssetStatus(x.User, x.Id, x.Str("Status")); return Ok(); }, Ch("Status", "InStock", "InRepair", "Retired")) with { EnabledFor = r => r != null && (string)r["Status"] != "Assigned" },
            },
        },
        new ViewDef
        {
            Code = "licenses", Module = "it", TitleKey = "v.licenses", Permission = "it.view", Load = c => c.S.Assets.Licenses(c.User, pageRequest: c.PageRequest),
            Actions = new[] { Act("useSeat", "it.edit", x => { x.S.Assets.UseLicenseSeat(x.User, x.Id, 1); return Ok(); }), Act("freeSeat", "it.edit", x => { x.S.Assets.UseLicenseSeat(x.User, x.Id, -1); return Ok(); }) },
        },
        Tickets("ticketsMine", "mine"), Tickets("ticketsAssigned", "assigned"), Tickets("ticketsUnit", "unit"),
        new ViewDef
        {
            Code = "devices", Module = "biomed", TitleKey = "v.devices", Permission = "biomed.view", HasSearch = true, Statuses = new[] { "InService", "Maintenance", "Faulty", "Retired" }, Hidden = new[] { "RowVer" },
            Load = c => c.S.Assets.Devices(c.User, c.Search, c.Status, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.maintenance", Load = x => x.S.Assets.Maintenance(x.User, x.Id),
                Actions = new[] { Act("completeMaint", "biomed.edit", x => { x.S.Assets.CompleteMaintenance(x.User, x.Id, x.Str("Result"), x.DecN("Cost"), !x.Bool("StillFaulty")); return Ok(); }, Memo("Result", true, 1000), Dec("Cost", false, 0), Flag("StillFaulty")) with { EnabledFor = StatusIn("Planned", "InProgress") } } } },
            Actions = new[]
            {
                Act("planMaint", "biomed.create", x => { x.S.Assets.PlanMaintenance(x.User, x.Id, x.Str("MaintenanceType"), x.Date("Planned"), x.Str("Description")); return Ok(); }, Ch("MaintenanceType", "Preventive", "Calibration", "Repair"), Day("Planned", def: _ => DateTime.Today.AddDays(7)), Memo("Description", true, 1000)),
                Act("reportFault", "tickets.create", x => { x.S.Assets.ReportFault(x.User, x.Id, x.Str("Description")); return Ok(); }, Memo("Description", true, 1000)) with { Style = ActionStyle.Danger },
            },
        },
    };

    private static ViewDef Tickets(string code, string scope) => new()
    {
        Code = code, Module = "tickets", TitleKey = "v." + code, Permission = "tickets.view", HasSearch = true,
        Statuses = new[] { "Open", "InProgress", "WaitingApproval", "Resolved", "Closed", "Cancelled" },
        Load = c => c.S.Tickets.List(c.User, scope, c.Status, c.Search, pageRequest: c.PageRequest),
        Details = new[] { new DetailDef { TitleKey = "v.ticketComments", Load = x => x.S.Tickets.Comments(x.User, x.Id) } },
        Actions = new[]
        {
            New("newTicket", "tickets.create", x => { var f = x.File("Attachment"); x.S.Tickets.Create(x.User, x.Str("Category"), x.Str("Priority"), x.Str("Subject"), x.Str("Description"), x.IntN("AssetId"), f); return Ok(); },
                Ch("Category", "Computer", "Account", "Network", "MedicalDevice", "Material", "Facility", "Warehouse", "Invoice", "Leave", "Onboarding", "Offboarding", "Other"), Ch("Priority", "Normal", "High", "Critical", "Low"), Txt("Subject", true, 200), Memo("Description", true, 2000), Pick("AssetId", LookupKind.ItAsset, false), Upload("Attachment", false)),
            Act("commentTicket", "tickets.view", x => { x.S.Tickets.Comment(x.User, x.Id, x.Str("Text"), x.File("Attachment")); return Ok(); }, Memo("Text", true, 2000), Upload("Attachment", false)),
            // Yalnız talebin yönlendirildiği birimin aktif personeli listelenir; atanan kişiye bildirim gider ve "Bana atananlar" listesine düşer.
            Act("assignTicket", "tickets.edit", x => { x.S.Tickets.Assign(x.User, x.Id, int.Parse(x.Str("UserId"))); return Ok("msg.assigned"); }) with
            {
                EnabledFor = StatusIn("Open", "InProgress", "WaitingApproval"),
                DynamicFields = x =>
                {
                    var t = x.S.Tickets.Assignees(x.User, x.Id);
                    var rows = t.Rows.Cast<DataRow>().ToList();
                    return new[] { new FieldDef { Name = "UserId", LabelKey = "f.Assignee", Type = FieldType.Choice, Choices = rows.Select(r => r["Id"].ToString()).ToArray(), ChoiceTexts = rows.Select(r => $"{r["Name"]} ({r["Username"]})").ToArray() } };
                },
            },
            Act("ticketStatus", "tickets.edit", x => { x.S.Tickets.SetStatus(x.User, x.Id, x.Str("Status"), NullIfEmpty(x.Str("Resolution"))); return Ok(); }, Ch("Status", "InProgress", "WaitingApproval", "Resolved", "Closed", "Cancelled"), Memo("Resolution", false, 1000)).Transitions(Map(("Open", new[] { "InProgress", "WaitingApproval", "Resolved", "Cancelled" }), ("InProgress", new[] { "WaitingApproval", "Resolved" }), ("WaitingApproval", new[] { "InProgress", "Resolved" }), ("Resolved", new[] { "Closed", "InProgress" }))),
        },
    };

    private static IEnumerable<ViewDef> AdminViews() => new[]
    {
        new ViewDef
        {
            Code = "contracts", Module = "legal", TitleKey = "v.contracts", Permission = "legal.view", HasSearch = true,
            Load = c => c.S.Admin.Contracts(c.User, c.Search, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("addContract", "legal.create", x => { x.S.Admin.AddContract(x.User, x.Str("Title"), x.Str("Party"), x.Str("ContractType"), x.Date("Start"), x.DateN("End"), x.DecN("Amount"), NullIfEmpty(x.Str("Note")), x.File("File")); return Ok(); },
                    Txt("Title", true, 200), Txt("Party", true, 150), Ch("ContractType", "Supplier", "Service", "Lease", "Employment", "Insurance", "Other"), Day("Start", def: _ => DateTime.Today), Day("End", false), Dec("Amount", false, 0), Memo("Note", false, 1000), Upload("File", false, "PDF|*.pdf")),
                Act("contractStatus", "legal.approve", x => { x.S.Admin.SetContractStatus(x.User, x.Id, x.Str("Status")); return Ok(); }, Ch("Status", "InReview", "Active", "Expired", "Terminated")).Transitions(Map(("Draft", new[] { "InReview" }), ("InReview", new[] { "Active", "Draft" }), ("Active", new[] { "Expired", "Terminated" }))),
                Act("contractFile", "legal.view", x => { var f = x.S.Admin.ContractFile(x.User, x.Id); return new ActionResult { MessageKey = "msg.saved", File = (f.Name, f.Data) }; }) with { EnabledFor = r => r != null && r.Table.Columns.Contains("FileId") && r["FileId"] != DBNull.Value },
                Act("attachContract", "legal.edit", x => { var f = x.File("File").Value; x.S.Admin.AttachContractFile(x.User, x.Id, f.Name, f.Data); return Ok("msg.saved"); }, Upload("File", true, "PDF|*.pdf")),
            },
        },
        new ViewDef
        {
            Code = "incidents", Module = "security", TitleKey = "v.incidents", Permission = "security.view", Statuses = new[] { "Open", "Investigating", "Closed" },
            Load = c => c.S.Admin.Incidents(c.User, c.Status, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("reportIncident", "security.create", x => { x.S.Admin.ReportIncident(x.User, x.Utc("Occurred"), x.Str("Location"), x.Str("IncidentType"), x.Str("Severity"), x.Str("Description")); return Ok(); },
                    When("Occurred", def: _ => DateTime.Now), Txt("Location", true, 100), Ch("IncidentType", "Theft", "Violence", "Access", "Fire", "Lost", "Other"), Ch("Severity", "Low", "Medium", "High"), Memo("Description", true, 2000)),
                Act("updateIncident", "security.edit", x => { x.S.Admin.UpdateIncident(x.User, x.Id, x.Str("Status"), NullIfEmpty(x.Str("Resolution"))); return Ok(); }, Ch("Status", "Investigating", "Closed"), Memo("Resolution", false, 2000)).Transitions(Map(("Open", new[] { "Investigating", "Closed" }), ("Investigating", new[] { "Closed" }))),
            },
        },
        new ViewDef
        {
            Code = "cleaning", Module = "cleaning", TitleKey = "mod.cleaning", Permission = "cleaning.view", Dates = DateFilter.Around, DaysBack = 1, DaysForward = 2,
            Load = c => c.S.Admin.CleaningTasks(c.User, c.FromUtc, c.ToUtc, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("planCleaning", "cleaning.create", x => { x.S.Admin.PlanCleaning(x.User, x.Str("Area"), x.Str("TaskType"), x.Utc("Planned"), x.Int("StaffId")); return Ok(); }, Txt("Area", true, 100), Ch("TaskType", "Routine", "Terminal", "Spill", "BedTurnover"), When("Planned", def: _ => DateTime.Now.AddHours(1)), Pick("StaffId", LookupKind.Staff)),
                Act("completeCleaning", "cleaning.edit", x => { x.S.Admin.CompleteCleaning(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Planned") },
                Act("verifyCleaning", "cleaning.approve", x => { x.S.Admin.VerifyCleaning(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Done") },
            },
        },
        new ViewDef
        {
            Code = "cafeteria", Module = "cafeteria", TitleKey = "mod.cafeteria", Permission = "cafeteria.view", Dates = DateFilter.Around, DaysBack = 0, DaysForward = 7,
            Load = c => c.S.Admin.Menus(c.User, c.From.Date, c.To.Date, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("saveMenu", "cafeteria.create", x => { x.S.Admin.SaveMenu(x.User, x.Date("Date"), x.Str("Meal"), x.Str("DietType"), x.Str("MenuTr"), x.Str("MenuEn"), x.IntN("Portions")); return Ok(); },
                    Day("Date", def: _ => DateTime.Today.AddDays(1)), Ch("Meal", "Breakfast", "Lunch", "Dinner"), Ch("DietType", "Standard", "Diabetic", "LowSalt", "Soft", "Staff"), Memo("MenuTr", true, 500), Memo("MenuEn", true, 500), Num("Portions", false, 0, 5000)),
                Act("advanceMenu", "cafeteria.approve", x => { x.S.Admin.AdvanceMenu(x.User, x.Id, x.IntN("Served")); return Ok(); }, Num("Served", false, 0, 5000)) with { EnabledFor = StatusIn("Planned", "Approved") },
            },
        },
        new ViewDef
        {
            Code = "audits", Module = "quality", TitleKey = "v.audits", Permission = "quality.view",
            Load = c => c.S.Admin.Audits(c.User, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.actions", Load = x => x.S.Admin.Actions(x.User, x.Id),
                Actions = new[] { Act("closeAction", "quality.approve", x => { x.S.Admin.CloseAction(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Open", "Overdue") } } } },
            Actions = new[]
            {
                New("planAudit", "quality.create", x => { x.S.Admin.PlanAudit(x.User, x.Str("Title"), x.Str("Area"), x.Date("Date")); return Ok(); }, Txt("Title", true, 200), Txt("Area", true, 100), Day("Date", def: _ => DateTime.Today.AddDays(7))),
                Act("completeAudit", "quality.edit", x => { x.S.Admin.CompleteAudit(x.User, x.Id, x.Int("Score")); return Ok(); }, Num("Score", true, 0, 100)) with { EnabledFor = StatusIn("Planned") },
                Act("addAction", "quality.create", x => { x.S.Admin.AddAction(x.User, x.Id, x.Str("Description"), x.Int("StaffId"), x.Date("Due")); return Ok(); }, Memo("Description", true, 1000), Pick("StaffId", LookupKind.Staff), Day("Due", def: _ => DateTime.Today.AddDays(30))),
            },
        },
        new ViewDef
        {
            Code = "complaints", Module = "complaints", TitleKey = "mod.complaints", Permission = "complaints.view", Statuses = new[] { "New", "Investigating", "Resolved", "Closed" },
            Load = c => c.S.Admin.Complaints(c.User, c.Status, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("addComplaint", "complaints.create", x => { x.S.Admin.AddComplaint(x.User, x.IntN("PatientId"), x.Str("Channel"), x.Str("Subject"), x.Str("Description")); return Ok(); }, Pick("PatientId", LookupKind.Patient, false), Ch("Channel", "Desk", "Phone", "Form", "Web"), Txt("Subject", true, 200), Memo("Description", true, 2000)),
                Act("handleComplaint", "complaints.edit", x => { x.S.Admin.HandleComplaint(x.User, x.Id, x.Str("Status"), x.IntN("StaffId"), NullIfEmpty(x.Str("Resolution"))); return Ok(); }, Ch("Status", "Investigating", "Resolved", "Closed"), Pick("StaffId", LookupKind.Staff, false), Memo("Resolution", false, 2000)),
            },
        },
        new ViewDef
        {
            Code = "decisions", Module = "management", TitleKey = "mod.management", Permission = "management.view",
            Load = c => c.S.Admin.Decisions(c.User, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("addDecision", "management.create", x => { x.S.Admin.AddDecision(x.User, x.Int("OrgUnitId"), x.Str("Title"), x.Str("Description"), x.Int("StaffId"), x.DateN("Due")); return Ok(); }, Pick("OrgUnitId", LookupKind.OrgUnit), Txt("Title", true, 200), Memo("Description", true, 2000), Pick("StaffId", LookupKind.Staff), Day("Due", false)),
                Act("decisionStatus", "management.approve", x => { x.S.Admin.SetDecisionStatus(x.User, x.Id, x.Str("Status")); return Ok(); }, Ch("Status", "Approved", "InProgress", "Completed", "Cancelled")).Transitions(Map(("Draft", new[] { "Approved", "Cancelled" }), ("Approved", new[] { "InProgress", "Cancelled" }), ("InProgress", new[] { "Completed" }))),
            },
        },
    };

    private static IEnumerable<ViewDef> WebViews() => new[]
    {
        new ViewDef
        {
            Code = "webPages", Module = "web", TitleKey = "v.webPages", Permission = "web.view", Hidden = new[] { "RowVer" },
            Load = c => c.S.Web.Pages(c.User, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.revisions", Load = x => x.S.Web.PageRevisions(x.User, x.Id) } },
            Actions = new[]
            {
                New("newPage", "web.create", x => { x.S.Web.SavePage(x.User, null, x.Str("Slug"), x.Str("Section"), x.Str("TitleTr"), x.Str("TitleEn"), x.Str("BodyTr"), x.Str("BodyEn"), null, null); return Ok(); },
                    Txt("Slug", true, 80), Ch("Section", "Corporate", "Visitor", "Services", "Legal", "Home"), Txt("TitleTr", true, 200), Txt("TitleEn", true, 200), Memo("BodyTr", true, 20000), Memo("BodyEn", true, 20000)),
                Act("editPage", "web.edit", x => { dynamic p = x.S.Web.Page(x.User, x.Id); x.S.Web.SavePage(x.User, x.Id, (string)p.Slug, (string)p.Section, x.Str("TitleTr"), x.Str("TitleEn"), x.Str("BodyTr"), x.Str("BodyEn"), (int?)p.ImageId, (byte[])x.Row["RowVer"]); return Ok("msg.draftSaved"); }) with
                {
                    DynamicFields = x => { dynamic p = x.S.Web.Page(x.User, x.Id); return new[] { Txt("TitleTr", true, 200) with { Default = _ => (string)p.TitleTr }, Txt("TitleEn", true, 200) with { Default = _ => (string)p.TitleEn }, Memo("BodyTr", true, 20000) with { Default = _ => (string)p.BodyTr }, Memo("BodyEn", true, 20000) with { Default = _ => (string)p.BodyEn } }; },
                },
                Act("publishPage", "web.approve", x => { x.S.Web.PublishPage(x.User, x.Id, true); return Ok(); }) with { Style = ActionStyle.Primary },
                Act("withdrawPage", "web.approve", x => { x.S.Web.PublishPage(x.User, x.Id, false); return Ok(); }) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Published") },
            },
        },
        new ViewDef
        {
            Code = "webPosts", Module = "web", TitleKey = "v.webPosts", Permission = "web.view",
            Load = c => c.S.Web.Posts(c.User, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("newPost", "web.create", x => { x.S.Web.SavePost(x.User, null, x.Str("Kind"), x.Str("Category"), x.Str("TitleTr"), x.Str("TitleEn"), x.Str("SummaryTr"), x.Str("SummaryEn"), x.Str("BodyTr"), x.Str("BodyEn"), null); return Ok(); },
                    Ch("Kind", "Announcement", "Article"), Txt("Category", true, 60), Txt("TitleTr", true, 200), Txt("TitleEn", true, 200), Memo("SummaryTr", true, 400), Memo("SummaryEn", true, 400), Memo("BodyTr", true, 20000), Memo("BodyEn", true, 20000)),
                Act("editPost", "web.edit", x => { dynamic p = x.S.Web.Post(x.User, x.Id); x.S.Web.SavePost(x.User, x.Id, (string)p.Kind, (string)p.Category, x.Str("TitleTr"), x.Str("TitleEn"), x.Str("SummaryTr"), x.Str("SummaryEn"), x.Str("BodyTr"), x.Str("BodyEn"), (int?)p.ImageId); return Ok("msg.draftSaved"); }) with
                {
                    DynamicFields = x => { dynamic p = x.S.Web.Post(x.User, x.Id); return new[] { Txt("TitleTr", true, 200) with { Default = _ => (string)p.TitleTr }, Txt("TitleEn", true, 200) with { Default = _ => (string)p.TitleEn }, Memo("SummaryTr", true, 400) with { Default = _ => (string)p.SummaryTr }, Memo("SummaryEn", true, 400) with { Default = _ => (string)p.SummaryEn }, Memo("BodyTr", true, 20000) with { Default = _ => (string)p.BodyTr }, Memo("BodyEn", true, 20000) with { Default = _ => (string)p.BodyEn } }; },
                },
                Act("publishPost", "web.approve", x => { x.S.Web.PublishPost(x.User, x.Id, true); return Ok(); }) with { Style = ActionStyle.Primary },
                Act("withdrawPost", "web.approve", x => { x.S.Web.PublishPost(x.User, x.Id, false); return Ok(); }) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Published") },
            },
        },
        new ViewDef
        {
            Code = "webMenu", Module = "web", TitleKey = "v.webMenu", Permission = "web.view",
            Load = c => c.S.Web.MenuItems(c.User, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("newMenuItem", "web.create", x => { x.S.Web.SaveMenuItem(x.User, null, x.IntN("ParentId"), x.Str("LabelTr"), x.Str("LabelEn"), x.Str("Url"), x.Int("SortOrder"), true); return Ok(); }, Num("ParentId", false, 1), Txt("LabelTr", true, 80), Txt("LabelEn", true, 80), Txt("Url", true, 200), Num("SortOrder", true, 0, 999, _ => 50)),
                Act("editMenuItem", "web.edit", x => { x.S.Web.SaveMenuItem(x.User, x.Id, x.IntN("ParentId"), x.Str("LabelTr"), x.Str("LabelEn"), x.Str("Url"), x.Int("SortOrder"), !x.Bool("Passive")); return Ok(); },
                    Num("ParentId", false, 1, null, Col("ParentId")), Txt("LabelTr", true, 80) with { Default = Col("LabelTr") }, Txt("LabelEn", true, 80) with { Default = Col("LabelEn") }, Txt("Url", true, 200) with { Default = Col("Url") }, Num("SortOrder", true, 0, 999, Col("SortOrder")), Flag("Passive")),
                Act("deleteMenuItem", "web.delete", x => { x.S.Web.DeleteMenuItem(x.User, x.Id); return Ok(); }) with { Confirm = true, Style = ActionStyle.Danger },
            },
        },
        new ViewDef
        {
            Code = "webImages", Module = "web", TitleKey = "v.webImages", Permission = "web.view",
            Load = c => c.S.Web.Images(c.User, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("uploadImage", "web.create", x => { var f = x.File("File").Value; x.S.Web.UploadImage(x.User, f.Name, f.Data, x.Str("Category"), x.Str("AltTr"), x.Str("AltEn"), x.Str("SourceNote"), x.Str("License"), false); return Ok(); },
                    Upload("File", true, "PNG/JPEG|*.png;*.jpg;*.jpeg"), Ch("Category", "Hero", "Department", "Portrait", "Article", "Announcement", "Campus", "Logo", "Other"), Txt("AltTr", true, 200), Txt("AltEn", true, 200), Txt("SourceNote", true, 300), Txt("License", true, 100)),
            },
        },
        new ViewDef { Code = "support", Module = "support", TitleKey = "mod.support", Permission = "support.view", Custom = "support" },
    };

    private static IEnumerable<ViewDef> SystemViews() => new[]
    {
        new ViewDef { Code = "reports", Module = "reports", TitleKey = "mod.reports", Permission = "reports.view", Custom = "reports" },
        new ViewDef
        {
            Code = "accounts", Module = "accounts", TitleKey = "mod.accounts", Permission = "accounts.view", Custom = "accounts", HasSearch = true,
            Load = c => c.S.Accounts.ListUsers(c.User, c.Search, null, null, c.Status, "Staff", 1, 500),
            Actions = AccountActions(),
        },
        new ViewDef
        {
            Code = "permissionRequests", Module = "accounts", TitleKey = "v.permissionRequests", Permission = "accounts.view",
            Load = c => c.S.Accounts.PermissionRequests(c.User, null, pageRequest: c.PageRequest),
            Actions = new[]
            {
                Act("approvePerm", "accounts.approve", x => { x.S.Accounts.DecidePermissionRequest(x.User, x.Id, true, NullIfEmpty(x.Str("Note"))); return Ok(); }, Txt("Note", false, 300)) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("Pending") },
                Act("rejectPerm", "accounts.approve", x => { x.S.Accounts.DecidePermissionRequest(x.User, x.Id, false, x.Str("Note")); return Ok(); }, Txt("Note", true, 300)) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Pending") },
            },
        },
        new ViewDef
        {
            Code="patientRemoval", Module="accounts", TitleKey="v.patientRemoval", Permission="accounts.approve", Visible=u=>u.IsSuperAdmin || u.RoleCode=="IT_MANAGER",
            Load=c=>c.S.Patients.RemovalRequests(c.User, c.PageRequest),
            Actions=new[]{ Act("approvePatientRemoval","accounts.approve",x=>{x.S.Patients.DecideRemoval(x.User,x.Id,true);return Ok();}) with {Confirm=true,EnabledFor=StatusIn("Pending")},
                Act("rejectPatientRemoval","accounts.approve",x=>{x.S.Patients.DecideRemoval(x.User,x.Id,false);return Ok();}) with {EnabledFor=StatusIn("Pending")} }
        },
        new ViewDef
        {
            Code = "tempGrants", Module = "accounts", TitleKey = "v.tempGrants", Permission = "accounts.view",
            Load = c => c.S.Accounts.TemporaryGrants(c.User, pageRequest: c.PageRequest),
            Actions = new[] { Act("revokeGrant", "accounts.approve", x => { x.S.Accounts.RevokeTemporary(x.User, x.Id); return Ok(); }) with { Confirm = true, Style = ActionStyle.Danger } },
        },
        new ViewDef
        {
            Code = "audit", Module = "audit", TitleKey = "mod.audit", Permission = "audit.view", HasSearch = true, Dates = DateFilter.Past, DaysBack = 7, Statuses = new[] { "Success", "Denied", "Failed" },
            Load = c => c.S.System.AuditLog(c.User, c.FromUtc, c.ToUtc, NullIfEmpty(c.Search), null, c.Status, pageRequest: c.PageRequest),
        },
        new ViewDef { Code = "system", Module = "system", TitleKey = "mod.system", Permission = "system.view", Custom = "system" },
        new ViewDef
        {
            Code = "backups", Module = "system", TitleKey = "v.backups", Permission = "system.view",
            Load = c => c.S.System.BackupHistory(c.User, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("backupNow", "system.approve", x =>
                {
                    if (x.Str("Passphrase") != x.Str("Passphrase2")) throw new Infrastructure.MedoraException("err.pwMismatch");
                    var path = x.S.System.Backup(x.User, x.Str("Passphrase")); return Ok("msg.backupDone", path);
                }, Pwd("Passphrase"), Pwd("Passphrase2")),
                New("enableAutoBackup", "system.approve", x => new ActionResult { MessageKey = "msg.autoBackupOn", Secret = x.S.System.EnableAutoBackup(x.User, x.Int("IntervalHours")), SecretLabelKey = "msg.autoBackupSecret" },
                    Num("IntervalHours", true, 1, 168, _ => 24)),
                New("disableAutoBackup", "system.approve", x => { x.S.System.DisableAutoBackup(x.User); return Ok("msg.autoBackupOff"); }) with { Style = ActionStyle.Danger },
                new ActionDef { Code = "restoreWizard", LabelKey = "a.restoreWizard", Permission = "system.approve", OpensView = "restoreWizard", EnabledFor = r => r != null && (string)r["Result"] == "Success" },
                Act("verifyBackup", "system.approve", x => Ok("msg.backupVerified", x.S.System.VerifyBackup(x.User, (string)x.Row["ArchivePath"], x.Str("Passphrase"))), Pwd("Passphrase")) with { EnabledFor = r => r != null && (string)r["Result"] == "Success" },
            },
        },
        new ViewDef
        {
            Code = "modules", Module = "system", TitleKey = "v.modules", Permission = "system.view",
            Load = c => c.S.System.Modules(c.User, c.PageRequest),
            Actions = new[]
            {
                Act("enableModule", "system.approve", x => { x.S.System.SetModuleEnabled(x.User, (string)x.Row["Code"], true); return Ok(); }),
                Act("disableModule", "system.approve", x => { x.S.System.SetModuleEnabled(x.User, (string)x.Row["Code"], false); return Ok(); }) with { Style = ActionStyle.Danger, EnabledFor = r => r != null && !(bool)r["IsCore"] },
            },
        },
        new ViewDef { Code = "errors", Module = "system", TitleKey = "v.errors", Permission = "system.view", Load = c => c.S.System.Errors(c.User, pageRequest: c.PageRequest) },
    };

    internal static ActionDef[] AccountActions() => new[]
    {
        New("createAccount", "accounts.create", x =>
        {
            var a = x.S.Accounts.CreateStaffAccount(x.User, new NewStaffAccount
            {
                FirstName = x.Str("FirstName"), LastName = x.Str("LastName"), StaffType = x.Str("StaffType"), OrgUnitId = x.Int("OrgUnitId"), SpecialtyId = x.IntN("SpecialtyId"),
                RoleCode = x.Str("RoleCode"), TitleTr = x.Str("TitleTr"), TitleEn = NullIfEmpty(x.Str("TitleEn")) ?? x.Str("TitleTr"), AcademicTitle = NullIfEmpty(x.Str("AcademicTitle")), Gender = x.Str("Gender"),
                Phone = NullIfEmpty(x.Str("Phone")), HireDate = x.DateN("HireDate") ?? DateTime.Today, ExpiresAt = x.DateN("ExpiresAt"),
            });
            return new ActionResult { MessageKey = "msg.accountCreated", Args = new object[] { a.Username, a.Email }, Secret = a.TempPassword, SecretLabelKey = "msg.tempPassword" };
        }, Txt("FirstName", true, 60), Txt("LastName", true, 60), Ch("StaffType", "Doctor", "Nurse", "Technician", "Pharmacist", "Administrative", "Support", "IT", "Executive"), Pick("OrgUnitId", LookupKind.OrgUnit), Pick("SpecialtyId", LookupKind.Specialty, false),
           Ch("RoleCode", GrantableRoles), Txt("TitleTr", true, 60), Txt("TitleEn",false,60), Day("HireDate",false), ChOpt("AcademicTitle", "Uzm. Dr.", "Op. Dr.", "Dr. Öğr. Üyesi", "Doç. Dr.", "Prof. Dr.", "Dr."), Ch("Gender", "F", "M"), Txt("Phone", false, 30), Day("ExpiresAt", false)),
        New("createExistingAccount", "accounts.create", x => {
            var a=x.S.Accounts.CreateAccountForExistingStaff(x.User,x.Int("StaffId"),NullIfEmpty(x.Str("RoleCode")));
            return new ActionResult { MessageKey="msg.accountCreated", Args=new object[]{a.Username,a.Email},Secret=a.TempPassword,SecretLabelKey="msg.tempPassword" };
        },Pick("StaffId",LookupKind.StaffWithoutAccount),ChOpt("RoleCode",GrantableRoles)),
        New("createDoctorAssistant", "accounts.create", x => {
            var a=x.S.Accounts.CreateDoctorAssistant(x.User,x.Int("DoctorId"),x.Str("FirstName"),x.Str("LastName"));
            return new ActionResult { MessageKey="msg.accountCreated", Args=new object[]{a.Username,a.Email},Secret=a.TempPassword,SecretLabelKey="msg.tempPassword" };
        },Pick("DoctorId",LookupKind.DoctorWithoutAssistant),Txt("FirstName",true,60),Txt("LastName",true,60)),
        Act("changeRole", "accounts.edit", x => { x.S.Accounts.ChangeRole(x.User, x.Id, x.Str("RoleCode")); return Ok(); }, Ch("RoleCode", GrantableRoles) with { Default = Col("RoleCode") }),
        Act("moveOrg", "accounts.edit", x => { x.S.Accounts.MoveToOrgUnit(x.User, x.Id, x.Int("OrgUnitId"),x.Str("RoleCode")); return Ok(); }, Pick("OrgUnitId", LookupKind.OrgUnit),Ch("RoleCode",GrantableRoles)) with { Confirm=true },
        Act("unlock", "accounts.edit", x => { x.S.Accounts.Unlock(x.User, x.Id); return Ok(); }),
        Act("resetPassword", "accounts.approve", x => { if((string)x.Values["NewPassword"]!=(string)x.Values["ConfirmPassword"]) throw new ValidationException("err.validation","ConfirmPassword"); x.S.Accounts.ResetPassword(x.User,x.Id,(string)x.Values["NewPassword"]); return Ok(); },
            new FieldDef { Name="NewPassword",LabelKey="f.NewPassword",Type=FieldType.Password,Required=true,MaxLength=128 }, new FieldDef { Name="ConfirmPassword",LabelKey="f.ConfirmPassword",Type=FieldType.Password,Required=true,MaxLength=128 }),
        Act("permanentGrant", "accounts.approve", x=> { x.S.Accounts.SetPermanentPermission(x.User,x.Id,x.Str("Permission"),x.Str("OverrideMode"));return Ok(); }, Ch("Permission",Catalog.AllPermissions().ToArray()), Ch("OverrideMode","Allow","Deny","Inherit")),
        Act("recoveryCode", "accounts.edit", x => new ActionResult { MessageKey = "msg.recoveryCode", Secret = x.S.Auth.IssueRecoveryCode(x.User, x.Id), SecretLabelKey = "msg.recoveryCodeLabel" }),
        Act("tempGrant", "accounts.approve", x => { x.S.Accounts.GrantTemporary(x.User, x.Id, x.Str("Permission"), AppointmentService.ToUtc(x.Date("Start")), AppointmentService.ToUtc(x.Date("End")), x.Str("Reason"), x.Bool("Delegation")); return Ok(); },
            Ch("Permission", Catalog.AllPermissions().ToArray()), When("Start", def: _ => DateTime.Now), When("End", def: _ => DateTime.Now.AddDays(7)), Txt("Reason", true, 300), Flag("Delegation")),
        Act("deactivate", "accounts.delete", x => { x.S.Accounts.SetActive(x.User, x.Id, false, x.Str("Reason")); return Ok(); }, Txt("Reason", true, 300)) with { Style = ActionStyle.Danger },
        Act("activate", "accounts.delete", x => { x.S.Accounts.SetActive(x.User, x.Id, true, x.Str("Reason")); return Ok(); }, Txt("Reason", true, 300)),
    };
}
