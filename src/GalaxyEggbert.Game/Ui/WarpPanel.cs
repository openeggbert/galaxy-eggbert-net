using System;
using System.Collections.Generic;

namespace GalaxyEggbert.Game;

/// <summary>A line of the warp cheat's list: a world and its places.</summary>
public sealed record WarpRow(string Label, List<int> Missions);

/// <summary>The warp cheat's list of the places of the game.</summary>
public sealed class WarpPanel
{
    public record struct Button(Rect Rect, int Mission, string Label);
    public record struct Caption(string Text, float X, float Y, float Size);
    public struct Input
    {
        public bool Up, Down, Left, Right, Confirm, Cancel, PointerDown;
        public float X, Y;
    }
    public record struct Output(int Chosen, bool Closed);

    public static bool IsWarpMission(int mission, bool galaxy)
    {
        if (mission is 1 or 199) return true;
        if (mission == 999) return !galaxy;
        return mission / 10 is >= 1 and <= 14 && mission % 10 <= 8;
    }

    public static string WarpPlaceName(int mission) => mission switch
    {
        1 => "Main hub",
        199 => "Bonus world",
        _ => "",
    };

    public static List<WarpRow> BuildWarpRows(Func<int, bool> exists, bool galaxy)
    {
        List<WarpRow> rows = [];
        void Add(string label, IEnumerable<int> missions)
        {
            var there = missions.Where(mission => IsWarpMission(mission, galaxy) && exists(mission)).ToList();
            if (there.Count != 0) rows.Add(new WarpRow(label, there));
        }
        Add("", [1, 199, 999]);
        for (int world = 1; world <= 14; ++world) Add($"World {world}", Enumerable.Range(world * 10, 9));
        return rows;
    }

    private List<WarpRow> rows_ = [];
    private string cancelLabel_ = "Cancel";
    private readonly List<Button> buttons_ = [];
    private readonly List<Caption> captions_ = [];
    private FocusNavigator focus_ = new();
    private bool open_, hasLast_, pointerWas_ = true;
    private uint keysWas_ = ~0u;
    private int pressed_ = -1;
    private float lastX_, lastY_;

    public bool IsOpen() => open_;
    public List<WarpRow> Rows() => rows_;
    public List<Button> Buttons() => buttons_;
    public List<Caption> Captions() => captions_;
    public int Pressed() => pressed_;
    public int Focused() => focus_.Focused();

    public void Open(List<WarpRow> rows, string cancelLabel = "Cancel")
    {
        rows_ = rows;
        cancelLabel_ = cancelLabel;
        buttons_.Clear();
        captions_.Clear();
        focus_ = new FocusNavigator();
        keysWas_ = ~0u;
        pointerWas_ = true;
        pressed_ = -1;
        hasLast_ = false;
        lastX_ = lastY_ = 0.0f;
        open_ = true;
    }

    public void Close()
    {
        open_ = false;
        pressed_ = -1;
        focus_.Reset();
    }

    /// <summary>The buttons and captions for a viewport: the 640 x 480 of the menus, the worlds in two columns.</summary>
    public void Layout(int w, int h)
    {
        buttons_.Clear();
        captions_.Clear();
        float s = h / 480.0f;
        float cx = w * 0.5f;
        Rect At(float x0, float y0, float x1, float y1) => new(cx + (x0 - 320.0f) * s, y0 * s, cx + (x1 - 320.0f) * s, y1 * s);
        int first = 0;
        if (rows_.Count != 0 && rows_[0].Label.Length == 0)
        {
            first = 1;
            float x = 20.0f;
            foreach (int mission in rows_[0].Missions)
            {
                string name = WarpPlaceName(mission);
                float width = name.Length == 0 ? 64.0f : 176.0f;
                buttons_.Add(new Button(At(x, 84.0f, x + width, 118.0f), mission, Std.ToString(mission) + (name.Length == 0 ? "" : "  " + name)));
                x += width + 10.0f;
            }
        }
        int worlds = rows_.Count - first;
        int perColumn = Math.Max(1, (worlds + 1) / 2);
        float top = first != 0 ? 126.0f : 84.0f;
        float rowHeight = Std.Min(52.0f, (418.0f - top) / perColumn);
        for (int i = 0; i < worlds; ++i)
        {
            var row = rows_[first + i];
            float x0 = i < perColumn ? 16.0f : 324.0f;
            float y0 = top + i % perColumn * rowHeight;
            var caption = At(x0, y0, x0, y0);
            captions_.Add(new Caption(row.Label, caption.X0, caption.Y0, 0.34f));
            for (int m = 0; m < row.Missions.Count; ++m)
            {
                float bx = x0 + m * (300.0f / 9.0f);
                buttons_.Add(new Button(At(bx, y0 + 13.0f, bx + 31.0f, y0 + rowHeight - 3.0f), row.Missions[m], Std.ToString(row.Missions[m])));
            }
        }
        buttons_.Add(new Button(At(260.0f, 426.0f, 380.0f, 460.0f), -1, cancelLabel_));
    }

    private int ButtonAt(float x, float y) => buttons_.FindIndex(button => InRect(x, y, button.Rect));

    private Output Finish(int at)
    {
        int mission = buttons_[at].Mission;
        Close();
        return new Output(mission >= 0 ? mission : -1, mission < 0);
    }

    public Output Update(in Input input, int w, int h)
    {
        var nothing = new Output(-1, false);
        if (!open_) return nothing;
        Layout(w, h);
        uint now = 0;
        bool[] held = [input.Up, input.Down, input.Left, input.Right, input.Confirm, input.Cancel];
        for (int i = 0; i < held.Length; ++i)
            if (held[i]) now |= 1u << i;
        uint pressed = now & ~keysWas_;
        keysWas_ = now;
        if ((pressed & (1u << 5)) != 0)
        {
            Close();
            return new Output(-1, true);
        }
        bool moved = hasLast_ && (input.X != lastX_ || input.Y != lastY_);
        (lastX_, lastY_, hasLast_) = (input.X, input.Y, true);
        int over = ButtonAt(input.X, input.Y);
        if (input.PointerDown && !pointerWas_) pressed_ = over;
        if (!input.PointerDown && pointerWas_)
        {
            int at = pressed_;
            pressed_ = -1;
            pointerWas_ = false;
            if (at >= 0 && at == over) return Finish(at);
        }
        pointerWas_ = input.PointerDown;
        var focus = focus_.Update(buttons_.ConvertAll(button => button.Rect), new FocusNavigator.Input
        {
            Up = (pressed & 1u) != 0, Down = (pressed & 2u) != 0, Left = (pressed & 4u) != 0, Right = (pressed & 8u) != 0,
            Confirm = (pressed & 16u) != 0, Pointer = moved || input.PointerDown,
        });
        return focus.Pressed && focus.Focused >= 0 && focus.Focused < buttons_.Count ? Finish(focus.Focused) : nothing;
    }

    public string StateSignature() =>
        $"{(open_ ? 1 : 0)} {rows_.Count} {keysWas_} {(pointerWas_ ? 1 : 0)} {pressed_} {(hasLast_ ? 1 : 0)} {StdText.G9(lastX_)} {StdText.G9(lastY_)}|{focus_.StateSignature()}";
}
