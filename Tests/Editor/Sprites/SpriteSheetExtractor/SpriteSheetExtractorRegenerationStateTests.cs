// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools.Constraints;
    using Is = NUnit.Framework.Is;
    using UnityIs = UnityEngine.TestTools.Constraints.Is;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.EditorFramework;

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

        [TestCase(false, TestName = "PreviewLimit.FullRefresh")]
        [TestCase(true, TestName = "PreviewLimit.PreviewSizeChange")]
        public void RefreshKeepsTheFiftyMostRecentSheetsWithPreviews(bool resize)
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: true);
            SpriteSheetExtractor.SpriteSheetEntry oldest = extractor._discoveredSheets[0];
            for (int index = 1; index < 54; ++index)
            {
                extractor._discoveredSheets.Add(
                    new SpriteSheetExtractor.SpriteSheetEntry
                    {
                        _texture = oldest._texture,
                        _assetPath = MissingAssetPath,
                        _lastAccessTime = index,
                    }
                );
            }

            void AssertPreviews(float spriteWidth, int thumbnailWidth)
            {
                for (int index = 0; index < extractor._discoveredSheets.Count; ++index)
                {
                    SpriteSheetExtractor.SpriteSheetEntry sheet = extractor._discoveredSheets[
                        index
                    ];
                    Assert.That(sheet._sprites, Has.Count.EqualTo(1));
                    Assert.That(sheet._sprites[0]._rect.width, Is.EqualTo(spriteWidth));
                    Texture2D preview = sheet._sprites[0]._previewTexture;
                    Assert.That(preview != null, Is.EqualTo(4 <= index));
                    if (preview != null)
                    {
                        Assert.That(preview.width, Is.EqualTo(thumbnailWidth));
                    }
                }
            }

            extractor.RegenerateAllPreviewTextures();
            AssertPreviews(8f, 32);
            extractor._paddingLeft = 1;
            extractor._paddingTop = 1;
            extractor._serializedObject.Update();
            extractor
                ._serializedObject.FindProperty(nameof(SpriteSheetExtractor._extractionMode))
                .intValue = (int)SpriteSheetExtractor.ExtractionMode.PaddedGrid;
            try
            {
                extractor.ApplySettings();
            }
            finally
            {
                Undo.ClearUndo(extractor);
            }

            if (resize)
            {
                extractor.CheckAndEvictLRUCache();
                extractor._previewSizeMode = SpriteSheetExtractor.PreviewSizeMode.Size24;
                extractor.RegeneratePreviewTexturesOnly();
            }

            AssertPreviews(7f, resize ? 24 : 32);

            SpriteSheetExtractor.SpriteEntryData original = oldest._sprites[0];
            original._isSelected = false;
            original._usePivotOverride = true;
            Texture2D nextToDrop = extractor._discoveredSheets[4]._sprites[0]._previewTexture;
            extractor.ShowSheetPreviews(oldest);
            Assert.IsTrue(nextToDrop == null);
            Assert.IsTrue(original._previewTexture != null);
            Assert.That(oldest._sprites[0], Is.SameAs(original));
            Assert.IsFalse(original._isSelected);
            Assert.IsTrue(original._usePivotOverride);
        }

        [Test]
        public void RepaintingALaterSheetDuringAGlobalEditKeepsItsThumbnails()
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: true);
            Texture2D wider = Track(new Texture2D(16, 8, TextureFormat.RGBA32, false));
            wider.Apply();
            SpriteSheetExtractor.SpriteSheetEntry second = new()
            {
                _texture = wider,
                _assetPath = MissingAssetPath,
            };
            extractor._discoveredSheets.Add(second);
            extractor.RegenerateAllPreviewTextures();
            Assert.IsTrue(second._sprites[0]._previewTexture != null);
            extractor._paddingLeft = 8;
            extractor._serializedObject.Update();
            extractor
                ._serializedObject.FindProperty(nameof(SpriteSheetExtractor._extractionMode))
                .intValue = (int)SpriteSheetExtractor.ExtractionMode.PaddedGrid;

            bool painted = false;
            try
            {
                RunWithSink(
                    () =>
                    {
                        // Invalid padding on the smaller sheet prompts a repaint during the edit.
                        Assert.IsFalse(
                            TestIMGUIExecutor
                                .Run(() =>
                                {
                                    if (Event.current.type == EventType.Repaint)
                                    {
                                        extractor.DrawSpriteBoundsOverlay(
                                            new Rect(0f, 0f, 16f, 8f),
                                            16,
                                            8,
                                            1f,
                                            second
                                        );
                                        painted = true;
                                    }
                                })
                                .MoveNext()
                        );
                    },
                    extractor.ApplySettings
                );
            }
            finally
            {
                Undo.ClearUndo(extractor);
            }

            Assert.IsTrue(painted, "The warning must trigger the nested repaint.");
            Assert.That(second._sprites, Has.Count.EqualTo(1));
            Assert.That(second._sprites[0]._rect, Is.EqualTo(new Rect(8f, 0f, 8f, 8f)));
            Assert.IsFalse(extractor.IsEntryStale(second));
            Assert.IsTrue(
                second._sprites[0]._previewTexture != null,
                "The later sheet needs its new thumbnail."
            );
        }

        [Test]
        public void RepaintDuringRebuildDoesNotKeepAnIncompleteSortedList()
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: true);
            SpriteSheetExtractor.SpriteSheetEntry sheet = extractor._discoveredSheets[0];
            Assert.That(extractor.GetSortedSprites(sheet), Has.Count.EqualTo(1));
            extractor._extractionMode = SpriteSheetExtractor.ExtractionMode.PaddedGrid;
            extractor._paddingLeft = sheet._texture.width;
            extractor._gridColumns = 2;
            int duringRepaint = -1;
            RunWithSink(
                () =>
                {
                    // Invalid padding warns between clearing the sheet and filling the new grid.
                    Assert.IsFalse(
                        TestIMGUIExecutor
                            .Run(() =>
                            {
                                if (Event.current.type == EventType.Repaint)
                                {
                                    duringRepaint = extractor.GetSortedSprites(sheet).Count;
                                }
                            })
                            .MoveNext()
                    );
                    extractor._paddingLeft = 0;
                    extractor.PopulateSpritesFromGrid(sheet, sheet._texture, sheet._sprites);
                },
                () => extractor.RepopulateSpritesForEntry(sheet)
            );

            Assert.That(duringRepaint, Is.Zero);
            Assert.That(extractor.GetSortedSprites(sheet), Has.Count.EqualTo(2));
            Assert.That(extractor.GetSortedSprites(sheet)[0]._rect.width, Is.EqualTo(4f));
        }

        [Test]
        public void AlternatingExpandedSheetsKeepTheirSortedListsUntilTheSortChanges()
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: true);
            SpriteSheetExtractor.SpriteSheetEntry left = extractor._discoveredSheets[0];
            SpriteSheetExtractor.SpriteSheetEntry right = new()
            {
                _texture = left._texture,
                _assetPath = MissingAssetPath,
                _isExpanded = true,
            };
            left._isExpanded = true;
            extractor._discoveredSheets.Add(right);
            extractor._gridColumns = 2;
            extractor._sortMode = SpriteSheetExtractor.SortMode.ByName;
            extractor._serializedObject.Update();
            extractor.RegenerateAllPreviewTextures();

            List<SpriteSheetExtractor.SpriteEntryData> first = extractor.GetSortedSprites(left);
            using List<SpriteSheetExtractor.SpriteEntryData>.Enumerator reader =
                first.GetEnumerator();
            List<SpriteSheetExtractor.SpriteEntryData> second = extractor.GetSortedSprites(right);
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(extractor.GetSortedSprites(left), Is.SameAs(first));
            Assert.IsTrue(reader.MoveNext());
            Assert.That(first[0], Is.SameAs(left._sprites[0]));
            extractor
                ._serializedObject.FindProperty(nameof(SpriteSheetExtractor._sortMode))
                .intValue = (int)SpriteSheetExtractor.SortMode.Reversed;
            Assert.That(extractor.GetSortedSprites(left)[0], Is.SameAs(left._sprites[1]));
            Assert.That(extractor.GetSortedSprites(right)[0], Is.SameAs(right._sprites[1]));
        }

        [Test]
        public void ReadingUnchangedSortedSheetsAllocatesNothing()
        {
            SpriteSheetExtractor extractor = CreateExtractor(readable: true);
            SpriteSheetExtractor.SpriteSheetEntry left = extractor._discoveredSheets[0];
            SpriteSheetExtractor.SpriteSheetEntry right = new()
            {
                _texture = left._texture,
                _assetPath = MissingAssetPath,
            };
            extractor._discoveredSheets.Add(right);
            extractor._gridColumns = 4;
            extractor._sortMode = SpriteSheetExtractor.SortMode.ByName;
            extractor._serializedObject.Update();
            extractor.RegenerateAllPreviewTextures();
            Assert.That(extractor.GetSortedSprites(left), Has.Count.EqualTo(4));
            Assert.That(extractor.GetSortedSprites(right), Has.Count.EqualTo(4));
            AllocationProbe.IgnoreWhenUnmeasurable();
            Assert.That(
                () =>
                {
                    for (int index = 0; index < AllocationProbe.Iterations; ++index)
                    {
                        extractor.GetSortedSprites(left);
                        extractor.GetSortedSprites(right);
                    }
                },
                UnityIs.Not.AllocatingGCMemory()
            );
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
