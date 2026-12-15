namespace MEDORA.Core.Imaging;

public enum MprPlane { Axial, Coronal, Sagittal }

/// <summary>
/// Hacim (x = sütun, y = satır, z = kesit) ve çok düzlemli yeniden yapılandırma (MPR) ile maksimum yoğunluk projeksiyonu (MIP).
/// Koronal ve sagital görüntüler, kesit aralığı ile piksel aralığı farklıysa fiziksel en-boy oranını korumak için
/// z yönünde doğrusal ara değerleme ile yeniden örneklenir. Tanısal amaçlı değildir.
/// </summary>
public sealed class Volume
{
    public int Width { get; }
    public int Height { get; }
    public int Depth { get; }
    public double SpacingX { get; }
    public double SpacingY { get; }
    public double SpacingZ { get; }
    private readonly double[] _v;

    public Volume(int width, int height, int depth, double spacingX, double spacingY, double spacingZ, double[] values)
    {
        if (width < 1 || height < 1 || depth < 1) throw new ArgumentOutOfRangeException(nameof(depth));
        if (values.Length != (long)width * height * depth) throw new ArgumentException("Hacim boyutu uyuşmuyor", nameof(values));
        if (spacingX <= 0 || spacingY <= 0 || spacingZ <= 0) throw new ArgumentOutOfRangeException(nameof(spacingZ));
        Width = width; Height = height; Depth = depth; SpacingX = spacingX; SpacingY = spacingY; SpacingZ = spacingZ; _v = values;
    }

    public double At(int x, int y, int z) => _v[((long)z * Height + y) * Width + x];

    public int SliceCount(MprPlane p) => p switch { MprPlane.Axial => Depth, MprPlane.Coronal => Height, _ => Width };

    /// <summary>Kesit sayısının z yönünde fiziksel orana göre kaç satıra karşılık geldiği (koronal/sagital çıktı yüksekliği).</summary>
    public int ResampledDepth(double inPlaneSpacing) => Math.Max(1, (int)Math.Round((Depth - 1) * SpacingZ / inPlaneSpacing) + 1);

    /// <summary>
    /// Kesit görüntüsü. Eksenel: Width×Height (z = index). Koronal: Width×R (y = index, satırlar üstten alta z).
    /// Sagital: Height×R (x = index, sütunlar y, satırlar z). R = fiziksel orana göre yeniden örneklenmiş derinlik.
    /// </summary>
    public (double[] Pixels, int Width, int Height) Slice(MprPlane plane, int index)
    {
        if (index < 0 || index >= SliceCount(plane)) throw new ArgumentOutOfRangeException(nameof(index));
        switch (plane)
        {
            case MprPlane.Axial:
            {
                var o = new double[Width * Height];
                Array.Copy(_v, (long)index * Width * Height, o, 0, o.Length);
                return (o, Width, Height);
            }
            case MprPlane.Coronal:
            {
                int r = ResampledDepth(SpacingX);
                var o = new double[Width * r];
                for (int row = 0; row < r; row++)
                {
                    var (z0, z1, t) = ZAt(row, r);
                    for (int x = 0; x < Width; x++) o[row * Width + x] = At(x, index, z0) * (1 - t) + At(x, index, z1) * t;
                }
                return (o, Width, r);
            }
            default:
            {
                int r = ResampledDepth(SpacingY);
                var o = new double[Height * r];
                for (int row = 0; row < r; row++)
                {
                    var (z0, z1, t) = ZAt(row, r);
                    for (int y = 0; y < Height; y++) o[row * Height + y] = At(index, y, z0) * (1 - t) + At(index, y, z1) * t;
                }
                return (o, Height, r);
            }
        }
    }

    /// <summary>Maksimum yoğunluk projeksiyonu (3B görselleştirme): seçilen düzleme dik eksen boyunca en büyük değer.</summary>
    public (double[] Pixels, int Width, int Height) Mip(MprPlane plane)
    {
        int n = SliceCount(plane);
        var (first, w, h) = Slice(plane, 0);
        var o = (double[])first.Clone();
        for (int i = 1; i < n; i++)
        {
            var (s, _, _) = Slice(plane, i);
            for (int k = 0; k < o.Length; k++) if (s[k] > o[k]) o[k] = s[k];
        }
        return (o, w, h);
    }

    private (int Z0, int Z1, double T) ZAt(int row, int rows)
    {
        if (rows == 1 || Depth == 1) return (0, 0, 0);
        double z = row * (Depth - 1) / (double)(rows - 1);
        int z0 = (int)Math.Floor(z); int z1 = Math.Min(Depth - 1, z0 + 1);
        return (z0, z1, z - z0);
    }

    /// <summary>Pencere seviyesi/genişliği uygulayarak 8 bit gri görüntüye çevirir.</summary>
    public static Png.Image ToGray(double[] values, int width, int height, double? center, double? windowWidth, bool invert = false)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (var v in values) { if (v < min) min = v; if (v > max) max = v; }
        double c = center ?? (min + max) / 2, ww = Math.Max(1, windowWidth ?? Math.Max(1, max - min));
        double lo = c - ww / 2;
        var px = new byte[width * height];
        for (int i = 0; i < px.Length; i++)
        {
            var b = (byte)Math.Clamp((int)Math.Round((values[i] - lo) / ww * 255.0), 0, 255);
            px[i] = invert ? (byte)(255 - b) : b;
        }
        return new Png.Image { Width = width, Height = height, Channels = 1, Pixels = px };
    }
}
