using System;

namespace GalaxyEggbert.Game;

/// <summary>F2 of the cheat "step": one tick for a press, ten a second when held.</summary>
public sealed class StepGate
{
    public const int kRepeatAfterTicks = 30;
    public const int kRepeatEveryTicks = 6;
    public int HeldTicks { get; private set; }

    public bool Update(bool keyDown)
    {
        if (!keyDown)
        {
            HeldTicks = 0;
            return false;
        }
        if (++HeldTicks > kRepeatAfterTicks + kRepeatEveryTicks) HeldTicks -= kRepeatEveryTicks;
        return HeldTicks is 1 or kRepeatAfterTicks + 1;
    }

    public void Reset() => HeldTicks = 0;

    /// <summary>Where the cheat "practice" returns to after a death: five seconds back, further when it has just been there.</summary>
    public static ulong? PracticeTarget(ulong deathTick, ulong? lastLanding, ulong span = 300)
    {
        ulong Before(ulong tick) => tick > span ? tick - span : 0;
        ulong target = Before(deathTick);
        if (lastLanding is not { } last || target > last) return target;
        return last == 0 ? null : Before(last);
    }
}

/// <summary>The cheat "replay": the last ten seconds again from the log.</summary>
public sealed class InstantReplay
{
    public const ulong kTicks = 600;
    private bool visible_;
    private int run_;
    private uint repeat_;

    public ResumeLog Original { get; private set; } = new();
    public bool Active { get; private set; }
    public bool Visible => Active && visible_;
    public ulong Start { get; private set; }
    public ulong End { get; private set; }
    public ulong Position { get; private set; }
    public bool Done => Position >= End;

    /// <summary>The log up to where the replay begins.</summary>
    public ResumeLog Begin(ResumeLog log, ulong ticks = kTicks)
    {
        Clear();
        Original = log.Clone();
        End = log.TickCount();
        Start = End > ticks ? End - ticks : 0;
        Active = true;
        var trimmed = log.Clone();
        trimmed.DropLastTicks(End - Start);
        Position = Start;
        (run_, repeat_) = Cursor(Original, Start);
        return trimmed;
    }

    public void BeginVisible() => visible_ = true;
    public void EndVisible() => visible_ = false;

    public ResumeInput? Next()
    {
        if (Position >= End || run_ >= Original.Runs.Count) return null;
        var run = Original.Runs[run_];
        if (++repeat_ == run.Count)
        {
            repeat_ = 0;
            ++run_;
        }
        ++Position;
        return run.Input;
    }

    public static (int Run, uint Repeat) Cursor(ResumeLog log, ulong tick)
    {
        for (int i = 0; i < log.Runs.Count; ++i)
        {
            if (tick < log.Runs[i].Count) return (i, (uint)tick);
            tick -= log.Runs[i].Count;
        }
        return (log.Runs.Count, 0);
    }

    public void Clear()
    {
        Original = new ResumeLog();
        Start = End = Position = 0;
        run_ = 0;
        repeat_ = 0;
        Active = visible_ = false;
    }
}

/// <summary>True in the tick a key goes down; one held from before does not count.</summary>
public sealed class PressLatch
{
    private bool held_ = true;

    public bool Update(bool down)
    {
        bool pressed = down && !held_;
        held_ = down;
        return pressed;
    }

    public void Hold() => held_ = true;
}
