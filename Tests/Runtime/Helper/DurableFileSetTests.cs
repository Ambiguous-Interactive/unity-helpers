// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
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
