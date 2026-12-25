using System;
using System.Runtime.InteropServices;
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
    // GalaxyEggbertGame's SceneFrame (SceneFrame.hpp): what the 3D world draws this frame, read from the
    // simulation -- which objects show, by which icon or model in which pose, where and turned how. The
    // WorldRenderer draws it (WorldRenderer.hpp); nothing here touches the device's state.

    private const float kPi = 3.14159265358979f;

    private static UvRect Uv(ObjectIconUv uv)
    {
        return new UvRect(uv.U0, uv.V0, uv.U1, uv.V1);
    }

    private static SceneQuad Quad(Vector3 center, Vector2 size, Vector3 right, Vector3 up, UvRect uv, int sourceObject = -1, int sourceIcon = -1)
    {
        SceneQuad quad = new();
        quad.Center = center;
        quad.Size = size;
        quad.Right = right;
        quad.Up = up;
        quad.Uv = uv;
        quad.SourceObject = sourceObject;
        quad.SourceIcon = sourceIcon;
        return quad;
    }

    // Each part's texture: `face` on the face part, else `other(part texture)` (nullptr keeps it).
    private static List<Texture2D?> PartTextures(SkinnedModel model, Texture2D? face, string facePart, Func<Texture2D?, Texture2D?> other) =>
        model.Parts.ConvertAll(part => face != null && part.Name == facePart ? face : other(part.Texture));

    private static List<Texture2D?> PartTextures(SkinnedModel model, Texture2D? face, string facePart) =>
        face == null ? [] : PartTextures(model, face, facePart, _ => null);

    private void BuildSceneFrame(SceneFrame frame, ref bool soulDrawnIn3D)
    {
        frame.Clear();
        frame.World = true;
        sceneEditTarget_ = phase_ == GamePhase.Editor && !worldEditor_.IsBrowsing()
            ? worldEditor_.CurrentEditTarget(worldRuntime_.GetWorld())
            : null;
        frame.Camera.View = camera_.View;
        frame.Camera.Projection = camera_.Projection;
        frame.Camera.Position = camera_.Position;
        frame.Camera.Target = cameraTarget_;
        frame.Camera.FieldOfView = camera_.FieldOfView;
        frame.Camera.AspectRatio = camera_.AspectRatio;

        if (TerrainRenderer != null && assets_.Terrain != null)
        {
            frame.Terrain = true;
            frame.ReliefTarget = cameraTarget_;
            frame.ReliefRadius = terrainReliefRadius_;
            frame.ReliefBudget = terrainReliefWarm_ ? 1 : -1;
            frame.ReportReliefTiming = !terrainReliefWarm_ && Env("GALAXY_TERRAIN_RELIEF_TIMING") != null;
            terrainReliefWarm_ = true;

            if (assets_.Cubes != null)
            {
                AppendSceneCubes(frame);
            }
            // Blupi drawn opaque now, translucent (the drink's Hide, a ghost) over the finished scene.
            bool translucentBlupi = blupi_.GetDrawOpacity(worldRuntime_.GetAnimPhase()) < 1.0f;
            // A spectator's own Blupi is out of the match: not drawn (Q-022).
            bool ownBlupi = !NetSpectating();
            if (!translucentBlupi && ownBlupi)
            {
                AppendSceneBlupi(frame.OpaqueModels);
            }
            if (assets_.Models != null && blupiModelIsReal_ && (blupiVehicles_.Count != 0))
            {
                AppendSceneVehicles(frame);
            }
            if (assets_.Models != null && (objectModels_.Count != 0))
            {
                AppendSceneObjectModels(frame, ref soulDrawnIn3D);
            }
            AppendSceneDecals(frame);
            if (translucentBlupi && ownBlupi)
            {
                AppendSceneBlupi(frame.TranslucentModels);
            }
            // The other players of a network game, in their colours.
            AppendSceneNetPlayers(frame.OpaqueModels, frame.TranslucentModels);
            AppendSceneEditorStarts(frame.EditorStarts);
        }
        AppendSceneBillboards(frame);
        AppendSceneEffects(frame);
#if EFFECTS
        ApplySpriteGi(frame);
#endif
        // These aids are drawn after the world's effects finish: no fog, depth or tone mapping
        // can hide a target. Simulation boxes stay in collision space until this one conversion.
        if (phase_ != GamePhase.Play && phase_ != GamePhase.Pause) return;

        var addBox = (SolidBox b, Color color, bool raw = false) => {
            float ox = raw ? (float)WorldRuntime.kWorldCenterX : 0;
            float oz = raw ? (float)WorldRuntime.kWorldCenterZ : 0;
            frame.AidBoxes.Add(new(new Vector3((b.MinX+b.MaxX)*.5f-ox,(b.MinY+b.MaxY)*.5f-.5f,(b.MinZ+b.MaxZ)*.5f-oz),
                new Vector3(b.MaxX-b.MinX,b.MaxY-b.MinY,b.MaxZ-b.MinZ),color));
        };
        if (cheatChunks_ && TerrainRenderer != null)
            foreach (var box in TerrainRenderer.DiagnosticChunks()) frame.AidBoxes.Add(box);
        if (cheatTrail_)
        {
            Float3[] points = [.. positionTrail_.Points];
            for (int i=1;i<points.Length;++i)
            {
                var a=points[i-1]; var b=points[i];
                int alpha=(int)(220*(PositionTrail.kTicks-points.Length+i+1)/PositionTrail.kTicks);
                frame.AidLines.Add(new(new Vector3(a.X, a.Y - .45f, a.Z), new Vector3(b.X, b.Y - .45f, b.Z),new Color(80,255,180,alpha)));
            }
        }
        if (cheatHitbox_)
        {
            addBox(blupi_.MovementBodyBox(),new Color(255,255,255));
            addBox(InteractionSystem.BlupiContactBox(blupi_.GetX(),blupi_.GetY(),blupi_.GetZ()),new Color(100,190,255));
            foreach (var box in worldRuntime_.SolidBigDecorBoxes()) addBox(box,new Color(150,150,150),true);
        }
        foreach (var obj in worldRuntime_.GetMobileObjects())
        {
            if (!obj.Active) continue;
            var def = GetObjectDefinition(obj.Type);
            if (cheatXray_ && IsXrayTarget(obj))
            {
                var visual = ResolveObjectVisual(obj.Type,(int)obj.Phase,obj.VisualIcon);
                SceneXrayMarker marker = new();
                marker.Center = new Vector3(obj.CurrentX,obj.CurrentY,obj.CurrentZ);
                marker.Color = def.LevelExit ? new Color(255,100,255) :
                def.SemanticKind == ObjectSemanticKind.Collectible ? new Color(255,220,60) : new Color(100,255,160);
                marker.Sheet = visual.TextureSource == ObjectTextureSource.ObjectM ? SceneSheet.ObjectM : SceneSheet.Element;
                marker.Uv = marker.Sheet == SceneSheet.ObjectM ? terrainSheet_.Atlas.GetTileUv(visual.Icon) : Uv(GetElementIconUv(visual.Icon));
                frame.XrayMarkers.Add(marker);
            }
            if (!cheatHitbox_) continue;
            Color color = new(100,255,160);
            if (def.SemanticKind == ObjectSemanticKind.Lift)
            {
                addBox(InteractionSystem.LiftRideBox(obj.CurrentX,obj.CurrentY,obj.CurrentZ),new Color(80,220,255));
                float top = LiftRiderCenterY(obj.CurrentY);
                var deck = CollisionCellBox(obj.CurrentX, obj.CurrentY, obj.CurrentZ) with { MinY = top, MaxY = top };
                addBox(deck,new Color(80,220,255));
                continue;
            }
            if (def.SemanticKind == ObjectSemanticKind.StaticObstacle)
            {
                addBox(CollisionCellBox(obj.CurrentX,obj.CurrentY,obj.CurrentZ),new Color(255,170,70));
                continue;
            }
            if (def.SemanticKind == ObjectSemanticKind.Enemy) color = new Color(255,90,90);
            else if (def.SemanticKind == ObjectSemanticKind.Projectile) color = new Color(255,255,70);
            else if (!def.StandardPickupTouch && !def.LethalDecorContactHazard) continue;
            addBox(InteractionSystem.ObjectContactBox(obj.Type,obj.CurrentX,obj.CurrentY,obj.CurrentZ),color);
        }
        if (cheatXray_)
        {
            var world = worldRuntime_.GetWorld();
            if (xraySecretRevision_ != world.BlockRevision)
            {
                xraySecretBoxes_.Clear();
                for (int z = 0; z < world.BlocksPerAxis; ++z)
                    for (int y = 0; y < world.BlocksPerAxis; ++y)
                    for (int x = 0; x < world.BlocksPerAxis; ++x)
                    if (BlockDefinitionRegistry.Instance.Get(world.GetBlock((ushort)x, (ushort)y, (ushort)z).Type).SecretPassage)
                    xraySecretBoxes_.Add(CollisionCellBox((float)x,(float)y,(float)z));
                xraySecretRevision_ = world.BlockRevision;
            }
            foreach (var box in xraySecretBoxes_) addBox(box,new Color(190,130,255),true);
        }

    }

    private bool CascadesShadowsOn()
    {
        // The sun's shadow map is drawn from High up (effects.shadowMap below).
        return EffectsLevel() >= 3;
    }

    private void AppendSceneEffects(SceneFrame frame)
    {
        // The 3D effects (the Setup's "3D effects"): presentation only, nothing of the game changes.
        var effects = frame.Effects;
        effects.Level = frame.World ? EffectsLevel() : 0;
        effects.Enabled = effects.Level >= 1;
        effects.Occlusion = effects.Surfaces = effects.Smoothing = effects.Level >= 2;
        effects.ShadowMap = effects.PointLights = effects.Glow = effects.Level >= 3;
        effects.Ultra = effects.Level >= 4;
        effects.SteadyShadows = goldenCaptureMode_ || goldenTraceMode_ || autoplay_ != null;
        effects.Capture = effects.SteadyShadows;
        effects.Cascades = cheatCascades_; // the shaders tint only where the shadow map is drawn
        waterBodies_.CopyTo(effects.Water, 0);
        if (!effects.Enabled)
        {
#if EFFECTS
            effectParticles_.Clear();
#endif
            return;
        }
#if EFFECTS
        // The distance haze in the colour of the world's own sky (its background picture's middle).
        effects.FogColor = backgroundHaze_;
        effects.FogStart = 20.0f;
        effects.FogEnd = 140.0f;
        effects.Seconds = (float)(worldRuntime_.GetAnimPhase()) / 60.0f;

        var world = worldRuntime_.GetWorld();
        var objects = worldRuntime_.GetMobileObjects();
        var addShadow = (float x, float feetY, float z, float radius, float darkness, bool model) =>
        {
            if (PlaceShadow(world, x, feetY, z, radius, darkness, model, WorldRuntime.kWorldCenterX, WorldRuntime.kWorldCenterZ) is { } shadow)
            {
                effects.Shadows.Add(shadow.Value);
            }
        };
        // Blupi's, when he is seen.
        if (phase_ != GamePhase.Editor && cameraMode_ == CameraMode.ThirdPersonModel &&
            !(blupiModelIsReal_ && blupi_.IsAnimIconInvisible()))
        {
            addShadow(blupi_.GetX(), blupi_.GetY() - 0.5f, blupi_.GetZ(), 0.34f, 0.55f,
                blupiModelLoaded_ && !BlupiDrawnAsDeathSprite());
        }
        // Every object standing or flying in the world: pickups, enemies, vehicles (not the effects, nor
        // the lifts and crates, solid themselves).
        foreach (var obj in objects)
        {
            if (!obj.Active)
            {
                continue;
            }
            var visual = ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon);
            if (!visual.Visible || visual.RenderMode == ObjectRenderMode.SolidCube ||
                GetObjectDefinition(obj.Type).SemanticKind == ObjectSemanticKind.Effect)
            {
                continue;
            }
            // Drawn as a 3D model, it throws its real shadow when the shadow map is drawn.
            ObjectTextureSource sheet = new();
            int icon = 0;
            bool model = (ObjectSprite(obj) is { } sprite && objectModelTable_.Find(sprite.Sheet, sprite.Icon) != null) ||
                ParkedVehicleModel(obj.Type) != null || EnemyBlupiModelDrawn(obj) ||
                ConveyorLiftModel(obj) != null;
            addShadow(obj.CurrentX, obj.CurrentY - 0.5f, obj.CurrentZ, 0.32f, 0.45f, model);
        }

        // What lights what is near it: explosions and the lightning first, then the nearest lava and
        // the electrodes (SceneShaders.hpp's point lights; at most kMaxLights, the nearest first;
        // SceneEffectsLogic.hpp). High only.
        if (effects.PointLights)
        {
            float t = effects.Seconds;
            List<ScenePointLight> strong = [];
            List<ScenePointLight> weak = [];
            foreach (var obj in objects)
            {
                ParticleKind kind = new();
                if (!obj.Active || !EffectParticleKind(obj.Type, kind) || kind != ParticleKind.Fire ||
                    !ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon).Visible)
                {
                    continue;
                }
                // A blast of several objects (a crate wall) is one light.
                Vector3 at = new(obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ);
                if (NearAnyLight(strong, at, 3.0f))
                {
                    continue;
                }
                strong.Add(new ScenePointLight(at, new Vector3(1.0f, 0.62f, 0.28f) * 0.85f, 4.5f));
            }
            if (TerrainRenderer != null)
            {
                if (TerrainRenderer.BlitzShown())
                {
                    foreach (var cell in TerrainRenderer.BlitzCells())
                    {
                        strong.Add(new ScenePointLight(cell, new Vector3(0.6f, 0.75f, 1.0f) * 1.8f, 6.0f));
                    }
                }
                // The lava: its nearest cells, a light every few blocks, flickering.
                var lava = PickLavaLightCells(TerrainRenderer.LavaCells(), cameraTarget_);
                for (int i = 0; i < lava.Count; ++i)
                {
                    float flicker = 0.85f + 0.15f * MathF.Sin(t * 7.3f + (float)(i + 1) * 1.7f);
                    weak.Add(new ScenePointLight(lava[i] + new Vector3(0.0f, 0.45f, 0.0f),
                        new Vector3(1.0f, 0.42f, 0.1f) * (0.9f * flicker), 3.5f));
                }
            }
            foreach (var cell in electrodeCells_)
            {
                weak.Add(new ScenePointLight(new Vector3(cell.X, cell.Y, cell.Z), new Vector3(0.55f, 0.75f, 1.0f) * 0.9f, 2.5f));
            }
            effects.Lights = SelectSceneLights(cameraTarget_, strong, weak,
                (int)SceneShaders.kMaxLights);
        }

        // The explosions, splashes and sparks: their sprites become particles (EffectParticles.hpp).
        effectParticles_.Advance(worldRuntime_.GetAnimPhase(), cheatFreeze_ && !NetMatchActive());
        foreach (var batch in frame.Billboards)
        {
            var quads = batch.Quads;
            quads.Erase(std.remove_if(quads,
                (SceneQuad quad) =>
            {
                if (quad.SourceObject < 0 ||
                    quad.SourceObject >= (int)objects.Count)
                {
                    return false;
                }
                ParticleKind kind = new();
                if (!EffectParticleKind(objects[(int)quad.SourceObject].Type,
                    kind))
                {
                    return false;
                }
                effectParticles_.Feed(quad.SourceObject, kind, batch.Sheet, quad.Uv, quad.Center);
                return ParticlesReplaceSprite(kind);
            }),
            quads.End());
        }
        AppendSceneMoments();
        var invView = Matrix.Invert(camera_.View);
        // Between two steps (the Setup's frame rate above 60): back along their way by what is left of
        // the step, as the camera and the objects are drawn part way.
        effectParticles_.Append(effects.Particles, invView.Right, invView.Up, particleLag_);
#endif
    }

#if EFFECTS
    // Ultra: the light from around at each billboard and particle (SceneQuad::gi), by cell, cached for
    // the terrain it was found in (ApplySpriteGi).
    private void ApplySpriteGi(SceneFrame frame)
    {
        var settings = frame.Effects.Ultra ? TerrainGiWanted() : null;
        if (settings == null || TerrainRenderer == null)
        {
            return;
        }
        if (spriteGiTerrain_ != TerrainRenderer)
        {
            spriteGiCache_.Clear(); // another terrain (a mission loaded, the terrain rebuilt)
            spriteGiTerrain_ = TerrainRenderer;
        }
        var world = worldRuntime_.GetWorld();
        Vector3 up = new(0.0f, 1.0f, 0.0f);
        var at = (Vector3 p) =>
        {
            // The cell it stands in (blocks are centred on whole numbers; WorldRuntime's centre on X and Z).
            int x = (int)(Std.Lround(p.X)) + WorldRuntime.kWorldCenterX;
            int y = (int)(Std.Lround(p.Y));
            int z = (int)(Std.Lround(p.Z)) + WorldRuntime.kWorldCenterZ;
            ulong key = ((ulong)((ushort)x) << 32u) |
                ((ulong)((ushort)y) << 16u) |
                (ulong)((ushort)z);
            var found = spriteGiCache_.IndexOf(key);
            if (found == spriteGiCache_.End())
            {
                found = spriteGiCache_.Emplace(key, FaceIndirectLight(world, terrainSheet_.Coverage, x, y, z, up, settings.Value)).First;
            }
            return found.Second;
        };
        foreach (var batches in (string[])[&frame.Billboards, &frame.Effects.Particles])
        {
            foreach (var batch in *batches)
            {
                foreach (var quad in batch.Quads)
                {
                    quad.Gi = at(quad.Center);
                }
            }
        }
        foreach (var quad in frame.Marine)
        {
            quad.Gi = at(quad.Center);
        }
    }

    private void AppendSceneMoments()
    {
        // Blupi's and the world's moments as particles (presentation only, read from the state the game
        // already has): dust where he lands and runs, a splash as he goes into water, bubbles from him
        // under it, stars as he teleports, sparks rising from the lava. Pieces of the original sprites:
        // the pollution puff (element 179-186), the plouf splash (object-m 99-102), the blup bubbles
        // (object-m 103-106), the stars (element 152-156).
        var particles = effectParticles_;
        int stepped = particles.Stepped();
        int tick = particles.Tick();
        var element = (int icon) => { return Uv(GetElementIconUv(icon)); };
        bool playing = phase_ == GamePhase.Play;
        bool seen = playing && cameraMode_ == CameraMode.ThirdPersonModel && !blupi_.IsAnimIconInvisible();
        bool ground = blupi_.IsOnGround();
        bool swimming = blupi_.IsNage();
        bool teleporting = blupi_.IsTeleporting();
        Vector3 feet = new(blupi_.GetX(), blupi_.GetY() - 0.5f, blupi_.GetZ());
        if (seen && stepped > 0)
        {
            // Landing after a jump or a fall (not a step), and running on foot.
            if (ground && !momentWasGround_ && momentAirTicks_ >= 12 && !swimming)
            {
                particles.Burst(ParticleKind.Dust, 1, SceneSheet.Element, element(181), feet, 10,
                    new Color(214, 196, 168, 255));
            }
            var anim = blupi_.GetAnimState();
            if (ground && !swimming && anim == BlupiController.AnimState.March)
            {
                int puffs = particles.Crossed(9);
                if (puffs > 0)
                {
                    particles.Burst(ParticleKind.Dust, 2, SceneSheet.Element, element(179 + (tick / 9) % 4), feet,
                        puffs * 2, new Color(214, 196, 168, 200));
                }
            }
            // Into the water: a splash at its top.
            if (swimming && !momentWasSwimming_)
            {
                particles.Burst(ParticleKind.Splash, 3, SceneSheet.ObjectM, terrainSheet_.Atlas.GetTileUv(101),
                    feet + new Vector3(0.0f, 0.4f, 0.0f), 14);
            }
            // Under it: a bubble now and then.
            var world = worldRuntime_.GetWorld();
            Vector3 head = feet + new Vector3(0.0f, 0.8f, 0.0f);
            if (swimming && WaterViewImmersion(world, head.X + WorldRuntime.kWorldCenterX, head.Y,
                head.Z + WorldRuntime.kWorldCenterZ) > 0.9f)
            {
                int bubbles = particles.Crossed(14);
                if (bubbles > 0)
                {
                    particles.Burst(ParticleKind.Bubble, 4, SceneSheet.ObjectM, terrainSheet_.Atlas.GetTileUv(103 + (tick / 14) % 4),
                        head, bubbles);
                }
            }
            // Teleporting: stars bursting out as he goes and as he comes.
            if (teleporting != momentWasTeleporting_)
            {
                particles.Burst(ParticleKind.Flash, 5, SceneSheet.Element, element(152 + tick % 5),
                    feet + new Vector3(0.0f, 0.5f, 0.0f), 24, new Color(255, 250, 220, 255));
            }
        }
        if (stepped > 0)
        {
            momentAirTicks_ = ground ? 0 : momentAirTicks_ + stepped;
            momentWasGround_ = ground;
            momentWasSwimming_ = swimming;
            momentWasTeleporting_ = teleporting;
        }

        // The lava's sparks: from its cells nearest the camera's target, a few a second.
        if (TerrainRenderer != null && stepped > 0)
        {
            int sparks = particles.Crossed(4);
            if (sparks > 0)
            {
                var lava = TerrainRenderer.LavaCells();
                var target = cameraTarget_;
                var far = (Vector3 p) => {
                    float dx = p.X - target.X, dz = p.Z - target.Z, dy = p.Y - target.Y;
                    return dx * dx + dy * dy + dz * dz;
                };
                std.sort(lava, (Vector3 a, Vector3 b) => { return far(a) < far(b); });
                int near = Std.Min(lava.Count, 24);
                for (int k = 0; k < sparks && near > 0; ++k)
                {
                    // A cell among the nearest, picked by the tick (the same every run).
                    int pick = (int)((tick / 4 + k) * 7919) % near;
                    if (far(lava[pick]) > 16.0f * 16.0f)
                    {
                        continue;
                    }
                    particles.Burst(ParticleKind.Ember, 6 + (int)pick, SceneSheet.Element,
                        element(152 + (tick / 4 + k) % 5), lava[pick] + new Vector3(0.0f, 0.45f, 0.0f), 1,
                        new Color(255, 150, 40, 255));
                }
            }
        }
    }
#endif

    private bool SceneEditorSelected(int kind, float rawX, float rawY, float rawZ)
    {
        var target = sceneEditTarget_;
        return target != null && (int)target.Kind == kind && Std.Lround(rawX) == target.X &&
            Std.Lround(rawY) == target.Y && Std.Lround(rawZ) == target.Z;
    }

    private void AppendSceneCubes(SceneFrame frame)
    {
        // The platform lifts and crates (UniformCube objects) on the terrain's sheet, each on its
        // per-instance phase, so the chenille icon formulas of types 47/48 animate.
        foreach (var obj in worldRuntime_.GetMobileObjects())
        {
            var visual = ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon);
            if (!obj.Active || !visual.Visible || visual.RenderMode != ObjectRenderMode.SolidCube)
            {
                continue;
            }
            if (ConveyorLiftModel(obj) != null)
            {
                continue; // drawn as Decor/chenille.rds in the model pass
            }
            Vector3 center = new(obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ);
            var tileUv = terrainSheet_.Atlas.GetTileUv(visual.Icon);
            var addBox = (Vector3 boxCenter, Vector3 size, BoxFaces faces) => {
                frame.Cubes.Add(new SceneCube(boxCenter, size, faces));
            };
            var allFaces = (UvRect uv) => {
                return BoxFaces.All(uv);
            };
            if (obj.Type == ObjectType.ObjectType1 &&
                ChooseLiftDrawPath(visual.Icon, false) == LiftDrawPath.BarAndStem)
            {
                // The lift tile 29's bar and stem, not a cube of its mostly transparent tile.
                float du = tileUv.U1 - tileUv.U0;
                float dv = tileUv.V1 - tileUv.V0;
                foreach (var part in LiftVisualParts)
                {
                    addBox(center + new Vector3(0.0f, part.CenterYOffset, 0.0f), new Vector3(part.Width, part.Height, part.Width),
                        allFaces(new UvRect(tileUv.U0 + part.U0 * du, tileUv.V0 + part.V0 * dv,
                        tileUv.U0 + part.U1 * du, tileUv.V0 + part.V1 * dv)));
                }
                continue;
            }
            // A lift wearing any other tile (and any other cube object) is that tile's cube moving: a
            // directional tile with the faces the terrain gives it.
            var definition = BlockDefinitionRegistry.Instance.Get((ushort)visual.Icon);
            if (obj.Type == ObjectType.ObjectType1 &&
                definition.RenderMode == BlockRenderMode.DirectionalCube)
            {
                BoxFaces faces = new();
                ConfigureDirectionalCubeFaces(visual.Icon, tileUv, terrainSheet_.Atlas.GetTileUv(107), ref faces);
                addBox(center, new Vector3(1.0f), faces);
                continue;
            }
            addBox(center, new Vector3(1.0f), allFaces(tileUv));
        }
        // The crates blown away (InteractionSystem::ByeByePiece, BD-0049): each its cube, spinning
        // about the view axis where it flies.
        foreach (var piece in interaction_.ByeByePieces())
        {
            if (piece.Helicopter || piece.FanIcon >= 0)
            {
                continue;
            }
            var visual = ResolveObjectVisual(piece.Look.Type, (int)piece.Look.Phase,
                piece.Look.VisualIcon);
            if (!visual.Visible || visual.RenderMode != ObjectRenderMode.SolidCube)
            {
                continue;
            }
            SceneCubePiece cube = new();
            cube.World = Matrix.CreateRotationZ(-piece.RotationDegrees * 3.14159265f / 180.0f) *
                Matrix.CreateTranslation(piece.X, ObjectVisualCenterY(piece.Y), piece.Z);
            cube.Uv = terrainSheet_.Atlas.GetTileUv(visual.Icon);
            frame.CubePieces.Add(cube);
        }
    }

    private void AppendSceneBlupi(List<SceneModel> models)
    {
        // His real model (or the placeholder) in third person only. Hidden during the death-lock's
        // life-loss Voyage, on the frame tables' invisible frames, and drawn as his sprite where the
        // original's death is a sprite. A frame drawn before the first Play tick has no clip yet.
        if (phase_ == GamePhase.Editor || cameraMode_ != CameraMode.ThirdPersonModel ||
            !blupiModelLoaded_ || assets_.Models == null || !blupiModel_!.Clips.ContainsKey(blupiActiveClipName_) ||
            (blupiModelIsReal_ && blupi_.IsAnimIconInvisible()) || BlupiDrawnAsDeathSprite())
        {
            return;
        }
        const float kCharredShade = 0.07f; // the sprites' soot black
        // Charred (Clear1, Clear3: CharredBlupi.hpp), shrunk toward his feet as the frame crumbles and
        // spread out as the heap of ash. Glued (BlupiGlueModel()): flattened and spread under the glue
        // model, the dark green puddle of the sprites (168-171).
        var charred = BlupiCharredShape();
        bool gluePuddle = BlupiGlueModel() != null;
        if (gluePuddle)
        {
            charred = new CharredShape(true, 0.06f, 1.5f, false);
        }
        // The drink's Hide (Decor.cpp:828-838, OR-0016): his own clips at 30 % opacity, flashing to
        // full every other pair of ticks once the gauge is down to 25; not depth-written.
        float alpha = blupi_.GetDrawOpacity(worldRuntime_.GetAnimPhase());
        SceneModel body = new();
        body.Model = blupiModel_;
        body.Clip = blupiActiveClipName_;
        body.Seconds = blupiClipTimeSeconds_;
        body.World = BlupiModelWorld(charred);
        body.Alpha = alpha;
        body.Translucent = alpha < 1.0f;
        if (charred.Charred)
        {
            // Burnt black: soot, no sheen; glued, the puddle's dark green.
            body.Tinted = true;
            body.Tint = gluePuddle ? new Vector3(0.20f, 0.32f, 0.03f) : new Vector3(kCharredShade, kCharredShade, kCharredShade);
        }
        body.PartTextures = PartTextures(blupiModel_, BlupiFaceTexture(), blupiFacePart_);
        int team = NetTeam();
        if (team != 0 && blupiModelIsReal_)
        {
            // His team's colour in a network game (SB2's coloured Blupi channels, decor.cpp:211-224).
            Texture2D? face = BlupiFaceTexture();
            body.PartTextures.Clear();
            foreach (var part in blupiModel_.Parts)
                body.PartTextures.Add(TeamTexture(team, face != null && part.Name == blupiFacePart_ ? face : part.Texture));
        }
        models.Add(body);

        // The vehicle he rides in this clip (helicopter, jeep, tank, overcraft, skateboard): its own
        // model, built from the same Ray Dream frames in the same space, so it takes his transform and
        // clip time.
        foreach (var (vehicleName, vehicle) in blupiVehicles_)
        {
            if (!vehicle.Clips.ContainsKey(blupiActiveClipName_))
            {
                continue;
            }
            SceneModel ride = new();
            ride.Model = vehicle;
            ride.Clip = blupiActiveClipName_;
            ride.Seconds = blupiClipTimeSeconds_;
            ride.World = models[^1].World;
            ride.Alpha = alpha;
            ride.Translucent = alpha < 1.0f;
            models.Add(ride);
        }

        // The Hide's fading ghosts behind him.
        foreach (var ghost in hideGhosts_)
        {
            if (!blupiModel_!.Clips.ContainsKey(ghost.Clip))
            {
                continue;
            }
            SceneModel echo = new();
            echo.Model = blupiModel_;
            echo.Clip = ghost.Clip;
            echo.Seconds = ghost.ClipSeconds;
            echo.World = ghost.World;
            echo.Alpha = Std.Max(0.0f, (20.0f - ghost.AgeTicks) * 0.3f / 20.0f);
            echo.Translucent = true;
            echo.PartTextures = PartTextures(blupiModel_, ghost.Face, blupiFacePart_);
            models.Add(echo);
        }
    }

    private void AppendSceneVehicles(SceneFrame frame)
    {
        // Parked vehicles: a helicopter, jeep, skateboard, tank or overcraft pickup is its real model
        // in the first frame of its standing clip instead of its element.png billboard, in both camera
        // modes, standing on its cell's floor, facing +X as the sprites face right.
        const float kHalfPi = 1.57079632679f;
        const float kSkateLift = 0.45f; // the upright board hangs this far above the floor, tuned by eye
        var models = frame.OpaqueModels;
        frame.VehiclePassStart = (int)models.Count;
        foreach (var obj in worldRuntime_.GetMobileObjects())
        {
            if (!obj.Active || ParkedVehicleModel(obj.Type) is not { } parked ||
                !ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon).Visible)
            {
                continue;
            }
            // The parked skateboard of the original (table_skate, element icons 129-135) hangs upright,
            // its long axis up, a little above the floor, and turns about that axis, 30 degrees an
            // icon (Decor.cpp:8339; OR-0083).
            float skateSpin = 0.0f;
            float skateLift = 0.0f;
            float skateStand = 0.0f;
            if (obj.Type == ObjectType.ObjectType24)
            {
                int skateIcon = GetObjIcon(obj.Type, (int)obj.Phase);
                skateSpin = (float)(skateIcon - 132) * (30.0f * 3.14159265f / 180.0f);
                skateStand = kHalfPi;
                skateLift = kSkateLift;
            }
            SceneModel model = new();
            model.Model = parked.Model;
            model.Clip = parked.Clip;
            model.Seconds = 0.0;
            model.Loop = false;
            // Facing +X, turned in the editor a quarter at a time (OR-0071).
            model.World = Matrix.CreateScale(kRealModelScale) * Matrix.CreateRotationX(skateStand) *
                Matrix.CreateRotationY(skateSpin) *
                Matrix.CreateRotationY(kHalfPi * (float)(
                1 + CellObjectQuarterTurns(obj.PosStartX, obj.PosStartY,
                obj.PosStartZ))) *
                Matrix.CreateTranslation(obj.CurrentX, obj.CurrentY - 0.5f + skateLift, obj.CurrentZ);
            model.EditorSelected = SceneEditorSelected((int)WorldEditor.EditTarget.EditKind.Object,
                obj.PosStartX + WorldRuntime.kWorldCenterX, obj.PosStartY,
                obj.PosStartZ + WorldRuntime.kWorldCenterZ);
            models.Add(model);
        }
        AppendSceneEnemyBlupis(models);
        // The lost helicopter flying away (ByeByeHelico, BD-0049): its parked model, turned about its
        // middle as the original's picture spins.
        var helicopter = ParkedVehicleModel(ObjectType.ObjectType13);
        foreach (var piece in interaction_.ByeByePieces())
        {
            if (!piece.Helicopter || helicopter == null)
            {
                continue;
            }
            SceneModel model = new();
            model.Model = helicopter.Value.Model;
            model.Clip = helicopter.Value.Clip;
            model.Seconds = 0.0;
            model.Loop = false;
            model.World = Matrix.CreateScale(kRealModelScale) * Matrix.CreateRotationY(kHalfPi) *
                Matrix.CreateTranslation(0.0f, -0.5f, 0.0f) *
                Matrix.CreateRotationZ(-piece.RotationDegrees * 3.14159265f / 180.0f) *
                Matrix.CreateTranslation(piece.X, piece.Y, piece.Z);
            models.Add(model);
        }
    }

    private void AppendSceneEnemyBlupis(List<SceneModel> models)
    {
        // OR-0063 (EnemyBlupi.hpp): his model and his helicopter or tank in the clip and frame the
        // original's icon shows, the textures turned green and blue as blupi1.png's, facing along the
        // patrol. A turn swings his front past the camera, as the sprites turn through their viewer.
        var cameraPosition = Matrix.Invert(camera_.View).Translation;
        Texture2D? recolored(Texture2D? texture) =>
            texture != null && enemyBlupiTextures_.TryGetValue(texture, out var other) ? other : texture;
        foreach (var obj in worldRuntime_.GetMobileObjects())
        {
            if (!obj.Active || !EnemyBlupiModelDrawn(obj) ||
                !ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon).Visible)
            {
                continue;
            }
            bool tank = obj.Type == ObjectType.ObjectType33;
            var pose = EnemyBlupi.Resolve(tank, obj.PatrolStep, obj.PatrolTime);
            string clip = pose.Clip;
            if (!blupiModel_!.Clips.ContainsKey(clip))
            {
                continue;
            }
            // Facing posStart (yaw0) and posEnd (yaw0 + pi); a model's +Z turned by a yaw a points along
            // (sin a, cos a). Standing still (posStart = posEnd) he faces +X, the sprites' right.
            float dx = obj.PosEndX - obj.PosStartX;
            float dz = obj.PosEndZ - obj.PosStartZ;
            bool still = dx == 0.0f && dz == 0.0f;
            float yawStart = still ? -kPi * 0.5f : MathF.Atan2(-dx, -dz);
            float towardEnd = still ? 1.0f : pose.TowardEnd;
            // The side the turn swings through: the one facing the camera half way.
            float toCameraX = cameraPosition.X - obj.CurrentX;
            float toCameraZ = cameraPosition.Z - obj.CurrentZ;
            float midLeft = yawStart + kPi * 0.5f;
            float side = MathF.Sin(midLeft) * toCameraX + MathF.Cos(midLeft) * toCameraZ >= 0.0f ? 1.0f : -1.0f;
            float yaw = yawStart + side * kPi * towardEnd;
            float seconds = pose.ClipTicks / 20.0f;
            var world = Matrix.CreateScale(kRealModelScale) * Matrix.CreateRotationY(yaw) *
                Matrix.CreateTranslation(obj.CurrentX, obj.CurrentY - 0.5f, obj.CurrentZ);
            Texture2D? face = null;
            if (blupiClipFaces_.TryGetValue(clip, out var faces) && faces.Count != 0)
            {
                int index = faces[(int)((ulong)(seconds * blupiFaceRate_) % (ulong)faces.Count)];
                if (index >= 0 && index < blupiFaces_.Count) face = recolored(blupiFaces_[index]);
            }
            SceneModel body = new();
            body.Model = blupiModel_;
            body.Clip = clip;
            body.Seconds = seconds;
            body.World = world;
            body.PartTextures = PartTextures(blupiModel_, face, blupiFacePart_, recolored);
            models.Add(body);
            foreach (var (vehicleName, vehicle) in blupiVehicles_)
            {
                if (!vehicle.Clips.ContainsKey(clip))
                {
                    continue;
                }
                SceneModel ride = new();
                ride.Model = vehicle;
                ride.Clip = clip;
                ride.Seconds = seconds;
                ride.World = world;
                ride.PartTextures = PartTextures(vehicle, null, blupiFacePart_, recolored);
                models.Add(ride);
            }
        }
    }

    private void AppendSceneObjectModels(SceneFrame frame, ref bool soulDrawnIn3D)
    {
        // Objects with a converted 3D model (objectModelTable_, plan.md Phase 7B): drawn where their
        // billboard would be (skipped in the billboard passes), posed at their icon's frame, turned by
        // its yaw and flipped as the icon is (left-right or upside down, about the sprite's centre
        // line: ObjectModelTable.kFlipShift). A model is in blocks with its sprite's view toward +Z, as the parked
        // vehicles are. BigDecor cells with a model stand on their cell's floor at the original's
        // size: an explo.png icon is 64, 128 or 144 game pixels (icons.txt), drawn 1:1 in the original
        // (Pixmap.cpp), where the billboard is 1 block.
        const float kDegrees = 3.14159265358979f / 180.0f;
        frame.ObjectModelPass = true;
        var models = frame.ObjectModels;
        // The signs drawn this frame whose painted face is a decal (drawn after the models), the
        // electrodes and dynamite with painted sparks.
        var decalCells = signDecalCells_;
        decalCells.Clear();
        electrodeCells_.Clear();
        dynamiteSparkCells_.Clear();
        bool tintModelCell = false;
        var drawModel = (ObjectModelPose pose, float x, float y, float z, float turnRadians = 0.0f, float rollRadians = 0.0f, float depthScale = 1.0f, bool boothFrontOnly = false, float topScale = 1.0f) =>
        {
            var index = (int)pose.Model;
            SceneModel model = new();
            model.Model = objectModels_[index];
            model.Clip = "Frames";
            model.Seconds = pose.Seconds;
            model.Loop = false;
            // Models out of view are not drawn (objectModelRadii_): each one's sphere, its reach widened
            // by its depth scale and sprite offset, a block's margin for its animation.
            if (modelCulling_ && index < objectModelRadii_.Count)
            {
                model.CullRadius = objectModelRadii_[index] * Std.Max(1.0f, MathF.Abs(depthScale)) +
                    (float)(Std.Abs(pose.OffsetX) + Std.Abs(pose.OffsetY)) / 64.0f + 1.0f;
                model.CullCenter = new Vector3(x, y, z);
            }
            // Mirroring turns the triangles' winding around (a negative depth scale too).
            model.Cull = (pose.Mirror != 0) != (depthScale < 0.0f) ? SceneCull.Clockwise : SceneCull.CounterClockwise;
            model.World =
                Matrix.CreateRotationY(pose.YawDegrees * kDegrees) *
                Matrix.CreateScale(pose.Mirror == 1 ? -1.0f : 1.0f, pose.Mirror == 2 ? -1.0f : 1.0f, 1.0f) *
                Matrix.CreateTranslation((pose.Mirror == 1 ? -ObjectModelTable.kFlipShift : 0.0f) + (float)pose.OffsetX / 64.0f,
                (pose.Mirror == 2 ? ObjectModelTable.kFlipShift : 0.0f) - (float)pose.OffsetY / 64.0f,
                0.0f) *
                Matrix.CreateScale(1.0f, 1.0f, depthScale) *
            // Scaled about the cell's top (the drip's smallest drops, DripShrink).
                Matrix.CreateTranslation(0.0f, -0.5f, 0.0f) * Matrix.CreateScale(topScale) *
                Matrix.CreateTranslation(0.0f, 0.5f, 0.0f) * Matrix.CreateRotationZ(rollRadians) *
                Matrix.CreateRotationY(turnRadians) * Matrix.CreateTranslation(x, y, z);
            model.SawSeconds = pose.Seconds;
            model.BoothFrontOnly = boothFrontOnly;
            model.EditorSelected = tintModelCell;
            model.Counted = true;
#if EFFECTS
            if (index < objectPartMaterials_.Count && (objectPartMaterials_[index].Count != 0))
            {
                model.PartMaterials = objectPartMaterials_[index];
            }
#endif
            models.Add(model);
            return models[^1];
        };
        // The clay bridge: its row of lumps across the whole cell (BlockModels.hpp).
        var drawBridgeRows = (ObjectModelPose pose, float x, float y, float z) =>
        {
            for (int row = 0; row < kBridgeRows; ++row)
            {
                var placement = BridgeRowPlacement(row);
                drawModel(pose, x, y, z + placement.Dz, placement.Yaw);
            }
        };
        foreach (var obj in worldRuntime_.GetMobileObjects())
        {
            tintModelCell = SceneEditorSelected((int)WorldEditor.EditTarget.EditKind.Object,
                obj.PosStartX + WorldRuntime.kWorldCenterX, obj.PosStartY,
                obj.PosStartZ + WorldRuntime.kWorldCenterZ);
            var sprite = ObjectSprite(obj);
            var sheet = sprite?.Sheet ?? default;
            int icon = sprite?.Icon ?? 0;
            // A network game's bombs each in its team's colour (SB2 draws them on channel 2 and
            // CHBLUPI1-3, decmove.cpp:747-765): the yellow one turned orange, blue or green. Alone
            // 201-203 stay Mobile Eggbert's blupi1.png ones.
            int typeNumber = (int)obj.Type;
            int teamBomb = NetMatchActive() && typeNumber >= 201 && typeNumber <= 203 ? typeNumber - 200 : 0;
            if (teamBomb != 0 && sheet == ObjectTextureSource.Blupi1) sheet = ObjectTextureSource.Blupi;
            var pose = sprite != null ? objectModelTable_.Find(sheet, icon) : null;
            if (pose != null && sheet == ObjectTextureSource.ObjectM && IsClayBridgeIcon(icon))
            {
                // ObjectType52 writes every visible frame to the grid, including 367-372. Its terrain
                // model now owns the drawing (also for the static gallery).
                if (TerrainRenderer == null)
                    drawBridgeRows(pose, obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ);
            }
            else if (ConveyorLiftModel(obj) is { } conveyor)
            {
                // The conveyor lift (47/48): its tread on the frame table_chenille(i) shows, stretched
                // across the cell as the terrain conveyor (ModelDepthScale); the plain lift (1) its round
                // platform on a funnel and stem, as modelled.
                bool plainLift = obj.Type == ObjectType.ObjectType1;
                float depth = plainLift ? 1.0f : ModelDepthScale(311);
                drawModel(conveyor, obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ,
                    0.0f, 0.0f, depth);
                if (!plainLift)
                {
                    // The belt on both sides (BlockModels.hpp ModelMirroredInDepth).
                    drawModel(conveyor, obj.CurrentX, ObjectVisualCenterY(obj.CurrentY),
                        obj.CurrentZ, 0.0f, 0.0f, -depth);
                }
            }
            else if (pose != null)
            {
                // A sprite only faces left or right, along X, by its travel along X. One patrolling
                // mainly along Z is turned from that facing to its real one.
                float dx = obj.PosEndX - obj.PosStartX;
                float dz = obj.PosEndZ - obj.PosStartZ;
                float turn = 0.0f;
                if (MathF.Abs(dz) > MathF.Abs(dx))
                {
                    float spriteFacing = obj.PosStartX > obj.PosEndX ? 3.14159265f : 0.0f;
                    turn = MathF.Atan2(-dz, dx) - spriteFacing;
                }
                // A still object turned in the editor (OR-0071: its cell's quarter turns).
                if (dx == 0.0f && dz == 0.0f && obj.PosStartY == obj.PosEndY)
                {
                    turn += 1.57079632f *
                        (float)(CellObjectQuarterTurns(obj.PosStartX, obj.PosStartY, obj.PosStartZ));
                }
                var drawn = drawModel(pose, obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ, turn);
                if (teamBomb != 0 && drawn.Model != null)
                {
                    drawn.PartTextures.Clear();
                    foreach (var part in drawn.Model.Parts) drawn.PartTextures.Add(TeamTexture(teamBomb, part.Texture));
                }
                if (obj.Type == ObjectType.ObjectType56 && dynamiteSparks_.ContainsKey((ushort)icon))
                {
                    // Centre of the terminal ring in the shipped dynamite_rd_6e6e00 mesh at Frames=0
                    // (model space). Anchor the star to the fuse, so orbiting the camera or turning the
                    // object cannot detach it.
                    var tip = Vector3.Transform(new Vector3(0.22986f, -0.38538f, 0.51735f),
                        Matrix.CreateRotationY(turn));
                    dynamiteSparkCells_.Add(new((ushort)icon, obj.CurrentX + tip.X,
                        ObjectVisualCenterY(obj.CurrentY) + tip.Y,
                        obj.CurrentZ + tip.Z, 0.0f));
                }
            }
        }
        // The pieces flying away with a model (BD-0049): enemies, the invert potion, a fan, spinning
        // about the view axis as the original's picture does.
        tintModelCell = false;
        foreach (var piece in interaction_.ByeByePieces())
        {
            float spin = -piece.RotationDegrees * kDegrees;
            if (piece.Helicopter)
            {
                continue; // the parked vehicles' pass
            }
            if (piece.FanIcon >= 0)
            {
                if (objectModelTable_.Find(ObjectTextureSource.ObjectM, kFanModelIcon) is { } fan)
                {
                    drawModel(fan, piece.X, piece.Y, piece.Z, 0.0f,
                        FanModelRoll((ushort)piece.FanIcon) + spin);
                }
                continue;
            }
            if (ObjectSprite(piece.Look) is { } look && objectModelTable_.Find(look.Sheet, look.Icon) is { } pose)
            {
                    drawModel(pose, piece.X, ObjectVisualCenterY(piece.Y), piece.Z, 0.0f, spin);
            }
        }
        // The Clear2 death's soul (OR-0047): element 230-241 as Blupi/blupi-ange.rd4, the turn its
        // icons show, rising 300 px from where he died (Decor::BlupiDead, VoyageDraw), half transparent
        // as the sheet's sprite (alpha 127).
        if (interaction_.VoyageActive() && interaction_.VoyageIsSoul())
        {
            if (objectModelTable_.Find(ObjectTextureSource.Element, interaction_.VoyageIconId()) is { } pose)
            {
                const float kSoulRise = 300.0f / 64.0f;
                var soul = drawModel(pose, interaction_.VoyageWorldAnchorX(),
                    interaction_.VoyageWorldAnchorY() + interaction_.VoyageProgress() * kSoulRise,
                    interaction_.VoyageWorldAnchorZ());
                soul.Alpha = 0.5f;
                soul.Translucent = true;
                soulDrawnIn3D = true;
            }
        }
        // The glue death (element 168-171; Q-006): Blupi/glu.rd4's struggling pose, its yellow made the
        // sprites' green at conversion (texrecolour), turned the way he faces, its icon's centre 30 px
        // over his feet; his own model lies flattened under it as the puddle (BlupiGlueModel()).
        if (BlupiGlueModel() is { } glued)
        {
            drawModel(glued, blupi_.GetX(), blupi_.GetY() - 0.5f + 30.0f / 64.0f, blupi_.GetZ(), kPi - blupi_.GetYaw());
            glueStrandsPending_ = true;
        }
        // The terrain's model cells: fans, saws, animated tiles, pillars, lattices, bars, signs,
        // teleporters, the clay bridge.
        if (TerrainRenderer != null)
        {
            foreach (var cell in TerrainRenderer.ModelCells())
            {
                tintModelCell = SceneEditorSelected((int)WorldEditor.EditTarget.EditKind.Block,
                    cell.X + WorldRuntime.kWorldCenterX, cell.Y,
                    cell.Z + WorldRuntime.kWorldCenterZ);
                bool saw = kSawModelBases.Contains(cell.Base);
                if (saw)
                {
                    // Independent blade in its own cell; openSide carries its axis.
                    int icon = BlockDefinitionRegistry.Instance.ResolveAnimationIconAt(
                        cell.Base, worldRuntime_.GetAnimPhase(), (int)(Std.Lround(cell.X)),
                        (int)(Std.Lround(cell.Y)), (int)(Std.Lround(cell.Z)));
                    if (icon >= 0)
                    {
                        if (objectModelTable_.Find(ObjectTextureSource.ObjectM, (ushort)icon) is { } saws)
                        {
                            drawModel(saws, cell.X, cell.Y + kSawModelYOffset, cell.Z,
                                FrontModelYaw(cell.OpenSide) +
                                1.57079632f * (float)(CellObjectQuarterTurns(cell.X, cell.Y, cell.Z)));
                        }
                    }
                    continue;
                }
                if (kAnimatedModelBases.Contains(cell.Base))
                {
                    // An animated tile as its scene's model, on the tile's frame (gone: none).
                    int icon = BlockDefinitionRegistry.Instance.ResolveAnimationIconAt(
                        cell.Base, worldRuntime_.GetAnimPhase(), (int)(Std.Lround(cell.X)),
                        (int)(Std.Lround(cell.Y)), (int)(Std.Lround(cell.Z)));
                    if (icon >= 0)
                    {
                        var shrink = DripShrink(icon);
                        if (objectModelTable_.Find(ObjectTextureSource.ObjectM, shrink.ModelIcon) is { } drip)
                        {
                            drawModel(drip, cell.X, cell.Y, cell.Z, 0.0f, 0.0f, 1.0f, false, shrink.Scale);
                        }
                    }
                    continue;
                }
                if (!kFanModelBases.Contains(cell.Base))
                {
                    // A still icon drawn as its model (a pillar), or a lattice of its frame. The spring
                    // bounces through its frames (BlockModels.hpp SpringFrameIcon).
                    ushort shown =
                        cell.Base == BlockTypes.Spring
                        ? SpringFrameIcon(
                        worldRuntime_.GetAnimPhase(),
                        (int)(Std.Lround(cell.X)) + WorldRuntime.kWorldCenterX,
                        (int)(Std.Lround(cell.Z)) + WorldRuntime.kWorldCenterZ)
                        : cell.Base;
                    if (objectModelTable_.Find(ObjectTextureSource.ObjectM, shown) is { } still)
                    {
                        if (kLatticeModelIcons.Contains(cell.Base))
                        {
                            foreach (var side in kLatticeSides)
                            {
                                if ((cell.SameSides & side.Bit) == 0)
                                {
                                    drawModel(still, cell.X + side.Dx, cell.Y, cell.Z + side.Dz, side.Yaw);
                                }
                            }
                        }
                        else if (kRowModelIcons.Contains(cell.Base))
                        {
                            // A bar is two pipes along its row, one under each of Blupi's hands
                            // (BarRows.hpp); the model runs along X, turned where the row runs along Z.
                            bool alongZ =
                                ClassifyBarRow((cell.SameSides & 3) != 0, (cell.SameSides & 12) != 0) ==
                                BarRow.AlongZ;
                            foreach (float side in (float[])[-1.0f, 1.0f])
                            {
                                float offset = side * kBarPipeOffset;
                                drawModel(still, cell.X + (alongZ ? offset : 0.0f), cell.Y,
                                    cell.Z + (alongZ ? 0.0f : offset), alongZ ? 1.57079632f : 0.0f);
                            }
                        }
                        else if (kFrontModelIcons.Contains(cell.Base) ||
                            IsSignModelIcon(cell.Base))
                        {
                            // Turned in the editor a quarter at a time from the side it faces by itself
                            // (OR-0071), its turns kept as an object's (metadata type 5): the plate-rotation
                            // bit the hub generators set on signs facing X must not turn the model too.
                            float frontYaw =
                                FrontModelYaw(cell.OpenSide) +
                                1.57079632f * (float)(CellObjectQuarterTurns(cell.X, cell.Y, cell.Z));
                            drawModel(still, cell.X, cell.Y, cell.Z, frontYaw);
                            if (IsTeleporterIcon(cell.Base))
                            {
                                // The letter plate and lights on its other three sides too
                                // (BlockModels.hpp IsTeleporterIcon, OR-0056).
                                for (int quarter = 1; quarter < 4; ++quarter)
                                {
                                    float yaw = frontYaw + 1.57079632f * (float)quarter;
                                    float output =
                                        kBoothSideOffsets[(int)quarter];
                                    drawModel(still, cell.X + output * MathF.Sin(yaw), cell.Y, cell.Z + output * MathF.Cos(yaw),
                                        yaw, 0.0f, 1.0f, /*boothFrontOnly=*/true);
                                }
                            }
                            if (signDecals_.ContainsKey(cell.Base))
                            {
                                decalCells.Add(new(cell.Base, cell.X, cell.Y, cell.Z, frontYaw));
                            }
                        }
                        else if (IsClayBridgeIcon(cell.Base))
                        {
                            drawBridgeRows(still, cell.X, cell.Y, cell.Z);
                        }
                        else
                        {
                            if (IsElectrodeIcon(cell.Base) && electrodeSparks_.ContainsKey(cell.Base))
                            {
                                electrodeCells_.Add(new(cell.Base, cell.X, cell.Y, cell.Z, 0.0f));
                            }
                            drawModel(still, cell.X, cell.Y, cell.Z, 0.0f, 0.0f,
                                ModelDepthScale(cell.Base));
                            if (ModelMirroredInDepth(cell.Base))
                            {
                                drawModel(still, cell.X, cell.Y, cell.Z, 0.0f, 0.0f,
                                    -ModelDepthScale(cell.Base));
                            }
                        }
                    }
                    continue;
                }
                int frameIcon =
                    BlockDefinitionRegistry.Instance.ResolveAnimationIcon(cell.Base, worldRuntime_.GetAnimPhase()) - (int)cell.Base;
                var pose = objectModelTable_.Find(
                    ObjectTextureSource.ObjectM, kFanModelIcon + Std.Max(0, frameIcon));
                if (pose != null)
                {
                    // A turned side fan blows along Z (M3D-0005): -X turned to -Z is -90 degrees.
                    drawModel(pose, cell.X, cell.Y, cell.Z, cell.OpenSide == 0 ? -1.57079632f : 0.0f,
                        FanModelRoll(cell.Base));
                }
            }
        }
        foreach (var cell in bigDecorCells_)
        {
            tintModelCell = SceneEditorSelected((int)WorldEditor.EditTarget.EditKind.BigDecor,
                cell.WorldX + WorldRuntime.kWorldCenterX, cell.WorldY,
                cell.WorldZ + WorldRuntime.kWorldCenterZ);
            var pose = objectModelTable_.Find(ObjectTextureSource.Explo, cell.Icon);
            if (pose != null)
            {
                float halfBlocks = (float)(pose.IconPixels > 0 ? pose.IconPixels : 128) / 128.0f;
                drawModel(pose, cell.WorldX, cell.WorldY - 0.5f + halfBlocks, cell.WorldZ,
                    1.57079632f * (float)(CellObjectQuarterTurns(cell.WorldX, cell.WorldY, cell.WorldZ)));
            }
        }
    }

    private void AppendSceneDecals(SceneFrame frame)
    {
        // The signs' painted faces (MR-0006): each decal on the sign's front and, mirrored so it reads
        // the right way round, on its back, a hair off the faces.
        if ((signDecals_.Count != 0) && TerrainRenderer != null)
        {
            frame.SignDecalPass = true;
            foreach (var cell in signDecalCells_)
            {
                if (!signDecals_.TryGetValue(cell.Icon, out var decal)) continue;
                float c = MathF.Cos(cell.Yaw), s = MathF.Sin(cell.Yaw);
                // Model (x, y, z) to the world: CreateRotationY(yaw), then the cell.
                var toWorld = (float x, float y, float z) => {
                    return new Vector3(cell.X + x * c + z * s, cell.Y + y, cell.Z - x * s + z * c);
                };
                float midX = (decal.Left + decal.Right) * 0.5f;
                float midY = (decal.Top + decal.Bottom) * 0.5f;
                Vector2 size = new(decal.Right - decal.Left, decal.Top - decal.Bottom);
                const float kLift = 0.004f;
                Vector3 right = new(c, 0.0f, -s);
                Vector3 up = new(0.0f, 1.0f, 0.0f);
                SceneDecal sceneDecal = new();
                sceneDecal.Texture = decal.Texture;
                sceneDecal.Quads.Add(Quad(toWorld(midX, midY, decal.Depth + kLift), size, right, up,
                    new UvRect(0.0f, 0.0f, 1.0f, 1.0f)));
                sceneDecal.Quads.Add(Quad(toWorld(-midX, midY, -decal.Depth - kLift), size, new Vector3(-c, 0.0f, s),
                    up, new UvRect(0.0f, 0.0f, 1.0f, 1.0f)));
                frame.SignDecals.Add(sceneDecal);
            }
        }

        // The glue death's strands (owner 2026-11-04, Q-006): the painted strands from his hands to the
        // puddle and its peaks, as thin tubes in the glue model's plane (GlueStrands.hpp), in their green
        // from element.png, turned and placed as the glue model is.
        if (glueStrandsPending_ && assets_.Element != null)
        {
            glueStrandsPending_ = false;
            int glueFrame = Std.Clamp(blupi_.GetRawAnimIcon() - 168, 0, 3);
            var iconUv = GetElementIconUv(168 + glueFrame);
            var texel = kGlueTexel[(int)glueFrame];
            Vector2 uv = new(iconUv.U0 + texel[0] * (iconUv.U1 - iconUv.U0), iconUv.V0 + texel[1] * (iconUv.V1 - iconUv.V0));
            float turn = kPi - blupi_.GetYaw();
            float c = MathF.Cos(turn), s = MathF.Sin(turn);
            Vector3 origin = new(blupi_.GetX(), blupi_.GetY() - 0.5f + 30.0f / 64.0f, blupi_.GetZ());
            var mesh = MakeTexturedMeshBuilder();
            AppendPolylineTubes(
                mesh, kGluePoints, kGluePolylines,
                kGlueFrames[(int)glueFrame], uv, new Vector3(0.0f, 1.0f, 0.0f),
                (Vector3 p) => { return new Vector3(origin.X + p.X * c + p.Z * s, origin.Y + p.Y, origin.Z - p.X * s + p.Z * c); });
            frame.GlueStrands = mesh.Mesh;
        }

        // Painted sparks facing the camera over their models (Q-005).
        if ((electrodeCells_.Count != 0) || (dynamiteSparkCells_.Count != 0))
        {
            var invView = Matrix.Invert(camera_.View);
            var right = invView.Right;
            var up = invView.Up;
            var addSparks = (List<SceneDecal> output, List<SignDecalCell> cells, Dictionary<int, Texture2D> textures, Vector2 size, UvRect uv) =>
            {
                foreach (var cell in cells)
                {
                    SceneDecal spark = new();
                    spark.Texture = textures[cell.Icon];
                    spark.Quads.Add(Quad(new Vector3(cell.X, cell.Y, cell.Z), size, right, up, uv));
                    output.Add(spark);
                }
            };
            addSparks(frame.ElectrodeSparks, electrodeCells_, electrodeSparks_, new Vector2(1.0f, 1.0f),
                new UvRect(0.0f, 0.0f, 1.0f, 1.0f));
            // The three stars occupy [38,55) x [44,60) in their 60-pixel cells. Crop the clear margin
            // so only the star rotates about the 3D fuse tip; preserve the sprite's scale (64 original
            // pixels per world block).
            addSparks(frame.DynamiteSparks, dynamiteSparkCells_, dynamiteSparks_, new Vector2(17.0f / 64.0f, 16.0f / 64.0f),
                new UvRect(38.0f / 60.0f, 44.0f / 60.0f, 55.0f / 60.0f, 1.0f));
        }
    }

    // A copy of @p source in a team's colour (the editor's starts' RecolorPlayerStartPixel), cached;
    // team 0 (yellow) is the texture itself.
    private Texture2D? TeamTexture(int team, Texture2D? source)
    {
        // The editor's player starts and a network game's teams: the original yellow material in
        // the colour (RecolorPlayerStartPixel), a copy made once per texture.
        if (source == null || team <= 0 || team > 3) return source;
        var textures = editorStartTextures_[team - 1];
        if (textures.TryGetValue(source, out var found)) return found;

        int width = source.Width, height = source.Height;
        var pixels = new Color[width * height];
        source.GetData(pixels);
        for (int i = 0; i < pixels.Length; ++i)
        {
            byte r = pixels[i].R, g = pixels[i].G, b = pixels[i].B;
            PlayerStartRecolor.RecolorPlayerStartPixel((PlayerStartColor)team, ref r, ref g, ref b);
            pixels[i] = new Color(r, g, b, pixels[i].A);
        }
        var texture = new Texture2D(GraphicsDevice, width, height);
        texture.SetData(pixels);
        textures.Add(source, texture);
        return texture;
    }

    // The other players' Blupis, in their colours (GalaxyEggbertGameScene.cpp).
#if MULTIPLAYER
    private void AppendSceneNetPlayers(List<SceneModel> opaque, List<SceneModel> translucent)
    {
        // A network game's other Blupis (the original draws them only, decblock.cpp:1252-1282): each
        // as his own machine draws him (Pose: his model's matrix, clip and time), moved between his
        // last two poses, in his team's colour, with the vehicle he rides.
        if (!NetMatchActive() || !blupiModelLoaded_ || assets_.Models == null || blupiModel_ == null ||
            phase_ == GamePhase.Editor)
            return;
        var n = net_.Value;
        for (int index = 0; index < n.Peers.Count; ++index)
        {
            var peer = n.Peers[index];
            var p = peer.Pose;
            // Hidden by the drink, he is not drawn on the others' screens at all (SEC_HIDE,
            // decblock.cpp:1696).
            if (!peer.Present || !peer.HasPose || (p.Flags & Net.kPoseHidden) != 0 ||
                p.Aura == ToRaw(SecretPower.Hide) || p.Clip >= n.ClipNames.Count)
                continue;
            string& clip = n.ClipNames[p.Clip];
            if (!blupiModel_!.Clips.ContainsKey(clip)) continue;
            var q = peer.Previous;
            float t = NetPoseBlend(n, index);
            var lerp = (float a, float b) => { return a + (b - a) * t; };
            SceneModel body = new();
            body.Model = blupiModel_;
            body.Clip = clip;
            body.Seconds = (double)(p.ClipSeconds) + Std.Min(peer.Age, 0.25f);
            body.World = Matrix(p.World[0], p.World[1], p.World[2], 0.0f, p.World[3], p.World[4], p.World[5], 0.0f,
                p.World[6], p.World[7], p.World[8], 0.0f, lerp(q.World[9], p.World[9]),
                lerp(q.World[10], p.World[10]), lerp(q.World[11], p.World[11]), 1.0f);
            body.Alpha = (float)p.Alpha / 255.0f;
            body.Translucent = body.Alpha < 1.0f;
            if ((p.Flags & (Net.kPoseCharred | Net.kPoseGlued)) != 0)
            {
                body.Tinted = true;
                body.Tint = (p.Flags & Net.kPoseGlued) != 0 ? new Vector3(0.20f, 0.32f, 0.03f)
                    : new Vector3(0.07f);
            }
            Texture2D face = BlupiFaceFor(clip, body.Seconds);
            foreach (var part in blupiModel_.Parts)
                body.PartTextures.Add(TeamTexture(peer.Team, face != null && part.Name == blupiFacePart_ ? face : part.Texture));
            var bucket = body.Translucent ? translucent : opaque;
            Matrix world = body.World;
            float alpha = body.Alpha;
            double seconds = body.Seconds;
            bucket.Add(body);
            foreach (var (vehicleName, vehicle) in blupiVehicles_)
            {
                if (!vehicle.Clips.ContainsKey(clip)) continue;
                SceneModel ride = new();
                ride.Model = vehicle;
                ride.Clip = clip;
                ride.Seconds = seconds;
                ride.World = world;
                ride.Alpha = alpha;
                ride.Translucent = alpha < 1.0f;
                bucket.Add(ride);
            }
        }
    }
#else
    private void AppendSceneNetPlayers(List<SceneModel> opaque, List<SceneModel> translucent) { }
#endif

    private void AppendSceneEditorStarts(List<SceneModel> models)
    {
        // The editor's player starts: Blupi standing, in the start's colour, the selected colour last.
        if (phase_ != GamePhase.Editor || worldEditor_.IsBrowsing() || !blupiModelIsReal_ ||
            blupiModel_ == null || assets_.Models == null || !blupiModel_!.Clips.ContainsKey("Stop"))
            return;
        var device = GraphicsDevice;

        var starts = PlayerStarts.Collect(worldRuntime_.GetWorld());
        if (starts.Count == 0) return;
        var target = worldEditor_.CurrentEditTarget(worldRuntime_.GetWorld());
        if (target is { Kind: WorldEditor.EditTarget.EditKind.PlayerStart }) starts = [.. starts.OrderBy(start => start.Color == target.Color)]; // the pointed one last
        Texture2D? face = null;
        if (blupiClipFaces_.TryGetValue("Stop", out var faces) && faces.Count != 0 && faces[0] >= 0 && faces[0] < blupiFaces_.Count) face = blupiFaces_[faces[0]];
        foreach (var start in starts)
        {
            SceneModel model = new();
            model.Model = blupiModel_;
            model.Clip = "Stop";
            model.Seconds = 0.0;
            model.Loop = false;
            model.World = Matrix.CreateScale(kRealModelScale) * Matrix.CreateRotationY(3.14159265f - start.Yaw) *
                Matrix.CreateTranslation((float)start.X - WorldRuntime.kWorldCenterX, (float)start.Y - .5f,
                (float)start.Z - WorldRuntime.kWorldCenterZ);
            model.PartTextures = PartTextures(blupiModel_, face, blupiFacePart_, texture => texture).ConvertAll(texture => TeamTexture((int)start.Color, texture));
            model.EditorSelected = target != null && target.Kind == WorldEditor.EditTarget.EditKind.PlayerStart &&
                target.Color == start.Color;
            models.Add(model);
        }
    }

    private void AppendSceneBillboards(SceneFrame frame)
    {
        var invView = Matrix.Invert(camera_.View);
        var cameraRight = invView.Right;
        var cameraUp = invView.Up;
        var objects = worldRuntime_.GetMobileObjects();
        const float kObjectSize = 1.0f;
        Vector2 objectSize = new(kObjectSize, kObjectSize);

        // element.png: the MoveObjects shown as billboards (ObjectDefinitionRegistry's Element source),
        // each on its per-instance phase; the pieces flying away without a model; his death sprite,
        // aura and smoke; then the drink's bubbles.
        var netAuras = NetPeerAuras();
        if (assets_.Element != null &&
            ((objects.Count != 0) || BlupiDrawnAsDeathSprite() || BlupiCharredShape().Smokes ||
            BlupiAuraShown() != SecretPower.None || (netAuras.Count != 0)))
        {
            SceneBillboardBatch batch = new();
            batch.Sheet = SceneSheet.Element;
            for (int index = 0; index < objects.Count; ++index)
            {
                var obj = objects[index];
                // Lifts and crates are cubes; object-m.png-, explo.png- and blupi.png-sourced types
                // have their own batches. ResolveObjectVisual() is phase-aware because ObjectType38
                // spends part of its cycle on element.png.
                int objPhase = (int)obj.Phase;
                var visual = ResolveObjectVisual(obj.Type, objPhase, obj.VisualIcon);
                if (!obj.Active || !visual.Visible || visual.RenderMode != ObjectRenderMode.Billboard ||
                    visual.TextureSource != ObjectTextureSource.Element || ParkedVehicleModel(obj.Type) != null)
                {
                    continue;
                }
                // The 7 patrol enemies' per-direction/turn-transition icon tables (ENEMY-013...).
                bool patrolGoesLeftFromStart = obj.PosStartX > obj.PosEndX;
                int patrolTimeTicks = (int)obj.PatrolTime;
                int icon = PatrolIcon(obj.Type, patrolGoesLeftFromStart, obj.PatrolStep, patrolTimeTicks) ?? visual.Icon;
                if (objectModelTable_.Find(ObjectTextureSource.Element, icon) != null)
                {
                    continue; // drawn as its 3D model
                }
                batch.Quads.Add(Quad(new Vector3(obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ),
                    objectSize, cameraRight, cameraUp, Uv(GetElementIconUv(icon)),
                    (int)index, icon));
            }
            // A piece flying away without a model (BD-0049): its sprite, turned as the original's.
            foreach (var piece in interaction_.ByeByePieces())
            {
                if (piece.Helicopter || piece.FanIcon >= 0 || ObjectSprite(piece.Look) is not { Sheet: ObjectTextureSource.Element } look ||
                    objectModelTable_.Find(look.Sheet, look.Icon) != null)
                {
                    continue;
                }
                float angle = piece.RotationDegrees * 3.14159265f / 180.0f;
                var right = cameraRight * MathF.Cos(angle) - cameraUp * MathF.Sin(angle);
                var up = cameraRight * MathF.Sin(angle) + cameraUp * MathF.Cos(angle);
                batch.Quads.Add(Quad(new Vector3(piece.X, ObjectVisualCenterY(piece.Y), piece.Z),
                    objectSize, right, up, Uv(GetElementIconUv(look.Icon))));
            }
            // His own death sprite (BlupiDrawnAsDeathSprite()): the 60 px icon, its centre 30 px over his
            // feet (half a cell under GetY()), as the original draws it.
            if (BlupiDrawnAsDeathSprite())
            {
                batch.Quads.Add(Quad(new Vector3(blupi_.GetX(), blupi_.GetY() - 0.5f + 30.0f / 64.0f, blupi_.GetZ()),
                    new Vector2(60.0f / 64.0f, 60.0f / 64.0f), cameraRight, cameraUp,
                    Uv(GetElementIconUv(blupi_.GetDisplayAnimIcon()))));
            }
            // The shield's orb (table_shield_blupi, 2 px higher) and sparkles (table_shieldloop), the
            // power's stars (table_magicloop), a frame every 2 ticks, on his sprite's place, a little
            // behind him from the camera: the original draws them before him (Decor.cpp:782-806).
            var aura = BlupiAuraShown();
            if (
            aura == SecretPower.Shield || aura == SecretPower.Power)
            {
                int[] kShieldBlupi = [144, 145, 146, 147, 148, 149, 150, 151,
                266, 267, 268, 269, 270, 271, 272, 273];
                int[] kShieldLoop = [274, 275, 276, 277, 278];
                int[] kMagicLoop = [152, 153, 154, 155, 156];
                int auraFrame = worldRuntime_.GetAnimPhase() / 2;
                var behind = invView.Forward * 0.35f;
                Vector3 centre = new(blupi_.GetX(), blupi_.GetY() - 0.5f + 30.0f / 64.0f, blupi_.GetZ());
                var add = (int icon, float raise) =>
                {
                    batch.Quads.Add(Quad(centre + behind + new Vector3(0.0f, raise, 0.0f), new Vector2(60.0f / 64.0f, 60.0f / 64.0f),
                        cameraRight, cameraUp, Uv(GetElementIconUv(icon))));
                };
                if (aura == SecretPower.Shield)
                {
                    add(kShieldBlupi[auraFrame % 16], 2.0f / 64.0f);
                    add(kShieldLoop[auraFrame % 5], 0.0f);
                }
                else
                {
                    add(kMagicLoop[auraFrame % 5], 0.0f);
                }
            }
            // The other players' shields and powers, every frame (decblock.cpp:1700-1710: no blink).
            foreach (var other in netAuras)
            {
                int[] kShieldBlupi = [144, 145, 146, 147, 148, 149, 150, 151,
                266, 267, 268, 269, 270, 271, 272, 273];
                int[] kShieldLoop = [274, 275, 276, 277, 278];
                int[] kMagicLoop = [152, 153, 154, 155, 156];
                int auraFrame = worldRuntime_.GetAnimPhase() / 2;
                var behind = invView.Forward * 0.35f;
                var add = (int icon, float raise) =>
                {
                    batch.Quads.Add(Quad(other.Centre + behind + new Vector3(0.0f, raise, 0.0f),
                        new Vector2(60.0f / 64.0f, 60.0f / 64.0f), cameraRight, cameraUp,
                        Uv(GetElementIconUv(icon))));
                };
                if (other.Power == SecretPower.Shield)
                {
                    add(kShieldBlupi[auraFrame % 16], 2.0f / 64.0f);
                    add(kShieldLoop[auraFrame % 5], 0.0f);
                }
                else if (other.Power == SecretPower.Power)
                {
                    add(kMagicLoop[auraFrame % 5], 0.0f);
                }
            }
            // The smoke over his heap of ash (46/47, CharredBlupi.hpp): the icon's rows above the heap,
            // its bottom where the sprite's would be over the model's feet.
            var charred = BlupiCharredShape();
            if (charred.Smokes)
            {
                var uv = GetElementIconUv(blupi_.GetRawAnimIcon());
                const float kRows = (float)CharredShape.kCharredSmokeRows;
                float feetY = blupi_.GetY() - 0.5f;
                float bottom = feetY + CharredShape.kCharredSmokeBottomPixels / 64.0f;
                batch.Quads.Add(Quad(new Vector3(blupi_.GetX(), bottom + kRows / 128.0f, blupi_.GetZ()),
                    new Vector2(60.0f / 64.0f, kRows / 64.0f), cameraRight, cameraUp,
                    new UvRect(uv.U0, uv.V0, uv.U1, uv.V0 + (uv.V1 - uv.V0) * kRows / 60.0f)));
            }
            frame.Billboards.Add(batch);

            // The drink's bubbles (Decor.cpp:882-895): over each bottle three bubbles (element
            // 274 + n % 5) rise 3 px a tick for 50 ticks, a third apart (table_drinkoffset 0, 7, 22),
            // fading from whole to nothing. The fade in five steps: one batch and alpha each.
            int[] kDrinkOffsets = [0, 7, 22];
            const int kFadeSteps = 5;
            var fades = new SceneBillboardBatch[kFadeSteps];
            for (int k = 0; k < kFadeSteps; ++k)
            {
                fades[k] = new SceneBillboardBatch { Sheet = SceneSheet.Element };
                // (50 - n) / 50 at the step's middle.
                fades[(int)k].Alpha =
                    1.0f - ((float)k + 0.5f) / (float)kFadeSteps;
            }
            foreach (var obj in objects)
            {
                if (!obj.Active || obj.Type != ObjectType.ObjectType30)
                {
                    continue;
                }
                float centreY = ObjectVisualCenterY(obj.CurrentY);
                foreach (int offset in kDrinkOffsets)
                {
                    int n = (worldRuntime_.GetAnimPhase() + offset) % 50;
                    int step = Std.Min(kFadeSteps - 1, n * kFadeSteps / 50);
                    fades[(int)step].Quads.Add(
                        Quad(new Vector3(obj.CurrentX, centreY + (float)n * 3.0f / 64.0f, obj.CurrentZ) +
                        cameraRight * (2.0f / 64.0f),
                        new Vector2(60.0f / 64.0f, 60.0f / 64.0f), cameraRight, cameraUp, Uv(GetElementIconUv(274 + n % 5))));
                }
            }
            foreach (var fade in fades)
            {
                if ((fade.Quads.Count != 0))
                {
                    frame.Billboards.Add(fade);
                }
            }
        }

        // object-m.png: the MoveObjects shown from the terrain's sheet (tileAtlas_ UVs).
        if (assets_.ObjectM != null && (objects.Count != 0))
        {
            SceneBillboardBatch batch = new();
            batch.Sheet = SceneSheet.ObjectM;
            for (int index = 0; index < objects.Count; ++index)
            {
                var obj = objects[index];
                var visual = ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon);
                if (!obj.Active || !visual.Visible || visual.RenderMode != ObjectRenderMode.Billboard ||
                    visual.TextureSource != ObjectTextureSource.ObjectM)
                {
                    continue;
                }
                if (objectModelTable_.Find(ObjectTextureSource.ObjectM, visual.Icon) != null)
                {
                    continue; // drawn as its 3D model
                }
                batch.Quads.Add(Quad(new Vector3(obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ),
                    objectSize, cameraRight, cameraUp, terrainSheet_.Atlas.GetTileUv(visual.Icon),
                    (int)index, visual.Icon));
            }
            frame.Billboards.Add(batch);
        }

        // explo.png: the explosion channel's MoveObjects, and the Cloud's sparks round him.
        bool netCloud = netAuras.Exists(aura => aura.Power == SecretPower.Cloud);
        if (assets_.Explo != null && ((objects.Count != 0) || BlupiAuraShown() == SecretPower.Cloud || netCloud))
        {
            SceneBillboardBatch batch = new();
            batch.Sheet = SceneSheet.Explo;
            // The Cloud's three sparks round him (explo.png 48 + (t + k) % 6, 128 px centred on his
            // sprite: pos - 34, Decor.cpp:807-818), a little behind him as the original draws them first.
            if (BlupiAuraShown() == SecretPower.Cloud)
            {
                var behind = invView.Forward * 0.35f;
                Vector3 centre = new(blupi_.GetX(), blupi_.GetY() - 0.5f + 30.0f / 64.0f, blupi_.GetZ());
                for (int k = 0; k < 3; ++k)
                {
                    batch.Quads.Add(Quad(centre + behind, new Vector2(128.0f / 64.0f, 128.0f / 64.0f), cameraRight, cameraUp,
                        Uv(GetExploIconUv(48 + (worldRuntime_.GetAnimPhase() + k) % 6))));
                    CollectionsMarshal.AsSpan(batch.Quads)[^1].Glow = kShiningSpriteGlow;
                }
            }
            // The other players' clouds: (i + j + m_time) % 6 + 48 (decblock.cpp:1711-1718).
            foreach (var aura in netAuras)
            {
                if (aura.Power != SecretPower.Cloud) continue;
                var behind = invView.Forward * 0.35f;
                for (int k = 0; k < 3; ++k)
                {
                    batch.Quads.Add(Quad(aura.Centre + behind, new Vector2(128.0f / 64.0f, 128.0f / 64.0f), cameraRight, cameraUp,
                        Uv(GetExploIconUv(48 + (aura.Rank + k + worldRuntime_.GetAnimPhase()) % 6))));
                    CollectionsMarshal.AsSpan(batch.Quads)[^1].Glow = kShiningSpriteGlow;
                }
            }
            for (int index = 0; index < objects.Count; ++index)
            {
                var obj = objects[index];
                var visual = ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon);
                if (!obj.Active || visual.RenderMode != ObjectRenderMode.Billboard ||
                    visual.TextureSource != ObjectTextureSource.Explo)
                {
                    continue;
                }
                // The -1 "invisible frame" sentinel (VISUAL-009, table_sploutch2/3's leading delay
                // ticks): nothing this tick, as the original's blank frame.
                if (!visual.Visible)
                {
                    continue;
                }
                if (objectModelTable_.Find(ObjectTextureSource.Explo, visual.Icon) != null)
                {
                    continue; // drawn as its 3D model
                }
                batch.Quads.Add(Quad(new Vector3(obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ),
                    objectSize, cameraRight, cameraUp, Uv(GetExploIconUv(visual.Icon)),
                    (int)index, visual.Icon));
                // Ultra: an explosion's fire and the sparks and stars shine (SceneQuad::glow); splashes,
                // smoke and the rest are lit.
                if (EffectParticleKind(obj.Type) is { } kind && (kind == ParticleKind.Fire || kind == ParticleKind.Sparkle))
                {
                    CollectionsMarshal.AsSpan(batch.Quads)[^1].Glow = kShiningSpriteGlow;
                }
            }
            frame.Billboards.Add(batch);
        }

        // blupi.png (ObjectType200) and blupi1.png (201-203): two batches, one texture each.
        if (assets_.Blupi != null && assets_.Blupi1 != null && (objects.Count != 0))
        {
            SceneBillboardBatch blupiBatch = new();
            blupiBatch.Sheet = SceneSheet.Blupi;
            SceneBillboardBatch blupi1Batch = new();
            blupi1Batch.Sheet = SceneSheet.Blupi1;
            for (int index = 0; index < objects.Count; ++index)
            {
                var obj = objects[index];
                var visual = ResolveObjectVisual(obj.Type, (int)obj.Phase, obj.VisualIcon);
                if (!obj.Active || !visual.Visible || visual.RenderMode != ObjectRenderMode.Billboard ||
                    (visual.TextureSource != ObjectTextureSource.Blupi && visual.TextureSource != ObjectTextureSource.Blupi1))
                {
                    continue;
                }
                // The enemy Blupis' patrol tables (ObjectSprite), unless drawn as his model.
                if (EnemyBlupiModelDrawn(obj) || ObjectSprite(obj) is not { } sprite || objectModelTable_.Find(visual.TextureSource, sprite.Icon) != null)
                {
                    continue; // drawn as its 3D model
                }
                var batch = visual.TextureSource == ObjectTextureSource.Blupi1 ? blupi1Batch : blupiBatch;
                batch.Quads.Add(Quad(new Vector3(obj.CurrentX, ObjectVisualCenterY(obj.CurrentY), obj.CurrentZ),
                    objectSize, cameraRight, cameraUp, Uv(GetBlupiIconUv(sprite.Icon)), index, sprite.Icon));
            }
            frame.Billboards.Add(blupiBatch);
            frame.Billboards.Add(blupi1Batch);
        }

        // The big decor (BigDecor: cells) on explo.png, the source's CHEXPLO layer; cells from a mobile
        // BigDecor: grid or sparse 3D .vwr BigDecorRecord metadata.
        if (assets_.BigDecor != null && (bigDecorCells_.Count != 0))
        {
            SceneBillboardBatch batch = new();
            batch.Sheet = SceneSheet.BigDecor;
            const float kBigDecorSize = 1.0f;
            foreach (var cell in bigDecorCells_)
            {
                if (cell.Icon == BlockTypes.Marine)
                {
                    // BigDecor icon 203 is not an explo.png icon: the original draws the object
                    // channel's marine animation there (Decor.cpp: `num2 = table_marine[m_time /
                    // ScaleDiv(3) % 11]; channel = Object`), the Marine block's animation.
                    BlockTypes.TileUV(
                        BlockDefinitionRegistry.Instance.ResolveAnimationIcon(BlockTypes.Marine, worldRuntime_.GetAnimPhase()),
                        out float u, out float v, out float us, out float vs);
                    frame.Marine.Add(Quad(new Vector3(cell.WorldX, cell.WorldY, cell.WorldZ),
                        new Vector2(kBigDecorSize, kBigDecorSize), cameraRight, cameraUp,
                        new UvRect(u, v, u + us, v + vs)));
                    continue;
                }
                if (objectModelTable_.Find(ObjectTextureSource.Explo, cell.Icon) != null)
                {
                    continue; // drawn as its 3D model
                }
                batch.Quads.Add(Quad(new Vector3(cell.WorldX, cell.WorldY, cell.WorldZ), new Vector2(kBigDecorSize, kBigDecorSize),
                    cameraRight, cameraUp, Uv(GetBigDecorIconUv((int)cell.Icon))));
            }
            frame.Billboards.Add(batch);
        }
    }
}
