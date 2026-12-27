using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GalaxyEggbert.Def;
using GalaxyEggbert.Editor;
using GalaxyEggbert.Net;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using static GalaxyEggbert.Net.NetProtocol;
using static GalaxyEggbert.Net.NetRules;
using static GalaxyEggbert.Net.NetTexts;

namespace GalaxyEggbert.Game;

// The network game (GalaxyEggbertGameNet.cpp, plans/plan_gemultiplayer.md; the owner's of 2026-11-10,
// owner_questions.md Q-019): Speedy Blupi 2's, as ../blupi_recon reconstructs it. Its screens (the
// games on the network, the lobby with its chat), the match (each machine plays its own Blupi and
// sends his pose and what he changed; the host keeps the lobby and starts), its end.
// Not here: the original's internet games through CNA's gamer services server (accounts, a relay).
public sealed partial class GalaxyEggbertGame
{
    /// <summary>A player's shield, power or cloud, seen by the others.</summary>
    private readonly record struct NetAura(Vector3 Centre, SecretPower Power, int Rank);

    private const float kFindEverySeconds = 4.0f; // the list of games searched again
    private const int kPoseEveryTicks = 3;        // of the 60 a second: 20 poses, the original's 50 ms
    private const float kNetNoticeSeconds = 5.0f; // a notice's life (the original's NOTIFDELAY 200 ticks)
    private const int kChatLines = 6;             // MAXCHAT
    private const int kChatInput = 60;            // what may be typed (the line takes "<name> " too)
    private const float kAcceptSeconds = 8.0f;    // a client the host never put in its lobby gives up
    private const int kNetListRows = 6;
    private const int kAddressInput = 63;         // a host's name or address, ":port" included
    private const string kAddressFile = "multiplayer.txt"; // in the user folder: the address, the original's server
    // A player from whom nothing came for so long is gone (his network fell, his game stopped):
    // the others are told as if he had left; the host so, the game ends. One who never sent a
    // pose (his machine still loading the world) has longer. A pose is sent at least this often,
    // paused too.
    private const float kSilentSeconds = 6.0f;
    private const float kSilentBeforePoseSeconds = 20.0f;
    private const float kAliveEverySeconds = 0.25f;

    // The screens' actions (NetScreenLayout's buttons).
    private enum NetAction
    {
        Row0 = 0,
        Join = 10, NewGame, Update, Back, Address,
        Colour = 20, Ready, Chat, Start, Leave, WorldPrev, WorldNext, Lives, TimeLimit,
    }

    private sealed class NetScreenLayout
    {
        public string Title = "";
        public readonly List<PanelButton> Buttons = [];
        public readonly List<NetAction> Actions = [];
        public readonly List<PanelLine> Lines = [];

        public void Add(NetAction action, in PanelButton button)
        {
            Buttons.Add(button);
            Actions.Add(action);
        }
    }

    // net_ exists once Multiplayer was opened.
    private NetGame? net_;

    private static void NetLog(string text) => Log("multiplayer: " + text);
    private static string G(float v) => StdText.General(v, 6); // as the original's log prints a number
    private static string? NetVariable(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
    private static string[] NetPlaceNames => ["-", TrMark("1st"), TrMark("2nd"), TrMark("3rd"), TrMark("4th")];

    private static bool NetAvailable() => !OperatingSystem.IsBrowser(); // a web page has no UDP
    private bool NetMatchActive() => net_ is { Match: true };
    private bool NetScreenShown() => net_ != null && net_.Screen != NetGame.ScreenKind.None;
    private int NetTeam() => NetMatchActive() ? net_!.Team : 0; // his team's colour in a match, 0 otherwise

    private void OpenMultiplayer()
    {
        var n = net_ ??= new NetGame();
        n.Screen = NetGame.ScreenKind.Browser;
        n.Selected = -1;
        n.Message = "";
        // Signed in automatically as the selected player (owner Q-019 Q6), by the nickname set in the
        // Setup (2026-11-11) or as "Player A"; a test names itself.
        n.Name = CleanText(NetVariable("GALAXY_NET_NAME") ?? saveData_.PlayerName(saveData_.SelectedGamer), kMaxName);
        // What both machines must share: the multiplayer worlds (SB2's numbers) and the model's clips.
        n.Worlds.Clear();
        ulong hash = HashBytes("galaxy-eggbert-net"u8);
        hash = HashBytes([kProtocolVersion], hash);
        for (int world = kFirstWorld; world <= kLastWorld; ++world)
        {
            if (ReadWorldBytes(MissionWorldPath(world)) is not { } bytes) continue;
            n.Worlds.Add(world);
            hash = HashBytes(Encoding.Latin1.GetBytes(bytes), hash);
        }
        n.ClipNames.Clear();
        if (blupiModel_ != null) n.ClipNames.AddRange(blupiModel_.Clips.Keys);
        n.ClipNames.Sort(StringComparer.Ordinal);
        foreach (string clip in n.ClipNames) hash = HashBytes(Encoding.UTF8.GetBytes(clip + "\n"), hash);
        n.ContentHash = hash;
        // The selected player's worlds of the editor, the host's to play (Q-022): slot n "My world n".
        n.CustomWorlds.Clear();
        for (int slot = 1; slot <= CustomWorldStorage.kCustomWorldSlotCount; ++slot)
        {
            string path = CustomWorldStorage.SlotWorldPath(saveData_.SelectedGamer, slot);
            if (File.Exists(path)) n.CustomWorlds.Add(new(TrFormat("My world {0}", Std.ToString(slot)), path));
        }
        if (NetVariable("GALAXY_NET_CUSTOM") is { } custom)
            n.CustomWorlds.Add(new(Path.GetFileNameWithoutExtension(custom), custom)); // a test's
        if (n.Worlds.Count == 0) n.Message = Tr("No multiplayer world is installed.");
        // multiplayer.txt: the host's address searched too; GALAXY_NET_ADDRESS for the tests.
        string[] kept = (ByteText.Read(UserPath(kAddressFile)) ?? "").Split('\n');
        n.Server = kept.Length > 1 ? kept[1].TrimEnd('\r') : "";
        n.SignedIn = n.Session.SignIn(n.Name);
        n.FindSeconds = kFindEverySeconds; // the first search at once
        NetSetAddress(Environment.GetEnvironmentVariable("GALAXY_NET_ADDRESS") ?? kept[0].TrimEnd('\r'), false);
        NetLog($"{n.Name}, {n.Worlds.Count} worlds, content {n.ContentHash:x}.");
    }

    private void CloseMultiplayer()
    {
        if (net_ == null) return;
        net_.Session.Leave();
        net_.Screen = NetGame.ScreenKind.None;
        net_.Typing = false;
        net_.Match = false;
    }

    private void NetNotice(string text)
    {
        if (net_ == null) return;
        NetLog(text);
        net_.Notices.Add((text, kNetNoticeSeconds));
        while (net_.Notices.Count > 4) net_.Notices.RemoveAt(0);
    }

    private List<string> NetNotices()
    {
        List<string> lines = [];
        if (!NetMatchActive()) return lines;
        var n = net_!;
        // The time limit's clock (Q-022), first.
        if (n.LimitSeconds > 0.0f && !n.TimeUp) lines.Add(TrFormat("Time left {0}", ClockText(n.LimitSeconds - n.MatchSeconds)));
        if (n.Typing) lines.Add(TrFormat("Say:  {0}", n.Draft + "_")); // the chat line typed (Enter)
        if (NetRemotePaused()) lines.Add(Tr(kTextPause));
        foreach (var notice in n.Notices) lines.Add(notice.Text);
        return lines;
    }

    private void NetSend(Message message) => net_!.Session.Send(message);

    private void NetBroadcastLobby() => NetSend(new Message { Kind = MessageKind.Lobby, Lobby = net_!.Lobby.State });

    private void UpdateNet()
    {
        NetTestStep();
        if (net_ == null) return;
        var n = net_;
        n.Session.Update();
        float dt = demoClockSeconds_;
        for (int i = 0; i < n.Notices.Count; ++i) n.Notices[i] = (n.Notices[i].Text, n.Notices[i].Seconds - dt);
        while (n.Notices.Count != 0 && n.Notices[0].Seconds <= 0.0f) n.Notices.RemoveAt(0);
        if (!n.Session.Active)
        {
            if (n.Screen == NetGame.ScreenKind.Browser && n.SignedIn && !n.Session.Finding)
            {
                n.FindSeconds += dt;
                if (n.FindSeconds >= kFindEverySeconds)
                {
                    n.FindSeconds = 0.0f;
                    n.Session.BeginFind(n.ContentHash);
                }
            }
            if (n.Screen == NetGame.ScreenKind.Browser && n.Selected >= n.Session.Found.Count) n.Selected = -1;
            return;
        }

        if (n.Session.TakeEnded(out string reason))
        {
            NetSessionEnded(reason);
            return;
        }
        // Who came: logged; the host shows them its lobby (it takes them at their Hello).
        foreach (var (id, name) in n.Session.TakeJoined())
        {
            NetLog($"{name} ({id}) joined.");
            if (n.Session.IsHost && !n.Match) NetBroadcastLobby();
        }
        foreach (byte id in n.Session.TakeLeft()) NetPlayerLeft(id);

        if (n.Session.HasLocalGamer)
        {
            byte me = n.Session.LocalId;
            if (n.Session.IsHost && n.Lobby.SlotOf(me) < 0 && !n.Match)
            {
                n.Lobby.Add(me, n.Name);
                NetBroadcastLobby();
            }
            if (!n.Session.IsHost && !n.HelloSent)
            {
                n.HelloSent = n.Session.Send(new Message
                {
                    Kind = MessageKind.Hello, SimulationRevision = kProtocolVersion, ContentHash = n.ContentHash, Name = n.Name,
                });
                if (n.HelloSent) NetLog("hello sent to the host.");
            }
        }
        foreach (var received in n.Session.TakeReceived()) NetHandle(received.Sender, received.Message);
        if (!n.Session.Active) return;
        if (n.Match)
        {
            // Our sign of life while the step does not run (a pause, ours or another's).
            n.PoseSeconds += dt;
            if (n.PoseSeconds >= kAliveEverySeconds && !n.Lost && n.Session.HasLocalGamer) NetSendPose();
            // Who is silent too long is gone (a hitch of our own does not count: a frame adds 0.25 s at most).
            foreach (var peer in n.Peers)
            {
                if (!peer.Present) continue;
                peer.Silence += Std.Min(dt, 0.25f);
                if (peer.Silence < (peer.HasPose ? kSilentSeconds : kSilentBeforePoseSeconds)) continue;
                NetLog($"nothing from {peer.Name} for {(int)peer.Silence} s.");
                if (peer.Id == n.HostId)
                {
                    NetSessionEnded(TrMark("the host does not answer"));
                    return;
                }
                peer.Present = false;
                peer.Paused = false;
                NetNotice(LeftNotice(peer.Name));
                NetScoreOut(peer.Slot);
                NetMarkLeft(peer.Slot);
            }
        }

        // A client the host does not take (another version, a full game) leaves after a while.
        if (n.Screen == NetGame.ScreenKind.Lobby && !n.Session.IsHost && !n.Match)
        {
            if (n.Session.HasLocalGamer && n.Lobby.SlotOf(n.Session.LocalId) >= 0) n.LobbySeconds = 0.0f;
            else if ((n.LobbySeconds += dt) > kAcceptSeconds)
            {
                n.Session.Leave();
                n.Screen = NetGame.ScreenKind.Browser;
                n.Message = Tr("The game did not take us (full, or another version).");
            }
        }
        if (n.Match && n.Typing)
        {
            // The chat line typed over the play (Enter sends, Escape gives it up).
            foreach (var (key, shift) in n.TypedKeys)
            {
                if (key == Keys.Escape)
                {
                    NetFinishTyping(false);
                    break;
                }
                if (ScreenKeyboard.TypeKey(key, shift, ref n.Draft, kChatInput) == ScreenKeyboard.Result.Done)
                {
                    NetFinishTyping(true);
                    break;
                }
            }
            n.TypedKeys.Clear();
        }
        if (n.Match && n.LimitSeconds > 0.0f && !n.TimeUp && !NetRemotePaused() && !n.LocalPaused)
        {
            // The time limit's clock: the host's decides (each runs its own for the display).
            n.MatchSeconds += Std.Min(dt, 0.25f);
            if (n.Session.IsHost && n.MatchSeconds >= n.LimitSeconds) NetTimeUp();
        }
        if (n.Match) NetCheckWin();
    }

    private void NetHandle(byte sender, Message m)
    {
        var n = net_!;
        bool host = n.Session.IsHost;
        bool fromHost = !host && sender == n.Session.HostId;
        bool toUs = n.Session.HasLocalGamer && m.Target == n.Session.LocalId;
        var peer = n.Peers.Find(p => p.Id == sender);
        if (peer != null) peer.Silence = 0.0f;
        switch (m.Kind)
        {
            case MessageKind.Hello:
                if (!host) return;
                if (n.Match)
                {
                    NetTryRejoin(sender, m); // only one who dropped from this match, at his place
                    return;
                }
                if (m.ContentHash != n.ContentHash || m.SimulationRevision != kProtocolVersion)
                {
                    NetLog($"{m.Name} has other content; not taken.");
                    return;
                }
                NetLog($"{m.Name} says hello, place {n.Lobby.Add(sender, m.Name)}.");
                NetBroadcastLobby();
                if (n.Lobby.State.CustomHash != 0) NetSendCustomWorld(); // (to everyone: the pieces are small)
                return;
            case MessageKind.Lobby:
                // The host's alone (another's would rewrite the places or start nothing of his).
                if (fromHost) n.Lobby.State = m.Lobby;
                return;
            case MessageKind.Team:
            {
                if (!host) return;
                int slot = n.Lobby.SlotOf(sender);
                if (slot >= 0 && !n.Lobby.State.Slots[slot].Ready) n.Lobby.SetTeam(sender, m.Team);
                NetBroadcastLobby();
                return;
            }
            case MessageKind.Ready:
                if (!host) return;
                n.Lobby.Back(sender); // a player's Ready says he is in the lobby (back from a match)
                n.Lobby.SetReady(sender, m.Ready);
                NetBroadcastLobby();
                return;
            case MessageKind.Chat:
                NetKeepChat(m.Text);
                return;
            case MessageKind.Start:
                if (fromHost && n.Screen == NetGame.ScreenKind.Lobby && !n.Match)
                {
                    n.Lobby.State.Lives = m.Lives; // the settings the host started with
                    n.Lobby.State.Minutes = m.Minutes;
                    n.Lobby.State.CustomHash = m.CustomHash;
                    StartNetMatch(m.World);
                }
                return;
            case MessageKind.Pose:
                if (peer != null && n.Match && (!peer.HasPose || m.Pose.Tick > peer.Pose.Tick))
                {
                    if (!peer.HasPose) NetLog($"{peer.Name} seen at ({G(m.Pose.X)}, {G(m.Pose.Y)}, {G(m.Pose.Z)}).");
                    peer.Previous = peer.HasPose ? peer.Pose : m.Pose;
                    peer.Interval = Std.Clamp(peer.Age, 0.02f, 0.25f);
                    peer.Pose = m.Pose;
                    peer.Age = 0.0f;
                    peer.HasPose = true;
                    peer.Lives = m.Pose.Lives;
                }
                return;
            case MessageKind.Events:
                // From a player of this match (not one who joined the session meanwhile); one just knocked
                // out too: his last step's changes come after his PK_LOST.
                if (peer != null && n.Match) n.Incoming.AddRange(m.Events);
                return;
            case MessageKind.Lifts:
                if (!host && n.Match && sender == n.HostId) n.LiftsIn.AddRange(m.Lifts);
                return;
            case MessageKind.StopCloud:
                if (n.Match && toUs && peer != null)
                {
                    blupi_.StopCloud();
                    NetLog("our cloud touched another; it is gone.");
                }
                return;
            case MessageKind.Sounds:
                if (peer != null && n.Match && peer.Present) n.SoundsIn.AddRange(m.Sounds);
                return;
            case MessageKind.Die:
                if (peer != null && n.Match)
                {
                    peer.Lives = m.Lives;
                    NetNotice(DieNotice(peer.Name, m.Lives));
                    NetNoticeKill(m.Killer, NetSlotOf(sender));
                    NetScoreDeath(NetSlotOf(sender), m.Killer);
                }
                return;
            case MessageKind.Lost:
            case MessageKind.Abandon:
                if (peer != null && n.Match && peer.Present)
                {
                    peer.Present = false;
                    NetNotice(m.Kind == MessageKind.Lost ? LostNotice(peer.Name) : LeftNotice(peer.Name));
                    if (m.Kind == MessageKind.Lost)
                    {
                        NetNoticeKill(m.Killer, NetSlotOf(sender));
                        NetScoreDeath(NetSlotOf(sender), m.Killer);
                    }
                    NetScoreOut(peer.Slot);
                    if (m.Kind == MessageKind.Abandon) NetMarkLeft(peer.Slot);
                }
                return;
            case MessageKind.TimeUp:
                if (fromHost && n.Match) NetApplyTimeUp(m.Places);
                return;
            case MessageKind.WorldData:
                if (fromHost) NetReceiveWorldData(m);
                return;
            case MessageKind.Rejoin:
                if (!fromHost) return;
                if (toUs)
                {
                    // We are back in the match we dropped from: as it is now.
                    if (n.Match || n.Screen != NetGame.ScreenKind.Lobby) return;
                    n.Rejoin = m;
                    n.Lobby.State.Lives = m.Lives;
                    n.Lobby.State.Minutes = m.Minutes;
                    n.Lobby.State.CustomHash = m.CustomHash;
                    StartNetMatch(m.World);
                    n.Rejoin = null;
                }
                else if (n.Match) NetPeerBack(m.RejoinSlot, m.Target);
                return;
            case MessageKind.Snapshot:
                if (fromHost && n.Match && toUs) n.Incoming.AddRange(m.Events);
                return;
            case MessageKind.Pause:
                // Each player's own pause: one who left or lost holds no one up.
                if (peer != null && n.Match) peer.Paused = m.Ready;
                return;
        }
    }

    // A chat line heard or said: the last lines kept, over the play a notice too (Q-022).
    private void NetKeepChat(string text)
    {
        var n = net_!;
        n.Chat.Add(text);
        while (n.Chat.Count > kChatLines) n.Chat.RemoveAt(0);
        if (n.Match) NetNotice(text);
    }

    private void NetPlayerLeft(byte id)
    {
        var n = net_!;
        int slot = n.Lobby.SlotOf(id);
        if (n.Session.IsHost && slot >= 0)
        {
            n.Lobby.Remove(id);
            NetBroadcastLobby();
        }
        foreach (var p in n.Peers)
        {
            if (p.Id != id || !p.Present) continue;
            p.Present = false;
            NetNotice(LeftNotice(p.Name));
            if (!n.Match) continue;
            NetScoreOut(p.Slot >= 0 ? p.Slot : slot);
            NetMarkLeft(p.Slot >= 0 ? p.Slot : slot);
        }
    }

    private void NetSessionEnded(string reason)
    {
        var n = net_!;
        bool wasMatch = n.Match;
        n.Session.Leave();
        n.Match = false;
        sound_.SetOutbox(null);
        n.Typing = false;
        n.Screen = NetGame.ScreenKind.Browser;
        n.Message = TrFormat("The network game ended: {0}.", Tr(reason));
        NetLog(n.Message);
        if (!wasMatch) return;
        interaction_ = new InteractionSystem();
        SetPhase(GamePhase.Init, true);
    }

    // ---- The screens ----

    private NetScreenLayout BuildNetScreen(int w, int h)
    {
        NetScreenLayout l = new();
        var n = net_!;
        Rect rect(float x0, float y0, float x1, float y1) => InputPad.PanelRect(x0, y0, x1, y1, w, h);
        float s = (float)h / 480.0f;
        float left = (float)w * 0.5f - 290.0f * s;
        float centre = (float)w * 0.5f;
        void button(NetAction action, float x0, float x1, string label, bool enabled = true, bool held = false) =>
            l.Add(action, new PanelButton { Rect = rect(x0, 412.0f, x1, 466.0f), Label = label, Size = 0.5f, Enabled = enabled, Held = held });
        void line(string text, float x, float y, float size = 0.45f, bool faint = false, bool centred = false) =>
            l.Lines.Add(new PanelLine { Text = text, X = x, Y = y * s, Size = size, Centred = centred, Faint = faint });
        if (n.Screen == NetGame.ScreenKind.Browser)
        {
            l.Title = Tr(kTextMultiplayer);
            if (n.Typing)
            {
                line(TrFormat("Host address:  {0}", n.Draft + "_"), left, 268.0f, 0.5f);
                line(Tr("Its IP address or name (192.168.1.20, a ZeroTier address, a router's address)."), left, 300.0f, 0.42f, true);
                line(Tr("Empty: the local network only. OK keeps it."), left, 322.0f, 0.42f, true);
                return l;
            }
            line(TrFormat(n.SignedIn ? "You play as {0}." : "Signing in as {0} ...", n.Name), left, 62.0f);
            l.Add(NetAction.Address, new PanelButton
            {
                Rect = rect(330.0f, 80.0f, 620.0f, 108.0f),
                Label = n.Address.Length == 0 ? Tr("Host address: none") : TrFormat("Host address: {0}", n.Address),
                Size = 0.42f,
                Enabled = !n.Session.Active,
            });
            line(Tr(kTextAvailableGames), left, 120.0f);
            var found = n.Session.Found;
            for (int i = 0; i < kNetListRows && i < found.Count; ++i)
            {
                var game = found[i];
                l.Add(NetAction.Row0 + i, new PanelButton
                {
                    Rect = rect(20.0f, 130.0f + 40.0f * (float)i, 620.0f, 164.0f + 40.0f * (float)i),
                    Label = game.Host + "   -   " + Std.ToString(game.Players) + " / " + Std.ToString(kMaxPlayers) + "   -   " +
                        MissionTitle(game.World),
                    Size = 0.5f,
                    Row = true,
                    Held = n.Selected == i,
                });
            }
            if (found.Count == 0)
                line(n.SignedIn ? Tr("No game found yet. Make a new one, or wait for one.") : "", centre, 200.0f, 0.45f, true, true);
            if (n.Message.Length != 0) line(n.Message, centre, 384.0f, 0.45f, false, true);
            button(NetAction.Join, 20.0f, 215.0f, Tr(kTextJoin), n.Selected >= 0 && n.SignedIn);
            button(NetAction.NewGame, 225.0f, 375.0f, Tr(kTextNewGame), n.SignedIn && n.Worlds.Count != 0);
            button(NetAction.Update, 385.0f, 530.0f, Tr(kTextUpdateList), n.SignedIn);
            button(NetAction.Back, 540.0f, 620.0f, Tr("Back"));
            return l;
        }

        // The lobby.
        bool host = n.Session.IsHost;
        int mySlot = n.Session.HasLocalGamer ? n.Lobby.SlotOf(n.Session.LocalId) : -1;
        var state = n.Lobby.State;
        bool ready = mySlot >= 0 && state.Slots[mySlot].Ready;
        l.Title = state.CustomHash != 0 ? TrFormat("World: {0}", state.CustomName) : MissionTitle(state.World);
        if (state.CustomHash != 0 && !host && !NetHasLobbyWorld())
        {
            int got = n.CustomGot.Count(piece => piece);
            int pieces = Std.Max(n.CustomGot.Length, 1);
            line(TrFormat("Receiving the host's world ... {0} %", Std.ToString(100 * got / pieces)), centre, 172.0f, 0.42f, true, true);
        }
        if (n.Typing)
        {
            line(Tr(kTextSendMessage) + ":  " + n.Draft + "_", left, 268.0f, 0.5f);
            int shown = Std.Min(n.Chat.Count, 5);
            for (int j = 0; j < shown; ++j) line(n.Chat[n.Chat.Count - (shown - j)], left, 296.0f + 20.0f * (float)j, 0.42f);
            return l;
        }
        if (host && n.Worlds.Count > 1)
        {
            l.Add(NetAction.WorldPrev, new PanelButton { Rect = rect(20.0f, 26.0f, 70.0f, 62.0f), Label = "<", Size = 0.6f });
            l.Add(NetAction.WorldNext, new PanelButton { Rect = rect(570.0f, 26.0f, 620.0f, 62.0f), Label = ">", Size = 0.6f });
        }
        line(Tr(kTextPlayerList), left, 66.0f);
        for (int i = 0; i < kMaxPlayers; ++i)
        {
            var slot = state.Slots[i];
            float y = 92.0f + 26.0f * (float)i;
            if (!slot.Present)
            {
                line(Std.ToString(i + 1) + ".   -", left + 10.0f * s, y, 0.45f, true);
                continue;
            }
            string who = Std.ToString(i + 1) + ".   " + slot.Name;
            if (i == 0) who += Tr("  (host)");
            if (i == mySlot) who += Tr("  (you)");
            line(who, left + 10.0f * s, y);
            line(Tr(kTeamNames[slot.Team % kTeams]), centre + 40.0f * s, y);
            if (slot.Playing) line(Tr("playing"), centre + 170.0f * s, y, 0.45f, true);
            else line(slot.Ready ? Tr("Ready") : "...", centre + 170.0f * s, y, 0.45f, !slot.Ready);
            // The last match (Q-021): his place, kills / deaths.
            var score = n.Scores[i];
            if (n.Scored && score.Played && score.Name == slot.Name)
            {
                int place = NetPlaceOf(i);
                line(Tr(NetPlaceNames[place is >= 0 and <= 4 ? place : 0]) + " " + Std.ToString(score.Kills) + "/" +
                    Std.ToString(score.Deaths), centre + 235.0f * s, y, 0.42f, true);
            }
        }
        // The match's settings (Galaxy's, Q-022): the host's to change, everyone's to see.
        string livesText = TrFormat("Lives: {0}", Std.ToString((int)state.Lives));
        string timeText = TimeLimitText(state.Minutes);
        if (host)
        {
            l.Add(NetAction.Lives,
                new PanelButton { Rect = rect(20.0f, 188.0f, 170.0f, 212.0f), Label = livesText, Size = 0.42f, Enabled = !ready });
            l.Add(NetAction.TimeLimit,
                new PanelButton { Rect = rect(180.0f, 188.0f, 400.0f, 212.0f), Label = timeText, Size = 0.42f, Enabled = !ready });
        }
        else line(livesText + "      " + timeText, left, 204.0f, 0.42f, true);
        line(Tr(kTextChatZone), left, 236.0f);
        for (int j = 0; j < n.Chat.Count; ++j) line(n.Chat[j], left + 10.0f * s, 258.0f + 20.0f * (float)j, 0.42f);
        if (n.Message.Length != 0) line(n.Message, centre, 384.0f, 0.45f, false, true);
        else if (mySlot < 0) line(Tr("Waiting for the host ..."), centre, 384.0f, 0.45f, true, true);
        else if (host && !n.Lobby.CanStart())
            line(Tr("Start when every player is ready (two at least)."), centre, 384.0f, 0.42f, true, true);
        button(NetAction.Colour, 20.0f, 130.0f, Tr("Colour"), mySlot >= 0 && !ready);
        button(NetAction.Ready, 140.0f, 260.0f, ready ? Tr("Ready") : Tr(kTextReady), mySlot >= 0 && (ready || NetHasLobbyWorld()), ready);
        button(NetAction.Chat, 270.0f, 420.0f, Tr(kTextSendMessage), mySlot >= 0);
        if (host) button(NetAction.Start, 430.0f, 520.0f, Tr("Start"), n.Lobby.CanStart());
        button(NetAction.Leave, 530.0f, 620.0f, Tr("Leave"));
        return l;
    }

    private List<Rect> NetFocusTargets(int viewportW, int viewportH)
    {
        if (!NetScreenShown()) return [];
        if (net_!.Typing) return net_.Keyboard.Rects();
        return BuildNetScreen(viewportW, viewportH).Buttons.Where(b => b.Enabled).Select(b => b.Rect).ToList();
    }

    // The keyboard over the panel's upper part.
    private static Rect NetKeyboardArea(int w, int h) => InputPad.PanelRect(20.0f, 64.0f, 620.0f, 254.0f, w, h);

    private void NetStartTyping(int viewportW, int viewportH, bool address = false)
    {
        var n = net_!;
        n.Typing = true;
        n.TypingAddress = address;
        n.Draft = address ? n.Address : "";
        n.TypedKeys.Clear();
        n.Keyboard.Layout(NetKeyboardArea(viewportW, viewportH), address);
        n.Keyboard.Begin(n.Draft, !address);
    }

    private void NetSetAddress(string typed, bool save)
    {
        var n = net_!;
        string address = string.Concat(typed.Where(c => c is >= '\x21' and < '\x7f').Take(kAddressInput));
        if (!n.Session.SetSearchAddress(address))
        {
            n.Message = TrFormat("Not an address: {0} ({1}).", address, n.Session.LastError);
            return;
        }
        n.Address = address;
        n.FindSeconds = kFindEverySeconds; // searched again at once
        if (!save) return;
        n.Message = address.Length == 0 ? Tr("Games are searched on the local network.")
            : TrFormat("Games are searched at {0} too.", address);
        try
        {
            File.WriteAllText(UserPath(kAddressFile), n.Address + "\n" + n.Server + "\n", Encoding.Latin1);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            NetLog("the address could not be kept: " + failure.Message);
        }
    }

    private void NetFinishTyping(bool send)
    {
        var n = net_!;
        n.Typing = false;
        n.TypedKeys.Clear();
        // Over a match's play: the Escape or Enter that ended the line is still down; it does not
        // pause nor confirm.
        if (n.Match)
        {
            pauseKeyWasDown_ = true;
            menuConfirmWasDown_ = true;
        }
        if (n.TypingAddress)
        {
            n.TypingAddress = false;
            if (send) NetSetAddress(n.Draft, true);
            n.Draft = "";
            return;
        }
        string text = CleanText(n.Draft, kChatInput);
        n.Draft = "";
        if (!send || text.Length == 0) return;
        // ChatSend (event.cpp:4554-4580): "<name> text", shown here and sent to everyone.
        var chat = new Message { Kind = MessageKind.Chat, Text = CleanText("<" + n.Name + "> " + text, kMaxChat) };
        NetKeepChat(chat.Text);
        NetSend(chat);
    }

    private void NetTypedKey(Keys key, bool shift)
    {
        if (net_ is { Typing: true } && net_.TypedKeys.Count < 64) net_.TypedKeys.Add((key, shift));
    }

    private bool NetWantsText() => net_ is { Typing: true } && (net_.Screen != NetGame.ScreenKind.None || net_.Match);
    private bool NetTypingInMatch() => NetMatchActive() && net_!.Typing;

    // A chat line during the match (Galaxy's, Q-022; SB2's chat was the lobby's): typed over the
    // play, the game going on; Enter sends it, Escape gives it up.
    private void NetStartMatchTyping()
    {
        var n = net_!;
        n.Typing = true;
        n.TypingAddress = false;
        n.Draft = "";
        n.TypedKeys.Clear();
    }

    private void NetNoticeKill(byte killer, int victimSlot)
    {
        var n = net_!;
        if (killer >= kMaxPlayers || victimSlot is < 0 or >= kMaxPlayers || killer == victimSlot) return;
        var who = n.Scores[killer];
        var whom = n.Scores[victimSlot];
        if (!who.Played || !whom.Played) return;
        // "You" and "you" whole sentences of their own: a language puts them where its grammar wants.
        NetNotice(killer == n.Slot ? TrFormat("You got {0} !", whom.Name)
            : victimSlot == n.Slot ? TrFormat("{0} got you !", who.Name)
            : KillNotice(who.Name, whom.Name));
    }

    private void UpdateNetScreen(MouseState mouse, int viewportW, int viewportH, bool escapePressed)
    {
        var n = net_!;
        if (n.Typing)
        {
            int limit = n.TypingAddress ? kAddressInput : kChatInput;
            foreach (var (key, shift) in n.TypedKeys)
            {
                if (ScreenKeyboard.TypeKey(key, shift, ref n.Draft, limit, n.TypingAddress) != ScreenKeyboard.Result.Done) continue;
                NetFinishTyping(true);
                return;
            }
            n.TypedKeys.Clear();
            var typed = inputPad_.UpdatePanel(mouse, [], n.Keyboard);
            if (typed.KeyboardKey >= 0)
            {
                var result = n.Keyboard.Press(typed.KeyboardKey, ref n.Draft, limit);
                if (result == ScreenKeyboard.Result.Done) NetFinishTyping(true);
                else if (result == ScreenKeyboard.Result.Cancel) NetFinishTyping(false);
            }
            else if (typed.OutsideClick || escapePressed) NetFinishTyping(typed.OutsideClick && !escapePressed);
            return;
        }
        if (escapePressed)
        {
            if (n.Screen == NetGame.ScreenKind.Lobby) NetLeaveLobby();
            else CloseMultiplayer();
            return;
        }
        var layout = BuildNetScreen(viewportW, viewportH);
        var input = inputPad_.UpdatePanel(mouse, layout.Buttons);
        if (input.Button < 0 || input.Button >= layout.Actions.Count) return;
        var action = layout.Actions[input.Button];
        bool host = n.Session.IsHost;
        byte me = n.Session.LocalId;
        int mySlot = n.Session.HasLocalGamer ? n.Lobby.SlotOf(me) : -1;
        var state = n.Lobby.State;
        switch (action)
        {
            case NetAction.Join:
                NetJoinGame(n.Selected);
                return;
            case NetAction.NewGame:
                NetHostGame();
                return;
            case NetAction.Update:
                n.FindSeconds = kFindEverySeconds;
                n.Message = "";
                return;
            case NetAction.Back:
                CloseMultiplayer();
                return;
            case NetAction.Address:
                n.Message = "";
                NetStartTyping(viewportW, viewportH, true);
                return;
            case NetAction.Colour:
                if (mySlot < 0) return;
                byte team = (byte)((state.Slots[mySlot].Team + 1) % kTeams);
                if (host)
                {
                    n.Lobby.SetTeam(me, team);
                    NetBroadcastLobby();
                }
                else NetSend(new Message { Kind = MessageKind.Team, Team = team });
                return;
            case NetAction.Ready:
                if (mySlot >= 0) NetSetReady(!state.Slots[mySlot].Ready);
                return;
            case NetAction.Chat:
                NetStartTyping(viewportW, viewportH);
                return;
            case NetAction.Start:
                NetStartAsHost();
                return;
            case NetAction.Leave:
                NetLeaveLobby();
                return;
            case NetAction.Lives:
                // The original's ten, or fewer (Q-022): 10, 1, 2, ... 10.
                if (!host || n.Match) return;
                state.Lives = (byte)(state.Lives % kMultiplayerLives + 1);
                NetBroadcastLobby();
                return;
            case NetAction.TimeLimit:
                if (!host || n.Match) return;
                state.Minutes = (byte)kTimeLimits[(Array.IndexOf(kTimeLimits, (int)state.Minutes) + 1) % kTimeLimits.Length];
                NetBroadcastLobby();
                return;
            case NetAction.WorldPrev:
            case NetAction.WorldNext:
                if (host && n.Worlds.Count != 0)
                {
                    // The multiplayer worlds, then the host's of the editor (Q-022).
                    int count = n.Worlds.Count + n.CustomWorlds.Count;
                    int index = 0;
                    if (state.CustomHash != 0)
                    {
                        int k = n.CustomWorlds.FindLastIndex(world => world.Name == state.CustomName);
                        if (k >= 0) index = n.Worlds.Count + k;
                    }
                    else index = Std.Max(n.Worlds.IndexOf(state.World), 0);
                    NetChooseWorld(action == NetAction.WorldNext ? (index + 1) % count : (index + count - 1) % count);
                }
                return;
            default:
                if (action >= NetAction.Row0 && action < NetAction.Row0 + kNetListRows) n.Selected = action - NetAction.Row0;
                return;
        }
    }

    private bool NetHostGame()
    {
        var n = net_!;
        if (n.Worlds.Count == 0 || !n.Session.Host(n.ContentHash, n.Worlds[0]))
        {
            n.Message = n.Session.LastError;
            return false;
        }
        n.Lobby = new NetLobby();
        n.Lobby.State.World = (ushort)n.Worlds[0];
        n.Chat.Clear();
        n.Message = "";
        n.Screen = NetGame.ScreenKind.Lobby;
        return true;
    }

    private bool NetJoinGame(int index)
    {
        var n = net_!;
        if (index < 0 || !n.Session.Join(index))
        {
            n.Message = n.Session.LastError.Length == 0 ? Tr("Could not join that game.") : n.Session.LastError;
            n.FindSeconds = kFindEverySeconds;
            return false;
        }
        n.Lobby = new NetLobby();
        n.Chat.Clear();
        n.HelloSent = false;
        n.LobbySeconds = 0.0f;
        n.Message = "";
        n.Screen = NetGame.ScreenKind.Lobby;
        return true;
    }

    private void NetSetReady(bool ready)
    {
        var n = net_!;
        if (!n.Session.HasLocalGamer || n.Lobby.SlotOf(n.Session.LocalId) < 0) return;
        if (ready && !NetHasLobbyWorld()) return; // the host's editor world not here yet
        if (n.Session.IsHost)
        {
            n.Lobby.SetReady(n.Session.LocalId, ready);
            NetBroadcastLobby();
            return;
        }
        NetSend(new Message { Kind = MessageKind.Ready, Ready = ready });
    }

    private void NetStartAsHost()
    {
        var n = net_!;
        if (!n.Session.IsHost || !n.Lobby.CanStart()) return;
        n.Lobby.MatchStarted();
        NetBroadcastLobby();
        var state = n.Lobby.State;
        NetSend(new Message
        {
            Kind = MessageKind.Start, World = state.World, WorldHash = n.ContentHash, Lives = state.Lives, Minutes = state.Minutes,
            CustomHash = state.CustomHash,
        });
        StartNetMatch(state.World);
    }

    // GALAXY_NET_TEST=host|join (tools/net_players.sh): the screens gone through without a pointer --
    // the host makes a game, the other joins the first found, both are ready, the host starts once two
    // are there (GALAXY_NET_PLAYERS: more); the match is then the --autoplay script's.
    private static readonly string? netTestMode_ = NetVariable("GALAXY_NET_TEST");
    private static int NetNumber(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    private void NetTestStep()
    {
        if (netTestMode_ is not ("host" or "join")) return;
        bool host = netTestMode_ == "host";
        if (net_ == null)
        {
            if (phase_ == GamePhase.Init && fadeOutPhase_ == GamePhase.None && phaseTimeSeconds_ > 1.0f) OpenMultiplayer();
            return;
        }
        var n = net_;
        if (n.Match || !n.SignedIn) return;
        if (n.Screen == NetGame.ScreenKind.Browser && !n.Session.Active)
        {
            if (host) NetHostGame();
            else if (n.Session.Found.Count != 0) NetJoinGame(0);
            return;
        }
        if (n.Screen != NetGame.ScreenKind.Lobby || !n.Session.HasLocalGamer) return;
        int slot = n.Lobby.SlotOf(n.Session.LocalId);
        if (slot < 0) return;
        // GALAXY_NET_WORLD: the mission the test's host chooses (one installed), else the first.
        if (host && n.Session.IsHost && NetVariable("GALAXY_NET_WORLD") is { } forced)
        {
            int world = NetNumber(forced);
            if (world != n.Lobby.State.World && n.Worlds.Contains(world))
            {
                n.Lobby.State.World = (ushort)world;
                NetBroadcastLobby();
            }
        }
        // GALAXY_NET_CUSTOM: the host's test plays that world (its editor's, sent to the others).
        if (host && n.Session.IsHost && n.CustomWorlds.Count != 0 && n.Lobby.State.CustomHash == 0 &&
            NetVariable("GALAXY_NET_CUSTOM") != null)
            NetChooseWorld(n.Worlds.Count + n.CustomWorlds.Count - 1);
        // GALAXY_NET_PLAYERS: how many the test's host waits for (2-4), else two.
        int players = NetVariable("GALAXY_NET_PLAYERS") is { } wanted ? Std.Clamp(NetNumber(wanted), 2, kMaxPlayers) : 2;
        if (host && n.Lobby.Present() < players) return;
        if (!NetHasLobbyWorld()) return;
        if (!n.Lobby.State.Slots[slot].Ready && !n.TestReadyAsked)
        {
            NetSetReady(true);
            n.TestReadyAsked = true; // once; the host's next lobby shows it
        }
        if (host) NetStartAsHost();
    }

    private void NetLeaveLobby()
    {
        var n = net_!;
        n.Session.Leave();
        n.Screen = NetGame.ScreenKind.Browser;
        n.Typing = false;
        n.Selected = -1;
        n.Message = "";
        n.FindSeconds = kFindEverySeconds;
    }

    private void DrawNetScreen(GraphicsDevice device, int viewportW, int viewportH)
    {
        var layout = BuildNetScreen(viewportW, viewportH);
        inputPad_.DrawPanel(device, viewportW, viewportH, layout.Title, layout.Buttons, layout.Lines,
            net_!.Typing ? net_.Keyboard : null, focusHighlight_);
    }

    // ---- The match ----

    // The lobby's world as bytes: a multiplayer world, or the host's of the editor (Q-022), whole here.
    private byte[]? NetWorldBytes(int worldNumber)
    {
        var n = net_!;
        if (n.Lobby.State.CustomHash != 0) return NetHasLobbyWorld() ? n.CustomBytes : null;
        return ReadWorldBytes(MissionWorldPath(worldNumber)) is { } bytes ? Encoding.Latin1.GetBytes(bytes) : null;
    }

    private void StartNetMatch(int worldNumber)
    {
        var n = net_!;
        var state = n.Lobby.State;
        int slot = n.Session.HasLocalGamer ? n.Lobby.SlotOf(n.Session.LocalId) : -1;
        bool custom = state.CustomHash != 0;
        byte[]? bytes = NetWorldBytes(worldNumber);
        if (slot < 0 || bytes == null || !worldRuntime_.LoadFromVwrBytes(bytes))
        {
            n.Message = custom ? TrFormat("The world {0} could not be started.", state.CustomName)
                : TrFormat("Mission #{0} could not be started.", Std.ToString(worldNumber));
            NetLog(n.Message);
            return;
        }
        n.Slot = slot;
        n.Team = state.Slots[slot].Team;
        n.World = worldNumber;
        n.Peers.Clear();
        n.Scores = NetGame.NewScores();
        n.OutCount = 0;
        n.Scored = true;
        n.Killer = kNoKiller;
        for (int i = 0; i < kMaxPlayers; ++i)
        {
            var s = state.Slots[i];
            if (!s.Present) continue;
            (n.Scores[i].Played, n.Scores[i].Name, n.Scores[i].Team) = (true, s.Name, s.Team);
            if (i != slot) n.Peers.Add(new NetGame.Peer { Id = s.GamerId, Team = s.Team, Name = s.Name, Slot = i });
        }

        titleSceneActive_ = false;
        titleSceneRequested_ = false;
        winCheerActive_ = false;
        pendingSkate_ = new();
        teleportArrivalGuard_ = false;
        loadedMissionPath_ = ""; // no demo is recorded, no mission saved
        StopVehicleMotorSound();
        RebuildWorldPresentation();
        // PlayPrepare (decblock.cpp:1430-1438): the crates, the goals and the enemy Blupis go.
        var objects = worldRuntime_.GetMobileObjectsMutable();
        foreach (var obj in objects)
            if (RemovedInMultiplayer((int)obj.Type)) obj.Active = false;

        // ... ten lives, his team's bombs, at his team's start (decblock.cpp:1349-1353).
        interaction_ = new InteractionSystem();
        // The host's lives (the original's ten unless changed, Q-022); GALAXY_NET_LIVES for a test's
        // short match (tools/net_players.sh). The time limit likewise (GALAXY_NET_SECONDS: in seconds).
        int lives = Std.Clamp(NetVariable("GALAXY_NET_LIVES") is { } forcedLives ? NetNumber(forcedLives) : state.Lives, 0, kMultiplayerLives);
        n.LimitSeconds = NetVariable("GALAXY_NET_SECONDS") is { } forcedSeconds &&
            float.TryParse(forcedSeconds, NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds)
            ? Std.Max(0.0f, seconds) : 60.0f * (float)state.Minutes;
        n.MatchSeconds = 0.0f;
        n.TimeUp = false;
        n.FinalPlaces = new byte[kMaxPlayers];
        interaction_.SetLives(lives);
        interaction_.SetPersoTeam(n.Team);
        interaction_.SeedRandom((uint)Random.Shared.NextInt64(0, 1L << 32));
        blupi_ = new BlupiController();
        blupi_.SetSolidBoxes(worldRuntime_.SolidBigDecorBoxes());
        wasInHelicopter_ = false;
        hideGhosts_.Clear();
        hideGhostTracking_ = false;
        PlayerStart? start;
        try
        {
            start = PlayerStarts.Find(worldRuntime_.GetWorld(), (PlayerStartColor)n.Team) ??
                PlayerStarts.Find(worldRuntime_.GetWorld(), PlayerStartColor.Yellow);
        }
        catch (Exception)
        {
            start = null; // damaged metadata of another's world
        }
        if (start is { } place)
        {
            PlaceBlupi((float)place.X - WorldRuntime.kWorldCenterX, (float)place.Y, (float)place.Z - WorldRuntime.kWorldCenterZ);
            blupi_.SetYaw(place.Yaw);
        }
        else
            PlaceBlupi(CustomWorldStorage.kEditorStarterSpawnRenderX, CustomWorldStorage.kEditorStarterSpawnY,
                CustomWorldStorage.kEditorStarterSpawnRenderZ);
        chaseCamera_.Reset(blupi_.GetYaw());
        cameraSmoothedInitialized_ = false;
        missionStartPending_ = false;
        recordingResume_ = false;

        // Back after a drop (Q-022): his lives and the match's statistics and clock as the host has
        // them; his new objects numbered past those he made before.
        uint firstSpawn = 1;
        if (n.Rejoin is { } r)
        {
            interaction_.SetLives(r.Lives);
            n.MatchSeconds = r.Seconds;
            firstSpawn = r.FirstSpawn;
            n.OutCount = 0;
            for (int i = 0; i < kMaxPlayers; ++i)
            {
                var wire = r.Scores[i];
                if (!wire.Played) continue;
                n.Scores[i] = new NetGame.Score
                {
                    Played = true, Name = wire.Name, Team = wire.Team, Deaths = wire.Deaths, Kills = wire.Kills, Out = wire.Out,
                    Left = wire.Left,
                };
                n.OutCount = Std.Max(n.OutCount, wire.Out);
                foreach (var peer in n.Peers)
                    if (peer.Slot == i && wire.Out > 0) peer.Present = false;
            }
            NetLog($"back in the match ({r.Lives} lives left).");
            NetNotice(Tr("Back in the match !"));
        }
        n.Replicator.Begin(objects, slot, firstSpawn);
        n.Replicator.Snapshot(worldRuntime_.GetWorld(), objects);
        NetClearQueues();
        n.HostId = n.Session.HostId;
        n.Match = true;
        n.Tick = 0;
        n.Lost = n.Won = false;
        n.LocalPaused = false;
        n.Notices.Clear();
        n.Typing = false;
        n.Screen = NetGame.ScreenKind.None;
        SetPhase(GamePhase.Play, true);
        NetLog((custom ? "the world " + state.CustomName : $"mission {worldNumber}") +
            $" starts, {n.Name} in {kTeamNames[n.Team % kTeams]} with {n.Peers.Count} others.");
    }

    private void NetClearQueues()
    {
        var n = net_!;
        n.Incoming.Clear();
        n.SoundsIn.Clear();
        n.SoundsOut.Clear();
        n.LiftsIn.Clear();
        n.LiftSteps.Clear();
        n.SoundsLogged = n.LiftsLogged = 0;
    }

    private void NetBeforeStep()
    {
        var n = net_!;
        var world = worldRuntime_.GetWorldMutable();
        var objects = worldRuntime_.GetMobileObjectsMutable();
        foreach (var e in n.Incoming)
        {
            n.Replicator.Apply(e, world, objects);
            if (e.Kind == EventKind.ObjectSpawned) NetLog($"object {e.A} of another at ({G(e.X)}, {G(e.Y)}, {G(e.Z)}).");
        }
        n.Incoming.Clear();
        // The host's lifts (decmove.cpp:283-311, NetAscenseurSynchro): each at the start of the stop
        // the host's has just begun, so that a lift is where the host's is on every machine. The
        // original's copy of the step to every other lift of the same shape is not needed: the
        // host sends each of its own.
        foreach (var lift in n.LiftsIn)
        {
            if (lift.Index < 0 || lift.Index >= objects.Count) continue;
            var obj = objects[lift.Index];
            if (!NetIsMovingLift(obj)) continue;
            obj.PatrolStep = lift.Step;
            obj.PatrolTime = 0.0f;
            bool atStart = lift.Step == 1;
            obj.CurrentX = atStart ? obj.PosStartX : obj.PosEndX;
            obj.CurrentY = atStart ? obj.PosStartY : obj.PosEndY;
            obj.CurrentZ = atStart ? obj.PosStartZ : obj.PosEndZ;
            if (n.LiftsLogged >= 8) continue;
            ++n.LiftsLogged;
            NetLog($"lift #{lift.Index} follows the host's (step {lift.Step}).");
        }
        n.LiftsIn.Clear();
        if (n.Session.IsHost)
        {
            n.LiftSteps.Clear();
            foreach (var obj in objects) n.LiftSteps.Add(NetIsMovingLift(obj) ? obj.PatrolStep : -1);
        }
        n.Replicator.Snapshot(world, objects);
        // The others' sounds, where they made them (decmove.cpp:183-190); then his own noted.
        foreach (var made in n.SoundsIn)
        {
            var channel = (SoundChannel)made.Channel;
            if (made.Stop) sound_.Stop(channel);
            else sound_.PlayRemote(channel, made.X, made.Y, made.Z);
            if (n.SoundsLogged >= 12) continue;
            ++n.SoundsLogged;
            NetLog($"sound {made.Channel}{(made.Stop ? " stopped" : "")} of another at ({G(made.X)}, {G(made.Y)}, {G(made.Z)}).");
        }
        n.SoundsIn.Clear();
        n.SoundsOut.Clear();
        sound_.SetOutbox(n.SoundsOut);
    }

    private void NetAfterStep()
    {
        var n = net_!;
        NetCheckCloudTouch();
        // Who killed him (the statistics): the maker of the shot or of the bomb he met, or for a bomb
        // of the world the one player of its colour.
        int index = interaction_.DeathObject();
        if (index >= 0)
        {
            // Its type as it was (its slot already holds the pop of its end).
            int killer = n.Replicator.OwnerOf(index);
            int type = (int)interaction_.DeathObjectType();
            if (killer < 0 && type is >= 200 and <= 203)
            {
                for (int i = 0; i < kMaxPlayers; ++i)
                {
                    if (!n.Scores[i].Played || i == n.Slot || n.Scores[i].Team != type - 200) continue;
                    killer = killer < 0 ? i : -2; // two of that colour: nobody's in particular
                }
            }
            if (killer is >= 0 and < kMaxPlayers && killer != n.Slot) n.Killer = (byte)killer;
        }
        sound_.SetOutbox(null);
        foreach (var some in n.SoundsOut.Chunk(kMaxSounds))
            NetSend(new Message
            {
                Kind = MessageKind.Sounds,
                Sounds = [.. some.Select(made => new SoundEvent((byte)made.Channel, made.Stop, made.X, made.Y, made.Z))],
            });
        n.SoundsOut.Clear();
        // The host: each lift whose stop at an end has just begun (decmove.cpp:571-579, 620-628).
        NetSendLiftSyncs();
        var events = n.Replicator.Diff(worldRuntime_.GetWorld(), worldRuntime_.GetMobileObjects());
        foreach (var e in events)
            // What this machine changed in the world, as sent (rare: a pickup, a bomb, a wall).
            NetLog(e.Kind switch
            {
                EventKind.ObjectSpawned => $"object {e.A} sent from ({G(e.X)}, {G(e.Y)}, {G(e.Z)}).",
                EventKind.ObjectRetired => $"object #{e.Id} gone, sent.",
                EventKind.SpawnRetired => $"object {e.Id:x} gone, sent.",
                _ => $"block ({e.A}, {e.B}, {e.C}) sent.",
            });
        foreach (var some in events.Chunk(kMaxEvents)) NetSend(new Message { Kind = MessageKind.Events, Events = [.. some] });
        ++n.Tick;
        if (n.Tick % kPoseEveryTicks == 0 && !n.Lost) NetSendPose();
        NetCheckWin();
    }

    private void NetAgePeers(float dt)
    {
        if (!NetMatchActive()) return;
        foreach (var peer in net_!.Peers) peer.Age += dt;
    }

    private void NetSendPose()
    {
        var n = net_!;
        n.PoseSeconds = 0.0f;
        var m = new Message { Kind = MessageKind.Pose };
        ref var pose = ref m.Pose;
        pose.Tick = n.Tick;
        pose.X = blupi_.GetX();
        pose.Y = blupi_.GetY();
        pose.Z = blupi_.GetZ();
        var charred = BlupiCharredShape();
        bool glued = BlupiGlueModel() != null;
        if (glued) charred = new CharredShape(true, 0.06f, 1.5f, false);
        var world = BlupiModelWorld(charred);
        pose.World =
        [
            world.M11, world.M12, world.M13, world.M21, world.M22, world.M23, world.M31, world.M32, world.M33, world.M41, world.M42,
            world.M43,
        ];
        int clip = n.ClipNames.BinarySearch(blupiActiveClipName_, StringComparer.Ordinal);
        bool known = clip >= 0;
        pose.Clip = known ? (ushort)clip : (ushort)0;
        pose.ClipSeconds = (float)(blupiClipTimeSeconds_ % 1000.0);
        pose.Alpha = (byte)(Std.Clamp(blupi_.GetDrawOpacity(worldRuntime_.GetAnimPhase()), 0.0f, 1.0f) * 255.0f);
        // The original draws no remote Blupi whose icon is -1 (decblock.cpp:1256): hidden, dying as
        // a sprite, between lives.
        bool hidden = !known || !blupiModelLoaded_ || (blupiModelIsReal_ && blupi_.IsAnimIconInvisible()) ||
            BlupiDrawnAsDeathSprite() || blupi_.IsDeathHidden();
        pose.Flags = (byte)((hidden ? kPoseHidden : 0) | (charred.Charred && !glued ? kPoseCharred : 0) | (glued ? kPoseGlued : 0));
        pose.Lives = (byte)Std.Clamp(interaction_.Lives(), 0, kMultiplayerLives);
        // m_blupiSec (decblock.cpp:1733-1778): the power he has; none while dying or teleporting.
        pose.Aura = blupi_.IsDeathLocked() || blupi_.IsTeleporting() ? (byte)0 : (byte)blupi_.GetSecretPower();
        NetSend(m);
    }

    private void NetCheckWin()
    {
        var n = net_!;
        if (!n.Match || n.Lost || n.Won || phase_ != GamePhase.Play) return;
        if (LastSurvivor(1 + NetOthersPresent()) && !n.TimeUp) NetDeclareWin();
    }

    // This player wins (the last survivor, or first when time is up).
    private void NetDeclareWin()
    {
        var n = net_!;
        // decblupi.cpp:4097-4125: sound 14, ACTION_WIN, and at its end the win screen.
        n.Won = true;
        n.Scores[n.Slot].Won = true;
        NetLogResults();
        if (!n.TimeUp) NetNotice(Tr(kTextWon));
        sound_.Play(SoundChannel.SoundChannel14);
        if (blupi_.IsInVehicle()) blupi_.TriggerDismount();
        if (blupi_.TriggerOneShotAnim(BlupiController.AnimState.Win, BlupiController.kWinDuration))
        {
            winCheerActive_ = true;
            float dx = camera_.Position.X - blupi_.GetX();
            float dz = camera_.Position.Z - blupi_.GetZ();
            blupi_.SetYaw(MathF.Atan2(dx, -dz));
        }
        else SetPhase(GamePhase.Win);
    }

    private void NetTimeUp()
    {
        // The host's ranks when the time limit is reached (Galaxy's, Q-022; SB2 has no time limit):
        // those still in by the lives they have left, then their kills, then the fewer deaths, the
        // same shared; then those already out, the last out first.
        var n = net_!;
        List<(int Slot, int Lives, int Kills, int Deaths)> inside = [];
        List<(int Order, int Slot)> outside = [];
        for (int i = 0; i < kMaxPlayers; ++i)
        {
            var score = n.Scores[i];
            if (!score.Played) continue;
            if (score.Out > 0 || (i == n.Slot && n.Lost))
            {
                outside.Add((score.Out, i));
                continue;
            }
            int lives = 0;
            if (i == n.Slot) lives = interaction_.Lives();
            else
                foreach (var peer in n.Peers)
                    if (NetSlotOf(peer.Id) == i) lives = peer.Lives;
            inside.Add((i, lives, score.Kills, score.Deaths));
        }
        var ranked = inside.OrderByDescending(p => p.Lives).ThenByDescending(p => p.Kills).ThenBy(p => p.Deaths).ToList();
        var places = new byte[kMaxPlayers];
        for (int k = 0; k < ranked.Count; ++k)
        {
            bool tied = k > 0 && ranked[k].Lives == ranked[k - 1].Lives && ranked[k].Kills == ranked[k - 1].Kills &&
                ranked[k].Deaths == ranked[k - 1].Deaths;
            places[ranked[k].Slot] = tied ? places[ranked[k - 1].Slot] : (byte)(k + 1);
        }
        byte next = (byte)(ranked.Count + 1);
        foreach (var (_, slot) in outside.OrderByDescending(p => p.Order)) places[slot] = next++;
        NetSend(new Message { Kind = MessageKind.TimeUp, Places = places });
        NetApplyTimeUp(places);
    }

    private void NetApplyTimeUp(byte[] places)
    {
        var n = net_!;
        if (n.TimeUp || !n.Match) return;
        n.TimeUp = true;
        n.FinalPlaces = places;
        for (int i = 0; i < kMaxPlayers; ++i)
            if (places[i] == 1 && n.Scores[i].Played) n.Scores[i].Won = true;
        NetNotice(Tr(kTextTimeUp));
        NetLog("the time is up.");
        if (n.Lost || n.Won) // already out (his results now final) or won
        {
            NetLogResults();
            return;
        }
        if (places[n.Slot] == 1)
        {
            NetDeclareWin();
            return;
        }
        // Not first: the match is over for him as for one knocked out (nothing sent: all know).
        n.Lost = true;
        NetLogResults();
        if (blupi_.IsInVehicle()) blupi_.TriggerDismount();
        SetPhase(GamePhase.Lost, true);
    }

    private void NetSendDie(int livesLeft)
    {
        if (!NetMatchActive()) return;
        var n = net_!;
        byte killer = Std.Exchange(ref n.Killer, kNoKiller);
        NetNoticeKill(killer, n.Slot); // "Ann got you !"
        NetScoreDeath(n.Slot, killer);
        NetSend(new Message { Kind = MessageKind.Die, Lives = (byte)Std.Clamp(livesLeft, 0, kMultiplayerLives), Killer = killer });
    }

    private void NetSendLost()
    {
        if (!NetMatchActive() || net_!.Lost) return;
        var n = net_;
        n.Lost = true;
        byte killer = Std.Exchange(ref n.Killer, kNoKiller);
        NetSend(new Message { Kind = MessageKind.Lost, Killer = killer });
        NetNoticeKill(killer, n.Slot);
        NetScoreDeath(n.Slot, killer); // the last death (PK_LOST alone, no PK_DIE)
        NetScoreOut(n.Slot);
        NetLogResults();
    }

    private void LeaveNetMatch()
    {
        if (net_ == null) return;
        var n = net_;
        n.Session.Leave();
        n.Match = false;
        n.Peers.Clear();
        NetClearQueues();
        n.HostId = n.Session.HostId;
        sound_.SetOutbox(null);
        n.Notices.Clear();
        n.Screen = NetGame.ScreenKind.None;
        interaction_ = new InteractionSystem(); // his ten lives stay in the network game
        StopVehicleMotorSound();
    }

    private void NetPhaseChanged(GamePhase previous, GamePhase next)
    {
        if (!NetMatchActive()) return;
        var n = net_!;
        // PK_PAUSE (event.cpp:1565-1580): a pause stops everyone's game, going on starts it again.
        bool paused = next is GamePhase.Pause or GamePhase.PlaySetup;
        if (paused != n.LocalPaused && (next == GamePhase.Play || paused) && !n.Lost)
        {
            n.LocalPaused = paused;
            NetSend(new Message { Kind = MessageKind.Pause, Ready = paused });
        }
        // Pause's Menu: PK_ABANDON (event.cpp:2737-2742), the game left.
        if (next == GamePhase.Init && previous != GamePhase.Win && previous != GamePhase.Lost)
        {
            if (n.LocalPaused) NetSend(new Message { Kind = MessageKind.Pause, Ready = false });
            NetSend(new Message { Kind = MessageKind.Abandon });
            LeaveNetMatch();
        }
    }

    private static float NetPoseBlend(NetGame n, int index)
    {
        var peer = n.Peers[index];
        float[] p = peer.Pose.World, q = peer.Previous.World;
        float jump = MathF.Abs(p[9] - q[9]) + MathF.Abs(p[10] - q[10]) + MathF.Abs(p[11] - q[11]);
        if (jump > 3.0f) return 1.0f; // a new life, a teleport: there at once
        return Std.Clamp(peer.Age / Std.Max(peer.Interval, 0.02f), 0.0f, 1.0f);
    }

    // Where a peer is now, between his last two poses.
    private static Vector3 NetPeerPlace(NetGame n, int index)
    {
        var peer = n.Peers[index];
        float t = NetPoseBlend(n, index);
        float lerp(float a, float b) => a + (b - a) * t;
        return new Vector3(lerp(peer.Previous.X, peer.Pose.X), lerp(peer.Previous.Y, peer.Pose.Y), lerp(peer.Previous.Z, peer.Pose.Z));
    }

    private List<NetAura> NetPeerAuras()
    {
        List<NetAura> auras = [];
        if (!NetMatchActive() || phase_ == GamePhase.Editor) return auras;
        var n = net_!;
        for (int i = 0; i < n.Peers.Count; ++i)
        {
            var peer = n.Peers[i];
            var power = (SecretPower)peer.Pose.Aura;
            if (!peer.Present || !peer.HasPose || (peer.Pose.Flags & kPoseHidden) != 0 ||
                power is not (SecretPower.Shield or SecretPower.Power or SecretPower.Cloud))
                continue;
            var at = NetPeerPlace(n, i);
            auras.Add(new NetAura(new Vector3(at.X, at.Y - 0.5f + 30.0f / 64.0f, at.Z), power, i));
        }
        return auras;
    }

    private void NetCheckCloudTouch()
    {
        var n = net_!;
        if (!n.Match || n.Lost || n.Won || phase_ != GamePhase.Play) return;
        // decblupi.cpp:3838-3841: not swimming, surfing, shielded, a cloud, hidden, Super Blupi; focused.
        if (blupi_.IsNage() || blupi_.IsSurf() || blupi_.GetSecretPower() is SecretPower.Shield or SecretPower.Cloud or SecretPower.Hide ||
            blupi_.GetCheatSuperBlupi() || !BlupiFocusRaw())
            return;
        // NetPlayerCollide (decmove.cpp:314-345): the two Blupis' rects (28 x 47 px of his 60 px
        // sprite) meet, the cloud's grown by 40 px each way: centres within 68 px across (here in X
        // and in Z) and 87 px up and down. The original takes the first player met, cloud or not;
        // here any cloud met (the order of the others is no rule of the game).
        const float kAcross = 68.0f / 64.0f;
        const float kUpDown = 87.0f / 64.0f;
        for (int i = 0; i < n.Peers.Count; ++i)
        {
            var peer = n.Peers[i];
            if (!peer.Present || !peer.HasPose || (SecretPower)peer.Pose.Aura != SecretPower.Cloud) continue;
            var at = NetPeerPlace(n, i);
            if (MathF.Abs(at.X - blupi_.GetX()) >= kAcross || MathF.Abs(at.Z - blupi_.GetZ()) >= kAcross ||
                MathF.Abs(at.Y - blupi_.GetY()) >= kUpDown)
                continue;
            NetSend(new Message { Kind = MessageKind.StopCloud, Target = peer.Id });
            // ACTION 57 (the electrocuted Blupi, m_blupiRestart, a network game's restart where he
            // stood safely): his vehicle left where he is (ObjectStart), SOUND_ELECTRO (59). Galaxy
            // has no clip of the electrocution: he dies as by lightning (Clear1, BD-0120).
            n.Killer = (byte)NetSlotOf(peer.Id);
            DismountAndDepositVehicle();
            StopVehicleMotorSound();
            sound_.Play(SoundChannel.SoundChannel59);
            blupi_.TriggerDeathLock(BlupiController.DeathCause.Clear1, true);
            NetLog($"{peer.Name}'s cloud electrocutes us.");
            return;
        }
    }

    private void NetScoreDeath(int slot, byte killer)
    {
        if (net_ == null || slot is < 0 or >= kMaxPlayers) return;
        var scores = net_.Scores;
        ++scores[slot].Deaths;
        if (killer < kMaxPlayers && killer != slot && scores[killer].Played) ++scores[killer].Kills;
    }

    private void NetScoreOut(int slot)
    {
        if (net_ == null || slot is < 0 or >= kMaxPlayers) return;
        var score = net_.Scores[slot];
        if (score.Played && score.Out == 0 && !score.Won) score.Out = ++net_.OutCount;
    }

    private List<string> NetResultLines()
    {
        // "1st  Ann (Yellow)   2 kills, 3 deaths": the winner, then who went out last, ...; those still
        // playing (seen from the Lost screen) first, without a place.
        List<string> lines = [];
        if (net_ is not { Scored: true }) return lines;
        var n = net_;
        foreach (var (place, i) in Enumerable.Range(0, kMaxPlayers).Where(i => n.Scores[i].Played).Select(i => (NetPlaceOf(i), i)).Order())
        {
            var score = n.Scores[i];
            lines.Add((place is > 0 and <= 4 ? Tr(NetPlaceNames[place]) : Tr("playing")) + "  " + score.Name + " (" +
                Tr(kTeamNames[score.Team % kTeams]) + ")  " +
                TrCount("{0} kill, ", "{0} kills, ", score.Kills, Std.ToString(score.Kills)) +
                TrCount("{0} death", "{0} deaths", score.Deaths, Std.ToString(score.Deaths)));
        }
        return lines;
    }

    private int NetPlaceOf(int slot)
    {
        // The winner 1; who went out last 2, ...; 0 still playing (or no match).
        if (net_ == null || slot is < 0 or >= kMaxPlayers || !net_.Scores[slot].Played) return 0;
        var n = net_;
        if (n.TimeUp) return n.FinalPlaces[slot]; // the host's ranks
        int played = 0, inside = 0, lastIn = -1;
        for (int i = 0; i < kMaxPlayers; ++i)
        {
            if (!n.Scores[i].Played) continue;
            ++played;
            if (n.Scores[i].Out != 0) continue;
            ++inside;
            lastIn = i;
        }
        var score = n.Scores[slot];
        if (score.Won || (inside == 1 && slot == lastIn && played > 1)) return 1;
        return score.Out > 0 ? played - score.Out + 1 : 0;
    }

    private void NetLogResults()
    {
        foreach (string line in NetResultLines()) NetLog("result: " + line);
    }

    private void NetReturnToLobby()
    {
        // A rematch (a Galaxy addition, Q-021): from the win or lost screen back to the lobby of the
        // same game, the others' places kept, to choose a mission and play again. The original closed
        // the network game there (event.cpp:2688-2700).
        if (net_ == null) return;
        var n = net_;
        n.Match = false;
        n.Peers.Clear();
        n.Incoming.Clear();
        n.SoundsIn.Clear();
        n.SoundsOut.Clear();
        n.LiftsIn.Clear();
        sound_.SetOutbox(null);
        n.Notices.Clear();
        n.LocalPaused = false;
        n.Typing = false;
        n.Message = "";
        n.LobbySeconds = 0.0f;
        n.TestReadyAsked = false;
        n.Screen = NetGame.ScreenKind.Lobby;
        interaction_ = new InteractionSystem();
        StopVehicleMotorSound();
        if (n.Session.IsHost)
        {
            n.Lobby.Back(n.Session.LocalId);
            n.Lobby.SetReady(n.Session.LocalId, false);
            NetBroadcastLobby();
        }
        else NetSend(new Message { Kind = MessageKind.Ready, Ready = false });
        NetLog("back in the lobby.");
    }

    // A gamer's lobby place, -1.
    private int NetSlotOf(byte gamerId) => net_?.Lobby.SlotOf(gamerId) ?? -1;

    // The original's: a lift whose ends differ (decmove.cpp:569).
    private static bool NetIsMovingLift(MobileObjSpec obj) =>
        obj.Active && GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.Lift &&
        (obj.PosStartX != obj.PosEndX || obj.PosStartY != obj.PosEndY || obj.PosStartZ != obj.PosEndZ);

    private bool NetRemotePaused() => NetMatchActive() && net_!.Peers.Exists(peer => peer.Present && peer.Paused);
    private int NetOthersPresent() => NetMatchActive() ? net_!.Peers.Count(peer => peer.Present) : 0;

    private void NetLogWorldHash()
    {
        // What every machine of a match must agree on once play has stopped (the long match's test,
        // Q-022): every block, and the objects that stand still -- where, of what type -- as a set
        // (a bomb laid takes the first free place, which may differ from machine to machine). The
        // lifts, enemies and shots move on each machine's own clock and are left out. One knocked
        // out no longer follows the world (his step stopped): no hash.
        if (!NetMatchActive() || net_!.Lost || phase_ != GamePhase.Play)
        {
            NetLog("no world hash (not playing).");
            return;
        }
        ulong hash = 1469598103934665603UL;
        void mix(ulong v)
        {
            for (int i = 0; i < 8; ++i)
            {
                hash ^= (v >> (8 * i)) & 0xff;
                hash *= 1099511628211UL;
            }
        }
        var world = worldRuntime_.GetWorld();
        int size = world.BlocksPerAxis;
        int solid = 0;
        for (int z = 0; z < size; ++z)
            for (int y = 0; y < size; ++y)
                for (int x = 0; x < size; ++x)
                {
                    ushort raw = world.GetBlock(x, y, z).RawValue;
                    if (raw != 0) ++solid;
                    mix(raw);
                }
        List<(int, int, int, int)> standing = [];
        foreach (var o in worldRuntime_.GetMobileObjects())
        {
            if (!o.Active || GetObjectDefinition(o.Type).SemanticKind is ObjectSemanticKind.Lift or ObjectSemanticKind.Enemy or
                ObjectSemanticKind.Projectile)
                continue;
            standing.Add(((int)o.Type, Std.Lround(o.CurrentX * 4.0f), Std.Lround(o.CurrentY * 4.0f), Std.Lround(o.CurrentZ * 4.0f)));
        }
        standing.Sort();
        foreach (var (type, x, y, z) in standing)
        {
            mix((ulong)(long)type);
            mix((ulong)(long)x);
            mix((ulong)(long)y);
            mix((ulong)(long)z);
        }
        NetLog($"world hash {hash:x16} ({solid} blocks, {standing.Count} objects standing).");
    }

    private bool NetHostHoldsClock()
    {
        // The host knocked out keeps the time limit's clock while another still plays: he goes back to
        // the lobby once the time is up (the ranks are his to send, Q-022).
        if (!NetMatchActive() || !net_!.Session.IsHost || net_.LimitSeconds <= 0.0f || net_.TimeUp) return false;
        return NetOthersPresent() > 0;
    }

    private void NetSay(string text)
    {
        if (net_ is not { Typing: true }) return;
        net_.Draft = text;
        NetFinishTyping(true);
    }

    // The host's lifts that began a stop this step (NetAfterStep).
    private void NetSendLiftSyncs()
    {
        var n = net_!;
        if (!n.Session.IsHost) return;
        var objects = worldRuntime_.GetMobileObjects();
        List<LiftSync> lifts = [];
        for (int i = 0; i < objects.Count && i < n.LiftSteps.Count; ++i)
        {
            int step = objects[i].PatrolStep;
            if (n.LiftSteps[i] < 0 || step == n.LiftSteps[i] || step is not (1 or 3) || !NetIsMovingLift(objects[i])) continue;
            lifts.Add(new LiftSync(i, (byte)step));
        }
        foreach (var some in lifts.Chunk(kMaxLifts)) NetSend(new Message { Kind = MessageKind.Lifts, Lifts = [.. some] });
    }

    private bool NetSpectating() => NetMatchActive() && net_!.Spectating && phase_ == GamePhase.Lost;

    // Start watching, or the next (+1) or previous (-1) player.
    private void NetWatch(int step)
    {
        // The players still in the match whose Blupi has been seen, in their lobby order.
        if (!NetMatchActive() || net_!.TimeUp || NetOthersPresent() <= 1) return; // decided: nothing to watch
        var n = net_;
        List<int> playing = [];
        for (int i = 0; i < n.Peers.Count; ++i)
            if (n.Peers[i].Present && n.Peers[i].HasPose) playing.Add(i);
        if (playing.Count == 0) return;
        int at = playing.IndexOf(n.Watched);
        if (!n.Spectating || at < 0)
        {
            // From the results: the world's backlog applied, its sounds not (they were long ago).
            n.Spectating = true;
            n.SoundsIn.Clear();
            n.Watched = playing[Std.Max(at, 0)];
            cameraSmoothedInitialized_ = false;
        }
        else n.Watched = playing[((at + step) % playing.Count + playing.Count) % playing.Count];
        NetLog($"watching {n.Peers[n.Watched].Name}.");
    }

    private void NetStopWatching()
    {
        if (net_ is not { Spectating: true }) return;
        net_.Spectating = false;
        NetLog("back to the results.");
    }

    // The world goes on under the watched one; the camera follows.
    private void NetSpectatorStep(float dt)
    {
        var n = net_!;
        // The match decided (one left, the winner, or the time up), or the one watched gone: the next,
        // or the results.
        if (n.TimeUp || NetOthersPresent() <= 1)
        {
            NetStopWatching();
            return;
        }
        if (n.Watched < 0 || n.Watched >= n.Peers.Count || !n.Peers[n.Watched].Present)
        {
            n.Spectating = false;
            NetWatch(+1);
            if (!n.Spectating) return;
        }
        NetAgePeers(dt);
        if (!NetRemotePaused())
        {
            // The world goes on (the others' changes, the lifts, the shots); nothing of his is sent.
            NetBeforeStep();
            worldRuntime_.Update(dt * GameSpeedFactor(gameSpeed_));
            sound_.SetOutbox(null);
            n.SoundsOut.Clear();
            NetSendLiftSyncs();
        }
        // The camera behind the one watched, as the chase camera is behind Blupi.
        var peer = n.Peers[n.Watched];
        var target = NetPeerPlace(n, n.Watched);
        target.Y += 1.0f;
        // Behind him: his model faces its +Z (the matrix's third row), so behind is the opposite way.
        float bx = -peer.Pose.World[6], bz = -peer.Pose.World[8];
        float length = MathF.Sqrt(bx * bx + bz * bz);
        if (length > 1e-4f)
        {
            bx /= length;
            bz /= length;
        }
        else (bx, bz) = (0.0f, 1.0f);
        const float kDistance = 4.0f, kElevation = 0.35f;
        Vector3 direction = new(bx * MathF.Cos(kElevation), MathF.Sin(kElevation), bz * MathF.Cos(kElevation));
        float room = Std.Max(0.8f, RaymarchWallDistance(worldRuntime_.GetWorld(), target, direction, kDistance) - 0.2f);
        var eye = target + direction * Std.Min(kDistance, room);
        if (!cameraSmoothedInitialized_)
        {
            cameraEyeSmoothed_ = eye;
            cameraTargetSmoothed_ = target;
            cameraSmoothedInitialized_ = true;
        }
        else
        {
            float a = 1.0f - MathF.Exp(-6.0f * dt);
            cameraEyeSmoothed_ += (eye - cameraEyeSmoothed_) * a;
            cameraTargetSmoothed_ += (target - cameraTargetSmoothed_) * a;
        }
        if (cameraEyeSmoothed_ == cameraTargetSmoothed_) return;
        camera_.SetLookAt(cameraEyeSmoothed_, cameraTargetSmoothed_);
        cameraTarget_ = cameraTargetSmoothed_;
    }

    // The lobby's world here (an editor's: arrived whole).
    private bool NetHasLobbyWorld() =>
        net_ != null && (net_.Lobby.State.CustomHash == 0 || net_.CustomHave == net_.Lobby.State.CustomHash);

    private void NetChooseWorld(int index)
    {
        // The host's world for the match: a multiplayer world (SB2's numbers), or past them one of his
        // editor (Q-022: its bytes sent to the others, who are ready once they have it all).
        var n = net_!;
        if (!n.Session.IsHost || index < 0) return;
        var state = n.Lobby.State;
        if (index < n.Worlds.Count)
        {
            state.World = (ushort)n.Worlds[index];
            state.CustomHash = 0;
            state.CustomName = "";
            NetBroadcastLobby();
            return;
        }
        int k = index - n.Worlds.Count;
        if (k >= n.CustomWorlds.Count) return;
        string? bytes = ReadWorldBytes(n.CustomWorlds[k].Path);
        if (string.IsNullOrEmpty(bytes) || bytes.Length > kMaxWorldBytes)
        {
            n.Message = TrFormat("{0} could not be read.", n.CustomWorlds[k].Name);
            return;
        }
        n.CustomBytes = Encoding.Latin1.GetBytes(bytes);
        n.CustomHave = NetWorldHash(n.CustomBytes);
        state.CustomHash = n.CustomHave;
        state.CustomName = CleanText(n.CustomWorlds[k].Name, kMaxWorldName);
        // A changed world: who was ready says so again with it.
        foreach (var slot in state.Slots)
            if (slot.Present && slot.GamerId != n.Session.LocalId) slot.Ready = false;
        NetBroadcastLobby();
        NetSendCustomWorld();
        NetLog($"the host's world {state.CustomName} ({n.CustomBytes.Length} bytes) chosen and sent.");
    }

    private static ulong NetWorldHash(byte[] bytes) => HashBytes(bytes) is var hash && hash != 0 ? hash : 1;

    private void NetSendCustomWorld()
    {
        var n = net_!;
        if (!n.Session.IsHost || n.Lobby.State.CustomHash == 0 || n.CustomHave != n.Lobby.State.CustomHash) return;
        for (int offset = 0; offset < n.CustomBytes.Length; offset += kWorldChunk)
            NetSend(new Message
            {
                Kind = MessageKind.WorldData, CustomHash = n.CustomHave, WorldSize = (uint)n.CustomBytes.Length, WorldOffset = (uint)offset,
                Chunk = n.CustomBytes[offset..Std.Min(n.CustomBytes.Length, offset + kWorldChunk)],
            });
    }

    private void NetReceiveWorldData(Message m)
    {
        var n = net_!;
        if (m.CustomHash == n.CustomHave) return; // already here whole
        int pieces = (int)((m.WorldSize + kWorldChunk - 1) / kWorldChunk);
        if (m.CustomHash != n.CustomAssembling || n.CustomBytes.Length != m.WorldSize)
        {
            n.CustomAssembling = m.CustomHash;
            n.CustomBytes = new byte[m.WorldSize];
            n.CustomGot = new bool[pieces];
        }
        if (m.WorldOffset % kWorldChunk != 0) return;
        int piece = (int)(m.WorldOffset / kWorldChunk);
        if (piece >= pieces || m.Chunk.Length != Std.Min((uint)kWorldChunk, m.WorldSize - m.WorldOffset)) return;
        m.Chunk.CopyTo(n.CustomBytes, (int)m.WorldOffset);
        n.CustomGot[piece] = true;
        if (n.CustomGot.Contains(false)) return;
        // Whole: its hash is the one announced, else it is asked for again by the next Hello's resend.
        if (NetWorldHash(n.CustomBytes) != m.CustomHash)
        {
            NetLog("the host's world arrived damaged; dropped.");
            n.CustomAssembling = 0;
            n.CustomGot = new bool[pieces];
            return;
        }
        n.CustomHave = m.CustomHash;
        NetLog($"the host's world received ({n.CustomBytes.Length} bytes).");
    }

    private void NetMarkLeft(int slot)
    {
        if (net_ != null && slot is >= 0 and < kMaxPlayers && net_.Scores[slot].Played) net_.Scores[slot].Left = true;
    }

    private void NetPeerBack(int slot, byte gamerId)
    {
        // His place's peer again present under his new gamer; his going out undone (the later ones
        // moved up a place).
        var n = net_!;
        if (slot is < 0 or >= kMaxPlayers) return;
        foreach (var peer in n.Peers)
        {
            if (peer.Slot != slot) continue;
            peer.Id = gamerId;
            peer.Present = true;
            peer.HasPose = false;
            peer.Silence = 0.0f;
            peer.Paused = false;
            peer.Age = 0.0f;
            NetNotice(TrFormat("{0} is back !", peer.Name));
        }
        var score = n.Scores[slot];
        if (score.Out > 0)
        {
            foreach (var other in n.Scores)
                if (other.Out > score.Out) --other.Out;
            score.Out = 0;
            n.OutCount = Std.Max(0, n.OutCount - 1);
        }
        score.Left = false;
    }

    private void NetTryRejoin(byte gamerId, Message hello)
    {
        var n = net_!;
        if (hello.ContentHash != n.ContentHash || hello.SimulationRevision != kProtocolVersion) return;
        // One who dropped from this match, by his name (another is not taken while it is played).
        string name = CleanText(hello.Name, kMaxName);
        int slot = Array.FindLastIndex(n.Scores, score => score.Played && score.Left && score.Name == name);
        if (slot < 0)
        {
            NetLog($"{hello.Name} asks to join the match in progress; not taken.");
            return;
        }
        var state = n.Lobby.State;
        if (state.Slots[slot].Present && state.Slots[slot].GamerId != gamerId) n.Lobby.Remove(state.Slots[slot].GamerId);
        state.Slots[slot] = new LobbySlot
        {
            Present = true, Playing = true, GamerId = gamerId, Team = (byte)n.Scores[slot].Team, Name = n.Scores[slot].Name,
        };
        NetBroadcastLobby();
        if (state.CustomHash != 0) NetSendCustomWorld();
        int lives = state.Lives;
        foreach (var peer in n.Peers)
            if (peer.Slot == slot) lives = peer.Lives;
        NetPeerBack(slot, gamerId);

        // The world as the match began, to send only what changed since (the host's own world is
        // brought up to date with what came in first).
        var world = worldRuntime_.GetWorldMutable();
        var objects = worldRuntime_.GetMobileObjectsMutable();
        foreach (var e in n.Incoming) n.Replicator.Apply(e, world, objects);
        n.Incoming.Clear();
        n.Replicator.Snapshot(world, objects);
        WorldRuntime start = new();
        if (NetWorldBytes(n.World) is not { } bytes || !start.LoadFromVwrBytes(bytes))
        {
            NetLog($"the world could not be read again for {hello.Name}.");
            return;
        }

        var m = new Message
        {
            Kind = MessageKind.Rejoin, Target = gamerId, RejoinSlot = (byte)slot, World = (ushort)Std.Clamp(n.World, 1, 999),
            CustomHash = state.CustomHash, Lives = (byte)Std.Clamp(lives, 0, kMultiplayerLives), Minutes = state.Minutes,
            Seconds = Std.Max(0.0f, n.MatchSeconds), FirstSpawn = n.Replicator.NextSpawnFor(slot),
        };
        for (int i = 0; i < kMaxPlayers; ++i)
        {
            var score = n.Scores[i];
            m.Scores[i] = new ScoreWire
            {
                Played = score.Played, Left = score.Left, Deaths = (byte)Std.Clamp(score.Deaths, 0, 255),
                Kills = (byte)Std.Clamp(score.Kills, 0, 255), Out = (byte)Std.Clamp(score.Out, 0, kMaxPlayers),
                Team = (byte)(score.Team % kTeams), Name = score.Name,
            };
        }
        NetSend(m);
        var events = n.Replicator.Rejoining(start.GetWorld(), world, objects);
        foreach (var some in events.Chunk(kMaxEvents))
            NetSend(new Message { Kind = MessageKind.Snapshot, Target = gamerId, Events = [.. some] });
        NetLog($"{hello.Name} is back at place {slot} ({lives} lives, {events.Count} changes of the world sent).");
    }

    private void NetStartPauseTyping(int viewportW, int viewportH)
    {
        NetStartMatchTyping();
        net_!.Keyboard.Layout(NetKeyboardArea(viewportW, viewportH));
        net_.Keyboard.Begin(net_.Draft);
    }

    private void NetUpdateMatchKeyboard(MouseState mouse, int viewportW, int viewportH)
    {
        var n = net_!;
        var input = inputPad_.UpdatePanel(mouse, [], n.Keyboard);
        if (input.KeyboardKey >= 0)
        {
            var result = n.Keyboard.Press(input.KeyboardKey, ref n.Draft, kChatInput);
            if (result == ScreenKeyboard.Result.Done) NetFinishTyping(true);
            else if (result == ScreenKeyboard.Result.Cancel) NetFinishTyping(false);
        }
        else if (input.OutsideClick) NetFinishTyping(false);
    }

    private void DrawNetMatchKeyboard(GraphicsDevice device, int viewportW, int viewportH)
    {
        // As the lobby's Send message: the line, the last chat lines, the screen's keyboard.
        var n = net_!;
        float s = (float)viewportH / 480.0f;
        float left = (float)viewportW * 0.5f - 290.0f * s;
        List<PanelLine> lines = [new() { Text = Tr(kTextSendMessage) + ":  " + n.Draft + "_", X = left, Y = 268.0f * s, Size = 0.5f }];
        int shown = Std.Min(n.Chat.Count, 5);
        for (int j = 0; j < shown; ++j)
            lines.Add(new() { Text = n.Chat[n.Chat.Count - (shown - j)], X = left, Y = (296.0f + 20.0f * (float)j) * s, Size = 0.42f });
        inputPad_.DrawPanel(device, viewportW, viewportH, Tr("Message"), [], lines, n.Keyboard, focusHighlight_);
    }
}
