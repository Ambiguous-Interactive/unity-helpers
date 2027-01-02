// MIT License - Copyright (c) 2027 wallstop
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
    using NativePlatform = System.Runtime.InteropServices.RuntimeInformation;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class DurableFileSetTests
    {
        private const string First = "first.bin";
        private const string Second = "second.bin";
        private const int Limit = 4;

        private static readonly TimeSpan WorkerTimeout = TimeSpan.FromSeconds(20);

        private string _root;
        private string _directory;

        internal static string GetTemporaryRoot()
        {
#if NET9_0_OR_GREATER
            const string TestVolume = "WALLSTOP_JOURNAL_TEST_VOLUME";
            string volume = Environment.GetEnvironmentVariable(TestVolume);
            if (!string.IsNullOrWhiteSpace(volume))
            {
                return volume;
            }
#endif
            return DurableFileSidecarMoveTests.GetTemporaryRoot();
        }

        private static Dictionary<string, byte[]> Replacement()
        {
            return new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                { First, new byte[] { 3, 4 } },
                { Second, new byte[] { 5, 6 } },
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
            _root = Path.Combine(GetTemporaryRoot(), $"file-set-{Guid.NewGuid():N}");
            _directory = Path.Combine(_root, "records");
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void InvalidSelectionNeverOpensTheWorkspace()
        {
            AssertReadFailure(null, Limit);
            AssertReadFailure(Array.Empty<string>(), Limit);
            AssertReadFailure(new string[65], Limit);
            AssertReadFailure(new[] { First, First }, Limit);
            AssertReadFailure(new[] { First, "FIRST.BIN" }, Limit);
            AssertReadFailure(new[] { First }, -1);
            AssertReadFailure(new[] { new string('x', 97) }, Limit);
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(_directory));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        [TestCase(".hidden")]
        [TestCase("parent/file")]
        [TestCase("parent\\file")]
        [TestCase("bad..name")]
        [TestCase("name.")]
        [TestCase("Lpt2.txt")]
        [TestCase("con")]
        public void InvalidNamesDoNotCreateAnyEntries(string name)
        {
            AssertReadFailure(new[] { First, name }, Limit);
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(_directory));
        }

        [Test]
        public void MissingUnreadableAndOversizedFilesStayDistinct()
        {
            DurableFileSet empty = Read(0);
            Assert.IsTrue(Bytes(empty, First) == null);
            Assert.IsFalse(empty.TryGetBytes("FIRST.BIN", out byte[] unselected));
            Assert.IsTrue(unselected == null);
            Assert.IsFalse(empty.TryGetBytes(null, out byte[] invalid));
            Assert.IsTrue(invalid == null);

            File.WriteAllBytes(Path.Combine(_directory, First), Array.Empty<byte>());
            CollectionAssert.IsEmpty(Bytes(Read(0), First));
            Directory.CreateDirectory(Path.Combine(_directory, Second));
            AssertReadFailure(new[] { First, Second }, Limit);
            Directory.Delete(Path.Combine(_directory, Second));
            WriteOriginals();
            AssertReadFailure(new[] { First, Second }, Limit - 1);
            AssertReadFailure(new[] { First }, 1);
            AssertOriginals(Read());
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(65535)]
        [TestCase(65536)]
        [TestCase(65537)]
        [TestCase(131073)]
        public void WriterVersionChecksEveryByteAndTheAggregateLimit(int size)
        {
            Read();
            string first = Path.Combine(_directory, First);
            string second = Path.Combine(_directory, Second);
            byte[] original = new byte[size];
            if (0 < size)
            {
                original[size - 1] = 7;
            }
            File.WriteAllBytes(first, original);
            File.WriteAllBytes(second, new byte[] { 8 });
            string[] names = { First, Second };
            AssertReadFailure(names, size);
            int limit = size + 1;
            Assert.IsTrue(
                DurableFileSet.TryReadVersion(
                    _directory,
                    names,
                    limit,
                    out DurableFileSetVersion version,
                    out Exception error
                ),
                error?.ToString()
            );
            DurableFileSet before = Read(limit, names);
            names[0] = "changed.bin";
            byte[] nextFirst = new byte[size];
            byte[] nextSecond = { 9 };
            Dictionary<string, byte[]> changes = new()
            {
                { First, nextFirst },
                { Second, new byte[] { 9, 10 } },
            };
            Assert.AreEqual(
                DurableFileSetOutcome.Rejected,
                version.CompareExchange(_directory, changes, out error)
            );
            Assert.IsTrue(error is ArgumentException);
            changes[Second] = nextSecond;
            if (0 < size)
            {
                File.WriteAllBytes(first, nextFirst);
            }
            else
            {
                File.Delete(first);
            }
            Assert.AreEqual(
                DurableFileSetOutcome.Conflict,
                version.CompareExchange(_directory, changes, out error)
            );
            Assert.IsTrue(error == null);
            CollectionAssert.AreEqual(new byte[] { 8 }, File.ReadAllBytes(second));
            File.WriteAllBytes(first, original);
            Assert.AreEqual(
                DurableFileSetOutcome.Committed,
                version.CompareExchange(_directory, changes, out error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            nextSecond[0] = 10;
            Assert.AreEqual(
                DurableFileSetOutcome.Conflict,
                before.Version.CompareExchange(_directory, changes, out error)
            );
            Assert.IsTrue(error == null);
            CollectionAssert.AreEqual(original, Bytes(before, First));
            CollectionAssert.AreEqual(new byte[] { 8 }, Bytes(before, Second));
            CollectionAssert.AreEqual(new byte[size], File.ReadAllBytes(first));
            CollectionAssert.AreEqual(new byte[] { 9 }, File.ReadAllBytes(second));
        }

        [Test]
        public void WriterVersionDistinguishesEmptyFilesFromAbsentOnes()
        {
            Read();
            string[] names = { First, Second };
            Assert.IsTrue(
                DurableFileSet.TryReadVersion(
                    _directory,
                    names,
                    0,
                    out DurableFileSetVersion version,
                    out Exception error
                ),
                error?.ToString()
            );
            Dictionary<string, byte[]> changes = new()
            {
                { First, Array.Empty<byte>() },
                { Second, Array.Empty<byte>() },
            };
            Assert.AreEqual(
                DurableFileSetOutcome.Committed,
                version.CompareExchange(_directory, changes, out error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            Assert.AreEqual(
                DurableFileSetOutcome.Conflict,
                version.CompareExchange(_directory, changes, out error)
            );
            Assert.IsTrue(error == null);
            DurableFileSet current = Read(0);
            CollectionAssert.IsEmpty(Bytes(current, First));
            CollectionAssert.IsEmpty(Bytes(current, Second));
        }

        [Test]
        public void ConditionalReplacementPreservesOldSnapshotsAndUnrelatedFiles()
        {
            string[] names = { First, Second };
            byte[] original = { 1, 2 };
            File.WriteAllBytes(Path.Combine(_directory, First), original);
            string unrelated = Path.Combine(_directory, "extra.txt");
            File.WriteAllText(unrelated, "keep");
            DurableFileSet before = Read(Limit, names);
            names[0] = "other";
            byte[] extracted = Bytes(before, First);
            extracted[0] = 8;
            CollectionAssert.AreEqual(original, Bytes(before, First));
            Assert.IsTrue(Bytes(before, Second) == null);

            byte[] shared = { 9, 7 };
            Dictionary<string, byte[]> changes = new() { { Second, shared }, { First, shared } };
            Assert.AreEqual(
                DurableFileSetOutcome.Committed,
                before.CompareExchange(_directory, changes, out Exception error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            shared[0] = 4;
            CollectionAssert.AreEqual(original, Bytes(before, First));
            Assert.IsTrue(Bytes(before, Second) == null);
            Assert.AreEqual(
                DurableFileSetOutcome.Conflict,
                before.CompareExchange(_directory, changes, out Exception conflict)
            );
            Assert.IsTrue(conflict == null);
            DurableFileSet after = Read();
            foreach (string name in changes.Keys)
            {
                CollectionAssert.AreEqual(new byte[] { 9, 7 }, Bytes(after, name));
                CollectionAssert.AreEqual(
                    Bytes(after, name),
                    File.ReadAllBytes(Path.Combine(_directory, name))
                );
            }
            Assert.AreEqual("keep", File.ReadAllText(unrelated));
            Assert.AreEqual(2, Directory.GetFiles(_directory, "*.bin").Length);
        }

        [Test]
        public void InvalidReplacementsRetainEveryOriginal()
        {
            WriteOriginals();
            DurableFileSet snapshot = Read();
            AssertRejected(snapshot, null);
            Dictionary<string, byte[]> changes = Replacement();
            changes.Remove(Second);
            AssertRejected(snapshot, changes);
            changes.Add("SECOND.BIN", Array.Empty<byte>());
            AssertRejected(snapshot, changes);
            changes.Add(Second, Array.Empty<byte>());
            AssertRejected(snapshot, changes);
            changes.Remove("SECOND.BIN");
            changes[Second] = null;
            AssertRejected(snapshot, changes);
            changes[Second] = new byte[3];
            AssertRejected(snapshot, changes);
            AssertOriginals(Read());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void UnexpectedOccupancyOrRemovalRejectsBothReplacements(bool create)
        {
            string second = Path.Combine(_directory, Second);
            WriteOriginals();
            if (create)
            {
                File.Delete(second);
            }
            DurableFileSet snapshot = Read();
            if (create)
            {
                File.WriteAllBytes(second, Array.Empty<byte>());
            }
            else
            {
                File.Delete(second);
            }
            AssertConflict(snapshot);
            DurableFileSet current = Read();
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, Bytes(current, First));
            Assert.AreEqual(create, Bytes(current, Second) != null);
            Assert.IsFalse(
                Directory.Exists(
                    Path.Combine(
                        _directory,
                        DurableFileJournal.WorkspaceDirectoryName,
                        DurableFileJournal.StagingDirectoryName
                    )
                )
            );
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ChangedOriginalIsNeverOverwritten(int length)
        {
            WriteOriginals();
            DurableFileSet before = Read();
            byte[] changed = new byte[length];
            string second = Path.Combine(_directory, Second);
            File.WriteAllBytes(second, changed);
            AssertConflict(before);
            CollectionAssert.AreEqual(changed, File.ReadAllBytes(second));
            CollectionAssert.AreEqual(
                new byte[] { 1, 2 },
                File.ReadAllBytes(Path.Combine(_directory, First))
            );
        }

        [Test]
        public void SnapshotRejectsAnotherDirectoryAndAReplacementAtTheSamePath()
        {
            DurableFileSet snapshot = Read();
            string other = Path.Combine(_root, "other");
            Directory.CreateDirectory(other);
            Assert.AreEqual(
                DurableFileSetOutcome.Conflict,
                snapshot.CompareExchange(other, Replacement(), out _)
            );
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(other));
            Directory.Move(_directory, Path.Combine(_root, "prior"));
            Directory.CreateDirectory(_directory);
            AssertConflict(snapshot);
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(_directory));
        }

        [Test]
        public void UnknownWorkspaceContentsBlockReadingAndWriting()
        {
            WriteOriginals();
            DurableFileSet before = Read();
            string unknown = Path.Combine(
                _directory,
                DurableFileJournal.WorkspaceDirectoryName,
                "unknown"
            );
            File.WriteAllText(unknown, "keep");
            AssertReadFailure(new[] { First, Second }, Limit);
            Assert.AreEqual(
                DurableFileSetOutcome.RecoveryRequired,
                before.CompareExchange(_directory, Replacement(), out Exception error)
            );
            Assert.IsTrue(error is InvalidDataException);
            Assert.AreEqual("keep", File.ReadAllText(unknown));
            File.Delete(unknown);
            AssertOriginals(Read());
        }

        [Test]
        public void CancelledWorkerReadsLeaveTheDirectoryEmpty()
        {
            CancellationToken cancelled = new(true);
            string[] names = { First, Second };
            Task<FileOperationResult<DurableFileSet>> read = DurableFileSet.ReadAsync(
                _directory,
                names,
                Limit,
                cancelled
            );
            Task<FileOperationResult<DurableFileSetVersion>> version =
                DurableFileSet.ReadVersionAsync(_directory, names, Limit, cancelled);
            Assert.IsTrue(read.IsCompleted && version.IsCompleted);
            Assert.IsTrue(read.Result.Error is OperationCanceledException);
            Assert.IsTrue(version.Result.Error is OperationCanceledException);
            Assert.IsTrue(read.Result.Value == null && version.Result.Value == null);
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(_directory));
        }

#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
        [Test]
        public void WorkerReadsRefuseInlineJournalAccess()
        {
            string[] names = { First, Second };
            Task<FileOperationResult<DurableFileSet>> read = DurableFileSet.ReadAsync(
                _directory,
                names,
                Limit
            );
            Task<FileOperationResult<DurableFileSetVersion>> version =
                DurableFileSet.ReadVersionAsync(_directory, names, Limit);
            Assert.IsTrue(read.IsCompleted && version.IsCompleted);
            Assert.IsTrue(read.Result.Error is PlatformNotSupportedException);
            Assert.IsTrue(version.Result.Error is PlatformNotSupportedException);
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(_directory));
        }

        [Test]
        public void WorkerExchangesRefuseInlinePublication()
        {
            WriteOriginals();
            DurableFileSet snapshot = Read();
            Task<(DurableFileSetOutcome Outcome, Exception Error)> full =
                snapshot.CompareExchangeAsync(_directory, Replacement());
            Task<(DurableFileSetOutcome Outcome, Exception Error)> version =
                snapshot.Version.CompareExchangeAsync(_directory, Replacement());
            Assert.IsTrue(full.IsCompleted && version.IsCompleted);
            Assert.AreEqual(DurableFileSetOutcome.Rejected, full.Result.Outcome);
            Assert.AreEqual(DurableFileSetOutcome.Rejected, version.Result.Outcome);
            Assert.IsTrue(full.Result.Error is PlatformNotSupportedException);
            Assert.IsTrue(version.Result.Error is PlatformNotSupportedException);
            AssertOriginals(Read());
        }
#else
        [Test]
        public void QueuedExchangeOwnsItsInputsAndStaleVersionsCannotOverwriteIt()
        {
            WriteOriginals();
            DurableFileSet snapshot = Read();
            string[] names = { First, Second };
            Dictionary<string, byte[]> replacements = Replacement();
            using ManualResetEventSlim release = new();
            Task<FileOperationResult<bool>> blocker = FileOperationQueue.Enqueue(_directory, _ =>
                release.Wait(WorkerTimeout)
            );
            Task<FileOperationResult<DurableFileSet>> read;
            Task<FileOperationResult<DurableFileSetVersion>> version;
            Task<(DurableFileSetOutcome Outcome, Exception Error)> exchange;
            Task<FileOperationResult<DurableFileSet>> latest;
            try
            {
                read = DurableFileSet.ReadAsync(_directory, names, Limit);
                version = DurableFileSet.ReadVersionAsync(_directory, names, Limit);
                exchange = snapshot.CompareExchangeAsync(_directory, replacements);
                latest = DurableFileSet.ReadAsync(_directory, names, Limit);
                Assert.IsFalse(
                    read.IsCompleted
                        || version.IsCompleted
                        || exchange.IsCompleted
                        || latest.IsCompleted
                );
                names[0] = Second;
                Assert.IsTrue(replacements.TryGetValue(First, out byte[] original));
                original[0] = 99;
                replacements.Clear();
            }
            finally
            {
                release.Set();
            }
            Assert.IsTrue(FileOperationQueue.TryWait(_directory, WorkerTimeout));
            Assert.IsTrue(blocker.Result.Value);
            Assert.IsTrue(read.Result.Succeeded, read.Result.Error?.ToString());
            AssertOriginals(read.Result.Value);
            Assert.IsTrue(exchange.Wait(WorkerTimeout));
            Assert.AreEqual(
                DurableFileSetOutcome.Committed,
                exchange.Result.Outcome,
                exchange.Result.Error?.ToString()
            );
            Assert.IsTrue(exchange.Result.Error == null);
            Assert.IsTrue(latest.Result.Succeeded, latest.Result.Error?.ToString());
            CollectionAssert.AreEqual(new byte[] { 3, 4 }, Bytes(latest.Result.Value, First));
            CollectionAssert.AreEqual(new byte[] { 5, 6 }, Bytes(latest.Result.Value, Second));

            Assert.IsTrue(version.Result.Succeeded, version.Result.Error?.ToString());
            Task<(DurableFileSetOutcome Outcome, Exception Error)> stale =
                version.Result.Value.CompareExchangeAsync(_directory, Replacement());
            Assert.IsTrue(stale.Wait(WorkerTimeout));
            Assert.AreEqual(DurableFileSetOutcome.Conflict, stale.Result.Outcome);
            Assert.IsTrue(stale.Result.Error == null);
        }

        [Test]
        public void OverlappingExchangesKeepTheirOwnBytesAndLengths()
        {
            _ = Read();
            string[] names = { First, Second };
            string[] directories = { _directory, Path.Combine(_root, "others") };
            Directory.CreateDirectory(directories[1]);
            byte fill = 0;
            /* The first three rounds share one 64 KiB pool bucket with the journal's read buffer. A copy
               returned early or twice is overwritten, and a shorter round leaves old bytes past its end. */
            foreach (int length in new[] { 30000, 20000, 17000, 0, 7 })
            {
                using ManualResetEventSlim release = new();
                List<Dictionary<string, byte[]>> saved = new();
                List<Task<(DurableFileSetOutcome Outcome, Exception Error)>> exchanges = new();
                try
                {
                    foreach (string directory in directories)
                    {
                        Assert.IsTrue(
                            DurableFileSet.TryReadVersion(
                                directory,
                                names,
                                70000,
                                out DurableFileSetVersion version,
                                out Exception error
                            ),
                            error?.ToString()
                        );
                        _ = FileOperationQueue.Enqueue(directory, _ => release.Wait(WorkerTimeout));
                        Dictionary<string, byte[]> replacements = new(StringComparer.Ordinal)
                        {
                            { First, Filled(length, ++fill) },
                            { Second, Filled(length + 3, ++fill) },
                        };
                        saved.Add(replacements);
                        exchanges.Add(version.CompareExchangeAsync(directory, replacements));
                    }
                }
                finally
                {
                    release.Set();
                }

                for (int i = 0; i < directories.Length; ++i)
                {
                    Assert.IsTrue(exchanges[i].Wait(WorkerTimeout));
                    Assert.AreEqual(
                        DurableFileSetOutcome.Committed,
                        exchanges[i].Result.Outcome,
                        exchanges[i].Result.Error?.ToString()
                    );
                    foreach (KeyValuePair<string, byte[]> entry in saved[i])
                    {
                        CollectionAssert.AreEqual(
                            entry.Value,
                            File.ReadAllBytes(Path.Combine(directories[i], entry.Key)),
                            $"{entry.Key} at length {length}"
                        );
                    }
                }
            }

            static byte[] Filled(int length, byte value)
            {
                byte[] bytes = new byte[length];
                Array.Fill(bytes, value);
                return bytes;
            }
        }

        [Test]
        public void CancellationInQueueRejectsBothReadsAndTheUpdate()
        {
            WriteOriginals();
            DurableFileSet snapshot = Read();
            string[] names = { First, Second };
            using CancellationTokenSource cancellation = new();
            using ManualResetEventSlim release = new();
            Task<FileOperationResult<bool>> blocker = FileOperationQueue.Enqueue(_directory, _ =>
                release.Wait(WorkerTimeout)
            );
            Task<FileOperationResult<DurableFileSet>> read;
            Task<FileOperationResult<DurableFileSetVersion>> version;
            Task<(DurableFileSetOutcome Outcome, Exception Error)> exchange;
            try
            {
                read = DurableFileSet.ReadAsync(_directory, names, Limit, cancellation.Token);
                version = DurableFileSet.ReadVersionAsync(
                    _directory,
                    names,
                    Limit,
                    cancellation.Token
                );
                exchange = snapshot.Version.CompareExchangeAsync(
                    _directory,
                    Replacement(),
                    cancellation.Token
                );
                cancellation.Cancel();
            }
            finally
            {
                release.Set();
            }
            Assert.IsTrue(FileOperationQueue.TryWait(_directory, WorkerTimeout));
            Assert.IsTrue(blocker.Result.Value);
            Assert.IsTrue(exchange.Wait(WorkerTimeout));
            Assert.AreEqual(DurableFileSetOutcome.Rejected, exchange.Result.Outcome);
            Assert.IsTrue(exchange.Result.Error is OperationCanceledException);
            Assert.IsTrue(read.Result.Error is OperationCanceledException);
            Assert.IsTrue(version.Result.Error is OperationCanceledException);
            AssertOriginals(Read());
        }

        [Test]
        public void WorkerVersionSupportsMissingFilesAndDetectsDirectoryReplacement()
        {
            _ = Read();
            string path = _directory + Path.DirectorySeparatorChar;
            string[] names = { First, Second };
            Task<FileOperationResult<DurableFileSetVersion>> read = DurableFileSet.ReadVersionAsync(
                path,
                names,
                Limit
            );
            Assert.IsTrue(read.Wait(WorkerTimeout));
            Assert.IsTrue(read.Result.Succeeded, read.Result.Error?.ToString());
            Task<(DurableFileSetOutcome Outcome, Exception Error)> save =
                read.Result.Value.CompareExchangeAsync(path, Replacement());
            Assert.IsTrue(save.Wait(WorkerTimeout));
            Assert.AreEqual(
                DurableFileSetOutcome.Committed,
                save.Result.Outcome,
                save.Result.Error?.ToString()
            );
            CollectionAssert.AreEqual(new byte[] { 3, 4 }, Bytes(Read(), First));

            DurableFileSet snapshot = Read();
            Directory.Move(_directory, Path.Combine(_root, "prior"));
            Directory.CreateDirectory(_directory);
            Task<(DurableFileSetOutcome Outcome, Exception Error)> changed =
                snapshot.CompareExchangeAsync(_directory, Replacement());
            Assert.IsTrue(changed.Wait(WorkerTimeout));
            Assert.AreEqual(DurableFileSetOutcome.Conflict, changed.Result.Outcome);
            Assert.IsTrue(changed.Result.Error == null);
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(_directory));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        public void MissingDirectoryReportsTheSameErrorFromEveryCall(string directory)
        {
            string[] names = { First, Second };
            DurableFileSetVersion current = Read().Version;
            Assert.IsFalse(
                DurableFileSet.TryRead(directory, names, Limit, out _, out Exception expected)
            );
            Assert.AreEqual(nameof(directory), ((ArgumentException)expected).ParamName);

            Exception[] errors =
            {
                DurableFileSet.ReadAsync(directory, names, Limit).Result.Error,
                DurableFileSet.ReadVersionAsync(directory, names, Limit).Result.Error,
                current.CompareExchangeAsync(directory, Replacement()).Result.Error,
            };
            foreach (Exception error in errors)
            {
                Assert.AreEqual(expected.GetType(), error?.GetType());
                Assert.AreEqual(expected.Message, error.Message);
            }
        }

        [Test]
        public void InvalidQueuedInputsFailBeforeAccess()
        {
            string[] names = { First, Second };
            Task<FileOperationResult<DurableFileSet>> negative = DurableFileSet.ReadAsync(
                _directory,
                names,
                -1
            );
            Task<FileOperationResult<DurableFileSetVersion>> duplicate =
                DurableFileSet.ReadVersionAsync(_directory, new[] { First, First }, Limit);
            Assert.IsTrue(negative.IsCompleted && duplicate.IsCompleted);
            Assert.IsTrue(negative.Result.Error is ArgumentOutOfRangeException);
            Assert.IsTrue(duplicate.Result.Error is ArgumentException);
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(_directory));

            WriteOriginals();
            DurableFileSet snapshot = Read();
            Dictionary<string, byte[]> tooLarge = Replacement();
            tooLarge[Second] = new byte[Limit];
            Task<(DurableFileSetOutcome Outcome, Exception Error)> rejected =
                snapshot.CompareExchangeAsync(_directory, tooLarge);
            Assert.IsTrue(rejected.IsCompleted);
            Assert.AreEqual(DurableFileSetOutcome.Rejected, rejected.Result.Outcome);
            Assert.IsTrue(rejected.Result.Error is ArgumentException);
            AssertOriginals(Read());
        }
#endif

        private void WriteOriginals()
        {
            File.WriteAllBytes(Path.Combine(_directory, First), new byte[] { 1, 2 });
            File.WriteAllBytes(Path.Combine(_directory, Second), new byte[] { 7, 8 });
        }

        private DurableFileSet Read(int maximumBytes = Limit, string[] names = null)
        {
            if (
                !NativePlatform.IsOSPlatform(OSPlatform.Windows)
                && !NativePlatform.IsOSPlatform(OSPlatform.Linux)
                && !(
                    NativePlatform.IsOSPlatform(OSPlatform.OSX)
                    && NativePlatform.ProcessArchitecture == Architecture.Arm64
                )
            )
            {
                AssertReadFailure(new[] { First, Second }, Limit);
                Assert.Ignore("The file set journal requires supported desktop storage.");
            }
            bool success = DurableFileSet.TryRead(
                _directory,
                names ?? new[] { First, Second },
                maximumBytes,
                out DurableFileSet snapshot,
                out Exception error
            );
            Assert.IsTrue(success, error?.ToString());
            Assert.IsTrue(snapshot != null);
            Assert.IsTrue(error == null);
            return snapshot;
        }

        private void AssertOriginals(DurableFileSet snapshot)
        {
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, Bytes(snapshot, First));
            CollectionAssert.AreEqual(new byte[] { 7, 8 }, Bytes(snapshot, Second));
        }

        private void AssertConflict(DurableFileSet snapshot)
        {
            Assert.AreEqual(
                DurableFileSetOutcome.Conflict,
                snapshot.CompareExchange(_directory, Replacement(), out Exception error)
            );
            Assert.IsTrue(error == null);
        }

        private void AssertRejected(
            DurableFileSet snapshot,
            IReadOnlyDictionary<string, byte[]> changes
        )
        {
            Assert.AreEqual(
                DurableFileSetOutcome.Rejected,
                snapshot.CompareExchange(_directory, changes, out Exception error)
            );
            Assert.IsTrue(error is ArgumentException);
        }

        private void AssertReadFailure(string[] names, int maximumBytes)
        {
            Assert.IsFalse(
                DurableFileSet.TryRead(
                    _directory,
                    names,
                    maximumBytes,
                    out DurableFileSet snapshot,
                    out Exception error
                )
            );
            Assert.IsTrue(snapshot == null);
            Assert.IsTrue(error != null);
            Assert.IsFalse(
                DurableFileSet.TryReadVersion(
                    _directory,
                    names,
                    maximumBytes,
                    out DurableFileSetVersion version,
                    out Exception versionError
                )
            );
            Assert.IsTrue(version == null);
            Assert.IsTrue(versionError != null);
        }
    }
}
