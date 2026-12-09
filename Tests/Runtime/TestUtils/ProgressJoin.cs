// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.TestUtils
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;
    using Stopwatch = System.Diagnostics.Stopwatch;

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

        private static readonly ConditionalWeakTable<Thread, WorkerExit> Exits = new();

        /// <summary>
        /// Creates a background worker thread that <see cref="WaitForExit"/> can wait for. The worker
        /// records a finish timestamp with <see cref="Volatile.Write(ref long, long)"/> and then sets
        /// a finished flag with <see cref="Volatile.Write(ref int, int)"/> as its last actions.
        /// <see cref="WaitForExit"/> reads the flag with <see cref="Volatile.Read(ref int)"/> before
        /// the timestamp, so every write the body made is visible to the caller once the wait
        /// returns true.
        /// </summary>
        public static Thread CreateWorker(Action body)
        {
            if (body == null)
            {
                throw new ArgumentNullException(nameof(body));
            }
            WorkerExit exit = new();
            Thread worker = new(() =>
            {
                try
                {
                    body();
                }
                finally
                {
                    Volatile.Write(ref exit.FinishedAtTimestamp, Stopwatch.GetTimestamp());
                    Volatile.Write(ref exit.Finished, 1);
                }
            })
            {
                IsBackground = true,
            };
            Exits.Add(worker, exit);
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
        /// Waits up to <paramref name="hardCap"/> for a released worker thread to finish, and returns
        /// whether it did. The worker records a finish timestamp and then publishes a finished flag
        /// as its last actions; the published flag is the witness, and the timestamp it carries makes
        /// the comparison exact. A native <see cref="Thread.Join(int)"/> and
        /// <see cref="Thread.IsAlive"/> are not the witness: a loaded IL2CPP player can delay native
        /// teardown past five seconds for a worker whose managed work was already done (#1479). The
        /// timestamp is compared with the cap, so a worker that finished just inside the cap passes
        /// even when the waiter observes it a poll later, and a worker that finished just after the
        /// cap fails even when it is observed inside a sleep. The worker must come from
        /// <see cref="CreateWorker"/>: its finished flag, read with acquire semantics, makes the
        /// worker's writes and timestamp visible to the caller. Each sleep is bounded by the time left,
        /// rounded up to a whole millisecond. A worker that is still running at the cap returns false,
        /// and <paramref name="diagnostic"/> then names its state and the time waited.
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
            if (!Exits.TryGetValue(worker, out WorkerExit exit))
            {
                throw new ArgumentException(
                    "Create the worker with ProgressJoin.CreateWorker so its writes are ordered before the wait returns.",
                    nameof(worker)
                );
            }
            long startedAt = Stopwatch.GetTimestamp();
            return WaitForExit(
                () =>
                {
                    if (Volatile.Read(ref exit.Finished) == 0)
                    {
                        return null;
                    }
                    long finishedAt = Volatile.Read(ref exit.FinishedAtTimestamp);
                    long ticks = startedAt < finishedAt ? finishedAt - startedAt : 0;
                    return ElapsedToTimeSpan(ticks, Stopwatch.Frequency);
                },
                milliseconds => worker.Join(milliseconds),
                () => worker.ThreadState.ToString(),
                () =>
                    ElapsedToTimeSpanFloor(
                        Stopwatch.GetTimestamp() - startedAt,
                        Stopwatch.Frequency
                    ),
                hardCap,
                out diagnostic
            );
        }

        internal static bool WaitForExit(
            Func<TimeSpan?> finishedAfter,
            Action<int> sleep,
            Func<string> describe,
            Func<TimeSpan> elapsed,
            TimeSpan hardCap,
            out string diagnostic
        )
        {
            int pollMilliseconds = PollMilliseconds(hardCap);
            while (true)
            {
                TimeSpan? finished = finishedAfter();
                if (finished.HasValue)
                {
                    return ReportCompletion(finished.Value, describe(), hardCap, out diagnostic);
                }
                TimeSpan waited = elapsed();
                TimeSpan remaining = hardCap - waited;
                if (remaining <= TimeSpan.Zero)
                {
                    finished = finishedAfter();
                    if (!finished.HasValue)
                    {
                        diagnostic =
                            $"The released worker is still running after {waited.TotalMilliseconds:0} ms "
                            + $"(cap {hardCap.TotalMilliseconds:0} ms, ThreadState {describe()}).";
                        return false;
                    }
                    return ReportCompletion(finished.Value, describe(), hardCap, out diagnostic);
                }
                sleep(
                    Math.Max(
                        1,
                        Math.Min(pollMilliseconds, (int)Math.Ceiling(remaining.TotalMilliseconds))
                    )
                );
            }
        }

        internal static TimeSpan ElapsedToTimeSpan(long elapsedTicks, long frequency)
        {
            return ConvertElapsed(elapsedTicks, frequency, roundUp: true);
        }

        internal static TimeSpan ElapsedToTimeSpanFloor(long elapsedTicks, long frequency)
        {
            return ConvertElapsed(elapsedTicks, frequency, roundUp: false);
        }

        private static TimeSpan ConvertElapsed(long elapsedTicks, long frequency, bool roundUp)
        {
            if (elapsedTicks <= 0 || frequency <= 0)
            {
                return TimeSpan.Zero;
            }
            long seconds = elapsedTicks / frequency;
            if ((TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond) < seconds)
            {
                return TimeSpan.MaxValue;
            }
            long remainder = elapsedTicks % frequency;
            long fractionalTicks = remainder * TimeSpan.TicksPerSecond;
            long extraTicks = roundUp
                ? (fractionalTicks + frequency - 1) / frequency
                : fractionalTicks / frequency;
            return TimeSpan.FromTicks(seconds * TimeSpan.TicksPerSecond + extraTicks);
        }

        private static bool ReportCompletion(
            TimeSpan finishedAfter,
            string state,
            TimeSpan hardCap,
            out string diagnostic
        )
        {
            if (finishedAfter <= hardCap)
            {
                diagnostic = string.Empty;
                return true;
            }
            diagnostic =
                $"The released worker finished {finishedAfter.TotalMilliseconds:0.###} ms into the wait "
                + $"(cap {hardCap.TotalMilliseconds:0.###} ms, ThreadState {state}).";
            return false;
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

        private sealed class WorkerExit
        {
            public int Finished;

            public long FinishedAtTimestamp;
        }
    }
}
