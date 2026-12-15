namespace MEDORA.Core.Imaging;

/// <summary>
/// JPEG Lossless (ITU-T T.81, süreç 14, Huffman kodlamalı, hiyerarşik olmayan) çözücüsü.
/// DICOM aktarım sözdizimleri 1.2.840.10008.1.2.4.57 ve 1.2.840.10008.1.2.4.70 (SV1) içindir.
/// Desteklenen: tek bileşen (gri), 2–16 bit hassasiyet, 1–7 öngörücüler, nokta dönüşümü (Pt), yeniden başlatma aralıkları (DRI/RSTn).
/// Desteklenmeyen (açık hata verir): çok bileşenli/renkli görüntü, aritmetik kodlama, kayıplı (DCT) JPEG.
/// </summary>
public static class JpegLossless
{
    public sealed class Frame
    {
        public int Width, Height, Precision;
        public ushort[] Samples = Array.Empty<ushort>();
    }

    private sealed class Huffman
    {
        // Kanonik Huffman: uzunluk başına en küçük/en büyük kod ve değer indeksleri
        public readonly int[] MinCode = new int[17], MaxCode = new int[18], ValPtr = new int[17];
        public byte[] Values = Array.Empty<byte>();

        public static Huffman Build(byte[] counts, byte[] values)
        {
            var h = new Huffman { Values = values };
            int code = 0, k = 0;
            for (int len = 1; len <= 16; len++)
            {
                h.ValPtr[len] = k;
                h.MinCode[len] = code;
                code += counts[len - 1];
                k += counts[len - 1];
                h.MaxCode[len] = counts[len - 1] > 0 ? code - 1 : -1;
                code <<= 1;
            }
            h.MaxCode[17] = int.MaxValue;
            return h;
        }
    }

    private sealed class BitReader
    {
        private readonly byte[] _d; private int _pos; private int _bits; private int _count;
        public BitReader(byte[] d, int pos) { _d = d; _pos = pos; }
        public int Position => _pos;
        public bool HitMarker { get; private set; }

        public int Bit()
        {
            if (_count == 0)
            {
                int b = 0;
                if (_pos < _d.Length && !HitMarker)
                {
                    b = _d[_pos];
                    if (b == 0xFF)
                    {
                        var next = _pos + 1 < _d.Length ? _d[_pos + 1] : 0;
                        if (next == 0x00) _pos += 2;          // doldurma baytı
                        else { HitMarker = true; b = 0; }    // işaretçi: sıfırlarla doldur
                    }
                    else _pos++;
                }
                _bits = b; _count = 8;
            }
            _count--;
            return (_bits >> _count) & 1;
        }

        public int Bits(int n) { int v = 0; for (int i = 0; i < n; i++) v = (v << 1) | Bit(); return v; }

        /// <summary>Yeniden başlatma işaretçisini (FFD0–FFD7) atlar ve bit tamponunu sıfırlar.</summary>
        public void Restart()
        {
            _count = 0; HitMarker = false;
            while (_pos + 1 < _d.Length && !(_d[_pos] == 0xFF && _d[_pos + 1] >= 0xD0 && _d[_pos + 1] <= 0xD7)) _pos++;
            if (_pos + 1 < _d.Length) _pos += 2;
        }
    }

    public static Frame Decode(byte[] data)
    {
        if (data == null || data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) throw new InvalidDataException("JPEG SOI işaretçisi yok");
        var tables = new Huffman[4];
        int pos = 2, restartInterval = 0;
        var f = new Frame();
        int compId = -1;
        while (pos + 4 <= data.Length)
        {
            if (data[pos] != 0xFF) { pos++; continue; }
            int marker = data[pos + 1];
            if (marker == 0xFF) { pos++; continue; }
            int len = (data[pos + 2] << 8) | data[pos + 3];
            int seg = pos + 4;
            switch (marker)
            {
                case 0xC3: // SOF3: kayıpsız, Huffman
                    f.Precision = data[seg];
                    f.Height = (data[seg + 1] << 8) | data[seg + 2];
                    f.Width = (data[seg + 3] << 8) | data[seg + 4];
                    if (data[seg + 5] != 1) throw new NotSupportedException("Çok bileşenli JPEG Lossless desteklenmiyor");
                    if (f.Precision is < 2 or > 16) throw new InvalidDataException("Geçersiz hassasiyet");
                    compId = data[seg + 6];
                    break;
                case 0xC0: case 0xC1: case 0xC2: case 0xC5: case 0xC6: case 0xC7:
                case 0xC9: case 0xCA: case 0xCB: case 0xCD: case 0xCE: case 0xCF:
                    throw new NotSupportedException("Yalnız kayıpsız Huffman JPEG (SOF3) desteklenir");
                case 0xC4: // DHT
                {
                    int p = seg, end = pos + 2 + len;
                    while (p < end)
                    {
                        int tc = data[p] >> 4, th = data[p] & 0x0F; p++;
                        if (tc != 0 || th > 3) throw new InvalidDataException("Geçersiz Huffman tablosu");
                        var counts = new byte[16]; Array.Copy(data, p, counts, 0, 16); p += 16;
                        int total = counts.Sum(c => c);
                        var vals = new byte[total]; Array.Copy(data, p, vals, 0, total); p += total;
                        tables[th] = Huffman.Build(counts, vals);
                    }
                    break;
                }
                case 0xDD: restartInterval = (data[seg] << 8) | data[seg + 1]; break;
                case 0xDA: // SOS
                {
                    if (f.Width == 0) throw new InvalidDataException("SOF3 bulunamadı");
                    int ns = data[seg];
                    if (ns != 1) throw new NotSupportedException("Çok bileşenli tarama desteklenmiyor");
                    int cs = data[seg + 1], td = data[seg + 2] >> 4;
                    if (cs != compId) throw new InvalidDataException("Bileşen kimliği uyuşmuyor");
                    int predictor = data[seg + 3], pt = data[seg + 5] & 0x0F;
                    if (predictor is < 1 or > 7) throw new InvalidDataException("Geçersiz öngörücü");
                    var ht = tables[td] ?? throw new InvalidDataException("Huffman tablosu eksik");
                    f.Samples = DecodeScan(data, pos + 2 + len, f, ht, predictor, pt, restartInterval);
                    return f;
                }
                case 0xD9: throw new InvalidDataException("Tarama verisi yok");
            }
            pos += 2 + len;
        }
        throw new InvalidDataException("SOS bulunamadı");
    }

    private static int DecodeDiff(BitReader br, Huffman h)
    {
        int code = br.Bit(), len = 1;
        while (code > h.MaxCode[len]) { code = (code << 1) | br.Bit(); len++; if (len > 16) throw new InvalidDataException("Bozuk Huffman kodu"); }
        int ssss = h.Values[h.ValPtr[len] + code - h.MinCode[len]];
        if (ssss == 0) return 0;
        if (ssss == 16) return 32768;
        int v = br.Bits(ssss);
        if (v < (1 << (ssss - 1))) v -= (1 << ssss) - 1;
        return v;
    }

    private static ushort[] DecodeScan(byte[] d, int start, Frame f, Huffman h, int predictor, int pt, int restartInterval)
    {
        // T.81 H.1.2.1: taramanın ve her yeniden başlatmanın ilk örneği 2^(P-Pt-1) ile öngörülür; o satırın kalanında Ra,
        // sonraki satırların ilk örneğinde Rb, diğerlerinde seçilen öngörücü kullanılır. Kayıpsız modda yeniden başlatma
        // aralığı tam satır sayısıdır.
        int w = f.Width, hgt = f.Height, mask = (1 << f.Precision) - 1;
        if (restartInterval > 0 && restartInterval % w != 0) throw new NotSupportedException("Satır katı olmayan yeniden başlatma aralığı");
        var outp = new int[w * hgt];
        var br = new BitReader(d, start);
        int initial = 1 << (f.Precision - pt - 1);
        int count = 0;
        bool firstRow = true;
        for (int y = 0; y < hgt; y++)
        {
            if (y > 0) firstRow = false;
            if (restartInterval > 0 && count > 0 && count % restartInterval == 0) { br.Restart(); firstRow = true; }
            for (int x = 0; x < w; x++)
            {
                int pred;
                if (firstRow) pred = x == 0 ? initial : outp[y * w + x - 1];
                else if (x == 0) pred = outp[(y - 1) * w];
                else
                {
                    int ra = outp[y * w + x - 1], rb = outp[(y - 1) * w + x], rc = outp[(y - 1) * w + x - 1];
                    pred = predictor switch
                    {
                        1 => ra, 2 => rb, 3 => rc,
                        4 => ra + rb - rc,
                        5 => ra + ((rb - rc) >> 1),
                        6 => rb + ((ra - rc) >> 1),
                        _ => (ra + rb) >> 1,
                    };
                }
                outp[y * w + x] = (pred + DecodeDiff(br, h)) & 0xFFFF;
                count++;
            }
        }
        var res = new ushort[outp.Length];
        for (int i = 0; i < outp.Length; i++) res[i] = (ushort)((outp[i] << pt) & mask);
        return res;
    }
}
