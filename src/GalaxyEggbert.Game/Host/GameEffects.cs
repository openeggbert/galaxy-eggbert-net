using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The passes around the world's picture at High and Ultra. They are not ported yet: nothing is drawn into a target.</summary>
public sealed partial class GalaxyEggbertGame
{
    /// <summary>Directs the world's drawing into the effects' own target; false: it goes straight on the screen.</summary>
    private bool BeginEffects(GraphicsDevice device, WorldRenderAssets assets) => false;

    /// <summary>Brings the world from the effects' target to the screen.</summary>
    private void EndEffects(GraphicsDevice device) { }
}
