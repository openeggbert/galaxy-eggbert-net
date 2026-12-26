using System;
using System.Threading.Tasks;

namespace GalaxyEggbert.Game;

/// <summary>Ultra's terrain atlas: finer (twice the texels each way, a smooth curve through them), and with a surface: each texel's normal (its
/// brightness taken for its height), roughness, metalness and cavity.</summary>
public static class TerrainMaps
{
    private enum SurfaceClass { Plain, Metal, Stone, Wood, Paint }

    /// <summary>f(first, last) over the rows in bands, on up to eight threads.</summary>
    private static void ParallelRows(int rows, Action<int, int> f)
    {
        int threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        if (threads <= 1 || rows < 64)
        {
            f(0, rows);
            return;
        }
        int band = (rows + threads - 1) / threads;
        Parallel.For(0, threads, i =>
        {
            if (i * band < rows) f(i * band, Std.Min(rows, (i + 1) * band));
        });
    }

    private static float CatmullRom(float p0, float p1, float p2, float p3, float t) =>
        0.5f * (2.0f * p1 + (-p0 + p2) * t + (2.0f * p0 - 5.0f * p1 + 4.0f * p2 - p3) * t * t + (-p0 + 3.0f * p1 - 3.0f * p2 + p3) * t * t * t);

    private static float Luma(byte[] rgba, int i) => (0.2126f * rgba[i] + 0.7152f * rgba[i + 1] + 0.0722f * rgba[i + 2]) / 255.0f;

    private static byte Unit(float v) => (byte)Std.Lround(v * 255.0f);

    public static byte[] Upscale(byte[] rgba, int w, int h, int ow, int oh)
    {
        float scaleX = (float)w / ow, scaleY = (float)h / oh;
        var output = new byte[ow * oh * 4];
        float At(int x, int y, int c) => rgba[(Std.Clamp(y, 0, h - 1) * w + Std.Clamp(x, 0, w - 1)) * 4 + c];
        ParallelRows(oh, (firstRow, lastRow) =>
        {
            Span<float> rows = stackalloc float[4];
            for (int oy = firstRow; oy < lastRow; ++oy)
            {
                // The output texel's centre in the source's texel space.
                float sy = (oy + 0.5f) * scaleY - 0.5f;
                int y1 = (int)MathF.Floor(sy);
                float ty = sy - y1;
                for (int ox = 0; ox < ow; ++ox)
                {
                    float sx = (ox + 0.5f) * scaleX - 0.5f;
                    int x1 = (int)MathF.Floor(sx);
                    float tx = sx - x1;
                    for (int c = 0; c < 4; ++c)
                    {
                        for (int j = 0; j < 4; ++j)
                        {
                            int y = y1 - 1 + j;
                            rows[j] = CatmullRom(At(x1 - 1, y, c), At(x1, y, c), At(x1 + 1, y, c), At(x1 + 2, y, c), tx);
                        }
                        float v = CatmullRom(rows[0], rows[1], rows[2], rows[3], ty);
                        output[(oy * ow + ox) * 4 + c] = (byte)Math.Clamp(Std.Lround(v), 0, 255);
                    }
                }
            }
        });
        return output;
    }

    /// <summary>Twice each way, or as near as the greatest texture allows.</summary>
    public static (int Width, int Height) UpscaledSize(int w, int h, int limit = 4096)
    {
        float scale = Std.Min(2.0f, (float)limit / Std.Max(w, h));
        return (Std.Min(limit, (int)(w * scale)), Std.Min(limit, (int)(h * scale)));
    }

    /// <summary>What a tile is, from its texels' saturation, brightness, and the spread of brightness between neighbours.</summary>
    private static SurfaceClass ClassifyTile(byte[] rgba, int w, int x0, int y0, int x1, int y1)
    {
        double saturation = 0.0, luma = 0.0, busy = 0.0, hue = 0.0;
        long count = 0;
        for (int y = y0; y + 1 < y1; ++y)
            for (int x = x0; x + 1 < x1; ++x)
            {
                int t = (y * w + x) * 4;
                if (rgba[t + 3] < 128) continue;
                float r = rgba[t] / 255.0f, g = rgba[t + 1] / 255.0f, b = rgba[t + 2] / 255.0f;
                float high = Std.Max(r, Std.Max(g, b)), low = Std.Min(r, Std.Min(g, b));
                float light = Luma(rgba, t);
                saturation += high > 0.0f ? (high - low) / high : 0.0f;
                luma += light;
                busy += MathF.Abs(Luma(rgba, t + 4) - light) + MathF.Abs(Luma(rgba, t + w * 4) - light);
                hue += r > g && g > b && r - b > 0.12f ? 1.0 : 0.0; // brown
                ++count;
            }
        if (count == 0) return SurfaceClass.Plain;
        double n = count, s = saturation / n, l = luma / n, k = busy / n, brown = hue / n;
        // Metal only when plainly so: a stone taken for metal stood out dark among its neighbours.
        if (s < 0.08 && k < 0.03 && l > 0.45) return SurfaceClass.Metal;
        if (s < 0.25 && k >= 0.06) return SurfaceClass.Stone;
        if (brown > 0.6 && s > 0.25) return SurfaceClass.Wood;
        if (s >= 0.35 && k < 0.08) return SurfaceClass.Paint;
        return SurfaceClass.Plain;
    }

    /// <summary>The atlas's maps, texel for texel with it.</summary>
    /// <param name="pitch">The texels from tile to tile.</param>
    /// <returns>Normals in the texture's space (0..1); roughness, metalness, cavity.</returns>
    public static (byte[] Normals, byte[] Surface) BuildSurfaceMaps(byte[] rgba, int w, int h, int pitch, float strength = 3.0f)
    {
        var normals = new byte[w * h * 4];
        var surface = new byte[w * h * 4];
        // The height: brightness, softened over 3x3 (the texels' noise is not relief).
        var luma = new float[w * h];
        for (int i = 0; i < luma.Length; ++i) luma[i] = Luma(rgba, i * 4);
        float L(int x, int y) => luma[Std.Clamp(y, 0, h - 1) * w + Std.Clamp(x, 0, w - 1)];
        var height = new float[w * h];
        ParallelRows(h, (firstRow, lastRow) =>
        {
            for (int y = firstRow; y < lastRow; ++y)
                for (int x = 0; x < w; ++x)
                {
                    float sum = 0.0f;
                    for (int dy = -1; dy <= 1; ++dy)
                        for (int dx = -1; dx <= 1; ++dx)
                            sum += L(x + dx, y + dy) * (dx == 0 && dy == 0 ? 4.0f : dx == 0 || dy == 0 ? 2.0f : 1.0f);
                    height[y * w + x] = sum / 16.0f;
                }
        });
        float H(int x, int y) => height[Std.Clamp(y, 0, h - 1) * w + Std.Clamp(x, 0, w - 1)];
        int columns = Std.Max(1, w / Std.Max(1, pitch)), rows = Std.Max(1, h / Std.Max(1, pitch));
        var classes = new SurfaceClass[columns * rows];
        for (int ty = 0; ty < rows; ++ty)
            for (int tx = 0; tx < columns; ++tx)
                classes[ty * columns + tx] = ClassifyTile(rgba, w, tx * pitch, ty * pitch, Std.Min(w, (tx + 1) * pitch), Std.Min(h, (ty + 1) * pitch));
        ParallelRows(h, (firstRow, lastRow) =>
        {
            ReadOnlySpan<float> rough = [0.7f, 0.32f, 0.85f, 0.65f, 0.38f];
            ReadOnlySpan<float> metal = [0.0f, 0.5f, 0.0f, 0.0f, 0.0f];
            for (int y = firstRow; y < lastRow; ++y)
                for (int x = 0; x < w; ++x)
                {
                    int i = (y * w + x) * 4;
                    // Sobel of the height: its slope along u and v.
                    float du = H(x + 1, y - 1) + 2.0f * H(x + 1, y) + H(x + 1, y + 1) - (H(x - 1, y - 1) + 2.0f * H(x - 1, y) + H(x - 1, y + 1));
                    float dv = H(x - 1, y + 1) + 2.0f * H(x, y + 1) + H(x + 1, y + 1) - (H(x - 1, y - 1) + 2.0f * H(x, y - 1) + H(x + 1, y - 1));
                    float nx = -du * strength, ny = -dv * strength, nz = 1.0f;
                    float length = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                    normals[i] = Unit(nx / length * 0.5f + 0.5f);
                    normals[i + 1] = Unit(ny / length * 0.5f + 0.5f);
                    normals[i + 2] = Unit(nz / length * 0.5f + 0.5f);
                    normals[i + 3] = 255;
                    // Cavity: how far below the mean of a 5x5 round it the texel lies.
                    float around = 0.0f;
                    for (int dy = -2; dy <= 2; ++dy)
                        for (int dx = -2; dx <= 2; ++dx) around += H(x + dx * 2, y + dy * 2);
                    around /= 25.0f;
                    float hollow = Std.Clamp((around - H(x, y)) * 4.0f, 0.0f, 1.0f);
                    int kind = (int)classes[Std.Min(rows - 1, y / Std.Max(1, pitch)) * columns + Std.Min(columns - 1, x / Std.Max(1, pitch))];
                    surface[i] = Unit(Std.Clamp(rough[kind] + hollow * 0.2f, 0.05f, 1.0f));
                    surface[i + 1] = Unit(metal[kind]);
                    surface[i + 2] = Unit(1.0f - hollow * 0.6f);
                    surface[i + 3] = 255;
                }
        });
        return (normals, surface);
    }
}
