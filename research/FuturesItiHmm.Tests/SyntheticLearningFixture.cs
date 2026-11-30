using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

// Deliberately independent generator: no trainer, library RNG, emission or filtering calls.
internal static class SyntheticLearningFixture
{
    public const ulong TrainingSeed = 73013;
    public const ulong HeldOutSeed = 91009;
    public static Definition Truth() => new([0.4, 0.35, 0.25],
        [[0.9, 0.05, 0.05], [0.05, 0.9, 0.05], [0.05, 0.05, 0.9]],
        [[0.55, 0.1, 0.1, 0.1, 0.1, 0.05], [0.05, 0.55, 0.1, 0.1, 0.1, 0.1], [0.1, 0.1, 0.55, 0.1, 0.1, 0.05]],
        [[0.6, 0.1, 0.1, 0.1, 0.1], [0.1, 0.6, 0.1, 0.1, 0.1], [0.1, 0.1, 0.6, 0.1, 0.1]],
        [[-3], [0], [3]], [[0.25], [0.25], [0.25]]);

    public static IReadOnlyList<IReadOnlyList<HmmObservation>> Generate(ulong seed, int segments)
    {
        var truth = Truth();
        var random = new FixtureRandom(seed);
        var output = new List<IReadOnlyList<HmmObservation>>();
        for (var r = 0; r < segments; r++)
        {
            var state = random.Category(truth.Pi);
            var observations = new List<HmmObservation>();
            for (var t = 0; t < 100; t++)
            {
                var e = random.Category(truth.E[state]);
                var c = random.Category(truth.Q![state]);
                var u1 = random.Uniform(); var u2 = random.Uniform();
                var x = truth.Means![state][0] + 0.5 * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
                observations.Add(new(e, c, [x]));
                if (t < 99) state = random.Category(truth.A[state]);
            }
            output.Add(observations.AsReadOnly());
        }
        return output.AsReadOnly();
    }

    public static string Hash(IReadOnlyList<IReadOnlyList<HmmObservation>> segments)
    {
        // Explicit byte format: UTF-8 invariant round-trip numbers, newline LF, segment boundaries included.
        var text = new StringBuilder();
        foreach (var segment in segments)
        {
            text.Append("segment\n");
            foreach (var o in segment)
                text.Append(o.EventSymbol).Append(',').Append(o.ContextSymbol).Append(',')
                    .Append(o.Continuous[0].ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }

    sealed class FixtureRandom(ulong seed)
    {
        ulong state = seed;
        public double Uniform()
        {
            state ^= state >> 12;
            state ^= state << 25;
            state ^= state >> 27;
            var value = unchecked(state * 2685821657736338717UL);
            return ((value >> 12) + 0.5) / 4503599627370496.0;
        }
        public int Category(double[] probabilities)
        {
            var u = Uniform(); var cumulative = 0.0;
            for (var i = 0; i < probabilities.Length; i++)
            {
                cumulative += probabilities[i];
                if (u < cumulative) return i;
            }
            return probabilities.Length - 1;
        }
    }
}
