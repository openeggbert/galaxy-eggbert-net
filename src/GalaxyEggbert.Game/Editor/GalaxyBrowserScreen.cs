using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using static GalaxyEggbert.Editor.CustomWorldStorage;
using static GalaxyEggbert.Editor.PlatformFiles;

namespace GalaxyEggbert.Editor;

/// <summary>The player's own galaxy: its hubs and missions to open or make, its name, export and import.</summary>
public sealed class GalaxyBrowserScreen : IDisposable
{
    public enum Action { None, Open, New, Back }

    public struct UpdateResult()
    {
        public Action Action = Action.None;
        /// <summary>Open/New: the galaxy mission and its file.</summary>
        public int Mission = 0;
        public string Path = "";
        /// <summary>Another galaxy replaced this one, or it was deleted: its progress starts over.</summary>
        public bool Imported = false, Deleted = false;
    }

    // Naming the galaxy (2026-11-09): a click on the title starts it; typed keys (letters, Shift
    // for capitals, digits, space, '-', Backspace) or the keyboard drawn on the screen
    // (2026-11-10, for touch and gamepad) edit it, Enter, OK or a click elsewhere keeps it,
    // Escape or Cancel leaves the name as it was. The caller forwards the keys while Naming().
    public bool Naming() { return naming_; }

    public string Name() { return name_; }

    // The world whose hub and missions the bottom row shows (1-14).
    public int SelectedWorld() { return selectedWorld_; }

    // Whether Backups is on (a click on a place restores instead of opening), and the line
    // under the places (what the last delete or restore did).
    public bool RestoreMode() { return restoreMode_; }
    public bool ImportMode() { return importMode_; }
    public string Message() { return message_; }
    public void SetMessage(string message) { message_ = message; }

    public const int kImportRowsShown = 8;
    public int ImportPage() { return importPage_; }
    public int ImportCount() { return imports_.Count; }

    public ScreenKeyboard Keyboard() { return keyboard_; }

    public void SetFocusHighlight(Rect? rect) { focus_ = rect; }

    private readonly record struct ShownPlace(int Mission, Rect Rect);

    private int gamerSlot_ = 0;
    private int selectedWorld_ = 1;
    private bool[] exists_ = new bool[200]; // per mission number
    private int[] backups_ = new int[200];      // their backups (0-3)
    private int armedDelete_ = 0;     // the mission whose bin was clicked once, 0 none
    private bool restoreMode_ = false;
    private int restoreMission_ = 0;  // the place the last restores stepped through
    private int restoreSteps_ = 0;
    private int restoreCycle_ = 0;    // its backups and the world it had: restores come round to it
    private string message_ = "";
    private bool importMode_ = false;
    private List<string> imports_ = []; // the galaxies listed to import
    private int armedImport_ = -1;                       // the file (index in imports_) clicked once, -1 none
    private int armedImportDelete_ = -1;                 // the file whose bin was clicked once, -1 none
    private int importPage_ = 0;                         // kImportRowsShown files a page
    private List<string> importNames_ = [];       // the packs' names (PeekGalaxyPackName), "" none
    private string name_ = "";                           // the galaxy's name (GalaxyName)
    private bool naming_ = false;
    private string nameDraft_ = "";

    private readonly ScreenKeyboard keyboard_ = new();
    private int keyboardKey_ = -1;          // the key pressed down, -1 none
    private bool armedGalaxyDelete_ = false; // Delete galaxy clicked once
    private Rect? focus_ = null;
    private bool mouseWasDown_ = false;
    private float mouseX_ = -1.0f, mouseY_ = -1.0f;
    private bool backWasDown_ = false;

    private Sheet? text_, pad_;
    private const float kGlyphCellPx = ScreenIcons.kGlyphCellPx;

    // Rects, public for the tests: the main hub, the bonus world, world n's number (1-14), the
    // bottom row's place p (0 the hub, 1-8 the missions), the bin on a place's corner, Backups,
    // Back.
    public static Rect MainHubRect()
    { return new(22.0f, 52.0f, 86.0f, 116.0f); }
    public static Rect BonusRect()
    { return new(130.0f, 52.0f, 194.0f, 116.0f); }

    public static Rect WorldRect(int world)
    {
        int index = world - 1;
        float x0 = 22.0f + (float)(index % 7) * 80.0f;
        float y0 = index < 7 ? 172.0f : 254.0f;
        return new(x0, y0, x0 + 60.0f, y0 + 60.0f);
    }

    public static Rect PlaceRect(int place)
    {
        float x0 = 22.0f + (float)place * 64.0f;
        return new(x0, 366.0f, x0 + 56.0f, 422.0f);
    }

    // On the place's top-right corner, inside the gap to the next one (as the world screen's bin).
    public static Rect DeleteRect(Rect place)
    {
        return new(place.X1 - 20.0f, place.Y0 - 6.0f, place.X1 + 4.0f, place.Y0 + 18.0f);
    }

    // Left of Back, under the help (where the world screen has its Galaxy button).
    public static Rect BackupsRect()
    { return new(598.0f, 372.0f, 674.0f, 448.0f); }

    public static Rect BackButtonRect()
    { return new(680.0f, 360.0f, 780.0f, 460.0f); }

    // Top right of the places' panel, beside the bonus world.
    public static Rect ExportRect()
    { return new(380.0f, 60.0f, 480.0f, 96.0f); }
    public static Rect ImportRect()
    { return new(488.0f, 60.0f, 588.0f, 96.0f); }

    // Row @p index (0-7) of a page of the galaxies to import, where the help is; the bin on its
    // right end (two clicks delete the file); the pages' arrows under the rows.
    public static Rect ImportRowRect(int index)
    {
        float y0 = 50.0f + (float)index * 32.0f;
        return new(604.0f, y0, 786.0f, y0 + 28.0f);
    }

    public static Rect ImportDeleteRect(int index)
    {
        Rect row = ImportRowRect(index);
        return new(row.X1 - 26.0f, row.Y0 + 2.0f, row.X1 - 2.0f, row.Y1 - 2.0f);
    }

    // The title, top left of the places' panel.
    public static Rect NameRect()
    { return new(16.0f, 10.0f, 366.0f, 44.0f); }

    // Under Export and Import, on their dark ground.
    public static Rect DeleteGalaxyRect()
    { return new(380.0f, 102.0f, 588.0f, 132.0f); }

    // Where the keyboard is while naming (over the worlds and the places).
    public static Rect KeyboardRect()
    { return new(22.0f, 150.0f, 582.0f, 436.0f); }

    private void StartNaming()
    {
        naming_ = true;
        nameDraft_ = name_;
        keyboard_.Layout(KeyboardRect());
        keyboard_.Begin(nameDraft_);
        keyboardKey_ = -1;
        armedGalaxyDelete_ = false;
        message_ = Tr("Type its name or use the keys: OK keeps it, Cancel leaves it as it was.");
    }

    // What the arrows can choose now (the keyboard's keys while naming), and the one chosen
    // (drawn lit; nullopt: none).
    public List<Rect> FocusTargets()
    {
        if (naming_) return keyboard_.Rects();
        List<Rect> targets = [NameRect(), ExportRect(), ImportRect(), DeleteGalaxyRect(), MainHubRect(), BonusRect()];
        if (!restoreMode_)
            foreach (var s in new ShownPlace[] { new(1, MainHubRect()), new(kGalaxyBonusMission, BonusRect()) })
                if (Exists(s.Mission)) targets.Add(DeleteRect(s.Rect));
        for (int world = 1; world <= kGalaxyWorldCount; ++world) targets.Add(WorldRect(world));
        for (int place = 0; place <= kGalaxyMissionsPerWorld; ++place)
        {
            targets.Add(PlaceRect(place));
            if (!restoreMode_ && Exists(selectedWorld_ * 10 + place)) targets.Add(DeleteRect(PlaceRect(place)));
        }
        if (importMode_)
        {
            for (int i = 0; i < kImportRowsShown; ++i)
            {
                if (importPage_ * kImportRowsShown + i >= imports_.Count) break;
                targets.Add(ImportRowRect(i));
                targets.Add(ImportDeleteRect(i));
            }
            if (imports_.Count > (int)kImportRowsShown)
            {
                targets.Add(ImportPrevRect());
                targets.Add(ImportNextRect());
            }
        }
        targets.Add(BackupsRect());
        targets.Add(BackButtonRect());
        return targets;
    }

    private void ListImports()
    {
        imports_ = ListSharedGalaxies();
        importNames_.Clear();
        foreach (var pack in imports_) importNames_.Add(PeekGalaxyPackName(pack));
    }

    private void KeepName()
    {
        naming_ = false;
        string kept = SanitizeGalaxyName(nameDraft_);
        if (kept == name_) return;
        message_ = SetGalaxyName(gamerSlot_, kept)
            ? (kept.Length == 0 ? Tr("The galaxy has no name now.") : TrFormat("Named {0}.", kept))
            : Tr("The name could not be kept.");
        name_ = GalaxyName(gamerSlot_);
    }

    public void TypeKey(Keys key, bool shift)
    {
        if (!naming_) return;
        if (ScreenKeyboard.TypeKey(key, shift, ref nameDraft_, kGalaxyNameMax) ==
            ScreenKeyboard.Result.Done)
            KeepName();
    }

    public static Rect ImportPrevRect()
    { return new(604.0f, 312.0f, 664.0f, 342.0f); }
    public static Rect ImportNextRect()
    { return new(726.0f, 312.0f, 786.0f, 342.0f); }

    private void Export()
    {
        var exported = ExportGalaxy(gamerSlot_);
        if (exported.Length == 0)
        {
            message_ = Tr("Nothing to export: the galaxy has no place yet.");
            return;
        }
        string name = Path.GetFileName(exported);
        var recordings = GalaxyRecordings(gamerSlot_).Count;
        string with = recordings == 0 ? ""
            : TrCount(" ({0} demo with it)", " ({0} demos with it)", recordings,
        Number(recordings));
        message_ = OfferDownload(exported, name) ? TrFormat("Galaxy exported: downloaded as {0}{1}.", name, with)
            : TrFormat("Galaxy exported to {0}{1}.", exported, with);
    }

    private void ToggleImport()
    {
        importMode_ = !importMode_;
        armedImport_ = -1;
        armedImportDelete_ = -1;
        importPage_ = 0;
        if (!importMode_)
        {
            message_ = "";
            return;
        }
        restoreMode_ = false;
        ListImports();
        message_ = RequestUpload(SharedWorldsDir(), kGalaxyPackExtension)
            ? Tr("Choose a .galaxy file: it is listed on the right.")
            : TrFormat("Put .galaxy files in {0}/: they are listed on the right.",
        SharedWorldsDir());
    }

    // Rescans which of the gamer's galaxy worlds exist (on entering, and after a creation).
    public void Refresh(int gamerSlot)
    {
        gamerSlot_ = gamerSlot;
        name_ = GalaxyName(gamerSlot);
        Array.Clear(exists_);
        Array.Clear(backups_);
                for (int mission = 1; mission < 200; ++mission)
        {
            if (!IsGalaxyMission(mission)) continue;
            var path = GalaxyWorldPath(gamerSlot, mission);
            exists_[mission] = File.Exists(path);
            backups_[mission] = BackupCount(path);
        }
        armedDelete_ = 0;
    }

    private bool Exists(int mission)
    {
        return mission > 0 && mission < exists_.Length && exists_[mission];
    }

    private int Backups(int mission)
    {
        return mission > 0 && mission < backups_.Length ? backups_[mission]
            : 0;
    }

    // The places on the screen now: the main hub, the bonus world, the selected world's nine.
    private List<ShownPlace> Shown()
    {
        List<ShownPlace> shown = [new(1, MainHubRect()), new(kGalaxyBonusMission, BonusRect())];
        for (int place = 0; place <= kGalaxyMissionsPerWorld; ++place)
            shown.Add(new ShownPlace(selectedWorld_ * 10 + place, PlaceRect(place)));
        return shown;
    }

    // As EditorBrowserScreen::Restore: the first restore of a place counts the versions it steps
    // through, so the line can say when it is back as it was.
    private void Restore(int mission)
    {
        var path = GalaxyWorldPath(gamerSlot_, mission);
        string name = GalaxyMissionLabel(mission);
        if (restoreMission_ != mission)
        {
            restoreMission_ = mission;
            restoreSteps_ = 0;
            restoreCycle_ = Exists(mission) ? Backups(mission) + 1 : 0;
        }
        if (!RestoreBackup(path))
        {
            message_ = TrFormat("{0} has no backup.", name);
            return;
        }
        ++restoreSteps_;
        Refresh(gamerSlot_);
        // A deleted place comes back as its newest backup; one that was there steps through them.
        message_ = TrFormat(restoreCycle_ == 0                   ? "{0} is back."
            : restoreSteps_ % restoreCycle_ == 0 ? "{0} is back as it was."
            : "{0}: backup restored. Again: an older one.",
        name);
    }

    private bool WorldHasAny(int world)
    {
        for (int place = 0; place <= kGalaxyMissionsPerWorld; ++place)
            if (Exists(world * 10 + place)) return true;
        return false;
    }

    public UpdateResult Update(MouseState mouse, bool backPressed = false)
    {

        bool down = mouse.LeftButton == ButtonState.Pressed;
        float x = (float)(mouse.X);
        float y = (float)(mouse.Y);
        mouseX_ = x;
        mouseY_ = y;
        UpdateResult result = new();
        if (importMode_ && ConsumeUploadDone())
        {
            ListImports();
            armedImport_ = armedImportDelete_ = -1;
            importPage_ = 0; // the file just chosen is the newest
            message_ = Tr("The file is listed on the right: two clicks make it this galaxy.");
        }
        bool backTriggered = backPressed && !backWasDown_;
        backWasDown_ = backPressed;
        if (backTriggered && naming_)
        {
            naming_ = false; // Escape: the name as it was
            message_ = "";
            mouseWasDown_ = down;
            return result;
        }
        if (naming_)
        {
            // The keyboard's keys type (pressed and released on the same key); a click elsewhere
            // keeps the name, as Enter does.
            if (down && !mouseWasDown_) keyboardKey_ = keyboard_.KeyAt(x, y);
            if (!down && mouseWasDown_)
            {
                int key = keyboard_.KeyAt(x, y);
                if (keyboardKey_ >= 0 && key == keyboardKey_)
                {
                    var typed = keyboard_.Press(key, ref nameDraft_, kGalaxyNameMax);
                    if (typed == ScreenKeyboard.Result.Done) KeepName();
                    else if (typed == ScreenKeyboard.Result.Cancel)
                    {
                        naming_ = false;
                        message_ = "";
                    }
                }
                else if (keyboardKey_ < 0 && !keyboard_.Holds(x, y))
                {
                    KeepName();
                }
                keyboardKey_ = -1;
            }
            mouseWasDown_ = down;
            return result;
        }
        if (backTriggered)
        {
            result.Action = Action.Back;
            armedDelete_ = 0;
            mouseWasDown_ = down;
            return result;
        }
        if (!down && mouseWasDown_ && InRect(x, y, NameRect()))
        {
            StartNaming();
            mouseWasDown_ = down;
            return result;
        }
        if (!down && mouseWasDown_)
        {
            int armed = 0;
            bool handled = false;
            bool galaxyDeleteWasArmed = armedGalaxyDelete_;
            armedGalaxyDelete_ = false;
            if (InRect(x, y, DeleteGalaxyRect()))
            {
                handled = true;
                bool any = false;
                for (int m = 1; m < 200 && !any; ++m) any = Exists(m);
                if (!any)
                {
                    message_ = Tr("The galaxy has no place to delete.");
                }
                else if (!galaxyDeleteWasArmed)
                {
                    armedGalaxyDelete_ = true;
                    message_ = Tr("Delete the whole galaxy? Click again (Import brings it back).");
                }
                else
                {
                    var kept = DeleteGalaxy(gamerSlot_);
                    Refresh(gamerSlot_);
                    restoreMode_ = false;
                    if (kept.Length == 0)
                    {
                        message_ = Tr("The galaxy could not be kept first: nothing was deleted.");
                    }
                    else
                    {
                        result.Deleted = true;
                        if (importMode_) ListImports();
                        message_ = TrFormat("Galaxy deleted, kept as {0} (Import brings it back).", Path.GetFileName(kept));
                    }
                }
            }
            else if (InRect(x, y, BackButtonRect()))
            {
                result.Action = Action.Back;
                handled = true;
            }
            else if (InRect(x, y, BackupsRect()))
            {
                restoreMode_ = !restoreMode_;
                restoreMission_ = 0;
                importMode_ = false;
                message_ = restoreMode_ ? Tr("Click a place to bring back its backup.") : "";
                handled = true;
            }
            else if (InRect(x, y, ExportRect()))
            {
                Export();
                handled = true;
            }
            else if (InRect(x, y, ImportRect()))
            {
                ToggleImport();
                handled = true;
            }
            int armedRow = -1;
            int armedBin = -1;
            int pages = Std.Max(1, (imports_.Count + kImportRowsShown - 1) / kImportRowsShown);
            if (importMode_ && !handled && (InRect(x, y, ImportPrevRect()) || InRect(x, y, ImportNextRect())))
            {
                int step = InRect(x, y, ImportPrevRect()) ? -1 : 1;
                importPage_ = Std.Clamp(importPage_ + step, 0, pages - 1);
                handled = true;
            }
            for (int i = 0; importMode_ && !handled && i < kImportRowsShown; ++i)
            {
                int index = importPage_ * kImportRowsShown + i;
                if (index >= imports_.Count || !InRect(x, y, ImportRowRect(i))) continue;
                handled = true;
                var pack = imports_[index];
                string name = Path.GetFileName(pack);
                if (InRect(x, y, ImportDeleteRect(i)))
                {
                    if (armedImportDelete_ != index)
                    {
                        armedBin = index;
                        message_ = TrFormat("Delete {0}? Click its bin again.", name);
                        break;
                    }
                    bool failed = !DeleteFile(pack);
                    ListImports();
                    int left = Std.Max(1, (imports_.Count + kImportRowsShown - 1) / kImportRowsShown);
                    importPage_ = Std.Min(importPage_, left - 1);
                    message_ = TrFormat(failed ? "{0} could not be deleted." : "{0} deleted.", name);
                    break;
                }
                if (armedImport_ != index)
                {
                    armedRow = index;
                    message_ = TrFormat("Replace this galaxy with {0}? Click it again.", name);
                    break;
                }
                int places = ImportGalaxy(gamerSlot_, pack, out int demos);
                if (places < 0)
                {
                    message_ = TrFormat("{0} is not a galaxy this game can read.", name);
                    break;
                }
                Refresh(gamerSlot_);
                importMode_ = false;
                result.Imported = true;
                string placesText =
                    TrCount("{0} place", "{0} places", places, Number(places));
                message_ = demos == 0 ? TrFormat("{0}: {1} imported (Backups brings back the old ones).", name, placesText)
                    : TrFormat("{0}: {1} and {2} (Pause > Record > Import) imported.",
                name, placesText, TrCount("{0} demo", "{0} demos", demos, Number(demos)));
            }
            armedImport_ = armedRow;
            armedImportDelete_ = armedBin;
            foreach (var shown in Shown())
            {
                if (handled || restoreMode_ || !Exists(shown.Mission) || !InRect(x, y, DeleteRect(shown.Rect)))
                    continue;
                handled = true;
                if (armedDelete_ != shown.Mission)
                {
                    armed = shown.Mission;
                    continue;
                }
                // Into its backups: Backups brings it back.
                DeleteSlotWorld(GalaxyWorldPath(gamerSlot_, shown.Mission));
                Refresh(gamerSlot_);
                message_ = TrFormat("{0} deleted (Backups brings it back).", GalaxyMissionLabel(shown.Mission));
            }
            int mission = 0;
            if (!handled)
            {
                if (InRect(x, y, MainHubRect())) mission = 1;
                else if (InRect(x, y, BonusRect())) mission = kGalaxyBonusMission;
                for (int world = 1; world <= kGalaxyWorldCount; ++world)
                    if (InRect(x, y, WorldRect(world))) selectedWorld_ = world;
                for (int place = 0; place <= kGalaxyMissionsPerWorld; ++place)
                    if (InRect(x, y, PlaceRect(place))) mission = selectedWorld_ * 10 + place;
            }
            if (mission != 0 && restoreMode_)
            {
                Restore(mission);
            }
            else if (mission != 0)
            {
                result.Action = Exists(mission) ? Action.Open : Action.New;
                result.Mission = mission;
                result.Path = GalaxyWorldPath(gamerSlot_, mission);
            }
            armedDelete_ = armed;
        }
        mouseWasDown_ = down;
        return result;
    }

    public void Draw(GraphicsDevice device, int viewportWidth, int viewportHeight)
    {
        if (text_ == null || pad_ == null)
        {
            if (!File.Exists("Content/icons/text.png") || !File.Exists("Content/icons/pad.png")) return;
            text_ = new Sheet(device, "Content/icons/text.png");
            pad_ = new Sheet(device, "Content/icons/pad.png");
        }

        List<Quad> panels = [], buttons = [], pressed = [], labels = [], faint = [];
        void icon(List<Quad> bucket, Rect r, int index) => pad_.Icon(bucket, r, index);
        bool held = mouseWasDown_;
        void button(Rect r, int index) => icon(held && InRect(mouseX_, mouseY_, r) ? pressed : buttons, r, index);
        void text(List<Quad> bucket, string line, float x, float y, float scale) => text_.AppendText(bucket, line, x, y, scale);
        // Centred on @p r, smaller when a translation is wider than the button and a little more.
        void centred(List<Quad> bucket, string line, Rect r, float y, float scale)
        {
            float room = r.X1 - r.X0 + 36.0f;
            float width = TextMetrics.Width(line) * scale;
            float fitted = width > room && width > 0.0f ? scale * room / width : scale;
            text(bucket, line, (r.X0 + r.X1 - TextMetrics.Width(line) * fitted) * 0.5f, y + (scale - fitted) * kGlyphCellPx * 0.5f, fitted);
        }
        // @p paragraph broken into lines no wider than @p room at @p scale, from @p y down; the next line's y.
        float wrapped(List<Quad> bucket, string paragraph, float x, float y, float scale, float room, float step)
        {
            string line = "";
            for (int at = 0; at < paragraph.Length;)
            {
                int space = paragraph.IndexOf(' ', at);
                string word = space < 0 ? paragraph[at..] : paragraph[at..space];
                at = space < 0 ? paragraph.Length : space + 1;
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length != 0 && TextMetrics.Width(longer) * scale > room)
                {
                    text(bucket, line, x, y, scale);
                    y += step;
                    line = word;
                }
                else line = longer;
            }
            if (line.Length != 0)
            {
                text(bucket, line, x, y, scale);
                y += step;
            }
            return y;
        }

        device.BlendState = BlendState.NonPremultiplied;
        icon(panels, new Rect(10.0f, 10.0f, 590.0f, 470.0f), ScreenIcons.kPanel);
        if (naming_)
            for (int layer = 0; layer < 2; ++layer) icon(panels, NameRect(), ScreenIcons.kPanel); // the field being typed in
        icon(panels, new Rect(598.0f, 10.0f, 792.0f, 350.0f), ScreenIcons.kPanel);
        button(BackButtonRect(), ScreenIcons.kReturn);
        icon(restoreMode_ ? buttons : panels, BackupsRect(), restoreMode_ ? ScreenIcons.kBlank : ScreenIcons.kPanel);
        // Export and Import on a dark ground of their own: they lie over the title scene's logo.
        Rect ground = new(ExportRect().X0 - 8.0f, ExportRect().Y0 - 6.0f, ImportRect().X1 + 6.0f, DeleteGalaxyRect().Y1 + 6.0f);
        for (int layer = 0; layer < 3; ++layer) icon(panels, ground, ScreenIcons.kPanel);
        icon(held && InRect(mouseX_, mouseY_, ExportRect()) ? buttons : panels, ExportRect(),
            held && InRect(mouseX_, mouseY_, ExportRect()) ? ScreenIcons.kBlank : ScreenIcons.kPanel);
        icon(importMode_ ? buttons : panels, ImportRect(), importMode_ ? ScreenIcons.kBlank : ScreenIcons.kPanel);
        {
            bool lit = armedGalaxyDelete_ || (held && InRect(mouseX_, mouseY_, DeleteGalaxyRect()));
            icon(lit ? buttons : panels, DeleteGalaxyRect(), lit ? ScreenIcons.kBlank : ScreenIcons.kPanel);
        }
        int importPages = Std.Max(1, (imports_.Count + kImportRowsShown - 1) / kImportRowsShown);
        if (importMode_)
        {
            for (int i = 0; i < kImportRowsShown; ++i)
            {
                int index = importPage_ * kImportRowsShown + i;
                if (index >= imports_.Count) break;
                icon(armedImport_ == index ? buttons : panels, ImportRowRect(i), armedImport_ == index ? ScreenIcons.kBlank : ScreenIcons.kPanel);
                button(ImportDeleteRect(i), armedImportDelete_ == index ? ScreenIcons.kConfirm : ScreenIcons.kTrash);
            }
            if (importPages > 1)
            {
                button(ImportPrevRect(), ScreenIcons.kBlank);
                button(ImportNextRect(), ScreenIcons.kBlank);
            }
        }
        button(MainHubRect(), ScreenIcons.kBlank);
        button(BonusRect(), ScreenIcons.kBlank);
        for (int world = 1; world <= kGalaxyWorldCount && !naming_; ++world)
        {
            Rect r = WorldRect(world);
            if (world == selectedWorld_) icon(panels, new Rect(r.X0 - 6.0f, r.Y0 - 6.0f, r.X1 + 6.0f, r.Y1 + 22.0f), ScreenIcons.kPanel);
            button(r, ScreenIcons.kBlank);
        }
        for (int p = 0; p <= kGalaxyMissionsPerWorld && !naming_; ++p) button(PlaceRect(p), ScreenIcons.kBlank);
        var shown = Shown();
        if (!restoreMode_)
        {
            foreach (var s in shown)
                if (Exists(s.Mission) && (!naming_ || s.Mission == 1 || s.Mission == kGalaxyBonusMission))
                button(DeleteRect(s.Rect), armedDelete_ == s.Mission ? ScreenIcons.kConfirm : ScreenIcons.kTrash);
        }
        // While naming, the keyboard lies over the worlds and the places, on a dark ground.
        List<Quad> keyGround = [], keys = [];
        if (naming_)
        {
            Rect area = KeyboardRect();
            for (int layer = 0; layer < 4; ++layer)
                icon(keyGround, new Rect(area.X0 - 8.0f, area.Y0 - 8.0f, area.X1 + 8.0f, area.Y1 + 8.0f), ScreenIcons.kPanel);
            for (int i = 0; i < keyboard_.Keys.Count; ++i)
            {
                var key = keyboard_.Keys[i];
                bool lit = (held && keyboardKey_ == (int)i) ||
                    (key.Kind == ScreenKeyboard.Kind.Shift && keyboard_.Shifted);
                icon(lit ? pressed : keys, key.Rect, ScreenIcons.kBlank);
            }
        }
        // The arrows' choice: lit over the button, a little larger.
        List<Quad> focus = [];
        if (focus_ is { } chosen) icon(focus, chosen.Grown(4.0f), ScreenIcons.kBlank);
        pad_.Flush(device, panels, viewportWidth, viewportHeight, ScreenIcons.kPanelOpacity);
        pad_.Flush(device, buttons, viewportWidth, viewportHeight, 1.0f);
        pad_.Flush(device, keyGround, viewportWidth, viewportHeight, ScreenIcons.kPanelOpacity);
        pad_.Flush(device, keys, viewportWidth, viewportHeight, 1.0f);
        pad_.Flush(device, pressed, viewportWidth, viewportHeight, ScreenIcons.kPressedOpacity);
        pad_.Flush(device, focus, viewportWidth, viewportHeight, ScreenIcons.kPressedOpacity);

        string player = TrFormat(" - Player {0}", ((char)('A' + gamerSlot_)).ToString());
        if (naming_)
            text(labels, TrFormat("Name: {0}", nameDraft_ + "_"), 22.0f, 18.0f, 0.6f);
        else if (name_.Length == 0)
        {
            string title = Tr("Galaxy") + player;
            text(labels, title, 22.0f, 18.0f, 0.6f);
            text(faint, Tr("(click: name it)"), 22.0f + TextMetrics.Width(title) * 0.6f + 8.0f, 24.0f, 0.36f);
        }
        else
            text(labels, name_ + player, 22.0f, 18.0f, 0.6f);
        void place(Rect r, int mission, string face, string caption)
        {
            bool there = Exists(mission);
            var bucket = there ? labels : faint;
            centred(bucket, face, r, (r.Y0 + r.Y1 - kGlyphCellPx * 0.6f) * 0.5f, 0.6f);
            if (restoreMode_)
            {
                bool has = Backups(mission) > 0;
                centred(has ? labels : faint, has ? Tr("Restore") : Tr("No backup"), r, r.Y1 + 3.0f, 0.4f);
                return;
            }
            centred(bucket, !there ? Tr("New") : armedDelete_ == mission ? Tr("Delete?") : caption, r, r.Y1 + 3.0f,
                0.4f);
        }
        place(MainHubRect(), 1, Tr("Hub"), Tr("Main hub"));
        place(BonusRect(), kGalaxyBonusMission, "199", Tr("Bonus"));
        if (naming_)
        {
            foreach (var key in keyboard_.Keys)
            {
                string face = keyboard_.Label(key);
                float scale = face.Length == 1 ? 0.6f : 0.42f;
                centred(labels, face, key.Rect, (key.Rect.Y0 + key.Rect.Y1 - kGlyphCellPx * scale) * 0.5f, scale);
            }
        }
        else
        {
            text(labels, Tr("Worlds (a click selects one)"), 22.0f, 146.0f, 0.45f);
            for (int world = 1; world <= kGalaxyWorldCount; ++world)
            {
                Rect r = WorldRect(world);
                var bucket = WorldHasAny(world) ? labels : faint;
                string number = Number(world);
                centred(bucket, number, r, (r.Y0 + r.Y1 - kGlyphCellPx * 0.8f) * 0.5f, 0.8f);
                centred(bucket, TrFormat("World {0}", number), r, r.Y1 + 3.0f, 0.38f);
            }
            text(labels, TrFormat("World {0}: its hub and missions", Number(selectedWorld_)), 22.0f, 340.0f,
                0.45f);
            for (int p = 0; p <= kGalaxyMissionsPerWorld; ++p)
            {
                int mission = selectedWorld_ * 10 + p;
                string number = Number(p);
                place(PlaceRect(p), mission, p == 0 ? Tr("Hub") : number,
                    p == 0 ? TrFormat("Hub {0}", Number(mission)) : Number(mission));
            }
        }
        // The help beside the worlds, its paragraphs broken into the column's lines (a translation's
        // words fall where they fall).
        string[] help =
        [
            TrMark("Your own galaxy, played from the main menu's Galaxy button."),
            "",
            TrMark("Main hub: world signs 1-14 lead to the worlds."),
            TrMark("World hub: mission signs 1-8, a door beside each but the first opens when the one before is won; " +
                "the golden key ends the world. The return sign leads back."),
            TrMark("Faint: not made yet; a click makes it. The bin deletes (two clicks); Backups brings it back."),
        ];
        if (importMode_)
        {
            text(labels, Tr("Import a galaxy"), 606.0f, 18.0f, 0.45f);
            if (imports_.Count == 0)
                wrapped(faint, Tr("No .galaxy file to import yet."), 606.0f, 54.0f, 0.36f, 180.0f, 19.0f);
            for (int i = 0; i < kImportRowsShown; ++i)
            {
                int index = importPage_ * kImportRowsShown + i;
                if (index >= imports_.Count) break;
                Rect row = ImportRowRect(i);
                string packName = importNames_[index];
                string name = armedImport_ == index         ? Tr("Replace? Click again")
                    : armedImportDelete_ == index ? Tr("Delete? Its bin again")
                    : packName.Length != 0           ? packName
                    : Path.GetFileNameWithoutExtension(imports_[index]);
                while (name.Length != 0 && TextMetrics.Width(name) * 0.36f > row.X1 - row.X0 - 40.0f) name = TextMetrics.PopBack(name);
                text(labels, name, row.X0 + 6.0f, (row.Y0 + row.Y1 - kGlyphCellPx * 0.36f) * 0.5f, 0.36f);
            }
            if (importPages > 1)
            {
                float mid = (ImportPrevRect().Y0 + ImportPrevRect().Y1 - kGlyphCellPx * 0.5f) * 0.5f;
                centred(importPage_ > 0 ? labels : faint, "<", ImportPrevRect(), mid, 0.5f);
                centred(importPage_ + 1 < importPages ? labels : faint, ">", ImportNextRect(), mid, 0.5f);
                centred(labels, Number(importPage_ + 1) + " / " + Number(importPages),
                    new Rect(ImportPrevRect().X1, ImportPrevRect().Y0, ImportNextRect().X0, ImportNextRect().Y1),
                    (ImportPrevRect().Y0 + ImportPrevRect().Y1 - kGlyphCellPx * 0.4f) * 0.5f, 0.4f);
            }
        }
        else
        {
            float y = 20.0f;
            foreach (string paragraph in help)
                y = paragraph.Length == 0 ? y + 19.0f : wrapped(labels, Tr(paragraph), 606.0f, y, 0.36f, 180.0f, 19.0f);
        }
        foreach (var (rect, caption) in new[] { (ExportRect(), Tr("Export")), (ImportRect(), Tr("Import")) })
            centred(labels, caption, rect, (rect.Y0 + rect.Y1 - kGlyphCellPx * 0.45f) * 0.5f, 0.45f);
        centred(labels, Tr("Backups"), BackupsRect(), (BackupsRect().Y0 + BackupsRect().Y1 - kGlyphCellPx * 0.4f) * 0.5f,
            0.4f);
        centred(labels, armedGalaxyDelete_ ? Tr("Delete all? Again") : Tr("Delete galaxy"), DeleteGalaxyRect(),
            (DeleteGalaxyRect().Y0 + DeleteGalaxyRect().Y1 - kGlyphCellPx * 0.4f) * 0.5f, 0.4f);
        if (message_.Length != 0) text(labels, message_, 22.0f, 446.0f, 0.4f);
        text_.Flush(device, labels, viewportWidth, viewportHeight, 1.0f);
        text_.Flush(device, faint, viewportWidth, viewportHeight, ScreenIcons.kFaintOpacity);
        device.BlendState = BlendState.Opaque;
    }

    private static bool DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        text_?.Dispose();
        pad_?.Dispose();
    }
}
