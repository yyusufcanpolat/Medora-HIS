using System.Data;
using MEDORA.Data.Services;

namespace MEDORA.Data.Workspace;

/// <summary>Masaüstü görünüm kataloğu. Her görünüm bir yetki ile korunur; servisler aynı yetkiyi ayrıca denetler (çift katman).</summary>
public static partial class WorkspaceCatalog
{
    private static List<ViewDef> _all;
    public static IReadOnlyList<ViewDef> All => _all ??= Build();

    public static ViewDef View(string code) => All.FirstOrDefault(v => v.Code == code);
    public static IEnumerable<ViewDef> ForModule(string module) => All.Where(v => v.Module == module);

    private static List<ViewDef> Build()
    {
        var l = new List<ViewDef>();
        l.AddRange(Overview());
        l.AddRange(PatientViews());
        l.AddRange(AppointmentViews());
        l.AddRange(ClinicalViews());
        l.AddRange(DiagnosticViews());
        l.AddRange(OperationViews());
        l.AddRange(SupplyViews());
        l.AddRange(FinanceViews());
        l.AddRange(HrViews());
        l.AddRange(ItViews());
        l.AddRange(AdminViews());
        l.AddRange(WebViews());
        l.AddRange(SystemViews());
        return l;
    }

    // ---------- kısa yardımcılar ----------
    internal static FieldDef Txt(string name, bool req = true, int max = 200) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Text, Required = req, MaxLength = max };
    internal static FieldDef Memo(string name, bool req = true, int max = 2000) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Multiline, Required = req, MaxLength = max };
    internal static FieldDef Num(string name, bool req = true, decimal? min = null, decimal? max = null, Func<DataRow, object> def = null) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Int, Required = req, Min = min, Max = max, Default = def };
    internal static FieldDef Dec(string name, bool req = true, decimal? min = 0, decimal? max = null, Func<DataRow, object> def = null) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Decimal, Required = req, Min = min, Max = max, Default = def };
    internal static FieldDef Day(string name, bool req = true, Func<DataRow, object> def = null) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Date, Required = req, Default = def };
    internal static FieldDef When(string name, bool req = true, Func<DataRow, object> def = null) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.DateTime, Required = req, Default = def };
    internal static FieldDef Flag(string name) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Bool, Required = false };
    internal static FieldDef Ch(string name, params string[] choices) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Choice, Choices = choices };
    internal static FieldDef ChOpt(string name, params string[] choices) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Choice, Choices = choices, Required = false };
    internal static FieldDef Pick(string name, LookupKind k, bool req = true, Func<DataRow, object> def = null) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Lookup, Lookup = k, Required = req, Default = def };
    internal static FieldDef Many(string name, LookupKind k) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Lookup, Lookup = k, Multi = true };
    internal static FieldDef Pwd(string name) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.Password, MaxLength = 128 };
    internal static FieldDef Upload(string name, bool req = true, string filter = null) => new() { Name = name, LabelKey = "f." + name, Type = FieldType.File, Required = req, FileFilter = filter };
    internal static FieldDef SlotOf() => new() { Name = "Slot", LabelKey = "f.Slot", Type = FieldType.Slot };
    internal static Func<DataRow, object> Col(string c) => r => r != null && r.Table.Columns.Contains(c) && r[c] != DBNull.Value ? r[c] : null;
    internal static Func<DataRow, bool> StatusIn(params string[] s) => r => r != null && r.Table.Columns.Contains("Status") && s.Contains(r["Status"] as string);

    internal static ActionDef Act(string code, string perm, Func<ActionContext, ActionResult> run, params FieldDef[] fields) =>
        new() { Code = code, LabelKey = "a." + code, Permission = perm, Run = run, Fields = fields };
    internal static ActionDef New(string code, string perm, Func<ActionContext, ActionResult> run, params FieldDef[] fields) =>
        new() { Code = code, LabelKey = "a." + code, Permission = perm, Run = run, Fields = fields, Selection = Selection.None, Style = ActionStyle.Primary };

    internal static ActionResult Ok(string key = "common.done", params object[] args) => ActionResult.Msg(key, args);

    /// <summary>
    /// Durum değiştirme eylemlerinde yalnız seçili kaydın mevcut durumundan geçilebilecek durumlar listelenir; geçiş yoksa düğme pasif olur.
    /// (Kullanıcı "Kayıt bu işlem için uygun durumda değil" uyarısıyla karşılaşmaz.)
    /// </summary>
    internal static ActionDef Transitions(this ActionDef a, Dictionary<string, string[]> map, string column = "Status")
    {
        var rest = a.Fields.Where(f => f.Name != "Status").ToArray();
        var label = a.Fields.FirstOrDefault(f => f.Name == "Status")?.LabelKey ?? "f.Status";
        var inner = a.EnabledFor;
        return a with
        {
            Fields = Array.Empty<FieldDef>(),
            DynamicFields = x =>
            {
                var cur = x.Row != null && x.Row.Table.Columns.Contains(column) ? x.Row[column] as string : null;
                var next = cur != null && map.TryGetValue(cur, out var n) ? n : Array.Empty<string>();
                return new[] { new FieldDef { Name = "Status", LabelKey = label, Type = FieldType.Choice, Choices = next } }.Concat(rest).ToArray();
            },
            EnabledFor = r => r != null && r.Table.Columns.Contains(column) && r[column] is string st && map.TryGetValue(st, out var n2) && n2.Length > 0 && (inner == null || inner(r)),
        };
    }

    internal static Dictionary<string, string[]> Map(params (string From, string[] To)[] m) => m.ToDictionary(x => x.From, x => x.To);
    internal static DataTable Filter(DataTable t, string search, params string[] cols)
    {
        if (string.IsNullOrWhiteSpace(search) || t.Rows.Count == 0) return t;
        var q = search.Trim();
        var rows = t.Rows.Cast<DataRow>().Where(r => cols.Any(c => t.Columns.Contains(c) && (r[c]?.ToString() ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToList();
        var copy = t.Clone();
        foreach (var r in rows) copy.ImportRow(r);
        return copy;
    }
    internal static DataTable Where(DataTable t, Func<DataRow, bool> pred)
    {
        var copy = t.Clone();
        foreach (DataRow r in t.Rows) if (pred(r)) copy.ImportRow(r);
        return copy;
    }
    internal static string NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static IEnumerable<ViewDef> Overview() => new[]
    {
        new ViewDef { Code = "dashboard", Module = "dashboard", TitleKey = "mod.dashboard", Permission = "dashboard.view", Custom = "dashboard" },
        new ViewDef
        {
            // Web gelen kutusu: iletişim formu ve "Sizi arayalım" talepleri, seçilen konuya göre ilgili birimin personeline düşer.
            Code = "webInbox", Module = "support", TitleKey = "v.webInbox", Permission = "dashboard.view", HasSearch = true,
            Visible = u => (u.StaffType != "Doctor" || u.Has("support.view")) && WebRequestService.DepartmentsOf(u).Length > 0,
            Statuses = new[] { "New", "Read", "Answered", "Archived" },
            Load = c => c.S.WebRequests.Inbox(c.User, null, c.Status, c.Search, pageRequest: c.PageRequest),
            Actions = new[]
            {
                Act("inboxStatus", "dashboard.view", x => { x.S.WebRequests.SetStatus(x.User, x.Id, x.Str("Status"), NullIfEmpty(x.Str("Note"))); return Ok(); },
                    Ch("Status", "Read", "Answered", "Archived"), Memo("Note", false, 500)) with { Style = ActionStyle.Primary },
                Act("inboxForward", "dashboard.view", x => { x.S.WebRequests.Forward(x.User, x.Id, x.Str("Department")); return Ok(); },
                    Ch("Department", WebRequestService.Departments)),
            },
        },
    };
}
