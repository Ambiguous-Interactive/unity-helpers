// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.RandomSurvey
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text.Json;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.RandomQuality;
    using WallstopStudios.UnityHelpers.Tests.Runtime.Random;

    internal static class Program
    {
        private static readonly Guid Seed = new("00010203-0405-0607-0809-0a0b0c0d0e0f");
        private static readonly Dictionary<string, Func<Guid, IRandom>> Candidates = new()
        {
            [nameof(Xoshiro128PlusPlus)] = seed => new Xoshiro128PlusPlus(seed),
            [nameof(Xoshiro256PlusPlus)] = seed => new Xoshiro256PlusPlus(seed),
            [nameof(Xoroshiro128PlusPlus)] = seed => new Xoroshiro128PlusPlus(seed),
            [nameof(Xoroshiro128StarStar)] = seed => new Xoroshiro128StarStar(seed),
        };

        public static int Main(string[] args)
        {
            if (args.Length == 1 && string.Equals(args[0], "--verify", StringComparison.Ordinal))
            {
                try
                {
                    Verify();
                    return 0;
                }
                catch (AssertionException failure)
                {
                    Console.Error.WriteLine(failure.Message);
                    return 1;
                }
            }

            if (args.Length == 1 && string.Equals(args[0], "--measure", StringComparison.Ordinal))
            {
                DrawBenchmark.Run(Seed, Candidates.Values);
                return 0;
            }

            if (args.Length == 1 && string.Equals(args[0], "--list", StringComparison.Ordinal))
            {
                Console.WriteLine(string.Join(Environment.NewLine, Candidates.Keys));
                return 0;
            }

            if (
                args.Length == 4
                && string.Equals(args[0], "--stream", StringComparison.Ordinal)
                && Candidates.TryGetValue(args[1], out Func<Guid, IRandom> create)
                && args[2] is "32" or "64"
                && long.TryParse(
                    args[3],
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out long bytes
                )
                && 0 < bytes
            )
            {
                using Stream output = Console.OpenStandardOutput();
                IRandom random = create(Seed);
                bool wide = string.Equals(args[2], "64", StringComparison.Ordinal);
                RandomByteStream.Write(random, bytes, wide, output);
                return 0;
            }

            Console.Error.WriteLine(
                "Use --list, --verify, --measure or --stream NAME 32|64 BYTES."
            );
            return 2;
        }

        private static void Verify()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "known-answers.json");
            Dictionary<string, Dictionary<Guid, string>> vectors = JsonSerializer.Deserialize<
                Dictionary<string, Dictionary<Guid, string>>
            >(File.ReadAllText(path));
            CollectionAssert.AreEquivalent(Candidates.Keys, vectors.Keys);
            const int minimum = GeneratorBitPlaneLinearityTests.MinimumBitPlaneRank;
            Assert.Less(
                GeneratorBitPlaneLinearityTests.MeasureMinimumRank(new XorShiftRandom(Seed), false),
                minimum,
                "Weak control"
            );
            foreach ((string name, Func<Guid, IRandom> create) in Candidates)
            {
                foreach (Guid seed in new[] { Seed, Guid.Empty })
                {
                    Assert.IsTrue(
                        vectors.TryGetValue(name, out Dictionary<Guid, string> answers),
                        name
                    );
                    Assert.IsTrue(
                        answers.TryGetValue(seed, out string expected),
                        $"{name} seed {seed}"
                    );
                    Assert.AreEqual(128, expected.Length, name);
                    IRandom wide = create(seed);
                    IRandom narrow = create(seed);
                    for (int offset = 0; offset < expected.Length; offset += 16)
                    {
                        string message = $"{name} / {seed} / word {offset / 16}";
                        ulong word = ulong.Parse(
                            expected.AsSpan(offset, 16),
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture
                        );
                        Assert.AreEqual(word, wide.NextUlong(), message);
                        Assert.AreEqual((uint)(word >> 32), narrow.NextUint(), message);
                        if (narrow is Xoshiro128PlusPlus)
                        {
                            Assert.AreEqual(unchecked((uint)word), narrow.NextUint(), message);
                        }
                    }

                    VerifyReplay(wide);
                }

                int narrowRank = GeneratorBitPlaneLinearityTests.MeasureMinimumRank(
                    create(Seed),
                    false
                );
                int wideRank = GeneratorBitPlaneLinearityTests.MeasureMinimumRank(
                    create(Seed),
                    true
                );
                Assert.GreaterOrEqual(narrowRank, minimum, $"{name} 32-bit rank");
                Assert.GreaterOrEqual(wideRank, minimum, $"{name} 64-bit rank");
                Console.WriteLine(
                    $"{name} passed upstream vectors and replay. Minimum ranks were {narrowRank} and {wideRank}."
                );
            }
        }

        private static void VerifyReplay(IRandom random)
        {
            random.NextGuid();
            random.NextByte();
            random.NextBool();
            random.NextGaussian();
            IRandom replay = random.Copy();
            Assert.AreNotSame(random, replay);
            for (int index = 0; index < 64; ++index)
            {
                Assert.AreEqual(random.NextBool(), replay.NextBool());
                Assert.AreEqual(random.NextByte(), replay.NextByte());
                Assert.AreEqual(random.NextUint(), replay.NextUint());
                Assert.AreEqual(random.NextUlong(), replay.NextUlong());
                Assert.AreEqual(random.NextGaussian(), replay.NextGaussian());
                Assert.AreEqual(random.NextGuid(), replay.NextGuid());
            }
        }
    }
}
