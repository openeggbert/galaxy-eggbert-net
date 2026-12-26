using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static GalaxyEggbert.Net.NetProtocol;

namespace GalaxyEggbert.Net;

/// <summary>The network game's session: a game of up to four players over UDP, found by a broadcast on the local
/// network or at an address given. The original has CNA's SystemLink here (XNA's NetworkSession, which FNA
/// does not have); this is the port's own transport with the same behaviour, so the two versions do not see
/// each other's games. The host relays: every client has one ReliableLink, to him. A game answers only a
/// search of its own protocol version and content.
/// A datagram: "GEN1", its kind, then by kind (little endian): Search a nonce, the version, the content,
/// filled up to kAskSize; Offer that nonce, the session's number, the game's port, the world, the players,
/// the host's name; Join the version, the content, a nonce, the cookie, the name, filled up; Cookie the nonce
/// and the cookie to come back with (so that nobody joins from an address that is not his); Welcome the nonce,
/// the connection's key, the player's id; Refused the nonce and why; Data the key and the link's body; Bye the
/// key.</summary>
public sealed class NetSession : IDisposable
{
    public readonly record struct FoundSession(string Host, int Players, int World);
    public readonly record struct Received(byte Sender, Message Message);

    /// <summary>The ports: a search is answered on the first, the host's game is on the second (or one the system
    /// picks when it is taken); both answer a search, so forwarding the second is enough. Not CNA's 61190 and
    /// 61191: the original may run beside.</summary>
    public const int kSearchPort = 61192;
    public const int kHostPort = 61193;

    private const uint kMagic = 0x314E4547; // "GEN1"
    private const byte kSearch = 1, kOffer = 2, kJoin = 3, kCookie = 4, kWelcome = 5, kRefused = 6, kData = 7, kBye = 8;
    // The reliable or unreliable messages within Data: a game's message (its sender's id before it when the
    // host sends it), a player who came (id, name), one who left (id).
    private const byte kGame = 0, kGamerJoined = 1, kGamerLeft = 2;
    private const int kAskSize = 256; // a question is no smaller than its answer: nobody is flooded by us
    private const byte kHostId = 0;
    private const double kSearchSeconds = 0.5, kAskAgainSeconds = 0.15;
    private const double kJoinSeconds = 4.0, kJoinAgainSeconds = 0.25;
    private const double kLostSeconds = 12.0; // a connection from which nothing comes any more
    private const int kDatagramsAtOnce = 4096; // taken in one Update()

    private sealed class Connection
    {
        public required IPEndPoint Address;
        public required ulong Key;
        public required ulong Nonce;
        public required byte Id;
        public required string Name;
        public required ReliableLink Link;
    }

    private readonly record struct Offer(FoundSession Session, IPEndPoint Address, ulong Number);

    private static readonly Stopwatch clock_ = Stopwatch.StartNew();
    private static double Now => clock_.Elapsed.TotalSeconds;

    private string name_ = "";
    private bool signedIn_ = false;

    // The search.
    private Socket? searching_;
    private double searchBegan_, askedAt_;
    private ulong searchNonce_, content_;
    private List<Offer> offers_ = [];
    private List<Offer> foundOffers_ = [];
    private List<FoundSession> found_ = [];
    private int lastFoundCount_ = 0;
    private Task<IPAddress[]>? extraAddress_;
    private int extraPort_ = 0;

    // The session.
    private Socket? socket_, answering_;
    private bool host_ = false;
    private int world_ = 0;
    private ulong number_ = 0;
    private byte[] secret_ = [];
    private byte localId_ = 0;
    private bool localGamer_ = false;
    private int nextId_ = 1;
    private readonly List<Connection> connections_ = []; // the host: every client; a client: the host
    private readonly Dictionary<byte, string> names_ = [];
    private double lossRate_ = 0.0, latency_ = 0.0;
    private readonly Queue<(double Due, byte[] Bytes, IPEndPoint To)> delayed_ = new();

    private List<Received> received_ = [];
    private List<(byte, string)> joined_ = [];
    private List<byte> left_ = [];
    private bool ended_ = false;
    private string endReason_ = "";

    /// <summary>Rejected packets (another game's, damaged): counted, never applied.</summary>
    public int Rejected { get; private set; }
    public string LastError { get; private set; } = "";

    public bool Active => socket_ != null;
    public bool IsHost => socket_ != null && host_;
    public byte LocalId => localId_;
    /// <summary>The host's gamer id (0 with no session).</summary>
    public byte HostId => kHostId;
    /// <summary>Whether our gamer is in the session yet (he joins at the Update after Host or Join).</summary>
    public bool HasLocalGamer => socket_ != null && localGamer_;
    public string LocalName => name_;
    public bool Finding => searching_ != null;
    public IReadOnlyList<FoundSession> Found => found_;

    /// <summary>Signed in as <paramref name="name"/>, in ASCII as the original's local profile (letters without their
    /// marks). There are no accounts: always true once named.</summary>
    public bool SignIn(string name)
    {
        name_ = AsciiText(name, kMaxName);
        if (name_.Length == 0) name_ = "Player";
        return signedIn_ = true;
    }

    // ---- The search ----

    /// <summary>Looks for sessions: a search in the background, its results when it is done.</summary>
    public void BeginFind(ulong contentHash)
    {
        if (searching_ != null || !signedIn_) return;
        content_ = contentHash;
        searchNonce_ = RandomNumber();
        offers_ = [];
        try
        {
            searching_ = NewSocket(0, false);
        }
        catch (SocketException failure)
        {
            LastError = Game.Localization.TrFormat("no search: {0}", failure.Message);
            Log(LastError);
            return;
        }
        searchBegan_ = Now;
        Ask();
    }

    private void Ask()
    {
        askedAt_ = Now;
        var w = new PacketWriter(kSearch);
        w.U64(searchNonce_);
        w.U8(kProtocolVersion);
        w.U64(content_);
        w.FillTo(kAskSize);
        foreach (var address in BroadcastAddresses()) Transmit(searching_!, w.Bytes, new IPEndPoint(address, kSearchPort));
        if (extraAddress_ is not { IsCompletedSuccessfully: true }) return;
        foreach (var address in extraAddress_.Result)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork) continue;
            if (extraPort_ != 0) Transmit(searching_!, w.Bytes, new IPEndPoint(address, extraPort_));
            else
            {
                Transmit(searching_!, w.Bytes, new IPEndPoint(address, kSearchPort));
                Transmit(searching_!, w.Bytes, new IPEndPoint(address, kHostPort));
            }
            break;
        }
    }

    private static List<IPAddress> BroadcastAddresses()
    {
        // The limited broadcast goes out of one interface only; each one's own reaches the others.
        var addresses = new List<IPAddress> { IPAddress.Broadcast, IPAddress.Loopback, new([127, 255, 255, 255]) };
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.OperationalStatus is not (OperationalStatus.Up or OperationalStatus.Unknown)) continue;
                foreach (var own in card.GetIPProperties().UnicastAddresses)
                {
                    if (own.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(own.Address)) continue;
                    byte[] address = own.Address.GetAddressBytes(), mask = own.IPv4Mask.GetAddressBytes();
                    for (int i = 0; i < 4; ++i) address[i] |= (byte)~mask[i];
                    var broadcast = new IPAddress(address);
                    if (!addresses.Contains(broadcast)) addresses.Add(broadcast);
                }
            }
        }
        catch (Exception failure) when (failure is NetworkInformationException or PlatformNotSupportedException)
        {
        }
        return addresses;
    }

    private void UpdateFind()
    {
        if (searching_ == null) return;
        Drain(searching_, (bytes, from) =>
        {
            var r = new PacketReader(bytes);
            if (r.Kind != kOffer || r.U64() != searchNonce_) return;
            ulong number = r.U64();
            int port = r.U16(), world = r.U16(), players = r.U8();
            string host = r.Text();
            if (!r.Good || port == 0 || world is < 1 or > 999 || players is < 1 or > kMaxPlayers || host.Length == 0) return;
            if (offers_.Exists(o => o.Number == number) || offers_.Count >= 64) return; // seen over another interface
            offers_.Add(new Offer(new FoundSession(host, players, world), new IPEndPoint(from.Address, port), number));
        });
        double now = Now;
        if (now - searchBegan_ < kSearchSeconds)
        {
            if (now - askedAt_ >= kAskAgainSeconds) Ask();
            return;
        }
        AbandonFind();
        foundOffers_ = offers_;
        found_ = offers_.ConvertAll(o => o.Session);
        if (found_.Count == lastFoundCount_) return;
        lastFoundCount_ = found_.Count;
        Log($"{found_.Count} games on the network.");
    }

    private void AbandonFind()
    {
        searching_?.Dispose();
        searching_ = null;
    }

    /// <summary>A host searched at <paramref name="address"/> too (a name or an IPv4 address, ":port" optional),
    /// beyond the local network's broadcast: over the internet or a virtual network. Empty: the local network
    /// only. False when the address is not one (LastError says why).</summary>
    public bool SetSearchAddress(string address)
    {
        string name = address;
        int port = 0;
        if (address.IndexOf(':') is >= 0 and var colon)
        {
            name = address[..colon];
            if (!int.TryParse(address.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
                port is < 1 or > 65535)
            {
                LastError = "not a port";
                return false;
            }
        }
        if (address.Length != 0 && Uri.CheckHostName(name) is not (UriHostNameType.Dns or UriHostNameType.IPv4))
        {
            LastError = "not a host name or an IPv4 address";
            return false;
        }
        extraPort_ = port;
        extraAddress_ = address.Length == 0 ? null
            : IPAddress.TryParse(name, out var numeric) ? Task.FromResult<IPAddress[]>([numeric])
            : Dns.GetHostAddressesAsync(name, AddressFamily.InterNetwork);
        // A name that is not found is no error of the game's: the search finds nothing there.
        extraAddress_?.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        Log("games searched " + (address.Length == 0 ? "on the local network only" : "at " + address + " too") + ".");
        return true;
    }

    // ---- The session ----

    public bool Host(ulong contentHash, int world)
    {
        Leave();
        AbandonFind();
        try
        {
            try
            {
                // On a fixed port beside the search's, so that a router can forward it to the host; another
                // program on it: a port of the system's.
                socket_ = NewSocket(kHostPort, false);
            }
            catch (SocketException failure)
            {
                Log($"port {kHostPort} busy ({failure.Message}); another one.");
                socket_ = NewSocket(0, false);
            }
        }
        catch (SocketException failure)
        {
            LastError = Game.Localization.TrFormat("the game could not be created: {0}", failure.Message);
            Log(LastError);
            return false;
        }
        try
        {
            answering_ = NewSocket(kSearchPort, true); // shared: two hosts on one machine are both found
        }
        catch (SocketException failure)
        {
            Log($"port {kSearchPort} busy ({failure.Message}); the game is found only at its address.");
        }
        host_ = true;
        content_ = contentHash;
        world_ = world;
        number_ = RandomNumber();
        secret_ = RandomNumberGenerator.GetBytes(32);
        localId_ = kHostId;
        nextId_ = 1;
        Opened();
        return true;
    }

    /// <summary>Joins the game at <paramref name="foundIndex"/> in Found; waits for the host's answer.</summary>
    public bool Join(int foundIndex)
    {
        if (foundIndex < 0 || foundIndex >= foundOffers_.Count) return false;
        var to = foundOffers_[foundIndex].Address;
        Leave();
        AbandonFind();
        ulong nonce = RandomNumber(), cookie = 0;
        string failure = "the host does not answer";
        Socket? socket = null;
        try
        {
            socket = NewSocket(0, false);
            double began = Now, askedAt = double.NegativeInfinity;
            bool over = false;
            while (!over && Now - began < kJoinSeconds)
            {
                if (Now - askedAt >= kJoinAgainSeconds)
                {
                    askedAt = Now;
                    var w = new PacketWriter(kJoin);
                    w.U8(kProtocolVersion);
                    w.U64(content_);
                    w.U64(nonce);
                    w.U64(cookie);
                    w.Text(name_);
                    w.FillTo(kAskSize);
                    Transmit(socket, w.Bytes, to);
                }
                Drain(socket, (bytes, from) =>
                {
                    var r = new PacketReader(bytes);
                    if (over || !from.Equals(to) || r.Kind is not (kCookie or kWelcome or kRefused) || r.U64() != nonce) return;
                    ulong value = r.Kind == kRefused ? 0 : r.U64();
                    if (r.Kind == kCookie && r.Good && cookie != value)
                    {
                        cookie = value;
                        askedAt = double.NegativeInfinity;
                    }
                    else if (r.Kind == kRefused)
                    {
                        string why = r.Text();
                        if (!r.Good) return;
                        failure = why;
                        over = true;
                    }
                    else if (r.Kind == kWelcome)
                    {
                        byte id = r.U8();
                        if (!r.Good || id == kHostId) return;
                        localId_ = id;
                        connections_.Add(new Connection
                        {
                            Address = to, Key = value, Nonce = nonce, Id = kHostId, Name = "", Link = new ReliableLink(Now),
                        });
                        over = true;
                    }
                });
                Flushed(Now); // a simulated latency's
                if (!over) Thread.Sleep(2);
            }
        }
        catch (SocketException error)
        {
            failure = error.Message;
        }
        if (connections_.Count == 0)
        {
            socket?.Dispose();
            delayed_.Clear();
            LastError = Game.Localization.TrFormat("could not join: {0}", failure);
            Log(LastError);
            return false;
        }
        socket_ = socket;
        host_ = false;
        Opened();
        return true;
    }

    private void Opened()
    {
        ended_ = false;
        localGamer_ = false;
        // A bad network for the tests (tools/net_players.sh NET_LOSS, NET_LATENCY): what this machine
        // sends is lost or late. (The original's loss is of the unreliable packets alone; here of every
        // datagram, so that the sending again is tried too.)
        double Setting(string variable, double most, out bool set)
        {
            string? text = Environment.GetEnvironmentVariable(variable);
            set = !string.IsNullOrEmpty(text);
            return set && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? Math.Clamp(v, 0.0, most) : 0.0;
        }
        lossRate_ = Setting("GALAXY_NET_LOSS", 1.0, out bool loss);
        latency_ = Setting("GALAXY_NET_LATENCY", 2000.0, out bool late) / 1000.0;
        if (loss || late)
            Log($"a simulated network: loss {StdText.General(lossRate_, 6)}, latency {StdText.General(latency_ * 1000.0, 6)} ms.");
    }

    public void Leave()
    {
        if (socket_ == null) return;
        // What was sent last (the last death's PK_LOST, a chat line) has a moment to arrive before the
        // session closes: 150 ms at most (and a simulated latency there and back).
        double until = Now + 0.15 + 2.0 * latency_;
        while (connections_.Exists(c => !c.Link.Idle) && Now < until)
        {
            Service();
            Thread.Sleep(2);
        }
        lossRate_ = latency_ = 0.0;
        while (delayed_.TryDequeue(out var late)) SendNow(socket_, late.Bytes, late.To);
        foreach (var c in connections_)
            for (int i = 0; i < 3; ++i) SayBye(c);
        socket_.Dispose();
        answering_?.Dispose();
        socket_ = answering_ = null;
        connections_.Clear();
        names_.Clear();
        localGamer_ = false;
        host_ = false;
        found_ = []; // the list was of before; the next search makes it again
        foundOffers_ = [];
        received_ = [];
        joined_ = [];
        left_ = [];
        ended_ = false;
    }

    public void Dispose()
    {
        Leave();
        AbandonFind();
    }

    /// <summary>Once a frame: services the connection and collects what arrived and who came or went.</summary>
    public void Update()
    {
        UpdateFind();
        if (socket_ == null || ended_) return;
        if (!localGamer_)
        {
            localGamer_ = true;
            if (host_) Came(localId_, name_);
        }
        Service();
    }

    /// <summary>To every other player. False when it could not go (no session, our gamer not in it yet, too large).</summary>
    public bool Send(Message message)
    {
        if (!HasLocalGamer || ended_) return false;
        byte[] bytes = Encode(message);
        bool reliable = IsReliable(message.Kind);
        byte[] whole = host_ ? [kGame, localId_, .. bytes] : [kGame, .. bytes];
        bool sent = true;
        foreach (var c in connections_) sent &= c.Link.Send(whole, reliable);
        double now = Now;
        foreach (var c in connections_) c.Link.Flush(now, body => SendData(c, body));
        return sent;
    }

    public List<Received> TakeReceived() => Std.Exchange(ref received_, []);
    /// <summary>Gamers who joined (id, name) and left since the last call; whether the session ended.</summary>
    public List<(byte Id, string Name)> TakeJoined() => Std.Exchange(ref joined_, []);
    public List<byte> TakeLeft() => Std.Exchange(ref left_, []);
    public bool TakeEnded(out string reason)
    {
        reason = endReason_;
        return Std.Exchange(ref ended_, false);
    }

    // ---- Within ----

    private void Came(byte id, string name)
    {
        names_[id] = name;
        joined_.Add((id, name));
    }

    private void Ended(string reason)
    {
        ended_ = true;
        endReason_ = reason;
    }

    private void Service()
    {
        Drain(socket_!, (bytes, from) => Handle(bytes, from, socket_!));
        if (answering_ != null)
            Drain(answering_, (bytes, from) =>
            {
                if (new PacketReader(bytes).Kind == kSearch) AnswerSearch(bytes, from, answering_);
            });
        double now = Now;
        for (int i = connections_.Count - 1; i >= 0; --i)
        {
            var c = connections_[i];
            if (now - c.Link.HeardAt > kLostSeconds)
            {
                Lost(c, Game.Localization.TrMark("the connection was lost"));
                continue;
            }
            c.Link.Flush(now, body => SendData(c, body));
        }
        Flushed(now);
    }

    private void Lost(Connection c, string reason)
    {
        connections_.Remove(c);
        if (!host_)
        {
            Ended(reason);
            return;
        }
        names_.Remove(c.Id);
        left_.Add(c.Id);
        foreach (var other in connections_) other.Link.Send([kGamerLeft, c.Id], true);
    }

    private void Handle(byte[] bytes, IPEndPoint from, Socket on)
    {
        var r = new PacketReader(bytes);
        switch (r.Kind)
        {
            case kSearch: AnswerSearch(bytes, from, on); return;
            case kJoin: AnswerJoin(bytes, from); return;
            case kData:
            case kBye:
            {
                ulong key = r.U64();
                var c = connections_.Find(c => c.Key == key && c.Address.Equals(from));
                if (!r.Good || c == null) return;
                if (r.Kind == kBye) Lost(c, Game.Localization.TrMark("the host left"));
                else if (!c.Link.Receive(bytes.AsSpan(PacketWriter.kStart + 8), Now, message => Deliver(c, message))) ++Rejected;
                return;
            }
        }
    }

    private void Deliver(Connection c, byte[] message)
    {
        if (message[0] == kGame)
        {
            // A client's message goes to the other clients as it is (the sender's id before it).
            int at = host_ ? 1 : 2;
            if (message.Length <= at) return;
            byte sender = host_ ? c.Id : message[1];
            var decoded = Decode(message.AsSpan(at));
            if (decoded == null)
            {
                ++Rejected;
                return;
            }
            if (sender == localId_) return;
            received_.Add(new Received(sender, decoded));
            if (!host_) return;
            byte[] relayed = [kGame, c.Id, .. message.AsSpan(1)];
            foreach (var other in connections_)
                if (other != c) other.Link.Send(relayed, IsReliable(decoded.Kind));
        }
        else if (!host_ && message[0] == kGamerJoined && message.Length > 2)
            Came(message[1], AsciiText(Encoding.ASCII.GetString(message, 2, message.Length - 2), kMaxName));
        else if (!host_ && message[0] == kGamerLeft && message.Length == 2)
        {
            if (names_.Remove(message[1])) left_.Add(message[1]);
        }
        else ++Rejected;
    }

    private void AnswerSearch(byte[] bytes, IPEndPoint from, Socket on)
    {
        var r = new PacketReader(bytes);
        ulong nonce = r.U64();
        // Listed while there is a place, during a match too: one who dropped from it may come back (Q-022;
        // the host does not take any other).
        if (!host_ || bytes.Length < kAskSize || r.U8() != kProtocolVersion || r.U64() != content_ || !r.Good ||
            connections_.Count + 1 >= kMaxPlayers)
            return;
        var w = new PacketWriter(kOffer);
        w.U64(nonce);
        w.U64(number_);
        w.U16(((IPEndPoint)socket_!.LocalEndPoint!).Port);
        w.U16(world_);
        w.U8(connections_.Count + 1);
        w.Text(name_);
        Transmit(on, w.Bytes, from);
    }

    private void AnswerJoin(byte[] bytes, IPEndPoint from)
    {
        var r = new PacketReader(bytes);
        byte version = r.U8();
        ulong content = r.U64(), nonce = r.U64(), cookie = r.U64();
        string name = AsciiText(r.Text(), kMaxName);
        if (!host_ || bytes.Length < kAskSize || !r.Good) return;
        var known = connections_.Find(c => c.Nonce == nonce && c.Address.Equals(from));
        if (known == null)
        {
            ulong expected = CookieFor(from, nonce);
            string? why = version != kProtocolVersion || content != content_ ? "another version"
                : connections_.Count + 1 >= kMaxPlayers ? "the game is full"
                : null;
            if (why != null || cookie != expected)
            {
                var answer = new PacketWriter(why != null ? kRefused : kCookie);
                answer.U64(nonce);
                if (why != null) answer.Text(why);
                else answer.U64(expected);
                Transmit(socket_!, answer.Bytes, from);
                return;
            }
            // An id not in use, and not of one who left a moment ago.
            do
            {
                if (++nextId_ > 255) nextId_ = 2;
            } while (names_.ContainsKey((byte)(nextId_ - 1)));
            known = new Connection
            {
                Address = from, Key = RandomNumber(), Nonce = nonce, Id = (byte)(nextId_ - 1),
                Name = name.Length != 0 ? name : "Player", Link = new ReliableLink(Now),
            };
            // He hears who is here, himself last; the others hear of him.
            foreach (var (id, who) in names_.OrderBy(n => n.Key)) known.Link.Send(GamerCame(id, who), true);
            connections_.Add(known);
            foreach (var c in connections_) c.Link.Send(GamerCame(known.Id, known.Name), true);
            Came(known.Id, known.Name);
        }
        var w = new PacketWriter(kWelcome);
        w.U64(nonce);
        w.U64(known.Key);
        w.U8(known.Id);
        Transmit(socket_!, w.Bytes, from);
    }

    private static byte[] GamerCame(byte id, string name) => [kGamerJoined, id, .. Encoding.ASCII.GetBytes(name)];

    private ulong CookieFor(IPEndPoint address, ulong nonce)
    {
        byte[] text = Encoding.ASCII.GetBytes($"{address} {nonce}");
        return BinaryPrimitives.ReadUInt64LittleEndian(HMACSHA256.HashData(secret_, text));
    }

    private static ulong RandomNumber() => BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(8));

    private static void Log(string text) => Console.WriteLine("GalaxyEggbertCNA: multiplayer: " + text);

    // ---- The sockets ----

    private static Socket NewSocket(int port, bool shared)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.EnableBroadcast = true;
            if (shared) socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            else socket.ReceiveBufferSize = 1 << 20;
            // Windows answers "unreachable" to a datagram by failing the socket's next receive: not wanted.
            if (OperatingSystem.IsWindows()) socket.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null);
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
            socket.Blocking = false;
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private readonly byte[] buffer_ = new byte[2048];

    private void Drain(Socket socket, Action<byte[], IPEndPoint> handle)
    {
        try
        {
            for (int i = 0; i < kDatagramsAtOnce && socket.Available > 0; ++i)
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                int length;
                try
                {
                    length = socket.ReceiveFrom(buffer_, ref from);
                }
                catch (SocketException failure) when (failure.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize)
                {
                    continue; // one who is gone; a datagram larger than any of ours
                }
                handle(buffer_[..length], (IPEndPoint)from);
                if (socket != socket_ && socket != answering_ && socket != searching_ && socket_ != null) return;
            }
        }
        catch (SocketException failure) when (failure.SocketErrorCode == SocketError.WouldBlock)
        {
        }
        catch (SocketException failure)
        {
            LastError = failure.Message;
        }
    }

    private void SendData(Connection c, byte[] body)
    {
        var w = new PacketWriter(kData);
        w.U64(c.Key);
        w.Raw(body);
        Transmit(socket_!, w.Bytes, c.Address);
    }

    private void SayBye(Connection c)
    {
        var w = new PacketWriter(kBye);
        w.U64(c.Key);
        SendNow(socket_!, w.Bytes, c.Address);
    }

    private void Transmit(Socket socket, byte[] bytes, IPEndPoint to)
    {
        if (lossRate_ > 0.0 && Random.Shared.NextDouble() < lossRate_) return;
        if (latency_ > 0.0 && socket == socket_) delayed_.Enqueue((Now + latency_, bytes, to));
        else SendNow(socket, bytes, to);
    }

    private void Flushed(double now)
    {
        while (socket_ != null && delayed_.TryPeek(out var first) && first.Due <= now)
        {
            delayed_.Dequeue();
            SendNow(socket_, first.Bytes, first.To);
        }
    }

    private static void SendNow(Socket socket, byte[] bytes, IPEndPoint to)
    {
        try
        {
            socket.SendTo(bytes, to);
        }
        catch (SocketException)
        {
            // No way there now (a cable out, an interface without broadcasts): as if lost on its way.
        }
    }
}

/// <summary>A datagram being written.</summary>
internal sealed class PacketWriter
{
    public const int kStart = 5;
    private readonly List<byte> bytes_ = new(256);

    public PacketWriter(byte kind)
    {
        bytes_.AddRange("GEN1"u8.ToArray());
        bytes_.Add(kind);
    }
    public byte[] Bytes => bytes_.ToArray();
    public void U8(int v) => bytes_.Add((byte)v);
    public void U16(int v) { U8(v); U8(v >> 8); }
    public void U64(ulong v) { for (int i = 0; i < 8; ++i) U8((byte)(v >> (8 * i))); }
    public void Raw(byte[] v) => bytes_.AddRange(v);
    public void Text(string v)
    {
        byte[] ascii = Encoding.ASCII.GetBytes(v);
        U8(ascii.Length);
        Raw(ascii);
    }
    public void FillTo(int size)
    {
        while (bytes_.Count < size) bytes_.Add(0);
    }
}

/// <summary>A datagram being read: past its end everything is 0 and it is no longer Good. Kind 0: not one of ours.</summary>
internal ref struct PacketReader
{
    private readonly ReadOnlySpan<byte> bytes_;
    private int at_ = PacketWriter.kStart;

    public PacketReader(ReadOnlySpan<byte> bytes)
    {
        bytes_ = bytes;
        Good = bytes.Length >= PacketWriter.kStart && bytes[..4].SequenceEqual("GEN1"u8);
        Kind = Good ? bytes[4] : (byte)0;
    }
    public byte Kind { get; }
    public bool Good { get; private set; }

    private ReadOnlySpan<byte> Take(int n)
    {
        if (!Good || bytes_.Length - at_ < n)
        {
            Good = false;
            return new byte[n];
        }
        at_ += n;
        return bytes_.Slice(at_ - n, n);
    }
    public byte U8() => Take(1)[0];
    public int U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
    public string Text()
    {
        int length = U8();
        return NetProtocol.CleanText(Encoding.ASCII.GetString(Take(length)), 63);
    }
}
