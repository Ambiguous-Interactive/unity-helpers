// MIT License - Copyright (c) 2026 wallstop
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
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Discovers sprite textures for cropping without opening an editor window.
    /// </summary>
    public static class SpriteCropperAPI
    {
        private const string CroppedPrefix = "Cropped_";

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
        /// Finds single-sprite images and separately reports multi-sprite images under project folders.
        /// </summary>
        public static bool TryFind(
            IReadOnlyList<string> inputFolders,
            string spriteNameRegex,
            List<string> singleSpritePaths,
            List<string> multiSpritePaths,
            out string error
        )
        {
            if (
                singleSpritePaths == null
                || multiSpritePaths == null
                || ReferenceEquals(singleSpritePaths, multiSpritePaths)
            )
            {
                error = "Separate output lists are required.";
                return false;
            }

            singleSpritePaths.Clear();
            multiSpritePaths.Clear();
            if (inputFolders == null || inputFolders.Count == 0)
            {
                error = "At least one input folder is required.";
                return false;
            }

            Regex nameFilter;
            try
            {
                nameFilter = string.IsNullOrWhiteSpace(spriteNameRegex)
                    ? null
                    : new Regex(
                        spriteNameRegex,
                        RegexOptions.Compiled | RegexOptions.CultureInvariant,
                        TimeSpan.FromSeconds(1)
                    );
            }
            catch (ArgumentException exception)
            {
                error = $"Invalid sprite name regex: {exception.Message}";
                return false;
            }

            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (string.IsNullOrWhiteSpace(projectRoot))
            {
                error = "The Unity project root could not be found.";
                return false;
            }

            using PooledResource<HashSet<string>> seenLease = SetBuffers<string>
                .GetHashSetPool(StringComparer.OrdinalIgnoreCase)
                .Get(out HashSet<string> seen);
            int validFolderCount = 0;
            try
            {
                foreach (string folder in inputFolders.AsValueEnumerableRequired())
                {
                    string normalizedFolder = NormalizeAssetPath(folder);
                    if (
                        string.IsNullOrWhiteSpace(normalizedFolder)
                        || !AssetDatabase.IsValidFolder(normalizedFolder)
                    )
                    {
                        continue;
                    }

                    ++validFolderCount;
                    string absoluteFolder = ToFullPath(normalizedFolder);
                    string[] files = Directory.GetFiles(
                        absoluteFolder,
                        "*.*",
                        SearchOption.AllDirectories
                    );
                    foreach (string absoluteFile in files)
                    {
                        string assetPath = absoluteFile
                            .Substring(projectRoot.Length + 1)
                            .SanitizePath();
                        if (
                            !seen.Add(assetPath)
                            || !SpriteFileExtensions.HasAny(assetPath, ImageFileExtensions)
                            || assetPath.Contains(CroppedPrefix, StringComparison.OrdinalIgnoreCase)
                        )
                        {
                            continue;
                        }

                        string fileName = Path.GetFileNameWithoutExtension(assetPath);
                        if (nameFilter != null && !nameFilter.IsMatch(fileName))
                        {
                            continue;
                        }

                        if (
                            AssetImporter.GetAtPath(assetPath)
                            is not TextureImporter
                            {
                                textureType: TextureImporterType.Sprite
                            } importer
                        )
                        {
                            continue;
                        }
                        if (importer.spriteImportMode != SpriteImportMode.Single)
                        {
                            multiSpritePaths.Add(assetPath);
                            continue;
                        }

                        singleSpritePaths.Add(assetPath);
                    }
                }
            }
            catch (Exception exception)
            {
                singleSpritePaths.Clear();
                multiSpritePaths.Clear();
                error = exception.Message;
                return false;
            }

            if (validFolderCount == 0)
            {
                error = "No valid project input folders were supplied.";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>
        /// Crops one project sprite and restores its source readability after writing a separate output.
        /// </summary>
        /// <remarks>
        /// PNG and JPEG sources are cropped from the file, so import size limits and compression do not reduce
        /// the result. Other formats are read through their importer. A source is not overwritten when its import
        /// loses data, or when it can hold more than one 8-bit image: 16-bit PNG, PSD, GIF, TIFF and similar files.
        /// The default canvas fits the requested crop exactly. Set <see cref="CropOptions.CanvasSize"/> to
        /// add clear pixels for block compression. This does not select a compression format.
        /// An existing output is replaced, but a separate output that already holds another sprite's crop from
        /// this editor session is kept and reported as <see cref="CropStatus.FatalError"/>.
        /// </remarks>
        public static CropResult Crop(string assetPath, CropOptions options)
        {
            if (options == null)
            {
                return new CropResult(CropStatus.FatalError, null, "Crop options are required.");
            }

            assetPath = NormalizeAssetPath(assetPath);
            if (
                string.IsNullOrWhiteSpace(assetPath)
                || string.Equals(assetPath, "Assets", StringComparison.Ordinal)
            )
            {
                return new CropResult(
                    CropStatus.FatalError,
                    null,
                    "A project sprite path is required."
                );
            }

            bool sourceWasReadable = true;
            CropResult result = null;
            try
            {
                TextureImporter sourceImporter =
                    AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (
                    sourceImporter == null
                    || sourceImporter.textureType != TextureImporterType.Sprite
                )
                {
                    result = new CropResult(
                        CropStatus.FatalError,
                        null,
                        "The source must be an imported sprite texture."
                    );
                    return result;
                }

                sourceWasReadable = sourceImporter.isReadable;
                if (!sourceWasReadable && !CanCropSourceFile(assetPath, sourceImporter))
                {
                    sourceImporter.isReadable = true;
                    sourceImporter.SaveAndReimport();
                }

                result = CropPrepared(assetPath, options, sourceWasReadable);
                if (result.Status == CropStatus.Success && result.OutputImporter != null)
                {
                    result.OutputImporter.SaveAndReimport();
                }
                return result;
            }
            catch (Exception exception)
            {
                result = new CropResult(CropStatus.RetryableError, null, exception.Message);
                return result;
            }
            finally
            {
                if (
                    !sourceWasReadable
                    && (
                        !options.OverwriteOriginals
                        || result == null
                        || result.Status != CropStatus.Success
                    )
                )
                {
                    try
                    {
                        TextureImporter currentSource =
                            AssetImporter.GetAtPath(assetPath) as TextureImporter;
                        if (currentSource != null && currentSource.isReadable)
                        {
                            currentSource.isReadable = false;
                            currentSource.SaveAndReimport();
                        }
                    }
                    catch (Exception exception)
                    {
                        if (result != null)
                        {
                            result.Status = CropStatus.RetryableError;
                            result.Error =
                                $"Failed to restore source readability: {exception.Message}";
                        }
                        Debug.LogError(
                            $"Failed to restore sprite readability for '{assetPath}': {exception.Message}"
                        );
                    }
                }
            }
        }

        /// <summary>
        /// Maps original sprites to their cropped counterparts under the supplied project folders.
        /// </summary>
        /// <remarks>
        /// Two originals never share one cropped sprite. An original whose crop cannot be told apart from
        /// another's is left out, with a warning in the console.
        /// </remarks>
        public static bool TryBuildReplacementMap(
            IReadOnlyList<string> inputFolders,
            Dictionary<Sprite, Sprite> replacements,
            out string error,
            string outputFolder = null
        )
        {
            using PooledResource<List<string>> conflictsLease = Buffers<string>.List.Get(
                out List<string> conflicts
            );
            bool succeeded = TryBuildReplacementMap(
                inputFolders,
                replacements,
                conflicts,
                out error,
                outputFolder
            );
            foreach (string conflict in conflicts)
            {
                Debug.LogWarning(conflict);
            }
            return succeeded;
        }

        /// <summary>
        /// Previews or replaces references to original sprites with separate cropped outputs.
        /// </summary>
        public static SpriteReferenceReplacementResult ReplaceReferences(
            IReadOnlyList<string> inputFolders,
            bool applyChanges = false,
            Func<int, int, bool> cancelRequested = null,
            string outputFolder = null,
            bool overwriteOriginals = false
        )
        {
            SpriteReferenceReplacementResult emptyResult = new();
            if (overwriteOriginals)
            {
                emptyResult.AddError(
                    "Reference replacement requires separate Cropped_* outputs; overwritten sprites keep their original asset paths."
                );
                return emptyResult;
            }

            try
            {
                using PooledResource<Dictionary<Sprite, Sprite>> replacementsLease =
                    DictionaryBuffer<Sprite, Sprite>.Dictionary.Get(
                        out Dictionary<Sprite, Sprite> replacements
                    );
                using PooledResource<List<string>> conflictsLease = Buffers<string>.List.Get(
                    out List<string> conflicts
                );
                if (
                    !TryBuildReplacementMap(
                        inputFolders,
                        replacements,
                        conflicts,
                        out string error,
                        outputFolder
                    )
                )
                {
                    emptyResult.AddError(error);
                    return emptyResult;
                }
                if (replacements.Count == 0)
                {
                    emptyResult.AddError("No original and cropped sprite pairs were found.");
                    AddErrors(emptyResult, conflicts);
                    return emptyResult;
                }

                SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                    replacements,
                    AssetDatabase.GetAllAssetPaths(),
                    applyChanges,
                    cancelRequested
                );
                AddErrors(result, conflicts);
                return result;
            }
            catch (Exception exception)
            {
                emptyResult.AddError($"Sprite reference replacement failed: {exception.Message}");
                return emptyResult;
            }
        }

        internal static CropResult CropPrepared(
            string assetPath,
            CropOptions options,
            bool sourceWasReadable
        )
        {
            assetPath = NormalizeAssetPath(assetPath);
            if (
                options == null
                || string.IsNullOrWhiteSpace(assetPath)
                || !assetPath.StartsWith("Assets/", StringComparison.Ordinal)
                || !SpriteCanvasAPI.IsValidSize(options.CanvasSize)
                || options.LeftPadding < 0
                || options.RightPadding < 0
                || options.TopPadding < 0
                || options.BottomPadding < 0
                || (
                    options.OutputReadability != OutputReadability.MirrorSource
                    && options.OutputReadability != OutputReadability.Readable
                    && options.OutputReadability != OutputReadability.NotReadable
                )
            )
            {
                return new CropResult(
                    CropStatus.FatalError,
                    null,
                    "A project sprite path, a canvas size and nonnegative padding are required."
                );
            }

            string assetDirectory = Path.GetDirectoryName(assetPath)?.SanitizePath();
            if (string.IsNullOrWhiteSpace(assetDirectory))
            {
                return new CropResult(CropStatus.FatalError, null, "The sprite has no directory.");
            }

            string outputDirectory = assetDirectory;
            if (!options.OverwriteOriginals && !string.IsNullOrWhiteSpace(options.OutputFolder))
            {
                string normalizedOutputFolder = NormalizeAssetPath(options.OutputFolder);
                if (
                    string.IsNullOrWhiteSpace(normalizedOutputFolder)
                    || !AssetDatabase.IsValidFolder(normalizedOutputFolder)
                )
                {
                    return new CropResult(
                        CropStatus.FatalError,
                        null,
                        $"Invalid output folder: '{options.OutputFolder}'."
                    );
                }
                outputDirectory = normalizedOutputFolder;
            }

            if (
                AssetImporter.GetAtPath(assetPath)
                is not TextureImporter { textureType: TextureImporterType.Sprite } importer
            )
            {
                return new CropResult(
                    CropStatus.FatalError,
                    null,
                    $"No sprite texture importer exists at '{assetPath}'."
                );
            }
            if (importer.spriteImportMode != SpriteImportMode.Single)
            {
                return new CropResult(CropStatus.SkippedNoChange, null, null);
            }

            try
            {
                string warning = null;
                byte[] sourceBytes = null;
                bool importLosesPixels = false;
                Color32[] pixels;
                int width;
                int height;
                if (CanCropSourceFile(assetPath, importer))
                {
                    if (
                        !SourceImageFile.TryDecode(
                            assetPath,
                            out Texture2D decoded,
                            out sourceBytes,
                            out string decodeError
                        )
                    )
                    {
                        return new CropResult(CropStatus.RetryableError, null, decodeError);
                    }

                    try
                    {
                        pixels = decoded.GetPixels32();
                        width = decoded.width;
                        height = decoded.height;
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(decoded);
                    }
                }
                else
                {
                    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                    if (texture == null)
                    {
                        return new CropResult(
                            CropStatus.RetryableError,
                            null,
                            $"The texture at '{assetPath}' could not be loaded."
                        );
                    }

                    importLosesPixels = !SourceImageFile.IsImportedWithoutLoss(importer, texture);
                    pixels = texture.GetPixels32();
                    width = texture.width;
                    height = texture.height;
                }

                TextureImporterSettings sourceSettings = new();
                importer.ReadTextureSettings(sourceSettings);
                Vector2 sourcePivot = SpritePivotCopierAPI.ResolvePivot(
                    sourceSettings.spriteAlignment,
                    sourceSettings.spritePivot
                );
                SpriteCropper.CropComputation crop = SpriteCropper.ComputeCrop(
                    pixels,
                    width,
                    height,
                    options.LeftPadding,
                    options.RightPadding,
                    options.TopPadding,
                    options.BottomPadding,
                    SpriteCropper.AlphaThreshold,
                    sourcePivot,
                    options.OnlyNecessary,
                    options.CanvasSize,
                    importer.mipmapEnabled
                );
                if (crop.CropWidth == 0 || crop.CropHeight == 0)
                {
                    return new CropResult(
                        CropStatus.FatalError,
                        null,
                        "The requested crop exceeds the supported texture size."
                    );
                }
                if (options.CanvasSize != SpriteCanvasSize.Exact)
                {
                    string refusal = SpriteCanvasAPI.CheckImport(
                        importer,
                        crop.CropWidth,
                        crop.CropHeight
                    );
                    if (refusal != null)
                    {
                        return new CropResult(CropStatus.FatalError, null, refusal);
                    }
                }
                if (crop.ShouldSkipNoChange)
                {
                    return new CropResult(CropStatus.SkippedNoChange, null, null);
                }
                if (options.OverwriteOriginals)
                {
                    string fileLoss = SourceImageFile.DescribeOverwriteLoss(assetPath, sourceBytes);
                    if (fileLoss != null)
                    {
                        return new CropResult(
                            CropStatus.FatalError,
                            null,
                            $"'{assetPath}' was not overwritten: {fileLoss}. Write a separate file instead."
                        );
                    }
                }
                else if (SourceImageFile.HasSixteenBitChannels(sourceBytes))
                {
                    warning =
                        $"'{assetPath}' was cropped with less color depth: {SourceImageFile.SixteenBitLoss}.";
                }
                if (importLosesPixels)
                {
                    if (options.OverwriteOriginals)
                    {
                        return new CropResult(
                            CropStatus.FatalError,
                            null,
                            $"'{assetPath}' was not overwritten: {SourceImageFile.LossyImport}. Import it uncompressed at full size with alpha from the input, or write a separate file."
                        );
                    }

                    warning =
                        $"'{assetPath}' was cropped at import quality: {SourceImageFile.LossyImport}.";
                }

                string secondaryTextures = DescribeSecondaryTextures(importer);
                if (secondaryTextures != null)
                {
                    if (options.OverwriteOriginals)
                    {
                        return new CropResult(
                            CropStatus.FatalError,
                            null,
                            $"'{assetPath}' was not overwritten: its secondary textures ({secondaryTextures}) cover the whole image and would no longer line up. Write a separate file instead."
                        );
                    }

                    warning = AppendWarning(
                        warning,
                        $"'{assetPath}' was cropped without its secondary textures ({secondaryTextures}): they cover the whole image and would not line up."
                    );
                }
                importer.GetSourceTextureWidthAndHeight(out int fileWidth, out int fileHeight);
                if (!SingleSpriteShapes.TryRead(importer, out SingleSpriteShapes shapes))
                {
                    warning = AppendWarning(
                        warning,
                        $"The custom outline and physics shape of '{assetPath}' could not be read, so check them on the crop."
                    );
                }

                TextureImporterType sourceType = importer.textureType;
                FilterMode sourceFilter = importer.filterMode;
                TextureImporterCompression sourceCompression = importer.textureCompression;
                TextureWrapMode sourceWrap = importer.wrapMode;
                bool sourceMipmaps = importer.mipmapEnabled;
                float sourcePixelsPerUnit = importer.spritePixelsPerUnit;
                int sourceMaxTextureSize = importer.maxTextureSize;
                bool sourceFitsImport = Mathf.Max(width, height) <= sourceMaxTextureSize;
                TextureImporterPlatformSettings defaultPlatform = null;
                if (options.CopyDefaultPlatformSettings)
                {
                    try
                    {
                        defaultPlatform = importer.GetDefaultPlatformTextureSettings();
                    }
                    catch (Exception exception)
                    {
                        warning = AppendWarning(
                            warning,
                            $"Default platform settings were not copied: {exception.Message}"
                        );
                    }
                }

                string outputName = options.OverwriteOriginals
                    ? Path.GetFileName(assetPath)
                    : CroppedPrefix + Path.GetFileName(assetPath);
                string outputPath = $"{outputDirectory}/{outputName}";
                if (
                    !options.OverwriteOriginals
                    && SpriteOutputSource.TryGetOther(outputPath, assetPath, out string otherSource)
                )
                {
                    return new CropResult(
                        CropStatus.FatalError,
                        null,
                        $"'{assetPath}' was not cropped: '{outputPath}' already holds the crop of '{otherSource}'. Choose another output folder, rename one of the sprites, or delete that file first."
                    );
                }

                string fullPath = ToFullPath(outputPath);
                if (!options.OverwriteOriginals && File.Exists(fullPath))
                {
                    _ = SourceImageFile.ReadHeader(outputPath, out bool animated);
                    if (animated)
                    {
                        return new CropResult(
                            CropStatus.FatalError,
                            null,
                            $"Cannot replace '{outputPath}' because {SourceImageFile.AnimationLoss}."
                        );
                    }
                }
                if (
                    options.CanvasSize != SpriteCanvasSize.Exact
                    && AssetImporter.GetAtPath(outputPath) is TextureImporter existing
                )
                {
                    if (!options.OverwriteOriginals)
                    {
                        if (existing.spriteImportMode == SpriteImportMode.Multiple)
                        {
                            return new CropResult(
                                CropStatus.FatalError,
                                null,
                                $"'{outputPath}' is a sprite sheet. Choose another output folder to keep its slices."
                            );
                        }
                        string maps = DescribeSecondaryTextures(existing);
                        if (maps != null)
                        {
                            return new CropResult(
                                CropStatus.FatalError,
                                null,
                                $"'{outputPath}' has secondary textures ({maps}) that may no longer line up. Choose another output folder."
                            );
                        }
                        string refusal = SpriteCanvasAPI.CheckOutput(
                            existing,
                            crop.CropWidth,
                            crop.CropHeight
                        );
                        if (refusal != null)
                        {
                            return new CropResult(CropStatus.FatalError, null, refusal);
                        }
                    }
                    if (!SpriteCanvasAPI.CanWriteImage(outputPath))
                    {
                        return new CropResult(
                            CropStatus.FatalError,
                            null,
                            $"'{outputPath}' is not open for editing."
                        );
                    }
                    if (!ImportSettingsSave.CanSave(existing, out string saveError))
                    {
                        return new CropResult(CropStatus.FatalError, null, saveError);
                    }
                }

                string stampPath = options.OverwriteOriginals ? outputPath : null;
                byte[] croppedBytes = EncodeCanvas(
                    pixels,
                    width,
                    height,
                    crop,
                    sourceBytes,
                    stampPath
                );
                const string UndoLabel = "Crop Sprite Import Settings Only";
                using UndoGroupScope undo = UndoGroupScope.Begin(UndoLabel);
                if (!undo.IsHeld)
                {
                    return new CropResult(
                        CropStatus.FatalError,
                        null,
                        "Could not start an Undo group for the import settings."
                    );
                }
                if (!TryWriteCroppedPng(fullPath, croppedBytes, out Exception writeError))
                {
                    return new CropResult(
                        CropStatus.RetryableError,
                        null,
                        $"Failed to write cropped texture at '{outputPath}': {writeError.Message}"
                    );
                }
                if (!options.OverwriteOriginals)
                {
                    SpriteOutputSource.Record(outputPath, assetPath);
                }

                AssetDatabase.ImportAsset(outputPath);
                TextureImporter outputImporter =
                    AssetImporter.GetAtPath(outputPath) as TextureImporter;
                if (outputImporter == null)
                {
                    return new CropResult(
                        CropStatus.RetryableError,
                        outputPath,
                        $"The cropped texture at '{outputPath}' could not be imported."
                    );
                }

                SetCanvasSettings(sourceSettings, width, height, crop);
                Undo.RecordObject(outputImporter, UndoLabel);
                outputImporter.SetTextureSettings(sourceSettings);
                // A source larger than its import limit was limited on purpose, so only a source that fits grows it.
                int outputMaxTextureSize = sourceFitsImport
                    ? Mathf.NextPowerOfTwo(Mathf.Max(crop.CropWidth, crop.CropHeight))
                    : sourceMaxTextureSize;
                outputImporter.maxTextureSize = Mathf.Max(
                    outputImporter.maxTextureSize,
                    outputMaxTextureSize
                );
                outputImporter.spriteImportMode = SpriteImportMode.Single;
                outputImporter.spritePivot = crop.NewPivot;
                outputImporter.textureType = sourceType;
                outputImporter.filterMode = sourceFilter;
                outputImporter.textureCompression = sourceCompression;
                outputImporter.wrapMode = sourceWrap;
                outputImporter.mipmapEnabled = sourceMipmaps;
                outputImporter.spritePixelsPerUnit = sourcePixelsPerUnit;
                if (defaultPlatform != null && !string.IsNullOrWhiteSpace(defaultPlatform.name))
                {
                    try
                    {
                        defaultPlatform.maxTextureSize = Mathf.Max(
                            defaultPlatform.maxTextureSize,
                            outputMaxTextureSize
                        );
                        outputImporter.SetPlatformTextureSettings(defaultPlatform);
                    }
                    catch (Exception exception)
                    {
                        warning = AppendWarning(
                            warning,
                            $"Default platform settings were not copied: {exception.Message}"
                        );
                    }
                }
                switch (options.OutputReadability)
                {
                    case OutputReadability.MirrorSource:
                        outputImporter.isReadable = sourceWasReadable;
                        break;
                    case OutputReadability.Readable:
                        outputImporter.isReadable = true;
                        break;
                    case OutputReadability.NotReadable:
                        outputImporter.isReadable = false;
                        break;
                }
                if (shapes != null)
                {
                    // The shapes count file pixels, and the import that is cropped can be smaller than the file.
                    Vector2 scale = new((float)width / fileWidth, (float)height / fileHeight);
                    Vector2 cropSize = new(crop.CropWidth, crop.CropHeight);
                    // An empty crop uses a centered pivot, regardless of the original pivot.
                    Vector2 movement = crop.HasVisible
                        ? ShapeOffset(width, height, crop)
                        : new Vector2(
                            width * (0.5f - sourcePivot.x),
                            height * (0.5f - sourcePivot.y)
                        );
                    string shapeLoss = shapes.WriteTo(outputImporter, scale, movement, cropSize);
                    if (shapeLoss != null)
                    {
                        warning = AppendWarning(
                            warning,
                            $"The custom physics shape of '{assetPath}' {shapeLoss}. Crop with more padding to keep all of it."
                        );
                    }
                }

                Undo.FlushUndoRecordObjects();
                return new CropResult(CropStatus.Success, outputPath, null)
                {
                    OutputImporter = outputImporter,
                    Warning = warning,
                };
            }
            catch (Exception exception)
            {
                return new CropResult(
                    CropStatus.RetryableError,
                    null,
                    $"Failed to crop '{assetPath}': {exception.Message}"
                );
            }
        }

        internal static byte[] EncodeCanvas(
            Color32[] pixels,
            int width,
            int height,
            in SpriteCropper.CropComputation crop,
            byte[] sourceBytes,
            string stampPath
        )
        {
            Texture2D cropped = new(crop.CropWidth, crop.CropHeight, TextureFormat.RGBA32, false);
            try
            {
                int pixelCount = crop.CropWidth * crop.CropHeight;
                using PooledArray<Color32> pixelLease = SystemArrayPool<Color32>.Get(
                    pixelCount,
                    out Color32[] croppedPixels
                );
                SpriteCropper.CopyCropPixels(
                    pixels,
                    width,
                    height,
                    crop.VisibleMinX,
                    crop.VisibleMinY,
                    crop.VisibleMaxX,
                    crop.VisibleMaxY,
                    crop.CropWidth,
                    crop.CropHeight,
                    croppedPixels
                );
                cropped.SetPixels32(0, 0, crop.CropWidth, crop.CropHeight, croppedPixels, 0);
                cropped.Apply();
                byte[] encoded = cropped.EncodeToPNG();
                byte[] png = SourceImageFile.WithSourceGamma(encoded, sourceBytes);
                return stampPath == null ? png : SpriteOutputSource.KeepStamp(png, stampPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cropped);
            }
        }

        internal static void SetCanvasSettings(
            TextureImporterSettings settings,
            int width,
            int height,
            in SpriteCropper.CropComputation crop
        )
        {
            Vector4 border = settings.spriteBorder;
            if (border != Vector4.zero)
            {
                int right = width - crop.VisibleMinX - crop.CropWidth;
                int top = height - crop.VisibleMinY - crop.CropHeight;
                border.x = Mathf.Clamp(border.x - crop.VisibleMinX, 0, crop.CropWidth);
                border.y = Mathf.Clamp(border.y - crop.VisibleMinY, 0, crop.CropHeight);
                border.z = Mathf.Clamp(border.z - right, 0, crop.CropWidth);
                border.w = Mathf.Clamp(border.w - top, 0, crop.CropHeight);
            }
            settings.spritePivot = crop.NewPivot;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spriteBorder = border;
        }

        internal static Vector2 ShapeOffset(
            int width,
            int height,
            in SpriteCropper.CropComputation crop
        )
        {
            return new Vector2(
                (width - crop.CropWidth) * 0.5f - crop.VisibleMinX,
                (height - crop.CropHeight) * 0.5f - crop.VisibleMinY
            );
        }

        internal static bool TryWriteCroppedPng(string path, byte[] bytes, out Exception error)
        {
            if (bytes == null || bytes.Length == 0)
            {
                error = new InvalidDataException(
                    "The cropped texture could not be encoded as PNG."
                );
                return false;
            }

            return DurableFile.TryWriteAllBytes(path, bytes, out error);
        }

        /// <summary>Whether a sprite is cropped from its file, so its importer does not have to be readable.</summary>
        internal static bool CanCropSourceFile(string assetPath, TextureImporter importer)
        {
            return SourceImageFile.CanDecode(assetPath)
                && SourceImageFile.ImportsSourceAlpha(importer);
        }

        internal static string NormalizeAssetPath(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return null;
            }

            string normalized = input.Trim().SanitizePath().TrimEnd('/');
            if (string.Equals(normalized, "Assets", StringComparison.OrdinalIgnoreCase))
            {
                return "Assets";
            }
            return normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                ? "Assets" + normalized.Substring("Assets".Length)
                : null;
        }

        /// <summary>Names the secondary textures of a sprite, or returns null when it has none.</summary>
        internal static string DescribeSecondaryTextures(TextureImporter importer)
        {
            SecondarySpriteTexture[] textures =
                importer == null ? null : importer.secondarySpriteTextures;
            if (textures == null)
            {
                return null;
            }

            string names = null;
            foreach (SecondarySpriteTexture texture in textures)
            {
                if (texture.texture != null)
                {
                    names = names == null ? texture.name : $"{names}, {texture.name}";
                }
            }
            return names;
        }

        private static void AddErrors(SpriteReferenceReplacementResult result, List<string> errors)
        {
            foreach (string error in errors)
            {
                result.AddError(error);
            }
        }

        private static bool TryBuildReplacementMap(
            IReadOnlyList<string> inputFolders,
            Dictionary<Sprite, Sprite> replacements,
            List<string> conflicts,
            out string error,
            string outputFolder
        )
        {
            if (replacements == null)
            {
                error = "A sprite replacement map is required.";
                return false;
            }

            replacements.Clear();
            if (!string.IsNullOrWhiteSpace(outputFolder))
            {
                string normalizedOutputFolder = NormalizeAssetPath(outputFolder);
                if (string.IsNullOrWhiteSpace(normalizedOutputFolder))
                {
                    error = $"Invalid output folder: '{outputFolder}'.";
                    return false;
                }
                outputFolder = normalizedOutputFolder;
            }
            if (
                !string.IsNullOrWhiteSpace(outputFolder)
                && (!IsAssetsFolder(outputFolder) || !AssetDatabase.IsValidFolder(outputFolder))
            )
            {
                error = $"Invalid output folder: '{outputFolder}'.";
                return false;
            }
            using PooledResource<List<string>> sourcePathsLease = Buffers<string>.List.Get(
                out List<string> sourcePaths
            );
            using PooledResource<List<string>> multiSpritePathsLease = Buffers<string>.List.Get(
                out List<string> multiSpritePaths
            );
            if (!TryFind(inputFolders, null, sourcePaths, multiSpritePaths, out error))
            {
                return false;
            }

            try
            {
                using PooledResource<Dictionary<Sprite, Sprite>> originalsByCropLease =
                    DictionaryBuffer<Sprite, Sprite>.Dictionary.Get(
                        out Dictionary<Sprite, Sprite> originalsByCrop
                    );
                foreach (string sourcePath in sourcePaths)
                {
                    string directory = Path.GetDirectoryName(sourcePath)?.SanitizePath();
                    if (string.IsNullOrWhiteSpace(directory))
                    {
                        continue;
                    }
                    string croppedDirectory = string.IsNullOrWhiteSpace(outputFolder)
                        ? directory
                        : outputFolder.TrimEnd('/');
                    string croppedPath =
                        $"{croppedDirectory}/{CroppedPrefix}{Path.GetFileName(sourcePath)}";
                    if (!File.Exists(ToFullPath(croppedPath)))
                    {
                        continue;
                    }

                    Sprite original = AssetDatabase.LoadAssetAtPath<Sprite>(sourcePath);
                    Sprite cropped = AssetDatabase.LoadAssetAtPath<Sprite>(croppedPath);
                    if (original == null || cropped == null)
                    {
                        continue;
                    }

                    if (
                        SpriteOutputSource.TryGetOther(
                            croppedPath,
                            sourcePath,
                            out string otherSource
                        )
                    )
                    {
                        conflicts.Add(
                            $"References to '{sourcePath}' were left alone: '{croppedPath}' is the crop of '{otherSource}'."
                        );
                        continue;
                    }

                    string secondaryTextures = DescribeSecondaryTextures(
                        AssetImporter.GetAtPath(sourcePath) as TextureImporter
                    );
                    if (
                        secondaryTextures != null
                        && !string.Equals(
                            secondaryTextures,
                            DescribeSecondaryTextures(
                                AssetImporter.GetAtPath(croppedPath) as TextureImporter
                            ),
                            StringComparison.Ordinal
                        )
                    )
                    {
                        conflicts.Add(
                            $"References to '{sourcePath}' were left alone: '{croppedPath}' does not have the same secondary textures ({secondaryTextures})."
                        );
                        continue;
                    }

                    if (originalsByCrop.TryGetValue(cropped, out Sprite firstOriginal))
                    {
                        replacements.Remove(firstOriginal);
                        conflicts.Add(
                            $"References to '{AssetDatabase.GetAssetPath(firstOriginal)}' and '{sourcePath}' were left alone: '{croppedPath}' can be the crop of either. Rename one of them and crop it again."
                        );
                        continue;
                    }

                    originalsByCrop.Add(cropped, original);
                    replacements[original] = cropped;
                }
            }
            catch (Exception exception)
            {
                replacements.Clear();
                error = exception.Message;
                return false;
            }

            error = null;
            return true;
        }

        private static string AppendWarning(string existing, string additional)
        {
            return string.IsNullOrWhiteSpace(existing) ? additional : $"{existing} {additional}";
        }

        private static bool IsAssetsFolder(string folder)
        {
            return string.Equals(folder, "Assets", StringComparison.Ordinal)
                || folder.StartsWith("Assets/", StringComparison.Ordinal);
        }

        private static string ToFullPath(string assetPath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string fullPath = Path.GetFullPath(Path.Combine(projectRoot, assetPath));
            string assetsRoot = Path.GetFullPath(Application.dataPath);
            if (
                !string.Equals(fullPath, assetsRoot, StringComparison.OrdinalIgnoreCase)
                && !fullPath.StartsWith(
                    assetsRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                throw new InvalidOperationException("Asset paths must remain under Assets.");
            }
            return fullPath;
        }

        /// <summary>
        /// Options for cropping a single-sprite texture.
        /// </summary>
        public sealed class CropOptions
        {
            /// <summary>Gets or sets the left padding in pixels.</summary>
            public int LeftPadding { get; set; }

            /// <summary>Gets or sets the right padding in pixels.</summary>
            public int RightPadding { get; set; }

            /// <summary>Gets or sets the top padding in pixels.</summary>
            public int TopPadding { get; set; }

            /// <summary>Gets or sets the bottom padding in pixels.</summary>
            public int BottomPadding { get; set; }

            /// <summary>Gets or sets the size rule applied after the explicit padding.</summary>
            public SpriteCanvasSize CanvasSize { get; set; } = SpriteCanvasSize.Exact;

            /// <summary>Gets or sets whether unchanged sprites are skipped.</summary>
            public bool OnlyNecessary { get; set; }

            /// <summary>Gets or sets whether the source file is overwritten.</summary>
            public bool OverwriteOriginals { get; set; }

            /// <summary>Gets or sets the optional Assets output folder.</summary>
            public string OutputFolder { get; set; }

            /// <summary>Gets or sets the output importer readability.</summary>
            public OutputReadability OutputReadability { get; set; }

            /// <summary>Gets or sets whether default platform settings are copied.</summary>
            public bool CopyDefaultPlatformSettings { get; set; } = true;
        }

        /// <summary>
        /// Reports the outcome of cropping one sprite.
        /// </summary>
        public sealed class CropResult
        {
            /// <summary>Gets the outcome of the operation.</summary>
            public CropStatus Status { get; internal set; }

            /// <summary>Gets the output asset path when a file was written.</summary>
            public string OutputPath { get; }

            /// <summary>Gets the error when cropping failed.</summary>
            public string Error { get; internal set; }

            /// <summary>Gets a nonfatal importer-settings warning.</summary>
            public string Warning { get; internal set; }

            internal TextureImporter OutputImporter { get; set; }

            internal CropResult(CropStatus status, string outputPath, string error)
            {
                Status = status;
                OutputPath = outputPath;
                Error = error;
            }
        }

        /// <summary>
        /// Indicates whether a sprite was cropped, skipped, or could not be processed.
        /// </summary>
        public enum CropStatus
        {
            Success = 0,
            SkippedNoChange = 1,
            RetryableError = 2,
            FatalError = 3,
        }

        /// <summary>
        /// Selects the output texture's read/write setting.
        /// </summary>
        public enum OutputReadability
        {
            MirrorSource = 0,
            Readable = 1,
            NotReadable = 2,
        }
    }
#endif
}
