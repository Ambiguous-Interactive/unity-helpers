// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using PackageInfo = UnityEditor.PackageManager.PackageInfo;

    /// <summary>
    /// Reads image files directly, because an imported texture can be smaller, compressed or converted.
    /// </summary>
    internal static class SourceImageFile
    {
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
            try
            {
                byte[] bytes = File.ReadAllBytes(ToPhysicalPath(assetPath));
                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (ImageConversion.LoadImage(decoded, bytes, false))
                {
                    texture = decoded;
                    encoded = bytes;
                    error = null;
                    return true;
                }

                error = $"The image file at '{assetPath}' could not be decoded.";
            }
            catch (Exception exception)
            {
                error = $"The image file at '{assetPath}' could not be read: {exception.Message}";
            }

            if (decoded != null)
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }
            texture = null;
            encoded = null;
            return false;
        }

        /// <summary>Whether an imported texture still holds every pixel and channel of its source file.</summary>
        internal static bool IsImportedWithoutLoss(TextureImporter importer, Texture2D imported)
        {
            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            return importer.alphaSource == TextureImporterAlphaSource.FromInput
                && imported.width == width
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

        private static string ToPhysicalPath(string assetPath)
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

        private static bool HasPngHeader(byte[] bytes)
        {
            return bytes != null
                && PngHeaderEnd <= bytes.Length
                && bytes.AsSpan(0, PngSignatureLength).SequenceEqual(PngSignature);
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
