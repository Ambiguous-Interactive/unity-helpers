// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Validation
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Validation;

    [TestFixture]
    public sealed class AuthoredAssetYamlEnumerationTests
    {
        private string _root;

        private static bool CanList(string directory)
        {
            try
            {
                _ = Directory.GetFileSystemEntries(directory);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void DenyListing(string directory)
        {
            if (Path.DirectorySeparatorChar == '\\')
            {
                RunTool("icacls", $"\"{directory}\" /deny *S-1-1-0:(RD)");
                return;
            }
            RunTool("chmod", $"000 \"{directory}\"");
        }

        private static void RestoreListing(string directory)
        {
            if (Path.DirectorySeparatorChar == '\\')
            {
                RunTool("icacls", $"\"{directory}\" /remove:d *S-1-1-0");
                return;
            }
            RunTool("chmod", $"755 \"{directory}\"");
        }

        private static void RunTool(string fileName, string arguments)
        {
            using Process process = Process.Start(
                new ProcessStartInfo(fileName, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
            );
            process.WaitForExit();
            Assert.That(process.ExitCode, Is.Zero, $"{fileName} {arguments}");
        }

        [SetUp]
        public void CreateRoot()
        {
            _root = Path.GetFullPath(
                Path.Combine(Path.GetTempPath(), $"authored-asset-scan-{Guid.NewGuid():N}")
            );
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void DeleteRoot()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void ACompleteScanMatchesTheBestEffortScan()
        {
            Write("first.asset");
            Write("Level.unity");
            Write("Level.unityproj");
            Write("UPPER.ASSET");
            Write("later/last.prefab");
            Write("later/deeper/Notes.txt");
            Write("later/deeper/near.asset");
            Write("a-sibling/early.asset");
            IReadOnlyList<string>[] selections =
            {
                null,
                Array.Empty<string>(),
                AuthoredAssetYaml.AllExtensions,
                AuthoredAssetYaml.SceneExtensions,
                AuthoredAssetYaml.AssetExtensions,
                new[] { null, " ", ".txt" },
                new[] { ".absent" },
            };
            int[] expectedCounts = { 6, 6, 6, 2, 4, 1, 0 };

            foreach (string root in new[] { _root, _root + Path.DirectorySeparatorChar })
            {
                for (int index = 0; index < selections.Length; ++index)
                {
                    Assert.That(
                        AuthoredAssetYaml.TryEnumerateAuthoredAssets(
                            root,
                            selections[index],
                            out IReadOnlyList<string> assets,
                            out string error
                        ),
                        Is.True,
                        error
                    );
                    Assert.That(error, Is.Null);
                    Assert.That(assets, Has.Count.EqualTo(expectedCounts[index]));
                    CollectionAssert.AreEqual(
                        AuthoredAssetYaml.EnumerateAuthoredAssets(root, selections[index]),
                        assets
                    );
                    CollectionAssert.IsOrdered(assets, StringComparer.Ordinal);
                    foreach (string asset in assets)
                    {
                        Assert.That(asset, Does.Not.Contain("\\"));
                        Assert.That(File.Exists(asset), Is.True, asset);
                    }
                }
            }
        }

        [Test]
        public void TheShortOverloadAcceptsEveryAuthoredExtension()
        {
            Write("first.asset");
            Write("later/last.prefab");
            Write("later/Notes.txt");

            Assert.That(
                AuthoredAssetYaml.TryEnumerateAuthoredAssets(
                    _root,
                    out IReadOnlyList<string> assets,
                    out string error
                ),
                Is.True,
                error
            );
            CollectionAssert.AreEqual(new[] { At("first.asset"), At("later/last.prefab") }, assets);
        }

        [Test]
        public void AnEmptyTreeIsACompleteScan()
        {
            AssertComplete(0);
            Directory.CreateDirectory(Path.Combine(_root, "nested", "deeper"));
            AssertComplete(0);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        public void ABlankRootIsAFailedScan(string root)
        {
            Assert.That(
                AuthoredAssetYaml.TryEnumerateAuthoredAssets(
                    root,
                    out IReadOnlyList<string> assets,
                    out string error
                ),
                Is.False
            );
            Assert.That(assets, Is.Empty);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void AMissingRootIsAFailedScanThatNamesTheRoot()
        {
            AssertFailed(Path.Combine(_root, "absent"), Path.Combine(_root, "absent"), null);
        }

        [Test]
        public void ARootThatIsAFileIsAFailedScanThatNamesTheRoot()
        {
            Write("first.asset");
            string file = Path.Combine(_root, "first.asset");
            AssertFailed(file, file, null);
        }

        [Test]
        public void ADirectoryThatDisappearsDuringTheScanLeavesNoPartialList()
        {
            Write("first.asset");
            Write("vanishing/last.prefab");
            string vanishing = Path.Combine(_root, "vanishing");
            FirstReadExtensions extensions = new(AuthoredAssetYaml.AuthoredExtensions, () =>
                Directory.Delete(vanishing, recursive: true)
            );

            AssertFailed(_root, vanishing, extensions);

            Assert.That(extensions.WasRead, Is.True);
            Assert.That(Directory.Exists(vanishing), Is.False);
        }

        [Test]
        public void ADeniedSubtreeLeavesNoPartialListAndRecovers()
        {
            Write("first.asset");
            Write("later/last.prefab");
            Write("locked/needs-test.asset");
            AssertComplete(3);
            string locked = Path.Combine(_root, "locked");
            DenyListing(locked);
            try
            {
                if (CanList(locked))
                {
                    Assert.Ignore("This account can list a directory that denies access.");
                }
                AssertFailed(_root, locked, null);
            }
            finally
            {
                RestoreListing(locked);
            }
            AssertComplete(3);
        }

        private string At(string relativePath)
        {
            return Path.Combine(_root, relativePath).SanitizePath();
        }

        private void Write(string relativePath)
        {
            string path = Path.GetFullPath(Path.Combine(_root, relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "%YAML 1.1");
        }

        private void AssertComplete(int expectedCount)
        {
            Assert.That(
                AuthoredAssetYaml.TryEnumerateAuthoredAssets(
                    _root,
                    out IReadOnlyList<string> assets,
                    out string error
                ),
                Is.True,
                error
            );
            Assert.That(assets, Has.Count.EqualTo(expectedCount));
            Assert.That(error, Is.Null);
        }

        private void AssertFailed(string root, string failedPath, IReadOnlyList<string> extensions)
        {
            Assert.That(
                AuthoredAssetYaml.TryEnumerateAuthoredAssets(
                    root,
                    extensions,
                    out IReadOnlyList<string> assets,
                    out string error
                ),
                Is.False,
                "The scan missed part of the tree and reported success."
            );
            Assert.That(assets, Is.Empty);
            Assert.That(error, Does.Contain(failedPath.SanitizePath()));
        }

        /// <summary>Runs one action when the walk tests its first file, after it listed the root.</summary>
        private sealed class FirstReadExtensions : IReadOnlyList<string>
        {
            public int Count => _extensions.Count;

            public bool WasRead { get; private set; }

            public string this[int index]
            {
                get
                {
                    if (!WasRead)
                    {
                        WasRead = true;
                        _onFirstRead();
                    }
                    return _extensions[index];
                }
            }

            private readonly IReadOnlyList<string> _extensions;
            private readonly Action _onFirstRead;

            public FirstReadExtensions(IReadOnlyList<string> extensions, Action onFirstRead)
            {
                _extensions = extensions;
                _onFirstRead = onFirstRead;
            }

            public IEnumerator<string> GetEnumerator()
            {
                return _extensions.GetEnumerator();
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }
    }
}
