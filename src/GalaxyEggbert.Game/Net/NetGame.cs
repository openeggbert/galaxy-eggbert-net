using System;
using System.Collections.Generic;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework.Input;
using static GalaxyEggbert.Net.NetProtocol;

namespace GalaxyEggbert.Net;

/// <summary>The network game's state (plans/plan_gemultiplayer.md; Speedy Blupi 2's, as ../blupi_recon reconstructs
/// it): its screens (the games on the network, the lobby), and a match being played. Created when the player
/// opens Multiplayer; the game alone never has one.</summary>
public sealed class NetGame
{
    public enum ScreenKind : byte { None, Browser, Lobby }

    public sealed class Peer
    {
        public byte Id = 0;
        public int Team = 0;
        public string Name = "";
        public bool Present = true;
        public bool HasPose = false;
        public Pose Pose = new(), Previous = new();
        public float Age = 0.0f;       // seconds since the pose arrived
        public float Interval = 0.05f; // between the last two poses
        public int Lives = kMultiplayerLives;
        public bool Paused = false;    // his pause stops everyone's game (PK_PAUSE) while he is there
        public float Silence = 0.0f;   // seconds since anything came from him (gone after a while)
        public int Slot = -1;          // his lobby place (kept when he drops and comes back with another id)
    }

    /// <summary>The match's results (a Galaxy addition, Q-021), by lobby place: what each machine heard of the
    /// deaths (Die: who killed), who went out when (Lost, left, gone silent) and who won.</summary>
    public sealed class Score
    {
        public bool Played = false;
        public string Name = "";
        public int Team = 0;
        public int Deaths = 0;
        public int Kills = 0;
        public int Out = 0;       // 0 still in; else the order he went out in (1 the first)
        public bool Won = false;
        public bool Left = false; // out by leaving or silence (he may come back: Q-022), not knocked out
    }

    /// <summary>A world of the host's editor (Galaxy's, Q-022).</summary>
    public readonly record struct CustomWorld(string Name, string Path);

    public readonly NetSession Session = new();
    public string Name = "";              // who we are on the network ("Player A", GALAXY_NET_NAME)
    public bool SignedIn = false;
    public ulong ContentHash = 0;         // the multiplayer worlds and the Blupi model's clips
    public readonly List<int> Worlds = [];       // the multiplayer worlds installed (201-217)
    public readonly List<string> ClipNames = []; // the Blupi model's clips, sorted (a pose's clip index)

    public ScreenKind Screen = ScreenKind.None;
    public float FindSeconds = 0.0f; // since the last search began (searched again every few seconds)
    public int Selected = -1;        // the game chosen in the list
    public string Message = "";      // a line under the list or the players
    public string Address = "";      // a host searched at beyond the local network (multiplayer.txt)
    public string Server = "";       // the original's gamer services server (multiplayer.txt's second line): kept, not used
    public bool TypingAddress = false; // the keyboard types the address, not a chat line

    // The lobby: the host's own, a client's as the host last sent it.
    public NetLobby Lobby = new();
    public bool HelloSent = false;
    public float LobbySeconds = 0.0f;
    public readonly List<string> Chat = []; // the last lines (the original's MAXCHAT 6)
    public bool Typing = false;
    public string Draft = "";
    public readonly ScreenKeyboard Keyboard = new();
    public readonly List<(Keys Key, bool Shift)> TypedKeys = [];
    public bool TestReadyAsked = false; // GALAXY_NET_TEST: Ready sent

    // A match.
    public bool Match = false;
    public int World = NetRules.kFirstWorld;
    public int Team = 0;
    public int Slot = 0;
    public int SoundsLogged = 0, LiftsLogged = 0; // the log's first few of a match
    public byte HostId = 0;           // the host's gamer (its lifts are the ones followed)
    public uint Tick = 0;
    public float PoseSeconds = 0.0f;  // since our last pose (sent paused too, a sign of life)
    public readonly List<Peer> Peers = [];
    public readonly Replicator Replicator = new();
    public readonly List<WorldEvent> Incoming = [];
    public readonly List<Sound.MadeSound> SoundsOut = []; // his Blupi's sounds of this step, to send
    public readonly List<SoundEvent> SoundsIn = [];       // the others', played before the next step
    public readonly List<int> LiftSteps = [];             // the host: each lift's patrol step before the step (-1 none)
    public readonly List<LiftSync> LiftsIn = [];          // a client: the host's lifts, put so before the next step
    public bool LocalPaused = false;
    public byte Killer = kNoKiller; // who caused the death being played (his lobby place)
    public bool Lost = false;       // no life left: the Lost screen, out of the match
    public bool Won = false;
    // A world of the host's editor: the host's to choose from (the selected player's slots), and the
    // one chosen or being received, whole once `CustomHave` is its hash.
    public readonly List<CustomWorld> CustomWorlds = [];
    public byte[] CustomBytes = [];
    public bool[] CustomGot = []; // a client: the pieces arrived
    public ulong CustomAssembling = 0, CustomHave = 0;
    // The spectator (Galaxy's, Q-022): one knocked out watches another still playing.
    public bool Spectating = false;
    public int Watched = -1; // in Peers
    // The time limit (Galaxy's, Q-022): the time played (pauses not counted), the limit (0 none),
    // and once the host has said it is over, each lobby place's final rank.
    public float MatchSeconds = 0.0f;
    public float LimitSeconds = 0.0f;
    public bool TimeUp = false;
    public byte[] FinalPlaces = new byte[kMaxPlayers];
    public List<(string Text, float Seconds)> Notices = []; // the original's NotifPush, with their seconds

    // One back in a match after his drop (Q-022): the host's Rejoin, used as his match starts.
    public Message? Rejoin;
    public Score[] Scores = NewScores();
    public int OutCount = 0;
    public bool Scored = false; // a match has been played: its results in the lobby

    public static Score[] NewScores()
    {
        var scores = new Score[kMaxPlayers];
        for (int i = 0; i < scores.Length; ++i) scores[i] = new Score();
        return scores;
    }
}
