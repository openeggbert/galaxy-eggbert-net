using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Editor;

/// <summary>The marks at both ends of the way of each moving object, tiles 30 and 31 (the original editor's).</summary>
public sealed class ObjectPathRenderer : IDisposable
{
    private readonly record struct Marker(float X, float Y, float Z, int Icon);

    private List<Marker> markers_ = [];
    private Texture2D? texture_;
    private AlphaTestEffect? effect_;
    private GpuMesh? mesh_;

    private static List<Marker> BuildMarkers(List<MoveObjectRecord> records)
    {
        List<Marker> markers = [];
        foreach (var r in records)
        {
            var d = GetObjectDefinition(r.Type);
            bool moves = r.PosStartX != r.PosEndX || r.PosStartY != r.PosEndY || r.PosStartZ != r.PosEndZ;
            if (d.SemanticKind != ObjectSemanticKind.Lift && d.PatrolTicksPerCell == 0 && !(d.PatrolMotion && moves)) continue;
            markers.Add(new Marker(r.PosStartX, r.PosStartY, r.PosStartZ, 30));
            if (moves) markers.Add(new Marker(r.PosEndX, r.PosEndY, r.PosEndZ, 31));
        }
        return markers;
    }

    public void Draw(GraphicsDevice device, Camera camera, World world)
    {
        var markers = BuildMarkers(MoveObjects.Collect(world));
        if (markers.Count == 0)
        {
            markers_.Clear();
            GpuMesh.Replace(ref mesh_, null);
            return;
        }
        if (effect_ == null)
        {
            texture_ = TerrainSheet.LoadTexture(device, TextureScale.ScaledContentPath("Content/icons/object-m.png", out _));
            effect_ = new AlphaTestEffect(device)
            {
                Texture = texture_,
                VertexColorEnabled = false,
                AlphaFunction = CompareFunction.GreaterEqual,
                ReferenceAlpha = 80,
            };
        }
        if (mesh_ == null || !markers.SequenceEqual(markers_))
        {
            markers_ = markers;
            var mesh = MakeTexturedMeshBuilder();
            var atlas = new TileAtlas();
            foreach (var marker in markers_)
            {
                BoxFaces faces = new();
                ConfigureDirectionalCubeFaces(marker.Icon, atlas.GetTileUv(marker.Icon), atlas.GetTileUv(107), ref faces);
                AddDoubleSidedCenteredBox(mesh,
                    new Vector3(marker.X - WorldRuntime.kWorldCenterX, marker.Y, marker.Z - WorldRuntime.kWorldCenterZ), faces);
            }
            GpuMesh.Replace(ref mesh_, UploadTexturedMesh(device, mesh.Mesh));
        }
        effect_.World = Matrix.Identity;
        effect_.View = camera.View;
        effect_.Projection = PixelCentre.Apply(camera.Projection, device);
        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
        mesh_!.Draw(device, effect_);
        device.DepthStencilState = DepthStencilState.None;
    }

    public void Dispose()
    {
        mesh_?.Dispose();
        effect_?.Dispose();
        texture_?.Dispose();
    }
}
