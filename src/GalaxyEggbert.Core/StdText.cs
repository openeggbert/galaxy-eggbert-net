using System;
using System.Globalization;
using System.Numerics;

namespace GalaxyEggbert;

/// <summary>Numbers as the C++ library prints them: printf's %.Nf and an ostream's %.Ng, exact, a tie to even.</summary>
public static class StdText
{
    private static BigInteger DivideToEven(BigInteger a, BigInteger b)
    {
        var quotient = BigInteger.DivRem(a, b, out var rest);
        int half = (rest * 2).CompareTo(b);
        return half > 0 || (half == 0 && !quotient.IsEven) ? quotient + 1 : quotient;
    }

    /// <summary>|v| times ten to the power, rounded.</summary>
    private static BigInteger Scaled(double v, int power)
    {
        long bits = BitConverter.DoubleToInt64Bits(Math.Abs(v));
        int exponent = (int)(bits >> 52);
        BigInteger a = (bits & 0xFFFFFFFFFFFFFL) | (exponent == 0 ? 0 : 1L << 52), b = BigInteger.One;
        exponent = Math.Max(exponent, 1) - 1075;
        if (exponent > 0) a <<= exponent;
        else b <<= -exponent;
        if (power > 0) a *= BigInteger.Pow(10, power);
        else b *= BigInteger.Pow(10, -power);
        return DivideToEven(a, b);
    }

    private static string? Special(double v) => double.IsFinite(v) ? null : double.IsNaN(v) ? "nan" : v < 0 ? "-inf" : "inf";

    /// <summary>%.Nf</summary>
    public static string Fixed(double v, int decimals)
    {
        if (Special(v) is { } special) return special;
        string digits = Scaled(v, decimals).ToString(CultureInfo.InvariantCulture).PadLeft(decimals + 1, '0');
        return (double.IsNegative(v) ? "-" : "") + digits[..^decimals] + (decimals > 0 ? "." + digits[^decimals..] : "");
    }

    /// <summary>%.Ng</summary>
    public static string General(double v, int precision)
    {
        if (Special(v) is { } special) return special;
        string sign = double.IsNegative(v) ? "-" : "";
        if (v == 0) return sign + "0";
        int exponent = (int)Math.Floor(Math.Log10(Math.Abs(v)));
        string digits = Scaled(v, precision - 1 - exponent).ToString(CultureInfo.InvariantCulture);
        if (digits.Length != precision)
        {
            // The logarithm's own rounding, or 9.99.. rounded up to the next power.
            exponent += digits.Length - precision;
            digits = Scaled(v, precision - 1 - exponent).ToString(CultureInfo.InvariantCulture);
            if (digits.Length > precision) digits = digits[..precision];
        }
        digits = digits.TrimEnd('0');
        if (exponent < -4 || exponent >= precision)
            return sign + digits[0] + (digits.Length > 1 ? "." + digits[1..] : "") + (exponent < 0 ? "e-" : "e+") +
                Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture);
        if (exponent < 0) return sign + "0." + new string('0', -exponent - 1) + digits;
        if (digits.Length <= exponent + 1) return sign + digits.PadRight(exponent + 1, '0');
        return sign + digits[..(exponent + 1)] + "." + digits[(exponent + 1)..];
    }

    /// <summary>A float with the nine digits that give it back.</summary>
    public static string G9(float v) => General(v, 9);
}
