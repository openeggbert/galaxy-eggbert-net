using System;
using System.Collections.Generic;

namespace GalaxyEggbert.Game;

public static class TileSheets
{
    // How a terrain tile's own texels cover it (2026-10-26). object-m.png is a sheet of 2D
    // sprites, and many tiles are a shape on clear texels: doors, treasure doors, pillars,
    // girders, bars, balustrades, the flat-plate decor, cobwebs. Drawn opaque as a cube or a
    // plate they showed black wherever the sprite is clear. The terrain renderer sends each
    // non-animated tile to the pass its texels call for.
    public enum TileCoverage : byte
    {
        Opaque,      // under a quarter clear: drawn as it is (the gaps of a stone wall read as mortar,
        // where holes would let the camera see through the wall)
        Cutout,      // a hard-edged sprite: the clear texels are cut away (alpha test), the rest opaque
        Translucent, // mostly faint texels (cobwebs, splashes): a cut would lose them, so alpha-blended
    }

    // Texels with alpha below this are clear: the cutout pass discards them.
    public const int kCutoutReferenceAlpha = 128;

    public struct TileAlphaCounts
    {
        public int Clear; // alpha < kCutoutReferenceAlpha
        public int Faint; // 0 < alpha < kCutoutReferenceAlpha (counted in clear as well)
        public int Solid; // alpha >= kCutoutReferenceAlpha
    }

    public static TileCoverage ClassifyTileCoverage(TileAlphaCounts counts)
    {
        int total = counts.Clear + counts.Solid;
        if (total == 0 || counts.Clear * 4 < total)
        {
            return TileCoverage.Opaque;
        }
        return counts.Faint > counts.Solid ? TileCoverage.Translucent : TileCoverage.Cutout;
    }

    // Classifies every icon of a sheet laid out as object-m.png (BlockTypes.hpp: kTileSize
    // texels with a kSheetGap-texel gap before each), from its alpha channel: one byte per
    // texel, row by row, width * height bytes. Icons that do not fit the sheet are left out.
    public static List<TileCoverage> ClassifyTileSheet(byte[]? alpha, int width, int height, int scale = 1)
    {
        List<TileCoverage> coverage = new();
        if (alpha == null || width <= 0 || height <= 0)
        {
            return coverage;
        }
        int kTileSize = BlockTypes.TileSize * scale;
        int kSheetGap = BlockTypes.SheetGap * scale;
        int kPitch = kTileSize + kSheetGap;
        int columns = width / kTileSize;
        int rows = height / kTileSize;
        for (int row = 0; row < rows; ++row)
        {
            for (int column = 0; column < columns; ++column)
            {
                int x0 = kSheetGap + column * kPitch;
                int y0 = kSheetGap + row * kPitch;
                if (x0 + kTileSize > width || y0 + kTileSize > height)
                {
                    return coverage;
                }
                TileAlphaCounts counts = new();
                for (int y = y0; y < y0 + kTileSize; ++y)
                {
                    for (int x = x0; x < x0 + kTileSize; ++x)
                    {
                        int a = alpha[y * width + x];
                        if (a >= kCutoutReferenceAlpha)
                        {
                            ++counts.Solid;
                        }
                        else
                        {
                            ++counts.Clear;
                            counts.Faint += a > 0 ? 1 : 0;
                        }
                    }
                }
                coverage.Add(ClassifyTileCoverage(counts));
            }
        }
        return coverage;
    }

    // Tiles whose clear texels are holes to see through, though under a quarter of them is clear: the
    // cheese with holes 339 (owner 2026-11-04, Q-010: see-through holes). Drawn as a cutout, so its
    // neighbours' faces stay and a hole shows what lies behind; left out of the clear-texel fill.
    public static readonly int[] kSeeThroughTiles = [339];
    public static void MarkSeeThroughTiles(List<TileCoverage> coverage)
    {
        foreach (int icon in kSeeThroughTiles)
        {
            if (icon >= 0 && icon < coverage.Count)
            {
                coverage[icon] = TileCoverage.Cutout;
            }
        }
    }

    // The clear texels of the tiles drawn opaque take the colour of the solid texels round them
    // (2026-11-03, the second play pass). Those tiles (under a quarter clear) are drawn as they are,
    // the alpha ignored, so their clear texels showed whatever colour the sheet stores there -- mostly
    // black: black slashes on the slime edge pieces (347-363), slits in the brick edge pieces (262,
    // 263, 283), dots in the cheese with holes (339). In the original's 2D the backdrop showed
    // through them; on a 3D cube the nearest colour of the tile itself is the closest to that. Each
    // clear texel takes the mean of its solid (or already filled) 8 neighbours within the same tile,
    // ring by ring inward, and becomes solid (the terrain's opaque pass draws with the blend state
    // the frame left, so a clear texel let the black behind the face show through). Only tiles
    // classified opaque are touched: the cutout and blended ones keep their shapes; their texels all
    // end wholly opaque. `rgba`: 4 bytes a texel, row by row, the sheet as ClassifyTileSheet's.
    public static void FillOpaqueTilesClearTexels(byte[]? rgba, int width, int height, List<TileCoverage> coverage, int scale = 1)
    {
        if (rgba == null || width <= 0 || height <= 0)
        {
            return;
        }
        int kTileSize = BlockTypes.TileSize * scale;
        int kSheetGap = BlockTypes.SheetGap * scale;
        int kPitch = kTileSize + kSheetGap;
        int columns = width / kTileSize;
        var filled = new byte[kTileSize * kTileSize];
        var next = new byte[kTileSize * kTileSize];
        for (int icon = 0; icon < coverage.Count; ++icon)
        {
            if (coverage[icon] != TileCoverage.Opaque || columns <= 0)
            {
                continue;
            }
            int x0 = kSheetGap + (icon % columns) * kPitch;
            int y0 = kSheetGap + (icon / columns) * kPitch;
            if (x0 + kTileSize > width || y0 + kTileSize > height)
            {
                continue;
            }
            int At(int x, int y) => ((y0 + y) * width + (x0 + x)) * 4;
            int clear = 0;
            for (int y = 0; y < kTileSize; ++y)
            {
                for (int x = 0; x < kTileSize; ++x)
                {
                    bool solid = rgba[At(x, y) + 3] >= kCutoutReferenceAlpha;
                    filled[y * kTileSize + x] = (byte)(solid ? 1 : 0);
                    clear += solid ? 0 : 1;
                }
            }
            while (clear > 0)
            {
                filled.CopyTo(next, 0);
                int done = 0;
                for (int y = 0; y < kTileSize; ++y)
                {
                    for (int x = 0; x < kTileSize; ++x)
                    {
                        if (filled[y * kTileSize + x] != 0)
                        {
                            continue;
                        }
                        int red = 0, green = 0, blue = 0;
                        int count = 0;
                        for (int dy = -1; dy <= 1; ++dy)
                        {
                            for (int dx = -1; dx <= 1; ++dx)
                            {
                                int nx = x + dx, ny = y + dy;
                                if ((dx == 0 && dy == 0) || nx < 0 || ny < 0 || nx >= kTileSize || ny >= kTileSize ||
                                    filled[ny * kTileSize + nx] == 0)
                                {
                                    continue;
                                }
                                int n = At(nx, ny);
                                red += rgba[n];
                                green += rgba[n + 1];
                                blue += rgba[n + 2];
                                ++count;
                            }
                        }
                        if (count > 0)
                        {
                            int texel = At(x, y);
                            rgba[texel] = (byte)(red / count);
                            rgba[texel + 1] = (byte)(green / count);
                            rgba[texel + 2] = (byte)(blue / count);
                            rgba[texel + 3] = 255;
                            next[y * kTileSize + x] = 1;
                            ++done;
                        }
                    }
                }
                if (done == 0)
                {
                    break; // a tile with no solid texel at all
                }
                (filled, next) = (next, filled);
                clear -= done;
            }
            // And every texel wholly opaque (2026-11-10, the owner's report: light lines round every
            // cell of a wall with the 2x textures): a sheet rendered with a soft mask (the 2x one) has
            // its opaque tiles' edges at alpha 140-250, which blended the light behind into them.
            for (int y = 0; y < kTileSize; ++y)
            {
                for (int x = 0; x < kTileSize; ++x)
                {
                    rgba[At(x, y) + 3] = 255;
                }
            }
        }
    }

    // The brick wall's edge pieces (262, 263, 283) where they are whole cubes (Q-011, the owner
    // 2026-11-09: whole bricks except at a wall's open end, BrickEdges.hpp): their clear texels take
    // the whole brick 261's texel at the same place, so the bricks run on to the tile's edge (the
    // mean of the texels round them, FillOpaqueTilesClearTexels(), made pale bands of mortar colour
    // in the walls the worlds scatter them in). Call before FillOpaqueTilesClearTexels(); the same
    // sheet layout.
    public const int kWholeBrick = 261;
    public static readonly int[] kBrickEdgePieces = [262, 263, 283];
    public static void FillBrickEdgesFromWholeBrick(byte[]? rgba, int width, int height, int scale = 1)
    {
        if (rgba == null || width <= 0 || height <= 0) return;
        int kTileSize = BlockTypes.TileSize * scale;
        int kSheetGap = BlockTypes.SheetGap * scale;
        int kPitch = kTileSize + kSheetGap;
        int columns = width / kTileSize;
        if (columns <= 0) return;
        bool Origin(int icon, out int x0, out int y0)
        {
            x0 = kSheetGap + (icon % columns) * kPitch;
            y0 = kSheetGap + (icon / columns) * kPitch;
            return x0 + kTileSize <= width && y0 + kTileSize <= height;
        }
        if (!Origin(kWholeBrick, out int sx, out int sy)) return;
        foreach (int icon in kBrickEdgePieces)
        {
            if (!Origin(icon, out int x0, out int y0)) continue;
            for (int y = 0; y < kTileSize; ++y)
            {
                for (int x = 0; x < kTileSize; ++x)
                {
                    int texel = ((y0 + y) * width + (x0 + x)) * 4;
                    int whole = ((sy + y) * width + (sx + x)) * 4;
                    if (rgba[texel + 3] >= kCutoutReferenceAlpha || rgba[whole + 3] < kCutoutReferenceAlpha) continue;
                    for (int k = 0; k < 4; ++k) rgba[texel + k] = rgba[whole + k];
                }
            }
        }
    }

    // An icon's coverage; Opaque for an icon the table does not have (no sheet classified).
    public static TileCoverage CoverageOf(List<TileCoverage> coverage, int icon)
    {
        return icon >= 0 && icon < coverage.Count ? coverage[icon]
            : TileCoverage.Opaque;
    }
}
