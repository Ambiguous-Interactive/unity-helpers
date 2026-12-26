// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.TestTools.Constraints;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;
    using WallstopStudios.UnityHelpers.Utils;
    using Is = UnityEngine.TestTools.Constraints.Is;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class AsyncOperationExtensionsTests : CommonTestBase
    {
        private static Task StartAsTask(IEnumerator coroutine, bool useValueTask)
        {
            return useValueTask ? Await(coroutine.AsValueTask()) : coroutine.AsTask();
        }

        private static async Task Await(ValueTask task)
        {
            await task;
        }

        private static async Task AwaitOneAfterAnother(int count, List<string> order)
        {
            for (int index = 0; index < count; ++index)
            {
                await OuterCoroutine(order).AsValueTask();
                order.Add("awaited");
            }
        }

        private static void ReadResult(ValueTask task)
        {
            task.GetAwaiter().GetResult();
        }

        private static IEnumerator MixedWaits(MonoBehaviour owner, List<string> order)
        {
            yield return new WaitForSeconds(0.01f);
            order.Add("seconds");
            yield return new WaitForFixedUpdate();
            order.Add("fixed update");
            yield return null;
            order.Add("frame");
            yield return owner.StartCoroutine(EmptyCoroutine());
            order.Add("finished coroutine");
            yield return owner.StartCoroutine(InnerCoroutine(order));
            yield return OuterCoroutine(order);
            yield return new WaitForSeconds(0.01f);
            order.Add("seconds");
        }

        private static IEnumerator WaitForTask(Task task)
        {
            float started = Time.realtimeSinceStartup;
            while (!task.IsCompleted && Time.realtimeSinceStartup - started < 10f)
            {
                yield return null;
            }

            Assert.IsTrue(task.IsCompleted, "The task did not finish in 10 seconds.");
        }

        private static IEnumerator WaitCoroutine(object wait, Action onEnd)
        {
            yield return wait;
            onEnd?.Invoke();
        }

        private static IEnumerator CleanUpCoroutine(object wait, List<string> order)
        {
            try
            {
                yield return wait;
                order.Add("end");
            }
            finally
            {
                order.Add("cleanup");
            }
        }

        private static IEnumerator EmptyCoroutine()
        {
            yield break;
        }

        private static IEnumerator OuterCoroutine(List<string> order)
        {
            order.Add("outer start");
            yield return InnerCoroutine(order);
            order.Add("outer end");
        }

        private static IEnumerator InnerCoroutine(List<string> order)
        {
            order.Add("inner start");
            yield return null;
            yield return new WaitForSecondsRealtime(0.05f);
            order.Add("inner end");
        }

        private static IEnumerator FailingOuterCoroutine(Exception failure, List<string> order)
        {
            yield return CleanUpCoroutine(FailingInnerCoroutine(failure), order);
            order.Add("outer end");
        }

        private static IEnumerator FailingInnerCoroutine(Exception failure)
        {
            yield return null;
            throw failure;
        }

        [TestCase(false, false, false)]
        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        [TestCase(true, true, true)]
        public void CoroutineConsumesValueTaskSourceAndRetiresSlotExactlyOnce(
            bool useGeneric,
            bool provideCallback,
            bool initiallyComplete
        )
        {
            CountingValueTaskSource<int> source = new();
            int callbackCount = 0;
            Action<int> callback = provideCallback
                ? result =>
                {
                    Assert.AreEqual(7, result);
                    Assert.IsFalse(source.OwnsSlot);
                    Assert.AreEqual(1, source.GetResultCount);
                    ++callbackCount;
                }
                : null;
            if (initiallyComplete)
            {
                source.Complete(7);
            }
            IEnumerator coroutine = useGeneric
                ? source.Task.AsCoroutine(callback)
                : source.VoidTask.AsCoroutine();
            Assert.AreEqual(0, source.GetResultCount);
            Assert.IsTrue(source.OwnsSlot);
            Assert.AreEqual(0, callbackCount);
            if (!initiallyComplete)
            {
                Assert.IsTrue(coroutine.MoveNext());
                Assert.IsTrue(coroutine.Current == null);
                Assert.AreEqual(0, source.GetResultCount);
                Assert.IsTrue(source.OwnsSlot);
                source.Complete(7);
                Assert.AreEqual(0, callbackCount);
            }
            Assert.IsFalse(coroutine.MoveNext());
            Assert.IsFalse(coroutine.MoveNext());
            Assert.AreEqual(1, source.GetResultCount);
            Assert.IsFalse(source.OwnsSlot);
            Assert.AreEqual(initiallyComplete ? 0 : 1, source.OnCompletedCount);
            Assert.AreEqual(provideCallback ? 1 : 0, callbackCount);
        }

        [TestCase(false, false, false, false)]
        [TestCase(false, false, false, true)]
        [TestCase(false, false, true, false)]
        [TestCase(false, false, true, true)]
        [TestCase(true, false, false, false)]
        [TestCase(true, false, false, true)]
        [TestCase(true, false, true, false)]
        [TestCase(true, false, true, true)]
        [TestCase(true, true, false, false)]
        [TestCase(true, true, false, true)]
        [TestCase(true, true, true, false)]
        [TestCase(true, true, true, true)]
        public void CoroutineRetiresValueTaskSourceAfterFaultOrCancellation(
            bool useGeneric,
            bool provideCallback,
            bool initiallyComplete,
            bool canceled
        )
        {
            CountingValueTaskSource<int> source = new();
            Exception failure = canceled
                ? new OperationCanceledException(
                    nameof(CoroutineRetiresValueTaskSourceAfterFaultOrCancellation)
                )
                : new InvalidOperationException(
                    nameof(CoroutineRetiresValueTaskSourceAfterFaultOrCancellation)
                );
            int callbackCount = 0;
            Action<int> callback = provideCallback ? _ => ++callbackCount : null;
            if (initiallyComplete)
            {
                source.CompleteException(failure);
            }
            IEnumerator coroutine = useGeneric
                ? source.Task.AsCoroutine(callback)
                : source.VoidTask.AsCoroutine();
            Assert.AreEqual(0, source.GetResultCount);
            Assert.IsTrue(source.OwnsSlot);
            if (!initiallyComplete)
            {
                Assert.IsTrue(coroutine.MoveNext());
                Assert.AreEqual(0, source.GetResultCount);
                Assert.IsTrue(source.OwnsSlot);
                source.CompleteException(failure);
            }
            if (canceled && initiallyComplete)
            {
                OperationCanceledException thrown = Assert.Throws<OperationCanceledException>(() =>
                    coroutine.MoveNext()
                );
                Assert.AreSame(failure, thrown);
            }
            else if (canceled && (!useGeneric || !provideCallback))
            {
                Assert.IsFalse(coroutine.MoveNext());
            }
            else
            {
                AggregateException thrown = Assert.Throws<AggregateException>(() =>
                    coroutine.MoveNext()
                );
                Assert.AreEqual(1, thrown.InnerExceptions.Count);
                if (canceled)
                {
                    Assert.IsInstanceOf<OperationCanceledException>(thrown.InnerExceptions[0]);
                }
                else
                {
                    Assert.AreSame(failure, thrown.InnerExceptions[0]);
                }
            }
            Assert.IsFalse(coroutine.MoveNext());
            Assert.AreEqual(1, source.GetResultCount);
            Assert.IsFalse(source.OwnsSlot);
            Assert.AreEqual(initiallyComplete ? 0 : 1, source.OnCompletedCount);
            Assert.AreEqual(0, callbackCount);
        }

        [Test]
        public void CoroutineRetiresValueTaskSourceBeforeThrowingCallback(
            [Values(false, true)] bool initiallyComplete
        )
        {
            CountingValueTaskSource<int> source = new();
            int callbackCount = 0;
            InvalidOperationException failure = new(
                nameof(CoroutineRetiresValueTaskSourceBeforeThrowingCallback)
            );
            if (initiallyComplete)
            {
                source.Complete(7);
            }
            IEnumerator coroutine = source.Task.AsCoroutine(result =>
            {
                Assert.AreEqual(7, result);
                Assert.IsFalse(source.OwnsSlot);
                Assert.AreEqual(1, source.GetResultCount);
                ++callbackCount;
                throw failure;
            });
            if (!initiallyComplete)
            {
                Assert.IsTrue(coroutine.MoveNext());
                source.Complete(7);
            }
            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() => coroutine.MoveNext())
            );
            Assert.IsFalse(coroutine.MoveNext());
            Assert.AreEqual(1, source.GetResultCount);
            Assert.IsFalse(source.OwnsSlot);
            Assert.AreEqual(initiallyComplete ? 0 : 1, source.OnCompletedCount);
            Assert.AreEqual(1, callbackCount);
        }

        [Test]
        public void TupleCoroutineConsumesValueTaskSourceExactlyOnce(
            [Values(false, true)] bool useTriple,
            [Values(false, true)] bool provideCallback,
            [Values(false, true)] bool initiallyComplete
        )
        {
            CountingValueTaskSource<(int, string)> pair = new();
            CountingValueTaskSource<(int, string, bool)> triple = new();
            int callbackCount = 0;
            Action<int, string> pairCallback = provideCallback
                ? (number, text) =>
                {
                    Assert.AreEqual(7, number);
                    Assert.AreEqual("seven", text);
                    ++callbackCount;
                }
                : null;
            Action<int, string, bool> tripleCallback = provideCallback
                ? (number, text, flag) =>
                {
                    Assert.AreEqual(7, number);
                    Assert.AreEqual("seven", text);
                    Assert.IsTrue(flag);
                    ++callbackCount;
                }
                : null;
            if (initiallyComplete)
            {
                pair.Complete((7, "seven"));
                triple.Complete((7, "seven", true));
            }
            IEnumerator coroutine = useTriple
                ? triple.Task.AsCoroutine<int, string, bool>(tripleCallback)
                : pair.Task.AsCoroutine<int, string>(pairCallback);
            Assert.AreEqual(0, pair.GetResultCount + triple.GetResultCount);
            Assert.AreEqual(0, callbackCount);
            if (!initiallyComplete)
            {
                Assert.IsTrue(coroutine.MoveNext());
                Assert.AreEqual(0, pair.GetResultCount + triple.GetResultCount);
                pair.Complete((7, "seven"));
                triple.Complete((7, "seven", true));
                Assert.AreEqual(0, callbackCount);
            }
            Assert.IsFalse(coroutine.MoveNext());
            Assert.IsFalse(coroutine.MoveNext());
            Assert.AreEqual(provideCallback ? 1 : 0, callbackCount);
            Assert.AreEqual(useTriple ? 0 : 1, pair.GetResultCount);
            Assert.AreEqual(useTriple ? 1 : 0, triple.GetResultCount);
            Assert.AreEqual(!initiallyComplete && !useTriple ? 1 : 0, pair.OnCompletedCount);
            Assert.AreEqual(!initiallyComplete && useTriple ? 1 : 0, triple.OnCompletedCount);
        }

        [Test]
        public void TupleCoroutineDefersCallbackAndCompletesOnce(
            [Values(false, true)] bool useValueTask,
            [Values(false, true)] bool useTriple,
            [Values(false, true)] bool provideCallback,
            [Values(false, true)] bool initiallyComplete
        )
        {
            TaskCompletionSource<(int, string)> pair = new();
            TaskCompletionSource<(int, string, bool)> triple = new();
            int callbackCount = 0;
            Action<int, string, bool> callback = provideCallback
                ? (number, text, flag) =>
                {
                    Assert.AreEqual(7, number);
                    Assert.AreEqual("seven", text);
                    Assert.IsTrue(flag);
                    ++callbackCount;
                }
                : null;
            if (initiallyComplete)
            {
                pair.SetResult((7, "seven"));
                triple.SetResult((7, "seven", true));
            }
            IEnumerator coroutine = CreateTupleCoroutine(
                useValueTask,
                useTriple,
                pair.Task,
                triple.Task,
                callback
            );
            Assert.AreEqual(0, callbackCount);
            if (!initiallyComplete)
            {
                Assert.IsTrue(coroutine.MoveNext());
                Assert.IsTrue(coroutine.Current == null);
                Assert.AreEqual(0, callbackCount);
                pair.SetResult((7, "seven"));
                triple.SetResult((7, "seven", true));
            }
            Assert.IsFalse(coroutine.MoveNext());
            Assert.AreEqual(provideCallback ? 1 : 0, callbackCount);
            Assert.IsFalse(coroutine.MoveNext());
            Assert.AreEqual(provideCallback ? 1 : 0, callbackCount);
        }

        [Test]
        public void TupleCoroutinePropagatesFailureWithoutInvokingCallback(
            [Values(false, true)] bool useValueTask,
            [Values(false, true)] bool useTriple,
            [Values(false, true)] bool provideCallback,
            [Values(false, true)] bool initiallyComplete,
            [Values(false, true)] bool canceled
        )
        {
            TaskCompletionSource<(int, string)> pair = new();
            TaskCompletionSource<(int, string, bool)> triple = new();
            InvalidOperationException failure = new(
                nameof(TupleCoroutinePropagatesFailureWithoutInvokingCallback)
            );
            int callbackCount = 0;
            Action<int, string, bool> callback = provideCallback
                ? (_, _, _) => ++callbackCount
                : null;
            if (initiallyComplete)
            {
                CompleteTupleFailure(pair, triple, canceled, failure);
            }
            IEnumerator coroutine = CreateTupleCoroutine(
                useValueTask,
                useTriple,
                pair.Task,
                triple.Task,
                callback
            );
            if (!initiallyComplete)
            {
                Assert.IsTrue(coroutine.MoveNext());
                Assert.IsTrue(coroutine.Current == null);
                CompleteTupleFailure(pair, triple, canceled, failure);
            }
            if (useValueTask && initiallyComplete && canceled)
            {
                Assert.Throws<TaskCanceledException>(() => coroutine.MoveNext());
            }
            else
            {
                AggregateException thrown = Assert.Throws<AggregateException>(() =>
                    coroutine.MoveNext()
                );
                Assert.AreEqual(1, thrown.InnerExceptions.Count);
                if (canceled)
                {
                    Assert.IsInstanceOf<TaskCanceledException>(thrown.InnerExceptions[0]);
                }
                else
                {
                    Assert.AreSame(failure, thrown.InnerExceptions[0]);
                }
            }
            Assert.AreEqual(0, callbackCount);
        }

        [Test]
        public void WithContinuationOnValueTaskExecutesAction()
        {
            bool invoked = false;
            new ValueTask()
                .WithContinuation(() => invoked = true)
                .ConfigureAwait(false)
                .GetAwaiter()
                .GetResult();
            Assert.IsTrue(invoked);
        }

        [Test]
        public void WithContinuationOnValueTaskWithNullActionDoesNotThrow()
        {
            Assert.DoesNotThrow(() =>
            {
                new ValueTask()
                    .WithContinuation(null)
                    .ConfigureAwait(false)
                    .GetAwaiter()
                    .GetResult();
            });
        }

        [Test]
        public void WithContinuationOnValueTaskWithResultTransformsValue()
        {
            ValueTask<int> valueTask = new(5);
            int result = valueTask
                .WithContinuation(v => v * 2)
                .ConfigureAwait(false)
                .GetAwaiter()
                .GetResult();
            Assert.AreEqual(10, result);
        }

        [Test]
        public void WithContinuationOnValueTaskWithResultPassesValueToAction()
        {
            ValueTask<int> valueTask = new(7);
            int observed = 0;
            valueTask
                .WithContinuation(v => observed = v)
                .ConfigureAwait(false)
                .GetAwaiter()
                .GetResult();
            Assert.AreEqual(7, observed);
        }

        [Test]
        public void WithContinuationOnValueTaskWithResultAndNullActionDoesNotThrow()
        {
            ValueTask<int> valueTask = new(42);
            Assert.DoesNotThrow(() =>
            {
                valueTask
                    .WithContinuation((Action<int>)null)
                    .ConfigureAwait(false)
                    .GetAwaiter()
                    .GetResult();
            });
        }

        [UnityTest]
        public IEnumerator AsTaskCompletesWhenOperationIsDone()
        {
            return AsTaskCompletesWhenOperationIsDoneAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator AsTaskReturnsImmediatelyWhenAlreadyDone()
        {
            return AsTaskReturnsImmediatelyWhenAlreadyDoneAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator AsValueTaskCompletesWhenOperationIsDone()
        {
            return AsValueTaskCompletesWhenOperationIsDoneAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator AsValueTaskReturnsImmediatelyWhenAlreadyDone()
        {
            return AsValueTaskReturnsImmediatelyWhenAlreadyDoneAsync().AsCoroutine();
        }

#if !UNITY_2023_1_OR_NEWER

        private static async Task GetAwaiterReturnsValidAwaiterAsync()
        {
            AsyncOperation operation = CreateAsyncOperation();
            AsyncOperationExtensions.AsyncOperationAwaiter awaiter = operation.GetAwaiter();

            while (!operation.isDone)
            {
                await Task.Yield();
            }

            Assert.IsTrue(awaiter.IsCompleted);
        }

        [Test]
        public void GetAwaiterThrowsOnNullOperation()
        {
            AsyncOperation nullOp = null;
            Assert.Throws<ArgumentNullException>(() =>
            {
                nullOp.GetAwaiter();
            });
        }

        [UnityTest]
        public IEnumerator GetAwaiterReturnsValidAwaiter()
        {
            return GetAwaiterReturnsValidAwaiterAsync().AsCoroutine();
        }
#endif

        private static IEnumerator CreateTupleCoroutine(
            bool useValueTask,
            bool useTriple,
            Task<(int, string)> pair,
            Task<(int, string, bool)> triple,
            Action<int, string, bool> callback
        )
        {
            if (useTriple)
            {
                return useValueTask
                    ? new ValueTask<(int, string, bool)>(triple).AsCoroutine<int, string, bool>(
                        callback
                    )
                    : triple.AsCoroutine<int, string, bool>(callback);
            }
            Action<int, string> pairCallback =
                callback == null ? null : (number, text) => callback(number, text, true);
            return useValueTask
                ? new ValueTask<(int, string)>(pair).AsCoroutine<int, string>(pairCallback)
                : pair.AsCoroutine<int, string>(pairCallback);
        }

        private static void CompleteTupleFailure(
            TaskCompletionSource<(int, string)> pair,
            TaskCompletionSource<(int, string, bool)> triple,
            bool canceled,
            Exception failure
        )
        {
            if (canceled)
            {
                pair.SetCanceled();
                triple.SetCanceled();
            }
            else
            {
                pair.SetException(failure);
                triple.SetException(failure);
            }
        }

        private static IEnumerator TestCoroutine(Action onComplete)
        {
            for (int i = 0; i < 3; ++i)
            {
                yield return null;
            }
            onComplete?.Invoke();
        }

        private static IEnumerator ComplexTestCoroutine(Action<int> onComplete)
        {
            int count = 0;
            for (int i = 0; i < 5; ++i)
            {
                ++count;
                yield return null;
            }
            onComplete?.Invoke(count);
        }

        private static async Task CreateDelayedTask(Action onComplete)
        {
            // Use Task.Yield instead of Task.Delay to avoid threading issues
            for (int i = 0; i < 3; ++i)
            {
                await Task.Yield();
            }
            onComplete?.Invoke();
        }

        private static async Task<T> CreateDelayedTask<T>(Func<T> factory)
        {
            // Use Task.Yield instead of Task.Delay to avoid threading issues
            for (int i = 0; i < 3; ++i)
            {
                await Task.Yield();
            }
            return factory();
        }

        private static Task CreateFaultedTask()
        {
            TaskCompletionSource<bool> tcs = new();
            tcs.SetException(new InvalidOperationException("Test exception"));
            return tcs.Task;
        }

        private static Task<T> CreateFaultedTask<T>()
        {
            TaskCompletionSource<T> tcs = new();
            tcs.SetException(new InvalidOperationException("Test exception"));
            return tcs.Task;
        }

        private static AsyncOperation CreateAsyncOperation()
        {
            return Resources.LoadAsync<Texture2D>("NonExistentResource");
        }

        private static AsyncOperation CreateCompletedAsyncOperation()
        {
            AsyncOperation operation = Resources.LoadAsync<Texture2D>("NonExistentResource");
            /*
                This synchronous fixture assumes a missing-resource load completes before use; a delayed
                platform needs the yielding helper.
            */
            return operation;
        }

        private static async Task IEnumeratorAsValueTaskCompletesSuccessfullyAsync()
        {
            bool completed = false;
            IEnumerator testCoroutine = TestCoroutine(() => completed = true);

            await testCoroutine.AsValueTask();

            Assert.IsTrue(completed);
        }

        private static async Task IEnumeratorAsValueTaskThrowsOnNullAsync()
        {
            IEnumerator nullCoroutine = null;
            try
            {
                await nullCoroutine.AsValueTask();
                Assert.Fail("Expected ArgumentNullException");
            }
            catch (ArgumentNullException) { }
            catch (AggregateException e)
            {
                Assert.IsTrue(
                    e.Flatten().InnerExceptions.Any(inner => inner is ArgumentNullException),
                    e.ToString()
                );
            }
        }

        private static async Task IEnumeratorAsTaskCompletesSuccessfullyAsync()
        {
            bool completed = false;
            IEnumerator testCoroutine = TestCoroutine(() => completed = true);

            await testCoroutine.AsTask();

            Assert.IsTrue(completed);
        }

        private static async Task IEnumeratorAsTaskThrowsOnNullAsync()
        {
            IEnumerator nullCoroutine = null;
            try
            {
                await nullCoroutine.AsTask();
                Assert.Fail("Expected ArgumentNullException");
            }
            catch (ArgumentNullException) { }
            catch (AggregateException e)
            {
                Assert.IsTrue(
                    e.Flatten().InnerExceptions.Any(inner => inner is ArgumentNullException),
                    e.ToString()
                );
            }
        }

        private static async Task AsyncOperationAwaiterResumesAnOperationThatIsAlreadyDoneAsync()
        {
            AsyncOperation operation = CreateAsyncOperation();
            while (!operation.isDone)
            {
                await Task.Yield();
            }

            Assert.IsTrue(operation.isDone, "The probe must have had a finished operation.");

            AsyncOperationExtensions.AsyncOperationAwaiter awaiter = new(operation);
            bool continuationInvoked = false;
            awaiter.OnCompleted(() => continuationInvoked = true);

            Assert.IsTrue(
                continuationInvoked,
                "Subscribing to a finished operation resumes the await on the calling stack."
            );
        }

        private static async Task AsyncOperationAwaiterOnCompletedInvokesContinuationAsync()
        {
            AsyncOperation operation = CreateAsyncOperation();
            AsyncOperationExtensions.AsyncOperationAwaiter awaiter = new(operation);

            bool continuationInvoked = false;
            awaiter.OnCompleted(() => continuationInvoked = true);

            while (!operation.isDone)
            {
                await Task.Yield();
            }

            // Give it a frame to invoke the continuation
            await Task.Yield();

            Assert.IsTrue(continuationInvoked);
        }

        // Multiple awaiters expose the old dictionary overwrite that retained only the last continuation.
        private static async Task AsyncOperationAwaiterOnCompletedInvokesEveryContinuationAsync(
            int continuationCount
        )
        {
            AsyncOperation operation = CreateAsyncOperation();
            AsyncOperationExtensions.AsyncOperationAwaiter awaiter = new(operation);

            int[] invocations = new int[continuationCount];
            for (int index = 0; index < continuationCount; ++index)
            {
                int captured = index;
                awaiter.OnCompleted(() => invocations[captured]++);
            }

            while (!operation.isDone)
            {
                await Task.Yield();
            }

            await Task.Yield();

            for (int index = 0; index < continuationCount; ++index)
            {
                Assert.AreEqual(
                    1,
                    invocations[index],
                    $"Continuation {index} of {continuationCount} ran {invocations[index]} time(s)."
                );
            }
        }

        private static async Task AsyncOperationAwaiterIsCompletedReturnsTrueWhenDoneAsync()
        {
            AsyncOperation operation = CreateAsyncOperation();
            AsyncOperationExtensions.AsyncOperationAwaiter awaiter = new(operation);

            Assert.IsFalse(awaiter.IsCompleted);

            while (!operation.isDone)
            {
                await Task.Yield();
            }

            Assert.IsTrue(awaiter.IsCompleted);
        }

        private static async Task AsValueTaskReturnsImmediatelyWhenAlreadyDoneAsync()
        {
            AsyncOperation operation = CreateCompletedAsyncOperation();
            await operation.AsValueTask();
            Assert.IsTrue(operation.isDone);
        }

        private static async Task AsTaskCompletesWhenOperationIsDoneAsync()
        {
            AsyncOperation operation = CreateAsyncOperation();
            Task task = operation.AsTask();

            while (!operation.isDone)
            {
                await Task.Yield();
            }

            await task;
            Assert.IsTrue(operation.isDone);
        }

        private static async Task AsTaskReturnsImmediatelyWhenAlreadyDoneAsync()
        {
            AsyncOperation operation = CreateAsyncOperation();
            while (!operation.isDone)
            {
                await Task.Yield();
            }

            await operation.AsTask();
            Assert.IsTrue(operation.isDone);
        }

        private static async Task AsValueTaskCompletesWhenOperationIsDoneAsync()
        {
            AsyncOperation operation = CreateAsyncOperation();
            ValueTask task = operation.AsValueTask();

            while (!operation.isDone)
            {
                await Task.Yield();
            }

            await task;
            Assert.IsTrue(operation.isDone);
        }

        [UnityTest]
        public IEnumerator AsyncOperationAwaiterIsCompletedReturnsTrueWhenDone()
        {
            return AsyncOperationAwaiterIsCompletedReturnsTrueWhenDoneAsync().AsCoroutine();
        }

        [Test]
        public void AsyncOperationAwaiterConstructorThrowsOnNull()
        {
            Assert.Throws<ArgumentNullException>(() =>
            {
                new AsyncOperationExtensions.AsyncOperationAwaiter(null);
            });
        }

        [UnityTest]
        public IEnumerator AsyncOperationAwaiterOnCompletedInvokesContinuation()
        {
            return AsyncOperationAwaiterOnCompletedInvokesContinuationAsync().AsCoroutine();
        }

        /// <summary>
        /// The awaiter subscribes only after IsCompleted has read false, so an operation that
        /// finishes in that window is handed to a handler that arrives late. Unity invokes such a
        /// handler synchronously inside the +=, which is what keeps the await from stranding -- but
        /// only because the continuation is registered before the subscription.
        /// </summary>
        [UnityTest]
        public IEnumerator AsyncOperationAwaiterResumesAnOperationThatIsAlreadyDone()
        {
            return AsyncOperationAwaiterResumesAnOperationThatIsAlreadyDoneAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator AsyncOperationAwaiterOnCompletedInvokesEveryContinuation(
            [Values(2, 3, 8)] int continuationCount
        )
        {
            return AsyncOperationAwaiterOnCompletedInvokesEveryContinuationAsync(continuationCount)
                .AsCoroutine();
        }

        [Test]
        public void AsyncOperationAwaiterGetResultDoesNotThrow()
        {
            AsyncOperation operation = CreateCompletedAsyncOperation();
            AsyncOperationExtensions.AsyncOperationAwaiter awaiter = new(operation);

            Assert.DoesNotThrow(() => awaiter.GetResult());
        }

        [UnityTest]
        public IEnumerator TaskAsCoroutineCompletesSuccessfully()
        {
            bool completed = false;
            Task task = CreateDelayedTask(() => completed = true);

            yield return task.AsCoroutine();

            Assert.IsTrue(completed);
        }

        [UnityTest]
        public IEnumerator TaskAsCoroutineHandlesCompletedTask()
        {
            Task task = Task.CompletedTask;
            yield return task.AsCoroutine();
            Assert.Pass();
        }

        [UnityTest]
        public IEnumerator TaskAsCoroutineThrowsOnFaultedTask()
        {
            Task task = CreateFaultedTask();

            bool exceptionThrown = false;
            IEnumerator coroutine = task.AsCoroutine();

            while (true)
            {
                try
                {
                    if (!coroutine.MoveNext())
                    {
                        break;
                    }
                }
                catch (InvalidOperationException)
                {
                    exceptionThrown = true;
                    break;
                }
                catch (AggregateException e)
                {
                    exceptionThrown = e.Flatten()
                        .InnerExceptions.Any(inner => inner is InvalidOperationException);
                    break;
                }
                yield return null;
            }

            Assert.IsTrue(exceptionThrown);
        }

        [UnityTest]
        public IEnumerator TaskWithResultAsCoroutineCompletesSuccessfully()
        {
            Task<int> task = CreateDelayedTask(() => 42);

            int result = 0;
            yield return task.AsCoroutine(r => result = r);

            Assert.AreEqual(42, result);
        }

        [UnityTest]
        public IEnumerator TaskWithResultAsCoroutineWorksWithoutCallback()
        {
            Task<string> task = CreateDelayedTask(() => "test");

            yield return task.AsCoroutine();

            Assert.AreEqual("test", task.Result);
        }

        [UnityTest]
        public IEnumerator TaskWithResultAsCoroutineHandlesCompletedTask()
        {
            Task<int> task = Task.FromResult(999);
            int result = 0;
            yield return task.AsCoroutine(r => result = r);
            Assert.AreEqual(999, result);
        }

        [UnityTest]
        public IEnumerator TaskWithResultAsCoroutineThrowsOnFaultedTask()
        {
            Task<int> task = CreateFaultedTask<int>();

            bool exceptionThrown = false;
            IEnumerator coroutine = task.AsCoroutine();

            while (true)
            {
                try
                {
                    if (!coroutine.MoveNext())
                    {
                        break;
                    }
                }
                catch (InvalidOperationException)
                {
                    exceptionThrown = true;
                    break;
                }
                catch (AggregateException e)
                {
                    exceptionThrown = e.Flatten()
                        .InnerExceptions.Any(inner => inner is InvalidOperationException);
                    break;
                }
                yield return null;
            }

            Assert.IsTrue(exceptionThrown);
        }

        [UnityTest]
        public IEnumerator TaskTupleAsCoroutineCompletesSuccessfully()
        {
            Task<(int, string)> task = CreateDelayedTask(() => (7, "lucky"));

            int first = 0;
            string second = null;
            yield return task.AsCoroutine(
                (value, label) =>
                {
                    first = value;
                    second = label;
                }
            );

            Assert.AreEqual(7, first);
            Assert.AreEqual("lucky", second);
        }

        [UnityTest]
        public IEnumerator TaskTupleAsCoroutineWorksWithoutCallback()
        {
            Task<(int, string)> task = CreateDelayedTask(() => (5, "five"));

            yield return task.AsCoroutine();

            Assert.AreEqual((5, "five"), task.Result);
        }

        [UnityTest]
        public IEnumerator TaskTupleAsCoroutineThrowsOnFaultedTask()
        {
            Task<(int, string)> task = CreateFaultedTask<(int, string)>();

            bool exceptionThrown = false;
            IEnumerator coroutine = task.AsCoroutine((_, _) => { });

            while (true)
            {
                try
                {
                    if (!coroutine.MoveNext())
                    {
                        break;
                    }
                }
                catch (InvalidOperationException)
                {
                    exceptionThrown = true;
                    break;
                }
                catch (AggregateException e)
                {
                    exceptionThrown = e.Flatten()
                        .InnerExceptions.Any(inner => inner is InvalidOperationException);
                    break;
                }
                yield return null;
            }

            Assert.IsTrue(exceptionThrown);
        }

        [UnityTest]
        public IEnumerator TaskTripleAsCoroutineCompletesSuccessfully()
        {
            Task<(int, string, bool)> task = CreateDelayedTask(() => (1, "one", true));

            int first = 0;
            string second = null;
            bool third = false;
            yield return task.AsCoroutine(
                (value, label, flag) =>
                {
                    first = value;
                    second = label;
                    third = flag;
                }
            );

            Assert.AreEqual(1, first);
            Assert.AreEqual("one", second);
            Assert.IsTrue(third);
        }

        [UnityTest]
        public IEnumerator ValueTaskAsCoroutineCompletesSuccessfully()
        {
            bool completed = false;
            ValueTask task = new(CreateDelayedTask(() => completed = true));

            yield return task.AsCoroutine();

            Assert.IsTrue(completed);
        }

        [UnityTest]
        public IEnumerator ValueTaskAsCoroutineCompletesImmediatelyWhenAlreadyDone()
        {
            ValueTask task = new();
            yield return task.AsCoroutine();

            Assert.Pass();
        }

        [UnityTest]
        public IEnumerator ValueTaskAsCoroutineThrowsOnFaultedTask()
        {
            ValueTask task = new(CreateFaultedTask());

            bool exceptionThrown = false;
            IEnumerator coroutine = task.AsCoroutine();

            while (true)
            {
                try
                {
                    if (!coroutine.MoveNext())
                    {
                        break;
                    }
                }
                catch (InvalidOperationException)
                {
                    exceptionThrown = true;
                    break;
                }
                catch (AggregateException e)
                {
                    exceptionThrown = e.Flatten()
                        .InnerExceptions.Any(inner => inner is InvalidOperationException);
                    break;
                }
                yield return null;
            }

            Assert.IsTrue(exceptionThrown);
        }

        [UnityTest]
        public IEnumerator ValueTaskWithResultAsCoroutineCompletesSuccessfully()
        {
            ValueTask<int> task = new(CreateDelayedTask(() => 99));

            int result = 0;
            yield return task.AsCoroutine(r => result = r);

            Assert.AreEqual(99, result);
        }

        [UnityTest]
        public IEnumerator ValueTaskWithResultAsCoroutineCompletesImmediatelyWhenAlreadyDone()
        {
            ValueTask<string> task = new("immediate");
            string result = null;
            yield return task.AsCoroutine(r => result = r);

            Assert.AreEqual("immediate", result);
        }

        [UnityTest]
        public IEnumerator ValueTaskWithResultAsCoroutineWorksWithoutCallback()
        {
            ValueTask<double> task = new(CreateDelayedTask(() => 3.14));

            yield return task.AsCoroutine();
        }

        [UnityTest]
        public IEnumerator ValueTaskWithResultAsCoroutineThrowsOnFaultedTask()
        {
            ValueTask<int> task = new(CreateFaultedTask<int>());

            bool exceptionThrown = false;
            IEnumerator coroutine = task.AsCoroutine();

            while (true)
            {
                try
                {
                    if (!coroutine.MoveNext())
                    {
                        break;
                    }
                }
                catch (InvalidOperationException)
                {
                    exceptionThrown = true;
                    break;
                }
                catch (AggregateException e)
                {
                    exceptionThrown = e.Flatten()
                        .InnerExceptions.Any(inner => inner is InvalidOperationException);
                    break;
                }
                yield return null;
            }

            Assert.IsTrue(exceptionThrown);
        }

        [UnityTest]
        public IEnumerator ValueTaskTupleAsCoroutineCompletesSuccessfully()
        {
            ValueTask<(int, string)> task = new(CreateDelayedTask(() => (2, "two")));

            int first = 0;
            string second = null;
            yield return task.AsCoroutine(
                (value, label) =>
                {
                    first = value;
                    second = label;
                }
            );

            Assert.AreEqual(2, first);
            Assert.AreEqual("two", second);
        }

        [UnityTest]
        public IEnumerator ValueTaskTupleAsCoroutineCompletesImmediatelyWhenAlreadyDone()
        {
            ValueTask<(int, string)> task = new((3, "three"));

            int first = 0;
            string second = null;
            yield return task.AsCoroutine(
                (value, label) =>
                {
                    first = value;
                    second = label;
                }
            );

            Assert.AreEqual(3, first);
            Assert.AreEqual("three", second);
        }

        [UnityTest]
        public IEnumerator ValueTaskTupleAsCoroutineThrowsOnFaultedTask()
        {
            ValueTask<(int, string)> task = new(CreateFaultedTask<(int, string)>());

            bool exceptionThrown = false;
            IEnumerator coroutine = task.AsCoroutine((_, _) => { });

            while (true)
            {
                try
                {
                    if (!coroutine.MoveNext())
                    {
                        break;
                    }
                }
                catch (InvalidOperationException)
                {
                    exceptionThrown = true;
                    break;
                }
                catch (AggregateException e)
                {
                    exceptionThrown = e.Flatten()
                        .InnerExceptions.Any(inner => inner is InvalidOperationException);
                    break;
                }
                yield return null;
            }

            Assert.IsTrue(exceptionThrown);
        }

        [UnityTest]
        public IEnumerator ValueTaskTripleAsCoroutineCompletesSuccessfully()
        {
            ValueTask<(int, string, bool)> task = new(CreateDelayedTask(() => (4, "four", true)));

            int first = 0;
            string second = null;
            bool third = false;
            yield return task.AsCoroutine(
                (value, label, flag) =>
                {
                    first = value;
                    second = label;
                    third = flag;
                }
            );

            Assert.AreEqual(4, first);
            Assert.AreEqual("four", second);
            Assert.IsTrue(third);
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskCompletesSuccessfully()
        {
            return IEnumeratorAsTaskCompletesSuccessfullyAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskThrowsOnNull()
        {
            return IEnumeratorAsTaskThrowsOnNullAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsValueTaskCompletesSuccessfully()
        {
            return IEnumeratorAsValueTaskCompletesSuccessfullyAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsValueTaskThrowsOnNull()
        {
            return IEnumeratorAsValueTaskThrowsOnNullAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsValueTaskHandlesComplexCoroutine()
        {
            return IEnumeratorAsValueTaskHandlesComplexCoroutineAsync().AsCoroutine();
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskRunsNestedCoroutinesInOrder(
            [Values(false, true)] bool useValueTask
        )
        {
            List<string> order = new();
            Task task = StartAsTask(OuterCoroutine(order), useValueTask);
            yield return WaitForTask(task);

            task.GetAwaiter().GetResult();
            CollectionAssert.AreEqual(
                new[] { "outer start", "inner start", "inner end", "outer end" },
                order
            );
        }

        /* Each wait is checked with the clock that ends it, so a slow frame can only make it longer. */
        [UnityTest]
        public IEnumerator IEnumeratorAsTaskWaitsAsLongAsStartCoroutine(
            [Values(false, true)] bool useValueTask
        )
        {
            const float seconds = 0.2f;
            const float rounding = 0.001f;
            EnabledProbe owner = Track(new GameObject("Coroutine task"))
                .AddComponent<EnabledProbe>();
            Func<float> scaledTime = () => Time.time;
            Func<float> realTime = () => Time.realtimeSinceStartup;
            (Func<object> create, Func<float> clock)[] waits =
            {
                (() => new WaitForSecondsRealtime(seconds), realTime),
                (() => new WaitForSeconds(seconds), scaledTime),
                (() => Buffers.GetWaitForSeconds(seconds), scaledTime),
                (
                    () => owner.StartCoroutine(WaitCoroutine(new WaitForSeconds(seconds), null)),
                    scaledTime
                ),
            };
            float previousTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            try
            {
                foreach ((Func<object> create, Func<float> clock) in waits)
                {
                    float started = clock();
                    float ended = started;
                    Task task = StartAsTask(
                        WaitCoroutine(create(), () => ended = clock()),
                        useValueTask
                    );
                    yield return WaitForTask(task);

                    task.GetAwaiter().GetResult();
                    Assert.GreaterOrEqual(ended - started, seconds - rounding);
                }
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskWaitsForSecondsWhileTheGameIsPaused(
            [Values(false, true)] bool useValueTask
        )
        {
            float previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            try
            {
                Task task = StartAsTask(
                    WaitCoroutine(new WaitForSeconds(0.01f), null),
                    useValueTask
                );
                for (int frame = 0; frame < 10; ++frame)
                {
                    yield return null;
                }

                Assert.IsFalse(task.IsCompleted);
                Time.timeScale = 1f;
                yield return WaitForTask(task);
                task.GetAwaiter().GetResult();
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskGivesTheFrameBackForWaitsThatEndAtOnce(
            [Values(false, true)] bool useValueTask
        )
        {
            const int steps = 50;
            EnabledProbe owner = Track(new GameObject("Coroutine task"))
                .AddComponent<EnabledProbe>();
            Coroutine finished = owner.StartCoroutine(EmptyCoroutine());
            Func<object>[] waits =
            {
                () => new WaitWhile(() => false),
                () => EmptyCoroutine(),
                () => finished,
            };
            foreach (Func<object> wait in waits)
            {
                List<int> frames = new();
                IEnumerator Steps()
                {
                    for (int step = 0; step < steps; ++step)
                    {
                        yield return wait();
                        frames.Add(Time.frameCount);
                    }
                }

                Task task = StartAsTask(Steps(), useValueTask);
                Assert.IsFalse(task.IsCompleted);
                yield return WaitForTask(task);

                task.GetAwaiter().GetResult();
                Assert.AreEqual(steps, frames.Count);
                // The editor can resume tasks more than once in a frame.
                Assert.LessOrEqual(steps / 2, new HashSet<int>(frames).Count);
            }
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskMixesAllKindsOfWaits(
            [Values(false, true)] bool useValueTask
        )
        {
            EnabledProbe owner = Track(new GameObject("Coroutine task"))
                .AddComponent<EnabledProbe>();
            List<string> order = new();
            Task task = StartAsTask(MixedWaits(owner, order), useValueTask);
            yield return WaitForTask(task);

            task.GetAwaiter().GetResult();
            CollectionAssert.AreEqual(
                new[]
                {
                    "seconds",
                    "fixed update",
                    "frame",
                    "finished coroutine",
                    "inner start",
                    "inner end",
                    "outer start",
                    "inner start",
                    "inner end",
                    "outer end",
                    "seconds",
                },
                order
            );
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsValueTaskCanRunManyAtOnceAndOneAfterAnother()
        {
            const int runs = 4;
            const int repeats = 3;
            string[] expected = Enumerable
                .Repeat(
                    new[] { "outer start", "inner start", "inner end", "outer end", "awaited" },
                    repeats
                )
                .SelectMany(steps => steps)
                .ToArray();
            List<string>[] orders = new List<string>[runs];
            Task[] tasks = new Task[runs];
            for (int run = 0; run < runs; ++run)
            {
                orders[run] = new List<string>();
                tasks[run] = AwaitOneAfterAnother(repeats, orders[run]);
            }

            for (int run = 0; run < runs; ++run)
            {
                yield return WaitForTask(tasks[run]);
                tasks[run].GetAwaiter().GetResult();
                CollectionAssert.AreEqual(expected, orders[run]);
            }
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsValueTaskDoesNotAllocateForNestedCoroutines()
        {
            const int warmUps = 2;
            RepeatableCoroutine inner = new(null, 2);
            RepeatableCoroutine outer = new(inner, 1);
            ValueTask task = default;
            for (int run = 0; run <= warmUps; ++run)
            {
                inner.Reset();
                outer.Reset();
                if (run < warmUps)
                {
                    task = outer.AsValueTask();
                }
                else
                {
                    Assert.That(
                        () =>
                        {
                            task = outer.AsValueTask();
                        },
                        Is.Not.AllocatingGCMemory()
                    );
                }

                for (int frame = 0; frame < 100 && !task.IsCompleted; ++frame)
                {
                    yield return null;
                }

                Assert.IsTrue(task.IsCompletedSuccessfully);
                if (run < warmUps)
                {
                    ReadResult(task);
                }
                else
                {
                    Assert.That(() => ReadResult(task), Is.Not.AllocatingGCMemory());
                }
            }
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsValueTaskFailsOnlyTheSecondOfTwoAwaits()
        {
            ValueTask task = WaitCoroutine(null, null).AsValueTask();
            Task first = Await(task);
            Task second = Await(task);
            yield return WaitForTask(first);
            yield return WaitForTask(second);

            Assert.IsTrue(first.IsCompletedSuccessfully);
            Assert.IsTrue(second.Exception?.InnerException is InvalidOperationException);
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsValueTaskLeavesTheMainThreadForAWorker()
        {
            int mainThread = Environment.CurrentManagedThreadId;
            int resumedOn = mainThread;
            ValueTask task = WaitCoroutine(new WaitForSeconds(0.1f), null).AsValueTask();
            Task worker = Task.Run(async () =>
            {
                await task.ConfigureAwait(false);
                resumedOn = Environment.CurrentManagedThreadId;
            });
            yield return WaitForTask(worker);

            worker.GetAwaiter().GetResult();
            Assert.AreNotEqual(mainThread, resumedOn);
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskOutlivesItsRunnerWhileItWaitsForAFrame()
        {
            bool hasEnded = false;
            bool isInFrameWait = false;
            IEnumerator Steps()
            {
                yield return new WaitForSeconds(0.01f);
                isInFrameWait = true;
                yield return null;
                hasEnded = true;
            }

            Task task = Steps().AsTask();
            for (int frame = 0; frame < 1000 && !isInFrameWait; ++frame)
            {
                yield return null;
            }

            CoroutineTaskRunner.ClearInstance();
            yield return WaitForTask(task);
            task.GetAwaiter().GetResult();
            Assert.IsTrue(hasEnded);
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsValueTaskRefusesAnEarlyOrSecondRead()
        {
            ValueTask task = WaitCoroutine(null, null).AsValueTask();
            Assert.Throws<InvalidOperationException>(() => ReadResult(task));
            for (int frame = 0; frame < 100 && !task.IsCompleted; ++frame)
            {
                yield return null;
            }

            ReadResult(task);
            Assert.Throws<InvalidOperationException>(() => ReadResult(task));
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskWaitsForAnAsyncOperation()
        {
            AsyncOperation operation = CreateAsyncOperation();
            Task task = WaitCoroutine(operation, null).AsTask();
            yield return WaitForTask(task);

            task.GetAwaiter().GetResult();
            Assert.IsTrue(operation.isDone);
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskPropagatesNestedFailures(
            [Values(false, true)] bool useValueTask,
            [Values(false, true)] bool cancel
        )
        {
            Exception failure = cancel
                ? new OperationCanceledException("nested")
                : new InvalidOperationException("nested");
            List<string> order = new();
            Task task = StartAsTask(FailingOuterCoroutine(failure, order), useValueTask);
            yield return WaitForTask(task);

            Assert.AreEqual(cancel, task.IsCanceled);
            Assert.AreEqual(!cancel, task.IsFaulted);
            Exception thrown = Assert.Catch(() => task.GetAwaiter().GetResult());
            Assert.AreEqual(failure.GetType(), thrown.GetType());
            Assert.AreEqual("nested", thrown.Message);
            CollectionAssert.AreEqual(new[] { "cleanup" }, order);
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskOnAWorkerThreadOnlyStepsTheEnumerator()
        {
            int steps = 0;
            bool nestedRan = false;
            IEnumerator Nested()
            {
                nestedRan = true;
                yield break;
            }

            IEnumerator Steps()
            {
                ++steps;
                yield return Nested();
                ++steps;
                yield return new WaitForSecondsRealtime(60f);
                ++steps;
            }

            Task task = Task.Run(() => Steps().AsTask());
            yield return WaitForTask(task);

            task.GetAwaiter().GetResult();
            Assert.AreEqual(3, steps);
            Assert.IsFalse(nestedRan);
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskIsCanceledWhenItsRunnerStops(
            [Values(false, true)] bool isOnlyDeactivated
        )
        {
            List<string> order = new();
            Task task = CleanUpCoroutine(new WaitForSeconds(600f), order).AsTask();
            yield return null;
            Assert.IsFalse(task.IsCompleted);

            CoroutineTaskRunner runner = CoroutineTaskRunner.Instance;
            runner.enabled = false;
            runner.enabled = true;
            yield return null;
            Assert.IsFalse(task.IsCompleted);

            if (isOnlyDeactivated)
            {
                runner.gameObject.SetActive(false);
            }
            else
            {
                CoroutineTaskRunner.ClearInstance();
            }

            yield return WaitForTask(task);
            CoroutineTaskRunner.ClearInstance();
            Assert.IsTrue(task.IsCanceled);
            CollectionAssert.AreEqual(new[] { "cleanup" }, order);
        }

        [UnityTest]
        public IEnumerator IEnumeratorAsTaskIsCanceledWhenAWaitStartsWithoutARunner()
        {
            List<string> order = new();
            IEnumerator Steps()
            {
                yield return null;
                yield return CleanUpCoroutine(new WaitForSeconds(600f), order);
                order.Add("skipped the wait");
            }

            CoroutineTaskRunner.Instance.gameObject.SetActive(false);
            Task task = Steps().AsTask();
            yield return WaitForTask(task);
            CoroutineTaskRunner.ClearInstance();
            Assert.IsTrue(task.IsCanceled);
            CollectionAssert.AreEqual(new[] { "cleanup" }, order);
        }

        private async Task IEnumeratorAsValueTaskHandlesComplexCoroutineAsync()
        {
            int counter = 0;
            IEnumerator testCoroutine = ComplexTestCoroutine(value => counter = value);

            await testCoroutine.AsValueTask();

            Assert.AreEqual(5, counter);
        }
    }
}
