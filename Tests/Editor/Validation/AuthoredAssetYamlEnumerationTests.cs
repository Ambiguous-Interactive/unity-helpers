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
        private readonly List<string> _links = new();
        private string _root;
        private string _outside;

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

        /// <remarks>By default a folder below stays reachable by its full path, as on Windows.</remarks>
        private static void DenyListing(string directory, string unixMode = "311")
        {
            if (Path.DirectorySeparatorChar == '\\')
            {
                RunTool("icacls", $"\"{directory}\" /deny *S-1-1-0:(RD)");
                return;
            }
            RunTool("chmod", $"{unixMode} \"{directory}\"");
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

        private static void Unlink(string link)
        {
            if (Path.DirectorySeparatorChar == '\\')
            {
                RunTool("cmd", $"/c rmdir \"{link}\"");
                return;
            }
            RunTool("rm", $"\"{link}\"");
        }

        [SetUp]
        public void CreateRoot()
        {
            _root = Path.GetFullPath(
                Path.Combine(Path.GetTempPath(), $"authored-asset-scan-{Guid.NewGuid():N}")
            );
            Directory.CreateDirectory(_root);
            _outside = _root + "-outside";
            Directory.CreateDirectory(_outside);
            _links.Clear();
        }

        [TearDown]
        public void DeleteRoot()
        {
            // A link is removed by itself first, so deleting a tree never reaches what it points to.
            for (int index = _links.Count - 1; 0 <= index; --index)
            {
                Unlink(_links[index]);
            }

            foreach (string directory in new[] { _root, _outside })
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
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

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void LinksBackToTheRootListEachFileOnce(int links)
        {
            Write("first.asset");
            Write("nested/deeper/last.prefab");
            for (int index = 0; index < links; ++index)
            {
                Link($"loop{index}", _root);
                Link($"nested/deeper/loop{index}", _root);
            }

            AssertLists(_root, At("first.asset"), At("nested/deeper/last.prefab"));
        }

        [Test]
        public void FoldersThatLinkToEachOtherAreListedByTheirOwnPaths()
        {
            Write("a/one.asset");
            Write("b/two.asset");
            Link("a/to-b", Path.Combine(_root, "b"));
            Link("b/to-a", Path.Combine(_root, "a"));
            Link("0-first", Path.Combine(_root, "b"));

            AssertLists(_root, At("a/one.asset"), At("b/two.asset"));
        }

        [Test]
        public void ALinkedFolderOutsideTheRootIsReadThroughItsLink()
        {
            Write("first.asset");
            string shared = Path.Combine(_outside, "shared");
            Write(Path.Combine(shared, "near.asset"));
            Write(Path.Combine(shared, "deeper", "far.prefab"));
            Write(Path.Combine(_outside, "unrelated.asset"));
            Link("linked", shared);
            Link("linked-again", shared);

            AssertLists(
                _root,
                At("first.asset"),
                At("linked/deeper/far.prefab"),
                At("linked/near.asset")
            );
        }

        [Test]
        public void ALinkedFolderThatLeadsBackToTheRootDoesNotRepeatIt()
        {
            Write("first.asset");
            Write(Path.Combine(_outside, "near.asset"));
            Link("linked", _outside);
            Link(Path.Combine(_outside, "back"), _root);
            Link(Path.Combine(_outside, "itself"), _outside);

            AssertLists(_root, At("first.asset"), At("linked/near.asset"));
        }

        [Test]
        public void ALinkToAParentOfTheRootReadsTheRestOfTheParentOnce()
        {
            Write("inner/first.asset");
            Write("sibling/other.asset");
            string inner = Path.Combine(_root, "inner");
            Link("inner/up", _root);

            AssertLists(inner, At("inner/first.asset"), At("inner/up/sibling/other.asset"));
        }

        [Test]
        public void ARootThatIsALinkIsReadThroughThatLink()
        {
            Write(Path.Combine(_outside, "near.asset"));
            Write(Path.Combine(_outside, "deeper", "far.prefab"));
            Link("linked", _outside);
            Link(Path.Combine(_outside, "deeper", "back"), _outside);

            AssertLists(
                Path.Combine(_root, "linked"),
                At("linked/deeper/far.prefab"),
                At("linked/near.asset")
            );
        }

        [Test]
        public void ALinkedFolderThatCannotBeReadFailsTheScan()
        {
            Write("first.asset");
            string shared = Path.Combine(_outside, "shared");
            Write(Path.Combine(shared, "needs-test.asset"));
            Link("linked", shared);
            DenyListing(shared);
            try
            {
                if (CanList(shared))
                {
                    Assert.Ignore("This account can list a directory that denies access.");
                }
                AssertFailed(_root, Path.Combine(_root, "linked"), null);
                CollectionAssert.AreEqual(
                    new[] { At("first.asset") },
                    AuthoredAssetYaml.EnumerateAuthoredAssets(_root)
                );
            }
            finally
            {
                RestoreListing(shared);
            }
        }

        [TestCase("linked")]
        [TestCase("linked.asset")]
        public void ALinkedFolderBehindADeniedFolderFailsTheScan(string link)
        {
            Write("first.asset");
            string locked = Path.Combine(_outside, "locked");
            string shared = Path.Combine(locked, "shared");
            Write(Path.Combine(shared, "hidden.asset"));
            Link(link, shared);
            DenyListing(locked, "000");
            try
            {
                if (CanList(shared))
                {
                    Assert.Ignore("This system reaches a folder below a denied folder.");
                }
                AssertFailed(_root, Path.Combine(_root, link), null);
                CollectionAssert.AreEqual(
                    new[] { At("first.asset") },
                    AuthoredAssetYaml.EnumerateAuthoredAssets(_root)
                );
            }
            finally
            {
                RestoreListing(locked);
            }
        }

        [Test]
        public void ALinkIntoAFolderThatCannotBeListedUsesTheRealPath()
        {
            Write("denied/inner/second.asset");
            Link("0link", Path.Combine(_root, "denied", "inner"));
            string denied = Path.Combine(_root, "denied");
            DenyListing(denied);
            try
            {
                if (CanList(denied))
                {
                    Assert.Ignore("This account can list a directory that denies access.");
                }
                CollectionAssert.AreEqual(
                    new[] { At("denied/inner/second.asset") },
                    AuthoredAssetYaml.EnumerateAuthoredAssets(_root)
                );
            }
            finally
            {
                RestoreListing(denied);
            }
        }

        /// <remarks>Windows cannot tell a deleted folder from a drive that is not connected.</remarks>
        [TestCase("linked")]
        [TestCase("linked.asset")]
        public void ALinkToAFolderThatIsGoneIsSkippedOnlyWhereThatIsCertain(string link)
        {
            Write("first.asset");
            string shared = Path.Combine(_outside, "shared");
            Directory.CreateDirectory(shared);
            Link(link, shared);
            Directory.Delete(shared);

            if (Path.DirectorySeparatorChar == '\\')
            {
                AssertFailed(_root, Path.Combine(_root, link), null);
                return;
            }
            AssertLists(_root, At("first.asset"));
        }

        [Test]
        public void ALinkToAFileIsListedByItsOwnPath()
        {
            if (Path.DirectorySeparatorChar == '\\')
            {
                Assert.Ignore("A junction cannot lead to a file.");
            }
            string target = Path.Combine(_outside, "near.asset");
            Write(target);
            Write(Path.Combine(_outside, "notes.txt"));
            Link("linked.asset", target);
            Link("notes.txt", Path.Combine(_outside, "notes.txt"));

            AssertLists(_root, At("linked.asset"));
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

        /// <remarks>Windows uses a junction, because a symbolic link there needs extra rights.</remarks>
        private void Link(string relativePath, string target)
        {
            string link = Path.GetFullPath(Path.Combine(_root, relativePath));
            if (Path.DirectorySeparatorChar == '\\')
            {
                RunTool("cmd", $"/c mklink /J \"{link}\" \"{target}\"");
            }
            else
            {
                RunTool("ln", $"-s \"{target}\" \"{link}\"");
            }
            _links.Add(link);
        }

        private void AssertLists(string root, params string[] expected)
        {
            Assert.That(
                AuthoredAssetYaml.TryEnumerateAuthoredAssets(
                    root,
                    out IReadOnlyList<string> assets,
                    out string error
                ),
                Is.True,
                error
            );
            CollectionAssert.AreEqual(expected, assets);
            CollectionAssert.AreEqual(expected, AuthoredAssetYaml.EnumerateAuthoredAssets(root));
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
