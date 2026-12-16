// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Threading
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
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

        private static (
            ProgressJoinResult Result,
            bool WorkerExited,
            string Leak
        ) JoinBlockedWorker(
            bool useTasks,
            Func<long> progress,
            TimeSpan hardCap,
            ManualResetEventSlim release
        )
        {
            Thread thread = null;
            Task task = null;
            ProgressJoinResult result;
            try
            {
                if (useTasks)
                {
                    task = Task.Run(() => release.Wait(GenerousHardCap));
                    result = ProgressJoin.WaitAll(new[] { task }, progress, StallTimeout, hardCap);
                }
                else
                {
                    thread = ProgressJoin.CreateWorker(() => release.Wait(GenerousHardCap));
                    thread.Start();
                    result = ProgressJoin.JoinAll(
                        new[] { thread },
                        progress,
                        StallTimeout,
                        hardCap
                    );
                }
            }
            finally
            {
                release.Set();
            }

            string leak = string.Empty;
            bool exited = useTasks
                ? task.Wait(GenerousHardCap)
                : ProgressJoin.WaitForExit(thread, GenerousHardCap, out leak);
            return (result, exited, leak);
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
            using ManualResetEventSlim release = new(false);
            /*
                The helper's Restart reads the probe once and only then starts its own clock, so the
                release clock starts on the second call, the first poll. Starting it earlier would let
                a pause between those two steps shorten the measured wait below the stall timeout.
            */
            Stopwatch sinceStart = new();
            TimeSpan releaseAfter = TimeSpan.FromTicks(StallTimeout.Ticks * 2);
            long polls = 0;
            Func<long> progressThenRelease = () =>
            {
                long call = Interlocked.Increment(ref polls);
                if (2 <= call && !sinceStart.IsRunning)
                {
                    sinceStart.Start();
                }
                if (sinceStart.IsRunning && releaseAfter <= sinceStart.Elapsed)
                {
                    release.Set();
                }
                return call;
            };

            (ProgressJoinResult result, bool workerExited, string leak) = JoinBlockedWorker(
                useTasks,
                progressThenRelease,
                GenerousHardCap,
                release
            );

            Assert.That(result.Completed, Is.True, result.ToString());
            Assert.That(result.Stalled, Is.False, result.ToString());
            Assert.That(result.HardCapExceeded, Is.False, result.ToString());
            Assert.That(result.Elapsed, Is.GreaterThan(StallTimeout), result.ToString());
            Assert.That(result.PendingWorkers, Is.Empty);
            Assert.That(workerExited, Is.True, $"The released worker leaked. {leak}");
        }

        [TestCase(false, TestName = "ProgressingWorker.Threads.PlainJoinTimesOut")]
        [TestCase(true, TestName = "ProgressingWorker.Tasks.PlainWaitTimesOut")]
        public void AFixedJoinOfTheStallTimeoutRejectsTheSameProgressingWorker(bool useTasks)
        {
            IgnoreWithoutWorkerThreads();
            long steps = 0;
            /*
                The worker cannot finish until the timed call has returned, however long the caller
                pauses before it: it waits without a timeout, and the finally block always releases
                it. The event is disposed only once the worker has exited, so a worker that outlasts
                the bounded cleanup wait never touches a disposed event.
            */
            ManualResetEventSlim timedCallReturned = new(false);
            Action body = () =>
            {
                for (int step = 0; step < ProgressingSteps; ++step)
                {
                    Thread.Sleep(ProgressingStepMilliseconds);
                    Interlocked.Increment(ref steps);
                }
                timedCallReturned.Wait();
            };

            bool joinedInTime = false;
            bool workerExited = false;
            string leak = string.Empty;
            Task task = null;
            Thread thread = null;
            try
            {
                if (useTasks)
                {
                    task = Task.Run(body);
                    joinedInTime = task.Wait(StallTimeout);
                }
                else
                {
                    Thread started = ProgressJoin.CreateWorker(() => body());
                    started.Start();
                    thread = started;
                    joinedInTime = thread.Join(StallTimeout);
                }
            }
            finally
            {
                timedCallReturned.Set();
                if (task != null)
                {
                    workerExited = task.Wait(GenerousHardCap);
                }
                else if (thread != null)
                {
                    workerExited = ProgressJoin.WaitForExit(thread, GenerousHardCap, out leak);
                }
                else
                {
                    workerExited = true;
                }

                if (workerExited)
                {
                    timedCallReturned.Dispose();
                }
            }

            Assert.That(
                joinedInTime,
                Is.False,
                "A fixed deadline equal to the stall timeout must fail a worker that is still progressing."
            );
            Assert.That(workerExited, Is.True, $"The released worker leaked. {leak}");
            Assert.That(Interlocked.Read(ref steps), Is.EqualTo(ProgressingSteps));
        }

        [TestCase(false, TestName = "BlockedWorker.Threads.ReportsStall")]
        [TestCase(true, TestName = "BlockedWorker.Tasks.ReportsStall")]
        public void AWorkerThatStopsProgressingIsReportedAsStalledBeforeTheHardCap(bool useTasks)
        {
            IgnoreWithoutWorkerThreads();
            using ManualResetEventSlim release = new(false);

            (ProgressJoinResult result, bool workerExited, string leak) = JoinBlockedWorker(
                useTasks,
                () => 0,
                GenerousHardCap,
                release
            );

            Assert.That(result.Completed, Is.False, result.ToString());
            Assert.That(result.Stalled, Is.True, result.ToString());
            Assert.That(result.HardCapExceeded, Is.False, result.ToString());
            Assert.That(result.Elapsed, Is.GreaterThanOrEqualTo(StallTimeout), result.ToString());
            /*
                A CPU-starved player can overshoot the stall timeout before the waiter polls again; the
                contract is that the stall is reported before the hard cap, not within a tight wall-clock
                multiple of the poll deadline.
            */
            Assert.That(result.Elapsed, Is.LessThan(GenerousHardCap), result.ToString());
            Assert.That(result.TimeSinceProgress, Is.GreaterThanOrEqualTo(StallTimeout));
            Assert.That(result.PendingWorkers, Is.EqualTo(new[] { 0 }));
            Assert.That(workerExited, Is.True, $"The released worker leaked. {leak}");
        }

        [TestCase(false, TestName = "EndlessWorker.Threads.HitsHardCap")]
        [TestCase(true, TestName = "EndlessWorker.Tasks.HitsHardCap")]
        public void AWorkerThatProgressesForeverHitsTheHardCap(bool useTasks)
        {
            IgnoreWithoutWorkerThreads();
            using ManualResetEventSlim release = new(false);
            long polls = 0;

            (ProgressJoinResult result, bool workerExited, string leak) = JoinBlockedWorker(
                useTasks,
                () => Interlocked.Increment(ref polls),
                ShortHardCap,
                release
            );

            Assert.That(result.Completed, Is.False, result.ToString());
            Assert.That(result.HardCapExceeded, Is.True, result.ToString());
            Assert.That(result.Stalled, Is.False, result.ToString());
            Assert.That(result.Elapsed, Is.GreaterThanOrEqualTo(ShortHardCap), result.ToString());
            Assert.That(result.LastProgress, Is.GreaterThan(1));
            Assert.That(result.PendingWorkers, Is.EqualTo(new[] { 0 }));
            Assert.That(workerExited, Is.True, $"The released worker leaked. {leak}");
        }

        [Test]
        public void FinishedWorkersCountAsComplete()
        {
            IgnoreWithoutWorkerThreads();
            Thread finishedThread = new(() => { }) { IsBackground = true };
            finishedThread.Start();
            finishedThread.Join(GenerousHardCap);

            ProgressJoinResult threads = ProgressJoin.JoinAll(
                new[] { finishedThread },
                () => 0,
                StallTimeout,
                GenerousHardCap
            );
            ProgressJoinResult tasks = ProgressJoin.WaitAll(
                new[] { Task.CompletedTask },
                () => 0,
                StallTimeout,
                GenerousHardCap
            );

            Assert.That(threads.Completed, Is.True, threads.ToString());
            Assert.That(tasks.Completed, Is.True, tasks.ToString());
        }

        [Test]
        public void AFaultedTaskIsRethrownOnceEveryTaskHasFinished()
        {
            Task[] workers =
            {
                Task.CompletedTask,
                Task.FromException(new InvalidOperationException()),
            };

            AggregateException thrown = Assert.Throws<AggregateException>(() =>
                ProgressJoin.WaitAll(workers, () => 0, StallTimeout, GenerousHardCap)
            );

            Assert.That(thrown.InnerException, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void WaitingOnNothingIsRefused()
        {
            Func<long> progress = () => 0;

            Assert.Throws<ArgumentNullException>(() =>
                ProgressJoin.JoinAll(null, progress, StallTimeout, GenerousHardCap)
            );
            Assert.Throws<ArgumentNullException>(() =>
                ProgressJoin.WaitAll(null, progress, StallTimeout, GenerousHardCap)
            );
            Assert.Throws<ArgumentException>(() =>
                ProgressJoin.JoinAll(new Thread[0], progress, StallTimeout, GenerousHardCap)
            );
            Assert.Throws<ArgumentException>(() =>
                ProgressJoin.WaitAll(new Task[0], progress, StallTimeout, GenerousHardCap)
            );
            Assert.Throws<ArgumentException>(() =>
                ProgressJoin.JoinAll(new Thread[1], progress, StallTimeout, GenerousHardCap)
            );
            Assert.Throws<ArgumentException>(() =>
                ProgressJoin.WaitAll(new Task[1], progress, StallTimeout, GenerousHardCap)
            );
            Assert.Throws<ArgumentException>(() =>
                ProgressJoin.JoinAll(
                    new[] { new Thread(() => { }) },
                    progress,
                    StallTimeout,
                    GenerousHardCap
                )
            );
            Assert.Throws<ArgumentException>(() =>
                ProgressJoin.WaitAll(
                    new[] { new Task(() => { }) },
                    progress,
                    StallTimeout,
                    GenerousHardCap
                )
            );
        }

        [TestCase(0, TestName = "WaitForExit.AlreadyFinished.ReturnsWithoutSleeping")]
        [TestCase(1, TestName = "WaitForExit.FinishesAfterOnePoll.Exited")]
        [TestCase(3, TestName = "WaitForExit.FinishesAfterThreePolls.Exited")]
        public void WaitForExitAcceptsAWorkerThatFinishedOnALaterPoll(int pollsBeforeFinish)
        {
            /*
                Every native wait here "times out" (returns at once), as Thread.Join did for an
                IL2CPP worker whose IsAlive was already false (#1479). The recorded finish is the
                witness, so a late poll must not call the worker leaked.
            */
            int polls = 0;
            int sleeps = 0;

            bool exited = ProgressJoin.WaitForExit(
                () => polls++ < pollsBeforeFinish ? null : TimeSpan.Zero,
                _ => sleeps++,
                () => "Running",
                () => TimeSpan.Zero,
                GenerousHardCap,
                out string diagnostic
            );

            Assert.That(exited, Is.True, diagnostic);
            Assert.That(diagnostic, Is.Empty);
            Assert.That(sleeps, Is.EqualTo(pollsBeforeFinish));
        }

        [Test]
        public void WaitForExitReportsAWorkerStillRunningAtTheCap()
        {
            int sleeps = 0;

            bool exited = ProgressJoin.WaitForExit(
                () => null,
                _ => sleeps++,
                () => "WaitSleepJoin",
                () => TimeSpan.Zero,
                TimeSpan.Zero,
                out string diagnostic
            );

            Assert.That(exited, Is.False);
            Assert.That(sleeps, Is.Zero);
            Assert.That(diagnostic, Does.Contain("still running"));
            Assert.That(diagnostic, Does.Contain("WaitSleepJoin"));
            Assert.That(diagnostic, Does.Contain("cap 0 ms"));
        }

        [Test]
        public void WaitForExitRefusesAMissingOrUnstartedWorker()
        {
            Assert.Throws<ArgumentNullException>(() =>
                ProgressJoin.WaitForExit(null, GenerousHardCap, out _)
            );
            Assert.Throws<ArgumentException>(() =>
                ProgressJoin.WaitForExit(new Thread(() => { }), GenerousHardCap, out _)
            );
        }

        [Test]
        public void WaitForExitSeesAReleasedThreadStop()
        {
            IgnoreWithoutWorkerThreads();
            ManualResetEventSlim release = new(false);
            int observed = 0;
            Thread worker = ProgressJoin.CreateWorker(() =>
            {
                release.Wait();
                observed = 42;
            });
            worker.Start();

            bool exitedWhileBlocked = false;
            string blocked = string.Empty;
            bool exited = false;
            string leak = string.Empty;
            try
            {
                exitedWhileBlocked = ProgressJoin.WaitForExit(worker, ShortHardCap, out blocked);
            }
            finally
            {
                release.Set();
                exited = ProgressJoin.WaitForExit(worker, GenerousHardCap, out leak);
                if (exited)
                {
                    release.Dispose();
                }
            }

            Assert.That(exitedWhileBlocked, Is.False, "A blocked worker must count as running.");
            Assert.That(blocked, Does.Contain("still running"));
            Assert.That(exited, Is.True, leak);
            Assert.That(observed, Is.EqualTo(42), "The worker's last write must be visible.");
        }

        [Test]
        public void WaitForExitRefusesAThreadWithoutAFinishedFlag()
        {
            IgnoreWithoutWorkerThreads();
            Thread plain = new(() => { }) { IsBackground = true };
            plain.Start();
            try
            {
                ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                    ProgressJoin.WaitForExit(plain, GenerousHardCap, out _)
                );
                Assert.That(refused.Message, Does.Contain(nameof(ProgressJoin.CreateWorker)));
            }
            finally
            {
                plain.Join(GenerousHardCap);
            }
        }

        [Test]
        public void WaitForExitNeverSleepsPastTheCap()
        {
            /*
                The clock advances only by the sleeps the helper asks for, so the result does not
                depend on the scheduler. A 30 ms cap polls every 7 ms; an unbounded last poll
                would ask for 7 ms with 2 ms left.
            */
            TimeSpan now = TimeSpan.Zero;
            TimeSpan cap = TimeSpan.FromMilliseconds(30);
            List<int> requests = new();

            bool exited = ProgressJoin.WaitForExit(
                () => null,
                milliseconds =>
                {
                    Assert.That(
                        milliseconds,
                        Is.LessThanOrEqualTo((cap - now).TotalMilliseconds),
                        "A sleep was longer than the time left before the cap."
                    );
                    requests.Add(milliseconds);
                    now += TimeSpan.FromMilliseconds(milliseconds);
                },
                () => "Running",
                () => now,
                cap,
                out string diagnostic
            );

            Assert.That(exited, Is.False, diagnostic);
            Assert.That(now, Is.EqualTo(cap));
            Assert.That(requests, Is.EqualTo(new[] { 7, 7, 7, 7, 2 }));
        }

        [Test]
        public void WaitForExitFailsAWorkerThatOutlivesTheCap()
        {
            /*
                The worker stops half a millisecond after the cap. The recorded finish must be
                compared with the cap, not with when the waiter noticed it.
            */
            TimeSpan now = TimeSpan.Zero;
            TimeSpan cap = TimeSpan.FromMilliseconds(30);
            TimeSpan stopsAt = cap + TimeSpan.FromMilliseconds(0.5);

            bool exited = ProgressJoin.WaitForExit(
                () => now < stopsAt ? null : stopsAt,
                milliseconds => now += TimeSpan.FromMilliseconds(milliseconds),
                () => "Running",
                () => now,
                cap,
                out string diagnostic
            );

            Assert.That(exited, Is.False, "A worker alive at the cap must not pass.");
            Assert.That(diagnostic, Does.Contain("still running"));
        }

        [Test]
        public void WaitForExitAcceptsAWorkerThatFinishedExactlyAtTheCapWhenObservedLater()
        {
            /*
                The worker finished at the cap, but the waiter only observes it after an overlong
                sleep. The recorded timestamp, not the observation time, decides.
            */
            TimeSpan now = TimeSpan.FromMilliseconds(45);
            TimeSpan cap = TimeSpan.FromMilliseconds(30);

            bool exited = ProgressJoin.WaitForExit(
                () => cap,
                _ => Assert.Fail("A finished worker must return before sleeping."),
                () => "Running",
                () => now,
                cap,
                out string diagnostic
            );

            Assert.That(exited, Is.True, diagnostic);
            Assert.That(diagnostic, Is.Empty);
        }

        [Test]
        public void WaitForExitFailsAWorkerThatFinishedOneTickAfterTheCap()
        {
            TimeSpan cap = TimeSpan.FromMilliseconds(30);
            TimeSpan finishedAt = cap + TimeSpan.FromTicks(1);

            bool exited = ProgressJoin.WaitForExit(
                () => finishedAt,
                _ => { },
                () => "Running",
                () => TimeSpan.Zero,
                cap,
                out string diagnostic
            );

            Assert.That(exited, Is.False, "A finish after the cap must not pass.");
            Assert.That(diagnostic, Does.Contain("finished"));
        }

        [TestCase(30_000_000L, 1_000_000_000L, 300_000L)]
        [TestCase(30_000_001L, 1_000_000_000L, 300_001L)]
        [TestCase(1L, 1_000_000_000L, 1L)]
        [TestCase(0L, 1_000_000_000L, 0L)]
        public void ElapsedStopwatchTicksRoundUpToTheNextTimeSpanTick(
            long elapsedTicks,
            long frequency,
            long expectedTimeSpanTicks
        )
        {
            Assert.That(
                ProgressJoin.ElapsedToTimeSpan(elapsedTicks, frequency).Ticks,
                Is.EqualTo(expectedTimeSpanTicks)
            );
        }

        [TestCase(29_999_999L, 1_000_000_000L, 299_999L)]
        [TestCase(30_000_000L, 1_000_000_000L, 300_000L)]
        [TestCase(1L, 1_000_000_000L, 0L)]
        public void ElapsedStopwatchTicksFloorToThePreviousTimeSpanTick(
            long elapsedTicks,
            long frequency,
            long expectedTimeSpanTicks
        )
        {
            Assert.That(
                ProgressJoin.ElapsedToTimeSpanFloor(elapsedTicks, frequency).Ticks,
                Is.EqualTo(expectedTimeSpanTicks)
            );
        }

        [Test]
        public void WaitForExitFailsAFinishOneStopwatchTickAfterTheCap()
        {
            /*
                A 1 GHz Stopwatch gives 1 ns per tick, finer than TimeSpan's 100 ns. Rounding
                the finish up keeps a 1 ns overshoot on the failing side of a 30 ms cap.
            */
            TimeSpan cap = TimeSpan.FromMilliseconds(30);
            TimeSpan finished = ProgressJoin.ElapsedToTimeSpan(30_000_001L, 1_000_000_000L);

            bool exited = ProgressJoin.WaitForExit(
                () => finished,
                _ => { },
                () => "Running",
                () => TimeSpan.Zero,
                cap,
                out string diagnostic
            );

            Assert.That(exited, Is.False, diagnostic);
            Assert.That(diagnostic, Does.Contain("finished"));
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
