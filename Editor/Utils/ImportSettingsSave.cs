// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using System.Threading;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Sprites;

    /// <summary>Saves import settings and reports when they did not reach the .meta file.</summary>
    /// <remarks>
    /// Unity does not document how a failed .meta write shows. So the file is checked before the importer
    /// changes, which also keeps a refused change out of memory, and every known sign is checked after it.
    /// </remarks>
    internal static class ImportSettingsSave
    {
        private const string MetaExtension = ".meta";

        /// <summary>Whether the .meta file of an importer can be written. Call this before changing the importer.</summary>
        internal static bool CanSave(AssetImporter importer, out string error)
        {
            string metaPath = importer.assetPath + MetaExtension;
            try
            {
                if (
                    !AssetDatabase.IsMetaFileOpenForEdit(
                        importer,
                        out string reason,
                        StatusQueryOptions.ForceUpdate
                    ) && !AssetDatabase.MakeEditable(metaPath)
                )
                {
                    error = string.IsNullOrWhiteSpace(reason)
                        ? $"Could not save '{metaPath}': the file is not open for edit."
                        : $"Could not save '{metaPath}': {reason}";
                    return false;
                }

                string fullPath = ToFullMetaPath(importer);
                if (File.Exists(fullPath))
                {
                    if ((File.GetAttributes(fullPath) & FileAttributes.ReadOnly) != 0)
                    {
                        error = $"Could not save '{metaPath}': the file is read-only.";
                        return false;
                    }

                    // Opening the file finds missing rights and locks, and changes nothing.
                    using FileStream _ = new(
                        fullPath,
                        FileMode.Open,
                        FileAccess.Write,
                        FileShare.ReadWrite
                    );
                }

                error = null;
                return true;
            }
            catch (Exception exception)
            {
                error = $"Could not save '{metaPath}': {exception.Message}";
                return false;
            }
        }

        /// <summary>Writes the changed settings of an importer, and imports its asset again if asked to.</summary>
        /// <param name="settingsChanged">
        /// Whether a setting has another value now. Unity need not write equal settings again, so only then is a
        /// file that was not written an error.
        /// </param>
        /// <returns>Whether no sign was found that the .meta file still has the old settings.</returns>
        internal static bool TrySave(
            AssetImporter importer,
            bool reimport,
            bool settingsChanged,
            out string error
        )
        {
            if (importer == null)
            {
                error = "Could not save import settings: the asset no longer exists.";
                return false;
            }

            string path = importer.assetPath;
            string metaPath = path + MetaExtension;
            string nativeError = null;
            Application.LogCallback captureError = (message, _, type) =>
            {
                if (
                    type is LogType.Error or LogType.Exception or LogType.Assert
                    && message != null
                    && Helpers.HasAssetPathToken(message.SanitizePath(), metaPath)
                )
                {
                    Interlocked.CompareExchange(ref nativeError, message, null);
                }
            };
            Application.logMessageReceivedThreaded += captureError;
            try
            {
                string fullPath = ToFullMetaPath(importer);
                DateTime writtenBefore = File.GetLastWriteTimeUtc(fullPath);
                // An import waits while the caller has an asset batch open, so the write does not rely on it.
                AssetDatabase.WriteImportSettingsIfDirty(path);
                if (reimport)
                {
                    importer.SaveAndReimport();
                }

                bool notWritten =
                    !File.Exists(fullPath)
                    || (
                        settingsChanged
                        && importer != null
                        && EditorUtility.IsDirty(importer)
                        && File.GetLastWriteTimeUtc(fullPath) == writtenBefore
                    );
                string failure = Volatile.Read(ref nativeError);
                if (failure == null && !notWritten)
                {
                    error = null;
                    return true;
                }

                error =
                    $"Could not save '{metaPath}': {failure ?? "Unity did not write the file."}";
                return false;
            }
            catch (Exception exception)
            {
                error = $"Could not save '{metaPath}': {exception.Message}";
                return false;
            }
            finally
            {
                Application.logMessageReceivedThreaded -= captureError;
            }
        }

        /// <summary>Joins the first error of a run with the number of other assets that failed.</summary>
        internal static string DescribeFailures(string firstError, int failureCount)
        {
            return failureCount <= 1
                ? firstError
                : $"{firstError} {failureCount - 1} more could not be saved.";
        }

        private static string ToFullMetaPath(AssetImporter importer)
        {
            return SourceImageFile.ToPhysicalPath(importer.assetPath) + MetaExtension;
        }
    }
#endif
}
