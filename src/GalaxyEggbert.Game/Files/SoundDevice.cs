using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework.Audio;

namespace GalaxyEggbert.Game;

/// <summary>The sound files on the audio device. Without a device (NoAudioHardwareException) the game is silent.</summary>
public sealed class SoundDevice : ISoundDevice, IDisposable
{
    private readonly SoundEffect?[] effects_ = new SoundEffect?[Sound.kNumChannels];
    private readonly SoundEffectInstance?[] instances_ = new SoundEffectInstance?[Sound.kNumChannels];
    private readonly List<SoundEffectInstance>?[] overlapping_ = new List<SoundEffectInstance>?[Sound.kNumChannels];

    public int LoadedCount { get; private set; }

    public void LoadContent(string folder = "Content/sounds")
    {
        try
        {
            for (int i = 0; i < effects_.Length; ++i)
            {
                string path = $"{folder}/sound{i:000}.wav";
                if (!File.Exists(path)) continue;
                using var file = File.OpenRead(path);
                effects_[i] = SoundEffect.FromStream(file);
                ++LoadedCount;
            }
        }
        catch (NoAudioHardwareException error)
        {
            Console.WriteLine("GalaxyEggbert: no sound: " + error.Message);
        }
    }

    public double? Seconds(int channel) => effects_[channel]?.Duration.TotalSeconds;

    public bool IsPlaying(int channel) => instances_[channel]?.State == SoundState.Playing;

    public void Play(int channel, bool loop, float volume, float pitch)
    {
        if (effects_[channel] is not { } effect) return;
        // A channel is a loop from its first play on or never, as in the original.
        if (instances_[channel] is { } instance) instance.Stop();
        else
        {
            instance = instances_[channel] = effect.CreateInstance();
            instance.IsLooped = loop;
        }
        instance.Volume = volume;
        instance.Pitch = pitch;
        instance.Play();
    }

    public void PlayOverlapping(int channel, int limit, float volume, float pitch)
    {
        if (effects_[channel] is not { } effect) return;
        var plays = overlapping_[channel] ??= [];
        for (int i = plays.Count - 1; i >= 0; --i)
            if (plays[i].State != SoundState.Playing) Remove(plays, i);
        if (plays.Count >= limit) Remove(plays, 0);
        var play = effect.CreateInstance();
        play.Volume = volume;
        play.Pitch = pitch;
        play.Play();
        plays.Add(play);
    }

    private static void Remove(List<SoundEffectInstance> plays, int at)
    {
        plays[at].Dispose(); // stops it
        plays.RemoveAt(at);
    }

    public void Stop(int channel)
    {
        instances_[channel]?.Stop();
        if (overlapping_[channel] is not { } plays) return;
        while (plays.Count != 0) Remove(plays, plays.Count - 1);
    }

    public void Dispose()
    {
        for (int i = 0; i < effects_.Length; ++i)
        {
            Stop(i);
            instances_[i]?.Dispose();
            effects_[i]?.Dispose();
            (instances_[i], effects_[i]) = (null, null);
        }
    }

    public static string OutcomeName(SoundOutcome outcome) => outcome switch
    {
        SoundOutcome.Played => "played",
        SoundOutcome.OutOfReach => "out of reach",
        SoundOutcome.Busy => "channel still playing",
        SoundOutcome.Replay => "muted: replay",
        SoundOutcome.Hidden => "muted: hidden Blupi",
        SoundOutcome.Disabled => "muted: sounds off",
        SoundOutcome.Missing => "missing channel/WAV",
        _ => "",
    };
}
