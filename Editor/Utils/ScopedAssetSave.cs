// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Validation.Continuous;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;

    /// <summary>Writes one known asset without saving the project's other dirty assets.</summary>
    internal static class ScopedAssetSave
    {
        private const string NotWritten = "Unity did not write the file.";

        /// <summary>Writes an asset if it is dirty, and leaves it dirty when the write does not land.</summary>
        /// <returns>Whether the asset's current state is on disk, so an older copy can be removed.</returns>
        /// <remarks>
        /// Unity documents that <see cref="AssetDatabase.SaveAssetIfDirty(Object)"/> skips
        /// <c>AssetModificationProcessor.OnWillSaveAssets</c>, where version control normally checks
        /// files out, although 6000.6 calls it. So this checks the file out itself, refuses a
        /// read-only file, and queues the on-save validation that the callback would have queued.
        /// </remarks>
        internal static bool TrySave(Object asset, out string error)
        {
            if (asset == null)
            {
                error = "The asset to save is missing.";
                return false;
            }
            bool dirty = EditorUtility.IsDirty(asset);
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrWhiteSpace(path))
            {
                // An asset created inside the current batch is on disk before Unity reports its path.
                if (!dirty && EditorUtility.IsPersistent(asset))
                {
                    error = null;
                    return true;
                }
                error = $"'{asset.name}' has no project asset path to save to.";
                return false;
            }

            try
            {
                string absolutePath = Path.GetFullPath(FileUtil.GetPhysicalPath(path));
                if (!dirty)
                {
                    bool exists = File.Exists(absolutePath);
                    error = exists ? null : $"'{path}' is missing on disk.";
                    return exists;
                }
                if (
                    !AssetDatabase.IsOpenForEdit(
                        path,
                        out string reason,
                        StatusQueryOptions.ForceUpdate
                    ) && !AssetDatabase.MakeEditable(path)
                )
                {
                    error = string.IsNullOrWhiteSpace(reason)
                        ? $"Could not save '{path}': the file is not open for edit."
                        : $"Could not save '{path}': {reason}";
                    return false;
                }
                if (
                    File.Exists(absolutePath)
                    && (File.GetAttributes(absolutePath) & FileAttributes.ReadOnly) != 0
                )
                {
                    error = $"Could not save '{path}': the file is read-only.";
                    return false;
                }

                string writeError = Write(asset, path, absolutePath.SanitizePath());
                if (writeError == null && File.Exists(absolutePath))
                {
                    ValidationSaveProcessor.QueueSaved(new[] { path });
                    error = null;
                    return true;
                }
                EditorUtility.SetDirty(asset);
                error = $"Could not save '{path}': {writeError ?? NotWritten}";
                return false;
            }
            catch (Exception exception)
            {
                error = $"Could not save '{path}': {exception.Message}";
                return false;
            }
        }

        /// <summary>Writes an asset if it is dirty, and logs a warning when the write does not land.</summary>
        internal static bool SaveOrWarn(Object asset)
        {
            if (TrySave(asset, out string error))
            {
                return true;
            }
            Debug.LogWarning(error, asset);
            return false;
        }

        /*
            Unity's inspector saves every prefab with SavePrefabAsset. A plain asset save fails on
            Unity 2021.3, and may crash the editor on a variant or a nested prefab. SavePrefabAsset
            can itself crash some 6000.x editors (UUM-144557), so those use it only where they must.
        */
        private static bool NeedsPrefabSave(GameObject prefab)
        {
#if UNITY_6000_0_OR_NEWER
            using PooledResource<List<Transform>> transformLease = Buffers<Transform>.List.Get(
                out List<Transform> transforms
            );
            prefab.GetComponentsInChildren(true, transforms);
            foreach (Transform transform in transforms)
            {
                if (PrefabUtility.GetPrefabInstanceHandle(transform) != null)
                {
                    return true;
                }
            }

            return false;
#else
            return true;
#endif
        }

        private static string Write(Object asset, string path, string absolutePath)
        {
            bool written;
            string nativeError = null;
            Application.LogCallback captureError = (message, _, type) =>
            {
                if (
                    type is not (LogType.Error or LogType.Exception or LogType.Assert)
                    || message == null
                )
                {
                    return;
                }
                string normalizedMessage = message.SanitizePath();
                if (
                    Helpers.HasAssetPathToken(normalizedMessage, path)
                    || Helpers.HasAssetPathToken(normalizedMessage, absolutePath)
                )
                {
                    Interlocked.CompareExchange(ref nativeError, message, null);
                }
            };
            Application.logMessageReceivedThreaded += captureError;
            try
            {
                bool isPrefab = path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
                GameObject prefab = isPrefab
                    ? AssetDatabase.LoadMainAssetAtPath(path) as GameObject
                    : null;
                if (isPrefab && prefab == null)
                {
                    return "Unity could not load the prefab.";
                }
                if (isPrefab && NeedsPrefabSave(prefab))
                {
                    PrefabUtility.SavePrefabAsset(prefab, out written);
                    if (written)
                    {
                        // A project's own import code can log an error about a file that was saved.
                        return null;
                    }
                }
                else
                {
                    AssetDatabase.SaveAssetIfDirty(asset);
                    written = !EditorUtility.IsDirty(asset);
                }
            }
            finally
            {
                Application.logMessageReceivedThreaded -= captureError;
            }
            return Volatile.Read(ref nativeError) ?? (written ? null : NotWritten);
        }
    }
#endif
}
