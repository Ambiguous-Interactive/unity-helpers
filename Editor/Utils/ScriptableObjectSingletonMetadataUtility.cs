// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils
{
#if UNITY_EDITOR
    using WallstopStudios.UnityHelpers.Core.Extension;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;

    internal static class ScriptableObjectSingletonMetadataUtility
    {
        internal static ScriptableObjectSingletonMetadata LoadOrCreateMetadataAsset()
        {
            ScriptableObjectSingletonMetadata metadata =
                AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(
                    ScriptableObjectSingletonMetadata.AssetPath
                );
            if (metadata != null)
            {
                return metadata;
            }

            ScriptableObjectSingletonMetadata legacyMetadata =
                AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(
                    ScriptableObjectSingletonMetadata.LegacyAssetPath
                );
            if (legacyMetadata != null)
            {
                // Automatic migrations honor editor UI suppression.
                if (EditorUi.Suppress)
                {
                    return legacyMetadata;
                }
                return MigrateLegacyMetadata(legacyMetadata);
            }

            // Automatic asset creation honors editor UI suppression.
            if (EditorUi.Suppress)
            {
                return null;
            }

            return CreateMetadataAsset();
        }

        /// <summary>Creates missing metadata after the caller resolves existing assets and creation policy.</summary>
        internal static ScriptableObjectSingletonMetadata CreateMetadataAsset()
        {
            if (!EnsureResourcesFolder())
            {
                Debug.LogWarning(
                    "ScriptableObjectSingletonMetadataUtility: Could not ensure Resources folder exists. Skipping metadata asset creation."
                );
                return null;
            }

            ScriptableObjectSingletonMetadata created =
                ScriptableObject.CreateInstance<ScriptableObjectSingletonMetadata>();

            // If we're inside a batch scope, temporarily exit to allow asset creation
            using (AssetDatabaseBatchHelper.PauseBatch())
            {
                try
                {
                    AssetDatabase.CreateAsset(created, ScriptableObjectSingletonMetadata.AssetPath);
                    ScopedAssetSave.SaveOrWarn(created);
                    AssetDatabase.ImportAsset(ScriptableObjectSingletonMetadata.AssetPath);
                    return created;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning(
                        $"ScriptableObjectSingletonMetadataUtility: Failed to create metadata asset: {ex}"
                    );
                    if (created != null)
                    {
                        Object.DestroyImmediate(created);
                    }
                    return null;
                }
            }
        }

        internal static bool UpdateEntry(
            Type type,
            string resourcesLoadPath,
            string resourcesPath,
            string assetGuid
        )
        {
            // Suppressed editor sessions may update existing metadata without creating assets.
            if (EditorUi.Suppress)
            {
                ScriptableObjectSingletonMetadata existing =
                    AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(
                        ScriptableObjectSingletonMetadata.AssetPath
                    );
                if (existing == null)
                {
                    existing = AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(
                        ScriptableObjectSingletonMetadata.LegacyAssetPath
                    );
                }
                if (existing == null)
                {
                    return false;
                }
            }

            ScriptableObjectSingletonMetadata metadata = LoadOrCreateMetadataAsset();
            if (metadata == null)
            {
                return false;
            }

            ScriptableObjectSingletonMetadata.Entry entry = new()
            {
                assemblyQualifiedTypeName = type.AssemblyQualifiedName,
                resourcesLoadPath = resourcesLoadPath,
                resourcesPath = resourcesPath,
                assetGuid = assetGuid,
            };
            if (!metadata.SetOrUpdateEntry(entry))
            {
                return false;
            }

            EditorUtility.SetDirty(metadata);
            return true;
        }

        /// <summary>Writes the metadata asset when it has unsaved entries.</summary>
        internal static void SaveMetadata()
        {
            ScriptableObjectSingletonMetadata metadata = LoadExistingMetadata();
            if (metadata != null)
            {
                ScopedAssetSave.SaveOrWarn(metadata);
            }
        }

        /// <summary>
        /// Removes metadata entries that point to non-existent assets.
        /// This cleans up stale entries that may have been left behind when assets were deleted.
        /// </summary>
        /// <returns>The number of stale entries removed.</returns>
        internal static int CleanupStaleEntries()
        {
            ScriptableObjectSingletonMetadata metadata = LoadExistingMetadata();
            if (metadata == null)
            {
                return 0;
            }

            IReadOnlyList<ScriptableObjectSingletonMetadata.Entry> entries =
                metadata.GetAllEntries();
            if (entries == null || entries.Count == 0)
            {
                return 0;
            }

            using PooledResource<List<string>> staleEntryResource = Buffers<string>.List.Get(
                out List<string> staleEntries
            );
            foreach (
                ScriptableObjectSingletonMetadata.Entry entry in entries.AsValueEnumerableRequired()
            )
            {
                if (string.IsNullOrWhiteSpace(entry.resourcesLoadPath))
                {
                    continue;
                }

                string assetPath = $"Assets/Resources/{entry.resourcesLoadPath}.asset";
                Object asset = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
                if (asset == null)
                {
                    if (!string.IsNullOrWhiteSpace(entry.assetGuid))
                    {
                        string guidPath = AssetDatabase.GUIDToAssetPath(entry.assetGuid);
                        if (!string.IsNullOrWhiteSpace(guidPath))
                        {
                            asset = AssetDatabase.LoadAssetAtPath<Object>(guidPath);
                        }
                    }

                    if (asset == null)
                    {
                        staleEntries.Add(entry.assemblyQualifiedTypeName);
                    }
                }
            }

            if (staleEntries.Count == 0)
            {
                return 0;
            }

            foreach (string typeName in staleEntries)
            {
                metadata.RemoveEntry(typeName);
            }

            EditorUtility.SetDirty(metadata);
            return staleEntries.Count;
        }

        /// <summary>
        /// Re-scans all assemblies for ScriptableObjectSingleton types and updates their metadata entries.
        /// This removes stale entries and adds/updates metadata for all existing singleton assets.
        /// </summary>
        /// <param name="metadata">The metadata asset to sync. If null, loads or creates the metadata asset.</param>
        internal static void SyncAllSingletonMetadata(ScriptableObjectSingletonMetadata metadata)
        {
            if (metadata == null)
            {
                metadata = LoadOrCreateMetadataAsset();
            }

            if (metadata == null)
            {
                Debug.LogWarning(
                    "ScriptableObjectSingletonMetadataUtility.SyncAllSingletonMetadata: "
                        + "Could not load or create metadata asset."
                );
                return;
            }

            int added = 0;
            int updated = 0;
            int removed = 0;

            IReadOnlyList<ScriptableObjectSingletonMetadata.Entry> existingEntries =
                metadata.GetAllEntries();
            Dictionary<string, ScriptableObjectSingletonMetadata.Entry> existingByTypeName = new(
                StringComparer.Ordinal
            );
            foreach (
                ScriptableObjectSingletonMetadata.Entry entry in existingEntries.AsValueEnumerableRequired()
            )
            {
                if (!string.IsNullOrWhiteSpace(entry.assemblyQualifiedTypeName))
                {
                    existingByTypeName[entry.assemblyQualifiedTypeName] = entry;
                }
            }

            HashSet<string> foundTypeNames = new(StringComparer.Ordinal);

            foreach (
                Type derivedType in ReflectionHelpers.GetTypesDerivedFrom(
                    typeof(ScriptableObjectSingleton<>),
                    includeAbstract: false
                )
            )
            {
                if (derivedType.IsGenericType)
                {
                    continue;
                }

                if (TestAssemblyHelper.IsTestType(derivedType))
                {
                    continue;
                }

                string assemblyQualifiedName = derivedType.AssemblyQualifiedName;
                if (string.IsNullOrWhiteSpace(assemblyQualifiedName))
                {
                    continue;
                }

                foundTypeNames.Add(assemblyQualifiedName);

                string assetPath = FindSingletonAssetPath(derivedType);
                if (string.IsNullOrWhiteSpace(assetPath))
                {
                    continue;
                }

                string loadPath = ToResourcesLoadPath(assetPath);
                if (string.IsNullOrWhiteSpace(loadPath))
                {
                    continue;
                }

                string resourcesFolder = GetResourcesFolderFromLoadPath(loadPath);
                string guid = AssetDatabase.AssetPathToGUID(assetPath) ?? string.Empty;

                ScriptableObjectSingletonMetadata.Entry newEntry = new()
                {
                    assemblyQualifiedTypeName = assemblyQualifiedName,
                    resourcesLoadPath = loadPath,
                    resourcesPath = resourcesFolder,
                    assetGuid = guid,
                };

                if (
                    existingByTypeName.TryGetValue(
                        assemblyQualifiedName,
                        out ScriptableObjectSingletonMetadata.Entry existingEntry
                    )
                )
                {
                    bool needsUpdate =
                        !string.Equals(
                            existingEntry.resourcesLoadPath,
                            newEntry.resourcesLoadPath,
                            StringComparison.Ordinal
                        )
                        || !string.Equals(
                            existingEntry.resourcesPath,
                            newEntry.resourcesPath,
                            StringComparison.Ordinal
                        )
                        || !string.Equals(
                            existingEntry.assetGuid,
                            newEntry.assetGuid,
                            StringComparison.Ordinal
                        );

                    if (needsUpdate)
                    {
                        metadata.SetOrUpdateEntry(newEntry);
                        ++updated;
                    }
                }
                else
                {
                    metadata.SetOrUpdateEntry(newEntry);
                    ++added;
                }
            }

            foreach (
                KeyValuePair<
                    string,
                    ScriptableObjectSingletonMetadata.Entry
                > existing in existingByTypeName
            )
            {
                string existingTypeName = existing.Key;
                if (!foundTypeNames.Contains(existingTypeName))
                {
                    ScriptableObjectSingletonMetadata.Entry staleEntry = existing.Value;
                    if (!string.IsNullOrWhiteSpace(staleEntry.resourcesLoadPath))
                    {
                        string assetPath = $"Assets/Resources/{staleEntry.resourcesLoadPath}.asset";
                        Object asset = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
                        if (asset == null && !string.IsNullOrWhiteSpace(staleEntry.assetGuid))
                        {
                            string guidPath = AssetDatabase.GUIDToAssetPath(staleEntry.assetGuid);
                            if (!string.IsNullOrWhiteSpace(guidPath))
                            {
                                asset = AssetDatabase.LoadAssetAtPath<Object>(guidPath);
                            }
                        }

                        if (asset == null)
                        {
                            metadata.RemoveEntry(existingTypeName);
                            ++removed;
                        }
                    }
                    else
                    {
                        metadata.RemoveEntry(existingTypeName);
                        ++removed;
                    }
                }
            }

            bool changed = 0 < added || 0 < updated || 0 < removed;
            if (changed)
            {
                EditorUtility.SetDirty(metadata);
            }
            // An earlier save may have failed, so this runs even when this call changed nothing.
            ScopedAssetSave.SaveOrWarn(metadata);
            if (changed)
            {
                Debug.Log(
                    $"ScriptableObjectSingletonMetadata.Sync: Added {added}, updated {updated}, removed {removed} entries."
                );
            }
            else
            {
                Debug.Log(
                    "ScriptableObjectSingletonMetadata.Sync: Metadata is already up to date."
                );
            }
        }

        private static ScriptableObjectSingletonMetadata LoadExistingMetadata()
        {
            ScriptableObjectSingletonMetadata metadata =
                AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(
                    ScriptableObjectSingletonMetadata.AssetPath
                );
            return metadata != null
                ? metadata
                : AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(
                    ScriptableObjectSingletonMetadata.LegacyAssetPath
                );
        }

        private static ScriptableObjectSingletonMetadata MigrateLegacyMetadata(
            ScriptableObjectSingletonMetadata legacyMetadata
        )
        {
            // If we're inside a batch scope, temporarily exit to allow asset operations
            using (AssetDatabaseBatchHelper.PauseBatch())
            {
                if (!EnsureResourcesFolder())
                {
                    Debug.LogWarning(
                        "ScriptableObjectSingletonMetadataUtility: Could not ensure Resources folder exists. Keeping legacy metadata asset."
                    );
                    return legacyMetadata;
                }

                string legacyPath = ScriptableObjectSingletonMetadata.LegacyAssetPath;
                string targetPath = ScriptableObjectSingletonMetadata.AssetPath;

                string moveResult = AssetDatabase.MoveAsset(legacyPath, targetPath);
                if (string.IsNullOrWhiteSpace(moveResult))
                {
                    TryDeleteEmptyParentFolders(legacyPath);
                    ScopedAssetSave.SaveOrWarn(legacyMetadata);
                    AssetDatabase.Refresh();
                    return AssetDatabase.LoadAssetAtPath<ScriptableObjectSingletonMetadata>(
                        targetPath
                    );
                }

                Debug.LogWarning(
                    $"Failed to move ScriptableObjectSingletonMetadata from {legacyPath} to {targetPath}: {moveResult}. Creating new asset."
                );

                ScriptableObjectSingletonMetadata created =
                    ScriptableObject.CreateInstance<ScriptableObjectSingletonMetadata>();
                try
                {
                    AssetDatabase.CreateAsset(created, targetPath);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning(
                        $"ScriptableObjectSingletonMetadataUtility: Failed to create new metadata asset during migration: {ex}. Keeping legacy metadata."
                    );
                    if (created != null)
                    {
                        Object.DestroyImmediate(created);
                    }
                    return legacyMetadata;
                }

                if (ScopedAssetSave.SaveOrWarn(created) && AssetDatabase.DeleteAsset(legacyPath))
                {
                    TryDeleteEmptyParentFolders(legacyPath);
                }

                AssetDatabase.Refresh();
                return created;
            }
        }

        private static void TryDeleteEmptyParentFolders(string assetPath)
        {
            try
            {
                string folder = Path.GetDirectoryName(assetPath);
                if (string.IsNullOrWhiteSpace(folder))
                {
                    return;
                }

                folder = folder.SanitizePath();
                while (
                    !string.IsNullOrWhiteSpace(folder)
                    && !string.Equals(folder, "Assets", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(
                        folder,
                        "Assets/Resources",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    if (!AssetDatabase.IsValidFolder(folder))
                    {
                        folder = Path.GetDirectoryName(folder);
                        if (folder != null)
                        {
                            folder = folder.SanitizePath();
                        }
                        continue;
                    }

                    string[] contents = AssetDatabase.FindAssets(string.Empty, new[] { folder });
                    if (contents == null || contents.Length == 0)
                    {
                        if (AssetDatabase.DeleteAsset(folder))
                        {
                            string parent = Path.GetDirectoryName(folder);
                            if (parent != null)
                            {
                                folder = parent.SanitizePath();
                            }
                            else
                            {
                                break;
                            }
                            continue;
                        }
                    }
                    break;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Failed to clean up empty folders after migration: {e}");
            }
        }

        private static bool EnsureResourcesFolder()
        {
            string assetPath = ScriptableObjectSingletonMetadata.AssetPath;
            string directory = Path.GetDirectoryName(assetPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                return false;
            }

            // Create folders through AssetDatabase outside active batches to avoid numbered filesystem duplicates.
            if (!AssetDatabaseBatchHelper.EnsureAssetFolder(directory))
            {
                Debug.LogError(
                    $"ScriptableObjectSingletonMetadataUtility: Failed to ensure folder '{directory.SanitizePath()}'."
                );
                return false;
            }

            return true;
        }

        /// <summary>
        /// Registers the sync implementation with the Runtime metadata class.
        /// Called automatically via InitializeOnLoadMethod.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RegisterSyncImplementation()
        {
            ScriptableObjectSingletonMetadata.SyncImplementation = SyncAllSingletonMetadata;
        }

        private static string FindSingletonAssetPath(Type type)
        {
            string[] guids = AssetDatabase.FindAssets(
                $"t:{type.Name}",
                new[] { "Assets/Resources" }
            );

            if (guids != null && 0 < guids.Length)
            {
                foreach (string guid in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        continue;
                    }

                    Object asset = AssetDatabase.LoadAssetAtPath(path, type);
                    if (asset != null)
                    {
                        return path;
                    }
                }
            }

            Object[] instances = Resources.LoadAll(string.Empty, type);
            if (instances != null && 0 < instances.Length)
            {
                foreach (Object instance in instances)
                {
                    if (instance == null)
                    {
                        continue;
                    }

                    string path = AssetDatabase.GetAssetPath(instance);
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        return path;
                    }
                }
            }

            return null;
        }

        private static string ToResourcesLoadPath(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                return null;
            }

            const string resourcesRoot = "Assets/Resources";
            string normalized = assetPath.SanitizePath();
            if (!normalized.StartsWith(resourcesRoot, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string relative = normalized.Substring(resourcesRoot.Length).TrimStart('/');
            if (string.IsNullOrWhiteSpace(relative))
            {
                return null;
            }

            if (relative.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
            {
                relative = relative.Substring(0, relative.Length - ".asset".Length);
            }

            return relative.SanitizePath();
        }

        private static string GetResourcesFolderFromLoadPath(string loadPath)
        {
            if (string.IsNullOrWhiteSpace(loadPath))
            {
                return string.Empty;
            }

            int lastSlash = loadPath.LastIndexOf('/');
            if (lastSlash <= 0)
            {
                return string.Empty;
            }

            return loadPath.Substring(0, lastSlash);
        }
    }
#endif
}
