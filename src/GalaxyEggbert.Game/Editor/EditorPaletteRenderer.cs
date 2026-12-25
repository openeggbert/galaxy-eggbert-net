using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Editor;

/// <summary>Draws the palette, the placement's buttons and the words over the editor's view.</summary>
public sealed class EditorPaletteRenderer : IDisposable
{
    /// <summary>A word placed in the view (the world's axes), centred on its point.</summary>
    public record struct ViewLabel(float X, float Y, string Text, Vector3 Colour);

    public sealed class State
    {
        public List<PaletteCategory> Categories = [];
        public PaletteCategory Content = new();
        public int OpenCategory = -1;
        public int SelectedBlockType, SelectedObjectType, SelectedSkyRegion, SelectedMusicTrack, SelectedBigDecorIcon, SelectedButtonIcon;
        public PlacementKind Placement;
        public bool NoticeVisible, StopConfirmArmed;
        public (int X, int Y, int Z)? Preview;
        /// <summary>Lines over the view, at its top left (a prompt, the keys).</summary>
        public List<string> StatusLines = [];
        public List<ViewLabel> ViewLabels = [];
    }

    private const int kDeleteIcon = 6, kPlayTestIcon = 48, kStopIcon = 40;
    private const float kButtonTileSize = 40.0f;
    private const int kButtonColumns = 6, kButtonSheetIconOffset = 6;
    private const float kGlyphCellPx = 32.0f, kTextScale = 0.5f, kSelectionPadding = 3.0f;
    private const int kSkyRegionCount = 32;
    private static readonly Vector3 kButtonGreen = new(0.20f, 0.62f, 0.22f);
    private static readonly Vector3 kButtonGreenActive = new(0.45f, 0.90f, 0.35f);
    private static readonly Vector3 kSelectionGold = new(0.95f, 0.80f, 0.20f);

    private Sheet? flat_, button_, text_;
    private BasicEffect? sky_;
    private GpuMesh? skyMesh_;
    private readonly Texture2D?[] skyTextures_ = new Texture2D?[kSkyRegionCount];
    private readonly bool[] skyTextureAttempted_ = new bool[kSkyRegionCount];

    private static float LabelWidth(string message) => TextMetrics.Width(message) * kTextScale;

    public void Dispose()
    {
        flat_?.Dispose();
        button_?.Dispose();
        text_?.Dispose();
        sky_?.Dispose();
        skyMesh_?.Dispose();
        foreach (var texture in skyTextures_) texture?.Dispose();
    }

    public void Draw(GraphicsDevice device, EditorPaletteLayout layout, State state, int viewportWidth, int viewportHeight)
    {
        flat_ ??= new Sheet(device);
        button_ ??= new Sheet(device, "Content/icons/button.png");
        if (text_ == null && File.Exists("Content/icons/text.png")) text_ = new Sheet(device, "Content/icons/text.png");
        var content = state.Content;

        bool overview = state.OpenCategory < 0;
        int itemCount = content.ButtonIconIds.Length;
        device.BlendState = BlendState.NonPremultiplied;

        List<Quad> green = [];
        List<Quad> active = [];
        List<Quad> gold = [];
        static void appendSolid(List<Quad> target, Rect rect) => target.Add(new Quad(rect.X0, rect.Y0, rect.X1, rect.Y1, 0, 0, 1, 1));

        appendSolid(green, layout.DeleteToolRect());
        appendSolid(state.StopConfirmArmed ? active : green, layout.StopRect(viewportWidth, viewportHeight));
        appendSolid(green, layout.PlayTestRect(viewportWidth, viewportHeight));
        for (int i = 0; i < state.Categories.Count; ++i)
        {
            appendSolid(i == state.OpenCategory ? active : green, layout.CategoryButtonRect(i));
        }
        if (overview)
        {
            for (int i = 0; i < EditorPaletteLayout.PlacementPlaceIndex; ++i)
            {
                appendSolid(green, layout.PlacementButtonRect(i, viewportWidth, viewportHeight));
            }
            appendSolid(gold, layout.PlacementButtonRect(
                EditorPaletteLayout.PlacementPlaceIndex, viewportWidth, viewportHeight));
        }
        else
        {
            for (int i = 0; i < itemCount; ++i)
            {
                Rect cell = layout.PaletteCellRect(
                    i, itemCount, state.OpenCategory, viewportWidth, viewportHeight);
                appendSolid(green, cell);
                int objectType = i < content.ObjectTypeIds.Length ?
                    content.ObjectTypeIds[i] : 0;
                int blockType = i < content.IconIds.Length ?
                    content.IconIds[i] : 0;
                int musicTrack = i < content.MusicTrackIds.Length ?
                    content.MusicTrackIds[i] : -1;
                int skyRegion = i < content.SkyRegionIds.Length ?
                    content.SkyRegionIds[i] :
                (musicTrack >= 0 ? -2 : -1); // -2: a music cell, never a block
                int spawnPoint = i < content.SpawnPointIds.Length ?
                    content.SpawnPointIds[i] : 0;
                int bigDecorIcon = i < content.BigDecorIconIds.Length ?
                    content.BigDecorIconIds[i] : 0;
                bool selected =
                    (musicTrack >= 0 && musicTrack == state.SelectedMusicTrack) ||
                    (skyRegion >= 0 && skyRegion == state.SelectedSkyRegion) ||
                    (skyRegion == -1 && spawnPoint > 0 && state.Placement == PlacementKind.SpawnPoint &&
                    i<content.ButtonIconIds.Length &&
                    content.ButtonIconIds[i]==state.SelectedButtonIcon) ||
                    (skyRegion == -1 && bigDecorIcon > 0 && state.Placement == PlacementKind.BigDecor &&
                    bigDecorIcon == state.SelectedBigDecorIcon) ||
                    (skyRegion == -1 && spawnPoint == 0 && bigDecorIcon == 0 &&
                    objectType > 0 && state.Placement == PlacementKind.Object &&
                    objectType == state.SelectedObjectType) ||
                    (skyRegion == -1 && spawnPoint == 0 && bigDecorIcon == 0 &&
                    objectType == 0 && blockType > 0 && state.Placement == PlacementKind.Block &&
                    blockType == state.SelectedBlockType);
                if (selected)
                {
                    gold.Add(new(
                        cell.X0 - kSelectionPadding, cell.Y0 - kSelectionPadding,
                        cell.X1 + kSelectionPadding, cell.Y1 + kSelectionPadding,
                        0, 0, 1, 1));
                }
            }
        }

        flat_.Effect.DiffuseColor = kButtonGreen;
        flat_.Flush(device, green, viewportWidth, viewportHeight, 1.0f);
        flat_.Effect.DiffuseColor = kButtonGreenActive;
        flat_.Flush(device, active, viewportWidth, viewportHeight, 1.0f);
        flat_.Effect.DiffuseColor = kSelectionGold;
        flat_.Flush(device, gold, viewportWidth, viewportHeight, 1.0f);

        void appendButtonIcon(List<Quad> quads, int icon, Rect rect) => quads.Add(
            button_!.Tile(rect.X0, rect.Y0, rect.X1, rect.Y1, icon + kButtonSheetIconOffset, kButtonTileSize, kButtonColumns));

        List<Quad> buttonQuads = [];
        appendButtonIcon(buttonQuads, kDeleteIcon, layout.DeleteToolRect());
        appendButtonIcon(buttonQuads, kPlayTestIcon, layout.PlayTestRect(viewportWidth, viewportHeight));
        appendButtonIcon(buttonQuads, kStopIcon, layout.StopRect(viewportWidth, viewportHeight));
        for (int i = 0; i < state.Categories.Count; ++i)
        {
            appendButtonIcon(
                buttonQuads, state.Categories[i].ButtonIconId,
                layout.CategoryButtonRect(i));
        }
        if (!overview)
        {
            for (int i = 0; i < itemCount; ++i)
            {
                if (i < content.SkyRegionIds.Length)
                {
                    continue;
                }
                appendButtonIcon(
                    buttonQuads, content.ButtonIconIds[i],
                    layout.PaletteCellRect(
                    i, itemCount, state.OpenCategory, viewportWidth, viewportHeight));
            }
        }
        button_!.Flush(device, buttonQuads, viewportWidth, viewportHeight, 1.0f);

        if (content.SkyRegionIds.Length != 0)
        {
            sky_ ??= new BasicEffect(device) { TextureEnabled = true };
            List<Quad> missingSkyRegions = [];
            for (int i = 0; i < content.SkyRegionIds.Length; ++i)
            {
                int region = content.SkyRegionIds[i];
                if (region < 0 || region >= kSkyRegionCount)
                {
                    continue;
                }
                if (!skyTextureAttempted_[region])
                {
                    skyTextureAttempted_[region] = true;
                    string path = $"Content/backgrounds/decor{region:000}.png";
                    if (File.Exists(path)) skyTextures_[region] = TerrainSheet.LoadTexture(device, path);
                }

                Rect cell = layout.PaletteCellRect(
                    i, itemCount, state.OpenCategory, viewportWidth, viewportHeight);
                if (skyTextures_[region] != null)
                {
                    // The source image is 4:3. Crop its horizontal edges
                    // instead of squeezing it into the square menu cell.
                    List<Quad> thumbnail = [new(cell.X0, cell.Y0, cell.X1, cell.Y1, 0.125f, 0.0f, 0.875f, 1.0f),];
                    sky_.Texture = skyTextures_[region];
                    FlushQuads(device, sky_, ref skyMesh_, thumbnail, viewportWidth, viewportHeight, 1.0f);
                }
                else
                {
                    appendSolid(missingSkyRegions, cell);
                }
            }
            flat_.Effect.DiffuseColor = new Vector3(100.0f / 255.0f, 149.0f / 255.0f, 237.0f / 255.0f);
            flat_.Flush(device, missingSkyRegions, viewportWidth, viewportHeight, 1.0f);

            if (text_ != null)
            {
                List<Quad> numberBackgrounds = [];
                List<Quad> numberLabels = [];
                for (int i = 0; i < content.SkyRegionIds.Length; ++i)
                {
                    int region = content.SkyRegionIds[i];
                    string label = Number(region);
                    Rect cell = layout.PaletteCellRect(
                        i, itemCount, state.OpenCategory, viewportWidth, viewportHeight);
                    float labelWidth = LabelWidth(label);
                    numberBackgrounds.Add(new(
                        cell.X0 + 2.0f, cell.Y0 + 2.0f,
                        cell.X0 + labelWidth + 8.0f,
                        cell.Y0 + kGlyphCellPx * kTextScale + 6.0f,
                        0, 0, 1, 1));
                    text_.AppendText(numberLabels, label, cell.X0 + 5.0f, cell.Y0 + 5.0f, kTextScale);
                }
                flat_.Effect.DiffuseColor = new Vector3(1.0f, 1.0f, 1.0f);
                flat_.Flush(device, numberBackgrounds, viewportWidth, viewportHeight, 0.78f);
                text_!.Effect.DiffuseColor = new Vector3(0.0f, 0.0f, 0.0f);
                text_!.Flush(device, numberLabels, viewportWidth, viewportHeight, 1.0f);
            }
        }

        // The music cells: the note with its track's number ("-": none).
        if (content.MusicTrackIds.Length != 0 && text_ != null)
        {
            List<Quad> numberBackgrounds = [];
            List<Quad> numberLabels = [];
            for (int i = 0; i < content.MusicTrackIds.Length; ++i)
            {
                int track = content.MusicTrackIds[i];
                if (track < 0)
                {
                    continue; // a background thumbnail
                }
                string label = track == 0 ? "-" : Number(track);
                Rect cell = layout.PaletteCellRect(
                    i, itemCount, state.OpenCategory, viewportWidth, viewportHeight);
                float labelWidth = LabelWidth(label);
                numberBackgrounds.Add(new(
                    cell.X0 + 2.0f, cell.Y0 + 2.0f,
                    cell.X0 + labelWidth + 8.0f,
                    cell.Y0 + kGlyphCellPx * kTextScale + 6.0f,
                    0, 0, 1, 1));
                text_.AppendText(numberLabels, label, cell.X0 + 5.0f, cell.Y0 + 5.0f, kTextScale);
            }
            flat_.Effect.DiffuseColor = new Vector3(1.0f, 1.0f, 1.0f);
            flat_.Flush(device, numberBackgrounds, viewportWidth, viewportHeight, 0.78f);
            text_!.Effect.DiffuseColor = new Vector3(0.0f, 0.0f, 0.0f);
            text_!.Flush(device, numberLabels, viewportWidth, viewportHeight, 1.0f);
        }

        if (state.Preview != null)
        {
            float cx = (float)viewportWidth * 0.5f;
            float cy = (float)viewportHeight * 0.5f;
            List<Quad> reticle = [new(cx - 10, cy - 1, cx - 3, cy + 1, 0, 0, 1, 1),
                new(cx + 3, cy - 1, cx + 10, cy + 1, 0, 0, 1, 1),
                new(cx - 1, cy - 10, cx + 1, cy - 3, 0, 0, 1, 1),
                new(cx - 1, cy + 3, cx + 1, cy + 10, 0, 0, 1, 1),];
            flat_.Effect.DiffuseColor = new Vector3(1.0f, 0.05f, 0.05f);
            flat_.Flush(device, reticle, viewportWidth, viewportHeight, 1.0f);
        }

        if (overview && text_ != null)
        {
            string[] kLabels = ["X-", "X+", "Y-", "Y+", "Z-", "Z+", TrMark("PLACE")];
            List<Quad> axisLabels = [];
            for (int i = 0; i < EditorPaletteLayout.PlacementPlaceIndex; ++i)
            {
                Rect button =
                    layout.PlacementButtonRect(i, viewportWidth, viewportHeight);
                text_.AppendText(axisLabels, kLabels[i],
                    button.X0 + ((button.X1 - button.X0) - LabelWidth(kLabels[i])) * 0.5f,
                    button.Y0 + ((button.Y1 - button.Y0) - kGlyphCellPx * kTextScale) * 0.5f, kTextScale);
            }
            text_!.Effect.DiffuseColor = new Vector3(1.0f, 1.0f, 1.0f);
            text_!.Flush(device, axisLabels, viewportWidth, viewportHeight, 1.0f);

            Rect place = layout.PlacementButtonRect(
                EditorPaletteLayout.PlacementPlaceIndex, viewportWidth, viewportHeight);
            List<Quad> placeLabel = [];
            string placeText = Tr(kLabels[EditorPaletteLayout.PlacementPlaceIndex]);
            text_.AppendText(placeLabel, placeText,
                place.X0 + ((place.X1 - place.X0) - LabelWidth(placeText)) * 0.5f,
                place.Y0 + ((place.Y1 - place.Y0) - kGlyphCellPx * kTextScale) * 0.5f, kTextScale);
            text_!.Effect.DiffuseColor = new Vector3(0.12f, 0.08f, 0.02f);
            text_!.Flush(device, placeLabel, viewportWidth, viewportHeight, 1.0f);

            if (state.Preview is { } at)
            {
                string coordinates = $"X:{at.X} Y:{at.Y} Z:{at.Z}";
                Rect coordinateRect =
                    layout.PlacementCoordinatesRect(
                    LabelWidth(coordinates), kGlyphCellPx * kTextScale,
                    viewportWidth, viewportHeight);
                Rect coordinateBackgroundRect =
                    layout.PlacementCoordinatesBackgroundRect(
                    coordinateRect, viewportWidth, viewportHeight);
                List<Quad> coordinateBackground = [new(coordinateBackgroundRect.X0, coordinateBackgroundRect.Y0, coordinateBackgroundRect.X1, coordinateBackgroundRect.Y1, 0, 0, 1, 1),];
                flat_.Effect.DiffuseColor = new Vector3(1.0f, 1.0f, 1.0f);
                flat_.Flush(device, coordinateBackground, viewportWidth, viewportHeight, 0.72f);
                List<Quad> coordinateLabel = [];
                text_.AppendText(coordinateLabel, coordinates, coordinateRect.X0, coordinateRect.Y0, kTextScale);
                text_!.Effect.DiffuseColor = new Vector3(0.0f, 0.0f, 0.0f);
                text_!.Flush(device, coordinateLabel, viewportWidth, viewportHeight, 1.0f);
            }
        }

        // The view's labels (the world's axes: X, Y, Z in their colours), on a dark plate each, under
        // the status lines.
        if (state.ViewLabels.Count != 0 && text_ != null)
        {
            float height = kGlyphCellPx * kTextScale;
            foreach (var label in state.ViewLabels)
            {
                float width = LabelWidth(label.Text);
                float left = label.X - width * 0.5f;
                float top = label.Y - height * 0.5f;
                List<Quad> plate = [new(left - 4.0f, top - 2.0f, left + width + 4.0f, top + height + 2.0f, 0, 0, 1, 1)];
                flat_.Effect.DiffuseColor = new Vector3(0.05f, 0.05f, 0.08f);
                flat_.Flush(device, plate, viewportWidth, viewportHeight, 0.6f);
                List<Quad> glyphs = [];
                text_.AppendText(glyphs, label.Text, left, top, kTextScale);
                text_!.Effect.DiffuseColor = label.Colour;
                text_!.Flush(device, glyphs, viewportWidth, viewportHeight, 1.0f);
            }
        }

        // The status lines (a prompt, the keys) over the view, right of the menu column.
        if (state.StatusLines.Count != 0 && text_ != null)
        {
            float lineHeight = kGlyphCellPx * kTextScale + 4.0f;
            float widest = 0.0f;
            foreach (var line in state.StatusLines)
            {
                widest = Std.Max(widest, LabelWidth(line));
            }
            const float kLeft = 104.0f;
            const float kTop = 8.0f;
            List<Quad> background = [new(kLeft - 6.0f, kTop - 4.0f, kLeft + widest + 6.0f, kTop + lineHeight * (float)(state.StatusLines.Count) + 2.0f, 0, 0, 1, 1),];
            flat_.Effect.DiffuseColor = new Vector3(1.0f, 1.0f, 1.0f);
            flat_.Flush(device, background, viewportWidth, viewportHeight, 0.78f);
            List<Quad> labels = [];
            for (int i = 0; i < state.StatusLines.Count; ++i)
            {
                text_.AppendText(labels, state.StatusLines[i], kLeft, kTop + lineHeight * (float)i, kTextScale);
            }
            text_!.Effect.DiffuseColor = new Vector3(0.0f, 0.0f, 0.0f);
            text_!.Flush(device, labels, viewportWidth, viewportHeight, 1.0f);
        }

        if (state.NoticeVisible && text_ != null)
        {
            string kMessage = Tr("Not yet implemented.");
            float messageWidth = LabelWidth(kMessage);
            float left = ((float)viewportWidth - messageWidth) * 0.5f;
            float top = (float)viewportHeight * 0.5f - 8.0f;
            List<Quad> background = [new(left - 8, top - 6, left + messageWidth + 8, top + kGlyphCellPx * kTextScale + 6, 0, 0, 1, 1),];
            flat_.Effect.DiffuseColor = new Vector3(1.0f, 0.90f, 0.05f);
            flat_.Flush(device, background, viewportWidth, viewportHeight, 1.0f);
            List<Quad> notice = [];
            text_.AppendText(notice, kMessage, left, top, kTextScale);
            text_!.Effect.DiffuseColor = new Vector3(1.0f, 0.05f, 0.05f);
            text_!.Flush(device, notice, viewportWidth, viewportHeight, 1.0f);
        }

        device.BlendState = BlendState.Opaque;
    }
}
