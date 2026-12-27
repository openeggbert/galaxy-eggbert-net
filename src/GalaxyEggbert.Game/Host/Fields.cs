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

public sealed partial class GalaxyEggbertGame : Microsoft.Xna.Framework.Game
{

    // INFRA-001 (plan.md §7, "Correctness Infrastructure" vision): a
    // permanent, committed deterministic golden-screenshot capture
    // mode, replacing the ad-hoc "xvfb-run + env-var-gated debug hook,
    // reverted before commit" pattern used throughout this project's
    // history (see NEXT.md §3 for recent examples) with a real,
    // always-available feature. Must be called before Run() (see
    // main.cpp's `--golden-capture` flag). Once enabled: skips
    // straight to Play (bypassing the menu), loads the fixed demo
    // world (`worlds3d/world999.vwr`, this engine's own established
    // "known working demo" — see NEXT.md §2), and lets the game's
    // already-deterministic fixed timestep (CNA's default
    // `IsFixedTimeStep=true`, 1/60s, confirmed in `Game::Game()`) run
    // for a fixed number of ticks. At each of a few fixed tick
    // indices (`kGoldenCaptureTicks` in the .cpp), captures a
    // screenshot to a well-known filename (`golden_frame_NNNN.png`),
    // then calls `Exit()` once the last one is captured — so this can
    // run unattended (e.g. under `xvfb-run`) and terminate on its
    // own, no external timeout needed. No golden-image diffing yet
    // (`INFRA-002`) — this step only proves the capture itself is
    // stable/reproducible run to run.
    public void EnableGoldenCaptureMode() { goldenCaptureMode_ = true; }

    // INFRA-002's "behavioral trace" half of `REMAKE-ANALYSIS.md` P0-1
    // (plan.md §7) -- found missing 2026-07-22 during an external audit
    // of the already-"done" `INFRA-001`/`002` entries (see plan.md's own
    // corrected writeups). Unlike `EnableGoldenCaptureMode()` above (a
    // completely passive capture -- Blupi never receives any simulated
    // input, only the world's own autonomous objects move), this mode
    // ALSO drives Blupi through a small fixed, deterministic input
    // script (walk forward down the same "tested corridor" `VerifyBlupiMovement.cpp`
    // already depends on staying geometrically unchanged, jump partway
    // through, then stop) so real movement/collision code is actually
    // exercised, not just watched at rest. Deliberately a SEPARATE mode
    // from `EnableGoldenCaptureMode()` rather than added to it -- the
    // existing golden_frame_*.png references stay valid/unaffected by
    // this addition (2026-07-22 scoping decision, not adding scripted
    // input retroactively to the approved screenshot baseline). Records
    // one line per tick (position/velocity-Y/grounded/anim state) to an
    // in-memory buffer, writes it to `golden_trace.txt` once the fixed
    // tick count completes, then exits -- same "run once, write a
    // well-known file, exit" shape as the screenshot mode.
    public void EnableGoldenTraceMode() { goldenTraceMode_ = true; }

    // Development/QA start (2026-10-25): `--mission N` skips the menus
    // and starts mission N in Play, the way PauseRestart loads one
    // (LoadMission()), so live checks reach a world without driving the
    // menus. Not a player-facing feature.
    public void EnableStartMission(int missionNumber) { startMission_ = missionNumber; }
    // `--galaxy`: --mission N is the selected player's galaxy's (BD-0119; the QA autoplay plays it).
    public void EnableGalaxyStart() { startGalaxy_ = true; }
    // `--spawn x,y,z` with `--mission`: Blupi starts at that raw-grid cell
    // (the coordinates `.vwr` files and tools/vwr_inspect.py use), facing
    // `--yaw` degrees, instead of the world's own spawn.
    public void EnableStartSpawn(float x, float y, float z, float yawDegrees)
    {
        startSpawnSet_ = true;
        startSpawnX_ = x;
        startSpawnY_ = y;
        startSpawnZ_ = z;
        startYawDegrees_ = yawDegrees;
    }

    public int AutoplayExitCode() { return autoplayExitCode_; }

    private enum CameraMode : byte { FirstPerson, ThirdPersonModel }

    private CameraMode cameraMode_ = CameraMode.ThirdPersonModel;
    private bool cameraModeKeyWasDown_ = false;
    // Drives terrainEffect_'s View/Projection every frame. Its view is
    // always XNA's CreateLookAt of its position and cameraTarget_ (set
    // together through Camera::SetLookAt); it starts at (0, 2, 5) looking
    // at the origin (see the constructor).
    private Camera camera_ = new();
    private Vector3 cameraTarget_ = new(0.0f, 0.0f, 0.0f);

    // Smoothed camera eye/target (2026-07-09) -- both camera modes below
    // compute a raw "desired" eye/target from Blupi's live
    // position/yaw every frame; snapping camera_ straight to that
    // value feels too fast/jerky (reported live). Instead the raw
    // value is exponentially damped toward camera_'s actual
    // position/target each frame (see kCameraDampingPerSecond in the
    // .cpp). Initialized lazily on the first Update() so load-time
    // doesn't spend a visible lerp-in from the origin.
    private bool cameraSmoothedInitialized_ = false;
    private Vector3 cameraEyeSmoothed_ = new(0.0f, 0.0f, 0.0f);
    private Vector3 cameraTargetSmoothed_ = new(0.0f, 0.0f, 0.0f);
    // Third-person orbit around Blupi (behind, lagging, side views; see
    // ChaseCameraYaw.hpp); reset behind him while in first person.
    private ChaseCameraYaw chaseCamera_ = new();

    // Parses worlds/world001.txt (plan.md Phase 4).
    private WorldRuntime worldRuntime_ = new();

    // Real mobile-eggbert background image for worldRuntime_'s skyRegion
    // (2026-07-09, NEXT.md §3 -- mobile-eggbert-reference/
    // 05-backgrounds.md/15-3d-render-mapping-design.md §9.5). Drawn as a
    // single huge camera-facing billboard quad placed far behind the
    // scene (same MeshBuilder::AddBillboard/GpuMesh
    // technique already used for MoveObjects/BigDecor, just one giant
    // quad sized to fill the whole view frustum at that distance) --
    // NOT a 2D SpriteBatch overlay. Tried SpriteBatch first (drawn
    // full-screen before the 3D scene, relying on it not writing depth);
    // that broke live (2026-07-09): EasyGLSpriteBatchBackend::Begin()
    // enables alpha blending and never restores it on End(), and more
    // fundamentally the SpriteBatch/BasicEffect draw paths turned out
    // not to compose safely when SpriteBatch runs BEFORE 3D draws in the
    // same frame (only ever exercised the other order before, e.g.
    // blupiIconBatch_ drawn last) -- the background ended up covering
    // the entire screen with no terrain visible at all. A real,
    // depth-tested 3D quad sidesteps this entirely: normal opaque 3D
    // terrain, being closer, correctly occludes it via the depth buffer
    // like any other geometry, no draw-order fragility. This
    // deliberately does NOT attempt a true wraparound 3D skybox --
    // §9.5 already found the source art (a flat 640x480 image designed
    // for a fixed 2D side-camera) a poor fit for that; one large flat
    // backdrop plane facing the camera is a different, smaller step
    // than projecting the image onto real skybox geometry.
    // `Content/backgrounds/decorNNN.png` is already copied next to this
    // binary (existing mobile-eggbert Content/ copy, CMakeLists.txt) --
    // no new asset-pipeline work needed. backgroundTexture_/Effect_ stay
    // default-constructed (unloaded) if the region's file doesn't exist
    // (e.g. one of the 4 ids no real level ever uses) or before
    // LoadContent() runs; Draw() falls back to the flat device.Clear()
    // color in that case.
    private bool backgroundLoaded_ = false;

    // Maps block types to object-m.png UV rects (plan.md E3D-MIG-053).
    // The terrain's own padded, mipmapped copy of object-m.png and its UVs (TileAtlas.hpp Layout::Padded).
    // Per object-m.png icon: drawn opaque, cut out or blended (TileCoverage.hpp).

    // Static (non-animated) terrain mesh for the loaded world (plan.md
    // E3D-MIG-054). Lazily constructed in LoadContent() since it needs a
    // live GraphicsDevice.
    // Declared before the renderer, which reads it on worker threads: destroyed after it.
    private TerrainReliefTable terrainReliefs_ = new();
    private uint terrainRevision_ = 0; // World::blockRevision() TerrainRenderer was built from
    // The ShowSecret cheat (3, Decor::CheatAction's m_bDrawSecret): the flight barrier (214),
    // invisible in play, is drawn while it is on and in the editor (TerrainDrawSecret()).
    private bool cheatShowSecret_ = false;
    private bool terrainDrawSecret_ = false;   // whether TerrainRenderer was built drawing it
    private bool holdingCrate_ = false;        // crouching with a crate in front, to pull it (StopPop/Pop)
    private bool winCheerActive_ = false;      // the Win cheer at the exit plays; then AdvanceAfterWin()

    // object-m.png, loaded directly via CNA's own Texture2D (no
    // mobile-eggbert Pixmap reuse — that class is 2D SpriteBatch-coupled,
    // not usable for this 3D BasicEffect draw path; see easy3d.md §5.2).

    // Icon 107's grass-top overlay (NEXT.md §8 task 3) — a genuinely
    // separate, galaxy-eggbert-owned asset (textures3d/grass_top.png,
    // copied next to the binary like worlds3d/), NOT part of
    // object-m.png (which is fully re-copied from ../mobile-eggbert on
    // every build, so nothing can be added into it). Needs its own
    // BasicEffect since BasicEffect only binds one texture at a time;
    // drawn via TerrainRenderer::DrawGrass() right after the main
    // terrain Draw() call.

    // Invisible, collision-only movement placeholder (plan.md
    // E3D-MIG-060) — arrow keys + Space, first-person camera follows
    // its facing. No 3D sprite yet (E3D-MIG-061..063) — see blupiIcon_
    // below for the interim 2D stand-in.
    private BlupiController blupi_ = new();

    // Sucette/Drink/Charge real 2-stage pickup delay (plan.md `173`) --
    // stashes the pickup's own position/type from contact time until
    // the freeze resolves (potentially several frames/seconds later,
    // past when interaction_'s own *ThisFrame() signal has reset), so
    // ResolvePickupFreeze() can re-spawn it at completion. Only one
    // freeze can be active at a time (BlupiController::
    // TriggerPickupFreeze() is a no-op while already frozen), so a
    // single pending slot is sufficient.
    private ReusablePickup reusablePickup_ = new();

    // Real screen-shake/forced-pan camera effect (plan.md CAM-008..013,
    // see CameraShake.hpp's own comment for the full real-behavior
    // citation) -- ticked every Play-phase frame, its (dx,dy) pixel
    // offset applied as a small camera-space perturbation after the
    // normal eye/target damping (see Draw()'s own camera block).
    private CameraShake cameraShake_ = new();

    // Real mobile-eggbert sound playback (2026-07-10, see Sound.hpp).
    // jumpKeyWasDown_ edge-detects the jump key the same way
    // cameraModeKeyWasDown_ edge-detects F3 above.
    private readonly SoundDevice soundDevice_ = new();
    private readonly Sound sound_;
    private readonly KeyWatcher keyWatcher_;
    /// <summary>GALAXY_TOUCH_CONTROLS=1 plays as on a touch screen, for checks.</summary>
    private static readonly bool forceTouch_ = Env("GALAXY_TOUCH_CONTROLS") is ['1', ..];
    private readonly WorldRenderAssets assets_ = new();
    private TerrainSheet terrainSheet_ = null!;
    // object-m.png as it is, for what is drawn from it besides the terrain (the lifts, the crates, the effects).
    private readonly TileAtlas tileAtlas_ = new(TileAtlas.Layout.Sheet, 1);
    private bool jumpKeyWasDown_ = false;

    // Real "Bye" farewell freeze (plan.md BLUPI-049) -- the mission to
    // load once `blupi_.IsBye()` naturally clears; set only at the world-
    // select portal contact site (`Update()`), consumed by the
    // `wasBye`/`IsBye()` completion check right after `Step()`.
    private int byePendingTarget_ = 0;

    // Switch/saw linking (plan.md E3D-MIG-142, see WorldRuntime::
    // TryActivateSwitch()) -- Space ("Action", already read as
    // actionPressed) edge-detected the same way jumpKeyWasDown_ is.
    private bool actionKeyWasDown_ = false;

    // Real crate-push loop sound (found 2026-07-16, ch38) -- tracks last frame's
    // `interaction_.CrateBeingPushedThisFrame()` so the start/stop transition can be
    // detected (the flag itself carries no memory across frames).
    private bool wasPushingCrate_ = false;

    // Real vehicle motor sound crossfade (plan.md SOUND-007/008, found 2026-07-17) -- mirrors
    // real `m_blupiMotorSound`: the channel of the currently-playing loop, or SoundChannel0
    // (the real sentinel) while none is playing. Needed because the desired loop channel can
    // change directly from one loop to another (e.g. moving->idle) without ever passing
    // through "no motor", so a plain this-frame/last-frame bool (like wasPushingCrate_ above)
    // isn't enough -- see UpdateVehicleMotorSound()'s own comment for the full crossfade.
    private SoundChannel activeMotorLoop_ = SoundChannel.SoundChannel0;
    // The mockery's sound (Decor.cpp:3147-3183, 6457-6470): played at its variant's tick (Mockery
    // 1, Mockeryi 6, Mockeryp 4) and cut when he leaves it. The variant playing (Stop: none),
    // the seconds since it began, whether its sound has played.
    private BlupiController.AnimState mockeryVariant_ =
        BlupiController.AnimState.Stop;
    private float mockeryElapsed_ = 0.0f;
    // The helicopter lost, not put down (wrecked, stung, glued, dead, at the exit) flies away
    // (Decor::ByeByeHelico; BD-0049): last frame's mode, and whether the dismount parked it.
    private bool wasInHelicopter_ = false;
    private bool helicopterDeposited_ = false;
    // Hide's trail (ObjectType58, Decor.cpp:5236-5250, 870-881; BD-0056): every 10 px he moves
    // while hidden, a copy of his pose that fades from 30 % to nothing over 20 ticks.
    private struct HideGhost
    {
        public HideGhost() { }
        public Matrix World = new();
        public string Clip = "";
        public double ClipSeconds = 0.0;
        public Texture2D? Face = null;
        public float AgeTicks = 0.0f;
    }
    private List<HideGhost> hideGhosts_ = new();
    private bool hideGhostTracking_ = false;
    private float hideGhostX_ = 0.0f, hideGhostY_ = 0.0f, hideGhostZ_ = 0.0f;
    private bool mockerySounded_ = false;

    // Platform lift patrol, crate push, and pickup collection
    // (2026-07-10, see InteractionSystem.hpp).
    private InteractionSystem interaction_ = new();

    // The skateboard on its way between the ground and his hands (OR-0003): put down at
    // TakeSkate's tick 8 is when the original deletes the board from the ground
    // (Decor.cpp:4510-4518), DeposeSkate's tick 12 when it starts it there.
    private struct PendingSkate
    {
        public PendingSkate() { }
        public bool Active = false;
        public bool Take = false;        // true: delete `objectIndex`; false: place `deposit`
        public float Seconds = 0.0f;     // until it happens
        public int ObjectIndex = 0;
        public MobileObjSpec Deposit = null!;
    }
    private PendingSkate pendingSkate_ = new();
    // The cell a teleporter put him in: no teleporter takes him while he stays in it. The
    // original's 30 px (m_blupiPosHelico) suffices there because its trigger is a 7 px band
    // (Decor::IsTeleporte, pos.X % 64 <= 6); Galaxy's is the whole cell under the pillar.
    private bool teleportArrivalGuard_ = false;
    private int teleportArrivalCellX_ = 0;
    private int teleportArrivalCellZ_ = 0;
    // Automatic zoom on action (the Setup's SetupZoom, Decor::MoveHotSpot; OR-0010): the
    // chase camera's distance is divided by it (1.0 .. 1.3).
    private float chaseZoom_ = 1.0f;
    private float chaseZoomLingerSeconds_ = 0.0f;
    // The Setup's accelerometer (OR-0010): started while the setting is on and the device has
    // one; its sideways tilt steers as the pad's horizontal axis (InputPad.cpp:1932-1969).
    // Device support, asked for once a second (a controller with a sensor may come later); a failed
    // Start disables live reads.
    private readonly ITiltSensor tilt_;
    private bool tiltSupported_ = false, tiltFailed_ = false, tiltRunning_ = false, tiltReported_ = false;
    private bool tiltReading_ = false;        // its readings arriving
    private int tiltTicksWithoutData_ = 0;
    private double tiltAskedAt_ = double.NegativeInfinity;
    private bool resumeAccelWarmStart_ = false; // a game just resumed goes on tilted as it was
    private int accelTurnsReported_ = 0; // the first few turns it starts, logged
    private bool accelLastState_ = false;
    private bool accelWaitZero_ = true;

    // The world's background music (OR-0014: World::musicTrack(), the original tracks as
    // Content/music/musicNNN.ogg): playing while in play (pause and setup included) and in
    // the editor, if sound is on; never in autoplay.
    private Song? music_;
    private uint musicPlaying_ = 0;
    // Web only: the tracks asked of the server so far (UpdateMusic; OR-0014).
    private HashSet<uint> musicRequested_ = new();

    private int backgroundRegion_ = -1;                                 // the sky region whose picture is loaded
    private World? terrainWorld_;

    // The persistent typed cheats now on, as Mobile Eggbert lists them top-left in Play.
    private List<string> activeCheats_ = new();
    // The opendoors cheat (Decor's m_bCheatDoors): every hub door opens, at once and as each
    // hub loads (AdaptHubDoors()). Toggled by the cheat, kept for the session.
    private bool cheatDoors_ = false;

    // Enter (or a gamepad's A) held in the main menu last frame: Play fires on its press.
    private bool initEnterWasDown_ = true;
    // Frames left in which the mouse is ignored after the last finger on the screen.
    private int touchQuietFrames_ = 0;
    private GamePhase phase_ = GamePhase.Wait;
    private bool pauseKeyWasDown_ = false;
    private ControlsHelp controlsHelp_ = new();
    private bool menuConfirmWasDown_ = false;
    private bool phaseReturnKeyWasDown_ = false;
    // Draw()'s own frame counter (NEXT.md §5, 2026-07-13) -- lets the
    // one-shot HUD screenshot diagnostic wait for a frame strictly
    // after the terrain diagnostic's mid-frame GetBackBufferData call,
    // avoiding the Vulkan-only same-frame corruption that call causes.
    private int drawFrameIndex_ = 0;
    private bool terrainPixelPrinted_, hudScreenshotWritten_;
    private int terrainPixelPrintedFrame_ = -1;

    // INFRA-001 (plan.md §7) -- see EnableGoldenCaptureMode()'s own
    // comment for the full behavior. `goldenCaptureArmed_` latches the
    // one-time setup (phase skip + fixed world load); `goldenCaptureTick_`
    // is a plain per-Update() tick count (not phaseTimeSeconds_, which
    // resets on phase transitions). `goldenCaptureAwaitingDraw_` freezes
    // simulation at each requested tick until Draw() captures it, so a
    // skipped render cannot accidentally record a later simulation
    // state. `goldenCaptureNextIndex_` walks through
    // `kGoldenCaptureTicks` (GalaxyEggbertGame.cpp) in Draw().
    private bool goldenCaptureMode_ = false;
    private bool goldenCaptureArmed_ = false;
    private bool goldenCaptureAwaitingDraw_ = false;
    private int goldenCaptureTick_ = 0;
    private int goldenCaptureNextIndex_ = 0;

    // Behavioral trace mode -- see EnableGoldenTraceMode()'s own
    // comment for the full behavior. Same latch/tick-count shape as
    // the golden-capture members above; goldenTraceLines_ accumulates
    // one line per tick, written out in one shot on completion.
    private bool goldenTraceMode_ = false;
    private bool goldenTraceArmed_ = false;
    // `--mission N` (EnableStartMission()); 0 means a normal start.
    private int startMission_ = 0;
    private bool startGalaxy_ = false;
    private bool startSpawnSet_ = false;
    private float startSpawnX_ = 0.0f, startSpawnY_ = 0.0f, startSpawnZ_ = 0.0f, startYawDegrees_ = 0.0f;
    private bool goldenTraceWritten_ = false;
    // `--autoplay` (EnableAutoplay()): the script, the keys it holds this tick, its trace file.
    private Autoplay? autoplay_;
    private KeyboardState autoplayKeys_ = new();
    private AutoplayKeys autoplayPointer_;
    private StreamWriter? autoplayTrace_;
    private int autoplayTick_ = 0;
    // The typed cheat `zoom` (OR-0079): the chase camera's step out, 0 (normal) to 4; the view is
    // 1x, 2x, 4x, 8x, 16x as far (Mobile Eggbert's 100, 50, 25, 12 %, and 6 % added at the owner's request). Reset when a level is loaded.
    private int cheatZoomStep_ = 0;
    private bool cheatCompass_ = false;
    private bool cheatDebug_ = false;

    private bool languagePicking_ = false;
    private bool frameRateInterpolating_ = false;
    private bool frameRateApplied_ = false;
    private double tickClock_ = 0.0;      // seconds since the last step
    private float drawAlpha_ = 1.0f;      // how far between the last two steps the frame is drawn
    private Vector3 previousEye_, previousTarget_, previousBlupi_;
    // The steps taken while drawing between them; GALAXY_INTERP_TRACE=<file> writes each frame drawn
    // between two (the step, how far, the camera drawn with its shake, a moving object drawn part way).
    private ulong interpolatedTicks_ = 0;
    private Vector3 blupiDrawOffset_ = new(); // the interpolated Blupi's offset, while drawing
    // Every moving object where the last step began (type, active, place), to draw it part way too.
    private readonly record struct ObjectPlace(ObjectType Type, bool Active, float X, float Y, float Z);
    private List<ObjectPlace> previousObjects_ = new();
    private float particleLag_ = 0.0f; // while drawing between two steps: the part of a step not yet shown
    // The lightning's zaps (PlayBlitzZaps): the world's animation tick last heard.
    private int blitzZapPhase_ = -1;

    // The "fps" cheat: the frames drawn a second (measured over half a second at a time), shown
    // as its entry in the cheats' list ("fps 60").
    private bool cheatFps_ = false;
    private int fpsFrames_ = 0;
    private double fpsSince_ = new();
    private float fpsShown_ = 0.0f;

    // The "position" cheat's axes: X, Y, Z as arrows turning with the camera, under the cheats' list.
    private DebugDraw positionAxes_ = new();

    private Float3 debugVelocity_ = new();
    // The autoplay's `switches` / `saws` conditions: the switches pressed in this mission and the
    // saws 378 turning now (-1: not counted yet; counted again after each press).
    private int autoplaySwitchPresses_ = 0;
    private int autoplaySawsTurning_ = -1;
    private int autoplaySwitchMission_ = -1;
    private int autoplayExitCode_ = 0;
    // AUTOPLAY_SHOTS=N (EnableAutoplay()): a frame saved every N ticks of the run, for looking at
    // a whole playthrough as the player sees it; pending until the next drawn frame.
    private int autoplayShotEvery_ = 0;
    private bool autoplayShotPending_ = false;
    // Live keyboard and mouse are ignored by the capture modes and the autoplay.
    private bool SuppressLiveInput()
    {
        return goldenCaptureMode_ || goldenTraceMode_ || autoplay_ != null;
    }

    private float bodyPitchRadians_ = 0.0f;     // nose down, about the model's middle
    private float bodySwimLogicDegrees_ = 15.0f; // the original's m_blupiLogicRotation
    private float bodyTiltTicks_ = 0.0f;        // the original's m_time, 20 a second
    private float bodyLastX_ = 0.0f, bodyLastY_ = 0.0f, bodyLastZ_ = 0.0f;
    private bool bodyHasLast_ = false;

    // A Continue from the menu shows the loading screen after 0.25 s of replay. A rewind in play
    // (back, recall, restart) never does: the picture drawn just before it, "Loading.." on a white
    // panel over it (ArmRewind), stays up until it ends (the owner, 2026-11-14: the loading screen
    // flashed up).
    private bool ResumeLoadingShown() { return !backReplaying_ && ResumeReplaySeconds() >= 0.25f; }

    // A replay of the world's log is running: the resume's fast one (Continue, back, recall, restart,
    // practice, the self-test, replay's rebuild) or `replay`'s visible one. The one guard of
    // everything a replayed tick must not do again: the timeline cheats (TimelineCheatRefusal()),
    // snap, xnjttjpo, warp's load, saving, the device's live input (the gamepad in menus, the
    // accelerometer, typed letters, F11).
    private bool ReplayRunning() { return replayingResume_ || instantReplay_.Active; }

    // ---- The timeline cheats (brief D, the owner 2026-11-14; TimelineCheats.hpp) ----
    // `step`: while on, the world holds as under freecam (one gate in UpdateTick()) except on a tick
    // whose recorded input newly presses F2 (stepRunsTick_, from stepGate_ in UpdateScreenPlay());
    // the camera's drag-look, Pause, help, typed cheats and the cheats' keyboard go on. Kept from
    // world to world (ResumeStart::step); never in a network match; freecam's hold wins.
    private bool cheatStep_ = false;
    private StepGate stepGate_ = new();
    private bool stepRunsTick_ = false;
    // `practice`: a death (the death lock starting, BlupiController::TriggerDeathLock(), whatever
    // killed him) rewinds instead: PracticeTarget() from practiceLanding_, the last such landing in
    // this world's timeline (the host's memory, as the mark). Only live, under TimelineCheatRefusal().
    private bool cheatPractice_ = false;
    private bool practiceDeath_ = false;
    private ulong? practiceLanding_ = null;
    private string practiceNotice_ = "";
    // `replay`: the last 600 ticks rebuilt fast (BeginResume of the log without them), then played
    // again visibly from the original's tail, appended as they play; a key, a click or a touch
    // (replaySkip_) runs the rest fast. Ends where `replay` was typed.
    private InstantReplay instantReplay_ = new();
    private PressLatch replaySkip_ = new();

    // `warp`: the panel (WarpPanel.hpp), driven in UpdateTick() from the recorded input as the help
    // is; a choice loads that world as its door would, the player's progress left as it is
    // (loadKeepsProgress_: LoadMission() then sets and saves nothing; BeginResume() loads that way
    // too, its log's start holding the save as the world's own load left it). GALAXY_WARP_CHECK=1
    // compares the save (file and memory) before the warp with it at the new world's start and at exit.
    private WarpPanel warpPanel_ = new();
    private bool loadKeepsProgress_ = false;

    public (string File, string Memory)? warpSaveCheck_;

    // ---- `perf` and `cascades` (brief E, the owner 2026-11-14): display only, nothing of the world ----
    // `perf`: the last four seconds of drawn frames as a graph over the play (PerfGraph.hpp): each
    // frame's real time (from the end of one Draw() to the end of the next), the Update() passes' time
    // since the last frame (GALAXY_PERF's timer in Update()) and its own Draw()'s, and the 1/60 s steps
    // those passes ran (perfTicks_). Nothing is timed while it is off. Hidden by `photo`.
    private bool cheatPerf_ = false;
    private PerfHistory perfHistory_ = new();
    private double perfFrameEnd_ = new(); // the last drawn frame's end; {}: none yet
    private double perfUpdateMs_ = 0.0; // the Update() passes since it
    private int perfTicks_ = 0;

    // `cascades`: the shaders' tint of the shadow map's cascades (SceneEffects::cascades). Refused
    // ("cascades: shadows off") at an effects level without the shadow map (Off, Low, Medium), decided
    // by the level alone (a replayed setting) so that a replay of its letters decides as play did.
    private bool cheatCascades_ = false;

    private ResumeLog resumeLog_ = new();
    private string loadedMissionPath_ = "";
    private ulong loadedMissionHash_ = 0;
    private ResumeLog? pendingResume_ = null;
    private ResumeInput tickInput_ = new();
#if !FNA && !DESKTOP
    private readonly TouchMouse touchMouse_ = new();
#endif
    private readonly Queue<char> pendingCheatLetters_ = new();
    private readonly GalaxyEggbert.Editor.EditorCommandKeys editorCommandKeys_ = new();
    private bool missionStartPending_ = false;
    private bool recordingResume_ = false;
    private bool replayingResume_ = false;
    private bool backPending_ = false, backReplaying_ = false;
    private readonly record struct PendingRewind(ulong Target, string Notice, bool Replay);
    private PendingRewind? rewindPending_ = null; // ArmRewind()
    private bool rewindLabelDrawn_ = false;
    private int rewindWaitUpdates_ = 0;
    private bool markPending_ = false, recallPending_ = false, restartPending_ = false, replayPending_ = false;
    private bool snapPending_ = false;
    private bool cheatTrail_ = false, cheatIds_ = false, cheatSounds_ = false, cheatChunks_ = false;
    private PositionTrail positionTrail_ = new();

    private ulong? markedTick_ = null;
    private string rewindNotice_ = "";
    private bool cheatPhoto_ = false, cheatFreeze_ = false;
    private bool cheatFreecam_ = false, cheatXray_ = false, cheatHitbox_ = false;
    private float freecamYaw_ = 0.0f, freecamPitch_ = 0.0f;
    private Vector3 freecamReturnEye_, freecamReturnTarget_;

    private SortedDictionary<string, string> freecamWorldCheck_ = new(); // opt-in QA only
    private int freecamWorldPhase_ = 0;
    private uint? xraySecretRevision_ = null;
    private List<SolidBox> xraySecretBoxes_ = new();
    private double resumeReplayBegan_ = new();
    private ulong resumeReplayTotal_ = 0;
    // Mission-start cheat values missing from ResumeStart: FPS and labels survive loading;
    // zoom and SuperBlupi's reset defaults are explicit too. Kept only in memory, leaving
    // the on-disk Continue format and fresh-process behaviour alone.
    private (bool Fps, bool SuperBlupi, bool Photo, bool Freeze, bool Xray, bool Hitbox, bool Freecam, bool Trail, bool Ids, bool Sounds,
        bool Chunks, bool Step, bool Practice, bool Perf, bool Cascades, int ZoomStep, List<string> Active) resumeLocalCheats_ =
        (false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, 0, []);

    private void KeepLocalCheats() => resumeLocalCheats_ = (cheatFps_, blupi_.GetCheatSuperBlupi(), cheatPhoto_, cheatFreeze_, cheatXray_,
        cheatHitbox_, cheatFreecam_, cheatTrail_, cheatIds_, cheatSounds_, cheatChunks_, cheatStep_, cheatPractice_, cheatPerf_, cheatCascades_,
        cheatZoomStep_, [.. activeCheats_]);

    private void ApplyLocalCheats()
    {
        bool superBlupi;
        (cheatFps_, superBlupi, cheatPhoto_, cheatFreeze_, cheatXray_, cheatHitbox_, cheatFreecam_, cheatTrail_, cheatIds_, cheatSounds_, cheatChunks_,
            cheatStep_, cheatPractice_, cheatPerf_, cheatCascades_, cheatZoomStep_, _) = resumeLocalCheats_;
        activeCheats_ = [.. resumeLocalCheats_.Active];
        blupi_.SetCheatSuperBlupi(superBlupi);
    }
    // Opt-in QA checkpoints, never simulation snapshots used to reconstruct the game.
    private Dictionary<ulong, SortedDictionary<string, string>> backCheckpoints_ = new();
    // "honest" typed (not by a demo): every cheat stays off until the application quits.
    private bool noCheatsForRun_ = false;
    private uint missionSeed_ = 0;
    private int replayRun_ = 0;
    private uint replayRepeat_ = 0;
    private ulong resumeTicks_ = 0;
    private bool resumeSelftestDone_ = false;

    // Main-menu demos (DemoReplay.hpp; Speedy Blupi's CEvent::Demo*): a recording replayed tick by
    // tick into the normal simulation (UpdateTick()) at the normal pace, drawn and heard as play
    // is. A mode of its own, apart from the resume's fast, silent, undrawn reconstruction
    // (replayingResume_) and from the QA autoplay. While it plays, the player's data is frozen:
    // SavePlayerData() and DeleteResumeFile() do nothing, OnDeactivated() writes nothing, and
    // StopDemo() puts back the profile, settings and cheats StartDemo() set aside. Loading
    // another mission or leaving Play ends the demo instead (LoadMission(), SetPhase()).
    private struct DemoSavedState
    {
        public DemoSavedState() { }
        public SaveData SaveData = null!;
        public int CameraMode = 1;
        public GameSpeed GameSpeed = GameSpeed.Normal;
        public bool QuickCheat = false, OpenDoors = false, ShowSecret = false, Compass = false, Debug = false;
        public bool CheatsLocked = false, CheatsLockedForRun = false;
        public bool Photo = false, Freeze = false, Xray = false, Hitbox = false;
        public bool Trail = false, Ids = false, Sounds = false, Chunks = false;
        public bool Step = false, Practice = false;
        public bool Perf = false, Cascades = false;
        public int Lives = 3;
        public List<string> ActiveCheats = new();
        public int GalaxyGamer = -1;

}

    // true when the file was written
    private bool demoActive_ = false;
    private bool demoSessionLive_ = false; // its start is set up: leaving the mission or Play now ends it
    private bool demoEndRequested_ = false;
    private bool demoStopRequested_ = false; // the window was deactivated during the demo
    private bool menuInputLatched_ = false;  // after a demo: menu input ignored until nothing is held
    private DemoRecording demo_ = new();
    private DemoSavedState demoSaved_ = new();
    private int demoNumber_ = 0;
    private int demoRun_ = 0;
    private uint demoRepeat_ = 0;
    private ulong demoTicks_ = 0;
    private DemoIdleTimer demoIdleTimer_ = new();
    private DemoLiveInput demoLastLive_ = new();
    private List<int> demoKeyEvents_ = new(); // native key presses since the last DemoLiveInput
    private double demoClock_ = new();
    private float demoClockSeconds_ = 0.0f; // real seconds since the previous Update(), at most 0.25
    private bool demoClockStarted_ = false;
    private string demoRecordPath_ = "", demoRecordTitle_ = "";
    private int demoRecordMaxTicks_ = 0;
    private bool demoRecordArmed_ = false, demoRecording_ = false;
    private ResumeLog demoRecordLog_ = new();
    private string? demoRecordWorldBytes_ = null;
    private string demoVerifyPath_ = "";
    private bool demoVerifyPending_ = false, demoVerifying_ = false;

    // The player's own recordings (BD-0116; replays 3/3, the owner 2026-11-14): Pause's Record
    // records the mission again from its start (demoRecordByPlayer_), as the developer's
    // --record-demo does, but the game goes on afterwards; it ends where it did (leaving Play, a
    // mission change, ten minutes) and the "Save the recording" panel (recordingSaveOpen_) then
    // keeps it in My recordings under a name or discards it. A mission change that ends the
    // recording is held back until then (deferredMission_), so that the recording ends as its
    // replay will. The ten demo positions get a recording only through My recordings' Menu demo.
    // demoNotice_ says what happened, for a few seconds.
    private bool demoSlotsShown_ = false;
    private List<InputPad.DemoSlotInfo> demoSlotInfos_ = new(); // read as they open
    // Pause shows Record: a mission of the campaign or a galaxy being played, nothing recorded or
    // replayed, no play-test.
    private bool CanRecordDemo()
    {
        return !editorPlayTestActive_ && !demoActive_ && !ReplayRunning() && !demoRecording_ &&
            !demoRecordArmed_ && demoRecordPath_.Length == 0 && (loadedMissionPath_.Length != 0) &&
            worldRuntime_.GetMissionNumber() > 0 && autoplay_ == null;
    }
    private bool demoRecordByPlayer_ = false; // Pause > Record; false: the developer's --record-demo
    private int deferredMission_ = 0;
    private string demoSlotsMessage_ = "";
    private string demoNotice_ = "";
    private float demoNoticeSeconds_ = 0.0f;

    // The "Save the recording" panel: the recording ended (pendingRecording_, serialized at its
    // last tick) is named on the keyboard on the screen or the real one; Save (OK, Enter) keeps it
    // in My recordings, Discard (Cancel, Escape, B) twice drops it. While it is open nothing ticks
    // (Update() returns before UpdateTick(): no resume-log tick, so a replay never needs it).
    // Deactivated meanwhile it is saved at once (recordingAutosavedPath_) and that file is renamed
    // or deleted by the choice; the application's exit saves it too.
    private DemoRecording? pendingRecording_ = null;
    private bool recordingSaveOpen_ = false;
    private bool recordingDiscardArmed_ = false;
    private bool recordingSaveKeysWas_ = true;    // Escape/Enter/B held when it opened are not presses
    private bool recordingSavePointerHeld_ = true; // nor a press still down (Pause's button, a touch)
    private string recordingSaveDefault_ = "";     // "Mission 11", a galaxy mission's name
    private string recordingSaveMessage_ = "";
    private string recordingAutosavedPath_ = "";

    // Position modes: 0 records, 1 exports, 2 chooses a menu-demo position,
    // 3 shows My recordings (Pause retains its import picker), 4 names a position.
    private int demoSlotsMode_ = 0;
    private List<string> demoImports_ = new();
    private List<DemoCollectionEntry> demoCollection_ = new();
    private bool demoCollectionPlayback_ = false;
    private int demoCollectionStartDelay_ = 0;

    private int demoImportIndex_ = 0;
    private int demoImportPage_ = 0;     // InputPad::kDemoListRows files a page
    private int demoDeleteArmed_ = -1;

    // The goodbye on quitting from the menu (2026-11-10, as Speedy Blupi's WM_PHASE_BYE): Exit and
    // Escape show it over the title scene; a new press of anything closes the game.
    private bool goodbyeShown_ = false;
    private float goodbyeSeconds_ = 0.0f;
    private DemoLiveInput goodbyeInputWas_ = new();

    // The network game (2026-11-10, the owner: Speedy Blupi 2's multiplayer;
    // GalaxyEggbertGameNet.cpp, plans/plan_gemultiplayer.md): the menu's Multiplayer opens its
    // screens over the menu (the games on the network, the lobby); a match is played in Play
    // with NetMatchActive(). net_ exists once Multiplayer was opened.

    // the lobby's world here (an editor's: arrived whole)
    private bool netWatchLeftWas_ = false, netWatchRightWas_ = false, netWatchTouchWas_ = false;

    // Another player's aura (his shield, power or cloud, the original's m_netBlupiSec,
    // decblock.cpp:1696-1715): where his sprite's centre is and his rank (the cloud's sparks' offset).

    // Naming a recording (2026-11-10): Name (mode 4), then a recorded position; the keyboard on
    // the screen (or the real one) types it; OK, Enter or a click off the keyboard keeps it
    // (RenameDemo()), Cancel or Escape leaves it.
    private bool demoNaming_ = false;
    private int demoNameSlot_ = 0;
    private string demoNameDraft_ = "";
    private ScreenKeyboard demoKeyboard_ = new();
    // The Setup's Nickname (a Galaxy addition, the owner, 2026-11-11): the selected player's
    // nickname typed on a panel over the main Setup, on the real keyboard or the one on the
    // screen; OK or Enter keeps it (saved at once), Cancel or Escape leaves it as it was.
    private bool nicknameEditing_ = false;
    private string nicknameDraft_ = "";
    private ScreenKeyboard nicknameKeyboard_ = new();

    // The arrows and A on the demo positions, the galaxy screen and the world screen (2026-11-10,
    // FocusNavigator.hpp): what they chose (drawn lit), and the keys as they were last update.
    private FocusNavigator focusNavigator_ = new();
    private Rect? focusHighlight_ = null;
    private uint focusKeysWas_ = 0;
    private int focusMouseX_ = -1, focusMouseY_ = -1;
    private bool focusPadBWas_ = false;

    // The web's xnjttjpo edits undone (2026-11-09): Pause shows "Original" while the campaign
    // world played has an edit kept (CustomWorldStorage HasCampaignEdit(), only ever on the web);
    // its first click arms it ("Sure?"), the second puts the shipped world back and restarts.
    private bool revertArmed_ = false;
    // Keys typed into the galaxy's name (the editor's galaxy screen), with Shift, as they came.
    public List<(Keys, bool)> browserTypedKeys_ = [];
    // A Shift press seen as an event: the next key typed is a capital (the frame's snapshot can
    // miss a Shift pressed and let go between two updates).
    private bool typedShiftPending_ = false;
    // The players' galaxies' names for the menu's panel, read again on each return to the menu.
    private string[] galaxyNames_ = ["", "", ""];
    private bool galaxyNamesStale_ = true;

    // The xnjttjpo cheat (BD-0118, Speedy Blupi's XMISSION): the 3D editor on the world being
    // played, its Stop back to that mission from its start. editorMission_ is the mission
    // (0: an ordinary editor visit), with the lives it had.
    private bool xmissionPending_ = false;
    private int editorMission_ = 0;
    private int editorMissionLives_ = 3;

    // The player's own galaxy (BD-0119, CustomWorldStorage GalaxyDir()): played with the
    // campaign's rules from its own folder, the gamer's galaxy progress in SaveData. -1: the
    // campaign. No resume file is written for it.
    private int galaxyGamer_ = -1;

    private SortedDictionary<string, string> resumeSelftestSignature_ = new();
    private int goldenTraceTick_ = 0;
    private string goldenTraceLines_ = "";

    // Real `fadeOutPhase` (plan.md MENU-088/089) -- see SetPhase()'s
    // own comment above for the full real deferred-transition
    // mechanic this drives. `None` means "not currently exiting"
    // (covers both Play and every other phase's own settled/idle
    // state); any other value is the real pending destination during
    // an active ~1.0s exit fade.
    private GamePhase fadeOutPhase_ = GamePhase.None;

    // Real `phaseTime` (2026-07-13, plan.md MENU-046..057), verified
    // directly against `Game1.hpp`'s own doc comment ("phaseTime==0"
    // is a `SetPhase()` postcondition) and `Game1.cpp:237`'s
    // unconditional `phaseTime++` every Update() tick regardless of
    // phase. Ported as elapsed SECONDS since the last `SetPhase()`
    // call (not a raw frame counter) since the real formulas this
    // drives are all expressed as `phaseTime / Config::ScaleTime(N)`
    // at a real 20fps base rate -- dividing by N/20 seconds is exactly
    // equivalent and framerate-independent, unlike counting ticks.
    // Currently drives only the Win/Lost `blupiyoupie.png` animation
    // (`InputPad::DrawWinLost`); not used for the Play-phase
    // gameplay simulation, which has no timer concept of its own.
    private float phaseTimeSeconds_ = 0.0f;

    // Real mobile-eggbert bottom HUD + the interim animation-state
    // indicator (2026-07-10, see Hud.hpp) -- replaces the earlier
    // SpriteBatch-based HUD entirely: on CNA's Vulkan backend every
    // SpriteBatch batch is recorded BEFORE every 3D draw within the
    // frame, so a sprite HUD gets painted over by the 3D scene (the
    // "icon visible for a second, then gone" live report); Hud draws
    // real 3D quads instead, recorded in genuine submission order on
    // both backends.
    private Hud hud_ = null!;

    // Real mobile-eggbert on-screen touch controls (2026-07-13,
    // plan.md MENU-021..027/028..039, see InputPad.hpp) -- mouse-
    // driven Pause row (real background/character art + 5 real
    // pad.png buttons, Continue/Restart functionally wired) and Play
    // on-screen D-pad/Jump/Action/Pause controls, OR'd with keyboard
    // input in the movement block below. UpdatePlay()'s/UpdatePause()'s
    // own return value tells this class whether the current mouse
    // press landed on a control, so the pre-existing mouse drag-look
    // camera code (below) can skip its own handling and avoid the two
    // features fighting over the same left-mouse-button input.
    private InputPad inputPad_ = new();
    private readonly GalaxyEggbert.Editor.EditorDeviceControls editorDevices_ = new();

    // Minimal settings persistence (2026-07-13, plan.md MENU-067, see
    // SaveData.hpp for why this is NOT byte-compatible with the
    // real mobile-eggbert GameData). Loaded once in LoadContent();
    // Save() is called right after the SetupSounds toggle, matching
    // the real source's own "write immediately on toggle press"
    // behavior.
    private SaveData saveData_ = new();

    // In-game 3D world editor (plan.md section 6, EDITOR-1xx tasks) --
    // see WorldEditor's own class comment. Entered via GalaxyEggbert::Def::GamePhase::
    // Editor, from the Init screen's own Editor button.
    private readonly GalaxyEggbert.Editor.WorldEditor worldEditor_ = new();

    // Play-test session state (plan.md EDITOR-108) -- true while
    // GalaxyEggbert::Def::GamePhase::Play is running a custom world launched from the
    // editor's Play-Test button rather than a real mission. Checked at
    // every real mission-transition site (Win/Lost return, PauseBack,
    // PauseMenu) to route back to the editor (LoadCustomWorldForEditing,
    // see its own comment) instead of the real hub, and to skip the
    // real saveData_ checkpoint (a sandbox world has no real mission
    // number to persist).
    private bool editorPlayTestActive_ = false;
    private bool titleSceneRequested_ = false;
    // worlds3d/title.vwr failed to load: the loading screen (OR-0009) and the editor's
    // world list (OR-0012) stop asking for the title scene and draw their plain screens.
    private bool titleSceneUnavailable_ = false;
    private bool titleSceneActive_ = false;
    // The start's loading screen waits for the title scene: black until it is up (DrawFrame()).
    private bool TitleScenePending()
    {
        return phase_ == GamePhase.Wait && !titleSceneActive_ && !titleSceneUnavailable_;
    }
    private float titleSceneTime_ = 0.0f;
    private string editorPlayTestWorldPath_ = "";

    // Hidden cheat menu (plan.md CHEAT-001..009, 2026-07-13) -- real
    // gesture zones are checked only during real Phase::Play
    // (confirmed via research); once the real 10-tap sequence
    // completes, the overlay renders layered on top of the normal
    // Play view (no phase change, no background swap) until a cheat
    // button is pressed. See `InputPad::UpdateCheatGesture()`'s own
    // class comment for the full real-behavior citation.
    private bool cheatMenuShown_ = false;

    // Real GalaxyEggbert::Def::GameSpeed (SCORE-009/010/011, added 2026-07-20, see
    // include/GalaxyEggbert/Def/GameSpeed.hpp and InputPad.cpp:582-684
    // for the full real key-mapping citations) -- F5/F6 always work,
    // F7/F8 need quickCheatEnabled_ (real "quick" typed cheat, see
    // InputPad::UpdateTypedGhostCheat()'s own TypedCheatResult), Tab
    // toggles Slow<->Normal, F12 gives a second way to open/close the
    // existing cheat-button overlay (alongside the already-implemented
    // 10-tap gesture) -- all real, all `#ifdef MODERN`-gated in real
    // source, which is mobile-eggbert's own default/active build mode
    // (not some unused legacy variant), so in scope here. Real source
    // ALSO has a Shift-hold temporary boost -- deliberately NOT ported:
    // both LeftShift/RightShift are already this engine's own crouch/
    // look-up controls (a pre-existing, more central design decision),
    // so there is no free Shift key for it without a real conflict.
    // Applied as a continuous dt-scale factor (0.5x/1x/2x/4x/8x) on
    // the core simulation calls only, NOT a literal discrete
    // N-ticks-per-frame repeat of the whole Update() block (deliberate
    // simplification, agreed with the user 2026-07-20 -- repeating the
    // whole ~1000-line Play-phase block would risk breaking a lot of
    // already-tuned once-per-frame sound/camera/HUD logic that assumes
    // "runs exactly once").
    private GameSpeed gameSpeed_ = GameSpeed.Normal;
    private bool quickCheatEnabled_ = false;
    private bool f5KeyWasDown_ = false;
    private bool f6KeyWasDown_ = false;
    private bool f4KeyWasDown_ = false; // F4: 1.5x (GameSpeed::OneAndHalf, the owner 2026-11-11)
    private bool f7KeyWasDown_ = false;
    private bool f8KeyWasDown_ = false;
    private bool f12KeyWasDown_ = false;
    private bool tabKeyWasDown_ = false;

    // Mouse drag-look (2026-07-10, user request): while the left
    // button is held, mouse deltas rotate the camera around Blupi
    // (yaw + pitch offsets on top of his facing); as soon as Blupi
    // gets movement input, the offsets decay smoothly back to zero so
    // the camera returns behind him. Works for both camera modes and
    // maps to touch-drag as well (SDL reports touch as mouse).
    private float lookYawOffset_ = 0.0f;
    private float lookPitchOffset_ = 0.0f;
    // Blupi's own look up (+1) or down (-1) eased in and out (BlupiController::GetLookVertical):
    // the camera turns that way while he holds the look.
    private float lookVertical_ = 0.0f;
    private int lastMouseX_ = 0;
    private int lastMouseY_ = 0;
    private bool mouseLookActive_ = false;

    // F11 fullscreen toggle (2026-07-10, user request), edge-detected
    // like the other key toggles. GraphicsDeviceManager is constructed
    // in the game constructor (standard XNA pattern) purely for
    // ToggleFullScreen() -- nothing else uses it yet.
    private readonly GraphicsDeviceManager graphics_;
    private bool fullscreenKeyWasDown_ = false;

    // Billboard rendering for worldRuntime_'s parsed MoveObjects
    // (15-3d-render-mapping-design.md §5/§7) — element.png, static phase
    // (no animation yet). Rebuilt every frame since billboard vertex
    // positions depend on the camera (MeshBuilder::AddBillboard faces
    // the camera's right/up) — the WorldRenderer rebuilds its mesh every frame,
    // not lazily cached like TerrainRenderer.

    // Billboard rendering for the confirmed object-m.png-sourced
    // MoveObjects (ObjectDefinitionRegistry, NEXT.md §3,
    // 2026-07-09) -- same camera-facing billboard technique as
    // the element.png batch above, but reuses terrainSheet_.Sheet
    // (object-m.png) via its own dedicated effect (BasicEffect only
    // binds one texture at a time), same reason as bigDecorEffect_.

    // Billboard rendering for the confirmed explo.png-sourced
    // MoveObjects (ObjectDefinitionRegistry, NEXT.md §3,
    // 2026-07-09) -- explosions/visual effects, a genuinely new texture
    // (not previously loaded anywhere in GalaxyEggbertCNA), same
    // camera-facing billboard technique as the element.png batch above.

    // Billboard rendering for the confirmed Blupi-skin MoveObjects
    // (ObjectDefinitionRegistry, NEXT.md §3, 2026-07-09) --
    // ObjectType200 sources blupi.png, ObjectType201/202/203 source
    // blupi1.png -- two separate
    // textures/effects/renderers since BasicEffect only binds one
    // texture at a time. blupiObjectTexture_/blupiObjectEffect_ are
    // deliberately separate from the existing blupiIconTexture_/
    // blupiIconBatch_ above (that pair is 2D SpriteBatch-coupled for
    // the HUD indicator, not reusable for this 3D BasicEffect path),
    // even though both load the same blupi.png file.

    // Billboard rendering for worldRuntime_'s parsed BigDecor: cells
    // (NEXT.md §8 task 3, mobile-eggbert-reference/
    // 01-world-file-format.md §2.3 / 15-3d-render-mapping-design.md
    // §9.2 — confirmed non-colliding, Billboard render mode). Eggbert 2
    // draws this layer through CHEXPLO, so its ids sample explo.png,
    // not the identically numbered object-m.png terrain tiles. Only
    // ever non-empty when a world was loaded via
    // LoadFromMobileEggbertFile(); `.vwr` worlds now carry sparse 3D
    // BigDecorRecord entries too.
    // bigDecorCells_ is refreshed by RebuildWorldPresentation(), so
    // editor placement/removal appears immediately; only the
    // camera-facing billboard mesh is rebuilt per frame.
    private readonly record struct BigDecorCell(float WorldX, float WorldY, float WorldZ, ushort Icon);
    private List<BigDecorCell> bigDecorCells_ = new();
    // The BigDecor models' shapes (WorldRuntime::SetBigDecorShapes), measured when they load.
    private BigDecorShapes bigDecorShapes_ = new();
    private bool graceWasInVehicle_ = false;


    // Platform-lift/crate UniformCube object path (NEXT.md §8 task 3,
    // mobile-eggbert-reference/15-3d-render-mapping-design.md §5's two
    // confirmed "render as a cube, not a billboard" exceptions:
    // ObjectType1/47/48 platform lifts and ObjectType12 crates, see
    // ObjectDefinitionRegistry's SolidCube mode). Reuses terrainSheet_.Sheet
    // (object-m.png, the confirmed-correct sheet for these types) via
    // its own effect, same reason as bigDecorEffect_ above. Rebuilt
    // every frame in Draw() (2026-07-09) using each MobileObjSpec's
    // real per-instance phase, same reason and pattern as the
    // billboard renderers below -- an uploaded GpuMesh has no in-place UV
    // update API, only construction from mesh data, so a fresh
    // mesh each frame is the only way for types 47/48's chenille icon
    // formulas to actually animate (cheap here, only a handful of cube
    // objects).

    // Third-person-mode 3D model (2026-07-09, NEXT.md §3) -- CNA's
    // generic SkinnedModel/SkinnedEffect path (../cna/docs/
    // skinned-model-ext.md), loaded via getContentProperty() with its
    // RootDirectory pointed at avatars3d/ (see LoadContent()).
    // Loads the real Blupi converted from the original Ray Dream scenes
    // (avatars3d/blupi/, tools/rd4_to_gltf/, 2026-10-23) when present,
    // else the temporary CC0/CC-BY placeholder fox
    // (avatars3d/blupi_placeholder/, see its own README.md).
    // blupiModelLoaded_ guards against avatars3d/ being absent (e.g. a
    // build that never ran the CMake copy step) -- degrades to staying
    // in first-person mode rather than crashing.
    private SkinnedModel? blupiModel_;
    private bool blupiModelLoaded_ = false;
    private bool blupiModelIsReal_ = false;

    // The real model's per-clip data (avatars3d/blupi/clips.txt, written
    // by tools/rd4_to_gltf/build_clip_library.py): one texture per
    // expression and, per clip, the expression of every frame at
    // BlupiController's kAnimFps, drawn on the part named blupiFacePart_;
    // the clips that turn him toward or away from the sprites' viewer,
    // which put the third-person camera on his right (chaseCamera_);
    // and the vehicles (blupiVehicles_).
    private List<Texture2D> blupiFaces_ = new();
    private Dictionary<string, List<int>> blupiClipFaces_ = new();
    private string blupiFacePart_ = "";
    private double blupiFaceRate_ = 8.0;
    private HashSet<string> blupiViewerClips_ = new();
    // The vehicles he rides (clips.txt "vehicle" lines): separate models
    // with the vehicle clips' names, drawn with his transform and time.
    public List<(string, SkinnedModel)>
        blupiVehicles_ = [];
    // The enemy Blupis (EnemyBlupi.hpp, OR-0063): a copy of every texture of his model, his
    // faces, his helicopter and his tank, the hue turned as blupi1.png's, keyed by the
    // original; built with the real model (BuildEnemyBlupiTextures), empty without it, when
    // they stay blupi1.png billboards.
    private Dictionary<Texture2D, Texture2D> enemyBlupiTextures_ = new();
    // Editor-only variants of yellow body/face materials, keyed by the original texture.
    private Dictionary<Texture2D, Texture2D>[] editorStartTextures_ = [[], [], []];

    // What AppendSceneMoments() saw last tick (landing, into the water, teleporting).
    private readonly EffectParticles effectParticles_ = new();
    private bool momentWasGround_ = true;
    private bool momentWasSwimming_ = false;
    private bool momentWasTeleporting_ = false;
    private int momentAirTicks_ = 0;
    // What Ultra lends the world's shaders (UltraAssets.hpp) and what it points at.
    // Ultra's light from around for the terrain (TerrainGi.hpp): the block types' colours, at load.
    private TerrainGiSettings terrainGi_ = new();

    private Dictionary<ulong, Vector3> spriteGiCache_ = new();
    private object? spriteGiTerrain_;
    // The two waters' bodies for the effects' water shaders (SceneEffects::water), from the atlas.
    private Vector4[] waterBodies_ = new Vector4[2];

    private readonly UltraSceneAssets ultraAssets_ = new();
    private SkyEnvironment? ultraSkyData_;
    private Texture2D? ultraSky_;
    private readonly PostProcess postProcess_ = new();
    private readonly UltraFinish ultraFinish_ = new(); // Ultra's, in place of postProcess_


    private bool worldIntoTarget_ = false; // the world is being drawn into postProcess_'s target
    // The world's sky colour for the effects' distance haze: the middle of its background picture.
    private Vector3 backgroundHaze_ = new(0.0f, 35.0f / 255.0f, 98.0f / 255.0f);
    private SceneFrame sceneFrame_ = new();
    private WorldRenderer worldRenderer_ = new();
    // The editor's target, read once a frame for the scene's selection overlays.
    private GalaxyEggbert.Editor.EditTarget? sceneEditTarget_ = null;
    // A vehicle pickup's model and standing clip when the real vehicle
    // model replaces its billboard (kParkedVehicles); model is nullptr
    // otherwise.

    // Objects drawn as 3D models converted from the Ray Dream scenes
    // their sprites were rendered from (avatars3d/objects/, plan.md
    // Phase 7B): the models in index.txt's order, and which of them draws
    // which sprite icon. An icon objectModelTable_ lists is drawn as its
    // model instead of its billboard; any other icon stays a billboard.
    private List<SkinnedModel> objectModels_ = new();
    // Each object model's reach: its vertices' farthest distance from its origin (blocks), for
    // the frustum test of the model pass (drawModel). Models out of view are not drawn: the
    // treasure chest is 68 068 triangles, a plant 182 496. GALAXY_MODEL_CULL=0 draws them all.
    private List<float> objectModelRadii_ = new();
    // Per object model, its parts' Ray Dream materials (empty: none), for the effects' model shader.
    private List<List<ProceduralMaterial>> objectPartMaterials_ = new();
    private bool modelCulling_ = true;
    // GALAXY_PERF=1 (measurements): every 2 s on stdout the mean Draw time and the model pass's
    // models drawn, their triangles and the models culled, a frame each.
    private bool perfEnabled_ = false;
    private int perfFrames_ = 0;
    private double perfDrawSeconds_ = 0.0;
    private long perfModelDraws_ = 0;
    private long perfModelTriangles_ = 0;
    private long perfModelCulled_ = 0;
    // GALAXY_PERF: an update or a draw over 20 ms named (what is left of the stutter, OR-0074),
    // and the updates CNA runs back to back to catch up before a draw.
    private int perfUpdatesSinceDraw_ = 0;
    private long perfUpdates_ = 0;
    // A sign's painted face (its digit or world picture) as a decal on its model (MR-0006;
    // avatars3d/objects/<sign>/decals.txt): the texture and its rectangle in model space.
    private struct SignDecal
    {
        public SignDecal() { }
        public Texture2D Texture = null!;
        public float Left = 0, Right = 0, Top = 0, Bottom = 0, Depth = 0;
    }
    private Dictionary<int, SignDecal> signDecals_ = new();
    private readonly record struct SignDecalCell(ushort Icon, float X, float Y, float Z, float Yaw);
    private List<SignDecalCell> signDecalCells_ = new(); // this frame's signs with a decal
    // The electrode's sparks (Q-005): per icon 238-242 its painted sparks, drawn facing the camera
    // over its model (avatars3d/objects/electro238_electro/sparks/<icon>.png), and this frame's cells.
    private Dictionary<int, Texture2D> electrodeSparks_ = new();
    private List<SignDecalCell> electrodeCells_ = new();
    // Element 253-255: the lit fuse's painted star; 252 has no decal.
    private Dictionary<int, Texture2D> dynamiteSparks_ = new();
    private List<SignDecalCell> dynamiteSparkCells_ = new();
    // The glue model was drawn this frame: its strands follow (Q-006).
    private bool glueStrandsPending_ = false;
    private ObjectModelTable objectModelTable_ = new();

    // The original's m_blupiFocus: false while he is busy -- taking a pickup, teleporting, waving
    // goodbye, cheering at the exit (Win, Decor.cpp:1904, 6176) -- on the ground (in the air he
    // counts as focused for the hazards, Decor.cpp:5788).
    private bool BlupiFocused()
    {
        return !blupi_.IsOnGround() ||
            !(blupi_.IsPickupFrozen() || blupi_.IsTeleporting() || blupi_.IsBye() || winCheerActive_);
    }

    private bool BlupiFocusRaw()
    {
        return !(blupi_.IsDeathLocked() || blupi_.IsDeathHidden() || blupi_.IsPickupFrozen() ||
            blupi_.IsTeleporting() || blupi_.IsBye() || winCheerActive_);
    }
    // Out of play for the shots (Decor.cpp:5914-5917): cheering at the exit (Win), waving goodbye
    // (Bye), dying (Clear*, Glu, Electro) or gone after it (Hide). Not the busy states: a shot
    // still meets him taking a pickup or teleporting.
    private bool BlupiOutOfPlay()
    {
        return winCheerActive_ || blupi_.IsBye() || blupi_.IsDeathLocked() || blupi_.IsDeathHidden();
    }

    private bool terrainReliefsLoaded_ = false;
    private bool terrainReliefOverhangs_ = false;
    private float terrainReliefRadius_ = 8.0f;
    // A fresh terrain builds every near relief chunk at once (no cubes popping into reliefs).
    private bool terrainReliefWarm_ = false;

    // Tracks which clip is currently playing so blupiClipTimeSeconds_
    // resets to 0 on a change instead of continuing from a position that
    // may be past the new clip's own duration (clips have different
    // lengths -- Walk is ~0.7s, Survey ~3.4s, see avatars3d/
    // blupi_placeholder/README.md). Accumulated in Update() regardless
    // of camera mode so switching into third-person mid-animation
    // starts a clip at a sensible position, not always frame 0.
    private string blupiActiveClipName_ = "";
    private double blupiClipTimeSeconds_ = 0.0;

    // Down-arrow turn-around in progress (see Update()): seconds left, its
    // length (TurnAroundSeconds) and the yaw it started from; Down's
    // previous state, so one press turns once.
    private float turnAroundRemaining_ = 0.0f;
    private float turnAroundDuration_ = 0.3f;
    private float turnAroundStartYaw_ = 0.0f;
    private bool turnAroundDownWasHeld_ = false;

}
