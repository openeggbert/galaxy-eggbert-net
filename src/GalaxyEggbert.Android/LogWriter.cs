using System.IO;
using System.Text;
using Android.Util;

namespace GalaxyEggbert.Droid;

/// <summary>What the game writes on the console, into the system's log: adb logcat -s GalaxyEggbert.</summary>
public sealed class LogWriter(string tag) : TextWriter
{
    private readonly StringBuilder line_ = new();

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        lock (line_)
        {
            if (value == '\r') return;
            if (value != '\n')
            {
                line_.Append(value);
                return;
            }
            Log.Info(tag, line_.ToString());
            line_.Clear();
        }
    }
}
