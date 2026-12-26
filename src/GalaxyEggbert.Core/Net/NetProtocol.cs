using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace GalaxyEggbert.Net;

/// <summary>What the messages are about.</summary>
public enum MessageKind : byte
{
    Hello = 1,      // a player who joined, to everyone: version, content, name
    Lobby = 2,      // the host: the world chosen and the four places (also during a match: who is back)
    Team = 3,       // a player's colour (0-3)
    Ready = 4,      // a player ready or not
    Chat = 5,       // a line of chat, to everyone
    Start = 6,      // the host: the match begins in this world
    Pose = 7,       // a player's Blupi, unreliable, about 20 a second
    Events = 8,     // the changes a player's Blupi made to the world, reliable
    Die = 9,        // a player lost a life (the lives left)
    Lost = 10,      // a player died with no life in reserve: out of the match (and who killed him)
    Abandon = 11,   // a player left the match
    Pause = 12,     // a player paused or went on: everyone's game stops (the original's PK_PAUSE)
    Sounds = 13,    // the sounds a player's Blupi made, where (PK_PLAYSOUND / PK_STOPSOUND)
    Lifts = 14,     // the host: lifts at the start of a stop (PK_ASCENSEURSTART / PK_ASCENSEUREND)
    StopCloud = 15, // to one player: his cloud touched another and is gone (PK_STOPCLOUD)
    TimeUp = 16,    // the host: the match's time is over, each place's final rank (Galaxy's, Q-022)
    WorldData = 17, // the host: a piece of the world of his editor chosen for the match (Galaxy's, Q-022)
    Rejoin = 18,    // the host: a player who had dropped is back in the match (Galaxy's, Q-022): to
                    // him the match as it is, to the others that he is back
    Snapshot = 19,  // the host, to the one back: the world's changes since the start (as Events)
}

public sealed class LobbySlot
{
    public bool Present;
    public bool Ready;
    public bool Playing;  // still in the match the host started (back in the lobby: false)
    public byte Team;
    public byte GamerId;  // the session's id of whoever holds the place
    public string Name = "";
}

public sealed class LobbyState
{
    public ushort World = 201; // the multiplayer world (worlds3d/world201.vwr ..., SB2's numbers)
    // The match's settings, the host's (Galaxy's, Q-022): each player's reserve lives (the
    // original's ten) and a time limit in minutes (0: none, the original's last survivor only).
    public byte Lives = NetProtocol.kMultiplayerLives;
    public byte Minutes;
    // A world of the host's editor in place of `World` (0: none): its bytes' hash and its name;
    // WorldData brings it.
    public ulong CustomHash;
    public string CustomName = "";
    public readonly LobbySlot[] Slots = NetProtocol.Filled<LobbySlot>();
}

/// <summary>What a remote machine needs to draw a Blupi: his model's transform as his own machine draws it
/// (hanging, tilted, charred and all), the clip and its time.</summary>
public struct Pose
{
    public Pose() { }
    public uint Tick = 0;           // the sender's simulation tick: an older pose is dropped
    public float X = 0, Y = 0, Z = 0; // where he is (world units)
    public float[] World = new float[12]; // the model's matrix, rows 1-4 without the last column
    public ushort Clip = 0;         // index in the Blupi model's sorted clip names
    public float ClipSeconds = 0;
    public byte Alpha = 255;        // the drink's Hide and the like
    public byte Flags = 0;          // kPoseHidden ...
    public byte Lives = 0;
    public byte Aura = 0;           // his secret power (Def::SecretPower 0-4): the original's m_blupiSec
}

public enum EventKind : byte
{
    ObjectRetired = 1, // a world object (by its index in the world) taken or destroyed
    BlockChanged = 2,  // a cell of the world changed (a door opened, a wall blown)
    ObjectSpawned = 3, // an object a Blupi made (a bomb laid, dynamite lit): its net id
    SpawnRetired = 4,  // such an object gone
}

/// <summary>Id: the object's index, or the spawned object's net id. A, B, C: BlockChanged x, y, z; ObjectSpawned
/// its type, then B-D its end (a shot's) in 1/256 world units; BlockChanged D: the raw block. X, Y, Z:
/// ObjectSpawned, where.</summary>
public record struct WorldEvent(EventKind Kind, int Id = 0, int A = 0, int B = 0, int C = 0, int D = 0,
    float X = 0, float Y = 0, float Z = 0);

/// <summary>A sound a Blupi made (or stopped), at his place: the others play it as a sound of the world.</summary>
public record struct SoundEvent(byte Channel, bool Stop, float X, float Y, float Z);

/// <summary>A lift (by its index in the world) put at the start of its stop at one end (the patrol's step 1, at
/// its start, or 3, at its end), as the host's is.</summary>
public record struct LiftSync(int Index, byte Step);

/// <summary>A lobby place's statistics as the host has them (Rejoin).</summary>
public sealed class ScoreWire
{
    public bool Played;
    public bool Left; // out by leaving (or silence), not knocked out
    public byte Deaths, Kills, Out, Team;
    public string Name = "";
}

public sealed class Message
{
    public MessageKind Kind;
    // Hello
    public uint SimulationRevision;
    public ulong ContentHash;
    public string Name = "";
    // Lobby, Start (world), Team, Ready (Pause: paused), Chat, Die
    public LobbyState Lobby = new();
    public ushort World;
    public ulong WorldHash;
    public byte Team;
    public bool Ready;
    public string Text = "";
    public byte Lives;
    public byte Killer = NetProtocol.kNoKiller; // Die, Lost: the place (0-3) of the player who killed him
    public byte Target;                         // StopCloud: the gamer whose cloud is gone
    public byte Minutes;                        // Start: the time limit (lives: the reserve lives)
    public byte[] Places = new byte[NetProtocol.kMaxPlayers]; // TimeUp: each lobby place's rank (1-4; 0 not in it)
    // Start: the editor's world played (0 none); WorldData: that world's hash, its size, where
    // this piece goes and the piece.
    public ulong CustomHash;
    // Rejoin: the place he plays at (target: his gamer), the match's time played, every place's
    // statistics, where his spawned objects' numbers begin (not those he made before).
    public byte RejoinSlot;
    public float Seconds;
    public ScoreWire[] Scores = NetProtocol.Filled<ScoreWire>();
    public uint FirstSpawn = 1;
    public uint WorldSize;
    public uint WorldOffset;
    public byte[] Chunk = [];
    public Pose Pose = new();
    public List<WorldEvent> Events = [];
    public List<SoundEvent> Sounds = [];
    public List<LiftSync> Lifts = [];
}

/// <summary>Galaxy Eggbert's network game (the owner, 2026-11-10: Speedy Blupi 2's multiplayer as ../blupi_recon
/// reconstructs it, plans/plan_gemultiplayer.md). Each machine simulates its own Blupi and sends his pose and
/// the changes he made to the world; the host keeps the lobby and starts the match. These are the messages,
/// their little-endian byte layout (the original's, to the byte) and their checks: a packet is decoded whole
/// and checked before anything of it is used.</summary>
public static class NetProtocol
{
    public const ushort kProtocolId = 0x4547; // "GE"
    public const byte kProtocolVersion = 5; // 2: sounds, lifts, the aura, the cloud's touch, killers;
                                            // 3: the match's lives and time limit, TimeUp,
                                            //    a world of the host's editor sent (WorldData),
                                            //    a dropped player back in the match (Rejoin, Snapshot);
                                            // 4: names and chat in UTF-8 ("Hráč A", Czech's default name)
                                            // 5: their limits in characters, not bytes (Ukrainian's
                                            //    default "Гравець A" is 16 bytes)
    public const int kMaxPlayers = 4;       // the original's MAXNETPLAYER
    public const int kTeams = 4;            // yellow, orange, blue, green (the editor's starts)
    public const int kMaxName = 15;         // a player's name (characters, as all the limits)
    public const int kMaxChat = 99;         // the original's chat line, its NUL taken off
    public const int kMaxTextBytes = 255;   // a text's bytes on the wire (its length a byte)
    public const int kMaxEvents = 64;       // per Events packet
    public const int kMultiplayerLives = 10; // PlayPrepare: m_nbVies = 10 in a network game
    public const int kMaxSounds = 32;       // per Sounds packet
    public const int kMaxLifts = 64;        // per Lifts packet
    public const int kSoundChannels = 93;   // Content/sounds/sound000-092
    public const byte kNoKiller = 0xFF;     // Die: no other player's doing
    public const byte kMaxMinutes = 60;     // a match's time limit (Galaxy's, Q-022); 0 none
    public const int kMaxWorldName = 31;    // a world of the editor's name
    public const int kWorldChunk = 1024;    // WorldData's bytes per packet
    public const uint kMaxWorldBytes = 8u << 20; // a world sent, at most (a .vwr: some 40 KB)

    public const byte kAuraLimit = 4;   // SecretPower::Hide
    public const byte kPoseHidden = 1;  // not drawn (the original's icon -1, SEC_HIDE)
    public const byte kPoseShield = 2;
    public const byte kPoseCharred = 4; // burnt black
    public const byte kPoseGlued = 8;   // the glue's green puddle
    public const byte kPoseFlags = 15;

    internal static T[] Filled<T>() where T : new()
    {
        var all = new T[kMaxPlayers];
        for (int i = 0; i < all.Length; ++i) all[i] = new T();
        return all;
    }

    private static readonly UTF8Encoding strictUtf8_ = new(false, true);

    private sealed class Writer
    {
        public readonly List<byte> Bytes = new(64);
        public void U8(int v) => Bytes.Add((byte)v);
        public void U16(ushort v) { U8(v); U8(v >> 8); }
        public void U32(uint v) { for (int i = 0; i < 4; ++i) U8((byte)(v >> (8 * i))); }
        public void U64(ulong v) { for (int i = 0; i < 8; ++i) U8((byte)(v >> (8 * i))); }
        public void I32(int v) => U32((uint)v);
        public void F32(float v) => U32(BitConverter.SingleToUInt32Bits(v));
        public void Text(string text, int limit)
        {
            byte[] clean = Encoding.UTF8.GetBytes(CleanText(text, limit));
            U8(clean.Length);
            Bytes.AddRange(clean);
        }
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> data_ = data;
        private int pos_ = 0;

        public bool Bytes(int n, out ReadOnlySpan<byte> bytes)
        {
            bytes = default;
            if (data_.Length - pos_ < n) return false;
            bytes = data_.Slice(pos_, n);
            pos_ += n;
            return true;
        }
        public bool U8(out byte v)
        {
            bool ok = Bytes(1, out var b);
            v = ok ? b[0] : (byte)0;
            return ok;
        }
        public bool U16(out ushort v)
        {
            bool ok = Bytes(2, out var b);
            v = ok ? BinaryPrimitives.ReadUInt16LittleEndian(b) : (ushort)0;
            return ok;
        }
        public bool U32(out uint v)
        {
            bool ok = Bytes(4, out var b);
            v = ok ? BinaryPrimitives.ReadUInt32LittleEndian(b) : 0;
            return ok;
        }
        public bool U64(out ulong v)
        {
            bool ok = Bytes(8, out var b);
            v = ok ? BinaryPrimitives.ReadUInt64LittleEndian(b) : 0;
            return ok;
        }
        public bool I32(out int v)
        {
            bool ok = U32(out uint u);
            v = (int)u;
            return ok;
        }
        public bool F32(out float v)
        {
            bool ok = U32(out uint bits);
            v = BitConverter.UInt32BitsToSingle(bits);
            return ok && float.IsFinite(v) && MathF.Abs(v) < 1.0e6f; // no NaN, no runaway coordinate
        }
        public bool Text(out string text, int limit)
        {
            text = "";
            if (!U8(out byte length) || length > Std.Min(kMaxTextBytes, limit * 4) || !Bytes(length, out var b)) return false;
            try
            {
                text = strictUtf8_.GetString(b);
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
            return CleanText(text, limit) == text;
        }
        public readonly bool Done => pos_ == data_.Length;
    }

    /// <summary>What names and chat may hold: printable ASCII and whole characters from U+00A0 on (no control, no
    /// broken sequence), at most <paramref name="limit"/> characters and kMaxTextBytes bytes of UTF-8, a
    /// character never cut.</summary>
    public static string CleanText(string text, int limit)
    {
        var result = new StringBuilder();
        int characters = 0, bytes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            int c = rune.Value;
            bool keep = (c >= 0x20 && c < 0x7f) ||
                (c >= 0xA0 && c != 0xFFFD && !(c >= 0xFDD0 && c <= 0xFDEF) && (c & 0xFFFE) != 0xFFFE);
            if (!keep) continue;
            if (characters == limit || bytes + rune.Utf8SequenceLength > kMaxTextBytes) break;
            result.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
            ++characters;
        }
        return result.ToString();
    }

    /// <summary><paramref name="text"/> in printable ASCII, a Latin letter without its mark ("Hráč" -> "Hrac", "ß"
    /// -> "ss"), any other character left out: a player's name as the session shows it.</summary>
    public static string AsciiText(string text, int limit)
    {
        var result = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            string piece = rune.Value is >= 0x20 and < 0x7f ? ((char)rune.Value).ToString() : "";
            if (rune.IsBmp && AsciiLetters.kPlain.TryGetValue((char)rune.Value, out string? plain)) piece = plain;
            if (result.Length + piece.Length > limit) break;
            result.Append(piece);
        }
        return result.ToString();
    }

    /// <summary>Whether the message must arrive (lobby, chat, events, deaths) or may be lost (poses).</summary>
    public static bool IsReliable(MessageKind kind) => kind != MessageKind.Pose;

    private static int Flags(bool a, bool b, bool c = false) => (a ? 1 : 0) | (b ? 2 : 0) | (c ? 4 : 0);

    /// <summary>The bytes of a message, envelope included (protocol id, version, kind).</summary>
    public static byte[] Encode(Message m)
    {
        var w = new Writer();
        w.U16(kProtocolId);
        w.U8(kProtocolVersion);
        w.U8((byte)m.Kind);
        switch (m.Kind)
        {
            case MessageKind.Hello:
                w.U32(m.SimulationRevision);
                w.U64(m.ContentHash);
                w.Text(m.Name, kMaxName);
                break;
            case MessageKind.Lobby:
                w.U16(m.Lobby.World);
                w.U8(m.Lobby.Lives);
                w.U8(m.Lobby.Minutes);
                w.U64(m.Lobby.CustomHash);
                w.Text(m.Lobby.CustomName, kMaxWorldName);
                foreach (var slot in m.Lobby.Slots)
                {
                    w.U8(Flags(slot.Present, slot.Ready, slot.Playing));
                    w.U8(slot.Team);
                    w.U8(slot.GamerId);
                    w.Text(slot.Name, kMaxName);
                }
                break;
            case MessageKind.Team: w.U8(m.Team); break;
            case MessageKind.Ready:
            case MessageKind.Pause: w.U8(m.Ready ? 1 : 0); break;
            case MessageKind.Chat: w.Text(m.Text, kMaxChat); break;
            case MessageKind.Start:
                w.U16(m.World);
                w.U64(m.WorldHash);
                w.U8(m.Lives);
                w.U8(m.Minutes);
                w.U64(m.CustomHash);
                break;
            case MessageKind.Pose:
                w.U32(m.Pose.Tick);
                w.F32(m.Pose.X);
                w.F32(m.Pose.Y);
                w.F32(m.Pose.Z);
                foreach (float v in m.Pose.World) w.F32(v);
                w.U16(m.Pose.Clip);
                w.F32(m.Pose.ClipSeconds);
                w.U8(m.Pose.Alpha);
                w.U8(m.Pose.Flags);
                w.U8(m.Pose.Lives);
                w.U8(m.Pose.Aura);
                break;
            case MessageKind.Snapshot:
            case MessageKind.Events:
                if (m.Kind == MessageKind.Snapshot) w.U8(m.Target);
                w.U8(Std.Min(m.Events.Count, kMaxEvents));
                for (int i = 0; i < m.Events.Count && i < kMaxEvents; ++i)
                {
                    var e = m.Events[i];
                    w.U8((byte)e.Kind);
                    w.I32(e.Id);
                    w.I32(e.A);
                    w.I32(e.B);
                    w.I32(e.C);
                    w.I32(e.D);
                    w.F32(e.X);
                    w.F32(e.Y);
                    w.F32(e.Z);
                }
                break;
            case MessageKind.Die:
                w.U8(m.Lives);
                w.U8(m.Killer);
                break;
            case MessageKind.Lost: w.U8(m.Killer); break;
            case MessageKind.Abandon: break;
            case MessageKind.Sounds:
                w.U8(Std.Min(m.Sounds.Count, kMaxSounds));
                for (int i = 0; i < m.Sounds.Count && i < kMaxSounds; ++i)
                {
                    var s = m.Sounds[i];
                    w.U8(s.Channel);
                    w.U8(s.Stop ? 1 : 0);
                    w.F32(s.X);
                    w.F32(s.Y);
                    w.F32(s.Z);
                }
                break;
            case MessageKind.Lifts:
                w.U8(Std.Min(m.Lifts.Count, kMaxLifts));
                for (int i = 0; i < m.Lifts.Count && i < kMaxLifts; ++i)
                {
                    w.I32(m.Lifts[i].Index);
                    w.U8(m.Lifts[i].Step);
                }
                break;
            case MessageKind.StopCloud: w.U8(m.Target); break;
            case MessageKind.TimeUp:
                foreach (byte place in m.Places) w.U8(place);
                break;
            case MessageKind.Rejoin:
                w.U8(m.Target);
                w.U8(m.RejoinSlot);
                w.U16(m.World);
                w.U64(m.CustomHash);
                w.U8(m.Lives);
                w.U8(m.Minutes);
                w.F32(m.Seconds);
                w.U32(m.FirstSpawn);
                foreach (var s in m.Scores)
                {
                    w.U8(Flags(s.Played, s.Left));
                    w.U8(s.Deaths);
                    w.U8(s.Kills);
                    w.U8(s.Out);
                    w.U8(s.Team);
                    w.Text(s.Name, kMaxName);
                }
                break;
            case MessageKind.WorldData:
            {
                int n = Std.Min(m.Chunk.Length, kWorldChunk);
                w.U64(m.CustomHash);
                w.U32(m.WorldSize);
                w.U32(m.WorldOffset);
                w.U16((ushort)n);
                w.Bytes.AddRange(m.Chunk.AsSpan(0, n).ToArray());
                break;
            }
        }
        return w.Bytes.ToArray();
    }

    /// <summary>A message from bytes; null when the packet is not exactly a valid one of ours (another game or
    /// version, a wrong length, a value out of range, a name or text too long or not printable).</summary>
    public static Message? Decode(ReadOnlySpan<byte> data)
    {
        var r = new Reader(data);
        if (!r.U16(out ushort id) || id != kProtocolId || !r.U8(out byte version) || version != kProtocolVersion ||
            !r.U8(out byte kind) || kind < (byte)MessageKind.Hello || kind > (byte)MessageKind.Snapshot)
            return null;
        var m = new Message { Kind = (MessageKind)kind };
        bool ok = true;
        switch (m.Kind)
        {
            case MessageKind.Hello:
                ok = r.U32(out m.SimulationRevision) && r.U64(out m.ContentHash) && r.Text(out m.Name, kMaxName) &&
                    m.Name.Length != 0;
                break;
            case MessageKind.Lobby:
                ok = r.U16(out m.Lobby.World) && m.Lobby.World is >= 1 and <= 999 && r.U8(out m.Lobby.Lives) &&
                    m.Lobby.Lives <= kMultiplayerLives && r.U8(out m.Lobby.Minutes) && m.Lobby.Minutes <= kMaxMinutes &&
                    r.U64(out m.Lobby.CustomHash) && r.Text(out m.Lobby.CustomName, kMaxWorldName) &&
                    (m.Lobby.CustomHash != 0 || m.Lobby.CustomName.Length == 0);
                foreach (var slot in m.Lobby.Slots)
                {
                    byte flags = 0;
                    ok = ok && r.U8(out flags) && flags <= 7 && r.U8(out slot.Team) && slot.Team < kTeams &&
                        r.U8(out slot.GamerId) && r.Text(out slot.Name, kMaxName);
                    slot.Present = (flags & 1) != 0;
                    slot.Ready = (flags & 2) != 0;
                    slot.Playing = (flags & 4) != 0;
                    ok = ok && (slot.Present || (!slot.Ready && !slot.Playing && slot.Name.Length == 0));
                }
                break;
            case MessageKind.Team: ok = r.U8(out m.Team) && m.Team < kTeams; break;
            case MessageKind.Ready:
            case MessageKind.Pause:
            {
                ok = r.U8(out byte v) && v <= 1;
                m.Ready = v == 1;
                break;
            }
            case MessageKind.Chat: ok = r.Text(out m.Text, kMaxChat) && m.Text.Length != 0; break;
            case MessageKind.Start:
                ok = r.U16(out m.World) && m.World is >= 1 and <= 999 && r.U64(out m.WorldHash) && r.U8(out m.Lives) &&
                    m.Lives <= kMultiplayerLives && r.U8(out m.Minutes) && m.Minutes <= kMaxMinutes && r.U64(out m.CustomHash);
                break;
            case MessageKind.Pose:
                ok = r.U32(out m.Pose.Tick) && r.F32(out m.Pose.X) && r.F32(out m.Pose.Y) && r.F32(out m.Pose.Z);
                for (int i = 0; i < m.Pose.World.Length; ++i) ok = ok && r.F32(out m.Pose.World[i]);
                ok = ok && r.U16(out m.Pose.Clip) && r.F32(out m.Pose.ClipSeconds) && r.U8(out m.Pose.Alpha) &&
                    r.U8(out m.Pose.Flags) && r.U8(out m.Pose.Lives) && r.U8(out m.Pose.Aura) && m.Pose.Flags <= kPoseFlags &&
                    m.Pose.Lives <= kMultiplayerLives && m.Pose.Aura <= kAuraLimit;
                break;
            case MessageKind.Snapshot:
            case MessageKind.Events:
            {
                byte count = 0;
                if (m.Kind == MessageKind.Snapshot) ok = r.U8(out m.Target);
                ok = ok && r.U8(out count) && count is >= 1 and <= kMaxEvents;
                for (int i = 0; ok && i < count; ++i)
                {
                    int eventId = 0, a = 0, b = 0, c = 0, d = 0;
                    float x = 0, y = 0, z = 0;
                    ok = r.U8(out byte k) && k is >= 1 and <= 4 && r.I32(out eventId) && r.I32(out a) && r.I32(out b) &&
                        r.I32(out c) && r.I32(out d) && r.F32(out x) && r.F32(out y) && r.F32(out z);
                    var e = new WorldEvent((EventKind)k, eventId, a, b, c, d, x, y, z);
                    if (ok && e.Kind == EventKind.BlockChanged)
                        ok = a is >= 0 and < 1024 && b is >= 0 and < 1024 && c is >= 0 and < 1024 && d is >= 0 and <= 0xFFFF;
                    if (ok && e.Kind == EventKind.ObjectRetired) ok = eventId is >= 0 and < 100000;
                    if (ok && e.Kind == EventKind.ObjectSpawned) ok = a is >= 0 and < 1024;
                    m.Events.Add(e);
                }
                break;
            }
            case MessageKind.Die:
                ok = r.U8(out m.Lives) && m.Lives <= kMultiplayerLives && r.U8(out m.Killer) &&
                    m.Killer is < kMaxPlayers or kNoKiller;
                break;
            case MessageKind.Lost: ok = r.U8(out m.Killer) && m.Killer is < kMaxPlayers or kNoKiller; break;
            case MessageKind.Abandon: break;
            case MessageKind.Sounds:
            {
                ok = r.U8(out byte count) && count is >= 1 and <= kMaxSounds;
                for (int i = 0; ok && i < count; ++i)
                {
                    byte stop = 0;
                    float x = 0, y = 0, z = 0;
                    ok = r.U8(out byte channel) && channel < kSoundChannels && r.U8(out stop) && stop <= 1 && r.F32(out x) &&
                        r.F32(out y) && r.F32(out z);
                    m.Sounds.Add(new SoundEvent(channel, stop == 1, x, y, z));
                }
                break;
            }
            case MessageKind.Lifts:
            {
                ok = r.U8(out byte count) && count is >= 1 and <= kMaxLifts;
                for (int i = 0; ok && i < count; ++i)
                {
                    byte step = 0;
                    ok = r.I32(out int index) && index is >= 0 and < 100000 && r.U8(out step) && step is 1 or 3;
                    m.Lifts.Add(new LiftSync(index, step));
                }
                break;
            }
            case MessageKind.StopCloud: ok = r.U8(out m.Target); break;
            case MessageKind.TimeUp:
                for (int i = 0; i < m.Places.Length; ++i) ok = ok && r.U8(out m.Places[i]) && m.Places[i] <= kMaxPlayers;
                break;
            case MessageKind.Rejoin:
                ok = r.U8(out m.Target) && r.U8(out m.RejoinSlot) && m.RejoinSlot < kMaxPlayers && r.U16(out m.World) &&
                    m.World is >= 1 and <= 999 && r.U64(out m.CustomHash) && r.U8(out m.Lives) &&
                    m.Lives <= kMultiplayerLives && r.U8(out m.Minutes) && m.Minutes <= kMaxMinutes && r.F32(out m.Seconds) &&
                    m.Seconds >= 0.0f && r.U32(out m.FirstSpawn) && m.FirstSpawn is >= 1 and <= 0xffffff;
                foreach (var s in m.Scores)
                {
                    byte flags = 0;
                    ok = ok && r.U8(out flags) && flags <= 3 && r.U8(out s.Deaths) && r.U8(out s.Kills) && r.U8(out s.Out) &&
                        s.Out <= kMaxPlayers && r.U8(out s.Team) && s.Team < kTeams && r.Text(out s.Name, kMaxName);
                    s.Played = (flags & 1) != 0;
                    s.Left = (flags & 2) != 0;
                }
                break;
            case MessageKind.WorldData:
            {
                ReadOnlySpan<byte> piece = default;
                ok = r.U64(out m.CustomHash) && m.CustomHash != 0 && r.U32(out m.WorldSize) &&
                    m.WorldSize is >= 1 and <= kMaxWorldBytes && r.U32(out m.WorldOffset) && r.U16(out ushort n) &&
                    n is >= 1 and <= kWorldChunk && m.WorldOffset < m.WorldSize && n <= m.WorldSize - m.WorldOffset &&
                    r.Bytes(n, out piece);
                m.Chunk = piece.ToArray();
                break;
            }
        }
        return ok && r.Done ? m : null;
    }
}
