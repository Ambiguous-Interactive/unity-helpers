// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Visuals
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Visuals;
    using WallstopStudios.UnityHelpers.Visuals.UIToolkit;
    using Object = UnityEngine.Object;

    /// <summary>Checks who owns the textures a LayeredImage composes, outside a panel.</summary>
    [TestFixture]
    [Category("Fast")]
    public sealed class LayeredImageDisposeTests : CommonTestBase
    {
        private const int FailingFrameWidth = 37;
        private const int FailingFrameHeight = 41;
        private const float OverflowingOffset = 60000f;

        private static int CountAlive(IEnumerable<Texture2D> textures)
        {
            int alive = 0;
            foreach (Texture2D texture in textures)
            {
                if (texture != null)
                {
                    ++alive;
                }
            }

            return alive;
        }

        private static void AssertSourcesAlive(Sprite[] sprites)
        {
            foreach (Sprite sprite in sprites)
            {
                Assert.IsTrue(sprite != null, "Dispose must keep the source sprites.");
                Assert.IsTrue(sprite.texture != null, "Dispose must keep the source textures.");
            }
        }

        [TestCase(1, 1)]
        [TestCase(1, 4)]
        [TestCase(50, 4)]
        public void DisposeDestroysEveryComposedTextureAndKeepsTheSources(
            int imageCount,
            int frameCount
        )
        {
            Sprite[] sprites = CreateSprites(frameCount);
            AnimatedSpriteLayer layer = new(sprites);
            List<LayeredImage> images = new();
            List<Texture2D> composed = new();
            for (int index = 0; index < imageCount; ++index)
            {
                LayeredImage image = CreateImage(layer);
                images.Add(image);
                composed.AddRange(Track(image));
            }

            Assert.AreEqual(imageCount * frameCount, CountAlive(composed));

            foreach (LayeredImage image in images)
            {
                image.Dispose();
            }

            Assert.AreEqual(imageCount * frameCount, composed.Count);
            Assert.AreEqual(0, CountAlive(composed));
            AssertSourcesAlive(sprites);
        }

        [Test]
        public void DisposeKeepsTheTexturesOfAnotherImageWithTheSameLayers()
        {
            Sprite[] sprites = CreateSprites(3);
            AnimatedSpriteLayer layer = new(sprites);
            LayeredImage disposed = CreateImage(layer);
            LayeredImage kept = CreateImage(layer);
            Texture2D[] disposedTextures = Track(disposed);
            Texture2D[] keptTextures = Track(kept);

            disposed.Dispose();

            Assert.AreEqual(0, CountAlive(disposedTextures));
            Assert.AreEqual(3, CountAlive(keptTextures));
            Assert.AreSame(keptTextures[0], kept.style.backgroundImage.value.texture);
        }

        [Test]
        public void SecondDisposeDoesNothing()
        {
            LayeredImage image = CreateImage(new AnimatedSpriteLayer(CreateSprites(2)));
            Texture2D[] composed = Track(image);
            image.Dispose();
            Texture2D callerTexture = Track(new Texture2D(2, 2));
            image.style.backgroundImage = callerTexture;

            Assert.DoesNotThrow(() => image.Dispose());

            Assert.AreEqual(0, CountAlive(composed));
            Assert.IsTrue(callerTexture != null);
            Assert.AreSame(callerTexture, image.style.backgroundImage.value.texture);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DisposedImageShowsNothingAndIgnoresPlayback(bool updatesSelf)
        {
            LayeredImage image = CreateImage(
                new AnimatedSpriteLayer(CreateSprites(3)),
                updatesSelf
            );
            float width = image.style.width.value.value;
            float height = image.style.height.value.value;
            Track(image);

            image.Dispose();

            Assert.IsTrue(image.style.backgroundImage.value.texture == null);
            Assert.AreEqual(width, image.style.width.value.value);
            Assert.AreEqual(height, image.style.height.value.value);
            foreach (float fps in new[] { 30f, 30f, 0f, -1f, float.NaN, 60f })
            {
                Assert.DoesNotThrow(() => image.Fps = fps);
                Assert.DoesNotThrow(() => image.Update());
                Assert.DoesNotThrow(() => image.Update(force: true));
                Assert.IsTrue(image._selfUpdateItem == null);
                Assert.IsTrue(image.style.backgroundImage.value.texture == null);
            }
        }

        [Test]
        public void DisposeKeepsABackgroundTheCallerAssigned()
        {
            LayeredImage image = CreateImage(new AnimatedSpriteLayer(CreateSprites(2)));
            Texture2D[] composed = Track(image);
            Texture2D callerTexture = Track(new Texture2D(2, 2));
            image.style.backgroundImage = callerTexture;

            image.Dispose();

            Assert.AreEqual(0, CountAlive(composed));
            Assert.IsTrue(callerTexture != null);
            Assert.AreSame(callerTexture, image.style.backgroundImage.value.texture);
        }

        [Test]
        public void DisposeHandlesAnImageWithoutFrames()
        {
            LayeredImage image = TrackDisposable(
                new LayeredImage(Array.Empty<AnimatedSpriteLayer>())
            );

            Assert.DoesNotThrow(() => image.Dispose());
            Assert.DoesNotThrow(() => image.Dispose());
        }

        [Test]
        public void DisposeHandlesFramesThatHaveNoTexture()
        {
            Sprite visible = CreateSprite(2, 2, Color.red);
            Sprite transparent = CreateSprite(2, 2, Color.clear);
            LayeredImage image = CreateImage(
                new AnimatedSpriteLayer(new[] { transparent, visible, transparent })
            );
            Texture2D[] composed = Track(image);
            Assert.AreEqual(1, CountAlive(composed));

            Assert.DoesNotThrow(() => image.Dispose());

            Assert.AreEqual(0, CountAlive(composed));
        }

        [Test]
        public void DisposeAcceptsATextureTheCallerAlreadyDestroyed()
        {
            LayeredImage image = CreateImage(new AnimatedSpriteLayer(CreateSprites(3)));
            Texture2D[] composed = Track(image);
            Object.DestroyImmediate(composed[1]); // UNH-SUPPRESS: early destruction is the subject

            Assert.DoesNotThrow(() => image.Dispose());

            Assert.AreEqual(0, CountAlive(composed));
        }

        [UnityTest]
        public IEnumerator DisposeOffTheMainThreadReleasesOnTheMainThread()
        {
            LayeredImage image = CreateImage(new AnimatedSpriteLayer(CreateSprites(3)));
            Texture2D[] composed = Track(image);

            Exception failure = Task.Run(() =>
                {
                    try
                    {
                        image.Dispose();
                        return null;
                    }
                    catch (Exception exception)
                    {
                        return exception;
                    }
                })
                .GetAwaiter()
                .GetResult();

            Assert.IsTrue(failure == null, $"Unexpected {failure}");
            Assert.AreEqual(3, CountAlive(composed));

            yield return WaitUntilDestroyed(composed[0]);

            Assert.AreEqual(0, CountAlive(composed));
            Assert.IsTrue(image.style.backgroundImage.value.texture == null);
            Assert.DoesNotThrow(() => image.Dispose());
        }

        [Test]
        public void FailedCompositionDestroysTheTexturesAlreadyMade()
        {
            Sprite[] sprites =
            {
                CreateSprite(FailingFrameWidth, FailingFrameHeight, Color.red),
                CreateSprite(FailingFrameWidth, FailingFrameHeight, Color.blue),
            };
            Sprite dot = CreateSprite(1, 1, Color.white);
            AnimatedSpriteLayer steady = new(sprites);
            AnimatedSpriteLayer distant = new(
                new[] { dot, dot },
                new[] { Vector2.zero, new Vector2(OverflowingOffset, OverflowingOffset) }
            );

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                CreateImage(new[] { steady, distant })
            );

            List<Texture2D> leaked = new();
            foreach (Texture2D texture in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (
                    texture.width == FailingFrameWidth
                    && texture.height == FailingFrameHeight
                    && texture != sprites[0].texture
                    && texture != sprites[1].texture
                )
                {
                    leaked.Add(Track(texture));
                }
            }

            Assert.AreEqual(
                0,
                leaked.Count,
                "The first frame's texture must not outlive a failure."
            );
            AssertSourcesAlive(sprites);
        }

        /// <remarks>Any other flag would keep the textures of a dropped image from UnloadUnusedAssets.</remarks>
        [Test]
        public void ComposedTexturesCanBeUnloadedByUnityWhenUnused()
        {
            LayeredImage image = CreateImage(new AnimatedSpriteLayer(CreateSprites(2)));

            foreach (Texture2D texture in Track(image))
            {
                Assert.AreEqual(HideFlags.None, texture.hideFlags);
            }
        }

        private Texture2D[] Track(LayeredImage image)
        {
            Texture2D[] composed = image._computed;
            foreach (Texture2D texture in composed)
            {
                if (texture != null)
                {
                    Track(texture);
                }
            }

            return composed;
        }

        private LayeredImage CreateImage(AnimatedSpriteLayer layer, bool updatesSelf = false)
        {
            return CreateImage(new[] { layer }, updatesSelf);
        }

        private LayeredImage CreateImage(AnimatedSpriteLayer[] layers, bool updatesSelf = false)
        {
            return TrackDisposable(
                new LayeredImage(layers, Color.clear, fps: 60f, updatesSelf: updatesSelf)
            );
        }

        private Sprite[] CreateSprites(int count)
        {
            Sprite[] sprites = new Sprite[count];
            for (int index = 0; index < count; ++index)
            {
                sprites[index] = CreateSprite(2, 2, Color.red);
            }

            return sprites;
        }

        private Sprite CreateSprite(int width, int height, Color color)
        {
            Texture2D texture = Track(
                new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
            );
            Color[] pixels = new Color[width * height];
            Array.Fill(pixels, color);
            texture.SetPixels(pixels);
            texture.Apply();
            return Track(
                Sprite.Create(
                    texture,
                    new Rect(0, 0, width, height),
                    Vector2.zero,
                    1f,
                    0,
                    SpriteMeshType.FullRect
                )
            );
        }
    }
}
