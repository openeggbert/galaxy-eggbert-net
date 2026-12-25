using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>What Ultra's shaders light the world with.</summary>
public sealed class UltraSceneAssets
{
    /// <summary>The sky's picture, its levels ever softer.</summary>
    public Texture2D? Environment;
    public int EnvironmentLevels = 1;
    /// <summary>The sky's light by direction, as spherical harmonics.</summary>
    public Vector3[] Irradiance = new Vector3[9];
    public Texture2D? TerrainAlbedo, TerrainSurface, TerrainNormals, ScreenOcclusion;
}

/// <summary>How a surface throws the light back.</summary>
public record struct UltraSurface(float Roughness, float Metalness, float Specular)
{
    public UltraSurface() : this(0.55f, 0.0f, 1.0f)
    {
    }

    /// <summary>From a Ray Dream shader's highlight, shininess and reflection.</summary>
    public static UltraSurface FromRayDream(float highlight, float shininess, float reflection) => new(
        Std.Clamp(1.0f - Std.Clamp(shininess, 0.0f, 1.0f) * 0.85f, 0.12f, 0.95f), Std.Clamp(reflection * 1.2f, 0.0f, 1.0f),
        Std.Clamp(highlight * 2.0f, 0.0f, 2.0f));

    public static UltraSurface FromSpecularPower(float power) =>
        new() { Roughness = Std.Clamp(MathF.Sqrt(2.0f / (Std.Max(power, 1.0f) + 2.0f)), 0.12f, 0.95f) };
}

/// <summary>The world's background picture as a light: smaller and ever softer levels for the reflections, its irradiance for the light from
/// around.</summary>
public sealed class SkyEnvironment
{
    public int Width, Height;
    public readonly List<byte[]> Levels = [];
    public readonly Vector3[] Irradiance = new Vector3[9];

    private static float Luma(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
    private static Vector3 Mix(Vector3 a, Vector3 b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
    private static byte ToByte(float x) => (byte)Std.Lround(Std.Clamp(x, 0.0f, 1.0f) * 255.0f);

    private static Vector2 SkyUv(Vector3 d, float repeats)
    {
        const float kTwoPi = 6.28318530718f;
        float azimuth = MathF.Atan2(d.X, -d.Z);
        float elevation = MathF.Asin(Std.Clamp(d.Y, -1.0f, 1.0f));
        float wide = kTwoPi / Std.Max(1.0f, repeats);
        return new Vector2(azimuth / wide, 0.5f - elevation / (wide * 0.75f));
    }

    private static float[] ShBasis(Vector3 d) =>
    [
        0.282095f, 0.488603f * d.Y, 0.488603f * d.Z, 0.488603f * d.X, 1.092548f * d.X * d.Y, 1.092548f * d.Y * d.Z,
        0.315392f * (3.0f * d.Z * d.Z - 1.0f), 1.092548f * d.X * d.Z, 0.546274f * (d.X * d.X - d.Y * d.Y),
    ];

    private static Vector3 SampleWrapped(byte[] level, int w, int h, float u, float v)
    {
        float x = u * w - 0.5f;
        float y = Std.Clamp(v, 0.0f, 1.0f) * h - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        Vector3 Texel(int tx, int ty)
        {
            tx = (tx % w + w) % w;
            ty = Std.Clamp(ty, 0, h - 1);
            int at = (ty * w + tx) * 4;
            return new Vector3(level[at] / 255.0f, level[at + 1] / 255.0f, level[at + 2] / 255.0f);
        }
        return Mix(Mix(Texel(x0, y0), Texel(x0 + 1, y0), fx), Mix(Texel(x0, y0 + 1), Texel(x0 + 1, y0 + 1), fx), fy);
    }

    /// <param name="rgba">null: no picture, the haze's colour all round.</param>
    public static SkyEnvironment Build(byte[]? rgba, int w, int h, float repeats, Vector3 haze)
    {
        const int kWidth = 128, kHeight = 96;
        var sky = new SkyEnvironment { Width = kWidth, Height = kHeight };
        var level = new byte[kWidth * kHeight * 4];
        for (int y = 0; y < kHeight; ++y)
        {
            for (int x = 0; x < kWidth; ++x)
            {
                float r = haze.X, g = haze.Y, b = haze.Z;
                if (rgba != null && w > 0 && h > 0)
                {
                    int x0 = x * w / kWidth, x1 = Std.Max(x0 + 1, (x + 1) * w / kWidth);
                    int y0 = y * h / kHeight, y1 = Std.Max(y0 + 1, (y + 1) * h / kHeight);
                    double sr = 0.0, sg = 0.0, sb = 0.0;
                    for (int sy = y0; sy < y1; ++sy)
                    {
                        for (int sx = x0; sx < x1; ++sx)
                        {
                            int t = (sy * w + sx) * 4;
                            sr += rgba[t];
                            sg += rgba[t + 1];
                            sb += rgba[t + 2];
                        }
                    }
                    double n = (x1 - x0) * (y1 - y0) * 255.0;
                    r = (float)(sr / n);
                    g = (float)(sg / n);
                    b = (float)(sb / n);
                }
                int at = (y * kWidth + x) * 4;
                level[at] = ToByte(r);
                level[at + 1] = ToByte(g);
                level[at + 2] = ToByte(b);
                level[at + 3] = 255;
            }
        }
        int lw = kWidth, lh = kHeight;
        sky.Levels.Add(level);
        ReadOnlySpan<float> tent = [1.0f, 3.0f, 3.0f, 1.0f];
        Span<float> sum = stackalloc float[3];
        while (lw > 1 || lh > 1)
        {
            int nw = Std.Max(1, lw / 2), nh = Std.Max(1, lh / 2);
            var next = new byte[nw * nh * 4];
            var last = sky.Levels[^1];
            for (int y = 0; y < nh; ++y)
            {
                for (int x = 0; x < nw; ++x)
                {
                    sum.Clear();
                    float total = 0.0f;
                    for (int dy = 0; dy < 4; ++dy)
                    {
                        for (int dx = 0; dx < 4; ++dx)
                        {
                            int sx = ((x * 2 - 1 + dx) % lw + lw) % lw;
                            int sy = Std.Clamp(y * 2 - 1 + dy, 0, lh - 1);
                            float weight = tent[dx] * tent[dy];
                            int from = (sy * lw + sx) * 4;
                            for (int c = 0; c < 3; ++c) sum[c] += last[from + c] * weight;
                            total += weight;
                        }
                    }
                    int at = (y * nw + x) * 4;
                    for (int c = 0; c < 3; ++c) next[at + c] = (byte)Std.Lround(sum[c] / total);
                    next[at + 3] = 255;
                }
            }
            sky.Levels.Add(next);
            lw = nw;
            lh = nh;
        }
        const int kDirections = 512;
        var projected = new Vector3[9];
        var soft = sky.Levels[Std.Min(2, sky.Levels.Count - 1)];
        for (int i = 0; i < kDirections; ++i)
        {
            float z = 1.0f - (2.0f * i + 1.0f) / kDirections;
            float radius = MathF.Sqrt(Std.Max(0.0f, 1.0f - z * z));
            float angle = 2.39996323f * i;
            var d = new Vector3(radius * MathF.Cos(angle), z, radius * MathF.Sin(angle));
            var uv = SkyUv(d, repeats);
            var c = SampleWrapped(soft, kWidth >> 2, kHeight >> 2, uv.X, uv.Y);
            c = new Vector3(MathF.Pow(c.X, 2.2f), MathF.Pow(c.Y, 2.2f), MathF.Pow(c.Z, 2.2f));
            const float kSkyTint = 0.4f; // a sky lights less coloured than it looks
            float grey = Luma(c);
            c = Mix(new Vector3(grey, grey, grey), c, kSkyTint);
            var basis = ShBasis(d);
            for (int k = 0; k < 9; ++k)
            {
                float weight = basis[k] * (4.0f * 3.14159265f / kDirections);
                projected[k] = new Vector3(projected[k].X + c.X * weight, projected[k].Y + c.Y * weight, projected[k].Z + c.Z * weight);
            }
        }
        ReadOnlySpan<float> band = [1.0f, 2.0f / 3.0f, 2.0f / 3.0f, 2.0f / 3.0f, 0.25f, 0.25f, 0.25f, 0.25f, 0.25f];
        float mean = Luma(projected[0]) * 0.282095f;
        float scale = mean > 1e-5f ? kUltraAmbient / mean : 0.0f;
        for (int k = 0; k < 9; ++k)
        {
            float s = band[k] * scale;
            sky.Irradiance[k] = new Vector3(projected[k].X * s, projected[k].Y * s, projected[k].Z * s);
        }
        if (scale == 0.0f) sky.Irradiance[0] = new Vector3(kUltraAmbient / 0.282095f);
        return sky;
    }

    public const int kGradeTableSize = 32;

    /// <summary>The picture's grading of a world with this sky: a 32 x 32 x 32 table, its blue slices side by side.</summary>
    public static byte[] BuildGradeTable(Vector3 sky)
    {
        const int n = kGradeTableSize;
        var white = Vector3.One;
        var tint = white;
        float l0 = Luma(sky);
        if (l0 > 0.05f)
        {
            tint = Mix(white, new Vector3(sky.X / l0, sky.Y / l0, sky.Z / l0), 0.35f);
            float tl = Luma(tint);
            tint = new Vector3(tint.X / tl, tint.Y / tl, tint.Z / tl);
        }
        Vector3 cool = new(0.94f, 0.99f, 1.07f), warm = new(1.05f, 1.0f, 0.93f), world = Mix(white, tint, 0.06f);
        static float Curve(float x) => x + (x * x * (3.0f - 2.0f * x) - x) * 0.2f;
        var table = new byte[n * n * n * 4];
        for (int b = 0; b < n; ++b)
        {
            for (int g = 0; g < n; ++g)
            {
                for (int r = 0; r < n; ++r)
                {
                    var c = new Vector3(Curve((float)r / (n - 1)), Curve((float)g / (n - 1)), Curve((float)b / (n - 1)));
                    float l = Luma(c);
                    var shadow = Mix(white, cool, (1.0f - l) * (1.0f - l) * 0.3f);
                    var high = Mix(white, warm, l * l * 0.2f);
                    c = new Vector3(c.X * shadow.X * high.X * world.X, c.Y * shadow.Y * high.Y * world.Y, c.Z * shadow.Z * high.Z * world.Z);
                    float grey = Luma(c);
                    c = Mix(new Vector3(grey, grey, grey), c, 1.06f);
                    int at = (g * n * n + b * n + r) * 4;
                    table[at] = ToByte(c.X);
                    table[at + 1] = ToByte(c.Y);
                    table[at + 2] = ToByte(c.Z);
                    table[at + 3] = 255;
                }
            }
        }
        return table;
    }
}
