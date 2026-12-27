namespace GalaxyEggbert.Game;

/// <summary>The lava pool's surface, shared by its mesh and the collision. The heights are LavaSurfaceData.cs's,
/// fractions of a cell above its bottom.</summary>
public static partial class LavaHeight
{
    public static float LavaSurfaceHeight(int frame, float u, float w)
    {
        float gx = Std.Clamp(u, 0.0f, 1.0f) * (kLavaGridX - 1);
        float gz = Std.Clamp(w, 0.0f, 1.0f) * (kLavaGridZ - 1);
        int x0 = Std.Min((int)gx, kLavaGridX - 2);
        int z0 = Std.Min((int)gz, kLavaGridZ - 2);
        float fx = gx - x0, fz = gz - z0;
        int f = Std.Clamp(frame, 0, kLavaFrames - 1);
        return (kLavaHeights[f, z0, x0] * (1 - fx) + kLavaHeights[f, z0, x0 + 1] * fx) * (1 - fz) +
               (kLavaHeights[f, z0 + 1, x0] * (1 - fx) + kLavaHeights[f, z0 + 1, x0 + 1] * fx) * fz;
    }
}
