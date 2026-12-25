using System;

namespace GalaxyEggbert.Tests;

public struct Fnv
{
    private ulong h_;

    public Fnv() => h_ = 14695981039346656037ul;

    public void Add(int value) => Add(unchecked((uint)value));

    public void Add(uint value)
    {
        for (int i = 0; i < 4; ++i)
        {
            h_ ^= (value >> (8 * i)) & 0xFF;
            unchecked { h_ *= 1099511628211ul; }
        }
    }

    public override readonly string ToString() => h_.ToString("x16");
}
