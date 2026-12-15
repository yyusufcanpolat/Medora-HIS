using System.Data;
using MEDORA.Core.Security;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Workspace;
using Xunit;
using Xunit.Abstractions;

namespace MEDORA.Tests;

/// <summary>
/// Yetki matrisi: masaüstü kataloğundaki her görünüm ve her eylem, yalnız o yetkisi eksik olan bir personel
/// (diğer tüm yetkileri olan, süper yönetici olmayan kullanıcı) tarafından çağrıldığında servis katmanında reddedilmelidir.
/// Arayüzün düğmeyi gizlemesine güvenilmez: eylem doğrudan çalıştırılır.
/// </summary>
[Collection("db")]
public class PermissionMatrixTests
{
    private readonly TestEnv E;
    private readonly ITestOutputHelper _out;
    public PermissionMatrixTests(TestEnv env, ITestOutputHelper output) { E = env; _out = output; }

    /// <summary>Tasarım gereği alternatif yetkiyle de erişilen uçlar (gerekçesiyle). Liste dışındaki her sızıntı testi düşürür.</summary>
    private static readonly Dictionary<string, string> Alternatives = new()
    {
        ["action:lab.collect"] = "Numuneyi servis hemşiresi de alabilir: nursing.edit alternatif yetkidir (LabService.Collect).",
        ["view:pharmacyStock"] = "Reçete yazan hekim stok durumunu prescriptions.view ile görebilir (SupplyService.MedicationStock).",
    };

    private UserContext Without(UserContext template, string missing) => new()
    {
        UserId = template.UserId, Username = template.Username, DisplayName = template.DisplayName, RoleCode = template.RoleCode,
        IsSuperAdmin = false, IsPatient = false, StaffId = template.StaffId, StaffType = template.StaffType, OrgUnitId = template.OrgUnitId,
        SpecialtyId = template.SpecialtyId, Ceiling = 900, SessionId = Guid.Empty, Client = "Test", Machine = "test", Ip = "127.0.0.1",
        Permissions = new HashSet<string>(Catalog.AllPermissions().Where(p => p != missing), StringComparer.Ordinal),
    };

    private static IEnumerable<(string Where, ActionDef Action, ViewDef View)> AllActions()
    {
        foreach (var v in WorkspaceCatalog.All)
        {
            foreach (var a in v.Actions) yield return (v.Code, a, v);
            foreach (var d in v.Details) foreach (var a in d.Actions) yield return (v.Code + "/" + d.TitleKey, a, v);
        }
        foreach (var a in WorkspaceCatalog.PatientRecordActions()) yield return ("patient-record", a, null);
        foreach (var a in WorkspaceCatalog.DocumentActions()) yield return ("patient-documents", a, null);
        foreach (var a in WorkspaceCatalog.ExamOrderActions()) yield return ("exam-orders", a, null);
    }

    /// <summary>Görünümün şemasından, tüm sütunları dolu yapay bir satır (var olmayan kayıt kimlikleri).</summary>
    private DataRow RowFor(ViewDef v, UserContext admin, UserContext self)
    {
        DataTable t = null;
        if (v?.Load != null)
        {
            try
            {
                t = v.Load(new LoadContext { S = E.S, User = admin, From = DateTime.Today.AddDays(-400), To = DateTime.Today.AddDays(400), Lang = "tr" });
                // kullanıcının kendi kaydı seçilmez (ör. kendi izin talebi yetkisiz de yapılabilir: tasarım gereği)
                var own = t.Rows.Cast<DataRow>().FirstOrDefault(r => !t.Columns.Contains("Id") || r["Id"] is not int id || (id != self.StaffId && id != self.UserId));
                if (own != null) return own;
            }
            catch { t = null; }
        }
        t ??= new DataTable();
        foreach (var c in new[] { "Id", "PatientId", "ExamId", "OrderId", "AppointmentId", "AdmissionId", "UserId", "StaffId" })
            if (!t.Columns.Contains(c)) t.Columns.Add(c, typeof(int));
        var r = t.NewRow();
        foreach (DataColumn c in t.Columns)
            r[c] = c.DataType == typeof(string) ? "x" : c.DataType == typeof(DateTime) ? DateTime.UtcNow : c.DataType == typeof(bool) ? false
                : c.DataType == typeof(decimal) ? 1m : c.DataType == typeof(long) ? 999999L : c.DataType == typeof(Guid) ? Guid.NewGuid() : c.DataType == typeof(byte[]) ? Array.Empty<byte>() : c.DataType == typeof(TimeSpan) ? TimeSpan.Zero : (object)Convert.ChangeType(999999, c.DataType);
        t.Rows.Add(r);
        return r;
    }

    private static Dictionary<string, object> ValuesFor(ActionDef a, ActionContext probe)
    {
        var fields = a.Fields.ToList();
        try { if (a.DynamicFields != null) fields.AddRange(a.DynamicFields(probe)); } catch { }
        var vals = new Dictionary<string, object>();
        foreach (var f in fields)
        {
            object v = null;
            try { v = f.Default?.Invoke(probe.Row); } catch { }
            vals[f.Name] = v ?? f.Type switch
            {
                FieldType.Int or FieldType.Lookup => f.Multi ? new[] { 1 } : 1,
                FieldType.Decimal => 1m,
                FieldType.Date or FieldType.DateTime or FieldType.Slot => DateTime.Today.AddDays(1).AddHours(10),
                FieldType.Bool => false,
                FieldType.Choice => f.Choices?.FirstOrDefault() ?? "x",
                FieldType.Password => "Matris-Testi-2026!x",
                FieldType.File => ("a.pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }),
                _ => "Yetki matrisi testi",
            };
        }
        return vals;
    }

    [Fact]
    public void Every_catalog_action_is_rejected_server_side_without_its_permission()
    {
        var admin = E.Admin;
        var template = E.Nurse; // gerçek, süper yönetici olmayan personel hesabı
        var auditBefore = E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Action LIKE N'Denied:%'");
        int forbidden = 0, total = 0, alternative = 0;
        var leaks = new List<string>(); var other = new List<string>(); var precondition = new List<string>();
        var full = Without(template, "-");
        foreach (var (where, a, v) in AllActions())
        {
            if (string.IsNullOrEmpty(a.Permission) || a.Run == null) continue;
            total++;
            var user = Without(template, a.Permission);
            var row = RowFor(v, admin, template);
            var probe = new ActionContext { S = E.S, User = user, Row = row, Parent = row, Lang = "tr" };
            var ctx = new ActionContext { S = E.S, User = user, Row = row, Parent = row, Values = ValuesFor(a, probe), Lang = "tr" };
            try
            {
                a.Run(ctx);
                if (Alternatives.TryGetValue($"action:{where}.{a.Code}", out var why)) { _out.WriteLine($"  izinli alternatif: {where}.{a.Code}: {why}"); alternative++; continue; }
                leaks.Add($"{where}.{a.Code} [{a.Permission}] yetkisiz kullanıcıyla BAŞARILI oldu");
            }
            catch (ForbiddenException) { forbidden++; }
            catch (Exception ex)
            {
                // Yetki adımına gelinmeden veri önkoşulu (yok kayıt, durum, doğrulama) nedeniyle durdu mu?
                // Aynı eylem tüm yetkileri olan (süper yönetici olmayan) kullanıcıyla da aynı türde hata veriyorsa bu bir yetki açığı değildir.
                var what = $"{where}.{a.Code} [{a.Permission}] -> {ex.GetType().Name}: {(ex as MedoraException)?.Key ?? ex.Message}";
                var fctx = new ActionContext { S = E.S, User = full, Row = row, Parent = row, Values = ctx.Values, Lang = "tr" };
                try { a.Run(fctx); other.Add(what + " (tam yetkili kullanıcıyla BAŞARILI: belirsiz)"); }
                catch (Exception fx) when (fx.GetType() == ex.GetType() && (fx as MedoraException)?.Key == (ex as MedoraException)?.Key) { precondition.Add(what); }
                catch (Exception fx) { other.Add(what + $" (tam yetkili: {fx.GetType().Name})"); }
            }
        }
        var auditAfter = E.S.Db.Scalar<int>("SELECT COUNT(*) FROM dbo.AuditLog WHERE Action LIKE N'Denied:%'");
        _out.WriteLine($"Eylem: {total}, ForbiddenException: {forbidden}, veri önkoşulu (iki kullanıcıda da aynı hata): {precondition.Count}, gerekçeli alternatif yetki: {alternative}, belirsiz: {other.Count}, sızıntı: {leaks.Count}, yeni red denetim kaydı: {auditAfter - auditBefore}");
        foreach (var o in precondition) _out.WriteLine("  önkoşul: " + o);
        foreach (var o in other) _out.WriteLine("  BELİRSİZ: " + o);
        Assert.True(leaks.Count == 0, string.Join("\n", leaks));
        Assert.True(other.Count == 0, "Yalnız yetkisiz kullanıcıda farklı hata veren eylemler:\n" + string.Join("\n", other));
        Assert.True(forbidden >= total * 3 / 4, $"Eylemlerin en az %75'i doğrudan yetki reddiyle doğrulanmalı ({forbidden}/{total})");
        Assert.True(auditAfter - auditBefore >= forbidden, "Her red denetim kaydına yazılmalı");
    }

    [Fact]
    public void Every_catalog_view_is_rejected_server_side_without_its_permission()
    {
        var template = E.Nurse;
        int total = 0; var leaks = new List<string>();
        foreach (var v in WorkspaceCatalog.All.Where(v => v.Load != null && !string.IsNullOrEmpty(v.Permission)))
        {
            total++;
            var user = Without(template, v.Permission);
            try
            {
                v.Load(new LoadContext { S = E.S, User = user, From = DateTime.Today.AddDays(-30), To = DateTime.Today.AddDays(7), Lang = "tr" });
                leaks.Add($"{v.Code} [{v.Permission}] yetkisiz yüklendi");
            }
            catch (ForbiddenException) { continue; }
            catch (Exception ex) { leaks.Add($"{v.Code} [{v.Permission}] -> {ex.GetType().Name}"); continue; }
            if (Alternatives.TryGetValue("view:" + v.Code, out var why)) { _out.WriteLine($"  izinli alternatif: {v.Code}: {why}"); leaks.RemoveAt(leaks.Count - 1); }
        }
        _out.WriteLine($"Görünüm: {total}, reddedilmeyen: {leaks.Count}");
        Assert.True(leaks.Count == 0, string.Join("\n", leaks));
    }
}
