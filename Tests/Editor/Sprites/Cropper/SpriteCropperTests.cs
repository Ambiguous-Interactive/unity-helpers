// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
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
    public sealed class SpriteCropperTests : CommonTestBase
    {
        private const string Root = "Assets/Temp/SpriteCropperTests";

        // A 4x4 RGBA PNG with 16 bits per channel, which Unity's own PNG encoder does not write.
        private const string SixteenBitPng =
            "iVBORw0KGgoAAAANSUhEUgAAAAQAAAAEEAYAAAD5YUI9AAAAPUlEQVR42iXKQREAIAwDQTRgAQuxEAuxUAu4L3Tuk83j1tax0n2MCrpwbSkEOEuAP5g7ASrowh/kEqCCLnws3jnBEeuY1QAAAABJRU5ErkJggg==";

        // Two 5x5 RGBA frames. Unity decodes the default image as an ordinary 8-bit PNG.
        private const string AnimatedPng =
            "iVBORw0KGgoAAAANSUhEUgAAAAUAAAAFCAYAAACNbyblAAAACGFjVEwAAAACAAAAAPONk3AAAAAaZmNUTAAAAAAAAAAFAAAABQAAAAAAAAAAAAEAAgAAN3gJ6QAAABJJREFUeJxj2MnA/B8dM9BAEADVuCtEYJOQ4wAAABpmY1RMAAAAAQAAAAUAAAAFAAAAAAAAAAAAAQACAACsC+M9AAAAFWZkQVQAAAACeJxjYNjJ/B8D00AQAMOnK0T+8irwAAAAAElFTkSuQmCC";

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

        // A flat RGB document: a header, three empty sections and uncompressed channels.
        private static byte[] CreatePsd(int size)
        {
            const int HeaderLength = 26;
            const int EmptySectionsLength = 14;
            const int Channels = 3;
            byte[] psd = new byte[HeaderLength + EmptySectionsLength + (Channels * size * size)];
            psd[0] = (byte)'8';
            psd[1] = (byte)'B';
            psd[2] = (byte)'P';
            psd[3] = (byte)'S';
            psd[5] = 1;
            psd[13] = Channels;
            psd[17] = (byte)size;
            psd[21] = (byte)size;
            psd[23] = 8;
            psd[25] = 3;
            int length = psd.Length;
            for (int i = HeaderLength + EmptySectionsLength; i < length; ++i)
            {
                psd[i] = (byte)i;
            }
            return psd;
        }

        private static TextureImporter ImportAsSprite(
            string path,
            TextureImporterCompression compression
        )
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.textureCompression = compression;
            importer.isReadable = false;
            importer.SaveAndReimport();
            return importer;
        }

        private static void AssignSecondaryTextures(string path, SecondarySpriteTexture[] textures)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.secondarySpriteTextures = textures;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
        }

        private static SpriteCropperAPI.CropResult CropInto(string path, string outputFolder)
        {
            return SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions { OutputFolder = outputFolder }
            );
        }

        // Shapes can only be drawn in the Sprite Editor or through an optional package.
        private static void WriteShape(string path, string property, params Vector2[] points)
        {
            string metaPath = RelToFull(path) + ".meta";
            string meta = File.ReadAllText(metaPath).Replace("\r", string.Empty);
            string empty = $"\n    {property}: []\n";
            StringAssert.Contains(empty, meta);
            StringBuilder shape = new($"\n    {property}:\n");
            int length = points.Length;
            for (int i = 0; i < length; ++i)
            {
                string indent = i == 0 ? "    - - " : "      - ";
                shape.Append(
                    System.FormattableString.Invariant(
                        $"{indent}{{x: {points[i].x}, y: {points[i].y}}}\n"
                    )
                );
            }
            File.WriteAllText(metaPath, meta.Replace(empty, shape.ToString()));
            AssetDatabase.ImportAsset(
                path,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport
            );
        }

        private static List<Vector2> ReadPhysicsShape(string path)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Assert.IsTrue(sprite != null);
            Assert.AreEqual(1, sprite.GetPhysicsShapeCount());
            List<Vector2> points = new();
            _ = sprite.GetPhysicsShape(0, points);
            return points;
        }

        private static void AssertPhysicsShape(string path, List<Vector2> expected, float scale)
        {
            List<Vector2> actual = ReadPhysicsShape(path);
            Assert.AreEqual(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; ++i)
            {
                Assert.AreEqual(expected[i].x * scale, actual[i].x, 0.001f);
                Assert.AreEqual(expected[i].y * scale, actual[i].y, 0.001f);
            }
        }

        private static void AssertPixelBounds(
            string path,
            IEnumerable<Vector2> points,
            float width,
            float height
        )
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Vector2 min = Vector2.positiveInfinity;
            Vector2 max = Vector2.negativeInfinity;
            foreach (Vector2 point in points)
            {
                Vector2 pixel = point * sprite.pixelsPerUnit + sprite.pivot;
                min = Vector2.Min(min, pixel);
                max = Vector2.Max(max, pixel);
            }
            Assert.AreEqual(0f, min.x, 0.01f);
            Assert.AreEqual(0f, min.y, 0.01f);
            Assert.AreEqual(width, max.x, 0.01f);
            Assert.AreEqual(height, max.y, 0.01f);
        }

        private static List<string> ReadMappedPaths(
            string[] inputFolders,
            string outputFolder,
            string expectedWarning
        )
        {
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(expectedWarning)));
            Dictionary<Sprite, Sprite> replacements = new();
            Assert.IsTrue(
                SpriteCropperAPI.TryBuildReplacementMap(
                    inputFolders,
                    replacements,
                    out string error,
                    outputFolder
                ),
                error
            );
            List<string> paths = new();
            foreach (Sprite original in replacements.Keys)
            {
                paths.Add(AssetDatabase.GetAssetPath(original));
            }
            return paths;
        }

        private static void SetSheetSlices(TextureImporter importer)
        {
            importer.spriteImportMode = SpriteImportMode.Multiple;
#pragma warning disable CS0618
            importer.spritesheet = new SpriteMetaData[]
            {
                new()
                {
                    name = "Left",
                    rect = new Rect(0, 0, 32, 71),
                    alignment = (int)SpriteAlignment.TopLeft,
                },
                new()
                {
                    name = "Right",
                    rect = new Rect(32, 2, 33, 66),
                    alignment = (int)SpriteAlignment.BottomRight,
                },
            };
#pragma warning restore CS0618
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
        }

        private static List<string> DescribeSheet(string path)
        {
            List<string> slices = new();
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Sprite sprite)
                {
                    Assert.IsTrue(
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                            sprite,
                            out string guid,
                            out long id
                        )
                    );
                    slices.Add($"{guid}/{id} {sprite.name} {sprite.rect} {sprite.pivot}");
                }
            }
            return slices;
        }

        private static void AssertRefusesCanvasChanges(string path, string reason)
        {
            byte[] image = File.ReadAllBytes(RelToFull(path));
            byte[] meta = File.ReadAllBytes(RelToFull(path) + ".meta");

            foreach (bool apply in new[] { false, true })
            {
                SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                    new[] { path },
                    SpriteCanvasSize.Automatic,
                    applyChanges: apply
                );
                Assert.AreEqual(1, result.Errors.Count);
                StringAssert.Contains(reason, result.Errors[0]);
                Assert.IsEmpty(result.Changes);
            }
            SpriteCropperAPI.CropResult crop = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions
                {
                    CanvasSize = SpriteCanvasSize.Automatic,
                    OverwriteOriginals = true,
                }
            );
            Assert.AreEqual(SpriteCropperAPI.CropStatus.FatalError, crop.Status);
            StringAssert.Contains(reason, crop.Error);
            CollectionAssert.AreEqual(image, File.ReadAllBytes(RelToFull(path)));
            CollectionAssert.AreEqual(meta, File.ReadAllBytes(RelToFull(path) + ".meta"));
        }

        private static void AssertRefusesDestination(string source, string output, string reason)
        {
            byte[] image = File.ReadAllBytes(RelToFull(output));
            byte[] meta = File.ReadAllBytes(RelToFull(output) + ".meta");

            SpriteCropperAPI.CropResult crop = SpriteCropperAPI.Crop(
                source,
                new SpriteCropperAPI.CropOptions { CanvasSize = SpriteCanvasSize.Automatic }
            );

            Assert.AreEqual(SpriteCropperAPI.CropStatus.FatalError, crop.Status);
            StringAssert.Contains(reason, crop.Error);
            CollectionAssert.AreEqual(image, File.ReadAllBytes(RelToFull(output)));
            CollectionAssert.AreEqual(meta, File.ReadAllBytes(RelToFull(output) + ".meta"));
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
        public void PhysicsShapeStaysAtTheSameDistanceFromThePivot(bool overwrite)
        {
            string path = $"{Root}/physics{overwrite}.png";
            WriteOffCenterSprite(path);
            WriteShape(
                path,
                "physicsShape",
                new Vector2(-40f, -30f),
                new Vector2(-10f, 10f),
                new Vector2(20f, -30f)
            );
            List<Vector2> expected = ReadPhysicsShape(path);
            Assert.AreEqual(3, expected.Count, "The source must have the custom shape.");

            SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions { OverwriteOriginals = overwrite }
            );

            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            Assert.IsTrue(result.Warning == null, result.Warning);
            TrackAssetPath(result.OutputPath);
            Sprite cropped = AssetDatabase.LoadAssetAtPath<Sprite>(result.OutputPath);
            Assert.AreEqual(new Vector2(70f, 66f), cropped.rect.size);
            AssertPhysicsShape(result.OutputPath, expected, 1f);
        }

        [Test]
        public void PhysicsShapeIsCutAtTheEdgeOfTheCropWithAWarning()
        {
            string path = $"{Root}/physicsLarge.png";
            WriteOffCenterSprite(path);
            WriteShape(
                path,
                "physicsShape",
                new Vector2(-60f, -60f),
                new Vector2(-60f, 60f),
                new Vector2(60f, 60f),
                new Vector2(60f, -60f)
            );

            SpriteCropperAPI.CropResult result = CropInto(path, null);

            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            StringAssert.Contains("cut at its edge", result.Warning);
            TrackAssetPath(result.OutputPath);
            AssertPixelBounds(result.OutputPath, ReadPhysicsShape(result.OutputPath), 70f, 66f);
        }

        [Test]
        public void PhysicsShapeOutsideTheCropIsRemovedWithItsOwnWarning()
        {
            string path = $"{Root}/physicsOutside.png";
            WriteOffCenterSprite(path);
            WriteShape(
                path,
                "physicsShape",
                new Vector2(40f, 40f),
                new Vector2(40f, 60f),
                new Vector2(60f, 60f)
            );

            SpriteCropperAPI.CropResult result = CropInto(path, null);

            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            StringAssert.Contains("default shape", result.Warning);
            TrackAssetPath(result.OutputPath);
        }

        [Test]
        public void PhysicsShapeIsScaledWhenTheImportIsSmallerThanTheFile()
        {
            string path = $"{Root}/physicsLimited.png";
            WriteOffCenterSprite(path);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            // Only an image whose alpha the import replaces is cropped from its import.
            importer.alphaSource = TextureImporterAlphaSource.FromGrayScale;
            importer.maxTextureSize = 64;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            WriteShape(
                path,
                "physicsShape",
                new Vector2(-40f, -30f),
                new Vector2(-10f, 10f),
                new Vector2(20f, -30f)
            );
            List<Vector2> expected = ReadPhysicsShape(path);

            SpriteCropperAPI.CropResult result = CropInto(path, null);

            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            TrackAssetPath(result.OutputPath);
            AssertPhysicsShape(result.OutputPath, expected, 0.5f);
        }

        [Test]
        public void CustomOutlineIsKeptAndCutAtTheEdgeOfTheCrop()
        {
            string path = $"{Root}/outlined.png";
            WriteOffCenterSprite(path);
            // The left half of the opaque pixels, with a margin that the crop removes.
            WriteShape(
                path,
                "outline",
                new Vector2(-56f, -50f),
                new Vector2(-56f, 40f),
                new Vector2(-13f, 40f),
                new Vector2(-13f, -50f)
            );

            SpriteCropperAPI.CropResult result = CropInto(path, null);

            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            Assert.IsTrue(result.Warning == null, result.Warning);
            TrackAssetPath(result.OutputPath);
            Sprite cropped = AssetDatabase.LoadAssetAtPath<Sprite>(result.OutputPath);
            AssertPixelBounds(result.OutputPath, cropped.vertices, 35f, 66f);
        }

        [Test]
        public void PivotPresetIsUsedInsteadOfTheStoredCustomPivot()
        {
            string path = $"{Root}/bottom.png";
            WriteOffCenterSprite(path);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            TextureImporterSettings settings = new();
            importer.ReadTextureSettings(settings);
            settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
            settings.spritePivot = new Vector2(0.5f, 0.5f);
            importer.SetTextureSettings(settings);
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            Assert.AreEqual(
                new Vector2(64f, 0f),
                AssetDatabase.LoadAssetAtPath<Sprite>(path).pivot
            );

            SpriteCropperAPI.CropResult result = CropInto(path, null);

            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            TrackAssetPath(result.OutputPath);
            Vector2 pivot = AssetDatabase.LoadAssetAtPath<Sprite>(result.OutputPath).pivot;
            Assert.AreEqual(48f, pivot.x, 0.01f);
            Assert.AreEqual(-24f, pivot.y, 0.01f);
        }

        [Test]
        public void SecondaryTexturesAreNotLostWithoutAMessage()
        {
            string root = $"{Root}/{System.Guid.NewGuid():N}";
            string path = $"{root}/lit.png";
            string normalPath = $"{root}/normal.png";
            WriteSprite(path, 3);
            WriteSprite(normalPath, 0);
            SecondarySpriteTexture[] normals =
            {
                new()
                {
                    name = "_NormalMap",
                    texture = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath),
                },
            };
            AssignSecondaryTextures(path, normals);
            byte[] original = File.ReadAllBytes(RelToFull(path));

            SpriteCropperAPI.CropResult refused = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions { OverwriteOriginals = true }
            );
            Assert.AreEqual(SpriteCropperAPI.CropStatus.FatalError, refused.Status);
            StringAssert.Contains("_NormalMap", refused.Error);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(RelToFull(path)));

            SpriteCropperAPI.CropResult result = CropInto(path, null);
            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            TrackAssetPath(result.OutputPath);
            StringAssert.Contains("_NormalMap", result.Warning);
            CollectionAssert.IsEmpty(
                ReadMappedPaths(new[] { root }, null, "does not have the same secondary textures")
            );

            AssignSecondaryTextures(
                result.OutputPath,
                new SecondarySpriteTexture[]
                {
                    new() { name = "_MaskTex", texture = normals[0].texture },
                }
            );
            CollectionAssert.IsEmpty(
                ReadMappedPaths(new[] { root }, null, "does not have the same secondary textures")
            );

            AssignSecondaryTextures(result.OutputPath, normals);
            Dictionary<Sprite, Sprite> replacements = new();
            Assert.IsTrue(
                SpriteCropperAPI.TryBuildReplacementMap(
                    new[] { root },
                    replacements,
                    out string error
                ),
                error
            );
            Assert.AreEqual(1, replacements.Count);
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
        public void RefusedOverwriteLeavesTheFileAndItsImporterAlone(
            [Values("layers.psd", "deep.png", "lossy.tga")] string name,
            [Values] bool fromWindow
        )
        {
            string path = $"{Root}/{(fromWindow ? "window" : "api")}-{name}";
            WriteRefusedFile(path);
            byte[] originalBytes = File.ReadAllBytes(RelToFull(path));
            string originalMeta = File.ReadAllText(RelToFull(path) + ".meta");

            if (fromWindow)
            {
                SpriteCropper window = Track(ScriptableObject.CreateInstance<SpriteCropper>());
                window._overwriteOriginals = true;
                window._filesToProcess = new List<string> { path };
                LogAssert.Expect(
                    LogType.Error,
                    new Regex($"{Regex.Escape(path)}.*was not overwritten")
                );
                LogAssert.Expect(
                    LogType.Log,
                    new Regex(@"\b0 sprites processed successfully\. Skipped: 0\. Failed: 1\b")
                );
                window.ProcessFoundSprites();
            }
            else
            {
                SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                    path,
                    new SpriteCropperAPI.CropOptions { OverwriteOriginals = true }
                );
                Assert.That(result.Status, Is.EqualTo(SpriteCropperAPI.CropStatus.FatalError));
                Assert.That(result.Error, Does.Contain(path).And.Contain("was not overwritten"));
            }

            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));
            Assert.That(File.ReadAllText(RelToFull(path) + ".meta"), Is.EqualTo(originalMeta));
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            Assert.IsFalse(importer.isReadable);
        }

        [Test]
        public void WindowRestoresReadabilityOfAFileItSkipsInOverwriteMode()
        {
            string path = $"{Root}/tight.tga";
            _ = WritePattern(path, 16, 0, true);
            ImportAsSprite(path, TextureImporterCompression.Uncompressed);
            SpriteCropper window = Track(ScriptableObject.CreateInstance<SpriteCropper>());
            window._overwriteOriginals = true;
            window._onlyNecessary = true;
            window._filesToProcess = new List<string> { path };
            LogAssert.Expect(
                LogType.Log,
                new Regex(@"\b0 sprites processed successfully\. Skipped: 1\. Failed: 0\b")
            );

            window.ProcessFoundSprites();

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            Assert.IsFalse(importer.isReadable);
        }

        [Test]
        public void FailedDecodeLeavesTheFileAndItsImporterAlone()
        {
            string path = $"{Root}/damaged.png";
            _ = WritePattern(path, 16, 4, false);
            ImportAsSprite(path, TextureImporterCompression.Uncompressed);
            byte[] validBytes = File.ReadAllBytes(RelToFull(path));
            string originalMeta = File.ReadAllText(RelToFull(path) + ".meta");
            byte[] damagedBytes = { 1, 2, 3 };
            File.WriteAllBytes(RelToFull(path), damagedBytes);
            try
            {
                SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                    path,
                    new SpriteCropperAPI.CropOptions { OverwriteOriginals = true }
                );

                Assert.That(result.Status, Is.EqualTo(SpriteCropperAPI.CropStatus.RetryableError));
                Assert.That(result.Error, Does.Contain(path));
                CollectionAssert.AreEqual(damagedBytes, File.ReadAllBytes(RelToFull(path)));
                Assert.That(File.ReadAllText(RelToFull(path) + ".meta"), Is.EqualTo(originalMeta));
            }
            finally
            {
                // A later refresh would log an import error for the damaged file.
                File.WriteAllBytes(RelToFull(path), validBytes);
            }
        }

        [Test]
        public void SixteenBitPngIsCroppedToASeparateFileWithAWarning()
        {
            string path = $"{Root}/separate-deep.png";
            WriteRefusedFile(path);
            byte[] originalBytes = File.ReadAllBytes(RelToFull(path));

            SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions()
            );

            Assert.That(
                result.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                result.Error
            );
            TrackAssetPath(result.OutputPath);
            Assert.That(result.Warning, Does.Contain("16 bits"));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(RelToFull(path)));
        }

        [Test]
        public void OpaqueFileWithoutAlphaSourceIsImportedWithoutLoss()
        {
            string path = $"{Root}/opaque.tga";
            EnsureFolder(Root);
            Texture2D opaque = Track(new Texture2D(16, 16, TextureFormat.RGB24, false));
            File.WriteAllBytes(RelToFull(path), opaque.EncodeToTGA());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TrackAssetPath(path);
            TextureImporter importer = ImportAsSprite(
                path,
                TextureImporterCompression.Uncompressed
            );
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.SaveAndReimport();

            Assert.IsTrue(
                SourceImageFile.IsImportedWithoutLoss(
                    importer,
                    AssetDatabase.LoadAssetAtPath<Texture2D>(path)
                )
            );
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

        [TestCase("Hero.png")]
        [TestCase("hero.png")]
        public void SecondSourceWithTheSameNameKeepsTheFirstCrop(string secondName)
        {
            string root = $"{Root}/SameName{(int)secondName[0]}";
            string outputFolder = $"{root}/Out";
            string first = $"{root}/A/Hero.png";
            string second = $"{root}/B/{secondName}";
            EnsureFolder(outputFolder);
            WriteSprite(first, 2);
            WriteSprite(second, 5);

            SpriteCropperAPI.CropResult firstResult = CropInto(first, outputFolder);
            Assert.That(
                firstResult.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                firstResult.Error
            );
            TrackAssetPath(firstResult.OutputPath);
            byte[] firstCrop = File.ReadAllBytes(RelToFull(firstResult.OutputPath));

            SpriteCropperAPI.CropResult secondResult = CropInto(second, outputFolder);

            Assert.That(secondResult.Status, Is.EqualTo(SpriteCropperAPI.CropStatus.FatalError));
            Assert.That(secondResult.Error, Does.Contain(first).And.Contain(second));
            Assert.That(
                Directory.GetFiles(RelToFull(outputFolder), "*.png"),
                Has.Length.EqualTo(1)
            );
            CollectionAssert.AreEqual(
                firstCrop,
                File.ReadAllBytes(RelToFull(firstResult.OutputPath))
            );

            SpriteCropperAPI.CropResult repeated = CropInto(first, outputFolder);
            Assert.That(
                repeated.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                repeated.Error
            );

            Assert.IsTrue(AssetDatabase.DeleteAsset(firstResult.OutputPath));
            secondResult = CropInto(second, outputFolder);
            Assert.That(
                secondResult.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                secondResult.Error
            );
            TrackAssetPath(secondResult.OutputPath);
        }

        [Test]
        public void SourceDeletedAndAddedAgainIsCroppedAgain()
        {
            string root = $"{Root}/{nameof(SourceDeletedAndAddedAgainIsCroppedAgain)}";
            string outputFolder = $"{root}/Out";
            string source = $"{root}/A/Hero.png";
            string moved = $"{root}/B/Hero.png";
            EnsureFolder(outputFolder);
            EnsureFolder($"{root}/B");
            WriteSprite(source, 2);
            AssertCropWidth(12, CropInto(source, outputFolder));

            string firstGuid = AssetDatabase.AssetPathToGUID(source);
            string secondGuid = System.Guid.NewGuid().ToString("N");
            string meta = File.ReadAllText(RelToFull(source) + ".meta");
            StringAssert.Contains(firstGuid, meta);
            Assert.IsTrue(AssetDatabase.DeleteAsset(source));
            File.WriteAllText(RelToFull(source) + ".meta", meta.Replace(firstGuid, secondGuid));
            WriteSprite(source, 5);
            Assert.AreEqual(secondGuid, AssetDatabase.AssetPathToGUID(source));
            AssertCropWidth(6, CropInto(source, outputFolder));

            Assert.AreEqual(string.Empty, AssetDatabase.MoveAsset(source, moved));
            TrackAssetPath(moved);
            WriteSprite(source, 3);
            SpriteCropperAPI.CropResult replaced = CropInto(source, outputFolder);
            Assert.That(replaced.Status, Is.EqualTo(SpriteCropperAPI.CropStatus.FatalError));
            Assert.That(replaced.Error, Does.Contain(source).And.Contain(moved));
            AssertCropWidth(6, CropInto(moved, outputFolder));
        }

        [Test]
        public void ReplacementMapLeavesOutSourcesThatCouldShareACrop()
        {
            // The editor session remembers crops by path, so a second run needs a new folder.
            string root = $"{Root}/{System.Guid.NewGuid():N}";
            string outputFolder = $"{root}/Out";
            string first = $"{root}/A/Hero.png";
            string second = $"{root}/B/Hero.png";
            string other = $"{root}/B/Tree.png";
            EnsureFolder(outputFolder);
            WriteSprite(first, 2);
            WriteSprite(second, 5);
            WriteSprite(other, 3);
            WriteSprite($"{outputFolder}/Cropped_Hero.png", 0);
            WriteSprite($"{outputFolder}/Cropped_Tree.png", 0);
            string[] inputFolders = { $"{root}/A", $"{root}/B" };

            CollectionAssert.AreEquivalent(
                new[] { other },
                ReadMappedPaths(inputFolders, outputFolder, "can be the crop of either")
            );

            SpriteCropperAPI.CropResult result = CropInto(first, outputFolder);
            Assert.That(
                result.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                result.Error
            );
            CollectionAssert.AreEquivalent(
                new[] { first, other },
                ReadMappedPaths(inputFolders, outputFolder, "is the crop of")
            );
        }

        [Test]
        public void WindowReportsTheSecondSourceWithTheSameName()
        {
            string root = $"{Root}/{nameof(WindowReportsTheSecondSourceWithTheSameName)}";
            string outputFolder = $"{root}/Out";
            string first = $"{root}/A/Hero.png";
            string second = $"{root}/B/Hero.png";
            EnsureFolder(outputFolder);
            WriteSprite(first, 2);
            WriteSprite(second, 5);
            SpriteCropper window = Track(ScriptableObject.CreateInstance<SpriteCropper>());
            window._overwriteOriginals = false;
            window._outputDirectory = AssetDatabase.LoadAssetAtPath<Object>(outputFolder);
            window._inputDirectories = new List<Object>
            {
                AssetDatabase.LoadAssetAtPath<Object>($"{root}/A"),
                AssetDatabase.LoadAssetAtPath<Object>($"{root}/B"),
            };
            window.FindFilesToProcess();
            CollectionAssert.AreEqual(new[] { first, second }, window._filesToProcess);
            LogAssert.Expect(
                LogType.Error,
                new Regex($"{Regex.Escape(second)}.*was not cropped.*{Regex.Escape(first)}")
            );
            LogAssert.Expect(
                LogType.Log,
                new Regex(@"\b1 sprites processed successfully\. Skipped: 0\. Failed: 1\b")
            );

            window.ProcessFoundSprites();
            AssetDatabaseBatchHelper.RefreshIfNotBatching();

            string outputPath = $"{outputFolder}/Cropped_Hero.png";
            TrackAssetPath(outputPath);
            Texture2D output = AssetDatabase.LoadAssetAtPath<Texture2D>(outputPath);
            Assert.IsTrue(output != null);
            Assert.That(output.width, Is.EqualTo(12));
        }

        [TestCase(1, 257, false, 4, 260)]
        [TestCase(3, 256, false, 4, 256)]
        [TestCase(4, 255, false, 4, 256)]
        [TestCase(5, 5, false, 8, 8)]
        [TestCase(255, 4, false, 256, 4)]
        [TestCase(256, 3, false, 256, 4)]
        [TestCase(257, 1, false, 260, 4)]
        [TestCase(1, 257, true, 4, 512)]
        [TestCase(3, 256, true, 4, 256)]
        [TestCase(4, 255, true, 4, 256)]
        [TestCase(5, 5, true, 8, 8)]
        [TestCase(255, 4, true, 256, 4)]
        [TestCase(256, 3, true, 256, 4)]
        [TestCase(257, 1, true, 512, 4)]
        public void AutomaticGrowthKeepsTheOriginalPixelsAndEnablesBlockCompression(
            int width,
            int height,
            bool mipmaps,
            int expectedWidth,
            int expectedHeight
        )
        {
            string path = $"{Root}/compressed.png";
            _ = WriteCanvas(path, width, height, mipmaps, bc7: true);

            string fullPath = RelToFull(path);
            string guid = AssetDatabase.AssetPathToGUID(path);
            byte[] before = File.ReadAllBytes(fullPath);
            string meta = File.ReadAllText(fullPath + ".meta");
            string[] paths = { path, path.Replace('/', '\\') };
            SpriteCanvasResult preview = SpriteCanvasAPI.Grow(paths, SpriteCanvasSize.Automatic);
            Assert.IsEmpty(preview.Errors);
            Assert.AreEqual(1, preview.Changes.Count);
            Assert.AreEqual(new Vector2Int(expectedWidth, expectedHeight), preview.Changes[path]);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(fullPath));
            Assert.AreEqual(meta, File.ReadAllText(fullPath + ".meta"));

            SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                paths,
                SpriteCanvasSize.Automatic,
                applyChanges: true
            );
            Assert.IsEmpty(result.Errors);
            Assert.AreEqual(preview.Changes[path], result.Changes[path]);
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(path));
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.AreEqual(expectedWidth, imported.width);
            Assert.AreEqual(expectedHeight, imported.height);
            Assert.IsFalse(imported.isReadable);
            TextureImporter current = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(current != null);
            TextureImporterPlatformSettings platform = current.GetPlatformTextureSettings(
                "Standalone"
            );
            Assert.IsTrue(platform.overridden);
            Assert.AreEqual(TextureImporterFormat.BC7, platform.format);
            if (
                BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget)
                    == BuildTargetGroup.Standalone
                && SystemInfo.SupportsTextureFormat(TextureFormat.BC7)
            )
            {
                Assert.AreEqual(TextureFormat.BC7, imported.format);
            }

            byte[] after = File.ReadAllBytes(fullPath);
            meta = File.ReadAllText(fullPath + ".meta");
            Texture2D png = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            Assert.IsTrue(png.LoadImage(after));
            Color32[] pixels = png.GetPixels32();
            for (int y = 0; y < expectedHeight; ++y)
            {
                for (int x = 0; x < expectedWidth; ++x)
                {
                    Color32 expected = x < width && y < height ? Color.white : Color.clear;
                    Assert.AreEqual(expected, pixels[y * expectedWidth + x]);
                }
            }
            SpriteCanvasResult repeated = SpriteCanvasAPI.Grow(
                paths,
                SpriteCanvasSize.Automatic,
                applyChanges: true
            );
            Assert.IsEmpty(repeated.Errors);
            Assert.IsEmpty(repeated.Changes);
            Assert.AreEqual(1, repeated.Unchanged);
            CollectionAssert.AreEqual(after, File.ReadAllBytes(fullPath));
            Assert.AreEqual(meta, File.ReadAllText(fullPath + ".meta"));
        }

        [Test]
        public void GrowthKeepsCustomShapesAndAnExternalPivotInPlace()
        {
            string path = $"{Root}/shapes.png";
            TextureImporter importer = WriteCanvas(path, 67, 71, false);
            TextureImporterSettings settings = new();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.Tight;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = new Vector2(-0.5f, 1.75f);
            importer.SetTextureSettings(settings);
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            Vector2[] triangle = { new(-21f, 15f), new(17f, 13f), new(4f, -17f) };
            WriteShape(path, "outline", triangle);
            WriteShape(path, "physicsShape", triangle);
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Vector2 pivot = sprite.pivot;
            Vector2[] vertices = sprite.vertices;
            Assert.AreEqual(3, vertices.Length);
            List<Vector2> physics = ReadPhysicsShape(path);

            SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                new[] { path },
                SpriteCanvasSize.PowerOfTwo,
                applyChanges: true
            );

            Assert.IsEmpty(result.Errors);
            Assert.AreEqual(new Vector2Int(128, 128), result.Changes[path]);
            sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Assert.AreEqual(pivot.x, sprite.pivot.x, 0.001f);
            Assert.AreEqual(pivot.y, sprite.pivot.y, 0.001f);
            Vector2[] actual = sprite.vertices;
            Assert.AreEqual(vertices.Length, actual.Length);
            int count = actual.Length;
            for (int i = 0; i < count; ++i)
            {
                Assert.AreEqual(vertices[i].x, actual[i].x, 0.001f);
                Assert.AreEqual(vertices[i].y, actual[i].y, 0.001f);
            }
            AssertPhysicsShape(path, physics, 1f);
        }

        [Test]
        public void RoundedCropKeepsThePresetPivotAndBorderOnTheDrawing()
        {
            string path = $"{Root}/border.png";
            WriteOffCenterSprite(path);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            TextureImporterSettings settings = new();
            importer.ReadTextureSettings(settings);
            settings.spriteAlignment = (int)SpriteAlignment.TopRight;
            settings.spriteBorder = new Vector4(20f, 26f, 46f, 44f);
            settings.mipmapEnabled = false;
            importer.SetTextureSettings(settings);
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();

            SpriteCropperAPI.CropResult result = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions { CanvasSize = SpriteCanvasSize.Automatic }
            );

            Assert.AreEqual(SpriteCropperAPI.CropStatus.Success, result.Status, result.Error);
            TrackAssetPath(result.OutputPath);
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(result.OutputPath);
            Assert.AreEqual(new Vector2(72f, 68f), sprite.rect.size);
            Assert.AreEqual(112f, sprite.pivot.x, 0.01f);
            Assert.AreEqual(104f, sprite.pivot.y, 0.01f);
            Assert.AreEqual(new Vector4(4f, 2f, 6f, 8f), sprite.border);
        }

        [Test]
        public void WindowOnlySkipsAfterRoundingAndPreviewRequiresConfirmation()
        {
            string path = $"{Root}/full.png";
            _ = WriteCanvas(path, 65, 71, false);
            SpriteCropper window = Track(ScriptableObject.CreateInstance<SpriteCropper>());
            Assert.AreEqual(SpriteCanvasSize.Exact, window._canvasSize);
            Assert.AreEqual(SpriteCanvasSize.Exact, new SpriteCropperAPI.CropOptions().CanvasSize);
            window._canvasSize = SpriteCanvasSize.Automatic;
            window._overwriteOriginals = true;
            window._onlyNecessary = true;
            window._filesToProcess = new List<string> { path };
            byte[] before = File.ReadAllBytes(RelToFull(path));
            Assert.IsTrue(EditorUi.Suppress);
            window.PreviewGrowth(window._filesToProcess);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(RelToFull(path)));

            window.ProcessFoundSprites();

            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Assert.AreEqual(new Vector2(68f, 72f), sprite.rect.size);
            SpriteCropperAPI.CropResult repeat = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions
                {
                    CanvasSize = SpriteCanvasSize.Automatic,
                    OnlyNecessary = true,
                    OverwriteOriginals = true,
                }
            );
            Assert.AreEqual(
                SpriteCropperAPI.CropStatus.SkippedNoChange,
                repeat.Status,
                repeat.Error
            );
        }

        [Test]
        public void GrowthPreservesSheetSlicesAndRejectsMipmappedSheets()
        {
            string path = $"{Root}/sheet.png";
            TextureImporter importer = WriteCanvas(path, 65, 71, true);
            SetSheetSlices(importer);
            byte[] before = File.ReadAllBytes(RelToFull(path));
            SpriteCanvasResult refused = SpriteCanvasAPI.Grow(
                new[] { path },
                SpriteCanvasSize.Automatic,
                applyChanges: true
            );
            Assert.AreEqual(1, refused.Errors.Count);
            StringAssert.Contains("mipmaps", refused.Errors[0]);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(RelToFull(path)));

            importer.mipmapEnabled = false;
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            List<string> slices = DescribeSheet(path);
            Assert.AreEqual(2, slices.Count);
            SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                new[] { path },
                SpriteCanvasSize.Automatic,
                applyChanges: true
            );
            Assert.IsEmpty(result.Errors);
            Assert.AreEqual(new Vector2Int(68, 72), result.Changes[path]);
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.AreEqual(68, texture.width);
            Assert.AreEqual(72, texture.height);
            CollectionAssert.AreEquivalent(slices, DescribeSheet(path));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GrowthRefusesImportLimitsWithoutChangingTheSource(bool platformOverride)
        {
            string path = $"{Root}/limited-{platformOverride}.png";
            TextureImporter importer = WriteCanvas(path, 65, 71, false);
            TextureImporterPlatformSettings settings = platformOverride
                ? importer.GetPlatformTextureSettings("Standalone")
                : importer.GetDefaultPlatformTextureSettings();
            settings.overridden = platformOverride;
            settings.maxTextureSize = 64;
            importer.SetPlatformTextureSettings(settings);
            importer.SaveAndReimport();

            byte[] before = File.ReadAllBytes(RelToFull(path));
            string meta = File.ReadAllText(RelToFull(path) + ".meta");
            SpriteCanvasResult refused = SpriteCanvasAPI.Grow(
                new[] { path },
                SpriteCanvasSize.BlockAligned,
                applyChanges: true
            );
            Assert.AreEqual(1, refused.Errors.Count);
            string reason = platformOverride ? "Standalone Max Size" : "Max Size";
            StringAssert.Contains(reason, refused.Errors[0]);
            SpriteCropperAPI.CropResult crop = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions
                {
                    CanvasSize = SpriteCanvasSize.Automatic,
                    OverwriteOriginals = true,
                }
            );
            StringAssert.Contains(reason, crop.Error);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(RelToFull(path)));
            Assert.AreEqual(meta, File.ReadAllText(RelToFull(path) + ".meta"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExplicitRgbFormatsCannotDiscardCanvasTransparency(bool platform)
        {
            string path = $"{Root}/opaque-{platform}.png";
            TextureImporter importer = WriteCanvas(path, 65, 71, false);
            TextureImporterPlatformSettings settings = platform
                ? importer.GetPlatformTextureSettings("Standalone")
                : importer.GetDefaultPlatformTextureSettings();
            settings.overridden = true;
            settings.format = TextureImporterFormat.RGB24;
            importer.SetPlatformTextureSettings(settings);
            importer.SaveAndReimport();
            AssertRefusesCanvasChanges(path, nameof(TextureImporterFormat.RGB24));
        }

#if UNITY_2022_1_OR_NEWER
        [TestCase(TextureImporterSwizzle.One)]
        [TestCase(TextureImporterSwizzle.Zero)]
        [TestCase(TextureImporterSwizzle.R)]
        [TestCase(TextureImporterSwizzle.G)]
        [TestCase(TextureImporterSwizzle.B)]
        [TestCase(TextureImporterSwizzle.OneMinusR)]
        [TestCase(TextureImporterSwizzle.OneMinusG)]
        [TestCase(TextureImporterSwizzle.OneMinusB)]
        [TestCase(TextureImporterSwizzle.OneMinusA)]
        public void CanvasRequiresInputAlphaAfterSwizzling(TextureImporterSwizzle swizzle)
        {
            string path = $"{Root}/swizzle-{swizzle}.png";
            TextureImporter importer = WriteCanvas(path, 65, 71, false);
            importer.swizzleA = swizzle;
            importer.SaveAndReimport();
            Assert.AreEqual(swizzle, importer.swizzleA);
            AssertRefusesCanvasChanges(path, "alpha swizzle");
        }
#endif

        [Test]
        public void AnimatedPngKeepsItsFramesDuringGrowthAndOverwrite()
        {
            string path = $"{Root}/animation.png";
            WriteAnimatedPng(path);
            AssertRefusesCanvasChanges(path, "animated PNG");

            SpriteCropperAPI.CropResult exact = SpriteCropperAPI.Crop(
                path,
                new SpriteCropperAPI.CropOptions { LeftPadding = 1, OverwriteOriginals = true }
            );
            Assert.AreEqual(SpriteCropperAPI.CropStatus.FatalError, exact.Status);
            StringAssert.Contains("animated PNG", exact.Error);
            CollectionAssert.AreEqual(
                System.Convert.FromBase64String(AnimatedPng),
                File.ReadAllBytes(RelToFull(path))
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OnlyAnAnimationControlChunkMarksAnAnimatedPng(bool animated)
        {
            string path = $"{Root}/metadata-{animated}.png";
            CreatePngWithOpaqueRect(path, 5, 5, 0, 0, 5, 5, Color.red);
            TrackAssetPath(path);
            byte[] png = animated
                ? System.Convert.FromBase64String(AnimatedPng)
                : File.ReadAllBytes(RelToFull(path));
            byte[] stamped = PngTextChunk.Insert(png, "Comment", "acTL");
            File.WriteAllBytes(RelToFull(path), stamped);
            _ = SourceImageFile.ReadHeader(path, out bool foundInFile);
            Assert.AreEqual(animated, foundInFile);
            Assert.AreEqual(animated, SourceImageFile.IsAnimatedPng(stamped));
        }

        [Test]
        public void GrowthChecksOverridesForUnlistedBuildTargets()
        {
            const string Platform = "CanvasTestPlatform";
            string path = $"{Root}/custom-platform.png";
            TextureImporter importer = WriteCanvas(path, 65, 71, false);
            TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(
                Platform
            );
            settings.name = Platform;
            settings.overridden = true;
            settings.maxTextureSize = 64;
            importer.SetPlatformTextureSettings(settings);
            importer.SaveAndReimport();
            Assert.IsTrue(importer.GetPlatformTextureSettings(Platform).overridden);

            SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                new[] { path },
                SpriteCanvasSize.Automatic
            );

            Assert.AreEqual(1, result.Errors.Count);
            StringAssert.Contains(Platform, result.Errors[0]);
            Assert.IsEmpty(result.Changes);
        }

        [Test]
        public void AutomaticFormatAddsRealAlphaToAnRgbPngWithoutRecoveryFiles()
        {
            string path = $"{Root}/opaque-rgb.png";
            Texture2D rgb = Track(new Texture2D(65, 71, TextureFormat.RGB24, false));
            Color[] colors = new Color[65 * 71];
            System.Array.Fill(colors, Color.white);
            rgb.SetPixels(colors);
            rgb.Apply();
            File.WriteAllBytes(RelToFull(path), rgb.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TrackAssetPath(path);
            TextureImporter importer = ImportAsSprite(
                path,
                TextureImporterCompression.Uncompressed
            );
            importer.isReadable = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
            Assert.IsFalse(importer.DoesSourceTextureHaveAlpha());
            string recovery = Path.Combine(
                Path.GetDirectoryName(Application.dataPath),
                "Library",
                "SpriteCanvasRecovery"
            );
            string[] before = Directory.Exists(recovery)
                ? Directory.GetDirectories(recovery)
                : System.Array.Empty<string>();

            SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                new[] { path },
                SpriteCanvasSize.Automatic,
                applyChanges: true
            );

            Assert.IsEmpty(result.Errors);
            Texture2D grown = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.AreEqual(1f, grown.GetPixel(64, 70).a);
            Assert.AreEqual(0f, grown.GetPixel(67, 71).a);
            string[] after = Directory.Exists(recovery)
                ? Directory.GetDirectories(recovery)
                : System.Array.Empty<string>();
            CollectionAssert.AreEquivalent(before, after);
        }

        [Test]
        public void RoundedCropPreservesAnExistingDestinationWithSecondaryTextures()
        {
            string source = $"{Root}/lit.png";
            string output = $"{Root}/Cropped_lit.png";
            string normal = $"{Root}/normal.png";
            _ = WriteCanvas(source, 65, 71, false);
            _ = WriteCanvas(output, 65, 71, false);
            _ = WriteCanvas(normal, 65, 71, false);
            AssignSecondaryTextures(
                output,
                new SecondarySpriteTexture[]
                {
                    new()
                    {
                        name = "_NormalMap",
                        texture = AssetDatabase.LoadAssetAtPath<Texture2D>(normal),
                    },
                }
            );

            AssertRefusesDestination(source, output, "_NormalMap");
        }

        [Test]
        public void RoundedCropPreservesAnExistingDestinationWithSlices()
        {
            string source = $"{Root}/hero.png";
            string output = $"{Root}/Cropped_hero.png";
            _ = WriteCanvas(source, 65, 71, false);
            SetSheetSlices(WriteCanvas(output, 65, 71, false));
            List<string> slices = DescribeSheet(output);
            Assert.AreEqual(2, slices.Count);

            AssertRefusesDestination(source, output, "sprite sheet");
            CollectionAssert.AreEquivalent(slices, DescribeSheet(output));
        }

        [Test]
        public void RoundedCropChecksTheExistingDestinationFormat()
        {
            string source = $"{Root}/art.png";
            string output = $"{Root}/Cropped_art.png";
            _ = WriteCanvas(source, 65, 71, false);
            TextureImporter destination = WriteCanvas(output, 30, 30, false);
            TextureImporterPlatformSettings platform = destination.GetPlatformTextureSettings(
                "Standalone"
            );
            platform.overridden = true;
            platform.format = TextureImporterFormat.RGB24;
            destination.SetPlatformTextureSettings(platform);
            destination.SaveAndReimport();
            AssertRefusesDestination(source, output, nameof(TextureImporterFormat.RGB24));
        }

#if UNITY_2022_1_OR_NEWER
        [Test]
        public void RoundedCropChecksTheExistingDestinationSwizzle()
        {
            string source = $"{Root}/image.png";
            string output = $"{Root}/Cropped_image.png";
            _ = WriteCanvas(source, 65, 71, false);
            TextureImporter destination = WriteCanvas(output, 30, 30, false);
            destination.swizzleA = TextureImporterSwizzle.One;
            destination.SaveAndReimport();
            AssertRefusesDestination(source, output, "alpha swizzle");
        }
#endif

        [Test]
        public void CropNeverFlattensAnExistingAnimatedDestination()
        {
            string source = $"{Root}/icon.png";
            string output = $"{Root}/Cropped_icon.png";
            _ = WriteCanvas(source, 65, 71, false);
            WriteAnimatedPng(output);
            AssertRefusesDestination(source, output, "animated PNG");
        }

        [Test]
        public void RoundedOverwriteRefusesAReadOnlyImage()
        {
            string path = $"{Root}/readonly.png";
            _ = WriteCanvas(path, 65, 71, false);
            string fullPath = RelToFull(path);
            byte[] image = File.ReadAllBytes(fullPath);
            FileAttributes attributes = File.GetAttributes(fullPath);
            try
            {
                File.SetAttributes(fullPath, attributes | FileAttributes.ReadOnly);
                SpriteCropperAPI.CropResult crop = SpriteCropperAPI.Crop(
                    path,
                    new SpriteCropperAPI.CropOptions
                    {
                        CanvasSize = SpriteCanvasSize.Automatic,
                        OverwriteOriginals = true,
                    }
                );
                Assert.AreEqual(SpriteCropperAPI.CropStatus.FatalError, crop.Status);
                StringAssert.Contains("open for editing", crop.Error);
                CollectionAssert.AreEqual(image, File.ReadAllBytes(fullPath));
            }
            finally
            {
                File.SetAttributes(fullPath, attributes);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ImportFailureRestoresBothOriginalsOrKeepsANewerEdit(bool otherWriter)
        {
            string path = $"{Root}/recovery.png";
            _ = WriteCanvas(path, 65, 71, false);
            string fullPath = RelToFull(path);
            string guid = AssetDatabase.AssetPathToGUID(path);
            byte[] image = File.ReadAllBytes(fullPath);
            byte[] meta = File.ReadAllBytes(fullPath + ".meta");
            byte[] replacement = null;
            if (otherWriter)
            {
                string newer = $"{Root}/newer.png";
                _ = WriteCanvas(newer, 11, 13, false);
                replacement = File.ReadAllBytes(RelToFull(newer));
            }
            try
            {
                LogAssert.Expect(LogType.Error, SpriteCanvasImportFailure.Arm(path, replacement));
                SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                    new[] { path },
                    SpriteCanvasSize.Automatic,
                    applyChanges: true
                );
                Assert.IsTrue(SpriteCanvasImportFailure.SawLargerImage);
                Assert.AreEqual(1, result.Errors.Count);
                StringAssert.Contains("Simulated import failure", result.Errors[0]);
                Assert.IsEmpty(result.Changes);
                CollectionAssert.AreEqual(replacement ?? image, File.ReadAllBytes(fullPath));
                if (otherWriter)
                {
                    Match match = Regex.Match(result.Errors[0], @"Originals saved in '([^']+)'");
                    Assert.IsTrue(match.Success, result.Errors[0]);
                    string directory = match.Groups[1].Value;
                    string root = Path.Combine(
                        Path.GetDirectoryName(Application.dataPath),
                        "Library",
                        "SpriteCanvasRecovery"
                    );
                    Assert.AreEqual(root, Path.GetDirectoryName(directory));
                    string backup = Path.Combine(directory, Path.GetFileName(path));
                    try
                    {
                        CollectionAssert.AreEqual(image, File.ReadAllBytes(backup));
                        CollectionAssert.AreEqual(meta, File.ReadAllBytes(backup + ".meta"));
                    }
                    finally
                    {
                        File.Delete(backup);
                        File.Delete(backup + ".meta");
                        Directory.Delete(directory);
                    }
                    return;
                }

                CollectionAssert.AreEqual(meta, File.ReadAllBytes(fullPath + ".meta"));
                AssetDatabase.ImportAsset(
                    path,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport
                );
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(path));
                Assert.AreEqual(new Vector2(65, 71), sprite.rect.size);
                Assert.AreEqual(new Vector2(32.5f, 35.5f), sprite.pivot);
                SpriteCanvasResult retry = SpriteCanvasAPI.Grow(
                    new[] { path },
                    SpriteCanvasSize.Automatic
                );
                Assert.AreEqual(new Vector2Int(68, 72), retry.Changes[path]);
            }
            finally
            {
                SpriteCanvasImportFailure.Reset();
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void FailedGrowthLeavesEarlierUndoAndRedoIntact(
            bool importFlushesUndo,
            bool editStillPending
        )
        {
            string path = $"{Root}/failed-undo.png";
            TextureImporter importer = WriteCanvas(path, 65, 71, false);
            string fullPath = RelToFull(path);
            byte[] image = File.ReadAllBytes(fullPath);
            byte[] meta = File.ReadAllBytes(fullPath + ".meta");
            GameObject marker = Track(new GameObject("Earlier edit"));
            Undo.IncrementCurrentGroup();
            try
            {
                Undo.RecordObject(marker.transform, "Move Marker");
                marker.transform.localPosition = Vector3.right;
                if (!editStillPending)
                {
                    Undo.FlushUndoRecordObjects();
                    Undo.IncrementCurrentGroup();
                }
                LogAssert.Expect(LogType.Error, SpriteCanvasImportFailure.Arm(path, null));
                SpriteCanvasImportFailure.FlushUndo = importFlushesUndo;
                SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                    new[] { path },
                    SpriteCanvasSize.Automatic,
                    applyChanges: true
                );
                Assert.IsTrue(SpriteCanvasImportFailure.SawLargerImage);
                Assert.AreEqual(1, result.Errors.Count);
                Assert.IsEmpty(result.Changes);
                Assert.AreEqual(Vector3.right, marker.transform.localPosition);

                Undo.PerformUndo();
                Assert.AreEqual(Vector3.zero, marker.transform.localPosition);
                Undo.PerformRedo();
                Assert.AreEqual(Vector3.right, marker.transform.localPosition);
                importer = AssetImporter.GetAtPath(path) as TextureImporter;
                Assert.IsTrue(importer != null);
                importer.SaveAndReimport();
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                Assert.IsTrue(sprite != null);
                Assert.AreEqual(new Vector2(32.5f, 35.5f), sprite.pivot);
                CollectionAssert.AreEqual(image, File.ReadAllBytes(fullPath));
                CollectionAssert.AreEqual(meta, File.ReadAllBytes(fullPath + ".meta"));
            }
            finally
            {
                SpriteCanvasImportFailure.Reset();
                Undo.ClearUndo(marker.transform);
                if (importer != null)
                {
                    Undo.ClearUndo(importer);
                }
                Undo.IncrementCurrentGroup();
            }
        }

        [Test]
        public void CanvasUndoChangesOnlyImporterSettings()
        {
            string path = $"{Root}/undo.png";
            TextureImporter importer = WriteCanvas(path, 65, 71, false);
            TextureImporterSettings settings = new();
            importer.ReadTextureSettings(settings);
            int initialAlignment = settings.spriteAlignment;
            Undo.IncrementCurrentGroup();
            try
            {
                SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                    new[] { path },
                    SpriteCanvasSize.Automatic,
                    applyChanges: true
                );
                Assert.IsEmpty(result.Errors);
                byte[] grown = File.ReadAllBytes(RelToFull(path));
                Undo.PerformUndo();
                importer = AssetImporter.GetAtPath(path) as TextureImporter;
                Assert.IsTrue(importer != null);
                importer.ReadTextureSettings(settings);
                Assert.AreEqual(initialAlignment, settings.spriteAlignment);
                CollectionAssert.AreEqual(grown, File.ReadAllBytes(RelToFull(path)));
            }
            finally
            {
                if (importer != null)
                {
                    Undo.ClearUndo(importer);
                }
                Undo.IncrementCurrentGroup();
            }
        }

        [Test]
        public void GrowthRejectsUnknownRulesAndNonProjectPngs()
        {
            Assert.AreEqual(1, SpriteCanvasAPI.Grow(null, SpriteCanvasSize.Automatic).Errors.Count);
            Assert.AreEqual(
                1,
                SpriteCanvasAPI.Grow(new[] { "Assets/Icon.png" }, (SpriteCanvasSize)99).Errors.Count
            );
            string[] paths =
            {
                null,
                "Assets",
                "Assets/../Icon.png",
                "Packages/Icon.png",
                "Assets/Icon.jpg",
            };
            SpriteCanvasResult refused = SpriteCanvasAPI.Grow(
                paths,
                SpriteCanvasSize.Automatic,
                applyChanges: true
            );
            Assert.AreEqual(paths.Length, refused.Errors.Count);
            Assert.IsEmpty(refused.Changes);
        }

        [Test]
        public void CanvasWriteLeavesBothFilesAloneWhenTheMetadataChangedDuringEncoding()
        {
            string path = $"{Root}/original.png";
            string grown = $"{Root}/larger.png";
            _ = WriteCanvas(grown, 68, 72, false);
            TextureImporter importer = WriteCanvas(path, 65, 71, false);
            string fullPath = RelToFull(path);
            string meta = fullPath + ".meta";
            byte[] original = File.ReadAllBytes(fullPath);
            byte[] metadata = File.ReadAllBytes(meta);
            TextureImporterSettings settings = new();
            importer.ReadTextureSettings(settings);
            Assert.IsTrue(SingleSpriteShapes.TryRead(importer, out SingleSpriteShapes shapes));
            SpriteCropper.CropComputation crop = SpriteCropper.PlaceOnCanvas(
                65,
                71,
                new Vector2(0.5f, 0.5f),
                new RectInt(0, 0, 65, 71),
                new Vector2Int(68, 72),
                hasVisible: true,
                onlyNecessary: true
            );
            File.AppendAllText(meta, "\n# Edited while the larger image was being encoded.\n");
            byte[] newer = File.ReadAllBytes(meta);
            byte[] png = File.ReadAllBytes(RelToFull(grown));
            SpriteCanvasWrite write = new(path, new Vector2Int(65, 71), original, metadata);

            IOException error = Assert.Throws<IOException>(() =>
                write.Publish(importer, settings, shapes, crop, png)
            );
            StringAssert.Contains(".meta", error.Message);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(fullPath));
            CollectionAssert.AreEqual(newer, File.ReadAllBytes(meta));
        }

        [Test]
        public void GrowthReportsAReadOnlyMetaFileBeforeChangingThePng()
        {
            string path = $"{Root}/locked.png";
            _ = WriteCanvas(path, 65, 71, false);
            byte[] before = File.ReadAllBytes(RelToFull(path));
            string meta = RelToFull(path) + ".meta";
            byte[] settings = File.ReadAllBytes(meta);
            FileAttributes attributes = File.GetAttributes(meta);
            try
            {
                File.SetAttributes(meta, attributes | FileAttributes.ReadOnly);
                foreach (bool apply in new[] { false, true })
                {
                    SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                        new[] { path },
                        SpriteCanvasSize.Automatic,
                        applyChanges: apply
                    );
                    Assert.AreEqual(1, result.Errors.Count);
                    StringAssert.Contains(".meta", result.Errors[0]);
                    Assert.IsEmpty(result.Changes);
                    CollectionAssert.AreEqual(before, File.ReadAllBytes(RelToFull(path)));
                    CollectionAssert.AreEqual(settings, File.ReadAllBytes(meta));
                }
            }
            finally
            {
                File.SetAttributes(meta, attributes);
            }
        }

        [Test]
        public void MixedBatchLeavesFilesThatWouldLoseAlphaAlone()
        {
            string blocked = $"{Root}/noalpha.png";
            string ready = $"{Root}/ready.png";
            TextureImporter importer = WriteCanvas(blocked, 65, 71, false);
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.SaveAndReimport();
            _ = WriteCanvas(ready, 65, 71, false);
            byte[] before = File.ReadAllBytes(RelToFull(blocked));
            string meta = File.ReadAllText(RelToFull(blocked) + ".meta");

            SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                new[] { blocked, ready },
                SpriteCanvasSize.Automatic,
                applyChanges: true
            );

            Assert.AreEqual(1, result.Errors.Count);
            StringAssert.Contains(blocked, result.Errors[0]);
            StringAssert.Contains("alpha", result.Errors[0]);
            Assert.AreEqual(1, result.Changes.Count);
            Assert.AreEqual(new Vector2Int(68, 72), result.Changes[ready]);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(RelToFull(blocked)));
            Assert.AreEqual(meta, File.ReadAllText(RelToFull(blocked) + ".meta"));
        }

        [Test]
        public void FailedGrowthLeavesTheImageAndMetadataAlone()
        {
            string path = $"{Root}/blocked.png";
            _ = WriteCanvas(path, 65, 71, false);
            string fullPath = RelToFull(path);
            byte[] before = File.ReadAllBytes(fullPath);
            string meta = File.ReadAllText(fullPath + ".meta");
            string ownershipPath =
                fullPath + DurableFile.TemporarySuffix + DurableFile.OwnershipSuffix;
            Directory.CreateDirectory(ownershipPath);
            try
            {
                SpriteCanvasResult result = SpriteCanvasAPI.Grow(
                    new[] { path },
                    SpriteCanvasSize.BlockAligned,
                    applyChanges: true
                );
                Assert.AreEqual(1, result.Errors.Count);
                Assert.IsEmpty(result.Changes);
                CollectionAssert.AreEqual(before, File.ReadAllBytes(fullPath));
                Assert.AreEqual(meta, File.ReadAllText(fullPath + ".meta"));
            }
            finally
            {
                Directory.Delete(ownershipPath, recursive: true);
            }
        }

        private void AssertCropWidth(int expected, SpriteCropperAPI.CropResult result)
        {
            Assert.That(
                result.Status,
                Is.EqualTo(SpriteCropperAPI.CropStatus.Success),
                result.Error
            );
            TrackAssetPath(result.OutputPath);
            Texture2D output = AssetDatabase.LoadAssetAtPath<Texture2D>(result.OutputPath);
            Assert.IsTrue(output != null);
            Assert.That(output.width, Is.EqualTo(expected));
        }

        private void WriteRefusedFile(string path)
        {
            const int Size = 16;
            EnsureFolder(Root);
            TextureImporterCompression compression = TextureImporterCompression.Uncompressed;
            switch (Path.GetExtension(path))
            {
                case ".tga":
                    _ = WritePattern(path, Size, 4, true);
                    compression = TextureImporterCompression.Compressed;
                    break;
                case ".psd":
                    File.WriteAllBytes(RelToFull(path), CreatePsd(Size));
                    break;
                default:
                    File.WriteAllBytes(
                        RelToFull(path),
                        System.Convert.FromBase64String(SixteenBitPng)
                    );
                    break;
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TrackAssetPath(path);
            _ = ImportAsSprite(path, compression);
        }

        private TextureImporter WriteCanvas(
            string path,
            int width,
            int height,
            bool mipmaps,
            bool bc7 = false
        )
        {
            CreatePngWithOpaqueRect(path, width, height, 0, 0, width, height, Color.white);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TrackAssetPath(path);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.textureCompression = bc7
                ? TextureImporterCompression.Compressed
                : TextureImporterCompression.Uncompressed;
            importer.isReadable = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = mipmaps;
            if (bc7)
            {
                TextureImporterPlatformSettings platform = importer.GetPlatformTextureSettings(
                    "Standalone"
                );
                platform.overridden = true;
                platform.format = TextureImporterFormat.BC7;
                importer.SetPlatformTextureSettings(platform);
            }
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            return importer;
        }

        private void WriteAnimatedPng(string path)
        {
            EnsureFolder(Root);
            File.WriteAllBytes(RelToFull(path), System.Convert.FromBase64String(AnimatedPng));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TrackAssetPath(path);
            _ = ImportAsSprite(path, TextureImporterCompression.Uncompressed);
        }

        /// <summary>Writes a 128x128 sprite with 70x66 opaque pixels that are 16 from the left and 24 from the bottom.</summary>
        private void WriteOffCenterSprite(string path)
        {
            CreatePngWithOpaqueRect(path, 128, 128, 16, 24, 70, 66, Color.white);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            _ = ImportAsSprite(path, TextureImporterCompression.Uncompressed);
        }

        private void WriteSprite(string path, int margin)
        {
            _ = WritePattern(path, 16, margin, false);
            _ = ImportAsSprite(path, TextureImporterCompression.Uncompressed);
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
