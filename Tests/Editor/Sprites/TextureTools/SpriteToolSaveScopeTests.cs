// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System.Collections.Generic;
    using System.IO;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class SpriteToolSaveScopeTests : CommonTestBase
    {
        private const string Root = "Assets/Temp/SpriteToolSaveScopeTests";
        private const string FirstPath = Root + "/First.png";
        private const string SecondPath = Root + "/Second.png";
        private const string CopierSourcePath = Root + "/Source/Clip.anim";
        private const string CopierDestinationPath = Root + "/Destination/Clip.anim";

        private Sprite _first;
        private Sprite _second;
        private UnrelatedDirtyClip _unrelated;

        private static string ReadMeta(string assetPath)
        {
            return File.ReadAllText(assetPath + ".meta");
        }

        private static void SetReadOnly(string path, bool readOnly)
        {
            File.SetAttributes(path, readOnly ? FileAttributes.ReadOnly : FileAttributes.Normal);
        }

        private static void EditFrameRate(AnimationClip clip, float frameRate)
        {
            clip.frameRate = frameRate;
            EditorUtility.SetDirty(clip);
        }

        private static AnimationCopierAPI.Result RunCopier(AnimationCopierAPI.Operation operation)
        {
            return AnimationCopierAPI.Run(
                Root + "/Source",
                Root + "/Destination",
                new[] { CopierSourcePath },
                operation,
                applyChanges: true
            );
        }

        private static Sprite FirstFrame(AnimationClip clip)
        {
            EditorCurveBinding[] bindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            Assert.AreEqual(1, bindings.Length);
            return AnimationUtility.GetObjectReferenceCurve(clip, bindings[0])[0].value as Sprite;
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            EnsureFolder(Root);
            _first = CreateSprite(FirstPath);
            _second = CreateSprite(SecondPath);
            _unrelated = new UnrelatedDirtyClip(Root);
        }

        [TearDown]
        public override void TearDown()
        {
            _unrelated?.Dispose();
            _unrelated = null;
            foreach (string path in _trackedAssetPaths)
            {
                if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                }
            }
            base.TearDown();
            CleanupTrackedFoldersAndAssets();
        }

        [Test]
        public void TextureSettingsReachTheMetaFile()
        {
            Assert.IsTrue(
                TextureSettingsApplierAPI.TryApplyTextureSettings(
                    new[] { FirstPath },
                    new TextureSettingsApplierAPI.Config
                    {
                        applyWrapMode = true,
                        wrapMode = TextureWrapMode.Mirror,
                    },
                    out int changed,
                    out _,
                    out string error
                ),
                error
            );

            Assert.AreEqual(1, changed);
            StringAssert.Contains("wrapU: 2", ReadMeta(FirstPath));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void SpriteProfilesReachTheMetaFile()
        {
            Assert.IsTrue(
                SpriteSettingsApplierAPI.TryApplyProfiles(
                    new[] { FirstPath },
                    new[]
                    {
                        new SpriteSettings { applyPixelsPerUnit = true, pixelsPerUnit = 37 },
                    },
                    out int changed,
                    out _,
                    out string error
                ),
                error
            );

            Assert.AreEqual(1, changed);
            StringAssert.Contains("spritePixelsToUnits: 37", ReadMeta(FirstPath));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void SavingProfilesWritesOnlyTheProfileAsset()
        {
            string path = Root + "/Profiles.asset";
            TrackAssetPath(path);
            foreach (string name in new[] { "Original", "Replacement" })
            {
                Assert.IsTrue(
                    SpriteSettingsApplierAPI.TrySaveProfiles(
                        path,
                        new[] { new SpriteSettings { name = name } },
                        true,
                        out string error
                    ),
                    error
                );
                StringAssert.Contains(name, File.ReadAllText(path));
                _unrelated.AssertUntouched();
            }
        }

        [Test]
        public void AdjustedPivotReachesTheMetaFile()
        {
            TextureImporter importer = AssetImporter.GetAtPath(FirstPath) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.isReadable = true;
            importer.SaveAndReimport();

            SpritePivotAdjusterAPI.Result result = SpritePivotAdjusterAPI.Run(
                new[] { FirstPath },
                new SpritePivotAdjusterAPI.Options { ForceReimport = true },
                applyChanges: true
            );

            Assert.AreEqual(1, result.Changed);
            StringAssert.Contains(
                $"alignment: {(int)SpriteAlignment.Custom}\n",
                ReadMeta(FirstPath).Replace("\r", string.Empty)
            );
            _unrelated.AssertUntouched();
        }

        [Test]
        public void FittedTextureSizeReachesTheMetaFile()
        {
            FitTextureSizeAPI.Result result = FitTextureSizeAPI.Run(
                new[] { AssetDatabase.AssetPathToGUID(FirstPath) },
                new FitTextureSizeAPI.Options(),
                applyChanges: true
            );

            Assert.IsTrue(result.Succeeded, result.Error);
            Assert.AreEqual(1, result.Changed);
            StringAssert.Contains("maxTextureSize: 32\n", ReadMeta(FirstPath).Replace("\r", ""));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void CropWritesOnlyTheCroppedSprite()
        {
            SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                FirstPath,
                new SpriteCropperAPI.CropOptions { LeftPadding = 1 }
            );
            TrackAssetPath(result.OutputPath);

            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            StringAssert.Contains("textureType: 8", ReadMeta(result.OutputPath));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void CreatedClipsAreSavedAlone()
        {
            Assert.IsTrue(
                AnimationCreatorAPI.TryCreateAsset(
                    new AnimationData { animationName = "Created", frames = { _first } },
                    out string createdPath,
                    out string error
                ),
                error
            );
            TrackAssetPath(createdPath);
            Assert.IsTrue(
                SpriteSheetAnimationAPI.TryCreate(
                    Root,
                    "Sheet",
                    new[] { _second },
                    12f,
                    null,
                    false,
                    0f,
                    false,
                    out string sheetPath,
                    out error
                ),
                error
            );
            TrackAssetPath(sheetPath);

            foreach (string path in new[] { createdPath, sheetPath })
            {
                Assert.IsFalse(
                    EditorUtility.IsDirty(AssetDatabase.LoadAssetAtPath<AnimationClip>(path))
                );
                StringAssert.Contains("m_Sprite", File.ReadAllText(path));
            }
            _unrelated.AssertUntouched();
        }

        [Test]
        public void EditedFramesAreSavedOrRestored()
        {
            AnimationClip clip = CreateSpriteClip(Root + "/Frames.anim", _first);
            string path = AssetDatabase.GetAssetPath(clip);
            byte[] original = File.ReadAllBytes(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);

            Assert.IsFalse(
                AnimationClipFrameSaveAPI.TrySaveFrames(
                    clip,
                    new[] { _second },
                    12f,
                    null,
                    out _,
                    out string error
                )
            );
            StringAssert.Contains("read-only", error);
            Assert.IsTrue(FirstFrame(clip) == _first);
            Assert.IsTrue(EditorUtility.IsDirty(clip));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));

            File.SetAttributes(path, FileAttributes.Normal);
            Assert.IsTrue(
                AnimationClipFrameSaveAPI.TrySaveFrames(
                    clip,
                    new[] { _second },
                    12f,
                    null,
                    out _,
                    out error
                ),
                error
            );
            Assert.IsFalse(EditorUtility.IsDirty(clip));
            CollectionAssert.AreNotEqual(original, File.ReadAllBytes(path));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void ReplacedReferencesAreSavedInClipsAndPrefabs()
        {
            string clipPath = AssetDatabase.GetAssetPath(
                CreateSpriteClip(Root + "/Swap.anim", _first)
            );
            string prefabPath = Root + "/Swap.prefab";
            GameObject source = NewGameObject("Swap");
            GameObject child = NewGameObject("Child");
            child.transform.SetParent(source.transform);
            child.AddComponent<SpriteRenderer>().sprite = _first;
            PrefabUtility.SaveAsPrefabAsset(source, prefabPath);
            TrackAssetPath(prefabPath);
            _unrelated.AssertUntouched();

            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { _first, _second } },
                new[] { clipPath, prefabPath },
                applyChanges: true
            );

            CollectionAssert.IsEmpty(result.Errors);
            Assert.AreEqual(1, result.ModifiedAssets);
            string secondGuid = AssetDatabase.AssetPathToGUID(SecondPath);
            StringAssert.Contains(secondGuid, File.ReadAllText(prefabPath));
            Assert.IsFalse(
                EditorUtility.IsDirty(
                    AssetDatabase
                        .LoadAssetAtPath<GameObject>(prefabPath)
                        .GetComponentInChildren<SpriteRenderer>()
                )
            );
            _unrelated.AssertUntouched();
        }

        [Test]
        public void ReplacedClipIsOnDisk()
        {
            CreateCopierClips(8f, 12f, out _);

            AnimationCopierAPI.Result result = RunCopier(AnimationCopierAPI.Operation.CopyChanged);

            Assert.IsTrue(result.Succeeded, string.Join("\n", result.Diagnostics));
            Assert.AreEqual(1, result.ProcessedCount);
            Assert.AreEqual(
                File.ReadAllText(CopierSourcePath),
                File.ReadAllText(CopierDestinationPath)
            );
            _unrelated.AssertUntouched();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnchangedSourceIsDeletedOnlyAfterItsCopyIsSaved(bool readOnly)
        {
            AnimationClip destination = CreateCopierClips(12f, 8f, out _);
            byte[] saved = File.ReadAllBytes(CopierDestinationPath);
            EditFrameRate(destination, 12f);
            SetReadOnly(CopierDestinationPath, readOnly);

            AnimationCopierAPI.Result result = RunCopier(
                AnimationCopierAPI.Operation.DeleteUnchangedSource
            );

            Assert.AreEqual(!readOnly, result.Succeeded, string.Join("\n", result.Diagnostics));
            Assert.AreEqual(readOnly ? 1 : 0, result.FailedCount);
            Assert.AreEqual(readOnly, File.Exists(CopierSourcePath));
            if (readOnly)
            {
                StringAssert.Contains("read-only", string.Join("\n", result.Diagnostics));
                CollectionAssert.AreEqual(saved, File.ReadAllBytes(CopierDestinationPath));
            }
            else
            {
                StringAssert.Contains("m_SampleRate: 12", File.ReadAllText(CopierDestinationPath));
            }
            _unrelated.AssertUntouched();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnsavedSourceEditsAreCopied(bool readOnly)
        {
            CreateCopierClips(8f, 8f, out AnimationClip source);
            byte[] saved = File.ReadAllBytes(CopierDestinationPath);
            EditFrameRate(source, 12f);
            SetReadOnly(CopierSourcePath, readOnly);

            AnimationCopierAPI.Result result = RunCopier(AnimationCopierAPI.Operation.CopyChanged);

            Assert.AreEqual(!readOnly, result.Succeeded, string.Join("\n", result.Diagnostics));
            Assert.AreEqual(readOnly ? 0 : 1, result.ProcessedCount);
            if (readOnly)
            {
                StringAssert.Contains("read-only", string.Join("\n", result.Diagnostics));
                CollectionAssert.AreEqual(saved, File.ReadAllBytes(CopierDestinationPath));
            }
            else
            {
                StringAssert.Contains("m_SampleRate: 12", File.ReadAllText(CopierDestinationPath));
            }
            _unrelated.AssertUntouched();
        }

        private AnimationClip CreateCopierClips(
            float sourceFrameRate,
            float destinationFrameRate,
            out AnimationClip source
        )
        {
            EnsureFolder(Root + "/Source");
            EnsureFolder(Root + "/Destination");
            source = CreateSpriteClip(CopierSourcePath, _first, sourceFrameRate);
            return CreateSpriteClip(CopierDestinationPath, _first, destinationFrameRate);
        }

        private AnimationClip CreateSpriteClip(
            string path,
            Sprite sprite,
            float framesPerSecond = 8f
        )
        {
            Assert.IsTrue(
                AnimationCreatorAPI.TryCreateClip(
                    new AnimationData
                    {
                        animationName = "Frames",
                        framesPerSecond = framesPerSecond,
                    },
                    new[] { sprite },
                    out AnimationClip clip,
                    out string error
                ),
                error
            );
            AssetDatabase.CreateAsset(clip, path);
            TrackAssetPath(path);
            return clip;
        }

        private Sprite CreateSprite(string path)
        {
            Texture2D texture = Track(new Texture2D(8, 8));
            File.WriteAllBytes(path, texture.EncodeToPNG());
            TrackAssetPath(path);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.SaveAndReimport();
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Assert.IsTrue(sprite != null);
            return sprite;
        }
    }
#endif
}
