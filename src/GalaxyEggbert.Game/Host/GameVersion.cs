using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace GalaxyEggbert.Game;

/// <summary>The game's version (VERSION.txt, written into the program by the build) and when it was built.</summary>
public static class GameVersion
{
    public static string VersionString() => Written("GameVersion");

    /// <summary>The main menu's small line, in the local time: a release's own (BuildTime), else the time of the program's file.</summary>
    public static string BuildStampText()
    {
        if (!DateTime.TryParse(Written("BuildTime"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time))
        {
            string path = Path.Combine(AppContext.BaseDirectory, "GalaxyEggbert.dll");
            if (!File.Exists(path)) return "";
            time = File.GetLastWriteTime(path);
        }
        return time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Written(string key) =>
        typeof(GameVersion).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value ?? "";
}
