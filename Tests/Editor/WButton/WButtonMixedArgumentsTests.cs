// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_EDITOR
namespace WallstopStudios.UnityHelpers.Tests.WButton
{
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
    public sealed class WButtonMixedArgumentsTests : CommonTestBase
    {
        private const string FirstDraft = "[1]";
        private const string SecondDraft = "[2]";
        private const string PastedText = "7";

        private WButtonMixedArgumentsTarget _firstTarget;
        private WButtonMixedArgumentsTarget _secondTarget;
        private WButtonMethodMetadata _metadata;
        private WButtonMethodState _first;
        private WButtonMethodState _second;
        private WButtonMethodState[] _selection;

        private static void Drain(IEnumerator pump)
        {
            while (pump.MoveNext()) { }
        }

        private static void Run(Action draw)
        {
            Drain(TestIMGUIExecutor.Run(draw));
        }

        private static Vector2 FindField(Action draw, int rowsAboveLast = 0)
        {
            Vector2 position = Vector2.zero;
            Run(() =>
            {
                draw();
                if (Event.current.type != EventType.Repaint)
                {
                    return;
                }

                Rect last = GUILayoutUtility.GetLastRect();
                float rowPitch =
                    EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                position = new Vector2(
                    last.x + EditorGUIUtility.labelWidth + 8f,
                    last.center.y - rowPitch * rowsAboveLast
                );
            });
            return position;
        }

        private static void Click(Action draw, Vector2 position)
        {
            try
            {
                Drain(TestIMGUIExecutor.RunMouseDrag(draw, position, position));
            }
            finally
            {
                ReleaseInput();
            }
        }

        /*
            The offscreen panel has no focused window, so a text field ignores typed keys. It still
            accepts editor commands, so the drag and release of one gesture become select-all and paste.
        */
        private static void Paste(Action draw, Vector2 position, string text)
        {
            string previousClipboard = GUIUtility.systemCopyBuffer;
            int focusedControl = 0;
            try
            {
                GUIUtility.systemCopyBuffer = text;
                Drain(
                    TestIMGUIExecutor.RunMouseDrag(
                        () =>
                        {
                            Event current = Event.current;
                            EventType input = current.type;
                            if (input == EventType.MouseDrag || input == EventType.MouseUp)
                            {
                                current.type = EventType.ExecuteCommand;
                                current.commandName =
                                    input == EventType.MouseDrag ? "SelectAll" : "Paste";
                                GUIUtility.keyboardControl = focusedControl;
                            }

                            draw();
                            if (input == EventType.MouseDown)
                            {
                                focusedControl = GUIUtility.keyboardControl;
                            }

                            EditorGUIUtility.editingTextField = false;
                        },
                        position,
                        position
                    )
                );
            }
            finally
            {
                GUIUtility.systemCopyBuffer = previousClipboard;
                ReleaseInput();
            }

            Assert.That(focusedControl, Is.Not.Zero, "The press must focus a text field.");
        }

        private static void ReleaseInput()
        {
            GUIUtility.hotControl = 0;
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
        }

        [Test]
        public void DrawingKeepsEveryMixedArgument([Values] bool reversed, [Values] bool incoming)
        {
            string[] firstNames = { "a", "b" };
            string[] secondNames = { "c" };
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveMixed), reversed);
            Seed(_first, null, FirstDraft, firstNames);
            Seed(_second, 42, SecondDraft, secondNames);

            DrawPassively(incoming);
            DrawPassively(incoming);

            Assert.That(_first.Parameters[0].CurrentValue == null, Is.True);
            Assert.That(_second.Parameters[0].CurrentValue, Is.EqualTo(42));
            Assert.That(_first.Parameters[1].JsonFallback, Is.EqualTo(FirstDraft));
            Assert.That(_second.Parameters[1].JsonFallback, Is.EqualTo(SecondDraft));
            Assert.That(_first.Parameters[2].CurrentValue, Is.SameAs(firstNames));
            Assert.That(_second.Parameters[2].CurrentValue, Is.SameAs(secondNames));
            Invoke();
            AssertReceived(_firstTarget, null, 1, "a", "b");
            AssertReceived(_secondTarget, 42, 2, "c");
        }

        [Test]
        public void InspectorDrawKeepsEveryMixedArgument([Values] bool reversed)
        {
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveMixed), reversed);
            Seed(_first, null, FirstDraft, new[] { "a", "b" });
            Seed(_second, 42, SecondDraft, new[] { "c" });
            UnityEngine.Object[] targets = reversed
                ? new UnityEngine.Object[] { _secondTarget, _firstTarget }
                : new UnityEngine.Object[] { _firstTarget, _secondTarget };
            Editor editor = Track(Editor.CreateEditor(targets));
            Dictionary<WButtonGroupKey, WButtonPaginationState> paginationStates = new();
            Dictionary<WButtonGroupKey, bool> foldoutStates = new();
            bool drawn = false;

            Run(() =>
                drawn = WButtonGUI.DrawButtons(
                    editor,
                    WButtonPlacement.Top,
                    paginationStates,
                    foldoutStates,
                    UnityHelpersSettings.WButtonFoldoutBehavior.AlwaysOpen,
                    triggeredContexts: null,
                    globalPlacementIsTop: true
                )
            );

            Assert.That(drawn, Is.True);
            Invoke();
            AssertReceived(_firstTarget, null, 1, "a", "b");
            AssertReceived(_secondTarget, 42, 2, "c");
        }

        [TestCase(FirstDraft, SecondDraft, true, TestName = "Drafts.Different.AreMixed")]
        [TestCase(FirstDraft, FirstDraft, false, TestName = "Drafts.Same.AreNotMixed")]
        [TestCase(FirstDraft, null, true, TestName = "Drafts.MissingAndPresent.AreMixed")]
        [TestCase(null, "", false, TestName = "Drafts.MissingAndEmpty.AreNotMixed")]
        public void DraftsBehindNullValuesDecideTheMixedState(
            string first,
            string second,
            bool expected
        )
        {
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveDraft), reversed: false);
            _first.Parameters[0].JsonFallback = first;
            _second.Parameters[0].JsonFallback = second;

            Assert.That(WButtonParameterDrawer.IsMixedValue(_selection, 0), Is.EqualTo(expected));
            Array.Reverse(_selection);
            Assert.That(WButtonParameterDrawer.IsMixedValue(_selection, 0), Is.EqualTo(expected));
        }

        [Test]
        public void OnlyTheElementThatDiffersIsDrawnMixed([Values] bool reversed)
        {
            List<bool> differing = new();
            List<bool> shared = new();
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveObjects), reversed);
            ElementProbe same = new(() => Observe(shared));
            _first.Parameters[0].CurrentValue = new object[]
            {
                new ElementProbe(() => Observe(differing)),
                same,
            };
            _second.Parameters[0].CurrentValue = new object[]
            {
                new ElementProbe(() => Observe(differing)),
                same,
                "only here",
            };

            DrawPassively(incoming: false);

            Assert.That(differing, Is.Not.Empty.And.All.True);
            Assert.That(shared, Is.Not.Empty.And.All.False);

            static string Observe(List<bool> observed)
            {
                observed.Add(EditorGUI.showMixedValue);
                return nameof(ElementProbe);
            }
        }

        [Test]
        public void TogglingOneArgumentLeavesTheOthersAlone(
            [Values] bool reversed,
            [Values] bool incoming
        )
        {
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveFlags), reversed);
            _first.Parameters[0].CurrentValue = true;
            _second.Parameters[0].CurrentValue = false;
            _first.Parameters[1].CurrentValue = false;
            _second.Parameters[1].CurrentValue = false;
            Action draw = DrawWith(incoming);

            Click(draw, FindField(draw));

            Assert.That(_first.Parameters[0].CurrentValue, Is.EqualTo(true));
            Assert.That(_second.Parameters[0].CurrentValue, Is.EqualTo(false));
            Assert.That(_first.Parameters[1].CurrentValue, Is.EqualTo(true));
            Assert.That(_second.Parameters[1].CurrentValue, Is.EqualTo(true));
        }

        [Test]
        public void EnablingANullableSetsItsDefaultOnEveryTarget([Values] bool reversed)
        {
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveAmount), reversed);
            Action draw = DrawWith(incoming: false);

            Click(draw, FindField(draw));

            Assert.That(_first.Parameters[0].CurrentValue, Is.EqualTo(0));
            Assert.That(_second.Parameters[0].CurrentValue, Is.EqualTo(0));
        }

        [TestCase(5, 42, false, TestName = "ClearNullable.BothSet.ClearsBoth")]
        [TestCase(5, 42, true, TestName = "ClearNullable.BothSetReversed.ClearsBoth")]
        [TestCase(null, 42, false, TestName = "ClearNullable.FirstNull.ClearsBoth")]
        [TestCase(null, 42, true, TestName = "ClearNullable.LastNull.ClearsBoth")]
        public void ClearingANullableClearsEveryTarget(object first, object second, bool reversed)
        {
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveAmount), reversed);
            _first.Parameters[0].CurrentValue = first;
            _second.Parameters[0].CurrentValue = second;
            Action draw = DrawWith(incoming: false);

            Click(draw, FindField(draw, rowsAboveLast: 1));

            Assert.That(_first.Parameters[0].CurrentValue == null, Is.True);
            Assert.That(_second.Parameters[0].CurrentValue == null, Is.True);
        }

        [Test]
        public void PasteReachesAPlainTextField()
        {
            string text = "before";
            Action draw = () => text = EditorGUILayout.TextField("Plain", text);

            Paste(draw, FindField(draw), PastedText);

            Assert.That(text, Does.Contain(PastedText));
        }

        [Test]
        public void EditingADraftAppliesItToEveryTarget([Values] bool reversed)
        {
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveDraft), reversed);
            _first.Parameters[0].JsonFallback = FirstDraft;
            _second.Parameters[0].JsonFallback = SecondDraft;
            Action draw = DrawWith(incoming: false);

            Paste(draw, FindField(draw), PastedText);

            string edited = _first.Parameters[0].JsonFallback;
            Assert.That(edited, Does.Contain(PastedText));
            Assert.That(_second.Parameters[0].JsonFallback, Is.EqualTo(edited));
            Assert.That(_first.Parameters[0].CurrentValue == null, Is.True);
            Assert.That(_second.Parameters[0].CurrentValue == null, Is.True);
        }

        [Test]
        public void EditingAnElementChangesOnlyThatIndex([Values] bool reversed)
        {
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveObjects), reversed);
            ElementProbe edited = new(ReportEdit);
            _first.Parameters[0].CurrentValue = new object[] { "a", edited };
            _second.Parameters[0].CurrentValue = new object[] { "b", edited, "c" };

            DrawPassively(incoming: false);

            Assert.That(
                _first.Parameters[0].CurrentValue,
                Is.EqualTo(new object[] { "a", PastedText })
            );
            Assert.That(
                _second.Parameters[0].CurrentValue,
                Is.EqualTo(new object[] { "b", PastedText, "c" })
            );
        }

        [Test]
        public void EditingAnElementSkipsTargetsWithoutThatIndex()
        {
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveObjects), reversed: false);
            object[] shorter = { "c" };
            _first.Parameters[0].CurrentValue = new object[] { "a", new ElementProbe(ReportEdit) };
            _second.Parameters[0].CurrentValue = shorter;

            DrawPassively(incoming: false);

            Assert.That(
                _first.Parameters[0].CurrentValue,
                Is.EqualTo(new object[] { "a", PastedText })
            );
            Assert.That(_second.Parameters[0].CurrentValue, Is.SameAs(shorter));
            Assert.That(shorter, Is.EqualTo(new object[] { "c" }));
        }

        [Test]
        public void ResizingKeepsTheElementsOfEveryTarget([Values] bool reversed)
        {
            string[] firstNames = { "a", "b" };
            string[] secondNames = { "c" };
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveNames), reversed);
            _first.Parameters[0].CurrentValue = firstNames;
            _second.Parameters[0].CurrentValue = secondNames;
            string[] primaryNames = reversed ? secondNames : firstNames;
            Action draw = DrawWith(incoming: false);

            Paste(draw, FindField(draw, rowsAboveLast: primaryNames.Length), PastedText);

            string[] resizedFirst = (string[])_first.Parameters[0].CurrentValue;
            string[] resizedSecond = (string[])_second.Parameters[0].CurrentValue;
            Assert.That(resizedFirst, Has.Length.EqualTo(int.Parse(PastedText)));
            Assert.That(resizedSecond, Has.Length.EqualTo(int.Parse(PastedText)));
            Assert.That(resizedFirst.Take(firstNames.Length), Is.EqualTo(firstNames));
            Assert.That(resizedFirst.Skip(firstNames.Length), Is.All.Null);
            Assert.That(resizedSecond.Take(secondNames.Length), Is.EqualTo(secondNames));
            Assert.That(resizedSecond.Skip(secondNames.Length), Is.All.Null);
        }

        [Test]
        public void InterruptedDrawRestoresGuiStateForTheNextDraw(
            [Values] bool reversed,
            [Values] bool incoming,
            [Values] bool exitGui
        )
        {
            bool interrupt = true;
            Exception thrown = null;
            Select(nameof(WButtonMixedArgumentsTarget.ReceiveObjects), reversed);
            ElementProbe probe = new(() =>
            {
                if (!interrupt)
                {
                    return nameof(ElementProbe);
                }

                thrown = exitGui
                    ? new ExitGUIException()
                    : new InvalidOperationException(nameof(interrupt));
                throw thrown;
            });
            object[] firstValues = { probe };
            object[] secondValues = { probe, "c" };
            _first.Parameters[0].CurrentValue = firstValues;
            _second.Parameters[0].CurrentValue = secondValues;
            List<string> observed = new();

            Run(() =>
            {
                int incomingIndent = EditorGUI.indentLevel;
                EditorGUI.showMixedValue = incoming;
                GUI.changed = true;
                EditorGUI.BeginChangeCheck();
                Exception caught = null;
                try
                {
                    WButtonParameterDrawer.DrawParameters(_selection);
                }
                catch (Exception exception)
                {
                    caught = exception;
                }

                bool changedInside = EditorGUI.EndChangeCheck();
                bool propagated = caught != null && ReferenceEquals(caught, thrown);
                observed.Add(
                    $"propagated={propagated} mixed={EditorGUI.showMixedValue} inside={changedInside} "
                        + $"outer={GUI.changed} indent={EditorGUI.indentLevel - incomingIndent}"
                );
                EditorGUI.showMixedValue = false;
            });

            Assert.That(
                observed,
                Is.Not.Empty.And.All.EqualTo(
                    $"propagated=True mixed={incoming} inside=False outer=True indent=0"
                )
            );

            interrupt = false;
            bool following = false;
            Action drawWithFollowing = () =>
            {
                WButtonParameterDrawer.DrawParameters(_selection);
                following = EditorGUILayout.Toggle(nameof(following), following);
            };
            Click(drawWithFollowing, FindField(drawWithFollowing));

            Assert.That(following, Is.True);
            Assert.That(_first.Parameters[0].CurrentValue, Is.SameAs(firstValues));
            Assert.That(_second.Parameters[0].CurrentValue, Is.SameAs(secondValues));
            Assert.That(firstValues, Is.EqualTo(new object[] { probe }));
            Assert.That(secondValues, Is.EqualTo(new object[] { probe, "c" }));
        }

        private static string ReportEdit()
        {
            // The element's text is read while its field is drawn, so this is seen as that field's edit.
            if (Event.current.type == EventType.Repaint)
            {
                GUI.changed = true;
            }

            return PastedText;
        }

        private static void Seed(
            WButtonMethodState state,
            object amount,
            string draft,
            string[] names
        )
        {
            state.Parameters[0].CurrentValue = amount;
            state.Parameters[1].JsonFallback = draft;
            state.Parameters[2].CurrentValue = names;
        }

        private static void AssertReceived(
            WButtonMixedArgumentsTarget target,
            object amount,
            int draft,
            params string[] names
        )
        {
            Assert.That(target.receivedArguments, Has.Length.EqualTo(3));
            Assert.That(target.receivedArguments[0], Is.EqualTo(amount));
            Assert.That(target.receivedArguments[1], Is.EqualTo(new[] { draft }));
            Assert.That(target.receivedArguments[2], Is.EqualTo(names));
        }

        private void Select(string methodName, bool reversed)
        {
            _firstTarget = CreateScriptableObject<WButtonMixedArgumentsTarget>();
            _secondTarget = CreateScriptableObject<WButtonMixedArgumentsTarget>();
            _metadata = WButtonMetadataCache
                .GetMetadata(typeof(WButtonMixedArgumentsTarget))
                .First(candidate =>
                    string.Equals(candidate.Method.Name, methodName, StringComparison.Ordinal)
                );
            _first = WButtonStateRepository
                .GetOrCreate(_firstTarget)
                .GetOrCreateMethodState(_metadata);
            _second = WButtonStateRepository
                .GetOrCreate(_secondTarget)
                .GetOrCreateMethodState(_metadata);
            _selection = reversed ? new[] { _second, _first } : new[] { _first, _second };
        }

        private Action DrawWith(bool incoming)
        {
            return () =>
            {
                EditorGUI.showMixedValue = incoming;
                WButtonParameterDrawer.DrawParameters(_selection);
                bool outgoing = EditorGUI.showMixedValue;
                EditorGUI.showMixedValue = false;
                Assert.That(outgoing, Is.EqualTo(incoming));
            };
        }

        private void DrawPassively(bool incoming)
        {
            Run(DrawWith(incoming));
        }

        private void Invoke()
        {
            WButtonMethodContext context = new(
                _metadata,
                new[] { _first, _second },
                new UnityEngine.Object[] { _firstTarget, _secondTarget }
            );
            context.MarkTriggered();
            WButtonInvocationController.ProcessTriggeredMethods(
                new List<WButtonMethodContext> { context }
            );
        }

        private sealed class ElementProbe
        {
            private readonly Func<string> _describe;

            public ElementProbe(Func<string> describe)
            {
                _describe = describe;
            }

            public override string ToString()
            {
                return _describe();
            }
        }
    }
}
#endif
