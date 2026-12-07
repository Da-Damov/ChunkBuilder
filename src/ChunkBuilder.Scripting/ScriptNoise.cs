namespace ChunkBuilder.Scripting;

/// <summary>
/// Deterministic random, hashing and value noise of cubic script (spec.md §9):
/// FNV-1a64 seeds, xorshift64* stream, lattice value noise with smoothstep.
/// The same implementation runs on Windows, Linux and Android.
/// </summary>
public static class ScriptNoise
{
    public const ulong FnvOffset = 14695981039346656037UL;
    public const ulong FnvPrime = 1099511628211UL;
    const ulong XorShiftMultiplier = 2685821657736338717UL;

    // ---------------------------------------------------------------- FNV-1a64

    public static ulong Fnv1a64(ReadOnlySpan<byte> bytes)
    {
        ulong hash = FnvOffset;
        foreach (byte b in bytes)
        {
            hash ^= b;
            hash *= FnvPrime;
        }

        return hash;
    }

    public static ulong Fnv1a64(string text) => Fnv1a64(System.Text.Encoding.UTF8.GetBytes(text ?? ""));

    static ulong MixInt(ulong hash, int value)
    {
        uint bits = unchecked((uint)value);
        for (int i = 0; i < 4; i++)
        {
            hash ^= (byte)(bits >> (i * 8));
            hash *= FnvPrime;
        }

        return hash;
    }

    /// <summary>Seed of one instance at one chunk: FNV-1a64(seed, instance name, cx, cy, cz).</summary>
    public static ulong SeedFor(int seed, string instanceName, int cx, int cy, int cz)
    {
        ulong hash = Fnv1a64(instanceName ?? "");
        hash = MixInt(hash, seed);
        hash = MixInt(hash, cx);
        hash = MixInt(hash, cy);
        hash = MixInt(hash, cz);
        return hash == 0 ? FnvOffset : hash;
    }

    // ---------------------------------------------------------------- noise and hash

    static ulong Mix(ulong value)
    {
        value += 0x9E3779B97F4A7C15UL;
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
        return value ^ (value >> 31);
    }

    static double Lattice(int seed, long x, long y, long z)
    {
        ulong hash = Mix((ulong)(uint)seed
                         ^ ((ulong)x * 0x9E3779B97F4A7C15UL)
                         ^ ((ulong)y * 0xC2B2AE3D27D4EB4FUL)
                         ^ ((ulong)z * 0x165667B19E3779F9UL));
        return (hash >> 11) * (1.0 / 9007199254740992.0); // 53 bits → [0, 1)
    }

    static long Floor(double value)
    {
        double floor = Math.Floor(value);
        if (floor < long.MinValue || floor > long.MaxValue)
            return 0;
        return (long)floor;
    }

    static double Smooth(double t) => t * t * (3 - 2 * t);

    static double Lerp(double a, double b, double t) => a + (b - a) * t;

    /// <summary>1D value noise in [0, 1).</summary>
    public static double Noise(int seed, double x)
    {
        long x0 = Floor(x);
        double fx = Smooth(x - x0);
        double a = Lattice(seed, x0, 0, 0);
        double b = Lattice(seed, x0 + 1, 0, 0);
        return Lerp(a, b, fx);
    }

    /// <summary>2D value noise in [0, 1).</summary>
    public static double Noise2(int seed, double x, double y)
    {
        long x0 = Floor(x);
        long y0 = Floor(y);
        double fx = Smooth(x - x0);
        double fy = Smooth(y - y0);
        double a = Lerp(Lattice(seed, x0, y0, 0), Lattice(seed, x0 + 1, y0, 0), fx);
        double b = Lerp(Lattice(seed, x0, y0 + 1, 0), Lattice(seed, x0 + 1, y0 + 1, 0), fx);
        return Lerp(a, b, fy);
    }

    /// <summary>3D value noise in [0, 1).</summary>
    public static double Noise3(int seed, double x, double y, double z)
    {
        long x0 = Floor(x);
        long y0 = Floor(y);
        long z0 = Floor(z);
        double fx = Smooth(x - x0);
        double fy = Smooth(y - y0);
        double fz = Smooth(z - z0);

        double a = Lerp(Lattice(seed, x0, y0, z0), Lattice(seed, x0 + 1, y0, z0), fx);
        double b = Lerp(Lattice(seed, x0, y0 + 1, z0), Lattice(seed, x0 + 1, y0 + 1, z0), fx);
        double c = Lerp(Lattice(seed, x0, y0, z0 + 1), Lattice(seed, x0 + 1, y0, z0 + 1), fx);
        double d = Lerp(Lattice(seed, x0, y0 + 1, z0 + 1), Lattice(seed, x0 + 1, y0 + 1, z0 + 1), fx);
        return Lerp(Lerp(a, b, fy), Lerp(c, d, fy), fz);
    }

    /// <summary>Integer hash in 0..2³¹−1.</summary>
    public static long Hash(long x, long y, long z)
    {
        ulong mixed = Mix((ulong)x ^ ((ulong)y << 21) ^ ((ulong)z << 42) ^ 0x9E3779B97F4A7C15UL);
        return (long)(mixed & 0x7FFFFFFFUL);
    }
}

/// <summary>xorshift64* stream: the per-instance, per-chunk source of случайно().</summary>
public sealed class XorShift64
{
    ulong state;

    public XorShift64(ulong seed)
    {
        state = seed == 0 ? ScriptNoise.FnvOffset : seed;
    }

    public ulong Next()
    {
        state ^= state >> 12;
        state ^= state << 25;
        state ^= state >> 27;
        return state * 2685821657736338717UL;
    }

    /// <summary>Uniform inclusive integer in [from, to]; handles the full long range.</summary>
    public long Range(long from, long to)
    {
        if (to < from)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.ArgumentError, "", SourceSpan.At(1, 1),
                "Случайное число: «от» больше «до» (" + from + " > " + to + ").");
        ulong span = unchecked((ulong)to - (ulong)from + 1); // 0 means the whole 2^64 range
        if (span == 0)
            return unchecked((long)Next());
        return unchecked(from + (long)(Next() % span));
    }
}
