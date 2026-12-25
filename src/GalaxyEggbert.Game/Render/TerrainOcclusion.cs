using System.Collections.Generic;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

/// <summary>Which blocks hide the faces of those beside them.</summary>
public static class TerrainOcclusion
{
    // 0 not known yet, 1 closed, -1 open (a tile's answer never changes; two threads may both work it out).
    private static readonly sbyte[] closed_ = new sbyte[BlockDefinitionRegistry.DefinitionCount];
    private static readonly sbyte[] closedFace_ = new sbyte[BlockDefinitionRegistry.DefinitionCount * 6];

    public static bool IsTerrainOccluder(Block block, List<TileCoverage> coverage)
    {
        if (block.IsAir || block.Type == BlockTypes.FlightBarrier) return false;
        var d = GetBlockDefinition(block.Type);
        var anim = GetBlockDefinition(d.Animation.BaseIcon);
        if (anim.Water || anim.Animation.IsAnimated || d.AlphaBlend) return false;
        if (d.RenderMode != BlockRenderMode.Air && d.RenderMode != BlockRenderMode.UniformCube)
        {
            if (d.RenderMode != BlockRenderMode.DirectionalCube) return false;
            ref sbyte known = ref closed_[d.Type];
            if (known == 0) known = (sbyte)(IsClosedDirectionalCube(d.Type) ? 1 : -1);
            if (known < 0) return false;
        }
        return CoverageOf(coverage, block.Type) == TileCoverage.Opaque;
    }

    /// <summary>The same for one face alone (a cube open elsewhere may still close this side).</summary>
    public static bool IsTerrainOccluderFace(Block block, List<TileCoverage> coverage, int face)
    {
        if (IsTerrainOccluder(block, coverage)) return true;
        if (block.IsAir || block.Type == BlockTypes.FlightBarrier || face < 0 || face >= 6) return false;
        var d = GetBlockDefinition(block.Type);
        var anim = GetBlockDefinition(d.Animation.BaseIcon);
        if (anim.Water || anim.Animation.IsAnimated || d.AlphaBlend || d.RenderMode != BlockRenderMode.DirectionalCube ||
            CoverageOf(coverage, block.Type) != TileCoverage.Opaque) return false;
        ref sbyte known = ref closedFace_[d.Type * 6 + face];
        if (known == 0) known = (sbyte)(DirectionalCubeFaceClosed(d.Type, face) ? 1 : -1);
        return known > 0;
    }
}
