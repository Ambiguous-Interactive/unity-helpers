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
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Utils.WButton;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class WButtonTypedArgumentsTests : CommonTestBase
    {
        private const string SampleGuid = "5b7d3c1e-0f4a-4c52-9a51-6f0b8f0f8a11";

        private readonly List<WButtonTypedArgumentsTarget> _targets = new();
        private readonly List<WButtonMethodState> _states = new();
        private WButtonMethodMetadata _metadata;

        private static IEnumerable<TestCaseData> TypedTextCases()
        {
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveUint),
                "7",
                7u
            ).SetName("Typed.Uint.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveByte),
                "7",
                (byte)7
            ).SetName("Typed.Byte.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveDecimal),
                "2.25",
                2.25m
            ).SetName("Typed.Decimal.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveGuid),
                SampleGuid,
                SampleGuid
            ).SetName("Typed.Guid.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveGuid),
                "\"" + SampleGuid + "\"",
                SampleGuid
            ).SetName("Typed.QuotedGuid.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveMask),
                "{\"value\":8}",
                8
            ).SetName("Typed.LayerMask.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveRange),
                "{\"start\":7}",
                7
            ).SetName("Typed.Struct.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveRange),
                "{\"start\":7,\"other\":1}",
                7
            ).SetName("Typed.StructWithAnUnknownField.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveNullable),
                "7",
                7u
            ).SetName("Typed.Nullable.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveNullable),
                "null",
                null
            ).SetName("Typed.NullableNull.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveNullableRange),
                "{\"start\":7}",
                7
            ).SetName("Typed.NullableStruct.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveList),
                "[1,2]",
                new[] { 1, 2 }
            ).SetName("Typed.ReferenceType.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveLoot),
                "{\"Items\":[1,2]}",
                new[] { 1, 2 }
            ).SetName("Typed.FilledList.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveChest),
                "{\"Items\":[1,2]}",
                new[] { 1, 2 }
            ).SetName("Typed.FilledListOfAMarkedType.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveDuration),
                "01:30:00",
                "01:30:00"
            ).SetName("Typed.TimeSpan.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveLetter),
                "7",
                '7'
            ).SetName("Typed.Char.ReachesTheMethod");
        }

        private static IEnumerable<TestCaseData> DefaultCases()
        {
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveUint),
                5u
            ).SetName("Blank.Uint.UsesItsDefault");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveDecimal),
                1.5m
            ).SetName("Blank.Decimal.UsesItsDefault");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveRange),
                0
            ).SetName("Blank.Struct.UsesItsDefault");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveNullable),
                5u
            ).SetName("Blank.Nullable.UsesItsDefault");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveDay),
                DayOfWeek.Friday
            ).SetName("Blank.Enum.UsesItsDefault");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveList),
                null
            ).SetName("Blank.ReferenceType.PassesNull");
        }

        private static IEnumerable<TestCaseData> ElementTextCases()
        {
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveUints),
                new[] { "7" },
                new uint[] { 0, 7 }
            ).SetName("Element.Uint.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveGuids),
                new[] { SampleGuid },
                new[] { Guid.Empty, new Guid(SampleGuid) }
            ).SetName("Element.Guid.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveNullables),
                new[] { "7" },
                new uint?[] { null, 7 }
            ).SetName("Element.Nullable.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveRanges),
                new[] { "{\"start\":7}" },
                new[] { 0, 7 }
            ).SetName("Element.Struct.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveNested),
                new[] { "[2,3]" },
                new[] { null, new[] { 2, 3 } }
            ).SetName("Element.NestedArray.ReachesTheMethod");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveObjects),
                new[] { "7" },
                new object[] { null, "7" }
            ).SetName("Element.Object.KeepsTheText");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveUints),
                new[] { "7", "" },
                new uint[] { 0, 0 }
            ).SetName("Element.ClearedText.UsesTheDefault");
            yield return new TestCaseData(
                nameof(WButtonTypedArgumentsTarget.ReceiveBytes),
                new[] { "300", "30" },
                new byte[] { 0, 30 }
            ).SetName("Element.CorrectedText.ReachesTheMethod");
        }

        private static void AssertReadsBack(Type type, string text)
        {
            bool parsed = WButtonValueUtility.TryParse(
                type,
                text,
                out object value,
                out string error
            );
            Assert.That(parsed, Is.True, error);
            Assert.That(WButtonValueUtility.ToText(value), Is.EqualTo(text));
        }

        private static void Drain(IEnumerator pump)
        {
            while (pump.MoveNext()) { }
        }

        [TestCaseSource(nameof(TypedTextCases))]
        public void TypedTextReachesTheMethod(string methodName, string text, object expected)
        {
            Select(methodName, 1);
            _states[0].Parameters[0].JsonFallback = text;

            Invoke();

            Assert.That(_targets[0].calls, Is.EqualTo(1));
            Assert.That(_targets[0].received, Is.EqualTo(expected));
        }

        [TestCaseSource(nameof(DefaultCases))]
        public void BlankTextUsesTheDefault(string methodName, object expected)
        {
            string[] blanks = { null, string.Empty, "  " };
            Select(methodName, blanks.Length);
            for (int index = 0; index < blanks.Length; ++index)
            {
                _states[index].Parameters[0].JsonFallback = blanks[index];
            }

            Invoke();

            foreach (WButtonTypedArgumentsTarget target in _targets)
            {
                Assert.That(target.calls, Is.EqualTo(1));
                Assert.That(target.received, Is.EqualTo(expected));
            }
        }

        [Test]
        public void EachTargetReceivesItsOwnText()
        {
            Select(nameof(WButtonTypedArgumentsTarget.ReceiveUint), 3);
            _states[0].Parameters[0].JsonFallback = "7";
            _states[2].Parameters[0].JsonFallback = "9";

            Invoke();

            Assert.That(
                _targets.Select(target => target.received),
                Is.EqualTo(new object[] { 7u, 5u, 9u })
            );
        }

        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveUint), "-1")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveUint), "null")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveByte), "300")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveDecimal), "abc")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveNullable), "abc")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveSeparator), "  ")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveGuid), "abc")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveList), "abc")]
        [TestCase(
            nameof(WButtonTypedArgumentsTarget.ReceiveDuration),
            "7",
            TestName = "InvalidText.NumberForTimeSpan.StopsTheMethod"
        )]
        public void InvalidTextStopsOnlyThatTarget(string methodName, string text)
        {
            Select(methodName, 2);
            _states[0].Parameters[0].JsonFallback = text;

            Invoke();

            Assert.That(_targets[0].calls, Is.Zero);
            WButtonResultEntry entry = _states[0].History.Single();
            Assert.That(entry.Kind, Is.EqualTo(WButtonResultKind.Error));
            Assert.That(entry.Summary, Does.StartWith("Failed to deserialize 'value': "));
            Assert.That(_targets[1].calls, Is.EqualTo(1));
        }

        [TestCaseSource(nameof(ElementTextCases))]
        public void ElementTextReachesTheMethod(string methodName, string[] texts, object expected)
        {
            SelectArrays(methodName);
            TypeElement(texts);

            Invoke();

            Assert.That(_targets[0].calls, Is.EqualTo(1));
            Assert.That(_targets[0].received, Is.EqualTo(expected));
            Assert.That(_targets[1].received, Has.Length.EqualTo(1));
        }

        // Each text is one more key press, so an earlier valid text must not be used in place of the last one.
        [TestCase(
            nameof(WButtonTypedArgumentsTarget.ReceiveBytes),
            new[] { "3", "30", "300" },
            TestName = "Element.TooLarge.StopsTheMethod"
        )]
        [TestCase(
            nameof(WButtonTypedArgumentsTarget.ReceiveUints),
            new[] { "7", "-7" },
            TestName = "Element.Negative.StopsTheMethod"
        )]
        [TestCase(
            nameof(WButtonTypedArgumentsTarget.ReceiveGuids),
            new[] { SampleGuid, "5b7d" },
            TestName = "Element.HalfTypedGuid.StopsTheMethod"
        )]
        [TestCase(
            nameof(WButtonTypedArgumentsTarget.ReceiveDisposables),
            new[] { "{}" },
            TestName = "Element.Interface.StopsTheMethod"
        )]
        public void InvalidElementTextStopsOnlyThatTarget(string methodName, string[] texts)
        {
            SelectArrays(methodName);
            TypeElement(texts);

            Invoke();

            Assert.That(_targets[0].calls, Is.Zero);
            WButtonResultEntry entry = _states[0].History.Single();
            Assert.That(entry.Kind, Is.EqualTo(WButtonResultKind.Error));
            Assert.That(entry.Summary, Does.StartWith("Failed to deserialize 'value[1]': "));
            Assert.That(_targets[1].calls, Is.EqualTo(1));
        }

        [Test]
        public void RemovingAnElementRemovesItsText()
        {
            SelectArrays(nameof(WButtonTypedArgumentsTarget.ReceiveUints));
            TypeElement("7x");

            Resize(0, 1);
            Resize(0, 2);
            Invoke();

            Assert.That(_targets[0].received, Is.EqualTo(new uint[] { 0, 0 }));
        }

        [Test]
        public void AMethodCannotChangeTheTypedElement()
        {
            SelectArrays(nameof(WButtonTypedArgumentsTarget.ReceiveNested));
            TypeElement("[2,3]");
            Invoke();
            ((int[][])_targets[0].received)[1][0] = 9;

            Invoke();

            Assert.That(_targets[0].received, Is.EqualTo(new[] { null, new[] { 2, 3 } }));
        }

        [Test]
        public void AMethodCannotChangeTheStoredCurves()
        {
            SelectArrays(nameof(WButtonTypedArgumentsTarget.ReceiveAndEditCurves));

            Invoke();
            Invoke();

            Assert.That(_targets[0].calls, Is.EqualTo(2));
            Assert.That(_targets[0].received, Is.EqualTo(2));
        }

        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveUint), "5")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveDecimal), "1.5")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveNullable), "5")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveDuration), "00:00:00")]
        [TestCase(
            nameof(WButtonTypedArgumentsTarget.ReceiveGuid),
            "00000000-0000-0000-0000-000000000000"
        )]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveRange), "{\"start\":0,\"length\":0}")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveMask), "{\"value\":0}")]
        [TestCase(
            nameof(WButtonTypedArgumentsTarget.ReceiveCrop),
            "{\"area\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0}}"
        )]
        [TestCase(
            nameof(WButtonTypedArgumentsTarget.ReceiveCircle),
            "{\"center\":{\"x\":0,\"y\":0},\"radius\":0}"
        )]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceivePair), "{\"Key\":0,\"Value\":false}")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveBag), "{\"amount\":0}")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveCode), "\"0\"")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveLetter), "")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveList), "")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveNullableRange), "")]
        public void AnUntouchedFieldShowsTextThatCanBeRead(string methodName, string expected)
        {
            Select(methodName, 1);
            WButtonParameterState parameter = _states[0].Parameters[0];
            WButtonMethodState[] states = { _states[0] };

            string shown = parameter.GetText();
            Assert.That(shown, Is.EqualTo(expected));
            Assert.That(parameter.GetText(), Is.SameAs(shown), "Each event must not build text.");

            WButtonParameterDrawer.ApplyNewDraft(states, 0, "7");
            Assert.That(parameter.GetText(), Is.EqualTo("7"));
            WButtonParameterDrawer.ApplyNewDraft(states, 0, string.Empty);
            Assert.That(parameter.GetText(), Is.EqualTo(expected));
            if (0 < shown.Length)
            {
                AssertReadsBack(_metadata.Parameters[0].ParameterType, shown);
            }
        }

        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveUints), "0")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveDates), "0001-01-01T00:00:00")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveLetters), "")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveRanges), "{\"start\":0,\"length\":0}")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveUnprintables), "{\"amount\":0}")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveNullables), "")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveNested), "")]
        public void AnUntouchedElementShowsTextThatCanBeRead(string methodName, string expected)
        {
            SelectArrays(methodName);
            WButtonParameterState parameter = _states[0].Parameters[0];
            WButtonMethodState[] states = _states.ToArray();
            Drain(TestIMGUIExecutor.Run(() => WButtonParameterDrawer.DrawParameters(states)));

            string shown = parameter.GetElementText(1);
            Assert.That(shown, Is.EqualTo(expected));
            Assert.That(parameter.GetElementText(1), Is.SameAs(shown));

            TypeElement("7");
            Assert.That(parameter.GetElementText(1), Is.EqualTo("7"));
            TypeElement(string.Empty);
            Assert.That(parameter.GetElementText(1), Is.EqualTo(expected));
            Resize(0, 3);
            Assert.That(parameter.GetElementText(2), Is.EqualTo(expected));
            if (0 < shown.Length)
            {
                AssertReadsBack(_metadata.Parameters[0].ParameterType.GetElementType(), shown);
            }
        }

        [TestCase(typeof(WButtonLootValue), "{\"Items\":[1]}")]
        [TestCase(
            typeof(WButtonChestValue),
            "{\"Items\":[1],\"Tags\":[2],\"Loot\":{\"Items\":[3]}}"
        )]
        public void OnlyMembersThatTextFillsAreShown(Type type, string text)
        {
            AssertReadsBack(type, text);
        }

        [Test]
        public void AnEditOfShownTextReachesANestedRect()
        {
            Select(nameof(WButtonTypedArgumentsTarget.ReceiveCrop), 1);
            WButtonParameterState parameter = _states[0].Parameters[0];

            parameter.JsonFallback = parameter
                .GetText()
                .Replace("\"width\":0", "\"width\":7", StringComparison.Ordinal);
            Invoke();

            Assert.That(_targets[0].received, Is.EqualTo(new Rect(0, 0, 7, 0)));
        }

        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveSeparator), " ", ' ', " ")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveSeparator), "", ',', ",")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveNullableLetter), " ", ' ', " ")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveNullableLetter), "", null, "")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveUint), "  ", 5u, "5")]
        public void TheFieldShowsWhatBlankTextPasses(
            string methodName,
            string text,
            object expected,
            string shown
        )
        {
            Select(methodName, 1);

            WButtonParameterDrawer.ApplyNewDraft(_states.ToArray(), 0, text);
            Invoke();

            Assert.That(_targets[0].received, Is.EqualTo(expected));
            Assert.That(_states[0].Parameters[0].GetText(), Is.EqualTo(shown));
        }

        [Test]
        public void ANewCurveElementPassesTheShownLine()
        {
            SelectArrays(nameof(WButtonTypedArgumentsTarget.ReceiveCurves));

            Invoke();

            Assert.That(_targets[0].received, Is.EqualTo(new[] { 0.5f, 0.5f }));
        }

        [TestCase("7", "9", true, TestName = "ElementText.Different.IsMixed")]
        [TestCase("7", null, true, TestName = "ElementText.OnlyOne.IsMixed")]
        [TestCase("7", "7", false, TestName = "ElementText.Same.IsNotMixed")]
        [TestCase("", null, false, TestName = "ElementText.ClearedAndUntouched.IsNotMixed")]
        public void DifferentElementTextIsMixed(string first, string second, bool expected)
        {
            SelectArrays(nameof(WButtonTypedArgumentsTarget.ReceiveUints));
            WButtonMethodState[] states = _states.ToArray();
            string[][] drafts = { new[] { first }, new[] { second } };
            for (int index = 0; index < drafts.Length; ++index)
            {
                _states[index].Parameters[0].ElementDrafts = drafts[index];
            }

            bool mixed = WButtonParameterDrawer.IsMixedElement(states, 0, 0);

            Assert.That(mixed, Is.EqualTo(expected));
        }

        [Test]
        public void TypedElementTextReplacesDifferentValues()
        {
            Select(nameof(WButtonTypedArgumentsTarget.ReceiveUints), 2);
            _states[0].Parameters[0].CurrentValue = new[] { 0u, 1u };
            _states[1].Parameters[0].CurrentValue = new[] { 0u, 2u };
            WButtonMethodState[] states = _states.ToArray();
            Assert.That(WButtonParameterDrawer.IsMixedElement(states, 0, 1), Is.True);

            TypeElement("7");
            Assert.That(WButtonParameterDrawer.IsMixedElement(states, 0, 1), Is.False);

            TypeElement(string.Empty);
            Assert.That(WButtonParameterDrawer.IsMixedElement(states, 0, 1), Is.True);
        }

        private void Resize(int stateIndex, int length)
        {
            WButtonParameterDrawer.ResizeArrays(
                new[] { _states[stateIndex] },
                parameterIndex: 0,
                _metadata.Parameters[0].ParameterType.GetElementType(),
                length
            );
        }

        private void SelectArrays(string methodName)
        {
            Select(methodName, 2);
            Resize(0, 2);
            Resize(1, 1);
        }

        private void TypeElement(params string[] texts)
        {
            foreach (string text in texts)
            {
                WButtonParameterDrawer.ApplyNewElementText(
                    _states.ToArray(),
                    parameterIndex: 0,
                    elementIndex: 1,
                    _metadata.Parameters[0].ParameterType.GetElementType(),
                    text
                );
            }
        }

        private void Select(string methodName, int count)
        {
            _targets.Clear();
            _states.Clear();
            _metadata = WButtonMetadataCache
                .GetMetadata(typeof(WButtonTypedArgumentsTarget))
                .First(candidate =>
                    string.Equals(candidate.Method.Name, methodName, StringComparison.Ordinal)
                );
            for (int index = 0; index < count; ++index)
            {
                WButtonTypedArgumentsTarget target =
                    CreateScriptableObject<WButtonTypedArgumentsTarget>();
                _targets.Add(target);
                _states.Add(
                    WButtonStateRepository.GetOrCreate(target).GetOrCreateMethodState(_metadata)
                );
            }
        }

        private void Invoke()
        {
            WButtonMethodContext context = new(
                _metadata,
                _states.ToArray(),
                _targets.ToArray<UnityEngine.Object>()
            );
            context.MarkTriggered();
            WButtonInvocationController.ProcessTriggeredMethods(
                new List<WButtonMethodContext> { context }
            );
        }
    }
#endif
}
