using System;
using System.Collections.Generic;
using System.Diagnostics;
using GalaxyEggbert.Def;

namespace GalaxyEggbert.Game;

/// <summary>What plays the channels' files: the audio device, or nothing (tests, the server side).</summary>
public interface ISoundDevice
{
    /// <summary>The channel's length in seconds, null when it has no file.</summary>
    double? Seconds(int channel);
    /// <summary>Whether the channel's one instance is playing.</summary>
    bool IsPlaying(int channel);
    /// <summary>(Re)starts the channel's one instance.</summary>
    void Play(int channel, bool loop, float volume, float pitch);
    /// <summary>One more play over those that still sound, at most `limit` at once.</summary>
    void PlayOverlapping(int channel, int limit, float volume, float pitch);
    void Stop(int channel);
}

public enum SoundOutcome { Played, OutOfReach, Busy, Replay, Hidden, Disabled, Missing }

public readonly record struct SoundRequest(int Channel, bool Positional, float X, float Y, float Z, float Distance,
                                           SoundOutcome Outcome);

/// <summary>The last requests, oldest first (the development overlay shows them).</summary>
public sealed class SoundHistory
{
    public const int Capacity = 10;
    private readonly SoundRequest[] entries_ = new SoundRequest[Capacity];
    private int next_;

    public int Size { get; private set; }

    public void Push(SoundRequest request)
    {
        entries_[next_] = request;
        next_ = (next_ + 1) % Capacity;
        if (Size < Capacity) ++Size;
    }

    public SoundRequest At(int oldestFirst) => entries_[(next_ + Capacity - Size + oldestFirst) % Capacity];
}

/// <summary>Mobile Eggbert's 93 sound channels: their volumes and pitches, which plays restart, which sounds a
/// hidden Blupi does not make and how far the world's sounds are heard. The device is separate.</summary>
public sealed class Sound
{
    public const int kNumChannels = 93;
    // As the original: heard on the screen and one screen beyond each side (Sound::GetVolume), here within
    // 15 cells of Blupi along X and Z and 11.25 up or down (BD-0076).
    public const float kAudibleAcross = 15.0f;
    public const float kAudibleUpDown = 11.25f;
    private const int kMaxOverlapping = 10;

    // Sound.cpp's table: volume and pitch (XNA's octaves) of each channel.
    private static readonly float[] kVolumePitch =
    [
        1.0f, 0.0f,  0.5f, 1.0f,  0.5f, 1.0f,  1.0f, 0.2f,  1.0f, 0.2f,
        1.0f, 0.1f,  1.0f, 0.3f,  1.0f, 0.2f,  1.0f, 0.3f,  1.0f, 0.5f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.1f,  1.0f, 0.2f,  1.0f, 0.2f,
        1.0f, 0.0f,  1.0f, 0.0f,  1.0f, 0.0f,  1.0f, 0.0f,  1.0f, 0.2f,
        1.0f, 0.2f,  1.0f, 0.2f,  0.7f, 0.2f,  1.0f, 0.1f,  1.0f, 0.1f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.4f,  1.0f, 0.0f,  1.0f, 0.0f,
        1.0f, 0.0f,  1.0f, 0.0f,  1.0f, 0.2f,  1.0f, 0.2f,  0.7f, 0.4f,
        1.0f, 0.2f,  1.0f, 0.4f,  1.0f, 0.2f,  0.5f, 1.0f,  0.5f, 1.0f,
        1.0f, 0.4f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  0.6f, 0.4f,  0.8f, 0.1f,
        0.6f, 0.5f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.0f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.0f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.0f,  1.0f, 0.0f,  1.0f, 0.2f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  0.6f, 0.4f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,
        1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,  1.0f, 0.2f,
    ];

    /// <summary>A sound of this player's Blupi for the other players: decblock.cpp's PK_PLAYSOUND and
    /// PK_STOPSOUND.</summary>
    public readonly record struct MadeSound(SoundChannel Channel, bool Stop, float X, float Y, float Z);

    private readonly ISoundDevice? device_;
    private readonly long[] notedUntil_ = new long[kNumChannels];
    private bool enabled_ = true;
    private bool blupiHidden_;
    private bool replayMuted_;
    private float listenerX_, listenerY_, listenerZ_;
    private List<MadeSound>? outbox_;

    public Sound(ISoundDevice? device = null) => device_ = device;

    public SoundHistory History { get; } = new();

    /// <summary>Every request with its outcome, as it is made (tests).</summary>
    public Action<SoundRequest>? Requested { get; set; }

    /// <summary>Setup's effects volume, 0 to 1, multiplying every channel's own.</summary>
    public float EffectsVolume { get; private set; } = 1.0f;

    public void SetEffectsVolume(float volume) => EffectsVolume = volume < 0.0f ? 0.0f : volume > 1.0f ? 1.0f : volume;

    public bool IsEnabled => enabled_;

    public void SetEnabled(bool enabled)
    {
        enabled_ = enabled;
        if (!enabled) StopAll();
    }

    /// <summary>While Blupi is hidden Decor::PlaySound plays none of his own sounds (BD-0075).</summary>
    public void SetBlupiHidden(bool hidden) => blupiHidden_ = hidden;

    /// <summary>Where the sounds are heard from: Blupi, set every frame of play.</summary>
    public void SetListener(float x, float y, float z) => (listenerX_, listenerY_, listenerZ_) = (x, y, z);

    public void SetReplayMuted(bool muted)
    {
        replayMuted_ = muted;
        if (muted) StopAll();
    }

    /// <summary>While set, each sound of the world's step is noted for the other players.</summary>
    public void SetOutbox(List<MadeSound>? outbox) => outbox_ = outbox;

    public static bool Audible(float dx, float dy, float dz) =>
        (dx < 0.0f ? -dx : dx) < kAudibleAcross && (dz < 0.0f ? -dz : dz) < kAudibleAcross &&
        (dy < 0.0f ? -dy : dy) < kAudibleUpDown;

    public static bool MutedWhileHidden(SoundChannel channel) =>
        (int)channel is (>= 1 and <= 7) or (>= 20 and <= 25) or 27 or 32 or (>= 34 and <= 40) or (>= 46 and <= 49) or 64
            or 65 or (>= 78 and <= 91);

    /// <summary>The original's conflict policy: a channel already playing is not restarted, except channel 10,
    /// whose plays overlap. A channel without a file is silent.</summary>
    public void Play(SoundChannel channel, bool loop = false)
    {
        Note(channel, loop, listenerX_, listenerY_, listenerZ_);
        PlayChannel(channel, loop, true);
    }

    /// <summary>A sound of the world made at (x, y, z), played only within the original's reach.</summary>
    public void PlayAt(SoundChannel channel, float x, float y, float z, bool loop = false)
    {
        Note(channel, loop, x, y, z);
        if (!Audible(x - listenerX_, y - listenerY_, z - listenerZ_))
        {
            Record(channel, SoundOutcome.OutOfReach, true, x, y, z);
            return;
        }
        PlayChannel(channel, loop, true, true, x, y, z);
    }

    /// <summary>Another player's sound, never noted again.</summary>
    public void PlayRemote(SoundChannel channel, float x, float y, float z)
    {
        var outbox = outbox_;
        outbox_ = null;
        if (Audible(x - listenerX_, y - listenerY_, z - listenerZ_)) PlayChannel(channel, false, false, true, x, y, z);
        else Record(channel, SoundOutcome.OutOfReach, true, x, y, z);
        outbox_ = outbox;
    }

    /// <summary>Past the hidden-Blupi filter: what the original plays with m_sound->PlayImage.</summary>
    public void PlayDirect(SoundChannel channel, bool loop = false) => PlayChannel(channel, loop, false);

    public void PlayJump() => Play(SoundChannel.SoundChannel1);

    public void PlayLand(ushort groundIcon) => Play(FootstepChannelFor(groundIcon));

    public void Stop(SoundChannel channel)
    {
        int idx = (int)channel;
        if (idx is < 0 or >= kNumChannels) return;
        if (outbox_ is not null && Stopwatch.GetTimestamp() < notedUntil_[idx])
        {
            notedUntil_[idx] = 0;
            outbox_.Add(new MadeSound(channel, true, listenerX_, listenerY_, listenerZ_));
        }
        device_?.Stop(idx);
    }

    public void StopAll()
    {
        for (int i = 0; i < kNumChannels; ++i)
            device_?.Stop(i);
    }

    private void Note(SoundChannel channel, bool loop, float x, float y, float z)
    {
        if (outbox_ is null || loop) return;
        if (blupiHidden_ && MutedWhileHidden(channel)) return;
        int idx = (int)channel;
        if (idx is < 0 or >= kNumChannels || device_?.Seconds(idx) is not { } length) return;
        long now = Stopwatch.GetTimestamp();
        if (channel != SoundChannel.SoundChannel10 && now < notedUntil_[idx]) return;
        double seconds = length / Math.Pow(2.0, Pitch(idx));
        notedUntil_[idx] = now + (long)(seconds * Stopwatch.Frequency);
        outbox_.Add(new MadeSound(channel, false, x, y, z));
    }

    private void Record(SoundChannel channel, SoundOutcome outcome, bool positional, float x, float y, float z)
    {
        if (!positional) (x, y, z) = (listenerX_, listenerY_, listenerZ_);
        float dx = x - listenerX_, dy = y - listenerY_, dz = z - listenerZ_;
        var request = new SoundRequest((int)channel, positional, x, y, z, MathF.Sqrt(dx * dx + dy * dy + dz * dz), outcome);
        History.Push(request);
        Requested?.Invoke(request);
    }

    private void PlayChannel(SoundChannel channel, bool loop, bool decorSound, bool positional = false, float x = 0,
                             float y = 0, float z = 0)
    {
        int idx = (int)channel;
        var outcome = replayMuted_ ? SoundOutcome.Replay
            : decorSound && blupiHidden_ && MutedWhileHidden(channel) ? SoundOutcome.Hidden
            : !enabled_ ? SoundOutcome.Disabled
            : idx is < 0 or >= kNumChannels || device_?.Seconds(idx) is null ? SoundOutcome.Missing
            : SoundOutcome.Played;
        if (outcome == SoundOutcome.Played)
        {
            float volume = kVolumePitch[idx * 2] * EffectsVolume;
            if (channel == SoundChannel.SoundChannel10 && !loop)
                device_!.PlayOverlapping(idx, kMaxOverlapping, volume, Pitch(idx));
            else if (!loop && device_!.IsPlaying(idx))
                outcome = SoundOutcome.Busy;
            else
                device_!.Play(idx, loop, volume, Pitch(idx));
        }
        Record(channel, outcome, positional, x, y, z);
    }

    private static float Pitch(int channel) => Std.Max(0.0f, kVolumePitch[channel * 2 + 1]);

    // The same remap of channel 4, the tap of a ceiling met rising (Decor.cpp:2961): each
    // material's second sound (79, 81, ... 91), channel 4 outside every range.
    public static SoundChannel CeilingChannelFor(ushort icon)
    {
        // SoundEnviron pairs each material's channel 3 sound with the next as its channel 4.
        var step = FootstepChannelFor(icon);
        if (step == SoundChannel.SoundChannel3)
        {
            return SoundChannel.SoundChannel4;
        }
        return (SoundChannel)((int)(step) + 1);
    }

    // Decor::SoundEnviron()'s real landing/footstep terrain remap
    // (mobile-eggbert-reference/07-sounds.md channels 78-91): 7 tile-
    // icon ranges, each with its own .wav: 78 (32-34,41-47,139-143), 80
    // (1-28,78-90,250-260,311-316,324-329), 82 (284-303,338), 84
    // (341-363), 86 (215-234), 88 (246-249), 90 (107-109). Falls back
    // to the generic channel 3 for every icon outside all 7 ranges.
    public static SoundChannel FootstepChannelFor(ushort icon)
    {

        if (icon == 32 || icon == 33 || icon == 34 ||
            (icon >= 41 && icon <= 47) || (icon >= 139 && icon <= 143))
        {
            return SoundChannel.SoundChannel78;
        }
        if ((icon >= 1 && icon <= 28) || (icon >= 78 && icon <= 90) ||
            (icon >= 250 && icon <= 260) || (icon >= 311 && icon <= 316) ||
            (icon >= 324 && icon <= 329))
        {
            return SoundChannel.SoundChannel80;
        }
        if ((icon >= 284 && icon <= 303) || icon == 338)
        {
            return SoundChannel.SoundChannel82;
        }
        if (icon >= 341 && icon <= 363)
        {
            return SoundChannel.SoundChannel84;
        }
        if (icon >= 215 && icon <= 234)
        {
            return SoundChannel.SoundChannel86;
        }
        if (icon >= 246 && icon <= 249)
        {
            return SoundChannel.SoundChannel88;
        }
        if (icon >= 107 && icon <= 109)
        {
            return SoundChannel.SoundChannel90;
        }
        return SoundChannel.SoundChannel3;
    }
}
