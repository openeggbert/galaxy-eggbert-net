using System;
using System.Collections.Generic;
using System.Linq;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

/// <summary>Where the effects' shadows fall and which lights shine.</summary>
public static class SceneEffectsLogic
{
    private const float kShadowReach = 10.0f;

    /// <summary>The top of the first solid block or water under a point; null when there is none within reach.</summary>
    public static float? GroundBelow(World world, float x, float fromY, float z, int centerX, int centerZ)
    {
        int n = world.BlocksPerAxis, gx = Std.Lround(x) + centerX, gz = Std.Lround(z) + centerZ;
        if (gx < 0 || gz < 0 || gx >= n || gz >= n || !float.IsFinite(fromY)) return null;
        int top = Std.Min(n - 1, (int)MathF.Floor(fromY - 0.5f + 0.05f));
        for (int gy = top; gy >= 0 && gy >= top - 12; --gy)
        {
            var definition = GetBlockDefinition(world.GetBlock((ushort)gx, (ushort)gy, (ushort)gz).Type);
            if (definition.CollisionMask != 0 || definition.Water) return gy + 0.5f;
        }
        return null;
    }

    /// <summary>The round shadow of what stands or flies there, moved away from the sun and paler with its height.</summary>
    public static SceneShadow? PlaceShadow(World world, float x, float feetY, float z, float radius, float darkness, bool model, int centerX, int centerZ)
    {
        if (GroundBelow(world, x, feetY, z, centerX, centerZ) is not { } under) return null;
        float height = Std.Max(0.0f, feetY - under);
        if (height >= kShadowReach) return null;
        float sx = x + kTerrainLight.DirectionX / -kTerrainLight.DirectionY * height;
        float sz = z + kTerrainLight.DirectionZ / -kTerrainLight.DirectionY * height;
        float ground = GroundBelow(world, sx, feetY, sz, centerX, centerZ) ?? under;
        float fade = 1.0f - height / kShadowReach;
        return new SceneShadow(new Vector3(sx, ground, sz), radius * (1.0f + height * 0.08f), darkness * fade * MathF.Sqrt(fade), model);
    }

    private static float Far(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    public static bool NearAnyLight(List<ScenePointLight> lights, Vector3 p, float within)
    {
        foreach (var light in lights)
        {
            float dx = light.Position.X - p.X, dy = light.Position.Y - p.Y, dz = light.Position.Z - p.Z;
            if (dx * dx + dy * dy + dz * dz < within * within) return true;
        }
        return false;
    }

    /// <summary>The lava cells that give a light: the nearest, some blocks apart.</summary>
    public static List<Vector3> PickLavaLightCells(List<Vector3> cells, Vector3 target, int count = 4, float spacing = 3.0f, float reach = 18.0f)
    {
        List<Vector3> chosen = [];
        foreach (var cell in cells.OrderBy(c => Far(c, target)))
        {
            if (chosen.Count >= count || Far(cell, target) > reach) break;
            bool apart = true;
            foreach (var c in chosen)
            {
                float dx = c.X - cell.X, dz = c.Z - cell.Z;
                apart &= !(dx * dx + dz * dz < spacing * spacing);
            }
            if (apart) chosen.Add(cell);
        }
        return chosen;
    }

    /// <summary>The strong lights first, then the weak, each the nearest first.</summary>
    public static void SelectSceneLights(List<ScenePointLight> lights, Vector3 target, List<ScenePointLight> strong, List<ScenePointLight> weak,
        int count, float reach = 30.0f)
    {
        lights.Clear();
        foreach (var list in (List<ScenePointLight>[])[strong, weak])
            foreach (var light in list.OrderBy(l => Far(l.Position, target)))
                if (lights.Count < count && Far(light.Position, target) < reach) lights.Add(light);
    }
}
