using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Game;

public sealed class InputPad
{
    public CheatKeyboard CheatKeys() { return cheatKeyboard_; }

    // Additional input derived from the on-screen Play controls, meant
    // to be OR'd/combined with keyboard input by the caller (mouse and
    // keyboard both work simultaneously, same as the real source
    // supporting touch+physical-button input side by side).
    public struct PlayInput
    {
        public float TurnInput = 0.0f;   // -1/0/+1, D-pad X axis
        public float MoveInput = 0.0f;   // -1/0/+1, D-pad Y axis
        public bool FireHeld = false; // vehicle fire is held, independent of release-triggered Action
        public bool JumpHeld = false;    // PlayJump, level-triggered
        public bool ActionPressed = false; // PlayAction, edge-triggered (single-fire)
        public bool PausePressed = false;  // PlayPause, edge-triggered (single-fire)
        public bool BackUpHeld = false;    // the back-up button (Galaxy's, 2026-11-02), held
        // The crouch button, held: the original's PlayDown (pad icon 23, Down while held,
        // InputPad.cpp:943). The original shows it only with the accelerometer, where its stick
        // is gone; Galaxy's stick moves forward and back, so crouching needs it always.
        public bool CrouchHeld = false;

        public PlayInput() { }

        public PlayInput(float turnInput = 0.0f, float moveInput = 0.0f, bool fireHeld = false, bool jumpHeld = false, bool actionPressed = false, bool pausePressed = false, bool backUpHeld = false, bool crouchHeld = false)
        {
            TurnInput = turnInput;
            MoveInput = moveInput;
            FireHeld = fireHeld;
            JumpHeld = jumpHeld;
            ActionPressed = actionPressed;
            PausePressed = pausePressed;
            BackUpHeld = backUpHeld;
            CrouchHeld = crouchHeld;
        }
    }
    public void SetVehicleFireEnabled(bool enabled) { vehicleFireEnabled_=enabled; }
    // The accelerometer steering (the Setup's, the device's sensor delivering): the stick gives way
    // to a Forward and a Back button in its corner (Back as the back-up button, which is not shown
    // then), the device's tilt turning him (the owner, 2026-11-09).
    public void SetAccelerometerMode(bool on) { accelMode_ = on; }
    public bool IsAccelerometerMode() { return accelMode_; }
    // One finger on a touch screen (CNA's TouchLocation, in screen pixels).
    public struct TouchPoint
    {
        public int Id = 0;
        public float X = 0.0f, Y = 0.0f;
        public bool Pressed = false;  // it touched down this frame
        public bool Released = false; // it lifted this frame (its last position)

        public TouchPoint() { }

        public TouchPoint(int id = 0, float x = 0.0f, float y = 0.0f, bool pressed = false, bool released = false)
        {
            Id = id;
            X = x;
            Y = y;
            Pressed = pressed;
            Released = released;
        }
    }

    // Words in colour centred on screen points (the "position" cheat's axes' names).
    public struct ScreenLabel
    {
        public float X = 0.0f;
        public float Y = 0.0f;
        public string Text = "";
        public Vector3 Colour = new();
        public float Scale = .55f;

        public ScreenLabel() { }

        public ScreenLabel(float x = 0.0f, float y = 0.0f, string text = "", Vector3 colour = default, float scale = .55f)
        {
            X = x;
            Y = y;
            Text = text;
            Colour = colour;
            Scale = scale;
        }
    }

    // The panel's rectangle for those names (screen pixels), for the test.
    public struct CheatListRect
    {
        public float X0, Y0, X1, Y1;

        public CheatListRect(float x0 = default, float y0 = default, float x1 = default, float y1 = default)
        {
            X0 = x0;
            Y0 = y0;
            X1 = x1;
            Y1 = y1;
        }
    }

    // Pause-row buttons. showBack/showRestart mirror the real
    // conditional visibility (`mission!=1`, `mission!=1 &&
    // mission%10!=0`) -- Menu/Setup/Continue are always shown, matching
    // the real source exactly. Continue/Restart/Setup/Menu are all now
    // wired to real, distinct destinations (Menu -> Init, 2026-07-13,
    // now that Init actually exists -- the earlier "no destination
    // screen exists yet" blocker no longer applies); Back's real
    // destination (hub-world navigation) still doesn't exist here, a
    // documented gap, not a silent omission.
    // DrawPause() also draws each visible button's real text label
    // underneath it (confirmed 2026-07-13 against `Game1::
    // DrawButtonsText()`'s real `DrawTextUnderButton()` calls for
    // `Phase::Pause` -- "Home"/"Back"/"Setup"/"Restart"/"Continue",
    // the real English strings; note the real `Menu`/`PauseMenu`
    // button's real EN text is "Home", not "Menu").
    //
    // Real fade-out transitions (plan.md MENU-088/089, 2026-07-13, a
    // dedicated research pass into the real `fadeOutPhase` deferred-
    // transition mechanic): `phaseTimeSeconds`/`fadeOutPhase` together
    // drive TWO distinct real animations sharing this same
    // blupiyoupie.png character at (418,190):
    // - `fadeOutPhase==None` (i.e. NOT currently exiting -- covers
    //   both a fresh entry into Pause/Resume and the settled idle
    //   state once it's finished): a real 0.75s grow-from-a-point +
    //   decelerating 360° spin (`num=min(phaseTimeSeconds/0.75,1)`,
    //   `rotation=(1-num)²*360`) -- confirmed via research this is
    //   NOT part of the generic phase-commit fade at all, it is
    //   Pause/Resume's OWN entrance flourish (same category as Win's
    //   pulse / Lost's grow-in, which this engine already ports).
    // - `fadeOutPhase==Play`: the real exit-to-Play fade -- blupiyoupie
    //   grows from 1x to 11x native size while linearly fading from
    //   opaque to transparent over the real 1.0s commit window (same
    //   "blow up and vanish" idiom already confirmed for Init->Play,
    //   just centered at Pause's own (418,190)).
    // - `fadeOutPhase==PlaySetup` (Pause only -- Resume never reaches
    //   PlaySetup): the real exit-to-PlaySetup fade -- blupiyoupie
    //   slides horizontally off to the right at FIXED native size/
    //   opacity, quadratic ease-in, over 1.0s (no scale/fade/rotation
    //   change at all).
    // - `fadeOutPhase==Init` (or anything else): the real exit-to-Init
    //   fade -- the SAME grow+spin formula as the entry flourish
    //   above, but run in reverse (shrinks to nothing while spinning
    //   UP from 0° to 360°) over the first 0.75s of the 1.0s commit
    //   window -- confirmed via research this leaves a real ~0.25s
    //   "dead" window where the icon has already vanished but the
    //   phase hasn't committed yet; reproduced faithfully, not
    //   "fixed," since it's confirmed real behavior.
    // Real buttons/labels are hidden entirely while `fadeOutPhase !=
    // None` (confirmed: `DrawButtonsBackground()`/`inputPad.Draw()`/
    // `DrawButtonsText()` are all gated on `fadeOutPhase==None` in the
    // real source) -- NOT hidden during the entry flourish itself,
    // only during an active exit.
    public struct PauseInput
    {
        public bool ContinuePressed = false;
        public bool RestartPressed = false;
        public bool SetupPressed = false;
        public bool MenuPressed = false;
        // Real `PauseBack` (plan.md MENU-035, wired 2026-07-17 once the
        // hub/mission-progression system existed to give it a real
        // destination) -- the button rect/press-tracking already
        // existed (`kPauseControlBack`), it just wasn't surfaced here.
        public bool BackPressed = false;
        // Galaxy's own (BD-0116): the Record button, top right as the menu's Exit -- the demo
        // positions, then the mission again from its start, recorded.
        public bool RecordPressed = false;
        // Galaxy's own (2026-11-09): "Original", left of Record, on the web for a shipped world
        // edited with xnjttjpo: the world as shipped again.
        public bool OriginalPressed = false;

        public PauseInput() { }

        public PauseInput(bool continuePressed = false, bool restartPressed = false, bool setupPressed = false, bool menuPressed = false, bool backPressed = false, bool recordPressed = false, bool originalPressed = false)
        {
            ContinuePressed = continuePressed;
            RestartPressed = restartPressed;
            SetupPressed = setupPressed;
            MenuPressed = menuPressed;
            BackPressed = backPressed;
            RecordPressed = recordPressed;
            OriginalPressed = originalPressed;
        }
    }

    // The ten demo positions (BD-0116), over the pause screen: a click on one records the
    // mission into it, "Original" under a recorded one gives it back its shipped demo, Cancel
    // (or Escape, the caller) closes it. Export and Import (2026-11-09) beside Cancel switch
    // what a click on a position does (the caller's mode, shown by the title and the button
    // drawn pressed). Released over the same control, as the menu's buttons.
    public struct DemoSlotInfo
    {
        public bool Recorded = false; // the player's recording, not the shipped demo
        public string Line1 = "", Line2 = "";

        public DemoSlotInfo() { }

        public DemoSlotInfo(bool recorded = false, string line1 = "", string line2 = "")
        {
            Recorded = recorded;
            Line1 = line1;
            Line2 = line2;
        }
    }
    public struct DemoSlotsInput
    {
        public int RecordSlot = 0;  // 1-10: the position clicked (record into it, or export/import it)
        public int RestoreSlot = 0; // 1-10: its shipped demo again
        public bool CancelPressed = false;
        public bool ExportPressed = false;
        public bool ImportPressed = false;
        public bool NamePressed = false; // Name (2026-11-10): a click on a position names its recording
        public int KeyboardKey = -1;     // naming: the keyboard's key pressed (ScreenKeyboard index)
        public bool OutsideClick = false; // naming: a click off the keyboard (keeps the name)
        public int ImportRow = 0; // 1-kDemoListRows: a file of the list chosen (the list shown)
        public int DeleteRow = 0; // 1-kDemoListRows: the bin of that row
        public bool PrevPage = false, NextPage = false;

        public DemoSlotsInput() { }

        public DemoSlotsInput(int recordSlot = 0, int restoreSlot = 0, bool cancelPressed = false, bool exportPressed = false, bool importPressed = false, bool namePressed = false, int keyboardKey = -1, bool outsideClick = false, int importRow = 0, int deleteRow = 0, bool prevPage = false, bool nextPage = false)
        {
            RecordSlot = recordSlot;
            RestoreSlot = restoreSlot;
            CancelPressed = cancelPressed;
            ExportPressed = exportPressed;
            ImportPressed = importPressed;
            NamePressed = namePressed;
            KeyboardKey = keyboardKey;
            OutsideClick = outsideClick;
            ImportRow = importRow;
            DeleteRow = deleteRow;
            PrevPage = prevPage;
            NextPage = nextPage;
        }
    }
    // Import's list of shared files (2026-11-09), in place of the positions: a page of rows, a
    // file each with its bin; arrows under them when there is more than a page.
    public const int kDemoListRows = 7;

    // My recordings: seven large entries in two columns. The spare eighth cell holds
    // paging and web upload; the six actions below are also position-button height.
    public const int RecordingPlay = 7, RecordingRename = 8, RecordingDelete = 9, RecordingExport = 10, RecordingMenu = 11,
        RecordingCancel = 12, RecordingPrev = 13, RecordingNext = 14, RecordingAdd = 15;

    // PlaySetup/MainSetup screen (plan.md MENU-058..069). PlaySetup is
    // reachable via Pause's real Setup button (see UpdatePause()'s own
    // comment); MainSetup is reachable via the real Init menu's own
    // InitSetup button (plan.md MENU-006..020, added 2026-07-13 once
    // Init actually existed here). Real setup.png background
    // (confirmed exact 640x480). Real button rects verified directly
    // against `InputPad.cpp`'s own bsf2=drawBoundsHeight*140/480
    // formula -- AT drawBoundsHeight=480 (this engine's own reference
    // height) bsf2 is EXACTLY 140, meaning these rects need no
    // proportional adaptation at all (unlike the Pause row's
    // bsf1-based layout) -- a rare literal 1:1 port. SetupSounds is
    // functionally wired to the pre-existing Sound::SetEnabled()/
    // IsEnabled() (a real, meaningful desktop equivalent of the real
    // sound on/off toggle); its icon really swaps between 13 (on) and
    // 21 (off), not just an opacity change (confirmed via
    // `Pixmap.cpp`'s own `selected ? 13 : 21` -- a DIFFERENT real
    // "pressed" convention from every other button in this class).
    // SetupJump/SetupZoom/SetupAccel toggle and are saved like Sounds (OR-0010, 2026-11-02):
    // the Jump button's side mirrors the play controls, automatic zoom brings the chase
    // camera in while he walks (Decor::MoveHotSpot), the accelerometer steers with the
    // device's tilt where there is one (Microsoft::Devices::Sensors::Accelerometer).
    //
    // SetupReset (`showReset` -- real: shown ONLY on `MainSetup`,
    // confirmed via `Game1::DrawButtonsText()`'s own `if (phase ==
    // MainSetup)` gate around its label draw, hence `showReset` being
    // the CALLER's job, mirroring the pattern already used for
    // Pause's showBack/showRestart) is now fully wired: real
    // `SetupReset -> gameData.Reset(); gameData.Write();` (confirmed
    // 2026-07-13 via `Game1.cpp` -- the SAME full reset as Cheat5, not
    // a per-gamer-only reset, despite the button's own real label
    // implying otherwise) maps directly onto `SaveData::Reset()`/
    // `Save()`, now that `SaveData` actually exists. Real label
    // ("Player {0} :\nErase progress", 2 lines) is collapsed to one
    // line here ("Player {0}: Erase progress") -- no multi-line text
    // renderer exists in this class, a documented simplification of
    // the label's formatting only, not its real gamer-letter content
    // (now meaningful via `SaveData::GetSelectedGamer()`).
    //
    // SetupReturn is real-position/icon/label AND fully functional
    // (confirmed via `Game1.cpp`'s real `SetupReturn` handler: `if
    // (playSetup) SetPhase(Play,-1); else SetPhase(Init);` -- now
    // BOTH branches are reachable here, so the caller picks Play vs.
    // Init based on which of PlaySetup/MainSetup is current).
    //
    // Real fade-out transitions (plan.md MENU-088/089, 2026-07-13):
    // speedyblupi.png slides in from off-screen-right while fading in
    // (`num=1-(1-t)²` eased over 1.0s, `opacity=num²`, `Left=720-640*
    // num, Right=1360-640*num`) whenever entering (`fadeOutPhase==
    // None`); the SAME formula with `num`/`num2` both inverted plays
    // during an active exit (`fadeOutPhase!=None`) -- confirmed via
    // research this is shared verbatim by MainSetup and PlaySetup, NOT
    // gated by which one it is. Two `gear.png` decorations (native
    // 226x226) at real FIXED rects -- (487,148)-(713,374) at native
    // size, and (118,268)-(570,720) at literally 2x native size, a
    // real intentional asymmetry, not a mistake -- perpetually rotate
    // (`num2` keeps growing slowly even once idle/settled,
    // `rotation1=-num2*250°`, `rotation2=+num2*125°` counter-rotating
    // at half rate) with opacity ramping `0.5→0.1` while entering
    // (real: the exit side's opacity ramp is the mirror, `0.1→0.5`,
    // confirmed as genuinely real even though it reads as visually odd
    // -- see this class's own `.cpp` comment). None of this pauses
    // interactivity: real buttons are hidden ONLY during an active
    // EXIT fade (`fadeOutPhase!=None`), not during the entry
    // animation, which plays purely as a decorative overlay on top of
    // an already-interactive screen.
    public struct SetupInput
    {
        public bool SoundsToggled = false;
        public bool JumpToggled = false;  // SetupJump: the Jump button's side (OR-0010)
        public bool ZoomToggled = false;  // SetupZoom: automatic zoom on action
        public bool AccelToggled = false; // SetupAccel: the accelerometer
        public bool TerrainToggled = false; // 3D terrain (a Galaxy setting, SaveData::GetTerrainRelief)
        public bool EffectsToggled = false; // 3D effects: the next level (a Galaxy setting, SaveData::GetEffectsLevel)
        public bool FrameRateToggled = false; // Frame rate: the next one (SaveData::GetFrameRate)
        public bool TexturesToggled = false;  // Textures: auto, 1x, 2x in turn (SaveData::GetTextureScale)
        public bool ResetPressed = false;
        public bool ReturnPressed = false;
        // Nickname (a Galaxy addition, the owner, 2026-11-11): the selected player's nickname
        // to type; shown with Erase progress, in the main Setup only.
        public bool NicknamePressed = false;
        public bool LanguagePressed = false;  // Language: the next language (BD-0126)
        // The volume sliders (0..100) while one is dragged, -1 otherwise; volumeReleased the
        // frame the slider is let go (save then).
        public int EffectsVolume = -1;
        public int MusicVolume = -1;
        // The accelerometer's sensitivity slider (0..100) while dragged (shown only with the
        // accelerometer on, as the original's accelSlider), -1 otherwise.
        public int AccelSensitivity = -1;
        public bool VolumeReleased = false;

        public SetupInput() { }}
    // The Setup's "Jump button on the right" (on by default): off, the stick and the Jump and
    // Action buttons trade sides (the original's getJumpRightProperty()).
    public void SetJumpRight(bool jumpRight) { jumpRight_ = jumpRight; }
    // The host's cached device capability, independent of the saved accelerometer option.
    // Both Setup screens hide its controls and exclude them from input/focus when absent.
    public void SetAccelerometerSupported(bool supported) { accelSupported_ = supported; }

    // Resume screen (plan.md MENU-040..045). Real background is
    // pause.png, the SAME image as Pause (confirmed via `Game1.cpp`'s
    // real `SetPhase()` background dispatch: `case Phase::Pause: case
    // Phase::Resume: BackgroundCache("pause");` -- one shared case),
    // reusing `DrawPause()`'s own background+character draw, INCLUDING
    // its real 0.75s entry grow+spin flourish and exit-to-Init
    // shrink+reverse-spin fade (2026-07-13, plan.md MENU-088/089,
    // confirmed via research: "Resume's entry animation is not
    // separately coded; it is bit-for-bit Pause's"). Only 2 real
    // buttons, a DIFFERENT set from Pause's 5: ResumeMenu (icon 11,
    // same as PauseMenu -- real rect independently re-derived from
    // `InputPad.cpp`'s own bsf2=140 formula, NOT reused from
    // PauseMenu's rect, which is a different position) and
    // ResumeContinue (icon 10, same as PauseContinue, its own distinct
    // rect). Both get real text labels ("Home"/"Continue", confirmed
    // via `Game1::DrawButtonsText()`'s real `Phase::Resume` branch --
    // same real strings as Pause's own Menu/Continue labels).
    // ResumeMenu is now wired to real `SetPhase(Init)` (2026-07-13,
    // now that Init exists -- was previously inert for the same
    // reason PauseMenu was).
    //
    // Real ResumeContinue -> `ContinueMission()` -> `SetPhase(Play,
    // -2)` (confirmed via research): the `-2` mission sentinel
    // BYPASSES the generic fade-defer mechanism entirely -- Resume->
    // Play is the ONE transition among this engine's 5 deferring
    // source phases that is genuinely, always instant in the real
    // game, not merely fast. The caller must pass `bypassFade=true`
    // to `GalaxyEggbertGame::SetPhase()` for this specific call
    // site (not this class's concern -- `UpdateResume()` only reports
    // which button fired).
    //
    // The host offers this screen for ResumeLog or the SaveData checkpoint fallback.
    // Continue reconstructs the interrupted mission (Game1.cpp:255-270); without a valid
    // replay it loads the checkpoint. This class only reports the selected button.
    public struct ResumeInput
    {
        public bool MenuPressed = false;
        public bool ContinuePressed = false;

        public ResumeInput() { }

        public ResumeInput(bool menuPressed = false, bool continuePressed = false)
        {
            MenuPressed = menuPressed;
            ContinuePressed = continuePressed;
        }
    }

    // The original's second cheat entry (`InputPad.cpp:686-860`): a rolling lowercase-letter
    // buffer (A-Z down-edges, capped at 32, oldest dropped), built only in Play; a cheat fires
    // when the buffer ENDS with its word, and the buffer is then cleared. The words and what
    // each does are the original's `cheatEntries[]` (the desktop words of the C++ port,
    // OR-0007: "givecopter" and the rest did nothing in Galaxy, which knew only "ghost" and
    // "quick"). `buildofficialmissions` (a world-building switch) is not a player cheat here;
    // `debug` shows the MODERN diagnostics in 3D; `cheats`/`help` list the available words;
    // `zoom` (MODERN: the view 100 -> 50 -> 25 -> 12 %, `SetCheatZoom`, reset on leaving the
    // level) is a farther and higher chase camera here (OR-0079, Q-016 (a)). "killegg" is in the original's list but `Decor::CheatAction` has no case
    // for it: it does nothing there either.
    public enum TypedCheat : byte
    {
        None,
        OpenDoors,    // "opendoors": the hubs' doors toggle (no keys, as SB1/SB2; BD-0128)
            CleanAll,     // "cleanall"
            MegaBlupi,    // "megablupi": SuperBlupi
            LayEgg,       // "layegg": nine lives
            KillEgg,      // "killegg": no effect (no case in Decor::CheatAction)
            FunSkate,     // "funskate": on the skateboard
            GiveCopter,   // "givecopter": in the helicopter
            JeepDrive,    // "jeepdrive": in the jeep
            AllTreasure,  // "alltreasure"
            EndGoal,      // "endgoal"
            ShowSecret,   // "showsecret"
            RoundShield,  // "roundshield": the shield
            QuickLollipop, // "quicklollypop" (sic): the lollipop's Power
            TenBombs,     // "tenbombs": ten bombs (m_blupiPerso = 10)
            BirdLime,     // "birdlime": ten glue shots (m_blupiBullet = 10)
            DriveTank,    // "drivetank": in the tank
            PowerCharge,  // "powercharge": the charge's Cloud
            HideDrink,    // "hidedrink": the drink's Hide
            IOvercraft,   // "iovercraft": on the overcraft
            UDynamite,    // "udynamite": one dynamite stick
            WellKeys,     // "wellkeys" (SB2's spelling; Mobile Eggbert's "weelkeys", BD-0128): every key
            Ghost,        // "ghost" (MODERN): walk through walls
            Quick,        // "quick" (MODERN): F7/F8 unlocked
            Zoom,         // "zoom" (MODERN): the view out 1x -> 2x -> 4x -> 8x -> 16x (6 %) -> 1x
            Help,         // "help" / "cheats": display every supported cheat and its effect
            Compass,      // "compass": distance to nearest chest, then the exit/key
            FairPlay,     // "fairplay": clear persistent cheats and lock/unlock other cheat input
            Debug,        // "debug" (MODERN): toggle the runtime diagnostics panel
        // "xnjttjpo": Speedy Blupi's XMISSION (blupi_recon event.cpp:55, every letter after
        // the first one more), editing the official worlds; here the 3D editor on the world
        // being played (BD-0118). Not in Mobile Eggbert, which has no editor.
            XMission,
        Fps,          // "fps" (MODERN): show or hide the frames drawn a second, in the cheats' list
            Position,     // "position" (MODERN): show or hide Blupi's place in the world (x= y= z=), in the list
            Honest,       // "honest" (MODERN): every cheat off and locked until the game quits (fairplay too)
            Back,         // "back" (MODERN): rewind five seconds, again to go farther
            Mark,         // "mark" (MODERN): remember this timeline tick
            Recall,       // "recall" (MODERN): rewind to the remembered tick
            Photo,        // "photo" (MODERN): hide Play overlays
            Freeze,       // "freeze" (MODERN): stop autonomous MoveObjects
            Freecam,      // MODERN: hold the world and fly the camera
            Xray,         // MODERN: objectives and secret passages through walls
            Hitbox,       // MODERN: the collision geometry
            Restart,      // MODERN: rewind this world to tick zero
            Snap,         // MODERN: save the completed game frame
            Here,         // MODERN: land beneath the free camera
            Trail,        // MODERN: ten seconds of Blupi's positions
            Ids,          // MODERN: object list indices and type IDs
            Sounds,       // MODERN: recent sound decisions
            Chunks,       // MODERN: terrain chunk boundaries and rebuilds
            Step,         // MODERN: the world holds; F2 runs one tick (held: ten a second)
            Practice,     // MODERN: a death goes back five seconds instead of costing a life
            Replay,       // MODERN: the last ten seconds played again, then play on from there
            Warp,         // MODERN: a panel of the campaign's (or galaxy's) worlds to go to directly
            Perf,         // MODERN: the last four seconds of frames as a graph (time, update, draw, steps)
            Cascades,     // MODERN: the sun's shadow map's cascades tinted on what they shadow
        }
    public struct TypedCheatResult
    {
        public bool GhostTyped = false;
        public bool QuickTyped = false;
        // The cheat whose word was completed this call (one-shot), None otherwise.
        public TypedCheat Cheat = TypedCheat.None;

        public TypedCheatResult() { }

        public TypedCheatResult(bool ghostTyped = false, bool quickTyped = false, TypedCheat cheat = TypedCheat.None)
        {
            GhostTyped = ghostTyped;
            QuickTyped = quickTyped;
            Cheat = cheat;
        }
    }
    // The word table, in the original's order (`InputPad.cpp:715-741`).
    public enum CheatOrigin : int { SpeedyBlupi, MobileEggbert, GalaxyEggbert }
    public struct TypedCheatWord
    {
        public string Word = "";
        public TypedCheat Cheat = new();
        public string Description = "";
        public CheatOrigin Origin = CheatOrigin.SpeedyBlupi;
        public int HelpPage()
        { return Origin == CheatOrigin.GalaxyEggbert ? 1 : 0; }

        public TypedCheatWord() { }

        public TypedCheatWord(string word = "", TypedCheat cheat = default, string description = "", CheatOrigin origin = CheatOrigin.SpeedyBlupi)
        {
            Word = word;
            Cheat = cheat;
            Description = description;
            Origin = origin;
        }
    }

    // The cheats' help in pages (the owner, 2026-11-14: on a phone its two pages had very small
    // letters). On a large screen each group (HelpPage(): the original's and Mobile Eggbert's
    // words, then Galaxy Eggbert's) is one page of two columns; with large text (a touch screen,
    // tickInput_.touchControlsEnabled: phones and tablets) a group spreads over as many pages of
    // kLargeHelpRows rows in one column as it needs.
    public const int kLargeHelpRows = 7;
    public struct CheatHelpLayout
    {
        public int PerColumn;
        public bool Dense;
        public bool Large = false;
        public float RowHeight() { return Large ? 46.0f : Dense ? 24.0f : 32.0f; }
        public float RowTop(int index) { return 78.0f + (float)(index % PerColumn) * RowHeight(); }
        public float WordSize() { return Large ? .72f : Dense ? .4f : .48f; }
        public float DescriptionOffset() { return Large ? 22.0f : Dense ? 13.0f : 17.0f; }
        public float DescriptionSize() { return Large ? .52f : Dense ? .33f : .4f; }

        public CheatHelpLayout() { }

        public CheatHelpLayout(int perColumn = default, bool dense = default, bool large = false)
        {
            PerColumn = perColumn;
            Dense = dense;
            Large = large;
        }
    }
    public static CheatHelpLayout LayoutCheatHelp(int entries, bool large = false)
    {
        if (large) return new(Std.Max(1, entries), false, true);
        int rows = Std.Max(1, (entries + 1) / 2);
        return new(rows, rows > 10);
    }

    // A word clicked in the cheats' help: the next UpdateTypedGhostCheat() in Play completes it as
    // if it had been typed, under the same locks (fairplay, honest). -1 clears it.
    public void ChooseTypedCheat(int wordIndex) { chosenTypedCheat_ = wordIndex; }
    public int ChosenTypedCheat() { return chosenTypedCheat_; }

    public bool IsCheatEntryLocked() { return cheatEntryLocked_; }

    public bool IsCheatEntryLockedForRun() { return cheatEntryLockedForRun_; }

    // The menu's Multiplayer button (the network game, not on the web): shown when set.
    public void SetMultiplayerShown(bool shown) { multiplayerShown_ = shown; }

    /// <summary>The menu's Fullscreen / Window; a telephone's game always has the whole screen.</summary>
    public void SetFullscreenShown(bool shown) { fullscreenShown_ = shown; }

    // Init phase / gamer-select menu (plan.md MENU-006..020),
    // verified directly against `Game1.cpp`'s real Init rendering/
    // input dispatch (a dedicated research pass). Real init.png
    // background (confirmed 640x480); real speedyblupi.png title logo
    // (640x160) sliding DOWN from above the screen over a real 1.0s
    // entry (`num=1-(1-t)^2`, Left/Right FIXED at 80/720 -- confirmed
    // via research this is a VERTICAL slide, not the horizontal
    // "slides in from the right" an earlier doc-comment in the real
    // source itself incorrectly claims); real blupiyoupie.png
    // (shared texture with Pause/Win/Lost) scaling in 50%->100% while
    // fading in 0.25->1.0 opacity over the same 1.0s, centered at
    // real (468,280) -- a DIFFERENT position from Pause's (418,190)/
    // WinLost's (418,238). Real exit-fade animations are now ALSO
    // ported (2026-07-13, plan.md MENU-088/089, a dedicated research
    // pass into the real `fadeOutPhase` mechanic): `fadeOutPhase==
    // Play` reverses the title slide at 2x speed (`num=1-2t`, so it's
    // already off-screen again by 0.5s and keeps going negative) while
    // blupiyoupie grows from 1x to 11x native size while linearly
    // fading out (same "blow up and vanish" idiom as Pause->Play,
    // just at Init's own (468,280)); `fadeOutPhase==MainSetup` slides
    // the title back off to the right while fading (`num=(1-t)²`,
    // `opacity=num²`) while blupiyoupie stays FIXED size/position and
    // just fades out (`opacity=(1-t)²`, confirmed via research NO
    // zoom happens here despite an earlier doc-comment in the real
    // source itself claiming one). Real buttons are hidden entirely
    // while an exit fade is active (`fadeOutPhase!=None`), same rule
    // as every other screen in this class.
    //
    // Real 3 independent gamer slots (A/B/C), stacked in a column,
    // plus InitSetup/InitPlay -- all 5 rects need NO proportional
    // adaptation (verified: real `buttonSizeFactor2`/InitPlay formula
    // evaluate to the exact same values at this engine's own 480
    // reference height, same "rare literal port" situation as
    // PlaySetup's own row). A single tap on a gamer slot SELECTS it
    // (returned as gamerSelected, 0-2) but does NOT enter Play by
    // itself -- confirmed via research this matches the real source's
    // own select-then-separate-confirm behavior (`Game1::SetGamer()`
    // vs. the separate real InitPlay button). InitRanking/InitBuy are
    // NOT modeled: their real visibility gate
    // (`getIsTrialModeProperty()`/`getIsRankingModeProperty()`)
    // resolves to "never shown by default" in this port (hardcoded
    // false / QA-cheat-only, confirmed via research) -- same
    // "unreachable in this port" precedent already established for
    // the Trial phase itself.
    //
    // Real per-slot text (`Game1::DrawButtonGamerText()`/
    // `MyResource`): "Player {letter}" + "Main gates : {n}/12" +
    // "Secondary gates : {n}/52" + "Blupi : {lives}". This engine has
    // no per-gamer door-flags array (a single hand-authored .vwr
    // world, not the real 100+-level/200-door-flag structure) -- per
    // explicit user direction, the door-count lines are rendered with
    // the real STRING verbatim (static "0/12"/"0/52") rather than
    // omitted, even though those two numbers are not real tracked
    // data (only the title/lives lines reflect real per-slot state).
    public struct InitInput
    {
        public int GamerSelected = -1; // 0/1/2 if a gamer slot was just tapped (released) this frame, else -1
        public bool PlayPressed = false;
        public bool SetupPressed = false;
        // Not a real mobile-eggbert button (plan.md EDITOR-107): opens
        // the in-game 3D world editor's browser for the CURRENTLY
        // selected gamer slot -- content-creation tooling, exempt from
        // the faithful-remake rule (see plan.md section 6).
        public bool EditorPressed = false;
        public bool ExitPressed = false;
        public bool FullscreenPressed = false;
        public bool HelpPressed = false;
        // Galaxy's Demo button (DemoReplay.hpp), released over it: plays the demos.
        public bool DemoPressed = false;
        // Galaxy's own (BD-0119): plays the selected player's galaxy (or builds it, if new).
        public bool GalaxyPressed = false;
        // Galaxy's own (2026-11-09): the demo positions from the menu (Export, Import, Original).
        public bool DemosPressed = false;
        // Galaxy's own (2026-11-10, the owner's network game): the games on the network.
        public bool MultiplayerPressed = false;
        // Galaxy's own (the owner, 2026-11-12): the flag of the language the game speaks, right of
        // Help; it opens the language picker (DrawLanguagePicker).
        public bool LanguagePressed = false;

        public InitInput() { }

        public InitInput(int gamerSelected = -1, bool playPressed = false, bool setupPressed = false, bool editorPressed = false, bool exitPressed = false, bool fullscreenPressed = false, bool helpPressed = false, bool demoPressed = false, bool galaxyPressed = false, bool demosPressed = false, bool multiplayerPressed = false, bool languagePressed = false)
        {
            GamerSelected = gamerSelected;
            PlayPressed = playPressed;
            SetupPressed = setupPressed;
            EditorPressed = editorPressed;
            ExitPressed = exitPressed;
            FullscreenPressed = fullscreenPressed;
            HelpPressed = helpPressed;
            DemoPressed = demoPressed;
            GalaxyPressed = galaxyPressed;
            DemosPressed = demosPressed;
            MultiplayerPressed = multiplayerPressed;
            LanguagePressed = languagePressed;
        }
    }

    // The language picker (the owner, 2026-11-12): the flags of the game's languages in a grid over
    // the menu or the Setup, each with the language's own name; a press chooses it. Opened by the
    // menu's flag and the Setup's Language button.
    public struct LanguagePickerInput
    {
        public int Chosen = -1;          // the index (kLanguages) of a flag released over
        public bool BackPressed = false; // Back, or a click off the panel

        public LanguagePickerInput() { }

        public LanguagePickerInput(int chosen = -1, bool backPressed = false)
        {
            Chosen = chosen;
            BackPressed = backPressed;
        }
    }

    public void ResetLanguagePicker() { pickerActive_ = -1; pickerMouseWasDown_ = true; }
    // What a gamer slot's button shows (Game1::DrawButtonGamerText()).
    public struct InitGamerInfo
    {
        public int Lives = 3;
        public int MainGates = 0;
        public int SecondaryGates = 0;
        // Galaxy's own (BD-0119): the gates opened in the gamer's galaxy, -1 when the gamer has
        // none (no main hub, no progress): shown on the Blupi line, right-aligned, by the
        // galaxy's name when it has one.
        public int GalaxyGates = -1;
        public string GalaxyName = "";
        // The player's nickname (SaveData::GetNickname), shown in place of "Player A"; empty: none.
        public string Nickname = "";

        public InitGamerInfo() { }

        public InitGamerInfo(int lives = 3, int mainGates = 0, int secondaryGates = 0, int galaxyGates = -1, string galaxyName = "", string nickname = "")
        {
            Lives = lives;
            MainGates = mainGates;
            SecondaryGates = secondaryGates;
            GalaxyGates = galaxyGates;
            GalaxyName = galaxyName;
            Nickname = nickname;
        }
    }

    // Alias, not a redeclaration (plan.md EDITOR-106): the real
    // definition moved to the shared QuadBatch so the editor UI can
    // reuse it too. Every existing FlushQuads()/AppendXxxLabel() call
    // site below is unaffected -- Quad is structurally/behaviorally
    // identical, just no longer privately owned by this class.
    // using Quad = QuadBatch::Quad;

    // Real Pause/Resume character animation (plan.md MENU-088/089):
    // shared by DrawPause()/DrawResume() since both use the identical
    // formula (confirmed via research). Returned rect/rotation/opacity
    // are in REFERENCE space (caller applies refToScreenX/Y + scale),
    // matching the convention DrawWinLost() already uses.
    private struct CharacterAnim
    {
        public float CenterX, CenterY, HalfW, HalfH, RotationDegrees, Opacity;
        public bool Visible;

        public CharacterAnim(float centerX = default, float centerY = default, float halfW = default, float halfH = default, float rotationDegrees = default, float opacity = default, bool visible = default)
        {
            CenterX = centerX;
            CenterY = centerY;
            HalfW = halfW;
            HalfH = halfH;
            RotationDegrees = rotationDegrees;
            Opacity = opacity;
            Visible = visible;
        }
    }

    // Real MainSetup/PlaySetup speedyblupi+gear decoration (plan.md
    // MENU-088/089): shared by entry (fadeOutPhase==None) and exit
    // (fadeOutPhase!=None, formula run with num/num2 both inverted)
    // per the real source (confirmed identical for both PlaySetup and
    // MainSetup, and for either real exit destination).
    private struct SetupFadeAnim
    {
        public float SpeedyLeft, SpeedyRight, SpeedyOpacity;
        public float GearOpacity, GearRotation1, GearRotation2;

        public SetupFadeAnim(float speedyLeft = default, float speedyRight = default, float speedyOpacity = default, float gearOpacity = default, float gearRotation1 = default, float gearRotation2 = default)
        {
            SpeedyLeft = speedyLeft;
            SpeedyRight = speedyRight;
            SpeedyOpacity = speedyOpacity;
            GearOpacity = gearOpacity;
            GearRotation1 = gearRotation1;
            GearRotation2 = gearRotation2;
        }
    }

    // The glyphs white (text.png's are black), for words in colour (DrawLabels); made on first use.
    private Sheet pad_ = null!, pauseBg_ = null!, blupiyoupie_ = null!, winBg_ = null!, lostBg_ = null!, setupBg_ = null!, text_ = null!,
        waitBg_ = null!, jauge_ = null!, initBg_ = null!, speedyblupi_ = null!, gear_ = null!, button_ = null!, helpPanel_ = null!;
    private Sheet? whiteText_, flags_;
    private bool loaded_ = false;

    // Edge-trigger press tracking: which logical button (if any) the
    // current mouse-down started inside, per the real "must have
    // pressed down inside, fires on release" model. Encoded as a
    // small int rather than a real ButtonGlyph-style enum since only
    // one of UpdatePlay/UpdatePause/UpdateSetup/UpdateWinLost ever
    // runs in a given frame (Play/Pause/PlaySetup/Win/Lost are
    // mutually exclusive phases) -- see ResetTouchState()'s comment
    // for why it still needs clearing on a keyboard-driven phase
    // change. Values defined locally in the .cpp
    // (kPlayControlDPad/Jump/Action/Pause, kPauseControlMenu/Back/
    // Setup/Restart/Continue, kSetupControlSounds/Jump/Zoom/Accel/
    // Reset/Return, kWinLostControlReturn) since only this class
    // needs them.
    private int activeControl_ = -1;
    private int demoSlotsControl_ = -1; // the demo positions' control held down (UpdateDemoSlots)
    private int panelControl_ = -1;     // the network screens' button (or 100 + key) held down
    private bool multiplayerShown_ = false, fullscreenShown_ = true;
    // The flags of the languages (Content/icons/flags.png, tools/make_flags.py), for the menu's
    // language button; without the file the button shows the language's code.
    // The language picker's press in progress (a flag's index, kPickerBack, kPickerOutside; -1 none).
    private int pickerActive_ = -1;
    private bool pickerMouseWasDown_ = true;
    private bool mouseWasDown_ = false;
    private CheatKeyboard cheatKeyboard_ = new();

    // UpdatePlayTouches(): the finger holding each control (-1: none).
    private int dpadTouchId_ = -1, actionTouchId_ = -1, pauseTouchId_ = -1, backUpTouchId_ = -1, crouchTouchId_ = -1;
    private int forwardTouchId_ = -1; // SetAccelerometerMode(): the Forward button's finger
    private bool accelMode_ = false;
    private bool accelSupported_ = false;

    // Live D-pad drag offset (reference-space pixels from the pad's
    // center), used only to position the thumb icon in DrawPlay --
    // the discrete {-1,0,+1} UpdatePlay() output is a separate,
    // thresholded read of the same drag.
    private float dpadDragOffsetX_ = 0.0f;
    private float dpadDragOffsetY_ = 0.0f;

    // Cheat gesture/menu press tracking -- deliberately SEPARATE from
    // activeControl_/mouseWasDown_ above: those are safely shared
    // across Play/Pause/Setup/Resume/WinLost because exactly one of
    // those phases is ever active at a time, but the cheat gesture
    // zones (and, once unlocked, the cheat menu overlay) are checked
    // DURING Play, simultaneously with the normal D-pad/Jump/Action/
    // Pause controls -- reusing the same tracker would corrupt
    // whichever one runs second in a given frame. cheatGestureIndex_
    // is how far through the real 10-tap sequence progress is so far.
    private int cheatActiveControl_ = -1;
    private bool cheatMouseWasDown_ = false;
    private int cheatGestureIndex_ = 0;

    // Typed-cheat-code buffer (plan.md BLUPI-111, see
    // UpdateTypedGhostCheat()'s own comment) -- real rolling
    // lowercase-letter buffer plus per-key down-edge tracking.
    private string typedCheatBuffer_ = "";
    private int chosenTypedCheat_ = -1; // ChooseTypedCheat()
    private bool cheatEntryLocked_ = false;
    private bool cheatEntryLockedForRun_ = false;
    private readonly bool[] letterKeyWasDown_ = new bool[26];
    private uint suppressedGameplayLetters_ = 0;
    private float typedIdleSeconds_ = 0;
    private bool typingCheat_ = false;
    private bool vehicleFireEnabled_=false, fireTouchHeld_=false;
    private List<TouchPoint> previousPlayTouches_ = new();
    private bool jumpRight_ = true; // SetJumpRight()

    private const float kRefW = 640.0f;
    private const float kRefH = 480.0f;

    // pad.png: 140px cells, 8 columns (sheet 1120x420) -- same
    // convention Hud.cpp's own kPadCellPx/kPadCols already documents
    // (Pixmap.cpp's real PixmapChannel::Pad case).
    private const float kPadCellPx = 140.0f;
    private const int kPadCols = 8;

    // Real icon indices confirmed against InputPad.cpp / Pixmap.cpp
    // (see this session's research notes): D-pad ring=0, thumb=1,
    // PlayJump=2, PlayPause=3, PlayAction=12; PauseBack=8,
    // PauseRestart=9, PauseContinue=10, PauseMenu=11, PauseSetup=19.
    private const int kIconDPadRing = 0;
    private const int kIconDPadThumb = 1;
    private const int kIconPlayJump = 2;
    private const int kIconPlayPause = 3;
    private const int kIconPlayAction = 12;
    private const int kIconPlayDown = 23; // Pixmap.cpp: PlayDown
    private const int kIconPauseBack = 8;
    private const int kIconPauseRestart = 9;
    private const int kIconPauseContinue = 10;
    private const int kIconPauseMenu = 11;
    private const int kIconPauseSetup = 19;

    // Real "pressed" visual is the same icon at reduced opacity, not
    // an icon swap -- 0.8 for menu-style (Pause row) buttons, 0.6 for
    // Play action buttons (this session's InputPad research notes).
    private const float kPausePressedAlpha = 0.8f;
    private const float kPlayPressedAlpha = 0.6f;

    // Real DrawInfo/Init panel opacity is 0.6 (same value as Hud.cpp's
    // own kPanelOpacity and the same real panel icon).
    private const float kInitPanelOpacity = 0.3f; // real DrawButtonsBackground() opacity

    // Play on-screen control layout (proportionally adapted into the
    // existing 640x480 reference space -- see InputPad.hpp's class
    // comment for why a literal drawBounds-relative port isn't
    // possible). D-pad hit-square half-extent 70 happens to equal the
    // real source's own 140px hit-radius/2 coincidentally (both are
    // "70" in their respective unit systems, not a derived value).
    // Rect/InRect (plan.md EDITOR-106): the shared QuadBatch hit-testing
    // primitive, also used by the editor UI.

    // Real InputPad::GetButtonRect() positions every button in SCREEN
    // pixels, from buttonSizeFactor1 = height / 5 and buttonSizeFactor2 =
    // height * 140 / 480: the Play controls and Setup against the screen's
    // edges, Pause/Resume/WinLostReturn from the 640x480 image's origin.
    // These were approximations in the centred 640x480 space until
    // 2026-10-25 (90-pixel Pause buttons from x 55, the Play controls 70-80
    // pixels inside the screen's corners on an 800-wide window); every rect
    // below is now the original's, in screen pixels, scaled with the
    // window's height like the rest of this class.
    private struct ScreenMetrics
    {
        public float W, H, S, F1, F2, OriginX;

        public ScreenMetrics(float w = default, float h = default, float s = default, float f1 = default, float f2 = default, float originX = default)
        {
            W = w;
            H = h;
            S = s;
            F1 = f1;
            F2 = f2;
            OriginX = originX;
        }
    }

    private static ScreenMetrics Metrics(int viewportW, int viewportH)
    {
        float w = (float)viewportW;
        float h = (float)viewportH;
        float s = h / kRefH;
        return new ScreenMetrics(w, h, s, h / 5.0f, h * 140.0f / 480.0f, (w - kRefW * s) * 0.5f);
    }

    // Play (the original's default "jump button on the right" layout): the
    // stick ring at (100, height-100), touch area GetPadBounds(center, 140),
    // ring and knob drawn GetPadBounds(center, 70); Jump and Action in the
    // bottom-right corner; Pause in the top-right one.
    private const float kDPadRadius = 140.0f;      // real padRadius: the touch area's half size
    private const float kDPadDrawRadius = 70.0f;   // real padRadius / 2: ring and knob
    private const float kDPadThreshold = 20.0f;    // pixels per axis for the discrete -1/0/+1 read

    // The Setup's "Jump button on the right" (GameData data[4], on by default): off, the stick
    // goes right and Jump and Action left (InputPad.cpp:232-240, 1718-1760: mirrored).
    private static Rect MirrorX(Rect r, ScreenMetrics m)
    {
        return new Rect(m.W - r.X1, r.Y0, m.W - r.X0, r.Y1);
    }

    private static Vector2 DPadCenter(ScreenMetrics m, bool jumpRight)
    {
        return new(jumpRight ? 100.0f * m.S : m.W - 100.0f * m.S, m.H - 100.0f * m.S);
    }

    private static Rect PlayJumpRect(ScreenMetrics m, bool jumpRight)
    {
        Rect right = new(m.W - m.F1 * 1.2f, m.H - m.F1 * 1.2f, m.W - m.F1 * 0.2f, m.H - m.F1 * 0.2f);
        return jumpRight ? right : MirrorX(right, m);
    }

    private static Rect PlayActionRect(ScreenMetrics m, bool jumpRight)
    {
        Rect right = new(m.W - m.F1 * 1.2f, m.H - m.F1 * 2.6f, m.W - m.F1 * 0.2f, m.H - m.F1 * 1.6f);
        return jumpRight ? right : MirrorX(right, m);
    }

    // The back-up button (Galaxy's, 2026-11-02): just over the stick's ring (owner: it was
    // too high), inside the stick's touch area, which it takes precedence over.
    private static Rect PlayBackUpRect(ScreenMetrics m, bool jumpRight)
    {
        var c = DPadCenter(m, jumpRight);
        float half = 28.0f * m.S;
        float cy = c.Y - (kDPadDrawRadius + 14.0f) * m.S - half;
        return new Rect(c.X - half, cy - half, c.X + half, cy + half);
    }

    // The crouch button (the original's PlayDown): in the original it takes the stick's corner
    // when the accelerometer hides the stick (InputPad.cpp:1754-1771); Galaxy keeps its stick,
    // so the button stands beside Jump, one button further in, the same size.
    private static Rect PlayCrouchRect(ScreenMetrics m, bool jumpRight)
    {
        Rect right = new(m.W - m.F1 * 2.4f, m.H - m.F1 * 1.2f, m.W - m.F1 * 1.4f, m.H - m.F1 * 0.2f);
        return jumpRight ? right : MirrorX(right, m);
    }

    // With the accelerometer (SetAccelerometerMode): Forward and Back in the stick's corner, as
    // Action and Jump stand in the other one (Back in the corner, Forward over it).
    private static Rect PlayForwardRect(ScreenMetrics m, bool jumpRight)
    { return PlayActionRect(m, !jumpRight); }
    private static Rect PlayBackRect(ScreenMetrics m, bool jumpRight)
    { return PlayJumpRect(m, !jumpRight); }

    private static Rect PlayFireRect(ScreenMetrics m, bool jumpRight)
    {
        Rect right = new(m.W-m.F1*2.4f,m.H-m.F1*2.6f,m.W-m.F1*1.4f,m.H-m.F1*1.6f);
        return jumpRight ? right : MirrorX(right,m);
    }

    private static Rect PlayPauseRect(ScreenMetrics m)
    {
        return new Rect(m.W - m.F1 * 0.7f, m.F1 * 0.2f, m.W - m.F1 * 0.2f, m.F1 * 0.7f);
    }

    // Pause: Menu, Back, Setup, Restart, Continue, one buttonSizeFactor2
    // wide each, from the image origin's x - 0.21 * buttonSizeFactor2.
    private static Rect PauseButtonRect(int index, ScreenMetrics m)
    {
        float x0 = m.OriginX + m.F2 * (-0.21f + (float)index);
        return new Rect(x0, m.F2 * 2.2f, x0 + m.F2, m.F2 * 3.2f);
    }

    // Resume: Menu and Continue, from x + 1.29 * buttonSizeFactor2.
    private static Rect ResumeButtonRect(int index, ScreenMetrics m)
    {
        float x0 = m.OriginX + m.F2 * (1.29f + (float)index);
        return new Rect(x0, m.F2 * 2.2f, x0 + m.F2, m.F2 * 3.2f);
    }

    private static Rect WinLostReturnRect(ScreenMetrics m)
    {
        return new Rect(m.OriginX + m.W - m.F1 * 2.2f, m.F1 * 0.2f, m.OriginX + m.W - m.F1 * 1.2f, m.F1 * 1.2f);
    }

    // Setup: Sounds/Jump/Zoom/Accel stacked in the left column, Reset at
    // x 450 on Sounds' row, Return in the bottom-right corner.
    private static Rect SetupColumnRect(float top, float bottom, ScreenMetrics m)
    {
        return new Rect(20.0f * m.S, m.H - 20.0f * m.S - m.F2 * top, 20.0f * m.S + m.F2 * 0.5f,
            m.H - 20.0f * m.S - m.F2 * bottom);
    }
    private static Rect SetupSoundsRect(ScreenMetrics m)
    { return SetupColumnRect(2.0f, 1.5f, m); }
    private static Rect SetupJumpRect(ScreenMetrics m)
    { return SetupColumnRect(1.5f, 1.0f, m); }
    private static Rect SetupZoomRect(ScreenMetrics m)
    { return SetupColumnRect(1.0f, 0.5f, m); }
    private static Rect SetupAccelRect(ScreenMetrics m)
    { return SetupColumnRect(0.5f, 0.0f, m); }
    // The original puts SetupReset right of SetupSounds (its row); since 2026-11-02 that row
    // holds the volume sliders (the owner's request), so Erase progress is a row lower.
    private static Rect SetupResetRect(ScreenMetrics m)
    {
        Rect row = SetupJumpRect(m);
        return new Rect(450.0f * m.S, row.Y0, 450.0f * m.S + m.F2 * 0.5f, row.Y1);
    }
    // "3D terrain" (a Galaxy setting, 2026-11-04: the reliefs or flat textures), under Erase
    // progress, at x 450 on the Zoom row.
    private static Rect SetupTerrainRect(ScreenMetrics m)
    {
        Rect row = SetupZoomRect(m);
        return new Rect(450.0f * m.S, row.Y0, 450.0f * m.S + m.F2 * 0.5f, row.Y1);
    }
    // "3D effects" (a Galaxy setting, 2026-11-09: fog, shadows, shaders, particles), under 3D terrain,
    // at x 450 on the Accelerometer row.
    private static Rect SetupEffectsRect(ScreenMetrics m)
    {
        Rect row = SetupAccelRect(m);
        return new Rect(450.0f * m.S, row.Y0, 450.0f * m.S + m.F2 * 0.5f, row.Y1);
    }
    // "Frame rate" (a Galaxy setting, 2026-11-09: 60, 120, 144, 240 frames a second): a row of the
    // left column of its own, over Sound effects, under the title. It stood in the Accelerometer row,
    // where the sensitivity slider took its place with the accelerometer on (a phone's, reported).
    private static Rect SetupFrameRateRect(ScreenMetrics m)
    { return SetupColumnRect(2.5f, 2.0f, m); }
    // "Textures" (a Galaxy setting, 2026-11-09, ../ray.md: auto, 1x, 2x; TextureScale.hpp), at x 450 on
    // the Frame rate row, over Erase progress; applies at the next start.
    private static Rect SetupTexturesRect(ScreenMetrics m)
    {
        Rect row = SetupFrameRateRect(m);
        return new Rect(450.0f * m.S, row.Y0, 450.0f * m.S + m.F2 * 0.5f, row.Y1);
    }
    // "Nickname" (a Galaxy addition, the owner, 2026-11-11): the selected player's nickname, in the
    // top-left corner as the menu's Fullscreen (the title's logo starts right of it), in the
    // main Setup with Erase progress.
    private static Rect SetupNicknameRect(ScreenMetrics m)
    {
        return new Rect(20.0f * m.S, 15.0f * m.S, 150.0f * m.S, 69.0f * m.S);
    }
    // "Language" (a Galaxy addition, the owner's Q-023, 2026-11-11; BD-0126): the language's own
    // name on the blank face, a press the next language; in the top-right corner, Nickname's
    // mirror, in every Setup (the pause's too).
    private static Rect SetupLanguageRect(ScreenMetrics m)
    {
        return new Rect(m.W - 150.0f * m.S, 15.0f * m.S, m.W - 20.0f * m.S, 69.0f * m.S);
    }
    // The volume sliders (a Galaxy addition, 2026-11-02): side by side in the Sounds row, right
    // of its label, the effects' (0) then the music's (1); each its label over a track drawn
    // as the original's Slider (Slider.cpp: jauge.png's empty cell, pad icon 1 for the knob).
    // which 2: the accelerometer's sensitivity, the original's accelSlider, in the Accelerometer
    // row right of its label where the effects' slider stands in the Sounds row.
    private static Rect SetupSliderRect(int which, ScreenMetrics m)
    {
        Rect row = which == 2 ? SetupAccelRect(m) : SetupSoundsRect(m);
        float left = 250.0f * m.S;
        float width = (m.W - 20.0f * m.S - left) * 0.5f;
        float x0 = left + width * (float)(which == 2 ? 0 : which);
        // The sensitivity slider ends short of the 3D effects toggle in its row.
        float x1 = which == 2 ? Std.Min(x0 + width, 440.0f * m.S) : x0 + width;
        return new Rect(x0 + 10.0f * m.S, row.Y0, x1 - 10.0f * m.S, row.Y1);
    }
    private static Rect SetupSliderTrackRect(int which, ScreenMetrics m)
    {
        Rect block = SetupSliderRect(which, m);
        float cy = block.Y0 + (block.Y1 - block.Y0) * 0.70f;
        float half = 13.0f * m.S;
        return new Rect(block.X0 + 16.0f * m.S, cy - half, block.X1 - 16.0f * m.S, cy + half);
    }
    private static float SetupSliderValueAt(int which, float x, ScreenMetrics m)
    {
        Rect track = SetupSliderTrackRect(which, m);
        float v = (x - track.X0) / (track.X1 - track.X0);
        return v < 0.0f ? 0.0f : v > 1.0f ? 1.0f : v;
    }
    private static Rect SetupReturnRect(ScreenMetrics m)
    {
        return new Rect(m.W - 20.0f * m.S - m.F2 * 0.8f, m.H - 20.0f * m.S - m.F2 * 0.8f, m.W - 20.0f * m.S,
            m.H - 20.0f * m.S);
    }

    // Real Pause background/character (pause.png, blupiyoupie.png):
    // pause.png is an exact 640x480 match for the reference space;
    // blupiyoupie.png (410x380) is centered at real position (418,190).
    private const float kCharacterCenterX = 418.0f, kCharacterCenterY = 190.0f;

    // Win/Lost screens (plan.md MENU-046..057), verified directly
    // against `Game1.cpp`'s real `Draw()` phase branches: both center
    // blupiyoupie.png at real (418,238) -- a DIFFERENT Y than Pause's
    // 190 above -- scaling its native 410x380 half-size (205,190) by
    // `num`. Win: `num = sin(phaseTime/ScaleTime(3))/2+1`, i.e.
    // `sin(t/0.15s)/2+1` at the real 20fps base rate this class's
    // phaseTimeSeconds parameter is expressed in -- a perpetual pulse
    // between 0.5x/1.5x native size, no rotation. Lost: `num =
    // min(phaseTime/ScaleTime(100),1)` = `min(t/5s,1)` -- grows from
    // nothing to native size once over 5s, with a decaying spin
    // (`rotation = (1-num)^2 * 360*6` degrees while num<1, converging
    // to 0 rotation exactly as it reaches full size).
    private const float kWinLostCharacterCenterY = 238.0f;
    private const float kWinPulsePeriodSeconds = 0.15f;
    private const float kLostGrowDurationSeconds = 5.0f;
    private const float kLostSpinMaxDegrees = 360.0f * 6.0f;

    // text.png: 32px glyph cells, 16 columns, glyph index == ASCII
    // code for the printable range (same convention Hud.cpp already
    // documents); the advances are the real proportional widths
    // (TextMetrics.hpp).
    private const float kGlyphCellPx = 32.0f;
    private const float kPauseLabelScale = 0.7f; // real DrawTextUnderButton() scale
    private const float kPauseLabelYOffset = 2.0f; // real "buttonRect.Bottom + 2"
    private const float kSetupLabelScale = 0.7f; // real DrawTextRightButton() scale
    private const float kSetupLabelXOffset = 10.0f; // real "buttonRect.Right + 10"
    private const float kSetupLabelYNudge = 8.0f; // real "(Top+Bottom)/2 - 8" single-line case

    // Real icon indices (Pixmap.cpp): Sounds/Jump/Zoom/Accel really
    // SWAP icon 13 (selected/on) vs 21 (not selected/off) -- a
    // DIFFERENT "state" convention from every other button in this
    // class (which only ever change opacity, never icon, when
    // pressed). Reset=20, Return=8 (same value as PauseBack's icon,
    // but a distinct named constant since it's a different real
    // button that happens to share an icon).
    private const int kIconSetupToggleOn = 13;
    private const int kIconSetupToggleOff = 21;
    private const int kIconSetupReset = 20;
    private const int kIconSetupReturn = 8;

    // Logical control indices, local to this file -- Play and Pause
    // reuse the same activeControl_ member but are never both live in
    // the same frame (see InputPad.hpp's ResetTouchState() comment).
    private const int kPlayControlDPad = 0;
    private const int kPlayControlJump = 1;
    private const int kPlayControlAction = 2;
    private const int kPlayControlPause = 3;
    private const int kPlayControlBackUp = 4;
    private const int kPlayControlCrouch = 5;
    private const int kPlayControlFire = 6;
    private const int kPlayControlForward = 7; // the accelerometer's Forward (its Back is kPlayControlBackUp)
    private const int kIconPlayArrow = 7;      // pad.png's arrow (it points right): turned up and down

    private const int kPauseControlMenu = 0;
    private const int kPauseControlBack = 1;
    private const int kPauseControlSetup = 2;
    private const int kPauseControlRestart = 3;
    private const int kPauseControlContinue = 4;
    private const int kPauseControlRecord = 5;
    private const int kPauseControlOriginal = 6;

    private const int kWinLostControlReturn = 0;

    private const int kSetupControlSounds = 0;
    private const int kSetupControlJump = 1;
    private const int kSetupControlZoom = 2;
    private const int kSetupControlAccel = 3;
    private const int kSetupControlReset = 4;
    private const int kSetupControlReturn = 5;
    private const int kSetupControlEffectsVolume = 6;
    private const int kSetupControlMusicVolume = 7;
    private const int kSetupControlAccelSensitivity = 8;
    private const int kSetupControlTerrain = 9;
    private const int kSetupControlEffects = 10;
    private const int kSetupControlFrameRate = 11;
    private const int kSetupControlTextures = 12;
    private const int kSetupControlNickname = 13;
    private const int kSetupControlLanguage = 14;
    private const int kSetupSliderKnobIcon = 1; // Slider::Draw's DrawIcon(Pad, 1, ...)

    private const int kResumeControlMenu = 0;
    private const int kResumeControlContinue = 1;

    // Cheat gesture zones (plan.md CHEAT-001..009): real is a 3-col x
    // 2-row grid of 6 INVISIBLE zones spanning the top-left ~2/3
    // width x ~57% height of the screen (`InputPad.cpp`'s own real
    // `GetButtonRect()` cases for `Cheat11..Cheat32`, real
    // `cheatButtonSizeFactor = drawBoundsHeight/3.5`). Zone naming:
    // first digit = column (1-3), second digit = row (1-2) --
    // matches the real `Cheat11/12/21/22/31/32` glyph names read as
    // (col,row). Ported here directly in reference-space fractions of
    // 640x480 (no drawBounds-relative formula needed, unlike every
    // other screen this session -- these zones are invisible, so
    // there's no real pixel size to match visually, only real
    // relative coverage).
    private const float kGestureAreaW = kRefW * 2.0f / 3.0f;
    private const float kGestureAreaH = kRefH * 0.57f;
    private const float kGestureCellW = kGestureAreaW / 3.0f;
    private const float kGestureCellH = kGestureAreaH / 2.0f;

    // Real 10-tap sequence (`Game1.hpp`'s own `cheatGesteLength=10`
    // constant and its real tap-order array -- an earlier plan.md
    // draft said 6 taps, which was wrong, confusing the tap-COUNT
    // with the 6 distinct ZONE names).
    private const int kCheatGestureLength = 10;
    private static readonly int[] kCheatGestureSequence = [12, 22, 32, 12, 11, 21, 22, 21, 31, 32];

    // Cheat menu overlay: real is a row of nine 80x80 ABSOLUTE-pixel
    // boxes at the literal top-left (`InputPad.cpp` special-cases
    // this range before its normal per-button switch -- a genuine
    // real inconsistency vs. every other button in the game, which
    // all use a drawBounds-relative formula). 9*80=720 exceeds even
    // this engine's 640-wide reference space, so (same situation as
    // the Pause row) this spans the full reference width in 9 equal
    // columns instead.
    private const int kCheatButtonCount = 9;
    private const float kCheatButtonW = kRefW / (float)kCheatButtonCount;
    private const float kCheatButtonH = kCheatButtonW; // real boxes are square
    private const float kCheatLabelYOffset = 2.0f; // same real "Bottom + 2" convention as the Pause row

    // Real single-letter labels (`Decor::GetCheatTinyText()`) --
    // cheats 6/8 really do share "T" (Trial/Treasure) in the real
    // source, not a transcription mistake here.
    private static readonly string[] kCheatLetters = ["D", "B", "S", "E", "R", "T", "C", "T", "G"];

    // Wait phase (plan.md MENU-001..005): real jauge.png progress
    // gauge, position (196,426), zoom 2.0, mode Yellow. Sheet is
    // 124x88 (4 rows of 22px: row 0 = empty-gauge background, rows
    // 1-3 = Red/Blue/Yellow fill -- confirmed directly against real
    // `Jauge::Draw()`). Real fill formula: `filledWidth =
    // level*114/100`, fill rect X spans [0, 6+filledWidth]. `level`
    // (0-100) comes from the real NON-LINEAR `waitTable` lookup curve
    // (`Game1.hpp`), picking the first entry whose threshold >= the
    // elapsed-time fraction -- NOT a linear ramp. Real minimum
    // duration is a fixed 5.0s wall-clock timer (`Game1.cpp`'s real
    // `waitProgress = ticks/50,000,000`, decoupled from actual asset
    // loading, which already finished synchronously one frame
    // earlier in this engine's own `LoadContent()`).
    private const float kJaugePosX = 196.0f, kJaugePosY = 426.0f;
    private const float kJaugeZoom = 2.0f;
    private const float kJaugeCellW = 124.0f, kJaugeCellH = 22.0f;
    private const int kJaugeModeYellow = 3;
    private const float kWaitDurationSeconds = 5.0f;
    private struct WaitTableEntry
    {
        public float Threshold;
        public int Level;

        public WaitTableEntry(float threshold = default, int level = default)
        {
            Threshold = threshold;
            Level = level;
        }
    }
    private static readonly WaitTableEntry[] kWaitTable = [
        new(0.10f, 7), new(0.20f, 20), new(0.25f, 22), new(0.45f, 50), new(0.60f, 53), new(0.65f, 58),
    new(0.68f, 60), new(0.80f, 70), new(0.84f, 75), new(0.90f, 84), new(0.94f, 91), new(1.00f, 100),
    ];

    // Init phase / gamer-select menu (plan.md MENU-006..020): real
    // speedyblupi.png title logo (640x160) -- Left/Right FIXED at
    // 80/720, only Top/Bottom animate during the real 1.0s entry
    // slide (`num=1-(1-t)^2`, confirmed via research this is
    // VERTICAL, not the horizontal "slides in from the right" an
    // earlier doc-comment in the real source itself incorrectly
    // claims). Real blupiyoupie.png entry: centered at real (468,280)
    // -- different from Pause's (418,190)/WinLost's (418,238) --
    // scaling 50%->100% (`num=0.5+t/2`) while fading in 0.25->1.0
    // opacity (`min(num^2,1)`), no rotation. Real exit-fade
    // animations are NOT ported (every phase transition in this
    // engine is instant, plan.md MENU-088/089).
    private const float kInitTitleLeft = 80.0f, kInitTitleRight = 720.0f;
    private const float kInitEntryDurationSeconds = 1.0f;
    private const float kInitCharacterCenterX = 468.0f, kInitCharacterCenterY = 280.0f;

    // Real Init layout (InputPad::GetButtonRect() and
    // Game1::DrawButtonsBackground()): unlike the 640x480 backgrounds,
    // the buttons stand against the SCREEN's edges -- the gamer column 20
    // pixels from its left, Play 20 from its right -- with
    // buttonSizeFactor2 = height * 140 / 480 (70-pixel gamer/Setup
    // buttons, a 140-pixel Play button), over two pad.png icon-15 panels
    // at 0.3 opacity. They were laid out in the centred 640x480 space
    // until 2026-10-25, 80 pixels right of the original on an 800-wide
    // window. The 3D world editor's button (not a mobile-eggbert button,
    // plan.md EDITOR-107) takes the slot the original gives
    // InitBuy/InitRanking, above Play, with the right panel at the
    // height the original uses when that slot is shown.
    private sealed class InitLayout
    {
        public Rect[] Gamer = new Rect[3];
        public Rect Setup, Play, Editor, Exit, Fullscreen, Help, Demo, Galaxy, Demos, Multiplayer, Language;
        public Rect LeftPanel, RightPanel;
        public float Scale;

    }

    private static InitLayout ComputeInitLayout(int viewportW, int viewportH)
    {
        float w = (float)viewportW;
        float h = (float)viewportH;
        float s = h / kRefH;
        float f2 = 140.0f * s;
        float left0 = 20.0f * s;
        float left1 = left0 + f2 * 0.5f;
        var column = (float top, float bottom) =>
        {
            return new Rect(left0, h - 20.0f * s - f2 * top, left1, h - 20.0f * s - f2 * bottom);
        };
        InitLayout l = new();
        l.Gamer[0] = column(2.1f, 1.6f);
        l.Gamer[1] = column(1.6f, 1.1f);
        l.Gamer[2] = column(1.1f, 0.6f);
        l.Setup = column(0.5f, 0.0f);
        l.Play = new Rect(w - 20.0f * s - f2, h - 40.0f * s - f2, w - 20.0f * s, h - 40.0f * s);
        l.Editor = new Rect(w - 20.0f * s - f2 * 0.75f, h - 20.0f * s - f2 * 2.1f,
            w - 20.0f * s - f2 * 0.25f, h - 20.0f * s - f2 * 1.6f);
        l.Help = new Rect(20.0f*s,82.0f*s,130.0f*s,136.0f*s);
        // The language's flag (the owner, 2026-11-12): right of Help, under Fullscreen's end.
        l.Language = new Rect(140.0f * s, 82.0f * s, 190.0f * s, 136.0f * s);
        l.Fullscreen = new Rect(20.0f * s, 15.0f * s, 190.0f * s, 69.0f * s);
        l.Exit = new Rect(w - 130.0f * s, 15.0f * s, w - 20.0f * s, 69.0f * s);
        // Galaxy's Demo button (Speedy Blupi's demos, DemoReplay.hpp): under Exit, as Help is
        // under Fullscreen on the other side.
        l.Demo = new Rect(w - 130.0f * s, 82.0f * s, w - 20.0f * s, 136.0f * s);
        // The player's own galaxy (BD-0119), left of Demo.
        l.Galaxy = new Rect(w - 250.0f * s, 82.0f * s, w - 140.0f * s, 136.0f * s);
        // The demo positions (Export, Import, Original) without a mission first (2026-11-09):
        // left of Exit, over Galaxy.
        l.Demos = new Rect(w - 250.0f * s, 15.0f * s, w - 140.0f * s, 69.0f * s);
        // The network game (2026-11-10): in the left panel, right of Setup's label (the free
        // corner; over the title's letters it hid them).
        l.Multiplayer = new Rect(165.0f * s, h - 20.0f * s - f2 * 0.5f, 255.0f * s, h - 20.0f * s);
        l.LeftPanel = new Rect(10.0f * s, h - 325.0f * s, 260.0f * s, h - 10.0f * s);
        l.RightPanel = new Rect(w - 170.0f * s, h - 325.0f * s, w - 10.0f * s, h - 10.0f * s);
        l.Scale = s;
        return l;
    }

    private const int kInitPanelIcon = 15; // pad.png, same convention as Hud's DrawInfo panel

    // The version left of Play and the build's date and time under it (Galaxy's own, the owner,
    // 2026-11-11): the gamer rows' body size, the version a little larger.
    private const float kInitVersionScale = 0.55f;
    private const float kInitBuildScale = 0.45f;
    private const float kInitVersionGap = 10.0f;     // reference pixels left of the right panel
    private const float kInitVersionLineGap = 20.0f; // the version's top above Play's middle

    // Real icon indices (`Pixmap.cpp`'s pad.png dispatch): GamerA=4/16
    // (unselected/selected), GamerB=5/17, GamerC=6/18, InitSetup=19
    // (same icon as PauseSetup), InitPlay=7. InitRanking/InitBuy are
    // NOT ported: real visibility gate (`getIsTrialModeProperty()`/
    // `getIsRankingModeProperty()`) resolves to "never shown by
    // default" in this port (hardcoded false / QA-cheat-only,
    // confirmed via research) -- same "unreachable in this port"
    // precedent already established for the Trial phase itself.
    private const int kIconInitGamerAOff = 4, kIconInitGamerASel = 16;
    private const int kIconInitGamerBOff = 5, kIconInitGamerBSel = 17;
    private const int kIconInitGamerCOff = 6, kIconInitGamerCSel = 18;
    private const int kIconInitSetup = 19;
    private const int kIconInitPlay = 7;
    // The editor's button (plan.md EDITOR-107): pad.png's blank button
    // face (icon 21) with the Eggbert editor's own tools icon (button.png
    // icon 55, the crossed wrench and screwdriver) on it, labelled
    // "3D World Editor". It was pad.png's X (icon 14) until 2026-10-25,
    // which read as "close" (owner).
    private const int kIconInitEditorFace = 21;
    private const int kButtonIconInitEditor = 55;
    private const float kButtonCellPx = 40.0f; // button.png: 40-pixel cells, 6 columns
    private const int kButtonCols = 6;
    private const float kInitEditorIconFraction = 0.6f;

    // Real per-slot text (`Game1::DrawButtonGamerText()`/
    // `MyResource`): "Player {letter}" (scale 0.7) + "Main gates :
    // {n}/12" + "Secondary gates : {n}/52" + "Blupi : {lives}" (scale
    // 0.45), offset from the button's own top-right corner. The gate
    // counts are the gamer's own (GameData::GetGamerInfo(): doors 0-179
    // secondary, 180-199 main; SaveData::GetGateCountsForGamer()).
    private const float kGamerTitleScale = 0.7f;
    private const float kGamerBodyScale = 0.45f;
    private const float kGamerTextXOffset = 5.0f;
    private const float kGamerTitleYOffset = 3.0f;
    private const float kGamerMDoorsYOffset = 25.0f;
    private const float kGamerSDoorsYOffset = 39.0f;
    private const float kGamerLivesYOffset = 53.0f;

    private const int kInitControlGamerA = 0;
    private const int kInitControlGamerB = 1;
    private const int kInitControlGamerC = 2;
    private const int kInitControlSetup = 3;
    private const int kInitControlPlay = 4;
    private const int kInitControlEditor = 5;
    private const int kInitControlExit = 6;
    private const int kInitControlFullscreen = 7;
    private const int kInitControlHelp = 8;
    private const int kInitControlDemo = 9;
    private const int kInitControlGalaxy = 10;
    private const int kInitControlDemos = 11;
    private const int kInitControlMultiplayer = 12;
    private const int kInitControlLanguage = 13;

    // Real fade-out transitions (plan.md MENU-088/089, 2026-07-13,
    // dedicated research pass into the real `fadeOutPhase` mechanic):
    // the generic real commit timer is `Config::ScaleTime(20)` = 1.0s
    // at this build's pinned 20fps -- matches this engine's own
    // kWaitDurationSeconds-style cross-file convention (owned here,
    // GalaxyEggbertGame.cpp's own copy drives the actual phase
    // commit). Pause/Resume's own entrance flourish is a SEPARATE,
    // shorter real 0.75s (`ScaleTime(15)`).
    private const float kFadeDurationSeconds = 1.0f;
    private const float kPauseEntryDurationSeconds = 0.75f;

    // Real MainSetup/PlaySetup gear.png decorations (native 226x226,
    // confirmed via research): two FIXED real rects, a genuine
    // intentional size asymmetry (gear2 is literally 2x native size),
    // not a mistake.
    private const float kGear1CenterX = 600.0f, kGear1CenterY = 261.0f, kGear1Half = 113.0f; // (487,148)-(713,374)
    private const float kGear2CenterX = 344.0f, kGear2CenterY = 494.0f, kGear2Half = 226.0f; // (118,268)-(570,720)

    // AppendQuadUv (plan.md EDITOR-106): moved to the shared QuadBatch.

    private Quad WithPadIcon(in Quad quad, int icon)
    {
        var uv = TextMetrics.AtlasCellUv(icon, kPadCols, kPadCellPx, kPadCellPx, pad_.Width, pad_.Height, pad_.Scale);
        return quad with { U0 = uv.U0, V0 = uv.V0, U1 = uv.U1, V1 = uv.V1 };
    }

    // Real Lost-screen spin: the sprite rotates about its own rect
    // CENTER (confirmed via mobile-eggbert's `Misc::RotateAdjust` --
    // it compensates SpriteBatch's real top-left rotation origin by
    // shifting the rect so the visual pivot lands on the center
    // instead). Builds one standalone quad directly rather than going
    // through the axis-aligned Quad/FlushQuads path above, since a
    // rotated quad's 4 corners aren't expressible as a single (x0,y0)-
    // (x1,y1) rect. Positive rotationDegrees is clockwise on screen
    // (standard XNA SpriteBatch convention in this Y-down space).
    // AppendRotatedQuadUv (plan.md EDITOR-106): moved to the shared QuadBatch.

    // Real Pixmap::DrawBackground(): before the centred 640x480 image the
    // original stretches the image's top-left 10x10 corner
    // (`GetSrcRectangle(bitmap, 10, 10, 10, 10, 0, 0)`) over the whole
    // viewport, so the bars beside a 4:3 image on a wider screen take the
    // image's own edge colour instead of showing what lies under it (the
    // paused 3D world, user report 2026-10-25). Every background drawn
    // here is 640x480, the reference space.
    private static Quad BackgroundBarsQuad(int viewportW, int viewportH)
    {
        Quad q = new();
        q.X0 = 0.0f;
        q.Y0 = 0.0f;
        q.X1 = (float)viewportW;
        q.Y1 = (float)viewportH;
        q.U0 = 0.0f;
        q.V0 = 0.0f;
        q.U1 = 10.0f / kRefW;
        q.V1 = 10.0f / kRefH;
        return q;
    }

    // Loads pad.png (button icons, own instance -- same one-instance-
    // per-draw-path convention Hud's own pad.png load follows) plus
    // Content/backgrounds/pause.png (real full-screen Pause
    // background, confirmed exactly 640x480 -- a direct pixel match
    // for the existing reference space), Content/backgrounds/
    // blupiyoupie.png (real Pause/Win/Lost character art, confirmed
    // 410x380), win.png/lost.png (real full-screen Win/Lost
    // backgrounds, confirmed exactly 640x480 too), and text.png (own
    // instance, for the real Pause button labels -- see DrawPause()).
    public void LoadContent(GraphicsDevice device)
    {

        string[] paths =
        [
            "Content/icons/pad.png", "Content/backgrounds/pause.png", "Content/backgrounds/blupiyoupie.png", "Content/backgrounds/win.png",
            "Content/backgrounds/lost.png", "Content/backgrounds/setup.png", "Content/icons/text.png", "Content/backgrounds/wait.png",
            "Content/icons/jauge.png", "Content/backgrounds/init.png", "Content/backgrounds/galaxyeggbert.png", "Content/backgrounds/gear.png",
            "Content/icons/button.png",
        ];
        foreach (string path in paths)
        {
            if (File.Exists(path)) continue;
            Console.WriteLine($"InputPad: {path} not found -- on-screen controls disabled.");
            return;
        }
        var sheets = Array.ConvertAll(paths, path => new Sheet(device, path));
        (pad_, pauseBg_, blupiyoupie_, winBg_, lostBg_, setupBg_, text_) = (sheets[0], sheets[1], sheets[2], sheets[3], sheets[4], sheets[5], sheets[6]);
        (waitBg_, jauge_, initBg_, speedyblupi_, gear_, button_) = (sheets[7], sheets[8], sheets[9], sheets[10], sheets[11], sheets[12]);
        if (File.Exists("Content/icons/flags.png")) flags_ = new Sheet(device, "Content/icons/flags.png");
        helpPanel_ = new Sheet(device);
        loaded_ = true;
    }

    public void ResetMissionInput()
    {
        cheatKeyboard_.Reset();
        ResetTouchState();
        dpadTouchId_ = actionTouchId_ = pauseTouchId_ = backUpTouchId_ = crouchTouchId_ = forwardTouchId_ = -1;
        cheatActiveControl_ = -1;
        cheatMouseWasDown_ = false;
        cheatGestureIndex_ = 0;
        typedCheatBuffer_ = "";
        chosenTypedCheat_ = -1;
        suppressedGameplayLetters_ = 0;
        typedIdleSeconds_ = 0;
        typingCheat_ = false;
        Array.Clear(letterKeyWasDown_);
    }

    // Clears in-flight touch/click tracking. Called from
    // GalaxyEggbertGame::SetPhase() alongside its own debounce
    // resets (matching the real Game1::SetPhase()'s own "clears input
    // debounce state on every transition" behavior) so a drag or
    // button-press in progress at the moment of a KEYBOARD-driven
    // phase change (e.g. Escape while mid-drag) can't leak a stale
    // latched control index into the next phase's own Update* call --
    // Play and Pause reuse the same activeControl_ encoding for
    // different logical buttons, so a stale value could otherwise
    // misfire the wrong one.
    public void ResetTouchState()
    {
        activeControl_ = -1;
        previousPlayTouches_.Clear();
        fireTouchHeld_=false;
        dpadTouchId_=actionTouchId_=pauseTouchId_=backUpTouchId_=crouchTouchId_=forwardTouchId_=-1;
        mouseWasDown_ = false;
        dpadDragOffsetX_ = 0.0f;
        dpadDragOffsetY_ = 0.0f;
    }

    // The scale (at most @p scale) at which @p text, drawn as AppendCenteredLabel draws it, fits the
    // blank face @p face with a little margin: a translation can be wider than the English.
    // Appends one horizontally-centered line of text.png glyph quads
    // (real `Text::DrawTextCenter` semantics: centered at centerX,
    // top edge at topY, unscaled Y -- see DrawPause()'s real button-
    // label use). A member (not a free function) since text.png's
    // real pixel dimensions are only known once loaded.
    private static float FaceLabelScale(string text, Rect face, float scale)
    {
        float room = face.X1 - face.X0 - 8.0f * scale;
        float width = TextMetrics.Width(text) * kPauseLabelScale * scale;
        return width > room && width > 0.0f ? scale * room / width : scale;
    }

    private void AppendCenteredLabel(List<Quad> quads, string text, float centerX, float topY, float viewportScale)
    {
        if (text.Length == 0)
        {
            return;
        }
        float textSheetW = text_.Width;
        float textSheetH = text_.Height;
        int textTextureScale = text_.Scale;
        float glyphScale = kPauseLabelScale * viewportScale;
        float cellPx = kGlyphCellPx * glyphScale;
        float penX = centerX - TextMetrics.Width(text) * glyphScale * 0.5f;
        for (int at = 0; at < text.Length;)
        {
            int rank = TextMetrics.NextGlyph(text, ref at);
            Quad q = new();
            q.X0 = penX;
            q.Y0 = topY;
            q.X1 = penX + cellPx;
            q.Y1 = topY + cellPx;
            var uv = TextMetrics.GlyphUv(rank, textSheetW, textSheetH, textTextureScale);
            q.U0 = uv.U0;
            q.V0 = uv.V0;
            q.U1 = uv.U1;
            q.V1 = uv.V1;
            quads.Add(q);
            penX += TextMetrics.GlyphAdvance(rank) * glyphScale;
        }
    }

    // Real `Text::DrawTextRightButton()` semantics: LEFT-aligned
    // starting at leftX, vertically centered around centerY (see
    // DrawSetup()'s real button-label use -- a different alignment
    // from AppendCenteredLabel()'s Pause-row use above).
    private void AppendLeftAlignedLabel(List<Quad> quads, string text, float leftX, float centerY, float viewportScale)
    {
        if (text.Length == 0)
        {
            return;
        }
        float textSheetW = text_.Width;
        float textSheetH = text_.Height;
        int textTextureScale = text_.Scale;
        float glyphScale = kSetupLabelScale * viewportScale;
        float cellPx = kGlyphCellPx * glyphScale;
        float topY = centerY - kSetupLabelYNudge * viewportScale;
        float penX = leftX;
        for (int at = 0; at < text.Length;)
        {
            int rank = TextMetrics.NextGlyph(text, ref at);
            Quad q = new();
            q.X0 = penX;
            q.Y0 = topY;
            q.X1 = penX + cellPx;
            q.Y1 = topY + cellPx;
            var uv = TextMetrics.GlyphUv(rank, textSheetW, textSheetH, textTextureScale);
            q.U0 = uv.U0;
            q.V0 = uv.V0;
            q.U1 = uv.U1;
            q.V1 = uv.V1;
            quads.Add(q);
            penX += TextMetrics.GlyphAdvance(rank) * glyphScale;
        }
    }

    public static CheatListRect ActiveCheatsRect(List<string> names, int viewportH, float top = 0.0f)
    {
        const float kScale = 0.55f, kLine = 18.0f, kPad = 3.0f, kAt = 5.0f;
        float s = (float)viewportH / kRefH;
        float maxWidth = 0.0f;
        foreach (var name in names)
        {
            maxWidth = Std.Max(maxWidth, TextMetrics.Width(name) * kScale);
        }
        return new CheatListRect((kAt - kPad) * s, (top + kAt - kPad) * s, (kAt + maxWidth + kPad) * s,
            (top + kAt + kLine * (float)names.Count + kPad) * s);
    }

    // The active persistent cheats in the top-left corner during Play, as Mobile Eggbert's port
    // lists them (InputPad.cpp:1290-1316: pad icon 15 under them at 0.6 opacity, padding 3; each
    // name DrawTextLeft at scale 0.55, a line every 18 px from (5, 5)); nothing when empty.
    // @p top moves the list down by that many reference pixels (Galaxy's own notices, drawn under
    // the training hint's banner while it shows; the cheats keep the original's place).
    public void DrawActiveCheats(GraphicsDevice device, int viewportW, int viewportH, List<string> names, float top = 0.0f)
    {
        if (!loaded_ || names.Count == 0)
        {
            return;
        }
        const float kScale = 0.55f, kLine = 18.0f, kAt = 5.0f;
        float s = (float)viewportH / kRefH;
        CheatListRect r = ActiveCheatsRect(names, viewportH, top);
        List<Quad> panel = [];
        {
            Quad q = new(r.X0, r.Y0, r.X1, r.Y1, 0.0f, 0.0f, 0.0f, 0.0f);
            q = WithPadIcon(q, kInitPanelIcon);
            panel.Add(q);
        }
        List<Quad> labels = [];
        float y = top + kAt;
        foreach (var name in names)
        {
            AppendGamerLabel(labels, name, kAt * s, y * s, kScale, s);
            y += kLine;
        }
        device.BlendState = BlendState.NonPremultiplied;
        pad_.Flush(device, panel, viewportW, viewportH, 0.6f);
        text_.Flush(device, labels, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    public void DrawLabels(GraphicsDevice device, int viewportW, int viewportH, List<ScreenLabel> labels)
    {
        if (!loaded_ || labels.Count == 0 || viewportH <= 0)
        {
            return;
        }
        if (whiteText_ == null)
        {
            whiteText_ = new Sheet(device, text_);
        }
        float s = (float)viewportH / kRefH;
        device.BlendState = BlendState.NonPremultiplied;
        foreach (var label in labels)
        {
            float kScale = label.Scale;
            float width = (float)(TextMetrics.Width(label.Text)) * kScale * s;
            float height = kGlyphCellPx * kScale * s;
            List<Quad> glyphs = [];
            AppendGamerLabel(glyphs, label.Text, label.X - width * 0.5f, label.Y - height * 0.5f, kScale, s);
            whiteText_.Effect.DiffuseColor = label.Colour;
            whiteText_.Flush(device, glyphs, viewportW, viewportH, 1.0f);
        }
        device.BlendState = BlendState.Opaque;
    }

    // Plain rectangles in one colour (screen pixels, blended at @p alpha): the "perf" cheat's graph.
    public void DrawRects(GraphicsDevice device, int viewportW, int viewportH, List<Rect> rects, Vector3 colour, float alpha)
    {
        if (!loaded_ || rects.Count == 0 || viewportW <= 0 || viewportH <= 0) return;
        List<Quad> quads = [];

        foreach (var r in rects) quads.Add(new(r.X0, r.Y0, r.X1, r.Y1, 0.0f, 0.0f, 1.0f, 1.0f));
        var diffuse = helpPanel_.Effect.DiffuseColor;
        helpPanel_.Effect.DiffuseColor = colour;
        device.BlendState = BlendState.NonPremultiplied;
        helpPanel_.Flush(device, quads, viewportW, viewportH, alpha);
        device.BlendState = BlendState.Opaque;
        helpPanel_.Effect.DiffuseColor = diffuse;
    }

    // MODERN debug diagnostics, top-right; touch layouts leave Pause accessible above it.
    public void DrawDebug(GraphicsDevice device, int viewportW, int viewportH, List<string> lines, bool touchControls)
    {
        if (!loaded_ || !kCheatsEnabled || lines.Count == 0 || viewportW <= 0 || viewportH <= 0) return;
        float s = Std.Min((float)viewportW / kRefW, (float)viewportH / kRefH);
        float font = .5f, lineHeight = 16.0f, padding = 5.0f;
        float width = 316.0f; // fixed anchor, independent of changing digits/modes
        // Centre the touch panel between the side controls, clear of Action as well as Pause.
        float right = touchControls ? viewportW * .5f + width * s * .5f : viewportW - padding * s;
        float left = right - width * s;
        float top = touchControls ? 78.0f * (float)viewportH / kRefH : 5.0f * s;
        List<Quad> panel = [new(left - padding * s, top - 3 * s, right + 3 * s,
                top + (lines.Count * lineHeight + 3) * s, 0, 0, 1, 1)];
        List<Quad> text = [];
        var numeric = (string value, float x, float y) => {
            for (int i=0;i<value.Length;++i)
                AppendGamerLabel(text,char.ToString(value[i]),x+(float)i*9.5f*s,y,font,s);
        };
        for (int i=0;i<lines.Count;++i)
        {
            float y=top+(float)i*lineHeight*s;
            var colon=lines[i].IndexOf(':');
            if (colon==-1) { AppendGamerLabel(text,lines[i],left,y,font,s); continue; }
            var label=lines[i].Substring(0,colon);
            var value=lines[i].Substring(colon+2);
            AppendGamerLabel(text,label=="vel" ? "vel b/s:" : label+":",left,y,font,s);
            if (label=="pos" || label=="cell" || label=="vel")
            {
                var parts = new TextScanner(value);
                for (int column=0;column<3;++column)
                {
                    parts.Word(out string token);
                    numeric(token,left+(70.0f+80.0f*column)*s,y);
                }
                continue;
            }
            string secondLabel="",secondValue="";
            if (label=="time")
            {
                var ticks=value.IndexOf(" (");
                if (ticks!=-1)
                {
                    secondLabel="ticks:";
                    secondValue=value.Substring(ticks+2,value.IndexOf(" ticks",ticks)-ticks-2);
                    value=value[..ticks];
                }
            }
            else if (value.IndexOf("  ") is var next && next!=-1)
            {
                var nextColon=value.IndexOf(':',next+2);
                if (nextColon!=-1)
                {
                    secondLabel=value.Substring(next+2,nextColon-next-1);
                    secondValue=value.Substring(nextColon+2);
                    value=value[..next];
                }
            }
            if (label=="mode" || label=="gamepad") AppendGamerLabel(text,value,left+70.0f*s,y,font,s);
            else numeric(value,left+70.0f*s,y);
            if ((secondLabel.Length != 0))
            {
                AppendGamerLabel(text,secondLabel,left+160.0f*s,y,font,s);
                if (label=="gamepad") AppendGamerLabel(text,secondValue,left+218.0f*s,y,font,s);
                else numeric(secondValue,left+218.0f*s,y);
            }
        }
        device.BlendState = BlendState.NonPremultiplied;
        helpPanel_.Flush(device, panel, viewportW, viewportH, .72f);
        var diffuse = text_.Effect.DiffuseColor;
        text_.Effect.DiffuseColor = new(0.0f, 0.0f, 0.0f);
        text_.Flush(device, text, viewportW, viewportH, 1.0f);
        text_.Effect.DiffuseColor = diffuse;
        device.BlendState = BlendState.Opaque;
    }

    // Galaxy's F1 overlay: black text over a translucent white panel.
    public void DrawControlsHelp(GraphicsDevice device, int viewportW, int viewportH, bool cheats = false, int page = 0, bool large = false)
    {
        if (!loaded_ || viewportW <= 0 || viewportH <= 0) return;
        float s = Std.Min((float)viewportW / kRefW, (float)viewportH / kRefH);
        float ox = ((float)viewportW - kRefW * s) * 0.5f;
        float oy = ((float)viewportH - kRefH * s) * 0.5f;
        List<Quad> panel = [new(ox + 10 * s, oy + 10 * s, ox + 630 * s, oy + 470 * s,
                0, 0, 1, 1)];
        List<Quad> text = [];
        // A line narrower than @p room (reference pixels) when one is given: a translation longer
        // than the English is drawn smaller rather than over the other column.
        var line = (string label, float x, float y, float size = 0.48f, float room = 0.0f) => {
            float width = TextMetrics.Width(label);
            if (room > 0.0f && width * size > room) size = room / width;
            AppendGamerLabel(text, label, ox + x * s, oy + y * s, size, s);
        };
        const float kLeftRoom = 300.0f;  // 28 .. 328, the right column starting at 335
        const float kRightRoom = 285.0f; // 335 .. 620, the panel's right edge at 630
        if (cheats)
        {
            // The cheat list stays English (the owner's Q-023: a tester's tool, as the debug panel).
            int pages = CheatHelpPageCount(large);
            page = Std.Clamp(page, 0, pages - 1);
            var indices = CheatHelpEntries(page, large, out int group);
            line(group == 0 ? "Speedy Blupi / Mobile Eggbert" : "Galaxy Eggbert", 28, 22, 0.75f, 500);
            line("Type a word during play (no Enter needed), or click / tap it here.", 28, 54, 0.45f, 600.0f);
            var words = TypedCheatWords();
            // Split by origin (and, with large text, into pages of one column), clear of the navigation.
            var layout = LayoutCheatHelp((int)indices.Count, large);
            int perColumn = layout.PerColumn;
            const float kWideRoom = 590.0f; // one column: 28 .. 618
            for (int i = 0; i < (int)indices.Count; ++i)
            {
                var entry = words[indices[i]];
                float x = i < perColumn ? 28.0f : 335.0f;
                float y = layout.RowTop(i);
                float room = large ? kWideRoom : i < perColumn ? kLeftRoom : kRightRoom;
                line(entry.Word, x, y, layout.WordSize(), room);
                line(entry.Description, x, y + layout.DescriptionOffset(), layout.DescriptionSize(), room);
            }
            string counter = Std.ToString(page + 1) + "/" + Std.ToString(pages);
            line("[<]", 210, 416, 0.65f);
            line(counter, 320.0f - TextMetrics.Width(counter) * 0.65f * 0.5f, 416, 0.65f);
            line("[>]", 380, 416, 0.65f);
        }
        else
        {
            line(Tr("Galaxy Eggbert - Controls"), 28, 22, 0.85f, 500.0f);
            line(Tr("KEYBOARD"), 28, 62, 0.65f, kLeftRoom);
            string[] keyboard = [
                TrMark("W / Up: walk forward"),
                TrMark("A D / Left Right: turn"),
                TrMark("S / Down: turn around, then walk"),
                TrMark("Left Ctrl: jump / helicopter up"),
                TrMark("Space: action / enter / leave"),
                TrMark("F: vehicle glue; Ctrl: tank glue"),
                TrMark("X / Right Ctrl: back up"),
                TrMark("Left Shift: crouch / dive"),
                TrMark("Crouch + S / Down: pull crate"),
                TrMark("Right Shift: look / helicopter up"),
                TrMark("Esc: pause / continue"),
                TrMark("Enter: Play / Continue"),
                TrMark("F1: show / hide this help"),
                TrMark("F3: first / third person"),
                TrMark("F11: full screen"),
                TrMark("F5 / F4 / F6: speed 1x / 1.5x / 2x"),
                TrMark("Tab: slow / normal speed"),
                TrMark("F12: cheat menu"),
                TrMark("F7 / F8: faster (quick cheat)")];
            float y = 90;
            foreach (string label in keyboard)
            {
                if (!kCheatsEnabled && (label.StartsWith("F12") || label.StartsWith("F7"))) continue;
                line(Tr(label), 28, y, 0.48f, kLeftRoom); y += 17;
            }
            line(Tr("GAMEPAD"), 335, 62, 0.65f, kRightRoom);
            string[] gamepad = [
                TrMark("Left stick / D-pad: walk, turn"),
                TrMark("Down: turn around, then walk"),
                TrMark("A: jump / helicopter up"),
                TrMark("A: Play / Continue in menus"),
                TrMark("B / X: action / enter / leave"),
                TrMark("RT: vehicle glue shot / drop"),
                TrMark("RB: back up"),
                TrMark("LB: crouch / dive"),
                TrMark("LB + Down: pull crate"),
                TrMark("Y: look up"),
                TrMark("Start / Back: pause / continue"),
                TrMark("LT (1 s): cheat keyboard")];
            y = 90;
            foreach (string label in gamepad)
            {
                if (!kCheatsEnabled && label.StartsWith("LT")) continue;
                line(Tr(label),335,y,0.48f,kRightRoom); y += 17;
            }
            line(Tr("MOUSE"), 335, 285 + (kCheatsEnabled ? 17 : 0), 0.65f, kRightRoom);
            line(Tr("Left click: menu buttons"), 335, 313 + (kCheatsEnabled ? 17 : 0), 0.48f, kRightRoom);
            line(Tr("Hold left + drag: look around"), 335, 330 + (kCheatsEnabled ? 17 : 0), 0.48f, kRightRoom);
            line(Tr("Walking returns the camera"), 335, 347 + (kCheatsEnabled ? 17 : 0), 0.48f, kRightRoom);
            line(Tr("Touch Fire: tank / helicopter glue"), 335, 366 + (kCheatsEnabled ? 17 : 0), 0.48f, kRightRoom);
            line(Tr("Touch controls: touch screens only"), 335, 383 + (kCheatsEnabled ? 17 : 0), 0.48f, kRightRoom);
            line(kCheatsEnabled ? Tr("Type help: cheats explained") : Tr("Cheats disabled"), 335, 405 + (kCheatsEnabled ? 17 : 0), 0.48f, kRightRoom);
        }
        line(Tr("[Close]"), 550, 25, .55f, 75.0f);
        line(Tr("Game paused - F1 or Esc to close"), 28, 439, 0.6f, 590.0f);
        device.BlendState = BlendState.NonPremultiplied;
        helpPanel_.Flush(device, panel, viewportW, viewportH, 0.87f);
        var diffuse = text_.Effect.DiffuseColor;
        text_.Effect.DiffuseColor = new(0.0f, 0.0f, 0.0f);
        text_.Flush(device, text, viewportW, viewportH, 1.0f);
        text_.Effect.DiffuseColor = diffuse;
        device.BlendState = BlendState.Opaque;
    }

    // Real `Game1::DrawButtonGamerText()` semantics (Init's per-slot
    // 4-line text block): LEFT-aligned starting at leftX, EXPLICIT
    // topY (not vertically centered/nudged like AppendLeftAlignedLabel
    // above, since each line has its own real fixed Top+N offset) and
    // an explicit label scale (0.7 title / 0.45 body -- this is the
    // first real use of the 0.45x scale in this engine, plan.md
    // MENU-086).
    private void AppendGamerLabel(List<Quad> quads, string text, float leftX, float topY, float labelScale, float viewportScale)
    {
        if (text.Length == 0)
        {
            return;
        }
        float textSheetW = text_.Width;
        float textSheetH = text_.Height;
        int textTextureScale = text_.Scale;
        float glyphScale = labelScale * viewportScale;
        float cellPx = kGlyphCellPx * glyphScale;
        float penX = leftX;
        for (int at = 0; at < text.Length;)
        {
            int rank = TextMetrics.NextGlyph(text, ref at);
            Quad q = new();
            q.X0 = penX;
            q.Y0 = topY;
            q.X1 = penX + cellPx;
            q.Y1 = topY + cellPx;
            var uv = TextMetrics.GlyphUv(rank, textSheetW, textSheetH, textTextureScale);
            q.U0 = uv.U0;
            q.V0 = uv.V0;
            q.U1 = uv.U1;
            q.V1 = uv.V1;
            quads.Add(q);
            penX += TextMetrics.GlyphAdvance(rank) * glyphScale;
        }
    }

    private CharacterAnim ComputePauseResumeCharacterAnim(float phaseTimeSeconds, GamePhase fadeOutPhase)
    {

        CharacterAnim anim = new();
        anim.CenterX = kCharacterCenterX;
        anim.CenterY = kCharacterCenterY;
        anim.Opacity = 1.0f;

        float charW = blupiyoupie_.Width;
        float charH = blupiyoupie_.Height;

        if (fadeOutPhase == GamePhase.None)
        {
            // Real entrance flourish (NOT part of the generic commit
            // fade): grow from a point + decelerating 360 degree spin
            // over a real 0.75s.
            float t = Std.Min(phaseTimeSeconds / kPauseEntryDurationSeconds, 1.0f);
            anim.HalfW = (charW * 0.5f) * t;
            anim.HalfH = (charH * 0.5f) * t;
            anim.RotationDegrees = (1.0f - t) * (1.0f - t) * 360.0f;
        }
        else if (fadeOutPhase == GamePhase.Play)
        {
            // Real exit-to-Play: blow up to 11x native size while
            // linearly fading out, no rotation (same idiom as Init->Play).
            float t = Std.Min(phaseTimeSeconds / kFadeDurationSeconds, 1.0f);
            float num = 1.0f + t * 10.0f;
            anim.HalfW = (charW * 0.5f) * num;
            anim.HalfH = (charH * 0.5f) * num;
            anim.RotationDegrees = 0.0f;
            anim.Opacity = 1.0f - t;
        }
        else if (fadeOutPhase == GamePhase.PlaySetup)
        {
            // Real exit-to-PlaySetup (Pause only): fixed native size/
            // opacity, slides horizontally off to the right, quadratic
            // ease-in, no rotation.
            float t = Std.Min(phaseTimeSeconds / kFadeDurationSeconds, 1.0f);
            float num = t * t;
            anim.CenterX = kCharacterCenterX + 800.0f * num;
            anim.HalfW = charW * 0.5f;
            anim.HalfH = charH * 0.5f;
            anim.RotationDegrees = 0.0f;
        }
        else
        {
            // Real exit-to-Init (or any other destination): the entrance
            // formula run in reverse -- shrinks to nothing while spinning
            // UP into a full 360, over the first 0.75s of the real 1.0s
            // commit window (leaving a real ~0.25s "dead"/invisible
            // window before the phase actually commits -- reproduced
            // faithfully, not "fixed").
            float shrinkT = Std.Min(phaseTimeSeconds / kPauseEntryDurationSeconds, 1.0f);
            float numShrink = 1.0f - shrinkT;
            anim.HalfW = (charW * 0.5f) * numShrink;
            anim.HalfH = (charH * 0.5f) * numShrink;
            anim.RotationDegrees = shrinkT * shrinkT * 360.0f;
        }

        anim.Visible = anim.HalfW > 0.0f && anim.HalfH > 0.0f;
        return anim;
    }

    private SetupFadeAnim ComputeSetupFadeAnim(float phaseTimeSeconds, bool exiting)
    {
        float t = Std.Min(phaseTimeSeconds / kFadeDurationSeconds, 1.0f);
        float enteringNum = 1.0f - (1.0f - t) * (1.0f - t);

        float num = default;
        float num2 = default;
        if (!exiting)
        {
            num = enteringNum;
            // Real: once past the first 1.0s (i.e. genuinely idle/
            // settled, not merely mid-entry), the gears keep slowly
            // rotating forever (400 frames = 20s per unit) rather than
            // freezing -- confirmed via research.
            num2 = phaseTimeSeconds < kFadeDurationSeconds
                ? enteringNum
                : 1.0f + (phaseTimeSeconds - kFadeDurationSeconds) / 20.0f;
        }
        else
        {
            // Real exit: both num and num2 inverted -- an exit fade never
            // outlasts the bounded 1.0s commit window, so num2's own
            // "settled" branch above never applies here.
            num = 1.0f - enteringNum;
            num2 = 1.0f - enteringNum;
        }

        SetupFadeAnim anim = new();
        anim.SpeedyLeft = 720.0f - 640.0f * num;
        anim.SpeedyRight = 1360.0f - 640.0f * num;
        anim.SpeedyOpacity = num * num;
        anim.GearOpacity = 0.5f - num * 0.4f;
        anim.GearRotation1 = -num2 * 250.0f;
        anim.GearRotation2 = num2 * 125.0f;
        return anim;
    }

    // Hit-tests the Play-phase on-screen controls against the current
    // mouse state. Returns whether the mouse press (if any) landed on
    // one of these controls this frame -- the caller should skip its
    // own unrelated mouse handling (e.g. camera drag-look) whenever
    // this is true, matching the real source's own single-owner touch
    // model (a touch point drives exactly one control at a time).
    public bool UpdatePlay(MouseState mouse, int viewportW, int viewportH, ref PlayInput outInput)
    {
        outInput = new PlayInput();
        if (cheatKeyboard_.Visible()) { ResetTouchState(); return true; }

        // Hit-testing is pure layout math -- deliberately NOT gated on
        // loaded_ (unlike DrawPlay()/DrawPause() below), so controls still
        // respond even if pad.png somehow failed to load, and so this
        // logic is testable headless without a GraphicsDevice (see
        // tools/VerifyGEInputPad.cpp).

        ScreenMetrics m = Metrics(viewportW, viewportH);
        float mouseX = (float)mouse.X;
        float mouseY = (float)mouse.Y;
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;

        var padCenter = DPadCenter(m, jumpRight_);
        float padHalf = kDPadRadius * m.S;
        bool overDPad = !accelMode_ && InRect(mouseX, mouseY, new Rect(padCenter.X - padHalf, padCenter.Y - padHalf,
            padCenter.X + padHalf, padCenter.Y + padHalf));
        bool overJump = InRect(mouseX, mouseY, PlayJumpRect(m, jumpRight_));
        bool overAction = InRect(mouseX, mouseY, PlayActionRect(m, jumpRight_));
        bool overPause = InRect(mouseX, mouseY, PlayPauseRect(m));
        bool overBackUp = InRect(mouseX, mouseY, accelMode_ ? PlayBackRect(m, jumpRight_) : PlayBackUpRect(m, jumpRight_));
        bool overForward = accelMode_ && InRect(mouseX, mouseY, PlayForwardRect(m, jumpRight_));
        bool overCrouch = InRect(mouseX, mouseY, PlayCrouchRect(m, jumpRight_));
        bool overFire = vehicleFireEnabled_ && InRect(mouseX,mouseY,PlayFireRect(m,jumpRight_));

        if (mouseDown && !mouseWasDown_)
        {
            if (overFire) activeControl_ = kPlayControlFire;
            else if (overBackUp) activeControl_ = kPlayControlBackUp;
            else if (overForward) activeControl_ = kPlayControlForward;
            else if (overCrouch) activeControl_ = kPlayControlCrouch;
            else if (overDPad) activeControl_ = kPlayControlDPad;
            else if (overJump) activeControl_ = kPlayControlJump;
            else if (overAction) activeControl_ = kPlayControlAction;
            else if (overPause) activeControl_ = kPlayControlPause;
            else activeControl_ = -1;
        }

        // Real level-triggered Jump: fires every frame the pointer is
        // currently inside its rect while the mouse is down, independent
        // of where the press started (see InputPad.hpp's class comment).
        outInput.JumpHeld = mouseDown && overJump;
        outInput.FireHeld = mouseDown && overFire;
        outInput.BackUpHeld = mouseDown && activeControl_ == kPlayControlBackUp;
        outInput.CrouchHeld = mouseDown && activeControl_ == kPlayControlCrouch;
        if (mouseDown && activeControl_ == kPlayControlForward) outInput.MoveInput = 1.0f;

        // Real discrete D-pad: only active while the drag that STARTED on
        // the pad continues, using the CURRENT drag point each frame (not
        // a fixed initial grab offset).
        if (mouseDown && activeControl_ == kPlayControlDPad)
        {
            float dx = mouseX - padCenter.X;
            float dy = mouseY - padCenter.Y;
            float threshold = kDPadThreshold * m.S;
            outInput.TurnInput = dx > threshold ? 1.0f : (dx < -threshold ? -1.0f : 0.0f);
            // Screen Y increases downward; dragging the thumb UP (negative
            // dy) should read as "forward" (+1), matching a physical D-pad.
            outInput.MoveInput = dy < -threshold ? 1.0f : (dy > threshold ? -1.0f : 0.0f);
            // Real knob: drawn at the touch point (padTouchPos), which stays
            // within the touch area. Stored in reference pixels.
            dpadDragOffsetX_ = Std.Clamp(dx, -padHalf, padHalf) / m.S;
            dpadDragOffsetY_ = Std.Clamp(dy, -padHalf, padHalf) / m.S;
        }
        else
        {
            dpadDragOffsetX_ = 0.0f;
            dpadDragOffsetY_ = 0.0f;
        }

        if (!mouseDown && mouseWasDown_)
        {
            // Real edge/release-triggered Action and Pause: single-fire on
            // release, regardless of current pointer position, as long as
            // the press started on that control.
            if (activeControl_ == kPlayControlAction) outInput.ActionPressed = true;
            else if (activeControl_ == kPlayControlPause) outInput.PausePressed = true;
            activeControl_ = -1;
        }

        mouseWasDown_ = mouseDown;
        return activeControl_ != -1;
    }

    public bool PlayTouchClaimed(TouchPoint t, int w, int h)
    {
        var m = Metrics(w,h);
        return t.Id == dpadTouchId_ || t.Id == actionTouchId_ || t.Id == pauseTouchId_ ||
            t.Id == backUpTouchId_ || t.Id == crouchTouchId_ || t.Id == forwardTouchId_ ||
            InRect(t.X,t.Y,PlayJumpRect(m,jumpRight_)) ||
            (vehicleFireEnabled_ && InRect(t.X,t.Y,PlayFireRect(m,jumpRight_)));
    }

    public void DrawCheatKeyboard(GraphicsDevice device, int w, int h)
    {
        if (!loaded_ || !cheatKeyboard_.Visible()) return;
        List<Quad> normal = [], pressed = [], labels = [];
        float s = (float)h / kRefH;
        var keys = cheatKeyboard_.KeysOnScreen();
        for (int i = 0; i < keys.Count; ++i)
        {
            var key = keys[i];
            var r = key.Rect;
            Quad q = new(r.X0,r.Y0,r.X1,r.Y1,0,0,0,0);
            q = WithPadIcon(q, 21);
            (cheatKeyboard_.Focused() == (int)i ? pressed : normal).Add(q);

            int code = (int)key.Code;
            string face = key.Code == Keys.None ? Tr("Cancel")
                : key.Code == Keys.Tab ? "Tab"
                : code >= (int)Keys.A && code <= (int)Keys.Z
                ? char.ToString((char)('A' + code - (int)Keys.A)) : "F" + Std.ToString(code - (int)Keys.F1 + 1);
            // Shrunk to the key's width when a translation of Cancel is long.
            float size = Std.Min(Std.Min(0.8f, (r.Y1 - r.Y0) / (40.0f * s)), (r.X1 - r.X0) * 0.85f / (Std.Max(1.0f, TextMetrics.Width(face)) * s));
            AppendGamerLabel(labels,face,(r.X0+r.X1)*0.5f - TextMetrics.Width(face)*size*s*0.5f,
                (r.Y0+r.Y1)*0.5f - 16.0f*size*s,size,s);
        }
        device.BlendState = BlendState.NonPremultiplied;
        // Cover notices and training hints as well as the world: their letters must not show
        // through the original pad icons' translucent centres.
        List<Quad> panel = [new(0,0,(float)w,keys[^1].Rect.Y1 + Std.Max(2.0f,Std.Min(w,h)/120.0f),0,0,1,1)];
        helpPanel_.Flush(device, panel,w,h,1.0f);
        int at = cheatKeyboard_.Focused();
        if (at >= 0 && at < (int)keys.Count)
        {
            var r = keys[at].Rect;
            List<Quad> border = [new(r.X0-2,r.Y0-2,r.X1+2,r.Y1+2,0,0,1,1)];
            var colour = helpPanel_.Effect.DiffuseColor;
            helpPanel_.Effect.DiffuseColor = new(1.0f,0.48f,0.0f);
            helpPanel_.Flush(device, border,w,h,1.0f);
            helpPanel_.Effect.DiffuseColor = colour;
        }
        pad_.Flush(device, normal,w,h,1.0f);
        pad_.Flush(device, pressed,w,h,1.0f);
        text_.Flush(device, labels,w,h,1.0f);
        device.BlendState = BlendState.Opaque;
    }

    // The Play controls from several fingers at once (owner 2026-11-02: touch devices; the mouse
    // path above drives one control at a time, so a stick and Jump could not be held together):
    // a finger that touches down on the stick steers it while it stays down, wherever it moves;
    // Jump is held by any finger on it; Action and Pause fire when the finger that pressed
    // them lifts; the back-up button (above the stick, Galaxy's: the original has no backing
    // up) is held by the finger that pressed it. Returns whether any finger is on a control.
    public bool UpdatePlayTouches(List<TouchPoint> contacts, int viewportW, int viewportH, ref PlayInput outInput)
    {
        if (cheatKeyboard_.Visible()) { outInput = new(); ResetTouchState(); return true; }
        // A finger not seen before has touched down; one no longer reported has lifted where it was last.
        var touches = contacts.ConvertAll(t => !t.Released && !previousPlayTouches_.Exists(p => p.Id == t.Id) ? t with { Pressed = true } : t);
        touches.AddRange(previousPlayTouches_.FindAll(t => !contacts.Exists(now => now.Id == t.Id))
            .ConvertAll(t => t with { Pressed = false, Released = true }));
        previousPlayTouches_ = contacts.FindAll(t => !t.Released);
        outInput = new PlayInput();
        ScreenMetrics m = Metrics(viewportW, viewportH);
        var padCenter = DPadCenter(m, jumpRight_);
        float padHalf = kDPadRadius * m.S;
        Rect padRect = new(padCenter.X - padHalf, padCenter.Y - padHalf, padCenter.X + padHalf, padCenter.Y + padHalf);
        Rect jumpRect = PlayJumpRect(m, jumpRight_);
        Rect actionRect = PlayActionRect(m, jumpRight_);
        Rect pauseRect = PlayPauseRect(m);
        Rect backRect = accelMode_ ? PlayBackRect(m, jumpRight_) : PlayBackUpRect(m, jumpRight_);
        Rect forwardRect = PlayForwardRect(m, jumpRight_);
        Rect crouchRect = PlayCrouchRect(m, jumpRight_);
        bool onControl = false;
        bool dpadSeen = false;
        foreach (var t in touches)
        {
            if (t.Pressed)
            {
                if (InRect(t.X, t.Y, backRect) && backUpTouchId_ < 0) backUpTouchId_ = t.Id;
                else if (accelMode_ && InRect(t.X, t.Y, forwardRect) && forwardTouchId_ < 0) forwardTouchId_ = t.Id;
                else if (InRect(t.X, t.Y, crouchRect) && crouchTouchId_ < 0) crouchTouchId_ = t.Id;
                else if (!accelMode_ && InRect(t.X, t.Y, padRect) && dpadTouchId_ < 0) dpadTouchId_ = t.Id;
                else if (InRect(t.X, t.Y, actionRect)) actionTouchId_ = t.Id;
                else if (InRect(t.X, t.Y, pauseRect)) pauseTouchId_ = t.Id;
            }
            bool down = !t.Released;
            if (down && InRect(t.X, t.Y, jumpRect))
            {
                outInput.JumpHeld = true;
                onControl = true;
            }
            if (vehicleFireEnabled_ && down && InRect(t.X,t.Y,PlayFireRect(m,jumpRight_)))
            { outInput.FireHeld=true;onControl=true; }
            if (t.Id == dpadTouchId_)
            {
                dpadSeen = true;
                onControl = true;
                if (down)
                {
                    float dx = t.X - padCenter.X;
                    float dy = t.Y - padCenter.Y;
                    float threshold = kDPadThreshold * m.S;
                    outInput.TurnInput = dx > threshold ? 1.0f : (dx < -threshold ? -1.0f : 0.0f);
                    outInput.MoveInput = dy < -threshold ? 1.0f : (dy > threshold ? -1.0f : 0.0f);
                    dpadDragOffsetX_ = Std.Clamp(dx, -padHalf, padHalf) / m.S;
                    dpadDragOffsetY_ = Std.Clamp(dy, -padHalf, padHalf) / m.S;
                }
                else
                {
                    dpadTouchId_ = -1;
                }
            }
            if (t.Id == backUpTouchId_)
            {
                onControl = true;
                if (down) outInput.BackUpHeld = true;
                else backUpTouchId_ = -1;
            }
            if (t.Id == crouchTouchId_)
            {
                onControl = true;
                if (down) outInput.CrouchHeld = true;
                else crouchTouchId_ = -1;
            }
            if (t.Id == forwardTouchId_)
            {
                onControl = true;
                if (down) outInput.MoveInput = 1.0f;
                else forwardTouchId_ = -1;
            }
            if (t.Id == actionTouchId_)
            {
                onControl = true;
                if (t.Released)
                {
                    outInput.ActionPressed = true;
                    actionTouchId_ = -1;
                }
            }
            if (t.Id == pauseTouchId_)
            {
                onControl = true;
                if (t.Released)
                {
                    outInput.PausePressed = true;
                    pauseTouchId_ = -1;
                }
            }
        }
        if (!dpadSeen)
        {
            // Its finger is gone (no release reported): let go of the stick.
            dpadTouchId_ = -1;
            dpadDragOffsetX_ = 0.0f;
            dpadDragOffsetY_ = 0.0f;
        }
        var present = (int id) => {
            return touches.Exists(t => t.Id == id);
        };
        if (backUpTouchId_ >= 0 && !present(backUpTouchId_)) backUpTouchId_ = -1;
        if (crouchTouchId_ >= 0 && !present(crouchTouchId_)) crouchTouchId_ = -1;
        if (forwardTouchId_ >= 0 && (!accelMode_ || !present(forwardTouchId_))) forwardTouchId_ = -1;
        if (actionTouchId_ >= 0 && !present(actionTouchId_)) actionTouchId_ = -1;
        if (pauseTouchId_ >= 0 && !present(pauseTouchId_)) pauseTouchId_ = -1;
        fireTouchHeld_=outInput.FireHeld;
        return onControl;
    }

    public void DrawPlay(GraphicsDevice device, int viewportW, int viewportH)
    {
        if (!loaded_)
        {
            return;
        }

        ScreenMetrics m = Metrics(viewportW, viewportH);

        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;

        List<Quad> normalQuads = [];
        List<Quad> pressedQuads = [];

        var appendIconQuad = (List<Quad> bucket, float x0, float y0, float x1, float y1, int icon) =>
        {
            Quad q = new();
            q.X0 = x0;
            q.Y0 = y0;
            q.X1 = x1;
            q.Y1 = y1;
            q = WithPadIcon(q, icon);
            bucket.Add(q);
        };

        // D-pad: ring always centered; thumb offset by the live drag (zero
        // when not actively dragging, snapping back to center).
        var padCenter = DPadCenter(m, jumpRight_);
        float drawHalf = kDPadDrawRadius * m.S;
        if (!accelMode_)
        {
            appendIconQuad(normalQuads, padCenter.X - drawHalf, padCenter.Y - drawHalf, padCenter.X + drawHalf,
                padCenter.Y + drawHalf, kIconDPadRing);
            float thumbCx = padCenter.X + dpadDragOffsetX_ * m.S;
            float thumbCy = padCenter.Y + dpadDragOffsetY_ * m.S;
            appendIconQuad(activeControl_ == kPlayControlDPad ? pressedQuads : normalQuads,
                thumbCx - drawHalf, thumbCy - drawHalf, thumbCx + drawHalf, thumbCy + drawHalf,
                kIconDPadThumb);
        }
        else
        {
            // Forward (the arrow turned up) and Back (turned down) in the stick's corner.
            var appendArrow = (bool pressed, Rect r, float rotation) =>
            {
                appendIconQuad(pressed ? pressedQuads : normalQuads, r.X0, r.Y0, r.X1, r.Y1, kIconPlayArrow);
                var list = pressed ? pressedQuads : normalQuads;
                list[^1] = list[^1] with { Rotation = rotation };
            };
            appendArrow(activeControl_ == kPlayControlForward || forwardTouchId_ >= 0, PlayForwardRect(m, jumpRight_), -90.0f);
            appendArrow(activeControl_ == kPlayControlBackUp || backUpTouchId_ >= 0, PlayBackRect(m, jumpRight_), 90.0f);
        }

        var appendRect = (List<Quad> bucket, Rect r, int icon) =>
        {
            appendIconQuad(bucket, r.X0, r.Y0, r.X1, r.Y1, icon);
        };
        appendRect(activeControl_ == kPlayControlJump ? pressedQuads : normalQuads, PlayJumpRect(m, jumpRight_), kIconPlayJump);
        appendRect(activeControl_ == kPlayControlAction ? pressedQuads : normalQuads, PlayActionRect(m, jumpRight_),
            kIconPlayAction);
        appendRect(activeControl_ == kPlayControlPause ? pressedQuads : normalQuads, PlayPauseRect(m),
            kIconPlayPause);
        // The back-up button (Galaxy's, 2026-11-02), the Setup's return arrow over the stick; with the
        // accelerometer the Back button is it.
        if (!accelMode_)
            appendRect(activeControl_ == kPlayControlBackUp || backUpTouchId_ >= 0 ? pressedQuads : normalQuads,
            PlayBackUpRect(m, jumpRight_), kIconSetupReturn);
        appendRect(activeControl_ == kPlayControlCrouch || crouchTouchId_ >= 0 ? pressedQuads : normalQuads,
            PlayCrouchRect(m, jumpRight_), kIconPlayDown);

        if (vehicleFireEnabled_)
            appendRect(activeControl_==kPlayControlFire || fireTouchHeld_ ? pressedQuads : normalQuads,
            PlayFireRect(m,jumpRight_),kIconPlayAction);
        // NonPremultiplied, not AlphaBlend: Texture2D(path) loads PNGs with
        // straight alpha, while AlphaBlend expects the premultiplied colours
        // CNA's (and XNA's) content pipeline produces, which Mobile Eggbert
        // draws. With AlphaBlend every translucent pixel came out too bright:
        // the menu's dark blue button panel showed whitish (user report,
        // 2026-10-25).
        device.BlendState = BlendState.NonPremultiplied;
        pad_.Flush(device, normalQuads, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressedQuads, viewportW, viewportH, kPlayPressedAlpha);
        if (vehicleFireEnabled_)
        {
            var r=PlayFireRect(m,jumpRight_);
            List<Quad> labels = [];
            float font=.55f;
            string fire=Tr("Fire");
            AppendGamerLabel(labels,fire,(r.X0+r.X1)*.5f-TextMetrics.Width(fire)*font*m.S*.5f,
                (r.Y0+r.Y1)*.5f-12*font*m.S,font,m.S);
            text_.Flush(device, labels,viewportW,viewportH,1);
        }
        device.BlendState = BlendState.Opaque;
    }

    public static Rect PauseRecordRect(int viewportW, int viewportH)
    {
        float w = (float)viewportW;
        float s = (float)viewportH / kRefH;
        return new Rect(w - 130.0f * s, 15.0f * s, w - 20.0f * s, 69.0f * s);
    }

    public static Rect PauseOriginalRect(int viewportW, int viewportH)
    {
        float w = (float)viewportW;
        float s = (float)viewportH / kRefH;
        return new Rect(w - 250.0f * s, 15.0f * s, w - 140.0f * s, 69.0f * s);
    }

    public static Rect DemoSlotRect(int index, int viewportW, int viewportH)
    {
        // Two rows of five, centred: the number on a blank button, two lines under it.
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        int col = index % 5;
        int row = index / 5;
        float x0 = cx + ((float)col * 124.0f - 302.0f) * s;
        float y0 = (row == 0 ? 78.0f : 232.0f) * s;
        return new Rect(x0, y0, x0 + 108.0f * s, y0 + 64.0f * s);
    }

    public static Rect DemoRestoreRect(int index, int viewportW, int viewportH)
    {
        Rect slot = DemoSlotRect(index, viewportW, viewportH);
        float s = (float)viewportH / kRefH;
        return new Rect(slot.X0, slot.Y1 + 46.0f * s, slot.X1, slot.Y1 + 76.0f * s);
    }

    // The bottom row (2026-11-10, four buttons): Export, Import, Name, Cancel.
    public static Rect DemoCancelRect(int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        return new Rect(cx + 170.0f * s, 412.0f * s, cx + 300.0f * s, 466.0f * s);
    }

    public static Rect DemoExportRect(int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        return new Rect(cx - 300.0f * s, 412.0f * s, cx - 170.0f * s, 466.0f * s);
    }

    public static Rect DemoNameRect(int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        return new Rect(cx + 20.0f * s, 412.0f * s, cx + 150.0f * s, 466.0f * s);
    }

    // Where the keyboard is while a demo is named (over the positions).
    public static Rect DemoKeyboardRect(int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        return new Rect(cx - 300.0f * s, 118.0f * s, cx + 300.0f * s, 372.0f * s);
    }

    public static Rect DemoListRowRect(int index, int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        float y0 = (72.0f + (float)index * 38.0f) * s;
        return new Rect(cx - 300.0f * s, y0, cx + 300.0f * s, y0 + 32.0f * s);
    }

    public static Rect DemoListDeleteRect(int index, int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        Rect row = DemoListRowRect(index, viewportW, viewportH);
        return new Rect(row.X1 - 34.0f * s, row.Y0 + 3.0f * s, row.X1 - 8.0f * s, row.Y1 - 3.0f * s);
    }

    public static Rect DemoListPrevRect(int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        return new Rect(cx - 300.0f * s, 342.0f * s, cx - 230.0f * s, 374.0f * s);
    }

    public static Rect DemoListNextRect(int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        return new Rect(cx + 230.0f * s, 342.0f * s, cx + 300.0f * s, 374.0f * s);
    }

    public static Rect DemoImportRect(int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        return new Rect(cx - 150.0f * s, 412.0f * s, cx - 20.0f * s, 466.0f * s);
    }

    // @p listRows >= 0: the list's page of that many files is shown instead of the positions
    // (@p paged: with its arrows).
    // @p keyboard: a name being typed (only its keys answer; a click elsewhere is outsideClick).
    public DemoSlotsInput UpdateDemoSlots(MouseState mouse, int viewportW, int viewportH, List<DemoSlotInfo> slots, int listRows = -1, bool paged = false, ScreenKeyboard? keyboard = null)
    {

        DemoSlotsInput result = new();
        float x = (float)mouse.X;
        float y = (float)mouse.Y;
        bool down = mouse.LeftButton == ButtonState.Pressed;
        // Controls: 0-9 the slots, 10-19 their Original buttons, 20 Cancel, 21 Export, 22 Import,
        // 23 Name, 30-36 the list's rows, 40-46 their bins (the list replaces the slots), 50/51 its
        // arrows; while naming only the keyboard's keys, 100 and up.
        if (keyboard != null)
        {
            int key = keyboard.KeyAt(x, y);
            if (down && !mouseWasDown_) demoSlotsControl_ = key >= 0 ? 100 + key : -1;
            if (!down && mouseWasDown_)
            {
                if (demoSlotsControl_ >= 100 && demoSlotsControl_ == 100 + key) result.KeyboardKey = key;
                else if (demoSlotsControl_ < 0 && !keyboard.Holds(x, y)) result.OutsideClick = true;
                demoSlotsControl_ = -1;
            }
            mouseWasDown_ = down;
            return result;
        }
        var over = () => {
            for (int i = 0; i < listRows && i < kDemoListRows; ++i)
                if (InRect(x, y, DemoListDeleteRect(i, viewportW, viewportH))) return 40 + i;
            for (int i = 0; i < listRows && i < kDemoListRows; ++i)
                if (InRect(x, y, DemoListRowRect(i, viewportW, viewportH))) return 30 + i;
            if (paged && InRect(x, y, DemoListPrevRect(viewportW, viewportH))) return 50;
            if (paged && InRect(x, y, DemoListNextRect(viewportW, viewportH))) return 51;
            for (int i = 0; listRows < 0 && i < (int)slots.Count && i < 10; ++i)
            {
                if (InRect(x, y, DemoSlotRect(i, viewportW, viewportH))) return i;
                if (slots[(int)i].Recorded && InRect(x, y, DemoRestoreRect(i, viewportW, viewportH)))
                    return 10 + i;
            }
            if (InRect(x, y, DemoCancelRect(viewportW, viewportH))) return 20;
            if (InRect(x, y, DemoExportRect(viewportW, viewportH))) return 21;
            if (InRect(x, y, DemoNameRect(viewportW, viewportH))) return 23;
            return InRect(x, y, DemoImportRect(viewportW, viewportH)) ? 22 : -1;
        };
        if (down && !mouseWasDown_) demoSlotsControl_ = over();
        if (!down && mouseWasDown_)
        {
            if (demoSlotsControl_ >= 0 && demoSlotsControl_ == over())
            {
                if (demoSlotsControl_ < 10) result.RecordSlot = demoSlotsControl_ + 1;
                else if (demoSlotsControl_ < 20) result.RestoreSlot = demoSlotsControl_ - 9;
                else if (demoSlotsControl_ == 20) result.CancelPressed = true;
                else if (demoSlotsControl_ == 21) result.ExportPressed = true;
                else if (demoSlotsControl_ == 22) result.ImportPressed = true;
                else if (demoSlotsControl_ == 23) result.NamePressed = true;
                else if (demoSlotsControl_ < 40) result.ImportRow = demoSlotsControl_ - 29;
                else if (demoSlotsControl_ < 50) result.DeleteRow = demoSlotsControl_ - 39;
                else if (demoSlotsControl_ == 50) result.PrevPage = true;
                else result.NextPage = true;
            }
            demoSlotsControl_ = -1;
        }
        mouseWasDown_ = down;
        return result;
    }

    // @p activeMode: 0 recording, 1 Export on, 2 Import on, 3 Name on (its button drawn held).
    // @p listRows: the page of Import's file list, drawn in place of the positions (nullptr: the
    // positions); @p armedRow its row whose bin was clicked once (-1 none); @p pageLabel "p / n"
    // with the arrows (empty: one page).
    public void DrawDemoSlots(GraphicsDevice device, int viewportW, int viewportH, List<DemoSlotInfo> slots, string message, string title = "Record a demo: choose its position", int activeMode = 0, List<string>? listRows = null, int armedRow = -1, string pageLabel = "", DemoSlotsExtras? given = null)
    {
        var extras = given ?? new DemoSlotsExtras();
        if (!loaded_)
        {
            return;
        }
        float s = (float)viewportH / kRefH;
        float w = (float)viewportW;
        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> panels = [], normal = [], pressed = [], labels = [], faint = [];
        var icon = (List<Quad> bucket, Rect r, int index) => {
            Quad q = new(r.X0, r.Y0, r.X1, r.Y1, 0.0f, 0.0f, 0.0f, 0.0f);
            q = WithPadIcon(q, index);
            bucket.Add(q);
        };
        var centred = (List<Quad> bucket, string text, float cx, float top, float size) => {
            AppendGamerLabel(bucket, text, cx - TextMetrics.Width(text) * size * s * 0.5f, top, size, s);
        };
        icon(panels, new Rect(w * 0.5f - 320.0f * s, 20.0f * s, w * 0.5f + 320.0f * s, 472.0f * s), kInitPanelIcon);
        centred(labels, title, w * 0.5f, 34.0f * s, Std.Min(0.7f, 600.0f / Std.Max(1.0f, TextMetrics.Width(title))));
        // A text the width of @p room at most (cut, "..." at its end).
        var fit = (string text, float size, float room) => {
            if (TextMetrics.Width(text) * size * s <= room) return text;
            while ((text.Length != 0) && TextMetrics.Width(text + "...") * size * s > room) text = TextMetrics.PopBack(text);
            return text + "...";
        };
        if (extras.Keyboard != null)
        {
            // Naming a recording: the name over the keyboard, in place of the positions.
            Rect field = new(w * 0.5f - 300.0f * s, 74.0f * s, w * 0.5f + 300.0f * s, 110.0f * s);
            icon(normal, field, kInitPanelIcon);
            AppendGamerLabel(labels, fit(TrFormat("Name: {0}", extras.Draft + "_"), 0.55f, field.X1 - field.X0 - 20.0f * s),
                field.X0 + 10.0f * s, field.Y0 + 7.0f * s, 0.55f, s);
            for (int i = 0; i < extras.Keyboard.Keys.Count; ++i)
            {
                var key = extras.Keyboard.Keys[i];
                bool lit = demoSlotsControl_ == 100 + (int)i ||
                    (key.Kind == ScreenKeyboard.Kind.Shift && extras.Keyboard.Shifted);
                icon(lit ? pressed : normal, key.Rect, 21);
                string face = extras.Keyboard.Label(key);
                float size = face.Length == 1 ? 0.6f : 0.42f;
                centred(labels, face, (key.Rect.X0 + key.Rect.X1) * 0.5f,
                    (key.Rect.Y0 + key.Rect.Y1) * 0.5f - 16.0f * size * s, size);
            }
        }
        List<Quad> rows = []; // a calm ground under each row (the panel's own picture)
        for (int i = 0; listRows != null && i < (int)listRows.Count && i < kDemoListRows; ++i)
        {
            Rect r = DemoListRowRect(i, viewportW, viewportH);
            icon(demoSlotsControl_ == 30 + i ? pressed : rows, r, demoSlotsControl_ == 30 + i ? 21 : kInitPanelIcon);
            icon(demoSlotsControl_ == 40 + i ? pressed : normal, DemoListDeleteRect(i, viewportW, viewportH),
                armedRow == i ? 13 : 20); // the tick, the bin
            string row = armedRow == i ? Tr("Delete it? Click its bin again.") : (listRows)[(int)i];
            while ((row.Length != 0) && TextMetrics.Width(row) * 0.45f * s > r.X1 - r.X0 - 52.0f * s) row = TextMetrics.PopBack(row);
            AppendGamerLabel(labels, row, r.X0 + 10.0f * s, r.Y0 + 6.0f * s, 0.45f, s);
        }
        if (listRows != null && (pageLabel.Length != 0))
        {
            Rect prev = DemoListPrevRect(viewportW, viewportH), next = DemoListNextRect(viewportW, viewportH);
            icon(demoSlotsControl_ == 50 ? pressed : normal, prev, 21);
            icon(demoSlotsControl_ == 51 ? pressed : normal, next, 21);
            centred(labels, "<", (prev.X0 + prev.X1) * 0.5f, prev.Y0 + 6.0f * s, 0.6f);
            centred(labels, ">", (next.X0 + next.X1) * 0.5f, next.Y0 + 6.0f * s, 0.6f);
            centred(labels, pageLabel, w * 0.5f, prev.Y0 + 8.0f * s, 0.5f);
        }
        for (int i = 0; listRows == null && extras.Keyboard == null && i < (int)slots.Count && i < 10; ++i)
        {
            var slot = slots[(int)i];
            Rect r = DemoSlotRect(i, viewportW, viewportH);
            icon(demoSlotsControl_ == i ? pressed : normal, r, 21);
            float cx = (r.X0 + r.X1) * 0.5f;
            centred(labels, Std.ToString(i + 1), cx, r.Y0 + 14.0f * s, 0.9f);
            float room = r.X1 - r.X0 + 12.0f * s;
            centred(slot.Recorded ? labels : faint, fit(slot.Line1, 0.42f, room), cx, r.Y1 + 4.0f * s, 0.42f);
            centred(slot.Recorded ? labels : faint, fit(slot.Line2, 0.42f, room), cx, r.Y1 + 22.0f * s, 0.42f);
            if (slot.Recorded && !extras.PositionChoice)
            {
                Rect o = DemoRestoreRect(i, viewportW, viewportH);
                icon(demoSlotsControl_ == 10 + i ? pressed : normal, o, 21);
                centred(labels, Tr("Original"), cx, o.Y0 + 6.0f * s, 0.42f);
            }
        }
        Rect cancel = DemoCancelRect(viewportW, viewportH);
        if (extras.Keyboard == null)
        {
            icon(demoSlotsControl_ == 20 ? pressed : normal, cancel, 21);
            centred(labels, Tr("Cancel"), (cancel.X0 + cancel.X1) * 0.5f, cancel.Y0 + 16.0f * s, 0.6f);
            // activeMode: 1 Export, 2 Import, 3 Name drawn held.
            foreach (var (control, rect, caption) in ((int, Rect, string)[])
                [
                    (21, DemoExportRect(viewportW, viewportH), "Export"),
                    (22, DemoImportRect(viewportW, viewportH), extras.CollectionLink ? "My recordings" : "Import"),
                    (23, DemoNameRect(viewportW, viewportH), "Name"),
                ])
            {
                if (extras.PositionChoice) continue;
                icon(demoSlotsControl_ == control || activeMode == control - 20 ? pressed : normal, rect, 21);
                float size = Std.Min(0.6f, (rect.X1 - rect.X0 - 8.0f * s) / (TextMetrics.Width(Tr(caption)) * s));
                centred(labels, Tr(caption), (rect.X0 + rect.X1) * 0.5f, rect.Y0 + 16.0f * s, size);
            }
        }
        if (extras.Focus is { } f)
        {
            icon(pressed, new Rect(f.X0 - 4.0f * s, f.Y0 - 4.0f * s, f.X1 + 4.0f * s, f.Y1 + 4.0f * s), 21);
        }
        if ((message.Length != 0))
        {
            // Smaller when it is wider than the panel (a long file name, a longer translation).
            float width = TextMetrics.Width(message) * s;
            float size = width * 0.45f > 620.0f * s ? 620.0f * s / width : 0.45f;
            centred(labels, message, w * 0.5f, 384.0f * s, size);
        }
        device.BlendState = BlendState.NonPremultiplied;
        pad_.Flush(device, panels, viewportW, viewportH, 0.75f);
        pad_.Flush(device, rows, viewportW, viewportH, 0.6f);
        pad_.Flush(device, normal, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressed, viewportW, viewportH, kPausePressedAlpha);
        text_.Flush(device, labels, viewportW, viewportH, 1.0f);
        text_.Flush(device, faint, viewportW, viewportH, 0.6f);
        device.BlendState = BlendState.Opaque;
    }

    public static Rect RecordingRect(int control, int w, int h)
    {
        if (control < kDemoListRows)
        {
            float left = 14.0f + (float)(control % 2) * 310.0f;
            float y = 66.0f + (float)(control / 2) * 70.0f;
            return PanelRect(left, y, left + 302.0f, y + 64.0f, w, h);
        }
        if (control <= RecordingCancel)
        {
            float left = 14.0f + (float)(control - RecordingPlay) * 103.0f;
            return PanelRect(left, 402.0f, left + 96.0f, 466.0f, w, h);
        }
        float x = 324.0f + (float)(control - RecordingPrev) * 103.0f;
        return PanelRect(x, 276.0f, x + 96.0f, 340.0f, w, h);
    }

    public static List<PanelButton> RecordingButtons(int w, int h, int rows, int selected, bool paged, bool upload)
    {
        // Stable control IDs, including absent rows/arrows (disabled, omitted by drawing/focus).
        List<PanelButton> buttons = [];
        for (int i = 0; i <= RecordingAdd; ++i)
        {
            PanelButton button = new();
            button.Rect = RecordingRect(i, w, h);
            button.Size = 0.46f;
            button.Row = i < kDemoListRows;
            button.Held = i == selected;
            button.Enabled = i < kDemoListRows ? i < rows : i == RecordingAdd ? upload :
            (i == RecordingPrev || i == RecordingNext) ? paged : true;
            switch (i)
            {
                case RecordingPlay: button.Label = Tr("Play"); break;
                case RecordingRename: button.Label = Tr("Rename"); break;
                case RecordingDelete: button.Label = Tr("Delete"); break;
                case RecordingExport: button.Label = Tr("Export"); break;
                case RecordingMenu: button.Label = Tr("Menu demo"); break;
                case RecordingCancel: button.Label = Tr("Cancel"); break;
                case RecordingPrev: button.Label = "<"; break;
                case RecordingNext: button.Label = ">"; break;
                case RecordingAdd: button.Label = Tr("Add file"); break;
                default: break;
            }
            buttons.Add(button);
        }
        return buttons;
    }

    public static string RecordingState(DemoCollectionEntry entry)
    {
        string state = entry.Status == DemoLoadStatus.Ok ? "" : Tr(DemoReplay.DemoLoadStatusText(entry.Status));
        if (entry.Playable && entry.OlderRevision)
            state = Tr("older version: may play differently") + (state.Length == 0 ? "" : "; " + state);
        return state;
    }

    public void DrawRecordings(GraphicsDevice device, int w, int h, List<DemoCollectionEntry> entries, int page, int selected, string message, bool upload, Rect? focus)
    {
        int first = page * kDemoListRows;
        int count = Std.Clamp((int)entries.Count - first, 0, kDemoListRows);
        int pages = Std.Max(1, ((int)entries.Count + kDemoListRows - 1) / kDemoListRows);
        var buttons = RecordingButtons(w, h, count, selected - first, pages > 1, upload);
        List<PanelLine> lines = [];
        float s = (float)h / kRefH;
        for (int i = 0; i < count; ++i)
        {
            var entry = entries[(int)(first + i)];
            var r = buttons[(int)i].Rect;
            var contents = entry.Mission > 0 ? TrFormat(entry.Galaxy ? "galaxy {0}, {1} s" : "mission {0}, {1} s", Std.ToString(entry.Mission), entry.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)) : "";
            string[] texts = [entry.Name, contents, entry.Metadata, RecordingState(entry)];
            for (int line = 0; line < 4; ++line)
            {
                string text = texts[line];
                float size = line == 0 ? 0.46f : 0.32f;
                float room = r.X1 - r.X0 - 16.0f * s;
                if (TextMetrics.Width(text) * size * s > room)
                {
                    while ((text.Length != 0) && TextMetrics.Width(text + "...") * size * s > room)
                        text = TextMetrics.PopBack(text);
                    text += "...";
                }
                lines.Add(new PanelLine { Text = text, X = r.X0 + 8.0f * s, Y = r.Y0 + (3.0f + line * 14.0f) * s, Size = size });
            }
        }
        // Keep IDs stable for UpdatePanel, but do not draw nonexistent controls.
        buttons = buttons.ConvertAll(button => button.Enabled ? button : button with { Rect = new Rect(0, 0, 0, 0) });
        // Long notices (including full export paths) get two lines, fitted to the panel.
        string rest = message;
        for (int line = 0; line < 2 && (rest.Length != 0); ++line)
        {
            int split = rest.Length;
            while (split > 0 && TextMetrics.Width(rest.Substring(0, split)) * 0.38f > 600.0f) --split;
            if (split == 0) break;
            lines.Add(new PanelLine { Text = rest[..split], X = w * 0.5f, Y = (350.0f + line * 20.0f) * s, Size = 0.38f, Centred = true });
            rest = rest[split..];
        }
        DrawPanel(device, w, h, Tr("My recordings") + "  " + Std.ToString(page + 1) + " / " +
            Std.ToString(pages), buttons, lines, null, focus);
    }

    // The network game's screens (PanelButton's comment): the panel, a title, its buttons and
    // lines, the keyboard on the screen while a line is typed (only its keys answer then), the
    // arrows' choice lit. Released over the same button, as the menu's.
    public static Rect PanelRect(float x0, float y0, float x1, float y1, int viewportW, int viewportH)
    {
        float s = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f;
        return new Rect(cx + (x0 - 320.0f) * s, y0 * s, cx + (x1 - 320.0f) * s, y1 * s);
    }

    // The width of @p text at @p size, in screen pixels (for laying lines out).
    public static float PanelTextWidth(string text, float size, int viewportH)
    {
        return TextMetrics.Width(text) * size * (float)viewportH / kRefH;
    }

    public PanelInput UpdatePanel(MouseState mouse, List<PanelButton> buttons, ScreenKeyboard? keyboard = null)
    {

        PanelInput result = new();
        float x = (float)mouse.X;
        float y = (float)mouse.Y;
        bool down = mouse.LeftButton == ButtonState.Pressed;
        if (keyboard != null)
        {
            // A line being typed: only the keyboard's keys (100 and up), a click off it is the screen's.
            int key = keyboard.KeyAt(x, y);
            if (down && !mouseWasDown_) panelControl_ = key >= 0 ? 100 + key : -1;
            if (!down && mouseWasDown_)
            {
                if (panelControl_ >= 100 && panelControl_ == 100 + key) result.KeyboardKey = key;
                else if (panelControl_ < 0 && !keyboard.Holds(x, y)) result.OutsideClick = true;
                panelControl_ = -1;
            }
            mouseWasDown_ = down;
            return result;
        }
        var over = () => {
            for (int i = 0; i < buttons.Count; ++i)
                if (buttons[i].Enabled && InRect(x, y, buttons[i].Rect)) return (int)i;
            return -1;
        };
        if (down && !mouseWasDown_) panelControl_ = over();
        if (!down && mouseWasDown_)
        {
            if (panelControl_ >= 0 && panelControl_ == over()) result.Button = panelControl_;
            panelControl_ = -1;
        }
        mouseWasDown_ = down;
        return result;
    }

    public void DrawPanel(GraphicsDevice device, int viewportW, int viewportH, string title, List<PanelButton> buttons, List<PanelLine> lines, ScreenKeyboard? keyboard = null, Rect? focus = null)
    {
        if (!loaded_)
        {
            return;
        }
        float s = (float)viewportH / kRefH;
        float w = (float)viewportW;
        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> panels = [], rows = [], normal = [], pressed = [], dead = [], labels = [], faint = [];
        var icon = (List<Quad> bucket, Rect r, int index) => {
            Quad q = new(r.X0, r.Y0, r.X1, r.Y1, 0.0f, 0.0f, 0.0f, 0.0f);
            q = WithPadIcon(q, index);
            bucket.Add(q);
        };
        // A text the width of @p room at most (cut, "..." at its end).
        var fit = (string text, float size, float room) => {
            if (TextMetrics.Width(text) * size * s <= room) return text;
            while ((text.Length != 0) && TextMetrics.Width(text + "...") * size * s > room) text = TextMetrics.PopBack(text);
            return text + "...";
        };
        var centred = (List<Quad> bucket, string text, float cx, float top, float size) => {
            AppendGamerLabel(bucket, text, cx - TextMetrics.Width(text) * size * s * 0.5f, top, size, s);
        };
        icon(panels, new Rect(w * 0.5f - 320.0f * s, 20.0f * s, w * 0.5f + 320.0f * s, 472.0f * s), kInitPanelIcon);
        centred(labels, fit(title, 0.7f, 600.0f * s), w * 0.5f, 34.0f * s, 0.7f);
        for (int i = 0; i < buttons.Count; ++i)
        {
            var b = buttons[i];
            if (b.Rect.X1 <= b.Rect.X0 || b.Rect.Y1 <= b.Rect.Y0) continue;
            bool held = b.Held || (keyboard == null && panelControl_ == (int)i);
            var text = b.Enabled ? labels : faint;
            if (b.Row)
            {
                icon(held ? pressed : rows, b.Rect, held ? 21 : kInitPanelIcon);
                AppendGamerLabel(text, fit(b.Label, b.Size, b.Rect.X1 - b.Rect.X0 - 20.0f * s), b.Rect.X0 + 10.0f * s,
                    (b.Rect.Y0 + b.Rect.Y1) * 0.5f - 15.0f * b.Size * s, b.Size, s);
                continue;
            }
            icon(held ? pressed : b.Enabled ? normal : dead, b.Rect, 21);
            // A label wider than its button is drawn smaller first (down to 70%), as the menu's are, and
            // cut only beyond that ("Отправить сообщение", "Envoyer un message").
            float room = b.Rect.X1 - b.Rect.X0 - 8.0f * s;
            float width = TextMetrics.Width(b.Label) * s;
            float size = width * b.Size > room ? Std.Max(b.Size * 0.7f, room / width) : b.Size;
            centred(text, fit(b.Label, size, room), (b.Rect.X0 + b.Rect.X1) * 0.5f,
                (b.Rect.Y0 + b.Rect.Y1) * 0.5f - 15.0f * size * s, size);
        }
        foreach (var line in lines)
        {
            var bucket = line.Faint ? faint : labels;
            if (line.Centred) centred(bucket, fit(line.Text, line.Size, 600.0f * s), line.X, line.Y, line.Size);
            else AppendGamerLabel(bucket, fit(line.Text, line.Size, w * 0.5f + 310.0f * s - line.X), line.X, line.Y,
                line.Size, s);
        }
        if (keyboard != null)
        {
            for (int i = 0; i < keyboard.Keys.Count; ++i)
            {
                var key = keyboard.Keys[i];
                bool lit = panelControl_ == 100 + (int)i ||
                    (key.Kind == ScreenKeyboard.Kind.Shift && keyboard.Shifted);
                icon(lit ? pressed : normal, key.Rect, 21);
                string face = keyboard.Label(key);
                float size = face.Length == 1 ? 0.6f : 0.42f;
                centred(labels, face, (key.Rect.X0 + key.Rect.X1) * 0.5f,
                    (key.Rect.Y0 + key.Rect.Y1) * 0.5f - 16.0f * size * s, size);
            }
        }
        if (focus is { } f)
        {
            icon(pressed, new Rect(f.X0 - 4.0f * s, f.Y0 - 4.0f * s, f.X1 + 4.0f * s, f.Y1 + 4.0f * s), 21);
        }
        device.BlendState = BlendState.NonPremultiplied;
        pad_.Flush(device, panels, viewportW, viewportH, 0.75f);
        pad_.Flush(device, rows, viewportW, viewportH, 0.6f);
        pad_.Flush(device, normal, viewportW, viewportH, 1.0f);
        pad_.Flush(device, dead, viewportW, viewportH, 0.45f);
        pad_.Flush(device, pressed, viewportW, viewportH, kPausePressedAlpha);
        text_.Flush(device, labels, viewportW, viewportH, 1.0f);
        text_.Flush(device, faint, viewportW, viewportH, 0.55f);
        device.BlendState = BlendState.Opaque;
    }

    private const int kPickerBack = 100;
    private const int kPickerOutside = 101;
    private const int kPickerColumns = 5;

    private sealed class PickerLayout
    {
        public Rect Panel, Back;
        public readonly Rect[] Cells = new Rect[kLanguageCount];
        public float S;
    }

    // The panel in the 640x480 reference height, centred: the title, three rows of five flags, Back.
    private static PickerLayout ComputePickerLayout(int viewportW, int viewportH)
    {
        PickerLayout l = new();
        float s = (float)viewportH / 480.0f;
        float cx = (float)viewportW * 0.5f;
        l.S = s;
        l.Panel = new(cx - 312.0f * s, 22.0f * s, cx + 312.0f * s, 468.0f * s);
        for (int i = 0; i < kLanguageCount; ++i)
        {
            float col = (float)(i % kPickerColumns), row = (float)(i / kPickerColumns);
            // Five a row, four rows (twenty languages since 2026-11-12).
            float x0 = cx - 296.0f * s + col * 120.0f * s, y0 = 70.0f * s + row * 86.0f * s;
            l.Cells[i] = new(x0, y0, x0 + 112.0f * s, y0 + 80.0f * s);
        }
        l.Back = new(cx - 80.0f * s, 418.0f * s, cx + 80.0f * s, 460.0f * s);
        return l;
    }

    // What the arrows and a gamepad choose among (FocusNavigator): the flags, then Back.
    public static List<Rect> LanguagePickerTargets(int viewportW, int viewportH)
    {
        var l = ComputePickerLayout(viewportW, viewportH);
        List<Rect> targets = [.. l.Cells];
        targets.Add(l.Back);
        return targets;
    }

    public LanguagePickerInput UpdateLanguagePicker(MouseState mouse, int viewportW, int viewportH)
    {

        LanguagePickerInput result = new();
        var l = ComputePickerLayout(viewportW, viewportH);
        float x = (float)mouse.X, y = (float)mouse.Y;
        bool down = mouse.LeftButton == ButtonState.Pressed;
        var over = () => {
            for (int i = 0; i < kLanguageCount; ++i)
                if (InRect(x, y, l.Cells[i])) return (int)i;
            if (InRect(x, y, l.Back)) return kPickerBack;
            return InRect(x, y, l.Panel) ? -1 : kPickerOutside;
        };
        if (down && !pickerMouseWasDown_) pickerActive_ = over();
        if (!down && pickerMouseWasDown_ && pickerActive_ != -1)
        {
            // Released over what it was pressed on: a flag chooses its language; Back or off the panel closes.
            if (over() == pickerActive_)
            {
                if (pickerActive_ == kPickerBack || pickerActive_ == kPickerOutside) result.BackPressed = true;
                else result.Chosen = pickerActive_;
            }
            pickerActive_ = -1;
        }
        pickerMouseWasDown_ = down;
        return result;
    }

    public void DrawLanguagePicker(GraphicsDevice device, int viewportW, int viewportH, Rect? focus = null)
    {
        if (!loaded_)
        {
            return;
        }
        var l = ComputePickerLayout(viewportW, viewportH);
        float s = l.S;
        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> panels = [], normal = [], pressed = [], flags = [], labels = [];
        var icon = (List<Quad> bucket, Rect r, int index) => {
            Quad q = new(r.X0, r.Y0, r.X1, r.Y1, 0.0f, 0.0f, 0.0f, 0.0f);
            q = WithPadIcon(q, index);
            bucket.Add(q);
        };
        var centred = (string text, float cx, float top, float size, float room) => {
            float width = TextMetrics.Width(text) * size * s;
            float fitted = width > room ? size * room / width : size;
            AppendGamerLabel(labels, text, cx - TextMetrics.Width(text) * fitted * s * 0.5f,
                top + (size - fitted) * 16.0f * s, fitted, s);
        };
        // Twice: a panel the screen under it shows through only faintly (the Setup's own labels).
        icon(panels, l.Panel, kInitPanelIcon);
        icon(panels, l.Panel, kInitPanelIcon);
        float cx = (l.Panel.X0 + l.Panel.X1) * 0.5f;
        centred(Tr("Language"), cx, 32.0f * s, 0.75f, 560.0f * s);
        float cells = (float)kLanguageCount;
        for (int i = 0; i < kLanguageCount; ++i)
        {
            Rect r = l.Cells[i];
            // The language the game speaks shows lit; so does the one being pressed.
            bool current = kLanguages[i] == CurrentLanguage();
            bool lit = current || pickerActive_ == (int)i;
            // The current language a little larger as well as lit, so it stands out among twenty.
            float grow = current ? 4.0f * s : 0.0f;
            icon(lit ? pressed : normal, new Rect(r.X0 - grow, r.Y0 - grow, r.X1 + grow, r.Y1 + grow), 21);
            float mid = (r.X0 + r.X1) * 0.5f;
            if (flags_ != null)
            {
                float fw = 57.0f * s, fh = 38.0f * s;
                var uv = TextMetrics.AtlasCellUv((int)i, (int)kLanguageCount,
                    flags_.Width / cells, flags_.Height,
                    flags_.Width, flags_.Height, flags_.Scale);
                Quad flag = new(mid - fw * 0.5f, r.Y0 + 8.0f * s, mid + fw * 0.5f, r.Y0 + 8.0f * s + fh,
                    uv.U0, uv.V0, uv.U1, uv.V1);
                flags.Add(flag);
            }
            centred(LanguageName(kLanguages[i]), mid, r.Y0 + 50.0f * s, 0.55f, 102.0f * s);
        }
        icon(pickerActive_ == kPickerBack ? pressed : normal, l.Back, 21);
        centred(Tr("Back"), cx, l.Back.Y0 + 6.0f * s, 0.62f, 150.0f * s);
        if (focus is { } f)
        {
            icon(pressed, new Rect(f.X0 - 4.0f * s, f.Y0 - 4.0f * s, f.X1 + 4.0f * s, f.Y1 + 4.0f * s), 21);
        }
        device.BlendState = BlendState.NonPremultiplied;
        pad_.Flush(device, panels, viewportW, viewportH, 0.95f);
        pad_.Flush(device, normal, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressed, viewportW, viewportH, kPausePressedAlpha);
        if (flags_ != null && (flags.Count != 0))
            flags_.Flush(device, flags, viewportW, viewportH, 1.0f);
        text_.Flush(device, labels, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    public PauseInput UpdatePause(MouseState mouse, int viewportW, int viewportH, bool showBack, bool showRestart, bool showRecord = false, bool showOriginal = false)
    {
        PauseInput result = new();

        // Same reasoning as UpdatePlay() above -- not gated on loaded_.

        ScreenMetrics m = Metrics(viewportW, viewportH);
        float mouseX = (float)mouse.X;
        float mouseY = (float)mouse.Y;
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;

        // Unconditional: Menu/Setup/Continue. Conditional: Back/Restart --
        // real visibility rules (mission!=1; mission!=1 && mission%10!=0).
        bool overMenu = InRect(mouseX, mouseY, PauseButtonRect(0, m));
        bool overBack = showBack && InRect(mouseX, mouseY, PauseButtonRect(1, m));
        bool overSetup = InRect(mouseX, mouseY, PauseButtonRect(2, m));
        bool overRestart = showRestart && InRect(mouseX, mouseY, PauseButtonRect(3, m));
        bool overContinue = InRect(mouseX, mouseY, PauseButtonRect(4, m));
        bool overRecord = showRecord && InRect(mouseX, mouseY, PauseRecordRect(viewportW, viewportH));
        bool overOriginal = showOriginal && InRect(mouseX, mouseY, PauseOriginalRect(viewportW, viewportH));

        if (mouseDown && !mouseWasDown_)
        {
            if (overRecord) activeControl_ = kPauseControlRecord;
            else if (overOriginal) activeControl_ = kPauseControlOriginal;
            else if (overMenu) activeControl_ = kPauseControlMenu;
            else if (overBack) activeControl_ = kPauseControlBack;
            else if (overSetup) activeControl_ = kPauseControlSetup;
            else if (overRestart) activeControl_ = kPauseControlRestart;
            else if (overContinue) activeControl_ = kPauseControlContinue;
            else activeControl_ = -1;
        }

        if (!mouseDown && mouseWasDown_)
        {
            // Continue/Restart/Setup/Menu/Back are all wired to real
            // behavior (see InputPad.hpp's UpdatePause() comment -- Menu
            // goes to Init, Back goes to the mission's own hub, 2026-07-17).
            if (activeControl_ == kPauseControlContinue) result.ContinuePressed = true;
            else if (activeControl_ == kPauseControlRestart) result.RestartPressed = true;
            else if (activeControl_ == kPauseControlSetup) result.SetupPressed = true;
            else if (activeControl_ == kPauseControlMenu) result.MenuPressed = true;
            else if (activeControl_ == kPauseControlBack) result.BackPressed = true;
            else if (activeControl_ == kPauseControlRecord) result.RecordPressed = overRecord;
            else if (activeControl_ == kPauseControlOriginal) result.OriginalPressed = overOriginal;
            activeControl_ = -1;
        }

        mouseWasDown_ = mouseDown;
        return result;
    }

    public void DrawPause(GraphicsDevice device, int viewportW, int viewportH, bool showBack, bool showRestart, float phaseTimeSeconds, GamePhase fadeOutPhase = GamePhase.None, bool showRecord = false, bool showButtons = true, bool showOriginal = false, string originalLabel = "Original")
    {
        if (!loaded_)
        {
            return;
        }

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        var refToScreenX = (float x) => { return offsetX + x * scale; };
        var refToScreenY = (float y) => { return y * scale; };
        ScreenMetrics m = Metrics(viewportW, viewportH);

        // Real pause.png is an exact 640x480 match for the reference
        // space -- a direct full-screen quad, no cropping/UV math needed.
        // The background never fades -- only the character does.
        Quad background = new();
        background.X0 = refToScreenX(0.0f);
        background.Y0 = refToScreenY(0.0f);
        background.X1 = refToScreenX(kRefW);
        background.Y1 = refToScreenY(kRefH);
        background.U0 = 0.0f;
        background.V0 = 0.0f;
        background.U1 = 1.0f;
        background.V1 = 1.0f;
        List<Quad> backgroundQuads = [BackgroundBarsQuad(viewportW, viewportH), background];

        // Real entrance flourish / exit fades (plan.md MENU-088/089) --
        // see ComputePauseResumeCharacterAnim()'s own comment for the
        // per-`fadeOutPhase` formulas.
        var anim = ComputePauseResumeCharacterAnim(phaseTimeSeconds, fadeOutPhase);
        var charMesh = MakeTexturedMeshBuilder();
        if (anim.Visible)
        {
            // Real Pixmap::DrawIcon() adds no image origin: the character's
            // centre is in screen pixels.
            AppendRotatedQuadUv(charMesh, anim.CenterX * scale, refToScreenY(anim.CenterY),
                anim.HalfW * scale, anim.HalfH * scale, anim.RotationDegrees, 0.0f, 0.0f, 1.0f, 1.0f);
        }

        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> normalQuads = [];
        List<Quad> pressedQuads = [];
        List<Quad> labelQuads = [];

        // Real: buttons/labels are hidden entirely while an exit fade is
        // active (`fadeOutPhase != None`), confirmed via research -- NOT
        // during the entrance flourish (`fadeOutPhase == None` covers
        // both a fresh entry and the settled idle state).
        // showButtons: false under the demo positions (BD-0116), whose controls take the screen.
        if (fadeOutPhase == GamePhase.None && showButtons)
        {
            // Real button labels (confirmed 2026-07-13 against `Game1::
            // DrawButtonsText()`'s real `DrawTextUnderButton()` calls for
            // `Phase::Pause`): centered under each VISIBLE button, at real
            // scale 0.7, Y = button's real bottom edge + 2. Real EN
            // strings -- note PauseMenu's real text is "Home", not "Menu".
            var appendLabel = (int index, bool visible, string text) =>
            {
                if (!visible)
                {
                    return;
                }
                Rect r = PauseButtonRect(index, m);
                float centerX = (r.X0 + r.X1) * 0.5f;
                float topY = r.Y1 + kPauseLabelYOffset * scale;
                AppendCenteredLabel(labelQuads, Tr(text), centerX, topY, scale);
            };

            var appendButton = (int index, bool visible, int icon, int controlId) =>
            {
                if (!visible)
                {
                    return;
                }
                Rect r = PauseButtonRect(index, m);
                Quad q = new();
                q.X0 = r.X0;
                q.Y0 = r.Y0;
                q.X1 = r.X1;
                q.Y1 = r.Y1;
                q = WithPadIcon(q, icon);
                (activeControl_ == controlId ? pressedQuads : normalQuads).Add(q);
            };
            appendButton(0, true, kIconPauseMenu, kPauseControlMenu);
            appendButton(1, showBack, kIconPauseBack, kPauseControlBack);
            appendButton(2, true, kIconPauseSetup, kPauseControlSetup);
            appendButton(3, showRestart, kIconPauseRestart, kPauseControlRestart);
            appendButton(4, true, kIconPauseContinue, kPauseControlContinue);
            appendLabel(0, true, TrMark("Home"));
            appendLabel(1, showBack, TrMark("Back"));
            appendLabel(2, true, TrMark("Setup"));
            appendLabel(3, showRestart, TrMark("Restart"));
            appendLabel(4, true, TrMark("Continue"));
            if (showRecord)
            {
                // Galaxy's own (BD-0116), as the menu's Exit button.
                Rect r = PauseRecordRect(viewportW, viewportH);
                Quad q = new(r.X0, r.Y0, r.X1, r.Y1, 0.0f, 0.0f, 0.0f, 0.0f);
                q = WithPadIcon(q, 21);
                (activeControl_ == kPauseControlRecord ? pressedQuads : normalQuads).Add(q);
                string record = Tr("Record");
                float fitted = FaceLabelScale(record, r, scale);
                AppendCenteredLabel(labelQuads, record, (r.X0 + r.X1) * 0.5f, (r.Y0 + r.Y1) * 0.5f - 12.0f * fitted,
                    fitted);
            }
            if (showOriginal)
            {
                // The shipped world again (the web's xnjttjpo edits), left of Record.
                Rect r = PauseOriginalRect(viewportW, viewportH);
                Quad q = new(r.X0, r.Y0, r.X1, r.Y1, 0.0f, 0.0f, 0.0f, 0.0f);
                q = WithPadIcon(q, 21);
                (activeControl_ == kPauseControlOriginal ? pressedQuads : normalQuads).Add(q);
                string original = Tr(originalLabel);
                float fitted = FaceLabelScale(original, r, scale);
                AppendCenteredLabel(labelQuads, original, (r.X0 + r.X1) * 0.5f,
                    (r.Y0 + r.Y1) * 0.5f - 12.0f * fitted, fitted);
            }
        }

        device.BlendState = BlendState.NonPremultiplied;
        pauseBg_.Flush(device, backgroundQuads, viewportW, viewportH, 1.0f);
        if (!charMesh.Mesh.Empty)
        {
            blupiyoupie_.DrawMesh(device, charMesh.Mesh, viewportW, viewportH, anim.Opacity);
        }
        pad_.Flush(device, normalQuads, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressedQuads, viewportW, viewportH, kPausePressedAlpha);
        text_.Flush(device, labelQuads, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    // Win/Lost screens (plan.md MENU-046..057). Real backgrounds
    // (win.png/lost.png, confirmed 640x480) plus the real
    // blupiyoupie.png animation -- verified directly against
    // `Game1.cpp`'s real `Draw()` phase branches (2026-07-13):
    // Win pulses forever (`num = sin(phaseTime/0.15s)/2+1`, centered at
    // real position (418,238), no rotation); Lost grows in once from
    // nothing over a real 5s (`num = min(phaseTime/5s, 1)`) with a
    // decaying spin (`rotation = (1-num)^2 * 2160 degrees`, 6 full
    // turns unwinding to 0 as it settles). Both share the real
    // WinLostReturn button (icon 3, same as PlayPause -- real rect
    // confirmed via `InputPad.cpp`'s own `bsf1=drawBoundsHeight/5`
    // formula, NOT reused verbatim from PlayPause's rect, which is a
    // different, smaller/more corner-flush box). The real destination
    // (`Init`, confirmed via `Game1.cpp`'s `WinLostReturn -> SetPhase
    // (Init)`) -- Init now EXISTS
    // (2026-07-13) but this is left as the established return-to-
    // Play-at-spawn simplification (already established for the
    // keyboard path, HUD-023) rather than changed to Init, a
    // deliberate gameplay-flow choice kept separate from the
    // fade-transitions work (plan.md MENU-088/089) -- Win/Lost are not
    // among the 5 real deferring source phases anyway (`Play`/`Lost`/
    // `Win` never defer), so this transition stays instant either way.
    // Real score/mission-time/lives-remaining text overlays described
    // in plan.md MENU-049/050/051/056/057 were searched for directly
    // in `Game1.cpp`'s `Draw()`/`DrawButtonsText()`/
    // `DrawButtonsBackground()` and NOT found anywhere -- like the
    // already-flagged MENU-050/051 "score", these are treated as
    // unconfirmed/likely-not-backed-by-found-source rather than
    // invented, and are deliberately NOT drawn here.
    //
    // Returns true exactly on the frame the WinLostReturn button is
    // released (edge-triggered, same semantics as every other
    // non-Jump button in this class) -- the caller should reset Blupi
    // to spawn and return to Play (see this method's own class-comment
    // paragraph above for why that, not a real Init transition).
    public bool UpdateWinLost(MouseState mouse, int viewportW, int viewportH)
    {

        ScreenMetrics m = Metrics(viewportW, viewportH);
        float mouseX = (float)mouse.X;
        float mouseY = (float)mouse.Y;
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;

        bool overReturn = InRect(mouseX, mouseY, WinLostReturnRect(m));

        if (mouseDown && !mouseWasDown_)
        {
            activeControl_ = overReturn ? kWinLostControlReturn : -1;
        }

        bool returnPressed = false;
        if (!mouseDown && mouseWasDown_)
        {
            // Real edge/release-triggered semantics, same as every other
            // non-Jump button in this class.
            returnPressed = (activeControl_ == kWinLostControlReturn);
            activeControl_ = -1;
        }

        mouseWasDown_ = mouseDown;
        return returnPressed;
    }

    public void DrawWinLost(GraphicsDevice device, int viewportW, int viewportH, bool won, float phaseTimeSeconds)
    {
        if (!loaded_)
        {
            return;
        }

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        var refToScreenX = (float x) => { return offsetX + x * scale; };
        var refToScreenY = (float y) => { return y * scale; };
        ScreenMetrics m = Metrics(viewportW, viewportH);

        // Real win.png/lost.png are exact 640x480 matches for the
        // reference space, same as pause.png.
        Quad background = new();
        background.X0 = refToScreenX(0.0f);
        background.Y0 = refToScreenY(0.0f);
        background.X1 = refToScreenX(kRefW);
        background.Y1 = refToScreenY(kRefH);
        background.U0 = 0.0f;
        background.V0 = 0.0f;
        background.U1 = 1.0f;
        background.V1 = 1.0f;
        List<Quad> backgroundQuads = [BackgroundBarsQuad(viewportW, viewportH), background];

        // Real per-phase animation (see InputPad.hpp's class comment for
        // the exact real formulas this ports): Win pulses forever between
        // 0.5x/1.5x native size, no rotation; Lost grows from nothing to
        // native size once over 5s with a decaying 6-turn spin.
        float charW = blupiyoupie_.Width;
        float charH = blupiyoupie_.Height;
        float num = default;
        float rotationDegrees = 0.0f;
        if (won)
        {
            num = MathF.Sin(phaseTimeSeconds / kWinPulsePeriodSeconds) * 0.5f + 1.0f;
        }
        else
        {
            num = Std.Min(phaseTimeSeconds / kLostGrowDurationSeconds, 1.0f);
            if (num < 1.0f)
            {
                float settle = 1.0f - num;
                rotationDegrees = settle * settle * kLostSpinMaxDegrees;
            }
        }
        float halfWRef = (charW * 0.5f) * num;
        float halfHRef = (charH * 0.5f) * num;

        var charMesh = MakeTexturedMeshBuilder();
        if (halfWRef > 0.0f && halfHRef > 0.0f)
        {
            AppendRotatedQuadUv(charMesh,
                kCharacterCenterX * scale, refToScreenY(kWinLostCharacterCenterY),
                halfWRef * scale, halfHRef * scale, rotationDegrees,
                0.0f, 0.0f, 1.0f, 1.0f);
        }

        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> normalQuads = [];
        List<Quad> pressedQuads = [];
        {
            Rect r = WinLostReturnRect(m);
            Quad q = new();
            q.X0 = r.X0;
            q.Y0 = r.Y0;
            q.X1 = r.X1;
            q.Y1 = r.Y1;
            q = WithPadIcon(q, kIconPlayPause);
            (activeControl_ == kWinLostControlReturn ? pressedQuads : normalQuads).Add(q);
        }

        device.BlendState = BlendState.NonPremultiplied;
        (won ? winBg_ : lostBg_).Flush(device, backgroundQuads, viewportW, viewportH, 1.0f);
        if (!charMesh.Mesh.Empty)
        {
            blupiyoupie_.DrawMesh(device, charMesh.Mesh, viewportW, viewportH, 1.0f);
        }
        pad_.Flush(device, normalQuads, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressedQuads, viewportW, viewportH, kPlayPressedAlpha);
        device.BlendState = BlendState.Opaque;
    }

    public List<Rect> SetupTargets(int viewportW, int viewportH, bool showReset, bool accelOn)
    {
        ScreenMetrics m = Metrics(viewportW, viewportH);
        List<Rect> targets = [SetupFrameRateRect(m), SetupSoundsRect(m), SetupJumpRect(m), SetupZoomRect(m)];
        if (accelSupported_) targets.Add(SetupAccelRect(m));
        targets.Add(SetupSliderRect(0, m));
        targets.Add(SetupSliderRect(1, m));
        if (accelSupported_ && accelOn) targets.Add(SetupSliderRect(2, m));
        targets.Add(SetupTexturesRect(m));
        targets.Add(SetupTerrainRect(m));
        targets.Add(SetupEffectsRect(m));
        if (showReset)
        {
            targets.Add(SetupResetRect(m));
            targets.Add(SetupNicknameRect(m));
        }
        targets.Add(SetupLanguageRect(m));
        targets.Add(SetupReturnRect(m));
        return targets;
    }

    public SetupInput UpdateSetup(MouseState mouse, int viewportW, int viewportH, bool showReset, bool accelOn = false)
    {
        SetupInput result = new();

        ScreenMetrics m = Metrics(viewportW, viewportH);
        float mouseX = (float)mouse.X;
        float mouseY = (float)mouse.Y;
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;

        bool overSounds = InRect(mouseX, mouseY, SetupSoundsRect(m));
        bool overJump = InRect(mouseX, mouseY, SetupJumpRect(m));
        bool overZoom = InRect(mouseX, mouseY, SetupZoomRect(m));
        bool overAccel = accelSupported_ && InRect(mouseX, mouseY, SetupAccelRect(m));
        bool overTerrain = InRect(mouseX, mouseY, SetupTerrainRect(m));
        bool overEffectsToggle = InRect(mouseX, mouseY, SetupEffectsRect(m));
        bool overFrameRate = InRect(mouseX, mouseY, SetupFrameRateRect(m));
        bool overTextures = InRect(mouseX, mouseY, SetupTexturesRect(m));
        bool overReset = showReset && InRect(mouseX, mouseY, SetupResetRect(m));
        bool overNickname = showReset && InRect(mouseX, mouseY, SetupNicknameRect(m));
        bool overLanguage = InRect(mouseX, mouseY, SetupLanguageRect(m));
        bool overReturn = InRect(mouseX, mouseY, SetupReturnRect(m));
        bool overEffects = InRect(mouseX, mouseY, SetupSliderRect(0, m));
        bool overMusic = InRect(mouseX, mouseY, SetupSliderRect(1, m));
        bool overSensitivity = accelSupported_ && accelOn && InRect(mouseX, mouseY, SetupSliderRect(2, m));

        if (mouseDown && !mouseWasDown_)
        {
            if (overSensitivity) activeControl_ = kSetupControlAccelSensitivity;
            else if (overEffects) activeControl_ = kSetupControlEffectsVolume;
            else if (overMusic) activeControl_ = kSetupControlMusicVolume;
            else if (overSounds) activeControl_ = kSetupControlSounds;
            else if (overJump) activeControl_ = kSetupControlJump;
            else if (overZoom) activeControl_ = kSetupControlZoom;
            else if (overAccel) activeControl_ = kSetupControlAccel;
            else if (overTerrain) activeControl_ = kSetupControlTerrain;
            else if (overEffectsToggle) activeControl_ = kSetupControlEffects;
            else if (overFrameRate) activeControl_ = kSetupControlFrameRate;
            else if (overTextures) activeControl_ = kSetupControlTextures;
            else if (overReset) activeControl_ = kSetupControlReset;
            else if (overNickname) activeControl_ = kSetupControlNickname;
            else if (overLanguage) activeControl_ = kSetupControlLanguage;
            else if (overReturn) activeControl_ = kSetupControlReturn;
            else activeControl_ = -1;
        }

        // A slider follows the pointer while it is held (pressed on the slider, as Slider::Move
        // takes the touch while it is near); the caller saves the value once it is let go.
        if (mouseDown && (activeControl_ == kSetupControlEffectsVolume || activeControl_ == kSetupControlMusicVolume))
        {
            int which = activeControl_ == kSetupControlEffectsVolume ? 0 : 1;
            int volume = (int)(Std.Lround(SetupSliderValueAt(which, mouseX, m) * 100.0f));
            if (which == 0) result.EffectsVolume = volume;
            else result.MusicVolume = volume;
        }
        if (mouseDown && accelSupported_ && accelOn && activeControl_ == kSetupControlAccelSensitivity)
        {
            result.AccelSensitivity = (int)(Std.Lround(SetupSliderValueAt(2, mouseX, m) * 100.0f));
        }
        if (!mouseDown && mouseWasDown_ &&
            (activeControl_ == kSetupControlEffectsVolume || activeControl_ == kSetupControlMusicVolume ||
            (accelSupported_ && accelOn && activeControl_ == kSetupControlAccelSensitivity)))
        {
            result.VolumeReleased = true;
        }

        if (!mouseDown && mouseWasDown_)
        {
            // Every toggle is wired (OR-0010, 2026-11-02): the caller flips and saves them.
            if (activeControl_ == kSetupControlSounds) result.SoundsToggled = true;
            else if (activeControl_ == kSetupControlJump && overJump) result.JumpToggled = true;
            else if (activeControl_ == kSetupControlZoom && overZoom) result.ZoomToggled = true;
            else if (activeControl_ == kSetupControlAccel && overAccel) result.AccelToggled = true;
            else if (activeControl_ == kSetupControlTerrain && overTerrain) result.TerrainToggled = true;
            else if (activeControl_ == kSetupControlEffects && overEffectsToggle) result.EffectsToggled = true;
            else if (activeControl_ == kSetupControlFrameRate && overFrameRate) result.FrameRateToggled = true;
            else if (activeControl_ == kSetupControlTextures && overTextures) result.TexturesToggled = true;
            else if (activeControl_ == kSetupControlReset) result.ResetPressed = true;
            else if (activeControl_ == kSetupControlNickname && overNickname) result.NicknamePressed = true;
            else if (activeControl_ == kSetupControlLanguage && overLanguage) result.LanguagePressed = true;
            else if (activeControl_ == kSetupControlReturn) result.ReturnPressed = true;
            activeControl_ = -1;
        }

        mouseWasDown_ = mouseDown;
        return result;
    }

    public void DrawSetup(GraphicsDevice device, int viewportW, int viewportH, bool soundsOn, bool jumpRight, bool autoZoom, bool accel, bool showReset, int selectedGamer, int effectsVolume, int musicVolume, int accelSensitivity, float phaseTimeSeconds, GamePhase fadeOutPhase = GamePhase.None, bool terrainRelief = true, int effectsLevel = 0, int frameRate = 60, int textureScale = 0, string playerName = "", Rect? focus = null)
    {
        if (!loaded_)
        {
            return;
        }

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        var refToScreenX = (float x) => { return offsetX + x * scale; };
        var refToScreenY = (float y) => { return y * scale; };
        ScreenMetrics m = Metrics(viewportW, viewportH);
        // Real Pixmap::DrawIcon() adds no image origin: the title and gears
        // are in screen pixels.
        var screenX = (float x) => { return x * scale; };

        // Real setup.png is an exact 640x480 match for the reference
        // space, same as pause.png/win.png/lost.png. Never fades.
        Quad background = new();
        background.X0 = refToScreenX(0.0f);
        background.Y0 = refToScreenY(0.0f);
        background.X1 = refToScreenX(kRefW);
        background.Y1 = refToScreenY(kRefH);
        background.U0 = 0.0f;
        background.V0 = 0.0f;
        background.U1 = 1.0f;
        background.V1 = 1.0f;
        List<Quad> backgroundQuads = [BackgroundBarsQuad(viewportW, viewportH), background];

        // Real speedyblupi.png slide-in + 2 rotating gear.png decorations
        // (plan.md MENU-088/089, MENU-059/060) -- see
        // ComputeSetupFadeAnim()'s own comment for the exact real formula,
        // shared verbatim by entry and exit (num/num2 inverted on exit).
        bool exiting = fadeOutPhase != GamePhase.None;
        var anim = ComputeSetupFadeAnim(phaseTimeSeconds, exiting);

        Quad speedyQuad = new();
        speedyQuad.X0 = screenX(anim.SpeedyLeft);
        speedyQuad.Y0 = refToScreenY(0.0f);
        speedyQuad.X1 = screenX(anim.SpeedyRight);
        speedyQuad.Y1 = refToScreenY(160.0f);
        speedyQuad.U0 = 0.0f;
        speedyQuad.V0 = 0.0f;
        speedyQuad.U1 = 1.0f;
        speedyQuad.V1 = 1.0f;
        List<Quad> speedyQuads = [speedyQuad];

        var gearMesh = MakeTexturedMeshBuilder();
        AppendRotatedQuadUv(gearMesh, screenX(kGear1CenterX), refToScreenY(kGear1CenterY),
            kGear1Half * scale, kGear1Half * scale, anim.GearRotation1, 0.0f, 0.0f, 1.0f, 1.0f);
        AppendRotatedQuadUv(gearMesh, screenX(kGear2CenterX), refToScreenY(kGear2CenterY),
            kGear2Half * scale, kGear2Half * scale, anim.GearRotation2, 0.0f, 0.0f, 1.0f, 1.0f);

        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> normalQuads = [];
        List<Quad> pressedQuads = [];
        List<Quad> labelQuads = [];
        List<Quad> sliderBarQuads = [];

        // Real: buttons/labels are hidden entirely while an exit fade is
        // active, not during the entry decoration (which plays as a
        // purely decorative overlay atop an already-interactive screen,
        // confirmed via research).
        if (!exiting)
        {
            var appendButton = (Rect r, int icon, int controlId) =>
            {
                Quad q = new();
                q.X0 = r.X0;
                q.Y0 = r.Y0;
                q.X1 = r.X1;
                q.Y1 = r.Y1;
                q = WithPadIcon(q, icon);
                (activeControl_ == controlId ? pressedQuads : normalQuads).Add(q);
            };
            var appendLabel = (Rect r, string text) =>
            {
                float leftX = r.X1 + kSetupLabelXOffset * scale;
                float centerY = (r.Y0 + r.Y1) * 0.5f;
                // Real DrawTextRightButton(): a two-line label starts 20
                // above the button's centre (12 above the one-line
                // position) and its second line is 24 lower.
                var newline = text.IndexOf('\n');
                if (newline == -1)
                {
                    AppendLeftAlignedLabel(labelQuads, text, leftX, centerY, scale);
                    return;
                }
                AppendLeftAlignedLabel(labelQuads, text.Substring(0, newline), leftX, centerY - 12.0f * scale, scale);
                AppendLeftAlignedLabel(labelQuads, text.Substring(newline + 1), leftX, centerY + 12.0f * scale, scale);
            };

            // Real icon swap for each toggle's saved state.
            appendButton(SetupSoundsRect(m), soundsOn ? kIconSetupToggleOn : kIconSetupToggleOff, kSetupControlSounds);
            appendButton(SetupJumpRect(m), jumpRight ? kIconSetupToggleOn : kIconSetupToggleOff, kSetupControlJump);
            appendButton(SetupZoomRect(m), autoZoom ? kIconSetupToggleOn : kIconSetupToggleOff, kSetupControlZoom);
            if (accelSupported_)
                appendButton(SetupAccelRect(m), accel ? kIconSetupToggleOn : kIconSetupToggleOff, kSetupControlAccel);
            appendButton(SetupTerrainRect(m), terrainRelief ? kIconSetupToggleOn : kIconSetupToggleOff,
                kSetupControlTerrain);
            appendButton(SetupEffectsRect(m), effectsLevel > 0 ? kIconSetupToggleOn : kIconSetupToggleOff,
                kSetupControlEffects);
            appendButton(SetupFrameRateRect(m), frameRate > 60 ? kIconSetupToggleOn : kIconSetupToggleOff,
                kSetupControlFrameRate);
            appendButton(SetupTexturesRect(m), textureScale == 1 ? kIconSetupToggleOff : kIconSetupToggleOn,
                kSetupControlTextures);
            if (showReset)
            {
                appendButton(SetupResetRect(m), kIconSetupReset, kSetupControlReset);
                // The blank face (the menu's Fullscreen, Help) with its label on it.
                Rect nickname = SetupNicknameRect(m);
                appendButton(nickname, 21, kSetupControlNickname);
                AppendCenteredLabel(labelQuads, Tr("Nickname"), (nickname.X0 + nickname.X1) * 0.5f,
                    (nickname.Y0 + nickname.Y1) * 0.5f - 12.0f * scale, scale);
            }
            {
                Rect language = SetupLanguageRect(m);
                appendButton(language, 21, kSetupControlLanguage);
                AppendCenteredLabel(labelQuads, LanguageName(CurrentLanguage()), (language.X0 + language.X1) * 0.5f,
                    (language.Y0 + language.Y1) * 0.5f - 12.0f * scale, scale);
            }
            appendButton(SetupReturnRect(m), kIconSetupReturn, kSetupControlReturn);

            appendLabel(SetupSoundsRect(m), Tr("Sound effects"));
            // The two volume sliders right of it: label over the track, the knob at the value.
            {
                float jaugeSheetW = jauge_.Width;
                float jaugeSheetH = jauge_.Height;
                ReadOnlySpan<int> volumes = [effectsVolume, musicVolume, accelSensitivity];
                string[] names = [TrMark("Sound effects"), TrMark("Music"), TrMark("Sensitivity")];
                for (int which = 0; which < (accelSupported_ && accel ? 3 : 2); ++which)
                {
                    Rect block = SetupSliderRect(which, m);
                    Rect track = SetupSliderTrackRect(which, m);
                    AppendCenteredLabel(labelQuads, Tr(names[which]), (block.X0 + block.X1) * 0.5f,
                        block.Y0 + 2.0f * scale, scale);
                    Quad bar = new();
                    bar.X0 = track.X0;
                    bar.Y0 = track.Y0;
                    bar.X1 = track.X1;
                    bar.Y1 = track.Y1;
                    bar.U0 = 0.0f;
                    bar.V0 = 0.0f;
                    bar.U1 = kJaugeCellW / jaugeSheetW;
                    bar.V1 = kJaugeCellH / jaugeSheetH;
                    sliderBarQuads.Add(bar);
                    int volume = volumes[which] < 0 ? 0 : volumes[which] > 100 ? 100 : volumes[which];
                    float knobX = track.X0 + (track.X1 - track.X0) * (float)volume / 100.0f;
                    float knobY = (track.Y0 + track.Y1) * 0.5f;
                    float half = 24.0f * scale;
                    appendButton(new Rect(knobX - half, knobY - half, knobX + half, knobY + half), kSetupSliderKnobIcon,
                        which == 0   ? kSetupControlEffectsVolume
                        : which == 1 ? kSetupControlMusicVolume
                        : kSetupControlAccelSensitivity);
                }
            }
            appendLabel(SetupJumpRect(m), Tr("Jump button on the right"));
            appendLabel(SetupZoomRect(m), Tr("Automatic zoom on action"));
            if (accelSupported_) appendLabel(SetupAccelRect(m), Tr("Accelerometer"));
            appendLabel(SetupTerrainRect(m), Tr("3D terrain"));
            {
                // Its level under it: a press steps to the next (off, low, medium, high, ultra).
                string[] kLevels = [TrMark("Off"), TrMark("Low"), TrMark("Medium"), TrMark("High"),
                    TrMark("Ultra")];
                appendLabel(SetupEffectsRect(m),
                    TrFormat("3D effects\n{0}", Tr(kLevels[effectsLevel < 0 ? 0 : effectsLevel > 4 ? 4 : effectsLevel])));
                appendLabel(SetupFrameRateRect(m), TrFormat("Frame rate: {0} fps", Std.ToString(frameRate)));
                string[] kTextures = [TrMark("Auto"), "1x", "2x"];
                appendLabel(SetupTexturesRect(m),
                    TrFormat("Textures: {0}\n(next start)", Tr(kTextures[textureScale == 1 || textureScale == 2 ? textureScale : 0])));
            }
            if (showReset)
            {
                // Real TX_BUTTON_SETUP_RESET, two lines ("Player {0} :\nErase
                // progress"); it was collapsed to one line, which ran off the
                // screen (2026-10-25).
                // The nickname in place of "Player A" when the player has one (2026-11-11).
                string resetLabel =
                    TrFormat("{0} :\nErase progress",
                playerName.Length == 0 ? TrFormat("Player {0}", char.ToString((char)('A' + selectedGamer))) : playerName);
                appendLabel(SetupResetRect(m), resetLabel);
            }
            // SetupReturn has no real label at all in the source (same as WinLostReturn).
            if (focus is { } f)
            {
                Quad q = new(f.X0 - 4.0f * scale, f.Y0 - 4.0f * scale,
                    f.X1 + 4.0f * scale, f.Y1 + 4.0f * scale, 0.0f, 0.0f, 0.0f, 0.0f);
                q = WithPadIcon(q, 21);
                pressedQuads.Add(q);
            }
        }

        device.BlendState = BlendState.NonPremultiplied;
        setupBg_.Flush(device, backgroundQuads, viewportW, viewportH, 1.0f);
        speedyblupi_.Flush(device, speedyQuads, viewportW, viewportH,
            anim.SpeedyOpacity);
        gear_.DrawMesh(device, gearMesh.Mesh, viewportW, viewportH, anim.GearOpacity);
        jauge_.Flush(device, sliderBarQuads, viewportW, viewportH, 1.0f);
        pad_.Flush(device, normalQuads, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressedQuads, viewportW, viewportH, kPausePressedAlpha);
        text_.Flush(device, labelQuads, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    public ResumeInput UpdateResume(MouseState mouse, int viewportW, int viewportH)
    {
        ResumeInput result = new();

        ScreenMetrics m = Metrics(viewportW, viewportH);
        float mouseX = (float)mouse.X;
        float mouseY = (float)mouse.Y;
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;

        bool overMenu = InRect(mouseX, mouseY, ResumeButtonRect(0, m));
        bool overContinue = InRect(mouseX, mouseY, ResumeButtonRect(1, m));

        if (mouseDown && !mouseWasDown_)
        {
            if (overMenu) activeControl_ = kResumeControlMenu;
            else if (overContinue) activeControl_ = kResumeControlContinue;
            else activeControl_ = -1;
        }

        if (!mouseDown && mouseWasDown_)
        {
            // Both buttons are now wired to real behavior (see
            // InputPad.hpp's UpdateResume() class comment -- Menu now
            // goes to Init, 2026-07-13, now that Init exists).
            if (activeControl_ == kResumeControlContinue) result.ContinuePressed = true;
            else if (activeControl_ == kResumeControlMenu) result.MenuPressed = true;
            activeControl_ = -1;
        }

        mouseWasDown_ = mouseDown;
        return result;
    }

    public void DrawResume(GraphicsDevice device, int viewportW, int viewportH, float phaseTimeSeconds, GamePhase fadeOutPhase = GamePhase.None)
    {
        if (!loaded_)
        {
            return;
        }

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        var refToScreenX = (float x) => { return offsetX + x * scale; };
        var refToScreenY = (float y) => { return y * scale; };
        ScreenMetrics m = Metrics(viewportW, viewportH);

        // Real background is pause.png -- the SAME image as Pause
        // (confirmed via `Game1.cpp`'s shared `case Phase::Pause: case
        // Phase::Resume:` background dispatch). Never fades.
        Quad background = new();
        background.X0 = refToScreenX(0.0f);
        background.Y0 = refToScreenY(0.0f);
        background.X1 = refToScreenX(kRefW);
        background.Y1 = refToScreenY(kRefH);
        background.U0 = 0.0f;
        background.V0 = 0.0f;
        background.U1 = 1.0f;
        background.V1 = 1.0f;
        List<Quad> backgroundQuads = [BackgroundBarsQuad(viewportW, viewportH), background];

        // Real: Resume's entry flourish/exit fade is bit-for-bit Pause's
        // own (confirmed via research) -- Resume->Play (Continue) never
        // actually reaches this as an exit fade at all (the real `-2`
        // mission sentinel bypasses the defer mechanism entirely, see
        // this method's own class comment), so in practice fadeOutPhase
        // here is only ever None or Init.
        var anim = ComputePauseResumeCharacterAnim(phaseTimeSeconds, fadeOutPhase);
        var charMesh = MakeTexturedMeshBuilder();
        if (anim.Visible)
        {
            AppendRotatedQuadUv(charMesh, anim.CenterX * scale, refToScreenY(anim.CenterY),
                anim.HalfW * scale, anim.HalfH * scale, anim.RotationDegrees, 0.0f, 0.0f, 1.0f, 1.0f);
        }

        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> normalQuads = [];
        List<Quad> pressedQuads = [];
        List<Quad> labelQuads = [];

        if (fadeOutPhase == GamePhase.None)
        {
            var appendButton = (Rect r, int icon, int controlId) =>
            {
                Quad q = new();
                q.X0 = r.X0;
                q.Y0 = r.Y0;
                q.X1 = r.X1;
                q.Y1 = r.Y1;
                q = WithPadIcon(q, icon);
                (activeControl_ == controlId ? pressedQuads : normalQuads).Add(q);
            };
            var appendLabel = (Rect r, string text) =>
            {
                float centerX = (r.X0 + r.X1) * 0.5f;
                float topY = r.Y1 + kPauseLabelYOffset * scale;
                AppendCenteredLabel(labelQuads, text, centerX, topY, scale);
            };

            appendButton(ResumeButtonRect(0, m), kIconPauseMenu, kResumeControlMenu);
            appendButton(ResumeButtonRect(1, m), kIconPauseContinue, kResumeControlContinue);
            appendLabel(ResumeButtonRect(0, m), Tr("Home"));
            appendLabel(ResumeButtonRect(1, m), Tr("Continue"));
        }

        device.BlendState = BlendState.NonPremultiplied;
        pauseBg_.Flush(device, backgroundQuads, viewportW, viewportH, 1.0f);
        if (!charMesh.Mesh.Empty)
        {
            blupiyoupie_.DrawMesh(device, charMesh.Mesh, viewportW, viewportH, anim.Opacity);
        }
        pad_.Flush(device, normalQuads, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressedQuads, viewportW, viewportH, kPausePressedAlpha);
        text_.Flush(device, labelQuads, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    // Hidden cheat menu (plan.md CHEAT-001..009, 2026-07-13), verified
    // directly against the real gesture-recognition/cheat-overlay code
    // (a dedicated research pass; several draft plan.md descriptions
    // this pass corrected, see InteractionSystem.hpp's own cheat
    // method comments for the per-cheat corrections). Two independent
    // pieces:
    //
    // (1) Gesture unlock: real is a 10-tap sequence
    // (`12,22,32,12,11,21,22,21,31,32`, `Game1.hpp`'s own
    // `cheatGesteLength=10` -- an earlier plan.md draft said 6, which
    // was wrong) over 6 real INVISIBLE zones in a 3-column x 2-row
    // grid spanning the top-left ~2/3 width x ~57% height of the
    // screen, active only during real `Phase::Play` (confirmed via
    // `InputPad.cpp`, pushed alongside PlayPause/Action/Jump). Any
    // wrong tap resets progress to 0; no timeout. UpdateCheatGesture()
    // should only be called while phase_==Play (the caller's
    // responsibility, matching the real gate) and returns true the
    // one frame the full sequence completes. Simplification: only
    // presses landing INSIDE one of the 6 zones are tracked at all
    // (advance or reset) -- the real source additionally resets
    // progress on ANY other button press too (D-pad/Jump/etc.); not
    // modeled, a minor forgiving deviation for this genuinely obscure
    // Easter-egg feature, not a functional loss (the exact real
    // sequence still unlocks it either way).
    //
    // (2) The cheat overlay itself: 9 real buttons (icon 0 -- the
    // D-pad ring icon, reused generically -- + a single-letter real
    // text label per button: D/B/S/E/R/T/C/T/G for cheats 1-9,
    // `Decor::GetCheatTinyText()` -- note cheats 6 and 8 share the
    // same real "T" label, Trial vs Treasure, a real ambiguity in the
    // original game, not a transcription error here). Real rects are
    // a row of nine 80x80 boxes in ABSOLUTE pixels at the literal
    // top-left, NOT scaled by drawBoundsHeight at all (`InputPad.cpp`
    // special-cases this range before the normal per-button switch --
    // a genuine real inconsistency vs. every other button in the
    // game) -- 9*80=720 exceeds even this engine's 640-wide
    // reference space, so (same "literal port doesn't fit" situation
    // as the Pause row) this class instead spans the full reference
    // width in 9 equal columns. No background swap in the real
    // source (renders as a transparent overlay atop whatever's
    // already on screen) and no confirmation -- pressing any of the 9
    // immediately closes the overlay and applies the effect (edge/
    // release-triggered here, matching every other non-Jump button in
    // this class, though that specific real detail -- press vs.
    // release -- was not independently re-confirmed for these 9).
    // Returns 1-9 for the cheat just released, 0 for none; the caller
    // owns the actual cheat effects (this class has no access to
    // InteractionSystem/BlupiController) and the "is the overlay
    // currently shown" bool (set true when UpdateCheatGesture()
    // returns true, false after DrawCheatMenu() stops being called).
    public bool UpdateCheatGesture(MouseState mouse, int viewportW, int viewportH)
    {
        if (!kCheatsEnabled || cheatEntryLocked_) return false;

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        float mouseRefX = ((float)mouse.X - offsetX) / scale;
        float mouseRefY = (float)mouse.Y / scale;
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;

        bool unlocked = false;
        if (mouseDown && !cheatMouseWasDown_)
        {
            int tappedZone = -1;
            if (mouseRefX >= 0.0f && mouseRefX < kGestureAreaW && mouseRefY >= 0.0f && mouseRefY < kGestureAreaH)
            {
                int col = (int)(mouseRefX / kGestureCellW) + 1;
                int row = (int)(mouseRefY / kGestureCellH) + 1;
                tappedZone = col * 10 + row;
            }
            if (tappedZone == kCheatGestureSequence[cheatGestureIndex_])
            {
                ++cheatGestureIndex_;
                if (cheatGestureIndex_ >= kCheatGestureLength)
                {
                    cheatGestureIndex_ = 0;
                    unlocked = true;
                }
            }
            else if (tappedZone != -1)
            {
                // Real behavior: any wrong tap resets progress to 0. A
                // press outside all 6 zones is simply ignored (see this
                // method's own class-comment for why) -- so this only
                // fires when a DIFFERENT one of the 6 zones was tapped.
                cheatGestureIndex_ = 0;
            }
        }

        cheatMouseWasDown_ = mouseDown;
        return unlocked;
    }

    public int UpdateCheatMenu(MouseState mouse, int viewportW, int viewportH)
    {
        if (!kCheatsEnabled || cheatEntryLocked_) return 0;

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        float mouseRefX = ((float)mouse.X - offsetX) / scale;
        float mouseRefY = (float)mouse.Y / scale;
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;

        bool overRow = mouseRefY >= 0.0f && mouseRefY < kCheatButtonH;
        int hoveredIndex = overRow ? (int)(mouseRefX / kCheatButtonW) : -1;
        bool overButton = overRow && hoveredIndex >= 0 && hoveredIndex < kCheatButtonCount;

        if (mouseDown && !cheatMouseWasDown_)
        {
            cheatActiveControl_ = overButton ? hoveredIndex : -1;
        }

        int pressedCheat = 0;
        if (!mouseDown && cheatMouseWasDown_)
        {
            if (cheatActiveControl_ >= 0)
            {
                pressedCheat = cheatActiveControl_ + 1;
            }
            cheatActiveControl_ = -1;
        }

        cheatMouseWasDown_ = mouseDown;
        return pressedCheat;
    }

    public static TypedCheatWord[] TypedCheatWords() => kCheatsEnabled ? kWords : [];

    private static readonly TypedCheatWord[] kWords =
    [
        new("opendoors", TypedCheat.OpenDoors, "Toggle open doors in every hub"),
        new("cleanall", TypedCheat.CleanAll, "Clear enemies and hazards"),
        new("megablupi", TypedCheat.MegaBlupi, "Toggle invincibility"),
        new("layegg", TypedCheat.LayEgg, "Set lives to nine"),
        new("killegg", TypedCheat.KillEgg, "No effect, as in the original"),
        new("funskate", TypedCheat.FunSkate, "Ride a skateboard"),
        new("givecopter", TypedCheat.GiveCopter, "Fly a helicopter"),
        new("jeepdrive", TypedCheat.JeepDrive, "Drive a jeep"),
        new("alltreasure", TypedCheat.AllTreasure, "Collect all remaining chests"),
        new("endgoal", TypedCheat.EndGoal, "Teleport to the exit (needs chests)"),
        new("showsecret", TypedCheat.ShowSecret, "Toggle visible flight barriers"),
        new("roundshield", TypedCheat.RoundShield, "Grant a temporary shield"),
        new("quicklollypop", TypedCheat.QuickLollipop, "Grant the lollipop power"),
        new("tenbombs", TypedCheat.TenBombs, "Give ten decoys"),
        new("birdlime", TypedCheat.BirdLime, "Give ten glue shots"),
        new("drivetank", TypedCheat.DriveTank, "Drive a tank"),
        new("powercharge", TypedCheat.PowerCharge, "Grant the cloud power"),
        new("hidedrink", TypedCheat.HideDrink, "Grant temporary invisibility"),
        new("iovercraft", TypedCheat.IOvercraft, "Ride an overcraft"),
        new("udynamite", TypedCheat.UDynamite, "Give one dynamite stick"),
        new("wellkeys", TypedCheat.WellKeys, "Give all three keys"),
        new("quick", TypedCheat.Quick, "Toggle F7/F8 speed shortcuts", CheatOrigin.MobileEggbert),
        new("ghost", TypedCheat.Ghost, "Toggle ghost mode (pass walls)", CheatOrigin.MobileEggbert),
        new("zoom", TypedCheat.Zoom, "Cycle chase-camera distance", CheatOrigin.MobileEggbert),
        new("help", TypedCheat.Help, "List cheats and explanations", CheatOrigin.GalaxyEggbert),
        new("cheats", TypedCheat.Help, "Same as help (Mobile Eggbert)", CheatOrigin.MobileEggbert),
        new("compass", TypedCheat.Compass, "Toggle distance + turn/height arrows", CheatOrigin.GalaxyEggbert),
        new("fairplay", TypedCheat.FairPlay, "Toggle cheat lock; clear active toggles", CheatOrigin.GalaxyEggbert),
        new("debug", TypedCheat.Debug, "Toggle runtime diagnostics panel", CheatOrigin.MobileEggbert),
        new("fps", TypedCheat.Fps, "Show or hide the frames per second", CheatOrigin.GalaxyEggbert),
        new("position", TypedCheat.Position, "Show or hide Blupi's position (x y z)", CheatOrigin.GalaxyEggbert),
        new("honest", TypedCheat.Honest, "Lock every cheat until the game quits", CheatOrigin.GalaxyEggbert),
        new("back", TypedCheat.Back, "Go back 5 seconds (again: further)", CheatOrigin.GalaxyEggbert),
        new("mark", TypedCheat.Mark, "Remember this moment in the world", CheatOrigin.GalaxyEggbert),
        new("recall", TypedCheat.Recall, "Return to the marked moment", CheatOrigin.GalaxyEggbert),
        new("photo", TypedCheat.Photo, "Toggle a world view without overlays", CheatOrigin.GalaxyEggbert),
        new("freeze", TypedCheat.Freeze, "Toggle frozen objects; Blupi still moves", CheatOrigin.GalaxyEggbert),
        new("freecam", TypedCheat.Freecam, "Fly: arrows turn/move, Ctrl up, Shift down; +photo", CheatOrigin.GalaxyEggbert),
        new("xray", TypedCheat.Xray, "Show pickups, exit and secret walls through walls", CheatOrigin.GalaxyEggbert),
        new("hitbox", TypedCheat.Hitbox, "Show collision boxes through walls", CheatOrigin.GalaxyEggbert),
        new("restart", TypedCheat.Restart, "Return to the start of this world", CheatOrigin.GalaxyEggbert),
        new("snap", TypedCheat.Snap, "Save a PNG in your screenshots folder", CheatOrigin.GalaxyEggbert),
        new("here", TypedCheat.Here, "Land below the free camera; end freecam", CheatOrigin.GalaxyEggbert),
        new("trail", TypedCheat.Trail, "Show the last ten seconds of your path", CheatOrigin.GalaxyEggbert),
        new("ids", TypedCheat.Ids, "Show nearby object indices and type IDs", CheatOrigin.GalaxyEggbert),
        new("sounds", TypedCheat.Sounds, "Show recent sound requests and outcomes", CheatOrigin.GalaxyEggbert),
        new("chunks", TypedCheat.Chunks, "Show terrain chunks; highlight recent rebuilds", CheatOrigin.GalaxyEggbert),
        new("step", TypedCheat.Step, "Hold the world; F2 runs one tick (held: 10/s)", CheatOrigin.GalaxyEggbert),
        new("practice", TypedCheat.Practice, "A death rewinds 5 s; no life is lost", CheatOrigin.GalaxyEggbert),
        new("replay", TypedCheat.Replay, "Watch the last 10 seconds again (a key skips)", CheatOrigin.GalaxyEggbert),
        new("warp", TypedCheat.Warp, "Go to any world (progress unchanged)", CheatOrigin.GalaxyEggbert),
        new("perf", TypedCheat.Perf, "Graph 4 s of frame times, updates and draws", CheatOrigin.GalaxyEggbert),
        new("cascades", TypedCheat.Cascades, "Tint the sun's shadow cascades (High, Ultra)", CheatOrigin.GalaxyEggbert),
        new("xnjttjpo", TypedCheat.XMission, "Edit this world in the 3D editor"),
    ];

    // A replay's (a resume reconstruction, a demo) or its end's: both locks exactly as recorded or saved.
    public void RestoreCheatEntryLock(bool locked, bool lockedForRun)
    {
        cheatEntryLockedForRun_ = lockedForRun;
        SetCheatEntryLocked(locked);
    }

    // "honest": locked for the rest of the run (the application's, every world after): no word is
    // taken any more, fairplay and honest among them, and SetCheatEntryLocked(false) keeps it locked.
    public void LockCheatEntryForRun()
    {
        cheatEntryLockedForRun_ = true;
        SetCheatEntryLocked(true);
    }

    public void SetCheatEntryLocked(bool locked)
    {
        cheatEntryLocked_ = locked || cheatEntryLockedForRun_;
        cheatGestureIndex_ = 0;
        cheatActiveControl_ = -1;
        cheatMouseWasDown_ = false;
    }

    // How many pages the cheats' help has, and the TypedCheatWords() indices on page @p page (in
    // the table's order), with that page's group (0 or 1, its title) in @p group.
    public static int CheatHelpPageCount(bool large)
    {
        if (!large) return 2;
        int[] groups = [0, 0];
        TypedCheatWord[] words = TypedCheatWords();
        int count = words.Length;
        for (int i = 0; i < count; ++i) ++groups[words[i].HelpPage()];
        var pagesOf = (int n) => { return Std.Max(1, (n + kLargeHelpRows - 1) / kLargeHelpRows); };
        return pagesOf(groups[0]) + pagesOf(groups[1]);
    }

    public static List<int> CheatHelpEntries(int page, bool large) => CheatHelpEntries(page, large, out _);

    public static List<int> CheatHelpEntries(int page, bool large, out int group)
    {
        TypedCheatWord[] words = TypedCheatWords();
        List<int>[] byGroup = [[], []];
        for (int i = 0; i < words.Length; ++i) byGroup[words[i].HelpPage()].Add(i);
        page = Std.Clamp(page, 0, CheatHelpPageCount(large) - 1);
        group = 0;
        if (!large)
        {
            group = page;
            return byGroup[page];
        }
        for (int g = 0; g < 2; ++g)
        {
            int pages = Std.Max(1, (byGroup[g].Count + kLargeHelpRows - 1) / kLargeHelpRows);
            if (page < pages)
            {
                group = g;
                return byGroup[g].Skip(page * kLargeHelpRows).Take(kLargeHelpRows).ToList();
            }
            page -= pages;
        }
        return [];
    }

    // The cheats' help (`help`) lists its words to click as well (the owner, 2026-11-14): the
    // index in TypedCheatWords() of the entry (its word and description) under (x, y) on help
    // page @p page as DrawControlsHelp() draws it, -1 off every entry. `help` and `cheats`
    // themselves are not offered, the list being already shown.
    public static int CheatHelpEntryAt(int page, float x, float y, int viewportW, int viewportH, bool large = false)
    {
        if (viewportW <= 0 || viewportH <= 0) return -1;
        // DrawControlsHelp()'s placement: the 640x480 reference scaled to fit, centred.
        float s = Std.Min((float)viewportW / kRefW, (float)viewportH / kRefH);
        x = (x - ((float)viewportW - kRefW * s) * 0.5f) / s;
        y = (y - ((float)viewportH - kRefH * s) * 0.5f) / s;
        TypedCheatWord[] words = TypedCheatWords();
        int count = words.Length;
        List<int> entries = CheatHelpEntries(page, large);
        var layout = LayoutCheatHelp((int)entries.Count, large);
        for (int i = 0; i < (int)entries.Count; ++i)
        {
            bool left = large || i < layout.PerColumn;
            // The word a little above its row's top, the description under it, to the next row.
            float top = layout.RowTop(i) - 3.0f;
            // One column with large text: the whole panel's width.
            float right = large ? 624.0f : left ? 331.0f : 624.0f;
            if (x >= (left ? 22.0f : 331.0f) && x < right && y >= top &&
                y < top + layout.RowHeight())
                return words[entries[i]].Cheat == TypedCheat.Help ? -1 : entries[i];
        }
        return -1;
    }

    // Each result is set for exactly the one call where its word was completed; always empty
    // outside Play.
    public TypedCheatResult UpdateTypedGhostCheat(KeyboardState keyboard, bool isPlayPhase, int orderedLetter = -1)
    {

        TypedCheatResult result = new();
        if (!isPlayPhase || !kCheatsEnabled)
        {
            return result;
        }
        bool completed = false;
        // A word clicked in the cheats' help (ChooseTypedCheat()), completed as a typed one would be.
        int chosen = Std.Exchange(ref chosenTypedCheat_, -1);
        if (chosen >= 0)
        {
            TypedCheatWord[] words = TypedCheatWords();
            int count = words.Length;
            if (chosen < count &&
                !(cheatEntryLocked_ && (cheatEntryLockedForRun_ || words[chosen].Cheat != TypedCheat.FairPlay)))
            {
                result.Cheat = words[chosen].Cheat;
                result.GhostTyped = result.Cheat == TypedCheat.Ghost;
                result.QuickTyped = result.Cheat == TypedCheat.Quick;
                typedCheatBuffer_ = "";
                typingCheat_ = false;
                completed = true;
            }
        }

        Keys[] kLetterKeys = [
            Keys.A, Keys.B, Keys.C, Keys.D, Keys.E, Keys.F, Keys.G, Keys.H,
        Keys.I, Keys.J, Keys.K, Keys.L, Keys.M, Keys.N, Keys.O, Keys.P,
        Keys.Q, Keys.R, Keys.S, Keys.T, Keys.U, Keys.V, Keys.W, Keys.X,
        Keys.Y, Keys.Z];

        typedIdleSeconds_ += 1.0f / 60.0f;
        // Preserve the reference's rolling cheat buffer even when the player types slowly.
        if (typedIdleSeconds_ > 1.2f) typingCheat_ = false;

        for (int li = 0; li < 26; ++li)
        {
            bool down = keyboard.IsKeyDown(kLetterKeys[li]);
            if (!down) suppressedGameplayLetters_ &= ~(1u << li);
            // Text events preserve short presses and their order between rendered frames.
            // -1 keeps the snapshot path for autoplay and devices without text input;
            // 0 means text input is active but no new letter arrived this tick.
            if (orderedLetter >= 0 ? orderedLetter == 'a' + li : down && !letterKeyWasDown_[li])
            {
                typedCheatBuffer_ += (char)('a' + li);
                typedIdleSeconds_ = 0;
                if (typedCheatBuffer_.Length > 32)
                {
                    typedCheatBuffer_ = typedCheatBuffer_.Substring(typedCheatBuffer_.Length - 32);
                }
                TypedCheatWord[] words = TypedCheatWords();
                int count = words.Length;
                // The longest word the buffer ends with, should one word end in another.
                int matched = -1;
                for (int ci = 0; ci < count; ++ci)
                {
                    if (cheatEntryLocked_ && (cheatEntryLockedForRun_ || words[ci].Cheat != TypedCheat.FairPlay)) continue;
                    string name = words[ci].Word;
                    if (typedCheatBuffer_.Length >= name.Length &&
                        typedCheatBuffer_.EndsWith(name, StringComparison.Ordinal) &&
                        (matched < 0 || name.Length > words[matched].Word.Length))
                        matched = ci;
                }
                if (matched >= 0)
                {
                    result.Cheat = words[matched].Cheat;
                    completed = true;
                    result.GhostTyped = result.Cheat == TypedCheat.Ghost;
                    result.QuickTyped = result.Cheat == TypedCheat.Quick;
                    // The original clears the buffer after every word; after "quick" that made
                    // "quicklollypop" impossible to type in the port's MODERN build (its first
                    // five letters fire "quick"). Kept here so both words work.
                    if (result.Cheat != TypedCheat.Quick)
                    {
                        typedCheatBuffer_ = "";
                    }
                }
                typingCheat_ = false;
                for (int ci = 0; ci < count; ++ci)
                {
                    string word = words[ci].Word;
                    var max = Std.Min(word.Length - 1, typedCheatBuffer_.Length);
                    for (int length = 2; length <= max; ++length)
                        if (typedCheatBuffer_.EndsWith(word[..length], StringComparison.Ordinal))
                        typingCheat_ = true;
                }
            }
            letterKeyWasDown_[li] = down;
        }
        if (typingCheat_ || completed)
            for (int i = 0; i < 26; ++i)
            if (keyboard.IsKeyDown(kLetterKeys[i])) suppressedGameplayLetters_ |= 1u << i;
        return result;
    }

    public KeyboardState FilterGameplayKeyboard(KeyboardState keyboard)
    {

        if (!kCheatsEnabled || suppressedGameplayLetters_ == 0) return keyboard;
        var pressed = keyboard.GetPressedKeys();
        HashSet<Keys> keys = [.. pressed];
        for (int i = 0; i < 26; ++i)
            if ((suppressedGameplayLetters_ & (1u << i)) != 0) keys.Remove((Keys)((int)Keys.A + i));
        return new KeyboardState([.. keys]);
    }

    public void DrawCheatMenu(GraphicsDevice device, int viewportW, int viewportH)
    {
        if (!loaded_ || !kCheatsEnabled)
        {
            return;
        }

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        var refToScreenX = (float x) => { return offsetX + x * scale; };
        var refToScreenY = (float y) => { return y * scale; };

        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> normalQuads = [];
        List<Quad> pressedQuads = [];
        List<Quad> labelQuads = [];

        for (int i = 0; i < kCheatButtonCount; ++i)
        {
            float x0 = (float)i * kCheatButtonW;
            float x1 = x0 + kCheatButtonW;
            Quad q = new();
            q.X0 = refToScreenX(x0);
            q.Y0 = refToScreenY(0.0f);
            q.X1 = refToScreenX(x1);
            q.Y1 = refToScreenY(kCheatButtonH);
            q = WithPadIcon(q, kIconDPadRing);
            (cheatActiveControl_ == i ? pressedQuads : normalQuads).Add(q);

            AppendCenteredLabel(labelQuads, kCheatLetters[i], refToScreenX((x0 + x1) * 0.5f),
                refToScreenY(kCheatButtonH + kCheatLabelYOffset), scale);
        }

        device.BlendState = BlendState.NonPremultiplied;
        pad_.Flush(device, normalQuads, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressedQuads, viewportW, viewportH, kPausePressedAlpha);
        text_.Flush(device, labelQuads, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    // The goodbye on quitting (2026-11-10, the owner: as Speedy Blupi's edition says goodbye,
    // WM_PHASE_BYE): two lines at the top, two at the bottom over the title scene (without it
    // over the logo), until a key, a click, a button or a touch closes the game.
    public void DrawGoodbye(GraphicsDevice device, int viewportW, int viewportH, float seconds, bool overTitleScene)
    {
        if (!loaded_)
        {
            return;
        }
        float scale = (float)viewportH / kRefH;
        float w = (float)viewportW;
        float h = (float)viewportH;
        // As Speedy Blupi's goodbye (CEvent::DrawButtons, WM_PHASE_BYE: two lines at its top, two at
        // its bottom), in Galaxy Eggbert's own words.
        string[] kTop = [TrMark("Thank you for playing Galaxy Eggbert!"),
            TrMark("We hope Blupi's galaxy was as much fun to play as to build.")];
        string[] kBottom = [TrMark("Speedy Blupi and Speedy Eggbert: original games by EPSITEC SA"),
        "Galaxy Eggbert: galaxyeggbert.com"];
        List<Quad> panelQuads = [], labelQuads = [], faintQuads = [];
        var panel = (float y0, float y1) => {
            Quad q = new(w * 0.5f - 330.0f * scale, y0, w * 0.5f + 330.0f * scale, y1, 0.0f, 0.0f, 0.0f, 0.0f);
            q = WithPadIcon(q, kInitPanelIcon);
            for (int layer = 0; layer < 2; ++layer) panelQuads.Add(q);
        };
        // The top lines in the band of sky under the title's letters (where Loading stands).
        float top = h * 0.37f;
        panel(top, top + 96.0f * scale); // the third line: how to leave
        panel(h - 78.0f * scale, h - 10.0f * scale);
        // A line no wider than the panel (a translation can be longer than the English).
        var centred = (List<Quad> quads, string text, float lineTop) => {
            float room = 640.0f * scale;
            float width = TextMetrics.Width(text) * kPauseLabelScale * scale;
            AppendCenteredLabel(quads, text, w * 0.5f, lineTop, width > room ? scale * room / width : scale);
        };
        for (int i = 0; i < 2; ++i)
        {
            centred(labelQuads, Tr(kTop[i]), top + (8.0f + 28.0f * (float)i) * scale);
            centred(labelQuads, Tr(kBottom[i]), h - (70.0f - 28.0f * (float)i) * scale);
        }
        // After a moment, how to leave (the original waited for the same), the text being dark on the panel.
        if (seconds > 1.5f)
            centred(faintQuads, Tr("A key, a click or a button closes the game."), top + 64.0f * scale);
        device.BlendState = BlendState.NonPremultiplied;
        if (!overTitleScene)
        {
            float logoW = 640.0f * scale, logoH = 160.0f * scale;
            List<Quad> logo = [new Quad((w - logoW) * 0.5f, h * 0.06f, (w + logoW) * 0.5f, h * 0.06f + logoH,
                    0.0f, 0.0f, 1.0f, 1.0f)];
            speedyblupi_.Flush(device, logo, viewportW, viewportH, 1.0f);
        }
        pad_.Flush(device, panelQuads, viewportW, viewportH, kInitPanelOpacity);
        text_.Flush(device, labelQuads, viewportW, viewportH, 1.0f);
        text_.Flush(device, faintQuads, viewportW, viewportH, 0.7f);
        device.BlendState = BlendState.Opaque;
    }

    // Wait phase (plan.md MENU-001..005), verified directly against
    // `Game1.cpp`'s real `Phase::First -> Wait` transition (a
    // dedicated research pass): real wait.png background (confirmed
    // 640x480) + a real jauge.png progress gauge at real position
    // (196,426), zoom 2.0, mode Yellow -- the fill level (0-100) comes
    // from the real NON-LINEAR `waitTable` lookup curve (`Game1.hpp`),
    // not a linear ramp, ported verbatim (see this class's .cpp
    // constants). Real minimum duration is a FIXED 5.0s wall-clock
    // cosmetic timer, completely decoupled from actual asset loading
    // (confirmed via research) -- this engine already loads
    // everything synchronously in `LoadContent()`, matching the real
    // source's own synchronous `First`->`Wait` transition, so the
    // gauge fill here is purely cosmetic too. The caller owns the
    // actual phase-transition timing (checking phaseTimeSeconds >=
    // 5.0f and moving to Init/Resume) -- this just draws.
    // Galaxy's own loading screen (OR-0009, 2026-11-02): drawn over the 3D title scene
    // (title.vwr, whose tile letters are the title) instead of Mobile Eggbert's wait.png --
    // "Loading" and the gauge (the same waitTable fill) on a menu panel between the letters
    // and Blupi. @p overTitleScene false (2026-11-10, the owner: Mobile Eggbert's loading screen
    // showed for a second at every start): before the scene is up, or without it, the Galaxy
    // Eggbert logo stands where its letters would. DrawWait() is no longer drawn at start.
    // Non-negative replayProgress fills the gauge directly (0..1); the default keeps Wait's curve.
    // A rewind in play (back, recall, restart; the owner, 2026-11-14): "Loading.." on a white
    // see-through panel in the middle, over the picture that stays up while it replays.
    public void DrawRewindLoading(GraphicsDevice device, int viewportW, int viewportH)
    {
        if (!loaded_ || viewportW <= 0 || viewportH <= 0) return;
        float scale = (float)viewportH / kRefH;
        float cx = (float)viewportW * 0.5f, cy = (float)viewportH * 0.5f;
        string label = Tr("Loading") + "..";
        float textW = TextMetrics.Width(label) * kPauseLabelScale * scale;
        float textH = kGlyphCellPx * kPauseLabelScale * scale;
        // The training hint's panel (pad.png's panel cell at full opacity): white, see-through.
        Quad panel = new(cx - textW * 0.5f - 24.0f * scale, cy - textH * 0.5f - 8.0f * scale,
            cx + textW * 0.5f + 24.0f * scale, cy + textH * 0.5f + 8.0f * scale, 0.0f, 0.0f, 0.0f, 0.0f);
        panel = WithPadIcon(panel, kInitPanelIcon);
        List<Quad> labelQuads = [];
        AppendCenteredLabel(labelQuads, label, cx, cy - textH * 0.5f, scale);
        device.BlendState = BlendState.NonPremultiplied;
        pad_.Flush(device, [panel], viewportW, viewportH, 1.0f);
        text_.Flush(device, labelQuads, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    public void DrawGalaxyLoading(GraphicsDevice device, int viewportW, int viewportH, float phaseTimeSeconds, bool overTitleScene = true, float replayProgress = -1.0f)
    {
        if (!loaded_)
        {
            return;
        }
        float scale = (float)viewportH / kRefH;
        float w = (float)viewportW;
        float h = (float)viewportH;

        // The scene's own tile letters are the title; "Loading" and the gauge sit on one of the
        // menu's translucent panels in the band of sky between them and Blupi.
        List<Quad> labelQuads = [];
        int dots = (int)(phaseTimeSeconds * 3.0f) % 4;
        AppendCenteredLabel(labelQuads, Tr("Loading") + new string('.', dots),
            w * 0.5f, h * 0.43f, scale);

        // The gauge, centred under it, filled as Wait's (the original's waitTable curve).
        float progress = Std.Clamp(phaseTimeSeconds / kWaitDurationSeconds, 0.0f, 1.0f);
        int level = 100;
        foreach (var entry in kWaitTable)
        {
            if (progress <= entry.Threshold)
            {
                level = entry.Level;
                break;
            }
        }
        if (replayProgress >= 0.0f)
            level = (int)(Std.Clamp(replayProgress, 0.0f, 1.0f) * 100.0f);
        int filledWidth = level * 114 / 100;
        float jaugeSheetW = jauge_.Width;
        float jaugeSheetH = jauge_.Height;
        float gaugeW = kJaugeCellW * kJaugeZoom * scale;
        float gaugeH = kJaugeCellH * kJaugeZoom * scale;
        float x0 = (w - gaugeW) * 0.5f;
        float y0 = h * 0.51f;
        List<Quad> panelQuads = [];
        {
            Quad q = new(x0 - 24.0f * scale, h * 0.40f, x0 + gaugeW + 24.0f * scale, y0 + gaugeH + 14.0f * scale,
                0.0f, 0.0f, 0.0f, 0.0f);
            q = WithPadIcon(q, kInitPanelIcon);
            panelQuads.Add(q);
        }
        List<Quad> jaugeQuads = [];
        {
            Quad q = new();
            q.X0 = x0;
            q.Y0 = y0;
            q.X1 = x0 + gaugeW;
            q.Y1 = y0 + gaugeH;
            q.U0 = 0.0f;
            q.V0 = 0.0f;
            q.U1 = kJaugeCellW / jaugeSheetW;
            q.V1 = kJaugeCellH / jaugeSheetH;
            jaugeQuads.Add(q);
        }
        if (filledWidth > 0)
        {
            float fillW = 6.0f + (float)filledWidth;
            Quad q = new();
            q.X0 = x0;
            q.Y0 = y0;
            q.X1 = x0 + fillW * kJaugeZoom * scale;
            q.Y1 = y0 + gaugeH;
            q.U0 = 0.0f;
            q.V0 = (kJaugeCellH * (float)kJaugeModeYellow) / jaugeSheetH;
            q.U1 = fillW / jaugeSheetW;
            q.V1 = (kJaugeCellH * (float)(kJaugeModeYellow + 1)) / jaugeSheetH;
            jaugeQuads.Add(q);
        }

        device.BlendState = BlendState.NonPremultiplied;
        if (!overTitleScene)
        {
            // No scene behind yet: the Galaxy Eggbert logo (640 x 160) on the dark of the cleared screen.
            float logoW = 640.0f * scale, logoH = 160.0f * scale;
            List<Quad> logo = [new Quad((w - logoW) * 0.5f, h * 0.06f, (w + logoW) * 0.5f, h * 0.06f + logoH,
                    0.0f, 0.0f, 1.0f, 1.0f)];
            speedyblupi_.Flush(device, logo, viewportW, viewportH, 1.0f);
        }
        pad_.Flush(device, panelQuads, viewportW, viewportH, kInitPanelOpacity);
        text_.Flush(device, labelQuads, viewportW, viewportH, 1.0f);
        jauge_.Flush(device, jaugeQuads, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    public void DrawWait(GraphicsDevice device, int viewportW, int viewportH, float phaseTimeSeconds)
    {
        if (!loaded_)
        {
            return;
        }

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        var refToScreenX = (float x) => { return offsetX + x * scale; };
        var refToScreenY = (float y) => { return y * scale; };

        Quad background = new();
        background.X0 = refToScreenX(0.0f);
        background.Y0 = refToScreenY(0.0f);
        background.X1 = refToScreenX(kRefW);
        background.Y1 = refToScreenY(kRefH);
        background.U0 = 0.0f;
        background.V0 = 0.0f;
        background.U1 = 1.0f;
        background.V1 = 1.0f;
        List<Quad> backgroundQuads = [BackgroundBarsQuad(viewportW, viewportH), background];

        // Real non-linear waitTable lookup, not a linear ramp -- see this
        // file's own kWaitTable comment.
        float progress = Std.Clamp(phaseTimeSeconds / kWaitDurationSeconds, 0.0f, 1.0f);
        int level = 100;
        foreach (var entry in kWaitTable)
        {
            if (progress <= entry.Threshold)
            {
                level = entry.Level;
                break;
            }
        }
        int filledWidth = level * 114 / 100;

        float jaugeSheetW = jauge_.Width;
        float jaugeSheetH = jauge_.Height;
        List<Quad> jaugeQuads = [];
        {
            // Row 0: always-visible empty-gauge background.
            Quad q = new();
            q.X0 = refToScreenX(kJaugePosX);
            q.Y0 = refToScreenY(kJaugePosY);
            q.X1 = refToScreenX(kJaugePosX + kJaugeCellW * kJaugeZoom);
            q.Y1 = refToScreenY(kJaugePosY + kJaugeCellH * kJaugeZoom);
            q.U0 = 0.0f;
            q.V0 = 0.0f;
            q.U1 = kJaugeCellW / jaugeSheetW;
            q.V1 = kJaugeCellH / jaugeSheetH;
            jaugeQuads.Add(q);
        }
        if (filledWidth > 0)
        {
            float fillW = 6.0f + (float)filledWidth;
            Quad q = new();
            q.X0 = refToScreenX(kJaugePosX);
            q.Y0 = refToScreenY(kJaugePosY);
            q.X1 = refToScreenX(kJaugePosX + fillW * kJaugeZoom);
            q.Y1 = refToScreenY(kJaugePosY + kJaugeCellH * kJaugeZoom);
            q.U0 = 0.0f;
            q.V0 = (kJaugeCellH * (float)kJaugeModeYellow) / jaugeSheetH;
            q.U1 = fillW / jaugeSheetW;
            q.V1 = (kJaugeCellH * (float)(kJaugeModeYellow + 1)) / jaugeSheetH;
            jaugeQuads.Add(q);
        }

        device.BlendState = BlendState.NonPremultiplied;
        waitBg_.Flush(device, backgroundQuads, viewportW, viewportH, 1.0f);
        jauge_.Flush(device, jaugeQuads, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }

    public InitInput UpdateInit(MouseState mouse, int viewportW, int viewportH)
    {
        InitInput result = new();

        InitLayout layout = ComputeInitLayout(viewportW, viewportH);
        float mouseX = (float)mouse.X;
        float mouseY = (float)mouse.Y;
        bool mouseDown = mouse.LeftButton == ButtonState.Pressed;

        bool overGamerA = InRect(mouseX, mouseY, layout.Gamer[0]);
        bool overGamerB = InRect(mouseX, mouseY, layout.Gamer[1]);
        bool overGamerC = InRect(mouseX, mouseY, layout.Gamer[2]);
        bool overSetup = InRect(mouseX, mouseY, layout.Setup);
        bool overPlay = InRect(mouseX, mouseY, layout.Play);
        bool overEditor = InRect(mouseX, mouseY, layout.Editor);
        bool overExit = InRect(mouseX, mouseY, layout.Exit);
        bool overFullscreen = fullscreenShown_ && InRect(mouseX, mouseY, layout.Fullscreen);
        bool overHelp = InRect(mouseX, mouseY, layout.Help);
        bool overDemo = InRect(mouseX, mouseY, layout.Demo);
        bool overGalaxy = InRect(mouseX, mouseY, layout.Galaxy);
        bool overDemos = InRect(mouseX, mouseY, layout.Demos);
        bool overMultiplayer = multiplayerShown_ && InRect(mouseX, mouseY, layout.Multiplayer);
        bool overLanguage = InRect(mouseX, mouseY, layout.Language);

        if (mouseDown && !mouseWasDown_)
        {
            if (overGamerA) activeControl_ = kInitControlGamerA;
            else if (overGamerB) activeControl_ = kInitControlGamerB;
            else if (overGamerC) activeControl_ = kInitControlGamerC;
            else if (overSetup) activeControl_ = kInitControlSetup;
            else if (overPlay) activeControl_ = kInitControlPlay;
            else if (overEditor) activeControl_ = kInitControlEditor;
            else if (overExit) activeControl_ = kInitControlExit;
            else if (overFullscreen) activeControl_ = kInitControlFullscreen;
            else if (overHelp) activeControl_ = kInitControlHelp;
            else if (overDemo) activeControl_ = kInitControlDemo;
            else if (overGalaxy) activeControl_ = kInitControlGalaxy;
            else if (overDemos) activeControl_ = kInitControlDemos;
            else if (overMultiplayer) activeControl_ = kInitControlMultiplayer;
            else if (overLanguage) activeControl_ = kInitControlLanguage;
            else activeControl_ = -1;
        }

        if (!mouseDown && mouseWasDown_)
        {
            // Real edge/release-triggered semantics, same as every other
            // non-Jump button in this class.
            switch (activeControl_)
            {
                case kInitControlGamerA: result.GamerSelected = 0; break;
                case kInitControlGamerB: result.GamerSelected = 1; break;
                case kInitControlGamerC: result.GamerSelected = 2; break;
                case kInitControlSetup: result.SetupPressed = true; break;
                case kInitControlPlay: result.PlayPressed = true; break;
                case kInitControlEditor: result.EditorPressed = true; break;
                case kInitControlExit: result.ExitPressed = true; break;
                case kInitControlFullscreen: result.FullscreenPressed = overFullscreen; break;
                case kInitControlHelp: result.HelpPressed = overHelp; break;
                case kInitControlDemo: result.DemoPressed = overDemo; break;
                case kInitControlGalaxy: result.GalaxyPressed = overGalaxy; break;
                case kInitControlDemos: result.DemosPressed = overDemos; break;
                case kInitControlMultiplayer: result.MultiplayerPressed = overMultiplayer; break;
                case kInitControlLanguage: result.LanguagePressed = overLanguage; break;
                default: break;
            }
            activeControl_ = -1;
        }

        mouseWasDown_ = mouseDown;
        return result;
    }

    public void DrawInit(GraphicsDevice device, int viewportW, int viewportH, float phaseTimeSeconds, int selectedGamer, InitGamerInfo[] gamers, GamePhase fadeOutPhase = GamePhase.None, bool overTitleScene = false, bool fullscreen = false, string versionText = "", string buildText = "")
    {
        if (!loaded_)
        {
            return;
        }

        float scale = (float)viewportH / kRefH;
        float offsetX = ((float)viewportW - kRefW * scale) * 0.5f;
        var refToScreenX = (float x) => { return offsetX + x * scale; };
        var refToScreenY = (float y) => { return y * scale; };

        Quad background = new();
        background.X0 = refToScreenX(0.0f);
        background.Y0 = refToScreenY(0.0f);
        background.X1 = refToScreenX(kRefW);
        background.Y1 = refToScreenY(kRefH);
        background.U0 = 0.0f;
        background.V0 = 0.0f;
        background.U1 = 1.0f;
        background.V1 = 1.0f;
        List<Quad> backgroundQuads = [BackgroundBarsQuad(viewportW, viewportH), background];

        float t = Std.Min(phaseTimeSeconds / kInitEntryDurationSeconds, 1.0f);
        float charW = blupiyoupie_.Width;
        float charH = blupiyoupie_.Height;

        float titleLeft = kInitTitleLeft, titleRight = kInitTitleRight, titleTop, titleBottom;
        float titleOpacity = 1.0f;
        float charHalfW, charHalfH, charOpacity, charRotation = 0.0f;

        if (fadeOutPhase == GamePhase.None)
        {
            // Real title-logo entry: vertical ease-out slide-down from
            // above the screen, Left/Right fixed.
            float titleNum = 1.0f - (1.0f - t) * (1.0f - t);
            titleTop = -160.0f + 160.0f * titleNum;
            titleBottom = 160.0f * titleNum;

            // Real blupiyoupie entry: scale 50%->100%, fade 0.25->1.0, no
            // rotation.
            float charNum = 0.5f + t * 0.5f;
            charOpacity = Std.Min(charNum * charNum, 1.0f);
            charHalfW = (charW * 0.5f) * charNum;
            charHalfH = (charH * 0.5f) * charNum;
        }
        else if (fadeOutPhase == GamePhase.Play)
        {
            // Real exit-to-Play: title reverses at 2x speed (already
            // off-screen again by 0.5s, keeps going); blupiyoupie blows up
            // to 11x while linearly fading out, no rotation -- same idiom
            // as Pause->Play, just at Init's own (468,280).
            float num = 1.0f - 2.0f * t;
            titleTop = -160.0f + 160.0f * num;
            titleBottom = 160.0f * num;

            float charNum = 1.0f + t * 10.0f;
            charHalfW = (charW * 0.5f) * charNum;
            charHalfH = (charH * 0.5f) * charNum;
            charOpacity = 1.0f - t;
        }
        else
        {
            // Real exit-to-MainSetup: title slides back off to the right
            // while fading (`num=(1-t)^2`); blupiyoupie stays FIXED size/
            // position and just fades out -- confirmed via research NO
            // zoom happens here despite an earlier doc-comment claiming
            // one.
            float num = (1.0f - t) * (1.0f - t);
            titleLeft = 720.0f - 640.0f * num;
            titleRight = 1360.0f - 640.0f * num;
            titleTop = 0.0f;
            titleBottom = 160.0f;
            titleOpacity = num * num;

            charHalfW = charW * 0.5f;
            charHalfH = charH * 0.5f;
            charOpacity = (1.0f - t) * (1.0f - t);
        }

        // Real Pixmap::DrawIcon() scales its rect by the zoom but does not
        // add the 640x480 image's origin (only text does): the title's 80-720
        // and the character's centre 468 are screen pixels, so screenX() here,
        // not refToScreenX() (they stood 80 pixels too far right on an
        // 800-wide window until 2026-10-25).
        var screenX = (float x) => { return x * scale; };
        Quad titleQuad = new();
        titleQuad.X0 = screenX(titleLeft);
        titleQuad.Y0 = refToScreenY(titleTop);
        titleQuad.X1 = screenX(titleRight);
        titleQuad.Y1 = refToScreenY(titleBottom);
        titleQuad.U0 = 0.0f;
        titleQuad.V0 = 0.0f;
        titleQuad.U1 = 1.0f;
        titleQuad.V1 = 1.0f;
        List<Quad> titleQuads = [titleQuad];

        var charMesh = MakeTexturedMeshBuilder();
        if (charHalfW > 0.0f && charHalfH > 0.0f)
        {
            AppendRotatedQuadUv(charMesh,
                screenX(kInitCharacterCenterX), refToScreenY(kInitCharacterCenterY),
                charHalfW * scale, charHalfH * scale, charRotation, 0.0f, 0.0f, 1.0f, 1.0f);
        }

        float padSheetW = pad_.Width;
        float padSheetH = pad_.Height;
        List<Quad> normalQuads = [];
        List<Quad> pressedQuads = [];
        List<Quad> labelQuads = [];
        List<Quad> panelQuads = [];

        List<Quad> editorIconQuads = [];
        List<Quad> flagQuads = [];

        // Real: buttons are hidden entirely while an exit fade is active.
        if (fadeOutPhase == GamePhase.None)
        {
            InitLayout layout = ComputeInitLayout(viewportW, viewportH);
            float s = layout.Scale;
            var appendIconQuad = (List<Quad> bucket, Rect r, int icon) =>
            {
                Quad q = new(r.X0, r.Y0, r.X1, r.Y1, 0.0f, 0.0f, 0.0f, 0.0f);
                q = WithPadIcon(q, icon);
                bucket.Add(q);
            };
            foreach (Rect r in (Rect[])[layout.LeftPanel, layout.RightPanel])
            {
                appendIconQuad(panelQuads, r, kInitPanelIcon);
            }

            var appendGamerRow = (int gamer, int control, int iconOff, int iconSel, char letter) =>
            {
                Rect r = layout.Gamer[gamer];
                appendIconQuad(activeControl_ == control ? pressedQuads : normalQuads, r,
                    selectedGamer == gamer ? iconSel : iconOff);

                float textLeft = r.X1 + kGamerTextXOffset * s;
                InitGamerInfo info = gamers[(int)gamer];
                // The player's nickname in place of "Player A" (a Galaxy addition, 2026-11-11).
                string title = info.Nickname.Length == 0 ? TrFormat("Player {0}", char.ToString(letter)) : info.Nickname;
                AppendGamerLabel(labelQuads, title, textLeft, r.Y0 + kGamerTitleYOffset * s, kGamerTitleScale, s);
                AppendGamerLabel(labelQuads, TrFormat("Main gates : {0}/12", Std.ToString(info.MainGates)), textLeft,
                    r.Y0 + kGamerMDoorsYOffset * s, kGamerBodyScale, s);
                AppendGamerLabel(labelQuads, TrFormat("Secondary gates : {0}/52", Std.ToString(info.SecondaryGates)),
                    textLeft, r.Y0 + kGamerSDoorsYOffset * s, kGamerBodyScale, s);
                string blupi = TrFormat("Blupi : {0}", Std.ToString(info.Lives));
                AppendGamerLabel(labelQuads, blupi, textLeft, r.Y0 + kGamerLivesYOffset * s, kGamerBodyScale, s);
                if (info.GalaxyGates >= 0)
                {
                    // Right-aligned in the panel, smaller when it would reach the Blupi count.
                    string gates = TrCount(" : {0} gate", " : {0} gates", info.GalaxyGates, Std.ToString(info.GalaxyGates));
                    string named = info.GalaxyName.Length == 0 ? Tr("Galaxy") : info.GalaxyName;
                    float right = layout.LeftPanel.X1 - 8.0f * s;
                    float room = right - (textLeft + (TextMetrics.Width(blupi) * kGamerBodyScale + 10.0f) * s);
                    // A long name is cut ("...") where even the smallest letters would reach Blupi's count.
                    bool cut = false;
                    while (named.Length > 1 && TextMetrics.Width(named + (cut ? "..." : "") + gates) * 0.3f * s > room)
                    {
                        TextMetrics.PopBack(named);
                        cut = true;
                    }
                    string galaxy = named + (cut ? "..." : "") + gates;
                    float scale = Std.Max(0.3f, Std.Min(kGamerBodyScale, room / (TextMetrics.Width(galaxy) * s)));
                    AppendGamerLabel(labelQuads, galaxy, right - TextMetrics.Width(galaxy) * scale * s,
                        r.Y0 + (kGamerLivesYOffset + (kGamerBodyScale - scale) * 16.0f) * s, scale, s);
                }
            };
            appendGamerRow(0, kInitControlGamerA, kIconInitGamerAOff, kIconInitGamerASel, 'A');
            appendGamerRow(1, kInitControlGamerB, kIconInitGamerBOff, kIconInitGamerBSel, 'B');
            appendGamerRow(2, kInitControlGamerC, kIconInitGamerCOff, kIconInitGamerCSel, 'C');

            appendIconQuad(activeControl_ == kInitControlSetup ? pressedQuads : normalQuads, layout.Setup,
                kIconInitSetup);
            appendIconQuad(activeControl_ == kInitControlPlay ? pressedQuads : normalQuads, layout.Play,
                kIconInitPlay);
            appendIconQuad(activeControl_ == kInitControlEditor ? pressedQuads : normalQuads, layout.Editor,
                kIconInitEditorFace);
            // A blank face's label, smaller when a translation is wider than the face.
            var faceLabel = (Rect r, string text, float labelScale, float lift) => {
                float room = r.X1 - r.X0 - 10.0f * s;
                float width = TextMetrics.Width(text) * kPauseLabelScale * labelScale;
                float fitted = width > room ? labelScale * room / width : labelScale;
                AppendCenteredLabel(labelQuads, text, (r.X0 + r.X1) * 0.5f,
                    (r.Y0 + r.Y1) * 0.5f - lift * s * fitted / labelScale, fitted);
            };
            appendIconQuad(activeControl_ == kInitControlHelp ? pressedQuads : normalQuads,layout.Help,21);
            faceLabel(layout.Help, Tr("Help"), s, 12.0f);
            if (fullscreenShown_)
            {
                appendIconQuad(activeControl_ == kInitControlFullscreen ? pressedQuads : normalQuads, layout.Fullscreen, 21);
                faceLabel(layout.Fullscreen, fullscreen ? Tr("Window") : Tr("Fullscreen"), s, 12.0f);
            }
            // The language's flag on the blank face (its code when the flags are missing).
            appendIconQuad(activeControl_ == kInitControlLanguage ? pressedQuads : normalQuads, layout.Language, 21);
            if (flags_ != null)
            {
                int index = 0;
                while (index < Localization.kLanguageCount && kLanguages[index] != CurrentLanguage()) ++index;
                float cells = (float)(Localization.kLanguageCount);
                Rect r = layout.Language;
                float fw = 34.0f * s, fh = fw * 2.0f / 3.0f;
                Quad flag = new();
                flag.X0 = (r.X0 + r.X1) * 0.5f - fw * 0.5f;
                flag.Y0 = (r.Y0 + r.Y1) * 0.5f - fh * 0.5f - 2.0f * s;
                flag.X1 = flag.X0 + fw;
                flag.Y1 = flag.Y0 + fh;
                var uv = TextMetrics.AtlasCellUv((int)index, (int)(Localization.kLanguageCount),
                    flags_.Width / cells, flags_.Height,
                    flags_.Width, flags_.Height, flags_.Scale);
                flag.U0 = uv.U0;
                flag.V0 = uv.V0;
                flag.U1 = uv.U1;
                flag.V1 = uv.V1;
                flagQuads.Add(flag);
            }
            else
            {
                string code = Localization.LanguageCode(Localization.CurrentLanguage());
                code = code.ToUpperInvariant();
                faceLabel(layout.Language, code, s, 12.0f);
            }
            appendIconQuad(activeControl_ == kInitControlExit ? pressedQuads : normalQuads, layout.Exit, 21);
            faceLabel(layout.Exit, Tr("Exit"), s, 12.0f);
            appendIconQuad(activeControl_ == kInitControlDemo ? pressedQuads : normalQuads, layout.Demo, 21);
            faceLabel(layout.Demo, Tr("Demo"), s, 12.0f);
            appendIconQuad(activeControl_ == kInitControlGalaxy ? pressedQuads : normalQuads, layout.Galaxy, 21);
            faceLabel(layout.Galaxy, Tr("Galaxy"), s, 12.0f);
            appendIconQuad(activeControl_ == kInitControlDemos ? pressedQuads : normalQuads, layout.Demos, 21);
            faceLabel(layout.Demos, Tr("Demos"), s, 12.0f);
            if (multiplayerShown_)
            {
                appendIconQuad(activeControl_ == kInitControlMultiplayer ? pressedQuads : normalQuads,
                    layout.Multiplayer, 21);
                faceLabel(layout.Multiplayer, Tr("Multiplayer"), 0.68f * s, 8.0f);
            }

            // Real labels: TX_BUTTON_PLAY under Play, TX_BUTTON_SETUP right of
            // Setup (Game1::DrawButtonsText()); the editor's label under its
            // button, on two lines like the original's two-line labels.
            AppendCenteredLabel(labelQuads, Tr("Play"), (layout.Play.X0 + layout.Play.X1) * 0.5f,
                layout.Play.Y1 + kPauseLabelYOffset * s, s);
            // Galaxy's own (the owner, 2026-11-11): the version and under it the build's date and
            // time, left of Play, right-aligned a little left of the right panel.
            float versionRight = layout.RightPanel.X0 - kInitVersionGap * s;
            float playMiddle = (layout.Play.Y0 + layout.Play.Y1) * 0.5f;
            float textWidth = Std.Max(TextMetrics.Width(versionText) * kInitVersionScale,
                TextMetrics.Width(buildText) * kInitBuildScale) * s;
            if (textWidth > 0.0f)
            {
                // On the menu's own translucent panel, as the buttons' groups: the 3D title scene
                // behind it moves and would make the small letters hard to read.
                appendIconQuad(panelQuads,
                    new Rect(versionRight - textWidth - 8.0f * s, playMiddle - (kInitVersionLineGap + 4.0f) * s,
                    layout.RightPanel.X0 - 4.0f * s, playMiddle + 22.0f * s),
                    kInitPanelIcon);
            }
            AppendGamerLabel(labelQuads, versionText,
                versionRight - TextMetrics.Width(versionText) * kInitVersionScale * s,
                playMiddle - kInitVersionLineGap * s, kInitVersionScale, s);
            AppendGamerLabel(labelQuads, buildText,
                versionRight - TextMetrics.Width(buildText) * kInitBuildScale * s, playMiddle,
                kInitBuildScale, s);
            {
                // Smaller when a translation would reach the Multiplayer button (or the panel's edge).
                string setup = Tr("Setup");
                float left = layout.Setup.X1 + kSetupLabelXOffset * s;
                float room = (multiplayerShown_ ? layout.Multiplayer.X0 : layout.LeftPanel.X1) - 4.0f * s - left;
                float width = TextMetrics.Width(setup) * kSetupLabelScale * s;
                AppendLeftAlignedLabel(labelQuads, setup, left, (layout.Setup.Y0 + layout.Setup.Y1) * 0.5f,
                    width > room && room > 0.0f ? s * room / width : s);
            }
            float editorCenterX = (layout.Editor.X0 + layout.Editor.X1) * 0.5f;
            AppendCenteredLabel(labelQuads, Tr("3D World"), editorCenterX, layout.Editor.Y1 + kPauseLabelYOffset * s, s);
            AppendCenteredLabel(labelQuads, Tr("Editor"), editorCenterX, layout.Editor.Y1 + (kPauseLabelYOffset + 22.0f) * s,
                s);

            float iconHalf = (layout.Editor.X1 - layout.Editor.X0) * kInitEditorIconFraction * 0.5f;
            float iconCenterY = (layout.Editor.Y0 + layout.Editor.Y1) * 0.5f;
            float buttonSheetW = button_.Width;
            float buttonSheetH = button_.Height;
            int col = kButtonIconInitEditor % kButtonCols;
            int row = kButtonIconInitEditor / kButtonCols;
            editorIconQuads.Add(new Quad(editorCenterX - iconHalf, iconCenterY - iconHalf,
                editorCenterX + iconHalf, iconCenterY + iconHalf,
                (float)col * kButtonCellPx / buttonSheetW,
                (float)row * kButtonCellPx / buttonSheetH,
                (float)(col + 1) * kButtonCellPx / buttonSheetW,
                (float)(row + 1) * kButtonCellPx / buttonSheetH));
        }

        device.BlendState = BlendState.NonPremultiplied;
        // Over Galaxy's 3D title scene the menu is only its panels, buttons
        // and labels; Mobile Eggbert's init.png, title and blupiyoupie art
        // remain the fallback without the scene.
        if (!overTitleScene)
        {
            initBg_.Flush(device, backgroundQuads, viewportW, viewportH, 1.0f);
            speedyblupi_.Flush(device, titleQuads, viewportW, viewportH,
                titleOpacity);
        }
        if (!overTitleScene && !charMesh.Mesh.Empty)
        {
            blupiyoupie_.DrawMesh(device, charMesh.Mesh, viewportW, viewportH, charOpacity);
        }
        pad_.Flush(device, panelQuads, viewportW, viewportH, kInitPanelOpacity);
        pad_.Flush(device, normalQuads, viewportW, viewportH, 1.0f);
        pad_.Flush(device, pressedQuads, viewportW, viewportH, kPausePressedAlpha);
        button_.Flush(device, editorIconQuads, viewportW, viewportH, 1.0f);
        if (flags_ != null && (flagQuads.Count != 0))
            flags_.Flush(device, flagQuads, viewportW, viewportH, 1.0f);
        text_.Flush(device, labelQuads, viewportW, viewportH, 1.0f);
        device.BlendState = BlendState.Opaque;
    }
}
