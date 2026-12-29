using System;

namespace SimuLean.Stochastics.Streams
{
    /// <summary>
    /// The random engine of every stream: xoshiro256** (Blackman and Vigna), its 256-bit state filled from a 64-bit
    /// seed by SplitMix64, as its authors advise. Thread-safe; the same seed gives the same numbers on every runtime
    /// (Unity Mono / IL2CPP, .NET), because nothing of the platform's own generator is used. Seeded,
    /// <see cref="System.Random"/> is a subtractive generator whose every draw is the exact difference of the draws
    /// 55 and 34 places back, which biases the waits of a loaded queue.
    /// </summary>
    public class DefaultRandomEngine : IRandomEngine
    {
        /// <summary>The generator's name, recorded with the results (<see cref="Results.RunInfo.Generator"/>): a seed
        /// reproduces a run only with the generator that made it.</summary>
        public const string Algorithm = "xoshiro256**";

        private ulong s0, s1, s2, s3;
        private readonly object lockObject = new object();

        // For Box-Muller transform (standard normal generation)
        private double? spareNormal = null;

        /// <summary>Creates an engine with a fresh nondeterministic seed (Guid-based, so engines created in the same
        /// millisecond or on parallel threads differ).</summary>
        public DefaultRandomEngine()
        {
            byte[] b = Guid.NewGuid().ToByteArray();
            Fill(BitConverter.ToUInt64(b, 0) ^ BitConverter.ToUInt64(b, 8));
        }

        /// <summary>Creates an engine with a seed for deterministic behaviour.</summary>
        public DefaultRandomEngine(int seed) : this(unchecked((ulong)seed)) { }

        /// <summary>Creates an engine with a 64-bit seed (a stream's: <see cref="SimContext.DeriveStreamSeed"/>).</summary>
        public DefaultRandomEngine(ulong seed)
        {
            Fill(seed);
        }

        /// <summary>An engine with this very state (not all zeros), to check it against the published values.</summary>
        internal DefaultRandomEngine(ulong s0, ulong s1, ulong s2, ulong s3)
        {
            this.s0 = s0; this.s1 = s1; this.s2 = s2; this.s3 = s3;
        }

        /// <summary>The next output of SplitMix64, which moves its <paramref name="state"/> on.</summary>
        internal static ulong SplitMix64(ref ulong state)
        {
            unchecked
            {
                ulong z = state += 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        // four outputs in a row of SplitMix64 are never all zero, the one state xoshiro cannot leave
        private void Fill(ulong seed)
        {
            s0 = SplitMix64(ref seed);
            s1 = SplitMix64(ref seed);
            s2 = SplitMix64(ref seed);
            s3 = SplitMix64(ref seed);
        }

        /// <summary>The generator's next 64 bits.</summary>
        internal ulong NextBits()
        {
            lock (lockObject) return Next();
        }

        private ulong Next()
        {
            unchecked
            {
                ulong m = s1 * 5;
                ulong result = ((m << 7) | (m >> 57)) * 9;
                ulong t = s1 << 17;
                s2 ^= s0;
                s3 ^= s1;
                s1 ^= s2;
                s0 ^= s3;
                s2 ^= t;
                s3 = (s3 << 45) | (s3 >> 19);
                return result;
            }
        }

        // the high 53 bits: every multiple of 2^-53 in [0, 1), all equally likely
        private double Uniform() => (Next() >> 11) * (1.0 / (1UL << 53));

        public double NextDouble()
        {
            lock (lockObject) return Uniform();
        }

        /// <summary>One draw per integer whatever the range, so the stream stays in step; the inequality between two
        /// values is below 2^-32.</summary>
        public int NextInt(int minValue, int maxValue)
        {
            if (minValue > maxValue) throw new ArgumentOutOfRangeException(nameof(minValue), "minValue is greater than maxValue.");
            ulong range = (ulong)((long)maxValue - minValue);
            lock (lockObject) return (int)(minValue + (long)(((Next() >> 32) * range) >> 32));
        }

        public void SetSeed(int seed)
        {
            lock (lockObject)
            {
                Fill(unchecked((ulong)seed));
                spareNormal = null; // Reset spare for Box-Muller
            }
        }

        public double NextStandardNormal()
        {
            lock (lockObject)
            {
                // Box-Muller transform for standard normal
                if (spareNormal.HasValue)
                {
                    double value = spareNormal.Value;
                    spareNormal = null;
                    return value;
                }

                double u1 = 1.0 - Uniform(); // Uniform(0,1] - avoid log(0)
                double u2 = 1.0 - Uniform();

                double magnitude = Distributions.BoxMuller.Radius(u1);
                double z0 = magnitude * Math.Cos(Distributions.BoxMuller.Angle(u2));
                double z1 = magnitude * Math.Sin(Distributions.BoxMuller.Angle(u2));

                spareNormal = z1; // Save for next call
                return z0;
            }
        }
    }
}
