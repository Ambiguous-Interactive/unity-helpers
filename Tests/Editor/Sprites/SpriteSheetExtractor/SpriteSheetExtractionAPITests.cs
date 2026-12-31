// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Text.Json;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;
    using PivotMode = WallstopStudios.UnityHelpers.Editor.Sprites.PivotMode;

    [TestFixture]
    public sealed class SpriteSheetExtractionAPITests : CommonTestBase
    {
        private string Root { get; set; }
        private string Source => Root + "/source.png";
        private string Output => Root + "/output.png";
        private string Prefab => Root + "/reference.prefab";
        private string SecondPrefab => Root + "/second-reference.prefab";
        private string WindowOutput => Root + "/window_000.png";

        private bool OwnsRoot =>
            !string.IsNullOrWhiteSpace(_rootGuid)
            && AssetDatabase.IsValidFolder(Root)
            && string.Equals(
                AssetDatabase.AssetPathToGUID(Root),
                _rootGuid,
                StringComparison.Ordinal
            )
            // The asset database can still report the old GUID until the next refresh.
            && HasOriginalFolderGuid()
            && File.Exists(_ownershipFile);

        private string _rootGuid;
        private string _ownershipFile;

        private static SpriteSheetExtractor.SpriteSheetEntry SheetEntry(string path, Rect rect)
        {
            return new SpriteSheetExtractor.SpriteSheetEntry
            {
                _assetPath = path,
                _isSelected = true,
                _sprites = new List<SpriteSheetExtractor.SpriteEntryData>
                {
                    new()
                    {
                        _originalName = Path.GetFileNameWithoutExtension(path),
                        _rect = rect,
                        _isSelected = true,
                    },
                },
            };
        }

        /// <summary>Draws one opaque block, half as wide as a cell, in the middle of every cell.</summary>
        private static Color32[] CreateBlocks(int size, int cell)
        {
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; ++y)
            {
                for (int x = 0; x < size; ++x)
                {
                    int cellX = x % cell;
                    int cellY = y % cell;
                    bool isSprite =
                        cell / 4 <= cellX
                        && cellX < cell * 3 / 4
                        && cell / 4 <= cellY
                        && cellY < cell * 3 / 4;
                    pixels[y * size + x] = isSprite ? new Color32(255, 80, 0, 255) : default;
                }
            }
            return pixels;
        }

        private static SpriteSheetExtractionResult ExtractOne(
            string sheet,
            string output,
            Rect rect,
            bool overwrite = false,
            bool dryRun = false
        )
        {
            return SpriteSheetExtractionAPI.Extract(
                new[] { new SpriteSheetExtractionRequest(sheet, output, rect, default, default) },
                overwriteExisting: overwrite,
                dryRun: dryRun
            );
        }

        private static Rect[] FoundRects(SpriteSheetExtractor window)
        {
            Assert.That(window._discoveredSheets, Has.Count.EqualTo(1));
            return window
                ._discoveredSheets[0]
                ._sprites.ConvertAll(sprite => sprite._rect)
                .ToArray();
        }

        private static string ToFullPath(string assetPath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, assetPath);
        }

        private static Dictionary<string, byte[]> SnapshotProjectRootConfigSidecars()
        {
            Dictionary<string, byte[]> result = new(StringComparer.Ordinal);
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            foreach (
                string path in Directory.GetFiles(
                    projectRoot,
                    "*." + SpriteSheetConfig.FileExtension + "*"
                )
            )
            {
                result.Add(path, File.ReadAllBytes(path));
            }
            return result;
        }

        private static void AssertConfigEntryUnchanged(
            SpriteSheetExtractor.SpriteSheetEntry entry,
            string texturePath,
            SpriteSheetConfig config,
            string configJson,
            Dictionary<string, byte[]> sidecars,
            bool expectedLoaded = true
        )
        {
            Assert.That(entry._assetPath, Is.EqualTo(texturePath));
            Assert.That(entry._loadedConfig, Is.SameAs(config));
            Assert.That(Serializer.JsonStringify(entry._loadedConfig), Is.EqualTo(configJson));
            Assert.That(entry._configLoaded, Is.EqualTo(expectedLoaded));
            Assert.That(entry._configStale, Is.True);
            Assert.That(entry._useGlobalSettings, Is.False);
            Assert.That(entry._pivotModeOverride, Is.EqualTo(PivotMode.Custom));
            Assert.That(entry._customPivotOverride, Is.EqualTo(new Vector2(0.25f, 0.75f)));
            Assert.That(
                entry._autoDetectionAlgorithmOverride,
                Is.EqualTo(AutoDetectionAlgorithm.UniformGrid)
            );
            Assert.That(entry._expectedSpriteCountOverride, Is.EqualTo(7));
            Assert.That(entry._snapToTextureDivisorOverride, Is.False);
            Dictionary<string, byte[]> current = SnapshotProjectRootConfigSidecars();
            Assert.That(current.Keys, Is.EquivalentTo(sidecars.Keys));
            foreach (KeyValuePair<string, byte[]> sidecar in sidecars)
            {
                Assert.That(current.TryGetValue(sidecar.Key, out byte[] currentBytes), Is.True);
                Assert.That(currentBytes, Is.EqualTo(sidecar.Value));
            }
        }

        // The window draws a property field between these steps, which leaves the edit pending.
        private static void EditSetting(SpriteSheetExtractor window, string setting, int value)
        {
            window._serializedObject.Update();
            window._serializedObject.FindProperty(setting).intValue = value;
            window._globalSettingsEdited = true;
            window.ApplySettings();
        }

        private static void AssertGridBeforeAndAfterRepaint(
            SpriteSheetExtractor window,
            SpriteSheetExtractor.SpriteSheetEntry sheet,
            int columns
        )
        {
            Assert.That(window._gridColumns, Is.EqualTo(columns));
            Assert.That(sheet._sprites, Has.Count.EqualTo(columns * 2));
            Assert.That(sheet._sprites[0]._rect, Is.EqualTo(new Rect(0, 32, 64 / columns, 32)));
            Assert.IsFalse(window.IsEntryStale(sheet));
            List<SpriteSheetExtractor.SpriteEntryData> before = sheet._sprites;
            bool painted = false;
            Assert.IsFalse(
                TestIMGUIExecutor
                    .Run(() =>
                    {
                        window.DrawSourceTexturePreview(sheet);
                        painted = painted || Event.current.type == EventType.Repaint;
                    })
                    .MoveNext()
            );
            Assert.IsTrue(painted);
            Assert.That(sheet._sprites, Is.SameAs(before));
            Assert.That(window.GetSortedSprites(sheet), Has.Count.EqualTo(columns * 2));
        }

        private static bool ContainsOnlyMarker(string folder, string marker)
        {
            return File.Exists(marker) && Directory.GetFileSystemEntries(folder).Length == 1;
        }

        /// <summary>Creates the shared source image in a new, empty folder owned by this fixture.</summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            string name = $"SpriteSheets-{Guid.NewGuid():N}";
            Root = "Assets/" + name;
            string destination = ToFullPath(Root);
            string staging = ToFullPath("Temp/" + name);
            string marker = $"owner-{Guid.NewGuid():N}.txt";
            string stagedMarker = Path.Combine(staging, marker);

            // A replacement folder can retain both the cached GUID and the original .meta.
            Assert.That(Directory.Exists(staging), Is.False, staging);
            Directory.CreateDirectory(staging);
            bool published = false;
            try
            {
                using (
                    File.Open(stagedMarker, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                )
                {
                    _ownershipFile = Path.Combine(destination, marker);
                }
                Assert.That(File.Exists(destination + ".meta"), Is.False, Root);
                Assert.That(ContainsOnlyMarker(staging, stagedMarker), Is.True, staging);
                Directory.Move(staging, destination);
                published = true;
                Assert.That(ContainsOnlyMarker(destination, _ownershipFile), Is.True, Root);
                AssetDatabase.ImportAsset(Root, ImportAssetOptions.ForceSynchronousImport);
                _rootGuid = AssetDatabase.AssetPathToGUID(Root);
                Assert.That(OwnsRoot, Is.True, Root);
                CreateSource();
            }
            catch
            {
                if (
                    published
                    && string.IsNullOrWhiteSpace(_rootGuid)
                    && File.Exists(_ownershipFile)
                )
                {
                    _rootGuid = AssetDatabase.AssetPathToGUID(Root);
                }
                if (OwnsRoot)
                {
                    DeleteOwnedRoot();
                }
                else if (_ownershipFile != null && string.IsNullOrWhiteSpace(_rootGuid))
                {
                    string folder = published ? destination : staging;
                    string ownedMarker = published ? _ownershipFile : stagedMarker;
                    if (!File.Exists(folder + ".meta") && ContainsOnlyMarker(folder, ownedMarker))
                    {
                        File.Delete(ownedMarker);
                        Directory.Delete(folder);
                    }
                }
                throw;
            }
        }

        /// <summary>Checks that the fixture still owns its asset folder before each case.</summary>
        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            Assert.That(OwnsRoot, Is.True, Root);
        }

        /// <summary>Removes outputs only while the folder retains its original asset identity.</summary>
        [TearDown]
        public override void TearDown()
        {
            try
            {
                foreach (UnityEngine.Object tracked in _trackedObjects)
                {
                    if (tracked is SpriteSheetExtractor window && window != null)
                    {
                        Undo.ClearUndo(window);
                    }
                }
                DeleteOwnedOutput(Output);
                DeleteOwnedOutput(Prefab);
                DeleteOwnedOutput(SecondPrefab);
                DeleteOwnedOutput(WindowOutput);
            }
            finally
            {
                base.TearDown();
            }
        }

        /// <summary>Releases the fixture folder without deleting a replacement at its path.</summary>
        [OneTimeTearDown]
        public override void OneTimeTearDown()
        {
            try
            {
                DeleteOwnedRoot();
            }
            finally
            {
                base.OneTimeTearDown();
            }
        }

        [Test]
        public void ExtractCopiesPixelsAndRestoresSourceReadability()
        {
            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(Requests());

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.ExtractedCount, Is.EqualTo(1));
            Assert.That(File.Exists(ToFullPath(Output)), Is.True);
            TextureImporter sourceImporter = AssetImporter.GetAtPath(Source) as TextureImporter;
            TextureImporter outputImporter = AssetImporter.GetAtPath(Output) as TextureImporter;
            Assert.IsTrue(sourceImporter != null);
            Assert.IsTrue(outputImporter != null);
            Assert.That(sourceImporter.isReadable, Is.False);
            Assert.That(outputImporter.isReadable, Is.False);
            Assert.That(outputImporter.textureType, Is.EqualTo(TextureImporterType.Sprite));
            Assert.That(outputImporter.spritePivot, Is.EqualTo(new Vector2(0.25f, 0.75f)));

            Texture2D output = Track(new Texture2D(1, 1, TextureFormat.RGBA32, false));
            Assert.That(output.LoadImage(File.ReadAllBytes(ToFullPath(Output))), Is.True);
            Color32 pixel = output.GetPixels32()[0];
            Assert.That(pixel.r, Is.EqualTo(255));
            Assert.That(pixel.g, Is.EqualTo(0));
            Assert.That(pixel.b, Is.EqualTo(0));
        }

        [Test]
        public void DryRunAndCancellationLeaveAssetsUntouched()
        {
            SpriteSheetExtractionResult preview = SpriteSheetExtractionAPI.Extract(
                Requests(),
                dryRun: true
            );
            SpriteSheetExtractionResult canceled = SpriteSheetExtractionAPI.Extract(
                Requests(),
                cancelRequested: (_, _) => true
            );

            Assert.That(preview.ExtractedCount, Is.EqualTo(1));
            Assert.That(preview.Errors, Is.Empty);
            Assert.That(canceled.Canceled, Is.True);
            Assert.That(canceled.ExtractedCount, Is.Zero);
            Assert.That(File.Exists(ToFullPath(Output)), Is.False);
            TextureImporter importer = AssetImporter.GetAtPath(Source) as TextureImporter;
            Assert.IsTrue(importer != null);
            Assert.That(importer.isReadable, Is.False);
        }

        [Test]
        public void RejectsPathTraversalBeforeWriting()
        {
            SpriteSheetExtractionRequest request = new(
                Source,
                "Assets/../output.png",
                new Rect(0, 0, 1, 1),
                new Vector2(0.5f, 0.5f),
                Vector4.zero
            );

            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                new[] { request }
            );

            Assert.That(result.ExtractedCount, Is.Zero);
            Assert.That(result.Errors, Is.Not.Empty);
            Assert.That(File.Exists(ToFullPath(Output)), Is.False);
        }

        [Test]
        public void ExistingOutputIsSkippedUnlessOverwriteRequested()
        {
            SpriteSheetExtractionResult first = SpriteSheetExtractionAPI.Extract(Requests());
            byte[] firstBytes = File.ReadAllBytes(ToFullPath(Output));
            SpriteSheetExtractionResult skipped = SpriteSheetExtractionAPI.Extract(Requests());
            Assert.That(File.ReadAllBytes(ToFullPath(Output)), Is.EqualTo(firstBytes));
            SpriteSheetExtractionRequest replacement = new(
                Source,
                Output,
                new Rect(1, 0, 1, 1),
                new Vector2(0.5f, 0.5f),
                Vector4.zero
            );
            SpriteSheetExtractionResult overwritten = SpriteSheetExtractionAPI.Extract(
                new[] { replacement },
                overwriteExisting: true
            );

            Assert.That(first.ExtractedCount, Is.EqualTo(1));
            Assert.That(skipped.SkippedCount, Is.EqualTo(1));
            Assert.That(skipped.ExtractedCount, Is.Zero);
            Assert.That(overwritten.ExtractedCount, Is.EqualTo(1));
            Assert.That(overwritten.Errors, Is.Empty);
            Texture2D output = Track(new Texture2D(1, 1, TextureFormat.RGBA32, false));
            Assert.That(output.LoadImage(File.ReadAllBytes(ToFullPath(Output))), Is.True);
            Color32 pixel = output.GetPixels32()[0];
            Assert.That(pixel.r, Is.EqualTo(0));
            Assert.That(pixel.g, Is.EqualTo(255));
        }

        [TestCase(64)]
        [TestCase(32)]
        public void ShrunkOrCompressedSheetIsExtractedFromItsFile(int maxTextureSize)
        {
            string folder = $"{Root}/LossyImport{maxTextureSize}";
            string sheet = $"{folder}/Sheet.png";
            string output = $"{folder}/Sprite.png";
            Color32[] pixels = new Color32[64 * 64];
            for (int y = 0; y < 64; ++y)
            {
                for (int x = 0; x < 64; ++x)
                {
                    pixels[y * 64 + x] = new Color32(
                        (byte)(x * 4),
                        (byte)(y * 4),
                        (byte)((x + y) % 2 * 255),
                        255
                    );
                }
            }
            TextureImporter importer = WriteSheet(sheet, 64, 64, pixels);
            importer.textureCompression = TextureImporterCompression.CompressedLQ;
            importer.maxTextureSize = maxTextureSize;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
            int half = maxTextureSize / 2;
            float scale = 64f / maxTextureSize;

            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                new[]
                {
                    new SpriteSheetExtractionRequest(
                        sheet,
                        output,
                        new Rect(half, 0, half, half),
                        new Vector2(0.5f, 0.5f),
                        new Vector4(1, 2, 3, 4)
                    ),
                }
            );

            Assert.That(result.Errors, Is.Empty);
            Texture2D extracted = Track(new Texture2D(1, 1, TextureFormat.RGBA32, false));
            Assert.That(extracted.LoadImage(File.ReadAllBytes(ToFullPath(output))), Is.True);
            Assert.That(extracted.width, Is.EqualTo(32));
            Assert.That(extracted.height, Is.EqualTo(32));
            Color32[] expected = new Color32[32 * 32];
            for (int y = 0; y < 32; ++y)
            {
                Array.Copy(pixels, y * 64 + 32, expected, y * 32, 32);
            }
            CollectionAssert.AreEqual(expected, extracted.GetPixels32());

            importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            Assert.That(importer.isReadable, Is.False);
            Assert.That(importer.maxTextureSize, Is.EqualTo(maxTextureSize));
            TextureImporter outputImporter = AssetImporter.GetAtPath(output) as TextureImporter;
            Assert.IsTrue(outputImporter != null);
            Assert.That(outputImporter.isReadable, Is.False);
            Assert.That(outputImporter.alphaIsTransparency, Is.True);
            Assert.That(outputImporter.spriteBorder, Is.EqualTo(new Vector4(1, 2, 3, 4) * scale));
        }

        [TestCase(SpriteSheetExtractor.ExtractionMode.AlphaDetection, 64)]
        [TestCase(SpriteSheetExtractor.ExtractionMode.AlphaDetection, 32)]
        [TestCase(SpriteSheetExtractor.ExtractionMode.GridBased, 64)]
        [TestCase(SpriteSheetExtractor.ExtractionMode.GridBased, 32)]
        [TestCase(SpriteSheetExtractor.ExtractionMode.PaddedGrid, 32)]
        public void PreviewLeavesReadWriteOff(
            SpriteSheetExtractor.ExtractionMode mode,
            int maxTextureSize
        )
        {
            string folder = $"{Root}/{nameof(PreviewLeavesReadWriteOff)}{mode}{maxTextureSize}";
            string sheet = CreatePattern($"{folder}/Sheet.png", 64, 64, out _);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.isReadable = false;
            importer.maxTextureSize = maxTextureSize;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            SpriteSheetExtractor.SpriteSheetEntry entry = SheetEntry(sheet, default);
            entry._importer = importer;
            entry._texture = AssetDatabase.LoadAssetAtPath<Texture2D>(sheet);
            SpriteSheetExtractor window = CreateWindow(folder, entry);
            window._extractionMode = mode;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Auto;
            entry._sprites.Clear();

            window.RepopulateSpritesForEntryIntoList(entry, entry._sprites);
            window.GenerateAllPreviewTexturesInBatch(window._discoveredSheets);

            Assert.That(entry._sprites, Is.Not.Empty);
            foreach (SpriteSheetExtractor.SpriteEntryData sprite in entry._sprites)
            {
                Assert.IsTrue(sprite._previewTexture != null);
            }
            importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            Assert.That(importer.isReadable, Is.False);
            Assert.That(
                File.ReadAllText(ToFullPath(sheet + ".meta")),
                Does.Contain("isReadable: 0")
            );
            Assert.IsTrue(entry._texture != null);
            Assert.That(entry._texture.isReadable, Is.False);
        }

        [TestCase(SpriteSheetExtractor.ExtractionMode.AlphaDetection, 64)]
        [TestCase(SpriteSheetExtractor.ExtractionMode.AlphaDetection, 32)]
        [TestCase(SpriteSheetExtractor.ExtractionMode.GridBased, 64)]
        [TestCase(SpriteSheetExtractor.ExtractionMode.GridBased, 32)]
        [TestCase(SpriteSheetExtractor.ExtractionMode.PaddedGrid, 32)]
        public void SpritesAreFoundWithoutReadWrite(
            SpriteSheetExtractor.ExtractionMode mode,
            int maxTextureSize
        )
        {
            string folder =
                $"{Root}/{nameof(SpritesAreFoundWithoutReadWrite)}{mode}{maxTextureSize}";
            string sheet = $"{folder}/Sheet.png";
            TextureImporter importer = WriteSheet(sheet, 64, 64, CreateBlocks(64, 32));
            importer.maxTextureSize = maxTextureSize;
            importer.isReadable = true;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object> { window._outputDirectory };
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Auto;
            window._extractionMode = mode;
            window.DiscoverSpriteSheets(generatePreviews: false);
            Rect[] expected = FoundRects(window);
            Assert.That(expected, Is.Not.Empty);

            importer.isReadable = false;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            window.DiscoverSpriteSheets(generatePreviews: false);
            Assert.That(FoundRects(window), Is.EqualTo(expected));

            window._extractionMode = SpriteSheetExtractor.ExtractionMode.FromMetadata;
            window.DiscoverSpriteSheets(generatePreviews: false);
            Assert.That(FoundRects(window), Has.Length.EqualTo(1));
            window._extractionMode = mode;
            window.RegenerateAllPreviewTextures();
            Assert.That(FoundRects(window), Is.EqualTo(expected));
            Assert.That(
                File.ReadAllText(ToFullPath(sheet + ".meta")),
                Does.Contain("isReadable: 0")
            );
        }

        [TestCase(".tga", TextureImporterAlphaSource.FromInput)]
        [TestCase(".png", TextureImporterAlphaSource.FromGrayScale)]
        public void SheetThatTheImportReducedIsRefused(
            string extension,
            TextureImporterAlphaSource alphaSource
        )
        {
            string folder = $"{Root}/{nameof(SheetThatTheImportReducedIsRefused)}{alphaSource}";
            string sheet = CreatePattern($"{folder}/Sheet{extension}", 64, 64, out _);
            string output = $"{folder}/Sprite.png";
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.alphaSource = alphaSource;
            foreach (bool compressed in new[] { false, true })
            {
                importer.maxTextureSize = compressed ? 64 : 32;
                importer.textureCompression = compressed
                    ? TextureImporterCompression.Compressed
                    : TextureImporterCompression.Uncompressed;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                foreach (bool dryRun in new[] { true, false })
                {
                    SpriteSheetExtractionResult refused = ExtractOne(
                        sheet,
                        output,
                        new Rect(0, 0, 32, 32),
                        dryRun: dryRun
                    );
                    Assert.That(refused.ExtractedCount, Is.Zero);
                    Assert.That(refused.Errors, Has.Count.EqualTo(1));
                    Assert.That(refused.Errors[0], Does.Contain("64x64").And.Contain("Max Size"));
                    Assert.That(File.Exists(ToFullPath(output)), Is.False);
                }
            }

            importer.textureCompression = TextureImporterCompression.Uncompressed;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            SpriteSheetExtractionResult extracted = ExtractOne(
                sheet,
                output,
                new Rect(0, 0, 32, 32)
            );

            Assert.That(extracted.Errors, Is.Empty);
            Assert.That(extracted.ExtractedCount, Is.EqualTo(1));
            _ = ReadPixels(output, out int width, out int height);
            Assert.That(new[] { width, height }, Is.EqualTo(new[] { 32, 32 }));
        }

        [TestCase(true, TestName = "ChangedSheet.OtherMaxSize.Refused")]
        [TestCase(false, TestName = "ChangedSheet.OtherPicture.Refused")]
        public void SheetThatChangedAfterItsSpritesWereFoundIsRefused(bool changeImport)
        {
            string folder =
                $"{Root}/{nameof(SheetThatChangedAfterItsSpritesWereFoundIsRefused)}{changeImport}";
            string sheet = CreatePattern($"{folder}/A/Sheet.png", 64, 64, out _);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.maxTextureSize = 32;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object>
            {
                AssetDatabase.LoadAssetAtPath<UnityEngine.Object>($"{folder}/A"),
            };
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            window._gridColumns = 2;
            window._gridRows = 2;
            window.DiscoverSpriteSheets(generatePreviews: false);

            if (changeImport)
            {
                importer.maxTextureSize = 64;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
            }
            else
            {
                Texture2D other = Track(new Texture2D(64, 64, TextureFormat.RGBA32, false));
                WriteOwnedSheet(sheet, other.EncodeToPNG());
                AssetDatabase.ImportAsset(sheet, ImportAssetOptions.ForceUpdate);
            }
            LogAssert.Expect(LogType.Error, new Regex("changed after its sprites were found"));
            window.ExtractSelectedSprites();
            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Is.Empty);

            window.DiscoverSpriteSheets(generatePreviews: false);
            window.ExtractSelectedSprites();
            string[] files = Directory.GetFiles(ToFullPath(folder), "*.png");
            Assert.That(files, Has.Length.EqualTo(4));
            _ = ReadPixels($"{folder}/Sheet_000.png", out int width, out int height);
            Assert.That(new[] { width, height }, Is.EqualTo(new[] { 32, 32 }));

            // A second run must not take the tool's own work on the sheet for a change.
            Assert.That(DeleteOwnedOutput($"{folder}/Sheet_003.png"), Is.True);
            window._overwriteExisting = true;
            window.ExtractSelectedSprites();
            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(4));
        }

        [TestCase(2, 0, 1, 1, TestName = "Rectangle.RightOfTheSheet.Refused")]
        [TestCase(1, 0, 2, 1, TestName = "Rectangle.OverTheRightEdge.Refused")]
        [TestCase(0, 1, 1, 2, TestName = "Rectangle.OverTheTopEdge.Refused")]
        [TestCase(-1, 0, 2, 1, TestName = "Rectangle.OverTheLeftEdge.Refused")]
        [TestCase(0, -1, 1, 2, TestName = "Rectangle.OverTheBottomEdge.Refused")]
        public void RectangleOutsideTheTextureIsRefused(int x, int y, int width, int height)
        {
            SpriteSheetExtractionResult result = ExtractOne(
                Source,
                Output,
                new Rect(x, y, width, height)
            );

            Assert.That(result.ExtractedCount, Is.Zero);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain("outside the texture"));
            Assert.That(File.Exists(ToFullPath(Output)), Is.False);
        }

        [Test]
        public void FilesWithoutARecordAreNotUsedWithoutConfirmation()
        {
            string folder = $"{Root}/{nameof(FilesWithoutARecordAreNotUsedWithoutConfirmation)}";
            string sheet = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string unknown = CreateSheet($"{folder}/Hero_000.png", Color.green);
            SpriteSheetExtractor window = CreateWindow(
                folder,
                SheetEntry(sheet, new Rect(0, 0, 2, 2))
            );
            SpriteRenderer user = CreateUser(Prefab, sheet);
            window.ExtractSelectedSprites();

            LogAssert.Expect(LogType.Error, new Regex($"left alone[^$]*{Regex.Escape(unknown)}"));
            window.ReplaceSpriteReferences();

            Assert.That(AssetDatabase.GetAssetPath(user.sprite), Is.EqualTo(sheet));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnswerDecidesWhetherFilesWithoutARecordAreUsed(bool useFiles)
        {
            string folder =
                $"{Root}/{nameof(AnswerDecidesWhetherFilesWithoutARecordAreUsed)}{useFiles}";
            string known = CreateSheet($"{folder}/Known.png", Color.red);
            string unknown = CreateSheet($"{folder}/Unknown.png", Color.green);
            Sprite knownSprite = AssetDatabase.LoadAssetAtPath<Sprite>(known);
            Sprite unknownSprite = AssetDatabase.LoadAssetAtPath<Sprite>(unknown);
            Dictionary<Sprite, Sprite> mapping = new()
            {
                { knownSprite, unknownSprite },
                { unknownSprite, knownSprite },
            };
            SpriteSheetExtractor window = CreateWindow(folder);

            LogAssert.Expect(
                useFiles ? LogType.Warning : LogType.Error,
                new Regex(Regex.Escape(unknown))
            );
            window.ApplyUnknownFilesAnswer(
                mapping,
                new List<Sprite> { unknownSprite },
                new List<string> { unknown },
                useFiles
            );

            Assert.That(mapping.ContainsKey(knownSprite), Is.True);
            Assert.That(mapping.ContainsKey(unknownSprite), Is.EqualTo(useFiles));
        }

        [Test]
        public void QuestionAboutFilesWithoutARecordFitsOnTheScreen()
        {
            List<string> files = new();
            for (int i = 0; i < 20; ++i)
            {
                files.Add($"Assets/Hero_{i:D3}.png");
            }

            string question = SpriteSheetExtractor.DescribeUnknownFiles(files);

            Assert.That(question, Does.Contain(files[0]).And.Contain(files[14]));
            Assert.That(question, Does.Not.Contain(files[15]).And.Contain("5 more"));
        }

        [TestCase(true, TestName = "AutoGrid.Repaint.OtherMaxSize.NewRectangles")]
        [TestCase(false, TestName = "AutoGrid.NewPreview.OtherPicture.NewRectangles")]
        public void AutomaticGridIsDetectedAgainWhenTheSheetChanged(bool changeImport)
        {
            string folder =
                $"{Root}/{nameof(AutomaticGridIsDetectedAgainWhenTheSheetChanged)}{changeImport}";
            string sheet = $"{folder}/A/Sheet.png";
            TextureImporter importer = WriteSheet(sheet, 64, 64, CreateBlocks(64, 32));
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object>
            {
                AssetDatabase.LoadAssetAtPath<UnityEngine.Object>($"{folder}/A"),
            };
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Auto;
            window.DiscoverSpriteSheets(generatePreviews: false);
            Rect[] old = FoundRects(window);
            Assert.That(old, Has.Length.EqualTo(4));
            SpriteSheetExtractor.SpriteSheetEntry entry = window._discoveredSheets[0];

            if (changeImport)
            {
                importer.maxTextureSize = 32;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                window.CheckAndRegenerateIfNeeded(entry);
            }
            else
            {
                WriteSheet(sheet, 64, 64, CreateBlocks(64, 16));
                window.CheckAndRegenerateIfNeeded(entry);
                Assert.That(FoundRects(window), Is.EqualTo(old));
                Assert.That(entry.IsUnchangedSinceDetection(), Is.False);
                window.SchedulePreviewRegeneration(entry);
            }

            Rect[] regenerated = FoundRects(window);
            Assert.That(entry.IsUnchangedSinceDetection(), Is.True);
            window.DiscoverSpriteSheets(generatePreviews: false);
            Assert.That(regenerated, Is.EqualTo(FoundRects(window)));
            Assert.That(regenerated, Has.Length.EqualTo(changeImport ? 4 : 16));
            window.ExtractSelectedSprites();
            Assert.That(
                Directory.GetFiles(ToFullPath(folder), "*.png"),
                Has.Length.EqualTo(regenerated.Length)
            );
        }

        [TestCase(true, TestName = "RebuiltSheet.AllSheets.ExtractsNewRectangles")]
        [TestCase(false, TestName = "RebuiltSheet.OverlayDraw.ExtractsNewRectangles")]
        public void RebuiltSheetIsExtractedWithItsNewRectangles(bool rebuildAll)
        {
            string folder =
                $"{Root}/{nameof(RebuiltSheetIsExtractedWithItsNewRectangles)}{rebuildAll}";
            string sheet = CreatePattern($"{folder}/A/Sheet.png", 64, 64, out _);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.SaveAndReimport();
            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object>
            {
                AssetDatabase.LoadAssetAtPath<UnityEngine.Object>($"{folder}/A"),
            };
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            window._gridColumns = 2;
            window._gridRows = 2;
            window.DiscoverSpriteSheets(generatePreviews: false);

            // A dry run reads the sprites in the order that the window lists them, but writes no file.
            window._dryRun = true;
            window.ExtractSelectedSprites();
            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Is.Empty);
            window._dryRun = false;

            window._gridColumns = 4;
            if (rebuildAll)
            {
                window.RegenerateAllPreviewTextures();
            }
            else
            {
                window.CheckAndRegenerateIfNeeded(window._discoveredSheets[0]);
            }
            Assert.That(FoundRects(window), Has.Length.EqualTo(8));
            window.ExtractSelectedSprites();

            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(8));
            _ = ReadPixels($"{folder}/Sheet_000.png", out int width, out int height);
            Assert.That(new[] { width, height }, Is.EqualTo(new[] { 16, 32 }));
        }

        [Test]
        public void EvictedSheetIsExtractedWithItsSpriteChoices()
        {
            string folder = $"{Root}/{nameof(EvictedSheetIsExtractedWithItsSpriteChoices)}";
            string sheet = CreatePattern($"{folder}/A/Sheet.png", 64, 64, out _);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.SaveAndReimport();
            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object>
            {
                AssetDatabase.LoadAssetAtPath<UnityEngine.Object>($"{folder}/A"),
            };
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            window._gridColumns = 2;
            window._gridRows = 2;
            window.DiscoverSpriteSheets(generatePreviews: true);
            SpriteSheetExtractor.SpriteSheetEntry entry = window._discoveredSheets[0];
            Texture2D preview = entry._sprites[0]._previewTexture;
            Assert.That(preview == null, Is.False);
            entry._sprites[0]._usePivotOverride = true;
            entry._sprites[0]._pivotModeOverride = PivotMode.Custom;
            entry._sprites[0]._customPivotOverride = new Vector2(0.25f, 0.75f);
            entry._sprites[1]._isSelected = false;
            entry._lastAccessTime = 0;
            entry.RememberGrid(
                window,
                new SpriteSheetAlgorithms.AlgorithmResult(
                    24,
                    20,
                    1f,
                    AutoDetectionAlgorithm.BoundaryScoring
                ),
                "Detected"
            );
            entry._lastAlgorithmDisplayText = "Detected";

            // The rebuild leaves 51 sheets with previews. The window keeps 50, so the oldest one loses its own.
            for (int i = 0; i < 51; ++i)
            {
                SpriteSheetExtractor.SpriteSheetEntry other = SheetEntry(
                    $"{folder}/Other{i}.png",
                    new Rect(0, 0, 1, 1)
                );
                other._isSelected = false;
                other._texture = entry._texture;
                other._sprites[0]._previewTexture = Track(new Texture2D(1, 1));
                other._lastAccessTime = i + 1;
                window._discoveredSheets.Add(other);
            }
            window.CheckAndRegenerateIfNeeded(window._discoveredSheets[1]);
            Assert.That(preview == null, Is.True);
            Assert.IsTrue(
                entry.TryGetGrid(
                    window,
                    out SpriteSheetAlgorithms.AlgorithmResult grid,
                    out string displayText
                )
            );
            Assert.That(new[] { grid.CellWidth, grid.CellHeight }, Is.EqualTo(new[] { 24, 20 }));
            Assert.That(displayText, Is.EqualTo("Detected"));
            Assert.That(entry._lastAlgorithmDisplayText, Is.EqualTo("Detected"));

            window.ExtractSelectedSprites();

            string[] files = Directory.GetFiles(ToFullPath(folder), "*.png");
            Assert.That(
                Array.ConvertAll(files, Path.GetFileName),
                Is.EquivalentTo(new[] { "Sheet_000.png", "Sheet_002.png", "Sheet_003.png" })
            );
            TextureImporter output =
                AssetImporter.GetAtPath($"{folder}/Sheet_000.png") as TextureImporter;
            Assert.IsTrue(output != null);
            Assert.That(output.spritePivot, Is.EqualTo(new Vector2(0.25f, 0.75f)));
        }

        [Test]
        public void AllSelectedSheetsAreExtractedBeyondThePreviewLimit()
        {
            const int sheetCount = 54;
            string folder = $"{Root}/{nameof(AllSelectedSheetsAreExtractedBeyondThePreviewLimit)}";
            string inputs = $"{folder}/Sheets";
            EnsureFolderStatic(inputs);
            List<string> expected = new();
            for (int index = 0; index < sheetCount; ++index)
            {
                string stem = $"Sheet{index:D2}";
                Assert.IsTrue(AssetDatabase.CopyAsset(Source, $"{inputs}/{stem}.png"));
                expected.Add($"{stem}_000.png");
                expected.Add($"{stem}_001.png");
            }

            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object>
            {
                AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(inputs),
            };
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            window._gridColumns = 2;
            window._gridRows = 1;
            window.DiscoverSpriteSheets(generatePreviews: true);

            Assert.That(window._discoveredSheets, Has.Count.EqualTo(sheetCount));
            Assert.That(
                window._discoveredSheets.FindAll(entry =>
                    entry._sprites[0]._previewTexture != null
                ),
                Has.Count.EqualTo(50)
            );
            SpriteSheetExtractor.SpriteSheetEntry first = window._discoveredSheets[0];
            Assert.IsTrue(first._sprites[0]._previewTexture != null);
            first._sprites[0]._usePivotOverride = true;
            first._sprites[0]._pivotModeOverride = PivotMode.Custom;
            first._sprites[0]._customPivotOverride = new Vector2(0.25f, 0.75f);
            first._sprites[1]._isSelected = false;
            first._lastAccessTime = long.MinValue;
            Texture2D dropped = first._sprites[0]._previewTexture;
            string prefix = Path.GetFileNameWithoutExtension(first._assetPath);
            Assert.IsTrue(expected.Remove($"{prefix}_001.png"));
            window._previewSizeMode = SpriteSheetExtractor.PreviewSizeMode.Size24;
            window.RegeneratePreviewTexturesOnly();
            Assert.IsTrue(first._sprites[0]._previewTexture == null);
            Assert.IsTrue(dropped == null);
            Assert.IsFalse(first._sprites[1]._isSelected);

            window.ExtractSelectedSprites();

            string[] files = Directory.GetFiles(ToFullPath(folder), "*.png");
            Assert.That(Array.ConvertAll(files, Path.GetFileName), Is.EquivalentTo(expected));
            foreach (string name in expected)
            {
                string path = $"{folder}/{name}";
                Color32[] pixels = ReadPixels(path, out int width, out int height);
                Assert.That(new[] { width, height }, Is.EqualTo(new[] { 1, 2 }), path);
                Color32[] crop = name.EndsWith("_000.png", StringComparison.Ordinal)
                    ? new[] { new Color32(255, 0, 0, 255), new Color32(0, 0, 255, 255) }
                    : new[] { new Color32(0, 255, 0, 255), new Color32(255, 255, 255, 255) };
                Assert.That(pixels, Is.EqualTo(crop), path);
            }
            TextureImporter output =
                AssetImporter.GetAtPath($"{folder}/{prefix}_000.png") as TextureImporter;
            Assert.IsTrue(output != null);
            Assert.That(output.spritePivot, Is.EqualTo(new Vector2(0.25f, 0.75f)));
        }

        [Test]
        public void SelectedSheetWithoutSpritesIsNamed()
        {
            string folder = $"{Root}/{nameof(SelectedSheetWithoutSpritesIsNamed)}";
            string sheet = CreateSheet($"{folder}/A/Hero.png", Color.red);
            SpriteSheetExtractor.SpriteSheetEntry empty = SheetEntry(
                $"{folder}/A/Empty.png",
                default
            );
            empty._sprites.Clear();
            SpriteSheetExtractor window = CreateWindow(
                folder,
                empty,
                SheetEntry(sheet, new Rect(0, 0, 2, 2))
            );

            LogAssert.Expect(
                LogType.Warning,
                new Regex("Empty\\.png' was not extracted: no sprites")
            );
            window.ExtractSelectedSprites();

            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(1));
        }

        [TestCase(
            nameof(SpriteSheetExtractor._gridColumns),
            4,
            8,
            16,
            32,
            TestName = "EditedGrid.MoreColumns.ExtractsNewRectangles"
        )]
        [TestCase(
            nameof(SpriteSheetExtractor._gridRows),
            4,
            8,
            32,
            16,
            TestName = "EditedGrid.MoreRows.ExtractsNewRectangles"
        )]
        [TestCase(
            nameof(SpriteSheetExtractor._gridColumns),
            0,
            2,
            64,
            32,
            TestName = "EditedGrid.ZeroColumns.ExtractsOneColumn"
        )]
        public void EditedGridIsExtractedWithItsNewRectangles(
            string setting,
            int value,
            int expectedFiles,
            int expectedWidth,
            int expectedHeight
        )
        {
            string folder =
                $"{Root}/{nameof(EditedGridIsExtractedWithItsNewRectangles)}{setting}{value}";
            SpriteSheetExtractor window = CreateGridWindow(folder);

            EditSetting(window, setting, value);

            Assert.IsFalse(window.IsEntryStale(window._discoveredSheets[0]));
            window.ExtractSelectedSprites();
            Assert.That(
                Directory.GetFiles(ToFullPath(folder), "*.png"),
                Has.Length.EqualTo(expectedFiles)
            );
            _ = ReadPixels($"{folder}/Sheet_000.png", out int width, out int height);
            Assert.That(
                new[] { width, height },
                Is.EqualTo(new[] { expectedWidth, expectedHeight })
            );
        }

        /// <summary>Checks that manual grids expose counts and retain the former cell settings as hidden data.</summary>
        [Test]
        public void ManualGridShowsCountsAndKeepsOldCellValuesHidden()
        {
            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            SerializedObject settings = window._serializedObject;
            HashSet<string> visible = new(StringComparer.Ordinal);
            using SerializedProperty property = settings.GetIterator();
            bool enterChildren = true;
            while (property.NextVisible(enterChildren))
            {
                visible.Add(property.name);
                enterChildren = false;
            }

            Assert.That(visible, Does.Contain(nameof(SpriteSheetExtractor._gridColumns)));
            Assert.That(visible, Does.Contain(nameof(SpriteSheetExtractor._gridRows)));
            Assert.That(visible, Does.Not.Contain(nameof(SpriteSheetExtractor._cellWidth)));
            Assert.That(visible, Does.Not.Contain(nameof(SpriteSheetExtractor._cellHeight)));
            Assert.That(
                settings.FindProperty(nameof(SpriteSheetExtractor._cellWidth)).intValue,
                Is.EqualTo(32)
            );
            Assert.That(
                settings.FindProperty(nameof(SpriteSheetExtractor._cellHeight)).intValue,
                Is.EqualTo(32)
            );
        }

        /// <summary>Checks the exported pixels for saved grid counts and padding.</summary>
        [TestCase(false, false, TestName = "ManualGrid.Global.KeepsSavedCounts")]
        [TestCase(false, true, TestName = "ManualGrid.Global.KeepsPadding")]
        [TestCase(true, false, TestName = "ManualGrid.Sheet.KeepsSavedCounts")]
        [TestCase(true, true, TestName = "ManualGrid.Sheet.KeepsPadding")]
        public void LegacyCellValuesDoNotChangeManualCrops(bool ownSettings, bool padded)
        {
            string folder =
                $"{Root}/{nameof(LegacyCellValuesDoNotChangeManualCrops)}{ownSettings}{padded}";
            SpriteSheetExtractor window = CreateGridWindow(folder, columns: 1);
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            if (padded)
            {
                window._extractionMode = SpriteSheetExtractor.ExtractionMode.PaddedGrid;
                window._paddingLeft = 2;
                window._paddingBottom = 3;
            }

            if (ownSettings)
            {
                window.InitializeOverridesFromGlobal(sheet);
                sheet._useGlobalSettings = false;
                sheet._gridColumnsOverride = 2;
                sheet._gridRowsOverride = 1;
            }

            window.CheckAndRegenerateIfNeeded(sheet);
            Assert.That(sheet._sprites, Has.Count.EqualTo(2));
            sheet._sprites[1]._isSelected = false;
            int globalKey = SpriteSheetExtractor.GetBoundsCacheKeyStatic(window, null);
            window._serializedObject.Update();
            window
                ._serializedObject.FindProperty(nameof(SpriteSheetExtractor._cellWidth))
                .intValue = 16;
            window
                ._serializedObject.FindProperty(nameof(SpriteSheetExtractor._cellHeight))
                .intValue = 8;
            window.ApplySettings();
            if (ownSettings)
            {
                sheet._cellWidthOverride = 12;
                sheet._cellHeightOverride = 14;
            }

            window.CheckAndRegenerateIfNeeded(sheet);
            Assert.That(window._cellWidth, Is.EqualTo(16));
            Assert.That(window._cellHeight, Is.EqualTo(8));
            Assert.That(
                SpriteSheetExtractor.GetBoundsCacheKeyStatic(window, null),
                Is.EqualTo(globalKey)
            );
            Assert.IsFalse(sheet._sprites[1]._isSelected);
            window.ExtractSelectedSprites();

            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(1));
            Color32[] pixels = ReadPixels($"{folder}/Sheet_000.png", out int width, out int height);
            int left = padded ? 2 : 0;
            int bottom = padded ? 3 : 0;
            Assert.That(width, Is.EqualTo((ownSettings ? 32 : 64) - left));
            Assert.That(height, Is.EqualTo((ownSettings ? 64 : 32) - bottom));
            int y = (ownSettings ? 0 : 32) + bottom;
            Assert.That(
                pixels[0],
                Is.EqualTo(new Color32((byte)(left * 2), (byte)(y * 2), 90, 255))
            );
        }

        [TestCase(false, TestName = "ManualGrid.ApplyInactiveDetection.KeepsChoices")]
        [TestCase(true, TestName = "ManualGrid.UndoInheritedPadding.KeepsChoices")]
        public void InactiveSettingsPreserveManualSpriteExports(bool undoPadding)
        {
            string folder =
                $"{Root}/{nameof(InactiveSettingsPreserveManualSpriteExports)}{undoPadding}";
            SpriteSheetExtractor window = CreateGridWindow(folder);
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            window.InitializeOverridesFromGlobal(sheet);
            sheet._useGlobalSettings = false;
            sheet._sourcePreviewExpanded = false;
            if (undoPadding)
            {
                sheet._paddingLeftOverride = null;
                window._extractionMode = SpriteSheetExtractor.ExtractionMode.PaddedGrid;
                Undo.IncrementCurrentGroup();
                EditSetting(window, nameof(SpriteSheetExtractor._paddingLeft), 4);
                Assert.That(window._paddingLeft, Is.EqualTo(4));
            }
            else
            {
                window._autoDetectionAlgorithm = AutoDetectionAlgorithm.UniformGrid;
                window._expectedSpriteCountHint = 16;
            }

            SpriteSheetExtractor.SpriteEntryData first = sheet._sprites[0];
            first._usePivotOverride = true;
            first._pivotModeOverride = PivotMode.Custom;
            first._customPivotOverride = new Vector2(0.25f, 0.75f);
            sheet._sprites[1]._isSelected = false;
            if (undoPadding)
            {
                Undo.PerformUndo();
                Assert.That(window._paddingLeft, Is.Zero);
            }
            else
            {
                window.ApplyGlobalSettingsToAll();
            }

            window.ExtractSelectedSprites();

            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(3));
            TextureImporter output =
                AssetImporter.GetAtPath($"{folder}/Sheet_000.png") as TextureImporter;
            Assert.IsTrue(output != null);
            Assert.That(output.spritePivot, Is.EqualTo(new Vector2(0.25f, 0.75f)));
            Assert.That(sheet._sprites[0], Is.SameAs(first));
            Assert.IsFalse(sheet._sprites[1]._isSelected);
        }

        [Test]
        public void LoadingPivotSettingsKeepsManualSpriteChoices()
        {
            string folder = $"{Root}/{nameof(LoadingPivotSettingsKeepsManualSpriteChoices)}";
            SpriteSheetExtractor window = CreateGridWindow(folder);
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            window._pivotMode = PivotMode.Custom;
            window._customPivot = new Vector2(0.25f, 0.75f);
            Assert.IsTrue(window.SaveConfig(sheet));
            window._pivotMode = PivotMode.Center;
            sheet._sprites[1]._isSelected = false;
            SpriteSheetExtractor.SpriteEntryData first = sheet._sprites[0];
            first._usePivotOverride = true;
            first._pivotModeOverride = PivotMode.Custom;
            first._customPivotOverride = new Vector2(0.75f, 0.25f);
            Assert.IsTrue(sheet._useGlobalSettings);

            Assert.IsTrue(window.LoadConfig(sheet));
            window.ExtractSelectedSprites();

            Assert.IsFalse(sheet._useGlobalSettings);
            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(3));
            TextureImporter output =
                AssetImporter.GetAtPath($"{folder}/Sheet_000.png") as TextureImporter;
            Assert.IsTrue(output != null);
            Assert.That(output.spritePivot, Is.EqualTo(new Vector2(0.75f, 0.25f)));
            TextureImporter other =
                AssetImporter.GetAtPath($"{folder}/Sheet_002.png") as TextureImporter;
            Assert.IsTrue(other != null);
            Assert.That(other.spritePivot, Is.EqualTo(new Vector2(0.25f, 0.75f)));
        }

        [TestCase(false, TestName = "SavedGrid.DiscoverThenApply.ExportsSavedCount")]
        [TestCase(true, TestName = "SavedGrid.Reload.ExportsSavedCount")]
        public void SavedGridIsExtractedBeforeRepaint(bool reload)
        {
            string folder = $"{Root}/{nameof(SavedGridIsExtractedBeforeRepaint)}{reload}";
            SpriteSheetExtractor window = CreateGridWindow(folder);
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Auto;
            window._autoDetectionAlgorithm = AutoDetectionAlgorithm.UniformGrid;
            window._expectedSpriteCountHint = 16;
            Assert.IsTrue(window.SaveConfig(sheet));

            window._expectedSpriteCountHint = 4;
            if (reload)
            {
                window.InitializeOverridesFromGlobal(sheet);
                sheet._useGlobalSettings = false;
                window.CheckAndRegenerateIfNeeded(sheet);
                Assert.That(sheet._sprites, Has.Count.EqualTo(4));
                sheet._sourcePreviewExpanded = false;
                Assert.IsTrue(window.LoadConfig(sheet));
            }
            else
            {
                window.DiscoverSpriteSheets(generatePreviews: false);
                sheet = window._discoveredSheets[0];
                Assert.IsTrue(sheet._configLoaded);
                window._expectedSpriteCountHint = 16;
                window.ApplyGlobalSettingsToAll();
            }

            window.ExtractSelectedSprites();

            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(16));
            _ = ReadPixels($"{folder}/Sheet_000.png", out int width, out int height);
            Assert.That(new[] { width, height }, Is.EqualTo(new[] { 16, 16 }));
            Assert.IsFalse(window.IsEntryStale(sheet));
        }

        [TestCase(false, TestName = "ApplyGlobal.ExpectedCount")]
        [TestCase(true, TestName = "ApplyGlobal.AutomaticGrid")]
        public void ApplyingGlobalSettingsReplacesDormantGridAndPivotOverrides(
            bool differentAlgorithm
        )
        {
            string folder =
                $"{Root}/{nameof(ApplyingGlobalSettingsReplacesDormantGridAndPivotOverrides)}_{differentAlgorithm}";
            SpriteSheetExtractor window = CreateGridWindow(folder);
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            sheet._sourcePreviewExpanded = false;
            window._showOverlay = false;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Auto;
            window._autoDetectionAlgorithm = differentAlgorithm
                ? AutoDetectionAlgorithm.BoundaryScoring
                : AutoDetectionAlgorithm.UniformGrid;
            window._expectedSpriteCountHint = 4;
            window._snapToTextureDivisor = false;
            window._pivotMode = PivotMode.Center;
            sheet._useGlobalSettings = false;
            window.InitializeOverridesFromGlobal(sheet);

            sheet._useGlobalSettings = true;
            window._autoDetectionAlgorithm = AutoDetectionAlgorithm.UniformGrid;
            window._expectedSpriteCountHint = 16;
            window._snapToTextureDivisor = true;
            window._pivotMode = PivotMode.Custom;
            window._customPivot = new Vector2(0.25f, 0.75f);
            window.CheckAndRegenerateIfNeeded(sheet);
            Assert.That(sheet._sprites, Has.Count.EqualTo(16));

            window.ApplyGlobalSettingsToAll();
            window.ExtractSelectedSprites();

            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(16));
            string path = $"{folder}/Sheet_000.png";
            _ = ReadPixels(path, out int width, out int height);
            Assert.That(new[] { width, height }, Is.EqualTo(new[] { 16, 16 }));
            TextureImporter output = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(output != null);
            Assert.That(output.spritePivot, Is.EqualTo(window._customPivot));
            Assert.IsFalse(sheet._useGlobalSettings);
            Assert.That(
                sheet._autoDetectionAlgorithmOverride,
                Is.EqualTo(window._autoDetectionAlgorithm)
            );
            Assert.That(sheet._expectedSpriteCountOverride, Is.EqualTo(16));
            Assert.That(sheet._snapToTextureDivisorOverride, Is.True);
            Assert.IsFalse(window.IsEntryStale(sheet));
        }

        [Test]
        public void ApplyingGlobalSettingsUsesTheCopiedGridBeforeRepaint()
        {
            string folder =
                $"{Root}/{nameof(ApplyingGlobalSettingsUsesTheCopiedGridBeforeRepaint)}";
            SpriteSheetExtractor window = CreateGridWindow(folder, columns: 4);
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            window.InitializeOverridesFromGlobal(sheet);
            sheet._useGlobalSettings = false;
            sheet._sourcePreviewExpanded = false;
            window._gridColumns = 2;
            Assert.That(sheet._sprites, Has.Count.EqualTo(8));

            window.ApplyGlobalSettingsToAll();
            window.ExtractSelectedSprites();

            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(4));
            _ = ReadPixels($"{folder}/Sheet_000.png", out int width, out int height);
            Assert.That(new[] { width, height }, Is.EqualTo(new[] { 32, 32 }));
            Assert.IsFalse(window.IsEntryStale(sheet));

            SpriteSheetExtractor.SpriteEntryData first = sheet._sprites[0];
            first._isSelected = false;
            window.ApplyGlobalSettingsToAll();
            Assert.That(sheet._sprites[0], Is.SameAs(first));
            Assert.IsFalse(sheet._sprites[0]._isSelected);
        }

        [TestCase(1, 1, false, TestName = "EditedGrid.SameValue.KeepsSpriteChoices")]
        [TestCase(1, 0, false, TestName = "EditedGrid.ClampedToSameValue.KeepsSpriteChoices")]
        [TestCase(2, 4, true, TestName = "EditedGrid.SheetWithOwnSettings.KeepsSpriteChoices")]
        public void EditThatDoesNotReachASheetKeepsItsSpriteChoices(
            int columns,
            int value,
            bool ownSettings
        )
        {
            string folder =
                $"{Root}/{nameof(EditThatDoesNotReachASheetKeepsItsSpriteChoices)}{columns}{value}";
            SpriteSheetExtractor window = CreateGridWindow(folder, columns);
            SpriteSheetExtractor.SpriteSheetEntry entry = window._discoveredSheets[0];
            if (ownSettings)
            {
                window.InitializeOverridesFromGlobal(entry);
                entry._useGlobalSettings = false;
            }
            List<SpriteSheetExtractor.SpriteEntryData> sprites = entry._sprites;
            sprites[0]._isSelected = false;

            EditSetting(window, nameof(SpriteSheetExtractor._gridColumns), value);

            Assert.That(entry._sprites, Is.SameAs(sprites));
            Assert.That(sprites, Has.Count.EqualTo(2 * columns));
            Assert.IsFalse(sprites[0]._isSelected);
        }

        [Test]
        public void EditedGridReachesASheetThatOnlyHasItsOwnPivot()
        {
            SpriteSheetExtractor window = CreateGridWindow(
                $"{Root}/{nameof(EditedGridReachesASheetThatOnlyHasItsOwnPivot)}"
            );
            SpriteSheetExtractor.SpriteSheetEntry entry = window._discoveredSheets[0];
            entry._useGlobalSettings = false;
            entry._pivotModeOverride = PivotMode.Custom;
            Undo.IncrementCurrentGroup();

            EditSetting(window, nameof(SpriteSheetExtractor._gridColumns), 4);

            Assert.IsFalse(window.IsEntryStale(entry));
            Assert.That(entry._sprites, Has.Count.EqualTo(8));
            Assert.That(entry._pivotModeOverride, Is.EqualTo(PivotMode.Custom));

            Undo.PerformUndo();
            Assert.That(entry._sprites, Has.Count.EqualTo(4));
            Assert.That(entry._pivotModeOverride, Is.EqualTo(PivotMode.Custom));
            Undo.PerformRedo();
            Assert.That(entry._sprites, Has.Count.EqualTo(8));
            Assert.That(entry._pivotModeOverride, Is.EqualTo(PivotMode.Custom));
        }

        [Test]
        public void EditedGridIsOneUndoStep()
        {
            SpriteSheetExtractor window = CreateGridWindow(
                $"{Root}/{nameof(EditedGridIsOneUndoStep)}"
            );
            Undo.IncrementCurrentGroup();

            EditSetting(window, nameof(SpriteSheetExtractor._gridColumns), 4);
            Assert.That(window._gridColumns, Is.EqualTo(4));

            Undo.PerformUndo();
            Assert.That(window._gridColumns, Is.EqualTo(2));
            window.ExtractSelectedSprites();
            string folder = $"{Root}/{nameof(EditedGridIsOneUndoStep)}";
            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(4));
            _ = ReadPixels($"{folder}/Sheet_000.png", out int width, out int height);
            Assert.That(new[] { width, height }, Is.EqualTo(new[] { 32, 32 }));
        }

        [TestCase(false, false, TestName = "GridUndo.HiddenPreview.OverlayOff")]
        [TestCase(false, true, TestName = "GridUndo.HiddenPreview.OverlayOn")]
        [TestCase(true, false, TestName = "GridUndo.OpenPreview.OverlayOff")]
        [TestCase(true, true, TestName = "GridUndo.OpenPreview.OverlayOn")]
        public void UndoAndRedoRebuildTheGridBeforeRepaint(bool expanded, bool overlay)
        {
            string folder =
                $"{Root}/{nameof(UndoAndRedoRebuildTheGridBeforeRepaint)}{expanded}{overlay}";
            SpriteSheetExtractor window = CreateGridWindow(folder);
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            window._showOverlay = overlay;
            sheet._sourcePreviewExpanded = expanded;
            SpriteSheetExtractor.SpriteSheetEntry independent = SheetEntry(
                sheet._assetPath,
                new Rect(0, 0, 32, 32)
            );
            independent._texture = sheet._texture;
            independent._isSelected = false;
            window.InitializeOverridesFromGlobal(independent);
            independent._useGlobalSettings = false;
            independent._lastCacheKey = window.GetBoundsCacheKey(independent);
            List<SpriteSheetExtractor.SpriteEntryData> choices = independent._sprites;
            choices[0]._isSelected = false;
            window._discoveredSheets.Add(independent);
            Undo.IncrementCurrentGroup();

            EditSetting(window, nameof(SpriteSheetExtractor._gridColumns), 4);
            AssertGridBeforeAndAfterRepaint(window, sheet, 4);
            Undo.PerformUndo();
            AssertGridFiles(window, folder, "Undo", 2);
            AssertGridBeforeAndAfterRepaint(window, sheet, 2);
            Undo.PerformRedo();
            AssertGridFiles(window, folder, "Redo", 4);
            AssertGridBeforeAndAfterRepaint(window, sheet, 4);
            Assert.That(independent._sprites, Is.SameAs(choices));
            Assert.IsFalse(choices[0]._isSelected);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EditingTheGlobalModePreservesIndependentSpriteChoices(bool resize)
        {
            SpriteSheetExtractor window = CreateGridWindow(
                $"{Root}/{nameof(EditingTheGlobalModePreservesIndependentSpriteChoices)}{resize}"
            );
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            sheet._isExpanded = false;
            window._paddingLeft = 4;
            SpriteSheetExtractor.SpriteSheetEntry independent = SheetEntry(
                sheet._assetPath,
                new Rect(0, 32, 32, 32)
            );
            independent._texture = sheet._texture;
            independent._isExpanded = false;
            window.InitializeOverridesFromGlobal(independent);
            independent._useGlobalSettings = false;
            independent._lastCacheKey = window.GetBoundsCacheKey(independent);
            window._discoveredSheets.Add(independent);
            SpriteSheetExtractor.SpriteEntryData choice = independent._sprites[0];
            choice._isSelected = false;
            choice._usePivotOverride = true;
            choice._pivotModeOverride = PivotMode.Custom;
            choice._customPivotOverride = new Vector2(0.25f, 0.75f);

            Undo.IncrementCurrentGroup();
            window._serializedObject.Update();
            window
                ._serializedObject.FindProperty(nameof(SpriteSheetExtractor._extractionMode))
                .intValue = (int)SpriteSheetExtractor.ExtractionMode.PaddedGrid;
            if (resize)
            {
                window
                    ._serializedObject.FindProperty(nameof(SpriteSheetExtractor._previewSizeMode))
                    .intValue = (int)SpriteSheetExtractor.PreviewSizeMode.Size24;
            }

            PaintAndCheck(4);
            Undo.PerformUndo();
            window._serializedObject.Update();
            PaintAndCheck(0);
            Undo.PerformRedo();
            window._serializedObject.Update();
            PaintAndCheck(4);

            void PaintAndCheck(int padding)
            {
                Assert.IsFalse(TestIMGUIExecutor.Run(window.DrawPreviewSection).MoveNext());
                window.ApplySettings();
                // Run only the callbacks scheduled by this window.
                if (EditorApplication.delayCall != null)
                {
                    foreach (Delegate callback in EditorApplication.delayCall.GetInvocationList())
                    {
                        if (ReferenceEquals(callback.Target, window))
                        {
                            EditorApplication.CallbackFunction refresh =
                                (EditorApplication.CallbackFunction)callback;
                            EditorApplication.delayCall -= refresh;
                            refresh();
                        }
                    }
                }
                Assert.IsFalse(window._previewRegenerationScheduled);
                Assert.That(
                    sheet._sprites[0]._rect,
                    Is.EqualTo(new Rect(padding, 32, 32 - padding, 32))
                );
                Assert.That(independent._sprites[0], Is.SameAs(choice));
                Assert.IsFalse(choice._isSelected);
                Assert.IsTrue(choice._usePivotOverride);
                Assert.That(choice._customPivotOverride, Is.EqualTo(new Vector2(0.25f, 0.75f)));
                if (resize)
                {
                    Assert.That(choice._previewTexture.width, Is.EqualTo(padding == 0 ? 32 : 24));
                }
            }
        }

        [Test]
        public void UndoAndRedoRestoreTheSortOrderBeforeRepaint()
        {
            SpriteSheetExtractor window = CreateGridWindow(
                $"{Root}/{nameof(UndoAndRedoRestoreTheSortOrderBeforeRepaint)}"
            );
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            List<SpriteSheetExtractor.SpriteEntryData> original = sheet._sprites;
            Assert.That(window.GetSortedSprites(sheet)[0], Is.SameAs(original[0]));
            Undo.IncrementCurrentGroup();
            window._serializedObject.Update();
            window._serializedObject.FindProperty(nameof(SpriteSheetExtractor._sortMode)).intValue =
                (int)SpriteSheetExtractor.SortMode.Reversed;
            window.ApplySettings();
            Assert.That(window.GetSortedSprites(sheet)[0], Is.SameAs(original[3]));

            Undo.PerformUndo();
            Assert.That(window.GetSortedSprites(sheet)[0], Is.SameAs(original[0]));
            Undo.PerformRedo();
            Assert.That(window.GetSortedSprites(sheet)[0], Is.SameAs(original[3]));
            Assert.That(sheet._sprites, Is.SameAs(original));
        }

        [Test]
        public void UndoingANameChangeDoesNotRebuildTheGrid()
        {
            SpriteSheetExtractor window = CreateGridWindow(
                $"{Root}/{nameof(UndoingANameChangeDoesNotRebuildTheGrid)}"
            );
            SpriteSheetExtractor.SpriteSheetEntry sheet = window._discoveredSheets[0];
            List<SpriteSheetExtractor.SpriteEntryData> choices = sheet._sprites;
            choices[0]._isSelected = false;
            window.InvalidateEntry(sheet);
            Undo.IncrementCurrentGroup();
            window._serializedObject.Update();
            window
                ._serializedObject.FindProperty(nameof(SpriteSheetExtractor._namingPrefix))
                .stringValue = "Changed";
            window.ApplySettings();

            Undo.PerformUndo();

            Assert.That(window._namingPrefix, Is.Not.EqualTo("Changed"));
            Assert.That(sheet._sprites, Is.SameAs(choices));
            Assert.IsTrue(sheet._needsRegeneration);
            Assert.IsFalse(choices[0]._isSelected);
        }

        [Test]
        public void CorrectedAutomaticGridIsUsedAgain()
        {
            // The detected rows cut these blocks, so the size of the blocks replaces the detected cell.
            Color32[] pixels = new Color32[64 * 64];
            for (int y = 0; y < 64; ++y)
            {
                for (int x = 0; x < 64; ++x)
                {
                    bool isSprite = (x + 8) % 16 < 12 && (y + 8) % 16 < 12;
                    pixels[y * 64 + x] = isSprite ? new Color32(255, 80, 0, 255) : default;
                }
            }
            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Auto;
            SpriteSheetExtractor.SpriteSheetEntry entry = SheetEntry(Source, default);

            int[][] grids = new int[2][];
            for (int i = 0; i < grids.Length; ++i)
            {
                window.CalculateGridDimensions(
                    64,
                    64,
                    entry,
                    pixels,
                    out int columns,
                    out int rows,
                    out int cellWidth,
                    out int cellHeight
                );
                grids[i] = new[] { columns, rows, cellWidth, cellHeight };
                Assert.That(entry._lastAlgorithmDisplayText, Does.Contain("adjusted"));
            }

            Assert.That(grids[1], Is.EqualTo(grids[0]));
        }

        [TestCase(true, TestName = "SelectedSheet.ChangedAfterFind.NotReplaced")]
        [TestCase(false, TestName = "SelectedSheet.NoSelectedSprites.NotReplaced")]
        public void SelectedSheetThatIsNotExtractedIsNotReplaced(bool changed)
        {
            string folder =
                $"{Root}/{nameof(SelectedSheetThatIsNotExtractedIsNotReplaced)}{changed}";
            string hero = CreateSheet($"{folder}/Hero.png", Color.red);
            string earlier = $"{folder}/Hero_000.png";
            Assert.That(ExtractOne(hero, earlier, new Rect(0, 0, 2, 2)).Errors, Is.Empty);
            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object> { window._outputDirectory };
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.FromMetadata;
            window._overwriteExisting = true;
            window.DiscoverSpriteSheets(generatePreviews: false);
            Assert.That(window._discoveredSheets, Has.Count.EqualTo(2));
            if (changed)
            {
                Texture2D edited = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
                WriteOwnedSheet(
                    earlier,
                    SpriteOutputSource.KeepStamp(edited.EncodeToPNG(), earlier)
                );
                AssetDatabase.ImportAsset(earlier, ImportAssetOptions.ForceUpdate);
                LogAssert.Expect(
                    LogType.Error,
                    new Regex($"{Regex.Escape(earlier)}.*changed after its sprites were found")
                );
            }
            else
            {
                foreach (SpriteSheetExtractor.SpriteSheetEntry entry in window._discoveredSheets)
                {
                    if (string.Equals(entry._assetPath, earlier, StringComparison.Ordinal))
                    {
                        entry._sprites.ForEach(sprite => sprite._isSelected = false);
                    }
                }
            }
            byte[] kept = File.ReadAllBytes(ToFullPath(earlier));

            LogAssert.Expect(LogType.Error, new Regex($"{Regex.Escape(earlier)}.*is a sheet"));
            window.ExtractSelectedSprites();

            Assert.That(File.ReadAllBytes(ToFullPath(earlier)), Is.EqualTo(kept));
        }

        [Test]
        public void SheetFileThatShrankWithoutAnImportIsRefused()
        {
            string folder = $"{Root}/{nameof(SheetFileThatShrankWithoutAnImportIsRefused)}";
            string sheet = CreatePattern($"{folder}/Sheet.tga", 16, 16, out _);
            string output = $"{folder}/Sprite.png";
            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(sheet);
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            Assert.That(importer.isReadable, Is.False);
            Texture2D smaller = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            WriteOwnedSheet(sheet, smaller.EncodeToTGA());

            SpriteSheetExtractionResult result = ExtractOne(sheet, output, new Rect(8, 8, 8, 8));

            Assert.That(result.ExtractedCount, Is.Zero);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain("changed after its import"));
            Assert.That(File.Exists(ToFullPath(output)), Is.False);
            Assert.That(importer.isReadable, Is.False);
        }

        [Test]
        public void VerificationAcceptsOnlyTheSpriteOfTheRequest()
        {
            string folder = $"{Root}/{nameof(VerificationAcceptsOnlyTheSpriteOfTheRequest)}";
            string sheet = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string otherSheet = CreateSheet($"{folder}/B/Hero.png", Color.blue);
            string unknown = CreateSheet($"{folder}/Unknown.png", Color.green);
            string output = $"{folder}/Hero_000.png";
            Rect rect = new(0, 0, 1, 1);
            Assert.That(ExtractOne(sheet, output, rect).Errors, Is.Empty);

            (string source, string file, Rect rect, string expected)[] cases =
            {
                (sheet, output, rect, null),
                (sheet, output, new Rect(1, 1, 1, 1), "holds another sprite"),
                (otherSheet, output, rect, sheet),
                (sheet, unknown, rect, "nothing shows"),
                (sheet, $"{folder}/Missing.png", rect, "does not exist"),
            };
            foreach ((string source, string file, Rect part, string expected) in cases)
            {
                bool verified = SpriteSheetExtractionAPI.TryVerifyOutput(
                    new SpriteSheetExtractionRequest(source, file, part, default, default),
                    out string error
                );

                Assert.That(verified, Is.EqualTo(expected == null), error);
                if (expected == null)
                {
                    Assert.IsTrue(error == null, error);
                }
                else
                {
                    Assert.That(error, Does.Contain(expected));
                }
            }
        }

        [Test]
        public void OverwriteWarnsWhenAFileGetsAnotherPartOfItsSheet()
        {
            Rect first = new(0, 0, 1, 1);
            Rect second = new(1, 1, 1, 1);
            Assert.That(ExtractOne(Source, Output, first).Warnings, Is.Empty);
            Assert.That(ExtractOne(Source, Output, first, overwrite: true).Warnings, Is.Empty);

            SpriteSheetExtractionResult moved = ExtractOne(Source, Output, second, overwrite: true);

            Assert.That(moved.Errors, Is.Empty);
            Assert.That(moved.ExtractedCount, Is.EqualTo(1));
            Assert.That(moved.Warnings, Has.Count.EqualTo(1));
            Assert.That(moved.Warnings[0], Does.Contain(Output).And.Contain(Source));
            Assert.That(ExtractOne(Source, Output, second, overwrite: true).Warnings, Is.Empty);
        }

        [Test]
        public void OtherMaxSizeStillFindsTheSameSprite()
        {
            string folder = $"{Root}/{nameof(OtherMaxSizeStillFindsTheSameSprite)}";
            string sheet = CreatePattern($"{folder}/A/Sheet.png", 64, 64, out _);
            string output = $"{folder}/Sheet_000.png";
            Assert.That(ExtractOne(sheet, output, new Rect(32, 0, 32, 64)).Errors, Is.Empty);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.maxTextureSize = 32;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();

            Assert.That(
                SpriteSheetExtractionAPI.TryVerifyOutput(
                    new SpriteSheetExtractionRequest(
                        sheet,
                        output,
                        new Rect(16, 0, 16, 32),
                        default,
                        default
                    ),
                    out string error
                ),
                Is.True,
                error
            );
            SpriteSheetExtractionResult replaced = ExtractOne(
                sheet,
                output,
                new Rect(16, 0, 16, 32),
                overwrite: true
            );
            Assert.That(replaced.Errors, Is.Empty);
            Assert.That(replaced.Warnings, Is.Empty);
        }

        [TestCase(false, TestName = "EditedInPlace.Resized.KeepsItsSheet")]
        [TestCase(true, TestName = "EditedInPlace.Cropped.KeepsItsSheet")]
        public void ExtractedSpriteThatIsEditedInPlaceKeepsItsSheet(bool crop)
        {
            string folder =
                $"{Root}/{nameof(ExtractedSpriteThatIsEditedInPlaceKeepsItsSheet)}{crop}";
            string sheet = $"{folder}/A/Sheet.png";
            Color32[] pixels = new Color32[16 * 16];
            pixels[8 * 16 + 8] = new Color32(255, 0, 0, 255);
            TextureImporter importer = WriteSheet(sheet, 16, 16, pixels);
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            string output = $"{folder}/Sprite.png";
            Rect rect = new(0, 0, 16, 16);
            Assert.That(ExtractOne(sheet, output, rect).Errors, Is.Empty);
            // The record of the editor session stays with the old path, so only the stamp is left.
            string moved = $"{folder}/Moved.png";
            Assert.That(OwnsRoot, Is.True, Root);
            Assert.That(AssetDatabase.MoveAsset(output, moved), Is.Empty);
            byte[] extracted = File.ReadAllBytes(ToFullPath(moved));

            if (crop)
            {
                SpriteCropperAPI.CropResult cropped = SpriteCropperAPI.Crop(
                    moved,
                    new SpriteCropperAPI.CropOptions { OverwriteOriginals = true }
                );
                Assert.That(
                    cropped.Status,
                    Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                    cropped.Error
                );
            }
            else
            {
                Assert.That(
                    TextureResizerAPI.TryResizeTextures(
                        new[] { AssetDatabase.LoadAssetAtPath<Texture2D>(moved) },
                        null,
                        1,
                        TextureResizerWizard.ResizeAlgorithm.Point,
                        1,
                        1f,
                        1f,
                        null,
                        false
                    ),
                    Is.True
                );
            }

            Assert.That(File.ReadAllBytes(ToFullPath(moved)), Is.Not.EqualTo(extracted));
            Assert.That(
                SpriteSheetExtractionAPI.TryVerifyOutput(
                    new SpriteSheetExtractionRequest(sheet, moved, rect, default, default),
                    out string error
                ),
                Is.True,
                error
            );
        }

        [TestCase(TextureImporterType.Sprite, 100, 60, TestName = "ResizedSheet.Shrunk.WholeFile")]
        [TestCase(TextureImporterType.Default, 56, 20, TestName = "ResizedSheet.Default.WholeFile")]
        public void ResizedSheetWithOtherProportionsIsExtractedFromItsFile(
            TextureImporterType textureType,
            int width,
            int height
        )
        {
            string folder =
                $"{Root}/{nameof(ResizedSheetWithOtherProportionsIsExtractedFromItsFile)}{textureType}";
            string sheet = CreatePattern(
                $"{folder}/Sheet.png",
                width,
                height,
                out Color32[] pixels
            );
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = textureType;
            importer.maxTextureSize = 64;
            importer.npotScale =
                textureType == TextureImporterType.Default
                    ? TextureImporterNPOTScale.ToNearest
                    : TextureImporterNPOTScale.None;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(sheet);
            Assert.IsTrue(imported != null);
            int importedWidth = imported.width;
            int importedHeight = imported.height;
            Assert.That(importedWidth, Is.EqualTo(64));
            Assert.That(importedHeight, Is.Not.EqualTo(height));
            int split = importedWidth / 2;
            string left = $"{folder}/Left.png";
            string right = $"{folder}/Right.png";

            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                new[]
                {
                    new SpriteSheetExtractionRequest(
                        sheet,
                        left,
                        new Rect(0, 0, split, importedHeight),
                        default,
                        default
                    ),
                    new SpriteSheetExtractionRequest(
                        sheet,
                        right,
                        new Rect(split, 0, importedWidth - split, importedHeight),
                        default,
                        default
                    ),
                }
            );

            Assert.That(result.Errors, Is.Empty);
            Color32[] leftPixels = ReadPixels(left, out int leftWidth, out int leftHeight);
            Color32[] rightPixels = ReadPixels(right, out int rightWidth, out int rightHeight);
            Assert.That(leftWidth + rightWidth, Is.EqualTo(width));
            Assert.That(leftHeight, Is.EqualTo(height));
            Assert.That(rightHeight, Is.EqualTo(height));
            Color32[] joined = new Color32[width * height];
            for (int y = 0; y < height; ++y)
            {
                Array.Copy(leftPixels, y * leftWidth, joined, y * width, leftWidth);
                Array.Copy(rightPixels, y * rightWidth, joined, y * width + leftWidth, rightWidth);
            }
            CollectionAssert.AreEqual(pixels, joined);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExtractedSpriteKeepsTheGammaOfItsSheet(bool ignorePngGamma)
        {
            const int HeaderEnd = 33;
            byte[] gamma = Convert.FromBase64String("AAAABGdBTUEAAYagMeiWXw==");
            string folder =
                $"{Root}/{nameof(ExtractedSpriteKeepsTheGammaOfItsSheet)}{ignorePngGamma}";
            string output = $"{folder}/Sprite.png";
            string sheet = CreatePattern($"{folder}/Sheet.png", 64, 64, out Color32[] pixels);
            List<byte> withGamma = new(File.ReadAllBytes(ToFullPath(sheet)));
            withGamma.InsertRange(HeaderEnd, gamma);
            WriteOwnedSheet(sheet, withGamma.ToArray());
            AssetDatabase.ImportAsset(sheet, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.ignorePngGamma = ignorePngGamma;
            importer.maxTextureSize = 32;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();

            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                new[]
                {
                    new SpriteSheetExtractionRequest(
                        sheet,
                        output,
                        new Rect(0, 0, 32, 32),
                        default,
                        default
                    ),
                }
            );

            Assert.That(result.Errors, Is.Empty);
            string written = BitConverter.ToString(File.ReadAllBytes(ToFullPath(output)));
            Assert.That(written, Does.Contain(BitConverter.ToString(gamma)));
            CollectionAssert.AreEqual(pixels, ReadPixels(output, out _, out _));
            TextureImporter outputImporter = AssetImporter.GetAtPath(output) as TextureImporter;
            Assert.IsTrue(outputImporter != null);
            Assert.That(outputImporter.ignorePngGamma, Is.EqualTo(ignorePngGamma));
        }

        [TestCase(false, "could not be decoded")]
        [TestCase(true, "changed size")]
        public void SheetFileThatDoesNotMatchItsImportIsAnError(bool otherSize, string expected)
        {
            string folder =
                $"{Root}/{nameof(SheetFileThatDoesNotMatchItsImportIsAnError)}{otherSize}";
            string output = $"{folder}/Sprite.png";
            string secondOutput = $"{folder}/Second.png";
            string sheet = CreatePattern($"{folder}/Sheet.png", 64, 64, out _);
            string other = CreatePattern($"{folder}/Other.png", 48, 48, out _);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.maxTextureSize = 32;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            byte[] original = File.ReadAllBytes(ToFullPath(sheet));
            Rect rect = new(0, 0, 8, 8);
            try
            {
                WriteOwnedSheet(
                    sheet,
                    otherSize ? File.ReadAllBytes(ToFullPath(other)) : new byte[] { 1, 2, 3 }
                );

                SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                    new[]
                    {
                        new SpriteSheetExtractionRequest(sheet, output, rect, default, default),
                        new SpriteSheetExtractionRequest(
                            sheet,
                            secondOutput,
                            rect,
                            default,
                            default
                        ),
                    }
                );

                Assert.That(result.ExtractedCount, Is.Zero);
                Assert.That(result.Errors, Has.Count.EqualTo(2));
                foreach (string error in result.Errors)
                {
                    Assert.That(error, Does.Contain(sheet).And.Contain(expected));
                }
                Assert.That(File.Exists(ToFullPath(output)), Is.False);
                Assert.That(File.Exists(ToFullPath(secondOutput)), Is.False);
            }
            finally
            {
                WriteOwnedSheet(sheet, original);
            }
        }

        [TestCase("/", "Hero_000.png", false, false, TestName = "SelectedSheet.SamePath.Kept")]
        [TestCase("/", "Hero_000.png", true, false, TestName = "SelectedSheet.LaterSource.Kept")]
        [TestCase("/", "Hero_000.png", false, true, TestName = "SelectedSheet.NoOverwrite.Kept")]
        [TestCase("//", "Hero_000.png", false, false, TestName = "SelectedSheet.DoubleSlash.Kept")]
        [TestCase("/A/../", "Hero_000.png", false, false, TestName = "SelectedSheet.Dots.Kept")]
        [TestCase("\\", "Hero_000.png", false, false, TestName = "SelectedSheet.Backslash.Kept")]
        [TestCase("/", "hero_000.PNG", false, false, TestName = "SelectedSheet.OtherCase.Kept")]
        public void NoRequestWritesOverASelectedSheet(
            string separator,
            string firstName,
            bool reversed,
            bool skipExisting
        )
        {
            string folder = $"{Root}/{nameof(NoRequestWritesOverASelectedSheet)}";
            string first = CreateSheet($"{folder}/Hero_000.png", Color.red);
            string second = CreateSheet($"{folder}/Hero_001.png", Color.blue);
            byte[] firstBytes = File.ReadAllBytes(ToFullPath(first));
            byte[] secondBytes = File.ReadAllBytes(ToFullPath(second));
            Rect rect = new(0, 0, 1, 1);
            // The first sheet's own requests are invalid, so only its path can protect the file.
            List<SpriteSheetExtractionRequest> requests = new()
            {
                new(folder + separator + firstName, first, default, Vector2.zero, Vector4.zero),
                null,
                new(second, first, rect, Vector2.zero, Vector4.zero),
                new(second, second, rect, Vector2.zero, Vector4.zero),
                new(second, $"{folder}//Hero_001.png", rect, Vector2.zero, Vector4.zero),
            };
            if (reversed)
            {
                requests.Reverse();
            }

            SpriteSheetExtractionResult preview = SpriteSheetExtractionAPI.Extract(
                requests,
                overwriteExisting: !skipExisting,
                dryRun: true
            );
            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                requests,
                overwriteExisting: !skipExisting
            );

            Assert.That(File.ReadAllBytes(ToFullPath(first)), Is.EqualTo(firstBytes));
            Assert.That(File.ReadAllBytes(ToFullPath(second)), Is.EqualTo(secondBytes));
            Assert.That(result.ExtractedCount, Is.Zero);
            Assert.That(result.SkippedCount, Is.Zero);
            Assert.That(result.Errors, Has.Count.EqualTo(requests.Count));
            Assert.That(preview.ExtractedCount, Is.Zero);
            Assert.That(preview.Errors, Is.EqualTo(result.Errors));
        }

        [Test]
        public void SheetAddedByTheProgressCallbackIsNotExtracted()
        {
            string folder = $"{Root}/{nameof(SheetAddedByTheProgressCallbackIsNotExtracted)}";
            string sheet = CreateSheet($"{folder}/Hero_000.png", Color.red);
            byte[] sheetBytes = File.ReadAllBytes(ToFullPath(sheet));
            List<SpriteSheetExtractionRequest> requests = Requests();

            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                requests,
                overwriteExisting: true,
                cancelRequested: (_, _) =>
                {
                    if (requests.Count == 1)
                    {
                        requests.Add(
                            new(Source, sheet, new Rect(0, 0, 1, 1), Vector2.zero, Vector4.zero)
                        );
                    }
                    return false;
                }
            );

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.ExtractedCount, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(ToFullPath(sheet)), Is.EqualTo(sheetBytes));
        }

        [TestCase("Hero_000.png", false)]
        [TestCase("Hero_000.png", true)]
        [TestCase("hero_000.png", true)]
        public void SheetsThatShareAnOutputKeepTheFirstSprite(string secondOutput, bool overwrite)
        {
            string folder = $"{Root}/SharedOutput{(int)secondOutput[0]}{overwrite}";
            string first = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string second = CreateSheet($"{folder}/B/Hero.png", Color.blue);
            string output = $"{folder}/Hero_000.png";
            Rect rect = new(0, 0, 1, 1);
            SpriteSheetExtractionRequest[] requests =
            {
                new(first, output, rect, Vector2.zero, Vector4.zero),
                new(first, output, rect, Vector2.zero, Vector4.zero),
                new(second, $"{folder}/{secondOutput}", rect, Vector2.zero, Vector4.zero),
            };

            SpriteSheetExtractionResult preview = SpriteSheetExtractionAPI.Extract(
                requests,
                overwrite,
                dryRun: true
            );
            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                requests,
                overwrite
            );

            Assert.That(preview.Errors, Is.EqualTo(result.Errors));
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain(first).And.Contain(second));
            Assert.That(result.ExtractedCount, Is.EqualTo(overwrite ? 2 : 1));
            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(1));
            Assert.That(ReadFirstPixel(output), Is.EqualTo(new Color32(255, 0, 0, 255)));
        }

        [Test]
        public void WindowKeepsReferencesToASheetWithTheSameFileName()
        {
            string folder = $"{Root}/{nameof(WindowKeepsReferencesToASheetWithTheSameFileName)}";
            string first = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string second = CreateSheet($"{folder}/B/Hero.png", Color.blue);
            Rect rect = new(0, 0, 2, 2);
            SpriteSheetExtractor window = CreateWindow(
                folder,
                SheetEntry(first, rect),
                SheetEntry(second, rect)
            );
            window._overwriteExisting = true;
            SpriteRenderer firstUser = CreateUser(Prefab, first);
            SpriteRenderer secondUser = CreateUser(SecondPrefab, second);

            LogAssert.Expect(
                LogType.Error,
                new Regex($"{Regex.Escape(second)}.*was not extracted.*{Regex.Escape(first)}")
            );
            window.ExtractSelectedSprites();
            LogAssert.Expect(
                LogType.Error,
                new Regex($"{Regex.Escape(second)}.*were left alone.*{Regex.Escape(first)}")
            );
            window.ReplaceSpriteReferences();

            string output = $"{folder}/Hero_000.png";
            Assert.That(ReadFirstPixel(output), Is.EqualTo(new Color32(255, 0, 0, 255)));
            Assert.That(AssetDatabase.GetAssetPath(firstUser.sprite), Is.EqualTo(output));
            Assert.That(AssetDatabase.GetAssetPath(secondUser.sprite), Is.EqualTo(second));
        }

        [Test]
        public void WindowKeepsReferencesWhenAnOutputCanComeFromTwoSheets()
        {
            string folder =
                $"{Root}/{nameof(WindowKeepsReferencesWhenAnOutputCanComeFromTwoSheets)}";
            string first = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string second = CreateSheet($"{folder}/B/Hero.png", Color.blue);
            _ = CreateSheet($"{folder}/Hero_000.png", Color.green);
            Rect rect = new(0, 0, 2, 2);
            SpriteSheetExtractor window = CreateWindow(
                folder,
                SheetEntry(first, rect),
                SheetEntry(second, rect)
            );
            SpriteRenderer firstUser = CreateUser(Prefab, first);
            SpriteRenderer secondUser = CreateUser(SecondPrefab, second);

            LogAssert.Expect(LogType.Error, new Regex("can come from either"));
            window.ReplaceSpriteReferences();

            Assert.That(AssetDatabase.GetAssetPath(firstUser.sprite), Is.EqualTo(first));
            Assert.That(AssetDatabase.GetAssetPath(secondUser.sprite), Is.EqualTo(second));
        }

        [Test]
        public void WindowKeepsReferencesWhenTheOutputHoldsAnotherPartOfTheSheet()
        {
            string folder =
                $"{Root}/{nameof(WindowKeepsReferencesWhenTheOutputHoldsAnotherPartOfTheSheet)}";
            string sheet = CreateSheet($"{folder}/A/Hero.png", Color.red);
            CreateWindow(folder, SheetEntry(sheet, new Rect(0, 0, 1, 1))).ExtractSelectedSprites();
            SpriteSheetExtractor window = CreateWindow(
                folder,
                SheetEntry(sheet, new Rect(0, 0, 2, 2))
            );
            SpriteRenderer user = CreateUser(Prefab, sheet);

            LogAssert.Expect(LogType.Error, new Regex("holds another sprite from"));
            window.ReplaceSpriteReferences();

            Assert.That(AssetDatabase.GetAssetPath(user.sprite), Is.EqualTo(sheet));
        }

        [Test]
        public void WindowKeepsReferencesToASheetThatWasSlicedAgain()
        {
            string folder = $"{Root}/{nameof(WindowKeepsReferencesToASheetThatWasSlicedAgain)}";
            string sheet = CreateSheet($"{folder}/A/Hero.png", Color.red);
            // The sprite covers the whole sheet now, so the window still holds the old slice.
            SpriteSheetExtractor window = CreateWindow(
                folder,
                SheetEntry(sheet, new Rect(0, 0, 1, 1))
            );
            window.ExtractSelectedSprites();
            SpriteRenderer user = CreateUser(Prefab, sheet);

            LogAssert.Expect(LogType.Error, new Regex("sliced again"));
            window.ReplaceSpriteReferences();

            Assert.That(AssetDatabase.GetAssetPath(user.sprite), Is.EqualTo(sheet));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void WindowNeverMixesTwoSheetsInOneSeries(bool overwrite, bool separateRuns)
        {
            string folder =
                $"{Root}/{nameof(WindowNeverMixesTwoSheetsInOneSeries)}{overwrite}{separateRuns}";
            string shorter = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string longer = CreateSheet($"{folder}/B/Hero.png", Color.blue);
            Rect rect = new(0, 0, 1, 1);
            SpriteSheetExtractor.SpriteSheetEntry shorterEntry = SheetEntry(shorter, rect);
            SpriteSheetExtractor.SpriteSheetEntry longerEntry = SheetEntry(longer, rect);
            longerEntry._sprites.AddRange(SheetEntry(longer, new Rect(1, 0, 1, 1))._sprites);
            longerEntry._sprites.AddRange(SheetEntry(longer, new Rect(1, 1, 1, 1))._sprites);

            LogAssert.Expect(
                LogType.Error,
                new Regex($"{Regex.Escape(longer)}.*was not extracted.*{Regex.Escape(shorter)}")
            );
            if (separateRuns)
            {
                CreateWindow(folder, shorterEntry).ExtractSelectedSprites();
                SpriteSheetExtractor secondWindow = CreateWindow(folder, longerEntry);
                secondWindow._overwriteExisting = overwrite;
                secondWindow.ExtractSelectedSprites();
            }
            else
            {
                SpriteSheetExtractor window = CreateWindow(folder, shorterEntry, longerEntry);
                window._overwriteExisting = overwrite;
                window.ExtractSelectedSprites();
            }

            string output = $"{folder}/Hero_000.png";
            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(1));
            Assert.That(ReadFirstPixel(output), Is.EqualTo(new Color32(255, 0, 0, 255)));
        }

        [TestCase(false, 1, TestName = "UnknownFiles.Overwrite.SheetRefused")]
        [TestCase(true, 1, TestName = "UnknownFiles.AddToThem.SheetRefused")]
        [TestCase(true, 0, TestName = "UnknownFiles.NothingToAdd.Skipped")]
        public void WindowKeepsFilesThatItCannotIdentify(bool skipExisting, int missingFiles)
        {
            string folder =
                $"{Root}/{nameof(WindowKeepsFilesThatItCannotIdentify)}{skipExisting}{missingFiles}";
            string sheet = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string unknown = CreateSheet($"{folder}/Hero_000.png", Color.green);
            byte[] unknownBytes = File.ReadAllBytes(ToFullPath(unknown));
            SpriteSheetExtractor.SpriteSheetEntry entry = SheetEntry(sheet, new Rect(0, 0, 1, 1));
            for (int i = 0; i < missingFiles; ++i)
            {
                entry._sprites.AddRange(SheetEntry(sheet, new Rect(1, 1, 1, 1))._sprites);
            }
            SpriteSheetExtractor window = CreateWindow(folder, entry);
            window._overwriteExisting = !skipExisting;

            if (!skipExisting || 0 < missingFiles)
            {
                LogAssert.Expect(LogType.Error, new Regex("nothing shows that this file came"));
            }
            window.ExtractSelectedSprites();

            Assert.That(File.ReadAllBytes(ToFullPath(unknown)), Is.EqualTo(unknownBytes));
            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(1));
        }

        [Test]
        public void OverwriteReplacesOnlySpritesOfTheSameSheet()
        {
            string folder = $"{Root}/{nameof(OverwriteReplacesOnlySpritesOfTheSameSheet)}";
            string first = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string second = CreateSheet($"{folder}/B/Hero.png", Color.blue);
            string output = $"{folder}/Hero_000.png";
            string unknown = CreateSheet($"{folder}/Hero_001.png", Color.green);
            Rect rect = new(0, 0, 1, 1);
            SpriteSheetExtractionResult extracted = SpriteSheetExtractionAPI.Extract(
                new[] { new SpriteSheetExtractionRequest(first, output, rect, default, default) }
            );
            Assert.That(extracted.Errors, Is.Empty);
            // The editor's own record is gone after a restart, and then only the stamp in the file is left.
            string restored = $"{folder}/Hero_002.png";
            Assert.That(OwnsRoot, Is.True, Root);
            Assert.That(AssetDatabase.MoveAsset(output, restored), Is.Empty);
            Dictionary<string, byte[]> before = new()
            {
                { restored, File.ReadAllBytes(ToFullPath(restored)) },
                { unknown, File.ReadAllBytes(ToFullPath(unknown)) },
            };

            SpriteSheetExtractionResult refused = SpriteSheetExtractionAPI.Extract(
                new[]
                {
                    new SpriteSheetExtractionRequest(second, restored, rect, default, default),
                    new SpriteSheetExtractionRequest(first, unknown, rect, default, default),
                },
                overwriteExisting: true
            );

            Assert.That(refused.ExtractedCount, Is.Zero);
            Assert.That(refused.Errors, Has.Count.EqualTo(2));
            Assert.That(refused.Errors[0], Does.Contain(restored).And.Contain(first));
            Assert.That(refused.Errors[1], Does.Contain(unknown).And.Contain("nothing shows"));
            foreach (KeyValuePair<string, byte[]> file in before)
            {
                Assert.That(File.ReadAllBytes(ToFullPath(file.Key)), Is.EqualTo(file.Value));
            }

            CreateSheet(first, Color.white);
            SpriteSheetExtractionResult replaced = SpriteSheetExtractionAPI.Extract(
                new[] { new SpriteSheetExtractionRequest(first, restored, rect, default, default) },
                overwriteExisting: true
            );
            Assert.That(replaced.Errors, Is.Empty);
            Assert.That(replaced.ExtractedCount, Is.EqualTo(1));
            Assert.That(ReadFirstPixel(restored), Is.EqualTo(new Color32(255, 255, 255, 255)));
        }

        [Test]
        public void OverwriteKeepsAFileThatTookThePlaceOfAnExtractedSprite()
        {
            SpriteSheetExtractionResult extracted = SpriteSheetExtractionAPI.Extract(Requests());
            Assert.That(extracted.Errors, Is.Empty);
            Assert.That(DeleteOwnedOutput(Output), Is.True);
            string folder =
                $"{Root}/{nameof(OverwriteKeepsAFileThatTookThePlaceOfAnExtractedSprite)}";
            string mine = CreateSheet($"{folder}/Mine.png", Color.green);
            Assert.That(OwnsRoot, Is.True, Root);
            Assert.That(AssetDatabase.MoveAsset(mine, Output), Is.Empty);
            byte[] ownArt = File.ReadAllBytes(ToFullPath(Output));

            SpriteSheetExtractionResult refused = SpriteSheetExtractionAPI.Extract(
                Requests(),
                overwriteExisting: true
            );

            Assert.That(refused.ExtractedCount, Is.Zero);
            Assert.That(refused.Errors, Has.Count.EqualTo(1));
            Assert.That(File.ReadAllBytes(ToFullPath(Output)), Is.EqualTo(ownArt));
        }

        [Test]
        public void OverwriteKeepsAPictureThatAnotherProgramSavedOverAnExtractedSprite()
        {
            Assert.That(SpriteSheetExtractionAPI.Extract(Requests()).Errors, Is.Empty);
            // The editor still has its record of this path, but the picture lost its stamp.
            CreateSheet(Output, Color.green);
            byte[] ownArt = File.ReadAllBytes(ToFullPath(Output));

            SpriteSheetExtractionResult refused = SpriteSheetExtractionAPI.Extract(
                Requests(),
                overwriteExisting: true
            );

            Assert.That(refused.ExtractedCount, Is.Zero);
            Assert.That(refused.Errors, Has.Count.EqualTo(1));
            Assert.That(refused.Errors[0], Does.Contain("nothing shows"));
            Assert.That(File.ReadAllBytes(ToFullPath(Output)), Is.EqualTo(ownArt));
        }

        [Test]
        public void WindowDoesNotAddToANumberedSeriesThatItCannotIdentify()
        {
            string folder =
                $"{Root}/{nameof(WindowDoesNotAddToANumberedSeriesThatItCannotIdentify)}";
            string sheet = CreateSheet($"{folder}/A/Hero.png", Color.red);
            string unknown = CreateSheet($"{folder}/Hero_005.png", Color.green);
            SpriteSheetExtractor window = CreateWindow(
                folder,
                SheetEntry(sheet, new Rect(0, 0, 1, 1))
            );
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(unknown)));

            window.ExtractSelectedSprites();

            Assert.That(Directory.GetFiles(ToFullPath(folder), "*.png"), Has.Length.EqualTo(1));
        }

        [Test]
        public void SheetThatIsResizedBetweenRequestsIsReadAgain()
        {
            string folder = $"{Root}/{nameof(SheetThatIsResizedBetweenRequestsIsReadAgain)}";
            string sheet = CreatePattern($"{folder}/Sheet.png", 64, 64, out _);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.maxTextureSize = 32;
            importer.SaveAndReimport();
            string firstOutput = $"{folder}/First.png";
            string secondOutput = $"{folder}/Second.png";
            Rect rect = new(0, 0, 16, 16);

            SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(
                new[]
                {
                    new SpriteSheetExtractionRequest(sheet, firstOutput, rect, default, default),
                    new SpriteSheetExtractionRequest(sheet, secondOutput, rect, default, default),
                },
                cancelRequested: (index, _) =>
                {
                    if (index == 1)
                    {
                        importer.maxTextureSize = 64;
                        importer.SaveAndReimport();
                    }
                    return false;
                }
            );

            Assert.That(result.Errors, Is.Empty);
            _ = ReadPixels(firstOutput, out int firstWidth, out _);
            _ = ReadPixels(secondOutput, out int secondWidth, out _);
            Assert.That(firstWidth, Is.EqualTo(32));
            Assert.That(secondWidth, Is.EqualTo(16));
        }

        [Test]
        public void PublishSkipsOutputCreatedAfterPathSelection()
        {
            string stagedPath = Path.GetTempFileName();
            string destinationPath = stagedPath + ".png";
            byte[] stagedBytes = { 1, 2, 3 };
            byte[] occupantBytes = { 4, 5, 6 };
            bool ownsDestination = false;
            try
            {
                File.WriteAllBytes(stagedPath, stagedBytes);
                using (
                    FileStream occupant = DurableFile.OpenStagingStream(
                        destinationPath,
                        useAsync: false
                    )
                )
                {
                    ownsDestination = true;
                    occupant.Write(occupantBytes, 0, occupantBytes.Length);
                }

                Assert.That(
                    SpriteSheetExtractionAPI.TryPublishNewFile(stagedPath, destinationPath, out _),
                    Is.False
                );
                Assert.That(File.ReadAllBytes(destinationPath), Is.EqualTo(occupantBytes));
                Assert.That(File.ReadAllBytes(stagedPath), Is.EqualTo(stagedBytes));
            }
            finally
            {
                File.Delete(stagedPath);
                if (ownsDestination)
                {
                    File.Delete(destinationPath);
                }
            }
        }

        [Test]
        public void ConcurrentPublishKeepsFirstCompletedOutput()
        {
            string firstStage = Path.GetTempFileName();
            string secondStage = Path.GetTempFileName();
            string destinationPath = firstStage + ".png";
            byte[] firstBytes = { 1, 2, 3 };
            byte[] secondBytes = { 4, 5, 6 };
            bool firstPublished = false;
            bool secondPublished = false;
            using ManualResetEventSlim start = new(false);
            try
            {
                File.WriteAllBytes(firstStage, firstBytes);
                File.WriteAllBytes(secondStage, secondBytes);

                Task first = Task.Run(() =>
                {
                    start.Wait();
                    firstPublished = SpriteSheetExtractionAPI.TryPublishNewFile(
                        firstStage,
                        destinationPath,
                        out _
                    );
                });
                Task second = Task.Run(() =>
                {
                    start.Wait();
                    secondPublished = SpriteSheetExtractionAPI.TryPublishNewFile(
                        secondStage,
                        destinationPath,
                        out _
                    );
                });
                start.Set();
                Task.WaitAll(first, second);

                Assert.That(firstPublished, Is.Not.EqualTo(secondPublished));
                CollectionAssert.AreEqual(
                    firstPublished ? firstBytes : secondBytes,
                    File.ReadAllBytes(destinationPath)
                );
                Assert.That(File.Exists(firstPublished ? firstStage : secondStage), Is.False);
                Assert.That(File.Exists(firstPublished ? secondStage : firstStage), Is.True);
            }
            finally
            {
                File.Delete(firstStage);
                File.Delete(secondStage);
                if (firstPublished || secondPublished)
                {
                    File.Delete(destinationPath);
                }
            }
        }

        [Test]
        public void FailedPublishRemovesStagedFileAndRestoresReadability()
        {
            string outputPath = ToFullPath(Output);
            Directory.CreateDirectory(outputPath);
            int initialFileCount = Directory.GetFiles(ToFullPath(Root)).Length;
            try
            {
                SpriteSheetExtractionResult result = SpriteSheetExtractionAPI.Extract(Requests());

                Assert.That(result.ExtractedCount, Is.Zero);
                Assert.That(result.SkippedCount, Is.Zero);
                Assert.That(result.Errors, Is.Not.Empty);
                Assert.That(
                    Directory.GetFiles(ToFullPath(Root)).Length,
                    Is.EqualTo(initialFileCount)
                );
                TextureImporter importer = AssetImporter.GetAtPath(Source) as TextureImporter;
                Assert.IsTrue(importer != null);
                Assert.That(importer.isReadable, Is.False);
            }
            finally
            {
                Assert.That(OwnsRoot, Is.True, Root);
                Directory.Delete(outputPath);
            }
        }

        [Test]
        public void PublishedOutputSurvivesAnActualStagingCleanupFailure()
        {
            string root = Path.Combine(
                Application.temporaryCachePath,
                Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            try
            {
                string outputPath = Path.Combine(root, "output.txt");
                File.WriteAllText(outputPath, "published");
                string stagedDirectory = Path.Combine(root, "staged");
                Directory.CreateDirectory(stagedDirectory);
                Exception warning = ExclusiveFilePublisher.RemoveStagedFileAfterPublication(
                    stagedDirectory,
                    outputPath
                );
                Assert.IsInstanceOf<IOException>(warning);
                StringAssert.Contains("Published", warning.Message);
                Assert.AreEqual("published", File.ReadAllText(outputPath));
                Assert.IsTrue(Directory.Exists(stagedDirectory));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void WindowExtractionUsesExplicitPipeline()
        {
            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            window._outputDirectory = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(Root);
            window._namingPrefix = "window";
            window._discoveredSheets = new List<SpriteSheetExtractor.SpriteSheetEntry>
            {
                new()
                {
                    _assetPath = Source,
                    _isSelected = true,
                    _sprites = new List<SpriteSheetExtractor.SpriteEntryData>
                    {
                        new()
                        {
                            _originalName = "first",
                            _rect = new Rect(0, 0, 1, 1),
                            _isSelected = true,
                        },
                    },
                },
            };

            window.ExtractSelectedSprites();

            Assert.That(File.Exists(ToFullPath(WindowOutput)), Is.True);
            TextureImporter importer = AssetImporter.GetAtPath(WindowOutput) as TextureImporter;
            Assert.IsTrue(importer != null);
            Assert.That(importer.textureType, Is.EqualTo(TextureImporterType.Sprite));
        }

        [Test]
        public void MissingSheetConfigClearsLoadedState()
        {
            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            SpriteSheetExtractor.SpriteSheetEntry entry = new()
            {
                _assetPath = Root + "/missing-config.png",
                _configLoaded = true,
                _configStale = true,
                _loadedConfig = new SpriteSheetConfig(),
            };
            Assert.That(
                File.Exists(ToFullPath(SpriteSheetConfig.GetConfigPath(entry._assetPath))),
                Is.False
            );

            Assert.That(window.LoadConfig(entry), Is.False);
            Assert.That(entry._configLoaded, Is.False);
            Assert.That(entry._configStale, Is.False);
            Assert.That(entry._loadedConfig, Is.Null);
        }

        [TestCase(null, "", TestName = "ConfigPath.Null.Empty")]
        [TestCase("", "", TestName = "ConfigPath.Empty.Empty")]
        [TestCase(" ", "", TestName = "ConfigPath.Space.Empty")]
        [TestCase("\t\r\n", "", TestName = "ConfigPath.ControlWhitespace.Empty")]
        [TestCase("\u2003\u00a0", "", TestName = "ConfigPath.UnicodeWhitespace.Empty")]
        [TestCase(
            "Assets/source.png",
            "Assets/source.png.spritesheet.json",
            TestName = "ConfigPath.Normal.ExactSuffix"
        )]
        [TestCase(
            " Assets/source.png ",
            " Assets/source.png .spritesheet.json",
            TestName = "ConfigPath.Padded.ExactSuffix"
        )]
        [TestCase(
            "Assets/source sheet.png",
            "Assets/source sheet.png.spritesheet.json",
            TestName = "ConfigPath.InteriorSpace.ExactSuffix"
        )]
        public void ConfigPathRejectsBlankAndPreservesNonblankText(
            string texturePath,
            string expected
        )
        {
            Assert.That(SpriteSheetConfig.GetConfigPath(texturePath), Is.EqualTo(expected));
        }

        [TestCase(null, TestName = "ConfigEntry.NullPath.Unchanged")]
        [TestCase("", TestName = "ConfigEntry.EmptyPath.Unchanged")]
        [TestCase(" ", TestName = "ConfigEntry.SpacePath.Unchanged")]
        [TestCase("\t\r\n", TestName = "ConfigEntry.ControlWhitespacePath.Unchanged")]
        [TestCase("\u2003\u00a0", TestName = "ConfigEntry.UnicodeWhitespacePath.Unchanged")]
        public void BlankConfigEntryRoutesPreserveStateAndProjectSidecars(string texturePath)
        {
            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            SpriteSheetConfig config = new()
            {
                expectedSpriteCount = 7,
                textureContentHash = "seeded",
            };
            string configJson = Serializer.JsonStringify(config);
            SpriteSheetExtractor.SpriteSheetEntry entry = new()
            {
                _assetPath = texturePath,
                _loadedConfig = config,
                _configLoaded = true,
                _configStale = true,
                _useGlobalSettings = false,
                _pivotModeOverride = PivotMode.Custom,
                _customPivotOverride = new Vector2(0.25f, 0.75f),
                _autoDetectionAlgorithmOverride = AutoDetectionAlgorithm.UniformGrid,
                _expectedSpriteCountOverride = 7,
                _snapToTextureDivisorOverride = false,
            };
            Dictionary<string, byte[]> sidecars = SnapshotProjectRootConfigSidecars();

            Assert.That(window.SaveConfig(entry), Is.False);
            AssertConfigEntryUnchanged(entry, texturePath, config, configJson, sidecars);
            Assert.That(window.LoadConfig(entry), Is.False);
            AssertConfigEntryUnchanged(entry, texturePath, config, configJson, sidecars);
            Assert.DoesNotThrow(() => window.TryAutoLoadConfig(entry));
            AssertConfigEntryUnchanged(entry, texturePath, config, configJson, sidecars);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void NullConfigEntryRoutesReturnWithoutLogging()
        {
            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            Assert.That(window.SaveConfig(null), Is.False);
            Assert.That(window.LoadConfig(null), Is.False);
            Assert.DoesNotThrow(() => window.TryAutoLoadConfig(null));
            LogAssert.NoUnexpectedReceived();
        }

        [TestCase(false, TestName = "AutoLoad.InvalidRelativePath.PreservesState")]
        [TestCase(true, TestName = "AutoLoad.InvalidAbsolutePath.PreservesState")]
        public void AutoLoadInvalidPathLogsAndPreservesState(bool absolutePath)
        {
            string texturePath = Root + "/bad\0.png";
            if (absolutePath)
            {
                texturePath = ToFullPath(Root) + "/bad\0.png";
            }
            AssertAutoLoadPreservesState(texturePath, true, true);
        }

        [TestCase(true, TestName = "AutoLoad.MissingSidecar.LoadedStateUnchanged")]
        [TestCase(false, TestName = "AutoLoad.MissingSidecar.UnloadedStateUnchanged")]
        public void AutoLoadMissingSidecarPreservesState(bool loaded)
        {
            string texturePath = Root + "/missing auto-load.png";
            Assert.That(
                File.Exists(ToFullPath(SpriteSheetConfig.GetConfigPath(texturePath))),
                Is.False
            );
            AssertAutoLoadPreservesState(texturePath, loaded, false);
        }

        [Test]
        public void AutoLoadExistingSidecarWithSpacesLoadsWithoutChangingBytes()
        {
            string folder = Root + "/auto load with spaces";
            string texturePath = folder + "/source sheet.png";
            string configPath = ToFullPath(SpriteSheetConfig.GetConfigPath(texturePath));
            Assert.That(Directory.Exists(ToFullPath(folder)), Is.False);
            AssetDatabase.CreateFolder(Root, "auto load with spaces");
            try
            {
                File.Copy(ToFullPath(Source), ToFullPath(texturePath));
                SpriteSheetConfig config = new()
                {
                    pivotMode = PivotMode.Custom,
                    customPivot = new Vector2(0.25f, 0.75f),
                    algorithm = (int)AutoDetectionAlgorithm.UniformGrid,
                    expectedSpriteCount = 7,
                    snapToTextureDivisor = false,
                    textureContentHash = " ",
                };
                string json = Serializer.JsonStringify(config);
                Assert.That(OwnsRoot, Is.True, Root);
                File.WriteAllText(configPath, json);
                byte[] configBytes = File.ReadAllBytes(configPath);
                byte[] textureBytes = File.ReadAllBytes(ToFullPath(texturePath));
                SpriteSheetExtractor window = Track(
                    ScriptableObject.CreateInstance<SpriteSheetExtractor>()
                );
                SpriteSheetExtractor.SpriteSheetEntry entry = new() { _assetPath = texturePath };
                Assert.That(entry._loadedConfig, Is.Null);
                Assert.That(entry._configLoaded, Is.False);
                window.TryAutoLoadConfig(entry);
                Assert.That(entry._loadedConfig, Is.Not.Null);
                Assert.That(Serializer.JsonStringify(entry._loadedConfig), Is.EqualTo(json));
                Assert.That(entry._assetPath, Is.EqualTo(texturePath));
                Assert.That(entry._configLoaded, Is.True);
                Assert.That(entry._configStale, Is.True);
                Assert.That(entry._useGlobalSettings, Is.False);
                Assert.That(entry._pivotModeOverride, Is.EqualTo(PivotMode.Custom));
                Assert.That(entry._customPivotOverride, Is.EqualTo(config.customPivot));
                Assert.That(
                    entry._autoDetectionAlgorithmOverride,
                    Is.EqualTo(AutoDetectionAlgorithm.UniformGrid)
                );
                Assert.That(entry._expectedSpriteCountOverride, Is.EqualTo(7));
                Assert.That(entry._snapToTextureDivisorOverride, Is.False);
                Assert.That(File.ReadAllBytes(configPath), Is.EqualTo(configBytes));
                Assert.That(File.ReadAllBytes(ToFullPath(texturePath)), Is.EqualTo(textureBytes));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                DeleteOwnedOutput(folder);
            }
        }

        [Test]
        public void ConfigRoundTripPreservesSettingsForTexturePathWithSpaces()
        {
            string folder = Root + "/folder with spaces";
            string texturePath = folder + "/source sheet.png";
            string configPath = texturePath + "." + SpriteSheetConfig.FileExtension;
            Assert.That(Directory.Exists(ToFullPath(folder)), Is.False);
            AssetDatabase.CreateFolder(Root, "folder with spaces");
            try
            {
                File.Copy(ToFullPath(Source), ToFullPath(texturePath));
                SpriteSheetExtractor window = Track(
                    ScriptableObject.CreateInstance<SpriteSheetExtractor>()
                );
                SpriteSheetExtractor.SpriteSheetEntry saved = new()
                {
                    _assetPath = texturePath,
                    _useGlobalSettings = false,
                    _pivotModeOverride = PivotMode.Custom,
                    _customPivotOverride = new Vector2(0.25f, 0.75f),
                    _autoDetectionAlgorithmOverride = AutoDetectionAlgorithm.UniformGrid,
                    _expectedSpriteCountOverride = 4,
                    _snapToTextureDivisorOverride = false,
                };
                Assert.That(SpriteSheetConfig.GetConfigPath(texturePath), Is.EqualTo(configPath));
                Assert.That(window.SaveConfig(saved), Is.True);
                Assert.That(File.Exists(ToFullPath(configPath)), Is.True);
                byte[] body = JsonSerializer.SerializeToUtf8Bytes(
                    saved._loadedConfig,
                    Serializer.CreatePrettyJsonOptions()
                );
                byte[] preamble = Encoding.UTF8.GetPreamble();
                byte[] expected = new byte[preamble.Length + body.Length];
                preamble.CopyTo(expected, 0);
                body.CopyTo(expected, preamble.Length);
                string fullPath = ToFullPath(configPath);
                CollectionAssert.AreEqual(expected, File.ReadAllBytes(fullPath));
                string savedJson = Serializer.JsonStringify(saved._loadedConfig);
                SpriteSheetExtractor.SpriteSheetEntry loaded = new() { _assetPath = texturePath };
                Assert.That(window.LoadConfig(loaded), Is.True);
                CollectionAssert.AreEqual(expected, File.ReadAllBytes(fullPath));
                Assert.That(Serializer.JsonStringify(loaded._loadedConfig), Is.EqualTo(savedJson));
                Assert.That(loaded._assetPath, Is.EqualTo(texturePath));
                Assert.That(loaded._configLoaded, Is.True);
                Assert.That(loaded._configStale, Is.False);
                Assert.That(loaded._useGlobalSettings, Is.False);
                Assert.That(loaded._pivotModeOverride, Is.EqualTo(PivotMode.Custom));
                Assert.That(loaded._customPivotOverride, Is.EqualTo(new Vector2(0.25f, 0.75f)));
                Assert.That(
                    loaded._autoDetectionAlgorithmOverride,
                    Is.EqualTo(AutoDetectionAlgorithm.UniformGrid)
                );
                Assert.That(loaded._expectedSpriteCountOverride, Is.EqualTo(4));
                Assert.That(loaded._snapToTextureDivisorOverride, Is.False);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                DeleteOwnedOutput(folder);
            }
        }

        [TestCase("1", AutoDetectionAlgorithm.AutoBest, TestName = "WindowSheet.V1.KeepsBytes")]
        [TestCase("2", AutoDetectionAlgorithm.UniformGrid, TestName = "WindowSheet.V2.KeepsBytes")]
        public void WindowLeavesOlderSheetsIntactOnLoadAndFailedSave(
            string version,
            AutoDetectionAlgorithm expectedAlgorithm
        )
        {
            string path = ToFullPath(SpriteSheetConfig.GetConfigPath(Source));
            Assert.IsFalse(File.Exists(path));
            Assert.IsFalse(File.Exists(path + ".meta"));
            string stored =
                "{\"version\":"
                + version
                + ",\"algorithm\":2,\"pivotMode\":\"Custom\",\"expectedSpriteCount\":12,"
                + "\"snapToTextureDivisor\":false,\"extra\":[{}]}";
            try
            {
                Assert.That(OwnsRoot, Is.True, Root);
                File.WriteAllText(path, stored, Encoding.UTF8);
                byte[] original = File.ReadAllBytes(path);
                SpriteSheetExtractor window = Track(
                    ScriptableObject.CreateInstance<SpriteSheetExtractor>()
                );
                SpriteSheetExtractor.SpriteSheetEntry entry = new() { _assetPath = Source };
                Assert.IsTrue(window.LoadConfig(entry));
                SpriteSheetConfig loaded = entry._loadedConfig;
                Assert.AreEqual(SpriteSheetConfig.CurrentVersion, loaded.version);
                Assert.AreEqual(expectedAlgorithm, entry._autoDetectionAlgorithmOverride);
                Assert.AreEqual(12, entry._expectedSpriteCountOverride);
                Assert.That(entry._snapToTextureDivisorOverride, Is.True);
                Assert.IsFalse(entry._useGlobalSettings);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(path));

                entry._customPivotOverride = new Vector2(float.NaN, 0.5f);
                LogAssert.Expect(LogType.Error, new Regex("Failed to save config for"));
                Assert.IsFalse(window.SaveConfig(entry));
                Assert.AreSame(loaded, entry._loadedConfig);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                DeleteOwnedConfig(path);
            }
        }

        [TestCase(null, false, true, TestName = "ConfigHash.Absent.Nonstale")]
        [TestCase(null, false, false, TestName = "ConfigHash.Null.Nonstale")]
        [TestCase("", false, false, TestName = "ConfigHash.Empty.Nonstale")]
        [TestCase(" ", true, false, TestName = "ConfigHash.Space.LiteralAndStale")]
        [TestCase("\t\r\n", true, false, TestName = "ConfigHash.ControlWhitespace.LiteralAndStale")]
        [TestCase(
            "\u2003\u00a0",
            true,
            false,
            TestName = "ConfigHash.UnicodeWhitespace.LiteralAndStale"
        )]
        public void ConfigHashRoundTripPreservesLiteralAndMarksStaleness(
            string hash,
            bool expectedStale,
            bool omitHash
        )
        {
            string configPath = ToFullPath(SpriteSheetConfig.GetConfigPath(Source));
            Assert.That(File.Exists(configPath), Is.False);
            Assert.That(File.Exists(configPath + ".meta"), Is.False);
            SpriteSheetConfig config = new() { textureContentHash = hash };
            string json = omitHash
                ? "{\""
                    + nameof(SpriteSheetConfig.version)
                    + "\":"
                    + SpriteSheetConfig.CurrentVersion
                    + "}"
                : Serializer.JsonStringify(config);
            Assert.That(
                Serializer.JsonDeserialize<SpriteSheetConfig>(json).textureContentHash,
                Is.EqualTo(hash)
            );
            try
            {
                Assert.That(OwnsRoot, Is.True, Root);
                File.WriteAllText(configPath, json);
                SpriteSheetExtractor window = Track(
                    ScriptableObject.CreateInstance<SpriteSheetExtractor>()
                );
                SpriteSheetExtractor.SpriteSheetEntry entry = new() { _assetPath = Source };
                Assert.That(window.LoadConfig(entry), Is.True);
                Assert.That(entry._loadedConfig.textureContentHash, Is.EqualTo(hash));
                Assert.That(entry._configLoaded, Is.True);
                Assert.That(entry._configStale, Is.EqualTo(expectedStale));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                DeleteOwnedConfig(configPath);
            }
        }

        [Test]
        public void DiscoveryAndWindowFindSameSpriteTexture()
        {
            SpriteSheetDiscoveryResult discovery = SpriteSheetExtractionAPI.Discover(
                new[] { Root.Replace('/', '\\'), Root.Replace('/', '\\') },
                "^source$"
            );
            SpriteSheetDiscoveryResult invalid = SpriteSheetExtractionAPI.Discover(
                new[] { Root },
                "["
            );

            Assert.That(discovery.Success, Is.True);
            Assert.That(discovery.AssetPaths, Is.EqualTo(new[] { Source }));
            Assert.That(invalid.Success, Is.False);
            Assert.That(invalid.AssetPaths, Is.Empty);

            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            UnityEngine.Object folder = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(Root);
            Assert.IsTrue(folder != null);
            window._inputDirectories = new List<UnityEngine.Object> { folder, folder };
            window._spriteNameRegex = "^source$";
            window.DiscoverSpriteSheets(generatePreviews: false);

            Assert.That(window._discoveredSheets.Count, Is.EqualTo(1));
            Assert.That(window._discoveredSheets[0]._assetPath, Is.EqualTo(Source));
        }

        [Test]
        public void WindowUsesThePivotPresetOfASingleSprite()
        {
            string folder = $"{Root}/{nameof(WindowUsesThePivotPresetOfASingleSprite)}";
            TextureImporter importer = WriteSheet(
                $"{folder}/Sheet.png",
                64,
                64,
                CreateBlocks(64, 32)
            );
            TextureImporterSettings settings = new();
            importer.ReadTextureSettings(settings);
            settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
            settings.spritePivot = new Vector2(0.5f, 0.5f);
            importer.SetTextureSettings(settings);
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object> { window._outputDirectory };
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.FromMetadata;
            window.DiscoverSpriteSheets(generatePreviews: false);

            Assert.That(FoundRects(window), Has.Length.EqualTo(1));
            Assert.That(
                window._discoveredSheets[0]._sprites[0]._pivot,
                Is.EqualTo(new Vector2(0.5f, 0f)),
                "The preset should be used instead of the stored custom pivot"
            );
        }

        [Test]
        public void ReferenceReplacementPreviewsThenChangesPrefab()
        {
            SpriteSheetExtractionResult extraction = SpriteSheetExtractionAPI.Extract(Requests());
            Assert.That(extraction.Errors, Is.Empty);
            Sprite source = AssetDatabase.LoadAssetAtPath<Sprite>(Source);
            Sprite replacement = AssetDatabase.LoadAssetAtPath<Sprite>(Output);
            Assert.IsTrue(source != null);
            Assert.IsTrue(replacement != null);

            GameObject original = Track(new GameObject("ReferenceHolder"));
            SpriteRenderer renderer = original.AddComponent<SpriteRenderer>();
            renderer.sprite = source;
            Assert.That(OwnsRoot, Is.True, Root);
            PrefabUtility.SaveAsPrefabAsset(original, Prefab);

            Dictionary<Sprite, Sprite> mapping = new() { { source, replacement } };
            SpriteReferenceReplacementResult preview = SpriteSheetReferenceReplacementAPI.Run(
                mapping,
                new[] { Prefab }
            );
            Assert.That(preview.Errors, Is.Empty);
            Assert.That(preview.ModifiedAssets, Is.EqualTo(1));
            Assert.That(preview.MatchedReferences, Is.EqualTo(1));
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
            Assert.IsTrue(prefab != null);
            Assert.That(prefab.GetComponent<SpriteRenderer>().sprite, Is.EqualTo(source));

            SpriteReferenceReplacementResult canceled = SpriteSheetReferenceReplacementAPI.Run(
                mapping,
                new[] { Prefab },
                applyChanges: true,
                cancelRequested: (_, _) => true
            );
            SpriteReferenceReplacementResult noOp = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { source, source } },
                new[] { Prefab },
                applyChanges: true
            );
            Assert.That(canceled.Canceled, Is.True);
            Assert.That(canceled.ModifiedAssets, Is.Zero);
            Assert.IsFalse(AssetDatabaseBatchHelper.IsCurrentlyBatching);
            Assert.That(noOp.ModifiedAssets, Is.Zero);
            Assert.That(prefab.GetComponent<SpriteRenderer>().sprite, Is.EqualTo(source));

            SpriteReferenceReplacementResult callbackFailure =
                SpriteSheetReferenceReplacementAPI.Run(
                    mapping,
                    new[] { Prefab },
                    applyChanges: true,
                    cancelRequested: (_, _) =>
                        throw new System.InvalidOperationException("callback failure")
                );
            Assert.That(callbackFailure.Errors, Is.Not.Empty);
            Assert.That(callbackFailure.ModifiedAssets, Is.Zero);
            Assert.IsFalse(AssetDatabaseBatchHelper.IsCurrentlyBatching);

            SpriteReferenceReplacementResult applied = SpriteSheetReferenceReplacementAPI.Run(
                mapping,
                new[] { Prefab },
                applyChanges: true,
                cancelRequested: (_, _) => false
            );
            Assert.That(applied.Errors, Is.Empty);
            Assert.That(applied.ModifiedAssets, Is.EqualTo(1));
            Assert.IsFalse(AssetDatabaseBatchHelper.IsCurrentlyBatching);
            Assert.That(prefab.GetComponent<SpriteRenderer>().sprite, Is.EqualTo(replacement));

            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.That(prefab.GetComponent<SpriteRenderer>().sprite, Is.EqualTo(source));
        }

        [Test]
        public void ReferenceReplacementFlushesUndoForEveryChangedPrefab()
        {
            SpriteSheetExtractionResult extraction = SpriteSheetExtractionAPI.Extract(Requests());
            Assert.That(extraction.Errors, Is.Empty);
            Sprite source = AssetDatabase.LoadAssetAtPath<Sprite>(Source);
            Sprite replacement = AssetDatabase.LoadAssetAtPath<Sprite>(Output);
            Assert.IsTrue(source != null);
            Assert.IsTrue(replacement != null);

            GameObject firstOriginal = Track(new GameObject("FirstReferenceHolder"));
            firstOriginal.AddComponent<SpriteRenderer>().sprite = source;
            Assert.That(OwnsRoot, Is.True, Root);
            PrefabUtility.SaveAsPrefabAsset(firstOriginal, Prefab);
            GameObject secondOriginal = Track(new GameObject("SecondReferenceHolder"));
            secondOriginal.AddComponent<SpriteRenderer>().sprite = source;
            Assert.That(OwnsRoot, Is.True, Root);
            PrefabUtility.SaveAsPrefabAsset(secondOriginal, SecondPrefab);

            GameObject firstPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
            GameObject secondPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SecondPrefab);
            Assert.IsTrue(firstPrefab != null);
            Assert.IsTrue(secondPrefab != null);

            Undo.IncrementCurrentGroup();
            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { source, replacement } },
                new[] { Prefab, SecondPrefab },
                applyChanges: true
            );

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.ModifiedAssets, Is.EqualTo(2));
            Assert.That(firstPrefab.GetComponent<SpriteRenderer>().sprite, Is.EqualTo(replacement));
            Assert.That(
                secondPrefab.GetComponent<SpriteRenderer>().sprite,
                Is.EqualTo(replacement)
            );

            Undo.PerformUndo();
            Assert.That(firstPrefab.GetComponent<SpriteRenderer>().sprite, Is.EqualTo(source));
            Assert.That(secondPrefab.GetComponent<SpriteRenderer>().sprite, Is.EqualTo(source));
        }

        [Test]
        public void ReferenceReplacementRejectsTransientSprites()
        {
            Sprite source = AssetDatabase.LoadAssetAtPath<Sprite>(Source);
            Assert.IsTrue(source != null);
            Texture2D texture = Track(new Texture2D(1, 1, TextureFormat.RGBA32, false));
            Sprite transient = Track(
                Sprite.Create(texture, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f))
            );

            SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                new Dictionary<Sprite, Sprite> { { source, transient } },
                new[] { Prefab },
                applyChanges: true
            );

            Assert.That(result.Errors, Is.Not.Empty);
            Assert.That(result.ModifiedAssets, Is.Zero);
        }

        private bool HasOriginalFolderGuid()
        {
            string meta = ToFullPath(Root + ".meta");
            return File.Exists(meta)
                && 0 <= Array.IndexOf(File.ReadAllLines(meta), "guid: " + _rootGuid);
        }

        private bool DeleteOwnedOutput(string path)
        {
            Assert.That(OwnsRoot, Is.True, Root);
            return AssetDatabase.DeleteAsset(path);
        }

        private void DeleteOwnedConfig(string path)
        {
            Assert.That(OwnsRoot, Is.True, Root);
            File.Delete(path);
            Assert.That(OwnsRoot, Is.True, Root);
            File.Delete(path + ".meta");
        }

        private void DeleteOwnedRoot()
        {
            if (string.IsNullOrWhiteSpace(_rootGuid))
            {
                return;
            }

            Assert.That(OwnsRoot, Is.True, Root);
            Assert.That(AssetDatabase.DeleteAsset(Root), Is.True, Root);
            _rootGuid = null;
            _ownershipFile = null;
            EditorAssetFolderAssertions.AssertUniqueRootRemoved(Root);
        }

        private void WriteOwnedSheet(string path, byte[] bytes)
        {
            Assert.That(OwnsRoot, Is.True, Root);
            File.WriteAllBytes(ToFullPath(path), bytes);
        }

        private void CreateSource()
        {
            Texture2D texture = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            texture.SetPixels32(
                new[]
                {
                    new Color32(255, 0, 0, 255),
                    new Color32(0, 255, 0, 255),
                    new Color32(0, 0, 255, 255),
                    new Color32(255, 255, 255, 255),
                }
            );
            texture.Apply();
            WriteOwnedSheet(Source, texture.EncodeToPNG());

            AssetDatabase.ImportAsset(Source);
            Assert.That(OwnsRoot, Is.True, Root);
            TextureImporter importer = AssetImporter.GetAtPath(Source) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.isReadable = false;
            importer.SaveAndReimport();
        }

        private List<SpriteSheetExtractionRequest> Requests()
        {
            return new List<SpriteSheetExtractionRequest>
            {
                new(Source, Output, new Rect(0, 0, 1, 1), new Vector2(0.25f, 0.75f), Vector4.zero),
            };
        }

        private int CountNonMetaFiles()
        {
            int count = 0;
            foreach (string path in Directory.GetFiles(ToFullPath(Root)))
            {
                if (!path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    ++count;
                }
            }

            return count;
        }

        private void AssertGridFiles(
            SpriteSheetExtractor window,
            string folder,
            string prefix,
            int columns
        )
        {
            window._namingPrefix = prefix;
            window.ExtractSelectedSprites();

            string[] files = Directory.GetFiles(ToFullPath(folder), $"{prefix}_*.png");
            Assert.That(files, Has.Length.EqualTo(columns * 2));
            int cellWidth = 64 / columns;
            for (int index = 0; index < files.Length; ++index)
            {
                string path = $"{folder}/{prefix}_{index:D3}.png";
                Color32[] pixels = ReadPixels(path, out int width, out int height);
                Assert.That(width, Is.EqualTo(cellWidth), path);
                Assert.That(height, Is.EqualTo(32), path);
                int x = index % columns * cellWidth;
                int y = index < columns ? 32 : 0;
                Assert.That(
                    pixels[0],
                    Is.EqualTo(new Color32((byte)(2 * x), (byte)(2 * y), 90, 255)),
                    path
                );
            }
        }

        private string CreateSheet(string path, Color32 color)
        {
            TextureImporter importer = WriteSheet(path, 2, 2, new[] { color, color, color, color });
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            return path;
        }

        private string CreatePattern(string path, int width, int height, out Color32[] pixels)
        {
            pixels = new Color32[width * height];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    pixels[y * width + x] = new Color32((byte)(x * 2), (byte)(y * 2), 90, 255);
                }
            }
            _ = WriteSheet(path, width, height, pixels);
            return path;
        }

        private Color32[] ReadPixels(string path, out int width, out int height)
        {
            Texture2D texture = Track(new Texture2D(1, 1, TextureFormat.RGBA32, false));
            bool legacyGamma = ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior;
            try
            {
                ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior = false;
                Assert.That(texture.LoadImage(File.ReadAllBytes(ToFullPath(path))), Is.True);
            }
            finally
            {
                ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior = legacyGamma;
            }
            width = texture.width;
            height = texture.height;
            return texture.GetPixels32();
        }

        private TextureImporter WriteSheet(string path, int width, int height, Color32[] pixels)
        {
            EnsureFolderStatic(Path.GetDirectoryName(path));
            Texture2D texture = Track(new Texture2D(width, height, TextureFormat.RGBA32, false));
            texture.SetPixels32(pixels);
            texture.Apply();
            WriteOwnedSheet(
                path,
                path.EndsWith(".tga", StringComparison.Ordinal)
                    ? texture.EncodeToTGA()
                    : texture.EncodeToPNG()
            );
            AssetDatabase.ImportAsset(
                path,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate
            );
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            return importer;
        }

        private SpriteSheetExtractor CreateGridWindow(string folder, int columns = 2)
        {
            string sheet = CreatePattern($"{folder}/A/Sheet.png", 64, 64, out _);
            TextureImporter importer = AssetImporter.GetAtPath(sheet) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.SaveAndReimport();
            SpriteSheetExtractor window = CreateWindow(folder);
            window._inputDirectories = new List<UnityEngine.Object>
            {
                AssetDatabase.LoadAssetAtPath<UnityEngine.Object>($"{folder}/A"),
            };
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            window._gridColumns = columns;
            window._gridRows = 2;
            window.DiscoverSpriteSheets(generatePreviews: false);
            return window;
        }

        private SpriteSheetExtractor CreateWindow(
            string outputFolder,
            params SpriteSheetExtractor.SpriteSheetEntry[] sheets
        )
        {
            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            window._outputDirectory = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(
                outputFolder
            );
            Assert.IsTrue(window._outputDirectory != null);
            window._discoveredSheets = new List<SpriteSheetExtractor.SpriteSheetEntry>(sheets);
            return window;
        }

        private SpriteRenderer CreateUser(string prefabPath, string spritePath)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
            Assert.IsTrue(sprite != null);
            GameObject holder = Track(new GameObject("SpriteUser"));
            holder.AddComponent<SpriteRenderer>().sprite = sprite;
            Assert.That(OwnsRoot, Is.True, Root);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(holder, prefabPath);
            Assert.IsTrue(prefab != null);
            return prefab.GetComponent<SpriteRenderer>();
        }

        private Color32 ReadFirstPixel(string path)
        {
            Texture2D texture = Track(new Texture2D(1, 1, TextureFormat.RGBA32, false));
            Assert.That(texture.LoadImage(File.ReadAllBytes(ToFullPath(path))), Is.True);
            return texture.GetPixels32()[0];
        }

        private void AssertAutoLoadPreservesState(string texturePath, bool loaded, bool expectError)
        {
            SpriteSheetExtractor window = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            SpriteSheetConfig config = new()
            {
                expectedSpriteCount = 7,
                textureContentHash = "seeded",
            };
            string json = Serializer.JsonStringify(config);
            SpriteSheetExtractor.SpriteSheetEntry entry = new()
            {
                _assetPath = texturePath,
                _loadedConfig = config,
                _configLoaded = loaded,
                _configStale = true,
                _useGlobalSettings = false,
                _pivotModeOverride = PivotMode.Custom,
                _customPivotOverride = new Vector2(0.25f, 0.75f),
                _autoDetectionAlgorithmOverride = AutoDetectionAlgorithm.UniformGrid,
                _expectedSpriteCountOverride = 7,
                _snapToTextureDivisorOverride = false,
            };
            string controlPath = ToFullPath(Source + "." + SpriteSheetConfig.FileExtension);
            Assert.That(File.Exists(controlPath), Is.False);
            Assert.That(File.Exists(controlPath + ".meta"), Is.False);
            try
            {
                Assert.That(OwnsRoot, Is.True, Root);
                File.WriteAllText(controlPath, json);
                byte[] controlBytes = File.ReadAllBytes(controlPath);
                byte[] sourceBytes = File.ReadAllBytes(ToFullPath(Source));
                int fileCount = CountNonMetaFiles();
                Dictionary<string, byte[]> sidecars = SnapshotProjectRootConfigSidecars();
                if (expectError)
                {
                    LogAssert.Expect(
                        LogType.Error,
                        new Regex("Failed to auto-load config for", RegexOptions.CultureInvariant)
                    );
                }
                Assert.DoesNotThrow(() => window.TryAutoLoadConfig(entry));
                AssertConfigEntryUnchanged(entry, texturePath, config, json, sidecars, loaded);
                Assert.That(File.ReadAllBytes(controlPath), Is.EqualTo(controlBytes));
                Assert.That(File.ReadAllBytes(ToFullPath(Source)), Is.EqualTo(sourceBytes));
                Assert.That(CountNonMetaFiles(), Is.EqualTo(fileCount));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                DeleteOwnedConfig(controlPath);
            }
        }
    }
#endif
}
