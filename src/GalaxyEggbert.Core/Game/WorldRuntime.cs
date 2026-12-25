using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

public sealed class WorldRuntime
{
    public const int kWorldCenterX = 50; // centers the 100-cell reference grid
    public const int kWorldCenterZ = 50;

    public World GetWorld() { return world_; }

    // Mutable access for test tooling (2026-07-10, plan.md E3D-MIG-134)
    // -- lets a verification tool carve a small guaranteed-shape test
    // column (e.g. a ledge over a pit) for blupih/blupit's real
    // downward/horizontal raycast, without depending on incidental
    // terrain shape elsewhere in the loaded world. Same mutability
    // precedent as GetMobileObjectsMutable() below.
    public World GetWorldMutable() { return world_; }

    // The cell of the fan TryConsumeFan() last took (world coordinates, as Blupi's): its piece
    // flies away from there (ModifDecor's ByeByeAdd, BD-0049).
    public Float3 LastConsumedFan() { return lastConsumedFan_; }

    public int GetSpawnTileX() { return spawnTileX_; }
    public int GetSpawnTileY() { return spawnTileY_; }
    public int GetSpawnTileZ() { return spawnTileZ_; }
    public bool HasExplicitSpawnPoint() { return hasExplicitSpawnPoint_; }
    public float GetSpawnYaw()
    {
        var start=PlayerStarts.Find(world_,PlayerStartColor.Yellow);
        return start?.Yaw ?? 0.0f;
    }
    public float GetSpawnRenderX()
    {
        return (float)(spawnTileX_ - kWorldCenterX);
    }
    public float GetSpawnRenderY()
    {
        return (float)(spawnTileY_);
    }
    public float GetSpawnRenderZ()
    {
        return (float)(spawnTileZ_ - kWorldCenterZ);
    }
    public int GetSkyRegion() { return skyRegion_; }
    // Real m_mission (2026-07-13, plan.md HUD-024), a direct pass-
    // through of Worlds::World::missionNumber() -- gates level-specific
    // logic such as the real training-hint overlay. 0 for worlds that
    // never set it (matches the real default for non-tutorial levels).
    public int GetMissionNumber() { return missionNumber_; }
    // The mission this world is played as, whatever its file says: a player's galaxy world
    // (BD-0119) is the mission of its place in the galaxy.
    public void OverrideMissionNumber(int mission)
    {
        missionNumber_ = mission;
        world_.MissionNumber = (uint)mission;
    }
    // Raw 20fps animation tick (2026-07-09) -- NOT a ready-to-index
    // frame number; TerrainRenderer::AnimIcon() divides it by each
    // tile type's own real tick divisor before indexing that type's
    // frame table. See Update()'s comment for why.
    public int GetAnimPhase() { return animPhase_; }

    // BigDecor: is a second 100x100 background tile layer in
    // mobile-eggbert level files (see mobile-eggbert-2d-reference.md
    // §2.3) — parsed and stored here (same icon-id-to-block-type
    // conversion as the main grid), but not yet rendered anywhere.
    // Recommended 3D treatment: Billboard, confirmed non-colliding — see
    // 15-3d-render-mapping-design.md §9.2. Row-major, [row*100 + col].
    // This legacy fixed grid is empty for `.vwr`; those worlds expose
    // sparse 3D BigDecor through GetBigDecorCells() instead.
    public List<BigDecorSpec> GetBigDecorCells()
    {
        return bigDecorCells_;
    }

    // The models' shapes by BigDecor icon (the game measures them when it loads the models).
    public void SetBigDecorShapes(BigDecorShapes shapes) { bigDecorShapes_ = shapes; }

    // The world's training-hint zones (HintZoneRecord.hpp), raw grid
    // cells, in record order; empty for worlds that have none.
    public List<HintZoneRecord> GetHintZones() { return hintZones_; }

    // MoveObject records (pickups, enemies, platform lifts, crates) --
    // from a mobile-eggbert .txt file's MoveObject: lines, OR from a
    // hand-authored `.vwr` world's embedded GalaxyEggbert::MoveObjectRecord
    // entries (2026-07-09, see MoveObjectRecord.hpp -- unlike BigDecor:,
    // MoveObjects ARE representable directly in the 3D format itself, via
    // Worlds::World's block-extra-metadata mechanism). Rendered as
    // Billboard by default, UniformCube for platform lifts + crates --
    // see 15-3d-render-mapping-design.md §5 and
    // ObjectDefinitionRegistry's SolidCube render mode.
    public List<MobileObjSpec> GetMobileObjects() { return mobileObjects_; }

    // Mutable access for InteractionSystem (2026-07-10) -- patrol
    // movement, crate push, and pickup collection all need to modify
    // live object state in place every frame.
    public List<MobileObjSpec> GetMobileObjectsMutable() { return mobileObjects_; }

    private World world_ = new();
    private BigDecorShapes bigDecorShapes_ = new();
    private List<BigDecorSpec> bigDecorCells_ = new();
    private List<HintZoneRecord> hintZones_ = new();
    private List<MobileObjSpec> mobileObjects_ = new();
    private int spawnTileX_ = 0;
    private int spawnTileY_ = 1;
    private int spawnTileZ_ = 0;
    private bool hasExplicitSpawnPoint_ = false;
    private int skyRegion_ = 0;
    private int missionNumber_ = 0;
    private float animTimer_ = 0.0f;
    private int animPhase_ = 0;
    private Float3 lastConsumedFan_ = new();

    // What the original's loader imposes whatever a world file says (Decor::Read,
    // Decor.cpp:11366-11370): a big creature (54) rests 152 ticks at each end, the length of
    // its rest animation (ObjectIcons.cpp), during which it is deadly.
    private static void ForceOriginalTiming(MobileObjSpec spec)
    {
        if (spec.Type == ObjectType.ObjectType54)
        {
            spec.TimeStopStartTicks = 152.0f;
            spec.TimeStopEndTicks = 152.0f;
        }
    }

    // Loads a genuinely 3D, hand-authored world from the engine-agnostic
    // `.vwr` binary format (plan.md E3D-MIG-058). Since header v2
    // (2026-07-09, NEXT.md §3), the format carries a real skyRegion
    // field (Worlds::World::skyRegion(), see World Format.md) -- unlike
    // LoadFromMobileEggbertFile()'s region= parsing, this is a genuine
    // binary header field, not text. Spawn point still has no `.vwr`
    // equivalent and resets to 0. Returns true on success; on failure
    // the world is left empty (all air).
    public bool LoadFromVwrFile(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        return LoadFromVwrBytes(bytes);
    }

    public bool LoadFromVwrBytes(ReadOnlySpan<byte> bytes)
    {
        try
        {
            world_ = World.LoadFromBytes(bytes);
            UpgradeLegacySawFloors(world_);
        }
        catch (Exception)
        {
            return false;
        }

        spawnTileX_ = 0;
        spawnTileY_ = 1;
        spawnTileZ_ = 0;
        hasExplicitSpawnPoint_ = false;
        bigDecorCells_.Clear();

        // Found 2026-07-17 (hub/mission-progression system): a world switch
        // at runtime previously leaked the PREVIOUS world's animation phase
        // into the newly-loaded one (animPhase_/animTimer_ were never part
        // of "per-world state" before there was any such thing as switching
        // worlds at runtime) -- cosmetic only (animated tiles would start
        // mid-cycle instead of at phase 0), but still a real bug now that
        // LoadFromVwrFile() is called more than once per process lifetime.
        animPhase_ = 0;
        animTimer_ = 0.0f;

        ResyncFromWorld();
        return true;
    }

    // Re-derives skyRegion_/missionNumber_/mobileObjects_ from
    // whatever is CURRENTLY in the loaded World -- no disk I/O, unlike
    // LoadFromVwrFile() above (plan.md EDITOR-109). Lets the in-game
    // editor's live GetWorldMutable() edits (block AND MoveObject
    // placement/removal alike) show up immediately without a real
    // save-then-reload round trip. Deliberately does NOT touch
    // bigDecor_ or animPhase_/animTimer_. Spawn coordinates ARE
    // re-derived because EDITOR-125 makes them live world metadata.
    // LoadFromVwrFile() itself calls this after loading, so both paths
    // share one implementation.
    public void ResyncFromWorld()
    {
        // .vwr header v2 (2026-07-09) carries a real skyRegion field now --
        // unlike spawn point (still no .vwr equivalent), this one no longer
        // needs to reset to 0.
        skyRegion_ = (int)(world_.SkyRegion);
        missionNumber_ = (int)(world_.MissionNumber);
        if (world_.HasSpawnPoint)
        {
            spawnTileX_ = (int)(world_.SpawnX);
            spawnTileY_ = (int)(world_.SpawnY);
            spawnTileZ_ = (int)(world_.SpawnZ);
            hasExplicitSpawnPoint_ = true;
        }
        else
        {
            spawnTileX_ = 0;
            spawnTileY_ = 1;
            spawnTileZ_ = 0;
            hasExplicitSpawnPoint_ = false;
        }

        hintZones_ = HintZones.Collect(world_);

        bigDecorCells_.Clear();
        foreach (var record in BigDecors.Collect(world_))
        {
            bigDecorCells_.Add(new(
                (float)(record.X - kWorldCenterX),
                (float)(record.Y),
                (float)(record.Z - kWorldCenterZ),
                record.Icon));
        }


        // Unlike BigDecor: (a mobile-eggbert .txt-only concept), MoveObjects
        // CAN be embedded directly in the 3D .vwr format itself, via
        // Worlds::World's block-extra-metadata mechanism (see
        // GalaxyEggbert::MoveObjectRecord, NEXT.md §8 -- "3D world format
        // move-object storage"). Convert each engine-agnostic
        // MoveObjectRecord (raw grid-space floats, see its own doc comment)
        // into this class's own MobileObjSpec shape, applying the same
        // kWorldCenterX/Z shift the .txt loader and GetBigDecor() callers
        // already apply -- MobileObjSpec's positions are render/camera
        // space, not raw grid space. Y is never shifted (matches BigDecor).
        mobileObjects_.Clear();
        foreach (var record in MoveObjects.Collect(world_))
        {
            if (!IsSupportedObjectType(record.Type) ||
                GetObjectDefinition(record.Type).PlacementKind == ObjectPlacementKind.Null)
            {
                continue;
            }
            MobileObjSpec spec = new();
            spec.Type = record.Type;
            spec.VisualIcon = record.VisualIcon;
            spec.PosStartX = record.PosStartX - (float)(kWorldCenterX);
            spec.PosStartY = record.PosStartY;
            spec.PosStartZ = record.PosStartZ - (float)(kWorldCenterZ);
            spec.PosEndX = record.PosEndX - (float)(kWorldCenterX);
            spec.PosEndY = record.PosEndY;
            spec.PosEndZ = record.PosEndZ - (float)(kWorldCenterZ);
            spec.Speed = record.Speed;
            spec.StepAdvanceTicks = record.StepAdvanceTicks;
            spec.StepRecedeTicks = record.StepRecedeTicks;
            spec.TimeStopStartTicks = record.TimeStopStartTicks;
            spec.TimeStopEndTicks = record.TimeStopEndTicks;
            ForceOriginalTiming(spec);
            spec.CurrentX = spec.PosStartX;
            spec.CurrentY = spec.PosStartY;
            spec.CurrentZ = spec.PosStartZ;
            mobileObjects_.Add(spec);
        }
    }

    // Real Blitz hazard timing (plan.md E3D-MIG-144, `Decor::BlitzActif`
    // per mobile-eggbert-reference/12-hazards-and-interactables.md): a
    // 100-tick cycle at this class's own 20-ticks/sec reference rate
    // (see Update()'s animPhase_ comment) -- lethal only on even ticks
    // within the first half of the cycle (a ~2.5s flicker at 25% duty
    // cycle), then fully inactive for the second half. Static/pure
    // (only needs an animPhase_ value, not a live instance) so a tool
    // can test the cycle math directly -- see
    // tools/VerifyInteractionSystem.cpp.
    public static bool IsBlitzActiveAtPhase(int animPhase)
    {
        int cycle = ((animPhase % 100) + 100) % 100; // defensive: handle a negative phase
        return cycle % 2 == 0 && cycle < 50;
    }

    // Real Crusher hazard timing (plan.md E3D-MIG-143, `Decor::
    // IsEcraseur` per mobile-eggbert-reference/12-hazards-and-
    // interactables.md, verified directly against Decor.cpp:7277-7288:
    // `m_time/3 % 10 <= 2`). The real check runs on `m_time` (a raw,
    // NOT `Config::ScaleDiv`-normalized frame counter -- an explicit
    // exception the reference doc calls out, unlike every other timer)
    // rather than this class's 20-ticks/sec `animPhase_` -- approximated
    // here by reusing `animPhase_` for the same divisor shape (still a
    // ~30% duty cycle), since the real unnormalized rate has no clean
    // equivalent at a fixed reference tick rate. Static/pure, same
    // reasoning as IsBlitzActiveAtPhase() above.
    public static bool IsCrusherActiveAtPhase(int animPhase)
    {
        int cycle = (((animPhase / 3) % 10) + 10) % 10; // defensive: handle a negative phase
        return cycle <= 2;
    }

    // Real vanishing/Temp tile timing (plan.md E3D-MIG-146, icon 324,
    // `Decor::IsPassIcon`/`IsBlocIcon` per Decor.cpp:7503-7538, verified
    // directly against source): solid 90% of the time, passable
    // (Blupi falls through) only during the last 2 of a raw, un-scaled
    // `m_time`-driven 20-value cycle (`m_time / 4 % 20 >= 18`) -- NOT
    // `Config::ScaleDiv`-normalized, an explicit exception the
    // reference doc calls out (same category as Crusher's own raw
    // `m_time`, see IsCrusherActiveAtPhase's comment). At this
    // project's Fps20 reference rate `Config::ScaleDiv(N) == N`
    // exactly, so raw `m_time` and this class's own 20-ticks/sec
    // `animPhase_` are numerically identical -- unlike Crusher, this
    // is an exact reuse, not an approximation. No per-cell phase
    // offset in the real source, so every Temp tile in a level blinks
    // in perfect lockstep -- this is why a single phase-only, static/
    // pure function (not a per-cell one) is correct here. Consumed by
    // `BlupiController::Step()`'s `tempPassable` parameter, not by
    // `GetGroundBlockType()` -- unlike lava/spikes/Blitz/saw/Crusher,
    // this changes whether the tile IS the ground at all (a
    // collision-shape question, not a "what am I standing on" query).
    public static bool IsTempPassableAtPhase(int animPhase)
    {
        int cycle = (((animPhase / 4) % 20) + 20) % 20; // defensive: handle a negative phase
        return cycle >= 18;
    }

    // Real mission-number arithmetic (plan.md hub/mission-progression
    // system, found 2026-07-17 via direct `Decor.cpp`/`Game1.cpp` read):
    // ComputeWorldSelectTarget() is what touching a real hub-screen
    // world-select marker (`BlockTypes::isWorldSelect()`, icons 158-165)
    // computes, contextually reinterpreted by the CURRENT mission
    // (`Decor.cpp`'s `Bye`-action handler): from the global hub
    // (mission==1), marker N selects world N*10; from within a world hub
    // (mission==X0), marker N selects sublevel X0+N. ComputeMissionBack()
    // is the real "go to this mission's own hub" formula, shared by
    // finishing a sublevel (`Win`-action handler, `mission/10*10`) and
    // the real `MissionBack`/`PauseBack` button (`Game1.cpp`): from a
    // hub already (mission%10==0), back goes to the global hub (1);
    // otherwise it's the same `mission/10*10`. Static/pure so a tool can
    // test the arithmetic directly, same reasoning as IsBlitzActiveAtPhase().
    // The return sign (index 199) leads from a world hub to the main hub, as in the
    // original; in the main hub, index 13 (BlockTypes::DemoPortal, Galaxy's own) leads
    // to the showcase, world 999.
    // In a player's galaxy (BD-0119) sign 13 is world 13's, as the other twelve: no showcase.
    public static int ComputeWorldSelectTarget(int currentMission, int selectIndex, bool galaxy = false)
    {
        if (currentMission == 1)
        {
            return selectIndex == 13 && !galaxy ? 999 : selectIndex * 10;
        }
        if (selectIndex == 199)
        {
            return 1;
        }
        return (currentMission / 10) * 10 + selectIndex;
    }

    public static int ComputeMissionBack(int currentMission)
    {
        if (currentMission % 10 == 0)
        {
            return 1;
        }
        return (currentMission / 10) * 10;
    }

    // Real win-exit formula (found 2026-07-17, `Decor.cpp:6411-6434`,
    // the `GalaxyEggbert::Def::BlupiAction::Win` mission handler) -- distinct from
    // ComputeMissionBack() above (which is only the real `else` branch
    // of this same handler, shared with `MissionBack`/`PauseBack`).
    // Real special cases: reaching the GLOBAL HUB's own exit
    // (mission==1) goes to the real final bonus world (199); reaching
    // mission 199's own exit is the true real ending (`m_term=-2`) --
    // this engine has no distinct "game complete" screen, so it's
    // simplified to loop back to the global hub (1) instead of
    // modeling a new terminal state. The real `m_bFoundCle`-gated
    // "found a level's hidden secret -> straight to the global hub"
    // case is a per-level hidden-pickup mechanic, out of scope here
    // (same "not attempted" precedent as every other hidden/secondary
    // mechanic this session) -- every other mission falls through to
    // ComputeMissionBack() exactly as the real `else` branch does.
    public static int ComputeWinExitTarget(int currentMission)
    {
        if (currentMission == 1)
        {
            return 199;
        }
        if (currentMission == 199)
        {
            return 1;
        }
        return ComputeMissionBack(currentMission);
    }

    // Real switch/saw linking (plan.md E3D-MIG-142, `Decor::ActiveSwitch`
    // per mobile-eggbert-reference/12-hazards-and-interactables.md,
    // verified directly against Decor.cpp:7131-7148). Call on an
    // edge-detected action-button press while Blupi is grounded; a
    // no-op (returns `std::nullopt`) unless he's standing directly on a
    // switch tile (`BlockTypes::Switch`/`SwitchOff`). On an actual
    // toggle: flips the switch tile's own block between the two (real
    // behavior: always toggles to the opposite of its current state,
    // this call itself has no separate "which way" parameter), then
    // scans a fixed 41-cell window (this switch's X ±20, same Y and Z
    // -- BlockTypes.hpp's own `isSwitch()` comment already documents
    // this exact real mapping) toggling every matching Saw/SawStopped
    // block it finds to match the new switch state. Returns the new
    // switch state (`true` = now on/`Switch`, `false` = now off/
    // `SwitchOff`) so the caller can play the matching real sound
    // (channel 77 "on"/76 "off") -- this method has no `Sound&`
    // parameter, same separation as `InteractionSystem`'s `LoseLife()`.
    public bool? TryActivateSwitch(float blupiX, float blupiY, float blupiZ, bool blupiOnGround)
    {
        if (!blupiOnGround)
        {
            return null;
        }
        // The original's switch is a tile in Blupi's own cell, in front of which he stands
        // (Decor::IsSwitch: his middle within it, 4 px from its sides). In 3D it is a block: the one
        // he stands on (a switch in the floor), or one beside him at his own height that his body
        // touches or stands in (a switch machine standing on the floor or in a wall; owner 2026-11-04,
        // OR-0067: only the block under him counted, so walking up to the machine did nothing; and
        // 2026-11-06, OR-0078: the machine is passable, he walks into it and his own cell was skipped).
        int blocksPerAxis = (int)(world_.BlocksPerAxis);
        float wx = blupiX + (float)(kWorldCenterX);
        float wz = blupiZ + (float)(kWorldCenterZ);
        int cx = (int)(Std.Lround(wx));
        int cz = (int)(Std.Lround(wz));
        int level = (int)(Std.Lround(blupiY));
        var isSwitchAt = (int x, int y, int z) =>
        {
            if (x < 0 || y < 0 || z < 0 || x >= blocksPerAxis || y >= blocksPerAxis || z >= blocksPerAxis)
            {
                return false;
            }
            var type = world_.GetBlock((ushort)(x), (ushort)(y),
                (ushort)(z))
                .Type;
            return type == BlockTypes.Switch || type == BlockTypes.SwitchOff;
        };
        // Reaching a machine from the next cell too (2026-11-07): he stops in front of it, his middle half a
        // cell from its footprint, and presses Action; the original's player stood in the tile itself.
        const float kReach = 0.55f;
        int gx = cx;
        int gy = level - 1;
        int gz = cz;
        if (!isSwitchAt(gx, gy, gz))
        {
            float best = kReach;
            bool found = false;
            for (int dz = -1; dz <= 1; ++dz)
            {
                for (int dx = -1; dx <= 1; ++dx)
                {
                    // Its own cell too: a switch at his height is walked into (the original's switch is a
                    // tile in Blupi's own cell, Decor::IsSwitch), and then he stands inside its block.
                    if (!isSwitchAt(cx + dx, level, cz + dz))
                    {
                        continue;
                    }
                    // His middle's distance from the block's footprint.
                    float ox = Std.Max(0.0f, MathF.Abs(wx - (float)(cx + dx)) - 0.5f);
                    float oz = Std.Max(0.0f, MathF.Abs(wz - (float)(cz + dz)) - 0.5f);
                    float distance = MathF.Sqrt(ox * ox + oz * oz);
                    if (distance <= best)
                    {
                        best = distance;
                        gx = cx + dx;
                        gy = level;
                        gz = cz + dz;
                        found = true;
                    }
                }
            }
            if (!found)
            {
                return null;
            }
        }
        var switchType = world_.GetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz))
            .Type;

        // Real behavior: always toggles to the opposite of its current
        // state (Decor.cpp's own call site passes `currentIcon == 385`).
        bool turningOn = (switchType == BlockTypes.SwitchOff);
        world_.SetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz),
            Block.Make(turningOn ? BlockTypes.Switch
            : BlockTypes.SwitchOff));

        // Real 41-cell window (Decor.cpp:7138-7147): this switch's X ±20,
        // same Y and Z -- BlockTypes.hpp's own isSwitch() comment already
        // documents this exact mapping.
        ushort sawFrom = turningOn ? BlockTypes.SawStopped
            : BlockTypes.Saw;
        ushort sawTo = turningOn ? BlockTypes.Saw
            : BlockTypes.SawStopped;
        int sawY=gy;
        if (world_.FindBlockExtraMetadata(gx,gy,gz,kLegacySwitchSawRowMetadataType) is [1] && gy+1<blocksPerAxis) ++sawY;
        for (int sx = gx - 20; sx <= gx + 20; ++sx)
        {
            if (sx < 0 || sx >= blocksPerAxis)
            {
                continue;
            }
            var sawBlock = world_.GetBlock((ushort)(sx),
                (ushort)(sawY),
                (ushort)(gz));
            if (sawBlock.Type == sawFrom)
            {
                world_.SetBlock((ushort)(sx), (ushort)(sawY),
                    (ushort)(gz), Block.Make(sawTo));
            }
        }

        return turningOn;
    }

    // Touching the recovered rotor blades consumes the fan and its wind column. The
    // housing/motor are safe. The caller retains the original death/immunity/effect rules.
    private readonly record struct FanMouth(ushort Fan, int Dx, int Dy, ushort Wind);

    public ushort? TryConsumeFan(float blupiX, float blupiY, float blupiZ)
    {
        // Decor::IsVentillo: blade contact consumes the fan and its wind column. The 3D
        // contact volume follows the recovered rotor geometry (FanGeometry.hpp); the old
        // whole-voxel face/top approximation also killed on the motor and safe housing.
                ReadOnlySpan<FanMouth> kFans = [
            new(BlockTypes.FanLeft, -1, 0, 110),
        new(BlockTypes.FanRight, 1, 0, 114),
        new(BlockTypes.FanUp, 0, 1, 118),
        new(BlockTypes.FanDown, 0, -1, 122),
        ];
        int n = (int)(world_.BlocksPerAxis);
        float wx = blupiX + (float)(kWorldCenterX);
        float wz = blupiZ + (float)(kWorldCenterZ);
        int gx = (int)(Std.Lround(wx));
        int gz = (int)(Std.Lround(wz));
        ushort IconAt(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= n || y >= n || z >= n)
            {
                return 0;
            }
            return world_.GetBlock((ushort)(x), (ushort)(y),
                (ushort)(z))
                .Type;
        };
        var turned = (int x, int y, int z) =>
        {
            return x >= 0 && y >= 0 && z >= 0 && x < n && y < n && z < n &&
                IsPlateRotated(world_, (ushort)(x), (ushort)(y),
                (ushort)(z));
        };
        float feet = blupiY - 0.5f;
        float head = feet + BlupiController.kHeadHeight;
        // The fan and the column of wind it blows go (ModifDecor(pos, -1) along the blast).
        var consume = (FanMouth mouth, int fx, int fy, int fz, bool alongZ) =>
        {
            int stepX = alongZ ? 0 : mouth.Dx;
            int stepZ = alongZ ? mouth.Dx : 0;
            world_.SetBlock((ushort)(fx), (ushort)(fy),
                (ushort)(fz), Block.Make(BlockTypes.Air));
            lastConsumedFan_ = new((float)(fx - kWorldCenterX), (float)(fy),
                (float)(fz - kWorldCenterZ));
            for (int x = fx + stepX, y = fy + mouth.Dy, z = fz + stepZ;; x += stepX, y += mouth.Dy, z += stepZ)
            {
                var icon = IconAt(x, y, z);
                if (icon < mouth.Wind || icon > mouth.Wind + 3)
                {
                    break;
                }
                world_.SetBlock((ushort)(x), (ushort)(y),
                    (ushort)(z), Block.Make(BlockTypes.Air));
            }
            return mouth.Fan;
        };
        // Search the fan models touched by the body, not the cell under his feet. Jumping
        // onto a side fan's housing is safe; only its swept blade annulus consumes it.
        for (int fx=Std.Max(0,gx-1); fx<=Std.Min(n-1,gx+1); ++fx)
            for (int fz=Std.Max(0,gz-1); fz<=Std.Min(n-1,gz+1); ++fz)
            for (int fy=Std.Max(0,(int)(MathF.Floor(feet))-1); fy<=Std.Min(n-1,(int)(MathF.Ceiling(head))+1); ++fy)
        {
            var @base=BlockDefinitionRegistry.Instance.Get(IconAt(fx,fy,fz)).Animation.BaseIcon;
            foreach (var mouth in kFans)
            {
                if (@base!=mouth.Fan) continue;
                bool rotated=turned(fx,fy,fz);
                bool alongZ=mouth.Dx!=0 && rotated;
                if (FanRotorTouchesBody(@base,rotated,wx-fx,feet-fy,wz-fz,
                    BlupiController.kBodyHalfWidth,BlupiController.kHeadHeight))
                    return consume(mouth,fx,fy,fz,alongZ);
            }
        }
        return null;
    }

    // Real teleporter pairing (plan.md E3D-MIG-147, `Decor::
    // SearchTeleporte` per Decor.cpp:7406-7429): a linear scan of the
    // entire grid for the first OTHER cell whose type equals `icon`
    // (330-333), excluding any candidate within `kEntryExclusionRadius`
    // grid units of `blupiX`/`Y`/`Z` (his position when he entered --
    // he's fully frozen for the whole real transit, so this is still
    // his position at completion time too) to skip the entry pillar he
    // just triggered. The real source uses an exact ~0.625-grid-unit/
    // 40-real-px distance threshold from the entry TILE's own position;
    // this uses a slightly larger radius from Blupi's own position
    // instead (he stands one cell below, not exactly at, the entry
    // pillar's own cell -- see `BlupiController::GetBlockTypeAbove()`'s
    // own comment), since a plain tile-equality skip would need the
    // entry pillar's own cell coordinates, which this method isn't
    // passed directly; a radius comfortably larger than "one cell away
    // from Blupi" but far smaller than realistic inter-pillar level-
    // design spacing achieves the same real intent. On a match, fills
    // `destX`/`Y`/`Z` with the position Blupi should land at -- one
    // grid cell BELOW the matched pillar in Y (the same real
    // relationship as the entry side: he stands in the open space
    // beneath a teleporter pillar, not inside/on top of it), at the
    // pillar's own X/Z as in the original (BD-0017; the caller's
    // contact grace keeps him from going straight back) -- and returns
    // true. Returns false if no other cell shares the icon anywhere in
    // the grid (real: Blupi simply regains control in place, a silent
    // no-op -- the caller doesn't need to do anything different, since
    // his position was never touched during the transit).
    public bool FindTeleportDestination(ushort icon, float blupiX, float blupiY, float blupiZ, out float destX, out float destY, out float destZ)
    {
        destX = destY = destZ = 0.0f;
        // See this method's own header comment for why a distance-from-
        // Blupi radius replaces the real source's exact entry-tile
        // equality check.
        const float kEntryExclusionRadius = 1.5f;
        int blocksPerAxis = (int)(world_.BlocksPerAxis);

        for (int gx = 0; gx < blocksPerAxis; ++gx)
        {
            for (int gy = 0; gy < blocksPerAxis; ++gy)
            {
                for (int gz = 0; gz < blocksPerAxis; ++gz)
                {
                    if (world_.GetBlock((ushort)(gx), (ushort)(gy),
                        (ushort)(gz))
                        .Type != icon)
                    {
                        continue;
                    }
                    float candX = (float)(gx) - (float)(kWorldCenterX);
                    float candZ = (float)(gz) - (float)(kWorldCenterZ);
                    float dx = candX - blupiX;
                    float dy = (float)(gy) - blupiY;
                    float dz = candZ - blupiZ;
                    if (dx * dx + dy * dy + dz * dz < kEntryExclusionRadius * kEntryExclusionRadius)
                    {
                        continue;
                    }
                    // Directly beneath the partner, as the original lands him (`newpos` =
                    // the tile's column, one row down; BD-0017). He does not go straight
                    // back: the arrival starts the contact grace (m_blupiPosHelico,
                    // Decor.cpp:6360), and a teleporter takes him only once he has left
                    // that spot (5594).
                    destX = candX;
                    destY = (float)(gy) - 1.0f;
                    destZ = candZ;
                    return true;
                }
            }
        }
        return false;
    }

    // Advances the animated-tile raw tick (20 fps, matching
    // mobile-eggbert's real Config::ScaleTime(1) reference rate -- fixed
    // 2026-07-09 from an incorrect flat 6 fps shared by every tile type;
    // TerrainRenderer::AnimIcon() now divides this raw tick by each
    // tile type's own real per-type divisor, see Update()'s .cpp
    // comment) and every MobileObjSpec's per-instance phase (same 20 fps
    // base rate, mobile-eggbert's original reference rate for
    // MoveObject animation).
    // Freeze only MoveObject clocks; terrain animation/hazard timing keeps running.
    public void Update(float dt, bool freezeObjects = false)
    {
        // Raw animation tick (2026-07-09, fixed from a flat 6fps clock
        // shared by every animated tile type -- reported live as "elements
        // animate too slowly"). Now advances at mobile-eggbert's real
        // reference tick rate, 20 ticks/sec (Config::ScaleTime(1)==1,
        // Decor.cpp/Config.hpp) -- the SAME base rate MobileObjSpec::phase
        // below already uses. TerrainRenderer::AnimIcon() divides this raw
        // tick by each tile type's own real divisor (Decor.cpp's per-type
        // ScaleDiv(N), e.g. Saw/Fan tick every raw tick == 50ms, Lava every
        // 2 == 100ms, Water1/Crusher every 3 == 150ms, Spike/Temp every 4 ==
        // 200ms) -- a flat 166ms/frame for all of them was simply wrong, not
        // just a stylistic simplification.
        animTimer_ += dt;
        const float kAnimTickPeriod = 1.0f / 20.0f;
        while (animTimer_ >= kAnimTickPeriod)
        {
            animTimer_ -= kAnimTickPeriod;
            ++animPhase_;
        }

        // MoveObject per-instance animation phase (2026-07-09) -- 20fps
        // reference tick rate, matching mobile-eggbert's Config::ScaleTime(1)
        // base (Decor.cpp's MoveObject phase fields advance by 1 per tick at
        // that reference rate; ScaleTime()/ScaleDiv() only rescale it for
        // other target FPS values, see Config.hpp).
        const float kMoveObjectPhaseTicksPerSecond = 20.0f;
        float phaseDelta = dt * kMoveObjectPhaseTicksPerSecond;
        if (!freezeObjects)
        {
            foreach (var obj in mobileObjects_) obj.Phase += phaseDelta;
        }
    }

    // The solid BigDecor (IsSolidBigDecorIcon, Q-014) as boxes in raw grid coordinates: each
    // one's shape (SetBigDecorShapes; without one a column of kSolidBigDecorHeight cells over
    // its anchor) turned by its cell's quarter turns and placed on its cell. Solid for Blupi
    // (BlupiController::SetSolidBoxes) and for crates.
    public List<SolidBox> SolidBigDecorBoxes()
    {
        List<SolidBox> boxes = new();
                foreach (var decor in bigDecorCells_)
        {
            if (!IsSolidBigDecorIcon(decor.Icon))
            {
                continue;
            }
            float cx = decor.WorldX + (float)(kWorldCenterX);
            float cy = decor.WorldY;
            float cz = decor.WorldZ + (float)(kWorldCenterZ);
            int turns = ObjectQuarterTurns(world_, (ushort)(Std.Lround(cx)),
                (ushort)(Std.Lround(cy)),
                (ushort)(Std.Lround(cz)));
            if (!bigDecorShapes_.TryGetValue(decor.Icon, out var shape) || shape.Count == 0)
            {
                shape = [new(-0.5f, 0.5f, 0.0f, (float)SolidBigDecorHeight, -0.5f, 0.5f)];
            }
            foreach (var box in shape)
            {
                // A quarter turn about +Y as the model's (XNA CreateRotationY: x' = z, z' = -x).
                float minX = box.MinX, maxX = box.MaxX, minZ = box.MinZ, maxZ = box.MaxZ;
                for (int k = 0; k < turns; ++k)
                {
                    float nMinX = minZ, nMaxX = maxZ, nMinZ = -maxX, nMaxZ = -minX;
                    minX = nMinX;
                    maxX = nMaxX;
                    minZ = nMinZ;
                    maxZ = nMaxZ;
                }
                boxes.Add(new(cx + minX, cx + maxX, cy + box.MinY, cy + box.MaxY, cz + minZ, cz + maxZ));
            }
        }
        return boxes;
    }
}
