// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.DurableFile.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using RealFile = System.IO.File;
    using SimulatedThread = WallstopStudios.UnityHelpers.Core.Helper.Thread;
    using SimulatedThreadPool = WallstopStudios.UnityHelpers.Core.Helper.ThreadPool;

    [TestFixture]
    [NonParallelizable]
    public sealed class FileOperationQueueRefusalTests
    {
        private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);

        private string _directory;
        private string _path;

        private static void RefuseWork(Action beforeRefusal, Exception poolFailure)
        {
            SimulatedThread.BeforeStart = () =>
            {
                beforeRefusal?.Invoke();
                throw new OutOfMemoryException("No thread.");
            };
            SimulatedThreadPool.AcceptsWork = () => poolFailure == null ? false : throw poolFailure;
        }

        private static void AcceptWork()
        {
            SimulatedThread.BeforeStart = null;
            SimulatedThreadPool.AcceptsWork = null;
        }

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "file-refusals-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_directory);
            _path = Path.Combine(_directory, "ledger.txt");
        }

        [TearDown]
        public void TearDown()
        {
            AcceptWork();
            Assert.IsTrue(FileOperationQueue.TryWait(_path, Watchdog));
            Directory.Delete(_directory, true);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EveryRequestInARefusedChainCompletesWithTheError(bool poolThrows)
        {
            NotSupportedException failure = new("No pool.");
            List<Task<FileOperationResult>> waiting = new();
            int runs = 0;
            RefuseWork(
                // These join the queue behind the request whose worker cannot start.
                () =>
                {
                    waiting.Add(FileOperationQueue.Enqueue(_path, Count));
                    waiting.Add(FileOperationQueue.Enqueue(_path, Count));
                },
                poolThrows ? failure : null
            );

            waiting.Add(FileOperationQueue.Enqueue(_path, Count));

            Assert.AreEqual(3, waiting.Count);
            foreach (Task<FileOperationResult> request in waiting)
            {
                Assert.IsTrue(request.Wait(Watchdog), "A refused request never completed.");
                Assert.IsFalse(request.Result.Succeeded);
                if (poolThrows)
                {
                    Assert.AreSame(failure, request.Result.Error);
                }
                else
                {
                    Assert.IsInstanceOf<InvalidOperationException>(request.Result.Error);
                }
            }
            Assert.AreEqual(0, runs);
            Assert.AreEqual(0, FileOperationQueue.BusyPathCount);

            AcceptWork();
            Task<FileOperationResult> retry = FileOperationQueue.Enqueue(_path, Count);
            Assert.IsTrue(retry.Wait(Watchdog));
            Assert.IsTrue(retry.Result.Succeeded, retry.Result.Error?.ToString());
            Assert.AreEqual(1, runs);

            void Count(string _)
            {
                Interlocked.Increment(ref runs);
            }
        }

        [Test]
        public void PoolRunsTheChainInOrderWhenNoThreadStarts()
        {
            List<int> order = new();
            Task<FileOperationResult> second = null;
            SimulatedThread.BeforeStart = () =>
            {
                second = FileOperationQueue.Enqueue(_path, _ => order.Add(2));
                throw new OutOfMemoryException("No thread.");
            };

            Task<FileOperationResult> first = FileOperationQueue.Enqueue(_path, _ => order.Add(1));

            Assert.IsTrue(FileOperationQueue.TryWait(_path, Watchdog));
            Assert.IsTrue(first.Result.Succeeded && second.Result.Succeeded);
            CollectionAssert.AreEqual(new[] { 1, 2 }, order);
        }

        [Test]
        public void WaitersSeeARefusedRequestUntilItCompletes()
        {
            bool waitedDuringRefusal = true;
            bool waitedWithRetry = true;
            Task<FileOperationResult<bool>> retry = null;
            using ManualResetEventSlim release = new();
            RefuseWork(null, null);

            Task<Exception> refused = FileOperationQueue.EnqueueWorker<int, Exception>(
                _path,
                Path.GetFullPath,
                CancellationToken.None,
                _ => () => 0,
                // The queue builds this result while the request is still pending.
                (_, error) =>
                {
                    waitedDuringRefusal = FileOperationQueue.TryWait(_path, TimeSpan.Zero);
                    AcceptWork();
                    retry = FileOperationQueue.Enqueue(_path, _ => release.Wait(Watchdog));
                    waitedWithRetry = FileOperationQueue.TryWait(_path, TimeSpan.Zero);
                    return error;
                }
            );

            try
            {
                Assert.IsTrue(refused.Wait(Watchdog));
                Assert.IsInstanceOf<InvalidOperationException>(refused.Result);
                Assert.IsFalse(waitedDuringRefusal, "The refused request was not visible.");
                Assert.IsFalse(waitedWithRetry, "The retry hid the refused request.");
                Assert.IsFalse(FileOperationQueue.TryWait(_path, TimeSpan.Zero));
            }
            finally
            {
                release.Set();
            }
            Assert.IsTrue(FileOperationQueue.TryWait(_path, Watchdog));
            Assert.IsTrue(retry.Result.Succeeded, retry.Result.Error?.ToString());
        }

        [Test]
        public void RefusedExchangeLeavesTheFilesAloneAndCanBeRetried()
        {
            const string name = "profile.json";
            string file = Path.Combine(_directory, name);
            byte[] original = { 1, 2 };
            byte[] replacement = { 3, 4, 5 };
            RealFile.WriteAllBytes(file, original);
            Assert.IsTrue(
                DurableFileSet.TryReadVersion(
                    _directory,
                    new[] { name },
                    64,
                    out DurableFileSetVersion version,
                    out Exception failure
                ),
                failure?.ToString()
            );
            Dictionary<string, byte[]> updates = new() { { name, replacement } };
            RefuseWork(null, null);

            Task<(DurableFileSetOutcome Outcome, Exception Error)> refused =
                version.CompareExchangeAsync(_directory, updates);

            Assert.IsTrue(refused.Wait(Watchdog));
            Assert.AreEqual(DurableFileSetOutcome.Rejected, refused.Result.Outcome);
            Assert.IsInstanceOf<InvalidOperationException>(refused.Result.Error);
            CollectionAssert.AreEqual(original, RealFile.ReadAllBytes(file));

            AcceptWork();
            Task<(DurableFileSetOutcome Outcome, Exception Error)> retry =
                version.CompareExchangeAsync(_directory, updates);
            Assert.IsTrue(retry.Wait(Watchdog));
            Assert.AreEqual(
                DurableFileSetOutcome.Committed,
                retry.Result.Outcome,
                retry.Result.Error?.ToString()
            );
            CollectionAssert.AreEqual(replacement, RealFile.ReadAllBytes(file));
        }
    }
}
