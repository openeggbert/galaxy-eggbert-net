using System;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The moving water and the glowing lava of the levels from Medium up.</summary>
public sealed class SurfaceShaders : IDisposable
{
    private bool m_tried, m_ultraTried, m_ultraActive;
    private ShaderProgram? m_water, m_lava, m_ultraWater, m_ultraLava;

    /// <summary>null: the stock effect draws it.</summary>
    public ShaderProgram? Water => m_ultraActive ? m_ultraWater : m_water;
    public ShaderProgram? Lava => m_ultraActive ? m_ultraLava : m_lava;

    public void Dispose()
    {
        m_water?.Dispose();
        m_lava?.Dispose();
        m_ultraWater?.Dispose();
        m_ultraLava?.Dispose();
    }

    public bool Prepare(GraphicsDevice device)
    {
        if (!m_tried)
        {
            m_tried = true;
            m_water = ShaderProgram.Load(device, "Water");
            m_lava = ShaderProgram.Load(device, "Lava");
        }
        return m_water != null || m_lava != null;
    }

    private static void SetCommon(ShaderProgram program, BasicEffect terrain, SceneFrame frame)
    {
        program.World = terrain.World;
        program.View = frame.Camera.View;
        program.Projection = frame.Camera.Projection;
        program.SetTexture(0, terrain.Texture);
        program.Set("uLightDir", SceneShaders.SunDirection);
        program.Set("uLight", kTerrainLight.Ambient, kTerrainLight.Diffuse);
        program.Set("uCamera", frame.Camera.Position);
        var effects = frame.Effects;
        program.Set("uFogColor", effects.FogColor);
        program.Set("uFog", effects.FogStart, effects.FogEnd, effects.Enabled ? 1.0f : 0.0f);
        program.Set("uSky", effects.FogColor);
        program.Set("uTime", effects.Seconds);
        program.Set("uWater1", effects.Water[0]);
        program.Set("uWater2", effects.Water[1]);
    }

    public void Update(GraphicsDevice device, BasicEffect terrain, SceneFrame frame, UltraSceneAssets? ultra)
    {
        m_ultraActive = false;
        if (ultra?.Environment != null && frame.Effects.Ultra)
        {
            if (!m_ultraTried)
            {
                m_ultraTried = true;
                m_ultraWater = ShaderProgram.Load(device, "WaterUltra");
                m_ultraLava = ShaderProgram.Load(device, "LavaUltra");
            }
            m_ultraActive = m_ultraWater != null && m_ultraLava != null;
            if (m_ultraActive)
            {
                foreach (var program in (ShaderProgram[])[m_ultraWater!, m_ultraLava!])
                {
                    SetCommon(program, terrain, frame);
                    program.SetTexture(3, ultra.Environment);
                    program.Set("uEnvInfo", SceneShaders.SkyRepeats(frame.Camera), Std.Max(0, ultra.EnvironmentLevels - 1), 0.0f, 0.0f);
                }
                return;
            }
        }
        if (m_water != null) SetCommon(m_water, terrain, frame);
        if (m_lava != null) SetCommon(m_lava, terrain, frame);
    }
}
