// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_EDITOR
namespace WallstopStudios.UnityHelpers.Tests.WButton
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Editor.Utils.WButton;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;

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
            yield return new TestCaseData(new uint[] { 1, 2 }, "7", new uint[] { 1, 7 }).SetName(
                "Element.Uint.IsParsed"
            );
            yield return new TestCaseData(
                new[] { Guid.Empty, Guid.Empty },
                SampleGuid,
                new[] { Guid.Empty, new Guid(SampleGuid) }
            ).SetName("Element.Guid.IsParsed");
            yield return new TestCaseData(
                new uint?[] { 1, null },
                "7",
                new uint?[] { 1, 7 }
            ).SetName("Element.Nullable.IsParsed");
            yield return new TestCaseData(
                new[] { new[] { 1 }, null },
                "[2,3]",
                new[] { new[] { 1 }, new[] { 2, 3 } }
            ).SetName("Element.NestedArray.IsParsed");
            yield return new TestCaseData(
                new object[] { "a", "b" },
                "7",
                new object[] { "a", "7" }
            ).SetName("Element.Object.KeepsTheText");
            yield return new TestCaseData(new uint[] { 1, 2 }, "7x", new uint[] { 1, 2 }).SetName(
                "Element.InvalidText.ChangesNothing"
            );
            yield return new TestCaseData(new uint[] { 1, 2 }, "", new uint[] { 1, 0 }).SetName(
                "Element.BlankText.ResetsTheElement"
            );
            yield return new TestCaseData(
                new IDisposable[] { null, null },
                "{}",
                new IDisposable[] { null, null }
            ).SetName("Element.Interface.DoesNotThrow");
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
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveGuid), "abc")]
        [TestCase(nameof(WButtonTypedArgumentsTarget.ReceiveList), "abc")]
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
        public void ElementTextNeverThrows(Array values, string text, Array expected)
        {
            Select(nameof(WButtonTypedArgumentsTarget.ReceiveUint), 2);
            Array shorter = Array.CreateInstance(values.GetType().GetElementType(), 1);
            _states[0].Parameters[0].CurrentValue = values.Clone();
            _states[1].Parameters[0].CurrentValue = shorter.Clone();

            WButtonParameterDrawer.ApplyNewElementText(
                _states.ToArray(),
                parameterIndex: 0,
                elementIndex: 1,
                values.GetType().GetElementType(),
                text
            );

            Assert.That(_states[0].Parameters[0].CurrentValue, Is.EqualTo(expected));
            Assert.That(_states[1].Parameters[0].CurrentValue, Is.EqualTo(shorter));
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
}
#endif
