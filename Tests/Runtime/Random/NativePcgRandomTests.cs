// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Random
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using Unity.Collections;
    using Unity.Jobs;
    using UnityEngine.Scripting;
    using WallstopStudios.UnityHelpers.Core.Random;

    /// <summary>
    /// NativePcgRandom is a struct and therefore cannot inherit the IRandom suite in
    /// RandomTestBase. These cover the numeric contracts that suite enforces for every
    /// other generator, each of which this type had drifted away from.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class NativePcgRandomTests
    {
        private const int DistributionSamples = 200_000;

        [Preserve]
        private static IEnumerable<int> Seeds()
        {
            yield return int.MinValue;
            yield return -1;
            yield return 0;
            yield return 1;
            yield return 12345;
            yield return int.MaxValue;
        }

        private static void AssertUniformLowBits(ref NativePcgRandom random, string label)
        {
            const int Buckets = 8;
            int[] counts = new int[Buckets];
            for (int i = 0; i < DistributionSamples; ++i)
            {
                ++counts[random.NextUint() & (Buckets - 1)];
            }

            double expected = (double)DistributionSamples / Buckets;
            double chiSquare = 0;
            for (int i = 0; i < Buckets; ++i)
            {
                double delta = counts[i] - expected;
                chiSquare += delta * delta / expected;
            }

            Assert.Less(
                chiSquare,
                50.0,
                $"Low bits from {label} were not uniform (chi-square {chiSquare:F2})."
            );
        }

        private static void AssertSeededStreams(long seed)
        {
            const int DrawCount = 256;
            PcgRandom uints = new(seed);
            PcgRandom ulongs = new(seed);
            PcgRandom floats = new(seed);
            PcgRandom bools = new(seed);
            NativePcgRandom nativeUints = new(seed: seed);
            NativePcgRandom nativeUlongs = nativeUints;
            NativePcgRandom nativeFloats = nativeUints;
            NativePcgRandom nativeBools = nativeUints;
            for (int i = 0; i < DrawCount; ++i)
            {
                if (uints.NextUint() != nativeUints.NextUint())
                {
                    Assert.Fail($"NextUint diverged for seed {seed} at draw {i}.");
                }
                if (ulongs.NextUlong() != nativeUlongs.NextUlong())
                {
                    Assert.Fail($"NextUlong diverged for seed {seed} at draw {i}.");
                }
                int expected = BitConverter.SingleToInt32Bits(floats.NextFloat());
                int actual = BitConverter.SingleToInt32Bits(nativeFloats.NextFloat());
                if (expected != actual)
                {
                    Assert.Fail($"NextFloat diverged for seed {seed} at draw {i}.");
                }
                if (bools.NextBool() != nativeBools.NextBool())
                {
                    Assert.Fail($"NextBool diverged for seed {seed} at draw {i}.");
                }
            }
        }

        private static void AssertContinuation(PcgRandom managed, ref NativePcgRandom native)
        {
            const int FlipsAcrossTwoRefills = 65;
            for (int i = 0; i < FlipsAcrossTwoRefills; ++i)
            {
                Assert.AreEqual(managed.NextBool(), native.NextBool());
                Assert.AreEqual(managed.NextUint(), native.NextUint());
                Assert.AreEqual(managed.NextUlong(), native.NextUlong());
                Assert.AreEqual(
                    BitConverter.SingleToInt32Bits(managed.NextFloat()),
                    BitConverter.SingleToInt32Bits(native.NextFloat())
                );
                Assert.AreEqual(
                    BitConverter.DoubleToInt64Bits(managed.NextDouble()),
                    BitConverter.DoubleToInt64Bits(native.NextDouble())
                );
            }
        }

        [Test]
        public void ScheduledJobResumesTheSavedBitBuffer()
        {
            PcgRandom managed = new(long.MinValue + 17);
            managed.NextBool();
            using NativeArray<uint> draws = new(96, Allocator.TempJob);
            DrawJob job = new()
            {
                stream = new NativePcgRandom(managed.InternalState),
                draws = draws,
            };
            job.Schedule().Complete();
            for (int i = 0; i < draws.Length; ++i)
            {
                uint expected = managed.NextBool() ? managed.NextUint() : 0u;
                Assert.AreEqual(expected, draws[i], $"Job stream diverged at draw {i}.");
            }
        }

        [TestCase(0L)]
        [TestCase(1L)]
        [TestCase(-1L)]
        [TestCase((long)int.MinValue)]
        [TestCase((long)int.MaxValue)]
        [TestCase(long.MinValue)]
        [TestCase(long.MaxValue)]
        public void LongSeedMatchesManagedPcg(long seed)
        {
            AssertSeededStreams(seed);
        }

        [Test]
        public void RandomLongSeedsMatchManagedPcg()
        {
            SplitMix64 seeds = new(0x1234_5678_9ABC_DEF0UL);
            for (int i = 0; i < 1_000; ++i)
            {
                long seed = unchecked((long)seeds.NextUlong());
                AssertSeededStreams(seed);
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(17)]
        [TestCase(31)]
        [TestCase(32)]
        [TestCase(33)]
        public void SnapshotResumesInBothDirections(int flips)
        {
            PcgRandom managed = new(0x1234_5678_9ABC_DEF0L);
            for (int i = 0; i < flips; ++i)
            {
                managed.NextBool();
            }
            RandomState saved = managed.InternalState;
            NativePcgRandom native = new(random: saved);
            Assert.AreEqual(saved, native.InternalState);
            AssertContinuation(managed, ref native);

            RandomState advanced = native.InternalState;
            Assert.AreEqual(managed.InternalState, advanced);
            NativePcgRandom copy = new(advanced);
            Assert.AreEqual(native, copy);
            PcgRandom resumed = new(advanced);
            AssertContinuation(resumed, ref native);
        }

        [TestCase(int.MinValue)]
        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(32)]
        [TestCase(33)]
        [TestCase(int.MaxValue)]
        public void SnapshotRepairsBitCountAndEvenIncrementLikeManagedPcg(int bitCount)
        {
            RandomState saved = new(
                ulong.MaxValue,
                42,
                payload: new byte[] { 1, 2, 3 },
                bitBuffer: 0xA5A5A5A5u,
                bitCount: bitCount
            );
            PcgRandom managed = new(saved);
            NativePcgRandom native = new(saved);
            Assert.AreEqual(managed.InternalState, native.InternalState);
            AssertContinuation(managed, ref native);
        }

        [Test]
        public void DefaultSnapshotUsesTheEffectiveIncrement()
        {
            NativePcgRandom native = default;
            RandomState saved = native.InternalState;
            Assert.AreEqual(1UL, saved.State2);
            PcgRandom managed = new(saved);
            AssertContinuation(managed, ref native);
        }

        [Test]
        public void SnapshotKeepsCoinFlipsAndDropsManagedOnlyCaches()
        {
            PcgRandom managed = new(42);
            managed.NextBool();
            managed.NextByte();
            managed.NextGaussian();
            RandomState saved = managed.InternalState;
            Assert.IsTrue(saved.Gaussian.HasValue);
            Assert.AreEqual(3, saved.ByteCount);
            NativePcgRandom native = new(saved);
            RandomState expected = new(
                saved.State1,
                saved.State2,
                bitBuffer: saved.BitBuffer,
                bitCount: saved.BitCount
            );
            Assert.AreEqual(expected, native.InternalState);
            AssertContinuation(managed, ref native);
        }

        // PCG needs an odd increment for full period; output statistics can miss this structural defect.
        [Test]
        [TestCaseSource(nameof(Seeds))]
        public void IntegerSeedsProduceAnOddIncrement(int seed)
        {
            NativePcgRandom random = new(seed);
            Assert.AreEqual(
                1UL,
                random._increment & 1UL,
                $"Seed {seed} produced an even increment, which breaks PCG's full period."
            );
        }

        [Test]
        public void GuidSeedsProduceAnOddIncrement()
        {
            // Every Guid whose eighth byte is even used to yield an even increment.
            byte[] bytes = new byte[16];
            for (int i = 0; i < 256; ++i)
            {
                bytes[8] = (byte)i;
                NativePcgRandom random = new(new Guid(bytes));
                Assert.AreEqual(
                    1UL,
                    random._increment & 1UL,
                    $"Guid with low increment byte {i} produced an even increment."
                );
            }
        }

        [Test]
        [TestCaseSource(nameof(Seeds))]
        public void IntegerSeedsProduceUniformOutput(int seed)
        {
            NativePcgRandom random = new(seed);
            AssertUniformLowBits(ref random, $"seed {seed}");
        }

        [Test]
        public void GuidSeedsProduceUniformOutput()
        {
            NativePcgRandom random = new(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"));
            AssertUniformLowBits(ref random, "guid seed");
        }

        // The old scale rounded the two highest mantissas to one, producing an out-of-range array index.
        [Test]
        public void NextFloatStaysBelowOne()
        {
            NativePcgRandom random = new(12345);
            float maximum = float.MinValue;
            for (int i = 0; i < DistributionSamples; ++i)
            {
                float value = random.NextFloat();
                if (!(0f <= value && value < 1f))
                {
                    Assert.GreaterOrEqual(value, 0f, "NextFloat returned a negative value.");
                    Assert.Less(value, 1f, "NextFloat returned 1 or greater.");
                }
                if (maximum < value)
                {
                    maximum = value;
                }
            }

            Assert.Greater(maximum, 0.99f, "NextFloat never approached its upper bound.");
        }

        /*
            Enumerate every mantissa against the production constant; sampling rarely reaches the two former
            failures.
        */
        [Test]
        public void NextFloatScaleIsExactForEveryMantissa()
        {
            const int MantissaCount = 1 << 24;
            for (int mantissa = 0; mantissa < MantissaCount; ++mantissa)
            {
                float value = mantissa * NativePcgRandom.FloatScale;
                if (1f <= value)
                {
                    Assert.Fail($"Mantissa {mantissa} scales to {value:R}, which is not below 1.");
                }
            }
        }

        [Test]
        public void NextDoubleStaysBelowOne()
        {
            NativePcgRandom random = new(54321);
            double maximum = double.MinValue;
            for (int i = 0; i < DistributionSamples; ++i)
            {
                double value = random.NextDouble();
                if (!(0.0 <= value && value < 1.0))
                {
                    Assert.GreaterOrEqual(value, 0.0, "NextDouble returned a negative value.");
                    Assert.Less(value, 1.0, "NextDouble returned 1 or greater.");
                }
                if (maximum < value)
                {
                    maximum = value;
                }
            }

            Assert.Greater(maximum, 0.99, "NextDouble never approached its upper bound.");
        }

        // The old raw sign bit produced negative NextLong results and negative modulo indices.
        [Test]
        public void NextLongIsNeverNegative()
        {
            NativePcgRandom random = new(777);
            for (int i = 0; i < DistributionSamples; ++i)
            {
                long value = random.NextLong();
                if (value < 0L)
                {
                    Assert.GreaterOrEqual(value, 0L, "NextLong returned a negative value.");
                }
            }
        }

        [Test]
        public void NextBoolIsFair()
        {
            NativePcgRandom random = new(999);
            int trueCount = 0;
            for (int i = 0; i < DistributionSamples; ++i)
            {
                if (random.NextBool())
                {
                    ++trueCount;
                }
            }

            double probability = (double)trueCount / DistributionSamples;
            Assert.That(
                probability,
                Is.EqualTo(0.5).Within(0.01),
                $"NextBool produced true {probability:P2} of the time."
            );
        }

        // Compare generator states to prove 32 flips consume one sample instead of 32.
        [Test]
        public void ThirtyTwoCoinFlipsConsumeOneSample()
        {
            NativePcgRandom flipper = new(4242);
            NativePcgRandom reference = new(4242);

            for (int i = 0; i < 32; ++i)
            {
                flipper.NextBool();
            }

            reference.NextUint();
            Assert.AreEqual(
                reference.NextUint(),
                flipper.NextUint(),
                "32 coin flips did not consume exactly one 32-bit sample."
            );
        }

        // A zero bound divided by zero inside the old rejection loop.
        [Test]
        public void BoundedNextRejectsNonPositiveBounds()
        {
            Assert.Throws<ArgumentException>(() =>
            {
                NativePcgRandom random = new(1);
                random.NextUint(0);
            });
            Assert.Throws<ArgumentException>(() =>
            {
                NativePcgRandom random = new(1);
                random.Next(0);
            });
            Assert.Throws<ArgumentException>(() =>
            {
                NativePcgRandom random = new(1);
                random.Next(-5);
            });
        }

        [Test]
        [TestCase(2u)]
        [TestCase(3u)]
        [TestCase(7u)]
        [TestCase(16u)]
        [TestCase(100u)]
        public void BoundedNextIsUniformAndInRange(uint exclusiveMax)
        {
            NativePcgRandom random = new(31337);
            int[] counts = new int[exclusiveMax];
            int samples = (int)exclusiveMax * 20_000;
            for (int i = 0; i < samples; ++i)
            {
                uint value = random.NextUint(exclusiveMax);
                if (!(value < exclusiveMax))
                {
                    Assert.Less(
                        value,
                        exclusiveMax,
                        "NextUint(max) returned a value at or above max."
                    );
                }
                ++counts[value];
            }

            double expected = (double)samples / exclusiveMax;
            double chiSquare = 0;
            foreach (int count in counts)
            {
                double delta = count - expected;
                chiSquare += delta * delta / expected;
            }

            /*
                10x the p=0.001 critical value for the largest bucket count here, so this fails on real bias
                rather than on an unlucky seed.
            */
            double bound = 10.0 * exclusiveMax;
            Assert.Less(
                chiSquare,
                bound,
                $"NextUint({exclusiveMax}) chi-square {chiSquare:F2} exceeded {bound:F2}."
            );
        }

        /*
            Default state has a zero increment and can get stuck. Use 256 draws because a healthy zero-start
            stream can legitimately begin with 64 identical flips.
        */
        [Test]
        public void ADefaultConstructedGeneratorAdvances()
        {
            NativePcgRandom uints = default;
            NativePcgRandom bounded = default;
            NativePcgRandom bools = default;
            NativePcgRandom longs = default;

            HashSet<uint> distinctUints = new();
            HashSet<uint> distinctBounded = new();
            HashSet<bool> distinctBools = new();
            HashSet<long> distinctLongs = new();
            for (int i = 0; i < 256; ++i)
            {
                distinctUints.Add(uints.NextUint());
                distinctBounded.Add(bounded.NextUint(10));
                distinctBools.Add(bools.NextBool());
                distinctLongs.Add(longs.NextLong());
            }

            Assert.Less(
                1,
                distinctUints.Count,
                "A default-constructed generator returned one value from NextUint() forever."
            );
            Assert.Less(
                1,
                distinctBounded.Count,
                "A default-constructed generator returned one value from NextUint(10) forever, "
                    + "which is in range and still not a draw."
            );
            Assert.AreEqual(
                2,
                distinctBools.Count,
                "A default-constructed generator returned one value from NextBool() forever."
            );
            Assert.Less(
                1,
                distinctLongs.Count,
                "A default-constructed generator returned one value from NextLong() forever."
            );
        }

        // Pre-fix reference vectors prove increment normalization preserves already valid streams.
        [Test]
        [TestCase(
            5,
            new uint[]
            {
                56961158u,
                108204315u,
                2643497219u,
                77952904u,
                3585778297u,
                499607346u,
                1037952926u,
                551795403u,
            },
            TestName = "SeededStreamIsUnchangedFive"
        )]
        [TestCase(
            12345,
            new uint[]
            {
                810091774u,
                2058501951u,
                4179075400u,
                1483483657u,
                1065695692u,
                3879941362u,
                728063719u,
                246938095u,
            },
            TestName = "SeededStreamIsUnchanged12345"
        )]
        [TestCase(
            2024,
            new uint[]
            {
                2987123831u,
                46647341u,
                3619409208u,
                634954543u,
                2105492914u,
                1552962672u,
                1204694862u,
                2427746999u,
            },
            TestName = "SeededStreamIsUnchanged2024"
        )]
        [TestCase(
            0,
            new uint[]
            {
                512347103u,
                1946694163u,
                3533213373u,
                978267510u,
                3347358660u,
                4097000983u,
                2473005997u,
                4252041869u,
            },
            TestName = "SeededStreamIsUnchangedZero"
        )]
        [TestCase(
            -1,
            new uint[]
            {
                1612242395u,
                1573221433u,
                3807779709u,
                678677722u,
                540207772u,
                2604697432u,
                1394940986u,
                4009330181u,
            },
            TestName = "SeededStreamIsUnchangedNegativeOne"
        )]
        public void SeededStreamIsUnchanged(int seed, uint[] expected)
        {
            NativePcgRandom random = new(seed);
            for (int i = 0; i < expected.Length; ++i)
            {
                Assert.AreEqual(expected[i], random.NextUint(), $"Seed {seed}, draw {i}.");
            }

            random = new NativePcgRandom(seed);
            for (int i = 0; i < expected.Length; i += 2)
            {
                ulong expectedWord = ((ulong)expected[i] << 32) | expected[i + 1];
                Assert.AreEqual(
                    expectedWord,
                    random.NextUlong(),
                    $"Seed {seed}, 64-bit draw {i / 2}."
                );
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(31)]
        [TestCase(32)]
        [TestCase(33)]
        public void ValueCopyPreservesPartiallyConsumedBitReservoir(int boolDraws)
        {
            NativePcgRandom random = new(12345);
            for (int i = 0; i < boolDraws; ++i)
            {
                random.NextBool();
            }

            NativePcgRandom copy = random;
            for (int i = 0; i < 128; ++i)
            {
                Assert.AreEqual(random.NextBool(), copy.NextBool());
                Assert.AreEqual(random.NextUint(), copy.NextUint());
                Assert.AreEqual(random.NextUlong(), copy.NextUlong());
                Assert.AreEqual(random.NextFloat(), copy.NextFloat());
                Assert.AreEqual(random.NextDouble(), copy.NextDouble());
                Assert.AreEqual(random.NextLong(), copy.NextLong());
            }
        }

        [Test]
        public void SameSeedProducesSameSequence()
        {
            NativePcgRandom first = new(2024);
            NativePcgRandom second = new(2024);
            for (int i = 0; i < 1_000; ++i)
            {
                Assert.AreEqual(first.NextUint(), second.NextUint());
                Assert.AreEqual(first.NextBool(), second.NextBool());
                Assert.AreEqual(first.NextFloat(), second.NextFloat());
                Assert.AreEqual(first.NextDouble(), second.NextDouble());
                Assert.AreEqual(first.NextLong(), second.NextLong());
            }
        }

        [Test]
        public void DifferentSeedsDiverge()
        {
            NativePcgRandom first = new(1);
            NativePcgRandom second = new(2);
            bool diverged = false;
            for (int i = 0; i < 100; ++i)
            {
                if (first.NextUint() != second.NextUint())
                {
                    diverged = true;
                    break;
                }
            }

            Assert.IsTrue(diverged, "Two differently seeded generators produced identical output.");
        }

        private struct DrawJob : IJob
        {
            public NativePcgRandom stream;
            public NativeArray<uint> draws;

            public void Execute()
            {
                for (int i = 0; i < draws.Length; ++i)
                {
                    draws[i] = stream.NextBool() ? stream.NextUint() : 0u;
                }
            }
        }
    }
}
