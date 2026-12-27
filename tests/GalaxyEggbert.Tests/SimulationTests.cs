using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace GalaxyEggbert.Tests;

/// <summary>
/// The simulation of every shipped world for a minute of play, a hash each second, against tests/reference/simulation.txt.
/// To find what differs, write the state of the ticks around the first differing line with the code before and after the
/// change and compare the two: SIMULATION_DUMP="WORLD FROM TO" dotnet test writes build-probe/simulation-port.txt.
/// </summary>
public class SimulationTests
{
    private const int Ticks = 3600, TicksPerLine = 60;

    private static List<(string Name, string Path)> Worlds()
    {
        string root = Path.Combine(Reference.Repository, "worlds3d");
        return Directory.GetFiles(root, "*.vwr", SearchOption.AllDirectories)
            .Select(path => (Path.GetRelativePath(root, path).Replace('\\', '/'), path))
            .OrderBy(w => w.Item1, StringComparer.Ordinal).ToList();
    }

    private static SimulationHost Start(string path, uint number)
    {
        var host = new SimulationHost { seed = number * 7919u };
        Assert.True(host.world.LoadFromVwrFile(path));
        host.interaction.SeedRandom(number);
        host.blupi.SetPosition(host.world.GetSpawnRenderX(), host.world.GetSpawnRenderY(), host.world.GetSpawnRenderZ());
        host.blupi.SetYaw(host.world.GetSpawnYaw());
        return host;
    }

    [Fact]
    public void EveryWorldRunsAsInTheReference()
    {
        var worlds = Worlds();
        var outputs = new string[worlds.Count];
        Parallel.For(0, worlds.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var text = new StringBuilder();
            var host = Start(worlds[i].Path, (uint)i + 1);
            text.Append("world ").Append(worlds[i].Name).Append('\n');
            for (int t = 0; t < Ticks; ++t)
            {
                host.Tick();
                if ((t + 1) % TicksPerLine == 0) text.Append(t + 1).Append(' ').Append(host.hash).Append('\n');
            }
            host.WorldState();
            text.Append("end ").Append(host.hash).Append('\n');
            outputs[i] = text.ToString();
        });
        var all = new StringBuilder();
        foreach (string output in outputs) all.Append(output);
        Reference.Compare("simulation.txt", all);
    }

    [Fact]
    public void DumpWhenAsked()
    {
        string[] asked = (Environment.GetEnvironmentVariable("SIMULATION_DUMP") ?? "").Split(' ');
        if (asked.Length != 3) return;
        var worlds = Worlds();
        int index = worlds.FindIndex(w => w.Name == asked[0]);
        int from = int.Parse(asked[1]), to = int.Parse(asked[2]);
        var host = Start(worlds[index].Path, (uint)index + 1);
        for (int t = 0; t <= to; ++t)
        {
            host.print = t >= from;
            host.Tick();
        }
        File.WriteAllLines(Path.Combine(Reference.Repository, "build-probe/simulation-port.txt"), host.lines);
    }
}
