using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GalaxyEggbert.Def;
using GalaxyEggbert.Game;
using GalaxyEggbert.Net;
using GalaxyEggbert.Worlds;
using Xunit;
using static GalaxyEggbert.Net.NetProtocol;
using static GalaxyEggbert.Net.NetRules;
using static GalaxyEggbert.Net.NetTexts;

namespace GalaxyEggbert.Tests;

/// <summary>The network game's messages, lobby, rules and replication (the original's VerifyNetProtocol), and the
/// port's own transport.</summary>
public class NetTests
{
    private static Message? Back(Message m) => Decode(Encode(m));
    private static Message New(MessageKind kind) => new() { Kind = kind };

    [Fact]
    public void NamesComeBackAndAreCleaned()
    {
        var hello = New(MessageKind.Hello);
        hello.SimulationRevision = 7;
        hello.ContentHash = 0x0123456789abcdefUL;
        foreach (string name in new[] { "Player A", "Hráč A", "Гравець A" })
        {
            hello.Name = name;
            var back = Back(hello)!;
            Assert.Equal((7u, hello.ContentHash, name), (back.SimulationRevision, back.ContentHash, back.Name));
        }
        Assert.Equal("abc", CleanText("ab\u0001c\ud800\ufffd", 15));
        Assert.Equal("ččččččččč", CleanText("ččččččččč", 15));
        Assert.Equal("Hrac Zlutoucky ss", AsciiText("Hráč Žluťoučký ß", 30));
        Assert.Equal("Igrok A", AsciiText("Игрок A", 15));
        Assert.Equal("Gracz Lodz", AsciiText("Gracz Łódź", 15));
        Assert.Equal("Gravets A", AsciiText("Гравець A", 15));
        var chat = New(MessageKind.Chat);
        chat.Text = new string('x', 150) + "\u0001";
        Assert.Equal(kMaxChat, Back(chat)!.Text.Length);
    }

    [Fact]
    public void LobbyAndStartComeBack()
    {
        var m = New(MessageKind.Lobby);
        m.Lobby.Slots[0] = new LobbySlot { Present = true, Ready = true, Team = 2, GamerId = 17, Name = "Ann" };
        m.Lobby.Slots[2] = new LobbySlot { Present = true, Playing = true, GamerId = 5, Name = "Ben Two" };
        var back = Back(m)!.Lobby;
        Assert.Equal((201, kMultiplayerLives, 0), (back.World, back.Lives, back.Minutes));
        Assert.True(back.Slots[0].Ready && back.Slots[0].Team == 2 && back.Slots[0].GamerId == 17 && !back.Slots[0].Playing);
        Assert.True(back.Slots[2].Name == "Ben Two" && back.Slots[2].Playing && !back.Slots[1].Present);
        m.Lobby.Lives = 3;
        m.Lobby.Minutes = 15;
        back = Back(m)!.Lobby;
        Assert.Equal((3, 15), (back.Lives, back.Minutes));
        m.Lobby.Lives = kMultiplayerLives + 1;
        Assert.Null(Back(m));
        m.Lobby.Lives = 3;
        m.Lobby.Minutes = kMaxMinutes + 1;
        Assert.Null(Back(m));
        m.Lobby.Minutes = 15;
        m.Lobby.CustomHash = 0x1234;
        m.Lobby.CustomName = "My world 3";
        back = Back(m)!.Lobby;
        Assert.Equal((0x1234UL, "My world 3"), (back.CustomHash, back.CustomName));
        m.Lobby.CustomHash = 0;
        Assert.Null(Back(m));

        var start = New(MessageKind.Start);
        (start.World, start.WorldHash, start.Lives, start.Minutes, start.CustomHash) = (212, 99, 5, 10, 0x99);
        var started = Back(start)!;
        Assert.Equal((212, 99UL, 5, 10, 0x99UL),
            (started.World, started.WorldHash, started.Lives, started.Minutes, started.CustomHash));
        start.World = 1000;
        Assert.Null(Back(start));

        var timeUp = New(MessageKind.TimeUp);
        timeUp.Places = [2, 1, 0, 1];
        Assert.Equal(timeUp.Places, Back(timeUp)!.Places);
        timeUp.Places[2] = kMaxPlayers + 1;
        Assert.Null(Back(timeUp));
    }

    [Fact]
    public void WorldPiecesAndRejoinComeBack()
    {
        var piece = New(MessageKind.WorldData);
        (piece.CustomHash, piece.WorldSize, piece.WorldOffset) = (0x1234, 2500, 2048);
        piece.Chunk = Enumerable.Repeat((byte)7, 452).ToArray();
        var back = Back(piece)!;
        Assert.Equal((0x1234UL, 2500u, 2048u), (back.CustomHash, back.WorldSize, back.WorldOffset));
        Assert.Equal(piece.Chunk, back.Chunk);
        piece.Chunk = new byte[453];
        Assert.Null(Back(piece));
        (piece.WorldOffset, piece.WorldSize, piece.Chunk) = (0, kMaxWorldBytes + 1, new byte[10]);
        Assert.Null(Back(piece));
        (piece.WorldSize, piece.CustomHash) = (2500, 0);
        Assert.Null(Back(piece));

        var rejoin = New(MessageKind.Rejoin);
        (rejoin.Target, rejoin.RejoinSlot, rejoin.World, rejoin.Lives, rejoin.Minutes) = (21, 2, 203, 6, 10);
        (rejoin.Seconds, rejoin.FirstSpawn) = (123.5f, 0x10005);
        rejoin.Scores[0] = new ScoreWire { Played = true, Deaths = 1, Kills = 3, Name = "Ann" };
        rejoin.Scores[2] = new ScoreWire { Played = true, Left = true, Deaths = 4, Out = 1, Team = 2, Name = "Cid" };
        back = Back(rejoin)!;
        Assert.Equal((21, 2, 6, 123.5f, 0x10005u), (back.Target, back.RejoinSlot, back.Lives, back.Seconds, back.FirstSpawn));
        Assert.True(back.Scores[2].Left && back.Scores[2].Out == 1 && back.Scores[0].Kills == 3 && back.Scores[2].Name == "Cid" &&
            !back.Scores[1].Played);
        rejoin.RejoinSlot = kMaxPlayers;
        Assert.Null(Back(rejoin));

        var snapshot = New(MessageKind.Snapshot);
        snapshot.Target = 21;
        snapshot.Events.Add(new WorldEvent(EventKind.ObjectRetired, 7));
        back = Back(snapshot)!;
        Assert.True(back.Target == 21 && back.Events.Count == 1);
    }

    private static Message APose()
    {
        var m = New(MessageKind.Pose);
        m.Pose.Tick = 123456;
        (m.Pose.X, m.Pose.Y, m.Pose.Z) = (-12.5f, 3.25f, 40.0f);
        for (int i = 0; i < 12; ++i) m.Pose.World[i] = 0.5f * i - 2.0f;
        (m.Pose.Clip, m.Pose.ClipSeconds, m.Pose.Alpha, m.Pose.Flags, m.Pose.Lives, m.Pose.Aura) = (9, 0.75f, 77, kPoseShield, 6, 3);
        return m;
    }

    [Fact]
    public void MatchMessagesComeBack()
    {
        var pose = APose();
        var p = Back(pose)!.Pose;
        Assert.Equal((123456u, -12.5f, 3.25f, 40.0f), (p.Tick, p.X, p.Y, p.Z));
        Assert.Equal((9, 0.75f, 77, kPoseShield, 6, 3), (p.Clip, p.ClipSeconds, p.Alpha, p.Flags, p.Lives, p.Aura));
        Assert.Equal(pose.Pose.World, p.World);
        pose.Pose.Aura = kAuraLimit + 1;
        Assert.Null(Back(pose));
        pose = APose();
        pose.Pose.X = float.NaN;
        Assert.Null(Back(pose));
        Assert.Equal([MessageKind.Pose], Enum.GetValues<MessageKind>().Where(k => !IsReliable(k)));

        var sounds = New(MessageKind.Sounds);
        Assert.Null(Back(sounds));
        sounds.Sounds.AddRange([new SoundEvent(10, false, 1, 2, 3), new SoundEvent(68, true, -4, 0.5f, 7.25f)]);
        Assert.Equal(sounds.Sounds, Back(sounds)!.Sounds);
        sounds.Sounds[0] = new SoundEvent(kSoundChannels, false, 1, 2, 3);
        Assert.Null(Back(sounds));

        var lifts = New(MessageKind.Lifts);
        lifts.Lifts.AddRange([new LiftSync(12, 1), new LiftSync(40, 3)]);
        Assert.Equal(lifts.Lifts, Back(lifts)!.Lifts);
        lifts.Lifts[0] = new LiftSync(12, 2);
        Assert.Null(Back(lifts));

        var cloud = New(MessageKind.StopCloud);
        cloud.Target = 9;
        Assert.Equal(9, Back(cloud)!.Target);
        var die = New(MessageKind.Die);
        (die.Lives, die.Killer) = (4, 2);
        Assert.Equal((4, 2), (Back(die)!.Lives, Back(die)!.Killer));
        die.Killer = kNoKiller;
        Assert.Equal(kNoKiller, Back(die)!.Killer);
        die.Killer = 4;
        Assert.Null(Back(die));
        var lost = New(MessageKind.Lost);
        lost.Killer = 1;
        Assert.Equal(1, Back(lost)!.Killer);
        var pause = New(MessageKind.Pause);
        pause.Ready = true;
        Assert.True(Back(pause)!.Ready);

        var events = New(MessageKind.Events);
        Assert.Null(Back(events));
        events.Events.AddRange([
            new WorldEvent(EventKind.ObjectRetired, 42), new WorldEvent(EventKind.BlockChanged, 0, 10, 2, 30, 0x1234),
            new WorldEvent(EventKind.ObjectSpawned, (1 << 24) | 5, 201, 0, 0, 0, 1.5f, 2.0f, -3.0f),
        ]);
        Assert.Equal(events.Events, Back(events)!.Events);
        byte[] bytes = Encode(events);
        bytes[5] = 9; // the first event's kind
        Assert.Null(Decode(bytes));
    }

    [Fact]
    public void DamagedPacketsAreRefused()
    {
        byte[] bytes = Encode(APose());
        for (int n = 0; n < bytes.Length; ++n) Assert.Null(Decode(bytes.AsSpan(0, n)));
        Assert.Null(Decode([.. bytes, 0]));
        foreach (int at in new[] { 0, 2 })
        {
            var other = (byte[])bytes.Clone();
            ++other[at];
            Assert.Null(Decode(other));
        }
        // Anything at all: refused, or something that writes back to the same bytes.
        var random = new Random(1);
        var all = Enum.GetValues<MessageKind>();
        int accepted = 0;
        for (int i = 0; i < 200000; ++i)
        {
            var packet = new byte[4 + random.Next(120)];
            random.NextBytes(packet);
            if (random.Next(3) == 0)
                for (int k = 4; k < packet.Length; ++k) packet[k] = (byte)random.Next(4);
            (packet[0], packet[1], packet[2], packet[3]) = (0x47, 0x45, kProtocolVersion, (byte)all[random.Next(all.Length)]);
            if (Decode(packet) is not { } m) continue;
            ++accepted;
            Assert.Equal(packet, Encode(m));
        }
        Assert.True(accepted > 100);
    }

    [Fact]
    public void TheLobbyFollowsTheRules()
    {
        var host = new NetLobby();
        Assert.Equal((0, 1, 0, 2), (host.Add(1, "Ann"), host.Add(2, "Ben"), host.Add(1, "Ann"), host.Present()));
        Assert.Equal(1, host.State.Slots[1].Team);
        Assert.False(host.CanStart());
        host.SetReady(1, true);
        Assert.False(host.CanStart());
        host.SetReady(2, true);
        host.SetTeam(2, 0);
        Assert.True(host.CanStart() && host.State.Slots[1].Team == 0);
        host.MatchStarted();
        Assert.True(!host.CanStart() && host.State.Slots[0].Playing && !host.State.Slots[0].Ready);
        host.Back(1);
        host.SetReady(1, true);
        Assert.False(host.CanStart());
        host.Back(2);
        host.SetReady(2, true);
        Assert.True(host.CanStart() && !host.State.Slots[1].Playing);
        host.Add(3, "Cid");
        Assert.False(host.CanStart());
        host.Remove(3);
        Assert.True(host.CanStart() && host.Add(4, "Dee") == 2);
        host.Add(5, "Eve");
        Assert.Equal(-1, host.Add(6, "Fay"));
        host.ClearReady();
        Assert.False(host.CanStart());
    }

    [Fact]
    public void TheOriginalsRulesAndNotices()
    {
        Assert.Equal([7, 12, 21, 32, 33], Enumerable.Range(0, 300).Where(RemovedInMultiplayer));
        Assert.Equal([13, 19, 23, 24, 28, 46, 56, 200, 201, 202, 203], Enumerable.Range(0, 300).Where(IsReplicatedSpawn));
        Assert.Equal([13, 19, 24, 28, 46, 200, 201, 202, 203], Enumerable.Range(0, 300).Where(IsPersistentSpawn));
        Assert.True(LastSurvivor(1) && !LastSurvivor(2) && LastSurvivor(0));
        Assert.Equal("Ann has 3 lives left !", DieNotice("Ann", 3));
        Assert.Equal("Ann has only one more life left !", DieNotice("Ann", 1));
        Assert.Equal("Ann has no life left !", DieNotice("Ann", 0));
        Assert.Equal("Ben has left the game ...", LeftNotice("Ben"));
        Assert.Equal("Cid has been just knocked out ...", LostNotice("Cid"));
        Assert.Equal(("0:00", "0:01", "1:05"), (ClockText(-1), ClockText(0.2f), ClockText(65.0f)));
        Assert.Equal(HashBytes("ab"u8), HashBytes("b"u8, HashBytes("a"u8)));
    }

    private static MobileObjSpec Object(int type, float x) => new()
    {
        Type = (ObjectType)type, CurrentX = x, PosStartX = x, PosEndX = x, CurrentY = 1, PosStartY = 1, PosEndY = 1, Active = true,
    };

    private static List<MobileObjSpec> Loaded() => [Object(5, 1), Object(29, 2), Object(201, 3)];

    [Fact]
    public void OnesStepReachesTheOthersWorld()
    {
        var (worldA, worldB) = (new World(), new World());
        var (objectsA, objectsB) = (Loaded(), Loaded());
        var (a, b) = (new Replicator(), new Replicator());
        a.Begin(objectsA, 0);
        b.Begin(objectsB, 1);
        a.Snapshot(worldA, objectsA);
        // A's step: a pickup taken, a wall blown, a bomb laid in the taken one's slot, a shot fired.
        worldA.SetBlock(10, 2, 20, Block.Make(10));
        objectsA[0].CopyFrom(Object(200, 4));
        var shot = Object(23, 5);
        (shot.PosEndX, shot.FiredByBlupi) = (9.0f, true);
        objectsA.Add(shot);
        objectsA.Add(Object(23, 6)); // an enemy's
        var events = a.Diff(worldA, objectsA);
        Assert.Equal((1, 1, 2), (events.Count(e => e.Kind == EventKind.ObjectRetired),
            events.Count(e => e.Kind == EventKind.BlockChanged), events.Count(e => e.Kind == EventKind.ObjectSpawned)));
        var m = New(MessageKind.Events);
        m.Events = events;
        foreach (var e in Back(m)!.Events) b.Apply(e, worldB, objectsB);
        b.Snapshot(worldB, objectsB);
        Assert.True(!objectsB[0].Active || objectsB[0].Type != (ObjectType)5);
        Assert.Equal(10, worldB.GetBlock(10, 2, 20).Type);
        Assert.Contains(objectsB, o => o.Active && o.Type == (ObjectType)200 && o.CurrentX == 4.0f);
        Assert.Contains(objectsB, o => o.Active && o.Type == (ObjectType)23 && !o.FiredByBlupi && o.PosEndX == 9.0f);
        Assert.Empty(b.Diff(worldB, objectsB));
        // B's Blupi touches A's bomb: it goes, and A hears it.
        objectsB.Find(o => o.Type == (ObjectType)200)!.Active = false;
        var back = b.Diff(worldB, objectsB);
        Assert.Equal(EventKind.SpawnRetired, Assert.Single(back).Kind);
        a.Snapshot(worldA, objectsA);
        foreach (var e in back) a.Apply(e, worldA, objectsA);
        Assert.False(objectsA[0].Active);
        // A late retirement of the world's object whose slot now holds something else is refused.
        objectsA[0].CopyFrom(Object(39, 7));
        int refused = a.Refused;
        a.Apply(new WorldEvent(EventKind.ObjectRetired, 0), worldA, objectsA);
        Assert.True(objectsA[0].Active && a.Refused == refused + 1);
        a.Apply(new WorldEvent(EventKind.BlockChanged, 0, 500), worldA, objectsA);
        Assert.Equal(refused + 2, a.Refused);
    }

    [Fact]
    public void OneBackHasTheHostsWorld()
    {
        var (start, now, fresh) = (new World(), new World(), new World());
        var (objectsNow, objectsFresh) = (Loaded(), Loaded());
        var (host, back) = (new Replicator(), new Replicator());
        host.Begin(objectsNow, 0);
        host.Snapshot(now, objectsNow);
        now.SetBlock(3, 4, 5, Block.Make(12));
        objectsNow[1].CopyFrom(Object(200, 8)); // the pickup taken, his bomb laid in its place
        host.Diff(now, objectsNow);
        back.Begin(objectsFresh, 2, host.NextSpawnFor(2));
        foreach (var e in host.Rejoining(start, now, objectsNow)) back.Apply(e, fresh, objectsFresh);
        Assert.Equal(12, fresh.GetBlock(3, 4, 5).Type);
        Assert.Contains(objectsFresh, o => o.Active && o.Type == (ObjectType)200 && o.CurrentX == 8.0f);
        Assert.DoesNotContain(objectsFresh, o => o.Active && o.Type == (ObjectType)29);
        Assert.Equal(0, back.Refused);
        Assert.True(host.NextSpawnFor(0) > 1 && host.NextSpawnFor(2) >= 0x10000);
    }

    // ---- The transport ----

    /// <summary>Two links with a bad network between them, on a clock of their own.</summary>
    [Theory]
    [InlineData(0.0, 0.01, 0.0)]
    [InlineData(0.3, 0.05, 0.02)]
    [InlineData(0.5, 0.15, 0.1)]
    public void ReliableMessagesArriveOnceAndInOrder(double loss, double latency, double jitter)
    {
        var random = new Random(7);
        var (a, b) = (new ReliableLink(0), new ReliableLink(0));
        var onTheWay = new PriorityQueue<(ReliableLink To, byte[] Body), double>();
        var (atA, atB) = (new List<byte[]>(), new List<byte[]>());
        var (fromA, fromB) = (new List<byte[]>(), new List<byte[]>());
        int unreliable = 0;
        double now = 0;
        void Transmit(ReliableLink to, byte[] body)
        {
            Assert.True(body.Length <= ReliableLink.kMaxDatagram - 32);
            for (int copy = 0; copy < (random.Next(20) == 0 ? 2 : 1); ++copy)
                if (random.NextDouble() >= loss) onTheWay.Enqueue((to, body), now + latency + jitter * random.NextDouble());
        }
        byte[] Bytes(int length)
        {
            var bytes = new byte[length];
            random.NextBytes(bytes);
            bytes[0] = 1;
            return bytes;
        }
        for (int tick = 0; tick < 60 * 120 && (tick < 600 || !a.Idle || !b.Idle || atB.Count < fromA.Count); ++tick, now += 1.0 / 60.0)
        {
            if (tick < 600)
            {
                if (tick % 3 == 0) a.Send([2, 3], false);
                if (random.Next(4) == 0) { fromA.Add(Bytes(1 + random.Next(3000))); Assert.True(a.Send(fromA[^1], true)); }
                if (random.Next(9) == 0) { fromB.Add(Bytes(1 + random.Next(300))); Assert.True(b.Send(fromB[^1], true)); }
                if (tick == 100) for (int i = 0; i < 200; ++i) { fromA.Add(Bytes(1024)); a.Send(fromA[^1], true); }
            }
            while (onTheWay.TryPeek(out var next, out double due) && due <= now)
            {
                onTheWay.Dequeue();
                Assert.True(next.To.Receive(next.Body, now, m =>
                {
                    if (m[0] == 2) ++unreliable;
                    else (next.To == a ? atA : atB).Add(m);
                }));
            }
            a.Flush(now, body => Transmit(b, body));
            b.Flush(now, body => Transmit(a, body));
        }
        Assert.Equal(fromA, atB);
        Assert.Equal(fromB, atA);
        Assert.InRange(unreliable, (int)(200 * (1 - loss) * 0.7), 260);
        Assert.False(a.Send(new byte[ReliableLink.kMaxMessage + 1], true));
        Assert.False(b.Receive([1, 2, 3], now, _ => Assert.Fail("not a message")));
        for (int i = 0; i < 20000; ++i)
        {
            var noise = new byte[12 + random.Next(60)];
            random.NextBytes(noise);
            Array.Clear(noise, 0, 4);
            b.Receive(noise, now, _ => { });
        }
    }

    private static void Until(string what, Func<bool> done, params NetSession[] sessions)
    {
        var began = DateTime.UtcNow;
        while (!done())
        {
            foreach (var s in sessions) s.Update();
            Assert.True((DateTime.UtcNow - began).TotalSeconds < 10, what);
            Thread.Sleep(2);
        }
    }

    /// <summary>Joining waits for the host's answer: his updates run beside.</summary>
    private static bool JoinBeside(NetSession client, NetSession host)
    {
        bool joined = false;
        var joining = new Thread(() => joined = client.Join(0));
        joining.Start();
        while (joining.IsAlive)
        {
            host.Update();
            Thread.Sleep(2);
        }
        return joined;
    }

    [Fact]
    public void ThreePlayersFindEachOtherAndTalk()
    {
        ulong content = (ulong)Random.Shared.NextInt64();
        using NetSession host = new(), ben = new(), cid = new(), other = new();
        Assert.True(host.SignIn("Žofie") && ben.SignIn("Ben") && cid.SignIn("Cid") && other.SignIn("Other"));
        Assert.False(ben.SetSearchAddress("a b") || ben.SetSearchAddress("host:x") || ben.SetSearchAddress("host:70000"));
        Assert.True(host.Host(content, 205));
        host.Update();
        Assert.True(host.IsHost && host.HasLocalGamer);
        Assert.Equal((0, "Zofie"), Assert.Single(host.TakeJoined()));

        other.BeginFind(content + 1); // another version's worlds: not listed
        ben.BeginFind(content);
        Until("the search ends", () => !ben.Finding && !other.Finding, host, ben, other);
        Assert.Empty(other.Found);
        Assert.Equal(new NetSession.FoundSession("Zofie", 1, 205), Assert.Single(ben.Found));
        Assert.True(JoinBeside(ben, host), ben.LastError);
        cid.BeginFind(content);
        Until("the search ends", () => !cid.Finding, host, ben, cid);
        Assert.Equal(2, Assert.Single(cid.Found).Players);
        Assert.True(JoinBeside(cid, host), cid.LastError);

        var seen = new List<(byte, string)>();
        Until("Cid hears who is here", () => { seen.AddRange(cid.TakeJoined()); return seen.Count == 3; }, host, ben, cid);
        Assert.Equal([(0, "Zofie"), (1, "Ben"), (2, "Cid")], seen.Select(s => ((int)s.Item1, s.Item2)));
        Assert.Equal((1, 2, false), (ben.LocalId, cid.LocalId, cid.IsHost));

        // Ben's line reaches both others, his own machine not.
        var chat = New(MessageKind.Chat);
        chat.Text = "<Ben> Ahoj, žluťoučký kůň";
        Assert.True(ben.Send(chat));
        var (atHost, atCid) = (new List<NetSession.Received>(), new List<NetSession.Received>());
        Until("the line arrives", () =>
        {
            atHost.AddRange(host.TakeReceived());
            atCid.AddRange(cid.TakeReceived());
            return atHost.Count > 0 && atCid.Count > 0;
        }, host, ben, cid);
        Assert.Equal((1, chat.Text), (Assert.Single(atHost).Sender, atHost[0].Message.Text));
        Assert.Equal((1, chat.Text), (Assert.Single(atCid).Sender, atCid[0].Message.Text));
        Assert.Empty(ben.TakeReceived());

        // A world of 300 KB from the host, whole and in order.
        for (uint offset = 0; offset < 300 * 1024; offset += kWorldChunk)
        {
            var piece = New(MessageKind.WorldData);
            (piece.CustomHash, piece.WorldSize, piece.WorldOffset, piece.Chunk) = (1, 300 * 1024, offset, new byte[kWorldChunk]);
            Assert.True(host.Send(piece));
        }
        var pieces = new List<NetSession.Received>();
        Until("the world arrives", () => { pieces.AddRange(cid.TakeReceived()); return pieces.Count == 300; }, host, ben, cid);
        Assert.Equal(Enumerable.Range(0, 300).Select(i => (uint)i * kWorldChunk), pieces.Select(p => p.Message.WorldOffset));

        // Ben leaves; then the host, and Cid's game ends.
        ben.TakeReceived();
        ben.Leave();
        List<byte> left = [];
        Until("Ben is gone", () => { left.AddRange(cid.TakeLeft()); return left.Count > 0; }, host, cid);
        Assert.Equal([(byte)1], left);
        Assert.Equal([(byte)1], host.TakeLeft());
        host.Leave();
        string reason = "";
        Until("the game ends", () => cid.TakeEnded(out reason), cid);
        Assert.Equal("the host left", reason);
        Assert.False(host.Active);
    }

    [Fact]
    public void AFullGameIsNotListed()
    {
        ulong content = (ulong)Random.Shared.NextInt64();
        using var host = new NetSession();
        host.SignIn("Ann");
        Assert.True(host.Host(content, 201));
        var others = new List<NetSession>();
        for (int i = 0; i < kMaxPlayers; ++i)
        {
            var one = new NetSession();
            others.Add(one);
            one.SignIn("P" + i);
            one.BeginFind(content);
            Until("the search ends", () => !one.Finding, [host, .. others]);
            Assert.Equal(i < kMaxPlayers - 1 ? 1 : 0, one.Found.Count);
            Assert.Equal(i < kMaxPlayers - 1, one.Found.Count > 0 && JoinBeside(one, host));
        }
        foreach (var one in others) one.Dispose();
    }
}
