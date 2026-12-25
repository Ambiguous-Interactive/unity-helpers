// MIT License - Copyright (c) 2025-2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.AssetProcessors;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.AssetProcessors;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class ScriptableObjectSingletonCreatorEditorTests : CommonTestBase
    {
        private const string ResourcesRoot = "Assets/Resources";
        private const string TargetFolder = ResourcesRoot + "/Tests/CreatorPath";
        private const string TargetAssetPath = TargetFolder + "/CreatorPathSingleton.asset";
        private const string NestedTargetFolder = ResourcesRoot + "/Tests/Nested/DeepPath";
        private const string NestedTargetAssetPath =
            NestedTargetFolder + "/NestedDiskSingleton.asset";
        private const string WrongFolder = ResourcesRoot + "/Tests/WrongPath";
        private const string WrongAssetPath = WrongFolder + "/CreatorPathSingleton.asset";
        private const string WrongFolderCaseVariant = ResourcesRoot + "/TestS/WrongPath";
        private const string WrongAssetPathCaseVariant =
            WrongFolderCaseVariant + "/CreatorPathSingleton.asset";
        private bool _previousEditorUiSuppress;

        private static void DeleteAssetIfExists(string assetPath)
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(assetPath) != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }
        }

        private static void EnsureMetadataAsset()
        {
            // Suppressed sessions update existing metadata but never create it.
            if (
                AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(
                    ScriptableObjectSingletonMetadata.AssetPath
                ) == null
            )
            {
                Assert.IsTrue(
                    ScriptableObjectSingletonMetadataUtility.CreateMetadataAsset() != null
                );
            }
        }

        private static void DeleteFolderHierarchy(string folderPath)
        {
            string path = ResolveExistingFolderPath(folderPath);
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            while (
                !string.IsNullOrEmpty(path)
                && !string.Equals(path, ResourcesRoot, StringComparison.OrdinalIgnoreCase)
            )
            {
                if (!AssetDatabase.IsValidFolder(path))
                {
                    path = Path.GetDirectoryName(path)?.SanitizePath();
                    continue;
                }

                if (!AssetDatabase.DeleteAsset(path))
                {
                    break;
                }

                path = Path.GetDirectoryName(path)?.SanitizePath();
            }
        }

        private static void TryDeleteEmptyFolder(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return;
            }

            if (!AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            string[] subFolders = AssetDatabase.GetSubFolders(folderPath);
            if (subFolders != null && 0 < subFolders.Length)
            {
                return;
            }

            string[] assets = AssetDatabase.FindAssets(string.Empty, new[] { folderPath });
            if (assets != null && 0 < assets.Length)
            {
                return;
            }

            AssetDatabase.DeleteAsset(folderPath);
        }

        private static void TryDeleteEmptyFolderCaseInsensitive(string folderPath)
        {
            string resolved = ResolveExistingFolderPath(folderPath);
            if (!string.IsNullOrEmpty(resolved))
            {
                TryDeleteEmptyFolder(resolved);
            }
        }

        private static string ResolveExistingFolderPath(string intended)
        {
            if (string.IsNullOrWhiteSpace(intended))
            {
                return null;
            }

            intended = intended.SanitizePath();
            string[] parts = intended.Split('/');
            if (parts.Length == 0)
            {
                return null;
            }

            string current = parts[0];
            if (!string.Equals(current, "Assets", StringComparison.OrdinalIgnoreCase))
            {
                return intended;
            }

            for (int i = 1; i < parts.Length; ++i)
            {
                string desired = parts[i];
                string next = current + "/" + desired;
                if (AssetDatabase.IsValidFolder(next))
                {
                    current = next;
                    continue;
                }

                string[] subs = AssetDatabase.GetSubFolders(current);
                if (subs == null || subs.Length == 0)
                {
                    return intended;
                }

                string match = null;
                foreach (string sub in subs)
                {
                    int last = sub.LastIndexOf('/', sub.Length - 1);
                    string name = 0 <= last ? sub.Substring(last + 1) : sub;
                    if (string.Equals(name, desired, StringComparison.OrdinalIgnoreCase))
                    {
                        match = sub;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(match))
                {
                    return intended;
                }

                current = match;
            }

            return current;
        }

        private static IEnumerable<DiskFolderScenario> DiskOnlyFolderScenarios()
        {
            yield return new DiskFolderScenario(
                "CreatorPath",
                TargetFolder,
                TargetAssetPath,
                typeof(CreatorPathSingleton)
            );

            yield return new DiskFolderScenario(
                "NestedDeepPath",
                NestedTargetFolder,
                NestedTargetAssetPath,
                typeof(NestedDiskSingleton)
            );
        }

        private static void IgnoreVersionSpecificInvalidAssetImportLogs()
        {
            /*
                Invalid asset YAML produces Unity-version-specific importer errors before the stable package
                warning.
            */
            LogAssert.ignoreFailingMessages = true;
        }

        private static string GetAbsolutePath(string assetsRelativePath)
        {
            if (string.IsNullOrWhiteSpace(assetsRelativePath))
            {
                return string.Empty;
            }

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrEmpty(projectRoot))
            {
                return string.Empty;
            }

            string normalized = assetsRelativePath.Replace('/', Path.DirectorySeparatorChar);
            return Path.Combine(projectRoot, normalized);
        }

        private static void DeleteFileIfExists(string assetsRelativePath)
        {
            if (string.IsNullOrWhiteSpace(assetsRelativePath))
            {
                return;
            }

            if (AssetDatabase.DeleteAsset(assetsRelativePath))
            {
                return;
            }

            string absolutePath = GetAbsolutePath(assetsRelativePath);
            if (!string.IsNullOrEmpty(absolutePath) && File.Exists(absolutePath))
            {
                File.Delete(absolutePath);
            }

            string metaPath = absolutePath + ".meta";
            if (!string.IsNullOrEmpty(metaPath) && File.Exists(metaPath))
            {
                File.Delete(metaPath);
            }
        }

        [UnitySetUp]
        public IEnumerator UnitySetUp()
        {
            AssetPostprocessorTestHandlers.AssertCleanAndClearAll();

            _previousEditorUiSuppress = EditorUi.Suppress;
            EditorUi.Suppress = true;
            ScriptableObjectSingletonCreatorTestAccess.IncludeTestAssemblies = true;

            ScriptableObjectSingletonCreatorTestAccess.AllowAssetCreationDuringSuppression = true;
            // Unity may report isCompiling/isUpdating during a test run after AssetDatabase operations.

            ScriptableObjectSingletonCreatorTestAccess.TypeFilter = static type =>
                type == typeof(CreatorPathSingleton) || type == typeof(NestedDiskSingleton);
            ScriptableObjectSingletonCreatorTestAccess.DisableAutomaticRetries = false;
            ScriptableObjectSingletonCreatorTestAccess.ResetRetryState();
            // Ensure the metadata folder exists to prevent modal dialogs
            EnsureFolder("Assets/Resources/Wallstop Studios/Unity Helpers");
            DeleteAssetIfExists(TargetAssetPath);
            yield return null;
            DeleteAssetIfExists(WrongAssetPath);
            yield return null;
            DeleteAssetIfExists(WrongAssetPathCaseVariant);
            yield return null;
            DeleteAssetIfExists(NestedTargetAssetPath);
            yield return null;
            DeleteFolderHierarchy(TargetFolder);
            yield return null;
            DeleteFolderHierarchy(WrongFolder);
            ;
            yield return null;
            DeleteFolderHierarchy(WrongFolderCaseVariant);
            yield return null;
            DeleteFolderHierarchy(NestedTargetFolder);
            yield return null;
            AssetDatabase.SaveAssets();
            AssetDatabaseBatchHelper.RefreshIfNotBatching(
                ImportAssetOptions.ForceSynchronousImport
            );
            yield return null;
        }

        [UnityTearDown]
        public override IEnumerator UnityTearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            yield return base.UnityTearDown();
            yield return null;
            DeleteAssetIfExists(TargetAssetPath);
            yield return null;
            DeleteAssetIfExists(WrongAssetPath);
            yield return null;
            DeleteAssetIfExists(WrongAssetPathCaseVariant);
            yield return null;
            DeleteAssetIfExists(NestedTargetAssetPath);
            yield return null;
            DeleteFolderHierarchy(TargetFolder);
            yield return null;
            DeleteFolderHierarchy(WrongFolder);
            yield return null;
            DeleteFolderHierarchy(WrongFolderCaseVariant);
            yield return null;
            DeleteFolderHierarchy(NestedTargetFolder);
            yield return null;
            TryDeleteEmptyFolderCaseInsensitive(ResourcesRoot + "/Tests");
            yield return null;
            TryDeleteEmptyFolderCaseInsensitive(ResourcesRoot + "/TestS");
            yield return null;
            TryDeleteEmptyFolder(ResourcesRoot);
            yield return null;
            ScriptableObjectSingletonCreatorTestAccess.IncludeTestAssemblies = false;
            ScriptableObjectSingletonCreatorTestAccess.TypeFilter = null;
            ScriptableObjectSingletonCreatorTestAccess.DisableAutomaticRetries = false;
            ScriptableObjectSingletonCreatorTestAccess.AllowAssetCreationDuringSuppression = false;

            ScriptableObjectSingletonCreatorTestAccess.ResetRetryState();
            AssetDatabase.SaveAssets();
            AssetDatabaseBatchHelper.RefreshIfNotBatching(
                ImportAssetOptions.ForceSynchronousImport
            );
            AssetPostprocessorDeferralTestAccess.Flush();
            EditorUi.Suppress = _previousEditorUiSuppress;
            yield return null;
        }

        [UnityTest]
        public IEnumerator CandidateFailureReleasesGuardAndLaterCreatesMissingAsset()
        {
            int batchDepth = AssetDatabaseBatchHelper.CurrentBatchDepth;
            int unityBatchDepth = AssetDatabaseBatchHelper.ActualUnityBatchDepth;
            InvalidOperationException expected = new InvalidOperationException(
                nameof(CandidateFailureReleasesGuardAndLaterCreatesMissingAsset)
            );
            SingletonCandidateList candidates = new SingletonCandidateList(() =>
            {
                Assert.IsTrue(ScriptableObjectSingletonCreator._isEnsuring);
                Assert.AreEqual(batchDepth + 1, AssetDatabaseBatchHelper.CurrentBatchDepth);
                throw expected;
            });

            InvalidOperationException actual = Assert.Throws<InvalidOperationException>(() =>
                ScriptableObjectSingletonCreator.EnsureSingletonAssets(candidates)
            );
            Assert.AreSame(expected, actual);
            Assert.AreEqual(1, candidates.CountReadCount);
            Assert.IsFalse(ScriptableObjectSingletonCreator._isEnsuring);
            Assert.AreEqual(batchDepth, AssetDatabaseBatchHelper.CurrentBatchDepth);
            Assert.AreEqual(unityBatchDepth, AssetDatabaseBatchHelper.ActualUnityBatchDepth);
            Assert.IsTrue(
                AssetDatabase.LoadAssetAtPath<CreatorPathSingleton>(TargetAssetPath) == null
            );

            ScriptableObjectSingletonCreator.EnsureSingletonAssets(
                new[] { typeof(CreatorPathSingleton) }
            );
            yield return null;
            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;
            Assert.IsTrue(
                AssetDatabase.LoadAssetAtPath<CreatorPathSingleton>(TargetAssetPath) != null
            );
            Assert.IsFalse(ScriptableObjectSingletonCreator._isEnsuring);
        }

        [Test]
        public void CreatingSingletonLeavesUnrelatedAssetUnsaved()
        {
            const string unrelatedFolder =
                "Assets/Temp/ScriptableObjectSingletonCreatorEditorTests";
            EnsureFolder(unrelatedFolder);
            EnsureMetadataAsset();
            using UnrelatedDirtyClip unrelated = new(unrelatedFolder);

            ScriptableObjectSingletonCreator.EnsureSingletonAssets(
                new[] { typeof(CreatorPathSingleton) }
            );

            unrelated.AssertUntouched();
            CreatorPathSingleton created = AssetDatabase.LoadAssetAtPath<CreatorPathSingleton>(
                TargetAssetPath
            );
            Assert.IsTrue(created != null);
            Assert.IsFalse(EditorUtility.IsDirty(created));
            StringAssert.Contains(
                nameof(CreatorPathSingleton),
                File.ReadAllText(ScriptableObjectSingletonMetadata.AssetPath)
            );
        }

        [Test]
        public void FailedMetadataSaveIsRetriedByTheNextEnsure()
        {
            const string metadataPath = ScriptableObjectSingletonMetadata.AssetPath;
            Type[] candidates = { typeof(CreatorPathSingleton) };
            EnsureMetadataAsset();
            ScriptableObjectSingletonCreator.EnsureSingletonAssets(candidates);
            ScriptableObjectSingletonMetadata metadata =
                AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(metadataPath);
            metadata.RemoveEntry(typeof(CreatorPathSingleton).AssemblyQualifiedName);
            EditorUtility.SetDirty(metadata);
            Assert.IsTrue(ScopedAssetSave.TrySave(metadata, out string error), error);
            File.SetAttributes(metadataPath, FileAttributes.ReadOnly);
            try
            {
                LogAssert.Expect(
                    LogType.Warning,
                    new Regex(Regex.Escape(metadataPath) + ".*read-only")
                );
                ScriptableObjectSingletonCreator.EnsureSingletonAssets(candidates);
            }
            finally
            {
                File.SetAttributes(metadataPath, FileAttributes.Normal);
            }
            StringAssert.DoesNotContain(
                nameof(CreatorPathSingleton),
                File.ReadAllText(metadataPath)
            );

            ScriptableObjectSingletonCreator.EnsureSingletonAssets(candidates);

            StringAssert.Contains(nameof(CreatorPathSingleton), File.ReadAllText(metadataPath));
        }

        [Test]
        public void CandidateEnumerationBlocksNestedEnsureUntilOuterAttemptEnds()
        {
            int batchDepth = AssetDatabaseBatchHelper.CurrentBatchDepth;
            SingletonCandidateList nested = new SingletonCandidateList(() =>
                throw new InvalidOperationException(
                    nameof(CandidateEnumerationBlocksNestedEnsureUntilOuterAttemptEnds)
                )
            );
            SingletonCandidateList candidates = new SingletonCandidateList(() =>
            {
                Assert.IsTrue(ScriptableObjectSingletonCreator._isEnsuring);
                ScriptableObjectSingletonCreator.EnsureSingletonAssets(nested);
            });

            ScriptableObjectSingletonCreator.EnsureSingletonAssets(candidates);
            Assert.AreEqual(3, candidates.CountReadCount);
            Assert.AreEqual(0, nested.CountReadCount);
            Assert.IsFalse(ScriptableObjectSingletonCreator._isEnsuring);
            Assert.AreEqual(batchDepth, AssetDatabaseBatchHelper.CurrentBatchDepth);
        }

        [TestCase(1)]
        [TestCase(3)]
        public void CandidateFailurePreservesAnExistingBatch(int failureRead)
        {
            int batchDepth = AssetDatabaseBatchHelper.CurrentBatchDepth;
            int unityBatchDepth = AssetDatabaseBatchHelper.ActualUnityBatchDepth;
            InvalidOperationException expected = new InvalidOperationException(
                nameof(CandidateFailurePreservesAnExistingBatch)
            );
            int countReads = 0;
            using (AssetDatabaseBatchHelper.BeginBatch(refreshOnDispose: false))
            {
                int outerDepth = AssetDatabaseBatchHelper.CurrentBatchDepth;
                int outerUnityDepth = AssetDatabaseBatchHelper.ActualUnityBatchDepth;
                SingletonCandidateList candidates = new SingletonCandidateList(() =>
                {
                    ++countReads;
                    Assert.IsTrue(ScriptableObjectSingletonCreator._isEnsuring);
                    Assert.AreEqual(outerDepth + 1, AssetDatabaseBatchHelper.CurrentBatchDepth);
                    if (countReads == failureRead)
                    {
                        throw expected;
                    }
                });
                InvalidOperationException actual = Assert.Throws<InvalidOperationException>(() =>
                    ScriptableObjectSingletonCreator.EnsureSingletonAssets(candidates)
                );
                Assert.AreSame(expected, actual);
                Assert.AreEqual(failureRead, candidates.CountReadCount);
                Assert.IsFalse(ScriptableObjectSingletonCreator._isEnsuring);
                Assert.AreEqual(outerDepth, AssetDatabaseBatchHelper.CurrentBatchDepth);
                Assert.AreEqual(outerUnityDepth, AssetDatabaseBatchHelper.ActualUnityBatchDepth);
            }
            Assert.AreEqual(batchDepth, AssetDatabaseBatchHelper.CurrentBatchDepth);
            Assert.AreEqual(unityBatchDepth, AssetDatabaseBatchHelper.ActualUnityBatchDepth);
        }

        [UnityTest]
        public IEnumerator CreatesAssetAtAttributePath()
        {
            ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
            yield return null;
            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;

            CreatorPathSingleton asset = AssetDatabase.LoadAssetAtPath<CreatorPathSingleton>(
                TargetAssetPath
            );
            Assert.IsTrue(asset != null);
        }

        [UnityTest]
        public IEnumerator RelocatesExistingAssetToAttributePath()
        {
            EnsureFolder(ResourcesRoot);
            yield return null;
            EnsureFolder(WrongFolder);
            yield return null;
            CreatorPathSingleton instance = ScriptableObject.CreateInstance<CreatorPathSingleton>(); // UNH-SUPPRESS: UNH002 - Asset managed by test cleanup
            AssetDatabase.CreateAsset(instance, WrongAssetPath);
            AssetDatabase.SaveAssets();
            yield return null;

            ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;
            CreatorPathSingleton relocated = AssetDatabase.LoadAssetAtPath<CreatorPathSingleton>(
                TargetAssetPath
            );
            Assert.IsTrue(relocated != null);
            yield return null;
            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;
            Assert.IsTrue(
                AssetDatabase.LoadAssetAtPath<CreatorPathSingleton>(WrongAssetPath) == null
            );
        }

        [UnityTest]
        public IEnumerator RelocatesExistingAssetToAttributePathFromMismatchedParentCase()
        {
            EnsureFolder(ResourcesRoot);
            yield return null;
            EnsureFolder(WrongFolderCaseVariant);
            yield return null;
            CreatorPathSingleton instance = ScriptableObject.CreateInstance<CreatorPathSingleton>(); // UNH-SUPPRESS: UNH002 - Asset managed by test cleanup
            AssetDatabase.CreateAsset(instance, WrongAssetPathCaseVariant);
            AssetDatabase.SaveAssets();
            yield return null;
            ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;

            CreatorPathSingleton relocated = AssetDatabase.LoadAssetAtPath<CreatorPathSingleton>(
                TargetAssetPath
            );
            Assert.IsTrue(relocated != null);
            yield return null;
            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;
            Assert.IsTrue(
                AssetDatabase.LoadAssetAtPath<CreatorPathSingleton>(WrongAssetPathCaseVariant)
                    == null
            );
        }

        [UnityTest]
        public IEnumerator CreatesAssetWhenFolderOnlyExistsOnDisk(
            [ValueSource(nameof(DiskOnlyFolderScenarios))] DiskFolderScenario scenario
        )
        {
            EnsureFolder(ResourcesRoot);
            yield return null;
            DeleteAssetIfExists(scenario.AssetPath);
            yield return null;
            DeleteFolderHierarchy(scenario.FolderPath);
            yield return null;

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string absoluteTarget = Path.Combine(
                projectRoot,
                scenario.FolderPath.Replace('/', Path.DirectorySeparatorChar)
            );

            if (Directory.Exists(absoluteTarget))
            {
                Directory.Delete(absoluteTarget, true);
            }

            string metaPath = absoluteTarget + ".meta";
            if (File.Exists(metaPath))
            {
                File.Delete(metaPath);
            }

            Directory.CreateDirectory(absoluteTarget);
            yield return null;

            /*
                Auto-refresh may import this folder before the assertion; only asset creation and absence of
                duplicate folders are contractual.
            */

            Func<Type, bool> originalFilter = ScriptableObjectSingletonCreatorTestAccess.TypeFilter;
            ScriptableObjectSingletonCreatorTestAccess.TypeFilter = type =>
                type == scenario.SingletonType;
            try
            {
                ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
                AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
                yield return null;
            }
            finally
            {
                ScriptableObjectSingletonCreatorTestAccess.TypeFilter = originalFilter;
            }

            yield return WaitUntilFolderValid(scenario.FolderPath);
            Assert.IsTrue(AssetDatabase.IsValidFolder(scenario.FolderPath));
            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<Object>(scenario.AssetPath) != null);
            Assert.IsFalse(AssetDatabase.IsValidFolder(scenario.FolderPath + " 1"));
        }

        [UnityTest]
        public IEnumerator SkipsCreationWhenAssetFileExistsButIsNotImported()
        {
            DeleteAssetIfExists(TargetAssetPath);
            yield return null;

            EnsureFolder(TargetFolder);
            DeleteFileIfExists(TargetAssetPath);
            DeleteFileIfExists(TargetAssetPath + ".meta");
            AssetDatabaseBatchHelper.RefreshIfNotBatching(
                ImportAssetOptions.ForceSynchronousImport
            );
            yield return null;

            string absolutePath = GetAbsolutePath(TargetAssetPath);
            string directory = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(absolutePath, "pending import");

            string existingGuid = AssetDatabase.AssetPathToGUID(TargetAssetPath);
            bool fileExistsBefore = File.Exists(absolutePath);

            // Whether Unity logs an error for an invalid asset file depends on version and indexing.
            IgnoreVersionSpecificInvalidAssetImportLogs();

            // Which of the two warnings appears depends on whether Unity already has a GUID for the path.
            LogAssert.Expect(
                LogType.Warning,
                new Regex(
                    "(on-disk asset|target path already occupied).*CreatorPathSingleton",
                    RegexOptions.IgnoreCase
                )
            );
            ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
            yield return null;

            LogAssert.ignoreFailingMessages = false;

            Assert.IsTrue(
                File.Exists(absolutePath),
                $"The invalid file should still exist. Pre-call state: existingGuid='{existingGuid}', fileExistsBefore={fileExistsBefore}"
            );

            Object loadedAsset;
            bool previousIgnore = LogAssert.ignoreFailingMessages;
            try
            {
                IgnoreVersionSpecificInvalidAssetImportLogs();
                loadedAsset = AssetDatabase.LoadAssetAtPath<Object>(TargetAssetPath);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = previousIgnore;
            }

            Assert.IsTrue(
                loadedAsset == null,
                "No valid asset should be loaded from the invalid file"
            );

            File.Delete(absolutePath);
            DeleteFileIfExists(TargetAssetPath + ".meta");
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            yield return null;

            ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;

            Assert.IsTrue(
                AssetDatabase.LoadAssetAtPath<Object>(TargetAssetPath) != null,
                "Valid singleton asset should be created after removing the invalid file"
            );
        }

        [UnityTest]
        public IEnumerator RecreatesAssetWhenGuidRemainsButFileIsMissing()
        {
            /*
                Rapid asset delete/import/recreate can emit transient Unity 2021.3 importer errors; assert the
                resulting asset instead.
            */
            IgnoreVersionSpecificInvalidAssetImportLogs();

            DeleteAssetIfExists(TargetAssetPath);
            yield return null;

            ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
            yield return WaitUntilAssetLoaded(TargetAssetPath);
            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<Object>(TargetAssetPath) != null);

            string absoluteAsset = GetAbsolutePath(TargetAssetPath);
            if (File.Exists(absoluteAsset))
            {
                File.Delete(absoluteAsset);
            }

            /*
                Deleting the body file leaves Unity’s cached object alive for a version-dependent interval; poll
                until it unloads.
            */
            yield return WaitUntilAssetUnloaded(TargetAssetPath);

            Assert.IsTrue(
                0 < AssetDatabase.AssetPathToGUID(TargetAssetPath).Length,
                "Meta should still exist after deleting only the asset file."
            );
            Assert.IsTrue(
                AssetDatabase.LoadAssetAtPath<Object>(TargetAssetPath) == null,
                "Deleting the asset body file must unload it (its .meta/GUID is retained separately)."
            );

            ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
            yield return WaitUntilAssetLoaded(TargetAssetPath);

            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<Object>(TargetAssetPath) != null);
        }

        [UnityTest]
        public IEnumerator MetadataCreationPhaseCreatesFolderHierarchyWhenMissing()
        {
            string metadataFolder = "Assets/Resources/Wallstop Studios/Unity Helpers";

            DeleteFolderHierarchy(metadataFolder);
            yield return null;

            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;

            Assert.IsFalse(
                AssetDatabase.IsValidFolder(metadataFolder),
                "Setup: Metadata folder should not exist before test"
            );

            ScriptableObjectSingletonMetadata created =
                ScriptableObjectSingletonMetadataUtility.CreateMetadataAsset();
            Assert.IsTrue(
                created != null,
                "The real metadata creation phase must create its asset."
            );
            ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets();
            yield return null;

            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            // Folder creation becomes visible asynchronously; a single refresh does not reliably settle it.
            yield return WaitUntilFolderValid(metadataFolder);

            Assert.IsTrue(
                AssetDatabase.IsValidFolder("Assets/Resources/Wallstop Studios"),
                "Wallstop Studios folder should be created"
            );
            Assert.IsTrue(
                AssetDatabase.IsValidFolder(metadataFolder),
                "Metadata folder hierarchy should be created"
            );
        }

        [UnityTest]
        public IEnumerator EnsureSingletonAssetsDoesNotThrowWhenFoldersAlreadyExist()
        {
            string metadataFolder = "Assets/Resources/Wallstop Studios/Unity Helpers";

            EnsureFolder(metadataFolder);
            yield return null;

            AssetDatabaseBatchHelper.SaveAndRefreshIfNotBatching();
            yield return null;

            Assert.IsTrue(
                AssetDatabase.IsValidFolder(metadataFolder),
                "Setup: Metadata folder should exist before test"
            );

            Assert.DoesNotThrow(
                () => ScriptableObjectSingletonCreatorTestAccess.EnsureSingletonAssets(),
                "EnsureSingletonAssets should not throw when folders already exist"
            );
            yield return null;
        }

        public sealed class DiskFolderScenario
        {
            public string Name { get; }
            public string FolderPath { get; }
            public string AssetPath { get; }
            public Type SingletonType { get; }

            public DiskFolderScenario(
                string name,
                string folderPath,
                string assetPath,
                Type singletonType
            )
            {
                Name = name;
                FolderPath = folderPath;
                AssetPath = assetPath;
                SingletonType = singletonType;
            }

            public override string ToString()
            {
                return string.IsNullOrEmpty(Name) ? base.ToString() : Name;
            }
        }
    }
#endif
}
