using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using static GalaxyEggbert.Editor.CustomWorldStorage;
using static GalaxyEggbert.Editor.PlatformFiles;

namespace GalaxyEggbert.Editor;

/// <summary>pad.png and text.png as the editor's screens draw them.</summary>
internal static class ScreenIcons
{
    public const int kReturn = 8, kConfirm = 13, kPanel = 15, kTrash = 20, kBlank = 21;
    public const float kGlyphCellPx = 32.0f;
    public const float kPanelOpacity = 0.3f, kPressedOpacity = 0.6f, kFaintOpacity = 0.5f;

    public static void Icon(this Sheet pad, List<Quad> bucket, Rect r, int icon) => bucket.Add(pad.Cell(r.X0, r.Y0, r.X1, r.Y1, icon, 140.0f, 8));
    public static Rect Grown(this Rect r, float by) => new(r.X0 - by, r.Y0 - by, r.X1 + by, r.Y1 + by);
}

/// <summary>The choice of a world to edit: the player's ten slots, and beside them the shared and older worlds.</summary>
public sealed class EditorBrowserScreen : IDisposable
{
    public enum Action { None, Open, New, Back, Galaxy }
    /// <summary>What a click on a slot does.</summary>
    public enum Mode { Open, Restore, Export }

    public readonly record struct UpdateResult(Action Action, string Path = "");

    private const float kSlotButtonSize = 64.0f, kCellWidth = 108.0f, kCellHeight = 86.0f;
    private const float kDeleteButtonSize = 30.0f, kListPanelY0 = 180.0f;
    private const float kOlderX0 = 604.0f, kOlderWidth = 182.0f, kOlderY0 = 62.0f, kOlderRowHeight = 28.0f, kOlderRowStep = 32.0f;
    private const int kOlderRowsShown = 9;
    private const float kTitleScale = 0.6f, kCaptionScale = 0.5f, kNumberScale = 0.9f, kSmallScale = 0.4f, kOlderScale = 0.45f;

    private int gamerSlot_;
    private readonly bool[] slotUsed_ = new bool[kCustomWorldSlotCount];
    private readonly int[] backupCount_ = new int[kCustomWorldSlotCount];
    private Mode mode_ = Mode.Open;
    private string message_ = "";
    // The slot the last restores stepped through: how many of its versions, and after how many it is back as it was.
    private int restoreSlot_ = -1, restoreSteps_, restoreCycle_;
    private List<string> older_ = [];
    private int armedDeleteIndex_ = -1;
    private bool slotsFull_, mouseWasDown_, backWasDown_;
    private float mouseX_ = -1.0f, mouseY_ = -1.0f;
    private Rect? focus_;
    private Sheet? text_, pad_;
    private BasicEffect? thumbnailEffect_;
    private GpuMesh? thumbnailMesh_;
    private readonly Texture2D?[] thumbnails_ = new Texture2D?[kCustomWorldSlotCount];
    private bool thumbnailsStale_ = true;

    public void SetFocusHighlight(Rect? rect) => focus_ = rect;
    public IReadOnlyList<string> OtherWorlds => older_;
    public void SyncBackKey(bool held) => backWasDown_ = held;
    public Mode CurrentMode => mode_;
    public string Message => message_;
    public void SetMessage(string message) => message_ = message;

    public void ResetMode()
    {
        mode_ = Mode.Open;
        message_ = "";
        restoreSlot_ = -1;
    }

    public void Refresh(int gamerSlot)
    {
        gamerSlot_ = gamerSlot;
        for (int slot = 1; slot <= kCustomWorldSlotCount; ++slot)
        {
            string path = SlotWorldPath(gamerSlot, slot);
            slotUsed_[slot - 1] = File.Exists(path);
            backupCount_[slot - 1] = BackupCount(path);
        }
        older_ = [.. ListSharedWorlds(), .. ListOlderCustomWorlds(gamerSlot)];
        armedDeleteIndex_ = -1;
        thumbnailsStale_ = true;
    }

    private void LoadThumbnails(GraphicsDevice device)
    {
        thumbnailsStale_ = false;
        for (int i = 0; i < kCustomWorldSlotCount; ++i)
        {
            thumbnails_[i]?.Dispose();
            thumbnails_[i] = null;
            string path = ThumbnailPath(SlotWorldPath(gamerSlot_, i + 1));
            if (!slotUsed_[i] || !File.Exists(path)) continue;
            try
            {
                thumbnails_[i] = TerrainSheet.LoadTexture(device, path);
            }
            catch (Exception)
            {
                // A broken picture: the slot shows its number.
            }
        }
    }

    public static Rect SlotRect(int slotIndex)
    {
        float x0 = 18.0f + slotIndex % 5 * 114.0f, y0 = 226.0f + slotIndex / 5 * 124.0f;
        return new Rect(x0, y0, x0 + kCellWidth, y0 + kCellHeight);
    }

    public static Rect DeleteButtonRect(int slotIndex)
    {
        var cell = SlotRect(slotIndex);
        float buttonX1 = cell.X0 + (kCellWidth + kSlotButtonSize) * 0.5f;
        return new Rect(buttonX1 - 10.0f, cell.Y0 - 8.0f, buttonX1 - 10.0f + kDeleteButtonSize, cell.Y0 - 8.0f + kDeleteButtonSize);
    }

    public static Rect OlderRect(int index)
    {
        float y0 = kOlderY0 + index * kOlderRowStep;
        return new Rect(kOlderX0, y0, kOlderX0 + kOlderWidth, y0 + kOlderRowHeight);
    }

    public static readonly Rect BackButtonRect = new(680.0f, 360.0f, 780.0f, 460.0f);
    public static readonly Rect RestoreModeRect = new(470.0f, 184.0f, 580.0f, 216.0f);
    public static readonly Rect ExportModeRect = new(355.0f, 184.0f, 460.0f, 216.0f);
    public static readonly Rect ImportRect = new(250.0f, 184.0f, 345.0f, 216.0f);
    public static readonly Rect GalaxyRect = new(598.0f, 372.0f, 674.0f, 448.0f);

    private int OlderShown => Math.Min(older_.Count, kOlderRowsShown);

    public List<Rect> FocusTargets()
    {
        List<Rect> targets = [];
        for (int i = 0; i < kCustomWorldSlotCount; ++i)
        {
            targets.Add(SlotRect(i));
            if (slotUsed_[i]) targets.Add(DeleteButtonRect(i));
        }
        for (int i = 0; i < OlderShown; ++i) targets.Add(OlderRect(i));
        targets.AddRange([RestoreModeRect, ExportModeRect, ImportRect, GalaxyRect, BackButtonRect]);
        return targets;
    }

    private void Export(int slotIndex)
    {
        string number = Number(slotIndex + 1);
        string exported = ExportWorld(gamerSlot_, slotIndex + 1);
        if (exported.Length == 0)
        {
            message_ = TrFormat(slotUsed_[slotIndex] ? "World {0} could not be exported." : "Slot {0} has no world.", number);
            return;
        }
        string file = ExportName(gamerSlot_, slotIndex + 1);
        string message = OfferDownload(exported, file) ? TrFormat("World {0} exported: downloaded as {1}.", number, file)
            : TrFormat("World {0} exported to {1}.", number, exported);
        Refresh(gamerSlot_); // the exported file is one of the other worlds
        message_ = message;
    }

    private void Restore(int slotIndex)
    {
        string path = SlotWorldPath(gamerSlot_, slotIndex + 1);
        string number = Number(slotIndex + 1);
        if (restoreSlot_ != slotIndex)
        {
            restoreSlot_ = slotIndex;
            restoreSteps_ = 0;
            restoreCycle_ = File.Exists(path) ? BackupCount(path) + 1 : 0;
        }
        if (!RestoreBackup(path))
        {
            message_ = TrFormat("World {0} has no backup.", number);
            return;
        }
        ++restoreSteps_;
        message_ = restoreCycle_ > 0 && restoreSteps_ % restoreCycle_ == 0 ? TrFormat("World {0} is back as it was.", number)
            : TrFormat("World {0}: backup restored. Again: an older one.", number);
        Refresh(gamerSlot_);
    }

    public UpdateResult Update(MouseState mouse, bool backPressed)
    {
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;
        bool released = !mouseDown && mouseWasDown_;
        mouseWasDown_ = mouseDown;
        mouseX_ = mouse.X;
        mouseY_ = mouse.Y;
        if (ConsumeUploadDone())
        {
            Refresh(gamerSlot_);
            message_ = Tr("Imported: on the right; a click copies it into a slot.");
        }
        bool backTriggered = backPressed && !backWasDown_;
        backWasDown_ = backPressed;
        if (backTriggered)
        {
            armedDeleteIndex_ = -1;
            return new UpdateResult(Action.Back);
        }
        return released ? Click(mouse.X, mouse.Y) : default;
    }

    private UpdateResult Click(float x, float y)
    {
        UpdateResult result = default;
        int armed = -1;
        if (InRect(x, y, BackButtonRect))
        {
            result = new UpdateResult(Action.Back);
        }
        else if (InRect(x, y, GalaxyRect))
        {
            armedDeleteIndex_ = -1;
            return new UpdateResult(Action.Galaxy);
        }
        else if (InRect(x, y, RestoreModeRect) || InRect(x, y, ExportModeRect))
        {
            var clicked = InRect(x, y, RestoreModeRect) ? Mode.Restore : Mode.Export;
            mode_ = mode_ == clicked ? Mode.Open : clicked;
            message_ = mode_ == Mode.Restore ? Tr("Click a world to bring back its backup.")
                : mode_ == Mode.Export ? Tr("Click a world to export it.") : "";
            restoreSlot_ = -1;
            armedDeleteIndex_ = -1;
            return default;
        }
        else if (InRect(x, y, ImportRect))
        {
            Refresh(gamerSlot_); // files put there meanwhile
            message_ = RequestUpload(SharedWorldsDir()) ? Tr("Choose a .vwr file: it is listed on the right.")
                : TrFormat("Put .vwr files in {0}/: they are listed on the right.", SharedWorldsDir());
            return default;
        }
        for (int i = 0; i < kCustomWorldSlotCount && result.Action == Action.None; ++i)
        {
            string path = SlotWorldPath(gamerSlot_, i + 1);
            if (slotUsed_[i] && InRect(x, y, DeleteButtonRect(i)))
            {
                if (armedDeleteIndex_ == i)
                {
                    DeleteSlotWorld(path);
                    Refresh(gamerSlot_);
                    message_ = TrFormat("World {0} deleted (Backups brings it back).", Number(i + 1));
                }
                else
                {
                    armed = i;
                }
                break;
            }
            if (!InRect(x, y, SlotRect(i))) continue;
            if (mode_ == Mode.Restore)
            {
                Restore(i);
                break;
            }
            if (mode_ == Mode.Export)
            {
                Export(i);
                break;
            }
            result = new UpdateResult(slotUsed_[i] ? Action.Open : Action.New, path);
        }
        for (int i = 0; i < OlderShown && result.Action == Action.None; ++i)
        {
            if (!InRect(x, y, OlderRect(i))) continue;
            string copy = CopyIntoFreeSlot(gamerSlot_, older_[i]);
            slotsFull_ = copy.Length == 0;
            if (!slotsFull_) result = new UpdateResult(Action.Open, copy);
        }
        armedDeleteIndex_ = armed;
        return result;
    }

    public void Draw(GraphicsDevice device, int viewportWidth, int viewportHeight)
    {
        if (pad_ == null || text_ == null)
        {
            if (!File.Exists("Content/icons/text.png") || !File.Exists("Content/icons/pad.png")) return;
            text_ = new Sheet(device, "Content/icons/text.png");
            pad_ = new Sheet(device, "Content/icons/pad.png");
            thumbnailEffect_ = new BasicEffect(device) { TextureEnabled = true };
        }
        if (thumbnailsStale_) LoadThumbnails(device);
        device.BlendState = BlendState.NonPremultiplied;
        DrawButtons(device, pad_, viewportWidth, viewportHeight);
        DrawTexts(device, text_, viewportWidth, viewportHeight);
        device.BlendState = BlendState.Opaque;
    }

    private void DrawButtons(GraphicsDevice device, Sheet pad, int viewportWidth, int viewportHeight)
    {
        List<Quad> panels = [], buttons = [], pressed = [];
        bool Held(Rect r) => mouseWasDown_ && InRect(mouseX_, mouseY_, r);
        void AddButton(Rect r, int icon) => pad.Icon(Held(r) ? pressed : buttons, r, icon);
        void AddSwitch(Rect r, bool on) => pad.Icon(on ? buttons : panels, r, on ? ScreenIcons.kBlank : ScreenIcons.kPanel);

        pad.Icon(panels, new Rect(10.0f, kListPanelY0, 590.0f, 470.0f), ScreenIcons.kPanel);
        if (older_.Count != 0)
        {
            pad.Icon(panels, new Rect(kOlderX0 - 6.0f, 10.0f, kOlderX0 + kOlderWidth + 6.0f, kOlderY0 + kOlderRowsShown * kOlderRowStep + 4.0f),
                ScreenIcons.kPanel);
            for (int i = 0; i < OlderShown; ++i) pad.Icon(panels, OlderRect(i), ScreenIcons.kPanel);
        }
        AddButton(BackButtonRect, ScreenIcons.kReturn);
        AddButton(GalaxyRect, ScreenIcons.kBlank);
        AddSwitch(RestoreModeRect, mode_ == Mode.Restore);
        AddSwitch(ExportModeRect, mode_ == Mode.Export);
        AddSwitch(ImportRect, Held(ImportRect));
        for (int i = 0; i < kCustomWorldSlotCount; ++i)
        {
            var cell = SlotRect(i);
            float x0 = cell.X0 + (kCellWidth - kSlotButtonSize) * 0.5f;
            bool overDelete = slotUsed_[i] && InRect(mouseX_, mouseY_, DeleteButtonRect(i));
            pad.Icon(Held(cell) && !overDelete ? pressed : buttons, new Rect(x0, cell.Y0, x0 + kSlotButtonSize, cell.Y0 + kSlotButtonSize),
                ScreenIcons.kBlank);
            if (slotUsed_[i]) AddButton(DeleteButtonRect(i), armedDeleteIndex_ == i ? ScreenIcons.kConfirm : ScreenIcons.kTrash);
        }
        pad.Flush(device, panels, viewportWidth, viewportHeight, ScreenIcons.kPanelOpacity);
        pad.Flush(device, buttons, viewportWidth, viewportHeight, 1.0f);
        pad.Flush(device, pressed, viewportWidth, viewportHeight, ScreenIcons.kPressedOpacity);

        for (int i = 0; i < kCustomWorldSlotCount; ++i)
        {
            if (thumbnails_[i] is not { } thumbnail) continue;
            var cell = SlotRect(i);
            float x0 = cell.X0 + (kCellWidth - kSlotButtonSize) * 0.5f + 5.0f, y0 = cell.Y0 + 5.0f;
            thumbnailEffect_!.Texture = thumbnail;
            FlushQuads(device, thumbnailEffect_, ref thumbnailMesh_,
                [new Quad(x0, y0, x0 + kSlotButtonSize - 10.0f, y0 + kSlotButtonSize - 10.0f, 0.0f, 0.0f, 1.0f, 1.0f)], viewportWidth,
                viewportHeight, Held(cell) ? ScreenIcons.kPressedOpacity : 1.0f);
        }
        if (focus_ is { } focus)
        {
            List<Quad> lit = [];
            pad.Icon(lit, focus.Grown(4.0f), ScreenIcons.kBlank);
            pad.Flush(device, lit, viewportWidth, viewportHeight, ScreenIcons.kPressedOpacity);
        }
    }

    private void DrawTexts(GraphicsDevice device, Sheet text, int viewportWidth, int viewportHeight)
    {
        List<Quad> labels = [], faint = [];
        static float Fitted(string line, float scale, float room)
        {
            float width = TextMetrics.Width(line) * scale;
            return width > room && width > 0.0f ? scale * room / width : scale;
        }
        static float Middle(float y0, float y1, float scale) => (y0 + y1 - ScreenIcons.kGlyphCellPx * scale) * 0.5f;

        string title = TrFormat("3D World Editor - Player {0}", ((char)('A' + gamerSlot_)).ToString());
        float titleScale = Fitted(title, kTitleScale, ImportRect.X0 - 8.0f - 22.0f);
        text.AppendText(labels, title, 22.0f, kListPanelY0 + 8.0f + (kTitleScale - titleScale) * ScreenIcons.kGlyphCellPx * 0.5f, titleScale);
        for (int i = 0; i < kCustomWorldSlotCount; ++i)
        {
            var cell = SlotRect(i);
            float centreX = (cell.X0 + cell.X1) * 0.5f;
            bool used = slotUsed_[i];
            var bucket = used ? labels : faint;
            string number = Number(i + 1);
            if (thumbnails_[i] == null)
                text.AppendText(bucket, number, centreX - TextMetrics.Width(number) * kNumberScale * 0.5f,
                    Middle(cell.Y0, cell.Y0 + kSlotButtonSize, kNumberScale), kNumberScale);
            string caption = !used ? Tr("New world") : armedDeleteIndex_ == i ? Tr("Delete?") : TrFormat("World {0}", number);
            if (mode_ == Mode.Restore)
            {
                bool has = backupCount_[i] > 0;
                caption = has ? Tr("Restore") : Tr("No backup");
                bucket = has ? labels : faint;
            }
            else if (mode_ == Mode.Export && used)
            {
                caption = Tr("Export");
            }
            float scale = Fitted(caption, kCaptionScale, cell.X1 - cell.X0 + 12.0f);
            text.AppendText(bucket, caption, centreX - TextMetrics.Width(caption) * scale * 0.5f, cell.Y0 + kSlotButtonSize + 4.0f, scale);
        }
        foreach (var (rect, line) in new[]
        {
            (RestoreModeRect, Tr("Backups")), (ExportModeRect, Tr("Export")), (ImportRect, Tr("Import")), (GalaxyRect, Tr("Galaxy")),
        })
        {
            float scale = Fitted(line, kCaptionScale, rect.X1 - rect.X0 - 6.0f);
            text.AppendText(labels, line, (rect.X0 + rect.X1 - TextMetrics.Width(line) * scale) * 0.5f, Middle(rect.Y0, rect.Y1, scale), scale);
        }
        if (message_.Length != 0) text.AppendText(labels, message_, 22.0f, 444.0f, kSmallScale);
        if (older_.Count != 0)
        {
            text.AppendText(labels, Tr("Other worlds"), kOlderX0, 14.0f, kCaptionScale);
            text.AppendText(labels, slotsFull_ ? Tr("(no free slot)") : Tr("(click: copy to a slot)"), kOlderX0, 36.0f, kSmallScale);
        }
        for (int i = 0; i < OlderShown; ++i)
        {
            var row = OlderRect(i);
            string name = Path.GetFileNameWithoutExtension(older_[i]);
            while (name.Length != 0 && TextMetrics.Width(name) * kOlderScale > kOlderWidth - 16.0f) name = TextMetrics.PopBack(name);
            text.AppendText(labels, name, row.X0 + 8.0f, Middle(row.Y0, row.Y1, kOlderScale), kOlderScale);
        }
        text.Flush(device, labels, viewportWidth, viewportHeight, 1.0f);
        text.Flush(device, faint, viewportWidth, viewportHeight, ScreenIcons.kFaintOpacity);
    }

    public void Dispose()
    {
        text_?.Dispose();
        pad_?.Dispose();
        thumbnailEffect_?.Dispose();
        thumbnailMesh_?.Dispose();
        foreach (var thumbnail in thumbnails_) thumbnail?.Dispose();
    }
}
