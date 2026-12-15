using System.Data;
using System.Text.RegularExpressions;
using Dapper;

namespace MEDORA.Data.Infrastructure;

// Only explicitly opted-in list queries use this path. Ordinary lookups, writes, reports and alerts keep their original semantics.
public sealed record ListPageRequest(string Code, int Page, int Size, string Tab = null, int? RecordId = null, bool CountOnly = false, string SortColumn = null, bool SortDescending = false);
public sealed class ListPageInfo
{
    public int Total { get; set; }
    public int Pending { get; set; }
    public int Overdue { get; set; }
    public int Done { get; set; }
    public int Attention { get; set; }
    public int Filtered { get; set; }
    public int Page { get; set; }
    public string Tab { get; set; }
    public bool IsQueue { get; set; }
}

public static class ListPaging
{
    public const string Metadata = "MEDORA.ListPage";
    public static int Size(int requested) => requested == 50 ? 50 : 25;
    public static int LastPage(int count, int size) => Math.Max(1, (int)(((long)count + size - 1) / size));
    public static ListPageInfo Info(DataTable table) => table?.ExtendedProperties[Metadata] as ListPageInfo;

    // These are static, developer-supplied SQL expressions. No user search text or identifiers are interpolated.
    public static DataTable Read(Db db, string sql, object args, ListPageRequest request, string columns, string defaultOrder, bool queue, string sourceFilter = null, string key = "Id")
    {
        if (request == null) return db.Table(sql, args);
        var names = columns.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        bool Has(string name) => names.Contains(name);
        // The opted-in queries have a single SELECT and a final ORDER BY. Remove their legacy TOP cap only in paged mode.
        int orderIndex = sql.LastIndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase);
        if (orderIndex < 0) throw new InvalidOperationException("Paged list requires an explicit source order.");
        var raw = sql[..orderIndex].TrimEnd();
        string prefix = "WITH ";
        string option = "";
        if (raw.StartsWith("WITH sub AS (", StringComparison.OrdinalIgnoreCase))
        {
            int main = raw.IndexOf("\nSELECT TOP", StringComparison.OrdinalIgnoreCase);
            if (main < 0) throw new InvalidOperationException("Expected staff query CTE.");
            prefix = raw[..main] + ", "; raw = raw[main..].TrimStart();
            option = " OPTION (MAXRECURSION 50)";
        }
        var source = Regex.Replace(raw, @"^SELECT\s+TOP\s+(?:\(@\w+\)|\d+)\s+", "SELECT ", RegexOptions.IgnoreCase);
        var now = DateTime.UtcNow;
        var dp = new DynamicParameters(args);
        dp.Add("__pgNow", now);
        dp.Add("__pgLocalToday", Services.AppointmentService.ToLocal(now).Date);
        var cte = prefix + "p0 AS (" + (sourceFilter == null ? source : "SELECT * FROM (" + source + ") baseRows WHERE " + sourceFilter) + ")";
        string filter = "1=1", order = defaultOrder.Split(',').Any(part => part.Trim().Split(' ')[0].Equals(key, StringComparison.OrdinalIgnoreCase)) ? defaultOrder : defaultOrder + ", " + key + " DESC";
        var info = new ListPageInfo { IsQueue = queue, Tab = "All" };
        if (queue)
        {
            string done = request.Code switch
            {
                "appointments" or "worklist" => "'Completed','Cancelled','NoShow'",
                "queue" => "'Done','NoShow','Cancelled'",
                "lab" => "'Approved','Rejected','Cancelled'",
                "radiology" => "'Approved','Archived','Cancelled'",
                "apptRequests" => "'Confirmed','Rejected','Cancelled'",
                "nurseTasks" => "'Done','Cancelled','Skipped'",
                "invoices" => "'Paid','Cancelled','Refunded'",
                "emergency" => "'Admitted','Discharged','Referred'",
                "purchaseRequests" => "'Ordered','Rejected','Closed','Cancelled'",
                "purchaseOrders" => "'Received','Closed','Cancelled'",
                "unit.chemo" => "'Administered','Cancelled'", "unit.pathology" => "'Reported','Rejected'", "unit.blood" => "'Issued','Transfused','Expired','Discarded'",
                "contracts" => "'Terminated'", "cleaning" => "'Verified','Missed'", "decisions" => "'Completed','Cancelled'", "counts" => "'Approved','Rejected'",
                _ => "'Completed','Done','Closed','Cancelled','Rejected','Resolved','Paid','Received','Dispensed','Delivered','Reported','Signed','Answered','Archived','Discharged','Referred','Expired','Approved','Administered','Verified','Released','Served','Ordered','Retired','Recalled','NoShow','Published','Acknowledged'"
            };
            var doneExpr = "Status IN (" + done + ")" + (request.Code == "worklist" ? " OR ExamStatus='Signed'" : "");
            var planned = new[] { "ScheduledStart", "PlannedAt", "DueAt", "DueDate", "ScheduledAt" }.Where(Has).ToArray();
            var created = new[] { "RequestedAt", "CreatedAt", "ReceivedAt", "OrderedAt", "IssuedAt", "OccurredAt", "At", "ArrivedAt" }.Where(Has).ToArray();
            var priority = new[] { "Priority", "TriageCategory", "Urgency", "Severity" }.FirstOrDefault(Has);
            var rank = priority == null ? "2" : $"CASE WHEN {priority} IN ('Critical','Stat','Red','Emergency','Urgent',N'Acil') THEN 0 WHEN {priority} IN ('High','Yellow','Major') THEN 1 WHEN {priority} IN ('Low','Green','Minor','Blue') THEN 3 ELSE 2 END";
            var conditions = new List<string>();
            if (Has("IsOverdue")) conditions.Add("IsOverdue=1");
            conditions.Add("Status='Overdue'");
            string overdue = request.Code switch
            {
                "appointments" or "worklist" => "Status IN ('Scheduled','CheckedIn') AND StartAt<@__pgNow",
                "queue" => "1=0",
                "emergency" => "Status='Waiting' AND WaitMinutes>30",
                "contracts" => "Status='Expired' OR DaysLeft<0",
                _ => null
            };
            if (overdue != null) conditions.Add("(" + overdue + ")");
            else
            {
                // First non-null planned column takes precedence; then first non-null creation date.
                var prev = new List<string>();
                foreach (var col in planned)
                {
                    conditions.Add("(" + string.Join(" AND ", prev.Append(col + (col == "DueDate" ? "<@__pgLocalToday" : "<@__pgNow"))) + ")");
                    prev.Add(col + " IS NULL");
                }
                int hours = request.Code switch { "apptRequests" or "webInbox" or "consultations" or "consultationsOut" or "lab" => 24, "radiology" => 48, "purchaseRequests" or "complaints" or "incidents" or "counts" => 168, "purchaseOrders" or "invoices" => 720, "expenses" or "leaves" or "transfers" or "unit.pathology" => 72, "permissionRequests" => 48, "patientRemoval" => 24, _ => 0 };
                if (hours > 0) foreach (var col in created)
                {
                    conditions.Add("(" + string.Join(" AND ", prev.Append($"{col}<DATEADD(hour,-{hours},@__pgNow)")) + ")");
                    prev.Add(col + " IS NULL");
                }
            }
            var dates = planned.Concat(created).Concat(Has("StartAt") ? new[]{"StartAt"} : Array.Empty<string>()).Distinct().ToList();
            dates.Add("CONVERT(datetime2,'9999-12-31')");
            string when = dates.Count == 1 ? dates[0] : "COALESCE(" + string.Join(",", dates) + ")";
            string attention = request.Code switch
            {
                "apptRequests" => "Status='AwaitingCall'",
                "queue" => "Status IN ('Waiting','Called','OnHold')",
                "worklist" => "Status IN ('CheckedIn','InExam')",
                "appointments" or "unit.blood" => "1=0",
                _ => "_PageRank<=1 OR Status IN ('PendingApproval','WaitingApproval','Resulted')"
            };
            cte += $", p1 AS (SELECT p0.*, CASE WHEN ({doneExpr}) THEN 2 WHEN ({string.Join(" OR ",conditions)}) THEN 1 ELSE 0 END _Q, {rank} _PageRank, {when} _PageWhen FROM p0), p2 AS (SELECT p1.*, CAST(CASE WHEN _Q=2 THEN 0 WHEN _Q=1 OR ({attention}) THEN 1 ELSE 0 END AS bit) _Attention FROM p1)";
            info = db.One<ListPageInfo>(cte + " SELECT COUNT(*) Total, COALESCE(SUM(CASE WHEN _Q<2 THEN 1 ELSE 0 END),0) Pending, COALESCE(SUM(CASE WHEN _Q=1 THEN 1 ELSE 0 END),0) Overdue, COALESCE(SUM(CASE WHEN _Q=2 THEN 1 ELSE 0 END),0) Done, COALESCE(SUM(CONVERT(int,_Attention)),0) Attention FROM p2" + option, dp);
            info.IsQueue = true;
            info.Tab = request.RecordId.HasValue ? "All" : request.Tab ?? (info.Pending > 0 ? "Pending" : "All");
            (filter, info.Filtered) = info.Tab switch { "Pending" => ("_Q<2", info.Pending), "Overdue" => ("_Q=1", info.Overdue), "Done" => ("_Q=2", info.Done), "Attention" => ("_Attention=1", info.Attention), _ => ("1=1", info.Total) };
            order = "CASE _Q WHEN 1 THEN 0 WHEN 0 THEN 1 ELSE 2 END, _PageRank, _PageWhen, Id DESC";
        }
        else
        {
            info.Total = db.Scalar<int>(cte + " SELECT COUNT(*) FROM p0" + option, dp);
            info.Filtered = info.Total;
        }
        if (request.CountOnly)
        {
            var summary = new DataTable(); summary.ExtendedProperties[Metadata] = info; return summary;
        }
        // Column names come from the displayed query schema; restrict them to simple identifiers.
        if (!string.IsNullOrEmpty(request.SortColumn) && Regex.IsMatch(request.SortColumn, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
        {
            // `columns` describes queue metadata, not the complete projection. Read the
            // actual source schema (zero rows) before accepting a sort field.
            var schema = db.Table(cte + " SELECT TOP (0) * FROM p0" + option, dp);
            if (schema.Columns.Cast<DataColumn>().Any(c => c.ColumnName.Equals(request.SortColumn, StringComparison.OrdinalIgnoreCase)))
            {
                var col = "[" + request.SortColumn + "]";
                order = col + (request.SortDescending ? " DESC" : " ASC") + (request.SortColumn.Equals(key, StringComparison.OrdinalIgnoreCase) ? "" : ", " + key + " DESC");
            }
        }
        string from = queue ? "p2" : "p0";
        int size = Size(request.Size);
        info.Page = Math.Clamp(request.Page, 1, LastPage(info.Filtered, size));
        if (key == "Id" && request.RecordId is int id)
        {
            dp.Add("__pgId", id);
            var row = db.Scalar<long?>(cte + $", numbered AS (SELECT Id, ROW_NUMBER() OVER(ORDER BY {order}) rn FROM {from} WHERE {filter}) SELECT MIN(rn) FROM numbered WHERE Id=@__pgId" + option, dp);
            if (row.HasValue) info.Page = (int)((row.Value - 1) / size + 1);
        }
        dp.Add("__pgOffset", (info.Page - 1) * size);
        dp.Add("__pgSize", size);
        var table = db.Table(cte + $" SELECT * FROM {from} WHERE {filter} ORDER BY {order} OFFSET @__pgOffset ROWS FETCH NEXT @__pgSize ROWS ONLY" + option, dp);
        if (table.Columns.Contains("_PageRank")) table.Columns.Remove("_PageRank");
        if (table.Columns.Contains("_PageWhen")) table.Columns.Remove("_PageWhen");
        table.ExtendedProperties[Metadata] = info;
        return table;
    }
}
