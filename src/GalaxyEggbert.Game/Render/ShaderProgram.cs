using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>One of the effects of the levels above Off (Shaders/*.fx, compiled into the program). It keeps its textures and binds them all as it
/// is applied; a value that its shader does not use is passed over. Unlike the stock effects' projection its own is not moved to XNA's pixel
/// centres (PixelCentre): the original's engine leaves a game's own shaders as they are.</summary>
public sealed class ShaderProgram : Effect
{
    private const int kUnits = 8;

    public Matrix World = Matrix.Identity, View = Matrix.Identity, Projection = Matrix.Identity;

    private readonly EffectParameter? m_world, m_view, m_projection;
#if !FNA
    /// <summary>MonoGame and KNI bind what a sampler's own parameter holds, not what is in the device's unit.</summary>
    private readonly EffectParameter?[] m_samplers = new EffectParameter?[kUnits];
#endif
    private readonly Texture?[] m_textures = new Texture?[kUnits];

    private ShaderProgram(GraphicsDevice device, string name, byte[] code) : base(device, code)
    {
        Name = name;
#if !FNA
        foreach (var (unit, sampler) in ShaderSamplers.Of(name)) m_samplers[unit] = Parameters[sampler];
#endif
        m_world = Parameters["World"];
        m_view = Parameters["View"];
        m_projection = Parameters["Projection"];
    }

    /// <summary>null, with a line in the log, where the device cannot have it.</summary>
    public static ShaderProgram? Load(GraphicsDevice device, string name)
    {
        try
        {
            using var stream = typeof(ShaderProgram).Assembly.GetManifestResourceStream("Shaders/" + name) ??
                               throw new FileNotFoundException("Shaders/" + name);
            var code = new byte[stream.Length];
            stream.ReadExactly(code);
            return new ShaderProgram(device, name, code);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or NotSupportedException or NullReferenceException)
        {
            Console.WriteLine($"GalaxyEggbertCNA: 3D effects: the shader {name} failed: {error.Message}");
            return null;
        }
    }

    public void SetTexture(int unit, Texture? texture) => m_textures[unit] = texture;

    public void Set(string name, float value) => Parameters[name]?.SetValue(value);
    public void Set(string name, int value) => Parameters[name]?.SetValue(value);
    public void Set(string name, float x, float y) => Parameters[name]?.SetValue(new Vector2(x, y));
    public void Set(string name, Vector3 value) => Parameters[name]?.SetValue(value);
    public void Set(string name, float x, float y, float z) => Parameters[name]?.SetValue(new Vector3(x, y, z));
    public void Set(string name, Vector4 value) => Parameters[name]?.SetValue(value);
    public void Set(string name, float x, float y, float z, float w) => Parameters[name]?.SetValue(new Vector4(x, y, z, w));
    public void Set(string name, in Matrix value) => Parameters[name]?.SetValue(value);
    public void Set(string name, float[] values) => Parameters[name]?.SetValue(values);
    public void Set(string name, Vector3[] values) => Parameters[name]?.SetValue(values);
    public void Set(string name, Matrix[] values) => Parameters[name]?.SetValue(values);

    protected override void OnApply()
    {
        m_world?.SetValue(World);
        m_view?.SetValue(View);
        m_projection?.SetValue(Projection);
        for (int unit = 0; unit < kUnits; ++unit)
            if (m_textures[unit] is { IsDisposed: false } texture)
#if FNA
                GraphicsDevice.Textures[unit] = texture;
#else
                m_samplers[unit]?.SetValue(texture);
#endif
    }
}

/// <summary>A picture drawn over a whole target with a program.</summary>
public static class ScreenPass
{
    private static readonly VertexPositionTexture[] s_corners =
    [
        new(new Vector3(-1.0f, 1.0f, 0.0f), new Vector2(0.0f, 0.0f)), new(new Vector3(1.0f, 1.0f, 0.0f), new Vector2(1.0f, 0.0f)),
        new(new Vector3(-1.0f, -1.0f, 0.0f), new Vector2(0.0f, 1.0f)), new(new Vector3(1.0f, -1.0f, 0.0f), new Vector2(1.0f, 1.0f)),
    ];

    public static void Draw(GraphicsDevice device, RenderTarget2D? target, Texture2D source, ShaderProgram program, SamplerState sampler,
        BlendState? blend = null)
    {
        device.SetRenderTarget(target);
        device.BlendState = blend ?? BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.None;
        device.RasterizerState = RasterizerState.CullNone;
        device.SamplerStates[0] = sampler;
        program.SetTexture(0, source);
        program.CurrentTechnique.Passes[0].Apply();
        device.DrawUserPrimitives(PrimitiveType.TriangleStrip, s_corners, 0, 2);
    }
}
