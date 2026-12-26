// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.CustomDrawers
{
    using System.Collections;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class WMinMaxRangePropertyDrawerTests : CommonTestBase
    {
        private static readonly WMinMaxRangeAttribute ZeroToTen = new(0f, 10f);

        [TestCase(2f, 5f, true, 3.5f, 3.5f, 5f, TestName = "Lower.Inside")]
        [TestCase(2f, 5f, false, 3.5f, 2f, 3.5f, TestName = "Upper.Inside")]
        [TestCase(2f, 5f, true, 8f, 8f, 8f, TestName = "Lower.PassesUpper")]
        [TestCase(2f, 5f, false, 1f, 1f, 1f, TestName = "Upper.PassesLower")]
        [TestCase(2f, 5f, true, -4f, 0f, 5f, TestName = "Lower.BelowTheRange")]
        [TestCase(2f, 5f, false, 40f, 2f, 10f, TestName = "Upper.AboveTheRange")]
        [TestCase(2f, 50f, true, 3f, 3f, 50f, TestName = "Lower.KeepsAnUpperOutsideTheRange")]
        [TestCase(-7f, 5f, false, 6f, -7f, 6f, TestName = "Upper.KeepsALowerOutsideTheRange")]
        [TestCase(2f, 5f, true, float.NaN, 2f, 5f, TestName = "Lower.NaNIsIgnored")]
        public void EditingOneEndKeepsTheRangeInOrder(
            float x,
            float y,
            bool isLower,
            float value,
            float expectedX,
            float expectedY
        )
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.range = new Vector2(x, y);
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.range)
            );

            WMinMaxRangePropertyDrawer.SetEnd(property, ZeroToTen, isLower, value);
            serializedObject.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2(expectedX, expectedY), target.range);
        }

        [TestCase(true, -3, 1, 5, TestName = "Lower.StopsAtTheFirstWholeNumber")]
        [TestCase(false, 40, 2, 10, TestName = "Upper.StopsAtTheLastWholeNumber")]
        [TestCase(true, 7, 7, 7, TestName = "Lower.PassesUpper.WholeNumbers")]
        public void EditingAWholeNumberRange(bool isLower, int value, int expectedX, int expectedY)
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.whole = new Vector2Int(2, 5);
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.whole)
            );

            WMinMaxRangePropertyDrawer.SetEnd(
                property,
                new WMinMaxRangeAttribute(0.5f, 10.5f),
                isLower,
                value
            );
            serializedObject.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2Int(expectedX, expectedY), target.whole);
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void AnEmptyIntegerRangeLeavesTheSelectionAlone(bool isLower, bool fromSlider)
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.noWholeNumber = new Vector2Int(4, 8);
            second.noWholeNumber = new Vector2Int(3, 7);
            using SerializedObject selection = new(new Object[] { first, second });
            SerializedProperty property = selection.FindProperty(
                nameof(MinMaxRangeTarget.noWholeNumber)
            );

            WMinMaxRangePropertyDrawer.SetEnd(
                property,
                new WMinMaxRangeAttribute(0.2f, 0.8f),
                isLower,
                42,
                fromSlider
            );

            Assert.IsFalse(selection.ApplyModifiedProperties());
            Assert.AreEqual(new Vector2Int(4, 8), first.noWholeNumber);
            Assert.AreEqual(new Vector2Int(3, 7), second.noWholeNumber);
        }

        [TestCase(0, 16777219, true, 16777220, 16777220)]
        [TestCase(16777217, 20000000, false, 16777216, 16777216)]
        [TestCase(int.MinValue, int.MaxValue - 1, true, int.MaxValue, int.MaxValue)]
        public void IntegerEditsPreservePrecisionBeyondTheFloatMantissa(
            int x,
            int y,
            bool isLower,
            int value,
            int expected
        )
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.whole = new Vector2Int(x, y);
            using SerializedObject serialized = new(target);
            SerializedProperty property = serialized.FindProperty(nameof(MinMaxRangeTarget.whole));

            WMinMaxRangePropertyDrawer.SetEnd(
                property,
                new WMinMaxRangeAttribute(-1e12f, 1e12f),
                isLower,
                value
            );
            serialized.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2Int(expected, expected), target.whole);
        }

        [TestCase(3, 6, 7, 3.4999998f, 6.5f, 4, 7, TestName = "Move.HalfStep")]
        [TestCase(4, 7, 7, 3.472656f, 6.472656f, 3, 6, TestName = "Move.Back")]
        [TestCase(6, 3, 7, 3.4999998f, 6.5f, 4, 7, TestName = "Move.Reversed")]
        [TestCase(-1, 3, 7, 1f, 4f, 1, 4, TestName = "Move.Clipped")]
        [TestCase(
            20000000,
            50000001,
            100000000,
            45000000f,
            75000000f,
            45000000,
            75000001,
            TestName = "Move.Wide"
        )]
        [TestCase(
            20000000,
            50000001,
            100000000,
            70000000f,
            100000000f,
            69999999,
            100000000,
            TestName = "Move.UpperStop"
        )]
        [TestCase(
            20000000,
            50000001,
            100000000,
            0f,
            30000000f,
            0,
            30000001,
            TestName = "Move.LowerStop"
        )]
        [TestCase(3, 6, 7, 3.5f, 6f, 4, 6, TestName = "Move.LowerHandleOnly")]
        [TestCase(3, 6, 7, 3f, 6.5f, 3, 7, TestName = "Move.UpperHandleOnly")]
        public void MovingTheIntervalKeepsItsVisibleLengthUnlessResized(
            int x,
            int y,
            int maximum,
            float lower,
            float upper,
            int expectedX,
            int expectedY
        )
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.whole = new Vector2Int(x, y);
            using SerializedObject serialized = new(target);
            SerializedProperty property = serialized.FindProperty(nameof(MinMaxRangeTarget.whole));
            float shownLower = Mathf.Max(0, Mathf.Min(x, y));
            float shownUpper = Mathf.Max(x, y);

            // Unity returns lower + width as a float. At half steps only one end may round up.
            WMinMaxRangePropertyDrawer.ApplySliderChange(
                property,
                new WMinMaxRangeAttribute(0f, maximum),
                (shownLower, shownUpper),
                (lower, upper)
            );
            serialized.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2Int(expectedX, expectedY), target.whole);
        }

        [Test]
        public void ReturningABroadIntervalToItsStartKeepsTheLowBits()
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.whole = new Vector2Int(20000001, 50000001);
            second.whole = new Vector2Int(3000000, 4000000);
            WMinMaxRangeAttribute range = new(0f, 100000000f);
            using SerializedObject selection = new(new Object[] { first, second });
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.whole));

            (float, float) shown = (20000000f, 50000000f);
            (float, float) moved = (45000000f, 75000000f);
            WMinMaxRangePropertyDrawer.ApplySliderChange(property, range, shown, moved);
            selection.ApplyModifiedProperties();
            Assert.AreEqual(new Vector2Int(45000001, 75000001), first.whole);
            Assert.AreEqual(new Vector2Int(28000000, 29000000), second.whole);

            WMinMaxRangePropertyDrawer.ApplySliderChange(property, range, moved, shown);
            selection.ApplyModifiedProperties();
            Assert.AreEqual(new Vector2Int(20000001, 50000001), first.whole);
            Assert.AreEqual(new Vector2Int(3000000, 4000000), second.whole);
        }

        [Test]
        public void ReturningAcrossFloatScalesUsesTheExactPressedValue()
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.whole = new Vector2Int(45000002, 75000002);
            WMinMaxRangeAttribute range = new(0f, 100000000f);
            using SerializedObject selection = new(target);
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.whole));
            (float, double) press = (45000000f, 45000002d);

            WMinMaxRangePropertyDrawer.ApplySliderChange(
                property,
                range,
                (45000000f, 75000000f),
                (20000000f, 50000000f),
                press
            );
            selection.ApplyModifiedProperties();
            Assert.AreEqual(new Vector2Int(20000002, 50000002), target.whole);

            WMinMaxRangePropertyDrawer.ApplySliderChange(
                property,
                range,
                (20000002f, 50000000f),
                (45000000f, 75000000f),
                press
            );
            selection.ApplyModifiedProperties();
            Assert.AreEqual(new Vector2Int(45000002, 75000002), target.whole);
        }

        [Test]
        public void AHalfStepDoesNotCollapseANarrowFloatInterval()
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.range = new Vector2(100000008f, 100000016f);
            using SerializedObject selection = new(target);
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.range));

            WMinMaxRangePropertyDrawer.ApplySliderChange(
                property,
                new WMinMaxRangeAttribute(100000000f, 100000032f),
                (8f, 16f),
                (12f, 20f)
            );
            selection.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2(100000016f, 100000024f), target.range);
        }

        [Test]
        public void RepeatedDragsAcrossAPowerOfTwoKeepBothHandlesTogether()
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.range = new Vector2(16777152f, 16777280f);
            WMinMaxRangeAttribute range = new(16777088f, 16777344f);
            using SerializedObject selection = new(target);
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.range));

            // Above 2^24 only even whole numbers are representable. The lower end can still move by one.
            for (int i = 1; i <= 64; ++i)
            {
                float shown = target.range.x - range.Min;
                WMinMaxRangePropertyDrawer.ApplySliderChange(
                    property,
                    range,
                    (shown, shown + 128f),
                    (64f + i, 192f + i)
                );
                selection.ApplyModifiedProperties();
                Assert.AreEqual(128f, target.range.y - target.range.x, $"Step {i}");
            }
            Assert.AreEqual(new Vector2(16777216f, 16777344f), target.range);
        }

        [Test]
        public void TheWholeSelectionUsesARepresentableMove()
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.range = new Vector2(16777104f, 16777184f);
            second.range = new Vector2(16777232f, 16777312f);
            WMinMaxRangeAttribute range = new(16777088f, 16777344f);
            using SerializedObject selection = new(new Object[] { first, second });
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.range));

            WMinMaxRangePropertyDrawer.ApplySliderChange(property, range, (16f, 96f), (17f, 97f));
            selection.ApplyModifiedProperties();
            Assert.AreEqual(new Vector2(16777104f, 16777184f), first.range);
            Assert.AreEqual(new Vector2(16777232f, 16777312f), second.range);

            WMinMaxRangePropertyDrawer.ApplySliderChange(property, range, (16f, 96f), (18f, 98f));
            selection.ApplyModifiedProperties();
            Assert.AreEqual(new Vector2(16777106f, 16777186f), first.range);
            Assert.AreEqual(new Vector2(16777234f, 16777314f), second.range);
        }

        [TestCase(128f, 131f, TestName = "Width.Interior")]
        [TestCase(253f, 256f, TestName = "Width.UpperStop")]
        [TestCase(-131f, -128f, TestName = "Width.Negative")]
        [TestCase(-256f, -253f, TestName = "Width.LowerStop")]
        public void AnUnrepresentableMoveKeepsTheThreeUnitInterval(float lower, float upper)
        {
            bool positive = 0f < lower;
            WMinMaxRangeAttribute range = positive
                ? new WMinMaxRangeAttribute(16777088f, 16777344f)
                : new WMinMaxRangeAttribute(-16777344f, -16777088f);
            Vector2 original = positive
                ? new Vector2(16777215f, 16777218f)
                : new Vector2(-16777218f, -16777215f);
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.range = original;
            using SerializedObject selection = new(target);
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.range));

            WMinMaxRangePropertyDrawer.ApplySliderChange(
                property,
                range,
                positive ? (127f, 130f) : (-130f, -127f),
                (lower, upper)
            );

            Assert.IsFalse(selection.ApplyModifiedProperties());
            Assert.AreEqual(original, target.range);
        }

        [Test]
        public void ALaterStopCannotChangeAnEarlierIntervalsWidth()
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.range = new Vector2(16777215f, 16777218f);
            second.range = new Vector2(16777089f, 16777111f);
            WMinMaxRangeAttribute range = new(16777088f, 16777344f);
            using SerializedObject selection = new(new Object[] { first, second });
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.range));

            // Both ends of the first interval can move by four, but the second interval limits the move to one.
            WMinMaxRangePropertyDrawer.ApplySliderChange(
                property,
                range,
                (127f, 130f),
                (123f, 126f)
            );
            selection.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2(16777215f, 16777218f), first.range);
            Assert.AreEqual(new Vector2(16777089f, 16777111f), second.range);
        }

        [Test]
        public void ARepresentableMovePreservesTheThreeUnitInterval()
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.range = new Vector2(16777215f, 16777218f);
            using SerializedObject selection = new(target);
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.range));

            WMinMaxRangePropertyDrawer.ApplySliderChange(
                property,
                new WMinMaxRangeAttribute(16777088f, 16777344f),
                (127f, 130f),
                (125f, 128f)
            );
            selection.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2(16777213f, 16777216f), target.range);
        }

        [Test]
        public void MovingSeveralRangesPreservesEachWidthAndUndo()
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.range = new Vector2(1f, 3f);
            second.range = new Vector2(8f, 4f);
            using SerializedObject selection = new(new Object[] { first, second });
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.range));

            Undo.IncrementCurrentGroup();
            WMinMaxRangePropertyDrawer.ApplySliderChange(property, ZeroToTen, (1f, 3f), (5f, 7f));
            selection.ApplyModifiedProperties();

            // The second interval can move only two units before it hits the upper bound.
            Assert.AreEqual(new Vector2(3f, 5f), first.range);
            Assert.AreEqual(new Vector2(6f, 10f), second.range);
            Undo.PerformUndo();
            Assert.AreEqual(new Vector2(1f, 3f), first.range);
            Assert.AreEqual(new Vector2(8f, 4f), second.range);
        }

        [TestCase(true, 4f, 4f, 8f, 4f, 9f)]
        [TestCase(false, 7f, 3f, 7f, 1f, 7f)]
        public void SliderEditsPreserveEachSelectionsOppositeHandle(
            bool isLower,
            float value,
            float x,
            float y,
            float otherX,
            float otherY
        )
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.range = new Vector2(8f, 3f);
            second.range = new Vector2(1f, 9f);
            using SerializedObject selection = new(new Object[] { first, second });
            SerializedProperty property = selection.FindProperty(nameof(MinMaxRangeTarget.range));

            Undo.IncrementCurrentGroup();
            WMinMaxRangePropertyDrawer.SetEnd(
                property,
                ZeroToTen,
                isLower,
                value,
                fromSlider: true
            );
            selection.ApplyModifiedProperties();
            Assert.AreEqual(new Vector2(x, y), first.range);
            Assert.AreEqual(new Vector2(otherX, otherY), second.range);
            Undo.PerformUndo();
            Assert.AreEqual(new Vector2(8f, 3f), first.range);
            Assert.AreEqual(new Vector2(1f, 9f), second.range);
        }

        [Test]
        public void EditingSeveralObjectsChangesOnlyTheEditedEndUnlessItIsPassed()
        {
            MinMaxRangeTarget narrow = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget wide = CreateScriptableObject<MinMaxRangeTarget>();
            narrow.range = new Vector2(1f, 3f);
            wide.range = new Vector2(2f, 9f);
            using SerializedObject serializedObject = new(new Object[] { narrow, wide });
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.range)
            );

            WMinMaxRangePropertyDrawer.SetEnd(property, ZeroToTen, isLower: true, 5f);
            serializedObject.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2(5f, 5f), narrow.range, "The upper end has to follow.");
            Assert.AreEqual(new Vector2(5f, 9f), wide.range, "The upper end must stay.");
        }

        [Test]
        public void TheValueOfOneObjectReplacesMixedValues()
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.whole = new Vector2Int(2, 8);
            second.whole = new Vector2Int(4, 9);
            using SerializedObject serializedObject = new(new Object[] { first, second });
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.whole)
            );

            WMinMaxRangePropertyDrawer.SetEnd(property, ZeroToTen, isLower: true, 2);
            serializedObject.ApplyModifiedProperties();

            Assert.AreEqual(new Vector2Int(2, 8), first.whole);
            Assert.AreEqual(new Vector2Int(2, 9), second.whole);
        }

        [UnityTest]
        public IEnumerator DrawingMixedValuesChangesNoObject()
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.range = new Vector2(1f, 3f);
            second.range = new Vector2(2f, 9f);
            first.whole = new Vector2Int(2, 8);
            second.whole = new Vector2Int(4, 9);
            using SerializedObject serializedObject = new(new Object[] { first, second });
            SerializedProperty range = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.range)
            );
            SerializedProperty whole = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.whole)
            );
            Rect position = new(0f, 0f, 400f, EditorGUIUtility.singleLineHeight);

            yield return TestIMGUIExecutor.Run(() =>
            {
                EditorGUI.PropertyField(position, range);
                EditorGUI.PropertyField(position, whole);
            });

            Assert.IsFalse(serializedObject.ApplyModifiedProperties());
            Assert.AreEqual(new Vector2(1f, 3f), first.range);
            Assert.AreEqual(new Vector2(2f, 9f), second.range);
            Assert.AreEqual(new Vector2Int(2, 8), first.whole);
            Assert.AreEqual(new Vector2Int(4, 9), second.whole);
        }

        [Test]
        public void OneUndoRestoresBothEndsOnEveryObject()
        {
            MinMaxRangeTarget first = CreateScriptableObject<MinMaxRangeTarget>();
            MinMaxRangeTarget second = CreateScriptableObject<MinMaxRangeTarget>();
            first.range = new Vector2(1f, 3f);
            second.range = new Vector2(2f, 9f);
            using SerializedObject serializedObject = new(new Object[] { first, second });
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.range)
            );

            Undo.IncrementCurrentGroup();
            WMinMaxRangePropertyDrawer.SetEnd(property, ZeroToTen, isLower: true, 5f);
            serializedObject.ApplyModifiedProperties();
            Undo.PerformUndo();

            Assert.AreEqual(new Vector2(1f, 3f), first.range);
            Assert.AreEqual(new Vector2(2f, 9f), second.range);
        }

        [UnityTest]
        public IEnumerator DrawingNeverChangesSavedValues(
            [Values(60f, 400f)] float width,
            [Values(0, 3)] int indent
        )
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            Vector2[] saved =
            {
                new(2f, 5f),
                new(-7f, 50f),
                new(8f, 3f),
                new(float.NaN, float.PositiveInfinity),
            };
            target.list.AddRange(saved);
            target.whole = new Vector2Int(int.MaxValue, int.MinValue);
            using SerializedObject serializedObject = new(target);
            SerializedProperty list = serializedObject.FindProperty(nameof(MinMaxRangeTarget.list));
            SerializedProperty whole = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.whole)
            );
            Rect position = new(0f, 0f, width, EditorGUIUtility.singleLineHeight);
            int indentAfter = -1;

            yield return TestIMGUIExecutor.Run(() =>
            {
                int before = EditorGUI.indentLevel;
                EditorGUI.indentLevel = indent;
                for (int i = 0; i < saved.Length; ++i)
                {
                    EditorGUI.PropertyField(position, list.GetArrayElementAtIndex(i));
                }
                EditorGUI.PropertyField(position, whole);
                indentAfter = EditorGUI.indentLevel;
                EditorGUI.indentLevel = before;
            });

            Assert.AreEqual(indent, indentAfter, "The drawer has to restore the indentation.");
            Assert.IsFalse(serializedObject.ApplyModifiedProperties());
            Assert.AreEqual(saved.Length, target.list.Count);
            for (int i = 0; i < saved.Length; ++i)
            {
                // Vector2 compares with ==, which is false for NaN.
                Assert.AreEqual(
                    (saved[i].x, saved[i].y),
                    (target.list[i].x, target.list[i].y),
                    $"Element {i}"
                );
            }
            Assert.AreEqual(new Vector2Int(int.MaxValue, int.MinValue), target.whole);
        }

        [UnityTest]
        public IEnumerator ClickingTheTrackMovesBothEndsInsideTheRange([Values(1f, -7f)] float x)
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.range = new Vector2(x, 3f);
            float shownLength = 3f - Mathf.Max(0f, x);
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.range)
            );
            Rect position = new(0f, 0f, 400f, EditorGUIUtility.singleLineHeight);
            Vector2 nearTheUpperField = new(330f, position.center.y);

            yield return TestIMGUIExecutor.RunMouseDown(
                () => EditorGUI.PropertyField(position, property, GUIContent.none),
                nearTheUpperField
            );
            GUIUtility.hotControl = 0;
            serializedObject.ApplyModifiedProperties();

            Assert.Less(3f, target.range.x);
            Assert.AreEqual(shownLength, target.range.y - target.range.x, 1e-3f);
            Assert.LessOrEqual(target.range.y, 10f);
        }

        [UnityTest]
        public IEnumerator DraggingBetweenTheHandlesMovesTheWholeInterval()
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.whole = new Vector2Int(2, 6);
            using SerializedObject serialized = new(target);
            SerializedProperty property = serialized.FindProperty(nameof(MinMaxRangeTarget.whole));
            Rect position = new(0f, 0f, 400f, EditorGUIUtility.singleLineHeight);
            Vector2 middle = new(154f, position.center.y);

            try
            {
                yield return TestIMGUIExecutor.RunMouseDrag(
                    () => EditorGUI.PropertyField(position, property, GUIContent.none),
                    middle,
                    middle + new Vector2(64f, 0f)
                );
            }
            finally
            {
                GUIUtility.hotControl = 0;
            }
            serialized.ApplyModifiedProperties();

            Assert.Greater(target.whole.x, 2);
            Assert.AreEqual(4, target.whole.y - target.whole.x);
            Assert.LessOrEqual(target.whole.y, 10);
        }

        [UnityTest]
        public IEnumerator PressingTheSliderEndsATextEditAndWritesNothingYet()
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.range = new Vector2(1f, 3f);
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.range)
            );
            Rect position = new(0f, 0f, 400f, EditorGUIUtility.singleLineHeight);
            Vector2 track = new(330f, position.center.y);
            const int otherControl = 987654;
            int focusAfterPress = otherControl;
            bool editingAfterPress = true;

            yield return TestIMGUIExecutor.RunMouseDown(
                () =>
                {
                    bool press = Event.current.type == EventType.MouseDown;
                    if (press)
                    {
                        GUIUtility.keyboardControl = otherControl;
                        EditorGUIUtility.editingTextField = true;
                    }
                    EditorGUI.PropertyField(position, property, GUIContent.none);
                    if (press)
                    {
                        focusAfterPress = GUIUtility.keyboardControl;
                        editingAfterPress = EditorGUIUtility.editingTextField;
                    }
                },
                track
            );
            GUIUtility.hotControl = 0;
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;

            Assert.AreEqual(0, focusAfterPress);
            Assert.IsFalse(editingAfterPress);
            Assert.IsFalse(serializedObject.ApplyModifiedProperties());
            Assert.AreEqual(new Vector2(1f, 3f), target.range);
        }

        [UnityTest]
        public IEnumerator DragAfterFocusLossKeepsTheCommittedNumber()
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            target.range = new Vector2(1f, 3f);
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MinMaxRangeTarget.range)
            );
            Rect position = new(0f, 0f, 400f, EditorGUIUtility.singleLineHeight);
            Vector2 lowerHandle = new(86f, position.center.y);
            int hotBefore = 0;
            int hotAfter = -1;
            bool dragged = false;

            try
            {
                yield return TestIMGUIExecutor.RunMouseDrag(
                    () =>
                    {
                        EventType input = Event.current.type;
                        if (input == EventType.MouseDown)
                        {
                            hotBefore = GUIUtility.hotControl;
                            GUIUtility.keyboardControl = 987654;
                            EditorGUIUtility.editingTextField = true;
                        }
                        else if (input == EventType.MouseDrag)
                        {
                            // Model the delayed upper field committing between the press and drag.
                            property.vector2Value = new Vector2(1f, 7f);
                            dragged = true;
                        }
                        EditorGUI.PropertyField(position, property, GUIContent.none);
                        if (input == EventType.MouseDown)
                        {
                            hotAfter = GUIUtility.hotControl;
                        }
                    },
                    lowerHandle,
                    lowerHandle + new Vector2(30f, 0f)
                );
            }
            finally
            {
                GUIUtility.hotControl = 0;
                GUIUtility.keyboardControl = 0;
                EditorGUIUtility.editingTextField = false;
            }

            Assert.IsTrue(dragged);
            Assert.AreEqual(
                hotBefore,
                hotAfter,
                "The press must not start a drag with stale values."
            );
            serializedObject.ApplyModifiedProperties();
            Assert.AreEqual(new Vector2(1f, 7f), target.range);
        }

        [UnityTest]
        public IEnumerator AReadOnlyRangeIgnoresClicks(
            [Values(nameof(MinMaxRangeTarget.rangeFirst), nameof(MinMaxRangeTarget.readOnlyFirst))]
                string field
        )
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            Vector2 initial = new(1f, 3f);
            target.rangeFirst = initial;
            target.readOnlyFirst = initial;
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(field);
            Rect position = new(0f, 0f, 400f, EditorGUIUtility.singleLineHeight);

            try
            {
                yield return TestIMGUIExecutor.RunMouseDown(
                    () => EditorGUI.PropertyField(position, property, GUIContent.none),
                    new Vector2(330f, position.center.y)
                );
            }
            finally
            {
                GUIUtility.hotControl = 0;
            }

            Assert.IsFalse(serializedObject.ApplyModifiedProperties());
            Assert.AreEqual(initial, target.rangeFirst);
            Assert.AreEqual(initial, target.readOnlyFirst);
        }

        [TestCase(nameof(MinMaxRangeTarget.wrongType))]
        [TestCase(nameof(MinMaxRangeTarget.nanBound))]
        [TestCase(nameof(MinMaxRangeTarget.noWholeNumber))]
        public void AnUnusableFieldKeepsItsNormalFieldUnderAHelpText(string field)
        {
            MinMaxRangeTarget target = CreateScriptableObject<MinMaxRangeTarget>();
            using SerializedObject serializedObject = new(target);

            float usable = EditorGUI.GetPropertyHeight(
                serializedObject.FindProperty(nameof(MinMaxRangeTarget.range))
            );
            float unusable = EditorGUI.GetPropertyHeight(serializedObject.FindProperty(field));

            Assert.AreEqual(EditorGUIUtility.singleLineHeight, usable);
            Assert.Less(2f * usable, unusable);
        }
    }
}
