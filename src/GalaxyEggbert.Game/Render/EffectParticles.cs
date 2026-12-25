using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

public struct EffectParticle()
{
    public SceneSheet Sheet = SceneSheet.Explo;
    public UvRect Uv;
    public Vector3 Position, Velocity;
    public float Size = 0.4f, Growth, Rotation, Spin, Gravity, Drag = 1.0f;
    /// <summary>The object it stands for; -1: a burst's.</summary>
    public int SourceObject = -1;
    public int Age, Life = 30;
    public Color Tint = Color.White;
    /// <summary>Above 1 it shines at Ultra.</summary>
    public float Glow = 1.0f;
}

/// <summary>The particles that the explosions, splashes and sparks become at the levels above Off. Only a picture: moved by the game's ticks and
/// random by them alone, so that a replay looks the same.</summary>
public sealed class EffectParticles
{
    public const int kMaxParticles = 1500;

    private int m_tick = -1;
    private bool m_objectsFrozen;
    private readonly List<EffectParticle> m_particles = [];

    /// <summary>The ticks that the last Advance went forward.</summary>
    public int Stepped { get; private set; }
    public int Tick => m_tick;
    public int Count => m_particles.Count;

    private static float Random(int objectIndex, int tick, int piece, int channel)
    {
        unchecked
        {
            ulong z = (uint)objectIndex * 0x9E3779B97F4A7C15ul ^ (uint)tick * 0xC2B2AE3D27D4EB4Ful ^
                      (ulong)(piece * 131 + channel) * 0x165667B19E3779F9ul;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ul;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBul;
            z ^= z >> 31;
            return (float)(z >> 40) / (1ul << 24);
        }
    }

    private static float Between(float a, float b, float t) => a + (b - a) * t;

    private static Vector3 Direction(float u, float v)
    {
        float z = u * 2.0f - 1.0f;
        float r = MathF.Sqrt(Std.Max(0.0f, 1.0f - z * z));
        float a = v * 6.28318530718f;
        return new Vector3(r * MathF.Cos(a), z, r * MathF.Sin(a));
    }

    public void Clear()
    {
        m_particles.Clear();
        m_tick = -1;
        Stepped = 0;
        m_objectsFrozen = false;
    }

    private static void Step(ref EffectParticle p)
    {
        p.Velocity *= p.Drag;
        p.Velocity.Y -= p.Gravity;
        p.Position += p.Velocity;
        p.Size = Std.Max(0.02f, p.Size + p.Growth);
        p.Rotation += p.Spin;
        ++p.Age;
    }

    public void Advance(int tick, bool freezeObjects = false)
    {
        m_objectsFrozen = freezeObjects;
        if (m_tick < 0 || tick < m_tick)
        {
            m_particles.Clear();
            m_tick = tick;
            Stepped = 0;
            return;
        }
        Stepped = Std.Min(tick - m_tick, 60);
        m_tick = tick;
        var particles = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(m_particles);
        int kept = particles.Length;
        for (int step = 0; step < Stepped; ++step)
        {
            int next = 0;
            for (int i = 0; i < kept; ++i)
            {
                ref var p = ref particles[i];
                if (!(m_objectsFrozen && p.SourceObject >= 0)) Step(ref p);
                if (p.Age < p.Life) particles[next++] = p;
            }
            kept = next;
        }
        m_particles.RemoveRange(kept, m_particles.Count - kept);
    }

    /// <summary>An effect's object is there: the particles it gives in the ticks since the last frame.</summary>
    public void Feed(int objectIndex, ParticleKind kind, SceneSheet sheet, UvRect uv, Vector3 center)
    {
        if (m_objectsFrozen)
        {
            if (m_particles.Exists(p => p.SourceObject == objectIndex)) return;
            int count = m_particles.Count;
            Emit(objectIndex, m_tick, kind, sheet, uv, center, 1, Color.White);
            if (m_particles.Count > count) m_particles[^1] = m_particles[^1] with { SourceObject = objectIndex };
            return;
        }
        for (int back = Stepped - 1; back >= 0; --back)
        {
            int before = m_particles.Count;
            Emit(objectIndex, m_tick - back, kind, sheet, uv, center, -1, Color.White);
            foreach (ref var p in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(m_particles)[before..])
                for (int step = 0; step < back; ++step) Step(ref p);
        }
    }

    public void Burst(ParticleKind kind, int seed, SceneSheet sheet, UvRect uv, Vector3 center, int count, Color? tint = null)
    {
        if (Stepped > 0 && count > 0) Emit(100000 + seed, m_tick, kind, sheet, uv, center, count, tint ?? Color.White);
    }

    /// <summary>How many times a period went by since the last frame.</summary>
    public int Crossed(int period, int phase = 0)
    {
        if (period <= 0 || Stepped <= 0) return 0;
        int FloorDiv(int value) => value >= 0 ? value / period : -((-value + period - 1) / period);
        return FloorDiv(m_tick - phase) - FloorDiv(m_tick - Stepped - phase);
    }

    private void Emit(int objectIndex, int tick, ParticleKind kind, SceneSheet sheet, UvRect uv, Vector3 center, int burst, Color tint)
    {
        if (m_particles.Count >= kMaxParticles) return;
        int count = burst >= 0 ? burst : kind switch
        {
            ParticleKind.Fire => 1 + (tick % 2 == 0 ? 1 : 0),
            ParticleKind.Splash => 2,
            ParticleKind.Sparkle => tick % 2 == 0 ? 1 : 0,
            _ => 0,
        };
        for (int piece = 0; piece < count; ++piece)
        {
            float R(int channel) => Random(objectIndex, tick, piece, channel);
            var p = new EffectParticle { SourceObject = burst < 0 ? objectIndex : -1, Sheet = sheet, Uv = uv, Tint = tint };
            var direction = Direction(R(0), R(1));
            p.Rotation = R(2) * 6.28318530718f;
            p.Spin = Between(-0.12f, 0.12f, R(3));
            switch (kind)
            {
                case ParticleKind.Fire:
                    p.Position = center + direction * Between(0.05f, 0.2f, R(4));
                    p.Velocity = direction * Between(0.025f, 0.06f, R(5)) + new Vector3(0.0f, 0.01f, 0.0f);
                    p.Drag = 0.92f;
                    p.Gravity = -0.001f;
                    p.Size = Between(0.28f, 0.46f, R(6));
                    p.Growth = 0.008f;
                    p.Life = (int)Between(14.0f, 26.0f, R(7));
                    p.Glow = 2.5f;
                    break;
                case ParticleKind.Splash:
                    p.Position = center + new Vector3(direction.X * 0.25f, -0.2f, direction.Z * 0.25f);
                    p.Velocity = new Vector3(direction.X * 0.035f, Between(0.07f, 0.13f, R(5)), direction.Z * 0.035f);
                    p.Drag = 0.985f;
                    p.Gravity = 0.0085f;
                    p.Size = Between(0.32f, 0.5f, R(6));
                    p.Growth = -0.003f;
                    p.Life = (int)Between(20.0f, 30.0f, R(7));
                    break;
                case ParticleKind.Sparkle:
                    p.Position = center + direction * 0.15f;
                    p.Velocity = direction * 0.02f + new Vector3(0.0f, 0.01f, 0.0f);
                    p.Drag = 0.95f;
                    p.Gravity = -0.0004f;
                    p.Size = Between(0.22f, 0.36f, R(6));
                    p.Growth = -0.008f;
                    p.Life = (int)Between(16.0f, 26.0f, R(7));
                    p.Glow = 3.0f;
                    break;
                case ParticleKind.Dust:
                    p.Position = center + new Vector3(direction.X * 0.25f, 0.05f, direction.Z * 0.25f);
                    p.Velocity = new Vector3(direction.X * Between(0.018f, 0.04f, R(5)), Between(0.006f, 0.02f, R(4)),
                        direction.Z * Between(0.018f, 0.04f, R(5)));
                    p.Drag = 0.9f;
                    p.Gravity = -0.0004f;
                    p.Size = Between(0.5f, 0.75f, R(6));
                    p.Growth = 0.012f;
                    p.Life = (int)Between(18.0f, 30.0f, R(7));
                    break;
                case ParticleKind.Bubble:
                    p.Position = center + new Vector3(direction.X * 0.12f, 0.0f, direction.Z * 0.12f);
                    p.Velocity = new Vector3(direction.X * 0.006f, Between(0.018f, 0.03f, R(5)), direction.Z * 0.006f);
                    p.Gravity = -0.0006f;
                    p.Size = Between(0.5f, 0.75f, R(6));
                    p.Growth = 0.002f;
                    p.Spin = 0.0f;
                    p.Life = (int)Between(40.0f, 60.0f, R(7));
                    break;
                case ParticleKind.Ember:
                    p.Position = center + new Vector3(Between(-0.45f, 0.45f, R(4)), 0.0f, Between(-0.45f, 0.45f, R(8)));
                    p.Velocity = new Vector3(direction.X * 0.008f, Between(0.02f, 0.04f, R(5)), direction.Z * 0.008f);
                    p.Drag = 0.985f;
                    p.Gravity = -0.0002f;
                    p.Size = Between(0.45f, 0.65f, R(6));
                    p.Growth = -0.006f;
                    p.Life = (int)Between(35.0f, 55.0f, R(7));
                    p.Glow = 3.0f;
                    break;
                case ParticleKind.Flash:
                    p.Position = center + direction * 0.1f;
                    p.Velocity = direction * Between(0.05f, 0.09f, R(5));
                    p.Drag = 0.9f;
                    p.Size = Between(0.6f, 0.9f, R(6));
                    p.Growth = -0.015f;
                    p.Life = (int)Between(18.0f, 28.0f, R(7));
                    p.Glow = 3.5f;
                    break;
            }
            m_particles.Add(p);
        }
    }

    /// <summary>The particles as pictures turned to the camera, by sheet; `lag` ticks (a part of one) back along their way.</summary>
    public void Append(List<SceneBillboardBatch> batches, Vector3 right, Vector3 up, float lag = 0.0f)
    {
        foreach (var p in m_particles)
        {
            var batch = batches.Find(b => b.Sheet == p.Sheet);
            if (batch == null) batches.Add(batch = new SceneBillboardBatch { Sheet = p.Sheet });
            float t = (float)p.Age / Std.Max(1, p.Life);
            float alpha = t < 0.5f ? 1.0f : 1.0f - (t - 0.5f) * 2.0f;
            float back = m_objectsFrozen && p.SourceObject >= 0 ? 0.0f : lag;
            float size = Std.Max(0.01f, p.Size - p.Growth * back);
            batch.Quads.Add(new SceneQuad
            {
                Center = p.Position - p.Velocity * back, Size = new Vector2(size, size), Right = right, Up = up, Uv = p.Uv,
                Rotation = p.Rotation - p.Spin * back, Glow = p.Glow,
                Color = new Color(p.Tint.R, p.Tint.G, p.Tint.B, Std.Lround(Std.Clamp(alpha, 0.0f, 1.0f) * 255.0f)),
            });
        }
    }
}
