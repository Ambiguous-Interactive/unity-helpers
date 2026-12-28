// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SpriteSheetExtractorRegenerationStateTests : CommonTestBase
    {
        private const string MissingAssetPath =
            "Assets/SpriteSheetExtractorRegenerationStateTests-missing.png";

        private static void Regenerate(SpriteSheetExtractor extractor, string regeneration)
        {
            switch (regeneration)
            {
                case nameof(SpriteSheetExtractor.RegenerateAllPreviewTextures):
                    extractor.RegenerateAllPreviewTextures();
                    break;
                case nameof(SpriteSheetExtractor.RegeneratePreviewTexturesOnly):
                    extractor.RegeneratePreviewTexturesOnly();
                    break;
                default:
                    extractor.SchedulePreviewRegeneration(extractor._discoveredSheets[0]);
                    break;
            }
        }

        private static void AssertRecovers(
            SpriteSheetExtractor extractor,
            string regeneration,
            bool incoming
        )
        {
            extractor._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;

            Regenerate(extractor, regeneration);

            Assert.That(extractor._regenerationInProgress, Is.EqualTo(incoming));
            List<SpriteSheetExtractor.SpriteEntryData> sprites = extractor
                ._discoveredSheets[0]
                ._sprites;
            Assert.That(sprites, Has.Count.EqualTo(1));
            Assert.That(sprites[0]._previewTexture == null, Is.False);
        }

        private static void RunWithSink(Action onFirstWarning, Action run)
        {
            IWallstopLogSink previous = WallstopStudiosLogger.Sink;
            WallstopStudiosLogger.Sink = new FirstWarningSink(onFirstWarning);
            try
            {
                run();
            }
            finally
            {
                WallstopStudiosLogger.Sink = previous;
            }
        }

        [Test]
        public void NestedRunKeepsTheOuterRunInProgress(
            [Values(
                nameof(SpriteSheetExtractor.RegenerateAllPreviewTextures),
                nameof(SpriteSheetExtractor.RegeneratePreviewTexturesOnly),
                nameof(SpriteSheetExtractor.SchedulePreviewRegeneration)
            )]
                string outer,
            [Values(
                nameof(SpriteSheetExtractor.RegenerateAllPreviewTextures),
                nameof(SpriteSheetExtractor.RegeneratePreviewTexturesOnly),
                nameof(SpriteSheetExtractor.SchedulePreviewRegeneration)
            )]
                string nested
        )
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: false);
            bool? duringOuterRun = null;

            RunWithSink(
                () =>
                {
                    Regenerate(extractor, nested);
                    duringOuterRun = extractor._regenerationInProgress;
                },
                () => Regenerate(extractor, outer)
            );

            Assert.That(duringOuterRun, Is.True);
            Assert.That(extractor._regenerationInProgress, Is.False);
        }

        [Test]
        public void SheetListChangeDuringARunRestoresTheEntryState([Values] bool incoming)
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: false);
            extractor._regenerationInProgress = incoming;

            RunWithSink(
                () => extractor._discoveredSheets.Add(null),
                () =>
                    Assert.Throws<InvalidOperationException>(
                        extractor.RegeneratePreviewTexturesOnly
                    )
            );

            Assert.That(extractor._regenerationInProgress, Is.EqualTo(incoming));
        }

        [Test]
        public void FailedFullRunRestoresTheEntryStateAndDestroysDetachedPreviews(
            [Values] bool incoming
        )
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: true);
            SpriteSheetExtractor.SpriteEntryData sprite = extractor._discoveredSheets[0]._sprites[
                0
            ];
            Texture2D preview = sprite._previewTexture;
            extractor._extractionMode = SpriteSheetExtractor.ExtractionMode.FromMetadata;
            extractor._regenerationInProgress = incoming;

            Assert.Throws<NullReferenceException>(extractor.RegenerateAllPreviewTextures);

            Assert.That(extractor._regenerationInProgress, Is.EqualTo(incoming));
            Assert.That(sprite._previewTexture == null, Is.True);
            Assert.That(preview == null, Is.True);
            AssertRecovers(
                extractor,
                nameof(SpriteSheetExtractor.RegenerateAllPreviewTextures),
                incoming
            );
        }

        [Test]
        public void FailedEntryRunRestoresTheEntryStateAndKeepsVisiblePreviews(
            [Values] bool incoming
        )
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: true);
            SpriteSheetExtractor.SpriteSheetEntry entry = extractor._discoveredSheets[0];
            List<SpriteSheetExtractor.SpriteEntryData> sprites = entry._sprites;
            Texture2D preview = sprites[0]._previewTexture;
            extractor._extractionMode = SpriteSheetExtractor.ExtractionMode.FromMetadata;
            extractor._regenerationInProgress = incoming;

            Assert.Throws<NullReferenceException>(() =>
                extractor.SchedulePreviewRegeneration(entry)
            );

            Assert.That(extractor._regenerationInProgress, Is.EqualTo(incoming));
            Assert.That(entry._sprites, Is.SameAs(sprites));
            Assert.That(sprites[0]._previewTexture, Is.SameAs(preview));
            Assert.That(preview == null, Is.False);
            AssertRecovers(
                extractor,
                nameof(SpriteSheetExtractor.SchedulePreviewRegeneration),
                incoming
            );
        }

        [Test]
        public void RebuildingAStaleSheetDestroysItsPreviews([Values] bool refreshFailed)
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: true);
            SpriteSheetExtractor.SpriteSheetEntry entry = extractor._discoveredSheets[0];
            extractor.SchedulePreviewRegeneration(entry);
            Texture2D preview = entry._sprites[0]._previewTexture;
            if (refreshFailed)
            {
                extractor._extractionMode = SpriteSheetExtractor.ExtractionMode.FromMetadata;
                Assert.Throws<NullReferenceException>(() =>
                    extractor.SchedulePreviewRegeneration(entry)
                );
                extractor._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            }
            Assert.That(preview == null, Is.False);

            extractor._gridColumns = 2;
            extractor.CheckAndRegenerateIfNeeded(entry);

            Assert.That(entry._sprites, Has.Count.EqualTo(2));
            Assert.That(preview == null, Is.True);
        }

        // The sheet has no importer: an unreadable one warns, and reading its metadata throws.
        private SpriteSheetExtractor CreateExtractor(bool readable)
        {
            SpriteSheetExtractor extractor = Track(
                ScriptableObject.CreateInstance<SpriteSheetExtractor>()
            );
            extractor._extractionMode = SpriteSheetExtractor.ExtractionMode.GridBased;
            extractor._gridSizeMode = SpriteSheetExtractor.GridSizeMode.Manual;
            extractor._gridColumns = 1;
            extractor._gridRows = 1;

            Texture2D sheet = Track(new Texture2D(8, 8, TextureFormat.RGBA32, false));
            sheet.Apply(updateMipmaps: false, makeNoLongerReadable: !readable);
            extractor._discoveredSheets = new List<SpriteSheetExtractor.SpriteSheetEntry>
            {
                new()
                {
                    _assetPath = MissingAssetPath,
                    _texture = sheet,
                    _sprites = new List<SpriteSheetExtractor.SpriteEntryData>
                    {
                        new()
                        {
                            _rect = new Rect(0f, 0f, 8f, 8f),
                            _previewTexture = Track(new Texture2D(8, 8)),
                        },
                    },
                },
            };
            return extractor;
        }

        private sealed class FirstWarningSink : IWallstopLogSink
        {
            private Action _onFirstWarning;

            public FirstWarningSink(Action onFirstWarning)
            {
                _onFirstWarning = onFirstWarning;
            }

            public bool TryHandle(in WallstopLogRecord record)
            {
                Action onFirstWarning = _onFirstWarning;
                _onFirstWarning = null;
                onFirstWarning?.Invoke();
                return true;
            }
        }
    }
#endif
}
