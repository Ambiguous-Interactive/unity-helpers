// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;

    [TestFixture]
    [Category("Fast")]
    public sealed class ElapsedTimeTests
    {
        private const double DoublePow52 = 4503599627370496d;
        private const double DoublePow53 = 9007199254740992d;
        private const float FloatPow24 = 16777216f;
        private const float FloatPow24PlusTwo = 16777218f;

        private static float NextFloatUp(float value)
        {
            int bits = BitConverter.SingleToInt32Bits(value);
            int nextBits = 0f <= value ? bits + 1 : bits - 1;
            return value == 0f ? float.Epsilon : BitConverter.Int32BitsToSingle(nextBits);
        }

        private static float NextFloatDown(float value)
        {
            return -NextFloatUp(-value);
        }

        private static double NextDoubleUp(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            long nextBits = 0d <= value ? bits + 1 : bits - 1;
            return value == 0d ? double.Epsilon : BitConverter.Int64BitsToDouble(nextBits);
        }

        private static double NextDoubleDown(double value)
        {
            return -NextDoubleUp(-value);
        }

        [TestCase(1.5d, 4d, 2.5d, ExpectedResult = true, TestName = "Double.Boundary.Exact.True")]
        [TestCase(
            1d,
            3d,
            2.0000000000000004d,
            ExpectedResult = false,
            TestName = "Double.Boundary.OneUlpBelow.False"
        )]
        [TestCase(
            1d,
            3d,
            1.9999999999999998d,
            ExpectedResult = true,
            TestName = "Double.Boundary.OneUlpAbove.True"
        )]
        [TestCase(
            0.1d,
            DoublePow52,
            DoublePow52,
            ExpectedResult = false,
            TestName = "Double.LargeMagnitude.Pow52MinusTenth.False"
        )]
        [TestCase(
            0.25d,
            DoublePow53,
            DoublePow53,
            ExpectedResult = false,
            TestName = "Double.LargeMagnitude.Pow53MinusQuarter.False"
        )]
        [TestCase(
            -0.25d,
            DoublePow53,
            DoublePow53,
            ExpectedResult = true,
            TestName = "Double.LargeMagnitude.Pow53PlusQuarter.True"
        )]
        [TestCase(
            3d,
            3d,
            0d,
            ExpectedResult = true,
            TestName = "Double.ZeroDuration.SameSample.True"
        )]
        [TestCase(
            3d,
            2.9999999999999996d,
            0d,
            ExpectedResult = false,
            TestName = "Double.ZeroDuration.ClockBehind.False"
        )]
        [TestCase(
            5d,
            3d,
            -2d,
            ExpectedResult = true,
            TestName = "Double.NegativeElapsed.EqualDuration.True"
        )]
        [TestCase(
            5d,
            3d,
            -1.5d,
            ExpectedResult = false,
            TestName = "Double.NegativeElapsed.LongerDuration.False"
        )]
        [TestCase(
            5d,
            3d,
            -2.0000000000000004d,
            ExpectedResult = true,
            TestName = "Double.NegativeElapsed.ShorterDuration.True"
        )]
        [TestCase(
            double.NaN,
            3d,
            1d,
            ExpectedResult = false,
            TestName = "Double.NaN.StartedAt.False"
        )]
        [TestCase(
            1d,
            double.NaN,
            1d,
            ExpectedResult = false,
            TestName = "Double.NaN.Current.False"
        )]
        [TestCase(
            1d,
            3d,
            double.NaN,
            ExpectedResult = false,
            TestName = "Double.NaN.Duration.False"
        )]
        [TestCase(
            double.NaN,
            double.NaN,
            double.NaN,
            ExpectedResult = false,
            TestName = "Double.NaN.All.False"
        )]
        [TestCase(
            0d,
            double.PositiveInfinity,
            double.MaxValue,
            ExpectedResult = true,
            TestName = "Double.Infinity.CurrentPositive.FiniteDuration.True"
        )]
        [TestCase(
            0d,
            double.PositiveInfinity,
            double.PositiveInfinity,
            ExpectedResult = true,
            TestName = "Double.Infinity.CurrentPositive.PositiveDuration.True"
        )]
        [TestCase(
            double.NegativeInfinity,
            0d,
            double.PositiveInfinity,
            ExpectedResult = true,
            TestName = "Double.Infinity.StartNegative.PositiveDuration.True"
        )]
        [TestCase(
            0d,
            double.NegativeInfinity,
            1d,
            ExpectedResult = false,
            TestName = "Double.Infinity.CurrentNegative.FiniteDuration.False"
        )]
        [TestCase(
            0d,
            double.NegativeInfinity,
            double.NegativeInfinity,
            ExpectedResult = true,
            TestName = "Double.Infinity.CurrentNegative.NegativeDuration.True"
        )]
        [TestCase(
            0d,
            1d,
            double.PositiveInfinity,
            ExpectedResult = false,
            TestName = "Double.Infinity.FiniteElapsed.PositiveDuration.False"
        )]
        [TestCase(
            0d,
            1d,
            double.NegativeInfinity,
            ExpectedResult = true,
            TestName = "Double.Infinity.FiniteElapsed.NegativeDuration.True"
        )]
        [TestCase(
            double.PositiveInfinity,
            double.PositiveInfinity,
            0d,
            ExpectedResult = false,
            TestName = "Double.Infinity.PositiveMinusPositive.Undefined.False"
        )]
        [TestCase(
            double.NegativeInfinity,
            double.NegativeInfinity,
            double.NegativeInfinity,
            ExpectedResult = false,
            TestName = "Double.Infinity.NegativeMinusNegative.Undefined.False"
        )]
        [TestCase(
            -double.MaxValue,
            double.MaxValue,
            double.MaxValue,
            ExpectedResult = true,
            TestName = "Double.Overflow.Positive.FiniteDuration.True"
        )]
        [TestCase(
            -double.MaxValue,
            double.MaxValue,
            double.PositiveInfinity,
            ExpectedResult = false,
            TestName = "Double.Overflow.Positive.PositiveInfiniteDuration.False"
        )]
        [TestCase(
            double.MaxValue,
            -double.MaxValue,
            -double.MaxValue,
            ExpectedResult = false,
            TestName = "Double.Overflow.Negative.FiniteDuration.False"
        )]
        [TestCase(
            double.MaxValue,
            -double.MaxValue,
            double.NegativeInfinity,
            ExpectedResult = true,
            TestName = "Double.Overflow.Negative.NegativeInfiniteDuration.True"
        )]
        public bool HasElapsedDoubleMatchesExactComparison(
            double startedAt,
            double currentTime,
            double duration
        )
        {
            return ElapsedTime.HasElapsed(startedAt, currentTime, duration);
        }

        [TestCase(1.5f, 4f, 2.5f, ExpectedResult = true, TestName = "Float.Boundary.Exact.True")]
        [TestCase(
            1f,
            3f,
            2.00000024f,
            ExpectedResult = false,
            TestName = "Float.Boundary.OneUlpBelow.False"
        )]
        [TestCase(
            1f,
            3f,
            1.99999988f,
            ExpectedResult = true,
            TestName = "Float.Boundary.OneUlpAbove.True"
        )]
        [TestCase(
            0.25f,
            FloatPow24,
            FloatPow24,
            ExpectedResult = false,
            TestName = "Float.LargeMagnitude.Pow24MinusQuarter.False"
        )]
        [TestCase(
            0.5f,
            FloatPow24PlusTwo,
            FloatPow24PlusTwo,
            ExpectedResult = false,
            TestName = "Float.LargeMagnitude.Pow24PlusTwoMinusHalf.False"
        )]
        [TestCase(
            -0.25f,
            FloatPow24,
            FloatPow24,
            ExpectedResult = true,
            TestName = "Float.LargeMagnitude.Pow24PlusQuarter.True"
        )]
        [TestCase(
            3f,
            3f,
            0f,
            ExpectedResult = true,
            TestName = "Float.ZeroDuration.SameSample.True"
        )]
        [TestCase(
            3f,
            2.99999976f,
            0f,
            ExpectedResult = false,
            TestName = "Float.ZeroDuration.ClockBehind.False"
        )]
        [TestCase(
            5f,
            3f,
            -2f,
            ExpectedResult = true,
            TestName = "Float.NegativeElapsed.EqualDuration.True"
        )]
        [TestCase(
            5f,
            3f,
            -1.5f,
            ExpectedResult = false,
            TestName = "Float.NegativeElapsed.LongerDuration.False"
        )]
        [TestCase(
            float.NaN,
            3f,
            1f,
            ExpectedResult = false,
            TestName = "Float.NaN.StartedAt.False"
        )]
        [TestCase(1f, float.NaN, 1f, ExpectedResult = false, TestName = "Float.NaN.Current.False")]
        [TestCase(1f, 3f, float.NaN, ExpectedResult = false, TestName = "Float.NaN.Duration.False")]
        [TestCase(
            0f,
            float.PositiveInfinity,
            float.MaxValue,
            ExpectedResult = true,
            TestName = "Float.Infinity.CurrentPositive.FiniteDuration.True"
        )]
        [TestCase(
            0f,
            float.NegativeInfinity,
            1f,
            ExpectedResult = false,
            TestName = "Float.Infinity.CurrentNegative.FiniteDuration.False"
        )]
        [TestCase(
            0f,
            1f,
            float.PositiveInfinity,
            ExpectedResult = false,
            TestName = "Float.Infinity.FiniteElapsed.PositiveDuration.False"
        )]
        [TestCase(
            0f,
            1f,
            float.NegativeInfinity,
            ExpectedResult = true,
            TestName = "Float.Infinity.FiniteElapsed.NegativeDuration.True"
        )]
        [TestCase(
            float.PositiveInfinity,
            float.PositiveInfinity,
            0f,
            ExpectedResult = false,
            TestName = "Float.Infinity.PositiveMinusPositive.Undefined.False"
        )]
        [TestCase(
            -float.MaxValue,
            float.MaxValue,
            float.MaxValue,
            ExpectedResult = true,
            TestName = "Float.Extreme.SpanBeyondFloatRange.FiniteDuration.True"
        )]
        [TestCase(
            -float.MaxValue,
            float.MaxValue,
            float.PositiveInfinity,
            ExpectedResult = false,
            TestName = "Float.Extreme.SpanBeyondFloatRange.PositiveInfiniteDuration.False"
        )]
        public bool HasElapsedFloatMatchesExactComparison(
            float startedAt,
            float currentTime,
            float duration
        )
        {
            return ElapsedTime.HasElapsed(startedAt, currentTime, duration);
        }

        [TestCase(0.1d, DoublePow52, DoublePow52, TestName = "Double.Witness.Pow52MinusTenth")]
        [TestCase(0.25d, DoublePow53, DoublePow53, TestName = "Double.Witness.Pow53MinusQuarter")]
        public void NaiveDoubleSubtractionReportsElapsedBeforeExactBoundary(
            double startedAt,
            double currentTime,
            double duration
        )
        {
            double naiveElapsed = currentTime - startedAt;

            Assert.IsTrue(duration <= naiveElapsed);
            Assert.IsFalse(ElapsedTime.HasElapsed(startedAt, currentTime, duration));
        }

        [TestCase(0.25f, FloatPow24, FloatPow24, TestName = "Float.Witness.Pow24MinusQuarter")]
        [TestCase(
            0.5f,
            FloatPow24PlusTwo,
            FloatPow24PlusTwo,
            TestName = "Float.Witness.Pow24PlusTwoMinusHalf"
        )]
        public void NaiveFloatSubtractionReportsElapsedBeforeExactBoundary(
            float startedAt,
            float currentTime,
            float duration
        )
        {
            float naiveElapsed = (float)(currentTime - startedAt);

            Assert.IsTrue(duration <= naiveElapsed);
            Assert.IsFalse(ElapsedTime.HasElapsed(startedAt, currentTime, duration));
        }

        [Test]
        public void NaiveDoubleSubtractionWithInfiniteDurationReportsOverflowAsElapsed()
        {
            double startedAt = -double.MaxValue;
            double currentTime = double.MaxValue;
            double naiveElapsed = currentTime - startedAt;

            Assert.IsTrue(double.PositiveInfinity <= naiveElapsed);
            Assert.IsFalse(ElapsedTime.HasElapsed(startedAt, currentTime, double.PositiveInfinity));
        }

        [TestCase(0f, TestName = "Float.Sweep.FromZero")]
        [TestCase(0.1f, TestName = "Float.Sweep.FromTenth")]
        [TestCase(1000.3f, TestName = "Float.Sweep.FromThousand")]
        [TestCase(-7.75f, TestName = "Float.Sweep.FromNegative")]
        public void HasElapsedFloatSwitchesAtLargestDurationNotAboveElapsed(float startedAt)
        {
            float[] spans = { 0f, 1e-7f, 0.016f, 0.5f, 1f, 3.3f, 60f, 4096.1f, 100000.7f };
            foreach (float span in spans)
            {
                float currentTime = startedAt + span;
                double exactElapsed = (double)currentTime - startedAt;
                float atOrBelow = (float)exactElapsed;
                if (exactElapsed < atOrBelow)
                {
                    atOrBelow = NextFloatDown(atOrBelow);
                }
                float above = NextFloatUp(atOrBelow);

                Assert.IsTrue(
                    ElapsedTime.HasElapsed(startedAt, currentTime, atOrBelow),
                    $"start={startedAt:R} current={currentTime:R} duration={atOrBelow:R}"
                );
                Assert.IsFalse(
                    ElapsedTime.HasElapsed(startedAt, currentTime, above),
                    $"start={startedAt:R} current={currentTime:R} duration={above:R}"
                );
            }
        }

        [TestCase(0d, TestName = "Double.Sweep.FromZero")]
        [TestCase(0.5d, TestName = "Double.Sweep.FromHalf")]
        [TestCase(-7.75d, TestName = "Double.Sweep.FromNegative")]
        [TestCase(86400.125d, TestName = "Double.Sweep.FromDay")]
        public void HasElapsedDoubleSwitchesAtElapsedSpan(double startedAt)
        {
            double[] spans = { 0d, 0.015625d, 0.5d, 1d, 60d, 4096.125d };
            foreach (double span in spans)
            {
                double currentTime = startedAt + span;
                double below = NextDoubleDown(span);
                double above = NextDoubleUp(span);

                Assert.IsTrue(ElapsedTime.HasElapsed(startedAt, currentTime, span));
                Assert.IsTrue(ElapsedTime.HasElapsed(startedAt, currentTime, below));
                Assert.IsFalse(ElapsedTime.HasElapsed(startedAt, currentTime, above));
            }
        }
    }
}
