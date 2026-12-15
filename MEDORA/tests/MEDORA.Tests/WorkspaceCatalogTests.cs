using System.Data;
using MEDORA.Core.Localization;
using MEDORA.Core.Security;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Workspace;

namespace MEDORA.Tests;

/// <summary>
/// Masaüstü görünüm kataloğunun doğrulaması: yetkiler katalogda tanımlı, tüm etiketler TR/EN sözlükte,
/// seçenekler yerelleştirilmiş; başlangıç verili veritabanında her görünüm hatasız yüklenir ve görünen her sütunun başlığı vardır.
/// </summary>
public class WorkspaceCatalogTests
{
    private static readonly HashSet<string> Perms = Catalog.AllPermissions().ToHashSet();

    public static string ChoiceKey(string v) => L.Has("st." + v) ? "st." + v : "opt." + v;

    [Fact]
    public void Catalog_definitions_are_complete_and_localized()
    {
        var missing = new SortedSet<string>();
        var problems = new List<string>();
        Assert.Equal(WorkspaceCatalog.All.Count, WorkspaceCatalog.All.Select(v => v.Code).Distinct().Count());
        foreach (var v in WorkspaceCatalog.All)
        {
            if (!Perms.Contains(v.Permission)) problems.Add($"{v.Code}: yetki {v.Permission}");
            if (Catalog.Module(v.Module) == null) problems.Add($"{v.Code}: modül {v.Module}");
            if (!L.Has(v.TitleKey)) missing.Add(v.TitleKey);
            foreach (var s in v.Statuses ?? Array.Empty<string>()) if (!L.Has(ChoiceKey(s))) missing.Add(ChoiceKey(s));
            foreach (var a in v.Actions.Concat(v.Details.SelectMany(d => d.Actions))) CheckAction(v.Code, a, problems, missing);
            foreach (var d in v.Details) if (!L.Has(d.TitleKey)) missing.Add(d.TitleKey);
        }
        // hasta sekmesi, belge ve muayene ekranı eylemleri
        foreach (var a in WorkspaceCatalog.PatientRecordActions().Concat(WorkspaceCatalog.DocumentActions()).Concat(WorkspaceCatalog.ExamOrderActions())) CheckAction("patient", a, problems, missing);
        foreach (var k in new[] { "f.UnitPriceFor", "f.QtyFor" }) if (!L.Has(k)) missing.Add(k);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(missing.Count == 0, "Eksik çeviri anahtarları:\n" + string.Join("\n", missing));
    }

    private static void CheckAction(string view, ActionDef a, List<string> problems, SortedSet<string> missing)
    {
        if (!Perms.Contains(a.Permission)) problems.Add($"{view}.{a.Code}: yetki {a.Permission}");
        if (!L.Has(a.LabelKey)) missing.Add(a.LabelKey);
        if (a.Run == null && a.OpensView == null) problems.Add($"{view}.{a.Code}: işlevsiz eylem");
        foreach (var f in a.Fields)
        {
            if (!L.Has(f.LabelKey)) missing.Add(f.LabelKey);
            if (f.Type == FieldType.Choice && f.Name != "Permission")
                foreach (var c in f.Choices) if (f.Name == "RoleCode" ? !L.Has("role." + c) : !L.Has(ChoiceKey(c)) && !IsLiteral(c)) missing.Add(ChoiceKey(c));
        }
    }

    /// <summary>Saat, kan grubu, akademik unvan gibi dile bağlı olmayan sabit seçenekler.</summary>
    public static bool IsLiteral(string c) => c.Length > 0 && (char.IsDigit(c[0]) || c.EndsWith("+") || c.EndsWith("-") || c.Contains("Dr."));

    [Fact(Skip = "Yalıtılmış eğitim veritabanı düzeneği gerekli.")]
    public void Every_view_loads_on_training_database_with_localized_columns()
    {
        var db = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATABASE");
        if (!string.IsNullOrEmpty(db)) throw new InvalidOperationException("Harici başlangıç veritabanında test yasak; yalıtılmış fixture kullanın.");
        var dir = Environment.GetEnvironmentVariable("MEDORA_SEEDED_DATA_DIR");
        if (string.IsNullOrEmpty(db) || string.IsNullOrEmpty(dir)) { Console.WriteLine("ATLANDI: MEDORA_SEEDED_DATABASE tanımlı değil"); return; }
        var cfg = MedoraConfig.Load(); cfg.Database = db; cfg.DataDirectory = dir;
        var s = new MedoraServices(cfg);
        var admin = s.Auth.LoadContext(s.Db.Scalar<int>("SELECT Id FROM dbo.Users WHERE IsSuperAdmin=1"), Guid.Empty, "Test", "m", "127.0.0.1");
        admin.MustChangePassword = false;
        var missing = new SortedSet<string>();
        var failures = new List<string>();
        var cells = 0;
        foreach (var v in WorkspaceCatalog.All.Where(v => v.Load != null))
        {
            try
            {
                var t = v.Load(new LoadContext { S = s, User = admin, From = DateTime.Today.AddDays(-v.DaysBack), To = DateTime.Today.AddDays(v.DaysForward), Lang = "tr" });
                // Türkçe Windows: her hücre, masaüstü listelerinin kullandığı biçimlendiriciyle istisnasız metne dönmeli
                foreach (DataRow r in t.Rows.Cast<DataRow>().Take(200))
                    foreach (DataColumn c in t.Columns) { Assert.NotNull(CellText.Format(c.ColumnName, r[c], TrCulture)); cells++; }
                foreach (DataColumn c in t.Columns)
                    if (c.ColumnName != "Id" && !v.Hidden.Contains(c.ColumnName) && !L.Has("col." + c.ColumnName)) missing.Add("col." + c.ColumnName);
                foreach (var d in v.Details)
                {
                    if (t.Rows.Count == 0) continue;
                    var dt = d.Load(new ActionContext { S = s, User = admin, Row = t.Rows[0] });
                    foreach (DataColumn c in dt.Columns)
                        if (c.ColumnName != "Id" && !d.Hidden.Contains(c.ColumnName) && !L.Has("col." + c.ColumnName)) missing.Add("col." + c.ColumnName);
                }
            }
            catch (Exception e) { failures.Add($"{v.Code}: {e.GetType().Name} {e.Message}"); }
        }
        foreach (LookupKind k in Enum.GetValues<LookupKind>())
        {
            try { var t = Lookups.Load(s, admin, k, ""); Assert.True(t.Columns.Contains("Id") && t.Columns.Contains("Text")); }
            catch (Exception e) { failures.Add($"lookup {k}: {e.Message}"); }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.True(missing.Count == 0, "Eksik sütun başlıkları:\n" + string.Join("\n", missing));
        Console.WriteLine($"tr-TR hücre biçimlendirme: {cells:N0} hücre istisnasız metne çevrildi");
        Assert.True(cells > 1000);
    }

    private static readonly System.Globalization.CultureInfo TrCulture = new("tr-TR");

    /// <summary>
    /// "Hücrenin biçimlendirilmiş değeri hatalı türde" (FormatException) hatasının kök nedeni: otomatik oluşturulan
    /// mantıksal (bool) sütunlar onay kutusu sütunu olup biçimlendirici metin döndürüyordu. Masaüstü artık tüm sütunları
    /// metin sütunu olarak kurar ve hücre metnini bu biçimlendiriciden alır; burada Türkçe kültürde beklenen metinler doğrulanır.
    /// </summary>
    [Fact]
    public void Grid_cell_text_is_string_for_every_type_under_turkish_culture()
    {
        var oldC = System.Globalization.CultureInfo.CurrentCulture; var oldU = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture = TrCulture;
            var en = new System.Globalization.CultureInfo("en-GB");
            Assert.Equal("Evet", CellText.Format("IsActive", true, TrCulture));
            Assert.Equal("Hayır", CellText.Format("WebVisible", false, TrCulture));
            Assert.Equal("Yes", CellText.Format("IsActive", true, en));
            Assert.Equal("1.234,5", CellText.Format("Amount", 1234.5m, TrCulture));
            Assert.Equal("1,234.5", CellText.Format("Amount", 1234.5m, en));
            Assert.Equal("0,25", CellText.Format("Ratio", 0.25d, TrCulture));
            Assert.Equal("01.02.1990", CellText.Format("BirthDate", new DateTime(1990, 2, 1), TrCulture));
            Assert.Matches(@"^\d{2}\.\d{2}\.\d{4} \d{2}:\d{2}$", CellText.Format("CreatedAt", DateTime.UtcNow, TrCulture));
            Assert.Equal("08:30", CellText.Format("StartTime", new TimeSpan(8, 30, 0), TrCulture));
            Assert.Equal("Arama bekliyor", CellText.Format("Status", "AwaitingCall", TrCulture));
            Assert.Equal("Fiyatlandırma ve Anlaşmalı Kurumlar", CellText.Format("Department", "Billing", TrCulture));
            Assert.Equal("Serbest metin", CellText.Format("Note", "Serbest metin", TrCulture));
            Assert.Equal("", CellText.Format("Note", DBNull.Value, TrCulture));
            Assert.Equal("", CellText.Format("Photo", new byte[] { 1, 2 }, TrCulture));
            Assert.Equal("42", CellText.Format("Count", 42, TrCulture));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = oldC; System.Globalization.CultureInfo.CurrentUICulture = oldU; }
    }
}
