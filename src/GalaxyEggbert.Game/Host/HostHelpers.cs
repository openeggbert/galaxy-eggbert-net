using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Def;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using AnimState = GalaxyEggbert.Game.BlupiController.AnimState;
using VehicleMode = GalaxyEggbert.Game.BlupiController.VehicleMode;

namespace GalaxyEggbert.Game;

/// <summary>Small helpers of the host.</summary>
public static class HostHelpers
{
    /// <summary>The scale of Blupi's and the vehicles' models in blocks.</summary>
    public const float kRealModelScale = 0.94714f;
    /// <summary>The ticks after which the golden pictures are taken.</summary>
    /// <summary>A sprite that shines at High: its light beyond white.</summary>
    public const float kShiningSpriteGlow = 2.0f;

    public static string BlupiAnimStateToPlaceholderClipName(BlupiController.AnimState state)
    {
        string name = state.ToString();
        return name.StartsWith("March", StringComparison.Ordinal) || state == BlupiController.AnimState.Push ? "Walk"
            : state is BlupiController.AnimState.Jump or BlupiController.AnimState.Air ? "Run" : "Survey";
    }

    public static readonly int[] kGoldenCaptureTicks = [60, 120, 180];
    public const float kWaitDurationSeconds = 5.0f;
    /// <summary>A screen leaves for this long before the next one comes; into the Setup only a quarter of a second.</summary>
    public const float kFadeCommitDurationSeconds = 1.0f, kSetupFadeCommitDurationSeconds = 0.25f;

    private static string? build_;

    /// <summary>Which build of the game wrote a resume file: one of another build is not replayed.</summary>
    public static string ResumeBuild()
    {
        if (build_ != null) return build_;
        string assembly = typeof(HostHelpers).Assembly.Location;
        ulong? hash = assembly.Length != 0 ? ResumeLog.HashFile(assembly) : null;
        ulong? core = typeof(BlupiController).Assembly.Location is { Length: > 0 } path ? ResumeLog.HashFile(path) : null;
        return build_ = $"net fnv1a64={hash ?? 0} {core ?? 0}";
    }

    public static string MissionWorldPath(int mission) => $"worlds3d/world{mission:000}.vwr";

    /// <summary>A world file's bytes as a byte string, null when it can not be read.</summary>
    public static string? ReadWorldBytes(string path)
    {
        try
        {
            return ByteText.Read(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static GamepadFrame ReadGamepadFrame()
    {
        GamePadState pad = default;
        for (var player = PlayerIndex.One; player <= PlayerIndex.Four; ++player)
        {
            pad = GamePad.GetState(player);
            if (pad.IsConnected) break;
        }
        if (!pad.IsConnected) return default;
        static bool Down(ButtonState state) => state == ButtonState.Pressed;
        var (left, right, dpad, buttons) = (pad.ThumbSticks.Left, pad.ThumbSticks.Right, pad.DPad, pad.Buttons);
        return new GamepadFrame
        {
            Connected = true, LeftX = left.X, LeftY = left.Y, RightX = right.X, RightY = right.Y,
            LeftTrigger = pad.Triggers.Left, RightTrigger = pad.Triggers.Right,
            DpadUp = Down(dpad.Up), DpadDown = Down(dpad.Down), DpadLeft = Down(dpad.Left), DpadRight = Down(dpad.Right),
            A = Down(buttons.A), B = Down(buttons.B), X = Down(buttons.X), Y = Down(buttons.Y),
            LeftShoulder = Down(buttons.LeftShoulder), RightShoulder = Down(buttons.RightShoulder),
            Start = Down(buttons.Start), Back = Down(buttons.Back),
        };
    }

    private static readonly (GamepadKey Bit, Keys Key)[] kGamepadKeyMap =
    [
        (GamepadKey.Up, Keys.Up), (GamepadKey.Down, Keys.Down), (GamepadKey.Left, Keys.Left), (GamepadKey.Right, Keys.Right),
        (GamepadKey.Jump, Keys.LeftControl), (GamepadKey.Action, Keys.Space), (GamepadKey.BackUp, Keys.RightControl),
        (GamepadKey.Crouch, Keys.LeftShift), (GamepadKey.LookUp, Keys.RightShift), (GamepadKey.Pause, Keys.Escape),
        (GamepadKey.Confirm, Keys.Enter), (GamepadKey.Fire, Keys.F), (GamepadKey.CheatKeyboard, CheatKeyboard.kHoldKey),
    ];

    /// <summary>The keyboard with the gamepad's buttons as the keys they stand for.</summary>
    public static KeyboardState ReadKeyboardState(bool suppressLiveInput, bool mergeGamepad = true, bool ctrlFires = false)
    {
        if (suppressLiveInput) return default;
        var keyboard = PlayDirections.VehicleFireKeyboard(Keyboard.GetState(), ctrlFires);
        if (!mergeGamepad) return keyboard;
        var pad = GamepadInput.Keys(ReadGamepadFrame());
        if (pad == GamepadKey.None) return keyboard;
        HashSet<Keys> keys = [.. keyboard.GetPressedKeys()];
        foreach (var (bit, key) in kGamepadKeyMap)
            if ((pad & bit) != 0) keys.Add(key);
        return new KeyboardState([.. keys]);
    }

    public static MouseState ReadMouseState(bool suppressLiveInput) => suppressLiveInput ? default : Mouse.GetState();

    public static float GameSpeedFactor(GameSpeed speed) => speed switch
    {
        GameSpeed.UltraSlow => 0.125f,
        GameSpeed.SuperSlow => 0.25f,
        GameSpeed.Slow => 0.5f,
        GameSpeed.OneAndHalf => 1.5f,
        _ => (int)speed,
    };

    /// <summary>The parked vehicles that are models: their model and the clip whose first frame is the standing pose.</summary>
    public static readonly (ObjectType Type, string Model, string Clip)[] kParkedVehicles =
    [
        (ObjectType.ObjectType13, "helico", "StopHelico"), (ObjectType.ObjectType19, "jeep", "StopJeep"),
        (ObjectType.ObjectType24, "skate", "StopSkate"), (ObjectType.ObjectType28, "tank", "StopTank"),
        (ObjectType.ObjectType46, "over", "StopOver"),
    ];

    /// <summary>How long he takes to turn round: the original's Turn action of what he does, 20 pictures a second.</summary>
    public static float TurnAroundSeconds(AnimState state)
    {
        const float kTick = 1.0f / 20.0f;
        return state switch
        {
            AnimState.StopJeep or AnimState.MarchJeep or AnimState.StopOver or AnimState.MarchOver => 7.0f * kTick,
            AnimState.StopHelico or AnimState.MarchHelico or AnimState.HelicoGlu or AnimState.StopNage or AnimState.MarchNage
                or AnimState.StopSurf or AnimState.MarchSurf => 10.0f * kTick,
            AnimState.StopTank or AnimState.MarchTank or AnimState.FireTank => 12.0f * kTick,
            AnimState.StopSkate or AnimState.MarchSkate or AnimState.JumpSkate or AnimState.AirSkate or AnimState.SlowdownSkate => 14.0f * kTick,
            _ => 6.0f * kTick,
        };
    }

    /// <summary>The clip for a state the model has none for: the Stop of the vehicle he rides, so that it is still drawn.</summary>
    public static string MissingClipFallback(BlupiController blupi) => blupi.GetVehicleMode() switch
    {
        VehicleMode.Helicopter => "StopHelico",
        VehicleMode.Jeep => "StopJeep",
        VehicleMode.Tank => "StopTank",
        VehicleMode.Skateboard => "StopSkate",
        VehicleMode.Overcraft => "StopOver",
        _ => "Stop",
    };

    /// <summary>The model's clip of what he does: the state's name, a death and a pickup with their kind.</summary>
    public static string BlupiClipName(BlupiController blupi) => blupi.GetAnimState() switch
    {
        AnimState.DeathLocked => "DeathLocked." + blupi.GetDeathCause(),
        AnimState.PickupBusy => "PickupBusy." + blupi.GetPickupFreezeKind(),
        var state => state.ToString(),
    };

    private static readonly (ObjectType Type, VehicleMode Mode)[] kVehicleModeTable =
    [
        (ObjectType.ObjectType13, VehicleMode.Helicopter), (ObjectType.ObjectType19, VehicleMode.Jeep),
        (ObjectType.ObjectType28, VehicleMode.Tank), (ObjectType.ObjectType24, VehicleMode.Skateboard),
        (ObjectType.ObjectType46, VehicleMode.Overcraft),
    ];

    public static ObjectType VehicleModeToObjectType(VehicleMode mode)
    {
        foreach (var entry in kVehicleModeTable)
            if (entry.Mode == mode) return entry.Type;
        return ObjectType.ObjectType46;
    }

    public static bool ObjectTypeToVehicleMode(ObjectType type, out VehicleMode mode)
    {
        mode = Array.Find(kVehicleModeTable, entry => entry.Type == type).Mode;
        return mode != VehicleMode.None;
    }

    /// <summary>The picture of a patrolling enemy with pictures of its own for each direction and turn, null for the others.</summary>
    public static int? PatrolIcon(ObjectType type, bool left, int step, int ticks) => type switch
    {
        ObjectType.ObjectType4 => GetBulldozerIcon(left, step, ticks),
        ObjectType.ObjectType17 => GetFishIcon(left, step, ticks),
        ObjectType.ObjectType20 => GetBirdIcon(left, step, ticks),
        ObjectType.ObjectType32 => GetBlupihIcon(left, step, ticks),
        ObjectType.ObjectType33 => GetBlupitIcon(left, step, ticks),
        ObjectType.ObjectType44 => GetWaspIcon(left, step, ticks),
        ObjectType.ObjectType54 => GetCreatureIcon(step, ticks),
        _ => null,
    };

    /// <summary>The terrain's light on an effect that draws it, its grass or the cubes in it.</summary>
    public static void ApplyTerrainLighting(BasicEffect effect)
    {
        var light = kTerrainLight;
        effect.LightingEnabled = true;
        effect.AmbientLightColor = new Vector3(light.Ambient);
        effect.SpecularColor = Vector3.Zero;
        var key = effect.DirectionalLight0;
        key.Enabled = true;
        key.DiffuseColor = new Vector3(light.Diffuse);
        key.Direction = Xna.Normalize(new Vector3(light.DirectionX, light.DirectionY, light.DirectionZ));
        key.SpecularColor = Vector3.Zero;
        effect.DirectionalLight1.Enabled = false;
        effect.DirectionalLight2.Enabled = false;
    }

    /// <summary>Whether a point is in a block that stops the camera; water and what nothing collides with leave the view open.</summary>
    public static bool BlocksCamera(World world, Vector3 point)
    {
        int n = world.BlocksPerAxis;
        int x = Std.Lround(point.X) + WorldRuntime.kWorldCenterX, y = Std.Lround(point.Y), z = Std.Lround(point.Z) + WorldRuntime.kWorldCenterZ;
        if (x < 0 || y < 0 || z < 0 || x >= n || y >= n || z >= n) return false;
        ushort type = world.GetBlock((ushort)x, (ushort)y, (ushort)z).Type;
        var block = BlockDefinitionRegistry.GetBlockDefinition(type);
        return type != 0 && !block.Water && block.CollisionMask != 0;
    }

    /// <summary>How far one sees along a direction before a wall, kept a little before it (the near plane must not reach through).</summary>
    public static float RaymarchWallDistance(World world, Vector3 origin, Vector3 direction, float maxDistance)
    {
        const float kStep = 0.1f, kFaceMargin = 0.15f;
        for (float traveled = 0.0f; traveled < maxDistance;)
        {
            traveled = Std.Min(traveled + kStep, maxDistance);
            if (BlocksCamera(world, origin + direction * traveled)) return Std.Max(0.0f, traveled - kStep - kFaceMargin);
        }
        return maxDistance;
    }

    /// <summary>The positions of a converted model's vertices (52-byte vertices, the position first).</summary>
    private static IEnumerable<Vector3> ModelFilePoints(string directory)
    {
        if (!Directory.Exists(directory)) yield break;
        foreach (string path in Directory.EnumerateFiles(directory, "*.verts.bin"))
        {
            byte[] bytes = File.ReadAllBytes(path);
            for (int at = 0; at + 12 <= bytes.Length; at += 52)
                yield return new Vector3(BitConverter.ToSingle(bytes, at), BitConverter.ToSingle(bytes, at + 4), BitConverter.ToSingle(bytes, at + 8));
        }
    }

    /// <summary>A model's farthest vertex from its origin.</summary>
    public static float ModelFileReach(string directory)
    {
        float reach = 0.0f;
        foreach (var p in ModelFilePoints(directory)) reach = Std.Max(reach, MathF.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z));
        return reach > 0.0f ? reach : 4.0f;
    }

    /// <summary>The shape of a big decoration's model, one box per half block of height over the vertices in it; a slice
    /// without vertices (along a trunk) takes the narrower of its neighbours'. In blocks from the anchor cell's centre and floor.</summary>
    public static List<SolidBox> ModelFileShape(string directory, ObjectModelPose pose, float halfBlocks)
    {
        const float kSlice = 0.5f, kDegrees = 3.14159265358979f / 180.0f;
        float c = MathF.Cos(pose.YawDegrees * kDegrees), s = MathF.Sin(pose.YawDegrees * kDegrees);
        List<Vector3> points = [];
        foreach (var p in ModelFilePoints(directory))
        {
            float x = p.X * c + p.Z * s, y = p.Y, z = -p.X * s + p.Z * c;
            if (pose.Mirror == 1) x = -x - ObjectModelTable.kFlipShift;
            else if (pose.Mirror == 2) y = -y + ObjectModelTable.kFlipShift;
            x += pose.OffsetX / 64.0f;
            y += -(float)pose.OffsetY / 64.0f + halfBlocks;
            points.Add(new Vector3(x, y, z));
        }
        List<SolidBox> shape = [];
        if (points.Count == 0) return shape;
        float top = 0.0f;
        foreach (var p in points) top = Std.Max(top, p.Y);
        int slices = Math.Max(1, (int)MathF.Ceiling(top / kSlice));
        var slice = new SolidBox?[slices];
        foreach (var p in points)
        {
            int k = Math.Clamp((int)MathF.Floor(p.Y / kSlice), 0, slices - 1);
            var box = slice[k] ?? new SolidBox(p.X, p.X, 0.0f, 0.0f, p.Z, p.Z);
            slice[k] = box with
            {
                MinX = Std.Min(box.MinX, p.X), MaxX = Std.Max(box.MaxX, p.X), MinZ = Std.Min(box.MinZ, p.Z), MaxZ = Std.Max(box.MaxZ, p.Z),
            };
        }
        static float Area(SolidBox b) => (b.MaxX - b.MinX) * (b.MaxZ - b.MinZ);
        var filled = (SolidBox?[])slice.Clone();
        for (int k = 0; k < slices; ++k)
            for (int d = 1; d < slices && slice[k] == null; ++d)
            {
                var below = k - d >= 0 ? filled[k - d] : null;
                var above = k + d < slices ? filled[k + d] : null;
                slice[k] = below is { } b && above is { } a ? Area(b) <= Area(a) ? b : a : below ?? above;
            }
        for (int k = 0; k < slices; ++k)
        {
            if (slice[k] is not { } box || box.MaxX - box.MinX < 0.05f || box.MaxZ - box.MinZ < 0.05f) continue; // a flat leaf
            shape.Add(box with { MinY = kSlice * k, MaxY = kSlice * (k + 1) });
        }
        return shape;
    }

    /// <summary>Puts an object in the first free slot of the world's objects, or at the end.</summary>
    public static void PlaceMobileObject(WorldRuntime worldRuntime, MobileObjSpec spec)
    {
        var objects = worldRuntime.GetMobileObjectsMutable();
        int free = objects.FindIndex(slot => !slot.Active);
        if (free >= 0) objects[free] = spec;
        else objects.Add(spec);
    }
}
