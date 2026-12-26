// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.CustomDrawers
{
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers;

    /// <summary>
    /// The rules of <c>[WMinMaxRange]</c> that need no serialized object.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class WMinMaxRangeRulesTests
    {
        [TestCase(1f, 9f, TestName = "Ordered")]
        [TestCase(9f, 1f, TestName = "Reversed")]
        public void TheBoundsAreOrdered(float first, float second)
        {
            WMinMaxRangeAttribute range = new(first, second);

            Assert.AreEqual(1f, range.Min);
            Assert.AreEqual(9f, range.Max);
            Assert.IsTrue(
                WMinMaxRangePropertyDrawer.TryGetBounds(range, whole: false, out _, out _)
            );
        }

        [TestCase(float.NaN, 1f, TestName = "NaN.First")]
        [TestCase(1f, float.NaN, TestName = "NaN.Second")]
        [TestCase(0f, float.PositiveInfinity, TestName = "Infinite")]
        [TestCase(float.MinValue, float.MaxValue, TestName = "Span.Overflows")]
        public void UnusableBoundsAreFound(float first, float second)
        {
            Assert.IsFalse(
                WMinMaxRangePropertyDrawer.TryGetBounds(
                    new WMinMaxRangeAttribute(first, second),
                    whole: false,
                    out _,
                    out _
                )
            );
        }

        [TestCase(0.5f, 10.5f, 1d, 10d, TestName = "Inward")]
        [TestCase(-2.5f, -0.5f, -2d, -1d, TestName = "Negative")]
        [TestCase(0.2f, 1.2f, 1d, 1d, TestName = "ExactlyOneWholeNumber")]
        [TestCase(-0.5f, 0.5f, 0d, 0d, TestName = "OnlyZero")]
        [TestCase(-2147483648f, -2147483648f, int.MinValue, int.MinValue)]
        [TestCase(-1e12f, 1e12f, int.MinValue, int.MaxValue, TestName = "WiderThanInt")]
        public void WholeNumberBoundsStayInsideTheRange(
            float min,
            float max,
            double expectedLower,
            double expectedUpper
        )
        {
            WMinMaxRangeAttribute range = new(min, max);

            Assert.IsTrue(
                WMinMaxRangePropertyDrawer.TryGetBounds(
                    range,
                    whole: true,
                    out double lower,
                    out double upper
                )
            );
            Assert.AreEqual(expectedLower, lower);
            Assert.AreEqual(expectedUpper, upper);
        }

        [TestCase(0.2f, 0.8f, TestName = "NoWholeNumberInside")]
        [TestCase(0.8f, 0.2f)]
        [TestCase(-0.8f, -0.2f)]
        [TestCase(-0.25f, -0.25f)]
        [TestCase(2147483648f, 2147484672f)]
        [TestCase(-2147484672f, -2147483904f)]
        public void AnEmptyIntegerRangeIsStillAUsableFloatRange(float min, float max)
        {
            WMinMaxRangeAttribute range = new(min, max);
            Assert.IsFalse(
                WMinMaxRangePropertyDrawer.TryGetBounds(range, whole: true, out _, out _)
            );
            Assert.IsTrue(double.IsNaN(WMinMaxRangePropertyDrawer.Limit(range, whole: true, 0d)));
            Assert.IsTrue(
                WMinMaxRangePropertyDrawer.TryGetBounds(
                    range,
                    whole: false,
                    out double lower,
                    out double upper
                )
            );
            Assert.AreEqual((double)range.Min, lower);
            Assert.AreEqual((double)range.Max, upper);
        }

        [Test]
        public void ADraggedWholeNumberRangeKeepsItsLength([Values(2, 3)] int length)
        {
            WMinMaxRangeAttribute range = new(-20f, 20f);
            for (double lower = -10d; lower <= 10d; lower += 0.25d)
            {
                double movedLower = WMinMaxRangePropertyDrawer.Limit(range, whole: true, lower);
                double movedUpper = WMinMaxRangePropertyDrawer.Limit(
                    range,
                    whole: true,
                    lower + length
                );

                Assert.AreEqual(length, movedUpper - movedLower, $"Lower end at {lower}");
            }
        }

        [TestCase(-7d, 0f, TestName = "Shown.BelowTheRange")]
        [TestCase(50d, 10f, TestName = "Shown.AboveTheRange")]
        [TestCase(4d, 4f, TestName = "Shown.Inside")]
        [TestCase(double.PositiveInfinity, 10f, TestName = "Shown.Infinite")]
        [TestCase(double.NaN, 6f, TestName = "Shown.NaN")]
        public void TheSliderGetsOnlyValuesInsideItsBounds(double value, float expected)
        {
            Assert.AreEqual(
                expected,
                WMinMaxRangePropertyDrawer.GetShown(value, 0f, 10f, missing: 6f)
            );
        }

        [TestCase(100000000f, 100000016f)]
        [TestCase(-100000016f, -100000000f)]
        [TestCase(0f, 16f)]
        [TestCase(-8f, 8f)]
        public void DraggingTheLowerHandleKeepsTheUpperHandleStill(float min, float max)
        {
            double origin = WMinMaxRangePropertyDrawer.GetSliderOrigin(min, max);
            float lower = (float)(min - origin);
            float width = (max - min) * 0.5f;
            float upper = min + width;
            float delta = width * 0.5f;

            // MinMaxSlider moves the lower handle and rebuilds the upper one from the width.
            lower += delta;
            width -= delta;

            Assert.AreEqual(
                upper,
                WMinMaxRangePropertyDrawer.GetSliderValue(min, max, lower + width, whole: false)
            );
            Assert.AreEqual(
                max,
                WMinMaxRangePropertyDrawer.GetSliderValue(
                    min,
                    max,
                    (float)(max - origin),
                    whole: false
                )
            );
        }

        [TestCase(100000000d, 100000016d)]
        [TestCase(-100000016d, -100000000d)]
        public void SliderKeepsWholeStepsBeyondTheFloatMantissa(double min, double max)
        {
            double origin = WMinMaxRangePropertyDrawer.GetSliderOrigin(min, max);
            float position = (float)(min + 1d - origin);

            Assert.AreEqual(
                min + 1d,
                WMinMaxRangePropertyDrawer.GetSliderValue(min, max, position, whole: true)
            );
        }

        [TestCase(3d, 16777220d, true)]
        [TestCase(100d, int.MaxValue, true)]
        [TestCase(int.MinValue, -100d, true)]
        [TestCase(4d, 100000008d, false)]
        [TestCase(-100000008d, -4d, false)]
        public void SliderReachesBothBoundsWhenTheSpanRoundsToFloat(
            double min,
            double max,
            bool whole
        )
        {
            double origin = WMinMaxRangePropertyDrawer.GetSliderOrigin(min, max);

            Assert.AreEqual(
                min,
                WMinMaxRangePropertyDrawer.GetSliderValue(min, max, (float)(min - origin), whole)
            );
            Assert.AreEqual(
                max,
                WMinMaxRangePropertyDrawer.GetSliderValue(min, max, (float)(max - origin), whole)
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SliderReachesTheUpperBoundAfterCancellation(bool whole)
        {
            const float Min = -100000000f;
            const float Max = 1f;
            const float Lower = -75000000f;
            float width = Max - Lower;

            Assert.AreEqual(
                Max,
                WMinMaxRangePropertyDrawer.GetSliderValue(Min, Max, Lower + width, whole)
            );
        }

        [TestCase(300f, 50f, TestName = "Wide")]
        [TestCase(138f, 50f, TestName = "SmallestWithSlider")]
        [TestCase(137f, 66.5f, TestName = "WithoutSlider")]
        [TestCase(44f, 20f, TestName = "Narrow")]
        [TestCase(2f, 0f, TestName = "NoRoom")]
        public void TheNumbersShareALineThatIsTooNarrowForTheSlider(float line, float expected)
        {
            Assert.AreEqual(expected, WMinMaxRangePropertyDrawer.GetNumberWidth(line));
        }
    }
}
