using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Def;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Game;
using GalaxyEggbert.Tests;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Anim = GalaxyEggbert.Game.BlupiController.AnimState;

namespace GalaxyEggbert.Preview;

public static class Program
{
    /// <summary>preview [world number] [--shot file.png frames]: run in the folder of galaxy-eggbert.</summary>
    public static int Main(string[] args)
    {
        int mission = 1, frames = 0;
        string shot = "", screens = "";
        for (int i = 0; i < args.Length; ++i)
        {
            if (args[i] == "--shot" && i + 2 < args.Length)
            {
                shot = args[++i];
                frames = int.Parse(args[++i]);
            }
            else if (args[i] == "--screens" && i + 1 < args.Length) screens = args[++i];
            else mission = int.Parse(args[i]);
        }
        using var game = new PreviewGame(mission, shot, frames) { Screens = screens };
        game.Run();
        return 0;
    }
}

internal sealed class PreviewGame : Microsoft.Xna.Framework.Game
{
    private const float kRealModelScale = 0.94714f;
    private const float kHalfPi = 1.57079632f;
    private static readonly (ObjectType Type, string Model, string Clip)[] kParkedVehicles =
    [
        (ObjectType.ObjectType13, "helico", "StopHelico"), (ObjectType.ObjectType19, "jeep", "StopJeep"),
        (ObjectType.ObjectType24, "skate", "StopSkate"), (ObjectType.ObjectType28, "tank", "StopTank"),
        (ObjectType.ObjectType46, "over", "StopOver"),
    ];

    private readonly GraphicsDeviceManager graphics_;
    private int mission_;
    private readonly string shot_;
    private readonly int shotFrame_;
    private int frame_;
    private SimulationHost sim_ = new();
    private TerrainSheet sheet_ = null!;
    private readonly TileAtlas tileAtlas_ = new();
    private readonly WorldRenderAssets assets_ = new();
    private readonly WorldRenderer renderer_ = new();
    private readonly SceneFrame scene_ = new();
    private readonly ObjectModelTable models_ = new();
    private readonly List<SkinnedModel> objectModels_ = [];
    private readonly Dictionary<string, Texture2D> textures_ = [];
    private readonly Dictionary<string, SkinnedModel> vehicles_ = [];
    private SkinnedModel blupi_ = null!;
    /// <summary>A folder for pictures of every screen of the overlays.</summary>
    public string Screens = "";
    private Hud hud_ = null!;
    private readonly InputPad pad_ = new();
    private uint revision_;
    private readonly ChaseCameraYaw chase_ = new();
    private readonly Camera camera_ = new();
    private Vector3 eye_, target_;
    private bool cameraSet_;
    private string clip_ = "";
    private double clipSeconds_;
    private KeyboardState keysWas_;
    private double fpsSeconds_;
    private int fpsFrames_;

    public PreviewGame(int mission, string shot, int frames)
    {
        mission_ = mission;
        shot_ = shot;
        shotFrame_ = frames;
        graphics_ = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280, PreferredBackBufferHeight = 768, PreferMultiSampling = true,
            SynchronizeWithVerticalRetrace = true, GraphicsProfile = GraphicsProfile.HiDef,
        };
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        TargetElapsedTime = TimeSpan.FromSeconds(1.0 / 60.0);
    }

    private Texture2D Texture(string path)
    {
        path = Path.GetFullPath(path);
        if (!textures_.TryGetValue(path, out var texture)) textures_[path] = texture = TerrainSheet.LoadTexture(GraphicsDevice, path);
        return texture;
    }

    private SkinnedModel Model(string folder) => SkinnedModel.Load(GraphicsDevice, folder + "/avatar.skinnedmodel.json", Texture);

    private BasicEffect Effect(Texture2D? texture, bool lit = false)
    {
        var effect = new BasicEffect(GraphicsDevice) { TextureEnabled = true, Texture = texture };
        if (!lit) return effect;
        var light = TerrainLighting.kTerrainLight;
        effect.LightingEnabled = true;
        effect.AmbientLightColor = new Vector3(light.Ambient);
        effect.SpecularColor = Vector3.Zero;
        effect.DirectionalLight0.Enabled = true;
        effect.DirectionalLight0.DiffuseColor = new Vector3(light.Diffuse);
        effect.DirectionalLight0.Direction = Xna.Normalize(new Vector3(light.DirectionX, light.DirectionY, light.DirectionZ));
        effect.DirectionalLight0.SpecularColor = Vector3.Zero;
        effect.DirectionalLight1.Enabled = false;
        effect.DirectionalLight2.Enabled = false;
        return effect;
    }

    protected override void LoadContent()
    {
        sheet_ = new TerrainSheet(GraphicsDevice, "Content/icons/object-m.png");
        assets_.Terrain = Effect(sheet_.Mipped, true);
        assets_.Grass = Effect(Texture("textures3d/grass_top.png"), true);
        assets_.Cubes = Effect(sheet_.Sheet, true);
        assets_.ObjectM = Effect(sheet_.Sheet);
        assets_.Element = Effect(Texture("Content/icons/element.png"));
        assets_.Explo = assets_.BigDecor = Effect(Texture("Content/icons/explo.png"));
        assets_.Blupi = Effect(Texture("Content/icons/blupi.png"));
        assets_.Blupi1 = Effect(Texture("Content/icons/blupi1.png"));
        assets_.Background = Effect(null);
        var skinned = assets_.Models = new SkinnedEffect(GraphicsDevice)
        {
            AmbientLightColor = new Vector3(0.45f), DiffuseColor = Vector3.One, EmissiveColor = Vector3.Zero,
            SpecularColor = Vector3.One, SpecularPower = 24.0f,
        };
        skinned.DirectionalLight0.Enabled = true;
        skinned.DirectionalLight0.DiffuseColor = new Vector3(0.55f);
        skinned.DirectionalLight0.SpecularColor = new Vector3(0.3f);
        skinned.DirectionalLight0.Direction = new Vector3(-0.4f, -0.6f, -0.7f);
        skinned.DirectionalLight1.Enabled = true;
        skinned.DirectionalLight1.DiffuseColor = new Vector3(0.35f);
        skinned.DirectionalLight1.SpecularColor = Vector3.Zero;
        skinned.DirectionalLight1.Direction = new Vector3(0.4f, -0.6f, 0.7f);
        skinned.DirectionalLight2.Enabled = false;

        hud_ = new Hud(GraphicsDevice);
        pad_.LoadContent(GraphicsDevice);
        blupi_ = Model("avatars3d/blupi");
        foreach (var (_, name, _) in kParkedVehicles) vehicles_[name] = Model("avatars3d/blupi/vehicles/" + name);
        foreach (var name in File.ReadLines("avatars3d/objects/index.txt"))
        {
            if (name.Length == 0 || name[0] == '#') continue;
            using var icons = new StreamReader($"avatars3d/objects/{name}/icons.txt");
            if (!models_.AddModel(objectModels_.Count, icons, out var error)) Console.Error.WriteLine($"{name}: bad line '{error}'");
            objectModels_.Add(Model("avatars3d/objects/" + name));
        }
        Console.WriteLine($"{objectModels_.Count} object models for {models_.Count} pictures; {GraphicsDevice.Adapter.Description}");
        Load();
    }

    private void Load()
    {
        string path = $"worlds3d/world{mission_:000}.vwr";
        sim_ = new SimulationHost { seed = 1 };
        if (!sim_.world.LoadFromVwrFile(path)) throw new InvalidOperationException("cannot load " + path);
        sim_.interaction.SeedRandom((uint)mission_);
        sim_.blupi.SetPosition(sim_.world.GetSpawnRenderX(), sim_.world.GetSpawnRenderY(), sim_.world.GetSpawnRenderZ());
        sim_.blupi.SettleOnGround(sim_.world.GetWorld(), WorldRuntime.IsTempPassableAtPhase(sim_.world.GetAnimPhase()));
        sim_.blupi.SetYaw(sim_.world.GetSpawnYaw());
        sim_.Keys = ReadKeys;
        chase_.Reset(sim_.blupi.GetYaw());
        cameraSet_ = false;
        string background = $"Content/backgrounds/decor{sim_.world.GetSkyRegion():000}.png";
        assets_.Background!.Texture = File.Exists(background) ? Texture(background) : null;
        BuildTerrain();
    }

    private void BuildTerrain()
    {
        var still = new List<ushort>();
        foreach (var list in (ushort[][])[BlockModels.kStillModelIcons, BlockModels.kSignModelIcons])
            foreach (ushort icon in list)
                if (models_.Find(ObjectTextureSource.ObjectM, icon) != null) still.Add(icon);
        var bases = new List<ushort>();
        if (models_.Find(ObjectTextureSource.ObjectM, BlockModels.kFanModelIcon) != null) bases.AddRange(BlockModels.kFanModelBases);
        foreach (ushort icon in BlockModels.kAnimatedModelBases)
            if (models_.Find(ObjectTextureSource.ObjectM, icon) != null) bases.Add(icon);
        assets_.TerrainRenderer?.Dispose();
        var world = sim_.world.GetWorld();
        var terrain = assets_.TerrainRenderer = new TerrainRenderer(GraphicsDevice, world, sheet_.Atlas, sheet_.Coverage, false, still, null);
        terrain.SetModelDrawnBases(bases);
        if (models_.Find(ObjectTextureSource.ObjectM, BlockTypes.Saw) != null) terrain.SetSawModelBases([.. BlockModels.kSawModelBases]);
        revision_ = world.BlockRevision;
        still_ = still;
    }

    private List<ushort> still_ = [];

    private void ReadKeys()
    {
        var keys = Keyboard.GetState();
        bool Down(Keys a, Keys b) => keys.IsKeyDown(a) || keys.IsKeyDown(b);
        sim_.turn = (Down(Keys.Right, Keys.D) ? 1 : 0) - (Down(Keys.Left, Keys.A) ? 1 : 0);
        sim_.move = (Down(Keys.Up, Keys.W) ? 1 : 0) - (Down(Keys.Down, Keys.S) ? 1 : 0);
        sim_.jump = keys.IsKeyDown(Keys.Space);
        sim_.crouch = keys.IsKeyDown(Keys.LeftShift);
        sim_.look = keys.IsKeyDown(Keys.Q);
        sim_.action = Down(Keys.Enter, Keys.E);
        sim_.fire = Down(Keys.F, Keys.LeftControl);
    }

    protected override void Update(GameTime gameTime)
    {
        var keys = Keyboard.GetState();
        bool Pressed(Keys key) => keys.IsKeyDown(key) && !keysWas_.IsKeyDown(key);
        if (keys.IsKeyDown(Keys.Escape)) Exit();
        if (Pressed(Keys.F11)) graphics_.ToggleFullScreen();
        if (Pressed(Keys.PageDown) || Pressed(Keys.PageUp) || Pressed(Keys.R))
        {
            int step = Pressed(Keys.PageDown) ? 1 : Pressed(Keys.PageUp) ? -1 : 0;
            int next = mission_ + step;
            while (step != 0 && next is > 0 and < 1000 && !File.Exists($"worlds3d/world{next:000}.vwr")) next += step;
            if (next is > 0 and < 1000) mission_ = next;
            Load();
        }
        keysWas_ = keys;
        sim_.Tick();
        // Keeps him playing: the preview has no "game over".
        if (sim_.interaction.Lives() < 3) sim_.interaction.SetLives(3);
        UpdateClip();
        UpdateCamera(1.0f / 60.0f);
        base.Update(gameTime);
    }

    private static string ClipOf(BlupiController blupi) => blupi.GetAnimState() switch
    {
        Anim.DeathLocked => "DeathLocked." + blupi.GetDeathCause(),
        Anim.PickupBusy => "PickupBusy." + blupi.GetPickupFreezeKind(),
        var state => state.ToString(),
    };

    private void UpdateClip()
    {
        string clip = ClipOf(sim_.blupi);
        if (!blupi_.Clips.ContainsKey(clip)) clip = "Stop";
        if (clip != clip_)
        {
            clip_ = clip;
            clipSeconds_ = 0.0;
        }
        else clipSeconds_ += 1.0 / 60.0;
    }

    private bool BlocksCamera(Vector3 point)
    {
        var world = sim_.world.GetWorld();
        int n = world.BlocksPerAxis, x = Std.Lround(point.X) + 50, y = Std.Lround(point.Y), z = Std.Lround(point.Z) + 50;
        if (x < 0 || y < 0 || z < 0 || x >= n || y >= n || z >= n) return false;
        var type = world.GetBlock((ushort)x, (ushort)y, (ushort)z).Type;
        var block = BlockDefinitionRegistry.GetBlockDefinition(type);
        return type != 0 && !block.Water && block.CollisionMask != 0;
    }

    private float WallDistance(Vector3 origin, Vector3 direction, float maxDistance)
    {
        for (float traveled = 0.0f; traveled < maxDistance;)
        {
            traveled = Std.Min(traveled + 0.1f, maxDistance);
            if (BlocksCamera(origin + direction * traveled)) return Std.Max(0.0f, traveled - 0.1f - 0.15f);
        }
        return maxDistance;
    }

    private void UpdateCamera(float dt)
    {
        const float kDistance = 4.0f;
        var blupi = sim_.blupi;
        var target = new Vector3(blupi.GetX(), blupi.GetY() + 1.0f, blupi.GetZ());
        if (BlocksCamera(target)) target.Y = Std.Max(blupi.GetY() + 0.2f, Std.Round(target.Y) - 0.65f);
        bool Open(float yaw) => WallDistance(target, new Vector3(-MathF.Sin(yaw), 0.0f, MathF.Cos(yaw)), kDistance) >= kDistance * 0.6f;
        chase_.Update(new ChaseCameraInput
        {
            BlupiYaw = blupi.GetYaw(), Idle = blupi.GetAnimState() == Anim.Stop && sim_.move == 0 && sim_.turn == 0,
            RightOpen = Open(blupi.GetYaw() - kHalfPi), LeftOpen = Open(blupi.GetYaw() + kHalfPi),
        }, dt);
        float orbit = chase_.Yaw;
        Vector3 Offset(float e) => new(-MathF.Sin(orbit) * kDistance * MathF.Cos(e), kDistance * MathF.Sin(e),
            MathF.Cos(orbit) * kDistance * MathF.Cos(e));
        float Room(float e) => WallDistance(target, Offset(e) * (1.0f / kDistance), kDistance);
        float elevation = ChaseCameraYaw.Elevation(0.29f, kDistance, Room);
        float safe = Std.Max(Room(elevation), 0.05f);
        var eye = target + Offset(elevation) * (safe / kDistance);
        target.Y = Std.Min(target.Y, blupi.GetY() + ChaseCameraYaw.LookHeight(safe));
        float alpha = cameraSet_ ? 1.0f - MathF.Exp(-8.0f * dt) : 1.0f;
        cameraSet_ = true;
        eye_ = Vector3.Lerp(eye_, eye, alpha);
        target_ = Vector3.Lerp(target_, target, alpha);
        camera_.SetLookAt(eye_, target_);
    }

    private int Turns(float x, float y, float z)
    {
        int n = sim_.world.GetWorld().BlocksPerAxis, rx = Std.Lround(x) + 50, ry = Std.Lround(y), rz = Std.Lround(z) + 50;
        if (rx < 0 || ry < 0 || rz < 0 || rx >= n || ry >= n || rz >= n) return 0;
        return PlateRotationMetadata.ObjectQuarterTurns(sim_.world.GetWorld(), rx, ry, rz);
    }

    private void AddModel(ObjectModelPose pose, float x, float y, float z, float turn = 0.0f, float roll = 0.0f, float depth = 1.0f,
        bool boothFront = false, float topScale = 1.0f)
    {
        const float kDegrees = 3.14159265358979f / 180.0f;
        scene_.ObjectModels.Add(new SceneModel
        {
            Model = objectModels_[pose.Model], Clip = "Frames", Seconds = pose.Seconds, Loop = false,
            CullRadius = 6.0f, CullCenter = new Vector3(x, y, z), SawSeconds = pose.Seconds, BoothFrontOnly = boothFront,
            Cull = (pose.Mirror != 0) != (depth < 0.0f) ? SceneCull.Clockwise : SceneCull.CounterClockwise,
            World = Matrix.CreateRotationY(pose.YawDegrees * kDegrees) *
                    Matrix.CreateScale(pose.Mirror == 1 ? -1.0f : 1.0f, pose.Mirror == 2 ? -1.0f : 1.0f, 1.0f) *
                    Matrix.CreateTranslation((pose.Mirror == 1 ? -ObjectModelTable.kFlipShift : 0.0f) + pose.OffsetX / 64.0f,
                        (pose.Mirror == 2 ? ObjectModelTable.kFlipShift : 0.0f) - pose.OffsetY / 64.0f, 0.0f) *
                    Matrix.CreateScale(1.0f, 1.0f, depth) * Matrix.CreateTranslation(0.0f, -0.5f, 0.0f) * Matrix.CreateScale(topScale) *
                    Matrix.CreateTranslation(0.0f, 0.5f, 0.0f) * Matrix.CreateRotationZ(roll) * Matrix.CreateRotationY(turn) *
                    Matrix.CreateTranslation(x, y, z),
        });
    }

    private void AddCell(TerrainModelCell cell)
    {
        ObjectModelPose? Find(int icon) => models_.Find(ObjectTextureSource.ObjectM, icon);
        int phase = sim_.world.GetAnimPhase();
        float turns = kHalfPi * Turns(cell.X, cell.Y, cell.Z);
        int Animated() => BlockDefinitionRegistry.Instance.ResolveAnimationIconAt(cell.Base, phase, Std.Lround(cell.X), Std.Lround(cell.Y),
            Std.Lround(cell.Z));
        bool In(ushort[] icons) => Array.IndexOf(icons, cell.Base) >= 0;
        if (In(BlockModels.kSawModelBases))
        {
            if (Find(Animated()) is { } saw)
                AddModel(saw, cell.X, cell.Y + BlockModels.kSawModelYOffset, cell.Z, BlockModels.FrontModelYaw(cell.OpenSide) + turns);
        }
        else if (In(BlockModels.kAnimatedModelBases))
        {
            int icon = Animated();
            if (icon < 0) return;
            var shrink = BlockModels.DripShrink(icon);
            if (Find(shrink.ModelIcon) is { } pose) AddModel(pose, cell.X, cell.Y, cell.Z, topScale: shrink.Scale);
        }
        else if (In(BlockModels.kFanModelBases))
        {
            int frame = BlockDefinitionRegistry.Instance.ResolveAnimationIcon(cell.Base, phase) - cell.Base;
            if (Find(BlockModels.kFanModelIcon) is { } fan)
                AddModel(new ObjectModelPose { Model = fan.Model, Seconds = fan.Seconds + frame * 0.05f, Mirror = fan.Mirror, YawDegrees = fan.YawDegrees },
                    cell.X, cell.Y, cell.Z, cell.OpenSide == 0 ? -kHalfPi : 0.0f, BlockModels.FanModelRoll(cell.Base));
        }
        else
        {
            int shown = cell.Base == BlockTypes.Spring
                ? BlockModels.SpringFrameIcon(phase, Std.Lround(cell.X) + 50, Std.Lround(cell.Z) + 50) : cell.Base;
            if (Find(shown) is not { } still) return;
            if (In(BlockModels.kLatticeModelIcons))
            {
                foreach (var side in BlockModels.kLatticeSides)
                    if ((cell.SameSides & side.Bit) == 0) AddModel(still, cell.X + side.Dx, cell.Y, cell.Z + side.Dz, side.Yaw);
            }
            else if (In(BlockModels.kRowModelIcons))
            {
                bool alongZ = BarRows.ClassifyBarRow((cell.SameSides & 3) != 0, (cell.SameSides & 12) != 0) == BarRow.AlongZ;
                for (int side = -1; side <= 1; side += 2)
                {
                    float offset = side * BarRows.kBarPipeOffset;
                    AddModel(still, cell.X + (alongZ ? offset : 0.0f), cell.Y, cell.Z + (alongZ ? 0.0f : offset), alongZ ? kHalfPi : 0.0f);
                }
            }
            else if (In(BlockModels.kFrontModelIcons) || BlockModels.IsSignModelIcon(cell.Base))
            {
                float front = BlockModels.FrontModelYaw(cell.OpenSide) + turns;
                AddModel(still, cell.X, cell.Y, cell.Z, front);
                if (!BlockModels.IsTeleporterIcon(cell.Base)) return;
                for (int quarter = 1; quarter < 4; ++quarter)
                {
                    float yaw = front + kHalfPi * quarter, away = BlockModels.kBoothSideOffsets[quarter];
                    AddModel(still, cell.X + away * MathF.Sin(yaw), cell.Y, cell.Z + away * MathF.Cos(yaw), yaw, boothFront: true);
                }
            }
            else if (BlockModels.IsClayBridgeIcon(cell.Base))
            {
                for (int row = 0; row < BlockModels.kBridgeRows; ++row)
                {
                    var place = BlockModels.BridgeRowPlacement(row);
                    AddModel(still, cell.X, cell.Y, cell.Z + place.Dz, place.Yaw);
                }
            }
            else
            {
                float depth = BlockModels.ModelDepthScale(cell.Base);
                AddModel(still, cell.X, cell.Y, cell.Z, depth: depth);
                if (BlockModels.ModelMirroredInDepth(cell.Base)) AddModel(still, cell.X, cell.Y, cell.Z, depth: -depth);
            }
        }
    }

    private static int PatrolIcon(MobileObjSpec obj, int icon)
    {
        bool left = obj.PosStartX > obj.PosEndX;
        int step = obj.PatrolStep, ticks = (int)obj.PatrolTime;
        return obj.Type switch
        {
            ObjectType.ObjectType4 => ObjectIcons.GetBulldozerIcon(left, step, ticks),
            ObjectType.ObjectType17 => ObjectIcons.GetFishIcon(left, step, ticks),
            ObjectType.ObjectType20 => ObjectIcons.GetBirdIcon(left, step, ticks),
            ObjectType.ObjectType32 => ObjectIcons.GetBlupihIcon(left, step, ticks),
            ObjectType.ObjectType33 => ObjectIcons.GetBlupitIcon(left, step, ticks),
            ObjectType.ObjectType44 => ObjectIcons.GetWaspIcon(left, step, ticks),
            ObjectType.ObjectType54 => ObjectIcons.GetCreatureIcon(step, ticks),
            _ => icon,
        };
    }

    private void AddObjects()
    {
        var invView = Matrix.Invert(camera_.View);
        var batches = new Dictionary<SceneSheet, SceneBillboardBatch>();
        foreach (var obj in sim_.world.GetMobileObjects())
        {
            if (!obj.Active) continue;
            var visual = ObjectDefinitionRegistry.ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon);
            if (!visual.Visible) continue;
            var center = new Vector3(obj.CurrentX, ObjectVerticalPlacement.ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ);
            var parked = Array.Find(kParkedVehicles, v => v.Type == obj.Type);
            if (parked.Model != null)
            {
                scene_.OpaqueModels.Add(new SceneModel
                {
                    Model = vehicles_[parked.Model], Clip = parked.Clip, Loop = false,
                    World = Matrix.CreateScale(kRealModelScale) *
                            Matrix.CreateRotationY(kHalfPi * (1 + Turns(obj.PosStartX, obj.PosStartY, obj.PosStartZ))) *
                            Matrix.CreateTranslation(obj.CurrentX, obj.CurrentY - 0.5f, obj.CurrentZ),
                });
                continue;
            }
            if (visual.RenderMode == ObjectRenderMode.SolidCube)
            {
                var uv = tileAtlas_.GetTileUv(visual.Icon);
                if (obj.Type == ObjectType.ObjectType1 && LiftVisual.ChooseLiftDrawPath(visual.Icon, false) == LiftVisual.LiftDrawPath.BarAndStem)
                {
                    float du = uv.U1 - uv.U0, dv = uv.V1 - uv.V0;
                    foreach (var part in LiftVisual.LiftVisualParts)
                        scene_.Cubes.Add(new SceneCube(center + new Vector3(0.0f, part.CenterYOffset, 0.0f),
                            new Vector3(part.Width, part.Height, part.Width),
                            Faces(new UvRect(uv.U0 + part.U0 * du, uv.V0 + part.V0 * dv, uv.U0 + part.U1 * du, uv.V0 + part.V1 * dv))));
                }
                else scene_.Cubes.Add(new SceneCube(center, Vector3.One, Faces(uv)));
                continue;
            }
            if (visual.RenderMode != ObjectRenderMode.Billboard) continue;
            int icon = PatrolIcon(obj, visual.Icon);
            if (models_.Find(visual.TextureSource, icon) is { } pose)
            {
                float dx = obj.PosEndX - obj.PosStartX, dz = obj.PosEndZ - obj.PosStartZ, turn = 0.0f;
                if (MathF.Abs(dz) > MathF.Abs(dx)) turn = MathF.Atan2(-dz, dx) - (obj.PosStartX > obj.PosEndX ? 3.14159265f : 0.0f);
                if (dx == 0.0f && dz == 0.0f && obj.PosStartY == obj.PosEndY) turn += kHalfPi * Turns(obj.PosStartX, obj.PosStartY, obj.PosStartZ);
                AddModel(pose, center.X, center.Y, center.Z, turn);
                continue;
            }
            var (sheet, rect) = visual.TextureSource switch
            {
                ObjectTextureSource.Element => (SceneSheet.Element, ObjectIcons.GetElementIconUv(icon)),
                ObjectTextureSource.Explo => (SceneSheet.Explo, ObjectIcons.GetExploIconUv(icon)),
                ObjectTextureSource.Blupi => (SceneSheet.Blupi, ObjectIcons.GetBlupiIconUv(icon)),
                ObjectTextureSource.Blupi1 => (SceneSheet.Blupi1, ObjectIcons.GetBlupiIconUv(icon)),
                _ => (SceneSheet.ObjectM, default),
            };
            var quadUv = sheet == SceneSheet.ObjectM ? tileAtlas_.GetTileUv(icon) : new UvRect(rect.U0, rect.V0, rect.U1, rect.V1);
            if (!batches.TryGetValue(sheet, out var batch)) batches[sheet] = batch = new SceneBillboardBatch { Sheet = sheet };
            batch.Quads.Add(new SceneQuad { Center = center, Size = Vector2.One, Right = invView.Right, Up = invView.Up, Uv = quadUv });
        }
        scene_.Billboards.AddRange(batches.Values);
    }

    private static BoxFaces Faces(UvRect uv)
    {
        BoxFaces faces = default;
        for (int i = 0; i < 6; ++i) faces[i] = new BoxFaceStyle(true, uv);
        return faces;
    }

    private void AddBlupi()
    {
        var blupi = sim_.blupi;
        if (blupi.IsAnimIconInvisible()) return;
        float yaw = blupi.IsSuspended() ? blupi.GetHangFacingYaw() : blupi.GetYaw();
        float alpha = blupi.GetDrawOpacity(sim_.world.GetAnimPhase());
        var world = Matrix.CreateScale(kRealModelScale) * Matrix.CreateRotationX(blupi.GetVehicleTilt()) *
                    Matrix.CreateRotationY(3.14159265f - yaw) *
                    Matrix.CreateTranslation(blupi.GetX(), blupi.GetY() - 0.5f - (blupi.IsSuspended() ? 6.0f / 64.0f : 0.0f), blupi.GetZ());
        var list = alpha < 1.0f ? scene_.TranslucentModels : scene_.OpaqueModels;
        list.Add(new SceneModel { Model = blupi_, Clip = clip_, Seconds = clipSeconds_, World = world, Alpha = alpha, Translucent = alpha < 1.0f });
        foreach (var vehicle in vehicles_.Values)
            if (vehicle.Clips.ContainsKey(clip_))
                list.Add(new SceneModel { Model = vehicle, Clip = clip_, Seconds = clipSeconds_, World = world, Alpha = alpha, Translucent = alpha < 1.0f });
    }

    protected override void Draw(GameTime gameTime)
    {
        var world = sim_.world.GetWorld();
        var terrain = assets_.TerrainRenderer!;
        if (world.BlockRevision != revision_)
        {
            var changes = world.BlockChangesSince(revision_);
            if (!terrain.PatchModelCells(world, changes, still_, false, sheet_.Coverage) &&
                !terrain.RebuildChangedChunks(GraphicsDevice, world, changes, still_, false, sheet_.Coverage))
            {
                BuildTerrain();
                terrain = assets_.TerrainRenderer!;
            }
            revision_ = world.BlockRevision;
        }
        terrain.Update(GraphicsDevice, sim_.world.GetAnimPhase());
        var viewport = GraphicsDevice.Viewport;
        camera_.SetPerspective(MathHelper.PiOver4, viewport.Width / (float)Std.Max(1, viewport.Height), 0.1f, 1000.0f);
        scene_.Clear();
        scene_.World = scene_.Terrain = true;
        scene_.Camera = new SceneCamera(camera_.View, camera_.Projection, eye_, target_, camera_.FieldOfView, camera_.AspectRatio);
        AddBlupi();
        AddObjects();
        scene_.ObjectModelPass = true;
        foreach (var cell in terrain.ModelCells()) AddCell(cell);
        foreach (var cell in sim_.world.GetBigDecorCells())
            if (models_.Find(ObjectTextureSource.Explo, cell.Icon) is { } decor)
                AddModel(decor, cell.WorldX, cell.WorldY - 0.5f + (decor.IconPixels > 0 ? decor.IconPixels : 128) / 128.0f, cell.WorldZ,
                    kHalfPi * Turns(cell.WorldX, cell.WorldY, cell.WorldZ));

        GraphicsDevice.Clear(new Color(0, 35, 98));
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        renderer_.Draw(GraphicsDevice, scene_, assets_);
        ++frame_;
        ++fpsFrames_;
        fpsSeconds_ += gameTime.ElapsedGameTime.TotalSeconds;
        if (fpsSeconds_ >= 0.5)
        {
            Window.Title = $"Galaxy Eggbert .NET (náhled) – svět {mission_} – {fpsFrames_ / fpsSeconds_:0} fps";
            fpsSeconds_ = 0.0;
            fpsFrames_ = 0;
        }
        var counters = sim_.interaction;
        hud_.Draw(GraphicsDevice, viewport.Width, viewport.Height, new HudFrame { Lives = counters.Lives() });
        if (shot_.Length != 0 && frame_ == shotFrame_)
        {
            Save(shot_);
            Exit();
        }
        if (Screens.Length != 0 && frame_ == 30)
        {
            SaveScreens(viewport.Width, viewport.Height);
            Exit();
        }
        base.Draw(gameTime);
    }

    private void Save(string path)
    {
        int w = GraphicsDevice.PresentationParameters.BackBufferWidth, h = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        GraphicsDevice.GetBackBufferData(pixels);
        using var texture = new Texture2D(GraphicsDevice, w, h);
        texture.SetData(pixels);
        using var file = File.Create(path);
        texture.SaveAsPng(file, w, h);
    }

    private void SaveScreens(int w, int h)
    {
        var device = GraphicsDevice;
        InputPad.InitGamerInfo[] gamers = new InputPad.InitGamerInfo[3];
        for (int i = 0; i < 3; ++i) gamers[i] = new InputPad.InitGamerInfo { Lives = 3 + i, MainGates = i, SecondaryGates = 5 * i, GalaxyGates = i };
        var hud = new HudFrame
        {
            Lives = 5, Key1 = true, Key2 = true, Key3 = true, Treasures = 2, TotalTreasures = 7, ShowTreasureCounter = true, Bullets = 8,
            Dynamite = 1, Perso = 3, WaterGauge = 20, PowerGauge = 70, TrainingHint = "This is a hint of the training, shown over the world.",
            GameSpeed = GameSpeed.OneAndHalf, AnimIcon = 0, AnimOpacity = 0.5f, Objective = new ObjectiveHint { Distance = 12.4f },
        };
        var slots = new List<InputPad.DemoSlotInfo>();
        for (int i = 0; i < 10; ++i) slots.Add(new InputPad.DemoSlotInfo { Recorded = i < 3 });
        (string Name, Action Draw)[] screens =
        [
            ("hud", () => hud_.Draw(device, w, h, hud)),
            ("play", () => pad_.DrawPlay(device, w, h)),
            ("init", () => pad_.DrawInit(device, w, h, 5.0f, 1, gamers, versionText: "Version 0.1.0", buildText: "2026-12-25")),
            ("setup", () => pad_.DrawSetup(device, w, h, true, false, true, false, true, 0, 80, 50, 50, 5.0f)),
            ("pause", () => pad_.DrawPause(device, w, h, true, true, 5.0f, showRecord: true, showOriginal: true)),
            ("resume", () => pad_.DrawResume(device, w, h, 5.0f)),
            ("win", () => pad_.DrawWinLost(device, w, h, true, 5.0f)),
            ("lost", () => pad_.DrawWinLost(device, w, h, false, 5.0f)),
            ("language", () => pad_.DrawLanguagePicker(device, w, h)),
            ("help", () => pad_.DrawControlsHelp(device, w, h)),
            ("cheats", () => pad_.DrawControlsHelp(device, w, h, true)),
            ("slots", () => pad_.DrawDemoSlots(device, w, h, slots, "A message")),
            ("wait", () => pad_.DrawWait(device, w, h, 2.0f)),
            ("goodbye", () => pad_.DrawGoodbye(device, w, h, 1.0f, false)),
            ("debug", () => pad_.DrawDebug(device, w, h, ["pos: 1.0 2.0 3.0", "vel: 0.1 0.2 0.3", "time: 5 s (300 ticks)"], false)),
        ];
        Directory.CreateDirectory(Screens);
        foreach (var (name, draw) in screens)
        {
            device.Clear(new Color(70, 110, 150));
            draw();
            Save(Path.Combine(Screens, name + ".png"));
        }
    }
}
