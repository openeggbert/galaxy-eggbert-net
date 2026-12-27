using System;
using System.IO;
using GalaxyEggbert.Game;
using Xunit;

namespace GalaxyEggbert.Tests;

public class DemoTests
{
    [Theory]
    [InlineData(0.125, 2, "0.12")]
    [InlineData(0.375, 2, "0.38")]
    [InlineData(-1.5, 0, "-2")]
    [InlineData(-0.001, 2, "-0.00")]
    [InlineData(34.625, 2, "34.62")]
    [InlineData(12, 3, "12.000")]
    public void FixedIsPrintfs(double value, int decimals, string expected) => Assert.Equal(expected, StdText.Fixed(value, decimals));

    [Theory]
    [InlineData(0.1f, "0.100000001")]
    [InlineData(1e-5f, "9.99999975e-06")]
    [InlineData(1048576.125f, "1048576.12")]
    [InlineData(1e10f, "1e+10")]
    [InlineData(123456792f, "123456792")]
    [InlineData(-0.5f, "-0.5")]
    [InlineData(0.0001f, "9.99999975e-05")]
    [InlineData(0.00025f, "0.000250000012")]
    [InlineData(100f, "100")]
    [InlineData(0f, "0")]
    public void NineDigitsAreTheStreams(float value, string expected) => Assert.Equal(expected, StdText.G9(value));

    [Fact]
    public void DemosAreWrittenAsTheOriginalWroteThem()
    {
        string[] files = Directory.GetFiles(Path.Combine(Reference.Repository, "Content", "demos"), "*.gdemo");
        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            string text = ByteText.Read(file)!;
            Assert.Equal(DemoLoadStatus.Ok, DemoReplay.ParseDemo(text, DemoReplay.kDemoSimulationRevision, out var demo));
            // Theirs are of format 1; what is after the head is the same.
            var body = new System.Text.StringBuilder();
            demo.Log.WriteBody(body);
            Assert.EndsWith("\n" + body, ResumeLog.VerifiedBody(text)!, StringComparison.Ordinal);
            Assert.Equal(DemoLoadStatus.Ok, DemoReplay.ParseDemo(demo.Serialize(), DemoReplay.kDemoSimulationRevision, out var again));
            Assert.Equal(demo.Serialize(), again.Serialize());
        }
    }
}
