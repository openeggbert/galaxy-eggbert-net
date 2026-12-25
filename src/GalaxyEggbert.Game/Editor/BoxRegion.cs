using System;

namespace GalaxyEggbert.Editor;

/// <summary>A box of cells, both corners inside.</summary>
public record struct BoxRegion(ushort MinX, ushort MinY, ushort MinZ, ushort MaxX, ushort MaxY, ushort MaxZ)
{
    /// <summary>The box between two corners given in any order, kept inside the world.</summary>
    public static BoxRegion NormalizeAndClamp(int x0, int y0, int z0, int x1, int y1, int z1, int blocksPerAxis)
    {
        ushort Axis(int value) => (ushort)Math.Clamp(value, 0, blocksPerAxis - 1);
        return new BoxRegion(Axis(Math.Min(x0, x1)), Axis(Math.Min(y0, y1)), Axis(Math.Min(z0, z1)),
            Axis(Math.Max(x0, x1)), Axis(Math.Max(y0, y1)), Axis(Math.Max(z0, z1)));
    }
}
