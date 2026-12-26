// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// Development-build branches are deliberate contract fixtures.
#pragma warning disable UAC0009

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Runtime.CompilerServices;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class UnityMainThreadDispatcherTests : CommonTestBase
    {
        private static IEnumerator WaitForNoLiveDispatchers(int maxFrames = 10)
        {
            for (int i = 0; i < maxFrames; ++i)
            {
                UnityMainThreadDispatcher[] dispatchers =
                    Resources.FindObjectsOfTypeAll<UnityMainThreadDispatcher>();
                if (dispatchers.Length == 0)
                {
                    yield break;
                }

                yield return null;
            }

            UnityMainThreadDispatcher[] remainingDispatchers =
                Resources.FindObjectsOfTypeAll<UnityMainThreadDispatcher>();
            Assert.AreEqual(
                0,
                remainingDispatchers.Length,
                $"Expected no live UnityMainThreadDispatcher objects after cleanup. {DescribeDispatchers(remainingDispatchers)}"
            );
        }

        private static CancellationToken CanceledWith(Task task)
        {
            try
            {
                task.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException canceled)
            {
                return canceled.CancellationToken;
            }

            return CancellationToken.None;
        }

        private static IEnumerable<CancellationCase> CancellationCases()
        {
            yield return new CancellationCase(
                name: "pre-canceled caller",
                passCallerToken: true,
                cancelCallerBeforeStart: true,
                cancelCallerAfterStart: false,
                cancelDelegate: false,
                cancelDelegateWithoutToken: false,
                expectsCallerToken: true,
                expectsDelegateToken: false
            );
            yield return new CancellationCase(
                name: "caller cancels running work",
                passCallerToken: true,
                cancelCallerBeforeStart: false,
                cancelCallerAfterStart: true,
                cancelDelegate: false,
                cancelDelegateWithoutToken: false,
                expectsCallerToken: true,
                expectsDelegateToken: false
            );
            yield return new CancellationCase(
                name: "delegate cancels with its own token",
                passCallerToken: true,
                cancelCallerBeforeStart: false,
                cancelCallerAfterStart: false,
                cancelDelegate: true,
                cancelDelegateWithoutToken: false,
                expectsCallerToken: false,
                expectsDelegateToken: true
            );
            yield return new CancellationCase(
                name: "delegate cancels with no token",
                passCallerToken: true,
                cancelCallerBeforeStart: false,
                cancelCallerAfterStart: false,
                cancelDelegate: false,
                cancelDelegateWithoutToken: true,
                expectsCallerToken: false,
                expectsDelegateToken: false
            );
            yield return new CancellationCase(
                name: "no caller token, delegate cancels with its own",
                passCallerToken: false,
                cancelCallerBeforeStart: false,
                cancelCallerAfterStart: false,
                cancelDelegate: true,
                cancelDelegateWithoutToken: false,
                expectsCallerToken: false,
                expectsDelegateToken: true
            );
        }

        private static string DescribeDispatchers(UnityMainThreadDispatcher[] dispatchers)
        {
            if (dispatchers == null || dispatchers.Length == 0)
            {
                return "No dispatchers found.";
            }

            string[] descriptions = new string[dispatchers.Length];
            for (int i = 0; i < dispatchers.Length; ++i)
            {
                UnityMainThreadDispatcher dispatcher = dispatchers[i];
                if (dispatcher == null)
                {
                    descriptions[i] = "null";
                    continue;
                }

                GameObject dispatcherObject = dispatcher.gameObject;
                string sceneName = dispatcherObject == null ? "null" : dispatcherObject.scene.name;
                descriptions[i] =
                    $"{dispatcher.name}#{dispatcher.GetUnityObjectId()} scene='{sceneName}' active={dispatcherObject != null && dispatcherObject.activeInHierarchy}";
            }

            return string.Join(", ", descriptions);
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            UnityMainThreadDispatcher.ClearInstance();
            if (!UnityMainThreadDispatcher.TryGetInstance(out UnityMainThreadDispatcher dispatcher))
            {
                dispatcher = UnityMainThreadDispatcher.Instance;
            }

            Track(dispatcher.gameObject);
        }

        [UnityTest]
        public IEnumerator RunOnMainThreadExecutesQueuedActions()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            bool executed = false;

            dispatcher.RunOnMainThread(() => executed = true);

            yield return null;
            yield return null;

            Assert.IsTrue(executed);
        }

        [UnityTest]
        public IEnumerator DrainPendingActionsForTestingExecutesQueuedActions()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            int executionCount = 0;

            dispatcher.RunOnMainThread(() => executionCount++);

            Assert.AreEqual(1, RuntimeStateTestUtilities.GetPendingActionCount());

            int remainingPendingActions = RuntimeStateTestUtilities.DrainPendingActions();

            Assert.AreEqual(0, remainingPendingActions);
            Assert.AreEqual(1, executionCount);

            yield return null;
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator OnlyOneInstanceAfterDuplicateCreation()
        {
            /*
                Loading build index 0 re-enters the runner backup scene and repeats tests. Creating a duplicate
                directly exercises the same singleton Start path without that pollution.
            */
            UnityMainThreadDispatcher canonical = UnityMainThreadDispatcher.Instance;
            Assert.IsTrue(
                canonical != null,
                "Expected an auto-created UnityMainThreadDispatcher instance."
            );
            yield return null;

            GameObject duplicate = Track(
                new GameObject($"{nameof(UnityMainThreadDispatcher)}-Duplicate")
            );
            duplicate.AddComponent<UnityMainThreadDispatcher>();

            // Deduplication runs in Start and destruction is deferred; wait for the live count to settle.
            Stopwatch timer = Stopwatch.StartNew();
            UnityMainThreadDispatcher[] dispatchers;
            do
            {
                yield return null;
                dispatchers = Resources.FindObjectsOfTypeAll<UnityMainThreadDispatcher>();
            } while (1 < dispatchers.Length && timer.Elapsed < TimeSpan.FromSeconds(2));

            Assert.LessOrEqual(
                dispatchers.Length,
                1,
                $"Expected 0 or 1 live UnityMainThreadDispatcher after duplicate creation, got {dispatchers.Length}. {DescribeDispatchers(dispatchers)}"
            );
        }

        [Test]
        public void AutoCreationScopeDisabledRestoresPreviousState()
        {
            UnityMainThreadDispatcherTestHelper.EnableAutoCreation();
            bool initialState = UnityMainThreadDispatcher.AutoCreationEnabled;

            using (
                UnityMainThreadDispatcher.AutoCreationScope scope =
                    UnityMainThreadDispatcher.AutoCreationScope.Disabled(
                        destroyExistingInstanceOnEnter: false,
                        destroyInstancesOnDispose: false
                    )
            )
            {
                Assert.IsFalse(UnityMainThreadDispatcher.AutoCreationEnabled);
            }

            Assert.AreEqual(initialState, UnityMainThreadDispatcher.AutoCreationEnabled);
        }

        [UnityTest]
        public IEnumerator AutoCreationScopeDestroysInstancesWhenConfigured()
        {
            UnityMainThreadDispatcherTestHelper.DestroyDispatcherIfExists(
                immediate: !Application.isPlaying
            );
            yield return WaitForNoLiveDispatchers();
            UnityMainThreadDispatcherTestHelper.EnableAutoCreation();

            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            Assert.IsTrue(dispatcher != null, "Dispatcher should be auto-created when enabled");
            Assert.IsTrue(UnityMainThreadDispatcher.HasInstance);

            using (
                UnityMainThreadDispatcher.AutoCreationScope scope =
                    UnityMainThreadDispatcher.AutoCreationScope.Disabled(
                        destroyExistingInstanceOnEnter: true,
                        destroyInstancesOnDispose: true,
                        destroyImmediate: !Application.isPlaying
                    )
            )
            {
                Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);
                Assert.IsFalse(UnityMainThreadDispatcher.AutoCreationEnabled);

                UnityMainThreadDispatcher.SetAutoCreationEnabled(true);
                dispatcher = UnityMainThreadDispatcher.Instance;
                Assert.IsTrue(dispatcher != null, "Dispatcher should be re-created inside scope");
                Assert.IsTrue(UnityMainThreadDispatcher.HasInstance);
            }

            yield return null;

            Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);
            Assert.IsTrue(UnityMainThreadDispatcher.AutoCreationEnabled);
        }

        [UnityTest]
        public IEnumerator InstanceDoesNotAutoCreateWhenDisabled()
        {
            UnityMainThreadDispatcherTestHelper.DestroyDispatcherIfExists(
                immediate: !Application.isPlaying
            );
            yield return WaitForNoLiveDispatchers();
            UnityMainThreadDispatcherTestHelper.EnableAutoCreation();

            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            Assert.IsTrue(dispatcher != null, "Dispatcher should be auto-created when enabled");
            Track(dispatcher.gameObject);

            using (
                UnityMainThreadDispatcher.AutoCreationScope scope =
                    UnityMainThreadDispatcher.AutoCreationScope.Disabled(
                        destroyExistingInstanceOnEnter: true,
                        destroyInstancesOnDispose: true,
                        destroyImmediate: !Application.isPlaying
                    )
            )
            {
                Assert.IsFalse(UnityMainThreadDispatcher.AutoCreationEnabled);
                Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);
                Assert.IsTrue(
                    UnityMainThreadDispatcher.Instance == null,
                    "Instance should be null when auto-creation is disabled"
                );
            }

            yield return WaitForNoLiveDispatchers();

            UnityMainThreadDispatcher recreated = UnityMainThreadDispatcher.Instance;
            Assert.IsTrue(recreated != null, "Dispatcher should be re-created after scope exits");
            Track(recreated.gameObject);

            yield return null;
        }

        [UnityTest]
        public IEnumerator AutoCreationScopeEnabledRestoresFlagAndCleansUp()
        {
            UnityMainThreadDispatcherTestHelper.DestroyDispatcherIfExists(
                immediate: !Application.isPlaying
            );
            yield return WaitForNoLiveDispatchers();
            UnityMainThreadDispatcher.SetAutoCreationEnabled(false);
            Assert.IsFalse(UnityMainThreadDispatcher.AutoCreationEnabled);
            Assert.IsTrue(
                UnityMainThreadDispatcher.Instance == null,
                "Instance should be null when auto-creation is disabled"
            );
            Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);

            using (
                UnityMainThreadDispatcher.AutoCreationScope scope =
                    UnityMainThreadDispatcher.AutoCreationScope.Enabled(
                        destroyExistingInstanceOnEnter: false,
                        destroyInstancesOnDispose: true,
                        destroyImmediate: !Application.isPlaying
                    )
            )
            {
                Assert.IsTrue(UnityMainThreadDispatcher.AutoCreationEnabled);
                UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
                Assert.IsTrue(
                    dispatcher != null,
                    "Dispatcher should be auto-created inside enabled scope"
                );
                Track(dispatcher.gameObject);
                Assert.IsTrue(UnityMainThreadDispatcher.HasInstance);
            }

            Assert.IsFalse(UnityMainThreadDispatcher.AutoCreationEnabled);
            Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);
            Assert.IsTrue(
                UnityMainThreadDispatcher.Instance == null,
                "Instance should be null after scope exits"
            );

            UnityMainThreadDispatcherTestHelper.EnableAutoCreation();

            yield return null;
        }

        [UnityTest]
        public IEnumerator DestroyExistingDispatcherUsesDestroy()
        {
            UnityMainThreadDispatcherTestHelper.DestroyDispatcherIfExists(
                immediate: !Application.isPlaying
            );
            yield return WaitForNoLiveDispatchers();
            UnityMainThreadDispatcherTestHelper.EnableAutoCreation();

            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            Assert.IsTrue(dispatcher != null, "Dispatcher should be auto-created");
            Track(dispatcher.gameObject);

            bool destroyed = UnityMainThreadDispatcher.DestroyExistingDispatcher(immediate: false);
            Assert.IsTrue(destroyed);

            yield return WaitForNoLiveDispatchers();

            Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);
            Assert.AreEqual(
                0,
                UnityObjectExtensions.FindObjectsOfTypeShim<UnityMainThreadDispatcher>(false).Length
            );
        }

        [UnityTest]
        public IEnumerator DestroyExistingDispatcherImmediateClearsInstanceWithoutErrors()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            Track(dispatcher.gameObject);

            bool destroyed = UnityMainThreadDispatcher.DestroyExistingDispatcher(immediate: true);

            Assert.IsTrue(destroyed);
            Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);

            yield return null;
            LogAssert.NoUnexpectedReceived();

            UnityMainThreadDispatcher.SetAutoCreationEnabled(true);
            UnityMainThreadDispatcher recreated = UnityMainThreadDispatcher.Instance;
            Track(recreated.gameObject);
        }

        [Test]
        public void DestroyExistingDispatcherReturnsFalseWhenMissing()
        {
            UnityMainThreadDispatcherTestHelper.DestroyDispatcherIfExists(immediate: true);

            bool destroyed = UnityMainThreadDispatcher.DestroyExistingDispatcher(immediate: true);

            Assert.IsFalse(destroyed);

            UnityMainThreadDispatcherTestHelper.EnableAutoCreation();
        }

        [UnityTest]
        public IEnumerator DestroyExistingDispatcherReturnsFalseWhenMissingDeferred()
        {
            UnityMainThreadDispatcherTestHelper.DestroyDispatcherIfExists(immediate: true);

            bool destroyed = UnityMainThreadDispatcher.DestroyExistingDispatcher(immediate: false);
            Assert.IsFalse(destroyed);

            yield break;
        }

        [UnityTest]
        public IEnumerator AutoCreationScopeReEnablesAutoCreationAndCleansUp()
        {
            UnityMainThreadDispatcherTestHelper.DestroyDispatcherIfExists(
                immediate: !Application.isPlaying
            );
            yield return WaitForNoLiveDispatchers();
            UnityMainThreadDispatcher.SetAutoCreationEnabled(true);
            Assert.IsTrue(UnityMainThreadDispatcher.AutoCreationEnabled);

            UnityMainThreadDispatcher.AutoCreationScope scope =
                RuntimeStateTestUtilities.CreateDispatcherScope(
                    destroyImmediate: !Application.isPlaying
                );
            Assert.IsTrue(scope != null, "Test scope should not be null");
            Assert.IsTrue(UnityMainThreadDispatcher.AutoCreationEnabled);

            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            Assert.IsTrue(dispatcher != null, "Dispatcher should be auto-created in test scope");
            Track(dispatcher.gameObject);
            Assert.IsTrue(UnityMainThreadDispatcher.HasInstance);

            scope.Dispose();

            Assert.IsTrue(UnityMainThreadDispatcher.AutoCreationEnabled);
            Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);

            yield return WaitForNoLiveDispatchers();
        }

        [UnityTest]
        [Timeout(20000)]
        public IEnumerator ActionThatQueuesItselfRunsOncePerFrame()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            List<int> frames = new();
            void Requeue()
            {
                frames.Add(Time.frameCount);
                if (frames.Count < 5)
                {
                    dispatcher.RunOnMainThread(Requeue);
                }
            }

            dispatcher.RunOnMainThread(Requeue);
            for (int i = 0; i < 20 && frames.Count < 5; ++i)
            {
                yield return null;
            }

            Assert.AreEqual(5, frames.Count);
            CollectionAssert.AllItemsAreUnique(frames);
            Assert.AreEqual(0, dispatcher.PendingActionCount);
        }

        [UnityTest]
        public IEnumerator ActionsQueuedByAnActionKeepTheirOrderInTheNextFrame()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            List<string> order = new();
            int firstFrame = 0;
            int nextFrame = 0;
            dispatcher.RunOnMainThread(() =>
            {
                firstFrame = Time.frameCount;
                order.Add("first");
                dispatcher.RunOnMainThread(() =>
                {
                    nextFrame = Time.frameCount;
                    order.Add("queued by first");
                });
                Assert.AreEqual(3, dispatcher.PendingActionCount);
            });
            dispatcher.RunOnMainThread(() =>
            {
                Assert.AreEqual(firstFrame, Time.frameCount);
                order.Add("second");
            });

            for (int i = 0; i < 10 && order.Count < 3; ++i)
            {
                yield return null;
            }

            CollectionAssert.AreEqual(new[] { "first", "second", "queued by first" }, order);
            Assert.Less(firstFrame, nextFrame);
        }

        [UnityTest]
        public IEnumerator RunOnMainThreadLogsExceptions()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            LogAssert.Expect(
                LogType.Error,
                new Regex(".*UnityMainThreadDispatcher action threw an exception.*")
            );

            dispatcher.RunOnMainThread(() =>
                throw new InvalidOperationException("Dispatcher test failure")
            );

            yield return null;
            yield return null;

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void RenamedPendingActionLimitReadsLegacyUnityJson()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            dispatcher.PendingActionLimit = 1;
            JsonUtility.FromJsonOverwrite("{\"maxPendingActions\":37}", dispatcher);
            Assert.That(dispatcher.PendingActionLimit, Is.EqualTo(37));
        }

        [UnityTest]
        public IEnumerator QueueOverflowDropsExcessActions()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            dispatcher.PendingActionLimit = 1;

            bool firstExecuted = false;
            bool secondExecuted = false;

            dispatcher.RunOnMainThread(() => firstExecuted = true);

            LogAssert.Expect(
                LogType.Warning,
                new Regex("UnityMainThreadDispatcher queue overflow.*")
            );
            dispatcher.RunOnMainThread(() => secondExecuted = true);

            yield return null;
            yield return null;

            Assert.IsTrue(firstExecuted);
            Assert.IsFalse(secondExecuted);
            Assert.AreEqual(0, dispatcher.PendingActionCount);
        }

        [UnityTest]
        public IEnumerator TryRunOnMainThreadReturnsFalseWhenQueueFull()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            dispatcher.PendingActionLimit = 1;

            dispatcher.RunOnMainThread(() => { });

            bool overflowActionExecuted = false;
            bool enqueued = dispatcher.TryRunOnMainThread(() => overflowActionExecuted = true);

            Assert.IsFalse(enqueued);
            Assert.IsFalse(overflowActionExecuted);

            yield return null;
            yield return null;

            Assert.AreEqual(0, dispatcher.PendingActionCount);
        }

        [UnityTest]
        public IEnumerator RunOnMainThreadNullThrows()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            Assert.Throws<ArgumentNullException>(() => dispatcher.RunOnMainThread(null));
            yield break;
        }

        [UnityTest]
        public IEnumerator TryRunOnMainThreadNullThrows()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            Assert.Throws<ArgumentNullException>(() => dispatcher.TryRunOnMainThread(null));
            yield break;
        }

        [UnityTest]
        public IEnumerator PendingActionLimitZeroIsUnbounded()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            dispatcher.PendingActionLimit = 0;

            bool executed = false;
            dispatcher.RunOnMainThread(() => executed = true);

            yield return null;
            yield return null;

            Assert.IsTrue(executed);
            Assert.AreEqual(0, dispatcher.PendingActionCount);
        }

        [UnityTest]
        public IEnumerator OverflowWarningThrottledPerFrame()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            dispatcher.PendingActionLimit = 1;

            dispatcher.RunOnMainThread(() => { });

            LogAssert.Expect(
                LogType.Warning,
                new Regex("UnityMainThreadDispatcher queue overflow.*")
            );
            dispatcher.RunOnMainThread(() => { });

            dispatcher.RunOnMainThread(() => { });

            yield return null;
            yield return null;

            LogAssert.Expect(
                LogType.Warning,
                new Regex("UnityMainThreadDispatcher queue overflow.*")
            );
            dispatcher.RunOnMainThread(() => { });
            dispatcher.RunOnMainThread(() => { });

            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator RunAsyncFuncThrowsSynchronous()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;

            Task task = dispatcher.RunAsync(() =>
                throw new InvalidOperationException("Sync throw")
            );

            while (!task.IsCompleted)
            {
                yield return null;
            }

            Assert.IsTrue(task.IsFaulted);
            Assert.IsInstanceOf<InvalidOperationException>(task.Exception?.GetBaseException());
        }

        [UnityTest]
        public IEnumerator RunAsyncFuncReturnsNull()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;

#pragma warning disable MA0022 // Deliberately returns null to verify the dispatcher rejects a null Task.
            Task task = dispatcher.RunAsync(token => null);
#pragma warning restore MA0022

            while (!task.IsCompleted)
            {
                yield return null;
            }

            Assert.IsTrue(task.IsFaulted);
            StringAssert.Contains(
                "expected the delegate to return a Task",
                task.Exception?.GetBaseException().Message
            );
        }

        [UnityTest]
        public IEnumerator InstanceAccessibleFromWorkerThreadAfterBootstrap()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;

            Exception backgroundException = null;
            UnityMainThreadDispatcher backgroundInstance = null;

            using (ManualResetEventSlim completed = new(false))
            {
                _ = Task.Run(() =>
                {
                    try
                    {
                        backgroundInstance = UnityMainThreadDispatcher.Instance;
                    }
                    catch (Exception ex)
                    {
                        backgroundException = ex;
                    }
                    finally
                    {
                        completed.Set();
                    }
                });

                while (!completed.IsSet)
                {
                    yield return null;
                }
            }

            Assert.IsTrue(
                backgroundException == null,
                "Background thread should not throw exception when accessing bootstrapped instance"
            );
            Assert.AreSame(dispatcher, backgroundInstance);
        }

        [UnityTest]
        public IEnumerator BackgroundThreadCanScheduleWorkAfterBootstrap()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;

            Exception backgroundException = null;
            bool executed = false;

            using (ManualResetEventSlim completed = new(false))
            {
                _ = Task.Run(() =>
                {
                    try
                    {
                        UnityMainThreadDispatcher.Instance.RunOnMainThread(() => executed = true);
                    }
                    catch (Exception ex)
                    {
                        backgroundException = ex;
                    }
                    finally
                    {
                        completed.Set();
                    }
                });

                while (!completed.IsSet)
                {
                    yield return null;
                }
            }

            yield return null;
            yield return null;

            Assert.IsTrue(
                backgroundException == null,
                "Background thread should not throw exception when scheduling work"
            );
            Assert.IsTrue(executed);
        }

        [UnityTest]
        public IEnumerator RunAsyncCancellationTokenHonorsCancellation()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;

            Task task = null;
            using (CancellationTokenSource cancellationTokenSource = new())
            {
                task = dispatcher.RunAsync(
                    async token =>
                    {
                        await Task.Delay(1, token);
                    },
                    cancellationTokenSource.Token
                );

                cancellationTokenSource.Cancel();

                while (!task.IsCompleted)
                {
                    yield return null;
                }
            }

            Assert.IsTrue(task.IsCanceled);
        }

        [UnityTest]
        public IEnumerator RunAsyncDelegateCompletesAfterAwait()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;

            bool awaited = false;

            Task task = dispatcher.RunAsync(async token =>
            {
                await Task.Yield();
                awaited = true;
            });

            while (!task.IsCompleted)
            {
                yield return null;
            }

            Assert.IsTrue(awaited);
            Assert.IsFalse(task.IsFaulted);
            Assert.IsFalse(task.IsCanceled);
        }

        [UnityTest]
        public IEnumerator BootstrapEnsuresInstanceExists()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;

            yield return null;

            Assert.IsTrue(UnityMainThreadDispatcher.HasInstance);
        }

        [UnityTest]
        public IEnumerator TryDispatchToMainThreadReturnsFalseWhenInstanceMissing()
        {
            UnityMainThreadDispatcher existing =
                UnityObjectExtensions.FindObjectOfTypeShim<UnityMainThreadDispatcher>();
            if (existing != null)
            {
                Track(existing.gameObject);
                UnityEngine.Object.Destroy(existing.gameObject);
                while (UnityMainThreadDispatcher.HasInstance)
                {
                    yield return null;
                }
            }

            bool executed = false;
            bool dispatched = UnityMainThreadDispatcher.TryDispatchToMainThread(() =>
                executed = true
            );

            Assert.IsFalse(dispatched);
            Assert.IsFalse(executed);
            Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);

            yield return null;
        }

        [UnityTest]
        public IEnumerator BackgroundThreadLoggingDoesNotRespawnDispatcher()
        {
            UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
            UnityEngine.Object.Destroy(dispatcher.gameObject); // UNH-SUPPRESS: Test verifies dispatcher respawn prevention
            yield return WaitForNoLiveDispatchers();

            GameObject loggerOwner = Track(new GameObject("LoggerOwner"));
            Exception backgroundException = null;

            using (ManualResetEventSlim completed = new(false))
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || DEBUG || ENABLE_UBERLOGGING || DEBUG_LOGGING
                LogAssert.Expect(LogType.Log, new Regex(".*Background log 1.*"));
#endif
                _ = Task.Run(() =>
                {
                    try
                    {
                        loggerOwner.LogDebug(
                            FormattableStringFactory.Create("Background log {0}", 1)
                        );
                    }
                    catch (Exception ex)
                    {
                        backgroundException = ex;
                    }
                    finally
                    {
                        completed.Set();
                    }
                });

                while (!completed.IsSet)
                {
                    yield return null;
                }
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || DEBUG || ENABLE_UBERLOGGING || DEBUG_LOGGING
            yield return null;
#endif

            Assert.IsTrue(
                backgroundException == null,
                "Background thread should not throw exception during cleanup test"
            );
            Assert.IsFalse(UnityMainThreadDispatcher.HasInstance);
            Assert.AreEqual(
                0,
                UnityObjectExtensions.FindObjectsOfTypeShim<UnityMainThreadDispatcher>(false).Length
            );
        }

        /// <summary>
        /// A canceled dispatcher task must name the token that actually canceled it. Reporting the
        /// caller's token whenever it merely <i>could</i> be canceled tells a caller racing its own
        /// timeout against an unrelated one that its timeout fired when it did not
        /// (<see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/641">#641</see>).
        /// </summary>
        [Test]
        public void RunAsyncReportsTheTokenThatCanceledTheWork()
        {
            foreach (CancellationCase testCase in CancellationCases())
            {
                UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
                using CancellationTokenSource callerSource = new();
                using CancellationTokenSource delegateSource = new();
                TaskCompletionSource<bool> delegateWork = new();

                if (testCase.cancelCallerBeforeStart)
                {
                    callerSource.Cancel();
                }

                if (testCase.cancelDelegate)
                {
                    delegateSource.Cancel();
                    delegateWork.TrySetCanceled(delegateSource.Token);
                }
                else if (testCase.cancelDelegateWithoutToken)
                {
                    delegateWork.TrySetCanceled();
                }

                Task task = dispatcher.RunAsync(
                    _ => delegateWork.Task,
                    testCase.passCallerToken ? callerSource.Token : CancellationToken.None
                );
                RuntimeStateTestUtilities.DrainPendingActions();

                if (testCase.cancelCallerAfterStart)
                {
                    callerSource.Cancel();
                }

                Assert.IsTrue(task.IsCanceled, testCase.name);

                CancellationToken expected =
                    testCase.expectsCallerToken ? callerSource.Token
                    : testCase.expectsDelegateToken ? delegateSource.Token
                    : CancellationToken.None;
                Assert.AreEqual(expected, CanceledWith(task), testCase.name);

                delegateWork.TrySetResult(true);
            }
        }

        private readonly struct CancellationCase
        {
            internal readonly string name;
            internal readonly bool passCallerToken;
            internal readonly bool cancelCallerBeforeStart;
            internal readonly bool cancelCallerAfterStart;
            internal readonly bool cancelDelegate;
            internal readonly bool cancelDelegateWithoutToken;
            internal readonly bool expectsCallerToken;
            internal readonly bool expectsDelegateToken;

            internal CancellationCase(
                string name,
                bool passCallerToken,
                bool cancelCallerBeforeStart,
                bool cancelCallerAfterStart,
                bool cancelDelegate,
                bool cancelDelegateWithoutToken,
                bool expectsCallerToken,
                bool expectsDelegateToken
            )
            {
                this.name = name;
                this.passCallerToken = passCallerToken;
                this.cancelCallerBeforeStart = cancelCallerBeforeStart;
                this.cancelCallerAfterStart = cancelCallerAfterStart;
                this.cancelDelegate = cancelDelegate;
                this.cancelDelegateWithoutToken = cancelDelegateWithoutToken;
                this.expectsCallerToken = expectsCallerToken;
                this.expectsDelegateToken = expectsDelegateToken;
            }
        }
    }
}
