using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GalaxyEggbert.Game;

public record struct ResumeTouch(int Id, float X, float Y, int State);

/// <summary>All the input of one tick.</summary>
public sealed class ResumeInput
{
    public List<int> Keys = [];
    public int MouseX, MouseY, Wheel;
    public uint Buttons;
    public int ViewportWidth = 1, ViewportHeight = 1;
    public List<ResumeTouch> Touches = [];
    public bool TouchControlsEnabled;
    /// <summary>The letter in the order of typing, 0 for none, -1: not recorded.</summary>
    public int CheatLetter = -1;
    public bool AccelValid, AccelReset;
    public float AccelY;

    public ResumeInput Clone()
    {
        var copy = (ResumeInput)MemberwiseClone();
        copy.Keys = [.. Keys];
        copy.Touches = [.. Touches];
        return copy;
    }

    public bool Same(ResumeInput o) =>
        MouseX == o.MouseX && MouseY == o.MouseY && Wheel == o.Wheel && Buttons == o.Buttons && ViewportWidth == o.ViewportWidth &&
        ViewportHeight == o.ViewportHeight && TouchControlsEnabled == o.TouchControlsEnabled && CheatLetter == o.CheatLetter &&
        AccelValid == o.AccelValid && AccelReset == o.AccelReset && AccelY == o.AccelY && Keys.SequenceEqual(o.Keys) &&
        Touches.SequenceEqual(o.Touches);
}

/// <summary>What a world begins with.</summary>
public sealed record ResumeStart
{
    public string Build = "", WorldPath = "";
    public ulong WorldHash;
    public int Mission = 1, Lives = 3, Speed = 1;
    public uint Seed;
    public float X, Y, Z, Yaw;
    public bool QuickCheat, OpenDoors, ShowSecret, Compass, Debug, Photo, Freeze, Xray, Hitbox, Trail, Ids, Sounds, Chunks, Step, Practice,
        Perf, Cascades;
    public int CheatsLocked;
    public int CameraMode = 1;
    public string SaveData = "";
}

public sealed class ResumeRun(uint count, ResumeInput input)
{
    public uint Count = count;
    public readonly ResumeInput Input = input;
}

/// <summary>A game from its start: the input of every tick, equal ticks counted. Replayed, it is the same game again. The file
/// is the original's to the byte.</summary>
public sealed class ResumeLog
{
    private const ulong kMaxTicks = 10000000;

    public ResumeStart Start = new();
    public List<ResumeRun> Runs = [];

    public ResumeLog Clone() => new() { Start = Start with { }, Runs = Runs.ConvertAll(run => new ResumeRun(run.Count, run.Input)) };

    public static ulong HashBytes(ReadOnlySpan<byte> bytes)
    {
        ulong hash = 14695981039346656037ul;
        foreach (byte c in bytes) hash = (hash ^ c) * 1099511628211ul;
        return hash;
    }

    public static ulong HashBytes(string bytes)
    {
        ulong hash = 14695981039346656037ul;
        foreach (char c in bytes) hash = (hash ^ (byte)c) * 1099511628211ul;
        return hash;
    }

    public static ulong? HashFile(string path)
    {
        try
        {
            return File.Exists(path) ? HashBytes(File.ReadAllBytes(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public bool MatchesWorld(string path, ulong hash) => path.Length != 0 && Start.WorldPath == path && Start.WorldHash == hash;

    public void Append(ResumeInput input)
    {
        if (Runs.Count != 0 && Runs[^1].Count < uint.MaxValue && Runs[^1].Input.Same(input)) ++Runs[^1].Count;
        else Runs.Add(new ResumeRun(1, input));
    }

    public ulong TickCount()
    {
        ulong count = 0;
        foreach (var run in Runs) count += run.Count;
        return count;
    }

    public ulong DropLastTicks(ulong n)
    {
        ulong removed = 0;
        while (n != 0 && Runs.Count != 0)
        {
            ulong take = Math.Min(n, Runs[^1].Count);
            Runs[^1].Count -= (uint)take;
            removed += take;
            n -= take;
            if (Runs[^1].Count == 0) Runs.RemoveAt(Runs.Count - 1);
        }
        return removed;
    }

    /// <summary>The values of a line as a stream writes them.</summary>
    internal static string Line(params object[] values)
    {
        var line = new StringBuilder();
        foreach (object value in values)
        {
            if (line.Length != 0) line.Append(' ');
            line.Append(value switch
            {
                bool b => b ? "1" : "0",
                float f => StdText.G9(f),
                IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString(),
            });
        }
        return line.Append('\n').ToString();
    }

    public void WriteBody(StringBuilder output)
    {
        var s = Start;
        output.Append(Line(ByteText.Quote(ByteText.FromUtf8(s.WorldPath)), s.WorldHash));
        output.Append(Line(s.Mission, s.Lives, s.Speed, s.Seed, s.X, s.Y, s.Z, s.Yaw, s.QuickCheat, s.OpenDoors, s.ShowSecret, s.Compass,
            s.CheatsLocked, s.Debug, s.CameraMode));
        output.Append(ByteText.Quote(ByteText.FromUtf8(s.SaveData))).Append('\n');
        if (s.Photo || s.Freeze) output.Append(Line("OBJECT_CHEATS", s.Photo, s.Freeze));
        if (s.Xray || s.Hitbox) output.Append(Line("DISPLAY_CHEATS", s.Xray, s.Hitbox));
        if (s.Trail || s.Ids || s.Sounds || s.Chunks) output.Append(Line("DIAGNOSTIC_CHEATS", s.Trail, s.Ids, s.Sounds, s.Chunks));
        if (s.Step || s.Practice) output.Append(Line("TIMELINE_CHEATS", s.Step, s.Practice));
        if (s.Perf || s.Cascades) output.Append(Line("RENDER_CHEATS", s.Perf, s.Cascades));
        output.Append(Line(Runs.Count, TickCount()));
        var values = new List<object>();
        foreach (var run in Runs)
        {
            var f = run.Input;
            values.Clear();
            values.Add(run.Count);
            values.Add(f.Keys.Count);
            foreach (int key in f.Keys) values.Add(key);
            values.AddRange([f.MouseX, f.MouseY, f.Wheel, f.Buttons, f.ViewportWidth, f.ViewportHeight, f.Touches.Count]);
            foreach (var touch in f.Touches) values.AddRange([touch.Id, touch.X, touch.Y, touch.State]);
            values.AddRange([f.TouchControlsEnabled, f.AccelValid, f.AccelReset, f.AccelY, f.CheatLetter]);
            output.Append(Line([.. values]));
        }
    }

    public static string FilePath() => UserFolder.UserPath("resume.txt");
    public static string AppendChecksum(string body) => body + "END " + HashBytes(body).ToString(CultureInfo.InvariantCulture) + "\n";

    public string Serialize()
    {
        var output = new StringBuilder("GALAXY_RESUME 7\n");
        output.Append(ByteText.Quote(ByteText.FromUtf8(Start.Build))).Append('\n');
        WriteBody(output);
        return AppendChecksum(output.ToString());
    }

    /// <summary>The text without its checksum, null when it does not hold.</summary>
    public static string? VerifiedBody(string text)
    {
        if (text.Length is 0 or > 128 * 1024 * 1024) return null;
        int footer = text.LastIndexOf("\nEND ", StringComparison.Ordinal);
        if (footer < 0 || text[^1] != '\n') return null;
        string body = text[..(footer + 1)];
        var end = new TextScanner(text[(footer + 5)..]);
        if (!end.ULong(out ulong checksum) || checksum != HashBytes(body)) return null;
        end.SkipSpace();
        return end.AtEnd ? body : null;
    }

    public static ResumeLog? Parse(string text, string build)
    {
        if (VerifiedBody(text) is not { } body) return null;
        var input = new TextScanner(body);
        var parsed = new ResumeLog();
        if (!input.Word(out string magic) || !input.Int(out int version) || !input.Quoted(out string writtenBy) || magic != "GALAXY_RESUME" ||
            version != 7) return null;
        parsed.Start.Build = ByteText.ToUtf8(writtenBy);
        if (parsed.Start.Build != build || !ReadBody(input, parsed)) return null;
        input.SkipSpace();
        return input.AtEnd ? parsed : null;
    }

    public static bool ReadBody(TextScanner input, ResumeLog parsed)
    {
        var s = parsed.Start;
        if (!input.Quoted(out string worldPath) || !input.ULong(out s.WorldHash) || worldPath.Length is 0 or > 4096 || worldPath.Contains('\0'))
            return false;
        s.WorldPath = ByteText.ToUtf8(worldPath);
        if (!(input.Int(out s.Mission) && input.Int(out s.Lives) && input.Int(out s.Speed) && input.UInt(out s.Seed) && input.Float(out s.X) &&
            input.Float(out s.Y) && input.Float(out s.Z) && input.Float(out s.Yaw) && input.Bool(out s.QuickCheat) && input.Bool(out s.OpenDoors) &&
            input.Bool(out s.ShowSecret) && input.Bool(out s.Compass) && input.Int(out s.CheatsLocked) && input.Bool(out s.Debug) &&
            input.Int(out s.CameraMode) && input.Quoted(out string saveData))) return false;
        s.SaveData = ByteText.ToUtf8(saveData);
        if (s.Mission is < 1 or > 999 || s.Lives is < 0 or > 1000000 || s.Speed is not (0 or 1 or 2 or 4 or 8) || s.CameraMode is < 0 or > 1 ||
            s.CheatsLocked is < 0 or > 2 || saveData.Length > 16384 || !float.IsFinite(s.X) || !float.IsFinite(s.Y) || !float.IsFinite(s.Z) ||
            !float.IsFinite(s.Yaw)) return false;
        if (input.Peek() == 'O' && !(input.Word(out string objects) && input.Bool(out s.Photo) && input.Bool(out s.Freeze) && objects == "OBJECT_CHEATS"))
            return false;
        if (input.Peek() == 'D')
        {
            if (!input.Word(out string tag)) return false;
            if (tag == "DISPLAY_CHEATS")
            {
                if (!input.Bool(out s.Xray) || !input.Bool(out s.Hitbox)) return false;
                if (input.Peek() == 'D') input.Word(out tag);
                else tag = "";
            }
            if (tag == "DIAGNOSTIC_CHEATS")
            {
                if (!(input.Bool(out s.Trail) && input.Bool(out s.Ids) && input.Bool(out s.Sounds) && input.Bool(out s.Chunks))) return false;
            }
            else if (tag.Length != 0) return false;
        }
        if (input.Peek() == 'T' && !(input.Word(out string timeline) && input.Bool(out s.Step) && input.Bool(out s.Practice) && timeline == "TIMELINE_CHEATS"))
            return false;
        if (input.Peek() == 'R' && !(input.Word(out string render) && input.Bool(out s.Perf) && input.Bool(out s.Cascades) && render == "RENDER_CHEATS"))
            return false;
        ulong actualTicks = 0;
        if (!input.ULong(out ulong runCount) || !input.ULong(out ulong ticks) || ticks > kMaxTicks || runCount > ticks) return false;
        parsed.Runs.Clear();
        for (ulong i = 0; i < runCount; ++i)
        {
            var f = new ResumeInput();
            if (!input.UInt(out uint count) || !input.UInt(out uint keys) || count == 0 || keys > 256) return false;
            actualTicks += count;
            if (actualTicks > ticks) return false;
            for (uint k = 0; k < keys; ++k)
            {
                if (!input.Int(out int key) || key is < 0 or > 255 || (f.Keys.Count != 0 && key <= f.Keys[^1])) return false;
                f.Keys.Add(key);
            }
            if (!(input.Int(out f.MouseX) && input.Int(out f.MouseY) && input.Int(out f.Wheel) && input.UInt(out f.Buttons) &&
                input.Int(out f.ViewportWidth) && input.Int(out f.ViewportHeight) && input.UInt(out uint touches)) || f.Buttons > 31 ||
                touches > 32 || f.ViewportWidth is < 1 or > 65536 || f.ViewportHeight is < 1 or > 65536) return false;
            for (uint t = 0; t < touches; ++t)
            {
                if (!(input.Int(out int id) && input.Float(out float x) && input.Float(out float y) && input.Int(out int state)) ||
                    state is < 0 or > 3 || !float.IsFinite(x) || !float.IsFinite(y)) return false;
                f.Touches.Add(new ResumeTouch(id, x, y, state));
            }
            if (!(input.Bool(out f.TouchControlsEnabled) && input.Bool(out f.AccelValid) && input.Bool(out f.AccelReset) &&
                input.Float(out f.AccelY) && input.Int(out f.CheatLetter)) || !float.IsFinite(f.AccelY) ||
                f.CheatLetter is not (-1 or 0 or >= 'a' and <= 'z')) return false;
            parsed.Runs.Add(new ResumeRun(count, f));
        }
        return actualTicks == ticks;
    }
}
