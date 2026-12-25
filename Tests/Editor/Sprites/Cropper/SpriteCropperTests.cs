// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System.Collections.Generic;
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

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class SpriteCropperTests : CommonTestBase
    {
        private const string Root = "Assets/Temp/SpriteCropperTests";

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
        public void FailedPngEncodingPreservesExistingOutput()
        {
            string outputPath = RelToFull(Path.Combine(Root, "encoded.png"));
            byte[] originalBytes = { 1, 2, 3 };
            try
            {
                File.WriteAllBytes(outputPath, originalBytes);

                Assert.That(
                    SpriteCropperAPI.TryWriteCroppedPng(
                        outputPath,
                        null,
                        out System.Exception nullError
                    ),
                    Is.False
                );
                Assert.That(nullError, Is.TypeOf<InvalidDataException>());
                CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(outputPath));

                Assert.That(
                    SpriteCropperAPI.TryWriteCroppedPng(
                        outputPath,
                        System.Array.Empty<byte>(),
                        out System.Exception emptyError
                    ),
                    Is.False
                );
                Assert.That(emptyError, Is.TypeOf<InvalidDataException>());
                CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(outputPath));
            }
            finally
            {
                File.Delete(outputPath);
            }
        }

        [Test]
        public void CropsTransparentMarginsAndPreservesPivot()
        {
            string src = Path.Combine(Root, "src.png").SanitizePath();

            CreatePngWithOpaqueRect(src, 16, 16, 3, 3, 10, 10, Color.white);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureImporter imp = AssetImporter.GetAtPath(src) as TextureImporter;
            Assert.IsTrue(imp != null);
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.spritePivot = new Vector2(0.5f, 0.5f);
            imp.isReadable = true;
            imp.SaveAndReimport();

            List<string> directPaths = new();
            List<string> multiSpritePaths = new();
            string alternateFolder =
                "aSsets\\" + Root.Substring("Assets/".Length).Replace('/', '\\') + "\\";
            Assert.IsTrue(
                SpriteCropperAPI.TryFind(
                    new[] { alternateFolder },
                    "src",
                    directPaths,
                    multiSpritePaths,
                    out string discoveryError
                ),
                discoveryError
            );
            CollectionAssert.Contains(directPaths, src);
            Assert.IsEmpty(multiSpritePaths);

            string fullPath = RelToFull(src);
            byte[] originalBytes = File.ReadAllBytes(fullPath);
            string ownershipPath =
                fullPath + DurableFile.TemporarySuffix + DurableFile.OwnershipSuffix;
            Directory.CreateDirectory(ownershipPath);
            try
            {
                SpriteCropperAPI.CropResult failedResult = SpriteCropperAPI.Crop(
                    src,
                    new SpriteCropperAPI.CropOptions { OverwriteOriginals = true }
                );
                Assert.That(
                    failedResult.Status,
                    Is.EqualTo(SpriteCropperAPI.CropStatus.RetryableError)
                );
                CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(fullPath));
            }
            finally
            {
                Directory.Delete(ownershipPath, recursive: true);
            }

            SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                "aSsets\\" + src.Substring("Assets/".Length).Replace('/', '\\'),
                new SpriteCropperAPI.CropOptions { OverwriteOriginals = true }
            );
            Assert.That(
                result.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                result.Error
            );
            Assert.That(result.OutputPath, Is.EqualTo(src));

            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(src);
            Assert.IsTrue(tex != null);
            Assert.That(tex.width, Is.EqualTo(10));
            Assert.That(tex.height, Is.EqualTo(10));

            imp = AssetImporter.GetAtPath(src) as TextureImporter;
            Assert.IsTrue(imp != null);
            Assert.That(imp.spriteImportMode, Is.EqualTo(SpriteImportMode.Single));
            Vector2 pivot = imp.spritePivot;
            Assert.That(pivot.x, Is.InRange(0.49f, 0.51f));
            Assert.That(pivot.y, Is.InRange(0.49f, 0.51f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PaddingPreservesBorderAndOutputResolution(bool hasBorder)
        {
            string path = Path.Combine(Root, hasBorder ? "bordered.png" : "borderless.png")
                .SanitizePath();
            CreatePngWithOpaqueRect(path, 64, 64, 0, 0, 64, 64, Color.white);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.That(importer, Is.Not.Null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.isReadable = true;
            importer.maxTextureSize = 128;
            TextureImporterSettings settings = new();
            importer.ReadTextureSettings(settings);
            settings.spriteBorder = hasBorder ? new Vector4(4, 5, 6, 7) : Vector4.zero;
            importer.SetTextureSettings(settings);
            TextureImporterPlatformSettings platform = importer.GetDefaultPlatformTextureSettings();
            platform.maxTextureSize = 128;
            importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();

            SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions
                {
                    LeftPadding = 64,
                    RightPadding = 64,
                    TopPadding = 64,
                    BottomPadding = 64,
                    OverwriteOriginals = true,
                }
            );
            Assert.That(
                result.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                result.Error
            );

            importer = AssetImporter.GetAtPath(path) as TextureImporter;
            importer.ReadTextureSettings(settings);
            Assert.That(
                settings.spriteBorder,
                Is.EqualTo(hasBorder ? new Vector4(68, 69, 70, 71) : Vector4.zero)
            );
            Assert.That(importer.maxTextureSize, Is.GreaterThanOrEqualTo(192));
            Assert.That(
                importer.GetDefaultPlatformTextureSettings().maxTextureSize,
                Is.GreaterThanOrEqualTo(192)
            );
            Texture2D output = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.That(output.width, Is.EqualTo(192));
            Assert.That(output.height, Is.EqualTo(192));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CropsTheFileWhenTheImportIsSmallerAndCompressed(bool overwrite)
        {
            const int Size = 64;
            const int Margin = 8;
            const int Cropped = Size - Margin * 2;
            const int ImportLimit = 32;
            string name = $"limited{overwrite}.png";
            string path = Path.Combine(Root, name).SanitizePath();
            Color32[] source = WritePattern(path, Size, Margin, false);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.maxTextureSize = ImportLimit;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.isReadable = true;
            importer.SaveAndReimport();
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.That(imported.width, Is.EqualTo(ImportLimit));

            SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions { OverwriteOriginals = overwrite }
            );

            Assert.That(
                result.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                result.Error
            );
            TrackAssetPath(result.OutputPath);
            Texture2D output = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            Assert.IsTrue(output.LoadImage(File.ReadAllBytes(RelToFull(result.OutputPath))));
            Assert.That(output.width, Is.EqualTo(Cropped));
            Assert.That(output.height, Is.EqualTo(Cropped));
            Color32[] actual = output.GetPixels32();
            for (int y = 0; y < Cropped; ++y)
            {
                for (int x = 0; x < Cropped; ++x)
                {
                    Color32 expected = source[((y + Margin) * Size) + x + Margin];
                    if (!actual[(y * Cropped) + x].Equals(expected))
                    {
                        Assert.Fail(
                            $"Pixel ({x}, {y}) is {actual[(y * Cropped) + x]}, but the file had {expected}."
                        );
                    }
                }
            }

            if (overwrite)
            {
                importer = AssetImporter.GetAtPath(path) as TextureImporter;
                Assert.IsTrue(importer != null);
                Assert.That(importer.maxTextureSize, Is.EqualTo(ImportLimit));
            }
        }

        [TestCase(".tga", TextureImporterAlphaSource.FromInput)]
        [TestCase(".png", TextureImporterAlphaSource.None)]
        public void RefusesToOverwriteAFileWithPixelsThatTheImportChanged(
            string extension,
            TextureImporterAlphaSource alphaSource
        )
        {
            string path = Path.Combine(Root, $"changed{extension}").SanitizePath();
            _ = WritePattern(
                path,
                32,
                8,
                string.Equals(extension, ".tga", System.StringComparison.Ordinal)
            );
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.alphaSource = alphaSource;
            importer.isReadable = true;
            importer.SaveAndReimport();
            byte[] originalBytes = File.ReadAllBytes(RelToFull(path));

            SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions { OverwriteOriginals = true }
            );

            Assert.That(result.Status, Is.EqualTo(SpriteCropperAPI.CropStatus.FatalError));
            Assert.That(result.Error, Does.Contain(path).And.Contain("was not overwritten"));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));
        }

        [Test]
        public void WritesToOutputDirectoryWhenNotOverwriting()
        {
            string inputDirectory = Path.Combine(
                    Root,
                    nameof(WritesToOutputDirectoryWhenNotOverwriting)
                )
                .SanitizePath();
            string src = Path.Combine(inputDirectory, "src2.png").SanitizePath();
            string outDir = Path.Combine(inputDirectory, "Out").SanitizePath();
            EnsureFolder(outDir);
            CreatePngWithOpaqueRect(src, 8, 8, 2, 2, 4, 4, Color.green);
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            TextureImporter imp = AssetImporter.GetAtPath(src) as TextureImporter;
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.isReadable = true;
            imp.SaveAndReimport();

            SpriteCropper window = Track(ScriptableObject.CreateInstance<SpriteCropper>());
            window._overwriteOriginals = false;
            window._outputDirectory = AssetDatabase.LoadAssetAtPath<Object>(outDir);
            window._inputDirectories = new System.Collections.Generic.List<Object>
            {
                AssetDatabase.LoadAssetAtPath<Object>(inputDirectory),
            };
            window.FindFilesToProcess();
            Assert.That(window._filesToProcess.Count, Is.EqualTo(1));
            window.ProcessFoundSprites();

            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            string dst = Path.Combine(outDir, "Cropped_src2.png").SanitizePath();
            Assert.That(File.Exists(RelToFull(dst)), Is.True, "Cropped output should exist");

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(dst);
            Assert.IsTrue(tex != null);
            Assert.That(tex.width, Is.EqualTo(4));
            Assert.That(tex.height, Is.EqualTo(4));

            Dictionary<Sprite, Sprite> replacements = new();
            string alternateOutputFolder =
                "aSsets\\" + outDir.Substring("Assets/".Length).Replace('/', '\\') + "\\";
            Assert.IsTrue(
                SpriteCropperAPI.TryBuildReplacementMap(
                    new[] { inputDirectory },
                    replacements,
                    out string mappingError,
                    alternateOutputFolder
                ),
                mappingError
            );
            Assert.That(replacements.Count, Is.EqualTo(1));
            Sprite original = AssetDatabase.LoadAssetAtPath<Sprite>(src);
            Sprite cropped = AssetDatabase.LoadAssetAtPath<Sprite>(dst);
            Assert.IsTrue(original != null);
            Assert.IsTrue(cropped != null);
            Assert.IsTrue(replacements.TryGetValue(original, out Sprite mapped));
            Assert.AreSame(cropped, mapped);

            SpriteReferenceReplacementResult overwriteReplacement =
                SpriteCropperAPI.ReplaceReferences(
                    new[] { inputDirectory },
                    applyChanges: true,
                    outputFolder: outDir,
                    overwriteOriginals: true
                );
            Assert.That(overwriteReplacement.ModifiedAssets, Is.Zero);
            Assert.That(overwriteReplacement.MatchedReferences, Is.Zero);
            Assert.That(overwriteReplacement.Errors, Has.Count.EqualTo(1));
        }

        private Color32[] WritePattern(string relPath, int size, int margin, bool targa)
        {
            EnsureFolder(Path.GetDirectoryName(relPath)?.SanitizePath());
            Color32[] pixels = new Color32[size * size];
            for (int y = margin; y < size - margin; ++y)
            {
                for (int x = margin; x < size - margin; ++x)
                {
                    int bits = x + (y * 3);
                    pixels[(y * size) + x] = new Color32(
                        (byte)((bits & 1) * 255),
                        (byte)(((bits >> 1) & 1) * 255),
                        (byte)(((bits >> 2) & 1) * 255),
                        255
                    );
                }
            }

            Texture2D texture = Track(new Texture2D(size, size, TextureFormat.RGBA32, false));
            texture.SetPixels32(pixels);
            texture.Apply();
            File.WriteAllBytes(
                RelToFull(relPath),
                targa ? texture.EncodeToTGA() : texture.EncodeToPNG()
            );
            AssetDatabase.ImportAsset(relPath, ImportAssetOptions.ForceSynchronousImport);
            TrackAssetPath(relPath);
            return pixels;
        }

        private void CreatePngWithOpaqueRect(
            string relPath,
            int w,
            int h,
            int rectX,
            int rectY,
            int rectW,
            int rectH,
            Color color
        )
        {
            string dir = Path.GetDirectoryName(relPath)?.SanitizePath();
            EnsureFolder(dir);
            Texture2D t = Track(
                new Texture2D(w, h, TextureFormat.RGBA32, false) { alphaIsTransparency = true }
            );
            Color[] pix = new Color[w * h];
            for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
            {
                bool inRect = rectX <= x && x < rectX + rectW && rectY <= y && y < rectY + rectH;
                pix[y * w + x] = inRect ? color : new Color(0f, 0f, 0f, 0f);
            }
            t.SetPixels(pix);
            t.Apply();
            File.WriteAllBytes(RelToFull(relPath), t.EncodeToPNG());
        }
    }
#endif
}
