using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GalaxyEggbert.Game;

/// <summary>A player's progress.</summary>
public sealed class GamerSlot
{
    public int Lives = 3;
    public int MissionNumber;
    public int LastWorld = 1;
    public bool HasProgress;
    public readonly bool[] DoorsUnlocked = new bool[200];

    public GamerSlot Clone()
    {
        var copy = new GamerSlot { Lives = Lives, MissionNumber = MissionNumber, LastWorld = LastWorld, HasProgress = HasProgress };
        DoorsUnlocked.CopyTo(copy.DoorsUnlocked, 0);
        return copy;
    }

    public bool Same(GamerSlot other) => Lives == other.Lives && MissionNumber == other.MissionNumber && LastWorld == other.LastWorld &&
        HasProgress == other.HasProgress && DoorsUnlocked.AsSpan().SequenceEqual(other.DoorsUnlocked);
}

/// <summary>savedata.txt: the settings, the three players and their galaxies. The same file as the original's.</summary>
public sealed class SaveData
{
    public const int kGamerCount = 3;
    public const bool kTerrainReliefDefault = false;
    public const int kEffectsLevelUltra = 4;
    public const int kEffectsLevelDefault = 0;
    public const int kMaxNickname = 15;
    public static readonly int[] kFrameRates = [60, 120, 144, 240];

    private GamerSlot[] gamers_ = [new(), new(), new()];
    private GamerSlot[] galaxies_ = [new(), new(), new()];
    private string[] nicknames_ = ["", "", ""];
    private int effectsVolume_ = 100, musicVolume_ = 100, accelSensitivity_ = 50, effectsLevel_ = kEffectsLevelDefault, frameRate_ = 60;
    private int textureScale_, selectedGamer_;

    public bool Fullscreen { get; set; }
    public bool SoundEnabled { get; set; } = true;
    public bool JumpRight { get; set; } = true;
    public bool AutoZoom { get; set; } = true;
    public bool AccelActive { get; set; }
    public bool TerrainRelief { get; set; } = kTerrainReliefDefault;
    /// <summary>The chosen language's code, empty: the system's.</summary>
    public string Language { get; set; } = "";
    public bool GalaxyMode { get; set; }

    public static int ClampVolume(int volume) => Math.Clamp(volume, 0, 100);
    public int EffectsVolume { get => effectsVolume_; set => effectsVolume_ = ClampVolume(value); }
    public int MusicVolume { get => musicVolume_; set => musicVolume_ = ClampVolume(value); }
    public int AccelSensitivity { get => accelSensitivity_; set => accelSensitivity_ = ClampVolume(value); }
    public int EffectsLevel { get => effectsLevel_; set => effectsLevel_ = Math.Clamp(value, 0, kEffectsLevelUltra); }
    public int FrameRate { get => frameRate_; set => frameRate_ = kFrameRates.Contains(value) ? value : 60; }
    /// <summary>1 or 2, 0: by the display.</summary>
    public int TextureScale { get => textureScale_; set => textureScale_ = value is 1 or 2 ? value : 0; }
    public int SelectedGamer { get => selectedGamer_; set => selectedGamer_ = Math.Clamp(value, 0, kGamerCount - 1); }

    public static int NextFrameRate(int rate)
    {
        int at = Array.IndexOf(kFrameRates, rate);
        return at < 0 ? kFrameRates[0] : kFrameRates[(at + 1) % kFrameRates.Length];
    }

    private GamerSlot Current => GalaxyMode ? galaxies_[selectedGamer_] : gamers_[selectedGamer_];

    public int LivesForGamer(int gamer) => gamers_[gamer].Lives;
    public bool HasProgressForGamer(int gamer) => gamers_[gamer].HasProgress;
    public int SecondaryGatesForGamer(int gamer) => gamers_[gamer].DoorsUnlocked.Take(180).Count(open => open);
    public int MainGatesForGamer(int gamer) => gamers_[gamer].DoorsUnlocked.Skip(180).Count(open => open);
    public int Lives { get => Current.Lives; set => Current.Lives = value; }
    public int MissionNumber { get => Current.MissionNumber; set => Current.MissionNumber = value; }
    public int LastWorld { get => Current.LastWorld; set => Current.LastWorld = value; }
    public bool HasProgress { get => Current.HasProgress; set => Current.HasProgress = value; }

    public bool IsMissionDoorUnlocked(int mission) => mission is >= 0 and < 200 && Current.DoorsUnlocked[mission];

    public void UnlockMissionDoor(int mission)
    {
        if (mission is >= 0 and < 200) Current.DoorsUnlocked[mission] = true;
    }

    /// <summary>Everything new but the names, the language and the mode.</summary>
    public void Reset()
    {
        CopyFrom(new SaveData { GalaxyMode = GalaxyMode, nicknames_ = nicknames_, Language = Language });
    }

    public void CopyFrom(SaveData other)
    {
        gamers_ = Array.ConvertAll(other.gamers_, slot => slot.Clone());
        galaxies_ = Array.ConvertAll(other.galaxies_, slot => slot.Clone());
        nicknames_ = [.. other.nicknames_];
        (effectsVolume_, musicVolume_, accelSensitivity_) = (other.effectsVolume_, other.musicVolume_, other.accelSensitivity_);
        (effectsLevel_, frameRate_, textureScale_, selectedGamer_) = (other.effectsLevel_, other.frameRate_, other.textureScale_, other.selectedGamer_);
        (Fullscreen, SoundEnabled, JumpRight, AutoZoom) = (other.Fullscreen, other.SoundEnabled, other.JumpRight, other.AutoZoom);
        (AccelActive, TerrainRelief, Language, GalaxyMode) = (other.AccelActive, other.TerrainRelief, other.Language, other.GalaxyMode);
    }

    public SaveData Clone()
    {
        var copy = new SaveData();
        copy.CopyFrom(this);
        return copy;
    }

    public string Nickname(int gamer) => nicknames_[Math.Clamp(gamer, 0, kGamerCount - 1)];
    public void SetNickname(int gamer, string nickname) => nicknames_[Math.Clamp(gamer, 0, kGamerCount - 1)] = CleanNickname(nickname);

    public string PlayerName(int gamer)
    {
        string nickname = Nickname(gamer);
        return nickname.Length != 0 ? nickname : Localization.TrFormat("Player {0}", ((char)('A' + Math.Clamp(gamer, 0, kGamerCount - 1))).ToString());
    }

    /// <summary>Printable ASCII, at most 15 characters, no spaces around.</summary>
    public static string CleanNickname(string text) => string.Concat(text.Where(c => c is >= ' ' and < '\x7f').Take(kMaxNickname)).Trim(' ');

    public void ResetGalaxyProgress(int gamer) => galaxies_[Math.Clamp(gamer, 0, kGamerCount - 1)] = new GamerSlot();
    public int GalaxyGatesForGamer(int gamer) => GalaxyProgress(gamer).DoorsUnlocked.Count(open => open);
    public GamerSlot GalaxyProgress(int gamer) => galaxies_[Math.Clamp(gamer, 0, kGamerCount - 1)];

    private static string SavePath => UserFolder.UserPath("savedata.txt");

    public void Load()
    {
        if (!File.Exists(SavePath)) return;
        using var file = new StreamReader(SavePath);
        Read(file);
    }

    public void Save()
    {
        try
        {
            using var file = new StreamWriter(SavePath, false, new UTF8Encoding(false));
            Write(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"SaveData: could not write {SavePath}");
        }
    }

    /// <summary>std::atoi: the number at the start of a text, 0 without one.</summary>
    public static int Atoi(string text)
    {
        text = text.TrimStart();
        int end = text.Length != 0 && text[0] is '-' or '+' ? 1 : 0;
        while (end < text.Length && char.IsAsciiDigit(text[end])) ++end;
        return long.TryParse(text.AsSpan(0, end), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value) ? unchecked((int)value) : 0;
    }

    public void Read(TextReader input)
    {
        while (input.ReadLine() is { } line)
        {
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            string key = line[..eq], value = line[(eq + 1)..];
            bool on = value == "1";
            switch (key)
            {
                case "fullscreen": Fullscreen = on; break;
                case "soundEnabled": SoundEnabled = on; break;
                case "jumpRight": JumpRight = on; break;
                case "autoZoom": AutoZoom = on; break;
                case "accelActive": AccelActive = on; break;
                case "effectsVolume": EffectsVolume = Atoi(value); break;
                case "musicVolume": MusicVolume = Atoi(value); break;
                case "terrainRelief": TerrainRelief = on; break;
                case "effectsLevel": EffectsLevel = Atoi(value); break;
                case "language": Language = Localization.ParseLanguage(value) is { } l ? Localization.LanguageCode(l) : ""; break;
                case "frameRate": FrameRate = Atoi(value); break;
                case "textureScale": TextureScale = Atoi(value); break;
                case "effects3d": EffectsLevel = on ? 3 : 0; break; // before there were levels
                case "accelSensitivity": AccelSensitivity = Atoi(value); break;
                case "selectedGamer":
                    if (Atoi(value) is >= 0 and < kGamerCount) selectedGamer_ = Atoi(value);
                    break;
                default: ReadSlot(key, value); break;
            }
        }
    }

    private void ReadSlot(string key, string value)
    {
        bool galaxy = key.StartsWith("galaxy", StringComparison.Ordinal);
        if (!galaxy && !key.StartsWith("gamer", StringComparison.Ordinal)) return;
        int digit = galaxy ? 6 : 5;
        if (key.Length <= digit + 1 || key[digit + 1] != '.') return;
        int gamer = key[digit] - '0';
        if (gamer is < 0 or >= kGamerCount) return;
        var slot = galaxy ? galaxies_[gamer] : gamers_[gamer];
        switch (key[(digit + 2)..])
        {
            case "nickname" when !galaxy: nicknames_[gamer] = CleanNickname(value); break;
            case "lives": slot.Lives = Atoi(value); break;
            case "missionNumber": slot.MissionNumber = Atoi(value); break;
            case "lastWorld": slot.LastWorld = Atoi(value); break;
            case "hasProgress": slot.HasProgress = value == "1"; break;
            case "doorsUnlocked":
                for (int i = 0; i < slot.DoorsUnlocked.Length && i < value.Length; ++i) slot.DoorsUnlocked[i] = value[i] == '1';
                break;
        }
    }

    public void Write(TextWriter output)
    {
        void Line(string key, object value) => output.Write(string.Create(CultureInfo.InvariantCulture, $"{key}={value}\n"));
        void Flag(string key, bool value) => Line(key, value ? 1 : 0);
        void Slot(string prefix, GamerSlot slot)
        {
            Line(prefix + ".lives", slot.Lives);
            Line(prefix + ".missionNumber", slot.MissionNumber);
            Line(prefix + ".lastWorld", slot.LastWorld);
            Flag(prefix + ".hasProgress", slot.HasProgress);
            Line(prefix + ".doorsUnlocked", string.Concat(slot.DoorsUnlocked.Select(open => open ? '1' : '0')));
        }
        Flag("soundEnabled", SoundEnabled);
        Flag("jumpRight", JumpRight);
        Flag("autoZoom", AutoZoom);
        Flag("accelActive", AccelActive);
        Line("effectsVolume", effectsVolume_);
        Line("musicVolume", musicVolume_);
        Line("accelSensitivity", accelSensitivity_);
        Flag("fullscreen", Fullscreen);
        Flag("terrainRelief", TerrainRelief);
        Line("effectsLevel", effectsLevel_);
        Line("frameRate", frameRate_);
        if (Language.Length != 0) Line("language", Language);
        Line("textureScale", textureScale_);
        Line("selectedGamer", selectedGamer_);
        for (int gamer = 0; gamer < kGamerCount; ++gamer)
        {
            Slot("gamer" + gamer, gamers_[gamer]);
            if (nicknames_[gamer].Length != 0) Line($"gamer{gamer}.nickname", nicknames_[gamer]);
        }
        for (int gamer = 0; gamer < kGamerCount; ++gamer)
            if (!galaxies_[gamer].Same(new GamerSlot())) Slot("galaxy" + gamer, galaxies_[gamer]);
    }
}
