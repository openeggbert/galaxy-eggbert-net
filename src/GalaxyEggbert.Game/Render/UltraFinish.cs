using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The sun for Ultra's fog: its shadow map's two cascades and the way its light goes.</summary>
public struct UltraSun
{
    public Texture2D? ShadowNear, ShadowFar;
    public Matrix NearViewProjection, FarViewProjection;
    public bool Shadowed;
    public Vector3 Direction;
}

/// <summary>Ultra's finish: the world drawn in high dynamic range at the window's own resolution, then put on the screen as a film camera would
/// expose it: reflections and air, the exposure that follows the picture's brightness, a wide glow, ACES tonemapping, a colour table for each
/// world, anti-aliasing over the frames, a lens. Everything stays on the graphics card; the passes read their texels one by one, for a target of
/// half floats is only sampled whole.</summary>
public sealed class UltraFinish : IDisposable
{
    private const int kBloomLevels = 6;

    private bool m_failed, m_exposureFresh = true, m_gradeReady, m_geometryValid, m_historyValid, m_previousValid;
    private int m_width, m_height, m_exposureIndex, m_historyIndex;
    private Matrix m_projection, m_previousViewProjection;
    private long m_previousTime;
    /// <summary>GALAXY_ULTRA_FRAME holds the frame's index, and with it the noise and the samples: for comparing pictures.</summary>
    private static readonly int s_heldFrame = SaveData.Atoi(Environment.GetEnvironmentVariable("GALAXY_ULTRA_FRAME") ?? "-1");
    private uint m_frame = s_heldFrame < 0 ? 0u : (uint)s_heldFrame;

    /// <summary>Makes the next frame this one: the noise and the samples come from the index.</summary>
    public void HoldFrame(int frame)
    {
        if (s_heldFrame < 0) m_frame = (uint)frame;
    }
    private Vector3 m_gradeSky;

    private RenderTarget2D? m_scene, m_graded, m_geometry, m_occlusionRaw, m_occlusionAcross, m_occlusionSmooth, m_reflection, m_air;
    private readonly RenderTarget2D?[] m_luminance = new RenderTarget2D?[4], m_exposure = new RenderTarget2D?[2];
    private readonly RenderTarget2D?[] m_bloom = new RenderTarget2D?[kBloomLevels], m_history = new RenderTarget2D?[2];
    private Texture2D? m_grade;

    private static readonly string[] kPrograms =
    [
        "LogLuminance", "Reduce", "Adapt", "BloomBright", "BloomDown", "BloomUp", "Tonemap", "Occlusion", "OcclusionBlur", "Reflections", "Air",
        "Temporal", "Lens", "Fxaa",
    ];
    private readonly ShaderProgram?[] m_programs = new ShaderProgram?[kPrograms.Length];
    private ShaderProgram LogLuminance => m_programs[0]!;
    private ShaderProgram Reduce => m_programs[1]!;
    private ShaderProgram Adapt => m_programs[2]!;
    private ShaderProgram BloomBright => m_programs[3]!;
    private ShaderProgram BloomDown => m_programs[4]!;
    private ShaderProgram BloomUp => m_programs[5]!;
    private ShaderProgram Tonemap => m_programs[6]!;
    private ShaderProgram Occlusion => m_programs[7]!;
    private ShaderProgram OcclusionBlur => m_programs[8]!;
    private ShaderProgram Reflections => m_programs[9]!;
    private ShaderProgram Air => m_programs[10]!;
    private ShaderProgram Temporal => m_programs[11]!;
    private ShaderProgram Lens => m_programs[12]!;
    private ShaderProgram Fxaa => m_programs[13]!;

    private readonly SamplerState?[] m_savedSamplers = new SamplerState?[7];

    public void Dispose()
    {
        DisposeTargets();
        foreach (var program in m_programs) program?.Dispose();
        m_grade?.Dispose();
    }

    private void DisposeTargets()
    {
        foreach (var target in (RenderTarget2D?[])
                 [m_scene, m_graded, m_geometry, m_occlusionRaw, m_occlusionAcross, m_occlusionSmooth, m_reflection, m_air, .. m_luminance, .. m_exposure, .. m_bloom, .. m_history])
            target?.Dispose();
        m_scene = null;
    }

    private bool Prepare(GraphicsDevice device, int width, int height)
    {
        if (m_failed) return false;
        if (m_programs[^1] == null)
        {
            for (int i = 0; i < kPrograms.Length; ++i) m_failed |= (m_programs[i] = ShaderProgram.Load(device, kPrograms[i])) == null;
            if (m_failed) return false;
        }
        if (width == m_width && height == m_height && m_scene != null) return true;
        try
        {
            DisposeTargets();
            RenderTarget2D Target(int w, int h, SurfaceFormat format, bool depth = false) => new(device, Std.Max(1, w), Std.Max(1, h), false, format,
                depth ? DepthFormat.Depth24Stencil8 : DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
#if FNA
            const SurfaceFormat hdr = SurfaceFormat.HdrBlendable;
#else
            const SurfaceFormat hdr = SurfaceFormat.HalfVector4; // what HdrBlendable is; neither engine takes that name for a target
#endif
            m_scene = Target(width, height, hdr, true);
            for (int i = 0, size = 64; i < m_luminance.Length; ++i, size /= 4) m_luminance[i] = Target(size, size, hdr);
            for (int i = 0; i < 2; ++i) m_exposure[i] = Target(1, 1, hdr);
            for (int i = 0; i < kBloomLevels; ++i) m_bloom[i] = Target(width >> (i + 1), height >> (i + 1), hdr);
            m_graded = Target(width, height, SurfaceFormat.Color);
            // Whole floats: a half float's depth is a few hundredths of a block coarse far off, and surfaces saw occluders in themselves.
            m_geometry = Target(width, height, SurfaceFormat.Vector4, true);
            m_occlusionRaw = Target(width, height, SurfaceFormat.Color);
            m_occlusionSmooth = Target(width, height, SurfaceFormat.Color);
            m_occlusionAcross = Target(width, height, SurfaceFormat.Color);
            m_reflection = Target(width, height, hdr);
            m_air = Target(width / 2, height / 2, hdr);
            for (int i = 0; i < 2; ++i) m_history[i] = Target(width, height, SurfaceFormat.Color);
            m_historyValid = m_geometryValid = false;
            m_width = width;
            m_height = height;
            m_exposureFresh = true;
            return true;
        }
        catch (Exception error)
        {
            Console.WriteLine($"GalaxyEggbertCNA: 3D effects: no HDR render targets ({error.Message}), Ultra drawn as High.");
            m_failed = true;
            m_scene = null;
            return false;
        }
    }

    /// <summary>What is drawn from now on goes into the scene's target, cleared with its depth; false: the device cannot.</summary>
    public bool Begin(GraphicsDevice device, Color clear, int width, int height)
    {
        if (width <= 0 || height <= 0 || !Prepare(device, width, height)) return false;
        device.SetRenderTarget(m_scene);
        device.Clear(clear);
        return true;
    }

    private static float Halton(int index, int radix)
    {
        float f = 1.0f, r = 0.0f;
        for (int i = index; i > 0; i /= radix)
        {
            f /= radix;
            r += f * (i % radix);
        }
        return r;
    }

    /// <summary>The frame's projection moved by a fraction of a pixel, another one each frame (Halton 2, 3): the samples of the anti-aliasing.</summary>
    public Matrix Jitter(Matrix projection, int width, int height)
    {
        m_projection = projection;
        if (width <= 0 || height <= 0) return projection;
        int index = (int)(m_frame % 8u) + 1;
        projection.M31 -= (Halton(index, 2) - 0.5f) * 2.0f / width;
        projection.M32 -= (Halton(index, 3) - 0.5f) * 2.0f / height;
        return projection;
    }

    /// <summary>The target for what each pixel shows; drawn into before Begin().</summary>
    public bool BeginGeometry(GraphicsDevice device, int width, int height)
    {
        m_geometryValid = false;
        if (width <= 0 || height <= 0 || !Prepare(device, width, height)) return false;
        device.SetRenderTarget(m_geometry);
        device.Clear(new Color(0, 0, 0, 0)); // depth 0: nothing (the sky)
        return true;
    }

    private void SetCamera(ShaderProgram program, SceneFrame frame)
    {
        var projection = frame.Camera.Projection; // what the scene was drawn with
        program.Set("uTanHalf", 1.0f / projection.M11, 1.0f / projection.M22);
        program.Set("uFrame", (float)(m_frame % 64));
    }

    private static void Pass(GraphicsDevice device, RenderTarget2D? target, Texture2D source, ShaderProgram program, SamplerState? sampler = null,
        BlendState? blend = null)
    {
        program.Set("uSize", source.Width, source.Height);
        program.Set("uTarget", target?.Width ?? device.PresentationParameters.BackBufferWidth, target?.Height ?? device.PresentationParameters.BackBufferHeight);
        ScreenPass.Draw(device, target, source, program, sampler ?? SamplerState.PointClamp, blend);
    }

    /// <summary>The screen's occlusion of the geometry just drawn: the ambient one (r) and the sun's contact shadow (g), smoothed.</summary>
    public Texture2D EndGeometry(GraphicsDevice device, SceneFrame frame, Vector3 sunDirection)
    {
        var (blend, depth, raster, sampler) = (device.BlendState, device.DepthStencilState, device.RasterizerState, device.SamplerStates[1]);
        device.SamplerStates[1] = SamplerState.PointClamp;
        SetCamera(Occlusion, frame);
        var toSun = Vector3.TransformNormal(-sunDirection, frame.Camera.View);
        Occlusion.Set("uSunView", toSun / MathF.Sqrt(toSun.X * toSun.X + toSun.Y * toSun.Y + toSun.Z * toSun.Z));
        Occlusion.Set("uUpView", Vector3.TransformNormal(Vector3.Up, frame.Camera.View));
        Pass(device, m_occlusionRaw, m_geometry!, Occlusion);
        OcclusionBlur.SetTexture(1, m_geometry);
        OcclusionBlur.Set("uStep", 1.0f, 0.0f);
        Pass(device, m_occlusionAcross, m_occlusionRaw!, OcclusionBlur);
        OcclusionBlur.Set("uStep", 0.0f, 1.0f);
        Pass(device, m_occlusionSmooth, m_occlusionAcross!, OcclusionBlur);
        device.SetRenderTarget(null);
        (device.BlendState, device.DepthStencilState, device.RasterizerState, device.SamplerStates[1]) = (blend, depth, raster, sampler);
        m_geometryValid = true;
        return m_occlusionSmooth!;
    }

    private void Expose(GraphicsDevice device)
    {
        Pass(device, m_luminance[0], m_scene!, LogLuminance);
        for (int i = 1; i < m_luminance.Length; ++i) Pass(device, m_luminance[i], m_luminance[i - 1]!, Reduce);
        int next = 1 - m_exposureIndex;
        Adapt.Set("uRate", m_exposureFresh ? 1.0f : 0.04f); // about a second to follow a change
        Adapt.SetTexture(1, m_exposure[m_exposureIndex]);
        Pass(device, m_exposure[next], m_luminance[^1]!, Adapt);
        m_exposureIndex = next;
        m_exposureFresh = false;
    }

    private void Glow(GraphicsDevice device)
    {
        BloomBright.SetTexture(1, m_exposure[m_exposureIndex]);
        Pass(device, m_bloom[0], m_scene!, BloomBright);
        for (int i = 1; i < kBloomLevels; ++i) Pass(device, m_bloom[i], m_bloom[i - 1]!, BloomDown);
        BloomUp.Set("uWeight", 0.85f);
        for (int i = kBloomLevels - 1; i > 0; --i) Pass(device, m_bloom[i - 1], m_bloom[i]!, BloomUp, null, BlendState.Additive);
    }

    private void UpdateGrade(GraphicsDevice device, Vector3 sky)
    {
        if (m_grade != null && m_gradeReady && sky == m_gradeSky) return;
        const int n = SkyEnvironment.kGradeTableSize;
        var table = SkyEnvironment.BuildGradeTable(sky);
        for (int i = 3; i < table.Length; i += 4) table[i] = 255;
        m_grade ??= new Texture2D(device, n * n, n);
        m_grade.SetData(table);
        m_gradeSky = sky;
        m_gradeReady = true;
    }

    private static readonly int s_debug = SaveData.Atoi(Environment.GetEnvironmentVariable("GALAXY_ULTRA_DEBUG") ?? "0");

    /// <summary>Brings the scene from its target onto the screen.</summary>
    public void End(GraphicsDevice device, SceneFrame frame, in UltraSun sun)
    {
        var (blend, depth, raster) = (device.BlendState, device.DepthStencilState, device.RasterizerState);
        var samplers = device.SamplerStates;
        for (int i = 0; i < m_savedSamplers.Length; ++i) m_savedSamplers[i] = samplers[i];
        for (int i = 1; i < m_savedSamplers.Length; ++i) samplers[i] = i == 3 ? SamplerState.LinearClamp : SamplerState.PointClamp;

        if (m_geometryValid)
        {
            SetCamera(Reflections, frame);
            Reflections.SetTexture(1, m_geometry);
            Pass(device, m_reflection, m_scene!, Reflections);

            SetCamera(Air, frame);
            Air.Set("uInvView", Matrix.Invert(frame.Camera.View));
            Air.Set("uLightNear", sun.NearViewProjection);
            Air.Set("uLightFar", sun.FarViewProjection);
            Air.Set("uSunDir", sun.Direction);
            // The sun's light in the air is as bright as the world's sky: a night's air holds almost none of it.
            var haze = frame.Effects.FogColor;
            float daylight = Std.Clamp((0.2126f * haze.X + 0.7152f * haze.Y + 0.0722f * haze.Z) * 2.0f, 0.1f, 1.0f);
            Air.Set("uSunColor", kUltraSun * daylight, kUltraSun * 0.95f * daylight, kUltraSun * 0.85f * daylight);
            Air.Set("uFogColor", MathF.Pow(haze.X, 2.2f), MathF.Pow(haze.Y, 2.2f), MathF.Pow(haze.Z, 2.2f));
            bool shadowed = sun is { Shadowed: true, ShadowNear: not null, ShadowFar: not null };
            // A thin haze, thicker below Blupi's level (three blocks under his camera's target).
            Air.Set("uFogInfo", 0.014f, 0.1f, frame.Camera.Target.Y - 3.0f, shadowed ? 1.0f : 0.0f);
            Air.SetTexture(1, shadowed ? sun.ShadowNear : m_reflection);
            Air.SetTexture(2, shadowed ? sun.ShadowFar : m_reflection);
            Pass(device, m_air, m_geometry!, Air);
        }
        else
        {
            device.SetRenderTarget(m_reflection);
            device.Clear(new Color(0, 0, 0, 0));
            device.SetRenderTarget(m_air);
            device.Clear(new Color(0, 0, 0, 255)); // no air: all left through
        }
        Expose(device);
        Glow(device);
        UpdateGrade(device, frame.Effects.FogColor);
        Tonemap.SetTexture(1, m_bloom[0]);
        Tonemap.SetTexture(2, m_exposure[m_exposureIndex]);
        Tonemap.SetTexture(3, m_grade);
        Tonemap.SetTexture(4, m_reflection);
        Tonemap.SetTexture(5, m_geometryValid ? m_occlusionSmooth : m_reflection);
        Tonemap.SetTexture(6, m_air);
        Tonemap.Set("uBloomSize", m_bloom[0]!.Width, m_bloom[0]!.Height);
        Tonemap.Set("uAirSize", m_air!.Width, m_air.Height);
        Tonemap.Set("uBloomStrength", 0.12f);
        Tonemap.Set("uDebug", (float)s_debug);
        Pass(device, m_graded, m_scene!, Tonemap);

        var viewProjection = frame.Camera.View * m_projection;
        if (m_geometryValid)
        {
            var inverseView = Matrix.Invert(frame.Camera.View);
            var result = m_history[1 - m_historyIndex]!;
            samplers[1] = SamplerState.LinearClamp;
            SetCamera(Temporal, frame);
            Temporal.Set("uInvView", inverseView);
            Temporal.Set("uPrevViewProj", m_previousViewProjection);
            Temporal.Set("uHistoryValid", m_historyValid && !frame.Effects.Capture ? 1.0f : 0.0f);
            Temporal.SetTexture(1, m_history[m_historyIndex]);
            Temporal.SetTexture(2, m_geometry);
            Pass(device, result, m_graded!, Temporal);
            m_historyIndex = 1 - m_historyIndex;
            m_historyValid = true;

            samplers[1] = SamplerState.PointClamp;
            SetCamera(Lens, frame);
            Lens.Set("uInvView", inverseView);
            Lens.Set("uPrevViewProj", m_previousViewProjection);
            var away = frame.Camera.Target - frame.Camera.Position;
            float focus = MathF.Sqrt(away.X * away.X + away.Y * away.Y + away.Z * away.Z);
            // Sharp to twelve blocks past Blupi; at most 5 pixels of a 1080-line screen's blur.
            Lens.Set("uFocus", focus, 12.0f, 5.0f * m_height / 1080.0f, 1.0f);
            // Half a 60 Hz frame's shutter whatever the frame's own length.
            long now = Stopwatch.GetTimestamp();
            float seconds = m_previousValid ? (float)Stopwatch.GetElapsedTime(m_previousTime, now).TotalSeconds : 1.0f / 60.0f;
            m_previousTime = now;
            float shutter = Std.Clamp(0.5f * (1.0f / 60.0f) / Std.Max(seconds, 1.0f / 240.0f), 0.0f, 0.5f);
            Lens.Set("uMotion", shutter, m_previousValid && !frame.Effects.Capture ? 1.0f : 0.0f);
            Lens.Set("uGrain", 0.035f);
            Lens.SetTexture(1, m_geometry);
            Pass(device, null, result, Lens, SamplerState.LinearClamp);
        }
        else
        {
            m_historyValid = false;
            Fxaa.Set("uTexel", 1.0f / m_width, 1.0f / m_height);
            Pass(device, null, m_graded!, Fxaa, SamplerState.LinearClamp);
        }
        m_previousViewProjection = viewProjection;
        m_previousValid = true;

        (device.BlendState, device.DepthStencilState, device.RasterizerState) = (blend, depth, raster);
        for (int i = 0; i < m_savedSamplers.Length; ++i) samplers[i] = m_savedSamplers[i]!;
        m_geometryValid = false;
        if (s_heldFrame < 0) ++m_frame;
    }
}
