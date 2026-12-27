#if DESKTOP
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GalaxyEggbert.Game;

namespace GalaxyEggbert;

/// <summary>The command line of the original program. The telephone and the web page have starts of their own.</summary>
public static class Program
{
    /// <summary>The player's files: --user, else GALAXY_USER_DIR, else the user's own data folder. It is not the C++ game's folder, so that
    /// the two never write over each other's progress.</summary>
    private static void ChooseUserFolder(string[] args)
    {
        string chosen = Environment.GetEnvironmentVariable("GALAXY_USER_DIR") ?? "";
        for (int i = 0; i + 1 < args.Length; ++i)
            if (args[i] == "--user") chosen = args[i + 1];
        string folder = chosen.Length != 0 ? Path.GetFullPath(chosen)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Galaxy Eggbert .NET");
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"GalaxyEggbertCNA: cannot create {folder}, keeping the player's files in the working folder.");
            return;
        }
        UserFolder.Folder = folder;
        Console.WriteLine($"GalaxyEggbertCNA: the player's files are in {folder}");
    }

    public static int Main(string[] args)
    {
        Console.Out.NewLine = "\n";
        try
        {
            return Run(args);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"GalaxyEggbertCNA: fatal exception: {error.Message}");
            // Windows shows a program with a window nothing of what it prints.
            try
            {
                File.WriteAllText(Path.Combine(UserFolder.Folder, "crash.txt"), $"Galaxy Eggbert {GameVersion.VersionString()}\n{error}\n");
            }
            catch (Exception other) when (other is IOException or UnauthorizedAccessException)
            {
            }
            throw;
        }
    }

    private static int Run(string[] args)
    {
        ChooseUserFolder(args);
        // The pictures, models and worlds are beside the program unless the working folder has them.
        if (!Directory.Exists("Content") && Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Content")))
        {
            for (int i = 1; i < args.Length; ++i)
                if (args[i - 1] is "--autoplay" or "--record-demo" or "--verify-demo") args[i] = Path.GetFullPath(args[i]);
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        }
        if (!Directory.Exists("Content"))
        {
            Console.Error.WriteLine("GalaxyEggbertCNA: no Content folder here nor beside the program; see README.md (tools/run.sh).");
            return 1;
        }

        using var game = new GalaxyEggbertGame();
        string recordDemo = "", demoTitle = "";
        int demoTicks = 0;
        for (int i = 0; i < args.Length; ++i)
        {
            string? value = i + 1 < args.Length ? args[i + 1] : null;
            switch (args[i])
            {
                case "--golden-capture": game.EnableGoldenCaptureMode(); continue;
                case "--golden-capture-trace": game.EnableGoldenTraceMode(); continue;
                case "--galaxy": game.EnableGalaxyStart(); continue;
            }
            if (value == null) break;
            switch (args[i])
            {
                case "--mission": game.EnableStartMission(SaveData.Atoi(value)); break;
                case "--autoplay":
                    if (!game.EnableAutoplay(value)) return 2;
                    break;
                case "--record-demo": recordDemo = value; break;
                case "--demo-ticks": demoTicks = SaveData.Atoi(value); break;
                case "--demo-title": demoTitle = value; break;
                case "--verify-demo": game.EnableDemoVerify(value); break;
                case "--spawn":
                    List<float> place = [];
                    foreach (string part in value.Split(','))
                        if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)) place.Add(number);
                        else break;
                    if (place.Count >= 3) game.EnableStartSpawn(place[0], place[1], place[2], place.Count > 3 ? place[3] : 0.0f);
                    break;
                case "--user": break;
                default: continue;
            }
            ++i;
        }
        if (recordDemo.Length != 0) game.EnableDemoRecording(recordDemo, demoTicks, demoTitle);
        game.PrepareVerticalSync();
        game.Run();
        return game.AutoplayExitCode();
    }
}
#endif
