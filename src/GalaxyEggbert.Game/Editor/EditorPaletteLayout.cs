using System;
using GalaxyEggbert.Game;

namespace GalaxyEggbert.Editor;

/// <summary>Where the palette's buttons are, in screen pixels.</summary>
public sealed class EditorPaletteLayout
{
    public const int PlacementButtonCount = 7;
    public const int PlacementPlaceIndex = 6;
    public const int GalaxyBackgroundCategoryIndex = 10;

    private const float kMenuX = 10.0f;
    private const float kMenuY = 10.0f;
    private const float kButtonSize = 40.0f;
    private const float kGap = 2.0f;
    private const float kCategoryY = kMenuY + kButtonSize + kGap;
    private const float kPopupX = kMenuX + kButtonSize + kGap;
    private const float kPlacementPlaceWidth = 64.0f;
    private const float kPlacementCompactPlaceWidth = kButtonSize * 2.0f + kGap;
    private const float kPlacementBottom = 49.0f;
    private const float kPlacementLeftClearance = 52.0f;
    private const float kPlacementRightClearance = 106.0f;

    public Rect DeleteToolRect()
    {
        return new(kMenuX, kMenuY, kMenuX + kButtonSize, kMenuY + kButtonSize);
    }

    public Rect PlayTestRect(int viewportWidth, int viewportHeight)
    {
        float x = (float)viewportWidth - 96.0f;
        float y = (float)viewportHeight - 49.0f;
        return new(x, y, x + kButtonSize, y + kButtonSize);
    }

    public Rect StopRect(int viewportWidth, int viewportHeight)
    {
        float x = (float)viewportWidth - 54.0f;
        float y = (float)viewportHeight - 49.0f;
        return new(x, y, x + kButtonSize, y + kButtonSize);
    }

    public Rect CategoryButtonRect(int categoryIndex)
    {
        if (categoryIndex == GalaxyBackgroundCategoryIndex)
        {
            return new(
                kMenuX + kButtonSize + kGap, kMenuY,
                kMenuX + 2.0f * kButtonSize + kGap, kMenuY + kButtonSize);
        }
        float y = kCategoryY + (float)categoryIndex * (kButtonSize + kGap);
        return new(kMenuX, y, kMenuX + kButtonSize, y + kButtonSize);
    }

    public Rect PlacementButtonRect(int index, int viewportWidth, int viewportHeight)
    {
        float yBottom = (float)viewportHeight - kPlacementBottom;
        float availableLeft = kPlacementLeftClearance;
        float availableRight = (float)viewportWidth - kPlacementRightClearance;
        float horizontalWidth =
            6.0f * (kButtonSize + kGap) + kPlacementPlaceWidth;

        if (availableRight - availableLeft >= horizontalWidth)
        {
            float x = availableLeft +
                (availableRight - availableLeft - horizontalWidth) * 0.5f;
            if (index == PlacementPlaceIndex)
            {
                float placeX = x + 6.0f * (kButtonSize + kGap);
                return new(placeX, yBottom, placeX + kPlacementPlaceWidth, yBottom + kButtonSize);
            }
            float buttonX = x + (float)index * (kButtonSize + kGap);
            return new(buttonX, yBottom, buttonX + kButtonSize, yBottom + kButtonSize);
        }

        float compactWidth = 4.0f * kButtonSize + 3.0f * kGap;
        float compactX = Std.Max(2.0f, availableRight - compactWidth);
        if (index < 4)
        {
            float buttonX = compactX + (float)index * (kButtonSize + kGap);
            float buttonY = yBottom - kButtonSize - kGap;
            return new(buttonX, buttonY, buttonX + kButtonSize, buttonY + kButtonSize);
        }
        if (index < PlacementPlaceIndex)
        {
            float buttonX = compactX + (float)(index - 4) * (kButtonSize + kGap);
            return new(buttonX, yBottom, buttonX + kButtonSize, yBottom + kButtonSize);
        }
        float compactPlaceX = compactX + 2.0f * (kButtonSize + kGap);
        return new(compactPlaceX, yBottom, compactPlaceX + kPlacementCompactPlaceWidth, yBottom + kButtonSize);
    }

    public Rect PlacementCoordinatesRect(float textWidth, float textHeight, int viewportWidth, int viewportHeight)
    {
        const float kTextGap = 8.0f;
        Rect first =
            PlacementButtonRect(0, viewportWidth, viewportHeight);
        Rect place =
            PlacementButtonRect(PlacementPlaceIndex, viewportWidth, viewportHeight);
        Rect playTest = PlayTestRect(viewportWidth, viewportHeight);
        float top = place.Y0 + ((place.Y1 - place.Y0) - textHeight) * 0.5f;

        float right = place.X1 + kTextGap;
        if (right + textWidth <= playTest.X0 - kTextGap)
        {
            return new(right, top, right + textWidth, top + textHeight);
        }

        float left = first.X0 - kTextGap - textWidth;
        if (left >= kMenuX + kButtonSize + kTextGap)
        {
            return new(left, top, left + textWidth, top + textHeight);
        }

        float centered = Std.Clamp(
            (first.X0 + place.X1 - textWidth) * 0.5f,
            2.0f, Std.Max(2.0f, (float)viewportWidth - textWidth - 2.0f));
        float above = Std.Max(
            2.0f, Std.Min(first.Y0, place.Y0) - textHeight - 4.0f);
        return new(centered, above, centered + textWidth, above + textHeight);
    }

    public Rect PlacementCoordinatesBackgroundRect(Rect textRect, int viewportWidth, int viewportHeight)
    {
        const float kHorizontalPadding = 5.0f;
        const float kVerticalPadding = 3.0f;
        return new(
            Std.Max(0.0f, textRect.X0 - kHorizontalPadding),
            Std.Max(0.0f, textRect.Y0 - kVerticalPadding),
            Std.Min((float)viewportWidth, textRect.X1 + kHorizontalPadding),
            Std.Min((float)viewportHeight, textRect.Y1 + kVerticalPadding));
    }

    public int PopupColumnCount(int viewportWidth, int openCategory = -1)
    {
        float popupX = openCategory == GalaxyBackgroundCategoryIndex ?
            kPopupX + kButtonSize + kGap : kPopupX;
        float available = (float)viewportWidth - popupX - kMenuX;
        return Std.Max(1, (int)(available / (kButtonSize + kGap)));
    }

    public float PopupOriginY(int itemCount, int openCategory, int viewportWidth, int viewportHeight)
    {
        int columns = PopupColumnCount(viewportWidth, openCategory);
        int rows = Std.Max(1, (itemCount + columns - 1) / columns);
        float popupHeight = (float)rows * kButtonSize +
            (float)(rows - 1) * kGap;
        float lowestOrigin = Std.Max(kMenuY, (float)viewportHeight - popupHeight - 8.0f);
        return Std.Min(CategoryButtonRect(openCategory).Y0, lowestOrigin);
    }

    public Rect PaletteCellRect(int itemIndex, int itemCount, int openCategory, int viewportWidth, int viewportHeight)
    {
        int columns = PopupColumnCount(viewportWidth, openCategory);
        int column = itemIndex % columns;
        int row = itemIndex / columns;
        float popupX = openCategory == GalaxyBackgroundCategoryIndex ?
            kPopupX + kButtonSize + kGap : kPopupX;
        float x = popupX + (float)column * (kButtonSize + kGap);
        float y = PopupOriginY(
            itemCount, openCategory, viewportWidth, viewportHeight) +
            (float)row * (kButtonSize + kGap);
        return new(x, y, x + kButtonSize, y + kButtonSize);
    }
}
