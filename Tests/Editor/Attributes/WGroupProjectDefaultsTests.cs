// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Attributes
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Editor.Utils.WGroup;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;
    using Configuration = WallstopStudios.UnityHelpers.Editor.Settings.UnityHelpersSettings.WGroupAutoIncludeConfiguration;
    using Mode = WallstopStudios.UnityHelpers.Editor.Settings.UnityHelpersSettings.WGroupAutoIncludeMode;

    /// <summary>Checks how open Inspectors respond to changed project defaults.</summary>
    [TestFixture]
    public sealed class WGroupProjectDefaultsTests : SynchronousEditorTestBase
    {
        private const int FieldCount = 3;

        private static WGroupLayout CheckFirstRepaint(
            SerializedObject selection,
            Dictionary<int, bool> choices,
            Configuration configuration,
            bool startCollapsed,
            int expectedMembers,
            bool expanded
        )
        {
            Type type = selection.targetObject.GetType();
            WGroupLayout layout = WGroupLayoutBuilder.GetOrCreateLayout(
                type,
                null,
                configuration,
                startCollapsed
            );
            Assert.That(layout.Groups.Count, Is.EqualTo(1));
            WGroupDefinition group = layout.Groups[0];
            Assert.That(group.PropertyPaths.Count, Is.EqualTo(expectedMembers));
            Assert.That(group.StartCollapsed, Is.EqualTo(startCollapsed));
            int ungrouped = FieldCount - expectedMembers;
            Assert.That(layout.Operations.Count, Is.EqualTo(1 + ungrouped));

            bool repainted = false;
            List<string> drawn = new();
            bool Capture(SerializedObject owner, SerializedProperty property)
            {
                if (!repainted && Event.current.type == EventType.Repaint)
                {
                    Assert.That(owner, Is.SameAs(selection));
                    drawn.Add(property.propertyPath);
                }
                return true;
            }

            IEnumerator rendering = TestIMGUIExecutor.Run(() =>
            {
                WGroupGUI.DrawGroup(group, selection, choices, Capture);
                repainted = repainted || Event.current.type == EventType.Repaint;
            });
            Assert.That(rendering.MoveNext(), Is.False);
            Assert.That(repainted, Is.True);
            if (expanded)
            {
                Assert.That(drawn, Is.EqualTo(group.PropertyPaths));
            }
            else
            {
                Assert.That(drawn, Is.Empty);
            }
            Assert.That(selection.hasModifiedProperties, Is.False);
            return layout;
        }

        /// <summary>Clears cached layouts after each test.</summary>
        [TearDown]
        public void ClearLayouts()
        {
            WGroupLayoutBuilder.ClearCache();
        }

        /// <summary>Checks the first repaint for existing, new and combined selections.</summary>
        [Test]
        public void FirstRepaintUsesNewDefaultsForExistingNewAndMultipleTargets()
        {
            CollapsibleDefaultAsset first = CreateScriptableObject<CollapsibleDefaultAsset>();
            using SerializedObject existing = new(first);
            Dictionary<int, bool> choices = new();

            void Check(Mode mode, int count, bool collapsed, int expectedMembers)
            {
                Configuration configuration = new(mode, count);
                WGroupLayout Draw(SerializedObject selection)
                {
                    return CheckFirstRepaint(
                        selection,
                        choices,
                        configuration,
                        collapsed,
                        expectedMembers,
                        !collapsed
                    );
                }

                WGroupLayout layout = Draw(existing);
                CollapsibleDefaultAsset second = CreateScriptableObject<CollapsibleDefaultAsset>();
                using SerializedObject fresh = new(second);
                UnityEngine.Object[] targets = { second, first };
                using SerializedObject multiple = new(targets);
                Assert.That(Draw(fresh), Is.SameAs(layout));
                Assert.That(Draw(multiple), Is.SameAs(layout));
                Assert.That(choices, Is.Empty);
            }

            Check(Mode.Infinite, 1, false, FieldCount);
            Check(Mode.None, 1, false, 1);
            Check(Mode.None, 1, true, 1);
            Check(Mode.Finite, 1, true, 2);
            Check(Mode.Finite, 1, false, 2);
            Check(Mode.Finite, 2, false, FieldCount);
            Check(Mode.Finite, 0, false, 1);
            Check(Mode.Infinite, 1, false, FieldCount);
        }

        /// <summary>Checks that changing a default preserves saved choices for each target.</summary>
        [Test]
        public void DefaultChangesKeepSavedFoldoutsLocalToTheChosenTarget()
        {
            Configuration configuration = new(Mode.Infinite, 1);
            foreach (bool saved in new[] { false, true })
            {
                CollapsibleDefaultAsset first = CreateScriptableObject<CollapsibleDefaultAsset>();
                CollapsibleDefaultAsset second = CreateScriptableObject<CollapsibleDefaultAsset>();
                using SerializedObject chosen = new(first);
                using SerializedObject untouched = new(second);
                Dictionary<int, bool> choices = new();

                WGroupLayout Draw(SerializedObject selection, bool defaultOpen, bool expectedOpen)
                {
                    return CheckFirstRepaint(
                        selection,
                        choices,
                        configuration,
                        !defaultOpen,
                        FieldCount,
                        expectedOpen
                    );
                }

                WGroupLayout layout = Draw(chosen, !saved, !saved);
                long targetId = first.GetUnityObjectId();
                int key = WGroupAnimationState.ComputeKey(layout.Groups[0], targetId);
                choices[key] = saved;
                try
                {
                    Draw(chosen, saved, saved);
                    Draw(chosen, !saved, saved);
                    Draw(untouched, !saved, !saved);
                    Assert.That(choices.Count, Is.EqualTo(1));
                    Assert.That(choices.ValueFor(key), Is.EqualTo(saved));
                }
                finally
                {
                    WGroupAnimationState.RemoveAnimation(key, choices);
                }
            }
        }

        /// <summary>Checks that two Inspectors can animate the same group independently.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void OppositeFoldoutSelectionsStayLocalToEachInspector(bool firstOpen)
        {
            CollapsibleDefaultAsset target = CreateScriptableObject<CollapsibleDefaultAsset>();
            using SerializedObject selection = new(target);
            Configuration configuration = new(Mode.Infinite, 1);
            WGroupLayout layout = WGroupLayoutBuilder.GetOrCreateLayout(
                typeof(CollapsibleDefaultAsset),
                null,
                configuration,
                false
            );
            long targetId = target.GetUnityObjectId();
            int key = WGroupAnimationState.ComputeKey(layout.Groups[0], targetId);
            Dictionary<int, bool> first = new() { { key, firstOpen } };
            Dictionary<int, bool> second = new() { { key, !firstOpen } };

            void Draw(Dictionary<int, bool> choices, bool expectedOpen)
            {
                CheckFirstRepaint(
                    selection,
                    choices,
                    configuration,
                    false,
                    FieldCount,
                    expectedOpen
                );
                Assert.That(choices.ValueFor(key), Is.EqualTo(expectedOpen));
            }

            try
            {
                Draw(first, firstOpen);
                Draw(second, !firstOpen);
                Draw(first, firstOpen);
            }
            finally
            {
                WGroupAnimationState.RemoveAnimation(key, first);
                WGroupAnimationState.RemoveAnimation(key, second);
            }
        }

        /// <summary>Checks when a layout can be reused and which explicit choices take precedence.</summary>
        [Test]
        public void EffectiveDefaultsControlCacheReuseAndLeaveOverridesIntact()
        {
            Configuration infinite = new(Mode.Infinite, 1);
            Configuration ignoredCount = new(Mode.Infinite, 2);
            Configuration none = new(Mode.None, 0);

            WGroupLayout Check(Configuration configuration, bool startCollapsed, int expected)
            {
                WGroupLayout Layout(Type type)
                {
                    return WGroupLayoutBuilder.GetOrCreateLayout(
                        type,
                        null,
                        configuration,
                        startCollapsed
                    );
                }

                WGroupLayout current = Layout(typeof(FiniteGroupAsset));
                Assert.That(current.Groups[0].PropertyPaths.Count, Is.EqualTo(expected));
                WGroupLayout forcedClosed = Layout(typeof(CollapsibleAsset));
                Assert.That(forcedClosed.Groups[0].StartCollapsed, Is.True);
                Assert.That(forcedClosed.Groups[0].PropertyPaths.Count, Is.EqualTo(2));
                WGroupLayout forcedOpen = Layout(typeof(CollapsibleExplicitExpandedAsset));
                Assert.That(forcedOpen.Groups[0].StartCollapsed, Is.False);
                return current;
            }

            WGroupLayout original = Check(infinite, false, 4);
            Assert.That(Check(ignoredCount, false, 4), Is.SameAs(original));
            Check(none, false, 1);
            Check(infinite, true, 4);
        }
    }
#endif
}
