using System.Collections.Generic;
using System.Text;
using GalaxyEggbert.Engine;

namespace GalaxyEggbert.Game;

/// <summary>The font's pictures: which one a character is, and how wide a text is. Texts are UTF-16 here (the original's are
/// UTF-8); a broken surrogate is the unknown glyph.</summary>
public static partial class TextMetrics
{
    public const int kUnknownGlyph = 1;
    public const int kFirstAccentedGlyph = 15;
    public const int kFirstExtraGlyph = 128;

    // Characters without a picture of their own, and the one that is drawn.
    private const string kLike =
        "ÀAÁAÂAÃAÄAÅAÇCÈEÉEÊEËEÌIÍIÎIÏIÑNÒOÓOÔOÕOÖOÙUÚUÛUÜUŸYÝYáaãaåaìiíiñnòoóoõoúuýyÿy" +
        "\u00a0 \u202f \u2009 \u2018'\u2019'\u201c\"\u201d\"«\"»\"\u2013-\u2014-º°" +
        "аaеeёëоoрpсcуyхxіiїïАAВBЕEЁËКKМMНHОOРPСCТTХXІIЇÏ" +
        "ΑAΒBΕEΖZΗHΙIΚKΜMΝNΟOΡPΤTΥYΧXΪÏοoόóίíϊï";

    private static readonly Dictionary<char, int> glyphs_ = BuildGlyphs();

    private static Dictionary<char, int> BuildGlyphs()
    {
        var glyphs = new Dictionary<char, int>();
        for (int i = 0; i < kAccented.Length; ++i) glyphs.TryAdd(kAccented[i], kFirstAccentedGlyph + i);
        for (int i = 0; i < kExtraGlyphs.Length; ++i) glyphs.TryAdd(kExtraGlyphs[i], kFirstExtraGlyph + i);
        for (int i = 0; i < kLike.Length; i += 2)
            glyphs.TryAdd(kLike[i], kLike[i + 1] < 0x80 ? kLike[i + 1] : glyphs[kLike[i + 1]]);
        return glyphs;
    }

    public static UvRect AtlasCellUv(int cell, int columns, float cellWidth, float cellHeight, float sheetWidth, float sheetHeight, int textureScale)
    {
        float inset = 0.5f / textureScale;
        float x = cell % columns * cellWidth;
        float y = cell / columns * cellHeight;
        return new UvRect((x + inset) / sheetWidth, (y + inset) / sheetHeight,
            (x + cellWidth - inset) / sheetWidth, (y + cellHeight - inset) / sheetHeight);
    }

    public static UvRect GlyphUv(int glyph, float sheetWidth, float sheetHeight, int textureScale) =>
        AtlasCellUv(glyph, 16, 32.0f, 32.0f, sheetWidth, sheetHeight, textureScale);

    public static int GlyphOf(char c) => c < 0x80 ? c : glyphs_.GetValueOrDefault(c, kUnknownGlyph);

    /// <summary>The picture of the character at a place, and the place after it.</summary>
    public static int NextGlyph(string text, ref int at)
    {
        char c = text[at++];
        if (char.IsHighSurrogate(c) && at < text.Length && char.IsLowSurrogate(text[at]))
        {
            ++at;
            return kUnknownGlyph;
        }
        return GlyphOf(c);
    }

    public static float GlyphAdvance(int glyph) => (glyph < kWidth.Length ? kWidth[glyph] : 0) + 1;

    public static float Width(string text)
    {
        float width = 0.0f;
        for (int at = 0; at < text.Length;) width += GlyphAdvance(NextGlyph(text, ref at));
        return width;
    }

    /// <summary>The text without its last character.</summary>
    public static string PopBack(string text)
    {
        if (text.Length == 0) return text;
        bool pair = text.Length > 1 && char.IsLowSurrogate(text[^1]) && char.IsHighSurrogate(text[^2]);
        return text[..^(pair ? 2 : 1)];
    }

    /// <summary>What the original's std::string::size() of the text is.</summary>
    public static int ByteLength(string text) => Encoding.UTF8.GetByteCount(text);
}
