// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using File = System.IO.File;
    using RuntimeInformation = System.Runtime.InteropServices.RuntimeInformation;
    using Thread = System.Threading.Thread;
    using ThreadPool = System.Threading.ThreadPool;

    [TestFixture]
    [Category("Integration")]
    public sealed class FileOperationQueueTests
    {
        private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);

        private string _directory;
        private string _path;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "file-operations-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_directory);
            _path = Path.Combine(_directory, "ledger.txt");
        }

        [TearDown]
        public void TearDown()
        {
            Assert.IsTrue(FileOperationQueue.TryWait(_path, Watchdog));
            Directory.Delete(_directory, true);
        }

        [Test]
        public void EveryRequestReportsItsOwnResult()
        {
            IOException failure = new("unreadable");
            Task<FileOperationResult> append = FileOperationQueue.Enqueue(_path, path =>
                File.AppendAllText(path, "A")
            );
            Task<FileOperationResult<string>> read = FileOperationQueue.Enqueue(_path, path =>
                File.ReadAllText(path)
            );
            Task<FileOperationResult<int>> failed = FileOperationQueue.Enqueue(_path, FailToCount);
            Task<FileOperationResult> last = FileOperationQueue.Enqueue(_path, path =>
                File.AppendAllText(path, "B")
            );

            Assert.IsTrue(FileOperationQueue.TryWait(_path, Watchdog));
            Assert.IsTrue(append.IsCompleted && read.IsCompleted && failed.IsCompleted);
            Assert.IsTrue(last.IsCompleted);
            Assert.IsTrue(append.Result.Succeeded, append.Result.Error?.ToString());
            Assert.IsTrue(append.Result.Error == null);
            Assert.IsTrue(read.Result.Succeeded, read.Result.Error?.ToString());
            Assert.That(read.Result.Value, Is.EqualTo("A"));
            Assert.IsFalse(failed.Result.Succeeded);
            Assert.That(failed.Result.Error, Is.SameAs(failure));
            Assert.That(failed.Result.Value, Is.Zero);
            Assert.IsTrue(last.Result.Succeeded, last.Result.Error?.ToString());
            Assert.That(File.ReadAllText(_path), Is.EqualTo("AB"));

            int FailToCount(string path)
            {
                throw failure;
            }
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        [TestCase("invalid\0path")]
        public void InvalidPathIsAFailedResult(string path)
        {
            bool ran = false;
            Task<FileOperationResult> action = FileOperationQueue.Enqueue(path, _ =>
            {
                ran = true;
            });
            Task<FileOperationResult<int>> function = FileOperationQueue.Enqueue(path, Count);

            Assert.IsTrue(action.IsCompleted && function.IsCompleted);
            Assert.IsFalse(action.Result.Succeeded);
            Assert.That(action.Result.Error, Is.InstanceOf<ArgumentException>());
            Assert.IsFalse(function.Result.Succeeded);
            Assert.That(function.Result.Error, Is.InstanceOf<ArgumentException>());
            Assert.IsFalse(ran);
            Assert.IsTrue(FileOperationQueue.TryWait(path, Timeout.InfiniteTimeSpan));

            int Count(string _)
            {
                ran = true;
                return 1;
            }
        }

        [Test]
        public void MissingOperationIsAFailedResult()
        {
            Task<FileOperationResult> action = FileOperationQueue.Enqueue(_path, null);
            Task<FileOperationResult<int>> function = FileOperationQueue.Enqueue<int>(_path, null);

            Assert.IsTrue(action.IsCompleted && function.IsCompleted);
            Assert.That(action.Result.Error, Is.InstanceOf<ArgumentNullException>());
            Assert.That(function.Result.Error, Is.InstanceOf<ArgumentNullException>());
            Assert.IsTrue(FileOperationQueue.TryWait(_path, TimeSpan.Zero));
        }

        [Test]
        public void OperationThatReturnsATaskIsRefusedBeforeItRuns()
        {
            bool ran = false;
            Task<FileOperationResult<Task<int>>> request = FileOperationQueue.Enqueue(
                _path,
                async _ =>
                {
                    ran = true;
                    await Task.Yield();
                    return 1;
                }
            );

            Assert.IsTrue(request.IsCompleted);
            Assert.That(request.Result.Error, Is.InstanceOf<ArgumentException>());
            Assert.IsTrue(request.Result.Value == null);
            Assert.IsFalse(ran);
        }

        [Test]
        public void OperationThatReturnsAValueTaskIsRefusedBeforeItRuns()
        {
            bool ran = false;
            Task<FileOperationResult<ValueTask<int>>> typed = FileOperationQueue.Enqueue(
                _path,
                Count
            );
            Task<FileOperationResult<ValueTask>> untyped = FileOperationQueue.Enqueue(_path, Run);

            Assert.IsTrue(typed.IsCompleted && untyped.IsCompleted);
            Assert.That(typed.Result.Error, Is.InstanceOf<ArgumentException>());
            Assert.That(untyped.Result.Error, Is.InstanceOf<ArgumentException>());
            Assert.IsFalse(ran);

            ValueTask<int> Count(string _)
            {
                ran = true;
                return new ValueTask<int>(1);
            }

            ValueTask Run(string _)
            {
                ran = true;
                return default;
            }
        }

        [Test]
        public void AnyExceptionIsAFailedResultAndLaterOperationsRun()
        {
            InvalidOperationException failure = new("not a file error");
            Task<FileOperationResult> action = FileOperationQueue.Enqueue(_path, _ =>
                throw failure
            );
            Task<FileOperationResult<int>> function = FileOperationQueue.Enqueue(_path, Fail);
            Task<FileOperationResult> last = FileOperationQueue.Enqueue(_path, _ => { });

            Assert.IsTrue(last.Wait(Watchdog), "A failure stopped the queue.");
            Assert.That(action.Result.Error, Is.SameAs(failure));
            Assert.That(function.Result.Error, Is.SameAs(failure));
            Assert.IsTrue(last.Result.Succeeded, last.Result.Error?.ToString());

            int Fail(string _)
            {
                throw failure;
            }
        }

        [Test]
        public void PathRootKeepsItsSeparator()
        {
            string root = Path.GetPathRoot(_path);
            Task<FileOperationResult<string>> request = FileOperationQueue.Enqueue(root, path =>
                path
            );

            Assert.IsTrue(request.Wait(Watchdog));
            Assert.That(request.Result.Value, Is.EqualTo(root));
        }

        [Test]
        public void WaitingForItsOwnPathInsideAnOperationReturnsFalseAtOnce()
        {
            string alias = Path.Combine(_directory, "unused", "..", "ledger.txt");
            Task<FileOperationResult<bool>> request = FileOperationQueue.Enqueue(_path, _ =>
                FileOperationQueue.TryWait(alias, Timeout.InfiniteTimeSpan)
            );

            Assert.IsTrue(request.Wait(Watchdog), "The operation waited for itself.");
            Assert.IsTrue(request.Result.Succeeded, request.Result.Error?.ToString());
            Assert.IsFalse(request.Result.Value);
            Assert.IsTrue(FileOperationQueue.TryWait(_path, Watchdog));
        }

        [Test]
        public void IdlePathsKeepNoState()
        {
            for (int index = 0; index < 200; ++index)
            {
                string path = Path.Combine(_directory, index.ToString());
                if (index % 2 == 0)
                {
                    _ = FileOperationQueue.Enqueue(path, _ => { });
                }
                else
                {
                    _ = FileOperationQueue.Enqueue(path, _ => throw new IOException());
                }
            }

            Assert.IsTrue(
                SpinWait.SpinUntil(() => FileOperationQueue.BusyPathCount == 0, Watchdog),
                "Idle paths are still registered."
            );
        }

#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
        [Test]
        public void OperationsRunBeforeEnqueueReturnsAlsoWhenNested()
        {
            List<string> order = new();
            int caller = Thread.CurrentThread.ManagedThreadId;
            Task<FileOperationResult> outer = FileOperationQueue.Enqueue(_path, path =>
            {
                order.Add("outer starts");
                Task<FileOperationResult> failed = FileOperationQueue.Enqueue(path, _ =>
                {
                    order.Add("first nested");
                    throw new IOException();
                });
                Assert.IsTrue(failed.IsCompleted);
                Assert.IsFalse(failed.Result.Succeeded);
                Assert.IsFalse(FileOperationQueue.TryWait(path, Watchdog));
                Task<FileOperationResult<int>> nested = FileOperationQueue.Enqueue(path, _ =>
                {
                    order.Add("second nested");
                    return Thread.CurrentThread.ManagedThreadId;
                });
                Assert.IsTrue(nested.IsCompleted);
                Assert.That(nested.Result.Value, Is.EqualTo(caller));
                order.Add("outer ends");
            });

            Assert.IsTrue(outer.IsCompleted);
            Assert.IsTrue(outer.Result.Succeeded, outer.Result.Error?.ToString());
            Assert.That(
                order,
                Is.EqualTo(new[] { "outer starts", "first nested", "second nested", "outer ends" })
            );
            Assert.IsTrue(FileOperationQueue.TryWait(_path, TimeSpan.Zero));
            Assert.That(FileOperationQueue.BusyPathCount, Is.Zero);
        }
#else
        [Test]
        public void BlockedPathKeepsOrderAndReportsBusyUntilItIsReleased()
        {
            using ManualResetEventSlim release = new();
            Task<FileOperationResult> write = FileOperationQueue.Enqueue(_path, path =>
            {
                Assert.IsTrue(release.Wait(Watchdog));
                File.WriteAllText(path, "A");
            });
            string seen = null;
            Task<FileOperationResult<string>> read = FileOperationQueue.Enqueue(
                _path,
                ReadThenFail
            );
            Task<FileOperationResult> append = FileOperationQueue.Enqueue(_path, path =>
                File.AppendAllText(path, "B")
            );
            try
            {
                Assert.IsFalse(FileOperationQueue.TryWait(_path, TimeSpan.Zero));
                Assert.IsFalse(FileOperationQueue.TryWait(_path, TimeSpan.FromMilliseconds(20)));
                Assert.IsFalse(FileOperationQueue.TryWait(_path, TimeSpan.MinValue));
                Assert.IsFalse(write.IsCompleted || read.IsCompleted || append.IsCompleted);
            }
            finally
            {
                release.Set();
            }

            Assert.IsTrue(FileOperationQueue.TryWait(_path, TimeSpan.MaxValue));
            Assert.IsTrue(write.IsCompleted && read.IsCompleted && append.IsCompleted);
            Assert.IsTrue(write.Result.Succeeded, write.Result.Error?.ToString());
            Assert.IsFalse(read.Result.Succeeded);
            Assert.That(read.Result.Error, Is.InstanceOf<IOException>());
            Assert.IsTrue(append.Result.Succeeded, append.Result.Error?.ToString());
            Assert.That(seen, Is.EqualTo("A"));
            Assert.That(File.ReadAllText(_path), Is.EqualTo("AB"));

            string ReadThenFail(string path)
            {
                seen = File.ReadAllText(path);
                throw new IOException();
            }
        }

        [Test]
        public void OperationCanWaitForAnotherPath()
        {
            string otherPath = Path.Combine(_directory, "other.txt");
            using ManualResetEventSlim release = new();
            Task<FileOperationResult<bool>> other = FileOperationQueue.Enqueue(otherPath, _ =>
                release.Wait(Watchdog)
            );
            Task<FileOperationResult<(bool busy, bool waited)>> request =
                FileOperationQueue.Enqueue(_path, _ =>
                {
                    bool busy = !FileOperationQueue.TryWait(otherPath, TimeSpan.Zero);
                    release.Set();
                    return (busy, FileOperationQueue.TryWait(otherPath, Watchdog));
                });

            Assert.IsTrue(request.Wait(Watchdog));
            Assert.IsTrue(request.Result.Value.busy);
            Assert.IsTrue(request.Result.Value.waited);
            Assert.IsTrue(other.IsCompleted);
        }

        [Test]
        public void OperationsRunOnAnotherThreadWithoutTheCallersContext()
        {
            SynchronizationContext previous = SynchronizationContext.Current;
            int caller = Thread.CurrentThread.ManagedThreadId;
            Task<FileOperationResult<(int thread, SynchronizationContext context)>> request;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
                request = FileOperationQueue.Enqueue(_path, _ =>
                    (Thread.CurrentThread.ManagedThreadId, SynchronizationContext.Current)
                );
                Assert.IsTrue(request.Wait(Watchdog));
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }

            Assert.That(request.Result.Value.thread, Is.Not.EqualTo(caller));
            Assert.IsTrue(request.Result.Value.context == null);
        }

        [Test]
        public void EveryCallersOperationsRunInItsOrderAndNeverTogether()
        {
            const int callers = 4;
            const int operationsPerCaller = 250;
            string alias = Path.Combine(_directory, "unused", "..", "ledger.txt");
            List<(int caller, int index)> ran = new();
            int running = 0;
            int overlaps = 0;
            using Barrier start = new(callers);
            Task[] producers = new Task[callers];
            for (int index = 0; index < callers; ++index)
            {
                int caller = index;
                producers[caller] = Task.Factory.StartNew(
                    () =>
                    {
                        start.SignalAndWait(Watchdog);
                        for (int operation = 0; operation < operationsPerCaller; ++operation)
                        {
                            int current = operation;
                            string path = current % 2 == 0 ? _path : alias;
                            _ = FileOperationQueue.Enqueue(path, _ => Record(caller, current));
                        }
                    },
                    TaskCreationOptions.LongRunning
                );
            }

            Assert.IsTrue(Task.WaitAll(producers, Watchdog));
            Assert.IsTrue(FileOperationQueue.TryWait(_path, Watchdog));
            Assert.That(overlaps, Is.Zero, "Two operations for one path ran together.");
            Assert.That(ran.Count, Is.EqualTo(callers * operationsPerCaller));
            int[] expected = new int[callers];
            foreach ((int caller, int index) in ran)
            {
                Assert.That(
                    index,
                    Is.EqualTo(expected[caller]),
                    $"Caller {caller} lost its order."
                );
                ++expected[caller];
            }

            void Record(int caller, int operation)
            {
                if (Interlocked.Increment(ref running) != 1)
                {
                    Interlocked.Increment(ref overlaps);
                }
                ran.Add((caller, operation));
                Interlocked.Decrement(ref running);
            }
        }

        [Test]
        public void EverySpellingOfAPathSharesOneQueue()
        {
            string name = Guid.NewGuid().ToString("N") + ".txt";
            string relative = Path.Combine("file-operations", name);
            string full = Path.GetFullPath(relative);
            string folder = Path.GetDirectoryName(full);
            string upper = full.ToUpperInvariant();
            bool ignoresCase =
                RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                || RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            string[] spellings =
            {
                full,
                relative,
                Path.Combine(".", relative),
                Path.Combine(folder, "unused", "..", name),
                folder + Path.AltDirectorySeparatorChar + name,
                folder + Path.DirectorySeparatorChar + Path.DirectorySeparatorChar + name,
                full + Path.DirectorySeparatorChar,
                full + Path.AltDirectorySeparatorChar + Path.AltDirectorySeparatorChar,
            };
            using ManualResetEventSlim release = new();
            List<Task<FileOperationResult<string>>> requests = new();
            Task<FileOperationResult<string>> other;
            try
            {
                _ = FileOperationQueue.Enqueue(relative, _ => release.Wait(Watchdog));
                foreach (string spelling in spellings)
                {
                    Assert.IsFalse(FileOperationQueue.TryWait(spelling, TimeSpan.Zero), spelling);
                    requests.Add(FileOperationQueue.Enqueue(spelling, path => path));
                }
                Assert.That(
                    FileOperationQueue.TryWait(upper, TimeSpan.Zero),
                    Is.EqualTo(!ignoresCase)
                );
                other = FileOperationQueue.Enqueue(upper, path => path);
                Assert.IsTrue(ignoresCase || other.Wait(Watchdog));
                foreach (Task<FileOperationResult<string>> request in requests)
                {
                    Assert.IsFalse(request.IsCompleted);
                }
            }
            finally
            {
                release.Set();
            }

            Assert.IsTrue(FileOperationQueue.TryWait(full, Watchdog));
            foreach (Task<FileOperationResult<string>> request in requests)
            {
                Assert.That(request.Result.Value, Is.EqualTo(full));
            }
            Assert.IsTrue(other.Wait(Watchdog));
            Assert.That(other.Result.Value, Is.EqualTo(upper));
        }

        [Test]
        public void BlockedPathsDoNotDelayOthersOrUseTheThreadPool()
        {
            ThreadPool.GetMinThreads(out int readyThreads, out _);
            int blockedPaths = readyThreads + 40;
            int pooled = 0;
            int inherited = 0;
            AsyncLocal<string> callerState = new() { Value = "caller" };
            using CountdownEvent started = new(blockedPaths);
            using ManualResetEventSlim release = new();
            List<Task<FileOperationResult>> blocked = new();
            try
            {
                for (int index = 0; index < blockedPaths; ++index)
                {
                    string path = Path.Combine(_directory, index.ToString());
                    blocked.Add(FileOperationQueue.Enqueue(path, _ => Block()));
                }
                Assert.IsTrue(started.Wait(Watchdog), $"{started.CurrentCount} paths never ran.");
                Task<FileOperationResult> free = FileOperationQueue.Enqueue(_path, _ => { });
                Assert.IsTrue(free.Wait(Watchdog), "A blocked path delayed another one.");
                Assert.That(pooled, Is.Zero, "Callers on pool threads could starve the queue.");
                Assert.That(inherited, Is.Zero, "An operation inherited its caller's state.");
            }
            finally
            {
                release.Set();
                Assert.IsTrue(Task.WaitAll(blocked.ToArray(), Watchdog));
            }

            void Block()
            {
                if (Thread.CurrentThread.IsThreadPoolThread)
                {
                    Interlocked.Increment(ref pooled);
                }
                if (callerState.Value != null)
                {
                    Interlocked.Increment(ref inherited);
                }
                started.Signal();
                release.Wait(Watchdog);
            }
        }

        [Test]
        public void OperationQueuedByAnOperationRunsAfterTheOnesAlreadyWaiting()
        {
            List<string> order = new();
            using ManualResetEventSlim queued = new();
            Task<FileOperationResult> nested = null;
            Task<FileOperationResult> outer = FileOperationQueue.Enqueue(_path, path =>
            {
                Assert.IsTrue(queued.Wait(Watchdog));
                nested = FileOperationQueue.Enqueue(path, _ => order.Add("nested"));
                Assert.IsFalse(nested.IsCompleted);
                order.Add("outer");
            });
            _ = FileOperationQueue.Enqueue(_path, _ => order.Add("waiting"));
            queued.Set();

            Assert.IsTrue(outer.Wait(Watchdog));
            Assert.IsTrue(outer.Result.Succeeded, outer.Result.Error?.ToString());
            Assert.IsTrue(nested.Wait(Watchdog));
            Assert.That(order, Is.EqualTo(new[] { "outer", "waiting", "nested" }));
        }

        [Test]
        public void ContinuationsThatBlockOrThrowDoNotStopTheQueue()
        {
            using ManualResetEventSlim attached = new();
            using ManualResetEventSlim release = new();
            Task<FileOperationResult> first = FileOperationQueue.Enqueue(_path, _ =>
            {
                attached.Wait(Watchdog);
            });
            Task throwing = first.ContinueWith(
                _ => throw new InvalidOperationException(),
                TaskContinuationOptions.ExecuteSynchronously
            );
            Task<bool> blocking = first.ContinueWith(
                _ => release.Wait(Watchdog),
                TaskContinuationOptions.ExecuteSynchronously
            );
            Task<FileOperationResult> next = FileOperationQueue.Enqueue(_path, _ => { });
            try
            {
                attached.Set();
                Assert.IsTrue(next.Wait(Watchdog), "A continuation held the queue.");
                Assert.IsFalse(blocking.IsCompleted);
            }
            finally
            {
                release.Set();
            }

            Assert.IsTrue(blocking.Wait(Watchdog));
            Assert.IsTrue(blocking.Result);
            Assert.Throws<AggregateException>(() => throwing.Wait(Watchdog));
        }

        [Test]
        public void RequestsThatRaceWithReleaseNeverOverlapOrGetLost()
        {
            const int callers = 3;
            const int rounds = 4000;
            int running = 0;
            int overlaps = 0;
            int ran = 0;
            using Barrier start = new(callers);
            Task<int>[] producers = new Task<int>[callers];
            for (int index = 0; index < callers; ++index)
            {
                producers[index] = Task.Factory.StartNew(
                    () =>
                    {
                        start.SignalAndWait(Watchdog);
                        int finished = 0;
                        for (int round = 0; round < rounds; ++round)
                        {
                            Task<FileOperationResult> request = FileOperationQueue.Enqueue(
                                _path,
                                _ => Record()
                            );
                            bool waited =
                                round % 2 == 0
                                    ? request.Wait(Watchdog)
                                    : FileOperationQueue.TryWait(_path, Watchdog);
                            if (!waited || !request.IsCompleted)
                            {
                                break;
                            }
                            ++finished;
                        }
                        return finished;
                    },
                    TaskCreationOptions.LongRunning
                );
            }

            Assert.IsTrue(Task.WaitAll(producers, Watchdog + Watchdog));
            foreach (Task<int> producer in producers)
            {
                Assert.That(producer.Result, Is.EqualTo(rounds), "A request never finished.");
            }
            Assert.That(overlaps, Is.Zero, "A request overtook one that was still running.");
            Assert.That(ran, Is.EqualTo(callers * rounds));
            Assert.IsTrue(
                SpinWait.SpinUntil(() => FileOperationQueue.BusyPathCount == 0, Watchdog)
            );

            void Record()
            {
                if (Interlocked.Increment(ref running) != 1)
                {
                    Interlocked.Increment(ref overlaps);
                }
                ++ran;
                Interlocked.Decrement(ref running);
            }
        }

#if !UNITY_5_3_OR_NEWER
        [TestCase(false)]
        [TestCase(true)]
        public void FinishedOperationsAreReleasedWhileTheirPathStaysBusy(bool returnsValue)
        {
            const int operations = 64;
            using ManualResetEventSlim queued = new();
            using ManualResetEventSlim started = new();
            using ManualResetEventSlim release = new();
            List<WeakReference> captured = new();
            List<WeakReference> returned = new();
            for (int index = 0; index < operations; ++index)
            {
                EnqueueTracked(returnsValue, queued, captured, returned);
            }
            Task<FileOperationResult> last = FileOperationQueue.Enqueue(_path, _ =>
            {
                started.Set();
                release.Wait(Watchdog);
            });
            try
            {
                queued.Set();
                Assert.IsTrue(started.Wait(Watchdog));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Assert.IsFalse(last.IsCompleted);
                Assert.That(returned.Count, Is.EqualTo(returnsValue ? operations : 0));
                Assert.That(captured.FindAll(IsAlive).Count, Is.Zero, "A closure is still held.");
                Assert.That(returned.FindAll(IsAlive).Count, Is.LessThanOrEqualTo(1));
            }
            finally
            {
                release.Set();
            }

            bool IsAlive(WeakReference reference)
            {
                return reference.IsAlive;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        private void EnqueueTracked(
            bool returnsValue,
            ManualResetEventSlim queued,
            List<WeakReference> captured,
            List<WeakReference> returned
        )
        {
            object payload = new();
            captured.Add(new WeakReference(payload));
            if (returnsValue)
            {
                _ = FileOperationQueue.Enqueue(_path, _ => Create());
            }
            else
            {
                _ = FileOperationQueue.Enqueue(_path, _ => Use());
            }

            object Create()
            {
                Use();
                object value = new();
                returned.Add(new WeakReference(value));
                return value;
            }

            void Use()
            {
                queued.Wait(Watchdog);
                GC.KeepAlive(payload);
            }
        }
#endif
#endif
    }
}
