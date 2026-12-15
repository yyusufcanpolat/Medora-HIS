using MEDORA.Core.Imaging;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;

namespace MEDORA.Tests;

/// <summary>MPR (koronal/sagital yeniden yapılandırma) ve MIP: bilinen hacimlerle doğrulama, DICOM geometri kuralları ve yetki.</summary>
[Collection("db")]
public class MprTests
{
    private readonly TestEnv E;
    public MprTests(TestEnv env) { E = env; }

    // v(x,y,z) = x + 10y + 100z  (4×3×5)
    private static Volume Known(double sz = 1)
    {
        int w = 4, h = 3, d = 5; var v = new double[w * h * d];
        for (int z = 0; z < d; z++) for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) v[(z * h + y) * w + x] = x + 10 * y + 100 * z;
        return new Volume(w, h, d, 1, 1, sz, v);
    }

    [Fact]
    public void Coronal_and_sagittal_slices_pick_the_right_voxels()
    {
        var vol = Known();
        var (ax, aw, ah) = vol.Slice(MprPlane.Axial, 2);
        Assert.Equal((4, 3), (aw, ah)); Assert.Equal(200 + 10 * 1 + 3, ax[1 * 4 + 3]);
        var (co, cw, ch) = vol.Slice(MprPlane.Coronal, 1);        // y = 1; satırlar z, sütunlar x
        Assert.Equal((4, 5), (cw, ch)); Assert.Equal(3 + 10 + 400, co[4 * 4 + 3]);
        var (sa, sw, sh) = vol.Slice(MprPlane.Sagittal, 2);       // x = 2; satırlar z, sütunlar y
        Assert.Equal((3, 5), (sw, sh)); Assert.Equal(2 + 20 + 300, sa[3 * 3 + 2]);
        Assert.Throws<ArgumentOutOfRangeException>(() => vol.Slice(MprPlane.Coronal, 3));
    }

    [Fact]
    public void Anisotropic_slices_are_resampled_to_physical_aspect()
    {
        var vol = Known(sz: 3);                                    // 5 kesit × 3 mm = 12 mm aralık → 13 satır (1 mm)
        var (co, cw, ch) = vol.Slice(MprPlane.Coronal, 0);
        Assert.Equal(13, ch);
        Assert.Equal(0, co[0]); Assert.Equal(400, co[12 * cw]);   // uçlar özgün kesitler
        Assert.Equal(100 * 4.0 / 3.0, co[4 * cw], 6);              // doğrusal ara değer
    }

    [Fact]
    public void Mip_takes_maximum_along_the_projection_axis()
    {
        var vol = Known();
        var (m, w, h) = vol.Mip(MprPlane.Axial);
        Assert.Equal((4, 3), (w, h));
        Assert.Equal(3 + 20 + 400, m[2 * 4 + 3]);                  // en büyük z
        var (mc, _, _) = vol.Mip(MprPlane.Coronal);
        Assert.Equal(3 + 20 + 400, mc[4 * 4 + 3]);                 // en büyük y
    }

    private string Pno(int pid) => E.S.Db.Scalar<string>("SELECT PatientNo FROM dbo.Patients WHERE Id=@pid", new { pid });

    [Fact]
    public void Multiframe_series_with_geometry_builds_volume_and_service_enforces_scope()
    {
        var doc = E.Doctor; var pid = E.NewPatient(); E.Appointment(doc, pid, 1, 16, 0);
        var proc = E.S.Db.Scalar<int>("SELECT TOP 1 Id FROM dbo.RadiologyProcedures WHERE Modality=N'CT'");
        var oid = E.S.Radiology.CreateOrder(doc, pid, null, proc, "Routine", "MPR testi");
        var frames = MEDORA.Data.Setup.RadiologyImageGenerator.VolumePhantom("CT", 48, 48, 12, 7);
        var dcm = DicomTools.CreateFromPixels(frames, 48, 48, "CT", Pno(pid), "TEST", "1.2.9", "1.2.9.1", 1, 1, "VOL", "CHEST", 1.0m, 1040, 400, DateTime.Today, 3m);
        var sid = E.S.Radiology.UploadSeries(E.RadTech, oid, "Hacim", new[] { new UploadFile("v.dcm", dcm) }, true, "SIMULATION");
        var rad = E.Radiologist;
        var info = E.S.Radiology.MprInfo(rad, sid);
        Assert.True(info.Available); Assert.Equal((12, 48, 48), (info.Axial, info.Coronal, info.Sagittal));
        var cor = E.S.Radiology.RenderMpr(rad, sid, MprPlane.Coronal, 24, false);
        Assert.Equal(48, cor.Width); Assert.Equal((12 - 1) * 3 + 1, cor.Height);   // 3 mm kesit, 1 mm piksel
        var mip = E.S.Radiology.RenderMpr(rad, sid, MprPlane.Axial, 0, true, 1040, 400);
        var ax0 = E.S.Radiology.RenderMpr(rad, sid, MprPlane.Axial, 0, false, 1040, 400);
        Assert.Equal(48, mip.Width);
        // MIP her pikselde tüm kesitlerin en büyüğünü alır: hiçbir pikselde tek kesitten koyu olamaz, kenardaki kesitte olmayan yapıları da gösterir
        Assert.All(Enumerable.Range(0, mip.Pixels.Length), i => Assert.True(mip.Pixels[i] >= ax0.Pixels[i]));
        Assert.True(mip.Pixels.Count(b => b == 255) > ax0.Pixels.Count(b => b == 255));
        // İlişkisiz hekim başka hastanın serisini açamaz
        Assert.ThrowsAny<MedoraException>(() => E.S.Radiology.RenderMpr(E.Doctor2, sid, MprPlane.Sagittal, 0, false));
    }

    [Fact]
    public void Single_frame_series_is_sorted_by_position_and_irregular_spacing_is_rejected()
    {
        int w = 16, h = 16;
        ushort[] Fr(int z) { var f = new ushort[w * h]; Array.Fill(f, (ushort)(100 * z)); return f; }
        byte[] Inst(int z, decimal pos) => DicomTools.CreateFromPixels(new[] { Fr(z) }, w, h, "CT", "P1", "T", "1.3", "1.3.1", 1, z + 1, "AX", "CHEST", 0.8m, 1000, 2000, DateTime.Today, 2m, pos);
        // Karışık sırayla verilen 4 kesit konumlarına göre sıralanmalı
        var files = new[] { Inst(2, 4m), Inst(0, 0m), Inst(3, 6m), Inst(1, 2m) };
        var vol = DicomTools.BuildVolume(files);
        Assert.Equal(4, vol.Depth); Assert.Equal(2.0, vol.SpacingZ, 6);
        for (int z = 0; z < 4; z++) Assert.Equal(100 * z, vol.At(5, 5, z));
        // Düzensiz aralık ve geometri eksikliği reddedilir
        Assert.Equal("err.mpr.geometry", Assert.Throws<MedoraException>(() => DicomTools.BuildVolume(new[] { Inst(0, 0m), Inst(1, 2m), Inst(2, 7m) })).Key);
        var noGeo = DicomTools.CreateFromPixels(new[] { Fr(0), Fr(1), Fr(2) }, w, h, "CT", "P1", "T", "1.3", "1.3.2", 1, 1, "AX", "CHEST", 0.8m, 1000, 2000, DateTime.Today);
        Assert.Equal("err.mpr.geometry", Assert.Throws<MedoraException>(() => DicomTools.BuildVolume(new[] { noGeo })).Key);
    }
}
