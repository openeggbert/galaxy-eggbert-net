using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;
using static GalaxyEggbert.Net.NetRules;

namespace GalaxyEggbert.Net;

/// <summary>What a player's Blupi changes in the world, sent to the others, and theirs applied here (the
/// original's MODIFDECOR, OBJECTDELETE and OBJECTSTART, decmove.cpp:166-200). Each machine runs its own
/// world; around its step: Apply() every event that arrived, then Snapshot(), then the step, then Diff().
/// The others' changes are applied before the snapshot, so they are never sent back. The world's own objects
/// are known by their index (the same file loaded everywhere); what a player makes (IsReplicatedSpawn) by a
/// net id, its maker's place in the high byte.</summary>
public sealed class Replicator
{
    /// <summary>The most objects others' events add to a world (beyond its own); more are refused.</summary>
    public const int kMaxSpawned = 1024;

    private readonly List<ObjectType> baseTypes_ = [];
    private readonly List<bool> baseActive_ = [];
    private uint slot_ = 0;
    private int nextSpawn_ = 1;
    private uint revision_ = 0;
    private readonly List<bool> activeBefore_ = [];
    private readonly List<ObjectType> typeBefore_ = [];
    private readonly Dictionary<int, int> spawnIds_ = []; // object index -> net id (bombs)
    private readonly Dictionary<int, int> owners_ = [];   // object index -> the maker's place (another's)

    /// <summary>Events applied, and those refused (out of the world, an object that is not there).</summary>
    public int Applied { get; private set; }
    public int Refused { get; private set; }
    /// <summary>The block changes lost to an overflow of the world's journal (none expected: 256 a step).</summary>
    public int Missed { get; private set; }

    /// <summary>A match begins on the world as loaded; <paramref name="slot"/> the local player's place (0-3),
    /// <paramref name="firstSpawn"/> the first number of his spawned objects (one back in a match after a drop
    /// starts past those he made before, NextSpawnFor()).</summary>
    public void Begin(List<MobileObjSpec> objects, int slot, uint firstSpawn = 1)
    {
        baseTypes_.Clear();
        baseActive_.Clear();
        foreach (var obj in objects)
        {
            baseTypes_.Add(obj.Type);
            baseActive_.Add(obj.Active);
        }
        slot_ = (uint)(slot & 0x7f);
        nextSpawn_ = (int)Math.Clamp(firstSpawn, 1u, 0xffffffu);
        revision_ = 0;
        activeBefore_.Clear();
        typeBefore_.Clear();
        spawnIds_.Clear();
        owners_.Clear();
        Applied = Refused = Missed = 0;
    }

    /// <summary>The place (0-3) of the player who made the object at <paramref name="index"/> (another's bomb, his
    /// shot), -1 for the world's own and ours.</summary>
    public int OwnerOf(int index) => owners_.TryGetValue(index, out int owner) ? owner : -1;

    public void Apply(in WorldEvent e, World world, List<MobileObjSpec> objects)
    {
        switch (e.Kind)
        {
            case EventKind.BlockChanged:
            {
                // Inside the world, and a block the game knows (another's packet holds anything).
                int n = world.BlocksPerAxis;
                if (e.A < 0 || e.B < 0 || e.C < 0 || e.A >= n || e.B >= n || e.C >= n || e.D < 0 || e.D > 0xFFFF ||
                    !BlockDefinitionRegistry.IsSupported(new Block((ushort)e.D).Type))
                    break;
                world.SetBlock(e.A, e.B, e.C, new Block((ushort)e.D));
                ++Applied;
                return;
            }
            case EventKind.ObjectRetired:
                // The world's own object, still itself here (its slot not reused by something else).
                if (e.Id < 0 || e.Id >= objects.Count || e.Id >= baseTypes_.Count || objects[e.Id].Type != baseTypes_[e.Id] ||
                    spawnIds_.ContainsKey(e.Id))
                    break;
                objects[e.Id].Active = false;
                ++Applied;
                return;
            case EventKind.ObjectSpawned:
            {
                // What a player lays or fires, and not without end (a free slot, or room for kMaxSpawned more).
                bool room = objects.Exists(o => !o.Active) || objects.Count < baseTypes_.Count + kMaxSpawned;
                if (!IsReplicatedSpawn(e.A) || !room) break;
                var spec = new MobileObjSpec { Type = (ObjectType)e.A, Phase = 0.0f, Active = true };
                spec.PosStartX = spec.PosEndX = spec.CurrentX = e.X;
                spec.PosStartY = spec.PosEndY = spec.CurrentY = e.Y;
                spec.PosStartZ = spec.PosEndZ = spec.CurrentZ = e.Z;
                if (spec.Type == ObjectType.ObjectType23)
                {
                    // Another player's shot: on its way (InteractionSystem's MakeBullet), and his, not
                    // ours -- it kills the Blupi of this machine it meets.
                    spec.PosEndX = (float)e.B / 256.0f;
                    spec.PosEndY = (float)e.C / 256.0f;
                    spec.PosEndZ = (float)e.D / 256.0f;
                    float dist = Std.Max(Std.Max(MathF.Abs(spec.PosEndX - spec.PosStartX), MathF.Abs(spec.PosEndY - spec.PosStartY)),
                        MathF.Abs(spec.PosEndZ - spec.PosStartZ));
                    spec.PatrolStep = 2;
                    spec.PatrolTime = 0.0f;
                    spec.StepAdvanceTicks = 5.0f * dist;
                    spec.FiredByBlupi = false;
                }
                // As the game places what Blupi lays: the first free slot (InteractionSystem::TryPerso).
                int index = objects.FindIndex(o => !o.Active);
                if (index < 0)
                {
                    index = objects.Count;
                    objects.Add(spec);
                }
                else objects[index].CopyFrom(spec);
                spawnIds_.Remove(index);
                if (IsPersistentSpawn(e.A)) spawnIds_[index] = e.Id;
                owners_[index] = (int)(((uint)e.Id >> 24) & 0x7f);
                ++Applied;
                return;
            }
            case EventKind.SpawnRetired:
                foreach (var (index, id) in spawnIds_)
                {
                    if (id != e.Id) continue;
                    if (index < objects.Count) objects[index].Active = false;
                    spawnIds_.Remove(index);
                    ++Applied;
                    return;
                }
                break;
        }
        ++Refused;
    }

    public void Snapshot(World world, List<MobileObjSpec> objects)
    {
        revision_ = world.BlockRevision;
        activeBefore_.Clear();
        typeBefore_.Clear();
        foreach (var obj in objects)
        {
            activeBefore_.Add(obj.Active);
            typeBefore_.Add(obj.Type);
        }
    }

    public List<WorldEvent> Diff(World world, List<MobileObjSpec> objects)
    {
        var events = new List<WorldEvent>();
        if (world.BlockRevision != revision_)
        {
            var changes = world.BlockChangesSince(revision_);
            if (!changes.Known) ++Missed;
            else
            {
                // A cell changed twice in a step is sent as it ends.
                var last = new SortedDictionary<(int, int, int), ushort>();
                foreach (var cell in changes.Cells) last[(cell.X, cell.Y, cell.Z)] = cell.NewRaw;
                foreach (var (where, raw) in last)
                    events.Add(new WorldEvent(EventKind.BlockChanged, 0, where.Item1, where.Item2, where.Item3, raw));
            }
            revision_ = world.BlockRevision;
        }
        for (int i = 0; i < objects.Count; ++i)
        {
            bool wasActive = i < activeBefore_.Count && activeBefore_[i];
            var wasType = i < typeBefore_.Count ? typeBefore_[i] : default;
            bool active = objects[i].Active;
            var type = objects[i].Type;
            bool gone = wasActive && (!active || type != wasType);
            if (spawnIds_.TryGetValue(i, out int spawned))
            {
                if (gone)
                {
                    events.Add(new WorldEvent(EventKind.SpawnRetired, spawned));
                    spawnIds_.Remove(i);
                }
            }
            else if (gone && i < baseTypes_.Count && wasType == baseTypes_[i])
                events.Add(new WorldEvent(EventKind.ObjectRetired, i));
            // A shot is sent when it is his own (the others' arrive as theirs, not his).
            bool ownShot = type != ObjectType.ObjectType23 || objects[i].FiredByBlupi;
            if (active && IsReplicatedSpawn((int)type) && ownShot && (!wasActive || type != wasType))
            {
                var e = new WorldEvent(EventKind.ObjectSpawned, (int)((slot_ << 24) | (uint)(nextSpawn_++ & 0xffffff)), (int)type)
                {
                    X = objects[i].CurrentX, Y = objects[i].CurrentY, Z = objects[i].CurrentZ,
                };
                if (type == ObjectType.ObjectType23)
                {
                    e.B = Std.Lround(objects[i].PosEndX * 256.0f);
                    e.C = Std.Lround(objects[i].PosEndY * 256.0f);
                    e.D = Std.Lround(objects[i].PosEndZ * 256.0f);
                }
                events.Add(e);
                if (IsPersistentSpawn(e.A)) spawnIds_[i] = e.Id;
                owners_.Remove(i); // ours now
            }
        }
        Snapshot(world, objects);
        return events;
    }

    /// <summary>One back in the match (Galaxy's, Q-022): what changed since the start, as events he applies to the
    /// world loaded fresh (<paramref name="start"/>, the world as the match began): the blocks changed, the
    /// world's objects gone, the spawned ones still there (with their makers' numbers).</summary>
    public List<WorldEvent> Rejoining(World start, World world, List<MobileObjSpec> objects)
    {
        var events = new List<WorldEvent>();
        int n = world.BlocksPerAxis;
        if (start.BlocksPerAxis == n)
            for (int z = 0; z < n; ++z)
                for (int y = 0; y < n; ++y)
                    for (int x = 0; x < n; ++x)
                    {
                        ushort raw = world.GetBlock(x, y, z).RawValue;
                        if (raw != start.GetBlock(x, y, z).RawValue) events.Add(new WorldEvent(EventKind.BlockChanged, 0, x, y, z, raw));
                    }
        // The world's own objects gone (taken, blown, their place now another's), before the spawned
        // ones take free places.
        for (int i = 0; i < baseTypes_.Count && i < objects.Count; ++i)
        {
            if (!baseActive_[i]) continue;
            if (objects[i].Active && objects[i].Type == baseTypes_[i] && !spawnIds_.ContainsKey(i)) continue;
            events.Add(new WorldEvent(EventKind.ObjectRetired, i));
        }
        foreach (var (index, id) in spawnIds_.OrderBy(s => s.Key))
        {
            if (index >= objects.Count || !objects[index].Active) continue;
            var o = objects[index];
            events.Add(new WorldEvent(EventKind.ObjectSpawned, id, (int)o.Type) { X = o.CurrentX, Y = o.CurrentY, Z = o.CurrentZ });
        }
        return events;
    }

    /// <summary>Past every number of <paramref name="slot"/>'s spawned objects known here.</summary>
    public uint NextSpawnFor(int slot)
    {
        // Numbers this machine knows of the slot's objects; a margin for its shots (never kept here).
        uint place = (uint)(slot & 0x7f);
        uint highest = slot_ == place ? (uint)nextSpawn_ : 0;
        foreach (int id in spawnIds_.Values)
            if ((((uint)id >> 24) & 0x7f) == place) highest = Std.Max(highest, (uint)id & 0xffffff);
        return Std.Min(0xffffffu, highest + 0x10000);
    }
}
