using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>Where each block icon is on the terrain's texture: on object-m.png as it is, or on the padded sheet made from
/// it, whose tiles stand apart with their edge texels repeated round them, so mipmaps do not bleed.</summary>
public sealed class TileAtlas(TileAtlas.Layout layout = TileAtlas.Layout.Sheet, int scale = 1)
{
    public enum Layout
    {
        Sheet,
        Padded,
    }

    public const int kPaddedBorder = 16;
    public const int kPaddedColumns = 20;
    public const int kPaddedRows = 22;

    public readonly record struct PaddedLayout(int Tile, int Border, int Pitch, int Width, int Height);

    public static PaddedLayout PaddedLayoutFor(int scale)
    {
        int tile = 64 * (scale < 1 ? 1 : scale);
        int pitch = tile + 2 * kPaddedBorder;
        return new PaddedLayout(tile, kPaddedBorder, pitch, kPaddedColumns * pitch, kPaddedRows * pitch);
    }

    private const int kIconRows = (BlockTypes.SheetH - BlockTypes.SheetGap) / (BlockTypes.TileSize + BlockTypes.SheetGap);
    private const int kIconCount = BlockTypes.SheetCols * kIconRows;

    private readonly Layout layout_ = layout;

    public int Scale { get; } = scale < 1 ? 1 : scale;
    public PaddedLayout Padded => PaddedLayoutFor(Scale);

    public UvRect GetTileUv(int blockType)
    {
        if (blockType <= 0 || blockType >= kIconCount || !BlockDefinitionRegistry.IsSupported(blockType)) return default;
        var definition = BlockDefinitionRegistry.Instance.Get(blockType);
        if (definition.TextureSource != BlockTextureSource.ObjectM) return default;
        if (layout_ == Layout.Padded)
        {
            var p = Padded;
            int icon = definition.TextureIcon;
            int col = icon % kPaddedColumns;
            int row = icon / kPaddedColumns;
            float w = p.Width;
            float h = p.Height;
            float u0 = (p.Border + col * p.Pitch) / w;
            float v0 = (p.Border + row * p.Pitch) / h;
            return new UvRect(u0, v0, u0 + p.Tile / w, v0 + p.Tile / h);
        }
        BlockTypes.TileUV(definition.TextureIcon, out float uOff, out float vOff, out float uScale, out float vScale);
        return new UvRect(uOff, vOff, uOff + uScale, vOff + vScale);
    }

    public static byte[] BuildPaddedSheet(byte[] sheetRgba, int width, int height, int scale = 1)
    {
        var p = PaddedLayoutFor(scale);
        var padded = new byte[p.Width * p.Height * 4];
        int tile = BlockTypes.TileSize * (scale < 1 ? 1 : scale);
        int gap = BlockTypes.SheetGap * (scale < 1 ? 1 : scale);
        for (int row = 0; row < kPaddedRows; ++row)
            for (int col = 0; col < kPaddedColumns; ++col)
            {
                int sx0 = gap + col * (tile + gap);
                int sy0 = gap + row * (tile + gap);
                if (sx0 + tile > width || sy0 + tile > height) continue;
                for (int y = 0; y < p.Pitch; ++y)
                {
                    int ty = Std.Clamp(y - p.Border, 0, tile - 1);
                    for (int x = 0; x < p.Pitch; ++x)
                    {
                        int tx = Std.Clamp(x - p.Border, 0, tile - 1);
                        int from = ((sy0 + ty) * width + (sx0 + tx)) * 4;
                        int to = ((row * p.Pitch + y) * p.Width + (col * p.Pitch + x)) * 4;
                        sheetRgba.AsSpan(from, 4).CopyTo(padded.AsSpan(to, 4));
                    }
                }
            }
        return padded;
    }

    public static byte[] DownsampleHalf(byte[] rgba, int width, int height)
    {
        int w = Std.Max(1, width / 2);
        int h = Std.Max(1, height / 2);
        var half = new byte[w * h * 4];
        for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
            {
                int left = Std.Min(2 * x, width - 1), right = Std.Min(2 * x + 1, width - 1);
                int top = Std.Min(2 * y, height - 1) * width, bottom = Std.Min(2 * y + 1, height - 1) * width;
                for (int k = 0; k < 4; ++k)
                {
                    int sum = rgba[(top + left) * 4 + k] + rgba[(top + right) * 4 + k] + rgba[(bottom + left) * 4 + k] +
                              rgba[(bottom + right) * 4 + k];
                    half[(y * w + x) * 4 + k] = (byte)((sum + 2) / 4);
                }
            }
        return half;
    }
}

/// <summary>The 2x textures: whether they are wanted, their paths, and which loaded texture is one.</summary>
public static class TextureScale
{
    private static int setting_;
    private static int wanted_ = 1;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Texture2D, object> scales_ = [];

    /// <summary>The Setup's: 0 by the display, 1 or 2.</summary>
    public static int Setting
    {
        get => setting_;
        set => setting_ = value is 1 or 2 ? value : 0;
    }

    public static int Wanted => wanted_;

    public static int Resolve(int displayHeight, bool nativeWorld)
    {
        int setting = Environment.GetEnvironmentVariable("GALAXY_TEXTURES") switch
        {
            null or "" => setting_,
            "2" or "2x" => 2,
            "1" or "1x" => 1,
            _ => 0,
        };
        wanted_ = setting == 0 ? nativeWorld && displayHeight >= 1000 ? 2 : 1 : setting;
        return wanted_;
    }

    /// <summary>A picture's file at the wanted scale, if there is one of exactly twice the size.</summary>
    public static string ScaledContentPath(string path, out int scale)
    {
        scale = 1;
        if (wanted_ != 2) return path;
        string twice = path.Replace("Content/icons/", "Content/icons2x/").Replace("Content/backgrounds/", "Content/backgrounds2x/");
        if (twice == path || !PngSize(path, out int w1, out int h1) || !PngSize(twice, out int w2, out int h2)) return path;
        if (w2 != 2 * w1 || h2 != 2 * h1)
        {
            Console.WriteLine($"GalaxyEggbert: warning: {twice} is {w2}x{h2}, not twice {path} ({w1}x{h1}); using the 1x texture.");
            return path;
        }
        scale = 2;
        return twice;
    }

    public static void Set(Texture2D texture, int scale)
    {
        scales_.Remove(texture);
        if (scale > 1) scales_.Add(texture, scale);
    }

    public static int Of(Texture2D texture) => scales_.TryGetValue(texture, out var scale) ? (int)scale : 1;
    public static float LogicalWidth(Texture2D texture) => texture.Width / (float)Of(texture);
    public static float LogicalHeight(Texture2D texture) => texture.Height / (float)Of(texture);

    public static bool PngSize(string path, out int width, out int height)
    {
        width = height = 0;
        if (!File.Exists(path)) return false;
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[24];
        ReadOnlySpan<byte> signature = [0x89, (byte)'P', (byte)'N', (byte)'G', (byte)'\r', (byte)'\n', 0x1A, (byte)'\n'];
        if (file.ReadAtLeast(header, 24, false) < 24 || !header[..8].SequenceEqual(signature) ||
            !header.Slice(12, 4).SequenceEqual("IHDR"u8)) return false;
        width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[16..]);
        height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[20..]);
        return width > 0 && height > 0;
    }
}
