using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Web;

/// <summary>What the web page's programs have in common: the game's files come from the server into the page's memory, the player's own are kept
/// in the browser's storage (IndexedDB).</summary>
internal static class WebStart
{
    private const string kData = "/game", kUser = "/user";

    private static readonly Dictionary<string, (long Time, long Length)> s_stored = [];
    private static double s_nextLook;
    private static int s_mission;

    public static async Task Prepare()
    {
        await JSHost.ImportAsync(Page.kModule, "../galaxy.js");
        // ?mission=1&GALAXY_EFFECTS=0: the game's variables, for trying it out.
        foreach (string part in Page.Query().TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('=');
            if (equals < 0) continue;
            string name = part[..equals], value = Uri.UnescapeDataString(part[(equals + 1)..]);
            if (name.StartsWith("GALAXY_", StringComparison.Ordinal)) Environment.SetEnvironmentVariable(name, value);
            else if (name == "mission") _ = int.TryParse(value, out s_mission);
        }
        await Page.OpenStore();
        Directory.CreateDirectory(kUser);
        foreach (string name in Page.StoredNames())
        {
            string path = Path.GetFullPath(Path.Combine(kUser, name));
            if (!path.StartsWith(kUser + "/", StringComparison.Ordinal)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Page.StoredFile(name));
        }
        UserFolder.Folder = kUser;
        foreach (var (name, state) in UserFiles()) s_stored[name] = state;
        double began = Clock.Now;
        await Unpack();
        Console.WriteLine($"GalaxyEggbert: the files are here after {Clock.Now - began:F1} s.");
        Directory.SetCurrentDirectory(kData);
        TiltSensors.Create = () => new WebTiltSensor();
        PlatformFiles.Download = (file, name) =>
        {
            Page.Download(name, File.ReadAllBytes(file));
            return true;
        };
        PlatformFiles.Upload = AskForFiles;
        PlatformFiles.UploadDone = TakeFiles;
        PlatformWindow.ReadPicture = (width, height) => MemoryMarshal.Cast<byte, Color>(Page.ReadPicture(width, height)).ToArray();
        PlatformWindow.Leave = () =>
        {
            SaveNow();
            Page.StartAgain();
        };
        await Page.WaitForPlayer();
    }

    public static GalaxyEggbertGame MakeGame()
    {
        var game = new GalaxyEggbertGame();
        if (s_mission != 0) game.EnableStartMission(s_mission);
        return game;
    }

    /// <summary>The page's script unpacks the archive while it comes and hands over one file after the other.</summary>
    private static async Task Unpack()
    {
        Page.FetchArchive("game.tar.gz");
        while (true)
        {
            string name = Page.ArrivedName();
            if (name.Length == 0)
            {
                if (!await Page.MoreFiles()) break;
                continue;
            }
            string path = Path.GetFullPath(Path.Combine(kData, name));
            if (!path.StartsWith(kData + "/", StringComparison.Ordinal)) throw new InvalidDataException(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Page.TakeArrived());
        }
    }

    private static IEnumerable<(string Name, (long, long) State)> UserFiles()
    {
        foreach (string path in Directory.EnumerateFiles(kUser, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(path);
            yield return (path[(kUser.Length + 1)..], (info.LastWriteTimeUtc.Ticks, info.Length));
        }
    }

    /// <summary>Once a second: what the game has written goes to the browser's storage.</summary>
    public static void AfterFrame()
    {
        if (Clock.Now < s_nextLook) return;
        s_nextLook = Clock.Now + 1.0;
        SaveNow();
    }

    public static void SaveNow()
    {
        HashSet<string> there = [];
        foreach (var (name, state) in UserFiles())
        {
            there.Add(name);
            if (s_stored.TryGetValue(name, out var known) && known == state) continue;
            Page.Store(name, File.ReadAllBytes(Path.Combine(kUser, name)));
            s_stored[name] = state;
        }
        foreach (string name in new List<string>(s_stored.Keys))
            if (!there.Contains(name))
            {
                Page.Unstore(name);
                s_stored.Remove(name);
            }
    }

    private static string s_uploadFolder = "";

    private static bool AskForFiles(string folder, string extension)
    {
        s_uploadFolder = folder;
        Page.ChooseFiles(extension);
        return true;
    }

    /// <summary>True once, when all files that the player has chosen are in the folder.</summary>
    private static bool TakeFiles()
    {
        while (Page.ChosenName() is { Length: > 0 } name)
        {
            if (name == "*")
            {
                _ = Page.TakeChosen();
                return true;
            }
            Directory.CreateDirectory(s_uploadFolder);
            File.WriteAllBytes(Path.Combine(s_uploadFolder, Path.GetFileName(name)), Page.TakeChosen());
        }
        return false;
    }
}
