// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using PackageInfo = UnityEditor.PackageManager.PackageInfo;

    /// <summary>
    /// Reads image files directly, because an imported texture can be smaller, compressed or converted.
    /// </summary>
    internal static class SourceImageFile
    {
        internal const string SixteenBitLoss =
            "the file stores 16 bits per channel, and the result has 8";

        internal const string AnimationLoss = "an animated PNG would lose its other frames";

        internal const string LossyImport =
            "its imported pixels differ from the file, because the import limits its size, compresses it or replaces its alpha";

        private const int PngBitDepthOffset = 24;
        private const int PngSignatureLength = 8;
        private const int PngChunkOverhead = 12;
        private const int PngHeaderEnd = PngSignatureLength + PngChunkOverhead + 13;

        private static readonly byte[] PngSignature =
        {
            0x89,
            0x50,
            0x4E,
            0x47,
            0x0D,
            0x0A,
            0x1A,
            0x0A,
        };

        private static readonly string[] DecodableExtensions = { ".png", ".jpg", ".jpeg" };

        // Files of these types hold one image with at most 8 bits per channel, except for some PNG files.
        private static readonly string[] ReplaceableExtensions =
        {
            ".png",
            ".jpg",
            ".jpeg",
            ".tga",
            ".bmp",
        };

        /// <summary>Whether Unity can decode this kind of file without its importer.</summary>
        internal static bool CanDecode(string assetPath)
        {
            return SpriteFileExtensions.HasAny(assetPath, DecodableExtensions);
        }

        /// <summary>Decodes the stored pixels of an image file into a new readable texture the caller must destroy.</summary>
        internal static bool TryDecode(
            string assetPath,
            out Texture2D texture,
            out byte[] encoded,
            out string error
        )
        {
            Texture2D decoded = null;
            string failure;
            try
            {
                byte[] bytes = File.ReadAllBytes(ToPhysicalPath(assetPath));
                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                bool loaded;
                bool legacyGamma = ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior;
                ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior = false;
                try
                {
                    loaded = ImageConversion.LoadImage(decoded, bytes, false);
                }
                finally
                {
                    ImageConversion.EnableLegacyPngGammaRuntimeLoadBehavior = legacyGamma;
                }
                if (loaded)
                {
                    texture = decoded;
                    encoded = bytes;
                    error = null;
                    return true;
                }

                failure = $"The image file at '{assetPath}' could not be decoded.";
            }
            catch (Exception exception)
            {
                failure = $"The image file at '{assetPath}' could not be read: {exception.Message}";
            }

            if (decoded != null)
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }
            texture = null;
            encoded = null;
            error = failure;
            return false;
        }

        /// <summary>Whether the importer uses the alpha in the file, or the file has none to ignore.</summary>
        internal static bool ImportsSourceAlpha(TextureImporter importer)
        {
            return importer.alphaSource == TextureImporterAlphaSource.FromInput
                || (
                    importer.alphaSource == TextureImporterAlphaSource.None
                    && !importer.DoesSourceTextureHaveAlpha()
                );
        }

        /// <summary>Explains what is lost when an 8-bit PNG of one image replaces a file, or returns null.</summary>
        internal static string DescribeOverwriteLoss(string assetPath, byte[] encoded)
        {
            if (!SpriteFileExtensions.HasAny(assetPath, ReplaceableExtensions))
            {
                return $"a {Path.GetExtension(assetPath)} file can hold layers, frames or color data that a PNG cannot keep";
            }
            if (IsAnimatedPng(encoded))
            {
                return AnimationLoss;
            }
            return HasSixteenBitChannels(encoded) ? SixteenBitLoss : null;
        }

        /// <summary>Whether a PNG stores more than Unity's 8-bit PNG encoder can write back.</summary>
        internal static bool HasSixteenBitChannels(byte[] encoded)
        {
            return HasPngHeader(encoded) && encoded[PngBitDepthOffset] == 16;
        }

        /// <summary>Reads only the start of an image file, enough for <see cref="HasSixteenBitChannels"/>.</summary>
        internal static byte[] ReadHeader(string assetPath)
        {
            using FileStream stream = File.OpenRead(ToPhysicalPath(assetPath));
            byte[] header = new byte[PngHeaderEnd];
            _ = TryFill(stream, header);
            return header;
        }

        /// <summary>Checks a PNG for animation without reading the compressed pixels into memory.</summary>
        internal static byte[] ReadHeader(string assetPath, out bool animated)
        {
            using FileStream stream = File.OpenRead(ToPhysicalPath(assetPath));
            byte[] header = new byte[PngHeaderEnd];
            animated =
                TryFill(stream, header) && HasPngHeader(header) && HasAnimationControl(stream);
            return header;
        }

        /// <summary>Checks the exact bytes decoded for an overwrite, even if a preview already ran.</summary>
        internal static bool IsAnimatedPng(byte[] encoded)
        {
            if (!HasPngHeader(encoded))
            {
                return false;
            }
            using MemoryStream stream = new(encoded, writable: false);
            stream.Position = PngHeaderEnd;
            return HasAnimationControl(stream);
        }

        /// <summary>Whether an imported texture still holds every pixel and channel of its source file.</summary>
        internal static bool IsImportedWithoutLoss(TextureImporter importer, Texture2D imported)
        {
            return ImportsSourceAlpha(importer) && IsImportedInFull(importer, imported);
        }

        /// <summary>Whether an imported texture has the size of its source file and is not compressed.</summary>
        internal static bool IsImportedInFull(TextureImporter importer, Texture2D imported)
        {
            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            return imported.width == width
                && imported.height == height
                && imported.format
                    is TextureFormat.RGBA32
                        or TextureFormat.ARGB32
                        or TextureFormat.BGRA32
                        or TextureFormat.RGB24;
        }

        /// <summary>Gives a PNG the gamma its source declares, because decoded pixels are not gamma corrected.</summary>
        internal static byte[] WithSourceGamma(byte[] png, byte[] source)
        {
            if (
                !HasPngHeader(png)
                || !HasPngHeader(source)
                || !TryFindGammaChunk(source, out int chunkStart, out int chunkLength)
            )
            {
                return png;
            }

            int pngLength = png.Length;
            byte[] result = new byte[pngLength + chunkLength];
            Buffer.BlockCopy(png, 0, result, 0, PngHeaderEnd);
            Buffer.BlockCopy(source, chunkStart, result, PngHeaderEnd, chunkLength);
            Buffer.BlockCopy(
                png,
                PngHeaderEnd,
                result,
                PngHeaderEnd + chunkLength,
                pngLength - PngHeaderEnd
            );
            return result;
        }

        /// <summary>Finds the file of an asset, also when its package lies outside the project.</summary>
        internal static string ToPhysicalPath(string assetPath)
        {
            if (!assetPath.StartsWith("Packages/", StringComparison.Ordinal))
            {
                return Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
            }

            PackageInfo package = PackageInfo.FindForAssetPath(assetPath);
            if (package == null)
            {
                throw new FileNotFoundException("The package that contains it was not found.");
            }
            return Path.Combine(
                package.resolvedPath,
                assetPath.Substring(package.assetPath.Length + 1)
            );
        }

        internal static bool HasPngHeader(byte[] bytes)
        {
            return bytes != null
                && PngHeaderEnd <= bytes.Length
                && bytes.AsSpan(0, PngSignatureLength).SequenceEqual(PngSignature);
        }

        // acTL precedes the image data. Skip payloads so text cannot masquerade as a chunk.
        private static bool HasAnimationControl(Stream stream)
        {
            const int ChunkHeaderSize = 8;
            byte[] chunk = new byte[ChunkHeaderSize];
            long end = stream.Length;
            while (stream.Position <= end - PngChunkOverhead && TryFill(stream, chunk))
            {
                if (IsChunk(chunk, 0, 'a', 'c', 'T', 'L'))
                {
                    return true;
                }
                if (IsChunk(chunk, 0, 'I', 'D', 'A', 'T'))
                {
                    return false;
                }
                const int ChecksumSize = PngChunkOverhead - ChunkHeaderSize;
                int size = BinaryPrimitives.ReadInt32BigEndian(chunk);
                if (size < 0 || end - stream.Position - ChecksumSize < size)
                {
                    break;
                }
                stream.Position += (long)size + ChecksumSize;
            }
            return false;
        }

        private static bool TryFill(Stream stream, byte[] buffer)
        {
            int offset = 0;
            int length = buffer.Length;
            while (offset < length)
            {
                int read = stream.Read(buffer, offset, length - offset);
                if (read <= 0)
                {
                    return false;
                }
                offset += read;
            }
            return true;
        }

        private static bool TryFindGammaChunk(byte[] png, out int start, out int length)
        {
            int total = png.Length;
            int offset = PngSignatureLength;
            while (offset <= total - PngChunkOverhead)
            {
                int dataLength =
                    (png[offset] << 24)
                    | (png[offset + 1] << 16)
                    | (png[offset + 2] << 8)
                    | png[offset + 3];
                if (dataLength < 0 || total - offset - PngChunkOverhead < dataLength)
                {
                    break;
                }
                if (IsChunk(png, offset, 'g', 'A', 'M', 'A'))
                {
                    start = offset;
                    length = PngChunkOverhead + dataLength;
                    return true;
                }
                if (IsChunk(png, offset, 'I', 'D', 'A', 'T'))
                {
                    break;
                }

                offset += PngChunkOverhead + dataLength;
            }

            start = 0;
            length = 0;
            return false;
        }

        private static bool IsChunk(
            byte[] png,
            int offset,
            char first,
            char second,
            char third,
            char fourth
        )
        {
            return png[offset + 4] == first
                && png[offset + 5] == second
                && png[offset + 6] == third
                && png[offset + 7] == fourth;
        }
    }
#endif
}
