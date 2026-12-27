using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Xunit;

namespace GalaxyEggbert.Tests;

/// <summary>What the game is known to give (tests/reference) against what it gives now. The files were printed by the C++ original, so
/// they show that the port still plays as it did. After a deliberate change of the simulation, the tables or the worlds,
/// REFERENCE_UPDATE=1 dotnet test writes them anew from this code; the difference in git is then what the change did.</summary>
public static class Reference
{
    public static string Repository { get; } =
        typeof(Reference).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Repository").Value!;

    private static bool Update => Environment.GetEnvironmentVariable("REFERENCE_UPDATE") == "1";

    public static string B(float value) => BitConverter.SingleToUInt32Bits(value).ToString("x8");

    /// <summary>Compares with a file of tests/reference.</summary>
    public static void Compare(string referenceFile, StringBuilder actual) =>
        CompareFile(Path.Combine("tests/reference", referenceFile), actual);

    /// <summary>Compares line by line with a file of the repository, so that a failure names the first line that differs.</summary>
    public static void CompareFile(string file, StringBuilder actual)
    {
        string path = Path.Combine(Repository, file);
        if (Update)
        {
            File.WriteAllText(path, actual.ToString());
            return;
        }
        string[] expected = File.ReadAllLines(path);
        string[] lines = actual.ToString().TrimEnd('\n').Split('\n');
        for (int i = 0; i < Math.Min(expected.Length, lines.Length); ++i)
            if (expected[i] != lines[i])
                Assert.Fail($"{file}:{i + 1}\n expected: {expected[i]}\n now:      {lines[i]}\n" +
                            "REFERENCE_UPDATE=1 writes the file anew, when the change is meant.");
        Assert.Equal(expected.Length, lines.Length);
    }
}
