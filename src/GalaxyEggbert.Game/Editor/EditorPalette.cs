using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Editor;

public enum PlacementKind { Block, Object, SpawnPoint, BigDecor }

public enum PaletteAction
{
    None, Stop, PlayTest, PlacementXMinus, PlacementXPlus, PlacementYMinus, PlacementYPlus, PlacementZMinus, PlacementZPlus,
    PlaceSelection, DeleteAtTarget, SelectSkyRegion, SelectMusicTrack,
}

/// <summary>The editor's menus of things to place, and what is chosen from them.</summary>
public sealed class EditorPalette
{
    public struct UpdateResult()
    {
        public PaletteAction Action = PaletteAction.None;
        public bool ClickConsumed = false;
        public int SkyRegion = -1, MusicTrack = -1;
        /// <summary>An item to place was picked (pasting stops).</summary>
        public bool Picked = false;
    }

    public bool IsNotYetImplementedNoticeVisible()
    {
        return notYetImplementedSeconds_ > 0.0f;
    }
    public bool IsPopupOpen() { return openCategory_ >= 0; }

    public ushort SelectedBlockType()
    {
        return (ushort)selectedBlockType_;
    }

    public bool IsObjectMode()
    {
        return placementKind_ == PlacementKind.Object;
    }

    public bool IsSpawnPointMode()
    {
        return placementKind_ == PlacementKind.SpawnPoint;
    }
    public PlayerStartColor SelectedPlayerStartColor() { return selectedPlayerStartColor_; }

    public bool IsBigDecorMode()
    {
        return placementKind_ == PlacementKind.BigDecor;
    }

    public PlacementKind SelectedPlacementKind()
    {
        return placementKind_;
    }

    public ObjectType SelectedObjectType()
    {
        return (ObjectType)selectedObjectType_;
    }

    public ushort SelectedObjectVisualIcon()
    {
        return (ushort)selectedObjectVisualIcon_;
    }

    // The button.png glyph of the entry last chosen (the menu's identity of an item: the lifts'
    // four speeds share one object type).
    public int SelectedButtonIcon()
    {
        return selectedButtonIcon_;
    }

    public ushort SelectedBigDecorIcon()
    {
        return (ushort)selectedBigDecorIcon_;
    }

    // Selects a block icon as a click on its palette entry does (scripted checks).
    public void SelectBlock(ushort blockType)
    {
        selectedBlockType_ = blockType;
        blockPicked_ = true;
        placementKind_ = PlacementKind.Block;
    }

    // Selects an object type as a click on its palette entry does (scripted checks).
    public void SelectObject(ObjectType type)
    {
        selectedObjectType_ = (int)type;
        selectedObjectVisualIcon_ = 0;
        placementKind_ = PlacementKind.Object;
    }

    // Selects a BigDecor icon as a click on its palette entry does (scripted checks).
    public void SelectBigDecor(ushort icon)
    {
        selectedBigDecorIcon_ = icon;
        placementKind_ = PlacementKind.BigDecor;
    }

    public void SetSelectedSkyRegion(uint skyRegion)
    {
        selectedSkyRegion_ = (int)skyRegion;
    }

    public void SetSelectedMusicTrack(uint musicTrack)
    {
        selectedMusicTrack_ = (int)musicTrack;
    }

    private readonly List<PaletteCategory> categories_ = PaletteCategories.ConfirmedBlockCategories();
    private int openCategory_ = -1;
    private int selectedBlockType_ = BlockTypes.RockPile;
    // A block was picked from the palette (a lift then wears it, BD-0082; before, the default look).
    private bool blockPicked_ = false;
    private int selectedObjectType_ = (int)ObjectType.ObjectType6;
    private int selectedObjectVisualIcon_ = 0;
    private int selectedButtonIcon_ = 0;
    private int selectedBigDecorIcon_ = 0;
    private PlayerStartColor selectedPlayerStartColor_ = PlayerStartColor.Yellow;
    private PlacementKind placementKind_ = PlacementKind.Block;
    private int selectedSkyRegion_ = 0;
    private int selectedMusicTrack_ = 0;
    private float notYetImplementedSeconds_ = 0.0f;

    private EditorPaletteLayout layout_ = new();
    private EditorPaletteInput input_ = new();
    private EditorPaletteRenderer renderer_ = new();

    public EditorPalette() => categories_.Add(PaletteCategories.GalaxyBackgroundCategory());

    private static readonly PaletteCategory kNoCategory = new();
    private PaletteCategory Content => openCategory_ >= 0 && openCategory_ < categories_.Count ? categories_[openCategory_] : kNoCategory;
    private EditorPaletteInput.State InputState => new(categories_.Count, Content.ButtonIconIds.Length, openCategory_);

    // True while the pointer is over a palette control (button, category, item).
    public bool IsPointerOverControl(MouseState mouse, int viewportWidth, int viewportHeight)
    {
        return input_.IsOverControl(mouse, layout_, InputState, viewportWidth, viewportHeight);
    }

    public UpdateResult Update(MouseState mouse, int viewportWidth, int viewportHeight, float elapsedSeconds = 0.0f)
    {
        notYetImplementedSeconds_ = Std.Max(
            0.0f, notYetImplementedSeconds_ - Std.Max(0.0f, elapsedSeconds));

        EditorPaletteInput.Result pointer =
            input_.Update(mouse, layout_, InputState, viewportWidth, viewportHeight);

        UpdateResult result = new();
        result.ClickConsumed = pointer.ClickConsumed;
        if (pointer.Hit == EditorPaletteInput.HitKind.None)
        {
            return result;
        }

        switch (pointer.Hit)
        {
            case EditorPaletteInput.HitKind.DeleteTool:
            result.Action = PaletteAction.DeleteAtTarget;
            break;
            case EditorPaletteInput.HitKind.PlayTest:
            result.Action = PaletteAction.PlayTest;
            break;
            case EditorPaletteInput.HitKind.Stop:
            result.Action = PaletteAction.Stop;
            break;
            case EditorPaletteInput.HitKind.PlacementButton:
            {
                PaletteAction[] actions = [
                    PaletteAction.PlacementXMinus,
                    PaletteAction.PlacementXPlus,
                    PaletteAction.PlacementYMinus,
                    PaletteAction.PlacementYPlus,
                    PaletteAction.PlacementZMinus,
                    PaletteAction.PlacementZPlus,
                    PaletteAction.PlaceSelection,
                ];
                if (pointer.Index >= 0 &&
                    pointer.Index < EditorPaletteLayout.PlacementButtonCount)
                {
                    result.Action = actions[pointer.Index];
                }
                break;
            }
            case EditorPaletteInput.HitKind.Category:
            openCategory_ = openCategory_ == pointer.Index ? -1 : pointer.Index;
            break;
            case EditorPaletteInput.HitKind.ContentItem:
            {
                var content = Content;
                int index = pointer.Index;
                if (index >= content.SkyRegionIds.Length &&
                    index < content.MusicTrackIds.Length &&
                    content.MusicTrackIds[index] >= 0)
                {
                    result.Action = PaletteAction.SelectMusicTrack;
                    result.MusicTrack = content.MusicTrackIds[index];
                    selectedMusicTrack_ = result.MusicTrack;
                    break;
                }
                if (index >= 0 && index < content.SkyRegionIds.Length)
                {
                    result.Action = PaletteAction.SelectSkyRegion;
                    result.SkyRegion = content.SkyRegionIds[index];
                    selectedSkyRegion_ = result.SkyRegion;
                    break;
                }
                result.Picked = true; // a block, an object, a BigDecor or the spawn point to place
                int blockType = index >= 0 && index < content.IconIds.Length ?
                    content.IconIds[index] : 0;
                int objectType = index >= 0 && index < content.ObjectTypeIds.Length ?
                    content.ObjectTypeIds[index] : 0;
                int spawnPoint =
                    index >= 0 && index < content.SpawnPointIds.Length ?
                    content.SpawnPointIds[index] : 0;
                int bigDecorIcon =
                    index >= 0 && index < content.BigDecorIconIds.Length ?
                    content.BigDecorIconIds[index] : 0;
                selectedButtonIcon_ = index >= 0 && index < content.ButtonIconIds.Length ?
                    content.ButtonIconIds[index] : 0;
                if (spawnPoint > 0)
                {
                    selectedPlayerStartColor_ = (PlayerStartColor)(spawnPoint - 1);
                    placementKind_ = PlacementKind.SpawnPoint;
                    openCategory_ = -1;
                }
                else if (bigDecorIcon > 0)
                {
                    selectedBigDecorIcon_ = bigDecorIcon;
                    placementKind_ = PlacementKind.BigDecor;
                    openCategory_ = -1;
                }
                else if (objectType > 0 &&
                    GetObjectDefinition((ObjectType)objectType).PlacementKind == ObjectPlacementKind.Direct)
                {
                    selectedObjectType_ = objectType;
                    int visualIcon =
                        index >= 0 && index < content.ObjectVisualIconIds.Length ?
                        content.ObjectVisualIconIds[index] : 0;
                    // A negative id takes the look of the selected block: -1 always; -2 (the lifts)
                    // once a block was picked, else the default look (0), the lift tile (BD-0082).
                    selectedObjectVisualIcon_ =
                        visualIcon == -2 ? (blockPicked_ ? selectedBlockType_ : 0)
                        : (visualIcon < 0 ? selectedBlockType_ : visualIcon);
                    placementKind_ = PlacementKind.Object;
                    openCategory_ = -1;
                }
                else if (blockType > 0 &&
                    BlockDefinitionRegistry.IsSupported((ushort)blockType))
                {
                    selectedBlockType_ = blockType;
                    blockPicked_ = true;
                    placementKind_ = PlacementKind.Block;
                    openCategory_ = -1;
                }
                else
                {
                    notYetImplementedSeconds_ = 2.0f;
                }
                break;
            }
            case EditorPaletteInput.HitKind.None:
            break;
        }
        return result;
    }

    public void Draw(GraphicsDevice device, int viewportWidth, int viewportHeight, bool stopConfirmArmed, (int X, int Y, int Z)? preview,
        List<string> statusLines, List<EditorPaletteRenderer.ViewLabel> viewLabels)
    {
        renderer_.Draw(device, layout_, new EditorPaletteRenderer.State
        {
            Categories = categories_,
            Content = Content,
            OpenCategory = openCategory_,
            SelectedBlockType = selectedBlockType_,
            SelectedObjectType = selectedObjectType_,
            SelectedSkyRegion = selectedSkyRegion_,
            SelectedMusicTrack = selectedMusicTrack_,
            SelectedBigDecorIcon = selectedBigDecorIcon_,
            SelectedButtonIcon = selectedButtonIcon_,
            Placement = placementKind_,
            NoticeVisible = notYetImplementedSeconds_ > 0.0f,
            StopConfirmArmed = stopConfirmArmed,
            Preview = preview,
            StatusLines = statusLines,
            ViewLabels = viewLabels,
        }, viewportWidth, viewportHeight);
    }
}
