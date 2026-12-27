using System;

namespace GalaxyEggbert.Game;

/// <summary>Files that go out of the game and into it where the player cannot reach its folder: the web page sets these, and offers them as
/// downloads, takes them from the computer and fetches its music when it is to play. Elsewhere nothing of it is there.</summary>
public static class PlatformFiles
{
    public static Func<string, string, bool>? Download { get; set; }
    public static Func<string, string, bool>? Upload { get; set; }
    public static Func<bool>? UploadDone { get; set; }

    /// <summary>Whether one of the game's large files is here; the first question sends for it.</summary>
    public static Func<string, bool>? Fetched { get; set; }

    public static bool IsHere(string file) => Fetched?.Invoke(file) ?? true;

    public static bool FileUploadAvailable() => Upload != null;

    /// <summary>Gives the player a file of the game's under a name; false: the game must say where it is.</summary>
    public static bool OfferDownload(string file, string name) => Download?.Invoke(file, name) ?? false;

    /// <summary>Lets the player choose files of theirs, which come into the folder some time later (ConsumeUploadDone).</summary>
    public static bool RequestUpload(string directory, string extension = ".vwr") => Upload?.Invoke(directory, extension) ?? false;

    public static bool ConsumeUploadDone() => UploadDone?.Invoke() ?? false;
}
