using System;
using System.Collections.Generic;
using System.Globalization;

namespace GalaxyEggbert;

/// <summary>The C++ standard library's functions the simulation was written with, with the same results to
/// the bit. Where .NET's own differ (Math.Min of zeros and NaN, rounding, hypot, text) these do not.</summary>
public static class Std
{
    public static float Min(float a, float b) => b < a ? b : a;
    public static float Max(float a, float b) => a < b ? b : a;
    public static int Min(int a, int b) => b < a ? b : a;
    public static int Max(int a, int b) => a < b ? b : a;
    public static uint Min(uint a, uint b) => b < a ? b : a;
    public static uint Max(uint a, uint b) => a < b ? b : a;
    public static float Clamp(float v, float lo, float hi) => v < lo ? lo : hi < v ? hi : v;
    public static int Clamp(int v, int lo, int hi) => v < lo ? lo : hi < v ? hi : v;
    public static int Abs(int v) => Math.Abs(v);
    public static float Abs(float v) => MathF.Abs(v);

    /// <summary>Half away from zero.</summary>
    public static int Lround(float v) => (int)MathF.Round(v, MidpointRounding.AwayFromZero);
    public static float Round(float v) => MathF.Round(v, MidpointRounding.AwayFromZero);
    public static float Fmod(float a, float b) => a % b;
    public static float CopySign(float a, float b) => MathF.CopySign(a, b);

    /// <summary>glibc's hypotf: through double.</summary>
    public static float Hypot(float x, float y) => (float)Math.Sqrt((double)x * x + (double)y * y);

    /// <summary>libstdc++'s three-argument hypot: scaled by the largest.</summary>
    public static float Hypot(float x, float y, float z)
    {
        x = MathF.Abs(x);
        y = MathF.Abs(y);
        z = MathF.Abs(z);
        float a = x < y ? y < z ? z : y : x < z ? z : x;
        if (a == 0) return 0;
        return a * MathF.Sqrt((x / a) * (x / a) + (y / a) * (y / a) + (z / a) * (z / a));
    }

    /// <summary>std::lerp, exact at both ends and monotonic.</summary>
    public static float Lerp(float a, float b, float t)
    {
        if ((a <= 0 && b >= 0) || (a >= 0 && b <= 0)) return t * b + (1 - t) * a;
        if (t == 1) return b;
        float x = a + t * (b - a);
        return (t > 1) == (b > a) ? (b < x ? x : b) : (x < b ? x : b);
    }

    public static void Swap<T>(ref T a, ref T b) => (a, b) = (b, a);

    public static T Exchange<T>(ref T value, T next)
    {
        T old = value;
        value = next;
        return old;
    }

    public static string ToString(int v) => v.ToString(CultureInfo.InvariantCulture);
    public static string ToString(uint v) => v.ToString(CultureInfo.InvariantCulture);
}

public record struct Float2(float X, float Y)
{
    public readonly float this[int i] => i == 0 ? X : i == 1 ? Y : throw new IndexOutOfRangeException();
}

public record struct Float3(float X, float Y, float Z)
{
    public readonly float this[int i] => i switch { 0 => X, 1 => Y, 2 => Z, _ => throw new IndexOutOfRangeException() };
}

public record struct Float4(float X, float Y, float Z, float W)
{
    public readonly float this[int i] => i switch { 0 => X, 1 => Y, 2 => Z, 3 => W, _ => throw new IndexOutOfRangeException() };
}
