// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.DurableFile.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Helper;
    using WallstopStudios.UnityHelpers.Utils;
    using HostPlatform = System.Runtime.InteropServices.RuntimeInformation;
    using RealFile = System.IO.File;
    using SimulatedFile = WallstopStudios.UnityHelpers.Core.Helper.File;
    using SimulatedPlatform = WallstopStudios.UnityHelpers.Core.Helper.RuntimeInformation;
    using Thread = System.Threading.Thread;

    [TestFixture]
    [NonParallelizable]
    public sealed class DurableFileSetRecoveryTests
    {
        private const string First = "a.bin";
        private const string Second = "b.bin";
        private const int Limit = 8;
        private const int TimeoutMilliseconds = 20000;
        private const int PublishedBoth = 6;
        private const int BeforeCommit = 7;
        private const int CommitPublished = 8;

        private static readonly string[] Names = { First, Second };

        private string _root;
        private string _first;
        private string _second;

        private static Dictionary<string, byte[]> Changes(byte value)
        {
            return new Dictionary<string, byte[]>
            {
                { First, new[] { value } },
                { Second, new[] { value } },
            };
        }

        private static byte[] Bytes(DurableFileSet snapshot, string name)
        {
            Assert.IsTrue(snapshot.TryGetBytes(name, out byte[] bytes), name);
            return bytes;
        }

        [SetUp]
        public void SetUp()
        {
            if (
                !OperatingSystem.IsLinux()
                && !OperatingSystem.IsWindows()
                && !(
                    OperatingSystem.IsMacOS()
                    && HostPlatform.ProcessArchitecture == Architecture.Arm64
                )
            )
            {
                Assert.Ignore("A supported desktop journal is required.");
            }
            SimulatedFile.Reset();
            SimulatedPlatform.SimulatedPlatform = null;
            SimulatedPlatform.BeforePlatformCheck = null;
            _root = Path.Combine(
                DurableFileSetTests.GetTemporaryRoot(),
                $"set-recovery-{Guid.NewGuid():N}"
            );
            Directory.CreateDirectory(_root);
            _first = Path.Combine(_root, First);
            _second = Path.Combine(_root, Second);
            RealFile.WriteAllBytes(_first, new byte[] { 1 });
            RealFile.WriteAllBytes(_second, new byte[] { 1 });
        }

        [TearDown]
        public void TearDown()
        {
            SimulatedFile.Reset();
            SimulatedPlatform.SimulatedPlatform = null;
            SimulatedPlatform.BeforePlatformCheck = null;
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
        [Test]
        public void RepeatedSavesReuseTheSubmittedCopyAndTheReadBuffer()
        {
            const int Size = 128 * 1024;
            byte[] payload = new byte[Size];
            long caller = 0;
            long process = 0;
            for (byte save = 1; save <= 3; ++save)
            {
                Array.Fill(payload, save);
                long processStart = GC.GetTotalAllocatedBytes(precise: true);
                Task<FileOperationResult<DurableFileSetVersion>> read =
                    DurableFileSet.ReadVersionAsync(_root, Names, Size * 2);
                Assert.IsTrue(read.Wait(TimeoutMilliseconds));
                Assert.IsTrue(read.Result.Succeeded, read.Result.Error?.ToString());
                Dictionary<string, byte[]> changes = Changes(save);
                changes[First] = payload;
                long callerStart = GC.GetAllocatedBytesForCurrentThread();
                Task<(DurableFileSetOutcome Outcome, Exception Error)> exchange =
                    read.Result.Value.CompareExchangeAsync(_root, changes);
                caller = GC.GetAllocatedBytesForCurrentThread() - callerStart;
                Assert.IsTrue(exchange.Wait(TimeoutMilliseconds));
                process = GC.GetTotalAllocatedBytes(precise: true) - processStart;
                Assert.AreEqual(
                    DurableFileSetOutcome.Committed,
                    exchange.Result.Outcome,
                    exchange.Result.Error?.ToString()
                );
                CollectionAssert.AreEqual(payload, RealFile.ReadAllBytes(_first));
            }
            Assert.Less(caller, Size / 8, "The submitting thread copied into a new array.");
            Assert.Less(process, Size, "A worker allocated a new read buffer.");
        }

        [Test]
        public void WorkerOperationsReturnBeforeTheCurrentJournalOwnerReleases()
        {
            DurableFileSet snapshot = Open();
            Task<FileOperationResult<DurableFileSet>> read;
            Task<FileOperationResult<DurableFileSetVersion>> version;
            Task<(DurableFileSetOutcome Outcome, Exception Error)> exchange;
            using (DurableFileJournal owner = DurableFileJournal.Open(_root))
            {
                owner.Complete();
                read = DurableFileSet.ReadAsync(_root, Names, Limit);
                version = DurableFileSet.ReadVersionAsync(_root, Names, Limit);
                exchange = snapshot.CompareExchangeAsync(_root, Changes(2));
                Assert.IsFalse(read.IsCompleted || version.IsCompleted || exchange.IsCompleted);
            }
            Assert.IsTrue(
                FileOperationQueue.TryWait(_root, TimeSpan.FromMilliseconds(TimeoutMilliseconds))
            );
            Assert.IsTrue(exchange.IsCompleted);
            Assert.IsTrue(read.Result.Succeeded, read.Result.Error?.ToString());
            Assert.IsTrue(version.Result.Succeeded, version.Result.Error?.ToString());
            Assert.AreEqual(DurableFileSetOutcome.Committed, exchange.Result.Outcome);
            Assert.IsTrue(exchange.Result.Error == null);
            AssertGeneration(2);
        }

        [Test]
        public void FailedVersionWorkerSharesOnlyReleasedSlots()
        {
            Thread worker = null;
            DisposalLease held = default;
            DisposalLease first = default;
            DisposalLease second = default;
            IOException refusal = new("Simulated version read failure.");
            SimulatedFile.AfterAttributesRead = path =>
            {
                if (string.Equals(path, _first, StringComparison.Ordinal))
                {
                    SimulatedFile.AfterAttributesRead = null;
                    worker = Thread.CurrentThread;
                    held = DisposalLeases.Acquire();
                    first = DisposalLeases.Acquire();
                    second = DisposalLeases.Acquire();
                    Assert.IsTrue(first.TryClaim());
                    Assert.IsTrue(second.TryClaim());
                    throw refusal;
                }
            };
            Task<FileOperationResult<DurableFileSetVersion>> failed =
                DurableFileSet.ReadVersionAsync(_root, Names, Limit);
            Assert.IsTrue(failed.Wait(TimeoutMilliseconds));
            Assert.AreSame(refusal, failed.Result.Error);
            Assert.IsTrue(worker.Join(TimeoutMilliseconds));

            Task<FileOperationResult<(DisposalLease, DisposalLease)>> next =
                FileOperationQueue.Enqueue(_root, _ =>
                    (DisposalLeases.Acquire(), DisposalLeases.Acquire())
                );
            Assert.IsTrue(next.Wait(TimeoutMilliseconds));
            Assert.IsTrue(next.Result.Succeeded, next.Result.Error?.ToString());
            (DisposalLease left, DisposalLease right) = next.Result.Value;
            try
            {
                Assert.That(
                    new[] { left._slot, right._slot },
                    Is.EquivalentTo(new[] { first._slot, second._slot })
                );
                Assert.IsFalse(first.TryClaim());
                Assert.IsFalse(second.TryClaim());
                Assert.IsTrue(held.TryClaim());
                Assert.IsFalse(held.TryClaim());
                Assert.IsTrue(left.IsHeld && right.IsHeld);
            }
            finally
            {
                _ = held.TryClaim();
                _ = left.TryClaim();
                _ = right.TryClaim();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LateCancellationPreservesTheExchangeOutcomeAndWarning(bool afterCommit)
        {
            DurableFileSet snapshot = Open();
            using CancellationTokenSource cancellation = new();
            string target = afterCommit
                ? Workspace(DurableFileJournal.RetiredDirectoryName)
                : Path.Combine(Workspace(DurableFileJournal.JournalDirectoryName), "1.after");
            IOException refusal = new("Simulated publication or cleanup failure.");
            int worker = 0;
            SimulatedFile.AfterAttributesRead = path =>
            {
                if (string.Equals(path, target, StringComparison.Ordinal))
                {
                    SimulatedFile.AfterAttributesRead = null;
                    worker = Environment.CurrentManagedThreadId;
                    cancellation.Cancel();
                    throw refusal;
                }
            };
            Task<(DurableFileSetOutcome Outcome, Exception Error)> change =
                snapshot.Version.CompareExchangeAsync(_root, Changes(2), cancellation.Token);
            Assert.IsTrue(change.Wait(TimeoutMilliseconds));
            Assert.IsTrue(cancellation.IsCancellationRequested);
            Assert.AreNotEqual(Environment.CurrentManagedThreadId, worker);
            Assert.AreSame(refusal, change.Result.Error);
            Assert.AreEqual(
                afterCommit ? DurableFileSetOutcome.Committed : DurableFileSetOutcome.RolledBack,
                change.Result.Outcome
            );
            AssertGeneration(afterCommit ? (byte)2 : (byte)1);
        }
#endif

        [TestCase(false)]
        [TestCase(true)]
        public void FailureAfterPublicationVerifiesTheCompleteRollback(bool last)
        {
            DurableFileSet snapshot = Open();
            string target = last
                ? _second
                : Path.Combine(Workspace(DurableFileJournal.JournalDirectoryName), "1.after");
            int observedFirst = 0;
            int observedSecond = 0;
            IOException refusal = new("Simulated read refusal after publication.");
            SimulatedFile.AfterAttributesRead = path =>
            {
                if (
                    string.Equals(path, target, StringComparison.Ordinal)
                    && RealFile.ReadAllBytes(path)[0] == 2
                )
                {
                    SimulatedFile.AfterAttributesRead = null;
                    observedFirst = RealFile.ReadAllBytes(_first)[0];
                    observedSecond = RealFile.ReadAllBytes(_second)[0];
                    throw refusal;
                }
            };
            DurableFileSetOutcome result = snapshot.CompareExchange(
                _root,
                Changes(2),
                out Exception warning
            );
            Assert.AreEqual(DurableFileSetOutcome.RolledBack, result, warning?.ToString());
            Assert.AreEqual(2, observedFirst);
            Assert.AreEqual(last ? 2 : 1, observedSecond);
            Assert.AreSame(refusal, warning);
            AssertGeneration(1);
            Assert.AreEqual(
                DurableFileSetOutcome.Committed,
                Open().CompareExchange(_root, Changes(2), out _)
            );
            AssertGeneration(2);
        }

        [Test]
        public void ConflictReportsTheFailureToCleanUpStaging()
        {
            DurableFileSet stale = Open();
            Assert.AreEqual(
                DurableFileSetOutcome.Committed,
                Open().CompareExchange(_root, Changes(2), out _)
            );
            string stage = Workspace(DurableFileJournal.StagingDirectoryName);
            IOException refusal = new("Simulated refusal removing stale staged contents.");
            SimulatedFile.AfterAttributesRead = path =>
            {
                if (string.Equals(path, stage, StringComparison.Ordinal))
                {
                    SimulatedFile.AfterAttributesRead = null;
                    throw refusal;
                }
            };

            DurableFileSetOutcome result = stale.CompareExchange(
                _root,
                Changes(3),
                out Exception warning
            );
            Assert.AreEqual(DurableFileSetOutcome.Conflict, result, warning?.ToString());
            Assert.AreSame(refusal, warning);
            Assert.IsTrue(Directory.Exists(stage));
            AssertGeneration(2);
            Assert.IsFalse(Directory.Exists(stage));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CommitBarrierFailureRequiresVerificationBeforeReportingSuccess(bool conflict)
        {
            DurableFileSet snapshot = Open();
            string active = Workspace(DurableFileJournal.JournalDirectoryName);
            string marker = Path.Combine(active, DurableFileJournal.CommitName);
            IOException refusal = new(
                "Simulated refusal opening the directory for synchronization."
            );
            // Opening the directory for the commit barrier starts with a platform check.
            SimulatedPlatform.BeforePlatformCheck = platform =>
            {
                if (platform == OSPlatform.OSX && RealFile.Exists(marker))
                {
                    SimulatedPlatform.BeforePlatformCheck = null;
                    if (conflict)
                    {
                        RealFile.WriteAllBytes(_second, new byte[] { 7 });
                    }
                    throw refusal;
                }
            };

            DurableFileSetOutcome result = snapshot.CompareExchange(
                _root,
                Changes(2),
                out Exception warning
            );
            if (conflict)
            {
                Assert.AreEqual(
                    DurableFileSetOutcome.RecoveryRequired,
                    result,
                    warning?.ToString()
                );
                Assert.IsTrue(warning is AggregateException);
                Assert.AreSame(refusal, warning.InnerException);
                Assert.IsTrue(RealFile.Exists(marker));
                Assert.IsFalse(DurableFileSet.TryRead(_root, Names, Limit, out _, out _));
                CollectionAssert.AreEqual(new byte[] { 2 }, RealFile.ReadAllBytes(_first));
                CollectionAssert.AreEqual(new byte[] { 7 }, RealFile.ReadAllBytes(_second));
                return;
            }

            Assert.AreEqual(DurableFileSetOutcome.Committed, result, warning?.ToString());
            Assert.AreSame(refusal, warning);
            Assert.IsFalse(Directory.Exists(active));
            AssertGeneration(2);
            Assert.AreEqual(
                DurableFileSetOutcome.Conflict,
                snapshot.CompareExchange(_root, Changes(3), out _)
            );
            AssertGeneration(2);
        }

        [Test]
        public void CleanupFailureCannotTurnACommitIntoARollback()
        {
            DurableFileSet snapshot = Open();
            string retired = Workspace(DurableFileJournal.RetiredDirectoryName);
            IOException refusal = new("Simulated cleanup refusal.");
            SimulatedFile.AfterAttributesRead = path =>
            {
                if (string.Equals(path, retired, StringComparison.Ordinal))
                {
                    SimulatedFile.AfterAttributesRead = null;
                    throw refusal;
                }
            };
            DurableFileSetOutcome result = snapshot.CompareExchange(
                _root,
                Changes(2),
                out Exception warning
            );
            Assert.AreEqual(DurableFileSetOutcome.Committed, result, warning?.ToString());
            Assert.AreSame(refusal, warning);
            Assert.IsTrue(Directory.Exists(retired));
            AssertGeneration(2);
            Assert.IsFalse(Directory.Exists(retired));
            Assert.AreEqual(
                DurableFileSetOutcome.Conflict,
                snapshot.CompareExchange(_root, Changes(3), out _)
            );
            AssertGeneration(2);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnchangedFilesRetainRecoveryAndConflictChecksWithoutReplacement(bool conflict)
        {
            DurableFileSet snapshot = Open();
            string active = Workspace(DurableFileJournal.JournalDirectoryName);
            string firstImage = Path.Combine(active, "0.after");
            bool checkedImages = false;
            bool retainedOriginal = false;
            bool stagedDuplicate = false;
            SimulatedFile.AfterAttributesRead = path =>
            {
                if (string.Equals(path, firstImage, StringComparison.Ordinal))
                {
                    SimulatedFile.AfterAttributesRead = null;
                    checkedImages = true;
                    retainedOriginal = RealFile.Exists(Path.Combine(active, "1.before"));
                    stagedDuplicate = RealFile.Exists(Path.Combine(active, "1.after"));
                    if (conflict)
                    {
                        RealFile.WriteAllBytes(_second, new byte[] { 7 });
                    }
                }
            };
            Dictionary<string, byte[]> changes = Changes(1);
            changes[First] = new byte[] { 2 };
            DurableFileSetOutcome result = snapshot.CompareExchange(
                _root,
                changes,
                out Exception error
            );
            Assert.IsTrue(checkedImages);
            Assert.IsTrue(retainedOriginal);
            Assert.IsFalse(stagedDuplicate);
            if (conflict)
            {
                Assert.AreEqual(DurableFileSetOutcome.RecoveryRequired, result, error?.ToString());
                Assert.IsTrue(error is AggregateException);
                Assert.IsTrue(Directory.Exists(active));
                Assert.IsFalse(DurableFileSet.TryReadVersion(_root, Names, Limit, out _, out _));
                CollectionAssert.AreEqual(new byte[] { 7 }, RealFile.ReadAllBytes(_second));
                RealFile.WriteAllBytes(_second, new byte[] { 1 });
                AssertGeneration(1);
            }
            else
            {
                Assert.AreEqual(DurableFileSetOutcome.Committed, result, error?.ToString());
                Assert.IsTrue(error == null);
                DurableFileSet next = Open();
                CollectionAssert.AreEqual(new byte[] { 2 }, Bytes(next, First));
                CollectionAssert.AreEqual(new byte[] { 1 }, Bytes(next, Second));
            }
        }

        [Test]
        public void ConflictAfterFirstPublicationPreservesEvidenceAndBlocksFurtherAccess()
        {
            DurableFileSet snapshot = Open();
            string active = Workspace(DurableFileJournal.JournalDirectoryName);
            string secondImage = Path.Combine(active, "1.after");
            SimulatedFile.AfterAttributesRead = path =>
            {
                if (string.Equals(path, secondImage, StringComparison.Ordinal))
                {
                    SimulatedFile.AfterAttributesRead = null;
                    RealFile.WriteAllBytes(_second, new byte[] { 7 });
                }
            };
            DurableFileSetOutcome result = snapshot.CompareExchange(
                _root,
                Changes(2),
                out Exception failure
            );
            Assert.AreEqual(DurableFileSetOutcome.RecoveryRequired, result, failure?.ToString());
            Assert.IsTrue(failure is AggregateException);
            Assert.IsFalse(
                DurableFileSet.TryRead(
                    _root,
                    Names,
                    Limit,
                    out DurableFileSet blocked,
                    out Exception problem
                )
            );
            Assert.IsTrue(problem != null);
            Assert.IsTrue(blocked == null);
            CollectionAssert.AreEqual(new byte[] { 2 }, RealFile.ReadAllBytes(_first));
            CollectionAssert.AreEqual(new byte[] { 7 }, RealFile.ReadAllBytes(_second));
            CollectionAssert.AreEqual(
                new byte[] { 1 },
                RealFile.ReadAllBytes(Path.Combine(active, "0.before"))
            );
            RealFile.WriteAllBytes(_second, new byte[] { 1 });
            AssertGeneration(1);
        }

        [TestCase(PublishedBoth)]
        [TestCase(BeforeCommit)]
        [TestCase(CommitPublished)]
        public void RecoveryCompletesEvenWhenTheNewReaderHasASmallerBudget(int steps)
        {
            byte[] large = Program.CreateContents(256 * 1024);
            bool committed = CommitPublished <= steps;
            Dictionary<string, byte[]> changes = Changes(2);
            if (committed)
            {
                changes[Second] = large;
            }
            else
            {
                RealFile.WriteAllBytes(_second, large);
            }
            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                journal.BeginWrite(changes);
                for (int step = 0; step < steps; ++step)
                {
                    Assert.IsTrue(journal.Advance());
                }
            }
            Assert.IsFalse(
                DurableFileSet.TryRead(
                    _root,
                    Names,
                    Limit,
                    out DurableFileSet blocked,
                    out Exception failure
                )
            );
            Assert.IsTrue(failure is InvalidDataException, failure?.ToString());
            Assert.IsTrue(blocked == null);
            Assert.IsFalse(Directory.Exists(Workspace(DurableFileJournal.JournalDirectoryName)));
            CollectionAssert.AreEqual(large, RealFile.ReadAllBytes(_second));
            DurableFileSet reopened = Open(large.Length + 1);
            CollectionAssert.AreEqual(large, Bytes(reopened, Second));
            Assert.AreEqual(committed ? 2 : 1, Bytes(reopened, First)[0]);
        }

        [Test]
        public void UnsupportedStorageNeverFallsBackToIndividualWrites()
        {
            DurableFileSet snapshot = Open();
            SimulatedPlatform.SimulatedPlatform = OSPlatform.Create("Unsupported");
            Assert.IsFalse(
                DurableFileSet.TryRead(
                    _root,
                    Names,
                    Limit,
                    out DurableFileSet rejected,
                    out Exception failure
                )
            );
            Assert.IsTrue(rejected == null);
            Assert.IsTrue(failure is PlatformNotSupportedException, failure?.ToString());
            Assert.AreEqual(
                DurableFileSetOutcome.RecoveryRequired,
                snapshot.CompareExchange(_root, Changes(2), out Exception problem)
            );
            Assert.IsTrue(problem is PlatformNotSupportedException, problem?.ToString());
            SimulatedPlatform.SimulatedPlatform = null;
            AssertGeneration(1);
        }

        [TestCase(2)]
        [TestCase(8)]
        public void OnlyOneWriterCanReplaceASharedSnapshot(int count)
        {
            DurableFileSet original = Open();
            DurableFileSetOutcome[] results = new DurableFileSetOutcome[count];
            Exception[] errors = new Exception[count];
            using ManualResetEventSlim start = new(false);
            Task[] writers = new Task[count];
            for (int index = 0; index < count; ++index)
            {
                int writer = index;
                writers[writer] = Task.Run(() =>
                {
                    if (!start.Wait(TimeoutMilliseconds))
                    {
                        throw new TimeoutException();
                    }
                    results[writer] = original.CompareExchange(
                        _root,
                        Changes((byte)(writer + 2)),
                        out errors[writer]
                    );
                });
            }
            start.Set();
            Assert.IsTrue(Task.WaitAll(writers, TimeoutMilliseconds));
            int winner = -1;
            for (int index = 0; index < count; ++index)
            {
                Assert.IsTrue(errors[index] == null, errors[index]?.ToString());
                if (results[index] == DurableFileSetOutcome.Committed)
                {
                    Assert.AreEqual(-1, winner);
                    winner = index;
                }
                else
                {
                    Assert.AreEqual(DurableFileSetOutcome.Conflict, results[index]);
                }
            }
            Assert.AreNotEqual(-1, winner);
            AssertGeneration((byte)(winner + 2));
        }

        private DurableFileSet Open(int limit = Limit)
        {
            bool success = DurableFileSet.TryRead(
                _root,
                Names,
                limit,
                out DurableFileSet snapshot,
                out Exception problem
            );
            Assert.IsTrue(success, problem?.ToString());
            return snapshot;
        }

        private string Workspace(string name)
        {
            return Path.Combine(_root, DurableFileJournal.WorkspaceDirectoryName, name);
        }

        private void AssertGeneration(byte expected)
        {
            for (int pass = 0; pass < 2; ++pass)
            {
                DurableFileSet snapshot = Open();
                foreach (string name in Names)
                {
                    CollectionAssert.AreEqual(new[] { expected }, Bytes(snapshot, name));
                }
            }
        }
    }
}
