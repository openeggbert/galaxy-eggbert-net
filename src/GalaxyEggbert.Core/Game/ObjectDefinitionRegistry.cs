using System;
using GalaxyEggbert.Def;

namespace GalaxyEggbert.Game;

public enum ObjectRenderMode : byte { Hidden, Billboard, SolidCube }

public enum ObjectTextureSource : byte { None, Element, ObjectM, Explo, Blupi, Blupi1, PhaseDependent }

public enum ObjectPlacementKind : byte { Null, Direct, Transient, Reserved }

public enum ObjectSemanticKind : byte
{
    Null,
    Lift,
    Enemy,
    Collectible,
    Pickup,
    StaticObstacle,
    Projectile,
    Effect,
    MovingLevelObject,
    Avatar,
    Reserved,
}

public enum GenericContactHazardFeedback : byte { Small, Big }

public enum LiftConveyorDirection : byte { None, PositiveX, NegativeX }

public sealed class ObjectDefinition
{
    public ObjectType Type;
    public ObjectRenderMode RenderMode = ObjectRenderMode.Billboard;
    public ObjectTextureSource TextureSource = ObjectTextureSource.Element;
    public ObjectPlacementKind PlacementKind = ObjectPlacementKind.Reserved;
    public ObjectSemanticKind SemanticKind = ObjectSemanticKind.Reserved;
    public LiftConveyorDirection LiftConveyorDirection = LiftConveyorDirection.None;
    public bool MobileWorldSupported;
    public bool PatrolMotion;
    public bool DynamiteDestructible;
    public bool GenericContactHazard;
    public GenericContactHazardFeedback GenericContactHazardFeedback = GenericContactHazardFeedback.Small;
    public bool GenericContactHazardCrouchImmune;
    public bool BalloonPoppableHazard;
    public bool StandardPickupTouch;
    public bool SmallEnemy;
    public bool LethalDecorContactHazard;
    public bool LevelExit;
    // The original's per-type patrol timing (its editor's values, uniform over every record of its worlds;
    // BD-0016): 20 Hz ticks a cell along the path's longer axis, there and back, and the rest at each end.
    // 0 ticks a cell: no fixed timing (lifts vary).
    public ushort PatrolTicksPerCell;
    public ushort PatrolRestTicks;
}

public struct ResolvedObjectVisual
{
    public ObjectDefinition Definition;
    public ObjectRenderMode RenderMode;
    public ObjectTextureSource TextureSource;
    public int Icon;
    public bool Visible;
}

/// <summary>The one table of the MoveObject types: how each looks, how it is placed and what it does.</summary>
public sealed class ObjectDefinitionRegistry
{
    public const int MaxObjectType = 203;
    public const int DefinitionCount = MaxObjectType + 1;

    public static readonly ObjectDefinitionRegistry Instance = new();

    private readonly ObjectDefinition[] definitions_ = new ObjectDefinition[DefinitionCount];
    private readonly ObjectDefinition unsupported_ = new();

    // For call sites that name the original's free functions.
    public static ObjectDefinition GetObjectDefinition(ObjectType type) => Instance.Get(type);
    public static bool IsSupportedObjectType(ObjectType type) => Instance.IsSupported(type);
    public static ResolvedObjectVisual ResolveObjectVisual(ObjectType type, int phase, ushort visualIconOverride = 0) =>
        Instance.Resolve(type, phase, visualIconOverride);

    private void ForTypes(int[] types, Action<ObjectDefinition> setter)
    {
        foreach (int raw in types)
            setter(definitions_[raw]);
    }

    private ObjectDefinitionRegistry()
    {
        unsupported_.RenderMode = ObjectRenderMode.Hidden;
        unsupported_.TextureSource = ObjectTextureSource.None;
        unsupported_.PlacementKind = ObjectPlacementKind.Reserved;
        unsupported_.SemanticKind = ObjectSemanticKind.Reserved;

        for (int raw = 0; raw < DefinitionCount; ++raw)
            definitions_[raw] = new ObjectDefinition { Type = (ObjectType)raw };

        var nullDefinition = definitions_[0];
        nullDefinition.RenderMode = ObjectRenderMode.Hidden;
        nullDefinition.TextureSource = ObjectTextureSource.None;
        nullDefinition.PlacementKind = ObjectPlacementKind.Null;
        nullDefinition.SemanticKind = ObjectSemanticKind.Null;

        ForTypes([
            1, 2, 3, 4, 5, 6, 7, 12, 13, 16, 17, 18, 19, 20, 21, 24, 25, 26,
            28, 29, 30, 31, 32, 33, 40, 44, 46, 47, 48, 49, 50, 51, 54, 55,
            96, 97, 200, 201, 202, 203
        ], definition => definition.PlacementKind = ObjectPlacementKind.Direct);

        // Types encountered in the 78 reference mobile-eggbert worlds.
        // This is deliberately separate from editor placeability: the
        // editor also exposes confirmed types not present in those files.
        ForTypes([
            1, 2, 3, 4, 5, 6, 7, 12, 13, 16, 17, 19, 20, 21, 24, 25, 26, 30,
            32, 33, 40, 44, 46, 47, 49, 50, 51, 54, 55, 96
        ], definition => definition.MobileWorldSupported = true);

        ForTypes([2, 3, 4, 20, 32, 33, 44, 54], definition => definition.PatrolMotion = true);

        // BD-0016 (the owner's OR-0005: creatures too fast): type -> ticks a cell, rest ticks.
        // The same table drives tools/worldkit.py's CREATURE_TIMING; type 54's 200-tick rest is
        // 152 at load (Decor::Read, WorldRuntime).
        (int Type, ushort TicksPerCell, ushort RestTicks)[] patrolTimings =
        [
            (4, 30, 20), (16, 10, 0), (17, 15, 47), (20, 8, 8), (32, 8, 25), (33, 10, 23), (44, 6, 4), (54, 20, 200),
        ];
        foreach (var timing in patrolTimings)
        {
            definitions_[timing.Type].PatrolTicksPerCell = timing.TicksPerCell;
            definitions_[timing.Type].PatrolRestTicks = timing.RestTicks;
        }

        // Declarative runtime capabilities. These are intentionally not a
        // general behavior-dispatch table: they only replace exact membership
        // checks whose members receive identical treatment at their call site.
        ForTypes([
            2, 3, 4, 6, 12, 13, 16, 17, 18, 19, 20, 24, 25, 26, 28, 30,
            32, 33, 34, 40, 44, 46, 52, 54, 96, 97, 200, 201, 202, 203
        ], definition => definition.DynamiteDestructible = true);
        ForTypes([2, 3, 4, 16, 17, 20, 96, 97], definition => definition.GenericContactHazard = true);
        ForTypes([17, 20], definition => definition.GenericContactHazardFeedback = GenericContactHazardFeedback.Big);
        definitions_[3].GenericContactHazardCrouchImmune = true;
        ForTypes([3, 16, 96, 97], definition => definition.BalloonPoppableHazard = true);
        ForTypes([5, 6, 7, 21, 25, 26, 29, 30, 31, 40, 49, 50,
                51, 55], definition => definition.StandardPickupTouch = true);
        ForTypes([4, 32, 33], definition => definition.SmallEnemy = true);
        ForTypes([201, 202, 203], definition => definition.LethalDecorContactHazard = true);
        ForTypes([7, 21], definition => definition.LevelExit = true);

        ForTypes([
            8, 9, 10, 11, 14, 15, 22, 23, 27, 34, 35, 36, 37, 38, 39, 41,
            42, 52, 53, 56, 57, 58, 90, 91, 92, 93, 98, 99, 100
        ], definition => definition.PlacementKind = ObjectPlacementKind.Transient);

        ForTypes([1, 47, 48], definition => definition.SemanticKind = ObjectSemanticKind.Lift);
        definitions_[47].LiftConveyorDirection = LiftConveyorDirection.PositiveX;
        definitions_[48].LiftConveyorDirection = LiftConveyorDirection.NegativeX;
        ForTypes([2, 3, 4, 16, 17, 18, 20, 32, 33, 44, 54, 96, 97], definition => definition.SemanticKind = ObjectSemanticKind.Enemy);
        ForTypes([5, 6, 7, 21, 49, 50, 51], definition => definition.SemanticKind = ObjectSemanticKind.Collectible);
        ForTypes([13, 19, 24, 25, 26, 28, 29, 30, 31, 40, 46, 55], definition => definition.SemanticKind = ObjectSemanticKind.Pickup);
        definitions_[12].SemanticKind = ObjectSemanticKind.StaticObstacle;
        definitions_[23].SemanticKind = ObjectSemanticKind.Projectile;
        ForTypes([
            8, 9, 10, 11, 14, 15, 34, 35, 36, 37, 38, 39, 41, 42, 53, 57,
            58, 90, 91, 92, 93, 98, 99, 100
        ], definition => definition.SemanticKind = ObjectSemanticKind.Effect);
        ForTypes([22, 27, 52, 56], definition => definition.SemanticKind = ObjectSemanticKind.MovingLevelObject);
        ForTypes([200, 201, 202, 203], definition => definition.SemanticKind = ObjectSemanticKind.Avatar);

        ForTypes([1, 12, 47, 48], definition =>
        {
            definition.RenderMode = ObjectRenderMode.SolidCube;
            definition.TextureSource = ObjectTextureSource.ObjectM;
        });

        ForTypes([14, 15, 31, 35, 52], definition => definition.TextureSource = ObjectTextureSource.ObjectM);

        ForTypes([8, 9, 10, 11, 53, 90, 91, 92, 93, 98, 99, 100], definition => definition.TextureSource = ObjectTextureSource.Explo);

        definitions_[200].TextureSource = ObjectTextureSource.Blupi;
        // The enemy Blupis too: the world files give them channels 11-13, all blupi1.png
        // (Pixmap.cpp:717-719; OR-0063). On element.png their icons were the bulldozer, the
        // mines, the angel, the slime and the dynamite.
        ForTypes([32, 33, 201, 202, 203], definition => definition.TextureSource = ObjectTextureSource.Blupi1);
        definitions_[38].TextureSource = ObjectTextureSource.PhaseDependent;
    }

    public ObjectDefinition Get(ObjectType type)
    {
        return IsSupported(type)
            ? definitions_[(int)type]
            : unsupported_;
    }

    public bool IsSupported(ObjectType type)
    {
        return (int)type <= MaxObjectType;
    }

    public ResolvedObjectVisual Resolve(ObjectType type, int phase, ushort visualIconOverride = 0)
    {
        var definition = Get(type);
        ResolvedObjectVisual visual = new();
        visual.Definition = definition;
        visual.RenderMode = definition.RenderMode;
        visual.TextureSource = definition.TextureSource;
        visual.Icon = visualIconOverride != 0
            ? (int)(visualIconOverride)
            : ResolveObjectIconFrame(type, phase);

        if (visualIconOverride != 0)
        {
            visual.TextureSource = ObjectTextureSource.ObjectM;
        }
        else if (definition.TextureSource == ObjectTextureSource.PhaseDependent)
        {
            int normalizedPhase = ((phase % 90) + 90) % 90;
            visual.TextureSource = normalizedPhase < 30
                ? ObjectTextureSource.Blupi1
                : ObjectTextureSource.Element;
        }

        visual.Visible = visual.RenderMode != ObjectRenderMode.Hidden && visual.Icon >= 0;
        return visual;
    }
}
