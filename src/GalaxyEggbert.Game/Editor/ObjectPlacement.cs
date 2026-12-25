using System;
using System.Collections.Generic;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Editor;

/// <summary>An object put into the world by the editor: one of the cell's, and one way out in the whole world.</summary>
public static class ObjectPlacement
{
    public static (ushort X, ushort Y, ushort Z) EditorObjectAnchor(in MoveObjectRecord r) =>
        ((ushort)MathF.Floor(r.PosStartX), (ushort)MathF.Floor(r.PosStartY), (ushort)MathF.Floor(r.PosStartZ));

    /// <summary>A placed way out takes the world's other one away; those are given back.</summary>
    public static List<MoveObjectRecord> RemoveEditorExitConflicts(World world, in MoveObjectRecord incoming)
    {
        List<MoveObjectRecord> removed = [];
        if (!GetObjectDefinition(incoming.Type).LevelExit) return removed;
        var destination = EditorObjectAnchor(incoming);
        foreach (var old in MoveObjects.Collect(world))
        {
            var anchor = EditorObjectAnchor(old);
            if (GetObjectDefinition(old.Type).LevelExit && anchor != destination)
            {
                MoveObjects.Remove(world, anchor.X, anchor.Y, anchor.Z);
                removed.Add(old);
            }
        }
        return removed;
    }

    /// <summary>Places the object and tells what undoes it.</summary>
    public static EditCommand PlaceObjectForEditor(World world, in MoveObjectRecord incoming)
    {
        var group = new EditCommand { Kind = EditKind.Group };
        foreach (var old in RemoveEditorExitConflicts(world, incoming))
        {
            var (x, y, z) = EditorObjectAnchor(old);
            group.Children.Add(new EditCommand { Kind = EditKind.MoveObjectEdit, X = x, Y = y, Z = z, ObjectBefore = old });
        }
        var at = EditorObjectAnchor(incoming);
        var place = new EditCommand { Kind = EditKind.MoveObjectEdit, X = at.X, Y = at.Y, Z = at.Z };
        foreach (var old in MoveObjects.Collect(world))
            if (EditorObjectAnchor(old) == at)
            {
                place.ObjectBefore = old;
                break;
            }
        place.ObjectAfter = incoming;
        MoveObjects.Place(world, incoming);
        group.Children.Add(place);
        return group.Children.Count == 1 ? group.Children[0] : group;
    }
}
