using System;

namespace GalaxyEggbert.Editor;

/// <summary>Blupi's yellow in the colour of a player: the editor's starts and the players of a network game.</summary>
public static class PlayerStartRecolor
{
    private static readonly (int R, int G, int B)[] kBody = [(255, 255, 0), (255, 165, 23), (23, 199, 255), (23, 255, 31)];

    public static void RecolorPlayerStartPixel(PlayerStartColor color, ref byte r, ref byte g, ref byte b)
    {
        if (color == PlayerStartColor.Yellow || Math.Abs(r - g) > Math.Max(r, g) * .12f || b >= Math.Min(r, g) * .5f) return;
        int c = (int)color;
        if (c is < 1 or > 3) return;
        float chroma = Math.Max(r, g) - b;
        int white = b;
        r = (byte)Std.Lround(white + chroma * kBody[c].R / 255.0f);
        g = (byte)Std.Lround(white + chroma * kBody[c].G / 255.0f);
        b = (byte)Std.Lround(white + chroma * kBody[c].B / 255.0f);
    }
}
