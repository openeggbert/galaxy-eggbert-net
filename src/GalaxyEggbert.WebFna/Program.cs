using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using GalaxyEggbert.Game;
using GalaxyEggbert.Web;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.WebFna;

/// <summary>The page's program. FNA's own loop would never come back to the browser, so the page asks for one frame after the other.</summary>
public static partial class Program
{
    private static GalaxyEggbertGame? s_game;
    private static GraphicsDeviceManager? s_graphics;

    public static async Task Main()
    {
        try
        {
            await WebStart.Prepare();
            PlatformFiles.Fetched = Fetched;
            StartFrames();
        }
        catch (Exception error)
        {
            Page.Failed(error.ToString());
        }
    }

    /// <summary>FAudio plays music from a file: it comes from the server into the page's memory when it is to play.</summary>
    private static bool Fetched(string file)
    {
        if (File.Exists(file)) return true;
        string state = Page.FetchFile(file);
        if (state == "here")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Page.TakeFile(file));
        }
        return state != "coming";
    }

    [JSImport("globalThis.startFrames")]
    private static partial void StartFrames();

    /// <summary>The next frame, in a picture as large as the page.</summary>
    [JSExport]
    internal static bool Frame(int width, int height)
    {
        try
        {
            if (s_game == null)
            {
                s_game = WebStart.MakeGame();
                Resize(s_game, width, height);
                s_game.RunOneFrame(); // the first one prepares the game too
                BeforeLoop(s_game);
            }
            if (Resize(s_game, width, height)) s_graphics!.ApplyChanges();
            s_game.RunOneFrame();
            WebStart.AfterFrame();
            return true;
        }
        catch (Exception error)
        {
            Page.Failed(error.ToString());
            return false;
        }
    }

    private static bool Resize(GalaxyEggbertGame game, int width, int height)
    {
        s_graphics ??= (GraphicsDeviceManager)game.Services.GetService(typeof(IGraphicsDeviceManager));
        if (width < 1 || height < 1 || (s_graphics.PreferredBackBufferWidth, s_graphics.PreferredBackBufferHeight) == (width, height)) return false;
        (s_graphics.PreferredBackBufferWidth, s_graphics.PreferredBackBufferHeight) = (width, height);
        return true;
    }

    /// <summary>What FNA's Run() does before its loop: the window is known to it and active.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "BeforeLoop")]
    private static extern void BeforeLoop(Microsoft.Xna.Framework.Game game);

    [JSExport]
    internal static void Hidden() => WebStart.SaveNow();
}
