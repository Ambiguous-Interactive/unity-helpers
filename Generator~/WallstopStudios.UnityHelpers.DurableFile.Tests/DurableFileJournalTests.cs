// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.DurableFile.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;
    using RealFile = System.IO.File;
    using RuntimeInformation = System.Runtime.InteropServices.RuntimeInformation;
    using SimulatedFile = WallstopStudios.UnityHelpers.Core.Helper.File;

    /// <summary>Exercises the journal across process termination and recovery.</summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class DurableFileJournalTests
    {
        internal const string WorkerCommand = "--journal-worker";

        private const string Write = "write";
        private const string Recover = "recover";
        private const string Limit = "limit";
        private const string NestedAccess = "nested-access";
        private const string LimitedExchange = "limited-exchange";
        private const string DifferentRoots = "different-roots";
        private const string Ready = "ready";
        private const string First = "first.save";
        private const string New = "new.save";
        private const string Removed = "removed.save";
        private const string OriginalFirst = "Original bytes: π";
        private const string OriginalRemoved = "Original secondary bytes";
        private const string UpdatedFirst = "Replacement bytes: Δ";
        private const string NewContents = "New save";
        private const string ImageVariable = "WALLSTOP_JOURNAL_TEST_VOLUME";
        private const int TimeoutMilliseconds = 20000;
        private const int ReplacedCreatedAndDeleted = 7;
        private const int CommitMarkerPublished = 9;

        private string _root;

        internal static int RunWorker(string root, string operation, string checkpoint)
        {
            if (string.Equals(operation, DifferentRoots, StringComparison.Ordinal))
            {
                return OpenDistinctRoots(root);
            }
            if (operation is NestedAccess or LimitedExchange)
            {
                return ExchangeInWorker(root, operation);
            }
            int steps = int.Parse(checkpoint, CultureInfo.InvariantCulture);
            bool limit = string.Equals(operation, Limit, StringComparison.Ordinal);
            if (limit && !Program.TrySetFileSizeLimit(64))
            {
                return 5;
            }

            try
            {
                using DurableFileJournal journal = DurableFileJournal.Open(root);
                if (!string.Equals(operation, Recover, StringComparison.Ordinal))
                {
                    journal.BeginWrite(Changes());
                }

                for (int step = 0; step < steps; ++step)
                {
                    journal.Advance();
                }

                if (limit)
                {
                    return 6;
                }

                Console.WriteLine(Ready);
                Console.Out.Flush();
                return Console.ReadLine() == null ? 7 : 0;
            }
            catch (Exception exception)
                when (exception is IOException
                    || (limit && exception is ArgumentOutOfRangeException)
                )
            {
                Console.Error.WriteLine(exception);
                return Program.OwnershipRefused;
            }
        }

        private static int ExchangeInWorker(string root, string operation)
        {
            string[] names = { First, New };
            if (!DurableFileSet.TryRead(root, names, 1024, out DurableFileSet snapshot, out _))
            {
                return 8;
            }
            Dictionary<string, byte[]> changes = Changes();
            changes.Remove(Removed);
            if (string.Equals(operation, LimitedExchange, StringComparison.Ordinal))
            {
                if (!Program.TrySetFileSizeLimit(64))
                {
                    return 9;
                }
                DurableFileSetOutcome outcome = snapshot.CompareExchange(
                    root,
                    changes,
                    out Exception issue
                );
                return outcome == DurableFileSetOutcome.RolledBack && issue != null ? 0 : 10;
            }
            using DurableFileJournal owner = DurableFileJournal.Open(root);
            owner.Complete();
            if (
                DurableFileSet.TryRead(root, names, 1024, out _, out Exception readProblem)
                || readProblem is not IOException
            )
            {
                return 11;
            }
            DurableFileSetOutcome result = snapshot.CompareExchange(
                root,
                changes,
                out Exception writeProblem
            );
            return result == DurableFileSetOutcome.RecoveryRequired && writeProblem is IOException
                ? 0
                : 12;
        }

        private static int OpenDistinctRoots(string root)
        {
            List<DurableFileJournal> journals = new(33);
            try
            {
                for (int index = 0; index < 33; ++index)
                {
                    string path = Path.Combine(root, index.ToString(CultureInfo.InvariantCulture));
                    Directory.CreateDirectory(path);
                    journals.Add(DurableFileJournal.Open(path));
                }
                if (
                    !DurableFile.TryWriteAllText(
                        Path.Combine(root, First),
                        UpdatedFirst,
                        out Exception error
                    )
                )
                {
                    Console.Error.WriteLine(error);
                    return 5;
                }
                Console.WriteLine(Ready);
                Console.Out.Flush();
                return Console.ReadLine() == null ? 7 : 0;
            }
            finally
            {
                foreach (DurableFileJournal journal in journals)
                {
                    journal.Dispose();
                }
            }
        }

        private static Dictionary<string, byte[]> Changes()
        {
            return new Dictionary<string, byte[]>
            {
                { First, Encoding.UTF8.GetBytes(UpdatedFirst) },
                { New, Encoding.UTF8.GetBytes(NewContents) },
                { Removed, null },
            };
        }

        private static void Complete(DurableFileJournal journal)
        {
            while (journal.Advance()) { }
        }

        private static void AssertDiskFull(IOException failure)
        {
            Assert.IsTrue(
                failure.HResult == 28
                    || failure.Message.Contains("OS error 28", StringComparison.Ordinal)
                    || failure.Message.Contains(
                        "No space left on device",
                        StringComparison.Ordinal
                    ),
                failure.ToString()
            );
        }

        private static void RequireCheckpoint(Process child)
        {
            Task<string> line = child.StandardOutput.ReadLineAsync();
            Assert.IsTrue(
                line.Wait(TimeoutMilliseconds),
                "The worker did not reach its checkpoint."
            );
            Assert.AreEqual(
                Ready,
                line.Result,
                child.HasExited ? child.StandardError.ReadToEnd() : string.Empty
            );
            Assert.IsFalse(child.HasExited);
        }

        private static void KillAndReap(Process child)
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
            }

            Assert.IsTrue(child.WaitForExit(TimeoutMilliseconds), "The worker did not terminate.");
        }

        private static void InjectConflictOnRead(
            string source,
            string destination,
            bool afterMissingCheck = false
        )
        {
            SimulatedFile.AfterAttributesRead = path =>
            {
                if (!string.Equals(path, source, StringComparison.Ordinal))
                {
                    return;
                }
                SimulatedFile.AfterAttributesRead = null;
                if (afterMissingCheck)
                {
                    SimulatedFile.AfterMissingTextRead = CreateConflict;
                }
                else
                {
                    CreateConflict(destination);
                }
            };

            void CreateConflict(string path)
            {
                if (string.Equals(path, destination, StringComparison.Ordinal))
                {
                    SimulatedFile.AfterMissingTextRead = null;
                    RealFile.WriteAllText(destination, "unexpected");
                }
            }
        }

        [SetUp]
        public void SetUp()
        {
            if (
                !OperatingSystem.IsLinux()
                && !OperatingSystem.IsWindows()
                && !(
                    OperatingSystem.IsMacOS()
                    && RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                )
            )
            {
                Assert.Ignore("The prototype requires a supported directory barrier.");
            }

            SimulatedFile.Reset();
            string volume = Environment.GetEnvironmentVariable(ImageVariable) ?? Path.GetTempPath();
            _root = Path.Combine(volume, "journal-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            RealFile.WriteAllText(Path.Combine(_root, First), OriginalFirst);
            RealFile.WriteAllText(Path.Combine(_root, Removed), OriginalRemoved);
        }

        [TearDown]
        public void TearDown()
        {
            SimulatedFile.Reset();
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void KilledWriterRecoversTheWholeOldOrNewSaveSet([Range(0, 13)] int steps)
        {
            using (Process child = StartWorker(Write, steps))
            {
                try
                {
                    RequireCheckpoint(child);
                    Assert.IsTrue(
                        Directory.Exists(WorkspacePath(DurableFileJournal.StagingDirectoryName))
                            == (steps is 1 or 2)
                    );
                    Assert.AreEqual(
                        steps is >= 3 and < 11,
                        Directory.Exists(WorkspacePath(DurableFileJournal.JournalDirectoryName))
                    );
                    Assert.AreEqual(
                        steps is 9 or 10,
                        RealFile.Exists(
                            Path.Combine(
                                WorkspacePath(DurableFileJournal.JournalDirectoryName),
                                DurableFileJournal.CommitName
                            )
                        )
                    );
                    Assert.AreEqual(5 <= steps ? UpdatedFirst : OriginalFirst, Read(First));
                    Assert.AreEqual(6 <= steps ? NewContents : null, Read(New));
                    Assert.AreEqual(7 <= steps ? null : OriginalRemoved, Read(Removed));
                }
                finally
                {
                    KillAndReap(child);
                }
            }

            RecoverAndAssert(CommitMarkerPublished <= steps);
        }

        [Test]
        public void KilledRecoveryCanRepeatEveryRestorationStep([Range(0, 7)] int steps)
        {
            CrashAt(Write, ReplacedCreatedAndDeleted);
            AssertSaveSet(committed: true);
            CrashAt(Recover, steps);
            RecoverAndAssert(committed: false);
        }

        [Test]
        public void SnapshotOpensAfterWriterTermination([Range(0, 13)] int steps)
        {
            CrashAt(Write, steps);
            AssertRecoveredSnapshot(CommitMarkerPublished <= steps);
        }

        [Test]
        public void SnapshotOpensAfterRepeatedInterruption([Range(0, 7)] int steps)
        {
            CrashAt(Write, ReplacedCreatedAndDeleted);
            CrashAt(Recover, steps);
            AssertRecoveredSnapshot(committed: false);
        }

        [TestCase(NestedAccess)]
        [TestCase(LimitedExchange)]
        public void RejectedExchangeReleasesOwnershipAndKeepsOriginals(string operation)
        {
            if (
                string.Equals(operation, LimitedExchange, StringComparison.Ordinal)
                && (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess)
            )
            {
                Assert.Ignore("Requires the Linux 64-bit RLIMIT_FSIZE ABI.");
            }
            using Process worker = StartWorker(operation, 0);
            try
            {
                Assert.IsTrue(worker.WaitForExit(TimeoutMilliseconds));
                Assert.AreEqual(0, worker.ExitCode, worker.StandardError.ReadToEnd());
            }
            finally
            {
                KillAndReap(worker);
            }
            AssertRecoveredSnapshot(committed: false);
        }

        [Test]
        public void PublicReadAndExchangeRefuseAnotherProcessDuringPartialPublication()
        {
            string[] names = { First, New };
            Assert.IsTrue(
                DurableFileSet.TryRead(_root, names, 1024, out DurableFileSet snapshot, out _)
            );
            using Process writer = StartWorker(Write, 5);
            try
            {
                RequireCheckpoint(writer);
                Assert.IsFalse(
                    DurableFileSet.TryRead(
                        _root,
                        names,
                        1024,
                        out DurableFileSet pending,
                        out Exception readProblem
                    )
                );
                Assert.IsTrue(pending == null);
                Assert.IsTrue(readProblem != null);
                Dictionary<string, byte[]> changes = Changes();
                changes.Remove(Removed);
                Assert.AreEqual(
                    DurableFileSetOutcome.RecoveryRequired,
                    snapshot.CompareExchange(_root, changes, out Exception writeProblem)
                );
                Assert.IsTrue(writeProblem != null);
                Assert.AreEqual(UpdatedFirst, Read(First));
                Assert.IsTrue(Read(New) == null);
            }
            finally
            {
                KillAndReap(writer);
            }
            AssertRecoveredSnapshot(committed: false);
        }

        [Test]
        public void RetiredJournalMayBePartiallyDeletedBeforeRecoveryRestarts()
        {
            CrashAt(Write, 12);
            string retired = WorkspacePath(DurableFileJournal.RetiredDirectoryName);
            RealFile.Delete(Path.Combine(retired, DurableFileJournal.ManifestName));
            RealFile.Delete(Path.Combine(retired, DurableFileJournal.CommitName));

            RecoverAndAssert(committed: true);
        }

        [Test]
        public void UnknownWorkspacePreservesUnrelatedFiles()
        {
            string existing = WorkspacePath(DurableFileJournal.StagingDirectoryName);
            Directory.CreateDirectory(existing);
            string unrelated = Path.Combine(existing, First);
            RealFile.WriteAllText(unrelated, OriginalFirst);

            Assert.Throws<InvalidDataException>(() => DurableFileJournal.Open(_root).Dispose());
            Assert.AreEqual(OriginalFirst, RealFile.ReadAllText(unrelated));
            AssertSaveSet(committed: false);
        }

        [TestCase("CON.save")]
        [TestCase("slot.")]
        [TestCase(".wallstop-durable-journal")]
        public void UnportableSaveNamesDoNotStageOrChangeFiles(string name)
        {
            using DurableFileJournal journal = DurableFileJournal.Open(_root);
            Dictionary<string, byte[]> changes = Changes();
            changes.Add(name, Array.Empty<byte>());
            Assert.Throws<ArgumentException>(() => journal.BeginWrite(changes));
            Assert.IsFalse(journal.Advance());
            AssertSaveSet(committed: false);
        }

        [Test]
        public void WindowsSharingConflictCanRetryFromRetainedBeforeImages()
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Ignore("Requires Windows file sharing rules.");
            }

            using (
                FileStream locked = RealFile.Open(
                    Path.Combine(_root, Removed),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read
                )
            )
            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                journal.BeginWrite(Changes());
                Assert.Catch<IOException>(() => Complete(journal));
                Assert.AreEqual(UpdatedFirst, Read(First));
                Assert.AreEqual(NewContents, Read(New));
                Assert.AreEqual(OriginalRemoved, Read(Removed));
                Assert.IsTrue(
                    Directory.Exists(WorkspacePath(DurableFileJournal.JournalDirectoryName))
                );
            }

            RecoverAndAssert(committed: false);
        }

        [Test]
        public void UnknownVersionLeavesMixedDestinationsAndUndoFilesUntouched()
        {
            CrashAt(Write, 5);
            string journal = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            string manifestPath = Path.Combine(journal, DurableFileJournal.ManifestName);
            string manifest = RealFile.ReadAllText(manifestPath);
            string unknown = "WallstopDurableFile 2" + manifest.Substring(manifest.IndexOf('\n'));
            byte[] bytes = Encoding.ASCII.GetBytes(unknown);
            RealFile.WriteAllBytes(manifestPath, bytes);
            RealFile.WriteAllText(
                Path.Combine(journal, "checksum"),
                Convert.ToBase64String(SHA256.HashData(bytes))
            );

            Assert.Throws<InvalidDataException>(() => DurableFileJournal.Open(_root).Dispose());
            Assert.AreEqual(UpdatedFirst, Read(First));
            Assert.AreEqual(OriginalRemoved, Read(Removed));
            Assert.IsNull(Read(New));
            CollectionAssert.AreEqual(bytes, RealFile.ReadAllBytes(manifestPath));
            Assert.IsTrue(RealFile.Exists(Path.Combine(journal, "0.before")));
        }

        [TestCase(4, false)]
        [TestCase(ReplacedCreatedAndDeleted, true)]
        [TestCase(CommitMarkerPublished - 1, false)]
        public void NewSaveRestoredFileAndCommitMarkerAvoidManagedCopyFallback(
            int completedSteps,
            bool recover
        )
        {
            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                journal.BeginWrite(Changes());
                for (int step = 0; step < completedSteps; ++step)
                {
                    Assert.IsTrue(journal.Advance());
                }
                if (!recover)
                {
                    SimulatedFile.RejectMove = true;
                    Complete(journal);
                }
            }

            if (recover)
            {
                SimulatedFile.RejectMove = true;
                using DurableFileJournal recovery = DurableFileJournal.Open(_root);
                Complete(recovery);
            }
            AssertSaveSet(committed: !recover);
            AssertWorkspaceClean();
        }

        [Test]
        public void WritesFrozenVersionOneRecordsForReplacementCreationAndDeletion()
        {
            const string manifest =
                "WallstopDurableFile 1\n"
                + "first.save\tD7SS4pmzswvnZSBH7UiP6HW78t/psDa+1hlH3pE54MU=\tPGTybNGf5q+8fXDdivzOmGcEVs8GyRBlGk4bPLY5K8E=\n"
                + "new.save\t-\tTl0RHGCtJdXTMRecPRGxFSikJalmQnBDh3P15qyFKSU=\n"
                + "removed.save\tJSNQEqJBirwYQDiNCzrTB8upazUbqEdJfLMot48DnFg=\t-\n";
            const string checksum = "p+jGNMGOY3ALG89AgCytmKQtU5OViPGWxiUUJcCck9M=";

            using DurableFileJournal journal = DurableFileJournal.Open(_root);
            journal.BeginWrite(Changes());
            for (int step = 0; step < CommitMarkerPublished; ++step)
            {
                Assert.IsTrue(journal.Advance());
            }

            string active = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            CollectionAssert.AreEqual(
                Encoding.ASCII.GetBytes(manifest),
                RealFile.ReadAllBytes(Path.Combine(active, "manifest"))
            );
            byte[] expected = Encoding.ASCII.GetBytes(checksum);
            CollectionAssert.AreEqual(
                expected,
                RealFile.ReadAllBytes(Path.Combine(active, "checksum"))
            );
            CollectionAssert.AreEqual(
                expected,
                RealFile.ReadAllBytes(Path.Combine(active, "committed"))
            );
            Complete(journal);
            AssertSaveSet(committed: true);
            AssertWorkspaceClean();
        }

        [Test]
        public void LongestVersionOneRecordsRestoreEveryFileAfterPublication()
        {
            const int FileCount = 64;
            const int NameLength = 96;
            Dictionary<string, byte[]> updates = new(FileCount);
            byte[] original = { 1 };
            for (int index = 0; index < FileCount; ++index)
            {
                string name = index.ToString(CultureInfo.InvariantCulture).PadLeft(NameLength, 'x');
                RealFile.WriteAllBytes(Path.Combine(_root, name), original);
                updates.Add(name, Array.Empty<byte>());
            }

            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                journal.BeginWrite(updates);
                for (int step = 0; step < FileCount + 4; ++step)
                {
                    Assert.IsTrue(journal.Advance());
                }
                foreach (string name in updates.Keys)
                {
                    Assert.IsEmpty(RealFile.ReadAllBytes(Path.Combine(_root, name)));
                }
            }

            using DurableFileJournal recovering = DurableFileJournal.Open(_root);
            Complete(recovering);
            AssertContents(updates, original);
            AssertWorkspaceClean();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReadsFrozenVersionOneJournalAndPreservesItsCommitOutcome(bool committed)
        {
            const string name = "legacy.save";
            const string before = "original version-one bytes";
            const string after = "updated version-one bytes";
            const string manifest =
                "WallstopDurableFile 1\nlegacy.save\tw2kbfN3R8TbeyKIj+Q5IIqaqIbcgEQrTTNMOfBlbGTs=\ttGILkHIdphFNdvuMCfUcj98I2dPS5EhR2cVcfhNSU/0=\n";
            const string checksum = "PmD56rx7cHbMSdoNRKp81BNrYyLgPZlFfi4mu2f3Rcc=";

            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                Assert.IsFalse(journal.Advance());
            }
            string recorded = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            Directory.CreateDirectory(recorded);
            RealFile.WriteAllText(Path.Combine(_root, name), after);
            RealFile.WriteAllText(Path.Combine(recorded, "manifest"), manifest);
            RealFile.WriteAllText(Path.Combine(recorded, "checksum"), checksum);
            RealFile.WriteAllText(Path.Combine(recorded, "0.before"), before);
            if (committed)
            {
                RealFile.WriteAllText(Path.Combine(recorded, "committed"), checksum);
            }

            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                Complete(journal);
                Assert.AreEqual(committed ? after : before, Read(name));
            }
            Assert.IsFalse(Directory.Exists(recorded));
        }

        [TestCase(DurableFileJournal.ManifestName, false)]
        [TestCase("checksum", false)]
        [TestCase(DurableFileJournal.CommitName, false)]
        [TestCase(DurableFileJournal.CommitName, true)]
        [TestCase(New, false)]
        [Platform(Exclude = "Win")]
        public void RecoveryRejectsLinkedRecordsAndDestinations(string name, bool dangling)
        {
            CrashAt(Write, CommitMarkerPublished);
            string active = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            string path = Path.Combine(
                string.Equals(name, New, StringComparison.Ordinal) ? _root : active,
                name
            );
            string evidence = Path.Combine(_root, "evidence");
            RealFile.Move(path, evidence);
            RealFile.CreateSymbolicLink(path, dangling ? Path.Combine(_root, "missing") : evidence);

            Assert.Catch<IOException>(() => DurableFileJournal.Open(_root).Dispose());
            AssertSaveSet(committed: true);
            Assert.IsTrue(Directory.Exists(active));
            Assert.IsTrue(RealFile.Exists(evidence));
        }

        [Test]
        public void CorruptCommittedContentsPreserveTheJournalForInspection()
        {
            CrashAt(Write, CommitMarkerPublished);
            string journal = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            RealFile.WriteAllText(Path.Combine(_root, New), "unexpected bytes");

            Assert.Throws<InvalidDataException>(() => DurableFileJournal.Open(_root).Dispose());
            Assert.IsTrue(RealFile.Exists(Path.Combine(journal, "0.before")));
            Assert.AreEqual(UpdatedFirst, Read(First));
            Assert.AreEqual("unexpected bytes", Read(New));
            Assert.IsNull(Read(Removed));
        }

        [Test]
        public void OversizedRecordLeavesDestinationsAndBeforeImagesUntouched()
        {
            CrashAt(Write, ReplacedCreatedAndDeleted);
            string journal = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            string manifest = Path.Combine(journal, DurableFileJournal.ManifestName);
            RealFile.WriteAllBytes(manifest, new byte[13 * 1024]);

            Assert.Throws<InvalidDataException>(() => DurableFileJournal.Open(_root).Dispose());
            AssertSaveSet(committed: true);
            Assert.AreEqual(OriginalFirst, RealFile.ReadAllText(Path.Combine(journal, "0.before")));
            Assert.AreEqual(
                OriginalRemoved,
                RealFile.ReadAllText(Path.Combine(journal, "2.before"))
            );
        }

        [TestCase(First, 4)]
        [TestCase(New, 5)]
        [TestCase(Removed, 6)]
        public void PublicationPreservesConflictingBytesAndTheUndoRecord(string name, int steps)
        {
            string path = Path.Combine(_root, name);
            string journal = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            using (DurableFileJournal writer = DurableFileJournal.Open(_root))
            {
                writer.BeginWrite(Changes());
                for (int step = 0; step < steps; ++step)
                {
                    Assert.IsTrue(writer.Advance());
                }
                RealFile.WriteAllText(path, "unexpected");
                Assert.Catch<IOException>(() => writer.Complete());
                Assert.IsFalse(
                    RealFile.Exists(Path.Combine(journal, DurableFileJournal.CommitName))
                );
                Assert.Throws<InvalidOperationException>(() => writer.Advance());
            }

            AssertConflictAndRepair(name);
        }

        [TestCase(First, false)]
        [TestCase(New, false)]
        [TestCase(Removed, false)]
        [TestCase(First, true)]
        [TestCase(New, true)]
        [TestCase(Removed, true)]
        public void RollbackPreservesConflictsBeforeAndDuringRestore(string name, bool afterOpen)
        {
            CrashAt(Write, ReplacedCreatedAndDeleted);
            string path = Path.Combine(_root, name);
            if (afterOpen)
            {
                using DurableFileJournal recovery = DurableFileJournal.Open(_root);
                RealFile.WriteAllText(path, "unexpected");
                Assert.Catch<IOException>(() => recovery.Complete());
            }
            else
            {
                RealFile.WriteAllText(path, "unexpected");
            }

            AssertConflictAndRepair(name);
        }

        [TestCase(First, "0.after")]
        [TestCase(New, "1.after")]
        public void PublicationPreservesAConflictDuringSourceVerification(
            string name,
            string staged
        )
        {
            string journal = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            string source = Path.Combine(journal, staged);
            string destination = Path.Combine(_root, name);
            using (DurableFileJournal writer = DurableFileJournal.Open(_root))
            {
                writer.BeginWrite(Changes());
                InjectConflictOnRead(source, destination);
                Assert.Catch<IOException>(() => writer.Complete());
                Assert.IsNull(SimulatedFile.AfterAttributesRead);
            }
            AssertConflictAndRepair(name);
        }

        [TestCase(First, "0.before", false)]
        [TestCase(First, "0.before", true)]
        [TestCase(Removed, "2.before", false)]
        [TestCase(Removed, "2.before", true)]
        public void RollbackPreservesAConflictDuringRestore(
            string name,
            string original,
            bool afterMissingCheck
        )
        {
            CrashAt(Write, ReplacedCreatedAndDeleted);
            string journal = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            string source = Path.Combine(journal, original);
            string destination = Path.Combine(_root, name);
            if (afterMissingCheck)
            {
                RealFile.Delete(destination);
            }

            using (DurableFileJournal recovery = DurableFileJournal.Open(_root))
            {
                InjectConflictOnRead(source, destination, afterMissingCheck);
                Assert.Catch<IOException>(() => recovery.Complete());
                Assert.IsNull(SimulatedFile.AfterAttributesRead);
                Assert.IsNull(SimulatedFile.AfterMissingTextRead);
            }
            AssertConflictAndRepair(name);
        }

        [Test]
        public void CreationModeRejectsDeletionAndEndsWithTheBatch()
        {
            using DurableFileJournal writer = DurableFileJournal.Open(_root);
            Dictionary<string, byte[]> files = new() { [New] = null };
            Assert.Throws<ArgumentException>(() => writer.BeginWrite(files, createOnly: true));
            files[New] = Encoding.UTF8.GetBytes(NewContents);
            writer.BeginWrite(files, createOnly: true);
            writer.Complete();
            Assert.AreEqual(NewContents, Read(New));

            files[New] = null;
            writer.BeginWrite(files);
            writer.Complete();
            Assert.IsNull(Read(New));
            AssertSaveSet(committed: false);
        }

        [Test]
        public void RollbackCanRecreateAMissingReplacement()
        {
            CrashAt(Write, ReplacedCreatedAndDeleted);
            RealFile.Delete(Path.Combine(_root, First));
            RecoverAndAssert(committed: false);
        }

        [Test]
        public void CorruptBeforeImagePreventsEveryRestore()
        {
            CrashAt(Write, ReplacedCreatedAndDeleted);
            string journal = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            RealFile.WriteAllText(Path.Combine(journal, "2.before"), "corrupt");

            Assert.Throws<InvalidDataException>(() => DurableFileJournal.Open(_root).Dispose());
            AssertSaveSet(committed: true);
            Assert.IsTrue(Directory.Exists(journal));
        }

        [Test]
        public void FileSizeRefusalKeepsOldFilesAndAllowsRetry()
        {
            if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess)
            {
                Assert.Ignore("Requires the Linux 64-bit RLIMIT_FSIZE ABI.");
            }

            using (Process child = StartWorker(Limit, 2))
            {
                try
                {
                    Assert.IsTrue(child.WaitForExit(TimeoutMilliseconds));
                    Assert.AreEqual(
                        Program.OwnershipRefused,
                        child.ExitCode,
                        child.StandardError.ReadToEnd()
                    );
                    Assert.IsTrue(
                        Directory.Exists(WorkspacePath(DurableFileJournal.StagingDirectoryName))
                    );
                    AssertSaveSet(committed: false);
                }
                finally
                {
                    KillAndReap(child);
                }
            }

            RecoverAndAssert(committed: false);
            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                journal.BeginWrite(Changes());
                Complete(journal);
            }
            AssertSaveSet(committed: true);
        }

        [TestCase(Write)]
        [TestCase(Recover)]
        public void OtherProcessesCannotReadOrPublishWhileWriterOwnsTheJournal(string operation)
        {
            using (Process writer = StartWorker(Write, 5))
            {
                try
                {
                    RequireCheckpoint(writer);
                    using Process competitor = StartWorker(operation, 13);
                    try
                    {
                        Assert.IsTrue(competitor.WaitForExit(TimeoutMilliseconds));
                        Assert.AreEqual(
                            Program.OwnershipRefused,
                            competitor.ExitCode,
                            competitor.StandardError.ReadToEnd()
                        );
                        Assert.AreEqual(UpdatedFirst, Read(First));
                        Assert.IsNull(Read(New));
                        Assert.AreEqual(OriginalRemoved, Read(Removed));
                    }
                    finally
                    {
                        KillAndReap(competitor);
                    }
                }
                finally
                {
                    KillAndReap(writer);
                }
            }

            RecoverAndAssert(committed: false);
        }

        [Test]
        public void DistinctRootsAndOrdinaryWritesStayIndependent()
        {
            using Process child = StartWorker(DifferentRoots, 0);
            try
            {
                RequireCheckpoint(child);
                Assert.AreEqual(UpdatedFirst, Read(First));
                child.StandardInput.WriteLine();
                Assert.IsTrue(child.WaitForExit(TimeoutMilliseconds));
                Assert.AreEqual(0, child.ExitCode, child.StandardError.ReadToEnd());
            }
            finally
            {
                KillAndReap(child);
            }
        }

        [Test]
        public void MacJournalLeavesPublicDirectorySynchronizationUnavailable()
        {
            if (!OperatingSystem.IsMacOS())
            {
                Assert.Ignore("Requires Apple Silicon and local APFS.");
            }

            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                Assert.Throws<PlatformNotSupportedException>(() => DurableFileSync.Open(_root));
            }

            Assert.IsFalse(
                DurableFile.TryCompareExchangeBytes(
                    Path.Combine(_root, First),
                    Encoding.UTF8.GetBytes(OriginalFirst),
                    Encoding.UTF8.GetBytes(UpdatedFirst),
                    syncParentDirectory: true,
                    out bool exchanged,
                    out Exception error
                )
            );
            Assert.IsFalse(exchanged);
            Assert.IsNotNull(error);
            AssertSaveSet(committed: false);
        }

        [TestCase(22, true)]
        [TestCase(25, true)]
        [TestCase(45, true)]
        [TestCase(102, true)]
        [TestCase(5, false)]
        public void MacJournalCannotDowngradeTheHardwareBarrier(int error, bool ordinaryFallback)
        {
            Assert.AreEqual(ordinaryFallback, DurableFileSync.CanUseMacSyncFallback(error, false));
            Assert.IsFalse(DurableFileSync.CanUseMacSyncFallback(error, true));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FullApfsImagePreservesOriginalsAcrossRetry(bool recovering)
        {
            string volume = Environment.GetEnvironmentVariable(ImageVariable);
            if (!OperatingSystem.IsMacOS() || string.IsNullOrWhiteSpace(volume))
            {
                Assert.Ignore("Requires the disposable APFS image.");
            }

            const int chunk = 1 << 20;
            DriveInfo image = new(volume);
            Assert.That(image.TotalSize, Is.InRange(1L, 128L * chunk));
            Assert.AreNotEqual(
                image.TotalSize,
                new DriveInfo(Path.GetDirectoryName(volume)).TotalSize
            );
            byte[] before = RandomNumberGenerator.GetBytes(8 * chunk);
            string destination = Path.Combine(_root, First);
            RealFile.WriteAllBytes(destination, before);
            if (recovering)
            {
                CrashAt(Write, ReplacedCreatedAndDeleted);
                AssertSaveSet(committed: true);
            }

            string pressure = Path.Combine(_root, "pressure");
            try
            {
                using DurableFileJournal journal = DurableFileJournal.Open(_root);
                if (!recovering)
                {
                    journal.BeginWrite(Changes());
                }
                using (FileStream stream = new(pressure, FileMode.CreateNew, FileAccess.Write))
                {
                    IOException full = Assert.Catch<IOException>(() =>
                    {
                        for (int i = 0; i < 128; ++i)
                        {
                            stream.Write(before, 0, chunk);
                            stream.Flush(flushToDisk: true);
                        }
                    });
                    AssertDiskFull(full);
                }

                AssertDiskFull(Assert.Catch<IOException>(() => Complete(journal)));
                if (recovering)
                {
                    string active = WorkspacePath(DurableFileJournal.JournalDirectoryName);
                    Assert.AreEqual(2, Directory.GetFiles(active, "*.before").Length);
                }
                else
                {
                    Assert.IsTrue(
                        before.AsSpan().SequenceEqual(RealFile.ReadAllBytes(destination))
                    );
                    Assert.AreEqual(OriginalRemoved, Read(Removed));
                    Assert.IsNull(Read(New));
                }
            }
            finally
            {
                RealFile.Delete(pressure);
            }

            for (int attempt = 0; attempt < 2; ++attempt)
            {
                using DurableFileJournal journal = DurableFileJournal.Open(_root);
                Complete(journal);
                Assert.IsTrue(before.AsSpan().SequenceEqual(RealFile.ReadAllBytes(destination)));
                Assert.AreEqual(OriginalRemoved, Read(Removed));
                Assert.IsNull(Read(New));
                AssertWorkspaceClean();
            }
        }

        [TestCase("dot")]
        [TestCase("alias")]
        [TestCase("case")]
        [TestCase("direct")]
        public void ThreadsUsingEquivalentRootPathsWaitForTheSameOwner(string spelling)
        {
            string equivalent = Path.Combine(_root, ".");
            if (string.Equals(spelling, "case", StringComparison.Ordinal))
            {
                equivalent = Path.Combine(
                    Path.GetDirectoryName(_root),
                    Path.GetFileName(_root).ToUpperInvariant()
                );
                if (!Directory.Exists(equivalent))
                {
                    Assert.Ignore("Requires a case-insensitive directory.");
                }
            }
            else if (string.Equals(spelling, "direct", StringComparison.Ordinal))
            {
                if (OperatingSystem.IsWindows())
                {
                    Assert.Ignore("Creating symbolic links requires Windows privileges.");
                }
                equivalent = Path.Combine(_root, "linked");
                Directory.CreateSymbolicLink(equivalent, _root);
            }
            else if (string.Equals(spelling, "alias", StringComparison.Ordinal))
            {
                if (OperatingSystem.IsWindows())
                {
                    equivalent = @"\\?\" + _root;
                }
                else
                {
                    string alias = Path.Combine(_root, "alias");
                    Directory.CreateSymbolicLink(alias, Path.GetDirectoryName(_root));
                    equivalent = Path.Combine(alias, Path.GetFileName(_root));
                }
            }

            using ManualResetEventSlim started = new();
            using ManualResetEventSlim opened = new();
            Task waiter;
            using (DurableFileJournal journal = DurableFileJournal.Open(_root))
            {
                journal.BeginWrite(Changes());
                for (int step = 0; step < 5; ++step)
                {
                    Assert.IsTrue(journal.Advance());
                }

                waiter = Task.Run(() =>
                {
                    started.Set();
                    using DurableFileJournal competing = DurableFileJournal.Open(equivalent);
                    Complete(competing);
                    AssertSaveSet(committed: true);
                    opened.Set();
                });

                Assert.IsTrue(started.Wait(TimeoutMilliseconds));
                Assert.IsFalse(
                    opened.Wait(200),
                    "The reader opened before the writer released its ownership."
                );
                Complete(journal);
            }
            Assert.IsTrue(waiter.Wait(TimeoutMilliseconds));
            Assert.IsTrue(opened.IsSet);
        }

        [Test]
        public void ExistingSingleFileApisSerializeContendingProcessLocalCompareExchanges()
        {
            string destination = Path.Combine(_root, First);
            byte[] zero = { 0 };
            RealFile.WriteAllBytes(destination, zero);
            Parallel.For(0, 4, _ =>
            {
                for (int increment = 0; increment < 16; ++increment)
                {
                    for (int attempt = 0; ; ++attempt)
                    {
                        Assert.Less(attempt, 128);
                        Assert.IsTrue(
                            DurableFile.TryReadAllBytes(
                                destination,
                                out PooledArray<byte> lease,
                                out Exception readError
                            ),
                            readError?.ToString()
                        );
                        byte previous;
                        using (lease)
                        {
                            previous = lease.array[0];
                        }
                        byte[] current = { previous };
                        byte[] next = { (byte)(previous + 1) };
                        Assert.IsTrue(
                            DurableFile.TryCompareExchangeBytes(
                                destination,
                                current,
                                next,
                                out bool exchanged,
                                out Exception error
                            ),
                            error?.ToString()
                        );
                        if (exchanged)
                        {
                            break;
                        }
                    }
                }
            });
            CollectionAssert.AreEqual(new byte[] { 64 }, RealFile.ReadAllBytes(destination));
        }

        [Category("Performance")]
        [TestCase(1, 128)]
        [TestCase(48, 128)]
        [TestCase(48, 4096)]
        [TestCase(1, 8388608)]
        [Explicit(
            "Runs a representative storage measurement on a caller-selected host filesystem."
        )]
        public void MeasurePublicationAndRecovery(int files, int bytesPerFile)
        {
            Dictionary<string, byte[]> updates = new(files);
            byte[] baseline = Program.CreateContents(bytesPerFile);
            byte[] candidate = (byte[])baseline.Clone();
            candidate[0] = 255;
            for (int index = 0; index < files; ++index)
            {
                updates.Add($"slot-{index}.save", candidate);
            }

            const int Samples = 7;
            List<double> direct = new(Samples);
            List<double> transaction = new(Samples);
            List<double> recovery = new(Samples);
            List<long> directAllocations = new(Samples);
            List<long> transactionAllocations = new(Samples);
            List<long> recoveryAllocations = new(Samples);
            Stopwatch timer = new();
            long stagedBytes = 0;
            for (int sample = -2; sample < Samples; ++sample)
            {
                if (sample % 2 != 0)
                {
                    MeasureDirect(updates, baseline, sample, direct, directAllocations);
                }
                foreach (string name in updates.Keys)
                {
                    RealFile.WriteAllBytes(Path.Combine(_root, name), baseline);
                }
                long startingAllocation = GC.GetAllocatedBytesForCurrentThread();
                timer.Restart();
                using (DurableFileJournal journal = DurableFileJournal.Open(_root))
                {
                    journal.BeginWrite(updates);
                    Complete(journal);
                }
                timer.Stop();
                if (0 <= sample)
                {
                    transaction.Add(timer.Elapsed.TotalMilliseconds);
                    transactionAllocations.Add(
                        GC.GetAllocatedBytesForCurrentThread() - startingAllocation
                    );
                }
                AssertContents(updates);
                AssertWorkspaceClean();
                if (sample % 2 == 0)
                {
                    MeasureDirect(updates, baseline, sample, direct, directAllocations);
                }

                foreach (string name in updates.Keys)
                {
                    RealFile.WriteAllBytes(Path.Combine(_root, name), baseline);
                }
                using (DurableFileJournal interrupted = DurableFileJournal.Open(_root))
                {
                    interrupted.BeginWrite(updates);
                    for (int step = 0; step < files + 4; ++step)
                    {
                        Assert.IsTrue(interrupted.Advance());
                        if (step == 1)
                        {
                            stagedBytes = 0;
                            foreach (
                                string path in Directory.GetFiles(
                                    WorkspacePath(DurableFileJournal.StagingDirectoryName)
                                )
                            )
                            {
                                stagedBytes += new FileInfo(path).Length;
                            }
                        }
                    }
                    AssertContents(updates);
                    string active = WorkspacePath(DurableFileJournal.JournalDirectoryName);
                    Assert.IsTrue(Directory.Exists(active));
                    Assert.IsFalse(
                        RealFile.Exists(Path.Combine(active, DurableFileJournal.CommitName))
                    );
                }

                startingAllocation = GC.GetAllocatedBytesForCurrentThread();
                timer.Restart();
                using (DurableFileJournal recovering = DurableFileJournal.Open(_root))
                {
                    Complete(recovering);
                }
                timer.Stop();
                if (0 <= sample)
                {
                    recovery.Add(timer.Elapsed.TotalMilliseconds);
                    recoveryAllocations.Add(
                        GC.GetAllocatedBytesForCurrentThread() - startingAllocation
                    );
                }
                AssertContents(updates, baseline);
                AssertWorkspaceClean();
            }

            TestContext.WriteLine(
                $"files={files}; bytes per file={bytesPerFile}; staged bytes={stagedBytes}"
            );
            TestContext.WriteLine($"direct ms: {string.Join(", ", direct)}");
            TestContext.WriteLine($"journal ms: {string.Join(", ", transaction)}");
            TestContext.WriteLine($"recovery ms: {string.Join(", ", recovery)}");
            TestContext.WriteLine(
                $"direct allocated bytes: {string.Join(", ", directAllocations)}"
            );
            TestContext.WriteLine(
                $"journal allocated bytes: {string.Join(", ", transactionAllocations)}"
            );
            TestContext.WriteLine(
                $"recovery allocated bytes: {string.Join(", ", recoveryAllocations)}"
            );
            Assert.AreEqual(Samples, direct.Count);
            Assert.AreEqual(Samples, transaction.Count);
            Assert.AreEqual(Samples, recovery.Count);
        }

        private void MeasureDirect(
            Dictionary<string, byte[]> updates,
            byte[] baseline,
            int sample,
            List<double> observations,
            List<long> allocations
        )
        {
            foreach (string name in updates.Keys)
            {
                RealFile.WriteAllBytes(Path.Combine(_root, name), baseline);
            }
            Stopwatch timer = new();
            long startingAllocation = GC.GetAllocatedBytesForCurrentThread();
            timer.Start();
            foreach (KeyValuePair<string, byte[]> entry in updates)
            {
                if (
                    !DurableFile.TryWriteAllBytes(
                        Path.Combine(_root, entry.Key),
                        entry.Value,
                        out Exception failure
                    )
                )
                {
                    Assert.Fail(failure?.ToString());
                }
            }
            timer.Stop();
            if (0 <= sample)
            {
                observations.Add(timer.Elapsed.TotalMilliseconds);
                allocations.Add(GC.GetAllocatedBytesForCurrentThread() - startingAllocation);
            }
            AssertContents(updates);
            AssertWorkspaceClean();
        }

        private void AssertContents(Dictionary<string, byte[]> updates, byte[] previous = null)
        {
            foreach (KeyValuePair<string, byte[]> entry in updates)
            {
                byte[] actual = RealFile.ReadAllBytes(Path.Combine(_root, entry.Key));
                byte[] expected = previous ?? entry.Value;
                Assert.IsTrue(expected.AsSpan().SequenceEqual(actual), entry.Key);
            }
        }

        private Process StartWorker(string operation, int steps)
        {
            ProcessStartInfo start = new()
            {
                FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                RedirectStandardInput = true,
            };
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
            start.ArgumentList.Add(WorkerCommand);
            start.ArgumentList.Add(_root);
            start.ArgumentList.Add(operation);
            start.ArgumentList.Add(steps.ToString(CultureInfo.InvariantCulture));
            return Process.Start(start);
        }

        private void CrashAt(string operation, int steps)
        {
            using Process child = StartWorker(operation, steps);
            try
            {
                RequireCheckpoint(child);
            }
            finally
            {
                KillAndReap(child);
            }
            Assert.AreNotEqual(0, child.ExitCode);
        }

        private void AssertConflictAndRepair(string name)
        {
            string journal = WorkspacePath(DurableFileJournal.JournalDirectoryName);
            string first = Read(First);
            string created = Read(New);
            string removed = Read(Removed);
            for (int attempt = 0; attempt < 2; ++attempt)
            {
                Assert.Catch<IOException>(() => DurableFileJournal.Open(_root).Dispose());
                Assert.AreEqual("unexpected", Read(name));
                Assert.AreEqual(first, Read(First));
                Assert.AreEqual(created, Read(New));
                Assert.AreEqual(removed, Read(Removed));
                Assert.AreEqual(
                    OriginalFirst,
                    RealFile.ReadAllText(Path.Combine(journal, "0.before"))
                );
                Assert.AreEqual(
                    OriginalRemoved,
                    RealFile.ReadAllText(Path.Combine(journal, "2.before"))
                );
                Assert.IsTrue(
                    RealFile.Exists(Path.Combine(journal, DurableFileJournal.ManifestName))
                );
            }

            RealFile.Delete(Path.Combine(_root, name));
            RecoverAndAssert(committed: false);
        }

        private void AssertRecoveredSnapshot(bool committed)
        {
            string[] names = { First, New, Removed };
            for (int pass = 0; pass < 2; ++pass)
            {
                bool success = DurableFileSet.TryRead(
                    _root,
                    names,
                    1024,
                    out DurableFileSet snapshot,
                    out Exception error
                );
                Assert.IsTrue(success, error?.ToString());
                AssertSaveSet(committed);
                foreach (string name in names)
                {
                    Assert.IsTrue(snapshot.TryGetBytes(name, out byte[] bytes));
                    Assert.AreEqual(
                        Read(name),
                        bytes == null ? null : Encoding.UTF8.GetString(bytes)
                    );
                }
                AssertWorkspaceClean();
            }
        }

        private void RecoverAndAssert(bool committed)
        {
            for (int opening = 0; opening < 2; ++opening)
            {
                using (DurableFileJournal journal = DurableFileJournal.Open(_root))
                {
                    Complete(journal);
                    AssertSaveSet(committed);
                }
                AssertWorkspaceClean();
            }
        }

        private void AssertWorkspaceClean()
        {
            Assert.IsFalse(
                Directory.Exists(WorkspacePath(DurableFileJournal.StagingDirectoryName))
            );
            Assert.IsFalse(
                Directory.Exists(WorkspacePath(DurableFileJournal.JournalDirectoryName))
            );
            Assert.IsFalse(
                Directory.Exists(WorkspacePath(DurableFileJournal.RetiredDirectoryName))
            );
        }

        private void AssertSaveSet(bool committed)
        {
            Assert.AreEqual(committed ? UpdatedFirst : OriginalFirst, Read(First));
            Assert.AreEqual(committed ? NewContents : null, Read(New));
            Assert.AreEqual(committed ? null : OriginalRemoved, Read(Removed));
        }

        private string WorkspacePath(string entry)
        {
            return Path.Combine(_root, DurableFileJournal.WorkspaceDirectoryName, entry);
        }

        private string Read(string name)
        {
            string path = Path.Combine(_root, name);
            return RealFile.Exists(path) ? RealFile.ReadAllText(path) : null;
        }
    }
}
