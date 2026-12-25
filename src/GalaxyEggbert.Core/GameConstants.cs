namespace GalaxyEggbert;

public static class GameConstants
{
    // Game-world grid dimensions. Levels are 100×100 tiles max (same as original).
    public const int MAXCELX = 100;
    public const int MAXCELY = 100;

    // Logical 2D viewport size (original game resolution).
    public const int LXIMAGE = 640;
    public const int LYIMAGE = 480;

    // Sprite cell dimensions (pixels in the original sprite sheets).
    public const int DIMOBJX    = 64;  // moving-object sprite cell width
    public const int DIMOBJY    = 64;
    public const int DIMBLUPIX  = 60;  // Blupi character sprite cell width
    public const int DIMBLUPIY  = 60;
    public const int DIMEXPLOX  = 128; // explosion sprite cell width
    public const int DIMEXPLOY  = 128;
    public const int DIMBUTTONX = 40;  // UI button sprite cell width
    public const int DIMBUTTONY = 40;
    public const int DIMJAUGEX  = 124; // HUD gauge sprite cell width
    public const int DIMJAUGEY  = 22;
    public const int DIMSTATX   = 60;  // status display area width
    public const int DIMSTATY   = 30;
    public const int DIMTEXTX   = 32;  // font glyph cell width
    public const int DIMTEXTY   = 32;
}
