using System.Collections.Generic;

namespace GalaxyEggbert.Editor;

/// <summary>A menu of the palette. The lists run beside each other, an entry of each button: 0 where the button picks nothing of the kind.</summary>
public sealed class PaletteCategory
{
    public string Name = "";
    public int ButtonIconId;
    public int[] IconIds = [], ObjectTypeIds = [], ButtonIconIds = [], ObjectVisualIconIds = [], SpawnPointIds = [], BigDecorIconIds = [];
    public int[] SkyRegionIds = [], MusicTrackIds = [];
}

public static class PaletteCategories
{
    private static int[] Padded(int[] ids, int count)
    {
        System.Array.Resize(ref ids, count);
        return ids;
    }

    private static PaletteCategory Menu(string name, int[] blocks, int[] objects, int[] buttons, int[]? objectVisualIcons = null,
        int[]? spawnPoints = null, int[]? bigDecor = null) => new()
    {
        Name = name,
        ButtonIconId = buttons[0],
        ButtonIconIds = buttons,
        IconIds = Padded(blocks, buttons.Length),
        ObjectTypeIds = Padded(objects, buttons.Length),
        ObjectVisualIconIds = Padded(objectVisualIcons ?? [], buttons.Length),
        SpawnPointIds = Padded(spawnPoints ?? [], buttons.Length),
        BigDecorIconIds = Padded(bigDecor ?? [], buttons.Length),
    };

    /// <summary>The original editor's ten menus in its order; an entry without any id has no counterpart in 3D yet.</summary>
    public static List<PaletteCategory> ConfirmedBlockCategories() =>
    [
        // Menu 1: most entries are BigDecor backgrounds; only the
        // normal-cell marine plant, support and web map to voxel ids.
        Menu("Scenery",
        [0, 0, 0, BlockTypes.Marine, 0, 0, 0, 0, 0, 76, 403],
        [], [31, 29, 32, 69, 33, 37, 82, 130, 139, 30, 142],
        [], [],
        [20, 16, 23, 0, 26, 28, 45, 66, 87, 0, 0]),
        // Menu 2: exact representative tile from each source table.
        Menu("Technical blocks",
        [2, 20, 15, 22, 79, 88, 86, 250],
        [], [0, 1, 2, 27, 34, 35, 67, 106]),
        Menu("Rock and terrain",
        [153, 154, 185, 284, 337, 247, 339, 341, 157, 91],
        [], [22, 59, 68, 118, 127, 100, 128, 129, 39, 38]),
        Menu("Buildings",
        [386, 398, 186, 193, 261, 139, 41, 215, 223, 214], [],
        [137, 138, 65, 66, 112, 58, 23, 80, 81, 79]),
        Menu("Hazards",
        [0, 0, 0, BlockTypes.Lava, BlockTypes.FanLeft, 110, BlockTypes.Spike, BlockTypes.Drip, BlockTypes.Saw, 0,
                BlockTypes.BlitzEmitter, BlockTypes.Crusher],
        [2, 3, 96, 0, 0, 0, 0, 0, 0, 40],
        [8, 9, 107, 26, 42, 41, 131, 143, 132, 101, 120, 122]),
        // The four lifts are one type at four speeds (the PC editor's PlaceDecor4, blupi_recon
        // decdesign.cpp: slow, normal, fast, fast/slow; WorldEditor applies LiftPreset), the
        // fifth the conveyor lift (47); the slime creature is the big creature 54 (type 18 is
        // in no original world).
        Menu("Moving mechanisms", [],
        [1, 1, 1, 1, 47, 4, 17, 20, 44, 54, 16, 32, 33],
        [21, 20, 19, 28, 121, 16, 55, 60, 113, 140, 54, 95, 99],
        [-2, -2, -2, -2]), // the lifts wear the block picked last
            Menu("Treasures", [],
        [5, 6, 26, 25, 30, 29, 31, 200, 55],
        [7, 10, 75, 74, 89, 88, 93, 92, 87]),
        Menu("Keys and progression",
        [0, BlockTypes.Door1, BlockTypes.HubDoor, BlockTypes.Teleport1, 202, BlockTypes.Spring, BlockTypes.Temp, BlockTypes.Bridge, 0, 0],
        [49, 0, 0, 0, 0, 0, 0, 0, 12, 12],
        [125, 126, 144, 124, 56, 70, 123, 141, 17, 76],
        [0, 0, 0, 0, 0, 0, 0, 0, 0, -1]),
        Menu("Vehicles", [],
        [46, 13, 24, 19, 28],
        [119, 24, 71, 57, 85]),
        Menu("Characters and goals",
        [0, 0, 0, 0, 0, 182, 158, 0],
        [7, 0, 0, 0, 0, 0, 0, 21],
        [11, 5, 96, 97, 98, 63, 62, 64], [],
        // Independent player starts, yellow/orange/blue/green.
        // Slots5/6 are posts/signs, 7 the final key (PlaceDecor10).
        [0, 1, 2, 3, 4, 0, 0, 0]),
    ];

    /// <summary>The backgrounds, then the world's music: none, then the original's tracks 1-10.</summary>
    public static PaletteCategory GalaxyBackgroundCategory()
    {
        const int kRegions = 32, kTracks = 11, kBackgroundButtonIcon = 77, kMusicButtonIcon = 44;
        var category = new PaletteCategory
        {
            Name = "Background",
            ButtonIconId = kBackgroundButtonIcon,
            ButtonIconIds = new int[kRegions + kTracks],
            IconIds = new int[kRegions + kTracks],
            ObjectTypeIds = new int[kRegions + kTracks],
            MusicTrackIds = new int[kRegions + kTracks],
            SkyRegionIds = new int[kRegions],
        };
        for (int i = 0; i < kRegions + kTracks; ++i)
        {
            category.ButtonIconIds[i] = i < kRegions ? kBackgroundButtonIcon : kMusicButtonIcon;
            category.MusicTrackIds[i] = i < kRegions ? -1 : i - kRegions;
            if (i < kRegions) category.SkyRegionIds[i] = i;
        }
        return category;
    }
}
