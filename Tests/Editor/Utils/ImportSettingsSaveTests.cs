// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
#if UNITY_EDITOR
    using System;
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
    public sealed class ImportSettingsSaveTests : CommonTestBase
    {
        private const string Root = "Assets/Temp/ImportSettingsSaveTests";
        private const string RefusedPath = Root + "/Refused.png";
        private const string RefusedMetaPath = RefusedPath + ".meta";
        private const string OtherPath = Root + "/Other.png";
        private const string OtherMetaPath = OtherPath + ".meta";

        private static int Apply(string tool, out string error)
        {
            string[] paths = { RefusedPath, OtherPath };
            switch (tool)
            {
                case nameof(FitTextureSizeAPI):
                {
                    FitTextureSizeAPI.Result result = FitTextureSizeAPI.Run(
                        Array.ConvertAll(paths, AssetDatabase.AssetPathToGUID),
                        new FitTextureSizeAPI.Options(),
                        true
                    );
                    Assert.AreEqual(string.IsNullOrWhiteSpace(result.Error), result.Succeeded);
                    error = result.Error;
                    return result.Changed;
                }
                case nameof(SpritePivotAdjusterAPI):
                {
                    SpritePivotAdjusterAPI.Result result = SpritePivotAdjusterAPI.Run(
                        paths,
                        new SpritePivotAdjusterAPI.Options { SkipUnchanged = false },
                        true
                    );
                    error = string.Join("\n", result.Errors);
                    return result.Changed;
                }
                case nameof(SpriteSettingsApplierAPI):
                {
                    List<SpriteSettings> profiles = new()
                    {
                        new SpriteSettings
                        {
                            matchBy = SpriteSettings.MatchMode.Any,
                            applyPixelsPerUnit = true,
                            pixelsPerUnit = 37,
                        },
                    };
                    bool succeeded = SpriteSettingsApplierAPI.TryApplyProfiles(
                        paths,
                        profiles,
                        out int changed,
                        out _,
                        out error
                    );
                    Assert.AreEqual(error == null, succeeded);
                    return changed;
                }
                case nameof(TextureSettingsApplierAPI):
                {
                    TextureSettingsApplierAPI.Config config = new()
                    {
                        applyPlatformMaxTextureSize = true,
                        platformMaxTextureSize = 64,
                    };
                    bool succeeded = TextureSettingsApplierAPI.TryApplyTextureSettings(
                        paths,
                        in config,
                        out int changed,
                        out _,
                        out error
                    );
                    Assert.AreEqual(error == null, succeeded);
                    return changed;
                }
                default:
                {
                    throw new ArgumentOutOfRangeException(nameof(tool), tool, null);
                }
            }
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            AssetEditPermissionProcessor.Reset();
            EnsureFolder(Root);
            CreateReadableSprite(RefusedPath);
            CreateReadableSprite(OtherPath);
        }

        [TearDown]
        public override void TearDown()
        {
            AssetEditPermissionProcessor.Reset();
            if (File.Exists(RefusedMetaPath))
            {
                File.SetAttributes(RefusedMetaPath, FileAttributes.Normal);
            }
            base.TearDown();
            CleanupTrackedFoldersAndAssets();
        }

        [TestCase(nameof(FitTextureSizeAPI), true)]
        [TestCase(nameof(FitTextureSizeAPI), false)]
        [TestCase(nameof(SpritePivotAdjusterAPI), true)]
        [TestCase(nameof(SpritePivotAdjusterAPI), false)]
        [TestCase(nameof(SpriteSettingsApplierAPI), true)]
        [TestCase(nameof(SpriteSettingsApplierAPI), false)]
        [TestCase(nameof(TextureSettingsApplierAPI), true)]
        [TestCase(nameof(TextureSettingsApplierAPI), false)]
        public void MetaFileThatCannotBeWrittenIsReported(string tool, bool readOnly)
        {
            byte[] refusedMeta = File.ReadAllBytes(RefusedMetaPath);
            byte[] otherMeta = File.ReadAllBytes(OtherMetaPath);
            if (readOnly)
            {
                File.SetAttributes(RefusedMetaPath, FileAttributes.ReadOnly);
            }
            else
            {
                AssetEditPermissionProcessor.LockedPath = RefusedMetaPath;
            }

            int changed = Apply(tool, out string error);

            Assert.That(error, Does.Contain(RefusedMetaPath));
            Assert.AreEqual(1, changed);
            CollectionAssert.AreEqual(refusedMeta, File.ReadAllBytes(RefusedMetaPath));
            CollectionAssert.AreNotEqual(otherMeta, File.ReadAllBytes(OtherMetaPath));
            Assert.IsFalse(EditorUtility.IsDirty(AssetImporter.GetAtPath(RefusedPath)));

            File.SetAttributes(RefusedMetaPath, FileAttributes.Normal);
            AssetEditPermissionProcessor.Reset();
            _ = Apply(tool, out error);

            Assert.IsTrue(string.IsNullOrWhiteSpace(error), error);
            CollectionAssert.AreNotEqual(refusedMeta, File.ReadAllBytes(RefusedMetaPath));
        }

        [TestCase(nameof(FitTextureSizeAPI))]
        [TestCase(nameof(SpritePivotAdjusterAPI))]
        [TestCase(nameof(SpriteSettingsApplierAPI))]
        [TestCase(nameof(TextureSettingsApplierAPI))]
        public void SavingInsideAnOpenAssetBatchIsNotAnError(string tool)
        {
            byte[] otherMeta = File.ReadAllBytes(OtherMetaPath);
            using (AssetDatabaseBatchHelper.BeginBatch(refreshOnDispose: false))
            {
                int changed = Apply(tool, out string error);

                Assert.IsTrue(string.IsNullOrWhiteSpace(error), error);
                Assert.AreEqual(2, changed);
                CollectionAssert.AreNotEqual(otherMeta, File.ReadAllBytes(OtherMetaPath));
            }
        }

        [Test]
        public void SavingTheSamePivotAgainIsNotAnError()
        {
            _ = Apply(nameof(SpritePivotAdjusterAPI), out string error);
            Assert.IsTrue(string.IsNullOrWhiteSpace(error), error);

            int changed = Apply(nameof(SpritePivotAdjusterAPI), out error);

            Assert.IsTrue(string.IsNullOrWhiteSpace(error), error);
            Assert.AreEqual(2, changed);
        }

        private void CreateReadableSprite(string path)
        {
            Texture2D texture = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
            Color32[] pixels = new Color32[16 * 16];
            Array.Fill(pixels, new Color32(255, 255, 255, 255));
            texture.SetPixels32(pixels);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            TrackAssetPath(path);
            AssetDatabase.ImportAsset(path);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.isReadable = true;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
        }
    }
#endif
}
