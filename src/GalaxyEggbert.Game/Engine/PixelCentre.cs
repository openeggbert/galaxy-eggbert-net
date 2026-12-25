using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Engine;

/// <summary>
/// XNA on Direct3D 9 has its pixels' centres on whole coordinates, FNA between them. The original's engine keeps XNA's rule for all that it
/// draws besides sprites, moving the picture by 63/128 of a pixel (just under a half, so that an edge does not fall on a centre).
/// </summary>
public static class PixelCentre
{
    private const float kScale = 63.0f / 64.0f;

    public static Matrix Apply(in Matrix projection, int width, int height) =>
        projection * Matrix.CreateTranslation(kScale / width, -kScale / height, 0.0f);

    public static Matrix Apply(in Matrix projection, GraphicsDevice device) =>
        Apply(projection, device.Viewport.Width, device.Viewport.Height);
}
