using System;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Engine;

/// <summary>Microsoft XNA's own arithmetic where FNA's differs in the last bit: vectors are worked out wide and rounded once,
/// colours from floats are rounded (halves to even) and not cut.</summary>
public static class Xna
{
    public static float Dot(Vector3 a, Vector3 b) => (float)((double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z);

    public static Vector3 Cross(Vector3 a, Vector3 b) => new(
        (float)((double)a.Y * b.Z - (double)a.Z * b.Y),
        (float)((double)a.Z * b.X - (double)a.X * b.Z),
        (float)((double)a.X * b.Y - (double)a.Y * b.X));

    public static float Length(Vector3 v) => (float)Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y + (double)v.Z * v.Z);

    public static float Distance(Vector3 a, Vector3 b)
    {
        double x = (double)a.X - b.X, y = (double)a.Y - b.Y, z = (double)a.Z - b.Z;
        return (float)Math.Sqrt(x * x + y * y + z * z);
    }

    public static Vector3 Normalize(Vector3 v)
    {
        double inverse = 1.0 / Length(v);
        return new Vector3((float)(v.X * inverse), (float)(v.Y * inverse), (float)(v.Z * inverse));
    }

    public static float Lerp(float from, float to, float amount) => (float)(from + ((double)to - from) * amount);
    public static Vector3 Lerp(Vector3 from, Vector3 to, float amount) =>
        new(Lerp(from.X, to.X, amount), Lerp(from.Y, to.Y, amount), Lerp(from.Z, to.Z, amount));

    private static int ToByte(float value)
    {
        float scaled = value * 255.0f;
        return !(scaled > 0.0f) ? 0 : scaled >= 255.0f ? 255 : (int)MathF.Round(scaled, MidpointRounding.ToEven);
    }

    public static Color Color(float r, float g, float b, float a = 1.0f) => new(ToByte(r), ToByte(g), ToByte(b), ToByte(a));
    public static Color Color(Vector3 rgb) => Color(rgb.X, rgb.Y, rgb.Z);
    public static Color Color(Vector4 rgba) => Color(rgba.X, rgba.Y, rgba.Z, rgba.W);

    public static Color LerpColor(Color from, Color to, float amount)
    {
        float scaled = amount * 65536.0f;
        int factor = !(scaled > 0.0f) ? 0 : scaled >= 65536.0f ? 65536 : (int)MathF.Round(scaled, MidpointRounding.ToEven);
        int Mix(byte a, byte b) => a + (((b - a) * factor) >> 16);
        return new Color(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B), Mix(from.A, to.A));
    }
}
