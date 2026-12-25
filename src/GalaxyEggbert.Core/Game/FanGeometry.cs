using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

public static class FanGeometry
{
    public struct FanLocalPoint
    {
        public float X, Y, Z;

        public FanLocalPoint(float x = default, float y = default, float z = default)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }
    // Inverse of the fan model's roll and optional quarter turn around Y. Coordinates here
    // are render coordinates relative to the cell centre (controller feet are 0.5 higher).
    public static FanLocalPoint FanLocal(ushort @base, bool turned, float x, float y, float z)
    {
        if (turned)
        {
            float oldX = x;
            x = z;
            z = -oldX;
        }
        if (@base == BlockTypes.FanLeft)
            return new(y, -x, z);
        if (@base == BlockTypes.FanRight)
            return new(-y, x, z);
        if (@base == BlockTypes.FanDown)
            return new(-x, -y, z);
        return new(x, y, z);
    }

    // Bounds recovered from avatars3d/objects/fan_ventillo-h, from Decor/ventillo-h.rd4:
    // base (bone 1), motor (2), shaft (3), hub (4); the four blades (5-8) are separate.
    public static bool FanBodySolid(ushort @base, bool turned, float x, float y, float z)
    {
        var p = FanLocal(@base, turned, x, y, z);
        if (p.Y >= -.515f && p.Y <= -.237f && MathF.Abs(p.X) <= .515f && MathF.Abs(p.Z) <= .54f)
            return true;
        float r2 = (p.X + .011f) * (p.X + .011f) + (p.Z - .011f) * (p.Z - .011f);
        return (p.Y >= -.261f && p.Y <= -.17f && r2 <= .23f * .23f) ||
            (p.Y >= -.17f && p.Y <= .287f && r2 <= .092f * .092f) ||
            (p.Y >= .104f && p.Y <= .47f && r2 <= .183f * .183f);
    }

    public static bool FanRotorTouchesBody(ushort @base, bool turned, float x, float feetY, float z, float halfWidth, float height)
    {
        var p = FanLocal(@base, turned, x, feetY + height * .5f, z);
        bool side = @base == BlockTypes.FanLeft || @base == BlockTypes.FanRight;
        float ex = side ? height * .5f : halfWidth, ey = side ? halfWidth : height * .5f, ez = halfWidth;
        // Swept blade annulus: y .225..401, radial .19..50, from the four moving blade bones.
        // Neither the motor nor the safe top of the hub is part of this volume.
        if (p.Y + ey < .225f || p.Y - ey > .401f)
            return false;
        float ax = MathF.Abs(p.X + .011f), az = MathF.Abs(p.Z - .011f);
        float nearX = Std.Max(0.0f, ax - ex), nearZ = Std.Max(0.0f, az - ez);
        float farX = ax + ex, farZ = az + ez;
        return nearX * nearX + nearZ * nearZ < .50f * .50f - 1e-5f && farX * farX + farZ * farZ >= .19f * .19f;
    }
    // namespace GalaxyEggbert::Game
}
