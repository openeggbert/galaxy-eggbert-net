using System.Diagnostics;

namespace GalaxyEggbert.Game;

/// <summary>Real seconds that never go back, for what is measured and not simulated.</summary>
public static class Clock
{
    public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
}
