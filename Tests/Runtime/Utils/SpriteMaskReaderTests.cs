// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [Category("Fast")]
    public sealed class SpriteMaskReaderTests : CommonTestBase
    {
        [TestCase(TextureFormat.RGB565, false)]
        [TestCase(TextureFormat.RGB565, true)]
        [TestCase(TextureFormat.RGBA4444, false)]
        [TestCase(TextureFormat.RGBA4444, true)]
        public void PackedSixteenBitRegionsMatchEveryNativePixelEncoding(
            TextureFormat format,
            bool mipmaps
        )
        {
            const int regionWidth = 256;
            const int regionHeight = 256;
            const int sourceWidth = regionWidth + 1;
            ushort[] encoded = new ushort[sourceWidth * regionHeight];
            for (int row = 0; row < regionHeight; ++row)
            {
                for (int column = 0; column < regionWidth; ++column)
                {
                    encoded[row * sourceWidth + column + 1] = (ushort)(row * regionWidth + column);
                }
            }
            Texture2D texture = Track(new Texture2D(sourceWidth, regionHeight, format, mipmaps));
            texture.SetPixelData(encoded, 0);
            texture.Apply();
            Color32[] expected = texture.GetPixels32();
            Sprite sprite = Track(
                Sprite.Create(
                    texture,
                    new Rect(1, 0, regionWidth, regionHeight),
                    new Vector2(0.25f, 0.75f),
                    2f
                )
            );
            Assert.That(
                SpriteMaskReader.TryReadPixels(
                    sprite,
                    out SpritePixelRegion region,
                    out string error
                ),
                Is.True,
                error
            );
            Assert.That(region.Pixels.Length, Is.EqualTo(regionWidth * regionHeight));
            Assert.That(region.TextureWidth, Is.EqualTo(regionWidth));
            Assert.That(region.Region, Is.EqualTo(new RectInt(0, 0, regionWidth, regionHeight)));
            Assert.That(
                region.Pivot,
                Is.EqualTo(new Vector2(regionWidth * 0.25f, regionHeight * 0.75f))
            );
            Assert.That(region.UnitsPerPixel, Is.EqualTo(new Vector2(0.5f, 0.5f)));
            for (int row = 0; row < regionHeight; ++row)
            {
                for (int column = 0; column < regionWidth; ++column)
                {
                    Color32 original = expected[row * sourceWidth + column + 1];
                    Color32 actual = region.GetPixel(column, row);
                    if (
                        actual.r != original.r
                        || actual.g != original.g
                        || actual.b != original.b
                        || actual.a != original.a
                    )
                    {
                        Assert.Fail(
                            $"{format} encoding {row * regionWidth + column}: expected {original}, got {actual}."
                        );
                    }
                }
            }
            Sprite corner = Track(
                Sprite.Create(
                    texture,
                    new Rect(sourceWidth - 1, regionHeight - 1, 1, 1),
                    Vector2.zero
                )
            );
            Assert.That(
                SpriteMaskReader.TryReadPixels(
                    corner,
                    out SpritePixelRegion cornerRegion,
                    out error
                ),
                Is.True,
                error
            );
            Assert.That(cornerRegion.Pixels.Length, Is.EqualTo(1));
            Assert.That(cornerRegion.GetPixel(0, 0), Is.EqualTo(expected[expected.Length - 1]));
            region.Pixels[0] = default;
            CollectionAssert.AreEqual(expected, texture.GetPixels32());
        }

        [TestCase(TextureFormat.RGBA32, false)]
        [TestCase(TextureFormat.RGBA32, true)]
        [TestCase(TextureFormat.ARGB32, false)]
        [TestCase(TextureFormat.ARGB32, true)]
        public void WholeOwnedSnapshotsMatchPixelsPivotAndScaleAndSurviveTextureLoss(
            TextureFormat format,
            bool mipmaps
        )
        {
            const int size = 16;
            Texture2D texture = Track(new Texture2D(size, size, format, mipmaps));
            Color32[] original = new Color32[size * size];
            for (int index = 0; index < original.Length; ++index)
            {
                original[index] = new Color32(
                    (byte)(index * 5),
                    (byte)(255 - index * 3),
                    (byte)(index * 7),
                    (byte)(index * 11)
                );
            }
            texture.SetPixels32(original);
            texture.Apply();
            Color32[] expected = texture.GetPixels32();
            Sprite sprite = Track(
                Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.25f, 0.75f), 4f)
            );
            Assert.IsTrue(
                SpriteMaskReader.TryReadPixels(
                    sprite,
                    out SpritePixelRegion region,
                    out string error
                ),
                error
            );
            Assert.That(region.Pixels, Is.Not.Null);
            Assert.AreEqual(size * size, region.Pixels.Length);
            Assert.AreEqual(size, region.TextureWidth);
            Assert.AreEqual(new RectInt(0, 0, size, size), region.Region);
            Assert.AreEqual(new Vector2(size * 0.25f, size * 0.75f), region.Pivot);
            Assert.AreEqual(new Vector2(0.25f, 0.25f), region.UnitsPerPixel);
            for (int index = 0; index < expected.Length; ++index)
            {
                Assert.AreEqual(expected[index], region.GetPixel(index % size, index / size));
            }
            Color32[] snapshot = region.Pixels;
            int expectedLength = snapshot.Length;
            texture.SetPixels32(new Color32[size * size]);
            texture.Apply(false, true);
            Assert.IsFalse(texture.isReadable);
            Assert.AreEqual(expectedLength, region.Pixels.Length);
            CollectionAssert.AreEqual(expected, snapshot);
            Assert.AreEqual(expected[0], region.GetPixel(0, 0));
            Assert.AreEqual(expected[expected.Length - 1], region.GetPixel(size - 1, size - 1));
        }

        [Test]
        public void CroppedOwnedSnapshotsStillMatchSourcePixels()
        {
            const int size = 16;
            Texture2D texture = Track(new Texture2D(size, size, TextureFormat.RGBA32, true));
            Color32[] original = new Color32[size * size];
            for (int index = 0; index < original.Length; ++index)
            {
                original[index] = new Color32(
                    (byte)(index * 3),
                    (byte)(index * 5),
                    (byte)(index * 7),
                    (byte)(index * 11)
                );
            }
            texture.SetPixels32(original);
            texture.Apply();
            original = texture.GetPixels32();
            Sprite sprite = Track(
                Sprite.Create(texture, new Rect(2, 3, 5, 4), new Vector2(0.25f, 0.75f), 2f)
            );
            Assert.IsTrue(
                SpriteMaskReader.TryReadPixels(
                    sprite,
                    out SpritePixelRegion region,
                    out string error
                ),
                error
            );
            Assert.AreEqual(20, region.Pixels.Length);
            Assert.AreEqual(5, region.TextureWidth);
            Assert.AreEqual(new RectInt(0, 0, 5, 4), region.Region);
            for (int row = 0; row < 4; ++row)
            {
                for (int column = 0; column < 5; ++column)
                {
                    Assert.AreEqual(
                        original[(row + 3) * size + column + 2],
                        region.GetPixel(column, row)
                    );
                }
            }
        }

        [TestCase(0, 0, 4, 3, false, TextureFormat.RGBA32)]
        [TestCase(0, 0, 4, 3, false, TextureFormat.RGB24)]
        [TestCase(1, 2, 3, 2, false, TextureFormat.RGBA32)]
        [TestCase(1, 2, 3, 2, false, TextureFormat.RGB24)]
        [TestCase(4, 5, 4, 3, true, TextureFormat.RGBA32)]
        [TestCase(4, 5, 4, 3, true, TextureFormat.RGB24)]
        [TestCase(7, 7, 1, 1, true, TextureFormat.RGBA32)]
        [TestCase(7, 7, 1, 1, true, TextureFormat.RGB24)]
        [TestCase(0, 0, 4, 3, false, TextureFormat.ARGB32)]
        [TestCase(1, 2, 3, 2, false, TextureFormat.ARGB32)]
        [TestCase(4, 5, 4, 3, true, TextureFormat.ARGB32)]
        [TestCase(7, 7, 1, 1, true, TextureFormat.ARGB32)]
        [TestCase(0, 0, 4, 3, false, TextureFormat.BGRA32)]
        [TestCase(1, 2, 3, 2, false, TextureFormat.BGRA32)]
        [TestCase(4, 5, 4, 3, true, TextureFormat.BGRA32)]
        [TestCase(7, 7, 1, 1, true, TextureFormat.BGRA32)]
        [TestCase(0, 0, 4, 3, false, TextureFormat.Alpha8)]
        [TestCase(1, 2, 3, 2, false, TextureFormat.Alpha8)]
        [TestCase(4, 5, 4, 3, true, TextureFormat.Alpha8)]
        [TestCase(7, 7, 1, 1, true, TextureFormat.Alpha8)]
        public void ReadableSubregionCopiesOnlyItsBaseMipPixels(
            int x,
            int y,
            int width,
            int height,
            bool mipmaps,
            TextureFormat format
        )
        {
            const int textureSize = 8;
            Texture2D texture = Track(new Texture2D(textureSize, textureSize, format, mipmaps));
            Color32[] original = new Color32[textureSize * textureSize];
            for (int index = 0; index < original.Length; ++index)
            {
                original[index] = new Color32(
                    (byte)(index * 3),
                    (byte)(255 - index),
                    (byte)(index * 2),
                    (byte)(index * 4)
                );
            }
            texture.SetPixels32(original);
            texture.Apply();
            original = texture.GetPixels32();
            Sprite sprite = Track(
                Sprite.Create(texture, new Rect(x, y, width, height), new Vector2(0.25f, 0.75f), 2f)
            );
            Assert.IsTrue(
                SpriteMaskReader.TryReadPixels(
                    sprite,
                    out SpritePixelRegion region,
                    out string error
                ),
                error
            );
            Assert.AreEqual(width * height, region.Pixels.Length);
            Assert.AreEqual(width, region.TextureWidth);
            Assert.AreEqual(new RectInt(0, 0, width, height), region.Region);
            Assert.AreEqual(new Vector2(width * 0.25f, height * 0.75f), region.Pivot);
            Assert.AreEqual(new Vector2(0.5f, 0.5f), region.UnitsPerPixel);
            for (int row = 0; row < height; ++row)
            {
                for (int column = 0; column < width; ++column)
                {
                    Assert.AreEqual(
                        original[(y + row) * textureSize + x + column],
                        region.GetPixel(column, row)
                    );
                }
            }
            CollectionAssert.AreEqual(original, texture.GetPixels32());
            region.Pixels[0] = default;
            CollectionAssert.AreEqual(original, texture.GetPixels32());
        }

        [TestCase(TextureFormat.ARGB32)]
        [TestCase(TextureFormat.RGB24)]
        [TestCase(TextureFormat.Alpha8)]
        public void OtherReadableFormatsKeepTheirConvertedPixelSemantics(TextureFormat format)
        {
            Texture2D texture = Track(new Texture2D(4, 4, format, false));
            Color32[] input = new Color32[16];
            for (int index = 0; index < input.Length; ++index)
            {
                input[index] = new Color32(
                    (byte)(index * 7),
                    (byte)(index * 11),
                    (byte)(index * 13),
                    (byte)(index * 17)
                );
            }
            texture.SetPixels32(input);
            texture.Apply();
            Color32[] expected = texture.GetPixels32();
            Sprite sprite = Track(Sprite.Create(texture, new Rect(1, 1, 2, 2), Vector2.zero));
            Assert.IsTrue(
                SpriteMaskReader.TryReadPixels(
                    sprite,
                    out SpritePixelRegion region,
                    out string error
                ),
                error
            );
            for (int row = 0; row < 2; ++row)
            {
                for (int column = 0; column < 2; ++column)
                {
                    Assert.AreEqual(
                        expected[(row + 1) * 4 + column + 1],
                        region.GetPixel(column, row)
                    );
                }
            }
        }

        [Test]
        public void InkQueryUsesTheSelectedSpriteRectangleAndItsLocalMapping()
        {
            Texture2D texture = Track(new Texture2D(4, 2, TextureFormat.RGBA32, false));
            Color32[] pixels =
            {
                new(0, 0, 0, 255),
                new(255, 255, 255, 255),
                new(255, 255, 255, 255),
                new(0, 0, 0, 255),
                new(0, 0, 0, 255),
                new(255, 255, 255, 255),
                new(255, 255, 255, 255),
                new(0, 0, 0, 255),
            };
            texture.SetPixels32(pixels);
            texture.Apply();
            Sprite sprite = Track(
                Sprite.Create(texture, new Rect(1, 0, 2, 2), new Vector2(0.25f, 0.75f), 2)
            );
            Assert.That(
                SpriteArtBounds.TryGetCentreOfLargestDarkestInkRegion(
                    sprite,
                    1f,
                    out Vector2 centre,
                    out string error
                ),
                Is.True,
                error
            );
            Assert.That(centre, Is.EqualTo(new Vector2(0.25f, -0.25f)));
            Assert.That(error, Is.Null);
            Assert.That(texture.isReadable, Is.True);
        }

        [Test]
        public void InkQueryRefusesMissingDestroyedAndUnreadableInputs()
        {
            Assert.That(
                SpriteArtBounds.TryGetCentreOfLargestDarkestInkRegion(
                    null,
                    0f,
                    out Vector2 centre,
                    out string error
                ),
                Is.False
            );
            Assert.That(centre, Is.EqualTo(Vector2.zero));
            Assert.That(string.IsNullOrWhiteSpace(error), Is.False);
            Texture2D texture = Track(new Texture2D(2, 2));
            Sprite sprite = Track(Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero));
            texture.Apply(false, true);
            Assert.That(
                SpriteArtBounds.TryGetCentreOfLargestDarkestInkRegion(
                    sprite,
                    0f,
                    out centre,
                    out error
                ),
                Is.False
            );
            Assert.That(error, Does.Contain("readable"));
            Assert.That(texture.isReadable, Is.False);
            UnityEngine.Object.DestroyImmediate(sprite); // UNH-SUPPRESS UNH001: Destroyed sprite behavior is under test; tracked for teardown.
            Assert.That(
                SpriteArtBounds.TryGetCentreOfLargestDarkestInkRegion(
                    sprite,
                    0f,
                    out centre,
                    out error
                ),
                Is.False
            );
            Assert.That(centre, Is.EqualTo(Vector2.zero));
        }

        [TestCase(0, true, true)]
        [TestCase(1, true, true)]
        [TestCase(128, true, false)]
        [TestCase(255, false, false)]
        public void ReadsSpriteRectangleThresholdPivotAndPixelSize(
            int threshold,
            bool first,
            bool second
        )
        {
            Texture2D texture = Track(new Texture2D(4, 2, TextureFormat.RGBA32, false));
            Color32[] pixels = new Color32[8];
            pixels[1] = new Color32(255, 255, 255, 128);
            pixels[2] = new Color32(255, 255, 255, 1);
            pixels[6] = new Color32(255, 255, 255, 255);
            texture.SetPixels32(pixels);
            texture.Apply();
            Sprite sprite = Track(
                Sprite.Create(texture, new Rect(1, 0, 2, 2), new Vector2(0.25f, 0.75f), 2)
            );
            Assert.IsTrue(
                SpriteMaskReader.TryRead(
                    sprite,
                    out SpriteAlphaMask mask,
                    out string error,
                    (byte)threshold
                ),
                error
            );
            Assert.AreEqual(2, mask.Width);
            Assert.AreEqual(2, mask.Height);
            Assert.AreEqual(new Vector2(0.5f, 1.5f), mask.Pivot);
            Assert.AreEqual(new Vector2(0.5f, 0.5f), mask.UnitsPerPixel);
            CollectionAssert.AreEqual(new[] { first, second, false, true }, mask.Pixels);
            Assert.IsTrue(texture.isReadable);
        }

        [Test]
        public void NonReadableRuntimeSpriteReturnsExplicitFailure()
        {
            Texture2D texture = Track(new Texture2D(2, 2));
            Sprite sprite = Track(Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero));
            texture.Apply(false, true);
            Assert.IsFalse(
                SpriteMaskReader.TryRead(sprite, out SpriteAlphaMask mask, out string error)
            );
            Assert.IsTrue(mask.Pixels == null);
            StringAssert.Contains("readable", error);
            Assert.IsFalse(texture.isReadable);
        }

        [Test]
        public void NullAndDestroyedSpritesReturnExplicitFailure()
        {
            Assert.IsFalse(
                SpriteMaskReader.TryRead(null, out SpriteAlphaMask mask, out string error)
            );
            Assert.IsTrue(mask.Pixels == null);
            Assert.IsFalse(string.IsNullOrEmpty(error));
            Texture2D texture = Track(new Texture2D(2, 2));
            Sprite sprite = Track(Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero));
            UnityEngine.Object.DestroyImmediate(sprite); // UNH-SUPPRESS: Exercises destroyed sprite handling.
            Assert.IsFalse(SpriteMaskReader.TryRead(sprite, out mask, out error));
            Assert.IsTrue(mask.Pixels == null);
            Assert.IsFalse(string.IsNullOrEmpty(error));
        }
    }
}
