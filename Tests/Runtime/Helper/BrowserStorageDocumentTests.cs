// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;

    [TestFixture]
    [Category("Fast")]
    public sealed class BrowserStorageDocumentTests
    {
        private const string DocumentKey = "profile";
        private const string IndexKey = "list";
        private const string RecordKey = "b";

        private BrowserStorage _storage;

        private static void Check(
            BrowserStorageDocument document,
            string key,
            string expected,
            bool includePending = false
        )
        {
            Assert.That(
                document.TryGetString(key, out string value, includePending),
                Is.EqualTo(expected != null),
                key
            );
            Assert.That(value, Is.EqualTo(expected), key);
        }

        [SetUp]
        public void SetUp()
        {
            _storage = new BrowserStorage(
                nameof(BrowserStorageDocumentTests) + Guid.NewGuid().ToString("N")
            );
        }

        [TearDown]
        public void TearDown()
        {
            Assert.That(_storage.TryDeleteKey(DocumentKey), Is.True);
        }

        [Test]
        public void CleanCommitAndCancelledEditsLeaveMissingDocumentAbsent()
        {
            BrowserStorageDocument document = Open();
            Assert.That(document.HasPendingChanges, Is.False);
            Assert.That(document.TryCommit(out bool conflict), Is.True);
            Assert.That(conflict, Is.False);
            Assert.That(document.TryDeleteKey(RecordKey), Is.True);
            Assert.That(document.TrySetString(RecordKey, "first"), Is.True);
            Assert.That(document.HasPendingChanges, Is.True);
            Assert.That(document.TryDeleteKey(RecordKey), Is.True);
            Assert.That(document.HasPendingChanges, Is.False);
            Assert.That(document.TryCommit(), Is.True);
            Assert.That(_storage.TryHasKey(DocumentKey, out bool exists), Is.True);
            Assert.That(exists, Is.False);
        }

        [Test]
        public void OnlyCommittedGroupsAreVisibleOnReopen()
        {
            BrowserStorageDocument document = Open();
            Assert.That(document.TrySetString(IndexKey, "a"), Is.True);
            Assert.That(document.TryCommit(), Is.True);
            Assert.That(document.TrySetString(RecordKey, "first"), Is.True);
            Assert.That(document.TrySetString(IndexKey, "a,b"), Is.True);
            Assert.That(document.TrySetString(RecordKey, "latest"), Is.True);
            Assert.That(document.HasPendingChanges, Is.True);
            Check(document, IndexKey, "a");
            Check(document, RecordKey, null);
            Check(document, IndexKey, "a,b", includePending: true);
            Check(document, RecordKey, "latest", includePending: true);
            BrowserStorageDocument prior = Open();
            Check(prior, IndexKey, "a");
            Check(prior, RecordKey, null);

            Assert.That(document.TryCommit(out bool conflict), Is.True);
            Assert.That(conflict, Is.False);
            Assert.That(document.HasPendingChanges, Is.False);
            Check(document, RecordKey, "latest");
            Check(prior, RecordKey, null);
            BrowserStorageDocument fresh = Open();
            Check(fresh, IndexKey, "a,b");
            Check(fresh, RecordKey, "latest");
            Assert.That(_storage.TryHasKey(RecordKey, out bool separate), Is.True);
            Assert.That(separate, Is.False);
        }

        [Test]
        public void DeletionsCanBeRevertedDiscardedOrCommitted()
        {
            BrowserStorageDocument document = Open();
            Assert.That(document.TrySetString(RecordKey, string.Empty), Is.True);
            Assert.That(document.TryCommit(), Is.True);
            Assert.That(document.TryDeleteKey(RecordKey), Is.True);
            Assert.That(document.HasPendingChanges, Is.True);
            Check(document, RecordKey, string.Empty);
            Check(document, RecordKey, null, includePending: true);
            Assert.That(document.TrySetString(RecordKey, string.Empty), Is.True);
            Assert.That(document.HasPendingChanges, Is.False);
            Assert.That(document.TrySetString(IndexKey, "new"), Is.True);
            Assert.That(document.TryDeleteKey(RecordKey), Is.True);
            document.Discard();
            Assert.That(document.HasPendingChanges, Is.False);
            Check(document, RecordKey, string.Empty, includePending: true);
            Check(document, IndexKey, null, includePending: true);

            Assert.That(document.TryDeleteKey(RecordKey), Is.True);
            Assert.That(document.TryCommit(), Is.True);
            Check(Open(), RecordKey, null);
            Assert.That(ReadStored(), Is.EqualTo("[1,{}]"));
        }

        [Test]
        public void KeepsOrdinalKeysExactIncludingSpacesAndEscapedUnicode()
        {
            BrowserStorageDocument document = Open();
            const string unicode = "café 雪 😀\t\"\\\n";
            Assert.That(document.TrySetString("A", "upper"), Is.True);
            Assert.That(document.TrySetString("a", "lower"), Is.True);
            Assert.That(document.TrySetString(" ", unicode), Is.True);
            Assert.That(document.TrySetString(unicode, string.Empty), Is.True);
            Assert.That(document.TryCommit(), Is.True);
            BrowserStorageDocument fresh = Open();
            Check(fresh, "A", "upper");
            Check(fresh, "a", "lower");
            Check(fresh, " ", unicode);
            Check(fresh, unicode, string.Empty);
        }

        [Test]
        public void KeepsQuotedIndexesCompactAndEscapesControlCharacters()
        {
            BrowserStorageDocument document = Open();
            const string index = "[\"a+b\",\"<b>\"]\n";
            Assert.That(document.TrySetString(IndexKey, index), Is.True);
            Assert.That(document.TryCommit(), Is.True);
            Assert.That(
                ReadStored(),
                Is.EqualTo("[1,{\"list\":\"[\\\"a+b\\\",\\\"<b>\\\"]\\n\"}]")
            );
            Check(Open(), IndexKey, index);
        }

        [Test]
        public void RejectsInvalidInputWithoutLosingPriorEdits()
        {
            Assert.That(BrowserStorageDocument.TryOpen(null, DocumentKey, out _), Is.False);
            Assert.That(
                BrowserStorageDocument.TryOpen(new BrowserStorage(" "), DocumentKey, out _),
                Is.False
            );
            BrowserStorageDocument document = Open();
            Assert.That(document.TrySetString(RecordKey, "kept"), Is.True);
            foreach (
                string invalid in new[]
                {
                    null,
                    "bad\0text",
                    ((char)0xD800).ToString(),
                    ((char)0xDC00).ToString(),
                }
            )
            {
                Assert.That(BrowserStorageDocument.TryOpen(_storage, invalid, out _), Is.False);
                Assert.That(document.TryGetString(invalid, out string missing), Is.False);
                Assert.That(missing, Is.Null);
                Assert.That(document.TrySetString(invalid, "bad"), Is.False);
                Assert.That(document.TryDeleteKey(invalid), Is.False);
                Assert.That(document.TrySetString(RecordKey, invalid), Is.False);
            }
            Assert.That(BrowserStorageDocument.TryOpen(_storage, string.Empty, out _), Is.False);
            Assert.That(document.TrySetString(string.Empty, "bad"), Is.False);
            Assert.That(document.TryCommit(), Is.True);
            Check(Open(), RecordKey, "kept");
        }

        [Test]
        public void AWriterThatOpenedAnAbsentKeyCannotReplaceAFreshSave()
        {
            BrowserStorageDocument first = Open();
            BrowserStorageDocument other = Open();
            Assert.That(first.TrySetString(RecordKey, "outside"), Is.True);
            Assert.That(first.TryCommit(), Is.True);
            string original = ReadStored();
            Assert.That(other.TrySetString(RecordKey, "pending"), Is.True);
            Assert.That(other.TryCommit(out bool conflict), Is.False);
            Assert.That(conflict, Is.True);
            Assert.That(other.HasPendingChanges, Is.True);
            Check(other, RecordKey, "pending", includePending: true);
            Check(other, RecordKey, null);
            other.Discard();
            Assert.That(other.TryCommit(), Is.True);
            Assert.That(ReadStored(), Is.EqualTo(original));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("{")]
        [TestCase("[2,{}]")]
        [TestCase("[1,{\"b\":\"newer\"}]")]
        [TestCase(" [1,{\"b\":\"old\"}] ")]
        public void RetryChecksExactOriginalAndKeepsOnlyLatestEdit(string replacement)
        {
            const string original = "[1,{\"b\":\"old\"}]";
            Assert.That(_storage.TrySetString(DocumentKey, original), Is.True);
            BrowserStorageDocument document = Open();
            Assert.That(document.TrySetString(RecordKey, "first"), Is.True);
            Assert.That(
                replacement == null
                    ? _storage.TryDeleteKey(DocumentKey)
                    : _storage.TrySetString(DocumentKey, replacement),
                Is.True
            );
            Assert.That(document.TryCommit(out bool conflict), Is.False);
            Assert.That(conflict, Is.True);
            Assert.That(document.TrySetString(RecordKey, "latest"), Is.True);
            Assert.That(document.TryCommit(), Is.False);
            Assert.That(document.HasPendingChanges, Is.True);
            Check(document, RecordKey, "old");
            Check(document, RecordKey, "latest", includePending: true);
            Assert.That(
                _storage.TryGetString(DocumentKey, out string stillStored),
                Is.EqualTo(replacement != null)
            );
            Assert.That(stillStored, Is.EqualTo(replacement));

            Assert.That(_storage.TrySetString(DocumentKey, original), Is.True);
            Assert.That(document.TryCommit(out conflict), Is.True);
            Assert.That(conflict, Is.False);
            Assert.That(document.HasPendingChanges, Is.False);
            Check(Open(), RecordKey, "latest");
        }

        [TestCase("")]
        [TestCase(" ")]
        [TestCase("null")]
        [TestCase("{}")]
        [TestCase("[1]")]
        [TestCase("[1,{},{}]")]
        [TestCase("[1,{}] []")]
        [TestCase("[1,{}")]
        [TestCase("[2,{}]")]
        [TestCase("[1.5,{}]")]
        [TestCase("[\"1\",{}]")]
        [TestCase("[1,[]]")]
        [TestCase("[1,{\"a\":true}]")]
        [TestCase("[1,{\"a\":null}]")]
        [TestCase("[1,{\"a\":{}}]")]
        [TestCase("[1,{\"a\":\"old\",\"\\u0061\":\"new\"}]")]
        [TestCase("[1,{\"\":\"empty key\"}]")]
        [TestCase("[1,{\"bad\\u0000\":\"x\"}]")]
        [TestCase("[1,{\"a\":\"bad\\u0000\"}]")]
        [TestCase("[1,{\"\\uD800\":\"x\"}]")]
        [TestCase("[1,{\"a\":\"\\uDC00\"}]")]
        public void RefusesInvalidOrUnknownDataWithoutRewritingIt(string source)
        {
            Assert.That(_storage.TrySetString(DocumentKey, source), Is.True);
            Assert.That(
                BrowserStorageDocument.TryOpen(
                    _storage,
                    DocumentKey,
                    out BrowserStorageDocument rejected
                ),
                Is.False
            );
            Assert.That(rejected, Is.Null);
            Assert.That(ReadStored(), Is.EqualTo(source));
        }

        private BrowserStorageDocument Open()
        {
            Assert.That(
                BrowserStorageDocument.TryOpen(
                    _storage,
                    DocumentKey,
                    out BrowserStorageDocument document
                ),
                Is.True
            );
            return document;
        }

        private string ReadStored()
        {
            Assert.That(_storage.TryGetString(DocumentKey, out string stored), Is.True);
            return stored;
        }
    }
}
