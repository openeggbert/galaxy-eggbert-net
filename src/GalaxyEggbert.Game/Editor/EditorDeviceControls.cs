using System;
using System.Collections.Generic;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Editor;

/// <summary>What the pad and the fingers ask of the editor beside its keys and mouse.</summary>
public struct EditorNavigation
{
    public float Forward, Strafe, Vertical, Yaw, Pitch;
    public bool CenteredAim, KeepAim, Selecting;
}

/// <summary>The editor's controls for a pad and for fingers, turned into its keys and its mouse: the tools' buttons, the moving pad,
/// a pointer moved by a stick.</summary>
public sealed class EditorDeviceControls : IDisposable
{
    public enum Tool
    {
        Save, Undo, Redo, Select, Cancel, Remove, Turn, Variant, Pick, End, Field, Increase, Decrease, DeleteObject, Copy, Paste, TurnCopy,
        Mirror, Box, Keep, Reset, Music, Help, Stop, Count
    }

    public struct Result
    {
        public KeyboardState Keyboard;
        public MouseState Mouse;
        public EditorNavigation Navigation;
    }

    public void Reset()
    {
        initialized_ = false;
    }

    public bool PointerMode()
    {
        return pointerMode_;
    }
    public bool Selecting()
    {
        return selecting_;
    }

    private Sheet? flat_, text_;

    private bool editing_ = false, initialized_ = false, pointerMode_ = false;
    private bool padConnected_ = false, touchCapable_ = false, paletteOpen_ = false;
    private bool toolsOpen_ = false, selecting_ = false, keep_ = false, yWasDown_ = false;
    private bool backWasDown_ = false, mouseWasDown_ = false, padAWasDown_ = false;
    private bool ignorePadA_ = false;
    private int padControl_ = -1;
    private int mouseControl_ = -1, quietFrames_ = 0;
    private int uiTouch_ = -1, lookTouch_ = -1;
    private float cursorX_ = 0, cursorY_ = 0, lookX_ = 0, lookY_ = 0;
    private int realMouseX_ = -1, realMouseY_ = -1; // the real mouse at the last update
    private float lookStartX_ = 0, lookStartY_ = 0;
    private bool touchCenteredAim_ = false, lookMoved_ = false;
    private readonly Dictionary<int, int> touchControls_ = [];
    private readonly SortedDictionary<int, InputPad.TouchPoint> observedTouches_ = [];

    private const int kTools = 100, kMove = 101, kUp = 102, kDown = 103;

    private readonly record struct Entry(string Name, Keys Key);

    private static readonly Entry[] kEntries = [new(TrMark("Save"), Keys.Enter),
        new(TrMark("Undo"), Keys.U),
        new(TrMark("Redo"), Keys.R),
        new(TrMark("Select 3D"), Keys.None),
        new(TrMark("Cancel"), Keys.Escape),
        new(TrMark("Remove"), Keys.Back),
        new(TrMark("Turn"), Keys.O),
        new(TrMark("Variant"), Keys.V),
        new(TrMark("Pick object"), Keys.G),
        new(TrMark("Set end"), Keys.T),
        new(TrMark("Next field"), Keys.Tab),
        new(TrMark("Value +"), Keys.OemPlus),
        new(TrMark("Value -"), Keys.OemMinus),
        new(TrMark("Delete obj"), Keys.Delete),
        new(TrMark("Copy box"), Keys.C),
        new(TrMark("Paste"), Keys.P),
        new(TrMark("Turn copy"), Keys.Q),
        new(TrMark("Mirror"), Keys.X),
        new(TrMark("Box fill"), Keys.F),
        new(TrMark("Keep"), Keys.None),
        new(TrMark("Reset XYZ"), Keys.NumPad5),
        new(TrMark("Music"), Keys.M),
        new(TrMark("Help"), Keys.H),
        new(TrMark("Stop"), Keys.F10)];
    private static float Scale(int h)
    {
        return Math.Clamp((float)h / 480.0f, 0.65f, 1.75f);
    }
    private static float Axis(float value)
    {
        return MathF.Abs(value) <= 0.18f ? 0.0f : MathF.CopySign((MathF.Abs(value) - 0.18f) / 0.82f, value);
    }
    private static bool Inside(float x, float y, Rect r) => InRect(x, y, r);

    public static Rect ToolsRect(int w, int h)
    {
        float s = Scale(h);
        return new(w - 94 * s, 8 * s, w - 8 * s, 42 * s);
    }
    public static Rect ToolRect(Tool tool, int w, int h)
    {
        float s = Scale(h), bw = 86 * s, bh = 32 * s, gap = 4 * s;
        int columns = w < 580 * s ? 3 : 4;
        float x = Std.Max(56 * s, w - 8 * s - columns * (bw + gap)) + ((int)tool % columns) * (bw + gap);
        float y = 50 * s + ((int)tool / columns) * (bh + gap);
        return new(x, y, x + bw, y + bh);
    }
    public static Rect MoveRect(int h)
    {
        float s = Scale(h);
        return new(70 * s, h - 170 * s, 174 * s, h - 66 * s);
    }
    public static Rect UpRect(int w, int h)
    {
        float s = Scale(h);
        return new(w - 62 * s, h - 164 * s, w - 10 * s, h - 120 * s);
    }
    public static Rect DownRect(int w, int h)
    {
        float s = Scale(h);
        return new(w - 62 * s, h - 112 * s, w - 10 * s, h - 68 * s);
    }
    private int HitControl(float x, float y, int w, int h)
    {
        if (!editing_)
            return -1;
        if (Inside(x, y, ToolsRect(w, h)))
            return kTools;
        if (toolsOpen_ && !paletteOpen_)
            for (int i = 0; i < (int)Tool.Count; ++i)
            if (Inside(x, y, ToolRect((Tool)i, w, h)))
            return i;
        if (touchCapable_ && !paletteOpen_ && !toolsOpen_)
        {
            if (Inside(x, y, MoveRect(h)))
                return kMove;
            if (Inside(x, y, UpRect(w, h)))
                return kUp;
            if (Inside(x, y, DownRect(w, h)))
                return kDown;
        }
        return -1;
    }

    public Result Update(KeyboardState keyboard, MouseState mouse, GamepadFrame pad, List<InputPad.TouchPoint> contacts, bool touchCapable,
        bool editing, bool paletteOpen, int w, int h, float dt, Func<int, int, bool>? overPalette = null)
    {

        if (!initialized_ || editing != editing_)
        {
            editing_ = editing;
            initialized_ = true;
            pointerMode_ = !editing;
            cursorX_ = editing ? w * .5f : w - 90 * Scale(h);
            cursorY_ = editing ? h * .5f : h - 110 * Scale(h);
            toolsOpen_ = selecting_ = keep_ = false;
            touchControls_.Clear();
            observedTouches_.Clear();
            uiTouch_ = lookTouch_ = mouseControl_ = -1;
            mouseWasDown_ = false;
            padControl_ = -1;
            padAWasDown_ = false;
            ignorePadA_ = false;
        }
        // A platform snapshot can first expose a finger as Moved, or remove it before our next
        // fixed tick sees Released. Recover those edges from contact identity as well as state.
        List<InputPad.TouchPoint> touches = [];
        foreach (var contact in contacts)
            touches.Add(!contact.Released && !observedTouches_.ContainsKey(contact.Id) ? contact with { Pressed = true } : contact);
        foreach (var (id, touch) in observedTouches_)
            if (!contacts.Exists(t => t.Id == id)) touches.Add(touch with { Pressed = false, Released = true });
        observedTouches_.Clear();
        foreach (var touch in contacts)
            if (!touch.Released)
            observedTouches_[touch.Id] = touch;
        touchCapable_ = touchCapable;
        paletteOpen_ = paletteOpen;
        padConnected_ = pad.Connected;
        if (paletteOpen_)
            toolsOpen_ = false;
        HashSet<Keys> keys = [.. keyboard.GetPressedKeys()];
        EditorNavigation nav = default;
        if (keyboard.IsKeyDown(Keys.Escape))
            selecting_ = false;
        void fire(int control)
        {
            if (control == kTools)
            {
                toolsOpen_ = !toolsOpen_;
                return;
            }
            if (control < 0 || control >= (int)Tool.Count)
                return;
            var tool = (Tool)control;
            if (tool == Tool.Select)
                selecting_ = !selecting_;
            else if (tool == Tool.Keep)
                keep_ = !keep_;
            else
                keys.Add(kEntries[control].Key);
            if (tool == Tool.Cancel || (tool == Tool.Select && !selecting_))
            {
                selecting_ = false;
                keys.Add(Keys.Escape);
            }
        }
        void move(int control, float x, float y)
        {
            if (control >= kMove)
                nav.CenteredAim = true;
            if (control == kUp)
                nav.Vertical += 1;
            else if (control == kDown)
                nav.Vertical -= 1;
            else if (control == kMove)
            {
                var r = MoveRect(h);
                float half = (r.X1 - r.X0) * .5f;
                nav.Strafe += Axis(Math.Clamp((x - (r.X0 + r.X1) * .5f) / half, -1.0f, 1.0f));
                nav.Forward -= Axis(Math.Clamp((y - (r.Y0 + r.Y1) * .5f) / half, -1.0f, 1.0f));
            }
        }
        quietFrames_ = touches.Count == 0 ? Std.Max(0, quietFrames_ - 1) : 15;
        bool uiDown = false, touchUiFrame = false, consumeMouse = false;
        bool left = mouse.LeftButton == ButtonState.Pressed;
        int mx = mouse.X, my = mouse.Y;
        if ((!pad.Connected || pointerMode_) && HitControl((float)mx, (float)my, w, h) >= 0)
            nav.KeepAim = true;
        if (quietFrames_ == 0 && editing_)
        {
            int over = HitControl((float)mx, (float)my, w, h);
            if (left && !mouseWasDown_)
                mouseControl_ = over;
            if (mouseControl_ >= 0)
            {
                consumeMouse = true;
                if (left)
                    move(mouseControl_, (float)mx, (float)my);
                else
                {
                    if (over == mouseControl_)
                        fire(mouseControl_);
                    mouseControl_ = -1;
                }
                nav.KeepAim = true;
            }
            mouseWasDown_ = left;
        }
        foreach (var touch in touches)
        {
            if (touch.Pressed)
            {
                int pressed = HitControl(touch.X, touch.Y, w, h);
                if (pressed >= 0)
                    touchControls_[touch.Id] = pressed;
                else if (!editing_ || (overPalette != null && overPalette((int)touch.X, (int)touch.Y)))
                {
                    if (uiTouch_ < 0)
                        uiTouch_ = touch.Id;
                }
                else if (lookTouch_ < 0)
                {
                    lookTouch_ = touch.Id;
                    lookStartX_ = lookX_ = touch.X;
                    lookStartY_ = lookY_ = touch.Y;
                    lookMoved_ = false;
                    touchCenteredAim_ = false;
                }
            }
            if (touchControls_.TryGetValue(touch.Id, out int control))
            {
                if (touch.Released)
                {
                    if (HitControl(touch.X, touch.Y, w, h) == control)
                        fire(control);
                    touchControls_.Remove(touch.Id);
                }
                else
                    move(control, touch.X, touch.Y);
                if (control < kMove)
                    nav.KeepAim = true;
            }
            else if (touch.Id == uiTouch_)
            {
                touchUiFrame = true;
                uiDown = !touch.Released;
                cursorX_ = touch.X;
                cursorY_ = touch.Y;
                if (touch.Released)
                    uiTouch_ = -1;
            }
            else if (touch.Id == lookTouch_)
            {
                if (!touch.Released)
                {
                    float dx = touch.X - lookX_, dy = touch.Y - lookY_;
                    if (Std.Hypot(touch.X - lookStartX_, touch.Y - lookStartY_) > 6)
                        lookMoved_ = true;
                    if (lookMoved_)
                    {
                        nav.Yaw += dx * .004f;
                        nav.Pitch -= dy * .004f;
                        touchCenteredAim_ = true;
                    }
                    lookX_ = touch.X;
                    lookY_ = touch.Y;
                    cursorX_ = touch.X;
                    cursorY_ = touch.Y;
                }
                else
                {
                    lookTouch_ = -1;
                    nav.KeepAim = lookMoved_;
                }
            }
        }
        // Interrupted contacts must not leave a pad/button latched.
        bool present(int id) => touches.Exists(t => t.Id == id && !t.Released);
        foreach (int id in touchControls_.Keys.ToArray())
            if (!present(id)) touchControls_.Remove(id);
        if (uiTouch_ >= 0 && !present(uiTouch_))
            uiTouch_ = -1;
        if (lookTouch_ >= 0 && !present(lookTouch_))
            lookTouch_ = -1;
        if (pad.Connected)
        {
            if (editing_ && pad.Y && !yWasDown_)
            {
                pointerMode_ = !pointerMode_;
                ignorePadA_ = pad.A;
                padControl_ = -1;
            }
            if (!pad.A)
                ignorePadA_ = false;
            bool a = pad.A && !ignorePadA_;
            if (!editing_ || pointerMode_)
            {
                // The mouse goes on working with a gamepad plugged in (2026-11-10): moving it takes the
                // pad's cursor there, and its button clicks as A does.
                if (mouse.X != realMouseX_ || mouse.Y != realMouseY_)
                {
                    cursorX_ = (float)mouse.X;
                    cursorY_ = (float)mouse.Y;
                }
                float dx = Axis(MathF.Abs(pad.RightX) > .18f ? pad.RightX : pad.LeftX) +
                    (pad.DpadRight ? 1.0f : 0.0f) - (pad.DpadLeft ? 1.0f : 0.0f);
                float dy = Axis(MathF.Abs(pad.RightY) > .18f ? pad.RightY : pad.LeftY) + (pad.DpadUp ? 1.0f : 0.0f) -
                    (pad.DpadDown ? 1.0f : 0.0f);
                cursorX_ = Math.Clamp(cursorX_ + dx * 520 * Scale(h) * dt, 1.0f, (float)(w - 2));
                cursorY_ = Math.Clamp(cursorY_ - dy * 520 * Scale(h) * dt, 1.0f, (float)(h - 2));
                int over = HitControl(cursorX_, cursorY_, w, h);
                if (over >= 0)
                    nav.KeepAim = true;
                if (a && !padAWasDown_)
                    padControl_ = over;
                if (padControl_ >= 0)
                {
                    consumeMouse = true;
                    nav.KeepAim = true;
                    if (a)
                        move(padControl_, cursorX_, cursorY_);
                    else
                    {
                        if (over == padControl_)
                            fire(padControl_);
                        padControl_ = -1;
                    }
                }
                mx = (int)cursorX_;
                my = (int)cursorY_;
                left = (a || mouse.LeftButton == ButtonState.Pressed) && !consumeMouse;
            }
            else
            {
                nav.Strafe += Axis(pad.LeftX);
                nav.Forward += Axis(pad.LeftY);
                nav.Vertical += pad.RightTrigger - pad.LeftTrigger;
                nav.Yaw += Axis(pad.RightX) * 2.2f * dt;
                nav.Pitch += Axis(pad.RightY) * 2.2f * dt;
                nav.CenteredAim = true;
                nav.KeepAim = false;
                mx = w / 2;
                my = h / 2;
                left = false;
                if (a)
                    keys.Add(Keys.Space);
                if (pad.X)
                    keys.Add(Keys.Back);
                if (pad.DpadLeft)
                    keys.Add(Keys.NumPad4);
                if (pad.DpadRight)
                    keys.Add(Keys.NumPad6);
                if (pad.DpadUp)
                    keys.Add(Keys.NumPad8);
                if (pad.DpadDown)
                    keys.Add(Keys.NumPad2);
                if (pad.LeftShoulder)
                    keys.Add(Keys.NumPad7);
                if (pad.RightShoulder)
                    keys.Add(Keys.NumPad9);
            }
            if (pad.B)
            {
                keys.Add(Keys.Escape);
                selecting_ = false;
            }
            if (pad.Start)
                keys.Add(Keys.Enter);
            if (pad.Back && !backWasDown_)
                keys.Add(editing_ ? Keys.F10 : Keys.Escape);
            padAWasDown_ = a;
        }
        yWasDown_ = pad.Y;
        backWasDown_ = pad.Back;
        realMouseX_ = mouse.X;
        realMouseY_ = mouse.Y;
        if (selecting_)
            keys.Add(Keys.LeftShift);
        nav.Selecting = selecting_;
        if (keep_)
            keys.Add(Keys.RightAlt);
        if (touchUiFrame)
        {
            mx = (int)cursorX_;
            my = (int)cursorY_;
            left = uiDown;
        }
        else if (quietFrames_ > 0)
        {
            mx = (int)cursorX_;
            my = (int)cursorY_;
            left = false;
            nav.CenteredAim |= touchCenteredAim_;
        }
        if (consumeMouse)
            left = false;
        return new Result
        {
            Keyboard = new KeyboardState([.. keys]),
            Mouse = new MouseState(mx, my, mouse.ScrollWheelValue,
            left ? ButtonState.Pressed : ButtonState.Released, mouse.MiddleButton,
            mouse.RightButton, mouse.XButton1, mouse.XButton2),
            Navigation = nav,
        };
    }

    public void Draw(GraphicsDevice device, int w, int h)
    {
        if (!initialized_ || (!editing_ && !padConnected_))
            return;

        flat_ ??= new Sheet(device);
        text_ ??= new Sheet(device, "Content/icons/text.png");
        List<Quad> panels = [], active = [], labels = [], cursor = [];
        float s = Scale(h);
        void label(string text, Rect r, float font = .43f)
        {
            // Smaller when a translation is wider than its button.
            float width = TextMetrics.Width(text) * s;
            if (width * font > r.X1 - r.X0 - 4 * s && width > 0) font = (r.X1 - r.X0 - 4 * s) / width;
            float x = (r.X0 + r.X1) * .5f - TextMetrics.Width(text) * font * s * .5f;
            float y = (r.Y0 + r.Y1) * .5f - 12 * font * s;
            text_.AppendText(labels, text, x, y, font * s);
        }
        void button(Rect r, string name, bool on = false)
        {
            (on ? active : panels).Add(new Quad(r.X0, r.Y0, r.X1, r.Y1, 0, 0, 1, 1));
            label(Tr(name), r);
        }
        if (editing_)
        {
            button(ToolsRect(w, h), toolsOpen_ ? TrMark("Close tools") : TrMark("Tools"), toolsOpen_);
            if (toolsOpen_ && !paletteOpen_)
                for (int i = 0; i < (int)Tool.Count; ++i)
                button(ToolRect((Tool)i, w, h), kEntries[i].Name,
                ((Tool)i == Tool.Select && selecting_) || ((Tool)i == Tool.Keep && keep_));
            if (touchCapable_ && !paletteOpen_ && !toolsOpen_)
            {
                var r = MoveRect(h);
                button(r, TrMark("Move"));
                label("^", new Rect(r.X0, r.Y0, r.X1, r.Y0 + 30 * s));
                label("v", new Rect(r.X0, r.Y1 - 30 * s, r.X1, r.Y1));
                label("<", new Rect(r.X0, r.Y0, r.X0 + 28 * s, r.Y1));
                label(">", new Rect(r.X1 - 28 * s, r.Y0, r.X1, r.Y1));
                button(UpRect(w, h), TrMark("Up"));
                button(DownRect(w, h), TrMark("Down"));
            }
            if (padConnected_ && !paletteOpen_ && !toolsOpen_)
            {
                Rect hint = new((float)w - 370 * s, 46 * s, (float)w - 8 * s, 67 * s);
                panels.Add(new(hint.X0, hint.Y0, hint.X1, hint.Y1, 0, 0, 1, 1));
                label(pointerMode_ ? Tr("Y: fly  A: click") : Tr("Y: pointer  A: place  X: remove"), hint, .38f);
            }
        }
        if (padConnected_ && pointerMode_)
        {
            cursor.Add(new(cursorX_ - 8 * s, cursorY_ - s, cursorX_ + 8 * s, cursorY_ + s, 0, 0, 1, 1));
            cursor.Add(new(cursorX_ - s, cursorY_ - 8 * s, cursorX_ + s, cursorY_ + 8 * s, 0, 0, 1, 1));
        }
        device.BlendState = BlendState.NonPremultiplied;
        flat_.Effect.DiffuseColor = new Vector3(.80f, .90f, .98f);
        flat_.Flush(device, panels, w, h, .88f);
        flat_.Effect.DiffuseColor = new Vector3(1, .81f, .25f);
        flat_.Flush(device, active, w, h, .95f);
        flat_.Flush(device, cursor, w, h, 1);
        text_.Effect.DiffuseColor = Vector3.Zero;
        text_.Flush(device, labels, w, h, 1);
        device.BlendState = BlendState.Opaque;
    }

    public void Dispose()
    {
        flat_?.Dispose();
        text_?.Dispose();
    }
}
