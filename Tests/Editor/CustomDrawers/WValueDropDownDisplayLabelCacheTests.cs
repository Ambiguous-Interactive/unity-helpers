// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.CustomDrawers
{
#if UNITY_EDITOR
    using System.Globalization;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers;

    /// <summary>
    /// Each entry holds the option array it was built from, so an unbounded cache keeps every
    /// object any dropdown ever offered alive for the life of the editor process.
    /// </summary>
    /// <remarks>
    /// <see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/701">#701</see>
    /// records why this went unwritten before: <c>GetOrCreateDisplayLabels</c> was private with no
    /// seam and the cache had no count, so a test could only compare
    /// <c>BuildDisplayLabelsUncached</c> against itself and pass whether or not eviction happened.
    /// The seam now exists, so the bound is measured rather than argued.
    /// </remarks>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class WValueDropDownDisplayLabelCacheTests
    {
        private static readonly string[] Choices = { "alpha", "beta" };

        private static string[] GetChoices()
        {
            return Choices;
        }

        private static string PropertyPath(int index)
        {
            return "probe." + index.ToString(CultureInfo.InvariantCulture);
        }

        [SetUp]
        public void SetUp()
        {
            WValueDropDownDrawerTestAccess.ClearCaches();
        }

        [TearDown]
        public void TearDown()
        {
            WValueDropDownDrawerTestAccess.ClearCaches();
        }

        [TestCase(false, TestName = "StaticOptions.External.RefreshLabels")]
        [TestCase(true, TestName = "StaticOptions.Context.RefreshLabels")]
        public void SamePropertyShowsNewLabelsWhenAStaticProviderReusesItsArray(bool onContext)
        {
            WValueDropDownAttribute attribute = onContext
                ? new WValueDropDownAttribute(nameof(GetChoices), typeof(string))
                : new WValueDropDownAttribute(
                    typeof(WValueDropDownDisplayLabelCacheTests),
                    nameof(GetChoices)
                );
            string path = PropertyPath(0);
            string[] before = WValueDropDownDrawerTestAccess.GetOrCreateDisplayLabels(
                path,
                attribute.GetOptions(this)
            );
            CollectionAssert.AreEqual(Choices, before);
            string original = Choices[1];
            try
            {
                Choices[1] = "gamma";
                string[] after = WValueDropDownDrawerTestAccess.GetOrCreateDisplayLabels(
                    path,
                    attribute.GetOptions(this)
                );
                CollectionAssert.AreEqual(Choices, after);
                Assert.AreEqual(original, before[1]);
            }
            finally
            {
                Choices[1] = original;
            }
        }

        [Test]
        public void TheDisplayLabelCacheStopsAtItsBound()
        {
            int bound = WValueDropDownDrawerTestAccess.MaxDisplayLabelsCacheCount;
            Assert.Greater(bound, 0, "the bound must be positive for this to measure anything");

            for (int index = 0; index < bound * 2; ++index)
            {
                _ = WValueDropDownDrawerTestAccess.GetOrCreateDisplayLabels(
                    PropertyPath(index),
                    new object[] { index }
                );
            }

            Assert.AreEqual(bound, WValueDropDownDrawerTestAccess.DisplayLabelsCacheCount);
        }

        /// <summary>
        /// Eviction may only cost the rebuild. A path whose entry was dropped must still answer
        /// with the labels its options describe, because the drawer asks again on the next repaint
        /// and a stale or empty answer would render the wrong option text.
        /// </summary>
        [Test]
        public void AnEvictedPathStillAnswersWithItsOwnLabels()
        {
            object[] options = { "alpha", "beta" };
            string[] before = WValueDropDownDrawerTestAccess.GetOrCreateDisplayLabels(
                PropertyPath(-1),
                options
            );
            Assert.IsNotEmpty(before, "the probe must have produced labels to compare against");

            int bound = WValueDropDownDrawerTestAccess.MaxDisplayLabelsCacheCount;
            for (int index = 0; index < bound + 1; ++index)
            {
                _ = WValueDropDownDrawerTestAccess.GetOrCreateDisplayLabels(
                    PropertyPath(index),
                    new object[] { index }
                );
            }

            Assert.AreEqual(
                bound,
                WValueDropDownDrawerTestAccess.DisplayLabelsCacheCount,
                "the churn never reached the bound, so nothing was evicted"
            );

            string[] after = WValueDropDownDrawerTestAccess.GetOrCreateDisplayLabels(
                PropertyPath(-1),
                options
            );
            CollectionAssert.AreEqual(before, after);
        }
    }
#endif
}
