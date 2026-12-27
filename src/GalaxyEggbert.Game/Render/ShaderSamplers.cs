using System;
using System.Collections.Generic;
using System.IO;

namespace GalaxyEggbert.Game;

/// <summary>Which sampler of an effect is in which unit: Shaders/samplers.txt, written by tools/shaders/samplers.py from the effects' sources.</summary>
public static class ShaderSamplers
{
    private static readonly Dictionary<string, List<(int Unit, string Sampler)>> s_effects = Read();

    public static IReadOnlyList<(int Unit, string Sampler)> Of(string effect) => s_effects.TryGetValue(effect, out var samplers) ? samplers : [];

    private static Dictionary<string, List<(int, string)>> Read()
    {
        Dictionary<string, List<(int, string)>> effects = [];
        using var stream = typeof(ShaderSamplers).Assembly.GetManifestResourceStream("Shaders/samplers");
        if (stream == null) return effects;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            List<(int, string)> samplers = effects[words[0]] = [];
            foreach (string word in words.AsSpan(1))
                samplers.Add((word[0] - '0', word[2..])); // 3=uEnv
        }
        return effects;
    }
}
