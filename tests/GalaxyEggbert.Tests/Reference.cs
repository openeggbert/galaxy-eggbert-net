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
