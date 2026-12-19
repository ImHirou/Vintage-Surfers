namespace VintageSurfers.Track;

/// <summary>
/// SplitMix64. Deterministic across runtimes and identical on client and server, unlike <see cref="System.Random"/>,
/// whose algorithm is an implementation detail.
/// </summary>
public struct TrackRng
{
    private ulong state;

    public TrackRng(ulong seed)
    {
        state = seed;
    }

    /// <summary> A stream keyed by a seed and up to two indices, e.g. (world seed, segment index). </summary>
    public static TrackRng For(long seed, long a, long b = 0)
    {
        ulong mixed = Mix((ulong)seed ^ 0x5EED_5EED_C0FF_EE00UL);
        mixed = Mix(mixed ^ ((ulong)a * 0x9E37_79B9_7F4A_7C15UL));
        mixed = Mix(mixed ^ ((ulong)b * 0xD1B5_4A32_D192_ED03UL));
        return new TrackRng(mixed);
    }

    public ulong NextULong()
    {
        state += 0x9E37_79B9_7F4A_7C15UL;
        return Mix(state);
    }

    /// <summary> Uniform in [0, 1). </summary>
    public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

    /// <summary> Uniform in [min, max). </summary>
    public double Range(double min, double max) => min + (max - min) * NextDouble();

    /// <summary> Uniform in [0, count). </summary>
    public int NextInt(int count) => count <= 1 ? 0 : (int)(NextULong() % (ulong)count);

    public bool Chance(double probability) => NextDouble() < probability;

    private static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
        return z ^ (z >> 31);
    }
}
