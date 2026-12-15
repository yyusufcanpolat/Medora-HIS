using MEDORA.Core.Imaging;

namespace MEDORA.Data.Setup;

/// <summary>
/// Radyoloji arşivi için kurulumda üretilen görüntüler.
/// </summary>
public static class RadiologyImageGenerator
{
    /// <summary>Basit geometrik fantom (16 bit, MONOCHROME2). Modaliteye göre farklı anatomi benzeri şekiller ve gürültü.</summary>
    public static ushort[] Phantom(string modality, string bodyPart, int w, int h, int seed, int slice = 0)
    {
        var rnd = new Random(seed * 7919 + slice * 31);
        var px = new double[w * h];
        double cx = w / 2.0 + rnd.Next(-6, 7), cy = h / 2.0 + rnd.Next(-6, 7);
        void Ell(double ex, double ey, double rx, double ry, double val, bool add = false)
        {
            for (int y = Math.Max(0, (int)(ey - ry - 1)); y < Math.Min(h, (int)(ey + ry + 2)); y++)
                for (int x = Math.Max(0, (int)(ex - rx - 1)); x < Math.Min(w, (int)(ex + rx + 2)); x++)
                {
                    double nx = (x - ex) / rx, ny = (y - ey) / ry;
                    if (nx * nx + ny * ny <= 1) px[y * w + x] = add ? px[y * w + x] + val : val;
                }
        }
        double s = w / 256.0;
        double jitter() => 0.9 + rnd.NextDouble() * 0.2;
        switch (modality)
        {
            case "CT" when bodyPart == "Beyin":
                Ell(cx, cy, 100 * s * jitter(), 120 * s * jitter(), 2400);           // kemik
                Ell(cx, cy, 92 * s, 112 * s, 1060);                                  // beyin
                Ell(cx - 18 * s, cy - 5 * s, 9 * s, 26 * s, 1010); Ell(cx + 18 * s, cy - 5 * s, 9 * s, 26 * s, 1010); // ventriküller
                if (rnd.NextDouble() < 0.3) Ell(cx + rnd.Next(-40, 40) * s, cy + rnd.Next(-50, 50) * s, 8 * s, 8 * s, 1090);
                break;
            case "CT" when bodyPart == "Abdomen":
                Ell(cx, cy, 115 * s * jitter(), 85 * s * jitter(), 1040);
                Ell(cx - 40 * s, cy - 10 * s, 38 * s, 30 * s, 1060);                // karaciğer
                Ell(cx + 45 * s, cy + 5 * s, 16 * s, 22 * s, 1045); Ell(cx - 45 * s, cy + 25 * s, 14 * s, 20 * s, 1045);
                Ell(cx, cy + 45 * s, 14 * s, 12 * s, 2200);                          // vertebra
                Ell(cx + 10 * s, cy + 20 * s, 9 * s, 9 * s, 1180);                   // aorta
                break;
            case "CT":
                Ell(cx, cy, 118 * s * jitter(), 82 * s * jitter(), 1040);
                Ell(cx - 45 * s, cy - 5 * s, 38 * s * jitter(), 55 * s, 180);       // akciğerler
                Ell(cx + 45 * s, cy - 5 * s, 38 * s * jitter(), 55 * s, 180);
                Ell(cx + 8 * s, cy + 5 * s, 26 * s, 22 * s, 1050);                   // kalp
                Ell(cx, cy + 55 * s, 12 * s, 11 * s, 2200);
                if (rnd.NextDouble() < 0.35) Ell(cx - 50 * s + rnd.Next(-15, 15) * s, cy - 20 * s + rnd.Next(-20, 20) * s, 6 * s, 6 * s, 1030);
                break;
            case "MR":
                Ell(cx, cy, 98 * s * jitter(), 118 * s * jitter(), 300);
                Ell(cx, cy, 90 * s, 110 * s, 900);
                Ell(cx, cy, 70 * s, 88 * s, 650, false);
                Ell(cx - 16 * s, cy - 4 * s, 8 * s, 24 * s, 1500); Ell(cx + 16 * s, cy - 4 * s, 8 * s, 24 * s, 1500);
                break;
            case "US":
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double dx = x - w / 2.0, dy = y - 8;
                        double r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dx, dy);
                        if (r < h * 0.95 && Math.Abs(a) < 0.62) px[y * w + x] = 500 + rnd.NextDouble() * 900;
                    }
                Ell(cx + rnd.Next(-20, 20) * s, cy + 15 * s, 30 * s, 20 * s, 120);
                break;
            case "MG":
                Ell(w * 0.05, cy, 150 * s, 110 * s, 1400);
                for (int i = 0; i < 25; i++) Ell(w * (0.15 + rnd.NextDouble() * 0.4), h * (0.25 + rnd.NextDouble() * 0.5), 6 * s, 3 * s, 300, true);
                break;
            case "NM":
                Ell(cx, cy - 70 * s, 22 * s, 26 * s, 900);
                Ell(cx, cy, 18 * s, 90 * s, 1300);
                Ell(cx - 30 * s, cy + 70 * s, 12 * s, 50 * s, 1100); Ell(cx + 30 * s, cy + 70 * s, 12 * s, 50 * s, 1100);
                for (int i = 0; i < 4; i++) Ell(cx + rnd.Next(-40, 40) * s, cy + rnd.Next(-80, 80) * s, 5 * s, 5 * s, 3000, true);
                break;
            default: // CR/DX
                Ell(cx, cy, 110 * s * jitter(), 120 * s * jitter(), 1700);
                if (bodyPart == "Akciğer")
                {
                    Ell(cx - 48 * s, cy - 10 * s, 40 * s, 80 * s, 500); Ell(cx + 48 * s, cy - 10 * s, 40 * s, 80 * s, 500);
                    Ell(cx + 12 * s, cy + 25 * s, 30 * s, 34 * s, 1500);
                    for (int i = 0; i < 9; i++) Ell(cx, cy - 95 * s + i * 22 * s, 9 * s, 9 * s, 2600);
                }
                else
                {
                    Ell(cx, cy, 22 * s, 115 * s, 2600);
                    Ell(cx, cy - 60 * s, 30 * s, 22 * s, 2700);
                }
                break;
        }
        var outp = new ushort[w * h];
        for (int i = 0; i < px.Length; i++)
        {
            var v = px[i] + (rnd.NextDouble() - 0.5) * 40;
            outp[i] = (ushort)Math.Clamp(v, 0, 4095);
        }
        return outp;
    }

    /// <summary>
    /// Hacimsel sentetik fantom (BT/MR): 3B elipsoidler (gövde, organlar), z boyunca uzanan omurga silindiri ve parlak küresel
    /// odak. MPR ve MIP gösterimi içindir; kurulumda yerel olarak üretilir.
    /// </summary>
    public static List<ushort[]> VolumePhantom(string modality, int w, int h, int d, int seed)
    {
        var rnd = new Random(seed * 104729);
        bool mr = modality == "MR";
        double baseV = mr ? 700 : 1040, organ = mr ? 1100 : 1075, organ2 = mr ? 500 : 1010, bone = mr ? 300 : 2300, lesion = mr ? 1900 : 1700;
        double cx = w / 2.0, cy = h / 2.0, cz = (d - 1) / 2.0;
        double lx = cx + w * (0.12 + rnd.NextDouble() * 0.08), ly = cy - h * 0.08, lz = cz + (rnd.NextDouble() - 0.5) * d * 0.3, lr = Math.Max(3, w * 0.06);
        var outp = new List<ushort[]>(d);
        for (int z = 0; z < d; z++)
        {
            var sl = new ushort[w * h];
            double zn = (z - cz) / (d * 0.62);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double v = 0;
                    double bx = (x - cx) / (w * 0.44), by = (y - cy) / (h * 0.33);
                    if (bx * bx + by * by + zn * zn <= 1)
                    {
                        v = baseV;
                        double ox = (x - (cx - w * 0.16)) / (w * 0.13), oy = (y - (cy - h * 0.05)) / (h * 0.12), oz = (z - cz) / (d * 0.35);
                        if (ox * ox + oy * oy + oz * oz <= 1) v = organ;
                        double px2 = (x - (cx + w * 0.14)) / (w * 0.1), py2 = (y - (cy + h * 0.06)) / (h * 0.09);
                        if (px2 * px2 + py2 * py2 + oz * oz <= 1) v = organ2;
                        double sx = (x - cx) / (w * 0.05), sy = (y - (cy + h * 0.22)) / (h * 0.05);
                        if (sx * sx + sy * sy <= 1) v = bone;   // z boyunca uzanan omurga
                        double dx = x - lx, dy = y - ly, dz = (z - lz) * 2.0;
                        if (dx * dx + dy * dy + dz * dz <= lr * lr) v = lesion;
                        v += (rnd.NextDouble() - 0.5) * 30;
                    }
                    sl[y * w + x] = (ushort)Math.Clamp(v, 0, 4095);
                }
            outp.Add(sl);
        }
        return outp;
    }

    public static void BurnText(ushort[] px, int w, int h, string text, int x, int y, int scale, ushort value)
    {
        foreach (var (dx, dy) in BitmapFont.Pixels(text, scale))
        {
            int xx = x + dx, yy = y + dy;
            if (xx >= 0 && yy >= 0 && xx < w && yy < h) px[yy * w + xx] = value;
        }
    }

    public static readonly string[] Palette = { "#087F73", "#0B6E99", "#5B5FC7", "#B4561E", "#2F7D32", "#8E3B6B", "#26658C", "#7A5C1E" };

    /// <summary>Branş / birim kapak görseli: soyut sağlık simgeleri ve yumuşak geçişli arka plan (metin içermez).</summary>
    public static byte[] DepartmentCover(string key, int seed, int w = 640, int h = 360)
    {
        var rnd = new Random(seed);
        var baseC = Canvas.Hex(Palette[seed % Palette.Length]);
        var cv = new Canvas(w, h, baseC);
        cv.VerticalGradient(Lighten(baseC, 0.15), Darken(baseC, 0.25));
        for (int i = 0; i < 14; i++)
            cv.Ellipse(rnd.Next(w), rnd.Next(h), 20 + rnd.Next(90), 20 + rnd.Next(90), (255, 255, 255), 0.05 + rnd.NextDouble() * 0.08);
        // ortada artı (sağlık) işareti ve halka
        double cx = w * 0.72, cy = h * 0.5, r = h * 0.28;
        cv.Ellipse(cx, cy, r, r, (255, 255, 255), 0.18);
        cv.FillRect((int)(cx - r * 0.18), (int)(cy - r * 0.6), (int)(r * 0.36), (int)(r * 1.2), (255, 255, 255), 0.85);
        cv.FillRect((int)(cx - r * 0.6), (int)(cy - r * 0.18), (int)(r * 1.2), (int)(r * 0.36), (255, 255, 255), 0.85);
        // EKG benzeri çizgi
        double prevX = 0, prevY = h * 0.78;
        for (int x = 0; x <= w; x += 8)
        {
            double y = h * 0.78 + ((x / 8) % 12 == 6 ? -40 : (x / 8) % 12 == 7 ? 25 : 0) + Math.Sin(x * 0.03 + seed) * 3;
            cv.Line(prevX, prevY, x, y, 2.2, (255, 255, 255), 0.55);
            prevX = x; prevY = y;
        }
        return cv.ToPng();
    }

    /// <summary>Çizim tarzı (illüstrasyon) portre: gerçek kişi değildir; baş, saç, önlük ve stetoskop basit şekillerle çizilir.</summary>
    public static byte[] IllustratedPortrait(int seed, bool female, string role, int size = 320)
    {
        var rnd = new Random(seed);
        var bg = Canvas.Hex(Palette[(seed * 3) % Palette.Length]);
        var cv = new Canvas(size, size, bg);
        cv.VerticalGradient(Lighten(bg, 0.55), Lighten(bg, 0.25));
        var skins = new[] { "#F1C9A5", "#E0AC84", "#C68B62", "#F4D3B5", "#D9A27A" };
        var hairs = new[] { "#2B1B12", "#4A2E1E", "#6B4A2B", "#1E1E1E", "#8A6A48", "#A9A9A9" };
        var skin = Canvas.Hex(skins[rnd.Next(skins.Length)]);
        var hair = Canvas.Hex(hairs[rnd.Next(hairs.Length)]);
        double cx = size / 2.0, s = size / 320.0;
        (byte R, byte G, byte B) coat = role == "Nurse" ? Canvas.Hex("#5FA8D3") : ((byte)255, (byte)255, (byte)255);
        // gövde/önlük
        cv.Ellipse(cx, size + 30 * s, 125 * s, 150 * s, coat);
        cv.Ellipse(cx, size - 5 * s, 38 * s, 70 * s, Canvas.Hex(role == "Nurse" ? "#3E86B5" : "#2F6E8F"));
        // boyun ve baş
        cv.FillRect((int)(cx - 20 * s), (int)(175 * s), (int)(40 * s), (int)(50 * s), skin);
        if (female) cv.Ellipse(cx, 130 * s, 78 * s, 92 * s, hair);
        cv.Ellipse(cx, 125 * s, 60 * s, 72 * s, skin);
        // saç üst kısmı
        cv.Ellipse(cx, 78 * s, 64 * s, 36 * s, hair);
        if (!female && rnd.NextDouble() < 0.3) cv.Ellipse(cx, 168 * s, 46 * s, 22 * s, hair, 0.85); // sakal
        // gözler ve gülümseme
        cv.Ellipse(cx - 22 * s, 125 * s, 6 * s, 6 * s, (40, 40, 40));
        cv.Ellipse(cx + 22 * s, 125 * s, 6 * s, 6 * s, (40, 40, 40));
        for (int i = -14; i <= 14; i++) cv.Ellipse(cx + i * s, 157 * s + (14 - Math.Abs(i)) * 0.35 * s, 2 * s, 2 * s, (150, 70, 70));
        if (role == "Doctor")
        {
            // stetoskop
            for (int a = 20; a <= 160; a += 4)
            {
                double rad = a * Math.PI / 180;
                cv.Ellipse(cx + Math.Cos(rad) * 48 * s, 240 * s + Math.Sin(rad) * 40 * s, 3 * s, 3 * s, (60, 60, 70));
            }
            cv.Ellipse(cx + 20 * s, 282 * s, 9 * s, 9 * s, (90, 90, 100));
        }
        return cv.ToPng();
    }

    /// <summary>Duyuru/makale kapak görseli: soyut şekiller ve büyük simge (metin içermez).</summary>
    public static byte[] ArticleCover(int seed, int w = 800, int h = 450)
    {
        var rnd = new Random(seed);
        var c1 = Canvas.Hex(Palette[seed % Palette.Length]);
        var cv = new Canvas(w, h, c1);
        cv.VerticalGradient(Lighten(c1, 0.35), c1);
        for (int i = 0; i < 6; i++)
            cv.RoundRect(rnd.Next(-50, w), rnd.Next(-50, h), 120 + rnd.Next(200), 80 + rnd.Next(160), 24, (255, 255, 255), 0.08 + rnd.NextDouble() * 0.1);
        switch (seed % 4)
        {
            case 0: // kalp
                cv.Ellipse(w * 0.45, h * 0.42, 70, 70, (255, 255, 255)); cv.Ellipse(w * 0.55, h * 0.42, 70, 70, (255, 255, 255));
                for (int y = 0; y < 120; y++) cv.FillRect((int)(w * 0.5 - (120 - y) * 1.05), (int)(h * 0.45 + y), (int)((120 - y) * 2.1), 1, (255, 255, 255));
                break;
            case 1: // damla
                cv.Ellipse(w * 0.5, h * 0.58, 80, 80, (255, 255, 255), 0.9);
                for (int y = 0; y < 110; y++) cv.FillRect((int)(w * 0.5 - y * 0.7), (int)(h * 0.58 - 110 + y - 30), (int)(y * 1.4), 1, (255, 255, 255), 0.9);
                break;
            case 2: // kalkan
                cv.RoundRect((int)(w * 0.5 - 85), (int)(h * 0.2), 170, 150, 30, (255, 255, 255), 0.9);
                cv.Ellipse(w * 0.5, h * 0.2 + 150, 85, 80, (255, 255, 255), 0.9);
                break;
            default: // yaprak/elma
                cv.Ellipse(w * 0.5, h * 0.55, 95, 85, (255, 255, 255), 0.9);
                cv.Ellipse(w * 0.55, h * 0.25, 40, 18, (255, 255, 255), 0.75);
                break;
        }
        return cv.ToPng();
    }

    private static (byte, byte, byte) Lighten((byte R, byte G, byte B) c, double t) => ((byte)(c.R + (255 - c.R) * t), (byte)(c.G + (255 - c.G) * t), (byte)(c.B + (255 - c.B) * t));
    private static (byte, byte, byte) Darken((byte R, byte G, byte B) c, double t) => ((byte)(c.R * (1 - t)), (byte)(c.G * (1 - t)), (byte)(c.B * (1 - t)));
}
