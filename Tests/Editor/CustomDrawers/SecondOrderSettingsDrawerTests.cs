// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.CustomDrawers
{
#if UNITY_EDITOR
    using System.Collections;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.CustomDrawers.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class SecondOrderSettingsDrawerTests : CommonTestBase
    {
        private static readonly GUIContent Label = new("Spring");

        private static void Draw(
            SecondOrderSettingsDrawer drawer,
            SerializedProperty property,
            float width = 380f,
            int indent = 0
        )
        {
            property.isExpanded = true;
            float height = drawer.GetPropertyHeight(property, Label);
            Rect position = new(8f, 6f, width, height);
            const float incomingWidth = 113f;
            Color incomingColor = Color.magenta;
            Vector3 offset = new(7f, 13f, 0f);
            Matrix4x4 incomingMatrix = Matrix4x4.Translate(offset);
            bool repainted = false;
            IEnumerator rendering = TestIMGUIExecutor.Run(() =>
            {
                int previousIndent = EditorGUI.indentLevel;
                bool previousMixed = EditorGUI.showMixedValue;
                float previousWidth = EditorGUIUtility.labelWidth;
                Color previousColor = Handles.color;
                Matrix4x4 previousMatrix = Handles.matrix;
                try
                {
                    EditorGUI.indentLevel = indent;
                    EditorGUI.showMixedValue = true;
                    EditorGUIUtility.labelWidth = incomingWidth;
                    Handles.color = incomingColor;
                    Handles.matrix = incomingMatrix;
                    drawer.OnGUI(position, property, Label);
                    repainted = repainted || Event.current.type == EventType.Repaint;
                    Assert.AreEqual(indent, EditorGUI.indentLevel);
                    Assert.IsTrue(EditorGUI.showMixedValue);
                    Assert.AreEqual(incomingWidth, EditorGUIUtility.labelWidth);
                    Assert.AreEqual(incomingColor, Handles.color);
                    Assert.AreEqual(incomingMatrix, Handles.matrix);
                }
                finally
                {
                    EditorGUI.indentLevel = previousIndent;
                    EditorGUI.showMixedValue = previousMixed;
                    EditorGUIUtility.labelWidth = previousWidth;
                    Handles.color = previousColor;
                    Handles.matrix = previousMatrix;
                }
            });
            Assert.IsFalse(rendering.MoveNext());
            Assert.IsTrue(repainted);
        }

        private static void DrawAlternative(
            SecondOrderSettingsDrawer drawer,
            SerializedObject selection,
            int index
        )
        {
            using SerializedProperty items = selection.FindProperty(
                nameof(SecondOrderSettingsHost.alternatives)
            );
            using SerializedProperty item = items.GetArrayElementAtIndex(index);
            Draw(drawer, item);
        }

        private static (float, float, float) Values(SecondOrderSettings settings)
        {
            return (settings.Frequency, settings.Damping, settings.Response);
        }

        private static void AssertHost(SecondOrderSettingsHost host, (float, float, float) expected)
        {
            Assert.AreEqual((3f, 1f, 0f), Values(host.tuning));
            Assert.AreEqual(2, host.alternatives.Length);
            Assert.AreEqual((1f, 1f, 0f), Values(host.alternatives[0]));
            Assert.AreEqual(expected, Values(host.alternatives[1]));
        }

        private static void CheckManagedReference(
            SecondOrderSettingsDrawer drawer,
            SecondOrderSettingsHost host
        )
        {
            host.optional = new SecondOrderSettings(3f, 0.3f, -5f);
            using SerializedObject serialized = new(host);
            using (
                SerializedProperty assigned = serialized.FindProperty(
                    nameof(SecondOrderSettingsHost.optional)
                )
            )
            {
                Assert.AreEqual(SerializedPropertyType.ManagedReference, assigned.propertyType);
                Draw(drawer, assigned);
                Assert.Less(drawer.Preview.Minimum, 0f);
                Assert.IsFalse(serialized.hasModifiedProperties);
            }

            host.optional = null;
            serialized.Update();
            using SerializedProperty missing = serialized.FindProperty(
                nameof(SecondOrderSettingsHost.optional)
            );
            Assert.AreEqual(SerializedPropertyType.ManagedReference, missing.propertyType);
            Assert.AreEqual(string.Empty, missing.managedReferenceFullTypename);
            Draw(drawer, missing);
            Assert.IsTrue(drawer.Preview == null);
            float line = EditorGUIUtility.singleLineHeight;
            Assert.AreEqual(line, drawer.GetPropertyHeight(missing, Label));
            Rect row = new(8f, 6f, 380f, line);
            IEnumerator rendering = TestIMGUIExecutor.Run(() =>
            {
                Assert.AreEqual(line, EditorGUI.GetPropertyHeight(missing, Label, true));
                EditorGUI.PropertyField(row, missing, Label, true);
            });
            Assert.IsFalse(rendering.MoveNext());
            Assert.IsFalse(serialized.ApplyModifiedProperties());
            Assert.IsTrue(host.optional == null);
        }

        [Test]
        public void UnityUsesTheDrawerAndOnlyAnExpandedFieldHasAPreview()
        {
            SecondOrderSettingsHost host = CreateScriptableObject<SecondOrderSettingsHost>();
            using SerializedObject serialized = new(host);
            using SerializedProperty property = serialized.FindProperty(
                nameof(SecondOrderSettingsHost.tuning)
            );
            SecondOrderSettingsDrawer drawer = new();
            float line = EditorGUIUtility.singleLineHeight;
            IEnumerator rendering = TestIMGUIExecutor.Run(() =>
            {
                property.isExpanded = false;
                Assert.AreEqual(line, EditorGUI.GetPropertyHeight(property, Label, true));
                Rect row = new(8f, 6f, 380f, line);
                drawer.OnGUI(row, property, Label);
                Assert.IsTrue(drawer.Preview == null);

                property.isExpanded = true;
                float height = EditorGUI.GetPropertyHeight(property, Label, true);
                Assert.AreEqual(drawer.GetPropertyHeight(property, Label), height);
                Assert.Greater(height, 4f * (line + EditorGUIUtility.standardVerticalSpacing));
                row.height = height;
                EditorGUI.PropertyField(row, property, Label, true);
            });
            Assert.IsFalse(rendering.MoveNext());
            Assert.IsFalse(serialized.ApplyModifiedProperties());
        }

        [TestCase(380f, 0, TestName = "Inspector.Normal")]
        [TestCase(64f, 3, TestName = "Inspector.NarrowIndented")]
        public void RenderingUsesRuntimeLimitsWithoutChangingSerializedFields(
            float width,
            int indent
        )
        {
            SecondOrderSettingsHost host = CreateScriptableObject<SecondOrderSettingsHost>();
            host.tuning = new SecondOrderSettings(float.NaN, float.PositiveInfinity, -25f);
            using SerializedObject serialized = new(host);
            using SerializedProperty property = serialized.FindProperty(
                nameof(SecondOrderSettingsHost.tuning)
            );
            SecondOrderSettingsDrawer drawer = new();
            Draw(drawer, property, width, indent);
            SecondOrderStepPreview preview = drawer.Preview;
            Assert.IsTrue(preview != null);
            Assert.IsTrue(preview.Limited);
            Assert.AreEqual("100 s", preview.DurationLabel.text);
            Assert.Less(preview.Minimum, 0f);
            Draw(drawer, property, width, indent);
            Assert.AreSame(preview, drawer.Preview);
            Assert.IsFalse(serialized.ApplyModifiedProperties());
            using SerializedProperty frequency = property.FindPropertyRelative(
                SecondOrderSettings.FrequencyFieldName
            );
            using SerializedProperty damping = property.FindPropertyRelative(
                SecondOrderSettings.DampingFieldName
            );
            using SerializedProperty response = property.FindPropertyRelative(
                SecondOrderSettings.ResponseFieldName
            );
            Assert.IsTrue(float.IsNaN(frequency.floatValue));
            Assert.AreEqual(float.PositiveInfinity, damping.floatValue);
            Assert.AreEqual(-25f, response.floatValue);
        }

        [Test]
        public void PendingEditsChangeOnlyTheirOwnPreviewBeforeApply()
        {
            SecondOrderSettingsHost host = CreateScriptableObject<SecondOrderSettingsHost>();
            using SerializedObject serialized = new(host);
            using SerializedProperty property = serialized.FindProperty(
                nameof(SecondOrderSettingsHost.tuning)
            );
            using SerializedProperty frequency = property.FindPropertyRelative(
                SecondOrderSettings.FrequencyFieldName
            );
            using SerializedProperty items = serialized.FindProperty(
                nameof(SecondOrderSettingsHost.alternatives)
            );
            using SerializedProperty nested = items.GetArrayElementAtIndex(1);
            using SerializedProperty response = nested.FindPropertyRelative(
                SecondOrderSettings.ResponseFieldName
            );
            SecondOrderSettingsDrawer drawer = new();
            Draw(drawer, property);
            Assert.AreEqual("1 s", drawer.Preview.DurationLabel.text);
            frequency.floatValue = 20f;
            response.floatValue = -5f;
            Draw(drawer, nested);
            Assert.Less(drawer.Preview.Minimum, 0f);
            Draw(drawer, property);
            Assert.AreEqual("100 ms", drawer.Preview.DurationLabel.text);
            Assert.AreEqual(0f, drawer.Preview.Minimum);
            Assert.IsTrue(serialized.hasModifiedProperties);
            Assert.AreEqual(20f, frequency.floatValue);
            Assert.AreEqual(-5f, response.floatValue);
            Assert.AreEqual(3f, host.tuning.Frequency);
            Assert.AreEqual(0.5f, host.alternatives[1].Response);
        }

        [TestCase(
            SecondOrderSettings.FrequencyFieldName,
            8f,
            4f,
            0.3f,
            0.5f,
            TestName = "Mixed.Frequency"
        )]
        [TestCase(
            SecondOrderSettings.DampingFieldName,
            2f,
            3f,
            4f,
            0.5f,
            TestName = "Mixed.Damping"
        )]
        [TestCase(
            SecondOrderSettings.ResponseFieldName,
            -5f,
            3f,
            0.3f,
            4f,
            TestName = "Mixed.Response"
        )]
        public void MixedNestedValuesHideTheCurveUntilAnEditAndFollowUndoRedo(
            string field,
            float differentValue,
            float expectedFrequency,
            float expectedDamping,
            float expectedResponse
        )
        {
            SecondOrderSettingsHost first = CreateScriptableObject<SecondOrderSettingsHost>();
            SecondOrderSettingsHost second = CreateScriptableObject<SecondOrderSettingsHost>();
            using (SerializedObject other = new(second))
            {
                using SerializedProperty items = other.FindProperty(
                    nameof(SecondOrderSettingsHost.alternatives)
                );
                using SerializedProperty item = items.GetArrayElementAtIndex(1);
                using SerializedProperty value = item.FindPropertyRelative(field);
                value.floatValue = differentValue;
                Assert.IsTrue(other.ApplyModifiedPropertiesWithoutUndo());
            }

            (float, float, float) firstOriginal = Values(first.alternatives[1]);
            (float, float, float) secondOriginal = Values(second.alternatives[1]);
            (float, float, float) edited = (expectedFrequency, expectedDamping, expectedResponse);
            Assert.AreNotEqual(firstOriginal, secondOriginal);
            using SerializedObject selection = new(new Object[] { first, second });
            SecondOrderSettingsDrawer drawer = new();
            DrawAlternative(drawer, selection, 0);
            SecondOrderStepPreview preview = drawer.Preview;
            Assert.IsTrue(preview != null);
            DrawAlternative(drawer, selection, 1);
            Assert.IsTrue(drawer.Preview == null);
            DrawAlternative(drawer, selection, 0);
            Assert.AreSame(preview, drawer.Preview);
            Assert.IsFalse(selection.ApplyModifiedProperties());

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                using (
                    SerializedProperty items = selection.FindProperty(
                        nameof(SecondOrderSettingsHost.alternatives)
                    )
                )
                using (SerializedProperty item = items.GetArrayElementAtIndex(1))
                using (SerializedProperty value = item.FindPropertyRelative(field))
                {
                    Assert.IsTrue(value.hasMultipleDifferentValues);
                    value.floatValue = 4f;
                    Assert.IsTrue(selection.ApplyModifiedProperties());
                }
                selection.Update();
                DrawAlternative(drawer, selection, 1);
                Assert.AreSame(preview, drawer.Preview);
                AssertHost(first, edited);
                AssertHost(second, edited);
                Undo.PerformUndo();
                selection.Update();
                DrawAlternative(drawer, selection, 1);
                Assert.IsTrue(drawer.Preview == null);
                AssertHost(first, firstOriginal);
                AssertHost(second, secondOriginal);
                Undo.PerformRedo();
                selection.Update();
                DrawAlternative(drawer, selection, 1);
                Assert.AreSame(preview, drawer.Preview);
                AssertHost(first, edited);
                AssertHost(second, edited);
            }
            finally
            {
                Undo.RevertAllDownToGroup(group);
            }
        }

        [Test]
        public void MissingDisposedAndUnrelatedPropertiesAreIgnored()
        {
            SecondOrderSettingsDrawer drawer = new();
            Rect position = new(0f, 0f, 300f, 180f);
            float line = EditorGUIUtility.singleLineHeight;
            Assert.AreEqual(line, drawer.GetPropertyHeight(null, Label));
            drawer.OnGUI(position, null, Label);

            SecondOrderSettingsHost host = CreateScriptableObject<SecondOrderSettingsHost>();
            CheckManagedReference(drawer, host);
            using SerializedObject serialized = new(host);
            using SerializedProperty property = serialized.FindProperty(
                nameof(SecondOrderSettingsHost.tuning)
            );
            using SerializedProperty frequency = property.FindPropertyRelative(
                SecondOrderSettings.FrequencyFieldName
            );
            drawer.OnGUI(position, frequency, Label);
            property.isExpanded = true;
            serialized.Dispose();
            Assert.AreEqual(line, drawer.GetPropertyHeight(property, Label));
            drawer.OnGUI(position, property, Label);
            Assert.IsTrue(drawer.Preview == null);
        }
    }
#endif
}
