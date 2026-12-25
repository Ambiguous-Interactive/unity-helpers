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
    public sealed class PersistentDirectorySettings
        : ScriptableObjectSingleton<PersistentDirectorySettings>
    {
        internal const string ResourcesRoot = "Assets/Resources";
        internal const string SubPath = "Wallstop Studios/Unity Helpers/Editor";
        internal const string LegacySubPath = "Wallstop Studios/Editor";

        /// <summary>How many deleted sources stay recorded, in case version control restores one.</summary>
        internal const int MaxMissingSourceRecords = 8;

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

        [SerializeField]
        private List<MergedSource> _mergedSources = new();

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
        /// <remarks>
        /// The merged counts and the record of what each source contributed are written in one save, so
        /// a source that outlives its merge is not counted again. A file that was moved here and then
        /// used is still counted twice if version control restores it at its old path.
        /// </remarks>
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
                        MergeAndDeleteSources(target, targetAssetPath, candidatePaths);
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

        /// <summary>Adds the uses in a source that the target does not contain yet.</summary>
        /// <param name="target">The settings that receive the history.</param>
        /// <param name="source">The settings to read, which are not changed.</param>
        /// <param name="sourceGuid">The asset GUID that identifies the source in later merges.</param>
        /// <param name="beforeMerge">The target before any source was merged, or null.</param>
        /// <returns>Whether the target changed.</returns>
        /// <remarks>
        /// Only a count above the highest one already merged from the same source is new. A later last
        /// use without a higher count proves one new use. An entry with the same last use as the target
        /// or another source is treated as a copy. The clock does not rule out two separate uses at one
        /// instant, but a copied file is far more likely, and older files hold no other sign of a copy.
        /// </remarks>
        internal static bool MergeSettings(
            PersistentDirectorySettings target,
            PersistentDirectorySettings source,
            string sourceGuid,
            PersistentDirectorySettings beforeMerge
        )
        {
            if (
                source == null
                || target == null
                || ReferenceEquals(target, source)
                || string.IsNullOrWhiteSpace(sourceGuid)
            )
            {
                return false;
            }

            bool changed = false;
            foreach (
                KeyValuePair<
                    (string tool, string context, string path),
                    DirectoryUsageData
                > entry in CombineRepeatedEntries(source._allToolHistories)
            )
            {
                DirectoryUsageData usage = entry.Value;
                DirectoryUsageData recorded = FindHighestRecord(target, sourceGuid, entry.Key);
                DirectoryUsageData counted = recorded
                    ?? FindCopy(target, beforeMerge, entry.Key, usage.lastUsedTicks);
                int newUses = CountNewUses(usage, counted);
                if (counted == null || 0 < newUses)
                {
                    AddUses(target._allToolHistories, entry.Key, newUses, usage.lastUsedTicks);
                    changed = true;
                }

                if (recorded == null)
                {
                    List<ToolHistory> record = GetOrAddRecord(target, sourceGuid);
                    AddUses(record, entry.Key, usage.count, usage.lastUsedTicks);
                    changed = true;
                }
                else if (
                    recorded.count < usage.count
                    || recorded.lastUsedTicks < usage.lastUsedTicks
                )
                {
                    int unrecordedUses = Math.Max(0, usage.count - recorded.count);
                    AddUses(recorded, unrecordedUses, usage.lastUsedTicks);
                    changed = true;
                }
            }
            return changed;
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

        private static void MergeAndDeleteSources(
            PersistentDirectorySettings target,
            string targetAssetPath,
            List<string> candidatePaths
        )
        {
            List<string> mergedPaths = new();
            HashSet<string> presentSources = new(StringComparer.Ordinal);
            PersistentDirectorySettings beforeMerge = Instantiate(target);
            bool saved = false;
            try
            {
                beforeMerge.name = target.name;
                bool changed = false;
                foreach (string path in candidatePaths)
                {
                    if (PathsEqual(path, targetAssetPath))
                    {
                        continue;
                    }

                    PersistentDirectorySettings source =
                        AssetDatabase.LoadAssetAtPath<PersistentDirectorySettings>(path);
                    string sourceGuid = AssetDatabase.AssetPathToGUID(path);
                    if (
                        source == null
                        || ReferenceEquals(source, target)
                        || string.IsNullOrWhiteSpace(sourceGuid)
                    )
                    {
                        continue;
                    }

                    if (MergeSettings(target, source, sourceGuid, beforeMerge))
                    {
                        changed = true;
                    }
                    presentSources.Add(sourceGuid);
                    mergedPaths.Add(path);
                }

                if (changed)
                {
                    ForgetOldestMissingSources(target, presentSources);
                    EditorUtility.SetDirty(target);
                }

                // The merged copy must be on disk before its sources are deleted.
                saved = ScopedAssetSave.SaveOrWarn(target);
            }
            finally
            {
                if (!saved)
                {
                    // Memory must match the file again, or a later save could write a partial merge.
                    EditorUtility.CopySerialized(beforeMerge, target);
                }
                DestroyImmediate(beforeMerge);
            }

            if (saved)
            {
                DeleteMergedSources(mergedPaths, targetAssetPath);
            }
        }

        private static void DeleteMergedSources(List<string> mergedPaths, string targetAssetPath)
        {
            List<string> deletedPaths = new();
            foreach (string path in mergedPaths)
            {
                if (AssetDatabase.DeleteAsset(path))
                {
                    deletedPaths.Add(path);
                }
                else
                {
                    WarnOncePerSessionAboutKeptSource(path, targetAssetPath);
                }
            }

            if (0 < deletedPaths.Count)
            {
                AssetDatabase.Refresh();
            }
            foreach (string deletedPath in deletedPaths)
            {
                TryDeleteEmptyParentFolders(deletedPath);
            }
        }

        private static void WarnOncePerSessionAboutKeptSource(string path, string targetAssetPath)
        {
            if (AssetDatabase.LoadAssetAtPath<PersistentDirectorySettings>(path) == null)
            {
                return;
            }

            string sessionKey =
                $"{nameof(PersistentDirectorySettings)}.KeptSource.{AssetDatabase.AssetPathToGUID(path)}";
            if (SessionState.GetBool(sessionKey, false))
            {
                return;
            }

            SessionState.SetBool(sessionKey, true);
            UnityEngine.Debug.LogWarning(
                $"Could not delete the old settings file '{path}'. Its history is saved in '{targetAssetPath}' and will not be counted again, so you can delete the old file yourself."
            );
        }

        private static void ForgetOldestMissingSources(
            PersistentDirectorySettings target,
            HashSet<string> presentSources
        )
        {
            int missing = 0;
            for (int i = target._mergedSources.Count - 1; 0 <= i; --i)
            {
                if (presentSources.Contains(target._mergedSources[i].sourceGuid))
                {
                    continue;
                }

                ++missing;
                if (MaxMissingSourceRecords < missing)
                {
                    target._mergedSources.RemoveAt(i);
                }
            }
        }

        private static Dictionary<
            (string tool, string context, string path),
            DirectoryUsageData
        > CombineRepeatedEntries(List<ToolHistory> histories)
        {
            Dictionary<(string tool, string context, string path), DirectoryUsageData> combined =
                new();
            foreach (ToolHistory tool in histories)
            {
                if (tool == null || string.IsNullOrWhiteSpace(tool.toolName))
                {
                    continue;
                }

                foreach (ContextHistory context in tool.contexts)
                {
                    if (context == null || string.IsNullOrWhiteSpace(context.contextKey))
                    {
                        continue;
                    }

                    foreach (DirectoryUsageData usage in context.directories)
                    {
                        if (usage == null || string.IsNullOrWhiteSpace(usage.path))
                        {
                            continue;
                        }

                        (string tool, string context, string path) key = (
                            tool.toolName,
                            context.contextKey,
                            usage.path
                        );
                        if (!combined.TryGetValue(key, out DirectoryUsageData total))
                        {
                            total = new DirectoryUsageData(usage.path)
                            {
                                lastUsedTicks = usage.lastUsedTicks,
                            };
                            combined.Add(key, total);
                        }
                        AddUses(total, Math.Max(0, usage.count), usage.lastUsedTicks);
                    }
                }
            }
            return combined;
        }

        private static int CountNewUses(DirectoryUsageData usage, DirectoryUsageData counted)
        {
            if (counted == null)
            {
                return usage.count;
            }

            if (counted.count < usage.count)
            {
                return usage.count - Math.Max(0, counted.count);
            }

            return counted.lastUsedTicks < usage.lastUsedTicks ? 1 : 0;
        }

        private static DirectoryUsageData FindCopy(
            PersistentDirectorySettings target,
            PersistentDirectorySettings beforeMerge,
            (string tool, string context, string path) key,
            long lastUsedTicks
        )
        {
            if (lastUsedTicks <= 0)
            {
                return null;
            }

            DirectoryUsageData original =
                beforeMerge == null ? null : FindUsage(beforeMerge._allToolHistories, key);
            if (original != null && original.lastUsedTicks == lastUsedTicks)
            {
                return original;
            }

            foreach (MergedSource otherSource in target._mergedSources)
            {
                DirectoryUsageData merged = FindUsage(otherSource.histories, key);
                if (merged != null && merged.lastUsedTicks == lastUsedTicks)
                {
                    return merged;
                }
            }
            return null;
        }

        private static DirectoryUsageData FindHighestRecord(
            PersistentDirectorySettings target,
            string sourceGuid,
            (string tool, string context, string path) key
        )
        {
            // A hand-merged version control conflict can leave two records for one source.
            DirectoryUsageData highest = null;
            foreach (MergedSource merged in target._mergedSources)
            {
                if (!string.Equals(merged.sourceGuid, sourceGuid, StringComparison.Ordinal))
                {
                    continue;
                }

                DirectoryUsageData usage = FindUsage(merged.histories, key);
                if (usage == null)
                {
                    continue;
                }

                if (
                    highest == null
                    || highest.count < usage.count
                    || (highest.count == usage.count && highest.lastUsedTicks < usage.lastUsedTicks)
                )
                {
                    highest = usage;
                }
            }
            return highest;
        }

        private static DirectoryUsageData FindUsage(
            List<ToolHistory> histories,
            (string tool, string context, string path) key
        )
        {
            foreach (ToolHistory tool in histories)
            {
                if (!string.Equals(tool.toolName, key.tool, StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (ContextHistory context in tool.contexts)
                {
                    if (!string.Equals(context.contextKey, key.context, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (DirectoryUsageData usage in context.directories)
                    {
                        if (string.Equals(usage.path, key.path, StringComparison.Ordinal))
                        {
                            return usage;
                        }
                    }
                }
            }
            return null;
        }

        private static void AddUses(
            List<ToolHistory> histories,
            (string tool, string context, string path) key,
            int uses,
            long lastUsedTicks
        )
        {
            ContextHistory context = GetOrAddToolHistory(histories, key.tool)
                .GetOrAddContext(key.context);
            int knownDirectories = context.directories.Count;
            DirectoryUsageData usage = context.GetOrAddDirectory(key.path);
            if (knownDirectories < context.directories.Count)
            {
                // A new entry starts with the current time as its last use.
                usage.lastUsedTicks = lastUsedTicks;
            }
            AddUses(usage, uses, lastUsedTicks);
        }

        private static void AddUses(DirectoryUsageData usage, int uses, long lastUsedTicks)
        {
            usage.count = (int)Math.Min(int.MaxValue, (long)usage.count + uses);
            usage.lastUsedTicks = Math.Max(usage.lastUsedTicks, lastUsedTicks);
        }

        private static List<ToolHistory> GetOrAddRecord(
            PersistentDirectorySettings target,
            string sourceGuid
        )
        {
            foreach (MergedSource merged in target._mergedSources)
            {
                if (string.Equals(merged.sourceGuid, sourceGuid, StringComparison.Ordinal))
                {
                    return merged.histories;
                }
            }

            MergedSource added = new() { sourceGuid = sourceGuid };
            target._mergedSources.Add(added);
            return added.histories;
        }

        private static ToolHistory GetOrAddToolHistory(List<ToolHistory> histories, string toolName)
        {
            foreach (ToolHistory candidateToolHistory in histories)
            {
                if (
                    string.Equals(candidateToolHistory.toolName, toolName, StringComparison.Ordinal)
                )
                {
                    return candidateToolHistory;
                }
            }

            ToolHistory toolHistory = new(toolName);
            histories.Add(toolHistory);
            return toolHistory;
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

            ToolHistory tool = GetOrAddToolHistory(_allToolHistories, toolName);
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

        [Serializable]
        private sealed class MergedSource
        {
            public string sourceGuid;
            public List<ToolHistory> histories = new();
        }
    }
#endif
}
