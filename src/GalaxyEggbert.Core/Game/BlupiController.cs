using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

public sealed class BlupiController
{
    // Real walking speed: 8 px per 20 Hz tick once under way (Decor.cpp:3392-3404,
    // Tables::table_vitesse_march = {2, 4, 6, 8}: the 4-tick ease-in in Step(), BD-0059) at 64 px
    // per block, 8 * 20 / 64 = 2.5 blocks/s. It was 5.5 ("3D tuning") until 2026-10-24,
    // when the real Blupi model showed him gliding (user report: he moves too fast).
    public const float kMoveSpeed = 2.5f;
    // 135 deg/s since 2026-10-25 (user request: turning with Left/Right a little slower);
    // it was 180 deg/s, the first 3D tuning.
    public const float kTurnSpeed = 0.75f * 3.14159265f;
    public const float kJumpSpeed = 12.0f; // real "-16, no Power, clear headroom" baseline -- see kJumpSpeedPowered's own comment

    // Jump-height headroom modulation (plan.md TILE-041, real
    // Decor::IsNormalJump(), verified against mobile-eggbert-reference/
    // 12-hazards-and-interactables.md's "Jump physics" section --
    // corrected 2026-07-14, the old checklist description of this as a
    // special "tile that forces a jump" was wrong). Real 4 magnitudes:
    // clear-headroom+noPower=-16 (kJumpSpeed itself, the existing
    // baseline/anchor per kSpringBounceHeld/NotHeld's own comment),
    // clear-headroom+Power=-26, blocked-headroom+noPower=-12,
    // blocked-headroom+Power=-16 (coincidentally the same magnitude as
    // clear-headroom+noPower -- a real coincidence in mobile-eggbert's
    // own numbers, not a bug here). Same proportional-anchoring
    // technique as kSpringBounceHeld/NotHeld above.
    public const float kJumpSpeedPowered = kJumpSpeed * (26.0f / 16.0f);
    public const float kJumpSpeedReduced = kJumpSpeed * (12.0f / 16.0f);
    public const float kJumpSpeedReducedPowered = kJumpSpeed * (16.0f / 16.0f);

    // Real ground-jump gate (Decor.cpp:2913-2947, found 2026-07-16 while
    // researching E3D-MIG-065) also excludes Helico/Over/Balloon/Ecrase/
    // Jeep/Tank/Nage/Surf/Suspend entirely -- only Skateboard is allowed
    // through, with its OWN distinct velocity (-17 Power/-13 noPower),
    // not the headroom-modulated values above. This engine's jump gate
    // previously had no vehicle-mode check at all (the same "predates
    // vehicle modeling" gap already found/fixed this session for
    // Sucette/Drink/Charge/TriggerTeleport) -- Jeep/Tank could
    // incorrectly launch a normal Blupi jump; Skateboard used the wrong
    // (headroom-based) magnitude instead of its own. Same proportional-
    // anchoring technique as kJumpSpeedPowered/Reduced above.
    public const float kSkateboardJumpSpeed = kJumpSpeed * (13.0f / 16.0f);
    public const float kSkateboardJumpSpeedPowered = kJumpSpeed * (17.0f / 16.0f);

    public const float kGravity   = 25.0f;
    // His fastest fall: the original adds 2 to m_blupiVitesseY a tick while it is under 20
    // and moves him 2 * m_blupiVitesseY px (Decor.cpp:2965-2968), so he falls at most 40 px
    // a tick, 40 * 20 / 64 = 12.5 blocks/s (BD-0029; it was 10 here, read as 20 px a tick).
    public const float kFallLimit = -12.5f;
    // Blupi's height for collision: his head, the top of the original's BlupiRect (pos.Y + 11
    // of his 60-pixel sprite, feet at + 60), 49/64 of a block above his feet (2026-10-26).
    // He fits under a one-block ceiling standing; rising, his head stops on a ceiling, where
    // only his feet were checked before (in a three-high tunnel a jump took his body and the
    // camera up into the ceiling, reported by the world authoring).
    public const float kHeadHeight = 49.0f / 64.0f;
    // His body across, against walls (OR-0017): the original's box runs from pos.X + 12 to
    // + 48 of 60 px (Decor::BlupiRect), 18 px each side of his middle. In 3D on X and Z alike;
    // on foot and swimming (a vehicle keeps its point).
    public const float kBodyHalfWidth = 18.0f / 64.0f;
    public const float kBodyFootHeight = 2.0f / 64.0f;
    // Movement's actual sampled envelope. Crouching keeps it; vehicles use a column.
    public float MovementHalfWidth() { return IsInVehicle() ? 0.0f : kBodyHalfWidth; }
    public static SolidBox MovementBodyBox(float x, float y, float z, float halfWidth)
    {
        return new(x-halfWidth,x+halfWidth,y+(halfWidth>0 ? kBodyFootHeight : 0),y+kHeadHeight,z-halfWidth,z+halfWidth);
    }
    public SolidBox MovementBodyBox()
    { return MovementBodyBox(GetX(),GetY(),GetZ(),MovementHalfWidth()); }
    // Not a step-up: real Decor::TestPath() has none, so a one-tile step
    // stops Blupi until he jumps onto it (user report 2026-10-25: he
    // walked up steps by himself; this was 1.0, a whole block, until then).
    // What is left is a tolerance of 4 of a block's 64 pixels, so seams
    // between surfaces of almost equal height (a lift's top, a sub-cell
    // floor) cannot snag him.
    public const float kStepLimit = 4.0f / 64.0f;
    // Real animation rate: one table_blupi icon per 20 Hz tick (Decor.cpp:2370-2451,
    // m_blupiPhase++ every tick), which the one-shot durations below already assume
    // (e.g. kMockeryDuration = 92 icons / 20). It was 8 until 2026-10-24.
    public const float kAnimFps   = 20.0f;

    // Crusher squash state (plan.md E3D-MIG-143, `m_blupiEcrase` per
    // mobile-eggbert-reference/12-hazards-and-interactables.md, verified
    // directly against Decor.cpp:5549-5597/5180-5197). Real duration:
    // m_blupiTimeShield set to 100, decremented every Config::ScaleTime(2)
    // ticks -> 200 normalized ticks at the 20Hz reference rate = 10s;
    // modeled here as a plain 10s real-time countdown rather than the
    // tick-based decrement, same total duration. Squashed he moves by his
    // own speed (Decor.cpp:4109-4175, BD-0069): up to 4 px a tick on the
    // ground and 7 off it, gaining 1 a tick toward it with the stick held
    // (never cut back when the limit drops), losing 2 a tick without it;
    // he never falls as the others do -- his fall gains 1 px a tick up to
    // 2 px a tick (a speed past it, he keeps). It was half his walk and
    // the common gravity.
    public const float kEcraseDuration = 10.0f; // 100 levels, one every 2 ticks, when alone
    public const float kEcraseTickSeconds = 2.0f / 20.0f;
    public const float kEcraseGroundMax = 4.0f;  // px a tick
    public const float kEcraseAirMax = 7.0f;     // px a tick
    public const float kEcraseAccel = 1.0f;      // px a tick, a tick
    public const float kEcraseDecel = 2.0f;      // px a tick, a tick
    public const float kEcraseFallMax = 2.0f * 20.0f / 64.0f;         // blocks a second
    public const float kEcraseGravity = 1.0f * 20.0f / 64.0f * 20.0f;  // blocks a second, a second

    // Wasp "balloon" status (plan.md E3D-MIG-135, `m_blupiBalloon` per
    // mobile-eggbert-reference/04-enemy-behavior.md's ObjectType44
    // section, verified directly against Decor.cpp:5826-5863 (trigger)
    // and the recovery block right before Decor.cpp:5549 (same
    // m_blupiTimeShield=100/decremented-every-ScaleTime(2)-ticks
    // pattern as Crusher -- same real 10s duration, NOT the "100-tick"
    // read literally as 100 raw ticks).
    //
    // Blupi RISES while ballooned -- he does not merely stop falling
    // (corrected 2026-07-18 after two earlier wrong readings: first a
    // 20%-gravity "slow fall", then a "frozen at a fixed height"
    // zero-gravity suspension). The real balloon movement lives in its
    // own dedicated block, `Decor.cpp:4039-4106` (`if (m_blupiBalloon &&
    // m_blupiFocus)`), which the earlier passes never read -- they only
    // ever found the `!m_blupiBalloon`-gated fall trigger at
    // Decor.cpp:2823 and wrongly concluded "gravity off" meant "hold
    // still". That block continuously accelerates `m_blupiVitesseY`
    // UPWARD (negative in the real 2D screen-down Y space) every
    // `ScaleTime(6)` ticks:
    //   - no input:        accelerate to a -3.0 px/tick terminal rise
    //   - Jump or Up held: accelerate to a faster -5.0 px/tick rise
    //   - Down held:       decelerate back toward 0 (hover), never below
    // so Blupi drifts steadily up like a balloon until the status ends.
    //
    // Real units are px/tick at the pinned 20fps with 64px per block
    // (Config::FPS == Fps20 so ScaleTime(6) == 6 ticks == 0.3s;
    // Def.hpp:151-152 DIMOBJX/Y == 64). This engine is 1 block == 1.0
    // world unit with +Y up, so each real value converts as
    // `px/tick * 20 / 64`:
    //   3.0 px/tick -> 0.9375 units/s   (kBalloonRiseSpeed)
    //   5.0 px/tick -> 1.5625 units/s   (kBalloonRiseSpeedFast)
    //   1.0 px/tick per 0.3s -> 1.0417 units/s^2 (kBalloonRiseAccel)
    //
    // Both remaining gaps closed 2026-07-18 (user request, same day):
    //
    // 1) HORIZONTAL drift (`Decor.cpp:4059-4106`, the SAME `if
    // (m_blupiBalloon && m_blupiFocus)` block, right after the Y-rise
    // code above): real Blupi doesn't walk at his ordinary ground speed
    // while ballooned -- `m_blupiVitesseX` independently accelerates
    // toward a signed target of `m_blupiSpeedX * 10` px/tick (1.0
    // px/tick added every tick while a direction is held) and
    // decelerates back toward 0 at 2.0 px/tick/tick when released
    // (never overshooting past 0 into the opposite sign), with its own
    // `BlupiBloque` wall check per axis that zeroes the velocity dead
    // on contact. Ported as `m_balloonHorizontalSpeed`
    // (kBalloonHorizontalSpeed/Accel/Decel below, same px/tick*20/64
    // conversion as the rise constants), mirroring the existing
    // `m_vehicleSpeed` ramp system's shape but with the real distinct
    // accel/decel rates rather than one shared rate. The real
    // `BlupiBloque` wall-stop itself is NOT separately ported (it's a
    // narrow, mode-specific "easy move" acceleration-assist helper in
    // real source, not the main collision gate -- see ResolveMove()'s
    // own comment below) -- but as of INFRA-005 (plan.md §7, 2026-07-21)
    // this engine's real movement gate, `ResolveMove()`, DOES now apply
    // unconditionally regardless of grounded/airborne state, closing the
    // "no horizontal-wall-collision for any airborne movement" gap this
    // comment used to describe here. A floating/ballooned Blupi drifting
    // into a wall now stops against it, same as walking. Real
    // `m_blupiSpeedX`/`Y` are simple left/right/none directional flags
    // (`InputPad.cpp:1104-1105`), the same real-vs-3D reinterpretation
    // already used everywhere else in this class: "world X" becomes
    // "along Blupi's current facing" (`moveInput`), since this engine's
    // tank controls have no independent strafe axis to map real
    // Y-during-Balloon (real up/down) onto -- Up/Down instead reuse
    // `lookUpHeld`/`crouchHeld`, the same pair the Helicopter/Overcraft
    // branch above already established for an analogous "no strafe axis"
    // reason.
    //
    // 2) The rise is CEILING-BLOCKED, not a "clip through anything"
    // ascent (corrected from an earlier wrong claim that it matched
    // Helicopter/Overcraft's own free-clip gap): real source's general
    // per-frame movement resolver, `Decor::TestPath()`
    // (`Decor.cpp:6782`), is a swept collision check applied to the
    // FINAL merged `end` position every frame regardless of which
    // status produced it -- confirmed directly, it stops Blupi against
    // solid decor in any direction, including straight up during a
    // balloon rise, exactly like walking into a wall. As of INFRA-005
    // (plan.md §7, 2026-07-21), `ResolveMove()` (this engine's own
    // `TestPath()` equivalent) provides this same real behavior
    // unconditionally for every mode, including the jump apex and
    // Helicopter/Overcraft -- no longer scoped to the balloon rise
    // specifically the way this comment originally described it.
    //
    // Real units are px/tick at the pinned 20fps with 64px per block
    // (Config::FPS == Fps20 so ScaleTime(6) == 6 ticks == 0.3s;
    // Def.hpp:151-152 DIMOBJX/Y == 64). This engine is 1 block == 1.0
    // world unit with +Y up, so each real value converts as
    // `px/tick * 20 / 64`:
    //   3.0 px/tick        -> 0.9375 units/s    (kBalloonRiseSpeed)
    //   5.0 px/tick        -> 1.5625 units/s    (kBalloonRiseSpeedFast)
    //   1.0 px/tick/0.3s   -> 1.0417 units/s^2  (kBalloonRiseAccel)
    //   10.0 px/tick       -> 3.125 units/s     (kBalloonHorizontalSpeed)
    //   1.0 px/tick/tick   -> 6.25 units/s^2    (kBalloonHorizontalAccel)
    //   2.0 px/tick/tick   -> 12.5 units/s^2    (kBalloonHorizontalDecel)
    public const float kBalloonDuration = 10.0f; // 100 levels, one every 2 ticks, when alone
    public const float kBalloonTickSeconds = 2.0f / 20.0f;
    public const float kBalloonRiseSpeed = 0.9375f;
    public const float kBalloonRiseSpeedFast = 1.5625f;
    public const float kBalloonRiseAccel = 1.0417f;
    public const float kBalloonHorizontalSpeed = 3.125f;
    public const float kBalloonHorizontalAccel = 6.25f;
    public const float kBalloonHorizontalDecel = 12.5f;

    // Spring bounce (plan.md E3D-MIG-145, icon 211 = BlockTypes::Spring,
    // verified directly against Decor.cpp:2835-2911/7312-7320). Real
    // bounce velocity depends on whether Jump is held at the moment of
    // contact and whether the "Power" (GalaxyEggbert::Def::SecretPower) state is active:
    // held+Power=-25, held+noPower=-19, not-held+Power=-16,
    // not-held+noPower=-10 (negative=upward in the real source's own
    // convention); the Power's two since 2026-11-04 (BD-0063, it said
    // "Power isn't modeled yet"). kJumpSpeed itself has no
    // documented real-value derivation (tuned by feel, not
    // transcribed), so these preserve the REAL PROPORTION between the
    // spring's two magnitudes and the real baseline ground-jump
    // velocity (`IsNormalJump`'s held+noPower=-16) applied on top of
    // this engine's own already-tuned kJumpSpeed, not an independent
    // absolute-unit re-derivation.
    public const float kSpringBounceHeld = kJumpSpeed * (19.0f / 16.0f);
    public const float kSpringBounceNotHeld = kJumpSpeed * (10.0f / 16.0f);
    public const float kSpringBounceHeldPowered = kJumpSpeed * (25.0f / 16.0f);
    public const float kSpringBounceNotHeldPowered = kJumpSpeed * (16.0f / 16.0f);

    // Teleporter transit duration (plan.md E3D-MIG-147, icons 330-333,
    // verified directly against Decor.cpp:6349, `Config::ScaleTime(128)`
    // -- 128 ticks at the real 20Hz reference rate = 6.4s exactly, a
    // direct transcription, not an approximation).
    public const float kTeleportDuration = 6.4f;

    // Real "Bye" farewell freeze (plan.md BLUPI-049, found 2026-07-17,
    // verified directly against Decor.cpp:6436: `m_blupiPhase ==
    // Config::ScaleTime(30)` -- 30 ticks at the real 20Hz reference
    // rate = 1.5s exactly, a direct transcription). Real trigger is
    // narrow: ONLY stepping onto a hub-screen world-select marker
    // (`Decor::IsWorld()`, `Decor.cpp:5476-5488`) -- NOT the level-
    // exit-reached path, PauseBack, or PauseRestart, all of which
    // change level instantly in real source with no Bye at all. Real
    // behavior during the freeze: `m_blupiFocus=false` (input frozen,
    // modeled below the same way Teleporte freezes everything),
    // `m_blupiFront=true` (turns to face the camera -- the caller sets
    // this via SetYaw() once at trigger time, since only it knows
    // where the camera is). No dedicated per-frame "wave" sprite table
    // exists in real source (checked Tables.cpp/Decor.cpp directly) --
    // the "farewell" is really just standing still, turned front-on,
    // for 1.5s, so GetAnimIcon() below falls through to the same
    // static Stop-pose already used for DeathLocked/PickupBusy.
    public const float kByeDuration = 1.5f;

    // Real `table_blupi` frameCount/20.0f durations for the one-shot
    // action animations below (Switch 10 frames, TakeDynamite 18,
    // PutDynamite 26), passed to TriggerOneShotAnim() by the caller.
    public const float kSwitchDuration = 10.0f / 20.0f;
    public const float kTakeDynamiteDuration = 18.0f / 20.0f;
    public const float kPutDynamiteDuration = 26.0f / 20.0f;
    public const float kTakeSkateDuration = 20.0f / 20.0f;
    public const float kDeposeSkateDuration = 20.0f / 20.0f;
    public const float kFireTankDuration = 6.0f / 20.0f;
    // HelicoGlu (table_blupi 58, 14 frames): the helicopter drops a glue ball
    // (InteractionSystem, blupiDropsGlue).
    public const float kHelicoGluDuration = 14.0f / 20.0f;

    // Real Mockery(63)/Mockeryi(64)/Mockeryp(83) durations (same
    // frameCount/20.0f conversion) and the real 300-tick (15s)
    // re-trigger cooldown (`Decor.cpp:9520/3152/3166`, `m_blupiTimeMockery`). The cooldown starts
    // at the taunt's sound, tick 1 of Mockery and tick 6 of Mockeryi; Mockeryp sets none
    // (Decor.cpp:3147-3183; BD-0044). A taunt is armed as an Ouf by the caller's MockeryDetect
    // and plays if he stands idle within kMockeryWithin of the last detection
    // (Decor.cpp:6311-6319); walking on does not disarm it (6321-6324).
    public const float kMockeryDuration = 92.0f / 20.0f;
    public const float kMockeryiDuration = 104.0f / 20.0f;
    public const float kMockerypDuration = 60.0f / 20.0f;
    public const float kMockeryCooldown = 300.0f / 20.0f;
    public const float kMockeryCooldownAt = 1.0f / 20.0f;
    public const float kMockeryiCooldownAt = 6.0f / 20.0f;
    public const float kMockeryWithin = 20.0f / 20.0f;

    // Water breath gauge (plan.md E3D-MIG-148, `m_blupiLevel`, verified
    // against mobile-eggbert-reference/12-hazards-and-interactables.md's
    // "Water depth state machine" section): starts at 100, ticks down by
    // 1 every `Config::ScaleTime(5)` ticks -- 5 ticks at the real 20Hz
    // reference rate = 0.25s/level, a direct transcription (same
    // ScaleTime-at-20Hz-baseline technique already used for
    // kTeleportDuration above), giving the real ~25s (100 x 0.25s)
    // maximum submersion time. Only ticks while genuinely submerged
    // (Nage) -- standing at the surface (Surf) does not consume it, and
    // it resets to full whenever Nage ends (matches the real "gauge
    // hidden" behavior on resurfacing, not a persisted shared resource
    // across dives).
    public const int kWaterGaugeMax = 100;
    public const int kWaterGaugeRedThreshold = 25;
    public const float kWaterGaugeTickSeconds = 5.0f / 20.0f;

    // Swimming, as the original's (2026-10-26, Decor.cpp:4542-4573 Nage, 4656-4692 Surf,
    // 5336-5357 out of the water; ticks of 1/20 s, 64 pixels a block). In the water there is
    // no gravity: Jump or RightShift swims up, LeftShift down, the speed easing by one pixel
    // a tick toward five a tick; with neither Blupi drifts up a pixel a tick while he stands
    // still and holds his depth while he swims along. At the surface (Surf) he floats with
    // his feet 46 of the surface tile's 64 pixels below its top (IsSurfWater's band) and
    // stays there until he dives; Jump there, with open dry air above his head, makes the
    // weak jump (-12, -16 powered) out of the water, onto a bank up to about a block above
    // the water. Until 2026-10-26 full gravity pulled him off the surface, so he bobbed in
    // front of a bank and never got out.
    public const float kSwimSpeed = 5.0f * 20.0f / 64.0f;
    public const float kSwimDriftSpeed = 1.0f * 20.0f / 64.0f;
    public const float kSwimAccel = 1.0f * 20.0f * 20.0f / 64.0f;
    public const float kSurfFloatHeight = 18.0f / 64.0f;
    // Along, in the water (Decor.cpp:4574-4610 Nage, 4693-4729 Surf): his speed eases toward 8 px
    // a tick by 1 a tick (2 a tick back to 0 with no key), and each tick he moves that times the
    // stroke's table over 7 (Nage, table_vitesse_nage {2,1,5,10,8,6,4}, an entry 2 ticks: 5.9 px a
    // tick on average) or over 10 (Surf, table_vitesse_surf {0,2,5,8,3,0}: 2.4). He walked at 8.
    public const float kWaterAlongMax = 8.0f;   // px a tick
    public const float kWaterAlongAccel = 1.0f; // px a tick, a tick
    public const float kWaterAlongDecel = 2.0f; // px a tick, a tick

    // Secret powers (plan.md E3D-MIG-170/172, real m_blupiShield/Power/
    // Cloud/Hide + shared m_blupiTimeShield, verified directly against
    // Decor.cpp ~5071-5137/~6014-6087, NOT the reference doc's own
    // speculative "Sp0-Sp7 tile icons" guess -- that guess is WRONG,
    // see GetSecretPower()'s own comment for the correction. Only one
    // is ever active at a time (matches Def/SecretPower.hpp's own
    // documented invariant); all 4 start their shared 100-level gauge
    // at the same value but tick down at their OWN real rate, giving
    // 4 different real durations despite the same start value:
    // Shield every ScaleTime(5)=0.25s/level (25s total), Power every
    // ScaleTime(3)=0.15s/level (15s), Cloud/Hide every ScaleTime(4)=
    // 0.2s/level (20s each) -- all 4 are direct transcriptions, not
    // approximations. Real per-power warning sounds fire at the exact
    // real remaining-level thresholds (Shield@10, Power@20, Cloud@25,
    // Hide@20).
    public const int kSecretPowerMax = 100;
    public const float kShieldTickSeconds = 5.0f / 20.0f;
    public const float kPowerTickSeconds = 3.0f / 20.0f;
    public const float kCloudTickSeconds = 4.0f / 20.0f;
    public const float kHideTickSeconds = 4.0f / 20.0f;
    public const int kShieldWarnLevel = 10;
    public const int kPowerWarnLevel = 20;
    public const int kCloudWarnLevel = 25;
    public const int kHideWarnLevel = 20;

    // Invert/Mirror (plan.md PICKUP-011, real m_blupiInvert, ObjectType40,
    // verified against mobile-eggbert-reference/13-object-pickups.md's
    // "Mirror/Invert" section, Decor.cpp ~6040-6052). Independent of the
    // 4 powers above (its own separate flag/gauge, not part of the
    // mutually-exclusive GalaxyEggbert::Def::SecretPower slot) -- real gate is only
    // `!m_blupiHide`, so it coexists with Shield/Power/Cloud and even
    // active vehicle rides. Shares the same 100-level gauge shape and
    // Power's own real ScaleTime(3)=0.15s/level tick rate (a direct
    // transcription, "tying with Power for the shared-timer buffs'
    // fastest decrement" per the reference doc), but has NO warning
    // stage (unlike the 4 powers above) -- confirmed in the same doc.
    public const int kInvertMax = 100;
    public const float kInvertTickSeconds = 3.0f / 20.0f;

    // Suspended/hanging bar-and-rope movement mode (plan.md TILE-045,
    // real Decor::GetTypeBarre()/m_blupiSuspend, verified against
    // mobile-eggbert-reference/10-blupi-mechanics.md's "Suspended/
    // hanging mode" section + a direct Decor.cpp read, 2026-07-14,
    // Decor.cpp:4732-4790/7158-7193). Real trigger icons 138/202
    // (BlockTypes.hpp doesn't need new named constants for these --
    // GetBarreCellType() below checks the raw icon values directly,
    // same convention as isMobileTransparent()'s own raw-icon table).
    // Grab is AUTOMATIC (no button) whenever standing at a "Hanging"
    // cell (bar tile with open space below) and not already doing
    // something else exclusive -- matches the real trigger exactly.
    // Horizontal movement while hanging: the original's speedX * 5 px a
    // tick, no ramp (Decor.cpp:4734-4743), 5 * 20 / 64 blocks a second by
    // the walk's own conversion (8 px a tick = kMoveSpeed); it reused the
    // walk's 8 until 2026-11-04 (BD-0068). kSuspendReleaseSpeed
    // is proportionally anchored to kJumpSpeed the same way as the jump-
    // headroom constants (real fixed -11.0 vs the real jump baseline
    // -16.0 already anchored to kJumpSpeed). He lets go only after
    // holding Jump (or Up) for kSuspendJumpWindUpTicks, JumpSuspend's
    // wind-up (Decor.cpp:4769-4789); let go of the key earlier and he
    // hangs on. Real 5-tick
    // no-regrab grace timer (both the free-fall-drop and jump-release
    // paths) is a direct ScaleTime(5)-at-20Hz transcription, same
    // technique as kWaterGaugeTickSeconds/kTeleportDuration.
    public const float kSuspendMoveSpeed = 5.0f * 20.0f / 64.0f;
    public const float kSuspendReleaseSpeed = kJumpSpeed * (11.0f / 16.0f);
    public const float kSuspendJumpWindUpTicks = 10.0f; // ScaleTime(10), Decor.cpp:4780
    public const float kSuspendNoRegrabSeconds = 5.0f / 20.0f;
    public const float kSuspendDropHoldSeconds = 5.0f / 20.0f;

    // Ghost mode free-flight speed (plan.md BLUPI-111, see
    // ToggleGhost()'s own comment). Real `BlupiGhostStep()`
    // (`Decor.cpp:2639-2705`, `#ifdef MODERN`) moves Blupi directly
    // along BOTH real screen axes at `m_blupiSpeedX/Y * 4.0` -- a
    // real, exact 4x multiplier on the same per-frame speed value
    // normal walking already uses, not an approximation. This engine
    // has no strafe input (tank controls only: turn + forward/back),
    // so the real X-axis free movement is adapted to the same
    // forward/back-along-facing-yaw shape every other mode here
    // already uses (a natural 3D adaptation, not a new mechanic);
    // the real Y-axis (screen-vertical) maps directly to this
    // engine's own world-Y (height) -- see the dedicated
    // jumpPressed/crouchHeld reuse in Step()'s own ghost branch for
    // how vertical flight is driven without inventing a new keybind.
    public const float kGhostSpeed = kMoveSpeed * 4.0f;

    // Vehicle mounts (plan.md E3D-MIG-171, real m_blupiHelico/Jeep/Tank/
    // Skate/Over, verified against mobile-eggbert-reference/
    // 10-blupi-mechanics.md §6/13-object-pickups.md's own "Vehicle
    // mounts" section). Real per-mode horizontal max-speed/accel/decel
    // are given in mobile-eggbert's own tick-domain px/tick units with
    // no established px-to-this-engine conversion factor (unlike
    // vertical fall distance, which had a real "match by feel duration"
    // precedent) -- these constants instead preserve the REAL RELATIVE
    // PROPORTION between vehicles (Jeep fastest at 20px/tick, Tank/
    // Overcraft slowest confirmed ground/hover modes at 12, Skateboard
    // 15, Helicopter's "normal" setting 16 -- "easy move" isn't
    // modeled, always using the normal-setting figures), anchored to an
    // arbitrary-but-reasonable "vehicles feel faster than walking"
    // baseline (kJeepMaxSpeed = kMoveSpeed * 2.5), same technique
    // already used for kSpringBounceHeld/NotHeld. Real accel=1.0/tick
    // for every mode below happens to convert to the SAME engine accel
    // (2.5 * kMoveSpeed) under this scaling -- not a coincidence, a
    // consequence of anchoring proportionally; decel differs per mode
    // since real decel rates differ (Tank stops fastest at 3.0/tick,
    // Overcraft/Skateboard hold momentum longest at 1.0/tick, matching
    // the doc's own "holds momentum longer" note).
    public const float kVehicleAccel = kMoveSpeed * 2.5f;
    public const float kJeepMaxSpeed = kMoveSpeed * 2.5f;       // real 20px/tick
    public const float kJeepDecel = kVehicleAccel * 2.0f;       // real decel 2.0/tick
    public const float kTankMaxSpeed = kMoveSpeed * 1.5f;       // real 12px/tick
    public const float kTankDecel = kVehicleAccel * 3.0f;       // real decel 3.0/tick
    public const float kOvercraftMaxSpeed = kMoveSpeed * 1.5f;  // real 12px/tick
    public const float kOvercraftDecel = kVehicleAccel * 1.0f;  // real decel 1.0/tick
    public const float kSkateboardMaxSpeed = kMoveSpeed * 1.875f; // real 15px/tick
    public const float kSkateboardDecel = kVehicleAccel * 1.0f; // real decel 1.0/tick
    // The helicopter as the original flies it: Def::EasyMove is always true (Def.hpp:210), so its
    // "easy" figures are the real ones (Decor.cpp:3724-3835): 12 px a tick along, gaining 0.5 a
    // tick, losing 2; up to 7 px a tick, down to 8, 0.5 a tick either way; with neither, his speed
    // goes by 1 a tick to 1 px a tick down -- he sinks slowly. Galaxy flew the never-used "normal"
    // setting (16, 1; -10, +12) and hovered still (BD-0070).
    public const float kHelicopterMaxSpeed = kMoveSpeed * 1.5f; // real 12px/tick (EasyMove)
    public const float kHelicopterAccel = kVehicleAccel * 0.5f; // real accel 0.5/tick
    public const float kHelicopterDecel = kVehicleAccel * 2.0f; // real decel 2.0/tick
    public const float kHelicopterSink = 1.0f * 20.0f / 64.0f;  // real 1 px/tick down, idle
    public const float kHelicopterSinkAccel = kVehicleAccel;    // real 1.0/tick toward it

    // Vertical flight (Helicopter/Overcraft only -- Jeep/Tank/Skateboard
    // use the existing ground gravity path unchanged for FALLING,
    // matching the real source's own "uses the shared ground gravity/Air
    // path" note for Skateboard, and this session's decision not to
    // model Jeep/Tank's own real airborne-heavy-fall nuance -- this is
    // about gravity/falling only, NOT about whether Jump itself
    // triggers; see kSkateboardJumpSpeed's own comment above for that
    // separate, real per-mode jump-trigger gate). Real ascend/descend
    // targets (Helicopter -10/+12 px/tick, Overcraft -5/+12) are scaled
    // by the same technique as the horizontal speeds above, anchored to
    // each vehicle's own already-scaled horizontal max speed.
    // The jeep and the tank fall heavier than he does (Decor.cpp:4193-4206, 4356-4369): 5 px a
    // tick more each tick, to 50 (his own fall: 4, to about 40). On the ground the jeep feels for
    // it under each end (its 16 px strips, 12-28 px from its middle, 4180-4192): with the ground
    // under one end only it rolls toward the other at 1 px a tick more each tick, to 20, whatever
    // the stick says, tipping toward it 5 degrees a tick, to 45 (4224-4239, 4280-4291) -- it rolls
    // off an edge nose first (BD-0071).
    public const float kHeavyVehicleGravity = 5.0f * 20.0f * 20.0f / 64.0f; // blocks a second, a second
    public const float kHeavyVehicleFallLimit = 50.0f * 20.0f / 64.0f;      // blocks a second
    public const float kJeepStripNear = 12.0f / 64.0f;
    public const float kJeepStripFar = 28.0f / 64.0f;
    public const float kJeepTiltMax = 3.14159265f / 4.0f;            // 45 degrees
    public const float kJeepTiltRate = 5.0f * 20.0f * 3.14159265f / 180.0f; // 5 degrees a tick
    public const float kHelicopterAscendSpeed = 7.0f * 20.0f / 64.0f;   // real -7 px/tick (EasyMove)
    public const float kHelicopterDescendSpeed = 8.0f * 20.0f / 64.0f;  // real +8 px/tick (EasyMove)
    public const float kOvercraftAscendSpeed = kOvercraftMaxSpeed * (5.0f / 12.0f);
    public const float kOvercraftDescendSpeed = kOvercraftMaxSpeed * (12.0f / 12.0f);
    public const float kVehicleVerticalAccel = kVehicleAccel * 0.5f; // real accel 0.5/tick (both flying modes)
    // The overcraft's hover (Decor.cpp:3936-3967): it climbs only with ground within
    // OVERHEIGHT (Decor.hpp's 80 px) under it, at 1 px/tick each tick; Down sinks it at
    // 5 px/tick each tick; otherwise it sinks at kVehicleVerticalAccel (1 px/tick every 2).
    public const float kOverHeight = 80.0f / 64.0f;
    public const float kOvercraftClimbAccel = kVehicleVerticalAccel * 2.0f;
    public const float kOvercraftDiveAccel = kVehicleVerticalAccel * 10.0f;

    // Jump vs Air preserves the real GalaxyEggbert::Def::BlupiAction IDs 4/5 distinction.
    // The 2D reference distinguishes them with a discrete, frame-counted
    // trigger window; this class instead
    // uses velocity sign (m_velocityY > 0 = ascending = Jump, <= 0 =
    // falling/apex = Air), a natural adaptation to this class's
    // continuous-velocity physics rather than a frame-counted one,
    // while keeping the same real two-state distinction (2026-07-11,
    // plan.md E3D-MIG-064 -- expanding the animation indicator beyond
    // its original Stop/March/Jump/Down/Up debug-stopgap set, per
    // mobile-eggbert-reference/08-animations.md §2's confirmed Air
    // frame data).
    // StopEcrase/MarchEcrase/Balloon/Teleporting (real GalaxyEggbert::Def::BlupiAction IDs
    // 72/73/66/74) added 2026-07-11 with explicit user approval to
    // transcribe their real `table_blupi` icon-frame data (plan.md
    // E3D-MIG-064) -- unlike Jump/Air above, no pre-approved in-repo
    // source existed for these, so their frame arrays (see
    // BlupiController.cpp) are a fresh, narrowly-scoped transcription
    // of exactly these 4 records from mobile-eggbert's
    // Tables::table_blupi, not a wholesale table copy. Real
    // `GalaxyEggbert::Def::BlupiAction` only defines ONE animation per status regardless of
    // grounded/airborne (no "AirEcrase"/"AirBalloon" variant exists),
    // so this class's own m_ecrase/m_balloon/m_teleporting flags take
    // precedence over the Jump/Air/Down/Up/March/Stop cascade below
    // rather than combining with it (see UpdateAnim()). StopEcrase vs
    // MarchEcrase is chosen by the same `moving` bool that already
    // splits Stop/March, mirroring the real table's own idle/moving
    // split for the squashed state (Balloon/Teleporting have no such
    // split in the real data -- one state covers both).
    public enum AnimState : byte
    {
        Stop, March, Jump, Air, Down, Up,
        StopEcrase, MarchEcrase, Balloon, Teleporting,
        // Real "Bye" farewell freeze (see kByeDuration above and
        // TriggerBye() below) -- same "single static pose regardless
        // of grounded/airborne" shape as Teleporting/Balloon/Ecrase,
        // no dedicated frame table (falls through to the Stop pose in
        // GetAnimIcon()).
        Bye,
        // Real hazard-death lock + life-loss Voyage window (see
        // TriggerDeathLock()/IsDeathHidden() below) -- one real GalaxyEggbert::Def::BlupiAction
        // status covering both freeze sub-states (locked hurt pose,
        // then invisible while the life-loss Voyage flies), same
        // "single animation regardless of grounded/airborne" shape as
        // Teleporting/Balloon/Ecrase. The real per-cause hurt-sprite
        // frame table (`Tables::table_blupi`, Clear1/Clear2/Clear3/
        // Clear4/Glu/Drown) IS transcribed (added 2026-07-16, see
        // GetAnimIcon()'s own per-`m_deathCause` switch below).
        DeathLocked,
        // Real Sucette/Drink/Charge 2-stage pickup delay (see
        // TriggerPickupFreeze() below) -- same real per-kind frame
        // table shape as DeathLocked (added 2026-07-16, see
        // GetAnimIcon()'s own per-`m_pickupFreezeKind` switch below).
        PickupBusy,
        // Vehicle-mode Stop/March pairs (plan.md BLUPI-037/038/047/058/
        // 069/084/088/091/094, found 2026-07-18 while auditing the HUD
        // animation icon's real scope): each real GalaxyEggbert::Def::BlupiAction has its
        // own distinct Stop/March icon sequence (`table_blupi`, IDs
        // 15/16 Helico, 25/26 Jeep, 50/51 Tank, 37/38 Skate, 67/68
        // Over) -- selected below purely by `m_vehicleMode` + the same
        // `moving` bool that already splits the base Stop/March. Real
        // Turn variants (TurnHelico/Jeep/Tank/Skate/Over) are NOT
        // modeled -- precise real turn-trigger detection (direction-
        // change edge, distinct from just "moving") needs its own
        // research pass, same open gap as the base humanoid `Turn`
        // action (`BLUPI-025`), never implemented either.
        StopHelico, MarchHelico,
        StopJeep, MarchJeep,
        StopTank, MarchTank,
        StopSkate, MarchSkate,
        // JumpSkate/AirSkate (`table_blupi` IDs 40/41, wired 2026-07-19):
        // Skateboard is the only vehicle mode with its own real airborne
        // icon pair, selected by `m_velocityY` sign in `vehicleAnimState()`
        // exactly like the base Jump/Air split below.
        JumpSkate, AirSkate,
        // SlowdownSkate (`table_blupi` ID 85, 2026-10-26, Decor.cpp:2254-2257): gliding on
        // with no direction held while still faster than 5 px a tick (of the board's 15).
        SlowdownSkate,
        StopOver, MarchOver,
        // Swim/Surf Stop/March pairs (plan.md BLUPI-040/041/043/044,
        // found 2026-07-18) -- same shape as the vehicle pairs above,
        // selected by `m_nage`/`m_surf`. TurnNage/TurnSurf NOT modeled,
        // same reason as the vehicle Turn variants above. `Drown`
        // (real GalaxyEggbert::Def::BlupiAction 24) is a distinct death-cause animation,
        // already covered by `DeathCause::Drown`'s own real frame
        // table under `DeathLocked` above, not a separate AnimState.
        StopNage, MarchNage,
        StopSurf, MarchSurf,
        // Hanging from a bar (the original's StopSuspend 31 and MarchSuspend 32, chosen by
        // m_blupiSuspend in BlupiSearchIcon): still, and moving along it.
        StopSuspend, MarchSuspend,
        // Winding up to jump off the bar (JumpSuspend 34: the original's Jump while hanging).
        JumpSuspend,
        // Shaking his head: the action button with nothing to do (Non 84, Decor.cpp:6366-6372).
        Non,
        // Hide (plan.md BLUPI-051, found 2026-07-18): real single
        // static pose (`table_blupi` ID 35, 9-frame idle-fidget cycle,
        // same shape as Stop's own long idle table) while
        // `GalaxyEggbert::Def::SecretPower::Hide` is active.
        Hide,
        // Push (plan.md BLUPI-036, found 2026-07-18): real single
        // looping cycle (`table_blupi` ID 14, no idle/moving split in
        // real source) while `Step()`'s own `pushingCrate` parameter is
        // true (the caller's per-frame `InteractionSystem::
        // CrateBeingPushedThisFrame()` result).
        Push,
        // Real one-shot action animations (plan.md BLUPI-073/076, found
        // 2026-07-18): Switch (`table_blupi` ID 82, 0.5s), TakeDynamite/
        // PutDynamite (IDs 86/87, 0.9s/1.3s) -- see TriggerOneShotAnim()
        // below for the shared freeze/timer mechanism (same "freeze
        // everything, count a timer down, auto-resume" shape as
        // TriggerBye()/TriggerPickupFreeze()).
        Switch, TakeDynamite, PutDynamite,
        // FireTank (`table_blupi` ID 53, 6 frames = 0.3s, wired
        // 2026-07-19): real Tank-firing recoil pose. Fired from the
        // caller alongside `InteractionSystem::EventKind::TankFired`
        // (this class has no access to that system's bullet-fire
        // logic), same "this class has no X access" shape as Push's
        // own `CrateBeingPushedThisFrame()` signal above. Independent
        // of the real 0.5s fire cooldown, which gates re-firing, not
        // the cosmetic recoil pose.
        FireTank,
        // HelicoGlu (`table_blupi` ID 58, 2026-10-26): the helicopter drops a glue ball
        // (Decor.cpp:3058-3080, 3694-3708). Fired from the caller with
        // `InteractionSystem::EventKind::GlueDropStarted`, like FireTank.
        HelicoGlu,
        // TakeSkate/DeposeSkate (`table_blupi` IDs 42/43, 20 frames each
        // = 1.0s, wired 2026-07-19): real mount/dismount pose, the only
        // vehicle with a dedicated one (checked the reference doc for
        // Helicopter/Jeep/Tank/Overcraft equivalents -- none exist).
        // Same TriggerOneShotAnim() freeze/timer shape as Switch/
        // TakeDynamite/PutDynamite above; caller fires these from the
        // real Skateboard mount/dismount hook points in
        // GalaxyEggbertGame.cpp.
        TakeSkate, DeposeSkate,
        // Real Mockery/Mockeryi/Mockeryp (plan.md BLUPI-067, found
        // 2026-07-18, user question: "does Blupi stick his tongue out
        // at a nearby enemy?") -- verified directly against
        // `Decor.cpp:9518-9601`'s `MockeryDetect()`: proximity-only (a
        // bounding-box overlap check, NOT contact/collision) against a
        // real, specific list of enemy ObjectTypes, gated on Blupi
        // being idle within a second and off a real 15s cooldown after
        // the last taunt's sound (BD-0044). Mockery(63)/Mockeryi(64) are chosen by whether the
        // qualifying enemy is ahead of or behind Blupi's own facing
        // direction; Mockeryp(83) always fires instead for
        // ObjectType54 (the large creature) regardless of side. NOT a
        // freeze -- real source never sets `m_blupiFocus=false` for
        // these (unlike Bye/Teleport/pickup-freeze), so movement input
        // immediately interrupts it, same as `TriggerMockery()` below.
        // Earlier `plan.md` notes on this session had the direction
        // backwards ("enemy mocks Blupi") -- corrected 2026-07-18.
        Mockery, Mockeryi, Mockeryp,
        // Holding a crate to pull it (table_blupi 28/29, Decor.cpp's StopPop/Pop): crouched,
        // facing the crate; Pop walks backward pulling it.
        StopPop, Pop,
        // The cheer at the exit (table_blupi 13, ACTION_WIN): both arms up, facing the viewer,
        // for kWinDuration before the next world loads.
        Win,
        // Turning round on the spot (table_blupi 3, ACTION_TURN), while the caller turns him
        // (SetTurning()).
        Turn,
        // Standing at a ledge with his front foot over the void: he teeters (table_blupi 8,
        // ACTION_VERTIGO, 16 ticks), then steps back from it (9, ACTION_RECEDE, 3 ticks); with
        // the void behind him he steps forward off it (10, ACTION_ADVANCE, 5 ticks).
        Vertigo, Recede, Advance,
        // His reactions, standing (Decor.cpp, 2026-10-26), cut short as soon as he moves (the
        // original keeps his focus): JumpAie (36) rubs the head he bumped on a ceiling in a
        // fast jump; the "phews" after effort or a close call: Ouf1a (44) after a swim, Ouf1b
        // (45) after a long push, Ouf3 (47) after a long pull, Ouf4 (48) after an enemy
        // passed close by (ArmOuf()). kJumpAieSpeed's comment has when each plays. Ouf3 is
        // also his shrug when a decoy cannot be put down (TriggerReaction()), and Ouf2 (46)
        // putting one down, held (TriggerOneShotAnim(), Decor.cpp:4833-4848).
        JumpAie, Ouf1a, Ouf1b, Ouf3, Ouf4, Ouf2, Ouf5,
        // The original's short poses between moves (Decor.cpp:2989-2998, 3194-3203,
        // 3616-3626), played in the reactions' slot: StopMarch (60, 3 ticks) as he stops after
        // walking at least 10 ticks, StopJump (61, 5 ticks) as he lands.
        StopMarch, StopJump
        }

    // Real `GalaxyEggbert::Def::SecretPower` (plan.md E3D-MIG-170): the underlying game enum
    // itself only has 5 values (None/Shield/Power/Cloud/Hide,
    // `Def/SecretPower.hpp`) -- NOT 8. The reference doc's own "Sp0-Sp7"
    // label for tile icons 158-165 is a speculative name-based guess
    // ("likely GalaxyEggbert::Def::SecretPower value 0-7") that this session's direct
    // `Decor.cpp` research disproves: `Decor::IsWorld()` (~7079-7095)
    // shows icons 158-165/166-173 are hub-screen world-select markers
    // (locked/unlocked pairs, `06-doors.md`'s own `AdaptDoors` section),
    // wholly unrelated to Blupi's own secret-power buffs. The real
    // buffs are granted by 4 `MoveObject` pickups instead (ObjectType25
    // Shield, 26 Sucette->Power, 30 Drink->Hide, 31 Charge->Cloud),
    // confirmed directly in `Decor.cpp` ~6014-6087/~3048-3235. The
    // controller uses that shared definition directly.

    // Vehicle mounts (plan.md E3D-MIG-171). Real confirmed pickup->
    // vehicle mapping (mobile-eggbert-reference/13-object-pickups.md):
    // ObjectType13->Helicopter, 19->Jeep, 28->Tank, 24->Skateboard,
    // 46->Overcraft (NOT "Balloon" despite Def/ObjectType.hpp's own
    // misleading doc comment -- 10-blupi-mechanics.md's own research
    // found this is a confirmed real discrepancy: touching 46 sets
    // `m_blupiOver`, the Overcraft flag, not a separate Balloon ride).
    // The real standalone "Balloon" vehicle movement model exists in
    // Decor.cpp but this session found no confirmed pickup that grants
    // it, so it isn't included here.
    public enum VehicleMode : byte { None, Helicopter, Jeep, Tank, Skateboard, Overcraft }

    // Sets facing directly — useful for tests/tools that need to face a
    // specific direction without stepping turnInput to get there (see
    // tools/VerifyBlupiMovement.cpp). Not used by normal gameplay input.
    public void SetYaw(float yaw) { m_yaw = yaw; }

    public float GetX() { return m_x; }
    public float GetY() { return m_y; }
    public float GetZ() { return m_z; }
    public float GetVelocityY() { return m_velocityY; }
    // Movement accumulators for the replay verifier; no state is restored from this signature.
    public float[] GetMovementSignature()
    {
        return [m_velocityY, m_vehicleSpeed, m_balloonHorizontalSpeed, m_waterVitesse,
            m_ecraseVitesse, m_marchTicks, m_waterStrokeTicks];
    }
    public bool IsOnGround() { return m_onGround; }

    public bool IsEcrased() { return m_ecrase; }

    public bool IsBallooned() { return m_balloon; }

    // real gate: not already Shield/Cloud
    // A network game's PK_STOPCLOUD (blupi_recon decmove.cpp:195-199): his cloud touched another
    // player and is gone (m_blupiCloud = FALSE, its gauge hidden).
    public void StopCloud()
    {
        if (m_secretPower != SecretPower.Cloud) return;
        m_secretPower = SecretPower.None;
        m_secretPowerTimer = 0.0f;
    }

    public SecretPower GetSecretPower() { return m_secretPower; }
    public bool IsShielded() { return m_secretPower == SecretPower.Shield; }
    public bool IsHidden() { return m_secretPower == SecretPower.Hide; }
    // Real hazard-immunity gate (`!m_blupiShield && !m_blupiHide`,
    // confirmed identical across essentially every hazard/enemy death
    // check in Decor.cpp -- lava/spikes/saw/blitz/crusher/dynamite/fan/
    // the shared kill-list/wasp/large-creature/projectiles all use
    // this exact same two-flag gate, not just Shield alone). Callers
    // should gate every hazard/enemy death check on `!IsInvincible()`.
    // Real Cheat2 "SuperBlupi" (2026-07-13, plan.md `CHEAT-002`) is a
    // SEPARATE persistent invincibility flag (`m_bSuperBlupi`, toggled
    // by the cheat, independent of and stacking with Shield/Hide) --
    // confirmed via research to be checked alongside
    // `!m_blupiShield && !m_blupiHide` at every one of ~30 real hazard-
    // death call sites, i.e. a third OR'd condition, not a separate
    // gate. Does NOT grant "all abilities" (an earlier draft
    // description of this cheat was wrong) -- pure invincibility only.
    public bool IsInvincible()
    {
        return IsShielded() || IsHidden() || m_cheatSuperBlupi;
    }
    public void SetCheatSuperBlupi(bool enabled) { m_cheatSuperBlupi = enabled; }
    public bool GetCheatSuperBlupi() { return m_cheatSuperBlupi; }
    // The original's one m_blupiTimeShield serves every timed state (the powers, Invert, the
    // balloon, the squash; Decor.cpp:5071-5205, BD-0025): each state that starts sets it to 100,
    // each active one counts it down at its own pace, and all of them end when it reaches 0. So
    // an invert taken under a power restarts the power's time too, and both end together.
    public int GetTimeShield() { return m_timeShield; }
    public int GetSecretPowerLevel()
    {
        return m_secretPower != SecretPower.None ? m_timeShield : 0;
    }
    // True for exactly the one Step() call where the active power's
    // gauge crosses its own real warning threshold (Shield@10/Power@20/
    // Cloud@25/Hide@20) -- the caller plays the real per-power warning
    // channel (43/45/56/63) once, same one-shot shape as JustDrowned().
    public bool JustCrossedSecretPowerWarning() { return m_secretPowerJustWarned; }

    public bool IsInverted() { return m_invert; }
    public int GetInvertLevel() { return m_invert ? m_timeShield : 0; }
    // True for exactly the one Step() call where Invert's gauge reaches
    // 0 naturally (no warning stage, unlike the 4 powers above) -- the
    // caller plays the real expiry channel (67) once.
    public bool JustExpiredInvert() { return m_invertJustExpired; }

    // Suspended/hanging bar-and-rope mode (plan.md TILE-045, see
    // kSuspendMoveSpeed's own comment).
    public bool IsSuspended() { return m_suspended; }

    // The way his model faces while hanging (BarRows.hpp): along the bar's row, the end nearest
    // GetYaw(); in a bar field GetYaw() itself.
    public float GetHangFacingYaw() { return m_hangFacingYaw; }

    public bool IsGhost() { return m_ghost; }
    // Decor.cpp:2737-2741: GhostStep returns before all BlupiStep tile/action checks.
    // Also passed to InteractionSystem for MoveObjectDetect/Electro/Follow/Charge/Perso.
    public bool CanInteractWithWorld() { return !m_ghost; }
    // Decor.cpp:820-838, 1160-1163: ghost takes precedence over the Hide drink's fade.
    public float GetDrawOpacity(int animPhase)
    {
        if (m_ghost) return 0.75f;
        if (IsHidden()) return GetSecretPowerLevel() <= 25 && animPhase % 4 >= 2 ? 1.0f : 0.3f;
        return 1.0f;
    }

    public VehicleMode GetVehicleMode() { return m_vehicleMode; }
    public bool IsInVehicle() { return m_vehicleMode != VehicleMode.None; }
    // The jeep tipping over an edge (radians, + nose down; kHeavyVehicleGravity's comment).
    public float GetVehicleTilt()
    {
        return m_vehicleMode == VehicleMode.Jeep ? m_vehicleTilt : 0.0f;
    }

    // Vehicle motor sound (plan.md SOUND-007/008, BLUPI-084/090/148, found 2026-07-17): real
    // `Decor::AdaptMotorVehicleSound()` crossfades a start/loop/stop sound set per vehicle,
    // selecting the "high" (moving) vs "low" (idle) loop variant via `m_blupiMotorHigh`.
    // Real source gives Helicopter/Jeep/Tank/Overcraft their own motor sound set; Skateboard
    // has none (confirmed: `AdaptMotorVehicleSound()`'s own `if`/`else if` chain checks only
    // those 4 modes). `HasVehicleMotor()` is the "should a loop be playing at all" gate;
    // `IsVehicleMotorHigh()` is the pitch-select flag, translated from the real per-mode
    // `m_blupiMotorHigh` assignments (Jeep: `m_blupiAction != GalaxyEggbert::Def::BlupiAction::Stop`, i.e.
    // nonzero horizontal velocity including coasting after input release, translated here as
    // nonzero `m_vehicleSpeed`; Helicopter/Overcraft: real code uses their own analogous
    // "not idle" checks, translated here as nonzero vertical `m_velocityY`, the flight-mode
    // equivalent of horizontal motion).
    public bool HasVehicleMotor()
    {
        return IsInVehicle() && m_vehicleMode != VehicleMode.Skateboard;
    }
    public bool IsVehicleMotorHigh()
    {
        if (m_vehicleMode == VehicleMode.Helicopter || m_vehicleMode == VehicleMode.Overcraft)
        {
            return MathF.Abs(m_velocityY) > 0.01f;
        }
        return MathF.Abs(m_vehicleSpeed) > 0.01f;
    }

    // Real per-vehicle hazard immunity (found 2026-07-16, `Decor.cpp:5504-5528`): Overcraft/
    // Jeep/Tank protect against Spike/Drip/Saw specifically (`!m_blupiOver && !m_blupiJeep &&
    // !m_blupiTank`, identical across all 3) -- NOT Helicopter or Skateboard, which get no
    // such immunity in real source. Lava/Blitz/Crusher deliberately do NOT check this (real
    // source only gates those on Shield/Hide/SuperBlupi, confirmed directly, no vehicle
    // clause at all) -- do not apply this blanket-style to every hazard.
    public bool HasVehicleHazardImmunity()
    {
        return m_vehicleMode == VehicleMode.Overcraft || m_vehicleMode == VehicleMode.Jeep ||
            m_vehicleMode == VehicleMode.Tank;
    }

    public bool IsTeleporting() { return m_teleporting; }
    public ushort GetTeleportIcon() { return m_teleportIcon; }

    public bool IsBye() { return m_bye; }

    public bool IsOneShotAnimPlaying() { return m_oneShotAnimActive; }

    // The helicopter's kick up as its glue ball leaves (Decor.cpp:3067,
    // m_blupiVitesseY -= 10): added to his vertical speed, blocks a second.
    public void KickUp(float speed) { m_velocityY += speed; }
    public const float kHelicoGluKick = 10.0f * 20.0f / 64.0f;

    public bool IsMockeryCooldownElapsed() { return m_mockeryCooldownTimer <= 0.0f; }
    // True for the Step() (or TriggerMockery() call) that started a taunt: the caller's sound.
    public bool MockeryStarted() { return m_mockeryStarted; }

    // Real death-lock + life-loss Voyage (plan.md death-VFX follow-up, verified directly
    // against `Decor.cpp:6374-6392`'s shared per-cause duration dispatch): every real hazard
    // death locks Blupi in a frozen hurt state for a fixed per-cause duration, THEN goes
    // `Hide` (invisible) and plays a life-loss Voyage (the caller starts this second part,
    // see ConsumeDeathLockResolved() below) before control returns. Two CHAINED freeze
    // sub-states, same "freeze everything, count a timer down, auto-resume" shape as
    // TriggerTeleport()/m_teleporting above:
    //   1. The lock itself (`IsDeathLocked()`), duration from `cause` (see kDeathLockTicks*
    //      constants below -- Clear1=70/Clear2=100/Clear3=70/Clear4=110/Glu=100/Drown=90 real
    //      ticks, `/20` to seconds, the same tick-rate conversion used throughout this
    //      session).
    //   2. Once (1) elapses, automatically transitions into the life-loss-Voyage window
    //      (`IsDeathHidden()`), a fixed real `ScaleTime(40)`=40 ticks=2.0s -- Blupi stays frozen
    //      through this too, playing the original's Hide action (turning on the spot, AnimState::Hide;
    //      2026-11-07: he was invisible here). `ConsumeDeathLockResolved()` fires exactly once,
    //      the frame (1) elapses and (2) begins, telling the caller to apply the real
    //      `m_blupiRestart`-gated respawn NOW, call `InteractionSystem::LoseLife()`, and
    //      start the cosmetic icon-48 life-loss Voyage itself (this class has no dependency on
    //      InteractionSystem/Sound, same one-way layering as the lift-riding
    //      IsRidingLift()/RideDeltaX() pattern below).
    // The already-shipped Clear2Ascend/Clear3Ascend cosmetic ascend-Voyage and Clear4's
    // particle burst (both started by the caller at CONTACT time, independent of this lock)
    // are UNCHANGED by this -- confirmed via direct source read that `m_blupiPhase` (this
    // lock's own timer) and `m_voyagePhase` (the ascend Voyage's timer) are separate counters.
    public enum DeathCause : byte { Clear1, Clear2, Clear3, Clear4, Glu, Drown }

    public bool IsDeathLocked() { return m_deathLocked; }
    public bool IsDeathHidden() { return m_deathLossVoyageActive; }
    // The cause the death-lock animation is showing (GetAnimIcon's DeathLocked variants).
    public DeathCause GetDeathCause() { return m_deathCause; }
    // The icon of the ceiling the last CeilingTapped met (its sound's material).
    public ushort GetCeilingIcon() { return m_ceilingIcon; }

    // Real 2-stage "busy" pickup delay (Sucette/Drink/Charge, plan.md `173`, verified directly
    // against `Decor.cpp:6025-6087`/`3048-3235`): contact plays an immediate "grab" sound and
    // freezes Blupi (`m_blupiFocus=false`, the SAME mechanism as `TriggerTeleport()`/the death
    // lock -- a third application of that template) for a real fixed duration (Sucette=32
    // ticks=1.6s, Drink=36=1.8s, Charge=64=3.2s), THEN plays a second "complete" sound. Sucette/
    // Drink's real buff (Power/Hide) is granted ONLY at completion -- the ONLY reward that's
    // actually deferred; Charge's Cloud buff grants immediately at contact in real source too
    // (confirmed -- only its freeze/completion-sound was missing), so the caller does not call
    // any "grant" method for Charge at resolution, only plays the sound + respawns the item.
    // Completion also RE-SPAWNS the same pickup at its original position (real `ObjectStart`,
    // speed=0, static) -- the caller does this via InteractionSystem, this class has no world
    // access, same one-way layering as every other Trigger*() here.
    public enum PickupFreezeKind : byte { Sucette, Drink, Charge }

    public bool IsPickupFrozen() { return m_pickupFrozen; }
    // The pickup the freeze animation is showing (GetAnimIcon's PickupBusy variants).
    public PickupFreezeKind GetPickupFreezeKind() { return m_pickupFreezeKind; }

    // Water Surf (standing/floating at the surface, dry above) / Nage
    // (fully submerged) status (plan.md E3D-MIG-148) -- unlike every
    // other status above, these are NOT set via a Trigger*() call:
    // Step()'s own `inSurfWater`/`inDeepWater` parameters set them
    // directly every frame (the caller recomputes both from
    // GetBlockTypeAt()/GetBlockTypeAbove() + BlockTypes::isWater() each
    // frame, the same "caller determines the terrain fact, this class
    // just tracks status" split already used for tempPassable). The
    // caller detects Surf/Nage/dry TRANSITIONS (for the real splash/
    // resurface sounds -- channels 22/25) via a before/after comparison
    // of these getters around the Step() call, the same idiom already
    // used for the balloon/crusher/teleport recovery sounds.
    public bool IsSurf() { return m_surf; }
    public bool IsNage() { return m_nage; }
    // The jump out of the water (kSurfFloatHeight's comment): true for the one Step() that
    // starts it, where the original splashes (MoveObjectTiplouf, channel 64) and plays
    // channel 22 (Decor.cpp:5336-5357; BD-0041). While it rises, leaving the water is no
    // second exit: the original has already ended Surf/Nage at the jump.
    public bool JumpedOutOfWater() { return m_jumpedOutOfWater; }
    public bool IsWaterExitJump() { return m_waterExitJump; }

    // Real submersion breath gauge, 0-100 (plan.md E3D-MIG-148,
    // `m_blupiLevel`) -- only ticks down while Nage, resets to full
    // whenever Nage ends. See JustDrowned() for the death signal.
    public int GetWaterGaugeLevel() { return m_waterGaugeLevel; }

    // True for exactly the one Step() call where the gauge crosses from
    // above zero to zero while still Nage -- the caller checks this
    // once per frame (same shape as every terrain-hazard death check
    // already in GalaxyEggbertGame::Update()) and applies the real
    // drowning death consequence (channel 26, distinct from every other
    // death cause's sound) via the shared triggerDeath() lambda, which
    // respawns Blupi (moving him out of the water) before the next
    // Step() call recomputes Nage.
    public bool JustDrowned() { return m_justDrowned; }

    public float GetValidX() { return m_validX; }
    public float GetValidY() { return m_validY; }
    public float GetValidZ() { return m_validZ; }

    // Facing angle in radians, 0 = looking toward -Z. Updated every Step()
    // by turnInput (see below) — unlike a strafe-style controller, yaw is
    // driven directly by turning, not derived from movement direction.
    public float GetYaw() { return m_yaw; }

    // Current coarse animation state and the icon index to display for
    // it right now (10 columns, 60x60 px tiles — the blupi.png atlas
    // convention documented by the animation reference).
    // Almost always a blupi.png index -- AnimIconUsesElementSheet()
    // below is what tells a caller when it's an element.png index
    // instead, since the same numeric icon range means something
    // different on each sheet.
    public AnimState GetAnimState() { return m_animState; }
    // +1 while he looks up, -1 while he looks down (crouches), 0 otherwise: once Up/Down has
    // lasted its Config::ScaleTime(4), the moment the original scrolls its view 150 px that way
    // (m_scrollAdd.Y = -150/+150, Decor.cpp:3278-3287; back to 0 when he stops, :3634).
    public int GetLookVertical()
    {
        if (m_animStateTimer < kDownUpSoundDelay) return 0;
        return m_animState == AnimState.Up ? 1 : m_animState == AnimState.Down ? -1 : 0;
    }

    public bool IsAnimIconInvisible() { return GetRawAnimIcon() < 0; }

    // Real one-shot sound cues SOUND-017/030/031 (added 2026-07-20) --
    // see UpdateAnim()'s own comment for the exact real trigger
    // conditions. Each fires for exactly one Step() call, carried in
    // EventsThisFrame() below -- INFRA-007 (plan.md §7): replaces what
    // used to be 3 parallel *ThisFrame() booleans with one typed
    // per-frame event queue, cleared and refilled every Step() call the
    // same way those booleans were reset/set. The caller
    // (GalaxyEggbertGame.cpp) iterates it and plays the matching
    // real channel per Kind.
    public enum EventKind : byte
    {
        DownEntrySoundFired,
        UpEntrySoundFired,
        DownReleaseSoundFired,
        VertigoStarted, // the original's channel 6 as he starts to teeter
            HeadBumped,     // channel 40: a fast jump met a ceiling (JumpAie follows on landing)
            CeilingTapped,  // channel 4 by GetCeilingIcon() (SoundEnviron): a slower rise met a ceiling
            ReactionStarted, // a reaction began: GetAnimState() says which (its sound)
            TurnStarted,     // channel 5: he turns about (Decor.cpp:3364-3371, 3422-3429)
            IdleFidget,      // channel 37: Stop's idle cycle at its taps (Decor.cpp:2371-2378)
            BarGrabbed,      // channel 34: he catches a hanging bar (Decor.cpp:5452)
            BarJumpedOff,    // channel 35: he jumps off it (Decor.cpp:4789)
            BarIdleFidget,   // channel 36: hanging still, at StopSuspend's ticks (Decor.cpp:2379-2382)
            CrateGripped,    // channel 39: he grips a crate (StopPop) or starts pulling it (Pop), Decor.cpp:3291-3323
        }
    public struct Event
    {
        public EventKind Kind = new();

        public Event() { }

        public Event(EventKind kind = default)
        {
            Kind = kind;
        }
    }
    public List<Event> EventsThisFrame() { return m_eventsThisFrame; }

    // The crates (ObjectType12), each its centre in raw grid coordinates (its cell's x, y, z
    // at rest, between two cells while pushed): solid cubes for Blupi like blocks for the
    // next Step()s -- he can't walk through a crate and stands on one, as the original's
    // DecorDetect() counts crates. The caller sets them every frame before Step().
    public void SetTerrainAnimationPhase(int phase) { m_terrainAnimationPhase = phase; }

    public void SetCrateCells(List<Float3> cells) { m_crateCells = cells; }
    // Boxes solid like blocks (raw grid, SolidBox.hpp): the BigDecor fitted to their models
    // (Q-014). The caller sets them when the world changes.
    public void SetSolidBoxes(List<SolidBox> boxes) { m_solidBoxes = boxes; }

    // A crate he pushes or holds carries him (InteractionSystem::UpdateCratePush()): his own
    // walk does not move him, FollowCrate() does.
    public void SetCrateDriven(bool driven) { m_crateDriven = driven; }

    public const float kHelicoCrashBandTop = 56.0f / 64.0f;
    // His ground speed in a vehicle (cells a second along his facing).
    public float GetVehicleSpeed() { return m_vehicleSpeed; }

    // Whether the caller is turning him round on foot this frame (Down's turn-around): shows
    // AnimState::Turn while he stands.
    public void SetTurning(bool turning) { m_turning = turning; }

    // Whether he stands on a platform lift this frame (the caller's InteractionSystem knows):
    // the wind does not push him there (Decor.cpp:2773, m_blupiTransport).
    public void SetRidingLift(bool riding) { m_ridingLift = riding; }
    // The lift he rides, its middle (cells, as his position) and whether it is a conveyor: on
    // a plain lift his vertigo measures the lift's edges, not the ground's
    // (Decor::AscenseurVertigo, Decor.cpp:9238-9269, 4889-4893; BD-0047): he teeters once his
    // middle is more than 26 px off the lift's middle toward the side he faces, steps forward
    // from the side behind him. A conveyor (47/48) carries him off its end (not modelled
    // further: the original inverts the vertigo there and lets go of him for 10 ticks).
    // A lift within the overcraft's reach under him (InteractionSystem::LiftWithinOverHeight):
    // it may climb over it as over the ground (BD-0052).
    public void SetLiftBelow(bool below) { m_liftBelow = below; }
    // The tops of the lifts level with his feet near him (InteractionSystem::LiftTopsNear), each
    // its cube's middle: ground for the jeep's ends as the terrain is (its strips feel for any
    // ground, Decor.cpp:4180-4192). Without them a jeep driving off a lift onto the block beside
    // it found its back end over nothing, tipped and rolled back onto the lift (the owner,
    // 2026-11-09).
    public const int kMaxLiftTops = 4;
    public void SetLiftTops(ReadOnlySpan<Float2> tops, int count)
    {
        tops.CopyTo(m_liftTops);
        m_liftTopCount = count < 0 ? 0 : (count > kMaxLiftTops ? kMaxLiftTops : count);
    }
    public void SetLiftUnder(float x, float z, bool conveyor)
    {
        m_liftUnderX = x;
        m_liftUnderZ = z;
        m_liftUnderConveyor = conveyor;
    }
    public bool IsInWind() { return m_inWind; }

    // The wind's push (Decor.cpp:2771-2798): 9 px a tick along X (his walk is 8, so he
    // loses ground walking against it), 20 px a tick up or down: half his fastest fall
    // (kFallLimit), so an updraught slows a falling Blupi to half that speed and lifts one
    // standing in it only until gravity takes over (he bobs about a block over the floor);
    // it holds no one in the air (BD-0029).
    public const float kWindSideSpeed = 9.0f * 20.0f / 64.0f;
    public const float kWindVerticalSpeed = 20.0f * 20.0f / 64.0f;

    // Holding a crate (Step()'s holdingCrate: crouching, a crate right in front) Blupi cannot
    // turn or step; pulling it, he backs away with it at the crate's speed (CratePush.hpp).

    // The Win cheer's length: the original moves on at m_blupiPhase == 40 (Decor.cpp:6411).
    public const float kWinDuration = 40.0f / 20.0f;

    // The reactions (AnimState JumpAie, Ouf*; Decor.cpp:2950-2957, 2999-3005, 3083-3102,
    // 6251-6323). JumpAie: a ceiling met while still rising faster than 14 of the jump's 16
    // px a tick (not on the skateboard) plays on landing, for 30 ticks. An Ouf is armed by
    // its cause (in the water: Ouf1a; starting a push: Ouf1b; pulling: Ouf3; an enemy
    // passing close: Ouf4, ArmOuf(); dropping off a bar or the bar ending under him: Ouf5,
    // Decor.cpp:4758-4767), counts the time since, is disarmed by walking on (not in the
    // water), and plays when he next stands idle if that time fits its window: Ouf1a and Ouf1b
    // after more than 50 ticks, Ouf3 after more than 60, Ouf4 within 10, Ouf5 between 10 and
    // 50 (Decor.cpp:6277-6284).
    public const float kJumpAieSpeed = kJumpSpeed * (14.0f / 16.0f);
    public const float kJumpAieDuration = 30.0f / 20.0f;
    public const float kOuf1Duration = 29.0f / 20.0f;
    public const float kOuf3Duration = 34.0f / 20.0f;
    public const float kNonDuration = 18.0f / 20.0f; // ScaleTime(18), Decor.cpp:3188
    public const float kOuf4Duration = 40.0f / 20.0f;
    public const float kOuf2Duration = 32.0f / 20.0f;
    public const float kStopMarchDuration = 3.0f / 20.0f;
    public const float kStopJumpDuration = 5.0f / 20.0f;
    public const float kStopMarchAfter = 10.0f / 20.0f; // walking at least this long
    public const float kOuf1After = 50.0f / 20.0f;
    public const float kOuf3After = 60.0f / 20.0f;
    public const float kOuf4Within = 10.0f / 20.0f;
    public const float kOuf5After = 10.0f / 20.0f;
    public const float kOuf5Within = 50.0f / 20.0f;
    public const float kOuf5Duration = 44.0f / 20.0f;

    // Arms an Ouf from a cause this class cannot see (Ouf4: InteractionSystem's near miss).
    public void ArmOuf(AnimState ouf)
    {
        m_oufArmed = ouf;
        m_oufTime = 0.0f;
    }
    public bool IsReactionPlaying() { return m_reactionTimer > 0.0f; }
    // Starts a reaction now (cut short by moving, like the others): the caller's causes, as
    // the shrug (Ouf3) when a decoy cannot be put down.
    public void TriggerReaction(AnimState reaction, float duration)
    {
        m_reaction = reaction;
        m_reactionTimer = duration;
        m_reactionStarted = true;
    }

    private List<Float3> m_crateCells = new();
    private List<SolidBox> m_solidBoxes = new();
    private bool m_crateDriven = false;
    private bool m_turning = false;
    private float m_vertigoTimer = 0.0f;   // teetering at a ledge (AnimState::Vertigo)
    private float m_recedeTimer = 0.0f;    // stepping back from it (AnimState::Recede)
    private float m_advanceTimer = 0.0f;   // stepping forward from a ledge behind him (AnimState::Advance)
    private float m_rollTimer = 0.0f;      // a jeep, tank or skateboard rolling on from a ledge (Advance)
    private bool m_vertigoStarted = false; // VertigoStarted is due this frame
    private AnimState m_reaction = AnimState.Stop; // the reaction playing (kJumpAieSpeed's comment)
    private float m_reactionTimer = 0.0f;
    private AnimState m_oufArmed = AnimState.Stop; // Stop: none armed
    private float m_oufTime = 0.0f;
    private bool m_jumpAieArmed = false;  // bumped his head, JumpAie on landing
    private bool m_headBumped = false;    // HeadBumped is due this frame
    private bool m_ceilingTapped = false; // CeilingTapped is due this frame
    private ushort m_ceilingIcon = 0; // the ceiling's icon at the last CeilingTapped
    private bool m_reactionStarted = false; // ReactionStarted is due this frame
    private bool m_wasPushingCrate = false;
    private float m_marchSeconds = 0.0f; // walking on foot without a break (StopMarch)
    private float m_moveInput = 0.0f;    // this Step()'s movement input (SlowdownSkate)
    private int m_terrainAnimationPhase = 0;
    private bool m_ridingLift = false;   // SetRidingLift()
    private float m_liftUnderX = 0.0f;   // SetLiftUnder()
    private float m_liftUnderZ = 0.0f;
    private bool m_liftUnderConveyor = false;
    private bool m_liftBelow = false;    // SetLiftBelow()
    private readonly Float2[] m_liftTops = new Float2[kMaxLiftTops];       // SetLiftTops()
    private int m_liftTopCount = 0;
    private bool m_inWind = false;

    // Real Decor::TestPath() equivalent (INFRA-005, plan.md §7): one
    // swept resolver for the FULL merged move (dx,dy,dz), replacing the
    // former separate TryMoveAxis()/GroundHeightAt()/CeilingHeightAt()
    // probes (removed) that used to fragment horizontal step-up,
    // vertical ground/ceiling, and airborne handling into 3 independent,
    // occasionally-contaminating-each-other scans (see NEXT.md §5's old
    // "ceiling-contamination" writeup -- the unified march below has no
    // such interaction to guard against in the first place, since it
    // resolves one real path, not several independent nearest-solid
    // scans). Marches the intended move in small steps (mirrors
    // TestPath's real per-pixel Bresenham march, extended to this
    // engine's 2 horizontal axes since the original never had a second
    // one to resolve against -- a necessary 3D adaptation, not a literal
    // port of cross-axis behavior that doesn't exist in source), testing
    // IsPointSolid() at each step; on the first blocked step, rewinds to
    // the last confirmed-clear position (mirrors real TestPath's
    // out-param rewind) rather than continuing. Runs UNCONDITIONALLY
    // regardless of grounded/airborne state or which mode produced the
    // move -- the real source has no such branch either (confirmed
    // directly against Decor::BlupiStep(), INFRA-005 research 2026-07-21)
    // -- closing this engine's own former airborne-wall-clip gap as a
    // natural side effect of no longer having a fragmented, mode-specific
    // gate to forget to apply, rather than a targeted patch for that one
    // gap specifically. `onGround` is true when the resolved position has
    // solid ground directly beneath it (a real block downward probe, not
    // merely "did this frame's own vertical march get blocked going
    // down" -- needed for the dy==0 resting case a zero-length vertical
    // march wouldn't otherwise detect).
    private struct MoveResult
    {
        public float X = 0.0f, Y = 0.0f, Z = 0.0f;
        public bool OnGround = false;
        public bool BlockedX = false, BlockedY = false, BlockedZ = false;

        public MoveResult() { }

        public MoveResult(float x = 0.0f, float y = 0.0f, float z = 0.0f, bool onGround = false, bool blockedX = false, bool blockedY = false, bool blockedZ = false)
        {
            X = x;
            Y = y;
            Z = z;
            OnGround = onGround;
            BlockedX = blockedX;
            BlockedY = blockedY;
            BlockedZ = blockedZ;
        }
    }

    // Real Decor::GetTypeBarre() classification (see kSuspendMoveSpeed's
    // own comment) -- checks the icon at grid (gx,gy,gz) for a real bar
    // tile (138/202); if found, None/Hanging/LandingAvailable is decided
    // by whether the cell directly below (gy-1) is solid. Simplified to
    // a single grid-snapped cell (this engine's own current position),
    // same "single stance" simplification as HasJumpHeadroom/
    // TryActivateSwitch -- the real sub-pixel bottom-of-hitbox probe and
    // separate DecorDetect landing-rect check aren't modeled.
    private enum BarreCellType : int { None, Hanging, LandingAvailable }

    private float m_x = 0.0f;
    private float m_y = 1.0f;
    private float m_z = 0.0f;
    private float m_velocityY = 0.0f;
    private bool m_onGround = false;

    private float m_yaw = 0.0f;
    private AnimState m_animState = AnimState.Stop;
    private int m_animPhase = 0;
    private float m_animTimer = 0.0f;
    // Real seconds elapsed since entering m_animState (SOUND-017/030/031,
    // added 2026-07-20) -- separate from m_animTimer/m_animPhase above,
    // which run at kAnimFps (8Hz, icon-cycling only); this instead
    // matches the real 20Hz reference-tick convention used for the
    // ch7/ch21 entry-delay sounds below.
    private float m_animStateTimer = 0.0f;
    private const float kDownUpSoundDelay = 4.0f / 20.0f; // real Config::ScaleTime(4)
    private List<Event> m_eventsThisFrame = new();

    // The shared m_blupiTimeShield (GetTimeShield()).
    private int m_timeShield = 0;

    private bool m_ecrase = false;
    private float m_ecraseTimer = 0.0f; // its count-down's accumulator (one level every 2 ticks)

    private bool m_balloon = false;
    private float m_balloonTimer = 0.0f; // its count-down's accumulator (one level every 2 ticks)
    // Real "vitesse" momentum ramp for the Balloon status's own
    // horizontal drift (kBalloonHorizontalSpeed's own comment) -- same
    // shape as m_vehicleSpeed below, kept separate since the two are
    // mutually exclusive (TriggerBalloon() force-exits any vehicle) and
    // have their own distinct real accel/decel rates.
    private float m_balloonHorizontalSpeed = 0.0f;
    // In the water: the original's m_blupiVitesseX (px a tick, signed) and the stroke's tick
    // count (its m_blupiPhase while swimming), kWaterAlongMax's comment.
    private float m_waterVitesse = 0.0f;
    // Ticks of the walk since he set off (the original's m_blupiPhase in March): its ease-in.
    private float m_marchTicks = 0.0f;
    // Squashed: his own speed along (px a tick, signed; the original's m_blupiVitesseX), BD-0069.
    private float m_ecraseVitesse = 0.0f;
    // The jeep tipped over an edge (radians, + nose down; the original's m_blupiRealRotation).
    private float m_vehicleTilt = 0.0f;
    private float m_riseClipSeconds = 0.0f; // time rising in the air: Jump plays 3 ticks, then Air (OR-0083)
    private float m_waterStrokeTicks = 0.0f;

    private SecretPower m_secretPower = SecretPower.None;
    private float m_secretPowerTimer = 0.0f;
    private bool m_secretPowerJustWarned = false;

    private bool m_invert = false;
    private float m_invertTimer = 0.0f;
    private bool m_invertJustExpired = false;

    private bool m_suspended = false;
    private float m_suspendGraceTimer = 0.0f; // real m_blupiNoBarre, prevents an immediate re-grab
    private float m_suspendDropHoldTimer = 0.0f; // real "holding Down >5 ticks drops him" accumulator
    private float m_hangFacingYaw = 0.0f;        // GetHangFacingYaw()
    // The grab / jump-off of this step, for their sounds.
    private bool m_barGrabbed = false;
    private bool m_barJumpedOff = false;
    private float m_barJumpTicks = -1.0f; // ticks Jump has been held on the bar; -1 not winding up

    private bool m_ghost = false;

    private bool m_cheatSuperBlupi = false;

    private VehicleMode m_vehicleMode = VehicleMode.None;
    private float m_vehicleSpeed = 0.0f; // current ramped horizontal speed (real "vitesse"), signed by moveInput's own sign

    private bool m_teleporting = false;
    private float m_teleportTimer = 0.0f;
    private ushort m_teleportIcon = 0;

    private bool m_bye = false;
    private float m_byeTimer = 0.0f;

    private bool m_oneShotAnimActive = false;
    private float m_oneShotAnimTimer = 0.0f;
    private AnimState m_oneShotAnimState = AnimState.Stop;

    private bool m_mockeryActive = false;
    private float m_mockeryTimer = 0.0f;
    private AnimState m_mockeryVariant = AnimState.Stop;
    private float m_mockeryCooldownTimer = 0.0f;
    private float m_mockeryElapsed = 0.0f;
    private bool m_mockeryStarted = false; // MockeryStarted()

    // Real ScaleTime(40)=40 ticks=2.0s, same conversion as every other duration here.
    private const float kLifeLossVoyageDuration = 2.0f;
    private bool m_deathLocked = false;
    private float m_deathLockTimer = 0.0f;
    private bool m_deathLossVoyageActive = false;
    private float m_deathLossVoyageTimer = 0.0f;
    private bool m_deathLockShouldRespawn = false;
    private bool m_deathLockResolvedPending = false; // consumed once via ConsumeDeathLockResolved()
    // Remembered so GetAnimIcon()'s DeathLocked case can select the real per-cause hurt-sprite
    // frame array (added 2026-07-16, same table_blupi transcription as kClear1Frames etc.).
    private DeathCause m_deathCause = DeathCause.Clear1;
    // The weak jump out of the water is under way (kSurfFloatHeight's comment): gravity, not
    // the surface hold, until its top.
    private bool m_waterExitJump = false;
    private bool m_jumpedOutOfWater = false; // one Step() only: JumpedOutOfWater()

    private bool m_pickupFrozen = false;
    private float m_pickupFreezeTimer = 0.0f;
    private PickupFreezeKind m_pickupFreezeKind = PickupFreezeKind.Sucette;
    private bool m_pickupFreezeResolvedPending = false; // consumed once via ConsumePickupFreezeResolved()

    private bool m_surf = false;
    private bool m_nage = false;
    private int m_waterGaugeLevel = kWaterGaugeMax;
    private float m_waterGaugeTimer = 0.0f;
    private bool m_justDrowned = false;

    private const int kSafeFifoCapacity = 10;
    private readonly Float3[] m_safeFifo = new Float3[kSafeFifoCapacity];
    private int m_safeFifoCount = 0;
    // Real default (Decor.cpp:356, m_blupiValidPos = m_blupiStartPos)
    // -- matches this class's own m_x/m_y/m_z defaults, so a respawn
    // before the FIFO has ever recorded a safe frame still lands
    // somewhere sane (the spawn point) rather than an uninitialized
    // origin.
    private float m_validX = 0.0f;
    private float m_validY = 1.0f;
    private float m_validZ = 0.0f;

    private const int kWorldCenterX = WorldRuntime.kWorldCenterX;
    private const int kWorldCenterZ = WorldRuntime.kWorldCenterZ;

    // The crates of the Step() running now (SetCrateCells()), for the static solidity checks
    // below; null outside Step(). Each is its centre, raw grid: a unit cube from x - 0.5 to
    // x + 0.5, y to y + 1, z - 0.5 to z + 0.5 (between two cells while it is pushed).
    [System.ThreadStatic] private static List<Float3>? g_crateCells;
    // The solid boxes of the same Step() (SetSolidBoxes(): the BigDecor), null outside it.
    [System.ThreadStatic] private static List<SolidBox>? g_solidBoxes;

    // A crate in cell (gx, gy, gz) (the cell its centre is nearest), or a solid box holding the
    // cell's middle.
    private static bool IsCrateCell(int gx, int gy, int gz)
    {
        if (g_solidBoxes != null)
        {
            foreach (var box in g_solidBoxes)
            {
                if (box.Contains((float)gx, (float)gy + 0.5f, (float)gz)) return true;
            }
        }
        if (g_crateCells != null)
        {
            foreach (var c in g_crateCells)
            {
                if (Std.Lround(c[0]) == gx && Std.Lround(c[1]) == gy && Std.Lround(c[2]) == gz) return true;
            }
        }
        return false;
    }

    // A crate's cube or a solid box holds the point (raw grid X/Z, Y).
    private static bool IsCrateAt(float gxf, float y, float gzf)
    {
        if (g_solidBoxes != null)
        {
            foreach (var box in g_solidBoxes)
            {
                if (box.Contains(gxf, y, gzf)) return true;
            }
        }
        if (g_crateCells != null)
        {
            foreach (var c in g_crateCells)
            {
                if (CollisionCellBox(0, c[1], 0).Contains(gxf - c[0], y, gzf - c[2])) return true;
            }
        }
        return false;
    }

    [System.ThreadStatic] private static int g_terrainAnimationPhase;

    private readonly ref struct CrateCellsScope
    {
        public CrateCellsScope(List<Float3> cells, List<SolidBox> boxes, int phase)
        {
            g_terrainAnimationPhase = phase;
            g_crateCells = cells;
            g_solidBoxes = boxes;
        }

        public void Dispose()
        {
            g_terrainAnimationPhase = 0;
            g_crateCells = null;
            g_solidBoxes = null;
        }
    }

    // Set for one Step() while Blupi flies the helicopter or the overcraft, which pass the
    // flight barrier (BlockTypes::FlightBarrier, IsPointSolid).
    [System.ThreadStatic] private static bool g_passesFlightBarrier;

    private readonly ref struct FlightBarrierScope
    {
        public FlightBarrierScope(bool passes) { g_passesFlightBarrier = passes; }
        public void Dispose() { g_passesFlightBarrier = false; }
    }

    // A teleporter's top is a floor from above only (IsPointSolid): for Blupi's feet, coming down
    // onto it or standing on it, when they set off at or above it. Set round the feet's queries;
    // every other query (his head, his sides, his feet rising) passes it.
    [System.ThreadStatic] private static float? g_feetFromSet; // null outside the scopes
    private static float g_feetFrom => g_feetFromSet ?? -1.0e9f;

    private readonly ref struct FeetScope
    {
        private readonly float? saved;
        public FeetScope(float from) { saved = g_feetFromSet; g_feetFromSet = from; }
        public void Dispose() { g_feetFromSet = saved; }
    }

    private static int ClampGrid(int v, int blocksPerAxis)
    {
        return Std.Clamp(v, 0, blocksPerAxis - 1);
    }

    // blupi.png icon indices grounded in the approved table_blupi data
    // summarized by mobile-eggbert-reference/08-animations.md
    // (kMarchFrames/kJumpFrames/kDownFrames/kUpFrames/kAirFrames).
    //
    // kStopFrames replaced 2026-07-18 (user question: "does Blupi get
    // bored and tap his foot after standing still for a while?") --
    // the old single-frame `{0}` here was an early 3D placeholder,
    // never the real data. The real `table_blupi` Stop record (id=1)
    // is 330 frames long, not 1 -- confirmed this is NOT a separate
    // "boredom timer" mechanism, just the natural consequence of Stop's
    // own real animation being a long (16.5s at the 20Hz reference
    // rate) idle-fidget cycle: mostly icon 0 (plain idle pose) with
    // periodic short twitches (23, 133) and one longer gesture
    // (135-138) baked directly into the table. Extracted via the same
    // table_blupi parser as every other array in this file (see
    // kChargeFrames' own comment for the validation method).
    private static readonly int[] kStopFrames = [
        0, 0, 0, 0, 0, 23, 23, 23, 0, 0, 0, 0, 0, 0, 0, 0,
    0, 23, 23, 23, 23, 23, 23, 0, 0, 0, 0, 0, 0, 0, 0, 23,
    23, 23, 23, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 23, 23, 23,
    23, 23, 0, 0, 0, 23, 23, 23, 0, 0, 0, 0, 0, 0, 133, 133,
    0, 0, 0, 133, 133, 0, 0, 0, 0, 0, 0, 0, 133, 133, 0, 0,
    0, 0, 23, 23, 23, 23, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    0, 23, 23, 0, 0, 0, 0, 0, 23, 23, 23, 0, 0, 0, 135, 135,
    136, 136, 137, 137, 137, 137, 137, 137, 137, 137, 138, 138, 137, 137, 137, 138,
    138, 137, 137, 137, 138, 138, 137, 137, 137, 138, 138, 137, 137, 137, 137, 137,
    137, 136, 136, 135, 135, 135, 0, 0, 0, 0, 0, 23, 23, 23, 0, 0,
    133, 133, 0, 0, 0, 23, 23, 23, 23, 0, 0, 0, 0, 0, 0, 0,
    23, 23, 0, 0, 0, 0, 0, 0, 0, 0, 133, 133, 0, 0, 0, 0,
    0, 23, 23, 23, 23, 0, 0, 0, 135, 135, 136, 136, 137, 137, 137, 137,
    137, 137, 137, 137, 138, 138, 137, 137, 137, 138, 138, 137, 137, 137, 138, 138,
    137, 137, 137, 138, 138, 137, 137, 137, 138, 138, 137, 137, 137, 138, 138, 137,
    137, 137, 138, 138, 137, 137, 137, 138, 138, 137, 137, 137, 138, 138, 137, 137,
    137, 138, 138, 137, 137, 137, 138, 138, 137, 137, 137, 138, 138, 137, 137, 137,
    137, 137, 137, 136, 136, 135, 135, 135, 0, 0, 0, 0, 0, 23, 23, 23,
    0, 0, 133, 133, 0, 0, 0, 23, 23, 23, 23, 0, 0, 0, 0, 0,
    0, 0, 23, 23, 0, 0, 0, 0, 0, 0, 0, 0, 133, 133, 0, 0,
    0, 0, 0, 23, 23, 23, 23, 0, 0, 0];
    private static readonly int[] kMarchFrames = [5, 6, 7, 8, 9, 10];
    private static readonly int[] kJumpFrames = [17, 18, 19];
    private static readonly int[] kAirFrames = [169, 26, 170, 170, 27];
    private static readonly int[] kDownFrames = [33, 34, 35];
    private static readonly int[] kUpFrames = [44];

    // blupi.png icon indices for StopEcrase(72)/MarchEcrase(73)/
    // Balloon(66)/Teleporting(74) -- a fresh, narrowly-scoped
    // transcription of exactly these 4 mobile-eggbert
    // Tables::table_blupi records, added 2026-07-11 with explicit user
    // approval (plan.md E3D-MIG-064; unlike the 5 arrays above, no
    // pre-approved in-repo source existed for these). -1 is the real
    // "invisible frame" sentinel (same convention as the Temp tile,
    // 02-tiles.md) -- GetAnimIcon() below substitutes icon 0 (the real
    // idle/Stop pose) for it, a deliberate simplification since this
    // debug HUD indicator has no "draw nothing this frame" mechanism,
    // not a claim that icon 0 is what real mobile-eggbert shows there.
    private static readonly int[] kStopEcraseFrames = [320];
    private static readonly int[] kMarchEcraseFrames = [
        319, 319, 318, 318, 317, 317, 318, 318, 319, 319, 320, 320,
    321, 321, 322, 322, 323, 323, 322, 322, 321, 321, 320, 320];
    private static readonly int[] kBalloonFrames = [
        291, 291, 292, 292, 293, 293, 294, 294,
    295, 295, 294, 294, 293, 293, 292, 292];
    private static readonly int[] kTeleportingFrames = [
        1, 1, 2, 2, 3, 3, 4, 4, 270, 270, 269, 269, 268, 268, 0, 0,
    1, 2, 3, 4, 270, 269, 268, 0, 1, 2, 3, 4, 270, 269, 268, 0,
    1, 3, 270, 268, 2, 4, 269, 0, 1, 3, 270, 268, 2, 4, 269, 0,
    -1, 3, 270, -1, 2, -1, 269, 0, 1, -1, -1, 268, -1, -1, 269, -1,
    -1, -1, -1, 270, -1, -1, 2, -1, -1, -1, -1, -1, -1, 29, 46, 47,
    -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
    -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
    -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1];

    // blupi.png icon indices for the 6 real DeathCause hurt-sprite states
    // (Clear1/2/3/4/Glu/Drown, plan.md `067`/`158`) and the 3 real
    // PickupFreezeKind states (Sucette/Drink/Charge, plan.md `173`) --
    // parsed directly out of ../mobile-eggbert/src/WindowsPhoneSpeedyBlupi/
    // Tables.cpp's own table_blupi (a small script mirroring
    // Decor.cpp:2393-2400's own [actionID, frameCount, threshold,
    // frame0..frameN-1] record layout, not by hand), added 2026-07-16
    // under the user's standing blanket approval (2026-07-14) for small
    // real data-table transcriptions -- validated by cross-checking the
    // same script against GalaxyEggbert::Def::BlupiAction::Teleporte(74) first, which
    // reproduced kTeleportingFrames above byte-for-byte. -1 is the real
    // "invisible frame" sentinel (same convention as kTeleportingFrames);
    // GetAnimIcon() substitutes icon 0 for it, same simplification.
    private static readonly int[] kClear1Frames = [
        40, 40, 40, 40, 41, 41, 41, 41, 40, 40, 40, 40, 40, 40, 40, 41,
    41, 41, 40, 40, 40, 40, 40, 40, 40, 41, 41, 41, 40, 40, 42, 42,
    42, 43, 43, 43, 44, 44, 44, 45, 45, 45, 46, 46, 47, 47, 46, 46,
    47, 47, 46, 46, 47, 47, 46, 46, 47, 47, 46, 46, 47, 47, 46, 46,
    47, 47, 46, 46, 47, 47];
    private static readonly int[] kClear2Frames = [-1];
    private static readonly int[] kClear3Frames = [
        40, 40, 40, 40, 41, 41, 41, 41, 40, 40, 40, 40, 40, 40, 40, 41,
    41, 41, 40, 40, 40, 40, 40, 40, 40, 41, 41, 41, 40, 40, -1, -1,
    -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
    -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
    -1, -1, -1, -1, -1, -1];
    private static readonly int[] kClear4Frames = [
        324, 325, 324, 325, 324, 325, 324, 325, 324, 325, 324, 325, 324, 325,
    324, 325, 324, 325, 324, 325, 324, 324, 325, 325, 326, 326, 327, 327,
    328, 328, 329, 329, 330, 330, 331, 331, 332, 332, 333, 333, 334, 334,
    333, 333, 332, 332, 331, 331, 330, 330, 329, 329, 329, 330, 330, 330,
    331, 331, 331, 332, 332, 332, 333, 333, 333, 334, 334, 334, 333, 333,
    333, 332, 332, 332, 331, 331, 331, 330, 330, 330, 329, 329, 329, 329,
    329, 329, 329, 329, 329, 329, 329, 329, 329, 329, 329, 329, 329, 329,
    329, 329, 329, 329, 329, 329, 329, 329, 329, 329, 329, 329];
    private static readonly int[] kGluFrames = [
        168, 168, 169, 169, 170, 170, 171, 171, 170, 170, 169, 169, 168, 168,
    169, 169, 169, 168, 168, 169, 169, 170, 170, 169, 168];
    private static readonly int[] kDrownFrames = [
        93, 96, 98, 94, 95, 93, 95, 98, 93, 94, 96, 96, 94, 94, 98, 98,
    93, 93, 97, 97, 94, 94, 94, 96, 96, 96, 93, 93, 93, 93, 94, 94,
    94, 94, 94, 97, 97, 97, 97, 97, 76, 76, 76, 76, 76, 76, 76, 76,
    76, 76, 79, 79, 76, 76, 76, 76, 79, 79, 76, 76, 76, 76, 76, 76,
    76, 76, 76, 76, 76, 76, 76, 76, 76, 76, 76, 76, 76, 76, 76, 76,
    76, 76, 76, 76, 76, 76, 76, 76, 76, 76];
    private static readonly int[] kSucetteFrames = [
        234, 234, 235, 235, 236, 236, 235, 235, 234, 234, 235, 235, 236, 236,
    235, 235, 234, 234, 235, 235, 236, 236, 235, 235, 234, 234, 235, 235,
    236, 236, 235, 235];
    private static readonly int[] kDrinkFrames = [253, 253, 254, 254];
    private static readonly int[] kChargeFrames = [
        1, 3, 270, 268, 1, 3, 270, 268, 1, 3, 270, 268, 1, 3, 270, 268,
    1, 3, 270, 268, 1, 3, 270, 268, 1, 3, 270, 268, 1, 3, 270, 268,
    1, 2, 3, 4, 270, 269, 268, 0, 1, 2, 3, 4, 270, 269, 268, 0,
    1, 1, 2, 2, 3, 3, 4, 4, 270, 270, 269, 269, 268, 268, 0, 0];

    // blupi.png icon indices for vehicle Stop/March, Swim/Surf Stop/
    // March, and Hide (plan.md BLUPI-037/038/047/058/069/084/088/091/
    // 094/040/041/043/044/051, found 2026-07-18 while auditing the HUD
    // animation icon's real scope) -- same extraction script as the
    // block above (validated against it byte-for-byte via kChargeFrames
    // and kTeleportingFrames), same user data-transcription approval.
    private static readonly int[] kStopHelicoFrames = [61];
    private static readonly int[] kMarchHelicoFrames = [61, 62, 63, 62, 61, 64, 65, 64];
    private static readonly int[] kStopJeepFrames = [111, 111, 110, 110, 111, 111, 112, 112];
    private static readonly int[] kMarchJeepFrames = [111, 111, 110, 110, 111, 111, 112, 112];
    private static readonly int[] kStopTankFrames = [
        238, 238, 239, 239, 240, 240, 241, 241, 241, 241, 241, 241, 241, 241,
    241, 241, 240, 240, 241, 241, 240, 240, 241, 241, 241, 241, 241, 241,
    241, 241, 241, 241, 241, 241, 240, 240, 241, 241, 240, 240, 241, 241,
    241, 241, 241, 241, 241, 241, 240, 240, 239, 239, 238, 238, 238, 238,
    238, 238, 237, 237, 238, 238, 237, 237];
    private static readonly int[] kMarchTankFrames = [238, 238, 237, 237, 238, 238, 239, 239];
    private static readonly int[] kStopSkateFrames = [
        182, 182, 182, 182, 208, 208, 208, 208, 208, 182, 182, 182, 182, 182,
    182, 208, 208, 208, 208, 208, 194, 194, 194, 182, 182, 182, 182, 208,
    208, 208, 208, 208, 182, 182, 182, 182, 182, 182, 208, 208, 208, 208,
    182, 182, 182, 182, 182, 182, 182, 182, 194, 194, 194, 195, 195, 195,
    196, 196, 196, 197, 197, 197, 198, 198, 198, 198, 197, 197, 197, 196,
    196, 196, 195, 195, 195, 194, 194, 194, 182, 182, 182, 182, 208, 208,
    208, 208, 182, 182, 182, 182, 194, 194, 194, 195, 195, 195, 196, 196,
    196, 197, 197, 197, 198, 198, 198, 198, 197, 197, 197, 196, 196, 196,
    195, 195, 195, 194, 194, 194, 182, 182, 182, 182, 208, 208, 208, 208,
    182, 182, 182, 182, 210, 210, 211, 211, 211, 211, 211, 211, 210, 210];
    private static readonly int[] kMarchSkateFrames = [
        182, 183, 184, 185, 186, 187, 182, 183, 184, 185, 186, 187, 182, 183,
    184, 185, 186, 187, 182, 182, 182, 182, 182, 182, 182, 183, 184, 185,
    186, 187, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182,
    182, 183, 184, 185, 186, 187, 182, 182, 182, 182, 182, 182, 182, 182,
    182, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182, 183, 184, 185,
    186, 187, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182,
    182, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182, 182];
    private static readonly int[] kJumpSkateFrames = [210, 211, 212];
    private static readonly int[] kAirSkateFrames = [213, 213, 214, 214, 215, 215, 214, 214];
    private static readonly int[] kSlowdownSkateFrames = [211]; // table_blupi 85
    private static readonly int[] kStopOverFrames = [315];
    private static readonly int[] kMarchOverFrames = [
        296, 297, 298, 299, 300, 301, 302, 301, 300, 299, 298, 297];
    private static readonly int[] kStopNageFrames = [76, 76, 76, 76, 76, 76, 77, 77, 77, 77];
    private static readonly int[] kMarchNageFrames = [
        76, 76, 77, 77, 78, 78, 79, 79, 80, 80, 81, 81, 39, 39];
    private static readonly int[] kStopSurfFrames = [
        93, 93, 94, 94, 95, 95, 96, 96, 97, 97, 98, 98];
    private static readonly int[] kMarchSurfFrames = [
        93, 93, 94, 94, 95, 95, 96, 96, 97, 97, 98, 98];
    private static readonly int[] kHideFrames = [276, 277, 278, 279, 280, 281, 282, 283, 284];
    // table_blupi StopSuspend (31) and MarchSuspend (32), Tables.cpp (standing approval for
    // animation tables): hanging still -- swinging, with two hand-over-hand pauses -- and
    // moving along the bar.
    private static readonly int[] kStopSuspendFrames = [
        156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    144, 144, 143, 143, 151, 151, 162, 162, 163, 163, 164, 164, 163, 163, 162, 162,
    163, 163, 164, 164, 163, 163, 162, 162, 163, 163, 164, 164, 163, 163, 162, 162,
    163, 163, 164, 164, 163, 163, 162, 162, 151, 151, 143, 143, 144, 144, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    156, 156, 156, 156, 157, 157, 157, 157, 158, 158, 158, 158, 157, 157, 157, 157,
    144, 144, 143, 143, 151, 151, 162, 162, 163, 163, 164, 164, 163, 163, 162, 162,
    163, 163, 164, 164, 163, 163, 162, 162, 163, 163, 164, 164, 163, 163, 162, 162,
    163, 163, 164, 164, 163, 163, 162, 162, 151, 151, 143, 143, 151, 151, 162, 162,
    163, 163, 164, 164, 163, 163, 162, 162, 163, 163, 164, 164, 163, 163, 162, 162,
    163, 163, 164, 164, 163, 163, 162, 162, 163, 163, 164, 164, 163, 163, 162, 162,
    163, 163, 164, 164, 163, 163, 162, 162, 163, 163, 164, 164, 163, 163, 162, 162,
    151, 151, 143, 143, 144, 144, 157, 157];
    private static readonly int[] kNonFrames = [1, 1, 227, 227, 228, 228, 229, 229, 228, 228, 227, 227, 226, 226, 227, 227, 1, 1]; // table_blupi 84
    private static readonly int[] kJumpSuspendFrames = [157, 157, 165, 165, 165, 165, 166, 166, 166, 166]; // table_blupi 34
    private static readonly int[] kMarchSuspendFrames = [
        144, 144, 145, 145, 146, 146, 145, 145, 144, 144, 143, 143];
    private static readonly int[] kPushFrames = [49, 50, 51, 52, 53, 54];
    // table_blupi StopPop (28) and Pop (29), Tables.cpp: holding a crate, pulling it.
    private static readonly int[] kStopPopFrames = [122, 122, 122, 125, 125, 125];
    private static readonly int[] kPopFrames = [126, 125, 124, 123, 122, 121];
    // table_blupi Win (13): the cheer at the exit.
    private static readonly int[] kWinFrames = [41, 41, 42, 42, 43, 43];
    // table_blupi Turn (3): turning round.
    private static readonly int[] kTurnFrames = [1, 1, 2, 2, 3, 3];
    // table_blupi Vertigo (8) and Recede (9): teetering at a ledge, stepping back from it.
    private static readonly int[] kVertigoFrames = [0, 169, 26, 170, 27, 171, 28, 172];
    private static readonly int[] kRecedeFrames = [5, 6, 7, 8, 9, 10];
    private static readonly int[] kAdvanceFrames = [5, 6, 7, 8, 9, 10]; // table_blupi 10, the same icons
    // table_blupi JumpAie (36), Ouf1a/Ouf1b (44/45, one table), Ouf3 (47), Ouf4 (48): his
    // reactions (BlupiController::kJumpAieSpeed's comment).
    private static readonly int[] kJumpAieFrames = [135, 177, 177, 178, 178, 179, 179, 180, 180, 179, 179,
    178, 178, 179, 179, 180, 180, 179, 179, 178, 178, 179,
    179, 180, 180, 179, 179, 178, 178, 177, 177, 135];
    private static readonly int[] kOuf1Frames = [1, 1, 222, 222, 222, 222, 223, 223, 224, 224, 225, 225, 225, 225, 225,
    224, 223, 222, 222, 222, 223, 223, 224, 224, 225, 225, 225, 1, 1];
    private static readonly int[] kOuf3Frames = [135, 135, 136, 136, 137, 137, 231, 231, 231, 231, 230, 230,
    231, 231, 231, 231, 230, 230, 231, 231, 231, 231, 230, 230,
    231, 231, 231, 231, 137, 137, 136, 136, 135, 135];
    // table_blupi StopMarch (60) and StopJump (61).
    private static readonly int[] kStopMarchFrames = [19, 18, 19];
    private static readonly int[] kStopJumpFrames = [34, 35, 34, 34, 33];
    private static readonly int[] kOuf2Frames = [1, 1, 227, 227, 228, 228, 229, 229, 228, 228, 227, 227, 226, 226, 227, 227,
    228, 228, 229, 229, 228, 228, 227, 227, 226, 226, 227, 227, 228, 228, 1, 1];
    // table_blupi Ouf5 (65): dropped off a bar, he shakes it off (blupi-ouf5.rd4).
    private static readonly int[] kOuf5Frames = [1, 1, 288, 288, 289, 289, 290, 290, 290, 289, 288, 288, 289, 289, 290,
    290, 290, 289, 288, 288, 289, 289, 290, 290, 290, 289, 288, 288, 289, 289,
    290, 290, 290, 289, 288, 288, 289, 289, 290, 290, 290, 289, 1, 1];
    private static readonly int[] kOuf4Frames = [0, 0, 135, 135, 136, 136, 137, 137, 232, 233, 232, 233, 232, 233,
    232, 233, 232, 233, 232, 233, 232, 233, 232, 233, 232, 233, 232,
    233, 232, 233, 232, 233, 137, 137, 136, 136, 135, 135, 0, 0];
    // Real table_blupi Bye record (id 30, Tables.cpp; transcribed
    // 2026-10-25 under the owner's standing approval for small data
    // tables): the front-facing wave of the world-select farewell,
    // looping for the whole kByeDuration freeze. Without it Bye showed
    // Stop's first frame (user report: the farewell froze).
    private static readonly int[] kByeFrames = [25, 25, 29, 29, 46, 46, 47, 47, 46, 46, 29, 29];
    private static readonly int[] kSwitchFrames = [0, 268, 268, 269, 269, 269, 269, 268, 268, 0];
    private static readonly int[] kFireTankFrames = [251, 251, 238, 238, 238, 238];
    // table_blupi 58 (HelicoGlu): the helicopter's glue drop.
    private static readonly int[] kHelicoGluFrames = [274, 274, 271, 271, 271, 271, 272, 272, 273, 273, 273, 273, 274, 274];
    private static readonly int[] kTakeDynamiteFrames = [
        1, 1, 2, 2, 41, 41, 42, 42, 43, 43, 42, 42, 41, 41, 2, 2, 1, 1];
    private static readonly int[] kPutDynamiteFrames = [
        135, 135, 137, 137, 231, 231, 231, 231, 230, 230, 231, 231, 231, 231,
    230, 230, 231, 231, 231, 231, 230, 230, 137, 137, 135, 135];
    private static readonly int[] kTakeSkateFrames = [
        17, 17, 18, 18, 19, 19, 1, 1, 215, 215, 214, 214, 213, 213, 212, 212,
    211, 211, 210, 210];
    private static readonly int[] kDeposeSkateFrames = [
        210, 210, 211, 211, 212, 212, 213, 213, 214, 214, 215, 215, 1, 1, 19,
    19, 18, 18, 17, 17];
    private static readonly int[] kMockeryFrames = [
        263, 264, 265, 264, 263, 264, 265, 264, 263, 264, 265, 264, 263, 264,
    265, 264, 263, 264, 265, 264, 263, 264, 265, 264, 263, 264, 265, 264,
    263, 264, 265, 264, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 23, 23, 23, 0, 0,
    0, 0, 0, 0, 0, 0, 0, 0, 23, 23, 0, 0, 0, 0, 0, 0, 0, 133, 133, 0,
    0, 0, 133, 133, 0, 0, 0, 0, 0, 0, 0, 133, 133, 0, 0, 0, 0, 23, 23,
    23, 23, 0, 0, 0, 0];
    private static readonly int[] kMockeryiFrames = [
        1, 1, 2, 2, 3, 3, 285, 286, 287, 286, 285, 286, 287, 286, 285, 286,
    287, 286, 285, 286, 287, 286, 285, 286, 287, 286, 285, 286, 287, 286,
    285, 286, 287, 286, 285, 286, 287, 286, 3, 3, 2, 2, 1, 1, 0, 0, 0,
    0, 0, 0, 0, 0, 0, 0, 23, 23, 23, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 23,
    23, 0, 0, 0, 0, 0, 0, 0, 133, 133, 0, 0, 0, 133, 133, 0, 0, 0, 0,
    0, 0, 0, 133, 133, 0, 0, 0, 0, 23, 23, 23, 23, 0, 0, 0, 0];
    private static readonly int[] kMockerypFrames = [
        1, 1, 288, 288, 289, 289, 290, 290, 290, 289, 288, 288, 289, 289,
    290, 290, 290, 289, 288, 288, 289, 289, 290, 290, 290, 289, 288,
    288, 289, 289, 290, 290, 290, 289, 288, 288, 289, 289, 290, 290,
    290, 289, 288, 288, 289, 289, 290, 290, 290, 290, 290, 290, 290,
    290, 290, 290, 290, 290, 1, 1];

    public void SetPosition(float x, float y, float z)
    {
        m_x = x;
        m_y = y;
        m_z = z;
        m_velocityY = 0.0f;
        m_onGround = false;
    }

    // After spawn/respawn placement, establish standing before the first input tick
    // (Decor::PlayPrepare sets m_blupiAir=false). Uses Step's ground probes without
    // moving or advancing simulation: a start in open air must still fall. SetPosition
    // alone retains its airborne semantics for teleports and other callers.
    public void SettleOnGround(World world, bool tempPassable = false)
    {
        using var crates = new CrateCellsScope(m_crateCells, m_solidBoxes, m_terrainAnimationPhase);
        using var flight = new FlightBarrierScope(m_vehicleMode == VehicleMode.Helicopter ||
            m_vehicleMode == VehicleMode.Overcraft);
        m_onGround = ResolveMove(world, m_x, m_y, m_z, 0.0f, 0.0f, 0.0f, tempPassable,
            true, false, MovementHalfWidth()).OnGround;
        m_marchTicks = 0.0f;
        if (m_onGround)
        {
            m_velocityY = 0.0f;
        }
    }

    public float? FindStandingGroundBelow(World world, float x, float y, float z, bool tempPassable = false)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return null;
        float size = (float)(world.BlocksPerAxis);
        if (x + kWorldCenterX - kBodyHalfWidth < -.5f || x + kWorldCenterX + kBodyHalfWidth >= size - .5f ||
            z + kWorldCenterZ - kBodyHalfWidth < -.5f || z + kWorldCenterZ + kBodyHalfWidth >= size - .5f)
            return null;
        using var crates = new CrateCellsScope(m_crateCells, m_solidBoxes, m_terrainAnimationPhase);
        using var flight = new FlightBarrierScope(false); // room for a standing Blupi
        for (int step = (int)(MathF.Floor(Std.Min(y, size) * 64)); step >= 0; --step)
        {
            float feetY = (float)(step) / 64;
            // The same ground test and floor-from-above scope as SettleOnGround/ResolveMove.
            var ground = ResolveMove(world, x, feetY, z, 0, -.05f, 0, tempPassable,
                true, false, kBodyHalfWidth);
            if (!ground.OnGround || !ground.BlockedY) continue;
            var box = MovementBodyBox(x, ground.Y, z, kBodyHalfWidth);
            bool clear = true;
            var intersects = (SolidBox raw) => {
                return box.MaxX + kWorldCenterX > raw.MinX && box.MinX + kWorldCenterX < raw.MaxX &&
                    box.MaxY > raw.MinY && box.MinY < raw.MaxY &&
                    box.MaxZ + kWorldCenterZ > raw.MinZ && box.MinZ + kWorldCenterZ < raw.MaxZ;
            };
            foreach (var raw in m_solidBoxes) if (intersects(raw)) { clear = false; break; }
            for (int ix = 0; ix <= 6 && clear; ++ix)
                for (int iz = 0; iz <= 6 && clear; ++iz)
                for (int iy = 0; iy <= 8 && clear; ++iy)
                clear = !IsPointSolid(world, box.MinX + (box.MaxX-box.MinX)*ix/6,
                box.MinY + (box.MaxY-box.MinY)*iy/8, box.MinZ + (box.MaxZ-box.MinZ)*iz/6, tempPassable);
            if (clear) return ground.Y;
        }
        return null;
    }

    // Real "continuous ride" (plan.md E3D-MIG-152, `Decor::
    // MoveObjectStepLine`'s per-tick overlap re-test): called by the
    // caller once per frame when it determines Blupi is standing on an
    // active platform lift (this class has no knowledge of
    // `MobileObjSpec`/lifts itself, same "caller determines the
    // terrain/object fact" split as tempPassable/inSurfWater). Snaps
    // his position directly onto the lift's current surface -- Y is
    // corrected every frame rather than accumulated as a delta,
    // matching the real source's own drift-correction approach -- and
    // marks him grounded with zero vertical velocity, the same state a
    // normal landing leaves him in, so Step()'s own gravity doesn't
    // immediately re-trigger a fall next frame. Unlike SetPosition(),
    // this is NOT a teleport (no animation/state reset beyond velocity)
    // since it's called every single frame while riding, not once.
    public void RideLift(float x, float y, float z)
    {
        // Rising, he has just jumped (or a flying vehicle climbs) off the lift: in the original
        // a lift is ground he jumps from, so it no longer holds him (D52). Riding, his upward
        // speed is always zero: this snap resets it every frame.
        if (m_velocityY > 0.0f)
        {
            return;
        }
        m_x = x;
        m_y = y;
        m_z = z;
        m_velocityY = 0.0f;
        m_onGround = true;
    }

    // The same, but a lift going down does not take him off ground he stands on: with a foot
    // still on its edge (D54) while he stands on the ledge beside it, the snap used to pull him
    // down through the ledge (D57, 107's landing). The original moves him by the lift's vector
    // through its usual collision test, which the ledge stops.
    public void RideLift(World world, float x, float y, float z)
    {
        // Ground under any part of his foot (the vertigo test's, 0.15 either way: D54's reach).
        const float kFoot = 0.15f;
        ReadOnlySpan<Float2> kFootPoints = [new(0.0f, 0.0f), new(kFoot, 0.0f), new(-kFoot, 0.0f), new(0.0f, kFoot), new(0.0f, -kFoot)];
        if (y < m_y)
        {
            using var feet = new FeetScope(m_y);
            foreach (var foot in kFootPoints)
            {
                if (IsPointSolid(world, m_x + foot[0], m_y - 0.05f, m_z + foot[1], false, false))
                {
                    return;
                }
            }
        }
        RideLift(x, y, z);
    }

    // Moves him on the ground toward (x, z) (relative coordinates), at most maxStep, through
    // his collision: where the crate he moves holds him.
    public void FollowCrate(World world, float x, float z, float maxStep, bool tempPassable = false)
    {
        float dx = x - m_x;
        float dz = z - m_z;
        float distance = MathF.Sqrt(dx * dx + dz * dz);
        if (distance < 1e-6f)
        {
            return;
        }
        if (distance > maxStep)
        {
            dx *= maxStep / distance;
            dz *= maxStep / distance;
        }
        using var crateCells = new CrateCellsScope(m_crateCells, m_solidBoxes, m_terrainAnimationPhase);
        MoveResult moved = ResolveMove(world, m_x, m_y, m_z, dx, 0.0f, dz, tempPassable);
        m_x = moved.X;
        m_z = moved.Z;
    }

    // Whether his collision point (feet and head) is clear at (x, y, z), ground or not.
    public static bool IsClearAt(World world, float x, float y, float z, bool tempPassable = false)
    {
        return !IsPointSolid(world, x, y + 0.05f, z, tempPassable) &&
            !IsPointSolid(world, x, y + kHeadHeight, z, tempPassable);
    }

    // Whether the action button may leave the vehicle he rides (Decor.cpp:3889-3915, 4010-4031,
    // 4294-4300, 4437-4446, 4499-4508): never in the air (`flag2`, no ground under him) nor on
    // a lift (`m_blupiTransport`, the caller's ridingLift); the helicopter and the overcraft
    // only with both feet's probes on ground (9 px either side of his middle, along his
    // facing: the original's left/right); the skateboard only below 8 px a tick (OR-0020).
    public bool CanLeaveVehicle(World world, bool ridingLift, bool tempPassable = false)
    {
        if (!IsInVehicle() || !m_onGround || ridingLift)
        {
            return false;
        }
        if (m_vehicleMode == VehicleMode.Helicopter || m_vehicleMode == VehicleMode.Overcraft)
        {
            // The probes at x + 20..22 and x + 38..40 of his 60 px box: 9 px either side.
            const float kProbe = 9.0f / 64.0f;
            float fx = MathF.Sin(m_yaw);
            float fz = -MathF.Cos(m_yaw);
            using var feet = new FeetScope(m_y);
            return IsPointSolid(world, m_x + fx * kProbe, m_y - 0.05f, m_z + fz * kProbe, tempPassable, false) &&
                IsPointSolid(world, m_x - fx * kProbe, m_y - 0.05f, m_z - fz * kProbe, tempPassable, false);
        }
        if (m_vehicleMode == VehicleMode.Skateboard)
        {
            // m_blupiVitesseX < 8 (px a 20 Hz tick); the original's sign test is its screen's
            // left/right, read here as the speed either way.
            const float kSkateLeaveSpeed = 8.0f * 20.0f / 64.0f;
            return MathF.Abs(m_vehicleSpeed) < kSkateLeaveSpeed;
        }
        return true;
    }

    // The helicopter's crash into a ceiling (Decor.cpp:5264-5283): a band from 40 to 56 px
    // above his feet (BlupiRect's top 11 px under his box top, the band from 4 to 20 px)
    // meets the decor. His head point stops 49 px up, so this is a ceiling within 7 px over
    // his head (OR-0019).
    public bool HelicopterHitsCeiling(World world, bool tempPassable = false)
    {
        if (m_vehicleMode != VehicleMode.Helicopter)
        {
            return false;
        }
        float probeY = m_y + kHelicoCrashBandTop;
        // m_blupiPos.Y > 2: not against the world's top edge.
        if (probeY >= (float)(world.BlocksPerAxis))
        {
            return false;
        }
        // The blocks' quarter-cell masks, as DecorDetect's and his own horizontal collision: a
        // whole-cell test caught him where a mask let him in sideways (043's dome, the playthrough).
        return IsPointSolid(world, m_x, probeY, m_z, tempPassable, true);
    }

    // Whether he could stand at (x, y, z) (relative coordinates): feet and head clear, ground
    // under his feet (blocks only; the caller checks the crates).
    public static bool CanStandAt(World world, float x, float y, float z, bool tempPassable = false)
    {
        using var feet = new FeetScope(y);
        return !IsPointSolid(world, x, y + 0.05f, z, tempPassable) &&
            !IsPointSolid(world, x, y + kHeadHeight, z, tempPassable) &&
            IsPointSolid(world, x, y - 0.05f, z, tempPassable, false);
    }

    // Whole-block coarse solidity (non-air only -- deliberately NOT
    // sub-tile-aware, see IsPointSolid()'s own comment on checkSubcell
    // for why, INFRA-005, plan.md §7) -- used by HasJumpHeadroom/
    // GetBarreCellType/ToggleGhost, which only ever needed whole-grid-
    // cell granularity to begin with (their own "single stance"
    // simplifications, not a transcription gap), and by IsPointSolid()
    // itself as its own coarse gate/fallback. The precise movement
    // resolver (IsPointSolid/ResolveMove) does its own finer-than-
    // whole-block sub-tile lookup on top of this, not through it.
    private static bool IsSolidAt(World world, int gx, int gy, int gz)
    {
        // Deliberately just "non-air", NOT sub-tile-aware (reverted
        // 2026-07-21 after discovering it broke ground detection for real
        // hazard tiles with an all-zero quarter-cell mask -- see
        // IsPointSolid()'s own comment on checkSubcell for the full
        // reasoning). HasJumpHeadroom()/GetBarreCellType()/ToggleGhost()
        // only ever needed this same whole-block coarseness to begin with.
        // A crate's cell is solid like a block (SetCrateCells()).
        if (IsCrateCell(gx, gy, gz))
        {
            return true;
        }
        return IsBlockSolidAt(world, gx, gy, gz);
    }

    // a wind tile at his middle this frame

    // Real Decor::DecorDetect() equivalent (INFRA-005, plan.md §7):
    // precise sub-tile solidity for a specific continuous-space point,
    // using the real per-icon 4x4 (16px) quarter-cell mask
    // (DecorQuartTable.hpp, Tables::table_decor_quart, explicit user
    // approval 2026-07-21) instead of IsSolidAt()'s whole-block
    // approximation. The real mask is inherently 2D (screen X = this
    // engine's X, screen Y = this engine's height/Y -- the original 2D
    // game never had a depth axis to subdivide) -- applied here as a
    // uniform extrusion along this engine's own Z (depth) axis: any Z
    // position within a cell maps to the SAME (row,col) query, since no
    // real source data describes depth-wise variation. A natural,
    // necessary 3D adaptation, not a literal port. Preserves every
    // existing special-case exclusion (tempPassable phase-gate,
    // teleporter/fan/water always-non-solid, previously hard-coded into
    // GroundHeightAt/CeilingHeightAt) exactly as before -- sub-tile
    // fidelity is additive precision on top of these already-verified
    // simplifications, not a replacement for them.
    //
    // @p checkSubcell (default true) -- false makes this return the
    // SAME coarse "non-air, minus the 4 exceptions above" answer
    // IsSolidAt() always gave, skipping the fine quarter-cell lookup
    // entirely. Needed for ground/ceiling resolution specifically
    // (ResolveMove()'s vertical-only calls, FindColumnGroundY()):
    // several real hazard tiles this engine's own hazard-detection
    // design (GetGroundBlockType(), checked by GalaxyEggbertGame.cpp)
    // depends on Blupi physically resting ON -- Lava(68)/Crusher(317)/
    // Saw(378)/Blitz(305)/Drip(404) -- have an all-zero real quarter-cell
    // mask (confirmed 2026-07-21: they are genuinely thin/non-bulk per
    // mobile-eggbert-reference/15-3d-render-mapping-design.md's own
    // "ThinMechanical" findings, not floors at all in the real game).
    // Applying fine sub-tile precision to GROUND detection would make
    // Blupi fall straight through these already-verified hazard tiles,
    // silently breaking existing, working hazard-contact detection --
    // an out-of-scope hazard-detection redesign this hazard, not
    // something INFRA-005's movement-resolver work should cause as a
    // side effect. Horizontal wall collision has no such pre-existing
    // dependency, so it keeps the fine check (checkSubcell=true, the
    // default) -- this is a deliberate, documented scope boundary, not
    // an inconsistency: "one shared resolver algorithm, axis-appropriate
    // solidity granularity," not "one solidity model for everything."
    // IsSolidAt() without the crates: the block alone.
    private static bool IsBlockSolidAt(World world, int gx, int gy, int gz)
    {
        // Decor is neither a floor nor a ceiling (D41): the original's empty quarter-cell mask.
        var block = world.GetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz));
        return !block.IsAir && !BlockDefinitionRegistry.Instance.Get(block.Type).Decor;
    }

    private static bool IsPointSolid(World world, float x, float y, float z, bool tempPassable, bool checkSubcell = true)
    {
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        float gxf = x + kWorldCenterX;
        float gzf = z + kWorldCenterZ;
        int gx = ClampGrid((int)(MathF.Floor(gxf + 0.5f)), blocksPerAxis);
        // Y uses a DIFFERENT (bottom-anchored) convention than X/Z's
        // center-anchored one -- confirmed against GetGroundBlockType()'s
        // own `lround(m_y) - 1` and the old GroundHeightAt()'s own "+1 sits
        // at the top surface" contract: a solid block at grid index G gives
        // a standing surface at continuous Y=G+1, meaning grid cell G owns
        // continuous range [G, G+1), NOT [G-0.5, G+0.5) the way X/Z (and
        // the terrain renderer's own CENTER-anchored CubeMesh) do. This is
        // a real, pre-existing asymmetry between collision-space Y and
        // render-space Y in this engine (not something this refactor
        // introduces or should try to "fix") -- floor(y), not floor(y+0.5).
        int gy = ClampGrid((int)(MathF.Floor(y)), blocksPerAxis);
        int gz = ClampGrid((int)(MathF.Floor(gzf + 0.5f)), blocksPerAxis);
        if (IsCrateAt(gxf, y, gzf))
        {
            return true; // a whole cube, no sub-cell mask
        }
        // The blocks only: a crate is the cube where it is (above), not the cell it is nearest,
        // which differ while it is pushed.
        if (!IsBlockSolidAt(world, gx, gy, gz))
        {
            return false;
        }
        var blockType = world.GetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz))
            .Type;
        if (BlockDefinitionRegistry.Instance.Get(blockType).Animation.BaseIcon == BlockTypes.Lava)
        {
            int frame = BlockDefinitionRegistry.Instance.ResolveAnimationIconAt(blockType, g_terrainAnimationPhase,
                gx, gy, gz) - BlockTypes.Lava;
            return y >= gy && y <= gy + LavaSurfaceHeight(frame, gxf - gx + .5f, gzf - gz + .5f);
        }
        // Same 4 special-case exclusions GroundHeightAt()/CeilingHeightAt()
        // used to hard-code (plan.md E3D-MIG-146/147/148/149) -- preserved
        // exactly, sub-tile fidelity below is additive precision on top of
        // these, not a replacement for them.
        if (tempPassable && blockType == BlockTypes.Temp)
        {
            return false;
        }
        if (BlockTypes.IsDoorBar(blockType))
        {
            return true; // the whole cell, not the 2D bar's middle columns (BlockTypes::isDoorBar)
        }
        if (BlockTypes.IsFan(blockType))
        {
            var @base=BlockDefinitionRegistry.Instance.Get(blockType).Animation.BaseIcon;
            return FanBodySolid(@base,IsPlateRotated(world,gx,gy,gz),gxf-gx,y-.5f-gy,gzf-gz);
        }
        if (blockType == BlockTypes.Drip)
        {
            // The slime drip hangs under a ceiling in an open cell and kills in Blupi's own cell
            // (Decor::IsGoutte, BD-0033): nothing stands on it.
            return false;
        }
        if (BlockTypes.IsCrusher(blockType))
        {
            // It hangs in Blupi's own cell of a one-high passage and squashes him there (Decor::
            // IsEcraseur, its table_decor_quart mask empty): he walks into it, nothing stands on it.
            return false;
        }
        if (BlockTypes.IsTeleporter(blockType))
        {
            // Its top is a floor from above (jumped on, Blupi fell through it: reported 2026-11-09), for
            // his feet only and only from above it (g_feetFrom): he still walks into the cell under it
            // to be teleported (GetBlockTypeAbove) and jumps under it, his head passing into it.
            return g_feetFrom >= (float)(gy) + 1.0f - 0.02f && y - (float)(gy) >= 0.5f;
        }
        if (BlockTypes.IsWind(blockType) ||
            BlockTypes.IsWater(blockType) ||
            BlockTypes.IsBarre(blockType))
        {
            return false;
        }
        if (g_passesFlightBarrier && blockType == BlockTypes.FlightBarrier)
        {
            return false;
        }
        if (!checkSubcell || blockType > 440)
        {
            // checkSubcell=false: caller wants the same coarse "non-air
            // (minus the 4 exceptions above)" answer IsSolidAt() always
            // gave -- see this function's own header comment for why
            // ground/ceiling resolution needs this (several real hazard
            // tiles are genuinely thin/non-bulk per real quarter-cell data,
            // but this engine's own hazard-detection design depends on
            // Blupi resting on them). Out-of-catalog icon: no quarter-cell
            // data either way, matches the old whole-block default.
            return true;
        }
        // Real per-icon quarter-cell mask is inherently 2D (see this
        // function's own header comment) -- Z is deliberately unused, the
        // mask is extruded uniformly through this engine's own Z axis.
        // fracX is center-anchored (X uses that convention); fracY is
        // bottom-anchored (0 at the cell's own floor, 1 at its ceiling --
        // matches gy's own convention just above), 0..1 either way.
        float fracX = gxf - ((float)(gx) - 0.5f);
        float fracY = y - (float)(gy);
        int col = Std.Clamp((int)(fracX * 4.0f), 0, 3);
        int row = Std.Clamp((int)((1.0f - fracY) * 4.0f), 0, 3); // real row 0 = TOP
        ushort bit =
            (ushort)(1u << (row * 4 + col));
        return (BlockDefinitionRegistry.Instance.Get(blockType).CollisionMask & bit) != 0;
    }

    // INFRA-005 follow-up (plan.md §7, `REMAKE-ANALYSIS.md` P1-1) --
    // merged 2026-07-22 to resolve X/Y/Z in ONE march (previously 3
    // sequential per-axis calls, an audited deviation from P1-1's own
    // "compute the merged intended end position, resolve it once"
    // wording). Two SEPARATE checkSubcell flags, not one, because the
    // fine/coarse requirement is genuinely different per axis and both
    // sides are load-bearing for already-fixed bugs: horizontal (X/Z)
    // needs `true` (fine/sub-tile) -- this is what makes WorldSelect/
    // DemoPortal markers correctly non-solid on contact (their real
    // quarter-cell data is thin); vertical (Y) needs `false` (coarse)
    // -- this is what lets Blupi stand on Lava/Crusher/Saw/Blitz/Drip
    // (also thin, but must still read as solid GROUND, see
    // IsPointSolid()'s own comment). A single shared flag would have to
    // pick one and silently break the other.
    private static MoveResult ResolveMove(World world, float startX, float startY, float startZ, float dx, float dy, float dz, bool tempPassable, bool checkSubcellHorizontal = true, bool checkSubcellVertical = false, float halfWidth = 0.0f)
    {
        MoveResult result = new();
        // A wall stops the box's leading face (OR-0017): its middle and both corners, at his feet
        // and his head. The corners stand a hair inside the box, so a wall along his side does not
        // catch him. Crates keep stopping his middle, as before: their push already places him
        // (CratePush.hpp, the original's distances).
        float side = Std.Max(0.0f, halfWidth - 0.01f);
        // The box's bottom stands 2 px over his feet (Decor::BlupiRect: Bottom = pos.Y + 60 - 2), so
        // floor at his own level (a lift's top a hair under the deck's) is no wall to it.
        float foot = MovementBodyBox(0,0,0,halfWidth).MinY;
        var pointSolid = (float qx, float qy, float qz) =>
        {
            return IsPointSolid(world, qx, qy + foot, qz, tempPassable, checkSubcellHorizontal) ||
                IsPointSolid(world, qx, qy + kHeadHeight, qz, tempPassable, checkSubcellHorizontal);
        };
        var faceSolid = (float cx, float cy, float cz, float fx, float fz, bool alongX) =>
        {
            if (pointSolid(cx, cy, cz))
            {
                return true;
            }
            if (halfWidth <= 0.0f)
            {
                return false;
            }
            var crates = g_crateCells;
            g_crateCells = null;
            bool solid = false;
            foreach (float o in (float[])[0.0f, -side, side])
            {
                solid = solid || pointSolid(alongX ? fx : fx + o, cy, alongX ? fz + o : fz);
            }
            g_crateCells = crates;
            return solid;
        };
        // His box's corners under his feet and, rising, over his head (OR-0017): the original
        // stands him while any of his 36 px box is over ground (Decor::BlupiIsGround tests the box's
        // width under his feet) and stops him under a ceiling the same way.
        // Under his feet a corner counts only over a top (solid there, free at the box's bottom 2 px
        // up): a block beside him, as tall as he is, is a wall to his face, not ground (a saw's cell
        // he jumps past).
        var footprintSolid = (float px, float py, float pz, bool ground) =>
        {
            if (halfWidth <= 0.0f)
            {
                return false;
            }
            foreach (float ox in (float[])[-side, side])
            {
                foreach (float oz in (float[])[-side, side])
                {
                    // The corners read a cell's own shape, as his face does (a saw's cell is solid
                    // only at its foot), not the whole cell as the middle's ground test does.
                    if (IsPointSolid(world, px + ox, py, pz + oz, tempPassable, true) &&
                        (!ground || !IsPointSolid(world, px + ox, py + 0.05f + foot, pz + oz, tempPassable, true)))
                    {
                        return true;
                    }
                }
            }
            return false;
        };
        result.X = startX;
        result.Y = startY;
        result.Z = startZ;

        // March step count: fine enough that the resolved landing position
        // stays within existing test tolerances (VerifyBlupiMovement's
        // tightest ground-precision check is 0.01 units -- 0.005 gives a 2x
        // margin), mirroring real TestPath()'s "test every pixel" spirit at
        // a real-unit step this engine has no reason to make as fine as the
        // literal 1/64-unit (real single-pixel) resolution.
        float distance = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        const float kMaxStep = 0.005f;
        int steps = Std.Max(1, (int)(MathF.Ceiling(distance / kMaxStep)));
        float stepDx = dx / (float)(steps);
        float stepDy = dy / (float)(steps);
        float stepDz = dz / (float)(steps);

        float clearX = startX, clearY = startY, clearZ = startZ;
        // Each axis marches to its OWN full distance independently within
        // this one shared loop -- it freezes the instant IT hits something,
        // but does not stop the other two axes (fixed 2026-07-23, see
        // ResolveMove's header comment: this used to `return` the whole
        // march the instant ANY single axis blocked, which meant Y's tiny
        // per-tick gravity `dy` -- reasserted every frame while standing on
        // solid ground, since a grounded landing zeroes m_velocityY and
        // gravity only gets one frame to re-accumulate before the next
        // landing -- blocked on literally the FIRST micro-step almost every
        // tick, discarding essentially all of that tick's horizontal `dx`/
        // `dz` too even though X/Z were never themselves blocked: an
        // observed ~19x walking-speed regression). Tested as 3 axis-isolated
        // queries (not a combined (candidateX,candidateY,candidateZ) point)
        // so each axis can use its own checkSubcell setting within the SAME
        // merged march (INFRA-005 follow-up, 2026-07-22) -- a single
        // combined query has no way to apply fine precision to X/Z while
        // staying coarse for Y at the same time. Known, accepted scope
        // narrowing: a true diagonal "corner-cut" through a gap that
        // neither axis alone would block (all 3 coordinates solid only in
        // combination) is no longer separately detected -- this engine's
        // point-based collision was already an approximation of the real
        // rect-sweep TestPath() here, and this specific edge case is not
        // known to matter for this project's (axis-aligned) world content.
        bool xBlocked = false, yBlocked = false, zBlocked = false;
        for (int i = 1; i <= steps && !(xBlocked && yBlocked && zBlocked); ++i)
        {
            if (!xBlocked)
            {
                float candidateX = startX + stepDx * (float)(i);
                float faceX = candidateX + (stepDx > 0.0f ? halfWidth : stepDx < 0.0f ? -halfWidth : 0.0f);
                if (faceSolid(candidateX, clearY, clearZ, faceX, clearZ, true))
                {
                    xBlocked = true;
                }
                else
                {
                    clearX = candidateX;
                }
            }
            if (!yBlocked)
            {
                float candidateY = startY + stepDy * (float)(i);
                using var stepFeet = new FeetScope(stepDy <= 0.0f ? clearY : -1.0e9f); // a floor for feet coming down only
                if (IsPointSolid(world, clearX, candidateY, clearZ, tempPassable, checkSubcellVertical) ||
                    (stepDy > 0.0f &&
                    IsPointSolid(world, clearX, candidateY + kHeadHeight, clearZ, tempPassable, checkSubcellVertical)) ||
                    footprintSolid(clearX, stepDy > 0.0f ? candidateY + kHeadHeight : candidateY, clearZ, stepDy <= 0.0f))
                {
                    yBlocked = true;
                }
                else
                {
                    clearY = candidateY;
                }
            }
            if (!zBlocked)
            {
                float candidateZ = startZ + stepDz * (float)(i);
                float faceZ = candidateZ + (stepDz > 0.0f ? halfWidth : stepDz < 0.0f ? -halfWidth : 0.0f);
                if (faceSolid(clearX, clearY, candidateZ, clearX, faceZ, false))
                {
                    zBlocked = true;
                }
                else
                {
                    clearZ = candidateZ;
                }
            }
        }
        // Rewind to the last confirmed-clear position per axis (mirrors real
        // TestPath()'s own out-param rewind) -- a diagonal move against a
        // wall still resolves the OTHER axis/axes that aren't actually
        // blocked (matches this engine's own pre-existing "slide along a
        // wall" behavior from the old per-axis TryMoveAxis calls).
        result.BlockedX = xBlocked;
        result.BlockedY = yBlocked;
        result.BlockedZ = zBlocked;
        result.X = clearX;
        result.Y = clearY;
        result.Z = clearZ;
        // onGround is always a ground-detection question, regardless of this
        // call's own checkSubcellVertical -- always coarse (see
        // IsPointSolid()'s own comment for why).
        using var feet = new FeetScope(result.Y);
        result.OnGround = IsPointSolid(world, result.X, result.Y - 0.05f, result.Z, tempPassable, false) ||
            footprintSolid(result.X, result.Y - 0.05f, result.Z, true);
        return result;
    }

    // Real Decor::BlupiAdjust() equivalent (INFRA-005, plan.md §7):
    // penetration recovery, called once at the top of Step() before any
    // movement is computed, mirroring the real call's own unconditional
    // "first thing every frame" placement (Decor.cpp:2745, right after
    // the ghost-mode early-return). No-op unless the current position is
    // already inside solid geometry. Real source pushes a RECT
    // (BlupiRect, shape varies per mode) out of solid geometry via 5
    // phases (down, right, left, right-again-with-a-DIFFERENT-vertical-
    // test-band, left-again) -- this engine's Blupi has always been a
    // collision POINT, not a rect (a deliberate, pre-existing scope
    // boundary, not newly introduced here), so the phase-2/3-vs-4/5
    // distinction (which only ever differed in which vertical band of
    // the RECT got tested) is meaningless for a dimensionless point --
    // collapses to 3 real distinct attempts (down, right, left), same
    // order, same real 2px-equivalent step size, same real 50-iteration
    // bound per phase, same real "silently give up and fall through to
    // the next phase regardless" semantics (no success/failure signal,
    // matching the real `void` return and its own `@warning` that
    // residual penetration is accepted, known, original-game behavior).
    private static void RecoverFromPenetration(World world, ref float x, ref float y, ref float z, bool tempPassable)
    {
        // The original's box (BlupiRect) runs from 2 px above his feet to 49 px above them (pos.Y +
        // 11 to + 58 of a 60 px Blupi), so feet resting on a floor, or a hair into it (a lift's
        // interpolated top), are not caught; the downward phase tests only its top edge: it frees
        // a head caught in a ceiling. Testing the feet themselves pushed a Blupi standing a hair
        // into a floor down 50 steps a frame, through solid walls (D55, 025's key tower).
        const float kBoxBottom = 2.0f / 64.0f;
        const float kBoxTop = 49.0f / 64.0f;
        bool BoxSolid(float px, float py, float pz) =>
            IsPointSolid(world, px, py + kBoxBottom, pz, tempPassable) ||
            IsPointSolid(world, px, py + kBoxTop, pz, tempPassable);
        if (!BoxSolid(x, y, z))
        {
            return;
        }
        // A 3D model can catch the head while his feet remain on a floor. The 2D
        // adjustment's downward phase then drove him through that floor (rare Jeep/palm
        // trap, owner 2026-11-08). Escape model overlap sideways in either horizontal
        // axis, preserving feet height. This leaves ordinary tile/ceiling recovery alone.
        float gridX=x+kWorldCenterX,gridZ=z+kWorldCenterZ;
        float fromX=x,fromY=y,fromZ=z;
        if (g_solidBoxes != null && g_solidBoxes.Exists(b =>
            b.Contains(gridX,fromY+kBoxBottom,gridZ) || b.Contains(gridX,fromY+kBoxTop,gridZ)))
        {
            float bestDistance=float.PositiveInfinity,bestX=x,bestY=y,bestZ=z;
            var tryPosition=(float nx, float ny, float nz) => {
                if (IsPointSolid(world,nx,ny+kBoxBottom,nz,tempPassable) ||
                    IsPointSolid(world,nx,ny+kBoxTop,nz,tempPassable)) return;
                float d=(nx-fromX)*(nx-fromX)+(ny-fromY)*(ny-fromY)+(nz-fromZ)*(nz-fromZ);
                if (d<bestDistance) { bestDistance=d;bestX=nx;bestY=ny;bestZ=nz; }
            };
            float floorY=y;
            int gx=(int)(MathF.Floor(gridX+.5f)),gy=(int)(MathF.Floor(y+kBoxBottom)),gz=(int)(MathF.Floor(gridZ+.5f));
            if (gx>=0 && gy>=0 && gz>=0 && gx<world.BlocksPerAxis && gy<world.BlocksPerAxis && gz<world.BlocksPerAxis &&
                BlockDefinitionRegistry.Instance.Get(world.GetBlock(gx,gy,gz).Type).CollisionMask==0xffff)
                floorY=gy+1.0f; // also rescue an already buried pose, up onto its solid floor
            float gap=1.0f/1024.0f;
            foreach (var b in g_solidBoxes)
            {
                if (!b.Contains(gridX,y+kBoxBottom,gridZ) && !b.Contains(gridX,y+kBoxTop,gridZ)) continue;
                foreach (float ny in (float[])[y,floorY])
                {
                    tryPosition(b.MinX-kWorldCenterX-gap,ny,z);
                    tryPosition(b.MaxX-kWorldCenterX+gap,ny,z);
                    tryPosition(x,ny,b.MinZ-kWorldCenterZ-gap);
                    tryPosition(x,ny,b.MaxZ-kWorldCenterZ+gap);
                }
            }
            x=bestX;y=bestY;z=bestZ;
            return; // an enclosed model never justifies tunnelling down through a floor
        }
        // Only the box's bottom in a floor whose top is within the step tolerance above it (riding a
        // lift up beside a ledge he presses against, its interpolated height a hair under the
        // ledge's top): he stands on that floor, as kStepLimit lets him step onto it walking. The
        // original's sideways phases shoved him off the ledge's far side instead (D56, 046).
        if (!IsPointSolid(world, x, y + kBoxTop, z, tempPassable))
        {
            float floorTop = MathF.Floor(y + kBoxBottom) + 1.0f;
            if (floorTop - y <= kStepLimit + kBoxBottom && !IsPointSolid(world, x, floorTop + kBoxBottom, z, tempPassable) &&
                !IsPointSolid(world, x, floorTop + kBoxTop, z, tempPassable))
            {
                y = floorTop;
                return;
            }
        }
        const float kStep = 2.0f / 64.0f; // real BlupiAdjust()'s 2px step, converted at 64px/block
        const int kMaxIterations = 50; // real BlupiAdjust()'s own bound, every phase
        // Real phase order: down (the box's top edge), right, left, right-again, left-again (the
        // last 2 only differ from the first 2 by which RECT vertical band they test --
        // meaningless for a point, see this function's own header comment) -- collapses to 3 real
        // distinct attempts.
        for (int i = 0; i < kMaxIterations && IsPointSolid(world, x, y + kBoxTop, z, tempPassable); ++i)
        {
            y -= kStep;
        }
        for (int i = 0; i < kMaxIterations && BoxSolid(x, y, z); ++i)
        {
            x += kStep;
        }
        for (int i = 0; i < kMaxIterations && BoxSolid(x, y, z); ++i)
        {
            x -= kStep;
        }
        // Real source silently accepts residual penetration if all 5 (here:
        // 3) phases exhaust their bound without clearing -- no success/
        // failure signal, matching the real `void` return exactly.
    }

    // Real Decor::IsNormalJump() headroom probe (see kJumpSpeedPowered's
    // own comment): checks the 2 grid cells directly above Blupi's
    // current standing height for solid blocks. Real source offsets the
    // probe 15px toward Blupi's current facing direction to pick
    // between 2 adjacent columns near a tile boundary -- simplified
    // here to a single column (this engine's own current position,
    // already grid-snapped), same "single stance, not multi-candidate"
    // simplification already used for TryActivateSwitch/the bridge
    // trigger scan, not a transcription gap.
    // A cell blocks the headroom as Decor::IsPassIcon has it: any quarter of its collision mask
    // set (a crate's cell too); wind, bars, lava, lightning and every other empty-mask tile
    // leave it clear, and a vanishing saucer (324) while it is gone (BD-0030; it counted
    // every tile that was not plain decor).
    private bool HasJumpHeadroom(World world, bool tempPassable = false)
    {
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        int gx = ClampGrid((int)(Std.Lround(m_x + kWorldCenterX)), blocksPerAxis);
        int gz = ClampGrid((int)(Std.Lround(m_z + kWorldCenterZ)), blocksPerAxis);
        // "One tile above Blupi's center, probes two stacked tiles overhead"
        // -- the 2 grid cells directly above his current standing height.
        int gy0 = (int)(Std.Lround(m_y)) + 1;
        for (int gy = gy0; gy < gy0 + 2; ++gy)
        {
            if (gy < 0 || gy >= blocksPerAxis)
            {
                continue; // off the top of the world -- open sky, not blocked
            }
            if (IsCrateCell(gx, gy, gz))
            {
                return false;
            }
            var block = world.GetBlock((ushort)(gx), (ushort)(gy),
                (ushort)(gz));
            if (block.IsAir || (tempPassable && block.Type == BlockTypes.Temp))
            {
                continue;
            }
            if (BlockDefinitionRegistry.Instance.Get(block.Type).CollisionMask != 0)
            {
                return false;
            }
        }
        return true;
    }

    private static BarreCellType GetBarreCellType(World world, int gx, int gy, int gz)
    {
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        if (gx < 0 || gx >= blocksPerAxis || gy < 0 || gy >= blocksPerAxis || gz < 0 || gz >= blocksPerAxis)
        {
            return BarreCellType.None;
        }
        var icon = world.GetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz))
            .Type;
        if (!BlockTypes.IsBarre(icon))
        {
            return BarreCellType.None;
        }
        // The original's `!IsPassIcon` of the tile under the bar (Decor::GetTypeBarre,
        // Decor.cpp:7180-7183): a landing only where that tile's quarter mask is not empty. Wind,
        // water, a drip or a teleporter's pillar under a bar let him hang from it, as the original's
        // 113 hangs its bars over the wind of a fan (BD-0057; IsSolidAt's coarse "not air" read the
        // wind as a floor). A crate under it stays a floor, as in Blupi's collision.
        bool belowSolid = false;
        if (gy > 0)
        {
            var below = world.GetBlock((ushort)(gx), (ushort)(gy - 1),
                (ushort)(gz));
            belowSolid = IsCrateCell(gx, gy - 1, gz) ||
                (!below.IsAir && BlockDefinitionRegistry.Instance.Get(below.Type).CollisionMask != 0);
        }
        return belowSolid ? BarreCellType.LandingAvailable : BarreCellType.Hanging;
    }

    // Puts him on the row of the bar cell (gx, gz) he hangs in (BarRows.hpp): on its centre line,
    // facing along it, the end nearest his yaw; in a field only m_hangFacingYaw follows his yaw.
    private void KeepOnBarRow(World world, int gx, int gy, int gz)
    {
        var bar = (int x, int z) =>
        {
            return GetBarreCellType(world, x, gy, z) != BarreCellType.None;
        };
        BarRow row = ClassifyBarRow(bar(gx - 1, gz) || bar(gx + 1, gz), bar(gx, gz - 1) || bar(gx, gz + 1));
        // GetYaw()'s forward is (sin yaw, 0, -cos yaw): +X at pi/2, -X at -pi/2, +Z at pi, -Z at 0.
        const float kPi = 3.14159265358979f;
        if (row == BarRow.AlongX)
        {
            m_z = (float)(gz - kWorldCenterZ);
            m_hangFacingYaw = MathF.Sin(m_yaw) >= 0.0f ? kPi / 2.0f : -kPi / 2.0f;
        }
        else if (row == BarRow.AlongZ)
        {
            m_x = (float)(gx - kWorldCenterX);
            m_hangFacingYaw = -MathF.Cos(m_yaw) >= 0.0f ? kPi : 0.0f;
        }
        else
        {
            m_hangFacingYaw = m_yaw;
        }
    }

    // Enters the crusher-squash state (real m_blupiEcrase=true): zeroes
    // velocity, starts the kEcraseDuration recovery countdown. A no-op
    // (returns false) if already squashed, matching the real
    // `!m_blupiEcrase` re-trigger guard -- lets the caller play the
    // real entry sound (channel 70) only on an actual new trigger, not
    // every frame Blupi stands on an active crusher. Step() handles the
    // countdown and auto-clears it; IsEcrased() reflects the current
    // state either way.
    public bool TriggerCrush()
    {
        if (m_ecrase)
        {
            return false;
        }
        m_ecrase = true;
        m_ecraseTimer = 0.0f;
        m_timeShield = kSecretPowerMax; // Decor.cpp:5572
        m_velocityY = 0.0f;
        // The squash ends every mount and state but Invert (Decor.cpp:5556-5573): a vehicle is
        // lost (no ObjectStart puts it back), the balloon, swim, surf, the bar, the secret powers.
        m_vehicleMode = VehicleMode.None;
        m_vehicleSpeed = 0.0f;
        m_balloon = false;
        m_nage = false;
        m_surf = false;
        m_suspended = false;
        m_jumpAieArmed = false;
        m_secretPower = SecretPower.None;
        m_secretPowerTimer = 0.0f;
        return true;
    }

    // Enters the balloon status (real m_blupiBalloon=true): zeroes
    // velocity, starts the kBalloonDuration recovery countdown. A
    // no-op (returns false) while already ballooned, matching the real
    // `!m_blupiBalloon` re-trigger guard in the wasp contact check --
    // lets the caller play the real entry sound (channel 40) only on
    // an actual new trigger. Step() freezes vertical motion entirely
    // while ballooned (see kBalloonDuration's own comment -- real
    // source's fall-trigger check, Decor.cpp:2823, is itself gated on
    // `!m_blupiBalloon`, so Blupi genuinely never resumes falling until
    // the status ends, not a slow float) and auto-clears it on timeout.
    public bool TriggerBalloon()
    {
        if (m_balloon)
        {
            return false;
        }
        m_balloon = true;
        m_balloonTimer = 0.0f;
        m_timeShield = kSecretPowerMax; // Decor.cpp:5850
        m_velocityY = 0.0f;
        m_balloonHorizontalSpeed = 0.0f;
        // Real trigger (Decor.cpp:5826-5849) force-exits any vehicle mode
        // (`ByeByeHelico()` + m_blupiHelico/Over/Jeep/Tank/Skate all set
        // false) the instant Blupi is stung -- needed here so the balloon
        // branch's own horizontal-drift momentum in Step() takes over
        // immediately instead of the vehicle's own ramp system still
        // holding priority via IsInVehicle().
        m_vehicleMode = VehicleMode.None;
        m_vehicleSpeed = 0.0f;
        // The sting also ends any secret power (Decor.cpp:5845-5847: Shield, Power, Cloud, Hide).
        m_secretPower = SecretPower.None;
        m_secretPowerTimer = 0.0f;
        return true;
    }

    // Pops the balloon early (real behavior when a type 3/16/96/97
    // hazard is touched while ballooned, Decor.cpp:5766-5781): clears
    // the status immediately (same real recovery sound, channel 41, as
    // a natural timeout -- both are observable via the same
    // before/after IsBallooned() comparison, no separate signal
    // needed) and forces Blupi briefly airborne (real m_blupiAir=true)
    // instead of the hazard killing him. A no-op if not currently
    // ballooned.
    public void PopBalloon()
    {
        if (!m_balloon)
        {
            return;
        }
        m_balloon = false;
        m_balloonTimer = 0.0f;
        m_timeShield = 0; // Decor.cpp:5771: an invert running with it ends too
        m_onGround = false; // real m_blupiAir = true
    }

    // Secret powers (plan.md E3D-MIG-170/172/173/174, see the
    // GalaxyEggbert::Def::SecretPower enum's own comment). Each Trigger*() applies the real
    // exact OTHER-BUFF gate for that pickup (checked directly against
    // Decor.cpp) and, if it passes, grants that power (resetting the
    // shared gauge to kSecretPowerMax, overwriting whatever was active
    // before -- matches the real source's own asymmetric gates, which
    // don't uniformly check every other buff). Returns false (no-op) if
    // the gate fails, so the caller only plays the real grant sound on
    // an actual new trigger, same idiom as every other Trigger*() here.
    // Real vehicle-mode clauses (Power/Cloud/Hide only -- Shield has
    // none, confirmed directly) are enforced by the CALLER instead
    // (`GalaxyEggbertGame.cpp`'s `canGrantPower/Cloud/Hide`, fixed
    // 2026-07-16), not inside these methods, since this class has no
    // vehicle-mode access of its own. The real 2-stage "busy" animation
    // + delay before Power(Sucette)/Hide(Drink)/Cloud(Charge) actually
    // activate (32/36/64 ticks) IS modeled -- see TriggerPickupFreeze()
    // below -- these methods themselves still grant instantly, matching
    // real source's own Charge (no deferral) and being called from the
    // deferred completion point for Sucette/Drink.
    public bool TriggerShield()
    {
        if (m_secretPower == SecretPower.Shield || m_secretPower == SecretPower.Hide ||
            m_secretPower == SecretPower.Power)
        {
            return false;
        }
        m_secretPower = SecretPower.Shield;
        m_timeShield = kSecretPowerMax;
        m_secretPowerTimer = 0.0f;
        return true;
    }

    // real gate: not already Shield/Hide/Power
    public bool TriggerPower()
    {
        if (m_secretPower == SecretPower.Shield)
        {
            return false;
        }
        m_secretPower = SecretPower.Power;
        m_timeShield = kSecretPowerMax;
        m_secretPowerTimer = 0.0f;
        return true;
    }

    // real gate: not already Shield
    public bool TriggerCloud()
    {
        if (m_secretPower != SecretPower.None)
        {
            return false;
        }
        m_secretPower = SecretPower.Cloud;
        m_timeShield = kSecretPowerMax;
        m_secretPowerTimer = 0.0f;
        return true;
    }

    // real gate: not already ANY power (loosest/most defensive)
    public bool TriggerHide()
    {
        if (m_secretPower == SecretPower.Shield || m_secretPower == SecretPower.Cloud)
        {
            return false;
        }
        m_secretPower = SecretPower.Hide;
        m_timeShield = kSecretPowerMax;
        m_secretPowerTimer = 0.0f;
        return true;
    }

    // Invert/Mirror (plan.md PICKUP-011, see kInvertMax's own comment).
    // Gate: not while Hide (Decor.cpp:6040) -- independent of Shield/Power/Cloud/vehicles, and
    // taken again while inverted, which restarts it (BD-0025).
    public bool TriggerInvert()
    {
        // Already inverted, another invert is taken all the same and starts it again (the
        // original's gate is only `!m_blupiHide`, Decor.cpp:6040; BD-0025).
        if (m_secretPower == SecretPower.Hide)
        {
            return false;
        }
        m_invert = true;
        m_timeShield = kInvertMax; // Decor.cpp:6044: a power running with it starts again too
        m_invertTimer = 0.0f;
        return true;
    }

    // Vehicle mounts (plan.md E3D-MIG-171, see VehicleMode's own
    // comment). Real gate: blocked while already riding ANY other
    // vehicle, Nage/Surf, Suspended, or Balloon/Ecrase (fixed 2026-07-16
    // -- Balloon/Ecrase were missing from this gate entirely; this
    // comment previously claimed "Ecrase already blocks separately via
    // its own state elsewhere", which was never actually true) -- NOT
    // gated on Shield/Power (real note: "none of them check Shield
    // or Power"). Zeroes horizontal velocity and silently cancels
    // Cloud/Hide if active (matching the real "if Cloud or Hide was
    // active it is silently cancelled" -- Shield/Power are left
    // untouched). A no-op (returns false) if the gate fails, same
    // idiom as every other Trigger*() here. inNage/inSurf are passed in
    // by the caller (this class doesn't call itself recursively to
    // check its own water state).
    public bool TriggerMount(VehicleMode mode, bool inNage, bool inSurf)
    {
        // Real gate also excludes Balloon/Ecrase (Decor.cpp:5649/5669/5687: !m_blupiBalloon &&
        // !m_blupiEcrase), found missing here 2026-07-16 -- this method's own header comment
        // claimed "Ecrase already blocks separately via its own state elsewhere", which was never
        // actually true (no other check anywhere blocks mounting while squashed/ballooned).
        if (IsInVehicle() || inNage || inSurf || m_suspended || m_balloon || m_ecrase)
        {
            return false;
        }
        m_vehicleMode = mode;
        m_vehicleSpeed = 0.0f;
        if (m_secretPower == SecretPower.Cloud || m_secretPower == SecretPower.Hide)
        {
            m_secretPower = SecretPower.None;
            m_secretPowerTimer = 0.0f;
        }
        return true;
    }

    // Voluntary dismount (real: action-button while riding, no fixed
    // duration otherwise). A no-op if not currently in a vehicle.
    // Zeroes horizontal velocity; the caller is responsible for
    // spawning the vehicle pickup back into the world at Blupi's
    // position (matching the real "deposits vehicle pickup back into
    // the world" behavior) and playing any dismount sound -- this
    // class has no access to WorldRuntime/MobileObjSpec.
    public void TriggerDismount()
    {
        if (!IsInVehicle())
        {
            return;
        }
        m_vehicleMode = VehicleMode.None;
        m_vehicleSpeed = 0.0f;
    }

    // The typed cheats' direct effects on him (Decor::CheatAction, Decor.cpp:1774-2095;
    // OR-0007). CheatVehicle: funskate, givecopter, jeepdrive, drivetank, iovercraft -- he is
    // in that vehicle at once, any other one gone, out of the water and the hanging (the jeep
    // and the tank also end the Cloud and Hide). CheatShield: roundshield -- the shield, any
    // other power gone. CheatClearForAction: quicklollypop, powercharge, hidedrink -- no
    // vehicle, no power, before the Sucette/Charge/Drink clip (TriggerPickupFreeze) gives one.
    public void CheatVehicle(VehicleMode mode, World? world = null)
    {
        // A vehicle replaces Ghost; otherwise GhostStep wins over the new vehicle
        // and only the chase camera reacts while helicopter controls do nothing.
        if (world != null) DisableGhost(world);
        else m_ghost = false;
        m_vehicleMode = mode;
        m_vehicleSpeed = 0.0f;
        m_nage = false;
        m_surf = false;
        m_suspended = false;
        if ((mode == VehicleMode.Jeep || mode == VehicleMode.Tank) &&
            (m_secretPower == SecretPower.Cloud ||
            m_secretPower == SecretPower.Hide))
        {
            m_secretPower = SecretPower.None;
            m_secretPowerTimer = 0.0f;
        }
    }

    public void CheatShield()
    {
        m_secretPower = SecretPower.Shield;
        m_timeShield = kSecretPowerMax;
        m_secretPowerTimer = 0.0f;
    }

    public void CheatClearForAction()
    {
        m_vehicleMode = VehicleMode.None;
        m_vehicleSpeed = 0.0f;
        m_secretPower = SecretPower.None;
        m_secretPowerTimer = 0.0f;
        m_jumpAieArmed = false;
    }

    // Ghost mode (plan.md BLUPI-111), real trigger confirmed by the
    // user (2026-07-14): activated by typing "ghost" during Play, via
    // a real SECOND cheat-entry method (`InputPad.cpp:686-753`)
    // distinct from the numbered on-screen cheat menu -- see
    // `InputPad::UpdateTypedGhostCheat()`'s own comment. Real
    // `Decor::CheatAction()`'s Ghost branch is an unconditional
    // toggle (`Decor.cpp:2046-2070`): turning ON clears every other
    // vehicle/movement mode and zeroes vertical velocity; turning OFF
    // only succeeds if Blupi's CURRENT position isn't inside solid
    // geometry (`!DecorDetect(BlupiRect(m_blupiPos))`,
    // `Decor.cpp:2065`) -- otherwise the toggle-off is silently
    // rejected (stays ghosted) rather than stranding him inside a
    // wall. Returns the new ghost state (so the caller can play a
    // toggle sound only on an actual state change, same idiom as
    // every other Trigger*() here, even though this one isn't gated
    // on anything when turning on).
    public bool ToggleGhost(World world)
    {
        if (!m_ghost)
        {
            m_ghost = true;
            m_nage = m_surf = false; // Decor.cpp:2054-2055
            m_inWind = false;
            m_vehicleMode = VehicleMode.None;
            m_vehicleSpeed = 0.0f;
            m_suspended = false;
            m_velocityY = 0.0f;
            return m_ghost;
        }

        // Toggle-off gate: real `!DecorDetect(BlupiRect(m_blupiPos))`
        // (Decor.cpp:2065) -- silently rejected if the current position
        // is inside solid geometry, rather than stranding Blupi mid-wall.
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        int gx = ClampGrid((int)(Std.Lround(m_x + kWorldCenterX)), blocksPerAxis);
        int gy = ClampGrid((int)(Std.Lround(m_y)), blocksPerAxis);
        int gz = ClampGrid((int)(Std.Lround(m_z + kWorldCenterZ)), blocksPerAxis);
        if (!IsSolidAt(world, gx, gy, gz))
        {
            m_ghost = false;
        }
        return m_ghost;
    }

    public void DisableGhost(World world)
    {
        if (!m_ghost) return;
        // Fairplay must end Ghost even inside a wall. Return to the last valid
        // position in that case, rather than leaving a collidable body in masonry.
        if (!IsClearAt(world,m_x,m_y,m_z,false))
            SetPosition(GetValidX(),GetValidY(),GetValidZ());
        m_ghost = false;
        m_velocityY = 0;
        SettleOnGround(world);
    }

    public void DisablePersistentCheats(World world)
    {
        m_cheatSuperBlupi = false;
        DisableGhost(world);
    }

    // Launches Blupi upward off a spring tile (real gate: grounded and
    // not already airborne -- swimming/surfing/suspended don't exist in
    // this engine, so only `m_onGround` remains relevant). A no-op
    // (returns false) while airborne, matching the real `!m_blupiAir`
    // guard -- lets the caller only play the real bounce sound (channel
    // 41) on an actual new trigger, not every frame Blupi stands on a
    // spring. jumpHeld selects which of the two real magnitudes applies
    // (see kSpringBounceHeld/kSpringBounceNotHeld above).
    public bool TriggerSpringBounce(bool jumpHeld)
    {
        if (!m_onGround)
        {
            return false;
        }
        // Decor.cpp:2900-2907: -25 / -19 with Jump held, -16 / -10 without, the Power's first.
        bool powered = m_secretPower == SecretPower.Power;
        m_velocityY = jumpHeld ? (powered ? kSpringBounceHeldPowered : kSpringBounceHeld)
            : (powered ? kSpringBounceNotHeldPowered : kSpringBounceNotHeld);
        m_onGround = false;
        return true;
    }

    // Enters the teleport-transit state (plan.md E3D-MIG-147, real
    // `GalaxyEggbert::Def::BlupiAction::Teleporte`: `m_blupiVitesseX/Y=0`,
    // `m_blupiFocus=false`) -- freezes Blupi completely (no movement/
    // turning/jump/gravity at all, see Step()) for kTeleportDuration
    // seconds. Real gate: grounded and not already in transit
    // (`!m_blupiAir`), not ballooned/squashed (`!m_blupiBalloon &&
    // !m_blupiEcrase`), and not in any vehicle mount (`!m_blupiHelico/
    // Over/Jeep/Tank/Skate`, Decor.cpp:5593-5594 -- added 2026-07-16;
    // this comment previously claimed vehicles weren't modeled, which
    // stopped being true once VehicleMode was added). A no-op (returns
    // false) if any of those aren't met, matching the same idempotent-
    // re-trigger shape
    // as TriggerCrush()/TriggerBalloon()/TriggerSpringBounce() -- lets
    // the caller play the real entry sound (channel 71) only on an
    // actual new trigger. `icon` (330-333) is remembered so the caller
    // can look up the paired destination via
    // WorldRuntime::FindTeleportDestination() once IsTeleporting()
    // naturally clears (a before/after comparison across Step(), same
    // pattern already used for the balloon/crusher recovery sounds).
    public bool TriggerTeleport(ushort icon)
    {
        // Real gate also excludes every vehicle mount (Decor.cpp:5593-5594:
        // !m_blupiHelico/Over/Jeep/Tank/Skate) -- this class's own comment
        // above once said "vehicles aren't modeled, so those clauses don't
        // apply", which stopped being true once VehicleMode was added; fixed
        // 2026-07-16 alongside the same gap in the Sucette/Drink/Charge
        // pickup gates (GalaxyEggbertGame.cpp).
        if (m_teleporting || !m_onGround || m_balloon || m_ecrase || m_vehicleMode != VehicleMode.None)
        {
            return false;
        }
        m_teleporting = true;
        m_teleportTimer = kTeleportDuration;
        m_teleportIcon = icon;
        m_velocityY = 0.0f;
        return true;
    }

    // Real "Bye" farewell freeze (see kByeDuration's own comment above) --
    // a no-op (returns false) if any other freeze is already active,
    // matching the same idempotent-re-trigger shape as TriggerTeleport().
    // The caller (only site: world-select portal contact) is expected to
    // call SetYaw() right after a successful trigger to face the camera,
    // and to detect natural completion the same before/after-Step() way
    // teleport completion is detected (IsBye() was true, now false).
    public bool TriggerBye()
    {
        if (m_bye || m_teleporting || m_deathLocked || m_deathLossVoyageActive || m_pickupFrozen ||
            m_balloon || m_ecrase)
        {
            return false;
        }
        m_bye = true;
        m_byeTimer = kByeDuration;
        m_velocityY = 0.0f;
        return true;
    }

    // Generic one-shot action-animation freeze (plan.md BLUPI-073/076,
    // found 2026-07-18) shared by Switch/TakeDynamite/PutDynamite --
    // same idempotent-re-trigger/freeze/auto-resume shape as
    // TriggerBye(), parameterised on which AnimState + real duration to
    // play since these 3 states never overlap in practice (one action
    // button per frame). The caller detects natural completion the same
    // before/after-Step() way teleport/Bye completion is detected.
    public bool TriggerOneShotAnim(AnimState state, float durationSeconds)
    {
        if (m_oneShotAnimActive || m_bye || m_teleporting || m_deathLocked || m_deathLossVoyageActive ||
            m_pickupFrozen || m_balloon || m_ecrase)
        {
            return false;
        }
        m_oneShotAnimActive = true;
        m_oneShotAnimTimer = durationSeconds;
        m_oneShotAnimState = state;
        m_velocityY = 0.0f;
        return true;
    }

    // 10 px a tick

    // Real Mockery/Mockeryi/Mockeryp (see the AnimState enum's own
    // comment) -- deliberately NOT a freeze, unlike every TriggerX()
    // above: real source never drops `m_blupiFocus` for these, so
    // Step() below cancels it the instant `moving` becomes true (the
    // caller doesn't need to do anything special to interrupt it). A
    // no-op (returns false) while any real freeze is active, already
    // mocking, or still on cooldown (`IsMockeryCooldownElapsed()`).
    // Step() calls it for a taunt armed by the caller (ArmOuf with the
    // answer of InteractionSystem::MockeryDetect, every frame) when he
    // stands idle within kMockeryWithin; the cooldown starts at the
    // taunt's sound (kMockeryCooldown's comment).
    // Both his feet on the ground, 11 px either side of his middle along his facing (the
    // original's two 2 px probes at 18-20 and 40-42 px of his 60, Decor.cpp:4797-4806): the
    // dynamite and the decoy go down only so (BD-0051).
    public bool BothFeetOnGround(World world, bool tempPassable)
    {
        // The crates count as ground, as the original's DecorDetect does (it tests them too).
        using var crateCells = new CrateCellsScope(m_crateCells, m_solidBoxes, m_terrainAnimationPhase);
        const float kFootOffset = 11.0f / 64.0f;
        float fx = MathF.Sin(m_yaw) * kFootOffset;
        float fz = -MathF.Cos(m_yaw) * kFootOffset;
        using var feet = new FeetScope(m_y);
        return m_onGround && IsPointSolid(world, m_x + fx, m_y - 0.05f, m_z + fz, tempPassable, false) &&
            IsPointSolid(world, m_x - fx, m_y - 0.05f, m_z - fz, tempPassable, false);
    }

    public bool TriggerMockery(AnimState variant)
    {
        // Real gate is implicitly satisfied by the caller only calling this
        // while GetAnimState()==Stop (every vehicle/swim/surf/hide/ecrase/
        // balloon mode already has its OWN AnimState taking precedence over
        // Stop in UpdateAnim(), so a real Stop reading already means "none
        // of those modes are active" -- no extra checks needed here beyond
        // the freezes/already-mocking/cooldown guards below).
        if (m_mockeryActive || !IsMockeryCooldownElapsed() || m_bye || m_oneShotAnimActive || m_teleporting ||
            m_deathLocked || m_deathLossVoyageActive || m_pickupFrozen)
        {
            return false;
        }
        m_mockeryActive = true;
        m_mockeryVariant = variant;
        m_mockeryElapsed = 0.0f;
        m_mockeryStarted = true;
        switch (variant)
        {
            case AnimState.Mockery:  m_mockeryTimer = kMockeryDuration;  break;
            case AnimState.Mockeryi: m_mockeryTimer = kMockeryiDuration; break;
            case AnimState.Mockeryp:
            default:                  m_mockeryTimer = kMockerypDuration; break;
        }
        return true;
    }

    // No-op (returns false) if already locked -- matches the idempotent-re-trigger shape of
    // every other Trigger*() here. shouldRespawn is the real `m_blupiRestart` flag for this
    // specific cause (false only for Fan/generic-hazard-contact -- see the plan's own
    // Decor.cpp:5458-5472/5782-5815 citation; true for every other real cause).
    public bool TriggerDeathLock(DeathCause cause, bool shouldRespawn)
    {
        if (m_deathLocked || m_deathLossVoyageActive)
        {
            return false;
        }
        // Real Decor.cpp:6374-6392 duration table (Config::ScaleTime(N), N in real ticks at this
        // build's 20Hz reference rate -- /20.0f to seconds, same conversion used throughout this
        // session).
        ReadOnlySpan<float> kDeathLockTicks = [
            70.0f, // Clear1
            100.0f, // Clear2
            70.0f, // Clear3
            110.0f, // Clear4
            100.0f, // Glu
            90.0f, // Drown
            ];
        // Real BlupiDead() unconditionally overwrites whatever action was active (Decor.cpp:
        // 6547-6614) -- a death always cancels a pending pickup freeze outright, the same
        // "always wins" precedence Step() already gives the death lock over pickup-freeze below.
        m_pickupFrozen = false;
        m_pickupFreezeTimer = 0.0f;
        m_pickupFreezeResolvedPending = false;
        // Real BlupiDead() (Decor.cpp:6547-6614) ALSO unconditionally clears vehicle mount/
        // Balloon/Ecrase/every secret power/Invert/Nage/Surf/Suspend/Ghost (found 2026-07-16 while
        // researching the large-creature ObjectType54 contact, which has its own manual
        // equivalent of this same reset because it bypasses BlupiDead() -- see
        // InteractionSystem.cpp's own comment). This engine's death-lock previously left every
        // one of these completely untouched across death/respawn -- a real, significant gap, not
        // just the narrow single-mechanic gates fixed earlier this session. Unlike voluntary/
        // spring-forced dismount, real BlupiDead() does NOT redeposit the vehicle pickup back into
        // the world (no such ObjectStart call in it) -- dying with one mounted just loses it, so
        // this class does nothing world-facing here, matching that (this class has no world
        // access regardless).
        m_vehicleMode = VehicleMode.None;
        m_vehicleSpeed = 0.0f;
        m_balloon = false;
        m_ecrase = false;
        m_secretPower = SecretPower.None;
        m_secretPowerTimer = 0.0f;
        m_invert = false;
        m_invertTimer = 0.0f;
        m_timeShield = 0;
        m_nage = false;
        m_surf = false;
        m_waterExitJump = false;
        m_reactionTimer = 0.0f;
        m_oufArmed = AnimState.Stop;
        m_jumpAieArmed = false;
        m_suspended = false;
        m_ghost = false;
        m_deathLocked = true;
        m_deathLockTimer = kDeathLockTicks[(int)(cause)] / 20.0f;
        m_deathLockShouldRespawn = shouldRespawn;
        m_deathCause = cause;
        m_velocityY = 0.0f;
        return true;
    }

    // No-op (returns false) if already frozen (pickup or death) -- matches every other
    // Trigger*() here. A death-lock started while pickup-frozen always wins (real BlupiDead()
    // unconditionally overwrites whatever action was active) -- TriggerDeathLock() cancels any
    // pending pickup freeze outright, see its own .cpp implementation.
    public bool TriggerPickupFreeze(PickupFreezeKind kind)
    {
        if (m_pickupFrozen || m_deathLocked || m_deathLossVoyageActive)
        {
            return false;
        }
        // Real Decor.cpp:6025-6087's own 3 independent durations (Config::ScaleTime(N)) -- /20.0f
        // to seconds, same conversion used throughout this session.
        ReadOnlySpan<float> kPickupFreezeTicks = [
            32.0f, // Sucette
            36.0f, // Drink
            64.0f, // Charge
            ];
        m_pickupFrozen = true;
        m_pickupFreezeTimer = kPickupFreezeTicks[(int)(kind)] / 20.0f;
        m_pickupFreezeKind = kind;
        m_velocityY = 0.0f;
        return true;
    }

    // True exactly once, the frame the freeze elapses. outKind echoes the value passed into
    // TriggerPickupFreeze().
    public bool ConsumePickupFreezeResolved(out PickupFreezeKind outKind)
    {
        outKind = m_pickupFreezeKind;
        if (!m_pickupFreezeResolvedPending)
        {
            return false;
        }
        m_pickupFreezeResolvedPending = false;
        return true;
    }

    // True exactly once, the frame the lock (part 1) elapses and the life-loss-Voyage window
    // (part 2) begins. outShouldRespawn echoes the value passed into TriggerDeathLock().
    public bool ConsumeDeathLockResolved(ref bool outShouldRespawn)
    {
        if (!m_deathLockResolvedPending)
        {
            return false;
        }
        m_deathLockResolvedPending = false;
        outShouldRespawn = m_deathLockShouldRespawn;
        return true;
    }

    // Real 10-slot safe-position FIFO respawn (plan.md E3D-MIG-067,
    // `Decor::BlupiAddFifo`/`m_blupiValidPos`, verified directly
    // against Decor.cpp:6467-6478/6654-6673). Call once per frame
    // (after Step()) with the caller's own "not on/under any
    // recognized hazard" determination (`externallySafe`) -- this
    // class only knows its own grounded/balloon/ecrase state, not
    // terrain hazard tile types (checked via GetGroundBlockType() by
    // the caller) or teleporter-trigger occupancy
    // (GetBlockTypeAbove()), with the rest of the real gate: shield, Hide,
    // the ledge, a lift, a clay bridge, the trajectories
    // (InteractionSystem::IsTrajectoryCell; BD-0048). Updates the tracked valid respawn position to
    // the FIFO's OLDEST entry BEFORE pushing the current position
    // (matching the real source's exact order, giving roughly the
    // same "don't respawn exactly where you died" buffer), deduping
    // consecutive identical positions the same way the real FIFO does
    // (extended to all 3 axes here, since real mobile-eggbert's own
    // 2-axis dedup is a direct consequence of it having no Z axis at
    // all, not a deliberate 2-of-3 choice for a 3D engine).
    public void UpdateSafePosition(bool externallySafe)
    {
        if (!(m_onGround && !m_balloon && !m_ecrase && externallySafe))
        {
            return;
        }
        // Real order (Decor.cpp:6474-6477): m_blupiValidPos is set to the
        // FIFO's oldest entry BEFORE the current position is pushed, not
        // after -- this is what gives the "don't respawn exactly where
        // you died" buffer, since the just-computed valid position always
        // lags at least one FIFO slot behind wherever Blupi currently is.
        if (m_safeFifoCount > 0)
        {
            m_validX = m_safeFifo[0][0];
            m_validY = m_safeFifo[0][1];
            m_validZ = m_safeFifo[0][2];
        }
        bool isDuplicate = m_safeFifoCount > 0 &&
            m_safeFifo[m_safeFifoCount - 1][0] == m_x &&
            m_safeFifo[m_safeFifoCount - 1][1] == m_y &&
            m_safeFifo[m_safeFifoCount - 1][2] == m_z;
        if (isDuplicate)
        {
            return;
        }
        if (m_safeFifoCount < kSafeFifoCapacity)
        {
            m_safeFifo[(int)(m_safeFifoCount)] = new(m_x, m_y, m_z);
            ++m_safeFifoCount;
        }
        else
        {
            for (int i = 0; i < kSafeFifoCapacity - 1; ++i)
            {
                m_safeFifo[(int)(i)] = m_safeFifo[(int)(i) + 1];
            }
            m_safeFifo[kSafeFifoCapacity - 1] = new(m_x, m_y, m_z);
        }
    }

    public bool IsTouchingSawBlade(World world, float previousFeetY)
    {
        // Only the upper half of the recovered disk is visible, its flat cut at
        // the cell bottom. The hidden lower half never participates in contact.
        float footRadius=11.0f/64.0f, radius=.466f, thickness=.20f;
        float x=m_x+kWorldCenterX,z=m_z+kWorldCenterZ;
        int n=world.BlocksPerAxis;
        for (int gx=Std.Max(0,(int)(MathF.Floor(x-.7f))); gx<=Std.Min(n-1,(int)(MathF.Ceiling(x+.7f))); ++gx)
            for (int gz=Std.Max(0,(int)(MathF.Floor(z-.7f))); gz<=Std.Min(n-1,(int)(MathF.Ceiling(z+.7f))); ++gz)
            for (int gy=Std.Max(0,(int)(MathF.Floor(Std.Min(previousFeetY,m_y)))-1);
        gy<=Std.Min(n-1,(int)(MathF.Floor(Std.Max(previousFeetY,m_y)+kHeadHeight))); ++gy)
        {
            if (BlockDefinitionRegistry.Instance.Get(world.GetBlock(gx,gy,gz).Type).Hazard != BlockHazardKind.Saw) continue;
            bool turned = IsPlateRotated(world,gx,gy,gz) !=
                (ObjectQuarterTurns(world,gx,gy,gz)%2 != 0);
            float along=Std.Max(0.0f,MathF.Abs(turned ? z-gz : x-gx)-footRadius);
            float across=MathF.Abs(turned ? x-gx : z-gz);
            if (along>radius || across>thickness+footRadius) continue;
            float halfHeight=MathF.Sqrt(radius*radius-along*along);
            float bladeBottom=(float)(gy), bladeTop=gy+halfHeight;
            if (m_y<=bladeTop && Std.Max(m_y,previousFeetY)+kHeadHeight>bladeBottom+.0001f)
                return true;
        }
        return false;
    }

    public bool IsTouchingLava(World world)
    {
        // The body footprint, including its edge when stepping off a bank. A high jump or
        // helicopter above the same X/Z cell has no contact. Five millimetres is the movement
        // solver's maximum last-clear gap; it does not extend the hazard to the voxel's top.
        float radius = 11.0f / 64.0f;
        foreach (var foot in (ReadOnlySpan<Float2>)[new(0, 0), new(radius, 0), new(-radius, 0), new(0, radius), new(0, -radius)])
        {
            float x = m_x + kWorldCenterX + foot[0], z = m_z + kWorldCenterZ + foot[1];
            int gx = (int)(MathF.Floor(x + .5f)), gz = (int)(MathF.Floor(z + .5f));
            if (gx < 0 || gz < 0 || gx >= world.BlocksPerAxis || gz >= world.BlocksPerAxis) continue;
            for (int gy = Std.Max(0, (int)(MathF.Floor(m_y)) - 1);
            gy <= (int)(MathF.Floor(m_y + kHeadHeight)) && gy < world.BlocksPerAxis; ++gy)
            {
                var type = world.GetBlock(gx, gy, gz).Type;
                if (BlockDefinitionRegistry.Instance.Get(type).Animation.BaseIcon != BlockTypes.Lava) continue;
                int frame = BlockDefinitionRegistry.Instance.ResolveAnimationIconAt(type, m_terrainAnimationPhase,
                    gx, gy, gz) - BlockTypes.Lava;
                if (m_y + kHeadHeight >= gy && m_y <= gy + LavaSurfaceHeight(frame, x-gx+.5f, z-gz+.5f) + .0051f)
                    return true;
            }
        }
        return false;
    }

    // Block type directly beneath Blupi's feet, or Air (0) if not
    // grounded or the query position is out of grid range -- lets
    // callers implement ground-contact hazards (e.g. lava, which is
    // deliberately kept solid/walkable-on in this engine, see
    // BlockTypes.hpp's isMobileTransparent() comment) without
    // duplicating the grid-conversion math, and lets tools test the
    // detection logic directly (see tools/VerifyBlupiMovement.cpp)
    // without a live Game/GraphicsDevice.
    public ushort GetGroundBlockType(World world)
    {
        if (!m_onGround)
        {
            return BlockTypes.Air;
        }
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        int gx = ClampGrid((int)(Std.Lround(m_x + kWorldCenterX)), blocksPerAxis);
        int gz = ClampGrid((int)(Std.Lround(m_z + kWorldCenterZ)), blocksPerAxis);
        int footY = (int)(MathF.Floor(m_y - .05f));
        if (footY >= 0 && footY < blocksPerAxis)
        {
            var type = world.GetBlock(gx, footY, gz).Type;
            if (BlockDefinitionRegistry.Instance.Get(type).Animation.BaseIcon == BlockTypes.Lava)
                return type;
        }
        int gy = (int)(Std.Lround(m_y)) - 1;
        if (gy < 0 || gy >= blocksPerAxis)
        {
            return BlockTypes.Air;
        }
        return world.GetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz))
            .Type;
    }

    // Block type directly one cell ABOVE Blupi's own standing position
    // (mirrors GetGroundBlockType()'s exact shape/signature, but looks
    // up instead of down) -- used for the real Teleporter trigger check
    // (plan.md E3D-MIG-147, Decor.cpp:7378-7394's `pos.Y - 60`, "one
    // tile above Blupi"), matching the real detection geometry exactly.
    // An earlier attempt found this genuinely unreachable in this
    // engine's collision model (a solid pillar one cell above open
    // floor in the same column made Blupi land ON the pillar, since
    // this engine's ground resolution treats the topmost solid block
    // in a column as that column's floor) -- resolved by making
    // teleporter icons ALWAYS non-solid for collision purposes
    // (IsPointSolid()'s registry-backed teleporter skip, still in force
    // after INFRA-005's move to ResolveMove(), plan.md E3D-MIG-147 §3),
    // reproducing
    // real mobile-eggbert's genuinely per-tile-independent 2D
    // collision (a tile's solidity has no bearing on the tile below
    // it) well enough for this one purpose without a general
    // per-cell-occupancy collision rewrite. Unlike GetGroundBlockType(),
    // this is NOT gated on IsOnGround() -- the real IsTeleporte() check
    // itself is unconditional; the grounded requirement comes from the
    // separate trigger-site gate in TriggerTeleport() below, not from
    // this query itself.
    public ushort GetBlockTypeAbove(World world)
    {
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        int gx = ClampGrid((int)(Std.Lround(m_x + kWorldCenterX)), blocksPerAxis);
        int gz = ClampGrid((int)(Std.Lround(m_z + kWorldCenterZ)), blocksPerAxis);
        int gy = (int)(Std.Lround(m_y)) + 1;
        if (gy < 0 || gy >= blocksPerAxis)
        {
            return BlockTypes.Air;
        }
        return world.GetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz))
            .Type;
    }

    // Block type AT Blupi's own standing cell (mirrors
    // GetGroundBlockType()'s exact shape, but queries `round(m_y)`
    // rather than `round(m_y) - 1`) -- used for the real Water Surf/Nage
    // detection (plan.md E3D-MIG-148, Decor.cpp `IsSurfWater`/
    // `IsDeepWater`/`IsOutWater` ~7462-7493): whether the tile he
    // currently occupies is water at all. Unlike GetGroundBlockType(),
    // NOT gated on IsOnGround() -- water detection must work while
    // sinking through a deep pool (mid-water, not resting on anything).
    public ushort GetBlockTypeAt(World world)
    {
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        int gx = ClampGrid((int)(Std.Lround(m_x + kWorldCenterX)), blocksPerAxis);
        int gz = ClampGrid((int)(Std.Lround(m_z + kWorldCenterZ)), blocksPerAxis);
        int gy = (int)(Std.Lround(m_y));
        if (gy < 0 || gy >= blocksPerAxis)
        {
            return BlockTypes.Air;
        }
        return world.GetBlock((ushort)(gx), (ushort)(gy),
            (ushort)(gz))
            .Type;
    }

    // This engine's own invented step-up allowance (kStepLimit's own
    // comment -- real Decor::TestPath has no step-up concept at all, a
    // pure sweep with no such allowance; real 2D ground-height changes
    // are pixel-precise tile geometry, not a voxel-grid quantization
    // needing this kind of help). Deliberately kept as its own small
    // scan, separate from ResolveMove() (the real TestPath() equivalent
    // above), so that resolver stays a faithful, real-behavior-only
    // sweep -- this is a CNA-only addition layered on top of it, same
    // role kStepLimit's own logic always played before this refactor,
    // just now built on the sub-tile-aware IsPointSolid() primitive
    // instead of a whole-block column scan. Returns the destination
    // column's actual ground surface height (mirrors the old
    // GroundHeightAt()'s own "+1 sits at the top surface" convention),
    // or a negative sentinel if the column has no solid floor within
    // reach at all.
    private static float FindColumnGroundY(World world, float x, float z, float referenceY, bool tempPassable)
    {
        int blocksPerAxis = (int)(world.BlocksPerAxis);
        float startY = Std.Min((float)(blocksPerAxis - 1), MathF.Floor(referenceY) + 1.0f);
        for (float y = startY; y >= 0.0f; y -= 1.0f)
        {
            if (IsPointSolid(world, x, y, z, tempPassable, /*checkSubcell=*/false))
            {
                return y + 1.0f;
            }
        }
        return -1.0f;
    }

    // Tank controls matching mobile-eggbert's control feel: turnInput
    // (-1/0/+1, Left/Right)
    // rotates facing; moveInput (-1/0/+1, Down/Up) moves forward/back
    // along the current facing direction — arrows are not a strafe pad.
    // crouchHeld (LShift)/lookUpHeld (RShift) don't affect collision,
    // only animation state and
    // (via the CNA game's camera) eye height/look pitch. tempPassable
    // (plan.md E3D-MIG-146, default false so existing callers/tests
    // that don't place a Temp tile are unaffected) is the caller's
    // pre-computed WorldRuntime::IsTempPassableAtPhase() result for
    // this frame -- kept as a plain bool rather than a WorldRuntime
    // dependency so this class stays engine-agnostic/scriptable (see
    // the class comment). When true, any BlockTypes::Temp cell is
    // treated as non-solid for ground-height purposes (both the main
    // landing resolve and the step-up gate, see IsPointSolid()'s own
    // comment), so Blupi genuinely falls through a vanished Temp tile
    // instead of standing on it. inSurfWater/inDeepWater (plan.md
    // E3D-MIG-148, both default false so existing callers/tests are
    // unaffected) are the caller's
    // own per-frame Surf/Nage determination (see IsSurf()/IsNage()'s own
    // comment) -- inDeepWater additionally drives reduced (floaty)
    // gravity and a swim-up jump instead of the normal ground jump.
    // pushingCrate (plan.md BLUPI-036, found 2026-07-18, default false so
    // existing callers/tests are unaffected) is the caller's own
    // per-frame `InteractionSystem::CrateBeingPushedThisFrame()`
    // result -- drives the real Push animation (`table_blupi` ID 14),
    // which has no separate idle variant in real source (only a single
    // looping cycle), so it's shown unconditionally while true,
    // matching how Balloon/Ecrase also have no idle/moving split.
    public void Step(World world, float turnInput, float moveInput, bool jumpPressed, bool crouchHeld, bool lookUpHeld, float dt, bool tempPassable = false, bool inSurfWater = false, bool inDeepWater = false, bool pushingCrate = false, bool holdingCrate = false)
    {
        using var crateCells = new CrateCellsScope(m_crateCells, m_solidBoxes, m_terrainAnimationPhase);
        using var flightBarrier = new FlightBarrierScope(m_vehicleMode == VehicleMode.Helicopter ||
            m_vehicleMode == VehicleMode.Overcraft);
        m_moveInput = moveInput;
        m_jumpedOutOfWater = false;
        m_mockeryStarted = false;
        // On foot a step cancels the crouch, as in the original (OR-0041, owner 2026-11-05): its Down
        // never moves him (Decor.cpp's march and its displacement both exclude Down) and its pad
        // gives one direction at a time, so going on means standing up and walking. Swimming, on a
        // bar and in the vehicles the key means something else (dive, drop) and stays.
        // (Down with a direction away from a crate he holds is the original's pull, Pop: kept.)
        if (crouchHeld && MathF.Abs(moveInput) > 0.001f && !holdingCrate && !pushingCrate && !m_ghost &&
            !IsInVehicle() && !m_nage && !m_surf && !m_suspended && !inSurfWater && !inDeepWater)
        {
            crouchHeld = false;
        }
        // Ghost mode (plan.md BLUPI-111) -- real absolute top priority:
        // `Decor::BlupiStep()`'s very first statement is `if (m_blupiGhost)
        // { BlupiGhostStep(); return; }`, before even teleporting. Real
        // `BlupiGhostStep()` (`Decor.cpp:2639-2705`) moves directly along
        // both real screen axes at 4x the normal per-frame speed, no
        // gravity, no collision, world-bounds clamp only -- see
        // kGhostSpeed's own comment for how the real X/Y-axis free flight
        // is adapted to this engine's tank-control scheme (forward/back
        // along facing + turn for horizontal, reusing jumpPressed/
        // crouchHeld for vertical since this engine has no other
        // real-mapped use for them once every other Step() branch below
        // is skipped).
        if (m_ghost)
        {
            if (turnInput != 0.0f)
            {
                m_yaw += turnInput * kTurnSpeed * dt;
            }
            m_x += MathF.Sin(m_yaw) * kGhostSpeed * moveInput * dt;
            m_z += -MathF.Cos(m_yaw) * kGhostSpeed * moveInput * dt;
            if (jumpPressed)
            {
                m_y += kGhostSpeed * dt;
            }
            if (crouchHeld)
            {
                m_y -= kGhostSpeed * dt;
            }

            int blocksPerAxis = (int)(world.BlocksPerAxis);
            m_x = Std.Clamp(m_x, (float)(-kWorldCenterX),
                (float)(blocksPerAxis - 1 - kWorldCenterX));
            m_z = Std.Clamp(m_z, (float)(-kWorldCenterZ),
                (float)(blocksPerAxis - 1 - kWorldCenterZ));
            m_y = Std.Clamp(m_y, 0.0f, (float)(blocksPerAxis));

            m_velocityY = 0.0f;
            m_onGround = false;

            // Decor.cpp:2659-2689: either translation axis marches; vertical flight keeps facing.
            bool flying = moveInput != 0.0f || jumpPressed != crouchHeld;
            UpdateAnim(flying, false, false, dt);
            return;
        }

        // Real Decor::BlupiAdjust() equivalent (INFRA-005, plan.md §7) --
        // penetration recovery, unconditional for every mode except ghost
        // (already returned above), same as real source. See
        // RecoverFromPenetration()'s own comment for the full algorithm.
        RecoverFromPenetration(world, ref m_x, ref m_y, ref m_z, tempPassable);

        // Water Surf/Nage status (plan.md E3D-MIG-148) -- set directly from
        // the caller's own per-frame terrain determination, same split as
        // tempPassable. The gauge only ticks while genuinely Nage, and
        // resets to full the instant Nage ends (matches the real "gauge
        // hidden" behavior on resurfacing/leaving the water).
        // Coming onto the surface from dry ground or the air ends the Cloud (Decor.cpp:5287-5307,
        // `!m_blupiNage && !m_blupiSurf && IsSurfWater`; BD-0040). Diving in deeper at once, past
        // the surface band, keeps it there too.
        if (inSurfWater && !m_surf && !m_nage && m_secretPower == SecretPower.Cloud)
        {
            m_secretPower = SecretPower.None;
        }
        m_surf = inSurfWater;
        m_nage = inDeepWater;
        m_justDrowned = false;
        if (!m_nage)
        {
            m_waterGaugeLevel = kWaterGaugeMax;
            m_waterGaugeTimer = 0.0f;
        }
        else
        {
            // Real gate (Decor.cpp:4615-4620, found 2026-07-16): Shield/Hide grant immunity to the
            // gauge depleting AT ALL while submerged (`!m_blupiShield && !m_blupiHide` around the
            // decrement itself) -- this engine previously decremented unconditionally, a
            // previously-documented "not modeled" gap, now closed.
            bool wasAboveZero = m_waterGaugeLevel > 0;
            // And the megablupi cheat (`!m_bSuperBlupi`, the same condition; the owner 2026-11-10: the
            // gauge went down under water with megablupi on).
            bool shieldOrHideImmune =
                m_secretPower == SecretPower.Shield || m_secretPower == SecretPower.Hide ||
                m_cheatSuperBlupi;
            m_waterGaugeTimer += dt;
            while (m_waterGaugeTimer >= kWaterGaugeTickSeconds && m_waterGaugeLevel > 0)
            {
                m_waterGaugeTimer -= kWaterGaugeTickSeconds;
                if (!shieldOrHideImmune)
                {
                    --m_waterGaugeLevel;
                }
            }
            m_justDrowned = wasAboveZero && m_waterGaugeLevel <= 0;
        }

        // Death-lock + life-loss Voyage (see TriggerDeathLock()'s own comment) -- real
        // `BlupiDead()` sets `m_blupiFocus=false` immediately (Decor.cpp:6547-6614), the same
        // mechanism Teleporte uses, so this takes the same top-priority early-return shape,
        // checked BEFORE teleporting since a death always overrides any other frozen state. Two
        // chained timers: the lock itself, then (once it elapses) the life-loss-Voyage window --
        // ConsumeDeathLockResolved() lets the caller know exactly once when to apply the real
        // `m_blupiRestart`-gated respawn, call LoseLife(), and start the icon-48 Voyage.
        if (m_deathLocked)
        {
            m_deathLockTimer -= dt;
            if (m_deathLockTimer <= 0.0f)
            {
                m_deathLocked = false;
                m_deathLockTimer = 0.0f;
                m_deathLossVoyageActive = true;
                m_deathLossVoyageTimer = kLifeLossVoyageDuration;
                m_deathLockResolvedPending = true;
            }
            UpdateAnim(false, false, false, dt);
            return;
        }
        if (m_deathLossVoyageActive)
        {
            m_deathLossVoyageTimer -= dt;
            if (m_deathLossVoyageTimer <= 0.0f)
            {
                m_deathLossVoyageActive = false;
                m_deathLossVoyageTimer = 0.0f;
            }
            UpdateAnim(false, false, false, dt);
            return;
        }

        // Real "Bye" farewell freeze (see TriggerBye()'s own comment) -- same freeze shape as
        // Teleporte, checked after death (a death always takes precedence over a pending Bye,
        // same reasoning as every other freeze here) but before pickup-freeze/teleport (mutually
        // exclusive in practice -- TriggerBye()'s own guard already refuses to fire over either).
        if (m_bye)
        {
            m_byeTimer -= dt;
            if (m_byeTimer <= 0.0f)
            {
                m_bye = false;
                m_byeTimer = 0.0f;
            }
            UpdateAnim(false, false, false, dt);
            return;
        }

        // Real one-shot action-animation freeze (Switch/TakeDynamite/PutDynamite, see
        // TriggerOneShotAnim()'s own comment) -- same freeze shape as Bye just above.
        if (m_oneShotAnimActive)
        {
            m_oneShotAnimTimer -= dt;
            if (m_oneShotAnimTimer <= 0.0f)
            {
                m_oneShotAnimActive = false;
                m_oneShotAnimTimer = 0.0f;
            }
            UpdateAnim(false, false, false, dt);
            return;
        }

        // Real Sucette/Drink/Charge 2-stage pickup delay (see TriggerPickupFreeze()'s own
        // comment) -- same freeze shape as the death lock/Teleporte, checked after both (a death
        // always cancels a pending pickup freeze, per TriggerDeathLock()'s own comment) but before
        // teleporting (mutually exclusive in practice -- real BlupiFocus-gated pickups can't be
        // touched mid-teleport anyway).
        if (m_pickupFrozen)
        {
            m_pickupFreezeTimer -= dt;
            if (m_pickupFreezeTimer <= 0.0f)
            {
                m_pickupFrozen = false;
                m_pickupFreezeTimer = 0.0f;
                m_pickupFreezeResolvedPending = true;
            }
            UpdateAnim(false, false, false, dt);
            return;
        }

        // Teleport transit (plan.md E3D-MIG-147): real GalaxyEggbert::Def::BlupiAction::
        // Teleporte zeroes velocity once at trigger and drops m_blupiFocus,
        // which gates essentially every other per-frame input/gravity
        // block in the real source -- since he's grounded (not
        // m_blupiAir) when a teleport starts and nothing sets m_blupiAir
        // during it, he stays fully motionless for the whole transit. This
        // early-return reproduces that exactly: no turning, movement,
        // jumping, or gravity while teleporting, just the countdown.
        if (m_teleporting)
        {
            m_teleportTimer -= dt;
            if (m_teleportTimer <= 0.0f)
            {
                m_teleporting = false;
                m_teleportTimer = 0.0f;
            }
            // The Teleporting anim state (plan.md E3D-MIG-064) still needs
            // to advance during the freeze -- moving/crouchHeld/lookUpHeld
            // don't matter here since m_teleporting takes top precedence in
            // UpdateAnim()'s own cascade regardless of their values.
            UpdateAnim(false, false, false, dt);
            return;
        }

        // Suspended/hanging bar-and-rope mode (plan.md TILE-045, see
        // kSuspendMoveSpeed's own comment for the full real-behavior
        // citation). Grace timer ticks down regardless of state (real
        // m_blupiNoBarre decrements every tick unconditionally).
        if (m_suspendGraceTimer > 0.0f)
        {
            m_suspendGraceTimer = Std.Max(0.0f, m_suspendGraceTimer - dt);
        }

        // Grab trigger: automatic (no button), matches the real gate
        // exactly -- blocked while already suspended, in ANY vehicle,
        // ballooned, crushed, or genuinely in water (Nage/Surf), and during
        // the post-release grace window.
        if (!m_suspended && m_suspendGraceTimer <= 0.0f && !IsInVehicle() && !m_balloon && !m_ecrase &&
            !m_nage && !m_surf)
        {
            int blocksPerAxis = (int)(world.BlocksPerAxis);
            int gx = ClampGrid((int)(Std.Lround(m_x + kWorldCenterX)), blocksPerAxis);
            int gz = ClampGrid((int)(Std.Lround(m_z + kWorldCenterZ)), blocksPerAxis);
            int gy = ClampGrid((int)(Std.Lround(m_y)), blocksPerAxis);
            if (GetBarreCellType(world, gx, gy, gz) == BarreCellType.Hanging)
            {
                // m_y stays exactly at the bar's own grid row while hanging
                // (not the usual "+1 standing height" convention) -- this
                // state bypasses normal ground physics entirely, so the
                // only requirement is internal self-consistency with the
                // round(m_y) reads used throughout the hang below.
                m_suspended = true;
                m_y = (float)(gy);
                m_velocityY = 0.0f;
                m_onGround = false;
                m_suspendDropHoldTimer = 0.0f;
                m_barJumpTicks = -1.0f;
                m_barGrabbed = true;
                // Onto the row's centre line, turned along it: the original's grab snaps him onto
                // the bar's height only (BLUPISUSPEND); in 3D the row's line takes its place, his
                // hands on its two pipes (BarRows.hpp).
                KeepOnBarRow(world, gx, gy, gz);
                m_yaw = m_hangFacingYaw;
            }
        }

        if (m_suspended)
        {
            // Real Turn animation while suspended has its own timing (this
            // engine has no visible model to show it, so plain yaw update
            // suffices, same simplification as everywhere else in Step()).
            if (turnInput != 0.0f)
            {
                m_yaw += turnInput * kTurnSpeed * dt;
            }

            // Real "speedX*5, no ramp" -- reuses the same instant
            // target-speed shape this engine's normal walk already uses
            // (see kSuspendMoveSpeed's own comment).
            // Along the bar's row only, as the original moves him along its bar (BarRows.hpp): the
            // way he faces on it (m_hangFacingYaw), in a field the way he faces.
            bool alongBar = MathF.Abs(moveInput) > 0.001f;
            int blocksPerAxis = (int)(world.BlocksPerAxis);
            var cellOf = (float v, int centre) =>
            {
                return ClampGrid((int)(Std.Lround(v + (float)(centre))), blocksPerAxis);
            };
            int gy = ClampGrid((int)(Std.Lround(m_y)), blocksPerAxis);
            KeepOnBarRow(world, cellOf(m_x, kWorldCenterX), gy, cellOf(m_z, kWorldCenterZ));
            if (alongBar)
            {
                m_x += MathF.Sin(m_hangFacingYaw) * kSuspendMoveSpeed * moveInput * dt;
                m_z += -MathF.Cos(m_hangFacingYaw) * kSuspendMoveSpeed * moveInput * dt;
            }

            int gx = cellOf(m_x, kWorldCenterX);
            int gz = cellOf(m_z, kWorldCenterZ);
            BarreCellType cellHere = GetBarreCellType(world, gx, gy, gz);
            if (cellHere != BarreCellType.None)
            {
                KeepOnBarRow(world, gx, gy, gz);
            }

            // Jumping off (Decor.cpp:4769-4789): Jump or Up held starts JumpSuspend's wind-up; after
            // its 10 ticks he lets go upward; released earlier, he hangs on.
            bool jumpHeld = jumpPressed || lookUpHeld;
            if (jumpHeld)
            {
                m_barJumpTicks = Std.Max(m_barJumpTicks, 0.0f) + dt * 20.0f;
            }
            else
            {
                m_barJumpTicks = -1.0f;
            }
            if (jumpHeld && m_barJumpTicks >= kSuspendJumpWindUpTicks)
            {
                m_suspended = false;
                m_onGround = false;
                m_velocityY = kSuspendReleaseSpeed;
                m_suspendGraceTimer = kSuspendNoRegrabSeconds;
                m_barJumpedOff = true;
                m_barJumpTicks = -1.0f;
            }
            // Real: holding Down for >5 ticks, or walking off the bar
            // entirely (no bar tile at the new position), drops Blupi into
            // free-fall.
            else if (crouchHeld)
            {
                m_suspendDropHoldTimer += dt;
                if (m_suspendDropHoldTimer > kSuspendDropHoldSeconds || cellHere == BarreCellType.None)
                {
                    m_suspended = false;
                    m_onGround = false;
                    m_velocityY = 0.0f;
                    m_suspendGraceTimer = kSuspendNoRegrabSeconds;
                    ArmOuf(AnimState.Ouf5); // Decor.cpp:4758-4767
                }
            }
            else if (cellHere == BarreCellType.None)
            {
                m_suspended = false;
                m_onGround = false;
                m_velocityY = 0.0f;
                m_suspendGraceTimer = kSuspendNoRegrabSeconds;
                m_suspendDropHoldTimer = 0.0f;
                ArmOuf(AnimState.Ouf5); // Decor.cpp:4758-4767
            }
            else
            {
                m_suspendDropHoldTimer = 0.0f;
                // Real: reaching a cell where the landing below is clear
                // ends the hang gracefully, stepping down onto solid
                // ground instead of free-falling.
                if (cellHere == BarreCellType.LandingAvailable)
                {
                    m_suspended = false;
                    m_onGround = true;
                    m_y = (float)(gy);
                    m_velocityY = 0.0f;
                }
            }

            UpdateAnim(alongBar, false, false, dt);
            return;
        }

        // Tank controls: turning changes yaw directly; movement is always along
        // the current facing direction, never a free strafe. 0 rad = facing
        // -Z, matching the forward vector the CNA camera derives from
        // GetYaw() (sin(yaw), 0, -cos(yaw)). Holding a crate, he keeps facing it.
        if (turnInput != 0.0f && !holdingCrate)
        {
            m_yaw += turnInput * kTurnSpeed * dt;
        }

        // Crusher squash state: real behavior allows movement at reduced
        // speed but blocks jump entirely while squashed.
        // Walking (Decor.cpp:3392-3404, 3447-3459): table_vitesse_march {2, 4, 6, 8} px a tick by the
        // march's tick (so he eases in over four ticks from a stand), 8 in the air, and half as fast
        // again with the power (num3 * 3 / 2: 12 px a tick). It was a flat 8, the power's not at all.
        // A landing starts it over: it sets StopJump at phase 0 (Decor.cpp:2988-2998) and, with the
        // stick held, March at phase 0 the same tick (3376-3380), so the ticks count from the ground.
        ReadOnlySpan<int> kMarch = [2, 4, 6, 8];
        bool walkInput = MathF.Abs(moveInput) > 0.001f;
        if (!walkInput || !m_onGround || IsInVehicle() || m_nage || m_surf || m_balloon)
        {
            m_marchTicks = 0.0f;
        }
        int marchPixels = !m_onGround ? 8 : kMarch[Std.Min((int)(m_marchTicks), 3)];
        if (walkInput && m_onGround)
        {
            m_marchTicks += dt * 20.0f;
        }
        if (m_secretPower == SecretPower.Power)
        {
            marchPixels = marchPixels * 3 / 2;
        }
        float walkSpeed = (float)(marchPixels) * 20.0f / 64.0f;
        float effectiveMoveSpeed = walkSpeed;

        // Vehicle horizontal speed (plan.md E3D-MIG-171): unlike normal
        // walking (the march table's four-tick ease-in, BD-0059, and an
        // instant stop as the original's), vehicles
        // ramp `m_vehicleSpeed` toward the target at their own real
        // accel/decel rate, matching "a neutral input always decelerates
        // back toward zero, never instantly" -- so a vehicle keeps
        // coasting after input stops, unlike Blupi's own instant-stop walk.
        // Already signed (carries moveInput's own sign), so it's used
        // directly below instead of being multiplied by moveInput again.
        float horizontalSpeed = default;
        if (m_balloon)
        {
            // Balloon horizontal drift (kBalloonHorizontalSpeed's own
            // comment, direct port of Decor.cpp:4059-4106's real 3-branch
            // shape): a held direction accelerates toward a signed target of
            // +/-kBalloonHorizontalSpeed at kBalloonHorizontalAccel; no
            // input decelerates back toward exactly 0 at the real, faster
            // kBalloonHorizontalDecel rate (never overshooting past 0 into
            // the opposite sign) -- two visibly different rates, so this is
            // written as the real 3-way branch on moveInput's sign rather
            // than force-fit into the single-rate m_vehicleSpeed shape above.
            if (moveInput < 0.0f)
            {
                float target = moveInput * kBalloonHorizontalSpeed;
                if (m_balloonHorizontalSpeed > target)
                {
                    m_balloonHorizontalSpeed =
                        Std.Max(m_balloonHorizontalSpeed - kBalloonHorizontalAccel * dt, target);
                }
            }
            else if (moveInput > 0.0f)
            {
                float target = moveInput * kBalloonHorizontalSpeed;
                if (m_balloonHorizontalSpeed < target)
                {
                    m_balloonHorizontalSpeed =
                        Std.Min(m_balloonHorizontalSpeed + kBalloonHorizontalAccel * dt, target);
                }
            }
            else
            {
                if (m_balloonHorizontalSpeed > 0.0f)
                {
                    m_balloonHorizontalSpeed =
                        Std.Max(m_balloonHorizontalSpeed - kBalloonHorizontalDecel * dt, 0.0f);
                }
                else if (m_balloonHorizontalSpeed < 0.0f)
                {
                    m_balloonHorizontalSpeed =
                        Std.Min(m_balloonHorizontalSpeed + kBalloonHorizontalDecel * dt, 0.0f);
                }
            }
            horizontalSpeed = m_balloonHorizontalSpeed;
        }
        else if (IsInVehicle())
        {
            float maxSpeed = 0.0f;
            float decel = kVehicleAccel;
            switch (m_vehicleMode)
            {
                case VehicleMode.Jeep:        maxSpeed = kJeepMaxSpeed;       decel = kJeepDecel;       break;
                case VehicleMode.Tank:        maxSpeed = kTankMaxSpeed;       decel = kTankDecel;       break;
                case VehicleMode.Overcraft:   maxSpeed = kOvercraftMaxSpeed;  decel = kOvercraftDecel;  break;
                case VehicleMode.Skateboard:  maxSpeed = kSkateboardMaxSpeed; decel = kSkateboardDecel; break;
                case VehicleMode.Helicopter:  maxSpeed = kHelicopterMaxSpeed; decel = kHelicopterDecel; break;
                default: break;
            }
            float target = moveInput * maxSpeed;
            float accel = m_vehicleMode == VehicleMode.Helicopter ? kHelicopterAccel : kVehicleAccel;
            float rate = (MathF.Abs(target) > MathF.Abs(m_vehicleSpeed)) ? accel : decel;
            // The jeep over an edge (kHeavyVehicleGravity's comment): ground under one end only, it
            // rolls toward the other end, the stick unheard, and tips that way.
            if (m_vehicleMode == VehicleMode.Jeep && m_onGround)
            {
                float fx = MathF.Sin(m_yaw), fz = -MathF.Cos(m_yaw);
                var groundAt = (float along) =>
                {
                    float d = 2.0f / 64.0f;
                    float px = m_x + fx * along, pz = m_z + fz * along;
                    for (int i = 0; i < m_liftTopCount; ++i)
                    {
                        if (MathF.Abs(px - m_liftTops[i][0]) <= 0.5f && MathF.Abs(pz - m_liftTops[i][1]) <= 0.5f)
                        {
                            return true;
                        }
                    }
                    return IsPointSolid(world, px, m_y - d, pz, tempPassable, false);
                };
                bool frontOpen = !groundAt(kJeepStripNear) && !groundAt((kJeepStripNear + kJeepStripFar) * 0.5f) &&
                    !groundAt(kJeepStripFar);
                bool backOpen = !groundAt(-kJeepStripNear) &&
                    !groundAt(-(kJeepStripNear + kJeepStripFar) * 0.5f) && !groundAt(-kJeepStripFar);
                float tiltStep = kJeepTiltRate * dt;
                if (frontOpen != backOpen)
                {
                    target = frontOpen ? kJeepMaxSpeed : -kJeepMaxSpeed;
                    rate = kVehicleAccel;
                    float tiltTarget = frontOpen ? kJeepTiltMax : -kJeepTiltMax;
                    m_vehicleTilt = m_vehicleTilt < tiltTarget ? Std.Min(m_vehicleTilt + tiltStep, tiltTarget)
                        : Std.Max(m_vehicleTilt - tiltStep, tiltTarget);
                }
                else
                {
                    m_vehicleTilt = 0.0f;
                }
            }
            else if (m_vehicleMode != VehicleMode.Jeep)
            {
                m_vehicleTilt = 0.0f;
            }
            if (m_vehicleSpeed < target)
            {
                m_vehicleSpeed = Std.Min(m_vehicleSpeed + rate * dt, target);
            }
            else if (m_vehicleSpeed > target)
            {
                m_vehicleSpeed = Std.Max(m_vehicleSpeed - rate * dt, target);
            }
            horizontalSpeed = m_vehicleSpeed;
        }
        else
        {
            // Against a crate he pushes or holds he does not walk: the crate's move carries him
            // (FollowCrate(), InteractionSystem::UpdateCratePush()), as the original puts the
            // crate against him and takes him back when it cannot go.
            horizontalSpeed = (holdingCrate || m_crateDriven) ? 0.0f : moveInput * effectiveMoveSpeed;
            if (m_nage || m_surf)
            {
                // The water's own speed and stroke (kWaterAlongMax's comment).
                float ticks = dt * 20.0f;
                float target = moveInput * kWaterAlongMax;
                if (moveInput < 0.0f)
                {
                    if (m_waterVitesse > target) m_waterVitesse = Std.Max(m_waterVitesse - kWaterAlongAccel * ticks, target);
                }
                else if (moveInput > 0.0f)
                {
                    if (m_waterVitesse < target) m_waterVitesse = Std.Min(m_waterVitesse + kWaterAlongAccel * ticks, target);
                }
                else if (m_waterVitesse > 0.0f)
                {
                    m_waterVitesse = Std.Max(m_waterVitesse - kWaterAlongDecel * ticks, 0.0f);
                }
                else if (m_waterVitesse < 0.0f)
                {
                    m_waterVitesse = Std.Min(m_waterVitesse + kWaterAlongDecel * ticks, 0.0f);
                }
                ReadOnlySpan<float> kNage = [2, 1, 5, 10, 8, 6, 4];
                ReadOnlySpan<float> kSurf = [0, 2, 5, 8, 3, 0];
                int phase = (int)(m_waterStrokeTicks);
                float factor = m_nage ? kNage[(phase % 14) / 2] / 7.0f : kSurf[(phase % 12) / 2] / 10.0f;
                m_waterStrokeTicks += ticks;
                horizontalSpeed = m_waterVitesse * factor * 20.0f / 64.0f; // blocks a second
            }
            else
            {
                m_waterVitesse = 0.0f;
                m_waterStrokeTicks = 0.0f;
            }
            if (m_ecrase && !holdingCrate && !m_crateDriven)
            {
                // Squashed (kEcraseGroundMax's comment, Decor.cpp:4122-4174).
                float ticks = dt * 20.0f;
                float limit = (m_onGround ? kEcraseGroundMax : kEcraseAirMax) * moveInput;
                if (moveInput < 0.0f)
                {
                    if (m_ecraseVitesse > limit) m_ecraseVitesse = Std.Max(m_ecraseVitesse - kEcraseAccel * ticks, limit);
                }
                else if (moveInput > 0.0f)
                {
                    if (m_ecraseVitesse < limit) m_ecraseVitesse = Std.Min(m_ecraseVitesse + kEcraseAccel * ticks, limit);
                }
                else if (m_ecraseVitesse > 0.0f)
                {
                    m_ecraseVitesse = Std.Max(m_ecraseVitesse - kEcraseDecel * ticks, 0.0f);
                }
                else if (m_ecraseVitesse < 0.0f)
                {
                    m_ecraseVitesse = Std.Min(m_ecraseVitesse + kEcraseDecel * ticks, 0.0f);
                }
                horizontalSpeed = m_ecraseVitesse * 20.0f / 64.0f; // blocks a second
            }
            else
            {
                m_ecraseVitesse = 0.0f;
            }
            // Invert/Mirror (plan.md PICKUP-011, real `Decor::SetSpeedX`:
            // "if (m_blupiInvert) speed = -speed") -- negates normal ground
            // movement only; vehicles use their own separate real speed
            // system (m_vehicleSpeed above), not SetSpeedX, so this
            // deliberately does not apply to the IsInVehicle() branch.
            if (m_invert)
            {
                horizontalSpeed = -horizontalSpeed;
            }
        }

        // Against a crate the crate's move carries him, so his input says whether he moves (Push,
        // Pop) rather than his own speed.
        bool moving = MathF.Abs(horizontalSpeed) > 0.001f || (holdingCrate && moveInput < -0.001f) ||
            (m_crateDriven && !holdingCrate && moveInput > 0.001f);

        // Real Mockery/Mockeryi/Mockeryp (see TriggerMockery()'s own
        // comment) -- NOT a freeze, so it's ticked/cancelled inline here
        // instead of via Step()'s early-return freeze pattern. Moving
        // interrupts it immediately (real source has no explicit "cancel"
        // for this -- the general movement code just overwrites
        // `m_blupiAction` away from the mockery variant the instant
        // `moving` becomes true, since nothing exempts Mockery the way
        // Ecrase/Balloon/Teleporte are exempted).
        if (m_mockeryActive)
        {
            if (moving)
            {
                m_mockeryActive = false;
            }
            else
            {
                // The cooldown from the taunt's sound on (kMockeryCooldown's comment).
                float cooldownAt = m_mockeryVariant == AnimState.Mockery    ? kMockeryCooldownAt
                    : m_mockeryVariant == AnimState.Mockeryi ? kMockeryiCooldownAt
                    : -1.0f;
                if (cooldownAt >= 0.0f && m_mockeryElapsed < cooldownAt && m_mockeryElapsed + dt >= cooldownAt)
                {
                    m_mockeryCooldownTimer = kMockeryCooldown;
                }
                m_mockeryElapsed += dt;
                m_mockeryTimer -= dt;
                if (m_mockeryTimer <= 0.0f)
                {
                    m_mockeryActive = false;
                }
            }
        }
        if (m_mockeryCooldownTimer > 0.0f)
        {
            m_mockeryCooldownTimer -= dt;
        }

        // Horizontal movement delta -- computed here as before, but the
        // actual collision resolve is now DEFERRED and merged with the
        // vertical delta below (INFRA-005 follow-up, 2026-07-22, plan.md
        // §7, `REMAKE-ANALYSIS.md` P1-1): P1-1 asks for one merged
        // intended-end-position resolve covering every axis, not 3
        // sequential per-axis calls (an audited deviation from that
        // wording). Computing dx/dz here (same place as before `moving`
        // was already established) and dy further below (once the jump/
        // secret-power/vehicle-flight/balloon/gravity logic that decides
        // `m_velocityY` has run) means that logic now runs BEFORE
        // horizontal movement instead of after -- verified safe: none of
        // it reads a post-horizontal-move position except
        // `HasJumpHeadroom()` (m_onGround itself is untouched by
        // horizontal movement either way, before or after this reorder).
        // The one accepted, narrow behavioral nuance: if Blupi both
        // steps up AND jumps on the exact same tick, the headroom check
        // now reads his pre-step-up height instead of post-step-up --
        // step-up is already a CNA-only invention with no real-source
        // equivalent, and this specific double-edge-case combination
        // isn't known to matter for this project's content.
        float dx = 0.0f, dz = 0.0f;
        if (moving)
        {
            dx = MathF.Sin(m_yaw) * horizontalSpeed * dt;
            dz = -MathF.Cos(m_yaw) * horizontalSpeed * dt;
        }

        // Out of the water (kSurfFloatHeight's comment): Jump at the surface, with open air
        // above his head, makes the weak jump. Swimming itself is the vertical speed below.
        bool jumpPowered = m_secretPower == SecretPower.Power;
        int waterCell = (int)(Std.Lround(m_y));
        int blocksPerAxisHere = (int)(world.BlocksPerAxis);
        if (m_surf && jumpPressed && !m_waterExitJump &&
            !IsSolidAt(world, ClampGrid((int)(Std.Lround(m_x + kWorldCenterX)), blocksPerAxisHere),
            waterCell + 1,
            ClampGrid((int)(Std.Lround(m_z + kWorldCenterZ)), blocksPerAxisHere)))
        {
            m_velocityY = jumpPowered ? kJumpSpeedReducedPowered : kJumpSpeedReduced;
            m_waterExitJump = true;
            m_jumpedOutOfWater = true;
            m_onGround = false;
        }
        else if (m_onGround && jumpPressed && !m_ecrase && !m_balloon && !m_nage && !m_surf &&
            (m_vehicleMode == VehicleMode.None || m_vehicleMode == VehicleMode.Skateboard))
        {
            // Real Decor.cpp:2913-2947 ground-jump gate: excludes every
            // other vehicle mode (Helico/Over/Jeep/Tank, already excluded
            // above by the VehicleMode check; Nage/Surf/Suspend don't exist
            // in this engine) -- only Skateboard gets its OWN distinct
            // velocity (kSkateboardJumpSpeed/Powered), not the headroom-
            // modulated Decor::IsNormalJump() values below, which apply to
            // ordinary (no-vehicle) Blupi only.
            bool strong = m_secretPower == SecretPower.Power;
            if (m_vehicleMode == VehicleMode.Skateboard)
            {
                m_velocityY = strong ? kSkateboardJumpSpeedPowered : kSkateboardJumpSpeed;
            }
            else if (HasJumpHeadroom(world, tempPassable))
            {
                m_velocityY = strong ? kJumpSpeedPowered : kJumpSpeed;
            }
            else
            {
                m_velocityY = strong ? kJumpSpeedReducedPowered : kJumpSpeedReduced;
            }
            m_onGround = false;
        }

        // The timed states share one count (the original's m_blupiTimeShield, Decor.cpp:5071-5205):
        // each active one takes it down a level at its own pace -- the shield every 5 ticks, the
        // power and Invert every 3, Cloud and Hide every 4, the balloon and the squash every 2 --
        // and every active one ends when it reaches 0. The powers' warning sounds at their levels.
        m_secretPowerJustWarned = false;
        m_invertJustExpired = false;
        int shieldBefore = m_timeShield;
        void CountDown(ref float accumulator, float tickSeconds)
        {
            accumulator += dt;
            while (accumulator >= tickSeconds && m_timeShield > 0)
            {
                accumulator -= tickSeconds;
                --m_timeShield;
            }
        };
        bool powered = m_secretPower != SecretPower.None;
        if (powered)
        {
            CountDown(ref m_secretPowerTimer, m_secretPower == SecretPower.Shield  ? kShieldTickSeconds
                : m_secretPower == SecretPower.Power ? kPowerTickSeconds
                : m_secretPower == SecretPower.Hide  ? kHideTickSeconds
                : kCloudTickSeconds);
        }
        if (m_invert)
        {
            CountDown(ref m_invertTimer, kInvertTickSeconds);
        }
        if (m_balloon)
        {
            CountDown(ref m_balloonTimer, kBalloonTickSeconds);
        }
        if (m_ecrase)
        {
            CountDown(ref m_ecraseTimer, kEcraseTickSeconds);
        }
        if (powered)
        {
            int warnLevel = m_secretPower == SecretPower.Shield ? kShieldWarnLevel
                : m_secretPower == SecretPower.Power  ? kPowerWarnLevel
                : m_secretPower == SecretPower.Hide   ? kHideWarnLevel
                : kCloudWarnLevel;
            m_secretPowerJustWarned = shieldBefore > warnLevel && m_timeShield <= warnLevel && m_timeShield > 0;
        }
        if (m_timeShield <= 0)
        {
            m_timeShield = 0;
            if (powered)
            {
                m_secretPower = SecretPower.None;
                m_secretPowerTimer = 0.0f;
            }
            if (m_invert)
            {
                m_invert = false;
                m_invertTimer = 0.0f;
                m_invertJustExpired = true;
            }
            if (m_balloon)
            {
                m_balloon = false;
                m_balloonTimer = 0.0f;
            }
            if (m_ecrase)
            {
                m_ecrase = false;
                m_ecraseTimer = 0.0f;
            }
        }

        // Helicopter/Overcraft (plan.md E3D-MIG-171): free vertical flight
        // instead of constant gravity -- lookUpHeld (real "Up" input)
        // ascends, crouchHeld (real "Down") descends, ramped via
        // kVehicleVerticalAccel rather than snapping instantly, matching
        // the real "accel 0.5" for both flying modes. Repurposes the same
        // two inputs that mean camera pitch on foot, the same "same input,
        // different meaning per mode" pattern already used for tempPassable
        // and Nage's own swim-up jump. Jeep/Tank/Skateboard are NOT flight
        // modes -- they fall through to the normal gravity path below,
        // matching the real source's own "uses the shared ground gravity/
        // Air path" note for Skateboard (and this session's decision not
        // to model Jeep/Tank's own real airborne-heavy-fall nuance).
        // Afloat: at the surface, neither diving nor jumping out (kSurfFloatHeight's comment).
        bool afloat = m_surf && !crouchHeld && !m_waterExitJump;
        float floatLine = (float)(waterCell) + kSurfFloatHeight;
        if (m_vehicleMode == VehicleMode.Overcraft)
        {
            // The overcraft hovers, it does not fly (Decor.cpp:3936-3967): Up or Jump climbs it
            // (1 px/tick each tick, to 5) only while the ground, or a lift, lies within
            // OVERHEIGHT (80 px) under his feet; otherwise it sinks back (1 px/tick every 2
            // ticks, to 12), faster with Down (5 px/tick each tick). Water is no ground: over it
            // the overcraft comes down into it.
            bool groundInReach = m_ridingLift || m_onGround || m_liftBelow;
            for (float depth = 2.0f / 64.0f; !groundInReach && depth < kOverHeight; depth += 0.25f)
            {
                groundInReach = IsPointSolid(world, m_x, m_y - depth, m_z, tempPassable, false);
            }
            if (!groundInReach)
            {
                groundInReach = IsPointSolid(world, m_x, m_y - (kOverHeight - 1.0f / 64.0f), m_z, tempPassable, false);
            }
            if ((lookUpHeld || jumpPressed) && groundInReach)
            {
                m_velocityY = Std.Min(m_velocityY + kOvercraftClimbAccel * dt, kOvercraftAscendSpeed);
            }
            else if (crouchHeld)
            {
                m_velocityY = Std.Max(m_velocityY - kOvercraftDiveAccel * dt, -kOvercraftDescendSpeed);
            }
            else
            {
                m_velocityY = Std.Max(m_velocityY - kVehicleVerticalAccel * dt, -kOvercraftDescendSpeed);
            }
        }
        else if (m_vehicleMode == VehicleMode.Helicopter)
        {
            // Up or Jump climbs (Decor.cpp:3725/3760: `m_blupiSpeedY <= -1.0 || m_keyPress & Jump`;
            // owner 2026-11-02: Left Ctrl should climb); Down descends; neither, he sinks at 1 px a
            // tick (kHelicopterMaxSpeed's comment, Decor.cpp:3724-3755). Each climbs or dives only
            // until its limit, a faster speed it does not cut back.
            if (lookUpHeld || jumpPressed)
            {
                if (m_velocityY < kHelicopterAscendSpeed)
                {
                    m_velocityY = Std.Min(m_velocityY + kVehicleVerticalAccel * dt, kHelicopterAscendSpeed);
                }
                // -0.5 becomes -1 at once (3732-3735): he lifts off at 1 px a tick.
                if (m_velocityY > 0.0f && m_velocityY < kHelicopterSink)
                {
                    m_velocityY = kHelicopterSink;
                }
            }
            else if (crouchHeld)
            {
                if (m_velocityY > -kHelicopterDescendSpeed)
                {
                    m_velocityY = Std.Max(m_velocityY - kVehicleVerticalAccel * dt, -kHelicopterDescendSpeed);
                }
            }
            else if (m_velocityY > -kHelicopterSink)
            {
                m_velocityY = Std.Max(m_velocityY - kHelicopterSinkAccel * dt, -kHelicopterSink);
            }
            else
            {
                m_velocityY = Std.Min(m_velocityY + kHelicopterSinkAccel * dt, -kHelicopterSink);
            }
        }
        else if (m_balloon)
        {
            // Wasp "balloon" status: Blupi RISES, he does not hold still --
            // a direct port of the real dedicated balloon-movement block at
            // Decor.cpp:4039-4058 (see kBalloonDuration's own comment for
            // the full real-source citation and the px/tick -> units/s
            // conversion behind these constants). Real "Up" is `m_blupiSpeedY
            // < 0.0` and real "Down" is `> 0.0`; this engine's own
            // Helicopter/Overcraft branch just above already established
            // lookUpHeld/crouchHeld as that same up/down pair, so the same
            // mapping is reused here rather than inventing a second one.
            float targetRise = (lookUpHeld || jumpPressed) ? kBalloonRiseSpeedFast
                : crouchHeld                ? 0.0f
                : kBalloonRiseSpeed;
            if (m_velocityY < targetRise)
            {
                m_velocityY = Std.Min(m_velocityY + kBalloonRiseAccel * dt, targetRise);
            }
            else if (m_velocityY > targetRise)
            {
                // Real Down-held case only ever decelerates a rise back toward
                // 0 (`if (m_blupiVitesseY < 0.0) m_blupiVitesseY += 1.0;`) --
                // it never accelerates downward, which a 0.0f target already
                // reproduces exactly.
                m_velocityY = Std.Max(m_velocityY - kBalloonRiseAccel * dt, targetRise);
            }
        }
        else if ((m_nage || m_surf) && !m_waterExitJump)
        {
            // Swimming (kSurfFloatHeight's comment): no gravity. Afloat at the surface he is held
            // on the float line: falling in, he falls on to it (clamped after the move); below
            // it he rises to it.
            if (afloat && m_y > floatLine)
            {
                m_velocityY = Std.Max(m_velocityY - kGravity * dt, kFallLimit);
            }
            else if (afloat)
            {
                m_velocityY = Std.Min(kSwimSpeed, (floatLine - m_y) / dt);
            }
            else
            {
                float target = (jumpPressed || lookUpHeld) ? kSwimSpeed
                    : crouchHeld                ? -kSwimSpeed
                    : moving                    ? 0.0f
                    : kSwimDriftSpeed;
                m_velocityY = m_velocityY < target ? Std.Min(m_velocityY + kSwimAccel * dt, target)
                    : Std.Max(m_velocityY - kSwimAccel * dt, target);
            }
        }
        else if ((m_vehicleMode == VehicleMode.Jeep || m_vehicleMode == VehicleMode.Tank) && !m_onGround)
        {
            // The heavy vehicles' fall (kHeavyVehicleGravity's comment).
            m_velocityY = Std.Max(m_velocityY - kHeavyVehicleGravity * dt, -kHeavyVehicleFallLimit);
        }
        else if (m_ecrase)
        {
            // Squashed he drifts down (kEcraseGroundMax's comment, Decor.cpp:4111-4121).
            if (m_velocityY > -kEcraseFallMax)
            {
                m_velocityY = Std.Max(m_velocityY - kEcraseGravity * dt, -kEcraseFallMax);
            }
        }
        else
        {
            m_velocityY = Std.Max(m_velocityY - kGravity * dt, kFallLimit);
        }
        // Real Decor::TestPath() equivalent, MERGED across all 3 axes in one
        // call (INFRA-005 follow-up, 2026-07-22, plan.md §7,
        // `REMAKE-ANALYSIS.md` P1-1): "compute the merged intended end
        // position, then resolve it once against terrain" -- the fix this
        // task originally shipped (2026-07-21) closed the airborne-wall-
        // clip gap but still used 3 sequential per-axis calls, an audited
        // deviation from that exact wording. One call now resolves the
        // real intended 3D delta (dx horizontal + dy vertical + dz
        // horizontal together), stopping Blupi against solid decor in ANY
        // direction uniformly (jump apex, Helicopter/Overcraft, balloon
        // rise, walking into a wall) with no per-mode branch needed --
        // still eliminates the old "ceiling-contamination" workaround for
        // the same reason as before (a single forward march has no pair of
        // independent ground/ceiling scans left to contaminate each
        // other). `checkSubcellHorizontal=true`/`checkSubcellVertical=
        // false` preserve both already-fixed, load-bearing behaviors this
        // one merged march must keep separate (see ResolveMove()'s own
        // header comment): thin WorldSelect/DemoPortal markers stay
        // correctly non-solid on horizontal contact, while thin Lava/
        // Crusher/Saw/Blitz/Drip still read as solid GROUND to stand on.
        // The wind at his middle (kWindSideSpeed's comment), not on a lift nor in the jeep, the
        // tank or on the skateboard; and only focused (Decor.cpp:2773, m_blupiFocus): not while he
        // takes a pickup, teleports or waves goodbye (BD-0072).
        ushort wind = 0;
        bool windTurned = false; // M3D-0005: a turned 110/114 pushes along -Z/+Z
        if (!m_ridingLift && m_vehicleMode != VehicleMode.Jeep && m_vehicleMode != VehicleMode.Tank &&
            m_vehicleMode != VehicleMode.Skateboard && !m_pickupFrozen && !m_teleporting && !m_bye)
        {
            int blocks = (int)(world.BlocksPerAxis);
            int wx = (int)(Std.Lround(m_x)) + kWorldCenterX;
            int wy = (int)(MathF.Floor(m_y + 28.0f / 64.0f));
            int wz = (int)(Std.Lround(m_z)) + kWorldCenterZ;
            if (wx >= 0 && wy >= 0 && wz >= 0 && wx < blocks && wy < blocks && wz < blocks)
            {
                wind = world.GetBlock((ushort)(wx), (ushort)(wy),
                    (ushort)(wz))
                    .Type;
                windTurned = (wind == 110 || wind == 114) &&
                    IsPlateRotated(world, (ushort)(wx), (ushort)(wy),
                    (ushort)(wz));
            }
        }
        m_inWind = BlockTypes.IsWind(wind);
        float windSide = wind == 110 ? -kWindSideSpeed * dt : wind == 114 ? kWindSideSpeed * dt : 0.0f;
        if (windTurned) dz += windSide;
        else dx += windSide;
        float windDy = wind == 118 ? kWindVerticalSpeed * dt : wind == 122 ? -kWindVerticalSpeed * dt : 0.0f;
        float dy = m_velocityY * dt + windDy;
        bool wasOnGroundBeforeMove = m_onGround; // landing this frame: StopJump
        float velocityYBeforeMove = m_velocityY;  // ... from a real fall, not a settle
        float bodyHalfWidth = MovementHalfWidth();
        MoveResult moveResult = ResolveMove(world, m_x, m_y, m_z, dx, dy, dz, tempPassable,
            /*checkSubcellHorizontal=*/true, /*checkSubcellVertical=*/false,
            bodyHalfWidth);

        // Step-up (FindColumnGroundY's own comment) is a separate,
        // explicitly CNA-only fallback tried only when grounded and the
        // real check above found a wall on that axis -- unchanged in
        // spirit from the pre-merge version, just applied to the ONE
        // merged result instead of 2 separate per-axis ones. Each axis's
        // own check uses the OTHER horizontal axis's raw merged-resolve
        // value (not the other axis's OWN step-up outcome, decided below)
        // for symmetry: both checks are independent "what if only this
        // axis steps up" queries against the same one shared march result.
        float newX = moveResult.X;
        float newZ = moveResult.Z;
        float newY = moveResult.Y;
        bool steppedUp = false;
        // With his body's width the step is met by its leading face: only a real step there (ground
        // higher than his feet, within the limit) lifts him; a wall stays a wall (OR-0017).
        var stepAhead = (float faceX, float faceZ) =>
        {
            float g = FindColumnGroundY(world, faceX, faceZ, m_y + kStepLimit, tempPassable);
            return bodyHalfWidth <= 0.0f || g > m_y + 0.001f ? g : -1.0f;
        };
        if (moveResult.BlockedX && dx != 0.0f && m_onGround)
        {
            float steppedGroundY =
                stepAhead(m_x + dx + (dx > 0.0f ? bodyHalfWidth : -bodyHalfWidth), moveResult.Z);
            if (steppedGroundY >= 0.0f && steppedGroundY <= m_y + kStepLimit)
            {
                newX = m_x + dx;
                if (steppedGroundY > newY)
                {
                    newY = steppedGroundY;
                    steppedUp = true;
                }
            }
        }
        if (moveResult.BlockedZ && dz != 0.0f && m_onGround)
        {
            float steppedGroundY =
                stepAhead(moveResult.X, m_z + dz + (dz > 0.0f ? bodyHalfWidth : -bodyHalfWidth));
            if (steppedGroundY >= 0.0f && steppedGroundY <= m_y + kStepLimit)
            {
                newZ = m_z + dz;
                if (steppedGroundY > newY)
                {
                    newY = steppedGroundY;
                    steppedUp = true;
                }
            }
        }

        // A fast jump met a ceiling (kJumpAieSpeed's comment): ouch, and JumpAie on landing.
        // Any other rise stopped by a ceiling taps it (Decor.cpp:2950-2961: channel 4 through
        // SoundEnviron by the ceiling's icon), the skateboard's too.
        if (moveResult.BlockedY && m_velocityY > kJumpAieSpeed && m_vehicleMode == VehicleMode.None && !m_nage &&
            !m_surf)
        {
            m_jumpAieArmed = true;
            m_headBumped = true;
        }
        else if (moveResult.BlockedY && m_velocityY > 0.0f &&
            (m_vehicleMode == VehicleMode.None || m_vehicleMode == VehicleMode.Skateboard) && !m_nage && !m_surf)
        {
            int blocksPerAxis = (int)(world.BlocksPerAxis);
            int cgx = ClampGrid((int)(Std.Lround(m_x + kWorldCenterX)), blocksPerAxis);
            int cgy = ClampGrid((int)(Std.Lround(newY)) + 1, blocksPerAxis);
            int cgz = ClampGrid((int)(Std.Lround(m_z + kWorldCenterZ)), blocksPerAxis);
            m_ceilingIcon = world.GetBlock((ushort)(cgx), (ushort)(cgy),
                (ushort)(cgz))
                .Type;
            m_ceilingTapped = true;
        }
        if (afloat && m_y >= floatLine && newY < floatLine)
        {
            newY = floatLine;
            m_velocityY = 0.0f;
        }
        m_x = newX;
        m_z = newZ;
        m_y = newY;
        if (moveResult.BlockedY)
        {
            m_velocityY = 0.0f;
        }
        // A step-up override needs its own fresh ground check (the merged
        // result's own `onGround` reflects the PRE-step-up trajectory) --
        // otherwise reuse the merged result directly, same as before.
        m_onGround = steppedUp ? IsPointSolid(world, newX, newY - 0.05f, newZ, tempPassable, false)
            : moveResult.OnGround;
        if (m_waterExitJump && (m_velocityY <= 0.0f || m_onGround))
        {
            m_waterExitJump = false;
        }

        // Vertigo (Decor.cpp ~4880-4935, 5040-5050): standing still at a ledge with his front
        // foot over the void and the back one on the ground, Blupi teeters for 16 ticks, then
        // steps back 4 px a tick for 3 ticks. With the void behind him instead he steps forward
        // 4 px a tick for 5 ticks, Advance, with the teeter's sound (Decor.cpp:4935-4943, 3657-3664,
        // 5064). Walking, jumping or a vehicle cuts it short. The helicopter and the overcraft,
        // landed, take the same probes but recede at once without teetering and advance without
        // the sound (4908-4912, 4938-4940); a jeep, tank or skateboard stopped with one wheel over
        // the void rolls on 5 px a tick for 10 ticks the way it faces -- off the ledge if that is
        // where it faces (4944-5030, 3667-3680; BD-0020).
        {
            const float kFoot = 0.15f;                   // the original's feet, +/-5 of 60 px, a little wider
            const float kRecedeSpeed = 4.0f * 20.0f / 64.0f;
            const float kRollSpeed = 5.0f * 20.0f / 64.0f;
            bool hover = m_vehicleMode == VehicleMode.Helicopter || m_vehicleMode == VehicleMode.Overcraft;
            bool roller = m_vehicleMode == VehicleMode.Jeep || m_vehicleMode == VehicleMode.Tank ||
                m_vehicleMode == VehicleMode.Skateboard;
            // On a lift he is on the ground though the move fell him a little: the host snaps him
            // back onto it after Step() (RideLift).
            bool grounded = m_onGround || (m_ridingLift && m_velocityY <= 0.0f);
            bool standing = grounded && !moving && (!IsInVehicle() || hover) && !m_balloon && !m_ecrase &&
                !m_nage && !m_surf && !holdingCrate && !pushingCrate;
            // Not on a lift: the original measures a lift's own edges there (AscenseurVertigo).
            bool parked = m_onGround && !moving && roller && !m_balloon && !m_ecrase && !m_ridingLift;
            float rx = MathF.Sin(m_yaw);
            float rz = -MathF.Cos(m_yaw);
            if (!parked && !(roller && m_rollTimer > 0.0f && !moving))
            {
                m_rollTimer = 0.0f;
            }
            if (m_rollTimer > 0.0f)
            {
                // Rolling on: only a wall stops it; past the edge it falls.
                m_rollTimer -= dt;
                float ax = m_x + rx * kRollSpeed * dt;
                float az = m_z + rz * kRollSpeed * dt;
                if (!IsPointSolid(world, ax, m_y + 0.05f, az, tempPassable, true))
                {
                    m_x = ax;
                    m_z = az;
                }
            }
            else if (parked)
            {
                // The wheels: 2-18 px in from each side for the jeep and the tank, 12-19 for the
                // skateboard (Decor.cpp:4956-4965, 5016-5025), here their middles.
                float wheel = (m_vehicleMode == VehicleMode.Skateboard ? 30.0f - 15.5f : 30.0f - 10.0f) / 64.0f;
                bool frontVoid = !IsPointSolid(world, m_x + rx * wheel, m_y - 0.05f, m_z + rz * wheel, tempPassable, false);
                bool backVoid = !IsPointSolid(world, m_x - rx * wheel, m_y - 0.05f, m_z - rz * wheel, tempPassable, false);
                if (frontVoid != backVoid)
                {
                    m_rollTimer = 10.0f / 20.0f;
                }
            }
            float fx = MathF.Sin(m_yaw);
            float fz = -MathF.Cos(m_yaw);
            // On a plain lift the ground is the lift's top, and his feet are 26 px in from its
            // edges (AscenseurVertigo; SetLiftUnder's comment, BD-0047).
            bool onPlainLift = m_ridingLift && !m_liftUnderConveyor;
            float foot = onPlainLift ? 0.5f - 26.0f / 64.0f : kFoot;
            var groundUnder = (float px, float pz) =>
            {
                if (onPlainLift)
                {
                    return MathF.Abs(px - m_liftUnderX) <= 0.5f && MathF.Abs(pz - m_liftUnderZ) <= 0.5f;
                }
                return IsPointSolid(world, px, m_y - 0.05f, pz, tempPassable, false);
            };
            if (!standing)
            {
                m_vertigoTimer = 0.0f;
                m_recedeTimer = 0.0f;
                m_advanceTimer = 0.0f;
            }
            else if (m_advanceTimer > 0.0f)
            {
                m_advanceTimer -= dt;
                float ax = m_x + fx * kRecedeSpeed * dt;
                float az = m_z + fz * kRecedeSpeed * dt;
                if (!IsPointSolid(world, ax, m_y + 0.05f, az, tempPassable, true) && groundUnder(ax, az))
                {
                    m_x = ax;
                    m_z = az;
                }
            }
            else if (m_recedeTimer > 0.0f)
            {
                m_recedeTimer -= dt;
                float bx = m_x - fx * kRecedeSpeed * dt;
                float bz = m_z - fz * kRecedeSpeed * dt;
                if (!IsPointSolid(world, bx, m_y + 0.05f, bz, tempPassable, true) && groundUnder(bx, bz))
                {
                    m_x = bx;
                    m_z = bz;
                }
            }
            else if (m_vertigoTimer > 0.0f)
            {
                m_vertigoTimer -= dt;
                if (m_vertigoTimer <= 0.0f)
                {
                    m_recedeTimer = 3.0f / 20.0f;
                }
            }
            else if (!groundUnder(m_x + fx * foot, m_z + fz * foot) && groundUnder(m_x - fx * foot, m_z - fz * foot))
            {
                if (hover)
                {
                    m_recedeTimer = 3.0f / 20.0f; // no teeter, no sound
                }
                else
                {
                    m_vertigoTimer = 16.0f / 20.0f;
                    m_vertigoStarted = true;
                }
            }
            else if (groundUnder(m_x + fx * foot, m_z + fz * foot) && !groundUnder(m_x - fx * foot, m_z - fz * foot))
            {
                m_advanceTimer = 5.0f / 20.0f;
                m_vertigoStarted = !hover; // channel 6, as the teeter's, on foot
            }
        }

        // His reactions (kJumpAieSpeed's comment): cut short as soon as he moves or leaves the
        // ground; the Oufs armed by their causes and played when he next stands idle.
        {
            var startReaction = (AnimState reaction, float duration) =>
            {
                TriggerReaction(reaction, duration);
            };
            if (m_reactionTimer > 0.0f)
            {
                m_reactionTimer = moving || !m_onGround || crouchHeld || lookUpHeld ? 0.0f : m_reactionTimer - dt;
            }
            // The poses between moves, on foot and out of the water: landing, and stopping after
            // a walk (a reaction already playing goes on).
            bool onFoot = !IsInVehicle() && !m_nage && !m_surf && !m_balloon && !m_ecrase;
            const float kLandingSpeed = 2.0f; // blocks a second: a fall, not a placed Blupi settling
            if (onFoot && m_onGround && !wasOnGroundBeforeMove && velocityYBeforeMove < -kLandingSpeed && !moving &&
                !crouchHeld && !lookUpHeld && m_reactionTimer <= 0.0f)
            {
                startReaction(AnimState.StopJump, kStopJumpDuration);
            }
            if (onFoot && m_onGround && !moving && !crouchHeld && !lookUpHeld && m_marchSeconds >= kStopMarchAfter &&
                m_reactionTimer <= 0.0f)
            {
                startReaction(AnimState.StopMarch, kStopMarchDuration);
            }
            m_marchSeconds = onFoot && m_onGround && moving && !pushingCrate && !holdingCrate ? m_marchSeconds + dt
                : 0.0f;
            if (m_jumpAieArmed && m_onGround)
            {
                m_jumpAieArmed = false;
                if (!moving)
                {
                    startReaction(AnimState.JumpAie, kJumpAieDuration);
                }
            }
            bool inWater = m_surf || m_nage;
            if (inWater && m_oufArmed != AnimState.Ouf1a)
            {
                ArmOuf(AnimState.Ouf1a);
            }
            if (pushingCrate && !m_wasPushingCrate)
            {
                ArmOuf(AnimState.Ouf1b);
            }
            m_wasPushingCrate = pushingCrate;
            if (holdingCrate && moving && m_oufArmed != AnimState.Ouf3)
            {
                ArmOuf(AnimState.Ouf3);
            }
            // Walking on disarms it (the original's March; jumping and falling do not), a taunt
            // excepted (Decor.cpp:6321-6324).
            bool tauntArmed = m_oufArmed == AnimState.Mockery || m_oufArmed == AnimState.Mockeryi ||
                m_oufArmed == AnimState.Mockeryp;
            if (moving && (m_onGround || IsInVehicle()) && !pushingCrate && !holdingCrate && !inWater && !tauntArmed)
            {
                m_oufArmed = AnimState.Stop;
            }
            if (m_oufArmed != AnimState.Stop)
            {
                m_oufTime += dt;
            }
            bool idle = m_onGround && !moving && !IsInVehicle() && !m_balloon && !m_ecrase && !inWater &&
                !pushingCrate && !holdingCrate && !crouchHeld && !lookUpHeld && !m_turning &&
                m_vertigoTimer <= 0.0f && m_recedeTimer <= 0.0f && !m_mockeryActive &&
                m_reactionTimer <= 0.0f;
            if (idle && m_oufArmed != AnimState.Stop)
            {
                switch (m_oufArmed)
                {
                    case AnimState.Ouf1a:
                    case AnimState.Ouf1b:
                    if (m_oufTime > kOuf1After)
                    {
                        startReaction(m_oufArmed, kOuf1Duration);
                    }
                    break;
                    case AnimState.Ouf3:
                    if (m_oufTime > kOuf3After)
                    {
                        startReaction(m_oufArmed, kOuf3Duration);
                    }
                    break;
                    case AnimState.Ouf4:
                    if (m_oufTime < kOuf4Within)
                    {
                        startReaction(m_oufArmed, kOuf4Duration);
                    }
                    break;
                    case AnimState.Ouf5:
                    if (m_oufTime > kOuf5After && m_oufTime < kOuf5Within)
                    {
                        startReaction(m_oufArmed, kOuf5Duration);
                    }
                    break;
                    case AnimState.Mockery:
                    case AnimState.Mockeryi:
                    case AnimState.Mockeryp:
                    if (m_oufTime < kMockeryWithin)
                    {
                        TriggerMockery(m_oufArmed);
                    }
                    break;
                    default:
                    break;
                }
                m_oufArmed = AnimState.Stop;
            }
        }

        UpdateAnim(moving, crouchHeld, lookUpHeld, dt, pushingCrate, holdingCrate);
    }

    private void UpdateAnim(bool moving, bool crouchHeld, bool lookUpHeld, float dt, bool pushingCrate = false, bool holdingCrate = false)
    {
        // Real SOUND-017/030/031 one-shot cues (plan.md, added 2026-07-20):
        // ch7/ch21 fire once, real Config::ScaleTime(4)=4 ticks=0.2s after
        // entering Down/Up (Decor.cpp:3278-3287); ch20 fires once on the
        // real Down->Stop transition specifically (Decor.cpp:3628-3633,
        // gated there on m_blupiSpeedX==0 && m_blupiSpeedY==0 -- this
        // engine's own crouchHeld ternary already IS that exact edge: Down
        // only ever transitions to Stop, never March, while crouchHeld is
        // still literally held, so the real gate needs no separate
        // modeling here). Cleared every call; the caller consumes
        // EventsThisFrame() once per frame (INFRA-007, plan.md §7).
        m_eventsThisFrame.Clear();
        if (m_vertigoStarted)
        {
            m_eventsThisFrame.Add(new Event(EventKind.VertigoStarted));
            m_vertigoStarted = false;
        }
        if (m_barGrabbed)
        {
            m_eventsThisFrame.Add(new Event(EventKind.BarGrabbed));
            m_barGrabbed = false;
        }
        if (m_barJumpedOff)
        {
            m_eventsThisFrame.Add(new Event(EventKind.BarJumpedOff));
            m_barJumpedOff = false;
        }
        if (m_headBumped)
        {
            m_eventsThisFrame.Add(new Event(EventKind.HeadBumped));
            m_headBumped = false;
        }
        if (m_ceilingTapped)
        {
            m_eventsThisFrame.Add(new Event(EventKind.CeilingTapped));
            m_ceilingTapped = false;
        }
        bool reactionStarted = m_reactionStarted;
        m_reactionStarted = false;

        // Vehicle-mode Stop/March selection (plan.md BLUPI-037/038/047/058/
        // 069/084/088/091/094, found 2026-07-18) -- each mode has its own
        // real icon pair; falls through to the base Stop/March for
        // VehicleMode::None (never actually reached below, since the
        // ternary chain only calls this from the IsInVehicle() branch, but
        // keeps the lambda total/safe). Skateboard additionally splits into
        // its own real JumpSkate/AirSkate airborne variants (ACTION_JUMPSKATE/
        // ACTION_AIRSKATE, table_blupi actions 40/41), wired 2026-07-19 --
        // the only vehicle mode with a distinct airborne icon pair, mirroring
        // the base Jump/Air ascending-vs-falling split below.
        // On a lift (the caller's SetRidingLift, the original's m_blupiTransport) and not rising,
        // he stands for his clip: the lift is no ground to this step, which ends a frame's fall
        // below it before RideLift() puts him back, and played Air while he rode (OR-0018). Only
        // the clip: the riding itself stays as it is (D52-D57).
        bool standsForClip = m_onGround || (m_ridingLift && m_velocityY <= 0.0f);
        // The original plays Jump for its first 3 ticks, then Air (Decor.cpp:2922-2928); the rising
        // lasts longer here, which looped the 3-frame clip. OR-0083.
        if (standsForClip) m_riseClipSeconds = 0.0f;
        else if (m_velocityY > 0.0f) m_riseClipSeconds += dt;
        bool jumpClip = m_velocityY > 0.0f && m_riseClipSeconds <= 3.0f / 20.0f;
        var vehicleAnimState = () =>
        {
            switch (m_vehicleMode)
            {
                case VehicleMode.Helicopter: return moving ? AnimState.MarchHelico : AnimState.StopHelico;
                case VehicleMode.Jeep:       return moving ? AnimState.MarchJeep   : AnimState.StopJeep;
                case VehicleMode.Tank:       return moving ? AnimState.MarchTank   : AnimState.StopTank;
                case VehicleMode.Skateboard:
                if (!standsForClip)
                {
                    return jumpClip ? AnimState.JumpSkate : AnimState.AirSkate;
                }
                if (moving && m_moveInput == 0.0f && MathF.Abs(m_vehicleSpeed) > kMoveSpeed * (5.0f / 8.0f))
                {
                    return AnimState.SlowdownSkate;
                }
                return moving ? AnimState.MarchSkate : AnimState.StopSkate;
                case VehicleMode.Overcraft:  return moving ? AnimState.MarchOver   : AnimState.StopOver;
                default: return moving ? AnimState.March : AnimState.Stop;
            }
        };

        // Precedence: Teleporting/Balloon/Ecrase/Hide/Nage/Surf/vehicle
        // (each a real GalaxyEggbert::Def::BlupiAction status with only ONE real animation
        // regardless of grounded/airborne, see the AnimState enum's own
        // comment) beat the normal ground/air cascade entirely: airborne
        // beats crouch/look-up beats moving beats
        // idle. Airborne itself splits Jump (ascending) vs Air (falling/
        // apex) by velocity sign -- see the AnimState enum's own comment
        // for the 3D velocity-sign adaptation.
        AnimState newState = m_ghost ? (moving ? AnimState.March : AnimState.Stop)
        // The life-loss window is the original's Hide action: BlupiStep runs every tick and
        // BlupiSearchIcon draws table_blupi's Hide (276-284, Blupi turning on the spot) until
        // the life's icon reaches him (Decor.cpp:6381, 5070, 794-842, 10255; item 4 of
        // plans/audit/animation_coverage.md, 2026-11-07).
            : m_deathLossVoyageActive ? AnimState.Hide
            : m_deathLocked ? AnimState.DeathLocked
            : m_bye ? AnimState.Bye
            : m_oneShotAnimActive ? m_oneShotAnimState
            : m_pickupFrozen ? AnimState.PickupBusy
            : m_teleporting ? AnimState.Teleporting
            : m_balloon     ? AnimState.Balloon
            : m_ecrase      ? (moving ? AnimState.MarchEcrase : AnimState.StopEcrase)
            : m_nage        ? (moving ? AnimState.MarchNage : AnimState.StopNage)
            : m_surf        ? (moving ? AnimState.MarchSurf : AnimState.StopSurf)
            : m_suspended   ? (m_barJumpTicks >= 0.0f ? AnimState.JumpSuspend
            : moving                ? AnimState.MarchSuspend
            : AnimState.StopSuspend)
            : IsInVehicle() ? vehicleAnimState()
            : pushingCrate  ? AnimState.Push
            : holdingCrate  ? (moving ? AnimState.Pop : AnimState.StopPop)
            : m_turning && standsForClip && !moving ? AnimState.Turn
            : m_recedeTimer > 0.0f ? AnimState.Recede
            : m_advanceTimer > 0.0f ? AnimState.Advance
            : m_vertigoTimer > 0.0f ? AnimState.Vertigo
            : m_mockeryActive ? m_mockeryVariant
            : m_reactionTimer > 0.0f ? m_reaction
            : !standsForClip ? (jumpClip ? AnimState.Jump : AnimState.Air)
            : crouchHeld    ? AnimState.Down
            : lookUpHeld    ? AnimState.Up
            : moving        ? AnimState.March
            : AnimState.Stop;
        // In the wind he struggles (Decor.cpp:2128-2138): standing, he teeters; walking, he
        // leans into it.
        if (!m_ghost && m_inWind && m_vehicleMode != VehicleMode.Helicopter && m_vehicleMode != VehicleMode.Overcraft)
        {
            newState = newState == AnimState.Stop    ? AnimState.Vertigo
                : newState == AnimState.March ? AnimState.Push
                : newState;
        }
        if (reactionStarted && newState == m_reaction)
        {
            m_eventsThisFrame.Add(new Event(EventKind.ReactionStarted));
        }
        if (newState != m_animState)
        {
            if (m_animState == AnimState.Down && newState == AnimState.Stop)
            {
                m_eventsThisFrame.Add(new Event(EventKind.DownReleaseSoundFired));
            }
            // The original's turn about plays channel 5 (Decor.cpp:3364-3371); in 3D he turns in
            // place, the Turn clip.
            if (newState == AnimState.Turn)
            {
                m_eventsThisFrame.Add(new Event(EventKind.TurnStarted));
            }
            // Each time he takes hold of a crate or starts pulling it (Decor.cpp:3291-3323).
            if (newState == AnimState.StopPop || newState == AnimState.Pop)
            {
                m_eventsThisFrame.Add(new Event(EventKind.CrateGripped));
            }
            m_animState = newState;
            m_animPhase = 0;
            m_animTimer = 0.0f;
            m_animStateTimer = 0.0f;
            return;
        }

        m_animTimer += dt;
        float frameDuration = 1.0f / kAnimFps;
        if (m_animTimer >= frameDuration)
        {
            m_animTimer -= frameDuration;
            ++m_animPhase;
            // Stop's idle cycle taps (channel 37) at these ticks of its 330 (Decor.cpp:2371-2378).
            if (m_animState == AnimState.Stop)
            {
                ReadOnlySpan<int> kTaps = [125, 129, 135, 139, 215, 219, 225, 229, 235, 239, 245, 249,
                255, 259, 265, 269];
                int k = m_animPhase % 330;
                foreach (int tap in kTaps)
                {
                    if (k == tap)
                    {
                        m_eventsThisFrame.Add(new Event(EventKind.IdleFidget));
                    }
                }
            }
            // Hanging still, StopSuspend's at ticks 118, 230 and 278 of its 328 (channel 36,
            // Decor.cpp:2379-2382).
            if (m_animState == AnimState.StopSuspend)
            {
                int k = m_animPhase % 328;
                if (k == 118 || k == 230 || k == 278)
                {
                    m_eventsThisFrame.Add(new Event(EventKind.BarIdleFidget));
                }
            }
        }

        float previousStateTimer = m_animStateTimer;
        m_animStateTimer += dt;
        if (previousStateTimer < kDownUpSoundDelay && m_animStateTimer >= kDownUpSoundDelay)
        {
            if (m_animState == AnimState.Down)
            {
                m_eventsThisFrame.Add(new Event(EventKind.DownEntrySoundFired));
            }
            else if (m_animState == AnimState.Up)
            {
                m_eventsThisFrame.Add(new Event(EventKind.UpEntrySoundFired));
            }
        }
    }

    // The frame the state's icon table stops at once played (Tables::table_blupi's third
    // column, Decor.cpp:2397: Air holds its 5th icon, Down its 3rd, owner 2026-11-02: the
    // crouch pumped up and down like kick-starting a motorbike), or -1 when it loops.
    // The host holds the 3D clip there too.
    public int GetAnimHoldFrame()
    {
        // Tables::table_blupi's third column: Air {169,26,170,170,27} stops at 27 (index 4) and
        // Down {33,34,35} at 35 (index 2), Decor.cpp:2393-2400; every other table loops.
        switch (m_animState)
        {
            case AnimState.Air: return 4;
            case AnimState.Down: return 2;
            default: return -1;
        }
    }

    // The icon as the real frame tables have it: -1 on the frames real
    // mobile-eggbert draws nothing (Teleporting's, Clear2, Clear3's tail),
    // where GetAnimIcon() shows the idle icon for the HUD indicator.
    public int GetRawAnimIcon()
    {
        switch (m_animState)
        {
            case AnimState.March:
            return kMarchFrames[m_animPhase % kMarchFrames.Length];
            case AnimState.Jump:
            return kJumpFrames[m_animPhase % kJumpFrames.Length];
            case AnimState.Air:
            return kAirFrames[Std.Min(m_animPhase, GetAnimHoldFrame())];
            case AnimState.Down:
            return kDownFrames[Std.Min(m_animPhase, GetAnimHoldFrame())];
            case AnimState.Up:
            return kUpFrames[m_animPhase % kUpFrames.Length];
            case AnimState.StopEcrase:
            return kStopEcraseFrames[m_animPhase % kStopEcraseFrames.Length];
            case AnimState.MarchEcrase:
            return kMarchEcraseFrames[m_animPhase % kMarchEcraseFrames.Length];
            case AnimState.Balloon:
            return kBalloonFrames[m_animPhase % kBalloonFrames.Length];
            case AnimState.Teleporting:
            return kTeleportingFrames[m_animPhase % kTeleportingFrames.Length];
            case AnimState.DeathLocked:
            {
                // Real per-cause hurt-sprite frame table, added 2026-07-16 (see kClear1Frames'
                // own comment for the transcription method/approval).
                int icon = default;
                switch (m_deathCause)
                {
                    case DeathCause.Clear1:
                    icon = kClear1Frames[m_animPhase % kClear1Frames.Length];
                    break;
                    case DeathCause.Clear2:
                    icon = kClear2Frames[m_animPhase % kClear2Frames.Length];
                    break;
                    case DeathCause.Clear3:
                    icon = kClear3Frames[m_animPhase % kClear3Frames.Length];
                    break;
                    case DeathCause.Clear4:
                    icon = kClear4Frames[m_animPhase % kClear4Frames.Length];
                    break;
                    case DeathCause.Glu:
                    icon = kGluFrames[m_animPhase % kGluFrames.Length];
                    break;
                    case DeathCause.Drown:
                    default:
                    icon = kDrownFrames[m_animPhase % kDrownFrames.Length];
                    break;
                }
                return icon; // -1 = real invisible frame (Clear2, Clear3's tail)
            }
            case AnimState.PickupBusy:
            {
                // Real per-kind pickup-freeze busy-animation frames, added 2026-07-16 (same
                // transcription as DeathLocked above).
                switch (m_pickupFreezeKind)
                {
                    case PickupFreezeKind.Sucette:
                    return kSucetteFrames[m_animPhase % kSucetteFrames.Length];
                    case PickupFreezeKind.Drink:
                    return kDrinkFrames[m_animPhase % kDrinkFrames.Length];
                    case PickupFreezeKind.Charge:
                    default:
                    return kChargeFrames[m_animPhase % kChargeFrames.Length];
                }
            }
            case AnimState.StopHelico:
            return kStopHelicoFrames[m_animPhase % kStopHelicoFrames.Length];
            case AnimState.MarchHelico:
            return kMarchHelicoFrames[m_animPhase % kMarchHelicoFrames.Length];
            case AnimState.StopJeep:
            return kStopJeepFrames[m_animPhase % kStopJeepFrames.Length];
            case AnimState.MarchJeep:
            return kMarchJeepFrames[m_animPhase % kMarchJeepFrames.Length];
            case AnimState.StopTank:
            return kStopTankFrames[m_animPhase % kStopTankFrames.Length];
            case AnimState.MarchTank:
            return kMarchTankFrames[m_animPhase % kMarchTankFrames.Length];
            case AnimState.StopSkate:
            return kStopSkateFrames[m_animPhase % kStopSkateFrames.Length];
            case AnimState.MarchSkate:
            return kMarchSkateFrames[m_animPhase % kMarchSkateFrames.Length];
            case AnimState.JumpSkate:
            return kJumpSkateFrames[m_animPhase % kJumpSkateFrames.Length];
            case AnimState.AirSkate:
            return kAirSkateFrames[m_animPhase % kAirSkateFrames.Length];
            case AnimState.SlowdownSkate:
            return kSlowdownSkateFrames[m_animPhase % kSlowdownSkateFrames.Length];
            case AnimState.StopOver:
            return kStopOverFrames[m_animPhase % kStopOverFrames.Length];
            case AnimState.MarchOver:
            return kMarchOverFrames[m_animPhase % kMarchOverFrames.Length];
            case AnimState.StopNage:
            return kStopNageFrames[m_animPhase % kStopNageFrames.Length];
            case AnimState.MarchNage:
            return kMarchNageFrames[m_animPhase % kMarchNageFrames.Length];
            case AnimState.StopSurf:
            return kStopSurfFrames[m_animPhase % kStopSurfFrames.Length];
            case AnimState.MarchSurf:
            return kMarchSurfFrames[m_animPhase % kMarchSurfFrames.Length];
            case AnimState.StopSuspend:
            return kStopSuspendFrames[m_animPhase % kStopSuspendFrames.Length];
            case AnimState.MarchSuspend:
            return kMarchSuspendFrames[m_animPhase % kMarchSuspendFrames.Length];
            case AnimState.JumpSuspend:
            return kJumpSuspendFrames[m_animPhase % kJumpSuspendFrames.Length];
            case AnimState.Non:
            return kNonFrames[m_animPhase % kNonFrames.Length];
            case AnimState.Hide:
            return kHideFrames[m_animPhase % kHideFrames.Length];
            case AnimState.Push:
            return kPushFrames[m_animPhase % kPushFrames.Length];
            case AnimState.StopPop:
            return kStopPopFrames[m_animPhase % kStopPopFrames.Length];
            case AnimState.Pop:
            return kPopFrames[m_animPhase % kPopFrames.Length];
            case AnimState.Win:
            return kWinFrames[m_animPhase % kWinFrames.Length];
            case AnimState.Turn:
            return kTurnFrames[m_animPhase % kTurnFrames.Length];
            case AnimState.Vertigo:
            return kVertigoFrames[m_animPhase % kVertigoFrames.Length];
            case AnimState.Advance:
            return kAdvanceFrames[m_animPhase % kAdvanceFrames.Length];
            case AnimState.Recede:
            return kRecedeFrames[m_animPhase % kRecedeFrames.Length];
            case AnimState.JumpAie:
            return kJumpAieFrames[m_animPhase % kJumpAieFrames.Length];
            case AnimState.Ouf1a:
            return kOuf1Frames[m_animPhase % kOuf1Frames.Length];
            case AnimState.Ouf1b:
            return kOuf1Frames[m_animPhase % kOuf1Frames.Length];
            case AnimState.Ouf3:
            return kOuf3Frames[m_animPhase % kOuf3Frames.Length];
            case AnimState.Ouf4:
            return kOuf4Frames[m_animPhase % kOuf4Frames.Length];
            case AnimState.Ouf2:
            return kOuf2Frames[m_animPhase % kOuf2Frames.Length];
            case AnimState.Ouf5:
            return kOuf5Frames[m_animPhase % kOuf5Frames.Length];
            case AnimState.StopMarch:
            return kStopMarchFrames[m_animPhase % kStopMarchFrames.Length];
            case AnimState.StopJump:
            return kStopJumpFrames[m_animPhase % kStopJumpFrames.Length];
            case AnimState.Bye:
            return kByeFrames[m_animPhase % kByeFrames.Length];
            case AnimState.Switch:
            return kSwitchFrames[m_animPhase % kSwitchFrames.Length];
            case AnimState.FireTank:
            return kFireTankFrames[m_animPhase % kFireTankFrames.Length];
            case AnimState.HelicoGlu:
            return kHelicoGluFrames[m_animPhase % kHelicoGluFrames.Length];
            case AnimState.TakeDynamite:
            return kTakeDynamiteFrames[m_animPhase % kTakeDynamiteFrames.Length];
            case AnimState.PutDynamite:
            return kPutDynamiteFrames[m_animPhase % kPutDynamiteFrames.Length];
            case AnimState.TakeSkate:
            return kTakeSkateFrames[m_animPhase % kTakeSkateFrames.Length];
            case AnimState.DeposeSkate:
            return kDeposeSkateFrames[m_animPhase % kDeposeSkateFrames.Length];
            case AnimState.Mockery:
            return kMockeryFrames[m_animPhase % kMockeryFrames.Length];
            case AnimState.Mockeryi:
            return kMockeryiFrames[m_animPhase % kMockeryiFrames.Length];
            case AnimState.Mockeryp:
            return kMockerypFrames[m_animPhase % kMockerypFrames.Length];
            case AnimState.Stop:
            default:
            return kStopFrames[m_animPhase % kStopFrames.Length];
        }
    }

    public int GetAnimIcon()
    {
        // -1 = real invisible frame (see kTeleportingFrames' own comment); the HUD indicator has no
        // "draw nothing" mechanism, so it shows the idle icon there instead.
        int icon = GetRawAnimIcon();
        return icon >= 0 ? icon : kStopFrames[0];
    }

    // True exactly when GetAnimIcon()'s current value indexes into
    // element.png rather than blupi.png -- real mobile-eggbert's
    // BlupiSearchIcon() (Decor.cpp) selects the sheet per-action, not
    // per-controller: only Clear1/Clear2/Clear3/Glu (of the states this
    // engine currently animates -- Electro, the 5th real element.png
    // case, has no modeled mechanic yet) use element.png; every other
    // wired AnimState, including DeathLocked's own Clear4/Drown causes,
    // uses blupi.png. A caller that always assumes blupi.png (e.g. the
    // HUD's interim animation-state indicator) shows the wrong sprite
    // for exactly these 4 causes.
    public bool AnimIconUsesElementSheet()
    {
        // Real BlupiSearchIcon() channel rule (mobile-eggbert-reference/08-animations.md §2's own
        // "Channel selection" note, verified directly against Decor.cpp): only Clear1/Clear2/
        // Clear3/Glu/Electro use element.png -- everything else, including DeathLocked's own
        // Clear4/Drown causes, uses blupi.png. Electro has no modeled mechanic in this engine yet
        // (see AnimState's own class comment), so it never reaches m_animState here.
        if (m_animState != AnimState.DeathLocked)
        {
            return false;
        }
        return m_deathCause == DeathCause.Clear1 || m_deathCause == DeathCause.Clear2 ||
            m_deathCause == DeathCause.Clear3 || m_deathCause == DeathCause.Glu;
    }

    // GetAnimIcon()'s value with the real direction-mirror step applied
    // (table_mirror, BLUPI-079, added 2026-07-20, Decor.cpp:2412-2449)
    // -- real source substitutes the mirrored icon whenever
    // GalaxyEggbert::Def::Direction::Left (base data is right-facing by convention),
    // flipped again by m_blupiInvert. This engine has no discrete
    // left/right facing, only a continuous 3D yaw -- approximated via
    // the same std::sin(yaw)-sign convention GalaxyEggbertGame.cpp
    // already uses for blupiFacingDX (a deliberate approximation for
    // this temporary debug-icon consumer, not a claim that "facing
    // left" is precisely defined in a free 3D camera). Deliberately
    // does NOT model the 3 StopSuspend-specific remaps inside the same
    // real block (144->158 etc.) -- that AnimState doesn't exist here
    // (BLUPI-101).
    public int GetDisplayAnimIcon()
    {
        // Real table_mirror (Tables.cpp:413-447), transcribed verbatim.
        ReadOnlySpan<int> kMirror = [
            4, 3, 2, 1, 0, 11, 12, 13, 14, 15,
        16, 5, 6, 7, 8, 9, 10, 20, 21, 22,
        17, 18, 19, 24, 23, 25, 30, 31, 32, 29,
        26, 27, 28, 36, 37, 38, 33, 34, 35, 40,
        39, 41, 42, 43, 45, 44, 46, 47, 48, 55,
        56, 57, 58, 59, 60, 49, 50, 51, 52, 53,
        54, 66, 67, 68, 69, 70, 61, 62, 63, 64,
        65, 75, 74, 73, 72, 71, 82, 83, 84, 85,
        86, 87, 76, 77, 78, 79, 80, 81, 92, 91,
        90, 89, 88, 99, 100, 101, 102, 103, 104, 93,
        94, 95, 96, 97, 98, 109, 108, 107, 106, 105,
        120, 119, 118, 117, 116, 115, 114, 113, 112, 111,
        110, 127, 128, 129, 130, 131, 132, 121, 122, 123,
        124, 125, 126, 134, 133, 139, 140, 141, 142, 135,
        136, 137, 138, 147, 148, 149, 150, 143, 144, 145,
        146, 155, 154, 153, 152, 151, 159, 160, 161, 156,
        157, 158, 162, 163, 164, 167, 168, 165, 166, 173,
        174, 175, 176, 169, 170, 171, 172, 181, 180, 179,
        178, 177, 188, 189, 190, 191, 192, 193, 182, 183,
        184, 185, 186, 187, 201, 202, 203, 204, 205, 206,
        207, 194, 195, 196, 197, 198, 199, 200, 209, 208,
        216, 217, 218, 219, 220, 221, 210, 211, 212, 213,
        214, 215, 222, 223, 224, 225, 226, 227, 228, 229,
        230, 231, 232, 233, 234, 235, 236, 250, 249, 248,
        247, 246, 245, 244, 243, 242, 241, 240, 239, 238,
        237, 252, 251, 255, 256, 253, 254, 257, 258, 259,
        260, 261, 262, 285, 286, 287, 266, 267, 270, 269,
        268, 271, 272, 273, 275, 274, 276, 277, 278, 279,
        280, 281, 282, 283, 284, 263, 264, 265, 288, 289,
        290, 291, 292, 293, 294, 295, 303, 304, 305, 306,
        307, 308, 309, 296, 297, 298, 299, 300, 301, 302,
        314, 313, 312, 311, 310, 316, 315, 323, 322, 321,
        320, 319, 318, 317, 324, 325, 326, 327, 328, 329,
        330, 331, 332, 333, 334];

        int icon = GetAnimIcon();
        bool facingLeft = MathF.Sin(m_yaw) < 0.0f;
        if (m_invert)
        {
            facingLeft = !facingLeft;
        }
        if (!facingLeft)
        {
            return icon;
        }
        if (!AnimIconUsesElementSheet())
        {
            return (icon >= 0 && icon < 335) ? kMirror[icon] : icon;
        }
        // Real extra +4 special case for element.png icons 168-171 while
        // facing left (Decor.cpp:2446-2449) -- Glu's own real frame table
        // (kGluFrames, 168-171) is exactly this range.
        return (icon >= 168 && icon <= 171) ? icon + 4 : icon;
    }
}
