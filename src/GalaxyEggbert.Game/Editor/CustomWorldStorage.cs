using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GalaxyEggbert.Def;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Editor;

/// <summary>A galaxy in one file: its worlds and its players' recordings, as byte strings.</summary>
public sealed class GalaxyPack
{
    public SortedDictionary<int, string> Worlds = [];
    public SortedDictionary<int, string> Demos = [];
    public string Name = "";
}

/// <summary>The files of the player's own worlds: ten slots of each player, their backups, the edited campaign and the galaxies.
/// A failed file operation is reported by the result, never thrown.</summary>
public static class CustomWorldStorage
{
    public const int kCustomWorldSlotCount = 10;
    public const int kBackupGenerations = 3;
    public const int kGalaxyWorldCount = 14;
    public const int kGalaxyMissionsPerWorld = 8;
    public const int kGalaxyBonusMission = 199;
    public const string kGalaxyPackExtension = ".galaxy";
    public const int kGalaxyNameMax = 24;
    public const float kEditorStarterSpawnRenderX = 1.0f, kEditorStarterSpawnY = 1.0f, kEditorStarterSpawnRenderZ = 0.0f;

    private const string kGalaxyPackHeader = "GALAXY_PACK 1\n";
    private const int kGalaxyPackMaxWorld = 64 * 1024 * 1024;

    // ---- file operations that say whether they succeeded ----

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

    private static bool MakeFolder(string folder) => Try(() => Directory.CreateDirectory(folder));
    private static bool Copy(string from, string to, bool overwrite) =>
        File.Exists(from) && (overwrite || !File.Exists(to)) && Try(() => File.Copy(from, to, overwrite));
    private static bool Rename(string from, string to) => File.Exists(from) && Try(() => File.Move(from, to, true));
    private static bool WriteText(string path, string bytes) => Try(() => File.WriteAllBytes(path, Encoding.Latin1.GetBytes(bytes)));

    private static string Parent(string path) => (Path.GetDirectoryName(path) ?? "").Replace('\\', '/');
    private static string Stem(string path) => Path.GetFileNameWithoutExtension(path);

    private static List<string> FilesOf(string folder, string extension)
    {
        List<string> files = [];
        if (Directory.Exists(folder))
            Try(() =>
            {
                foreach (string file in Directory.EnumerateFiles(folder))
                    if (Path.GetExtension(file) == extension) files.Add(folder + "/" + Path.GetFileName(file));
            });
        return files;
    }

    /// <summary>The newest first.</summary>
    private static List<string> NewestFirst(List<string> files)
    {
        var dated = files.ConvertAll(path => (Time: File.GetLastWriteTimeUtc(path), Path: path));
        dated.Sort((a, b) => a.Time != b.Time ? b.Time.CompareTo(a.Time) : string.CompareOrdinal(a.Path, b.Path));
        return dated.ConvertAll(entry => entry.Path);
    }

    // ---- a player's worlds ----

    public static string CustomWorldsRoot() => UserFolder.UserPath("customworlds").Replace('\\', '/');
    public static string CustomWorldsDir(int gamerSlot) => $"{CustomWorldsRoot()}/gamer{gamerSlot}";
    public static string SlotWorldPath(int gamerSlot, int slot) => $"{CustomWorldsDir(gamerSlot)}/custom_{slot:000}.vwr";

    public static List<string> ListCustomWorlds(int gamerSlot)
    {
        var worlds = FilesOf(CustomWorldsDir(gamerSlot), ".vwr");
        worlds.Sort(string.CompareOrdinal);
        return worlds;
    }

    /// <summary>Worlds of the time before the slots.</summary>
    public static List<string> ListOlderCustomWorlds(int gamerSlot)
    {
        HashSet<string> slots = [];
        for (int slot = 1; slot <= kCustomWorldSlotCount; ++slot) slots.Add(SlotWorldPath(gamerSlot, slot));
        return ListCustomWorlds(gamerSlot).FindAll(path => !slots.Contains(path));
    }

    /// <summary>The first free slot's file, empty when all are taken.</summary>
    public static string NextNewWorldPath(int gamerSlot)
    {
        MakeFolder(CustomWorldsDir(gamerSlot));
        for (int slot = 1; slot <= kCustomWorldSlotCount; ++slot)
            if (SlotWorldPath(gamerSlot, slot) is var path && !File.Exists(path)) return path;
        return "";
    }

    public static string CopyIntoFreeSlot(int gamerSlot, string source)
    {
        string target = NextNewWorldPath(gamerSlot);
        return target.Length != 0 && Copy(source, target, false) ? target : "";
    }

    // ---- backups ----

    public static string BackupPath(string world, int generation) =>
        $"{Parent(world)}/backups/{Stem(world)}.{generation}{Path.GetExtension(world)}";

    public static int BackupCount(string world)
    {
        int count = 0;
        while (count < kBackupGenerations && File.Exists(BackupPath(world, count + 1))) ++count;
        return count;
    }

    private static bool RotateBackups(string world, Func<int, string> path)
    {
        if (!File.Exists(world)) return false;
        MakeFolder(Parent(path(1)));
        ByteText.Remove(path(kBackupGenerations));
        for (int generation = kBackupGenerations - 1; generation >= 1; --generation) Rename(path(generation), path(generation + 1));
        return Copy(world, path(1), true);
    }

    public static bool BackUpWorld(string world) => RotateBackups(world, generation => BackupPath(world, generation));

    public static bool BackUpWorldTo(string world, string backupDir) =>
        RotateBackups(world, generation => $"{backupDir}/{Stem(world)}.{generation}{Path.GetExtension(world)}");

    /// <summary>The newest backup becomes the world and the world the oldest backup, so that going round comes back to it.</summary>
    public static bool RestoreBackup(string world)
    {
        int count = BackupCount(world);
        if (count == 0) return false;
        bool present = File.Exists(world);
        string swap = $"{Parent(world)}/backups/{Stem(world)}.swap.vwr";
        if (present && !Rename(world, swap)) return false;
        Rename(BackupPath(world, 1), world);
        for (int generation = 2; generation <= count; ++generation) Rename(BackupPath(world, generation), BackupPath(world, generation - 1));
        if (present) Rename(swap, BackupPath(world, count));
        ByteText.Remove(ThumbnailPath(world));
        return true;
    }

    public static bool DeleteSlotWorld(string world)
    {
        BackUpWorld(world);
        ByteText.Remove(ThumbnailPath(world));
        return ByteText.Remove(world);
    }

    public static string ThumbnailPath(string world) => Path.ChangeExtension(world, ".png");

    // ---- the edited campaign ----

    public static string CampaignBackupsDir() => CustomWorldsRoot() + "/campaign-backups";
    public static string CampaignEditsDir() => CustomWorldsRoot() + "/campaign-edits";
    public static string CampaignOriginalsDir() => CustomWorldsRoot() + "/campaign-originals";

    public static bool HasCampaignEdit(string world)
    {
        string name = Path.GetFileName(world);
        return name.Length != 0 && ByteText.Read($"{CampaignEditsDir()}/{name}") is { } edit && ByteText.Read(world) == edit;
    }

    /// <summary>Keeps the shipped world before its first edit.</summary>
    public static void KeepCampaignOriginal(string world, string originalsDir)
    {
        if (originalsDir.Length == 0 || !File.Exists(world)) return;
        string kept = $"{originalsDir}/{Path.GetFileName(world)}";
        if (HasCampaignEdit(world) && File.Exists(kept)) return;
        MakeFolder(originalsDir);
        Copy(world, kept, true);
    }

    public static bool RevertCampaignEdit(string world, string originalsDir)
    {
        string name = Path.GetFileName(world);
        ByteText.Remove($"{CampaignEditsDir()}/{name}");
        string kept = $"{originalsDir}/{name}";
        if (originalsDir.Length == 0 || !Copy(kept, world, true)) return false;
        ByteText.Remove(kept);
        return true;
    }

    /// <summary>Puts the player's edited campaign worlds over the shipped ones (after an update); how many.</summary>
    public static int ApplyCampaignEdits(string worldsDir, string originalsDir = "")
    {
        int copied = 0;
        foreach (string path in FilesOf(CampaignEditsDir(), ".vwr"))
        {
            string name = Path.GetFileName(path), target = $"{worldsDir}/{name}";
            if (name.Length != 12 || !name.StartsWith("world", StringComparison.Ordinal) || !name[5..8].All(char.IsAsciiDigit)) continue;
            if (originalsDir.Length != 0) KeepCampaignOriginal(target, originalsDir);
            if (Copy(path, target, true)) ++copied;
        }
        return copied;
    }

    // ---- shared worlds ----

    public static string SharedWorldsDir() => CustomWorldsRoot() + "/shared";
    public static List<string> ListSharedWorlds() => NewestFirst(FilesOf(SharedWorldsDir(), ".vwr"));

    private static string PlayerName(int gamerSlot) => gamerSlot is >= 0 and <= 2 ? ((char)('A' + gamerSlot)).ToString() : $"player{gamerSlot}";
    public static string ExportName(int gamerSlot, int slot) => $"{PlayerName(gamerSlot)}-world-{slot}.vwr";

    public static string ExportWorld(int gamerSlot, int slot)
    {
        string source = SlotWorldPath(gamerSlot, slot);
        if (!File.Exists(source)) return "";
        MakeFolder(SharedWorldsDir());
        string target = $"{SharedWorldsDir()}/{ExportName(gamerSlot, slot)}";
        return Copy(source, target, true) ? target : "";
    }

    /// <summary>Puts the showcase world in the first slot, once.</summary>
    public static bool SeedShowcaseSlot(int gamerSlot, string showcase)
    {
        string marker = CustomWorldsDir(gamerSlot) + "/.demo-seeded";
        if (File.Exists(marker) || !File.Exists(showcase)) return false;
        MakeFolder(CustomWorldsDir(gamerSlot));
        bool copied = Copy(showcase, SlotWorldPath(gamerSlot, 1), false);
        WriteText(marker, copied ? "slot 1 seeded from the showcase world\n" : "slot 1 was taken; not seeded\n");
        return copied;
    }

    /// <summary>Puts the gallery in a free slot once, and a newer gallery over it while the player has not changed it.</summary>
    public static bool SeedGallerySlot(int gamerSlot, string gallery)
    {
        if (ByteText.Read(gallery) is not { } shippedBytes) return false;
        MakeFolder(CustomWorldsDir(gamerSlot));
        string marker = CustomWorldsDir(gamerSlot) + "/.gallery-seeded";
        ulong shipped = BytesHash(shippedBytes);
        int slot = 0;
        if (ByteText.Read(marker) is { } text)
        {
            var words = new TextScanner(text);
            bool read = words.Word(out string a) && a == "slot" & words.Int(out slot) && words.Word(out string b) && b == "hash";
            if (!read | !words.ULong(out ulong copiedHash) || slot < 1 || slot > kCustomWorldSlotCount) return false;
            if (ByteText.Read(SlotWorldPath(gamerSlot, slot)) is not { } copy || BytesHash(copy) != copiedHash || copiedHash == shipped) return false;
        }
        else
        {
            for (int candidate = 1; candidate <= kCustomWorldSlotCount && slot == 0; ++candidate)
                if (!File.Exists(SlotWorldPath(gamerSlot, candidate))) slot = candidate;
        }
        bool copied = slot != 0 && Copy(gallery, SlotWorldPath(gamerSlot, slot), true);
        WriteText(marker, copied ? $"slot {slot} hash {shipped}\n" : "slot 0 hash 0\n");
        return copied;
    }

    // ---- new worlds ----

    /// <summary>A new world: nine stones, a treasure and the goal.</summary>
    public static World CreateEditorStarterWorld()
    {
        const int kCenter = 50;
        var world = new World();
        PlaceFloor(world);
        void Place(ObjectType type, int x, int y, int z) => MoveObjects.Place(world, new MoveObjectRecord
        {
            Type = type, PosStartX = x, PosStartY = y, PosStartZ = z, PosEndX = x, PosEndY = y, PosEndZ = z,
        });
        Place(ObjectType.ObjectType5, kCenter, 1, kCenter);
        Place(ObjectType.ObjectType7, kCenter - 1, 1, kCenter);
        PlayerStarts.Set(world, new PlayerStart(PlayerStartColor.Yellow, kCenter + 1, 1, kCenter, 1));
        return world;
    }

    private static void PlaceFloor(World world)
    {
        for (int x = 49; x <= 51; ++x)
            for (int z = 49; z <= 51; ++z) world.SetBlock(x, 0, z, Block.Make(BlockTypes.RockPile));
    }

    /// <summary>A galaxy's new place: a mission, or a hub with a door.</summary>
    public static World CreateGalaxyStarterWorld(int mission)
    {
        World world;
        if (mission != 1 && mission % 10 != 0)
        {
            world = CreateEditorStarterWorld();
            world.SetSpawnPoint(51, 1, 50);
        }
        else
        {
            world = new World();
            PlaceFloor(world);
            world.SetBlock(50, 1, 49, Block.Make(mission == 1 ? BlockTypes.WorldSelect1 : BlockTypes.MissionSign1));
            if (mission != 1) world.SetBlock(49, 1, 51, Block.Make(BlockTypes.ReturnSign));
            world.SetSpawnPoint(50, 1, 51);
        }
        world.MissionNumber = (uint)mission;
        return world;
    }

    // ---- galaxies ----

    public static string GalaxyDir(int gamerSlot) => CustomWorldsDir(gamerSlot) + "/galaxy";
    public static string GalaxyWorldPath(int gamerSlot, int mission) => $"{GalaxyDir(gamerSlot)}/world{mission:000}.vwr";

    public static bool IsGalaxyMission(int mission) =>
        mission is 1 or kGalaxyBonusMission || mission / 10 is >= 1 and <= kGalaxyWorldCount && mission % 10 <= kGalaxyMissionsPerWorld;

    /// <summary>The player and the mission of a galaxy's world file.</summary>
    public static (int Gamer, int Mission)? ParseGalaxyWorldPath(string path)
    {
        path = path.Replace('\\', '/');
        for (int gamer = 0; gamer < 3; ++gamer)
        {
            string prefix = GalaxyDir(gamer) + "/world";
            if (path.Length != prefix.Length + 7 || !path.StartsWith(prefix, StringComparison.Ordinal) ||
                !path.EndsWith(".vwr", StringComparison.Ordinal)) continue;
            string digits = path.Substring(prefix.Length, 3);
            if (!digits.All(char.IsAsciiDigit)) return null;
            int mission = (digits[0] - '0') * 100 + (digits[1] - '0') * 10 + (digits[2] - '0');
            return IsGalaxyMission(mission) ? (gamer, mission) : null;
        }
        return null;
    }

    public static string GalaxyMissionName(int mission) => mission switch
    {
        1 => "Main hub",
        kGalaxyBonusMission => "Bonus world",
        _ => mission % 10 == 0 ? $"World {mission / 10}" : $"World {mission / 10}, mission {mission % 10}",
    };

    /// <summary>The same in the player's language.</summary>
    public static string GalaxyMissionLabel(int mission) => mission switch
    {
        1 => Tr("Main hub"),
        kGalaxyBonusMission => Tr("Bonus world"),
        _ => mission % 10 == 0 ? TrFormat("World {0}", $"{mission / 10}") : TrFormat("World {0}, mission {1}", $"{mission / 10}", $"{mission % 10}"),
    };

    private static ulong BytesHash(string bytes)
    {
        ulong hash = 1469598103934665603ul;
        foreach (char c in bytes) hash = unchecked((hash ^ c) * 1099511628211ul);
        return hash;
    }

    /// <summary>The recordings' positions that were played in this player's galaxy.</summary>
    public static List<int> GalaxyRecordings(int gamerSlot)
    {
        List<int> positions = [];
        for (int position = 1; position <= DemoReplay.kDemoSlotCount; ++position)
            if (ByteText.Read(DemoReplay.UserDemoPath(position)) is { } text && ParsesAsDemo(text, out var demo) &&
                ParseGalaxyWorldPath(demo.Log.Start.WorldPath) is { } galaxy && galaxy.Gamer == gamerSlot) positions.Add(position);
        return positions;
    }

    private static bool ParsesAsDemo(string text, out DemoRecording demo) =>
        DemoReplay.ParseDemo(text, DemoReplay.kDemoSimulationRevision, out demo) == DemoLoadStatus.Ok;

    public static string SanitizeGalaxyName(string name)
    {
        var result = new StringBuilder();
        foreach (char c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not (' ' or '-' or '\'')) continue;
            if (c == ' ' && (result.Length == 0 || result[^1] == ' ')) continue;
            if (result.Length < kGalaxyNameMax) result.Append(c);
        }
        return result.ToString().TrimEnd(' ');
    }

    public static string GalaxyName(int gamerSlot) => ByteText.Read(GalaxyDir(gamerSlot) + "/name.txt") is { } text ? SanitizeGalaxyName(text) : "";

    public static bool SetGalaxyName(int gamerSlot, string name)
    {
        string clean = SanitizeGalaxyName(name), path = GalaxyDir(gamerSlot) + "/name.txt";
        if (clean.Length == 0)
        {
            ByteText.Remove(path);
            return true;
        }
        MakeFolder(GalaxyDir(gamerSlot));
        return WriteText(path, clean);
    }

    /// <summary>A pack's name without reading its worlds.</summary>
    public static string PeekGalaxyPackName(string pack)
    {
        if (ByteText.Read(pack) is not { } bytes || !bytes.StartsWith(kGalaxyPackHeader, StringComparison.Ordinal)) return "";
        for (long at = kGalaxyPackHeader.Length; at < bytes.Length;)
        {
            int lineEnd = bytes.IndexOf('\n', (int)at);
            if (lineEnd < 0) return "";
            var line = new TextScanner(bytes[(int)at..lineEnd]);
            if (!line.Word(out string word) || word == "END") return "";
            if (word == "name")
                return line.ULong(out ulong length) && length <= 256
                    ? SanitizeGalaxyName(bytes.Substring(lineEnd + 1, Math.Min((int)length, bytes.Length - lineEnd - 1))) : "";
            if (!line.Int(out _) || !line.ULong(out ulong size) || size > int.MaxValue) return "";
            at = lineEnd + 1 + (long)size;
        }
        return "";
    }

    public static string PackGalaxy(int gamerSlot)
    {
        var body = new StringBuilder(kGalaxyPackHeader);
        if (GalaxyName(gamerSlot) is { Length: > 0 } name) body.Append($"name {name.Length}\n").Append(name);
        int places = 0;
        for (int mission = 1; mission < 200; ++mission)
        {
            if (!IsGalaxyMission(mission) || ByteText.Read(GalaxyWorldPath(gamerSlot, mission)) is not { } bytes) continue;
            body.Append($"world {mission} {bytes.Length}\n").Append(bytes);
            ++places;
        }
        if (places == 0) return "";
        foreach (int position in GalaxyRecordings(gamerSlot))
            if (ByteText.Read(DemoReplay.UserDemoPath(position)) is { } bytes) body.Append($"demo {position} {bytes.Length}\n").Append(bytes);
        string packed = body.ToString();
        return $"{packed}END {BytesHash(packed):x16}\n";
    }

    /// <summary>A pack's contents, null when any part of it is damaged.</summary>
    public static GalaxyPack? UnpackGalaxy(string pack)
    {
        const int kFooter = 4 + 16 + 1;
        if (pack.Length < kGalaxyPackHeader.Length + kFooter || !pack.StartsWith(kGalaxyPackHeader, StringComparison.Ordinal)) return null;
        int bodyEnd = pack.Length - kFooter;
        string body = pack[..bodyEnd];
        if (pack[bodyEnd..] != $"END {BytesHash(body):x16}\n") return null;
        var unpacked = new GalaxyPack();
        HashSet<int> demoPositions = [];
        for (int at = kGalaxyPackHeader.Length; at < bodyEnd;)
        {
            int lineEnd = body.IndexOf('\n', at);
            if (lineEnd < 0) return null;
            var line = new TextScanner(body[at..lineEnd]);
            int left = bodyEnd - (lineEnd + 1);
            if (!line.Word(out string word)) return null;
            int number = 0;
            bool named = word == "name";
            if (!named && (word is not ("world" or "demo") || !line.Int(out number))) return null;
            if (!line.ULong(out ulong size) || line.Word(out _) || size > (ulong)left || size > (named ? 256ul : kGalaxyPackMaxWorld)) return null;
            string bytes = body.Substring(lineEnd + 1, (int)size);
            at = lineEnd + 1 + (int)size;
            if (named)
            {
                if (unpacked.Name.Length != 0) return null;
                unpacked.Name = SanitizeGalaxyName(bytes);
            }
            else if (word == "demo")
            {
                if (number < 1 || number > DemoReplay.kDemoSlotCount || !demoPositions.Add(number)) return null;
                if (ParsesAsDemo(bytes, out _)) unpacked.Demos.Add(number, bytes);
            }
            else
            {
                if (!IsGalaxyMission(number) || unpacked.Worlds.ContainsKey(number)) return null;
                try
                {
                    World.LoadFromBytes(Encoding.Latin1.GetBytes(bytes));
                }
                catch (Exception)
                {
                    return null;
                }
                unpacked.Worlds.Add(number, bytes);
            }
        }
        return unpacked.Worlds.Count != 0 ? unpacked : null;
    }

    public static string GalaxyExportName(int gamerSlot) => GalaxyName(gamerSlot) is { Length: > 0 } name
        ? name.Replace(' ', '-').Replace('\'', '-') + kGalaxyPackExtension : $"{PlayerName(gamerSlot)}-galaxy{kGalaxyPackExtension}";

    public static string ExportGalaxy(int gamerSlot)
    {
        string pack = PackGalaxy(gamerSlot);
        if (pack.Length == 0) return "";
        MakeFolder(SharedWorldsDir());
        string target = UserFolder.FreeFileName(SharedWorldsDir(), Stem(GalaxyExportName(gamerSlot)), kGalaxyPackExtension).Replace('\\', '/');
        return ByteText.Write(target, pack) ? target : "";
    }

    private static void DeleteGalaxyWorlds(int gamerSlot)
    {
        for (int mission = 1; mission < 200; ++mission)
            if (IsGalaxyMission(mission) && GalaxyWorldPath(gamerSlot, mission) is var path && File.Exists(path)) DeleteSlotWorld(path);
    }

    /// <summary>Deletes a player's galaxy after packing it; where the pack is, empty when it could not be kept (and nothing is deleted).</summary>
    public static string DeleteGalaxy(int gamerSlot)
    {
        string kept = ExportGalaxy(gamerSlot);
        if (kept.Length == 0) return "";
        DeleteGalaxyWorlds(gamerSlot);
        SetGalaxyName(gamerSlot, "");
        return kept;
    }

    public static List<string> ListSharedGalaxies() => NewestFirst(FilesOf(SharedWorldsDir(), kGalaxyPackExtension));

    /// <summary>Replaces a player's galaxy by a pack; how many worlds were written, -1 for a damaged pack.</summary>
    public static int ImportGalaxy(int gamerSlot, string pack, out int demos)
    {
        demos = 0;
        if (ByteText.Read(pack) is not { } bytes || UnpackGalaxy(bytes) is not { } unpacked) return -1;
        DeleteGalaxyWorlds(gamerSlot);
        MakeFolder(GalaxyDir(gamerSlot));
        SetGalaxyName(gamerSlot, unpacked.Name);
        int written = 0;
        foreach (var (mission, world) in unpacked.Worlds)
            if (WriteText(GalaxyWorldPath(gamerSlot, mission), world)) ++written;
        if (unpacked.Demos.Count != 0) MakeFolder(DemoReplay.SharedDemoDir());
        foreach (var (position, demo) in unpacked.Demos)
            if (WriteText(UserFolder.FreeFileName(DemoReplay.SharedDemoDir(), $"{Stem(pack)}-demo-{position}", ".gdemo"), demo)) ++demos;
        return written;
    }
}

/// <summary>Handing files over in a browser: only the web version has it, on a computer the files are in a folder.</summary>
public static class PlatformFiles
{
    public static bool FileUploadAvailable() => false;
    public static bool OfferDownload(string file, string name) => false;
    public static bool RequestUpload(string directory, string extension = ".vwr") => false;
    public static bool ConsumeUploadDone() => false;
}
