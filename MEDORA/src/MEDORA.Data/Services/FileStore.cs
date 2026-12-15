using System.Security.Cryptography;
using Dapper;
using MEDORA.Core.Imaging;
using MEDORA.Core.Security;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Services;

public sealed class StoredFileInfo
{
    public Guid Id { get; set; }
    public string Category { get; set; }
    public string OriginalName { get; set; }
    public string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public byte[] Sha256 { get; set; }
    public bool IsEncrypted { get; set; }
}

/// <summary>
/// Belge ve görüntüler web kökü dışında, tahmin edilemeyen GUID adlarıyla, AES-256-GCM ile şifreli saklanır.
/// İçerik imzası (uzantı değil) doğrulanır; boyut sınırı ve bütünlük (SHA-256) kontrolü yapılır. Dosyalar asla çalıştırılmaz.
/// </summary>
public sealed class FileStore
{
    private readonly Db _db;
    private readonly FileCrypto _crypto;
    private readonly string _root;
    public FileStore(Db db, FileCrypto crypto) { _db = db; _crypto = crypto; _root = db.Config.FilesDirectory; Directory.CreateDirectory(_root); }

    public static readonly Dictionary<string, FileSniffer.Kind[]> Allowed = new()
    {
        ["PatientDocument"] = new[] { FileSniffer.Kind.Pdf, FileSniffer.Kind.Png, FileSniffer.Kind.Jpeg },
        ["StaffDocument"] = new[] { FileSniffer.Kind.Pdf, FileSniffer.Kind.Png, FileSniffer.Kind.Jpeg },
        ["Contract"] = new[] { FileSniffer.Kind.Pdf },
        ["TicketAttachment"] = new[] { FileSniffer.Kind.Pdf, FileSniffer.Kind.Png, FileSniffer.Kind.Jpeg },
        ["Radiology"] = new[] { FileSniffer.Kind.Dicom, FileSniffer.Kind.Png, FileSniffer.Kind.Jpeg },
        ["RadiologyPreview"] = new[] { FileSniffer.Kind.Png },
        ["WebImage"] = new[] { FileSniffer.Kind.Png, FileSniffer.Kind.Jpeg },
        ["Logo"] = new[] { FileSniffer.Kind.Png, FileSniffer.Kind.Jpeg },
    };

    public int MaxUploadMb => int.TryParse(_db.Scalar<string>("SELECT [Value] FROM dbo.Settings WHERE [Key]='files.maxUploadMb'"), out var v) && v > 0 ? v : 25;

    /// <summary>İçeriği doğrular; geçersizse MedoraException. Dönüş: tespit edilen tür.</summary>
    public FileSniffer.Kind Validate(byte[] data, string category)
    {
        if (data == null || data.Length == 0) throw new MedoraException("err.file.corrupt");
        if (data.Length > MaxUploadMb * 1024L * 1024L) throw new MedoraException("err.file.size", MaxUploadMb);
        var kind = FileSniffer.Detect(data);
        if (!Allowed.TryGetValue(category, out var allowed) || !allowed.Contains(kind)) throw new MedoraException("err.file.type");
        try
        {
            switch (kind)
            {
                case FileSniffer.Kind.Png: Png.Decode(data); break;
                case FileSniffer.Kind.Jpeg: if (!FileSniffer.TryJpegSize(data, out _, out _)) throw new InvalidDataException(); break;
                case FileSniffer.Kind.Pdf:
                    var tail = System.Text.Encoding.ASCII.GetString(data, Math.Max(0, data.Length - 1024), Math.Min(1024, data.Length));
                    if (!tail.Contains("%%EOF")) throw new InvalidDataException();
                    break;
                case FileSniffer.Kind.Dicom: DicomTools.Inspect(data); break;
            }
        }
        catch (MedoraException) { throw; }
        catch { throw new MedoraException("err.file.corrupt"); }
        return kind;
    }

    public Guid Save(byte[] data, string category, string originalName, int? uploadedBy, SqlConnection c = null, SqlTransaction tx = null, bool skipValidation = false)
    {
        var kind = skipValidation ? FileSniffer.Detect(data) : Validate(data, category);
        var id = Guid.NewGuid();
        var sha = SHA256.HashData(data);
        var enc = _crypto.Encrypt(data, id.ToByteArray());
        var path = PathFor(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, enc);
        const string sql = @"INSERT dbo.StoredFiles(Id,Category,OriginalName,ContentType,SizeBytes,Sha256,IsEncrypted,KeyId,UploadedBy) VALUES(@id,@category,@name,@ct,@size,@sha,1,@kid,@uploadedBy)";
        var args = new { id, category, name = FileSniffer.SafeFileName(originalName), ct = FileSniffer.ContentType(kind), size = (long)data.Length, sha, kid = _crypto.KeyId, uploadedBy };
        try
        {
            if (c != null) c.Execute(sql, args, tx); else _db.Exec(sql, args);
        }
        catch { try { File.Delete(path); } catch { } throw; }
        return id;
    }

    public StoredFileInfo Info(Guid id) => _db.One<StoredFileInfo>("SELECT Id,Category,OriginalName,ContentType,SizeBytes,Sha256,IsEncrypted FROM dbo.StoredFiles WHERE Id=@id AND IsDeleted=0", new { id });

    /// <summary>Yetki kontrolü çağıran serviste yapılmış olmalı. Şifre çözme + bütünlük doğrulaması.</summary>
    public byte[] Read(Guid id)
    {
        var info = Info(id) ?? throw new NotFoundException();
        var path = PathFor(id);
        if (!File.Exists(path)) throw new MedoraException("err.file.missing");
        var raw = File.ReadAllBytes(path);
        byte[] plain;
        try { plain = info.IsEncrypted ? _crypto.Decrypt(raw, id.ToByteArray()) : raw; }
        catch (CryptographicException) { throw new MedoraException("err.file.key"); }
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(plain), info.Sha256)) throw new MedoraException("err.file.corrupt");
        return plain;
    }

    public string PathFor(Guid id)
    {
        var s = id.ToString("N");
        return Path.Combine(_root, s[..2], s + ".mdr");
    }
}
