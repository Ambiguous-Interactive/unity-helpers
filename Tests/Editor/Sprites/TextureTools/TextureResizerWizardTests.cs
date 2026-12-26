// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System.Collections;
    using System.IO;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.AssetProcessors;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.AssetProcessors;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class TextureResizerWizardTests : CommonTestBase
    {
        private const string Root = "Assets/Temp/TextureResizerWizardTests";
        private const string OutRoot = "Assets/Temp/TextureResizerWizardTests/Out";

        // A 4x4 RGBA PNG with 16 bits per channel, which Unity's own PNG encoder does not write.
        private const string SixteenBitPng =
            "iVBORw0KGgoAAAANSUhEUgAAAAQAAAAEEAYAAAD5YUI9AAAAPUlEQVR42iXKQREAIAwDQTRgAQuxEAuxUAu4L3Tuk83j1tax0n2MCrpwbSkEOEuAP5g7ASrowh/kEqCCLnws3jnBEeuY1QAAAABJRU5ErkJggg==";

        private const string PackageTexturePath =
            "Packages/com.wallstop-studios.unity-helpers/docs/images/editor-tools/texture-resizer.png";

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

        private static bool DoubleSize(Texture2D texture, string outputFolder, bool dryRun)
        {
            return TextureResizerAPI.TryResizeTextures(
                new[] { texture },
                null,
                1,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                outputFolder,
                dryRun
            );
        }

        private static void ImportWithSlices(string path, params SpriteMetaData[] slices)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
#pragma warning disable CS0618
            importer.spritesheet = slices;
#pragma warning restore CS0618
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
        }

        private static List<string> DescribeSlices(string path)
        {
            List<string> slices = new();
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Sprite sprite)
                {
                    slices.Add($"{sprite.name} {sprite.rect}");
                }
            }
            return slices;
        }

        [SetUp]
        public override void BaseSetUp()
        {
            // Must precede base.BaseSetUp(); AssertCleanAndClearAll documents why it runs first.
            AssetPostprocessorTestHandlers.AssertCleanAndClearAll();
            base.BaseSetUp();
            EnsureFolder(Root);
            EnsureFolder(OutRoot);
        }

        [TearDown]
        public override void TearDown()
        {
            base.TearDown();
            // Loop protection would otherwise trip as cleanup deletes several assets.
            DetectAssetChangeProcessorTestAccess.Reset();
            CleanupTrackedFoldersAndAssets();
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
        public void ResizesTextureAccordingToMultipliers()
        {
            string path = Path.Combine(Root, "tex.png").SanitizePath();
            CreatePng(path, 16, 10, Color.green);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureResizerWizard wizard = Track(
                ScriptableObject.CreateInstance<TextureResizerWizard>()
            );
            wizard.textures = new System.Collections.Generic.List<Texture2D>
            {
                AssetDatabase.LoadAssetAtPath<Texture2D>(path),
            };
            wizard.numResizes = 1;
            wizard.pixelsPerUnit = 1;
            wizard.widthMultiplier = 1f;
            wizard.heightMultiplier = 1f;
            wizard.scalingResizeAlgorithm = TextureResizerWizard.ResizeAlgorithm.Point;
            wizard.OnWizardCreate();

            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.IsTrue(tex != null, "Texture should exist after resize");
            Assert.That(tex.width, Is.EqualTo(32), "Width should double");
            Assert.That(tex.height, Is.EqualTo(20), "Height should double");
        }

        [Test]
        public void WizardIgnoresNonFolderSearchObjectAndResizesSelectedTexture()
        {
            string path = Path.Combine(Root, "non-folder-search.png").SanitizePath();
            CreatePng(path, 8, 4, Color.green);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.IsTrue(texture != null);

            TextureResizerWizard wizard = Track(
                ScriptableObject.CreateInstance<TextureResizerWizard>()
            );
            wizard.textures.Add(texture);
            wizard.textureSourcePaths.Add(texture);
            wizard.numResizes = 1;
            wizard.pixelsPerUnit = 1;
            wizard.widthMultiplier = 1f;
            wizard.heightMultiplier = 1f;
            wizard.scalingResizeAlgorithm = TextureResizerWizard.ResizeAlgorithm.Point;

            wizard.OnWizardCreate();

            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D resized = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.IsTrue(resized != null);
            Assert.That(resized.width, Is.EqualTo(16));
            Assert.That(resized.height, Is.EqualTo(8));
        }

        [Test]
        public void DirectApiDryRunLeavesSourceAndImporterUnchanged()
        {
            string path = Path.Combine(Root, "direct-dry.png").SanitizePath();
            CreatePng(path, 10, 6, Color.white);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(texture != null);
            Assert.IsTrue(importer != null);
            byte[] originalBytes = File.ReadAllBytes(RelToFull(path));
            bool originalReadable = importer.isReadable;
            List<Texture2D> selected = new() { texture };

            bool succeeded = TextureResizerAPI.TryResizeTextures(
                selected,
                null,
                1,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                null,
                true
            );

            Assert.IsTrue(succeeded);
            Assert.That(selected, Has.Count.EqualTo(1));
            Assert.That(selected[0], Is.SameAs(texture));
            Assert.That(texture.width, Is.EqualTo(10));
            Assert.That(texture.height, Is.EqualTo(6));
            Assert.That(importer.isReadable, Is.EqualTo(originalReadable));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));

            succeeded = TextureResizerAPI.TryResizeTextures(
                new InflatedTextureCollection(texture),
                null,
                1,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                null,
                true
            );
            Assert.IsTrue(succeeded);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));
        }

        [Test]
        public void DirectApiFindsFolderTexturesAndWritesToOutputFolder()
        {
            string sourcePath = Path.Combine(Root, "direct-folder", "found.png").SanitizePath();
            CreatePng(sourcePath, 8, 4, Color.red);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(sourcePath));

            bool succeeded = TextureResizerAPI.TryResizeTextures(
                null,
                new[] { " \t", Path.GetDirectoryName(sourcePath).SanitizePath() },
                1,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                OutRoot,
                false
            );

            Assert.IsTrue(succeeded);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D output = AssetDatabase.LoadAssetAtPath<Texture2D>(
                Path.Combine(OutRoot, "found.png").SanitizePath()
            );
            Assert.IsTrue(output != null);
            Assert.That(output.width, Is.EqualTo(16));
            Assert.That(output.height, Is.EqualTo(8));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(sourcePath)));
        }

        [Test]
        public void DirectApiNormalizesWindowsStyleAssetFolderPaths()
        {
            string sourcePath = Path.Combine(Root, "windows-folder", "windows-found.png")
                .SanitizePath();
            CreatePng(sourcePath, 8, 4, Color.red);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(sourcePath));

            bool succeeded = TextureResizerAPI.TryResizeTextures(
                null,
                new[] { Path.GetDirectoryName(sourcePath).Replace('/', '\\') },
                1,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                OutRoot.Replace('/', '\\'),
                false
            );

            Assert.IsTrue(succeeded);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D output = AssetDatabase.LoadAssetAtPath<Texture2D>(
                Path.Combine(OutRoot, "windows-found.png").SanitizePath()
            );
            Assert.IsTrue(output != null);
            Assert.That(output.width, Is.EqualTo(16));
            Assert.That(output.height, Is.EqualTo(8));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(sourcePath)));
        }

        [Test]
        public void DirectApiRejectsInvalidOutputFolderBeforeWriting()
        {
            string sourcePath = Path.Combine(Root, "direct-invalid-output.png").SanitizePath();
            CreatePng(sourcePath, 8, 4, Color.blue);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(sourcePath));
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(sourcePath);

            LogAssert.Expect(LogType.Error, new Regex("The output folder is invalid"));
            bool succeeded = TextureResizerAPI.TryResizeTextures(
                new[] { texture },
                null,
                1,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                Path.Combine(Root, "missing").SanitizePath(),
                false
            );

            Assert.IsFalse(succeeded);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(sourcePath)));

            foreach (string invalidOutput in new[] { string.Empty, " " })
            {
                LogAssert.Expect(LogType.Error, new Regex("The output folder is invalid"));
                succeeded = TextureResizerAPI.TryResizeTextures(
                    new[] { texture },
                    null,
                    1,
                    TextureResizerWizard.ResizeAlgorithm.Point,
                    1,
                    1f,
                    1f,
                    invalidOutput,
                    false
                );
                Assert.IsFalse(succeeded);
                CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(sourcePath)));
            }
        }

        [Test]
        public void DirectApiRejectsInvalidSourceFolderBeforeWriting()
        {
            string sourcePath = Path.Combine(Root, "direct-invalid-source.png").SanitizePath();
            CreatePng(sourcePath, 8, 4, Color.blue);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(sourcePath));
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(sourcePath);

            LogAssert.Expect(LogType.Error, new Regex("The source folder is invalid"));
            bool succeeded = TextureResizerAPI.TryResizeTextures(
                new[] { texture },
                new[] { Path.Combine(Root, "missing").SanitizePath() },
                1,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                null,
                false
            );

            Assert.IsFalse(succeeded);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(sourcePath)));
        }

        [Test]
        public void DirectApiRejectsPackageOverwriteBeforeChangingAssetTextures()
        {
            string sourcePath = Path.Combine(Root, "direct-package-guard.png").SanitizePath();
            CreatePng(sourcePath, 8, 4, Color.green);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(sourcePath));
            Texture2D sourceTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(sourcePath);
            Texture2D packageTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(PackageTexturePath);
            Assert.IsTrue(
                packageTexture != null,
                "Package texture must be imported for this guard test"
            );

            LogAssert.Expect(LogType.Error, new Regex("Cannot overwrite a texture outside Assets"));
            bool succeeded = TextureResizerAPI.TryResizeTextures(
                new[] { sourceTexture, packageTexture },
                null,
                1,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                null,
                false
            );

            Assert.IsFalse(succeeded);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(sourcePath)));
        }

        [Test]
        public void DirectApiCapsVeryLargePassCountDuringDryRun()
        {
            string sourcePath = Path.Combine(Root, "many-passes.png").SanitizePath();
            CreatePng(sourcePath, 2, 2, Color.green);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(sourcePath));
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(sourcePath);

            bool succeeded = TextureResizerAPI.TryResizeTextures(
                new[] { texture },
                null,
                int.MaxValue,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                null,
                true
            );

            Assert.IsTrue(succeeded);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(sourcePath)));
        }

        [Test]
        public void DoesNothingWhenNumResizesIsZero()
        {
            string path = Path.Combine(Root, "nochange.png").SanitizePath();
            CreatePng(path, 12, 7, Color.blue);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            int w0 = AssetDatabase.LoadAssetAtPath<Texture2D>(path).width;
            int h0 = AssetDatabase.LoadAssetAtPath<Texture2D>(path).height;

            TextureResizerWizard wizard = Track(
                ScriptableObject.CreateInstance<TextureResizerWizard>()
            );
            wizard.numResizes = 0;
            wizard.OnWizardCreate();

            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.That(tex.width, Is.EqualTo(w0), "Width should remain unchanged");
            Assert.That(tex.height, Is.EqualTo(h0), "Height should remain unchanged");

            LogAssert.Expect(LogType.Error, new Regex("Resize settings produce an invalid"));
            bool succeeded = TextureResizerAPI.TryResizeTextures(
                new[] { tex },
                null,
                0,
                TextureResizerWizard.ResizeAlgorithm.Point,
                1,
                1f,
                1f,
                "Assets/Temp/TextureResizerWizardTests/MissingOutput",
                true
            );
            Assert.IsFalse(succeeded);
        }

        [Test]
        public void DryRunLeavesLoadedTextureAndFileUnchanged()
        {
            string path = Path.Combine(Root, "dry.png").SanitizePath();
            CreatePng(path, 10, 6, Color.white);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.isReadable = true;
            importer.SaveAndReimport();
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            byte[] originalBytes = File.ReadAllBytes(RelToFull(path));

            TextureResizerWizard wizard = Track(
                ScriptableObject.CreateInstance<TextureResizerWizard>()
            );
            wizard.textures = new System.Collections.Generic.List<Texture2D> { texture };
            wizard.numResizes = 1;
            wizard.pixelsPerUnit = 1;
            wizard.widthMultiplier = 1f;
            wizard.heightMultiplier = 1f;
            wizard.dryRun = true;
            wizard.scalingResizeAlgorithm = TextureResizerWizard.ResizeAlgorithm.Point;
            wizard.OnWizardCreate();

            Assert.That(texture.width, Is.EqualTo(10));
            Assert.That(texture.height, Is.EqualTo(6));
            Assert.That(texture.GetPixel(0, 0), Is.EqualTo(Color.white));
            Assert.IsTrue(importer.isReadable);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));

            importer.isReadable = false;
            importer.SaveAndReimport();
            Texture2D nonReadableTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            wizard.textures[0] = nonReadableTexture;
            wizard.OnWizardCreate();

            Assert.IsFalse(importer.isReadable);
            Assert.That(nonReadableTexture.width, Is.EqualTo(10));
            Assert.That(nonReadableTexture.height, Is.EqualTo(6));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));
        }

        [Test]
        public void WritesToOutputFolderLeavingOriginalUnchanged()
        {
            string path = Path.Combine(Root, "out.png").SanitizePath();
            CreatePng(path, 8, 4, Color.black);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureResizerWizard wizard = Track(
                ScriptableObject.CreateInstance<TextureResizerWizard>()
            );
            wizard.textures = new System.Collections.Generic.List<Texture2D>
            {
                AssetDatabase.LoadAssetAtPath<Texture2D>(path),
            };
            wizard.numResizes = 1;
            wizard.pixelsPerUnit = 1;
            wizard.widthMultiplier = 1f;
            wizard.heightMultiplier = 1f;
            wizard.scalingResizeAlgorithm = TextureResizerWizard.ResizeAlgorithm.Point;
            DefaultAsset outAsset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(OutRoot);
            Assert.IsTrue(outAsset != null, "Output folder asset missing");
            wizard.outputFolder = outAsset;
            wizard.OnWizardCreate();

            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D orig = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.That(orig.width, Is.EqualTo(8));
            Assert.That(orig.height, Is.EqualTo(4));

            string outPath = Path.Combine(OutRoot, "out.png").SanitizePath();
            Texture2D outTex = AssetDatabase.LoadAssetAtPath<Texture2D>(outPath);
            Assert.IsTrue(outTex != null, "Expected resized texture in output folder");
            Assert.That(outTex.width, Is.EqualTo(16));
            Assert.That(outTex.height, Is.EqualTo(8));

            string collidingPath = Path.Combine(Root, "nested", "out.png").SanitizePath();
            CreatePng(collidingPath, 12, 6, Color.blue);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(path));
            byte[] collidingBytes = File.ReadAllBytes(RelToFull(collidingPath));
            byte[] outputBytes = File.ReadAllBytes(RelToFull(outPath));
            wizard.textures = new System.Collections.Generic.List<Texture2D>
            {
                AssetDatabase.LoadAssetAtPath<Texture2D>(path),
                AssetDatabase.LoadAssetAtPath<Texture2D>(collidingPath),
            };
            LogAssert.Expect(
                LogType.Error,
                new Regex("Multiple textures would write to the same output")
            );
            wizard.OnWizardCreate();

            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));
            CollectionAssert.AreEqual(collidingBytes, File.ReadAllBytes(RelToFull(collidingPath)));
            CollectionAssert.AreEqual(outputBytes, File.ReadAllBytes(RelToFull(outPath)));
        }

        [Test]
        public void OutputFolderKeepsAResultOfAnotherSource()
        {
            string source = Path.Combine(Root, "Mine", "Hero.png").SanitizePath();
            string other = Path.Combine(Root, "Other", "Hero.png").SanitizePath();
            string output = Path.Combine(OutRoot, "Hero.png").SanitizePath();
            _ = CreatePatternPng(source, 4, 4, 255);
            _ = CreatePatternPng(other, 4, 4, 0);
            Texture2D sourceTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(source);
            Texture2D otherTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(other);
            Assert.IsTrue(DoubleSize(sourceTexture, OutRoot, false));
            byte[] resized = File.ReadAllBytes(RelToFull(output));

            foreach (bool dryRun in new[] { true, false })
            {
                LogAssert.Expect(
                    LogType.Error,
                    new Regex(
                        $"{Regex.Escape(output)}.*was not overwritten.*{Regex.Escape(source)}"
                    )
                );
                Assert.IsFalse(DoubleSize(otherTexture, OutRoot, dryRun));
            }

            CollectionAssert.AreEqual(resized, File.ReadAllBytes(RelToFull(output)));
        }

        [Test]
        public void OutputFolderReplacesAFileWithoutASourceWithAWarning()
        {
            string path = Path.Combine(Root, "older.png").SanitizePath();
            string output = Path.Combine(OutRoot, "older.png").SanitizePath();
            Color32[] source = CreatePatternPng(path, 4, 4, 255);
            CreatePng(output, 6, 6, Color.red);
            AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceSynchronousImport);
            string guid = AssetDatabase.AssetPathToGUID(output);
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);

            LogAssert.Expect(
                LogType.Warning,
                new Regex($"{Regex.Escape(output)}.*{Regex.Escape(path)}")
            );
            Assert.IsTrue(DoubleSize(imported, OutRoot, false));
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(output));
            AssertDoubled(output, source, 4, 4);
            Assert.IsTrue(SpriteOutputSource.IsFrom(output, path, out _, out _));
        }

        [Test]
        public void OutputThatIsAlsoAnInputIsNotReplaced()
        {
            string path = Path.Combine(Root, "both.png").SanitizePath();
            string output = Path.Combine(OutRoot, "both.png").SanitizePath();
            _ = CreatePatternPng(path, 4, 4, 255);
            _ = CreatePatternPng(output, 4, 4, 0);
            byte[] original = File.ReadAllBytes(RelToFull(output));

            LogAssert.Expect(
                LogType.Error,
                new Regex("Multiple textures would write to the same output")
            );
            Assert.IsFalse(
                TextureResizerAPI.TryResizeTextures(
                    new[]
                    {
                        AssetDatabase.LoadAssetAtPath<Texture2D>(path),
                        AssetDatabase.LoadAssetAtPath<Texture2D>(output),
                    },
                    null,
                    1,
                    TextureResizerWizard.ResizeAlgorithm.Point,
                    1,
                    1f,
                    1f,
                    OutRoot,
                    false
                )
            );
            CollectionAssert.AreEqual(original, File.ReadAllBytes(RelToFull(output)));
        }

        [Test]
        public void OutputFolderReplacesAnEarlierOutputOfTheSameSource()
        {
            string path = Path.Combine(Root, "again.png").SanitizePath();
            string output = Path.Combine(OutRoot, "again.png").SanitizePath();
            _ = CreatePatternPng(path, 4, 4, 255);
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.IsTrue(DoubleSize(imported, OutRoot, false));

            Color32[] changed = CreatePatternPng(path, 4, 4, 0, 3);
            imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.IsTrue(DoubleSize(imported, OutRoot, false));

            AssertDoubled(output, changed, 4, 4);
        }

        [Test]
        public void MultipleModeWithoutSlicesIsResizedInPlace()
        {
            string path = Path.Combine(Root, "unsliced.png").SanitizePath();
            Color32[] source = CreatePatternPng(path, 4, 4, 255);
            ImportWithSlices(path);

            Assert.IsTrue(DoubleSize(AssetDatabase.LoadAssetAtPath<Texture2D>(path), null, false));

            AssertDoubled(path, source, 4, 4);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SpriteOfTheWholeImageIsResizedWithTheImage(bool sliced)
        {
            string path = Path.Combine(Root, $"whole{sliced}.png").SanitizePath();
            Color32[] source = CreatePatternPng(path, 4, 6, 255);
            if (sliced)
            {
                ImportWithSlices(
                    path,
                    new SpriteMetaData { name = "Whole", rect = new Rect(0, 0, 4, 6) }
                );
            }

            Assert.IsTrue(DoubleSize(AssetDatabase.LoadAssetAtPath<Texture2D>(path), null, false));

            AssertDoubled(path, source, 4, 6);
            List<string> sprites = DescribeSlices(path);
            string wholeImage = new Rect(0, 0, 8, 12).ToString();
            foreach (string sprite in sprites)
            {
                StringAssert.EndsWith(wholeImage, sprite);
            }
            if (sliced)
            {
                // Editors differ in whether they make a sprite for a file that nobody sliced.
                CollectionAssert.AreEqual(new[] { $"Whole {wholeImage}" }, sprites);
            }
        }

        [Test]
        public void OneSliceOfAPartOfTheImageIsKept()
        {
            string path = Path.Combine(Root, "part.png").SanitizePath();
            _ = CreatePatternPng(path, 4, 4, 255);
            ImportWithSlices(
                path,
                new SpriteMetaData { name = "Part", rect = new Rect(0, 0, 4, 3) }
            );
            byte[] sliced = File.ReadAllBytes(RelToFull(path));

            LogAssert.Expect(
                LogType.Error,
                new Regex($"{Regex.Escape(path)}.*was not overwritten.*slices")
            );
            Assert.IsFalse(DoubleSize(AssetDatabase.LoadAssetAtPath<Texture2D>(path), null, false));
            CollectionAssert.AreEqual(sliced, File.ReadAllBytes(RelToFull(path)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SlicedFileIsNotOverwrittenWithAnotherSize(bool inPlace)
        {
            string path = Path.Combine(Root, $"sheet{inPlace}.png").SanitizePath();
            string output = inPlace
                ? path
                : Path.Combine(OutRoot, $"sheet{inPlace}.png").SanitizePath();
            Color32[] source = CreatePatternPng(path, 4, 4, 255);
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!inPlace)
            {
                Assert.IsTrue(DoubleSize(imported, OutRoot, false));
            }
            ImportWithSlices(
                output,
                new SpriteMetaData { name = "Left", rect = new Rect(0, 0, 2, 4) },
                new SpriteMetaData { name = "Right", rect = new Rect(2, 0, 2, 4) }
            );
            byte[] sliced = File.ReadAllBytes(RelToFull(output));
            imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);

            if (!inPlace)
            {
                // The same size again keeps every slice in its place.
                List<string> slices = DescribeSlices(output);
                Assert.That(slices, Has.Count.EqualTo(2));
                Assert.IsTrue(DoubleSize(imported, OutRoot, false));
                CollectionAssert.AreEqual(sliced, File.ReadAllBytes(RelToFull(output)));
                CollectionAssert.AreEquivalent(slices, DescribeSlices(output));
            }

            foreach (bool dryRun in new[] { true, false })
            {
                LogAssert.Expect(
                    LogType.Error,
                    new Regex($"{Regex.Escape(output)}.*was not overwritten.*slices")
                );
                Assert.IsFalse(
                    TextureResizerAPI.TryResizeTextures(
                        new[] { imported },
                        null,
                        2,
                        TextureResizerWizard.ResizeAlgorithm.Point,
                        1,
                        1f,
                        1f,
                        inPlace ? null : OutRoot,
                        dryRun
                    )
                );
            }
            CollectionAssert.AreEqual(sliced, File.ReadAllBytes(RelToFull(output)));

            if (inPlace)
            {
                // A new file has no slices that could be wrong.
                Assert.IsTrue(DoubleSize(imported, OutRoot, false));
                AssertDoubled(
                    Path.Combine(OutRoot, $"sheet{inPlace}.png").SanitizePath(),
                    source,
                    4,
                    4
                );
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ResizesTheFileWhenTheImportIsSmallerAndCompressed(bool inPlace)
        {
            const int Width = 64;
            const int Height = 32;
            string name = $"limited{inPlace}";
            string path = Path.Combine(Root, $"{name}.png").SanitizePath();
            Color32[] source = CreatePatternPng(path, Width, Height, 255);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.maxTextureSize = Height;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.isReadable = false;
            importer.SaveAndReimport();
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.That(imported.width, Is.EqualTo(Height), "The import must be the smaller one.");

            LogAssert.Expect(LogType.Log, new Regex($"Would resize {name} to \\[128x64\\]"));
            Assert.IsTrue(DoubleSize(imported, inPlace ? null : OutRoot, true));
            Assert.IsTrue(DoubleSize(imported, inPlace ? null : OutRoot, false));

            string output = inPlace ? path : Path.Combine(OutRoot, $"{name}.png").SanitizePath();
            AssertDoubled(output, source, Width, Height);
            importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            Assert.That(importer.maxTextureSize, Is.EqualTo(Height));
            Assert.IsFalse(importer.isReadable);
        }

        [Test]
        public void ResizesInPlaceWithoutLosingAlphaThatTheImportIgnores()
        {
            string path = Path.Combine(Root, "ignored-alpha.png").SanitizePath();
            Color32[] source = CreatePatternPng(path, 8, 8, 0);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();

            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.IsTrue(DoubleSize(imported, null, false));

            AssertDoubled(path, source, 8, 8);
        }

        [Test]
        public void SixteenBitPngIsOnlyResizedIntoAnOutputFolder()
        {
            string path = Path.Combine(Root, "deep.png").SanitizePath();
            byte[] originalBytes = System.Convert.FromBase64String(SixteenBitPng);
            File.WriteAllBytes(RelToFull(path), originalBytes);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TrackAssetPath(path);
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.IsTrue(imported != null);
            Regex refused = new($"{Regex.Escape(path)}.*was not overwritten.*16 bits");

            LogAssert.Expect(LogType.Error, refused);
            Assert.IsFalse(DoubleSize(imported, null, true));
            LogAssert.Expect(LogType.Error, refused);
            Assert.IsFalse(DoubleSize(imported, null, false));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));

            LogAssert.Expect(LogType.Warning, new Regex($"{Regex.Escape(path)}.*16 bits"));
            Assert.IsTrue(DoubleSize(imported, OutRoot, false));
            string output = Path.Combine(OutRoot, "deep.png").SanitizePath();
            Assert.IsTrue(File.Exists(RelToFull(output)));
            TrackAssetPath(output);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResizesInPlaceAndKeepsTheGammaOfTheFile(bool legacyDecoding)
        {
            const int HeaderEnd = 33;
            byte[] gamma =
            {
                0x00,
                0x00,
                0x00,
                0x04,
                0x67,
                0x41,
                0x4D,
                0x41,
                0x00,
                0x01,
                0x86,
                0xA0,
                0x31,
                0xE8,
                0x96,
                0x5F,
            };
            string path = Path.Combine(Root, $"gamma{legacyDecoding}.png").SanitizePath();
            // Black and white look the same with any gamma, so this needs the values between them.
            Color32[] source = CreatePatternPng(path, 8, 8, 255, 3);
            List<byte> withGamma = new(File.ReadAllBytes(RelToFull(path)));
            withGamma.InsertRange(HeaderEnd, gamma);
            File.WriteAllBytes(RelToFull(path), withGamma.ToArray());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            bool previousDecoding = ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior;
            try
            {
                ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior = legacyDecoding;
                Assert.IsTrue(DoubleSize(imported, null, false));
                Assert.AreEqual(
                    legacyDecoding,
                    ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior
                );
            }
            finally
            {
                ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior = previousDecoding;
            }

            byte[] resized = File.ReadAllBytes(RelToFull(path));
            CollectionAssert.AreEqual(
                gamma,
                new System.ArraySegment<byte>(resized, HeaderEnd, gamma.Length)
            );
            AssertDoubled(path, source, 8, 8);
        }

        [Test]
        public void MultiplePassesAccumulateSize()
        {
            string path = Path.Combine(Root, "multi.png").SanitizePath();
            CreatePng(path, 16, 10, Color.gray);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureResizerWizard wizard = Track(
                ScriptableObject.CreateInstance<TextureResizerWizard>()
            );
            wizard.textures = new System.Collections.Generic.List<Texture2D>
            {
                AssetDatabase.LoadAssetAtPath<Texture2D>(path),
            };
            wizard.numResizes = 2;
            wizard.pixelsPerUnit = 1;
            wizard.widthMultiplier = 1f;
            wizard.heightMultiplier = 1f;
            wizard.scalingResizeAlgorithm = TextureResizerWizard.ResizeAlgorithm.Point;
            wizard.OnWizardCreate();

            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.That(tex.width, Is.EqualTo(64));
            Assert.That(tex.height, Is.EqualTo(40));
        }

        [Test]
        public void InvalidSettingsAreRefusedAndReadabilityIsRestoredAfterRun()
        {
            string path = Path.Combine(Root, "restore.png").SanitizePath();
            CreatePng(path, 8, 8, Color.red);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.isReadable = false;
            importer.SaveAndReimport();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(path));

            TextureResizerWizard wizard = Track(
                ScriptableObject.CreateInstance<TextureResizerWizard>()
            );
            wizard.textures = new System.Collections.Generic.List<Texture2D>
            {
                AssetDatabase.LoadAssetAtPath<Texture2D>(path),
            };
            wizard.numResizes = 1;
            wizard.scalingResizeAlgorithm = TextureResizerWizard.ResizeAlgorithm.Point;
            (int pixelsPerUnit, float widthMultiplier, float heightMultiplier)[] invalidSettings =
            {
                (0, 1f, 1f),
                (-1, 1f, 1f),
                (1, 0f, 1f),
                (1, -1f, 1f),
                (1, 1f, 0f),
                (1, 1f, -1f),
                (1, float.NaN, 1f),
                (1, float.PositiveInfinity, 1f),
                (1, float.Epsilon, 1f),
            };
            foreach (
                (
                    int currentPixelsPerUnit,
                    float currentWidthMultiplier,
                    float currentHeightMultiplier
                ) in invalidSettings
            )
            {
                wizard.pixelsPerUnit = currentPixelsPerUnit;
                wizard.widthMultiplier = currentWidthMultiplier;
                wizard.heightMultiplier = currentHeightMultiplier;
                LogAssert.Expect(LogType.Error, new Regex("Resize settings produce an invalid"));
                wizard.OnWizardCreate();
            }

            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));
            Assert.IsFalse(importer.isReadable);

            wizard.pixelsPerUnit = 1000;
            wizard.widthMultiplier = 1000f;
            wizard.heightMultiplier = 1000f;
            wizard.OnWizardCreate();

            AssetDatabaseBatchHelper.RefreshIfNotBatching();
            importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            Assert.IsFalse(importer.isReadable, "Importer readability should be restored");
        }

        private void AssertDoubled(string relPath, Color32[] source, int width, int height)
        {
            Texture2D output = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            bool previousDecoding = ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior;
            try
            {
                ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior = false;
                Assert.IsTrue(output.LoadImage(File.ReadAllBytes(RelToFull(relPath))));
            }
            finally
            {
                ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior = previousDecoding;
            }
            Assert.That(output.width, Is.EqualTo(width * 2));
            Assert.That(output.height, Is.EqualTo(height * 2));
            Color32[] actual = output.GetPixels32();
            for (int y = 0; y < height * 2; ++y)
            {
                for (int x = 0; x < width * 2; ++x)
                {
                    Color32 expected = source[(y / 2 * width) + (x / 2)];
                    if (!actual[(y * width * 2) + x].Equals(expected))
                    {
                        Assert.Fail(
                            $"Pixel ({x}, {y}) is {actual[(y * width * 2) + x]}, but the file had {expected}."
                        );
                    }
                }
            }
        }

        private Color32[] CreatePatternPng(
            string relPath,
            int width,
            int height,
            byte cornerAlpha,
            int maxLevel = 1
        )
        {
            int step = 255 / maxLevel;
            EnsureFolder(Path.GetDirectoryName(relPath).SanitizePath());
            Color32[] pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; ++i)
            {
                int bits = (i % width) + (i / width * 3);
                pixels[i] = new Color32(
                    (byte)((bits & maxLevel) * step),
                    (byte)(((bits >> 1) & maxLevel) * step),
                    (byte)(((bits >> 2) & maxLevel) * step),
                    255
                );
            }
            pixels[0].a = cornerAlpha;

            Texture2D texture = Track(new Texture2D(width, height, TextureFormat.RGBA32, false));
            texture.SetPixels32(pixels);
            texture.Apply();
            File.WriteAllBytes(RelToFull(relPath), texture.EncodeToPNG());
            AssetDatabase.ImportAsset(relPath, ImportAssetOptions.ForceSynchronousImport);
            return pixels;
        }

        private void CreatePng(string relPath, int w, int h, Color c)
        {
            string dir = Path.GetDirectoryName(relPath).SanitizePath();
            EnsureFolder(dir);
            Texture2D t = new(w, h, TextureFormat.RGBA32, false);
            Color[] pix = new Color[w * h];
            for (int i = 0; i < pix.Length; ++i)
            {
                pix[i] = c;
            }

            t.SetPixels(pix);
            t.Apply();
            byte[] data = t.EncodeToPNG();
            File.WriteAllBytes(RelToFull(relPath), data);
        }

        private sealed class InflatedTextureCollection
            : ICollection<Texture2D>,
                IReadOnlyCollection<Texture2D>
        {
            public int Count => 100000;

            public bool IsReadOnly => true;

            private readonly Texture2D _texture;

            public InflatedTextureCollection(Texture2D texture)
            {
                _texture = texture;
            }

            public void Add(Texture2D item)
            {
                throw new System.NotSupportedException();
            }

            public void Clear()
            {
                throw new System.NotSupportedException();
            }

            public bool Contains(Texture2D item)
            {
                return item == _texture;
            }

            public void CopyTo(Texture2D[] array, int arrayIndex)
            {
                throw new System.NotSupportedException();
            }

            public IEnumerator<Texture2D> GetEnumerator()
            {
                yield return _texture;
            }

            public bool Remove(Texture2D item)
            {
                throw new System.NotSupportedException();
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }
    }
#endif
}
