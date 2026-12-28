using System.Collections.Generic;

namespace AnoMech.Core.Native.Implementations;

// Which Lumina.Excel ClassJobCategory properties may hold a ClassJob's column, by its abbreviation. The
// pinned xivapi sheet names Beastmaster's column BST, the one after PCT; Lumina.Excel 7 has that column
// as Unknown0, followed by Unknown1 and Unknown2 as the pinned sheet's last two.
internal static class ClassJobCategoryColumns
{
    public static IEnumerable<string> For(string abbreviation)
    {
        if (abbreviation.Length == 0) yield break;
        yield return abbreviation;
        if (abbreviation == "BST") yield return "Unknown0";
    }
}
