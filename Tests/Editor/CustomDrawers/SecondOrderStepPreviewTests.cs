// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.CustomDrawers
{
#if UNITY_EDITOR
    using System.Globalization;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SecondOrderStepPreviewTests
    {
        [TestCase(3f, 0.3f, 0.5f, 1f, "1 s", false, TestName = "Step.Ringing")]
        [TestCase(1f, 1f, 0f, 2f, "2 s", false, TestName = "Step.Critical")]
        [TestCase(6f, 3f, -8f, 1f, "1 s", false, TestName = "Step.Pullback")]
        [TestCase(1000f, 0f, 10f, 0.002f, "2 ms", false, TestName = "Step.FastUndamped")]
        [TestCase(0.01f, 100f, -10f, 20000f, "20000 s", false, TestName = "Step.SlowOverdamped")]
        [TestCase(float.NaN, float.NaN, float.NaN, 1f, "1 s", true, TestName = "Step.Defaults")]
        [TestCase(
            float.PositiveInfinity,
            float.PositiveInfinity,
            float.NegativeInfinity,
            0.2f,
            "200 ms",
            true,
            TestName = "Step.Limits"
        )]
        [TestCase(-5f, -10f, 20f, 200f, "200 s", true, TestName = "Step.OutsideRange")]
        public void EveryPointMatchesTheRuntimeAtTheDisplayedTime(
            float frequency,
            float damping,
            float response,
            float seconds,
            string duration,
            bool limited
        )
        {
            SecondOrderSettings settings = new(frequency, damping, response);
            SecondOrderStepPreview preview = new();
            preview.Sample(frequency, damping, response);

            Assert.AreEqual(seconds, preview.Duration, seconds * 1e-6f);
            Assert.AreEqual(duration, preview.DurationLabel.text);
            Assert.AreEqual(limited, preview.Limited);
            Rect plot = new(11f, 8f, 360f, 72f);
            Vector3[] points = preview.Project(plot);
            Assert.AreEqual(121, points.Length);
            float minimum = 0f;
            float maximum = 1f;
            SecondOrderFloat spring = default;
            float interval = seconds / (points.Length - 1);
            for (int index = 0; index < points.Length; ++index)
            {
                float value = index == 0 ? 0f : spring.Step(settings, interval, 1f);
                minimum = Mathf.Min(minimum, value);
                maximum = Mathf.Max(maximum, value);
                Vector3 point = points[index];
                Assert.IsTrue(WallMath.IsFinite(point));
                Assert.That(point.y, Is.InRange(plot.yMin, plot.yMax));
                float expectedX = plot.x + index * plot.width / (points.Length - 1);
                Assert.AreEqual(expectedX, point.x, 0.0001f);
                float fraction = (plot.yMax - point.y) / plot.height;
                float actual = preview.Minimum + (preview.Maximum - preview.Minimum) * fraction;
                Assert.AreEqual(value, actual, 0.00001f, $"Sample {index}");
            }

            Assert.AreEqual(minimum, preview.Minimum, 0.00001f);
            Assert.AreEqual(maximum, preview.Maximum, 0.00001f);
            CultureInfo culture = CultureInfo.InvariantCulture;
            Assert.AreEqual(minimum.ToString("0.##", culture), preview.MinimumLabel.text);
            Assert.AreEqual(maximum.ToString("0.##", culture), preview.MaximumLabel.text);
        }

        [Test]
        public void AllThreeEditsRefreshTheSamePreview()
        {
            SecondOrderStepPreview preview = new();
            preview.Sample(3f, 1f, 0f);
            Assert.AreEqual(1f, preview.Maximum);
            preview.Sample(3f, 0.3f, 0f);
            Assert.Greater(preview.Maximum, 1f);
            preview.Sample(3f, 0.3f, -5f);
            Assert.Less(preview.Minimum, 0f);
            preview.Sample(20f, 0.3f, -5f);
            Assert.AreEqual("100 ms", preview.DurationLabel.text);
        }

        [Test]
        public void ResizingKeepsTheSameTrajectoryAndReusesStorage()
        {
            SecondOrderStepPreview preview = new();
            preview.Sample(3f, 0.3f, -1f);
            Rect wide = new(10f, 15f, 400f, 90f);
            Rect narrow = new(50f, 15f, 48f, 90f);
            Rect first = SecondOrderSettingsDrawer.GetPlotRect(wide);
            Rect second = SecondOrderSettingsDrawer.GetPlotRect(narrow);
            Assert.Greater(second.width, 0f);
            Assert.That(second.xMin, Is.InRange(narrow.xMin, narrow.xMax));
            Assert.That(second.xMax, Is.InRange(narrow.xMin, narrow.xMax));
            Vector3[] storage = preview.Project(first);
            Vector3[] before = (Vector3[])storage.Clone();
            Vector3[] resized = preview.Project(second);
            Assert.AreSame(storage, resized);
            for (int index = 0; index < resized.Length; ++index)
            {
                Assert.That(resized[index].x, Is.InRange(second.xMin, second.xMax));
                Assert.AreEqual(before[index].y, resized[index].y);
            }
            Assert.AreEqual(second.xMin, resized[0].x);
            Assert.AreEqual(second.xMax, resized[resized.Length - 1].x);
        }

        [Test]
        public void WarmSamplingAndProjectionAllocateNothing()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            SecondOrderStepPreview preview = new();
            Rect plot = new(10f, 10f, 300f, 75f);
            preview.Sample(3f, 0.3f, float.NaN);
            Vector3[] points = preview.Project(plot);
            long bytes = ThreadAllocationCounter.MinimumAllocatedBytes(() =>
            {
                preview.Sample(3f, 0.3f, float.NaN);
                preview.Project(plot);
            });
            Assert.AreEqual(0L, bytes);
            Assert.Greater(preview.Maximum, 1f);
            Assert.AreEqual(plot.xMax, points[points.Length - 1].x);
        }
    }
#endif
}
