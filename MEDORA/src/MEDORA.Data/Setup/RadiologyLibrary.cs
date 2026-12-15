using System.IO.Compression;
using System.Text.Json;
using MEDORA.Core.Imaging;
using MEDORA.Data.Services;

namespace MEDORA.Data.Setup;

/// <summary>
/// Radyoloji arşivinde kullanılan gerçek, açık lisanslı tıbbi görüntüler (akciğer grafileri, toraks/abdomen BT, beyin MR).
/// Kaynak ve lisans bilgisi her görüntünün SourceNote alanına ve Docs/Gorsel_Kaynaklari.md dosyasına yazılır.
/// Görüntüler uygulama içine gömülüdür; internet bağlantısı gerekmez.
/// </summary>
public static class RadiologyLibrary
{
    public sealed class Entry
    {
        public string File { get; set; }
        public string Kind { get; set; }
        public string Modality { get; set; }
        public string BodyPart { get; set; }
        public string Description { get; set; }
        public string Finding { get; set; }
        public string Source { get; set; }
        public string License { get; set; }
        public string Url { get; set; }
        public string LegacyNote => $"{Source} · Lisans: {License}";
        public string Note => $"{File} · {LegacyNote}";
    }

    public sealed class Pixels
    {
        public List<ushort[]> Frames { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public decimal SpacingRow { get; init; }
        public decimal SpacingCol { get; init; }
        public decimal? SliceSpacing { get; init; }
        public decimal WindowCenter { get; init; }
        public decimal WindowWidth { get; init; }
    }

    private static List<Entry> _entries;
    public static IReadOnlyList<Entry> Entries => _entries ??= Load();

    private static List<Entry> Load()
    {
        using var s = typeof(RadiologyLibrary).Assembly.GetManifestResourceStream("MEDORA.Radiology.manifest.json");
        if (s == null) return new List<Entry>();
        return JsonSerializer.Deserialize<List<Entry>>(s) ?? new List<Entry>();
    }

    /// <summary>Bu modalite/bölge için arşivde gerçek görüntü var mı?</summary>
    public static bool Has(string modality, string bodyPart) => Candidates(modality, bodyPart).Count > 0;

    private static List<Entry> Candidates(string modality, string bodyPart)
    {
        var exact = Entries.Where(e => e.Modality == modality && e.BodyPart == bodyPart).ToList();
        return exact;
    }

    public static Entry Pick(string modality, string bodyPart, int seed)
    {
        var c = Candidates(modality, bodyPart);
        return c.Count == 0 ? null : c[Math.Abs(seed) % c.Count];
    }

    public static Pixels Read(Entry e)
    {
        using var s = typeof(RadiologyLibrary).Assembly.GetManifestResourceStream("MEDORA.Radiology." + e.File)
            ?? throw new FileNotFoundException(e.File);
        if (e.Kind == "Projection")
        {
            using var ms = new MemoryStream(); s.CopyTo(ms);
            var img = Png.Decode(ms.ToArray());
            var px = new ushort[img.Width * img.Height];
            for (int i = 0; i < px.Length; i++) px[i] = (ushort)(img.Pixels[i * img.Channels] * 16);
            return new Pixels { Frames = new List<ushort[]> { px }, Width = img.Width, Height = img.Height, SpacingRow = 0.4m, SpacingCol = 0.4m, WindowCenter = 2048, WindowWidth = 4096 };
        }
        using var gz = new GZipStream(s, CompressionMode.Decompress);
        using var buf = new MemoryStream(); gz.CopyTo(buf);
        var d = buf.ToArray();
        if (d.Length < 36 || d[0] != 'M' || d[1] != 'R' || d[2] != 'V' || d[3] != '1') throw new InvalidDataException(e.File);
        int w = BitConverter.ToInt32(d, 4), h = BitConverter.ToInt32(d, 8), n = BitConverter.ToInt32(d, 12);
        float sr = BitConverter.ToSingle(d, 16), sc = BitConverter.ToSingle(d, 20), ss = BitConverter.ToSingle(d, 24), wc = BitConverter.ToSingle(d, 28), ww = BitConverter.ToSingle(d, 32);
        var frames = new List<ushort[]>(n);
        int p = 36;
        for (int f = 0; f < n; f++)
        {
            var fr = new ushort[w * h];
            Buffer.BlockCopy(d, p, fr, 0, w * h * 2); p += w * h * 2;
            frames.Add(fr);
        }
        return new Pixels { Frames = frames, Width = w, Height = h, SpacingRow = Math.Round((decimal)sr, 3), SpacingCol = Math.Round((decimal)sc, 3), SliceSpacing = Math.Round((decimal)ss, 3), WindowCenter = (decimal)wc, WindowWidth = (decimal)ww };
    }

    /// <summary>Kütüphane görüntüsünden hastaya ait DICOM dosyası ve küçük önizleme üretir.</summary>
    public static (byte[] Dicom, byte[] Preview, Pixels Px) BuildDicom(Entry e, string patientNo, string patientName, string studyUid, string seriesUid, string seriesDescription, DateTime studyDate)
    {
        var px = Read(e);
        var dcm = DicomTools.CreateFromPixels(px.Frames, px.Width, px.Height, e.Modality, patientNo, patientName, studyUid, seriesUid, 1, 1,
            seriesDescription, e.BodyPart, px.SpacingRow, px.WindowCenter, px.WindowWidth, studyDate, px.SliceSpacing);
        var preview = Png.Encode(DicomTools.RenderFrame(dcm, px.Frames.Count / 2));
        return (dcm, preview, px);
    }
}

/// <summary>Kütüphane görüntüsünün içeriğiyle uyumlu rapor metinleri (bulgu / sonuç).</summary>
public static class RadiologyFindings
{
    public static (string F, string I) For(RadiologyLibrary.Entry e, Random r)
    {
        (string, string)[] opts = (e.Modality, e.BodyPart, e.Finding ?? "") switch
        {
            ("CR", _, "No Finding") => new[] { ("Akciğer parankim alanları havalı, her iki hemitoraksta aktif infiltrasyon izlenmedi. Kostofrenik sinüsler açık. Kardiyotorasik oran normal sınırlarda. Kemik yapılar olağan.", "Aktif akciğer patolojisi saptanmadı.") },
            ("CR", _, var f) when f.Contains("Pneumocystis") => new[] { ("Her iki akciğerde perihiler yerleşimli, simetrik buzlu cam dansiteleri ve retiküler görünüm izlenmiştir. Plevral efüzyon izlenmedi.", "Atipik pnömoni ile uyumlu bilateral interstisyel tutulum; klinik ve laboratuvar korelasyonu önerilir.") },
            ("CR", _, var f) when f.Contains("COVID") => new[]
            {
                ("Her iki akciğer alt zonlarda periferik yerleşimli, yamalı buzlu cam opasiteleri izlenmiştir. Kostofrenik sinüsler açık.", "Viral pnömoni ile uyumlu bilateral periferik opasiteler. Klinik korelasyon ve kontrol grafisi önerilir."),
                ("Sağ akciğer orta-alt zonda ve sol alt zonda konsolidasyon alanları dikkati çekmektedir. Kalp boyutu normal.", "Bilateral pnömonik infiltrasyon. Tedavi sonrası kontrol önerilir."),
            },
            ("CR", _, _) => new[] { ("Her iki akciğerde yaygın, birleşme eğiliminde alveolar opasiteler izlenmiştir. Kalp gölgesi sınırları silinmiştir.", "Yaygın bilateral alveolar tutulum; klinik ile birlikte değerlendirilmesi önerilir.") },
            ("CT", "Toraks", _) => new[] { ("Kontrastlı kesitlerde mediastinal vasküler yapılar olağan kalibrededir. Her iki akciğer parankiminde kitle veya konsolidasyon izlenmedi. Plevral ve perikardiyal efüzyon yoktur.", "Toraks BT incelemesinde akut patoloji saptanmadı.") },
            ("CT", "Abdomen", _) => new[] { ("Karaciğer boyutu ve parankim dansitesi normaldir. Safra kesesi, pankreas, dalak ve her iki böbrek olağan görünümdedir. Serbest sıvı izlenmedi.", "Üst abdomen BT incelemesi olağan.") },
            ("MR", "Beyin", _) => new[] { ("Supra ve infratentoryal beyin parankiminde patolojik sinyal değişikliği izlenmedi. Ventriküler sistem ve sulkuslar yaşla uyumludur. Orta hat yapıları normal konumdadır.", "Beyin MR incelemesi olağan sınırlarda.") },
            _ => new[] { ("İnceleme alanında belirgin patoloji izlenmedi.", "Olağan inceleme.") },
        };
        return opts[r.Next(opts.Length)];
    }
}
