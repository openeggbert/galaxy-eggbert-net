using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The passes round the world's picture at the levels above Off: the shadow map before it, the finish after it.</summary>
public sealed partial class GalaxyEggbertGame
{
    private static readonly Color kSkyClear = new(0, 35, 98);

    /// <summary>Directs the world's drawing into the effects' own target; false: it goes straight on the screen.</summary>
    private bool BeginEffects(GraphicsDevice device, WorldRenderAssets assets)
    {
        var effects = sceneFrame_.Effects;
        worldRenderer_.RenderShadowMap(device, sceneFrame_, assets);
        bool finish = (effects.Smoothing || effects.Glow) && postProcess_.Begin(device, kSkyClear);
        if (!finish && effects.Enabled) device.Clear(kSkyClear); // the screen again after the shadow map
        return finish;
    }

    /// <summary>Brings the world from the effects' target to the screen.</summary>
    private void EndEffects(GraphicsDevice device) => postProcess_.End(device, sceneFrame_.Effects.Glow);
}
