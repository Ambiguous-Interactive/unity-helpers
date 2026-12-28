// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.CustomDrawers
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Linq;
    using NUnit.Framework;
    using NUnit.Framework.Constraints;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers;
    using WallstopStudios.UnityHelpers.Editor.CustomEditors;
    using WallstopStudios.UnityHelpers.Editor.Settings;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.CustomDrawers.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class DrawerGuiStateRestorationTests : CommonTestBase
    {
        private static readonly Rect Position = new(0f, 0f, 240f, 20f);
        private static readonly GUIContent Label = new("Selection");

        private static void DrawAndCheckMixedValue(
            PropertyDrawer drawer,
            SerializedProperty property,
            bool incoming,
            Func<IResolveConstraint> createOutcome = null
        )
        {
            int draws = 0;
            Drain(
                TestIMGUIExecutor.Run(() =>
                {
                    bool previous = EditorGUI.showMixedValue;
                    EditorGUI.showMixedValue = incoming;
                    try
                    {
                        // NUnit consumes a constraint expression, so every pass needs a new one.
                        Assert.That(
                            () => drawer.OnGUI(Position, property, Label),
                            createOutcome?.Invoke() ?? Throws.Nothing
                        );
                        Assert.That(EditorGUI.showMixedValue, Is.EqualTo(incoming));
                        ++draws;
                    }
                    finally
                    {
                        EditorGUI.showMixedValue = previous;
                    }
                })
            );
            Assert.That(draws, Is.GreaterThan(1), "Both Layout and Repaint must draw.");
        }

        private static void Drain(IEnumerator run)
        {
            while (run.MoveNext()) { }
        }

        private static int OptionCount(bool popup)
        {
            return popup ? UnityHelpersSettings.GetStringInListPageLimit() + 1 : 2;
        }

        [Test]
        public void IntDropDownKeepsIncomingMixedValue([Values] bool popup, [Values] bool incoming)
        {
            MultiObjectIntDropDownTarget target =
                CreateScriptableObject<MultiObjectIntDropDownTarget>();
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MultiObjectIntDropDownTarget.selection)
            );
            IntDropDownDrawer drawer = new();
            PropertyDrawerTestHelper.AssignAttribute(
                drawer,
                new IntDropDownAttribute(Enumerable.Range(0, OptionCount(popup)).ToArray())
            );

            DrawAndCheckMixedValue(drawer, property, incoming);
        }

        [Test]
        public void StringInListKeepsIncomingMixedValue([Values] bool popup, [Values] bool incoming)
        {
            StringInListStringOptionsAsset target =
                CreateScriptableObject<StringInListStringOptionsAsset>();
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(StringInListStringOptionsAsset.state)
            );
            StringInListDrawer drawer = new();
            PropertyDrawerTestHelper.AssignAttribute(
                drawer,
                new StringInListAttribute(
                    Enumerable
                        .Range(0, OptionCount(popup))
                        .Select(index => $"Option {index}")
                        .ToArray()
                )
            );

            DrawAndCheckMixedValue(drawer, property, incoming);
        }

        [Test]
        public void ValueDropDownKeepsIncomingMixedValue(
            [Values] bool popup,
            [Values] bool incoming
        )
        {
            MultiObjectIntDropDownTarget target =
                CreateScriptableObject<MultiObjectIntDropDownTarget>();
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MultiObjectIntDropDownTarget.selection)
            );
            WValueDropDownDrawer drawer = new();
            PropertyDrawerTestHelper.AssignAttribute(
                drawer,
                new WValueDropDownAttribute(Enumerable.Range(0, OptionCount(popup)).ToArray())
            );

            DrawAndCheckMixedValue(drawer, property, incoming);
        }

        [Test]
        public void ValueDropDownKeepsIncomingMixedValueWhenAnOptionThrows(
            [Values] bool popup,
            [Values] bool incoming
        )
        {
            MultiObjectTexturePlatformOverrideTarget target =
                CreateScriptableObject<MultiObjectTexturePlatformOverrideTarget>();
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MultiObjectTexturePlatformOverrideTarget.entry)
            );
            object option = new ThrowingOption();
            WValueDropDownDrawer drawer = new();
            PropertyDrawerTestHelper.AssignAttribute(
                drawer,
                new WValueDropDownAttribute(
                    typeof(object),
                    Enumerable.Repeat(option, OptionCount(popup)).ToArray()
                )
            );

            DrawAndCheckMixedValue(
                drawer,
                property,
                incoming,
                Throws.TypeOf<ThrowingOptionException>
            );
        }

        [Test]
        public void TexturePlatformEntryKeepsIncomingMixedValue([Values] bool incoming)
        {
            MultiObjectTexturePlatformOverrideTarget target =
                CreateScriptableObject<MultiObjectTexturePlatformOverrideTarget>();
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MultiObjectTexturePlatformOverrideTarget.entry)
            );

            DrawAndCheckMixedValue(new TexturePlatformOverrideEntryDrawer(), property, incoming);
        }

        [Test]
        public void TexturePlatformEntryKeepsIncomingMixedValueWhenFieldsAreMissing(
            [Values] bool incoming
        )
        {
            MultiObjectIntDropDownTarget target =
                CreateScriptableObject<MultiObjectIntDropDownTarget>();
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = serializedObject.FindProperty(
                nameof(MultiObjectIntDropDownTarget.selection)
            );

            DrawAndCheckMixedValue(
                new TexturePlatformOverrideEntryDrawer(),
                property,
                incoming,
                Throws.TypeOf<NullReferenceException>
            );
        }

        [Test]
        public void ReadOnlyKeepsIncomingEnabledState(
            [Values] bool interrupted,
            [Values] bool incoming
        )
        {
            MultiObjectIntDropDownTarget target =
                CreateScriptableObject<MultiObjectIntDropDownTarget>();
            using SerializedObject serializedObject = new(target);
            SerializedProperty property = interrupted
                ? null
                : serializedObject.FindProperty(nameof(MultiObjectIntDropDownTarget.selection));
            WReadOnlyPropertyDrawer drawer = new();
            int draws = 0;

            Drain(
                TestIMGUIExecutor.Run(() =>
                {
                    bool previous = GUI.enabled;
                    GUI.enabled = incoming;
                    try
                    {
                        // Unity refuses to draw a null property, which stands in for a failing nested drawer.
                        Assert.That(
                            () => drawer.OnGUI(Position, property, Label),
                            interrupted ? Throws.Exception : Throws.Nothing
                        );
                        Assert.That(GUI.enabled, Is.EqualTo(incoming));
                        ++draws;
                    }
                    finally
                    {
                        GUI.enabled = previous;
                    }
                })
            );

            Assert.That(draws, Is.GreaterThan(1), "Both Layout and Repaint must draw.");
        }

        private sealed class ThrowingOptionException : Exception { }

        private sealed class ThrowingOption : IUnderlyingValueProvider
        {
            public bool TryGetUnderlyingValue(out object value)
            {
                throw new ThrowingOptionException();
            }
        }
    }
#endif
}
