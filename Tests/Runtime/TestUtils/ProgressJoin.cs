// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.TestUtils
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Waits for concurrent workers with a no-progress deadline instead of a fixed wall-clock one: a
    /// slow host that keeps advancing the progress probe is waited for, and only a stall (or a
    /// bounded hard cap, so CI can never hang) ends the wait early.
    /// </summary>
    /// <remarks>
    /// A worker finishing counts as progress too. The waiting thread polls; it starts no thread of its
    /// own, so the helper compiles on every backend. Callers on a player without worker threads skip
    /// before creating any. An empty set, a null worker, or a thread or task that was never started is
    /// refused, so a wait can never pass while watching nothing. Once every task has finished,
    /// <see cref="WaitAll"/> rethrows their faults the way <see cref="Task.WaitAll(Task[])"/> does.
    /// </remarks>
    public static class ProgressJoin
    {
        public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(50);

        private static readonly ConditionalWeakTable<Thread, StrongBox<int>> FinishedFlags = new();

        /// <summary>
        /// Creates a background worker thread that <see cref="WaitForExit"/> can wait for. The worker
        /// sets a finished flag with <see cref="Volatile.Write(ref int, int)"/> as its last action,
        /// and <see cref="WaitForExit"/> reads it with <see cref="Volatile.Read(ref int)"/>, so every
        /// write the body made is visible to the caller once the wait returns true.
        /// </summary>
        public static Thread CreateWorker(Action body)
        {
            if (body == null)
            {
                throw new ArgumentNullException(nameof(body));
            }
            StrongBox<int> finished = new(0);
            Thread worker = new(() =>
            {
                try
                {
                    body();
                }
                finally
                {
                    Volatile.Write(ref finished.Value, 1);
                }
            })
            {
                IsBackground = true,
            };
            FinishedFlags.Add(worker, finished);
            return worker;
        }

        public static ProgressJoinResult JoinAll(
            Thread[] workers,
            Func<long> progress,
            TimeSpan stallTimeout,
            TimeSpan hardCap
        )
        {
            if (workers == null)
            {
                throw new ArgumentNullException(nameof(workers));
            }
            if (workers.Length == 0)
            {
                throw new ArgumentException("There are no workers to wait for.", nameof(workers));
            }
            foreach (Thread worker in workers)
            {
                if (worker == null)
                {
                    throw new ArgumentException("A worker is null.", nameof(workers));
                }
                if ((worker.ThreadState & ThreadState.Unstarted) != 0)
                {
                    throw new ArgumentException("A worker was never started.", nameof(workers));
                }
            }
            return Wait(new ThreadSet(workers), progress, stallTimeout, hardCap);
        }

        public static ProgressJoinResult WaitAll(
            Task[] workers,
            Func<long> progress,
            TimeSpan stallTimeout,
            TimeSpan hardCap
        )
        {
            if (workers == null)
            {
                throw new ArgumentNullException(nameof(workers));
            }
            if (workers.Length == 0)
            {
                throw new ArgumentException("There are no workers to wait for.", nameof(workers));
            }
            foreach (Task worker in workers)
            {
                if (worker == null)
                {
                    throw new ArgumentException("A worker is null.", nameof(workers));
                }
                if (worker.Status == TaskStatus.Created)
                {
                    throw new ArgumentException("A worker was never started.", nameof(workers));
                }
            }
            ProgressJoinResult result = Wait(new TaskSet(workers), progress, stallTimeout, hardCap);
            if (result.Completed)
            {
                Task.WaitAll(workers);
            }
            return result;
        }

        /// <summary>
        /// Waits up to <paramref name="hardCap"/> for a released worker thread to stop running, and
        /// returns whether it did. The witness is <see cref="Thread.IsAlive"/>, the same one
        /// <see cref="JoinAll"/> counts: once it is false the worker runs no more managed code. A
        /// native <see cref="Thread.Join(int)"/> also waits for the runtime to tear the thread down,
        /// which a loaded IL2CPP player has been seen to delay past five seconds for a worker whose
        /// <see cref="Thread.IsAlive"/> was already false (#1479), so it is only used to sleep between
        /// checks. <see cref="Thread.IsAlive"/> gives no memory ordering, so the worker must come from
        /// <see cref="CreateWorker"/>: its finished flag, read with acquire semantics, makes the
        /// worker's writes visible to the caller. Each sleep is bounded by the time left, rounded up to
        /// a whole millisecond. A worker that is still running at the cap returns false, and
        /// <paramref name="diagnostic"/> then names its state and the time waited.
        /// </summary>
        public static bool WaitForExit(Thread worker, TimeSpan hardCap, out string diagnostic)
        {
            if (worker == null)
            {
                throw new ArgumentNullException(nameof(worker));
            }
            if ((worker.ThreadState & ThreadState.Unstarted) != 0)
            {
                throw new ArgumentException("The worker was never started.", nameof(worker));
            }
            if (!FinishedFlags.TryGetValue(worker, out StrongBox<int> finished))
            {
                throw new ArgumentException(
                    "Create the worker with ProgressJoin.CreateWorker so its writes are ordered before the wait returns.",
                    nameof(worker)
                );
            }
            System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
            return WaitForExit(
                () => Volatile.Read(ref finished.Value) == 0 || worker.IsAlive,
                milliseconds => worker.Join(milliseconds),
                () => worker.ThreadState.ToString(),
                () => waited.Elapsed,
                hardCap,
                out diagnostic
            );
        }

        internal static bool WaitForExit(
            Func<bool> isAlive,
            Action<int> sleep,
            Func<string> describe,
            Func<TimeSpan> elapsed,
            TimeSpan hardCap,
            out string diagnostic
        )
        {
            int pollMilliseconds = PollMilliseconds(hardCap);
            while (isAlive())
            {
                TimeSpan waited = elapsed();
                TimeSpan remaining = hardCap - waited;
                if (remaining <= TimeSpan.Zero)
                {
                    diagnostic =
                        $"The released worker is still running after {waited.TotalMilliseconds:0} ms "
                        + $"(cap {hardCap.TotalMilliseconds:0} ms, ThreadState {describe()}).";
                    return false;
                }
                sleep(
                    Math.Max(
                        1,
                        Math.Min(pollMilliseconds, (int)Math.Ceiling(remaining.TotalMilliseconds))
                    )
                );
            }
            diagnostic = string.Empty;
            return true;
        }

        private static ProgressJoinResult Wait<TWorkers>(
            TWorkers workers,
            Func<long> progress,
            TimeSpan stallTimeout,
            TimeSpan hardCap
        )
            where TWorkers : struct, IWorkerSet
        {
            ProgressStallWatch watch = new(progress, stallTimeout, hardCap);
            int pollMilliseconds = PollMilliseconds(stallTimeout);
            int finished = CountFinished(workers, out int firstPending);
            while (0 <= firstPending)
            {
                workers.Wait(firstPending, pollMilliseconds);
                finished = CountFinished(workers, out firstPending);
                if (0 <= firstPending && watch.HasExpired(finished))
                {
                    break;
                }
            }

            return new ProgressJoinResult(
                firstPending < 0,
                0 <= firstPending && watch.IsStalled,
                0 <= firstPending && watch.IsHardCapExceeded,
                watch.Elapsed,
                watch.TimeSinceProgress,
                watch.LastProgress,
                PendingIndices(workers)
            );
        }

        private static int PollMilliseconds(TimeSpan stallTimeout)
        {
            double quarter = stallTimeout.TotalMilliseconds / 4;
            double poll = Math.Min(DefaultPollInterval.TotalMilliseconds, quarter);
            return Math.Max(1, (int)poll);
        }

        private static int CountFinished<TWorkers>(TWorkers workers, out int firstPending)
            where TWorkers : struct, IWorkerSet
        {
            firstPending = -1;
            int finished = 0;
            for (int index = 0; index < workers.Count; ++index)
            {
                if (workers.IsFinished(index))
                {
                    ++finished;
                }
                else if (firstPending < 0)
                {
                    firstPending = index;
                }
            }
            return finished;
        }

        private static int[] PendingIndices<TWorkers>(TWorkers workers)
            where TWorkers : struct, IWorkerSet
        {
            List<int> pending = new();
            for (int index = 0; index < workers.Count; ++index)
            {
                if (!workers.IsFinished(index))
                {
                    pending.Add(index);
                }
            }
            return pending.ToArray();
        }

        private interface IWorkerSet
        {
            int Count { get; }

            bool IsFinished(int index);

            void Wait(int index, int milliseconds);
        }

        private readonly struct ThreadSet : IWorkerSet
        {
            public int Count => _threads.Length;

            private readonly Thread[] _threads;

            public ThreadSet(Thread[] threads)
            {
                _threads = threads;
            }

            public bool IsFinished(int index)
            {
                return !_threads[index].IsAlive;
            }

            public void Wait(int index, int milliseconds)
            {
                _threads[index].Join(milliseconds);
            }
        }

        private readonly struct TaskSet : IWorkerSet
        {
            public int Count => _tasks.Length;

            private readonly Task[] _tasks;

            public TaskSet(Task[] tasks)
            {
                _tasks = tasks;
            }

            public bool IsFinished(int index)
            {
                return _tasks[index].IsCompleted;
            }

            public void Wait(int index, int milliseconds)
            {
                try
                {
                    _tasks[index].Wait(milliseconds);
                }
                catch (AggregateException)
                {
                    // A faulted or cancelled task has finished; WaitAll rethrows once all have.
                }
            }
        }
    }
}
