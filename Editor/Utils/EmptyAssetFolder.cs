// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using UnityEditor;
    using WallstopStudios.UnityHelpers.Editor.Validation;

    /// <summary>Deletes asset folders that hold nothing on disk.</summary>
    /// <remarks>
    /// The asset database does not list files such as <c>.gitkeep</c> or folders such as <c>Source~</c>, but
    /// deletes them with their folder, so only the disk shows whether a folder is empty.
    /// </remarks>
    internal static class EmptyAssetFolder
    {
        private const string MetaExtension = ".meta";

        /// <summary>Deletes a folder, unless it holds anything or cannot be read.</summary>
        /// <returns>Whether the folder was deleted.</returns>
        internal static bool TryDelete(string assetFolder)
        {
            return AssetDatabase.IsValidFolder(assetFolder)
                && IsEmpty(AuthoredAssetPaths.ToFileSystemPath(assetFolder))
                && AssetDatabase.DeleteAsset(assetFolder);
        }

        private static bool IsEmpty(string directory)
        {
            try
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    if (!File.Exists(entry) || !IsLeftover(entry))
                    {
                        return false;
                    }
                }

                return true;
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        // File managers write their own files, and a .meta file can outlast the file it belonged to.
        private static bool IsLeftover(string file)
        {
            string subject = file.EndsWith(MetaExtension, StringComparison.OrdinalIgnoreCase)
                ? file.Substring(0, file.Length - MetaExtension.Length)
                : file;
            string name = Path.GetFileName(subject);
            return string.Equals(name, ".DS_Store", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Thumbs.db", StringComparison.OrdinalIgnoreCase)
                || (!File.Exists(subject) && !Directory.Exists(subject));
        }
    }
#endif
}
