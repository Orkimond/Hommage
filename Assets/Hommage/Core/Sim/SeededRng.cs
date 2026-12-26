using System;
using System.Collections.Generic;

namespace Hommage.Core.Sim
{
    /// <summary>
    /// Deterministic RNG (SplitMix64) so a seed replays identically in Unity and .NET.
    /// </summary>
    public sealed class SeededRng
    {
        ulong state;

        public ulong Seed { get; }

        public SeededRng(ulong seed)
        {
            Seed = seed;
            state = seed;
        }

        /// <summary>A copy at the same point in its sequence (to replay a fight).</summary>
        public SeededRng Copy() => new SeededRng(Seed) { state = state };

        public ulong NextULong()
        {
            ulong z = state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Uniform integer in [0, maxExclusive).</summary>
        public int Next(int maxExclusive)
        {
            if (maxExclusive <= 0) throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            ulong bound = (ulong)maxExclusive;
            ulong limit = ulong.MaxValue - ulong.MaxValue % bound;
            ulong r;
            do r = NextULong(); while (r >= limit);
            return (int)(r % bound);
        }

        /// <summary>Uniform integer in [min, maxInclusive].</summary>
        public int Range(int min, int maxInclusive)
        {
            if (maxInclusive < min) throw new ArgumentOutOfRangeException(nameof(maxInclusive));
            return min + Next(maxInclusive - min + 1);
        }

        public bool CoinFlip() => (NextULong() & 1UL) == 0;

        /// <summary>Fisher–Yates shuffle in place.</summary>
        public void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Next(i + 1);
                T tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }
    }
}
