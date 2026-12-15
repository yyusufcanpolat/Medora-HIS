using System.Buffers.Binary;
using System.IO.Compression;

namespace MEDORA.Core.Imaging;

/// <summary>
/// Bağımlılıksız PNG kodlayıcı/çözücü (8 bit gri ve RGB/RGBA). DICOM önizlemeleri, sentetik eğitim
/// görüntüleri ve yükleme doğrulaması için kullanılır; harici görüntü kütüphanesi gerektirmez.
/// </summary>
public static class Png
{
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    public sealed class Image
    {
        public int Width, Height, Channels; // 1=gri, 3=RGB, 4=RGBA
        public byte[] Pixels;               // satır satır, kanal sırası
    }

    public static byte[] Encode(Image img)
    {
        if (img.Width <= 0 || img.Height <= 0) throw new ArgumentException("Geçersiz boyut");
        byte colorType = img.Channels switch { 1 => 0, 3 => 2, 4 => 6, _ => throw new ArgumentException("Kanal") };
        using var ms = new MemoryStream();
        ms.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), img.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), img.Height);
        ihdr[8] = 8; ihdr[9] = colorType; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        WriteChunk(ms, "IHDR", ihdr);
        int stride = img.Width * img.Channels;
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            {
                var prev = new byte[stride];
                var line = new byte[stride + 1];
                for (int y = 0; y < img.Height; y++)
                {
                    // Filtre 2 (Up) gri tonlamalı tıbbi görüntülerde iyi sıkıştırır
                    line[0] = 2;
                    int off = y * stride;
                    for (int i = 0; i < stride; i++) line[i + 1] = (byte)(img.Pixels[off + i] - prev[i]);
                    z.Write(line, 0, line.Length);
                    Buffer.BlockCopy(img.Pixels, off, prev, 0, stride);
                }
            }
            WriteChunk(ms, "IDAT", raw.ToArray());
        }
        WriteChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    public static Image Decode(byte[] data)
    {
        if (!IsPng(data)) throw new InvalidDataException("PNG imzası yok");
        int p = 8; int w = 0, h = 0, bitDepth = 0, colorType = 0, interlace = 0;
        using var idat = new MemoryStream();
        bool sawEnd = false;
        while (p + 8 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(p));
            if (len < 0 || p + 12 + len > data.Length) throw new InvalidDataException("PNG parçası bozuk");
            var type = System.Text.Encoding.ASCII.GetString(data, p + 4, 4);
            var body = data.AsSpan(p + 8, len);
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 8 + len));
            if (Crc32(data.AsSpan(p + 4, 4 + len)) != crc) throw new InvalidDataException("PNG CRC hatası");
            if (type == "IHDR")
            {
                w = BinaryPrimitives.ReadInt32BigEndian(body); h = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                bitDepth = body[8]; colorType = body[9]; interlace = body[12];
            }
            else if (type == "IDAT") idat.Write(body);
            else if (type == "IEND") { sawEnd = true; break; }
            p += 12 + len;
        }
        if (!sawEnd) throw new InvalidDataException("PNG sonu eksik");
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384) throw new InvalidDataException("PNG boyutu desteklenmiyor");
        if (bitDepth != 8 || interlace != 0) throw new InvalidDataException("Yalnız 8 bit, taramasız PNG desteklenir");
        int ch = colorType switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => throw new InvalidDataException("PNG renk tipi desteklenmiyor") };
        int stride = w * ch;
        var outPx = new byte[stride * h];
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        var line = new byte[stride + 1]; var prev = new byte[stride];
        for (int y = 0; y < h; y++)
        {
            z.ReadExactly(line);
            byte f = line[0];
            for (int i = 0; i < stride; i++)
            {
                int a = i >= ch ? outPx[y * stride + i - ch] : 0;
                int b = prev[i];
                int c = i >= ch ? prev[i - ch] : 0;
                int x = line[i + 1];
                int v = f switch
                {
                    0 => x, 1 => x + a, 2 => x + b, 3 => x + ((a + b) >> 1),
                    4 => x + Paeth(a, b, c),
                    _ => throw new InvalidDataException("PNG filtre tipi bozuk")
                };
                outPx[y * stride + i] = (byte)v;
            }
            Buffer.BlockCopy(outPx, y * stride, prev, 0, stride);
        }
        return new Image { Width = w, Height = h, Channels = ch, Pixels = outPx };
    }

    public static bool IsPng(ReadOnlySpan<byte> d) => d.Length > 8 && d[..8].SequenceEqual(Signature);

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void WriteChunk(Stream s, string type, byte[] body)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, body.Length); s.Write(len);
        var tb = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(tb); s.Write(body);
        var crcInput = new byte[4 + body.Length]; tb.CopyTo(crcInput, 0); body.CopyTo(crcInput, 4);
        BinaryPrimitives.WriteUInt32BigEndian(len, Crc32(crcInput)); s.Write(len);
    }

    private static readonly uint[] CrcTable = BuildCrc();
    private static uint[] BuildCrc()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[n] = c; }
        return t;
    }
    public static uint Crc32(ReadOnlySpan<byte> d)
    {
        uint c = 0xFFFFFFFFu;
        foreach (var b in d) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}

/// <summary>Dosya içeriğinden (uzantıdan değil) tür tespiti ve temel yapı doğrulaması.</summary>
public static class FileSniffer
{
    public enum Kind { Unknown, Png, Jpeg, Dicom, Pdf }

    public static Kind Detect(ReadOnlySpan<byte> d)
    {
        if (Png.IsPng(d)) return Kind.Png;
        if (d.Length > 4 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return Kind.Jpeg;
        if (d.Length > 132 && d[128] == (byte)'D' && d[129] == (byte)'I' && d[130] == (byte)'C' && d[131] == (byte)'M') return Kind.Dicom;
        if (d.Length > 5 && d[0] == (byte)'%' && d[1] == (byte)'P' && d[2] == (byte)'D' && d[3] == (byte)'F' && d[4] == (byte)'-') return Kind.Pdf;
        return Kind.Unknown;
    }

    public static string ContentType(Kind k) => k switch
    {
        Kind.Png => "image/png", Kind.Jpeg => "image/jpeg", Kind.Dicom => "application/dicom", Kind.Pdf => "application/pdf", _ => "application/octet-stream"
    };

    /// <summary>JPEG SOF parçasından boyutları okur; yapı bozuksa false.</summary>
    public static bool TryJpegSize(byte[] d, out int width, out int height)
    {
        width = height = 0;
        if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) return false;
        int p = 2;
        while (p + 9 < d.Length)
        {
            if (d[p] != 0xFF) return false;
            byte marker = d[p + 1];
            if (marker == 0xD9 || marker == 0xDA) return false;
            int len = (d[p + 2] << 8) | d[p + 3];
            if (len < 2 || p + 2 + len > d.Length) return false;
            if (marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            {
                height = (d[p + 5] << 8) | d[p + 6]; width = (d[p + 7] << 8) | d[p + 8];
                // Dosyanın EOI ile bittiğini de kontrol et (kesik dosya tespiti)
                bool hasEoi = d.Length >= 2 && d[^2] == 0xFF && d[^1] == 0xD9;
                return width > 0 && height > 0 && hasEoi;
            }
            p += 2 + len;
        }
        return false;
    }

    /// <summary>Güvenli dosya adı: yol bileşenleri ve tehlikeli karakterler atılır.</summary>
    public static string SafeFileName(string name, int maxLen = 120)
    {
        name = Path.GetFileName(name ?? "dosya").Replace("..", ".");
        var clean = new string(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c) && c != '/' && c != '\\' && c >= 32).ToArray()).Trim(' ', '.');
        if (clean.Length == 0) clean = "dosya";
        return clean.Length > maxLen ? clean[^maxLen..] : clean;
    }
}
