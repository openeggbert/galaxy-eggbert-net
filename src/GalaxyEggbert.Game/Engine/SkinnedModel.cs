using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Engine;

/// <summary>A clip: for some bones, their keys in time; the others keep the bind pose.</summary>
public sealed class AnimationClip
{
    public readonly record struct Key(TimeSpan Time, Vector3 Translation, Quaternion Rotation, Vector3 Scale);

    public sealed record Track(int Bone, Key[] Keys);

    public TimeSpan Duration;
    public Track[] Tracks = [];

    /// <summary>A .clip.bin: the length in seconds (double), then each track's bone, its number of keys and the keys
    /// (seconds as a double, then translation, rotation and scale as floats).</summary>
    public static AnimationClip Load(string path)
    {
        using var reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(path)));
        var clip = new AnimationClip { Duration = TimeSpan.FromSeconds(reader.ReadDouble()) };
        clip.Tracks = new Track[reader.ReadInt32()];
        for (int t = 0; t < clip.Tracks.Length; ++t)
        {
            int bone = reader.ReadInt32();
            var keys = new Key[reader.ReadInt32()];
            for (int k = 0; k < keys.Length; ++k)
            {
                var time = TimeSpan.FromSeconds(reader.ReadDouble());
                var translation = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                keys[k] = new Key(time, translation, rotation, new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
            }
            clip.Tracks[t] = new Track(bone, keys);
        }
        return clip;
    }
}

/// <summary>A model with a skeleton: its parts on the GPU, its bones and its clips.
/// Loaded from the *.skinnedmodel.json descriptor and the binary files it names.</summary>
public sealed class SkinnedModel
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Vertex
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector2 TextureCoordinate;
        public Vector4 Weights;
        public uint Bones;

        public static readonly VertexDeclaration Declaration = new(52,
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(24, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(32, VertexElementFormat.Vector4, VertexElementUsage.BlendWeight, 0),
            new VertexElement(48, VertexElementFormat.Byte4, VertexElementUsage.BlendIndices, 0));
    }

    public sealed class Part
    {
        public string Name = "";
        public Texture2D? Texture;
        public Vector4 DiffuseColor = Vector4.One;
        public Vertex[] Vertices = [];
        public ushort[] Indices = [];
        public VertexBuffer? VertexBuffer;
        public IndexBuffer? IndexBuffer;
        public int PrimitiveCount => Indices.Length / 3;

        public void Draw(GraphicsDevice device)
        {
            device.SetVertexBuffer(VertexBuffer);
            device.Indices = IndexBuffer;
            device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, Vertices.Length, 0, PrimitiveCount);
        }
    }

    public int BoneCount;
    public int[] ParentBones = [];
    public Matrix[] BindPoseLocal = [];
    public Matrix[] InverseBindPose = [];
    public readonly List<Part> Parts = [];
    public readonly Dictionary<string, AnimationClip> Clips = [];

    private Matrix[] world_ = [];

    /// <param name="device">null: the model's data only, nothing uploaded.</param>
    /// <param name="loadTexture">Gives the texture of a file, the same object for the same file.</param>
    public static SkinnedModel Load(GraphicsDevice? device, string path, Func<string, Texture2D>? loadTexture)
    {
        string folder = Path.GetDirectoryName(path) ?? "";
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        var model = new SkinnedModel();
        model.ReadSkeleton(Path.Combine(folder, Text(root, "skeleton")));
        if (root.TryGetProperty("parts", out var parts))
            foreach (var part in parts.EnumerateArray())
            {
                string vertices = Text(part, "vertices"), indices = Text(part, "indices"), texture = Text(part, "texture");
                if (vertices.Length == 0 || indices.Length == 0) continue;
                var loaded = new Part
                {
                    Name = Text(part, "name"),
                    Vertices = ReadArray<Vertex>(Path.Combine(folder, vertices)),
                    Indices = ReadArray<ushort>(Path.Combine(folder, indices)),
                };
                foreach (ushort index in loaded.Indices)
                    if (index >= loaded.Vertices.Length) throw new InvalidDataException($"{path}: part {loaded.Name}, index out of range");
                if (part.TryGetProperty("diffuseColor", out var color))
                    loaded.DiffuseColor = new Vector4((float)color[0].GetDouble(), (float)color[1].GetDouble(),
                        (float)color[2].GetDouble(), (float)color[3].GetDouble());
                if (device != null)
                {
                    loaded.VertexBuffer = new VertexBuffer(device, Vertex.Declaration, loaded.Vertices.Length, BufferUsage.WriteOnly);
                    loaded.VertexBuffer.SetData(loaded.Vertices);
                    loaded.IndexBuffer = new IndexBuffer(device, IndexElementSize.SixteenBits, loaded.Indices.Length, BufferUsage.WriteOnly);
                    loaded.IndexBuffer.SetData(loaded.Indices);
                    if (texture.Length != 0) loaded.Texture = loadTexture?.Invoke(Path.Combine(folder, texture));
                }
                model.Parts.Add(loaded);
            }
        if (root.TryGetProperty("animations", out var animations))
            foreach (var animation in animations.EnumerateArray())
            {
                string name = Text(animation, "name"), clip = Text(animation, "clip");
                if (name.Length != 0 && clip.Length != 0) model.Clips[name] = AnimationClip.Load(Path.Combine(folder, clip));
            }
        return model;
    }

    /// <summary>The skinning matrices of a clip's pose at a time, one a bone.</summary>
    public void ComputeBoneTransforms(string clipName, TimeSpan position, bool loop, ref Matrix[] bones)
    {
        if (!Clips.TryGetValue(clipName, out var clip)) throw new ArgumentException("Unknown animation clip: " + clipName);
        if (clip.Duration <= TimeSpan.Zero)
        {
            position = TimeSpan.Zero;
        }
        else if (loop)
        {
            long ticks = position.Ticks % clip.Duration.Ticks;
            position = TimeSpan.FromTicks(ticks < 0 ? ticks + clip.Duration.Ticks : ticks);
        }
        else
        {
            position = position > clip.Duration ? clip.Duration : position < TimeSpan.Zero ? TimeSpan.Zero : position;
        }
        if (world_.Length != BoneCount) world_ = new Matrix[BoneCount];
        if (bones.Length != BoneCount) bones = new Matrix[BoneCount];
        BindPoseLocal.CopyTo(world_, 0);
        foreach (var track in clip.Tracks)
            if (track.Keys.Length != 0 && track.Bone >= 0 && track.Bone < BoneCount)
                world_[track.Bone] = Pose(track.Keys, position);
        for (int i = 0; i < BoneCount; ++i)
        {
            // A parent always comes before its children.
            int parent = ParentBones[i];
            if (parent >= 0) Matrix.Multiply(ref world_[i], ref world_[parent], out world_[i]);
            Matrix.Multiply(ref InverseBindPose[i], ref world_[i], out bones[i]);
        }
    }

    private static Matrix Pose(AnimationClip.Key[] keys, TimeSpan position)
    {
        if (keys.Length == 1 || position <= keys[0].Time) return Transform(keys[0].Translation, keys[0].Rotation, keys[0].Scale);
        if (position >= keys[^1].Time) return Transform(keys[^1].Translation, keys[^1].Rotation, keys[^1].Scale);
        int low = 1, high = keys.Length - 1; // the first key at or after the time
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (keys[middle].Time < position) low = middle + 1;
            else high = middle;
        }
        ref readonly var a = ref keys[low - 1];
        ref readonly var b = ref keys[low];
        long span = b.Time.Ticks - a.Time.Ticks;
        float amount = span != 0 ? (float)((position.Ticks - a.Time.Ticks) / (double)span) : 0.0f;
        return Transform(Vector3.Lerp(a.Translation, b.Translation, amount), Quaternion.Slerp(a.Rotation, b.Rotation, amount),
            Vector3.Lerp(a.Scale, b.Scale, amount));
    }

    private static Matrix Transform(Vector3 translation, Quaternion rotation, Vector3 scale) =>
        Matrix.CreateScale(scale) * Matrix.CreateFromQuaternion(rotation) * Matrix.CreateTranslation(translation);

    private void ReadSkeleton(string path)
    {
        using var reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(path)));
        BoneCount = reader.ReadInt32();
        if (BoneCount is < 0 or > 4096) throw new InvalidDataException($"{path}: {BoneCount} bones");
        ParentBones = new int[BoneCount];
        for (int i = 0; i < BoneCount; ++i) ParentBones[i] = reader.ReadInt32();
        BindPoseLocal = ReadMatrices(reader, BoneCount);
        InverseBindPose = ReadMatrices(reader, BoneCount);
    }

    private static Matrix[] ReadMatrices(BinaryReader reader, int count)
    {
        var matrices = new Matrix[count];
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(matrices.AsSpan()));
        return matrices;
    }

    private static T[] ReadArray<T>(string path) where T : unmanaged
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length % Marshal.SizeOf<T>() != 0) throw new InvalidDataException($"{path}: {bytes.Length} bytes");
        return MemoryMarshal.Cast<byte, T>(bytes).ToArray();
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
}
