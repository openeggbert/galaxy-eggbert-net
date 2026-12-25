using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Xunit;

namespace GalaxyEggbert.Tests;

/// <summary>What the original printed (tests/reference, made by tools/reference) against the port.</summary>
public static class Reference
{
    public static string Home => Metadata("GalaxyEggbertHome");
    public static string Repository => Metadata("Repository");

    private static string Metadata(string key) =>
        typeof(Reference).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;

    public static string B(float value) => BitConverter.SingleToUInt32Bits(value).ToString("x8");

    /// <summary>Compares line by line, so that a failure names the first line that differs.</summary>
    public static void Compare(string referenceFile, StringBuilder actual)
    {
        string[] expected = File.ReadAllLines(Path.Combine(Repository, "tests/reference", referenceFile));
        string[] lines = actual.ToString().TrimEnd('\n').Split('\n');
        for (int i = 0; i < Math.Min(expected.Length, lines.Length); ++i)
            if (expected[i] != lines[i])
                Assert.Fail($"{referenceFile}:{i + 1}\n original: {expected[i]}\n port:     {lines[i]}");
        Assert.Equal(expected.Length, lines.Length);
    }
}

public struct Fnv
{
    private ulong h_;

    public Fnv() => h_ = 14695981039346656037ul;

    public void Add(int value) => Add(unchecked((uint)value));

    public void Add(uint value)
    {
        for (int i = 0; i < 4; ++i)
        {
            h_ ^= (value >> (8 * i)) & 0xFF;
            unchecked { h_ *= 1099511628211ul; }
        }
    }

    public override readonly string ToString() => h_.ToString("x16");
}
