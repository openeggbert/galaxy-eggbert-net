using System;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Editor;

/// <summary>The palette's clicks: a control answers when the button goes up on it after it went down on one.</summary>
public sealed class EditorPaletteInput
{
    public enum HitKind { None, DeleteTool, PlayTest, Stop, PlacementButton, Category, ContentItem }

    public readonly record struct State(int CategoryCount, int ContentItemCount, int OpenCategory);

    public record struct Result(HitKind Hit = HitKind.None, int Index = -1, bool ClickConsumed = false)
    {
        public Result() : this(HitKind.None) { }
    }

    private bool mouseWasDown_ = false;
    private bool pressStartedOnControl_ = false;

    private Result HitTest(float x, float y, EditorPaletteLayout layout, State state, int viewportWidth, int viewportHeight)
    {
        if (InRect(x, y, layout.DeleteToolRect()))
        {
            return new Result(HitKind.DeleteTool, -1, true);
        }
        if (InRect(x, y, layout.PlayTestRect(viewportWidth, viewportHeight)))
        {
            return new Result(HitKind.PlayTest, -1, true);
        }
        if (InRect(x, y, layout.StopRect(viewportWidth, viewportHeight)))
        {
            return new Result(HitKind.Stop, -1, true);
        }
        if (state.OpenCategory < 0)
        {
            for (int i = 0; i < EditorPaletteLayout.PlacementButtonCount; ++i)
            {
                if (InRect(
                    x, y, layout.PlacementButtonRect(i, viewportWidth, viewportHeight)))
                {
                    return new Result(HitKind.PlacementButton, i, true);
                }
            }
        }
        for (int i = 0; i < state.CategoryCount; ++i)
        {
            if (InRect(x, y, layout.CategoryButtonRect(i)))
            {
                return new Result(HitKind.Category, i, true);
            }
        }
        if (state.OpenCategory >= 0)
        {
            for (int i = 0; i < state.ContentItemCount; ++i)
            {
                if (InRect(
                    x, y, layout.PaletteCellRect(
                    i, state.ContentItemCount, state.OpenCategory,
                    viewportWidth, viewportHeight)))
                {
                    return new Result(HitKind.ContentItem, i, true);
                }
            }
        }
        return new Result();
    }

    // True when the pointer rests on any control (the placement aim then keeps its last cell).
    public bool IsOverControl(MouseState mouse, EditorPaletteLayout layout, State state, int viewportWidth, int viewportHeight)
    {
        return HitTest(
            (float)mouse.X, (float)mouse.Y,
            layout, state, viewportWidth, viewportHeight).Hit != HitKind.None;
    }

    public Result Update(MouseState mouse, EditorPaletteLayout layout, State state, int viewportWidth, int viewportHeight)
    {

        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;
        float x = (float)mouse.X;
        float y = (float)mouse.Y;

        if (mouseDown && !mouseWasDown_)
        {
            pressStartedOnControl_ =
                HitTest(x, y, layout, state, viewportWidth, viewportHeight).Hit != HitKind.None;
        }

        Result result = new();
        if (mouseDown && pressStartedOnControl_)
        {
            result.ClickConsumed = true;
        }
        if (!mouseDown && mouseWasDown_ && pressStartedOnControl_)
        {
            result = HitTest(x, y, layout, state, viewportWidth, viewportHeight);
            result.ClickConsumed = true;
            pressStartedOnControl_ = false;
        }
        else if (!mouseDown && mouseWasDown_)
        {
            pressStartedOnControl_ = false;
        }

        mouseWasDown_ = mouseDown;
        return result;
    }
}
