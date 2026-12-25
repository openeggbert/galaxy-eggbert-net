using System.Collections.Generic;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

public record struct SceneCamera(Matrix View, Matrix Projection, Vector3 Position, Vector3 Target, float FieldOfView, float AspectRatio);

/// <summary>A flat picture in the world.</summary>
public struct SceneQuad()
{
    public Vector3 Center;
    public Vector2 Size;
    public Vector3 Right;
    public Vector3 Up;
    public UvRect Uv;
    public int SourceObject = -1;
    public int SourceIcon = -1;
    public float Rotation;
    public Color Color = Color.White;
    public float Glow = 1.0f;
    public Vector3 Gi = Vector3.One;
}

public enum SceneSheet : byte
{
    Element,
    ObjectM,
    Explo,
    Blupi,
    Blupi1,
    BigDecor,
}

public sealed class SceneBillboardBatch
{
    public SceneSheet Sheet = SceneSheet.Element;
    public float Alpha = 1.0f;
    public List<SceneQuad> Quads = [];
}

public record struct SceneCube(Vector3 Center, Vector3 Size, BoxFaces Faces);

public record struct SceneCubePiece(Matrix World, UvRect Uv);

public enum SceneCull : byte
{
    CounterClockwise,
    Clockwise,
}

public sealed class SceneModel
{
    public SkinnedModel? Model;
    public string Clip = "";
    public double Seconds;
    public bool Loop = true;
    public Matrix World;
    public SceneCull Cull = SceneCull.CounterClockwise;
    public float Alpha = 1.0f;
    public bool Translucent;
    public bool Tinted;
    public Vector3 Tint;
    /// <summary>By part; null keeps the part's own.</summary>
    public List<Texture2D?> PartTextures = [];
    /// <summary>The parts' Ray Dream materials, for the levels that draw them; null: none.</summary>
    public List<ProceduralMaterial>? PartMaterials;
    /// <summary>From 0 on a saw: which of its parts show.</summary>
    public float SawSeconds = -1.0f;
    public bool BoothFrontOnly;
    public bool EditorSelected;
    /// <summary>From 0 on, the sphere that is tested against the view.</summary>
    public float CullRadius = -1.0f;
    public Vector3 CullCenter;
    public bool Counted;
}

public sealed class SceneDecal
{
    public Texture2D? Texture;
    public List<SceneQuad> Quads = [];
}

public record struct SceneShadow(Vector3 Center, float Radius, float Strength, bool Model);

public record struct ScenePointLight(Vector3 Position, Vector3 Color, float Radius);

/// <summary>What the levels above Off add.</summary>
public sealed class SceneEffects
{
    public bool Enabled;
    public int Level;
    public bool Occlusion, Surfaces, Smoothing, ShadowMap, PointLights, Glow, Ultra, SteadyShadows, Capture, Cascades;
    public Vector3 FogColor;
    public float FogStart;
    public float FogEnd = 1.0f;
    public float Seconds;
    public readonly Vector4[] Water = new Vector4[2];
    public readonly List<SceneShadow> Shadows = [];
    public readonly List<ScenePointLight> Lights = [];
    public readonly List<SceneBillboardBatch> Particles = [];
}

public record struct SceneAidLine(Vector3 From, Vector3 To, Color Color);

public record struct SceneAidBox(Vector3 Center, Vector3 Size, Color Color);

public record struct SceneXrayMarker(Vector3 Center, Color Color, SceneSheet Sheet, UvRect Uv);

/// <summary>All that one picture of the world shows; the host fills it, WorldRenderer draws it.</summary>
public sealed class SceneFrame
{
    public SceneCamera Camera;
    public bool World;
    public bool Terrain;
    public Vector3 ReliefTarget;
    public float ReliefRadius;
    public int ReliefBudget = -1;
    public bool ReportReliefTiming;
    public readonly List<SceneCube> Cubes = [];
    public readonly List<SceneCubePiece> CubePieces = [];
    public readonly List<SceneModel> OpaqueModels = [];
    public int VehiclePassStart = -1;
    public readonly List<SceneModel> ObjectModels = [];
    public bool ObjectModelPass;
    public bool SignDecalPass;
    public readonly List<SceneDecal> SignDecals = [];
    /// <summary>Blupi stuck in glue: its strands; null shows none.</summary>
    public MeshData? GlueStrands;
    public readonly List<SceneDecal> ElectrodeSparks = [];
    public readonly List<SceneDecal> DynamiteSparks = [];
    public readonly List<SceneModel> TranslucentModels = [];
    public readonly List<SceneModel> EditorStarts = [];
    public readonly List<SceneBillboardBatch> Billboards = [];
    public readonly List<SceneQuad> Marine = [];
    public readonly SceneEffects Effects = new();
    public readonly List<SceneAidBox> AidBoxes = [];
    public readonly List<SceneAidLine> AidLines = [];
    public readonly List<SceneXrayMarker> XrayMarkers = [];

    public void Clear()
    {
        AidBoxes.Clear();
        AidLines.Clear();
        XrayMarkers.Clear();
        World = Terrain = false;
        ReportReliefTiming = false;
        Cubes.Clear();
        CubePieces.Clear();
        OpaqueModels.Clear();
        VehiclePassStart = -1;
        ObjectModels.Clear();
        ObjectModelPass = SignDecalPass = false;
        SignDecals.Clear();
        GlueStrands = null;
        ElectrodeSparks.Clear();
        DynamiteSparks.Clear();
        TranslucentModels.Clear();
        EditorStarts.Clear();
        Billboards.Clear();
        Marine.Clear();
        var e = Effects;
        e.Enabled = false;
        e.Level = 0;
        e.Occlusion = e.Surfaces = e.Smoothing = false;
        e.ShadowMap = e.PointLights = e.Glow = false;
        e.Shadows.Clear();
        e.Lights.Clear();
        e.Particles.Clear();
    }
}
