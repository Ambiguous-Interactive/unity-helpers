// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class SpriteToolSaveScopeTests : SpriteAssetTestBase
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

        private static void AssertOnlySecondIsSaved(string path)
        {
            string saved = File.ReadAllText(path);
            StringAssert.DoesNotContain(AssetDatabase.AssetPathToGUID(FirstPath), saved);
            StringAssert.Contains(AssetDatabase.AssetPathToGUID(SecondPath), saved);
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
        public void AnimationCreatorCountsOnlyCreatedClips()
        {
            const string ClipName = "Counted";
            const string ClipPath = Root + "/" + ClipName + ".anim";
            TrackAssetPath(ClipPath);
            AnimationCreatorWindow window = Track(
                ScriptableObject.CreateInstance<AnimationCreatorWindow>()
            );
            window.animationData.Clear();
            window.animationData.Add(
                new AnimationData { animationName = ClipName, frames = { _first } }
            );
            window.animationData.Add(new AnimationData { animationName = "WithoutFrames" });
            window.animationData.Add(new AnimationData { frames = { _first } });

            LogAssert.Expect(LogType.Error, new Regex("Created 1 of 3 animations"));
            window.CreateAnimations();

            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath) != null);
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

            SpriteReferenceReplacementResult result = ReplaceFirst(true, clipPath, prefabPath);

            Assert.AreEqual(2, result.ModifiedAssets);
            AssertOnlySecondIsSaved(prefabPath);
            AssertOnlySecondIsSaved(clipPath);
            Resources.UnloadAsset(AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath));
            Assert.IsTrue(
                FirstFrame(AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath)) == _second
            );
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
        public void NestedReferencesAreReplacedAndCounted()
        {
            string path = Root + "/Nested.asset";
            SpriteReferenceTestAsset asset = CreateScriptableObject<SpriteReferenceTestAsset>();
            asset.direct = _first;
            asset.hidden = _first;
            asset.list.AddRange(new[] { _first, null, _second, _first });
            asset.nested.Add(new SpriteReferenceTestNode());
            asset.nested.Add(new SpriteReferenceTestNode { sprites = new[] { _first } });
            SpriteReferenceTestNode firstNode = new() { sprites = new[] { _first } };
            SpriteReferenceTestNode secondNode = new() { sprites = new[] { _first } };
            firstNode.next = secondNode;
            secondNode.next = firstNode;
            asset.managed = firstNode;
            AssetDatabase.CreateAsset(asset, path);
            TrackAssetPath(path);
            Assert.IsTrue(ScopedAssetSave.TrySave(asset, out string error), error);
            byte[] original = File.ReadAllBytes(path);
            Undo.IncrementCurrentGroup();

            SpriteReferenceReplacementResult preview = ReplaceFirst(false, path);

            Assert.AreEqual(1, preview.ModifiedAssets);
            Assert.AreEqual(7, preview.MatchedReferences);
            Assert.IsFalse(EditorUtility.IsDirty(asset));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));

            SpriteReferenceReplacementResult applied = ReplaceFirst(true, path);

            Assert.AreEqual(1, applied.ModifiedAssets);
            Assert.AreEqual(7, applied.MatchedReferences);
            AssertOnlySecondIsSaved(path);
            Assert.IsTrue(
                asset.list[0] == _second && asset.list[1] == null && asset.list[3] == _second
            );
            Assert.IsTrue(asset.managed.next.sprites[0] == _second);
            Undo.PerformUndo();
            Assert.IsTrue(asset.list[3] == _first);
            Assert.IsTrue(asset.nested[1].sprites[0] == _first);
            Assert.IsTrue(asset.managed.next.sprites[0] == _first);
            _unrelated.AssertUntouched();
        }

        [Test]
        public void ClipKeyframesAndEventsAreReplacedAndUndone()
        {
            AnimationClip clip = CreateSpriteClip(Root + "/Events.anim", _first);
            EditorCurveBinding binding = AnimationUtility.GetObjectReferenceCurveBindings(clip)[0];
            AnimationUtility.SetObjectReferenceCurve(
                clip,
                binding,
                new[]
                {
                    new ObjectReferenceKeyframe { time = 0f, value = _first },
                    new ObjectReferenceKeyframe { time = 0.25f, value = _second },
                    new ObjectReferenceKeyframe { time = 0.5f, value = _first },
                }
            );
            AnimationUtility.SetObjectReferenceCurve(
                clip,
                EditorCurveBinding.PPtrCurve("Child", binding.type, binding.propertyName),
                new[] { new ObjectReferenceKeyframe { value = _first } }
            );
            AnimationUtility.SetAnimationEvents(
                clip,
                new[]
                {
                    new AnimationEvent { functionName = "Show", objectReferenceParameter = _first },
                }
            );
            EditorUtility.SetDirty(clip);
            Assert.IsTrue(ScopedAssetSave.TrySave(clip, out string error), error);
            string path = AssetDatabase.GetAssetPath(clip);
            byte[] original = File.ReadAllBytes(path);
            Undo.IncrementCurrentGroup();

            Assert.AreEqual(4, ReplaceFirst(false, path).MatchedReferences);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            Assert.AreEqual(4, ReplaceFirst(true, path).MatchedReferences);

            AssertOnlySecondIsSaved(path);
            Assert.IsTrue(
                AnimationUtility.GetAnimationEvents(clip)[0].objectReferenceParameter == _second
            );

            Undo.PerformUndo();
            Assert.IsTrue(
                AnimationUtility.GetObjectReferenceCurve(clip, binding)[0].value == _first
            );
            Assert.IsTrue(
                AnimationUtility.GetAnimationEvents(clip)[0].objectReferenceParameter == _first
            );
        }

        [Test]
        public void SwappedSpritesAreEachReplacedOnce()
        {
            string path = Root + "/Swapped.asset";
            SpriteReferenceTestAsset asset = CreateScriptableObject<SpriteReferenceTestAsset>();
            asset.list.AddRange(new[] { _first, _second });
            AssetDatabase.CreateAsset(asset, path);
            TrackAssetPath(path);

            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { _first, _second }, { _second, _first } },
                new[] { path, path },
                applyChanges: true
            );

            CollectionAssert.IsEmpty(result.Errors);
            Assert.AreEqual(1, result.ModifiedAssets);
            Assert.AreEqual(2, result.MatchedReferences);
            Assert.IsTrue(asset.list[0] == _second && asset.list[1] == _first);
        }

        [Test]
        public void MeshAndTextureSubAssetsAreLeftAlone()
        {
            string path = Root + "/Container.asset";
            SpriteReferenceTestAsset asset = CreateScriptableObject<SpriteReferenceTestAsset>();
            asset.list.Add(_first);
            Mesh mesh = Track(new Mesh { name = "Mesh", vertices = new Vector3[20000] });
            Texture2D texture = Track(new Texture2D(8, 8) { name = "Texture" });
            AssetDatabase.CreateAsset(asset, path);
            TrackAssetPath(path);
            AssetDatabase.AddObjectToAsset(mesh, asset);
            AssetDatabase.AddObjectToAsset(texture, asset);
            Assert.IsTrue(ScopedAssetSave.TrySave(asset, out string error), error);

            SpriteReferenceReplacementResult result = ReplaceFirst(true, path);

            Assert.AreEqual(1, result.MatchedReferences);
            AssertOnlySecondIsSaved(path);
            Assert.AreEqual(20000, AssetDatabase.LoadAssetAtPath<Mesh>(path).vertexCount);
            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<Texture2D>(path) != null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedAssetIsReportedAndOthersAreSaved(bool notEditable)
        {
            string failedPath = Root + "/Failed.asset";
            string savedPath = Root + "/Saved.asset";
            foreach (string path in new[] { failedPath, savedPath })
            {
                CreateDirectAsset(path);
            }
            byte[] original = File.ReadAllBytes(failedPath);
            if (notEditable)
            {
                AssetDatabase.LoadMainAssetAtPath(failedPath).hideFlags = HideFlags.NotEditable;
            }
            else
            {
                SetReadOnly(failedPath, true);
            }

            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { _first, _second } },
                new[] { failedPath, savedPath },
                applyChanges: true
            );

            Assert.AreEqual(1, result.Errors.Count, string.Join("\n", result.Errors));
            StringAssert.Contains(notEditable ? "not editable" : "read-only", result.Errors[0]);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(failedPath));
            AssertOnlySecondIsSaved(savedPath);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChangeHandledByAnotherToolIsReportedOnlyWhenLost(bool lost)
        {
            string path = Root + "/Handled.asset";
            SpriteReferenceTestAsset asset = CreateDirectAsset(path);
            Undo.PostprocessModifications handleChange = modifications =>
            {
                if (lost)
                {
                    asset.direct = _first;
                    EditorUtility.ClearDirty(asset);
                }
                else
                {
                    ScopedAssetSave.SaveOrWarn(asset);
                }
                return modifications;
            };

            SpriteReferenceReplacementResult result;
            Undo.postprocessModifications += handleChange;
            try
            {
                result = SpriteSheetReferenceReplacementAPI.Run(
                    new Dictionary<Sprite, Sprite> { { _first, _second } },
                    new[] { path },
                    applyChanges: true
                );
            }
            finally
            {
                Undo.postprocessModifications -= handleChange;
            }

            Assert.AreEqual(lost ? 1 : 0, result.Errors.Count, string.Join("\n", result.Errors));
            string saved = File.ReadAllText(path);
            Assert.AreEqual(lost, saved.Contains(AssetDatabase.AssetPathToGUID(FirstPath)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StoppingTheScanChangesNothing(bool callbackThrows)
        {
            string scannedPath = Root + "/Scanned.asset";
            string otherPath = Root + "/Other.asset";
            SpriteReferenceTestAsset scanned = CreateDirectAsset(scannedPath);
            CreateDirectAsset(otherPath);
            byte[] original = File.ReadAllBytes(scannedPath);

            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { _first, _second } },
                new[] { scannedPath, otherPath },
                applyChanges: true,
                cancelRequested: (index, _) =>
                {
                    if (index == 1 && callbackThrows)
                    {
                        throw new System.InvalidOperationException("stop");
                    }
                    return index == 1;
                }
            );

            Assert.AreEqual(!callbackThrows, result.Canceled);
            Assert.AreEqual(callbackThrows ? 1 : 0, result.Errors.Count);
            Assert.AreEqual(0, result.ModifiedAssets);
            Assert.IsTrue(scanned.direct == _first);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(scannedPath));
        }

        [Test]
        public void AssetDeletedAfterItsScanIsReported()
        {
            string deletedPath = Root + "/Deleted.asset";
            string savedPath = Root + "/Saved.asset";
            CreateDirectAsset(deletedPath);
            CreateDirectAsset(savedPath);

            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { _first, _second } },
                new[] { deletedPath, savedPath },
                applyChanges: true,
                cancelRequested: (index, _) => index == 1 && !AssetDatabase.DeleteAsset(deletedPath)
            );

            Assert.AreEqual(1, result.Errors.Count, string.Join("\n", result.Errors));
            StringAssert.Contains(deletedPath, result.Errors[0]);
            Assert.AreEqual(1, result.ModifiedAssets);
            AssertOnlySecondIsSaved(savedPath);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClipWithMissingReferenceIsReportedAndNotChanged(bool missingInEvent)
        {
            string deletedPath = Root + "/Deleted.png";
            Sprite deleted = CreateSprite(deletedPath);
            string deletedGuid = AssetDatabase.AssetPathToGUID(deletedPath);
            AnimationClip clip = CreateSpriteClip(Root + "/Missing.anim", _first);
            if (missingInEvent)
            {
                AnimationEvent missing = new()
                {
                    functionName = "Show",
                    objectReferenceParameter = deleted,
                };
                AnimationUtility.SetAnimationEvents(clip, new[] { missing });
            }
            else
            {
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    AnimationUtility.GetObjectReferenceCurveBindings(clip)[0],
                    new[]
                    {
                        new ObjectReferenceKeyframe { time = 0f, value = _first },
                        new ObjectReferenceKeyframe { time = 0.25f, value = deleted },
                    }
                );
            }
            EditorUtility.SetDirty(clip);
            Assert.IsTrue(ScopedAssetSave.TrySave(clip, out string error), error);
            string path = AssetDatabase.GetAssetPath(clip);
            byte[] original = File.ReadAllBytes(path);
            StringAssert.Contains(deletedGuid, File.ReadAllText(path));
            Assert.IsTrue(AssetDatabase.DeleteAsset(deletedPath));

            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { _first, _second } },
                new[] { path },
                applyChanges: true
            );

            Assert.AreEqual(1, result.Errors.Count, string.Join("\n", result.Errors));
            StringAssert.Contains("missing reference", result.Errors[0]);
            Assert.AreEqual(0, result.MatchedReferences);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            Assert.IsFalse(EditorUtility.IsDirty(clip));
        }

        [Test]
        public void MissingManagedTypeKeepsItsDataAndIsReported()
        {
            string path = Root + "/MissingType.asset";
            SpriteReferenceTestAsset asset = CreateScriptableObject<SpriteReferenceTestAsset>();
            asset.direct = _first;
            asset.managed = new SpriteReferenceTestNode { sprites = new[] { _first } };
            AssetDatabase.CreateAsset(asset, path);
            TrackAssetPath(path);
            Assert.IsTrue(ScopedAssetSave.TrySave(asset, out string error), error);

            RunWithRemovedType(() =>
            {
                ReplaceInFile(
                    path,
                    "class: " + nameof(SpriteReferenceTestNode),
                    "class: " + RemovedTypeName
                );
                SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                    new Dictionary<Sprite, Sprite> { { _first, _second } },
                    new[] { path },
                    applyChanges: true
                );

                Assert.AreEqual(1, result.MatchedReferences);
                Assert.AreEqual(1, result.Errors.Count, string.Join("\n", result.Errors));
                StringAssert.Contains($"'{path}' still refers to", result.Errors[0]);
            });

            string saved = File.ReadAllText(path);
            StringAssert.Contains("class: " + RemovedTypeName, saved);
            StringAssert.Contains(AssetDatabase.AssetPathToGUID(FirstPath), saved);
            StringAssert.Contains(AssetDatabase.AssetPathToGUID(SecondPath), saved);
        }

        [Test]
        public void OtherObjectInTheSameImageIsNotReported()
        {
            string path = Root + "/Texture.mat";
            Material material = Track(new Material(Shader.Find("Sprites/Default")));
            material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(FirstPath);
            AssetDatabase.CreateAsset(material, path);
            TrackAssetPath(path);
            Assert.IsTrue(ScopedAssetSave.TrySave(material, out string error), error);
            StringAssert.Contains(AssetDatabase.AssetPathToGUID(FirstPath), File.ReadAllText(path));

            Assert.AreEqual(0, ReplaceFirst(true, path).MatchedReferences);
        }

        [Test]
        public void ScenesAreCountedAndSkipped()
        {
            string path = Root + "/Direct.asset";
            CreateDirectAsset(path);

            SpriteReferenceReplacementResult result = ReplaceFirst(
                true,
                Root + "/First.unity",
                path,
                Root + "/First.unity",
                Root + "/Second.UNITY",
                "Packages/Third.unity"
            );

            Assert.AreEqual(2, result.SkippedScenes);
            Assert.AreEqual(1, result.ModifiedAssets);
            AssertOnlySecondIsSaved(path);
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

        [Test]
        public void ClipThatCannotBeReplacedIsReportedAndKept()
        {
            CreateCopierClips(8f, 12f, out _);
            byte[] saved = File.ReadAllBytes(CopierDestinationPath);
            string blocker = Path.GetFullPath(
                CopierDestinationPath + DurableFile.TemporarySuffix + DurableFile.OwnershipSuffix
            );
            _ = Directory.CreateDirectory(blocker);
            try
            {
                AnimationCopierAPI.Result result = RunCopier(
                    AnimationCopierAPI.Operation.CopyChanged
                );

                Assert.IsFalse(result.Succeeded);
                Assert.AreEqual(1, result.FailedCount);
                StringAssert.Contains(
                    "Could not replace the destination clip",
                    string.Join("\n", result.Diagnostics)
                );
                CollectionAssert.AreEqual(saved, File.ReadAllBytes(CopierDestinationPath));
            }
            finally
            {
                Directory.Delete(blocker);
            }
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

        private SpriteReferenceTestAsset CreateDirectAsset(string path)
        {
            SpriteReferenceTestAsset asset = CreateScriptableObject<SpriteReferenceTestAsset>();
            asset.direct = _first;
            AssetDatabase.CreateAsset(asset, path);
            TrackAssetPath(path);
            Assert.IsTrue(ScopedAssetSave.TrySave(asset, out string error), error);
            return asset;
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

        private SpriteReferenceReplacementResult ReplaceFirst(
            bool applyChanges,
            params string[] paths
        )
        {
            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { _first, _second } },
                paths,
                applyChanges
            );
            CollectionAssert.IsEmpty(result.Errors);
            return result;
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
    }
#endif
}
