using System;
using System.IO;

namespace GalaxyEggbert.Game;

/// <summary>The version of the game this port follows, and when this program was built.</summary>
public static class GameVersion
{
    public static string VersionString() => "0.5.0";

    /// <summary>The time of the program's file, the main menu's small line.</summary>
    public static string BuildStampText()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "GalaxyEggbert.dll");
        return File.Exists(path) ? File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "";
    }
}
