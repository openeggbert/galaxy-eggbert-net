using System;
using System.IO;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;
using Android.Views;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Droid;

/// <summary>The game. It reads its files, and writes the player's own, as on a computer.</summary>
[Activity(Label = "Galaxy Eggbert", AlwaysRetainTaskState = true, LaunchMode = LaunchMode.SingleTop,
    ScreenOrientation = ScreenOrientation.SensorLandscape, Theme = "@android:style/Theme.Black.NoTitleBar.Fullscreen", ConfigurationChanges = kOwnChanges)]
public sealed class GameActivity : AndroidGameActivity
{
    public const string kTag = "GalaxyEggbert";

    /// <summary>What does not make the system start the screen anew.</summary>
    public const ConfigChanges kOwnChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize |
        ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.LayoutDirection | ConfigChanges.Navigation;

    private GalaxyEggbertGame? game_;
    private WifiManager.MulticastLock? multicast_;

    public static string DataFolder(Context context) => Path.Combine(context.FilesDir!.AbsolutePath, "game");

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        Console.SetOut(new LogWriter(kTag));
        Console.SetError(new LogWriter(kTag));
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        Directory.SetCurrentDirectory(DataFolder(this));
        UserFolder.Folder = Path.Combine(FilesDir!.AbsolutePath, "user");
        Directory.CreateDirectory(UserFolder.Folder);
        // adb shell am start ... --es GALAXY_EFFECTS 0: the game's variables, for trying it out.
        if (Intent?.Extras is { } extras)
            foreach (string name in extras.KeySet()!)
                if (name.StartsWith("GALAXY_", StringComparison.Ordinal)) System.Environment.SetEnvironmentVariable(name, extras.GetString(name));
        TiltSensors.Create = () => new AndroidTiltSensor(this);
        multicast_ = (ApplicationContext!.GetSystemService(WifiService) as WifiManager)?.CreateMulticastLock(kTag);
        multicast_?.Acquire();
        game_ = new GalaxyEggbertGame();
        if (int.TryParse(Intent?.GetStringExtra("mission"), out int mission)) game_.EnableStartMission(mission);
        SetContentView((View)game_.Services.GetService(typeof(View))!);
        game_.Run();
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e?.KeyCode != Keycode.Back) return base.DispatchKeyEvent(e);
        if (e.Action == KeyEventActions.Down && e.RepeatCount == 0) PlatformWindow.PressBack();
        return true;
    }

    protected override void OnDestroy()
    {
        if (multicast_ is { IsHeld: true }) multicast_.Release();
        base.OnDestroy();
    }
}
