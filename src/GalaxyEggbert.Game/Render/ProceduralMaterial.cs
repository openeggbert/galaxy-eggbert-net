using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

public enum MaterialPattern { None, Marble, Wood, Spots }
public enum MaterialBump { None, Spots, Grain }

public struct MaterialLayer()
{
    public MaterialPattern Pattern = MaterialPattern.None;
    public Vector3 Colour = Vector3.Zero;
    public float Scale = 3.0f, Spacing = 4.0f, Perturbation = 1.0f;
    public int Axis = 0;
    public float Blend = 0.5f;
}

/// <summary>A material of an object model's part, as the Ray Dream sources have it (the effect levels above Off).</summary>
public sealed class ProceduralMaterial
{
    public bool HasColour;
    public Vector3 Colour;
    public readonly MaterialLayer[] Layers = new MaterialLayer[2];
    public int LayerCount;
    public MaterialBump Bump = MaterialBump.None;
    public float BumpAmplitude, BumpScale = 1.0f, BumpThreshold = 0.5f;
    public bool HasSurface;
    public float Highlight = 0.5f, Shininess = 0.5f, Reflection;
    public Vector3 Glow;

    public static Dictionary<string, ProceduralMaterial> Read(TextReader text)
    {
        Dictionary<string, ProceduralMaterial> materials = [];
        ProceduralMaterial? current = null;
        while (text.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var words = new TextScanner(line);
            words.Word(out string kind);
            if (kind == "material")
            {
                if (words.Word(out string name) && !materials.TryGetValue(name, out current)) materials[name] = current = new ProceduralMaterial();
                continue;
            }
            if (current == null) continue;
            bool Rgb(out Vector3 colour)
            {
                colour = default;
                return words.Float(out colour.X) && words.Float(out colour.Y) && words.Float(out colour.Z);
            }
            if (kind == "colour")
            {
                if (!Rgb(out var colour)) continue;
                current.HasColour = true;
                current.Colour = colour;
            }
            else if (kind == "layer" && current.LayerCount < current.Layers.Length)
            {
                var layer = new MaterialLayer();
                if (!(words.Word(out string pattern) && Rgb(out layer.Colour) && words.Float(out layer.Scale) && words.Float(out layer.Spacing) &&
                      words.Float(out layer.Perturbation) && words.Int(out layer.Axis) && words.Float(out layer.Blend))) continue;
                layer.Pattern = pattern switch
                {
                    "marble" => MaterialPattern.Marble,
                    "wood" => MaterialPattern.Wood,
                    "spots" => MaterialPattern.Spots,
                    _ => MaterialPattern.None,
                };
                if (layer.Pattern != MaterialPattern.None) current.Layers[current.LayerCount++] = layer;
            }
            else if (kind == "surface")
            {
                if (!(words.Float(out current.Highlight) && words.Float(out current.Shininess) && words.Float(out current.Reflection) &&
                      Rgb(out var glow))) continue;
                current.HasSurface = true;
                current.Glow = glow;
            }
            else if (kind == "bump" && words.Word(out string bump) && words.Float(out current.BumpAmplitude) &&
                     words.Float(out current.BumpScale) && words.Float(out current.BumpThreshold))
                current.Bump = bump switch
                {
                    "spots" => MaterialBump.Spots,
                    "grain" => MaterialBump.Grain,
                    _ => MaterialBump.None,
                };
        }
        return materials;
    }

    public static ProceduralMaterial? FindPart(Dictionary<string, ProceduralMaterial> materials, string partName)
    {
        int at = partName.LastIndexOf("rd_", System.StringComparison.Ordinal);
        return at < 0 ? null : materials.GetValueOrDefault(partName[at..]);
    }
}
