using System;

namespace GalaxyEggbert.Game;

/// <summary>How far the nearest objective is and which way: the target minus the player, world axes.</summary>
public record struct ObjectiveHint(float Distance, float Dx, float Dy, float Dz);

public struct CompassArrows
{
    public char Turn = '|';
    public char Height = '-';

    public CompassArrows() { }
}

public static class ObjectiveCompass
{
    // Blupi faces (sin(yaw), -cos(yaw)); increasing yaw turns him to his right.
    // A small dead zone shows stable alignment bars instead of flickering arrows.
    public static CompassArrows ObjectiveCompassArrows(ObjectiveHint target, float yaw)
    {
        CompassArrows arrows = new();
        if (target.Dy > .1f) arrows.Height = '^';
        else if (target.Dy < -.1f) arrows.Height = 'v';
        if (Std.Hypot(target.Dx, target.Dz) > .1f && float.IsFinite(yaw))
        {
            float pi = MathF.PI;
            float turn = MathF.IEEERemainder(MathF.Atan2(target.Dx, -target.Dz) - yaw, 2*pi);
            if (MathF.Abs(turn) > pi/60) // three degrees
                arrows.Turn = MathF.Abs(MathF.Abs(turn)-pi) < .00001f || turn > 0 ? '>' : '<';
        }
        return arrows;
    }
}
