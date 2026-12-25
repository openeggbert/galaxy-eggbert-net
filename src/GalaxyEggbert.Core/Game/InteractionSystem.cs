using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

public sealed class InteractionSystem
{
    public void SeedRandom(uint seed) { rng_.Seed(seed); }

    // Pushing and pulling crates (CratePush.hpp has the original's rules and the 3D
    // adaptation). Called once a tick after Blupi's own step, before Update().
    public struct CratePushInput
    {
        public float BlupiX = 0.0f, BlupiY = 0.0f, BlupiZ = 0.0f;
        public float FacingX = 0.0f, FacingZ = -1.0f; // sin(yaw), -cos(yaw)
        public bool OnGround = true;
        // Decor.cpp:6130-6132: not in a vehicle, the balloon, squashed or swimming.
        public bool CanPush = true;
        public bool WalkingForward = false; // Up held: a march into a crate becomes Push
        public bool Holding = false;        // crouching, facing a crate: StopPop
        public bool PullingBack = false;    // holding and Down held: Pop
        public bool Power = false;
        // A pull must not take him into a wall or another crate; null: not asked.
        public Func<float, float, float, bool>? BlupiClearAt = null;

        public CratePushInput() { }

        public CratePushInput(float blupiX = 0.0f, float blupiY = 0.0f, float blupiZ = 0.0f, float facingX = 0.0f, float facingZ = -1.0f, bool onGround = true, bool canPush = true, bool walkingForward = false, bool holding = false, bool pullingBack = false, bool power = false)
        {
            BlupiX = blupiX;
            BlupiY = blupiY;
            BlupiZ = blupiZ;
            FacingX = facingX;
            FacingZ = facingZ;
            OnGround = onGround;
            CanPush = canPush;
            WalkingForward = walkingForward;
            Holding = holding;
            PullingBack = pullingBack;
            Power = power;
        }
    }
    public struct CratePushOutput
    {
        public bool Pushing = false;   // Push: walking into a crate (moving it or not)
        public bool Pulling = false;   // Pop: a held crate following him
        // Where Blupi stands against the crate he moves (centre-to-centre kContactGap
        // along the axis, on its line across it).
        public bool HoldBlupi = false;
        public float BlupiX = 0.0f, BlupiZ = 0.0f;
        // His facing along the axis (unit X or Z, toward the crate).
        public float FaceX = 0.0f, FaceZ = 0.0f;

        public CratePushOutput() { }

        public CratePushOutput(bool pushing = false, bool pulling = false, bool holdBlupi = false, float blupiX = 0.0f, float blupiZ = 0.0f, float faceX = 0.0f, float faceZ = 0.0f)
        {
            Pushing = pushing;
            Pulling = pulling;
            HoldBlupi = holdBlupi;
            BlupiX = blupiX;
            BlupiZ = blupiZ;
            FaceX = faceX;
            FaceZ = faceZ;
        }
    }

    public CratePushOutput LastCratePush() { return cratePush_; }

    public enum EventKind : byte
    {
        // True the frame Blupi is killed via enemy/hazard contact (see
        // the class comment above) -- InteractionSystem has no
        // access to BlupiController, so the caller is the one that
        // must actually respawn Blupi. As of 2026-07-14 the caller
        // defers this to the death-lock/life-loss-Voyage system
        // instead (see EventKind::DeathLockRequested below) and does
        // NOT consume this Kind directly any more -- kept for tests/
        // other consumers, not dead, just not read by the live game
        // loop today (a deliberate choice, not an oversight -- don't
        // "clean it up" as a side effect of an unrelated change).
        Died,
        // Wasp contact -- fires every frame Blupi overlaps a wasp, NOT
        // debounced to once per contact (the real `!m_blupiBalloon`
        // re-trigger guard lives in BlupiController::TriggerBalloon()
        // instead, which is why the caller's own TriggerBalloon() call
        // is safely idempotent against repeated events here).
        BalloonTouched,
        // True the one frame a 3/16/96/97 hazard was popped instead of
        // killing (see the class comment above) -- the caller must
        // call BlupiController::PopBalloon() itself.
        BalloonPopped,
        // Real camera shake (plan.md CAM-008/009) -- generic-hazard
        // contact-kill fires SmallShake (most types) or BigShake
        // (fish/bird, ObjectType17/20) instead; the caller triggers
        // its own CameraShake with the matching type.
        SmallShakeTriggered,
        BigShakeTriggered,
        // Real FireTank anim trigger (plan.md BLUPI-091 gap, table_blupi ID 53) -- fires the
        // one frame a Tank bullet actually launched, NOT the empty-clip "click" case (ch53) --
        // the caller fires TriggerOneShotAnim(FireTank, ...) itself.
        TankFired,
        // The helicopter's glue drop (blupiDropsGlue): Fire started it (the caller plays
        // HelicoGlu), and, kGlueDropDelaySeconds later, the ball left (the caller kicks the
        // helicopter up).
        GlueDropStarted,
        GlueDropped,
        // A patrolling enemy (ObjectType2) passed close by without touching him: the caller
        // arms his Ouf4 (BlupiController::ArmOuf()).
        EnemyNearMiss,
        // Secret power pickups (plan.md E3D-MIG-170, ObjectType25/26/30/31) -- fires the one
        // frame that pickup's real gate passed and the world object was actually removed; the
        // caller then calls the matching BlupiController::TriggerX() (its own internal gate
        // should agree, since both check the same state) and plays the real grant sound only
        // if that returns true. Shield grants instantly on contact (real, single-stage).
        ShieldGranted,
        // Power/Cloud/Hide (Sucette/Charge/Drink, plan.md `173`, 2026-07-14) are real 2-stage
        // pickups -- the world object is still destroyed HERE at contact (matching real
        // immediate ObjectDelete), and the caller plays the real immediate "grab" sound +
        // starts BlupiController::TriggerPickupFreeze() here, but the actual buff grant
        // (Power/Hide only -- Cloud's own buff already grants at contact in real source too)
        // and the "complete" sound are deferred to
        // BlupiController::ConsumePickupFreezeResolved(), which also needs the pickup's own
        // original position to respawn it (real ObjectStart(pos, type, 0) at completion) --
        // these are the ONLY 3 of these 11 kinds whose Event carries a real payload (below),
        // captured at the same moment as the event itself.
        PowerGranted,
        CloudGranted,
        HideGranted,
        // Invert/Mirror pickup (plan.md PICKUP-011, ObjectType40) -- same one-shot shape as
        // Shield above; the caller calls BlupiController::TriggerInvert() and plays channel
        // 66 only if that returns true.
        InvertGranted,
        // A dynamite stick was taken with the action button (Decor.cpp:6116-6128): Blupi plays
        // TakeDynamite, 18 ticks, and loses his focus for them (OR-0083).
        DynamiteTaken,
        // A pickup/death-VFX site recorded a pending Voyage this frame -- see VoyageKind's own
        // comment (further down) and RequestVoyage()/RequestClear2Ascend() for the full real
        // behavior. Unlike every Kind above, at most ONE VoyageRequested event can exist in
        // EventsThisFrame() at a time -- RequestVoyage()/RequestClear2Ascend() replace any
        // existing one rather than appending (matching the real "last request this frame wins,
        // the rest are silently dropped" behavior already documented on VoyageKind, which
        // predates this queue and was a flat single-struct overwrite before it).
        VoyageRequested,
        // One of the 4 real death-lock trigger sites living inside Update() itself fired this
        // frame -- see PendingDeathKind's own comment (further down). Same "at most one, last
        // wins" rule as VoyageRequested above, and the two ARE independent (a Clear2 outcome
        // sets both in the same frame, see PendingDeathKind's comment) -- this rule only
        // dedupes within a single Kind, never across different Kinds.
        DeathLockRequested,
    }
    public struct Event
    {
        public EventKind Kind;
        // Only meaningful for PowerGranted/CloudGranted/HideGranted --
        // see EventKind's own comment above.
        public float PickupX = 0.0f;
        public float PickupY = 0.0f;
        public float PickupZ = 0.0f;
        // Only meaningful for VoyageRequested -- see RequestVoyage()/RequestClear2Ascend()
        // (further down) for what each field means; mirrors the pre-queue flat pendingX_
        // members exactly, just grouped onto the event that carries them.
        public VoyageKind VoyageKind = VoyageKind.None;
        public int VoyageIconId = 0;
        public bool VoyageIsButtonChannel = false;
        public float VoyageWorldX = 0.0f, VoyageWorldY = 0.0f, VoyageWorldZ = 0.0f;
        public float VoyageFixedX = 0.0f, VoyageFixedY = 0.0f;
        public bool VoyageWorldIsStart = false;
        public bool VoyageIsAscend = false;
        public float VoyageAscendOffsetY = 0.0f;
        // Only meaningful for DeathLockRequested -- see the death-lock trigger sites (further
        // down) for what each field means.
        public PendingDeathKind DeathLockKind = PendingDeathKind.Clear1;
        public bool DeathLockShouldRespawn = false;

        public Event() { }

        public Event(EventKind kind) => Kind = kind;
    }

    public List<Event> EventsThisFrame() { return events_; }

    // Real crate-push loop sound (found 2026-07-16, plan.md SOUND-048's real meaning --
    // ch38, not "electric arc") -- true while Blupi is in Push (UpdateCratePush).
    // The caller compares this against its own previous-frame value to start/stop the real
    // looped ch38 sound (this class has no sound-instance-lifetime access of its own).
    // NOT part of EventsThisFrame() above -- unlike every Kind there, this is a plain
    // per-frame FACT with no memory of its own, not a discrete one-shot event (INFRA-007
    // explicitly excluded it, see plan.md §7).
    public bool CrateBeingPushedThisFrame() { return crateBeingPushedThisFrame_; }

    // The original's m_blupiPosHelico (Decor.cpp:3910/4031/4303/4446/4507 leaving a vehicle,
    // 5780 a balloon pop, 6360 a teleport's arrival): until Blupi is more than 30 px from where
    // that happened (6341-6345) the hazards 2/3/4/16/17/20/96/97 neither kill him nor are
    // destroyed, and none pops his balloon (5767, 5786). The caller starts it for a vehicle
    // left and a teleport; a balloon pop starts it here.
    public void StartContactGrace(float x, float y, float z)
    {
        contactGrace_ = true;
        graceX_ = x;
        graceY_ = y;
        graceZ_ = z;
    }
    public bool ContactGraceActive() { return contactGrace_; }

    // The last Update() spent the action press (a dynamite stick taken): the caller's "nothing
    // to do" head shake (Non) must not follow it.
    public bool ActionPressSpent() { return actionSpent_; }

    // The pieces that fly away (Decor::ByeByeAdd / ByeByeStep / ByeByeDraw, Decor.cpp:10058-10128;
    // BD-0049). A destroyed enemy, crate or invert potion (ObjectDelete's list: 4, 12, 16, 17,
    // 20, 40, 96, 97), a destroyed fan (ModifDecor of 126-137) and the lost helicopter
    // (ByeByeHelico, element 68) leave a copy of their picture that rises on a slowing curve,
    // (10 - phase)^1.5 px a tick for 10 ticks, then falls the same way, drifting sideways at
    // 10-19 px a tick (slowing by 1 a tick) and spinning, for 30 ticks of its phase. Galaxy
    // drifts them along X (the original's screen across) and draws them with their model.
    public sealed class ByeByePiece
    {
        public MobileObjSpec Look = new();        // the object as it was destroyed (its picture), active
        public int FanIcon = -1;          // or a fan's object-m icon
        public bool Helicopter = false;   // or the helicopter
        public float X = 0.0f, Y = 0.0f, Z = 0.0f; // cells, y up
        public float SpeedX = 0.0f;       // px a tick
        public float RotationDegrees = 0.0f;
        public float RotationSpeed = 0.0f; // degrees a tick
        public float AnimationSpeed = 1.0f;
        public float Phase = 0.0f;
    }

    public List<ByeByePiece> ByeByePieces() { return byeBye_; }

    public int TreasuresCollected() { return treasuresCollected_; }
    public int TotalTreasures() { return totalTreasures_ < 0 ? 0 : totalTreasures_; }
    // Testability accessor for the Blitz-emitter zap sound's lazy world
    // scan (plan.md SOUND-079/VISUAL-024) -- false before the first
    // Update() call, same "-1 = not yet scanned" convention as
    // TotalTreasures() above.
    public bool HasBlitzEmitterPair() { return blitzEmitterPresent_ == 1; }
    public bool ExitReached() { return exitReached_; }
    // The exit reached was the golden key (ObjectType21, the original's `m_bFoundCle`):
    // winning it completes the world (Decor::OpenGoldsWin()) and returns to the main hub.
    public bool ExitWasGoldenKey() { return exitWasGoldenKey_; }

    public int Key1Count() { return keys1_; }
    public int Key2Count() { return keys2_; }
    public int Key3Count() { return keys3_; }
    public int LifeEggCount() { return lifeEggCount_; }

    public int Lives() { return lives_; }
    // The object (its index in the world) that killed him in the last Update(): a bomb of another
    // team, a shot; -1 none (the network game's statistics, who killed whom).
    public int DeathObject() { return deathObject_; }
    // Its type then: the slot it leaves is taken at once by the effect of its end (a bomb's pop),
    // so the world no longer says what it was.
    public ObjectType DeathObjectType() { return deathObjectType_; }
    // Restores a saved lives count (2026-07-13, plan.md MENU-040..045,
    // real Resume phase) -- ResumeContinue's own real equivalent, via
    // SaveData, since this engine has no `GameData`-style per-gamer
    // slot to read lives from directly.
    public void SetLives(int lives) { lives_ = lives; }
    // The typed cheats' inventory (Decor::CheatAction, OR-0007): tenbombs m_blupiPerso = 10,
    // birdlime m_blupiBullet = 10, udynamite m_blupiDynamite = 1, wellkeys every key (SB2;
    // not opendoors, BD-0128).
    public void CheatSetPerso(int count) { persoCount_ = count; }
    public void CheatSetBullets(int count) { bulletCount_ = count; }
    public void CheatSetDynamite(int count) { dynamiteCount_ = count; }
    public void CheatAllKeys()
    {
        keys1_ = Std.Max(keys1_, 1);
        keys2_ = Std.Max(keys2_, 1);
        keys3_ = Std.Max(keys3_, 1);
    }
    // Diagnostic only: real DoorsLost() (Decor.cpp:11716) resets
    // m_nbVies back to 3 on game-over rather than a permanent
    // depletion -- this counter is how a caller/verification tool can
    // observe it happened (also now drives the real Lost screen,
    // plan.md MENU-053..057, and the Win/Lost save checkpoint,
    // MENU-040..045).
    public int GameOverCount() { return gameOverCount_; }

    // Dynamite (plan.md E3D-MIG-155, ObjectType55 pickup / ObjectType56
    // fuse, verified directly against Decor.cpp ~6116-6129 (pickup),
    // ~4792-4812 (placement gate), ~8252-8296 (fuse timing), ~9058
    // (per-blast effect)). Real `m_blupiDynamite` caps at exactly 1 --
    // picking up a second does nothing until the first is placed (see
    // the ObjectType55 case in Update()). PlaceDynamite() is the action-
    // button placement: a no-op (returns false) unless carrying one and
    // `grounded` (this engine's stand-in for the real "solid ground
    // under both feet" check) -- spawns a real ObjectType56 fuse object
    // at the given position and decrements the count. The fuse's own
    // 100-tick animation (`table_dynamitef`, Tables.cpp:1578-1590) is
    // selected by ObjectIcons::GetObjIcon(), transcribed under the standing
    // approval for small animation tables. The host draws its painted spark
    // over the 3D stick for icons 253-255, none for 252. The 9
    // real blast ticks/offsets (Decor.cpp ~8258-8290, NOT just the
    // reference doc's rounded summary) and the real destructible-type
    // list (~9102-9132) are handled inside Update() itself, not exposed
    // here.
    public int DynamiteCount() { return dynamiteCount_; }

    // Perso (decoy statue) placement/pickup (plan.md HUD-017, real
    // Decor.cpp ~4818-4841 place, ~6088-6101 pickup start, ~10291-10294
    // pickup completion). A placeable `ObjectType200` decoy (same
    // `blupi.png` look as Blupi himself) -- once placed, the bulldozer
    // and the shooters (4, 32, 33) that meet it are destroyed with it
    // (MovePersoDetect, BD-0028); here the place/retrieve/count loop. Real
    // cap 5 (`m_blupiPerso < 5` gates pickup), starts at 0. Real gate:
    // mutually exclusive with dynamite (an `else if` in the real
    // source -- the caller is expected to only call this when
    // `PlaceDynamite()` above didn't act, matching that precedence).
    // A single call handles BOTH real branches (pickup takes priority
    // when already standing near a placed decoy, matching the real
    // source's own `MoveObjectDetect` check before attempting a new
    // placement): returns true if either a pickup or a placement
    // happened. The real voyage-flight-animation before the pickup
    // counter actually increments is NOT modeled -- increments
    // immediately, same simplification as every other pickup this
    // session.
    // blupiCanUseHands: same real vehicle/Balloon/Ecrase gate as PlaceDynamite() above
    // (Decor.cpp:4792-4794 covers BOTH dynamite and Perso placement under the one condition,
    // an `if`/`else if`) -- ONLY affects the placement branch below, NOT the pickup branch
    // above it, which real source gates solely on `m_blupiFocus` (Decor.cpp:6088-6101, no
    // vehicle clause at all) -- picking up an already-placed decoy must still work while
    // riding/ballooned/squashed.
    public int PersoCount() { return persoCount_; }
    // The team whose bombs are his own (Speedy Blupi 2's network game, decblupi.cpp:2382-2395,
    // 3721-3745): he lays and takes back TYPE_BOMBEPERSO1 + m_team (200 + team), and another
    // team's (any other of 200-203) kills him at a touch. Alone he is team 0, Mobile Eggbert's
    // own case (200 his, 201-203 the lethal decorations).
    public void SetPersoTeam(int team) { persoTeam_ = team >= 0 && team < 4 ? team : 0; }
    public int PersoTeam() { return persoTeam_; }
    public bool IsOwnPerso(ObjectType type)
    {
        return (int)(type) == 200 + persoTeam_;
    }
    public bool IsLethalPerso(ObjectType type)
    {
        int t = (int)(type);
        return t >= 200 && t <= 203 && t != 200 + persoTeam_;
    }

    // Voyage (plan.md `158`, real `Decor::VoyageInit`/`VoyageStep`/
    // `VoyageDraw`, `Decor.cpp:10141-10348`) -- real pickups do NOT
    // apply their reward immediately: the world object is deleted on
    // contact, but the actual counter increment (plus e.g. re-scanning
    // treasure-gated doors) only happens once a short 2D "fly to HUD
    // icon" animation completes. Previously modeled as immediate
    // application (a documented simplification); this class now
    // matches the real deferred timing. Real state: which reward, a
    // start/end point in mobile-eggbert's 640x480 reference screen
    // space (the same space `Hud` already uses), a phase counter,
    // and `total = (|dx|+|dy|)/10` ticks (real integer-truncated
    // Manhattan screen distance). Only one voyage is active at a time;
    // starting a new one force-completes the previous one's reward
    // immediately (real `VoyageInit`'s own
    // `if (m_voyageIcon != -1) { phase = total; Step(); }`).
    //
    // This class has no camera access, so it can't project a pickup's
    // 3D world position into 2D screen space itself. Instead, pickup
    // sites record a "pending" voyage request (a VoyageRequested event +
    // whichever ONE endpoint still needs projecting, plus the other,
    // already-resolved endpoint) via `RequestVoyage()`; the caller
    // (`GalaxyEggbertGame.cpp`, which has `camera_`) looks for a
    // VoyageRequested event right after `Update()` returns,
    // projects the world point via `Hud::ProjectWorldToHudSpace()`,
    // and calls `BeginVoyage()` with both fully-resolved endpoints --
    // the same "called by the game class right after Update()
    // returns" shape already used for `SpawnInvertBurst()`/
    // `SpawnTeleportArc()` above. A pickup touched while ANOTHER
    // pickup's request from the SAME frame is still pending
    // (un-consumed) overwrites it, silently dropping the first one's
    // reward -- an accepted, documented simplification for a
    // vanishingly rare edge case (two different pickups touched in
    // the exact same tick), not worth the extra bookkeeping.
    // Clear2Ascend/Clear3Ascend (plan.md `158` death-VFX follow-up,
    // verified directly against `Decor::BlupiDead`/`VoyageInit`/
    // `VoyageStep`/`VoyageDraw`, Decor.cpp:6547-6614/10141-10350): the
    // real "soul ascends" Voyage fired by 2 of Blupi's 8 death-
    // animation types (`GalaxyEggbert::Def::BlupiAction::Clear2`/`Clear3` -- Clear1's own
    // death has no VFX at all, Clear4/Saw is a particle burst not a
    // Voyage, Clear5-8 are unreachable dead code, and Glu -- spikes/
    // drip/projectile/large-creature-grab deaths -- is a wholly
    // separate, un-researched "stuck in goo" mechanic, out of scope
    // here). Unlike every pickup kind above, BOTH endpoints derive
    // from Blupi's OWN position (start = Blupi projected to HUD
    // space, end = straight up from there by a fixed HUD-space
    // offset -- 300 for Clear2, 2000 for Clear3) rather than one
    // pickup-fixed HUD point -- a natural technical adaptation of the
    // real `pos`/`pos2` (both `m_blupiPos - m_posDecor`, differing
    // only by a real screen-Y offset before the shared
    // `HotSpotToHud()` transform) for an engine with no 2D scrolling
    // "decor" pixel space. No reward at either kind's completion
    // (confirmed: neither icon 230 nor 40 appears in `VoyageStep`'s
    // completion if-chain, Decor.cpp:10256-10304).
    public enum VoyageKind : byte
    {
        None, Treasure, Key1, Key2, Key3, Egg, Dynamite, Perso, BulletPack, DoorUnlock,
        Clear2Ascend, Clear3Ascend,
        // Real life-loss Voyage (icon 48/Blupi channel, `Decor.cpp:6383-6389`/`10172-10176`,
        // death-lock follow-up) -- the ONLY Voyage kind whose effect (LoseLife()) fires at
        // START, not completion (`BeginVoyage()`'s own switch calls it directly, matching
        // real `VoyageInit`'s own inline `m_nbVies--`). Fixed total=40 (real `ScaleTime(40)`),
        // start = the lives-HUD icon position (`210+16*lives_`, using the PRE-decrement count
        // -- real `VoyageGetPosVie(m_nbVies)` is evaluated as a call argument before
        // `VoyageInit`'s own body runs), end = Blupi's own (possibly just-respawned) position
        // projected to HUD space by the caller. No reward at completion (`VoyageStep`'s
        // icon==48 branch only does `Stop`/`m_blupiFocus=true`).
        LifeLoss
        }

    // A VoyageRequested event's payload fields (Event, above) mean:
    //   voyageWorldX/Y/Z, voyageFixedX/Y -- the world-position endpoint (still needing
    //     projection) and the already-resolved fixed HUD-space endpoint.
    //   voyageWorldIsStart -- true: the projected world point is the voyage's START (every
    //     pickup -- flies FROM the pickup's own position TO a fixed HUD point). False: the
    //     world point is the voyage's END (real door-unlock key-consumption flourish only --
    //     flies FROM the fixed HUD key position TO the door's own world position).
    //   voyageIsAscend -- true only for the generic-hazard-contact Clear2 coinflip site
    //     (inside Update(), no camera access -- unlike Clear2/Clear3's OTHER 2 real trigger
    //     sites, fall-off-world and Lava, which live directly in `GalaxyEggbertGame.cpp`
    //     and so call `BeginVoyage()` straight away, no pending round-trip needed). When
    //     true, the caller computes end = (projectedX, projectedY - voyageAscendOffsetY)
    //     instead of reading voyageFixedX/Y (which are unused/stale in this mode).

    // Death-lock request (death-lock/life-loss-Voyage follow-up) from the 4 real trigger sites
    // living inside Update() itself, which has no `BlupiController&`/camera access (every
    // OTHER real cause -- fall/Lava/Saw/Blitz/Drown/Fan -- is checked directly in
    // `GalaxyEggbertGame.cpp`, which already has `blupi_` in scope and calls
    // `blupi_.TriggerDeathLock()` straight away): generic-hazard-contact (Clear1/Clear2 real
    // 50/50 coinflip, `shouldRespawn=false` -- confirmed no `m_blupiRestart=true` near
    // Decor.cpp:5782-5815), dynamite blast (deterministic Clear1, `shouldRespawn=false` --
    // confirmed no `m_blupiRestart=true` near Decor.cpp:9168-9173 either, a correction to an
    // earlier assumption that only Fan/generic-hazard lacked it), and fired-projectile-contact
    // (ObjectType23)/large-creature-grab (ObjectType54), both real Glu, `shouldRespawn=true`
    // (confirmed `m_blupiRestart=true` at Decor.cpp:5879/5927). A LOCAL enum, deliberately NOT
    // shared with `BlupiController::DeathCause` (this class stays fully decoupled from it,
    // same reasoning as every other pending signal here) -- the caller maps this to the real
    // `DeathCause` when calling `TriggerDeathLock()`. This is a SEPARATE Kind from
    // VoyageRequested above -- a Clear2 outcome sets BOTH in the same frame (the cosmetic
    // Clear2Ascend request via RequestClear2Ascend() below, AND this one), consumed
    // independently by the caller.
    public enum PendingDeathKind : byte { Clear1, Clear2, Glu }

    // Draw-side state for `Hud::Draw()` -- current interpolated
    // position in the same 640x480 reference space.
    public bool VoyageActive() { return voyageKind_ != VoyageKind.None; }
    public int VoyageIconId() { return voyageIconId_; }
    // The Clear2 death's soul (the angel, element 230-241) on its way up: where it set off
    // (the death's world point) and how far it is, 0..1 of its 300 px (OR-0047: drawn in 3D).
    public bool VoyageIsSoul() { return voyageKind_ == VoyageKind.Clear2Ascend; }
    public float VoyageProgress()
    {
        return voyageTotal_ > 0.0f ? Std.Clamp(voyagePhase_ / voyageTotal_, 0.0f, 1.0f) : 1.0f;
    }
    public float VoyageWorldAnchorX() { return voyageWorldAnchorX_; }
    public float VoyageWorldAnchorY() { return voyageWorldAnchorY_; }
    public float VoyageWorldAnchorZ() { return voyageWorldAnchorZ_; }
    public bool VoyageIsButtonChannel() { return voyageIsButton_; }
    // The life-loss voyage flies the lives row's small Blupi (the blupi.png sheet).
    public bool VoyageIsBlupiChannel() { return voyageKind_ == VoyageKind.LifeLoss; }

    // Bullet pack (ObjectType29, plan.md E3D-MIG-175, real Decor.cpp
    // ~5731-5744). Automatic on contact, no button, gated on
    // `bulletCount_ < kBulletCap` (real m_blupiBullet < 10) -- picking
    // one up at the cap does nothing (object stays in the world,
    // matching the real source exactly). Tops up to exactly
    // kBulletCap, not a running total (`+= 10` then clamped in the real
    // source has the same net effect here since the gate already
    // guarantees the prior count was below the cap). The actual
    // firing/ammo-consumption mechanic (Tank fire button, real
    // ObjectType23 projectile spawn) is done -- see Update()'s own
    // blupiFirePressed/blupiCanFire parameters (plan.md BULLET-001).
    public int BulletCount() { return bulletCount_; }

    // Platform lift riding (plan.md E3D-MIG-152, real `Decor::
    // MoveObjectStepLine`'s per-tick overlap re-test, unified with the
    // real separate `AscenseurDetect` initial-catch check into one
    // per-frame test -- see InteractionSystem.cpp's own comment).
    // True this frame if Blupi (at the blupiX/Y/Z passed into Update())
    // was standing on an active platform lift BEFORE it took this
    // frame's patrol step. RideDeltaX/Z is the lift's own horizontal
    // displacement this tick (+ the real constant conveyor nudge for
    // types 47/48, plan.md E3D-MIG-154) -- a delta, not an absolute
    // position, so the caller applies it on top of Blupi's own
    // already-Step()'d position rather than overriding his own
    // movement input. RideStandY is an absolute snap (matching the
    // real source's own "correct Y drift every frame" approach): the
    // caller should pass both into BlupiController::RideLift().
    public bool IsRidingLift() { return ridingLift_; }
    public float RideDeltaX() { return rideDeltaX_; }
    public float RideDeltaZ() { return rideDeltaZ_; }
    public float RideStandY() { return rideStandY_; }

    public float RideLiftX() { return rideLiftX_; }
    public float RideLiftZ() { return rideLiftZ_; }
    public bool RideLiftIsConveyor() { return rideLiftConveyor_; }

    private bool ridingLift_ = false;
    private float rideDeltaX_ = 0.0f;
    private float rideDeltaZ_ = 0.0f;
    private float rideStandY_ = 0.0f;
    private float rideLiftX_ = 0.0f;
    private HashSet<uint> trajectoryCells_ = new(); // IsTrajectoryCell()
    private List<ByeByePiece> byeBye_ = new();                   // ByeByePieces()
    private float byeByeTicks_ = 0.0f;

    private float rideLiftZ_ = 0.0f;
    private bool rideLiftConveyor_ = false;

    private int treasuresCollected_ = 0;
    private int totalTreasures_ = -1; // computed lazily on first Update() call
    // -1 = not yet scanned, 0 = scanned/none found, 1 = scanned/found.
    // Real `Decor::BlitzActif()` (plan.md SOUND-079/VISUAL-024, found
    // 2026-07-17) plays the zap sound (ch69) per visible Blitz(305) tile
    // that has a BlitzEmitter(304) tile directly above it, on a fixed set
    // of ticks within a 100-tick cycle. Only a visible column is heard
    // (BitzActif runs from the drawing of the screen's cells), so the
    // zap is played from each column's place through Sound::PlayAt, heard
    // within the original's reach of Blupi (BD-0076); the columns are
    // found once (the world's emitters do not move).
    private int blitzEmitterPresent_ = -1;
    private List<Float3> blitzColumns_ = new(); // render cells of each bolt under an emitter
    private bool exitReached_ = false;
    private bool exitWasGoldenKey_ = false;
    // The original's m_goalPhase (Decor.cpp:6158-6189): ticks until an exit he stands on is checked
    // again; 0 when he is off every exit.
    private float exitGoalTicks_ = 0.0f;
    private int keys1_ = 0;
    private int keys2_ = 0;
    private int keys3_ = 0;
    // Eggs taken so far (the autoplay's tally). The MAX_EGG_COUNT=10 gate is on lives_, the
    // original's m_nbVies, which an egg raises (Decor.cpp:6007, 10264).
    private int lifeEggCount_ = 0;
    private int lives_ = 3; // real GameData default (11-save-and-progression.md)
    private int deathObject_ = -1;
    private ObjectType deathObjectType_ = new();
    private int gameOverCount_ = 0;
    private int dynamiteCount_ = 0; // real m_blupiDynamite, caps at 1
    private int pollutionTick_ = 0; // stands in for real m_time/m_blupiPhase, see TickPollutionPuff()'s own comment

    // Voyage (plan.md `158`), see its own public-API comment above.
    // Active/in-flight state:
    private VoyageKind voyageKind_ = VoyageKind.None;
    private int voyageIconId_ = 0;
    private bool voyageIsButton_ = false;
    private float voyageStartX_ = 0.0f, voyageStartY_ = 0.0f, voyageEndX_ = 0.0f, voyageEndY_ = 0.0f;
    private float voyagePhase_ = 0.0f, voyageTotal_ = 0.0f;
    // Blupi's own world position at the moment the active voyage
    // started (see BeginVoyage()'s own comment) -- only meaningful for
    // Clear3Ascend's continuous puff-particle spawn.
    private float voyageWorldAnchorX_ = 0.0f, voyageWorldAnchorY_ = 0.0f, voyageWorldAnchorZ_ = 0.0f;
    // This-frame pending request (consumed by the game class) -- now carried as a
    // VoyageRequested/DeathLockRequested entry in events_ (INFRA-007, plan.md §7) instead of
    // this flat member block; ReplaceEvent() (declared below) preserves the exact "only one
    // pending request survives per frame" behavior this flat representation used to give for
    // free via plain assignment.
    // Gameplay and cosmetic draws share this generator (Decor.cpp:6551).
    // The mission host seeds it from ResumeLog before the first simulation tick.
    // Tables::table_bridge: the crumbling bridge's frame at each tick.
    private static readonly short[] BridgeTable = MakeBridgeTable();

    private static short[] MakeBridgeTable()
    {
        var table = new short[157];
        for (int t = 0; t < 157; ++t) table[t] = -1;
        for (int t = 0; t < 16; ++t) table[t] = (short)(t % 2 == 0 ? 365 : 366);
        for (int t = 16; t < 28; ++t) table[t] = (short)(367 + (t - 16) / 2);
        for (int t = 140; t < 156; ++t) table[t] = (short)(372 - (t - 140) / 2);
        table[156] = 364;
        return table;
    }

    private readonly Mt19937 rng_ = new(0);

    // Real m_blupiPosMagic, see TickMagicTrail()'s own comment. Only
    // consulted once Shield/Power has actually granted (which always
    // calls ResetMagicTrail() first), so this default is never read
    // uninitialized.
    private float magicTrailLastX_ = 0.0f, magicTrailLastY_ = 0.0f, magicTrailLastZ_ = 0.0f;
    private const int kBulletCap = 10; // real m_blupiBullet cap
    private int bulletCount_ = 0;
    // Real Tank "Fire" cooldown (2026-07-13, plan.md BULLET-001):
    // Config::ScaleTime(10) at the real 20fps base rate = 0.5s,
    // ticked down every Update() regardless of input; only reset on
    // an actual shot (see Update()'s own class comment).
    private const float kFireCooldownSeconds = 0.5f;
    private float fireCooldownTimer_ = 0.0f;
    private const float kGlueDropDelaySeconds = 8.0f / 20.0f;
    private float glueDropTimer_ = 0.0f; // > 0: a helicopter glue ball about to leave
    private const int kPersoCap = 5; // real m_blupiPerso cap
    private int persoCount_ = 0;
    private int persoTeam_ = 0;
    private bool crateBeingPushedThisFrame_ = false; // set by UpdateCratePush(); NOT part of events_ (see its own comment)
    private bool contactGrace_ = false;
    private bool actionSpent_ = false;
    private float graceX_ = 0.0f, graceY_ = 0.0f, graceZ_ = 0.0f;
    private int crateAction_ = 0;            // 0 none, 1 Push, 2 Pop: the action the speed ramps in
    private float crateActionSeconds_ = 0.0f; // time in that action (the original's m_blupiPhase)
    private CratePushOutput cratePush_ = new();
    private List<Event> events_ = new(); // cleared and refilled every Update() call (INFRA-007)

    // Real MAX_EGG_COUNT (Decor.cpp:96) -- was two separate local
    // constexpr constants (one `int`, one `float`, both correctly 10
    // today) at the egg-touch and voyage-completion gate sites, found
    // via a fresh code audit (2026-07-23): harmless while they agree,
    // but a future rebalance touching only one site would silently
    // desync the two independently-enforced gates. Hoisted to one
    // shared constant both sites now use.
    private const int kMaxEggCount = 10;

    // INFRA-006 pilot (plan.md §7, `REMAKE-ANALYSIS.md` P1-2): the first
    // object-type family migrated to a per-type handler table, replacing
    // the 5 near-identical `case` bodies this used to be (see
    // `TryGrantSecretPowerPickup()` below) with one lookup + one generic
    // dispatch -- "add/fix a 6th secret-power pickup" now touches only
    // this table + the small `Gate` switch below, not the god-method's
    // own case list. Deliberately narrow scope for this first migrated
    // family: 2 OTHER dispatch sites in this file reference these same
    // 5 types (the dynamite-blast destructible-type list, ~27 types; the
    // pickup-touch-radius gate, ~13 types) but are cross-cutting
    // concepts spanning many MORE types than just this family -- fully
    // replacing those would need the other families sharing them
    // migrated too, so they're left as open-coded lists for now, a
    // deliberate scope boundary for a first pilot, not an oversight.
    private enum Gate : byte { Shield, Power, Cloud, Hide, Invert }

    private struct SecretPowerPickupHandler
    {
        public ObjectType Type = new();
        // Which of Update()'s own caller-supplied blupiCanGrantX gates
        // applies -- an enum, not a function pointer, since every gate
        // is a plain bool parameter, not independent logic.
        public Gate Gate;
        // Sucette/Drink need the real action-button edge
        // (blupiActionPressedEdge, Decor.cpp:6025/6053); Shield/Charge/
        // Invert grant automatically on contact.
        public bool RequiresActionButton;
        public InteractionSystem.EventKind GrantedEvent;
        // Only Power/Cloud/Hide carry the pickup-position payload their
        // real 2-stage grab/freeze/complete delay needs (see
        // InteractionSystem::EventKind's own comment) -- Shield/Invert
        // grant instantly, no position needed.
        public bool HasPositionPayload;

        public SecretPowerPickupHandler() { }

        public SecretPowerPickupHandler(ObjectType type = default, Gate gate = default, bool requiresActionButton = default, InteractionSystem.EventKind grantedEvent = default, bool hasPositionPayload = default)
        {
            Type = type;
            Gate = gate;
            RequiresActionButton = requiresActionButton;
            GrantedEvent = grantedEvent;
            HasPositionPayload = hasPositionPayload;
        }
    }
    private static readonly SecretPowerPickupHandler[] kSecretPowerPickupHandlers = [
        new(ObjectType.ObjectType25, Gate.Shield, false,
        InteractionSystem.EventKind.ShieldGranted, false),
    new(ObjectType.ObjectType26, Gate.Power, true,
        InteractionSystem.EventKind.PowerGranted, true),
    new(ObjectType.ObjectType30, Gate.Hide, true,
        InteractionSystem.EventKind.HideGranted, true),
    new(ObjectType.ObjectType31, Gate.Cloud, false,
        InteractionSystem.EventKind.CloudGranted, true),
    new(ObjectType.ObjectType40, Gate.Invert, false,
        InteractionSystem.EventKind.InvertGranted, false),
    ];

    // INFRA-006 2nd family (plan.md §7, `REMAKE-ANALYSIS.md` P1-2): the
    // 17 purely-cosmetic particle/effect types that just self-expire
    // after a fixed `phase` lifetime, replacing what used to be 17
    // near-identical `if (obj.type == ObjectTypeN)` blocks (~190 lines)
    // with one table + one dispatch (`TryTickExpiringParticle()` below).
    // Chosen as the pilot's follow-up for the same low-risk reason the
    // pilot itself was: no interaction with Blupi, no kill/hazard logic.
    //
    // Two real, DIFFERENT shapes existed in the original code, preserved
    // here via `alwaysContinueEvenBeforeExpiry` per entry -- collapsing
    // them into one shape would silently change behavior:
    //   - `false` (10 types): the original `if (type==N && phase>=T)`
    //     only matched (and only ever `continue`d) once actually
    //     expired -- while still alive, execution fell through to the
    //     shared `AdvancePatrolStep()` call further down. Load-bearing
    //     for ObjectType36/39/41/42 (real posStart->posEnd slides);
    //     harmless-but-preserved for ObjectType27/57/92/98/99/100
    //     (static markers where that call is already a no-op).
    //   - `true` (7 types): the original `if (type==N) { ...; continue; }`
    //     always continued regardless of expiry state, deliberately
    //     never reaching `AdvancePatrolStep()` at all.
    private struct ExpiringParticleHandler
    {
        public ObjectType Type = new();
        public float ExpiryPhase;
        public bool AlwaysContinueEvenBeforeExpiry;

        public ExpiringParticleHandler() { }

        public ExpiringParticleHandler(ObjectType type = default, float expiryPhase = default, bool alwaysContinueEvenBeforeExpiry = default)
        {
            Type = type;
            ExpiryPhase = expiryPhase;
            AlwaysContinueEvenBeforeExpiry = alwaysContinueEvenBeforeExpiry;
        }
    }
    private static readonly ExpiringParticleHandler[] kExpiringParticleHandlers = [
    // Always-continue family (never reaches AdvancePatrolStep()).
        new(ObjectType.ObjectType11, 9.0f, true),   // CAM-009-adjacent fan-hit shockwave flash
        new(ObjectType.ObjectType90, 12.0f, true),  // the crusher's flash (Decor.cpp:8443, BD-0054)
        new(ObjectType.ObjectType91, 6.0f, true),   // the balloon's end (Decor.cpp:8455, BD-0054)
        new(ObjectType.ObjectType53, 90.0f, true),  // the tentacle (Decor.cpp:8527, BD-0054)
        new(ObjectType.ObjectType37, 70.0f, true),  // the decoy trap's dissolve (Decor.cpp:8976, BD-0055)
        new(ObjectType.ObjectType38, 90.0f, false), // the Cloud's kill, sliding down (Decor.cpp:8988, BD-0055)
        new(ObjectType.ObjectType14, 14.0f, true),  // PICKUP-078/080 water splash (Plouf)
        new(ObjectType.ObjectType35, 6.0f, true),   // PICKUP-078/080 water splash (Tiplouf)
        new(ObjectType.ObjectType8, 39.0f, true),   // VISUAL-008 dynamite-blast explosion flash
        new(ObjectType.ObjectType10, 20.0f, true),  // VISUAL-008 fish/bird explosion flash
        new(ObjectType.ObjectType93, 5.0f, true),   // Clear3Ascend Lava-death puff ("158" death-VFX)
        new(ObjectType.ObjectType9, 20.0f, true),   // VISUAL-008 follower-blocked-path debris flash
    // Falls-through-pre-expiry family (real slide types + static markers coded the same way).
        new(ObjectType.ObjectType41, 16.0f, false), // VISUAL-014/015 Invert start burst (real slide)
        new(ObjectType.ObjectType42, 16.0f, false), // VISUAL-014/015 Invert stop burst (real slide)
        new(ObjectType.ObjectType39, 11.0f, false), // VISUAL-012 treasure/collectible sparkle burst (real slide)
        new(ObjectType.ObjectType36, 16.0f, false), // VISUAL-013 Pollution puff (real slide)
        new(ObjectType.ObjectType57, 20.0f, false),  // VISUAL-011-adjacent Shield magic trail (static)
        new(ObjectType.ObjectType27, 24.0f, false),  // VISUAL-011-adjacent Power magic trail (static)
        new(ObjectType.ObjectType98, 10.0f, false),  // VISUAL-009 bullet-hit splat, small (static)
        new(ObjectType.ObjectType99, 13.0f, false),  // VISUAL-009 bullet-hit splat, medium (static)
        new(ObjectType.ObjectType100, 18.0f, false), // VISUAL-009 bullet-hit splat, large (static)
        new(ObjectType.ObjectType92, 128.0f, false), // VISUAL-010 teleporter arc (static)
        ];

    // Returns true if the caller should `continue` the per-object loop
    // (obj.type is a member of this family, either just expired-and-
    // deactivated or a pre-expiry state that never needs anything below
    // this point); false if obj.type isn't in this family at all, OR is
    // a still-alive `alwaysContinueEvenBeforeExpiry=false` entry that
    // must fall through to the shared `AdvancePatrolStep()` call.
    private static bool TryTickExpiringParticle(MobileObjSpec obj)
    {
        foreach (var handler in kExpiringParticleHandlers)
        {
            if (handler.Type != obj.Type)
            {
                continue;
            }
            bool expired = obj.Phase >= handler.ExpiryPhase;
            if (expired)
            {
                obj.Active = false;
            }
            return handler.AlwaysContinueEvenBeforeExpiry || expired;
        }
        return false;
    }

    // INFRA-006 3rd family (plan.md §7): the 5 "basic" pickups that share
    // one real shape -- self-delete on contact, defer their reward to
    // voyage completion (plan.md `158`); Dynamite's gate (the action
    // button, none carried, none flying) is checked at its case before
    // the call. `TryCollectBasicPickup()` below replaces these 5
    // near-identical `case` bodies with one lookup + one dispatch.
    //
    // Deliberately excluded from this table (kept as their own case
    // bodies, not an oversight): Egg(6) computes its voyage endpoint X
    // from LIVE state (`lives_`) at grant time -- not expressible
    // as fixed table data without a per-entry function hook, which would
    // cost more real complexity than a single type is worth collapsing.
    // BulletPack(29) has a real immediate side effect
    // (`bulletCount_ = kBulletCap`) BEFORE deactivating, unlike every
    // other pickup here (whose reward is deferred to voyage completion)
    // -- same reasoning, left open-coded. This mirrors the pilot's own
    // "table the uniform majority, leave genuinely special cases
    // open-coded" precedent rather than forcing a false-generic shape.
    private struct BasicPickupHandler
    {
        public ObjectType Type = new();
        public InteractionSystem.VoyageKind VoyageKind;
        public int VoyageIcon;
        public float EndX;
        public float EndY;
        public bool SpawnsSparkleBurst;

        public BasicPickupHandler() { }

        public BasicPickupHandler(ObjectType type = default, InteractionSystem.VoyageKind voyageKind = default, int voyageIcon = default, float endX = default, float endY = default, bool spawnsSparkleBurst = default)
        {
            Type = type;
            VoyageKind = voyageKind;
            VoyageIcon = voyageIcon;
            EndX = endX;
            EndY = endY;
            SpawnsSparkleBurst = spawnsSparkleBurst;
        }
    }
    private static readonly BasicPickupHandler[] kBasicPickupHandlers = [
        new(ObjectType.ObjectType5, InteractionSystem.VoyageKind.Treasure, 6, 430.0f, 430.0f, true),    // treasure, Decor.cpp:5956
        new(ObjectType.ObjectType49, InteractionSystem.VoyageKind.Key1, 215, 520.0f, 418.0f, true),     // key 1, Decor.cpp:5971
        new(ObjectType.ObjectType50, InteractionSystem.VoyageKind.Key2, 222, 530.0f, 418.0f, true),     // key 2, Decor.cpp:5986
        new(ObjectType.ObjectType51, InteractionSystem.VoyageKind.Key3, 229, 540.0f, 418.0f, true),     // key 3, Decor.cpp:6001
        new(ObjectType.ObjectType55, InteractionSystem.VoyageKind.Dynamite, 252, 505.0f, 414.0f, false), // dynamite, Decor.cpp:6123-6125
        ];

    private static bool IsCrate(MobileObjSpec obj)
    {
        return obj.Active && GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.StaticObstacle;
    }

    // Crates are boxes where they are (a unit cube centred on currentX/Z, from currentY up, at any
    // position along X and Z, as the original's crates rest at any pixel: OR-0022/0023).
    private const float kCrateEps = 1e-3f;

    // A crate's box covers part of raw cell (gx, gy, gz)?
    private static bool CrateAtCell(List<MobileObjSpec> objects, int gx, int gy, int gz, List<MobileObjSpec> except)
    {
        foreach (var other in objects)
        {
            if (!IsCrate(other) || except.Contains(other))
            {
                continue;
            }
            float rawX = other.CurrentX + (float)(WorldRuntime.kWorldCenterX);
            float rawZ = other.CurrentZ + (float)(WorldRuntime.kWorldCenterZ);
            if ((int)(Std.Lround(other.CurrentY)) == gy &&
                MathF.Abs(rawX - (float)(gx)) < 1.0f - kCrateEps &&
                MathF.Abs(rawZ - (float)(gz)) < 1.0f - kCrateEps)
            {
                return true;
            }
        }
        return false;
    }

    // Whether a crate's box (not one of `except`) holds Blupi's collision point at relative (x, z)
    // between his feet and his head standing at y: where he cannot stand (BlupiController's
    // IsCrateAt, the same test).
    private static bool CrateBoxHoldsBlupi(List<MobileObjSpec> objects, float x, float y, float z, List<MobileObjSpec> except)
    {
        const float kFeet = 0.05f;
        const float kHead = 49.0f / 64.0f; // BlupiController::kHeadHeight
        foreach (var other in objects)
        {
            if (IsCrate(other) && !except.Contains(other) &&
                MathF.Abs(other.CurrentX - x) < 0.5f && MathF.Abs(other.CurrentZ - z) < 0.5f &&
                other.CurrentY < y + kHead && other.CurrentY + 1.0f > y + kFeet)
            {
                return true;
            }
        }
        return false;
    }

    // `seed` and every crate linked to it (Decor::SearchLinkCaisse): crates whose boxes touch (1 px)
    // an already linked one, at or above the seed's row; for a pull only those within 32 px of
    // the seed along the axis (the stack on it). In 3D they must also share the push's lane
    // (overlap across it): a crate beside the lane is not dragged along.
    private static List<MobileObjSpec> CrateGroup(List<MobileObjSpec> objects, MobileObjSpec seed, int axis, bool pulled)
    {
        var along = (MobileObjSpec o) => { return axis == 0 ? o.CurrentX : o.CurrentZ; };
        var across = (MobileObjSpec o) => { return axis == 0 ? o.CurrentZ : o.CurrentX; };
        const float kTouch = 1.0f + 1.0f / 64.0f;
        List<MobileObjSpec> linked = [seed];
        for (bool added = true; added;)
        {
            added = false;
            foreach (var other in objects)
            {
                if (!IsCrate(other) || linked.Contains(other) ||
                    other.CurrentY < seed.CurrentY - 0.5f ||
                    MathF.Abs(across(other) - across(seed)) >= 1.0f - kCrateEps ||
                    (pulled && MathF.Abs(along(other) - along(seed)) > 0.5f))
                {
                    continue;
                }
                foreach (var member in linked)
                {
                    if (MathF.Abs(along(other) - along(member)) <= kTouch &&
                        MathF.Abs(across(other) - across(member)) <= kTouch &&
                        MathF.Abs(other.CurrentY - member.CurrentY) <= kTouch)
                    {
                        linked.Add(other);
                        added = true;
                        break;
                    }
                }
            }
        }
        return linked;
    }

    // Solid for a crate (DecorDetect): a block with a collision mask, or outside the world.
    private static bool CrateBlockSolid(World world, int gx, int gy, int gz)
    {
        int n = (int)(world.BlocksPerAxis);
        if (gx < 0 || gy < 0 || gz < 0 || gx >= n || gy >= n || gz >= n)
        {
            return true;
        }
        var block =
            world.GetBlock((ushort)(gx), (ushort)(gy), (ushort)(gz));
        return !block.IsAir && BlockDefinitionRegistry.Instance.Get(block.Type).CollisionMask != 0;
    }

    // The raw cells a span [lo, hi] (raw, centre-anchored cells) overlaps.
    private static void CellSpan(float lo, float hi, out int first, out int last)
    {
        first = (int)(MathF.Floor(lo + 0.5f + kCrateEps));
        last = (int)(MathF.Floor(hi + 0.5f - kCrateEps));
    }

    // Whether a crate box centred at raw (rx, rz), row y, overlaps a solid block.
    private static bool CrateBoxHitsBlock(World world, float rx, int y, float rz)
    {
        int x0, x1, z0, z1;
        CellSpan(rx - 0.5f, rx + 0.5f, out x0, out x1);
        CellSpan(rz - 0.5f, rz + 0.5f, out z0, out z1);
        for (int gx = x0; gx <= x1; ++gx)
            for (int gz = z0; gz <= z1; ++gz)
            if (CrateBlockSolid(world, gx, y, gz))
            return true;
        return false;
    }

    // Support under a crate box at raw (rx, rz), row y (Decor::TestPushOneCaisse): each of its
    // bottom's corner patches, 20 px square, stands on a solid block or on a crate below. A crate
    // may so overhang an edge by up to 20 px, as the original's.
    private static bool CrateSupported(World world, List<MobileObjSpec> objects, float rx, int y, float rz, List<MobileObjSpec> group)
    {
        const float kPatch = 20.0f / 64.0f;
        foreach (float sx in (float[])[-1.0f, 1.0f])
        {
            foreach (float sz in (float[])[-1.0f, 1.0f])
            {
                float px0 = sx < 0.0f ? rx - 0.5f : rx + 0.5f - kPatch;
                float pz0 = sz < 0.0f ? rz - 0.5f : rz + 0.5f - kPatch;
                bool held = false;
                int x0, x1, z0, z1;
                CellSpan(px0, px0 + kPatch, out x0, out x1);
                CellSpan(pz0, pz0 + kPatch, out z0, out z1);
                for (int gx = x0; gx <= x1 && !held; ++gx)
                    for (int gz = z0; gz <= z1 && !held; ++gz)
                    held = CrateBlockSolid(world, gx, y - 1, gz);
                foreach (var other in objects)
                {
                    if (held)
                        break;
                    if (!IsCrate(other) || group.Contains(other) ||
                        (int)(Std.Lround(other.CurrentY)) != y - 1)
                        continue;
                    float ox = other.CurrentX + (float)(WorldRuntime.kWorldCenterX);
                    float oz = other.CurrentZ + (float)(WorldRuntime.kWorldCenterZ);
                    held = px0 + kPatch > ox - 0.5f + kCrateEps && px0 < ox + 0.5f - kCrateEps &&
                        pz0 + kPatch > oz - 0.5f + kCrateEps && pz0 < oz + 0.5f - kCrateEps;
                }
                if (!held)
                    return false;
            }
        }
        return true;
    }

    // Whether every crate of `group` can move by `delta` along `axis` (0: X, 2: Z): its box free
    // of blocks and of the other crates, and the seed row's crates supported where they arrive
    // (Decor::TestPushCaisse: all or nothing).
    private static bool CrateGroupCanMove(WorldRuntime worldRuntime, List<MobileObjSpec> objects, List<MobileObjSpec> group, int axis, float delta)
    {
        var world = worldRuntime.GetWorld();
        float seedY = group[0].CurrentY;
        foreach (var member in group)
        {
            float rx = member.CurrentX + (float)(WorldRuntime.kWorldCenterX) + (axis == 0 ? delta : 0.0f);
            float rz = member.CurrentZ + (float)(WorldRuntime.kWorldCenterZ) + (axis == 2 ? delta : 0.0f);
            int y = (int)(Std.Lround(member.CurrentY));
            if (y < 1 || CrateBoxHitsBlock(world, rx, y, rz))
            {
                return false;
            }
            // The solid BigDecor stop a crate as blocks do (Q-014): its cube against their boxes.
            foreach (var box in worldRuntime.SolidBigDecorBoxes())
            {
                if (rx + 0.5f - kCrateEps > box.MinX && rx - 0.5f + kCrateEps < box.MaxX &&
                    rz + 0.5f - kCrateEps > box.MinZ && rz - 0.5f + kCrateEps < box.MaxZ &&
                    (float)(y) + 1.0f > box.MinY && (float)(y) < box.MaxY)
                {
                    return false;
                }
            }
            foreach (var other in objects)
            {
                if (!IsCrate(other) || group.Contains(other) ||
                    (int)(Std.Lround(other.CurrentY)) != y)
                {
                    continue;
                }
                float ox = other.CurrentX + (float)(WorldRuntime.kWorldCenterX);
                float oz = other.CurrentZ + (float)(WorldRuntime.kWorldCenterZ);
                if (MathF.Abs(ox - rx) < 1.0f - kCrateEps && MathF.Abs(oz - rz) < 1.0f - kCrateEps)
                {
                    return false;
                }
            }
            if (MathF.Abs(member.CurrentY - seedY) < 0.5f && !CrateSupported(world, objects, rx, y, rz, group))
            {
                return false;
            }
        }
        return true;
    }

    // Opens a door tile (plan.md E3D-MIG-160/162, real `Decor::OpenDoor`,
    // ~11667): removes the tile from the terrain grid (becomes passable)
    // and spawns a transient ObjectType22 at that cell (real
    // `table_bridge`-style slide, handled by this file's own
    // ObjectType22 branch in the main Update() loop, not the generic
    // patrol system) so it visually slides up and out of the way
    // instead of just vanishing. Real channel 33. Shared by both the
    // key-gated (160) and treasure-gated (162) door families --
    // opening itself is identical, only the trigger condition differs.
    // The slide shows the door's own icon on the object channel, as
    // the real OpenDoor sets `channel = Object; icon = m_decor[..].icon`
    // (a block type is its object-m.png icon, so it goes in visualIcon).
    private static void OpenDoorAt(WorldRuntime worldRuntime, int gx, int gy, int gz, Sound sound)
    {
        ushort doorIcon = worldRuntime.GetWorld().GetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz))
            .Type;
        worldRuntime.GetWorldMutable().SetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz),
            Block.Make(BlockTypes.Air));

        MobileObjSpec slide = new();
        slide.Type = ObjectType.ObjectType22;
        slide.PosStartX = slide.PosEndX = slide.CurrentX =
            (float)(gx) - (float)(WorldRuntime.kWorldCenterX);
        slide.PosStartY = slide.PosEndY = slide.CurrentY = (float)(gy);
        slide.PosStartZ = slide.PosEndZ = slide.CurrentZ =
            (float)(gz) - (float)(WorldRuntime.kWorldCenterZ);
        slide.Phase = 0.0f;
        slide.VisualIcon = doorIcon;
        slide.Active = true;

        var objects = worldRuntime.GetMobileObjectsMutable();
        bool placed = false;
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(slide);
                placed = true;
                break;
            }
        }
        if (!placed)
        {
            objects.Add(slide);
        }
        sound.PlayAt(SoundChannel.SoundChannel33, slide.CurrentX, slide.CurrentY, slide.CurrentZ);
    }

    // Real Decor::OpenDoorsTresor (~11642): scans the whole grid,
    // opening every treasure-gated door (icon 421+N) whose
    // requirement N is now met. Shared by the real per-pickup trigger
    // (called from ApplyVoyageReward() the instant a treasure voyage
    // completes, plan.md `158`) and
    // InteractionSystem::CheatAllTreasure() below, which needs the
    // exact same scan after crediting every treasure at once.
    private static void ScanAndOpenTreasureDoors(WorldRuntime worldRuntime, int treasuresCollected, Sound sound)
    {
        var terrain = worldRuntime.GetWorldMutable();
        int axis = (int)(terrain.BlocksPerAxis);
        for (int gx = 0; gx < axis; ++gx)
        {
            for (int gy = 0; gy < axis; ++gy)
            {
                for (int gz = 0; gz < axis; ++gz)
                {
                    var icon = terrain.GetBlock((ushort)(gx), (ushort)(gy),
                        (ushort)(gz))
                        .Type;
                    if (icon >= 421 && icon <= 420 + treasuresCollected)
                    {
                        OpenDoorAt(worldRuntime, gx, gy, gz, sound);
                    }
                }
            }
        }
    }

    // Real shared patrol-turn mechanic (plan.md E3D-MIG-131,
    // `Decor::MoveObjectStepLine`, verified directly against
    // Decor.cpp:8005-8141): a 4-phase cycle -- 1=dwell at posStart for
    // timeStopStartTicks, 2=advance to posEnd over stepAdvanceTicks,
    // 3=dwell at posEnd for timeStopEndTicks, 4=recede back over
    // stepRecedeTicks, then loop to 1. The real position update is
    // linear interpolation on the elapsed-time fraction (not per-tick
    // accumulation), so it can't drift -- reproduced here with a
    // normalized `t` in [0,1] rather than the real integer pixel math,
    // same effect. Ticks are at the 20Hz reference rate (same
    // convention as MobileObjSpec::phase). Applies to every MoveObject
    // EXCEPT platform lifts/crates, which keep their own existing
    // speed-based ping-pong patrol (see the two branches above) --
    // callers gate that exclusion, not this function. A no-op if
    // posStart==posEnd is the caller's responsibility too (matches the
    // real guard exactly -- see Update()'s call site).
    private const float kTicksPerSecond = 20.0f;

    // INFRA-006 7th family (plan.md §7): per-type terminal behavior at
    // the shared AdvancePatrolStep() arrival junction. These are the
    // only three ObjectTypes that override the normal "start dwelling at
    // posEnd" behavior after an advance. Keeping the action as table
    // data makes adding or auditing such an exception local to this
    // list, rather than extending the generic patrol state machine with
    // another open-coded type comparison.
    private enum PatrolArrivalAction : byte
    {
        None,
        Deactivate,
        StickAtDestination,
    }

    private struct PatrolArrivalHandler
    {
        public ObjectType Type = new();
        public PatrolArrivalAction Action = new();

        public PatrolArrivalHandler() { }

        public PatrolArrivalHandler(ObjectType type = default, PatrolArrivalAction action = default)
        {
            Type = type;
            Action = action;
        }
    }

    private static readonly PatrolArrivalHandler[] kPatrolArrivalHandlers = [
    // Fired projectile / rising water bubble: ObjectDelete as soon
    // as the precomputed clear path ends (Decor.cpp:8095-8098).
        new(ObjectType.ObjectType23, PatrolArrivalAction.Deactivate),
    new(ObjectType.ObjectType15, PatrolArrivalAction.Deactivate),
    // Goo: stop at the landing point instead of ever receding
    // (Decor.cpp:8099-8104).
    new(ObjectType.ObjectType34, PatrolArrivalAction.StickAtDestination),
    ];

    private static PatrolArrivalAction GetPatrolArrivalAction(ObjectType type)
    {
        foreach (var handler in kPatrolArrivalHandlers)
        {
            if (handler.Type == type)
            {
                return handler.Action;
            }
        }
        return PatrolArrivalAction.None;
    }

    // Each phase lasts one tick longer than its count (BD-0010 follow-up): the original advances
    // a phase's time while it is short of its end (time < timeStopStart; posCurrent != posEnd)
    // and only on the next tick sees it done and switches (Decor.cpp:8065-8140), so a dwell of N
    // ticks holds N + 1, a move of N ticks moves for N and rests a tick at its end, and the
    // cycle is the four counts plus four.
    private const float kPatrolSwitchTick = 1.0f;

    private static void AdvancePatrolStep(MobileObjSpec obj, float dt)
    {
        float dtTicks = dt * kTicksPerSecond;
        switch (obj.PatrolStep)
        {
            case 1: // dwell at posStart
            obj.PatrolTime += dtTicks;
            if (obj.PatrolTime >= obj.TimeStopStartTicks + kPatrolSwitchTick)
            {
                obj.PatrolStep = 2;
                obj.PatrolTime = 0.0f;
            }
            break;
            case 2: // advance posStart -> posEnd
            {
                obj.PatrolTime += dtTicks;
                float t = (obj.StepAdvanceTicks > 0.0f)
                    ? Std.Min(obj.PatrolTime / obj.StepAdvanceTicks, 1.0f) : 1.0f;
                obj.CurrentX = obj.PosStartX + (obj.PosEndX - obj.PosStartX) * t;
                obj.CurrentY = obj.PosStartY + (obj.PosEndY - obj.PosStartY) * t;
                obj.CurrentZ = obj.PosStartZ + (obj.PosEndZ - obj.PosStartZ) * t;
                if (t >= 1.0f && obj.PatrolTime >= Std.Max(obj.StepAdvanceTicks, 0.0f) + kPatrolSwitchTick)
                {
                    switch (GetPatrolArrivalAction(obj.Type))
                    {
                        case PatrolArrivalAction.Deactivate:
                        obj.Active = false;
                        break;
                        case PatrolArrivalAction.StickAtDestination:
                        obj.PosStartX = obj.PosEndX = obj.CurrentX;
                        obj.PosStartY = obj.PosEndY = obj.CurrentY;
                        obj.PosStartZ = obj.PosEndZ = obj.CurrentZ;
                        goto case PatrolArrivalAction.None;
                        case PatrolArrivalAction.None:
                        obj.PatrolStep = 3;
                        obj.PatrolTime = 0.0f;
                        break;
                    }
                }
                break;
            }
            case 3: // dwell at posEnd
            obj.PatrolTime += dtTicks;
            if (obj.PatrolTime >= obj.TimeStopEndTicks + kPatrolSwitchTick)
            {
                obj.PatrolStep = 4;
                obj.PatrolTime = 0.0f;
            }
            break;
            case 4: // recede posEnd -> posStart
            {
                obj.PatrolTime += dtTicks;
                float t = (obj.StepRecedeTicks > 0.0f)
                    ? Std.Min(obj.PatrolTime / obj.StepRecedeTicks, 1.0f) : 1.0f;
                obj.CurrentX = obj.PosEndX + (obj.PosStartX - obj.PosEndX) * t;
                obj.CurrentY = obj.PosEndY + (obj.PosStartY - obj.PosEndY) * t;
                obj.CurrentZ = obj.PosEndZ + (obj.PosStartZ - obj.PosEndZ) * t;
                if (t >= 1.0f && obj.PatrolTime >= Std.Max(obj.StepRecedeTicks, 0.0f) + kPatrolSwitchTick)
                {
                    obj.PatrolStep = 1;
                    obj.PatrolTime = 0.0f;
                }
                break;
            }
            default:
            obj.PatrolStep = 1;
            obj.PatrolTime = 0.0f;
            break;
        }
    }

    // True once during the frame `prevTicks` crosses `threshold` --
    // real mobile-eggbert fires blupih/blupit's shots on an exact tick
    // equality (`time == Config::ScaleTime(N)`), which a continuously-
    // accumulated float can step past without ever equaling; this is
    // the same "fires exactly once" edge-detection shape used
    // elsewhere in this codebase for tick-gated events.
    private static bool CrossedTick(float prevTicks, float dtTicks, float threshold)
    {
        return prevTicks < threshold && (prevTicks + dtTicks) >= threshold;
    }

    // Real ObjectStart's SearchDistRight-driven travel distance
    // (Decor.cpp:7794-7869, "@note" comment): casts from
    // (gx,gy,gz) one cell at a time in direction (dx,dy,dz), counting
    // consecutive AIR cells until the first solid cell or the world
    // edge. Returns 0 if the very first stepped-to cell is already
    // solid (the real "num3==0" case) -- the caller cancels the shot
    // (no visible projectile) but, per the real ObjectStart code, still
    // plays the attack sound (its `!= -1` sound gate only checks for a
    // free object-pool slot, never whether the raycast found room to
    // travel -- `ObjectStart` returns a valid, non -1 index even on
    // this early-cancel path). One grid cell here == one real 64px
    // mobile-eggbert tile, matching this file's existing world<->grid
    // conversion convention (see WorldRuntime's kMobileTileSize use).
    //
    // A cell stops it only as `Decor::IsBlocIcon` does (Decor.cpp:7522, used by SearchDistRight
    // :7628): every quarter-cell of its collision mask solid, or the vanishing saucer (324)
    // while it is there (`tempSolid`); empty-mask decor and part-blocks let a shot through
    // (BD-0004).
    private static int SearchAirDistance(World world, int gx, int gy, int gz, int dx, int dy, int dz, bool tempSolid = true)
    {
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        int x = gx;
        int y = gy;
        int z = gz;
        int dist = 0;
        while (true)
        {
            x += dx;
            y += dy;
            z += dz;
            if (x < 0 || x >= blocksPerAxis || y < 0 || y >= blocksPerAxis || z < 0 || z >= blocksPerAxis)
            {
                break;
            }
            var block = world.GetBlock((ushort)(x), (ushort)(y),
                (ushort)(z));
            if (!block.IsAir && (BlockDefinitionRegistry.Instance.Get(block.Type).CollisionMask == 0xFFFF ||
                (block.Type == BlockTypes.Temp && tempSolid)))
            {
                break;
            }
            ++dist;
        }
        return dist;
    }

    // Converts a live object's world-space position to a clamped grid
    // cell, matching BlupiController's own kWorldCenterX/Z + lround
    // convention exactly (duplicated here rather than exposed from
    // BlupiController, which keeps its own version private).
    private static void ToGridCell(World world, float wx, float wy, float wz, out int gx, out int gy, out int gz)
    {
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        gx = Std.Clamp((int)(Std.Lround(wx)) + WorldRuntime.kWorldCenterX, 0, blocksPerAxis - 1);
        gy = Std.Clamp((int)(Std.Lround(wy)), 0, blocksPerAxis - 1);
        gz = Std.Clamp((int)(Std.Lround(wz)) + WorldRuntime.kWorldCenterZ, 0, blocksPerAxis - 1);
    }

    // What stops a moving object's step (`Decor::TestPath` -> `DecorDetect`): a block with any
    // solid quarter-cell in its collision mask, or a crate (DecorDetect counts crates). Decor
    // with an empty mask (cobwebs, signs, pillars as decor) and water do not (BD-0004; it used
    // to be any non-air cell).
    private static bool IsSolidAt(WorldRuntime worldRuntime, int gx, int gy, int gz)
    {
        var block = worldRuntime.GetWorld().GetBlock(
            (ushort)(gx), (ushort)(gy), (ushort)(gz));
        if (!block.IsAir && BlockDefinitionRegistry.Instance.Get(block.Type).CollisionMask != 0)
        {
            return true;
        }
        return CrateAtCell(worldRuntime.GetMobileObjects(), gx, gy, gz, []);
    }

    // Spawns a fired-projectile MobileObjSpec (ObjectType23) travelling
    // `dist` grid cells from `obj`'s own position in direction
    // (dirX,dirY,dirZ) (a unit axis vector) -- shared by blupih (straight
    // down) and blupit (horizontal) below. stepAdvanceTicks reuses the
    // real ObjectStart formula directly (Decor.cpp:7866:
    // `ScaleTime(abs(speed*dist/64))`, speed magnitude 5 for both real
    // callers here): since one grid cell already equals one real 64px
    // tile, `dist` (in cells) IS the real formula's `dist/64` term, so
    // `5.0f * dist` ticks is a direct, non-approximated transcription,
    // not an invented pacing constant. patrolStep starts at 2 (advance),
    // skipping the dwell entirely, matching real ObjectStart's own
    // `step=2; time=0` initialization (a fresh shot never dwells at its
    // spawn point).
    private static MobileObjSpec MakeBullet(MobileObjSpec obj, float dirX, float dirY, float dirZ, float dist)
    {
        MobileObjSpec bullet = new();
        bullet.Type = ObjectType.ObjectType23;
        bullet.PosStartX = bullet.CurrentX = obj.CurrentX;
        bullet.PosStartY = bullet.CurrentY = obj.CurrentY;
        bullet.PosStartZ = bullet.CurrentZ = obj.CurrentZ;
        bullet.PosEndX = obj.CurrentX + dirX * (float)(dist);
        bullet.PosEndY = obj.CurrentY + dirY * (float)(dist);
        bullet.PosEndZ = obj.CurrentZ + dirZ * (float)(dist);
        bullet.PatrolStep = 2;
        bullet.PatrolTime = 0.0f;
        bullet.StepAdvanceTicks = 5.0f * (float)(dist);
        return bullet;
    }

    // Treasure/collectible sparkle burst (plan.md VISUAL-012,
    // ObjectType39) -- confirmed via a direct source read
    // (`Decor.cpp:5948-5960`, the real ObjectType5/treasure-collect
    // site): 4 `ObjectStart(pos, ObjectType39, speed)` calls
    // (`speed ∈ {-60,60,10,-10}`, encoding up/down/+X/-X) at the
    // collected object's own position, no pre-offset -- same real
    // `SearchDistRight()` short-circuit as Invert's burst
    // (`Decor.cpp:7628-7653`, flat 500 real-px for this GalaxyEggbert::Def::ObjectType
    // too), same 64px-per-tile conversion, same real screen-Y-to-
    // world-Y sign flip. Appends directly to pendingSpawns since,
    // unlike Invert's grant/expiry (fired from the game class after
    // this class's own Update() has already returned), the real
    // treasure-collect site is INSIDE this class's own per-object
    // loop, so the existing deferred-spawn flush at the end of
    // Update() already covers it.
    private static void AppendSparkleBurst(float x, float y, float z, List<MobileObjSpec> pendingSpawns)
    {
        // Real behavior (`Decor::ObjectStart()`, same as the Invert
        // burst's own updated comment) -- spawns exactly AT the
        // collected object's position (no pre-offset, matching
        // Invert's GRANT shape) and slides toward a 500px-out posEnd
        // over 78 ticks, self-deleting at phase>=11 (see below) long
        // before actually arriving.
        const float kReach = 500.0f / 64.0f;
        ReadOnlySpan<Float3> dirs =
        [
            new(0.0f, 1.0f, 0.0f),  // up
            new(0.0f, -1.0f, 0.0f), // down
            new(1.0f, 0.0f, 0.0f),  // +X (real "right")
            new(-1.0f, 0.0f, 0.0f), // -X (real "left")
        ];
        foreach (var dir in dirs)
        {
            MobileObjSpec spec = new();
            spec.Type = ObjectType.ObjectType39;
            spec.Active = true;
            spec.Phase = 0.0f;
            spec.CurrentX = spec.PosStartX = x;
            spec.CurrentY = spec.PosStartY = y;
            spec.CurrentZ = spec.PosStartZ = z;
            spec.PosEndX = x + dir[0] * kReach;
            spec.PosEndY = y + dir[1] * kReach;
            spec.PosEndZ = z + dir[2] * kReach;
            spec.PatrolStep = 2; // real step=2, matches SpawnInvertBurst()'s own spawn
            spec.PatrolTime = 0.0f;
            spec.StepAdvanceTicks = 78.0f;
            pendingSpawns.Add(spec);
        }
    }

    // Explosion flash (plan.md VISUAL-008, ObjectType8 SmallShake /
    // ObjectType10 BigShake) -- a single instance spawned exactly at
    // the given position, no offset (real `ObjectStart(pos, type, 0)`
    // -- speed=0 means no direction/offset encoding, same reasoning
    // as `SpawnFanHitFlash()`). Two real, independent trigger sites
    // share this exact spawn shape: `Decor::DynamiteStart()`
    // (`Decor.cpp:9065`, ObjectType8, once per blast in the 9-blast
    // sequence) and the generic-hazard contact-kill site
    // (`Decor.cpp:5797-5816`, already this engine's own registry-backed
    // genericContactHazard block, plan.md CAM-008/009 -- ObjectType10
    // for fish/17 and bird/20 specifically, paired with the
    // already-wired BigShake; ObjectType8 for every other hazard
    // type, paired with SmallShake). Appends directly to pendingSpawns
    // since both real spawn sites are INSIDE this class's own
    // per-object loop.
    private static void AppendExplosionFlash(ObjectType type, float x, float y, float z, List<MobileObjSpec> pendingSpawns)
    {
        MobileObjSpec spec = new();
        spec.Type = type;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = x;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = y;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;
        pendingSpawns.Add(spec);
    }

    // Bullet-hit splat effect (plan.md VISUAL-009, ObjectType98/99/100
    // -- despite Def/ObjectType.hpp's own "water splash" doc comments,
    // the ONLY real spawn site is `Decor::StartSploutchGlu()`
    // (`Decor.cpp:7763-7789`), called exactly once, from the
    // ObjectType23-bullet-kills-Blupi block (`Decor.cpp:5914-5947`,
    // already this class's own `ObjectType23` contact-death branch) --
    // a scattered 7-instance splat (1x98, 4x99, 2x100), each at a
    // small fixed real-pixel offset from the bullet's own position,
    // all `speed=0` (static, no offset/interpolation, same shape as
    // `SpawnFanHitFlash()`). Real self-delete: phase>=10 (98), >=13
    // (99), >=18 (100). Appends directly to pendingSpawns since, like
    // the treasure sparkle above, the real spawn site is INSIDE this
    // class's own per-object loop.
    private static void AppendSplatEffect(float x, float y, float z, List<MobileObjSpec> pendingSpawns)
    {
        float k = 64.0f; // real px-per-tile scale
        (ObjectType Type, float Dx, float Dy)[] splats =
        [
            (ObjectType.ObjectType98, 0.0f / k, 0.0f / k),
            (ObjectType.ObjectType99, 15.0f / k, -20.0f / k),
            (ObjectType.ObjectType99, -20.0f / k, -18.0f / k),
            (ObjectType.ObjectType99, 23.0f / k, 18.0f / k),
            (ObjectType.ObjectType99, -15.0f / k, 18.0f / k),
            (ObjectType.ObjectType100, 32.0f / k, -10.0f / k),
            (ObjectType.ObjectType100, -28.0f / k, -15.0f / k),
        ];
        foreach (var splat in splats)
        {
            MobileObjSpec spec = new();
            spec.Type = splat.Type;
            spec.Active = true;
            spec.Phase = 0.0f;
            spec.CurrentX = spec.PosStartX = spec.PosEndX = x + splat.Dx;
            spec.CurrentY = spec.PosStartY = spec.PosEndY = y + splat.Dy;
            spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;
            pendingSpawns.Add(spec);
        }
    }

    // Blupih (ObjectType32, plan.md E3D-MIG-134) attack: verified
    // directly against Decor.cpp:8878-8886 -- during a turn-dwell
    // (step 1 or 3), at dwell-frame 21 exactly, drops one ObjectType23
    // straight down via `ObjectStart(pos, ObjectType23, 55)` (the real
    // speed encoding's >50 branch always means "straight down",
    // magnitude 55-50=5 -- see SearchAirDistance's own comment for why
    // aiming at Blupi is never modeled: it isn't real behavior).
    private static void FireBlupihShot(MobileObjSpec obj, World world, Sound sound, List<MobileObjSpec> pendingSpawns)
    {
        int gx, gy, gz;
        ToGridCell(world, obj.CurrentX, obj.CurrentY, obj.CurrentZ, out gx, out gy, out gz);
        int dist = SearchAirDistance(world, gx, gy, gz, 0, -1, 0);
        sound.PlayAt(SoundChannel.SoundChannel52, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
        if (dist > 0)
        {
            pendingSpawns.Add(MakeBullet(obj, 0.0f, -1.0f, 0.0f, dist));
        }
    }

    // Blupit (ObjectType33, plan.md E3D-MIG-134) attack: verified
    // directly against Decor.cpp:8928-8969 -- fires two horizontal
    // shots per turn-dwell bracketing the turn, one at dwell-frame 3,
    // one at dwell-frame 21 (see the two CrossedTick() call sites in
    // Update() below, which pick `dirXSign` for each per the real
    // if/else condition and pass it here). Just the raycast+spawn+sound
    // half of the real ObjectStart call, mirroring FireBlupihShot's
    // shape for the horizontal case.
    // A creature's shot, along its patrol's axis (X or Z, whichever it walks along: in 3D a
    // creature can patrol along Z) toward `dirSign`.
    private static void FireBlupitShot(MobileObjSpec obj, float dirSign, bool alongZ, World world, Sound sound, List<MobileObjSpec> pendingSpawns)
    {
        int gx, gy, gz;
        ToGridCell(world, obj.CurrentX, obj.CurrentY, obj.CurrentZ, out gx, out gy, out gz);
        int sign = (dirSign > 0.0f) ? 1 : -1;
        int dist = SearchAirDistance(world, gx, gy, gz, alongZ ? 0 : sign, 0, alongZ ? sign : 0);
        sound.PlayAt(SoundChannel.SoundChannel52, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
        if (dist > 0)
        {
            pendingSpawns.Add(MakeBullet(obj, alongZ ? 0.0f : dirSign, 0.0f, alongZ ? dirSign : 0.0f, dist));
        }
    }

    // Contact as Decor::MoveObjectDetect has it (Decor.cpp, "src"/"src3" boxes; it replaced a
    // 0.7-cell sphere, BD-0021): Blupi 28 px across (pos+16..+44) and from 11 to 58 px below
    // the top of his cell; an object 28 px across and, by type, the bottom 24 px of its cell
    // (most), the top 24 (the hanging mine, 3), the middle 28 (fish 17, bird 20, wasp 44, big
    // creature 54), or a bullet (23) 16 px across from 10 to 28. Across is X and Z alike in
    // 3D. dx/dy/dz: object minus Blupi, in cells, y up; both stand on their cells' floors.
    // `widen`/`above`/`below` grow Blupi's box (the still mine's near-miss box: 20 px each
    // side, 40 above, 30 below).
    private static bool MoveObjectTouches(ObjectType type, float dx, float dy, float dz, float widen = 0.0f, float above = 0.0f, float below = 0.0f)
    {
        var @object = InteractionSystem.ObjectContactBox(type,0,0,0);
        var blupi = InteractionSystem.BlupiContactBox(0,0,0,widen,above,below);
        float reach = blupi.MaxX + @object.MaxX;
        return MathF.Abs(dx) < reach && MathF.Abs(dz) < reach &&
            @object.MaxY + dy > blupi.MinY && @object.MinY + dy < blupi.MaxY;
    }

    // Real `BlupiElectro` aura (plan.md `068`, Decor.cpp:9610-9638,
    // mobile-eggbert-reference/10-blupi-mechanics.md §9): while
    // `m_blupiCloud` (this engine's GalaxyEggbert::Def::SecretPower::Cloud) is active,
    // instantly destroys small enemies within 40px of Blupi's own
    // box -- an offensive aura Blupi carries, unrelated to the
    // `Blitz` lightning HAZARD despite the similarly-named real
    // function. Real check expands Blupi's own box by 40px; modeled
    // as a circular radius (same simplification as every other
    // proximity test in this file) combining that 40px real
    // expansion with a 32px half-tile (Blupi's own box is measured
    // from its center here, not its edge) -- the "half-tile + real
    // px offset, /64" combination.
    // The Cloud's arc (Decor::BlupiElectro, Decor.cpp:9614-9634): the enemy's box (28 px wide)
    // meets Blupi's inflated by 16 + 40 px: centres within 100 px across, 87 px up or down. In
    // 3D the reach across holds on X and on Z.
    private const float kCloudAuraAcross = 100.0f / 64.0f;
    private const float kCloudAuraUpDown = 87.0f / 64.0f;

    // Follower wake (ObjectType96, plan.md E3D-MIG-137, Decor.cpp:9646-9678 MoveObjectFollow):
    // the original's box -- the follower's cell padded by 100 px on every side against
    // Blupi's 16-44 px strip, 11-58 px under his top: 144 px either way across (on X and on Z
    // alike in 3D), from 149 px with the star over him to 158 under (BD-0053; it replaced a
    // sphere of 132 px, which left stars two cells off on a diagonal or two over him asleep).
    private const float kFollowerWakeAcross = 144.0f / 64.0f;
    private const float kFollowerWakeOver = 149.0f / 64.0f;
    private const float kFollowerWakeUnder = 158.0f / 64.0f;

    // Real follower homing speed (ObjectType97, Decor.cpp:8025-8044):
    // exactly 1 real px/tick, independently per axis (a Chebyshev-
    // style step-toward, NOT a normalized diagonal), at the same 20Hz
    // reference tick rate MoveObjectStepLine itself runs at (matching
    // AdvancePatrolStep's own convention) -- a direct, non-
    // approximated transcription via the same 64px/cell grid
    // conversion used throughout this file.
    private const float kFollowerHomingSpeed = 20.0f / 64.0f;

    // The crate (ObjectType12) right in front of Blupi along his facing axis and at his
    // height, close enough to hold and pull (the original's CaisseInFront()), or nullptr.
    // facingX/Z: his facing direction (sin yaw, -cos yaw). maxAhead: the farthest centre-to-
    // centre distance along the axis that counts.
    public static MobileObjSpec? CrateInFront(WorldRuntime worldRuntime, float blupiX, float blupiY, float blupiZ, float facingX, float facingZ, float maxAhead = 2.2f)
    {
        bool alongX = MathF.Abs(facingX) > MathF.Abs(facingZ);
        if (MathF.Abs(MathF.Abs(facingX) - MathF.Abs(facingZ)) < 0.2f)
        {
            return null; // facing diagonally: no crate is in front
        }
        float sign = alongX ? (facingX > 0.0f ? 1.0f : -1.0f) : (facingZ > 0.0f ? 1.0f : -1.0f);
        // The nearest one: of a row of crates he holds the one touching him (D50).
        MobileObjSpec? nearest = null;
        float nearestAhead = 0.0f;
        foreach (var obj in worldRuntime.GetMobileObjects())
        {
            if (!IsCrate(obj) || MathF.Abs(obj.CurrentY - blupiY) >= 0.5f)
            {
                continue;
            }
            float ahead = (alongX ? obj.CurrentX - blupiX : obj.CurrentZ - blupiZ) * sign;
            float aside = alongX ? obj.CurrentZ - blupiZ : obj.CurrentX - blupiX;
            if (ahead > 0.3f && ahead < maxAhead && MathF.Abs(aside) < 0.6f && (nearest is null || ahead < nearestAhead))
            {
                nearest = obj;
                nearestAhead = ahead;
            }
        }
        return nearest;
    }

    public CratePushOutput UpdateCratePush(float dt, WorldRuntime worldRuntime, CratePushInput @in)
    {
        // As the original (Decor.cpp:6130-6248, 3386-3470, 9321-9507): every tick of Push or Pop Blupi
        // moves CaisseGetMove pixels and the crate group is put against him if all of it fits there
        // (blocks, other crates, the corner support); if not, nothing moves. Crates rest wherever
        // they stop; letting go stops them at once (OR-0021/0022/0023 overturned the whole-cell moves
        // of M3D-0001).

        var objects = worldRuntime.GetMobileObjectsMutable();
        var alongOf = (int axis, MobileObjSpec o) => { return axis == 0 ? o.CurrentX : o.CurrentZ; };
        var acrossOf = (int axis, MobileObjSpec o) => { return axis == 0 ? o.CurrentZ : o.CurrentX; };
        bool faceAlongX = MathF.Abs(@in.FacingX) > MathF.Abs(@in.FacingZ);
        int axis = faceAlongX ? 0 : 2;
        float side = faceAlongX ? (@in.FacingX > 0.0f ? 1.0f : -1.0f) : (@in.FacingZ > 0.0f ? 1.0f : -1.0f);
        bool wantPush = @in.CanPush && @in.OnGround && @in.WalkingForward && !@in.Holding;
        bool wantPull = @in.CanPush && @in.OnGround && @in.Holding && @in.PullingBack;

        MobileObjSpec? seed = null;
        if (wantPush || @in.Holding)
        {
            seed = CrateInFront(worldRuntime, @in.BlupiX, @in.BlupiY, @in.BlupiZ, @in.FacingX,
                @in.FacingZ, @in.Holding ? 1.1f : kEngageGap);
            // A push needs him walking into the crate's face, not grazing its corner.
            if (seed != null && wantPush && MathF.Abs(acrossOf(axis, seed!) - (axis == 0 ? @in.BlupiZ : @in.BlupiX)) >= 0.5f)
            {
                seed = null;
            }
        }
        int action = seed == null ? 0 : (wantPush ? 1 : (wantPull ? 2 : 0));
        if (action != crateAction_)
        {
            crateActionSeconds_ = 0.0f;
            crateAction_ = action;
        }

        bool moved = false;
        if (action != 0)
        {
            bool pulled = action == 2;
            List<MobileObjSpec> group = CrateGroup(objects, seed!, axis, pulled);
            float speed = CellsPerSecond(pulled ? kPullMaxPixels : kPushMaxPixels, (int)(group.Count),
                @in.Power, crateActionSeconds_);
            float delta = (pulled ? -side : side) * speed * dt;
            bool blupiFree = true;
            if (pulled)
            {
                // He backs away with it: room for him where it puts him (blocks, other crates).
                float blupiAlong = alongOf(axis, seed!) + delta - side * kContactGap;
                float toX = axis == 0 ? blupiAlong : @in.BlupiX;
                float toZ = axis == 2 ? blupiAlong : @in.BlupiZ;
                blupiFree = (@in.BlupiClearAt is null || @in.BlupiClearAt(toX, @in.BlupiY, toZ)) &&
                    !CrateBoxHoldsBlupi(objects, toX, @in.BlupiY, toZ, group);
            }
            if (blupiFree && CrateGroupCanMove(worldRuntime, objects, group, axis, delta))
            {
                foreach (var member in group)
                {
                    if (axis == 0) member.CurrentX += delta;
                    else member.CurrentZ += delta;
                }
                moved = true;
            }
            else if (blupiFree)
            {
                // Blocked: off its lane by a sliver, it slides into the lane first (M3D-0002).
                float across = acrossOf(axis, seed!);
                float off = across - Std.Round(across);
                float slide = -Std.CopySign(Std.Min(MathF.Abs(off), MathF.Abs(delta)), off);
                int acrossAxis = axis == 0 ? 2 : 0;
                if (MathF.Abs(off) > 1e-5f && MathF.Abs(off) <= kLaneSlide &&
                    CrateGroupCanMove(worldRuntime, objects, group, acrossAxis, slide))
                {
                    foreach (var member in group)
                    {
                        if (acrossAxis == 0) member.CurrentX += slide;
                        else member.CurrentZ += slide;
                    }
                    moved = true;
                }
            }
        }
        crateActionSeconds_ += dt;
        if (action == 2 && !moved)
        {
            // A pull that cannot go is the original's Stop (Decor.cpp:6239-6243): the next pull
            // starts over from rest, its CaisseGetMove ramp again from phase 0.
            crateAction_ = 0;
            crateActionSeconds_ = 0.0f;
        }

        var @out = new CratePushOutput();
        if (seed != null && (action != 0 || @in.Holding))
        {
            float targetAlong = alongOf(axis, seed!) - side * kContactGap;
            float targetAcross = acrossOf(axis, seed!);
            float blupiAlong = axis == 0 ? @in.BlupiX : @in.BlupiZ;
            float blupiAcross = axis == 0 ? @in.BlupiZ : @in.BlupiX;
            // Held only while he stands at the crate (not thrown off it, killed, jumping).
            if (@in.OnGround && MathF.Abs(blupiAlong - targetAlong) < 0.6f &&
                MathF.Abs(blupiAcross - targetAcross) < 0.6f && MathF.Abs(@in.BlupiY - seed.CurrentY) < 0.5f)
            {
                @out.HoldBlupi = true;
                @out.BlupiX = axis == 0 ? targetAlong : targetAcross;
                @out.BlupiZ = axis == 2 ? targetAlong : targetAcross;
                @out.FaceX = axis == 0 ? side : 0.0f;
                @out.FaceZ = axis == 2 ? side : 0.0f;
            }
        }
        // Push stays on against a crate that cannot go (the original's Push while he marches into
        // it); Pop only while the crate follows him (a blocked pull is the original's Stop).
        @out.Pushing = action == 1 && @out.HoldBlupi;
        @out.Pulling = action == 2 && moved && @out.HoldBlupi;
        crateBeingPushedThisFrame_ = @out.Pushing;
        cratePush_ = @out;
        return @out;
    }

    // Galaxy HUD addition (owner 2026-11-08): straight-line distance in world blocks,
    // excluding collected chests even while their reward is still flying to the HUD.
    public static float? NearestTreasureDistance(WorldRuntime world, float x, float y, float z)
    {
        float? nearestSquared = null;
        foreach (var obj in world.GetMobileObjects())
        {
            if (!obj.Active || obj.Type != ObjectType.ObjectType5) continue;
            float dx = obj.CurrentX - x, dy = obj.CurrentY - y, dz = obj.CurrentZ - z;
            float squared = dx * dx + dy * dy + dz * dz;
            if (nearestSquared is null || squared < nearestSquared.Value) nearestSquared = squared;
        }
        if (nearestSquared is null) return null;
        return MathF.Sqrt(nearestSquared.Value);
    }

    public static ObjectiveHint? NearestObjective(WorldRuntime world, float x, float y, float z)
    {
        ObjectiveHint? nearest = null;
        bool foundChest = false;
        foreach (var obj in world.GetMobileObjects())
        {
            if (!obj.Active) continue;
            bool chest = obj.Type == ObjectType.ObjectType5;
            if (!chest && (!GetObjectDefinition(obj.Type).LevelExit || foundChest)) continue;
            float dx=obj.CurrentX-x, dy=obj.CurrentY-y, dz=obj.CurrentZ-z;
            float squared=dx*dx+dy*dy+dz*dz;
            if ((chest && !foundChest) || nearest is null || squared < nearest.Value.Distance)
                nearest = new ObjectiveHint(squared,dx,dy,dz);
            foundChest |= chest;
        }
        if (nearest is not { } found) return null;
        found.Distance = MathF.Sqrt(found.Distance);
        return found;
    }

    public static float? NearestObjectiveDistance(WorldRuntime world, float x, float y, float z)
    {
        if (NearestObjective(world,x,y,z) is { } hint) return hint.Distance;
        return null;
    }

    // Opens the door block at raw cell (gx, gy, gz): the block becomes air and a slide
    // (ObjectType22, sound 33) carries its icon up one cell, as Decor::OpenDoor() does. Used
    // for the hubs' doors when a hub loads (Decor::AdaptDoors()).
    public static void OpenDoor(WorldRuntime worldRuntime, int gx, int gy, int gz, Sound sound)
    {
        OpenDoorAt(worldRuntime, gx, gy, gz, sound);
    }

    // Advances patrol movement + crate push, and detects/collects
    // pickups Blupi is standing on. Call once per frame, after
    // blupi.Step() (so blupiX/Y/Z are this frame's final position) --
    // blupiMoveDX is this frame's X position delta (blupiX this frame
    // minus blupiX last frame), used as the crate-push velocity signal
    // (BlupiController exposes no velocity accessor; the
    // caller computes this itself from before/after Step() positions).
    // blupiCrouching gates type3's real duck-immunity, default false so
    // existing callers/tests that don't care about it are unaffected.
    // blupiBallooned (default false, same reason) gates whether
    // touching a 3/16/96/97 hazard pops the balloon instead of
    // killing, AND whether the large creature (54)'s turn-dwell
    // contact is lethal at all (real `!m_blupiBalloon` gates that
    // whole branch, no pop path for it) -- the caller reads this back
    // from BlupiController::IsBallooned() before calling Update(),
    // same as blupiCrouching's own GetAnimState()-derived source. If this
    // call kills Blupi via enemy contact, a Died event (EventsThisFrame())
    // fires for the rest of this frame only -- InteractionSystem has no
    // access to BlupiController, so the caller is the one that must
    // actually respawn Blupi (see GalaxyEggbertGame::Update()).
    // blupiFacingDX/DZ (plan.md E3D-MIG-160, both default 0 so existing
    // callers/tests are unaffected) are the rounded cardinal-direction
    // grid offset one cell in front of Blupi's current facing (the
    // caller derives this from BlupiController::GetYaw()) -- doors
    // (real `Decor::IsDoor`) probe BOTH Blupi's own cell and this one,
    // so he can trigger a door a step before actually reaching it,
    // matching the real source exactly.
    // blupiInvincible (plan.md E3D-MIG-170, both default false so
    // existing callers/tests are unaffected) is the caller's own
    // `BlupiController::IsInvincible()` (Shield or Hide active) --
    // gates every hazard/enemy death check inside this class (real
    // `!m_blupiShield && !m_blupiHide`, confirmed identical across
    // essentially every hazard in Decor.cpp). blupiCanGrantShield/
    // Power/Cloud/Hide are the caller's own per-power gate state
    // (`BlupiController::GetSecretPower()`, translated to 4 bools
    // here rather than exposing the enum, since this class doesn't
    // otherwise depend on BlupiController's types) used to decide
    // whether touching a secret-power pickup (ObjectType25/26/30/31)
    // actually grants it -- see the *GrantedThisFrame() signals below.
    // blupiFirePressed/blupiCanFire (2026-07-13, plan.md BULLET-001,
    // both default false so existing callers/tests are unaffected):
    // real Tank-mounted "Fire" (`GalaxyEggbert::Def::KeyPressFlags::Fire`, a dedicated key
    // -- NOT the Action button used for dynamite/Perso/switches/
    // vehicle mount above) verified directly against Decor.cpp:
    // 4308-4344. blupiCanFire is the caller's own vehicle check (the tank,
    // or the helicopter off the ground: its glue drop, HelicoGlu,
    // Decor.cpp:3694-3708 and 3058-3075 -- a glue ball dropped under it,
    // the helicopter kicked up 10 px a tick; blupiDropsGlue).
    // blupiFirePressed is a LEVEL state (held-down),
    // not edge-triggered -- the real source has no separate "must
    // release between shots" debounce, just the cooldown gate below.
    // Real gate: `m_blupiTimeFire==0` (a 0.5s/Config::ScaleTime(10)
    // cooldown at the real 20fps base rate, ticked down every frame
    // regardless of input) -- ammo is checked only once the cooldown
    // has elapsed; `m_blupiBullet==0` plays the real out-of-ammo click
    // (channel 53) WITHOUT starting the cooldown (the real
    // `m_blupiTimeFire=ScaleTime(10)` assignment only happens on an
    // actual shot, Decor.cpp:4343) -- so holding Fire with no ammo
    // replays the click every frame (Sound's own "don't restart an
    // already-playing channel" policy naturally throttles this, see
    // Sound.hpp). A real shot consumes exactly 1 bullet
    // (`m_blupiBullet--`) and raycasts along Blupi's own facing
    // (blupiFacingDX/DZ above -- horizontal only, matching the real
    // Tank's own speed=+-5 encoding) to the next solid cell via the
    // same SearchAirDistance/MakeBullet helpers blupih/blupit's own
    // fired shots already use (ObjectType23, contact with Blupi
    // already fatal -- see this class's own existing kill-list
    // handling, unchanged by this feature).
    //
    // blupiCloudActive (plan.md `068`, `Decor::BlupiElectro`,
    // mobile-eggbert-reference/10-blupi-mechanics.md §9): while true
    // (caller's own `GetSecretPower()==Cloud` check), instantly
    // destroys small enemies (ObjectType4/32/33) within a real 40px
    // aura around Blupi -- an offensive aura Blupi carries, unrelated
    // to the `Blitz` lightning HAZARD despite the similarly-named
    // real function. Real sound channel 59 on each kill.
    // Editor preview uses the same lift patrol/timing as Play, without contacts,
    // rewards or writes to the authored world (blupi_recon MoveStep in BUILD).
    public static void AdvanceEditorPlatforms(WorldRuntime worldRuntime, float dt)
    {
        if (dt <= 0 || !float.IsFinite(dt)) return;
        foreach (var obj in worldRuntime.GetMobileObjectsMutable())
            if (obj.Active && GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.Lift)
            AdvancePatrolStep(obj, dt);
    }

    public void Update(float dt, WorldRuntime worldRuntime,
        float blupiX, float blupiY, float blupiZ, float blupiMoveDX,
        Sound sound, bool blupiCrouching = false, bool blupiBallooned = false,
        int blupiFacingDX = 0, int blupiFacingDZ = 0, bool blupiInvincible = false,
        bool blupiCanGrantShield = true, bool blupiCanGrantPower = true,
        bool blupiCanGrantCloud = true, bool blupiCanGrantHide = true,
        bool blupiFirePressed = false, bool blupiCanFire = false,
        bool blupiCloudActive = false, bool blupiCanGrantInvert = true,
        // Real Sucette(26)/Drink(30) gate (plan.md `173`, found while implementing the
        // 2-stage pickup delay): `getButtonPressedProperty()==PlayAction`,
        // Decor.cpp:6025/6053 -- unlike Shield/Charge/Invert, which really are
        // automatic on contact. Edge-detected (true only the frame the button is FIRST
        // pressed, same idiom as this engine's own switch-activation check), passed in
        // since this class has no input-device access of its own.
        bool blupiActionPressedEdge = false,
        // Real crate-push gate (found 2026-07-16, Decor.cpp:6130-6132) ALSO excludes
        // every vehicle mode + Ecrase (blupiBallooned above already covers Balloon) --
        // this class has no BlupiController access, so the caller pre-computes
        // !IsInVehicle() && !IsEcrased() and passes it in, same convention as
        // blupiCanGrantShield/Power/etc. Default true so every existing call site
        // (synthetic tests included) keeps pushing crates unless it opts in.
        bool blupiCanPushCrate = true,
        // Blupi's Z displacement this frame (crates are pushed along X or Z, whichever
        // he walks into them along), and whether he holds the crate in front of him to
        // pull it (crouching, facing it: BlupiController's StopPop/Pop). A held crate
        // follows him a cell at a time as he backs away (Decor.cpp's Pop,
        // TestPushCaisse(bPop)).
        float blupiMoveDZ = 0.0f, bool blupiHoldingCrate = false,
        // Riding the jeep, the tank or the skateboard: a mine or a small enemy he runs
        // into is destroyed and he lives (Decor.cpp:5782-5824: BlupiDead only when
        // !m_blupiJeep && !m_blupiTank && !m_blupiSkate).
        bool blupiArmoredVehicle = false,
        // Flying the helicopter (in the air: the caller's blupiCanFire): Fire drops a
        // glue ball straight down instead of the tank's shot ahead, 8 ticks after the
        // press, Blupi held meanwhile (Decor.cpp:3058-3080 HelicoGlu, 3694-3708).
        bool blupiDropsGlue = false,
        // Under the drink's Hide no follower sees him: a dormant one does not wake
        // (Decor::MoveObjectFollow returns while m_blupiHide) and an awake one stops
        // homing (Decor.cpp:8026's `!m_blupiHide`).
        bool blupiHidden = false,
        // Whether he may be killed by what he touches (the original's m_blupiFocus, or
        // he is in the air: Decor.cpp:5788-5790): false while he is busy taking a
        // pickup, teleporting or waving goodbye. A mine or small enemy touched then
        // still explodes, but he lives; a lethal decoration (201-203) is not met at
        // all (Decor.cpp:6088, the whole block gated on m_blupiFocus).
        bool blupiFocused = true,
        // Cheering at the exit, waving goodbye, dying or gone after it: a shot (23) does
        // not meet him then (Decor.cpp:5914-5917; BD-0062).
        bool blupiOutOfPlay = false,
        // Ghost: Decor.cpp:2737, 9613, 9649, 9692, 9806, 9838. World simulation
        // continues; contacts, electro, waking followers and Perso detection do not.
        // Active homing (8026) and dynamite blasts (9167) are reference exceptions.
        bool blupiCanInteract = true,
        float? blupiFireYaw = null,
        // Galaxy's MODERN freeze: autonomous objects stop; player contacts/actions run.
        bool freezeObjects = false)
    {
        events_.Clear();
        deathObject_ = -1;
        ridingLift_ = false;
        if (!freezeObjects) TickByeBye(dt);
        // The contact grace ends 30 px from where it began (Decor.cpp:6341-6345), out of the
        // contact box (MoveObjectTouches) by then.
        if (contactGrace_)
        {
            const float kGraceReach = 30.0f / 64.0f;
            if (MathF.Abs(blupiX - graceX_) > kGraceReach || MathF.Abs(blupiY - graceY_) > kGraceReach ||
                MathF.Abs(blupiZ - graceZ_) > kGraceReach)
            {
                contactGrace_ = false;
            }
        }
        // The action press a dynamite stick's pickup spends (the original clears the button,
        // Decor.cpp:6119), so one press takes one stick.
        bool actionUnspent = blupiActionPressedEdge;
        actionSpent_ = false;
        var objects = worldRuntime.GetMobileObjectsMutable();
        World world = worldRuntime.GetWorld();

        // Real Voyage (plan.md `158`) -- ticks any in-flight "fly to HUD
        // icon" animation forward, applying its real reward (see
        // ApplyVoyageReward()) the instant it completes. Runs before the
        // per-object pickup loop below so a treasure voyage completing
        // THIS frame is scanned for newly-satisfied doors THIS frame too
        // (ApplyVoyageReward() calls ScanAndOpenTreasureDoors() directly).
        if (blupiCanInteract) TickVoyage(dt, worldRuntime, sound); // BlupiStep:6532, after the ghost return

        // Platform lift riding (plan.md E3D-MIG-152) -- detect which lift
        // (if any) Blupi is standing on BEFORE it takes this frame's patrol
        // step below, using its position as of the end of last frame.
        // Remembered by pointer (this loop never resizes `objects`, only
        // mutates elements in place, so the pointer stays valid for the
        // rest of this call) so the platform-lift branch below can compute
        // the exact same lift's own displacement once it moves.
        MobileObjSpec? riddenLift = null;
        foreach (var candidate in objects)
        {
            if (!blupiCanInteract || !candidate.Active ||
                GetObjectDefinition(candidate.Type).SemanticKind != ObjectSemanticKind.Lift)
            {
                continue;
            }
            // Over its cube or with a foot still on its edge (kFootReach, the vertigo test's foot):
            // walking off at the cell's boundary he would otherwise be neither on the lift nor over
            // the ledge beside it for a frame, sink below the ledge's top and drop (D54).
            var rideBox = LiftRideBox(0,0,0);
            float kFootReach = (rideBox.MaxX-rideBox.MinX)*0.5f;
            float liftStandY = LiftRiderCenterY(candidate.CurrentY);
            if (MathF.Abs(blupiX - candidate.CurrentX) < kFootReach && MathF.Abs(blupiZ - candidate.CurrentZ) < kFootReach &&
                MathF.Abs(blupiY - liftStandY) < 0.2f)
            {
                riddenLift = candidate;
                break;
            }
        }
        float riddenLiftOldX = riddenLift != null ? riddenLift.CurrentX : 0.0f;
        float riddenLiftOldZ = riddenLift != null ? riddenLift.CurrentZ : 0.0f;

        if (totalTreasures_ < 0)
        {
            totalTreasures_ = 0;
            foreach (var obj in objects)
            {
                if (obj.Type == ObjectType.ObjectType5)
                {
                    ++totalTreasures_;
                }
            }
        }

        // Blitz-emitter zap sound (plan.md SOUND-079/VISUAL-024, ch69) --
        // see blitzEmitterPresent_'s own comment for why a one-time lazy
        // world scan is behaviorally equivalent to the real per-tile check.
        if (blitzEmitterPresent_ < 0)
        {
            blitzEmitterPresent_ = 0;
            var axis = world.BlocksPerAxis;
            blitzColumns_.Clear();
            for (ushort gx = 0; gx < axis; ++gx)
            {
                for (ushort gz = 0; gz < axis; ++gz)
                {
                    for (ushort gy = 0; gy + 1 < axis; ++gy)
                    {
                        if (world.GetBlock(gx, gy, gz).Type == BlockTypes.Blitz &&
                            world.GetBlock(gx, (ushort)(gy + 1), gz).Type ==
                            BlockTypes.BlitzEmitter)
                        {
                            blitzEmitterPresent_ = 1;
                            blitzColumns_.Add(new((float)(gx) - (float)(WorldRuntime.kWorldCenterX),
                                (float)(gy),
                                (float)(gz) - (float)(WorldRuntime.kWorldCenterZ)));
                        }
                    }
                }
            }
        }
        if (blitzEmitterPresent_ == 1)
        {
            // Real fixed tick set within the 100-tick cycle (Decor.cpp:624),
            // reproduced directly via this engine's own 1:1-tick
            // `GetAnimPhase()`.
            int animTick = worldRuntime.GetAnimPhase() % 100;
            if (animTick == 0 || animTick == 7 || animTick == 18 || animTick == 25 || animTick == 33 ||
                animTick == 44)
            {
                // From each column's place: heard from one within reach (one at a time, the channel
                // does not restart itself).
                foreach (var column in blitzColumns_)
                {
                    sound.PlayAt(SoundChannel.SoundChannel69, column[0], column[1], column[2]);
                }
            }
        }

        bool touchingExitThisFrame = false;
        // Fired projectiles (ObjectType23) spawned by blupih/blupit this
        // frame -- collected here rather than appended to `objects`
        // directly, since this loop holds references into that same
        // vector and a mid-loop push_back could reallocate and invalidate
        // them. Flushed into `objects` (reusing an inactive slot first,
        // matching the real fixed-pool MoveObjectFree()'s slot-reuse
        // semantics rather than growing unboundedly) after the loop below.
        List<MobileObjSpec> pendingSpawns = new();

        foreach (var obj in objects)
        {
            if (!obj.Active)
            {
                continue;
            }

            // Real `BlupiElectro` aura (plan.md `068`) -- checked before
            // every other per-object branch so a small enemy such as Type4
            // (also in the generic-contact-hazard set) is destroyed by the aura rather
            // than also killing Blupi via hazard contact the same frame.
            if (blupiCanInteract && blupiCloudActive && GetObjectDefinition(obj.Type).SmallEnemy)
            {
                float adx = obj.CurrentX - blupiX;
                float ady = obj.CurrentY - blupiY;
                float adz = obj.CurrentZ - blupiZ;
                if (MathF.Abs(adx) < kCloudAuraAcross && MathF.Abs(adz) < kCloudAuraAcross &&
                    MathF.Abs(ady) < kCloudAuraUpDown)
                {
                    Retire(obj); // its piece flies away (BD-0049)
                    sound.Play(SoundChannel.SoundChannel59);
                    // Its electric flash slides down to the floor under it (ObjectType38 at speed
                    // 55: down at 5 px a tick, over the fall SearchDistRight measures less a cell;
                    // Decor.cpp:7976-7983, 7647; BD-0055).
                    int egx = 0, egy = 0, egz = 0;
                    ToGridCell(world, obj.CurrentX, obj.CurrentY, obj.CurrentZ, out egx, out egy, out egz);
                    int fall = SearchAirDistance(world, egx, egy, egz, 0, -1, 0);
                    MobileObjSpec arc = new();
                    arc.Type = ObjectType.ObjectType38;
                    arc.Active = true;
                    arc.Phase = 0.0f;
                    arc.CurrentX = arc.PosStartX = arc.PosEndX = obj.CurrentX;
                    arc.CurrentY = arc.PosStartY = obj.CurrentY;
                    arc.PosEndY = obj.CurrentY - (float)(fall);
                    arc.CurrentZ = arc.PosStartZ = arc.PosEndZ = obj.CurrentZ;
                    arc.PatrolStep = 2;
                    arc.PatrolTime = 0.0f;
                    arc.StepAdvanceTicks = 5.0f * (float)(fall);
                    pendingSpawns.Add(arc);
                    continue;
                }
            }

            // Perso-decoy/lethal-decor trap (found 2026-07-16, real Decor.cpp:7957-7975 +
            // `Decor::MovePersoDetect()` ~9835-9865) -- resolves the "what does placing a Perso
            // decoy actually DO gameplay-wise" mystery HUD-017's own writeup left open: small
            // small enemies that patrol into contact with ANY avatar-type object -- the
            // placed Perso decoy (200) itself, OR one of the 201-203 lethal-looking decorations
            // (`170`) -- mutually destroy each other. Real effects: an ObjectType8 explosion +
            // channel 10 + SmallShake at the ENEMY's position, then an ObjectType37 dissolve
            // effect at a small real offset from it; the detected 200-203 object is also deleted.
            // Checked before the Cloud aura above in real source's own per-object loop (this
            // engine's own ordering here is a natural adaptation, not a faithfulness question --
            // the two can't both apply to the same enemy the same frame regardless of order).
            if (blupiCanInteract && GetObjectDefinition(obj.Type).SmallEnemy)
            {
                foreach (var other in objects)
                {
                    if (!other.Active)
                    {
                        continue;
                    }
                    if (GetObjectDefinition(other.Type).SemanticKind !=
                        ObjectSemanticKind.Avatar)
                    {
                        continue;
                    }
                    // MovePersoDetect's boxes (Decor.cpp:9835-9865): the enemy's is Blupi's (28 px
                    // across, 11 to 58 below its cell's top), the decoy's an object's (28 px, its
                    // bottom 24) -- MoveObjectTouches with the enemy in Blupi's place (BD-0028; it
                    // was a 0.7-cell sphere).
                    float pdx = other.CurrentX - obj.CurrentX;
                    float pdy = other.CurrentY - obj.CurrentY;
                    float pdz = other.CurrentZ - obj.CurrentZ;
                    if (MoveObjectTouches(other.Type, pdx, pdy, pdz))
                    {
                        AppendExplosionFlash(ObjectType.ObjectType8, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                            pendingSpawns);
                        sound.PlayAt(SoundChannel.SoundChannel10, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                        events_.Add(new Event(EventKind.SmallShakeTriggered));
                        AppendExplosionFlash(ObjectType.ObjectType37, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                            pendingSpawns);
                        other.Active = false;
                        Retire(obj);
                        break;
                    }
                }
                if (!obj.Active)
                {
                    continue;
                }
            }

            // Platform lift patrol (ObjectType1/47/48): the original's step machine for every
            // MoveObject (Decor::MoveObjectStepLine, lifts included) -- dwell timeStopStart,
            // advance over stepAdvance ticks, dwell timeStopEnd, recede over stepRecede -- so
            // lifts keep their authored timing and dwell, and lifts with the same ticks move in
            // step (D43; they used to ping-pong at `speed` with no dwell).
            if (GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.Lift)
            {
                if (!freezeObjects) AdvancePatrolStep(obj, dt);

                // Platform lift riding (plan.md E3D-MIG-152): this is the
                // exact lift Blupi was standing on before the patrol step
                // just above -- report its own displacement this tick (a
                // delta, not an absolute position) plus the real constant
                // conveyor nudge for types 47/48 (kConveyorNudgeSpeed is an
                // approximation, plan.md E3D-MIG-154: the real 2px/tick has
                // no exact unit-conversion established for this engine's
                // grid scale), and the new absolute stand height (a snap,
                // matching the real source's own "correct Y drift every
                // frame" approach). The caller applies these via
                // BlupiController::RideLift().
                if (ReferenceEquals(obj, riddenLift))
                {
                    // The original's 2 px a tick (Decor.cpp:8161-8168, m_blupiVector.X += 2 / -= 2):
                    // 2 * 20 / 64 blocks a second. It was 0.3 ("no unit conversion established").
                    const float kConveyorNudgeSpeed = 2.0f * 20.0f / 64.0f;
                    float nudgeX = 0.0f;
                    switch (GetObjectDefinition(obj.Type).LiftConveyorDirection)
                    {
                        case LiftConveyorDirection.PositiveX:
                        nudgeX = freezeObjects ? 0.0f : kConveyorNudgeSpeed * dt;
                        break;
                        case LiftConveyorDirection.NegativeX:
                        nudgeX = freezeObjects ? 0.0f : -kConveyorNudgeSpeed * dt;
                        break;
                        case LiftConveyorDirection.None:
                        default:
                        break;
                    }

                    ridingLift_ = true;
                    rideDeltaX_ = (obj.CurrentX - riddenLiftOldX) + nudgeX;
                    rideDeltaZ_ = obj.CurrentZ - riddenLiftOldZ;
                    rideStandY_ = LiftRiderCenterY(obj.CurrentY);
                    rideLiftX_ = obj.CurrentX;
                    rideLiftZ_ = obj.CurrentZ;
                    rideLiftConveyor_ = GetObjectDefinition(obj.Type).LiftConveyorDirection != LiftConveyorDirection.None;
                }
                continue;
            }

            // One gate around autonomous expiry, doors, fuses, bridge steps, follower AI,
            // patrols and shooting. Contact reactions below and Blupi's actions remain live.
            if (!freezeObjects)
            {
                // INFRA-006 2nd family (plan.md §7): the 17 purely-cosmetic
                // particle/effect types (VISUAL-008/009/010/012/013/014/015,
                // CAM-009-adjacent, PICKUP-078/080, Clear3Ascend/"158") that just
                // self-expire after a fixed `phase` lifetime -- see
                // kExpiringParticleHandlers/TryTickExpiringParticle() above for
                // the full per-type table and the two real shapes it preserves.
                if (TryTickExpiringParticle(obj))
                {
                    continue;
                }

                // Crates (ObjectType12) are pushed and pulled by UpdateCratePush(), called before
                // this; the gate (Decor.cpp:6130-6132: every vehicle mode, Balloon, Ecrase) is kept
                // here only so a crate's way through this loop is what it was.
                if (GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.StaticObstacle &&
                    blupiCanPushCrate && !blupiBallooned)
                {
                    continue;
                }

                // Door-opening slide effect (ObjectType22, plan.md E3D-MIG-160,
                // real `Decor::OpenDoor` ~11667): slides up by exactly one grid
                // unit over the real `Config::ScaleTime(50)` = 50 ticks (2.5s
                // at the 20Hz reference rate obj.phase already advances at),
                // then self-destructs -- a one-shot animation, not the generic
                // dwell/advance/dwell/recede patrol (which loops and doesn't
                // fit a "play once and vanish" effect), so it's handled
                // directly here instead.
                if (obj.Type == ObjectType.ObjectType22)
                {
                    const float kSlideTicks = 50.0f;
                    float t = Std.Min(obj.Phase / kSlideTicks, 1.0f);
                    obj.CurrentY = obj.PosStartY + t;
                    if (obj.Phase >= kSlideTicks)
                    {
                        obj.Active = false;
                    }
                    continue;
                }

                // Dynamite fuse (ObjectType56, plan.md E3D-MIG-155) -- real
                // 9-blast sequence at fixed ticks (Decor.cpp ~8252-8296),
                // verified directly against the source, not just the reference
                // doc's rounded "~200px/~100px" summary: tick 50 is the center
                // blast (dx,dy)=(0,0); 53=(-100,8); 55=(80,10); 56=(-15,-100);
                // 59=(20,70); 62=(30,-50); 64=(-40,30); 67=(-180,10); 69=
                // (200,-10) -- real pixel offsets, /64 to this engine's grid
                // units (real dx -> this engine's X, real dy -> this engine's Y,
                // same X/Y-only 2D-source convention already used for blupih/
                // blupit/follower; Z is always 0, no real source axis maps to
                // it). obj.phase already advances at the real 20Hz reference
                // rate (WorldRuntime::Update()); reconstructing the phase as
                // of the START of this frame (`prevPhase`) lets each blast fire
                // on the exact frame its tick is crossed, not every frame after.
                if (obj.Type == ObjectType.ObjectType56)
                {
                    (float Tick, float Dx, float Dy)[] kBlasts = [
                        (50.0f, 0.0f / 64.0f, 0.0f / 64.0f),
                    (53.0f, -100.0f / 64.0f, 8.0f / 64.0f),
                    (55.0f, 80.0f / 64.0f, 10.0f / 64.0f),
                    (56.0f, -15.0f / 64.0f, -100.0f / 64.0f),
                    (59.0f, 20.0f / 64.0f, 70.0f / 64.0f),
                    (62.0f, 30.0f / 64.0f, -50.0f / 64.0f),
                    (64.0f, -40.0f / 64.0f, 30.0f / 64.0f),
                    (67.0f, -180.0f / 64.0f, 10.0f / 64.0f),
                    (69.0f, 200.0f / 64.0f, -10.0f / 64.0f),
                    ];
                    float prevPhase = obj.Phase - dt * 20.0f;
                    foreach (var blast in kBlasts)
                    {
                        if (prevPhase < blast.Tick && obj.Phase >= blast.Tick)
                        {
                            float centerX = obj.CurrentX + blast.Dx;
                            float centerY = obj.CurrentY + blast.Dy;
                            float centerZ = obj.CurrentZ;

                            // Real dynamite-blast explosion flash (plan.md
                            // VISUAL-008, ObjectType8, Decor.cpp:9065) -- one
                            // instance per blast, at its own center, not just
                            // the central (dx=0,dy=0) one.
                            AppendExplosionFlash(ObjectType.ObjectType8, centerX, centerY, centerZ, pendingSpawns);

                            if (blast.Dx == 0.0f && blast.Dy == 0.0f)
                            {
                                sound.PlayAt(SoundChannel.SoundChannel10, centerX, centerY, centerZ);
                                // Real camera shake (plan.md CAM-008,
                                // Decor::DynamiteStart(), Decor.cpp:9068-9070,
                                // confirmed via direct source read): SmallShake
                                // fires ONLY for the center blast (dx=0,dy=0),
                                // not for every peripheral tick in the 9-blast
                                // sequence.
                                events_.Add(new Event(EventKind.SmallShakeTriggered));
                            }

                            // Real 128x128px (2x2 tile) area -- +-1 grid unit
                            // in X/Y around the blast center, same Z.
                            const float kBlastHalfExtent = 1.0f;

                            // The tiles it clears (Decor.cpp:9078-9096): saws (378/379) and drips
                            // (404/410) in its own row and the one above. Galaxy's saws lie in the
                            // floor, a row under the original's (the floor convention, GP-0450), so
                            // for saws the rows are the floor and his own; its drips hang as the
                            // original's, from the ceiling (BD-0033). Until 2026-11-03 only his own row
                            // was cleared and drips not at all, so a blast never cut a floor saw
                            // (BD-0046). Across X and Z +-1 cell (in 3D each blast reaches as far along
                            // Z as along X; 2026-10-25).
                            int wx0 = (int)(Std.Round(centerX - kBlastHalfExtent)) +
                                WorldRuntime.kWorldCenterX;
                            int wx1 = (int)(Std.Round(centerX + kBlastHalfExtent)) +
                                WorldRuntime.kWorldCenterX;
                            int wz0 = (int)(Std.Round(centerZ - kBlastHalfExtent)) +
                                WorldRuntime.kWorldCenterZ;
                            int wz1 = (int)(Std.Round(centerZ + kBlastHalfExtent)) +
                                WorldRuntime.kWorldCenterZ;
                            int wy = (int)(Std.Round(centerY));
                            int axis = (int)(world.BlocksPerAxis);
                            for (int y = wy - 1; y <= wy + 1; ++y)
                            {
                                for (int wz = Std.Max(0, wz0); y >= 0 && y < axis && wz <= Std.Min(axis - 1, wz1); ++wz)
                                {
                                    for (int wx = Std.Max(0, wx0); wx <= Std.Min(axis - 1, wx1); ++wx)
                                    {
                                        var blockType = world.GetBlock((ushort)(wx),
                                            (ushort)(y),
                                            (ushort)(wz))
                                            .Type;
                                        bool saw = blockType == BlockTypes.Saw ||
                                            blockType == BlockTypes.SawStopped;
                                        bool drip = blockType == BlockTypes.Drip || blockType == 410;
                                        if ((saw && y <= wy) || (drip && y >= wy))
                                        {
                                            worldRuntime.GetWorldMutable().SetBlock(
                                                (ushort)(wx), (ushort)(y),
                                                (ushort)(wz),
                                                Block.Make(BlockTypes.Air));
                                        }
                                    }
                                }
                            }

                            // Destroy every enemy/crate/object overlapping the
                            // blast rect, from the real explicit type list
                            // (Decor.cpp ~9102-9132, ported exactly, not
                            // approximated) -- crates are destroyed as a full
                            // linked group (real SearchLinkCaisse), everything
                            // else is a plain deactivate. The blast flash itself
                            // is spawned above; no further per-victim debris
                            // visual is modeled (real source has none either --
                            // ObjectType8 above is the only cosmetic effect at
                            // this site).
                            foreach (var victim in objects)
                            {
                                if (!victim.Active || ReferenceEquals(victim, obj))
                                {
                                    continue;
                                }
                                if (!GetObjectDefinition(victim.Type).DynamiteDestructible)
                                {
                                    continue;
                                }
                                if (MathF.Abs(victim.CurrentX - centerX) > kBlastHalfExtent + 0.5f ||
                                    MathF.Abs(victim.CurrentY - centerY) > kBlastHalfExtent + 0.5f ||
                                    MathF.Abs(victim.CurrentZ - centerZ) > kBlastHalfExtent + 0.5f)
                                {
                                    continue;
                                }
                                if (GetObjectDefinition(victim.Type).SemanticKind ==
                                    ObjectSemanticKind.StaticObstacle)
                                {
                                    List<MobileObjSpec> linked = new();
                                    linked.Add(victim);
                                    bool addedAny = true;
                                    while (addedAny)
                                    {
                                        addedAny = false;
                                        foreach (var other in objects)
                                        {
                                            if (!other.Active ||
                                                GetObjectDefinition(other.Type).SemanticKind !=
                                                ObjectSemanticKind.StaticObstacle) continue;
                                            if (linked.Contains(other)) continue;
                                            bool touches = false;
                                            foreach (var member in linked)
                                            {
                                                if (MathF.Abs(other.CurrentX - member.CurrentX) < 1.5f &&
                                                    MathF.Abs(other.CurrentY - member.CurrentY) < 1.5f &&
                                                    MathF.Abs(other.CurrentZ - member.CurrentZ) < 1.5f)
                                                {
                                                    touches = true;
                                                    break;
                                                }
                                            }
                                            if (touches)
                                            {
                                                linked.Add(other);
                                                addedAny = true;
                                            }
                                        }
                                    }
                                    foreach (var member in linked)
                                    {
                                        // Each linked crate flies away, spinning 7-22 a tick either way
                                        // (Decor.cpp:9142-9156; BD-0049).
                                        ByeByePiece piece = new();
                                        piece.Look = member.Clone();
                                        piece.X = member.CurrentX;
                                        piece.Y = member.CurrentY;
                                        piece.Z = member.CurrentZ;
                                        int spin = Distributions.UniformInt(rng_, 7, 22);
                                        bool reverse = Distributions.UniformInt(rng_, 0, 99) % 2 == 0;
                                        ByeByeAdd(piece, (float)(reverse ? -spin : spin), 1.0f);
                                        member.Active = false;
                                    }
                                }
                                else
                                {
                                    Retire(victim);
                                }
                            }

                            // Blupi dies within a cell of the blast (Decor.cpp:9160-9166: his position
                            // from 64 px before to 60 px past the blast's, X and Y; BD-0046: it was a
                            // cell and a half), unless shielded, hidden or SuperBlupi
                            // (blupiInvincible). Screen y grows downward: up in Galaxy is before.
                            // Along Z, which the original's scattered blasts do not reach, the
                            // neighbouring cell as well (2026-10-25: in front of or behind the stick).
                            float blupiDX = blupiX - centerX;
                            float blupiDY = centerY - blupiY; // screen y
                            if (!blupiInvincible && blupiDX > -1.0f && blupiDX < 60.0f / 64.0f && blupiDY > -1.0f &&
                                blupiDY < 60.0f / 64.0f && MathF.Abs(blupiZ - centerZ) <= kBlastHalfExtent + 0.5f)
                            {
                                events_.Add(new Event(EventKind.Died));
                                // Real LoseLife()/respawn deferred to the death-lock resolution point
                                // (death-VFX follow-up) -- deterministic Clear1 (no VFX, matches
                                // `159`), shouldRespawn=false, confirmed no `m_blupiRestart=true` near
                                // this real site (Decor.cpp:9168-9173).
                                var deathLockEvent = new Event { Kind = EventKind.DeathLockRequested };
                                deathLockEvent.DeathLockKind = PendingDeathKind.Clear1;
                                deathLockEvent.DeathLockShouldRespawn = false;
                                ReplaceEvent(EventKind.DeathLockRequested, deathLockEvent);
                            }
                        }
                    }
                    if (obj.Phase >= 70.0f)
                    {
                        obj.Active = false;
                    }
                    continue;
                }

                // Bridge construction (ObjectType52, plan.md PICKUP-064, real
                // Decor.cpp ~8540-8562): each tick writes the real
                // `table_bridge` icon at that phase BOTH to this object's own
                // sprite AND directly into the live terrain grid cell at its
                // spawn position -- ground collision genuinely toggles across
                // the sequence (icons 367-372 and the -1 "no tile" sentinel are
                // non-solid per real `table_decor_quart`/this engine's own
                // `BlockTypes::isMobileTransparent()`, already confirmed to
                // agree). The original's own table (Tables.cpp:1473, D53): the
                // bridge shakes 365/366 and holds him for 16 ticks, crumbles
                // through 367-372, is gone until tick 140 and comes back.
                if (obj.Type == ObjectType.ObjectType52)
                {
                    short[] kBridgeTable = BridgeTable;
                    const float kProgressSoundTick = 137.0f;

                    float prevPhase = obj.Phase - dt * 20.0f;
                    if (prevPhase < kProgressSoundTick && obj.Phase >= kProgressSoundTick)
                    {
                        sound.PlayAt(SoundChannel.SoundChannel73, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                    }

                    int tick = Std.Clamp((int)(obj.Phase), 0, 156);
                    int icon = kBridgeTable[(int)(tick)];

                    int gx = (int)(Std.Lround(obj.CurrentX)) + WorldRuntime.kWorldCenterX;
                    int gz = (int)(Std.Lround(obj.CurrentZ)) + WorldRuntime.kWorldCenterZ;
                    int gy = (int)(Std.Lround(obj.CurrentY));
                    int axis = (int)(world.BlocksPerAxis);
                    if (gx >= 0 && gx < axis && gy >= 0 && gy < axis && gz >= 0 && gz < axis)
                    {
                        worldRuntime.GetWorldMutable().SetBlock(
                            (ushort)(gx), (ushort)(gy),
                            (ushort)(gz),
                            Block.Make(BlockTypes.FromMobileIconId(icon)));
                    }

                    if (obj.Phase >= 157.0f)
                    {
                        obj.Active = false;
                    }
                    continue;
                }

                // Follower wake-up (ObjectType96 -> 97, plan.md E3D-MIG-137,
                // real Decor.cpp:9646-9678 `MoveObjectFollow`) -- a dormant
                // follower promotes to the homing type the instant Blupi comes
                // within its padded detection box, playing its wake sound
                // (real channel 92) exactly once at the transition. Does NOT
                // `continue` -- a follower that wakes this exact frame also
                // takes its first homing step this same frame, below.
                if (obj.Type == ObjectType.ObjectType96 && blupiCanInteract && !blupiHidden)
                {
                    float fwdx = obj.CurrentX - blupiX;
                    float fwdy = obj.CurrentY - blupiY;
                    float fwdz = obj.CurrentZ - blupiZ;
                    if (MathF.Abs(fwdx) < kFollowerWakeAcross && MathF.Abs(fwdz) < kFollowerWakeAcross &&
                        fwdy < kFollowerWakeOver && fwdy > -kFollowerWakeUnder)
                    {
                        obj.Type = ObjectType.ObjectType97;
                        sound.PlayAt(SoundChannel.SoundChannel92, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                    }
                }

                // Follower homing (ObjectType97, plan.md E3D-MIG-137, real
                // Decor.cpp:8025-8064) -- once awake, steps X and Y
                // independently (Chebyshev-style, NOT a normalized diagonal)
                // toward Blupi's live position every frame at
                // kFollowerHomingSpeed -- and, in 3D (2026-10-25), Z the same way,
                // or a follower at another depth could never reach him. Collapses posStart/posEnd to the new
                // position every successful step (matching the real source's
                // own `posStart = posEnd = end`), which naturally makes the
                // generic patrol-turn block below a no-op for this object (its
                // own `posStart != posEnd` guard), exactly like the real
                // source's generic dwell/advance/dwell/recede block becomes a
                // no-op immediately after this same real function's homing
                // branch runs -- no separate type exclusion needed.
                //
                // Blocked-path self-destruct (real: `TestPath` fails ->
                // `ObjectDelete` + a real `ObjectType9` explosion + channel 10,
                // `Decor.cpp:8025-8064`) is modeled as a single-point solid
                // check at the destination cell via `BlupiController::
                // IsSolidAt` (this file's own existing tile-grid convention,
                // e.g. `SearchAirDistance`) -- real `TestPath` sweeps a
                // rectangle, not a point, same simplification as every other
                // collision check in this file. The cosmetic `ObjectType9`
                // debris flash (plan.md VISUAL-008) and real `SmallShake`
                // camera shake (`m_decorAction = GalaxyEggbert::Def::DecorAction::SmallShake`,
                // `Decor.cpp:8062-8063`, plan.md CAM-008 -- this exact site was
                // missed by that earlier audit) are both now modeled too,
                // found and fixed 2026-07-14 (this class's own real `-1`
                // blank-frame renderer support, added for the bullet-splat
                // effect, already covers `table_explo2`'s own sentinels). Real
                // `end.X/Y -= 34` pre-offset before the spawn is the same 2D
                // sprite-corner-anchoring artifact already dismissed for every
                // other real `ObjectStart(..., 0)` site this session -- spawns
                // at the follower's own position instead. `continue`s on self-destruct so an already-destroyed
                // follower can't also register a contact-kill against Blupi
                // this same frame via the generic hazard check below; falls
                // through (no `continue`) on a successful step, since that
                // check is exactly how a follower that catches up to Blupi is
                // supposed to kill him.
                if (obj.Type == ObjectType.ObjectType97 && !blupiHidden)
                {
                    float endX = obj.CurrentX;
                    float endY = obj.CurrentY;
                    float stepAmount = kFollowerHomingSpeed * dt;
                    if (endX < blupiX) endX = Std.Min(endX + stepAmount, blupiX);
                    else if (endX > blupiX) endX = Std.Max(endX - stepAmount, blupiX);
                    if (endY < blupiY) endY = Std.Min(endY + stepAmount, blupiY);
                    else if (endY > blupiY) endY = Std.Max(endY - stepAmount, blupiY);
                    float endZ = obj.CurrentZ;
                    if (endZ < blupiZ) endZ = Std.Min(endZ + stepAmount, blupiZ);
                    else if (endZ > blupiZ) endZ = Std.Max(endZ - stepAmount, blupiZ);

                    int fgx, fgy, fgz;
                    ToGridCell(world, endX, endY, endZ, out fgx, out fgy, out fgz);
                    if (IsSolidAt(worldRuntime, fgx, fgy, fgz))
                    {
                        Retire(obj);
                        sound.PlayAt(SoundChannel.SoundChannel10, endX, endY, endZ);
                        AppendExplosionFlash(ObjectType.ObjectType9, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                            pendingSpawns);
                        events_.Add(new Event(EventKind.SmallShakeTriggered));
                        continue;
                    }
                    obj.CurrentX = obj.PosStartX = obj.PosEndX = endX;
                    obj.CurrentY = obj.PosStartY = obj.PosEndY = endY;
                    obj.CurrentZ = obj.PosStartZ = obj.PosEndZ = endZ;
                }

                // Real shared patrol-turn mechanic (plan.md E3D-MIG-131) --
                // every remaining MoveObject type (enemies, pickups, etc., NOT
                // lifts/crates handled above). Does NOT `continue`: the wasp/
                // hazard/pickup contact checks below must see this frame's
                // freshly-updated currentX/Y/Z, not last frame's position. A
                // no-op if posStart==posEnd, matching the real guard exactly
                // (stationary objects never advance patrolStep/patrolTime).
                if (obj.PosStartX != obj.PosEndX || obj.PosStartY != obj.PosEndY || obj.PosStartZ != obj.PosEndZ)
                {
                    int prevPatrolStep = obj.PatrolStep;
                    float prevPatrolTime = obj.PatrolTime;
                    AdvancePatrolStep(obj, dt);

                    // Stationary shooters (ObjectType32 blupih / 33 blupit,
                    // plan.md E3D-MIG-134) -- attack timing is gated on the
                    // dwell step (1 or 3) and exact dwell-frame BEFORE this
                    // frame's AdvancePatrolStep() call, using CrossedTick() on
                    // the pre-call patrolTime -- not the post-call value, which
                    // may already belong to a different patrolStep if the
                    // dwell happened to end this same frame.
                    if (prevPatrolStep == 1 || prevPatrolStep == 3)
                    {
                        float dtTicks = dt * kTicksPerSecond;
                        if (obj.Type == ObjectType.ObjectType32 && CrossedTick(prevPatrolTime, dtTicks, 21.0f))
                        {
                            FireBlupihShot(obj, world, sound, pendingSpawns);
                        }
                        else if (obj.Type == ObjectType.ObjectType33)
                        {
                            bool alongZ = MathF.Abs(obj.PosEndZ - obj.PosStartZ) > MathF.Abs(obj.PosEndX - obj.PosStartX);
                            float start = alongZ ? obj.PosStartZ : obj.PosStartX;
                            float end = alongZ ? obj.PosEndZ : obj.PosEndX;
                            bool aboutToWalkPositive =
                                (start < end && prevPatrolStep == 1) || (start > end && prevPatrolStep == 3);
                            if (CrossedTick(prevPatrolTime, dtTicks, 3.0f))
                            {
                                FireBlupitShot(obj, aboutToWalkPositive ? -1.0f : 1.0f, alongZ, world, sound, pendingSpawns);
                            }
                            if (CrossedTick(prevPatrolTime, dtTicks, 21.0f))
                            {
                                FireBlupitShot(obj, aboutToWalkPositive ? 1.0f : -1.0f, alongZ, world, sound, pendingSpawns);
                            }
                        }
                    }
                }

            }

            // MoveObjectDetect (Decor.cpp:9692-9696) returns no contact for a ghost.
            // All autonomous motion/attacks above still run, including active follower homing.
            if (!blupiCanInteract) continue;

            // Blupih/blupit's own body (ObjectType32/33) is deliberately
            // NOT marked genericContactHazard in the registry -- real
            // mobile-eggbert never treats
            // walking into their body as a damage path, only their fired
            // projectile is harmful (see FireBlupihShot/FireBlupitShot
            // above). Falls through to the final pickup-type filter below,
            // which already excludes them (no separate `continue` needed).

            // Fired projectile contact (ObjectType23, plan.md E3D-MIG-134):
            // verified directly against Decor.cpp:5914-5947 -- always fatal
            // (real Glu/glue-style death) and destroys the bullet itself.
            // Real Shield/Hide/superBlupi immunity (blupiInvincible) and the
            // Win/Bye/dying/gone gate (blupiOutOfPlay, BD-0062): the shot passes.
            // Real death has no distinct sound call of
            // its own (StartSploutchGlu only spawns silent splash-effect
            // debris, now modeled -- plan.md VISUAL-009, see
            // AppendSplatEffect()'s own comment) -- channel 74 reused here
            // for consistency with this class's existing hazard-death
            // sound approximation.
            if (obj.Type == ObjectType.ObjectType23)
            {
                if (obj.FiredByBlupi)
                {
                    continue;
                }
                float bdx = obj.CurrentX - blupiX;
                float bdy = obj.CurrentY - blupiY;
                float bdz = obj.CurrentZ - blupiZ;
                if (!blupiInvincible && !blupiOutOfPlay && MoveObjectTouches(obj.Type, bdx, bdy, bdz))
                {
                    AppendSplatEffect(obj.CurrentX, obj.CurrentY, obj.CurrentZ, pendingSpawns);
                    deathObject_ = objects.IndexOf(obj);
                    deathObjectType_ = obj.Type;
                    obj.Active = false;
                    events_.Add(new Event(EventKind.Died));
                    // Real LoseLife()/respawn deferred to the death-lock resolution point
                    // (death-VFX follow-up) -- this is one of the real Glu trigger sites (direct
                    // `m_blupiAction=Glu` assignment, Decor.cpp:5914-5946, NOT via BlupiDead),
                    // shouldRespawn=true (confirmed `m_blupiRestart=true` at Decor.cpp:5927).
                    {
                        var deathLockEvent = new Event { Kind = EventKind.DeathLockRequested };
                        deathLockEvent.DeathLockKind = PendingDeathKind.Glu;
                        deathLockEvent.DeathLockShouldRespawn = true;
                        ReplaceEvent(EventKind.DeathLockRequested, deathLockEvent);
                    }
                    // StartSploutchGlu's sound (Decor.cpp:7763-7792): channel 51, as the other glue
                    // death; 74 is the soul's ascent (BD-0036).
                    sound.PlayAt(SoundChannel.SoundChannel51, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                }
                continue;
            }

            // Wasp (ObjectType44, plan.md E3D-MIG-135) -- does NOT kill or
            // destroy itself; contact signals a BalloonTouched event so
            // the caller can attempt BlupiController::TriggerBalloon()
            // (idempotent there, not here -- see the class comment). Real
            // gate also includes `!m_blupiShield && !m_blupiHide`
            // (Decor.cpp:5826, plan.md E3D-MIG-170) -- a shielded/hidden
            // Blupi doesn't get ballooned at all.
            if (obj.Type == ObjectType.ObjectType44)
            {
                float wdx = obj.CurrentX - blupiX;
                float wdy = obj.CurrentY - blupiY;
                float wdz = obj.CurrentZ - blupiZ;
                if (!blupiInvincible && MoveObjectTouches(obj.Type, wdx, wdy, wdz))
                {
                    events_.Add(new Event(EventKind.BalloonTouched));
                }
                continue;
            }

            // Large creature (ObjectType54, plan.md E3D-MIG-136) -- verified
            // directly against Decor.cpp:5867-5913: contact is lethal ONLY
            // while the creature is paused mid-turn (patrolStep 1 or 3, the
            // real `step != 2 && step != 4` gate) -- unlike every hazard
            // above, walking into it while it is actually mid-walk is
            // completely safe. Real immunity is
            // `!m_blupiBalloon && !m_blupiShield && !m_blupiHide &&
            // !m_bSuperBlupi` (plus a `m_blupiFocus` gate); balloon AND
            // Shield/Hide (plan.md E3D-MIG-170, blupiInvincible) are both
            // modeled now -- only superBlupi/focus don't exist in this
            // engine yet -- unlike the 4 balloon-
            // POPPABLE types, contact while ballooned does nothing at all
            // here (matches the real source: `!m_blupiBalloon` gates the
            // whole branch, there's no separate pop path for type 54). The
            // creature itself is never destroyed by this contact (no
            // `ObjectDelete` in the real branch, unlike the shared kill-list
            // types below) -- it always survives to keep guarding.
            // **Corrected 2026-07-16** (this comment previously mis-stated the
            // real behavior): contact does NOT spare Blupi if he's riding a
            // vehicle -- real source sets `GalaxyEggbert::Def::BlupiAction::Glu` unconditionally
            // either way (still a real death via the shared per-action
            // life-loss dispatch, `Decor.cpp:6374-6392`), it just ALSO plays a
            // different sound/shake (channel 10 + SmallShake + a pop effect,
            // vs. plain channel 51) and clears vehicle/Balloon/Ecrase state
            // when contact happens while riding/ballooned/squashed
            // (Decor.cpp:5884-5905) -- mirroring what `BlupiDead()` already
            // does unconditionally for every other real death cause
            // (`BlupiController::TriggerDeathLock()` now does this too,
            // fixed alongside this same research). In a vehicle or squashed the
            // vehicle bursts where the creature is (ObjectType10, channel 10, a
            // small shake) instead of channel 51 (BD-0061, below). The taunt that
            // the creature calls for is MockeryDetect()'s (Mockeryp, BD-0044).
            if (obj.Type == ObjectType.ObjectType54)
            {
                // m_blupiFocus too (Decor.cpp:5867-5868): busy, he is not caught -- nor dying, gone, waving
                // goodbye or cheering (blupiOutOfPlay; m_blupiFocus is false then): caught already,
                // the creature took him again every tick, its sound and tentacle with it (2026-11-11).
                if ((obj.PatrolStep == 1 || obj.PatrolStep == 3) && !blupiBallooned && !blupiInvincible && blupiFocused &&
                    !blupiOutOfPlay)
                {
                    float gdx = obj.CurrentX - blupiX;
                    float gdy = obj.CurrentY - blupiY;
                    float gdz = obj.CurrentZ - blupiZ;
                    if (MoveObjectTouches(obj.Type, gdx, gdy, gdz))
                    {
                        events_.Add(new Event(EventKind.Died));
                        // Real LoseLife()/respawn deferred to the death-lock resolution point
                        // (death-VFX follow-up) -- this is one of the real Glu trigger sites
                        // (direct `m_blupiAction=Glu` assignment, Decor.cpp:5867-5910, NOT via
                        // BlupiDead), shouldRespawn=true (confirmed `m_blupiRestart=true` at
                        // Decor.cpp:5879).
                        var deathLockEvent = new Event { Kind = EventKind.DeathLockRequested };
                        deathLockEvent.DeathLockKind = PendingDeathKind.Glu;
                        deathLockEvent.DeathLockShouldRespawn = true;
                        ReplaceEvent(EventKind.DeathLockRequested, deathLockEvent);
                        // In a vehicle or squashed (Decor.cpp:5884-5905; blupiCanPushCrate is exactly
                        // "neither", and the balloon cannot be on here): the vehicle bursts where the
                        // creature is (ObjectType10, channel 10, a small shake); else channel 51 (BD-0061).
                        if (!blupiCanPushCrate)
                        {
                            sound.PlayAt(SoundChannel.SoundChannel10, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                            AppendExplosionFlash(ObjectType.ObjectType10, obj.CurrentX, obj.CurrentY,
                                obj.CurrentZ, pendingSpawns);
                            events_.Add(new Event(EventKind.SmallShakeTriggered));
                        }
                        else
                        {
                            sound.PlayAt(SoundChannel.SoundChannel51, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                        }
                        // Its tentacle rises where he stands (ObjectType53, Decor.cpp:5871-5873; BD-0054).
                        AppendExplosionFlash(ObjectType.ObjectType53, blupiX, blupiY, blupiZ,
                            pendingSpawns);
                    }
                }
                continue;
            }

            // Generic hazard contact (ObjectType2/3/4/16/17/20/96/97, plan.md
            // E3D-MIG-132) -- real shared kill list: BlupiDead(Clear1,
            // Clear2) + the hazard itself is destroyed (converted to an
            // explosion). Type3's real duck-immunity (MoveObjectDetect
            // skips it entirely while Blupi's action is Down) is modeled
            // via blupiCrouching; the others have no such immunity. Real
            // death is a 50/50 `BlupiDead(Clear1, Clear2)` coinflip
            // (Decor.cpp:6547-6614, `RollClear2Coinflip()`) -- Clear2 plays
            // channel 74 + the real ascend Voyage (icon 230, plan.md `158`
            // death-VFX follow-up, 2026-07-14), Clear1 plays/spawns
            // nothing further. While ballooned, exactly
            // 4 of these 8 types (3/16/96/97, the registry's
            // balloonPoppableHazard capability)
            // pop the balloon instead of killing (real channel 41 is
            // played by BlupiController's own IsBallooned() before/after
            // comparison in the caller, not here -- see PopBalloon()'s
            // comment) -- 2/4/17/20 still kill even while ballooned. Real
            // gate also includes `!m_blupiShield && !m_blupiHide`
            // (Decor.cpp:5784, plan.md E3D-MIG-170) -- modeled via
            // blupiInvincible, skipping the whole contact (no kill, no
            // balloon-pop either).
            if (GetObjectDefinition(obj.Type).GenericContactHazard)
            {
                if (blupiCrouching &&
                    GetObjectDefinition(obj.Type).GenericContactHazardCrouchImmune)
                {
                    continue;
                }
                float hdx = obj.CurrentX - blupiX;
                float hdy = obj.CurrentY - blupiY;
                float hdz = obj.CurrentZ - blupiZ;
                bool touches = MoveObjectTouches(obj.Type, hdx, hdy, hdz);
                // A still mine close without touching (Decor.cpp:9763-9767, MoveObjectDetect's
                // near box: 20 px wider each side, 40 above, 30 below): his "phew" (Ouf4, armed by
                // the caller).
                if (obj.Type == ObjectType.ObjectType2 && !touches &&
                    MoveObjectTouches(obj.Type, hdx, hdy, hdz, 20.0f, 40.0f, 30.0f))
                {
                    ReplaceEvent(EventKind.EnemyNearMiss, new Event(EventKind.EnemyNearMiss));
                }
                if (!blupiInvincible && !contactGrace_ && touches)
                {
                    if (blupiBallooned &&
                        GetObjectDefinition(obj.Type).BalloonPoppableHazard)
                    {
                        events_.Add(new Event(EventKind.BalloonPopped));
                        StartContactGrace(blupiX, blupiY, blupiZ); // Decor.cpp:5780
                    }
                    else
                    {
                        Retire(obj);
                        // The hazard's explosion, whether he dies or rides over it (Decor.cpp:5822).
                        sound.PlayAt(SoundChannel.SoundChannel10, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                        if (blupiArmoredVehicle || !blupiFocused)
                        {
                            // Run over in the jeep, the tank or on the skateboard, or met while he
                            // is busy (no m_blupiFocus, on the ground: Decor.cpp:5788-5790): only
                            // the hazard goes (the real site's shake and flash below).
                        }
                        else
                        {
                            events_.Add(new Event(EventKind.Died));
                            // Real LoseLife()/respawn now deferred to the death-lock/life-loss-Voyage
                            // resolution point (death-VFX follow-up) -- shouldRespawn=false, confirmed
                            // no `m_blupiRestart=true` near this real site (Decor.cpp:5782-5815).
                            bool isClear2 = RollClear2Coinflip();
                            var deathLockEvent = new Event { Kind = EventKind.DeathLockRequested };
                            deathLockEvent.DeathLockKind = isClear2 ? PendingDeathKind.Clear2 : PendingDeathKind.Clear1;
                            deathLockEvent.DeathLockShouldRespawn = false;
                            ReplaceEvent(EventKind.DeathLockRequested, deathLockEvent);
                            if (isClear2)
                            {
                                sound.Play(SoundChannel.SoundChannel74);
                                RequestClear2Ascend(obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                            }
                        }
                        // Real camera shake (plan.md CAM-008/009, Decor.cpp
                        // ~5782-5814, confirmed via direct source read) --
                        // this exact real site plays SmallShake for every
                        // one of these 8 hazard types EXCEPT the fish (17)
                        // and bird (20) variants, which play BigShake
                        // instead (real behavior, not an approximation).
                        // Real explosion flash (plan.md VISUAL-008, see
                        // AppendExplosionFlash()'s own comment) is spawned
                        // at the SAME site, same fish/bird split:
                        // ObjectType10 for fish/bird, ObjectType8 for every
                        // other hazard type.
                        if (GetObjectDefinition(obj.Type).GenericContactHazardFeedback ==
                            GenericContactHazardFeedback.Big)
                        {
                            events_.Add(new Event(EventKind.BigShakeTriggered));
                            AppendExplosionFlash(ObjectType.ObjectType10, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                                pendingSpawns);
                        }
                        else
                        {
                            events_.Add(new Event(EventKind.SmallShakeTriggered));
                            AppendExplosionFlash(ObjectType.ObjectType8, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                                pendingSpawns);
                        }
                    }
                }
                continue;
            }

            // Types 201-203 (plan.md PICKUP-069, found 2026-07-16, real Decor.cpp:6088-6115) --
            // lethal decorative objects sharing ObjectType200's real "MoveObject 200-203" range,
            // but NOT Perso itself (200, the placeable decoy, already implemented separately,
            // handled entirely by TryPerso()/GalaxyEggbertGame.cpp -- not here). Real contact:
            // same Clear1/Clear2 coinflip death as the generic-hazard list above (real
            // BlupiDead(Clear1, Clear2)), Shield/Hide immunity (blupiInvincible), no
            // m_blupiRestart=true anywhere in this real block (shouldRespawn=false, same as the
            // generic-hazard list) -- but ALWAYS channel 10 + SmallShake + an ObjectType10 pop
            // effect (no fish/bird BigShake variant here, unlike the generic-hazard list).
            // Another team's personal bomb (IsLethalPerso: 201-203 alone, the registry's
            // lethalDecorContactHazard; in a network game every bomb but his team's).
            if (IsLethalPerso(obj.Type))
            {
                float sdx = obj.CurrentX - blupiX;
                float sdy = obj.CurrentY - blupiY;
                float sdz = obj.CurrentZ - blupiZ;
                // Not met at all while he is busy (Decor.cpp:6088 gates the block on m_blupiFocus).
                if (blupiFocused && !blupiInvincible && MoveObjectTouches(obj.Type, sdx, sdy, sdz))
                {
                    deathObject_ = objects.IndexOf(obj);
                    deathObjectType_ = obj.Type;
                    obj.Active = false;
                    events_.Add(new Event(EventKind.Died));
                    bool isClear2 = RollClear2Coinflip();
                    var deathLockEvent = new Event { Kind = EventKind.DeathLockRequested };
                    deathLockEvent.DeathLockKind = isClear2 ? PendingDeathKind.Clear2 : PendingDeathKind.Clear1;
                    deathLockEvent.DeathLockShouldRespawn = false;
                    ReplaceEvent(EventKind.DeathLockRequested, deathLockEvent);
                    if (isClear2)
                    {
                        sound.Play(SoundChannel.SoundChannel74);
                        RequestClear2Ascend(obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                    }
                    events_.Add(new Event(EventKind.SmallShakeTriggered));
                    sound.PlayAt(SoundChannel.SoundChannel10, obj.CurrentX, obj.CurrentY, obj.CurrentZ);
                    AppendExplosionFlash(ObjectType.ObjectType10, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                        pendingSpawns);
                }
                continue;
            }

            // Pickup collection -- treasure/egg/level-exit/keys, the only
            // IsPickup() types placed in today's sample world. Sound
            // channels and removal behavior come from `mobile-eggbert-
            // reference/13-object-pickups.md`/`07-sounds.md`. The verified
            // mapping avoids two earlier mistakes: treasure/key pickup is
            // channel 11 (or 19 for the
            // set-completing treasure), not channel 10, and egg pickup is
            // channel 3, not channel 42 (42 is Shield activation, unrelated).
            if (!GetObjectDefinition(obj.Type).StandardPickupTouch)
            {
                continue;
            }

            float dx = obj.CurrentX - blupiX;
            float dy = obj.CurrentY - blupiY;
            float dz = obj.CurrentZ - blupiZ;
            // Touched as the original's boxes say, as the hazards (BD-0021).
            bool touching = MoveObjectTouches(obj.Type, dx, dy, dz);

            // Secret exit (ObjectType21, plan.md PICKUP-009/083, found 2026-07-16) shares the
            // EXACT same real exit-gate logic as the regular exit (ObjectType7) below
            // (Decor.cpp:6158-6184, one `if` covering both types) -- the only real difference is
            // setting `m_bFoundCle=true` on this variant, a "found the secret" flag with no
            // known consumer in this engine's own save/ranking scope (not modeled, matching this
            // engine's deliberately-independent SaveData format). Previously this engine only
            // recognized ObjectType7, so a secret exit did nothing at all on contact.
            if (GetObjectDefinition(obj.Type).LevelExit)
            {
                // Level-exit goal (Decor.cpp:6158-6189): checked when m_goalPhase is 0, then not for
                // 50 ticks while he stays on it (so every 51), reset when he leaves. Every treasure
                // held (m_nbTresor >= m_totalTresor): the fanfare (channel 14) and the win; else the
                // refusal (13), again each 51 ticks -- and the last treasure's reward landing while
                // he stands there wins without stepping off (BD-0026; this was once per contact).
                // Never removed: a goal marker, not a pickup.
                if (touching && !exitReached_)
                {
                    touchingExitThisFrame = true;
                    if (exitGoalTicks_ > 0.0f)
                    {
                        exitGoalTicks_ -= dt * 20.0f;
                    }
                    else
                    {
                        exitGoalTicks_ = 50.0f;
                        if (treasuresCollected_ >= totalTreasures_)
                        {
                            exitReached_ = true;
                            exitWasGoldenKey_ = obj.Type == ObjectType.ObjectType21;
                            sound.Play(SoundChannel.SoundChannel14);
                        }
                        else
                        {
                            sound.Play(SoundChannel.SoundChannel13);
                        }
                    }
                }
                continue;
            }

            if (!touching)
            {
                continue;
            }

            // Every other pickup type here is deleted immediately on
            // contact, matching real source exactly -- but the REWARD
            // (counter increment) is now deferred to voyage completion
            // (plan.md `158`, fixed 2026-07-14; previously applied
            // immediately as a documented simplification). Each case
            // records a this-frame voyage request (`RequestVoyage()`) with
            // the pickup's own world position as the voyage's START and a
            // fixed HUD-space point (matching `Hud.cpp`'s own real
            // constants exactly) as its END -- the caller
            // (`GalaxyEggbertGame.cpp`) projects the world position and
            // calls `BeginVoyage()` right after this `Update()` call
            // returns.
            switch (obj.Type)
            {
                // INFRA-006 3rd family (plan.md §7): Treasure/Key1/2/3/
                // Dynamite share one handler-table-driven dispatch,
                // TryCollectBasicPickup() -- see its own comment and
                // kBasicPickupHandlers above. Real sparkle burst
                // (plan.md VISUAL-012) fires for Treasure AND the 3 key
                // pickups (`Decor.cpp:5956-6006`, confirmed via
                // Def/ObjectType.hpp's own "Key 1/2/3 collectible" doc comments),
                // spawned immediately at touch time, NOT deferred to voyage
                // completion.
                case ObjectType.ObjectType5:  // treasure
                TryCollectBasicPickup(obj, pendingSpawns);
                break;
                case ObjectType.ObjectType49: // key 1
                case ObjectType.ObjectType50: // key 2
                case ObjectType.ObjectType51: // key 3
                {
                    // A key is held or not (the original's m_blupiCle flags): one of a colour he
                    // holds, or one still flying to the panel, stays where it is until a door has
                    // used his (Decor.cpp:5962-6001; a door clears it, 5619). Taken anyway, it was
                    // lost when the first door cleared the colour (BD-0023).
                    bool k1 = obj.Type == ObjectType.ObjectType49;
                    bool k2 = obj.Type == ObjectType.ObjectType50;
                    int held = k1 ? keys1_ : k2 ? keys2_ : keys3_;
                    VoyageKind flying = k1 ? VoyageKind.Key1 : k2 ? VoyageKind.Key2 : VoyageKind.Key3;
                    if (held == 0 && voyageKind_ != flying)
                    {
                        TryCollectBasicPickup(obj, pendingSpawns);
                    }
                    break;
                }
                case ObjectType.ObjectType55: // dynamite stick
                // Real gate (Decor.cpp:6116-6119): taken only with the action button, none
                // carried and no stick still flying to the panel (the count rises when it
                // lands; without this a second stick was taken during the flight, 065).
                if (actionUnspent && dynamiteCount_ == 0 && voyageKind_ != VoyageKind.Dynamite)
                {
                    actionUnspent = false;
                    actionSpent_ = true;
                    TryCollectBasicPickup(obj, pendingSpawns);
                    events_.Add(new Event(EventKind.DynamiteTaken));
                }
                break;
                case ObjectType.ObjectType6: // extra-life egg
                // The egg is a life: taken only while he has fewer than MAX_EGG_COUNT=10
                // lives (m_nbVies < 10, Decor.cpp:6007); at ten, touching one does nothing
                // at all, it is not even removed. (The gate was the eggs taken so far until
                // 2026-11-05: with his 3 lives ten eggs made 13, and after ten he could never
                // take another however many he had lost.)
                if (lives_ < kMaxEggCount)
                {
                    obj.Active = false;
                    // Real end point VoyageGetPosVie(m_nbVies+1) =
                    // (210+16*(lives+1), 417), Decor.cpp:10141-10147/6012.
                    RequestVoyage(VoyageKind.Egg, 21, false, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                        210.0f + 16.0f * (float)(lives_ + 1), 417.0f, true);
                }
                break;
                case ObjectType.ObjectType29: // bullet pack
                // Real gate: only picked up below the cap (real
                // m_blupiBullet < 10) -- touching a pack while already
                // at max ammo does nothing at all, not even removed.
                // Real reward is granted immediately (NOT deferred --
                // Decor.cpp:5739, unlike every other reward-bearing
                // pickup above), but it still triggers the SAME single
                // voyage slot (force-completing whatever else is in
                // flight) and the deferred completion sound -- real
                // source plays no immediate sound here either
                // (Decor.cpp:5731-5744, no PlaySound call, no
                // VoyageInit icon==177 case) -- the previous immediate
                // `SoundChannel54` was a mismatch, removed 2026-07-14.
                if (bulletCount_ < kBulletCap)
                {
                    bulletCount_ = kBulletCap;
                    obj.Active = false;
                    // Real end point (570,430), Decor.cpp:5736-5738.
                    RequestVoyage(VoyageKind.BulletPack, 177, false, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                        570.0f, 430.0f, true);
                }
                break;
                // Secret powers (plan.md E3D-MIG-170, real Decor.cpp
                // ~6014-6087) -- Shield/Charge/Invert really are automatic
                // on contact; Sucette/Drink additionally require the real
                // action button held at contact (`blupiActionPressedEdge`,
                // Decor.cpp:6025/6053, plan.md `173`, found 2026-07-14).
                // Power/Cloud/Hide's own real 2-stage grab/freeze/complete
                // delay is handled by the caller (BlupiController::
                // TriggerPickupFreeze(), since this class has no access to
                // it) -- see EventKind's own comment on the position
                // payload. Invert/Mirror (ObjectType40, plan.md PICKUP-011)
                // is a separate real pickup family sharing the same
                // instant-grant-on-contact shape as Shield/Charge. Real
                // per-pickup gates, including Power/Cloud/Hide's real
                // vehicle-mode + Balloon/Ecrase exclusions (Decor.cpp:
                // 6025-6087; Shield/Invert have none, verified 2026-07-16),
                // are passed in from the caller's own BlupiController
                // state (blupiCanGrantShield/Power/Cloud/Hide/Invert) since
                // this class has no access to BlupiController itself --
                // consistent with the blupiBallooned/blupiCrouching
                // precedent. INFRA-006 pilot (plan.md §7): these 5 types
                // share one handler-table-driven dispatch,
                // TryGrantSecretPowerPickup() -- see its own comment and
                // kSecretPowerPickupHandlers above.
                case ObjectType.ObjectType25: // shield stick
                case ObjectType.ObjectType26: // suction-cup ("Sucette" -> Power)
                case ObjectType.ObjectType30: // drink ("Drink" -> Hide)
                case ObjectType.ObjectType31: // charge ("Charge" -> Cloud)
                case ObjectType.ObjectType40: // mirror/invert
                TryGrantSecretPowerPickup(obj, blupiCanGrantShield, blupiCanGrantPower, blupiCanGrantCloud,
                    blupiCanGrantHide, blupiCanGrantInvert, blupiActionPressedEdge);
                break;
                default:
                break;
            }
        }

        if (!touchingExitThisFrame)
        {
            exitGoalTicks_ = 0.0f;
        }

        // BlupiStep's ghost return also skips doors, bridge triggers and firing/charge use.
        if (blupiCanInteract)
        {
            // Key-gated doors (plan.md E3D-MIG-160/161, real `Decor::IsDoor`
            // ~7360): probes Blupi's own cell AND one cell further in his
            // facing direction (blupiFacingDX/DZ) for a door icon (334-336),
            // matching the real "trigger a step before actually reaching it"
            // detection exactly. Opens automatically if the matching key is
            // currently held -- no action-button gate in the real source,
            // unlike switches/dynamite. Real key flags are NOT consumed on
            // pickup, only on use (`Decor.cpp` ~5619) -- modeled here as
            // clearing the whole count to 0 (this engine's keys1_/keys2_/
            // keys3_ are plain pickup counters, not a persisted bitmask, but
            // real levels only ever grant one of each key before it must be
            // re-collected, so "count > 0" / "clear to 0" behaves identically
            // to the real boolean flag for the realistic case). Real voyage-
            // deferred key-flag-setting (pickup consumed from the world
            // immediately, but not "held" until a HUD-fly animation completes)
            // is NOT modeled -- same simplification as every other pickup this
            // session, applied immediately instead.
            {
                var terrain = worldRuntime.GetWorldMutable();
                int axis = (int)(terrain.BlocksPerAxis);
                ReadOnlySpan<int> probeGX = [
                    (int)(Std.Lround(blupiX)) + WorldRuntime.kWorldCenterX,
                (int)(Std.Lround(blupiX + (float)(blupiFacingDX))) +
                    WorldRuntime.kWorldCenterX,
                ];
                ReadOnlySpan<int> probeGZ = [
                    (int)(Std.Lround(blupiZ)) + WorldRuntime.kWorldCenterZ,
                (int)(Std.Lround(blupiZ + (float)(blupiFacingDZ))) +
                    WorldRuntime.kWorldCenterZ,
                ];
                int probeGY = (int)(Std.Lround(blupiY));
                for (int p = 0; p < 2; ++p)
                {
                    int gx = probeGX[p];
                    int gz = probeGZ[p];
                    if (gx < 0 || gx >= axis || gz < 0 || gz >= axis || probeGY < 0 || probeGY >= axis)
                    {
                        continue;
                    }
                    var icon = terrain.GetBlock((ushort)(gx), (ushort)(probeGY),
                        (ushort)(gz))
                        .Type;
                    if (!BlockTypes.IsDoor(icon))
                    {
                        continue;
                    }
                    int keyType = BlockTypes.DoorKeyType(icon);
                    bool hasKey = (keyType == 49 && keys1_ > 0) || (keyType == 50 && keys2_ > 0) ||
                        (keyType == 51 && keys3_ > 0);
                    if (hasKey)
                    {
                        // The whole door: a 3D door is a block of cells of its icon (a doorway's width
                        // and height), the original's one tile. Opening only the probed cell, which a
                        // diagonal facing can make one off his way, spent the key and left the doorway
                        // shut (D58, 107's red door).
                        List<(int X, int Y, int Z)> door = [(gx, probeGY, gz)];
                        for (int k = 0; k < door.Count && door.Count < 64; ++k)
                        {
                            var (cx, cy, cz) = door[k];
                            ReadOnlySpan<(int X, int Y, int Z)> kSides =
                                [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];
                            foreach (var side in kSides)
                            {
                                int nx = cx + side.X, ny = cy + side.Y, nz = cz + side.Z;
                                if (nx < 0 || ny < 0 || nz < 0 || nx >= axis || ny >= axis || nz >= axis ||
                                    door.Contains((nx, ny, nz)))
                                {
                                    continue;
                                }
                                if (terrain.GetBlock((ushort)(nx), (ushort)(ny),
                                    (ushort)(nz))
                                    .Type == icon)
                                {
                                    door.Add((nx, ny, nz));
                                }
                            }
                        }
                        foreach (var (cx, cy, cz) in door)
                        {
                            OpenDoorAt(worldRuntime, cx, cy, cz, sound);
                        }
                        if (keyType == 49) keys1_ = 0;
                        else if (keyType == 50) keys2_ = 0;
                        else if (keyType == 51) keys3_ = 0;
                        // Real door-unlock key-consumption flourish (plan.md
                        // `158`, Decor.cpp:5620-5624) -- purely cosmetic, the
                        // key bit is already cleared above, before the voyage
                        // even starts (no reward at completion). Reversed
                        // direction from every pickup above: start = a fixed
                        // HUD position (see startX), end = the
                        // door's own world position (needs projecting, unlike
                        // every pickup's fixed end). Real icon is dynamic per
                        // door: `214 + (doorIcon-334)*7` = 214/221/228 for
                        // door1/2/3.
                        // It starts at x 520 for every door (Decor.cpp:5620-5621), where the first
                        // key's own icon arrived, also for the second and third keys (530, 540; BD-0043).
                        float startX = 520.0f;
                        int doorIconId = 214 + ((int)(icon) - 334) * 7;
                        float doorWorldX = (float)(gx) - (float)(WorldRuntime.kWorldCenterX);
                        float doorWorldY = (float)(probeGY);
                        float doorWorldZ = (float)(gz) - (float)(WorldRuntime.kWorldCenterZ);
                        RequestVoyage(VoyageKind.DoorUnlock, doorIconId, false, doorWorldX, doorWorldY, doorWorldZ,
                            startX, 418.0f, false);
                    }
                }
            }

            // Treasure-gated doors (plan.md E3D-MIG-162, real
            // Decor::OpenDoorsTresor ~11642): a door needing N treasures uses
            // icon 420+N -- scans the whole grid and opens every one whose
            // requirement is now met, all at once. Real reward timing (plan.md
            // `158`) means this now happens inside ApplyVoyageReward() itself
            // (called from TickVoyage() above, or from BeginVoyage()'s own
            // force-complete path), the instant a treasure voyage completes --
            // not unconditionally here every frame. Shared with
            // CheatAllTreasure() below, which still scans immediately (the
            // cheat is a separate, real immediate-credit mechanic).

            // Bridge construction trigger (ObjectType52, plan.md PICKUP-064, real
            // Decor::IsBridge ~7334, called every tick from Decor.cpp ~5608-5612
            // while Blupi has focus -- not action-button gated, unlike switches/
            // dynamite). Real source probes 2 candidate foot-height offsets;
            // this engine uses a single stance height (round(blupiY)-1, same
            // convention as TryActivateSwitch's own standing-cell check) --
            // a documented simplification, not a transcribed real detail.
            // Spawns exactly one ObjectType52 at the Bridge cell, guarded so a
            // second never stacks on top of an already-in-progress one.
            {
                int bridgeGX, bridgeGY, bridgeGZ;
                ToGridCell(world, blupiX, blupiY - 1.0f, blupiZ, out bridgeGX, out bridgeGY, out bridgeGZ);
                if (blupiFocused && // m_blupiFocus (Decor.cpp:5608; BD-0066)
                    world.GetBlock((ushort)(bridgeGX), (ushort)(bridgeGY),
                    (ushort)(bridgeGZ))
                    .Type == BlockTypes.Bridge)
                {
                    bool alreadyBuilding = false;
                    foreach (var obj in objects)
                    {
                        if (obj.Active && obj.Type == ObjectType.ObjectType52 &&
                            Std.Lround(obj.CurrentX) == Std.Lround(blupiX) &&
                            Std.Lround(obj.CurrentZ) == Std.Lround(blupiZ))
                        {
                            alreadyBuilding = true;
                            break;
                        }
                    }
                    if (!alreadyBuilding)
                    {
                        // currentY stays in world-space "standing height" (grid
                        // Y + 1), the same convention every other MobileObjSpec
                        // uses -- the per-tick terrain write below converts back
                        // to a grid index the same way TryActivateSwitch's own
                        // standing-cell check does.
                        MobileObjSpec bridge = new();
                        bridge.Type = ObjectType.ObjectType52;
                        bridge.PosStartX = bridge.PosEndX = bridge.CurrentX = (float)(Std.Lround(blupiX));
                        // In the bridge's own cell (its falling pieces are drawn there, OR-0031).
                        bridge.PosStartY = bridge.PosEndY = bridge.CurrentY = (float)(bridgeGY);
                        bridge.PosStartZ = bridge.PosEndZ = bridge.CurrentZ = (float)(Std.Lround(blupiZ));
                        bridge.Phase = 0.0f;
                        bridge.Active = true;
                        pendingSpawns.Add(bridge);
                        sound.Play(SoundChannel.SoundChannel72);
                    }
                }
            }

            // Player-fired Tank bullet (2026-07-13, plan.md BULLET-001, real
            // Decor.cpp:4308-4344) -- see Update()'s own class comment for the
            // full real-behavior citation. Cooldown ticks down every frame
            // regardless of input; only reset on an actual shot.
            fireCooldownTimer_ = Std.Max(0.0f, fireCooldownTimer_ - dt);
            if (glueDropTimer_ > 0.0f)
            {
                // The helicopter's glue ball leaves (Decor.cpp:3060-3075): straight down from under
                // him, one bullet, the cooldown, and the kick up (the caller's).
                glueDropTimer_ -= dt;
                if (glueDropTimer_ <= 0.0f && bulletCount_ > 0)
                {
                    int gx, gy, gz;
                    ToGridCell(world, blupiX, blupiY, blupiZ, out gx, out gy, out gz);
                    int dist = SearchAirDistance(world, gx, gy, gz, 0, -1, 0);
                    --bulletCount_;
                    fireCooldownTimer_ = kFireCooldownSeconds;
                    events_.Add(new Event(EventKind.GlueDropped));
                    sound.Play(SoundChannel.SoundChannel52);
                    if (dist > 0)
                    {
                        MobileObjSpec blupiPos = new();
                        blupiPos.CurrentX = blupiX;
                        blupiPos.CurrentY = blupiY;
                        blupiPos.CurrentZ = blupiZ;
                        MobileObjSpec ball = MakeBullet(blupiPos, 0.0f, -1.0f, 0.0f, dist);
                        ball.FiredByBlupi = true;
                        pendingSpawns.Add(ball);
                    }
                }
            }
            else if (blupiFirePressed && blupiCanFire && fireCooldownTimer_ <= 0.0f)
            {
                if (bulletCount_ > 0 && blupiDropsGlue)
                {
                    glueDropTimer_ = kGlueDropDelaySeconds;
                    events_.Add(new Event(EventKind.GlueDropStarted));
                }
                else if (bulletCount_ > 0)
                {
                    int gx, gy, gz;
                    ToGridCell(world, blupiX, blupiY, blupiZ, out gx, out gy, out gz);
                    var aim = blupiFireYaw is { } fireYaw
                        ? AimTankShot(world,blupiX+WorldRuntime.kWorldCenterX,blupiY,
                        blupiZ+WorldRuntime.kWorldCenterZ,fireYaw)
                        : new TankShotAim((float)(blupiFacingDX),(float)(blupiFacingDZ),
                        (float)(SearchAirDistance(world,gx,gy,gz,blupiFacingDX,0,blupiFacingDZ)));
                    --bulletCount_;
                    fireCooldownTimer_ = kFireCooldownSeconds;
                    events_.Add(new Event(EventKind.TankFired));
                    sound.Play(SoundChannel.SoundChannel52);
                    if (aim.Distance > 0)
                    {
                        MobileObjSpec blupiPos = new();
                        blupiPos.CurrentX = blupiX;
                        blupiPos.CurrentY = blupiY;
                        blupiPos.CurrentZ = blupiZ;
                        MobileObjSpec shot = MakeBullet(blupiPos,aim.Dx,0,aim.Dz,aim.Distance);
                        shot.FiredByBlupi = true;
                        pendingSpawns.Add(shot);
                    }
                }
                else
                {
                    sound.Play(SoundChannel.SoundChannel53);
                }
            }

        }

        // Flush this frame's blupih/blupit shots into the live object list
        // (deferred from the loop above, see pendingSpawns' own comment) --
        // reuse an inactive slot first, matching the real fixed-pool
        // MoveObjectFree()'s slot-reuse semantics rather than growing
        // `objects` unboundedly every time a shooter fires.
        foreach (var spec in pendingSpawns)
        {
            bool placed = false;
            foreach (var slot in objects)
            {
                if (!slot.Active)
                {
                    slot.CopyFrom(spec);
                    placed = true;
                    break;
                }
            }
            if (!placed)
            {
                objects.Add(spec);
            }
        }

        // The trajectories (IsTrajectoryCell's comment): each object's cell this tick, the cell over
        // a lift, and a new shot's whole path (SearchDistRight marks it as the shot starts).
        {
            int n = (int)(world.BlocksPerAxis);
            var mark = (float x, float y, float z) =>
            {
                int gx = (int)(Std.Lround(x)) + WorldRuntime.kWorldCenterX;
                int gy = (int)(Std.Lround(y));
                int gz = (int)(Std.Lround(z)) + WorldRuntime.kWorldCenterZ;
                if (gx >= 0 && gy >= 0 && gz >= 0 && gx < n && gy < n && gz < n)
                {
                    trajectoryCells_.Add((uint)((gx * n + gy) * n + gz));
                }
            };
            foreach (var spec in pendingSpawns)
            {
                if (spec.Type != ObjectType.ObjectType23)
                {
                    continue;
                }
                float length = Std.Max(Std.Max(MathF.Abs(spec.PosEndX - spec.PosStartX),
                        MathF.Abs(spec.PosEndY - spec.PosStartY)),
                        MathF.Abs(spec.PosEndZ - spec.PosStartZ));
                int cells = (int)(MathF.Ceiling(length));
                for (int k = 0; k <= cells; ++k)
                {
                    float t = cells > 0 ? (float)(k) / (float)(cells) : 0.0f;
                    mark(spec.PosStartX + (spec.PosEndX - spec.PosStartX) * t,
                        spec.PosStartY + (spec.PosEndY - spec.PosStartY) * t,
                        spec.PosStartZ + (spec.PosEndZ - spec.PosStartZ) * t);
                }
            }
            foreach (var obj in objects)
            {
                if (!obj.Active)
                {
                    continue;
                }
                bool lift = GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.Lift;
                mark(obj.CurrentX, lift ? LiftRiderCenterY(obj.CurrentY) : obj.CurrentY, obj.CurrentZ);
            }
        }
    }

    // Decor::MoveAscenseurDetect(pos, OVERHEIGHT) (Decor.cpp:3941, 9815-9842; BD-0052): a lift's
    // top from 18 px over his feet to 79 under them, within 50 px across: the overcraft may
    // climb over it.
    public static bool LiftWithinOverHeight(WorldRuntime worldRuntime, float x, float y, float z)
    {
        foreach (var obj in worldRuntime.GetMobileObjects())
        {
            if (!obj.Active || GetObjectDefinition(obj.Type).SemanticKind != ObjectSemanticKind.Lift)
            {
                continue;
            }
            float under = y - LiftRiderCenterY(obj.CurrentY); // its top under his feet, cells
            if (MathF.Abs(obj.CurrentX - x) < 50.0f / 64.0f && MathF.Abs(obj.CurrentZ - z) < 50.0f / 64.0f &&
                under > -18.0f / 64.0f && under < 79.0f / 64.0f)
            {
                return true;
            }
        }
        return false;
    }

    // The lifts whose tops are level with his feet (as riding one takes: within 0.2) and whose
    // cubes lie within a block and a half of him, their middles (x, z), at most tops.size():
    // BlupiController::SetLiftTops. Returns how many.
    public static int LiftTopsNear(WorldRuntime worldRuntime, float x, float y, float z, Span<Float2> tops)
    {
        int count = 0;
        foreach (var obj in worldRuntime.GetMobileObjects())
        {
            if (count == (int)(tops.Length)) break;
            if (!obj.Active || GetObjectDefinition(obj.Type).SemanticKind != ObjectSemanticKind.Lift) continue;
            if (MathF.Abs(obj.CurrentX - x) < 1.5f && MathF.Abs(obj.CurrentZ - z) < 1.5f &&
                MathF.Abs(y - LiftRiderCenterY(obj.CurrentY)) < 0.2f)
            {
                tops[(int)(count++)] = new(obj.CurrentX, obj.CurrentZ);
            }
        }
        return count;
    }

    // The ridden lift's middle after its step, and whether it is a conveyor (47/48): his
    // vertigo at its edge (Decor::AscenseurVertigo, BlupiController::SetLiftUnder; BD-0047).
    // Decor::SetMoveTraj / SetBalleTraj (Decor.cpp:8150-8156, 7638-7642; BD-0048): every cell an
    // object has been in since the mission began (a lift: the cell over it, where one rides
    // it) and every shot's whole path. The safe position he respawns at is never taken in one
    // (IsMoveTraj / IsBalleTraj in the FIFO's gate, Decor.cpp:6471).
    public bool IsTrajectoryCell(WorldRuntime worldRuntime, float x, float y, float z)
    {
        int n = (int)(worldRuntime.GetWorld().BlocksPerAxis);
        int gx = (int)(Std.Lround(x)) + WorldRuntime.kWorldCenterX;
        int gy = (int)(Std.Lround(y));
        int gz = (int)(Std.Lround(z)) + WorldRuntime.kWorldCenterZ;
        if (gx < 0 || gy < 0 || gz < 0 || gx >= n || gy >= n || gz >= n)
        {
            return false;
        }
        return trajectoryCells_.Contains((uint)((gx * n + gy) * n + gz));
    }

    // Real mobile-eggbert m_nbVies (lives) tracking (2026-07-11, plan.md
    // E3D-MIG-130): starts at 3 (GameData default,
    // mobile-eggbert-reference/11-save-and-progression.md), incremented
    // by egg pickups while under MAX_EGG_COUNT=10 lives (see the ObjectType6
    // case in Update(): the gate is this count, as the original's m_nbVies;
    // lifeEggCount_ above only tallies the eggs taken). Call LoseLife() on any death; a caller decides which sound
    // channel fits the specific death cause (channel 8 generic/fall/
    // lava/electric, 26 drowning, 51 glue per
    // mobile-eggbert-reference/07-sounds.md) and plays it itself --
    // LoseLife() only manages the counter.
    public void LoseLife()
    {
        // A death: with lives in reserve one of them is spent (the life-loss voyage's m_nbVies--,
        // Decor.cpp:10176) and he plays on, even with none left after it; a death with none left is
        // the game over (6393-6396), and DoorsLost() (11716) gives the new game its 3 again.
        if (lives_ > 0)
        {
            --lives_;
            return;
        }
        lives_ = 3;
        ++gameOverCount_;
    }

    // blupiCanUseHands (found 2026-07-16, Decor.cpp:4792-4794): real placement gate ALSO
    // excludes every vehicle mode (Helico/Over/Jeep/Tank/Skate) plus Balloon/Ecrase --
    // unlike switch activation, Helicopter is NOT exempt here. This class has no
    // BlupiController access, so the caller computes and passes this in, same convention as
    // blupiCanGrantShield/Power/etc.
    public bool PlaceDynamite(WorldRuntime worldRuntime, float x, float y, float z, bool grounded, bool blupiCanUseHands = true)
    {
        // Real gate (Decor.cpp ~4792-4812): carrying at least one, and
        // solid ground under both feet -- approximated here as `grounded`
        // (this engine's single-point collision has no separate left/right
        // foot check). Real "not in any vehicle mode" clause fixed
        // 2026-07-16, and not on a lift (m_blupiTransport, BD-0027) -- both in
        // the caller's blupiCanUseHands.
        if (dynamiteCount_ <= 0 || !grounded || !blupiCanUseHands)
        {
            return false;
        }
        --dynamiteCount_;

        MobileObjSpec fuse = new();
        fuse.Type = ObjectType.ObjectType56;
        fuse.PosStartX = fuse.PosEndX = fuse.CurrentX = x;
        fuse.PosStartY = fuse.PosEndY = fuse.CurrentY = y;
        fuse.PosStartZ = fuse.PosEndZ = fuse.CurrentZ = z;
        fuse.Phase = 0.0f;
        fuse.Active = true;

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(fuse);
                return true;
            }
        }
        objects.Add(fuse);
        return true;
    }

    public bool TryPerso(WorldRuntime worldRuntime, float x, float y, float z, bool grounded, bool blupiCanUseHands = true)
    {
        var objects = worldRuntime.GetMobileObjectsMutable();

        // Real pickup (Decor.cpp ~6088-6101): standing near an already-
        // placed decoy takes priority over placing a new one (matching the
        // real source's own MoveObjectDetect check before the placement
        // branch). Proximity radius matches every other pickup/interaction
        // check in this file. Real reward is deferred to voyage completion
        // (plan.md `158`, fixed 2026-07-14) -- see RequestVoyage()'s own
        // callers for the full citation.
        const float kPersoRadius = 1.1f;
        foreach (var obj in objects)
        {
            if (!obj.Active || !IsOwnPerso(obj.Type))
            {
                continue;
            }
            float dx = obj.CurrentX - x;
            float dy = obj.CurrentY - y;
            float dz = obj.CurrentZ - z;
            if (dx * dx + dy * dy + dz * dz < kPersoRadius * kPersoRadius)
            {
                if (persoCount_ >= kPersoCap)
                {
                    return false;
                }
                obj.Active = false;
                // Real end point (0,438), Decor.cpp:6098-6100.
                // His team's bomb icon flies to the panel (GetIconPerso: 108 + m_team).
                RequestVoyage(VoyageKind.Perso, 108 + persoTeam_, true, obj.CurrentX, obj.CurrentY, obj.CurrentZ, 0.0f, 438.0f,
                    true);
                return true;
            }
        }

        // Real placement (Decor.cpp ~4818-4841): carrying at least one,
        // and solid ground under both feet -- approximated as `grounded`,
        // same simplification as PlaceDynamite() above. Real vehicle-mode
        // gate fixed 2026-07-16 -- see blupiCanUseHands's own header
        // comment; deliberately does NOT apply to the pickup branch above.
        // The decoy only when he carries no dynamite (the original's `else if (m_blupiPerso > 0)`
        // after the dynamite, Decor.cpp:4795-4818).
        if (persoCount_ <= 0 || dynamiteCount_ > 0 || !grounded || !blupiCanUseHands)
        {
            return false;
        }
        // Not beside a charger (Decor::MoveChargeDetect, Decor.cpp:4834, 9784-9812; BD-0051): its
        // box 10 px wider each side, the bottom 24 px of its cell, against his (16-44 across,
        // 11-58 down): 54 px across, from 22 px under him to 49 over him.
        foreach (var obj in objects)
        {
            if (!obj.Active || obj.Type != ObjectType.ObjectType31)
            {
                continue;
            }
            float dy = obj.CurrentY - y;
            if (MathF.Abs(obj.CurrentX - x) < 54.0f / 64.0f && MathF.Abs(obj.CurrentZ - z) < 54.0f / 64.0f &&
                dy > -22.0f / 64.0f && dy < 49.0f / 64.0f)
            {
                return false;
            }
        }
        --persoCount_;

        MobileObjSpec decoy = new();
        decoy.Type = (ObjectType)(200 + persoTeam_); // his team's
        decoy.PosStartX = decoy.PosEndX = decoy.CurrentX = x;
        decoy.PosStartY = decoy.PosEndY = decoy.CurrentY = y;
        decoy.PosStartZ = decoy.PosEndZ = decoy.CurrentZ = z;
        decoy.Phase = 0.0f;
        decoy.Active = true;

        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(decoy);
                return true;
            }
        }
        objects.Add(decoy);
        return true;
    }

    // Hidden cheat menu (plan.md CHEAT-001..009, 2026-07-13), verified
    // directly against `Decor::CheatAction(Tables::CheatCodes)` --
    // overturned several draft assumptions in this repo's own earlier
    // (unverified) plan.md checklist, see each method's own comment
    // for the correction. Real dispatch is one-shot (pressing a cheat
    // button immediately closes the overlay and applies the effect,
    // no confirmation) -- these methods mirror that: called once, not
    // every frame, from the caller's own button-press handler.
    //
    // Cheat1 "OpenDoors" is the host's (GalaxyEggbertGame::AdaptHubDoors(), Decor::
    // AdaptDoors() with m_bCheatDoors): it opens the hubs' doors only.

    // Cheat7 "CleanAll": real effect converts a SPECIFIC hazard/enemy
    // type list (`2,3,4,16,17,20,32,33,44,54,96,97` -- exactly this
    // class's own existing shared-kill-list set plus wasp/large-
    // creature/blupih/blupit) into an explosion decoration with a
    // screen-shake (real SmallShake, `Decor.cpp:1811`, plan.md
    // CAM-008, confirmed and wired 2026-07-14 -- see the returned
    // bool below), NOT "remove all mobile objects" (an earlier draft
    // description of this cheat was wrong -- treasures/pickups/
    // vehicles are untouched). Ported here as deactivating every
    // active instance of those 12 types; the explosion-decoration
    // visual is a documented simplification (no particle system
    // exists). Returns true if anything was actually destroyed, so
    // the caller only triggers its own CameraShake on a real
    // effect, same idiom as every other *ThisFrame() signal here.
    public bool CheatCleanAll(WorldRuntime worldRuntime)
    {
        // Decor::CheatAction CleanAll (Decor.cpp:1793-1822): each enemy becomes an explosion
        // (ObjectType8) where it was, with channel 10 (the caller's) and the small shake; no
        // piece flies away (the type is changed, not ObjectDelete'd).
        bool anyDestroyed = false;
        List<MobileObjSpec> explosions = new();
        foreach (var obj in worldRuntime.GetMobileObjectsMutable())
        {
            if (!obj.Active)
            {
                continue;
            }
            if (GetObjectDefinition(obj.Type).GenericContactHazard || obj.Type == ObjectType.ObjectType32 ||
                obj.Type == ObjectType.ObjectType33 || obj.Type == ObjectType.ObjectType44 ||
                obj.Type == ObjectType.ObjectType54)
            {
                obj.Active = false;
                anyDestroyed = true;
                AppendExplosionFlash(ObjectType.ObjectType8, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                    explosions);
            }
        }
        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var explosion in explosions)
        {
            objects.Add(explosion);
        }
        return anyDestroyed;
    }

    // Invert start/stop particle burst (plan.md VISUAL-014/015,
    // ObjectType41 on grant / ObjectType42 on expiry) -- spawns 4
    // instances around (blupiX,blupiY,blupiZ), one in each of the 4
    // real directions (up/down/+X/-X -- see .cpp for the real
    // screen-Y-to-world-Y sign flip, same convention as this engine's
    // camera shake). Real `Decor.cpp` confirms grant places them at an
    // exact 500 real-px radius (`ObjectStart(m_blupiPos, ...)`, no
    // pre-offset, `Decor.cpp:6048-6051`) while expiry places them
    // slightly closer at 400 real-px (`Decor.cpp:5137-5158`'s own
    // ±100px pre-offset partially cancelling the same 500px final
    // offset) -- both converted to this engine's world units via the
    // same 64px-per-tile scale used throughout. Called directly by the
    // game class at its own existing Invert grant/expiry sites (this
    // class's own Update() has already returned by the time those
    // fire, so it can't use the pendingSpawns deferred-spawn pattern --
    // reuses an inactive slot first, matching that same real
    // MoveObjectFree() slot-reuse semantics via a direct push instead).
    public void SpawnInvertBurst(WorldRuntime worldRuntime, float blupiX, float blupiY, float blupiZ, bool isGrant)
    {
        // Real behavior confirmed via direct Decor.cpp read (the general
        // `Decor::ObjectStart()` sets posStart=the spawn point itself,
        // posEnd=spawn point + the bucketed direction's real 500px reach,
        // step=2, stepAdvance=ScaleTime(|speedMagnitude*500/64|)=78 at this
        // build's 20Hz reference rate -- NOT an instant static burst; the
        // object is meant to visibly slide from posStart to posEnd over 78
        // ticks, though it always self-deletes (phase>=16, see below) long
        // before actually arriving). Grant spawns each instance exactly AT
        // Blupi (no pre-offset), reaching a full 500px-out posEnd. Expiry
        // additionally pre-offsets each spawn point 100px in the OPPOSITE
        // direction before the same 500px push (`Decor.cpp:5145-5156`,
        // e.g. the "up" instance spawns 100px below Blupi then pushes up
        // 500px, netting a 400px-above final posEnd but sweeping back
        // through Blupi's own position along the way) -- both use the same
        // 64px-per-tile scale used throughout this engine's own atlas/
        // movement math.
        const float kReach = 500.0f / 64.0f;
        const float kExpiryPreOffset = 100.0f / 64.0f;
        ObjectType type = isGrant ? ObjectType.ObjectType41 : ObjectType.ObjectType42;

        // Real screen-Y (up/down) maps to this engine's world-Y (height),
        // same convention already established for camera shake and Ghost
        // mode's vertical flight -- real screen-up (the real `speed=-60`
        // case) is world +Y here, real screen-down (`speed=60`) is world
        // -Y. Real screen-X (left/right) maps directly to world X with no
        // sign flip, same convention used everywhere else this session.
        ReadOnlySpan<Float3> dirs =
        [
            new(0.0f, 1.0f, 0.0f),  // up
            new(0.0f, -1.0f, 0.0f), // down
            new(1.0f, 0.0f, 0.0f),  // +X (real "right")
            new(-1.0f, 0.0f, 0.0f), // -X (real "left")
        ];

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var dir in dirs)
        {
            float startOffset = isGrant ? 0.0f : -kExpiryPreOffset;
            float endOffset = isGrant ? kReach : (kReach - kExpiryPreOffset);

            MobileObjSpec spec = new();
            spec.Type = type;
            spec.Active = true;
            spec.Phase = 0.0f;
            spec.CurrentX = spec.PosStartX = blupiX + dir[0] * startOffset;
            spec.CurrentY = spec.PosStartY = blupiY + dir[1] * startOffset;
            spec.CurrentZ = spec.PosStartZ = blupiZ + dir[2] * startOffset;
            spec.PosEndX = blupiX + dir[0] * endOffset;
            spec.PosEndY = blupiY + dir[1] * endOffset;
            spec.PosEndZ = blupiZ + dir[2] * endOffset;
            spec.PatrolStep = 2; // real step=2 -- skips the dwell-at-start phase, matches Pollution puff's own spawn
            spec.PatrolTime = 0.0f;
            spec.StepAdvanceTicks = 78.0f; // real |magnitude-10 * 500/64| -- same for grant and expiry, see comment above

            bool placed = false;
            foreach (var slot in objects)
            {
                if (!slot.Active)
                {
                    slot.CopyFrom(spec);
                    placed = true;
                    break;
                }
            }
            if (!placed)
            {
                objects.Add(spec);
            }
        }
    }

    // Real Clear4/Saw death VFX (`Decor::BlupiDead`'s own Clear4
    // branch, Decor.cpp:6608-6613): 3 ObjectType41 particles (up/
    // right/left, no "down" -- decoded directly from the real
    // `ObjectStart(pos, ObjectType41, speed)` calls with speed
    // -70/20/-20 via `Decor::ObjectStart`'s own direction/magnitude
    // logic, Decor.cpp:7805-7869) + channel 75. Deterministic (Saw
    // death is always Clear4, no coinflip) -- called directly by the
    // game class in place of its existing `triggerDeath(ch75)` call
    // (which must instead pass playChannel=false to avoid double-
    // playing channel 75, since this method plays it itself, matching
    // the real source's own single call site for that sound).
    public void SpawnSawDeathBurst(WorldRuntime worldRuntime, float blupiX, float blupiY, float blupiZ, Sound sound)
    {
        // Real `Decor::BlupiDead`'s own Clear4 branch (Decor.cpp:
        // 6608-6613): 3 `ObjectStart(pos, ObjectType41, speed)` calls with
        // speed -70/20/-20, decoded via `Decor::ObjectStart`'s own real
        // direction/magnitude logic (Decor.cpp:7805-7869, same function
        // SpawnInvertBurst() above already ports): speed<-50 -> up
        // (magnitude = |speed+50| = 20), speed>0 -> right (magnitude 20),
        // speed<0 -> left (magnitude 20) -- no "down" direction, unlike
        // Invert's 4-direction burst. Same real 500px short-circuit reach
        // (`SearchDistRight()`'s own flat-500 case for ObjectType41,
        // confirmed by SpawnInvertBurst()'s own comment) but a LARGER
        // stepAdvance than Invert's (magnitude 20 vs Invert's 10, so real
        // `ScaleTime(|20*500/64|)` = 156 ticks, not 78).
        const float kReach = 500.0f / 64.0f;
        ReadOnlySpan<Float3> dirs =
        [
            new(0.0f, 1.0f, 0.0f),  // up
            new(1.0f, 0.0f, 0.0f),  // +X (real "right")
            new(-1.0f, 0.0f, 0.0f), // -X (real "left")
        ];

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var dir in dirs)
        {
            MobileObjSpec spec = new();
            spec.Type = ObjectType.ObjectType41;
            spec.Active = true;
            spec.Phase = 0.0f;
            spec.CurrentX = spec.PosStartX = blupiX;
            spec.CurrentY = spec.PosStartY = blupiY;
            spec.CurrentZ = spec.PosStartZ = blupiZ;
            spec.PosEndX = blupiX + dir[0] * kReach;
            spec.PosEndY = blupiY + dir[1] * kReach;
            spec.PosEndZ = blupiZ + dir[2] * kReach;
            spec.PatrolStep = 2;
            spec.PatrolTime = 0.0f;
            spec.StepAdvanceTicks = 156.0f; // real |magnitude 20 * 500/64|

            bool placed = false;
            foreach (var slot in objects)
            {
                if (!slot.Active)
                {
                    slot.CopyFrom(spec);
                    placed = true;
                    break;
                }
            }
            if (!placed)
            {
                objects.Add(spec);
            }
        }
        sound.Play(SoundChannel.SoundChannel75);
    }

    // A wrecked vehicle's explosion (ObjectType9, Decor.cpp:5427: a vehicle that meets
    // water), called by the game class, which wrecks it.
    public void SpawnWreck(WorldRuntime worldRuntime, float x, float y, float z)
    {
        MobileObjSpec spec = new();
        spec.Type = ObjectType.ObjectType9;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = x;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = y;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;
        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    private void ByeByeAdd(ByeByePiece piece, float rotationSpeed, float animationSpeed)
    {
        // Decor::ByeByeAdd (Decor.cpp:10058-10080): rotation from 0, sideways 10-19 px a tick
        // either way.
        piece.RotationDegrees = 0.0f;
        piece.Phase = 0.0f;
        piece.RotationSpeed = rotationSpeed;
        piece.AnimationSpeed = animationSpeed;
        int across = Distributions.UniformInt(rng_, 0, 9);
        bool right = Distributions.UniformInt(rng_, 0, 999) % 2 == 0;
        piece.SpeedX = (float)(right ? across + 10 : -(across + 10));
        byeBye_.Add(piece);
    }

    // the 20 Hz ticks not yet stepped
    // ObjectDelete: the object goes; one of the listed types leaves a piece (ByeByePiece).
    private void Retire(MobileObjSpec obj)
    {
        // Decor::ObjectDelete (Decor.cpp:7881-7916): the listed types fly away, rotating 17 a
        // tick (the bulldozer 7, the fish and the bird 33), the invert potion at half speed.
                obj.Active = false;
        switch (obj.Type)
        {
            case ObjectType.ObjectType4:
            case ObjectType.ObjectType12:
            case ObjectType.ObjectType16:
            case ObjectType.ObjectType17:
            case ObjectType.ObjectType20:
            case ObjectType.ObjectType40:
            case ObjectType.ObjectType96:
            case ObjectType.ObjectType97:
            break;
            default:
            return;
        }
        ByeByePiece piece = new();
        piece.Look = obj.Clone();
        piece.Look.Active = true;
        piece.X = obj.CurrentX;
        piece.Y = obj.CurrentY;
        piece.Z = obj.CurrentZ;
        float rotation = obj.Type == ObjectType.ObjectType4                                  ? 7.0f
            : (obj.Type == ObjectType.ObjectType17 || obj.Type == ObjectType.ObjectType20) ? 33.0f
            : 17.0f;
        ByeByeAdd(piece, rotation, obj.Type == ObjectType.ObjectType40 ? 0.5f : 1.0f);
    }

    // The game class's own pieces: the helicopter lost (ByeByeHelico: rotation 7, speed 0.5),
    // a fan destroyed by touching it (ModifDecor: rotation 17).
    public void ByeByeHelicopter(float x, float y, float z)
    {
        ByeByePiece piece = new();
        piece.Helicopter = true;
        piece.X = x;
        piece.Y = y;
        piece.Z = z;
        ByeByeAdd(piece, 7.0f, 0.5f);
    }

    public void ByeByeFan(ushort icon, float x, float y, float z)
    {
        ByeByePiece piece = new();
        piece.FanIcon = icon;
        piece.X = x;
        piece.Y = y;
        piece.Z = z;
        ByeByeAdd(piece, 17.0f, 1.0f);
    }

    private void TickByeBye(float dt)
    {
        // Decor::ByeByeStep (Decor.cpp:10082-10117), once a 20 Hz tick; pixels to cells, screen y
        // down to Galaxy's y up.
        byeByeTicks_ += dt * 20.0f;
        while (byeByeTicks_ >= 1.0f)
        {
            byeByeTicks_ -= 1.0f;
            for (int k = 0; k < byeBye_.Count;)
            {
                var piece = byeBye_[k];
                float speed = piece.AnimationSpeed;
                float rest = 10.0f - piece.Phase;
                if (rest > 0.0f)
                {
                    piece.Y += MathF.Pow(rest, 1.5f) * speed / 64.0f;
                }
                else if (rest < 0.0f)
                {
                    piece.Y -= MathF.Pow(-rest, 1.5f) * speed / 64.0f;
                }
                piece.X += piece.SpeedX * speed / 64.0f;
                if (piece.SpeedX > 0.0f)
                {
                    piece.SpeedX -= speed;
                }
                else if (piece.SpeedX < 0.0f)
                {
                    piece.SpeedX += speed;
                }
                piece.RotationDegrees += piece.RotationSpeed;
                piece.Phase += speed;
                if (piece.Phase > 30.0f)
                {
                    byeBye_.RemoveAt(k);
                }
                else
                {
                    ++k;
                }
            }
        }
    }

    // A still effect where it is (an expiring particle: the crusher's flash 90, the balloon's
    // end 91, the tentacle 53; BD-0054), called by the game class.
    public void SpawnEffect(WorldRuntime worldRuntime, ObjectType type, float x, float y, float z)
    {
        MobileObjSpec spec = new();
        spec.Type = type;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = x;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = y;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;
        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    // Fan-hit shockwave flash (plan.md CAM-009-adjacent, ObjectType11)
    // -- a single instance spawned exactly at (x,y,z), no offset (real
    // `ObjectStart(celSwitch, ObjectType11, 0)`, `Decor.cpp:5467` --
    // the real `celSwitch` -34/-34 pixel pre-offset is a 2D
    // sprite-corner-anchoring artifact, not meaningful for this
    // engine's center-anchored billboards, same reasoning already
    // applied to every other real `ObjectStart(..., 0)` site this
    // session). Called directly by the game class at its own existing
    // Fan-hazard site (`InteractionSystem::Update()` isn't involved
    // in that check), same reasoning as `SpawnInvertBurst()` above.
    public void SpawnFanHitFlash(WorldRuntime worldRuntime, float x, float y, float z)
    {
        MobileObjSpec spec = new();
        spec.Type = ObjectType.ObjectType11;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = x;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = y;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    // Re-spawns a pickup at its original position as a static, active
    // object (real `ObjectStart(pos, type, 0)`, speed=0) -- called by
    // the game class once the real 2-stage freeze resolves for
    // Sucette/Drink/Charge (plan.md `173`).
    public void RespawnPickupItem(WorldRuntime worldRuntime, float x, float y, float z, ObjectType type)
    {
        // Real `ObjectStart(pos, type, 0)` at the real 2-stage pickup's own completion
        // (Decor.cpp:3212-3235/3048-3057, plan.md `173`) -- a static respawn (speed=0, no
        // posEnd/patrol movement) of the SAME pickup at its original position.
        MobileObjSpec spec = new();
        spec.Type = type;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = x;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = y;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    // Teleporter arc (plan.md VISUAL-010, ObjectType92) -- despite
    // Def/ObjectType.hpp's own "spawned when Blupi uses a charged attack"
    // doc comment, the ONLY real spawn site is the teleporter-trigger
    // block (`Decor.cpp:5593-5606`, already this engine's own existing
    // `TriggerTeleport()` call site) -- a single instance at
    // (blupiX, blupiY+5/64, blupiZ) (real `celSwitch = (blupiPos.X,
    // blupiPos.Y-5)`, screen Y- -> world Y+, the usual sign flip), no
    // further offset (`speed=0`). Real self-delete at phase>=128, a
    // long 6.4s lifetime matching this engine's own
    // `BlupiController::kTeleportDuration` exactly -- the arc plays
    // for the whole teleport transit. Called directly by the game
    // class at its own existing `TriggerTeleport()` success site, same
    // reasoning as `SpawnFanHitFlash()` above.
    public void SpawnTeleportArc(WorldRuntime worldRuntime, float x, float y, float z)
    {
        MobileObjSpec spec = new();
        spec.Type = ObjectType.ObjectType92;
        spec.Active = true;
        spec.Phase = 0.0f;
        const float kOffsetY = 5.0f / 64.0f; // real celSwitch.Y = blupiPos.Y - 5 (screen), world Y+ (sign flip)
        spec.CurrentX = spec.PosStartX = spec.PosEndX = x;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = y + kOffsetY;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    // Blupi touches an object of this type (object minus Blupi, cells): the original's boxes
    // (Decor::MoveObjectDetect, BD-0021), for the caller's own contacts (vehicles, BD-0024).
    // The exact MoveObjectDetect contact box, in relative collision coordinates (Y before -0.5 render shift).
    public static SolidBox ObjectContactBox(ObjectType type, float x, float y, float z)
    {
                float objAcross = 28.0f, objTop = 36.0f, objBottom = 60.0f;
        if (type == ObjectType.ObjectType3)
        {
            objTop = 0.0f;
            objBottom = 24.0f;
        }
        else if (type == ObjectType.ObjectType17 || type == ObjectType.ObjectType20 || type == ObjectType.ObjectType44 ||
            type == ObjectType.ObjectType54)
        {
            objTop = 16.0f;
            objBottom = 44.0f;
        }
        else if (type == ObjectType.ObjectType23)
        {
            objAcross = 16.0f;
            objTop = 10.0f;
            objBottom = 28.0f;
        }
        float across = objAcross * 0.5f / 64.0f;
        return new(x-across,x+across,y+(60.0f-objBottom)/64.0f,y+(60.0f-objTop)/64.0f,z-across,z+across);
    }

    public static SolidBox BlupiContactBox(float x, float y, float z, float widen = 0, float above = 0, float below = 0)
    {
        float across = (28.0f + 2.0f * widen) * 0.5f / 64.0f;
        return new(x-across,x+across,y+(2.0f-below)/64.0f,y+(49.0f+above)/64.0f,z-across,z+across);
    }

    // Riding accepts Blupi's feet in this volume; its middle Y is the platform's top.
    public static SolidBox LiftRideBox(float x, float y, float z)
    {
        const float kFootReach = 0.5f + 0.15f;
        float top = LiftRiderCenterY(y);
        return new(x-kFootReach,x+kFootReach,top-0.2f,top+0.2f,z-kFootReach,z+kFootReach);
    }

    public static bool BlupiTouches(ObjectType type, float dx, float dy, float dz)
    {
        return MoveObjectTouches(type, dx, dy, dz);
    }

    // Decor::MockeryDetect (Decor.cpp:9518-9601; BD-0044): the taunt an enemy beside Blupi, or
    // lava or a crusher under his jump, calls for -- Mockery (63) at one ahead of him, Mockeryi
    // (64) behind him or under his jump, Mockeryp (83) at the big creature (54), None for the
    // tracking enemy (2) ahead or nothing near. The caller gates it (no cooldown, no vehicle,
    // bar, balloon or squash, in control) and arms the answer as an Ouf.
    public static BlupiAction MockeryDetect(WorldRuntime worldRuntime, float blupiX, float blupiY, float blupiZ, float yaw, bool airborne)
    {
                var world = worldRuntime.GetWorld();
        if (airborne)
        {
            // In the air, lava or a crusher in the column under his middle, 30 or 94 px under his
            // feet (his middle + 64 and + 128): Mockeryi. Galaxy's crushers stand in the walking
            // row as the original's do; its lava lies a row lower, as the floor (IsLave's floor
            // convention, GP-0447), so lava is looked for a cell further down.
            int n = (int)(world.BlocksPerAxis);
            int gx = (int)(Std.Lround(blupiX)) + WorldRuntime.kWorldCenterX;
            int gz = (int)(Std.Lround(blupiZ)) + WorldRuntime.kWorldCenterZ;
            ushort BlockBelow(float pixels)
            {
                int gy = (int)(MathF.Floor(blupiY - pixels / 64.0f));
                if (gx < 0 || gz < 0 || gy < 0 || gx >= n || gy >= n || gz >= n)
                {
                    return 0;
                }
                return world.GetBlock((ushort)(gx), (ushort)(gy),
                    (ushort)(gz))
                    .Type;
            }
            foreach (float below in (float[])[30.0f, 94.0f])
            {
                if (BlockTypes.IsCrusher(BlockBelow(below)) ||
                    BlockDefinitionRegistry.Instance.Get(BlockBelow(below + 64.0f)).Hazard ==
                    BlockHazardKind.Lava)
                {
                    return BlupiAction.Mockeryi;
                }
            }
        }
        // The boxes: Blupi 60 px across, from 11 to 60 px under the top of his cell (to 150 in the
        // air); an enemy 60 across, the bottom 24 px of its cell (36-60). Across is X and Z alike.
        float reach = 60.0f / 64.0f;
        float blupiBottom = airborne ? 150.0f : 60.0f;
        float fwdX = MathF.Sin(yaw);
        float fwdZ = -MathF.Cos(yaw);
        foreach (var obj in worldRuntime.GetMobileObjects())
        {
            if (!obj.Active)
            {
                continue;
            }
            switch (obj.Type)
            {
                case ObjectType.ObjectType2:
                case ObjectType.ObjectType4:
                case ObjectType.ObjectType16:
                case ObjectType.ObjectType20:
                case ObjectType.ObjectType23:
                case ObjectType.ObjectType32:
                case ObjectType.ObjectType33:
                case ObjectType.ObjectType44:
                case ObjectType.ObjectType54:
                case ObjectType.ObjectType96:
                case ObjectType.ObjectType97:
                break;
                default:
                continue;
            }
            float dx = obj.CurrentX - blupiX;
            float dz = obj.CurrentZ - blupiZ;
            float dyScreen = -(obj.CurrentY - blupiY) * 64.0f; // screen y grows downward
            if (MathF.Abs(dx) >= reach || MathF.Abs(dz) >= reach || !(36.0f + dyScreen < blupiBottom) ||
                !(60.0f + dyScreen > 11.0f))
            {
                continue;
            }
            if (obj.Type == ObjectType.ObjectType54)
            {
                return BlupiAction.Mockeryp;
            }
            // Ahead of him (the original: to the side he faces), the first such enemy decides: the
            // tracking one (2) calls for nothing, the search stops there too.
            if (fwdX * dx + fwdZ * dz > 0.0f)
            {
                return obj.Type == ObjectType.ObjectType2 ? BlupiAction.None : BlupiAction.Mockery;
            }
            return BlupiAction.Mockeryi;
        }
        return BlupiAction.None;
    }

    // A teleport's arrival (Decor.cpp:6355-6356): two ObjectType27 sparkle clusters sliding
    // +X and -X from where he lands, toward the nearest wall each way (BD-0017).
    public void SpawnTeleportArrival(WorldRuntime worldRuntime, float x, float y, float z)
    {
        // Decor.cpp:6355-6356: `ObjectStart(m_blupiPos, ObjectType27, 20)` and `(..., -20)` -- two
        // sparkle clusters sliding right and left from where he lands. ObjectStart sends each as far
        // as SearchDistRight reaches (Decor.cpp:7628: from his own cell to the first solid one) at
        // ScaleTime(|20 * dist / 64|) ticks for the distance, 20 ticks a cell; ObjectType27 lives
        // 24 ticks, so a cluster drifts about a cell. Screen right is world +X, as for the Invert
        // burst (SpawnInvertBurst).
        int gx = 0, gy = 0, gz = 0;
        ToGridCell(worldRuntime.GetWorld(), x, y, z, out gx, out gy, out gz);
        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (int dir in (int[])[1, -1])
        {
            float cells = 1.0f + (float)(SearchAirDistance(worldRuntime.GetWorld(), gx, gy, gz, dir, 0, 0));
            MobileObjSpec spec = new();
            spec.Type = ObjectType.ObjectType27;
            spec.Active = true;
            spec.Phase = 0.0f;
            spec.CurrentX = spec.PosStartX = x;
            spec.CurrentY = spec.PosStartY = y;
            spec.CurrentZ = spec.PosStartZ = z;
            spec.PosEndX = x + (float)(dir) * cells;
            spec.PosEndY = y;
            spec.PosEndZ = z;
            spec.PatrolStep = 2; // ObjectStart's step=2: straight out, no dwell at the start
            spec.PatrolTime = 0.0f;
            spec.StepAdvanceTicks = 20.0f * cells;
            bool placed = false;
            foreach (var slot in objects)
            {
                if (!slot.Active)
                {
                    slot.CopyFrom(spec);
                    placed = true;
                    break;
                }
            }
            if (!placed)
            {
                objects.Add(spec);
            }
        }
    }

    // Real pre-check for SpawnWaterSplash()'s "only one Plouf/Tiplouf
    // active at once" gate (`Decor.cpp:6993-6998`/`7007-7012`).
    public bool HasActiveObjectOfType(WorldRuntime worldRuntime, ObjectType type)
    {
        foreach (var obj in worldRuntime.GetMobileObjects())
        {
            if (obj.Active && obj.Type == type)
            {
                return true;
            }
        }
        return false;
    }

    // Water splash (plan.md PICKUP-078/080, ObjectType14/35) -- real
    // `Decor::MoveObjectPlouf()`/`MoveObjectTiplouf()` (`Decor.cpp:
    // 6991-7025`), confirmed via direct source read during 2026-07-17
    // water-splash research. Both are static (no posEnd slide, real
    // `ObjectStart(pos, type, 0)`), single-instance-at-a-time (a real
    // pre-check scans for an already-active instance of the SAME type
    // and no-ops if found -- reproduced by the caller checking
    // `HasActiveObjectOfType()` before calling this, same idiom as
    // every other "only one at a time" pickup gate this session).
    // Real self-delete: Plouf phase>=14, Tiplouf phase>=6 (`Decor.cpp:
    // 8599-8622`) -- handled generically in `Update()`'s per-object
    // loop, same as every other cosmetic burst. Called directly by the
    // game class at its own water Surf/Nage transition site, same
    // reasoning as `SpawnFanHitFlash()` above.
    public void SpawnWaterSplash(WorldRuntime worldRuntime, ObjectType type, float x, float y, float z)
    {
        MobileObjSpec spec = new();
        spec.Type = type;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = x;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = y;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    // Ambient rising water bubble (plan.md PICKUP-079, ObjectType15) --
    // real `Decor::MoveObjectBlup()` (`Decor.cpp:7027-7070`): scans
    // upward from (x,y,z) counting consecutive water-tile columns
    // (this engine's `BlockTypes::isWater()`, matching the real
    // "icon==91 or icon==92" check's intent), spawns a bubble that
    // rises exactly that many tiles (posEnd = start + count, real
    // `stepAdvance = ScaleTime(count*10)`, this build's already-
    // established 1:1 tick convention) and self-deletes on arrival
    // (folded into the shared `AdvancePatrolStep()`'s existing
    // ObjectType23-arrival branch, since real source treats both
    // identically at that exact junction, `Decor.cpp:8095-8098`). A
    // no-op if there's no clear water column above (count<=0), matching
    // the real guard exactly. Called periodically from the game class
    // while `BlupiController::IsNage()`, keyed off
    // `WorldRuntime::GetAnimPhase()` the same way every other real
    // `m_time %`-gated periodic effect in this engine already is.
    public void SpawnWaterBubble(WorldRuntime worldRuntime, World world, float x, float y, float z)
    {
        // Real `pos.Y -= 20` pre-offset (Decor.cpp:7037) before the column
        // scan -- a small upward nudge, less than one full 64px tile.
        const float kPreOffset = 20.0f / 64.0f;
        float startY = y + kPreOffset;

        int blocksPerAxis = (int)(world.BlocksPerAxis);
        int gx = (int)(Std.Lround(x)) + WorldRuntime.kWorldCenterX;
        int gz = (int)(Std.Lround(z)) + WorldRuntime.kWorldCenterZ;
        int count = 0;
        if (gx >= 0 && gz >= 0 && gx < blocksPerAxis && gz < blocksPerAxis)
        {
            for (int gy = (int)(Std.Lround(startY)); gy < blocksPerAxis; ++gy)
            {
                if (gy < 0)
                {
                    continue;
                }
                var block = world.GetBlock((ushort)(gx), (ushort)(gy),
                    (ushort)(gz))
                    .Type;
                if (!BlockTypes.IsWater(block))
                {
                    break;
                }
                ++count;
            }
        }
        --count; // real `num--` (Decor.cpp:7050) -- don't count the tile Blupi is standing in

        if (count <= 0)
        {
            return;
        }

        MobileObjSpec spec = new();
        spec.Type = ObjectType.ObjectType15;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = x;
        spec.CurrentY = spec.PosStartY = startY;
        spec.PosEndY = startY + (float)(count);
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = z;
        spec.PatrolStep = 2; // real step=2 -- skips the dwell-at-start phase, matches SpawnInvertBurst()'s own spawn
        spec.PatrolTime = 0.0f;
        spec.StepAdvanceTicks = (float)(count) * 10.0f; // real ScaleTime(count*10), 1:1 tick convention

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    // Pollution puff (plan.md VISUAL-013, ObjectType36) -- real
    // vehicle-exhaust smoke, confirmed via direct source read
    // (`Decor::MoveObjectPollution()`, `Decor.cpp:6877-6989`). Called
    // once per frame unconditionally (the real function is called from
    // 4 different movement-mode branches, but is itself the gate --
    // `if (!flag) return;` -- so a single unconditional call is
    // behaviorally equivalent). isHelicopter/isOvercraft/isJeep/isTank
    // are NOT mutually exclusive in the real source's own if-chain, but
    // only one can realistically be true at a time (Blupi drives one
    // vehicle at a time). isMoving is the real `m_blupiVitesseX==0.0`
    // check (false = stationary); ascending is real `m_blupiSpeedY<0.0`
    // (Overcraft) / `m_blupiVitesseY<-5.0` (Helicopter, threshold
    // dropped as a simplification -- just "moving up"); facingDX>=0 is
    // real `GalaxyEggbert::Def::Direction::Right`. Real `m_blupiPhase` (Jeep/Tank's own
    // emission schedule) is Blupi's own animation-state-phase counter,
    // reset on every real action-state change -- this engine has no
    // equivalent action-state machine yet (no visible Blupi model/
    // animation exists at all, NEXT.md's single largest gap), so this
    // reuses the same monotonic, never-resetting tick counter as
    // Helicopter/Overcraft's real `m_time` -- a deliberate, documented
    // simplification for this purely-cosmetic effect (the puff cadence
    // drifts out of exact sync with real per-action resets, but still
    // produces the same irregular-feeling emission pattern). Spawns via
    // the existing generic `AdvancePatrolStep()` machinery (sets
    // `posStart`/`posEnd`/`stepAdvanceTicks`/`patrolStep=2` directly,
    // matching real `ObjectStart()`'s own `step=2` skip-the-dwell-phase
    // behavior) rather than a bespoke interpolation block --
    // `SpawnInvertBurst()`/treasure sparkle were refactored the same
    // day (2026-07-14) to also use this shared machinery.
    public void TickPollutionPuff(WorldRuntime worldRuntime, float blupiX, float blupiY, float blupiZ, bool isHelicopter, bool isOvercraft, bool isJeep, bool isTank, bool isMoving, bool ascending, int facingDX)
    {
        ++pollutionTick_;
        int realTime = pollutionTick_;       // real m_time -- exact for Helicopter/Overcraft below
        int blupiPhase = pollutionTick_;     // stands in for real m_blupiPhase -- see this method's own header comment

        bool flag = false;
        float pointX = 0.0f, pointY = 0.0f;
        int num = 20;

        if (isHelicopter)
        {
            if (ascending)
            {
                if (realTime % 20 != 0 && realTime % 20 != 2 && realTime % 20 != 5 && realTime % 20 != 8 &&
                    realTime % 20 != 10 && realTime % 20 != 11 && realTime % 20 != 16 && realTime % 20 != 18)
                {
                    return;
                }
            }
            else if (!isMoving)
            {
                if (realTime % 50 != 0 && realTime % 50 != 12 && realTime % 50 != 30)
                {
                    return;
                }
            }
            else if (realTime % 20 != 0 && realTime % 20 != 3 && realTime % 20 != 5 && realTime % 20 != 11 &&
                realTime % 20 != 15)
            {
                return;
            }
            pointX = 22.0f;
            flag = true;
        }
        if (isOvercraft)
        {
            if (ascending)
            {
                if (realTime % 20 != 0 && realTime % 20 != 2 && realTime % 20 != 5 && realTime % 20 != 8 &&
                    realTime % 20 != 11 && realTime % 20 != 13 && realTime % 20 != 14 && realTime % 20 != 18)
                {
                    return;
                }
                num = 58;
                // Real `m_random.get()->Next(-10, 10)` -- no RNG exists
                // anywhere else in this engine; a small deterministic
                // stand-in seeded by the tick counter is used instead,
                // since only cosmetic jitter (not gameplay) depends on it.
                pointX = (float)(((pollutionTick_ * 1103515245 + 12345) / 65536) % 21 - 10);
                pointY = 22.0f;
            }
            else
            {
                if (realTime % 50 != 0 && realTime % 50 != 12 && realTime % 50 != 30)
                {
                    return;
                }
                num = 20;
                pointX = 30.0f;
            }
            flag = true;
        }
        if (isJeep)
        {
            if (!isMoving)
            {
                if (blupiPhase % 50 != 0 && blupiPhase % 50 != 12 && blupiPhase % 50 != 20 && blupiPhase % 50 != 35)
                {
                    return;
                }
            }
            else if (blupiPhase % 20 != 0 && blupiPhase % 20 != 3 && blupiPhase % 20 != 5 && blupiPhase % 20 != 11 &&
                blupiPhase % 20 != 15)
            {
                return;
            }
            pointX = 32.0f;
            flag = true;
        }
        if (isTank)
        {
            if (!isMoving)
            {
                if (blupiPhase % 50 != 0 && blupiPhase % 50 != 15 && blupiPhase % 50 != 28)
                {
                    return;
                }
            }
            else if (blupiPhase % 20 != 0 && blupiPhase % 20 != 4 && blupiPhase % 20 != 12)
            {
                return;
            }
            pointX = 35.0f;
            flag = true;
        }
        if (!flag)
        {
            return;
        }

        float spawnX = blupiX;
        if (facingDX >= 0) // real GalaxyEggbert::Def::Direction::Right
        {
            spawnX -= (pointX - 5.0f) / 64.0f;
            if (num < 50)
            {
                num = -num;
            }
        }
        else
        {
            spawnX += pointX / 64.0f;
        }
        float spawnY = blupiY - pointY / 64.0f; // real screen-Y+ -> this engine's world Y- (established sign flip)
        float spawnZ = blupiZ;

        // Real `ObjectStart()`'s speed-bucket encoding (same as
        // SpawnInvertBurst()/AppendSparkleBurst() -- >50 down, <-50 up
        // [never reached here, |num|<=58], >0 right, <0 left) and its real
        // flat 500px reach for this GalaxyEggbert::Def::ObjectType (`Decor::SearchDistRight()`,
        // `Decor.cpp:7628-7653`).
        const float kReach = 500.0f / 64.0f;
        float endX = spawnX, endY = spawnY;
        int magnitude = default;
        if (num > 50)
        {
            endY -= kReach;
            magnitude = num - 50;
        }
        else if (num > 0)
        {
            endX += kReach;
            magnitude = num;
        }
        else
        {
            endX -= kReach;
            magnitude = -num;
        }

        MobileObjSpec spec = new();
        spec.Type = ObjectType.ObjectType36;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spawnX;
        spec.CurrentY = spec.PosStartY = spawnY;
        spec.CurrentZ = spec.PosStartZ = spawnZ;
        spec.PosEndX = endX;
        spec.PosEndY = endY;
        spec.PosEndZ = spawnZ;
        spec.PatrolStep = 2; // real step=2 -- skips the dwell-at-start phase entirely
        spec.PatrolTime = 0.0f;
        spec.StepAdvanceTicks = (float)(Std.Abs(magnitude * 500 / 64));

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    // Shield/Power magic trail (plan.md VISUAL-011/E3D-MIG-??,
    // ObjectType57/27) -- real `Decor.cpp:5204-5237`: while Shield or
    // Power is active, drops a single static sparkle marker exactly at
    // Blupi's current position every time he has moved a real
    // Manhattan (X+Y, screen-space) distance of >=40px since the last
    // drop (`m_blupiPosMagic`), then resets the tracker to the new
    // drop point -- a breadcrumb trail, not a burst (posStart=posEnd=
    // spawn point, no offset/interpolation, same `speed=0` shape as
    // `SpawnFanHitFlash()`). Real `m_blupiPosMagic` is a SINGLE shared
    // tracker (Shield/Power/Hide can never be active simultaneously,
    // per this engine's own mutually-exclusive `GalaxyEggbert::Def::SecretPower` enum), so
    // one tracker suffices here too. `ResetMagicTrail()` mirrors every
    // real grant site's own `m_blupiPosMagic = m_blupiPos` (confirmed
    // at multiple real grant sites, e.g. `Decor.cpp:6022`) -- call it
    // at Shield/Power's own grant sites, same idiom as
    // `SpawnInvertBurst()`'s grant-site call. The distance toward the
    // 40px threshold is the original's Manhattan distance, over X, Y
    // and Z in 3D. Hide's own afterimage trail (`ObjectType58`, a copy of
    // his own current picture) is the host's (BD-0056), not here. Real
    // level-load/respawn resets of `m_blupiPosMagic` (several
    // additional real call sites) are also NOT modeled -- a minor,
    // accepted simplification (a stale tracker only shifts the first
    // post-respawn marker's exact trigger point, cosmetic only).
    public void ResetMagicTrail(float x, float y, float z)
    {
        magicTrailLastX_ = x;
        magicTrailLastY_ = y;
        magicTrailLastZ_ = z;
    }

    public void TickMagicTrail(WorldRuntime worldRuntime, float blupiX, float blupiY, float blupiZ, bool isShielded, bool isPowered)
    {
        if (!isShielded && !isPowered)
        {
            return;
        }

        // The original's Manhattan distance (Decor.cpp:5204-5237), over all three axes in 3D, so
        // walking along Z leaves a trail too.
        const float kThreshold = 40.0f / 64.0f;
        float dist = MathF.Abs(blupiX - magicTrailLastX_) + MathF.Abs(blupiY - magicTrailLastY_) +
            MathF.Abs(blupiZ - magicTrailLastZ_);
        if (dist < kThreshold)
        {
            return;
        }

        MobileObjSpec spec = new();
        spec.Type = isShielded ? ObjectType.ObjectType57 : ObjectType.ObjectType27;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = blupiX;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = blupiY;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = blupiZ;

        var objects = worldRuntime.GetMobileObjectsMutable();
        bool placed = false;
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                placed = true;
                break;
            }
        }
        if (!placed)
        {
            objects.Add(spec);
        }

        ResetMagicTrail(blupiX, blupiY, blupiZ);
    }

    // Removes any existing EventsThisFrame() entry of the same Kind before appending newEvent
    // -- used by RequestVoyage()/RequestClear2Ascend() and the 4 death-lock trigger sites
    // below (INFRA-007, plan.md §7) to preserve the exact "only one such request can be
    // pending at a time, a later one silently replaces an earlier same-frame one" behavior the
    // pre-queue flat member representation gave for free via plain assignment (see
    // EventKind::VoyageRequested/DeathLockRequested's own comments), and for EnemyNearMiss
    // (one a frame, however many enemies pass). NOT used for the other Kinds -- those never
    // had a single-flat-member representation to begin with.
    private void ReplaceEvent(EventKind kind, Event newEvent)
    {
        events_.RemoveAll(e => e.Kind == kind);
        events_.Add(newEvent);
    }

    // Records a this-frame voyage request (see the public API comment
    // above for the world/fixed-point split). Called from the pickup
    // switch, TryPerso(), and the key-gated-door block.
    private void RequestVoyage(VoyageKind kind, int iconId, bool isButtonChannel, float worldX, float worldY, float worldZ, float fixedX, float fixedY, bool worldIsStart)
    {
        // Overwrites any UN-CONSUMED same-frame request (see the public
        // API comment's documented rare-edge-case simplification).
        var @event = new Event { Kind = EventKind.VoyageRequested };
        @event.VoyageKind = kind;
        @event.VoyageIconId = iconId;
        @event.VoyageIsButtonChannel = isButtonChannel;
        @event.VoyageWorldX = worldX;
        @event.VoyageWorldY = worldY;
        @event.VoyageWorldZ = worldZ;
        @event.VoyageFixedX = fixedX;
        @event.VoyageFixedY = fixedY;
        @event.VoyageWorldIsStart = worldIsStart;
        @event.VoyageIsAscend = false;
        ReplaceEvent(EventKind.VoyageRequested, @event);
    }

    // Records a this-frame Clear2Ascend request from the generic-
    // hazard-contact site (the only Clear2 trigger site inside
    // Update() itself, with no camera access -- see
    // EventKind::VoyageRequested's own comment).
    private void RequestClear2Ascend(float worldX, float worldY, float worldZ)
    {
        var @event = new Event { Kind = EventKind.VoyageRequested };
        @event.VoyageKind = VoyageKind.Clear2Ascend;
        @event.VoyageIconId = 230;
        @event.VoyageIsButtonChannel = false;
        @event.VoyageWorldX = worldX;
        @event.VoyageWorldY = worldY;
        @event.VoyageWorldZ = worldZ;
        @event.VoyageWorldIsStart = true;
        @event.VoyageIsAscend = true;
        @event.VoyageAscendOffsetY = 300.0f; // real Decor.cpp:6595 (Clear2's own pos2.Y offset)
        ReplaceEvent(EventKind.VoyageRequested, @event);
    }

    // INFRA-006 pilot (plan.md §7): looks up `obj.type` in
    // kSecretPowerPickupHandlers (InteractionSystem.cpp's own
    // anonymous namespace) and applies its rule -- replaces what used
    // to be 5 near-identical `case` bodies in Update()'s own switch
    // with one shared dispatch. No-op if `obj.type` isn't one of the 5
    // handled types (only ever called from those 5 case labels, see
    // the call site's own comment).
    private void TryGrantSecretPowerPickup(MobileObjSpec obj, bool blupiCanGrantShield, bool blupiCanGrantPower, bool blupiCanGrantCloud, bool blupiCanGrantHide, bool blupiCanGrantInvert, bool blupiActionPressedEdge)
    {
        foreach (var handler in kSecretPowerPickupHandlers)
        {
            if (handler.Type != obj.Type)
            {
                continue;
            }
            bool gateOpen = handler.Gate switch
            {
                Gate.Shield => blupiCanGrantShield,
                Gate.Power => blupiCanGrantPower,
                Gate.Cloud => blupiCanGrantCloud,
                Gate.Hide => blupiCanGrantHide,
                Gate.Invert => blupiCanGrantInvert,
                _ => false,
            };
            if (gateOpen && (!handler.RequiresActionButton || blupiActionPressedEdge))
            {
                Retire(obj); // the invert potion flies away (ObjectDelete, BD-0049)
                var @event = new Event { Kind = handler.GrantedEvent };
                if (handler.HasPositionPayload)
                {
                    @event.PickupX = obj.CurrentX;
                    @event.PickupY = obj.CurrentY;
                    @event.PickupZ = obj.CurrentZ;
                }
                events_.Add(@event);
            }
            return;
        }
    }

    // INFRA-006 3rd family (plan.md §7): looks up `obj.type` in
    // kBasicPickupHandlers (InteractionSystem.cpp's own anonymous
    // namespace) and applies its rule -- replaces what used to be 5
    // near-identical `case` bodies in Update()'s own switch with one
    // shared dispatch. No-op if `obj.type` isn't one of the 5 handled
    // types (only ever called from those 5 case labels, see the call
    // site's own comment). Dynamite's gate is checked at its call site.
    private void TryCollectBasicPickup(MobileObjSpec obj, List<MobileObjSpec> pendingSpawns)
    {
        foreach (var handler in kBasicPickupHandlers)
        {
            if (handler.Type != obj.Type)
            {
                continue;
            }
            obj.Active = false;
            RequestVoyage(handler.VoyageKind, handler.VoyageIcon, false, obj.CurrentX, obj.CurrentY, obj.CurrentZ,
                handler.EndX, handler.EndY, true);
            if (handler.SpawnsSparkleBurst)
            {
                AppendSparkleBurst(obj.CurrentX, obj.CurrentY, obj.CurrentZ, pendingSpawns);
            }
            return;
        }
    }

    // Called by the game class once it has resolved both endpoints
    // (projecting whichever one was still a world position). Force-
    // completes any voyage already in flight first (see class comment).
    // worldAnchorX/Y/Z is Blupi's own 3D world position at the moment
    // the voyage started -- unused by every pickup kind (defaulted to
    // 0), but needed by Clear3Ascend to anchor its own real continuous
    // world-space puff-particle spawn (see TickVoyage()'s own comment).
    public void BeginVoyage(WorldRuntime worldRuntime, VoyageKind kind, int iconId, bool isButtonChannel, float startX, float startY, float endX, float endY, Sound sound, float worldAnchorX = 0.0f, float worldAnchorY = 0.0f, float worldAnchorZ = 0.0f)
    {
        // Real `VoyageInit()`'s own force-complete-the-previous-one
        // behavior (`Decor.cpp:10160-10164`).
        if (voyageKind_ != VoyageKind.None)
        {
            ApplyVoyageReward(worldRuntime, sound);
        }

        voyageKind_ = kind;
        voyageIconId_ = iconId;
        voyageIsButton_ = isButtonChannel;
        voyageStartX_ = startX;
        voyageStartY_ = startY;
        voyageEndX_ = endX;
        voyageEndY_ = endY;
        voyagePhase_ = 0.0f;
        voyageWorldAnchorX_ = worldAnchorX;
        voyageWorldAnchorY_ = worldAnchorY;
        voyageWorldAnchorZ_ = worldAnchorZ;
        // Real `(|dx|+|dy|)/10`, integer-truncated (`Decor.cpp:10169-10172`).
        int dx = (int)(MathF.Abs(endX - startX));
        int dy = (int)(MathF.Abs(endY - startY));
        voyageTotal_ = (float)((dx + dy) / 10);
        // Real fixed-duration overrides (`Decor.cpp:10222-10226`) --
        // NOT distance-proportional despite the 300px/2000px real ascend
        // distance, matching real VoyageInit's own icon==230/40 overrides
        // exactly.
        if (kind == VoyageKind.Clear2Ascend)
        {
            voyageTotal_ = 100.0f;
        }
        else if (kind == VoyageKind.Clear3Ascend)
        {
            voyageTotal_ = 50.0f;
        }
        else if (kind == VoyageKind.LifeLoss)
        {
            voyageTotal_ = 40.0f; // real ScaleTime(40), Decor.cpp:10173
        }

        // Real touch-time sounds (`Decor::VoyageInit`'s own per-icon
        // cases) -- independent of the deferred reward-applied sound
        // played later in ApplyVoyageReward(). Treasure's completes-the-
        // set distinction is decided by the caller (RequestVoyage()'s own
        // iconId/kind are fixed per pickup, but the SOUND choice for
        // Treasure needs treasuresCollected_/totalTreasures_ read here
        // since Treasure hasn't incremented yet at this point).
        switch (kind)
        {
            case InteractionSystem.VoyageKind.Treasure:
            {
                bool completesSet = (treasuresCollected_ + 1 >= totalTreasures_);
                sound.Play(completesSet ? SoundChannel.SoundChannel19
                    : SoundChannel.SoundChannel11);
                break;
            }
            case InteractionSystem.VoyageKind.Key1:
            case InteractionSystem.VoyageKind.Key2:
            case InteractionSystem.VoyageKind.Key3:
            sound.Play(SoundChannel.SoundChannel11);
            break;
            case VoyageKind.Egg:
            sound.Play(SoundChannel.SoundChannel12);
            break;
            case VoyageKind.Perso:
            sound.Play(SoundChannel.SoundChannel60);
            break;
            case InteractionSystem.VoyageKind.Dynamite:
            sound.Play(SoundChannel.SoundChannel60);
            break;
            case VoyageKind.BulletPack:
            sound.Play(SoundChannel.SoundChannel54);
            break;
            case VoyageKind.Clear2Ascend:
            case VoyageKind.Clear3Ascend:
            sound.Play(SoundChannel.SoundChannel74);
            break;
            // LifeLoss: the ONLY Voyage kind whose effect fires at START, not
            // completion -- matches real VoyageInit's own inline `m_nbVies--`
            // (Decor.cpp:10172-10176). The caller has already captured
            // Lives() BEFORE this call for the start-position argument (real
            // `VoyageGetPosVie(m_nbVies)` uses the PRE-decrement value, since
            // it's evaluated as a call argument before VoyageInit's body
            // runs) -- LoseLife() here is what actually applies the
            // decrement (and the real reset-to-3 + game-over detection, via
            // its own existing logic, for the case the caller predicted
            // would NOT be game-over).
            case VoyageKind.LifeLoss:
            LoseLife();
            sound.Play(SoundChannel.SoundChannel9);
            break;
            // DoorUnlock: real source plays no immediate sound at all --
            // its dynamic icon never matches any of VoyageInit's
            // fixed-icon checks (confirmed via direct source read,
            // Decor.cpp:10141-10226).
            default:
            break;
        }
    }

    private void TickVoyage(float dt, WorldRuntime worldRuntime, Sound sound)
    {
        if (voyageKind_ == VoyageKind.None)
        {
            return;
        }
        int tickBefore = (int)(voyagePhase_);
        voyagePhase_ += dt * 20.0f; // same dt*20 real-20Hz-tick convention as AdvancePatrolStep
        // Real icon-cycle animation (`Decor::VoyageStep`'s own `if
        // (m_voyagePhase < m_voyageTotal) { if (m_time % ScaleTime(2) == 0
        // && icon in [230,241]) icon++ }`, Decor.cpp:10241-10252) -- uses
        // this voyage's own phase as the tick source (ScaleTime(2)==2 at
        // this build's reference rate), since this engine has no single
        // global `m_time` frame counter to match exactly. Once per even tick reached, not every
        // frame while the tick is even (that turned the angel about three times too fast at 60
        // frames a second; OR-0047).
        if (voyageKind_ == VoyageKind.Clear2Ascend && voyagePhase_ < voyageTotal_)
        {
            for (int tick = tickBefore + 1; tick <= (int)(voyagePhase_); ++tick)
            {
                if (tick % 2 == 0 && ++voyageIconId_ > 241)
                {
                    voyageIconId_ = 230;
                }
            }
        }
        if (voyageKind_ == VoyageKind.Clear3Ascend)
        {
            SpawnLavaAscendPuff(worldRuntime);
        }
        if (voyagePhase_ >= voyageTotal_)
        {
            ApplyVoyageReward(worldRuntime, sound);
        }
    }

    // Real `Decor::VoyageDraw`'s icon==40 puff spawn (Decor.cpp:
    // 10331-10348), called once per TickVoyage() while Clear3Ascend is
    // active (see TickVoyage()'s own comment).
    private void SpawnLavaAscendPuff(WorldRuntime worldRuntime)
    {
        // Real `Decor::VoyageDraw`'s icon==40 special case (Decor.cpp:
        // 10331-10348): every tick while the ascend is active, spawns a
        // tiny ObjectType93 puff scattered by a fixed 7-value horizontal
        // table plus a wider vertical random range -- both halved/
        // quadrupled respectively during the real 30-tick pre-move delay
        // (`num==0`, i.e. phase<=30 here), giving a denser puff right at
        // the death spot before the icon itself appears (VoyageIconVisible()
        // is false for that same window). Real X/Y offsets are added in
        // 2D screen space; ported here as a small world-space X/Y jitter
        // around Blupi's own death position (voyageWorldAnchor{X,Y,Z}_,
        // set by BeginVoyage()) -- this engine has no 2D decor-pixel space
        // to reproduce the real `pos.X -= 34; pos.X/Y += m_posDecor.X/Y`
        // conversion against.
        ReadOnlySpan<float> kHorizTable = [-8.0f, -6.0f, -4.0f, 0.0f, 4.0f, 6.0f, 8.0f];
        float horizOffset = kHorizTable[Distributions.UniformInt(rng_, 0, 6)];
        float vertOffset = (float)(Distributions.UniformInt(rng_, -10, 10));
        bool preMove = (voyagePhase_ - 30.0f) <= 0.0f;
        if (preMove)
        {
            horizOffset *= 0.5f;
            vertOffset *= 4.0f;
        }

        MobileObjSpec spec = new();
        spec.Type = ObjectType.ObjectType93;
        spec.Active = true;
        spec.Phase = 0.0f;
        spec.CurrentX = spec.PosStartX = spec.PosEndX = voyageWorldAnchorX_ + horizOffset / 64.0f;
        spec.CurrentY = spec.PosStartY = spec.PosEndY = voyageWorldAnchorY_ + vertOffset / 64.0f;
        spec.CurrentZ = spec.PosStartZ = spec.PosEndZ = voyageWorldAnchorZ_;

        var objects = worldRuntime.GetMobileObjectsMutable();
        foreach (var slot in objects)
        {
            if (!slot.Active)
            {
                slot.CopyFrom(spec);
                return;
            }
        }
        objects.Add(spec);
    }

    // Real 50/50 Clear1(nothing)/Clear2(ascend) coinflip
    // (`Decor::BlupiDead(action1, action2)`'s own `m_random.get()->
    // Next() % 2 == 0` choice, Decor.cpp:6551-6554), shared by the Fan
    // and generic-hazard-contact real trigger sites (the only 2 of
    // Clear2's 3 real trigger sites that aren't deterministic --
    // fall-off-world and Lava always pick Clear2/Clear3 outright).
    // Returns true if Clear2 was picked (caller then begins/requests
    // the ascend voyage + plays channel 74); false means Clear1 (do
    // nothing further -- Clear1 itself has no real VFX or sound).
    public bool RollClear2Coinflip()
    {
        return Distributions.UniformInt(rng_, 0, 1) == 1;
    }

    private void ApplyVoyageReward(WorldRuntime worldRuntime, Sound sound)
    {
        // Real `VoyageStep()`'s completion branch (`Decor.cpp:10254-10306`)
        // -- applies the real reward, then plays the shared "reward
        // applied" sound (channel 3) for every kind EXCEPT DoorUnlock
        // (whose dynamic icon never matches any of VoyageStep's own
        // fixed-icon checks, so real completion is silent for it). Played as the original does,
        // straight to the sound card (m_sound->PlayImage), past the hidden-Blupi filter (BD-0075).
        switch (voyageKind_)
        {
            case InteractionSystem.VoyageKind.Treasure:
            ++treasuresCollected_;
            ScanAndOpenTreasureDoors(worldRuntime, treasuresCollected_, sound);
            sound.PlayDirect(SoundChannel.SoundChannel3);
            break;
            case InteractionSystem.VoyageKind.Key1:
            keys1_ = 1; // held, not counted (m_blupiCle |= Key1, Decor.cpp:10278)
            sound.PlayDirect(SoundChannel.SoundChannel3);
            break;
            case InteractionSystem.VoyageKind.Key2:
            keys2_ = 1; // held, not counted (m_blupiCle |= Key2, Decor.cpp:10283)
            sound.PlayDirect(SoundChannel.SoundChannel3);
            break;
            case InteractionSystem.VoyageKind.Key3:
            keys3_ = 1; // held, not counted (m_blupiCle |= Key3, Decor.cpp:10288)
            sound.PlayDirect(SoundChannel.SoundChannel3);
            break;
            case VoyageKind.Egg:
            // m_nbVies++ while under MAX_EGG_COUNT (Decor.cpp:10264-10267).
            if (lives_ < kMaxEggCount)
            {
                ++lives_;
            }
            ++lifeEggCount_;
            sound.PlayDirect(SoundChannel.SoundChannel3);
            break;
            case InteractionSystem.VoyageKind.Dynamite:
            ++dynamiteCount_;
            sound.PlayDirect(SoundChannel.SoundChannel3);
            break;
            case VoyageKind.Perso:
            ++persoCount_;
            sound.PlayDirect(SoundChannel.SoundChannel3);
            break;
            case VoyageKind.BulletPack:
            // Real reward already applied immediately at touch time
            // (matches this engine's own bulletCount_ handling) --
            // only the deferred completion sound fires here.
            sound.PlayDirect(SoundChannel.SoundChannel3);
            break;
            case VoyageKind.DoorUnlock:
            // Clear2Ascend/Clear3Ascend: real completion is silent with no
            // reward -- neither icon 230 nor 40 appears in VoyageStep's
            // own completion if-chain (confirmed via direct source read).
            case VoyageKind.Clear2Ascend:
            case VoyageKind.Clear3Ascend:
            // LifeLoss: real completion (`Stop`/`m_blupiFocus=true`, unfreezing Blupi) is handled
            // by BlupiController's own independent life-loss-Voyage timer (see
            // TriggerDeathLock()'s own comment) -- the effect (LoseLife()) already fired at START
            // (BeginVoyage()'s own LifeLoss case), so completion here is a pure no-op.
            case VoyageKind.LifeLoss:
            case VoyageKind.None:
            default:
            break;
        }
        voyageKind_ = VoyageKind.None;
    }

    public float VoyageDrawX()
    {
        if (voyageKind_ == VoyageKind.None || voyageTotal_ <= 0.0f)
        {
            return voyageStartX_;
        }
        // Real `Decor::VoyageDraw`'s own icon==40 delay (Decor.cpp:
        // 10310-10316): position stays clamped to the start point for the
        // first 30 ticks -- only Clear3Ascend has this delay.
        float adjustedPhase =
            (voyageKind_ == VoyageKind.Clear3Ascend) ? Std.Max(voyagePhase_ - 30.0f, 0.0f) : voyagePhase_;
        float t = Std.Min(adjustedPhase / voyageTotal_, 1.0f);
        return voyageStartX_ + (voyageEndX_ - voyageStartX_) * t;
    }

    public float VoyageDrawY()
    {
        if (voyageKind_ == VoyageKind.None || voyageTotal_ <= 0.0f)
        {
            return voyageStartY_;
        }
        float adjustedPhase =
            (voyageKind_ == VoyageKind.Clear3Ascend) ? Std.Max(voyagePhase_ - 30.0f, 0.0f) : voyagePhase_;
        float t = Std.Min(adjustedPhase / voyageTotal_, 1.0f);
        return voyageStartY_ + (voyageEndY_ - voyageStartY_) * t;
    }

    // False only for Clear3Ascend during its real 30-tick pre-move
    // delay (`Decor::VoyageDraw`'s own `if (icon != 40 || channel !=
    // Element || num != 0) HudIcon(...)` guard, Decor.cpp:10318) --
    // every other kind (including Clear2Ascend, which has no delay)
    // is always visible while active.
    public bool VoyageIconVisible()
    {
        if (voyageKind_ == VoyageKind.None)
        {
            return false;
        }
        if (voyageKind_ == VoyageKind.Clear3Ascend && (voyagePhase_ - 30.0f) <= 0.0f)
        {
            return false;
        }
        return true;
    }

    // Cheat8 "AllTreasure": every active ObjectType5 is collected at
    // once (deactivated, `treasuresCollected_` incremented per
    // treasure found), then the existing treasure-gated door scan
    // (the same one a real pickup already triggers) opens every door
    // now satisfied -- reuses `OpenDoorAt()`/the real Channel11
    // fanfare, not a separate mechanism.
    public void CheatAllTreasure(WorldRuntime worldRuntime, Sound sound)
    {
        bool anyCollected = false;
        foreach (var obj in worldRuntime.GetMobileObjectsMutable())
        {
            if (obj.Active && obj.Type == ObjectType.ObjectType5)
            {
                obj.Active = false;
                ++treasuresCollected_;
                anyCollected = true;
            }
        }
        if (anyCollected)
        {
            sound.Play(SoundChannel.SoundChannel11);
            ScanAndOpenTreasureDoors(worldRuntime, treasuresCollected_, sound);
        }
    }

    // Cheat9 "EndGoal": real effect ALWAYS teleports Blupi to the
    // exit (`ObjectType7`), but only actually triggers a real win if
    // `treasuresCollected_ >= totalTreasures_` at that moment --
    // otherwise Blupi just arrives at the exit without winning (an
    // earlier draft description of this cheat as an unconditional
    // "win immediately" was wrong). Returns the exit's real position
    // via out-params (false if no active exit exists in the world);
    // the caller teleports Blupi there itself (this class has no
    // access to BlupiController) -- the EXISTING exit-contact
    // detection in Update() then naturally re-evaluates the real
    // win/no-win gate on the very next frame, so no separate
    // win-forcing logic is needed here at all.
    public bool CheatFindExit(WorldRuntime worldRuntime, ref float outX, ref float outY, ref float outZ)
    {
        foreach (var obj in worldRuntime.GetMobileObjects())
        {
            if (obj.Active && obj.Type == ObjectType.ObjectType7)
            {
                outX = obj.CurrentX;
                outY = obj.CurrentY;
                outZ = obj.CurrentZ;
                return true;
            }
        }
        return false;
    }
}
