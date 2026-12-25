namespace GalaxyEggbert;

/// <summary>A source of random bits as std::uniform_int_distribution sees one.</summary>
public interface IRandomBits
{
    uint Lowest { get; }
    uint Highest { get; }
    uint Next();
}

/// <summary>std::mt19937.</summary>
public sealed class Mt19937 : IRandomBits
{
    private const int N = 624, M = 397;
    private readonly uint[] state_ = new uint[N];
    private int index_;

    public Mt19937(uint seed = 5489) => Seed(seed);

    public uint Lowest => 0;
    public uint Highest => uint.MaxValue;

    public void Seed(uint seed)
    {
        state_[0] = seed;
        for (uint i = 1; i < N; ++i)
            state_[i] = unchecked(1812433253u * (state_[i - 1] ^ (state_[i - 1] >> 30)) + i);
        index_ = N;
    }

    public uint Next()
    {
        if (index_ >= N)
        {
            for (int k = 0; k < N; ++k)
            {
                uint y = (state_[k] & 0x80000000u) | (state_[(k + 1) % N] & 0x7fffffffu);
                state_[k] = state_[(k + M) % N] ^ (y >> 1) ^ ((y & 1) != 0 ? 0x9908b0dfu : 0u);
            }
            index_ = 0;
        }
        uint z = state_[index_++];
        z ^= z >> 11;
        z ^= (z << 7) & 0x9d2c5680u;
        z ^= (z << 15) & 0xefc60000u;
        z ^= z >> 18;
        return z;
    }
}

/// <summary>std::minstd_rand.</summary>
public sealed class MinstdRand : IRandomBits
{
    private uint state_;

    public MinstdRand(uint seed = 1) => Seed(seed);

    public uint Lowest => 1;
    public uint Highest => 2147483646;

    public void Seed(uint seed)
    {
        state_ = seed % 2147483647u;
        if (state_ == 0) state_ = 1;
    }

    public uint Next() => state_ = (uint)(state_ * 48271ul % 2147483647ul);
}

/// <summary>The standard's distributions as libstdc++ (GCC 14) computes them.</summary>
public static class Distributions
{
    /// <summary>std::uniform_int_distribution&lt;int&gt;(low, high).</summary>
    public static int UniformInt(IRandomBits bits, int low, int high)
    {
        uint urngRange = bits.Highest - bits.Lowest;
        uint range = unchecked((uint)high - (uint)low);
        uint result;
        if (urngRange > range)
        {
            uint count = range + 1;
            if (urngRange == uint.MaxValue)
            {
                // Lemire's nearly divisionless
                ulong product = (ulong)bits.Next() * count;
                uint rest = (uint)product;
                if (rest < count)
                {
                    uint threshold = unchecked(0u - count) % count;
                    while (rest < threshold)
                    {
                        product = (ulong)bits.Next() * count;
                        rest = (uint)product;
                    }
                }
                result = (uint)(product >> 32);
            }
            else
            {
                uint scaling = urngRange / count;
                uint past = count * scaling;
                do
                    result = bits.Next() - bits.Lowest;
                while (result >= past);
                result /= scaling;
            }
        }
        else if (urngRange < range)
        {
            uint high1 = urngRange + 1;
            uint part;
            do
            {
                part = unchecked(high1 * (uint)UniformInt(bits, 0, (int)(range / high1)));
                result = unchecked(part + (bits.Next() - bits.Lowest));
            }
            while (result > range || result < part);
        }
        else
        {
            result = bits.Next() - bits.Lowest;
        }
        return unchecked((int)(result + (uint)low));
    }

    /// <summary>std::uniform_real_distribution&lt;float&gt;(low, high) over 32 random bits.</summary>
    public static float UniformFloat(IRandomBits bits, float low, float high)
    {
        // generate_canonical<float, 24>: one draw of each generator used gives enough bits.
        float range = (float)((double)bits.Highest - bits.Lowest + 1.0);
        float canonical = (bits.Next() - bits.Lowest) / range;
        if (canonical >= 1.0f) canonical = System.MathF.BitDecrement(1.0f);
        return canonical * (high - low) + low;
    }
}
