using System.Data;
using System.Security.Cryptography;
using Dapper;
using MEDORA.Core.Imaging;
using MEDORA.Core.Text;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

/// <summary>
/// Kurumsal web içerik yönetimi: sayfa/duyuru/makale taslak → yayın akışı, sürüm geçmişi ve geri alma, TR/EN içerik, menü, görsel kütüphanesi,
/// web talepleri özetine kaynaklık eder. İçerik güvenli işaretleme ile saklanır; ham HTML yayınlanmaz. Çekirdek sayfa/menü silinemez.
/// Herkese açık okuma metotları (Public*) kimlik gerektirmez ve yalnız yayımlanmış içeriği döndürür.
/// </summary>
public sealed class WebCmsService : ServiceBase
{
    public WebCmsService(Db db, AuditService audit) : base(db, audit) { }

    public string ImageDirectory => Path.Combine(Db.Config.ResolvedDataDirectory, "webimages");

    // ----------- Herkese açık -----------
    public Dictionary<string, string> PublicSettings() =>
        Db.Query<(string K, string V)>("SELECT [Key], [Value] FROM dbo.Settings WHERE [Key] LIKE N'hospital.%' OR [Key] LIKE N'web.%'").ToDictionary(x => x.K, x => x.V ?? "");

    public dynamic PublicPage(string slug) => Db.One<dynamic>("SELECT p.Slug, p.Section, p.TitleTr, p.TitleEn, p.BodyTr, p.BodyEn, p.UpdatedAt, i.FileName ImageFile, i.AltTr, i.AltEn FROM dbo.WebPages p LEFT JOIN dbo.WebImages i ON i.Id=p.ImageId AND i.IsActive=1 WHERE p.Slug=@slug AND p.Status=N'Published'", new { slug });

    public DataTable PublicMenu() => Db.Table("SELECT Id, ParentId, LabelTr, LabelEn, Url, SortOrder FROM dbo.WebMenuItems WHERE IsActive=1 ORDER BY ParentId, SortOrder");

    public DataTable PublicPosts(string kind, int top = 20, int skip = 0) => Db.Table(@"SELECT p.Id, p.Kind, p.Slug, p.Category, p.TitleTr, p.TitleEn, p.SummaryTr, p.SummaryEn, p.PublishedAt, i.FileName ImageFile, i.AltTr, i.AltEn
FROM dbo.WebPosts p LEFT JOIN dbo.WebImages i ON i.Id=p.ImageId AND i.IsActive=1 WHERE p.Status=N'Published' AND (@kind IS NULL OR p.Kind=@kind) ORDER BY p.PublishedAt DESC, p.Id DESC OFFSET @skip ROWS FETCH NEXT @top ROWS ONLY", new { kind, top, skip });

    public DataTable PublicPostsPage(string kind, ListPageRequest request) => ListPaging.Read(Db, @"SELECT p.Id, p.Kind, p.Slug, p.Category, p.TitleTr, p.TitleEn, p.SummaryTr, p.SummaryEn, p.PublishedAt, i.FileName ImageFile, i.AltTr, i.AltEn
FROM dbo.WebPosts p LEFT JOIN dbo.WebImages i ON i.Id=p.ImageId AND i.IsActive=1 WHERE p.Status=N'Published' AND (@kind IS NULL OR p.Kind=@kind) ORDER BY p.PublishedAt DESC", new { kind }, request, "", "PublishedAt DESC", false);

    public dynamic PublicPost(string slug) => Db.One<dynamic>(@"SELECT p.*, i.FileName ImageFile, i.AltTr, i.AltEn FROM dbo.WebPosts p LEFT JOIN dbo.WebImages i ON i.Id=p.ImageId AND i.IsActive=1 WHERE p.Slug=@slug AND p.Status=N'Published'", new { slug });

    public DataTable PublicSpecialties(ListPageRequest pageRequest = null) => ListPaging.Read(Db, @"SELECT s.Id, s.Code, s.NameTr, s.NameEn, s.DescriptionTr, s.DescriptionEn, s.IconKey, s.ImagePath, s.ExamFee, o.Code OrgCode,
 (SELECT COUNT(*) FROM dbo.Staff d WHERE d.SpecialtyId=s.Id AND d.WebVisible=1 AND d.Status=N'Active') Doctors FROM dbo.Specialties s JOIN dbo.OrgUnits o ON o.Id=s.OrgUnitId WHERE s.WebVisible=1 AND s.IsActive=1 ORDER BY s.SortOrder, s.NameTr", null, pageRequest, "", "NameTr", false);

    public DataTable PublicDoctors(int? specialtyId = null, string search = null, ListPageRequest pageRequest = null) => ListPaging.Read(Db, @"SELECT d.Id, d.AcademicTitle, d.FirstName, d.LastName, d.PhotoPath, d.BioTr, d.BioEn, s.Id SpecialtyId, s.NameTr SpecTr, s.NameEn SpecEn, d.Gender
FROM dbo.Staff d JOIN dbo.Specialties s ON s.Id=d.SpecialtyId WHERE d.WebVisible=1 AND d.Status=N'Active' AND d.StaffType=N'Doctor'
 AND (@specialtyId IS NULL OR d.SpecialtyId=@specialtyId) AND (@s IS NULL OR d.FirstName LIKE @s OR d.LastName LIKE @s OR s.NameTr LIKE @s OR s.NameEn LIKE @s) ORDER BY s.NameTr, d.LastName",
        new { specialtyId, s = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%" }, pageRequest, "", "SpecTr, LastName, FirstName", false);

    public dynamic PublicDoctor(int id) => Db.One<dynamic>(@"SELECT d.Id, d.AcademicTitle, d.FirstName, d.LastName, d.PhotoPath, d.BioTr, d.BioEn, s.Id SpecialtyId, s.NameTr SpecTr, s.NameEn SpecEn
FROM dbo.Staff d JOIN dbo.Specialties s ON s.Id=d.SpecialtyId WHERE d.Id=@id AND d.WebVisible=1 AND d.Status=N'Active' AND d.StaffType=N'Doctor'", new { id });

    public DataTable PublicInstitutions(ListPageRequest pageRequest = null) => pageRequest == null ? Db.Table("SELECT Name, InstitutionType, DescriptionTr, DescriptionEn FROM dbo.Institutions WHERE WebVisible=1 AND IsActive=1 ORDER BY Name") : ListPaging.Read(Db, "SELECT Id, Name, InstitutionType, DescriptionTr, DescriptionEn FROM dbo.Institutions WHERE WebVisible=1 AND IsActive=1 ORDER BY Name", null, pageRequest, "", "Name", false);

    public dynamic PublicStats() => Db.One<dynamic>(@"SELECT (SELECT COUNT(*) FROM dbo.Staff WHERE StaffType=N'Doctor' AND Status=N'Active') Doctors,
 (SELECT COUNT(*) FROM dbo.Specialties WHERE IsActive=1) Specialties, (SELECT COUNT(*) FROM dbo.Beds) Beds, (SELECT COUNT(*) FROM dbo.OperatingRooms WHERE IsActive=1) OperatingRooms,
 (SELECT COUNT(*) FROM dbo.Patients WHERE IsActive=1) Patients, (SELECT COUNT(*) FROM dbo.Appointments WHERE StartAt>=DATEADD(day,-365,SYSUTCDATETIME()) AND Status<>N'Cancelled') AppointmentsYear");

    /// <summary>Site içi arama: yalnız yayımlanmış içerik, web'de görünen hekim ve branşlar.</summary>
    public DataTable PublicSearch(string q)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return new DataTable();
        var s = "%" + q.Trim()[..Math.Min(q.Trim().Length, 60)] + "%";
        return Db.Table(@"SELECT TOP 40 * FROM (
SELECT N'page' Kind, Slug Ref, TitleTr, TitleEn FROM dbo.WebPages WHERE Status=N'Published' AND (TitleTr LIKE @s OR TitleEn LIKE @s OR BodyTr LIKE @s OR BodyEn LIKE @s)
UNION ALL SELECT CASE Kind WHEN N'Article' THEN N'article' ELSE N'announcement' END, Slug, TitleTr, TitleEn FROM dbo.WebPosts WHERE Status=N'Published' AND (TitleTr LIKE @s OR TitleEn LIKE @s OR BodyTr LIKE @s OR BodyEn LIKE @s)
UNION ALL SELECT N'specialty', Code, NameTr, NameEn FROM dbo.Specialties WHERE WebVisible=1 AND IsActive=1 AND (NameTr LIKE @s OR NameEn LIKE @s OR DescriptionTr LIKE @s)
UNION ALL SELECT N'doctor', CAST(d.Id AS nvarchar(20)), ISNULL(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName, ISNULL(d.AcademicTitle+N' ',N'')+d.FirstName+N' '+d.LastName FROM dbo.Staff d
 JOIN dbo.Specialties sp ON sp.Id=d.SpecialtyId WHERE d.WebVisible=1 AND d.Status=N'Active' AND d.StaffType=N'Doctor' AND (d.FirstName+N' '+d.LastName LIKE @s OR sp.NameTr LIKE @s)) x", new { s });
    }

    public (string ContentType, byte[] Data)? PublicImage(string fileName)
    {
        var safe = FileSniffer.SafeFileName(fileName ?? "");
        if (safe != fileName) return null;
        var row = Db.One<(string FileName, byte[] Sha256)>("SELECT FileName, Sha256 FROM dbo.WebImages WHERE FileName=@fileName AND IsActive=1", new { fileName });
        if (row.FileName == null) return null;
        var path = Path.Combine(ImageDirectory, row.FileName);
        if (!File.Exists(path)) return null;
        var data = File.ReadAllBytes(path);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(data), row.Sha256)) return null;
        return (FileSniffer.ContentType(FileSniffer.Detect(data)), data);
    }

    // ----------- Yönetim -----------
    public DataTable Pages(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "web.view");
        return ListPaging.Read(Db, "SELECT p.Id, p.Slug, p.Section, p.TitleTr, p.TitleEn, p.Status, p.IsCore, p.Version, p.UpdatedAt, u.Username UpdatedByName, p.RowVer FROM dbo.WebPages p LEFT JOIN dbo.Users u ON u.Id=p.UpdatedBy ORDER BY p.Section, p.SortOrder", null, pageRequest, "", "Section, TitleTr", false);
    }

    public dynamic Page(UserContext ctx, int id)
    {
        Require(ctx, "web.view");
        return Db.One<dynamic>("SELECT * FROM dbo.WebPages WHERE Id=@id", new { id }) ?? throw new NotFoundException();
    }

    private static void ValidateContent(string titleTr, string titleEn, string bodyTr, string bodyEn)
    {
        if (string.IsNullOrWhiteSpace(titleTr) || string.IsNullOrWhiteSpace(titleEn) || titleTr.Length > 150 || titleEn.Length > 150) throw new ValidationException("err.validation", "TitleTr", "TitleEn");
        if (string.IsNullOrWhiteSpace(bodyTr) || string.IsNullOrWhiteSpace(bodyEn) || bodyTr.Length > 50000 || bodyEn.Length > 50000) throw new ValidationException("err.validation", "BodyTr", "BodyEn");
    }

    /// <summary>Sayfa kaydı: her kayıt yeni sürüm ve revizyon üretir; durum Taslak olur (yayınlı sayfa da düzenlenince yeniden onay ister).</summary>
    public int SavePage(UserContext ctx, int? id, string slug, string section, string titleTr, string titleEn, string bodyTr, string bodyEn, int? imageId, byte[] rowVer)
    {
        Require(ctx, id == null ? "web.create" : "web.edit");
        ValidateContent(titleTr, titleEn, bodyTr, bodyEn);
        if (section is not ("Corporate" or "Visitor" or "Services" or "Legal" or "Home")) throw new ValidationException("err.validation", "Section");
        slug = Slug.From(string.IsNullOrWhiteSpace(slug) ? titleTr : slug);
        try
        {
            return Db.Tx((c, tx) =>
            {
                int pid;
                if (id == null)
                    pid = c.ExecuteScalar<int>(@"INSERT dbo.WebPages(Slug,Section,TitleTr,TitleEn,BodyTr,BodyEn,ImageId,Status,UpdatedBy,SortOrder) OUTPUT INSERTED.Id
VALUES(@slug,@section,@titleTr,@titleEn,@bodyTr,@bodyEn,@imageId,N'Draft',@UserId,(SELECT ISNULL(MAX(SortOrder),0)+1 FROM dbo.WebPages))", new { slug, section, titleTr, titleEn, bodyTr, bodyEn, imageId, ctx.UserId }, tx);
                else
                {
                    var n = c.Execute(@"UPDATE dbo.WebPages SET Slug=CASE WHEN IsCore=1 THEN Slug ELSE @slug END, Section=@section, TitleTr=@titleTr, TitleEn=@titleEn, BodyTr=@bodyTr, BodyEn=@bodyEn, ImageId=@imageId,
 Status=N'Draft', Version=Version+1, UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UserId WHERE Id=@id AND (@rowVer IS NULL OR RowVer=@rowVer)", new { id, slug, section, titleTr, titleEn, bodyTr, bodyEn, imageId, ctx.UserId, rowVer }, tx);
                    if (n == 0) throw new ConcurrencyException();
                    pid = id.Value;
                }
                c.Execute("INSERT dbo.WebPageRevisions(PageId,Version,TitleTr,TitleEn,BodyTr,BodyEn,Status,SavedBy) SELECT Id,Version,TitleTr,TitleEn,BodyTr,BodyEn,Status,@UserId FROM dbo.WebPages WHERE Id=@pid", new { pid, ctx.UserId }, tx);
                Audit.Write(ctx, "SavePage", "WebPage", pid, "Success", null, c, tx);
                return pid;
            });
        }
        catch (SqlException ex) when (Db.IsUniqueViolation(ex)) { throw new MedoraException("err.duplicate"); }
    }

    public void PublishPage(UserContext ctx, int id, bool publish)
    {
        Require(ctx, "web.approve", "WebPage", id);
        var core = Db.Scalar<bool?>("SELECT IsCore FROM dbo.WebPages WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        if (!publish && core) throw new MedoraException("err.coreContent");
        Db.Exec("UPDATE dbo.WebPages SET Status=@s, UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UserId WHERE Id=@id", new { id, s = publish ? "Published" : "Withdrawn", ctx.UserId });
        Audit.Write(ctx, publish ? "PublishPage" : "WithdrawPage", "WebPage", id);
    }

    public DataTable PageRevisions(UserContext ctx, int pageId)
    {
        Require(ctx, "web.view");
        return Db.Table("SELECT r.Id, r.Version, r.TitleTr, r.Status, r.SavedAt, u.Username FROM dbo.WebPageRevisions r LEFT JOIN dbo.Users u ON u.Id=r.SavedBy WHERE r.PageId=@pageId ORDER BY r.Version DESC", new { pageId });
    }

    /// <summary>Eski sürüme dönüş: içerik yeni taslak sürüm olarak geri yüklenir (geçmiş silinmez).</summary>
    public void RestoreRevision(UserContext ctx, int revisionId)
    {
        Require(ctx, "web.edit");
        var r = Db.One<dynamic>("SELECT PageId, TitleTr, TitleEn, BodyTr, BodyEn FROM dbo.WebPageRevisions WHERE Id=@revisionId", new { revisionId }) ?? throw new NotFoundException();
        var p = Db.One<dynamic>("SELECT Slug, Section, ImageId FROM dbo.WebPages WHERE Id=@id", new { id = (int)r.PageId });
        SavePage(ctx, (int)r.PageId, (string)p.Slug, (string)p.Section, (string)r.TitleTr, (string)r.TitleEn, (string)r.BodyTr, (string)r.BodyEn, (int?)p.ImageId, null);
        Audit.Write(ctx, "RestoreRevision", "WebPage", (int)r.PageId, "Success", "rev=" + revisionId);
    }

    public string Preview(string body) => SafeMarkup.ToHtml(body);

    // Duyuru / makale
    public DataTable Posts(UserContext ctx, string kind = null, ListPageRequest pageRequest = null)
    {
        Require(ctx, "web.view");
        return ListPaging.Read(Db, "SELECT Id, Kind, Slug, Category, TitleTr, TitleEn, Status, PublishedAt, Version, UpdatedAt FROM dbo.WebPosts WHERE (@kind IS NULL OR Kind=@kind) ORDER BY UpdatedAt DESC", new { kind }, pageRequest, "", "UpdatedAt DESC", false);
    }

    public dynamic Post(UserContext ctx, int id)
    {
        Require(ctx, "web.view");
        return Db.One<dynamic>("SELECT * FROM dbo.WebPosts WHERE Id=@id", new { id }) ?? throw new NotFoundException();
    }

    public int SavePost(UserContext ctx, int? id, string kind, string category, string titleTr, string titleEn, string summaryTr, string summaryEn, string bodyTr, string bodyEn, int? imageId)
    {
        Require(ctx, id == null ? "web.create" : "web.edit");
        if (kind is not ("Announcement" or "Article")) throw new ValidationException("err.validation", "Kind");
        ValidateContent(titleTr, titleEn, bodyTr, bodyEn);
        if (string.IsNullOrWhiteSpace(summaryTr) || string.IsNullOrWhiteSpace(summaryEn) || summaryTr.Length > 400 || summaryEn.Length > 400) throw new ValidationException("err.validation", "SummaryTr", "SummaryEn");
        var slug = Slug.From(titleTr);
        if (id == null)
        {
            var baseSlug = slug; int n = 2;
            while (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.WebPosts WHERE Slug=@slug", new { slug }) > 0) slug = $"{baseSlug}-{n++}";
            id = Db.Scalar<int>(@"INSERT dbo.WebPosts(Kind,Slug,Category,TitleTr,TitleEn,SummaryTr,SummaryEn,BodyTr,BodyEn,ImageId,Status,UpdatedBy) OUTPUT INSERTED.Id
VALUES(@kind,@slug,@category,@titleTr,@titleEn,@summaryTr,@summaryEn,@bodyTr,@bodyEn,@imageId,N'Draft',@UserId)", new { kind, slug, category, titleTr, titleEn, summaryTr, summaryEn, bodyTr, bodyEn, imageId, ctx.UserId });
        }
        else if (Db.Exec(@"UPDATE dbo.WebPosts SET Kind=@kind, Category=@category, TitleTr=@titleTr, TitleEn=@titleEn, SummaryTr=@summaryTr, SummaryEn=@summaryEn, BodyTr=@bodyTr, BodyEn=@bodyEn, ImageId=@imageId,
 Status=N'Draft', Version=Version+1, UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UserId WHERE Id=@id", new { id, kind, category, titleTr, titleEn, summaryTr, summaryEn, bodyTr, bodyEn, imageId, ctx.UserId }) == 0) throw new NotFoundException();
        Audit.Write(ctx, "SavePost", "WebPost", id);
        return id.Value;
    }

    public void PublishPost(UserContext ctx, int id, bool publish)
    {
        Require(ctx, "web.approve", "WebPost", id);
        if (Db.Exec("UPDATE dbo.WebPosts SET Status=@s, PublishedAt=CASE WHEN @p=1 THEN ISNULL(PublishedAt,SYSUTCDATETIME()) ELSE PublishedAt END, UpdatedAt=SYSUTCDATETIME(), UpdatedBy=@UserId WHERE Id=@id",
            new { id, s = publish ? "Published" : "Withdrawn", p = publish ? 1 : 0, ctx.UserId }) == 0) throw new NotFoundException();
        Audit.Write(ctx, publish ? "PublishPost" : "WithdrawPost", "WebPost", id);
    }

    // Menü
    public DataTable MenuItems(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "web.view");
        return ListPaging.Read(Db, "SELECT m.Id, m.ParentId, p.LabelTr ParentTr, m.LabelTr, m.LabelEn, m.Url, m.SortOrder, m.IsActive, m.IsCore FROM dbo.WebMenuItems m LEFT JOIN dbo.WebMenuItems p ON p.Id=m.ParentId ORDER BY ISNULL(m.ParentId,m.Id), m.ParentId, m.SortOrder", null, pageRequest, "", "ParentId, SortOrder", false);
    }

    public int SaveMenuItem(UserContext ctx, int? id, int? parentId, string labelTr, string labelEn, string url, int sort, bool active)
    {
        Require(ctx, id == null ? "web.create" : "web.edit");
        if (string.IsNullOrWhiteSpace(labelTr) || string.IsNullOrWhiteSpace(labelEn) || url == null || !url.StartsWith('/') || url.StartsWith("//") || url.Length > 200 || url.Contains(':')) throw new ValidationException("err.validation", "Url");
        if (id == null)
            id = Db.Scalar<int>("INSERT dbo.WebMenuItems(ParentId,LabelTr,LabelEn,Url,SortOrder,IsActive) OUTPUT INSERTED.Id VALUES(@parentId,@labelTr,@labelEn,@url,@sort,@active)", new { parentId, labelTr, labelEn, url, sort, active });
        else
        {
            var core = Db.Scalar<bool?>("SELECT IsCore FROM dbo.WebMenuItems WHERE Id=@id", new { id }) ?? throw new NotFoundException();
            if (core && !active) throw new MedoraException("err.coreContent");
            if (parentId == id) throw new ValidationException("err.validation", "ParentId");
            Db.Exec("UPDATE dbo.WebMenuItems SET ParentId=@parentId, LabelTr=@labelTr, LabelEn=@labelEn, Url=CASE WHEN IsCore=1 THEN Url ELSE @url END, SortOrder=@sort, IsActive=@active WHERE Id=@id", new { id, parentId, labelTr, labelEn, url, sort, active });
        }
        Audit.Write(ctx, "SaveMenuItem", "WebMenu", id);
        return id.Value;
    }

    public void DeleteMenuItem(UserContext ctx, int id)
    {
        Require(ctx, "web.delete", "WebMenu", id);
        var core = Db.Scalar<bool?>("SELECT IsCore FROM dbo.WebMenuItems WHERE Id=@id", new { id }) ?? throw new NotFoundException();
        if (core || Db.Scalar<int>("SELECT COUNT(*) FROM dbo.WebMenuItems WHERE ParentId=@id", new { id }) > 0) throw new MedoraException("err.coreContent");
        Db.Exec("DELETE dbo.WebMenuItems WHERE Id=@id", new { id });
        Audit.Write(ctx, "DeleteMenuItem", "WebMenu", id);
    }

    // Görseller
    public DataTable Images(UserContext ctx, ListPageRequest pageRequest = null)
    {
        Require(ctx, "web.view");
        return ListPaging.Read(Db, "SELECT Id, FileName, Category, AltTr, AltEn, SourceNote, License, IsSynthetic, Width, Height, UploadedAt, IsActive FROM dbo.WebImages ORDER BY Category, FileName", null, pageRequest, "", "Category, FileName", false);
    }

    /// <summary>Görsel yükleme: yalnız PNG/JPEG, içerik doğrulaması, boyut sınırı; alternatif metin ve kaynak/lisans notu zorunludur.</summary>
    public int UploadImage(UserContext ctx, string fileName, byte[] data, string category, string altTr, string altEn, string sourceNote, string license, bool synthetic)
    {
        Require(ctx, "web.create");
        if (data == null || data.Length == 0 || data.Length > 8 * 1024 * 1024) throw new MedoraException("err.file.size", 8);
        if (string.IsNullOrWhiteSpace(altTr) || string.IsNullOrWhiteSpace(altEn) || string.IsNullOrWhiteSpace(sourceNote) || string.IsNullOrWhiteSpace(license)) throw new ValidationException("err.validation", "AltTr", "AltEn", "SourceNote", "License");
        if (category is not ("Hero" or "Portrait" or "Department" or "Article" or "Announcement" or "Logo" or "Campus" or "Other")) throw new ValidationException("err.validation", "Category");
        var kind = FileSniffer.Detect(data);
        int w, h;
        try
        {
            if (kind == FileSniffer.Kind.Png) { var img = Png.Decode(data); w = img.Width; h = img.Height; }
            else if (kind == FileSniffer.Kind.Jpeg) { if (!FileSniffer.TryJpegSize(data, out w, out h)) throw new InvalidDataException(); }
            else throw new MedoraException("err.file.type");
        }
        catch (MedoraException) { throw; }
        catch { throw new MedoraException("err.file.corrupt"); }
        var ext = kind == FileSniffer.Kind.Png ? ".png" : ".jpg";
        var stem = Slug.From(Path.GetFileNameWithoutExtension(fileName ?? "gorsel"));
        if (string.IsNullOrEmpty(stem)) stem = "gorsel";
        var name = stem + ext; int n = 2;
        while (Db.Scalar<int>("SELECT COUNT(*) FROM dbo.WebImages WHERE FileName=@name", new { name }) > 0) name = $"{stem}-{n++}{ext}";
        Directory.CreateDirectory(ImageDirectory);
        File.WriteAllBytes(Path.Combine(ImageDirectory, name), data);
        var id = Db.Scalar<int>(@"INSERT dbo.WebImages(FileName,Category,AltTr,AltEn,SourceNote,License,IsSynthetic,Width,Height,Sha256,UploadedBy) OUTPUT INSERTED.Id
VALUES(@name,@category,@altTr,@altEn,@sourceNote,@license,@synthetic,@w,@h,@sha,@UserId)", new { name, category, altTr, altEn, sourceNote, license, synthetic, w, h, sha = SHA256.HashData(data), ctx.UserId });
        Audit.Write(ctx, "UploadWebImage", "WebImage", id);
        return id;
    }

    public dynamic Summary(UserContext ctx)
    {
        Require(ctx, "web.view");
        return Db.One<dynamic>(@"SELECT (SELECT COUNT(*) FROM dbo.WebPages WHERE Status=N'Published') PublishedPages, (SELECT COUNT(*) FROM dbo.WebPages WHERE Status=N'Draft') DraftPages,
 (SELECT COUNT(*) FROM dbo.WebPosts WHERE Status=N'Published' AND Kind=N'Announcement') Announcements, (SELECT COUNT(*) FROM dbo.WebPosts WHERE Status=N'Published' AND Kind=N'Article') Articles,
 (SELECT COUNT(*) FROM dbo.WebPosts WHERE Status=N'Draft') DraftPosts, (SELECT COUNT(*) FROM dbo.ContactMessages WHERE Status=N'New') NewMessages,
 (SELECT COUNT(*) FROM dbo.AppointmentRequests WHERE Status=N'AwaitingCall') PendingRequests, (SELECT COUNT(*) FROM dbo.WebChats WHERE Status<>N'Closed') OpenChats, (SELECT MAX(UpdatedAt) FROM dbo.WebPages) LastUpdate");
    }
}
