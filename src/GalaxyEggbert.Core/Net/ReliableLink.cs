using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace GalaxyEggbert.Net;

/// <summary>One end of a connection over datagrams, no sockets here (the port's own: the original has CNA's).
/// Reliable messages arrive once and in their order, however large (cut into fragments, acknowledged, sent
/// again when lost); unreliable ones may be lost. Times are seconds of one clock.
/// A datagram's body: the next fragment awaited (u32), which of the 64 after it have come (u64), then chunks:
/// a kind (unreliable, a reliable message's last fragment, one before it), a reliable one's number (u32), the
/// length (u16), the bytes.</summary>
public sealed class ReliableLink
{
    public const int kMaxDatagram = 1200;     // whole on any network
    public const int kMaxMessage = 64 * 1024; // a message, at most
    private const int kHeader = 12, kChunkHeader = 7;
    private const int kFragment = kMaxDatagram - 32 - kHeader - kChunkHeader; // 32: the session's own envelope
    private const int kWindow = 192;          // fragments sent and not acknowledged, at most
    private const int kDatagramsAtOnce = 64;  // in one Flush()
    private const double kKeepAlive = 0.4;

    private const byte kUnreliable = 0, kLast = 1, kMore = 2;

    private sealed class Fragment
    {
        public byte Kind;
        public uint Number;
        public byte[] Bytes = [];
        public double SentAt;
        public int Sends;
        public bool Acknowledged;
        public bool Hurry; // later ones have arrived: lost, not late
    }

    // Outgoing.
    private readonly LinkedList<Fragment> outgoing_ = new(); // from the first not acknowledged on
    private readonly Queue<byte[]> unreliable_ = new();
    private uint nextNumber_ = 0;
    private double lastSent_ = double.NegativeInfinity;
    private double roundTrip_ = 0.1, variation_ = 0.05;
    private bool measured_ = false;

    // Incoming.
    private readonly Dictionary<uint, Fragment> early_ = [];
    private readonly List<byte> assembling_ = [];
    private uint awaited_ = 0;
    private bool acknowledge_ = false;

    /// <summary>Whether everything reliable has been acknowledged.</summary>
    public bool Idle => outgoing_.Count == 0 && unreliable_.Count == 0;
    /// <summary>When something valid last came.</summary>
    public double HeardAt { get; private set; }

    public ReliableLink(double now) => HeardAt = now;

    /// <summary>Queued; Flush() sends it. False for an empty message or one too large.</summary>
    public bool Send(ReadOnlySpan<byte> message, bool reliable)
    {
        if (message.Length == 0 || message.Length > (reliable ? kMaxMessage : kFragment)) return false;
        if (!reliable)
        {
            unreliable_.Enqueue(message.ToArray());
            return true;
        }
        for (int at = 0; at < message.Length; at += kFragment)
        {
            int length = Std.Min(kFragment, message.Length - at);
            outgoing_.AddLast(new Fragment
            {
                Kind = at + length == message.Length ? kLast : kMore,
                Number = nextNumber_++,
                Bytes = message.Slice(at, length).ToArray(),
            });
        }
        return true;
    }

    /// <summary>What is due goes out, each datagram's body handed to <paramref name="transmit"/>.</summary>
    public void Flush(double now, Action<byte[]> transmit)
    {
        var body = new List<byte>(kMaxDatagram);
        int datagrams = 0;
        void Begin()
        {
            body.Clear();
            Span<byte> header = stackalloc byte[kHeader];
            BinaryPrimitives.WriteUInt32LittleEndian(header, awaited_);
            ulong come = 0;
            for (int i = 0; i < 64; ++i)
                if (early_.ContainsKey(awaited_ + 1 + (uint)i)) come |= 1UL << i;
            BinaryPrimitives.WriteUInt64LittleEndian(header[4..], come);
            body.AddRange(header.ToArray());
        }
        void End()
        {
            transmit(body.ToArray());
            ++datagrams;
            lastSent_ = now;
            acknowledge_ = false;
            Begin();
        }
        void Chunk(byte kind, uint number, byte[] bytes)
        {
            if (body.Count + kChunkHeader + bytes.Length > kMaxDatagram - 32) End();
            Span<byte> header = stackalloc byte[kChunkHeader];
            header[0] = kind;
            BinaryPrimitives.WriteUInt32LittleEndian(header[1..], number);
            BinaryPrimitives.WriteUInt16LittleEndian(header[5..], (ushort)bytes.Length);
            body.AddRange(header.ToArray());
            body.AddRange(bytes);
        }

        Begin();
        while (unreliable_.TryDequeue(out var message)) Chunk(kUnreliable, 0, message);
        int inWindow = 0;
        foreach (var fragment in outgoing_)
        {
            if (++inWindow > kWindow || datagrams >= kDatagramsAtOnce) break;
            if (fragment.Acknowledged) continue;
            if (fragment.Sends > 0)
            {
                // Lost, as far as can be told: long past a round trip (longer each time), or overtaken.
                double wait = Math.Clamp(roundTrip_ + 4.0 * variation_, 0.03, 1.0) * (1 << Std.Min(fragment.Sends - 1, 3));
                bool hurry = fragment.Hurry && now - fragment.SentAt >= roundTrip_;
                if (!hurry && now - fragment.SentAt < Math.Min(wait, 1.5)) continue;
            }
            fragment.Hurry = false;
            fragment.SentAt = now;
            ++fragment.Sends;
            Chunk(fragment.Kind, fragment.Number, fragment.Bytes);
        }
        if (body.Count > kHeader || acknowledge_ || now - lastSent_ >= kKeepAlive) End();
    }

    /// <summary>A datagram's body that came; the messages whole by it go to <paramref name="deliver"/>. False when it
    /// is not one of ours (nothing of it is used but the chunks before the damage).</summary>
    public bool Receive(ReadOnlySpan<byte> body, double now, Action<byte[]> deliver)
    {
        if (body.Length < kHeader) return false;
        uint next = BinaryPrimitives.ReadUInt32LittleEndian(body);
        ulong come = BinaryPrimitives.ReadUInt64LittleEndian(body[4..]);
        if (next > nextNumber_) return false; // acknowledges what was never sent
        HeardAt = now;
        Acknowledged(next, come, now);
        body = body[kHeader..];
        while (body.Length > 0)
        {
            if (body.Length < kChunkHeader) return false;
            byte kind = body[0];
            uint number = BinaryPrimitives.ReadUInt32LittleEndian(body[1..]);
            int length = BinaryPrimitives.ReadUInt16LittleEndian(body[5..]);
            if (kind > kMore || length == 0 || length > body.Length - kChunkHeader) return false;
            byte[] bytes = body.Slice(kChunkHeader, length).ToArray();
            body = body[(kChunkHeader + length)..];
            if (kind == kUnreliable)
            {
                deliver(bytes);
                continue;
            }
            acknowledge_ = true;
            if (number < awaited_ || number - awaited_ > kWindow) continue; // come before, or past any window
            early_.TryAdd(number, new Fragment { Kind = kind, Number = number, Bytes = bytes });
            while (early_.Remove(awaited_, out var fragment))
            {
                ++awaited_;
                if (assembling_.Count + fragment.Bytes.Length > kMaxMessage) return false;
                assembling_.AddRange(fragment.Bytes);
                if (fragment.Kind != kLast) continue;
                byte[] message = assembling_.ToArray();
                assembling_.Clear();
                deliver(message);
            }
        }
        return true;
    }

    private void Acknowledged(uint next, ulong come, double now)
    {
        uint highest = next;
        for (int i = 0; i < 64; ++i)
            if ((come >> i & 1) != 0) highest = next + 1 + (uint)i;
        for (var node = outgoing_.First; node != null && node.Value.Number <= highest; node = node.Next)
        {
            var fragment = node.Value;
            bool arrived = fragment.Number < next ||
                (fragment.Number > next && fragment.Number - next <= 64 && (come >> (int)(fragment.Number - next - 1) & 1) != 0);
            if (!arrived)
            {
                if (highest - fragment.Number >= 3) fragment.Hurry = true;
                continue;
            }
            if (fragment.Acknowledged) continue;
            fragment.Acknowledged = true;
            if (fragment.Sends == 1) Measure(now - fragment.SentAt);
        }
        while (outgoing_.First is { Value.Acknowledged: true }) outgoing_.RemoveFirst();
    }

    private void Measure(double sample)
    {
        if (!measured_)
        {
            measured_ = true;
            roundTrip_ = sample;
            variation_ = sample / 2.0;
            return;
        }
        variation_ += (Math.Abs(sample - roundTrip_) - variation_) / 4.0;
        roundTrip_ += (sample - roundTrip_) / 8.0;
    }
}
