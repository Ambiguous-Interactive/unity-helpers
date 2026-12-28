// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_EDITOR
namespace WallstopStudios.UnityHelpers.Tests.WButton
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Editor.Settings;
    using WallstopStudios.UnityHelpers.Editor.Utils.WButton;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class WButtonInvocationControllerTests : CommonTestBase
    {
        private static IEnumerable<TestCaseData> UntouchedArgumentCases()
        {
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveInt),
                0
            ).SetName("Untouched.Int.PassesZero");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveBool),
                false
            ).SetName("Untouched.Bool.PassesFalse");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveFloat),
                0f
            ).SetName("Untouched.Float.PassesZero");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveDay),
                DayOfWeek.Sunday
            ).SetName("Untouched.Enum.PassesTheZeroMember");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveVector),
                Vector3.zero
            ).SetName("Untouched.Vector3.PassesZero");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveColor),
                Color.white
            ).SetName("Untouched.Color.PassesWhite");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveRotation),
                Quaternion.identity
            ).SetName("Untouched.Quaternion.PassesIdentity");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveGuid),
                Guid.Empty
            ).SetName("Untouched.Guid.PassesEmpty");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceivePoint),
                new WButtonUntouchedArgumentsTarget.Point()
            ).SetName("Untouched.Struct.PassesItsDefault");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveNullable),
                null
            ).SetName("Untouched.Nullable.PassesNull");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveCurve),
                0.5f
            ).SetName("Untouched.Curve.PassesTheShownLine");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveDefaultVector),
                Vector3.zero
            ).SetName("Untouched.Vector3DeclaredDefault.PassesZero");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveDefaultPoint),
                new WButtonUntouchedArgumentsTarget.Point()
            ).SetName("Untouched.StructDeclaredDefault.PassesItsDefault");
            yield return new TestCaseData(
                nameof(WButtonUntouchedArgumentsTarget.ReceiveOptionalCurve),
                null
            ).SetName("Untouched.OptionalCurve.PassesNull");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float timeoutSeconds)
        {
            float endTime = Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition())
            {
                if (endTime < Time.realtimeSinceStartup)
                {
                    Assert.Fail("Timed out while waiting for condition.");
                }
                yield return null;
            }
        }

        [TestCaseSource(nameof(UntouchedArgumentCases))]
        public void UntouchedArgumentReceivesTheShownValue(string methodName, object expected)
        {
            WButtonUntouchedArgumentsTarget target =
                CreateScriptableObject<WButtonUntouchedArgumentsTarget>();
            WButtonMethodMetadata metadata = WButtonMetadataCache
                .GetMetadata(typeof(WButtonUntouchedArgumentsTarget))
                .First(candidate =>
                    string.Equals(candidate.Method.Name, methodName, StringComparison.Ordinal)
                );
            WButtonMethodState methodState = WButtonStateRepository
                .GetOrCreate(target)
                .GetOrCreateMethodState(metadata);
            WButtonMethodContext context = new(
                metadata,
                new[] { methodState },
                new UnityEngine.Object[] { target }
            );

            context.MarkTriggered();
            WButtonInvocationController.ProcessTriggeredMethods(
                new List<WButtonMethodContext> { context }
            );

            Assert.That(target.calls, Is.EqualTo(1));
            Assert.That(target.received, Is.EqualTo(expected));
        }

        [UnityTest]
        public IEnumerator AsyncTaskInvocationCompletesAndRecordsHistory()
        {
            InvocationTarget target = CreateScriptableObject<InvocationTarget>();

            WButtonMethodMetadata metadata = WButtonMetadataCache
                .GetMetadata(typeof(InvocationTarget))
                .First(m =>
                    string.Equals(
                        m.Method.Name,
                        nameof(InvocationTarget.AsyncTaskButton),
                        System.StringComparison.Ordinal
                    )
                );
            WButtonTargetState targetState = WButtonStateRepository.GetOrCreate(target);
            WButtonMethodState methodState = targetState.GetOrCreateMethodState(metadata);
            WButtonMethodContext context = new(
                metadata,
                new[] { methodState },
                new UnityEngine.Object[] { target }
            );

            context.MarkTriggered();
            WButtonInvocationController.ProcessTriggeredMethods(
                new List<WButtonMethodContext> { context }
            );

            yield return WaitUntil(() => methodState.ActiveInvocation == null, 5f);

            Assert.That(methodState.History.Count, Is.GreaterThan(0));
            WButtonResultEntry entry = methodState.History[^1];
            Assert.That(entry.Kind, Is.EqualTo(WButtonResultKind.Success));
            Assert.That(entry.Summary, Does.Contain("Task Complete"));
        }

        [UnityTest]
        public IEnumerator EnumeratorInvocationClearsActiveState()
        {
            InvocationTarget target = CreateScriptableObject<InvocationTarget>();

            WButtonMethodMetadata metadata = WButtonMetadataCache
                .GetMetadata(typeof(InvocationTarget))
                .First(m =>
                    string.Equals(
                        m.Method.Name,
                        nameof(InvocationTarget.EnumeratorButton),
                        System.StringComparison.Ordinal
                    )
                );
            WButtonTargetState targetState = WButtonStateRepository.GetOrCreate(target);
            WButtonMethodState methodState = targetState.GetOrCreateMethodState(metadata);
            WButtonMethodContext context = new(
                metadata,
                new[] { methodState },
                new UnityEngine.Object[] { target }
            );

            context.MarkTriggered();
            WButtonInvocationController.ProcessTriggeredMethods(
                new List<WButtonMethodContext> { context }
            );

            yield return WaitUntil(() => methodState.ActiveInvocation == null, 2f);

            Assert.That(methodState.History.Count, Is.GreaterThan(0));
            WButtonResultEntry entry = methodState.History[^1];
            Assert.That(entry.Kind, Is.EqualTo(WButtonResultKind.Success));
            Assert.That(entry.Summary, Does.Contain("Enumerator completed"));
        }

        [Test]
        public void ClearHistoryRemovesRecordedEntries()
        {
            InvocationTarget target = CreateScriptableObject<InvocationTarget>();

            WButtonMethodMetadata metadata = WButtonMetadataCache
                .GetMetadata(typeof(InvocationTarget))
                .First(m =>
                    string.Equals(
                        m.Method.Name,
                        nameof(InvocationTarget.AsyncTaskButton),
                        System.StringComparison.Ordinal
                    )
                );
            WButtonTargetState targetState = WButtonStateRepository.GetOrCreate(target);
            WButtonMethodState methodState = targetState.GetOrCreateMethodState(metadata);

            int capacity = UnityHelpersSettings.GetWButtonHistorySize();
            methodState.AddResult(
                new WButtonResultEntry(
                    WButtonResultKind.Success,
                    DateTime.UtcNow,
                    value: "Sample",
                    summary: "Sample Result",
                    objectReference: null
                ),
                capacity
            );

            Assert.IsTrue(methodState.HasHistory, "History should be populated after AddResult.");

            methodState.ClearHistory();

            Assert.IsFalse(methodState.HasHistory, "History should be empty after ClearHistory.");
            Assert.That(methodState.History, Is.Empty);
        }
    }
}
#endif
