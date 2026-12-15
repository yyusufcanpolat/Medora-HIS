namespace MEDORA.Core.Imaging;

/// <summary>
/// Harici kütüphane gerektirmeyen küçük bir çizim tuvali (RGB). Başlangıç verisindeki sentetik görseller
/// (birim kapak görselleri, çizim tarzı portreler, yerleşim şeması küçük resimleri) bununla üretilir.
/// </summary>
public sealed class Canvas
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public Canvas(int width, int height, (byte R, byte G, byte B) fill)
    {
        Width = width; Height = height; Pixels = new byte[width * height * 3];
        for (int i = 0; i < width * height; i++) { Pixels[i * 3] = fill.R; Pixels[i * 3 + 1] = fill.G; Pixels[i * 3 + 2] = fill.B; }
    }

    public static (byte R, byte G, byte B) Hex(string hex)
    {
        hex = hex.TrimStart('#');
        return (Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
    }

    public void Blend(int x, int y, (byte R, byte G, byte B) c, double alpha = 1)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height || alpha <= 0) return;
        if (alpha > 1) alpha = 1;
        int i = (y * Width + x) * 3;
        Pixels[i] = (byte)(Pixels[i] * (1 - alpha) + c.R * alpha);
        Pixels[i + 1] = (byte)(Pixels[i + 1] * (1 - alpha) + c.G * alpha);
        Pixels[i + 2] = (byte)(Pixels[i + 2] * (1 - alpha) + c.B * alpha);
    }

    public void VerticalGradient((byte R, byte G, byte B) top, (byte R, byte G, byte B) bottom)
    {
        for (int y = 0; y < Height; y++)
        {
            double t = Height <= 1 ? 0 : y / (double)(Height - 1);
            var c = ((byte)(top.R + (bottom.R - top.R) * t), (byte)(top.G + (bottom.G - top.G) * t), (byte)(top.B + (bottom.B - top.B) * t));
            for (int x = 0; x < Width; x++) Blend(x, y, c);
        }
    }

    public void FillRect(int x0, int y0, int w, int h, (byte R, byte G, byte B) c, double alpha = 1)
    {
        for (int y = Math.Max(0, y0); y < Math.Min(Height, y0 + h); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(Width, x0 + w); x++) Blend(x, y, c, alpha);
    }

    public void RoundRect(int x0, int y0, int w, int h, int r, (byte R, byte G, byte B) c, double alpha = 1)
    {
        for (int y = Math.Max(0, y0); y < Math.Min(Height, y0 + h); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(Width, x0 + w); x++)
            {
                int dx = x < x0 + r ? x0 + r - x : x >= x0 + w - r ? x - (x0 + w - r - 1) : 0;
                int dy = y < y0 + r ? y0 + r - y : y >= y0 + h - r ? y - (y0 + h - r - 1) : 0;
                if (dx * dx + dy * dy <= r * r) Blend(x, y, c, alpha);
            }
    }

    /// <summary>Kenarı yumuşatılmış elips.</summary>
    public void Ellipse(double cx, double cy, double rx, double ry, (byte R, byte G, byte B) c, double alpha = 1)
    {
        int x0 = (int)Math.Floor(cx - rx - 1), x1 = (int)Math.Ceiling(cx + rx + 1), y0 = (int)Math.Floor(cy - ry - 1), y1 = (int)Math.Ceiling(cy + ry + 1);
        for (int y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
            for (int x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++)
            {
                double nx = (x + 0.5 - cx) / rx, ny = (y + 0.5 - cy) / ry;
                double d = Math.Sqrt(nx * nx + ny * ny);
                double edge = (1 - d) * Math.Min(rx, ry);
                if (edge > 0) Blend(x, y, c, alpha * Math.Min(1, edge));
            }
    }

    public void Line(double x0, double y0, double x1, double y1, double thickness, (byte R, byte G, byte B) c, double alpha = 1)
    {
        var len = Math.Max(1, Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)));
        for (double t = 0; t <= len; t += 0.5)
            Ellipse(x0 + (x1 - x0) * t / len, y0 + (y1 - y0) * t / len, thickness / 2, thickness / 2, c, alpha);
    }

    public void Text(string text, int x, int y, int scale, (byte R, byte G, byte B) c, double alpha = 1)
    {
        foreach (var (px, py) in BitmapFont.Pixels(text, scale)) Blend(x + px, y + py, c, alpha);
    }

    public byte[] ToPng() => Png.Encode(new Png.Image { Width = Width, Height = Height, Channels = 3, Pixels = Pixels });
}

/// <summary>5x7 piksel bitmap yazı tipi (ASCII büyük harf, rakam ve birkaç işaret). Türkçe karakterler ASCII karşılığına çevrilir.</summary>
public static class BitmapFont
{
    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['A'] = new[] { " ### ", "#   #", "#   #", "#####", "#   #", "#   #", "#   #" },
        ['B'] = new[] { "#### ", "#   #", "#   #", "#### ", "#   #", "#   #", "#### " },
        ['C'] = new[] { " ### ", "#   #", "#    ", "#    ", "#    ", "#   #", " ### " },
        ['D'] = new[] { "#### ", "#   #", "#   #", "#   #", "#   #", "#   #", "#### " },
        ['E'] = new[] { "#####", "#    ", "#    ", "#### ", "#    ", "#    ", "#####" },
        ['F'] = new[] { "#####", "#    ", "#    ", "#### ", "#    ", "#    ", "#    " },
        ['G'] = new[] { " ### ", "#   #", "#    ", "# ###", "#   #", "#   #", " ####" },
        ['H'] = new[] { "#   #", "#   #", "#   #", "#####", "#   #", "#   #", "#   #" },
        ['I'] = new[] { " ### ", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", " ### " },
        ['J'] = new[] { "  ###", "   # ", "   # ", "   # ", "   # ", "#  # ", " ##  " },
        ['K'] = new[] { "#   #", "#  # ", "# #  ", "##   ", "# #  ", "#  # ", "#   #" },
        ['L'] = new[] { "#    ", "#    ", "#    ", "#    ", "#    ", "#    ", "#####" },
        ['M'] = new[] { "#   #", "## ##", "# # #", "# # #", "#   #", "#   #", "#   #" },
        ['N'] = new[] { "#   #", "##  #", "# # #", "#  ##", "#   #", "#   #", "#   #" },
        ['O'] = new[] { " ### ", "#   #", "#   #", "#   #", "#   #", "#   #", " ### " },
        ['P'] = new[] { "#### ", "#   #", "#   #", "#### ", "#    ", "#    ", "#    " },
        ['Q'] = new[] { " ### ", "#   #", "#   #", "#   #", "# # #", "#  # ", " ## #" },
        ['R'] = new[] { "#### ", "#   #", "#   #", "#### ", "# #  ", "#  # ", "#   #" },
        ['S'] = new[] { " ####", "#    ", "#    ", " ### ", "    #", "    #", "#### " },
        ['T'] = new[] { "#####", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", "  #  " },
        ['U'] = new[] { "#   #", "#   #", "#   #", "#   #", "#   #", "#   #", " ### " },
        ['V'] = new[] { "#   #", "#   #", "#   #", "#   #", "#   #", " # # ", "  #  " },
        ['W'] = new[] { "#   #", "#   #", "#   #", "# # #", "# # #", "# # #", " # # " },
        ['X'] = new[] { "#   #", "#   #", " # # ", "  #  ", " # # ", "#   #", "#   #" },
        ['Y'] = new[] { "#   #", "#   #", " # # ", "  #  ", "  #  ", "  #  ", "  #  " },
        ['Z'] = new[] { "#####", "    #", "   # ", "  #  ", " #   ", "#    ", "#####" },
        ['0'] = new[] { " ### ", "#   #", "#  ##", "# # #", "##  #", "#   #", " ### " },
        ['1'] = new[] { "  #  ", " ##  ", "  #  ", "  #  ", "  #  ", "  #  ", " ### " },
        ['2'] = new[] { " ### ", "#   #", "    #", "   # ", "  #  ", " #   ", "#####" },
        ['3'] = new[] { "#####", "   # ", "  #  ", "   # ", "    #", "#   #", " ### " },
        ['4'] = new[] { "   # ", "  ## ", " # # ", "#  # ", "#####", "   # ", "   # " },
        ['5'] = new[] { "#####", "#    ", "#### ", "    #", "    #", "#   #", " ### " },
        ['6'] = new[] { "  ## ", " #   ", "#    ", "#### ", "#   #", "#   #", " ### " },
        ['7'] = new[] { "#####", "    #", "   # ", "  #  ", " #   ", " #   ", " #   " },
        ['8'] = new[] { " ### ", "#   #", "#   #", " ### ", "#   #", "#   #", " ### " },
        ['9'] = new[] { " ### ", "#   #", "#   #", " ####", "    #", "   # ", " ##  " },
        ['-'] = new[] { "     ", "     ", "     ", "#####", "     ", "     ", "     " },
        ['.'] = new[] { "     ", "     ", "     ", "     ", "     ", " ##  ", " ##  " },
        [':'] = new[] { "     ", " ##  ", " ##  ", "     ", " ##  ", " ##  ", "     " },
        ['/'] = new[] { "    #", "    #", "   # ", "  #  ", " #   ", "#    ", "#    " },
        ['+'] = new[] { "     ", "  #  ", "  #  ", "#####", "  #  ", "  #  ", "     " },
        [' '] = new[] { "     ", "     ", "     ", "     ", "     ", "     ", "     " },
    };

    private static string Upper(string text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in text ?? "")
            sb.Append(ch switch { 'ı' or 'i' or 'İ' => 'I', 'ğ' or 'Ğ' => 'G', 'ü' or 'Ü' => 'U', 'ş' or 'Ş' => 'S', 'ö' or 'Ö' => 'O', 'ç' or 'Ç' => 'C', _ => char.ToUpperInvariant(ch) });
        return sb.ToString();
    }

    public static int Measure(string text, int scale) => string.IsNullOrEmpty(text) ? 0 : (text.Length * 6 - 1) * scale;

    public static IEnumerable<(int X, int Y)> Pixels(string text, int scale)
    {
        var s = Upper(text);
        int ox = 0;
        foreach (var ch in s)
        {
            if (!Glyphs.TryGetValue(ch, out var g)) g = Glyphs[' '];
            for (int gy = 0; gy < 7; gy++)
                for (int gx = 0; gx < 5; gx++)
                    if (g[gy][gx] == '#')
                        for (int sy = 0; sy < scale; sy++)
                            for (int sx = 0; sx < scale; sx++) yield return (ox + gx * scale + sx, gy * scale + sy);
            ox += 6 * scale;
        }
    }
}
