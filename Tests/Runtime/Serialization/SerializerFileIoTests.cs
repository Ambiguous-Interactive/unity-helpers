// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Runtime.Serialization;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;
    using ThreadAllocationCounter = WallstopStudios.UnityHelpers.Tests.Core.ThreadAllocationCounter;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class SerializerFileIoTests : CommonTestBase
    {
        private string _dir;

        private static string CreateWorkDirectory(string root, Guid id)
        {
            string directory = Path.Combine(root, $"json-{id:N}");
            if (Directory.Exists(directory))
            {
                throw new IOException("The test directory is already in use.");
            }
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static void DeleteWorkDirectory(ref string directory)
        {
            string owned = directory;
            directory = null;
            if (owned != null)
            {
                Directory.Delete(owned, recursive: true);
            }
        }

        private static void AssertNoSnapshot(string path, Exception cause)
        {
            Assert.IsFalse(
                Serializer.TryReadFromJsonFile(
                    path,
                    out int value,
                    out byte[] snapshot,
                    out Exception error
                )
            );
            Assert.AreEqual(0, value);
            Assert.IsTrue(snapshot == null);
            Assert.AreEqual(cause.GetType(), error?.GetType());
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            _dir = CreateWorkDirectory(Path.GetTempPath(), Guid.NewGuid());
        }

        [TearDown]
        public override void TearDown()
        {
            try
            {
                DeleteWorkDirectory(ref _dir);
            }
            finally
            {
                base.TearDown();
            }
        }

        [Test]
        public void WorkDirectoriesPreserveExistingFilesAndOtherFixtures()
        {
            string previous = Path.Combine(_dir, nameof(SerializerFileIoTests), "nested");
            Directory.CreateDirectory(previous);
            string backup = Path.Combine(previous, "save.json");
            File.WriteAllText(backup, "original");

            Guid firstId = Guid.NewGuid();
            string first = CreateWorkDirectory(_dir, firstId);
            string second = CreateWorkDirectory(_dir, Guid.NewGuid());
            string sibling = Path.Combine(second, "save.json");
            File.WriteAllText(sibling, "sibling");
            string file = Path.Combine(first, "save.json");
            File.WriteAllText(file, "first");
            Assert.AreEqual("original", File.ReadAllText(backup));

            string failed = null;
            Assert.Throws<IOException>(() => failed = CreateWorkDirectory(_dir, firstId));
            DeleteWorkDirectory(ref failed);
            Assert.AreEqual("first", File.ReadAllText(file));

            string released = first;
            DeleteWorkDirectory(ref first);
            Assert.IsFalse(Directory.Exists(released));
            Directory.CreateDirectory(released);
            File.WriteAllText(file, "replacement");
            DeleteWorkDirectory(ref first);
            Assert.AreEqual("replacement", File.ReadAllText(file));
            Assert.AreEqual("sibling", File.ReadAllText(sibling));

            DeleteWorkDirectory(ref second);
            Assert.IsFalse(File.Exists(sibling));
            Assert.AreEqual("original", File.ReadAllText(backup));
        }

        [Test]
        public void TryWriteAndTryReadRoundTrip()
        {
            string path = Path.Combine(_dir, "sample.json");
            Sample s = new() { a = 7, b = "test" };

            bool wrote = Serializer.TryWriteToJsonFile(s, path, pretty: true);
            Assert.IsTrue(wrote, "Expected TryWriteToJsonFile to succeed.");
            Assert.IsTrue(File.Exists(path), "Expected file to be created.");

            bool read = Serializer.TryReadFromJsonFile(path, out Sample loaded);
            Assert.IsTrue(read, "Expected TryReadFromJsonFile to succeed.");
            Assert.NotNull(loaded);
            Assert.AreEqual(7, loaded.a);
            Assert.AreEqual("test", loaded.b);

            Assert.IsTrue(Serializer.TryReadFromJsonFile(path, out loaded, out Exception error));
            Assert.IsTrue(error == null);
            Assert.AreEqual(7, loaded.a);
            Assert.AreEqual("test", loaded.b);
        }

        [Test]
        public void TryReadReturnsFalseWhenMissing()
        {
            string path = Path.Combine(_dir, "does_not_exist.json");
            bool read = Serializer.TryReadFromJsonFile(path, out Sample loaded);
            Assert.IsFalse(read);
            Assert.IsTrue(loaded == null, "Loaded object should be null when file is missing");
        }

        [TestCase(null, TestName = "JsonFile.NullPath")]
        [TestCase("", TestName = "JsonFile.EmptyPath")]
        [TestCase("  ", TestName = "JsonFile.BlankPath")]
        public void TryReadReportsInvalidPath(string path)
        {
            Assert.IsFalse(
                Serializer.TryReadFromJsonFile(path, out int value, out Exception error)
            );
            Assert.AreEqual(0, value);
            Assert.IsInstanceOf<ArgumentException>(error);
            Assert.AreEqual(nameof(path), ((ArgumentException)error).ParamName);
            AssertNoSnapshot(path, error);
        }

        [TestCase(false, TestName = "JsonFile.MissingFile")]
        [TestCase(true, TestName = "JsonFile.MissingParent")]
        public void TryReadReportsMissingSaveWithoutCreatingIt(bool missingParent)
        {
            string parent = missingParent ? Path.Combine(_dir, "missing") : _dir;
            string path = Path.Combine(parent, "save.json");
            Assert.IsFalse(
                Serializer.TryReadFromJsonFile(path, out Sample value, out Exception error)
            );
            Assert.IsTrue(value == null);
            Assert.IsTrue(
                error is FileNotFoundException or DirectoryNotFoundException,
                error?.ToString()
            );
            AssertNoSnapshot(path, error);
            Assert.IsFalse(File.Exists(path));
            Assert.AreEqual(!missingParent, Directory.Exists(parent));
        }

        [Test]
        public void TryReadReportsADirectoryWithoutChangingItsContents()
        {
            string file = Path.Combine(_dir, "save.json");
            File.WriteAllText(file, "123");
            Assert.IsFalse(
                Serializer.TryReadFromJsonFile(_dir, out int value, out Exception error)
            );
            Assert.AreEqual(0, value);
            Assert.IsTrue(error is IOException or UnauthorizedAccessException, error?.ToString());
            AssertNoSnapshot(_dir, error);
            Assert.AreEqual("123", File.ReadAllText(file));
        }

        [Test]
        public void TryReadReportsExclusiveAccessAndClearsTheErrorOnRetry()
        {
            string path = Path.Combine(_dir, "busy.json");
            File.WriteAllText(path, "42");
            int value;
            Exception error;
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try
                {
                    File.ReadAllText(path);
                    Assert.Ignore("The host allows reads while another handle owns the file.");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }

                Assert.IsFalse(Serializer.TryReadFromJsonFile(path, out value));
                Assert.AreEqual(0, value);
                Assert.IsFalse(Serializer.TryReadFromJsonFile(path, out value, out error));
                Assert.AreEqual(0, value);
                Assert.IsTrue(
                    error is IOException or UnauthorizedAccessException,
                    error?.ToString()
                );
                Assert.IsFalse(error is FileNotFoundException or DirectoryNotFoundException);
                AssertNoSnapshot(path, error);
            }

            Assert.IsTrue(Serializer.TryReadFromJsonFile(path, out value, out error));
            Assert.AreEqual(42, value);
            Assert.IsTrue(error == null);
            Assert.AreEqual("42", File.ReadAllText(path));
        }

        [TestCase(false, TestName = "JsonFile.Snapshot.SetterReplacesSave")]
        [TestCase(true, TestName = "JsonFile.Snapshot.SetterReplacesSaveAndThrows")]
        public void TryReadKeepsTheBytesDecodedBeforeAReplacement(bool reject)
        {
            string path = Path.Combine(_dir, "save.json");
            byte[] original = Encoding.UTF8.GetBytes("{\"Value\":\"first\"}");
            File.WriteAllBytes(path, original);
            byte[] snapshot;
            Exception error;
            int calls = 0;
            string received = null;
            Action<string> previous = WJsonContractProbe.Setter;
            try
            {
                WJsonContractProbe.Setter = text =>
                {
                    ++calls;
                    received = text;
                    snapshot = Array.Empty<byte>();
                    error = new InvalidOperationException();
                    File.WriteAllText(path, "17");
                    if (reject)
                    {
                        throw error;
                    }
                };
                bool read = Serializer.TryReadFromJsonFile(
                    path,
                    out WJsonContractProbe item,
                    out snapshot,
                    out error
                );
                Assert.AreEqual(!reject, read, error?.ToString());
                Assert.AreEqual(reject, item == null);
                Assert.AreEqual(1, calls);
                Assert.AreEqual("first", received);
                if (reject)
                {
                    Assert.IsInstanceOf<SerializationCorruptDataException>(error);
                }
                else
                {
                    Assert.IsTrue(error == null);
                }
            }
            finally
            {
                WJsonContractProbe.Setter = previous;
            }

            CollectionAssert.AreEqual(original, snapshot);
            byte[] replacement = Encoding.UTF8.GetBytes("11");
            Assert.IsTrue(
                DurableFile.TryCompareExchangeBytes(
                    path,
                    snapshot,
                    replacement,
                    out bool exchanged,
                    out error
                ),
                error?.ToString()
            );
            Assert.IsFalse(exchanged);
            Assert.AreEqual("17", File.ReadAllText(path));
        }

        [Test]
        public void TryReadReturnsOwnedBytesForAnUnchangedSave()
        {
            string path = Path.Combine(_dir, "save.json");
            byte[] original = { 0xEF, 0xBB, 0xBF, (byte)'7', (byte)'\n' };
            File.WriteAllBytes(path, original);
            Assert.IsTrue(
                Serializer.TryReadFromJsonFile(
                    path,
                    out int value,
                    out byte[] snapshot,
                    out Exception error
                ),
                error?.ToString()
            );
            Assert.AreEqual(7, value);
            Assert.IsTrue(error == null);
            Assert.IsTrue(
                Serializer.TryReadFromJsonFile(path, out value, out byte[] copy, out error)
            );
            copy[0] = 0;
            CollectionAssert.AreEqual(original, snapshot);
            byte[] replacement = Encoding.UTF8.GetBytes("8");
            Assert.IsTrue(
                DurableFile.TryCompareExchangeBytes(
                    path,
                    snapshot,
                    replacement,
                    out bool exchanged,
                    out error
                ),
                error?.ToString()
            );
            Assert.IsTrue(exchanged);
            CollectionAssert.AreEqual(replacement, File.ReadAllBytes(path));
        }

        [Test]
        public void ReadAsyncHonorsCancellation()
        {
            string path = Path.Combine(_dir, "big.json");

            File.WriteAllText(path, new string('x', 200_000));

            using CancellationTokenSource cts = new();
            cts.Cancel();
            Assert.Throws<TaskCanceledException>(() =>
                Serializer
                    .ReadFromJsonFileAsync<Sample>(path, cts.Token)
                    .ConfigureAwait(false)
                    .GetAwaiter()
                    .GetResult()
            );
        }

        [UnityTest]
        public IEnumerator CancellationAwareReadHandlesPayloadLargerThanScratchBuffer()
        {
            string path = Path.Combine(_dir, "large-sample.json");
            string expected = new('x', 20_000);
            Serializer.WriteToJsonFile(new Sample { a = 17, b = expected }, path, pretty: false);

            Task<Sample> readerTask = Serializer.ReadFromJsonFileAsync<Sample>(
                path,
                CancellationToken.None
            );
            while (!readerTask.IsCompleted)
            {
                yield return null;
            }

            Sample loaded = readerTask.Result;

            Assert.NotNull(loaded);
            Assert.AreEqual(17, loaded.a);
            Assert.AreEqual(expected, loaded.b);
        }

        [Test]
        public void CancellationAwareReadDoesNotAllocatePayloadSizedCopy()
        {
            const int whitespaceBytes = 256 * 1024;
            const int measuredIterations = 3;
            byte[] compactJson = Encoding.UTF8.GetBytes("{\"a\":17}");
            byte[] paddedJson = new byte[whitespaceBytes + compactJson.Length];
            for (int index = 0; index < whitespaceBytes; ++index)
            {
                paddedJson[index] = (byte)' ';
            }
            Buffer.BlockCopy(compactJson, 0, paddedJson, whitespaceBytes, compactJson.Length);
            using InlineReadStream compactStream = new(compactJson);
            using InlineReadStream paddedStream = new(paddedJson);
            Sample result = null;

            GCAssert.IgnoreIfAllocationMeasurementUnavailable();
            long calibrationBefore = ThreadAllocationCounter.Read();
            byte[] forcedPayloadSizedAllocation = new byte[whitespaceBytes];
            long calibrationBytes = ThreadAllocationCounter.Read() - calibrationBefore;
            GC.KeepAlive(forcedPayloadSizedAllocation);
            if (calibrationBytes < whitespaceBytes)
            {
                Assert.Inconclusive(
                    $"The runtime reported only {calibrationBytes} bytes for a known "
                        + $"{whitespaceBytes}-byte allocation, so its per-thread allocation "
                        + "counter cannot prove that the JSON read avoided a payload-sized copy."
                );
            }

            long compactAllocation = GCAssert.MeasureAllocatedBytes(
                () =>
                {
                    compactStream.Position = 0;
                    result = Serializer
                        .ReadJsonStreamAsync<Sample>(compactStream, CancellationToken.None)
                        .ConfigureAwait(false)
                        .GetAwaiter()
                        .GetResult();
                },
                measuredIterations: measuredIterations
            );
            long paddedAllocation = GCAssert.MeasureAllocatedBytes(
                () =>
                {
                    paddedStream.Position = 0;
                    result = Serializer
                        .ReadJsonStreamAsync<Sample>(paddedStream, CancellationToken.None)
                        .ConfigureAwait(false)
                        .GetAwaiter()
                        .GetResult();
                },
                measuredIterations: measuredIterations
            );

            Assert.NotNull(result);
            Assert.AreEqual(17, result.a);
            Assert.LessOrEqual(
                paddedAllocation,
                compactAllocation + 64 * 1024,
                $"A {paddedJson.Length}-byte JSON document allocated {paddedAllocation} bytes "
                    + $"versus {compactAllocation} for the same compact value. The file-read path "
                    + "must not materialize an exact payload-sized copy before decoding."
            );
        }

        [Test]
        public void CancellationAfterPartialReadBeforeDecodeIsObserved()
        {
            byte[] compactJson = Encoding.UTF8.GetBytes("{\"a\":17}");
            byte[] paddedJson = new byte[20_000 + compactJson.Length];
            for (int index = 0; index < 20_000; ++index)
            {
                paddedJson[index] = (byte)' ';
            }
            Buffer.BlockCopy(compactJson, 0, paddedJson, 20_000, compactJson.Length);
            using CancellationTokenSource cts = new();
            using InlineReadStream stream = new(paddedJson, cts);

            Assert.Throws<OperationCanceledException>(() =>
                Serializer
                    .ReadJsonStreamAsync<Sample>(stream, cts.Token)
                    .ConfigureAwait(false)
                    .GetAwaiter()
                    .GetResult()
            );
        }

        [UnityTest]
        public IEnumerator MalformedLargeReadWrapsFailureAndAllowsSubsequentRead()
        {
            string path = Path.Combine(_dir, "malformed-large.json");
            File.WriteAllText(path, new string(' ', 20_000) + "{\"a\":");

            Task<Sample> malformedTask = Serializer.ReadFromJsonFileAsync<Sample>(
                path,
                CancellationToken.None
            );
            while (!malformedTask.IsCompleted)
            {
                yield return null;
            }

            Assert.IsTrue(malformedTask.IsFaulted);
            Assert.IsInstanceOf<SerializationCorruptDataException>(
                malformedTask.Exception?.GetBaseException()
            );

            Serializer.WriteToJsonFile(new Sample { a = 23, b = "after-failure" }, path);
            Task<Sample> validTask = Serializer.ReadFromJsonFileAsync<Sample>(
                path,
                CancellationToken.None
            );
            while (!validTask.IsCompleted)
            {
                yield return null;
            }

            Sample loaded = validTask.Result;

            Assert.NotNull(loaded);
            Assert.AreEqual(23, loaded.a);
            Assert.AreEqual("after-failure", loaded.b);
        }

        [Test]
        public void WriteAsyncHonorsCancellation()
        {
            string path = Path.Combine(_dir, "out.json");
            using CancellationTokenSource cts = new();
            cts.Cancel();
            Assert.Throws<TaskCanceledException>(() =>
                Serializer
                    .WriteToJsonFileAsync(new Sample { a = 1, b = "x" }, path, true, cts.Token)
                    .ConfigureAwait(false)
                    .GetAwaiter()
                    .GetResult()
            );
        }

        private sealed class Sample
        {
            public int a;
            public string b;
        }

        /// <summary>
        /// Makes the allocation test's same-thread completion contract explicit and can cancel
        /// precisely after EOF, after at least one chunk has already been consumed.
        /// </summary>
        private sealed class InlineReadStream : MemoryStream
        {
            private readonly CancellationTokenSource _cancelWhenExhausted;

            public InlineReadStream(
                byte[] buffer,
                CancellationTokenSource cancelWhenExhausted = null
            )
                : base(buffer, writable: false)
            {
                _cancelWhenExhausted = cancelWhenExhausted;
            }

            public override Task<int> ReadAsync(
                byte[] buffer,
                int offset,
                int count,
                CancellationToken cancellationToken
            )
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = Read(buffer, offset, count);
                if (read == 0)
                {
                    _cancelWhenExhausted?.Cancel();
                }
                return Task.FromResult(read);
            }
        }
    }
}
