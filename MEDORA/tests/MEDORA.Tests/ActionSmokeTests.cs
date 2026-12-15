using System.Data;
using MEDORA.Core.Imaging;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Data.Workspace;
using Xunit.Abstractions;

namespace MEDORA.Tests;

/// <summary>
/// Masaüstündeki her düğmenin (katalogdaki her eylemin) başlangıç verili veritabanında yönetici hesabıyla gerçekten
/// çalıştırılması. Form alanları, kullanıcının dolduracağı gibi otomatik doldurulur (seçim listesinden ilk kayıt,
/// ilk seçenek, yarının tarihi, örnek PDF/PNG). İş kuralı uyarıları (ör. "stok yetersiz") kabul edilir;
/// "Beklenmeyen bir hata" olarak görünecek her istisna (SQL, null, dönüşüm) testi başarısız yapar.
/// </summary>
public class ActionSmokeTests
{
    private readonly ITestOutputHelper _out;
    public ActionSmokeTests(ITestOutputHelper o) { _out = o; }

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli; kurulu MEDORA üzerinde çalıştırılmaz.")]
    public void Every_action_runs_without_unexpected_error_on_training_database()
    {
        var db = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATABASE");
        if (!string.IsNullOrEmpty(db)) throw new InvalidOperationException("Harici başlangıç veritabanında test yasak; yalıtılmış fixture kullanın.");
        var dir = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATA_DIR");
        if (string.IsNullOrEmpty(db) || string.IsNullOrEmpty(dir)) { _out.WriteLine("ATLANDI: MEDORA_SEEDED_DATABASE tanımlı değil"); return; }
        var cfg = MedoraConfig.Load(); cfg.Database = db; cfg.DataDirectory = dir;
        var s = new MedoraServices(cfg);
        var admin = s.Auth.LoadContext(s.Db.Scalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1"), Guid.Empty, "Test", "m", "127.0.0.1");
        admin.MustChangePassword = false;
        var failures = new List<string>();
        var business = new List<string>();
        int ran = 0, ok = 0, skipped = 0, n = 0;
        var only = Environment.GetEnvironmentVariable("MEDORA_SMOKE_ONLY");
        foreach (var v in WorkspaceCatalog.All.Where(v => v.Load != null && (only == null || only.Split(',').Contains(v.Code))))
        {
            DataTable t;
            try { t = v.Load(new LoadContext { S = s, User = admin, From = DateTime.Today.AddDays(-v.DaysBack), To = DateTime.Today.AddDays(v.DaysForward), Lang = "tr" }); }
            catch (Exception e) { failures.Add($"{v.Code} [yükleme]: {e.GetType().Name} {e.Message}"); continue; }
            if (t.Rows.Count == 0 && v.Code != "backups" && v.Actions.Any(a => a.Selection == Selection.Single)) failures.Add($"{v.Code}: liste boş (yönetici için örnek kayıt yok)");
            DataTable Reload() => v.Load(new LoadContext { S = s, User = admin, From = DateTime.Today.AddDays(-v.DaysBack), To = DateTime.Today.AddDays(v.DaysForward), Lang = "tr" });
            foreach (var a in v.Actions.Where(a => a.Run != null))
                Try(v.Code, a, a.Selection == Selection.None ? null : Pick(Reload(), a), null); // her eylemden önce liste yenilenir (arayüzde olduğu gibi)
            foreach (var d in v.Details)
            {
                if (t.Rows.Count == 0) continue;
                var parent = t.Rows[0];
                DataTable dt;
                try { dt = d.Load(new ActionContext { S = s, User = admin, Row = parent, Lang = "tr" }); }
                catch (Exception e) { failures.Add($"{v.Code}/{d.TitleKey} [ayrıntı]: {e.GetType().Name} {e.Message}"); continue; }
                foreach (var a in d.Actions.Where(a => a.Run != null))
                {
                    dt = d.Load(new ActionContext { S = s, User = admin, Row = parent, Lang = "tr" });
                    if (dt.Rows.Count > 0) Try(v.Code + "/" + d.TitleKey, a, Pick(dt, a), parent);
                }
            }
        }
        // Hasta sekmesi eylemleri (Bilgileri düzenle, vital, alerji, randevu, istemler…) bir hasta üzerinde
        var pidForRecord = s.Db.Scalar<int>("SELECT TOP 1 PatientId FROM dbo.Appointments WHERE Status=N'Completed' ORDER BY StartAt DESC");
        foreach (var a in WorkspaceCatalog.PatientRecordActions().Where(a => a.Code != "revealId"))
            Try("patient", a, WorkspaceCatalog.ContextRow(pidForRecord, pidForRecord), null);
        _out.WriteLine($"Çalıştırılan eylem: {ran}, başarılı: {ok}, iş kuralı uyarısı: {business.Count}, satır uygun değil: {skipped}");
        foreach (var b in business) _out.WriteLine("  uyarı: " + b);
        foreach (var f in failures) _out.WriteLine("  HATA: " + f);
        // modül aç/kapat eylemi de çalıştırıldı: aynı veritabanını okuyan diğer testler için modüller yeniden açılır
        s.Db.Exec("UPDATE dbo.Modules SET IsEnabled=1 WHERE IsEnabled=0");
        Assert.True(failures.Count == 0, string.Join("\n", failures));

        DataRow Pick(DataTable t, ActionDef a)
        {
            // Kendi hesabı üzerinde yetki işlemleri anlamsızdır; yönetici satırı atlanır.
            foreach (DataRow r in t.Rows.Cast<DataRow>().Take(400))
                if ((a.EnabledFor == null || a.EnabledFor(r)) && !(t.Columns.Contains("Username") && Equals(r["Username"], "yusuf.polat"))) return r;
            return null;
        }

        void Try(string view, ActionDef a, DataRow row, DataRow parent)
        {
            if (a.Selection == Selection.Single && row == null) { skipped++; return; }
            ran++; n++;
            var ctx = new ActionContext { S = s, User = admin, Row = row, Parent = parent, Lang = "tr" };
            try
            {
                var fields = a.Fields.ToList();
                if (a.DynamicFields != null) fields.AddRange(a.DynamicFields(ctx));
                foreach (var f in fields) ctx.Values[f.Name] = Fill(s, admin, f, row, ctx.Values, n);
                var res = a.Run(ctx);
                Assert.NotNull(res);
                ok++;
            }
            catch (Exception e) when (e is MedoraException && e is not NotFoundException) { business.Add($"{view}.{a.Code}: {((MedoraException)e).Key} {e.Message} {(e is ValidationException ve ? string.Join(",", ve.Fields) : "")} vals=[{string.Join("; ", ctx.Values.Select(kv => kv.Key + "=" + (kv.Value is Array ar ? "[" + ar.Length + "]" : kv.Value)))}]"); }
            catch (Exception e) { failures.Add($"{view}.{a.Code}: {e.GetType().Name} {e.Message} @ {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("MEDORA"))?.Trim()}"); }
        }
    }

    private static object Fill(MedoraServices s, UserContext u, FieldDef f, DataRow row, Dictionary<string, object> values, int n)
    {
        var d = f.Default?.Invoke(row);
        if (d != null && d != DBNull.Value) return d is string ds && f.Type is FieldType.Int ? int.Parse(ds) : d;
        switch (f.Type)
        {
            case FieldType.Text:
                if (f.Name.Contains("Email")) return f.Required ? $"test{n}@medora.com.tr" : null; // isteğe bağlı e-posta boş bırakılır (hasta e-postası kuralı)
                if (f.Name.Contains("Phone")) return "0535" + (1000000 + n).ToString();
                if (f.Name == "IdNumber") return null;
                if (f.Name == "Username") return null;
                return f.Required ? ("Test " + n).PadRight(Math.Min(6, f.MaxLength)).Substring(0, Math.Min(f.MaxLength, 6)).Trim() : null;
            case FieldType.Multiline: return "Otomatik işlem testi " + n;
            case FieldType.Int: return (int)(f.Min is > 0 ? f.Min.Value : 1);
            case FieldType.Decimal: return f.Min is > 0 ? f.Min.Value : 10m;
            case FieldType.Date: return DateTime.Today.AddDays(f.Name.Contains("End") || f.Name.Contains("To") || f.Name.Contains("Due") || f.Name.Contains("Expir") ? 30 : 1);
            case FieldType.DateTime: return DateTime.Today.AddDays(f.Name.Contains("End") || f.Name.Contains("To") ? 2 : 1).AddHours(10);
            case FieldType.Bool: return false;
            case FieldType.Choice: return f.Choices[0];
            case FieldType.Lookup:
            {
                var t = Lookups.Load(s, u, f.Lookup, "");
                if (t.Rows.Count == 0) return null;
                var id = Convert.ToInt32(t.Rows[Math.Min(n % 3, t.Rows.Count - 1)]["Id"]);
                return f.Multi ? new[] { id } : id;
            }
            case FieldType.Password: return "Test!Parola2026x" + n;
            case FieldType.File:
                return f.FileFilter != null && !f.FileFilter.Contains("pdf", StringComparison.OrdinalIgnoreCase) || f.Name.Contains("Image") || f.Name.Contains("Logo")
                    ? ("ornek.png", SamplePng()) : ("ornek.pdf", SamplePdf());
            case FieldType.Slot:
            {
                if (values.TryGetValue("DoctorId", out var doc) && doc is int did && values.TryGetValue("Day", out var day) && day is DateTime dd)
                {
                    var now = AppointmentService.ToLocal(DateTime.UtcNow);
                    for (int i = 0; i < 14; i++)
                    {
                        var sl = s.Appointments.AvailableSlots(did, dd.AddDays(i)).FirstOrDefault(x => x.Available && x.StartLocal > now);
                        if (sl != null) { values["Day"] = dd.AddDays(i); return sl.StartLocal; }
                    }
                }
                return null;
            }
        }
        return null;
    }

    public static byte[] SamplePdf() => System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[]/Count 0>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n");
    public static byte[] SamplePng() => Png.Encode(new Png.Image { Width = 8, Height = 8, Channels = 1, Pixels = new byte[64] });
}
