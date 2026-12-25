using System;
using System.Globalization;
using GalaxyEggbert.Editor;
using System.Text;
using System.IO;
using Microsoft.Xna.Framework.Media;
using Microsoft.Xna.Framework.Input.Touch;
using Microsoft.Xna.Framework.Input;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

public sealed partial class GalaxyEggbertGame
{
    // GalaxyEggbertGame: the autoplay steps, the missions and worlds loaded (campaign, editor, galaxy, title scene) and the phases. Split out of GalaxyEggbertGame.cpp.

    private void StepAutoplay()
    {

        const float kDegreesPerRadian = 57.2957795f;
        AutoplayState state = new();
        state.Tick = autoplayTick_++;
        state.X = blupi_.GetX() + WorldRuntime.kWorldCenterX;
        state.Y = blupi_.GetY();
        state.Z = blupi_.GetZ() + WorldRuntime.kWorldCenterZ;
        state.YawDegrees = blupi_.GetYaw() * kDegreesPerRadian;
        state.OnGround = blupi_.IsOnGround();
        state.Dead = blupi_.IsDeathLocked();
        state.Ghost = blupi_.IsGhost();
        state.Anim = (int)(blupi_.GetAnimState());
        state.ExitReached = interaction_.ExitReached();
        state.Blitz = ((worldRuntime_.GetAnimPhase() % 100) + 100) % 100;
        state.Temp = (((worldRuntime_.GetAnimPhase() / 4) % 20) + 20) % 20;
        state.Crush = (((worldRuntime_.GetAnimPhase() / 3) % 10) + 10) % 10;
        if (autoplaySwitchMission_ != worldRuntime_.GetMissionNumber())
        {
            autoplaySwitchMission_ = worldRuntime_.GetMissionNumber();
            autoplaySwitchPresses_ = 0;
            autoplaySawsTurning_ = -1;
        }
        if (autoplaySawsTurning_ < 0)
        {
            var world = worldRuntime_.GetWorld();
            int n = world.BlocksPerAxis;
            autoplaySawsTurning_ = 0;
            for (int z = 0; z < n; ++z)
                for (int y = 0; y < n; ++y)
                for (int x = 0; x < n; ++x)
                if (world.GetBlock((ushort)x, (ushort)y, (ushort)z).Type == BlockTypes.Saw) ++autoplaySawsTurning_;
        }
        state.SwitchPresses = autoplaySwitchPresses_;
        state.SawsTurning = autoplaySawsTurning_;
        state.Phase = phase_;
        state.Mission = worldRuntime_.GetMissionNumber();
        state.Treasures = interaction_.TreasuresCollected();
        state.Eggs = interaction_.LifeEggCount();
        state.Lives = interaction_.Lives();
        state.Keys = interaction_.Key1Count() + interaction_.Key2Count() + interaction_.Key3Count();
        state.Dynamite = interaction_.DynamiteCount();
        state.Vehicle = (int)(blupi_.GetVehicleMode());
        state.Power = (int)blupi_.GetSecretPower();
        state.NetPaused = NetRemotePaused() ? 1 : 0;
        state.NetPlayers = NetOthersPresent();
        foreach (var @object in worldRuntime_.GetMobileObjects())
        {
            if (@object.Active && GetObjectDefinition(@object.Type).SemanticKind == ObjectSemanticKind.Lift)
            {
                state.Lifts.Add(new(@object.CurrentX + WorldRuntime.kWorldCenterX,
                    LiftRiderCenterY(@object.CurrentY),
                    @object.CurrentZ + WorldRuntime.kWorldCenterZ));
            }
            var kind = GetObjectDefinition(@object.Type).SemanticKind;
            if (@object.Active && (kind == ObjectSemanticKind.Enemy || kind == ObjectSemanticKind.Projectile))
            {
                state.Enemies.Add(new(@object.CurrentX + WorldRuntime.kWorldCenterX, @object.CurrentY,
                    @object.CurrentZ + WorldRuntime.kWorldCenterZ));
            }
            if (@object.Active && @object.Type == ObjectType.ObjectType12)
            {
                state.Crates.Add(new(@object.CurrentX + WorldRuntime.kWorldCenterX, @object.CurrentY,
                    @object.CurrentZ + WorldRuntime.kWorldCenterZ));
            }
        }
        AutoplayKeys keys = autoplay_!.Step(state);
        if (autoplay_.TakeHashRequest())
        {
            if (NetMatchActive()) NetLogWorldHash();
            else LogWorldHash();
        }
        string said = autoplay_.TakeSayRequest();
        if (said.Length != 0 && NetMatchActive())
        {
            NetStartMatchTyping();
            NetSay(said);
        }
        HashSet<Keys> down = [];
        if (keys.Up) down.Add(Keys.Up);
        if (keys.Down) down.Add(Keys.Down);
        if (keys.Left) down.Add(Keys.Left);
        if (keys.Right) down.Add(Keys.Right);
        if (keys.Jump) down.Add(Keys.LeftControl);
        if (keys.Action) down.Add(Keys.Space);
        if (keys.Crouch) down.Add(Keys.LeftShift);
        if (keys.LookUp) down.Add(Keys.RightShift);
        if (keys.Fire) down.Add(Keys.F);
        if (keys.Pause) down.Add(Keys.Escape);
        if (keys.CheatKeyboard) down.Add(CheatKeyboard.kHoldKey);
        if (keys.Confirm) down.Add(Keys.Enter);
        if (keys.Step) down.Add(Keys.F2);
        autoplayPointer_ = keys;
        if (keys.Letter >= 'a' && keys.Letter <= 'z')
            down.Add((Keys)((int)Keys.A + keys.Letter - 'a'));
        autoplayKeys_ = new KeyboardState([.. down]);
        autoplayTrace_!.Write(autoplay_.TakeLog());
        autoplayTrace_.Flush();
        if (autoplay_.Finished)
        {
            autoplayTrace_.Dispose();
            autoplayTrace_ = null;
            autoplayExitCode_ = autoplay_.Passed ? 0 : 1;
            Log($"autoplay {(autoplay_.Passed ? "passed" : "FAILED")} after {state.Tick} ticks (autoplay_trace.txt).");
            Exit();
        }
    }

    // Decor::AdaptDoors() for the hub loaded: slides up the doors unlocked (or all, with
    // cheatDoors_), sound 33, and shows the completed worlds' signs. Returns where Blupi
    // starts in a world hub: past the last door opened.
    private HubArrival? AdaptHubDoors(int missionNumber)
    {
        // Decor::AdaptDoors(): m_doors[] from the save (IsMissionDoorUnlocked), or every door with
        // the opendoors cheat (Decor::CheatAction(OpenDoors) flips m_bCheatDoors and adapts again).
        var terrain = worldRuntime_.GetWorldMutable();
        var adapted = HubDoors.Adapt(
            terrain, missionNumber, (int index) => { return saveData_.IsMissionDoorUnlocked(index); },
            cheatDoors_);
        foreach (var gold in adapted.GoldDoors)
        {
            InteractionSystem.OpenDoor(worldRuntime_, gold.X, gold.Y, gold.Z, sound_);
        }
        foreach (var sign in adapted.CompletedSigns)
        {
            var x = (ushort)sign.X;
            var y = (ushort)sign.Y;
            var z = (ushort)sign.Z;
            terrain.SetBlock(x, y, z, Block.Make((ushort)
                HubDoors.CompletedWorldSignIcon(terrain.GetBlock(x, y, z).Type)));
        }
        HubArrival? arrival = null;
        foreach (var door in adapted.MissionDoors)
        {
            InteractionSystem.OpenDoor(worldRuntime_, door.Door.X, door.Door.Y, door.Door.Z, sound_);
            if (HubDoors.ArrivalPastDoor(worldRuntime_.GetWorld(), door.Door, door.Sign) is { } past)
            {
                arrival = past;
            }
        }
        return arrival;
    }

    // Spawn/respawn with the current terrain and object support checked before input.
    private void PlaceBlupi(float x, float y, float z)
    {
        blupi_.SetPosition(x, y, z);
        // As before Step(), crate support must reflect the objects' current positions.
        List<Float3> crateCells = [];
        foreach (var obj in worldRuntime_.GetMobileObjects())
        {
            if (obj.Active && GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.StaticObstacle)
            {
                crateCells.Add(new(obj.CurrentX + WorldRuntime.kWorldCenterX, obj.CurrentY,
                    obj.CurrentZ + WorldRuntime.kWorldCenterZ));
            }
        }
        blupi_.SetCrateCells(crateCells);
        blupi_.SettleOnGround(worldRuntime_.GetWorld(),
            WorldRuntime.IsTempPassableAtPhase(worldRuntime_.GetAnimPhase()));
    }

    // Loads `worlds3d/world{missionNumber:03d}.vwr`, rebuilds the
    // terrain/background presentation, resets `blupi_`/`interaction_`
    // to fresh per-level defaults (preserving lives -- the one real
    // state that survives a mission change, real `PlayPrepare()`
    // resets everything else: vehicle mode, secret powers, keys,
    // dynamite, treasure count), repositions Blupi at the spawn
    // convention every hand-authored world in this engine shares
    // (world (0,1,0)), and persists the new mission via `saveData_`.
    // Used by every real mission-transition trigger: world-select
    // portal contact, exit-reached (`WinLostReturn`), `PauseBack`,
    // `PauseRestart` (reloads the CURRENT mission fresh), Init's
    // `PLAY` (mission 1), and Resume's `CONTINUE` (the saved mission).
    // A no-op (logs and returns) if the target `.vwr` file doesn't
    // exist -- same graceful-failure shape as the initial `LoadContent()`
    // load.
    private void LoadMission(int missionNumber, string? validatedBytes = null, string? validatedPath = null)
    {
        // A demo shows one mission: where play would go on to another, the demo (or its recording)
        // ends instead, with nothing loaded or saved (DemoReplay.hpp).
        if ((demoActive_ && demoSessionLive_) || demoRecording_)
        {
            demoEndRequested_ = true;
            // The player's recording ends as its replay will (here); the mission follows once it
            // is written (EndPlayerRecording()).
            if (demoRecording_ && demoRecordByPlayer_) deferredMission_ = missionNumber;
            return;
        }
        if (!replayingResume_)
        {
            DeleteResumeFile();
            pendingResume_ = null;
            recordingResume_ = false;
        }
        StopFreecam();
        titleSceneActive_ = false;
        titleSceneRequested_ = false;
        winCheerActive_ = false;
        pendingSkate_ = new();
        teleportArrivalGuard_ = false;
        accelWaitZero_ = true; // StartMission(): the first tilt waits for a level device
        string path = validatedPath ?? MissionPath(missionNumber);
        string? bytes = validatedBytes ?? ReadWorldBytes(path);
        if (bytes == null || !worldRuntime_.LoadFromVwrBytes(Encoding.Latin1.GetBytes(bytes)))
        {
            Log($"LoadMission({missionNumber}): {path} not found or failed to load — staying on the current mission.");
            return;
        }
        loadedMissionPath_ = path;
        loadedMissionHash_ = ResumeLog.HashBytes(bytes);
        if (demoRecordArmed_ && demoRecordByPlayer_) demoRecordWorldBytes_ = bytes;
        // A replay keeps the recorded identity, including hub rules, even from a cached file.
        if (galaxyGamer_ >= 0 || demoActive_) worldRuntime_.OverrideMissionNumber(missionNumber);

        RebuildWorldPresentation();

        // The hubs (Decor::AdaptDoors(), MainSwitchInitialize(), HubDoors.hpp): the doors that
        // are open slide up as the hub appears (sound 33, as in the original and the video), the
        // signs of completed worlds change, and Blupi starts past the last door opened in a world
        // hub, or beside the sign of the world he last played in the main hub.
        // A warp (the cheat) goes there with the player's progress as it is: no last world, no saved
        // mission, nothing saved (WarpTo()); nor does a replay's load, its log's start holding the save
        // as this world's own load left it (BeginResume(): a warped world's replay keeps it too).
        if (missionNumber != 1 && !loadKeepsProgress_)
        {
            saveData_.LastWorld = missionNumber / 10;
        }
        HubArrival? hubArrival = AdaptHubDoors(missionNumber);
        if (missionNumber == 1)
        {
            var lastWorldSigns = HubDoors.FindWorldSigns(worldRuntime_.GetWorld(), saveData_.LastWorld);
            if ((lastWorldSigns.Count != 0))
            {
                hubArrival = HubDoors.ArrivalBesideSign(worldRuntime_.GetWorld(), lastWorldSigns[0]);
            }
        }
        RefreshTerrainMeshIfChanged();

        // Real PlayPrepare() (Decor.cpp:381-429): every mission load resets
        // vehicle mode, all 4 secret powers, Invert, Ghost, keys, dynamite
        // count, and recounts this world's own treasures from scratch --
        // ONLY lives (m_nbVies) survive. `interaction_`/`blupi_` are plain
        // value members (not pointers), so reassigning fresh defaults is a
        // real reset, not a partial one -- same idiom already used
        // elsewhere in this class for "start over" semantics.
        int preservedLives = interaction_.Lives();
        interaction_ = new InteractionSystem();
        interaction_.SetLives(preservedLives);
        missionSeed_ = replayingResume_ ? resumeLog_.Start.Seed
            : demoActive_     ? demo_.Log.Start.Seed
            : (uint)Random.Shared.NextInt64(0, 1L << 32);
        interaction_.SeedRandom(missionSeed_);
        blupi_ = new BlupiController();
        // A fresh Blupi knows no BigDecor: give him the solid ones again (M3D-0006). They were set
        // only by RebuildWorldPresentation(), before this reset, so in play every house, tree and
        // statue let him through (BD-0080, the owner's report of 2026-11-06).
        blupi_.SetSolidBoxes(worldRuntime_.SolidBigDecorBoxes());
        wasInHelicopter_ = false;
        hideGhosts_.Clear();
        hideGhostTracking_ = false;

        if (worldRuntime_.HasExplicitSpawnPoint())
        {
            PlaceBlupi(
                worldRuntime_.GetSpawnRenderX(), worldRuntime_.GetSpawnRenderY(),
                worldRuntime_.GetSpawnRenderZ());
            blupi_.SetYaw(worldRuntime_.GetSpawnYaw());
        }
        else if (galaxyGamer_ >= 0)
        {
            // A galaxy world made before its start was set: where the editor's play-test puts him.
            PlaceBlupi(CustomWorldStorage.kEditorStarterSpawnRenderX, CustomWorldStorage.kEditorStarterSpawnY,
                CustomWorldStorage.kEditorStarterSpawnRenderZ);
        }
        else
        {
            PlaceBlupi(0.0f, 1.0f, 0.0f);
        }
        if (hubArrival is { } arrived)
        {
            PlaceBlupi((float)(arrived.Cell.X - WorldRuntime.kWorldCenterX),
                (float)arrived.Cell.Y,
                (float)(arrived.Cell.Z - WorldRuntime.kWorldCenterZ));
            blupi_.SetYaw(arrived.Yaw);
        }
        chaseCamera_.Reset(blupi_.GetYaw()); // a new world starts with the camera behind him
        cameraSmoothedInitialized_ = false;  // ... there at once, not easing over from the last world

        missionStartPending_ = !replayingResume_ && !demoActive_;
        if (!loadKeepsProgress_)
        {
            saveData_.MissionNumber = missionNumber;
            SavePlayerData();
        }

        Log($"LoadMission({missionNumber}): loaded {path}.");
    }

    // Loads a player-authored custom world (plan.md EDITOR-107) for
    // editing -- NOT a mission (no hub/door-gating scan, no
    // saveData_ mission-number persistence, unlike LoadMission()
    // above; these are sandbox worlds outside the real 78-mission
    // structure). Used by the browser's Open/New actions. A no-op
    // (logs and returns) if @p path fails to load, same graceful-
    // failure shape as LoadMission(). On success: rebuilds the
    // terrain/background presentation, starts the free-fly camera
    // above the world's own block centroid (or a fixed world-center
    // point for a brand-new all-air world), sets the editor's
    // world path to @p path, and calls worldEditor_.ExitBrowser().
    private void LoadCustomWorldForEditing(string path)
    {
        titleSceneActive_ = false;
        if (!worldRuntime_.LoadFromVwrFile(path))
        {
            Log($"LoadCustomWorldForEditing({path}): not found or failed to load.");
            return;
        }
        // A galaxy world is saved as the mission of its place (BD-0119).
        if (CustomWorldStorage.ParseGalaxyWorldPath(path) is { } galaxy)
            worldRuntime_.OverrideMissionNumber(galaxy.Mission);

        RebuildWorldPresentation();

        // Start the free-fly camera above the world's own block centroid
        // (render space) -- falls back to a fixed point at the world's
        // own center for a brand-new, all-air world where
        // CentroidX/Y/Z() would otherwise be a meaningless (0,0,0).
        // Render-space (0,15,0) is raw grid (50,15,50), the actual center
        // of the 100^3 world, NOT (50,15,50) in render space (which would
        // be the far corner, just outside bounds).
        if (TerrainRenderer != null && TerrainRenderer.BlockCount > 0)
        {
            worldEditor_.EnterEditing(TerrainRenderer.CentroidX, TerrainRenderer.CentroidY + 8.0f,
                TerrainRenderer.CentroidZ);
        }
        else
        {
            worldEditor_.EnterEditing(0.0f, 15.0f, 0.0f);
        }
        worldEditor_.SetWorldPath(path);
        worldEditor_.ExitBrowser();

        Log($"LoadCustomWorldForEditing({path}): loaded.");
    }

    // Loads @p path (already saved fresh by WorldEditor's Play-Test
    // button) for a real gameplay session (plan.md EDITOR-108) --
    // deliberately NOT a mission: no hub/door-gating scan, and
    // crucially no saveData_ persistence at all (a sandbox world has
    // no real mission number; writing one would corrupt real
    // progress). Resets interaction_/blupi_ to fresh defaults (no
    // "preserve lives" concept -- there's no real life total to
    // preserve for a test session) and spawns at the same fixed
    // (0,1,0) convention every hand-authored world shares. Sets
    // editorPlayTestActive_/editorPlayTestWorldPath_ so the existing
    // Win/Lost/PauseBack/PauseMenu transition sites (see their own
    // updated comments) route back to the editor instead of the real
    // hub when this is active.
    private void LoadCustomWorldForPlayTest(string path)
    {
        titleSceneActive_ = false;
        if (!worldRuntime_.LoadFromVwrFile(path))
        {
            Log($"LoadCustomWorldForPlayTest({path}): not found or failed to load.");
            return;
        }
        if (CustomWorldStorage.ParseGalaxyWorldPath(path) is { } galaxy)
            worldRuntime_.OverrideMissionNumber(galaxy.Mission);

        StopVehicleMotorSound();
        RebuildWorldPresentation();

        // Fresh defaults, no "preserve lives" concept (unlike LoadMission()) --
        // there's no real progression state to carry between play-test runs.
        interaction_ = new InteractionSystem();
        blupi_ = new BlupiController();
        // A fresh Blupi knows no BigDecor: give him the solid ones again (M3D-0006). They were set
        // only by RebuildWorldPresentation(), before this reset, so in play every house, tree and
        // statue let him through (BD-0080, the owner's report of 2026-11-06).
        blupi_.SetSolidBoxes(worldRuntime_.SolidBigDecorBoxes());
        wasInHelicopter_ = false;
        hideGhosts_.Clear();
        hideGhostTracking_ = false;
        if (worldRuntime_.HasExplicitSpawnPoint())
        {
            PlaceBlupi(
                worldRuntime_.GetSpawnRenderX(), worldRuntime_.GetSpawnRenderY(),
                worldRuntime_.GetSpawnRenderZ());
            blupi_.SetYaw(worldRuntime_.GetSpawnYaw());
        }
        else
        {
            // Preserve the established 3x3 starter-board default for old
            // custom worlds whose formerly-reserved header slots are zero.
            PlaceBlupi(
                CustomWorldStorage.kEditorStarterSpawnRenderX,
                CustomWorldStorage.kEditorStarterSpawnY,
                CustomWorldStorage.kEditorStarterSpawnRenderZ);
        }

        editorPlayTestActive_ = true;
        editorPlayTestWorldPath_ = path;
        SetPhase(GamePhase.Play, /*bypassFade=*/true);

        Log($"LoadCustomWorldForPlayTest({path}): loaded.");
    }

    // ---- xnjttjpo: the world being played in the 3D editor (BD-0118) ----

    private void OpenMissionInEditor()
    {
        if (phase_ != GamePhase.Play) return;
        int mission = worldRuntime_.GetMissionNumber();
        string path = MissionPath(mission);
        if (mission <= 0 || !File.Exists(path))
        {
            Log($"xnjttjpo: mission {mission} has no world file to edit.");
            return;
        }
        StopVehicleMotorSound();
        editorMission_ = mission;
        editorMissionLives_ = interaction_.Lives();
        // As XMISSION wrote data\worldNNN.blp: the shipped file itself, its backups in the player's
        // folder (a galaxy world's beside it, as the editor's).
        // On the web the shipped worlds are the page's data, in memory: a save is kept in the browser's
        // storage too and laid over them at the next start (main.cpp, ApplyCampaignEdits()).
        // A shipped world's saves are also kept as the edit (on the web laid over the packed worlds
        // at the next start), and the world as shipped is kept first, for Pause's "Original" (on the
        // web ApplyCampaignEdits() kept it already if an edit was laid over it at the start).
        string keepCopy = "";
        if (galaxyGamer_ < 0)
        {
            keepCopy = CustomWorldStorage.CampaignEditsDir();
            CustomWorldStorage.KeepCampaignOriginal(path, CustomWorldStorage.CampaignOriginalsDir());
        }
        worldEditor_.BeginOutsideSession(galaxyGamer_ >= 0 ? ""
        : CustomWorldStorage.CampaignBackupsDir(),
        keepCopy);
        LoadCustomWorldForEditing(path);
        SetPhase(GamePhase.Editor, /*bypassFade=*/true);
        Log($"xnjttjpo: editing mission {mission} ({path}) in the 3D editor; its Stop returns to the mission.");
    }

    private bool CanRevertWorld()
    {
        return galaxyGamer_ < 0 && !demoActive_ && !editorPlayTestActive_ && !ReplayRunning() &&
            (loadedMissionPath_.Length != 0) && CustomWorldStorage.HasCampaignEdit(loadedMissionPath_);
    }

    private void RevertWorld()
    {
        revertArmed_ = false;
        int mission = worldRuntime_.GetMissionNumber();
        bool restored =
            CustomWorldStorage.RevertCampaignEdit(loadedMissionPath_, CustomWorldStorage.CampaignOriginalsDir());
        int lives = interaction_.Lives();
        LoadMission(mission); // from its start, as shipped
        interaction_.SetLives(lives);
        SetPhase(GamePhase.Play, /*bypassFade=*/true);
        ShowDemoNotice(TrFormat(restored ? "Mission {0}: the world as shipped again."
            : "Mission {0}: the world as shipped from the next start.",
        Std.ToString(mission)));
    }

    private void LeaveMissionEditor()
    {
        int mission = Std.Exchange(ref editorMission_, 0);
        worldEditor_.EndOutsideSession();
        editorPlayTestActive_ = false;
        SetPhase(GamePhase.Play, /*bypassFade=*/true);
        interaction_.SetLives(editorMissionLives_);
        LoadMission(mission); // from its start, with what was saved
        Log($"xnjttjpo: back to mission {mission}.");
    }

    // ---- The player's own galaxy (BD-0119) ----

    // The file of @p mission: the galaxy's while one is played, the shipped one otherwise.
    private string MissionPath(int mission)
    {
        if (galaxyGamer_ >= 0) return CustomWorldStorage.GalaxyWorldPath(galaxyGamer_, mission);
        return MissionWorldPath(mission);
    }

    // The menu's Galaxy button: its main hub (or where its player left it), or the editor's
    // galaxy screen while it has no main hub.
    private void StartGalaxy()
    {
        int gamer = saveData_.SelectedGamer;
        if (!File.Exists(CustomWorldStorage.GalaxyWorldPath(gamer, 1)))
        {
            // Nothing to play yet: the editor, on the galaxy, to build its main hub.
            Log($"player {(char)('A' + gamer)}'s galaxy has no main hub yet: the editor's galaxy screen.");
            worldEditor_.EnterBrowser(gamer);
            worldEditor_.ShowGalaxy();
            SetPhase(GamePhase.Editor, /*bypassFade=*/true);
            return;
        }
        galaxyGamer_ = gamer;
        saveData_.GalaxyMode = true;
        int mission = saveData_.MissionNumber;
        if (!CustomWorldStorage.IsGalaxyMission(mission) ||
            !File.Exists(CustomWorldStorage.GalaxyWorldPath(gamer, 1)))
            mission = 1;
        int lives = saveData_.HasProgress ? saveData_.Lives : 3;
        saveData_.HasProgress = true;
        interaction_.SetLives(lives);
        LoadMission(mission);
        interaction_.SetLives(lives);
        SetPhase(GamePhase.Play);
        Log($"player {(char)('A' + gamer)}'s galaxy: {CustomWorldStorage.GalaxyMissionName(mission)}.");
    }

    private void LeaveGalaxy()
    {
        if (galaxyGamer_ < 0) return;
        galaxyGamer_ = -1;
        saveData_.GalaxyMode = false;
        Log("back from the galaxy to the campaign's menu.");
    }

    // Galaxy Eggbert's title scene (2026-10-25, owner: an original title
    // screen instead of Mobile Eggbert's init.png): worlds3d/title.vwr, a
    // tile-built diorama with the real Blupi, drawn behind the main menu.
    // LoadTitleScene() is requested whenever the menu (Init) opens and
    // done at the next Update(); UpdateTitleScene() animates the world,
    // Blupi's idle clip and a slowly swaying camera. Without the file the
    // menu keeps the original's art.
    private void LoadTitleScene()
    {
        titleSceneRequested_ = false;
        if (!File.Exists("worlds3d/title.vwr") || !worldRuntime_.LoadFromVwrFile("worlds3d/title.vwr"))
        {
            titleSceneActive_ = false;
            titleSceneUnavailable_ = true; // Wait and the editor's list fall back to their plain screens
            return;
        }
        RebuildWorldPresentation();
        blupi_ = new BlupiController();
        // A fresh Blupi knows no BigDecor: give him the solid ones again (M3D-0006). They were set
        // only by RebuildWorldPresentation(), before this reset, so in play every house, tree and
        // statue let him through (BD-0080, the owner's report of 2026-11-06).
        blupi_.SetSolidBoxes(worldRuntime_.SolidBigDecorBoxes());
        if (worldRuntime_.HasExplicitSpawnPoint())
        {
            blupi_.SetPosition(worldRuntime_.GetSpawnRenderX(), worldRuntime_.GetSpawnRenderY(),
                worldRuntime_.GetSpawnRenderZ());
        }
        // Facing the camera, which stands on the -Z side of the scene
        // (BlupiController moves along (sin yaw, -cos yaw): yaw 0 is -Z).
        blupi_.SetYaw(0.0f);
        titleSceneActive_ = true;
        titleSceneTime_ = 0.0f;
    }

    private void UpdateTitleScene(float dt)
    {
        titleSceneTime_ += dt;
        worldRuntime_.Update(dt);
        if (TerrainRenderer != null)
        {
            if (!replayingResume_)
                TerrainRenderer.Update(GraphicsDevice, worldRuntime_.GetAnimPhase(), BlupiFocusRaw());
        }
        // Blupi idles (Stop's real fidget cycle) where he stands.
        blupi_.Step(worldRuntime_.GetWorld(), 0.0f, 0.0f, false, false, false, dt);
        if (blupiModelLoaded_)
        {
            string clipName = blupiModelIsReal_ ? BlupiClipName(blupi_)
                : BlupiAnimStateToPlaceholderClipName(blupi_.GetAnimState());
            if (!blupiModel_!.Clips.ContainsKey(clipName))
            {
                clipName = MissingClipFallback(blupi_);
            }
            if (clipName != blupiActiveClipName_)
            {
                blupiActiveClipName_ = clipName;
                blupiClipTimeSeconds_ = 0.0;
            }
            blupiClipTimeSeconds_ += (double)(dt);
        }
        // The camera stands 5 blocks in front of Blupi at his eye height and
        // looks 3.5 degrees up, so he fills the lower middle of the screen
        // and the tile-built title (worlds3d/title.vwr, 56 blocks behind him)
        // the band above the menu panels; it sways 7 degrees either way over
        // 14 seconds (tools/worlds/title.py frames the scene for this).
        const float kSwayRadians = 0.12f;
        const float kSwayPeriodSeconds = 14.0f;
        const float kDistance = 5.0f;
        const float kHeight = 1.0f;
        const float kLookUp = 0.061f; // tan(3.5 degrees)
        float sway = kSwayRadians * MathF.Sin(titleSceneTime_ * 6.2831853f / kSwayPeriodSeconds);
        Vector3 target = new(blupi_.GetX(), blupi_.GetY() + kHeight + 40.0f * kLookUp,
            blupi_.GetZ() + 40.0f - kDistance);
        Vector3 eye = new(blupi_.GetX() + kDistance * MathF.Sin(sway), blupi_.GetY() + kHeight,
            blupi_.GetZ() - kDistance * MathF.Cos(sway));
        camera_.SetLookAt(eye, target);
        cameraTarget_ = target;
    }

    // Real GalaxyEggbert::Def::Phase state machine (2026-07-13, plan.md HUD-023),
    // verified directly against Def.hpp's own enum (already ported
    // verbatim as GalaxyEggbert::Def::GamePhase) and Game1.cpp's real
    // SetPhase()/Update() dispatch. Real source's ONLY phase that runs
    // simulation (Decor::MoveStep(), i.e. this class's own worldRuntime_/
    // blupi_/interaction_ Update() calls) is Play -- every other phase
    // freezes it, confirmed by Game1.cpp:394-438's own `if (phase==Play)`
    // gate.
    //
    // `Wait`/`Init` are now real AND reachable (2026-07-13, plan.md
    // MENU-001..020, a dedicated research pass) -- this engine starts
    // in `Wait` (see phase_'s own default member initializer below),
    // matching the real source's own `First`->`Wait` transition
    // (`First`'s synchronous asset-loading step already happens
    // unconditionally in this class's own `LoadContent()`, so `First`
    // itself is skipped as redundant, not a missing feature). `Wait`
    // shows the real wait.png/jauge.png progress gauge for a FIXED
    // 5.0s cosmetic timer (confirmed via research: real `waitProgress`
    // is wall-clock-based, decoupled from actual loading), then
    // transitions to Resume when resume.txt is valid, or when SaveData has checkpoint
    // progress (the fallback). ResumeLog replays the interrupted mission's input history
    // for Game1.cpp:255-270's CurrentRead behavior. Init renders
    // the real init.png/speedyblupi.png/blupiyoupie.png gamer-select
    // menu (3 independent slots via `SaveData`'s own 3-gamer-slot
    // extension) -- see `InputPad::UpdateInit()`/`DrawInit()`'s own
    // class comment for full detail, including what's deliberately
    // NOT ported (InitRanking/InitBuy, real exit-fade animations).
    //
    // `Trial`/`Ranking` are real enum values with NO trigger wired to
    // them yet (no upsell/ranking screens exist) -- reachable in
    // principle, unreachable in practice until those screens exist.
    // `MainSetup` is now ALSO reachable (2026-07-13, via Init's own
    // InitSetup button), sharing `InputPad::UpdateSetup()`/
    // `DrawSetup()` with `PlaySetup` (2026-07-13, plan.md
    // MENU-058..069, reachable via Pause's real Setup button) -- see
    // that method's own class comment for what is/isn't modeled on
    // that screen, including the one real difference between the two
    // (`SetupReset`, MainSetup-only). Resume restores the deactivated Play session
    // (Game1.cpp:186-208); without a valid log it loads the saved checkpoint.
    //
    // Real Pause trigger is gamepad-Back / a touch PlayPause button --
    // the real source has NO keyboard binding at all (an XNA/WP7 port);
    // Escape is this engine's own pick. Real PauseContinue resumes in
    // place (implemented); real PauseSetup opens PlaySetup
    // (implemented, 2026-07-13); real PauseRestart reloads the level
    // (simplified to an origin-respawn, see below); real PauseMenu
    // (return to main menu) now goes to `Init` (2026-07-13, now that
    // Init exists -- was previously unmodeled).
    //
    // Real fade-out phase transitions (plan.md MENU-088/089,
    // 2026-07-13, a dedicated research pass into the real
    // `fadeOutPhase` deferred-transition mechanic): `SetPhase()` now
    // takes an optional `bypassFade` param. Real source only defers
    // (plays a ~1.0s exit fade before actually committing) when the
    // CURRENT phase is one of exactly 5 real phases -- `Init`,
    // `MainSetup`, `PlaySetup`, `Pause`, `Resume` -- confirmed via
    // research; every other current phase (`Play`, `Win`, `Lost`,
    // `Wait`) commits INSTANTLY regardless of destination (Play<->Pause
    // is a real hard cut, not merely fast -- a documented correction,
    // not a simplification, since the real source genuinely has no
    // fade there). `fadeOutPhase_` tracks the pending destination
    // during that window; `Update()` freezes ALL input/simulation
    // while it's set (matching the real source's own early-return
    // before `inputPad.Update()`/`decor.MoveStep()`) and commits via
    // `SetPhase()` again once 1.0s elapses. `bypassFade=true` is the
    // real `mission==-2` sentinel (`ContinueMission()`) -- the ONE
    // real exception: Resume->Play (via ResumeContinue) is ALWAYS
    // instant even though Resume is one of the 5 deferring phases,
    // confirmed via research. See `InputPad::DrawPause()`/
    // `DrawResume()`/`DrawSetup()`/`DrawInit()`'s own class comments
    // for the exact real per-destination fade formulas.
    //
    // Real Lost trigger: a death animation completing while lives are
    // exhausted (`Decor.cpp:6374-6435`) -- this engine's own
    // `InteractionSystem::GameOverCount()` already increments at
    // exactly that real moment (`DoorsLost()`'s reset-to-3 behavior).
    // Real Win trigger: reaching the exit with all treasure
    // (`Decor::IsTerminated()`) -- already exactly what
    // `InteractionSystem::ExitReached()` gates on. Real WinLostReturn
    // input has no fixed auto-timer (explicit input only); this engine
    // reuses the Action key and resets Blupi to the origin spawn point
    // (not a full real level-reload, which needs infrastructure this
    // engine doesn't have -- lives/treasure/keys/etc. are NOT reset by
    // this, a documented simplification). Both Win and Lost also now
    // checkpoint `saveData_` (2026-07-13, plan.md MENU-040..045),
    // matching the real `MemorizeGamerProgress()` call sites
    // confirmed at exactly these same 2 real transition points.
    private void SetPhase(GamePhase next, bool bypassFade = false)
    {
        if (next != GamePhase.Play) inputPad_.CheatKeys().Close();
        languagePicking_ = false; // the language picker belongs to the screen it was opened over

        if (next != GamePhase.Pause) demoSlotsShown_ = false;
        if (next != GamePhase.Pause) revertArmed_ = false;
        if (next == GamePhase.Init) galaxyNamesStale_ = true; // a name typed in the editor shows
        // Pause, Win, Lost or a menu end a demo (and its recording) rather than show over it.
        if (next != GamePhase.Play && ((demoActive_ && demoSessionLive_) || demoRecording_))
        {
            demoEndRequested_ = true;
        }
        // The menu is the campaign's: a galaxy being played ends there (BD-0119).
        if (next == GamePhase.Init && !demoActive_) LeaveGalaxy();
        if (next == GamePhase.Init || next == GamePhase.Win || next == GamePhase.Lost || next == GamePhase.Editor)
        {
            if (!replayingResume_) DeleteResumeFile();
            recordingResume_ = false;
            missionStartPending_ = false;
            pendingResume_ = null;
        }
        // Real Game1::SetPhase() (2026-07-13, plan.md MENU-088/089, see
        // this method's own declaration comment for the full real
        // deferred-transition mechanic): only defers when the CURRENT
        // phase is one of the 5 real deferring phases, no fade is already
        // pending, and bypassFade wasn't requested (the real `mission==
        // -2` sentinel). Every other phase commits instantly, matching
        // the real source exactly (confirmed via research: Play->Pause,
        // Play->Win/Lost, and Resume->Play-via-Continue are ALL genuinely
        // instant in the real game, not merely fast).
        bool sourceDefers = phase_ == GamePhase.Init ||
            phase_ == GamePhase.MainSetup ||
            phase_ == GamePhase.PlaySetup ||
            phase_ == GamePhase.Pause ||
            phase_ == GamePhase.Resume;
        if (sourceDefers && fadeOutPhase_ == GamePhase.None && !bypassFade)
        {
            fadeOutPhase_ = next;
            phaseTimeSeconds_ = 0.0f;
            return;
        }

        // Real Game1::SetPhase() resets a per-phase timer (real `phaseTime`,
        // now ported as phaseTimeSeconds_ -- see its own member comment,
        // 2026-07-13) and clears input debounce state on every transition
        // (Game1.cpp:979-1058) -- this engine's own equivalent is just the
        // 2 key-debounce trackers below.
        // Game1.cpp:1023 stops world sound on a phase change. Motor loops belong
        // to the live vehicle, not the menu or the next world.
        // Resume will start the appropriate loop again on its first Play update.
        if (next != GamePhase.Play)
        {
            StopVehicleMotorSound();
            pendingCheatLetters_.Clear();
        }
        if (next != GamePhase.Play && next != GamePhase.Pause && next != GamePhase.PlaySetup)
            StopFreecam();
        GamePhase previous = phase_;
        phase_ = next;
        NetPhaseChanged(previous, next); // the network game's pause and abandon
        editorDevices_.Reset();
        editorCommandKeys_.Reset();
        if (next == GamePhase.Init && !titleSceneActive_)
        {
            titleSceneRequested_ = true;
        }
        fadeOutPhase_ = GamePhase.None;
        pauseKeyWasDown_ = false;
        phaseReturnKeyWasDown_ = false;
        phaseTimeSeconds_ = 0.0f;
        inputPad_.ResetTouchState();
    }

    /// <summary>Every phase has its own screen now: nothing is written over the picture.</summary>
    private static string? PhaseOverlayMessage() => null;
}
