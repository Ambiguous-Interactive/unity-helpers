// MIT License - Copyright (c) 2026 wallstop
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

    /// <summary>Previews or grows existing sprite canvases for block compression.</summary>
    public static class SpriteCanvasAPI
    {
        private const int BlockSize = 4;
        private const int MaxSide = 16_384;

        /// <summary>Adds clear pixels at the top and right of PNG sprites without trimming them.</summary>
        /// <remarks>
        /// The preview reads the PNG headers and import settings. Applying replaces each changed PNG
        /// in place and reimports it. GUIDs and compression settings stay the same. Sheets keep their
        /// sprite rectangles and must have mipmaps off. A failure leaves earlier changes in place.
        /// Back up the PNG and its metadata first. Undo can change only the import settings,
        /// which can move the drawing. Restore both files together to undo a canvas change.
        /// </remarks>
        /// <param name="assetPaths">Paths to sprite PNGs under Assets. Each path is processed once.</param>
        /// <param name="canvasSize">Rule for rounding each side of the source image up.</param>
        /// <param name="applyChanges">Pass true to write the files. The default only previews.</param>
        /// <returns>The changed or planned sizes, unchanged count and errors for the batch.</returns>
        /// <example>
        /// <code>
        /// string[] paths = { "Assets/Icon.png" };
        /// SpriteCanvasResult preview = SpriteCanvasAPI.Grow(paths, SpriteCanvasSize.Automatic);
        /// foreach (string error in preview.Errors)
        /// {
        ///     Debug.LogError(error);
        /// }
        /// </code>
        /// </example>
        public static SpriteCanvasResult Grow(
            IReadOnlyList<string> assetPaths,
            SpriteCanvasSize canvasSize,
            bool applyChanges = false
        )
        {
            SpriteCanvasResult result = new();
            if (assetPaths == null || assetPaths.Count == 0 || !IsValidSize(canvasSize))
            {
                result.AddError("Select at least one sprite PNG and a valid canvas size.");
                return result;
            }

            using PooledResource<HashSet<string>> seenLease = SetBuffers<string>
                .GetHashSetPool(StringComparer.OrdinalIgnoreCase)
                .Get(out HashSet<string> seen);
            foreach (string input in assetPaths.AsValueEnumerableRequired())
            {
                string path = SpriteCropperAPI.NormalizeAssetPath(input);
                if (
                    path == null
                    || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("/../", StringComparison.Ordinal)
                    || path.Contains("/./", StringComparison.Ordinal)
                )
                {
                    result.AddError($"'{input}' must be a sprite PNG under Assets.");
                    continue;
                }
                if (!seen.Add(path))
                {
                    continue;
                }

                try
                {
                    string error = Process(path, canvasSize, applyChanges, result);
                    if (error != null)
                    {
                        result.AddError($"'{path}' could not be processed. {error}");
                    }
                }
                catch (Exception exception)
                {
                    result.AddError($"'{path}' could not be processed. {exception.Message}");
                }
            }
            return result;
        }

        internal static bool IsValidSize(SpriteCanvasSize size)
        {
            return size
                is SpriteCanvasSize.Exact
                    or SpriteCanvasSize.BlockAligned
                    or SpriteCanvasSize.PowerOfTwo
                    or SpriteCanvasSize.Automatic;
        }

        internal static int RoundSide(long side, SpriteCanvasSize size, bool mipmaps)
        {
            if (side <= 0 || MaxSide < side || !IsValidSize(size))
            {
                return 0;
            }
            if (size == SpriteCanvasSize.Exact)
            {
                return (int)side;
            }
            if (
                size == SpriteCanvasSize.PowerOfTwo
                || (size == SpriteCanvasSize.Automatic && mipmaps)
            )
            {
                int rounded = Mathf.NextPowerOfTwo((int)side);
                return Mathf.Max(BlockSize, rounded);
            }
            return ((int)side + BlockSize - 1) / BlockSize * BlockSize;
        }

        internal static string CheckImport(TextureImporter importer, int width, int height)
        {
            if (importer.alphaSource != TextureImporterAlphaSource.FromInput)
            {
                return "Use alpha from the input so the added pixels stay clear.";
            }

            return CheckOutput(importer, width, height);
        }

        internal static string CheckOutput(TextureImporter importer, int width, int height)
        {
#if UNITY_2022_1_OR_NEWER
            if (importer.swizzleA != TextureImporterSwizzle.A)
            {
                return $"Set the alpha swizzle on '{importer.assetPath}' to A so the added pixels stay clear.";
            }
#endif
            int longest = Mathf.Max(width, height);
            if (importer.maxTextureSize < longest)
            {
                return $"The {width}x{height} canvas exceeds Max Size {importer.maxTextureSize} on '{importer.assetPath}'.";
            }

            TextureImporterFormat format = importer.GetDefaultPlatformTextureSettings().format;
            if (!SupportsClearPixels(format))
            {
                return $"The default format {format} cannot guarantee clear pixels. Choose Automatic or a format with alpha.";
            }
            using PooledResource<HashSet<string>> platformsLease = Buffers<string>.HashSet.Get(
                out HashSet<string> platforms
            );
            platforms.UnionWith(TexturePlatformNameHelper.GetKnownPlatformNames());
            AddStoredPlatforms(importer, platforms);
            foreach (string platform in platforms)
            {
                if (
                    string.Equals(
                        platform,
                        TexturePlatformNameHelper.DefaultPlatformName,
                        StringComparison.Ordinal
                    )
                )
                {
                    continue;
                }
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(
                    platform
                );
                if (!settings.overridden)
                {
                    continue;
                }
                if (!SupportsClearPixels(settings.format))
                {
                    return $"The {platform} override {settings.format} cannot guarantee clear pixels. Choose Automatic or a format with alpha.";
                }
                if (settings.maxTextureSize < longest)
                {
                    return $"The {width}x{height} canvas exceeds {platform} Max Size {settings.maxTextureSize} on '{importer.assetPath}'.";
                }
            }
            return null;
        }

        internal static bool CanWriteImage(string path)
        {
            return (
                    File.GetAttributes(SourceImageFile.ToPhysicalPath(path))
                    & FileAttributes.ReadOnly
                ) == 0
                && AssetDatabase.IsOpenForEdit(path, StatusQueryOptions.ForceUpdate);
        }

        // A project can have platform overrides for build targets unknown to this editor.
        private static void AddStoredPlatforms(TextureImporter importer, HashSet<string> platforms)
        {
            const string PlatformSettings = "m_PlatformSettings";
            const string PlatformTarget = "m_BuildTarget";
            using SerializedObject serialized = new(importer);
            SerializedProperty entries = serialized.FindProperty(PlatformSettings)
                ?? serialized.FindProperty("platformSettings");
            if (entries == null || !entries.isArray)
            {
                return;
            }
            int count = entries.arraySize;
            for (int i = 0; i < count; ++i)
            {
                SerializedProperty entry = entries.GetArrayElementAtIndex(i);
                SerializedProperty target = entry.FindPropertyRelative(PlatformTarget)
                    ?? entry.FindPropertyRelative("buildTarget");
                if (
                    target is { propertyType: SerializedPropertyType.String }
                    && !string.IsNullOrWhiteSpace(target.stringValue)
                )
                {
                    _ = platforms.Add(target.stringValue);
                }
            }
        }

        // Even From Input cannot keep a clear strip when an override forces RGB output.
        private static bool SupportsClearPixels(TextureImporterFormat format)
        {
            return format
                is TextureImporterFormat.Automatic
                    or TextureImporterFormat.ARGB16
                    or TextureImporterFormat.ARGB32
                    or TextureImporterFormat.RGBA16
                    or TextureImporterFormat.RGBA32
                    or TextureImporterFormat.RGBA64
                    or TextureImporterFormat.RGBAHalf
                    or TextureImporterFormat.RGBAFloat
                    or TextureImporterFormat.BC7
                    or TextureImporterFormat.DXT5
                    or TextureImporterFormat.DXT5Crunched
                    or TextureImporterFormat.ETC2_RGBA8
                    or TextureImporterFormat.ETC2_RGBA8Crunched
                    or TextureImporterFormat.ASTC_4x4
                    or TextureImporterFormat.ASTC_5x5
                    or TextureImporterFormat.ASTC_6x6
                    or TextureImporterFormat.ASTC_8x8
                    or TextureImporterFormat.ASTC_10x10
                    or TextureImporterFormat.ASTC_12x12;
        }

        private static string Process(
            string path,
            SpriteCanvasSize size,
            bool apply,
            SpriteCanvasResult result
        )
        {
            if (
                AssetImporter.GetAtPath(path)
                    is not TextureImporter { textureType: TextureImporterType.Sprite } importer
                || importer.spriteImportMode
                    is not (SpriteImportMode.Single or SpriteImportMode.Multiple)
            )
            {
                return "Use a Single or Multiple sprite importer.";
            }
            bool single = importer.spriteImportMode == SpriteImportMode.Single;
            bool mipmaps = importer.mipmapEnabled;
            if (!single && mipmaps)
            {
                return "A sprite sheet with mipmaps cannot be grown.";
            }

            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            int newWidth = RoundSide(width, size, mipmaps);
            int newHeight = RoundSide(height, size, mipmaps);
            if (newWidth == 0 || newHeight == 0)
            {
                return "The image exceeds the supported texture size.";
            }
            string refusal = CheckImport(importer, newWidth, newHeight);
            if (refusal != null)
            {
                return refusal;
            }

            if (newWidth == width && newHeight == height)
            {
                ++result.Unchanged;
                return null;
            }
            string secondary = SpriteCropperAPI.DescribeSecondaryTextures(importer);
            if (secondary != null)
            {
                return $"Secondary textures ({secondary}) would no longer line up.";
            }
            if (!CanWriteImage(path))
            {
                return "The image is not open for editing.";
            }
            // Checking out a file could change the project. A preview must only inspect it.
            string metaPath = SourceImageFile.ToPhysicalPath(path) + ".meta";
            if ((File.GetAttributes(metaPath) & FileAttributes.ReadOnly) != 0)
            {
                return "The .meta file is read-only.";
            }
            byte[] header = SourceImageFile.ReadHeader(path, out bool animated);
            if (animated)
            {
                return $"Cannot grow this sprite because {SourceImageFile.AnimationLoss}.";
            }
            if (
                !SourceImageFile.HasPngHeader(header)
                || SourceImageFile.HasSixteenBitChannels(header)
            )
            {
                return "Use a PNG with at most eight bits per channel.";
            }

            // Keep the metadata that goes with these settings, even if encoding takes time.
            byte[] metadata = apply ? File.ReadAllBytes(metaPath) : null;
            SingleSpriteShapes shapes = null;
            TextureImporterSettings settings = new();
            importer.ReadTextureSettings(settings);
            if (
                single
                && (
                    !SpritePivotCopierAPI.IsSupportedAlignment(settings.spriteAlignment)
                    || !SingleSpriteShapes.TryRead(importer, out shapes)
                )
            )
            {
                return "The pivot, outline or physics shape could not be read.";
            }
            Vector2 pivot = SpritePivotCopierAPI.ResolvePivot(
                settings.spriteAlignment,
                settings.spritePivot
            );
            RectInt source = new(0, 0, width, height);
            Vector2Int canvas = new(newWidth, newHeight);
            SpriteCropper.CropComputation crop = SpriteCropper.PlaceOnCanvas(
                width,
                height,
                pivot,
                source,
                canvas,
                hasVisible: true,
                onlyNecessary: true
            );
            if (single && !crop.NewPivot.IsFinite())
            {
                return "The resulting sprite pivot is outside the supported range.";
            }
            if (apply)
            {
                string error = Apply(importer, settings, shapes, crop, width, height, metadata);
                if (error != null)
                {
                    return error;
                }
            }
            result.AddChange(path, canvas);
            return null;
        }

        private static string Apply(
            TextureImporter importer,
            TextureImporterSettings settings,
            SingleSpriteShapes shapes,
            in SpriteCropper.CropComputation crop,
            int width,
            int height,
            byte[] metadata
        )
        {
            if (AssetDatabaseBatchHelper.IsCurrentlyBatching)
            {
                return "Finish the asset batch before growing sprites so the import can be verified.";
            }
            string path = importer.assetPath;
            if (!ImportSettingsSave.CanSave(importer, out string saveError))
            {
                return saveError;
            }

            if (
                !SourceImageFile.TryDecode(
                    path,
                    out Texture2D decoded,
                    out byte[] source,
                    out string decodeError
                )
            )
            {
                return decodeError;
            }
            Color32[] pixels;
            try
            {
                if (
                    decoded.width != width
                    || decoded.height != height
                    || !SourceImageFile.HasPngHeader(source)
                    || SourceImageFile.HasSixteenBitChannels(source)
                    || SourceImageFile.IsAnimatedPng(source)
                )
                {
                    return "The image changed. Import it again before growing the canvas.";
                }
                pixels = decoded.GetPixels32();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }

            byte[] png = SpriteCropperAPI.EncodeCanvas(pixels, width, height, crop, source, path);
            if (!SourceImageFile.HasPngHeader(png))
            {
                return "The larger image could not be encoded as PNG.";
            }
            SpriteCanvasWrite write = new(path, new Vector2Int(width, height), source, metadata);
            return write.Publish(importer, settings, shapes, crop, png);
        }
    }
#endif
}
