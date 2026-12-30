// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Threading;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;
    using WallstopStudios.UnityHelpers.TestSupport;
    using Logger = WallstopStudios.UnityHelpers.Core.Extension.WallstopStudiosLogger;

    /// <summary>Checks lifetime and delivery for temporary log listeners.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class LogSinkScopeTests : CommonTestBase
    {
        private bool _previousGlobalLogging;
        private LogSinkScope _capture;
        private RecordingLogSink _original;

        private static void Deliver(RecordingLogSink expected, LogType level = LogType.Error)
        {
            int before = expected.Calls;
            FormattableString message = $"Structured scoped {before}";
            if (level == LogType.Warning)
            {
                Logger.LogWarnAlways(message);
            }
            else
            {
                Logger.LogErrorAlways(message);
            }

            Assert.That(expected.Calls, Is.EqualTo(before + 1));
            Assert.That(expected.Last.Message, Is.SameAs(message));
            Assert.That(expected.Last.Level, Is.EqualTo(level));
            Assert.That(Logger.Sink, Is.SameAs(expected));
        }

        private static void ExpectUnityDelivery()
        {
            Assert.That(Logger.Sink, Is.Null);
            ExpectError(LogType.Warning, "^Structured unhandled$");
            Logger.LogWarnAlways($"Structured unhandled", pretty: false);
        }

        private static int RunPausedWorker(Action<Action> run, Action whilePaused)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            Assert.Ignore("WebGL players do not provide managed worker threads.");
#endif
            TimeSpan timeout = TimeSpan.FromSeconds(30);
            using ManualResetEventSlim entered = new();
            using ManualResetEventSlim resume = new();
            bool released = false;
            Exception failure = null;
            Thread worker = ProgressJoin.CreateWorker(() =>
            {
                try
                {
                    run(() =>
                    {
                        entered.Set();
                        released = resume.Wait(timeout);
                    });
                }
                catch (Exception error)
                {
                    failure = error;
                }
            });

            worker.Start();
            try
            {
                Assert.That(entered.Wait(timeout), Is.True);
                whilePaused();
            }
            finally
            {
                resume.Set();
                Assert.That(
                    ProgressJoin.WaitForExit(worker, timeout, out string leak),
                    Is.True,
                    leak
                );
            }
            Assert.That(failure, Is.Null);
            Assert.That(
                released,
                Is.True,
                "The worker timed out waiting for registration changes."
            );
            return worker.ManagedThreadId;
        }

        /// <summary>Installs a test listener and saves the logging policy.</summary>
        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            _previousGlobalLogging = Logger.IsGlobalLoggingEnabled();
            _original = new RecordingLogSink();
            Logger.SetGlobalLoggingEnabled(true);
            _capture = Logger.PushSink(_original);
        }

        /// <summary>Releases temporary listeners and restores logging.</summary>
        [TearDown]
        public override void TearDown()
        {
            _capture.Dispose();
            Logger.TryClearSink(_original);
            Logger.SetGlobalLoggingEnabled(_previousGlobalLogging);
            base.TearDown();
        }

        /// <summary>Checks that a direct assignment test preserves an earlier capture.</summary>
        [Test]
        public void ADirectListenerTestCannotDiscardAnEarlierCapture()
        {
            RecordingLogSink replacement = new();
            using LogSinkScope current = Logger.PushSink(replacement);

            Assert.Throws<AssertionException>(() => replacement.InstallDirectly(current));
            Deliver(_original);
        }

        /// <summary>Checks that a warning reaches Unity when a tag removes itself and the listener.</summary>
        [Test]
        public void DeclinedWarningFinishesWhenItsTagEndsTheCapture()
        {
            const string tag = "ScopedWarning";
            UnityLogTagFormatter formatter = Logger.LogInstance;
            RecordingLogSink capture = new() { Consume = false };
            using LogSinkScope scope = Logger.PushSink(capture);
            bool added = false;
            bool removed = false;
            capture.Callback = () =>
            {
                added = formatter.AddDecoration(tag, value =>
                {
                    removed = formatter.RemoveDecoration(tag, out _);
                    scope.Dispose();
                    return $"[{value}]";
                });
            };

            try
            {
                const string name = "checkpoint";
                FormattableString message = $"Structured {name:ScopedWarning}";
                ExpectError(LogType.Warning, @"^Structured \[checkpoint\]$");
                Logger.LogWarnAlways(message, pretty: false);

                Assert.That(added, Is.True);
                Assert.That(removed, Is.True);
                Assert.That(capture.Calls, Is.EqualTo(1));
                Assert.That(capture.Last.Message, Is.SameAs(message));
                Assert.That(Logger.Sink, Is.SameAs(_original));
                Assert.That(_original.Calls, Is.Zero);

                _original.Consume = false;
                ExpectError(LogType.Warning, "^Structured checkpoint$");
                Logger.LogWarnAlways(message, pretty: false);
                Assert.That(_original.Calls, Is.EqualTo(1));
                Assert.That(capture.Calls, Is.EqualTo(1));
            }
            finally
            {
                if (added && !removed)
                {
                    formatter.RemoveDecoration(tag, out _);
                }
            }
        }

        /// <summary>Checks listener restoration when an inner operation throws.</summary>
        [Test]
        public void NestedCaptureRestoresEachListenerEvenWhenTheOperationThrows()
        {
            RecordingLogSink outer = new();
            RecordingLogSink inner = new();
            Deliver(_original);
            using (Logger.PushSink(outer))
            {
                Deliver(outer, LogType.Warning);
                Assert.Throws<InvalidOperationException>(() =>
                {
                    using (Logger.PushSink(inner))
                    {
                        Deliver(inner);
                        throw new InvalidOperationException("Operation failed");
                    }
                });
                Deliver(outer);
            }
            Deliver(_original, LogType.Warning);
            Assert.That(_original.Calls, Is.EqualTo(2));
            Assert.That(outer.Calls, Is.EqualTo(2));
            Assert.That(inner.Calls, Is.EqualTo(1));
        }

        /// <summary>Checks that copies of a scope own only the original registration.</summary>
        [Test]
        public void DisposingACoveredCopyCannotRevokeANewerScopeForTheSameListener()
        {
            RecordingLogSink repeated = new();
            RecordingLogSink middle = new();
            using LogSinkScope first = Logger.PushSink(repeated);
            LogSinkScope copy = first;
            using LogSinkScope second = Logger.PushSink(middle);
            using LogSinkScope third = Logger.PushSink(repeated);
            Assert.That(copy.Equals(first), Is.True);
#pragma warning disable WUH022 // Exercise object equality through a boxed scope copy.
            Assert.That(copy.Equals((object)first), Is.True);
#pragma warning restore WUH022
            Assert.That(copy.GetHashCode(), Is.EqualTo(first.GetHashCode()));
            Assert.That(first.Equals(third), Is.False);
            Assert.That(first.Equals((object)repeated), Is.False);

            copy.Dispose();
            first.Dispose();
            Deliver(repeated);
            third.Dispose();
            Deliver(middle, LogType.Warning);
            second.Dispose();
            Deliver(_original);
            copy.Dispose();
            Deliver(_original, LogType.Warning);
        }

        /// <summary>Checks that empty scopes leave the current listener in place.</summary>
        [Test]
        public void NullAndDefaultScopesLeaveExistingRegistrationsIntact()
        {
            default(LogSinkScope).Dispose();
            Deliver(_original);
            RecordingLogSink temporary = new();
            using (Logger.PushSink(temporary))
            {
                LogSinkScope empty = Logger.PushSink(null);
                Assert.That(empty.Equals(default(LogSinkScope)), Is.True);
                empty.Dispose();
                Assert.That(Logger.TryClearSink(null), Is.False);
                Assert.That(Logger.TryClearSink(new RecordingLogSink()), Is.False);
                Deliver(temporary);
            }
            Deliver(_original);
        }

        /// <summary>Checks that direct assignment retires all older registrations.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DirectAssignmentOfTheSameInstanceReplacesEveryScope(bool covered)
        {
            _original.InstallDirectly(_capture);
            RecordingLogSink target = new();
            using LogSinkScope first = Logger.PushSink(target);
            using LogSinkScope last = covered ? Logger.PushSink(new RecordingLogSink()) : default;

            try
            {
                Logger.Sink = target;
                last.Dispose();
                first.Dispose();
                Deliver(target);
                Assert.That(Logger.TryClearSink(_original), Is.False);
                Assert.That(Logger.TryClearSink(target), Is.True);
                ExpectUnityDelivery();
            }
            finally
            {
                Logger.TryClearSink(target);
            }
        }

        /// <summary>Checks that clearing one listener removes just its registrations.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ClearingAListenerRetiresAllItsRegistrationsAndPreservesOthers(bool covered)
        {
            RecordingLogSink target = new();
            RecordingLogSink middle = new();
            RecordingLogSink top = new();
            using LogSinkScope first = Logger.PushSink(target);
            using LogSinkScope second = Logger.PushSink(middle);
            using LogSinkScope third = Logger.PushSink(target);
            using LogSinkScope fourth = covered ? Logger.PushSink(top) : default;

            Assert.That(Logger.TryClearSink(target), Is.True);
            Assert.That(Logger.TryClearSink(target), Is.False);
            Deliver(covered ? top : middle);
            fourth.Dispose();
            Deliver(middle, LogType.Warning);
            using (Logger.PushSink(target))
            {
                third.Dispose();
                first.Dispose();
                Deliver(target);
            }
            second.Dispose();
            Deliver(_original);
        }

        /// <summary>Checks that ending a capture cannot restore a cleared listener.</summary>
        [Test]
        public void ClearingACoveredLongLivedListenerPreventsItsReturn()
        {
            _original.InstallDirectly(_capture);
            RecordingLogSink temporary = new();
            using (Logger.PushSink(_original))
            using (Logger.PushSink(temporary))
            {
                Assert.That(Logger.TryClearSink(_original), Is.True);
                Assert.That(Logger.TryClearSink(_original), Is.False);
                Deliver(temporary);
            }
            ExpectUnityDelivery();
        }

        /// <summary>Checks that an old handle cannot dispose a registration in a new session.</summary>
        [Test]
        public void ANewPlaySessionNeverReusesOwnershipFromThePreviousSession()
        {
            _original.InstallDirectly(_capture);
            Logger.ResetSink();
            Logger.Sink = _original;
            RecordingLogSink temporary = new();
            using LogSinkScope stale = Logger.PushSink(temporary);
            Deliver(temporary);

            Logger.ResetSink();
            Assert.That(Logger.Sink, Is.Null);
            using (Logger.PushSink(temporary))
            {
                stale.Dispose();
                Deliver(temporary);
            }
            ExpectUnityDelivery();
        }

        /// <summary>Checks that changing listeners in a callback does not cause recursive delivery.</summary>
        [Test]
        public void CallbackCanChangeScopesAndNestedMessagesStillBypassEveryListener()
        {
            RecordingLogSink current = new() { Consume = false };
            RecordingLogSink replacement = new();
            using LogSinkScope first = Logger.PushSink(current);
            LogSinkScope later = default;
            current.Callback = () =>
            {
                first.Dispose();
                later = TrackDisposable(Logger.PushSink(replacement));
                Logger.LogErrorAlways($"Structured nested", pretty: false);
            };
            ExpectError(LogType.Error, "^Structured nested$");
            ExpectError(LogType.Warning, "^Structured outer$");

            Logger.LogWarnAlways($"Structured outer", pretty: false);

            Assert.That(current.Calls, Is.EqualTo(1));
            Assert.That(replacement.Calls, Is.Zero);
            Assert.That(_original.Calls, Is.Zero);
            Deliver(replacement);
            later.Dispose();
            Deliver(_original);
        }

        /// <summary>Checks that temporary listeners receive only enabled messages.</summary>
        [Test]
        public void TemporarySinkRespectsGlobalAndContextFilters()
        {
            GameObject context = Track(new GameObject("ScopedLogging"));
            RecordingLogSink temporary = new();
            FormattableString message = $"Structured filter {temporary}";
            using (Logger.PushSink(temporary))
            {
                Logger.SetGlobalLoggingEnabled(false);
                Logger.LogErrorAlways(message);
                Logger.LogWarnAlways(message);
                Logger.SetGlobalLoggingEnabled(true);

                context.DisableLogging();
                try
                {
                    Logger.LogWarnAlways(message, context);
                    Logger.LogErrorAlways(message, context);
                    Assert.That(temporary.Calls, Is.Zero);
                    Assert.That(temporary.Formats, Is.Zero);
                    Deliver(temporary);
                }
                finally
                {
                    context.EnableLogging();
                }
                Logger.LogWarnAlways(message, context);
                Assert.That(temporary.Last.Context, Is.SameAs(context));
                Assert.That(temporary.Calls, Is.EqualTo(2));
                Assert.That(_original.Calls, Is.Zero);
            }
        }

        /// <summary>Checks that worker registrations apply to messages on the main thread.</summary>
        [Test]
        [Timeout(90000)]
        public void WorkerCaptureCoversTheMainThreadUntilTheWorkerDisposes()
        {
            RecordingLogSink temporary = new();
            using LogSinkScope first = Logger.PushSink(new RecordingLogSink());
            RunPausedWorker(
                pause =>
                {
                    using (Logger.PushSink(temporary))
                    {
                        pause();
                    }
                },
                () =>
                {
                    Deliver(temporary);
                    first.Dispose();
                    Deliver(temporary, LogType.Warning);
                }
            );
            Deliver(_original);
        }

        /// <summary>Checks that ending a call cannot remove a replacement installed by a worker.</summary>
        [TestCase(false)]
        [TestCase(true)]
        [Timeout(90000)]
        public void WorkerReplacementSurvivesDisposalAfterAnInFlightCall(bool reinstall)
        {
            _original.InstallDirectly(_capture);
            RecordingLogSink busy = new();
            RecordingLogSink temporary = new();
            RecordingLogSink replacement = new();
            using LogSinkScope first = Logger.PushSink(busy);
            LogSinkScope second = default;
            try
            {
                int workerId = RunPausedWorker(
                    pause =>
                    {
                        busy.Callback = pause;
                        Logger.LogWarnAlways($"Structured in flight");
                        Logger.Sink = replacement;
                        if (reinstall)
                        {
                            Logger.Sink = temporary;
                        }
                    },
                    () =>
                    {
                        first.Dispose();
                        second = TrackDisposable(Logger.PushSink(temporary));
                        Deliver(temporary);
                    }
                );

                Assert.That(busy.Calls, Is.EqualTo(1));
                Assert.That(busy.Caller, Is.EqualTo(workerId));
                second.Dispose();
                Deliver(reinstall ? temporary : replacement, LogType.Warning);
                Assert.That(_original.Calls, Is.Zero);
            }
            finally
            {
                Logger.TryClearSink(temporary);
                Logger.TryClearSink(replacement);
            }
        }

        /// <summary>Measures allocations for repeated captures of a cached message.</summary>
        [Test]
        public void EnterDeliverAndDisposeWithACachedMessageDoesNotAllocateAfterWarmup()
        {
            RecordingLogSink temporary = new();
            FormattableString message = $"Structured cached {temporary}";
            const int iterations = 100;

            void CaptureBatch()
            {
                for (int i = 0; i < iterations; ++i)
                {
                    using (Logger.PushSink(temporary))
                    {
                        Logger.LogErrorAlways(message);
                    }
                }
            }

            CaptureBatch();
            AllocationMeasurement measured = AllocationMeasurement.Of(
                CaptureBatch,
                BlindCounterPolicy.Report
            );
            Assert.That(temporary.Calls, Is.EqualTo(2 * iterations));
            if (!measured.CanSee)
            {
                Assert.Ignore(measured.Describe());
            }
            Assert.That(measured.Bytes, Is.Zero, measured.Describe());
            Assert.That(measured.Events, Is.Zero, measured.Describe());
            Assert.That(temporary.Formats, Is.Zero);
            Deliver(_original);
        }
    }
}
