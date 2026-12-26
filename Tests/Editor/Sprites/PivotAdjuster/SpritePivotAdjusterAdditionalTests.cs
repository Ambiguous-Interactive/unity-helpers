// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System.IO;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.AssetProcessors;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.AssetProcessors;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class SpritePivotAdjusterAdditionalTests : CommonTestBase
    {
        private const string Root = "Assets/Temp/SpritePivotAdjusterAdditionalTests";

        private static string RelToFull(string rel)
        {
            return Path.Combine(
                    Application.dataPath.Substring(
                        0,
                        Application.dataPath.Length - "Assets".Length
                    ),
                    rel
                )
                .SanitizePath();
        }

        [SetUp]
        public override void BaseSetUp()
        {
            // Must precede base.BaseSetUp(); AssertCleanAndClearAll documents why it runs first.
            AssetPostprocessorTestHandlers.AssertCleanAndClearAll();
            base.BaseSetUp();
            EnsureFolder(Root);
            SpritePivotAdjuster.SuppressUserPrompts = true;
        }

        [TearDown]
        public override void TearDown()
        {
            base.TearDown();
            // Loop protection would otherwise trip as cleanup deletes several assets.
            DetectAssetChangeProcessorTestAccess.Reset();
            CleanupTrackedFoldersAndAssets();
            SpritePivotAdjuster.SuppressUserPrompts = false;
        }

        public override void CommonOneTimeSetUp()
        {
            base.CommonOneTimeSetUp();
            DeferAssetCleanupToOneTimeTearDown = true;
        }

        [OneTimeTearDown]
        public override void OneTimeTearDown()
        {
            CleanupDeferredAssetsAndFolders();
            base.OneTimeTearDown();
        }

        [Test]
        public void RespectsAlphaCutoffWhenComputingPivot()
        {
            string src = (Root + "/alpha_bias.png").SanitizePath();

            CreateDualAlphaPattern(src, 20, 20);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureImporter imp = AssetImporter.GetAtPath(src) as TextureImporter;
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.isReadable = true;
            imp.spritePivot = new Vector2(0.5f, 0.5f);
            imp.SaveAndReimport();

            SpritePivotAdjusterAPI.Result directResult = SpritePivotAdjusterAPI.Run(
                new[] { "aSsets\\" + src.Substring("Assets/".Length).Replace('/', '\\') },
                new SpritePivotAdjusterAPI.Options
                {
                    AlphaCutoff = 0.1f,
                    SkipUnchanged = false,
                    ForceReimport = true,
                },
                applyChanges: true
            );
            Assert.That(directResult.Changed, Is.EqualTo(1));
            Assert.IsEmpty(directResult.Errors);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            imp = AssetImporter.GetAtPath(src) as TextureImporter;
            Vector2 pivotLow = imp.spritePivot;

            SpritePivotAdjuster window = Track(
                ScriptableObject.CreateInstance<SpritePivotAdjuster>()
            );
            window._directoryPaths = new System.Collections.Generic.List<Object>
            {
                AssetDatabase.LoadAssetAtPath<Object>(Root),
            };
            window._skipUnchanged = false;
            window._alphaCutoff = 0.6f;
            window._forceReimport = true;
            window.FindFilesToProcess();
            window.AdjustPivotsInDirectory(false);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            imp = AssetImporter.GetAtPath(src) as TextureImporter;
            Vector2 pivotHigh = imp.spritePivot;

            Assert.That(pivotLow.x, Is.LessThan(pivotHigh.x));
            Assert.That(pivotLow.y, Is.LessThan(pivotHigh.y));
        }

        [Test]
        public void PivotPresetIsReplacedWhenOnlyTheStoredPivotMatches()
        {
            string src = (Root + "/preset.png").SanitizePath();
            CreateOpaqueLShape(src, 20, 20);
            AssetDatabase.ImportAsset(src, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter imp = AssetImporter.GetAtPath(src) as TextureImporter;
            Assert.IsTrue(imp != null);
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.isReadable = true;
            imp.SaveAndReimport();
            SpritePivotAdjusterAPI.Options options = new() { SkipUnchanged = true };
            Assert.AreEqual(
                1,
                SpritePivotAdjusterAPI.Run(new[] { src }, options, applyChanges: true).Changed
            );

            imp = AssetImporter.GetAtPath(src) as TextureImporter;
            TextureImporterSettings settings = new();
            imp.ReadTextureSettings(settings);
            settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
            imp.SetTextureSettings(settings);
            EditorUtility.SetDirty(imp);
            imp.SaveAndReimport();

            SpritePivotAdjusterAPI.Result result = SpritePivotAdjusterAPI.Run(
                new[] { src },
                options,
                applyChanges: true
            );

            Assert.AreEqual(1, result.Changed);
            Assert.AreEqual(0, result.SkippedUnchanged);
            imp = AssetImporter.GetAtPath(src) as TextureImporter;
            imp.ReadTextureSettings(settings);
            Assert.AreEqual((int)SpriteAlignment.Custom, settings.spriteAlignment);
        }

        [Test]
        public void SkipsWhenTextureNotReadable()
        {
            string src = (Root + "/nonreadable.png").SanitizePath();
            CreateOpaqueLShape(src, 10, 10);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureImporter imp = AssetImporter.GetAtPath(src) as TextureImporter;
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.isReadable = false;
            imp.spritePivot = new Vector2(0.5f, 0.5f);
            imp.SaveAndReimport();

            Vector2 before = imp.spritePivot;

            SpritePivotAdjuster window = Track(
                ScriptableObject.CreateInstance<SpritePivotAdjuster>()
            );
            window._directoryPaths = new System.Collections.Generic.List<Object>
            {
                AssetDatabase.LoadAssetAtPath<Object>(Root),
            };
            window._skipUnchanged = false;
            window._forceReimport = true;
            window.FindFilesToProcess();
            window.AdjustPivotsInDirectory(false);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            imp = AssetImporter.GetAtPath(src) as TextureImporter;
            Vector2 after = imp.spritePivot;
            Assert.That(after, Is.EqualTo(before));
        }

        [Test]
        public void SkipsMultipleSpriteTextures()
        {
            string src = (Root + "/multi.png").SanitizePath();
            CreateOpaqueLShape(src, 12, 12);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureImporter imp = AssetImporter.GetAtPath(src) as TextureImporter;
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Multiple;
            imp.isReadable = true;
            imp.spritePivot = new Vector2(0.3f, 0.7f);
            imp.SaveAndReimport();

            Vector2 before = imp.spritePivot;

            SpritePivotAdjuster window = Track(
                ScriptableObject.CreateInstance<SpritePivotAdjuster>()
            );
            window._directoryPaths = new System.Collections.Generic.List<Object>
            {
                AssetDatabase.LoadAssetAtPath<Object>(Root),
            };
            window._skipUnchanged = false;
            window._forceReimport = true;
            window.FindFilesToProcess();
            window.AdjustPivotsInDirectory(false);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            imp = AssetImporter.GetAtPath(src) as TextureImporter;
            Vector2 after = imp.spritePivot;
            Assert.That(after, Is.EqualTo(before));
        }

        private void CreateDualAlphaPattern(string relPath, int w, int h)
        {
            EnsureFolder(Path.GetDirectoryName(relPath).SanitizePath());
            Texture2D t = new(w, h, TextureFormat.RGBA32, false) { alphaIsTransparency = true };
            Color[] pix = new Color[w * h];
            for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
            {
                bool faint = x < 4 && y < 4;

                bool solid = w - 4 <= x && h - 4 <= y;
                if (solid)
                {
                    pix[y * w + x] = new Color(1, 1, 1, 1);
                }
                else if (faint)
                {
                    pix[y * w + x] = new Color(1, 1, 1, 0.2f);
                }
                else
                {
                    pix[y * w + x] = new Color(0, 0, 0, 0);
                }
            }
            t.SetPixels(pix);
            t.Apply();
            File.WriteAllBytes(RelToFull(relPath), t.EncodeToPNG());
        }

        private void CreateOpaqueLShape(string relPath, int w, int h)
        {
            EnsureFolder(Path.GetDirectoryName(relPath).SanitizePath());
            Texture2D t = new(w, h, TextureFormat.RGBA32, false) { alphaIsTransparency = true };
            Color[] pix = new Color[w * h];
            for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
            {
                bool opaque = (y == 0) || (x == 0);
                pix[y * w + x] = opaque ? Color.white : new Color(0, 0, 0, 0);
            }
            t.SetPixels(pix);
            t.Apply();
            File.WriteAllBytes(RelToFull(relPath), t.EncodeToPNG());
        }
    }
#endif
}
