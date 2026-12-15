using QuestPDF.Fluent;
using QuestPDF.Helpers;
using Dapper;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>
/// Kurulum ve güncelleme sonrası bakım adımları (tekrar çalıştırılabilir):
/// 1) şifreli dosya ve kimlik numaralarının okunabilirliği (anahtar başka klasörde kaldıysa taşınır; bulunamayanlar düzgünce işaretlenir),
/// 2) radyoloji arşivinin gerçek açık lisanslı görüntülerle yenilenmesi,
/// 3) takvim doluluğu ve boş kalan ekranlar için başlangıç verisi tamamlaması (yalnız başlangıç verili kurulumda).
/// </summary>
public static class PostInstall
{
    public static void Run(MedoraConfig cfg, Action<string> log, bool training)
    {
        log ??= _ => { };
        var rep = KeyRecovery.Ensure(cfg, log);
        if (rep.Imported.Count > 0) log($"Önceki kurulumun şifreleme anahtarı ve {rep.FilesCopied} şifreli dosya bu klasöre taşındı.");
        var crypto = KeyStore.LoadOrCreate(cfg.KeysDirectory);
        var db = new Db(cfg);
        var files = new FileStore(db, crypto);
        RepairUnreadable(db, files, crypto, log);
        // Only the explicit training database may receive seeded content. Never rewrite clinical uploads.
        if (training && db.Scalar<string>("SELECT DataMode FROM dbo.SchemaInfo WHERE Id=1") == "Training")
        {
            RefreshRadiologyArchive(db, files, log);
            TrainingAssistants.WeekendSchedules(cfg);
            ScheduleFiller.TopUp(cfg, log);
            ContentTopUp.Run(cfg, log);
            try { ContractDocuments.Fill(db, files, log); } catch (Exception e) { log("Sözleşme belgeleri: atlandı (" + e.Message + ")"); }
        }
        if (rep.Ok) KeyRecovery.Record(cfg, crypto.KeyId);
        else log("Önceki şifreleme anahtarı bulunamadı; kayıtlı anahtar kimliği değiştirilmedi.");
    }

    /// <summary>
    /// Anahtarı bu bilgisayarda bulunamayan veya dosyası silinmiş kayıtlar: kimlik ve dosya kayıtları korunur; yalnızca sorunlar günlüğe yazılır.
    /// </summary>
    public static void RepairUnreadable(Db db, FileStore files, FileCrypto crypto, Action<string> log)
    {
        var ids = db.Query<(int Id, byte[] Enc)>("SELECT Id, IdNumberEnc FROM dbo.Patients WHERE IdNumberEnc IS NOT NULL").ToList();
        var bad = ids.Where(p => FileCrypto.KeyIdOfData(p.Enc) is not { } k || !crypto.CanRead(k)).Select(p => p.Id).ToList();
        if (bad.Count > 0) log($"Anahtarı bulunamayan {bad.Count} kimlik numarası değiştirilmedi; eski anahtar gerekli.");

        var stored = db.Query<(Guid Id, string KeyId, bool IsEncrypted, string Category)>("SELECT Id, KeyId, IsEncrypted, Category FROM dbo.StoredFiles WHERE IsDeleted=0").ToList();
        var lost = stored.Where(f => !File.Exists(files.PathFor(f.Id)) || (f.IsEncrypted && f.KeyId != null && !crypto.CanRead(f.KeyId))).ToList();
        if (lost.Count > 0) log($"Bu bilgisayarda bulunamayan {lost.Count} dosya kaydı korundu ({string.Join(", ", lost.GroupBy(f => f.Category).Select(g => g.Key + " " + g.Count()))}).");
    }

    /// <summary>
    /// Eski sürümlerin ürettiği şekilsel görüntüleri (IsSimulation=1) ve dosyası kaybolan görüntüleri gerçek kütüphane görüntüleriyle değiştirir.
    /// Yalnızca başlangıç verisinde kaynağı kesin eşleşen kayıp görüntü yeniden üretilir. Raporlar değiştirilmez.
    /// </summary>
    public static void RefreshRadiologyArchive(Db db, FileStore files, Action<string> log)
    {
        if (RadiologyLibrary.Entries.Count == 0) return;
        var rows = db.Query<(int ImageId, int SeriesId, int OrderId, string AccessionNo, int PatientId, string PatientNo, string First, string Last, DateTime OrderedAt, string Modality, string BodyPart, int ProcedureId, int? UploadedBy)>(@"
SELECT i.Id, s.Id, o.Id, o.AccessionNo, p.Id, p.PatientNo, p.FirstName, p.LastName, o.OrderedAt, rp.Modality, rp.BodyPart, rp.Id, i.UploadedBy
FROM dbo.RadiologyImages i JOIN dbo.RadiologySeries s ON s.Id=i.SeriesId JOIN dbo.RadiologyOrders o ON o.Id=s.OrderId
JOIN dbo.Patients p ON p.Id=o.PatientId JOIN dbo.RadiologyProcedures rp ON rp.Id=o.ProcedureId
LEFT JOIN dbo.StoredFiles f ON f.Id=i.FileId
WHERE i.SourceNote IS NOT NULL AND i.SourceNote LIKE N'%· Lisans:%' ").ToList();
        if (rows.Count == 0) return;
        int n = 0;
        foreach (var r in rows)
        {
            try
            {
            var existing = db.One<(Guid FileId, Guid? PreviewId, string SourceNote)>("SELECT FileId, PreviewFileId, SourceNote FROM dbo.RadiologyImages WHERE Id=@ImageId", new { r.ImageId });
            try { files.Read(existing.FileId); continue; } catch (MedoraException) { }
            string Trunc(string value) => value.Length > 300 ? value[..300] : value;
            var description = db.Scalar<string>("SELECT Description FROM dbo.RadiologySeries WHERE Id=@SeriesId", new { r.SeriesId });
            var matches = RadiologyLibrary.Entries.Where(e => e.Modality == r.Modality && e.BodyPart == r.BodyPart &&
                (Trunc(e.Note) == existing.SourceNote || Trunc(e.LegacyNote) == existing.SourceNote && e.Description == description)).ToList();
            if (matches.Count != 1) { log($"Radyoloji {r.ImageId}: kaynak kesin olarak eşleştirilemedi, kayıt korundu."); continue; }
            var entry = matches[0];
            var local = AppointmentService.ToLocal(r.OrderedAt);
            var studyUid = "2.25." + new System.Numerics.BigInteger(Guid.NewGuid().ToByteArray().Concat(new byte[] { 0 }).ToArray());
            var built = RadiologyLibrary.BuildDicom(entry, r.PatientNo, $"{UsernamePolicy.Fold(r.Last).ToUpperInvariant()}^{UsernamePolicy.Fold(r.First).ToUpperInvariant()}", studyUid, studyUid + ".1", entry.Description, local.Date);
            var info = DicomTools.Inspect(built.Dicom);
            var fid = files.Save(built.Dicom, "Radiology", r.AccessionNo + ".dcm", r.UploadedBy, skipValidation: true);
            var pid = files.Save(built.Preview, "RadiologyPreview", r.AccessionNo + ".png", r.UploadedBy, skipValidation: true);
            var px = built.Px;
            var note = entry.Note.Length > 300 ? entry.Note[..300] : entry.Note;
            db.Tx((c, tx) =>
            {
                c.Execute(@"UPDATE dbo.RadiologyImages SET FileId=@fid, PreviewFileId=@pid, Format=N'DICOM', Width=@w, Height=@h, FrameCount=@frames, PixelSpacingRow=@psr, PixelSpacingCol=@psc,
WindowCenter=@wc, WindowWidth=@ww, SopInstanceUid=@sop, TransferSyntax=@ts, IsSimulation=0, SourceNote=@note WHERE Id=@ImageId",
                    new { fid, pid, w = px.Width, h = px.Height, frames = px.Frames.Count, psr = px.SpacingRow, psc = px.SpacingCol, wc = px.WindowCenter, ww = px.WindowWidth, sop = info.SopInstanceUid, ts = info.TransferSyntaxName, note, r.ImageId }, tx);
                c.Execute("UPDATE dbo.RadiologySeries SET Description=@d, Modality=@m, SeriesUid=@su WHERE Id=@SeriesId", new { d = entry.Description, m = entry.Modality, su = studyUid + ".1", r.SeriesId }, tx);
                // Original stored-file metadata is retained for recovery; reports are not rewritten.
            });
            // Preserve old encrypted bytes for recovery/audit.
            n++;
            } catch (Exception e) { log($"Radyoloji {r.ImageId}: {e.Message}"); }
        }
        log($"Radyoloji arşivi: {n} çalışma gerçek görüntülerle yenilendi (kaynaklar görüntü bilgisinde).");
    }
}

/// <summary>Başlangıç verisindeki sözleşmeler için sözleşme özet belgesi (PDF) üretir; "Sözleşme dosyası" düğmesi boş kalmaz.</summary>
public static class ContractDocuments
{
    public static int Fill(Db db, FileStore files, Action<string> log)
    {
        var rows = db.Query<(int Id, string ContractNo, string Title, string CounterParty, string ContractType, DateTime StartDate, DateTime? EndDate, decimal? Amount, string Status, string Note, string Owner, Guid? FileId)>(@"
SELECT c.Id, c.ContractNo, c.Title, c.CounterParty, c.ContractType, c.StartDate, c.EndDate, c.Amount, c.Status, c.Note, s.FirstName+N' '+s.LastName, c.FileId
FROM dbo.LegalContracts c LEFT JOIN dbo.Staff s ON s.Id=c.OwnerStaffId LEFT JOIN dbo.StoredFiles f ON f.Id=c.FileId WHERE c.FileId IS NULL OR (f.Category=N'Contract' AND f.UploadedBy IS NULL AND f.OriginalName=c.ContractNo+N'.pdf')").ToList();
        if (rows.Count == 0) return 0;
        var hospital = db.Scalar<string>("SELECT [Value] FROM dbo.Settings WHERE [Key]=N'hospital.name'") ?? "MEDORA Hastanesi";
        var types = new Dictionary<string, string> { ["Supplier"] = "Tedarik", ["Service"] = "Hizmet alımı", ["Lease"] = "Kira", ["Employment"] = "İş", ["Insurance"] = "Kurum anlaşması", ["Other"] = "Diğer" };
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        int n = 0;
        foreach (var r in rows)
        {
            if (r.FileId is Guid current) { try { files.Read(current); continue; } catch (MedoraException) { } }
            var pdf = QuestPDF.Fluent.Document.Create(doc => doc.Page(p =>
            {
                p.Size(QuestPDF.Helpers.PageSizes.A4); p.Margin(40);
                p.DefaultTextStyle(x => x.FontSize(10.5f).FontFamily(QuestPDF.Helpers.Fonts.Arial));
                p.Header().Column(h =>
                {
                    h.Item().Text(hospital).FontSize(15).Bold().FontColor("#142033");
                    h.Item().Text("Sözleşme Özeti · " + r.ContractNo).FontSize(12).FontColor("#A07C2C");
                    h.Item().PaddingVertical(6).LineHorizontal(0.8f).LineColor("#C9A24E");
                });
                p.Content().PaddingTop(10).Column(c =>
                {
                    c.Spacing(6);
                    c.Item().Text(r.Title).FontSize(14).Bold();
                    void Row(string k, string v) => c.Item().Row(x => { x.ConstantItem(150).Text(k).FontColor("#5F6B7D"); x.RelativeItem().Text(v ?? "-"); });
                    Row("Karşı taraf", r.CounterParty);
                    Row("Sözleşme türü", types.GetValueOrDefault(r.ContractType, r.ContractType));
                    Row("Başlangıç", r.StartDate.ToString("dd.MM.yyyy"));
                    Row("Bitiş", r.EndDate?.ToString("dd.MM.yyyy") ?? "Süresiz");
                    Row("Yıllık bedel", r.Amount.HasValue ? r.Amount.Value.ToString("N2", new System.Globalization.CultureInfo("tr-TR")) + " TL + KDV" : "-");
                    Row("Sözleşme sorumlusu", r.Owner);
                    if (!string.IsNullOrWhiteSpace(r.Note)) { c.Item().PaddingTop(8).Text("Not").Bold(); c.Item().Text(r.Note); }
                    c.Item().PaddingTop(16).Text("Bu belge sistemde kayıtlı sözleşme bilgilerinin özetidir; imzalı sözleşmenin yerine geçmez.");
                });
                p.Footer().AlignCenter().Text(t => { t.Span("Sözleşme kayıt özeti · "); t.CurrentPageNumber(); });
            })).GeneratePdf();
            var fid = files.Save(pdf, "Contract", r.ContractNo + ".pdf", null);
            db.Exec("UPDATE dbo.LegalContracts SET FileId=@fid WHERE Id=@Id AND (FileId=@old OR (FileId IS NULL AND @old IS NULL))", new { fid, r.Id, old = r.FileId });
            n++;
        }
        log?.Invoke($"Sözleşme arşivi: {n} sözleşme için PDF belge oluşturuldu.");
        return n;
    }
}
