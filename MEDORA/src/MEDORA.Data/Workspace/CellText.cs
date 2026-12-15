using System.Globalization;
using MEDORA.Core.Localization;
using MEDORA.Data.Services;

namespace MEDORA.Data.Workspace;

/// <summary>
/// Tablo hücrelerinin ekranda görünen metni. Masaüstündeki tüm listeler (DataGridView) bu biçimlendiriciyi kullanır;
/// sütunlar metin sütunu olarak oluşturulduğundan Türkçe Windows'ta "Hücrenin biçimlendirilmiş değeri hatalı türde"
/// (FormatException) hatası oluşmaz. WinForms'tan bağımsızdır ve tr-TR/en-GB kültürleriyle test edilir.
/// </summary>
public static class CellText
{
    public static string Format(string column, object value, CultureInfo culture)
    {
        var lang = culture?.TwoLetterISOLanguageName == "en" ? "en" : "tr";
        switch (value)
        {
            case null: return "";
            case DBNull: return "";
            case DateTime d: return DateOnly.Contains(column ?? "") ? d.ToString("dd.MM.yyyy", culture) : AppointmentService.ToLocal(d).ToString("dd.MM.yyyy HH:mm", culture);
            case DateTimeOffset o: return AppointmentService.ToLocal(o.UtcDateTime).ToString("dd.MM.yyyy HH:mm", culture);
            case TimeSpan t: return t.ToString(@"hh\:mm", culture);
            case bool b: return L.Get(lang, b ? "common.yes" : "common.no");
            case decimal m: return m.ToString("#,##0.##", culture);
            case double x: return x.ToString("#,##0.##", culture);
            case float f: return f.ToString("#,##0.##", culture);
            case byte[]: return "";
            case string s when column=="PermissionCode" && s.Contains('.'):
                var parts=s.Split('.'); var mod=MEDORA.Core.Security.Catalog.Module(parts[0]); return mod==null ? s : L.Pick(lang,mod.NameTr,mod.NameEn)+" · "+(lang=="en"?MEDORA.Core.Security.Actions.En(parts[1]):MEDORA.Core.Security.Actions.Tr(parts[1]));
            case string s when column=="Source" && s is "Rol" or "Grup" or "Geçici" or "Kalıcı" or "Birim": return lang=="en" ? (s switch {"Rol"=>"Role","Grup"=>"Group","Geçici"=>"Temporary","Kalıcı"=>"Permanent",_=>"Department"}) : s;
            case string s when IsCode(column): return Choice(lang, s);
            case IFormattable fm: return fm.ToString(null, culture);
            default: return Convert.ToString(value, culture);
        }
    }

    /// <summary>Durum/seçenek kodunun iki dilli etiketi (st.*, opt.*, role.*); karşılığı yoksa kodun kendisi.</summary>
    public static string Choice(string lang, string v) =>
        L.Has("st." + v) ? L.Get(lang, "st." + v) : L.Has("opt." + v) ? L.Get(lang, "opt." + v) : L.Has("role." + v) ? L.Get(lang, "role." + v) : v;

    public static readonly HashSet<string> DateOnly = new(StringComparer.Ordinal) { "BirthDate", "HireDate", "LeaveDate", "StartDate", "EndDate", "ShiftDate", "MenuDate", "DueDate", "ExpiryDate", "Expiry", "NearestExpiry", "PurchaseDate", "WarrantyEnd", "ValidUntil", "AuditDate", "DecisionDate", "ReviewDate", "LastCalibration", "NextCalibration", "Day", "ContractStart", "ContractEnd" };

    private static readonly HashSet<string> Codes = new(StringComparer.Ordinal)
    {
        "Status", "Durum", "Kanal", "Kategori", "Tur", "Triyaj", "Sonuc", "Risk", "Modalite", "HistoryType", "Severity", "EndReason", "Priority", "Source", "Kind", "Category",
        "Channel", "Method", "LeaveType", "ShiftType", "TaskType", "Urgency", "IncidentType", "ArrivalMode", "TriageCategory", "StaffType", "WardType", "DeliveryType",
        "ProductType", "MovementType", "MaintenanceType", "Meal", "DietType", "ContractType", "DocType", "Result", "EntryType", "Section", "QueueStatus", "ExamStatus",
        "InstitutionType", "RoleCode", "Gender", "Flag", "IndicatorResult", "VerifyResult", "Department", "PreferredTime", "SenderKind",
    };

    public static bool IsCode(string column) => column != null && Codes.Contains(column);
}
