// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Describes one sprite to extract from a project texture.
    /// </summary>
    public sealed class SpriteSheetExtractionRequest
    {
        /// <summary>Gets the source texture asset path.</summary>
        public string SourceAssetPath { get; }

        /// <summary>Gets the destination PNG asset path.</summary>
        public string OutputAssetPath { get; }

        /// <summary>Gets the rectangle to extract, in pixels of the texture as Unity imported it.</summary>
        public Rect SourceRect { get; }

        /// <summary>Gets the normalized output pivot.</summary>
        public Vector2 Pivot { get; }

        /// <summary>Gets the output sprite border, in the same pixels as the rectangle.</summary>
        public Vector4 Border { get; }

        /// <summary>Creates an explicit extraction request.</summary>
        public SpriteSheetExtractionRequest(
            string sourceAssetPath,
            string outputAssetPath,
            Rect sourceRect,
            Vector2 pivot,
            Vector4 border
        )
        {
            SourceAssetPath = sourceAssetPath;
            OutputAssetPath = outputAssetPath;
            SourceRect = sourceRect;
            Pivot = pivot;
            Border = border;
        }
    }

    /// <summary>
    /// Reports the outcome of a sprite extraction batch.
    /// </summary>
    public sealed class SpriteSheetExtractionResult
    {
        /// <summary>Gets the number of sprites written or planned.</summary>
        public int ExtractedCount { get; internal set; }

        /// <summary>Gets the number of existing outputs skipped.</summary>
        public int SkippedCount { get; internal set; }

        /// <summary>Gets whether a progress callback canceled the batch.</summary>
        public bool Canceled { get; internal set; }

        /// <summary>Gets errors encountered during extraction.</summary>
        public IReadOnlyList<string> Errors => _errors;

        /// <summary>Gets the overwritten files that now hold another part of their sheet than before.</summary>
        public IReadOnlyList<string> Warnings => _warnings;

        private readonly List<string> _errors = new();
        private readonly List<string> _warnings = new();

        internal void AddError(string error)
        {
            _errors.Add(error);
        }

        internal void AddWarning(string warning)
        {
            _warnings.Add(warning);
        }
    }

    /// <summary>
    /// Reports sprite textures found in explicit project folders.
    /// </summary>
    public sealed class SpriteSheetDiscoveryResult
    {
        /// <summary>Gets the matching sprite texture asset paths.</summary>
        public IReadOnlyList<string> AssetPaths => _assetPaths;

        /// <summary>Gets folders that could not be scanned.</summary>
        public IReadOnlyList<string> Warnings => _warnings;

        /// <summary>Gets an input or regex error, if discovery failed.</summary>
        public string Error { get; internal set; }

        /// <summary>Gets whether discovery completed.</summary>
        public bool Success => string.IsNullOrEmpty(Error);

        private readonly List<string> _assetPaths = new();
        private readonly List<string> _warnings = new();

        internal void AddAssetPath(string assetPath)
        {
            _assetPaths.Add(assetPath);
        }

        internal void AddWarning(string warning)
        {
            _warnings.Add(warning);
        }
    }

    /// <summary>
    /// Extracts sprites from explicit asset paths and pixel rectangles without an editor window.
    /// </summary>
    public static class SpriteSheetExtractionAPI
    {
        private static readonly string[] ImageFileExtensions =
        {
            ".png",
            ".jpg",
            ".jpeg",
            ".bmp",
            ".tga",
            ".psd",
            ".gif",
        };

        /// <summary>
        /// Finds sprite textures in explicit project folders without creating previews.
        /// </summary>
        public static SpriteSheetDiscoveryResult Discover(
            IReadOnlyList<string> folderAssetPaths,
            string spriteNameRegex = null
        )
        {
            SpriteSheetDiscoveryResult result = new();
            if (folderAssetPaths == null || folderAssetPaths.Count == 0)
            {
                result.Error = "No input folders were provided.";
                return result;
            }

            Regex nameFilter = null;
            if (!string.IsNullOrWhiteSpace(spriteNameRegex))
            {
                try
                {
                    nameFilter = new Regex(
                        spriteNameRegex,
                        RegexOptions.Compiled | RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(250)
                    );
                }
                catch (ArgumentException error)
                {
                    result.Error = $"Invalid sprite name regex: {error.Message}";
                    return result;
                }
            }

            using PooledResource<HashSet<string>> seenLease = SetBuffers<string>
                .GetHashSetPool(StringComparer.OrdinalIgnoreCase)
                .Get(out HashSet<string> seen);
            int folderCount = folderAssetPaths.Count;
            for (int i = 0; i < folderCount; ++i)
            {
                string folder = folderAssetPaths[i];
                string normalizedFolder = folder.SanitizePath();
                if (
                    string.IsNullOrWhiteSpace(normalizedFolder)
                    || !AssetDatabase.IsValidFolder(normalizedFolder)
                )
                {
                    result.AddWarning($"Skipping invalid folder: '{folder}'.");
                    continue;
                }

                try
                {
                    string[] guids = AssetDatabase.FindAssets(
                        "t:Texture2D",
                        new[] { normalizedFolder }
                    );
                    foreach (string guid in guids)
                    {
                        string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                        if (string.IsNullOrWhiteSpace(assetPath) || !HasImageExtension(assetPath))
                        {
                            continue;
                        }

                        if (
                            nameFilter != null
                            && !nameFilter.IsMatch(Path.GetFileNameWithoutExtension(assetPath))
                        )
                        {
                            continue;
                        }

                        if (
                            AssetImporter.GetAtPath(assetPath)
                                is not TextureImporter { textureType: TextureImporterType.Sprite }
                            || !seen.Add(assetPath)
                        )
                        {
                            continue;
                        }

                        result.AddAssetPath(assetPath);
                    }
                }
                catch (RegexMatchTimeoutException error)
                {
                    result.Error = $"Sprite name regex timed out: {error.Message}";
                    return result;
                }
                catch (Exception error)
                {
                    result.AddWarning($"Failed to scan '{folder}': {error.Message}");
                }
            }

            return result;
        }

        /// <summary>
        /// Extracts selected sprites and returns counts and errors without displaying prompts.
        /// Existing outputs are skipped unless overwrite is requested. When several sprites in one call use
        /// the same output path, the first one keeps it and the others are reported as errors.
        /// </summary>
        /// <remarks>
        /// Overwriting replaces only a file that is known to come from the same sheet. Any other file, and every
        /// sheet of the call, is left alone and reported as an error. When a replaced file held another part of
        /// the sheet, the result has a warning, because assets that use the file now show another sprite.
        /// When the import resizes or compresses a PNG or JPEG source, the sprite is read from the file at its
        /// own size. A file that cannot be decoded, or that changed size after its import, is an error. So is a
        /// sheet in another format that the import resized or compressed, and a rectangle outside the texture.
        /// Temporary-file cleanup failures are included in the result errors.
        /// </remarks>
        public static SpriteSheetExtractionResult Extract(
            IReadOnlyList<SpriteSheetExtractionRequest> requests,
            bool overwriteExisting = false,
            bool preserveImportSettings = true,
            bool dryRun = false,
            Func<int, int, bool> cancelRequested = null
        )
        {
            return Extract(
                requests,
                null,
                overwriteExisting,
                preserveImportSettings,
                dryRun,
                cancelRequested
            );
        }

        /// <summary>
        /// Checks that an existing output file holds the sprite of a request, before references move to it.
        /// </summary>
        /// <param name="request">The request that names the sheet, the sprite rectangle and the output.</param>
        /// <param name="error">Why the file must not be used and what to do, or null on success.</param>
        /// <returns>Whether the file is known to hold this sprite of this sheet.</returns>
        /// <remarks>
        /// Extraction skips existing files by default, and such a file can hold a sprite of another sheet. Call
        /// this for every pair that you give to <see cref="SpriteSheetReferenceReplacementAPI"/>. A file without
        /// a record of its sheet is refused.
        /// </remarks>
        public static bool TryVerifyOutput(SpriteSheetExtractionRequest request, out string error)
        {
            SpriteSheetExtractionResult validation = new();
            string problem;
            if (!Validate(request, validation))
            {
                problem = validation.Errors[0];
            }
            else if (!File.Exists(ToFullPath(request.OutputAssetPath)))
            {
                problem = $"'{request.OutputAssetPath}' does not exist.";
            }
            else
            {
                problem = DescribeOtherContent(
                    request.OutputAssetPath,
                    request.SourceAssetPath,
                    request.SourceRect,
                    out _
                );
            }

            error = problem;
            return problem == null;
        }

        internal static bool TryPublishNewFile(
            string stagedPath,
            string destinationPath,
            out Exception cleanupWarning
        )
        {
            return ExclusiveFilePublisher.TryPublishNewFile(
                stagedPath,
                destinationPath,
                out cleanupWarning
            );
        }

        /// <summary>Extracts sprites and also protects sheets that no request names.</summary>
        /// <param name="protectedSheets">The other sheets that no output may replace, or null.</param>
        internal static SpriteSheetExtractionResult Extract(
            IReadOnlyList<SpriteSheetExtractionRequest> requests,
            IReadOnlyList<string> protectedSheets,
            bool overwriteExisting,
            bool preserveImportSettings,
            bool dryRun,
            Func<int, int, bool> cancelRequested
        )
        {
            SpriteSheetExtractionResult result = new();
            if (requests == null)
            {
                result.AddError("Requests are null.");
                return result;
            }

            using PooledResource<Dictionary<string, bool>> readabilityLease = DictionaryBuffer<
                string,
                bool
            >
                .GetDictionaryPool(StringComparer.OrdinalIgnoreCase)
                .Get(out Dictionary<string, bool> readability);
            using PooledResource<
                List<(SpriteSheetExtractionRequest request, Vector2 scale)>
            > writtenLease = Buffers<(
                SpriteSheetExtractionRequest request,
                Vector2 scale
            )>.List.Get(out List<(SpriteSheetExtractionRequest request, Vector2 scale)> written);
            SourcePixels source = null;
            using PooledResource<
                Dictionary<string, SpriteSheetExtractionRequest>
            > requestsByOutputLease = DictionaryBuffer<string, SpriteSheetExtractionRequest>
                .GetDictionaryPool(StringComparer.OrdinalIgnoreCase)
                .Get(out Dictionary<string, SpriteSheetExtractionRequest> requestsByOutput);
            using PooledResource<HashSet<string>> sourceFilesLease = SetBuffers<string>
                .GetHashSetPool(StringComparer.OrdinalIgnoreCase)
                .Get(out HashSet<string> sourceFiles);
            using PooledResource<List<SpriteSheetExtractionRequest>> batchLease =
                Buffers<SpriteSheetExtractionRequest>.List.Get(
                    out List<SpriteSheetExtractionRequest> batch
                );
            try
            {
                // The callback may change the caller's list, and every source must be known before a write.
                int requestCount = requests.Count;
                for (int i = 0; i < requestCount; ++i)
                {
                    SpriteSheetExtractionRequest request = requests[i];
                    batch.Add(request);
                    AddSourceFiles(request?.SourceAssetPath, sourceFiles);
                }
                int protectedCount = protectedSheets?.Count ?? 0;
                for (int i = 0; i < protectedCount; ++i)
                {
                    AddSourceFiles(protectedSheets[i], sourceFiles);
                }

                for (int i = 0; i < requestCount; ++i)
                {
                    if (cancelRequested != null && cancelRequested(i, requestCount))
                    {
                        result.Canceled = true;
                        break;
                    }

                    SpriteSheetExtractionRequest request = batch[i];
                    if (!Validate(request, result) || !HasUsableImport(request, result))
                    {
                        continue;
                    }

                    string outputKey = Path.GetFullPath(ToFullPath(request.OutputAssetPath));
                    if (sourceFiles.Contains(outputKey))
                    {
                        result.AddError(
                            $"'{request.SourceAssetPath}' was not extracted to '{request.OutputAssetPath}': that file is a sheet of this extraction. Use another output folder or naming prefix."
                        );
                        continue;
                    }

                    if (
                        !requestsByOutput.TryGetValue(
                            outputKey,
                            out SpriteSheetExtractionRequest firstRequest
                        )
                    )
                    {
                        requestsByOutput.Add(outputKey, request);
                    }
                    else if (!IsSameSprite(firstRequest, request))
                    {
                        result.AddError(
                            $"'{request.SourceAssetPath}' was not extracted to '{request.OutputAssetPath}': another sprite from '{firstRequest.SourceAssetPath}' uses that file. Give each sheet its own output folder, or rename one."
                        );
                        continue;
                    }

                    string warning = null;
                    if (File.Exists(outputKey))
                    {
                        if (!overwriteExisting)
                        {
                            ++result.SkippedCount;
                            continue;
                        }
                        if (
                            !SpriteOutputSource.IsFrom(
                                request.OutputAssetPath,
                                request.SourceAssetPath,
                                out string otherSource,
                                out string region
                            )
                        )
                        {
                            result.AddError(
                                DescribeRefusedOverwrite(
                                    request.SourceAssetPath,
                                    request.OutputAssetPath,
                                    otherSource
                                )
                            );
                            continue;
                        }
                        if (
                            !SpriteSheetRegion.IsSame(
                                region,
                                SpriteSheetRegion.Describe(
                                    request.SourceAssetPath,
                                    request.SourceRect
                                )
                            )
                        )
                        {
                            warning =
                                $"'{request.OutputAssetPath}' held another part of '{request.SourceAssetPath}' before. Assets that use it now show another sprite.";
                        }
                    }

                    if (dryRun)
                    {
                        AddWarning(warning, result);
                        ++result.ExtractedCount;
                        continue;
                    }

                    if (
                        !TryWrite(
                            request,
                            readability,
                            result,
                            overwriteExisting,
                            ref source,
                            out bool skipped
                        )
                    )
                    {
                        if (skipped)
                        {
                            ++result.SkippedCount;
                        }

                        continue;
                    }

                    AddWarning(warning, result);
                    written.Add((request, source.Scale));
                    ++result.ExtractedCount;
                }

                if (!dryRun && 0 < written.Count)
                {
                    using (AssetDatabaseBatchHelper.BeginBatch())
                    {
                        foreach ((SpriteSheetExtractionRequest request, _) in written)
                        {
                            try
                            {
                                AssetDatabase.ImportAsset(request.OutputAssetPath);
                            }
                            catch (Exception error)
                            {
                                result.AddError(
                                    $"Failed to import '{request.OutputAssetPath}': {error.Message}"
                                );
                            }
                        }
                    }

                    foreach ((SpriteSheetExtractionRequest request, _) in written)
                    {
                        SpriteOutputSource.Record(
                            request.OutputAssetPath,
                            request.SourceAssetPath,
                            SpriteSheetRegion.Describe(request.SourceAssetPath, request.SourceRect)
                        );
                    }

                    if (preserveImportSettings)
                    {
                        using (AssetDatabaseBatchHelper.BeginBatch())
                        {
                            foreach (
                                (SpriteSheetExtractionRequest request, Vector2 scale) in written
                            )
                            {
                                try
                                {
                                    if (
                                        readability.TryGetValue(
                                            request.SourceAssetPath,
                                            out bool sourceWasReadable
                                        )
                                    )
                                    {
                                        ApplyImportSettings(
                                            request,
                                            scale,
                                            sourceWasReadable,
                                            result
                                        );
                                    }
                                    else
                                    {
                                        result.AddError(
                                            $"Missing source state for '{request.SourceAssetPath}'."
                                        );
                                    }
                                }
                                catch (Exception error)
                                {
                                    result.AddError(
                                        $"Failed to apply settings to '{request.OutputAssetPath}': {error.Message}"
                                    );
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception error)
            {
                result.AddError($"Extraction failed: {error.Message}");
            }
            finally
            {
                foreach (KeyValuePair<string, bool> pair in readability)
                {
                    if (pair.Value)
                    {
                        continue;
                    }

                    try
                    {
                        if (
                            AssetImporter.GetAtPath(pair.Key) is TextureImporter
                            {
                                isReadable: true
                            } importer
                        )
                        {
                            importer.isReadable = false;
                            importer.SaveAndReimport();
                        }
                    }
                    catch (Exception error)
                    {
                        result.AddError(
                            $"Failed to restore '{pair.Key}' readability: {error.Message}"
                        );
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Explains why an existing output cannot stand for one sprite of a sheet, or returns null.
        /// </summary>
        internal static string DescribeOtherContent(
            string outputPath,
            string sheet,
            Rect sourceRect,
            out bool isUnknown
        )
        {
            string problem = null;
            bool unknown = false;
            if (
                !SpriteOutputSource.IsFrom(
                    outputPath,
                    sheet,
                    out string otherSource,
                    out string region
                )
            )
            {
                unknown = otherSource == null;
                problem = unknown
                    ? $"nothing shows that '{outputPath}' came from '{sheet}'. Files from older versions of this tool, and files that another program saved, have no record of their sheet. Extract the sheet again to an empty folder, or confirm the file in the Sprite Sheet Extractor window."
                    : $"'{outputPath}' holds another sprite from '{otherSource}'. Extract this sheet again to its own output folder.";
            }
            else if (
                !SpriteSheetRegion.IsSame(region, SpriteSheetRegion.Describe(sheet, sourceRect))
            )
            {
                problem =
                    $"'{outputPath}' holds another sprite from '{sheet}'. Extract this sheet again to its own output folder.";
            }

            isUnknown = unknown;
            return problem;
        }

        /// <summary>
        /// Explains why the sprites of one sheet cannot use their numbered file names, or returns null.
        /// </summary>
        /// <param name="requests">The requests of one sheet, with file names such as Hero_000.png.</param>
        /// <param name="overwriteExisting">Whether existing files would be replaced.</param>
        /// <remarks>
        /// One series of numbered files must hold the sprites of one sheet, or an animation that is made from
        /// the files shows both. So a sheet is refused as a whole when its series belongs to another sheet, or
        /// when it would add to files that nothing connects to it.
        /// </remarks>
        internal static string DescribeSeriesConflict(
            IReadOnlyList<SpriteSheetExtractionRequest> requests,
            bool overwriteExisting
        )
        {
            SpriteSheetExtractionRequest first = requests[0];
            string sheet = first.SourceAssetPath;
            string firstOutput = first.OutputAssetPath;
            string folder = Path.GetDirectoryName(firstOutput).SanitizePath();
            string firstName = Path.GetFileNameWithoutExtension(firstOutput);
            string prefix = firstName.Substring(0, firstName.LastIndexOf('_') + 1);
            string[] files;
            try
            {
                files = Directory.GetFiles(ToFullPath(folder));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return $"'{sheet}' was not extracted: the files in '{folder}' could not be listed: {error.Message}";
            }

            bool belongsToSheet = false;
            string unknownOutput = null;
            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                if (!IsNumberedOutput(name, prefix))
                {
                    continue;
                }

                string output = $"{folder}/{name}";
                if (SpriteOutputSource.IsFrom(output, sheet, out string otherSource, out _))
                {
                    belongsToSheet = true;
                }
                else if (otherSource != null)
                {
                    return $"'{sheet}' was not extracted: '{output}' holds a sprite from '{otherSource}'. Use another output folder or naming prefix.";
                }
                else
                {
                    unknownOutput ??= output;
                }
            }
            if (belongsToSheet || unknownOutput == null)
            {
                return null;
            }

            bool writes = overwriteExisting;
            int requestCount = requests.Count;
            for (int i = 0; !writes && i < requestCount; ++i)
            {
                writes = !File.Exists(ToFullPath(requests[i].OutputAssetPath));
            }

            return writes ? DescribeRefusedOverwrite(sheet, unknownOutput, null) : null;
        }

        private static bool IsNumberedOutput(string fileName, string prefix)
        {
            const string Extension = ".png";
            int prefixLength = prefix.Length;
            int numberEnd = fileName.Length - Extension.Length;
            if (
                numberEnd <= prefixLength
                || !fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || !fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            )
            {
                return false;
            }

            for (int i = prefixLength; i < numberEnd; ++i)
            {
                if (fileName[i] is < '0' or > '9')
                {
                    return false;
                }
            }

            return true;
        }

        private static string DescribeRefusedOverwrite(
            string sheet,
            string output,
            string otherSource
        )
        {
            return otherSource != null
                ? $"'{sheet}' was not extracted to '{output}': that file holds a sprite from '{otherSource}'. Use another output folder or naming prefix."
                : $"'{sheet}' was not extracted to '{output}': nothing shows that this file came from the sheet. Files from older versions of this tool, and files that another program saved, have no record of their sheet. Use another output folder or naming prefix, or move the old files away.";
        }

        private static bool IsSameSprite(
            SpriteSheetExtractionRequest first,
            SpriteSheetExtractionRequest second
        )
        {
            return first.SourceRect.Equals(second.SourceRect)
                && string.Equals(
                    first.SourceAssetPath,
                    second.SourceAssetPath,
                    StringComparison.Ordinal
                );
        }

        private static bool Validate(
            SpriteSheetExtractionRequest request,
            SpriteSheetExtractionResult result
        )
        {
            if (
                request == null
                || string.IsNullOrWhiteSpace(request.SourceAssetPath)
                || string.IsNullOrWhiteSpace(request.OutputAssetPath)
                || !IsSafeAssetPath(request.SourceAssetPath)
                || !IsSafeAssetPath(request.OutputAssetPath)
                || !request.OutputAssetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || !AssetDatabase.IsValidFolder(
                    Path.GetDirectoryName(request.OutputAssetPath)?.SanitizePath()
                )
            )
            {
                result.AddError("Extraction request has invalid asset paths.");
                return false;
            }

            Rect rect = request.SourceRect;
            Vector2 position = rect.position;
            Vector2 size = rect.size;
            if (
                !WallMath.IsFinite(position)
                || !WallMath.IsFinite(size)
                || rect.width <= 0f
                || rect.height <= 0f
            )
            {
                result.AddError($"Invalid sprite rectangle for '{request.SourceAssetPath}'.");
                return false;
            }

            if (AssetImporter.GetAtPath(request.SourceAssetPath) is not TextureImporter)
            {
                result.AddError($"Source is not a texture: '{request.SourceAssetPath}'.");
                return false;
            }

            return true;
        }

        private static bool HasUsableImport(
            SpriteSheetExtractionRequest request,
            SpriteSheetExtractionResult result
        )
        {
            string problem = DescribeUnusableImport(request);
            if (problem == null)
            {
                return true;
            }

            result.AddError(
                $"'{request.SourceAssetPath}' was not extracted to '{request.OutputAssetPath}': {problem}"
            );
            return false;
        }

        /// <summary>Explains why the imported sheet cannot give the exact pixels of a sprite, or returns null.</summary>
        private static string DescribeUnusableImport(SpriteSheetExtractionRequest request)
        {
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(request.SourceAssetPath);
            if (imported == null)
            {
                return "Unity could not load the texture.";
            }

            int width = imported.width;
            int height = imported.height;
            Rect rect = request.SourceRect;
            // An import that shrinks a sheet can leave part of one pixel outside the texture.
            if (
                rect.xMin <= -1f
                || rect.yMin <= -1f
                || width + 1f <= rect.xMax
                || height + 1f <= rect.yMax
            )
            {
                return $"the rectangle at {rect.x}, {rect.y} of {rect.width}x{rect.height} pixels lies outside the texture, which is {width}x{height} pixels now. Find the sprites of the sheet again.";
            }

            TextureImporter importer = (TextureImporter)
                AssetImporter.GetAtPath(request.SourceAssetPath);
            if (
                SourceImageFile.IsImportedInFull(importer, imported)
                || CanReadFile(request.SourceAssetPath, importer)
            )
            {
                return null;
            }

            importer.GetSourceTextureWidthAndHeight(out int sourceWidth, out int sourceHeight);
            return $"Unity imported it as {width}x{height} pixels in the format {imported.format}, and the file has {sourceWidth}x{sourceHeight} pixels, so the sprite would lose quality. Only PNG and JPEG sheets with their own alpha are read from the file. In the import settings, set Texture Type to Sprite, Max Size to {Mathf.Max(sourceWidth, sourceHeight)} or more, Non-Power of 2 to None and Format to RGBA 32 bit, also for the current platform. Then find its sprites again.";
        }

        /// <summary>Whether a file holds the pixels that Unity shows, before resizing and compression.</summary>
        private static bool CanReadFile(string assetPath, TextureImporter importer)
        {
            return importer.textureType is TextureImporterType.Sprite or TextureImporterType.Default
                && SourceImageFile.CanDecode(assetPath)
                && SourceImageFile.ImportsSourceAlpha(importer);
        }

        private static void AddWarning(string warning, SpriteSheetExtractionResult result)
        {
            if (warning != null)
            {
                result.AddWarning(warning);
            }
        }

        private static bool HasImageExtension(string assetPath)
        {
            foreach (string extension in ImageFileExtensions)
            {
                if (assetPath.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSafeAssetPath(string assetPath)
        {
            bool underAssets = assetPath.StartsWith("Assets/", StringComparison.Ordinal);
            bool underPackages = assetPath.StartsWith("Packages/", StringComparison.Ordinal);
            if ((!underAssets && !underPackages) || 0 <= assetPath.IndexOf('\\'))
            {
                return false;
            }

            try
            {
                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string assetRoot = Path.GetFullPath(
                    Path.Combine(projectRoot, underAssets ? "Assets" : "Packages")
                );
                string candidate = Path.GetFullPath(ToFullPath(assetPath));
                return candidate.StartsWith(
                    assetRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                );
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Adds the files a source path can name, even when the rest of its request is invalid.</summary>
        private static void AddSourceFiles(string assetPath, HashSet<string> files)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                return;
            }

            try
            {
                string normalized = assetPath.SanitizePath();
                files.Add(Path.GetFullPath(ToFullPath(normalized)));
                files.Add(Path.GetFullPath(SourceImageFile.ToPhysicalPath(normalized)));
            }
            catch (Exception)
            {
                // A path the file system refuses cannot name a file that an output could replace.
            }
        }

        private static string ToFullPath(string assetPath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, assetPath);
        }

        private static bool TryReadSource(
            string assetPath,
            Dictionary<string, bool> readability,
            SpriteSheetExtractionResult result,
            ref SourcePixels source
        )
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (
                source != null
                && string.Equals(source.AssetPath, assetPath, StringComparison.Ordinal)
                && (source.Error != null || source.HasSizeOf(texture))
            )
            {
                return HasPixels(source, result);
            }

            source = null;
            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            _ = readability.TryAdd(assetPath, importer.isReadable);
            if (
                texture != null
                && !SourceImageFile.IsImportedInFull(importer, texture)
                && CanReadFile(assetPath, importer)
            )
            {
                source = ReadSourceFile(assetPath, importer, texture);
                return HasPixels(source, result);
            }

            if (texture != null && !importer.isReadable)
            {
                int width = texture.width;
                int height = texture.height;
                importer.isReadable = true;
                importer.SaveAndReimport();
                texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                // The reimport also reads a file that changed on disk. At the same size every rectangle still fits.
                if (
                    texture == null
                    || texture.width != width
                    || texture.height != height
                    || !SourceImageFile.IsImportedInFull(importer, texture)
                )
                {
                    source = new SourcePixels(
                        assetPath,
                        $"The image file at '{assetPath}' changed after its import, so the sprite rectangles no longer match it. Find its sprites and extract again."
                    );
                    return HasPixels(source, result);
                }
            }
            if (texture == null)
            {
                result.AddError($"Failed to load '{assetPath}'.");
                return false;
            }
            if (texture.width <= 0 || texture.height <= 0)
            {
                result.AddError($"Source texture has no pixels: '{assetPath}'.");
                return false;
            }

            source = new SourcePixels(
                assetPath,
                texture.GetPixels32(),
                texture.width,
                texture.height,
                Vector2.one,
                null
            );
            return true;
        }

        private static bool HasPixels(SourcePixels source, SpriteSheetExtractionResult result)
        {
            if (source.Error == null)
            {
                return true;
            }

            result.AddError(source.Error);
            return false;
        }

        private static SourcePixels ReadSourceFile(
            string assetPath,
            TextureImporter importer,
            Texture2D imported
        )
        {
            if (
                !SourceImageFile.TryDecode(
                    assetPath,
                    out Texture2D decoded,
                    out byte[] encoded,
                    out string error
                )
            )
            {
                return new SourcePixels(assetPath, error);
            }

            try
            {
                importer.GetSourceTextureWidthAndHeight(out int width, out int height);
                return decoded.width == width && decoded.height == height
                    ? new SourcePixels(
                        assetPath,
                        decoded.GetPixels32(),
                        width,
                        height,
                        new Vector2((float)width / imported.width, (float)height / imported.height),
                        encoded
                    )
                    : new SourcePixels(
                        assetPath,
                        $"The image file at '{assetPath}' changed size after its import, so the sprite rectangles no longer match it. Reimport it and extract again."
                    );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }
        }

        private static bool TryWrite(
            SpriteSheetExtractionRequest request,
            Dictionary<string, bool> readability,
            SpriteSheetExtractionResult result,
            bool overwriteExisting,
            ref SourcePixels source,
            out bool skipped
        )
        {
            try
            {
                if (!TryReadSource(request.SourceAssetPath, readability, result, ref source))
                {
                    skipped = false;
                    return false;
                }

                Rect rect = source.ScaleRect(request.SourceRect);
                int x = Mathf.Clamp(Mathf.FloorToInt(rect.x), 0, source.Width - 1);
                int y = Mathf.Clamp(Mathf.FloorToInt(rect.y), 0, source.Height - 1);
                int width = Mathf.Clamp(Mathf.FloorToInt(rect.width), 1, source.Width - x);
                int height = Mathf.Clamp(Mathf.FloorToInt(rect.height), 1, source.Height - y);

                Texture2D extracted = new(width, height, TextureFormat.RGBA32, false);
                try
                {
                    using PooledArray<Color32> pixelsLease = SystemArrayPool<Color32>.Get(
                        checked(width * height),
                        out Color32[] pixels
                    );
                    SpriteSheetExtractor.CopyPixelRows(
                        source.Pixels,
                        source.Width,
                        x,
                        y,
                        width,
                        height,
                        pixels
                    );
                    SpriteSheetExtractor.ApplyPixelBuffer(extracted, width, height, pixels);
                    byte[] bytes = SpriteOutputSource.Stamp(
                        SourceImageFile.WithSourceGamma(extracted.EncodeToPNG(), source.Encoded),
                        request.SourceAssetPath,
                        SpriteSheetRegion.Describe(request.SourceAssetPath, request.SourceRect)
                    );
                    if (bytes == null)
                    {
                        result.AddError($"Failed to encode '{request.SourceAssetPath}'.");
                        skipped = false;
                        return false;
                    }

                    string outputPath = ToFullPath(request.OutputAssetPath);
                    if (overwriteExisting)
                    {
                        if (!DurableFile.TryWriteAllBytes(outputPath, bytes, out Exception error))
                        {
                            result.AddError(
                                $"Failed to write '{request.OutputAssetPath}': {error.Message}"
                            );
                            skipped = false;
                            return false;
                        }
                    }
                    else
                    {
                        string stagedPath = Path.Combine(
                            Path.GetDirectoryName(outputPath),
                            Path.GetRandomFileName()
                        );
                        bool stagedOwned = false;
                        bool outputOccupied = false;
                        bool cleanupFailed = false;
                        try
                        {
                            using (
                                FileStream stream = new(
                                    stagedPath,
                                    FileMode.CreateNew,
                                    FileAccess.Write,
                                    FileShare.None
                                )
                            )
                            {
                                stagedOwned = true;
                                stream.Write(bytes, 0, bytes.Length);
                                DurableFileSync.FlushFileData(stream);
                            }

                            if (
                                TryPublishNewFile(
                                    stagedPath,
                                    outputPath,
                                    out Exception publishCleanupWarning
                                )
                            )
                            {
                                stagedOwned = publishCleanupWarning != null;
                                if (publishCleanupWarning != null)
                                {
                                    result.AddError(publishCleanupWarning.Message);
                                }
                            }
                            else
                            {
                                outputOccupied = true;
                            }
                        }
                        finally
                        {
                            if (stagedOwned)
                            {
                                try
                                {
                                    File.Delete(stagedPath);
                                }
                                catch (Exception cleanupError)
                                {
                                    result.AddError(
                                        $"Failed to remove temporary extraction file '{stagedPath}': {cleanupError.Message}"
                                    );
                                    cleanupFailed = true;
                                }
                            }
                        }
                        if (outputOccupied)
                        {
                            skipped = !cleanupFailed;
                            return false;
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(extracted);
                }

                skipped = false;
                return true;
            }
            catch (Exception error)
            {
                result.AddError($"Failed to extract '{request.SourceAssetPath}': {error.Message}");
                skipped = false;
                return false;
            }
        }

        private static void ApplyImportSettings(
            SpriteSheetExtractionRequest request,
            Vector2 scale,
            bool sourceWasReadable,
            SpriteSheetExtractionResult result
        )
        {
            if (
                AssetImporter.GetAtPath(request.SourceAssetPath) is not TextureImporter source
                || AssetImporter.GetAtPath(request.OutputAssetPath)
                    is not TextureImporter destination
            )
            {
                result.AddError($"Failed to load importers for '{request.OutputAssetPath}'.");
                return;
            }

            destination.textureType = TextureImporterType.Sprite;
            destination.spriteImportMode = SpriteImportMode.Single;
            destination.spritePixelsPerUnit = source.spritePixelsPerUnit;
            destination.filterMode = source.filterMode;
            destination.textureCompression = source.textureCompression;
            destination.wrapMode = source.wrapMode;
            destination.mipmapEnabled = source.mipmapEnabled;
            destination.ignorePngGamma = source.ignorePngGamma;
            destination.isReadable = sourceWasReadable;

            TextureImporterSettings settings = new();
            destination.ReadTextureSettings(settings);
            settings.spritePivot = request.Pivot;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.alphaIsTransparency = source.alphaIsTransparency;
            settings.spriteBorder = scale.Equals(Vector2.one)
                ? request.Border
                : new Vector4(
                    Mathf.Round(request.Border.x * scale.x),
                    Mathf.Round(request.Border.y * scale.y),
                    Mathf.Round(request.Border.z * scale.x),
                    Mathf.Round(request.Border.w * scale.y)
                );
            destination.SetTextureSettings(settings);
            destination.spritePivot = request.Pivot;
            try
            {
                TextureImporterPlatformSettings platform =
                    source.GetDefaultPlatformTextureSettings();
                if (!string.IsNullOrWhiteSpace(platform.name))
                {
                    destination.SetPlatformTextureSettings(platform);
                }
            }
            catch (Exception error)
            {
                result.AddError(
                    $"Failed to copy platform settings for '{request.OutputAssetPath}': {error.Message}"
                );
            }

            destination.SaveAndReimport();
        }

        /// <summary>
        /// The pixels of one sheet and how many of them make one pixel of the imported texture, or an error.
        /// </summary>
        private sealed class SourcePixels
        {
            internal readonly string AssetPath;
            internal readonly Color32[] Pixels;
            internal readonly int Width;
            internal readonly int Height;
            internal readonly Vector2 Scale;
            internal readonly byte[] Encoded;
            internal readonly string Error;

            internal SourcePixels(string assetPath, string error)
            {
                AssetPath = assetPath;
                Error = error;
            }

            internal SourcePixels(
                string assetPath,
                Color32[] pixels,
                int width,
                int height,
                Vector2 scale,
                byte[] encoded
            )
            {
                AssetPath = assetPath;
                Pixels = pixels;
                Width = width;
                Height = height;
                Scale = scale;
                Encoded = encoded;
            }

            /// <summary>Whether the callback of the caller left the import at the size of these pixels.</summary>
            internal bool HasSizeOf(Texture2D imported)
            {
                return imported != null
                    && Mathf.RoundToInt(Width / Scale.x) == imported.width
                    && Mathf.RoundToInt(Height / Scale.y) == imported.height;
            }

            internal Rect ScaleRect(Rect rect)
            {
                return Scale.Equals(Vector2.one)
                    ? rect
                    : Rect.MinMaxRect(
                        Mathf.Round(rect.xMin * Scale.x),
                        Mathf.Round(rect.yMin * Scale.y),
                        Mathf.Round(rect.xMax * Scale.x),
                        Mathf.Round(rect.yMax * Scale.y)
                    );
            }
        }
    }
#endif
}
