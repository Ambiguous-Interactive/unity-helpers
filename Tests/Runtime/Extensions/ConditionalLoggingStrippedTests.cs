// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

/*
    Conditional attributes use call-site symbols; undefining them here reproduces stripping inside the editor
    and pairs with the retained control.
*/
#undef ENABLE_UBERLOGGING
#undef DEVELOPMENT_BUILD
#undef DEBUG
#undef UNITY_EDITOR
#undef DEBUG_LOGGING
#undef WARN_LOGGING
#undef ERROR_LOGGING

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class ConditionalLoggingStrippedTests : CommonTestBase
    {
        private bool _previousGlobalLogging;

        private static void AssertCallSiteRemoved()
        {
            Assert.That(
                LoggingCallSiteProbe.ReceiverEvaluations,
                Is.Zero,
                "A [Conditional] logging call must not evaluate its receiver -- a receiver such as "
                    + "Singleton.Instance creates the singleton purely to call a stripped method."
            );
            Assert.That(
                LoggingCallSiteProbe.ArgumentEvaluations,
                Is.Zero,
                "A [Conditional] logging call must not build its FormattableString arguments."
            );
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            _previousGlobalLogging = WallstopStudiosLogger.IsGlobalLoggingEnabled();
            // A regression here should fail on the counter, not on an unhandled Unity log message.
            WallstopStudiosLogger.SetGlobalLoggingEnabled(false);
            LoggingCallSiteProbe.Reset(Track(new GameObject("ConditionalLoggingStripped")));
        }

        [TearDown]
        public override void TearDown()
        {
            WallstopStudiosLogger.SetGlobalLoggingEnabled(_previousGlobalLogging);
            LoggingCallSiteProbe.Reset(null);
            base.TearDown();
        }

        [Test]
        public void LogEvaluatesNothing()
        {
            LoggingCallSiteProbe.Receiver.Log($"stripped {LoggingCallSiteProbe.Argument}");

            AssertCallSiteRemoved();
        }

        [Test]
        public void LogDebugEvaluatesNothing()
        {
            LoggingCallSiteProbe.Receiver.LogDebug($"stripped {LoggingCallSiteProbe.Argument}");

            AssertCallSiteRemoved();
        }

        [Test]
        public void LogWarnEvaluatesNothing()
        {
            LoggingCallSiteProbe.Receiver.LogWarn($"stripped {LoggingCallSiteProbe.Argument}");

            AssertCallSiteRemoved();
        }

        [Test]
        public void LogErrorEvaluatesNothing()
        {
            LoggingCallSiteProbe.Receiver.LogError($"stripped {LoggingCallSiteProbe.Argument}");

            AssertCallSiteRemoved();
        }

        [Test]
        public void LogWithContextEvaluatesNothing()
        {
            WallstopStudiosLogger.LogWithContext(
                $"stripped {LoggingCallSiteProbe.Argument}",
                context: LoggingCallSiteProbe.Receiver
            );

            AssertCallSiteRemoved();
        }

        [Test]
        public void LogDebugWithContextEvaluatesNothing()
        {
            WallstopStudiosLogger.LogDebugWithContext(
                $"stripped {LoggingCallSiteProbe.Argument}",
                context: LoggingCallSiteProbe.Receiver
            );

            AssertCallSiteRemoved();
        }

        [Test]
        public void LogWarnWithContextEvaluatesNothing()
        {
            WallstopStudiosLogger.LogWarnWithContext(
                $"stripped {LoggingCallSiteProbe.Argument}",
                context: LoggingCallSiteProbe.Receiver
            );

            AssertCallSiteRemoved();
        }

        [Test]
        public void LogErrorWithContextEvaluatesNothing()
        {
            WallstopStudiosLogger.LogErrorWithContext(
                $"stripped {LoggingCallSiteProbe.Argument}",
                context: LoggingCallSiteProbe.Receiver
            );

            AssertCallSiteRemoved();
        }

        [Test]
        public void AlwaysWritesBothLevelsWithoutSymbols()
        {
            Assert.That(
                WallstopStudiosLogger.Sink,
                Is.Null,
                "Testing without a sink requires an isolated test."
            );
            WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
            ExpectError(LogType.Warning, "^Release warning 1$");
            ExpectError(LogType.Error, "^Release error 2$");

            WallstopStudiosLogger.LogWarnAlways(
                $"Release warning {LoggingCallSiteProbe.Argument}",
                pretty: false
            );
            WallstopStudiosLogger.LogErrorAlways(
                $"Release error {LoggingCallSiteProbe.Argument}",
                context: LoggingCallSiteProbe.Receiver,
                pretty: false
            );

            Assert.That(LoggingCallSiteProbe.ReceiverEvaluations, Is.EqualTo(1));
            Assert.That(LoggingCallSiteProbe.ArgumentEvaluations, Is.EqualTo(2));
        }

        /// <summary>Checks that declined warnings and errors still reach Unity.</summary>
        [Test]
        public void AlwaysWritesBothLevelsWhenAScopedListenerDeclines()
        {
            RecordingLogSink listener = new() { Consume = false };
            using LogSinkScope capture = WallstopStudiosLogger.PushSink(listener);
            WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
            ExpectError(LogType.Warning, "^Structured warning 1$");
            ExpectError(LogType.Error, "^Structured error 2$");

            WallstopStudiosLogger.LogWarnAlways(
                $"Structured warning {LoggingCallSiteProbe.Argument}",
                pretty: false
            );
            Assert.That(listener.Calls, Is.EqualTo(1));
            Assert.That(listener.Last.Level, Is.EqualTo(LogType.Warning));
            WallstopStudiosLogger.LogErrorAlways(
                $"Structured error {LoggingCallSiteProbe.Argument}",
                context: LoggingCallSiteProbe.Receiver,
                pretty: false
            );
            Assert.That(listener.Calls, Is.EqualTo(2));
            Assert.That(listener.Last.Level, Is.EqualTo(LogType.Error));
            Assert.That(LoggingCallSiteProbe.ReceiverEvaluations, Is.EqualTo(1));
            Assert.That(LoggingCallSiteProbe.ArgumentEvaluations, Is.EqualTo(2));
        }

        [Test]
        public void LogNotAssignedEvaluatesNothing()
        {
            LoggingCallSiteProbe.Receiver.LogNotAssigned(
                $"stripped {LoggingCallSiteProbe.Argument}"
            );

            AssertCallSiteRemoved();
        }

        [Test]
        public void ValidateAssignmentsEvaluatesNothing()
        {
            LoggingCallSiteProbe.Receiver.ValidateAssignments();

            Assert.That(
                LoggingCallSiteProbe.ReceiverEvaluations,
                Is.Zero,
                "ValidateAssignments must not evaluate its receiver when logging is compiled out."
            );
        }
    }
}
