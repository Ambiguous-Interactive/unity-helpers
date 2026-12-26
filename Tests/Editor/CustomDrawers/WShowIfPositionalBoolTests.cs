// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.CustomDrawers
{
#if UNITY_EDITOR
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers.Utils;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;

    /// <summary>
    /// A positional <c>bool</c> after the member name is <c>inverse</c>, not the value to match.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class WShowIfPositionalBoolTests
    {
        [TestCase(nameof(PositionalBoolShowIfTarget.plain), true)]
        [TestCase(nameof(PositionalBoolShowIfTarget.positionalTrue), false)]
        [TestCase(nameof(PositionalBoolShowIfTarget.positionalFalse), true)]
        [TestCase(nameof(PositionalBoolShowIfTarget.namedInverse), false)]
        [TestCase(nameof(PositionalBoolShowIfTarget.equalTrue), true)]
        [TestCase(nameof(PositionalBoolShowIfTarget.equalFalse), false)]
        public void TheFieldShowsWhenTheFlagIs(string fieldName, bool shownWhen)
        {
            WShowIfAttribute[] conditions = ShowIfConditionEvaluator.GetConditions(
                typeof(PositionalBoolShowIfTarget).GetField(fieldName)
            );
            Assert.AreEqual(1, conditions.Length);

            foreach (bool flag in new[] { false, true })
            {
                Assert.IsTrue(
                    ShowIfConditionEvaluator.TryEvaluateCondition(
                        flag,
                        conditions[0],
                        out bool shown
                    )
                );
                Assert.AreEqual(flag == shownWhen, shown, "flag = " + flag);
            }
        }
    }
#endif
}
