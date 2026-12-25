using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;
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

/// <summary>The in-game world editor. Not ported yet: this is only the outline the host talks to, and its browser leads straight back
/// to the menu.</summary>
public sealed class WorldEditor
{
    public sealed record EditTarget(EditTarget.EditKind Kind, ushort X, ushort Y, ushort Z, PlayerStartColor Color = PlayerStartColor.Yellow)
    {
        public enum EditKind { Block, Object, BigDecor, PlayerStart }
    }

    public struct BrowserRequest
    {
        public bool ShouldOpen, ShouldCreateNew, GalaxyImported, ShouldReturnToMenu;
        public string OpenPath, CreatePath;
        public int GalaxyMission;
    }

    public sealed class EditorPalette
    {
        public bool IsPopupOpen() => false;
        public bool IsPointerOverControl(MouseState mouse, int viewportWidth, int viewportHeight) => false;
    }

    private readonly EditorPalette palette_ = new();
    private bool browsing_ = true;
    private string worldPath_ = "";

    public EditorPalette Palette() => palette_;
    public void EnterBrowser(int gamerSlot) => browsing_ = true;
    public bool IsBrowsing() => browsing_;
    public void ExitBrowser() => browsing_ = false;
    public void ShowGalaxy() { }
    public void ShowSlots() { }
    public bool WantsText() => false;
    public List<QuadBatch.Rect> BrowserFocusTargets() => [];
    public void SetBrowserFocus(QuadBatch.Rect? rect) { }
    public void TypeKey(Keys key, bool shift) { }
    public EditTarget? CurrentEditTarget(World world) => null;
    public BrowserRequest UpdateBrowsing(MouseState mouse, int viewportWidth, int viewportHeight, bool backPressed = false) =>
        new() { ShouldReturnToMenu = true, OpenPath = "", CreatePath = "" };
    public void DrawBrowsing(GraphicsDevice device, int viewportWidth, int viewportHeight) { }
    public void EnterEditing(float startX, float startY, float startZ) { }
    public void SetWorldPath(string path) => worldPath_ = path;
    public string GetWorldPath() => worldPath_;
    public void ShowBrowserMessage(string message) { }
    public bool ConsumePlayTestRequested() => false;
    public void BeginOutsideSession(string backupDir, string keepCopyIn = "") { }
    public void EndOutsideSession() { }
    public bool ConsumeLeaveRequested() => true;
    public string ConsumeThumbnailRequest() => "";
    public void Update(KeyboardState keyboard, MouseState mouse, float dt, int viewportWidth, int viewportHeight, Camera camera, World world,
        EditorNavigation navigation = default) { }
    public bool ConsumeNeedsPresentationRebuild() => false;
    public Vector3 CameraTarget() => default;
    public void DrawWorldOverlays(GraphicsDevice device, Camera camera, World world) { }
    public void Draw(GraphicsDevice device, Camera camera, int viewportWidth, int viewportHeight, World world) { }
}

/// <summary>The editor's controls for a pad and for fingers. Not ported yet: keys and mouse pass through.</summary>
public sealed class EditorDeviceControls
{
    public struct Result
    {
        public KeyboardState Keyboard;
        public MouseState Mouse;
        public EditorNavigation Navigation;
    }

    public void Reset() { }
    public Result Update(KeyboardState keyboard, MouseState mouse, GamepadFrame pad, List<InputPad.TouchPoint> touches, bool touchCapable,
        bool editing, bool paletteOpen, int width, int height, float dt, Func<int, int, bool>? overPalette = null) =>
        new() { Keyboard = keyboard, Mouse = mouse };
    public void Draw(GraphicsDevice device, int width, int height) { }
}
