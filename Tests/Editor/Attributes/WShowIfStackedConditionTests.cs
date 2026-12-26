// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Attributes
{
    using System.Collections;
    using System.Reflection;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers.Utils;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;

    /// <summary>
    /// Several <c>[WShowIf]</c> on one field: it shows only when every condition holds.
    /// </summary>
    /// <remarks>
    /// Heights and repaints go through <see cref="EditorGUI"/>, so Unity picks and nests the drawers.
    /// </remarks>
    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class WShowIfStackedConditionTests : CommonTestBase
    {
        private static readonly Rect Position = new(0f, 0f, 400f, 40f);

        private static void AssertVisibility(
            StackedShowIfTarget target,
            string propertyPath,
            bool expected
        )
        {
            using SerializedObject serialized = new(target);
            SerializedProperty property = serialized.FindProperty(propertyPath);
            Assert.IsTrue(property != null, propertyPath);

            Assert.AreEqual(expected, WShowIfPropertyDrawer.ShouldShowProperty(property));
            Assert.AreEqual(expected, 0f < EditorGUI.GetPropertyHeight(property, true));
        }

        [Test]
        public void TwoConditionsShowOnlyWhenBothHold([Values] bool first, [Values] bool second)
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.first = first;
            target.second = second;

            AssertVisibility(target, nameof(StackedShowIfTarget.two), first && second);
        }

        [Test]
        public void ThreeConditionsShowOnlyWhenAllHold(
            [Values] bool first,
            [Values] bool second,
            [Values] bool third
        )
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.first = first;
            target.second = second;
            target.third = third;

            AssertVisibility(target, nameof(StackedShowIfTarget.three), first && second && third);
        }

        [TestCase(5, false)]
        [TestCase(6, true)]
        [TestCase(10, true)]
        [TestCase(11, false)]
        public void ComparisonsOnOneMemberFormARange(int level, bool expected)
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.level = level;

            AssertVisibility(target, nameof(StackedShowIfTarget.band), expected);
        }

        [Test]
        public void AConditionWithoutAMemberIsReportedAndLeavesTheOthersInCharge(
            [Values] bool first
        )
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.first = first;
            WShowIfPropertyDrawer.ClearCache();
            LogAssert.Expect(
                LogType.Error,
                new Regex(
                    "Failed to resolve conditional member '"
                        + StackedShowIfTarget.MissingMember
                        + "'"
                )
            );

            AssertVisibility(target, nameof(StackedShowIfTarget.withMissing), first);
        }

        [Test]
        public void ADrawerBetweenTwoConditionsDoesNotSwitchOneOff(
            [Values] bool first,
            [Values] bool second
        )
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.first = first;
            target.second = second;

            AssertVisibility(target, nameof(StackedShowIfTarget.ranged), first && second);
        }

        [Test]
        public void NestedTypesUseTheirOwnMembers([Values] bool inner, [Values] bool other)
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.nested.inner = inner;
            target.nested.other = other;

            AssertVisibility(
                target,
                nameof(StackedShowIfTarget.nested) + "." + nameof(StackedShowIfNested.dependent),
                inner && other
            );
        }

        [Test]
        public void APrivateFieldAndItsPrivateConditionCanBeInherited([Values] bool first)
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.first = first;

            AssertVisibility(target, StackedShowIfBase.PrivateField, first);
        }

        [Test]
        public void GenericAndParameterizedOverloadsDoNotHideAPrivateBasePredicate(
            [Values] bool first
        )
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.first = first;

            AssertVisibility(target, nameof(StackedShowIfBase.inheritedMethod), first);
        }

        [TestCase(
            nameof(StackedShowIfTarget.guardedByGetter),
            nameof(StackedShowIfTarget.FailingGetter)
        )]
        [TestCase(
            nameof(StackedShowIfTarget.guardedByMethod),
            nameof(StackedShowIfTarget.FailingMethod)
        )]
        public void AThrowingConditionWarnsOnceAndLeavesTheFieldVisible(
            string field,
            string condition
        )
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            WShowIfPropertyDrawer.ClearCache();
            LogAssert.Expect(
                LogType.Warning,
                new Regex($"WShowIf condition '{condition}'.*InvalidOperationException")
            );

            AssertVisibility(target, field, true);
        }

        [Test]
        public void AThrowingConditionDoesNotOverrideAFollowingFalseCondition()
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            WShowIfPropertyDrawer.ClearCache();
            LogAssert.Expect(
                LogType.Warning,
                new Regex($"WShowIf condition '{nameof(StackedShowIfTarget.FailingMethod)}'")
            );

            AssertVisibility(target, nameof(StackedShowIfTarget.failureBeforeFlag), false);
        }

        [Test]
        public void AFalseConditionSkipsTheNextPredicate()
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();

            AssertVisibility(target, nameof(StackedShowIfTarget.flagBeforeFailure), false);
            Assert.AreEqual(0, target.Calls);
        }

        [Test]
        public void AConditionCanExitTheInspector()
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            using SerializedObject serialized = new(target);
            SerializedProperty property = serialized.FindProperty(
                nameof(StackedShowIfTarget.exits)
            );

            Assert.Throws<ExitGUIException>(() =>
                WShowIfPropertyDrawer.ShouldShowProperty(property)
            );
        }

        [Test]
        public void ACustomInspectorHidesTheWholeList([Values] bool first, [Values] bool second)
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.first = first;
            target.second = second;
            using SerializedObject serialized = new(target);

            Assert.AreEqual(
                first && second,
                WShowIfPropertyDrawer.ShouldShowProperty(
                    serialized.FindProperty(nameof(StackedShowIfTarget.list))
                )
            );
        }

        [UnityTest]
        public IEnumerator TheFieldIsDrawnOnceByItsOwnDrawer(
            [Values] bool first,
            [Values] bool second
        )
        {
            StackedShowIfTarget target = CreateScriptableObject<StackedShowIfTarget>();
            target.first = first;
            target.second = second;
            using SerializedObject serialized = new(target);
            SerializedProperty property = serialized.FindProperty(
                nameof(StackedShowIfTarget.probed)
            );
            Assert.AreEqual(
                first && second ? DrawProbeDrawer.Height : 0f,
                EditorGUI.GetPropertyHeight(property, true)
            );

            DrawProbeDrawer.Repaints = 0;
            yield return TestIMGUIExecutor.Run(() =>
                EditorGUI.PropertyField(Position, property, true)
            );

            Assert.AreEqual(first && second ? 1 : 0, DrawProbeDrawer.Repaints);
        }

        [Test]
        public void ConditionsAreReadOncePerField()
        {
            FieldInfo field = typeof(StackedShowIfTarget).GetField(
                nameof(StackedShowIfTarget.three)
            );

            Assert.AreEqual(3, ShowIfConditionEvaluator.GetConditions(field).Length);
            Assert.AreSame(
                ShowIfConditionEvaluator.GetConditions(field),
                ShowIfConditionEvaluator.GetConditions(field)
            );
        }
    }
}
