using GalaxyEggbert.Def;

namespace GalaxyEggbert.Game;

/// <summary>
/// One moving or interactive object of the running world. Y is the centre of the occupied voxel cell: a
/// ground object above a Y = 0 floor has Y = 1. A class, for the simulation changes it in place; where the
/// original copies one, this uses <see cref="Clone"/> or <see cref="CopyFrom"/>.
/// </summary>
public sealed class MobileObjSpec
{
    public ObjectType Type;
    // An object-m.png tile carried by the .vwr record's variants; zero keeps the icon of the type and phase.
    public ushort VisualIcon;
    public float PosStartX, PosStartY, PosStartZ;
    public float PosEndX, PosEndY, PosEndZ;
    public float Speed = 1.5f;

    // The object's own animation ticks, at the original's 20 Hz.
    public float Phase;

    // Where it is now; posStart and posEnd are its path. Not active: collected, destroyed or a free slot.
    public float CurrentX, CurrentY, CurrentZ;
    public bool Active = true;

    // The shared patrol timing (Decor::MoveObjectStepLine), in 20 Hz ticks.
    public float StepAdvanceTicks = 60.0f;
    public float StepRecedeTicks = 60.0f;
    public float TimeStopStartTicks = 40.0f;
    public float TimeStopEndTicks = 40.0f;
    // 1 = rest at the start, 2 = advance, 3 = rest at the end, 4 = recede.
    public int PatrolStep = 1;
    public float PatrolTime;

    // A shot of Blupi's own tank or helicopter: it does not hurt him.
    public bool FiredByBlupi;

    public MobileObjSpec Clone() => (MobileObjSpec)MemberwiseClone();

    public void CopyFrom(MobileObjSpec other)
    {
        Type = other.Type;
        VisualIcon = other.VisualIcon;
        PosStartX = other.PosStartX; PosStartY = other.PosStartY; PosStartZ = other.PosStartZ;
        PosEndX = other.PosEndX; PosEndY = other.PosEndY; PosEndZ = other.PosEndZ;
        Speed = other.Speed;
        Phase = other.Phase;
        CurrentX = other.CurrentX; CurrentY = other.CurrentY; CurrentZ = other.CurrentZ;
        Active = other.Active;
        StepAdvanceTicks = other.StepAdvanceTicks;
        StepRecedeTicks = other.StepRecedeTicks;
        TimeStopStartTicks = other.TimeStopStartTicks;
        TimeStopEndTicks = other.TimeStopEndTicks;
        PatrolStep = other.PatrolStep;
        PatrolTime = other.PatrolTime;
        FiredByBlupi = other.FiredByBlupi;
    }
}

/// <summary>One BigDecor of the running world, in render coordinates.</summary>
public readonly record struct BigDecorSpec(float WorldX, float WorldY, float WorldZ, ushort Icon);
