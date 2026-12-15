using MEDORA.Core.Security;

namespace MEDORA.Core.Localization;

public static partial class L
{
    // Modül ve menü grubu adları katalogdan gelir (tek kaynak).
    private static IEnumerable<(string, string, string)> Modules() =>
        Catalog.Modules.Select(m => ("mod." + m.Code, m.NameTr, m.NameEn))
        .Concat(Catalog.Groups.Select(g => ("grp." + g.Code, g.NameTr, g.NameEn)))
        .Concat(Catalog.Roles.Select(r => ("role." + r.Code, r.NameTr, r.NameEn)))
        .Concat(Actions.All.Select(a => ("act." + a, Actions.Tr(a), Actions.En(a))));
}
