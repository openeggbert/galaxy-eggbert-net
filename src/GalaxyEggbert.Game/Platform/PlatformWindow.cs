using System;
using System.Threading;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

/// <summary>What the engine cannot do in a browser; the web page's program sets these.</summary>
public static class PlatformWindow
{
    /// <summary>The picture just drawn, by its size, the top row first.</summary>
    public static Func<int, int, Color[]>? ReadPicture { get; set; }

    /// <summary>The player leaves the game: a program ends, a page goes back to its start.</summary>
    public static Action? Leave { get; set; }

    private static int s_backTicks;

    /// <summary>The telephone's Back was pressed: it is Escape. The system may tell of the press and of its end at once, so it counts as held
    /// for two ticks.</summary>
    public static void PressBack() => Interlocked.Exchange(ref s_backTicks, 3);

    public static bool BackHeld => Volatile.Read(ref s_backTicks) > 0;

    public static void BeginTick()
    {
        if (BackHeld) Interlocked.Decrement(ref s_backTicks);
    }
}
