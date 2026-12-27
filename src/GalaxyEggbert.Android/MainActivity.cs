using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace GalaxyEggbert.Droid;

/// <summary>The start: unpacks the game's files when they are new, then goes over to the game. It is a screen of its own because MonoGame makes
/// its game while its screen is being created, before the system shows it.</summary>
[Activity(Label = "Galaxy Eggbert", MainLauncher = true, Exported = true, NoHistory = true,
    ScreenOrientation = ScreenOrientation.SensorLandscape, Theme = "@android:style/Theme.Black.NoTitleBar.Fullscreen",
    ConfigurationChanges = GameActivity.kOwnChanges)]
public sealed class MainActivity : Activity
{
    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        var note = new TextView(this) { Text = "Galaxy Eggbert...", Gravity = GravityFlags.Center, TextSize = 22.0f };
        SetContentView(note);
        string data = GameActivity.DataFolder(this);
        Task.Run(() => Unpack(data, percent => RunOnUiThread(() => note.Text = $"Galaxy Eggbert... {percent} %"))).ContinueWith(
            done => RunOnUiThread(() =>
            {
                if (done.IsFaulted)
                {
                    Android.Util.Log.Error(GameActivity.kTag, done.Exception!.ToString());
                    note.Text = done.Exception.InnerException?.Message ?? done.Exception.Message;
                    return;
                }
                var game = new Intent(this, typeof(GameActivity));
                if (Intent?.Extras is { } extras) game.PutExtras(extras);
                StartActivity(game);
                Finish();
            }));
    }

    /// <summary>The packed files into the folder, unless those of the same version are there already.</summary>
    private void Unpack(string folder, Action<int> progress)
    {
        const string kVersion = "data-version.txt";
        string stamp = Path.Combine(folder, kVersion);
        using var asset = Assets!.OpenFd("game.zip");
        using var stream = new AssetSlice(asset);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        string version;
        using (var reader = new StreamReader(zip.GetEntry(kVersion)!.Open())) version = reader.ReadToEnd();
        if (File.Exists(stamp) && File.ReadAllText(stamp) == version) return;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        int count = zip.Entries.Count, done = 0;
        foreach (var entry in zip.Entries)
        {
            if (++done % 100 == 0) progress(done * 100 / count);
            if (entry.FullName == kVersion || entry.FullName.EndsWith('/')) continue;
            string target = Path.GetFullPath(Path.Combine(folder, entry.FullName));
            if (!target.StartsWith(folder, StringComparison.Ordinal)) throw new InvalidDataException(entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target);
        }
        File.WriteAllText(stamp, version); // last: an unpacking that was cut short begins again
    }
}
