using MEDORA.Core.Imaging;
using MEDORA.Core.Security;
using MEDORA.Core.Text;
using MEDORA.Data.Services;

namespace MEDORA.Tests;

/// <summary>Veritabanı gerektirmeyen birim testleri.</summary>
public class CoreTests
{
    [Fact]
    public void Password_hash_uses_600k_pbkdf2_and_verifies()
    {
        var h = PasswordHasher.Hash("Guclu!Parola123");
        Assert.Equal(600_000, h.Iterations);
        Assert.True(PasswordHasher.Verify("Guclu!Parola123", h.Hash, h.Salt, h.Iterations));
        Assert.False(PasswordHasher.Verify("guclu!Parola123", h.Hash, h.Salt, h.Iterations));
        var h2 = PasswordHasher.Hash("Guclu!Parola123");
        Assert.NotEqual(Convert.ToBase64String(h.Salt), Convert.ToBase64String(h2.Salt));
    }

    [Theory]
    [InlineData("kisa1!A", "pw.length")]
    [InlineData("tamamikucuk1!", "pw.upper")]
    [InlineData("Ali.Veli2026!x", "pw.username")]
    public void Password_policy_rejects_weak(string pwd, string expected)
    {
        Assert.Contains(expected, PasswordPolicy.Validate(pwd, "ali.veli", "ali.veli@medora.com.tr"));
    }

    [Theory]
    [InlineData("Şükrü Can", "Öztürk Güneş", "sukru.gunes")]
    [InlineData("İrem", "Çağlar", "irem.caglar")]
    [InlineData("Yusuf Can", "Polat", "yusuf.polat")]
    public void Username_follows_isim_soyad_ascii(string first, string last, string expected) => Assert.Equal(expected, UsernamePolicy.Suggest(first, last));

    [Fact]
    public void Username_collision_gets_numeric_suffix()
    {
        var taken = new HashSet<string> { "ali.veli", "ali.veli2" };
        Assert.Equal("ali.veli3", UsernamePolicy.MakeUnique("ali.veli", taken.Contains));
    }

    [Fact]
    public void FileCrypto_roundtrip_and_tamper_detection()
    {
        var key = new byte[32]; Random.Shared.NextBytes(key);
        var fc = new FileCrypto(key, "k1");
        var data = new byte[5000]; Random.Shared.NextBytes(data);
        var enc = fc.Encrypt(data, new byte[] { 1, 2 });
        Assert.True(FileCrypto.IsEncrypted(enc));
        Assert.Equal(data, fc.Decrypt(enc, new byte[] { 1, 2 }));
        enc[^1] ^= 0xFF;
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => fc.Decrypt(enc, new byte[] { 1, 2 }));
        var enc2 = fc.Encrypt(data, new byte[] { 1, 2 });
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => fc.Decrypt(enc2, new byte[] { 9 }));
    }

    [Fact]
    public void Code128_roundtrip()
    {
        var w = Code128.Encode("L-261208-0042");
        Assert.Equal("L-261208-0042", Code128.Decode(w));
    }

    [Fact]
    public void Png_roundtrip()
    {
        var img = new Png.Image { Width = 31, Height = 17, Channels = 3, Pixels = new byte[31 * 17 * 3] };
        Random.Shared.NextBytes(img.Pixels);
        var back = Png.Decode(Png.Encode(img));
        Assert.Equal(img.Pixels, back.Pixels);
    }

    [Fact]
    public void SafeMarkup_encodes_html_and_blocks_js_links()
    {
        var html = SafeMarkup.ToHtml("## Başlık\n<script>alert(1)</script> [tık](javascript:alert(1)) [iç](/hakkimizda) **kalın**");
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("href=\"javascript", html);
        Assert.Contains("href=\"/hakkimizda\"", html);
        Assert.Contains("<strong>kalın</strong>", html);
        Assert.Contains("<h3>", html);
    }

    [Fact]
    public void Csv_formula_injection_is_neutralized()
    {
        Assert.StartsWith("'", CsvSafe.Formula("=HYPERLINK(\"x\")"));
        Assert.Equal("normal", CsvSafe.Formula("normal"));
    }

    [Theory]
    [InlineData(5.0, 3.5, 5.5, "N")]
    [InlineData(6.0, 3.5, 5.5, "H")]
    [InlineData(3.0, 3.5, 5.5, "L")]
    public void Lab_flag(decimal v, decimal lo, decimal hi, string flag) => Assert.Equal(flag, LabService.Flag(v, lo, hi));

    [Fact]
    public void Institution_share_rounding()
    {
        Assert.Equal(66.67m, FinanceService.Share(100m, 66.666m));
        Assert.Equal(0m, FinanceService.Share(100m, 0m));
    }

    [Fact]
    public void Generated_dicom_roundtrip_has_spacing()
    {
        int w = 64, h = 48;
        var fr = new ushort[w * h];
        for (int i = 0; i < fr.Length; i++) fr[i] = (ushort)(i % 4096);
        var dcm = DicomTools.CreateFromPixels(new[] { fr, fr }, w, h, "CT", "H-00100001", "TEST^HASTA", "1.2.3", "1.2.3.4", 1, 1, "AKSIYEL", "CHEST", 0.7m, 2048, 4096, DateTime.Today);
        var info = DicomTools.Inspect(dcm);
        Assert.Equal(2, info.Frames);
        Assert.Equal(0.7m, info.PixelSpacingRow);
        Assert.Equal("H-00100001", info.PatientIdInFile);
        var img = DicomTools.RenderFrame(dcm, 1);
        Assert.Equal(w, img.Width);
        Assert.Equal(FileSniffer.Kind.Dicom, FileSniffer.Detect(dcm));
    }

    [Fact]
    public void Catalog_is_consistent()
    {
        Assert.Single(Catalog.Roles, r => r.IsSuperAdmin);
        Assert.Equal(37, Catalog.Modules.Length);
        foreach (var r in Catalog.Roles) Assert.All(r.Permissions, p => Assert.Contains(p, Catalog.AllPermissions()));
    }

    [Fact]
    public void Calibrated_distance_uses_row_and_column_spacing()
    {
        // 3-4-5 üçgeni: 30 sütun, 40 satır; 0,5 mm izotropik aralık -> 25 mm
        var d = MEDORA.Core.Imaging.Measurement.Distance(10, 10, 40, 50, 0.5, 0.5);
        Assert.True(d.Calibrated); Assert.Equal(25.0, d.Value, 6);
        // Anizotropik: satır aralığı 2 mm, sütun aralığı 1 mm; yatay 30 px = 30 mm, dikey 20 px = 40 mm -> 50 mm
        Assert.Equal(50.0, MEDORA.Core.Imaging.Measurement.Distance(0, 0, 30, 20, 2.0, 1.0).Value, 6);
        // Aralık yok veya geçersiz: mm gösterilmez
        var px = MEDORA.Core.Imaging.Measurement.Distance(0, 0, 3, 4, null, null);
        Assert.False(px.Calibrated); Assert.Equal("5 px", px.Format(System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(MEDORA.Core.Imaging.Measurement.Distance(0, 0, 3, 4, 0, 0.5).Calibrated);
        Assert.Equal("25.0 mm", d.Format(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Angle_measurement_matches_known_geometry()
    {
        Assert.Equal(90.0, MEDORA.Core.Imaging.Measurement.AngleDegrees(10, 0, 0, 0, 0, 10)!.Value, 6);
        Assert.Equal(45.0, MEDORA.Core.Imaging.Measurement.AngleDegrees(10, 0, 0, 0, 10, 10)!.Value, 6);
        Assert.Equal(180.0, MEDORA.Core.Imaging.Measurement.AngleDegrees(-5, 0, 0, 0, 5, 0)!.Value, 6);
        Assert.Equal(60.0, MEDORA.Core.Imaging.Measurement.AngleDegrees(10, 0, 0, 0, 5, Math.Sqrt(75))!.Value, 6);
        // Anizotropik aralıkta: piksel olarak 45° görünen açı, satır aralığı 2 mm iken fiziksel olarak atan(2) ≈ 63,43°
        Assert.Equal(Math.Atan(2) * 180 / Math.PI, MEDORA.Core.Imaging.Measurement.AngleDegrees(10, 0, 0, 0, 10, 10, 2.0, 1.0)!.Value, 6);
        Assert.Null(MEDORA.Core.Imaging.Measurement.AngleDegrees(0, 0, 0, 0, 5, 5));   // sıfır uzunluklu kol
    }
}
