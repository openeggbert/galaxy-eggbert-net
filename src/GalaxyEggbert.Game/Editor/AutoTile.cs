using System;
using System.Collections.Generic;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Editor;

/// <summary>The pieces with edges (rocks, wood, palace, hall): each takes the picture that fits its neighbours, as the original
/// game's editor does it (Decor::AdaptMid, AdaptBorder), with a neighbour of both horizontal axes.</summary>
public static class AutoTile
{
    public const int kEmpty = -1;

    // Rows of 16: a piece by the sides its neighbours close (1 up, 2 down, 4 left, 8 right).
    public static readonly short[] kAdaptDecor =
    [
        153, 147, 148, 146, 40,  151, 150, 144, 39,  152, 149, 145, 38,  36,  37,  35,
        153, 147, 148, 146, 40,  151, 150, 144, 39,  152, 149, 145, 38,  36,  37,  156,
        75,  75,  155, 155, 75,  75,  155, 155, 74,  74,  154, 154, 75,  75,  155, 155,
        157, 157, 157, 157, 109, 109, 109, 109, 108, 108, 108, 108, 107, 107, 107, 107,
        202, 202, 138, 138, 202, 202, 138, 138, 202, 202, 138, 138, 202, 202, 138, 138,
        283, 283, 283, 283, 262, 262, 262, 262, 263, 263, 263, 263, 261, 261, 261, 261,
        361, 359, 360, 352, 357, 353, 355, 349, 358, 354, 356, 350, 351, 347, 348, 341,
        387, 387, 386, 386, 394, 394, 392, 392, 395, 395, 393, 393, 397, 397, 396, 396,
        251, 254, 254, 254, 251, 258, 260, 258, 251, 257, 259, 257, 251, 250, 256, 250,
    ];
public static bool IsRightBorder(int neighbour, int centre, int dx, int dy)
    {
        var tail = () => {
            if ((neighbour < 386 || neighbour > 397) && neighbour != 400) return neighbour == 245;
            return true;
        };
        if (centre >= 386 && centre <= 397) return tail();
        if (centre == 245 || centre == 400) return tail();
        if (centre >= 250 && centre <= 260) return neighbour >= 250 && neighbour <= 260;
        int n = neighbour;
        switch (n)
        {
        case kEmpty:
        case 32:
        case 33:
        case 34:
            return false;
        case 68:
        case 92:
            return dy != -1;
        case 317:
            return dy != 1;
        case 19:
        case 21:
        case 25:
        case 26:
        case 28:
            return dy != 1;
        case 27:
            return dx == 0;
        case 45:
        case 46:
        case 47:
            return dy != 1;
        case 15:
        case 16:
        case 75:
        case 89:
        case 90:
        case 155:
            return !(dx == -1 || dy == 1);
        case 17:
        case 18:
        case 74:
        case 87:
        case 88:
        case 154:
            return !(dx == 1 || dy == 1);
        case 76:
        case 77:
        case 199:
        case 200:
            return dx == 0;
        default:
            break;
        }
        if (n >= 110 && n <= 125) return false;
        switch (n)
        {
        case 126:
            return dx == 1;
        case 129:
            return dx == -1;
        case 132:
            return dy == 1;
        case 135:
            return dy == -1;
        case 139:
        case 140:
        case 141:
        case 142:
        case 143:
            return false;
        case 138:
            return dy == -1;
        case 202:
            return false;
        case 107:
        case 108:
        case 109:
        case 157:
            return dx != 0;
        default:
            break;
        }
        if ((n >= 158 && n <= 181) || n == 309 || n == 310 || (n >= 410 && n <= 420)) return dy == 1;
        if (n == 182 || n == 183 || (n >= 334 && n <= 336) || (n >= 421 && n <= 440)) return dy != 0;
        if ((n >= 250 && n <= 260) || (n >= 264 && n <= 282) || n == 378 || n == 404) return false;
        return true;
    }

    public static int IconAt(World world, int x, int y, int z)
    {
        var block = world.GetBlock((ushort)x, (ushort)y,
                                        (ushort)z);
        return block.IsAir ? kEmpty : (int)block.Type;
    }

    public static bool InWorld(World world, int x, int y, int z)
    {
        int n = (int)world.BlocksPerAxis;
        return x >= 0 && y >= 0 && z >= 0 && x < n && y < n && z < n;
    }

    public static void Record(World world, int x, int y, int z, int icon, List<CellChange> changes)
    {
        var ux = (ushort)x;
        var uy = (ushort)y;
        var uz = (ushort)z;
        Block before = world.GetBlock(ux, uy, uz);
        Block after =
            icon == kEmpty ? Block.Air : Block.Make((ushort)icon);
        if (before == after) return;
        world.SetBlock(ux, uy, uz, after);
        for (int i = 0; i < changes.Count; ++i)
        {
            if (changes[i].X == ux && changes[i].Y == uy && changes[i].Z == uz)
            {
                changes[i] = changes[i] with { After = after };
                return;
            }
        }
        changes.Add(new CellChange(ux, uy, uz, before, after));
    }
    public static void AdaptMid(World world, int x, int y, int z, Func<int> next, List<CellChange> changes)
    {
        if (!InWorld(world, x, y, z)) return;
        int centre = IconAt(world, x, y, z);
        var border = (int nx, int ny, int nz, int dx, int dy) => {
            if (!InWorld(world, nx, ny, nz)) return true;
            return IsRightBorder(IconAt(world, nx, ny, nz), centre, dx, dy);
        };
        int mask = 15;
        if (!border(x, y - 1, z, 0, -1)) mask &= ~1;
        if (!border(x, y + 1, z, 0, 1)) mask &= ~2;
        if (!border(x + 1, y, z, -1, 0) && !border(x, y, z + 1, -1, 0)) mask &= ~4;
        if (!border(x - 1, y, z, 1, 0) && !border(x, y, z - 1, 1, 0)) mask &= ~8;
        int piece = centre;
        if (piece == 156) piece = 35;
        if (piece == 252 || piece == 253) piece = 251;
        if (piece == 255) piece = 254;
        if (piece == 362) piece = 347;
        if (piece == 363) piece = 348;
        if (piece >= 341 && piece <= 346) piece = 341;
        for (int i = 0; i < kAdaptDecor.Length; ++i)
        {
            if (piece != kAdaptDecor[i]) continue;
            int icon = kAdaptDecor[i / 16 * 16 + mask];
            var coin = () => { return next() % 2 == 0; };
            if (icon == 35 && coin()) icon = 156;
            if (icon == 251) icon = 251 + next() % 2;
            if (icon == 254 && coin()) icon = 255;
            if (icon == 347 && coin()) icon = 362;
            if (icon == 348 && coin()) icon = 363;
            if (icon == 341) icon = 341 + next() % 5;
            Record(world, x, y, z, icon, changes);
            return;
        }
    }
    public static void AdaptBorder(World world, int x, int y, int z, Func<int> next, List<CellChange> changes)
    {
        AdaptMid(world, x, y, z, next, changes);
        AdaptMid(world, x + 1, y, z, next, changes);
        AdaptMid(world, x - 1, y, z, next, changes);
        AdaptMid(world, x, y, z + 1, next, changes);
        AdaptMid(world, x, y, z - 1, next, changes);
        AdaptMid(world, x, y - 1, z, next, changes);
        AdaptMid(world, x, y + 1, z, next, changes);
        if (!InWorld(world, x, y, z)) return;
        int cy = y;
        int icon = IconAt(world, x, cy, z);
        if (icon == 304)
        {
            for (int i = 0; i < 4; ++i)
            {
                --cy;
                if (cy < 0) break;
                icon = IconAt(world, x, cy, z);
                if (icon != kEmpty) break;
                Record(world, x, cy, z, 305, changes);
            }
        }
        if (icon != kEmpty) return;
        for (int i = 0; i < 4; ++i)
        {
            --cy;
            if (cy < 0) break;
            if (IconAt(world, x, cy, z) != 305) break;
            Record(world, x, cy, z, kEmpty, changes);
        }
    }
}
