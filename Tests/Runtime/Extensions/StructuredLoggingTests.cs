// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#define ENABLE_UBERLOGGING

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Threading;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Helper;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class StructuredLoggingTests : CommonTestBase
    {
        private bool _previousGlobalLogging;
        private LogSinkScope _capture;
        private RecordingLogSink _sink;
        private GameObject _context;

        private static void Capture(SynchronizationContext context)
        {
            SynchronizationContext previous = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(context);
                UnityMainThreadGuard.Capture(Thread.CurrentThread);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        private static int RunWorker(Action action)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            Assert.Ignore("WebGL players do not provide managed worker threads.");
#endif
            Exception failure = null;
            Thread worker = ProgressJoin.CreateWorker(() =>
            {
                try
                {
                    action();
                }
                catch (Exception error)
                {
                    failure = error;
                }
            });
            worker.Start();
            Assert.That(
                ProgressJoin.WaitForExit(worker, TimeSpan.FromSeconds(30), out string leak),
                Is.True,
                leak
            );
            Assert.That(failure, Is.Null);
            return worker.ManagedThreadId;
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            _previousGlobalLogging = WallstopStudiosLogger.IsGlobalLoggingEnabled();
            _context = Track(new GameObject("StructuredContext"));
            _sink = new RecordingLogSink();
            WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
            _capture = WallstopStudiosLogger.PushSink(_sink);
        }

        [TearDown]
        public override void TearDown()
        {
            _capture.Dispose();
            WallstopStudiosLogger.TryClearSink(_sink);
            WallstopStudiosLogger.SetGlobalLoggingEnabled(_previousGlobalLogging);
            base.TearDown();
        }

        [Test]
        public void HandledRecordPreservesReferencesAndLeavesArgumentsUnformatted()
        {
            InvalidOperationException failure = new("Expected failure");
            FormattableString message = $"Structured token {_sink:b}";

            WallstopStudiosLogger.LogErrorAlways(message, _context, failure);

            Assert.That(_sink.Calls, Is.EqualTo(1));
            Assert.That(_sink.Caller, Is.EqualTo(Thread.CurrentThread.ManagedThreadId));
            Assert.That(_sink.Last.Level, Is.EqualTo(LogType.Error));
            Assert.That(_sink.Last.Context, Is.SameAs(_context));
            Assert.That(_sink.Last.Exception, Is.SameAs(failure));
            Assert.That(_sink.Last.Message, Is.SameAs(message));
            Assert.That(_sink.Last.Message.Format, Is.EqualTo("Structured token {0:b}"));
            Assert.That(_sink.Last.Message.GetArgument(0), Is.SameAs(_sink));
            Assert.That(_sink.Formats, Is.Zero);
        }

        [Test]
        public void ExtensionAndStaticPathsAgreeOnRecordIdentity()
        {
            FormattableString message = $"Structured warning {7}";
            _context.LogWarn(message);
            WallstopLogRecord first = _sink.Last;
            WallstopStudiosLogger.LogWarnWithContext(message, _context);
            Assert.That(_sink.Calls, Is.EqualTo(2));
            Assert.That(first.Level, Is.EqualTo(LogType.Warning));
            Assert.That(first == _sink.Last, Is.True);
            Assert.That(first.Equals((object)_sink.Last), Is.True);
            Assert.That(first.GetHashCode(), Is.EqualTo(_sink.Last.GetHashCode()));

            WallstopStudiosLogger.LogWarnAlways(message);
            Assert.That(_sink.Last.Context, Is.Null);
            Assert.That(first != _sink.Last, Is.True);
            WallstopStudiosLogger.LogWarnAlways($"Structured warning {7}", _context);
            Assert.That(first != _sink.Last, Is.True);
            WallstopStudiosLogger.LogWarnAlways(message, _context, new Exception());
            Assert.That(first != _sink.Last, Is.True);
            _context.LogError(message);
            Assert.That(first != _sink.Last, Is.True);
            Assert.That(_sink.Calls, Is.EqualTo(6));
        }

        [Test]
        public void RuntimeFiltersRunBeforeSinkAndFormatter()
        {
            FormattableString message = $"Structured muted {_sink}";
            WallstopStudiosLogger.SetGlobalLoggingEnabled(false);
            WallstopStudiosLogger.LogErrorAlways(message);
            WallstopStudiosLogger.LogWarnAlways(message, _context);
            _context.DisableLogging();
            try
            {
                WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
                WallstopStudiosLogger.LogWarnWithContext(message, _context);
                WallstopStudiosLogger.LogErrorWithContext(message, _context);
                WallstopStudiosLogger.LogErrorAlways(message, _context);
                _context.LogWarn(message);

                Assert.That(_sink.Calls, Is.Zero);
                Assert.That(_sink.Formats, Is.Zero);
                WallstopStudiosLogger.LogWarnAlways(message);
                Assert.That(_sink.Calls, Is.EqualTo(1));
            }
            finally
            {
                _context.EnableLogging();
            }
            WallstopStudiosLogger.LogErrorAlways(message, _context);
            Assert.That(_sink.Calls, Is.EqualTo(2));
        }

        [Test]
        [Timeout(90000)]
        public void DisablingNullKeepsContextFreeErrorsOnEachCallingThread()
        {
            const int batchSize = 10;
            FormattableString message = $"Structured no context {_sink}";
            WallstopStudiosLogger.LogErrorAlways(message);
            Assert.That(_sink.Calls, Is.EqualTo(1));

            try
            {
                WallstopStudiosLogger.DisableLogging(null);
                int firstWorker = RunWorker(LogBatch);
                Assert.That(_sink.Calls, Is.EqualTo(1 + batchSize));
                Assert.That(_sink.Caller, Is.EqualTo(firstWorker));

                LogBatch();
                Assert.That(_sink.Calls, Is.EqualTo(1 + 2 * batchSize));
                Assert.That(_sink.Caller, Is.EqualTo(Thread.CurrentThread.ManagedThreadId));

                int secondWorker = RunWorker(() =>
                {
                    WallstopStudiosLogger.DisableLogging(null);
                    LogBatch();
                });
                Assert.That(_sink.Calls, Is.EqualTo(1 + 3 * batchSize));
                Assert.That(_sink.Caller, Is.EqualTo(secondWorker));
                Assert.That(_sink.Last.Context, Is.Null);
                Assert.That(_sink.Formats, Is.Zero);
            }
            finally
            {
                WallstopStudiosLogger.EnableLogging(null);
            }

            void LogBatch()
            {
                for (int i = 0; i < batchSize; ++i)
                {
                    WallstopStudiosLogger.LogErrorAlways(message);
                }
            }
        }

        [Test]
        public void NullTargetsLeaveTheGlobalAndObjectFiltersIntact()
        {
            UnityEngine.Object missing = null;
            FormattableString message = $"Structured filters {_sink}";
            _context.DisableLogging();
            try
            {
                missing.GlobalDisableLogging();
                missing.EnableLogging();
                WallstopStudiosLogger.LogErrorAlways(message);
                Assert.That(_sink.Calls, Is.Zero);

                missing.GlobalEnableLogging();
                missing.DisableLogging();
                _context.LogError(message);
                Assert.That(_sink.Calls, Is.Zero);
                missing.LogError(message);
                WallstopStudiosLogger.LogWarnWithContext(message);
                WallstopStudiosLogger.LogErrorWithContext(message);
                WallstopStudiosLogger.LogWarnAlways(message);
                Assert.That(_sink.Calls, Is.EqualTo(4));
                Assert.That(_sink.Formats, Is.Zero);
            }
            finally
            {
                missing.EnableLogging();
                _context.EnableLogging();
            }
        }

        /// <summary>Checks that logging on workers cannot take every cleanup opportunity.</summary>
        [Test]
        [Timeout(90000)]
        public void MixedLoggingRemovesDestroyedFiltersOnTheMainThread()
        {
            DestroyTrackedObjects();
            GameObject live = Track(new GameObject(nameof(live)));
            FormattableString message = $"Structured mixed callers {live}";
            live.DisableLogging();
            try
            {
                // The extra worker call shifts which thread reaches the fifth message.
                for (int pass = 0; pass < 2; ++pass)
                {
                    _context.DisableLogging();
                    int before = _sink.Calls;
                    for (int round = 0; round < 5; ++round)
                    {
                        WallstopStudiosLogger.LogErrorAlways(message);
                        RunWorker(() =>
                        {
                            for (int i = 0; i < 4; ++i)
                            {
                                WallstopStudiosLogger.LogErrorAlways(message);
                            }
                        });
                    }

                    Assert.That(_sink.Calls, Is.EqualTo(before + 25));
                    int worker = RunWorker(() =>
                        WallstopStudiosLogger.LogErrorAlways(message, _context)
                    );
                    Assert.That(_sink.Calls, Is.EqualTo(before + 26));
                    Assert.That(_sink.Caller, Is.EqualTo(worker));
                    Assert.That(_sink.Last.Context, Is.SameAs(_context));
                }

                int delivered = _sink.Calls;
                WallstopStudiosLogger.LogErrorAlways(message, live);
                Assert.That(_sink.Calls, Is.EqualTo(delivered));
            }
            finally
            {
                live.EnableLogging();
                _context.EnableLogging();
            }
        }

        /// <summary>Checks cleanup when the caller has no compiled logging calls.</summary>
        [Test]
        [Timeout(90000)]
        public void DisablingMoreObjectsCleansUpSilentDestroyedFilters()
        {
            _context.DisableLogging();
            GameObject[] live = new GameObject[16];
            try
            {
                DestroyTrackedObjects();
                for (int i = 0; i < live.Length; ++i)
                {
                    live[i] = Track(new GameObject(nameof(live)));
                    live[i].DisableLogging();
                }

                FormattableString message = $"Structured silent filters {live.Length}";
                RunWorker(() =>
                {
                    foreach (GameObject obj in live)
                    {
                        WallstopStudiosLogger.LogErrorAlways(message, obj);
                    }
                    WallstopStudiosLogger.LogErrorAlways(message, _context);
                });
                Assert.That(_sink.Calls, Is.EqualTo(1));
                Assert.That(_sink.Last.Context, Is.SameAs(_context));
            }
            finally
            {
                foreach (GameObject obj in live)
                {
                    obj.EnableLogging();
                }
                _context.EnableLogging();
            }
        }

        /// <summary>Checks an overdue cleanup on a repeated main-thread disable.</summary>
        [Test]
        [Timeout(90000)]
        public void RepeatingADisableCleansUpObjectsMutedByWorkers()
        {
            GameObject[] batch = new GameObject[16];
            for (int i = 0; i < batch.Length; ++i)
            {
                batch[i] = Track(new GameObject(nameof(batch)));
            }

            FormattableString message = $"Structured worker filters {batch.Length}";
            _context.DisableLogging();
            try
            {
                RunWorker(() =>
                {
                    foreach (GameObject obj in batch)
                    {
                        obj.DisableLogging();
                    }
                });
                foreach (GameObject obj in batch)
                {
                    UnityEngine.Object.DestroyImmediate(obj); // UNH-SUPPRESS: Only the worker batch must be destroyed.
                }
                RunWorker(LogBatch);
                Assert.That(_sink.Calls, Is.Zero);

                WallstopStudiosLogger.SetGlobalLoggingEnabled(false);
                long rents = Buffers<UnityEngine.Object>.List.GetStatistics().RentCount;
                _context.DisableLogging();
                long after = Buffers<UnityEngine.Object>.List.GetStatistics().RentCount;
                WallstopStudiosLogger.SetGlobalLoggingEnabled(true);

                int worker = RunWorker(LogBatch);
                Assert.That(_sink.Calls, Is.EqualTo(batch.Length));
                Assert.That(_sink.Caller, Is.EqualTo(worker));
                Assert.That(_sink.Last.Context, Is.SameAs(batch[batch.Length - 1]));
                Assert.That(
                    after,
                    Is.EqualTo(rents),
                    "Public pool callbacks can reenter the logger."
                );
            }
            finally
            {
                foreach (GameObject obj in batch)
                {
                    obj.EnableLogging();
                }
                _context.EnableLogging();
            }

            void LogBatch()
            {
                foreach (GameObject obj in batch)
                {
                    WallstopStudiosLogger.LogErrorAlways(message, obj);
                }
                WallstopStudiosLogger.LogErrorAlways(message, _context);
            }
        }

        [Test]
        [Timeout(90000)]
        public void WorkersKeepDestroyedObjectsMutedUntilTheMainThreadSweeps()
        {
            DestroyTrackedObjects();
            Assert.That(_context == null, Is.True);
            FormattableString message = $"Structured destroyed {_sink}";
            // Keep the filter active for four full sweep intervals, including the live object check.
            GameObject live = Track(new GameObject("StructuredLiveFilter"));
            live.DisableLogging();
            try
            {
                RunWorker(() =>
                {
                    _context.DisableLogging();
                    for (int i = 0; i < 10; ++i)
                    {
                        WallstopStudiosLogger.LogErrorAlways(message, _context);
                    }
                });
                Assert.That(_sink.Calls, Is.Zero);

                for (int i = 0; i < 8; ++i)
                {
                    WallstopStudiosLogger.LogErrorAlways(message);
                }
                int worker = RunWorker(() =>
                    WallstopStudiosLogger.LogErrorAlways(message, _context)
                );
                Assert.That(_sink.Calls, Is.EqualTo(9));
                Assert.That(_sink.Caller, Is.EqualTo(worker));
                Assert.That(_sink.Last.Context, Is.SameAs(_context));

                WallstopStudiosLogger.LogErrorAlways(message, live);
                Assert.That(_sink.Calls, Is.EqualTo(9));
            }
            finally
            {
                live.EnableLogging();
                _context.EnableLogging();
            }
        }

        [Test]
        public void InfoAndDebugUseTheUnityFormatterWithoutCallingTheSink()
        {
            LogAssert.Expect(LogType.Log, "Structured info 7");
            LogAssert.Expect(LogType.Log, "Structured debug 8");

            WallstopStudiosLogger.LogWithContext($"Structured info {7}", pretty: false);
            WallstopStudiosLogger.LogDebugWithContext(
                $"Structured debug {8}",
                _context,
                pretty: false
            );

            Assert.That(_sink.Calls, Is.Zero);
        }

        [Test]
        public void NullMessageStillReportsTheSuppliedException()
        {
            ExpectError(LogType.Error, "System.InvalidOperationException: Structured exception");
            WallstopStudiosLogger.LogError(
                null,
                null,
                new InvalidOperationException("Structured exception"),
                pretty: false
            );
        }

        [Test]
        public void DeclinedMessagesKeepThePrettyLabelTagsAndException()
        {
            _sink.Consume = false;
            ExpectError(LogType.Warning, @"\|NO_NAME\[NO_TYPE\]\|Structured plain$");
            ExpectError(
                LogType.Error,
                @"\|StructuredContext\[GameObject\]\|Structured token "
                    + (Application.isEditor ? "<b>rendered</b>" : "rendered")
                    + @"\s+System.InvalidOperationException: Expected failure"
            );

            WallstopStudiosLogger.LogWarnWithContext($"Structured plain");
            WallstopStudiosLogger.LogErrorAlways(
                $"Structured token {_sink:b}",
                _context,
                new InvalidOperationException("Expected failure")
            );

            Assert.That(_sink.Calls, Is.EqualTo(2));
            Assert.That(_sink.Formats, Is.EqualTo(1));
        }

        [Test]
        public void StaticAndReleaseErrorsForwardTheUnityClickTarget()
        {
            _sink.Consume = false;
            ErrorContextLogHandler recorder = new(Debug.unityLogger.logHandler);
            Debug.unityLogger.logHandler = recorder;
            try
            {
                WallstopStudiosLogger.LogErrorWithContext($"Structured context", _context);
                WallstopStudiosLogger.LogErrorAlways(
                    $"Structured context",
                    _context,
                    stackTrace: false
                );
                WallstopStudiosLogger.LogErrorWithContext($"Structured standalone");
            }
            finally
            {
                Debug.unityLogger.logHandler = recorder.Inner;
            }

            Assert.That(_sink.Calls, Is.EqualTo(3));
            Assert.That(recorder.ErrorContexts.Count, Is.EqualTo(3));
            Assert.That(recorder.ErrorContexts[0], Is.SameAs(_context));
            Assert.That(recorder.ErrorContexts[1], Is.SameAs(_context));
            Assert.That(recorder.ErrorContexts[2], Is.Null);
        }

        [Test]
        public void ThrowingSinkFallsBackToUnityAndRecovers()
        {
            _sink.Callback = () => throw new InvalidOperationException("Sink unavailable");
            ExpectError(LogType.Error, "^Structured original$");
            WallstopStudiosLogger.LogErrorAlways($"Structured original", pretty: false);

            _sink.Callback = null;
            WallstopStudiosLogger.LogWarnAlways($"Structured next");
            Assert.That(_sink.Calls, Is.EqualTo(2));
            Assert.That(_sink.Last.Level, Is.EqualTo(LogType.Warning));
        }

        [Test]
        public void NestedLogBypassesTheSinkAndStillReachesUnity()
        {
            _sink.Callback = () =>
            {
                _sink.Callback = null;
                WallstopStudiosLogger.LogErrorAlways($"Structured nested", pretty: false);
                WallstopStudiosLogger.LogErrorAlways($"Structured still nested", pretty: false);
            };
            ExpectError(LogType.Error, "^Structured nested$");
            ExpectError(LogType.Error, "^Structured still nested$");

            WallstopStudiosLogger.LogWarnAlways($"Structured outer");

            Assert.That(_sink.Calls, Is.EqualTo(1));
            Assert.That(_sink.Last.Level, Is.EqualTo(LogType.Warning));
            WallstopStudiosLogger.LogErrorAlways($"Structured after nested");
            Assert.That(_sink.Calls, Is.EqualTo(2));
            Assert.That(_sink.Last.Level, Is.EqualTo(LogType.Error));
        }

        [Test]
        public void StaleOwnerCannotRemoveAReplacementInstalledDuringACallback()
        {
            _sink.InstallDirectly(_capture);
            RecordingLogSink replacement = new();
            try
            {
                _sink.Callback = () => WallstopStudiosLogger.Sink = replacement;
                WallstopStudiosLogger.LogWarnAlways($"Structured first");
                Assert.That(WallstopStudiosLogger.TryClearSink(_sink), Is.False);
                Assert.That(WallstopStudiosLogger.Sink, Is.SameAs(replacement));

                WallstopStudiosLogger.LogErrorAlways($"Structured second");

                Assert.That(_sink.Calls, Is.EqualTo(1));
                Assert.That(replacement.Calls, Is.EqualTo(1));
                Assert.That(WallstopStudiosLogger.TryClearSink(replacement), Is.True);
                Assert.That(WallstopStudiosLogger.TryClearSink(replacement), Is.False);
                Assert.That(WallstopStudiosLogger.TryClearSink(null), Is.False);
                Assert.That(WallstopStudiosLogger.Sink, Is.Null);
            }
            finally
            {
                WallstopStudiosLogger.TryClearSink(replacement);
            }
        }

        [Test]
        public void NewPlaySessionDropsThePreviousSink()
        {
            _sink.InstallDirectly(_capture);
            WallstopStudiosLogger.ResetSink();

            Assert.That(WallstopStudiosLogger.Sink, Is.Null);
            ExpectError(LogType.Warning, "^Structured fresh$");
            WallstopStudiosLogger.LogWarnAlways($"Structured fresh", pretty: false);
            Assert.That(_sink.Calls, Is.Zero);
        }

        [Test]
        public void CachedMessageAndConsumingSinkDoNotAllocateAfterWarmup()
        {
            FormattableString message = $"Structured cached {_sink}";

            GCAssert.DoesNotAllocate(
                () => WallstopStudiosLogger.LogErrorAlways(message, _context),
                warmupIterations: 10,
                measuredIterations: 100
            );

            Assert.That(_sink.Calls, Is.EqualTo(110));
            Assert.That(_sink.Formats, Is.Zero);
        }

        [Test]
        [Timeout(60000)]
        public void WorkerCanConsumeARecordWithoutUnityDispatch()
        {
            int workerId = RunWorker(() =>
            {
                WallstopStudiosLogger.LogErrorAlways($"Structured worker {_sink}", _context);
                _ = _sink.Last.GetHashCode();
            });

            Assert.That(_sink.Calls, Is.EqualTo(1));
            Assert.That(_sink.Caller, Is.EqualTo(workerId));
            Assert.That(_sink.Last.Context, Is.SameAs(_context));
            Assert.That(_sink.Formats, Is.Zero);
        }

        [Test]
        [Timeout(60000)]
        public void DeclinedWorkerMessageUsesTheDispatcherAndKeepsTheClickTarget()
        {
            VerifyHandoff(retire: false);
        }

        [Test]
        [Timeout(60000)]
        public void DispatcherRetirementReportsAnAcceptedWorkerMessageOnce()
        {
            VerifyHandoff(retire: true);
        }

        [Test]
        [Timeout(60000)]
        public void WorkerPostOnTheWrongThreadUsesOfflineOutput()
        {
            VerifyFallback(rejectAfterAccepting: false);
        }

        [Test]
        [Timeout(60000)]
        public void OfflineOutputDropsTagsAndKeepsTheirValues()
        {
            VerifyFallback(
                rejectAfterAccepting: false,
                $"Structured worker {LogType.Warning:b} {LogType.Warning:italic} {42:color=red} {42:json} {LogType.Warning:D} {7:000}",
                "Structured worker Warning Warning 42 42 2 007"
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        [Timeout(60000)]
        public void OfflineOutputKeepsValuesWhenTheTagLookupFails(bool changeTagsDuringLookup)
        {
            const string failingTag = "FailingLookup";
            const string addedTag = "AddedDuringLookup";
            UnityLogTagFormatter formatter = WallstopStudiosLogger.LogInstance;
            int lookups = 0;
            formatter.AddDecoration(
                _ =>
                {
                    ++lookups;
                    if (!changeTagsDuringLookup)
                    {
                        throw new InvalidOperationException("Predicate failed");
                    }
                    formatter.AddDecoration(
                        addedTag,
                        value => value.ToString(),
                        addedTag,
                        force: true
                    );
                    return false;
                },
                (_, value) => value.ToString(),
                failingTag
            );
            try
            {
                VerifyFallback(
                    rejectAfterAccepting: false,
                    $"Structured worker {255:X4} {LogType.Warning:b}",
                    "Structured worker 00FF Warning"
                );
                Assert.That(lookups, Is.EqualTo(2));
            }
            finally
            {
                formatter.RemoveDecoration(failingTag, out _);
                formatter.RemoveDecoration(addedTag, out _);
            }
        }

        [Test]
        [Timeout(60000)]
        public void OfflineOutputKeepsTheTemplateForAnUnknownFormat()
        {
            VerifyFallback(
                rejectAfterAccepting: false,
                $"Structured worker {LogType.Warning:unknown}",
                "Structured worker {0:unknown}"
            );
        }

        [Test]
        [Timeout(60000)]
        public void FailedPostWithALateCallbackWritesOnlyOnce()
        {
            VerifyFallback(rejectAfterAccepting: true);
        }

        [Test]
        [Timeout(60000)]
        public void RejectedPostReleasesExceptionDataBeforeALateCallback()
        {
            VerifyRetainedCallbacks(rejectPost: true);
        }

        [Test]
        [Timeout(60000)]
        public void CompletedPostReleasesExceptionDataBeforeALateCallback()
        {
            VerifyRetainedCallbacks(rejectPost: false);
        }

        private void VerifyHandoff(bool retire)
        {
            using UnityMainThreadDispatcher.AutoCreationScope scope =
                UnityMainThreadDispatcher.AutoCreationScope.Enabled(
                    destroyExistingInstanceOnEnter: true,
                    destroyInstancesOnDispose: true
                );
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            Assert.That(dispatcher, Is.Not.Null);
            _sink.Consume = false;
            ErrorContextLogHandler recorder = new(Debug.unityLogger.logHandler);
            Debug.unityLogger.logHandler = recorder;
            try
            {
                int caller = RunWorker(() =>
                    WallstopStudiosLogger.LogErrorAlways($"Structured queued", _context)
                );
                Assert.That(_sink.Caller, Is.EqualTo(caller));
                Assert.That(_sink.Calls, Is.EqualTo(1));
                Assert.That(dispatcher.PendingActionCount, Is.EqualTo(1));
                Assert.That(recorder.ErrorContexts, Is.Empty);

                RecordingLogSink replacement = new();
                using LogSinkScope listener = WallstopStudiosLogger.PushSink(replacement);
                if (retire)
                {
                    Assert.That(
                        UnityMainThreadDispatcher.DestroyExistingDispatcher(immediate: true),
                        Is.True
                    );
                }
                else
                {
                    Assert.That(RuntimeStateTestUtilities.DrainPendingActions(), Is.Zero);
                }
                Assert.That(replacement.Calls, Is.Zero);
                Assert.That(dispatcher.PendingActionCount, Is.Zero);
                Assert.That(recorder.ErrorContexts.Count, Is.EqualTo(1));
                Assert.That(recorder.ErrorContexts[0], Is.SameAs(retire ? null : _context));
                StringAssert.Contains("Structured queued", recorder.LastError);
            }
            finally
            {
                Debug.unityLogger.logHandler = recorder.Inner;
            }
        }

        private void VerifyRetainedCallbacks(bool rejectPost)
        {
            using UnityMainThreadDispatcher.AutoCreationScope scope =
                UnityMainThreadDispatcher.AutoCreationScope.Disabled();
            // The recording sink intentionally retains its last record. Isolate the callback.
            _capture.Dispose();
            Assert.That(
                WallstopStudiosLogger.Sink,
                Is.Null,
                "Checking retained messages requires an isolated test."
            );
            RecordingLogContext context = new() { Defer = true, RejectAfterAccepting = rejectPost };
            SynchronizationContext original = UnityMainThreadGuard.MainThreadContext;
            ErrorContextLogHandler recorder = new(Debug.unityLogger.logHandler);
            GameObject disabled = Track(new GameObject("DisabledContext"));
            disabled.DisableLogging();
            try
            {
                Capture(context);
                Debug.unityLogger.logHandler = recorder;
                WeakReference payload = null;
                WeakReference released = null;
                RunWorker(() =>
                {
                    object state = new object();
                    InvalidOperationException failure = new("Retained failure");
                    failure.Data["state"] = state;
                    payload = new WeakReference(state);
                    released = new WeakReference(new object());
                    WallstopStudiosLogger.LogErrorAlways($"Structured disabled", disabled);
                    WallstopStudiosLogger.LogErrorAlways($"Structured first");
                    WallstopStudiosLogger.LogErrorAlways($"Structured second", _context, failure);
                });

                Assert.That(context.Posts, Is.EqualTo(2));
                Assert.That(context.Pending, Is.Not.Null);
                if (!rejectPost)
                {
                    Assert.That(recorder.ErrorContexts, Is.Empty);
                    context.Pending();
                }
                Assert.That(recorder.ErrorContexts.Count, Is.EqualTo(2));
                Assert.That(recorder.ErrorContexts[0], Is.Null);
                Assert.That(recorder.ErrorContexts[1], Is.SameAs(rejectPost ? null : _context));
                StringAssert.Contains("Structured second", recorder.LastError);
                StringAssert.Contains("Retained failure", recorder.LastError);

                object root = new object();
                WeakReference rooted = new(root);
                for (int attempt = 0; attempt < 3; ++attempt)
                {
                    GC.Collect();
                    if (!released.IsAlive && !payload.IsAlive)
                    {
                        break;
                    }
                }
                Assert.IsTrue(rooted.IsAlive, "The rooted control must survive collection.");
                GC.KeepAlive(root);
                if (released.IsAlive)
                {
                    Assert.Ignore("The collector retained the unreferenced worker control.");
                }
                Assert.IsFalse(
                    payload.IsAlive,
                    "A retained callback must release the delivered exception data."
                );
                context.Pending();
                Assert.That(recorder.ErrorContexts.Count, Is.EqualTo(2));
            }
            finally
            {
                Debug.unityLogger.logHandler = recorder.Inner;
                Capture(original);
                disabled.EnableLogging();
            }
        }

        private void VerifyFallback(
            bool rejectAfterAccepting,
            FormattableString message = null,
            string expected = "Structured worker 42"
        )
        {
            using UnityMainThreadDispatcher.AutoCreationScope scope =
                UnityMainThreadDispatcher.AutoCreationScope.Disabled();
            _sink.Consume = false;
            RecordingLogContext context = new() { RejectAfterAccepting = rejectAfterAccepting };
            SynchronizationContext original = UnityMainThreadGuard.MainThreadContext;
            ErrorContextLogHandler recorder = new(Debug.unityLogger.logHandler);
            try
            {
                Capture(context);
                Debug.unityLogger.logHandler = recorder;
                if (rejectAfterAccepting)
                {
                    message = $"Structured worker {42} {_context}";
                }
                else
                {
                    message ??= $"Structured worker {42}";
                }
                RunWorker(() => _context.LogError(message));
                Assert.That(context.CallbackFailure, Is.Null);
                Assert.That(context.Posts, Is.EqualTo(1));
                Assert.That(_sink.Calls, Is.EqualTo(1));
                Assert.That(recorder.ErrorContexts.Count, Is.EqualTo(1));
                Assert.That(recorder.ErrorContexts[0], Is.Null);
                StringAssert.Contains(
                    "[WallstopMainThreadLogger:GameObject] " + expected,
                    recorder.LastError
                );
                if (rejectAfterAccepting)
                {
                    StringAssert.EndsWith("[GameObject]", recorder.LastError);
                    Assert.That(message.GetArgument(1), Is.SameAs(_context));
                    Assert.That(context.Pending, Is.Not.Null);
                    context.Pending();
                    Assert.That(recorder.ErrorContexts.Count, Is.EqualTo(1));
                }
            }
            finally
            {
                Debug.unityLogger.logHandler = recorder.Inner;
                Capture(original);
            }
        }
    }
}
