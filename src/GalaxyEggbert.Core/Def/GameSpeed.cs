namespace GalaxyEggbert.Def;

// Simulation ticks per rendered frame. Normal=1 is default. The slow ones step the simulation by a
// fraction instead (SpeedFactor): Slow (Tab, the original's 0.5), SuperSlow 0.25 and UltraSlow 0.125
// (Galaxy's, the owner 2026-11-09: Tab steps 0.5, 0.25, 0.125, back to 1). Their raw values are
// stored in demo files; the new ones take values of their own, so compare speeds with the helpers
// below, not by their order.
public enum GameSpeed : byte
{
    Slow      = 0,
    Normal    = 1,
    Fast      = 2,
    Faster    = 4,
    Fastest   = 8,
    OneAndHalf = 0x20, // F4: 1.5x (Galaxy's, the owner 2026-11-11), between F5's 1x and F6's 2x
    SuperSlow = 0x40,
    UltraSlow = 0x80,
}

public static class GameSpeeds
{
    // How many times the normal pace.
    public static float SpeedFactor(GameSpeed s) => s switch
    {
        GameSpeed.Slow => 0.5f,
        GameSpeed.SuperSlow => 0.25f,
        GameSpeed.UltraSlow => 0.125f,
        GameSpeed.OneAndHalf => 1.5f,
        _ => (byte)s,
    };

    public static bool IsSlow(GameSpeed s) => s is GameSpeed.Slow or GameSpeed.SuperSlow or GameSpeed.UltraSlow;

    // F7's and F8's (the "quick" cheat's), beyond the plain Fast.
    public static bool IsBeyondFast(GameSpeed s) => s is GameSpeed.Faster or GameSpeed.Fastest;

    // Tab's next: 0.5, 0.25, 0.125, then back to normal; from any other speed, 0.5.
    public static GameSpeed NextSlowSpeed(GameSpeed s) => s switch
    {
        GameSpeed.Slow => GameSpeed.SuperSlow,
        GameSpeed.SuperSlow => GameSpeed.UltraSlow,
        GameSpeed.UltraSlow => GameSpeed.Normal,
        _ => GameSpeed.Slow,
    };
}
