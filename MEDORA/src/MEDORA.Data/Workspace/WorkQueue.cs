using System.Data;
using System.Globalization;

namespace MEDORA.Data.Workspace;

/// <summary>
/// İş listesi mantığı (tüm modüllerde aynı): bir satır "bekleyen" mi "tamamlanan" mı, süresi geçmiş mi, öncelik sırası ne?
/// Ekranlardaki Bekleyen / Süresi geçen / Tamamlanan / Tümü sekmeleri ve sol menüdeki bildirim ışığı bu sınıfı kullanır.
/// </summary>
public static class WorkQueue
{
    /// <summary>Kapanmış iş durumları (genel). Görünüme özel istisnalar <see cref="DoneFor"/> içindedir.</summary>
    private static readonly HashSet<string> DoneDefault = new(StringComparer.Ordinal)
    {
        "Completed", "Done", "Closed", "Cancelled", "Rejected", "Resolved", "Paid", "Received", "Dispensed", "Delivered", "Reported", "Signed",
        "Answered", "Archived", "Discharged", "Referred", "Expired", "Approved", "Administered", "Verified", "Released", "Served", "Ordered",
        "Retired", "Recalled", "NoShow", "Published", "Acknowledged",
    };

    private static readonly Dictionary<string, HashSet<string>> DoneFor = new()
    {
        ["unit.chemo"] = new() { "Administered", "Cancelled" },
        ["unit.pathology"] = new() { "Reported", "Rejected" },
        ["decisions"] = new() { "Completed", "Cancelled" },
        ["cleaning"] = new() { "Verified", "Missed" },
        ["invoices"] = new() { "Paid", "Cancelled", "Refunded" },
        ["emergency"] = new() { "Admitted", "Discharged", "Referred" },
        ["unit.blood"] = new() { "Issued", "Transfused", "Expired", "Discarded" },
        ["contracts"] = new() { "Terminated" },
        ["purchaseRequests"] = new() { "Ordered", "Rejected", "Closed", "Cancelled" },
        ["purchaseOrders"] = new() { "Received", "Closed", "Cancelled" },
        ["worklist"] = new() { "Completed", "Cancelled", "NoShow" },
        ["appointments"] = new() { "Completed", "Cancelled", "NoShow" },
        ["apptRequests"] = new() { "Confirmed", "Rejected", "Cancelled" },
        ["radiology"] = new() { "Approved", "Archived", "Cancelled" },
        ["counts"] = new() { "Approved", "Rejected" },
        ["queue"] = new() { "Done", "NoShow", "Cancelled" },
    };

    /// <summary>Durum sütunu olsa da iş listesi olmayan (ana veri) ekranlar: burada sekme ve ışık gösterilmez.</summary>
    private static readonly HashSet<string> NotQueue = new(StringComparer.Ordinal)
    {
        "patients", "staff", "accounts", "beds", "devices", "itAssets", "licenses", "tariffs", "suppliers", "pharmacyStock", "stock", "expiringLots",
        "webPages", "webPosts", "webMenu", "webImages", "modules", "backups", "errors", "audit", "schedules", "budgets", "receivables", "shifts",
        "tempGrants", "unit.palliative", "unit.sterilization", "cafeteria", "admissions",
    };

    /// <summary>Bekleyen iş için kabul edilen azami süre (saat). Süre, satırın oluşturulma/talep zamanından ölçülür.</summary>
    private static readonly Dictionary<string, int> AgeLimitHours = new()
    {
        ["apptRequests"] = 24, ["webInbox"] = 24, ["consultations"] = 24, ["consultationsOut"] = 24, ["lab"] = 24, ["radiology"] = 48,
        ["purchaseRequests"] = 168, ["purchaseOrders"] = 720, ["expenses"] = 72, ["leaves"] = 72, ["complaints"] = 168,
        ["permissionRequests"] = 48, ["patientRemoval"] = 24, ["transfers"] = 72, ["incidents"] = 168, ["counts"] = 168, ["unit.pathology"] = 72, ["invoices"] = 720,
    };

    /// <summary>Planlanan zamanı geçtiği hâlde başlamamış iş (ör. ameliyat, temizlik) için bakılan sütunlar.</summary>
    private static readonly string[] PlannedColumns = { "ScheduledStart", "PlannedAt", "DueAt", "DueDate", "ScheduledAt" };
    private static readonly string[] CreatedColumns = { "RequestedAt", "CreatedAt", "ReceivedAt", "OrderedAt", "IssuedAt", "OccurredAt", "At", "ArrivedAt" };

    public static bool Applies(ViewDef v, DataTable t) => v != null && t != null && t.Columns.Contains("Status") && !NotQueue.Contains(v.Code);

    public static bool IsDone(ViewDef v, DataRow r)
    {
        if (r["Status"] is not string s) return false;
        if(v.Code=="lab") return s is "Approved" or "Rejected" or "Cancelled";
        if (v.Code == "worklist" && r.Table.Columns.Contains("ExamStatus") && r["ExamStatus"] is "Signed") return true;
        if (v.Code == "contracts") return DoneFor["contracts"].Contains(s);
        if (v.Code == "nurseTasks") return s is "Done" or "Cancelled" or "Skipped";
        if (DoneFor.TryGetValue(v.Code, out var set)) return set.Contains(s);
        return DoneDefault.Contains(s);
    }

    /// <summary>Süresi geçmiş bekleyen iş: açık son tarih geçmiş, planlanan saat geçmiş ya da görünümün azami bekleme süresi aşılmış.</summary>
    public static bool IsOverdue(ViewDef v, DataRow r, DateTime nowUtc)
    {
        if (IsDone(v, r)) return false;
        var t = r.Table;
        if (t.Columns.Contains("IsOverdue") && r["IsOverdue"] is not DBNull && Convert.ToInt32(r["IsOverdue"], CultureInfo.InvariantCulture) == 1) return true;
        if (r["Status"] is "Overdue") return true;
        if (v.Code == "contracts") return r["Status"] is "Expired" || t.Columns.Contains("DaysLeft") && r["DaysLeft"] is not DBNull && Convert.ToInt32(r["DaysLeft"], CultureInfo.InvariantCulture) < 0;
        if (v.Code == "emergency") return t.Columns.Contains("WaitMinutes") && r["Status"] is "Waiting" && r["WaitMinutes"] is not DBNull && Convert.ToInt32(r["WaitMinutes"], CultureInfo.InvariantCulture) > 30;
        if ((v.Code is "worklist" or "appointments") && (r["Status"] is "Scheduled" or "CheckedIn") && t.Columns.Contains("StartAt") && r["StartAt"] is DateTime start) return start < nowUtc;
        if (v.Code == "appointments" || v.Code == "queue") return false; // geçmiş randevular ayrıca "gelmedi" olarak işaretlenir
        foreach (var col in PlannedColumns)
            if (t.Columns.Contains(col) && r[col] is DateTime due)
                return col is "DueDate" ? due.Date.AddDays(1) <= Services.AppointmentService.ToLocal(nowUtc) : due < nowUtc;
        if (AgeLimitHours.TryGetValue(v.Code, out var hours))
            foreach (var col in CreatedColumns)
                if (t.Columns.Contains(col) && r[col] is DateTime created)
                    return (nowUtc - created).TotalHours > hours;
        return false;
    }

    /// <summary>Öncelik sırası: 0 en acil. Öncelik/triyaj/aciliyet sütunu yoksa 2.</summary>
    public static int Rank(DataRow r)
    {
        var t = r.Table;
        foreach (var col in new[] { "Priority", "TriageCategory", "Urgency", "Severity" })
            if (t.Columns.Contains(col) && r[col] is string p)
                return p switch
                {
                    "Critical" or "Stat" or "Red" or "Emergency" or "Urgent" or "Acil" => 0,
                    "High" or "Yellow" or "Major" => 1,
                    "Low" or "Green" or "Minor" or "Blue" => 3,
                    _ => 2,
                };
        return 2;
    }

    /// <summary>Satırın iş listesindeki tarihi (eskiden yeniye sıralama için).</summary>
    public static DateTime When(DataRow r)
    {
        foreach (var col in PlannedColumns.Concat(CreatedColumns).Append("StartAt"))
            if (r.Table.Columns.Contains(col) && r[col] is DateTime d) return d;
        return DateTime.MaxValue;
    }

    public static bool NeedsAttention(ViewDef v, DataRow r, DateTime now)
    {
        if (IsDone(v,r)) return false;
        if (IsOverdue(v,r,now)) return true;
        var status = r["Status"] as string;
        if (v.Code == "apptRequests") return status == "AwaitingCall";
        if (v.Code == "queue") return status is "Waiting" or "Called" or "OnHold";
        if (v.Code == "worklist") return status is "CheckedIn" or "InExam";
        if (v.Code == "appointments") return false;
        if (v.Code == "unit.blood") return false;
        return Rank(r) <= 1 || status is "PendingApproval" or "WaitingApproval" or "Resulted";
    }

    public sealed record Counts(int Pending, int Overdue, int Done);

    public static Counts Count(ViewDef v, DataTable t, DateTime nowUtc)
    {
        if (!Applies(v, t)) return new Counts(0, 0, 0);
        int p = 0, o = 0, d = 0;
        foreach (DataRow r in t.Rows)
        {
            if (IsDone(v, r)) { d++; continue; }
            p++; if (IsOverdue(v, r, nowUtc)) o++;
        }
        return new Counts(p, o, d);
    }

    /// <summary>
    /// Sol menüdeki bildirim ışığı: kullanıcının görebildiği iş listelerinde süresi geçen bekleyen iş sayısı (modül başına).
    /// Her ekran kendi yükleyicisiyle (yetki ve kapsam denetimiyle) okunur; hata veren ekran sayılmaz.
    /// </summary>
    public static Dictionary<string, Counts> ModuleAlerts(App.MedoraServices s, Infrastructure.UserContext u, Dictionary<string,string> destinations = null)
    {
        var result = new Dictionary<string, Counts>(StringComparer.Ordinal);
        var now = DateTime.UtcNow;
        var seen = new Dictionary<string, HashSet<(string, string)>>();
        var best = new Dictionary<string, int>();
        foreach (var v in WorkspaceCatalog.All.Where(v => v.Load != null && v.Custom == null && !NotQueue.Contains(v.Code) && v.IsVisibleTo(u) && !u.DisabledModules.Contains(v.Module)))
        {
            try
            {
                bool shared = v.Code.StartsWith("tickets", StringComparison.OrdinalIgnoreCase) || v.Code is "consultations" or "consultationsOut";
                var t = v.Load(new LoadContext { S = s, User = u, From = DateTime.Today.AddDays(-v.DaysBack), To = DateTime.Today.AddDays(v.Dates == DateFilter.Past ? 0 : v.DaysForward), Lang = u.Language ?? "tr", PageRequest = shared ? null : new Infrastructure.ListPageRequest(v.Code, 1, 25, CountOnly: true) });
                var summary = Infrastructure.ListPaging.Info(t);
                if (summary != null)
                {
                    if (!summary.IsQueue) continue;
                    if (destinations != null && summary.Attention > best.GetValueOrDefault(v.Module)) { best[v.Module] = summary.Attention; destinations[v.Module] = v.Code; }
                    result[v.Module] = result.TryGetValue(v.Module, out var aggregate) ? new Counts(aggregate.Pending + summary.Attention, aggregate.Overdue + summary.Overdue, aggregate.Done + summary.Done) : new Counts(summary.Attention, summary.Overdue, summary.Done);
                    continue;
                }
                if (!Applies(v, t)) continue;
                // aynı kaydı gösteren ekranlar (ör. "açtığım" ve "birimime gelen" talepler) bir kez sayılır
                var sig = v.Code.StartsWith("tickets", StringComparison.OrdinalIgnoreCase) ? "tickets" : v.Code is "consultations" or "consultationsOut" ? "consultations" : v.Code;
                if (!seen.TryGetValue(v.Module, out var set)) seen[v.Module] = set = new HashSet<(string, string)>();
                int p = 0, o = 0, d = 0;
                foreach (DataRow r in t.Rows)
                {
                    if (t.Columns.Contains("Id") && !set.Add((sig, Convert.ToString(r["Id"], CultureInfo.InvariantCulture)))) continue;
                    if (IsDone(v, r)) { d++; continue; }
                    if (!NeedsAttention(v, r, now)) continue;
                    p++; if (IsOverdue(v, r, now)) o++;
                }
                var visiblePending = t.Rows.Cast<DataRow>().Count(r => NeedsAttention(v, r, now));
                if (destinations != null && visiblePending > best.GetValueOrDefault(v.Module)) { best[v.Module] = visiblePending; destinations[v.Module] = v.Code; }
                result[v.Module] = result.TryGetValue(v.Module, out var x) ? new Counts(x.Pending + p, x.Overdue + o, x.Done + d) : new Counts(p, o, d);
            }
            catch (Exception ex) { s.Audit.Error("Desktop.WorkQueue." + v.Code, ex, u.UserId); }
        }
        return result;
    }
}
