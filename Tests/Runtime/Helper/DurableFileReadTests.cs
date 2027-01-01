// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Buffers;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Utils;
    using WallstopStudios.UnityHelpers.Utils;
    using File = System.IO.File;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class DurableFileReadTests
    {
        private static readonly TimeSpan WorkerTimeout = TimeSpan.FromSeconds(20);

        private string _directory;
        private string _path;

        private static Exception AssertReadFailure(string path, ArrayPool<byte> pool)
        {
            Assert.IsFalse(
                DurableFile.TryReadAllBytes(
                    path,
                    pool,
                    out PooledArray<byte> lease,
                    out Exception error
                )
            );
            Assert.IsTrue(error != null);
            Assert.IsTrue(lease.Equals(default(PooledArray<byte>)));
            return error;
        }

        private static void AssertFailedReads(string path, bool missing, bool invalidPath = false)
        {
            Assert.IsFalse(DurableFile.TryReadAllText(path, out string text, out Exception error));
            Assert.IsTrue(text == null);
            AssertReadError(error);

            Assert.IsFalse(DurableFile.TryReadAllText(path, Encoding.Unicode, out text, out error));
            Assert.IsTrue(text == null);
            AssertReadError(error);

            Assert.IsFalse(DurableFile.TryReadAllLines(path, out string[] lines, out error));
            Assert.IsTrue(lines == null);
            AssertReadError(error);

            Assert.IsFalse(DurableFile.TryReadAllBytesOwned(path, out byte[] bytes, out error));
            Assert.IsTrue(bytes == null);
            AssertReadError(error);

            Assert.IsFalse(DurableFile.TryReadAllBytes(path, out _, out error));
            AssertReadError(error);

            void AssertReadError(Exception failure)
            {
                bool expected = invalidPath
                    ? failure is ArgumentException or NotSupportedException
                    : failure is IOException or UnauthorizedAccessException;
                Assert.IsTrue(expected, failure?.GetType().Name);
                Assert.AreEqual(
                    missing,
                    DurableFile.IsMissing(path, failure),
                    failure.GetType().Name
                );
            }
        }

        private static void AssertBlockedReads(string path)
        {
            try
            {
                File.ReadAllText(path);
                Assert.Ignore("The host still permits direct reads of the blocked file.");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            AssertFailedReads(path, missing: false);
        }

        private static void AssertOwnedReads(string path)
        {
            Assert.IsTrue(
                DurableFile.TryReadAllText(path, out string text, out Exception error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            Assert.AreEqual(File.ReadAllText(path), text);

            Assert.IsTrue(
                DurableFile.TryReadAllText(path, Encoding.UTF8, out string encoded, out error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            Assert.AreEqual(text, encoded);

            Assert.IsTrue(
                DurableFile.TryReadAllLines(path, out string[] lines, out error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            CollectionAssert.AreEqual(File.ReadAllLines(path), lines);

            Assert.IsTrue(
                DurableFile.TryReadAllBytesOwned(path, out byte[] bytes, out error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            CollectionAssert.AreEqual(File.ReadAllBytes(path), bytes);
        }

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(
                DurableFileSidecarMoveTests.GetTemporaryRoot(),
                $"durable-read-{Guid.NewGuid():N}"
            );
            Directory.CreateDirectory(_directory);
            _path = Path.Combine(_directory, "save.bin");
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_directory, recursive: true);
        }

        [Test]
        public void WorkerReadsHonorCancellationBeforeValidation()
        {
            CancellationToken cancelled = new(true);
            Task<FileOperationResult<byte[]>> bytes = DurableFile.ReadAllBytesOwnedAsync(
                null,
                cancelled
            );
            Task<FileOperationResult<string>> text = DurableFile.ReadAllTextAsync(null, cancelled);
            Task<FileOperationResult<string[]>> lines = DurableFile.ReadAllLinesAsync(
                null,
                cancelled
            );
            Assert.IsTrue(bytes.IsCompleted && text.IsCompleted && lines.IsCompleted);
            Assert.IsTrue(bytes.Result.Error is OperationCanceledException);
            Assert.IsTrue(text.Result.Error is OperationCanceledException);
            Assert.IsTrue(lines.Result.Error is OperationCanceledException);
            Assert.IsTrue(
                bytes.Result.Value == null
                    && text.Result.Value == null
                    && lines.Result.Value == null
            );
        }

#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
        [Test]
        public void WorkerReadsRefuseUnsupportedBuildsBeforeOpeningFiles()
        {
            Task<FileOperationResult<byte[]>> bytes = DurableFile.ReadAllBytesOwnedAsync(_path);
            Task<FileOperationResult<string>> text = DurableFile.ReadAllTextAsync(_path);
            Task<FileOperationResult<string[]>> lines = DurableFile.ReadAllLinesAsync(_path);
            Assert.IsTrue(bytes.IsCompleted && text.IsCompleted && lines.IsCompleted);
            Assert.IsTrue(bytes.Result.Error is PlatformNotSupportedException);
            Assert.IsTrue(text.Result.Error is PlatformNotSupportedException);
            Assert.IsTrue(lines.Result.Error is PlatformNotSupportedException);
            Assert.IsFalse(File.Exists(_path));
        }
#else
        [TestCase("")]
        [TestCase("first\r\nsecond\nthird")]
        public void WorkerReadsWaitForQueuedWritesAndHonorByteOrderMarks(string original)
        {
            using ManualResetEventSlim release = new();
            Task<FileOperationResult> write = FileOperationQueue.Enqueue(_path, path =>
            {
                if (!release.Wait(WorkerTimeout))
                {
                    throw new TimeoutException();
                }
                File.WriteAllText(path, original, Encoding.Unicode);
            });
            Task<FileOperationResult<byte[]>> bytes;
            Task<FileOperationResult<string>> text;
            Task<FileOperationResult<string[]>> lines;
            try
            {
                bytes = DurableFile.ReadAllBytesOwnedAsync(_path);
                text = DurableFile.ReadAllTextAsync(_path);
                lines = DurableFile.ReadAllLinesAsync(_path);
                Assert.IsFalse(bytes.IsCompleted || text.IsCompleted || lines.IsCompleted);
            }
            finally
            {
                release.Set();
            }
            Assert.IsTrue(FileOperationQueue.TryWait(_path, WorkerTimeout));
            Assert.IsTrue(write.Result.Succeeded, write.Result.Error?.ToString());
            Assert.IsTrue(bytes.Result.Succeeded, bytes.Result.Error?.ToString());
            Assert.IsTrue(text.Result.Succeeded, text.Result.Error?.ToString());
            Assert.IsTrue(lines.Result.Succeeded, lines.Result.Error?.ToString());
            CollectionAssert.AreEqual(File.ReadAllBytes(_path), bytes.Result.Value);
            Assert.AreEqual(original, text.Result.Value);
            CollectionAssert.AreEqual(File.ReadAllLines(_path), lines.Result.Value);
        }

        [Test]
        public void WorkerReadsReportMissingAndInvalidPathsWithoutFaulting()
        {
            Task<FileOperationResult<byte[]>> bytes = DurableFile.ReadAllBytesOwnedAsync(_path);
            Task<FileOperationResult<string>> text = DurableFile.ReadAllTextAsync(_path);
            Task<FileOperationResult<string[]>> lines = DurableFile.ReadAllLinesAsync(_path);
            Assert.IsTrue(FileOperationQueue.TryWait(_path, WorkerTimeout));
            Assert.IsTrue(bytes.Result.Error is FileNotFoundException);
            Assert.IsTrue(text.Result.Error is FileNotFoundException);
            Assert.IsTrue(lines.Result.Error is FileNotFoundException);
            Assert.IsTrue(
                bytes.Result.Value == null
                    && text.Result.Value == null
                    && lines.Result.Value == null
            );
            Task<FileOperationResult<string>> invalid = DurableFile.ReadAllTextAsync(" ");
            Assert.IsTrue(invalid.IsCompleted);
            Assert.IsFalse(DurableFile.TryReadAllText(" ", out _, out Exception expected));
            Assert.IsTrue(invalid.Result.Error is ArgumentException);
            Assert.AreEqual(expected.Message, invalid.Result.Error.Message);
        }

        [Test]
        public void WorkerReadKeepsTheOriginalTrailingSeparator()
        {
            File.WriteAllText(_path, "contents");
            string invalid = _path + Path.DirectorySeparatorChar;
            Task<FileOperationResult<string>> read = DurableFile.ReadAllTextAsync(invalid);
            Assert.IsTrue(read.Wait(WorkerTimeout));
            Assert.IsFalse(read.Result.Succeeded);
            Assert.IsTrue(read.Result.Value == null);
            Assert.IsTrue(read.Result.Error != null);
        }
#endif

        [TestCase("", TestName = "Read.EmptyFile")]
        [TestCase("  ", TestName = "Read.Whitespace")]
        [TestCase("\n", TestName = "Read.EmptyLine")]
        [TestCase("one\ntwo", TestName = "Read.LineFeed")]
        [TestCase("one\r\ntwo\r\n", TestName = "Read.TrailingNewline")]
        [TestCase("one\rtwo\r", TestName = "Read.CarriageReturn")]
        [TestCase("\r\n\n \rthree\n\n", TestName = "Read.MixedEndings")]
        public void OwnedReadsMatchFile(string contents)
        {
            File.WriteAllBytes(_path, Encoding.UTF8.GetBytes(contents));
            AssertOwnedReads(_path);
        }

        [Test]
        public void WideCharactersAndLineBreaksSpanReaderBuffers()
        {
            string contents =
                new string('x', 1023) + "\U0001f310\r\n" + new string('\n', 12_345) + "last";
            File.WriteAllBytes(_path, Encoding.UTF8.GetBytes(contents));
            AssertOwnedReads(_path);
        }

        [Test]
        public void ByteOrderMarksDetermineTextAndLineEncoding()
        {
            const string Contents = "north\n\u03c0\r\nsouth";
            foreach (
                Encoding encoding in new[]
                {
                    Encoding.UTF8,
                    Encoding.Unicode,
                    Encoding.BigEndianUnicode,
                    Encoding.UTF32,
                }
            )
            {
                File.WriteAllText(_path, Contents, encoding);
                AssertOwnedReads(_path);
                Assert.IsTrue(
                    DurableFile.TryReadAllText(
                        _path,
                        Encoding.ASCII,
                        out string text,
                        out Exception error
                    ),
                    error?.ToString()
                );
                Assert.IsTrue(error == null);
                Assert.AreEqual(Contents, text);
            }
        }

        [Test]
        public void ExplicitEncodingReadsUnmarkedBytesAndNullEncodingFails()
        {
            const string Contents = "\u03c0\ntext";
            Encoding encoding = Encoding.BigEndianUnicode;
            File.WriteAllBytes(_path, encoding.GetBytes(Contents));
            Assert.IsFalse(
                DurableFile.TryReadAllText(_path, null, out string text, out Exception error)
            );
            Assert.IsTrue(text == null);
            Assert.IsInstanceOf<ArgumentNullException>(error);
            Assert.IsFalse(DurableFile.IsMissing(_path, error));

            Assert.IsTrue(
                DurableFile.TryReadAllText(_path, encoding, out text, out error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            Assert.AreEqual(Contents, text);
        }

        [Test]
        public void StrictDecoderFailureLeavesNoTextAndAllowsRetry()
        {
            File.WriteAllBytes(_path, new byte[] { 0x61, 0xc3, 0x28, 0x0a, 0x62 });
            UTF8Encoding strict = new(false, true);
            AssertStrictFailure(strict);
            File.WriteAllText(_path, "repaired");
            AssertText(strict, "repaired");
        }

        [Test]
        public void StrictUnicodeRejectsIncompleteFinalCharacters()
        {
            foreach (
                Encoding strict in new Encoding[]
                {
                    new UTF8Encoding(false, true),
                    new UnicodeEncoding(false, false, true),
                    new UnicodeEncoding(true, false, true),
                    new UTF32Encoding(false, false, true),
                    new UTF32Encoding(true, false, true),
                }
            )
            {
                File.WriteAllBytes(_path, Array.Empty<byte>());
                AssertText(strict, string.Empty);
                AssertTruncatedRead(strict, "a\u00e9");
            }
        }

        [Test]
        public void StrictUtf8RejectsIncompleteCharactersAcrossReaderBuffers()
        {
            UTF8Encoding strict = new(false, true);
            AssertTruncatedRead(strict, new string('x', 1023) + "\U0001f310");
        }

        [Test]
        public void StrictTextUsesTheEncodingSelectedByTheReader()
        {
            UTF8Encoding strict = new(false, true);
            File.WriteAllText(_path, "other", Encoding.Unicode);
            AssertText(strict, "other");

            File.WriteAllBytes(_path, new byte[] { 0xef, 0xbb, 0xbf, 0x61, 0xc3 });
            AssertText(strict, File.ReadAllText(_path, strict));
            AssertStrictFailure(new UTF8Encoding(true, true));
        }

        [Test]
        public void StrictDecodingIgnoresInvalidBytesBeyondTheSnapshot()
        {
            const string Contents = "valid\u00e9";
            UTF8Encoding strict = new(false, true);
            File.WriteAllBytes(_path, strict.GetBytes(Contents));
            BorrowedBufferTrackingPool<byte> pool = new(0xff);
            using PooledArray<byte> bytes = Read(pool);
            Assert.AreEqual(0xff, bytes.array[bytes.length]);
            Assert.Throws<DecoderFallbackException>(() => strict.GetCharCount(bytes.array));
            string text = DurableFile.DecodeSnapshot(bytes, strict, static reader =>
                reader.ReadToEnd()
            );
            Assert.AreEqual(Contents, text);
        }

        [Test]
        public void StrictCustomEncodingUsesOnlyItsStreamingDecoder()
        {
            StreamingEncoding strict = new();
            File.WriteAllText(_path, "custom");
            AssertText(strict, "custom");
        }

        [Test]
        public void OwnedBytesRemainIndependentOfOtherReadsAndWrites()
        {
            byte[] contents = { 1, 2, 3 };
            File.WriteAllBytes(_path, contents);
            Assert.IsTrue(
                DurableFile.TryReadAllBytesOwned(_path, out byte[] first, out Exception error),
                error?.ToString()
            );
            Assert.AreEqual(contents.Length, first.Length);
            first[0] = 99;
            Assert.IsTrue(
                DurableFile.TryReadAllBytesOwned(_path, out byte[] second, out error),
                error?.ToString()
            );
            Assert.AreNotSame(first, second);
            CollectionAssert.AreEqual(contents, second);
            Assert.IsTrue(DurableFile.TryWriteAllBytes(_path, first, out error), error?.ToString());
            AssertOwnedReads(_path);
            CollectionAssert.AreEqual(contents, second);
        }

        [Test]
        public void MissingFilesParentsAndDirectoriesAreMissingForAllReads()
        {
            string child = Path.Combine(_directory, "absent", "child");
            AssertFailedReads(_path, missing: true);
            AssertFailedReads(child, missing: true);
            AssertFailedReads(_directory, missing: true);
            Assert.IsFalse(File.Exists(_path));
            Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(child)));
            Assert.IsEmpty(Directory.GetFileSystemEntries(_directory));

            File.WriteAllText(_path, "now present");
            AssertOwnedReads(_path);
        }

        [Test]
        public void InvalidPathsAreFailuresWithoutMissingClassification()
        {
            foreach (string path in new[] { null, string.Empty, " \t", "invalid\0path" })
            {
                AssertFailedReads(path, missing: false, invalidPath: true);
            }
        }

        [Test]
        public void MissingClassificationUsesTheErrorAndAnExistingDirectory()
        {
            Assert.IsFalse(DurableFile.IsMissing(_path, new IOException()));
            Assert.IsFalse(DurableFile.IsMissing(_path, new UnauthorizedAccessException()));
            Assert.IsFalse(DurableFile.IsMissing(null, null));
            Assert.IsTrue(DurableFile.IsMissing(_directory, new UnauthorizedAccessException()));
            Assert.IsTrue(DurableFile.IsMissing(_directory, new IOException()));

            File.WriteAllText(_path, "now present");
            Assert.IsTrue(DurableFile.IsMissing(_path, new FileNotFoundException()));
            Assert.IsTrue(DurableFile.IsMissing(_path, new DirectoryNotFoundException()));
            Assert.IsFalse(DurableFile.IsMissing(_path, null));
            Assert.IsFalse(DurableFile.IsMissing(_path, new UnauthorizedAccessException()));
        }

        [Test]
        public void ExclusiveHandleBlocksReadsWithoutReportingMissingAndAllowsRetry()
        {
            File.WriteAllText(_path, "locked");
            using (
                FileStream exclusive = File.Open(
                    _path,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.None
                )
            )
            {
                AssertBlockedReads(_path);
            }
            AssertOwnedReads(_path);
        }

        [TestCase(12_288)]
        [TestCase(532_480)]
        [TestCase(1_048_576)]
        [TestCase(1_048_577)]
        [TestCase(2_510_848)]
        public void BoundedPoolReusesReturnedBufferForTheExactWrittenRange(int length)
        {
            const int Offset = 57;
            byte[] source = new byte[length + Offset + 1];
            for (int index = 0; index < source.Length; ++index)
            {
                source[index] = (byte)(index % 251);
            }
            Assert.IsTrue(
                DurableFile.TryWriteAllBytes(_path, source, Offset, length, out Exception error),
                error?.ToString()
            );
            ArrayPool<byte> pool = ArrayPool<byte>.Create(4 * 1024 * 1024, 1);
            byte[] first = null;
            for (int attempt = 0; attempt < 7; ++attempt)
            {
                PooledArray<byte> lease = Read(pool);
                using (lease)
                {
                    Assert.AreEqual(length, lease.length);
                    ReadOnlySpan<byte> data = lease.array.AsSpan(0, lease.length);
                    Assert.IsTrue(data.SequenceEqual(source.AsSpan(Offset, length)));
                    first ??= lease.array;
                    Assert.AreSame(first, lease.array);
                }
            }
        }

        [Test]
        public void SimultaneousLeasesReturnOnceEachToTheirOwner()
        {
            File.WriteAllBytes(_path, new byte[] { 1, 2, 3 });
            BorrowedBufferTrackingPool<byte> pool = new(99);
            PooledArray<byte> first = Read(pool);
            using (first)
            {
                Assert.IsTrue(
                    DurableFile.TryWriteAllBytes(_path, new byte[] { 4 }, out Exception error),
                    error?.ToString()
                );
                PooledArray<byte> second = Read(pool);
                using (second)
                {
                    Assert.AreEqual(2, pool.ActiveCount);
                    Assert.AreNotSame(first.array, second.array);
                    Assert.AreEqual(3, first.length);
                    Assert.AreEqual(1, first.array[0]);
                    Assert.AreEqual(1, second.length);
                    Assert.AreEqual(4, second.array[0]);
                    Assert.AreEqual(99, second.array[second.length]);
                }
                second.Dispose();
                Assert.AreEqual(1, pool.ReturnCount);
                Assert.AreEqual(1, pool.ActiveCount);
            }
            Assert.AreEqual(2, pool.ReturnCount);
            Assert.AreEqual(0, pool.ActiveCount);
            Assert.AreSame(first.array, pool.LastReturned);
        }

        [Test]
        public void EmptyFileNeedsNoRental()
        {
            File.WriteAllBytes(_path, Array.Empty<byte>());
            BorrowedBufferTrackingPool<byte> pool = new(0);
            PooledArray<byte> lease = Read(pool);
            using (lease)
            {
                Assert.AreEqual(0, lease.length);
                Assert.IsEmpty(lease.array);
            }
            Assert.AreEqual(0, pool.RentCount);
            Assert.AreEqual(0, pool.ReturnCount);
        }

        [Test]
        public void InvalidSourcesFailBeforeRenting()
        {
            BorrowedBufferTrackingPool<byte> pool = new(0);
            foreach (string path in new[] { null, " ", "invalid\0path", _directory, _path })
            {
                AssertReadFailure(path, pool);
            }
            Assert.AreEqual(0, pool.RentCount);
            Assert.AreEqual(0, pool.ReturnCount);
        }

        [Test]
        public void MissingOrFailingPoolLeavesNoLease()
        {
            File.WriteAllBytes(_path, new byte[] { 1 });
            Exception missing = AssertReadFailure(_path, null);
            Assert.IsInstanceOf<ArgumentNullException>(missing);

            BorrowedBufferTrackingPool<byte> pool = new(0)
            {
                RentFailure = new OperationCanceledException(),
            };
            Exception error = AssertReadFailure(_path, pool);
            Assert.AreSame(pool.RentFailure, error);
            Assert.AreEqual(0, pool.ReturnCount);
        }

        [Test]
        public void FilesLargerThanTheLargestBucketRemainReadableWithoutRetention()
        {
            File.WriteAllBytes(_path, new byte[17]);
            ArrayPool<byte> pool = ArrayPool<byte>.Create(16, 1);
            PooledArray<byte> first = Read(pool);
            byte[] identity = first.array;
            first.Dispose();

            using PooledArray<byte> second = Read(pool);
            Assert.AreEqual(17, second.length);
            Assert.AreNotSame(identity, second.array);
        }

#if NET9_0_OR_GREATER
        [Test]
        [Platform(Exclude = "Win")]
        public void DeniedReadPermissionIsNotMissingAndAllowsRetry()
        {
            File.WriteAllText(_path, "private");
            UnixFileMode permissions = File.GetUnixFileMode(_path);
            try
            {
                File.SetUnixFileMode(_path, UnixFileMode.UserWrite);
                AssertBlockedReads(_path);
            }
            finally
            {
                File.SetUnixFileMode(_path, permissions);
            }
            AssertOwnedReads(_path);
        }

        [TestCase(1, false)]
        [TestCase(5, false)]
        [TestCase(5, true)]
        [Platform(Exclude = "Win")]
        public void LengthChangeAfterRentReturnsBufferOnce(int newLength, bool failReturn)
        {
            File.WriteAllBytes(_path, new byte[4]);
            BorrowedBufferTrackingPool<byte> pool = new(0)
            {
                InitializeRental = _ =>
                {
                    using FileStream writer = new(
                        _path,
                        FileMode.Open,
                        FileAccess.Write,
                        FileShare.ReadWrite
                    );
                    writer.SetLength(newLength);
                },
                ReturnFailure = failReturn ? new InvalidOperationException() : null,
            };
            Exception error = AssertReadFailure(_path, pool);
            Assert.AreEqual(1, pool.ReturnCount);
            Assert.AreSame(pool.LastRented, pool.LastReturned);
            Assert.AreEqual(0, pool.ActiveCount);
            if (failReturn)
            {
                Assert.IsInstanceOf<AggregateException>(error);
                AggregateException aggregate = (AggregateException)error;
                Assert.AreSame(pool.ReturnFailure, aggregate.InnerExceptions[1]);
                error = aggregate.InnerExceptions[0];
            }
            Assert.That(
                error,
                Is.TypeOf(newLength < 4 ? typeof(EndOfStreamException) : typeof(IOException))
            );
        }

        [Test]
        public void SamePathWriterWaitsForReadButNotLeaseDisposal()
        {
            File.WriteAllBytes(_path, new byte[] { 1 });
            string blocked = _path + DurableFile.TemporarySuffix + DurableFile.OwnershipSuffix;
            Directory.CreateDirectory(blocked);
            Task<Exception> write = null;
            bool waited = false;
            BorrowedBufferTrackingPool<byte> pool = new(0)
            {
                InitializeRental = _ =>
                {
                    write = DurableFile.WriteAllBytesAsync(_path, Array.Empty<byte>()).AsTask();
                    waited = !write.IsCompleted;
                },
            };
            PooledArray<byte> lease = Read(pool);
            using (lease)
            {
                Assert.IsTrue(waited);
                Assert.IsTrue(write.Wait(TimeSpan.FromSeconds(10)));
                Assert.IsTrue(write.Result != null);
                Assert.IsTrue(
                    DurableFile.WriteAllBytesAsync(_path, Array.Empty<byte>()).IsCompleted
                );
            }
        }

        [Test]
        public void ReplacementDuringRentKeepsReadingTheOpenFile()
        {
            File.WriteAllBytes(_path, new byte[] { 1 });
            BorrowedBufferTrackingPool<byte> pool = new(0)
            {
                InitializeRental = _ =>
                {
                    File.Move(_path, _path + ".old");
                    File.WriteAllBytes(_path, new byte[] { 2 });
                },
            };
            using PooledArray<byte> lease = Read(pool);
            Assert.AreEqual(1, lease.array[0]);
            Assert.AreEqual(2, File.ReadAllBytes(_path)[0]);
        }
#endif

        private void AssertTruncatedRead(Encoding strict, string contents)
        {
            byte[] truncated = strict.GetBytes(contents);
            Array.Resize(ref truncated, truncated.Length - 1);
            File.WriteAllBytes(_path, truncated);
            AssertStrictFailure(strict);

            File.WriteAllBytes(_path, strict.GetBytes(contents));
            AssertText(strict, contents);
        }

        private void AssertStrictFailure(Encoding strict)
        {
            Assert.IsFalse(
                DurableFile.TryReadAllText(_path, strict, out string text, out Exception error),
                strict.WebName
            );
            Assert.IsTrue(text == null);
            Assert.IsInstanceOf<DecoderFallbackException>(error);
            Assert.IsFalse(DurableFile.IsMissing(_path, error));
            AssertOwnedReads(_path);
        }

        private void AssertText(Encoding encoding, string expected)
        {
            Assert.IsTrue(
                DurableFile.TryReadAllText(_path, encoding, out string text, out Exception error),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            Assert.AreEqual(expected, text);
        }

        private PooledArray<byte> Read(ArrayPool<byte> pool)
        {
            Assert.IsTrue(
                DurableFile.TryReadAllBytes(
                    _path,
                    pool,
                    out PooledArray<byte> lease,
                    out Exception error
                ),
                error?.ToString()
            );
            Assert.IsTrue(error == null);
            return lease;
        }

        private sealed class StreamingEncoding : UTF8Encoding
        {
            internal StreamingEncoding()
                : base(false, true) { }

            public override int GetCharCount(byte[] bytes, int index, int count)
            {
                throw new NotSupportedException();
            }
        }
    }
}
