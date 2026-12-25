namespace GalaxyEggbert;

/// <summary>The block types: a type is the icon's index in object-m.png, 0 is air. The names of Ground,
/// StoneA, StoneB and Platform are the original's old mistakes (they are machine pieces and a grate);
/// RockPile and BrickWall are the genuine bulk materials.</summary>
public static class BlockTypes
{
    // object-m.png: 1301 x 1431 px, 20 columns of 64 px tiles with a 1 px gap and margin.
    public const int SheetW = 1301;
    public const int SheetH = 1431;
    public const int TileSize = 64;
    public const int SheetGap = 1;
    public const int SheetCols = SheetW / TileSize;

    public const ushort Air = 0;
    public const ushort Ground = 10;
    public const ushort StoneA = 18;
    public const ushort StoneB = 25;
    public const ushort RockPile = 35;
    public const ushort BrickWall = 261;
    public const ushort GoldPillar = 183;
    public const ushort Platform = 200;

    // Hub signs (Decor::IsWorld(), Tables::world_terminal); each world's sign has a second icon,
    // shown once the world is completed.
    public const ushort WorldSelect1 = 158;
    public const ushort WorldSelect2 = 159;
    public const ushort WorldSelect3 = 160;
    public const ushort WorldSelect4 = 161;
    public const ushort WorldSelect5 = 162;
    public const ushort WorldSelect6 = 163;
    public const ushort WorldSelect7 = 164;
    public const ushort WorldSelect8 = 165;
    public const ushort WorldDone1 = 166;     // ...to 173: worlds 1-8 completed
    public const ushort WorldSelect9 = 309;
    public const ushort WorldDone9 = 310;
    public const ushort WorldSelect10 = 411;  // ...to 415: worlds 10-14
    public const ushort WorldDone10 = 416;    // ...to 420
    public const ushort MissionSign1 = 174;   // ...to 181: missions 1-8 of a world hub
    public const ushort ReturnSign = 184;     // back to the main hub
    public const ushort DemoPortal = 414;     // Galaxy's own portal to its showcase world999

    // Hub doors (Decor::SearchDoor(), SearchGold(), AdaptDoors()).
    public const ushort HubDoor = 182;
    public const ushort GoldDoor = 183;

    public const ushort Lava = 68;       // 68-72
    public const ushort Spike = 373;     // 347, 373, 374
    public const ushort Crusher = 317;   // 317-323
    public const ushort Saw = 378;       // 378-383
    public const ushort Drip = 404;      // Decor::IsGoutte
    public const ushort Water1 = 92;
    public const ushort Water2 = 96;
    public const ushort Spring = 211;
    public const ushort Temp = 324;      // gives way for 2 frames of 20 (Decor::IsTemp)
    public const ushort FanLeft = 126;   // blows along -X
    public const ushort FanRight = 129;  // +X
    public const ushort FanUp = 132;
    public const ushort FanDown = 135;
    /// <summary>An invisible wall that lets the helicopter and the overcraft through.</summary>
    public const ushort FlightBarrier = 214;
    public const ushort Blitz = 305;
    public const ushort BlitzEmitter = 304;
    public const ushort Teleport1 = 330;
    public const ushort Teleport2 = 331;
    public const ushort Teleport3 = 332;
    public const ushort Teleport4 = 333;
    public const ushort Switch = 384;    // its saws turn
    public const ushort SwitchOff = 385; // its saws stand still
    public const ushort SawStopped = 379;
    public const ushort Bridge = 364;
    public const ushort Marine = 203;
    public const ushort Door1 = 334;     // red, key 49
    public const ushort Door2 = 335;     // green, key 50
    public const ushort Door3 = 336;     // blue, key 51

    private static BlockDefinition Get(int type) => BlockDefinitionRegistry.Instance.Get(type);

    public static bool IsWorldSelect(int type) => Get(type).WorldSelectIndex > 0;
    public static int WorldSelectIndex(int type) => Get(type).WorldSelectIndex;
    public static bool IsCrusher(int type) => type is >= 317 and <= 323;
    public static bool IsSpring(int type) => Get(type).Spring;
    public static bool IsFan(int type) => Get(type).FanDirection != BlockFanDirection.None;
    /// <summary>The air a fan blows: 110 toward -X, 114 +X, 118 up, 122 down, with three frames each.</summary>
    public static bool IsWind(int type) => type is >= 110 and <= 125;
    /// <summary>Bars and ropes Blupi hangs from (Decor::GetTypeBarre); they never stop him.</summary>
    public static bool IsBarre(int type) => type is 138 or 202;
    public static bool IsBlitz(int type) => Get(type).Hazard == BlockHazardKind.Blitz;
    public static bool IsTeleporter(int type) => Get(type).TeleporterIndex > 0;
    public static bool IsSwitch(int type) => Get(type).SwitchBlock;
    public static bool IsBridge(int type) => Get(type).Bridge;
    public static bool IsDoor(int type) => Get(type).DoorKeyType >= 0;
    /// <summary>The bars that close a way until something opens them; in 3D they close the whole cell.</summary>
    public static bool IsDoorBar(int type) => type is HubDoor or GoldDoor or (>= Door1 and <= Door3) or (>= 421 and <= 440);
    public static int DoorKeyType(int type) => Get(type).DoorKeyType;
    public static ushort TileAnimBase(int type) => Get(type).Animation.BaseIcon;
    public static bool IsWater(int type) => Get(type).Water;
    public static bool IsHazard(int type) => Get(type).Hazard is not (BlockHazardKind.None or BlockHazardKind.Fan);
    public static int ToIconIndex(int type) => type == Air ? -1 : type;
    public static bool IsMobileTransparent(int icon) =>
        BlockDefinitionRegistry.IsSupported(icon) && Get(icon).MobileTransparent;
    public static ushort FromMobileIconId(int icon) => icon <= 0 || IsMobileTransparent(icon) ? Air : (ushort)icon;

    /// <summary>The icon's rectangle in the sheet, moved in by half a texel so that no neighbour bleeds.</summary>
    public static void TileUV(int icon, out float uOff, out float vOff, out float uScale, out float vScale)
    {
        const int pitch = TileSize + SheetGap;
        float pxX = SheetGap + icon % SheetCols * pitch;
        float pxY = SheetGap + icon / SheetCols * pitch;
        const float halfU = 0.5f / SheetW;
        const float halfV = 0.5f / SheetH;
        uOff = pxX / SheetW + halfU;
        vOff = pxY / SheetH + halfV;
        uScale = (float)TileSize / SheetW - 2.0f * halfU;
        vScale = (float)TileSize / SheetH - 2.0f * halfV;
    }
}
