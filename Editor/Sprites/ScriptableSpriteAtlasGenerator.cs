// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using UnityEditor;
    using UnityEditor.U2D;
    using UnityEngine;
    using UnityEngine.U2D;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;

    /// <summary>Generates and checks sprite atlases from configuration assets.</summary>
    public static class ScriptableSpriteAtlasGenerator
    {
        /// <summary>Creates a sprite atlas configuration at an explicit project asset path.</summary>
        /// <remarks>The parent folder must exist, and the call must be outside an asset batch. The new configuration gets an output name that no other configuration or file uses. Asset-file creation cannot be fully reversed by Unity Undo. If finalization fails after creation, the created asset remains at the requested path for inspection.</remarks>
        public static bool TryCreateConfig(
            string assetPath,
            out ScriptableSpriteAtlas config,
            out string error
        )
        {
            (bool succeeded, ScriptableSpriteAtlas created, string failure) = CreateConfig(
                assetPath
            );
            config = created;
            error = failure;
            return succeeded;
        }

        /// <summary>Finds sprites to add to and remove from a configuration.</summary>
        public static bool Scan(
            ScriptableSpriteAtlas config,
            List<Sprite> spritesToAdd,
            List<Sprite> spritesToRemove
        )
        {
            if (
                config == null
                || spritesToAdd == null
                || spritesToRemove == null
                || ReferenceEquals(spritesToAdd, spritesToRemove)
            )
            {
                return false;
            }
            spritesToAdd.Clear();
            spritesToRemove.Clear();
            if (config.sourceFolderEntries == null || config.sourceFolderEntries.Count == 0)
            {
                return true;
            }
            using PooledResource<HashSet<Sprite>> foundLease = Buffers<Sprite>.HashSet.Get(
                out HashSet<Sprite> found
            );
            foreach (SourceFolderEntry entry in config.sourceFolderEntries)
            {
                if (!ProcessSourceFolderEntry(config, entry, found))
                {
                    return false;
                }
            }
            using PooledResource<HashSet<Sprite>> configuredLease = Buffers<Sprite>.HashSet.Get(
                out HashSet<Sprite> configured
            );
            if (config.spritesToPack != null)
            {
                foreach (Sprite sprite in config.spritesToPack)
                {
                    if (sprite != null)
                    {
                        configured.Add(sprite);
                        if (!found.Contains(sprite))
                        {
                            spritesToRemove.Add(sprite);
                        }
                    }
                }
            }
            foreach (Sprite sprite in found)
            {
                if (sprite != null && !configured.Contains(sprite))
                {
                    spritesToAdd.Add(sprite);
                }
            }
            spritesToAdd.SortByName();
            spritesToRemove.SortByName();
            return true;
        }

        /// <summary>Previews or applies uncompressed import settings to the source textures in a config.</summary>
        /// <remarks>Applying can partially change textures on failure. The count covers completed final reimports. Unity Undo cannot fully reverse import side effects.</remarks>
        public static bool TrySetSourceTexturesUncompressed(
            ScriptableSpriteAtlas config,
            bool applyChanges,
            out int changedTextures,
            out string error,
            Action<string, int, int> progress = null
        )
        {
            (bool succeeded, int changed, string failure) = SetSourceTexturesUncompressed(
                config,
                applyChanges,
                progress
            );
            changedTextures = changed;
            error = failure;
            return succeeded;
        }

        /// <summary>Applies a scan result to a configuration asset.</summary>
        public static bool Synchronize(
            ScriptableSpriteAtlas config,
            IReadOnlyList<Sprite> spritesToAdd,
            IReadOnlyList<Sprite> spritesToRemove,
            bool removeUnmatchedSprites = false
        )
        {
            if (
                config == null
                || spritesToAdd == null
                || spritesToRemove == null
                || config.spritesToPack == null
            )
            {
                return false;
            }
            using PooledResource<HashSet<Sprite>> spritesLease = Buffers<Sprite>.HashSet.Get(
                out HashSet<Sprite> sprites
            );
            foreach (Sprite sprite in config.spritesToPack)
            {
                if (sprite != null)
                {
                    sprites.Add(sprite);
                }
            }
            foreach (Sprite sprite in spritesToAdd.AsValueEnumerableRequired())
            {
                if (sprite != null)
                {
                    sprites.Add(sprite);
                }
            }
            if (removeUnmatchedSprites)
            {
                foreach (Sprite sprite in spritesToRemove.AsValueEnumerableRequired())
                {
                    if (sprite != null)
                    {
                        sprites.Remove(sprite);
                    }
                }
            }
            Undo.RecordObject(config, "Synchronize Sprite Atlas Config");
            config.spritesToPack.Clear();
            config.spritesToPack.AddRange(sprites);
            config.spritesToPack.SortByName();
            EditorUtility.SetDirty(config);
            return true;
        }

        /// <summary>Generates one atlas and reports whether it changed.</summary>
        /// <remarks>
        /// Only the configuration and its output atlas are written. If a write fails, the call logs an
        /// error naming the file and returns <c>false</c>. The asset stays dirty, so make the file writable
        /// and call again. If another configuration asset has the same output path, the call logs an error
        /// naming each of them, writes nothing and returns <c>false</c>. A configuration that is not an
        /// asset, such as a copy with other settings, is not compared.
        /// </remarks>
        public static bool Generate(ScriptableSpriteAtlas config)
        {
            (bool changed, bool normalized, bool succeeded) = GenerateOne(config);
            if (!succeeded)
            {
                return false;
            }
            if (changed || normalized)
            {
                AssetDatabase.Refresh();
            }
            return changed;
        }

        /// <summary>Generates all configured atlases and returns the number changed, or -1 if a config failed.</summary>
        public static int GenerateAll()
        {
            return TryGenerateAll(out int changed) ? changed : -1;
        }

        /// <summary>Generates configured atlases and reports whether every configuration succeeded.</summary>
        /// <remarks>
        /// Only the configurations and their output atlases are written. A failed write is logged, leaves
        /// that asset dirty and makes the call return <c>false</c>. Configurations that share one output
        /// path are logged, not written, and also make the call return <c>false</c>. So does any other
        /// failure of one configuration. Other configurations are still processed.
        /// </remarks>
        public static bool TryGenerateAll(out int changed)
        {
            using PooledResource<List<ScriptableSpriteAtlas>> configLease =
                Buffers<ScriptableSpriteAtlas>.List.Get(out List<ScriptableSpriteAtlas> configs);
            FindProjectConfigs(configs);
            (bool succeeded, int generated) = GenerateEach(configs, configs, null);
            changed = generated;
            return succeeded;
        }

        /// <summary>Generates and packs all configured atlases in batch mode.</summary>
        public static void GenerateAndPackAllForBatch()
        {
            if (!TryGenerateAll(out _))
            {
                Debug.LogError("Sprite atlas generation failed for one or more configurations.");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
                return;
            }
            PackAll(EditorUserBuildSettings.activeBuildTarget);
        }

        /// <summary>Packs project atlases for the given build target.</summary>
        public static void PackAll(BuildTarget target)
        {
            SpriteAtlasUtility.PackAllAtlases(target);
            AssetDatabase.Refresh();
        }

        /// <summary>Checks an atlas against its configuration without changing either asset.</summary>
        /// <remarks>An output path that another configuration asset also uses is a difference, because one atlas cannot match both. A configuration that is not an asset is compared only with the atlas.</remarks>
        public static bool TryFindDrift(ScriptableSpriteAtlas config, List<string> differences)
        {
            if (differences == null)
            {
                return false;
            }
            differences.Clear();
            if (GetOutput(config) == null)
            {
                differences.Add(DescribeInvalidOutput(config));
                return false;
            }
            if (EditorUtility.IsPersistent(config))
            {
                using PooledResource<List<ScriptableSpriteAtlas>> configLease =
                    Buffers<ScriptableSpriteAtlas>.List.Get(
                        out List<ScriptableSpriteAtlas> configs
                    );
                using PooledResource<List<string>> outputLease = Buffers<string>.List.Get(
                    out List<string> outputs
                );
                FindProjectConfigs(configs);
                FindOutputs(configs, outputs);
                if (IsOutputShared(config, configs, outputs))
                {
                    differences.Add(DescribeSharedOutput(config, configs, outputs));
                }
            }
            AddAtlasDifferences(config, differences);
            return true;
        }

        internal static bool TryGenerateAll(
            IReadOnlyList<ScriptableSpriteAtlas> configs,
            Action<string, int, int> progress,
            out int changed
        )
        {
            using PooledResource<List<ScriptableSpriteAtlas>> configLease =
                Buffers<ScriptableSpriteAtlas>.List.Get(
                    out List<ScriptableSpriteAtlas> projectConfigs
                );
            FindProjectConfigs(projectConfigs);
            (bool succeeded, int generated) = GenerateEach(configs, projectConfigs, progress);
            changed = generated;
            return succeeded;
        }

        internal static bool GenerateWithoutRefresh(ScriptableSpriteAtlas config)
        {
            (bool changed, bool normalized, bool succeeded) = GenerateOne(config);
            return succeeded && (changed || normalized);
        }

        /// <summary>The path that a configuration writes to, or null when Unity cannot write there.</summary>
        internal static string GetOutput(ScriptableSpriteAtlas config)
        {
            string path = config == null ? null : config.FullOutputPath;
            // Unity never imports a file or folder whose name starts with a dot.
            return
                path != null
                && path.StartsWith("Assets/", StringComparison.Ordinal)
                && !path.Contains("/.")
                ? path
                : null;
        }

        internal static string DescribeInvalidOutput(ScriptableSpriteAtlas config)
        {
            if (config == null)
            {
                return "Sprite atlas configuration is missing.";
            }
            if (
                string.IsNullOrWhiteSpace(config.outputSpriteAtlasDirectory)
                || string.IsNullOrWhiteSpace(config.outputSpriteAtlasName)
            )
            {
                return "Output directory and file name must be set to generate the atlas.";
            }
            string path = config.FullOutputPath;
            return path == null
                ? "Output directory or file name has a character that a path cannot contain."
                : $"Output atlas path '{path}' must be under Assets/, and no folder or file name in it can start with a dot.";
        }

        private static ValueTuple<bool, int> GenerateEach(
            IReadOnlyList<ScriptableSpriteAtlas> configs,
            List<ScriptableSpriteAtlas> projectConfigs,
            Action<string, int, int> progress
        )
        {
            using PooledResource<List<string>> outputLease = Buffers<string>.List.Get(
                out List<string> projectOutputs
            );
            FindOutputs(projectConfigs, projectOutputs);
            int generated = 0;
            bool normalized = false;
            bool succeeded = true;
            using (AssetDatabaseBatchHelper.BeginBatch(refreshOnDispose: false))
            {
                int configCount = configs.Count;
                for (int index = 0; index < configCount; ++index)
                {
                    ScriptableSpriteAtlas config = configs[index];
                    if (config != null)
                    {
                        progress?.Invoke(config.name, index + 1, configCount);
                    }
                    (bool configChanged, bool configNormalized, bool configSucceeded) = GenerateOne(
                        config,
                        projectConfigs,
                        projectOutputs
                    );
                    succeeded = succeeded && configSucceeded;
                    normalized = normalized || configNormalized;
                    if (configChanged)
                    {
                        ++generated;
                    }
                }
            }
            if (0 < generated || normalized)
            {
                AssetDatabase.Refresh();
            }
            return (succeeded, generated);
        }

        private static ValueTuple<bool, bool, bool> GenerateOne(ScriptableSpriteAtlas config)
        {
            using PooledResource<List<ScriptableSpriteAtlas>> configLease =
                Buffers<ScriptableSpriteAtlas>.List.Get(out List<ScriptableSpriteAtlas> configs);
            using PooledResource<List<string>> outputLease = Buffers<string>.List.Get(
                out List<string> outputs
            );
            if (GetOutput(config) != null && EditorUtility.IsPersistent(config))
            {
                FindProjectConfigs(configs);
                FindOutputs(configs, outputs);
            }
            return GenerateOne(config, configs, outputs);
        }

        private static ValueTuple<bool, bool, bool> GenerateOne(
            ScriptableSpriteAtlas config,
            List<ScriptableSpriteAtlas> projectConfigs,
            List<string> projectOutputs
        )
        {
            bool normalized = false;
            try
            {
                if (!CanGenerate(config, projectConfigs, projectOutputs))
                {
                    return (false, false, false);
                }
                normalized = RemoveNullSprites(config);
                (bool changed, bool succeeded) = GenerateCore(config);
                return (changed, normalized, succeeded);
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    $"'{config.name}': Failed to generate Sprite Atlas at '{config.FullOutputPath}': {exception}",
                    config
                );
                return (false, normalized, false);
            }
        }

        private static void FindProjectConfigs(List<ScriptableSpriteAtlas> configs)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:ScriptableSpriteAtlas"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    configs.Add(AssetDatabase.LoadAssetAtPath<ScriptableSpriteAtlas>(path));
                }
            }
        }

        private static void FindOutputs(List<ScriptableSpriteAtlas> configs, List<string> outputs)
        {
            foreach (ScriptableSpriteAtlas config in configs)
            {
                outputs.Add(GetOutput(config));
            }
        }

        private static bool IsSameOutput(string left, string right)
        {
            if (left == null || right == null)
            {
                return false;
            }
            // Two spellings that differ only by case are one file on Windows and macOS.
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase)
                || (
                    left.AsSpan(left.LastIndexOf('/') + 1)
                        .Equals(
                            right.AsSpan(right.LastIndexOf('/') + 1),
                            StringComparison.OrdinalIgnoreCase
                        )
                    && DirectoryHelper.TryResolveAssetsPath(left, out string leftFile, out _)
                    && DirectoryHelper.TryResolveAssetsPath(right, out string rightFile, out _)
                    && string.Equals(leftFile, rightFile, StringComparison.OrdinalIgnoreCase)
                );
        }

        private static bool IsOutputShared(
            ScriptableSpriteAtlas config,
            List<ScriptableSpriteAtlas> projectConfigs,
            List<string> projectOutputs
        )
        {
            string output = GetOutput(config);
            int projectCount = projectConfigs.Count;
            for (int index = 0; index < projectCount; ++index)
            {
                if (projectConfigs[index] != config && IsSameOutput(projectOutputs[index], output))
                {
                    return true;
                }
            }
            return false;
        }

        private static string DescribeSharedOutput(
            ScriptableSpriteAtlas config,
            List<ScriptableSpriteAtlas> projectConfigs,
            List<string> projectOutputs
        )
        {
            using PooledResource<List<string>> nameLease = Buffers<string>.List.Get(
                out List<string> names
            );
            names.Add(DescribeConfig(config));
            string output = GetOutput(config);
            int projectCount = projectConfigs.Count;
            for (int index = 0; index < projectCount; ++index)
            {
                if (IsSameOutput(projectOutputs[index], output))
                {
                    string name = DescribeConfig(projectConfigs[index]);
                    if (!names.Contains(name))
                    {
                        names.Add(name);
                    }
                }
            }
            names.Sort(StringComparer.Ordinal);
            return $"Output path '{config.FullOutputPath}' is shared by {string.Join(", ", names)}. Give each configuration its own output path.";
        }

        private static string DescribeConfig(ScriptableSpriteAtlas config)
        {
            return $"'{config.name}' ({AssetDatabase.GetAssetPath(config)})";
        }

        private static bool CanGenerate(
            ScriptableSpriteAtlas config,
            List<ScriptableSpriteAtlas> projectConfigs,
            List<string> projectOutputs
        )
        {
            if (GetOutput(config) == null)
            {
                string problem = DescribeInvalidOutput(config);
                Debug.LogError(config == null ? problem : $"'{config.name}': {problem}", config);
                return false;
            }
            // A configuration built or copied in code is a deliberate one-off, so only assets compete.
            if (
                EditorUtility.IsPersistent(config)
                && IsOutputShared(config, projectConfigs, projectOutputs)
            )
            {
                Debug.LogError(
                    $"'{config.name}': {DescribeSharedOutput(config, projectConfigs, projectOutputs)}",
                    config
                );
                return false;
            }
            return !IsBlockedByOtherAsset(config);
        }

        private static void UseUnclaimedOutputName(ScriptableSpriteAtlas config)
        {
            using PooledResource<List<ScriptableSpriteAtlas>> configLease =
                Buffers<ScriptableSpriteAtlas>.List.Get(out List<ScriptableSpriteAtlas> configs);
            using PooledResource<List<string>> outputLease = Buffers<string>.List.Get(
                out List<string> outputs
            );
            FindProjectConfigs(configs);
            FindOutputs(configs, outputs);
            string defaultName = config.outputSpriteAtlasName;
            for (
                int suffix = 1;
                IsOutputShared(config, configs, outputs) || IsOutputOccupied(config.FullOutputPath);
                ++suffix
            )
            {
                config.outputSpriteAtlasName = $"{defaultName} {suffix}";
            }
        }

        private static void AddAtlasDifferences(
            ScriptableSpriteAtlas config,
            List<string> differences
        )
        {
            SpriteAtlas atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(config.FullOutputPath);
            if (atlas == null)
            {
                differences.Add(
                    IsOutputOccupied(config.FullOutputPath)
                        ? "Output path is occupied by another asset."
                        : "Atlas is missing."
                );
                return;
            }
            Object[] packables = atlas.GetPackables();
            int expectedCount = 0;
            if (config.spritesToPack != null)
            {
                foreach (Sprite sprite in config.spritesToPack)
                {
                    if (sprite != null)
                    {
                        if (
                            packables.Length <= expectedCount
                            || !SamePackable(packables[expectedCount], sprite)
                        )
                        {
                            differences.Add("Packables differ.");
                            break;
                        }
                        ++expectedCount;
                    }
                }
            }
            if (expectedCount != packables.Length && !differences.Contains("Packables differ."))
            {
                differences.Add("Packables differ.");
            }
            SpriteAtlasPackingSettings packing = atlas.GetPackingSettings();
            if (
                packing.enableRotation != config.enableRotation
                || packing.padding != config.padding
                || packing.enableTightPacking != config.enableTightPacking
                || packing.enableAlphaDilation != config.enableAlphaDilation
            )
            {
                differences.Add("Packing settings differ.");
            }
            if (atlas.GetTextureSettings().readable != config.readWriteEnabled)
            {
                differences.Add("Texture settings differ.");
            }
            ComparePlatform(
                atlas,
                TexturePlatformNameHelper.DefaultPlatformName,
                true,
                config.maxTextureSize,
                config.compression,
                config.useCrunchCompression,
                config.crunchCompressionLevel,
                differences
            );
            ComparePlatform(
                atlas,
                "Standalone",
                config.overrideStandalone,
                config.standaloneMaxTextureSize,
                config.standaloneCompression,
                config.standaloneUseCrunchCompression,
                config.standaloneCrunchCompressionLevel,
                differences
            );
            ComparePlatform(
                atlas,
                "iPhone",
                config.overrideIPhone,
                config.iPhoneMaxTextureSize,
                config.iPhoneCompression,
                config.iPhoneUseCrunchCompression,
                config.iPhoneCrunchCompressionLevel,
                differences
            );
            ComparePlatform(
                atlas,
                "Android",
                config.overrideAndroid,
                config.androidMaxTextureSize,
                config.androidCompression,
                config.androidUseCrunchCompression,
                config.androidCrunchCompressionLevel,
                differences
            );
        }

        private static ValueTuple<bool, ScriptableSpriteAtlas, string> CreateConfig(
            string assetPath
        )
        {
            if (
                string.IsNullOrWhiteSpace(assetPath)
                || !string.Equals(assetPath, assetPath.Trim(), StringComparison.Ordinal)
            )
            {
                return (
                    false,
                    null,
                    "A configuration asset path without surrounding whitespace is required."
                );
            }

            string path = assetPath.SanitizePath();
            if (
                !path.StartsWith("Assets/", StringComparison.Ordinal)
                || !string.Equals(
                    Path.GetExtension(path),
                    ".asset",
                    StringComparison.OrdinalIgnoreCase
                )
                || path.Contains("//")
            )
            {
                return (false, null, "Configuration path must be an .asset file under Assets.");
            }

            string[] segments = path.Split('/');
            foreach (string segment in segments)
            {
                if (
                    string.Equals(segment, ".", StringComparison.Ordinal)
                    || string.Equals(segment, "..", StringComparison.Ordinal)
                    || string.IsNullOrWhiteSpace(segment)
                )
                {
                    return (false, null, "Configuration path contains an invalid segment.");
                }
            }

            if (AssetDatabaseBatchHelper.IsCurrentlyBatching)
            {
                return (false, null, "Create the configuration outside an asset batch.");
            }

            ScriptableSpriteAtlas created = null;
            try
            {
                string parent = Path.GetDirectoryName(path).SanitizePath();
                if (!AssetDatabase.IsValidFolder(parent))
                {
                    return (false, null, $"Configuration parent folder '{parent}' does not exist.");
                }

                string fullPath = Path.Combine(Path.GetDirectoryName(Application.dataPath), path);
                if (
                    File.Exists(fullPath)
                    || Directory.Exists(fullPath)
                    || AssetDatabase.LoadMainAssetAtPath(path) != null
                )
                {
                    return (false, null, $"Configuration path '{path}' is already occupied.");
                }

                created = ScriptableObject.CreateInstance<ScriptableSpriteAtlas>();
                UseUnclaimedOutputName(created);
                AssetDatabase.CreateAsset(created, path);
                if (!EditorUtility.IsPersistent(created))
                {
                    return (
                        false,
                        null,
                        $"Unity did not create a configuration asset at '{path}'."
                    );
                }

                Undo.RegisterCreatedObjectUndo(created, "Create Sprite Atlas Configuration");
                if (!ScopedAssetSave.TrySave(created, out string saveError))
                {
                    return (
                        false,
                        created,
                        $"Configuration asset was created at '{path}', but finalization failed: {saveError}"
                    );
                }
                AssetDatabase.Refresh();
                return (true, created, string.Empty);
            }
            catch (Exception exception)
            {
                bool persisted = created != null && EditorUtility.IsPersistent(created);
                return persisted
                    ? (
                        false,
                        created,
                        $"Configuration asset was created at '{path}', but finalization failed: {exception.Message}"
                    )
                    : (false, null, exception.Message);
            }
            finally
            {
                if (created != null && !EditorUtility.IsPersistent(created))
                {
                    Object.DestroyImmediate(created);
                }
            }
        }

        private static ValueTuple<bool, int, string> SetSourceTexturesUncompressed(
            ScriptableSpriteAtlas config,
            bool applyChanges,
            Action<string, int, int> progress
        )
        {
            if (config == null || config.spritesToPack == null)
            {
                return (false, 0, "A sprite atlas config with a sprite list is required.");
            }

            int changedTextures = 0;
            string error = null;
            bool succeeded = true;
            using PooledResource<List<TextureImporter>> changedLease =
                Buffers<TextureImporter>.List.Get(out List<TextureImporter> changedImporters);
            try
            {
                using PooledResource<HashSet<string>> pathLease = Buffers<string>.HashSet.Get(
                    out HashSet<string> seenPaths
                );
                using PooledResource<List<string>> pathListLease = Buffers<string>.List.Get(
                    out List<string> paths
                );
                using PooledResource<List<TextureImporter>> importerLease =
                    Buffers<TextureImporter>.List.Get(out List<TextureImporter> candidates);

                foreach (Sprite sprite in config.spritesToPack)
                {
                    if (sprite == null || sprite.texture == null)
                    {
                        continue;
                    }

                    string path = AssetDatabase.GetAssetPath(sprite.texture);
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        return (false, 0, $"No asset path exists for sprite '{sprite.name}'.");
                    }
                    if (seenPaths.Add(path))
                    {
                        paths.Add(path);
                    }
                }

                foreach (string path in paths)
                {
                    TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (importer == null)
                    {
                        return (false, 0, $"No texture importer exists at '{path}'.");
                    }

                    TextureImporterPlatformSettings settings =
                        importer.GetDefaultPlatformTextureSettings();
                    TextureImporterFormat format = importer.DoesSourceTextureHaveAlpha()
                        ? TextureImporterFormat.RGBA32
                        : TextureImporterFormat.RGB24;
                    if (
                        importer.crunchedCompression
                        || importer.textureCompression != TextureImporterCompression.Uncompressed
                        || settings.format != format
                        || settings.textureCompression != TextureImporterCompression.Uncompressed
                        || settings.crunchedCompression
                        || settings.compressionQuality != 100
                        || !settings.overridden
                    )
                    {
                        candidates.Add(importer);
                    }
                }

                if (!applyChanges)
                {
                    return (true, candidates.Count, null);
                }

                using (AssetDatabaseBatchHelper.BeginBatch(refreshOnDispose: false))
                {
                    for (int index = 0; index < candidates.Count; ++index)
                    {
                        TextureImporter importer = candidates[index];
                        string path = importer.assetPath;
                        progress?.Invoke(path, index + 1, candidates.Count);

                        TextureImporterPlatformSettings settings =
                            importer.GetDefaultPlatformTextureSettings();
                        TextureImporterFormat format = importer.DoesSourceTextureHaveAlpha()
                            ? TextureImporterFormat.RGBA32
                            : TextureImporterFormat.RGB24;
                        Undo.RecordObject(importer, "Set Sprite Texture To Uncompressed");
                        changedImporters.Add(importer);
                        importer.crunchedCompression = false;
                        importer.textureCompression = TextureImporterCompression.Uncompressed;
                        settings.format = format;
                        settings.textureCompression = TextureImporterCompression.Uncompressed;
                        settings.crunchedCompression = false;
                        settings.compressionQuality = 100;
                        settings.overridden = true;
                        importer.SetPlatformTextureSettings(settings);
                        EditorUtility.SetDirty(importer);
                        importer.SaveAndReimport();
                    }
                }
            }
            catch (Exception exception)
            {
                succeeded = false;
                error = exception.Message;
            }

            foreach (TextureImporter importer in changedImporters)
            {
                string path;
                try
                {
                    path = importer.assetPath;
                    importer.SaveAndReimport();
                    ++changedTextures;
                }
                catch (Exception exception)
                {
                    succeeded = false;
                    error = string.IsNullOrWhiteSpace(error)
                        ? exception.Message
                        : error + " Final import failed: " + exception.Message;
                    continue;
                }

                try
                {
                    TextureImporter saved = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (saved == null)
                    {
                        throw new InvalidOperationException(
                            $"No texture importer exists at '{path}'."
                        );
                    }
                    TextureImporterPlatformSettings settings =
                        saved.GetDefaultPlatformTextureSettings();
                    TextureImporterFormat expectedFormat = saved.DoesSourceTextureHaveAlpha()
                        ? TextureImporterFormat.RGBA32
                        : TextureImporterFormat.RGB24;
                    if (
                        saved.textureCompression != TextureImporterCompression.Uncompressed
                        || saved.crunchedCompression
                        || settings.textureCompression != TextureImporterCompression.Uncompressed
                        || settings.crunchedCompression
                        || settings.format != expectedFormat
                        || settings.compressionQuality != 100
                        || !settings.overridden
                    )
                    {
                        throw new InvalidOperationException(
                            $"Uncompressed import settings did not persist at '{path}'."
                        );
                    }
                }
                catch (Exception exception)
                {
                    succeeded = false;
                    error = string.IsNullOrWhiteSpace(error)
                        ? exception.Message
                        : error + " Final verification failed: " + exception.Message;
                }
            }

            if (0 < changedImporters.Count)
            {
                try
                {
                    AssetDatabase.Refresh();
                }
                catch (Exception exception)
                {
                    succeeded = false;
                    error = string.IsNullOrWhiteSpace(error)
                        ? exception.Message
                        : error + " Final refresh failed: " + exception.Message;
                }
            }
            return (succeeded, changedTextures, error);
        }

        private static void AppendNonEmptyStrings(
            IReadOnlyList<string> source,
            List<string> destination
        )
        {
            if (source == null || destination == null)
            {
                return;
            }

            int sourceCount = source.Count;
            for (int i = 0; i < sourceCount; ++i)
            {
                string value = source[i];
                if (!string.IsNullOrWhiteSpace(value))
                {
                    destination.Add(value);
                }
            }
        }

        private static void AppendSanitizedPrefixes(
            IReadOnlyList<string> source,
            List<string> destination
        )
        {
            if (source == null || destination == null)
            {
                return;
            }

            int sourceCount = source.Count;
            for (int i = 0; i < sourceCount; ++i)
            {
                string prefix = source[i];
                if (string.IsNullOrWhiteSpace(prefix))
                {
                    continue;
                }

                destination.Add(prefix.SanitizePath());
            }
        }

        private static bool MatchesLabelRule(
            IReadOnlyList<string> configuredLabels,
            LabelSelectionMode selectionMode,
            IReadOnlyList<string> assetLabels
        )
        {
            if (configuredLabels == null || configuredLabels.Count == 0)
            {
                return true;
            }

            if (assetLabels == null || assetLabels.Count == 0)
            {
                return false;
            }

            int configuredLabelCount = configuredLabels.Count;
            switch (selectionMode)
            {
                case LabelSelectionMode.All:
                {
                    for (int i = 0; i < configuredLabelCount; ++i)
                    {
                        if (!AssetLabelsContain(assetLabels, configuredLabels[i]))
                        {
                            return false;
                        }
                    }
                    return true;
                }
                case LabelSelectionMode.AnyOf:
                {
                    for (int i = 0; i < configuredLabelCount; ++i)
                    {
                        if (AssetLabelsContain(assetLabels, configuredLabels[i]))
                        {
                            return true;
                        }
                    }
                    return false;
                }
                default:
                    return false;
            }
        }

        private static bool AssetLabelsContain(IReadOnlyList<string> assetLabels, string label)
        {
            if (assetLabels == null || assetLabels.Count == 0 || string.IsNullOrWhiteSpace(label))
            {
                return false;
            }

            int assetLabelCount = assetLabels.Count;
            for (int i = 0; i < assetLabelCount; ++i)
            {
                if (string.Equals(assetLabels[i], label, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsValidLabelSelectionMode(LabelSelectionMode mode)
        {
            return mode == LabelSelectionMode.All || mode == LabelSelectionMode.AnyOf;
        }

        private static string[] LoadAssetLabels(string assetPath)
        {
            Object mainAsset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (mainAsset == null)
            {
                return Array.Empty<string>();
            }

            string[] labels = AssetDatabase.GetLabels(mainAsset);
            return labels ?? Array.Empty<string>();
        }

        private static bool ProcessSourceFolderEntry(
            ScriptableSpriteAtlas config,
            SourceFolderEntry entry,
            HashSet<Sprite> foundSpritesInFolders
        )
        {
            if (entry == null)
            {
                Debug.LogError(
                    $"'{config.name}': Null source folder entry prevents a complete scan.",
                    config
                );
                return false;
            }

            string folderPath = entry.folderPath.SanitizePath();
            if (string.IsNullOrWhiteSpace(folderPath) || !AssetDatabase.IsValidFolder(folderPath))
            {
                Debug.LogError(
                    $"'{config.name}': Invalid or empty folder path '{entry.folderPath}' prevents a complete scan.",
                    config
                );
                return false;
            }

            bool includeRegexFilter = entry.selectionMode.HasFlagNoAlloc(SpriteSelectionMode.Regex);
            bool includeLabelFilter =
                entry.selectionMode.HasFlagNoAlloc(SpriteSelectionMode.Labels)
                && entry.labels is { Count: > 0 };

            if (
                entry.selectionMode != SpriteSelectionMode.Regex
                && entry.selectionMode != SpriteSelectionMode.Labels
                && entry.selectionMode != (SpriteSelectionMode.Regex | SpriteSelectionMode.Labels)
            )
            {
                Debug.LogError(
                    $"'{config.name}', Folder '{entry.folderPath}': Invalid sprite selection mode.",
                    config
                );
                return false;
            }
            if (includeLabelFilter && !IsValidLabelSelectionMode(entry.labelSelectionMode))
            {
                Debug.LogError(
                    $"'{config.name}', Folder '{entry.folderPath}': Invalid label selection mode.",
                    config
                );
                return false;
            }
            if (
                entry.excludeLabels is { Count: > 0 }
                && !IsValidLabelSelectionMode(entry.excludeLabelSelectionMode)
            )
            {
                Debug.LogError(
                    $"'{config.name}', Folder '{entry.folderPath}': Invalid exclusion label selection mode.",
                    config
                );
                return false;
            }
            if (
                includeRegexFilter
                && includeLabelFilter
                && entry.regexAndTagLogic != SpriteSelectionBooleanLogic.And
                && entry.regexAndTagLogic != SpriteSelectionBooleanLogic.Or
            )
            {
                Debug.LogError(
                    $"'{config.name}', Folder '{entry.folderPath}': Invalid regex and label selection logic.",
                    config
                );
                return false;
            }

            List<string> includeLabels = null;
            List<string> excludeLabels = null;
            List<string> excludePrefixes = null;
            List<Regex> compiledRegexes = null;
            List<Regex> compiledExcludeRegexes = null;

            PooledResource<List<string>> includeLabelsLease = default;
            PooledResource<List<string>> excludeLabelsLease = default;
            PooledResource<List<string>> excludePrefixesLease = default;
            PooledResource<List<Regex>> compiledRegexesLease = default;
            PooledResource<List<Regex>> compiledExcludeRegexesLease = default;

            using (
                PooledResource<List<string>> guidListLease = Buffers<string>.List.Get(
                    out List<string> guidList
                )
            )
            {
                try
                {
                    if (includeLabelFilter)
                    {
                        includeLabelsLease = Buffers<string>.List.Get(out includeLabels);
                        AppendNonEmptyStrings(entry.labels, includeLabels);
                        if (includeLabels.Count == 0)
                        {
                            includeLabelFilter = false;
                        }
                        else if (!IsValidLabelSelectionMode(entry.labelSelectionMode))
                        {
                            Debug.LogError(
                                $"'{config.name}', Folder '{entry.folderPath}': Invalid LabelSelectionMode value '{entry.labelSelectionMode}'. Skipping label filtering for this entry."
                            );
                            includeLabelFilter = false;
                        }
                    }

                    bool hasExcludeLabels = entry.excludeLabels is { Count: > 0 };
                    if (hasExcludeLabels)
                    {
                        excludeLabelsLease = Buffers<string>.List.Get(out excludeLabels);
                        AppendNonEmptyStrings(entry.excludeLabels, excludeLabels);
                        if (excludeLabels.Count == 0)
                        {
                            hasExcludeLabels = false;
                        }
                        else if (!IsValidLabelSelectionMode(entry.excludeLabelSelectionMode))
                        {
                            Debug.LogError(
                                $"'{config.name}', Folder '{entry.folderPath}': Invalid LabelSelectionMode value '{entry.excludeLabelSelectionMode}'. Skipping exclude label filtering for this entry."
                            );
                            hasExcludeLabels = false;
                        }
                    }

                    bool hasExcludePrefixes = entry.excludePathPrefixes is { Count: > 0 };
                    if (hasExcludePrefixes)
                    {
                        excludePrefixesLease = Buffers<string>.List.Get(out excludePrefixes);
                        AppendSanitizedPrefixes(entry.excludePathPrefixes, excludePrefixes);
                        if (excludePrefixes.Count == 0)
                        {
                            hasExcludePrefixes = false;
                        }
                    }

                    bool searchedByLabels =
                        includeLabelFilter
                        && TryFindLabelFilteredAssets(
                            config,
                            entry,
                            folderPath,
                            includeLabels,
                            guidList
                        );

                    if (!searchedByLabels)
                    {
                        string[] defaultGuids = AssetDatabase.FindAssets(
                            "t:Texture2D",
                            new[] { folderPath }
                        );
                        if (defaultGuids != null && 0 < defaultGuids.Length)
                        {
                            guidList.AddRange(defaultGuids);
                        }
                    }

                    if (includeRegexFilter && entry.regexes is { Count: > 0 })
                    {
                        compiledRegexesLease = Buffers<Regex>.List.Get(out compiledRegexes);
                        if (
                            !CompileRegexPatterns(
                                config,
                                entry,
                                entry.regexes,
                                compiledRegexes,
                                "Regex"
                            )
                        )
                        {
                            return false;
                        }
                    }

                    bool hasExcludeRegexes = entry.excludeRegexes is { Count: > 0 };
                    if (hasExcludeRegexes)
                    {
                        compiledExcludeRegexesLease = Buffers<Regex>.List.Get(
                            out compiledExcludeRegexes
                        );
                        if (
                            !CompileRegexPatterns(
                                config,
                                entry,
                                entry.excludeRegexes,
                                compiledExcludeRegexes,
                                "Exclude Regex"
                            )
                        )
                        {
                            return false;
                        }
                        if (compiledExcludeRegexes.Count == 0)
                        {
                            hasExcludeRegexes = false;
                        }
                    }

                    if (guidList.Count == 0)
                    {
                        return true;
                    }

                    bool needsExcludeLabels =
                        hasExcludeLabels && excludeLabels != null && 0 < excludeLabels.Count;
                    bool needsLabels = includeLabelFilter || needsExcludeLabels;

                    foreach (string guid in guidList)
                    {
                        string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                        if (string.IsNullOrWhiteSpace(assetPath))
                        {
                            continue;
                        }

                        string fileName = Path.GetFileName(assetPath);
                        bool regexMatch = true;
                        if (
                            compiledRegexes != null
                            && 0 < compiledRegexes.Count
                            && !string.IsNullOrWhiteSpace(fileName)
                        )
                        {
                            foreach (Regex rx in compiledRegexes)
                            {
                                if (!rx.IsMatch(fileName))
                                {
                                    regexMatch = false;
                                    break;
                                }
                            }
                        }

                        string[] assetLabels = needsLabels
                            ? LoadAssetLabels(assetPath)
                            : Array.Empty<string>();
                        bool labelMatch = true;
                        if (includeLabelFilter)
                        {
                            labelMatch = MatchesLabelRule(
                                includeLabels,
                                entry.labelSelectionMode,
                                assetLabels
                            );
                        }

                        bool passesFilters;
                        if (includeRegexFilter && includeLabelFilter)
                        {
                            switch (entry.regexAndTagLogic)
                            {
                                case SpriteSelectionBooleanLogic.And:
                                    passesFilters = regexMatch && labelMatch;
                                    break;
                                case SpriteSelectionBooleanLogic.Or:
                                    passesFilters = regexMatch || labelMatch;
                                    break;
                                default:
                                    Debug.LogError(
                                        $"'{config.name}', Folder '{entry.folderPath}': Invalid SpriteSelectionBooleanLogic value '{entry.regexAndTagLogic}'. Defaulting to AND logic."
                                    );
                                    passesFilters = regexMatch && labelMatch;
                                    break;
                            }
                        }
                        else if (includeRegexFilter)
                        {
                            passesFilters = regexMatch;
                        }
                        else if (includeLabelFilter)
                        {
                            passesFilters = labelMatch;
                        }
                        else
                        {
                            passesFilters = true;
                        }

                        if (!passesFilters)
                        {
                            continue;
                        }

                        bool excluded = false;
                        if (!excluded && hasExcludePrefixes && excludePrefixes != null)
                        {
                            string sanitizedAssetPath = assetPath.SanitizePath();
                            foreach (string prefix in excludePrefixes)
                            {
                                if (
                                    sanitizedAssetPath.StartsWith(
                                        prefix,
                                        StringComparison.OrdinalIgnoreCase
                                    )
                                )
                                {
                                    excluded = true;
                                    break;
                                }
                            }
                        }

                        if (
                            !excluded
                            && hasExcludeRegexes
                            && compiledExcludeRegexes != null
                            && !string.IsNullOrWhiteSpace(fileName)
                        )
                        {
                            foreach (Regex rx in compiledExcludeRegexes)
                            {
                                if (rx.IsMatch(fileName))
                                {
                                    excluded = true;
                                    break;
                                }
                            }
                        }

                        if (!excluded && needsExcludeLabels)
                        {
                            excluded = MatchesLabelRule(
                                excludeLabels,
                                entry.excludeLabelSelectionMode,
                                assetLabels
                            );
                        }

                        if (excluded)
                        {
                            continue;
                        }

                        Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
                        if (assets == null || assets.Length == 0)
                        {
                            continue;
                        }

                        foreach (Object asset in assets)
                        {
                            if (asset is Sprite spriteAsset && spriteAsset != null)
                            {
                                foundSpritesInFolders.Add(spriteAsset);
                            }
                        }
                    }
                }
                finally
                {
                    compiledRegexesLease.Dispose();
                    compiledExcludeRegexesLease.Dispose();
                    includeLabelsLease.Dispose();
                    excludeLabelsLease.Dispose();
                    excludePrefixesLease.Dispose();
                }
            }
            return true;
        }

        private static bool TryFindLabelFilteredAssets(
            ScriptableSpriteAtlas config,
            SourceFolderEntry entry,
            string folderPath,
            IReadOnlyList<string> includeLabels,
            List<string> guidList
        )
        {
            if (includeLabels == null || includeLabels.Count == 0)
            {
                return false;
            }

            if (!IsValidLabelSelectionMode(entry.labelSelectionMode))
            {
                Debug.LogError(
                    $"'{config.name}', Folder '{entry.folderPath}': Invalid LabelSelectionMode value '{entry.labelSelectionMode}'. Skipping label pre-filter."
                );
                return false;
            }

            int includeLabelCount = includeLabels.Count;
            switch (entry.labelSelectionMode)
            {
                case LabelSelectionMode.All:
                {
                    string query = "t:Texture2D";
                    for (int i = 0; i < includeLabelCount; ++i)
                    {
                        string label = includeLabels[i];
                        if (!string.IsNullOrWhiteSpace(label))
                        {
                            query += $" l:{label}";
                        }
                    }

                    string[] guids = AssetDatabase.FindAssets(query, new[] { folderPath });
                    if (guids != null && 0 < guids.Length)
                    {
                        guidList.AddRange(guids);
                    }
                    return true;
                }
                case LabelSelectionMode.AnyOf:
                {
                    using (
                        PooledResource<HashSet<string>> setLease = Buffers<string>.HashSet.Get(
                            out HashSet<string> set
                        )
                    )
                    {
                        for (int i = 0; i < includeLabelCount; ++i)
                        {
                            string label = includeLabels[i];
                            if (string.IsNullOrWhiteSpace(label))
                            {
                                continue;
                            }

                            string query = $"t:Texture2D l:{label}";
                            string[] guids = AssetDatabase.FindAssets(query, new[] { folderPath });
                            if (guids == null || guids.Length == 0)
                            {
                                continue;
                            }

                            foreach (string guidsElement in guids)
                            {
                                set.Add(guidsElement);
                            }
                        }

                        if (0 < set.Count)
                        {
                            guidList.AddRange(set);
                        }
                    }
                    return true;
                }
                default:
                {
                    return false;
                }
            }
        }

        private static bool CompileRegexPatterns(
            ScriptableSpriteAtlas config,
            SourceFolderEntry entry,
            IReadOnlyList<string> patterns,
            List<Regex> destination,
            string description
        )
        {
            if (patterns == null || destination == null)
            {
                return false;
            }

            int patternCount = patterns.Count;
            for (int i = 0; i < patternCount; ++i)
            {
                string pattern = patterns[i];
                if (string.IsNullOrWhiteSpace(pattern))
                {
                    continue;
                }

                try
                {
                    destination.Add(
                        new Regex(
                            pattern,
                            RegexOptions.IgnoreCase
                                | RegexOptions.CultureInvariant
                                | RegexOptions.Compiled
                        )
                    );
                }
                catch (ArgumentException e)
                {
                    Debug.LogError(
                        $"'{config.name}', Folder '{entry.folderPath}': Invalid {description} pattern '{pattern}'. This pattern will be ignored.",
                        config
                    );
                    Debug.LogException(e, config);
                    return false;
                }
            }
            return true;
        }

        private static bool IsOutputOccupied(string path)
        {
            string fullPath = Path.Combine(Path.GetDirectoryName(Application.dataPath), path);
            return File.Exists(fullPath) || Directory.Exists(fullPath);
        }

        private static bool IsBlockedByOtherAsset(ScriptableSpriteAtlas config)
        {
            string path = config.FullOutputPath;
            if (AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path) != null || !IsOutputOccupied(path))
            {
                return false;
            }
            Debug.LogError(
                $"'{config.name}': Output path '{path}' is occupied by another asset.",
                config
            );
            return true;
        }

        private static bool SamePackable(Object actual, Sprite expected)
        {
            if (actual == expected)
            {
                return true;
            }
            if (actual == null || expected == null)
            {
                return false;
            }
            return AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    actual,
                    out string actualGuid,
                    out long actualLocalId
                )
                && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    expected,
                    out string expectedGuid,
                    out long expectedLocalId
                )
                && string.Equals(actualGuid, expectedGuid, StringComparison.Ordinal)
                && actualLocalId == expectedLocalId;
        }

        private static bool RemoveNullSprites(ScriptableSpriteAtlas config)
        {
            if (config.spritesToPack == null)
            {
                return false;
            }
            bool hasMissingSprite = false;
            foreach (Sprite sprite in config.spritesToPack)
            {
                if (sprite == null)
                {
                    hasMissingSprite = true;
                    break;
                }
            }
            if (!hasMissingSprite)
            {
                return false;
            }
            Undo.RecordObject(config, "Remove Missing Sprite Atlas Entries");
            config.spritesToPack.RemoveAll(sprite => sprite == null);
            EditorUtility.SetDirty(config);
            return true;
        }

        private static ValueTuple<bool, bool> GenerateCore(ScriptableSpriteAtlas config)
        {
            // A recipe built in code is not an asset, so it has no file to bring up to date.
            string configError = null;
            if (
                EditorUtility.IsPersistent(config)
                && !ScopedAssetSave.TrySave(config, out configError)
            )
            {
                Debug.LogError(
                    $"'{config.name}': Failed to save sprite atlas configuration before generation: {configError}",
                    config
                );
                return (false, false);
            }
            string outputPath = config.FullOutputPath;
            SpriteAtlas atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(outputPath);
            using PooledResource<List<string>> differenceLease = Buffers<string>.List.Get(
                out List<string> differences
            );
            AddAtlasDifferences(config, differences);
            if (differences.Count == 0)
            {
                // A matching atlas is dirty only when an earlier write failed or its edits were never saved.
                bool unsaved = EditorUtility.IsDirty(atlas);
                return TrySaveOutput(config, atlas) ? (unsaved, true) : (false, false);
            }
            bool created = atlas == null;
            if (created)
            {
                if (IsOutputOccupied(outputPath))
                {
                    Debug.LogError(
                        $"'{config.name}': Output path '{outputPath}' is occupied by another asset.",
                        config
                    );
                    return (false, false);
                }
                atlas = new SpriteAtlas();
            }
            else
            {
                Undo.RecordObject(atlas, "Update Sprite Atlas");
                atlas.Remove(atlas.GetPackables());
            }
            SpriteAtlasPackingSettings packing = atlas.GetPackingSettings();
            packing.enableRotation = config.enableRotation;
            packing.padding = config.padding;
            packing.enableTightPacking = config.enableTightPacking;
            packing.enableAlphaDilation = config.enableAlphaDilation;
            atlas.SetPackingSettings(packing);
            SpriteAtlasTextureSettings texture = atlas.GetTextureSettings();
            texture.readable = config.readWriteEnabled;
            atlas.SetTextureSettings(texture);
            ApplyPlatform(
                atlas,
                TexturePlatformNameHelper.DefaultPlatformName,
                true,
                config.maxTextureSize,
                config.compression,
                config.useCrunchCompression,
                config.crunchCompressionLevel
            );
            ApplyPlatform(
                atlas,
                "Standalone",
                config.overrideStandalone,
                config.standaloneMaxTextureSize,
                config.standaloneCompression,
                config.standaloneUseCrunchCompression,
                config.standaloneCrunchCompressionLevel
            );
            ApplyPlatform(
                atlas,
                "iPhone",
                config.overrideIPhone,
                config.iPhoneMaxTextureSize,
                config.iPhoneCompression,
                config.iPhoneUseCrunchCompression,
                config.iPhoneCrunchCompressionLevel
            );
            ApplyPlatform(
                atlas,
                "Android",
                config.overrideAndroid,
                config.androidMaxTextureSize,
                config.androidCompression,
                config.androidUseCrunchCompression,
                config.androidCrunchCompressionLevel
            );
            if (config.spritesToPack != null)
            {
                using PooledResource<List<Object>> spriteLease = Buffers<Object>.List.Get(
                    out List<Object> sprites
                );
                foreach (Sprite sprite in config.spritesToPack)
                {
                    if (sprite != null)
                    {
                        sprites.Add(sprite);
                    }
                }
                if (0 < sprites.Count)
                {
                    atlas.Add(sprites.ToArray());
                }
            }
            if (created)
            {
                if (!TryCreateOutput(config, atlas, outputPath))
                {
                    return (false, false);
                }
            }
            else
            {
                EditorUtility.SetDirty(atlas);
            }
            return TrySaveOutput(config, atlas) ? (true, true) : (false, false);
        }

        private static bool TryCreateOutput(
            ScriptableSpriteAtlas config,
            SpriteAtlas atlas,
            string outputPath
        )
        {
            try
            {
                AssetDatabaseBatchHelper.EnsureAssetParentFolder(outputPath);
                AssetDatabase.CreateAsset(atlas, outputPath);
                bool pendingInBatch =
                    0 < AssetDatabaseBatchHelper.CurrentBatchDepth
                    && EditorUtility.IsPersistent(atlas)
                    && IsOutputOccupied(outputPath);
                if (
                    pendingInBatch
                    || string.Equals(
                        AssetDatabase.GetAssetPath(atlas),
                        outputPath,
                        StringComparison.Ordinal
                    )
                )
                {
                    return true;
                }
                Debug.LogError(
                    $"'{config.name}': Failed to create Sprite Atlas at '{outputPath}'.",
                    config
                );
                return false;
            }
            finally
            {
                if (!EditorUtility.IsPersistent(atlas))
                {
                    Object.DestroyImmediate(atlas);
                }
            }
        }

        private static bool TrySaveOutput(ScriptableSpriteAtlas config, SpriteAtlas atlas)
        {
            if (ScopedAssetSave.TrySave(atlas, out string error))
            {
                return true;
            }
            Debug.LogError(
                $"'{config.name}': Failed to save the generated sprite atlas: {error}",
                config
            );
            return false;
        }

        private static void ApplyPlatform(
            SpriteAtlas atlas,
            string name,
            bool overridden,
            int maxSize,
            TextureImporterCompression compression,
            bool crunched,
            int quality
        )
        {
            TextureImporterPlatformSettings settings = atlas.GetPlatformSettings(name);
            settings.name = name;
            settings.overridden = overridden;
            if (overridden)
            {
                settings.maxTextureSize = maxSize;
                settings.textureCompression = compression;
                settings.crunchedCompression = crunched;
                settings.compressionQuality = Mathf.Clamp(quality, 0, 100);
                settings.format = TextureImporterFormat.Automatic;
            }
            atlas.SetPlatformSettings(settings);
        }

        private static void ComparePlatform(
            SpriteAtlas atlas,
            string name,
            bool overridden,
            int maxSize,
            TextureImporterCompression compression,
            bool crunched,
            int quality,
            List<string> differences
        )
        {
            TextureImporterPlatformSettings settings = atlas.GetPlatformSettings(name);
            if (
                settings.overridden != overridden
                || (
                    overridden
                    && (
                        settings.maxTextureSize != maxSize
                        || settings.textureCompression != compression
                        || settings.crunchedCompression != crunched
                        || settings.compressionQuality != Mathf.Clamp(quality, 0, 100)
                        || settings.format != TextureImporterFormat.Automatic
                    )
                )
            )
            {
                differences.Add(name + " platform settings differ.");
            }
        }
    }
#endif
}
