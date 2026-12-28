// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.WButton
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Utils.WButton;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class WButtonComponentArgumentsTests : CommonTestBase
    {
        private WButtonMethodState _first;
        private WButtonMethodState _second;
        private WButtonMethodState[] _selection;

        private static IEnumerable<TestCaseData> ComponentCases()
        {
            yield return CreateCase(
                "Vector2.Y",
                nameof(WButtonComponentArgumentsTarget.ReceiveVector2),
                new Vector2(1, 2),
                new Vector2(1, 4),
                1,
                new Vector2(1, 7),
                new Vector2(1, 7),
                1
            );
            yield return CreateCase(
                "Vector3.Y",
                nameof(WButtonComponentArgumentsTarget.ReceiveVector3),
                new Vector3(1, 2, 3),
                new Vector3(1, 5, 6),
                1,
                new Vector3(1, 7, 3),
                new Vector3(1, 7, 6),
                1,
                2
            );
            yield return CreateCase(
                "Vector4.W",
                nameof(WButtonComponentArgumentsTarget.ReceiveVector4),
                new Vector4(1, 2, 3, 4),
                new Vector4(5, 2, 3, 8),
                3,
                new Vector4(1, 2, 3, 7),
                new Vector4(5, 2, 3, 7),
                0,
                3
            );
            yield return CreateCase(
                "Vector2Int.X",
                nameof(WButtonComponentArgumentsTarget.ReceiveVector2Int),
                new Vector2Int(1, 2),
                new Vector2Int(3, 4),
                0,
                new Vector2Int(7, 2),
                new Vector2Int(7, 4),
                0,
                1
            );
            yield return CreateCase(
                "Vector3Int.Z",
                nameof(WButtonComponentArgumentsTarget.ReceiveVector3Int),
                new Vector3Int(1, 2, 3),
                new Vector3Int(4, 5, 3),
                2,
                new Vector3Int(1, 2, 7),
                new Vector3Int(4, 5, 7),
                0,
                1
            );
            yield return CreateCase(
                "Rect.Width",
                nameof(WButtonComponentArgumentsTarget.ReceiveRect),
                new Rect(1, 2, 3, 4),
                new Rect(5, 2, 9, 4),
                2,
                new Rect(1, 2, 7, 4),
                new Rect(5, 2, 7, 4),
                0,
                2
            );
            yield return CreateCase(
                "Bounds.CenterY",
                nameof(WButtonComponentArgumentsTarget.ReceiveBounds),
                CreateBounds(1, 2, 3, 4),
                CreateBounds(1, 5, 3, 6),
                1,
                CreateBounds(1, 7, 3, 4),
                CreateBounds(1, 7, 3, 6),
                1,
                5
            );
            yield return CreateCase(
                "Bounds.ExtentsZ",
                nameof(WButtonComponentArgumentsTarget.ReceiveBounds),
                CreateBounds(1, 2, 3, 4),
                CreateBounds(1, 5, 3, 6),
                5,
                CreateBounds(1, 2, 3, 7),
                CreateBounds(1, 5, 3, 7),
                1,
                5
            );
            yield return CreateCase(
                "RectInt.Height",
                nameof(WButtonComponentArgumentsTarget.ReceiveRectInt),
                new RectInt(1, 2, 3, 4),
                new RectInt(5, 2, 9, 4),
                3,
                new RectInt(1, 2, 3, 7),
                new RectInt(5, 2, 9, 7),
                0,
                2
            );
            yield return CreateCase(
                "RectInt.X",
                nameof(WButtonComponentArgumentsTarget.ReceiveRectInt),
                new RectInt(1, 2, 3, 4),
                new RectInt(5, 2, 9, 4),
                0,
                new RectInt(7, 2, 3, 4),
                new RectInt(7, 2, 9, 4),
                0,
                2
            );
            yield return CreateCase(
                "BoundsInt.PositionY",
                nameof(WButtonComponentArgumentsTarget.ReceiveBoundsInt),
                new BoundsInt(1, 2, 3, 4, 5, 6),
                new BoundsInt(1, 7, 3, 4, 5, 9),
                1,
                new BoundsInt(1, 7, 3, 4, 5, 6),
                new BoundsInt(1, 7, 3, 4, 5, 9),
                1,
                5
            );
            yield return CreateCase(
                "BoundsInt.SizeZ",
                nameof(WButtonComponentArgumentsTarget.ReceiveBoundsInt),
                new BoundsInt(1, 2, 3, 4, 5, 6),
                new BoundsInt(1, 7, 3, 4, 5, 9),
                5,
                new BoundsInt(1, 2, 3, 4, 5, 7),
                new BoundsInt(1, 7, 3, 4, 5, 7),
                1,
                5
            );
            yield return CreateCase(
                "Quaternion.X",
                nameof(WButtonComponentArgumentsTarget.ReceiveQuaternion),
                new Quaternion(0, 0, 0, 1),
                new Quaternion(0, 1, 0, 0),
                0,
                new Quaternion(7, 0, 0, 1).normalized,
                new Quaternion(7, 1, 0, 0).normalized,
                1,
                3
            );
        }

        // The last argument copies the only field that may change.
        private static IEnumerable<TestCaseData> LastRowCases()
        {
            yield return CreateLastRowCase(
                nameof(WButtonComponentArgumentsTarget.ReceiveRect),
                new Rect(1, 2, 3, 4),
                new Rect(5, 6, 7, 8),
                (value, edited) =>
                {
                    value.width = edited.width;
                    return value;
                }
            );
            yield return CreateLastRowCase(
                nameof(WButtonComponentArgumentsTarget.ReceiveBounds),
                new Bounds(new Vector3(1, 2, 3), new Vector3(4, 6, 8)),
                new Bounds(new Vector3(5, 6, 7), new Vector3(10, 12, 14)),
                (value, edited) =>
                {
                    Vector3 extents = value.extents;
                    extents.x = edited.extents.x;
                    value.extents = extents;
                    return value;
                }
            );
            yield return CreateLastRowCase(
                nameof(WButtonComponentArgumentsTarget.ReceiveRectInt),
                new RectInt(1, 2, 3, 4),
                new RectInt(5, 6, 7, 8),
                (value, edited) =>
                {
                    value.width = edited.width;
                    return value;
                }
            );
            yield return CreateLastRowCase(
                nameof(WButtonComponentArgumentsTarget.ReceiveBoundsInt),
                new BoundsInt(1, 2, 3, 4, 5, 6),
                new BoundsInt(7, 8, 9, 10, 11, 12),
                (value, edited) =>
                {
                    Vector3Int size = value.size;
                    size.x = edited.size.x;
                    value.size = size;
                    return value;
                }
            );
        }

        private static TestCaseData CreateLastRowCase<T>(
            string methodName,
            T first,
            T second,
            Func<T, T, T> copyEditedField
        )
        {
            Func<object, object, object> copy = (value, edited) =>
                copyEditedField((T)value, (T)edited);
            return new TestCaseData(methodName, first, second, copy).SetName(
                $"Component.{typeof(T).Name}.LastRow.ChangesOneField"
            );
        }

        private static IEnumerable<TestCaseData> LayoutCases()
        {
            foreach (TestCaseData data in ComponentCases())
            {
                object[] arguments = data.Arguments;
                yield return new TestCaseData(arguments[0], arguments[1], arguments[2]).SetName(
                    data.TestName.Replace("ChangesAlone", "KeepsTheLayoutOfOne")
                );
            }
        }

        private static TestCaseData CreateCase(
            string name,
            string methodName,
            object first,
            object second,
            int component,
            object expectedFirst,
            object expectedSecond,
            params int[] mixedComponents
        )
        {
            return new TestCaseData(
                methodName,
                first,
                second,
                component,
                expectedFirst,
                expectedSecond,
                mixedComponents
            ).SetName($"Component.{name}.ChangesAlone");
        }

        // Extents are fixed on X and Y so that only Z differs between two of these.
        private static Bounds CreateBounds(float x, float y, float z, float extentsZ)
        {
            return new Bounds
            {
                center = new Vector3(x, y, z),
                extents = new Vector3(1, 2, extentsZ),
            };
        }

        private static void Drain(IEnumerator pump)
        {
            while (pump.MoveNext()) { }
        }

        // The array is the last argument, so its element owns the last row.
        private static object GetElement(WButtonMethodState state)
        {
            return ((Array)state.Parameters[1].CurrentValue).GetValue(0);
        }

        private static Rect FindLastRow(Action draw)
        {
            Rect row = default;
            Drain(
                TestIMGUIExecutor.Run(() =>
                {
                    draw();
                    if (Event.current.type == EventType.Repaint)
                    {
                        row = GUILayoutUtility.GetLastRect();
                    }
                })
            );
            return row;
        }

        [TestCaseSource(nameof(ComponentCases))]
        public void AnEditChangesOnlyItsComponentOnEachTarget(
            string methodName,
            object first,
            object second,
            int component,
            object expectedFirst,
            object expectedSecond,
            int[] mixedComponents
        )
        {
            Type type = first.GetType();
            foreach (bool reversed in new[] { false, true })
            {
                Select(methodName, reversed);
                Seed(first, second);

                Assert.That(
                    MixedComponents(type, 0, WButtonComponentDrawer.WholeValue),
                    Is.EqualTo(mixedComponents)
                );
                Assert.That(MixedComponents(type, 1, elementIndex: 0), Is.EqualTo(mixedComponents));
                DrawPassively(incoming: reversed);
                AssertValues(first, second);

                WButtonComponentDrawer.ApplyNewComponent(
                    _selection,
                    parameterIndex: 0,
                    WButtonComponentDrawer.WholeValue,
                    type,
                    component,
                    newComponent: 7
                );
                WButtonComponentDrawer.ApplyNewComponent(
                    _selection,
                    parameterIndex: 1,
                    elementIndex: 0,
                    type,
                    component,
                    newComponent: 7
                );
                AssertValues(expectedFirst, expectedSecond);
            }
        }

        [Test]
        public void DraggingAComponentKeepsTheOthers(
            [Values] bool wideMode,
            [Values] bool element,
            [Values] bool reversed
        )
        {
            Vector3 first = new(1, 2, 3);
            Vector3 second = new(4, 5, 6);
            Select(
                element
                    ? nameof(WButtonComponentArgumentsTarget.ReceiveVector3)
                    : nameof(WButtonComponentArgumentsTarget.ReceiveNullable),
                reversed
            );
            int parameterIndex = element ? 1 : 0;
            _first.Parameters[parameterIndex].CurrentValue = element
                ? new[] { first }
                : (object)first;
            _second.Parameters[parameterIndex].CurrentValue = element
                ? new[] { second }
                : (object)second;

            bool changed = DragComponentLabels(wideMode, () => Read(_first) != first);

            Vector3 editedFirst = Read(_first);
            Vector3 editedSecond = Read(_second);
            Assert.That(changed, Is.True);
            Assert.That(editedFirst.x, Is.Not.EqualTo(first.x));
            Assert.That(editedSecond.x, Is.EqualTo(editedFirst.x));
            Assert.That(editedFirst, Is.EqualTo(new Vector3(editedFirst.x, first.y, first.z)));
            Assert.That(editedSecond, Is.EqualTo(new Vector3(editedSecond.x, second.y, second.z)));

            Vector3 Read(WButtonMethodState state)
            {
                object value = state.Parameters[parameterIndex].CurrentValue;
                return value is Vector3[] elements ? elements[0] : (Vector3)value;
            }
        }

        [TestCaseSource(nameof(LastRowCases))]
        public void DraggingInTheLastRowChangesOneField(
            string methodName,
            object first,
            object second,
            Func<object, object, object> copyEditedField
        )
        {
            foreach (bool wideMode in new[] { false, true })
            {
                Select(methodName, reversed: false);
                Seed(first, second);

                Assert.That(
                    DragComponentLabels(wideMode, () => !first.Equals(GetElement(_first))),
                    Is.True
                );

                object edited = GetElement(_first);
                Assert.That(edited, Is.EqualTo(copyEditedField(first, edited)));
                Assert.That(GetElement(_second), Is.EqualTo(copyEditedField(second, edited)));
            }
        }

        [Test]
        public void OnlyTheComponentThatDiffersIsDrawnMixed([Values] bool reversed)
        {
            Select(nameof(WButtonComponentArgumentsTarget.ReceiveNullable), reversed);
            _first.Parameters[0].CurrentValue = new Vector3(1, 2, 3);
            _second.Parameters[0].CurrentValue = new Vector3(1, 5, 3);

            List<string> texts = ClickAcrossTheLastRow();

            Assert.That(texts, Has.Count.EqualTo(3), string.Join(", ", texts));
            Assert.That(texts[0], Is.EqualTo("1"));
            Assert.That(texts[1], Is.Not.EqualTo("2").And.Not.EqualTo("5"));
            Assert.That(texts[2], Is.EqualTo("3"));
        }

        [TestCaseSource(nameof(LayoutCases))]
        public void SeveralObjectsUseTheLayoutOfOne(string methodName, object first, object second)
        {
            foreach (bool wideMode in new[] { false, true })
            {
                Select(methodName, reversed: false);
                Seed(first, second);
                float several = MeasureHeight(wideMode);
                _selection = new[] { _first };

                Assert.That(several, Is.EqualTo(MeasureHeight(wideMode)), $"wide={wideMode}");
            }
        }

        [TestCase(nameof(WButtonComponentArgumentsTarget.ReceiveOneRectInt))]
        [TestCase(nameof(WButtonComponentArgumentsTarget.ReceiveOneBoundsInt))]
        public void AnIntegerBoxHasNumberFields(string methodName)
        {
            Select(methodName, reversed: false);
            _selection = new[] { _first };
            object untouched = _first.Parameters[0].CurrentValue;

            bool changed = DragComponentLabels(wideMode: true, () =>
                !Equals(untouched, _first.Parameters[0].CurrentValue)
            );

            Assert.That(changed, Is.True);
        }

        [Test]
        public void ATargetWithoutAValueStartsFromTheDefault([Values] bool reversed)
        {
            Select(nameof(WButtonComponentArgumentsTarget.ReceiveNullable), reversed);
            _first.Parameters[0].CurrentValue = null;
            _second.Parameters[0].CurrentValue = new Vector3(1, 2, 3);

            WButtonComponentDrawer.ApplyNewComponent(
                _selection,
                parameterIndex: 0,
                WButtonComponentDrawer.WholeValue,
                typeof(Vector3),
                component: 1,
                newComponent: 7
            );

            Assert.That(_first.Parameters[0].CurrentValue, Is.EqualTo(new Vector3(0, 7, 0)));
            Assert.That(_second.Parameters[0].CurrentValue, Is.EqualTo(new Vector3(1, 7, 3)));
        }

        [Test]
        public void AnElementEditSkipsTargetsWithoutThatIndex()
        {
            Select(nameof(WButtonComponentArgumentsTarget.ReceiveVector2), reversed: false);
            _first.Parameters[1].CurrentValue = new[] { new Vector2(1, 2), new Vector2(3, 4) };
            _second.Parameters[1].CurrentValue = new[] { new Vector2(5, 6) };

            WButtonComponentDrawer.ApplyNewComponent(
                _selection,
                parameterIndex: 1,
                elementIndex: 1,
                typeof(Vector2),
                component: 0,
                newComponent: 7
            );

            Assert.That(
                _first.Parameters[1].CurrentValue,
                Is.EqualTo(new[] { new Vector2(1, 2), new Vector2(7, 4) })
            );
            Assert.That(
                _second.Parameters[1].CurrentValue,
                Is.EqualTo(new[] { new Vector2(5, 6) })
            );
        }

        private void Select(string methodName, bool reversed)
        {
            WButtonMethodMetadata metadata = WButtonMetadataCache
                .GetMetadata(typeof(WButtonComponentArgumentsTarget))
                .First(candidate =>
                    string.Equals(candidate.Method.Name, methodName, StringComparison.Ordinal)
                );
            _first = CreateState(metadata);
            _second = CreateState(metadata);
            _selection = reversed ? new[] { _second, _first } : new[] { _first, _second };
        }

        private WButtonMethodState CreateState(WButtonMethodMetadata metadata)
        {
            WButtonComponentArgumentsTarget target =
                CreateScriptableObject<WButtonComponentArgumentsTarget>();
            return WButtonStateRepository.GetOrCreate(target).GetOrCreateMethodState(metadata);
        }

        private void Seed(object first, object second)
        {
            _first.Parameters[0].CurrentValue = first;
            _first.Parameters[1].CurrentValue = CreateArray(first);
            _second.Parameters[0].CurrentValue = second;
            _second.Parameters[1].CurrentValue = CreateArray(second);

            static Array CreateArray(object element)
            {
                Array array = Array.CreateInstance(element.GetType(), 1);
                array.SetValue(element, 0);
                return array;
            }
        }

        private void AssertValues(object first, object second)
        {
            Assert.That(_first.Parameters[0].CurrentValue, Is.EqualTo(first));
            Assert.That(_second.Parameters[0].CurrentValue, Is.EqualTo(second));
            Assert.That(_first.Parameters[1].CurrentValue, Is.EqualTo(new[] { first }));
            Assert.That(_second.Parameters[1].CurrentValue, Is.EqualTo(new[] { second }));
        }

        private int[] MixedComponents(Type type, int parameterIndex, int elementIndex)
        {
            int count =
                type == typeof(Bounds) || type == typeof(BoundsInt) ? 6
                : type == typeof(Vector2) || type == typeof(Vector2Int) ? 2
                : type == typeof(Vector3) || type == typeof(Vector3Int) ? 3
                : 4;
            return Enumerable
                .Range(0, count)
                .Where(component =>
                    WButtonComponentDrawer.IsMixed(
                        _selection,
                        parameterIndex,
                        elementIndex,
                        type,
                        component
                    )
                )
                .ToArray();
        }

        private float MeasureHeight(bool wideMode)
        {
            float height = 0f;
            Drain(
                TestIMGUIExecutor.Run(() =>
                {
                    GUILayout.BeginVertical();
                    DrawParameters(wideMode);
                    GUILayout.EndVertical();
                    if (Event.current.type == EventType.Repaint)
                    {
                        height = GUILayoutUtility.GetLastRect().height;
                    }
                })
            );
            return height;
        }

        private void DrawParameters(bool wideMode)
        {
            bool previousWideMode = EditorGUIUtility.wideMode;
            try
            {
                EditorGUIUtility.wideMode = wideMode;
                WButtonParameterDrawer.DrawParameters(_selection);
            }
            finally
            {
                EditorGUIUtility.wideMode = previousWideMode;
            }
        }

        // Clicking a field starts an edit of the text that it shows, and a mixed field shows no value.
        private List<string> ClickAcrossTheLastRow()
        {
            Action draw = () => DrawParameters(wideMode: true);
            Rect row = FindLastRow(draw);
            List<string> texts = new();
            string previous = null;
            for (float x = row.x + 2f; x < row.xMax; x += 8f)
            {
                string text = null;
                void ReadOnPress()
                {
                    bool pressed = Event.current.type == EventType.MouseDown;
                    draw();
                    if (pressed)
                    {
                        text = TestIMGUIExecutor.GetEditedText();
                        // Unity 2021.3 and 2022.3 need a window to repaint a focused text field.
                        GUIUtility.keyboardControl = 0;
                        EditorGUIUtility.editingTextField = false;
                    }
                }

                try
                {
                    Vector2 position = new(x, row.center.y);
                    Drain(TestIMGUIExecutor.RunMouseDrag(ReadOnPress, position, position));
                }
                finally
                {
                    GUIUtility.hotControl = 0;
                    GUIUtility.keyboardControl = 0;
                    EditorGUIUtility.editingTextField = false;
                }

                if (text != null && !string.Equals(text, previous, StringComparison.Ordinal))
                {
                    texts.Add(text);
                }

                previous = text;
            }

            return texts;
        }

        // Drags across the last row until a label reacts, so the test does not repeat Unity's layout.
        private bool DragComponentLabels(bool wideMode, Func<bool> hasChanged)
        {
            Action draw = () => DrawParameters(wideMode);
            Rect row = FindLastRow(draw);

            float y = row.yMax - EditorGUIUtility.singleLineHeight * 0.5f;
            for (float x = row.x + 2f; x < row.xMax && !hasChanged(); x += 4f)
            {
                try
                {
                    Vector2 start = new(x, y);
                    Vector2 end = new(x + 40f, y);
                    Drain(TestIMGUIExecutor.RunMouseDrag(draw, start, end, dragEvents: 2));
                }
                finally
                {
                    GUIUtility.hotControl = 0;
                    GUIUtility.keyboardControl = 0;
                    EditorGUIUtility.editingTextField = false;
                }
            }

            return hasChanged();
        }

        private void DrawPassively(bool incoming)
        {
            int passes = 0;
            IEnumerator pump = TestIMGUIExecutor.Run(() =>
            {
                bool previousMixedValue = EditorGUI.showMixedValue;
                int previousIndent = EditorGUI.indentLevel;
                float previousLabelWidth = EditorGUIUtility.labelWidth;
                bool changed;
                bool outgoing;
                try
                {
                    EditorGUI.showMixedValue = incoming;
                    changed = WButtonParameterDrawer.DrawParameters(_selection);
                    outgoing = EditorGUI.showMixedValue;
                }
                finally
                {
                    EditorGUI.showMixedValue = previousMixedValue;
                }

                Assert.That(changed, Is.False);
                Assert.That(outgoing, Is.EqualTo(incoming));
                Assert.That(EditorGUI.indentLevel, Is.EqualTo(previousIndent));
                Assert.That(EditorGUIUtility.labelWidth, Is.EqualTo(previousLabelWidth));
                ++passes;
            });
            Drain(pump);

            Assert.That(passes, Is.Positive);
        }
    }
#endif
}
