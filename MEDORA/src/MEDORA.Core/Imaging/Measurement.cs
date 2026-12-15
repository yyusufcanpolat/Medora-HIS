namespace MEDORA.Core.Imaging;

/// <summary>
/// Görüntü üzerinde ölçüm hesapları. Koordinatlar görüntü pikseli cinsindendir (x = sütun, y = satır).
/// DICOM PixelSpacing (0028,0030) = [satırlar arası aralık (dikey, mm), sütunlar arası aralık (yatay, mm)].
/// Aralık bilinmiyorsa sonuç piksel cinsinden verilir; mm yazılmaz. Tanısal doğruluk iddiası yoktur.
/// </summary>
public static class Measurement
{
    public readonly record struct Result(double Value, bool Calibrated)
    {
        public string Format(System.Globalization.CultureInfo c = null) => Calibrated ? Value.ToString("0.0", c) + " mm" : Value.ToString("0", c) + " px";
    }

    public static bool IsValidSpacing(double? rowSpacing, double? colSpacing) =>
        rowSpacing is > 0 and < 100 && colSpacing is > 0 and < 100;

    /// <summary>İki nokta arası uzaklık. Aralık geçerliyse mm (anizotropik aralık dikkate alınır), değilse piksel.</summary>
    public static Result Distance(double x1, double y1, double x2, double y2, double? rowSpacing, double? colSpacing)
    {
        var dx = x2 - x1; var dy = y2 - y1;
        if (IsValidSpacing(rowSpacing, colSpacing)) { dx *= colSpacing!.Value; dy *= rowSpacing!.Value; return new(Math.Sqrt(dx * dx + dy * dy), true); }
        return new(Math.Sqrt(dx * dx + dy * dy), false);
    }

    /// <summary>
    /// (ax,ay) – tepe (vx,vy) – (cx,cy) arasındaki açı, derece (0–180). Anizotropik aralıkta açı fiziksel koordinatlarda hesaplanır.
    /// Kollardan biri sıfır uzunluktaysa null döner.
    /// </summary>
    public static double? AngleDegrees(double ax, double ay, double vx, double vy, double cx, double cy, double? rowSpacing = null, double? colSpacing = null)
    {
        double sx = 1, sy = 1;
        if (IsValidSpacing(rowSpacing, colSpacing)) { sx = colSpacing!.Value; sy = rowSpacing!.Value; }
        var ux = (ax - vx) * sx; var uy = (ay - vy) * sy;
        var wx = (cx - vx) * sx; var wy = (cy - vy) * sy;
        var lu = Math.Sqrt(ux * ux + uy * uy); var lw = Math.Sqrt(wx * wx + wy * wy);
        if (lu < 1e-9 || lw < 1e-9) return null;
        var cos = Math.Clamp((ux * wx + uy * wy) / (lu * lw), -1.0, 1.0);
        return Math.Acos(cos) * 180.0 / Math.PI;
    }
}
