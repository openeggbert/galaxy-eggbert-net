using System;
using System.Linq;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Game;

/// <summary>The keys of walking.</summary>
public readonly record struct PlayDirections(float Turn, float Move, bool BackUp)
{
    public static PlayDirections Read(KeyboardState keys)
    {
        float Key(Keys a, Keys b) => keys.IsKeyDown(a) || keys.IsKeyDown(b) ? 1.0f : 0.0f;
        return new(Key(Keys.Right, Keys.D) - Key(Keys.Left, Keys.A), Key(Keys.Up, Keys.W) - Key(Keys.Down, Keys.S),
            keys.IsKeyDown(Keys.X) || keys.IsKeyDown(Keys.RightControl));
    }

    /// <summary>In a tank the left Ctrl fires (F) instead of crouching.</summary>
    public static KeyboardState VehicleFireKeyboard(KeyboardState keyboard, bool inTank)
    {
        if (!inTank || !keyboard.IsKeyDown(Keys.LeftControl)) return keyboard;
        return new KeyboardState(keyboard.GetPressedKeys().Where(k => k != Keys.LeftControl).Append(Keys.F).Distinct().ToArray());
    }
}

/// <summary>The help over the game: the controls (F1), or the list of cheats with its pages.</summary>
public sealed class ControlsHelp
{
    public bool Shown;
    public bool Cheats;
    public int Page;
    private bool f1WasDown_, escapeWasDown_, pointerCloseHeld_;
    private bool previousPageHeld_, nextPageHeld_, pagePointerHeld_, entryPointerHeld_;
    private int chosen_ = -1;

    public void OpenCheats()
    {
        Shown = Cheats = true;
        Page = 0;
        previousPageHeld_ = nextPageHeld_ = pagePointerHeld_ = false;
        entryPointerHeld_ = true; // the press that opened the list
        chosen_ = -1;
    }

    /// <summary>The entry chosen since the last call, -1 for none.</summary>
    public int TakeChosen() => Std.Exchange(ref chosen_, -1);

    public void OpenControls()
    {
        Shown = true;
        Cheats = false;
        Page = 0;
        previousPageHeld_ = nextPageHeld_ = pagePointerHeld_ = false;
    }

    public static int PageArrow(float x, float y, int width, int height)
    {
        float scale = Std.Min(width / 640.0f, height / 480.0f);
        if (scale <= 0) return 0;
        x = (x - (width - 640 * scale) * 0.5f) / scale;
        y = (y - (height - 480 * scale) * 0.5f) / scale;
        if (y < 410 || y > 438) return 0;
        if (x is >= 200 and <= 260) return -1;
        return x is >= 370 and <= 430 ? 1 : 0;
    }

    public static bool OverClose(float x, float y, int width, int height)
    {
        float scale = Std.Min(width / 640.0f, height / 480.0f);
        float ox = (width - 640 * scale) * 0.5f, oy = (height - 480 * scale) * 0.5f;
        return scale > 0 && x >= ox + 550 * scale && x <= ox + 620 * scale && y >= oy + 18 * scale && y <= oy + 54 * scale;
    }

    /// <summary>True while the help takes the input.</summary>
    public bool Update(KeyboardState keys, bool pointerDown = false, bool overClose = false, int pageArrow = 0, int entry = -1, int pages = 2)
    {
        bool wasPointerHeld = pointerCloseHeld_;
        if (!pointerDown) pointerCloseHeld_ = false;
        bool wasPagePointerHeld = pagePointerHeld_;
        if (!pointerDown) pagePointerHeld_ = false;
        bool wasEntryPointerHeld = Std.Exchange(ref entryPointerHeld_, pointerDown);
        bool previous = keys.IsKeyDown(Keys.Left) || keys.IsKeyDown(Keys.A) || keys.IsKeyDown(Keys.PageUp) || keys.IsKeyDown(Keys.LeftShift);
        bool next = keys.IsKeyDown(Keys.Right) || keys.IsKeyDown(Keys.D) || keys.IsKeyDown(Keys.PageDown) || keys.IsKeyDown(Keys.RightControl);
        if (Shown && Cheats)
        {
            pages = Math.Max(1, pages);
            Page = (Page % pages + pages) % pages;
            int step = 0;
            if (previous && !previousPageHeld_) --step;
            if (next && !nextPageHeld_) ++step;
            if (pointerDown && !wasPagePointerHeld && pageArrow != 0) step += pageArrow < 0 ? -1 : 1;
            Page = ((Page + step) % pages + pages) % pages;
            if (pointerDown) pagePointerHeld_ = true;
        }
        previousPageHeld_ = previous;
        nextPageHeld_ = next;
        bool wasShown = Shown;
        bool f1 = keys.IsKeyDown(Keys.F1);
        bool escape = keys.IsKeyDown(Keys.Escape);
        if (f1 && !f1WasDown_)
        {
            Shown = !Shown;
            if (Shown) Cheats = false;
        }
        else if (escape && !escapeWasDown_) Shown = false;
        f1WasDown_ = f1;
        escapeWasDown_ = escape;
        if (Shown && pointerDown && overClose)
        {
            Shown = Cheats = false;
            pointerCloseHeld_ = true;
        }
        else if (wasShown && Shown && Cheats && pointerDown && !wasEntryPointerHeld && pageArrow == 0 && entry >= 0)
        {
            chosen_ = entry;
            Shown = Cheats = false;
            pointerCloseHeld_ = true;
        }
        return wasShown || Shown || wasPointerHeld || pointerCloseHeld_;
    }
}
