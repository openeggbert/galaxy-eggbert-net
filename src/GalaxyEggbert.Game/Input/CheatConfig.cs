namespace GalaxyEggbert.Game;

/// <summary>Whether the game has its cheats: a build for a shop may leave them out.</summary>
public static class CheatConfig
{
#if GALAXY_EGGBERT_NO_CHEATS
    public static readonly bool kCheatsEnabled = false;
#else
    public static readonly bool kCheatsEnabled = true;
#endif
}
