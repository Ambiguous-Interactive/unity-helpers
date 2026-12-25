// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor
{
#if UNITY_EDITOR
    using System;
    using UnityEngine;
    using UnityEditor;
    using System.Collections.Generic;
    using System.IO;
    using UnityEngine.Serialization;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Utils;
    using Debug = UnityEngine.Debug;

    [Serializable]
    public sealed class DirectoryUsageData
    {
        public string path;
        public int count;
        public long lastUsedTicks;

        public DirectoryUsageData(string p)
        {
            path = p;
            count = 0;
            lastUsedTicks = DateTime.UtcNow.Ticks;
        }

        public void MarkUsed()
        {
            ++count;
            lastUsedTicks = DateTime.UtcNow.Ticks;
        }
    }

    [Serializable]
    public sealed class ContextHistory
    {
        public string contextKey;
        public List<DirectoryUsageData> directories = new();

        public ContextHistory() { }

        public ContextHistory(string key)
        {
            contextKey = key;
        }

        public DirectoryUsageData GetOrAddDirectory(string path)
        {
            DirectoryUsageData dirData = null;
            foreach (DirectoryUsageData candidateDirectoryData in directories)
            {
                if (string.Equals(candidateDirectoryData.path, path, StringComparison.Ordinal))
                {
                    dirData = candidateDirectoryData;
                    break;
                }
            }
            if (dirData != null)
            {
                return dirData;
            }

            dirData = new DirectoryUsageData(path);
            directories.Add(dirData);
            return dirData;
        }
    }

    [Serializable]
    public sealed class ToolHistory
    {
        public string toolName;
        public List<ContextHistory> contexts = new();

        public ToolHistory() { }

        public ToolHistory(string name)
        {
            toolName = name;
        }

        public ContextHistory GetOrAddContext(string contextKey)
        {
            ContextHistory context = null;
            foreach (ContextHistory candidateContext in contexts)
            {
                if (
                    string.Equals(candidateContext.contextKey, contextKey, StringComparison.Ordinal)
                )
                {
                    context = candidateContext;
                    break;
                }
            }
            if (context != null)
            {
                return context;
            }

            context = new ContextHistory(contextKey);
            contexts.Add(context);
            return context;
        }
    }

    [WallstopStudios.UnityHelpers.Core.Attributes.ScriptableSingletonPath(
        "Wallstop Studios/Unity Helpers/Editor"
    )]
    [WallstopStudios.UnityHelpers.Core.Attributes.AllowDuplicateCleanup]
    public sealed class PersistentDirectorySettings
        : ScriptableObjectSingleton<PersistentDirectorySettings>
    {
        internal const string ResourcesRoot = "Assets/Resources";
        internal const string SubPath = "Wallstop Studios/Unity Helpers/Editor";
        internal const string LegacySubPath = "Wallstop Studios/Editor";

        /// <summary>
        /// The root folder for all Wallstop Studios assets. This folder must NEVER be deleted
        /// as it contains production, client-facing data.
        /// </summary>
        internal const string WallstopStudiosRoot = ResourcesRoot + "/Wallstop Studios";

        internal static string TargetFolder => SanitizePath(Path.Combine(ResourcesRoot, SubPath));

        internal static string TargetAssetPath =>
            SanitizePath(
                Path.Combine(TargetFolder, nameof(PersistentDirectorySettings) + ".asset")
            );

        internal static string LegacyFolder =>
            SanitizePath(Path.Combine(ResourcesRoot, LegacySubPath));

        internal static string LegacyAssetPath =>
            SanitizePath(
                Path.Combine(LegacyFolder, nameof(PersistentDirectorySettings) + ".asset")
            );

        [FormerlySerializedAs("allToolHistories")]
        [SerializeField]
        private List<ToolHistory> _allToolHistories = new();

        /// <summary>
        /// Scans for and removes empty folders under Assets/Resources/Wallstop Studios that may have been
        /// left behind from previous versions of this package. This is safe to call at any time.
        /// </summary>
        internal static void CleanupLegacyEmptyFolders()
        {
            try
            {
                string wallstopRoot = SanitizePath(Path.Combine(ResourcesRoot, "Wallstop Studios"));
                if (!AssetDatabase.IsValidFolder(wallstopRoot))
                {
                    return;
                }

                bool anyDeleted = CleanupEmptyFoldersRecursive(wallstopRoot);
                if (anyDeleted)
                {
                    AssetDatabase.Refresh();
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(
                    $"CleanupLegacyEmptyFolders encountered an issue: {e}"
                );
            }
        }

        /// <summary>
        /// Runs the migration logic to consolidate all PersistentDirectorySettings assets
        /// into the canonical target location. This method is idempotent and safe to call multiple times.
        /// </summary>
        /// <returns>The target PersistentDirectorySettings instance after migration, or null if migration failed.</returns>
        internal static PersistentDirectorySettings RunMigration()
        {
            try
            {
                string targetFolder = TargetFolder;
                string targetAssetPath = TargetAssetPath;

                EnsureFolderExists(ResourcesRoot);
                EnsureFolderExists(targetFolder);

                string[] guids = AssetDatabase.FindAssets(
                    "t:" + nameof(PersistentDirectorySettings)
                );
                using (Buffers<string>.List.Get(out List<string> candidatePaths))
                {
                    using (
                        SetBuffers<string>
                            .GetHashSetPool(StringComparer.OrdinalIgnoreCase)
                            .Get(out HashSet<string> seen)
                    )
                    {
                        foreach (string guid in guids)
                        {
                            string path = AssetDatabase.GUIDToAssetPath(guid);
                            if (string.IsNullOrWhiteSpace(path))
                            {
                                continue;
                            }
                            string sanitized = SanitizePath(path);
                            if (seen.Add(sanitized))
                            {
                                candidatePaths.Add(sanitized);
                            }
                        }
                    }

                    PersistentDirectorySettings target =
                        AssetDatabase.LoadAssetAtPath<PersistentDirectorySettings>(targetAssetPath);

                    if (target == null && candidatePaths.Count == 0)
                    {
                        target = CreateInstance<PersistentDirectorySettings>();
                        AssetDatabase.CreateAsset(target, targetAssetPath);
                        ScopedAssetSave.SaveOrWarn(target);
                        AssetDatabase.Refresh();
                        return target;
                    }

                    if (target == null && 0 < candidatePaths.Count)
                    {
                        string primaryPath = candidatePaths[0];
                        PersistentDirectorySettings primary =
                            AssetDatabase.LoadAssetAtPath<PersistentDirectorySettings>(primaryPath);
                        if (primary != null && !PathsEqual(primaryPath, targetAssetPath))
                        {
                            string moveResult = AssetDatabase.MoveAsset(
                                primaryPath,
                                targetAssetPath
                            );
                            if (string.IsNullOrWhiteSpace(moveResult))
                            {
                                ScopedAssetSave.SaveOrWarn(primary);
                                AssetDatabase.Refresh();
                                TryDeleteEmptyParentFolders(primaryPath);
                                target = AssetDatabase.LoadAssetAtPath<PersistentDirectorySettings>(
                                    targetAssetPath
                                );
                                candidatePaths.RemoveAt(0);
                            }
                            else
                            {
                                UnityEngine.Debug.LogWarning(
                                    $"Failed to move {nameof(PersistentDirectorySettings)} from {primaryPath} to {targetAssetPath}: {moveResult}. Will create new and merge."
                                );

                                EnsureFolderExists(targetFolder);
                                AssetDatabase.Refresh();

                                // The primary stays a candidate, so the merge below saves it here before deleting it.
                                target = CreateInstance<PersistentDirectorySettings>();
                                AssetDatabase.CreateAsset(target, targetAssetPath);
                            }
                        }
                        else if (primary == null)
                        {
                            target = CreateInstance<PersistentDirectorySettings>();
                            AssetDatabase.CreateAsset(target, targetAssetPath);
                            candidatePaths.RemoveAt(0);
                        }
                    }

                    if (target != null && 0 < candidatePaths.Count)
                    {
                        List<string> mergedPaths = new();
                        PersistentDirectorySettings beforeMerge = Instantiate(target);
                        try
                        {
                            beforeMerge.name = target.name;
                            foreach (string path in candidatePaths)
                            {
                                if (PathsEqual(path, targetAssetPath))
                                {
                                    continue;
                                }

                                PersistentDirectorySettings other =
                                    AssetDatabase.LoadAssetAtPath<PersistentDirectorySettings>(
                                        path
                                    );
                                if (other == null)
                                {
                                    continue;
                                }

                                MergeSettings(target, other);
                                EditorUtility.SetDirty(target);
                                mergedPaths.Add(path);
                            }

                            // The merged copy must be on disk before its sources are deleted.
                            if (!ScopedAssetSave.SaveOrWarn(target))
                            {
                                // The sources remain, so keeping the merge would add their usage again.
                                EditorUtility.CopySerialized(beforeMerge, target);
                            }
                            else if (0 < mergedPaths.Count)
                            {
                                mergedPaths.RemoveAll(path => !AssetDatabase.DeleteAsset(path));
                                AssetDatabase.Refresh();

                                foreach (string deletedPath in mergedPaths)
                                {
                                    TryDeleteEmptyParentFolders(deletedPath);
                                }
                            }
                        }
                        finally
                        {
                            DestroyImmediate(beforeMerge);
                        }
                    }

                    return target;
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(
                    $"{nameof(PersistentDirectorySettings)} migration encountered an issue: {e}"
                );
                return null;
            }
        }

        internal static void MergeSettings(
            PersistentDirectorySettings target,
            PersistentDirectorySettings other
        )
        {
            if (other == null || target == null || ReferenceEquals(target, other))
            {
                return;
            }

            foreach (ToolHistory otherTool in other._allToolHistories)
            {
                if (otherTool == null || string.IsNullOrWhiteSpace(otherTool.toolName))
                {
                    continue;
                }

                ToolHistory targetTool = null;
                foreach (ToolHistory candidateToolHistory in target._allToolHistories)
                {
                    if (
                        string.Equals(
                            candidateToolHistory.toolName,
                            otherTool.toolName,
                            StringComparison.Ordinal
                        )
                    )
                    {
                        targetTool = candidateToolHistory;
                        break;
                    }
                }
                if (targetTool == null)
                {
                    ToolHistory copyTool = new(otherTool.toolName)
                    {
                        contexts = new List<ContextHistory>(),
                    };

                    foreach (ContextHistory oc in otherTool.contexts)
                    {
                        if (oc == null || string.IsNullOrWhiteSpace(oc.contextKey))
                        {
                            continue;
                        }
                        ContextHistory cc = new(oc.contextKey)
                        {
                            directories = new List<DirectoryUsageData>(),
                        };
                        foreach (DirectoryUsageData od in oc.directories)
                        {
                            if (od == null || string.IsNullOrWhiteSpace(od.path))
                            {
                                continue;
                            }
                            cc.directories.Add(
                                new DirectoryUsageData(od.path)
                                {
                                    count = od.count,
                                    lastUsedTicks = od.lastUsedTicks,
                                }
                            );
                        }
                        copyTool.contexts.Add(cc);
                    }

                    target._allToolHistories.Add(copyTool);
                    continue;
                }

                foreach (ContextHistory otherContext in otherTool.contexts)
                {
                    if (otherContext == null || string.IsNullOrWhiteSpace(otherContext.contextKey))
                    {
                        continue;
                    }

                    ContextHistory targetContext = null;
                    foreach (ContextHistory candidateContext in targetTool.contexts)
                    {
                        if (
                            string.Equals(
                                candidateContext.contextKey,
                                otherContext.contextKey,
                                StringComparison.Ordinal
                            )
                        )
                        {
                            targetContext = candidateContext;
                            break;
                        }
                    }
                    if (targetContext == null)
                    {
                        ContextHistory cc = new(otherContext.contextKey)
                        {
                            directories = new List<DirectoryUsageData>(),
                        };
                        foreach (DirectoryUsageData od in otherContext.directories)
                        {
                            if (od == null || string.IsNullOrWhiteSpace(od.path))
                            {
                                continue;
                            }
                            cc.directories.Add(
                                new DirectoryUsageData(od.path)
                                {
                                    count = od.count,
                                    lastUsedTicks = od.lastUsedTicks,
                                }
                            );
                        }
                        targetTool.contexts.Add(cc);
                        continue;
                    }

                    foreach (DirectoryUsageData od in otherContext.directories)
                    {
                        if (od == null || string.IsNullOrWhiteSpace(od.path))
                        {
                            continue;
                        }
                        DirectoryUsageData targetDirectoryData = null;
                        foreach (
                            DirectoryUsageData candidateDirectoryData in targetContext.directories
                        )
                        {
                            if (
                                string.Equals(
                                    candidateDirectoryData.path,
                                    od.path,
                                    StringComparison.Ordinal
                                )
                            )
                            {
                                targetDirectoryData = candidateDirectoryData;
                                break;
                            }
                        }
                        if (targetDirectoryData == null)
                        {
                            targetContext.directories.Add(
                                new DirectoryUsageData(od.path)
                                {
                                    count = od.count,
                                    lastUsedTicks = od.lastUsedTicks,
                                }
                            );
                        }
                        else
                        {
                            long maxTicks = Math.Max(
                                targetDirectoryData.lastUsedTicks,
                                od.lastUsedTicks
                            );
                            long sumCount = (long)targetDirectoryData.count + od.count;
                            targetDirectoryData.count =
                                int.MaxValue < sumCount ? int.MaxValue : (int)sumCount;
                            targetDirectoryData.lastUsedTicks = maxTicks;
                        }
                    }
                }
            }
        }

        [InitializeOnLoadMethod]
        private static void EnsureSingletonAndMigrate()
        {
            // Defer asset operations until Unity initialization finishes.
            EditorApplication.delayCall += () =>
            {
                // Automatic migration can open modal failure dialogs during tests; require explicit test opt-in.
                if (Utils.EditorUi.Suppress)
                {
                    return;
                }

                RunMigration();
                CleanupLegacyEmptyFolders();
            };
        }

        private static bool CleanupEmptyFoldersRecursive(string folderPath)
        {
            return CleanupEmptyFoldersRecursive(
                folderPath,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            );
        }

        private static bool CleanupEmptyFoldersRecursive(
            string folderPath,
            HashSet<string> deletedFolders
        )
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !AssetDatabase.IsValidFolder(folderPath))
            {
                return false;
            }

            // The root contains production data and must survive recursive cleanup.
            string normalizedPath = SanitizePath(folderPath);
            if (
                string.Equals(
                    normalizedPath,
                    WallstopStudiosRoot,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                bool anyDeleted = false;
                string[] subFolders = AssetDatabase.GetSubFolders(folderPath);
                if (subFolders != null)
                {
                    foreach (string subFolder in subFolders)
                    {
                        if (CleanupEmptyFoldersRecursive(subFolder, deletedFolders))
                        {
                            anyDeleted = true;
                        }
                    }
                }

                return anyDeleted;
            }

            if (string.Equals(normalizedPath, ResourcesRoot, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            bool deleted = false;

            string[] childFolders = AssetDatabase.GetSubFolders(folderPath);
            if (childFolders != null)
            {
                foreach (string subFolder in childFolders)
                {
                    if (CleanupEmptyFoldersRecursive(subFolder, deletedFolders))
                    {
                        deleted = true;
                    }
                }
            }

            // GetSubFolders can remain stale after deletions; exclude folders deleted in this pass.
            string[] remainingSubFolders = AssetDatabase.GetSubFolders(folderPath);
            int actualSubFolderCount = 0;
            if (remainingSubFolders != null)
            {
                foreach (string subFolder in remainingSubFolders)
                {
                    if (!deletedFolders.Contains(subFolder))
                    {
                        ++actualSubFolderCount;
                    }
                }
            }

            if (!AssetDatabase.IsValidFolder(folderPath))
            {
                return deleted;
            }

            string[] assets = AssetDatabase.FindAssets(string.Empty, new[] { folderPath });

            // FindAssets includes descendants, so check which results are direct children.
            bool hasDirectAssets = false;
            if (assets != null)
            {
                foreach (string guid in assets)
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrWhiteSpace(assetPath))
                    {
                        continue;
                    }

                    string assetDir = Path.GetDirectoryName(assetPath);
                    if (assetDir != null)
                    {
                        assetDir = SanitizePath(assetDir);
                    }

                    if (string.Equals(assetDir, folderPath, StringComparison.OrdinalIgnoreCase))
                    {
                        hasDirectAssets = true;
                        break;
                    }
                }
            }

            bool hasSubFolders = 0 < actualSubFolderCount;

            if (!hasDirectAssets && !hasSubFolders)
            {
                if (AssetDatabase.DeleteAsset(folderPath))
                {
                    deletedFolders.Add(folderPath);
                    deleted = true;
                }
            }

            return deleted;
        }

        private static string SanitizePath(string path)
        {
            return PathHelper.Sanitize(path);
        }

        private static bool PathsEqual(string a, string b)
        {
            return string.Equals(
                SanitizePath(a),
                SanitizePath(b),
                StringComparison.OrdinalIgnoreCase
            );
        }

        private static void EnsureFolderExists(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return;
            }

            // Use AssetDatabase folder creation outside active batches so filesystem and import state remain synchronized.
            if (!AssetDatabaseBatchHelper.EnsureAssetFolder(folderPath))
            {
                UnityEngine.Debug.LogWarning(
                    $"PersistentDirectorySettings: Failed to ensure folder '{SanitizePath(folderPath)}'."
                );
            }
        }

        private static void TryDeleteEmptyParentFolders(string assetOrFolderPath)
        {
            try
            {
                string path = SanitizePath(assetOrFolderPath);
                string folder = AssetDatabase.IsValidFolder(path)
                    ? path
                    : Path.GetDirectoryName(path);
                if (string.IsNullOrWhiteSpace(folder))
                {
                    return;
                }

                folder = SanitizePath(folder);
                while (
                    !string.IsNullOrWhiteSpace(folder)
                    && !string.Equals(folder, "Assets", StringComparison.OrdinalIgnoreCase)
                )
                {
                    if (!AssetDatabase.IsValidFolder(folder))
                    {
                        folder = Path.GetDirectoryName(folder);
                        folder = SanitizePath(folder);
                        continue;
                    }

                    string[] contents = AssetDatabase.FindAssets(string.Empty, new[] { folder });
                    if (contents == null || contents.Length == 0)
                    {
                        if (AssetDatabase.DeleteAsset(folder))
                        {
                            string parent = Path.GetDirectoryName(folder);
                            folder = SanitizePath(parent);
                            continue;
                        }
                    }
                    break;
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError(
                    $"Failed to delete {assetOrFolderPath} with error: {e}."
                );
            }
        }

        public void RecordPath(string toolName, string contextKey, string path)
        {
            if (
                string.IsNullOrWhiteSpace(toolName)
                || string.IsNullOrWhiteSpace(contextKey)
                || string.IsNullOrWhiteSpace(path)
            )
            {
                this.LogWarn($"RecordPath: toolName, contextKey, or path cannot be empty");
                return;
            }

            string sanitizedPath = PathHelper.Sanitize(path);
            if (
                !sanitizedPath.StartsWith("Assets/", StringComparison.Ordinal)
                || !AssetDatabase.IsValidFolder(sanitizedPath)
            )
            {
                if (
                    !Path.IsPathRooted(sanitizedPath)
                    && !sanitizedPath.StartsWith("Assets/", StringComparison.Ordinal)
                )
                {
                    this.LogWarn(
                        $"Recording path '{sanitizedPath}' that is not an 'Assets/' relative path or an absolute path. This might be intentional"
                    );
                }
            }

            ToolHistory tool = GetOrAddToolHistory(toolName);
            ContextHistory context = tool.GetOrAddContext(contextKey);
            DirectoryUsageData dirData = context.GetOrAddDirectory(sanitizedPath);
            dirData.MarkUsed();
            EditorUtility.SetDirty(this);
            if (EditorUtility.IsPersistent(this))
            {
                ScopedAssetSave.SaveOrWarn(this);
            }
        }

        public DirectoryUsageData[] GetPaths(
            string toolName,
            string contextKey,
            bool topOnly = false,
            int topN = 5
        )
        {
            ToolHistory tool = null;
            foreach (ToolHistory candidateToolHistory in _allToolHistories)
            {
                if (
                    string.Equals(candidateToolHistory.toolName, toolName, StringComparison.Ordinal)
                )
                {
                    tool = candidateToolHistory;
                    break;
                }
            }
            if (tool == null)
            {
                return Array.Empty<DirectoryUsageData>();
            }

            ContextHistory context = null;
            foreach (ContextHistory candidateContext in tool.contexts)
            {
                if (
                    string.Equals(candidateContext.contextKey, contextKey, StringComparison.Ordinal)
                )
                {
                    context = candidateContext;
                    break;
                }
            }
            if (context == null)
            {
                return Array.Empty<DirectoryUsageData>();
            }

            List<DirectoryUsageData> list = context.directories;
            if (list == null || list.Count == 0)
            {
                return Array.Empty<DirectoryUsageData>();
            }

            DirectoryUsageData[] sortedDirectories = new DirectoryUsageData[list.Count];
            int listCount = list.Count;
            for (int i = 0; i < listCount; ++i)
            {
                sortedDirectories[i] = list[i];
            }
            Array.Sort(sortedDirectories, static (a, b) =>
            {
                int cmp = b.count.CompareTo(a.count);
                if (cmp != 0)
                {
                    return cmp;
                }
                return b.lastUsedTicks.CompareTo(a.lastUsedTicks);
            });

            if (!topOnly)
            {
                return sortedDirectories;
            }

            int directoryCount = sortedDirectories.Length;
            int n = topN < 0 ? 0 : (directoryCount < topN ? directoryCount : topN);
            if (n == directoryCount)
            {
                return sortedDirectories;
            }
            DirectoryUsageData[] result = new DirectoryUsageData[n];
            for (int i = 0; i < n; ++i)
            {
                result[i] = sortedDirectories[i];
            }
            return result;
        }

        private ToolHistory GetOrAddToolHistory(string toolName)
        {
            ToolHistory toolHistory = null;
            foreach (ToolHistory candidateToolHistory in _allToolHistories)
            {
                if (
                    string.Equals(candidateToolHistory.toolName, toolName, StringComparison.Ordinal)
                )
                {
                    toolHistory = candidateToolHistory;
                    break;
                }
            }
            if (toolHistory != null)
            {
                return toolHistory;
            }

            toolHistory = new ToolHistory(toolName);
            _allToolHistories.Add(toolHistory);

            return toolHistory;
        }
    }
#endif
}
