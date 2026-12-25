using System;
using Microsoft.Xna.Framework.Input;
using SDL3;

namespace GalaxyEggbert.Game;

/// <summary>Every key going down as it happens, in order: XNA's keyboard shows only what is held when a tick begins, so a key
/// pressed and released between two ticks would be lost for typing.</summary>
public sealed unsafe class KeyWatcher : IDisposable
{
    private const uint kScancodeMask = 1u << 30;

    private readonly Action<Keys> pressed_;
    private readonly SDL.SDL_EventFilter filter_; // SDL holds it: it must live as long as the watch
    private bool watching_;

    public KeyWatcher(Action<Keys> pressed)
    {
        pressed_ = pressed;
        filter_ = Watch;
        watching_ = SDL.SDL_AddEventWatch(filter_, IntPtr.Zero);
    }

    private bool Watch(IntPtr userdata, SDL.SDL_Event* e)
    {
        if (e->type == (uint)SDL.SDL_EventType.SDL_EVENT_KEY_DOWN && !e->key.repeat && KeyOf(e->key.key) is var key && key != Keys.None)
            pressed_(key);
        return true;
    }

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
        if (watching_) SDL.SDL_RemoveEventWatch(filter_, IntPtr.Zero);
        watching_ = false;
    }
}
