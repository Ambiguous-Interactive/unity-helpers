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
    using WallstopStudios.UnityHelpers.Editor.Settings;
    using WallstopStudios.UnityHelpers.Editor.Utils.WButton;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class WButtonLatestResultsTests : CommonTestBase
    {
        // The offscreen panel is 400 wide, and the button sits at its right edge.
        private const float ClearHistoryX = 350f;

        private readonly List<WButtonMethodState> _states = new();
        private Editor _editor;

        private static void Drain(IEnumerator pump)
        {
            while (pump.MoveNext()) { }
        }

        [Test]
        public void ErrorsComeFirstAndEachObjectAppearsOnce()
        {
            Select(5);
            Add(0, WButtonResultKind.Success);
            Add(2, WButtonResultKind.Success);
            Add(2, WButtonResultKind.Error);
            Add(3, WButtonResultKind.Error);
            Add(3, WButtonResultKind.Cancelled);
            Add(4, WButtonResultKind.Error);
            List<int> order = new();

            int errors = WButtonGUI.OrderLatestResults(_states.ToArray(), order);

            Assert.That(errors, Is.EqualTo(2));
            Assert.That(order, Is.EqualTo(new[] { 2, 4, 0, 3 }));
        }

        [TestCase(1, 0, "1 more")]
        [TestCase(12, 3, "12 more, 3 with errors")]
        public void HiddenResultsAreCounted(int hidden, int errors, string expected)
        {
            Assert.That(WButtonGUI.GetHiddenResultsLabel(hidden, errors), Is.EqualTo(expected));
        }

        [Test]
        public void EachObjectAddsARowUpToTheLimit([Values] bool reversed)
        {
            Select(WButtonGUI.MaxLatestResults + 3);
            float height = MeasureHeight();
            int count = _states.Count;
            for (int added = 0; added < count; ++added)
            {
                Add(reversed ? count - 1 - added : added, WButtonResultKind.Success);
                float grown = MeasureHeight();

                // One more row counts the hidden results.
                if (added <= WButtonGUI.MaxLatestResults)
                {
                    Assert.That(grown, Is.GreaterThan(height), $"Result {added + 1}");
                }
                else
                {
                    Assert.That(grown, Is.EqualTo(height), $"Result {added + 1}");
                }

                height = grown;
            }
        }

        [Test]
        public void AnErrorShowsTheTypeOfItsException()
        {
            Select(2);
            Add(0, WButtonResultKind.Error);
            float withoutException = MeasureHeight();

            Add(0, WButtonResultKind.Error, new InvalidOperationException());

            Assert.That(MeasureHeight(), Is.GreaterThan(withoutException));
        }

        [Test]
        public void ClearingTheHistoryClearsEverySelectedObject()
        {
            Select(2);
            Add(0, WButtonResultKind.Success);
            Add(1, WButtonResultKind.Error);
            float height = MeasureHeight();

            for (float y = 4f; y < height && _states.Any(state => state.HasHistory); y += 4f)
            {
                try
                {
                    Vector2 position = new(ClearHistoryX, y);
                    Drain(TestIMGUIExecutor.RunMouseDrag(Draw, position, position));
                }
                finally
                {
                    GUIUtility.hotControl = 0;
                }
            }

            Assert.That(_states.Select(state => state.HasHistory), Is.All.False);
        }

        private void Select(int count)
        {
            WButtonSingleButtonTarget[] targets = new WButtonSingleButtonTarget[count];
            _states.Clear();
            WButtonMethodMetadata metadata = WButtonMetadataCache
                .GetMetadata(typeof(WButtonSingleButtonTarget))
                .Single();
            for (int index = 0; index < count; ++index)
            {
                targets[index] = CreateScriptableObject<WButtonSingleButtonTarget>();
                _states.Add(
                    WButtonStateRepository
                        .GetOrCreate(targets[index])
                        .GetOrCreateMethodState(metadata)
                );
            }

            _editor = Track(Editor.CreateEditor(targets.ToArray<UnityEngine.Object>()));
        }

        private void Add(int index, WButtonResultKind kind, Exception exception = null)
        {
            _states[index]
                .AddResult(
                    new WButtonResultEntry(
                        kind,
                        DateTime.UtcNow,
                        null,
                        nameof(kind),
                        null,
                        exception
                    ),
                    historyCapacity: 5
                );
        }

        private void Draw()
        {
            GUILayout.BeginVertical();
            WButtonGUI.DrawButtons(
                _editor,
                WButtonPlacement.Top,
                new Dictionary<WButtonGroupKey, WButtonPaginationState>(),
                new Dictionary<WButtonGroupKey, bool>(),
                UnityHelpersSettings.WButtonFoldoutBehavior.AlwaysOpen,
                triggeredContexts: null,
                globalPlacementIsTop: true
            );
            GUILayout.EndVertical();
        }

        private float MeasureHeight()
        {
            float height = 0f;
            Drain(
                TestIMGUIExecutor.Run(() =>
                {
                    Draw();
                    if (Event.current.type == EventType.Repaint)
                    {
                        height = GUILayoutUtility.GetLastRect().height;
                    }
                })
            );
            return height;
        }
    }
#endif
}
