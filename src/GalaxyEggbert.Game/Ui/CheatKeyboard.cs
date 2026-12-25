using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Game;

/// <summary>The cheats' keyboard on the screen: opened by holding the middle of the screen, or a key, for a second.</summary>
public sealed class CheatKeyboard
{
    public const Keys kHoldKey = Keys.OemPipe;
    public const int kHoldTicks = 60;

    /// <summary>A finger or the mouse (id -2), while it is down.</summary>
    public record struct Pointer(int Id, float X, float Y, bool Claimed = false);
    public record struct Key(Keys Code, Rect Rect);
    public record struct Output(bool Capture, Keys Key);

    private struct Hold
    {
        public int Ticks;
        public bool Blocked;
    }

    private static readonly Keys[] kNavigation =
        [Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.Enter, Keys.LeftControl, Keys.Space, Keys.Escape, kHoldKey];
    /// <summary>Of kNavigation, those the game itself reads.</summary>
    private const int kGameplayKeys = 7;

    private bool visible_, triggerConsumed_;
    private int triggerTicks_;
    private uint physicalLetters_, previousKeys_, suppressed_;
    private readonly Queue<int> pendingLetters_ = new();
    private readonly Queue<Keys> pendingKeys_ = new();
    private readonly SortedDictionary<int, Hold> pointers_ = [];
    private readonly List<Key> keys_ = [];
    private readonly FocusNavigator focus_ = new();

    public List<Key> KeysOnScreen() => keys_;
    public bool Visible() => visible_;
    public int Focused() => focus_.Focused();
    public int KeyAt(float x, float y) => keys_.FindIndex(key => InRect(x, y, key.Rect));

    public void Layout(int w, int h)
    {
        keys_.Clear();
        float gap = Std.Max(2.0f, Std.Min(w, h) / 120.0f);
        float unit = (w - 2.0f * gap) / 10.0f;
        float height = Std.Min(unit - gap, h * 0.125f);
        void Add(Keys code, float column, int row, float units = 1.0f)
        {
            float x = gap + column * unit, y = gap + row * (height + gap);
            keys_.Add(new Key(code, new Rect(x, y, x + units * unit - gap, y + height)));
        }
        Keys[] top = [Keys.F1, Keys.F3, Keys.F4, Keys.F5, Keys.F6, Keys.F7, Keys.F8, Keys.Tab, Keys.F2];
        for (int column = 0; column < top.Length; ++column) Add(top[column], column, 0);
        Add(Keys.F12, 9, 0);
        string[] rows = ["qwertyuiop", "asdfghjkl", "zxcvbnm"];
        for (int row = 0; row < 3; ++row)
            for (int column = 0; column < rows[row].Length; ++column)
                Add((Keys)((int)Keys.A + rows[row][column] - 'a'), column + row * 0.5f, row + 1);
        Add(Keys.None, 8, 3, 2.0f); // Cancel
    }

    public void Close()
    {
        visible_ = false;
        focus_.Reset();
    }

    public void Reset()
    {
        visible_ = triggerConsumed_ = false;
        triggerTicks_ = 0;
        physicalLetters_ = previousKeys_ = suppressed_ = 0;
        pendingLetters_.Clear();
        pendingKeys_.Clear();
        pointers_.Clear();
        keys_.Clear();
        focus_.Restart();
    }

    private void Fire(int at)
    {
        var code = keys_[at].Code;
        if (code is Keys.None or Keys.F12) Close();
        if (code != Keys.None) pendingKeys_.Enqueue(code);
    }

    public Output Update(bool allowed, int w, int h, KeyboardState keyboard, List<Pointer> pointers)
    {
        Layout(w, h);
        bool capture = visible_;
        var fired = Keys.None;
        uint now = 0;
        for (int i = 0; i < kNavigation.Length; ++i)
            if (keyboard.IsKeyDown(kNavigation[i])) now |= 1u << i;
        uint pressed = now & ~previousKeys_;
        previousKeys_ = now;
        if (!allowed)
        {
            Close();
            pendingKeys_.Clear();
        }
        bool wasVisible = visible_;
        if (!keyboard.IsKeyDown(kHoldKey))
        {
            triggerTicks_ = 0;
            triggerConsumed_ = false;
        }
        else if (!allowed)
        {
            triggerTicks_ = 0;
            triggerConsumed_ = true;
        }
        else if (!triggerConsumed_ && ++triggerTicks_ >= kHoldTicks)
        {
            triggerConsumed_ = true;
            if (visible_) Close();
            else visible_ = true;
        }
        HashSet<int> seen = [];
        foreach (var p in pointers)
        {
            seen.Add(p.Id);
            bool fresh = !pointers_.TryGetValue(p.Id, out var state);
            float dx = p.X - w * 0.5f, dy = p.Y - h * 0.5f;
            float radius = Std.Min(w, h) * 0.11f;
            if (!allowed || p.Claimed || dx * dx + dy * dy > radius * radius || wasVisible)
            {
                state.Blocked = true;
                state.Ticks = 0;
            }
            if (!visible_ && !state.Blocked && ++state.Ticks >= kHoldTicks)
            {
                visible_ = true;
                state.Blocked = true;
            }
            pointers_[p.Id] = state;
            if (wasVisible && fresh && allowed && KeyAt(p.X, p.Y) is >= 0 and var at) Fire(at);
        }
        foreach (int id in pointers_.Keys.Where(id => !seen.Contains(id)).ToArray()) pointers_.Remove(id);
        if (wasVisible && allowed)
        {
            if ((pressed & ((1u << 6) | (1u << 7))) != 0) Close();
            else if (visible_)
            {
                var focus = focus_.Update(keys_.ConvertAll(key => key.Rect), new FocusNavigator.Input
                {
                    Up = (pressed & 1u) != 0, Down = (pressed & 2u) != 0, Left = (pressed & 4u) != 0, Right = (pressed & 8u) != 0,
                    Confirm = (pressed & ((1u << 4) | (1u << 5))) != 0, Pointer = pointers.Count != 0,
                });
                if (focus.Pressed) Fire(focus.Focused);
            }
        }
        if (allowed && pendingKeys_.Count != 0) fired = pendingKeys_.Dequeue();
        capture = capture || visible_;
        if (capture) suppressed_ |= now & 0x7fu;
        suppressed_ &= now;
        return new Output(capture, fired);
    }

    /// <summary>The letters of the real keyboard and of this one, in the order they were pressed: one an update.</summary>
    public int OrderedLetter(int physical, Keys virtualKey, KeyboardState keyboard)
    {
        uint letters = 0;
        for (int i = 0; i < 26; ++i)
            if (keyboard.IsKeyDown(Keys.A + i)) letters |= 1u << i;
        uint rising = letters & ~physicalLetters_;
        physicalLetters_ = letters;
        bool virtualLetter = virtualKey is >= Keys.A and <= Keys.Z;
        if (pendingLetters_.Count == 0 && !virtualLetter) return physical;
        if (physical > 0) pendingLetters_.Enqueue(physical);
        else if (physical < 0)
            for (int i = 0; i < 26; ++i)
                if ((rising & (1u << i)) != 0) pendingLetters_.Enqueue('a' + i);
        if (virtualLetter) pendingLetters_.Enqueue('a' + (virtualKey - Keys.A));
        return pendingLetters_.Count == 0 ? 0 : pendingLetters_.Dequeue();
    }

    /// <summary>The keyboard without the keys that this one takes from the game.</summary>
    public KeyboardState FilterGameplay(KeyboardState keyboard) => new(Array.FindAll(keyboard.GetPressedKeys(), key =>
    {
        int at = Array.IndexOf(kNavigation, key, 0, kGameplayKeys);
        return at < 0 || (!visible_ && (suppressed_ & (1u << at)) == 0);
    }));

    public string StateSignature()
    {
        var text = new StringBuilder();
        foreach (var key in pendingKeys_) text.Append((int)key).Append(',');
        text.Append('|').Append(physicalLetters_).Append(':');
        foreach (int letter in pendingLetters_) text.Append(letter).Append(',');
        text.Append('|').Append(visible_ ? 1 : 0).Append(' ').Append(triggerTicks_).Append(' ').Append(triggerConsumed_ ? 1 : 0)
            .Append(' ').Append(previousKeys_).Append(' ').Append(suppressed_);
        foreach (var (id, hold) in pointers_) text.Append(' ').Append(id).Append(':').Append(hold.Ticks).Append(':').Append(hold.Blocked ? 1 : 0);
        return text.Append('|').Append(focus_.StateSignature()).ToString();
    }
}
