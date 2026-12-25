using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GalaxyEggbert.Game;

public enum DemoLoadStatus
{
    Ok,
    Missing,
    Corrupt,
    IncompatibleFormat,
    IncompatibleRevision,
    WorldMissing,
    WorldChanged,
    OwnWorld,
}

/// <summary>A recorded game: its input, the state it ended with, and optionally its world.</summary>
public sealed class DemoRecording
{
    public int SimulationRevision = DemoReplay.kDemoSimulationRevision;
    public string Title = "", GameVersion = "", RecordedAt = "";
    /// <summary>The world's bytes, a char each.</summary>
    public string? WorldBytes;
    public ResumeLog Log = new();
    public List<(string Name, ulong Hash)> EndSignature = [];

    public DemoRecording Clone() => new()
    {
        SimulationRevision = SimulationRevision, Title = Title, GameVersion = GameVersion, RecordedAt = RecordedAt, WorldBytes = WorldBytes,
        Log = Log.Clone(), EndSignature = [.. EndSignature],
    };

    public string Serialize()
    {
        var output = new StringBuilder();
        output.Append(ResumeLog.Line(DemoReplay.kMagic, DemoReplay.kDemoFormatVersion));
        output.Append(ResumeLog.Line(SimulationRevision));
        output.Append(ByteText.Quote(ByteText.FromUtf8(Title))).Append('\n');
        output.Append(ByteText.Quote(ByteText.FromUtf8(Log.Start.Build))).Append('\n');
        output.Append("VERSION ").Append(ByteText.Quote(ByteText.FromUtf8(GameVersion))).Append('\n');
        output.Append("RECORDED_AT ").Append(ByteText.Quote(ByteText.FromUtf8(RecordedAt))).Append('\n');
        output.Append(WorldBytes is { } world
            ? ResumeLog.Line("WORLD", true, world.Length, ByteText.Quote(Convert.ToBase64String(Encoding.Latin1.GetBytes(world))))
            : ResumeLog.Line("WORLD", false));
        output.Append(ResumeLog.Line(EndSignature.Count));
        foreach (var (name, hash) in EndSignature) output.Append(ResumeLog.Line(ByteText.Quote(name), hash));
        Log.WriteBody(output);
        return ResumeLog.AppendChecksum(output.ToString());
    }
}

/// <summary>A row of the list of recordings.</summary>
public sealed class DemoCollectionEntry
{
    public string Path = "", Name = "", Metadata = "";
    public int Mission;
    public ulong Seconds;
    public bool Galaxy;
    public DemoLoadStatus Status = DemoLoadStatus.Missing;
    public bool OlderRevision;
    public bool Playable => Status is DemoLoadStatus.Ok or DemoLoadStatus.OwnWorld;
}

/// <summary>The files of recorded games: the original's own (Content/demos), the player's ten places and their collection.</summary>
public static class DemoReplay
{
    public const int kDemoFormatVersion = 2;
    public const int kDemoSimulationRevision = 1;
    public const float kDemoIdleSeconds = 40.0f;
    public const int kDemoMaxCount = 99;
    public const ulong kDemoMaxTicks = 60ul * 60ul * 10ul;
    public const int kDemoSlotCount = 10;
    public const int kDemoNameMax = 24;
    internal const string kMagic = "GALAXY_DEMO";
    private const int kMaxTitle = 200, kMaxSignatureEntries = 64, kMaxWorldBytes = 64 * 1024 * 1024;

    public static string DemoLoadStatusText(DemoLoadStatus status) => status switch
    {
        DemoLoadStatus.Ok => "ok",
        DemoLoadStatus.Missing => "missing",
        DemoLoadStatus.Corrupt => "damaged or not a demo",
        DemoLoadStatus.IncompatibleFormat => "another demo format",
        DemoLoadStatus.IncompatibleRevision => "recorded with another simulation revision",
        DemoLoadStatus.WorldMissing => "its world is missing",
        DemoLoadStatus.OwnWorld => "plays from its own world copy",
        DemoLoadStatus.WorldChanged => "its world has changed",
        _ => "unknown",
    };

    public static string DemoPath(int number) => $"Content/demos/demo{number:000}.gdemo";
    public static string UserDemoDir() => UserFolder.UserPath("demos");
    public static string UserDemoPath(int number) => $"{UserDemoDir()}/demo{number:000}.gdemo";
    public static string SharedDemoDir() => UserDemoDir() + "/shared";

    public static string DemoExportName(int gamer, int slot, string title = "")
    {
        string named = SanitizeDemoName(title);
        if (named.Length != 0 && !IsAutomaticDemoTitle(title)) return named.Replace(' ', '-').Replace('\'', '-') + ".gdemo";
        string player = gamer is >= 0 and <= 2 ? ((char)('A' + gamer)).ToString() : "player" + Std.ToString(gamer);
        return player + "-demo-" + Std.ToString(slot) + ".gdemo";
    }

    private static bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The copy's path, empty when there is none.</summary>
    public static string ExportDemo(string source, int gamer, int slot)
    {
        if (!File.Exists(source)) return "";
        string target = "";
        return Try(() =>
        {
            Directory.CreateDirectory(SharedDemoDir());
            target = UserFolder.FreeFileName(SharedDemoDir(), Path.GetFileNameWithoutExtension(DemoExportName(gamer, slot, DemoTitle(source))), ".gdemo");
            File.Copy(source, target);
        }) ? target : "";
    }

    public static string SaveDemoToCollection(DemoRecording demo, string name, string fallback)
    {
        string clean = SanitizeDemoName(name);
        if (clean.Length == 0) clean = SanitizeDemoName(fallback);
        if (clean.Length == 0) clean = "Recording";
        var titled = demo.Clone();
        titled.Title = clean;
        string target = UserFolder.FreeFileName(SharedDemoDir(), clean.Replace(' ', '-'), ".gdemo");
        return ByteText.Write(target, titled.Serialize()) ? target : "";
    }

    /// <summary>Letters, digits, spaces, - and '; at most 24.</summary>
    public static string SanitizeDemoName(string name)
    {
        var result = new StringBuilder();
        foreach (char c in name)
        {
            bool ok = char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '\'';
            if (!ok || (c == ' ' && (result.Length == 0 || result[^1] == ' '))) continue;
            if (result.Length < kDemoNameMax) result.Append(c);
        }
        return result.ToString().TrimEnd(' ');
    }

    public static bool IsAutomaticDemoTitle(string title) => title.Length == 0 || title.StartsWith("Recorded by player ", StringComparison.Ordinal);

    public static string DemoTitle(string path) =>
        ByteText.Read(path) is { } text && ParseDemo(text, kDemoSimulationRevision, out var demo) == DemoLoadStatus.Ok ? demo.Title : "";

    /// <summary>Changes only the title in the file.</summary>
    public static bool RenameDemo(string path, string name, bool acceptOtherRevision = false)
    {
        string clean = SanitizeDemoName(name);
        if (clean.Length == 0 || ByteText.Read(path) is not { } text) return false;
        if (ParseDemo(text, kDemoSimulationRevision, out _, acceptOtherRevision) != DemoLoadStatus.Ok) return false;
        string body = ResumeLog.VerifiedBody(text)!;
        var header = new TextScanner(body);
        header.Word(out _);
        header.Int(out _);
        header.Int(out _);
        header.SkipSpace();
        int begin = header.Position;
        header.Quoted(out _);
        return ByteText.Write(path, ResumeLog.AppendChecksum(body[..begin] + ByteText.Quote(clean) + body[header.Position..]));
    }

    /// <summary>The title and the file's name; the new path, empty when it failed.</summary>
    public static string RenameDemoFile(string path, string name)
    {
        string clean = SanitizeDemoName(name);
        if (clean.Length == 0 || !File.Exists(path)) return "";
        string folder = Path.GetDirectoryName(path) ?? "";
        string stem = clean.Replace(' ', '-');
        var time = File.GetLastWriteTimeUtc(path);
        if (Path.Combine(folder, stem + ".gdemo") == path)
        {
            if (!RenameDemo(path, clean, true)) return "";
            Try(() => File.SetLastWriteTimeUtc(path, time));
            return path;
        }
        string target = UserFolder.FreeFileName(folder, stem, ".gdemo");
        if (!Try(() => File.Copy(path, target))) return "";
        if (!RenameDemo(target, clean, true) || !ByteText.Remove(path))
        {
            ByteText.Remove(target);
            return "";
        }
        Try(() => File.SetLastWriteTimeUtc(target, time));
        return target;
    }

    public static bool DeleteDemoFile(string path) => ByteText.Remove(path);

    public static List<DemoCollectionEntry> ListDemoCollection(Func<DemoRecording, string> resolveWorld)
    {
        var entries = new List<DemoCollectionEntry>();
        foreach (string path in ListSharedDemos())
        {
            var entry = new DemoCollectionEntry { Path = path, Name = Path.GetFileName(path) };
            var demo = new DemoRecording();
            if (ByteText.Read(path) is { } text) entry.Status = ParseDemo(text, kDemoSimulationRevision, out demo, true);
            if (entry.Status == DemoLoadStatus.Ok)
            {
                if (!IsAutomaticDemoTitle(demo.Title)) entry.Name = demo.Title;
                entry.OlderRevision = demo.SimulationRevision != kDemoSimulationRevision;
                entry.Galaxy = demo.Log.Start.WorldPath.Contains("/galaxy/world", StringComparison.Ordinal);
                entry.Mission = demo.Log.Start.Mission;
                entry.Seconds = demo.Log.TickCount() / 60;
                entry.Metadata = demo.GameVersion;
                if (demo.RecordedAt is { Length: > 0 } at)
                    entry.Metadata += (entry.Metadata.Length == 0 ? "" : "  ") + (at.Length >= 16 && at[10] == 'T' ? $"{at[..10]} {at.Substring(11, 5)} UTC" : at);
                string worldPath = resolveWorld(demo);
                entry.Status = DemoWorldStatus(demo, worldPath, ByteText.Read(worldPath));
            }
            entries.Add(entry);
        }
        return entries;
    }

    /// <summary>The newest first.</summary>
    public static List<string> ListSharedDemos()
    {
        if (!Directory.Exists(SharedDemoDir())) return [];
        return Directory.GetFiles(SharedDemoDir(), "*.gdemo").Select(path => path.Replace('\\', '/'))
            .OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(path => path, StringComparer.Ordinal).ToList();
    }

    public static DemoLoadStatus ImportDemo(string source, int slot)
    {
        if (ByteText.Read(source) is not { } text) return DemoLoadStatus.Missing;
        var status = ParseDemo(text, kDemoSimulationRevision, out _);
        if (status != DemoLoadStatus.Ok) return status;
        return ByteText.Write(UserDemoPath(slot), text) ? DemoLoadStatus.Ok : DemoLoadStatus.Missing;
    }

    public static DemoLoadStatus ParseDemo(string text, int expectedRevision, out DemoRecording demo, bool acceptOtherRevision = false)
    {
        demo = new DemoRecording();
        if (ResumeLog.VerifiedBody(text) is not { } body) return DemoLoadStatus.Corrupt;
        var input = new TextScanner(body);
        var parsed = new DemoRecording();
        if (!input.Word(out string magic) || !input.Int(out int format) || magic != kMagic) return DemoLoadStatus.Corrupt;
        if (format is not (1 or kDemoFormatVersion)) return DemoLoadStatus.IncompatibleFormat;
        if (!input.Int(out parsed.SimulationRevision) || !input.Quoted(out string title) || !input.Quoted(out string build) || title.Length > kMaxTitle ||
            build.Length > 4096) return DemoLoadStatus.Corrupt;
        parsed.Title = ByteText.ToUtf8(title);
        parsed.Log.Start.Build = ByteText.ToUtf8(build);
        if (format == 2)
        {
            char[] never = ['\r', '\n', '\0'];
            if (!input.Word(out string tag) || !input.Quoted(out parsed.GameVersion) || tag != "VERSION" || parsed.GameVersion.Length > 128 ||
                parsed.GameVersion.IndexOfAny(never) >= 0) return DemoLoadStatus.Corrupt;
            if (!input.Word(out tag) || !input.Quoted(out parsed.RecordedAt) || tag != "RECORDED_AT" || parsed.RecordedAt.Length > 20 ||
                parsed.RecordedAt.IndexOfAny(never) >= 0) return DemoLoadStatus.Corrupt;
            if (!input.Word(out tag) || !input.Bool(out bool hasWorld) || tag != "WORLD") return DemoLoadStatus.Corrupt;
            if (hasWorld)
            {
                if (!input.ULong(out ulong length) || length > kMaxWorldBytes || !input.Quoted(out string encoded)) return DemoLoadStatus.Corrupt;
                byte[] bytes = new byte[length];
                if (!Convert.TryFromBase64String(encoded, bytes, out int written) || (ulong)written != length || Convert.ToBase64String(bytes) != encoded)
                    return DemoLoadStatus.Corrupt;
                parsed.WorldBytes = Encoding.Latin1.GetString(bytes);
            }
        }
        if (!input.ULong(out ulong entries) || entries > kMaxSignatureEntries) return DemoLoadStatus.Corrupt;
        var names = new HashSet<string>();
        for (ulong i = 0; i < entries; ++i)
        {
            if (!input.Quoted(out string name) || !input.ULong(out ulong hash) || name.Length is 0 or > 64 || !names.Add(name))
                return DemoLoadStatus.Corrupt;
            parsed.EndSignature.Add((name, hash));
        }
        if (!ResumeLog.ReadBody(input, parsed.Log)) return DemoLoadStatus.Corrupt;
        input.SkipSpace();
        if (!input.AtEnd) return DemoLoadStatus.Corrupt;
        if (parsed.Log.Start.Speed != 1 || parsed.Log.Runs.Count == 0 || parsed.Log.TickCount() > kDemoMaxTicks) return DemoLoadStatus.Corrupt;
        if (parsed.WorldBytes != null && ResumeLog.HashBytes(parsed.WorldBytes) != parsed.Log.Start.WorldHash) return DemoLoadStatus.Corrupt;
        if (!acceptOtherRevision && parsed.SimulationRevision != expectedRevision) return DemoLoadStatus.IncompatibleRevision;
        demo = parsed;
        return DemoLoadStatus.Ok;
    }

    public static DemoLoadStatus DemoWorldStatus(DemoRecording demo, string path, string? worldBytes)
    {
        if (worldBytes != null && demo.Log.MatchesWorld(path, ResumeLog.HashBytes(worldBytes))) return DemoLoadStatus.Ok;
        if (demo.WorldBytes != null)
            return ResumeLog.HashBytes(demo.WorldBytes) == demo.Log.Start.WorldHash ? DemoLoadStatus.OwnWorld : DemoLoadStatus.Corrupt;
        return worldBytes != null ? DemoLoadStatus.WorldChanged : DemoLoadStatus.WorldMissing;
    }

    /// <summary>The demo's own world as a file.</summary>
    public static string? CacheDemoWorld(DemoRecording demo)
    {
        if (demo.WorldBytes == null || demo.WorldBytes.Length > kMaxWorldBytes || ResumeLog.HashBytes(demo.WorldBytes) != demo.Log.Start.WorldHash)
            return null;
        string target = $"{UserDemoDir()}/worlds/{demo.Log.Start.WorldHash}.vwr";
        if (ResumeLog.HashFile(target) == demo.Log.Start.WorldHash) return target;
        return ByteText.Write(target, demo.WorldBytes) ? target : null;
    }

    public static List<(string Name, ulong Hash)> HashDemoSignature(SortedDictionary<string, string> signature) =>
        signature.Select(entry => (entry.Key, ResumeLog.HashBytes(ByteText.FromUtf8(entry.Value)))).ToList();

    public static List<string> DemoSignatureDifferences(List<(string Name, ulong Hash)> expected, List<(string Name, ulong Hash)> actual)
    {
        var want = new SortedDictionary<string, ulong>(expected.ToDictionary(e => e.Name, e => e.Hash), StringComparer.Ordinal);
        var have = new SortedDictionary<string, ulong>(actual.ToDictionary(e => e.Name, e => e.Hash), StringComparer.Ordinal);
        var different = want.Where(entry => !have.TryGetValue(entry.Key, out ulong hash) || hash != entry.Value).Select(entry => entry.Key).ToList();
        different.AddRange(have.Keys.Where(name => !want.ContainsKey(name)));
        return different;
    }

    /// <summary>The demos after the current one, around to it again.</summary>
    public static List<int> DemoOrderAfter(int current, int count)
    {
        int start = current >= 1 && current <= count ? current : 0;
        return Enumerable.Range(1, Math.Max(0, count)).Select(i => (start + i - 1) % count + 1).ToList();
    }
}

/// <summary>What of the live input ends a demo or keeps the next from starting. The keys are sorted.</summary>
public sealed class DemoLiveInput
{
    public List<int> Keys = [], KeyEvents = [];
    public int MouseX, MouseY, Wheel;
    public uint MouseButtons, PadButtons;
    public int Touches, TouchPresses;

    public static bool Activity(DemoLiveInput previous, DemoLiveInput now) =>
        now.Keys.Count != 0 || now.KeyEvents.Count != 0 || now.MouseButtons != 0 || now.PadButtons != 0 || now.Touches > 0 || now.TouchPresses > 0 ||
        now.Wheel != previous.Wheel || now.MouseX != previous.MouseX || now.MouseY != previous.MouseY;

    public static bool NewPress(DemoLiveInput previous, DemoLiveInput now) =>
        now.Keys.Exists(key => !previous.Keys.Contains(key)) || now.KeyEvents.Exists(key => !previous.Keys.Contains(key)) ||
        (now.MouseButtons & ~previous.MouseButtons) != 0 || (now.PadButtons & ~previous.PadButtons) != 0 || now.Wheel != previous.Wheel ||
        now.TouchPresses > 0 || now.Touches > previous.Touches;

    public static bool Held(DemoLiveInput now) => now.Keys.Count != 0 || now.MouseButtons != 0 || now.PadButtons != 0 || now.Touches > 0;
}

public sealed class DemoIdleTimer(float seconds = DemoReplay.kDemoIdleSeconds)
{
    public float Elapsed { get; private set; }
    public void Reset() => Elapsed = 0.0f;

    public bool Update(float elapsedSeconds, bool eligible, bool activity)
    {
        if (!eligible || activity)
        {
            Elapsed = 0.0f;
            return false;
        }
        Elapsed += Std.Max(0.0f, elapsedSeconds);
        if (Elapsed < seconds) return false;
        Elapsed = 0.0f;
        return true;
    }
}
