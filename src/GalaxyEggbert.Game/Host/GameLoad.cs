using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GalaxyEggbert.Def;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

// Loading: the textures, the models, and what is built from a world.
public sealed partial class GalaxyEggbertGame
{
    private const string kRealModelFolder = "avatars3d/blupi", kPlaceholderModelFolder = "avatars3d/blupi_placeholder";

    private readonly Dictionary<string, Texture2D> textures_ = [];

    /// <summary>The same words before every line, as the original writes: its tools read them.</summary>
    private static void Log(string line) => Console.WriteLine("GalaxyEggbertCNA: " + line);

    private static double MillisecondsSince(double start) => (Clock.Now - start) * 1000.0;

    private static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;

    private Texture2D Texture(string path)
    {
        path = Path.GetFullPath(path);
        if (!textures_.TryGetValue(path, out var texture)) textures_[path] = texture = TerrainSheet.LoadTexture(GraphicsDevice, path);
        return texture;
    }

    private Texture2D ScaledTexture(string path)
    {
        var texture = Texture(TextureScale.ScaledContentPath(path, out int scale));
        TextureScale.Set(texture, scale);
        return texture;
    }

    private SkinnedModel Model(string folder) => SkinnedModel.Load(GraphicsDevice, folder + "/avatar.skinnedmodel.json", Texture);

    private BasicEffect TexturedEffect(Texture2D texture, bool lit = false)
    {
        var effect = new BasicEffect(GraphicsDevice) { VertexColorEnabled = false, TextureEnabled = true, Texture = texture };
        if (lit) ApplyTerrainLighting(effect);
        return effect;
    }

    protected override void LoadContent()
    {
        if (!worldRuntime_.LoadFromVwrFile("worlds3d/world001.vwr"))
        {
            Log("worlds3d/world001.vwr not found or failed to load (run the program in the folder of the game's data).");
            return;
        }

        // Golden pictures are of the 1x textures; the Setup's "auto" takes 2x with Ultra on a tall display.
        TextureScale.Setting = goldenCaptureMode_ || goldenTraceMode_ ? 1 : saveData_.TextureScale;
        int displayHeight = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode.Height;
        int wanted = TextureScale.Resolve(displayHeight, EffectsLevel() >= SaveData.kEffectsLevelUltra);
        Log($"textures {wanted}x (setting {saveData_.TextureScale}, display {displayHeight} px tall, effects level {EffectsLevel()}).");

        terrainSheet_ = new TerrainSheet(GraphicsDevice, "Content/icons/object-m.png");
        terrainGi_.Albedo = terrainSheet_.TileAlbedos();
        // Water1's frames and Water2's.
        waterBodies_ = [terrainSheet_.MeanTint(92, 93, 94, 95), terrainSheet_.MeanTint(91, 96, 97, 98)];
        RebuildWorldPresentation();

        assets_.Terrain = TexturedEffect(terrainSheet_.Mipped, true);
        assets_.Grass = TexturedEffect(Texture("textures3d/grass_top.png"), true);
        assets_.Cubes = TexturedEffect(terrainSheet_.Sheet, true);
        assets_.ObjectM = TexturedEffect(terrainSheet_.Sheet);
        assets_.Element = TexturedEffect(ScaledTexture("Content/icons/element.png"));
        assets_.Explo = TexturedEffect(ScaledTexture("Content/icons/explo.png"));
        assets_.Blupi = TexturedEffect(ScaledTexture("Content/icons/blupi.png"));
        assets_.Blupi1 = TexturedEffect(ScaledTexture("Content/icons/blupi1.png"));
        assets_.BigDecor = TexturedEffect(assets_.Explo.Texture);
        hud_ = new Hud(GraphicsDevice);
        inputPad_.LoadContent(GraphicsDevice);
        LoadModels();

        if (worldRuntime_.HasExplicitSpawnPoint())
        {
            PlaceBlupi(worldRuntime_.GetSpawnRenderX(), worldRuntime_.GetSpawnRenderY(), worldRuntime_.GetSpawnRenderZ());
            blupi_.SetYaw(worldRuntime_.GetSpawnYaw());
        }
        else PlaceBlupi(0.0f, 1.0f, 0.0f);

        soundDevice_.LoadContent();
        Log($"sound loaded — {soundDevice_.LoadedCount}/{Sound.kNumChannels} channel(s).");
        sound_.SetEnabled(saveData_.SoundEnabled);
        sound_.SetEffectsVolume(saveData_.EffectsVolume / 100.0f);
        inputPad_.SetJumpRight(saveData_.JumpRight);
        Log($"terrain mesh uploaded — {TerrainRenderer!.BlockCount} blocks ({TerrainRenderer.AnimatedBlockCount} animated, " +
            $"{TerrainRenderer.WaterBlockCount} water/semi-transparent).");
    }

    /// <summary>Blupi, his faces and vehicles, and the models that stand for the objects' pictures.</summary>
    private void LoadModels()
    {
        blupiModelIsReal_ = File.Exists(kRealModelFolder + "/avatar.skinnedmodel.json");
        if (!blupiModelIsReal_ && !File.Exists(kPlaceholderModelFolder + "/avatar.skinnedmodel.json"))
        {
            cameraMode_ = CameraMode.FirstPerson;
            Log("no third-person model found — third-person camera mode unavailable, staying first-person.");
            return;
        }
        blupiModel_ = Model(blupiModelIsReal_ ? kRealModelFolder : kPlaceholderModelFolder);

        // The light the original's 3D pictures of Blupi were made with, soft from both sides; the placeholder has its own.
        var effect = assets_.Models = new SkinnedEffect(GraphicsDevice)
        {
            AmbientLightColor = new Vector3(blupiModelIsReal_ ? 0.45f : 0.35f), EmissiveColor = Vector3.Zero,
            DiffuseColor = blupiModelIsReal_ ? Vector3.One : Color.NavajoWhite.ToVector3(),
            SpecularColor = blupiModelIsReal_ ? Vector3.One : Vector3.Zero,
        };
        var key = effect.DirectionalLight0;
        key.Enabled = true;
        key.DiffuseColor = new Vector3(blupiModelIsReal_ ? 0.55f : 1.0f);
        key.SpecularColor = new Vector3(blupiModelIsReal_ ? 0.3f : 0.0f);
        key.Direction = new Vector3(-0.4f, -0.6f, -0.7f);
        effect.DirectionalLight1.Enabled = blupiModelIsReal_;
        effect.DirectionalLight2.Enabled = false;
        if (blupiModelIsReal_)
        {
            var fill = effect.DirectionalLight1;
            fill.DiffuseColor = new Vector3(0.35f);
            fill.SpecularColor = Vector3.Zero;
            fill.Direction = new Vector3(0.4f, -0.6f, 0.7f);
            effect.SpecularPower = 24.0f;
            LoadBlupiParts();
            LoadObjectModels();
            ApplyBlockModels();
            --terrainRevision_; // the terrain leaves out what the models draw: built again before the first picture
            BuildEnemyBlupiTextures();
        }
        blupiModelLoaded_ = true;
        Log($"third-person model loaded — {(blupiModelIsReal_ ? kRealModelFolder : kPlaceholderModelFolder)}/ (F3 toggles third-/first-person).");
    }

    /// <summary>clips.txt: which face each clip shows at each tick, the clips only the model viewer has, and the vehicles.</summary>
    private void LoadBlupiParts()
    {
        string clips = kRealModelFolder + "/clips.txt";
        if (!File.Exists(clips)) return;
        foreach (string line in File.ReadLines(clips))
        {
            var input = new TextScanner(line);
            input.Word(out string kind);
            if (kind == "rate")
            {
                if (input.Float(out float rate)) blupiFaceRate_ = rate;
                continue;
            }
            if (!input.Word(out string name)) continue;
            switch (kind)
            {
                case "part": blupiFacePart_ = name; break;
                case "face": blupiFaces_.Add(Texture($"{kRealModelFolder}/{name}")); break;
                case "viewer": blupiViewerClips_.Add(name); break;
                case "vehicle": blupiVehicles_.Add((name, Model($"{kRealModelFolder}/vehicles/{name}"))); break;
                case "clip":
                    List<int> frames = [];
                    while (input.Int(out int face)) frames.Add(face);
                    blupiClipFaces_[name] = frames;
                    break;
            }
        }
    }

    private void LoadObjectModels()
    {
        const string kFolder = "avatars3d/objects";
        if (!File.Exists(kFolder + "/index.txt")) return;
        foreach (string name in File.ReadLines(kFolder + "/index.txt"))
        {
            if (name.Length == 0 || name[0] == '#') continue;
            string folder = $"{kFolder}/{name}";
            using (var icons = new StreamReader(folder + "/icons.txt"))
                if (!objectModelTable_.AddModel(objectModels_.Count, icons, out string error))
                    Console.Error.WriteLine($"GalaxyEggbertCNA: {folder}/icons.txt: bad line '{error}'");
            var model = Model(folder);
            int index = objectModels_.Count;
            objectModels_.Add(model);
            objectModelRadii_.Add(ModelFileReach(folder));
            objectPartMaterials_.Add(ReadPartMaterials(folder + "/materials.txt", model));

            foreach (ushort icon in Enumerable.Range(0, 128).Where(IsSolidBigDecorIcon).Select(icon => (ushort)icon))
                if (objectModelTable_.Find(ObjectTextureSource.Explo, icon) is { } pose && pose.Model == index)
                    bigDecorShapes_[icon] = ModelFileShape(folder, pose, (pose.IconPixels > 0 ? pose.IconPixels : 128) / 128.0f);

            LoadSparks(electrodeSparks_, folder, 238, 242);
            if (name == "dynamite_dynamite") LoadSparks(dynamiteSparks_, folder, 253, 255);
            LoadDecals(folder);
        }
        Log($"{objectModels_.Count} object model(s) draw {objectModelTable_.Count} sprite icon(s) in 3D.");
    }

    /// <summary>One material a part of the model; empty when the model has none.</summary>
    private static List<ProceduralMaterial> ReadPartMaterials(string path, SkinnedModel model)
    {
        if (!File.Exists(path)) return [];
        using var file = new StreamReader(path);
        var materials = ProceduralMaterial.Read(file);
        var found = model.Parts.ConvertAll(part => ProceduralMaterial.FindPart(materials, part.Name));
        return found.TrueForAll(material => material == null) ? [] : found.ConvertAll(material => material ?? new ProceduralMaterial());
    }

    private void LoadSparks(Dictionary<int, Texture2D> sparks, string folder, int first, int last)
    {
        for (int icon = first; icon <= last; ++icon)
            if ($"{folder}/sparks/{icon}.png" is var path && File.Exists(path)) sparks[icon] = Texture(path);
    }

    /// <summary>decals.txt: a sign's picture on its board, in the pixels of its 64 x 64 tile.</summary>
    private void LoadDecals(string folder)
    {
        if (!File.Exists(folder + "/decals.txt")) return;
        foreach (string line in File.ReadLines(folder + "/decals.txt"))
        {
            var fields = new TextScanner(line);
            if (!fields.Word(out string word) || word != "decal" || !fields.Int(out int icon) || !fields.Word(out string png) ||
                !fields.Float(out float x0) || !fields.Float(out float y0) || !fields.Float(out float x1) || !fields.Float(out float y1) ||
                !fields.Float(out float z) || !File.Exists($"{folder}/{png}")) continue;
            signDecals_[icon] = new SignDecal
            {
                Texture = Texture($"{folder}/{png}"), Left = (x0 - 32.0f) / 64.0f, Right = (x1 - 32.0f) / 64.0f,
                Top = (32.0f - y0) / 64.0f, Bottom = (32.0f - y1) / 64.0f, Depth = z,
            };
        }
    }

    /// <summary>Everything drawn that is made from the world: after a load, or an editor's change.</summary>
    private void RebuildWorldPresentation(bool editorEdit = false)
    {
        xraySecretRevision_ = null;
        xraySecretBoxes_.Clear();
        double started = Clock.Now;
        worldRuntime_.ResyncFromWorld();
        bigDecorCells_.Clear();
        foreach (var cell in worldRuntime_.GetBigDecorCells())
            bigDecorCells_.Add(new BigDecorCell { WorldX = cell.WorldX, WorldY = cell.WorldY, WorldZ = cell.WorldZ, Icon = cell.Icon });
        worldRuntime_.SetBigDecorShapes(bigDecorShapes_);
        blupi_.SetSolidBoxes(worldRuntime_.SolidBigDecorBoxes());

        int region = (int)worldRuntime_.GetSkyRegion();
        bool sameBackground = editorEdit && backgroundRegion_ == region;
        backgroundRegion_ = region;
        if (!sameBackground) LoadBackground($"Content/backgrounds/decor{region:000}.png");

        if (editorEdit && TerrainRenderer != null && terrainWorld_ == worldRuntime_.GetWorld())
        {
            RefreshTerrainMeshIfChanged();
            if (perfEnabled_) Log($"perf: editor edit presented in {MillisecondsSince(started):F3} ms");
            return;
        }
        BuildTerrain();
        terrainWorld_ = worldRuntime_.GetWorld();
        Log($"world terrain built — {TerrainRenderer!.BlockCount} blocks" +
            (TerrainRenderer.RaggedBrickCount > 0 ? $", {TerrainRenderer.RaggedBrickCount} brick end(s) ragged" : "") +
            $", {TerrainRenderer.StaticChunkCount} chunk(s).");
        if (perfEnabled_) Log($"perf: presentation built in {MillisecondsSince(started):F3} ms{(editorEdit ? " (an editor edit)" : "")}");
    }

    private void LoadBackground(string path)
    {
        backgroundLoaded_ = File.Exists(path);
        if (!backgroundLoaded_)
        {
            Log($"no background image ({path} not found) — falling back to flat clear color.");
            BuildUltraSky(null, 0, 0);
            return;
        }
        var texture = ScaledTexture(path);
        assets_.Background ??= TexturedEffect(texture);
        assets_.Background.Texture = texture;

        // The haze takes the picture's own colour: the average of its middle rows, where its horizon is.
        var rgba = TerrainSheet.ReadTexels(texture);
        int width = texture.Width, height = texture.Height, from = height * 35 / 100, to = height * 75 / 100;
        long r = 0, g = 0, b = 0, count = (long)(to - from) * width;
        for (int i = from * width * 4; i < to * width * 4; i += 4)
        {
            r += rgba[i];
            g += rgba[i + 1];
            b += rgba[i + 2];
        }
        if (count > 0)
            backgroundHaze_ = new Vector3((float)((double)r / count / 255.0), (float)((double)g / count / 255.0), (float)((double)b / count / 255.0));
        for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
        BuildUltraSky(rgba, width, height);
        Log($"background loaded — {path} ({width}x{height} px).");
    }

    private TerrainRenderer? TerrainRenderer => assets_.TerrainRenderer;

    private void BuildTerrain()
    {
        var previous = assets_.TerrainRenderer;
        terrainDrawSecret_ = TerrainDrawSecret();
        var world = worldRuntime_.GetWorld();
        assets_.TerrainRenderer = new TerrainRenderer(GraphicsDevice, world, terrainSheet_.Atlas, terrainSheet_.Coverage, terrainDrawSecret_,
            StillModelIcons(), TerrainReliefs(), TerrainOcclusionWanted(), TerrainGiWanted());
        assets_.TerrainRenderer.SetReliefOverhangs(terrainReliefOverhangs_);
        if (previous != null && terrainWorld_ == world) assets_.TerrainRenderer.AdoptReliefs(previous);
        else terrainReliefWarm_ = false;
        previous?.Dispose();
        ApplyBlockModels();
        terrainRevision_ = world.BlockRevision;
    }

    /// <summary>The terrain after changed blocks: only the changed models or parts of the world when that is enough.</summary>
    private void RefreshTerrainMeshIfChanged()
    {
        if (replayingResume_ || TerrainRenderer == null) return;
        var world = worldRuntime_.GetWorld();
        bool secret = TerrainDrawSecret();
        if (world.BlockRevision == terrainRevision_ && secret == terrainDrawSecret_) return;
        double started = Clock.Now;
        var changes = world.BlockChangesSince(terrainRevision_);
        string how;
        if (secret == terrainDrawSecret_ && TerrainRenderer.PatchModelCells(world, changes, StillModelIcons(), secret, terrainSheet_.Coverage))
            how = "models patched";
        else if (TerrainRenderer.RebuildChangedChunks(GraphicsDevice, world, changes, StillModelIcons(), secret, terrainSheet_.Coverage))
            how = "chunks rebuilt";
        else
        {
            BuildTerrain();
            how = "rebuilt";
        }
        terrainRevision_ = world.BlockRevision;
        if (perfEnabled_) Log($"perf: terrain {how} for {changes.Cells.Count} changes in {MillisecondsSince(started):F3} ms");
    }

    /// <summary>The tiles drawn as their relief near the camera, when the Setup asks for it.</summary>
    private TerrainReliefTable? TerrainReliefs()
    {
        if (!terrainReliefsLoaded_)
        {
            terrainReliefsLoaded_ = true;
            if (TerrainReliefWanted())
                Log($"{terrainReliefs_.Load(Env("GALAXY_TERRAIN_RELIEF_DIR") ?? "avatars3d/terrain")} terrain tile(s) drawn as their relief near the camera.");
            if (Env("GALAXY_TERRAIN_RELIEF_RADIUS") is { } text &&
                float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float radius)) terrainReliefRadius_ = Std.Max(0.0f, radius);
            terrainReliefOverhangs_ = Env("GALAXY_TERRAIN_RELIEF_OVERHANG") == "1";
        }
        return terrainReliefs_.Empty ? null : terrainReliefs_;
    }

    /// <summary>0 off, 1 low, 2 medium, 3 high, 4 Ultra: the Setup's, or GALAXY_EFFECTS.</summary>
    private int EffectsLevel() => Env("GALAXY_EFFECTS") switch
    {
        null => saveData_.EffectsLevel,
        "off" => 0,
        "low" => 1,
        "medium" => 2,
        "high" => 3,
        "ultra" => 4,
        var number => Math.Clamp(SaveData.Atoi(number), 0, SaveData.kEffectsLevelUltra),
    };

    /// <summary>Ultra's light from around, worked out with the terrain; null at the other levels.</summary>
    private TerrainGiSettings? TerrainGiWanted()
    {
        if (EffectsLevel() < SaveData.kEffectsLevelUltra || terrainGi_.Albedo.Length == 0 || !TerrainOcclusionWanted()) return null;
        terrainGi_.SunDirection = SceneShaders.SunDirection;
        return terrainGi_;
    }

    /// <summary>The dark corners are worked out only where the terrain's shader draws them.</summary>
    private bool TerrainOcclusionWanted() => EffectsLevel() >= 2 && worldRenderer_.TerrainShadersReady(GraphicsDevice);

    private bool TerrainReliefWanted() => Env("GALAXY_TERRAIN_RELIEF") is { } on ? on != "0" : saveData_.TerrainRelief;

    private void ApplyTerrainReliefSetting()
    {
        terrainReliefs_ = new TerrainReliefTable();
        terrainReliefsLoaded_ = false;
        if (TerrainRenderer == null) return;
        terrainWorld_ = null; // no relief is taken over
        BuildTerrain();
        terrainWorld_ = worldRuntime_.GetWorld();
    }

    /// <summary>The blocks that a still model draws.</summary>
    private List<ushort> StillModelIcons() =>
        [.. kStillModelIcons.Concat(kSignModelIcons).Where(icon => objectModelTable_.Find(ObjectTextureSource.ObjectM, icon) != null)];

    /// <summary>Tells the terrain which moving blocks the models draw.</summary>
    private void ApplyBlockModels()
    {
        if (TerrainRenderer == null) return;
        bool Has(ushort icon) => objectModelTable_.Find(ObjectTextureSource.ObjectM, icon) != null;
        List<ushort> bases = Has(kFanModelIcon) ? [.. kFanModelBases] : [];
        bases.AddRange(kAnimatedModelBases.Where(Has));
        if (bases.Count != 0) TerrainRenderer.SetModelDrawnBases(bases);
        if (Has(BlockTypes.Saw)) TerrainRenderer.SetSawModelBases([.. kSawModelBases]);
    }

    private bool TerrainDrawSecret() => cheatShowSecret_ || phase_ == GamePhase.Editor;

    /// <summary>A copy of a texture with every texel's colour changed.</summary>
    private Texture2D RecoloredTexture(Texture2D source, RecolorTexel recolor)
    {
        var rgba = TerrainSheet.ReadTexels(source);
        for (int i = 0; i < rgba.Length; i += 4) recolor(ref rgba[i], ref rgba[i + 1], ref rgba[i + 2]);
        var copy = new Texture2D(GraphicsDevice, source.Width, source.Height);
        copy.SetData(rgba);
        return copy;
    }

    private delegate void RecolorTexel(ref byte r, ref byte g, ref byte b);

    /// <summary>The enemy Blupis wear other colours: copies of the textures of his model, his faces and the two vehicles they ride.</summary>
    private void BuildEnemyBlupiTextures()
    {
        enemyBlupiTextures_.Clear();
        foreach (var textures in editorStartTextures_) textures.Clear();
        if (!blupiModelIsReal_ || blupiModel_ == null) return;
        void Add(Texture2D? source)
        {
            if (source != null && !enemyBlupiTextures_.ContainsKey(source)) enemyBlupiTextures_[source] = RecoloredTexture(source, EnemyBlupi.Recolor);
        }
        foreach (var part in blupiModel_.Parts) Add(part.Texture);
        foreach (var face in blupiFaces_) Add(face);
        foreach (var (name, vehicle) in blupiVehicles_)
            if (name is "helico" or "tank")
                foreach (var part in vehicle.Parts) Add(part.Texture);
    }
}
