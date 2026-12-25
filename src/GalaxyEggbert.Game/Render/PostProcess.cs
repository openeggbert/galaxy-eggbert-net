using System;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The finish of Medium and High: the world drawn into a target, then onto the screen with its edges smoothed (FXAA) and, at High, what
/// shines glowing and the picture graded.</summary>
public sealed class PostProcess : IDisposable
{
    private bool m_failed;
    private int m_width, m_height;
    private RenderTarget2D? m_scene, m_bright, m_blur, m_graded;
    private ShaderProgram? m_brightPass, m_blurPass, m_composite, m_fxaa;

    public void Dispose()
    {
        DisposeTargets();
        m_brightPass?.Dispose();
        m_blurPass?.Dispose();
        m_composite?.Dispose();
        m_fxaa?.Dispose();
    }

    private void DisposeTargets()
    {
        m_scene?.Dispose();
        m_bright?.Dispose();
        m_blur?.Dispose();
        m_graded?.Dispose();
        m_scene = m_bright = m_blur = m_graded = null;
    }

    private bool Prepare(GraphicsDevice device, int width, int height)
    {
        if (m_failed) return false;
        if (m_composite == null)
        {
            m_brightPass = ShaderProgram.Load(device, "Bright");
            m_blurPass = ShaderProgram.Load(device, "Blur");
            m_composite = ShaderProgram.Load(device, "Composite");
            m_fxaa = ShaderProgram.Load(device, "Fxaa");
            m_failed = m_brightPass == null || m_blurPass == null || m_composite == null || m_fxaa == null;
            if (m_failed) return false;
        }
        if (width == m_width && height == m_height && m_scene != null) return true;
        try
        {
            DisposeTargets();
            m_scene = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
            int smallW = Std.Max(1, width / 4), smallH = Std.Max(1, height / 4);
            m_bright = new RenderTarget2D(device, smallW, smallH, false, SurfaceFormat.Color, DepthFormat.None);
            m_blur = new RenderTarget2D(device, smallW, smallH, false, SurfaceFormat.Color, DepthFormat.None);
            m_graded = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None);
            m_width = width;
            m_height = height;
            return true;
        }
        catch (Exception error)
        {
            Console.WriteLine($"GalaxyEggbertCNA: 3D effects: no render targets ({error.Message}), no glow.");
            m_failed = true;
            return false;
        }
    }

    /// <summary>What is drawn from now on goes into the target; false: straight on the screen, there is no finish.</summary>
    public bool Begin(GraphicsDevice device, Color clear)
    {
        int width = device.Viewport.Width, height = device.Viewport.Height;
        if (width <= 0 || height <= 0 || !Prepare(device, width, height)) return false;
        device.SetRenderTarget(m_scene);
        device.Clear(clear);
        return true;
    }

    public void End(GraphicsDevice device, bool glow)
    {
        var blend = device.BlendState;
        var depth = device.DepthStencilState;
        var raster = device.RasterizerState;
        var sampler = device.SamplerStates[0];
        var smoothed = m_scene!;
        if (glow)
        {
            ScreenPass.Draw(device, m_bright, m_scene!, m_brightPass!, SamplerState.LinearClamp);
            m_blurPass!.Set("uStep", 1.0f / m_bright!.Width, 0.0f);
            ScreenPass.Draw(device, m_blur, m_bright, m_blurPass, SamplerState.LinearClamp);
            m_blurPass.Set("uStep", 0.0f, 1.0f / m_bright.Height);
            ScreenPass.Draw(device, m_bright, m_blur!, m_blurPass, SamplerState.LinearClamp);
            m_composite!.SetTexture(1, m_bright);
            ScreenPass.Draw(device, m_graded, m_scene!, m_composite, SamplerState.LinearClamp);
            smoothed = m_graded!;
        }
        m_fxaa!.Set("uTexel", 1.0f / m_width, 1.0f / m_height);
        ScreenPass.Draw(device, null, smoothed, m_fxaa, SamplerState.LinearClamp);
        device.BlendState = blend;
        device.DepthStencilState = depth;
        device.RasterizerState = raster;
        device.SamplerStates[0] = sampler;
    }
}
