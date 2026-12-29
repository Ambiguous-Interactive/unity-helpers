// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#pragma warning disable UAC0009 // Preserve diagnostics in development players.
#if DEVELOPMENT_BUILD
#define WALLSTOP_DEVELOPMENT_BUILD
#endif
#pragma warning restore UAC0009

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Helper;
#if WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR && !WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES
    using ScriptableObjectSingletonBase = Sirenix.OdinInspector.SerializedScriptableObject;
#else
    using ScriptableObjectSingletonBase = UnityEngine.ScriptableObject;
#endif
#if UNITY_EDITOR
    using UnityEditor;
#endif

    /// <summary>
    /// Provides a global, lazily loaded singleton pattern for <see cref="ScriptableObject"/> assets.
    /// Ensures that exactly one asset instance of <typeparamref name="T"/> is used at runtime.
    /// </summary>
    /// <remarks>
    /// The asset at the recorded metadata path takes priority. Fallback searches count each Unity
    /// object once, even if distinct assets compare equal by value. When several match, the first
    /// live asset by name after the duplicate warning wins. If the warning handler destroys them
    /// all, the next main-thread lookup can retry.
    ///
    /// <see cref="ScriptableSingletonPathAttribute"/> sets a custom Resources subfolder.
    /// Blank subfolders, including whitespace wrapped in slashes, use the Resources root.
    /// The editor utility “ScriptableObject Singleton Creator” automatically creates and relocates assets to
    /// the correct path on editor load — see docs/features/editor-tools/editor-tools-guide.md#scriptableobject-singleton-creator.
    ///
    /// Odin compatibility: this runtime type derives from Odin's serialized base when the
    /// <c>odininspector</c> package is installed unless <c>WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES</c> is defined; otherwise it falls back to <see cref="ScriptableObject"/>.
    /// </remarks>
    /// <typeparam name="T">Concrete singleton ScriptableObject type that derives from this base.</typeparam>
    /// <threadsafety>
    /// Thread-safety notes:
    /// <list type="bullet">
    ///   <item><description>
    ///     A previously created <see cref="Instance"/> may be read from a background thread. Any
    ///     path that would evaluate the lazy loader, including a shutdown refusal, must begin on
    ///     the main thread (enforced by <see cref="UnityMainThreadGuard"/>).
    ///   </description></item>
    ///   <item><description>
    ///     Warning deduplication uses two independent locks: <c>_metadataFolderWarnings</c> and <c>_missingInstanceWarnings</c>.
    ///     These locks are never nested and are only held briefly to check/add to their respective HashSets.
    ///     No deadlock risk exists because each lock guards an independent data structure with no cross-dependencies.
    ///   </description></item>
    /// </list>
    /// </threadsafety>
    public abstract class ScriptableObjectSingleton<T> : ScriptableObjectSingletonBase
        where T : ScriptableObjectSingleton<T>
    {
        private static ScriptableObjectSingletonMetadata _metadataAsset;
        private static bool _metadataLoadAttempted;
        private static bool _isClearingInstance;
        private static bool _isLoadingInstance;
        private static bool _metadataMissingWarningLogged;
        private static bool _metadataLoadFailureWarningLogged;
        private static readonly HashSet<string> _metadataFolderWarnings = new(
            StringComparer.Ordinal
        );
        private static readonly HashSet<string> _missingInstanceWarnings = new(
            StringComparer.Ordinal
        );
#if UNITY_EDITOR
        private static bool _duplicateMetadataWarningLogged;
#endif

        protected internal static Lazy<T> _lazyInstance = CreateLazy();

        static ScriptableObjectSingleton()
        {
            ScriptableObjectSingletonRegistry.Register(ClearInstance);
        }

        /// <summary>
        /// Returns the already loaded live instance without loading or creating an asset.
        /// </summary>
        /// <param name="instance">The loaded instance, or null when absent or destroyed.</param>
        /// <returns>Whether a loaded instance is available.</returns>
        public static bool TryGetInstance(out T instance)
        {
            Lazy<T> lazy = _lazyInstance;
            if (lazy != null && lazy.IsValueCreated)
            {
                T cached = lazy.Value;
                if (cached != null)
                {
                    instance = cached;
                    return true;
                }
            }

            instance = null;
            return false;
        }

        /// <summary>
        /// Clears the singleton cache on the main thread, allowing a fresh load on next access.
        /// </summary>
        internal static void ClearInstance()
        {
            UnityMainThreadGuard.EnsureMainThread();
            bool wasClearingInstance = _isClearingInstance;
            if (wasClearingInstance)
            {
                return;
            }

            _isClearingInstance = true;
            try
            {
                if (_lazyInstance.IsValueCreated)
                {
                    T value = _lazyInstance.Value;
                    if (value != null)
                    {
                        value.OnInstanceCleared();
                    }
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                // Failed factories and cleanup callbacks must not prevent the next load from recovering.
                _lazyInstance = CreateLazy();
                _metadataAsset = null;
                _metadataLoadAttempted = false;
                _isClearingInstance = wasClearingInstance;
            }
        }

        internal static Lazy<T> CreateLazy()
        {
            return new Lazy<T>(() => LoadInstance());
        }

        internal static string BuildLoadPath(string resourcesPath, string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(resourcesPath))
            {
                return typeName;
            }

            string trimmed = resourcesPath.Trim().Trim('/');
            return string.IsNullOrWhiteSpace(trimmed) ? typeName : $"{trimmed}/{typeName}";
        }

#if UNITY_EDITOR
        internal static string BuildCanonicalAssetPath(string loadPath)
        {
            if (string.IsNullOrWhiteSpace(loadPath))
            {
                return null;
            }

            string sanitized = loadPath.SanitizePath().Trim('/');
            if (string.IsNullOrWhiteSpace(sanitized))
            {
                return null;
            }

            return $"Assets/Resources/{sanitized}.asset".Replace("//", "/");
        }
#endif

        private static string GetResourcesPath()
        {
            Type type = typeof(T);
            if (
                ReflectionHelpers.TryGetAttributeSafe<ScriptableSingletonPathAttribute>(
                    type,
                    out ScriptableSingletonPathAttribute attribute,
                    inherit: false
                ) && !string.IsNullOrWhiteSpace(attribute.resourcesPath)
            )
            {
                return attribute.resourcesPath;
            }

            return string.Empty;
        }

        // Factory failures and reentrant Lazy access return the documented absent result instead of poisoning public access.
        private static T LoadInstance()
        {
            try
            {
                return LoadInstanceUnguarded();
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    $"Failed to load ScriptableObjectSingleton of type {typeof(T).Name}: {exception}"
                );
                return null;
            }
        }

        private static T LoadInstanceUnguarded()
        {
            Type type = typeof(T);
            List<T> candidates = new();

            bool metadataHit = TryPopulateCandidatesFromMetadata(type, candidates);

            if (!metadataHit)
            {
                string resourcesPath = GetResourcesPath();
                TryAddCandidate(candidates, LoadFromResourcesPath(resourcesPath, type.Name));

                if (candidates.Count == 0)
                {
                    TryAddCandidate(candidates, Resources.Load<T>(type.Name));
                }

#if UNITY_EDITOR
                AddEditorCandidates(type, resourcesPath, candidates);
#endif

                if (candidates.Count == 0)
                {
                    AddRuntimeDiscoveredCandidates(type, candidates);
                }

                if (candidates.Count == 0)
                {
                    AddGlobalResourcesCandidates(type, candidates);
                }
            }

            return ResolveCandidates(type, candidates);
        }

        private static bool TryPopulateCandidatesFromMetadata(Type type, List<T> candidates)
        {
            if (!TryGetMetadataEntry(type, out ScriptableObjectSingletonMetadata.Entry entry))
            {
                WarnMetadataMissing(type);
                return false;
            }

            bool loadPathAttempted = false;
            string loadPath = entry.resourcesLoadPath;
            if (!string.IsNullOrWhiteSpace(loadPath))
            {
                loadPathAttempted = true;
                T direct = Resources.Load<T>(loadPath);
                if (direct != null)
                {
                    TryAddCandidate(candidates, direct);
#if UNITY_EDITOR
                    WarnDuplicateSingletonAssets(type, entry);
#endif
                    return 0 < candidates.Count;
                }
            }

            string folder = entry.resourcesPath;
            if (!string.IsNullOrWhiteSpace(folder))
            {
                T[] scoped = Resources.LoadAll<T>(folder);
                if (scoped is { Length: > 0 })
                {
                    foreach (T candidate in scoped)
                    {
                        TryAddCandidate(candidates, candidate);
                    }

                    if (0 < candidates.Count)
                    {
                        return true;
                    }
                }
                else
                {
                    WarnMetadataFolderEmpty(type, folder);
                }
            }

            if (loadPathAttempted)
            {
                WarnMetadataLoadFailure(type, loadPath);
            }

            return false;
        }

        private static void TryAddCandidate(List<T> candidates, T candidate)
        {
            if (candidate == null || candidates == null)
            {
                return;
            }

            foreach (T existing in candidates)
            {
                if (existing == candidate)
                {
                    return;
                }
            }

            candidates.Add(candidate);
        }

        private static T LoadFromResourcesPath(string resourcesPath, string typeName)
        {
            string loadPath = BuildLoadPath(resourcesPath, typeName);
            return string.IsNullOrWhiteSpace(loadPath) ? null : Resources.Load<T>(loadPath);
        }

        /// <summary>
        /// Releases derived caches before the singleton reference is cleared.
        /// </summary>
        /// <remarks>
        /// Runs on the main thread with the old live instance still available through <see cref="Instance"/>.
        /// Nested clears of the same type are ignored. A destroyed instance cannot reload until clearing finishes.
        /// Exceptions are logged and the cache reset still completes.
        /// This callback does not destroy the asset and is separate from Unity's <c>OnDisable()</c> message.
        /// </remarks>
        protected virtual void OnInstanceCleared() { }

#if UNITY_EDITOR
        private static void AddEditorCandidates(Type type, string resourcesPath, List<T> candidates)
        {
            string typeName = type.Name;
            List<string> candidatePaths = new();
            if (!string.IsNullOrWhiteSpace(resourcesPath))
            {
                candidatePaths.Add($"Assets/Resources/{resourcesPath}/{typeName}.asset");
            }
            candidatePaths.Add($"Assets/Resources/{typeName}.asset");

            foreach (string candidate in candidatePaths)
            {
                T atPath = AssetDatabase.LoadAssetAtPath<T>(candidate);
                if (atPath != null)
                {
                    TryAddCandidate(candidates, atPath);
                    return;
                }

                string guid = AssetDatabase.AssetPathToGUID(candidate);
                if (string.IsNullOrWhiteSpace(guid))
                {
                    continue;
                }

                UnityEngine.Object[] allAtPath = AssetDatabase.LoadAllAssetsAtPath(candidate);
                if (allAtPath is { Length: > 0 })
                {
                    foreach (UnityEngine.Object obj in allAtPath)
                    {
                        if (obj == null || !type.IsInstanceOfType(obj))
                        {
                            continue;
                        }

                        TryAddCandidate(candidates, (T)obj);
                        return;
                    }
                }
            }
        }
#endif

        /// <summary>
        /// Gets a value indicating whether the lazy instance has been created and is non‑null.
        /// </summary>
        public static bool HasInstance
        {
            get
            {
                // Read the Lazy once so replacement cannot trigger an unexpected Resources load past the main-thread guard.
                Lazy<T> lazy = _lazyInstance;
                return lazy.IsValueCreated && lazy.Value != null;
            }
        }

        /// <summary>
        /// Gets the global asset, preserving cached reads while refusing blocked or invalidated loads.
        /// </summary>
        /// <remarks>
        /// Live cached assets remain readable during clearing and shutdown. Uncached reads return null
        /// until clearing ends and after shutdown begins. Reading the same singleton from a load callback
        /// returns null until the original load finishes. A reset or loss of all candidates also returns null.
        /// </remarks>
        /// <example>
        /// <code>
        /// [ScriptableSingletonPath("Settings/Audio")]
        /// public sealed class AudioSettings : ScriptableObjectSingleton&lt;AudioSettings&gt;
        /// {
        ///     public float musicVolume = 0.8f;
        /// }
        ///
        /// // Access anywhere
        /// float volume = AudioSettings.Instance.musicVolume;
        /// </code>
        /// </example>
        public static T Instance
        {
            get
            {
                Lazy<T> cachedLazy = _lazyInstance;
                if (cachedLazy.IsValueCreated)
                {
                    T cached = cachedLazy.Value;
                    if (cached != null)
                    {
                        return cached;
                    }

                    // Reload destroyed assets, but retain managed-null misses to avoid searching Resources on every access.
                    if (ReferenceEquals(cached, null))
                    {
                        return null;
                    }

                    // Only the main thread may reload; background readers retain their previous reference until it repairs the cache.
                    if (!UnityMainThreadGuard.IsMainThread)
                    {
                        return cached;
                    }
                }

                UnityMainThreadGuard.EnsureMainThread();

                bool wasLoadingInstance = _isLoadingInstance;
                if (
                    wasLoadingInstance
                    || _isClearingInstance
                    || ScriptableObjectSingletonRegistry.IsClearingInstances
                )
                {
                    return null;
                }

                if (cachedLazy.IsValueCreated && ReferenceEquals(cachedLazy, _lazyInstance))
                {
                    _lazyInstance = CreateLazy();
                    _metadataAsset = null;
                    _metadataLoadAttempted = false;
                }

                if (RuntimeSingletonRegistry.IsApplicationQuitting)
                {
                    return null;
                }

                Lazy<T> loading = _lazyInstance;
                // A recursive read would make Lazy cache the callback failure.
                _isLoadingInstance = true;
                try
                {
                    T loaded = loading.Value;
                    return ReferenceEquals(loading, _lazyInstance) && loaded != null
                        ? loaded
                        : null;
                }
                finally
                {
                    _isLoadingInstance = wasLoadingInstance;
                }
            }
        }

        private static void AddRuntimeDiscoveredCandidates(Type type, List<T> candidates)
        {
            T[] found = Resources.FindObjectsOfTypeAll<T>();
            if (found is not { Length: > 0 })
            {
                return;
            }

            foreach (T candidate in found)
            {
                if (candidate == null || !type.IsInstanceOfType(candidate))
                {
                    continue;
                }

                TryAddCandidate(candidates, candidate);
            }
        }

        private static void AddGlobalResourcesCandidates(Type type, List<T> candidates)
        {
            T[] all = Resources.LoadAll<T>(string.Empty);
            if (all is not { Length: > 0 })
            {
                return;
            }

            foreach (T candidate in all)
            {
                if (candidate == null || !type.IsInstanceOfType(candidate))
                {
                    continue;
                }

                TryAddCandidate(candidates, candidate);
            }
        }

        private static T ResolveCandidates(Type type, List<T> candidates)
        {
            if (candidates == null || candidates.Count == 0)
            {
                WarnNoInstancesFound(type);
                return null;
            }

            T first = candidates[0];
            if (candidates.Count == 1)
            {
                return first;
            }

            Debug.LogWarning(
                $"Found multiple ScriptableSingletons of type {type.Name}, defaulting to first by name."
            );
            candidates.RemoveAll(static candidate => candidate == null);
            if (candidates.Count == 0)
            {
                // A destroyed wrapper lets the next main-thread lookup retry instead of caching a miss.
                return first;
            }

            candidates.Sort(UnityObjectNameComparer<T>.Instance);
            return candidates[0];
        }

        private static bool TryGetMetadataEntry(
            Type type,
            out ScriptableObjectSingletonMetadata.Entry entry
        )
        {
            ScriptableObjectSingletonMetadata metadata = _metadataAsset;
            if (metadata == null && !_metadataLoadAttempted)
            {
                _metadataLoadAttempted = true;
                metadata = Resources.Load<ScriptableObjectSingletonMetadata>(
                    ScriptableObjectSingletonMetadata.ResourcePath
                );
                _metadataAsset = metadata;
            }

            if (metadata == null)
            {
                entry = default;
                return false;
            }

            return metadata.TryGetEntry(type, out entry);
        }

        private static void WarnMetadataMissing(Type type)
        {
#if UNITY_EDITOR
            // Suppress warning during early initialization before singleton creator has run
            if (!ScriptableObjectSingletonInitState.InitialEnsureCompleted)
            {
                return;
            }
#endif
            string message =
                $"ScriptableObjectSingleton metadata entry not found for {type.FullName}. Falling back to heuristic Resources search.";
            LogMetadataWarning(message, ref _metadataMissingWarningLogged);
        }

        private static void WarnMetadataLoadFailure(Type type, string path)
        {
#if UNITY_EDITOR
            // Suppress warning during early initialization - asset may not be created yet
            if (!ScriptableObjectSingletonInitState.InitialEnsureCompleted)
            {
                return;
            }
#endif
            string message =
                $"ScriptableObjectSingleton metadata entry for {type.FullName} points to '{path}', but the asset could not be loaded.";
            LogMetadataWarning(message, ref _metadataLoadFailureWarningLogged);
        }

        private static void WarnMetadataFolderEmpty(Type type, string folder)
        {
#if UNITY_EDITOR || WALLSTOP_DEVELOPMENT_BUILD
            if (string.IsNullOrWhiteSpace(folder))
            {
                return;
            }

#if UNITY_EDITOR
            // Suppress warning during early initialization - asset may not be created yet
            if (!ScriptableObjectSingletonInitState.InitialEnsureCompleted)
            {
                return;
            }
#endif

            string key = $"{type.FullName}|{folder}";
            lock (_metadataFolderWarnings)
            {
                if (!_metadataFolderWarnings.Add(key))
                {
                    return;
                }
            }

            Debug.LogWarning(
                $"ScriptableObjectSingleton metadata entry for {type.FullName} points to folder '{folder}', but no assets were found there. Falling back to heuristic search."
            );
#else
            _ = type;
            _ = folder;
#endif
        }

        private static void WarnNoInstancesFound(Type type)
        {
#if UNITY_EDITOR || WALLSTOP_DEVELOPMENT_BUILD
#if UNITY_EDITOR
            // Suppress warning during early initialization - asset may not be created yet
            if (!ScriptableObjectSingletonInitState.InitialEnsureCompleted)
            {
                return;
            }
#endif

            string key = type.FullName ?? type.Name;
            lock (_missingInstanceWarnings)
            {
                if (!_missingInstanceWarnings.Add(key))
                {
                    return;
                }
            }

            Debug.LogWarning(
                $"ScriptableObjectSingleton could not locate any asset for {type.FullName}. Returning null."
            );
#else
            _ = type;
#endif
        }

        private static void LogMetadataWarning(string message, ref bool flag)
        {
#if UNITY_EDITOR || WALLSTOP_DEVELOPMENT_BUILD
            if (!flag)
            {
                flag = true;
                Debug.LogWarning(message);
            }
#else
            flag = true;
            _ = message;
#endif
        }

#if UNITY_EDITOR
        private static void WarnDuplicateSingletonAssets(
            Type type,
            ScriptableObjectSingletonMetadata.Entry entry
        )
        {
            if (_duplicateMetadataWarningLogged)
            {
                return;
            }

            string folder = entry.resourcesPath;
            string loadPath = entry.resourcesLoadPath;
            if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(loadPath))
            {
                return;
            }

            string assetFolder = $"Assets/Resources/{folder}".SanitizePath().TrimEnd('/');
            if (!AssetDatabase.IsValidFolder(assetFolder))
            {
                return;
            }

            string canonicalAssetPath = BuildCanonicalAssetPath(loadPath);
            string[] guids = AssetDatabase.FindAssets("t:" + type.Name, new[] { assetFolder });
            if (guids == null || guids.Length <= 1)
            {
                return;
            }

            List<string> duplicates = new();
            foreach (string guid in guids)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (
                    string.IsNullOrWhiteSpace(assetPath)
                    || string.Equals(
                        assetPath,
                        canonicalAssetPath,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    continue;
                }

                UnityEngine.Object candidate = AssetDatabase.LoadAssetAtPath(assetPath, type);
                if (candidate != null)
                {
                    duplicates.Add(assetPath);
                }
            }

            if (duplicates.Count == 0)
            {
                return;
            }

            _duplicateMetadataWarningLogged = true;
            string canonicalLabel = string.IsNullOrWhiteSpace(canonicalAssetPath)
                ? loadPath
                : canonicalAssetPath;
            Debug.LogWarning(
                $"ScriptableObjectSingleton detected duplicate assets for {type.FullName} under '{assetFolder}'. Using '{canonicalLabel}'. Remove extra copies or add [AllowDuplicateCleanup] attribute for automatic cleanup:{Environment.NewLine} - {string.Join(Environment.NewLine + " - ", duplicates)}"
            );
        }
#endif
    }
}
