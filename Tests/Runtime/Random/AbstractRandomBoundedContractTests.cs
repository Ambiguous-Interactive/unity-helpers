// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Random
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Pins the bounded-sampling contract against a scripted entropy source, so an exhausted or
    /// adversarial generator is a red test rather than a silently different distribution.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class AbstractRandomBoundedContractTests
    {
        private const uint AllOnes32 = 0xFFFFFFFFu;

        private static readonly uint[] Bounds32 = CreateBounds32();
        private static readonly ulong[] Bounds64 = CreateBounds64();

        private static readonly uint[] Draws32 =
        {
            0u,
            1u,
            2u,
            0x7FFFFFFFu,
            0x80000000u,
            0xDEADBEEFu,
            0xFFFFFFFEu,
            AllOnes32,
        };

        private static uint[] CreateBounds32()
        {
            HashSet<uint> bounds = new() { uint.MaxValue, 1000u };
            for (int shift = 0; shift < 32; ++shift)
            {
                uint power = 1u << shift;
                bounds.Add(power);
                bounds.Add(power + 1);
                if (1 < power)
                {
                    bounds.Add(power - 1);
                }
            }
            uint[] result = new uint[bounds.Count];
            bounds.CopyTo(result);
            return result;
        }

        private static ulong[] CreateBounds64()
        {
            HashSet<ulong> bounds = new() { ulong.MaxValue, 1000UL };
            for (int shift = 0; shift < 64; ++shift)
            {
                ulong power = 1UL << shift;
                bounds.Add(power);
                bounds.Add(power + 1);
                if (1 < power)
                {
                    bounds.Add(power - 1);
                }
            }
            ulong[] result = new ulong[bounds.Count];
            bounds.CopyTo(result);
            return result;
        }

        private static bool IsAccepted32(uint draw, uint bound)
        {
            BigInteger domain = BigInteger.One << 32;
            return domain % bound <= new BigInteger(draw) * bound % domain;
        }

        private static bool IsAccepted64(ulong draw, ulong bound)
        {
            BigInteger domain = BigInteger.One << 64;
            return domain % bound <= new BigInteger(draw) * bound % domain;
        }

        private static BigInteger ExpectedMultiplyHigh(ulong draw, ulong bound, int width)
        {
            if ((bound & (bound - 1)) == 0)
            {
                return draw & (bound - 1);
            }

            return new BigInteger(draw) * bound >> width;
        }

        [Test]
        public void NextExcludesIntMaxValueWhenTheDrawSaysOtherwise()
        {
            ScriptedRandom random = new();
            random.EnqueueUint(AllOnes32);
            random.EnqueueUint(0x1234_5678u);

            int value = random.Next();

            Assert.AreEqual(0x1234_5678 & int.MaxValue, value);
            Assert.AreEqual(2, random.UintCalls, "The out-of-contract draw must be rejected.");
        }

        [Test]
        public void NextLongExcludesLongMaxValueWhenTheDrawSaysOtherwise()
        {
            ScriptedRandom random = new();
            random.EnqueueUlong(ulong.MaxValue);
            random.EnqueueUlong(0x0123_4567_89AB_CDEFUL);

            long value = random.NextLong();

            Assert.AreEqual(0x0123_4567_89AB_CDEFL & long.MaxValue, value);
            Assert.AreEqual(4, random.UintCalls, "The out-of-contract draw must be rejected.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SignedSamplingFallsBackInsideItsRangeOnEntropyExhaustion(bool wide)
        {
            ScriptedRandom random = new();
            random.SetConstant(AllOnes32);
            if (wide)
            {
                Assert.AreEqual(0L, random.NextLong());
                Assert.AreEqual(2 * ((1 << 20) + 1), random.UintCalls);
            }
            else
            {
                Assert.AreEqual(0, random.Next());
                Assert.AreEqual((1 << 16) + 1, random.UintCalls);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BoundedSamplingFallsBackInsideItsRangeOnEntropyExhaustion(bool wide)
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);
            if (wide)
            {
                Assert.AreEqual(0UL, random.NextUlong(3UL));
                Assert.AreEqual(2 * ((1 << 20) + 1), random.UintCalls);
            }
            else
            {
                Assert.AreEqual(0u, random.NextUint(3u));
                Assert.AreEqual((1 << 16) + 1, random.UintCalls);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BoundedFallbackRetainsTheLastProductWithoutClaimingExactness(bool wide)
        {
            ScriptedRandom ordinary = new();
            ordinary.SetConstant(2u);
            ScriptedRandom exact = new();
            exact.SetConstant(2u);
            if (wide)
            {
                const ulong bound = 0x8000000000000001UL;
                const ulong draw = 0x0000000200000002UL;
                ulong value = ordinary.NextUlong(bound);
                Assert.AreEqual(ExpectedMultiplyHigh(draw, bound, 64), new BigInteger(value));
                Assert.IsTrue(value < bound);
                Assert.IsFalse(exact.TryNextUlong(bound, out ulong refused));
                Assert.AreEqual(0UL, refused);
            }
            else
            {
                const uint bound = 0x80000001u;
                uint value = ordinary.NextUint(bound);
                Assert.AreEqual(ExpectedMultiplyHigh(2u, bound, 32), new BigInteger(value));
                Assert.IsTrue(value < bound);
                Assert.IsFalse(exact.TryNextUint(bound, out uint refused));
                Assert.AreEqual(0u, refused);
            }
            Assert.AreEqual(ordinary.UintCalls, exact.UintCalls);
        }

        [Test]
        public void GaussianSamplingFallsBackToItsMeanOnEntropyExhaustion()
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);
            Assert.AreEqual(7d, random.NextGaussian(7d, 3d));
            Assert.AreEqual(4 * ((1 << 20) + 1), random.UintCalls);
        }

        [Test]
        public void BoundedUintMatchesTheMultiplyHighOracleForEveryAcceptedDraw()
        {
            foreach (uint bound in Bounds32)
            {
                foreach (uint draw in Draws32)
                {
                    if (!IsAccepted32(draw, bound))
                    {
                        continue;
                    }

                    ScriptedRandom random = new();
                    random.EnqueueUint(draw);

                    uint value = random.NextUint(bound);

                    /*
                        Compare BigInteger on both sides; NUnit cannot coerce it, and narrowing the oracle could
                        hide overflow.
                    */
                    Assert.AreEqual(
                        ExpectedMultiplyHigh(draw, bound, 32),
                        new BigInteger(value),
                        "bound {0}, draw {1}",
                        bound,
                        draw
                    );
                    Assert.IsTrue(value < bound, "bound {0}, draw {1}", bound, draw);
                }
            }
        }

        [Test]
        public void BoundedUlongMatchesTheMultiplyHighOracleForEveryAcceptedDraw()
        {
            foreach (ulong bound in Bounds64)
            {
                foreach (uint seed in Draws32)
                {
                    ulong draw = ((ulong)seed << 32) | (seed ^ 0x9E37_79B9u);
                    if (!IsAccepted64(draw, bound))
                    {
                        continue;
                    }

                    ScriptedRandom random = new();
                    random.EnqueueUlong(draw);

                    ulong value = random.NextUlong(bound);

                    Assert.AreEqual(
                        ExpectedMultiplyHigh(draw, bound, 64),
                        new BigInteger(value),
                        "bound {0}, draw {1}",
                        bound,
                        draw
                    );
                    Assert.IsTrue(value < bound, "bound {0}, draw {1}", bound, draw);
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OffsetBoundsRetainTheirMinimumOnEntropyExhaustion(bool wide)
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);
            if (wide)
            {
                Assert.AreEqual(7UL, random.NextUlong(7UL, 10UL));
            }
            else
            {
                Assert.AreEqual(7u, random.NextUint(7u, 10u));
            }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void BoundedSamplingHonoursTheLastPermittedDraw(bool wide, bool exhausted)
        {
            int limit = wide ? (1 << 20) + 1 : (1 << 16) + 1;
            ScriptedRandom random = new();
            random.SetPrefix(0u, (limit - (exhausted ? 0 : 1)) * (wide ? 2 : 1));
            random.SetConstant(uint.MaxValue);
            random.MaximumUintCalls = limit * (wide ? 2 : 1);
            if (exhausted)
            {
                if (wide)
                {
                    Assert.AreEqual(0UL, random.NextUlong(3UL));
                }
                else
                {
                    Assert.AreEqual(0u, random.NextUint(3u));
                }
            }
            else
            {
                Assert.AreEqual(2UL, wide ? random.NextUlong(3UL) : random.NextUint(3u));
            }
            Assert.AreEqual(random.MaximumUintCalls, random.UintCalls);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SignedSamplingAcceptsItsLastPermittedDraw(bool wide)
        {
            int limit = wide ? (1 << 20) + 1 : (1 << 16) + 1;
            ScriptedRandom random = new();
            random.SetPrefix(AllOnes32, (limit - 1) * (wide ? 2 : 1));
            random.SetConstant(0u);
            random.MaximumUintCalls = limit * (wide ? 2 : 1);
            Assert.AreEqual(0L, wide ? random.NextLong() : random.Next());
            Assert.AreEqual(random.MaximumUintCalls, random.UintCalls);
        }

        [TestCase(0, false)]
        [TestCase(1048576, false)]
        [TestCase(1048577, true)]
        public void FullRangeDoubleRejectsNonFiniteDrawsWithinItsBudget(
            int rejectedDraws,
            bool exhausted
        )
        {
            ScriptedRandom random = new();
            random.SetPrefix(AllOnes32, rejectedDraws * 2);
            random.SetConstant(0u);
            random.MaximumUintCalls = 2 * ((1 << 20) + 1);
            if (exhausted)
            {
                Assert.AreEqual(-1.9999999999999998d, random.SampleFullRange());
            }
            else
            {
                Assert.AreEqual(0d, random.SampleFullRange());
            }
            Assert.AreEqual(2 * (rejectedDraws + (exhausted ? 0 : 1)), random.UintCalls);
        }

        [Test]
        public void TryNextUintReportsAnExhaustedSourceInsteadOfDegrading()
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);

            bool sampled = random.TryNextUint(3u, out uint value);

            Assert.IsFalse(sampled);
            Assert.AreEqual(0u, value);
            Assert.IsFalse(random.TryNextUint(10u, 13u, out uint ranged));
            Assert.AreEqual(0u, ranged, "Failure must not return the nonzero minimum.");
        }

        [Test]
        public void TryNextUlongReportsAnExhaustedSourceInsteadOfDegrading()
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);

            bool sampled = random.TryNextUlong(3UL, out ulong value);

            Assert.IsFalse(sampled);
            Assert.AreEqual(0UL, value);
            Assert.IsFalse(random.TryNextUlong(10UL, 13UL, out ulong ranged));
            Assert.AreEqual(0UL, ranged, "Failure must not return the nonzero minimum.");
        }

        [Test]
        public void TryNextUintRefusesAnEmptyRange()
        {
            ScriptedRandom random = new();
            random.SetConstant(0x1234_5678u);

            Assert.IsFalse(random.TryNextUint(0u, out uint zeroBound));
            Assert.AreEqual(0u, zeroBound);
            Assert.IsFalse(random.TryNextUint(7u, 7u, out uint emptyRange));
            Assert.AreEqual(0u, emptyRange);
            Assert.IsFalse(random.TryNextUint(9u, 7u, out uint invertedRange));
            Assert.AreEqual(0u, invertedRange);
        }

        [Test]
        public void TryNextUlongRefusesAnEmptyRange()
        {
            ScriptedRandom random = new();
            random.SetConstant(0x1234_5678u);

            Assert.IsFalse(random.TryNextUlong(0UL, out ulong zeroBound));
            Assert.AreEqual(0UL, zeroBound);
            Assert.IsFalse(random.TryNextUlong(7UL, 7UL, out ulong emptyRange));
            Assert.AreEqual(0UL, emptyRange);
            Assert.IsFalse(random.TryNextUlong(9UL, 7UL, out ulong invertedRange));
            Assert.AreEqual(0UL, invertedRange);
        }

        [Test]
        public void TryNextBoundedRangesLandInsideTheirBounds()
        {
            PcgRandom random = new(1234);
            for (int i = 0; i < 512; ++i)
            {
                Assert.IsTrue(random.TryNextUint(10u, 20u, out uint narrow));
                Assert.IsTrue(10u <= narrow && narrow < 20u, "narrow {0}", narrow);

                Assert.IsTrue(random.TryNextUlong(100UL, 105UL, out ulong wide));
                Assert.IsTrue(100UL <= wide && wide < 105UL, "wide {0}", wide);
            }
        }

        [Test]
        public void TryNextDoubleRefusesANonFiniteOrEmptyRange()
        {
            PcgRandom random = new(4321);

            Assert.IsFalse(random.TryNextDouble(double.NaN, 1.0, out double nanMinimum));
            Assert.AreEqual(0.0, nanMinimum);
            Assert.IsFalse(random.TryNextDouble(0.0, double.NaN, out double nanMaximum));
            Assert.AreEqual(0.0, nanMaximum);
            Assert.IsFalse(random.TryNextDouble(1.0, 1.0, out double emptyRange));
            Assert.AreEqual(0.0, emptyRange);
            Assert.IsFalse(random.TryNextDouble(2.0, 1.0, out double invertedRange));
            Assert.AreEqual(0.0, invertedRange);
        }

        [Test]
        public void TryNextDoubleSamplesFiniteAndInfiniteRanges()
        {
            PcgRandom random = new(8765);
            for (int i = 0; i < 256; ++i)
            {
                Assert.IsTrue(random.TryNextDouble(-3.5, 7.25, out double finite));
                Assert.IsTrue(-3.5 <= finite && finite < 7.25, "finite {0}", finite);

                Assert.IsTrue(
                    random.TryNextDouble(0.0, double.PositiveInfinity, out double unbounded)
                );
                Assert.IsFalse(double.IsNaN(unbounded));
                Assert.IsFalse(double.IsInfinity(unbounded));
                Assert.IsTrue(0.0 <= unbounded, "unbounded {0}", unbounded);
            }
        }

        [Test]
        public void TryNextGaussianRefusesNonFiniteOrNegativeParameters()
        {
            PcgRandom random = new(2468);

            Assert.IsFalse(random.TryNextGaussian(double.NaN, 1.0, out double nanMean));
            Assert.AreEqual(0.0, nanMean);
            Assert.IsFalse(
                random.TryNextGaussian(0.0, double.PositiveInfinity, out double infiniteDeviation)
            );
            Assert.AreEqual(0.0, infiniteDeviation);
            Assert.IsFalse(random.TryNextGaussian(0.0, -1.0, out double negativeDeviation));
            Assert.AreEqual(0.0, negativeDeviation);
            Assert.IsTrue(random.TryNextGaussian(0.0, 0.0, out double degenerate));
            Assert.AreEqual(0.0, degenerate);
        }

        [Test]
        public void TryNextGaussianSamplesTheStandardNormal()
        {
            PcgRandom random = new(1357);
            double sum = 0;
            const int samples = 4096;
            for (int i = 0; i < samples; ++i)
            {
                Assert.IsTrue(random.TryNextGaussian(0.0, 1.0, out double value));
                Assert.IsFalse(double.IsNaN(value));
                sum += value;
            }

            Assert.IsTrue(Math.Abs(sum / samples) < 0.1, "mean {0}", sum / samples);
        }

        [Test]
        public void TryNextDoubleReportsNestedBoundedEntropyExhaustion()
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);

            bool sampled = random.TryNextDouble(2.0, double.PositiveInfinity, out double value);

            Assert.IsFalse(sampled, "A finite modulo fallback is not an exact sample.");
            Assert.AreEqual(default(double), value);
            Assert.AreEqual(2 * ((1 << 20) + 1), random.UintCalls);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InfiniteFloatExcludesBothSignsOfZeroAtItsUpperBound(bool negativeZero)
        {
            float maximum = BitConverter.Int32BitsToSingle(negativeZero ? int.MinValue : 0);
            ScriptedRandom random = new();
            random.EnqueueUint(uint.MaxValue);
            float value = random.NextFloat(float.NegativeInfinity, maximum);
            Assert.IsTrue(value < maximum);
            Assert.AreEqual(-float.Epsilon, value);
            Assert.AreEqual(1, random.UintCalls);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void InfiniteDoubleExcludesBothSignsOfZeroAtItsUpperBound(
            bool negativeZero,
            bool exact
        )
        {
            double maximum = BitConverter.Int64BitsToDouble(negativeZero ? long.MinValue : 0L);
            ScriptedRandom random = new();
            random.EnqueueUlong(ulong.MaxValue);
            double value;
            if (exact)
            {
                Assert.IsTrue(random.TryNextDouble(double.NegativeInfinity, maximum, out value));
            }
            else
            {
                value = random.NextDouble(double.NegativeInfinity, maximum);
            }
            Assert.IsTrue(value < maximum);
            Assert.AreEqual(-double.Epsilon, value);
            Assert.AreEqual(2, random.UintCalls);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InfiniteZeroUpperBoundsFallBackInsideTheirRangeOnEntropyExhaustion(
            bool negativeZero
        )
        {
            float floatMaximum = BitConverter.Int32BitsToSingle(negativeZero ? int.MinValue : 0);
            ScriptedRandom floating = new();
            floating.SetConstant(0u);
            floating.MaximumUintCalls = (1 << 16) + 1;
            Assert.AreEqual(
                float.MinValue,
                floating.NextFloat(float.NegativeInfinity, floatMaximum)
            );
            Assert.AreEqual(floating.MaximumUintCalls, floating.UintCalls);

            double doubleMaximum = BitConverter.Int64BitsToDouble(
                negativeZero ? long.MinValue : 0L
            );
            ScriptedRandom legacy = new();
            legacy.SetConstant(0u);
            legacy.MaximumUintCalls = 2 * ((1 << 20) + 1);
            Assert.AreEqual(
                double.MinValue,
                legacy.NextDouble(double.NegativeInfinity, doubleMaximum)
            );
            Assert.AreEqual(legacy.MaximumUintCalls, legacy.UintCalls);

            ScriptedRandom exact = new();
            exact.SetConstant(0u);
            exact.MaximumUintCalls = legacy.MaximumUintCalls;
            Assert.IsFalse(
                exact.TryNextDouble(double.NegativeInfinity, doubleMaximum, out double value)
            );
            Assert.AreEqual(default(double), value);
            Assert.AreEqual(exact.MaximumUintCalls, exact.UintCalls);
        }

        [Test]
        public void TryNextDoubleStopsWhenNestedFailureWouldRetryInfinity()
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);
            random.MaximumUintCalls = 2 * ((1 << 20) + 1);

            Assert.IsFalse(random.TryNextDouble(double.NegativeInfinity, 0, out double value));
            Assert.AreEqual(default(double), value);
            Assert.AreEqual(random.MaximumUintCalls, random.UintCalls);
        }

        [TestCase(0d)]
        [TestCase(double.PositiveInfinity)]
        public void InfiniteDoubleFallsBackAfterNestedEntropyExhaustion(double maximum)
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);
            random.MaximumUintCalls = 2 * ((1 << 20) + 1);

            Assert.AreEqual(double.MinValue, random.NextDouble(double.NegativeInfinity, maximum));
            Assert.AreEqual(random.MaximumUintCalls, random.UintCalls);
        }

        [Test]
        public void InfiniteDoubleFallsBackOnNestedBoundedRejection()
        {
            ScriptedRandom random = new();
            random.SetConstant(0u);

            Assert.AreEqual(2d, random.NextDouble(2.0, double.PositiveInfinity));
            Assert.AreEqual(2 * ((1 << 20) + 1), random.UintCalls);
        }

        [TestCase(65536, true, 65537)]
        [TestCase(65537, false, 65537)]
        public void TryNextUintHonoursTheLastPermittedDraw(
            int rejectedDraws,
            bool expectedSuccess,
            int expectedDraws
        )
        {
            ScriptedRandom random = new();
            random.SetPrefix(0u, rejectedDraws);
            random.SetConstant(uint.MaxValue);

            Assert.AreEqual(expectedSuccess, random.TryNextUint(3u, out uint value));
            Assert.AreEqual(expectedSuccess ? 2u : 0u, value);
            Assert.AreEqual(expectedDraws, random.UintCalls);
        }

        [TestCase(1048576, true, 1048577)]
        [TestCase(1048577, false, 1048577)]
        public void TryNextUlongHonoursTheLastPermittedDraw(
            int rejectedDraws,
            bool expectedSuccess,
            int expectedDraws
        )
        {
            ScriptedRandom random = new();
            random.SetPrefix(0u, 2 * rejectedDraws);
            random.SetConstant(uint.MaxValue);

            Assert.AreEqual(expectedSuccess, random.TryNextUlong(3UL, out ulong value));
            Assert.AreEqual(expectedSuccess ? 2UL : 0UL, value);
            Assert.AreEqual(2 * expectedDraws, random.UintCalls);
        }

        [TestCase(1048576, true, 1048577)]
        [TestCase(1048577, false, 1048577)]
        public void TryNextDoubleHonoursTheLastPermittedInfiniteCandidate(
            int rejectedDraws,
            bool expectedSuccess,
            int expectedDraws
        )
        {
            double maximum = BitConverter.Int64BitsToDouble(0x000FFFFFFFFFFFFFL);
            ScriptedRandom random = new();
            random.SetPrefix(0u, 2 * rejectedDraws);
            random.SetConstant(uint.MaxValue);
            random.MaximumUintCalls = 2 * expectedDraws;

            Assert.AreEqual(
                expectedSuccess,
                random.TryNextDouble(double.NegativeInfinity, maximum, out double value)
            );
            Assert.AreEqual(
                expectedSuccess ? 0x000FFFFFFFFFFFFEL : 0L,
                BitConverter.DoubleToInt64Bits(value)
            );
            Assert.AreEqual(2 * expectedDraws, random.UintCalls);
        }

        [TestCase(1048575, true, 1048576)]
        [TestCase(1048576, false, 1048577)]
        public void TryNextGaussianHonoursTheLastPermittedPair(
            int rejectedPairs,
            bool expectedSuccess,
            int expectedPairs
        )
        {
            ScriptedRandom random = new();
            random.SetPrefix(0u, 4 * rejectedPairs);
            random.SetConstant(0x40000000u);

            Assert.AreEqual(expectedSuccess, random.TryNextGaussian(0, 1, out double value));
            Assert.AreEqual(4 * expectedPairs, random.UintCalls);
            if (!expectedSuccess)
            {
                Assert.AreEqual(default(double), value);
            }
        }

        [Test]
        public void FailedGaussianDoesNotDrawOrCacheAnAlternatePartner()
        {
            ScriptedRandom random = new();
            random.SetPrefix(0u, 4 * ((1 << 20) + 1));
            random.SetConstant(0x40000000u);

            Assert.IsFalse(random.TryNextGaussian(0, 1, out double failed));
            Assert.AreEqual(default(double), failed);
            int previousCalls = random.UintCalls;
            Assert.IsTrue(random.TryNextGaussian(0, 1, out double exact));
            Assert.IsFalse(double.IsNaN(exact));
            Assert.AreEqual(previousCalls + 4, random.UintCalls);
            Assert.IsTrue(random.TryNextGaussian(0, 1, out _));
            Assert.AreEqual(previousCalls + 4, random.UintCalls);
        }

        [Test]
        public void TryNextDoubleRefusesARoundedExclusiveEndpoint()
        {
            double maximum = BitConverter.Int64BitsToDouble(
                BitConverter.DoubleToInt64Bits(1.0) + 1
            );
            ScriptedRandom random = new();
            random.SetConstant(uint.MaxValue);

            Assert.IsFalse(random.TryNextDouble(1.0, maximum, out double value));
            Assert.AreEqual(default(double), value);
            Assert.AreEqual(2, random.UintCalls);
            // The original arithmetic rounds onto the excluded endpoint for this draw.
            Assert.AreEqual(maximum, 1.0 + random.NextDouble() * (maximum - 1.0));
            Assert.AreEqual(1.0, random.NextDouble(1.0, maximum));
            Assert.AreEqual(
                6,
                random.UintCalls,
                "Correcting rounding must not consume another draw."
            );

            random.SetConstant(0u);
            Assert.IsTrue(random.TryNextDouble(1.0, maximum, out double minimum));
            Assert.AreEqual(1.0, minimum);
        }

        [TestCase(16777216f, 16777218f)]
        [TestCase(-1f, -0.99999994f)]
        public void AdjacentFloatBoundsHaveOnlyOneAnswer(float low, float high)
        {
            ScriptedRandom random = new();
            random.SetConstant(uint.MaxValue);
            Assert.AreEqual(low, random.NextFloat(low, high));
            Assert.AreEqual(low, random.NextFloatInRange(low, high));
            Assert.AreEqual(2, random.UintCalls);
        }

        [TestCase(1d, 1.0000000000000002d)]
        [TestCase(-1d, -0.9999999999999999d)]
        public void AdjacentDoubleBoundsHaveOnlyOneAnswer(double low, double high)
        {
            ScriptedRandom random = new();
            random.SetConstant(uint.MaxValue);
            Assert.AreEqual(low, random.NextDouble(low, high));
            Assert.AreEqual(low, random.NextDoubleInRange(low, high));
            Assert.AreEqual(4, random.UintCalls);
        }

        [Test]
        public void WideFloatRangeKeepsTheExclusiveEndpointAfterNarrowing()
        {
            ScriptedRandom random = new();
            random.SetConstant(uint.MaxValue);
            float expected = BitConverter.Int32BitsToSingle(
                BitConverter.SingleToInt32Bits(float.MaxValue) - 1
            );
            Assert.AreEqual(expected, random.NextFloat(float.MinValue, float.MaxValue));
            Assert.AreEqual(2, random.UintCalls);
        }

        [Test]
        public void FiniteBoundsKeepInRangeDrawsAndContinuation()
        {
            PcgRandom random = new(2L);
            PcgRandom control = new(2L);
            Assert.AreEqual(16777216f, random.NextFloat(16777216f, 16777218f));
            control.NextFloat();
            for (int i = 0; i < 128; ++i)
            {
                Assert.AreEqual(control.NextDouble() * 10d, random.NextDouble(10d));
                Assert.AreEqual(control.NextFloat() * 8f, random.NextFloat(8f));
                Assert.AreEqual(-2f + control.NextFloat() * 4f, random.NextFloat(-2f, 2f));
                Assert.AreEqual(-8d + control.NextDouble() * 16d, random.NextDouble(-8d, 8d));
            }
            Assert.AreEqual(control.NextUint(), random.NextUint());
        }

        [TestCase(1, 3221225472u)]
        [TestCase(-1, 1073741824u)]
        public void TryNextGaussianRefusesFiniteParameterOverflow(int sign, uint draw)
        {
            ScriptedRandom random = new();
            random.SetConstant(draw);

            Assert.IsFalse(
                random.TryNextGaussian(sign * double.MaxValue, double.MaxValue, out double value)
            );
            Assert.AreEqual(default(double), value);
            Assert.AreEqual(4, random.UintCalls);
            Assert.IsTrue(random.TryNextGaussian(0, 1, out double exact));
            Assert.IsFalse(double.IsNaN(exact));
            Assert.IsFalse(double.IsInfinity(exact));
            Assert.AreEqual(
                4,
                random.UintCalls,
                "A finite cached deviate remains exact after a transform overflows."
            );
            Assert.IsTrue(
                double.IsInfinity(random.NextGaussian(sign * double.MaxValue, double.MaxValue)),
                "Legacy overflow behavior remains unchanged."
            );
        }

        [Test]
        public void BoundedUintAcceptanceMatchesIndependentIntegerRemainders()
        {
            foreach (uint bound in Bounds32)
            {
                foreach (uint draw in Draws32)
                {
                    ScriptedRandom random = new();
                    random.EnqueueUint(draw);
                    random.SetConstant(uint.MaxValue);
                    bool accepted = IsAccepted32(draw, bound);

                    Assert.IsTrue(random.TryNextUint(bound, out uint value));
                    Assert.AreEqual(
                        accepted ? 1 : 2,
                        random.UintCalls,
                        "bound {0}, draw {1}",
                        bound,
                        draw
                    );
                    Assert.AreEqual(
                        ExpectedMultiplyHigh(accepted ? draw : uint.MaxValue, bound, 32),
                        new BigInteger(value)
                    );
                }
            }
        }

        [Test]
        public void BoundedUlongAcceptanceMatchesIndependentIntegerRemainders()
        {
            foreach (ulong bound in Bounds64)
            {
                foreach (uint seed in Draws32)
                {
                    ulong draw = ((ulong)seed << 32) | seed;
                    ScriptedRandom random = new();
                    random.EnqueueUlong(draw);
                    random.SetConstant(uint.MaxValue);
                    bool accepted = IsAccepted64(draw, bound);

                    Assert.IsTrue(random.TryNextUlong(bound, out ulong value));
                    Assert.AreEqual(
                        accepted ? 2 : 4,
                        random.UintCalls,
                        "bound {0}, draw {1}",
                        bound,
                        draw
                    );
                    Assert.AreEqual(
                        ExpectedMultiplyHigh(accepted ? draw : ulong.MaxValue, bound, 64),
                        new BigInteger(value)
                    );
                }
            }
        }

        /// <remarks>
        /// WallstopProto resolves a subtype by a number the owning assembly's manifest has to
        /// declare, so an undeclared subclass throws on the first save. This one never reaches the
        /// serializer, and <c>[WProtoNotSerialized]</c> is where that decision is recorded rather
        /// than inferred from the absence of an attribute
        /// (<see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/613">#613</see>).
        /// </remarks>
        [WProtoNotSerialized]
        private sealed class ScriptedRandom : AbstractRandom
        {
            public int UintCalls { get; private set; }

            public int MaximumUintCalls { get; set; } = int.MaxValue;

            public override RandomState InternalState => new(0UL);

            private readonly Queue<uint> _values = new();
            private bool _hasConstant;
            private uint _constant;
            private uint _prefix;
            private int _prefixRemaining;

            public double SampleFullRange()
            {
                return NextDoubleFullRange();
            }

            public void EnqueueUint(uint value)
            {
                _values.Enqueue(value);
            }

            public void EnqueueUlong(ulong value)
            {
                _values.Enqueue((uint)(value >> 32));
                _values.Enqueue((uint)value);
            }

            public void SetPrefix(uint value, int count)
            {
                _prefix = value;
                _prefixRemaining = count;
            }

            public void SetConstant(uint value)
            {
                _hasConstant = true;
                _constant = value;
            }

            public override uint NextUint()
            {
                ++UintCalls;
                if (MaximumUintCalls < UintCalls)
                {
                    throw new InvalidOperationException(
                        "The sampling operation exceeded its draw budget."
                    );
                }
                if (0 < _prefixRemaining)
                {
                    --_prefixRemaining;
                    return _prefix;
                }
                if (_values.TryDequeue(out uint value))
                {
                    return value;
                }

                if (_hasConstant)
                {
                    return _constant;
                }

                throw new InvalidOperationException("No values scripted for ScriptedRandom.");
            }

            public override IRandom Copy()
            {
                throw new NotSupportedException("ScriptedRandom does not support cloning.");
            }
        }
    }
}
