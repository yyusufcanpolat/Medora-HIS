using System.Data;
using MEDORA.Data.Services;

namespace MEDORA.Data.Workspace;

public static partial class WorkspaceCatalog
{
    private static IEnumerable<ViewDef> SupplyViews() => new[]
    {
        new ViewDef
        {
            Code = "pharmacyRx", Module = "pharmacy", TitleKey = "v.pharmacyRx", Permission = "pharmacy.view", HasSearch = true,
            Load = c => c.S.Supply.PendingPrescriptions(c.User, c.Search, pageRequest: c.PageRequest),
            Details = new[]
            {
                new DetailDef
                {
                    TitleKey = "v.rxItems", Load = x => x.S.Supply.PrescriptionItems(x.User, x.Id),
                    Actions = new[] { Act("dispense", "pharmacy.edit", x => { x.S.Supply.Dispense(x.User, x.Id, x.Int("Quantity")); return Ok(); }, Num("Quantity", true, 1, 10000, Col("Remaining"))) with { Style = ActionStyle.Primary, EnabledFor = r => r != null && r.Table.Columns.Contains("Remaining") && Convert.ToInt32(r["Remaining"]) > 0 } },
                },
            },
        },
        new ViewDef
        {
            Code = "pharmacyStock", Module = "pharmacy", TitleKey = "v.pharmacyStock", Permission = "pharmacy.view", HasSearch = true,
            Load = c => c.S.Supply.MedicationStock(c.User, c.Search, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.lots", Load = x => x.S.Supply.Lots(x.User, x.Id) } },
            Actions = new[]
            {
                Act("receiveLot", "pharmacy.create", x => { x.S.Supply.ReceiveLot(x.User, x.Id, x.Str("LotNo"), x.Date("Expiry"), x.Int("Quantity")); return Ok(); }, Txt("LotNo", true, 40), Day("Expiry", def: _ => DateTime.Today.AddYears(1)), Num("Quantity", true, 1, 100000)),
                New("discardExpired", "pharmacy.approve", x => Ok("msg.discarded", x.S.Supply.DiscardExpired(x.User))) with { Confirm = true, Style = ActionStyle.Danger },
            },
        },
        new ViewDef
        {
            Code = "expiringLots", Module = "pharmacy", TitleKey = "v.expiringLots", Permission = "pharmacy.view",
            Load = c => c.S.Supply.ExpiringLots(c.User, 90, pageRequest: c.PageRequest),
        },
        new ViewDef
        {
            Code = "stock", Module = "stock", TitleKey = "v.materialStock", Permission = "stock.view", HasSearch = true,
            Load = c => c.S.Supply.MaterialStock(c.User, null, c.Search, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.movements", Load = x => x.S.Supply.Movements(x.User, x.Id, 100) } },
            Actions = new[]
            {
                Act("issue", "stock.edit", x => { x.S.Supply.Issue(x.User, x.Int("WarehouseId"), x.Id, x.Int("Quantity"), x.Str("Note")); return Ok(); }, Pick("WarehouseId", LookupKind.Warehouse), Num("Quantity", true, 1, 100000), Txt("Note", true, 200)),
                Act("manualIn", "stock.create", x => { x.S.Supply.ManualIn(x.User, x.Int("WarehouseId"), x.Id, x.Int("Quantity"), x.Str("Note")); return Ok(); }, Pick("WarehouseId", LookupKind.Warehouse), Num("Quantity", true, 1, 100000), Txt("Note", true, 200)),
                Act("requestTransfer", "stock.create", x => { x.S.Supply.RequestTransfer(x.User, x.Int("FromWarehouseId"), x.Int("ToWarehouseId"), x.Id, x.Int("Quantity")); return Ok(); }, Pick("FromWarehouseId", LookupKind.Warehouse), Pick("ToWarehouseId", LookupKind.Warehouse), Num("Quantity", true, 1, 100000)),
            },
        },
        new ViewDef
        {
            Code = "transfers", Module = "stock", TitleKey = "v.transfers", Permission = "stock.view",
            Load = c => c.S.Supply.Transfers(c.User, pageRequest: c.PageRequest),
            Actions = new[] { Act("advanceTransfer", "stock.edit", x => { x.S.Supply.AdvanceTransfer(x.User, x.Id); return Ok(); }) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("Requested", "Shipped") } },
        },
        new ViewDef
        {
            Code = "counts", Module = "stock", TitleKey = "v.counts", Permission = "stock.view",
            Load = c => c.S.Supply.Counts(c.User, pageRequest: c.PageRequest),
            Details = new[]
            {
                new DetailDef
                {
                    TitleKey = "v.countLines", Load = x => x.S.Supply.CountLines(x.User, x.Id),
                    Actions = new[] { Act("enterCount", "stock.edit", x => { x.S.Supply.EnterCount(x.User, Convert.ToInt32(x.Parent["Id"]), x.Id, x.Int("Counted")); return Ok(); }, Num("Counted", true, 0, 1000000)) },
                },
            },
            Actions = new[]
            {
                New("openCount", "stock.create", x => { x.S.Supply.OpenCount(x.User, x.Int("WarehouseId"), x.Str("Note")); return Ok(); }, Pick("WarehouseId", LookupKind.Warehouse), Txt("Note", true, 200)),
                Act("submitCount", "stock.edit", x => { x.S.Supply.SubmitCount(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Open") },
                Act("approveCount", "stock.approve", x => { x.S.Supply.ApproveCount(x.User, x.Id); return Ok(); }) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("Submitted") },
            },
        },
    };

    private static IEnumerable<ViewDef> FinanceViews() => new[]
    {
        new ViewDef
        {
            Code = "invoices", Module = "finance", TitleKey = "v.invoices", Permission = "finance.view", HasSearch = true, Dates = DateFilter.Past, DaysBack = 30, PatientColumn = "PatientId",
            Statuses = new[] { "Open", "PartiallyPaid", "Paid", "Refunded", "Cancelled" },
            Load = c => c.S.Finance.Invoices(c.User, c.FromUtc, c.ToUtc, c.Status, c.Search, pageRequest: c.PageRequest),
            Details = new[]
            {
                new DetailDef { TitleKey = "v.invoiceLines", Load = x => x.S.Finance.InvoiceLines(x.User, x.Id) },
                new DetailDef { TitleKey = "v.payments", Load = x => x.S.Finance.Payments(x.User, x.Id) },
            },
            Actions = new[]
            {
                Act("pay", "finance.create", x => { x.S.Finance.Pay(x.User, x.Id, x.Dec("Amount"), x.Str("Method"), Guid.NewGuid(), NullIfEmpty(x.Str("Note"))); return Ok("msg.paid"); },
                    Dec("Amount", true, 0.01m, null, r => r != null && r.Table.Columns.Contains("Remaining") ? r["Remaining"] : null), Ch("Method", "Cash", "Card", "Transfer", "Institution"), Txt("Note", false, 200)) with { Style = ActionStyle.Primary, EnabledFor = StatusIn("Open", "PartiallyPaid") },
                Act("refund", "finance.approve", x => { x.S.Finance.Refund(x.User, x.Id, x.Dec("Amount"), x.Str("Reason"), Guid.NewGuid()); return Ok(); }, Dec("Amount", true, 0.01m), Memo("Reason", true, 300)) with { EnabledFor = StatusIn("Paid", "PartiallyPaid") },
                Act("cancelInvoice", "finance.delete", x => { x.S.Finance.Cancel(x.User, x.Id, x.Str("Reason")); return Ok(); }, Memo("Reason", true, 300)) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Open") },
                New("manualCharge", "finance.create", x => { x.S.Finance.AddManualCharge(x.User, x.Int("PatientId"), x.S.Db.Scalar<string>("SELECT Code FROM dbo.ServiceTariffs WHERE Id=@id", new { id = x.Int("TariffId") }), x.Int("Quantity"), NullIfEmpty(x.Str("Note"))); return Ok(); },
                    Pick("PatientId", LookupKind.Patient), Pick("TariffId", LookupKind.Tariff), Num("Quantity", true, 1, 100, _ => 1), Txt("Note", false, 200)),
            },
        },
        new ViewDef
        {
            Code = "tariffs", Module = "finance", TitleKey = "v.tariffs", Permission = "finance.view", HasSearch = true,
            Load = c => c.S.Finance.Tariffs(c.User, c.Search, pageRequest: c.PageRequest),
            Actions = new[] { Act("tariffPrice", "finance.edit", x => { x.S.Finance.UpdateTariffPrice(x.User, x.Id, x.Dec("Price"), !x.Bool("Passive")); return Ok(); }, Dec("Price", true, 0, null, Col("Price")), Flag("Passive")) },
        },
        new ViewDef
        {
            Code = "expenses", Module = "finance", TitleKey = "v.expenses", Permission = "finance.view", Dates = DateFilter.Past, DaysBack = 90,
            Load = c => c.S.Finance.Expenses(c.User, c.FromUtc, c.ToUtc, pageRequest: c.PageRequest),
            Actions = new[]
            {
                New("addExpense", "finance.create", x => { x.S.Finance.AddExpense(x.User, x.Int("OrgUnitId"), x.Str("Category"), x.Dec("Amount"), x.Utc("At"), x.Str("Description")); return Ok(); },
                    Pick("OrgUnitId", LookupKind.OrgUnit), Txt("Category", true, 60), Dec("Amount", true, 0.01m), When("At", def: _ => DateTime.Now), Memo("Description", true, 500)),
                Act("approveExpense", "finance.approve", x => { x.S.Finance.DecideExpense(x.User, x.Id, true); return Ok(); }) with { EnabledFor = StatusIn("Pending") },
                Act("rejectExpense", "finance.approve", x => { x.S.Finance.DecideExpense(x.User, x.Id, false); return Ok(); }) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Pending") },
            },
        },
        new ViewDef
        {
            Code = "budgets", Module = "finance", TitleKey = "v.budgets", Permission = "finance.view",
            Load = c => c.S.Finance.BudgetStatus(c.User, DateTime.Today.Year, c.PageRequest),
            Actions = new[] { New("setBudget", "finance.approve", x => { x.S.Finance.SetBudget(x.User, x.Int("OrgUnitId"), x.Int("Year"), x.Dec("Amount")); return Ok(); }, Pick("OrgUnitId", LookupKind.OrgUnit), Num("Year", true, 2020, 2100, _ => DateTime.Today.Year), Dec("Amount", true, 0)) },
        },
        new ViewDef { Code = "receivables", Module = "finance", TitleKey = "v.receivables", Permission = "finance.view", Load = c => c.S.Finance.InstitutionReceivables(c.User, c.PageRequest) },
        new ViewDef
        {
            Code = "purchaseRequests", Module = "purchasing", TitleKey = "v.purchaseRequests", Permission = "purchasing.view",
            Statuses = new[] { "Submitted", "DeptApproved", "FinanceApproved", "Ordered", "Rejected", "Closed" },
            Load = c => c.S.Purchasing.Requests(c.User, c.Status, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.requestLines", Load = x => x.S.Purchasing.RequestLines(x.User, x.Id) }, new DetailDef { TitleKey = "v.quotes", Load = x => x.S.Purchasing.Quotes(x.User, x.Id),
                Actions = new[] { Act("orderFromQuote", "purchasing.create", x => { x.S.Purchasing.CreateOrderFromQuote(x.User, x.Id, x.Int("WarehouseId")); return Ok(); }, Pick("WarehouseId", LookupKind.Warehouse)) with { Style = ActionStyle.Primary } } } },
            Actions = new[]
            {
                New("newPurchase", "purchasing.create", x =>
                {
                    var lines = new List<PurchaseLine> { new(x.Int("Material1"), x.Int("Qty1"), x.Dec("Price1")) };
                    if (x.IntN("Material2") is int m2) lines.Add(new(m2, x.IntN("Qty2") ?? 1, x.DecN("Price2") ?? 0));
                    if (x.IntN("Material3") is int m3) lines.Add(new(m3, x.IntN("Qty3") ?? 1, x.DecN("Price3") ?? 0));
                    x.S.Purchasing.CreateRequest(x.User, x.Int("OrgUnitId"), x.Str("Priority"), x.Str("Justification"), lines); return Ok();
                }, Pick("OrgUnitId", LookupKind.OrgUnit), Ch("Priority", "Normal", "High", "Urgent", "Low"), Memo("Justification", true, 1000),
                   Pick("Material1", LookupKind.Material), Num("Qty1", true, 1, 100000), Dec("Price1", true, 0),
                   Pick("Material2", LookupKind.Material, false), Num("Qty2", false, 1, 100000), Dec("Price2", false, 0),
                   Pick("Material3", LookupKind.Material, false), Num("Qty3", false, 1, 100000), Dec("Price3", false, 0)),
                Act("deptApprove", "purchasing.approve", x => { x.S.Purchasing.DeptApprove(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("Submitted") },
                Act("financeApprove", "finance.approve", x => { x.S.Purchasing.FinanceApprove(x.User, x.Id); return Ok(); }) with { EnabledFor = StatusIn("DeptApproved") },
                Act("rejectPurchase", "purchasing.approve", x => { x.S.Purchasing.Reject(x.User, x.Id, x.Str("Reason")); return Ok(); }, Memo("Reason", true, 300)) with { Style = ActionStyle.Danger, EnabledFor = StatusIn("Submitted", "DeptApproved") },
                Act("addQuote", "purchasing.edit", x =>
                {
                    var prices = x.Values.Where(v => v.Key.StartsWith("Price_") && v.Value != null).ToDictionary(v => int.Parse(v.Key[6..]), v => Convert.ToDecimal(v.Value));
                    x.S.Purchasing.AddQuote(x.User, x.Id, x.Int("SupplierId"), x.Int("DeliveryDays"), x.Date("ValidUntil"), prices); return Ok();
                }, Pick("SupplierId", LookupKind.Supplier), Num("DeliveryDays", true, 0, 365, _ => 7), Day("ValidUntil", def: _ => DateTime.Today.AddDays(30))) with
                {
                    EnabledFor = StatusIn("FinanceApproved"),
                    DynamicFields = x => x.S.Purchasing.RequestLines(x.User, x.Id).Rows.Cast<DataRow>().Select(l => new FieldDef { Name = "Price_" + l["Id"], LabelKey = "f.UnitPriceFor", Type = FieldType.Decimal, Min = 0, Default = _ => l["EstimatedUnitPrice"], Choices = new[] { $"{l["Code"]} {l["Name"]} × {l["Quantity"]}" } }).ToArray(),
                },
            },
        },
        new ViewDef
        {
            Code = "purchaseOrders", Module = "purchasing", TitleKey = "v.purchaseOrders", Permission = "purchasing.view",
            Statuses = new[] { "Open", "PartiallyReceived", "Received", "Closed", "Cancelled" },
            Load = c => c.S.Purchasing.Orders(c.User, c.Status, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.orderLines", Load = x => x.S.Purchasing.OrderLines(x.User, x.Id) } },
            Actions = new[]
            {
                Act("receiveGoods", "stock.edit", x =>
                {
                    var lines = x.Values.Where(v => v.Key.StartsWith("Qty_") && v.Value != null && Convert.ToInt32(v.Value) > 0).Select(v => new ReceiptLine(int.Parse(v.Key[4..]), Convert.ToInt32(v.Value))).ToList();
                    x.S.Purchasing.ReceiveGoods(x.User, x.Id, x.Str("DeliveryNoteNo"), lines, Guid.NewGuid()); return Ok();
                }, Txt("DeliveryNoteNo", true, 30)) with
                {
                    Style = ActionStyle.Primary, EnabledFor = StatusIn("Open", "PartiallyReceived"),
                    DynamicFields = x => x.S.Purchasing.OrderLines(x.User, x.Id).Rows.Cast<DataRow>().Where(l => Convert.ToInt32(l["Remaining"]) > 0).Select(l => new FieldDef { Name = "Qty_" + l["Id"], LabelKey = "f.QtyFor", Type = FieldType.Int, Required = false, Min = 0, Max = Convert.ToInt32(l["Remaining"]), Default = _ => l["Remaining"], Choices = new[] { $"{l["Code"]} {l["Name"]}" } }).ToArray(),
                },
            },
        },
        new ViewDef
        {
            Code = "suppliers", Module = "purchasing", TitleKey = "v.suppliers", Permission = "purchasing.view", HasSearch = true,
            Load = c => c.S.Purchasing.Suppliers(c.User, c.Search, pageRequest: c.PageRequest),
            Details = new[] { new DetailDef { TitleKey = "v.ledger", Load = x => x.S.Purchasing.SupplierLedger(x.User, x.Id) } },
            Actions = new[]
            {
                New("addSupplier", "purchasing.create", x => { x.S.Purchasing.AddSupplier(x.User, x.Str("Name"), x.Str("TaxNo"), x.Str("Category"), x.Str("Contact"), x.Str("Phone"), x.Str("Email"), x.Str("City")); return Ok(); },
                    Txt("Name", true, 150), Txt("TaxNo", true, 20), Txt("Category", true, 60), Txt("Contact", true, 100), Txt("Phone", true, 30), Txt("Email", true, 150), Txt("City", true, 60)),
                Act("paySupplier", "finance.approve", x => { x.S.Purchasing.PaySupplier(x.User, x.Id, x.Dec("Amount"), x.Str("Note")); return Ok(); }, Dec("Amount", true, 0.01m), Txt("Note", true, 200)),
            },
        },
    };
}
