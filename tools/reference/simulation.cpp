// The original's simulation (BlupiController, InteractionSystem, WorldRuntime, Sound) run without the game:
// a small host wires them as GalaxyEggbertGameUpdate.cpp does, plays pseudo-random keys, puts Blupi beside
// objects and odd blocks and gives him vehicles and powers, and writes a hash of the whole state every
// kTicksPerLine ticks. tests/GalaxyEggbert.Tests/SimulationHost.cs is the same host over the port.
//   simulation <worlds dir>                          every world
//   simulation <worlds dir> <world> <from> <to>      every value of those ticks, to find a difference
#include "dump.hpp"
#include "BlupiController.hpp"
#include "InteractionSystem.hpp"
#include "ObjectDefinitionRegistry.hpp"
#include "ObjectIcons.hpp"
#include "ReusablePickup.hpp"
#include "WorldRuntime.hpp"
#include <GalaxyEggbert/BlockDefinitionRegistry.hpp>
#include <GalaxyEggbert/BlockTypes.hpp>
#include <algorithm>
#include <cmath>
#include <cstring>
#include <filesystem>
#include <string>
#include <vector>

using namespace GalaxyEggbert;
using namespace GalaxyEggbert::Game;
using namespace GalaxyEggbert::Def;
using Mode = BlupiController::VehicleMode;
using Anim = BlupiController::AnimState;
using Cause = BlupiController::DeathCause;
using Freeze = BlupiController::PickupFreezeKind;
using Kind = InteractionSystem::EventKind;
using Voyage = InteractionSystem::VoyageKind;

struct Host
{
    static constexpr float kDt = 1.0f / 60.0f;

    WorldRuntime world;
    BlupiController blupi;
    InteractionSystem interaction;
    Sound sound;
    ReusablePickup reusable;
    std::uint32_t seed = 1;
    Fnv hash;
    bool print = false;
    int tick = 0;

    int stage = 0, stageTicks = 0;
    int turn = 0, move = 0;
    bool jump = false, crouch = false, look = false, action = false, fire = false;
    bool actionWasDown = false, jumpWasDown = false, downWasHeld = false;
    float turnRemaining = 0.0f, turnDuration = 1.0f, turnStartYaw = 0.0f;
    bool holdingCrate = false, wasPushingCrate = false;
    bool arrivalGuard = false;
    int arrivalX = 0, arrivalZ = 0;
    bool graceWasInVehicle = false, wasInHelicopter = false, helicopterDeposited = false;
    bool skateActive = false, skateTake = false;
    float skateSeconds = 0.0f;
    int skateIndex = 0;
    MobileObjSpec skateDeposit;
    bool winCheer = false, freeze = false;

    int Rnd(int n)
    {
        seed = seed * 1664525u + 1013904223u;
        return (int)((seed >> 8) % (std::uint32_t)n);
    }

    void F(const char* name, float v)
    {
        hash.add(B(v));
        if (print) std::printf("%d %s %08x %.9g\n", tick, name, B(v), v);
    }

    void I(const char* name, int v)
    {
        hash.add((std::uint32_t)v);
        if (print) std::printf("%d %s %d\n", tick, name, v);
    }

    bool Has(Kind kind) const
    {
        for (const auto& e : interaction.EventsThisFrame())
            if (e.kind == kind) return true;
        return false;
    }

    InteractionSystem::Event Find(Kind kind) const
    {
        for (const auto& e : interaction.EventsThisFrame())
            if (e.kind == kind) return e;
        return {};
    }

    bool Focused() const
    {
        return !blupi.IsOnGround() || !(blupi.IsPickupFrozen() || blupi.IsTeleporting() || blupi.IsBye() || winCheer);
    }

    void SetCrates()
    {
        std::vector<std::array<float, 3>> cells;
        for (const auto& obj : world.GetMobileObjects())
            if (obj.active && GetObjectDefinition(obj.type).semanticKind == ObjectSemanticKind::StaticObstacle)
                cells.push_back({obj.currentX + 50, obj.currentY, obj.currentZ + 50});
        blupi.SetCrateCells(cells);
    }

    void Place(float x, float y, float z)
    {
        blupi.SetPosition(x, y, z);
        SetCrates();
        blupi.SettleOnGround(world.GetWorld(), WorldRuntime::IsTempPassableAtPhase(world.GetAnimPhase()));
    }

    void PlaceObject(const MobileObjSpec& spec)
    {
        auto& objects = world.GetMobileObjectsMutable();
        for (auto& slot : objects)
        {
            if (!slot.active)
            {
                slot = spec;
                return;
            }
        }
        objects.push_back(spec);
    }

    static ObjectType TypeOf(Mode mode)
    {
        switch (mode)
        {
            case Mode::Helicopter: return ObjectType::ObjectType13;
            case Mode::Jeep: return ObjectType::ObjectType19;
            case Mode::Tank: return ObjectType::ObjectType28;
            case Mode::Skateboard: return ObjectType::ObjectType24;
            default: return ObjectType::ObjectType46;
        }
    }

    static Mode ModeOf(ObjectType type)
    {
        switch (type)
        {
            case ObjectType::ObjectType13: return Mode::Helicopter;
            case ObjectType::ObjectType19: return Mode::Jeep;
            case ObjectType::ObjectType28: return Mode::Tank;
            case ObjectType::ObjectType24: return Mode::Skateboard;
            case ObjectType::ObjectType46: return Mode::Overcraft;
            default: return Mode::None;
        }
    }

    void Wreck()
    {
        if (!blupi.IsInVehicle()) return;
        interaction.SpawnWreck(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        blupi.TriggerDismount();
        sound.Play(SoundChannel::SoundChannel10);
    }

    void Dismount()
    {
        MobileObjSpec deposited;
        deposited.type = TypeOf(blupi.GetVehicleMode());
        deposited.posStartX = deposited.posEndX = deposited.currentX = blupi.GetX();
        deposited.posStartY = deposited.posEndY = deposited.currentY = blupi.GetY();
        deposited.posStartZ = deposited.posEndZ = deposited.currentZ = blupi.GetZ();
        if (blupi.GetVehicleMode() == Mode::Skateboard)
        {
            blupi.TriggerOneShotAnim(Anim::DeposeSkate, BlupiController::kDeposeSkateDuration);
            blupi.TriggerDismount();
            skateActive = true;
            skateTake = false;
            skateSeconds = 12.0f / 20.0f;
            skateDeposit = deposited;
            return;
        }
        helicopterDeposited = blupi.GetVehicleMode() == Mode::Helicopter;
        blupi.TriggerDismount();
        PlaceObject(deposited);
    }

    void TickSkate()
    {
        if (!skateActive) return;
        skateSeconds -= kDt;
        if (skateSeconds > 0.0f) return;
        skateActive = false;
        auto& objects = world.GetMobileObjectsMutable();
        if (skateTake)
        {
            if (skateIndex < (int)objects.size() && objects[skateIndex].type == ObjectType::ObjectType24)
                objects[skateIndex].active = false;
        }
        else PlaceObject(skateDeposit);
    }

    void Die(SoundChannel channel, Cause cause, bool respawn)
    {
        sound.Play(channel);
        blupi.TriggerDeathLock(cause, respawn);
    }

    // Stands for the camera's projection, which the reference has not.
    float HudX(float x) const { return 320.0f + (x - blupi.GetX()) * 24.0f; }
    float HudY(float y, float z) const { return 240.0f - (y - blupi.GetY()) * 24.0f + (z - blupi.GetZ()) * 8.0f; }

    void Ascend(Voyage kind, float offset, int icon, float x, float y, float z)
    {
        const float hudX = HudX(x), hudY = HudY(y, z);
        interaction.BeginVoyage(world, kind, icon, false, hudX, hudY, hudX, hudY - offset, sound, x, y, z);
    }

    void ResolveVoyage()
    {
        if (!Has(Kind::VoyageRequested)) return;
        const auto e = Find(Kind::VoyageRequested);
        const float px = HudX(e.voyageWorldX), py = HudY(e.voyageWorldY, e.voyageWorldZ);
        if (e.voyageIsAscend)
        {
            interaction.BeginVoyage(world, e.voyageKind, e.voyageIconId, false, px, py, px, py - e.voyageAscendOffsetY,
                                    sound, e.voyageWorldX, e.voyageWorldY, e.voyageWorldZ);
            return;
        }
        if (e.voyageWorldIsStart)
            interaction.BeginVoyage(world, e.voyageKind, e.voyageIconId, e.voyageIsButtonChannel, px, py,
                                    e.voyageFixedX, e.voyageFixedY, sound);
        else
            interaction.BeginVoyage(world, e.voyageKind, e.voyageIconId, e.voyageIsButtonChannel, e.voyageFixedX,
                                    e.voyageFixedY, px, py, sound);
    }

    void ResolveDeath()
    {
        if (Has(Kind::DeathLockRequested))
        {
            const auto e = Find(Kind::DeathLockRequested);
            const Cause cause = e.deathLockKind == InteractionSystem::PendingDeathKind::Clear1   ? Cause::Clear1
                                : e.deathLockKind == InteractionSystem::PendingDeathKind::Clear2 ? Cause::Clear2
                                                                                                 : Cause::Glu;
            blupi.TriggerDeathLock(cause, e.deathLockShouldRespawn);
        }
        bool respawn = false;
        if (!blupi.ConsumeDeathLockResolved(respawn)) return;
        if (respawn) Place(blupi.GetValidX(), blupi.GetValidY(), blupi.GetValidZ());
        if (interaction.Lives() <= 0)
        {
            interaction.LoseLife();
            return;
        }
        const float startX = 210.0f + 16.0f * (float)interaction.Lives();
        interaction.BeginVoyage(world, Voyage::LifeLoss, 48, false, startX, 417.0f, HudX(blupi.GetX()),
                                HudY(blupi.GetY(), blupi.GetZ()), sound);
    }

    bool StartPickup(Kind kind, Freeze freeze, ObjectType type, SoundChannel channel)
    {
        if (!Has(kind)) return false;
        const auto e = Find(kind);
        reusable.x = e.pickupX;
        reusable.y = e.pickupY;
        reusable.z = e.pickupZ;
        reusable.type = type;
        if (blupi.TriggerPickupFreeze(freeze))
        {
            sound.Play(channel);
            if (freeze == Freeze::Charge) blupi.TriggerCloud();
        }
        reusable.RestoreIfReady(world, interaction, blupi.IsPickupFrozen());
        return true;
    }

    void ResolvePickup()
    {
        Freeze kind{};
        if (blupi.ConsumePickupFreezeResolved(kind))
        {
            switch (kind)
            {
                case Freeze::Sucette:
                    blupi.TriggerPower();
                    interaction.ResetMagicTrail(blupi.GetX(), blupi.GetY(), blupi.GetZ());
                    break;
                case Freeze::Drink:
                    blupi.TriggerHide();
                    break;
                case Freeze::Charge:
                    blupi.TriggerCloud();
                    break;
            }
        }
        reusable.RestoreIfReady(world, interaction, blupi.IsPickupFrozen());
        if (Has(Kind::DynamiteTaken))
            blupi.TriggerOneShotAnim(Anim::TakeDynamite, BlupiController::kTakeDynamiteDuration);
        if (!StartPickup(Kind::PowerGranted, Freeze::Sucette, ObjectType::ObjectType26, SoundChannel::SoundChannel50) &&
            !StartPickup(Kind::HideGranted, Freeze::Drink, ObjectType::ObjectType30, SoundChannel::SoundChannel57))
            StartPickup(Kind::CloudGranted, Freeze::Charge, ObjectType::ObjectType31, SoundChannel::SoundChannel58);
    }

    void Actions(bool edge, bool& used, float startFeet, bool tempPassable, bool wasNage, bool wasSurf)
    {
        const auto& w = world.GetWorld();
        const bool dying = blupi.IsDeathLocked() || blupi.IsDeathHidden();
        const float x = blupi.GetX(), y = blupi.GetY(), z = blupi.GetZ();
        if (!dying && y < -27.0f)
        {
            Die(SoundChannel::SoundChannel8, Cause::Clear2, true);
            Ascend(Voyage::Clear2Ascend, 300.0f, 230, x, y, z);
        }
        if (!dying && !blupi.IsInvincible() && blupi.IsTouchingLava(w))
        {
            Die(SoundChannel::SoundChannel8, Cause::Clear3, true);
            Ascend(Voyage::Clear3Ascend, 2000.0f, 40, x, y, z);
        }
        const bool open = !dying && !blupi.IsInvincible() && !blupi.HasVehicleHazardImmunity() && Focused();
        if (open && blupi.GetGroundBlockType(w) == BlockTypes::Spike)
        {
            interaction.SpawnEffect(world, ObjectType::ObjectType53, x, y, z);
            Die(SoundChannel::SoundChannel51, Cause::Glu, true);
        }
        if (open && blupi.GetBlockTypeAt(w) == BlockTypes::Drip) Die(SoundChannel::SoundChannel51, Cause::Glu, true);
        const int here = blupi.GetBlockTypeAt(w), under = blupi.GetGroundBlockType(w);
        if (!dying && !blupi.IsInvincible() && (under == BlockTypes::Blitz || here == BlockTypes::Blitz) &&
            WorldRuntime::IsBlitzActiveAtPhase(world.GetAnimPhase()))
            Die(SoundChannel::SoundChannel8, Cause::Clear1, true);
        if (!dying && !blupi.IsInvincible() && Focused() && blupi.GetBlockTypeAt(w) == BlockTypes::Crusher &&
            WorldRuntime::IsCrusherActiveAtPhase(world.GetAnimPhase()) && blupi.TriggerCrush())
        {
            interaction.SpawnInvertBurst(world, x, y, z, true);
            interaction.SpawnEffect(world, ObjectType::ObjectType90, x, y, z);
        }
        if (!dying && !blupi.IsInvincible() && !blupi.HasVehicleHazardImmunity() && Focused() &&
            blupi.IsTouchingSawBlade(w, startFeet))
        {
            blupi.TriggerDeathLock(Cause::Clear4, true);
            interaction.SpawnSawDeathBurst(world, x, y, z, sound);
        }
        if (blupi.GetGroundBlockType(w) == BlockTypes::Spring && blupi.IsInVehicle() && !blupi.IsShielded() &&
            !blupi.IsHidden() && !blupi.GetCheatSuperBlupi())
            Wreck();
        if (blupi.GetGroundBlockType(w) == BlockTypes::Spring && blupi.TriggerSpringBounce(jump && Focused()))
            sound.Play(SoundChannel::SoundChannel41);
        if (blupi.IsMockeryCooldownElapsed() && !blupi.IsInVehicle() && !blupi.IsSuspended() && !blupi.IsBallooned() &&
            !blupi.IsEcrased() && !blupi.IsDeathLocked() && !blupi.IsTeleporting() && !blupi.IsBye() &&
            !blupi.IsPickupFrozen() && !blupi.IsOneShotAnimPlaying())
        {
            const bool airborne = !blupi.IsOnGround() && !blupi.IsSurf() && !blupi.IsNage();
            const BlupiAction taunt = InteractionSystem::MockeryDetect(world, x, y, z, blupi.GetYaw(), airborne);
            if (taunt != BlupiAction::None)
                blupi.ArmOuf(taunt == BlupiAction::Mockery    ? Anim::Mockery
                             : taunt == BlupiAction::Mockeryi ? Anim::Mockeryi
                                                              : Anim::Mockeryp);
        }
        if (!blupi.IsBye() && BlockTypes::isWorldSelect((std::uint16_t)blupi.GetBlockTypeAt(w)) && Rnd(40) == 0 &&
            blupi.TriggerBye())
            sound.Play(SoundChannel::SoundChannel32);

        const auto above = blupi.GetBlockTypeAbove(w);
        if (arrivalGuard && ((int)std::lround(blupi.GetX()) != arrivalX || (int)std::lround(blupi.GetZ()) != arrivalZ))
            arrivalGuard = false;
        if (BlockTypes::isTeleporter(above) && !interaction.ContactGraceActive() && !arrivalGuard && Focused() &&
            blupi.TriggerTeleport(above))
        {
            sound.Play(SoundChannel::SoundChannel71);
            interaction.SpawnTeleportArc(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        }
        if (const auto fan = world.TryConsumeFan(blupi.GetX(), blupi.GetY(), blupi.GetZ()))
        {
            const auto cell = world.LastConsumedFan();
            interaction.ByeByeFan(*fan, cell[0], cell[1], cell[2]);
            interaction.SpawnFanHitFlash(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
            if (blupi.IsInvincible()) sound.Play(SoundChannel::SoundChannel10);
            else
            {
                const bool soul = interaction.RollClear2Coinflip();
                Die(SoundChannel::SoundChannel10, soul ? Cause::Clear2 : Cause::Clear1, false);
                if (soul) Ascend(Voyage::Clear2Ascend, 300.0f, 230, blupi.GetX(), blupi.GetY(), blupi.GetZ());
            }
        }
        const bool wasDry = !wasSurf && !wasNage, nowDry = !blupi.IsSurf() && !blupi.IsNage();
        if (wasDry && !nowDry && !interaction.HasActiveObjectOfType(world, ObjectType::ObjectType14))
            interaction.SpawnWaterSplash(world, ObjectType::ObjectType14, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        if (blupi.JumpedOutOfWater() && !interaction.HasActiveObjectOfType(world, ObjectType::ObjectType35))
            interaction.SpawnWaterSplash(world, ObjectType::ObjectType35, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        if (blupi.IsNage() && (world.GetAnimPhase() % 70 == 0 || world.GetAnimPhase() % 70 == 28))
            interaction.SpawnWaterBubble(world, w, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        if (blupi.JustDrowned() && !blupi.IsInvincible()) Die(SoundChannel::SoundChannel26, Cause::Drown, true);

        const int ground = blupi.GetGroundBlockType(w);
        const bool hazard = ground == BlockTypes::Lava || ground == BlockTypes::Spike || ground == BlockTypes::Saw ||
                            ground == BlockTypes::Temp || blupi.GetBlockTypeAt(w) == BlockTypes::Drip;
        const bool trajectory = interaction.IsTrajectoryCell(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        I("trajectory", trajectory ? 1 : 0);
        blupi.UpdateSafePosition(!hazard && !blupi.IsNage() && !blupi.IsShielded() && !blupi.IsHidden() &&
                                 !interaction.IsRidingLift() && !trajectory);
        if (edge)
        {
            if ((!blupi.IsInVehicle() || blupi.GetVehicleMode() == Mode::Helicopter) && !blupi.IsBallooned() &&
                !blupi.IsInvincible())
            {
                if (const auto on = world.TryActivateSwitch(blupi.GetX(), blupi.GetY(), blupi.GetZ(), blupi.IsOnGround()))
                {
                    used = true;
                    sound.Play(*on ? SoundChannel::SoundChannel77 : SoundChannel::SoundChannel76);
                    blupi.TriggerOneShotAnim(Anim::Switch, BlupiController::kSwitchDuration);
                }
            }
            const bool hands = !blupi.IsInVehicle() && !blupi.IsBallooned() && !blupi.IsEcrased() && !interaction.IsRidingLift();
            const bool feet = blupi.BothFeetOnGround(w, tempPassable);
            I("feet", feet ? 1 : 0);
            if (interaction.PlaceDynamite(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), feet, hands))
            {
                used = true;
                blupi.TriggerOneShotAnim(Anim::PutDynamite, BlupiController::kPutDynamiteDuration);
            }
            else
            {
                const int before = interaction.PersoCount();
                const bool perso = interaction.TryPerso(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), feet, hands);
                used = used || perso;
                if (perso && interaction.PersoCount() < before)
                    blupi.TriggerOneShotAnim(Anim::Ouf2, BlupiController::kOuf2Duration);
                else if (!perso && before > 0 && hands)
                    blupi.TriggerReaction(Anim::Ouf3, BlupiController::kOuf3Duration);
                ResolveVoyage();
            }
            if (blupi.IsInVehicle())
            {
                used = true;
                if (blupi.CanLeaveVehicle(w, interaction.IsRidingLift(), tempPassable)) Dismount();
            }
            else if (!skateActive)
            {
                auto& objects = world.GetMobileObjectsMutable();
                for (int k = 0; k < (int)objects.size(); ++k)
                {
                    auto& obj = objects[k];
                    const Mode mode = ModeOf(obj.type);
                    if (!obj.active || mode == Mode::None) continue;
                    if (!InteractionSystem::BlupiTouches(obj.type, obj.currentX - blupi.GetX(), obj.currentY - blupi.GetY(),
                                                         obj.currentZ - blupi.GetZ()) ||
                        !blupi.TriggerMount(mode, blupi.IsNage(), blupi.IsSurf()))
                        continue;
                    used = true;
                    if (mode == Mode::Skateboard)
                    {
                        blupi.TriggerOneShotAnim(Anim::TakeSkate, BlupiController::kTakeSkateDuration);
                        skateActive = true;
                        skateTake = true;
                        skateSeconds = 8.0f / 20.0f;
                        skateIndex = k;
                        break;
                    }
                    obj.active = false;
                    break;
                }
            }
        }
    }

    void Events(bool wasBallooned)
    {
        if (Has(Kind::TankFired)) blupi.TriggerOneShotAnim(Anim::FireTank, BlupiController::kFireTankDuration);
        if (Has(Kind::GlueDropStarted)) blupi.TriggerOneShotAnim(Anim::HelicoGlu, BlupiController::kHelicoGluDuration);
        if (Has(Kind::GlueDropped)) blupi.KickUp(BlupiController::kHelicoGluKick);
        if (Has(Kind::EnemyNearMiss) && !blupi.IsInVehicle() && !blupi.IsBallooned() && !blupi.IsEcrased() &&
            !blupi.IsNage() && !blupi.IsSurf() && !blupi.IsShielded())
            blupi.ArmOuf(Anim::Ouf4);
        wasPushingCrate = interaction.CrateBeingPushedThisFrame();
        if (interaction.ExitReached() && !winCheer && Rnd(30) == 0)
        {
            if (blupi.IsInVehicle()) blupi.TriggerDismount();
            winCheer = blupi.TriggerOneShotAnim(Anim::Win, BlupiController::kWinDuration);
        }
        if (winCheer && !blupi.IsOneShotAnimPlaying()) winCheer = false;
        if (interaction.IsRidingLift())
            blupi.RideLift(world.GetWorld(), blupi.GetX() + interaction.RideDeltaX(), interaction.RideStandY(),
                           blupi.GetZ() + interaction.RideDeltaZ());
        if (Has(Kind::ShieldGranted) && blupi.TriggerShield())
            interaction.ResetMagicTrail(blupi.GetX(), blupi.GetY(), blupi.GetZ());
        if (Has(Kind::InvertGranted) && blupi.TriggerInvert())
            interaction.SpawnInvertBurst(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), true);
        if (blupi.JustExpiredInvert())
            interaction.SpawnInvertBurst(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), false);
        if (blupi.JustCrossedSecretPowerWarning()) sound.Play(SoundChannel::SoundChannel43);
        if (Has(Kind::BalloonTouched) && blupi.TriggerBalloon()) sound.Play(SoundChannel::SoundChannel40);
        if (Has(Kind::BalloonPopped)) blupi.PopBalloon();
        if (wasBallooned && !blupi.IsBallooned())
            interaction.SpawnEffect(world, ObjectType::ObjectType91, blupi.GetX(), blupi.GetY(), blupi.GetZ());
    }

    // Beside an object (each type as often as another), at a BigDecor, or at a block that is not a plain cube.
    void PlaceSomewhere()
    {
        const auto& objects = world.GetMobileObjects();
        const auto& decors = world.GetBigDecorCells();
        const int where = Rnd(5);
        if (where < 3 && !objects.empty())
        {
            const auto& any = objects[Rnd((int)objects.size())];
            std::vector<int> kinds;
            for (const auto& obj : objects)
                if (obj.active && std::find(kinds.begin(), kinds.end(), (int)obj.type) == kinds.end()) kinds.push_back((int)obj.type);
            const int kind = kinds.empty() ? (int)any.type : kinds[Rnd((int)kinds.size())];
            const int aside = Rnd(9) - 4, up = Rnd(3), ahead = Rnd(9) - 4;
            int skip = Rnd(5);
            for (const auto& obj : objects)
            {
                if (!obj.active || (int)obj.type != kind || --skip > 0) continue;
                Place(obj.currentX + (float)aside * 0.3f, obj.currentY + (float)up * 0.5f, obj.currentZ + (float)ahead * 0.3f);
                blupi.SetYaw((float)Rnd(4) * 1.5707964f + (Rnd(3) == 0 ? 0.3f : 0.0f));
                break;
            }
            return;
        }
        if (where == 3 && !decors.empty())
        {
            const auto& decor = decors[Rnd((int)decors.size())];
            const int aside = Rnd(9) - 4, up = Rnd(3), ahead = Rnd(9) - 4;
            blupi.SetPosition(decor.worldX + (float)aside * 0.2f, decor.worldY + (float)up * 0.4f, decor.worldZ + (float)ahead * 0.2f);
            return;
        }
        const auto& w = world.GetWorld();
        for (int tries = 0; tries < 3000; ++tries)
        {
            const int gx = Rnd(100), gy = Rnd(100), gz = Rnd(100);
            const auto type = w.getBlock((std::uint16_t)gx, (std::uint16_t)gy, (std::uint16_t)gz).type();
            if (type == BlockTypes::Air || (tries < 2500 && GetBlockDefinition(type).collisionMask == 0xFFFF)) continue;
            const float up = Rnd(2) == 0 ? 1.0f : 0.0f;
            Place((float)(gx - 50), (float)gy + up, (float)(gz - 50));
            break;
        }
    }

    // An object of any type near him, still or on a path.
    void AddObject()
    {
        const auto type = (ObjectType)(1 + Rnd(203));
        if (!IsSupportedObjectType(type)) return;
        MobileObjSpec spec;
        spec.type = type;
        const int aside = Rnd(7) - 3, up = Rnd(4) - 1, ahead = Rnd(7) - 3, path = Rnd(5);
        const float half = Rnd(2) == 0 ? 0.5f : 0.0f;
        spec.posStartX = spec.posEndX = spec.currentX = (float)std::lround(blupi.GetX()) + (float)aside * 0.5f;
        spec.posStartY = spec.posEndY = spec.currentY = (float)std::lround(blupi.GetY()) + (float)up * 0.5f + half;
        spec.posStartZ = spec.posEndZ = spec.currentZ = (float)std::lround(blupi.GetZ()) + (float)ahead * 0.5f;
        if (path == 1) spec.posEndX += 3.0f;
        if (path == 2) spec.posEndZ -= 3.0f;
        if (path == 3) spec.posEndY += 2.0f;
        PlaceObject(spec);
    }

    // A block of any icon near him, more often one the simulation knows.
    void AddBlock()
    {
        const int gx = (int)std::lround(blupi.GetX()) + 50 + Rnd(5) - 2, gy = (int)std::lround(blupi.GetY()) + Rnd(4) - 1;
        const int gz = (int)std::lround(blupi.GetZ()) + 50 + Rnd(5) - 2;
        if (gx < 1 || gy < 1 || gz < 1 || gx > 98 || gy > 98 || gz > 98) return;
        int type = 1 + Rnd(440);
        switch (Rnd(16))
        {
            case 0: type = BlockTypes::Teleport1; break;
            case 1: type = BlockTypes::Spring; break;
            case 2: type = BlockTypes::Bridge; break;
            case 3: type = BlockTypes::Switch; break;
            case 4: type = BlockTypes::Saw; break;
            case 5: type = 334 + Rnd(3); break;
            case 6: type = BlockTypes::Lava; break;
            case 7: type = BlockTypes::Crusher; break;
            case 8: type = 110 + Rnd(28); break;
            case 9: type = BlockTypes::Temp; break;
            default: break;
        }
        if (!IsSupportedBlock(type)) return;
        const int width = Rnd(4);
        for (int k = 0; k <= width; ++k)
            if (gx + k < 99)
                world.GetWorldMutable().setBlock((std::uint16_t)(gx + k), (std::uint16_t)gy, (std::uint16_t)gz,
                                                 Worlds::Block::make((std::uint16_t)type));
        if (type == BlockTypes::Teleport1)
            world.GetWorldMutable().setBlock(5, 5, 5, Worlds::Block::make((std::uint16_t)type));
    }

    static bool IsSupportedBlock(int type) { return GalaxyEggbert::IsSupportedBlockType((std::uint16_t)type); }

    void Set(int x, int y, int z, int type)
    {
        world.GetWorldMutable().setBlock((std::uint16_t)x, (std::uint16_t)y, (std::uint16_t)z,
                                         Worlds::Block::make((std::uint16_t)type));
    }

    void Add(int type, float x, float y, float z)
    {
        MobileObjSpec spec;
        spec.type = (ObjectType)type;
        spec.posStartX = spec.posEndX = spec.currentX = x;
        spec.posStartY = spec.posEndY = spec.currentY = y;
        spec.posStartZ = spec.posEndZ = spec.currentZ = z;
        PlaceObject(spec);
    }

    // A small stage of its own in the air of the world, for the actions chance seldom brings together.
    void SetStage()
    {
        for (int k = 40; k <= 56; ++k)
            for (int l = 40; l <= 56; ++l)
            {
                Set(k, 90, l, 1);
                for (int y = 91; y <= 96; ++y) Set(k, y, l, 0);
            }
        for (auto& obj : world.GetMobileObjectsMutable())
            if (obj.currentY > 89.0f) obj.active = false;
        blupi.CheatClearForAction();
        if (blupi.IsGhost()) blupi.ToggleGhost(world.GetWorldMutable());
        blupi.SetPosition(-2.0f, 91.0f, -2.0f);
        blupi.SetYaw((float)Rnd(4) * 1.5707964f);
        const float ahead = std::sin(blupi.GetYaw()), side = -std::cos(blupi.GetYaw());
        const float x = -2.0f + ahead, z = -2.0f + side;
        stage = Rnd(16);
        stageTicks = 200;
        switch (stage)
        {
            case 0: // a crate to pull, another behind it or behind him
                Add(12, x, 91.0f, z);
                if (Rnd(2) == 0) Add(12, x + ahead, 91.0f, z + side);
                if (Rnd(3) == 0) Add(12, -2.0f - 3.0f * ahead, 91.0f, -2.0f - 3.0f * side);
                break;
            case 1: // crates to push, stacked, one aside
                Add(12, x + ahead, 91.0f, z + side);
                Add(12, x + ahead, 92.0f, z + side);
                Add(12, x + 2.0f * ahead + 0.3f * side, 91.0f, z + 2.0f * side + 0.3f * ahead);
                if (Rnd(2) == 0) Set((int)std::lround(x + 4.0f * ahead) + 50, 91, (int)std::lround(z + 4.0f * side) + 50, 1);
                break;
            case 2: // teleporters
                Set((int)std::lround(x) + 50, 92, (int)std::lround(z) + 50, BlockTypes::Teleport1);
                Set(42, 92, 42, BlockTypes::Teleport1);
                break;
            case 3: Add(26, -2.0f, 91.0f, -2.0f); break;
            case 4: Add(30, -2.0f, 91.0f, -2.0f); break;
            case 5: Add(31, x, 91.0f, z); break;
            case 6: Add(55, -2.0f, 91.0f, -2.0f); Add(12, x + ahead, 91.0f, z + side); Add(12, x + ahead, 91.0f, z + side + 1.0f); break;
            case 7: // a bar to hang from, along either axis
            case 8:
                for (int k = 42; k <= 54; ++k) Set(stage == 7 ? k : 48, 93, stage == 7 ? 48 : k, 138);
                if (Rnd(2) == 0) for (int k = 44; k <= 52; ++k) Set(k, 91, 50, 1);
                blupi.SetPosition(-2.0f, 92.6f, -2.0f);
                break;
            case 9: Add(54, x, 91.0f, z); break;
            case 10: Add(200, x, 91.0f, z); Add(4, x + ahead, 91.0f, z + side); Add(4, x, 91.0f, z); break;
            case 11: Set((int)std::lround(x) + 50, 91, (int)std::lround(z) + 50, BlockTypes::WorldSelect2); break;
            case 12: // over an edge, past it a lower floor
                for (int k = 40; k <= 56; ++k)
                    for (int l = 40; l <= 56; ++l)
                        if (std::abs(k - 48) > 1 || std::abs(l - 48) > 1) Set(k, 90, l, 0);
                break;
            case 13: // deep water to dive and drown in
                for (int k = 44; k <= 52; ++k)
                    for (int l = 44; l <= 52; ++l)
                        for (int y = 91; y <= 95; ++y) Set(k, y, l, 92);
                blupi.SetPosition(-2.0f, 92.0f, -2.0f);
                stageTicks = 1500;
                break;
            case 14: // lifts under a vehicle
                for (int k = 0; k < 4; ++k) Add(k == 3 ? 47 : 1, -2.0f + (float)k, 92.0f, -2.0f);
                blupi.CheatVehicle(Rnd(2) == 0 ? Mode::Jeep : Mode::Overcraft, &world.GetWorldMutable());
                blupi.SetPosition(-2.0f, 93.0f, -2.0f);
                break;
            default: stageTicks = 420; break; // standing idle
        }
    }

    void Act()
    {
        --stageTicks;
        turn = 0;
        look = false;
        fire = false;
        jump = false;
        switch (stage)
        {
            case 0: crouch = true; move = stageTicks > 180 ? 0 : -1; action = false; break;
            case 1: crouch = false; move = 1; action = false; break;
            case 2: crouch = false; move = stageTicks > 185 ? 1 : 0; action = false; break;
            case 7:
            case 8:
                crouch = stageTicks < 60 && seed % 2 == 0;
                move = stageTicks > 150 ? 0 : 1;
                jump = stageTicks < 60 && !crouch;
                break;
            case 12: crouch = false; move = stageTicks % 10 < 3 ? 1 : 0; break;
            case 13: crouch = false; move = 0; break;
            case 15: crouch = false; move = 0; action = false; break;
            default: crouch = false; move = stageTicks % 60 < 20 ? 1 : 0; action = stageTicks % 40 < 5; break;
        }
    }

    // Keys held for a while, a jump beside something of the world, and now and then a gift.
    void Script()
    {
        if (stageTicks > 0)
        {
            Act();
            return;
        }
        if (Rnd(250) == 0)
        {
            SetStage();
            return;
        }
        if (Rnd(25) == 0) turn = Rnd(4) == 0 ? -1 : Rnd(3) == 0 ? 1 : 0;
        if (Rnd(40) == 0) move = Rnd(5) == 0 ? -1 : Rnd(4) == 0 ? 0 : 1;
        if (Rnd(jump ? 12 : 45) == 0) jump = !jump;
        if (Rnd(crouch ? 40 : 200) == 0) crouch = !crouch;
        if (Rnd(look ? 30 : 250) == 0) look = !look;
        if (Rnd(action ? 6 : 50) == 0) action = !action;
        if (Rnd(fire ? 10 : 70) == 0) fire = !fire;
        if (Rnd(160) == 0) PlaceSomewhere();
        if (Rnd(120) == 0) AddObject();
        if (Rnd(120) == 0) AddBlock();
        if (Rnd(300) == 0)
        {
            switch (Rnd(24))
            {
                case 0: blupi.CheatVehicle(Mode::Helicopter, &world.GetWorldMutable()); break;
                case 1: blupi.CheatVehicle(Mode::Jeep, &world.GetWorldMutable()); break;
                case 2: blupi.CheatVehicle(Mode::Tank, &world.GetWorldMutable()); interaction.CheatSetBullets(10); break;
                case 3: blupi.CheatVehicle(Mode::Skateboard, &world.GetWorldMutable()); break;
                case 4: blupi.CheatVehicle(Mode::Overcraft, &world.GetWorldMutable()); break;
                case 5: blupi.CheatShield(); break;
                case 6: blupi.TriggerPower(); break;
                case 7: blupi.TriggerCloud(); break;
                case 8: blupi.TriggerHide(); break;
                case 9: blupi.TriggerBalloon(); break;
                case 10: blupi.TriggerCrush(); break;
                case 11: blupi.TriggerInvert(); break;
                case 12: interaction.CheatSetDynamite(1); break;
                case 13: interaction.CheatSetPerso(5); break;
                case 14: interaction.CheatAllKeys(); break;
                case 15: blupi.SetCheatSuperBlupi(!blupi.GetCheatSuperBlupi()); break;
                case 16: blupi.ToggleGhost(world.GetWorldMutable()); break;
                case 17: interaction.CheatCleanAll(world); break;
                case 18: interaction.CheatAllTreasure(world, sound); break;
                case 19: blupi.CheatClearForAction(); break;
                case 20: blupi.DisablePersistentCheats(world.GetWorld()); break;
                case 22: InteractionSystem::AdvanceEditorPlatforms(world, 0.1f); break;
                case 21: freeze = !freeze; break;
                default: interaction.SetLives(5); interaction.SetPersoTeam(Rnd(4)); break;
            }
        }
    }

    void Tick()
    {
        Script();
        world.Update(kDt, freeze);
        sound.SetListener(blupi.GetX(), blupi.GetY(), blupi.GetZ());

        float turnInput = (float)turn, moveInput = (float)move;
        const bool interacts = blupi.CanInteractWithWorld();
        const float sinYaw = std::sin(blupi.GetYaw()), cosYaw = -std::cos(blupi.GetYaw());
        const bool pulling = interacts && crouch &&
                             (holdingCrate || InteractionSystem::CrateInFront(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(),
                                                                              sinYaw, cosYaw) != nullptr);
        const bool downHeld = moveInput < 0.0f;
        const bool canTurn = !blupi.IsTeleporting() && !blupi.IsBye() && !blupi.IsDeathLocked() && !blupi.IsPickupFrozen() &&
                             !blupi.IsOneShotAnimPlaying() && !pulling;
        if (downHeld && !downWasHeld && turnRemaining <= 0.0f && canTurn)
        {
            turnDuration = 6.0f * (1.0f / 20.0f);
            turnRemaining = turnDuration;
            turnStartYaw = blupi.GetYaw();
        }
        downWasHeld = downHeld;
        if (turnRemaining > 0.0f)
        {
            turnRemaining = std::max(0.0f, turnRemaining - kDt);
            blupi.SetYaw(turnStartYaw + 3.14159265358979f * (1.0f - turnRemaining / turnDuration));
            turnInput = 0.0f;
            moveInput = 0.0f;
        }
        else if (downHeld && !pulling && Rnd(2) == 0) moveInput = -moveInput;
        const float crateMove = moveInput;
        const bool lastPushing = interaction.LastCratePush().pushing, lastPulling = interaction.LastCratePush().pulling;
        const bool wasOnGround = blupi.IsOnGround(), wasEcrased = blupi.IsEcrased(), wasTeleporting = blupi.IsTeleporting();
        const bool wasBallooned = blupi.IsBallooned();
        const float xBefore = blupi.GetX();
        const bool tempPassable = WorldRuntime::IsTempPassableAtPhase(world.GetAnimPhase());
        if (interacts && blupi.IsInVehicle() && !blupi.IsOneShotAnimPlaying() && !blupi.IsTeleporting() &&
            !blupi.IsDeathLocked() && BlockTypes::isWater(blupi.GetBlockTypeAt(world.GetWorld())))
            Wreck();
        const bool canEnter = interacts && !blupi.IsInVehicle() && !blupi.IsBallooned() && !blupi.IsEcrased();
        const bool atWater = canEnter && BlockTypes::isWater(blupi.GetBlockTypeAt(world.GetWorld()));
        const bool waterAbove = BlockTypes::isWater(blupi.GetBlockTypeAbove(world.GetWorld()));
        const bool wasSurf = blupi.IsSurf(), wasNage = blupi.IsNage();

        SetCrates();
        const bool canHold = interacts && crouch && blupi.IsOnGround() && !blupi.IsInVehicle() && !blupi.IsBallooned() &&
                             !blupi.IsEcrased();
        const auto* crate = canHold ? InteractionSystem::CrateInFront(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(),
                                                                      std::sin(blupi.GetYaw()), -std::cos(blupi.GetYaw()))
                                    : nullptr;
        const float gap = crate != nullptr ? std::hypot(crate->currentX - blupi.GetX(), crate->currentZ - blupi.GetZ()) : 0.0f;
        holdingCrate = crate != nullptr && (holdingCrate || gap < 1.1f);
        blupi.SetCrateDriven((lastPushing && !jump) || holdingCrate);
        if (holdingCrate && !lastPulling) moveInput = 0.0f;
        blupi.SetSolidBoxes(world.SolidBigDecorBoxes());
        blupi.SetTurning(turnRemaining > 0.0f && !blupi.IsInVehicle());
        blupi.SetRidingLift(interaction.IsRidingLift());
        blupi.SetLiftUnder(interaction.RideLiftX(), interaction.RideLiftZ(), interaction.RideLiftIsConveyor());
        BlupiController::LiftTops tops{};
        const int count = blupi.IsInVehicle()
                              ? InteractionSystem::LiftTopsNear(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), tops)
                              : 0;
        blupi.SetLiftTops(tops, count);
        blupi.SetLiftBelow(blupi.GetVehicleMode() == Mode::Overcraft &&
                           InteractionSystem::LiftWithinOverHeight(world, blupi.GetX(), blupi.GetY(), blupi.GetZ()));
        sound.SetBlupiHidden(blupi.IsHidden());
        const float startFeet = blupi.GetY();
        blupi.SetTerrainAnimationPhase(world.GetAnimPhase());
        blupi.Step(world.GetWorld(), turnInput, moveInput, jump, crouch, look, kDt, tempPassable, atWater && !waterAbove,
                   atWater && waterAbove, wasPushingCrate, holdingCrate);
        if (interacts) TickSkate();
        if (interacts && blupi.HelicopterHitsCeiling(world.GetWorld(), tempPassable) && !blupi.IsDeathLocked() &&
            !blupi.IsTeleporting() && !blupi.IsOneShotAnimPlaying() && !blupi.IsShielded() && !blupi.IsHidden() &&
            !blupi.GetCheatSuperBlupi())
            Wreck();
        if (jump && !jumpWasDown && wasOnGround) sound.PlayJump();
        const auto ground = blupi.GetGroundBlockType(world.GetWorld());
        if (!wasOnGround && blupi.IsOnGround() && ground != BlockTypes::Spring) sound.PlayLand(ground);
        const bool inHelicopter = blupi.GetVehicleMode() == Mode::Helicopter;
        if (wasInHelicopter && !inHelicopter && !helicopterDeposited)
            interaction.ByeByeHelicopter(blupi.GetX(), blupi.GetY(), blupi.GetZ());
        wasInHelicopter = inHelicopter;
        helicopterDeposited = false;
        for (const auto& e : blupi.EventsThisFrame())
        {
            I("event", (int)e.kind);
            if (e.kind == BlupiController::EventKind::CeilingTapped)
                sound.Play(Sound::CeilingChannelFor(blupi.GetCeilingIcon()));
        }
        jumpWasDown = jump;
        if (wasEcrased && !blupi.IsEcrased())
            interaction.SpawnInvertBurst(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), true);
        if (wasTeleporting && !blupi.IsTeleporting())
        {
            float dx = 0.0f, dy = 0.0f, dz = 0.0f;
            if (world.FindTeleportDestination(blupi.GetTeleportIcon(), blupi.GetX(), blupi.GetY(), blupi.GetZ(), dx, dy, dz))
            {
                blupi.SetPosition(dx, dy, dz);
                interaction.StartContactGrace(dx, dy, dz);
                arrivalGuard = true;
                arrivalX = (int)std::lround(dx);
                arrivalZ = (int)std::lround(dz);
                interaction.SpawnTeleportArrival(world, dx, dy, dz);
            }
        }
        const bool edge = action && !actionWasDown;
        bool used = false;
        if (interacts) Actions(edge, used, startFeet, tempPassable, wasNage, wasSurf);
        actionWasDown = action;

        const int faceX = (int)std::lround(std::sin(blupi.GetYaw())), faceZ = (int)std::lround(-std::cos(blupi.GetYaw()));
        const auto power = blupi.GetSecretPower();
        const bool busy = blupi.IsInVehicle() || blupi.IsBallooned() || blupi.IsEcrased();
        const bool nowHelicopter = blupi.GetVehicleMode() == Mode::Helicopter;
        const bool canFire = blupi.GetVehicleMode() == Mode::Tank ||
                             (nowHelicopter && !blupi.IsOnGround() && !interaction.IsRidingLift());
        const float ix = blupi.GetX(), iy = blupi.GetY(), iz = blupi.GetZ();
        if ((graceWasInVehicle && !blupi.IsInVehicle()) || (wasTeleporting && !blupi.IsTeleporting()))
            interaction.StartContactGrace(ix, iy, iz);
        graceWasInVehicle = blupi.IsInVehicle();
        const bool canPush = !blupi.IsInVehicle() && !blupi.IsEcrased();

        InteractionSystem::CratePushInput push;
        push.blupiX = ix;
        push.blupiY = iy;
        push.blupiZ = iz;
        push.facingX = std::sin(blupi.GetYaw());
        push.facingZ = -std::cos(blupi.GetYaw());
        push.onGround = blupi.IsOnGround();
        push.canPush = canPush && !blupi.IsBallooned() && !blupi.IsNage() && !blupi.IsSurf() && !blupi.IsDeathLocked() &&
                       !blupi.IsGhost();
        push.walkingForward = crateMove > 0.0f;
        push.holding = holdingCrate;
        push.pullingBack = holdingCrate && crateMove < 0.0f;
        push.power = power == SecretPower::Power;
        push.blupiClearAt = [this, tempPassable](float x, float y, float z)
        { return BlupiController::IsClearAt(world.GetWorld(), x, y, z, tempPassable); };
        const auto out = interaction.UpdateCratePush(kDt, world, push);
        if (interacts && out.holdBlupi && !blupi.IsDeathLocked())
        {
            blupi.FollowCrate(world.GetWorld(), out.blupiX, out.blupiZ, 4.0f * kDt, tempPassable);
            if (turnInput == 0.0f)
            {
                float delta = std::remainder(std::atan2(out.faceX, -out.faceZ) - blupi.GetYaw(), 2.0f * 3.14159265358979f);
                const float most = BlupiController::kTurnSpeed * kDt;
                delta = std::clamp(delta, -most, most);
                blupi.SetYaw(blupi.GetYaw() + delta);
            }
        }
        interaction.Update(kDt, world, ix, iy, iz, 0.0f, sound, blupi.GetAnimState() == Anim::Down, blupi.IsBallooned(), faceX,
                           faceZ, blupi.IsInvincible(),
                           power != SecretPower::Shield && power != SecretPower::Hide && power != SecretPower::Power,
                           power != SecretPower::Shield && !busy, power == SecretPower::None && !busy,
                           power != SecretPower::Shield && power != SecretPower::Cloud && !busy, fire, canFire,
                           power == SecretPower::Cloud, power != SecretPower::Hide, edge, canPush, 0.0f, holdingCrate,
                           blupi.GetVehicleMode() == Mode::Jeep || blupi.GetVehicleMode() == Mode::Tank ||
                               blupi.GetVehicleMode() == Mode::Skateboard,
                           nowHelicopter, blupi.IsHidden(), Focused(),
                           winCheer || blupi.IsBye() || blupi.IsDeathLocked() || blupi.IsDeathHidden(), interacts,
                           blupi.GetYaw(), freeze);
        if (interacts && edge && !used && !interaction.ActionPressSpent() && blupi.GetAnimState() == Anim::Stop)
            blupi.TriggerReaction(Anim::Non, BlupiController::kNonDuration);
        ResolveVoyage();
        ResolveDeath();
        ResolvePickup();
        if (interacts)
        {
            interaction.TickPollutionPuff(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(),
                                          blupi.GetVehicleMode() == Mode::Helicopter, blupi.GetVehicleMode() == Mode::Overcraft,
                                          blupi.GetVehicleMode() == Mode::Jeep, blupi.GetVehicleMode() == Mode::Tank,
                                          blupi.GetX() != xBefore, blupi.GetVelocityY() > 0.0f, faceX);
            interaction.TickMagicTrail(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), power == SecretPower::Shield,
                                       power == SecretPower::Power);
        }
        for (const auto& e : interaction.EventsThisFrame())
        {
            I("interaction", (int)e.kind);
            F("pickupX", e.pickupX); F("pickupY", e.pickupY); F("pickupZ", e.pickupZ);
            I("voyageKind", (int)e.voyageKind); I("voyageIcon", e.voyageIconId);
            F("voyageX", e.voyageWorldX); F("voyageY", e.voyageWorldY); F("voyageZ", e.voyageWorldZ);
            F("fixedX", e.voyageFixedX); F("fixedY", e.voyageFixedY);
            I("deathKind", (int)e.deathLockKind); I("deathRespawn", e.deathLockShouldRespawn ? 1 : 0);
        }
        Events(wasBallooned);
        State();
        ++tick;
    }

    void Flag(const char* name, bool v) { I(name, v ? 1 : 0); }

    void State()
    {
        const auto& w = world.GetWorld();
        F("x", blupi.GetX()); F("y", blupi.GetY()); F("z", blupi.GetZ()); F("yaw", blupi.GetYaw());
        for (const float v : blupi.GetMovementSignature()) F("movement", v);
        I("anim", (int)blupi.GetAnimState()); I("icon", blupi.GetAnimIcon()); I("rawIcon", blupi.GetRawAnimIcon());
        I("displayIcon", blupi.GetDisplayAnimIcon()); I("hold", blupi.GetAnimHoldFrame());
        Flag("elementSheet", blupi.AnimIconUsesElementSheet());
        Flag("onGround", blupi.IsOnGround()); Flag("ecrased", blupi.IsEcrased()); Flag("balloon", blupi.IsBallooned());
        Flag("invincible", blupi.IsInvincible()); Flag("inverted", blupi.IsInverted()); Flag("suspended", blupi.IsSuspended());
        Flag("ghost", blupi.IsGhost()); Flag("teleporting", blupi.IsTeleporting()); Flag("bye", blupi.IsBye());
        Flag("oneShot", blupi.IsOneShotAnimPlaying()); Flag("mockery", blupi.MockeryStarted());
        Flag("deathLocked", blupi.IsDeathLocked()); Flag("deathHidden", blupi.IsDeathHidden());
        Flag("frozen", blupi.IsPickupFrozen()); Flag("surf", blupi.IsSurf()); Flag("nage", blupi.IsNage());
        Flag("wind", blupi.IsInWind()); Flag("reaction", blupi.IsReactionPlaying()); Flag("motor", blupi.HasVehicleMotor());
        Flag("motorHigh", blupi.IsVehicleMotorHigh());
        I("power", (int)blupi.GetSecretPower()); I("timeShield", blupi.GetTimeShield()); I("level", blupi.GetSecretPowerLevel());
        I("vehicle", (int)blupi.GetVehicleMode()); I("water", blupi.GetWaterGaugeLevel()); I("look", blupi.GetLookVertical());
        F("tilt", blupi.GetVehicleTilt()); F("opacity", blupi.GetDrawOpacity(world.GetAnimPhase()));
        F("hangYaw", blupi.GetHangFacingYaw());
        F("validX", blupi.GetValidX()); F("validY", blupi.GetValidY()); F("validZ", blupi.GetValidZ());
        I("ground", blupi.GetGroundBlockType(w)); I("above", blupi.GetBlockTypeAbove(w)); I("at", blupi.GetBlockTypeAt(w));

        I("treasures", interaction.TreasuresCollected()); I("total", interaction.TotalTreasures());
        I("keys", interaction.Key1Count() + 10 * interaction.Key2Count() + 100 * interaction.Key3Count());
        I("lives", interaction.Lives()); I("gameOver", interaction.GameOverCount()); I("dynamite", interaction.DynamiteCount());
        I("perso", interaction.PersoCount()); I("bullets", interaction.BulletCount());
        Flag("exit", interaction.ExitReached()); Flag("golden", interaction.ExitWasGoldenKey());
        I("deathObject", interaction.DeathObject()); Flag("lift", interaction.IsRidingLift());
        F("rideX", interaction.RideDeltaX()); F("rideZ", interaction.RideDeltaZ()); F("rideY", interaction.RideStandY());
        Flag("voyage", interaction.VoyageActive()); Flag("voyageVisible", interaction.VoyageIconVisible());
        I("voyageIcon", interaction.VoyageIconId());
        if (interaction.VoyageActive())
        {
            F("voyageProgress", interaction.VoyageProgress()); F("voyageDrawX", interaction.VoyageDrawX());
            F("voyageDrawY", interaction.VoyageDrawY());
        }
        const auto treasure = InteractionSystem::NearestTreasureDistance(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        F("treasure", treasure ? *treasure : -1.0f);
        const auto objective = InteractionSystem::NearestObjectiveDistance(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        F("objective", objective ? *objective : -1.0f);
        if (tick % 40 == 0)
        {
            const auto below = blupi.FindStandingGroundBelow(w, blupi.GetX(), blupi.GetY(), blupi.GetZ(), false);
            F("below", below ? *below : -1.0f);
            Flag("stand", BlupiController::CanStandAt(w, blupi.GetX(), blupi.GetY(), blupi.GetZ()));
        }
        if (tick % 20 == 0)
            if (const auto goal = InteractionSystem::NearestObjective(world, blupi.GetX(), blupi.GetY(), blupi.GetZ()))
            {
                F("goal", goal->distance); F("goalX", goal->dx); F("goalY", goal->dy); F("goalZ", goal->dz);
            }
        for (const auto& p : interaction.ByeByePieces())
        {
            I("pieceType", (int)p.look.type); I("pieceFan", p.fanIcon); F("pieceX", p.x); F("pieceY", p.y); F("pieceZ", p.z);
            F("pieceTurn", p.rotationDegrees); F("piecePhase", p.phase); F("pieceSpeed", p.speedX);
        }
        int index = 0;
        for (const auto& o : world.GetMobileObjects())
        {
            I("object", index++);
            I("type", (int)o.type); Flag("active", o.active);
            if (!o.active) continue;
            F("objectX", o.currentX); F("objectY", o.currentY); F("objectZ", o.currentZ); F("phase", o.phase);
            F("startX", o.posStartX); F("startY", o.posStartY); F("startZ", o.posStartZ);
            F("endX", o.posEndX); F("endY", o.posEndY); F("endZ", o.posEndZ);
            I("step", o.patrolStep); F("time", o.patrolTime); I("visual", o.visualIcon);
            const auto look = ResolveObjectVisual(o.type, (int)o.phase, o.visualIcon);
            I("lookIcon", look.icon); I("lookSheet", (int)look.textureSource); Flag("lookVisible", look.visible);
        }
        I("animPhase", world.GetAnimPhase()); I("revision", (int)w.blockRevision());
        const auto& history = sound.History();
        for (std::size_t k = 0; k < history.Size(); ++k)
        {
            const auto& r = history.At(k);
            I("sound", r.channel); I("outcome", (int)r.outcome); F("soundDistance", r.distance);
        }
    }

    void WorldState()
    {
        const auto& w = world.GetWorld();
        const int n = w.blocksPerAxis();
        for (int x = 0; x < n; ++x)
            for (int y = 0; y < n; ++y)
                for (int z = 0; z < n; ++z)
                    hash.add(w.getBlock((std::uint16_t)x, (std::uint16_t)y, (std::uint16_t)z).type());
    }
};

int main(int argc, char** argv)
{
    constexpr int kTicks = 3600, kTicksPerLine = 60;
    std::vector<std::filesystem::path> files;
    for (const auto& entry : std::filesystem::recursive_directory_iterator(argv[1]))
        if (entry.path().extension() == ".vwr") files.push_back(entry.path());
    std::sort(files.begin(), files.end(), [](const auto& a, const auto& b) { return a.generic_string() < b.generic_string(); });
    const std::string only = argc > 2 ? argv[2] : "";
    const int from = argc > 4 ? std::atoi(argv[3]) : 0, to = argc > 4 ? std::atoi(argv[4]) : -1;
    std::uint32_t number = 0;
    for (const auto& path : files)
    {
        ++number;
        const std::string name = std::filesystem::relative(path, argv[1]).generic_string();
        if (!only.empty() && name != only) continue;
        Host host;
        host.seed = number * 7919u;
        if (!host.world.LoadFromVwrFile(path.string())) return 1;
        host.interaction.SeedRandom(number);
        host.blupi.SetPosition(host.world.GetSpawnRenderX(), host.world.GetSpawnRenderY(), host.world.GetSpawnRenderZ());
        host.blupi.SetYaw(host.world.GetSpawnYaw());
        if (only.empty()) std::printf("world %s\n", name.c_str());
        for (int t = 0; t < kTicks; ++t)
        {
            host.print = t >= from && t <= to;
            host.Tick();
            if (only.empty() && (t + 1) % kTicksPerLine == 0)
                std::printf("%d %016llx\n", t + 1, (unsigned long long)host.hash.h);
        }
        host.WorldState();
        if (only.empty()) std::printf("end %016llx\n", (unsigned long long)host.hash.h);
    }
}
