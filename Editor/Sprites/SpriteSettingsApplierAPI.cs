// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using WallstopStudios.UnityHelpers.Core.Extension;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Public API to apply SpriteSettings profiles to assets. Mirrors the window logic
    /// but can be called from tests and scripts without UI.
    /// </summary>
    public static class SpriteSettingsApplierAPI
    {
        /// <summary>Applies profiles to explicit asset paths and persists changed importers.</summary>
        /// <remarks>
        /// Cancellation retains completed changes. Reimport and asset-database side effects cannot
        /// be fully reversed by Unity Undo; a failure may leave earlier sprites changed.
        /// </remarks>
        public static bool TryApplyProfiles(
            IReadOnlyList<string> assetPaths,
            IReadOnlyList<SpriteSettings> profiles,
            out int changedCount,
            out bool canceled,
            out string error,
            Func<int, int, string, bool> cancelRequested = null,
            TextureImporterSettings buffer = null,
            Action beforeReimport = null
        )
        {
            if (assetPaths == null || profiles == null)
            {
                changedCount = 0;
                canceled = false;
                error = "Asset paths and profiles are required.";
                return false;
            }

            int localChangedCount = 0;
            bool localCanceled = false;
            string localError = null;
            int unsaved = 0;
            string firstSaveError = null;
            using PooledResource<List<TextureImporter>> changedLease =
                Buffers<TextureImporter>.List.Get(out List<TextureImporter> changed);
            try
            {
                List<PreparedProfile> prepared = PrepareProfiles(profiles);
                using (AssetDatabaseBatchHelper.BeginBatch(refreshOnDispose: false))
                {
                    for (int index = 0; index < assetPaths.Count; ++index)
                    {
                        string path = SanitizePath(assetPaths[index]);
                        if (
                            cancelRequested != null
                            && cancelRequested(index, assetPaths.Count, path)
                        )
                        {
                            localCanceled = true;
                            break;
                        }

                        if (
                            WillTextureSettingsChange(path, prepared, buffer)
                            && !ImportSettingsSave.CanSave(
                                AssetImporter.GetAtPath(path),
                                out string saveError
                            )
                        )
                        {
                            ++unsaved;
                            firstSaveError ??= saveError;
                            continue;
                        }

                        if (
                            TryUpdateTextureSettings(
                                path,
                                prepared,
                                out TextureImporter importer,
                                buffer
                            )
                            && importer != null
                        )
                        {
                            changed.Add(importer);
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                localError = $"Sprite settings apply failed: {exception.Message}";
            }

            try
            {
                beforeReimport?.Invoke();
            }
            catch (Exception exception)
            {
                localError ??= $"Sprite settings completion callback failed: {exception.Message}";
            }

            foreach (TextureImporter importer in changed)
            {
                if (
                    ImportSettingsSave.TrySave(
                        importer,
                        reimport: true,
                        settingsChanged: true,
                        out string saveError
                    )
                )
                {
                    ++localChangedCount;
                }
                else
                {
                    ++unsaved;
                    firstSaveError ??= saveError;
                }
            }

            if (0 < unsaved)
            {
                localError ??= ImportSettingsSave.DescribeFailures(firstSaveError, unsaved);
            }

            if (0 < changed.Count)
            {
                try
                {
                    AssetDatabase.Refresh();
                }
                catch (Exception exception)
                {
                    localError ??= $"Sprite settings save failed: {exception.Message}";
                }
            }

            changedCount = localChangedCount;
            canceled = localCanceled;
            error = localError;
            return localError == null;
        }

        /// <summary>Saves independent copies of profiles to a project asset.</summary>
        /// <param name="assetPath">A path under Assets ending in .asset whose parent folder exists.</param>
        /// <param name="profiles">Profiles to save.</param>
        /// <param name="overwriteExisting">Whether an existing profile collection may be replaced.</param>
        /// <param name="error">The failure reason, or null on success.</param>
        /// <returns>Whether the profiles were saved.</returns>
        /// <remarks>
        /// Asset file writes and reimports have limited Unity Undo support. An overwrite refuses a
        /// destination changed before comparison and preserves a staging asset changed before cleanup
        /// checks it. External writers can race with replacement or asset deletion.
        /// </remarks>
        public static bool TrySaveProfiles(
            string assetPath,
            IReadOnlyList<SpriteSettings> profiles,
            bool overwriteExisting,
            out string error
        )
        {
            try
            {
                return TrySaveProfilesCore(assetPath, profiles, overwriteExisting, out error);
            }
            catch (Exception exception)
            {
                error = $"Could not save profiles: {exception.Message}";
                return false;
            }
        }

        /// <summary>Loads independent profile copies from a project asset.</summary>
        /// <param name="assetPath">The project asset path to load.</param>
        /// <param name="profiles">The loaded copies, or null on failure.</param>
        /// <param name="error">The failure reason, or null on success.</param>
        /// <returns>Whether profiles were loaded.</returns>
        public static bool TryLoadProfiles(
            string assetPath,
            out List<SpriteSettings> profiles,
            out string error
        )
        {
            try
            {
                return TryLoadProfilesCore(assetPath, out profiles, out error);
            }
            catch (Exception exception)
            {
                error = $"Could not load profiles: {exception.Message}";
                profiles = null;
                return false;
            }
        }

        public static List<PreparedProfile> PrepareProfiles(List<SpriteSettings> profiles)
        {
            return PrepareProfiles((IReadOnlyList<SpriteSettings>)profiles);
        }

        public static List<PreparedProfile> PrepareProfiles(IReadOnlyList<SpriteSettings> profiles)
        {
            List<PreparedProfile> result = new(profiles?.Count ?? 0);
            if (profiles == null)
            {
                return result;
            }

            foreach (SpriteSettings s in profiles.AsValueEnumerableRequired())
            {
                if (s == null)
                {
                    continue;
                }

                string trimmedPattern = string.IsNullOrEmpty(s.matchPattern)
                    ? null
                    : s.matchPattern.Trim();
                PreparedProfile p = new()
                {
                    settings = s,
                    mode = s.matchBy,
                    nameLower = string.IsNullOrEmpty(s.name) ? null : s.name.ToLowerInvariant(),
                    patternLower = string.IsNullOrEmpty(trimmedPattern)
                        ? null
                        : trimmedPattern.ToLowerInvariant(),
                    extWithDot =
                        string.IsNullOrEmpty(trimmedPattern) ? null
                        : trimmedPattern.StartsWith(".", StringComparison.Ordinal) ? trimmedPattern
                        : "." + trimmedPattern,
                    priority = s.priority,
                };
                if (
                    s.matchBy == SpriteSettings.MatchMode.Regex
                    && !string.IsNullOrEmpty(trimmedPattern)
                )
                {
                    try
                    {
                        p.regex = new Regex(
                            trimmedPattern,
                            RegexOptions.IgnoreCase | RegexOptions.Compiled
                        );
                    }
                    catch
                    {
                        p.regex = null;
                    }
                }

                result.Add(p);
            }
            return result;
        }

        /// <summary>
        /// Finds the highest-priority profile matching the asset path.
        /// </summary>
        /// <param name="assetPath">The asset path to match. Returns null if null, empty, or whitespace-only.</param>
        /// <param name="prepared">Prepared profiles to search. Returns null if null/empty.</param>
        /// <returns>The matching settings, or null if no match or invalid input.</returns>
        public static SpriteSettings FindMatchingSettings(
            string assetPath,
            List<PreparedProfile> prepared
        )
        {
            assetPath = SanitizePath(assetPath);
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                return null;
            }

            if (prepared == null || prepared.Count == 0)
            {
                return null;
            }

            string fileName = Path.GetFileName(assetPath);
            string fileNameLower = fileName.ToLowerInvariant();
            string pathLower = assetPath.ToLowerInvariant();
            string ext = Path.GetExtension(assetPath);

            SpriteSettings best = null;
            int bestPriority = int.MinValue;
            foreach (PreparedProfile p in prepared)
            {
                bool matches = false;
                switch (p.mode)
                {
#pragma warning disable CS0618 // Type or member is obsolete

                    case SpriteSettings.MatchMode.None:
#pragma warning restore CS0618 // Type or member is obsolete

                        break;
                    case SpriteSettings.MatchMode.Any:
                        matches =
                            string.IsNullOrEmpty(p.nameLower)
                            || fileNameLower.Contains(p.nameLower);
                        break;
                    case SpriteSettings.MatchMode.NameContains:
                        matches =
                            !string.IsNullOrEmpty(p.patternLower)
                            && fileNameLower.Contains(p.patternLower);
                        break;
                    case SpriteSettings.MatchMode.PathContains:
                        matches =
                            !string.IsNullOrEmpty(p.patternLower)
                            && pathLower.Contains(p.patternLower);
                        break;
                    case SpriteSettings.MatchMode.Extension:
                        matches =
                            !string.IsNullOrWhiteSpace(p.extWithDot)
                            && string.Equals(ext, p.extWithDot, StringComparison.OrdinalIgnoreCase);
                        break;
                    case SpriteSettings.MatchMode.Regex:
                        matches = p.regex != null && p.regex.IsMatch(assetPath);
                        break;
                }

                if (!matches)
                {
                    continue;
                }

                if (best == null || bestPriority < p.priority)
                {
                    best = p.settings;
                    bestPriority = p.priority;
                }
            }
            return best;
        }

        /// <summary>
        /// Determines if applying sprite settings would change texture import settings.
        /// </summary>
        /// <param name="assetPath">The asset path to check. Returns false if null/empty/missing.</param>
        /// <param name="prepared">Prepared profiles to search for matching settings. Returns false if null.</param>
        /// <param name="buffer">Optional buffer for reading texture settings. If null, a new one will be created.</param>
        /// <returns>True if changes would occur, false otherwise.</returns>
        public static bool WillTextureSettingsChange(
            string assetPath,
            List<PreparedProfile> prepared,
            TextureImporterSettings buffer = null
        )
        {
            assetPath = SanitizePath(assetPath);
            TextureImporter textureImporter = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (textureImporter == null)
            {
                return false;
            }

            // Use Unity's canonical assetPath for matching to avoid path separator issues.
            string realPath = textureImporter.assetPath;
            SpriteSettings spriteData = FindMatchingSettings(realPath, prepared);
            if (spriteData == null)
            {
                return false;
            }

            buffer ??= new TextureImporterSettings();
            textureImporter.ReadTextureSettings(buffer);

            TextureSettingsState current = new(
                textureImporter.spritePixelsPerUnit,
                textureImporter.spritePivot,
                textureImporter.mipmapEnabled,
                textureImporter.crunchedCompression,
                textureImporter.textureCompression,
                textureImporter.textureType,
                textureImporter.spriteImportMode,
                buffer.spriteAlignment,
                buffer.alphaIsTransparency,
                buffer.readable,
                buffer.spriteMode,
                buffer.spriteExtrude,
                buffer.wrapMode,
                buffer.filterMode
            );

            return WouldTextureSettingsChange(in current, spriteData);
        }

        /// <summary>
        /// Applies sprite settings to texture import settings.
        /// </summary>
        /// <param name="assetPath">The asset path to update. Returns false if null/empty/missing.</param>
        /// <param name="prepared">Prepared profiles to search for matching settings. Returns false if null.</param>
        /// <param name="textureImporter">The importer at <paramref name="assetPath"/>, whether or not it was updated, and null only when the path carries none.</param>
        /// <param name="buffer">Optional buffer for reading/writing texture settings. If null, a new one will be created.</param>
        /// <returns>True if changes were applied, false otherwise.</returns>
        public static bool TryUpdateTextureSettings(
            string assetPath,
            List<PreparedProfile> prepared,
            out TextureImporter textureImporter,
            TextureImporterSettings buffer = null
        )
        {
            assetPath = SanitizePath(assetPath);
            TextureImporter localTextureImporter =
                AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (localTextureImporter == null)
            {
                textureImporter = null;
                return false;
            }

            // Use Unity's canonical assetPath for matching to avoid path separator issues.
            string realPath = localTextureImporter.assetPath;
            SpriteSettings spriteData = FindMatchingSettings(realPath, prepared);
            if (spriteData == null)
            {
                // Return the usable importer even when no profile matches.
                textureImporter = localTextureImporter;
                return false;
            }

            bool changed = false;
            bool settingsChanged = false;
            bool undoRecorded = false;

            buffer ??= new TextureImporterSettings();
            localTextureImporter.ReadTextureSettings(buffer);

            if (spriteData.applyTextureType)
            {
                if (localTextureImporter.textureType != spriteData.textureType)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.textureType = spriteData.textureType;
                    changed = true;
                }
            }

            if (spriteData.applySpriteMode)
            {
                if (localTextureImporter.spriteImportMode != spriteData.spriteMode)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.spriteImportMode = spriteData.spriteMode;
                    changed = true;
                }
                if (buffer.spriteMode != (int)spriteData.spriteMode)
                {
                    EnsureUndoRecorded();
                    buffer.spriteMode = (int)spriteData.spriteMode;
                    settingsChanged = true;
                }
            }
            if (spriteData.applyPixelsPerUnit)
            {
                if (localTextureImporter.spritePixelsPerUnit != spriteData.pixelsPerUnit)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.spritePixelsPerUnit = spriteData.pixelsPerUnit;
                    changed = true;
                }
                if (buffer.spritePixelsPerUnit != spriteData.pixelsPerUnit)
                {
                    EnsureUndoRecorded();
                    buffer.spritePixelsPerUnit = spriteData.pixelsPerUnit;
                    settingsChanged = true;
                }
            }
            if (spriteData.applyPivot)
            {
                if (localTextureImporter.spritePivot != spriteData.pivot)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.spritePivot = spriteData.pivot;
                    changed = true;
                }
                if (buffer.spriteAlignment != (int)SpriteAlignment.Custom)
                {
                    EnsureUndoRecorded();
                    buffer.spriteAlignment = (int)SpriteAlignment.Custom;
                    settingsChanged = true;
                }
                if (buffer.spritePivot != spriteData.pivot)
                {
                    EnsureUndoRecorded();
                    buffer.spritePivot = spriteData.pivot;
                    settingsChanged = true;
                }
            }
            if (spriteData.applyGenerateMipMaps)
            {
                if (localTextureImporter.mipmapEnabled != spriteData.generateMipMaps)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.mipmapEnabled = spriteData.generateMipMaps;
                    changed = true;
                }
                if (buffer.mipmapEnabled != spriteData.generateMipMaps)
                {
                    EnsureUndoRecorded();
                    buffer.mipmapEnabled = spriteData.generateMipMaps;
                    settingsChanged = true;
                }
            }
            if (spriteData.applyCrunchCompression)
            {
                if (localTextureImporter.crunchedCompression != spriteData.useCrunchCompression)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.crunchedCompression = spriteData.useCrunchCompression;
                    changed = true;
                }
            }
            if (spriteData.applyCompression)
            {
                if (localTextureImporter.textureCompression != spriteData.compressionLevel)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.textureCompression = spriteData.compressionLevel;
                    changed = true;
                }
            }
            if (spriteData.applyAlphaIsTransparency)
            {
                if (localTextureImporter.alphaIsTransparency != spriteData.alphaIsTransparency)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.alphaIsTransparency = spriteData.alphaIsTransparency;
                    changed = true;
                }
                if (buffer.alphaIsTransparency != spriteData.alphaIsTransparency)
                {
                    EnsureUndoRecorded();
                    buffer.alphaIsTransparency = spriteData.alphaIsTransparency;
                    settingsChanged = true;
                }
            }
            if (spriteData.applyReadWriteEnabled)
            {
                if (localTextureImporter.isReadable != spriteData.readWriteEnabled)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.isReadable = spriteData.readWriteEnabled;
                    changed = true;
                }
                if (buffer.readable != spriteData.readWriteEnabled)
                {
                    EnsureUndoRecorded();
                    buffer.readable = spriteData.readWriteEnabled;
                    settingsChanged = true;
                }
            }
            if (spriteData.applyExtrudeEdges)
            {
                if (buffer.spriteExtrude != spriteData.extrudeEdges)
                {
                    EnsureUndoRecorded();
                    buffer.spriteExtrude = spriteData.extrudeEdges;
                    settingsChanged = true;
                }
            }
            if (spriteData.applyWrapMode)
            {
                if (localTextureImporter.wrapMode != spriteData.wrapMode)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.wrapMode = spriteData.wrapMode;
                    changed = true;
                }
                if (buffer.wrapMode != spriteData.wrapMode)
                {
                    EnsureUndoRecorded();
                    buffer.wrapMode = spriteData.wrapMode;
                    settingsChanged = true;
                }
            }
            if (spriteData.applyFilterMode)
            {
                if (localTextureImporter.filterMode != spriteData.filterMode)
                {
                    EnsureUndoRecorded();
                    localTextureImporter.filterMode = spriteData.filterMode;
                    changed = true;
                }
                if (buffer.filterMode != spriteData.filterMode)
                {
                    EnsureUndoRecorded();
                    buffer.filterMode = spriteData.filterMode;
                    settingsChanged = true;
                }
            }

            if (settingsChanged)
            {
                EnsureUndoRecorded();
                localTextureImporter.SetTextureSettings(buffer);
            }

            textureImporter = localTextureImporter;
            return changed || settingsChanged;

            void EnsureUndoRecorded()
            {
                if (undoRecorded)
                {
                    return;
                }

                Undo.RecordObject(localTextureImporter, "Apply Sprite Settings");
                undoRecorded = true;
            }
        }

        /// <summary>
        /// Pure decision: given a snapshot of the current texture-import state and a matched
        /// profile, returns whether applying the profile would change any value. Performs NO
        /// AssetDatabase/importer I/O, so it is exercised by fast unit tests instead of full
        /// texture-import round-trips. This is the behavior previously inlined in
        /// <see cref="WillTextureSettingsChange"/>.
        /// </summary>
        internal static bool WouldTextureSettingsChange(
            in TextureSettingsState current,
            SpriteSettings spriteData
        )
        {
            if (spriteData == null)
            {
                return false;
            }

            bool changed = false;
            if (spriteData.applyPixelsPerUnit)
            {
                bool spritePixelsPerUnitChanged =
                    current.SpritePixelsPerUnit != spriteData.pixelsPerUnit;
                changed = changed || spritePixelsPerUnitChanged;
            }
            if (spriteData.applyPivot)
            {
                bool spritePivotChanged = current.SpritePivot != spriteData.pivot;
                changed = changed || spritePivotChanged;
            }
            if (spriteData.applyGenerateMipMaps)
            {
                bool mipmapEnabledChanged = current.MipmapEnabled != spriteData.generateMipMaps;
                changed = changed || mipmapEnabledChanged;
            }
            if (spriteData.applyCrunchCompression)
            {
                bool crunchedCompressionChanged =
                    current.CrunchedCompression != spriteData.useCrunchCompression;
                changed = changed || crunchedCompressionChanged;
            }
            if (spriteData.applyCompression)
            {
                bool textureCompressionChanged =
                    current.TextureCompression != spriteData.compressionLevel;
                changed = changed || textureCompressionChanged;
            }

            if (spriteData.applyTextureType)
            {
                bool textureTypeChanged = current.TextureType != spriteData.textureType;
                changed = changed || textureTypeChanged;
            }
            if (spriteData.applyPivot)
            {
                bool spriteAlignmentChanged =
                    current.SpriteAlignment != (int)SpriteAlignment.Custom;
                changed = changed || spriteAlignmentChanged;
            }
            if (spriteData.applyAlphaIsTransparency)
            {
                bool alphaIsTransparencyChanged =
                    current.AlphaIsTransparency != spriteData.alphaIsTransparency;
                changed = changed || alphaIsTransparencyChanged;
            }
            if (spriteData.applyReadWriteEnabled)
            {
                bool readableChanged = current.Readable != spriteData.readWriteEnabled;
                changed = changed || readableChanged;
            }
            if (spriteData.applySpriteMode)
            {
                bool spriteImportModeChanged = current.SpriteImportMode != spriteData.spriteMode;
                changed = changed || spriteImportModeChanged;
                bool spriteModeChanged = current.SpriteMode != (int)spriteData.spriteMode;
                changed = changed || spriteModeChanged;
            }
            if (spriteData.applyExtrudeEdges)
            {
                bool spriteExtrudeChanged = current.SpriteExtrude != spriteData.extrudeEdges;
                changed = changed || spriteExtrudeChanged;
            }
            if (spriteData.applyWrapMode)
            {
                bool wrapModeChanged = current.WrapMode != spriteData.wrapMode;
                changed = changed || wrapModeChanged;
            }
            if (spriteData.applyFilterMode)
            {
                bool filterModeChanged = current.FilterMode != spriteData.filterMode;
                changed = changed || filterModeChanged;
            }
            return changed;
        }

        internal static bool ProfilesMatchExpected(
            SpriteSettingsProfileCollection committed,
            int expectedCount,
            string expectedJson
        )
        {
            return committed != null
                && committed.profiles != null
                && committed.profiles.Count == expectedCount
                && string.Equals(
                    Serializer.JsonStringify(committed.profiles),
                    expectedJson,
                    StringComparison.Ordinal
                );
        }

        internal static bool TryRestoreAbsentProfileBytes(
            string fullPath,
            byte[] bytes,
            out Exception error
        )
        {
            return DurableFile.TryCreateAllBytes(fullPath, bytes, out error);
        }

        internal static bool TryDeleteProfileAsset(
            string assetPath,
            string expectedGuid,
            byte[] expectedContents,
            out string error
        )
        {
            string fullPath = ProfileFullPath(assetPath);
            string currentGuid = AssetDatabase.AssetPathToGUID(assetPath);
            if (
                string.IsNullOrWhiteSpace(expectedGuid)
                || !string.Equals(expectedGuid, currentGuid, StringComparison.Ordinal)
                || expectedContents == null
            )
            {
                error = $"Staged profiles asset at {assetPath} changed before cleanup.";
                return false;
            }

            byte[] currentContents;
            try
            {
                currentContents = File.ReadAllBytes(fullPath);
            }
            catch (IOException exception)
                when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                error = $"Staged profiles asset at {assetPath} changed before cleanup.";
                return false;
            }
            if (!currentContents.AsSpan().SequenceEqual(expectedContents))
            {
                error = $"Staged profiles asset at {assetPath} changed before cleanup.";
                return false;
            }

            // Unity deletes by path. The checks above preserve changes observed before this call.
            bool deleted = AssetDatabase.DeleteAsset(assetPath);
            if (
                !deleted
                || File.Exists(fullPath)
                || AssetDatabase.LoadMainAssetAtPath(assetPath) != null
            )
            {
                error = $"Could not remove partial profiles asset at {assetPath}.";
                return false;
            }
            error = null;
            return true;
        }

        private static bool TrySaveProfilesCore(
            string assetPath,
            IReadOnlyList<SpriteSettings> profiles,
            bool overwriteExisting,
            out string error
        )
        {
            if (!TryValidateProfilePath(assetPath, out string path, out error))
            {
                return false;
            }
            if (profiles == null)
            {
                error = "Profiles cannot be null.";
                return false;
            }

            string fullPath = ProfileFullPath(path);
            bool fileExists = File.Exists(fullPath);
            UnityEngine.Object mainAsset = AssetDatabase.LoadMainAssetAtPath(path);
            SpriteSettingsProfileCollection existing = null;
            if (fileExists || mainAsset != null)
            {
                existing = mainAsset as SpriteSettingsProfileCollection;
                if (existing == null)
                {
                    error = $"An asset of another type already exists at {path}.";
                    return false;
                }
                if (!overwriteExisting)
                {
                    error =
                        $"A profiles asset already exists at {path}; set overwriteExisting to replace it.";
                    return false;
                }
            }

            List<SpriteSettings> copies = new(profiles.Count);
            foreach (SpriteSettings profile in profiles.AsValueEnumerableRequired())
            {
                if (profile == null)
                {
                    error = "Profiles cannot contain null entries.";
                    return false;
                }
                try
                {
                    SpriteSettings copy = CloneProfile(profile);
                    if (copy == null)
                    {
                        error = "Could not clone a profile.";
                        return false;
                    }
                    copies.Add(copy);
                }
                catch (Exception exception)
                {
                    error = $"Could not clone a profile: {exception.Message}";
                    return false;
                }
            }

            int expectedProfilesCount = copies.Count;
            string expectedProfilesJson;
            try
            {
                expectedProfilesJson = Serializer.JsonStringify(copies);
            }
            catch (Exception exception)
            {
                error = $"Could not serialize profiles for verification: {exception.Message}";
                return false;
            }

            string writePath = Path.ChangeExtension(path, $".staging.{Guid.NewGuid():N}.asset");
            byte[] previousBytes = existing == null ? null : File.ReadAllBytes(fullPath);
            byte[] stagedBytes = null;
            bool replacementAttempted = false;
            bool replacementSucceeded = false;
            bool moveCommitted = false;
            string ownedGuid = null;
            SpriteSettingsProfileCollection target = null;
            try
            {
                target = ScriptableObject.CreateInstance<SpriteSettingsProfileCollection>();
                target.profiles = copies;
                target.name =
                    existing != null ? existing.name : Path.GetFileNameWithoutExtension(path);
                AssetDatabase.CreateAsset(target, writePath);
                ownedGuid = AssetDatabase.AssetPathToGUID(writePath);
                if (string.IsNullOrWhiteSpace(ownedGuid))
                {
                    throw new IOException($"Could not identify profiles asset at {writePath}.");
                }
                if (existing != null)
                {
                    string stageFile = ProfileFullPath(writePath);
                    stagedBytes = File.ReadAllBytes(stageFile);
                }
                if (!ScopedAssetSave.TrySave(target, out string saveError))
                {
                    throw new IOException(saveError);
                }
                if (
                    AssetDatabase.LoadAssetAtPath<SpriteSettingsProfileCollection>(writePath)
                    == null
                )
                {
                    throw new IOException($"Could not create profiles asset at {writePath}.");
                }
                if (existing == null)
                {
                    string moveError;
                    try
                    {
                        moveError = AssetDatabase.MoveAsset(writePath, path);
                    }
                    catch (Exception moveException)
                    {
                        moveError = moveException.Message;
                    }
                    bool moved = string.Equals(
                        AssetDatabase.AssetPathToGUID(path),
                        ownedGuid,
                        StringComparison.Ordinal
                    );
                    if (!moved)
                    {
                        throw new IOException(
                            $"Could not move profiles asset to {path}: {moveError ?? "destination did not receive the asset"}"
                        );
                    }
                    moveCommitted = true;
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                    SpriteSettingsProfileCollection committed =
                        AssetDatabase.LoadAssetAtPath<SpriteSettingsProfileCollection>(path);
                    if (
                        !ProfilesMatchExpected(
                            committed,
                            expectedProfilesCount,
                            expectedProfilesJson
                        )
                    )
                    {
                        throw new IOException(
                            $"Profiles asset moved to {path} but could not be verified; inspect the destination."
                        );
                    }
                    error = null;
                    return true;
                }
                else
                {
                    if (
                        !TryDeleteProfileAsset(
                            writePath,
                            ownedGuid,
                            stagedBytes,
                            out string cleanupError
                        )
                    )
                    {
                        throw new IOException(cleanupError);
                    }
                    replacementAttempted = true;
                    if (
                        !DurableFile.TryCompareThenReplaceBytes(
                            fullPath,
                            previousBytes,
                            stagedBytes,
                            out Exception writeError
                        )
                    )
                    {
                        throw new IOException(
                            $"Could not overwrite profiles asset: {writeError.Message}"
                        );
                    }
                    replacementSucceeded = true;
                }
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                if (
                    !ProfilesMatchExpected(
                        AssetDatabase.LoadAssetAtPath<SpriteSettingsProfileCollection>(path),
                        expectedProfilesCount,
                        expectedProfilesJson
                    )
                )
                {
                    throw new IOException($"Profiles asset at {path} could not be verified.");
                }
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                string failure = $"Could not save profiles: {exception.Message}";
                if (moveCommitted)
                {
                    failure += $" Inspect the destination at {path} before retrying.";
                }
                if (replacementSucceeded || (replacementAttempted && !File.Exists(fullPath)))
                {
                    try
                    {
                        bool restored = replacementSucceeded
                            ? DurableFile.TryCompareThenReplaceBytes(
                                fullPath,
                                stagedBytes,
                                previousBytes,
                                out Exception restoreError
                            )
                            : TryRestoreAbsentProfileBytes(
                                fullPath,
                                previousBytes,
                                out restoreError
                            );
                        if (!restored)
                        {
                            failure +=
                                $" Could not restore the prior asset: {restoreError.Message}";
                            if (
                                restoreError.Data[DurableFile.PreservedStagingPathDataKey]
                                is string preservedPath
                            )
                            {
                                failure += $" Inspect restore staging file at {preservedPath}.";
                            }
                        }
                        else
                        {
                            AssetDatabase.ImportAsset(
                                path,
                                ImportAssetOptions.ForceSynchronousImport
                            );
                        }
                    }
                    catch (Exception restoreException)
                    {
                        failure +=
                            $" Could not restore the prior asset: {restoreException.Message}";
                    }
                }
                try
                {
                    if (
                        File.Exists(ProfileFullPath(writePath))
                        || AssetDatabase.LoadMainAssetAtPath(writePath) != null
                    )
                    {
                        failure +=
                            $" Partial profiles asset at {writePath} may have changed; inspect it before removal.";
                    }
                }
                catch (Exception cleanupException)
                {
                    failure += $" Could not inspect partial asset: {cleanupException.Message}";
                }
                try
                {
                    if (target != null && !AssetDatabase.Contains(target))
                    {
                        UnityEngine.Object.DestroyImmediate(target);
                    }
                }
                catch (Exception destroyException)
                {
                    failure +=
                        $" Could not release temporary profile object: {destroyException.Message}";
                }
                error = failure;
                return false;
            }
        }

        private static string ProfileFullPath(string assetPath)
        {
            return Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
        }

        private static bool TryLoadProfilesCore(
            string assetPath,
            out List<SpriteSettings> profiles,
            out string error
        )
        {
            if (!TryValidateProfilePath(assetPath, out string path, out error))
            {
                profiles = null;
                return false;
            }
            UnityEngine.Object mainAsset = AssetDatabase.LoadMainAssetAtPath(path);
            SpriteSettingsProfileCollection asset = mainAsset as SpriteSettingsProfileCollection;
            if (asset == null)
            {
                string fullPath = ProfileFullPath(path);
                error =
                    File.Exists(fullPath) || mainAsset != null
                        ? $"Asset at {path} is not a SpriteSettingsProfileCollection."
                        : $"No profiles asset exists at {path}.";
                profiles = null;
                return false;
            }
            if (asset.profiles == null)
            {
                error = $"Profiles asset at {path} contains no profile list.";
                profiles = null;
                return false;
            }
            List<SpriteSettings> copies = new(asset.profiles.Count);
            try
            {
                foreach (SpriteSettings profile in asset.profiles)
                {
                    if (profile == null)
                    {
                        error = $"Profiles asset at {path} contains a null profile.";
                        profiles = null;
                        return false;
                    }
                    SpriteSettings copy = CloneProfile(profile);
                    if (copy == null)
                    {
                        error = $"Could not clone a profile from {path}.";
                        profiles = null;
                        return false;
                    }
                    copies.Add(copy);
                }
            }
            catch (Exception exception)
            {
                error = $"Could not clone loaded profiles: {exception.Message}";
                profiles = null;
                return false;
            }
            profiles = copies;
            error = null;
            return true;
        }

        private static SpriteSettings CloneProfile(SpriteSettings profile)
        {
            return Serializer.JsonDeserialize<SpriteSettings>(Serializer.JsonStringify(profile));
        }

        private static bool TryValidateProfilePath(
            string assetPath,
            out string path,
            out string error
        )
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                path = null;
                error = "An asset path is required.";
                return false;
            }
            string candidate = assetPath.SanitizePath();
            if (
                !candidate.StartsWith("Assets/", StringComparison.Ordinal)
                || !string.Equals(
                    Path.GetExtension(candidate),
                    ".asset",
                    StringComparison.OrdinalIgnoreCase
                )
                || candidate.Contains("/../")
                || candidate.Contains("/./")
                || !AssetDatabase.IsValidFolder(Path.GetDirectoryName(candidate).SanitizePath())
            )
            {
                path = null;
                error = $"Expected an .asset path in an existing folder under Assets: {assetPath}.";
                return false;
            }
            path = candidate;
            error = null;
            return true;
        }

        private static string SanitizePath(string p)
        {
            return string.IsNullOrWhiteSpace(p) ? p : p.SanitizePath();
        }

        public sealed class PreparedProfile
        {
            public SpriteSettings settings;
            public SpriteSettings.MatchMode mode;
            public string nameLower;
            public string patternLower;
            public string extWithDot;
            public Regex regex;
            public int priority;
        }

        /// <summary>
        /// Snapshot of the texture-import values that <see cref="WouldTextureSettingsChange"/>
        /// compares against a profile. Captures both the live <see cref="TextureImporter"/>
        /// properties and the <see cref="TextureImporterSettings"/> fields read during a
        /// change check, so the decision can be exercised by fast unit tests
        /// (<c>SpriteSettingsApplierLogicTests</c>) without importing a texture asset.
        /// </summary>
        internal readonly struct TextureSettingsState
        {
            public readonly float SpritePixelsPerUnit;
            public readonly Vector2 SpritePivot;
            public readonly bool MipmapEnabled;
            public readonly bool CrunchedCompression;
            public readonly TextureImporterCompression TextureCompression;
            public readonly TextureImporterType TextureType;
            public readonly SpriteImportMode SpriteImportMode;

            public readonly int SpriteAlignment;
            public readonly bool AlphaIsTransparency;
            public readonly bool Readable;
            public readonly int SpriteMode;
            public readonly uint SpriteExtrude;
            public readonly TextureWrapMode WrapMode;
            public readonly FilterMode FilterMode;

            public TextureSettingsState(
                float spritePixelsPerUnit,
                Vector2 spritePivot,
                bool mipmapEnabled,
                bool crunchedCompression,
                TextureImporterCompression textureCompression,
                TextureImporterType textureType,
                SpriteImportMode spriteImportMode,
                int spriteAlignment,
                bool alphaIsTransparency,
                bool readable,
                int spriteMode,
                uint spriteExtrude,
                TextureWrapMode wrapMode,
                FilterMode filterMode
            )
            {
                SpritePixelsPerUnit = spritePixelsPerUnit;
                SpritePivot = spritePivot;
                MipmapEnabled = mipmapEnabled;
                CrunchedCompression = crunchedCompression;
                TextureCompression = textureCompression;
                TextureType = textureType;
                SpriteImportMode = spriteImportMode;
                SpriteAlignment = spriteAlignment;
                AlphaIsTransparency = alphaIsTransparency;
                Readable = readable;
                SpriteMode = spriteMode;
                SpriteExtrude = spriteExtrude;
                WrapMode = wrapMode;
                FilterMode = filterMode;
            }
        }
    }
#endif
}
