// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Random
{
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Random;

    /// <summary>
    /// Pins the deterministic logarithm and the seeded float sequences built on it to exact bits, so a
    /// platform libm change cannot silently rewrite a seeded sequence.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class DeterministicMathTests
    {
        private static long OrderedBits(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            return bits < 0 ? long.MinValue - bits : bits;
        }

        [TestCase(1d, 0x0000000000000000UL, TestName = "Log.One.IsZero")]
        [TestCase(2d, 0x3FE62E42FEFA39EFUL, TestName = "Log.Two.IsLn2")]
        [TestCase(0.5d, 0xBFE62E42FEFA39EFUL, TestName = "Log.Half.IsNegativeLn2")]
        [TestCase(2.718281828459045d, 0x3FF0000000000000UL, TestName = "Log.E.IsOne")]
        [TestCase(1e-300d, 0xC085963447F87FB5UL, TestName = "Log.SmallPowerOfTen")]
        [TestCase(double.MaxValue, 0x40862E42FEFA39EFUL, TestName = "Log.MaxValue")]
        [TestCase(double.Epsilon, 0xC0874385446D71C3UL, TestName = "Log.MinimumSubnormal")]
        [TestCase(1d / 3d, 0xBFF193EA7AAD030BUL, TestName = "Log.Third")]
        [TestCase(0.7051824166929267d, 0xBFD65AE9326DC905UL, TestName = "Log.WorstObservedInput")]
        [TestCase(
            1.0884797291666733E-05d,
            0xC026DB359F7E38C6UL,
            TestName = "Log.ContractionSensitiveInput"
        )]
        [TestCase(12345.6789d, 0x4022D7955BEB52FEUL, TestName = "Log.MixedMagnitude")]
        [TestCase(1e-12d, 0xC03BA18A998FFFA0UL, TestName = "Log.PowerOfTen")]
        [TestCase(0.9999999999999999d, 0xBCA0000000000000UL, TestName = "Log.JustBelowOne")]
        public void LogMatchesGoldenBits(double input, ulong expectedBits)
        {
            double actual = DeterministicMath.Log(input);
            Assert.AreEqual(
                expectedBits,
                unchecked((ulong)BitConverter.DoubleToInt64Bits(actual)),
                $"Log({input}) must be bit-identical on every platform."
            );
        }

        [Test]
        public void LogReturnsNonFiniteResultsForEdgeInputs()
        {
            Assert.AreEqual(double.NegativeInfinity, DeterministicMath.Log(0d));
            Assert.AreEqual(double.NegativeInfinity, DeterministicMath.Log(-0d));
            Assert.IsTrue(double.IsNaN(DeterministicMath.Log(-1d)));
            Assert.IsTrue(double.IsNaN(DeterministicMath.Log(double.NaN)));
            Assert.AreEqual(
                double.PositiveInfinity,
                DeterministicMath.Log(double.PositiveInfinity)
            );
        }

        [Test]
        public void LogStaysWithinFourUlpOfMathLog()
        {
            PcgRandom random = new(1506L);
            for (int sample = 0; sample < 10000; ++sample)
            {
                double unit = random.NextDouble();
                double scaled = sample % 2 == 0 ? 1d - unit : unit * 1e300d;
                if (scaled == 0d)
                {
                    continue;
                }

                long ulpDifference = Math.Abs(
                    OrderedBits(DeterministicMath.Log(scaled)) - OrderedBits(Math.Log(scaled))
                );
                Assert.LessOrEqual(
                    ulpDifference,
                    4L,
                    $"sample {sample} input {scaled} diverged by {ulpDifference} ulp."
                );
            }
        }

        [Test]
        public void SeededGaussianMatchesGoldenBits()
        {
            ulong[] expected =
            {
                0x3FC5D257DD341C74UL,
                0x3FE1F1BDEE257459UL,
                0x3FE00BDF9D6DD24DUL,
                0x3FD3E7E548C1AE61UL,
                0x3FD1B4D11F2B53DDUL,
                0x3FD56B72A649D159UL,
            };
            PcgRandom random = new(1506L);
            for (int index = 0; index < expected.Length; ++index)
            {
                Assert.AreEqual(
                    expected[index],
                    unchecked((ulong)BitConverter.DoubleToInt64Bits(random.NextGaussian())),
                    $"Gaussian draw {index} must not depend on the platform libm."
                );
            }
        }

        [Test]
        public void SeededFloatAndDoubleMatchGoldenBits()
        {
            PcgRandom floatRandom = new(1506L);
            Assert.AreEqual(
                unchecked((int)0x3E1D2900),
                BitConverter.SingleToInt32Bits(floatRandom.NextFloat())
            );
            Assert.AreEqual(
                unchecked((int)0x3E97C114),
                BitConverter.SingleToInt32Bits(floatRandom.NextFloat())
            );
            Assert.AreEqual(
                unchecked((int)0x3CBDA0E0),
                BitConverter.SingleToInt32Bits(floatRandom.NextFloat())
            );

            PcgRandom doubleRandom = new(1506L);
            Assert.AreEqual(
                0x3FC3A5202C25F044UL,
                unchecked((ulong)BitConverter.DoubleToInt64Bits(doubleRandom.NextDouble()))
            );
            Assert.AreEqual(
                0x3F97B41E58C5E100UL,
                unchecked((ulong)BitConverter.DoubleToInt64Bits(doubleRandom.NextDouble()))
            );
            Assert.AreEqual(
                0x3FEE0C641B8FDD10UL,
                unchecked((ulong)BitConverter.DoubleToInt64Bits(doubleRandom.NextDouble()))
            );
        }
    }
}
