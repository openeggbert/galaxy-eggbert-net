using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GalaxyEggbert.Game;

public sealed class DebugOverlayInfo
{
    public int Ticks, Mission, Region, Lives, Animation, Icon, Keys, Touches;
    public Float3 Position, Velocity;
    public float YawDegrees, Speed = 1;
    public string Mode = "";
    public bool Gamepad, Accelerometer;

    public List<string> Lines()
    {
        static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
        static int Cell(float v) => (int)MathF.Floor(v + 0.5f);
        int seconds = Ticks / 20;
        float yaw = Std.Fmod(YawDegrees, 360.0f);
        if (yaw < 0) yaw += 360.0f;
        return
        [
            "DEBUG",
            F($"time: {seconds / 60:00}:{seconds % 60:00} ({Ticks} ticks)"),
            F($"mission: {Mission}  region: {Region}"),
            F($"lives: {Lives}"),
            F($"pos: {Position.X:0.00} {Position.Y:0.00} {Position.Z:0.00}"),
            F($"cell: {Cell(Position.X)} {Cell(Position.Y)} {Cell(Position.Z)}"),
            F($"vel: {Velocity.X:0.00} {Velocity.Y:0.00} {Velocity.Z:0.00} blocks/s"),
            F($"yaw: {yaw:0.0} deg"),
            "mode: " + (Mode.Length == 0 ? "-" : Mode),
            F($"anim: {Animation}  icon: {Icon}"),
            F($"speed: {Speed:0.0}x"),
            F($"keys: {Keys}  touches: {Touches}"),
            $"gamepad: {(Gamepad ? "on" : "off")}  accel: {(Accelerometer ? "on" : "off")}",
        ];
    }
}

/// <summary>Where Blupi was in the last ten seconds.</summary>
public sealed class PositionTrail
{
    public const int kTicks = 600;
    private readonly Queue<Float3> points_ = [];
    public IReadOnlyCollection<Float3> Points => points_;

    public void Sample(float x, float y, float z)
    {
        points_.Enqueue(new Float3(x, y, z));
        if (points_.Count > kTicks) points_.Dequeue();
    }

    public void Clear() => points_.Clear();
}

public record struct PerfSample(float FrameMs, float UpdateMs, float DrawMs, int Ticks);

public sealed class PerfStats
{
    public int Frames;
    public float AverageMs, WorstMs, SlowestPercentMs, UpdateAverageMs, UpdateWorstMs, DrawAverageMs, DrawWorstMs;
    /// <summary>The frames with no tick, one, and two or more.</summary>
    public readonly int[] Ticks = new int[3];

    public static PerfStats Of(ReadOnlySpan<PerfSample> samples)
    {
        var stats = new PerfStats();
        if (samples.Length == 0) return stats;
        var frames = new float[samples.Length];
        double frameSum = 0.0, updateSum = 0.0, drawSum = 0.0;
        for (int i = 0; i < samples.Length; ++i)
        {
            var sample = samples[i];
            frames[i] = sample.FrameMs;
            frameSum += sample.FrameMs;
            updateSum += sample.UpdateMs;
            drawSum += sample.DrawMs;
            stats.WorstMs = Std.Max(stats.WorstMs, sample.FrameMs);
            stats.UpdateWorstMs = Std.Max(stats.UpdateWorstMs, sample.UpdateMs);
            stats.DrawWorstMs = Std.Max(stats.DrawWorstMs, sample.DrawMs);
            ++stats.Ticks[Std.Clamp(sample.Ticks, 0, 2)];
        }
        int slowest = Math.Max(1, (samples.Length + 99) / 100);
        Array.Sort(frames);
        double slowSum = 0.0;
        for (int i = 0; i < slowest; ++i) slowSum += frames[frames.Length - 1 - i];
        double n = samples.Length;
        stats.Frames = samples.Length;
        stats.AverageMs = (float)(frameSum / n);
        stats.SlowestPercentMs = (float)(slowSum / slowest);
        stats.UpdateAverageMs = (float)(updateSum / n);
        stats.DrawAverageMs = (float)(drawSum / n);
        return stats;
    }
}

/// <summary>The last frames' times.</summary>
public sealed class PerfHistory
{
    public const int kCapacity = 1024;
    public const float kWindowMs = 4000.0f;
    private readonly PerfSample[] ring_ = new PerfSample[kCapacity];
    private int next_;

    public int Count { get; private set; }
    public void Clear() => Count = next_ = 0;

    public void Push(PerfSample sample)
    {
        ring_[next_] = sample;
        next_ = (next_ + 1) % kCapacity;
        if (Count < kCapacity) ++Count;
    }

    public PerfSample this[int i] => ring_[(next_ + kCapacity - Count + i) % kCapacity];

    /// <summary>How many of the last ones four seconds are.</summary>
    public int WindowCount()
    {
        float covered = 0.0f;
        int n = 0;
        while (n < Count && covered < kWindowMs) covered += this[Count - 1 - n++].FrameMs;
        return n;
    }

    public PerfStats Stats()
    {
        int n = WindowCount();
        return PerfStats.Of(Enumerable.Range(Count - n, n).Select(i => this[i]).ToArray());
    }

    public static float GraphScaleMs(float worstMs)
    {
        foreach (float scale in (float[])[1000.0f / 30.0f, 50.0f, 100.0f, 250.0f])
            if (worstMs <= scale) return scale;
        return 500.0f;
    }
}
