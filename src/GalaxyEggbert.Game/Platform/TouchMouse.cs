#if !FNA && !DESKTOP
using Microsoft.Xna.Framework.Input.Touch;

namespace GalaxyEggbert.Game;

/// <summary>The first finger is the mouse, its left button held: most of the game's screens know the mouse only. SDL does it by itself (FNA and
/// the desktop's engines); the telephone's MonoGame and the web page's KNI do not.</summary>
public sealed class TouchMouse
{
    private int? finger_;
    private (int X, int Y)? left_; // where the finger let go: the pointer stays there until a real mouse moves
    private (int X, int Y) mouse_;

    /// <summary>Once a tick, after its mouse and its touches were read.</summary>
    public void Apply(ResumeInput input)
    {
        if (mouse_ != (input.MouseX, input.MouseY))
        {
            mouse_ = (input.MouseX, input.MouseY);
            left_ = null;
        }
        bool held = false;
        foreach (var touch in input.Touches)
        {
            var state = (TouchLocationState)touch.State;
            if (finger_ == null && state == TouchLocationState.Pressed) finger_ = touch.Id;
            if (touch.Id != finger_) continue;
            left_ = ((int)touch.X, (int)touch.Y);
            held = state is TouchLocationState.Pressed or TouchLocationState.Moved;
        }
        if (!held) finger_ = null;
        if (left_ is { } at) (input.MouseX, input.MouseY) = at;
        if (held) input.Buttons |= 1u;
    }
}
#endif
