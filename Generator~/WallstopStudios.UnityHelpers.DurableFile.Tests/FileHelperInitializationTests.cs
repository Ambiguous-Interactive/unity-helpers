// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.DurableFile.Tests
{
    using System;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using RealFile = System.IO.File;
    using SimulatedFile = WallstopStudios.UnityHelpers.Core.Helper.File;

    /// <summary>Checks initialization against real operating system write and flush failures.</summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class FileHelperInitializationTests
    {
        private string _directory;
        private string _destination;

        [SetUp]
        public void SetUp()
        {
            SimulatedFile.Reset();
            _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _destination = Path.Combine(_directory, "player.save");
        }

        [TearDown]
        public void TearDown()
        {
            SimulatedFile.Reset();
            Directory.Delete(_directory, recursive: true);
        }

        [TestCase(128, 0)]
        [TestCase(128, 1)]
        [TestCase(128, 63)]
        [TestCase(65536, 0)]
        [TestCase(65536, 1)]
        [TestCase(65536, 63)]
        public void KernelFileSizeFailureLeavesDestinationAbsentAndRetryable(
            int contentsLength,
            int maximumBytes
        )
        {
            if (
                !System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                || !Environment.Is64BitProcess
            )
            {
                Assert.Ignore("Requires the Linux 64-bit RLIMIT_FSIZE ABI.");
            }
            ProcessStartInfo start = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
            start.ArgumentList.Add("--initialize-limit");
            start.ArgumentList.Add(_destination);
            start.ArgumentList.Add(contentsLength.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(maximumBytes.ToString(CultureInfo.InvariantCulture));
            using Process child = Process.Start(start);
            Assert.IsNotNull(child);
            bool exited = child.WaitForExit(20000);
            if (!exited)
            {
                child.Kill(entireProcessTree: true);
                Assert.IsTrue(
                    child.WaitForExit(5000),
                    "The isolated initializer could not be stopped."
                );
            }
            Assert.IsTrue(exited, "The isolated file-size-limited initializer did not exit.");
            string errors = child.StandardError.ReadToEnd();
            Assert.AreEqual(0, child.ExitCode, errors);
            Assert.IsFalse(RealFile.Exists(_destination));
            Assert.IsEmpty(Directory.GetFileSystemEntries(_directory));

            byte[] contents = Program.CreateContents(contentsLength);
            Assert.IsTrue(FileHelper.InitializePath(_destination, contents));
            CollectionAssert.AreEqual(contents, RealFile.ReadAllBytes(_destination));
            CollectionAssert.AreEqual(
                new[] { _destination },
                Directory.GetFileSystemEntries(_directory)
            );
        }

        [Test]
        public void NullContentsPublishAnEmptyFileAndExistingContentsRemainUntouched()
        {
            Assert.IsTrue(FileHelper.InitializePath(_destination));
            Assert.AreEqual(0, new FileInfo(_destination).Length);
            byte[] existing = Program.CreateContents(12);
            RealFile.WriteAllBytes(_destination, existing);
            Assert.IsFalse(FileHelper.InitializePath(_destination, Program.CreateContents(128)));
            CollectionAssert.AreEqual(existing, RealFile.ReadAllBytes(_destination));
            CollectionAssert.AreEqual(
                new[] { _destination },
                Directory.GetFileSystemEntries(_directory)
            );
        }

        [Test]
        public void RefusesInitializationWhileAnActiveWriterOwnsThePath()
        {
            Assert.IsTrue(
                DurableFile.TryOpenStagingOwnership(
                    _destination + DurableFile.TemporarySuffix,
                    out FileStream owner,
                    out Exception error
                ),
                error?.ToString()
            );
            using (owner)
            {
                Assert.IsFalse(FileHelper.InitializePath(_destination, new byte[] { 1 }));
                Assert.IsFalse(RealFile.Exists(_destination));
            }

            Assert.IsTrue(FileHelper.InitializePath(_destination, new byte[] { 2 }));
            CollectionAssert.AreEqual(new byte[] { 2 }, RealFile.ReadAllBytes(_destination));
        }

        [Test]
        [Platform("Linux")]
        public void InitializesMaximumLengthBasenameWithoutExtendingItsName()
        {
            _destination = Path.Combine(_directory, new string('s', 255));
            Assert.IsTrue(FileHelper.InitializePath(_destination, new byte[] { 1 }));
            CollectionAssert.AreEqual(new byte[] { 1 }, RealFile.ReadAllBytes(_destination));
            CollectionAssert.AreEqual(new[] { _destination }, Directory.GetFiles(_directory));
        }

        [TestCase("!", 0, true, true)]
        [TestCase("!", 0, false, true)]
        [TestCase("!", 63, true, true)]
        [TestCase("!", 64, true, true)]
        [TestCase("!", 65, true, true)]
        [TestCase("!", 66, true, false)]
        [TestCase("A", 62, true, true)]
        [TestCase("A", 63, true, true)]
        [TestCase("A", 64, true, false)]
        [TestCase("-", 64, true, true)]
        [Platform("Linux")]
        public void InitializeAtPathLimitPreservesOccupiedStagingNames(
            string filename,
            int occupiedCount,
            bool readable,
            bool expected
        )
        {
            const int linuxPathLimit = 4096;
            // Leave room for just a separator, a one-byte filename and the terminator.
            const int parentLength = linuxPathLimit - 3;
            string parent = _directory;
            int remaining = parentLength - Encoding.UTF8.GetByteCount(parent);
            while (0 < remaining)
            {
                int length = 255 < remaining ? 200 : remaining - 1;
                parent = Path.Combine(parent, new string('d', length));
                remaining -= length + 1;
            }
            Directory.CreateDirectory(parent);
            string destination = Path.Combine(parent, filename);
            const string alphabet =
                "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_+~";
            string occupied = alphabet
                .Replace(filename, string.Empty, StringComparison.OrdinalIgnoreCase)
                .Substring(0, occupiedCount);
            foreach (char name in occupied)
            {
                string sibling = Path.Combine(parent, name.ToString());
                if (name == '0')
                {
                    Directory.CreateDirectory(sibling);
                }
                else
                {
                    RealFile.WriteAllText(sibling, name.ToString());
                }
            }

            int stageProbes = 0;
            SimulatedFile.BeforeExists = path =>
            {
                string name = Path.GetFileName(path);
                if (name.Length == 1 && name[0] != filename[0])
                {
                    ++stageProbes;
                }
            };

            UnixFileMode permissions = RealFile.GetUnixFileMode(parent);
            bool created;
            try
            {
                if (!readable)
                {
                    RealFile.SetUnixFileMode(
                        parent,
                        UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    );
                }
                created = FileHelper.InitializePath(destination, new byte[] { 7 });
            }
            finally
            {
                RealFile.SetUnixFileMode(parent, permissions);
            }
            Assert.AreEqual(expected, created);
            Assert.AreEqual(
                0,
                stageProbes,
                "A rejected exclusive open must not probe another stage."
            );
            if (created)
            {
                CollectionAssert.AreEqual(new byte[] { 7 }, RealFile.ReadAllBytes(destination));
            }
            else
            {
                Assert.IsFalse(RealFile.Exists(destination));
            }

            Assert.AreEqual(
                occupiedCount + (created ? 1 : 0),
                Directory.GetFileSystemEntries(parent).Length
            );
            foreach (char name in occupied)
            {
                string sibling = Path.Combine(parent, name.ToString());
                if (name == '0')
                {
                    Assert.IsTrue(Directory.Exists(sibling));
                }
                else
                {
                    Assert.AreEqual(name.ToString(), RealFile.ReadAllText(sibling));
                }
            }
        }

        [Test]
        public void DirectoryCollisionPreservesDirectoryAndAllowsRetryAfterItIsRemoved()
        {
            Directory.CreateDirectory(_destination);
            string foreign = Path.Combine(_destination, "foreign.save");
            byte[] contents = Program.CreateContents(16);
            RealFile.WriteAllBytes(foreign, contents);
            Assert.IsFalse(FileHelper.InitializePath(_destination, Program.CreateContents(128)));
            CollectionAssert.AreEqual(contents, RealFile.ReadAllBytes(foreign));
            CollectionAssert.AreEqual(
                new[] { _destination },
                Directory.GetFileSystemEntries(_directory)
            );
            Directory.Delete(_destination, recursive: true);
            Assert.IsTrue(FileHelper.InitializePath(_destination, contents));
            CollectionAssert.AreEqual(contents, RealFile.ReadAllBytes(_destination));
        }
    }
}
