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
            Assert.IsTrue(WMinMaxRangePropertyDrawer.HasUsableBounds(range));
        }

        [TestCase(float.NaN, 1f, TestName = "NaN.First")]
        [TestCase(1f, float.NaN, TestName = "NaN.Second")]
        [TestCase(0f, float.PositiveInfinity, TestName = "Infinite")]
        [TestCase(float.MinValue, float.MaxValue, TestName = "Span.Overflows")]
        public void UnusableBoundsAreFound(float first, float second)
        {
            Assert.IsFalse(
                WMinMaxRangePropertyDrawer.HasUsableBounds(new WMinMaxRangeAttribute(first, second))
            );
        }

        [TestCase(0.5f, 10.5f, 1d, 10d, TestName = "Inward")]
        [TestCase(-2.5f, -0.5f, -2d, -1d, TestName = "Negative")]
        [TestCase(0.2f, 0.8f, 1d, 1d, TestName = "NoWholeNumberInside")]
        [TestCase(-1e12f, 1e12f, int.MinValue, int.MaxValue, TestName = "WiderThanInt")]
        public void WholeNumberBoundsStayInsideTheRange(
            float min,
            float max,
            double expectedLower,
            double expectedUpper
        )
        {
            WMinMaxRangeAttribute range = new(min, max);

            Assert.AreEqual(
                expectedLower,
                WMinMaxRangePropertyDrawer.GetBound(range, whole: true, isLower: true)
            );
            Assert.AreEqual(
                expectedUpper,
                WMinMaxRangePropertyDrawer.GetBound(range, whole: true, isLower: false)
            );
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
