// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Utils;
    using ResizeAlgorithm = TextureResizerWizard.ResizeAlgorithm;

    /// <summary>
    /// Resizes PNG texture assets from explicit editor inputs.
    /// </summary>
    public static class TextureResizerAPI
    {
        private const int MaxTextureSize = 16384;
        private const string SlicesProperty = "m_SpriteSheet.m_Sprites";
        private const string SliceRectProperty = "m_Rect";

        /// <summary>
        /// Resizes selected PNG textures and textures found under the supplied asset folders.
        /// </summary>
        /// <remarks>
        /// Sizes and pixels come from the PNG files, so import size limits and compression do not reduce the
        /// result. A 16-bit PNG is not overwritten, because the result has 8 bits per channel. A file in the
        /// output folder that is known to come from another source is kept. A file with sprite slices is not
        /// overwritten with another size, because the slices keep theirs. One slice that covers the whole
        /// image, which newer editors make for each new sprite, gets the new size. A dry run leaves
        /// textures, importers, and files unchanged. A real run writes PNG files, which Unity Undo cannot fully
        /// reverse. A failed or canceled run may leave earlier textures resized.
        /// </remarks>
        /// <param name="selectedTextures">Textures to resize directly.</param>
        /// <param name="sourceFolderAssetPaths">Asset folders to scan; null or empty entries are skipped.</param>
        /// <param name="numResizes">Number of resize passes.</param>
        /// <param name="scalingResizeAlgorithm">Pixel scaling algorithm.</param>
        /// <param name="pixelsPerUnit">Scale denominator in pixels.</param>
        /// <param name="widthMultiplier">Width growth multiplier.</param>
        /// <param name="heightMultiplier">Height growth multiplier.</param>
        /// <param name="outputDirAssetPath">Destination asset folder, or null to overwrite sources.</param>
        /// <param name="dryRun">Whether to preview without changing assets.</param>
        /// <returns>True when processing completes without errors or cancellation.</returns>
        public static bool TryResizeTextures(
            IReadOnlyCollection<Texture2D> selectedTextures,
            IReadOnlyCollection<string> sourceFolderAssetPaths,
            int numResizes,
            ResizeAlgorithm scalingResizeAlgorithm,
            int pixelsPerUnit,
            float widthMultiplier,
            float heightMultiplier,
            string outputDirAssetPath,
            bool dryRun
        )
        {
            try
            {
                return TryResizeTexturesCore(
                    selectedTextures,
                    sourceFolderAssetPaths,
                    numResizes,
                    scalingResizeAlgorithm,
                    pixelsPerUnit,
                    widthMultiplier,
                    heightMultiplier,
                    outputDirAssetPath,
                    dryRun
                );
            }
            catch (Exception error)
            {
                Debug.LogError($"Texture resizing failed. {error}");
                return false;
            }
        }

        private static bool TryResizeTexturesCore(
            IReadOnlyCollection<Texture2D> selectedTextures,
            IReadOnlyCollection<string> sourceFolderAssetPaths,
            int numResizes,
            ResizeAlgorithm scalingResizeAlgorithm,
            int pixelsPerUnit,
            float widthMultiplier,
            float heightMultiplier,
            string outputDirAssetPath,
            bool dryRun
        )
        {
            if (
                numResizes <= 0
                || pixelsPerUnit <= 0
                || widthMultiplier <= 0f
                || heightMultiplier <= 0f
                || float.IsNaN(widthMultiplier)
                || float.IsNaN(heightMultiplier)
                || float.IsInfinity(widthMultiplier)
                || float.IsInfinity(heightMultiplier)
            )
            {
                Debug.LogError("Resize settings produce an invalid texture size.");
                return false;
            }

            if (
                scalingResizeAlgorithm != ResizeAlgorithm.Bilinear
                && scalingResizeAlgorithm != ResizeAlgorithm.Point
            )
            {
                Debug.LogError($"The resize algorithm is invalid: {scalingResizeAlgorithm}.");
                return false;
            }

            if (outputDirAssetPath != null)
            {
                outputDirAssetPath = outputDirAssetPath.SanitizePath();
                if (
                    string.IsNullOrWhiteSpace(outputDirAssetPath)
                    || !(
                        string.Equals(outputDirAssetPath, "Assets", StringComparison.Ordinal)
                        || outputDirAssetPath.StartsWith("Assets/", StringComparison.Ordinal)
                    )
                    || !AssetDatabase.IsValidFolder(outputDirAssetPath)
                )
                {
                    Debug.LogError($"The output folder is invalid: {outputDirAssetPath}.");
                    return false;
                }
            }

            using PooledResource<List<Texture2D>> texturesResource = Buffers<Texture2D>.List.Get(
                out List<Texture2D> textures
            );
            if (selectedTextures != null)
            {
                foreach (Texture2D texture in selectedTextures.AsValueEnumerableRequired())
                {
                    textures.Add(texture);
                }
            }

            using PooledResource<HashSet<string>> sourcePathsResource = Buffers<string>.HashSet.Get(
                out HashSet<string> sourcePaths
            );
            if (sourceFolderAssetPaths != null)
            {
                foreach (string path in sourceFolderAssetPaths.AsValueEnumerableRequired())
                {
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        continue;
                    }

                    string normalizedPath = path.SanitizePath();
                    if (!AssetDatabase.IsValidFolder(normalizedPath))
                    {
                        Debug.LogError($"The source folder is invalid: {path}.");
                        return false;
                    }

                    _ = sourcePaths.Add(normalizedPath);
                }
            }

            int sourcePathCount = sourcePaths.Count;
            if (0 < sourcePathCount)
            {
                string[] sourceFolders = new string[sourcePathCount];
                sourcePaths.CopyTo(sourceFolders);
                foreach (string guid in AssetDatabase.FindAssets("t:texture2D", sourceFolders))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        continue;
                    }

                    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    if (texture != null)
                    {
                        textures.Add(texture);
                    }
                }
            }

            using PooledResource<HashSet<Texture2D>> distinctResource =
                Buffers<Texture2D>.HashSet.Get(out HashSet<Texture2D> distinct);
            using PooledResource<List<Texture2D>> orderedResource = Buffers<Texture2D>.List.Get(
                out List<Texture2D> ordered
            );
            foreach (Texture2D t in textures)
            {
                if (t == null)
                {
                    continue;
                }

                if (distinct.Add(t))
                {
                    ordered.Add(t);
                }
            }

            ordered.Sort(UnityObjectNameComparer<Texture2D>.Instance);
            textures.Clear();
            textures.AddRange(ordered);

            if (textures.Count <= 0)
            {
                return true;
            }

            int processed = 0;
            int resized = 0;
            int skippedWrongExt = 0;
            int skippedZeroDelta = 0;
            int errors = 0;
            bool anyChanges = false;
            bool canceled = false;

            using PooledResource<HashSet<string>> destinationPathsResource = SetBuffers<string>
                .GetHashSetPool(StringComparer.OrdinalIgnoreCase)
                .Get(out HashSet<string> destinationPaths);
            foreach (Texture2D texture in textures)
            {
                if (texture == null)
                {
                    continue;
                }

                string assetPath = AssetDatabase.GetAssetPath(texture);
                if (
                    string.IsNullOrWhiteSpace(assetPath)
                    || !string.Equals(
                        Path.GetExtension(assetPath),
                        ".png",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    continue;
                }

                if (
                    outputDirAssetPath == null
                    && !assetPath.StartsWith("Assets/", StringComparison.Ordinal)
                )
                {
                    Debug.LogError($"Cannot overwrite a texture outside Assets: {assetPath}.");
                    return false;
                }

                if (AssetImporter.GetAtPath(assetPath) is not TextureImporter sourceImporter)
                {
                    continue;
                }

                sourceImporter.GetSourceTextureWidthAndHeight(
                    out int sourceWidth,
                    out int sourceHeight
                );
                if (
                    !TryComputeFinalSize(
                        sourceWidth,
                        sourceHeight,
                        numResizes,
                        pixelsPerUnit,
                        widthMultiplier,
                        heightMultiplier,
                        out _,
                        out _
                    )
                )
                {
                    Debug.LogError("Resize settings produce an invalid texture size.");
                    return false;
                }

                if (outputDirAssetPath == null)
                {
                    continue;
                }

                string destinationPath = Path.Combine(
                        outputDirAssetPath,
                        Path.GetFileName(assetPath)
                    )
                    .SanitizePath();
                if (!destinationPaths.Add(destinationPath))
                {
                    Debug.LogError(
                        $"Multiple textures would write to the same output: {destinationPath}."
                    );
                    return false;
                }
            }

            try
            {
                using (AssetDatabaseBatchHelper.BeginBatch(refreshOnDispose: false))
                {
                    for (int idx = 0; idx < textures.Count; ++idx)
                    {
                        Texture2D texture = textures[idx];
                        if (texture == null)
                        {
                            continue;
                        }

                        string assetPath = AssetDatabase.GetAssetPath(texture);
                        if (string.IsNullOrWhiteSpace(assetPath))
                        {
                            continue;
                        }

                        // Only process PNGs by default to avoid corrupting non-PNG assets.
                        if (
                            !string.Equals(
                                Path.GetExtension(assetPath),
                                ".png",
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                        {
                            ++skippedWrongExt;
                            continue;
                        }

                        bool cancel = Utils.EditorUi.CancelableProgress(
                            "Resizing Textures",
                            $"Processing {texture.name} ({idx + 1}/{textures.Count})",
                            (float)(idx + 1) / textures.Count
                        );
                        if (cancel)
                        {
                            canceled = true;
                            break;
                        }

                        ++processed;

                        TextureImporter tImporter =
                            AssetImporter.GetAtPath(assetPath) as TextureImporter;
                        if (tImporter == null)
                        {
                            continue;
                        }

                        Texture2D scratch = null;
                        try
                        {
                            tImporter.GetSourceTextureWidthAndHeight(out int origW, out int origH);
                            byte[] sourceBytes = null;
                            if (!dryRun)
                            {
                                if (
                                    !SourceImageFile.TryDecode(
                                        assetPath,
                                        out scratch,
                                        out sourceBytes,
                                        out string decodeError
                                    )
                                )
                                {
                                    ++errors;
                                    Debug.LogError(
                                        $"Failed to resize {texture.name}. {decodeError}"
                                    );
                                    continue;
                                }

                                origW = scratch.width;
                                origH = scratch.height;
                            }

                            if (
                                !TryComputeFinalSize(
                                    origW,
                                    origH,
                                    numResizes,
                                    pixelsPerUnit,
                                    widthMultiplier,
                                    heightMultiplier,
                                    out int targetW,
                                    out int targetH
                                )
                            )
                            {
                                ++errors;
                                Debug.LogError(
                                    $"Resize settings produce an invalid size for {texture.name}."
                                );
                                continue;
                            }

                            targetW = Mathf.Clamp(targetW, 1, MaxTextureSize);
                            targetH = Mathf.Clamp(targetH, 1, MaxTextureSize);

                            if (targetW == origW && targetH == origH)
                            {
                                ++skippedZeroDelta;
                                continue;
                            }

                            string finalAssetPath = assetPath;
                            if (outputDirAssetPath != null)
                            {
                                string fileName = Path.GetFileName(assetPath);
                                finalAssetPath = Path.Combine(outputDirAssetPath, fileName)
                                    .SanitizePath();
                            }

                            string fullDest = ToFullPath(finalAssetPath);
                            bool inPlace = string.Equals(
                                finalAssetPath,
                                assetPath,
                                StringComparison.OrdinalIgnoreCase
                            );
                            bool replacesFile = !inPlace && File.Exists(fullDest);
                            if (
                                replacesFile
                                && SpriteOutputSource.TryGetOther(
                                    finalAssetPath,
                                    assetPath,
                                    out string otherSource
                                )
                            )
                            {
                                ++errors;
                                Debug.LogError(
                                    $"'{finalAssetPath}' was not overwritten: it was made from '{otherSource}', not from the whole of '{assetPath}'. Use another output folder."
                                );
                                continue;
                            }

                            if (
                                IsSlicedAtAnotherSize(
                                    finalAssetPath,
                                    targetW,
                                    targetH,
                                    out TextureImporter wholeImageSlice
                                )
                            )
                            {
                                ++errors;
                                Debug.LogError(
                                    $"'{finalAssetPath}' was not overwritten: its sprite slices would no longer fit a size of {targetW}x{targetH}. Use another output folder and slice the result."
                                );
                                continue;
                            }

                            if (
                                replacesFile
                                && !SpriteOutputSource.IsFrom(
                                    finalAssetPath,
                                    assetPath,
                                    out _,
                                    out _
                                )
                            )
                            {
                                Debug.LogWarning(
                                    $"'{finalAssetPath}' does not say which source it was made from. The result of '{assetPath}' replaces it."
                                );
                            }

                            if (
                                SourceImageFile.HasSixteenBitChannels(
                                    sourceBytes ?? SourceImageFile.ReadHeader(assetPath)
                                )
                            )
                            {
                                if (inPlace)
                                {
                                    ++errors;
                                    Debug.LogError(
                                        $"'{assetPath}' was not overwritten: {SourceImageFile.SixteenBitLoss}. Use an output folder instead."
                                    );
                                    continue;
                                }

                                Debug.LogWarning(
                                    $"'{assetPath}' is resized with less color depth: {SourceImageFile.SixteenBitLoss}."
                                );
                            }

                            if (dryRun)
                            {
                                Debug.Log(
                                    $"[DryRun] Would resize {texture.name} to [{targetW}x{targetH}]"
                                );
                                ++resized;
                                continue;
                            }

                            switch (scalingResizeAlgorithm)
                            {
                                case ResizeAlgorithm.Bilinear:
                                    TextureScale.Bilinear(scratch, targetW, targetH);
                                    break;
                                case ResizeAlgorithm.Point:
                                    TextureScale.Point(scratch, targetW, targetH);
                                    break;
                                default:
                                    ++errors;
                                    continue;
                            }

                            byte[] bytes = SourceImageFile.WithSourceGamma(
                                scratch.EncodeToPNG(),
                                sourceBytes
                            );
                            bytes = inPlace
                                ? SpriteOutputSource.KeepStamp(bytes, assetPath)
                                : SpriteOutputSource.Stamp(bytes, assetPath, string.Empty);
                            if (bytes == null || bytes.Length == 0)
                            {
                                ++errors;
                                Debug.LogError($"Failed to encode resized texture {texture.name}.");
                                continue;
                            }

                            if (
                                wholeImageSlice != null
                                && !ImportSettingsSave.CanSave(
                                    wholeImageSlice,
                                    out string settingsError
                                )
                            )
                            {
                                ++errors;
                                Debug.LogError(
                                    $"'{finalAssetPath}' was not overwritten: its sprite could not get the new size. {settingsError}"
                                );
                                continue;
                            }

                            if (
                                !DurableFile.TryWriteAllBytes(
                                    fullDest,
                                    bytes,
                                    out Exception writeError
                                )
                            )
                            {
                                ++errors;
                                Debug.LogError($"Failed to resize {texture.name}. {writeError}");
                                continue;
                            }

                            anyChanges = true;
                            if (
                                wholeImageSlice != null
                                && !TryResizeSlice(
                                    wholeImageSlice,
                                    targetW,
                                    targetH,
                                    out string sliceError
                                )
                            )
                            {
                                ++errors;
                                Debug.LogError(
                                    $"'{finalAssetPath}' was resized, but its sprite kept the old size. {sliceError}"
                                );
                                continue;
                            }

                            ++resized;
                            Debug.Log(
                                $"Resized {texture.name} from [{origW}x{origH}] to [{targetW}x{targetH}]"
                            );
                        }
                        catch (Exception e)
                        {
                            ++errors;
                            Debug.LogError($"Failed to resize {texture.name}. {e}");
                        }
                        finally
                        {
                            if (scratch != null)
                            {
                                UnityEngine.Object.DestroyImmediate(scratch);
                            }
                        }
                    }
                }
            }
            finally
            {
                Utils.EditorUi.ClearProgress();
            }

            if (anyChanges)
            {
                AssetDatabase.Refresh();
            }

            Debug.Log(
                $"Summary: processed={processed}, resized={(dryRun ? "planned:" : string.Empty)}{resized}, skippedExt={skippedWrongExt}, skippedNoChange={skippedZeroDelta}, errors={errors}"
            );
            return errors == 0 && !canceled;
        }

        /*
            The rectangles of a sliced sheet are in pixels of the file, so they are wrong after it changes size.
            Since Unity 2023.1 every new sprite is a sheet, and 6000.6 gives it one slice of the whole image. That
            slice says nothing about the pixels, so it can follow the image.
        */
        private static bool IsSlicedAtAnotherSize(
            string assetPath,
            int width,
            int height,
            out TextureImporter wholeImageSlice
        )
        {
            if (
                AssetImporter.GetAtPath(assetPath)
                is not TextureImporter
                {
                    textureType: TextureImporterType.Sprite,
                    spriteImportMode: SpriteImportMode.Multiple
                } importer
            )
            {
                wholeImageSlice = null;
                return false;
            }

            importer.GetSourceTextureWidthAndHeight(out int currentWidth, out int currentHeight);
            if (currentWidth == width && currentHeight == height)
            {
                wholeImageSlice = null;
                return false;
            }

            using SerializedObject serialized = new(importer);
            SerializedProperty slices = serialized.FindProperty(SlicesProperty);
            int sliceCount = slices is { isArray: true } ? slices.arraySize : -1;
            if (sliceCount == 1)
            {
                Rect slice = slices
                    .GetArrayElementAtIndex(0)
                    .FindPropertyRelative(SliceRectProperty)
                    .rectValue;
                if (
                    slice.xMin <= 0f
                    && slice.yMin <= 0f
                    && currentWidth <= slice.xMax
                    && currentHeight <= slice.yMax
                )
                {
                    wholeImageSlice = importer;
                    return false;
                }
            }

            wholeImageSlice = null;
            return sliceCount != 0;
        }

        private static bool TryResizeSlice(
            TextureImporter importer,
            int width,
            int height,
            out string error
        )
        {
            using SerializedObject serialized = new(importer);
            serialized
                .FindProperty(SlicesProperty)
                .GetArrayElementAtIndex(0)
                .FindPropertyRelative(SliceRectProperty)
                .rectValue = new Rect(0f, 0f, width, height);
            _ = serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(importer);
            return ImportSettingsSave.TrySave(
                importer,
                reimport: false,
                settingsChanged: true,
                out error
            );
        }

        private static bool TryComputeFinalSize(
            int startWidth,
            int startHeight,
            int passes,
            int pixelsPerUnit,
            float widthMultiplier,
            float heightMultiplier,
            out int width,
            out int height
        )
        {
            if (
                startWidth <= 0
                || startHeight <= 0
                || passes <= 0
                || pixelsPerUnit <= 0
                || widthMultiplier <= 0f
                || heightMultiplier <= 0f
                || float.IsNaN(widthMultiplier)
                || float.IsNaN(heightMultiplier)
                || float.IsInfinity(widthMultiplier)
                || float.IsInfinity(heightMultiplier)
            )
            {
                width = startWidth;
                height = startHeight;
                return false;
            }

            int candidateWidth = startWidth;
            int candidateHeight = startHeight;
            for (int i = 0; i < passes; ++i)
            {
                if (MaxTextureSize <= candidateWidth && MaxTextureSize <= candidateHeight)
                {
                    break;
                }

                double extraWidth =
                    candidateWidth < MaxTextureSize
                        ? Math.Round(candidateWidth / (pixelsPerUnit * widthMultiplier))
                        : 0d;
                double extraHeight =
                    candidateHeight < MaxTextureSize
                        ? Math.Round(candidateHeight / (pixelsPerUnit * heightMultiplier))
                        : 0d;

                if (extraWidth == 0d && extraHeight == 0d)
                {
                    break;
                }

                if (
                    int.MaxValue - candidateWidth < extraWidth
                    || int.MaxValue - candidateHeight < extraHeight
                )
                {
                    width = candidateWidth;
                    height = candidateHeight;
                    return false;
                }

                candidateWidth = (int)Math.Min(MaxTextureSize, candidateWidth + extraWidth);
                candidateHeight = (int)Math.Min(MaxTextureSize, candidateHeight + extraHeight);
            }

            width = candidateWidth;
            height = candidateHeight;
            return true;
        }

        private static string ToFullPath(string assetPath)
        {
            string projectRoot = Application.dataPath.Substring(
                0,
                Application.dataPath.Length - "Assets".Length
            );
            return Path.Combine(projectRoot, assetPath).SanitizePath();
        }
    }
#endif
}
