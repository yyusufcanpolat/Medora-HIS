using System.Data;
using MEDORA.Web.Infrastructure;

namespace MEDORA.Web.Pages;

public class IndexModel : MedoraPage
{
    public DataTable Doctors { get; private set; }
    public List<DataRow> Units { get; private set; }
    public int UnitCount { get; private set; }
    public DataTable Articles { get; private set; }
    public dynamic Stats { get; private set; }

    private static readonly string[] Featured = { "KARD", "NOR", "ORT", "KAD", "COC", "GOZ" };

    public void OnGet()
    {
        var all = S.Web.PublicDoctors();
        // ana sayfada her gün farklı ama sayfa yenilemede sabit dört hekim
        var seed = DateTime.Today.DayOfYear;
        Doctors = all.Clone();
        foreach (var r in all.Rows.Cast<DataRow>().OrderBy(r => ((int)r["Id"] * 7919 + seed) % 1009).Take(4)) Doctors.ImportRow(r);
        var units = S.Web.PublicSpecialties().Rows.Cast<DataRow>().ToList();
        UnitCount = units.Count;
        Units = units.OrderBy(r => { var i = Array.IndexOf(Featured, (string)r["Code"]); return i < 0 ? 99 : i; }).Take(6).ToList();
        Articles = S.Web.PublicPosts("Article", 3);
        Stats = S.Web.PublicStats();
    }
}
