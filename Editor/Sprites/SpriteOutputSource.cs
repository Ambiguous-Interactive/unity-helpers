// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Remembers which sprite each separate output file came from.
    /// </summary>
    /// <remarks>
    /// A stamp in the PNG file lasts as long as the file, also when a tool of this package changes the picture.
    /// A program that saves another picture over the file drops the stamp, so only the stamp proves a source.
    /// The editor also keeps a record until it closes, which covers tools that do not stamp their files. It
    /// can only warn about another source.
    /// </remarks>
    internal static class SpriteOutputSource
    {
        private const string KeyPrefix = "WallstopStudios.UnityHelpers.SpriteOutputSource:";
        private const string StampName = "WallstopStudios.UnityHelpers.SpriteOutputSource";
        private const char Separator = '\n';
        private const int StampSearchLength = 8192;

        /// <summary>Records the source of a file that was just written.</summary>
        /// <remarks>
        /// When Unity already imported the file, the record ends with that asset, so another file that takes its
        /// place later is not mistaken for it.
        /// </remarks>
        /// <param name="outputPath">Asset path of the written file.</param>
        /// <param name="sourcePath">Asset path of the source texture.</param>
        /// <param name="region">Names the part of the source, for a source that holds several sprites.</param>
        internal static void Record(string outputPath, string sourcePath, string region = "")
        {
            SessionState.SetString(
                Key(outputPath),
                outputPath
                    + Separator
                    + ExistingGuid(outputPath)
                    + Separator
                    + Describe(sourcePath, region)
            );
        }

        /// <summary>Returns a PNG that names its source, so a later editor session still knows it.</summary>
        internal static byte[] Stamp(byte[] png, string sourcePath, string region)
        {
            return PngTextChunk.Insert(png, StampName, Describe(sourcePath, region));
        }

        /// <summary>Keeps the record in a PNG file when a tool writes a changed picture over that file.</summary>
        internal static byte[] KeepStamp(byte[] png, string outputPath)
        {
            return TryReadStamp(ToFullPath(outputPath), out string stamp)
                ? PngTextChunk.Insert(png, StampName, stamp)
                : png;
        }

        /// <summary>Whether the stamp of an existing output names this source, or any part of it.</summary>
        /// <param name="outputPath">Asset path of the existing file.</param>
        /// <param name="sourcePath">Asset path of the source texture.</param>
        /// <param name="otherSource">The other source it came from, or null when nothing is known.</param>
        /// <param name="region">The recorded part of the source, or null when nothing is known.</param>
        internal static bool IsFrom(
            string outputPath,
            string sourcePath,
            out string otherSource,
            out string region
        )
        {
            if (!TryGetStamp(outputPath, out string[] stamp))
            {
                otherSource = null;
                region = null;
                return false;
            }

            bool isSource = IsSource(stamp, sourcePath, out string recordedSource);
            otherSource = isSource ? null : recordedSource;
            region = stamp[2];
            return isSource;
        }

        /// <summary>Whether an existing output is known to hold something else than the whole of a source.</summary>
        /// <remarks>
        /// Paths that differ only in case count as the same path, because they are one file on Windows and macOS.
        /// </remarks>
        internal static bool TryGetOther(
            string outputPath,
            string sourcePath,
            out string otherSource
        )
        {
            string other = null;
            if (
                TryGetStamp(outputPath, out string[] record)
                || TryGetSessionRecord(outputPath, out record)
            )
            {
                bool isSource = IsSource(record, sourcePath, out string recordedSource);
                if (!isSource)
                {
                    other = recordedSource;
                }
                else if (!string.IsNullOrWhiteSpace(record[2]))
                {
                    other = sourcePath;
                }
            }
            otherSource = other;
            return other != null;
        }

        /* A source that was deleted and added again has a new GUID, so its path identifies it. That applies
           only when no asset has the recorded GUID any more: one that still exists is the source, wherever it
           is now. Nothing else in the record can contradict the path, because the region is a part of a sheet
           that may have changed, and refusing here would end every update of a sheet that was added again. */
        private static bool IsSource(string[] record, string sourcePath, out string recordedSource)
        {
            string guid = record[0];
            if (
                !string.IsNullOrWhiteSpace(guid)
                && string.Equals(
                    guid,
                    AssetDatabase.AssetPathToGUID(sourcePath),
                    StringComparison.Ordinal
                )
            )
            {
                recordedSource = sourcePath;
                return true;
            }

            string currentPath = AssetDatabase.GUIDToAssetPath(guid);
            if (
                !string.IsNullOrWhiteSpace(currentPath)
                && string.Equals(guid, ExistingGuid(currentPath), StringComparison.Ordinal)
            )
            {
                recordedSource = currentPath;
                return false;
            }

            recordedSource = "a deleted sprite";
            return string.Equals(record[1], sourcePath, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Reads the source GUID, source path and region from a file, in that order.</summary>
        private static bool TryGetStamp(string outputPath, out string[] stamp)
        {
            string[] parts = TryReadStamp(ToFullPath(outputPath), out string text)
                ? text.Split(Separator)
                : null;
            bool isComplete = parts is { Length: 3 };
            stamp = isComplete ? parts : null;
            return isComplete;
        }

        /// <summary>Finds what <see cref="Record"/> noted in this editor session, in the order of the stamp.</summary>
        private static bool TryGetSessionRecord(string outputPath, out string[] record)
        {
            string[] kept = SessionState
                .GetString(Key(outputPath), string.Empty)
                .Split(Separator, 3);
            if (
                kept.Length == 3
                && File.Exists(ToFullPath(kept[0]))
                && (
                    string.IsNullOrWhiteSpace(kept[1])
                    || string.Equals(kept[1], ExistingGuid(kept[0]), StringComparison.Ordinal)
                )
            )
            {
                string[] parts = kept[2].Split(Separator);
                if (parts.Length == 3)
                {
                    record = parts;
                    return true;
                }
            }

            record = null;
            return false;
        }

        private static bool TryReadStamp(string fullPath, out string stamp)
        {
            if (File.Exists(fullPath))
            {
                try
                {
                    using FileStream stream = File.OpenRead(fullPath);
                    using PooledArray<byte> startLease = SystemArrayPool<byte>.Get(
                        StampSearchLength,
                        out byte[] start
                    );
                    int offset = 0;
                    while (offset < StampSearchLength)
                    {
                        int read = stream.Read(start, offset, StampSearchLength - offset);
                        if (read <= 0)
                        {
                            break;
                        }
                        offset += read;
                    }

                    return PngTextChunk.TryRead(start.AsSpan(0, offset), StampName, out stamp);
                }
                catch (Exception exception)
                    when (exception is IOException or UnauthorizedAccessException)
                {
                    // A file that cannot be read has no known source, like a file without a stamp.
                }
            }

            stamp = null;
            return false;
        }

        private static string Describe(string sourcePath, string region)
        {
            return AssetDatabase.AssetPathToGUID(sourcePath)
                + Separator
                + sourcePath
                + Separator
                + region;
        }

        private static string ExistingGuid(string assetPath)
        {
            return AssetDatabase.AssetPathToGUID(
                assetPath,
                AssetPathToGUIDOptions.OnlyExistingAssets
            );
        }

        private static string Key(string outputPath)
        {
            return KeyPrefix + Path.GetFullPath(ToFullPath(outputPath)).ToLowerInvariant();
        }

        private static string ToFullPath(string assetPath)
        {
            return Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
        }
    }
#endif
}
