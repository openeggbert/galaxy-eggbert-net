using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

public static class TankShot
{
    public struct TankShotAim
    {
        public float Dx = 0, Dz = -1, Distance = 0;

        public TankShotAim() { }

        public TankShotAim(float dx = 0, float dz = -1, float distance = 0)
        {
            Dx = dx;
            Dz = dz;
            Distance = distance;
        }
    }

    // Raw grid origin, continuous tank yaw. Keep SearchAirDistance's blocker policy
    // and half-cell stand-off, using the editor's shared DDA for arbitrary headings.
    public static TankShotAim AimTankShot(World world, float x, float y, float z, float yaw)
    {
        TankShotAim aim = new(MathF.Sin(yaw), -MathF.Cos(yaw), 0);
        float range=float.PositiveInfinity;
        float edge=(float)(world.BlocksPerAxis)-.5f;
        void Limit(float origin, float direction)
        {
            if (direction>1e-6f) range=Std.Min(range,(edge-origin)/direction);
            else if (direction< -1e-6f) range=Std.Min(range,(-.5f-origin)/direction);
        }
        Limit(x,aim.Dx); Limit(z,aim.Dz);
        if (!(range>0) || !float.IsFinite(range)) return aim;
        var hit=GridRaycast.RaycastGrid(world.BlocksPerAxis,x,y,z,aim.Dx,0,aim.Dz,range,
            (int gx, int gy, int gz) => {
            var type=world.GetBlock((ushort)(gx),(ushort)(gy),
                (ushort)(gz)).Type;
            return BlockDefinitionRegistry.Instance.Get(type).CollisionMask==0xffff || type==BlockTypes.Temp;
        });
        aim.Distance=Std.Max(0.0f,(hit.Hit ? hit.Distance : range)-.5f);
        return aim;
    }
}
