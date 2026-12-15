using System.Data;
using System.Globalization;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Workspace;

/// <summary>
/// Masaüstü çalışma alanının arayüzden bağımsız tanımları: her görünüm bir veri kaynağına, filtrelere ve
/// servis katmanına bağlı eylemlere sahiptir. WinForms yalnız bu tanımları çizer; iş kuralı ve yetki servislerde kalır.
/// Tanımlar arayüzsüz olduğu için xUnit ile Linux'ta da doğrulanır (her görünüm yüklenir, her eylem yetkisi katalogda vardır).
/// </summary>
/// <summary>Slot: seçilen hekim (DoctorId) ve gün (Day) alanlarına göre boş randevu saatleri; değer yerel başlangıç zamanıdır.</summary>
public enum FieldType { Text, Multiline, Int, Decimal, Date, DateTime, Bool, Choice, Lookup, Password, File, Slot }

public enum LookupKind
{
    Patient, Doctor, Staff, StaffWithoutAccount, DoctorWithoutAssistant, Nurse, Specialty, OrgUnit, Ward, AvailableBed, Warehouse, Material, Medication, Supplier,
    OperatingRoom, RadProcedure, LabTest, Role, User, Device, ItAsset, Institution, Tariff, ActiveAdmission, License
}

public sealed record FieldDef
{
    public string Name { get; init; }
    public string LabelKey { get; init; }
    public FieldType Type { get; init; } = FieldType.Text;
    public bool Required { get; init; } = true;
    public string[] Choices { get; init; }
    /// <summary>Seçeneklerin görünen metinleri (verilmezse seçenek kodu yerelleştirilir). Ör. kişi listesi.</summary>
    public string[] ChoiceTexts { get; init; }
    public LookupKind Lookup { get; init; }
    public bool Multi { get; init; }
    public int MaxLength { get; init; } = 200;
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    /// <summary>Seçili satırdan veya sabit değerden başlangıç değeri.</summary>
    public Func<DataRow, object> Default { get; init; }
    public string FileFilter { get; init; }
}

public sealed class ActionContext
{
    public MedoraServices S { get; init; }
    public UserContext User { get; init; }
    public DataRow Row { get; init; }
    /// <summary>Ayrıntı satırı eylemlerinde üst (ana tablo) satırı.</summary>
    public DataRow Parent { get; init; }
    public Dictionary<string, object> Values { get; init; } = new();
    public string Lang { get; init; } = "tr";

    public int Id => Convert.ToInt32(Row["Id"], CultureInfo.InvariantCulture);
    public int RowInt(string col) => Convert.ToInt32(Row[col], CultureInfo.InvariantCulture);
    public string Str(string name) => Values.TryGetValue(name, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() : null;
    public int Int(string name) => Values.TryGetValue(name, out var v) && v != null && v != DBNull.Value ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : throw new ValidationException("err.validation", name);
    public int? IntN(string name) => Values.TryGetValue(name, out var v) && v != null && v != DBNull.Value && !(v is string s && s.Length == 0) ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : null;
    public decimal Dec(string name) => Values.TryGetValue(name, out var v) && v != null ? Convert.ToDecimal(v, CultureInfo.InvariantCulture) : throw new ValidationException("err.validation", name);
    public decimal? DecN(string name) => Values.TryGetValue(name, out var v) && v != null && v != DBNull.Value ? Convert.ToDecimal(v, CultureInfo.InvariantCulture) : null;
    public DateTime Date(string name) => Values.TryGetValue(name, out var v) && v is DateTime d ? d : throw new ValidationException("err.validation", name);
    public DateTime? DateN(string name) => Values.TryGetValue(name, out var v) && v is DateTime d ? d : null;
    public bool Bool(string name) => Values.TryGetValue(name, out var v) && v is bool b && b;
    public int[] Ids(string name) => Values.TryGetValue(name, out var v) && v is int[] a ? a : Array.Empty<int>();
    public (string Name, byte[] Data)? File(string name) => Values.TryGetValue(name, out var v) && v is ValueTuple<string, byte[]> f ? f : null;
    /// <summary>Yerel saat girişini UTC'ye çevirir (tüm zaman damgaları veritabanında UTC).</summary>
    public DateTime Utc(string name) => Services.AppointmentService.ToUtc(Date(name));
}

/// <summary>Eylem sonucu: kullanıcıya gösterilecek mesaj; isteğe bağlı olarak bir kez gösterilecek gizli değer (ör. geçici parola) veya kaydedilecek dosya.</summary>
public sealed class ActionResult
{
    public string MessageKey { get; init; } = "common.done";
    public object[] Args { get; init; } = Array.Empty<object>();
    public string Secret { get; init; }
    public string SecretLabelKey { get; init; }
    public (string FileName, byte[] Data)? File { get; init; }
    public int? OpenPatientId { get; init; }
    public static ActionResult Done => new();
    public static ActionResult Msg(string key, params object[] args) => new() { MessageKey = key, Args = args };
}

public enum Selection { None, Single }
public enum ActionStyle { Normal, Primary, Danger }

public sealed record ActionDef
{
    public string Code { get; init; }
    public string LabelKey { get; init; }
    public string Permission { get; init; }
    public Selection Selection { get; init; } = Selection.Single;
    public ActionStyle Style { get; init; }
    public bool Confirm { get; init; }
    public FieldDef[] Fields { get; init; } = Array.Empty<FieldDef>();
    /// <summary>Satıra göre üretilen ek alanlar (ör. teklif satırı başına birim fiyat).</summary>
    public Func<ActionContext, FieldDef[]> DynamicFields { get; init; }
    public Func<DataRow, bool> EnabledFor { get; init; }
    public Func<ActionContext, ActionResult> Run { get; init; }
    /// <summary>Özel ekran açan eylemler (ör. muayene formu, PACS görüntüleyici): arayüz bu kodu tanır.</summary>
    public string OpensView { get; init; }
}

public enum DateFilter { None, Past, Future, Around }

public sealed class LoadContext
{
    public ListPageRequest PageRequest { get; init; }
    public MedoraServices S { get; init; }
    public UserContext User { get; init; }
    public string Search { get; init; }
    public string Status { get; init; }
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public int? PatientId { get; init; }
    public string Lang { get; init; } = "tr";
    public DateTime FromUtc => Services.AppointmentService.ToUtc(From.Date);
    public DateTime ToUtc => Services.AppointmentService.ToUtc(To.Date.AddDays(1));
}

public sealed class DetailDef
{
    public string TitleKey { get; init; }
    public Func<ActionContext, DataTable> Load { get; init; }
    /// <summary>Ayrıntı satırı üzerinde çalışan eylemler (Row = ayrıntı satırı, Parent = ana satır).</summary>
    public ActionDef[] Actions { get; init; } = Array.Empty<ActionDef>();
    public string[] Hidden { get; init; } = Array.Empty<string>();
}

public sealed class ViewDef
{
    public string Code { get; init; }
    public string Module { get; init; }
    public string TitleKey { get; init; }
    public string Permission { get; init; }
    public bool HasSearch { get; init; }
    public string[] Statuses { get; init; }
    public DateFilter Dates { get; init; }
    public int DaysBack { get; init; } = 30;
    public int DaysForward { get; init; } = 7;
    public Func<LoadContext, DataTable> Load { get; init; }
    public ActionDef[] Actions { get; init; } = Array.Empty<ActionDef>();
    public DetailDef[] Details { get; init; } = Array.Empty<DetailDef>();
    public string[] Hidden { get; init; } = Array.Empty<string>();
    /// <summary>Satır çift tıklandığında hasta sekmesini açmak için hasta kimliği sütunu.</summary>
    public string PatientColumn { get; init; }
    /// <summary>Özel çizilen görünümler (dashboard, pacs, accounts, exam, reports, support, system).</summary>
    public string Custom { get; init; }
    public bool PatientScoped { get; init; }
    /// <summary>İzin dışında ek görünürlük koşulu (ör. gelen kutusu: kullanıcının sorumlu olduğu bir birim varsa).</summary>
    public Func<UserContext, bool> Visible { get; init; }
    public bool IsVisibleTo(UserContext u) => u != null && u.Has(Permission) && (Visible == null || Visible(u));
}
