using System;
using System.IO;

namespace GalaxyEggbert.Game;

/// <summary>Where the player's files are; empty: the working folder.</summary>
public static class UserFolder
{
    public static readonly string[] kUserFiles = ["savedata.txt", "resume.txt", "multiplayer.txt"];
    public static readonly string[] kUserFolders = ["demos", "customworlds"];

    public static string Folder { get; set; } = "";

    public static string UserPath(string relative) => Folder.Length == 0 ? relative : Path.Combine(Folder, relative);

    private static bool CopyMissing(string from, string to)
    {
        try
        {
            if (!File.Exists(from) || File.Exists(to)) return false;
            File.Copy(from, to);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Copies the files of an earlier build once; how many.</summary>
    public static int CopyOldUserFiles(string from, string to)
    {
        if (!File.Exists(Path.Combine(from, "savedata.txt")) || File.Exists(Path.Combine(to, "savedata.txt"))) return 0;
        if (Path.GetFullPath(from) == Path.GetFullPath(to)) return 0;
        Directory.CreateDirectory(to);
        int copied = 0;
        foreach (string name in kUserFiles)
            if (CopyMissing(Path.Combine(from, name), Path.Combine(to, name))) ++copied;
        foreach (string name in kUserFolders)
        {
            string source = Path.Combine(from, name);
            if (!Directory.Exists(source)) continue;
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(to, name, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (CopyMissing(file, target)) ++copied;
            }
        }
        return copied;
    }

    /// <summary>stem.ext, or stem-2.ext and on when it is taken.</summary>
    public static string FreeFileName(string folder, string stem, string extension)
    {
        string path = Path.Combine(folder, stem + extension);
        for (int n = 2; File.Exists(path) && n < 10000; ++n) path = Path.Combine(folder, $"{stem}-{n}{extension}");
        return path;
    }

    /// <summary>A new picture's name in the snapshots' folder.</summary>
    public static string SnapshotPath(string folder, string timestamp)
    {
        string stem = "galaxy-" + timestamp;
        string path = Path.Combine(folder, stem + ".png");
        for (uint n = 1; File.Exists(path); ++n) path = Path.Combine(folder, $"{stem}-{n}.png");
        return path;
    }
}
