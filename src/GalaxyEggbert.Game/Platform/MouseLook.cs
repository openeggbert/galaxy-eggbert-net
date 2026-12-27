using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Game;

/// <summary>Looking round with a mouse button held: how far the mouse went, also past the window's edge. FNA can hold the mouse;
/// elsewhere it is put back to where the button went down after every tick.</summary>
public sealed class MouseLook
{
#if FNA
    public void Begin(in MouseState mouse) => Mouse.IsRelativeMouseModeEXT = true;

    public (int X, int Y) Moved(in MouseState mouse) => (mouse.X, mouse.Y);

    public void End() => Mouse.IsRelativeMouseModeEXT = false;
#else
    private int x_, y_;

    public void Begin(in MouseState mouse) => (x_, y_) = (mouse.X, mouse.Y);

    public (int X, int Y) Moved(in MouseState mouse)
    {
        var moved = (mouse.X - x_, mouse.Y - y_);
#if DESKTOP
        if (moved != (0, 0)) Mouse.SetPosition(x_, y_);
#else
        (x_, y_) = (mouse.X, mouse.Y); // the pointer cannot be moved: it stops at the edge
#endif
        return moved;
    }

    public void End() { }
#endif
}
