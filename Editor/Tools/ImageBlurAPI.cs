// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Tools
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Utils;

    /// <summary>
    /// Creates Gaussian-blurred textures without opening the Image Blur window.
    /// </summary>
    public static class ImageBlurAPI
    {
        // A blur needs 80 bytes for each pixel, so this is about 1.3 GB.
        private const long SourcePixelLimit = 4096L * 4096L;

        /// <summary>
        /// Writes a blurred image beside a project texture. PNG and JPEG files are read directly at
        /// full size, unless they have more than 4096 x 4096 pixels or their Alpha Source setting
        /// replaces the alpha in the file. Those and all
        /// other textures are read through their importer, at the size it gives them. Its temporary settings
        /// are restored after processing; restoration failures are reported. An output path can be
        /// returned with an error if the file was written but a later operation failed. Existing
        /// output files are preserved and a free numbered name is chosen.
        /// </summary>
        /// <remarks>Temporary-file cleanup failures are reported alongside write failures.</remarks>
        public static bool TryWriteAsset(
            Texture2D source,
            int radius,
            out string outputPath,
            out string error,
            bool importOutput = true
        )
        {
            return TryWriteAsset(
                source,
                radius,
                out outputPath,
                out error,
                importOutput,
                SourcePixelLimit
            );
        }

        /// <summary>
        /// Creates a blurred copy of a readable texture. The caller owns the returned texture and
        /// must destroy it when finished.
        /// </summary>
        public static bool TryBlur(
            Texture2D source,
            int radius,
            out Texture2D blurred,
            out string error
        )
        {
            if (source == null)
            {
                blurred = null;
                error = "A source texture is required.";
                return false;
            }

            if (radius < 1 || 200 < radius)
            {
                blurred = null;
                error = "Blur radius must be between 1 and 200.";
                return false;
            }

            if (!source.isReadable)
            {
                blurred = null;
                error = "The source texture must be readable.";
                return false;
            }

            try
            {
                Texture2D created = ImageBlurTool.CreateBlurredTexture(source, radius);
                if (created != null)
                {
                    blurred = created;
                    error = null;
                    return true;
                }

                blurred = null;
                error = $"Could not blur texture '{source.name}'.";
                return false;
            }
            catch (Exception exception)
            {
                blurred = null;
                error = $"Could not blur texture '{source.name}': {exception.Message}";
                return false;
            }
        }

        internal static bool TryWriteAsset(
            Texture2D source,
            int radius,
            out string outputPath,
            out string error,
            bool importOutput,
            long sourcePixelLimit
        )
        {
            string producedPath = null;
            string failure = null;
            if (source == null)
            {
                outputPath = null;
                error = "A source texture is required.";
                return false;
            }

            string assetPath = AssetDatabase.GetAssetPath(source);
            if (
                string.IsNullOrWhiteSpace(assetPath)
                || !assetPath.StartsWith("Assets/", StringComparison.Ordinal)
            )
            {
                outputPath = null;
                error = $"Texture is not an Assets/ project asset: {source.name}.";
                return false;
            }

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrWhiteSpace(projectRoot))
            {
                outputPath = null;
                error = "Could not determine the Unity project directory.";
                return false;
            }

            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            bool readSourceFile =
                importer != null
                && SourceImageFile.CanDecode(assetPath)
                && SourceImageFile.ImportsSourceAlpha(importer);
            string sizeNote = string.Empty;
            if (readSourceFile)
            {
                importer.GetSourceTextureWidthAndHeight(out int width, out int height);
                if (sourcePixelLimit < (long)width * height)
                {
                    readSourceFile = false;
                    sizeNote =
                        $". Files of more than {sourcePixelLimit} pixels are blurred from their import to limit memory use";
                }
            }
            byte[] sourceBytes = null;
            string qualityLoss = null;
            Texture2D decoded = null;
            bool importerSettingsChanged = false;
            bool originalReadable = false;
            TextureImporterCompression originalCompression = default;
            Texture2D blurred = null;
            bool wroteOutput = false;
            try
            {
                if (importer != null && !readSourceFile)
                {
                    originalReadable = importer.isReadable;
                    originalCompression = importer.textureCompression;
                    importerSettingsChanged =
                        !originalReadable
                        || originalCompression != TextureImporterCompression.Uncompressed;
                    if (importerSettingsChanged)
                    {
                        Undo.RecordObject(importer, "Prepare Texture for Blur");
                        importer.isReadable = true;
                        importer.textureCompression = TextureImporterCompression.Uncompressed;
                        importer.SaveAndReimport();
                    }
                }

                Texture2D current = null;
                if (readSourceFile)
                {
                    if (
                        SourceImageFile.TryDecode(
                            assetPath,
                            out Texture2D image,
                            out byte[] encoded,
                            out string decodeError
                        )
                    )
                    {
                        decoded = image;
                        current = image;
                        sourceBytes = encoded;
                        if (SourceImageFile.HasSixteenBitChannels(encoded))
                        {
                            qualityLoss =
                                $"with less color depth: {SourceImageFile.SixteenBitLoss}";
                        }
                    }
                    else
                    {
                        failure = decodeError;
                    }
                }
                else
                {
                    current = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                    if (current == null || !current.isReadable)
                    {
                        current = null;
                        failure = $"Texture is null or could not be made readable: {assetPath}.";
                    }
                    else if (
                        importer != null
                        && !SourceImageFile.IsImportedWithoutLoss(importer, current)
                    )
                    {
                        qualityLoss = $"at import quality: {SourceImageFile.LossyImport}{sizeNote}";
                    }
                }

                if (current != null && !TryBlur(current, radius, out blurred, out failure))
                {
                    failure = $"Failed to create blurred texture for: {source.name}. {failure}";
                }
                else if (blurred != null)
                {
                    string directory = Path.GetDirectoryName(assetPath);
                    if (string.IsNullOrWhiteSpace(directory))
                    {
                        failure = $"Texture has no project directory: {assetPath}.";
                    }
                    else
                    {
                        string fileName = Path.GetFileNameWithoutExtension(assetPath);
                        string sourceExtension = Path.GetExtension(assetPath);
                        bool encodeJpeg =
                            string.Equals(
                                sourceExtension,
                                ".jpg",
                                StringComparison.OrdinalIgnoreCase
                            )
                            || string.Equals(
                                sourceExtension,
                                ".jpeg",
                                StringComparison.OrdinalIgnoreCase
                            );
                        string outputExtension = encodeJpeg ? sourceExtension : ".png";
                        string newPathBase = Path.Combine(
                            directory,
                            $"{fileName}_blurred_{radius}"
                        );
                        byte[] bytes = encodeJpeg
                            ? blurred.EncodeToJPG(100)
                            : SourceImageFile.WithSourceGamma(blurred.EncodeToPNG(), sourceBytes);
                        if (bytes == null)
                        {
                            failure = $"Failed to encode texture: {source.name}.";
                        }
                        else
                        {
                            string stagedPath = Path.Combine(
                                projectRoot,
                                directory,
                                Path.GetRandomFileName()
                            );
                            bool stagedOwned = false;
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

                                for (int counter = 0; ; ++counter)
                                {
                                    string finalPath =
                                        counter == 0
                                            ? newPathBase + outputExtension
                                            : $"{newPathBase}_{counter}{outputExtension}";
                                    string absolutePath = Path.Combine(projectRoot, finalPath);
                                    if (
                                        TryPublishNewFile(
                                            stagedPath,
                                            absolutePath,
                                            out Exception publishCleanupWarning
                                        )
                                    )
                                    {
                                        stagedOwned = publishCleanupWarning != null;
                                        producedPath = finalPath.SanitizePath();
                                        wroteOutput = true;
                                        if (publishCleanupWarning != null)
                                        {
                                            failure = AppendError(
                                                failure,
                                                publishCleanupWarning.Message
                                            );
                                        }
                                        break;
                                    }

                                    if (counter == int.MaxValue)
                                    {
                                        throw new IOException(
                                            "No available blurred output name was found."
                                        );
                                    }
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
                                        failure = AppendError(
                                            failure,
                                            $"Could not remove temporary blur file: {cleanupError.Message}"
                                        );
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                failure = AppendError(
                    failure,
                    $"Failed to write blurred image for '{assetPath}': {exception.Message}"
                );
            }
            finally
            {
                failure = ReleaseTexture(blurred, failure);
                failure = ReleaseTexture(decoded, failure);

                if (importerSettingsChanged)
                {
                    try
                    {
                        TextureImporter currentImporter =
                            AssetImporter.GetAtPath(assetPath) as TextureImporter;
                        if (currentImporter == null)
                        {
                            failure = AppendError(
                                failure,
                                $"Could not restore texture importer for '{assetPath}'."
                            );
                        }
                        else
                        {
                            currentImporter.isReadable = originalReadable;
                            currentImporter.textureCompression = originalCompression;
                            currentImporter.SaveAndReimport();
                        }
                    }
                    catch (Exception exception)
                    {
                        failure = AppendError(
                            failure,
                            $"Could not restore texture importer for '{assetPath}': {exception.Message}"
                        );
                    }
                }
            }

            if (wroteOutput && qualityLoss != null)
            {
                Debug.LogWarning($"'{assetPath}' was blurred {qualityLoss}.");
            }

            if (wroteOutput && importOutput)
            {
                try
                {
                    AssetDatabase.ImportAsset(
                        producedPath,
                        ImportAssetOptions.ForceSynchronousImport
                    );
                }
                catch (Exception exception)
                {
                    failure = AppendError(
                        failure,
                        $"Could not import blurred image '{producedPath}': {exception.Message}"
                    );
                }
            }

            outputPath = producedPath;
            error = failure;
            return wroteOutput && string.IsNullOrWhiteSpace(failure);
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

        private static string ReleaseTexture(Texture2D texture, string failure)
        {
            if (texture == null)
            {
                return failure;
            }

            try
            {
                UnityEngine.Object.DestroyImmediate(texture);
                return failure;
            }
            catch (Exception exception)
            {
                return AppendError(
                    failure,
                    $"Could not release temporary blur texture: {exception.Message}"
                );
            }
        }

        private static string AppendError(string existing, string additional)
        {
            return string.IsNullOrWhiteSpace(existing) ? additional : $"{existing} {additional}";
        }
    }
#endif
}
