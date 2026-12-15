using System.Data;
using ClosedXML.Excel;
using MEDORA.Core.Localization;
using MEDORA.Core.Text;
using MEDORA.Data.Infrastructure;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MEDORA.Data.Services;

public sealed record ReportDef(string Code, string Group, string NameTr, string NameEn, string Permission, string Sql);

/// <summary>
/// Rapor merkezi: yetkiye göre görünen hazır raporlar, tarih aralığı filtresi, gerçek .xlsx (ClosedXML) ve .pdf (QuestPDF) çıktısı.
/// Hücre değerleri formül enjeksiyonuna karşı nötralize edilir. Her dışa aktarma işlem geçmişine yazılır.
/// </summary>
public sealed class ReportService : ServiceBase
{
    static ReportService() { QuestPDF.Settings.License = LicenseType.Community; }
    public ReportService(Db db, AuditService audit) : base(db, audit) { }

    public static readonly ReportDef[] Reports =
    {
        new("appointments", "Klinik", "Randevu özeti (branş/durum)", "Appointment summary (specialty/status)", "reports.view",
            @"SELECT sp.NameTr Brans, a.Status Durum, COUNT(*) Adet FROM dbo.Appointments a JOIN dbo.Specialties sp ON sp.Id=a.SpecialtyId WHERE a.StartAt>=@from AND a.StartAt<@to GROUP BY sp.NameTr, a.Status ORDER BY sp.NameTr, a.Status"),
        new("doctorload", "Klinik", "Hekim iş yükü", "Physician workload", "reports.view",
            @"SELECT d.AcademicTitle+N' '+d.FirstName+N' '+d.LastName Hekim, sp.NameTr Brans, COUNT(DISTINCT a.Id) Randevu, COUNT(DISTINCT e.Id) ImzaliMuayene
FROM dbo.Staff d JOIN dbo.Specialties sp ON sp.Id=d.SpecialtyId LEFT JOIN dbo.Appointments a ON a.DoctorId=d.Id AND a.StartAt>=@from AND a.StartAt<@to
LEFT JOIN dbo.Examinations e ON e.DoctorId=d.Id AND e.Status=N'Signed' AND e.SignedAt>=@from AND e.SignedAt<@to WHERE d.StaffType=N'Doctor' GROUP BY d.AcademicTitle, d.FirstName, d.LastName, sp.NameTr ORDER BY Randevu DESC"),
        new("lab", "Laboratuvar", "Laboratuvar tetkik ve anormal sonuç", "Lab tests and abnormal results", "reports.view",
            @"SELECT t.Code Kod, t.NameTr Test, COUNT(r.Id) Sonuc, SUM(CASE WHEN r.Flag IN ('H','L') THEN 1 ELSE 0 END) Anormal FROM dbo.LabResults r JOIN dbo.LabTests t ON t.Id=r.LabTestId JOIN dbo.LabOrders o ON o.Id=r.LabOrderId
WHERE o.Status=N'Approved' AND o.ApprovedAt>=@from AND o.ApprovedAt<@to GROUP BY t.Code, t.NameTr ORDER BY Sonuc DESC"),
        new("radiology", "Radyoloji", "Radyoloji modalite ve rapor süresi", "Radiology modality and report time", "reports.view",
            @"SELECT rp.Modality Modalite, COUNT(*) Tetkik, SUM(CASE WHEN o.Status=N'Approved' THEN 1 ELSE 0 END) Onayli, AVG(CASE WHEN o.ApprovedAt IS NOT NULL THEN DATEDIFF(minute,o.PerformedAt,o.ApprovedAt)/60.0 END) OrtRaporSaat
FROM dbo.RadiologyOrders o JOIN dbo.RadiologyProcedures rp ON rp.Id=o.ProcedureId WHERE o.OrderedAt>=@from AND o.OrderedAt<@to GROUP BY rp.Modality ORDER BY Tetkik DESC"),
        new("occupancy", "Operasyon", "Yatak doluluk (servis bazında, anlık)", "Bed occupancy (by ward, current)", "reports.view",
            @"SELECT w.Name Servis, w.WardType Tur, COUNT(b.Id) Yatak, SUM(CASE WHEN b.Status=N'Occupied' THEN 1 ELSE 0 END) Dolu, CAST(100.0*SUM(CASE WHEN b.Status=N'Occupied' THEN 1 ELSE 0 END)/NULLIF(COUNT(b.Id),0) AS decimal(5,1)) DolulukYuzde
FROM dbo.Wards w JOIN dbo.Beds b ON b.WardId=w.Id GROUP BY w.Name, w.WardType ORDER BY DolulukYuzde DESC"),
        new("emergency", "Operasyon", "Acil servis triyaj ve bekleme", "Emergency triage and waiting", "reports.view",
            @"SELECT TriageCategory Triyaj, COUNT(*) Basvuru, AVG(DATEDIFF(minute,ArrivedAt,ISNULL(DispositionAt,SYSUTCDATETIME()))) OrtDakika, SUM(CASE WHEN Status=N'Admitted' THEN 1 ELSE 0 END) Yatis
FROM dbo.EmergencyVisits WHERE ArrivedAt>=@from AND ArrivedAt<@to GROUP BY TriageCategory"),
        new("surgery", "Operasyon", "Ameliyathane kullanımı", "Operating room utilisation", "reports.view",
            @"SELECT o.Name Salon, COUNT(s.Id) Ameliyat, SUM(CASE WHEN s.Status=N'Completed' THEN 1 ELSE 0 END) Tamamlanan, SUM(DATEDIFF(minute,s.ScheduledStart,s.ScheduledEnd))/60.0 PlanliSaat
FROM dbo.OperatingRooms o LEFT JOIN dbo.Surgeries s ON s.OperatingRoomId=o.Id AND s.ScheduledStart>=@from AND s.ScheduledStart<@to AND s.Status<>N'Cancelled' GROUP BY o.Name ORDER BY o.Name"),
        new("revenue", "Finans", "Gelir ve tahsilat (günlük)", "Revenue and collections (daily)", "finance.view",
            @"WITH billed AS (
 SELECT CAST(v.IssuedAt AT TIME ZONE 'UTC' AT TIME ZONE 'Turkey Standard Time' AS date) Gun, COUNT(*) Fatura,SUM(v.Total) Tutar,SUM(v.InstitutionShare) KurumPayi,SUM(v.PatientShare) HastaPayi
 FROM dbo.Invoices v WHERE v.Status<>N'Cancelled' AND v.IssuedAt>=@from AND v.IssuedAt<@to GROUP BY CAST(v.IssuedAt AT TIME ZONE 'UTC' AT TIME ZONE 'Turkey Standard Time' AS date)),
 collected AS (SELECT CAST(p.At AT TIME ZONE 'UTC' AT TIME ZONE 'Turkey Standard Time' AS date) Gun,SUM(p.Amount) Tahsil FROM dbo.Payments p WHERE p.At>=@from AND p.At<@to GROUP BY CAST(p.At AT TIME ZONE 'UTC' AT TIME ZONE 'Turkey Standard Time' AS date))
 SELECT COALESCE(b.Gun,c.Gun) Gun,ISNULL(b.Fatura,0) Fatura,ISNULL(b.Tutar,0) Tutar,ISNULL(b.KurumPayi,0) KurumPayi,ISNULL(b.HastaPayi,0) HastaPayi,ISNULL(c.Tahsil,0) Tahsil FROM billed b FULL OUTER JOIN collected c ON c.Gun=b.Gun ORDER BY Gun"),
        new("budget", "Finans", "Bütçe gerçekleşme", "Budget vs actual", "finance.view",
            @"SELECT o.NameTr Birim, b.FiscalYear Yil, b.Amount Butce, ISNULL((SELECT SUM(e.Amount) FROM dbo.Expenses e WHERE e.OrgUnitId=o.Id AND e.Status=N'Approved' AND YEAR(e.At)=b.FiscalYear),0) Harcama
FROM dbo.Budgets b JOIN dbo.OrgUnits o ON o.Id=b.OrgUnitId WHERE b.FiscalYear=YEAR(@from) ORDER BY o.NameTr"),
        new("suppliers", "Satın alma", "Tedarikçi bakiyeleri", "Supplier balances", "purchasing.view",
            @"SELECT s.Name Tedarikci, s.Category Kategori, b.Balance Bakiye, (SELECT COUNT(*) FROM dbo.PurchaseOrders o WHERE o.SupplierId=s.Id AND o.OrderedAt>=@from AND o.OrderedAt<@to) Siparis
FROM dbo.Suppliers s JOIN dbo.vSupplierBalances b ON b.SupplierId=s.Id ORDER BY b.Balance DESC"),
        new("criticalstock", "Stok", "Kritik stok (malzeme ve ilaç)", "Critical stock (materials and medication)", "stock.view",
            @"SELECT N'Malzeme' Tur, Code Kod, Name Ad, TotalQty Miktar, CriticalLevel Kritik FROM dbo.vMaterialStock WHERE TotalQty<=CriticalLevel
UNION ALL SELECT N'İlaç', Code, Name, UsableQty, CriticalLevel FROM dbo.vMedicationStock WHERE UsableQty<=CriticalLevel ORDER BY Tur, Ad"),
        new("tickets", "BT", "Talep ve SLA performansı", "Tickets and SLA performance", "tickets.view",
            @"SELECT o.NameTr HedefBirim, t.Category Kategori, COUNT(*) Talep, SUM(CASE WHEN t.ResolvedAt<=t.DueAt THEN 1 ELSE 0 END) SLAIcinde, SUM(CASE WHEN t.EscalationLevel>0 THEN 1 ELSE 0 END) Eskale
FROM dbo.Tickets t JOIN dbo.OrgUnits o ON o.Id=t.TargetOrgUnitId WHERE t.CreatedAt>=@from AND t.CreatedAt<@to GROUP BY o.NameTr, t.Category ORDER BY Talep DESC"),
        new("itassets", "BT", "BT envanter dağılımı", "IT asset distribution", "it.view",
            @"SELECT Category Kategori, Status Durum, COUNT(*) Adet, SUM(CASE WHEN WarrantyEnd<CAST(SYSUTCDATETIME() AS date) THEN 1 ELSE 0 END) GarantisiBiten FROM dbo.ItAssets GROUP BY Category, Status ORDER BY Category"),
        new("biomed", "Biyomedikal", "Kalibrasyon takvimi", "Calibration schedule", "biomed.view",
            @"SELECT d.AssetTag Etiket, d.Name Cihaz, o.NameTr Birim, d.RiskClass Risk, d.LastCalibration SonKalibrasyon, d.NextCalibration SonrakiKalibrasyon, d.Status Durum
FROM dbo.MedicalDevices d JOIN dbo.OrgUnits o ON o.Id=d.OrgUnitId WHERE d.NextCalibration < DATEADD(day,60,@to) ORDER BY d.NextCalibration"),
        new("hr", "İK", "Personel dağılımı ve izin", "Staff distribution and leave", "hr.view",
            @"SELECT o.NameTr Birim, s.StaffType Tur, COUNT(*) Personel, SUM(CASE WHEN lv.StaffId IS NULL THEN 0 ELSE 1 END) IzinKullanan
FROM dbo.Staff s JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId
LEFT JOIN (SELECT DISTINCT l.StaffId FROM dbo.LeaveRequests l WHERE l.Status=N'Approved' AND l.StartDate<@to AND l.EndDate>=@from) lv ON lv.StaffId=s.Id
WHERE s.Status<>N'Left' GROUP BY o.NameTr, s.StaffType ORDER BY o.NameTr"),
        new("complaints", "Kalite", "Hasta hakları başvuruları", "Patient rights cases", "complaints.view",
            @"SELECT Channel Kanal, Status Durum, COUNT(*) Adet, AVG(DATEDIFF(day,ReceivedAt,ISNULL(ResolvedAt,SYSUTCDATETIME()))) OrtGun FROM dbo.PatientComplaints WHERE ReceivedAt>=@from AND ReceivedAt<@to GROUP BY Channel, Status"),
        new("quality", "Kalite", "Kalite denetimleri ve aksiyonlar", "Quality audits and actions", "quality.view",
            @"SELECT a.Title Denetim, a.Area Alan, a.AuditDate Tarih, a.Score Puan, (SELECT COUNT(*) FROM dbo.QualityActions q WHERE q.AuditId=a.Id) Aksiyon, (SELECT COUNT(*) FROM dbo.QualityActions q WHERE q.AuditId=a.Id AND (q.Status=N'Overdue' OR (q.Status=N'Open' AND q.DueDate<CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Turkey Standard Time' AS date)))) Geciken
FROM dbo.QualityAudits a WHERE a.AuditDate>=@from AND a.AuditDate<@to ORDER BY a.AuditDate"),
        new("access", "Güvenlik", "Erişim reddi ve başarısız giriş", "Access denials and failed logins", "audit.view",
            @"SELECT CAST(At AS date) Gun, Result Sonuc, Action Islem, COUNT(*) Adet FROM dbo.AuditLog WHERE Result<>N'Success' AND At>=@from AND At<@to GROUP BY CAST(At AS date), Result, Action ORDER BY Gun DESC, Adet DESC"),
        new("users", "Güvenlik", "Kullanıcı ve rol listesi (parolasız)", "Users and roles (no passwords)", "accounts.export",
            @"SELECT u.Username KullaniciAdi, u.Email EPosta, s.FirstName+N' '+s.LastName AdSoyad, o.NameTr Birim, r.NameTr Rol, CASE WHEN u.IsActive=1 THEN N'Aktif' ELSE N'Pasif' END Durum, u.LastLoginAt SonGiris
FROM dbo.Users u JOIN dbo.Roles r ON r.Id=u.RoleId LEFT JOIN dbo.Staff s ON s.Id=u.StaffId LEFT JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId WHERE u.UserType=N'Staff' ORDER BY o.NameTr, u.Username"),
    };

    public IEnumerable<ReportDef> Available(UserContext ctx) => Reports.Where(r => ctx.Has("reports.view") && ctx.Has(r.Permission));

    public DataTable Run(UserContext ctx, string code, DateTime fromUtc, DateTime toUtc)
    {
        var r = Reports.FirstOrDefault(x => x.Code == code) ?? throw new NotFoundException();
        Require(ctx, "reports.view", "Report", code);
        Require(ctx, r.Permission, "Report", code);
        if (toUtc <= fromUtc || (toUtc - fromUtc).TotalDays > 3700) throw new ValidationException("err.validation", "Date");
        return Db.Table(r.Sql, new { from = fromUtc, to = toUtc });
    }

    /// <summary>Sütun başlıkları kullanıcının dilinde (col.* sözlüğü); sözlükte yoksa sütun adı kalır.</summary>
    public static DataTable Captions(DataTable t, string lang)
    {
        foreach (DataColumn c in t.Columns) if (L.Has("col." + c.ColumnName)) c.Caption = L.Get(lang ?? "tr", "col." + c.ColumnName);
        return t;
    }

    public byte[] ExportXlsx(UserContext ctx, string code, DateTime fromUtc, DateTime toUtc)
    {
        Require(ctx, "reports.export", "Report", code);
        var r = Reports.First(x => x.Code == code);
        var t = Captions(Run(ctx, code, fromUtc, toUtc), ctx.Language);
        var bytes = ToXlsx(t, ctx.Language == "en" ? r.NameEn : r.NameTr, $"{L.Date(fromUtc)} – {L.Date(toUtc.AddDays(-1))}");
        Audit.Write(ctx, "ExportReport", "Report", code, "Success", "xlsx rows=" + t.Rows.Count);
        return bytes;
    }

    public byte[] ExportPdf(UserContext ctx, string code, DateTime fromUtc, DateTime toUtc)
    {
        Require(ctx, "reports.export", "Report", code);
        var r = Reports.First(x => x.Code == code);
        var t = Captions(Run(ctx, code, fromUtc, toUtc), ctx.Language);
        var bytes = ToPdf(t, ctx.Language == "en" ? r.NameEn : r.NameTr, $"{L.Date(fromUtc)} – {L.Date(toUtc.AddDays(-1))}", ctx.DisplayName);
        Audit.Write(ctx, "ExportReport", "Report", code, "Success", "pdf rows=" + t.Rows.Count);
        return bytes;
    }

    public static byte[] ToXlsx(DataTable t, string title, string subtitle)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(SheetName(title));
        ws.Cell(1, 1).Value = "MEDORA — " + title;
        ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = subtitle;
        for (int c = 0; c < t.Columns.Count; c++)
        {
            var h = ws.Cell(4, c + 1); h.Value = t.Columns[c].Caption;
            h.Style.Font.Bold = true; h.Style.Fill.BackgroundColor = XLColor.FromHtml("#087F73"); h.Style.Font.FontColor = XLColor.White;
        }
        for (int r = 0; r < t.Rows.Count; r++)
            for (int c = 0; c < t.Columns.Count; c++)
            {
                var v = t.Rows[r][c]; var cell = ws.Cell(r + 5, c + 1);
                switch (v)
                {
                    case DBNull: break;
                    case int or long or short or decimal or double or float: cell.Value = Convert.ToDouble(v); break;
                    case DateTime d: cell.Value = d; cell.Style.DateFormat.Format = d.TimeOfDay == TimeSpan.Zero ? "dd.MM.yyyy" : "dd.MM.yyyy HH:mm"; break;
                    case bool b: cell.Value = b ? "Evet" : "Hayır"; break;
                    default: cell.Value = CsvSafe.Formula(Convert.ToString(v)); break;
                }
            }
        if (t.Columns.Count > 0)
        {
            var range = ws.Range(4, 1, Math.Max(4, t.Rows.Count + 4), t.Columns.Count);
            range.SetAutoFilter();
            ws.SheetView.FreezeRows(4);
            ws.Columns().AdjustToContents(4, Math.Min(t.Rows.Count + 4, 300));
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static string SheetName(string s)
    {
        var bad = new[] { ':', '\\', '/', '?', '*', '[', ']' };
        var n = new string(s.Where(ch => !bad.Contains(ch)).ToArray());
        return n.Length > 31 ? n[..31] : n.Length == 0 ? "Rapor" : n;
    }

    public static byte[] ToPdf(DataTable t, string title, string subtitle, string user)
    {
        var cols = t.Columns.Cast<DataColumn>().ToList();
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(cols.Count > 6 ? PageSizes.A4.Landscape() : PageSizes.A4);
            p.Margin(28);
            p.DefaultTextStyle(x => x.FontSize(9).FontFamily(Fonts.Arial));
            p.Header().Column(h =>
            {
                h.Item().Row(r =>
                {
                    r.RelativeItem().Text("MEDORA").FontSize(16).Bold().FontColor("#087F73");
                    r.RelativeItem().AlignRight().Text(DateTime.Now.ToString("dd.MM.yyyy HH:mm")).FontColor(Colors.Grey.Darken1);
                });
                h.Item().Text(title).FontSize(13).Bold();
                h.Item().Text(subtitle).FontColor(Colors.Grey.Darken2);
                h.Item().PaddingVertical(4).LineHorizontal(0.7f).LineColor("#087F73");
            });
            p.Content().Table(tb =>
            {
                tb.ColumnsDefinition(cd => { foreach (var _ in cols) cd.RelativeColumn(); });
                tb.Header(hh => { foreach (var c in cols) hh.Cell().Background("#E7F3F1").Padding(3).Text(c.Caption).Bold(); });
                foreach (DataRow row in t.Rows)
                    foreach (var c in cols)
                    {
                        var v = row[c];
                        var s = v switch { DBNull => "", DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("dd.MM.yyyy") : d.ToString("dd.MM.yyyy HH:mm"), decimal m => m.ToString("N2"), double db => db.ToString("N2"), _ => Convert.ToString(v) };
                        tb.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(s);
                    }
            });
            p.Footer().Row(r =>
            {
                r.RelativeItem().Text($"Oluşturan: {user}").FontSize(8).FontColor(Colors.Grey.Darken1);
                r.RelativeItem().AlignRight().Text(x => { x.Span("Sayfa ").FontSize(8); x.CurrentPageNumber().FontSize(8); x.Span(" / ").FontSize(8); x.TotalPages().FontSize(8); });
            });
        })).GeneratePdf();
    }
}
