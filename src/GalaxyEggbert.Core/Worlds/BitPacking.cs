using System;

namespace GalaxyEggbert.Worlds;

/// <summary>Palette indices of 1-16 bits packed into 64-bit words, crossing word borders.</summary>
public static class BitPacking
{
    public static byte BitsNeededForPalette(int paletteCount)
    {
        if (paletteCount is <= 0 or > VoxelConfig.MaxPaletteEntries)
            throw new ArgumentOutOfRangeException(nameof(paletteCount), "Palette count must be in range 1..256");
        byte bits = 1;
        int capacity = 2;
        while (capacity < paletteCount)
        {
            ++bits;
            capacity <<= 1;
        }
        return bits;
    }

    public static int PackedWordCount(int valueCount, int bitsPerValue)
    {
        CheckBits(bitsPerValue);
        return (valueCount * bitsPerValue + 63) / 64;
    }

    public static ulong[] Pack(ReadOnlySpan<ushort> indices, int bitsPerValue)
    {
        var words = new ulong[PackedWordCount(indices.Length, bitsPerValue)];
        for (int i = 0; i < indices.Length; ++i)
            Set(words, i, bitsPerValue, indices[i]);
        return words;
    }

    public static ushort Get(ulong[] words, int valueIndex, int bitsPerValue)
    {
        CheckBits(bitsPerValue);
        int bitOffset = valueIndex * bitsPerValue;
        int wordIndex = bitOffset / 64;
        int bitInWord = bitOffset % 64;
        ulong mask = (1ul << bitsPerValue) - 1;
        ulong value = words[wordIndex] >> bitInWord;
        int remainingInWord = 64 - bitInWord;
        if (remainingInWord < bitsPerValue)
            value |= words[wordIndex + 1] << remainingInWord;
        return (ushort)(value & mask);
    }

    public static void Set(ulong[] words, int valueIndex, int bitsPerValue, ushort value)
    {
        CheckBits(bitsPerValue);
        ulong mask = (1ul << bitsPerValue) - 1;
        if (value > mask)
            throw new ArgumentOutOfRangeException(nameof(value), "Packed value does not fit into bitsPerValue");
        int bitOffset = valueIndex * bitsPerValue;
        int wordIndex = bitOffset / 64;
        int bitInWord = bitOffset % 64;
        words[wordIndex] = (words[wordIndex] & ~(mask << bitInWord)) | ((ulong)value << bitInWord);
        int remainingInWord = 64 - bitInWord;
        if (remainingInWord < bitsPerValue)
        {
            ulong overflowMask = (1ul << (bitsPerValue - remainingInWord)) - 1;
            words[wordIndex + 1] = (words[wordIndex + 1] & ~overflowMask) | (((ulong)value >> remainingInWord) & overflowMask);
        }
    }

    private static void CheckBits(int bitsPerValue)
    {
        if (bitsPerValue is <= 0 or > 16)
            throw new ArgumentOutOfRangeException(nameof(bitsPerValue), "bitsPerValue must be in range 1..16");
    }
}
