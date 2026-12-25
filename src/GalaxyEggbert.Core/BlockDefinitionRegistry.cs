using System;

namespace GalaxyEggbert;

public enum BlockTextureSource : byte { None, ObjectM }

public enum BlockRenderMode : byte
{
    Air,
    UniformCube,
    DirectionalCube,
    InnerPillarBox,
    ThinBar,
    InnerFlatPlate,
    TripleCrossBillboard,
    SawBlade,
}

public enum BlockHazardKind : byte { None, Lava, Spike, Crusher, Saw, Blitz, Drip, Fan }

public enum BlockFanDirection : byte { None, NegativeX, PositiveX, NegativeZ, PositiveZ }

public sealed class BlockAnimationDefinition
{
    public BlockAnimationDefinition(ushort baseIcon, short[] frames, int divisor)
    {
        BaseIcon = baseIcon;
        Frames = frames;
        Divisor = divisor;
    }

    public ushort BaseIcon { get; }
    public short[] Frames { get; }
    public int Divisor { get; }
    public bool IsAnimated => Frames.Length != 0;
}

/// <summary>The one definition of a voxel block type, shared by the world, the game, the editor and the
/// renderer.</summary>
public sealed class BlockDefinition
{
    public ushort Type { get; internal set; }
    public BlockTextureSource TextureSource { get; internal set; }
    public ushort TextureIcon { get; internal set; }
    public BlockRenderMode RenderMode { get; internal set; }
    public BlockAnimationDefinition Animation { get; internal set; } = new(0, [], 1);
    /// <summary>Quarter cells that are solid, four to a row from the top left.</summary>
    public ushort CollisionMask { get; internal set; }
    public bool AlphaBlend { get; internal set; }
    /// <summary>Open marker cubes: visible inner faces, opaque painted texels.</summary>
    public bool DoubleSidedCutout { get; internal set; }
    public bool MobileTransparent { get; internal set; } = true;
    public bool Water { get; internal set; }
    public bool Spring { get; internal set; }
    public bool Temporary { get; internal set; }
    public bool Bridge { get; internal set; }
    public bool SwitchBlock { get; internal set; }
    public bool GrassTop { get; internal set; }
    public bool TeleporterTip { get; internal set; }
    /// <summary>Decor Blupi passes through: no collision, no hazard and no role under or in front of him.</summary>
    public bool Decor { get; internal set; }
    /// <summary>Solid-looking walls one walks through by design.</summary>
    public bool SecretPassage { get; internal set; }
    public BlockHazardKind Hazard { get; internal set; }
    public BlockFanDirection FanDirection { get; internal set; }
    public int DoorKeyType { get; internal set; } = -1;
    public int TeleporterIndex { get; internal set; } = -1;
    /// <summary>Decor::IsWorld(): 1-14, 199 for the return sign.</summary>
    public int WorldSelectIndex { get; internal set; } = -1;
}

public sealed class BlockDefinitionRegistry
{
    public const int MaxObjectMIcon = 440;
    public const int DefinitionCount = MaxObjectMIcon + 1;

    /// <summary>Decor with an empty quarter mask in 2D that stands in Blupi's way in 3D, a whole block
    /// each: columns, girder, machine pieces, support, trestle, posts, slime column, balustrade.</summary>
    public static readonly ushort[] SolidIn3DDecor = [49, 50, 51, 76, 77, 199, 200, 201, 235, 236, 300, 398];

    public const int SolidBigDecorHeight = 2;

    public static readonly BlockDefinitionRegistry Instance = new();

    private readonly BlockDefinition[] definitions_ = new BlockDefinition[DefinitionCount];
    private readonly BlockDefinition unsupported_ = new();

    /// <summary>The BigDecor pictures that stand in Blupi's way in 3D: palms, trees, plants, houses,
    /// machines, toys, the green columns, the palace pieces and the Blupi statue.</summary>
    public static bool IsSolidBigDecorIcon(int icon) =>
        icon is (>= 16 and <= 31) or (>= 36 and <= 47) or (>= 66 and <= 69) or (>= 87 and <= 89);

    public static BlockDefinition GetBlockDefinition(int type) => Instance.Get(type);

    public static bool IsSupported(int type) => (uint)type <= MaxObjectMIcon;

    public BlockDefinition Get(int type) => IsSupported(type) ? definitions_[type] : unsupported_;

    private BlockDefinitionRegistry()
    {
        for (int icon = 0; icon < DefinitionCount; ++icon)
        {
            var definition = definitions_[icon] = new BlockDefinition
            {
                Type = (ushort)icon,
                TextureSource = icon == 0 ? BlockTextureSource.None : BlockTextureSource.ObjectM,
                TextureIcon = (ushort)icon,
                RenderMode = icon == 0 ? BlockRenderMode.Air : BlockRenderMode.UniformCube,
                Animation = new BlockAnimationDefinition((ushort)icon, [], 1),
            };
            if (icon == 0) continue;
            ushort mask = Game.DecorQuartTable.Masks[icon];
            definition.CollisionMask = mask;
            definition.MobileTransparent = mask == 0 && icon != BlockTypes.Lava && icon != BlockTypes.Crusher;
        }

        foreach (int icon in SolidIn3DDecor)
            definitions_[icon].CollisionMask = 0xFFFF;

        SetRenderMode(BlockRenderMode.DirectionalCube,
        [
            2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28,
            29, 30, 31, 44, 45, 46, 47, 48, 49, 50, 51, 52, 66, 74, 75, 86, 87, 88, 89, 90, 107, 108, 109,
            126, 129, 132, 135, 154, 155, 186, 187, 188, 189, 190, 191, 192, 193, 194, 195, 196, 197, 200,
            224, 225, 226, 227, 228, 232, 245, 250, 251, 252, 253, 254, 255, 256, 257, 258, 259, 260, 283,
            330, 331, 332, 333, 364, 365, 366, 390, 391, 392, 393, 394, 395, 396, 397, 400,
        ]);
        SetRenderMode(BlockRenderMode.InnerPillarBox, [76, 182, 183, 384, 385]);
        SetRenderMode(BlockRenderMode.ThinBar, [202]);
        SetRenderMode(BlockRenderMode.InnerFlatPlate,
        [
            77, 110, 111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 138, 199,
            264, 265, 266, 267, 268, 269, 270, 271, 272, 273, 274, 275, 276, 277, 278, 279, 280, 281, 282,
            285, 286, 287, 288, 289, 290, 291, 292, 293, 294, 295, 296, 297, 298, 299, 300, 302, 303, 367,
            368, 369, 370, 371, 372, 398,
        ]);
        SetRenderMode(BlockRenderMode.TripleCrossBillboard, [53, 54, 55, 56, 57, 58, 59, 60, 63, 64]);
        SetRenderMode(BlockRenderMode.SawBlade, [BlockTypes.Saw, BlockTypes.SawStopped]);

        foreach (int icon in (int[])[202, 330, 331, 332, 333])
            definitions_[icon].AlphaBlend = true;
        // The editor's start and end cubes are open: rear faces show through the holes.
        definitions_[30].DoubleSidedCutout = definitions_[31].DoubleSidedCutout = true;
        // The hub signs are signboards on a post: flat plates, alpha-blended.
        for (int icon = 1; icon <= MaxObjectMIcon; ++icon)
        {
            if (icon is not ((>= 158 and <= 181) or (>= 410 and <= 420) or 184 or 309 or 310)) continue;
            definitions_[icon].RenderMode = BlockRenderMode.InnerFlatPlate;
            definitions_[icon].AlphaBlend = true;
        }
        // The small machine parts are mostly clear texels.
        foreach (var definition in definitions_)
            if (definition.RenderMode == BlockRenderMode.TripleCrossBillboard)
                definition.AlphaBlend = true;
        foreach (int icon in (int[])[107, 108, 109])
            definitions_[icon].GrassTop = true;
        for (int icon = BlockTypes.Teleport1; icon <= BlockTypes.Teleport4; ++icon)
        {
            definitions_[icon].TeleporterTip = true;
            definitions_[icon].TeleporterIndex = icon - BlockTypes.Teleport1 + 1;
        }

        SetAnimations();

        foreach (int icon in (int[])[91, 92, 93, 94, 95, 96, 97, 98])
            definitions_[icon].Water = true;

        SetHazard(BlockHazardKind.Lava, 68, 72);
        SetHazard(BlockHazardKind.Spike, 373, 374);
        SetHazard(BlockHazardKind.Crusher, 317, 323);
        SetHazard(BlockHazardKind.Saw, 378, 378);
        SetHazard(BlockHazardKind.Saw, 380, 383); // not 379: Decor::IsScie reads 378 only
        SetHazard(BlockHazardKind.Blitz, BlockTypes.Blitz, BlockTypes.Blitz);
        SetHazard(BlockHazardKind.Drip, BlockTypes.Drip, BlockTypes.Drip);
        SetFan(BlockTypes.FanLeft, BlockFanDirection.NegativeX);
        SetFan(BlockTypes.FanRight, BlockFanDirection.PositiveX);
        SetFan(BlockTypes.FanUp, BlockFanDirection.NegativeZ);
        SetFan(BlockTypes.FanDown, BlockFanDirection.PositiveZ);

        definitions_[BlockTypes.Spring].Spring = true;
        definitions_[BlockTypes.Temp].Temporary = true;
        definitions_[BlockTypes.Bridge].Bridge = true;
        definitions_[BlockTypes.Switch].SwitchBlock = true;
        definitions_[BlockTypes.SwitchOff].SwitchBlock = true;
        definitions_[BlockTypes.Door1].DoorKeyType = 49;
        definitions_[BlockTypes.Door2].DoorKeyType = 50;
        definitions_[BlockTypes.Door3].DoorKeyType = 51;

        SetSigns(BlockTypes.WorldSelect1, 8, 1);
        SetSigns(BlockTypes.WorldDone1, 8, 1);
        SetSigns(BlockTypes.MissionSign1, 8, 1);
        SetSigns(BlockTypes.WorldSelect9, 1, 9);
        SetSigns(BlockTypes.WorldDone9, 1, 9);
        SetSigns(BlockTypes.WorldSelect10, 5, 10);
        SetSigns(BlockTypes.WorldDone10, 5, 10);
        definitions_[BlockTypes.ReturnSign].WorldSelectIndex = 199;

        foreach (int icon in (int[])[22, 73, 85, 86, 339])
            definitions_[icon].SecretPassage = true;

        // Decor: empty-mask tiles with no role. The standalone blade is passable too; only its disk kills.
        for (int icon = 1; icon <= MaxObjectMIcon; ++icon)
        {
            var d = definitions_[icon];
            d.Decor = d.RenderMode == BlockRenderMode.SawBlade ||
                      (d.CollisionMask == 0 && d.Hazard == BlockHazardKind.None && !d.Water && !d.Spring && !d.Bridge &&
                       !d.SwitchBlock && d.DoorKeyType < 0 && d.TeleporterIndex <= 0 &&
                       d.FanDirection == BlockFanDirection.None && d.Animation.BaseIcon != BlockTypes.Temp &&
                       !BlockTypes.IsDoorBar(icon) && !BlockTypes.IsWind(icon) && !BlockTypes.IsBarre(icon));
        }
    }

    private void SetAnimations()
    {
        SetAnimation(BlockTypes.Lava, 2, [68, 69, 70, 71, 72, 71, 70, 69]);
        SetAnimation(BlockTypes.Spike, 4, [374, 374, 373, 347, 373, 374, 374, 374, 373, 347, 347, 373, 374, 374, 374, 374]);
        SetAnimation(BlockTypes.Crusher, 3, [317, 317, 318, 319, 320, 321, 322, 323, 323, 323]);
        SetAnimation(BlockTypes.Saw, 1, [378, 379, 380, 381, 382, 383]);
        SetAnimation(BlockTypes.SawStopped, 1, [379]);
        SetAnimation(BlockTypes.Water1, 3, [92, 93, 94, 95, 94, 93]);
        SetAnimation(BlockTypes.Water2, 3, [91, 96, 97, 98, 97, 96]);
        SetAnimation(BlockTypes.FanLeft, 2, [126, 127, 128]);
        SetAnimation(BlockTypes.FanRight, 2, [129, 130, 131]);
        SetAnimation(BlockTypes.FanUp, 2, [132, 133, 134]);
        SetAnimation(BlockTypes.FanDown, 2, [135, 136, 137]);
        SetAnimation(BlockTypes.Temp, 4, [328, 328, 327, 327, 326, 326, 325, 325, 324, 324, 325, 325, 326, 326, 327, 329, 328, 328, -1, -1]);
        SetAnimation(BlockTypes.Marine, 3, [203, 204, 205, 206, 207, 208, 207, 206, 205, 204, 203]);
        // The lightning strikes on the even ticks of the first half of its 100-tick cycle
        // (Decor::BlitzActif); this is the frame of the cell (0, 0, 0). -1: not drawn.
        var blitz = new short[100];
        for (int tick = 0; tick < blitz.Length; ++tick)
            blitz[tick] = (short)(tick % 2 == 0 && tick < 50 ? BlitzFrame(0, 0, 0, tick / 2) : -1);
        SetAnimation(BlockTypes.Blitz, 1, blitz);
        SetAnimation(BlockTypes.Drip, 2,
        [
            410, 409, 410, -1, -1, -1, -1, -1, -1, 410, 409, 408, 409, 410, -1, -1,
            -1, -1, -1, -1, -1, -1, -1, -1, 410, 409, 408, 407, 406, 405, 404, 405,
            406, 407, 408, 409, 410, -1, -1, -1, -1, 410, 409, 410, -1, -1, -1, -1,
        ]);

        // A frame stored in a world resolves through its family's base. Not 347: placed, it is a plain
        // slime tile of world 6's autotiled set.
        for (int icon = 1; icon <= MaxObjectMIcon; ++icon)
        {
            int family = icon switch
            {
                >= 68 and <= 72 => BlockTypes.Lava,
                373 or 374 => BlockTypes.Spike,
                >= 317 and <= 323 => BlockTypes.Crusher,
                378 or (>= 380 and <= 383) => BlockTypes.Saw,
                >= 92 and <= 95 => BlockTypes.Water1,
                91 or (>= 96 and <= 98) => BlockTypes.Water2,
                >= 126 and <= 128 => BlockTypes.FanLeft,
                >= 129 and <= 131 => BlockTypes.FanRight,
                >= 132 and <= 134 => BlockTypes.FanUp,
                >= 135 and <= 137 => BlockTypes.FanDown,
                >= 324 and <= 329 => BlockTypes.Temp,
                >= 203 and <= 208 => BlockTypes.Marine,
                _ => icon,
            };
            if (family == icon) continue;
            definitions_[icon].Animation = definitions_[family].Animation;
            definitions_[icon].RenderMode = definitions_[family].RenderMode;
        }
    }

    private void SetAnimation(ushort icon, int divisor, short[] frames) =>
        definitions_[icon].Animation = new BlockAnimationDefinition(icon, frames, divisor);

    private void SetRenderMode(BlockRenderMode mode, int[] icons)
    {
        foreach (int icon in icons)
            definitions_[icon].RenderMode = mode;
    }

    private void SetHazard(BlockHazardKind hazard, int first, int last)
    {
        for (int icon = first; icon <= last; ++icon)
            definitions_[icon].Hazard = hazard;
    }

    private void SetFan(int icon, BlockFanDirection direction)
    {
        definitions_[icon].Hazard = BlockHazardKind.Fan;
        definitions_[icon].FanDirection = direction;
    }

    private void SetSigns(int first, int count, int firstIndex)
    {
        for (int i = 0; i < count; ++i)
            definitions_[first + i].WorldSelectIndex = firstIndex + i;
    }

    private static uint AnimationHash(uint value)
    {
        unchecked
        {
            uint x = value + 0x9e3779b9u;
            x ^= x >> 16;
            x *= 0x7feb352du;
            x ^= x >> 15;
            x *= 0x846ca68bu;
            x ^= x >> 16;
            return x;
        }
    }

    private static int BlitzFrame(int x, int y, int z, int strike)
    {
        uint hash = AnimationHash(unchecked((uint)x));
        hash = AnimationHash(hash ^ unchecked((uint)y));
        hash = AnimationHash(hash ^ unchecked((uint)z));
        hash = AnimationHash(hash ^ unchecked((uint)strike));
        return BlockTypes.Blitz + (int)(hash % 3);
    }

    /// <summary>The icon a tile shows at a 20 Hz tick, -1 for none.</summary>
    public int ResolveAnimationIcon(int type, int rawTick)
    {
        var definition = Get(type);
        var animation = definition.Animation;
        if (!animation.IsAnimated) return definition.TextureIcon;
        return animation.Frames[Math.Max(0, rawTick) / animation.Divisor % animation.Frames.Length];
    }

    /// <summary>The frame of the tile in the cell (x, y, z): each cell of lava, spikes, drips, saws and
    /// water starts elsewhere in the cycle, lightning is hashed per cell (Decor.cpp:1032-1083), and the
    /// spike trap snaps while Blupi is not focused (table_decor_piege2).</summary>
    public int ResolveAnimationIconAt(int type, int rawTick, int x, int y, int z, bool blupiFocused = true)
    {
        var definition = Get(type);
        var animation = definition.Animation;
        if (!animation.IsAnimated) return definition.TextureIcon;
        int tick = Math.Max(0, rawTick);
        if (type == BlockTypes.Blitz)
        {
            int cycle = tick % animation.Frames.Length;
            return animation.Frames[cycle] < 0 ? -1 : BlitzFrame(x, y, z, cycle / 2);
        }
        // Non-negative whatever the cell; the original's row grows downward, so -y.
        int cx = x + 4096, row = 4096 - y, cz = z + 4096;
        int offset = 0;
        int divisor = animation.Divisor;
        if (type is BlockTypes.Lava or BlockTypes.Spike or BlockTypes.Drip or BlockTypes.Saw or BlockTypes.Water1)
        {
            offset = 13 * cx + 7 * row + 11 * cz;
        }
        else if (type == BlockTypes.Water2)
        {
            offset = 11 * cx + 7 * row + 13 * cz;
            divisor = 3 + (17 * cx + 13 * row + 7 * cz) % 3;
        }
        if (type == BlockTypes.Spike && !blupiFocused)
        {
            ReadOnlySpan<int> snap = [374, 373, 347, 373];
            return snap[(tick / 2 + offset) % 4];
        }
        return animation.Frames[(tick / divisor + offset) % animation.Frames.Length];
    }
}
