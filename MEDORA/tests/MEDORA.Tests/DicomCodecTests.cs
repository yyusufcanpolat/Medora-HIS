using FellowOakDicom;
using MEDORA.Core.Imaging;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Tests;

/// <summary>
/// Sıkıştırılmış DICOM: JPEG Lossless çözücüsü, kamuya açık gerçek örnek dosya ve DCMTK ile üretilmiş referanslarla
/// piksel piksel karşılaştırılır. JPEG 2000 açık hata ile reddedilir.
/// </summary>
public class DicomCodecTests
{
    private static string F(string n) => Path.Combine(AppContext.BaseDirectory, "TestData", "dicom", n);
    private static double[] Values(string n) => DicomTools.ModalityValues(DicomFile.Open(F(n), FileReadOption.ReadAll).Dataset, 0).Values;

    [Theory]
    [InlineData("jpegll.dcm", "jpegll_raw.dcm")]   // gerçek örnek (pydicom-data), SV1
    [InlineData("nm_sv1.dcm", "jpegll_raw.dcm")]
    [InlineData("nm_p2.dcm", "jpegll_raw.dcm")]
    [InlineData("nm_p3.dcm", "jpegll_raw.dcm")]
    [InlineData("nm_p4.dcm", "jpegll_raw.dcm")]
    [InlineData("nm_p5.dcm", "jpegll_raw.dcm")]
    [InlineData("nm_p6.dcm", "jpegll_raw.dcm")]
    [InlineData("nm_p7.dcm", "jpegll_raw.dcm")]
    [InlineData("nm_pt2.dcm", "nm_pt2_raw.dcm")]   // nokta dönüşümü
    public void Jpeg_lossless_decodes_identical_to_reference(string compressed, string reference)
    {
        var info = DicomTools.Inspect(File.ReadAllBytes(F(compressed)));
        Assert.True(info.IsCompressed);
        var a = Values(compressed); var b = Values(reference);
        Assert.Equal(b.Length, a.Length);
        int diff = 0; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) diff++;
        Assert.Equal(0, diff);
        Assert.True(b.Max() > b.Min());   // boş görüntü değil
        var png = DicomTools.RenderFrame(File.ReadAllBytes(F(compressed)), 0);
        Assert.Equal(info.Columns, png.Width);
    }

    [Fact]
    public void Real_sample_has_expected_geometry_and_spacing()
    {
        var info = DicomTools.Inspect(File.ReadAllBytes(F("jpegll.dcm")));
        Assert.Equal(1024, info.Rows); Assert.Equal(256, info.Columns);
        Assert.Equal(2.26m, info.PixelSpacingRow);
        var v = Values("jpegll.dcm");
        Assert.Equal(0, v.Min()); Assert.Equal(278, v.Max());   // dosyadaki Smallest/LargestImagePixelValue ile aynı
    }

    [Fact]
    public void Jpeg2000_is_rejected_with_clear_error()
    {
        var ex = Assert.Throws<MedoraException>(() => DicomTools.Inspect(File.ReadAllBytes(F("ct_j2k.dcm"))));
        Assert.Equal("err.dicom.syntax", ex.Key);
    }

    [Fact]
    public void Corrupt_jpeg_stream_is_rejected()
    {
        Assert.ThrowsAny<Exception>(() => JpegLossless.Decode(new byte[] { 0xFF, 0xD8, 0xFF, 0xC3, 0, 11, 16, 0, 4, 0, 4, 1, 1, 0x11, 0 }));
        Assert.ThrowsAny<Exception>(() => JpegLossless.Decode(new byte[] { 1, 2, 3, 4 }));
    }
}
