using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
#if FNA
using SDL3;
#endif

namespace GalaxyEggbert.Game;

/// <summary>Every key going down as it happens, in order: XNA's keyboard shows only what is held when a tick begins, so a key
/// pressed and released between two ticks would be lost for typing.</summary>
#if FNA
public sealed unsafe class KeyWatcher : IDisposable
{
    private const uint kScancodeMask = 1u << 30;

    private readonly Action<Keys> pressed_;
    // SDL calls this one for all watchers: in the browser .NET can be called back only through a static method that is marked so.
    private static readonly SDL.SDL_EventFilter s_filter = Watch;
    private static Action<Keys>? s_pressed;
    private bool watching_;

    public KeyWatcher(GameWindow window, Action<Keys> pressed)
    {
        pressed_ = pressed;
        s_pressed += pressed_;
        watching_ = SDL.SDL_AddEventWatch(s_filter, IntPtr.Zero);
    }

    /// <summary>The mark is looked up by its name; .NET has none of its own.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class MonoPInvokeCallbackAttribute(Type type) : Attribute
    {
        public Type Type { get; } = type;
    }

    [MonoPInvokeCallback(typeof(SDL.SDL_EventFilter))]
    private static bool Watch(IntPtr userdata, SDL.SDL_Event* e)
    {
        if (e->type == (uint)SDL.SDL_EventType.SDL_EVENT_KEY_DOWN && !e->key.repeat && KeyOf(e->key.key) is var key && key != Keys.None)
            s_pressed?.Invoke(key);
        return true;
    }

    /// <summary>Once a tick; the events come by themselves here.</summary>
    public void Poll() { }

    /// <summary>XNA's key of an SDL keycode; None for one the game has no use for.</summary>
    public static Keys KeyOf(uint keycode)
    {
        if ((keycode & kScancodeMask) == 0)
            return keycode switch
            {
                >= 'a' and <= 'z' => Keys.A + (int)(keycode - 'a'),
                >= '0' and <= '9' => Keys.D0 + (int)(keycode - '0'),
                ' ' => Keys.Space,
                '\r' => Keys.Enter,
                '\b' => Keys.Back,
                '\t' => Keys.Tab,
                0x1b => Keys.Escape,
                0x7f => Keys.Delete,
                '-' => Keys.OemMinus,
                '=' or '+' => Keys.OemPlus,
                ',' => Keys.OemComma,
                '.' => Keys.OemPeriod,
                '/' => Keys.OemQuestion,
                ';' => Keys.OemSemicolon,
                '\'' => Keys.OemQuotes,
                '[' => Keys.OemOpenBrackets,
                ']' => Keys.OemCloseBrackets,
                '\\' => Keys.OemPipe,
                '`' => Keys.OemTilde,
                _ => Keys.None,
            };
        uint scancode = keycode & ~kScancodeMask;
        return scancode switch
        {
            >= 58 and <= 69 => Keys.F1 + (int)(scancode - 58),
            >= 89 and <= 97 => Keys.NumPad1 + (int)(scancode - 89),
            98 => Keys.NumPad0,
            88 => Keys.Enter,
            86 => Keys.Subtract,
            87 => Keys.Add,
            73 => Keys.Insert,
            74 => Keys.Home,
            75 => Keys.PageUp,
            77 => Keys.End,
            78 => Keys.PageDown,
            79 => Keys.Right,
            80 => Keys.Left,
            81 => Keys.Down,
            82 => Keys.Up,
            224 => Keys.LeftControl,
            225 => Keys.LeftShift,
            226 => Keys.LeftAlt,
            228 => Keys.RightControl,
            229 => Keys.RightShift,
            230 => Keys.RightAlt,
            _ => Keys.None,
        };
    }

    public void Dispose()
    {
        if (watching_) SDL.SDL_RemoveEventWatch(s_filter, IntPtr.Zero);
        watching_ = false;
        s_pressed -= pressed_;
    }
}
#else
public sealed class KeyWatcher : IDisposable
{
    private readonly Action<Keys> pressed_;
    private readonly HashSet<Keys> held_ = [];
#if DESKTOP
    private readonly GameWindow window_;

    public KeyWatcher(GameWindow window, Action<Keys> pressed)
    {
        (window_, pressed_) = (window, pressed);
        window_.KeyDown += Down;
        window_.KeyUp += Up;
    }

    private void Down(object? sender, InputKeyEventArgs e)
    {
        if (e.Key != Keys.None && held_.Add(e.Key)) pressed_(e.Key); // a held key repeats
    }

    private void Up(object? sender, InputKeyEventArgs e) => held_.Remove(e.Key);

    /// <summary>Once a tick; the events come by themselves here.</summary>
    public void Poll() { }

    public void Dispose()
    {
        window_.KeyDown -= Down;
        window_.KeyUp -= Up;
    }
#else
    public KeyWatcher(GameWindow window, Action<Keys> pressed) => pressed_ = pressed;

    /// <summary>Once a tick: the keys down now that were not in the last one. A browser and a telephone tell no more.</summary>
    public void Poll()
    {
        var down = Keyboard.GetState().GetPressedKeys();
        foreach (var key in down)
            if (key != Keys.None && !held_.Contains(key)) pressed_(key);
        held_.Clear();
        held_.UnionWith(down);
    }

    public void Dispose() { }
#endif
}
#endif
