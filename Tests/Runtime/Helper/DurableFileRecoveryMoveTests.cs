// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using File = System.IO.File;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class DurableFileRecoveryMoveTests
    {
        private const int EveryMember = 0b1111;
        private const string Foreign = "written by someone else";

        private static readonly string[] Suffixes = { "-journal", "-wal", "-shm" };
        private static readonly string[] Members = { string.Empty, "-journal", "-wal", "-shm" };

        private readonly List<(string Source, string Destination)> _attempts = new();

        private string _directory;
        private string _source;
        private string _destination;

        private static IEnumerable<TestCaseData> PresentMemberCases()
        {
            for (int present = 1; present <= EveryMember; ++present)
            {
                for (int member = 0; member < Members.Length; ++member)
                {
                    if (Has(present, member))
                    {
                        yield return new TestCaseData(present, member);
                    }
                }
            }
        }

        private static IEnumerable<TestCaseData> OccupiedOriginalCases()
        {
            for (int present = 1; present <= EveryMember; ++present)
            {
                for (int failing = 1; failing < Members.Length; ++failing)
                {
                    int moved = Before(present, failing);
                    if (moved == 0 || !Has(present, failing))
                    {
                        continue;
                    }
                    for (int occupied = 0; occupied < Members.Length; ++occupied)
                    {
                        if (!Has(present, occupied) || Has(moved, occupied))
                        {
                            yield return new TestCaseData(present, failing, occupied);
                        }
                    }
                }
            }
        }

        private static IEnumerable<TestCaseData> FailedRestoreCases()
        {
            for (int present = 1; present <= EveryMember; ++present)
            {
                for (int failing = 1; failing < Members.Length; ++failing)
                {
                    if (!Has(present, failing))
                    {
                        continue;
                    }
                    for (int blocked = 0; blocked < failing; ++blocked)
                    {
                        if (Has(present, blocked))
                        {
                            yield return new TestCaseData(present, failing, blocked, true);
                            yield return new TestCaseData(present, failing, blocked, false);
                        }
                    }
                }
            }
        }

        private static bool Has(int members, int member)
        {
            return (members & (1 << member)) != 0;
        }

        private static int Before(int present, int member)
        {
            return present & ((1 << member) - 1);
        }

        private static int CountMembers(int members)
        {
            int count = 0;
            for (int member = 0; member < Members.Length; ++member)
            {
                if (Has(members, member))
                {
                    ++count;
                }
            }
            return count;
        }

        private static string ContentsOf(int member)
        {
            return $"original member {member}";
        }

        private static void ThrowFor(string path, string expected, Exception failure)
        {
            if (string.Equals(path, expected, StringComparison.Ordinal))
            {
                throw failure;
            }
        }

        private static AggregateException AssertAggregate(
            Exception error,
            Exception original,
            string path
        )
        {
            Assert.IsInstanceOf<AggregateException>(error);
            AggregateException aggregate = (AggregateException)error;
            Assert.AreSame(original, aggregate.InnerExceptions[0]);
            StringAssert.Contains($"'{path}'", aggregate.InnerExceptions[1].Message);
            return aggregate;
        }

        private static void AssertResult(
            DurableFileRecoveryMove result,
            int movedCount,
            bool groupWasEmpty,
            params string[] displaced
        )
        {
            Assert.AreEqual(movedCount, result.MovedCount);
            Assert.AreEqual(groupWasEmpty, result.GroupWasEmpty);
            CollectionAssert.AreEqual(displaced, result.DisplacedPaths);
        }

        [SetUp]
        public void SetUp()
        {
            _attempts.Clear();
            // The move reports normalized paths, and Unity's temporary path uses forward slashes on Windows.
            _directory = Path.GetFullPath(
                Path.Combine(
                    DurableFileSidecarMoveTests.GetTemporaryRoot(),
                    $"durable-recovery-{Guid.NewGuid():N}"
                )
            );
            Directory.CreateDirectory(_directory);
            _source = Path.Combine(_directory, "LocalSave_0");
            _destination = _source + ".damaged";
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_directory, recursive: true);
        }

        [Test]
        public void MovesAJournalWhoseSaveIsMissing()
        {
            File.WriteAllText(_source + "-journal", "journal");
            Assert.IsFalse(
                DurableFile.TryMoveWithSidecars(
                    _source,
                    _destination,
                    Suffixes,
                    out Exception groupedError
                )
            );
            Assert.IsInstanceOf<FileNotFoundException>(groupedError);
            AssertDirectory((_source + "-journal", "journal"));

            Assert.IsTrue(
                DurableFile.TryMoveGroupForRecovery(
                    _source,
                    _destination,
                    Suffixes,
                    out DurableFileRecoveryMove result,
                    out Exception error
                ),
                error?.ToString()
            );

            Assert.IsTrue(error == null, error?.ToString());
            AssertResult(result, movedCount: 1, groupWasEmpty: false);
            AssertDirectory((_destination + "-journal", "journal"));
        }

        [Test]
        public void MovesExactlyTheFilesPresent([Range(0, EveryMember)] int present)
        {
            CreateMembers(present);

            Assert.IsTrue(
                DurableFile.TryMoveGroupForRecovery(
                    _source,
                    _destination,
                    Suffixes,
                    out DurableFileRecoveryMove result,
                    out Exception error
                ),
                error?.ToString()
            );

            Assert.IsTrue(error == null, error?.ToString());
            AssertResult(result, CountMembers(present), groupWasEmpty: present == 0);
            AssertDirectory(Expect(present, recovered: present));
        }

        [Test]
        public void GroupedMoveStillRequiresTheSave([Range(0, EveryMember)] int present)
        {
            CreateMembers(present);
            bool hasSave = Has(present, 0);

            Assert.AreEqual(
                hasSave,
                DurableFile.TryMoveWithSidecars(
                    _source,
                    _destination,
                    Suffixes,
                    out Exception error
                )
            );

            if (hasSave)
            {
                Assert.IsTrue(error == null, error?.ToString());
            }
            else
            {
                Assert.IsInstanceOf<FileNotFoundException>(error);
            }
            AssertDirectory(Expect(present, recovered: hasSave ? present : 0));
        }

        [Test]
        public void MissingSaveDirectoryIsAnEmptyGroup()
        {
            string missing = Path.Combine(_directory, "missing");

            Assert.IsTrue(
                DurableFile.TryMoveGroupForRecovery(
                    Path.Combine(missing, "save.db"),
                    Path.Combine(missing, "save.damaged"),
                    Suffixes,
                    out DurableFileRecoveryMove result,
                    out Exception error
                ),
                error?.ToString()
            );

            Assert.IsTrue(error == null, error?.ToString());
            AssertResult(result, movedCount: 0, groupWasEmpty: true);
            AssertDirectory();
            Assert.IsFalse(
                DurableFile.TryMoveGroupForRecovery(
                    Path.Combine(missing, "save.db"),
                    Path.Combine(missing, "save.damaged"),
                    new[] { "/escape" },
                    out result,
                    out error
                )
            );
            Assert.IsInstanceOf<ArgumentException>(error);
            AssertResult(result, movedCount: 0, groupWasEmpty: false);
            AssertDirectory();
        }

        [Test]
        public void MissingDestinationDirectoryFailsOnlyWhenAFileIsPresent(
            [Range(0, EveryMember)] int present
        )
        {
            CreateMembers(present);
            bool isEmpty = present == 0;

            Assert.AreEqual(
                isEmpty,
                DurableFile.TryMoveGroupForRecovery(
                    _source,
                    Path.Combine(_directory, "missing", "save.damaged"),
                    Suffixes,
                    out DurableFileRecoveryMove result,
                    out Exception error
                ),
                error?.ToString()
            );

            if (isEmpty)
            {
                Assert.IsTrue(error == null, error?.ToString());
            }
            else
            {
                Assert.IsInstanceOf<IOException>(error);
            }
            AssertResult(result, movedCount: 0, isEmpty);
            AssertDirectory(Expect(present, recovered: 0));
        }

        [Test]
        public void EmptyGroupSucceedsWhenRecoveryNamesAreTaken(
            [Range(1, EveryMember)] int occupied
        )
        {
            foreach (string path in Destinations(occupied))
            {
                File.WriteAllText(path, Foreign);
            }

            Assert.IsTrue(
                Recover(
                    (source, destination) => { },
                    out DurableFileRecoveryMove result,
                    out Exception error
                ),
                error?.ToString()
            );

            Assert.IsTrue(error == null, error?.ToString());
            AssertResult(result, movedCount: 0, groupWasEmpty: true);
            CollectionAssert.IsEmpty(_attempts);
            List<(string, string)> expected = new();
            foreach (string path in Destinations(occupied))
            {
                expected.Add((path, Foreign));
            }
            AssertDirectory(expected.ToArray());
        }

        [Test]
        public void SecondCallAfterASuccessIsAnEmptyGroup([Range(1, EveryMember)] int present)
        {
            CreateMembers(present);
            Assert.IsTrue(
                DurableFile.TryMoveGroupForRecovery(
                    _source,
                    _destination,
                    Suffixes,
                    out DurableFileRecoveryMove first,
                    out Exception error
                ),
                error?.ToString()
            );
            AssertResult(first, CountMembers(present), groupWasEmpty: false);

            Assert.IsTrue(
                DurableFile.TryMoveGroupForRecovery(
                    _source,
                    _destination,
                    Suffixes,
                    out DurableFileRecoveryMove second,
                    out error
                ),
                error?.ToString()
            );

            Assert.IsTrue(error == null, error?.ToString());
            AssertResult(second, movedCount: 0, groupWasEmpty: true);
            AssertDirectory(Expect(present, recovered: present));
        }

        [Test]
        public void EmptyGroupIsRefusedOnlyByWritersOfItsOriginalNames(
            [Range(0, 3)] int member,
            [Values(false, true)] bool lockSource
        )
        {
            string lockedPath = (lockSource ? _source : _destination) + Members[member];
            Assert.IsTrue(
                DurableFile.TryOpenStagingOwnership(
                    lockedPath + DurableFile.TemporarySuffix,
                    out FileStream writer,
                    out Exception lockError
                ),
                lockError?.ToString()
            );
            using (writer)
            {
                Assert.AreEqual(
                    !lockSource,
                    DurableFile.TryMoveGroupForRecovery(
                        _source,
                        _destination,
                        Suffixes,
                        out DurableFileRecoveryMove result,
                        out Exception error
                    ),
                    error?.ToString()
                );
                AssertResult(result, movedCount: 0, groupWasEmpty: !lockSource);
            }

            AssertDirectory();
        }

        [Test]
        public void LeavesFilesAloneWhenARecoveryNameIsTaken(
            [Range(1, EveryMember)] int present,
            [Range(0, 3)] int occupied
        )
        {
            CreateMembers(present);
            string occupiedPath = _destination + Members[occupied];
            File.WriteAllText(occupiedPath, Foreign);

            Assert.IsFalse(
                DurableFile.TryMoveGroupForRecovery(
                    _source,
                    _destination,
                    Suffixes,
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            Assert.IsInstanceOf<IOException>(error);
            AssertResult(result, movedCount: 0, groupWasEmpty: false);
            AssertDirectory(Expect(present, recovered: 0, (occupiedPath, Foreign)));
        }

        [TestCaseSource(nameof(PresentMemberCases))]
        public void KeepsAFileThatAppearsAtARecoveryNameAfterTheCheck(int present, int late)
        {
            CreateMembers(present);
            string latePath = _destination + Members[late];

            Assert.IsFalse(
                Recover(
                    (source, destination) =>
                    {
                        if (string.Equals(destination, latePath, StringComparison.Ordinal))
                        {
                            File.WriteAllText(latePath, Foreign);
                        }
                    },
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            Assert.IsInstanceOf<IOException>(error);
            AssertResult(result, movedCount: 0, groupWasEmpty: false);
            AssertDirectory(Expect(present, recovered: 0, (latePath, Foreign)));
        }

        [TestCaseSource(nameof(PresentMemberCases))]
        public void RestoresEveryFileWhenAMoveFails(int present, int failing)
        {
            CreateMembers(present);
            IOException failure = new("The move was denied.");

            Assert.IsFalse(
                Recover(
                    (source, destination) => ThrowFor(source, _source + Members[failing], failure),
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            Assert.AreSame(failure, error);
            AssertResult(result, movedCount: 0, groupWasEmpty: false);
            AssertDirectory(Expect(present, recovered: 0));
            int moved = Before(present, failing);
            List<(string, string)> expected = Forward(moved | (1 << failing));
            expected.AddRange(Restored(moved, lowest: 0));
            CollectionAssert.AreEqual(expected, _attempts);
        }

        [TestCaseSource(nameof(OccupiedOriginalCases))]
        public void KeepsTheGroupTogetherWhenAnOriginalNameIsTaken(
            int present,
            int failing,
            int occupied
        )
        {
            CreateMembers(present);
            IOException failure = new("The move was denied.");
            string occupiedPath = _source + Members[occupied];

            Assert.IsFalse(
                Recover(
                    (source, destination) =>
                    {
                        if (IsMember(source, failing))
                        {
                            File.WriteAllText(occupiedPath, Foreign);
                            throw failure;
                        }
                    },
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            int moved = Before(present, failing);
            AssertAggregate(error, failure, occupiedPath);
            AssertDirectory(Expect(present, moved, (occupiedPath, Foreign)));
            AssertResult(result, CountMembers(moved), groupWasEmpty: false, Destinations(moved));
            CollectionAssert.AreEqual(Forward(moved | (1 << failing)), _attempts);
        }

        [Test]
        public void GroupedMoveStillRestoresTheSaveBesideAnotherJournal()
        {
            const int Present = 0b0111;
            CreateMembers(Present);
            IOException failure = new("The move was denied.");
            string journal = _source + "-journal";
            void Move(string source, string destination)
            {
                if (string.Equals(source, _source + "-wal", StringComparison.Ordinal))
                {
                    File.WriteAllText(journal, Foreign);
                    throw failure;
                }
                DurableFile.MoveExclusively(source, destination, directory: false);
            }

            Assert.IsFalse(
                DurableFile.TryMoveWithSidecars(
                    _source,
                    _destination,
                    Suffixes,
                    Move,
                    out Exception error
                )
            );

            AssertAggregate(error, failure, journal);
            AssertDirectory(Expect(Present, recovered: 0b0010, (journal, Foreign)));
        }

        [TestCaseSource(nameof(FailedRestoreCases))]
        public void MovesRestoredFilesForwardWhenARestoreFails(
            int present,
            int failing,
            int blocked,
            bool nameTaken
        )
        {
            CreateMembers(present);
            IOException failure = new("The move was denied.");
            IOException restoreFailure = new("The restore was denied.");
            string blockedSource = _source + Members[blocked];
            string blockedDestination = _destination + Members[blocked];

            Assert.IsFalse(
                Recover(
                    (source, destination) =>
                    {
                        ThrowFor(source, _source + Members[failing], failure);
                        if (!string.Equals(source, blockedDestination, StringComparison.Ordinal))
                        {
                            return;
                        }
                        if (!nameTaken)
                        {
                            throw restoreFailure;
                        }
                        File.WriteAllText(blockedSource, Foreign);
                    },
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            int moved = Before(present, failing);
            AssertAggregate(error, failure, blockedSource);
            AssertDirectory(
                nameTaken
                    ? Expect(present, moved, (blockedSource, Foreign))
                    : Expect(present, moved)
            );
            AssertResult(result, CountMembers(moved), groupWasEmpty: false, Destinations(moved));
            List<(string, string)> expected = Forward(moved | (1 << failing));
            expected.AddRange(Restored(moved, blocked));
            expected.AddRange(Forward(moved & ~((1 << (blocked + 1)) - 1)));
            CollectionAssert.AreEqual(expected, _attempts);
        }

        [TestCase(0b0111, 2, 1, 3, TestName = "Save.SharedMemoryAppears.StaysTogether")]
        [TestCase(0b1011, 3, 1, 2, TestName = "Save.LogAppears.StaysTogether")]
        [TestCase(0b1110, 3, 1, 0, TestName = "Journals.SaveAppears.StaysTogether")]
        [TestCase(0b1100, 3, 2, 0, TestName = "Journal.SaveAppears.StaysTogether")]
        public void KeepsTheGroupTogetherWhenANewFileAppearsDuringRestoration(
            int present,
            int failing,
            int restoring,
            int late
        )
        {
            CreateMembers(present);
            IOException failure = new("The move was denied.");
            string latePath = _source + Members[late];

            Assert.IsFalse(
                Recover(
                    (source, destination) =>
                    {
                        ThrowFor(source, _source + Members[failing], failure);
                        if (IsMember(destination, restoring))
                        {
                            File.WriteAllText(latePath, Foreign);
                        }
                    },
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            int moved = Before(present, failing);
            AssertAggregate(error, failure, latePath);
            AssertDirectory(Expect(present, moved, (latePath, Foreign)));
            AssertResult(result, CountMembers(moved), groupWasEmpty: false, Destinations(moved));
            CollectionAssert.DoesNotContain(_attempts, (_destination, _source));
        }

        [Test]
        public void ReportsOnlyTheFilesAtRecoveryNamesWhenTheGroupStaysSplit()
        {
            CreateMembers(EveryMember);
            IOException failure = new("The move was denied.");
            string log = _source + "-wal";
            bool restoring = false;

            Assert.IsFalse(
                Recover(
                    (source, destination) =>
                    {
                        ThrowFor(source, _source + "-shm", failure);
                        restoring = restoring || IsMember(destination, 2);
                        if (IsMember(destination, 0) || (restoring && IsMember(source, 2)))
                        {
                            throw new IOException("The rollback was denied.");
                        }
                    },
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            AggregateException aggregate = AssertAggregate(error, failure, _source);
            Assert.AreEqual(3, aggregate.InnerExceptions.Count);
            StringAssert.Contains(log, aggregate.InnerExceptions[2].Message);
            AssertDirectory(Expect(EveryMember, recovered: 0b0011));
            AssertResult(result, movedCount: 2, groupWasEmpty: false, Destinations(0b0011));
        }

        [Test]
        public void RefusesGroupWhileAnyNameHasAnActiveWriter(
            [Range(0, 3)] int member,
            [Values(false, true)] bool lockSource
        )
        {
            const int Present = 0b0010;
            CreateMembers(Present);
            string lockedPath = (lockSource ? _source : _destination) + Members[member];
            Assert.IsTrue(
                DurableFile.TryOpenStagingOwnership(
                    lockedPath + DurableFile.TemporarySuffix,
                    out FileStream writer,
                    out Exception lockError
                ),
                lockError?.ToString()
            );
            using (writer)
            {
                Assert.IsFalse(
                    DurableFile.TryMoveGroupForRecovery(
                        _source,
                        _destination,
                        Suffixes,
                        out DurableFileRecoveryMove refused,
                        out Exception error
                    )
                );
                Assert.IsInstanceOf<IOException>(error);
                AssertResult(refused, movedCount: 0, groupWasEmpty: false);
            }

            AssertDirectory(Expect(Present, recovered: 0));
        }

        [Test]
        public void RefusesADirectoryInPlaceOfAnyMember([Range(0, 3)] int member)
        {
            int present = EveryMember & ~(1 << member);
            CreateMembers(present);
            string directory = _source + Members[member];
            Directory.CreateDirectory(directory);

            Assert.IsFalse(
                DurableFile.TryMoveGroupForRecovery(
                    _source,
                    _destination,
                    Suffixes,
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            Assert.IsInstanceOf<IOException>(error);
            AssertResult(result, movedCount: 0, groupWasEmpty: false);
            Assert.IsTrue(Directory.Exists(directory));
            Directory.Delete(directory);
            AssertDirectory(Expect(present, recovered: 0));
        }

        [TestCase(null, ".damaged", "-journal", TestName = "Source.Null.IsRefused")]
        [TestCase(" ", ".damaged", "-journal", TestName = "Source.Blank.IsRefused")]
        [TestCase("save", null, "-journal", TestName = "Destination.Null.IsRefused")]
        [TestCase("save", "save", "-journal", TestName = "Destination.Same.IsRefused")]
        [TestCase("save", "save-wal", "-wal", TestName = "Destination.Sidecar.IsRefused")]
        [TestCase("save", "save.tmp.lock", "-wal", TestName = "Destination.Lock.IsRefused")]
        [TestCase("save", "other", null, TestName = "Suffix.Null.IsRefused")]
        [TestCase("save", "other", " ", TestName = "Suffix.Blank.IsRefused")]
        [TestCase("save", "other", "/escape", TestName = "Suffix.Separator.IsRefused")]
        [TestCase("save", "other", "-JOURNAL", TestName = "Suffix.Duplicate.IsRefused")]
        public void InvalidInputMovesNothing(string source, string destination, string suffix)
        {
            CreateMembers(EveryMember);
            string saved = Path.Combine(_directory, "save");
            File.WriteAllText(saved + "-journal", "journal");

            Assert.IsFalse(
                DurableFile.TryMoveGroupForRecovery(
                    ResolveInput(source),
                    ResolveInput(destination),
                    new[] { "-journal", suffix },
                    out DurableFileRecoveryMove result,
                    out Exception error
                )
            );

            Assert.IsInstanceOf<ArgumentException>(error);
            AssertResult(result, movedCount: 0, groupWasEmpty: false);
            AssertDirectory(Expect(EveryMember, recovered: 0, (saved + "-journal", "journal")));
        }

        [Test]
        public void ResultsCompareByValue()
        {
            DurableFileRecoveryMove split = new(2, false, new[] { "save", "save-wal" });
            DurableFileRecoveryMove same = new(2, false, new[] { "save", "save-wal" });
            Assert.IsTrue(split.Equals(same));
            Assert.IsTrue(split.Equals((object)same));
            Assert.IsTrue(split == same);
            Assert.IsFalse(split != same);
            Assert.AreEqual(split.GetHashCode(), same.GetHashCode());

            DurableFileRecoveryMove[] different =
            {
                default,
                new(1, false, new[] { "save", "save-wal" }),
                new(2, true, new[] { "save", "save-wal" }),
                new(2, false, new[] { "save", "SAVE-WAL" }),
                new(2, false, new[] { "save" }),
                new(2, false, Array.Empty<string>()),
            };
            foreach (DurableFileRecoveryMove other in different)
            {
                Assert.IsFalse(split.Equals(other));
                Assert.IsFalse(split.Equals((object)other));
                Assert.IsFalse(split == other);
                Assert.IsTrue(split != other);
            }
            Assert.IsFalse(split.Equals(null));
            DurableFileRecoveryMove clean = new(0, false, Array.Empty<string>());
            Assert.IsTrue(clean == default);
            Assert.AreEqual(clean.GetHashCode(), default(DurableFileRecoveryMove).GetHashCode());
            Assert.AreEqual(0, default(DurableFileRecoveryMove).DisplacedPaths.Count);
        }

        private bool Recover(
            Action<string, string> beforeMove,
            out DurableFileRecoveryMove result,
            out Exception error
        )
        {
            return DurableFile.TryMoveGroupForRecovery(
                _source,
                _destination,
                Suffixes,
                (source, destination) =>
                {
                    _attempts.Add((source, destination));
                    beforeMove(source, destination);
                    DurableFile.MoveExclusively(source, destination, directory: false);
                },
                out result,
                out error
            );
        }

        private string ResolveInput(string name)
        {
            return string.IsNullOrWhiteSpace(name) ? name : Path.Combine(_directory, name);
        }

        private bool IsMember(string path, int member)
        {
            return string.Equals(path, _source + Members[member], StringComparison.Ordinal);
        }

        private void CreateMembers(int present)
        {
            for (int member = 0; member < Members.Length; ++member)
            {
                if (Has(present, member))
                {
                    File.WriteAllText(_source + Members[member], ContentsOf(member));
                }
            }
        }

        private string[] Destinations(int members)
        {
            List<string> paths = new();
            for (int member = 0; member < Members.Length; ++member)
            {
                if (Has(members, member))
                {
                    paths.Add(_destination + Members[member]);
                }
            }
            return paths.ToArray();
        }

        private List<(string, string)> Forward(int members)
        {
            List<(string, string)> moves = new();
            for (int member = 0; member < Members.Length; ++member)
            {
                if (Has(members, member))
                {
                    moves.Add((_source + Members[member], _destination + Members[member]));
                }
            }
            return moves;
        }

        private List<(string, string)> Restored(int members, int lowest)
        {
            List<(string, string)> moves = new();
            for (int member = Members.Length - 1; lowest <= member; --member)
            {
                if (Has(members, member))
                {
                    moves.Add((_destination + Members[member], _source + Members[member]));
                }
            }
            return moves;
        }

        private (string Path, string Contents)[] Expect(
            int present,
            int recovered,
            params (string Path, string Contents)[] foreign
        )
        {
            List<(string, string)> files = new(foreign);
            for (int member = 0; member < Members.Length; ++member)
            {
                if (Has(present, member))
                {
                    string root = Has(recovered, member) ? _destination : _source;
                    files.Add((root + Members[member], ContentsOf(member)));
                }
            }
            return files.ToArray();
        }

        private void AssertDirectory(params (string Path, string Contents)[] expected)
        {
            List<(string, string)> actual = new();
            foreach (string path in Directory.GetFiles(_directory))
            {
                actual.Add((path, File.ReadAllText(path)));
            }
            CollectionAssert.AreEquivalent(expected, actual);
            CollectionAssert.IsEmpty(Directory.GetDirectories(_directory));
        }
    }
}
