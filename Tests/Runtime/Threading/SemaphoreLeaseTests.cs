// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Threading
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Threading;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    public sealed class SemaphoreLeaseTests : CommonTestBase
    {
        private const int RendezvousPollMilliseconds = 50;

        /*
            The concurrent workers use a 120s progress hard cap, which is longer than the assembly's
            default 60s NUnit timeout; give both concurrent cases headroom so their bounded join
            reports its own failure diagnostics instead of being aborted by the assembly timeout.
        */
        private const int WorkerHardCapMilliseconds = 120_000;
        private const int WorkerTestTimeoutMilliseconds = WorkerHardCapMilliseconds + 60_000;
        private static readonly TimeSpan NoWait = TimeSpan.Zero;
        private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(50);
        private static readonly TimeSpan WorkerStallTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan WorkerHardCap = TimeSpan.FromMilliseconds(
            WorkerHardCapMilliseconds
        );

        /*
            Waits at the round barrier while the round is still moving: a slow peer that keeps completing
            acquisitions is waited for, while a peer that has stopped, or a round in which nobody has
            advanced for the stall timeout, fails the rendezvous instead of hanging it.
        */
        private static bool TryRendezvous(
            Barrier rendezvous,
            ProgressStallWatch roundWatch,
            ref int stoppedWorkers
        )
        {
            roundWatch.Restart();
            while (!rendezvous.SignalAndWait(RendezvousPollMilliseconds))
            {
                if (
                    Volatile.Read(ref stoppedWorkers) != 0
                    || roundWatch.HasExpired(rendezvous.CurrentPhaseNumber)
                )
                {
                    return false;
                }
            }
            return true;
        }

        [Test]
        public void AcquireTakesThePermitAndDisposeReturnsIt()
        {
            using SemaphoreSlim semaphore = new(1, 1);

            using (SemaphoreLease lease = semaphore.Acquire())
            {
                Assert.IsTrue(lease.IsHeld);
                Assert.AreEqual(0, semaphore.CurrentCount);
            }

            Assert.AreEqual(1, semaphore.CurrentCount);
        }

        [Test]
        public void DisposingTwiceReturnsOnlyOnePermit()
        {
            using SemaphoreSlim semaphore = new(1, 1);
            SemaphoreLease lease = semaphore.Acquire();

            lease.Dispose();
            lease.Dispose();

            /*
                The second release would raise the count above the semaphore's maximum and let two callers into
                a section built for one.
            */
            Assert.AreEqual(1, semaphore.CurrentCount);
            Assert.IsFalse(lease.IsHeld);
        }

        [Test]
        public void ADefaultLeaseIsNotHeldAndDisposesHarmlessly()
        {
            SemaphoreLease lease = default;

            Assert.IsFalse(lease.IsHeld);
            Assert.DoesNotThrow(() => lease.Dispose());
        }

        [Test]
        public void DisposingALeaseWhoseSemaphoreIsGoneDoesNotThrow()
        {
            SemaphoreSlim semaphore = new(1, 1);
            SemaphoreLease lease = semaphore.Acquire();
            semaphore.Dispose();

            Assert.DoesNotThrow(() => lease.Dispose());
            Assert.IsFalse(lease.IsHeld);
        }

        [Test]
        public void StrayReleaseWhileLeaseIsHeldThrowsOnDisposal()
        {
            using SemaphoreSlim semaphore = new(1, 1);
            SemaphoreLease lease = semaphore.Acquire();
            semaphore.Release();

            Assert.Throws<SemaphoreFullException>(() => lease.Dispose());
            Assert.IsFalse(lease.IsHeld);
            Assert.AreEqual(1, semaphore.CurrentCount);
        }

        [Test]
        public void ADisposedSemaphoreDoesNotMaskTheCallersException()
        {
            SemaphoreSlim semaphore = new(1, 1);

            /*
                The whole point of never throwing from Dispose: this runs from the `finally` of the using, so a
                throw there would replace the caller's real failure with a confusing one.
            */
            InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
            {
                using (semaphore.Acquire())
                {
                    semaphore.Dispose();
                    throw new InvalidOperationException("the real failure");
                }
            });

            Assert.AreEqual("the real failure", thrown.Message);
        }

        [Test]
        public void DisposingACopiedLeaseReleasesOnceWhenTheMaximumIsExplicit()
        {
            using SemaphoreSlim semaphore = new(1, 1);
            SemaphoreLease lease = semaphore.Acquire();
            SemaphoreLease copy = lease;

            lease.Dispose();

            // An explicit semaphore maximum formerly hid duplicate release behind a swallowed exception.
            Assert.DoesNotThrow(() => copy.Dispose());
            Assert.AreEqual(1, semaphore.CurrentCount);
        }

        /*
            The implicit maximum allows duplicate release without throwing; shared lease state must prevent
            admitting extra callers.
        */
        [Test]
        public void DisposingACopiedLeaseDoesNotInflateACountWithNoExplicitMaximum()
        {
            using SemaphoreSlim semaphore = new(1);
            SemaphoreLease lease = semaphore.Acquire();
            SemaphoreLease copy = lease;

            lease.Dispose();
            copy.Dispose();

            Assert.AreEqual(1, semaphore.CurrentCount);
        }

        [TestCase(2)]
        [TestCase(5)]
        [TestCase(16)]
        public void ManyCopiesOfALeaseStillReleaseOnce(int copies)
        {
            using SemaphoreSlim semaphore = new(1);
            SemaphoreLease lease = semaphore.Acquire();
            List<SemaphoreLease> duplicates = new(copies);
            for (int i = 0; i < copies; ++i)
            {
                duplicates.Add(lease);
            }

            lease.Dispose();
            foreach (SemaphoreLease duplicate in duplicates)
            {
                duplicate.Dispose();
            }

            Assert.AreEqual(1, semaphore.CurrentCount);
        }

        [Test]
        public void ACopyReportsNotHeldOnceAnotherCopyHasReleased()
        {
            using SemaphoreSlim semaphore = new(1, 1);
            SemaphoreLease lease = semaphore.Acquire();
            SemaphoreLease copy = lease;

            Assert.IsTrue(copy.IsHeld);

            lease.Dispose();

            Assert.IsFalse(copy.IsHeld);
            Assert.IsFalse(lease.IsHeld);
        }

        [Test]
        public void TryAcquireTakesAFreePermit()
        {
            using SemaphoreSlim semaphore = new(1, 1);

            bool acquired = semaphore.TryAcquire(out SemaphoreLease lease);

            Assert.IsTrue(acquired);
            Assert.IsTrue(lease.IsHeld);
            Assert.AreEqual(0, semaphore.CurrentCount);
            lease.Dispose();
            Assert.AreEqual(1, semaphore.CurrentCount);
        }

        [Test]
        public void TryAcquireReportsFailureWhenNoPermitIsFree()
        {
            using SemaphoreSlim semaphore = new(1, 1);
            using SemaphoreLease held = semaphore.Acquire();

            bool acquired = semaphore.TryAcquire(NoWait, out SemaphoreLease lease);

            Assert.IsFalse(acquired);
            Assert.IsFalse(lease.IsHeld);

            lease.Dispose();
            Assert.AreEqual(0, semaphore.CurrentCount);
        }

        [Test]
        public void TryAcquireReportsFailureWhenTheTimeoutElapses()
        {
            using SemaphoreSlim semaphore = new(1, 1);
            using SemaphoreLease held = semaphore.Acquire();

            bool acquired = semaphore.TryAcquire(ShortWait, out SemaphoreLease lease);

            Assert.IsFalse(acquired);
            Assert.IsFalse(lease.IsHeld);
        }

        [Test]
        public void TryAcquireOnANullSemaphoreReportsFailureWithoutThrowing()
        {
            SemaphoreSlim semaphore = null;

            bool acquired = semaphore.TryAcquire(NoWait, out SemaphoreLease lease);

            Assert.IsFalse(acquired);
            Assert.IsFalse(lease.IsHeld);
        }

        [Test]
        public void AcquireOnANullSemaphoreThrowsRatherThanHandingBackAnUnheldLease()
        {
            SemaphoreSlim semaphore = null;

            Assert.Throws<ArgumentNullException>(() => semaphore.Acquire());
        }

        [Test, Timeout(WorkerTestTimeoutMilliseconds)]
        public void ConcurrentLeasesSerializeTheCriticalSection()
        {
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            Assert.Ignore("This player does not support worker threads.");
#else
            using SemaphoreSlim semaphore = new(1, 1);
            const int workerCount = 8;
            const int incrementsPerWorker = 500;
            int unguardedCounter = 0;

            Task[] workers = new Task[workerCount];
            for (int worker = 0; worker < workerCount; ++worker)
            {
                workers[worker] = Task.Run(() =>
                {
                    for (int i = 0; i < incrementsPerWorker; ++i)
                    {
                        using (semaphore.Acquire())
                        {
                            // Deliberately not Interlocked: the lease is what must make this safe.
                            int read = unguardedCounter;
                            Thread.Yield();
                            unguardedCounter = read + 1;
                        }
                    }
                });
            }

            ProgressJoinResult joined = ProgressJoin.WaitAll(
                workers,
                () => Volatile.Read(ref unguardedCounter),
                WorkerStallTimeout,
                WorkerHardCap
            );

            Assert.That(joined.Completed, Is.True, $"Workers did not finish: {joined}.");
            Assert.AreEqual(workerCount * incrementsPerWorker, unguardedCounter);
            Assert.AreEqual(1, semaphore.CurrentCount);
#endif
        }

        [TestCase(2)]
        [TestCase(8)]
        [Timeout(WorkerTestTimeoutMilliseconds)]
        public void ConcurrentIndependentSemaphoresPreserveLeaseOwnership(int workerCount)
        {
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            Assert.Ignore("This player does not support worker threads.");
#else
            const int iterations = 5000;
            const int acquisitionsPerRound = 100;
            using CountdownEvent ready = new(workerCount);
            using ManualResetEventSlim start = new(false);
            using Barrier rendezvous = new(workerCount);
            int lost = 0;
            int roundTimeouts = 0;
            int completed = 0;
            int stoppedWorkers = 0;
            Exception workerFailure = null;
            Func<long> completedProbe = () => Volatile.Read(ref completed);
            Thread[] workers = new Thread[workerCount];
            for (int worker = 0; worker < workerCount; ++worker)
            {
                workers[worker] = new Thread(() =>
                {
                    int workerCompleted = 0;
                    try
                    {
                        ProgressStallWatch roundWatch = new(
                            completedProbe,
                            WorkerStallTimeout,
                            WorkerHardCap
                        );
                        using SemaphoreSlim semaphore = new(1, 1);
                        ready.Signal();
                        if (!start.Wait(5000))
                        {
                            Interlocked.Increment(ref lost);
                            return;
                        }
                        for (int i = 0; i < iterations; ++i)
                        {
                            if (!semaphore.TryAcquire(NoWait, out SemaphoreLease lease))
                            {
                                Interlocked.Increment(ref lost);
                                break;
                            }
                            // Hold one lease per worker together at each round boundary.
                            if (
                                i % acquisitionsPerRound == 0
                                && !TryRendezvous(rendezvous, roundWatch, ref stoppedWorkers)
                            )
                            {
                                lease.Dispose();
                                Interlocked.Increment(ref roundTimeouts);
                                break;
                            }
                            bool held = lease.IsHeld;
                            lease.Dispose();
                            if (!held || semaphore.CurrentCount != 1)
                            {
                                Interlocked.Increment(ref lost);
                                break;
                            }
                            Interlocked.Increment(ref completed);
                            ++workerCompleted;
                        }
                    }
                    catch (Exception exception)
                    {
                        Interlocked.CompareExchange(ref workerFailure, exception, null);
                    }
                    finally
                    {
                        if (workerCompleted != iterations)
                        {
                            Interlocked.Increment(ref stoppedWorkers);
                        }
                    }
                });
                workers[worker].IsBackground = true;
                workers[worker].Start();
            }
            bool allReady = ready.Wait(5000);
            start.Set();
            ProgressJoinResult joined = ProgressJoin.JoinAll(
                workers,
                () =>
                    Volatile.Read(ref completed)
                    + Volatile.Read(ref lost)
                    + Volatile.Read(ref roundTimeouts),
                WorkerStallTimeout,
                WorkerHardCap
            );
            Assert.That(
                joined.Completed,
                Is.True,
                $"Workers did not finish: ready={allReady}, completed={completed}, lost={lost}, roundTimeouts={roundTimeouts}, stoppedWorkers={stoppedWorkers}; {joined}."
            );
            Assert.That(workerFailure, Is.Null, "A semaphore worker threw.");
            Assert.That(allReady, Is.True, "Workers did not reach the start barrier.");
            Assert.That(
                lost,
                Is.Zero,
                "Independent semaphores lost ownership in the shared lease store."
            );
            Assert.That(roundTimeouts, Is.Zero, "Workers did not rendezvous while holding leases.");
            Assert.That(completed, Is.EqualTo(workerCount * iterations));
#endif
        }

        [UnityTest]
        public IEnumerator AcquireAsyncTakesThePermitAndDisposeReturnsIt()
        {
            using SemaphoreSlim semaphore = new(1, 1);

            Task<SemaphoreLease> acquire = semaphore.AcquireAsync().AsTask();
            while (!acquire.IsCompleted)
            {
                yield return null;
            }

            SemaphoreLease lease = acquire.Result;
            Assert.IsTrue(lease.IsHeld);
            Assert.AreEqual(0, semaphore.CurrentCount);
            lease.Dispose();
            Assert.AreEqual(1, semaphore.CurrentCount);
        }

        [UnityTest]
        public IEnumerator AcquireAsyncWaitsForTheHeldPermit()
        {
            using SemaphoreSlim semaphore = new(1, 1);
            SemaphoreLease held = semaphore.Acquire();

            Task<SemaphoreLease> acquire = semaphore.AcquireAsync().AsTask();
            Assert.IsFalse(acquire.IsCompleted);

            held.Dispose();
            while (!acquire.IsCompleted)
            {
                yield return null;
            }

            Assert.IsTrue(acquire.Result.IsHeld);
            acquire.Result.Dispose();
            Assert.AreEqual(1, semaphore.CurrentCount);
        }

        [UnityTest]
        public IEnumerator ACancelledAcquireAsyncReleasesNothing()
        {
            using SemaphoreSlim semaphore = new(1, 1);
            using SemaphoreLease held = semaphore.Acquire();
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();

            Task<SemaphoreLease> acquire = semaphore.AcquireAsync(cancellation.Token).AsTask();
            while (!acquire.IsCompleted)
            {
                yield return null;
            }

            Assert.IsTrue(acquire.IsCanceled || acquire.IsFaulted);

            Assert.AreEqual(0, semaphore.CurrentCount);
        }
    }
}
