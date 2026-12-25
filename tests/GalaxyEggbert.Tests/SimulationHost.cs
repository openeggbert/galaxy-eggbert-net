using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;
using static GalaxyEggbert.Game.ObjectDefinitionRegistry;
using Anim = GalaxyEggbert.Game.BlupiController.AnimState;
using Cause = GalaxyEggbert.Game.BlupiController.DeathCause;
using Freeze = GalaxyEggbert.Game.BlupiController.PickupFreezeKind;
using Kind = GalaxyEggbert.Game.InteractionSystem.EventKind;
using Mode = GalaxyEggbert.Game.BlupiController.VehicleMode;
using Voyage = GalaxyEggbert.Game.InteractionSystem.VoyageKind;

namespace GalaxyEggbert.Tests;

/// <summary>
/// The simulation run without the game: tools/reference/simulation.Cpp's host, over the port. It plays the same
/// pseudo-random keys and hashes the same state, so the two must agree tick by tick.
/// </summary>
internal sealed class SimulationHost
{
    private float kDt = 1.0f / 60.0f;

    public readonly WorldRuntime world = new();
    public readonly BlupiController blupi = new();
    public readonly InteractionSystem interaction = new();
    private readonly Sound sound = new();
    private readonly ReusablePickup reusable = new();
    public uint seed = 1;
    public Fnv hash = new();
    public readonly List<string> lines = [];
    public bool print;
    public int tick;

    int stage = 0, stageTicks = 0;
    /// <summary>Sets the keys instead of the script (tools/preview).</summary>
    public Action? Keys { get; set; }
    internal int turn = 0, move = 0;
    internal bool jump = false, crouch = false, look = false, action = false, fire = false;
    bool actionWasDown = false, jumpWasDown = false, downWasHeld = false;
    float turnRemaining = 0.0f, turnDuration = 1.0f, turnStartYaw = 0.0f;
    bool holdingCrate = false, wasPushingCrate = false;
    bool arrivalGuard = false;
    int arrivalX = 0, arrivalZ = 0;
    bool graceWasInVehicle = false, wasInHelicopter = false, helicopterDeposited = false;
    bool skateActive = false, skateTake = false;
    float skateSeconds = 0.0f;
    int skateIndex = 0;
    MobileObjSpec skateDeposit = new();
    bool winCheer = false, freeze = false;

    int Rnd(int n)
    {
        seed = seed * 1664525u + 1013904223u;
        return (int)((seed >> 8) % (uint)n);
    }

    void F(string name, float v)
    {
        hash.Add(BitConverter.SingleToUInt32Bits(v));
        if (print) lines.Add($"{tick} {name} {BitConverter.SingleToUInt32Bits(v):x8} {v}");
    }

    void I(string name, int v)
    {
        hash.Add((uint)v);
        if (print) lines.Add($"{tick} {name} {v}");
    }

    bool Has(Kind kind)
    {
        foreach (var e in interaction.EventsThisFrame())
            if (e.Kind == kind) return true;
        return false;
    }

    InteractionSystem.Event Find(Kind kind)
    {
        foreach (var e in interaction.EventsThisFrame())
            if (e.Kind == kind) return e;
        return default;
    }

    bool Focused()
    {
        return !blupi.IsOnGround() || !(blupi.IsPickupFrozen() || blupi.IsTeleporting() || blupi.IsBye() || winCheer);
    }

    void SetCrates()
    {
        List<Float3> cells = [];
        foreach (var obj in world.GetMobileObjects())
            if (obj.Active && GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.StaticObstacle)
                cells.Add(new(obj.CurrentX + 50, obj.CurrentY, obj.CurrentZ + 50));
        blupi.SetCrateCells(cells);
    }

    void Place(float x, float y, float z)
    {
        blupi.SetPosition(x, y, z);
        SetCrates();
        blupi.SettleOnGround(world.GetWorld(), WorldRuntime.IsTempPassableAtPhase(world.GetAnimPhase()));
    }

    void PlaceObject(MobileObjSpec spec)
    {
        var objects = world.GetMobileObjectsMutable();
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

    static ObjectType TypeOf(Mode mode)
    {
        switch (mode)
        {
            case Mode.Helicopter: return ObjectType.ObjectType13;
            case Mode.Jeep: return ObjectType.ObjectType19;
            case Mode.Tank: return ObjectType.ObjectType28;
            case Mode.Skateboard: return ObjectType.ObjectType24;
            default: return ObjectType.ObjectType46;
        }
    }

    static Mode ModeOf(ObjectType type)
    {
        switch (type)
        {
            case ObjectType.ObjectType13: return Mode.Helicopter;
            case ObjectType.ObjectType19: return Mode.Jeep;
            case ObjectType.ObjectType28: return Mode.Tank;
            case ObjectType.ObjectType24: return Mode.Skateboard;
            case ObjectType.ObjectType46: return Mode.Overcraft;
            default: return Mode.None;
        }
    }

    void Wreck()
    {
        if (!blupi.IsInVehicle()) return;
        interaction.SpawnWreck(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        blupi.TriggerDismount();
        sound.Play(SoundChannel.SoundChannel10);
    }

    void Dismount()
    {
        MobileObjSpec deposited = new();
        deposited.Type = TypeOf(blupi.GetVehicleMode());
        deposited.PosStartX = deposited.PosEndX = deposited.CurrentX = blupi.GetX();
        deposited.PosStartY = deposited.PosEndY = deposited.CurrentY = blupi.GetY();
        deposited.PosStartZ = deposited.PosEndZ = deposited.CurrentZ = blupi.GetZ();
        if (blupi.GetVehicleMode() == Mode.Skateboard)
        {
            blupi.TriggerOneShotAnim(Anim.DeposeSkate, BlupiController.kDeposeSkateDuration);
            blupi.TriggerDismount();
            skateActive = true;
            skateTake = false;
            skateSeconds = 12.0f / 20.0f;
            skateDeposit = deposited;
            return;
        }
        helicopterDeposited = blupi.GetVehicleMode() == Mode.Helicopter;
        blupi.TriggerDismount();
        PlaceObject(deposited);
    }

    void TickSkate()
    {
        if (!skateActive) return;
        skateSeconds -= kDt;
        if (skateSeconds > 0.0f) return;
        skateActive = false;
        var objects = world.GetMobileObjectsMutable();
        if (skateTake)
        {
            if (skateIndex < objects.Count && objects[skateIndex].Type == ObjectType.ObjectType24)
                objects[skateIndex].Active = false;
        }
        else PlaceObject(skateDeposit.Clone());
    }

    void Die(SoundChannel channel, Cause cause, bool respawn)
    {
        sound.Play(channel);
        blupi.TriggerDeathLock(cause, respawn);
    }

    // Stands for the camera's projection, which the reference has not.
    float HudX(float x) { return 320.0f + (x - blupi.GetX()) * 24.0f; }
    float HudY(float y, float z) { return 240.0f - (y - blupi.GetY()) * 24.0f + (z - blupi.GetZ()) * 8.0f; }

    void Ascend(Voyage kind, float offset, int icon, float x, float y, float z)
    {
        float hudX = HudX(x), hudY = HudY(y, z);
        interaction.BeginVoyage(world, kind, icon, false, hudX, hudY, hudX, hudY - offset, sound, x, y, z);
    }

    void ResolveVoyage()
    {
        if (!Has(Kind.VoyageRequested)) return;
        var e = Find(Kind.VoyageRequested);
        float px = HudX(e.VoyageWorldX), py = HudY(e.VoyageWorldY, e.VoyageWorldZ);
        if (e.VoyageIsAscend)
        {
            interaction.BeginVoyage(world, e.VoyageKind, e.VoyageIconId, false, px, py, px, py - e.VoyageAscendOffsetY,
                                    sound, e.VoyageWorldX, e.VoyageWorldY, e.VoyageWorldZ);
            return;
        }
        if (e.VoyageWorldIsStart)
            interaction.BeginVoyage(world, e.VoyageKind, e.VoyageIconId, e.VoyageIsButtonChannel, px, py,
                                    e.VoyageFixedX, e.VoyageFixedY, sound);
        else
            interaction.BeginVoyage(world, e.VoyageKind, e.VoyageIconId, e.VoyageIsButtonChannel, e.VoyageFixedX,
                                    e.VoyageFixedY, px, py, sound);
    }

    void ResolveDeath()
    {
        if (Has(Kind.DeathLockRequested))
        {
            var e = Find(Kind.DeathLockRequested);
            Cause cause = e.DeathLockKind == InteractionSystem.PendingDeathKind.Clear1   ? Cause.Clear1
                                : e.DeathLockKind == InteractionSystem.PendingDeathKind.Clear2 ? Cause.Clear2
                                                                                                 : Cause.Glu;
            blupi.TriggerDeathLock(cause, e.DeathLockShouldRespawn);
        }
        bool respawn = false;
        if (!blupi.ConsumeDeathLockResolved(ref respawn)) return;
        if (respawn) Place(blupi.GetValidX(), blupi.GetValidY(), blupi.GetValidZ());
        if (interaction.Lives() <= 0)
        {
            interaction.LoseLife();
            return;
        }
        float startX = 210.0f + 16.0f * (float)interaction.Lives();
        interaction.BeginVoyage(world, Voyage.LifeLoss, 48, false, startX, 417.0f, HudX(blupi.GetX()),
                                HudY(blupi.GetY(), blupi.GetZ()), sound);
    }

    bool StartPickup(Kind kind, Freeze freeze, ObjectType type, SoundChannel channel)
    {
        if (!Has(kind)) return false;
        var e = Find(kind);
        reusable.X = e.PickupX;
        reusable.Y = e.PickupY;
        reusable.Z = e.PickupZ;
        reusable.Type = type;
        if (blupi.TriggerPickupFreeze(freeze))
        {
            sound.Play(channel);
            if (freeze == Freeze.Charge) blupi.TriggerCloud();
        }
        reusable.RestoreIfReady(world, interaction, blupi.IsPickupFrozen());
        return true;
    }

    void ResolvePickup()
    {
        if (blupi.ConsumePickupFreezeResolved(out Freeze kind))
        {
            switch (kind)
            {
                case Freeze.Sucette:
                    blupi.TriggerPower();
                    interaction.ResetMagicTrail(blupi.GetX(), blupi.GetY(), blupi.GetZ());
                    break;
                case Freeze.Drink:
                    blupi.TriggerHide();
                    break;
                case Freeze.Charge:
                    blupi.TriggerCloud();
                    break;
            }
        }
        reusable.RestoreIfReady(world, interaction, blupi.IsPickupFrozen());
        if (Has(Kind.DynamiteTaken))
            blupi.TriggerOneShotAnim(Anim.TakeDynamite, BlupiController.kTakeDynamiteDuration);
        if (!StartPickup(Kind.PowerGranted, Freeze.Sucette, ObjectType.ObjectType26, SoundChannel.SoundChannel50) &&
            !StartPickup(Kind.HideGranted, Freeze.Drink, ObjectType.ObjectType30, SoundChannel.SoundChannel57))
            StartPickup(Kind.CloudGranted, Freeze.Charge, ObjectType.ObjectType31, SoundChannel.SoundChannel58);
    }

    void Actions(bool edge, ref bool used, float startFeet, bool tempPassable, bool wasNage, bool wasSurf)
    {
        var w = world.GetWorld();
        bool dying = blupi.IsDeathLocked() || blupi.IsDeathHidden();
        float x = blupi.GetX(), y = blupi.GetY(), z = blupi.GetZ();
        if (!dying && y < -27.0f)
        {
            Die(SoundChannel.SoundChannel8, Cause.Clear2, true);
            Ascend(Voyage.Clear2Ascend, 300.0f, 230, x, y, z);
        }
        if (!dying && !blupi.IsInvincible() && blupi.IsTouchingLava(w))
        {
            Die(SoundChannel.SoundChannel8, Cause.Clear3, true);
            Ascend(Voyage.Clear3Ascend, 2000.0f, 40, x, y, z);
        }
        bool open = !dying && !blupi.IsInvincible() && !blupi.HasVehicleHazardImmunity() && Focused();
        if (open && blupi.GetGroundBlockType(w) == BlockTypes.Spike)
        {
            interaction.SpawnEffect(world, ObjectType.ObjectType53, x, y, z);
            Die(SoundChannel.SoundChannel51, Cause.Glu, true);
        }
        if (open && blupi.GetBlockTypeAt(w) == BlockTypes.Drip) Die(SoundChannel.SoundChannel51, Cause.Glu, true);
        int here = blupi.GetBlockTypeAt(w), under = blupi.GetGroundBlockType(w);
        if (!dying && !blupi.IsInvincible() && (under == BlockTypes.Blitz || here == BlockTypes.Blitz) &&
            WorldRuntime.IsBlitzActiveAtPhase(world.GetAnimPhase()))
            Die(SoundChannel.SoundChannel8, Cause.Clear1, true);
        if (!dying && !blupi.IsInvincible() && Focused() && blupi.GetBlockTypeAt(w) == BlockTypes.Crusher &&
            WorldRuntime.IsCrusherActiveAtPhase(world.GetAnimPhase()) && blupi.TriggerCrush())
        {
            interaction.SpawnInvertBurst(world, x, y, z, true);
            interaction.SpawnEffect(world, ObjectType.ObjectType90, x, y, z);
        }
        if (!dying && !blupi.IsInvincible() && !blupi.HasVehicleHazardImmunity() && Focused() &&
            blupi.IsTouchingSawBlade(w, startFeet))
        {
            blupi.TriggerDeathLock(Cause.Clear4, true);
            interaction.SpawnSawDeathBurst(world, x, y, z, sound);
        }
        if (blupi.GetGroundBlockType(w) == BlockTypes.Spring && blupi.IsInVehicle() && !blupi.IsShielded() &&
            !blupi.IsHidden() && !blupi.GetCheatSuperBlupi())
            Wreck();
        if (blupi.GetGroundBlockType(w) == BlockTypes.Spring && blupi.TriggerSpringBounce(jump && Focused()))
            sound.Play(SoundChannel.SoundChannel41);
        if (blupi.IsMockeryCooldownElapsed() && !blupi.IsInVehicle() && !blupi.IsSuspended() && !blupi.IsBallooned() &&
            !blupi.IsEcrased() && !blupi.IsDeathLocked() && !blupi.IsTeleporting() && !blupi.IsBye() &&
            !blupi.IsPickupFrozen() && !blupi.IsOneShotAnimPlaying())
        {
            bool airborne = !blupi.IsOnGround() && !blupi.IsSurf() && !blupi.IsNage();
            BlupiAction taunt = InteractionSystem.MockeryDetect(world, x, y, z, blupi.GetYaw(), airborne);
            if (taunt != BlupiAction.None)
                blupi.ArmOuf(taunt == BlupiAction.Mockery    ? Anim.Mockery
                             : taunt == BlupiAction.Mockeryi ? Anim.Mockeryi
                                                              : Anim.Mockeryp);
        }
        if (!blupi.IsBye() && BlockTypes.IsWorldSelect((ushort)blupi.GetBlockTypeAt(w)) && Rnd(40) == 0 &&
            blupi.TriggerBye())
            sound.Play(SoundChannel.SoundChannel32);

        var above = blupi.GetBlockTypeAbove(w);
        if (arrivalGuard && ((int)Std.Lround(blupi.GetX()) != arrivalX || (int)Std.Lround(blupi.GetZ()) != arrivalZ))
            arrivalGuard = false;
        if (BlockTypes.IsTeleporter(above) && !interaction.ContactGraceActive() && !arrivalGuard && Focused() &&
            blupi.TriggerTeleport(above))
        {
            sound.Play(SoundChannel.SoundChannel71);
            interaction.SpawnTeleportArc(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        }
        if (world.TryConsumeFan(blupi.GetX(), blupi.GetY(), blupi.GetZ()) is { } fan)
        {
            var cell = world.LastConsumedFan();
            interaction.ByeByeFan(fan, cell[0], cell[1], cell[2]);
            interaction.SpawnFanHitFlash(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
            if (blupi.IsInvincible()) sound.Play(SoundChannel.SoundChannel10);
            else
            {
                bool soul = interaction.RollClear2Coinflip();
                Die(SoundChannel.SoundChannel10, soul ? Cause.Clear2 : Cause.Clear1, false);
                if (soul) Ascend(Voyage.Clear2Ascend, 300.0f, 230, blupi.GetX(), blupi.GetY(), blupi.GetZ());
            }
        }
        bool wasDry = !wasSurf && !wasNage, nowDry = !blupi.IsSurf() && !blupi.IsNage();
        if (wasDry && !nowDry && !interaction.HasActiveObjectOfType(world, ObjectType.ObjectType14))
            interaction.SpawnWaterSplash(world, ObjectType.ObjectType14, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        if (blupi.JumpedOutOfWater() && !interaction.HasActiveObjectOfType(world, ObjectType.ObjectType35))
            interaction.SpawnWaterSplash(world, ObjectType.ObjectType35, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        if (blupi.IsNage() && (world.GetAnimPhase() % 70 == 0 || world.GetAnimPhase() % 70 == 28))
            interaction.SpawnWaterBubble(world, w, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        if (blupi.JustDrowned() && !blupi.IsInvincible()) Die(SoundChannel.SoundChannel26, Cause.Drown, true);

        int ground = blupi.GetGroundBlockType(w);
        bool hazard = ground == BlockTypes.Lava || ground == BlockTypes.Spike || ground == BlockTypes.Saw ||
                            ground == BlockTypes.Temp || blupi.GetBlockTypeAt(w) == BlockTypes.Drip;
        bool trajectory = interaction.IsTrajectoryCell(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        I("trajectory", trajectory ? 1 : 0);
        blupi.UpdateSafePosition(!hazard && !blupi.IsNage() && !blupi.IsShielded() && !blupi.IsHidden() &&
                                 !interaction.IsRidingLift() && !trajectory);
        if (edge)
        {
            if ((!blupi.IsInVehicle() || blupi.GetVehicleMode() == Mode.Helicopter) && !blupi.IsBallooned() &&
                !blupi.IsInvincible())
            {
                if (world.TryActivateSwitch(blupi.GetX(), blupi.GetY(), blupi.GetZ(), blupi.IsOnGround()) is { } on)
                {
                    used = true;
                    sound.Play(on ? SoundChannel.SoundChannel77 : SoundChannel.SoundChannel76);
                    blupi.TriggerOneShotAnim(Anim.Switch, BlupiController.kSwitchDuration);
                }
            }
            bool hands = !blupi.IsInVehicle() && !blupi.IsBallooned() && !blupi.IsEcrased() && !interaction.IsRidingLift();
            bool feet = blupi.BothFeetOnGround(w, tempPassable);
            I("feet", feet ? 1 : 0);
            if (interaction.PlaceDynamite(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), feet, hands))
            {
                used = true;
                blupi.TriggerOneShotAnim(Anim.PutDynamite, BlupiController.kPutDynamiteDuration);
            }
            else
            {
                int before = interaction.PersoCount();
                bool perso = interaction.TryPerso(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), feet, hands);
                used = used || perso;
                if (perso && interaction.PersoCount() < before)
                    blupi.TriggerOneShotAnim(Anim.Ouf2, BlupiController.kOuf2Duration);
                else if (!perso && before > 0 && hands)
                    blupi.TriggerReaction(Anim.Ouf3, BlupiController.kOuf3Duration);
                ResolveVoyage();
            }
            if (blupi.IsInVehicle())
            {
                used = true;
                if (blupi.CanLeaveVehicle(w, interaction.IsRidingLift(), tempPassable)) Dismount();
            }
            else if (!skateActive)
            {
                var objects = world.GetMobileObjectsMutable();
                for (int k = 0; k < objects.Count; ++k)
                {
                    var obj = objects[k];
                    Mode mode = ModeOf(obj.Type);
                    if (!obj.Active || mode == Mode.None) continue;
                    if (!InteractionSystem.BlupiTouches(obj.Type, obj.CurrentX - blupi.GetX(), obj.CurrentY - blupi.GetY(),
                                                         obj.CurrentZ - blupi.GetZ()) ||
                        !blupi.TriggerMount(mode, blupi.IsNage(), blupi.IsSurf()))
                        continue;
                    used = true;
                    if (mode == Mode.Skateboard)
                    {
                        blupi.TriggerOneShotAnim(Anim.TakeSkate, BlupiController.kTakeSkateDuration);
                        skateActive = true;
                        skateTake = true;
                        skateSeconds = 8.0f / 20.0f;
                        skateIndex = k;
                        break;
                    }
                    obj.Active = false;
                    break;
                }
            }
        }
    }

    void Events(bool wasBallooned)
    {
        if (Has(Kind.TankFired)) blupi.TriggerOneShotAnim(Anim.FireTank, BlupiController.kFireTankDuration);
        if (Has(Kind.GlueDropStarted)) blupi.TriggerOneShotAnim(Anim.HelicoGlu, BlupiController.kHelicoGluDuration);
        if (Has(Kind.GlueDropped)) blupi.KickUp(BlupiController.kHelicoGluKick);
        if (Has(Kind.EnemyNearMiss) && !blupi.IsInVehicle() && !blupi.IsBallooned() && !blupi.IsEcrased() &&
            !blupi.IsNage() && !blupi.IsSurf() && !blupi.IsShielded())
            blupi.ArmOuf(Anim.Ouf4);
        wasPushingCrate = interaction.CrateBeingPushedThisFrame();
        if (interaction.ExitReached() && !winCheer && Rnd(30) == 0)
        {
            if (blupi.IsInVehicle()) blupi.TriggerDismount();
            winCheer = blupi.TriggerOneShotAnim(Anim.Win, BlupiController.kWinDuration);
        }
        if (winCheer && !blupi.IsOneShotAnimPlaying()) winCheer = false;
        if (interaction.IsRidingLift())
            blupi.RideLift(world.GetWorld(), blupi.GetX() + interaction.RideDeltaX(), interaction.RideStandY(),
                           blupi.GetZ() + interaction.RideDeltaZ());
        if (Has(Kind.ShieldGranted) && blupi.TriggerShield())
            interaction.ResetMagicTrail(blupi.GetX(), blupi.GetY(), blupi.GetZ());
        if (Has(Kind.InvertGranted) && blupi.TriggerInvert())
            interaction.SpawnInvertBurst(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), true);
        if (blupi.JustExpiredInvert())
            interaction.SpawnInvertBurst(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), false);
        if (blupi.JustCrossedSecretPowerWarning()) sound.Play(SoundChannel.SoundChannel43);
        if (Has(Kind.BalloonTouched) && blupi.TriggerBalloon()) sound.Play(SoundChannel.SoundChannel40);
        if (Has(Kind.BalloonPopped)) blupi.PopBalloon();
        if (wasBallooned && !blupi.IsBallooned())
            interaction.SpawnEffect(world, ObjectType.ObjectType91, blupi.GetX(), blupi.GetY(), blupi.GetZ());
    }

    // Beside an object (each type as often as another), at a BigDecor, or at a block that is not a plain cube.
    void PlaceSomewhere()
    {
        var objects = world.GetMobileObjects();
        var decors = world.GetBigDecorCells();
        int where = Rnd(5);
        if (where < 3 && objects.Count != 0)
        {
            var any = objects[Rnd(objects.Count)];
            List<int> kinds = [];
            foreach (var obj in objects)
                if (obj.Active && !kinds.Contains((int)obj.Type)) kinds.Add((int)obj.Type);
            int kind = kinds.Count == 0 ? (int)any.Type : kinds[Rnd(kinds.Count)];
            int aside = Rnd(9) - 4, up = Rnd(3), ahead = Rnd(9) - 4;
            int skip = Rnd(5);
            foreach (var obj in objects)
            {
                if (!obj.Active || (int)obj.Type != kind || --skip > 0) continue;
                Place(obj.CurrentX + (float)aside * 0.3f, obj.CurrentY + (float)up * 0.5f, obj.CurrentZ + (float)ahead * 0.3f);
                blupi.SetYaw((float)Rnd(4) * 1.5707964f + (Rnd(3) == 0 ? 0.3f : 0.0f));
                break;
            }
            return;
        }
        if (where == 3 && decors.Count != 0)
        {
            var decor = decors[Rnd(decors.Count)];
            int aside = Rnd(9) - 4, up = Rnd(3), ahead = Rnd(9) - 4;
            blupi.SetPosition(decor.WorldX + (float)aside * 0.2f, decor.WorldY + (float)up * 0.4f, decor.WorldZ + (float)ahead * 0.2f);
            return;
        }
        var w = world.GetWorld();
        for (int tries = 0; tries < 3000; ++tries)
        {
            int gx = Rnd(100), gy = Rnd(100), gz = Rnd(100);
            var type = w.GetBlock((ushort)gx, (ushort)gy, (ushort)gz).Type;
            if (type == BlockTypes.Air || (tries < 2500 && BlockDefinitionRegistry.Instance.Get(type).CollisionMask == 0xFFFF)) continue;
            float up = Rnd(2) == 0 ? 1.0f : 0.0f;
            Place((float)(gx - 50), (float)gy + up, (float)(gz - 50));
            break;
        }
    }

    // An object of any type near him, still or on a path.
    void AddObject()
    {
        var type = (ObjectType)(1 + Rnd(203));
        if (!IsSupportedObjectType(type)) return;
        MobileObjSpec spec = new();
        spec.Type = type;
        int aside = Rnd(7) - 3, up = Rnd(4) - 1, ahead = Rnd(7) - 3, path = Rnd(5);
        float half = Rnd(2) == 0 ? 0.5f : 0.0f;
        spec.PosStartX = spec.PosEndX = spec.CurrentX = (float)Std.Lround(blupi.GetX()) + (float)aside * 0.5f;
        spec.PosStartY = spec.PosEndY = spec.CurrentY = (float)Std.Lround(blupi.GetY()) + (float)up * 0.5f + half;
        spec.PosStartZ = spec.PosEndZ = spec.CurrentZ = (float)Std.Lround(blupi.GetZ()) + (float)ahead * 0.5f;
        if (path == 1) spec.PosEndX += 3.0f;
        if (path == 2) spec.PosEndZ -= 3.0f;
        if (path == 3) spec.PosEndY += 2.0f;
        PlaceObject(spec);
    }

    // A block of any icon near him, more often one the simulation knows.
    void AddBlock()
    {
        int gx = (int)Std.Lround(blupi.GetX()) + 50 + Rnd(5) - 2, gy = (int)Std.Lround(blupi.GetY()) + Rnd(4) - 1;
        int gz = (int)Std.Lround(blupi.GetZ()) + 50 + Rnd(5) - 2;
        if (gx < 1 || gy < 1 || gz < 1 || gx > 98 || gy > 98 || gz > 98) return;
        int type = 1 + Rnd(440);
        switch (Rnd(16))
        {
            case 0: type = BlockTypes.Teleport1; break;
            case 1: type = BlockTypes.Spring; break;
            case 2: type = BlockTypes.Bridge; break;
            case 3: type = BlockTypes.Switch; break;
            case 4: type = BlockTypes.Saw; break;
            case 5: type = 334 + Rnd(3); break;
            case 6: type = BlockTypes.Lava; break;
            case 7: type = BlockTypes.Crusher; break;
            case 8: type = 110 + Rnd(28); break;
            case 9: type = BlockTypes.Temp; break;
            default: break;
        }
        if (!IsSupportedBlock(type)) return;
        int width = Rnd(4);
        for (int k = 0; k <= width; ++k)
            if (gx + k < 99)
                world.GetWorldMutable().SetBlock((ushort)(gx + k), (ushort)gy, (ushort)gz,
                                                 Block.Make((ushort)type));
        if (type == BlockTypes.Teleport1)
            world.GetWorldMutable().SetBlock(5, 5, 5, Block.Make((ushort)type));
    }

    static bool IsSupportedBlock(int type) { return BlockDefinitionRegistry.IsSupported(type); }

    void Set(int x, int y, int z, int type)
    {
        world.GetWorldMutable().SetBlock((ushort)x, (ushort)y, (ushort)z,
                                         Block.Make((ushort)type));
    }

    void Add(int type, float x, float y, float z)
    {
        MobileObjSpec spec = new();
        spec.Type = (ObjectType)type;
        spec.PosStartX = spec.PosEndX = spec.CurrentX = x;
        spec.PosStartY = spec.PosEndY = spec.CurrentY = y;
        spec.PosStartZ = spec.PosEndZ = spec.CurrentZ = z;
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
        foreach (var obj in world.GetMobileObjectsMutable())
            if (obj.CurrentY > 89.0f) obj.Active = false;
        blupi.CheatClearForAction();
        if (blupi.IsGhost()) blupi.ToggleGhost(world.GetWorldMutable());
        blupi.SetPosition(-2.0f, 91.0f, -2.0f);
        blupi.SetYaw((float)Rnd(4) * 1.5707964f);
        float ahead = MathF.Sin(blupi.GetYaw()), side = -MathF.Cos(blupi.GetYaw());
        float x = -2.0f + ahead, z = -2.0f + side;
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
                if (Rnd(2) == 0) Set((int)Std.Lround(x + 4.0f * ahead) + 50, 91, (int)Std.Lround(z + 4.0f * side) + 50, 1);
                break;
            case 2: // teleporters
                Set((int)Std.Lround(x) + 50, 92, (int)Std.Lround(z) + 50, BlockTypes.Teleport1);
                Set(42, 92, 42, BlockTypes.Teleport1);
                break;
            case 3: Add(26, -2.0f, 91.0f, -2.0f); break;
            case 4: Add(30, -2.0f, 91.0f, -2.0f); break;
            case 5: Add(31, x, 91.0f, z); break;
            case 6: Add(55, -2.0f, 91.0f, -2.0f); Add(12, x + ahead, 91.0f, z + side); Add(12, x + ahead, 91.0f, z + side + 1.0f); break;
            case 7: // a bar to hang from, along either axis
            case 8:
                for (int k = 42; k <= 54; ++k) Set(stage == 7 ? k : 48, 93, stage == 7 ? 48 : k, 138);
                if (Rnd(2) == 0)
                    for (int k = 44; k <= 52; ++k) Set(k, 91, 50, 1);
                blupi.SetPosition(-2.0f, 92.6f, -2.0f);
                break;
            case 9: Add(54, x, 91.0f, z); break;
            case 10: Add(200, x, 91.0f, z); Add(4, x + ahead, 91.0f, z + side); Add(4, x, 91.0f, z); break;
            case 11: Set((int)Std.Lround(x) + 50, 91, (int)Std.Lround(z) + 50, BlockTypes.WorldSelect2); break;
            case 12: // over an edge, past it a lower floor
                for (int k = 40; k <= 56; ++k)
                    for (int l = 40; l <= 56; ++l)
                        if (Math.Abs(k - 48) > 1 || Math.Abs(l - 48) > 1) Set(k, 90, l, 0);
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
                blupi.CheatVehicle(Rnd(2) == 0 ? Mode.Jeep : Mode.Overcraft, world.GetWorldMutable());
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
                case 0: blupi.CheatVehicle(Mode.Helicopter, world.GetWorldMutable()); break;
                case 1: blupi.CheatVehicle(Mode.Jeep, world.GetWorldMutable()); break;
                case 2: blupi.CheatVehicle(Mode.Tank, world.GetWorldMutable()); interaction.CheatSetBullets(10); break;
                case 3: blupi.CheatVehicle(Mode.Skateboard, world.GetWorldMutable()); break;
                case 4: blupi.CheatVehicle(Mode.Overcraft, world.GetWorldMutable()); break;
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
                case 22: InteractionSystem.AdvanceEditorPlatforms(world, 0.1f); break;
                case 21: freeze = !freeze; break;
                default: interaction.SetLives(5); interaction.SetPersoTeam(Rnd(4)); break;
            }
        }
    }

    public void Tick()
    {
        if (Keys != null) Keys();
        else Script();
        world.Update(kDt, freeze);
        sound.SetListener(blupi.GetX(), blupi.GetY(), blupi.GetZ());

        float turnInput = (float)turn, moveInput = (float)move;
        bool interacts = blupi.CanInteractWithWorld();
        float sinYaw = MathF.Sin(blupi.GetYaw()), cosYaw = -MathF.Cos(blupi.GetYaw());
        bool pulling = interacts && crouch &&
                             (holdingCrate || InteractionSystem.CrateInFront(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(),
                                                                              sinYaw, cosYaw) != null);
        bool downHeld = moveInput < 0.0f;
        bool canTurn = !blupi.IsTeleporting() && !blupi.IsBye() && !blupi.IsDeathLocked() && !blupi.IsPickupFrozen() &&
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
            turnRemaining = Std.Max(0.0f, turnRemaining - kDt);
            blupi.SetYaw(turnStartYaw + 3.14159265358979f * (1.0f - turnRemaining / turnDuration));
            turnInput = 0.0f;
            moveInput = 0.0f;
        }
        else if (downHeld && !pulling && Rnd(2) == 0) moveInput = -moveInput;
        float crateMove = moveInput;
        bool lastPushing = interaction.LastCratePush().Pushing, lastPulling = interaction.LastCratePush().Pulling;
        bool wasOnGround = blupi.IsOnGround(), wasEcrased = blupi.IsEcrased(), wasTeleporting = blupi.IsTeleporting();
        bool wasBallooned = blupi.IsBallooned();
        float xBefore = blupi.GetX();
        bool tempPassable = WorldRuntime.IsTempPassableAtPhase(world.GetAnimPhase());
        if (interacts && blupi.IsInVehicle() && !blupi.IsOneShotAnimPlaying() && !blupi.IsTeleporting() &&
            !blupi.IsDeathLocked() && BlockTypes.IsWater(blupi.GetBlockTypeAt(world.GetWorld())))
            Wreck();
        bool canEnter = interacts && !blupi.IsInVehicle() && !blupi.IsBallooned() && !blupi.IsEcrased();
        bool atWater = canEnter && BlockTypes.IsWater(blupi.GetBlockTypeAt(world.GetWorld()));
        bool waterAbove = BlockTypes.IsWater(blupi.GetBlockTypeAbove(world.GetWorld()));
        bool wasSurf = blupi.IsSurf(), wasNage = blupi.IsNage();

        SetCrates();
        bool canHold = interacts && crouch && blupi.IsOnGround() && !blupi.IsInVehicle() && !blupi.IsBallooned() &&
                             !blupi.IsEcrased();
        var crate = canHold ? InteractionSystem.CrateInFront(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(),
                                                                      MathF.Sin(blupi.GetYaw()), -MathF.Cos(blupi.GetYaw()))
                                    : null;
        float gap = crate != null ? Std.Hypot(crate.CurrentX - blupi.GetX(), crate.CurrentZ - blupi.GetZ()) : 0.0f;
        holdingCrate = crate != null && (holdingCrate || gap < 1.1f);
        blupi.SetCrateDriven((lastPushing && !jump) || holdingCrate);
        if (holdingCrate && !lastPulling) moveInput = 0.0f;
        blupi.SetSolidBoxes(world.SolidBigDecorBoxes());
        blupi.SetTurning(turnRemaining > 0.0f && !blupi.IsInVehicle());
        blupi.SetRidingLift(interaction.IsRidingLift());
        blupi.SetLiftUnder(interaction.RideLiftX(), interaction.RideLiftZ(), interaction.RideLiftIsConveyor());
        Span<Float2> tops = stackalloc Float2[BlupiController.kMaxLiftTops];
        int count = blupi.IsInVehicle()
                              ? InteractionSystem.LiftTopsNear(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), tops)
                              : 0;
        blupi.SetLiftTops(tops, count);
        blupi.SetLiftBelow(blupi.GetVehicleMode() == Mode.Overcraft &&
                           InteractionSystem.LiftWithinOverHeight(world, blupi.GetX(), blupi.GetY(), blupi.GetZ()));
        sound.SetBlupiHidden(blupi.IsHidden());
        float startFeet = blupi.GetY();
        blupi.SetTerrainAnimationPhase(world.GetAnimPhase());
        blupi.Step(world.GetWorld(), turnInput, moveInput, jump, crouch, look, kDt, tempPassable, atWater && !waterAbove,
                   atWater && waterAbove, wasPushingCrate, holdingCrate);
        if (interacts) TickSkate();
        if (interacts && blupi.HelicopterHitsCeiling(world.GetWorld(), tempPassable) && !blupi.IsDeathLocked() &&
            !blupi.IsTeleporting() && !blupi.IsOneShotAnimPlaying() && !blupi.IsShielded() && !blupi.IsHidden() &&
            !blupi.GetCheatSuperBlupi())
            Wreck();
        if (jump && !jumpWasDown && wasOnGround) sound.PlayJump();
        var ground = blupi.GetGroundBlockType(world.GetWorld());
        if (!wasOnGround && blupi.IsOnGround() && ground != BlockTypes.Spring) sound.PlayLand(ground);
        bool inHelicopter = blupi.GetVehicleMode() == Mode.Helicopter;
        if (wasInHelicopter && !inHelicopter && !helicopterDeposited)
            interaction.ByeByeHelicopter(blupi.GetX(), blupi.GetY(), blupi.GetZ());
        wasInHelicopter = inHelicopter;
        helicopterDeposited = false;
        foreach (var e in blupi.EventsThisFrame())
        {
            I("event", (int)e.Kind);
            if (e.Kind == BlupiController.EventKind.CeilingTapped)
                sound.Play(Sound.CeilingChannelFor(blupi.GetCeilingIcon()));
        }
        jumpWasDown = jump;
        if (wasEcrased && !blupi.IsEcrased())
            interaction.SpawnInvertBurst(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), true);
        if (wasTeleporting && !blupi.IsTeleporting())
        {
            if (world.FindTeleportDestination(blupi.GetTeleportIcon(), blupi.GetX(), blupi.GetY(), blupi.GetZ(), out float dx, out float dy, out float dz))
            {
                blupi.SetPosition(dx, dy, dz);
                interaction.StartContactGrace(dx, dy, dz);
                arrivalGuard = true;
                arrivalX = (int)Std.Lround(dx);
                arrivalZ = (int)Std.Lround(dz);
                interaction.SpawnTeleportArrival(world, dx, dy, dz);
            }
        }
        bool edge = action && !actionWasDown;
        bool used = false;
        if (interacts) Actions(edge, ref used, startFeet, tempPassable, wasNage, wasSurf);
        actionWasDown = action;

        int faceX = (int)Std.Lround(MathF.Sin(blupi.GetYaw())), faceZ = (int)Std.Lround(-MathF.Cos(blupi.GetYaw()));
        var power = blupi.GetSecretPower();
        bool busy = blupi.IsInVehicle() || blupi.IsBallooned() || blupi.IsEcrased();
        bool nowHelicopter = blupi.GetVehicleMode() == Mode.Helicopter;
        bool canFire = blupi.GetVehicleMode() == Mode.Tank ||
                             (nowHelicopter && !blupi.IsOnGround() && !interaction.IsRidingLift());
        float ix = blupi.GetX(), iy = blupi.GetY(), iz = blupi.GetZ();
        if ((graceWasInVehicle && !blupi.IsInVehicle()) || (wasTeleporting && !blupi.IsTeleporting()))
            interaction.StartContactGrace(ix, iy, iz);
        graceWasInVehicle = blupi.IsInVehicle();
        bool canPush = !blupi.IsInVehicle() && !blupi.IsEcrased();

        InteractionSystem.CratePushInput push = new();
        push.BlupiX = ix;
        push.BlupiY = iy;
        push.BlupiZ = iz;
        push.FacingX = MathF.Sin(blupi.GetYaw());
        push.FacingZ = -MathF.Cos(blupi.GetYaw());
        push.OnGround = blupi.IsOnGround();
        push.CanPush = canPush && !blupi.IsBallooned() && !blupi.IsNage() && !blupi.IsSurf() && !blupi.IsDeathLocked() &&
                       !blupi.IsGhost();
        push.WalkingForward = crateMove > 0.0f;
        push.Holding = holdingCrate;
        push.PullingBack = holdingCrate && crateMove < 0.0f;
        push.Power = power == SecretPower.Power;
        push.BlupiClearAt = (x, y, z) => BlupiController.IsClearAt(world.GetWorld(), x, y, z, tempPassable);
        var crateOut = interaction.UpdateCratePush(kDt, world, push);
        if (interacts && crateOut.HoldBlupi && !blupi.IsDeathLocked())
        {
            blupi.FollowCrate(world.GetWorld(), crateOut.BlupiX, crateOut.BlupiZ, 4.0f * kDt, tempPassable);
            if (turnInput == 0.0f)
            {
                float delta = MathF.IEEERemainder(MathF.Atan2(crateOut.FaceX, -crateOut.FaceZ) - blupi.GetYaw(), 2.0f * 3.14159265358979f);
                float most = BlupiController.kTurnSpeed * kDt;
                delta = Std.Clamp(delta, -most, most);
                blupi.SetYaw(blupi.GetYaw() + delta);
            }
        }
        interaction.Update(kDt, world, ix, iy, iz, 0.0f, sound, blupi.GetAnimState() == Anim.Down, blupi.IsBallooned(), faceX,
                           faceZ, blupi.IsInvincible(),
                           power != SecretPower.Shield && power != SecretPower.Hide && power != SecretPower.Power,
                           power != SecretPower.Shield && !busy, power == SecretPower.None && !busy,
                           power != SecretPower.Shield && power != SecretPower.Cloud && !busy, fire, canFire,
                           power == SecretPower.Cloud, power != SecretPower.Hide, edge, canPush, 0.0f, holdingCrate,
                           blupi.GetVehicleMode() == Mode.Jeep || blupi.GetVehicleMode() == Mode.Tank ||
                               blupi.GetVehicleMode() == Mode.Skateboard,
                           nowHelicopter, blupi.IsHidden(), Focused(),
                           winCheer || blupi.IsBye() || blupi.IsDeathLocked() || blupi.IsDeathHidden(), interacts,
                           blupi.GetYaw(), freeze);
        if (interacts && edge && !used && !interaction.ActionPressSpent() && blupi.GetAnimState() == Anim.Stop)
            blupi.TriggerReaction(Anim.Non, BlupiController.kNonDuration);
        ResolveVoyage();
        ResolveDeath();
        ResolvePickup();
        if (interacts)
        {
            interaction.TickPollutionPuff(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(),
                                          blupi.GetVehicleMode() == Mode.Helicopter, blupi.GetVehicleMode() == Mode.Overcraft,
                                          blupi.GetVehicleMode() == Mode.Jeep, blupi.GetVehicleMode() == Mode.Tank,
                                          blupi.GetX() != xBefore, blupi.GetVelocityY() > 0.0f, faceX);
            interaction.TickMagicTrail(world, blupi.GetX(), blupi.GetY(), blupi.GetZ(), power == SecretPower.Shield,
                                       power == SecretPower.Power);
        }
        foreach (var e in interaction.EventsThisFrame())
        {
            I("interaction", (int)e.Kind);
            F("pickupX", e.PickupX); F("pickupY", e.PickupY); F("pickupZ", e.PickupZ);
            I("voyageKind", (int)e.VoyageKind); I("voyageIcon", e.VoyageIconId);
            F("voyageX", e.VoyageWorldX); F("voyageY", e.VoyageWorldY); F("voyageZ", e.VoyageWorldZ);
            F("fixedX", e.VoyageFixedX); F("fixedY", e.VoyageFixedY);
            I("deathKind", (int)e.DeathLockKind); I("deathRespawn", e.DeathLockShouldRespawn ? 1 : 0);
        }
        Events(wasBallooned);
        State();
        ++tick;
    }

    void Flag(string name, bool v) { I(name, v ? 1 : 0); }

    void State()
    {
        var w = world.GetWorld();
        F("x", blupi.GetX()); F("y", blupi.GetY()); F("z", blupi.GetZ()); F("yaw", blupi.GetYaw());
        foreach (var v in blupi.GetMovementSignature()) F("movement", v);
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
        var treasure = InteractionSystem.NearestTreasureDistance(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        F("treasure", treasure ?? -1.0f);
        var objective = InteractionSystem.NearestObjectiveDistance(world, blupi.GetX(), blupi.GetY(), blupi.GetZ());
        F("objective", objective ?? -1.0f);
        if (tick % 40 == 0)
        {
            var below = blupi.FindStandingGroundBelow(w, blupi.GetX(), blupi.GetY(), blupi.GetZ(), false);
            F("below", below ?? -1.0f);
            Flag("stand", BlupiController.CanStandAt(w, blupi.GetX(), blupi.GetY(), blupi.GetZ()));
        }
        if (tick % 20 == 0)
            if (InteractionSystem.NearestObjective(world, blupi.GetX(), blupi.GetY(), blupi.GetZ()) is { } goal)
            {
                F("goal", goal.Distance); F("goalX", goal.Dx); F("goalY", goal.Dy); F("goalZ", goal.Dz);
            }
        foreach (var p in interaction.ByeByePieces())
        {
            I("pieceType", (int)p.Look.Type); I("pieceFan", p.FanIcon); F("pieceX", p.X); F("pieceY", p.Y); F("pieceZ", p.Z);
            F("pieceTurn", p.RotationDegrees); F("piecePhase", p.Phase); F("pieceSpeed", p.SpeedX);
        }
        int index = 0;
        foreach (var o in world.GetMobileObjects())
        {
            I("object", index++);
            I("type", (int)o.Type); Flag("active", o.Active);
            if (!o.Active) continue;
            F("objectX", o.CurrentX); F("objectY", o.CurrentY); F("objectZ", o.CurrentZ); F("phase", o.Phase);
            F("startX", o.PosStartX); F("startY", o.PosStartY); F("startZ", o.PosStartZ);
            F("endX", o.PosEndX); F("endY", o.PosEndY); F("endZ", o.PosEndZ);
            I("step", o.PatrolStep); F("time", o.PatrolTime); I("visual", o.VisualIcon);
            var look = ResolveObjectVisual(o.Type, (int)o.Phase, o.VisualIcon);
            I("lookIcon", look.Icon); I("lookSheet", (int)look.TextureSource); Flag("lookVisible", look.Visible);
        }
        I("animPhase", world.GetAnimPhase()); I("revision", (int)w.BlockRevision);
        var history = sound.History;
        for (int k = 0; k < history.Size; ++k)
        {
            var r = history.At(k);
            I("sound", r.Channel); I("outcome", (int)r.Outcome); F("soundDistance", r.Distance);
        }
    }

    public void WorldState()
    {
        var w = world.GetWorld();
        int n = w.BlocksPerAxis;
        for (int x = 0; x < n; ++x)
            for (int y = 0; y < n; ++y)
                for (int z = 0; z < n; ++z)
                    hash.Add(w.GetBlock(x, y, z).Type);
    }
}
