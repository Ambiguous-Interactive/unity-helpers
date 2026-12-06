// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Threading
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    public sealed class ProgressJoinTests
    {
        private const int ProgressingSteps = 12;
        private const int ProgressingStepMilliseconds = 15;
        private static readonly TimeSpan StallTimeout = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan GenerousHardCap = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan ShortHardCap = TimeSpan.FromMilliseconds(200);

        private static ProgressJoinResult StartAndJoin(
            bool useTasks,
            Action body,
            Func<long> progress,
            TimeSpan hardCap
        )
        {
            ProgressJoinResult result = StartAndJoin(
                useTasks,
                body,
                progress,
                hardCap,
                out Action awaitExit
            );
            awaitExit();
            return result;
        }

        private static ProgressJoinResult StartAndJoin(
            bool useTasks,
            Action body,
            Func<long> progress,
            TimeSpan hardCap,
            out Action awaitExit
        )
        {
            if (useTasks)
            {
                Task task = Task.Run(body);
                awaitExit = () => task.Wait(GenerousHardCap);
                return ProgressJoin.WaitAll(new[] { task }, progress, StallTimeout, hardCap);
            }

            Thread thread = new(() => body()) { IsBackground = true };
            thread.Start();
            awaitExit = () => thread.Join(GenerousHardCap);
            return ProgressJoin.JoinAll(new[] { thread }, progress, StallTimeout, hardCap);
        }

        private static void IgnoreWithoutWorkerThreads()
        {
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            Assert.Ignore("This player does not support worker threads.");
#endif
        }

        [TestCase(false, TestName = "ProgressingWorker.Threads.Completes")]
        [TestCase(true, TestName = "ProgressingWorker.Tasks.Completes")]
        public void AWorkerThatKeepsProgressingPastTheStallTimeoutCompletes(bool useTasks)
        {
            IgnoreWithoutWorkerThreads();
            long steps = 0;
            Action body = () =>
            {
                for (int step = 0; step < ProgressingSteps; ++step)
                {
                    Thread.Sleep(ProgressingStepMilliseconds);
                    Interlocked.Increment(ref steps);
                }
            };

            ProgressJoinResult result = StartAndJoin(
                useTasks,
                body,
                () => Interlocked.Read(ref steps),
                GenerousHardCap
            );

            Assert.That(result.Completed, Is.True, result.ToString());
            Assert.That(result.Stalled, Is.False, result.ToString());
            Assert.That(result.HardCapExceeded, Is.False, result.ToString());
            Assert.That(Interlocked.Read(ref steps), Is.EqualTo(ProgressingSteps));
            Assert.That(result.Elapsed, Is.GreaterThan(StallTimeout), result.ToString());
            Assert.That(result.PendingWorkers, Is.Empty);
        }

        [TestCase(false, TestName = "ProgressingWorker.Threads.PlainJoinTimesOut")]
        [TestCase(true, TestName = "ProgressingWorker.Tasks.PlainWaitTimesOut")]
        public void AFixedJoinOfTheStallTimeoutRejectsTheSameProgressingWorker(bool useTasks)
        {
            IgnoreWithoutWorkerThreads();
            long steps = 0;
            Action body = () =>
            {
                for (int step = 0; step < ProgressingSteps; ++step)
                {
                    Thread.Sleep(ProgressingStepMilliseconds);
                    Interlocked.Increment(ref steps);
                }
            };

            bool joinedInTime;
            if (useTasks)
            {
                Task worker = Task.Run(body);
                joinedInTime = worker.Wait(StallTimeout);
                worker.Wait(GenerousHardCap);
            }
            else
            {
                Thread worker = new(() => body()) { IsBackground = true };
                worker.Start();
                joinedInTime = worker.Join(StallTimeout);
                worker.Join(GenerousHardCap);
            }

            Assert.That(
                joinedInTime,
                Is.False,
                "A fixed deadline equal to the stall timeout must fail a worker that is still progressing."
            );
            Assert.That(Interlocked.Read(ref steps), Is.EqualTo(ProgressingSteps));
        }

        [TestCase(false, TestName = "BlockedWorker.Threads.ReportsStall")]
        [TestCase(true, TestName = "BlockedWorker.Tasks.ReportsStall")]
        public void AWorkerThatStopsProgressingIsReportedAsStalledBeforeTheHardCap(bool useTasks)
        {
            IgnoreWithoutWorkerThreads();
            using ManualResetEventSlim release = new(false);
            long steps = 0;
            Action body = () =>
            {
                Interlocked.Increment(ref steps);
                release.Wait(GenerousHardCap);
            };
            Thread thread = null;
            Task task = null;
            ProgressJoinResult result;
            try
            {
                if (useTasks)
                {
                    task = Task.Run(body);
                    result = ProgressJoin.WaitAll(
                        new[] { task },
                        () => Interlocked.Read(ref steps),
                        StallTimeout,
                        GenerousHardCap
                    );
                }
                else
                {
                    thread = new Thread(() => body()) { IsBackground = true };
                    thread.Start();
                    result = ProgressJoin.JoinAll(
                        new[] { thread },
                        () => Interlocked.Read(ref steps),
                        StallTimeout,
                        GenerousHardCap
                    );
                }
            }
            finally
            {
                release.Set();
                thread?.Join(GenerousHardCap);
                task?.Wait(GenerousHardCap);
            }

            Assert.That(result.Completed, Is.False, result.ToString());
            Assert.That(result.Stalled, Is.True, result.ToString());
            Assert.That(result.HardCapExceeded, Is.False, result.ToString());
            Assert.That(result.Elapsed, Is.GreaterThanOrEqualTo(StallTimeout), result.ToString());
            Assert.That(result.Elapsed, Is.LessThan(GenerousHardCap), result.ToString());
            Assert.That(result.TimeSinceProgress, Is.GreaterThanOrEqualTo(StallTimeout));
            Assert.That(result.PendingWorkers, Is.EqualTo(new[] { 0 }));
            Assert.That(thread == null || !thread.IsAlive, Is.True, "The thread leaked.");
            Assert.That(task == null || task.IsCompleted, Is.True, "The task leaked.");
        }

        [TestCase(false, TestName = "EndlessWorker.Threads.HitsHardCap")]
        [TestCase(true, TestName = "EndlessWorker.Tasks.HitsHardCap")]
        public void AWorkerThatProgressesForeverHitsTheHardCap(bool useTasks)
        {
            IgnoreWithoutWorkerThreads();
            long steps = 0;
            int stop = 0;
            Action body = () =>
            {
                while (Volatile.Read(ref stop) == 0)
                {
                    Interlocked.Increment(ref steps);
                    Thread.Sleep(1);
                }
            };
            ProgressJoinResult result;
            try
            {
                result = StartAndJoin(
                    useTasks,
                    body,
                    () => Interlocked.Read(ref steps),
                    ShortHardCap,
                    out Action awaitExit
                );
                Volatile.Write(ref stop, 1);
                awaitExit();
            }
            finally
            {
                Volatile.Write(ref stop, 1);
            }

            Assert.That(result.Completed, Is.False, result.ToString());
            Assert.That(result.HardCapExceeded, Is.True, result.ToString());
            Assert.That(result.Stalled, Is.False, result.ToString());
            Assert.That(result.Elapsed, Is.GreaterThanOrEqualTo(ShortHardCap), result.ToString());
            Assert.That(result.LastProgress, Is.GreaterThan(0));
            Assert.That(result.PendingWorkers, Is.EqualTo(new[] { 0 }));
        }

        [Test]
        public void FinishedAndNeverStartedWorkersCountAsComplete()
        {
            ProgressJoinResult threads = ProgressJoin.JoinAll(
                new Thread[] { null, new Thread(() => { }) },
                () => 0,
                StallTimeout,
                GenerousHardCap
            );
            ProgressJoinResult tasks = ProgressJoin.WaitAll(
                new[] { Task.CompletedTask, Task.FromException(new InvalidOperationException()) },
                () => 0,
                StallTimeout,
                GenerousHardCap
            );

            Assert.That(threads.Completed, Is.True, threads.ToString());
            Assert.That(tasks.Completed, Is.True, tasks.ToString());
        }

        [Test]
        public void AHardCapShorterThanTheStallTimeoutIsRefused()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ProgressStallWatch(() => 0, StallTimeout, StallTimeout - TimeSpan.FromTicks(1))
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ProgressStallWatch(() => 0, TimeSpan.Zero, GenerousHardCap)
            );
            Assert.Throws<ArgumentNullException>(() =>
                new ProgressStallWatch(null, StallTimeout, GenerousHardCap)
            );
        }
    }
}
