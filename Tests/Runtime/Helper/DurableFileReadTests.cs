// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Buffers;
    using System.IO;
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
    }
}
