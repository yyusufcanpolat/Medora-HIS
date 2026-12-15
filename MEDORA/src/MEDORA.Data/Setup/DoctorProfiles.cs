using Dapper;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Setup;

/// <summary>
/// Web sitesindeki hekim özgeçmişleri (TR/EN): mezuniyet, uzmanlık eğitimi, kariyer, ilgi alanları.
/// Aynı hekim için her zaman aynı metin üretilir (hekim kimliğiyle tohumlanır). Yönetim panelinden düzenlenebilir.
/// </summary>
public static class DoctorProfiles
{
    private static readonly (string Tr, string En)[] Schools =
    {
        ("Hacettepe Üniversitesi Tıp Fakültesi", "Hacettepe University Faculty of Medicine"),
        ("İstanbul Üniversitesi İstanbul Tıp Fakültesi", "Istanbul University Istanbul Faculty of Medicine"),
        ("İstanbul Üniversitesi-Cerrahpaşa Cerrahpaşa Tıp Fakültesi", "Istanbul University-Cerrahpaşa Faculty of Medicine"),
        ("Ankara Üniversitesi Tıp Fakültesi", "Ankara University Faculty of Medicine"),
        ("Ege Üniversitesi Tıp Fakültesi", "Ege University Faculty of Medicine"),
        ("Marmara Üniversitesi Tıp Fakültesi", "Marmara University Faculty of Medicine"),
        ("Gazi Üniversitesi Tıp Fakültesi", "Gazi University Faculty of Medicine"),
        ("Dokuz Eylül Üniversitesi Tıp Fakültesi", "Dokuz Eylül University Faculty of Medicine"),
        ("Bursa Uludağ Üniversitesi Tıp Fakültesi", "Bursa Uludağ University Faculty of Medicine"),
        ("Akdeniz Üniversitesi Tıp Fakültesi", "Akdeniz University Faculty of Medicine"),
        ("Ondokuz Mayıs Üniversitesi Tıp Fakültesi", "Ondokuz Mayıs University Faculty of Medicine"),
        ("Karadeniz Teknik Üniversitesi Tıp Fakültesi", "Karadeniz Technical University Faculty of Medicine"),
        ("Erciyes Üniversitesi Tıp Fakültesi", "Erciyes University Faculty of Medicine"),
    };

    private static readonly string[] Residency =
    {
        "Kartal Dr. Lütfi Kırdar Şehir Hastanesi", "Ümraniye Eğitim ve Araştırma Hastanesi", "Göztepe Prof. Dr. Süleyman Yalçın Şehir Hastanesi",
        "Başakşehir Çam ve Sakura Şehir Hastanesi", "Ankara Bilkent Şehir Hastanesi", "Haydarpaşa Numune Eğitim ve Araştırma Hastanesi",
        "Bakırköy Dr. Sadi Konuk Eğitim ve Araştırma Hastanesi", "Marmara Üniversitesi Pendik Eğitim ve Araştırma Hastanesi",
        "Ege Üniversitesi Hastanesi", "Ankara Üniversitesi İbni Sina Hastanesi", "Hacettepe Üniversitesi Erişkin Hastanesi",
    };

    private static readonly string[] Previous =
    {
        "Sancaktepe Şehit Prof. Dr. İlhan Varank Eğitim ve Araştırma Hastanesi", "Kocaeli Devlet Hastanesi", "Sakarya Eğitim ve Araştırma Hastanesi",
        "Tekirdağ Dr. İsmail Fehmi Cumalıoğlu Şehir Hastanesi", "Kartal Dr. Lütfi Kırdar Şehir Hastanesi", "Ümraniye Eğitim ve Araştırma Hastanesi",
        "Bursa Şehir Hastanesi", "Eskişehir Şehir Hastanesi", "Kayseri Şehir Hastanesi", "Haseki Eğitim ve Araştırma Hastanesi", "Kanuni Sultan Süleyman Eğitim ve Araştırma Hastanesi",
    };

    /// <summary>Hekim özgeçmişi. academic: "Prof. Dr.", "Doç. Dr.", "Op. Dr.", "Uzm. Dr." veya null.</summary>
    public static (string Tr, string En) Build(int staffId, string academic, string first, string last, string specTr, string specEn, string descTr, string descEn, DateTime hireDate)
    {
        var r = new Random(staffId * 7919 + 17);
        var senior = academic is "Prof. Dr." ? 2 : academic is "Doç. Dr." ? 1 : 0;
        var now = DateTime.Today.Year;
        var grad = now - (senior == 2 ? r.Next(26, 34) : senior == 1 ? r.Next(18, 25) : r.Next(9, 19));
        var specYear = grad + r.Next(5, 7);
        var school = Schools[r.Next(Schools.Length)];
        var res = Residency[r.Next(Residency.Length)];
        var prev = Previous.Where(p => p != res).OrderBy(_ => r.Next()).Take(senior == 0 ? 1 : 2).ToArray();
        var joined = Math.Max(hireDate.Year, specYear + 1);
        var name = $"{academic} {first} {last}".Trim();
        var interestTr = Lower(descTr?.TrimEnd('.'));
        var interestEn = descEn?.TrimEnd('.');
        var docYear = specYear + r.Next(4, 7);
        var profYear = docYear + r.Next(5, 8);

        var tr = $"{name}, {grad} yılında {school.Tr}'nden mezun oldu. {specTr} uzmanlık eğitimini {res}'nde tamamlayarak {specYear} yılında uzman unvanını aldı.\n\n" +
                 $"Uzmanlık sonrasında {string.Join(" ve ", prev)}'nde görev yaptı" +
                 (senior >= 1 ? $"; {docYear} yılında doçent" + (senior == 2 ? $", {profYear} yılında profesör" : "") + " unvanını aldı" : "") +
                 $". {joined} yılından bu yana MEDORA Hastanesi {specTr} bölümünde hastalarını kabul etmektedir.\n\n" +
                 (interestTr != null ? $"Başlıca ilgi alanları {interestTr} konularıdır. " : "") +
                 (senior >= 1 ? "Ulusal ve uluslararası kongrelerde sunulmuş bildirileri, hakemli dergilerde yayımlanmış makaleleri ve kitap bölümleri bulunmaktadır; uzmanlık öğrencilerinin eğitiminde görev almaktadır."
                              : "Meslek içi eğitim programlarına ve hastanenin klinik kalite çalışmalarına düzenli olarak katılmaktadır; hastalarıyla tedavi seçeneklerini ayrıntılı ve anlaşılır biçimde paylaşmayı önemser.") +
                 "\n\nTürkçe ve İngilizce bilmektedir.";
        var en = $"{name} graduated from {school.En} in {grad}. After completing residency training in {specEn} at {res}, they became a specialist in {specYear}.\n\n" +
                 $"Following specialisation they worked at {string.Join(" and ", prev)}" +
                 (senior >= 1 ? $", receiving the title of associate professor in {docYear}" + (senior == 2 ? $" and professor in {profYear}" : "") : "") +
                 $". Since {joined} they have been seeing patients in the {specEn} department at MEDORA Hospital.\n\n" +
                 (interestEn != null ? $"Main areas of interest: {Lower(interestEn, false)}. " : "") +
                 (senior >= 1 ? "Has presented at national and international congresses, published in peer-reviewed journals and contributed book chapters; involved in training residents."
                              : "Takes part regularly in continuing medical education and in the hospital's clinical quality programme, and values explaining treatment options to patients clearly.") +
                 "\n\nSpeaks Turkish and English.";
        return (Trim(tr), Trim(en));
    }

    private static string Trim(string s) => s.Length <= 2000 ? s : s[..1997] + "...";

    private static string Lower(string s, bool tr = true)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var c = tr ? new System.Globalization.CultureInfo("tr-TR") : System.Globalization.CultureInfo.InvariantCulture;
        return char.ToLower(s[0], c) + s[1..];
    }

    /// <summary>Kısa/eski şablon özgeçmişleri yenisiyle değiştirir; yöneticinin yazdığı özgün metinlere dokunmaz.</summary>
    public static int UpgradeOld(SqlConnection c, SqlTransaction tx)
    {
        var rows = c.Query<(int Id, string Academic, string First, string Last, DateTime Hire, string SpecTr, string SpecEn, string DescTr, string DescEn)>(@"
SELECT s.Id, s.AcademicTitle, s.FirstName, s.LastName, s.HireDate, sp.NameTr, sp.NameEn, sp.DescriptionTr, sp.DescriptionEn
FROM dbo.Staff s JOIN dbo.Specialties sp ON sp.Id=s.SpecialtyId
WHERE s.StaffType=N'Doctor' AND (s.BioTr IS NULL OR s.BioTr LIKE N'%kurgu%' OR s.BioEn LIKE N'%fictional%' OR s.BioEn LIKE N'%training mode%' OR s.BioTr LIKE N'%Eğitim modunda%' OR s.BioTr LIKE N'%alanında tanı, tedavi ve takip hizmeti vermektedir.%')", transaction: tx).ToList();
        foreach (var r in rows)
        {
            var b = Build(r.Id, r.Academic, r.First, r.Last, r.SpecTr, r.SpecEn, r.DescTr, r.DescEn, r.Hire);
            c.Execute("UPDATE dbo.Staff SET BioTr=@Tr, BioEn=@En WHERE Id=@Id", new { b.Tr, b.En, r.Id }, tx);
        }
        return rows.Count;
    }
}
