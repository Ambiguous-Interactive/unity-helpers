// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
#if UNITY_EDITOR
    using System.IO;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Editor.Validation;
    using WallstopStudios.UnityHelpers.Editor.Validation.Continuous;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class ScopedAssetSaveTests : CommonTestBase
    {
        private const string Root = "Assets/Temp/ScopedAssetSaveTests";
        private const string ClipPath = Root + "/Known.anim";

        private AnimationClip _clip;
        private byte[] _savedBytes;
        private UnrelatedDirtyClip _unrelated;

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            AssetEditPermissionProcessor.Reset();
            EnsureFolder(Root);
            _clip = new AnimationClip { frameRate = 24f };
            AssetDatabase.CreateAsset(_clip, ClipPath);
            TrackAssetPath(ClipPath);
            _savedBytes = File.ReadAllBytes(ClipPath);
            _unrelated = new UnrelatedDirtyClip(Root);
        }

        [TearDown]
        public override void TearDown()
        {
            AssetEditPermissionProcessor.Reset();
            if (File.Exists(ClipPath))
            {
                File.SetAttributes(ClipPath, FileAttributes.Normal);
            }
            _unrelated?.Dispose();
            _unrelated = null;
            base.TearDown();
            CleanupTrackedFoldersAndAssets();
        }

        [Test]
        public void DirtyAssetIsWrittenAloneAndMarkedClean()
        {
            EditClip(30f);

            Assert.IsTrue(ScopedAssetSave.TrySave(_clip, out string error), error);

            Assert.IsTrue(error == null);
            AssertClipSaved(30f);
            _unrelated.AssertUntouched();
        }

        [Test]
        public void CleanAssetIsNotWritten()
        {
            File.SetAttributes(ClipPath, FileAttributes.ReadOnly);

            Assert.IsTrue(ScopedAssetSave.TrySave(_clip, out string error), error);

            CollectionAssert.AreEqual(_savedBytes, File.ReadAllBytes(ClipPath));
        }

        [Test]
        public void MissingAndUnsavedObjectsAreRefused()
        {
            Assert.IsFalse(ScopedAssetSave.TrySave(null, out string missingError));
            Assert.IsFalse(string.IsNullOrWhiteSpace(missingError));

            AnimationClip transient = Track(new AnimationClip { name = "Transient" });
            EditorUtility.ClearDirty(transient);
            Assert.IsFalse(ScopedAssetSave.TrySave(transient, out string transientError));
            StringAssert.Contains("Transient", transientError);
            EditorUtility.SetDirty(transient);
            Assert.IsFalse(ScopedAssetSave.TrySave(transient, out transientError));
            StringAssert.Contains("Transient", transientError);
        }

        [Test]
        public void CleanAssetWithoutAFileIsRefused()
        {
            File.Delete(ClipPath);
            try
            {
                Assert.IsFalse(ScopedAssetSave.TrySave(_clip, out string error));
                StringAssert.Contains(ClipPath, error);
            }
            finally
            {
                File.WriteAllBytes(ClipPath, _savedBytes);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OnlyAWrittenAssetIsQueuedForValidationOnSave(bool readOnly)
        {
            string guid = AssetDatabase.AssetPathToGUID(ClipPath);
            bool validationEnabled = ValidationPreferences.Enabled;
            bool autoRunEnabled = ValidationAutoRun.Enabled;
            Assert.AreEqual(0, ValidationAutoRun.PendingCount);
            try
            {
                ValidationPreferences.Enabled = true;
                ValidationAutoRun.Enabled = true;
                EditClip(30f);
                if (readOnly)
                {
                    File.SetAttributes(ClipPath, FileAttributes.ReadOnly);
                }

                Assert.AreEqual(!readOnly, ScopedAssetSave.TrySave(_clip, out _));

                bool queuedOnSave =
                    ValidationAutoRun.TriggerSources.TryGetValue(guid, out int triggers)
                    && (triggers & (1 << 1)) != 0;
                Assert.AreEqual(!readOnly, queuedOnSave);
            }
            finally
            {
                ValidationAutoRun.ClearPending();
                ValidationAutoRun.Enabled = autoRunEnabled;
                ValidationPreferences.Enabled = validationEnabled;
            }
        }

        [Test]
        public void ReadOnlyFileStaysDirtyUntilItCanBeWritten()
        {
            EditClip(30f);
            File.SetAttributes(ClipPath, FileAttributes.ReadOnly);

            Assert.IsFalse(ScopedAssetSave.TrySave(_clip, out string error));
            StringAssert.Contains(ClipPath, error);
            StringAssert.Contains("read-only", error);
            AssertClipUnsaved(30f);

            File.SetAttributes(ClipPath, FileAttributes.Normal);
            Assert.IsTrue(ScopedAssetSave.TrySave(_clip, out error), error);
            AssertClipSaved(30f);
            _unrelated.AssertUntouched();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LockedFileIsCheckedOutBeforeSaving(bool allowCheckout)
        {
            EditClip(30f);
            AssetEditPermissionProcessor.LockedPath = ClipPath;
            AssetEditPermissionProcessor.AllowCheckout = allowCheckout;

            bool saved = ScopedAssetSave.TrySave(_clip, out string error);

            Assert.AreEqual(allowCheckout, saved, error);
            Assert.AreEqual(1, AssetEditPermissionProcessor.CheckoutRequests);
            if (allowCheckout)
            {
                AssertClipSaved(30f);
            }
            else
            {
                StringAssert.Contains(ClipPath, error);
                AssertClipUnsaved(30f);
            }
            _unrelated.AssertUntouched();
        }

        [Test]
        public void FailedSaveWarnsWithTheAssetPath()
        {
            EditClip(30f);
            File.SetAttributes(ClipPath, FileAttributes.ReadOnly);
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(ClipPath) + ".*read-only"));

            Assert.IsFalse(ScopedAssetSave.SaveOrWarn(_clip));

            AssertClipUnsaved(30f);
        }

        [Test]
        public void SaveInsideAssetBatchWritesExistingAndNewAssets()
        {
            string createdPath = Root + "/Created.anim";
            TrackAssetPath(createdPath);
            EditClip(30f);
            AnimationClip created = new() { frameRate = 12f };

            using (AssetDatabaseBatchHelper.BeginBatch(refreshOnDispose: false))
            {
                Assert.IsTrue(ScopedAssetSave.TrySave(_clip, out string error), error);
                CollectionAssert.AreNotEqual(_savedBytes, File.ReadAllBytes(ClipPath));

                AssetDatabase.CreateAsset(created, createdPath);
                Assert.IsTrue(ScopedAssetSave.TrySave(created, out error), error);
                Assert.IsTrue(File.Exists(createdPath));
            }

            AssertClipSaved(30f);
            Assert.AreEqual(
                12f,
                AssetDatabase.LoadAssetAtPath<AnimationClip>(createdPath).frameRate
            );
            _unrelated.AssertUntouched();
        }

        [Test]
        public void MetadataSyncWritesOnlyTheMetadataAsset()
        {
            string metadataPath = Root + "/Metadata.asset";
            ScriptableObjectSingletonMetadata metadata =
                ScriptableObject.CreateInstance<ScriptableObjectSingletonMetadata>(); // UNH-SUPPRESS: Asset becomes persistent via CreateAsset below
            metadata.SetOrUpdateEntry(
                new ScriptableObjectSingletonMetadata.Entry
                {
                    assemblyQualifiedTypeName = "Missing.Type, Missing.Assembly",
                }
            );
            AssetDatabase.CreateAsset(metadata, metadataPath);
            TrackAssetPath(metadataPath);

            ScriptableObjectSingletonMetadataUtility.SyncAllSingletonMetadata(metadata);

            Assert.IsFalse(EditorUtility.IsDirty(metadata));
            StringAssert.DoesNotContain("Missing.Type", File.ReadAllText(metadataPath));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void FailedMetadataSyncIsSavedByTheNextSync()
        {
            string metadataPath = Root + "/Metadata.asset";
            ScriptableObjectSingletonMetadata metadata =
                ScriptableObject.CreateInstance<ScriptableObjectSingletonMetadata>(); // UNH-SUPPRESS: Asset becomes persistent via CreateAsset below
            metadata.SetOrUpdateEntry(
                new ScriptableObjectSingletonMetadata.Entry
                {
                    assemblyQualifiedTypeName = "Missing.Type, Missing.Assembly",
                }
            );
            AssetDatabase.CreateAsset(metadata, metadataPath);
            TrackAssetPath(metadataPath);
            File.SetAttributes(metadataPath, FileAttributes.ReadOnly);
            try
            {
                LogAssert.Expect(
                    LogType.Warning,
                    new Regex(Regex.Escape(metadataPath) + ".*read-only")
                );
                ScriptableObjectSingletonMetadataUtility.SyncAllSingletonMetadata(metadata);
                StringAssert.Contains("Missing.Type", File.ReadAllText(metadataPath));
            }
            finally
            {
                File.SetAttributes(metadataPath, FileAttributes.Normal);
            }

            ScriptableObjectSingletonMetadataUtility.SyncAllSingletonMetadata(metadata);

            Assert.IsFalse(EditorUtility.IsDirty(metadata));
            StringAssert.DoesNotContain("Missing.Type", File.ReadAllText(metadataPath));
        }

        private void EditClip(float frameRate)
        {
            _clip.frameRate = frameRate;
            EditorUtility.SetDirty(_clip);
        }

        private void AssertClipSaved(float frameRate)
        {
            Assert.IsFalse(EditorUtility.IsDirty(_clip));
            CollectionAssert.AreNotEqual(_savedBytes, File.ReadAllBytes(ClipPath));
            AssetDatabase.ImportAsset(ClipPath, ImportAssetOptions.ForceSynchronousImport);
            Assert.AreEqual(
                frameRate,
                AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath).frameRate
            );
        }

        private void AssertClipUnsaved(float frameRate)
        {
            Assert.AreEqual(frameRate, _clip.frameRate);
            Assert.IsTrue(EditorUtility.IsDirty(_clip));
            CollectionAssert.AreEqual(_savedBytes, File.ReadAllBytes(ClipPath));
        }
    }
#endif
}
