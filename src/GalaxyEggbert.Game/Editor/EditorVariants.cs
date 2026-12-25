using System;
using System.Collections.Generic;

namespace GalaxyEggbert.Editor;

/// <summary>Tiles the original editor keeps under one button; Source is its table.</summary>
public sealed record VariantFamily(string Source, bool Random, ushort[] Icons);

public static class EditorVariants
{
    public static readonly VariantFamily[] VariantFamilies =
    [
        new("sb2_design_37668 (support)", false, [76, 77, 199, 198, 200, 201, 235, 236, 375, 376, 377]),
        new("sb2_design_37698 (spider's web)", false, [403, 401, 402]),
        new("table_364a0 (square tech-blocks)", true, [10, 2, 3, 4, 5, 6, 7, 8, 9, 1, 11, 12, 13, 14]),
        new("table_364b0 (special tech-blocks)", true, [19, 20, 21, 23, 24, 25, 26, 27, 28, 29]),
        new("table_364d0 (triangular tech-blocks)", false, [15, 16, 17, 18]),
        new("table_364e8 (secret tech-block)", false, [73, 22]),
        new("table_364f8 (mechanical square)", true, [78, 79, 80, 81, 82, 83, 84]),
        new("table_36510 (special mechanical)", false, [87, 88, 89, 90]),
        new("table_36520 (secret mechanical)", false, [85, 86]),
        new("table_36458", false, [154, 155]),
        new("table_design_marine", false, [91, 92]),
        new("sb2_design_374f0", false, [396, 388, 389, 390, 391]),
        new("sb2_design_37508", false, [398, 399, 400]),
        new("sb2_design_375e8", true, [186, 187, 188, 189, 190, 191, 192]),
        new("table_365d0", true, [193, 194, 195, 196, 197]),
        new("sb2_design_375d0", true, [139, 140, 141, 142, 143]),
        new("table_36538", false, [41, 42, 43, 44, 45, 46, 47]),
        new("table_36550", true, [215, 216, 217, 218, 219, 220, 221, 222, 230, 231, 233, 234]),
        new("table_36570", true, [223, 224, 225, 226, 227, 228, 229, 232]),
        new("table_design_fan", false, [126, 129, 132, 135]),
        new("table_design_wind", false, [110, 114, 118, 122]),
        new("sb2_design_37830 (saw)", false, [378, 384]),
        new("sb2_design_377c8 (doors)", false, [334, 335, 336]),
        new("sb2_design_377d8 (treasure doors)", false, [421, 422, 423, 424, 425, 426, 427, 428, 429, 430, 431, 432, 433, 434, 435, 436, 437, 438, 439, 440]),
        new("sb2_design_37a40 (teleporters)", false, [330, 331, 332, 333]),
        new("table_design_key", false, [182, 183]),
        new("sb2_design_37758 (signs)", false, [158, 159, 160, 161, 162, 163, 164, 165, 309, 411, 412, 413, 414, 415, 174, 175, 176, 177, 178, 179,
        180, 181, 184]),
    ];

    public static readonly VariantFamily[] BigDecorVariantFamilies =
    [
        new("table_366b0 (tree)", true, [20, 21, 22]),
        new("table_366c0 (palm tree)", true, [16, 17, 18, 19]),
        new("table_366d8 (decorative plant)", true, [23, 24, 25]),
        new("table_366e8 (house)", true, [26, 27]),
        new("table_366f8 (mechanical background)", true, [28, 29, 30, 31]),
        new("table_36710 (kid's stuff background)", true, [45, 46, 47, 36, 37, 38, 39, 40, 41, 42, 43, 44]),
        new("sb2_design_37740 (green slime)", true, [66, 67, 68, 69]),
        new("sb2_design_37518 (palace element)", true, [87, 88, 89]),
    ];
}

/// <summary>A click on the cell just placed goes to the family's next member; with Ctrl, a random one where the original has it so.</summary>
public sealed class VariantCycler(VariantFamily[] families)
{
    private readonly int[] index_ = InitialIndexes(families.Length);
    private (ushort X, ushort Y, ushort Z)? lastPlaced_;
    private readonly Mt19937 rng_ = new(20261101u);

    public VariantCycler() : this(EditorVariants.VariantFamilies) { }

    private static int[] InitialIndexes(int count)
    {
        var indexes = new int[count];
        Array.Fill(indexes, -1);
        return indexes;
    }

    private int FamilyOf(ushort icon) => Array.FindIndex(families, f => Array.IndexOf(f.Icons, icon) >= 0);

    public ushort IconToPlace(ushort selected, bool ctrl)
    {
        int family = FamilyOf(selected);
        if (family < 0) return selected;
        var icons = families[family].Icons;
        return ctrl && families[family].Random ? icons[Distributions.UniformInt(rng_, 0, icons.Length - 1)]
            : icons[CurrentIndex(family, selected)];
    }

    public ushort? Cycle(ushort x, ushort y, ushort z, ushort iconThere, ushort selected)
    {
        if (lastPlaced_ != (x, y, z)) return null;
        int family = FamilyOf(selected);
        if (family < 0) return null;
        var icons = families[family].Icons;
        int current = CurrentIndex(family, selected);
        if (icons.Length < 2 || icons[current] != iconThere) return null;
        int next = (current + 1) % icons.Length;
        index_[family] = next;
        return icons[next];
    }

    public void NotePlaced(ushort x, ushort y, ushort z) => lastPlaced_ = (x, y, z);
    public void Forget() => lastPlaced_ = null;

    private int CurrentIndex(int family, ushort selected)
    {
        if (index_[family] < 0) index_[family] = Array.LastIndexOf(families[family].Icons, selected);
        return index_[family];
    }
}
