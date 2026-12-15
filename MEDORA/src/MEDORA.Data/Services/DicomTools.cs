using FellowOakDicom;
using FellowOakDicom.Imaging;
using FellowOakDicom.Imaging.Render;
using FellowOakDicom.Imaging.Codec;
using FellowOakDicom.IO.Buffer;
using MEDORA.Core.Imaging;
using MEDORA.Data.Infrastructure;

namespace MEDORA.Data.Services;

public sealed class DicomInfo
{
    public int Rows, Columns, Frames, BitsStored;
    public string Modality, TransferSyntax, TransferSyntaxName, SopInstanceUid, SeriesInstanceUid, StudyInstanceUid, SeriesDescription, BodyPart, PatientIdInFile, Photometric;
    public int? InstanceNumber, SeriesNumber;
    public decimal? PixelSpacingRow, PixelSpacingCol, WindowCenter, WindowWidth;
    public double RescaleSlope = 1, RescaleIntercept;
    public bool IsCompressed;
}

/// <summary>
/// DICOM inceleme ve gri tonlamalı kare çıkarma (fo-dicom). Desteklenen aktarım sözdizimleri:
/// Implicit VR Little Endian, Explicit VR Little Endian, Explicit VR Big Endian, Deflated Explicit VR LE, RLE Lossless ve
/// JPEG Lossless (süreç 14 ve SV1; MEDORA'nın kendi çözücüsü). Kayıplı JPEG, JPEG-LS ve JPEG 2000 açık hata ile reddedilir. MONOCHROME1/2 desteklenir; renkli DICOM desteklenmez.
/// </summary>
public static class DicomTools
{
    public static readonly HashSet<string> SupportedSyntaxes = new()
    {
        DicomTransferSyntax.ImplicitVRLittleEndian.UID.UID,
        DicomTransferSyntax.ExplicitVRLittleEndian.UID.UID,
        DicomTransferSyntax.ExplicitVRBigEndian.UID.UID,
        DicomTransferSyntax.DeflatedExplicitVRLittleEndian.UID.UID,
        DicomTransferSyntax.RLELossless.UID.UID,
        DicomTransferSyntax.JPEGProcess14.UID.UID,
        DicomTransferSyntax.JPEGProcess14SV1.UID.UID,
    };

    public static bool IsJpegLossless(DicomTransferSyntax ts) => ts == DicomTransferSyntax.JPEGProcess14 || ts == DicomTransferSyntax.JPEGProcess14SV1;

    public static DicomInfo Inspect(byte[] data)
    {
        DicomFile f;
        try { f = DicomFile.Open(new MemoryStream(data), FileReadOption.ReadAll); }
        catch { throw new MedoraException("err.file.corrupt"); }
        var ds = f.Dataset;
        var ts = ds.InternalTransferSyntax;
        var info = new DicomInfo
        {
            Rows = ds.GetSingleValueOrDefault(DicomTag.Rows, (ushort)0),
            Columns = ds.GetSingleValueOrDefault(DicomTag.Columns, (ushort)0),
            Frames = ds.GetSingleValueOrDefault(DicomTag.NumberOfFrames, 1),
            BitsStored = ds.GetSingleValueOrDefault(DicomTag.BitsStored, (ushort)8),
            Modality = ds.GetSingleValueOrDefault(DicomTag.Modality, ""),
            TransferSyntax = ts.UID.UID, TransferSyntaxName = ts.UID.Name,
            SopInstanceUid = ds.GetSingleValueOrDefault(DicomTag.SOPInstanceUID, ""),
            SeriesInstanceUid = ds.GetSingleValueOrDefault(DicomTag.SeriesInstanceUID, ""),
            StudyInstanceUid = ds.GetSingleValueOrDefault(DicomTag.StudyInstanceUID, ""),
            SeriesDescription = ds.GetSingleValueOrDefault(DicomTag.SeriesDescription, ""),
            BodyPart = ds.GetSingleValueOrDefault(DicomTag.BodyPartExamined, ""),
            PatientIdInFile = ds.GetSingleValueOrDefault(DicomTag.PatientID, ""),
            Photometric = ds.GetSingleValueOrDefault(DicomTag.PhotometricInterpretation, ""),
            InstanceNumber = ds.TryGetSingleValue(DicomTag.InstanceNumber, out int inst) ? inst : null,
            SeriesNumber = ds.TryGetSingleValue(DicomTag.SeriesNumber, out int sn) ? sn : null,
            RescaleSlope = ds.GetSingleValueOrDefault(DicomTag.RescaleSlope, 1.0),
            RescaleIntercept = ds.GetSingleValueOrDefault(DicomTag.RescaleIntercept, 0.0),
            IsCompressed = ts.IsEncapsulated,
        };
        if (ds.TryGetValues(DicomTag.PixelSpacing, out decimal[] ps) && ps.Length == 2 && ps[0] > 0 && ps[1] > 0) { info.PixelSpacingRow = ps[0]; info.PixelSpacingCol = ps[1]; }
        if (ds.TryGetValues(DicomTag.WindowCenter, out decimal[] wc) && wc.Length > 0) info.WindowCenter = wc[0];
        if (ds.TryGetValues(DicomTag.WindowWidth, out decimal[] ww) && ww.Length > 0 && ww[0] > 0) info.WindowWidth = ww[0];
        if (info.Rows == 0 || info.Columns == 0 || !ds.Contains(DicomTag.PixelData)) throw new MedoraException("err.file.corrupt");
        if (!SupportedSyntaxes.Contains(info.TransferSyntax))
            throw new MedoraException("err.dicom.syntax", info.TransferSyntaxName);
        if (info.Photometric is not ("MONOCHROME1" or "MONOCHROME2")) throw new MedoraException("err.dicom.photometric", info.Photometric);
        if (info.Rows > 8192 || info.Columns > 8192 || info.Frames > 2000) throw new MedoraException("err.file.size", 0);
        return info;
    }

    /// <summary>Bir karenin modalite değerleri (Rescale Slope/Intercept uygulanmış), satır sıralı.</summary>
    public static (double[] Values, int Width, int Height) ModalityValues(DicomDataset ds, int frame)
    {
        double slope = ds.GetSingleValueOrDefault(DicomTag.RescaleSlope, 1.0), intercept = ds.GetSingleValueOrDefault(DicomTag.RescaleIntercept, 0.0);
        var ts = ds.InternalTransferSyntax;
        if (IsJpegLossless(ts))
        {
            var pdj = DicomPixelData.Create(ds);
            if (frame < 0 || frame >= pdj.NumberOfFrames) throw new ArgumentOutOfRangeException(nameof(frame));
            JpegLossless.Frame jf;
            try { jf = JpegLossless.Decode(pdj.GetFrame(frame).Data); }
            catch (NotSupportedException) { throw new MedoraException("err.dicom.syntax", ts.UID.Name); }
            catch (Exception) { throw new MedoraException("err.file.corrupt"); }
            if (jf.Width != pdj.Width || jf.Height != pdj.Height) throw new MedoraException("err.file.corrupt");
            bool signed = ds.GetSingleValueOrDefault(DicomTag.PixelRepresentation, (ushort)0) == 1;
            int bits = ds.GetSingleValueOrDefault(DicomTag.BitsStored, (ushort)jf.Precision);
            var vals = new double[jf.Samples.Length];
            for (int i = 0; i < vals.Length; i++)
            {
                int v = jf.Samples[i] & ((1 << bits) - 1);
                if (signed && (v & (1 << (bits - 1))) != 0) v -= 1 << bits;
                vals[i] = v * slope + intercept;
            }
            return (vals, jf.Width, jf.Height);
        }
        if (ts.IsEncapsulated)
        {
            if (ts != DicomTransferSyntax.RLELossless) throw new MedoraException("err.dicom.syntax", ts.UID.Name);
            ds = ds.Clone(DicomTransferSyntax.ExplicitVRLittleEndian);
        }
        var pd = DicomPixelData.Create(ds);
        if (frame < 0 || frame >= pd.NumberOfFrames) throw new ArgumentOutOfRangeException(nameof(frame));
        var pixelData = PixelDataFactory.Create(pd, frame);
        int w = pd.Width, h = pd.Height;
        var raw = new double[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                raw[y * w + x] = pixelData.GetPixel(x, y) * slope + intercept;
        return (raw, w, h);
    }

    /// <summary>Tek kareyi pencereleme (WL/WW) uygulayarak 8 bit griye çevirir.</summary>
    public static Png.Image RenderFrame(byte[] data, int frame, decimal? center = null, decimal? width = null)
    {
        var f = DicomFile.Open(new MemoryStream(data), FileReadOption.ReadAll);
        var ds = f.Dataset;
        var (raw, w, h) = ModalityValues(ds, frame);
        double min = double.MaxValue, max = double.MinValue;
        foreach (var v in raw) { if (v < min) min = v; if (v > max) max = v; }
        double c = (double)(center ?? (ds.TryGetValues(DicomTag.WindowCenter, out decimal[] wc) && wc.Length > 0 ? wc[0] : (decimal)((min + max) / 2)));
        double ww = (double)(width ?? (ds.TryGetValues(DicomTag.WindowWidth, out decimal[] wws) && wws.Length > 0 && wws[0] > 0 ? wws[0] : (decimal)Math.Max(1, max - min)));
        bool invert = ds.GetSingleValueOrDefault(DicomTag.PhotometricInterpretation, "") == "MONOCHROME1";
        var px = new byte[w * h];
        double lo = c - ww / 2, span = Math.Max(1, ww);
        for (int i = 0; i < raw.Length; i++)
        {
            var v = (raw[i] - lo) / span * 255.0;
            var b = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
            px[i] = invert ? (byte)(255 - b) : b;
        }
        return new Png.Image { Width = w, Height = h, Channels = 1, Pixels = px };
    }

    /// <summary>
    /// Bir seriden MPR/MIP hacmi oluşturur. Kabul edilen iki durum:
    /// (1) en az 3 kareli tek dosya: PixelSpacing ve SpacingBetweenSlices (yoksa SliceThickness) zorunlu;
    /// (2) en az 3 tek kareli dosya: aynı boyut, aynı ImageOrientationPatient, ImagePositionPatient ile sıralanır ve
    ///     kesit aralığı düzenli olmalıdır (%10 tolerans). Koşul sağlanmazsa "err.mpr.geometry" ve neden döner.
    /// </summary>
    public static Volume BuildVolume(IReadOnlyList<byte[]> files)
    {
        if (files == null || files.Count == 0) throw new MedoraException("err.mpr.geometry", "no-images");
        var sets = files.Select(b => { try { return DicomFile.Open(new MemoryStream(b), FileReadOption.ReadAll).Dataset; } catch { throw new MedoraException("err.file.corrupt"); } }).ToList();
        decimal[] Ps(DicomDataset d) => d.TryGetValues(DicomTag.PixelSpacing, out decimal[] ps) && ps.Length == 2 && ps[0] > 0 && ps[1] > 0 ? ps : null;
        if (sets.Count == 1)
        {
            var d = sets[0];
            int frames = d.GetSingleValueOrDefault(DicomTag.NumberOfFrames, 1);
            var ps = Ps(d) ?? throw new MedoraException("err.mpr.geometry", "PixelSpacing");
            decimal z = d.GetSingleValueOrDefault(DicomTag.SpacingBetweenSlices, 0m);
            if (z <= 0) z = d.GetSingleValueOrDefault(DicomTag.SliceThickness, 0m);
            if (frames < 3) throw new MedoraException("err.mpr.geometry", "slices<3");
            if (z <= 0) throw new MedoraException("err.mpr.geometry", "SpacingBetweenSlices");
            var vals = new List<double>(); int w = 0, h = 0;
            for (int f = 0; f < frames; f++) { var (v, fw, fh) = ModalityValues(d, f); vals.AddRange(v); w = fw; h = fh; }
            return new Volume(w, h, frames, (double)ps[1], (double)ps[0], (double)z, vals.ToArray());
        }
        if (sets.Count < 3) throw new MedoraException("err.mpr.geometry", "slices<3");
        var items = new List<(double Pos, DicomDataset D)>();
        decimal[] ori0 = null; decimal[] ps0 = null; int rows = -1, cols = -1;
        foreach (var d in sets)
        {
            if (d.GetSingleValueOrDefault(DicomTag.NumberOfFrames, 1) != 1) throw new MedoraException("err.mpr.geometry", "mixed-frames");
            if (!d.TryGetValues(DicomTag.ImageOrientationPatient, out decimal[] ori) || ori.Length != 6) throw new MedoraException("err.mpr.geometry", "ImageOrientationPatient");
            if (!d.TryGetValues(DicomTag.ImagePositionPatient, out decimal[] pos) || pos.Length != 3) throw new MedoraException("err.mpr.geometry", "ImagePositionPatient");
            var ps = Ps(d) ?? throw new MedoraException("err.mpr.geometry", "PixelSpacing");
            int r = d.GetSingleValueOrDefault(DicomTag.Rows, (ushort)0), c = d.GetSingleValueOrDefault(DicomTag.Columns, (ushort)0);
            if (ori0 == null) { ori0 = ori; ps0 = ps; rows = r; cols = c; }
            else if (r != rows || c != cols || ps[0] != ps0[0] || ps[1] != ps0[1] || ori.Zip(ori0).Any(t => Math.Abs((double)(t.First - t.Second)) > 1e-3))
                throw new MedoraException("err.mpr.geometry", "inconsistent");
            // Kesit normali = satır yönü × sütun yönü
            double nx = (double)(ori[1] * ori[5] - ori[2] * ori[4]), ny = (double)(ori[2] * ori[3] - ori[0] * ori[5]), nz = (double)(ori[0] * ori[4] - ori[1] * ori[3]);
            items.Add(((double)pos[0] * nx + (double)pos[1] * ny + (double)pos[2] * nz, d));
        }
        items.Sort((a, b) => a.Pos.CompareTo(b.Pos));
        var gaps = items.Zip(items.Skip(1), (a, b) => b.Pos - a.Pos).ToList();
        var mean = gaps.Average();
        if (mean <= 1e-6 || gaps.Any(g => Math.Abs(g - mean) > mean * 0.1)) throw new MedoraException("err.mpr.geometry", "irregular-spacing");
        var all = new List<double>();
        foreach (var it in items) all.AddRange(ModalityValues(it.D, 0).Values);
        return new Volume(cols, rows, items.Count, (double)ps0[1], (double)ps0[0], mean, all.ToArray());
    }

    /// <summary>Piksel dizisinden DICOM üretir (MONOCHROME2, 16 bit, açık PixelSpacing).</summary>
    public static byte[] CreateFromPixels(IReadOnlyList<ushort[]> frames, int width, int height, string modality, string patientId, string patientName,
        string studyUid, string seriesUid, int seriesNumber, int instanceNumber, string seriesDescription, string bodyPart, decimal spacingMm, decimal wc, decimal ww, DateTime studyDate, decimal? sliceSpacingMm = null, decimal slicePositionMm = 0)
    {
        var ds = new DicomDataset(DicomTransferSyntax.ExplicitVRLittleEndian);
        var sopUid = DicomUIDGenerator.GenerateDerivedFromUUID();
        var sopClass = modality switch { "CT" => DicomUID.CTImageStorage, "MR" => DicomUID.MRImageStorage, "US" => DicomUID.UltrasoundImageStorage, "MG" => DicomUID.DigitalMammographyXRayImageStorageForPresentation, "NM" => DicomUID.NuclearMedicineImageStorage, _ => DicomUID.ComputedRadiographyImageStorage };
        ds.Add(DicomTag.SOPClassUID, sopClass);
        ds.Add(DicomTag.SOPInstanceUID, sopUid);
        ds.Add(DicomTag.StudyInstanceUID, studyUid);
        ds.Add(DicomTag.SeriesInstanceUID, seriesUid);
        ds.Add(DicomTag.PatientID, patientId);
        ds.Add(DicomTag.PatientName, patientName);
        ds.Add(DicomTag.Modality, modality);
        ds.Add(DicomTag.StudyDate, studyDate.ToString("yyyyMMdd"));
        ds.Add(DicomTag.SeriesNumber, seriesNumber);
        ds.Add(DicomTag.InstanceNumber, instanceNumber);
        ds.Add(DicomTag.SeriesDescription, seriesDescription);
        ds.Add(DicomTag.BodyPartExamined, new string(MEDORA.Core.Security.UsernamePolicy.Fold(bodyPart ?? "").ToUpperInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').Take(16).ToArray()));
        ds.Add(DicomTag.ImageComments, "MEDORA PACS");
        ds.Add(DicomTag.Manufacturer, "MEDORA Simulation");
        ds.Add(DicomTag.PixelSpacing, spacingMm, spacingMm);
        if (sliceSpacingMm is decimal zs && zs > 0)
        {
            // Hacimsel (çok kesitli) seri: MPR/MIP için geometri
            ds.Add(DicomTag.SliceThickness, zs);
            ds.Add(DicomTag.SpacingBetweenSlices, zs);
            ds.Add(DicomTag.ImageOrientationPatient, 1m, 0m, 0m, 0m, 1m, 0m);
            ds.Add(DicomTag.ImagePositionPatient, 0m, 0m, slicePositionMm);
        }
        ds.Add(DicomTag.WindowCenter, wc);
        ds.Add(DicomTag.WindowWidth, ww);
        ds.Add(DicomTag.RescaleIntercept, 0m);
        ds.Add(DicomTag.RescaleSlope, 1m);
        ds.Add(DicomTag.PhotometricInterpretation, PhotometricInterpretation.Monochrome2.Value);
        ds.Add(DicomTag.Rows, (ushort)height);
        ds.Add(DicomTag.Columns, (ushort)width);
        ds.Add(DicomTag.BitsAllocated, (ushort)16);
        ds.Add(DicomTag.BitsStored, (ushort)12);
        ds.Add(DicomTag.HighBit, (ushort)11);
        ds.Add(DicomTag.PixelRepresentation, (ushort)0);
        ds.Add(DicomTag.SamplesPerPixel, (ushort)1);
        if (frames.Count > 1) ds.Add(DicomTag.NumberOfFrames, frames.Count.ToString());
        var pd = DicomPixelData.Create(ds, true);
        foreach (var fr in frames)
        {
            var bytes = new byte[fr.Length * 2];
            Buffer.BlockCopy(fr, 0, bytes, 0, bytes.Length);
            pd.AddFrame(new MemoryByteBuffer(bytes));
        }
        var file = new DicomFile(ds);
        using var ms = new MemoryStream();
        file.Save(ms);
        return ms.ToArray();
    }
}
