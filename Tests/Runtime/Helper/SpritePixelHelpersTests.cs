// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SpritePixelHelpersTests : CommonTestBase
    {
        private static IEnumerable<TestCaseData> RotationCases()
        {
            yield return new TestCaseData(
                2,
                3,
                true,
                new[]
                {
                    NewColor(1, 0),
                    NewColor(1, 1),
                    NewColor(1, 2),
                    NewColor(0, 0),
                    NewColor(0, 1),
                    NewColor(0, 2),
                }
            ).SetName("RotateTexture90.Clockwise.TwoByThree");

            yield return new TestCaseData(
                2,
                3,
                false,
                new[]
                {
                    NewColor(0, 2),
                    NewColor(0, 1),
                    NewColor(0, 0),
                    NewColor(1, 2),
                    NewColor(1, 1),
                    NewColor(1, 0),
                }
            ).SetName("RotateTexture90.Counterclockwise.TwoByThree");

            yield return new TestCaseData(
                3,
                2,
                true,
                new[]
                {
                    NewColor(2, 0),
                    NewColor(2, 1),
                    NewColor(1, 0),
                    NewColor(1, 1),
                    NewColor(0, 0),
                    NewColor(0, 1),
                }
            ).SetName("RotateTexture90.Clockwise.ThreeByTwo");

            yield return new TestCaseData(
                3,
                2,
                false,
                new[]
                {
                    NewColor(0, 1),
                    NewColor(0, 0),
                    NewColor(1, 1),
                    NewColor(1, 0),
                    NewColor(2, 1),
                    NewColor(2, 0),
                }
            ).SetName("RotateTexture90.Counterclockwise.ThreeByTwo");

            yield return new TestCaseData(
                2,
                2,
                true,
                new[] { NewColor(1, 0), NewColor(1, 1), NewColor(0, 0), NewColor(0, 1) }
            ).SetName("RotateTexture90.Clockwise.TwoByTwo");

            yield return new TestCaseData(
                4,
                1,
                true,
                new[] { NewColor(3, 0), NewColor(2, 0), NewColor(1, 0), NewColor(0, 0) }
            ).SetName("RotateTexture90.Clockwise.FourByOne");

            yield return new TestCaseData(
                1,
                4,
                true,
                new[] { NewColor(0, 0), NewColor(0, 1), NewColor(0, 2), NewColor(0, 3) }
            ).SetName("RotateTexture90.Clockwise.OneByFour");
        }

        private static Color32[] BuildSourcePixels(int width, int height)
        {
            Color32[] pixels = new Color32[width * height];
            int index = 0;
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    pixels[index] = NewColor(x, y);
                    ++index;
                }
            }
            return pixels;
        }

        private static Color32 NewColor(int x, int y)
        {
            return new Color32((byte)(8 * x + 1), (byte)(8 * y + 2), 7, 255);
        }

        private static IEnumerable<TestCaseData> OutsideRectCases()
        {
            yield return new TestCaseData(new Rect(-1, 0, 2, 2)).SetName(
                "ExtractSpriteRect.OutsideRect.NegativeOrigin"
            );
            yield return new TestCaseData(new Rect(-4, -4, 8, 8)).SetName(
                "ExtractSpriteRect.OutsideRect.BeyondTexture"
            );
        }

        [Test]
        [TestCaseSource(nameof(RotationCases))]
        public void RotateTexture90ProducesExpectedPixelGrid(
            int width,
            int height,
            bool clockwise,
            Color32[] expected
        )
        {
            Texture2D source = CreateTexture(width, height);
            Texture2D rotated = Track(source.RotateTexture90(clockwise));
            Assert.IsTrue(rotated != null);
            Assert.AreEqual(height, rotated.width);
            Assert.AreEqual(width, rotated.height);
            Assert.AreEqual(source.format, rotated.format);
            CollectionAssert.AreEqual(expected, rotated.GetPixels32());
            CollectionAssert.AreEqual(BuildSourcePixels(width, height), source.GetPixels32());
        }

        [Test]
        public void RotateTexture180ProducesExpectedPixelGrid()
        {
            const int width = 2;
            const int height = 3;
            Texture2D source = CreateTexture(width, height);
            Texture2D rotated = Track(source.RotateTexture180());
            Assert.AreEqual(width, rotated.width);
            Assert.AreEqual(height, rotated.height);
            Assert.AreEqual(source.format, rotated.format);
            Color32[] original = source.GetPixels32();
            Color32[] flipped = rotated.GetPixels32();
            Assert.AreEqual(original.Length, flipped.Length);
            for (int index = 0; index < original.Length; ++index)
            {
                Assert.AreEqual(
                    original[original.Length - 1 - index],
                    flipped[index],
                    $"Pixel {index} did not match the reversed source."
                );
            }
            CollectionAssert.AreEqual(BuildSourcePixels(width, height), source.GetPixels32());
        }

        [Test]
        public void RotateTexture180TwiceReturnsOriginalPixels()
        {
            Texture2D source = CreateTexture(3, 5);
            Texture2D once = Track(source.RotateTexture180());
            Texture2D twice = Track(once.RotateTexture180());
            CollectionAssert.AreEqual(source.GetPixels32(), twice.GetPixels32());
        }

        [Test]
        public void RotatingQuarterTurnsComposesToHalfTurn()
        {
            Texture2D source = CreateTexture(2, 4);
            Texture2D clockwiseTwice = Track(
                Track(source.RotateTexture90(true)).RotateTexture90(true)
            );
            Texture2D halfTurn = Track(source.RotateTexture180());
            CollectionAssert.AreEqual(halfTurn.GetPixels32(), clockwiseTwice.GetPixels32());
        }

        [Test]
        public void RotateTexture90ReturnsNullForNullTexture()
        {
            Assert.IsTrue(((Texture2D)null).RotateTexture90(true) == null);
        }

        [Test]
        public void RotateTexture180ReturnsNullForNullTexture()
        {
            Assert.IsTrue(((Texture2D)null).RotateTexture180() == null);
        }

        [Test]
        public void ExtractSpriteRectReturnsSpritePixels()
        {
            Texture2D source = CreateTexture(4, 4);
            Rect region = new Rect(1, 2, 2, 2);
            Sprite sprite = Track(Sprite.Create(source, region, new Vector2(0.5f, 0.5f)));
            Texture2D extracted = Track(sprite.ExtractSpriteRect());
            Assert.IsTrue(extracted != null);
            Assert.AreEqual(2, extracted.width);
            Assert.AreEqual(2, extracted.height);
            Assert.AreEqual(source.format, extracted.format);
            Color32[] allPixels = source.GetPixels32();
            Color32[] expectedRegion = new Color32[4];
            int index = 0;
            for (int y = 2; y < 4; ++y)
            {
                for (int x = 1; x < 3; ++x)
                {
                    expectedRegion[index] = allPixels[y * source.width + x];
                    ++index;
                }
            }
            CollectionAssert.AreEqual(expectedRegion, extracted.GetPixels32());
        }

        [Test]
        public void ReadableCompressedTextureCanBeRotatedAndExtracted()
        {
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.DXT1))
            {
                Assert.Ignore("DXT1 is unavailable on this graphics device.");
            }

            Texture2D source = Track(new Texture2D(8, 8, TextureFormat.RGBA32, false));
            Color32[] pixels = new Color32[64];
            for (int i = 0; i < pixels.Length; ++i)
            {
                int x = i % 8;
                int y = i / 8;
                if (x < 4 && y < 4)
                {
                    pixels[i] = new Color32(255, 0, 0, 255);
                }
                else if (x < 4)
                {
                    pixels[i] = new Color32(0, 255, 0, 255);
                }
                else if (y < 4)
                {
                    pixels[i] = new Color32(0, 0, 255, 255);
                }
                else
                {
                    pixels[i] = new Color32(255, 255, 255, 255);
                }
            }
            source.SetPixels32(pixels);
            source.Apply();
            source.Compress(false);
            if (source.format == TextureFormat.RGBA32)
            {
                Assert.Ignore("This graphics device did not compress the source texture.");
            }

            Texture2D quarterTurn = Track(source.RotateTexture90(true));
            Texture2D halfTurn = Track(source.RotateTexture180());
            Sprite sprite = Track(
                Sprite.Create(source, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f))
            );
            Texture2D extracted = Track(sprite.ExtractSpriteRect());

            Assert.IsTrue(quarterTurn != null);
            Assert.IsTrue(halfTurn != null);
            Assert.IsTrue(extracted != null);
            Assert.AreEqual(TextureFormat.RGBA32, quarterTurn.format);
            Assert.AreEqual(TextureFormat.RGBA32, halfTurn.format);
            Assert.AreEqual(TextureFormat.RGBA32, extracted.format);
            Color32[] decoded = source.GetPixels32();
            Color32[] quarterPixels = quarterTurn.GetPixels32();
            Color32[] halfPixels = halfTurn.GetPixels32();
            Color32[] extractedPixels = extracted.GetPixels32();
            Assert.AreEqual(decoded[7], quarterPixels[0]);
            Assert.AreEqual(decoded[63], halfPixels[0]);
            Assert.AreEqual(decoded[0], extractedPixels[0]);
            Assert.AreEqual(decoded[27], extractedPixels[15]);
        }

        [Test]
        public void ExtractSpriteRectReturnsNullForNullSprite()
        {
            Assert.IsTrue(((Sprite)null).ExtractSpriteRect() == null);
        }

        [TestCaseSource(nameof(OutsideRectCases))]
        public void ExtractSpriteRectNeverThrowsForRectOutsideTheTexture(Rect outsideRect)
        {
            Texture2D source = CreateTexture(4, 4);
            /*
                2022.3 players clamp an out-of-bounds rect while newer editors preserve it, so the
                fail-soft outcome differs by host: refuse with a logged error, or extract a clamped
                region. The contract is only that a public API never throws.
            */
            LogAssert.ignoreFailingMessages = true;
            try
            {
                Sprite sprite = Track(Sprite.Create(source, outsideRect, new Vector2(0.5f, 0.5f)));
                Texture2D extracted = sprite.ExtractSpriteRect();
                if (extracted == null)
                {
                    return;
                }

                Assert.Greater(extracted.width, 0);
                Assert.Greater(extracted.height, 0);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test]
        public void ExtractSpriteRectExpandsFractionalRectToWholePixels()
        {
            const int size = 5;
            Texture2D source = CreateTexture(size, size);
            Sprite sprite = Track(
                Sprite.Create(source, new Rect(1.5f, 1.5f, 3.5f, 3.5f), new Vector2(0.5f, 0.5f))
            );
            Texture2D extracted = Track(sprite.ExtractSpriteRect());
            Assert.IsTrue(extracted != null);
            Assert.AreEqual(4, extracted.width);
            Assert.AreEqual(4, extracted.height);
            Color32[] allPixels = source.GetPixels32();
            Color32[] expectedRegion = new Color32[16];
            int index = 0;
            for (int y = 1; y < size; ++y)
            {
                for (int x = 1; x < size; ++x)
                {
                    expectedRegion[index] = allPixels[y * size + x];
                    ++index;
                }
            }
            CollectionAssert.AreEqual(expectedRegion, extracted.GetPixels32());
        }

        [Test]
        public void ExtractSpriteRectAcceptsRectTouchingFarEdge()
        {
            Texture2D source = CreateTexture(4, 4);
            Sprite sprite = Track(
                Sprite.Create(source, new Rect(2, 2, 2, 2), new Vector2(0.5f, 0.5f))
            );
            Texture2D extracted = Track(sprite.ExtractSpriteRect());
            Assert.IsTrue(extracted != null);
            Color32[] allPixels = source.GetPixels32();
            Color32[] expectedRegion = new Color32[4];
            int index = 0;
            for (int y = 2; y < 4; ++y)
            {
                for (int x = 2; x < 4; ++x)
                {
                    expectedRegion[index] = allPixels[y * source.width + x];
                    ++index;
                }
            }
            CollectionAssert.AreEqual(expectedRegion, extracted.GetPixels32());
        }

        private Texture2D CreateTexture(int width, int height)
        {
            Color32[] pixels = BuildSourcePixels(width, height);
            Texture2D texture = Track(new Texture2D(width, height, TextureFormat.RGBA32, false));
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }
    }
}
