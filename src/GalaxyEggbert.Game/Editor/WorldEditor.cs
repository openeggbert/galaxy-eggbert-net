using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Def;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Editor;

public enum TargetKind { Block, Object, BigDecor, PlayerStart }

/// <summary>What an edit would act on: the thing in the red box.</summary>
public sealed record EditTarget(TargetKind Kind, ushort X, ushort Y, ushort Z, PlayerStartColor Color = PlayerStartColor.Yellow);

/// <summary>What the editor's keys and buttons ask for, one bit each.</summary>
[Flags]
public enum EditorKey : uint
{
    Left = 1u << 0, Middle = 1u << 1, Enter = 1u << 2, Undo = 1u << 3, Redo = 1u << 4, Box = 1u << 5, Escape = 1u << 6, Select = 1u << 7,
    Target = 1u << 8, CycleField = 1u << 9, IncreaseField = 1u << 10, DecreaseField = 1u << 11, DeleteObject = 1u << 12,
    SkyPrevious = 1u << 13, SkyNext = 1u << 14, Ctrl = 1u << 15, MusicNext = 1u << 16, Turn = 1u << 17, Variant = 1u << 18, Help = 1u << 19,
    Copy = 1u << 20, Paste = 1u << 21, ClipTurn = 1u << 22, ClipMirror = 1u << 23, Place = 1u << 24, Stop = 1u << 25,
}

/// <summary>The world editor in the game: flying round the world, placing and removing, turning, box fill, copying, undo, saving.</summary>
public sealed class WorldEditor
{
    private static readonly (Keys Key, EditorKey Editor)[] kKeys =
    [
        (Keys.Enter, EditorKey.Enter), (Keys.U, EditorKey.Undo), (Keys.R, EditorKey.Redo), (Keys.F, EditorKey.Box),
        (Keys.Escape, EditorKey.Escape), (Keys.G, EditorKey.Select), (Keys.T, EditorKey.Target), (Keys.Tab, EditorKey.CycleField),
        (Keys.OemPlus, EditorKey.IncreaseField), (Keys.OemMinus, EditorKey.DecreaseField), (Keys.Delete, EditorKey.DeleteObject),
        (Keys.M, EditorKey.MusicNext), (Keys.O, EditorKey.Turn), (Keys.V, EditorKey.Variant), (Keys.H, EditorKey.Help),
        (Keys.C, EditorKey.Copy), (Keys.P, EditorKey.Paste), (Keys.Q, EditorKey.ClipTurn), (Keys.X, EditorKey.ClipMirror),
        (Keys.Space, EditorKey.Place), (Keys.F10, EditorKey.Stop),
    ];

    private static readonly string[] kHelp =
    [
        TrMark("LEFT CLICK/PLACE: cyan preview   DEL/MIDDLE: remove red selection"),
        TrMark("Click the block just placed again: its next variant"),
        TrMark("V: next variant of the aimed block   CTRL+click: no cycling"),
        TrMark("O: turn the aimed tile, model, object or decor"),
        TrMark("Lift or creature: place it, then click where it goes"),
        TrMark("G: pick object/Blupi start  T: object end  TAB +/-: values  DEL: remove"),
        TrMark("F: box fill  ESC: cancel  U/R: undo/redo  ENTER: save"),
        TrMark("C C: copy a box (two corners)  P: paste it  Q: turn  X: mirror"),
        TrMark("M: music  ARROWS: background  RMB: look  WASD: fly  CTRL: up  SHIFT/Z: down"),
        TrMark("SPACE/PLACE: place   SHIFT + NUMPAD: extend a 3D selection"),
        TrMark("NUMPAD: fixed coordinate  NUMPAD5: aim again  H: hide keys"),
    ];

    private static readonly Color kAxisX = new(235, 70, 60), kAxisY = new(70, 215, 95), kAxisZ = new(70, 135, 250);

    private EditorKey held_, heldBefore_;
    private EditorPalette.UpdateResult palettePress_ = new();

    private static bool Taken(ref bool request)
    {
        bool taken = request;
        request = false;
        return taken;
    }

    private static string Taken(ref string request)
    {
        string taken = request;
        request = "";
        return taken;
    }

    private static float MaxOf(float a, float b, float c, float d = float.MinValue) => Std.Max(Std.Max(a, b), Std.Max(c, d));
    private int NextRandom() => (int)(autoTileRandom_.Next() & 0x7fffffff);

    private static GridRaycastHit RaycastWorld(World world, float originX, float originY, float originZ, float dirX, float dirY, float dirZ,
        float maxDistance) => GridRaycast.RaycastGrid(world.BlocksPerAxis, originX, originY, originZ, dirX, dirY, dirZ, maxDistance,
        (x, y, z) => !world.GetBlock(x, y, z).IsAir);

    private static bool IsLiftType(ObjectType type) => type is ObjectType.ObjectType1 or ObjectType.ObjectType47 or ObjectType.ObjectType48;

    /// <summary>A lift's ticks per cell and its rests by the palette's entry (its button's picture): slow, normal, fast, fast up and
    /// slow back, and the conveyor lift as the normal one.</summary>
    private static (float Advance, float Recede, float Pause)? LiftPreset(ObjectType type, int buttonIcon) =>
        !IsLiftType(type) ? null : buttonIcon switch
        {
            21 => (20.0f, 20.0f, 20.0f),
            20 or 121 => (10.0f, 10.0f, 10.0f),
            19 => (6.0f, 6.0f, 3.0f),
            28 => (5.0f, 22.0f, 2.0f),
            _ => null,
        };
    // The palette (scripted checks select from it as a click would).
    public EditorPalette Palette() { return palette_; }

    public bool IsBrowsing() { return browsing_; }

    // The galaxy screen takes typed keys while its name is being typed (GalaxyBrowserScreen).
    public bool WantsText() { return browsing_ && galaxyView_ && galaxyScreen_.Naming(); }
    // The browsing screen's buttons for the arrows (FocusNavigator), and the one chosen.
    public List<Rect> BrowserFocusTargets()
    {
        return galaxyView_ ? galaxyScreen_.FocusTargets() : browserScreen_.FocusTargets();
    }
    public void SetBrowserFocus(Rect? rect)
    {
        galaxyScreen_.SetFocusHighlight(galaxyView_ ? rect : null);
        browserScreen_.SetFocusHighlight(galaxyView_ ? null : rect);
    }
    public bool InGalaxyView() { return galaxyView_; }
    public void TypeKey(Keys key, bool shift) { galaxyScreen_.TypeKey(key, shift); }
    public bool ShowsGalaxy() { return galaxyView_; }
    public void ShowSlots() { galaxyView_ = false; }

    // The copy C made (ED-0010), nullptr before one; whether P's pasting is on.
    public Clipboard? CurrentClipboard()
    {
        return clipboard_;
    }
    public bool IsPasting() { return pasting_; }

    // One request the browser screen made this frame -- the caller
    // (GalaxyEggbertGame) still owns actually loading/creating the
    // .vwr file (this class has no WorldRuntime access), matching
    // this project's existing "pending signal consumed by the owning
    // class" idiom (see InteractionSystem's own class comment).
    public struct BrowserRequest()
    {
        public bool ShouldOpen = false;
        public string OpenPath = "";
        /// <summary>A new world in the empty place CreatePath.</summary>
        public bool ShouldCreateNew = false;
        public string CreatePath = "";
        /// <summary>A galaxy world: its mission; 0 a slot's.</summary>
        public int GalaxyMission = 0;
        /// <summary>Another galaxy replaced the player's: its progress starts over.</summary>
        public bool GalaxyImported = false;
        public bool ShouldReturnToMenu = false;
    }

    // Called once the caller has actually loaded/created the requested
    // world -- leaves browsing mode so the next frame's Update()/Draw()
    // dispatch (IsBrowsing() now false) drives real editing instead.
    public void ExitBrowser() { browsing_ = false; }

    // Sets the path used by keyboard save and play-test.
    public void SetWorldPath(string path)
    {
        worldPath_ = path;
        saveError_ = "";
    }

    // A line for the browser screen on show (the slots' or the galaxy's), e.g. why a new world
    // could not be created.
    public void ShowBrowserMessage(string message)
    {
        if (galaxyView_)
            galaxyScreen_.SetMessage(message);
        else
            browserScreen_.SetMessage(message);
    }

    // The path currently being edited (plan.md EDITOR-108) -- read by
    // GalaxyEggbertGame after ConsumePlayTestRequested() fires, to
    // know which file to load for the play-test session.
    public string GetWorldPath() { return worldPath_; }

    public bool InOutsideSession() { return outsideSession_; }
    public bool ConsumeLeaveRequested() { return Taken(ref leaveRequested_); }

    // The thumbnail a save asks for (ED-0013): the file the caller writes the editor's view to
    // after drawing this frame (CustomWorldStorage ThumbnailPath), once; empty when none.
    public string ConsumeThumbnailRequest()
    {
        return Taken(ref thumbnailRequest_);
    }

    
    // The point the last Update() aimed the camera at (one unit ahead of
    // it): the camera's view is XNA's CreateLookAt of its position and
    // this point.
    public Vector3 CameraTarget()
    {
        return cameraTarget_;
    }


    // H shows the editor's keys (helpVisible_).
    private bool helpVisible_ = false;
    private bool extendedSelection_ = false;
    private int selectionAnchorX_ = 0, selectionAnchorY_ = 0, selectionAnchorZ_ = 0;
    // A moving object (a lift, a creature on a patrol) just placed waits for its end: the next
    // click elsewhere sets it, a click on it again leaves it still (the original editor's
    // m_liftEnd, decdesign.cpp:479-506; OR-0072, owner 2026-11-04: placing a moving platform
    // seemed impossible, its end was only on the G and T keys).
    private (ushort X, ushort Y, ushort Z)? pendingEnd_;

    private float camX_ = 50.0f;
    private float camY_ = 15.0f;
    private float camZ_ = 50.0f;
    private Vector3 cameraTarget_;
    private float yaw_ = 0.0f;   // radians; matches BlupiController's own convention:
    // forward = (sin(yaw), -cos(yaw)) in the XZ plane, yaw 0 = facing -Z.
    private float pitch_ = -0.35f; // radians, negative = looking down toward the terrain
    private float flySpeed_ = 15.0f; // units/second

    private bool mouseLookHeldLastFrame_ = false;
    private readonly MouseLook mouseLook_ = new();
    private int lastScrollWheelValue_ = 0;
    private bool hasLastScrollWheelValue_ = false;

    private EditorHighlightRenderer highlightRenderer_ = new();
    private bool hasHighlight_ = false;
    // A fresh custom world has no solid voxels for the DDA raycast to
    // hit. In that case Update() projects the aim ray onto y=0 and
    // exposes that valid first-placement cell through hasHighlight_,
    // while this flag preserves whether middle-click may remove a real
    // hit voxel.
    private bool hasRaycastHit_ = false;
    // What the aim ray last found, kept so a cursor resting on the editor's UI (PLACE, the
    // offset buttons) still places at the last cell aimed in the view.
    private enum AimKind : int { None, Voxel, Ground }
    private AimKind aimKind_ = AimKind.None;
    private int aimCellX_ = 0;
    private int aimCellY_ = 0;
    private int aimCellZ_ = 0;
    private int aimNormalX_ = 0;
    private int aimNormalY_ = 0;
    private int aimNormalZ_ = 0;
    private float highlightX_ = 0.0f;
    private float highlightY_ = 0.0f;
    private float highlightZ_ = 0.0f;
    // Raw-grid cell hit by the current ray, retained for removal and
    // box-fill. Placement uses placementCell* below.
    private ushort hitCellX_ = 0;
    private ushort hitCellY_ = 0;
    private ushort hitCellZ_ = 0;

    // The ray supplies a base adjacent cell. The author can move the
    // pending placement from that base with NumPad 4/6 (X), 8/2 (Z),
    // and 7/9 (Y), or with the matching on-screen X/Y/Z touch buttons;
    // NumPad 5 resets it. Keeping base and resulting cell separate
    // makes preview, mouse/touch placement and box-fill use exactly the
    // same destination.
    private int placementOffsetX_ = 0;
    private int placementOffsetY_ = 0;
    private int placementOffsetZ_ = 0;
    private ushort placementCellX_ = 0;
    private ushort placementCellY_ = 0;
    private ushort placementCellZ_ = 0;
    private bool placementOffsetKeyHeldLastFrame_ = false;
    private bool manualPlacement_ = false;

    private bool needsPresentationRebuild_ = false;
    private bool playTestRequested_ = false;

    // Unsaved changes make the visible Stop action require confirmation.
    private bool dirty_ = false;
    private bool stopConfirmArmed_ = false;

    // Centralizes the state changed by every undoable world mutation.
    private void MarkMutated()
    {
        needsPresentationRebuild_ = true;
        dirty_ = true;
        stopConfirmArmed_ = false;
    }

    private EditCommandStack commandStack_ = new();
    private EditorPalette palette_ = new();
    private ObjectPathRenderer pathEndpoints_ = new();
    private DebugDraw worldAxes_ = new(); // the world's bounds, X red, Y green, Z blue
    private VariantCycler variants_ = new(); // the original's variant families (ED-0001)
    private readonly VariantCycler bigDecorVariants_ = new(EditorVariants.BigDecorVariantFamilies); // ED-0006
    // The auto-tiler's dice (AutoTile.hpp: the original's random twins of a variant).
    private readonly MinstdRand autoTileRandom_ = new(20261102u);

    // Box-fill tool (plan.md EDITOR-105); the same box copies when C started it (ED-0010).
    private bool boxFirstCornerPlaced_ = false;
    private bool boxForCopy_ = false;
    private Clipboard? clipboard_ = null; // kept across the worlds opened in one session
    private bool pasting_ = false;
    private ushort boxCorner0X_ = 0;
    private ushort boxCorner0Y_ = 0;
    private ushort boxCorner0Z_ = 0;
    // Render-space box bounds for Draw() to show, recomputed each
    // Update() call while boxFirstCornerPlaced_ is true.
    private bool showingBox_ = false;
    private float boxMinRenderX_ = 0.0f, boxMinRenderY_ = 0.0f, boxMinRenderZ_ = 0.0f;
    private float boxMaxRenderX_ = 0.0f, boxMaxRenderY_ = 0.0f, boxMaxRenderZ_ = 0.0f;

    // MoveObject select/edit tool (plan.md EDITOR-110). selectedObject_
    // mirrors the record actually stored in the world -- kept in sync
    // across edits so each new edit's undo command captures a correct
    // "before" state, and re-synced from the world after any Undo/Redo
    // (RefreshSelectedObjectAfterHistoryChange()) so undoing/redoing an
    // edit doesn't leave this stale. selectedAnchor* is
    // floor(selectedObject_.posStart*) -- this milestone never moves
    // posStart, so the anchor cell never changes once selected.
    private bool hasSelectedObject_ = false;
    private PlayerStartColor? selectedPlayerStart_ = null;
    private MoveObjectRecord selectedObject_ = new();
    private ushort selectedAnchorX_ = 0;
    private ushort selectedAnchorY_ = 0;
    private ushort selectedAnchorZ_ = 0;
    // Render-space position for Draw()'s selection highlight -- set
    // once at selection time (see selectedAnchor*'s own comment for why
    // that's safe to cache).
    private EditorHighlightRenderer selectionHighlightRenderer_ = new();

    // Which field Tab cycles through and OemPlus/OemMinus adjust --
    // order matches MoveObjectRecord's own declared field order. Not the
    // record's speed: since D43 every patrol keeps its authored ticks and
    // nothing reads speed (it stays in the record for the file format).
    private enum EditableField : int
    {
        StepAdvanceTicks,
        StepRecedeTicks,
        TimeStopStartTicks,
        TimeStopEndTicks,
    }
    private const int kEditableFieldCount = 4;
    private EditableField activeField_ = EditableField.StepAdvanceTicks;


    private string worldPath_ = "";
    // The world backed up since it was opened from the browser (ED-0011): its first save keeps
    // the file as it was (CustomWorldStorage BackUpWorld), the next ones of that visit do not.
    private string backedUpPath_ = "";
    private string thumbnailRequest_ = "";

    // Why the last save of this world failed; empty once a save succeeds.
    private string saveError_ = "";

    private bool browsing_ = true;
    private int gamerSlot_ = 0;
    private EditorBrowserScreen browserScreen_ = new();
    private GalaxyBrowserScreen galaxyScreen_ = new();
    private bool galaxyView_ = false; // the browser shows the galaxy (it opens there again after a visit)
    private bool outsideSession_ = false;
    private bool leaveRequested_ = false;
    private string outsideBackupDir_ = "";
    private string outsideCopyDir_ = ""; // each save copied there too (BeginOutsideSession)

    private const float kObjectTicksStep = 5.0f;

    // Enters the browser and rescans the selected gamer's custom worlds.
    public void EnterBrowser(int gamerSlot)
    {
        gamerSlot_ = gamerSlot;
        browsing_ = true;
        // The showcase world fills an empty slot 1 once per gamer (owner,
        // 2026-10-25; CustomWorldStorage::SeedShowcaseSlot()).
        CustomWorldStorage.SeedShowcaseSlot(gamerSlot, "worlds3d/world999.vwr");
        // The gallery of everything drawn (OR-0044) in the next free slot, kept current.
        CustomWorldStorage.SeedGallerySlot(gamerSlot, "worlds3d/world998.vwr");
        browserScreen_.ResetMode();
        browserScreen_.Refresh(gamerSlot);
        galaxyScreen_.Refresh(gamerSlot);
        backedUpPath_ = ""; // the next save of a world opened from here backs it up first
    }

    // The browser on the gamer's galaxy (the menu's Galaxy button before it has a main hub).
    public void ShowGalaxy()
    {
        galaxyView_ = true;
        galaxyScreen_.Refresh(gamerSlot_);
    }

    // Drives the browser screen while IsBrowsing() is true -- no World
    // needed (there isn't one loaded yet).
    public BrowserRequest UpdateBrowsing(MouseState mouse, int viewportWidth, int viewportHeight, bool backPressed = false)
    {
        BrowserRequest request = new();
        if (galaxyView_)
        {
            var galaxy = galaxyScreen_.Update(mouse, backPressed);
            request.GalaxyImported = galaxy.Imported || galaxy.Deleted;
            if (galaxy.Action == GalaxyBrowserScreen.Action.Back)
            {
                galaxyView_ = false; // back to the slots
                browserScreen_.Refresh(gamerSlot_);
                browserScreen_.SyncBackKey(backPressed);
            }
            else if (galaxy.Action == GalaxyBrowserScreen.Action.Open)
            {
                request.ShouldOpen = true;
                request.OpenPath = galaxy.Path;
                request.GalaxyMission = galaxy.Mission;
            }
            else if (galaxy.Action == GalaxyBrowserScreen.Action.New)
            {
                request.ShouldCreateNew = true;
                request.CreatePath = galaxy.Path;
                request.GalaxyMission = galaxy.Mission;
            }
            return request;
        }
        var result =
            browserScreen_.Update(mouse, backPressed);
        if (result.Action == EditorBrowserScreen.Action.Open)
        {
            request.ShouldOpen = true;
            request.OpenPath = result.Path;
        }
        else if (result.Action == EditorBrowserScreen.Action.New)
        {
            request.ShouldCreateNew = true;
            request.CreatePath = result.Path;
        }
        else if (result.Action == EditorBrowserScreen.Action.Back)
        {
            request.ShouldReturnToMenu = true;
        }
        else if (result.Action == EditorBrowserScreen.Action.Galaxy)
        {
            ShowGalaxy();
        }
        return request;
    }

    public void DrawBrowsing(GraphicsDevice device, int viewportWidth, int viewportHeight)
    {
        if (galaxyView_)
            galaxyScreen_.Draw(device, viewportWidth, viewportHeight);
        else
            browserScreen_.Draw(device, viewportWidth, viewportHeight);
    }

    // Called once when entering editing (after ExitBrowser(); the old F9 debug entry is gone:
    // F9 and F10 are CNA's own, its debug context loss and restore, UB-013) -- resets the free-fly
    // camera to a sensible starting point/orientation above the loaded
    // world.
    public void EnterEditing(float startX, float startY, float startZ)
    {
        browsing_ = false;
        camX_ = startX;
        camY_ = startY;
        camZ_ = startZ;
        yaw_ = 0.0f;
        pitch_ = -0.35f;
        mouseLookHeldLastFrame_ = false;
        hasLastScrollWheelValue_ = false;
        hasHighlight_ = false;
        hasRaycastHit_ = false;
        aimKind_ = AimKind.None;
        placementOffsetX_ = placementOffsetY_ = placementOffsetZ_ = 0;
        placementOffsetKeyHeldLastFrame_ = false;
        manualPlacement_ = false;
        highlightRenderer_.Hide();
        commandStack_ = new EditCommandStack();
        boxFirstCornerPlaced_ = false;
        boxForCopy_ = false;
        pasting_ = false;
        showingBox_ = false;
        playTestRequested_ = false;
        hasSelectedObject_ = false;
        selectedPlayerStart_ = null;
        selectionHighlightRenderer_.Hide();
        dirty_ = false;
        stopConfirmArmed_ = false;
        heldBefore_ &= ~(EditorKey.Place | EditorKey.Stop);
        extendedSelection_ = false;
    }

    // Updates one editor frame. RMB looks, WASD/Ctrl/Z fly and the
    // wheel zooms. Left click or PLACE creates the selected block or
    // object at the red preview; middle click removes a block. NumPad
    // 4/6, 7/9 and 8/2 move the preview on X/Y/Z; NumPad 5 resets it.
    // Enter saves, U/R undo/redo, F/Escape starts/cancels box fill,
    // arrows select a background, and G/T/Tab/+/-/Delete edit objects.
    // Palette presses are consumed before world editing. The visible
    // Stop sign returns to the browser, with a second press required
    // while unsaved changes exist; the dice saves and starts play-test.
    public void Update(KeyboardState keyboard, MouseState mouse, float dt, int viewportWidth, int viewportHeight, Camera camera, World world, EditorNavigation navigation = default)
    {
        Vector3 forward = UpdateCamera(keyboard, mouse, dt, camera, navigation);
        palette_.SetSelectedSkyRegion(world.SkyRegion);
        palette_.SetSelectedMusicTrack(world.MusicTrack);
        EditorPalette.UpdateResult paletteResult =
            palette_.Update(mouse, viewportWidth, viewportHeight, dt);
        if (paletteResult.Picked) selectedPlayerStart_ = null;
        bool placementOffsetKeyHeld =
            UpdatePlacementOffset(keyboard, paletteResult.Action);
        // Aim through the cursor; over the palette or the PLACE/offset buttons keep the last aim
        // (the centre aims when there is none yet, e.g. a touch that began on a button).
        bool looking =
            mouse.RightButton == ButtonState.Pressed;
        if (!navigation.KeepAim && !manualPlacement_ &&
            (looking || !palette_.IsPointerOverControl(mouse, viewportWidth, viewportHeight)))
        {
            AimAt(world, navigation.CenteredAim ? forward : AimDirection(forward, mouse, viewportWidth, viewportHeight, camera));
        }
        else if (aimKind_ == AimKind.None)
        {
            AimAt(world, forward);
        }
        UpdatePlacementPreview(world);

        ReadFrameInput(keyboard, mouse);
        if (Pressed(EditorKey.Stop)) paletteResult.Action = PaletteAction.Stop;
        palettePress_ = paletteResult;
        UpdateBoxPreview(world);
        if (!HandleExtendedSelection(world) &&
            !HandleClipboard(world) &&
            !HandlePlacement(world) &&
            !HandleRemoval(world) &&
            !HandleSessionAndHistory(world) &&
            !HandleBoxFill(world) &&
            !HandleSkyRegion(world) &&
            !HandleMusic(world) &&
            !HandleTurn(world) &&
            !HandleVariant(world))
        {
            HandleObjectEditing(camera, viewportWidth, viewportHeight, world);
        }
        palette_.SetSelectedSkyRegion(world.SkyRegion);
        if (Pressed(EditorKey.Help)) helpVisible_ = !helpVisible_;
        heldBefore_ = held_;
        placementOffsetKeyHeldLastFrame_ = placementOffsetKeyHeld;
    }

    // Returns @p record with activeField_'s value nudged by @p sign
    // (+1.0f/-1.0f), clamped to a sane floor -- or std::nullopt if the
    // clamp left the field unchanged (so Update() can skip pushing a
    // no-op undo entry, same "don't record a no-op" convention the
    // box-fill tool already follows).
    private MoveObjectRecord? ApplyActiveFieldDelta(MoveObjectRecord record, float sign)
    {
        MoveObjectRecord updated = record;
        switch (activeField_)
        {
            case EditableField.StepAdvanceTicks:
            {
                float value = Std.Max(
                    0.0f, record.StepAdvanceTicks + sign * kObjectTicksStep);
                if (value == record.StepAdvanceTicks) return null;
                updated.StepAdvanceTicks = value;
                break;
            }
            case EditableField.StepRecedeTicks:
            {
                float value = Std.Max(
                    0.0f, record.StepRecedeTicks + sign * kObjectTicksStep);
                if (value == record.StepRecedeTicks) return null;
                updated.StepRecedeTicks = value;
                break;
            }
            case EditableField.TimeStopStartTicks:
            {
                float value = Std.Max(
                    0.0f, record.TimeStopStartTicks + sign * kObjectTicksStep);
                if (value == record.TimeStopStartTicks) return null;
                updated.TimeStopStartTicks = value;
                break;
            }
            case EditableField.TimeStopEndTicks:
            {
                float value = Std.Max(
                    0.0f, record.TimeStopEndTicks + sign * kObjectTicksStep);
                if (value == record.TimeStopEndTicks) return null;
                updated.TimeStopEndTicks = value;
                break;
            }
        }
        return updated;
    }

    // Re-reads whichever MoveObjectRecord is now anchored at
    // selectedAnchorX/Y/Z_ from @p world and refreshes selectedObject_
    // (or clears hasSelectedObject_ if the anchor is empty, e.g. an
    // undone placement) -- called after every successful Undo()/Redo()
    // so a later G/T/Tab/OemPlus/OemMinus edit's "before" state can't
    // go stale relative to the world it's actually about to mutate.
    private void RefreshSelectedObjectAfterHistoryChange(World world)
    {
        if (selectedPlayerStart_ is { } chosen && PlayerStarts.Find(world, chosen) == null) selectedPlayerStart_ = null;
        if (!hasSelectedObject_)
        {
            return;
        }
        var refreshed = FindMoveObjectAt(
            world, selectedAnchorX_, selectedAnchorY_, selectedAnchorZ_);
        if (refreshed != null)
        {
            selectedObject_ = refreshed.Value;
        }
        else
        {
            hasSelectedObject_ = false;
        }
    }

    // True exactly once, right after an Update() call that placed or
    // removed a block -- the caller (GalaxyEggbertGame) should
    // respond by calling its own RebuildWorldPresentation(), the same
    // "rebuild the whole mesh on change" convention TerrainRenderer
    // already uses for LoadMission(). Clears back to false once read,
    // same "*ThisFrame()"/"Consume*()" idiom already established by
    // InteractionSystem/BlupiController.
    public bool ConsumeNeedsPresentationRebuild()
    {
        bool result = needsPresentationRebuild_;
        needsPresentationRebuild_ = false;
        return result;
    }

    // A session on a world opened from outside the browser (the xnjttjpo cheat, BD-0118: a
    // campaign or galaxy mission being played). Its Stop does not open the browser: it raises
    // ConsumeLeaveRequested() for the caller, which goes back to the mission. Saves back the
    // file up into @p backupDir (empty: beside it, as the browser's worlds) and take no
    // thumbnail (a shipped world's folder holds none). Each save is also copied into
    // @p keepCopyIn when it is given (the web build's CampaignEditsDir()). EndOutsideSession()
    // ends it.
    public void BeginOutsideSession(string backupDir, string keepCopyIn = "")
    {
        outsideSession_ = true;
        leaveRequested_ = false;
        outsideBackupDir_ = backupDir;
        outsideCopyDir_ = keepCopyIn;
        backedUpPath_ = ""; // its first save keeps the world as it was
    }

    public void EndOutsideSession()
    {
        outsideSession_ = false;
        leaveRequested_ = false;
        outsideBackupDir_ = "";
        outsideCopyDir_ = "";
        backedUpPath_ = "";
    }

    // Consumes the request raised by the dice button after it saves -- once the save's thumbnail
    // was taken (a frame later), so that it shows the world, not the play-test.
    public bool ConsumePlayTestRequested()
    {
        if (thumbnailRequest_.Length != 0)
        {
            return false; // the save's thumbnail first
        }
        bool result = playTestRequested_;
        playTestRequested_ = false;
        return result;
    }

    // What the editor draws in the world, depth-tested against it: the objects' path ends (the 1 and
    // 2 cubes), the cell under the cursor or the box, the red selection's box. Drawn with the world,
    // into its target (with the 3D effects the world goes into one of its own, its depth there).
    public void DrawWorldOverlays(GraphicsDevice device, Camera camera, World world)
    {
        // The world's axes on its bounds; the path ends depth-tested; the cursor's cell and the
        // selection's box over everything, as when they were drawn after the HUD had turned the depth
        // test off.
        DrawWorldAxes(device, camera, world);
        pathEndpoints_.Draw(device,camera,world);
        device.DepthStencilState = DepthStencilState.None;
        var target = CurrentEditTarget(world);
        bool sameCell = target != null && target.X == placementCellX_ && target.Y == placementCellY_ && target.Z == placementCellZ_;
        if (showingBox_)
        {
            highlightRenderer_.ShowBox(
                device, boxMinRenderX_, boxMinRenderY_, boxMinRenderZ_,
                boxMaxRenderX_, boxMaxRenderY_, boxMaxRenderZ_);
            highlightRenderer_.Draw(device, camera);
        }
        else if (hasHighlight_ && !sameCell)
        {
            highlightRenderer_.ShowCell(device, highlightX_, highlightY_, highlightZ_);
            highlightRenderer_.Draw(device, camera);
        }
        else
        {
            highlightRenderer_.Hide();
        }
        if (target != null)
        {
            selectionHighlightRenderer_.ShowSelectedObject(device,
                (float)target.X-WorldRuntime.kWorldCenterX, (float)target.Y,
                (float)target.Z-WorldRuntime.kWorldCenterZ);
            selectionHighlightRenderer_.Draw(device,camera);
        }
        else selectionHighlightRenderer_.Hide();
    }

    // The world's bounds in render space: cell (x, y, z) is centred on (x - 50, y, z - 50).
    private readonly record struct WorldBounds(float X0, float X1, float Y0, float Y1, float Z0, float Z1);

    private static WorldBounds BoundsOf(World world)
    {
        float n = (float)world.BlocksPerAxis;
        float cx = (float)WorldRuntime.kWorldCenterX;
        float cz = (float)WorldRuntime.kWorldCenterZ;
        return new(-0.5f - cx, n - 0.5f - cx, -0.5f, n - 0.5f, -0.5f - cz, n - 0.5f - cz);
    }

    private void DrawWorldAxes(GraphicsDevice device, Camera camera, World world)
    {
        // The world's twelve edges, each in its axis's colour (X red, Y green, Z blue), and along the three
        // that leave its origin corner (cell 0, 0, 0) a tick every ten cells, a longer one every fifty.

        var b = BoundsOf(world);
        worldAxes_.Clear();
        foreach (float y in (float[])[b.Y0, b.Y1])
            foreach (float z in (float[])[b.Z0, b.Z1])
            worldAxes_.Line(new Vector3(b.X0, y, z), new Vector3(b.X1, y, z), kAxisX);
        foreach (float x in (float[])[b.X0, b.X1])
            foreach (float z in (float[])[b.Z0, b.Z1])
            worldAxes_.Line(new Vector3(x, b.Y0, z), new Vector3(x, b.Y1, z), kAxisY);
        foreach (float x in (float[])[b.X0, b.X1])
            foreach (float y in (float[])[b.Y0, b.Y1])
            worldAxes_.Line(new Vector3(x, y, b.Z0), new Vector3(x, y, b.Z1), kAxisZ);
        int n = (int)world.BlocksPerAxis;
        for (int i = 10; i < n; i += 10)
        {
            float length = i % 50 == 0 ? 1.6f : 0.8f;
            float at = (float)i;
            worldAxes_.Line(new Vector3(b.X0 + at, b.Y0, b.Z0), new Vector3(b.X0 + at, b.Y0 + length, b.Z0), kAxisX);
            worldAxes_.Line(new Vector3(b.X0 + at, b.Y0, b.Z0), new Vector3(b.X0 + at, b.Y0, b.Z0 + length), kAxisX);
            worldAxes_.Line(new Vector3(b.X0, b.Y0 + at, b.Z0), new Vector3(b.X0 + length, b.Y0 + at, b.Z0), kAxisY);
            worldAxes_.Line(new Vector3(b.X0, b.Y0 + at, b.Z0), new Vector3(b.X0, b.Y0 + at, b.Z0 + length), kAxisY);
            worldAxes_.Line(new Vector3(b.X0, b.Y0, b.Z0 + at), new Vector3(b.X0 + length, b.Y0, b.Z0 + at), kAxisZ);
            worldAxes_.Line(new Vector3(b.X0, b.Y0, b.Z0 + at), new Vector3(b.X0, b.Y0 + length, b.Z0 + at), kAxisZ);
        }
        worldAxes_.Draw(device, camera.View, camera.Projection, true);
    }

    private List<EditorPaletteRenderer.ViewLabel> AxisLabels(Camera camera, int viewportWidth, int viewportHeight, World world)
    {
        // The axes' names past their ends (and 0 at the origin corner), where the camera sees them.

        var b = BoundsOf(world);
        var viewProjection = camera.View * camera.Projection;
        List<EditorPaletteRenderer.ViewLabel> labels = new();
        void add(Vector3 at, string text, Color colour)
        {
            Vector4 clip = Vector4.Transform(new Vector4(at.X, at.Y, at.Z, 1.0f), viewProjection);
            if (clip.W <= 0.05f)
            {
                return; // behind the camera
            }
            // Hidden behind the world's blocks, as the axes' lines are (2026-11-10, the owner: the
            // letters showed through the blocks in front of them): a block on the way from the camera.
            // The last stretch is left out: the label lies just past the world's edge, whose own
            // blocks (a floor to the bounds) would hide it from every view at a slant.
            const float kNearLabel = 2.5f;
            Vector3 to = new(at.X - camX_, at.Y - camY_, at.Z - camZ_);
            float distance = Xna.Length(to);
            if (distance > kNearLabel &&
                RaycastWorld(world, camX_ + (float)WorldRuntime.kWorldCenterX, camY_,
                camZ_ + (float)WorldRuntime.kWorldCenterZ, to.X / distance,
                to.Y / distance, to.Z / distance, distance - kNearLabel).Hit)
            {
                return;
            }
            float x = (clip.X / clip.W * 0.5f + 0.5f) * (float)viewportWidth;
            float y = (0.5f - clip.Y / clip.W * 0.5f) * (float)viewportHeight;
            if (x < -20.0f || y < -20.0f || x > viewportWidth + 20.0f || y > viewportHeight + 20.0f)
            {
                return;
            }
            labels.Add(new EditorPaletteRenderer.ViewLabel(x, y, text,
                new Vector3(colour.R / 255.0f, colour.G / 255.0f,
                colour.B / 255.0f)));
        }
        add(new Vector3(b.X1 + 1.5f, b.Y0, b.Z0), "X", kAxisX);
        add(new Vector3(b.X0, b.Y1 + 1.5f, b.Z0), "Y", kAxisY);
        add(new Vector3(b.X0, b.Y0, b.Z1 + 1.5f), "Z", kAxisZ);
        add(new Vector3(b.X0 - 1.0f, b.Y0 - 1.0f, b.Z0 - 1.0f), "0", new Color(230, 230, 230));
        return labels;
    }

    // Its status lines and palette, over the finished frame; the world's axes' names.
    public void Draw(GraphicsDevice device, Camera camera, int viewportWidth, int viewportHeight, World world)
    {
        var target = CurrentEditTarget(world);
        var status = StatusLines();
        foreach (var start in PlayerStarts.Collect(world))
            status.Add(TrFormat("{0} start X:{1} Y:{2} Z:{3}",
        Tr(start.Color.ToString()), Number(start.X), Number(start.Y), Number(start.Z)));
        if (target != null)
        {
            status.Insert(0, TrFormat("Red selection X:{0} Y:{1} Z:{2}",
            Number(target.X), Number(target.Y), Number(target.Z)));
            if (target.Kind==TargetKind.PlayerStart)
                status.Insert(0, TrFormat("{0} Blupi: O turns, DEL removes",
            Tr(target.Color.ToString())));
        }

        palette_.Draw(
            device, viewportWidth, viewportHeight, stopConfirmArmed_,
            hasHighlight_ ? (placementCellX_, placementCellY_, placementCellZ_) : null, status,
            AxisLabels(camera, viewportWidth, viewportHeight, world));
    }

    private const float kPitchLimit = 1.55334f;
    private const float kMouseLookRadiansPerPixel = 0.0025f;
    private const float kEditorDefaultFov = 0.785398163f;
    private const float kEditorMinFov = 0.261799388f;
    private const float kEditorMaxFov = 1.3962634f;
    private const float kScrollZoomStepPerNotch = 0.90f;
    private const float kMaxRaycastDistance = 200.0f;
    private const float kHudCenterX = 320.0f;
    private const float kHudCenterY = 240.0f;
    private const float kObjectPickRadius = 80.0f;

    private static MoveObjectRecord? FindMoveObjectAt(World world, ushort x, ushort y, ushort z)
    {
        foreach (var record in MoveObjects.Collect(world))
        {
            if ((ushort)(MathF.Floor(record.PosStartX)) == x &&
                (ushort)(MathF.Floor(record.PosStartY)) == y &&
                (ushort)(MathF.Floor(record.PosStartZ)) == z)
            {
                return record;
            }
        }
        return null;
    }

    private static BigDecorRecord? FindBigDecorAt(World world, ushort x, ushort y, ushort z)
    {
        foreach (var record in BigDecors.Collect(world))
        {
            if (record.X == x && record.Y == y && record.Z == z)
            {
                return record;
            }
        }
        return null;
    }

    private Vector3 UpdateCamera(KeyboardState keyboard, MouseState mouse, float dt, Camera camera, EditorNavigation navigation)
    {

        yaw_ += navigation.Yaw;
        pitch_ = Std.Clamp(pitch_ + navigation.Pitch, -kPitchLimit, kPitchLimit);

        bool rightHeld = mouse.RightButton == ButtonState.Pressed;
        if (rightHeld && !mouseLookHeldLastFrame_)
        {
            mouseLook_.Begin(mouse);
        }
        else if (!rightHeld && mouseLookHeldLastFrame_)
        {
            mouseLook_.End();
        }
        else if (rightHeld)
        {
            var moved = mouseLook_.Moved(mouse);
            yaw_ += (float)moved.X * kMouseLookRadiansPerPixel;
            pitch_ = Std.Clamp(
                pitch_ - (float)moved.Y * kMouseLookRadiansPerPixel,
                -kPitchLimit, kPitchLimit);
        }
        mouseLookHeldLastFrame_ = rightHeld;

        int scroll = mouse.ScrollWheelValue;
        if (!hasLastScrollWheelValue_)
        {
            camera.SetPerspective(kEditorDefaultFov, camera.AspectRatio, camera.NearPlane, camera.FarPlane);
        }
        else
        {
            int notches = (scroll - lastScrollWheelValue_) / 120;
            if (notches != 0)
            {
                camera.SetPerspective(Std.Clamp(
                    camera.FieldOfView *
                    MathF.Pow(kScrollZoomStepPerNotch, (float)notches),
                    kEditorMinFov, kEditorMaxFov), camera.AspectRatio, camera.NearPlane, camera.FarPlane);
            }
        }
        lastScrollWheelValue_ = scroll;
        hasLastScrollWheelValue_ = true;

        float cosPitch = MathF.Cos(pitch_);
        Vector3 forward = new(
            MathF.Sin(yaw_) * cosPitch, MathF.Sin(pitch_), -MathF.Cos(yaw_) * cosPitch);
        Vector3 right = new(MathF.Cos(yaw_), 0.0f, MathF.Sin(yaw_));
        Vector3 up = new(0.0f, 1.0f, 0.0f);

        float moveX = 0.0f;
        float moveY = 0.0f;
        float moveZ = 0.0f;
        void move(Vector3 axis, float amount)
        {
            moveX += axis.X * amount;
            moveY += axis.Y * amount;
            moveZ += axis.Z * amount;
        }
        if (keyboard.IsKeyDown(Keys.W)) move(forward, 1.0f);
        if (keyboard.IsKeyDown(Keys.S)) move(forward, -1.0f);
        if (keyboard.IsKeyDown(Keys.D)) move(right, 1.0f);
        if (keyboard.IsKeyDown(Keys.A)) move(right, -1.0f);
        if (keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl)) move(up, 1.0f);
        if (keyboard.IsKeyDown(Keys.Z)) move(up, -1.0f);
        bool shift = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
        bool selectionKey = keyboard.IsKeyDown(Keys.NumPad4) || keyboard.IsKeyDown(Keys.NumPad6) ||
            keyboard.IsKeyDown(Keys.NumPad7) || keyboard.IsKeyDown(Keys.NumPad9) ||
            keyboard.IsKeyDown(Keys.NumPad8) || keyboard.IsKeyDown(Keys.NumPad2) ||
            keyboard.IsKeyDown(Keys.Left) || keyboard.IsKeyDown(Keys.Right) ||
            keyboard.IsKeyDown(Keys.Up) || keyboard.IsKeyDown(Keys.Down) ||
            keyboard.IsKeyDown(Keys.Home) || keyboard.IsKeyDown(Keys.PageUp);
        if (shift && !selectionKey && !extendedSelection_ && !navigation.Selecting) move(up,-1.0f);
        move(forward, navigation.Forward);
        move(right, navigation.Strafe);
        move(up, navigation.Vertical);

        camX_ += moveX * flySpeed_ * dt;
        camY_ += moveY * flySpeed_ * dt;
        camZ_ += moveZ * flySpeed_ * dt;
        cameraTarget_ = new Vector3(camX_ + forward.X, camY_ + forward.Y, camZ_ + forward.Z);
        camera.SetLookAt(new Vector3(camX_, camY_, camZ_), cameraTarget_, up);
        return forward;
    }

    private bool UpdatePlacementOffset(KeyboardState keyboard, PaletteAction paletteAction)
    {

        bool extend = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
        bool offsetAction = paletteAction >= PaletteAction.PlacementXMinus &&
            paletteAction <= PaletteAction.PlacementZPlus;
        bool offsetKey = keyboard.IsKeyDown(Keys.NumPad4) || keyboard.IsKeyDown(Keys.NumPad6) ||
            keyboard.IsKeyDown(Keys.NumPad7) || keyboard.IsKeyDown(Keys.NumPad9) ||
            keyboard.IsKeyDown(Keys.NumPad8) || keyboard.IsKeyDown(Keys.NumPad2) ||
            (extend && (keyboard.IsKeyDown(Keys.Left) || keyboard.IsKeyDown(Keys.Right) ||
            keyboard.IsKeyDown(Keys.Up) || keyboard.IsKeyDown(Keys.Down) ||
            keyboard.IsKeyDown(Keys.Home) || keyboard.IsKeyDown(Keys.PageUp)));
        if (offsetAction || (offsetKey && !placementOffsetKeyHeldLastFrame_))
        {
            manualPlacement_ = true;
            if (extend)
            {
                if (!extendedSelection_ && hasHighlight_)
                {
                    selectionAnchorX_ = placementCellX_;
                    selectionAnchorY_ = placementCellY_;
                    selectionAnchorZ_ = placementCellZ_;
                    extendedSelection_ = true;
                    boxFirstCornerPlaced_ = pasting_ = false;
                }
            }
            else extendedSelection_ = false;
        }
        switch (paletteAction)
        {
            case PaletteAction.PlacementXMinus: --placementOffsetX_; break;
            case PaletteAction.PlacementXPlus:  ++placementOffsetX_; break;
            case PaletteAction.PlacementYMinus: --placementOffsetY_; break;
            case PaletteAction.PlacementYPlus:  ++placementOffsetY_; break;
            case PaletteAction.PlacementZMinus: --placementOffsetZ_; break;
            case PaletteAction.PlacementZPlus:  ++placementOffsetZ_; break;
            default: break;
        }

        bool xMinus = keyboard.IsKeyDown(Keys.NumPad4) || (extend && keyboard.IsKeyDown(Keys.Left));
        bool xPlus = keyboard.IsKeyDown(Keys.NumPad6) || (extend && keyboard.IsKeyDown(Keys.Right));
        bool zMinus = keyboard.IsKeyDown(Keys.NumPad8) || (extend && keyboard.IsKeyDown(Keys.Up));
        bool zPlus = keyboard.IsKeyDown(Keys.NumPad2) || (extend && keyboard.IsKeyDown(Keys.Down));
        bool yMinus = keyboard.IsKeyDown(Keys.NumPad7) || (extend && keyboard.IsKeyDown(Keys.Home));
        bool yPlus = keyboard.IsKeyDown(Keys.NumPad9) || (extend && keyboard.IsKeyDown(Keys.PageUp));
        bool reset = keyboard.IsKeyDown(Keys.NumPad5);
        bool held = xMinus || xPlus || zMinus || zPlus || yMinus || yPlus || reset;
        if (held && !placementOffsetKeyHeldLastFrame_)
        {
            if (reset)
            {
                placementOffsetX_ = placementOffsetY_ = placementOffsetZ_ = 0;
                manualPlacement_ = false;
                extendedSelection_ = false;
            }
            else
            {
                placementOffsetX_ += xPlus ? 1 : (xMinus ? -1 : 0);
                placementOffsetZ_ += zPlus ? 1 : (zMinus ? -1 : 0);
                placementOffsetY_ += yPlus ? 1 : (yMinus ? -1 : 0);
            }
        }
        return held;
    }

    // The ray through the cursor (the mouse, or the touch point: SDL turns a touch into mouse
    // events). While the right button turns the view the cursor is captured, so the centre aims.
    private Vector3 AimDirection(Vector3 forward, MouseState mouse, int viewportWidth, int viewportHeight, Camera camera)
    {

        if (mouse.RightButton == ButtonState.Pressed || viewportWidth <= 0 ||
            viewportHeight <= 0)
        {
            return forward;
        }
        float ndcX = 2.0f * (float)mouse.X / (float)viewportWidth - 1.0f;
        float ndcY = 1.0f - 2.0f * (float)mouse.Y / (float)viewportHeight;
        float tanHalf = MathF.Tan(camera.FieldOfView * 0.5f);
        Vector3 right = new(MathF.Cos(yaw_), 0.0f, MathF.Sin(yaw_));
        Vector3 up = new(
            right.Y * forward.Z - right.Z * forward.Y,
            right.Z * forward.X - right.X * forward.Z,
            right.X * forward.Y - right.Y * forward.X);
        float sx = ndcX * tanHalf * camera.AspectRatio;
        float sy = ndcY * tanHalf;
        Vector3 direction = new(
            forward.X + right.X * sx + up.X * sy,
            forward.Y + right.Y * sx + up.Y * sy,
            forward.Z + right.Z * sx + up.Z * sy);
        float length = MathF.Sqrt(
            direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (length > 0.0f)
        {
            direction = new Vector3(direction.X / length, direction.Y / length, direction.Z / length);
        }
        return direction;
    }

    private void AimAt(World world, Vector3 direction)
    {
        aimKind_ = AimKind.None;
        var hit = RaycastWorld(
            world,
            camX_ + (float)WorldRuntime.kWorldCenterX, camY_,
            camZ_ + (float)WorldRuntime.kWorldCenterZ,
            direction.X, direction.Y, direction.Z, kMaxRaycastDistance);
        if (hit.Hit)
        {
            aimKind_ = AimKind.Voxel;
            aimCellX_ = hit.X;
            aimCellY_ = hit.Y;
            aimCellZ_ = hit.Z;
            aimNormalX_ = hit.NormalX;
            aimNormalY_ = hit.NormalY;
            aimNormalZ_ = hit.NormalZ;
            return;
        }
        if (direction.Y >= -0.0001f)
        {
            return;
        }
        float distance = -camY_ / direction.Y;
        int targetX = (int)(MathF.Floor(
            camX_ + (float)WorldRuntime.kWorldCenterX +
            direction.X * distance + 0.5f));
        int targetZ = (int)(MathF.Floor(
            camZ_ + (float)WorldRuntime.kWorldCenterZ +
            direction.Z * distance + 0.5f));
        int blocksPerAxis = (int)world.BlocksPerAxis;
        if (distance < 0.0f || distance > kMaxRaycastDistance ||
            targetX < 0 || targetX >= blocksPerAxis ||
            targetZ < 0 || targetZ >= blocksPerAxis)
        {
            return;
        }
        aimKind_ = AimKind.Ground;
        aimCellX_ = targetX;
        aimCellY_ = 0;
        aimCellZ_ = targetZ;
        aimNormalX_ = aimNormalY_ = aimNormalZ_ = 0;
    }

    private void UpdatePlacementPreview(World world)
    {
        hasRaycastHit_ = aimKind_ == AimKind.Voxel;
        hasHighlight_ = aimKind_ != AimKind.None;
        if (aimKind_ == AimKind.None)
        {
            return;
        }
        int blocksPerAxis = (int)world.BlocksPerAxis;
        hitCellX_ = (ushort)aimCellX_;
        hitCellY_ = (ushort)aimCellY_;
        hitCellZ_ = (ushort)aimCellZ_;
        // A voxel hit places on its outward face; a hit on the empty ground places on y = 0.
        int previewX = aimCellX_ + aimNormalX_ + placementOffsetX_;
        int previewY = aimCellY_ + aimNormalY_ + placementOffsetY_;
        int previewZ = aimCellZ_ + aimNormalZ_ + placementOffsetZ_;
        hasHighlight_ =
            previewX >= 0 && previewX < blocksPerAxis &&
            previewY >= 0 && previewY < blocksPerAxis &&
            previewZ >= 0 && previewZ < blocksPerAxis;
        if (hasHighlight_)
        {
            highlightX_ = (float)(previewX - WorldRuntime.kWorldCenterX);
            highlightY_ = (float)previewY;
            highlightZ_ = (float)(previewZ - WorldRuntime.kWorldCenterZ);
            placementCellX_ = (ushort)previewX;
            placementCellY_ = (ushort)previewY;
            placementCellZ_ = (ushort)previewZ;
        }
    }

    private bool Held(EditorKey key) => (held_ & key) != 0;
    /// <summary>Down since this frame.</summary>
    private bool Pressed(EditorKey key) => (held_ & ~heldBefore_ & key) != 0;

    private void ReadFrameInput(KeyboardState keyboard, MouseState mouse)
    {
        EditorKey held = 0;
        void Read(bool down, EditorKey key)
        {
            if (down) held |= key;
        }
        bool extend = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
        Read(mouse.LeftButton == ButtonState.Pressed, EditorKey.Left);
        Read(mouse.MiddleButton == ButtonState.Pressed || keyboard.IsKeyDown(Keys.Back), EditorKey.Middle);
        Read(!extend && keyboard.IsKeyDown(Keys.Left), EditorKey.SkyPrevious);
        Read(!extend && keyboard.IsKeyDown(Keys.Right), EditorKey.SkyNext);
        Read(keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl) || keyboard.IsKeyDown(Keys.RightAlt), EditorKey.Ctrl);
        foreach (var (key, editorKey) in kKeys) Read(keyboard.IsKeyDown(key), editorKey);
        held_ = held;
    }

    private void UpdateBoxPreview(World world)
    {
        showingBox_ = hasHighlight_ && (extendedSelection_ || boxFirstCornerPlaced_ || (pasting_ && clipboard_ != null));
        if (!showingBox_) return;
        int n = world.BlocksPerAxis;
        var region = extendedSelection_
            ? BoxRegion.NormalizeAndClamp(selectionAnchorX_, selectionAnchorY_, selectionAnchorZ_, placementCellX_, placementCellY_, placementCellZ_, n)
            : boxFirstCornerPlaced_
                ? BoxRegion.NormalizeAndClamp(boxCorner0X_, boxCorner0Y_, boxCorner0Z_, hitCellX_, hitCellY_, hitCellZ_, n)
                // Where a click stamps the copy: its lowest corner at the red preview.
                : BoxRegion.NormalizeAndClamp(placementCellX_, placementCellY_, placementCellZ_, placementCellX_ + clipboard_!.SizeX - 1,
                    placementCellY_ + clipboard_.SizeY - 1, placementCellZ_ + clipboard_.SizeZ - 1, n);
        boxMinRenderX_ = region.MinX - WorldRuntime.kWorldCenterX;
        boxMinRenderY_ = region.MinY;
        boxMinRenderZ_ = region.MinZ - WorldRuntime.kWorldCenterZ;
        boxMaxRenderX_ = region.MaxX - WorldRuntime.kWorldCenterX;
        boxMaxRenderY_ = region.MaxY;
        boxMaxRenderZ_ = region.MaxZ - WorldRuntime.kWorldCenterZ;
    }

    private bool HandleExtendedSelection(World world)
    {
        if (!extendedSelection_) return false;
        if (Pressed(EditorKey.Escape))
        {
            extendedSelection_ = showingBox_ = false;
            return true;
        }
        bool place = Pressed(EditorKey.Place) ||
            (Pressed(EditorKey.Left) && !palettePress_.ClickConsumed) ||
            palettePress_.Action == PaletteAction.PlaceSelection;
        bool remove = Pressed(EditorKey.Middle) ||
            Pressed(EditorKey.DeleteObject) ||
            palettePress_.Action == PaletteAction.DeleteAtTarget;
        if ((!place && !remove) || !hasHighlight_) return false;
        if (place && (palette_.IsObjectMode() || palette_.IsBigDecorMode() || palette_.IsSpawnPointMode())) return true;
        var region = BoxRegion.NormalizeAndClamp(selectionAnchorX_, selectionAnchorY_, selectionAnchorZ_,
            placementCellX_, placementCellY_, placementCellZ_, (int)world.BlocksPerAxis);
        EditCommand command = new();
        command.Kind = EditKind.BlockEdit;
        var fill = Block.Make(remove ? 0 : palette_.SelectedBlockType());
        for (int x = region.MinX; x <= region.MaxX; ++x)
            for (int y = region.MinY; y <= region.MaxY; ++y)
            for (int z = region.MinZ; z <= region.MaxZ; ++z)
        {
            var before = world.GetBlock(x, y, z);
            if (before == fill) continue;
            world.SetBlock(x, y, z, fill);
            command.BlockChanges.Add(new CellChange((ushort)x, (ushort)y, (ushort)z, before, fill));
        }
        List<CellChange> filled = [.. command.BlockChanges];
        foreach (var cell in filled)
            AutoTile.AdaptBorder(world, cell.X, cell.Y, cell.Z,
            NextRandom, command.BlockChanges);
        if (command.BlockChanges.Count != 0)
        {
            commandStack_.Push(command);
            MarkMutated();
        }
        return true;
    }

    private bool HandlePlacement(World world)
    {
        bool requested =
            Pressed(EditorKey.Place) ||
            (Pressed(EditorKey.Left) && !palettePress_.ClickConsumed) ||
            palettePress_.Action == PaletteAction.PlaceSelection;
        if (!requested || !hasHighlight_ || boxFirstCornerPlaced_)
        {
            return false;
        }

        var x = placementCellX_;
        var y = placementCellY_;
        var z = placementCellZ_;
        EditCommand command = new();
        if (!palette_.IsObjectMode())
        {
            pendingEnd_ = null; // another menu: the moving object stays where it is
        }
        if (palette_.IsSpawnPointMode())
        {
            command.Kind = EditKind.SpawnPointEdit;
            command.SpawnColor = palette_.SelectedPlayerStartColor();
            if (PlayerStarts.Find(world,command.SpawnColor) is { } old)
                command.SpawnBefore = new SpawnPointState(true,old.X,old.Y,old.Z,old.QuarterTurns);
            command.SpawnAfter = new SpawnPointState(true, x, y, z, command.SpawnBefore.QuarterTurns);
            PlayerStarts.Set(world, new PlayerStart(command.SpawnColor,x,y,z,command.SpawnAfter.QuarterTurns));
            selectedPlayerStart_=command.SpawnColor;
            hasSelectedObject_=false;
        }
        else if (palette_.IsBigDecorMode())
        {
            // A click again where the previous click put a BigDecor cycles it (ED-0006; the ray
            // meets the same cell, BigDecor not being voxels); Ctrl places without cycling.
            ushort selected = palette_.SelectedBigDecorIcon();
            BigDecorRecord? existing = FindBigDecorAt(world, x, y, z);
            ushort? cycled = null;
            if (!Held(EditorKey.Ctrl) && existing != null)
            {
                cycled = bigDecorVariants_.Cycle(x, y, z, existing.Value.Icon, selected);
            }
            BigDecorRecord record = new(cycled ?? bigDecorVariants_.IconToPlace(selected, Held(EditorKey.Ctrl)), x, y, z);
            command.Kind = EditKind.BigDecorEdit;
            command.X = x;
            command.Y = y;
            command.Z = z;
            command.BigDecorBefore = existing;
            command.BigDecorAfter = record;
            BigDecors.Place(world, record);
            bigDecorVariants_.NotePlaced(x, y, z);
            commandStack_.Push(command);
            MarkMutated();
            return true;
        }
        else if (palette_.IsObjectMode() && pendingEnd_ != null)
        {
            // The moving object placed by the previous click takes this cell as its end (the
            // original's m_liftEnd); a click on it again leaves it still.
            var anchor = pendingEnd_.Value;
            pendingEnd_ = null;
            var placed = FindMoveObjectAt(world, anchor.X, anchor.Y, anchor.Z);
            if (placed == null || (x == anchor.X && y == anchor.Y && z == anchor.Z))
            {
                return true;
            }
            MoveObjectRecord after = WithEndAt(placed.Value, x, y, z);
            command.Kind = EditKind.MoveObjectEdit;
            command.X = anchor.X;
            command.Y = anchor.Y;
            command.Z = anchor.Z;
            command.ObjectBefore = placed;
            command.ObjectAfter = after;
            MoveObjects.Place(world, after);
            commandStack_.Push(command);
            MarkMutated();
            return true;
        }
        else if (palette_.IsObjectMode())
        {
            MoveObjectRecord record = new();
            record.Type = palette_.SelectedObjectType();
            record.VisualIcon = palette_.SelectedObjectVisualIcon();
            record.PosStartX = (float)x;
            record.PosStartY = (float)y;
            record.PosStartZ = (float)z;
            record.PosEndX = record.PosStartX;
            record.PosEndY = record.PosStartY;
            record.PosEndZ = record.PosStartZ;
            // A lift takes its menu entry's speed per cell and its rests (the PC editor's
            // PlaceDecor4: slow, normal, fast, fast/slow; the conveyor lift as the normal one);
            // setting its end scales the step by the cells it covers.
            if (LiftPreset(record.Type, palette_.SelectedButtonIcon()) is { } preset)
            {
                record.StepAdvanceTicks = preset.Advance;
                record.StepRecedeTicks = preset.Recede;
                record.TimeStopStartTicks = record.TimeStopEndTicks = preset.Pause;
            }
            command = ObjectPlacement.PlaceObjectForEditor(world,record);
            RefreshSelectedObjectAfterHistoryChange(world);
            // A lift or a creature on a patrol: the next click sets where it goes (OR-0072).
            if (IsLiftType(record.Type) || GetObjectDefinition(record.Type).PatrolTicksPerCell > 0)
            {
                variants_.Forget();
                commandStack_.Push(command);
                MarkMutated();
                pendingEnd_ = (x, y, z);
                return true;
            }
        }
        else
        {
            ushort selected = palette_.SelectedBlockType();
            // A click on the block the previous click placed cycles its variant (ED-0001, the
            // original's PlaceDecor with bMix; MR-0003); Ctrl places without cycling.
            ushort? cycled = null;
            if (!Held(EditorKey.Ctrl))
            {
                cycled = variants_.Cycle(hitCellX_, hitCellY_, hitCellZ_,
                    world.GetBlock(hitCellX_, hitCellY_, hitCellZ_).Type, selected);
            }
            ushort cx = cycled != null ? hitCellX_ : x;
            ushort cy = cycled != null ? hitCellY_ : y;
            ushort cz = cycled != null ? hitCellZ_ : z;
            Block before = world.GetBlock(cx, cy, cz);
            Block after =
                Block.Make(cycled ?? variants_.IconToPlace(selected, Held(EditorKey.Ctrl)));
            world.SetBlock(cx, cy, cz, after);
            variants_.NotePlaced(cx, cy, cz);
            command.Kind = EditKind.BlockEdit;
            command.BlockChanges.Add(new CellChange(cx, cy, cz, before, after));
            // The PC editor re-tiles after every placement, a variant cycled too (decdesign.cpp,
            // PlaceItemFromMenu*: AdaptBorder(cel); ED-0007).
            AutoTile.AdaptBorder(world, cx, cy, cz, NextRandom,
                command.BlockChanges);
            commandStack_.Push(command);
            MarkMutated();
            return true;
        }
        variants_.Forget();
        commandStack_.Push(command);
        MarkMutated();
        return true;
    }

    private void RemoveObjectWithHistory(World world, MoveObjectRecord record, ushort anchorX, ushort anchorY, ushort anchorZ)
    {
        EditCommand command = new();
        command.Kind = EditKind.MoveObjectEdit;
        command.X = anchorX;
        command.Y = anchorY;
        command.Z = anchorZ;
        command.ObjectBefore = record;
        command.ObjectAfter = null;
        MoveObjects.Remove(world, anchorX, anchorY, anchorZ);
        commandStack_.Push(command);
        if (hasSelectedObject_ &&
            selectedAnchorX_ == anchorX &&
            selectedAnchorY_ == anchorY &&
            selectedAnchorZ_ == anchorZ)
        {
            hasSelectedObject_ = false;
        }
        MarkMutated();
    }

    private void RemoveBigDecorWithHistory(World world, BigDecorRecord record)
    {
        EditCommand command = new();
        command.Kind = EditKind.BigDecorEdit;
        command.X = record.X;
        command.Y = record.Y;
        command.Z = record.Z;
        command.BigDecorBefore = record;
        BigDecors.Remove(world, record.X, record.Y, record.Z);
        commandStack_.Push(command);
        MarkMutated();
    }

    private bool HandleRemoval(World world)
    {
        bool toolbar = palettePress_.Action == PaletteAction.DeleteAtTarget;
        bool middle = Pressed(EditorKey.Middle) && !palettePress_.ClickConsumed;
        bool key = Pressed(EditorKey.DeleteObject);
        if ((!toolbar && !middle && !key) || boxFirstCornerPlaced_) return false;
        var target = CurrentEditTarget(world);
        if (target == null) return true;
        var (kind,x,y,z,color) = target;
        if (kind==TargetKind.PlayerStart)
        {
            var start = PlayerStarts.Find(world, color)!.Value;
            EditCommand command = new();
            command.Kind=EditKind.SpawnPointEdit;
            command.SpawnColor=color;
            command.SpawnBefore = new SpawnPointState(true,x,y,z,start.QuarterTurns);
            PlayerStarts.Clear(world,color);
            commandStack_.Push(command);
            RefreshSelectedObjectAfterHistoryChange(world);
            MarkMutated();
            return true;
        }
        if (kind == TargetKind.Object)
            RemoveObjectWithHistory(world,FindMoveObjectAt(world, x, y, z)!.Value,x,y,z);
        else if (kind == TargetKind.BigDecor)
            RemoveBigDecorWithHistory(world,FindBigDecorAt(world, x, y, z)!.Value);
        else
        {
            var before = world.GetBlock(x,y,z);
            var after = Block.Air;
            world.SetBlock(x,y,z,after);
            EditCommand command = new();
            command.Kind = EditKind.BlockEdit;
            command.BlockChanges.Add(new CellChange(x,y,z,before,after));
            AutoTile.AdaptBorder(world,x,y,z,NextRandom,
                command.BlockChanges);
            commandStack_.Push(command);
            variants_.Forget();
            MarkMutated();
        }
        return true;
    }

    // Saves @p world to worldPath_, backed up first when this visit has not yet. A failed save
    // (a full disk, no permission) returns false: the file on disk is as it was (the save is
    // atomic), the edits stay unsaved and the status lines say why (saveError_).
    private bool SaveWorld(World world)
    {
        if (backedUpPath_ != worldPath_)
        {
            if (outsideSession_ && outsideBackupDir_.Length != 0) CustomWorldStorage.BackUpWorldTo(worldPath_, outsideBackupDir_);
            else CustomWorldStorage.BackUpWorld(worldPath_);
            backedUpPath_ = worldPath_;
        }
        try
        {
            world.SaveToFile(worldPath_);
        }
        catch (Exception failure)
        {
            saveError_ = failure.Message; // dirty_ stays: Stop still asks before leaving
            return false;
        }
        saveError_ = "";
        if (outsideSession_ && outsideCopyDir_.Length != 0)
        {
            try
            {
                Directory.CreateDirectory(outsideCopyDir_);
                File.Copy(worldPath_, Path.Combine(outsideCopyDir_, Path.GetFileName(worldPath_)), true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The world itself is saved; only its copy is missing.
            }
        }
        if (!outsideSession_)
        {
            thumbnailRequest_ = CustomWorldStorage.ThumbnailPath(worldPath_);
        }
        dirty_ = false;
        stopConfirmArmed_ = false;
        return true;
    }

    private bool HandleSessionAndHistory(World world)
    {
        if (Pressed(EditorKey.Enter) && worldPath_.Length != 0)
        {
            SaveWorld(world);
            return true;
        }
        if (Pressed(EditorKey.Escape) && pendingEnd_ != null && !boxFirstCornerPlaced_)
        {
            pendingEnd_ = null; // the moving object stays still
            return true;
        }
        if (Pressed(EditorKey.Undo))
        {
            pendingEnd_ = null;
            if (commandStack_.Undo(world))
            {
                MarkMutated();
                RefreshSelectedObjectAfterHistoryChange(world);
            }
            return true;
        }
        if (Pressed(EditorKey.Redo))
        {
            pendingEnd_ = null;
            if (commandStack_.Redo(world))
            {
                MarkMutated();
                RefreshSelectedObjectAfterHistoryChange(world);
            }
            return true;
        }
        if (palettePress_.Action == PaletteAction.Stop)
        {
            if (dirty_ && !stopConfirmArmed_)
            {
                stopConfirmArmed_ = true;
            }
            else
            {
                stopConfirmArmed_ = false;
                if (outsideSession_)
                {
                    leaveRequested_ = true; // back to the mission it was opened from (BD-0118)
                }
                else
                {
                    EnterBrowser(gamerSlot_);
                }
            }
            return true;
        }
        if (palettePress_.Action == PaletteAction.PlayTest && worldPath_.Length != 0)
        {
            // The play test loads the file: an unsaved world would play its older version.
            playTestRequested_ = SaveWorld(world);
            return true;
        }
        return false;
    }

    // Pasting (ED-0010): while on, a click stamps the copy with its corner at the red preview
    // (CTRL+click keeps what is under its empty cells), Q turns it, X mirrors it, P or ESC stops.
    private bool HandleClipboard(World world)
    {
        if (Pressed(EditorKey.Paste) && !boxFirstCornerPlaced_)
        {
            pasting_ = !pasting_ && clipboard_ != null;
            pendingEnd_ = null;
            return true;
        }
        if (!pasting_ || clipboard_ == null)
        {
            return false;
        }
        if (Pressed(EditorKey.Escape))
        {
            pasting_ = false;
            return true;
        }
        if (Pressed(EditorKey.ClipTurn))
        {
            clipboard_ = Clipboards.TurnedQuarter(clipboard_);
            return true;
        }
        if (Pressed(EditorKey.ClipMirror))
        {
            clipboard_ = Clipboards.MirroredX(clipboard_);
            return true;
        }
        // A pick in the palette (a block, an object) is for placing it: the pasting stops.
        if (palettePress_.Picked)
        {
            pasting_ = false;
            return false;
        }
        bool requested =
            Pressed(EditorKey.Place) ||
            (Pressed(EditorKey.Left) && !palettePress_.ClickConsumed) ||
            palettePress_.Action == PaletteAction.PlaceSelection;
        if (!requested)
        {
            return false;
        }
        if (!hasHighlight_)
        {
            return true;
        }
        EditCommand command = Clipboards.PasteBox(world, clipboard_, placementCellX_, placementCellY_, placementCellZ_,
            Held(EditorKey.Ctrl),
            NextRandom);
        if (command.Children.Count != 0)
        {
            commandStack_.Push(command);
            RefreshSelectedObjectAfterHistoryChange(world);
            MarkMutated();
        }
        return true;
    }

    private bool HandleBoxFill(World world)
    {
        bool fillPressed = Pressed(EditorKey.Box);
        bool copyPressed = Pressed(EditorKey.Copy);
        if ((fillPressed || copyPressed) && hasHighlight_)
        {
            if (!boxFirstCornerPlaced_)
            {
                boxCorner0X_ = hitCellX_;
                boxCorner0Y_ = hitCellY_;
                boxCorner0Z_ = hitCellZ_;
                boxFirstCornerPlaced_ = true;
                boxForCopy_ = copyPressed && !fillPressed;
                pasting_ = false;
                pendingEnd_ = null;
                return true;
            }
            if (boxForCopy_ ? !copyPressed : !fillPressed)
            {
                return true; // the box ends with the key that began it
            }

            BoxRegion region = BoxRegion.NormalizeAndClamp(
                boxCorner0X_, boxCorner0Y_, boxCorner0Z_,
                hitCellX_, hitCellY_, hitCellZ_, (int)world.BlocksPerAxis);
            if (boxForCopy_)
            {
                clipboard_ = Clipboards.CopyBox(world, region);
                boxFirstCornerPlaced_ = false;
                showingBox_ = false;
                return true;
            }
            EditCommand command = new();
            command.Kind = EditKind.BlockEdit;
            Block fill = Block.Make(palette_.SelectedBlockType());
            for (int x = region.MinX; x <= region.MaxX; ++x)
            {
                for (int y = region.MinY; y <= region.MaxY; ++y)
                {
                    for (int z = region.MinZ; z <= region.MaxZ; ++z)
                    {
                        var ux = (ushort)x;
                        var uy = (ushort)y;
                        var uz = (ushort)z;
                        Block before = world.GetBlock(ux, uy, uz);
                        if (before == fill)
                        {
                            continue;
                        }
                        world.SetBlock(ux, uy, uz, fill);
                        command.BlockChanges.Add(new CellChange(ux, uy, uz, before, fill));
                    }
                }
            }
            // Each cell filled re-tiled as if placed one by one (ED-0007).
            List<CellChange> filled = [.. command.BlockChanges];
            foreach (var change in filled)
            {
                AutoTile.AdaptBorder(world, change.X, change.Y, change.Z,
                    NextRandom,
                    command.BlockChanges);
            }
            if (command.BlockChanges.Count != 0)
            {
                commandStack_.Push(command);
                MarkMutated();
            }
            boxFirstCornerPlaced_ = false;
            showingBox_ = false;
            return true;
        }
        if (Pressed(EditorKey.Escape) && boxFirstCornerPlaced_)
        {
            boxFirstCornerPlaced_ = false;
            showingBox_ = false;
            return true;
        }
        return false;
    }

    private bool HandleMusic(World world)
    {
        // The palette's Music group picks the world's background music (none, or the original
        // tracks 1-10; OR-0054), and M steps through them (OR-0014); the game plays the chosen
        // one while editing, so it is heard at once.
        uint before = world.MusicTrack;
        uint after = before;
        if (palettePress_.Action == PaletteAction.SelectMusicTrack && palettePress_.MusicTrack >= 0)
        {
            after = (uint)palettePress_.MusicTrack;
        }
        else if (Pressed(EditorKey.MusicNext))
        {
            after = (before + 1) % (World.MusicTrackCount + 1);
        }
        else
        {
            return false;
        }
        if (after == before)
        {
            return true;
        }
        world.MusicTrack = after;
        EditCommand command = new();
        command.Kind = EditKind.MusicEdit;
        command.MusicBefore = before;
        command.MusicAfter = after;
        commandStack_.Push(command);
        MarkMutated();
        return true;
    }

    // The record with its end at (x, y, z), its step scaled as the T key and the original's
    // PlaceDecor6 do.
    private MoveObjectRecord WithEndAt(MoveObjectRecord record, ushort x, ushort y, ushort z)
    {
        MoveObjectRecord after = record;
        after.PosEndX = (float)x;
        after.PosEndY = (float)y;
        after.PosEndZ = (float)z;
        // A creature's patrol takes its type's own speed and rests, as the original editor
        // gave them (BD-0016); the fields stay editable afterwards.
        var definition = GetObjectDefinition(after.Type);
        if (IsLiftType(after.Type))
        {
            // The original multiplies the lift's per-cell step by the cells to its end
            // (PlaceDecor4: stepAdvance *= dist); here the step per cell is the record's over
            // the cells it covered before, so the end can be set again.
            static float cellsOf(in MoveObjectRecord r) =>
                MaxOf(1.0f, MathF.Abs(r.PosEndX - r.PosStartX), MathF.Abs(r.PosEndY - r.PosStartY), MathF.Abs(r.PosEndZ - r.PosStartZ));
            float before = cellsOf(record);
            float now = cellsOf(after);
            after.StepAdvanceTicks = record.StepAdvanceTicks / before * now;
            after.StepRecedeTicks = record.StepRecedeTicks / before * now;
        }
        else if (definition.PatrolTicksPerCell > 0)
        {
            float cells = MaxOf(MathF.Abs(after.PosEndX - after.PosStartX), MathF.Abs(after.PosEndY - after.PosStartY), MathF.Abs(after.PosEndZ - after.PosStartZ));
            after.StepAdvanceTicks = after.StepRecedeTicks = cells * (float)definition.PatrolTicksPerCell;
            after.TimeStopStartTicks = after.TimeStopEndTicks = (float)definition.PatrolRestTicks;
        }
        return after;
    }

    // The icon after `icon` in its variant family, else in its auto-tile family (the distinct
    // icons of its kAdaptDecor row, in their order), else none.
    private static ushort? NextVariant(ushort icon)
    {
        if (Array.Find(EditorVariants.VariantFamilies, f => Array.IndexOf(f.Icons, icon) >= 0) is { } family)
        {
            var icons = family.Icons;
            for (int i = 0; i < icons.Length; ++i)
            {
                if (icons[i] == icon)
                {
                    return icons[(i + 1) % icons.Length];
                }
            }
        }
        for (int row = 0; row < AutoTile.kAdaptDecor.Length / 16; ++row)
        {
            List<ushort> distinct = new();
            for (int i = 0; i < 16; ++i)
            {
                var v = (ushort)(AutoTile.kAdaptDecor[row * 16 + i]);
                if (!distinct.Contains(v))
                {
                    distinct.Add(v);
                }
            }
            for (int i = 0; i < distinct.Count; ++i)
            {
                if (distinct[i] == icon && distinct.Count > 1)
                {
                    return distinct[(i + 1) % distinct.Count];
                }
            }
        }
        return null;
    }

    // V cycles the aimed block through its variants (OR-0070, owner 2026-11-04: changing a
    // variant failed for many icons): the original's variant family (EditorVariants.hpp), else
    // the auto-tile family it belongs to (AutoTile.hpp kAdaptDecor: the rock's, slime's, ...
    // edge pieces), so an edge the re-tiling chose can be changed by hand. Undoable.
    private bool HandleVariant(World world)
    {
        if (!Pressed(EditorKey.Variant))
        {
            return false;
        }
        var target = CurrentEditTarget(world);
        if (target == null || target.Kind != TargetKind.Block) return true;
        var (kind,x,y,z,color) = target;
        Block before = world.GetBlock(x,y,z);
        ushort? next = before.IsAir ? null : NextVariant(before.Type);
        if (next == null)
        {
            return true;
        }
        Block after = Block.Make(next.Value);
        world.SetBlock(x,y,z, after);
        EditCommand command = new();
        command.Kind = EditKind.BlockEdit;
        command.BlockChanges.Add(new CellChange(x,y,z, before, after));
        commandStack_.Push(command);
        variants_.Forget();
        MarkMutated();
        return true;
    }

    // The status lines over the view: the pending end's prompt, the keys (H).
    private List<string> StatusLines()
    {
        List<string> lines = new();
        if (saveError_.Length != 0)
        {
            lines.Add(Tr("NOT SAVED: the file on disk is unchanged"));
            lines.Add(saveError_);
        }
        if (extendedSelection_)
        {
            lines.Add(TrFormat("Selection {0} x {1} x {2}: PLACE fills, remove clears, Cancel clears selection",
            Number(Math.Abs((int)placementCellX_ - selectionAnchorX_) + 1), Number(Math.Abs((int)placementCellY_ - selectionAnchorY_) + 1), Number(Math.Abs((int)placementCellZ_ - selectionAnchorZ_) + 1)));
        }
        if (pendingEnd_ != null)
        {
            lines.Add(Tr("Click where it goes (its end). ESC or a click on it: it stays."));
        }
        if (boxFirstCornerPlaced_)
        {
            lines.Add(boxForCopy_ ? Tr("C again on the other corner: copied. ESC: cancel")
                : Tr("F again on the other corner: filled. ESC: cancel"));
        }
        if (clipboard_ != null)
        {
            string size = Number(clipboard_.SizeX) + "x" + Number(clipboard_.SizeY) + "x" +
                Number(clipboard_.SizeZ);
            if (clipboard_.QuarterTurns != 0)
            {
                size += TrFormat(", turned {0}", Number(90 * clipboard_.QuarterTurns));
            }
            if (clipboard_.Mirrored)
            {
                size += Tr(", mirrored");
            }
            if (pasting_)
            {
                lines.Add(TrFormat("PASTING {0}: a click stamps it at the red preview", size));
                lines.Add(Tr("CTRL+click: keeps what is under its air  Q: turn  X: mirror  P/ESC: stop"));
            }
            else
            {
                lines.Add(TrFormat("Copied {0}. P: paste it", size));
            }
        }
        if (helpVisible_)
        {
            foreach (string line in kHelp)
                lines.Add(Tr(line));
        }
        else if (pendingEnd_ == null)
        {
            lines.Add(Tr("H: keys"));
        }
        return lines;
    }

    // The same target is used by O/Tools Turn and the red selection tint.
    public EditTarget? CurrentEditTarget(World world)
    {
        bool offset = placementOffsetX_ != 0 || placementOffsetY_ != 0 || placementOffsetZ_ != 0;
        var starts=PlayerStarts.Collect(world);
        EditTarget? at(ushort x, ushort y, ushort z)
        {
            PlayerStart? found = null;
            foreach (var start in starts)
                if (start.X == x && start.Y == y && start.Z == z &&
                    (found == null || (palette_.IsSpawnPointMode() && start.Color == palette_.SelectedPlayerStartColor())))
                    found = start;
            if (found != null && palette_.IsSpawnPointMode()) return new EditTarget(TargetKind.PlayerStart, x, y, z, found.Value.Color);
            if (FindMoveObjectAt(world, x, y, z) != null) return new EditTarget(TargetKind.Object, x, y, z);
            if (FindBigDecorAt(world, x, y, z) != null) return new EditTarget(TargetKind.BigDecor, x, y, z);
            if (found != null) return new EditTarget(TargetKind.PlayerStart, x, y, z, found.Value.Color);
            return world.GetBlock(x, y, z).IsAir ? null : new EditTarget(TargetKind.Block, x, y, z);
        }
        // A deliberately offset preview is an explicit coordinate, even if empty.
        if (offset) return hasHighlight_ ? at(placementCellX_,placementCellY_,placementCellZ_) : null;
        if (selectedPlayerStart_ is { } chosen && PlayerStarts.Find(world, chosen) is { } chosenStart)
            return new EditTarget(TargetKind.PlayerStart, chosenStart.X, chosenStart.Y, chosenStart.Z, chosenStart.Color);
        if (hasSelectedObject_ && FindMoveObjectAt(world, selectedAnchorX_, selectedAnchorY_, selectedAnchorZ_) != null)
            return new EditTarget(TargetKind.Object, selectedAnchorX_, selectedAnchorY_, selectedAnchorZ_);
        if (hasHighlight_ && at(placementCellX_, placementCellY_, placementCellZ_) is { } target && target.Kind != TargetKind.Block) return target;
        return hasRaycastHit_ ? at(hitCellX_,hitCellY_,hitCellZ_) : null;
    }

    // O turns the aimed tile 90 degrees about the vertical (the plate-rotation metadata): a side
    // fan or wind tile then blows along Z instead of X (M3D-0005), a saw or sign faces the
    // other way. Undoable.
    private bool HandleTurn(World world)
    {
        if (!Pressed(EditorKey.Turn)) return false;
        var target = CurrentEditTarget(world);
        if (target == null) return true;
        var (kind,x,y,z,color) = target;
        if (kind==TargetKind.PlayerStart)
        {
            var start = PlayerStarts.Find(world, color)!.Value;
            var turned = start with { QuarterTurns = (byte)((start.QuarterTurns + 1) % 4) };
            EditCommand turnStart = new();
            turnStart.Kind=EditKind.SpawnPointEdit;
            turnStart.SpawnColor=color;
            turnStart.SpawnBefore = new SpawnPointState(true,x,y,z,start.QuarterTurns);
            turnStart.SpawnAfter = new SpawnPointState(true,x,y,z,turned.QuarterTurns);
            PlayerStarts.Set(world,turned);
            commandStack_.Push(turnStart);
            MarkMutated();
            return true;
        }
        var icon = world.GetBlock(x,y,z).Type;
        ReadOnlySpan<int> noRoom = [0,0,0,0];
        bool objectTurns = kind != TargetKind.Block ||
            kFrontModelIcons.Contains(icon) ||
            IsSignModelIcon(icon) || SingleTexturedSide(icon,0,noRoom) >= 0;
        int before = objectTurns ? ObjectQuarterTurns(world,x,y,z) : QuarterTurns(world,x,y,z);
        int after = objectTurns ? (before+1)%4 : (before&1)^1;
        if (objectTurns) SetObjectQuarterTurns(world,x,y,z,after);
        else SetQuarterTurns(world,x,y,z,after);
        EditCommand command = new();
        command.Kind = EditKind.TurnEdit;
        command.X=x; command.Y=y; command.Z=z;
        command.TurnBefore=before; command.TurnAfter=after;
        command.TurnObject=objectTurns;
        commandStack_.Push(command);
        MarkMutated();
        return true;
    }

    private bool HandleSkyRegion(World world)
    {
        const uint kRegionCount = 32;
        uint before = world.SkyRegion;
        if (palettePress_.Action == PaletteAction.SelectSkyRegion)
        {
            if (palettePress_.SkyRegion < 0 ||
                palettePress_.SkyRegion >= (int)kRegionCount)
            {
                return true;
            }
            SetSkyRegion(world, (uint)palettePress_.SkyRegion);
            return true;
        }

        int direction = 0;
        if (Pressed(EditorKey.SkyPrevious))
        {
            direction = -1;
        }
        else if (Pressed(EditorKey.SkyNext))
        {
            direction = 1;
        }
        if (direction == 0)
        {
            return false;
        }

        SetSkyRegion(world, direction < 0 ? (before + kRegionCount - 1) % kRegionCount : (before + 1) % kRegionCount);
        return true;
    }

    private void SetSkyRegion(World world, uint after)
    {
        uint before = world.SkyRegion;
        if (after == before) return;
        world.SkyRegion = after;
        commandStack_.Push(new EditCommand { Kind = EditKind.SkyRegionEdit, SkyRegionBefore = before, SkyRegionAfter = after });
        MarkMutated();
    }

    private bool HandleObjectEditing(Camera camera, int viewportWidth, int viewportHeight, World world)
    {
        if (Pressed(EditorKey.Select))
        {
            hasSelectedObject_ = false;
            selectedPlayerStart_ = null;
            // Cursor/NumPad targeting chooses the same start as O/Remove, even off screen.
            if (CurrentEditTarget(world) is { Kind: TargetKind.PlayerStart } target)
            {
                selectedPlayerStart_=target.Color;
                return true;
            }
            float bestDistance = kObjectPickRadius * kObjectPickRadius;
            foreach (var record in MoveObjects.Collect(world))
            {
                Vector3 renderPosition = new(
                    record.PosStartX - (float)WorldRuntime.kWorldCenterX,
                    record.PosStartY,
                    record.PosStartZ - (float)WorldRuntime.kWorldCenterZ);
                float projectedX = 0.0f;
                float projectedY = 0.0f;
                if (!Hud.ProjectWorldToHudSpace(
                    renderPosition, camera.View, camera.Projection,
                    viewportWidth, viewportHeight, out projectedX, out projectedY))
                {
                    continue;
                }
                float dx = projectedX - kHudCenterX;
                float dy = projectedY - kHudCenterY;
                float distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    hasSelectedObject_ = true;
                    selectedObject_ = record;
                    selectedAnchorX_ = (ushort)(MathF.Floor(record.PosStartX));
                    selectedAnchorY_ = (ushort)(MathF.Floor(record.PosStartY));
                    selectedAnchorZ_ = (ushort)(MathF.Floor(record.PosStartZ));
                }
            }
            foreach (var start in PlayerStarts.Collect(world))
            {
                float x=0,y=0;
                if (!Hud.ProjectWorldToHudSpace(new Vector3((float)start.X-WorldRuntime.kWorldCenterX,(float)start.Y, (float)start.Z-WorldRuntime.kWorldCenterZ),camera.View,camera.Projection,
                    viewportWidth, viewportHeight, out x, out y)) continue;
                float dx=x-kHudCenterX,dy=y-kHudCenterY,distance=dx*dx+dy*dy;
                bool preferred=palette_.IsSpawnPointMode() && start.Color==palette_.SelectedPlayerStartColor();
                if (distance<bestDistance || (preferred && distance==bestDistance))
                {
                    bestDistance=distance;
                    hasSelectedObject_=false;
                    selectedPlayerStart_=start.Color;
                }
            }
            return true;
        }
        if (Pressed(EditorKey.Target) && hasSelectedObject_ && hasHighlight_)
        {
            MoveObjectRecord after = WithEndAt(selectedObject_, hitCellX_, hitCellY_, hitCellZ_);
            EditCommand command = new();
            command.Kind = EditKind.MoveObjectEdit;
            command.X = selectedAnchorX_;
            command.Y = selectedAnchorY_;
            command.Z = selectedAnchorZ_;
            command.ObjectBefore = selectedObject_;
            command.ObjectAfter = after;
            MoveObjects.Place(world, after);
            commandStack_.Push(command);
            selectedObject_ = after;
            MarkMutated();
            return true;
        }
        if (Pressed(EditorKey.CycleField) && hasSelectedObject_)
        {
            activeField_ = (EditableField)(
                ((int)activeField_ + 1) % kEditableFieldCount);
            return true;
        }
        if ((Pressed(EditorKey.IncreaseField) ||
            Pressed(EditorKey.DecreaseField)) &&
            hasSelectedObject_)
        {
            float sign =
                Pressed(EditorKey.IncreaseField) ? 1.0f : -1.0f;
            MoveObjectRecord? after =
                ApplyActiveFieldDelta(selectedObject_, sign);
            if (after != null)
            {
                EditCommand command = new();
                command.Kind = EditKind.MoveObjectEdit;
                command.X = selectedAnchorX_;
                command.Y = selectedAnchorY_;
                command.Z = selectedAnchorZ_;
                command.ObjectBefore = selectedObject_;
                command.ObjectAfter = after.Value;
                MoveObjects.Place(world, after.Value);
                commandStack_.Push(command);
                selectedObject_ = after.Value;
                MarkMutated();
            }
            return true;
        }
        if (Pressed(EditorKey.DeleteObject) && hasSelectedObject_)
        {
            RemoveObjectWithHistory(
                world, selectedObject_,
                selectedAnchorX_, selectedAnchorY_, selectedAnchorZ_);
            return true;
        }
        return false;
    }
}
