using GalaxyEggbert.Def;

namespace GalaxyEggbert.Game;

/// <summary>What the effects' particles are.</summary>
public enum ParticleKind
{
    /// <summary>A blast of the explosions.</summary>
    Fire,
    Splash,
    Sparkle,
    /// <summary>Where he lands or runs.</summary>
    Dust,
    /// <summary>Rising from him under water.</summary>
    Bubble,
    /// <summary>A spark from the lava.</summary>
    Ember,
    /// <summary>The stars as he teleports.</summary>
    Flash,
}

public static class ParticleKinds
{
    /// <summary>The particles an effect object becomes; null keeps its picture alone.</summary>
    public static ParticleKind? EffectParticleKind(ObjectType type) => (int)type switch
    {
        >= 8 and <= 11 => ParticleKind.Fire,
        14 or 15 or 35 or (>= 98 and <= 100) => ParticleKind.Splash,
        39 or 41 or 42 or 57 or 58 or (>= 90 and <= 93) => ParticleKind.Sparkle,
        _ => null,
    };

    /// <summary>Whether the effect's own picture gives way to its particles; the sparkles keep it.</summary>
    public static bool ParticlesReplaceSprite(ParticleKind kind) => kind != ParticleKind.Sparkle;
}
