using System;
using System.Collections.Generic;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Editor;

/// <summary>One cell changed by an edit, before and after.</summary>
public record struct CellChange(ushort X, ushort Y, ushort Z, Block Before, Block After);

public record struct SpawnPointState(bool Present, ushort X = 0, ushort Y = 0, ushort Z = 0, byte QuarterTurns = 0);

public enum EditKind { BlockEdit, MoveObjectEdit, SkyRegionEdit, SpawnPointEdit, MusicEdit, BigDecorEdit, TurnEdit, Group, MetadataEdit }

/// <summary>An edit already done to the world, with what undoes it. Only the fields of its kind say anything.</summary>
public sealed class EditCommand
{
    public EditKind Kind = EditKind.BlockEdit;
    public List<CellChange> BlockChanges = [];
    /// <summary>The cell the object, the big decoration, the turn or the metadata belongs to.</summary>
    public ushort X, Y, Z;
    public MoveObjectRecord? ObjectBefore, ObjectAfter;
    public BigDecorRecord? BigDecorBefore, BigDecorAfter;
    public uint SkyRegionBefore, SkyRegionAfter;
    public uint MusicBefore, MusicAfter;
    public SpawnPointState SpawnBefore, SpawnAfter;
    public PlayerStartColor SpawnColor = PlayerStartColor.Yellow;
    public int TurnBefore, TurnAfter;
    /// <summary>The turn is the object's in the cell, not the block's.</summary>
    public bool TurnObject;
    public ushort MetadataType;
    public byte[]? MetadataBefore, MetadataAfter;
    /// <summary>A group's commands, done in this order.</summary>
    public List<EditCommand> Children = [];
}

public sealed class EditCommandStack
{
    private const int kMaxDepth = 200;
    private readonly List<EditCommand> undoStack_ = [];
    private readonly List<EditCommand> redoStack_ = [];

    public int UndoCount => undoStack_.Count;
    public int RedoCount => redoStack_.Count;

    /// <summary>Remembers a command the caller has already carried out.</summary>
    public void Push(EditCommand command)
    {
        redoStack_.Clear();
        undoStack_.Add(command);
        if (undoStack_.Count > kMaxDepth) undoStack_.RemoveAt(0);
    }

    public bool Undo(World world) => Move(undoStack_, redoStack_, world, false);
    public bool Redo(World world) => Move(redoStack_, undoStack_, world, true);

    private static bool Move(List<EditCommand> from, List<EditCommand> to, World world, bool forward)
    {
        if (from.Count == 0) return false;
        var command = from[^1];
        from.RemoveAt(from.Count - 1);
        Apply(world, command, forward);
        to.Add(command);
        return true;
    }

    private static void Apply(World world, EditCommand command, bool forward)
    {
        switch (command.Kind)
        {
            case EditKind.BlockEdit:
                foreach (var change in command.BlockChanges)
                    world.SetBlock(change.X, change.Y, change.Z, forward ? change.After : change.Before);
                break;
            case EditKind.MoveObjectEdit:
                MoveObjects.Remove(world, command.X, command.Y, command.Z);
                if ((forward ? command.ObjectAfter : command.ObjectBefore) is { } record) MoveObjects.Place(world, record);
                break;
            case EditKind.SkyRegionEdit:
                world.SkyRegion = forward ? command.SkyRegionAfter : command.SkyRegionBefore;
                break;
            case EditKind.MusicEdit:
                world.MusicTrack = forward ? command.MusicAfter : command.MusicBefore;
                break;
            case EditKind.SpawnPointEdit:
                var spawn = forward ? command.SpawnAfter : command.SpawnBefore;
                if (spawn.Present) PlayerStarts.Set(world, new PlayerStart(command.SpawnColor, spawn.X, spawn.Y, spawn.Z, spawn.QuarterTurns));
                else PlayerStarts.Clear(world, command.SpawnColor);
                break;
            case EditKind.BigDecorEdit:
                BigDecors.Remove(world, command.X, command.Y, command.Z);
                if ((forward ? command.BigDecorAfter : command.BigDecorBefore) is { } decor) BigDecors.Place(world, decor);
                break;
            case EditKind.TurnEdit:
                int turn = forward ? command.TurnAfter : command.TurnBefore;
                if (command.TurnObject) SetObjectQuarterTurns(world, command.X, command.Y, command.Z, turn);
                else SetQuarterTurns(world, command.X, command.Y, command.Z, turn);
                break;
            case EditKind.Group:
                if (forward)
                    foreach (var child in command.Children) Apply(world, child, true);
                else
                    for (int i = command.Children.Count - 1; i >= 0; --i) Apply(world, command.Children[i], false);
                break;
            case EditKind.MetadataEdit:
                if ((forward ? command.MetadataAfter : command.MetadataBefore) is { } value)
                    world.SetBlockExtraMetadata(command.X, command.Y, command.Z, command.MetadataType, value);
                else
                    world.RemoveBlockExtraMetadata(command.X, command.Y, command.Z, command.MetadataType);
                break;
        }
    }
}
