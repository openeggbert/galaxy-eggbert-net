using System;

namespace GalaxyEggbert.Game;

/// <summary>The shape of Blupi burnt by an explosion: how high and wide he is still.</summary>
public readonly record struct CharredShape(bool Charred, float Height, float Spread, bool Smokes)
{
    public static readonly CharredShape None = new(false, 1.0f, 1.0f, false);
    public const int kCharredSmokeRows = 47;
    public const float kCharredSmokeBottomPixels = 60.0f - kCharredSmokeRows;

    public static CharredShape OfIcon(int elementIcon) => elementIcon switch
    {
        40 or 41 => new(true, 1.0f, 1.0f, false),
        42 => new(true, 0.80f, 1.0f, false),
        43 => new(true, 0.67f, 1.0f, false),
        44 => new(true, 0.43f, 1.0f, false),
        45 => new(true, 0.20f, 1.22f, false),
        46 or 47 => new(true, 0.24f, 1.27f, true),
        _ => None,
    };
}

/// <summary>The enemy Blupis (in a helicopter, in a tank): their colours and how they stand on their way.</summary>
public static class EnemyBlupi
{
    /// <summary>Turns a colour's hue by 25 degrees of 60ths, as the original's blupi1 sheet has it.</summary>
    public static void Recolor(ref byte r, ref byte g, ref byte b)
    {
        float rf = r / 255.0f;
        float gf = g / 255.0f;
        float bf = b / 255.0f;
        float max = Std.Max(rf, Std.Max(gf, bf));
        float min = Std.Min(rf, Std.Min(gf, bf));
        float delta = max - min;
        if (delta <= 0.0f) return;
        float hue = max == rf ? Std.Fmod((gf - bf) / delta + 6.0f, 6.0f) : max == gf ? (bf - rf) / delta + 2.0f : (rf - gf) / delta + 4.0f;
        hue = Std.Fmod(hue + 25.0f / 60.0f, 6.0f);
        float chroma = delta;
        float x = chroma * (1.0f - MathF.Abs(Std.Fmod(hue, 2.0f) - 1.0f));
        var (r1, g1, b1) = (int)hue switch
        {
            0 => (chroma, x, 0.0f),
            1 => (x, chroma, 0.0f),
            2 => (0.0f, chroma, x),
            3 => (0.0f, x, chroma),
            4 => (x, 0.0f, chroma),
            _ => (chroma, 0.0f, x),
        };
        byte Channel(float value) => (byte)Std.Lround(Std.Min(1.0f, value + min) * 255.0f);
        r = Channel(r1);
        g = Channel(g1);
        b = Channel(b1);
    }

    /// <summary>The clip, its time in ticks, and how far he is turned toward the end of his way (0..1).</summary>
    public readonly record struct Pose(string Clip, float ClipTicks, float TowardEnd);

    public static Pose Resolve(bool tank, int patrolStep, float patrolTimeTicks)
    {
        float t = patrolTimeTicks < 0.0f ? 0.0f : patrolTimeTicks;
        if (patrolStep is not (1 or 3)) return new(tank ? "MarchTank" : "MarchHelico", t, patrolStep == 4 ? 0.0f : 1.0f);
        string clip;
        float clipTicks, turned;
        if (!tank)
        {
            float k = Std.Fmod(t, 26.0f);
            turned = Std.Min(1.0f, (k + 1.0f) / 11.0f);
            (clip, clipTicks) = k < 12.0f ? ("MarchHelico", t) : ("HelicoGlu", k - 12.0f);
        }
        else
        {
            float k = Std.Fmod(t, 24.0f);
            (clip, clipTicks) = k is >= 2.0f and < 6.0f ? ("FireTank", k - 2.0f) : k >= 20.0f ? ("FireTank", k - 20.0f) : ("MarchTank", 0.0f);
            turned = k < 6.0f ? 0.0f : Std.Min(1.0f, (k - 6.0f) / 11.0f);
        }
        return new(clip, clipTicks, patrolStep == 1 ? turned : 1.0f - turned);
    }
}
