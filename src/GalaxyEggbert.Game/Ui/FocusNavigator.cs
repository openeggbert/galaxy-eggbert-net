using System;
using System.Collections.Generic;

namespace GalaxyEggbert.Game;

public sealed class FocusNavigator
{
    public struct Input
    {
        public bool Up = false, Down = false, Left = false, Right = false; // pressed this update
        public bool Confirm = false;                                       // A or Enter, pressed this update
        public bool Pointer = false;                                       // the mouse, a touch or a cursor moved

        public Input() { }
    }
    public struct Output
    {
        public bool Active = false;  // a target is chosen: the screen reads the mouse below
        public int Focused = -1;     // its index in the targets
        public float X = 0.0f, Y = 0.0f;
        public bool Pressed = false; // the left button, held for the update after a confirm

        public Output() { }
    }

    public Output Update(List<Rect> targets, Input input)
    {
        Output output = new();
        if (clickPhase_ == 1)
        {
            // The release of the click pressed last update, where it was pressed.
            clickPhase_ = 0;
            output.Active = true;
            output.Focused = focused_;
            output.X = clickX_;
            output.Y = clickY_;
            return output;
        }
        if (input.Pointer)
        {
            active_ = false;
            return output;
        }
        bool arrow = input.Up || input.Down || input.Left || input.Right;
        if (targets.Count == 0)
        {
            active_ = false;
            focused_ = -1;
            return output;
        }
        if (focused_ < 0 || focused_ >= targets.Count || targets.Count != count_)
            focused_ = hasLast_ ? Nearest(targets, CentreX(last_), CentreY(last_)) : 0; // the screen's first
        count_ = targets.Count;
        if (!active_)
        {
            if (!arrow && !input.Confirm) return output;
            active_ = true; // the first press shows where the choice is
        }
        else if (arrow)
        {
            int dx = (input.Right ? 1 : 0) - (input.Left ? 1 : 0);
            int dy = (input.Down ? 1 : 0) - (input.Up ? 1 : 0);
            focused_ = Neighbour(targets, focused_, dx, dy);
        }
        else if (input.Confirm)
        {
            clickPhase_ = 1;
            output.Pressed = true;
        }
        last_ = targets[focused_];
        hasLast_ = true;
        output.Active = true;
        output.Focused = focused_;
        output.X = CentreX(last_);
        output.Y = CentreY(last_);
        clickX_ = output.X;
        clickY_ = output.Y;
        return output;
    }

    public bool Active() { return active_ || clickPhase_ == 1; }
    public int Focused() { return active_ ? focused_ : -1; }
    // A screen left or opened: the next arrow starts from its first target.
    public void Reset()
    {
        active_ = false;
        focused_ = -1;
        hasLast_ = false;
        clickPhase_ = 0;
        count_ = 0;
    }

    /// <summary>As newly made.</summary>
    public void Restart()
    {
        Reset();
        last_ = new Rect(0.0f, 0.0f, 0.0f, 0.0f);
        clickX_ = clickY_ = 0.0f;
    }

    // In-process resume verification, including the pending synthetic click release.
    public string StateSignature() =>
        $"{(active_ ? 1 : 0)} {focused_} {(hasLast_ ? 1 : 0)} {count_} {clickPhase_} {StdText.G9(clickX_)} {StdText.G9(clickY_)} " +
        $"{StdText.G9(last_.X0)} {StdText.G9(last_.Y0)} {StdText.G9(last_.X1)} {StdText.G9(last_.Y1)}";

    // The target an arrow (dx, dy: -1, 0 or 1) leads to from @p from: of those whose centre lies
    // that way, the nearest of those in its row (or column: overlapping it across the arrow),
    // else the nearest, the gap across the arrow counting thrice; @p from itself when there is
    // none.
    public static int Neighbour(List<Rect> targets, int from, int dx, int dy)
    {
        if (from < 0 || from >= targets.Count || (dx == 0 && dy == 0)) return from;
        Rect a = targets[from];
        float ax = CentreX(a);
        float ay = CentreY(a);
        int best = from;
        float bestScore = float.MaxValue;
        for (int i = 0; i < targets.Count; ++i)
        {
            if (i == from) continue;
            float ddx = CentreX(targets[i]) - ax;
            float ddy = CentreY(targets[i]) - ay;
            float along = ddx * (float)dx + ddy * (float)dy;
            if (along <= 1.0f) continue;
            Rect b = targets[i];
            float gap = dx != 0 ? Std.Max(0.0f, Std.Max(a.Y0, b.Y0) - Std.Min(a.Y1, b.Y1))
                : Std.Max(0.0f, Std.Max(a.X0, b.X0) - Std.Min(a.X1, b.X1));
            float across = MathF.Abs(ddx * (float)dy - ddy * (float)dx);
            // A target in the same row (or column) always before one off it, however near.
            float score = along + (gap > 0.0f ? 100000.0f + gap * 3.0f : 0.0f) + across * 0.1f;
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }

    private static float CentreX(Rect r) { return (r.X0 + r.X1) * 0.5f; }
    private static float CentreY(Rect r) { return (r.Y0 + r.Y1) * 0.5f; }
    private static int Nearest(List<Rect> targets, float x, float y)
    {
        int best = 0;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < targets.Count; ++i)
        {
            float ddx = CentreX(targets[i]) - x, ddy = CentreY(targets[i]) - y;
            float distance = ddx * ddx + ddy * ddy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    private bool active_ = false;
    private int focused_ = -1;
    private Rect last_ = new(0.0f, 0.0f, 0.0f, 0.0f);
    private bool hasLast_ = false;
    private int count_ = 0;
    private int clickPhase_ = 0; // 1: pressed last update, released this one
    private float clickX_ = 0.0f, clickY_ = 0.0f;

}
