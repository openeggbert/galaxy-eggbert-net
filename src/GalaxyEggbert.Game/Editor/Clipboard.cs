using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;
using Key = (int X, int Y, int Z);

namespace GalaxyEggbert.Editor;

/// <summary>A copied box of cells with its objects and big decorations, positions from the box's lowest corner.</summary>
public sealed class Clipboard
{
    public struct Cell
    {
        public Cell() { }

        public Block Block;
        /// <summary>The quarter turns written for the block and for the object in the cell; -1: none written.</summary>
        public int PlateTurns = -1, ObjectTurns = -1;
        public int LegacySwitchRow = -1;
    }

    public record struct Decor(ushort Icon, int X, int Y, int Z);

    public int SizeX, SizeY, SizeZ;
    public Cell[] Cells = [];
    public List<MoveObjectRecord> Objects = [];
    public List<Decor> BigDecor = [];
    public int QuarterTurns;
    public bool Mirrored;

    public bool Empty() => Cells.Length == 0;
    public int Index(int x, int y, int z) => (x * SizeY + y) * SizeZ + z;
    public bool Transformed() => QuarterTurns % 4 != 0 || Mirrored;

    public Clipboard Copy()
    {
        var copy = (Clipboard)MemberwiseClone();
        copy.Cells = (Cell[])Cells.Clone();
        copy.Objects = [.. Objects];
        copy.BigDecor = [.. BigDecor];
        return copy;
    }
}

public static class Clipboards
{
    private static int TurnByte(World world, int x, int y, int z, ushort type)
    {
        var payload = world.FindBlockExtraMetadata((ushort)x, (ushort)y,
            (ushort)z, type);
        return payload is { Length: > 0 } ? payload[0] & 3 : -1;
    }

    // A side fan (126-128 blowing -X, 129-131 +X, BlockTypes.hpp) or the wind it blows (110-113,
    // 114-117), whose way along its axis a turn or a mirror can reverse.
    private static bool IsSideFanOrWind(ushort icon)
    {
        return (icon >= 110 && icon <= 117) || (icon >= 126 && icon <= 131);
    }

    private static ushort OtherWay(ushort icon)
    {
        if (icon >= 110 && icon <= 113) return (ushort)(icon + 4);
        if (icon >= 114 && icon <= 117) return (ushort)(icon - 4);
        if (icon >= 126 && icon <= 128) return (ushort)(icon + 3);
        if (icon >= 129 && icon <= 131) return (ushort)(icon - 3);
        return icon;
    }

    private static bool IsFrontModel(ushort icon)
    {
        return kFrontModelIcons.Contains(icon) || IsSignModelIcon(icon);
    }

    // The tiles whose drawing or blowing reads the plate turns (a plate's axis, a fan's or wind
    // tile's way, a saw's): every tile that is not a plain cube.
    private static bool ReadsPlateTurns(Block block)
    {
        return !block.IsAir && (IsSideFanOrWind(block.Type) ||
            GetBlockDefinition(block.Type).RenderMode != BlockRenderMode.UniformCube);
    }

    // A side fan or wind tile along X (its plate turns even) blows the other way once turned
    // a quarter (+X goes to -Z, which is the other icon turned) or mirrored.
    private static Block WithOtherWayAlongX(in Clipboard.Cell cell)
    {
        ushort icon = cell.Block.Type;
        if (cell.Block.IsAir || !IsSideFanOrWind(icon) || (Std.Max(cell.PlateTurns, 0) & 1) != 0)
        {
            return cell.Block;
        }
        return Block.Make(OtherWay(icon), cell.Block.Metadata);
    }

    // The cells an object or a BigDecor stands in (its turns are its cell's, type 5).
    private static HashSet<int> HeldCells(Clipboard clipboard)
    {
        HashSet<int> held = [];
        var add = (long x, long y, long z) => {
            if (x >= 0 && y >= 0 && z >= 0 && x < clipboard.SizeX && y < clipboard.SizeY && z < clipboard.SizeZ)
            {
                held.Add(clipboard.Index((int)x, (int)y, (int)z));
            }
        };
        foreach (var @object in clipboard.Objects)
        {
            add(Std.Lround(@object.PosStartX), Std.Lround(@object.PosStartY), Std.Lround(@object.PosStartZ));
        }
        foreach (var decor in clipboard.BigDecor)
        {
            add(decor.X, decor.Y, decor.Z);
        }
        return held;
    }

    private static Key AnchorOf(MoveObjectRecord record)
    {
        return new((int)MathF.Floor(record.PosStartX), (int)MathF.Floor(record.PosStartY), (int)MathF.Floor(record.PosStartZ));
    }

    public static Clipboard CopyBox(World world, BoxRegion box)
    {
        Clipboard clipboard = new();
        clipboard.SizeX = box.MaxX - box.MinX + 1;
        clipboard.SizeY = box.MaxY - box.MinY + 1;
        clipboard.SizeZ = box.MaxZ - box.MinZ + 1;
        clipboard.Cells = new Clipboard.Cell[clipboard.SizeX * clipboard.SizeY * clipboard.SizeZ];
        for (int x = 0; x < clipboard.SizeX; ++x)
        {
            for (int y = 0; y < clipboard.SizeY; ++y)
            {
                for (int z = 0; z < clipboard.SizeZ; ++z)
                {
                    int wx = box.MinX + x;
                    int wy = box.MinY + y;
                    int wz = box.MinZ + z;
                    ref var cell = ref clipboard.Cells[clipboard.Index(x, y, z)];
                    cell.Block = world.GetBlock((ushort)wx, (ushort)wy,
                        (ushort)wz);
                    cell.PlateTurns = TurnByte(world, wx, wy, wz, kPlateRotationMetadataType);
                    cell.ObjectTurns = TurnByte(world, wx, wy, wz, kObjectTurnMetadataType);
                    cell.LegacySwitchRow = TurnByte(world,wx,wy,wz,kLegacySwitchSawRowMetadataType);
                }
            }
        }
        var inBox = (int x, int y, int z) => {
            return x >= box.MinX && x <= box.MaxX && y >= box.MinY && y <= box.MaxY && z >= box.MinZ && z <= box.MaxZ;
        };
        foreach (var found in MoveObjects.Collect(world))
        {
            var record = found;
            Key anchor = AnchorOf(record);
            if (!inBox(anchor.X, anchor.Y, anchor.Z))
            {
                continue;
            }
            record.PosStartX -= box.MinX;
            record.PosStartY -= box.MinY;
            record.PosStartZ -= box.MinZ;
            record.PosEndX -= box.MinX;
            record.PosEndY -= box.MinY;
            record.PosEndZ -= box.MinZ;
            clipboard.Objects.Add(record);
        }
        foreach (var decor in BigDecors.Collect(world))
        {
            if (inBox(decor.X, decor.Y, decor.Z))
            {
                clipboard.BigDecor.Add(new Clipboard.Decor(decor.Icon, decor.X - box.MinX, decor.Y - box.MinY, decor.Z - box.MinZ));
            }
        }
        return clipboard;
    }

    public static Clipboard TurnedQuarter(Clipboard clipboard)
    {
        var turned = clipboard.Copy();
        turned.SizeX = clipboard.SizeZ;
        turned.SizeZ = clipboard.SizeX;
        HashSet<int> held = HeldCells(clipboard);
        float lastX = (float)(clipboard.SizeX - 1);
        for (int x = 0; x < clipboard.SizeX; ++x)
        {
            for (int y = 0; y < clipboard.SizeY; ++y)
            {
                for (int z = 0; z < clipboard.SizeZ; ++z)
                {
                    int from = clipboard.Index(x, y, z);
                    Clipboard.Cell cell = clipboard.Cells[from];
                    cell.Block = WithOtherWayAlongX(cell);
                    if (cell.PlateTurns >= 0 || ReadsPlateTurns(cell.Block))
                    {
                        cell.PlateTurns = (Std.Max(cell.PlateTurns, 0) + 1) & 3;
                    }
                    if (!IsFrontModel(cell.Block.Type) && (cell.ObjectTurns >= 0 || held.Contains(from)))
                    {
                        cell.ObjectTurns = (Std.Max(cell.ObjectTurns, 0) + 1) & 3;
                    }
                    turned.Cells[turned.Index(z, y, clipboard.SizeX - 1 - x)] = cell;
                }
            }
        }
        foreach (ref var @object in CollectionsMarshal.AsSpan(turned.Objects))
        {
            float startX = @object.PosStartX;
            float endX = @object.PosEndX;
            @object.PosStartX = @object.PosStartZ;
            @object.PosStartZ = lastX - startX;
            @object.PosEndX = @object.PosEndZ;
            @object.PosEndZ = lastX - endX;
        }
        foreach (ref var decor in CollectionsMarshal.AsSpan(turned.BigDecor))
        {
            int x = decor.X;
            decor.X = decor.Z;
            decor.Z = clipboard.SizeX - 1 - x;
        }
        turned.QuarterTurns = (clipboard.QuarterTurns + 1) % 4;
        return turned;
    }

    public static Clipboard MirroredX(Clipboard clipboard)
    {
        var mirrored = clipboard.Copy();
        float lastX = (float)(clipboard.SizeX - 1);
        for (int x = 0; x < clipboard.SizeX; ++x)
        {
            for (int y = 0; y < clipboard.SizeY; ++y)
            {
                for (int z = 0; z < clipboard.SizeZ; ++z)
                {
                    Clipboard.Cell cell = clipboard.Cells[clipboard.Index(x, y, z)];
                    cell.Block = WithOtherWayAlongX(cell);
                    if (cell.PlateTurns >= 0)
                    {
                        cell.PlateTurns = (4 - cell.PlateTurns) & 3;
                    }
                    if (cell.ObjectTurns >= 0)
                    {
                        cell.ObjectTurns = (4 - cell.ObjectTurns) & 3;
                    }
                    mirrored.Cells[mirrored.Index(clipboard.SizeX - 1 - x, y, z)] = cell;
                }
            }
        }
        foreach (ref var @object in CollectionsMarshal.AsSpan(mirrored.Objects))
        {
            @object.PosStartX = lastX - @object.PosStartX;
            @object.PosEndX = lastX - @object.PosEndX;
        }
        foreach (ref var decor in CollectionsMarshal.AsSpan(mirrored.BigDecor))
        {
            decor.X = clipboard.SizeX - 1 - decor.X;
        }
        mirrored.Mirrored = !clipboard.Mirrored;
        return mirrored;
    }

    public static EditCommand PasteBox(World world, Clipboard clipboard, int ox, int oy, int oz, bool keepUnderAir, Func<int> next)
    {
        EditCommand group = new();
        group.Kind = EditKind.Group;
        int n = (int)(world.BlocksPerAxis);
        var inWorld = (int x, int y, int z) => {
            return x >= 0 && y >= 0 && z >= 0 && x < n && y < n && z < n;
        };
        var inStamp = (int x, int y, int z) => {
            return x >= ox && y >= oy && z >= oz && x < ox + clipboard.SizeX && y < oy + clipboard.SizeY &&
                z < oz + clipboard.SizeZ;
        };

        SortedDictionary<Key, MoveObjectRecord> objectsBefore = [];
        foreach (var record in MoveObjects.Collect(world))
        {
            objectsBefore.TryAdd(AnchorOf(record), record);
        }
        SortedDictionary<Key, BigDecorRecord> decorBefore = [];
        foreach (var decor in BigDecors.Collect(world))
        {
            decorBefore.TryAdd(new Key(decor.X, decor.Y, decor.Z), decor);
        }

        // The blocks and their turns.
        EditCommand blocks = new();
        blocks.Kind = EditKind.BlockEdit;
        List<EditCommand> turns = new();
        var setTurns = (int x, int y, int z, bool @object, int wanted) => {
            var ux = (ushort)x;
            var uy = (ushort)y;
            var uz = (ushort)z;
            int had = Std.Max(
                TurnByte(world, x, y, z, @object ? kObjectTurnMetadataType : kPlateRotationMetadataType), 0);
            int want = Std.Max(wanted, 0);
            if (had == want)
            {
                return;
            }
            if (@object) SetObjectQuarterTurns(world, ux, uy, uz, want);
            else SetQuarterTurns(world, ux, uy, uz, want);
            EditCommand turn = new();
            turn.Kind = EditKind.TurnEdit;
            turn.X = ux;
            turn.Y = uy;
            turn.Z = uz;
            turn.TurnBefore = had;
            turn.TurnAfter = want;
            turn.TurnObject = @object;
            turns.Add(turn);
        };
        for (int x = 0; x < clipboard.SizeX; ++x)
        {
            for (int y = 0; y < clipboard.SizeY; ++y)
            {
                for (int z = 0; z < clipboard.SizeZ; ++z)
                {
                    int wx = ox + x;
                    int wy = oy + y;
                    int wz = oz + z;
                    if (!inWorld(wx, wy, wz))
                    {
                        continue;
                    }
                    ref readonly var cell = ref clipboard.Cells[clipboard.Index(x, y, z)];
                    bool keep = keepUnderAir && cell.Block.IsAir;
                    if (!keep)
                    {
                        var ux = (ushort)wx;
                        var uy = (ushort)wy;
                        var uz = (ushort)wz;
                        Block before = world.GetBlock(ux, uy, uz);
                        if (!(before == cell.Block))
                        {
                            world.SetBlock(ux, uy, uz, cell.Block);
                            blocks.BlockChanges.Add(new CellChange(ux, uy, uz, before, cell.Block));
                        }
                    }
                    // Under a kept empty cell, its own turns go only where the clipboard has some.
                    if (!keep || cell.PlateTurns >= 0)
                    {
                        setTurns(wx, wy, wz, false, cell.PlateTurns);
                    }
                    if (!keep || cell.ObjectTurns >= 0)
                    {
                        setTurns(wx, wy, wz, true, cell.ObjectTurns);
                    }
                    if (!keep || cell.LegacySwitchRow>=0)
                    {
                        EditCommand meta = new();
                        meta.Kind=EditKind.MetadataEdit;
                        (meta.X, meta.Y, meta.Z) = ((ushort)wx, (ushort)wy, (ushort)wz);
                        meta.MetadataType=kLegacySwitchSawRowMetadataType;
                        meta.MetadataBefore = world.FindBlockExtraMetadata(wx, wy, wz, meta.MetadataType);
                        if (cell.LegacySwitchRow==1) meta.MetadataAfter = [1];
                        if (!(meta.MetadataBefore ?? []).SequenceEqual(meta.MetadataAfter ?? []) || meta.MetadataBefore == null != (meta.MetadataAfter == null))
                        {
                            if (meta.MetadataAfter != null) world.SetBlockExtraMetadata(wx, wy, wz, meta.MetadataType, meta.MetadataAfter);
                            else world.RemoveBlockExtraMetadata(wx,wy,wz,meta.MetadataType);
                            turns.Add(meta);
                        }
                    }
                }
            }
        }

        // The objects and BigDecor: those of the box go (unless kept), the clipboard's come.
        SortedSet<Key> objectKeys = [];
        SortedSet<Key> decorKeys = [];
        if (!keepUnderAir)
        {
            foreach (var (key, record) in objectsBefore)
            {
                if (inStamp(key.X, key.Y, key.Z))
                {
                    MoveObjects.Remove(world, (ushort)(key.X), (ushort)(key.Y),
                        (ushort)(key.Z));
                    objectKeys.Add(key);
                }
            }
            foreach (var (key, decor) in decorBefore)
            {
                if (inStamp(key.X, key.Y, key.Z))
                {
                    BigDecors.Remove(world, decor.X, decor.Y, decor.Z);
                    decorKeys.Add(key);
                }
            }
        }
        foreach (var copied in clipboard.Objects)
        {
            var record = copied;
            record.PosStartX += (float)ox;
            record.PosStartY += (float)oy;
            record.PosStartZ += (float)oz;
            record.PosEndX += (float)ox;
            record.PosEndY += (float)oy;
            record.PosEndZ += (float)oz;
            Key anchor = AnchorOf(record);
            if (!inWorld(anchor.X, anchor.Y, anchor.Z))
            {
                continue;
            }
            foreach (var old in ObjectPlacement.RemoveEditorExitConflicts(world, record))
                objectKeys.Add(AnchorOf(old));
            MoveObjects.Place(world, record);
            objectKeys.Add(anchor);
        }
        foreach (var decor in clipboard.BigDecor)
        {
            var anchor = new Key(ox + decor.X, oy + decor.Y, oz + decor.Z);
            if (!inWorld(anchor.X, anchor.Y, anchor.Z))
            {
                continue;
            }
            BigDecors.Place(world, new BigDecorRecord(decor.Icon, (ushort)(anchor.X), (ushort)(anchor.Y),
                    (ushort)(anchor.Z)));
            decorKeys.Add(anchor);
        }

        // The edge pieces: round the stamp (its outer cells and the world's cells beside them), or
        // every cell placed when it was turned or mirrored (ED-0007, as a box fill).
        List<CellChange> placed = [.. blocks.BlockChanges];
        var adaptMid = (int x, int y, int z) => { AutoTile.AdaptMid(world, x, y, z, next, blocks.BlockChanges); };
        foreach (var change in placed)
        {
            int x = change.X;
            int y = change.Y;
            int z = change.Z;
            if (clipboard.Transformed())
            {
                AutoTile.AdaptBorder(world, x, y, z, next, blocks.BlockChanges);
                continue;
            }
            bool onShell = x == ox || y == oy || z == oz || x == ox + clipboard.SizeX - 1 ||
                y == oy + clipboard.SizeY - 1 || z == oz + clipboard.SizeZ - 1;
            if (!onShell)
            {
                continue;
            }
            adaptMid(x, y, z);
            Key[] kSides = [new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)];
            foreach (var side in kSides)
            {
                if (!inStamp(x + side.X, y + side.Y, z + side.Z))
                {
                    adaptMid(x + side.X, y + side.Y, z + side.Z);
                }
            }
        }

        if (blocks.BlockChanges.Count != 0)
        {
            group.Children.Add(blocks);
        }
        foreach (var turn in turns)
        {
            group.Children.Add(turn);
        }
        SortedDictionary<Key, MoveObjectRecord> objectsAfter = [];
        foreach (var record in MoveObjects.Collect(world))
        {
            objectsAfter.TryAdd(AnchorOf(record), record);
        }
        foreach (var key in objectKeys)
        {
            EditCommand command = new();
            command.Kind = EditKind.MoveObjectEdit;
            command.X = (ushort)(key.X);
            command.Y = (ushort)(key.Y);
            command.Z = (ushort)(key.Z);
            if (objectsBefore.TryGetValue(key, out var ObjectBefore)) command.ObjectBefore = ObjectBefore;
            if (objectsAfter.TryGetValue(key, out var ObjectAfter)) command.ObjectAfter = ObjectAfter;
            if (command.ObjectBefore != null || command.ObjectAfter != null)
            {
                group.Children.Add(command);
            }
        }
        SortedDictionary<Key, BigDecorRecord> decorAfter = [];
        foreach (var decor in BigDecors.Collect(world))
        {
            decorAfter.TryAdd(new Key(decor.X, decor.Y, decor.Z), decor);
        }
        foreach (var key in decorKeys)
        {
            EditCommand command = new();
            command.Kind = EditKind.BigDecorEdit;
            command.X = (ushort)(key.X);
            command.Y = (ushort)(key.Y);
            command.Z = (ushort)(key.Z);
            if (decorBefore.TryGetValue(key, out var BigDecorBefore)) command.BigDecorBefore = BigDecorBefore;
            if (decorAfter.TryGetValue(key, out var BigDecorAfter)) command.BigDecorAfter = BigDecorAfter;
            if (command.BigDecorBefore != null || command.BigDecorAfter != null)
            {
                group.Children.Add(command);
            }
        }
        return group;
    }
}
