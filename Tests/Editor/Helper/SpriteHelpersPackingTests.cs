// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    public sealed class SpriteHelpersPackingTests : CommonTestBase
    {
        /* Verified on Unity 6000.6.7f1; public getter assertions detect layout drift. */
        private const string RenderDataSettingsPath = "m_RD.settingsRaw";
        private const int PackingFlagsMask = 63;
        private const int PackedFlag = 1;
        private const int PackingModeShift = 1;
        private const int PackingRotationShift = 2;
        private const int SpriteWidth = 4;
        private const int SpriteHeight = 6;

        private static Sprite CreateSpriteFromTexture(Texture2D texture)
        {
            return Sprite.Create(texture, new Rect(0, 0, SpriteWidth, SpriteHeight), Vector2.zero);
        }

        private static Color32[] CreatePattern()
        {
            Color32[] pixels = new Color32[SpriteWidth * SpriteHeight];
            for (int index = 0; index < pixels.Length; ++index)
            {
                pixels[index] = new Color32((byte)index, (byte)(index + 1), (byte)(index + 2), 255);
            }
            return pixels;
        }

        private static Color32[] Pack(Color32[] original, SpritePackingRotation rotation)
        {
            Color32[] packed = new Color32[original.Length];
            for (int y = 0; y < SpriteHeight; ++y)
            {
                for (int x = 0; x < SpriteWidth; ++x)
                {
                    int sourceX = x;
                    int sourceY = y;
                    if (
                        rotation == SpritePackingRotation.FlipHorizontal
                        || rotation == SpritePackingRotation.Rotate180
                    )
                    {
                        sourceX = SpriteWidth - 1 - x;
                    }
                    if (
                        rotation == SpritePackingRotation.FlipVertical
                        || rotation == SpritePackingRotation.Rotate180
                    )
                    {
                        sourceY = SpriteHeight - 1 - y;
                    }
                    packed[y * SpriteWidth + x] = original[sourceY * SpriteWidth + sourceX];
                }
            }
            return packed;
        }

        private static void ApplyPackingMetadata(
            Sprite sprite,
            SpritePackingMode mode,
            SpritePackingRotation rotation
        )
        {
            using (SerializedObject serialized = new(sprite))
            {
                SerializedProperty settings = serialized.FindProperty(RenderDataSettingsPath);
                Assert.That(
                    settings,
                    Is.Not.Null,
                    "The native Sprite settings must remain observable."
                );
                settings.intValue =
                    (settings.intValue & ~PackingFlagsMask)
                    | PackedFlag
                    | ((int)mode << PackingModeShift)
                    | ((int)rotation << PackingRotationShift);
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            Assert.IsTrue(sprite.packed);
            Assert.That(sprite.packingMode, Is.EqualTo(mode));
            Assert.That(sprite.packingRotation, Is.EqualTo(rotation));
        }

        [Test]
        public void AnyNativePackedMetadataIsRefused()
        {
            Sprite sprite = CreateSprite(SpritePackingMode.Rectangle, SpritePackingRotation.Any);
            LogAssert.Expect(
                LogType.Error,
                new Regex("ExtractSpriteRect cannot determine the packed sprite's Any rotation")
            );
            Texture2D extracted = Track(sprite.ExtractSpriteRect());
            Assert.IsTrue(extracted == null);
        }

        [Test]
        public void TightNativePackedMetadataIsRefusedBeforeReadingTextureRect()
        {
            Sprite sprite = CreateSprite(SpritePackingMode.Tight, SpritePackingRotation.None);
            LogAssert.Expect(
                LogType.Error,
                new Regex("ExtractSpriteRect requires a rectangular packed sprite")
            );
            Texture2D extracted = Track(sprite.ExtractSpriteRect());
            Assert.IsTrue(extracted == null);
        }

        [Test]
        public void UnrotatedRectangularNativePackedMetadataPreservesPixels()
        {
            Sprite sprite = CreateSprite(SpritePackingMode.Rectangle, SpritePackingRotation.None);
            Texture2D extracted = Track(sprite.ExtractSpriteRect());
            Assert.IsTrue(extracted != null);
            Assert.That(extracted.width, Is.EqualTo(SpriteWidth));
            Assert.That(extracted.height, Is.EqualTo(SpriteHeight));
            CollectionAssert.AreEqual(sprite.texture.GetPixels32(), extracted.GetPixels32());
        }

        [TestCase(
            SpritePackingRotation.FlipHorizontal,
            TestName = "Extraction.HorizontalFlip.IsUndone"
        )]
        [TestCase(
            SpritePackingRotation.FlipVertical,
            TestName = "Extraction.VerticalFlip.IsUndone"
        )]
        [TestCase(SpritePackingRotation.Rotate180, TestName = "Extraction.HalfTurn.IsUndone")]
        public void PackedRotationIsUndone(SpritePackingRotation rotation)
        {
            Color32[] original = CreatePattern();
            Sprite sprite = CreatePackedSprite(rotation, original);
            Texture2D extracted = Track(sprite.ExtractSpriteRect());
            Assert.IsTrue(extracted != null);
            Assert.That(extracted.width, Is.EqualTo(SpriteWidth));
            Assert.That(extracted.height, Is.EqualTo(SpriteHeight));
            CollectionAssert.AreEqual(original, extracted.GetPixels32());
        }

        private Sprite CreatePackedSprite(SpritePackingRotation rotation, Color32[] original)
        {
            Texture2D texture = Track(
                new Texture2D(SpriteWidth, SpriteHeight, TextureFormat.RGBA32, false)
            );
            texture.SetPixels32(Pack(original, rotation));
            texture.Apply();
            Sprite sprite = Track(CreateSpriteFromTexture(texture));
            ApplyPackingMetadata(sprite, SpritePackingMode.Rectangle, rotation);
            return sprite;
        }

        private Sprite CreateSprite(SpritePackingMode mode, SpritePackingRotation rotation)
        {
            Texture2D texture = Track(
                new Texture2D(SpriteWidth, SpriteHeight, TextureFormat.RGBA32, false)
            );
            texture.SetPixels32(CreatePattern());
            texture.Apply();
            Sprite sprite = Track(CreateSpriteFromTexture(texture));
            ApplyPackingMetadata(sprite, mode, rotation);
            return sprite;
        }
    }
}
