namespace MEDORA.Core.Imaging;

/// <summary>
/// Code 128 (B alt kümesi) barkod kodlayıcı. Numune etiketlerinde yalnız numune numarası kodlanır
/// (kişisel veri yok). Çıktı modül genişlikleri dizisidir: siyah/beyaz sırayla, ilk eleman siyah çubuk.
/// </summary>
public static class Code128
{
    private static readonly string[] Patterns =
    {
        "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
        "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
        "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
        "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
        "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
        "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
        "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
        "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
        "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
        "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
        "114131","311141","411131","211412","211214","211232","2331112"
    };

    public static int[] Encode(string text)
    {
        if (string.IsNullOrEmpty(text)) throw new ArgumentException("Boş barkod");
        var codes = new List<int> { 104 }; // Start B
        foreach (var ch in text)
        {
            if (ch < 32 || ch > 126) throw new ArgumentException("Code128-B yalnız ASCII 32-126 karakterleri kodlar.");
            codes.Add(ch - 32);
        }
        int sum = codes[0];
        for (int i = 1; i < codes.Count; i++) sum += codes[i] * i;
        codes.Add(sum % 103);
        codes.Add(106); // Stop
        var widths = new List<int>();
        foreach (var c in codes) widths.AddRange(Patterns[c].Select(x => x - '0'));
        return widths.ToArray();
    }

    /// <summary>Doğrulama/test için: genişlik dizisini çözer (Code B).</summary>
    public static string Decode(int[] widths)
    {
        var symbols = new List<int>();
        int i = 0;
        while (i < widths.Length)
        {
            int take = (widths.Length - i == 7) ? 7 : 6;
            var pat = string.Concat(widths.Skip(i).Take(take));
            int idx = Array.IndexOf(Patterns, pat);
            if (idx < 0) throw new FormatException("Geçersiz desen");
            symbols.Add(idx); i += take;
        }
        if (symbols.Count < 3 || symbols[0] != 104 || symbols[^1] != 106) throw new FormatException("Start/Stop hatalı");
        int sum = symbols[0];
        for (int k = 1; k < symbols.Count - 2; k++) sum += symbols[k] * k;
        if (sum % 103 != symbols[^2]) throw new FormatException("Kontrol karakteri hatalı");
        return new string(symbols.Skip(1).Take(symbols.Count - 3).Select(s => (char)(s + 32)).ToArray());
    }
}

/// <summary>Numune etiketi: Code128 barkod + okunabilir numune no ve kısa açıklama (PNG, 300 dpi'ya yakın ölçek).</summary>
public static class BarcodeLabel
{
    public static byte[] Render(string sampleNo, string caption, int module = 3, int height = 110)
    {
        var widths = Code128.Encode(sampleNo);
        var quiet = 10 * module;
        var barW = widths.Sum() * module;
        var w = barW + 2 * quiet;
        var h = height + 70;
        var cv = new Canvas(w, h, (255, 255, 255));
        int x = quiet; var black = true;
        foreach (var m in widths)
        {
            if (black) cv.FillRect(x, 12, m * module, height, (0, 0, 0));
            x += m * module; black = !black;
        }
        cv.Text(sampleNo, quiet, height + 22, 3, (0, 0, 0));
        if (!string.IsNullOrWhiteSpace(caption)) cv.Text(caption, quiet, height + 50, 2, (60, 60, 60));
        return cv.ToPng();
    }
}
