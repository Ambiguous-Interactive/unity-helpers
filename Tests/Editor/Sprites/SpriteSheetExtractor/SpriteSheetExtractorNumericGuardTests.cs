// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Sprites
{
#if UNITY_EDITOR
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>
    /// Verifies sprite detection thresholds and grid dimensions with in-memory textures.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SpriteSheetExtractorNumericGuardTests : CommonTestBase
    {
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void AlphaDetectionRejectsNonfiniteThresholds(float threshold)
        {
            const int size = 32;
            Color32[] pixels = new Color32[size * size];
            for (int y = 4; y < 12; ++y)
            {
                for (int x = 4; x < 12; ++x)
                {
                    pixels[y * size + x] = new Color32(255, 255, 255, 255);
                }
            }

            Assert.IsFalse(
                SpriteSheetExtractor.DetectOptimalGridFromTransparency(
                    pixels,
                    size,
                    size,
                    threshold,
                    out int width,
                    out int height
                )
            );
            Assert.AreEqual(0, width);
            Assert.AreEqual(0, height);
            Assert.AreEqual(
                (0, 0),
                SpriteSheetExtractor.DetectCellSizeFromOpaqueRegions(pixels, size, size, threshold)
            );
            Assert.IsFalse(
                SpriteSheetExtractor.VerifyGridDoesNotCutSprites(
                    pixels,
                    size,
                    size,
                    16,
                    16,
                    threshold
                )
            );
            List<Rect> bounds = new() { new Rect(1f, 1f, 2f, 2f) };
            SpriteSheetExtractor.DetectSpriteBoundsByAlpha(pixels, size, size, threshold, bounds);
            Assert.IsEmpty(bounds);
        }

        [TestCase(5, 2, false, 0)]
        [TestCase(2, 5, true, 0)]
        [TestCase(4, 2, false, 8)]
        [TestCase(2, 4, true, 8)]
        [TestCase(3, 2, true, 6)]
        [TestCase(0, 2, false, 2)]
        public void ManualGridRequiresAtLeastOnePixelPerCell(
            int columns,
            int rows,
            bool perSheet,
            int expectedCount
        )
        {
            SpriteSheetExtractor window = CreateScriptableObject<SpriteSheetExtractor>();
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            window._gridColumns = perSheet ? 2 : columns;
            window._gridRows = perSheet ? 2 : rows;
            SpriteSheetExtractor.SpriteSheetEntry entry = new()
            {
                _texture = Track(new Texture2D(4, 4, TextureFormat.RGBA32, false)),
                _useGlobalSettings = !perSheet,
                _gridColumnsOverride = perSheet ? columns : 2,
                _gridRowsOverride = perSheet ? rows : 2,
            };

            window.RepopulateSpritesForEntry(entry);

            Assert.That(entry._sprites, Has.Count.EqualTo(expectedCount));
            foreach (SpriteSheetExtractor.SpriteEntryData sprite in entry._sprites)
            {
                Assert.That(sprite._rect.width, Is.Positive);
                Assert.That(sprite._rect.height, Is.Positive);
            }
        }

        [TestCase(96, 16, 6, 16)]
        [TestCase(95, 16, 5, 19)]
        [TestCase(94, 16, 5, 18)]
        [TestCase(15, 16, 1, 15)]
        [TestCase(16, 0, 0, 0)]
        public void DetectedGridUsesWholeCells(
            int length,
            int detectedSize,
            int expectedCount,
            int expectedSize
        )
        {
            int size = SpriteSheetExtractor.FitDetectedCellSize(
                length,
                detectedSize,
                out int count
            );
            Assert.That(count, Is.EqualTo(expectedCount));
            Assert.That(size, Is.EqualTo(expectedSize));
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        public void EmptyGridOverlayMatchesCropsAfterPopulation(bool perSheet, bool padded)
        {
            SpriteSheetExtractor window = CreateScriptableObject<SpriteSheetExtractor>();
            window._extractionMode = padded
                ? SpriteSheetExtractor.ExtractionMode.PaddedGrid
                : SpriteSheetExtractor.ExtractionMode.GridBased;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            window._gridColumns = 2;
            window._gridRows = 2;
            window._paddingLeft = perSheet ? 0 : 2;
            window._paddingRight = perSheet ? 0 : 4;
            window._paddingTop = perSheet ? 0 : 5;
            window._paddingBottom = perSheet ? 0 : 3;
            SpriteSheetExtractor.SpriteSheetEntry entry = new()
            {
                _texture = Track(new Texture2D(64, 64, TextureFormat.RGBA32, false)),
                _useGlobalSettings = !perSheet,
                _paddingLeftOverride = 2,
                _paddingRightOverride = 4,
                _paddingTopOverride = 5,
                _paddingBottomOverride = 3,
            };

            RectInt cell = window.GetGridOverlayCell(entry, 32, 32);

            Assert.That(
                cell,
                Is.EqualTo(padded ? new RectInt(2, 3, 26, 24) : new RectInt(0, 0, 32, 32))
            );
            window.RepopulateSpritesForEntry(entry);
            Assert.That(entry._sprites, Has.Count.EqualTo(4));
            for (int i = 0; i < entry._sprites.Count; ++i)
            {
                int x = i % 2 * 32 + cell.x;
                int y = (1 - i / 2) * 32 + cell.y;
                Assert.That(
                    entry._sprites[i]._rect,
                    Is.EqualTo(new Rect(x, y, cell.width, cell.height))
                );
            }
        }

        [TestCase(int.MaxValue, 0, 0)]
        [TestCase(0, int.MaxValue, 0)]
        [TestCase(1, 1, 4)]
        public void PaddedGridRequiresRoomAfterBothEdges(
            int horizontal,
            int vertical,
            int expectedCount
        )
        {
            SpriteSheetExtractor window = CreateScriptableObject<SpriteSheetExtractor>();
            window._extractionMode = SpriteSheetExtractor.ExtractionMode.PaddedGrid;
            window._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            window._gridColumns = 2;
            window._gridRows = 2;
            SpriteSheetExtractor.SpriteSheetEntry entry = new()
            {
                _texture = Track(new Texture2D(6, 6, TextureFormat.RGBA32, false)),
            };

            SerializedObject settings = window._serializedObject;
            settings.Update();
            settings.FindProperty(nameof(SpriteSheetExtractor._paddingLeft)).intValue = horizontal;
            settings.FindProperty(nameof(SpriteSheetExtractor._paddingRight)).intValue = horizontal;
            settings.FindProperty(nameof(SpriteSheetExtractor._paddingTop)).intValue = vertical;
            settings.FindProperty(nameof(SpriteSheetExtractor._paddingBottom)).intValue = vertical;
            try
            {
                window.ApplySettings();
                Assert.AreEqual(horizontal, window._paddingLeft);
                Assert.AreEqual(vertical, window._paddingTop);
                if (expectedCount == 0)
                {
                    Assert.That(
                        window.GetGridOverlayCell(entry, 3, 3),
                        Is.EqualTo(default(RectInt))
                    );
                    ExpectError(LogType.Warning, "Padding values result in invalid sprite size");
                }
                window.RepopulateSpritesForEntry(entry);
            }
            finally
            {
                Undo.ClearUndo(window);
            }

            Assert.That(entry._sprites, Has.Count.EqualTo(expectedCount));
            foreach (SpriteSheetExtractor.SpriteEntryData sprite in entry._sprites)
            {
                Assert.AreEqual(1f, sprite._rect.width);
                Assert.AreEqual(1f, sprite._rect.height);
            }
        }
    }
#endif
}
