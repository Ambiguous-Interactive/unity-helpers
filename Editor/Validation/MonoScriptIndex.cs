// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using UnityEditor;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>
    /// Resolves a type to the <c>MonoScript</c> that gives it a door into an asset, and back again.
    /// </summary>
    /// <remarks>
    /// The forward lookup is name-narrowed first, then falls through to a full index rather than to
    /// <c>null</c> -- a resolver that silently answers "no such type" makes every "except its own
    /// file" exclusion match nothing. A lookup that is not cached needs the asset database, which only
    /// answers on Unity's main thread. Elsewhere a lookup returns <c>false</c> and caches nothing. See
    /// <see href="https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/docs/features/editor-tools/authored-asset-validation.md">Authored Asset Validation</see>.
    /// </remarks>
    public static class MonoScriptIndex
    {
        private const string EveryScript = "t:MonoScript";

        // Other threads may read cached results while the main thread fills or clears them.
        internal static readonly ConcurrentDictionary<Type, string> TypeToGuid = new();
        private static readonly ConcurrentDictionary<string, Type> GuidToType = new();
        private static volatile bool _fullIndexBuilt;

        /// <summary>
        /// Finds the guid of the <c>MonoScript</c> that binds <paramref name="type"/>.
        /// </summary>
        /// <param name="type">The type to resolve.</param>
        /// <param name="guid">Receives the script's guid.</param>
        /// <returns><c>false</c> when no script asset binds the type.</returns>
        public static bool TryGetScriptGuid(Type type, out string guid)
        {
            if (type == null)
            {
                guid = null;
                return false;
            }

            if (TypeToGuid.TryGetValue(type, out string cached))
            {
                guid = cached;
                return cached != null;
            }

            string resolved;
            try
            {
                resolved = FindScriptGuid(type);
            }
            catch (Exception)
            {
                guid = null;
                return false;
            }

            Remember(TypeToGuid, type, resolved);
            guid = resolved;
            return resolved != null;
        }

        /// <summary>Resolves a known set of types with one search of the given folders.</summary>
        /// <param name="types">The types to resolve. A repeated type is resolved once.</param>
        /// <param name="searchFolders">Project-relative folders to search first. A null or empty list searches the whole project.</param>
        /// <param name="guids">Cleared, then receives the script guid of each type that has a script.</param>
        /// <returns><c>false</c> when an argument is null, or when any type is null, has no script or cannot be looked up.</returns>
        /// <remarks>
        /// Loads only the scripts whose file name matches a requested type, and checks the class of each.
        /// A type that this does not find, such as one outside the folders, is resolved by
        /// <see cref="TryGetScriptGuid"/>. Every result stays cached until <see cref="ClearCaches"/>, so a
        /// repeated call does not query the asset database.
        /// </remarks>
        public static bool TryGetScriptGuids(
            IReadOnlyCollection<Type> types,
            IReadOnlyList<string> searchFolders,
            Dictionary<Type, string> guids
        )
        {
            if (guids == null)
            {
                return false;
            }

            if (types == null)
            {
                guids.Clear();
                return false;
            }

            // The caller may pass the keys of the dictionary that is about to be cleared.
            List<Type> requested = new(types);
            guids.Clear();
            try
            {
                CacheScriptsNamedAfter(requested, searchFolders);
            }
            catch (Exception)
            {
                // Each type below still reports its own cached or failed lookup.
            }

            bool complete = true;
            foreach (Type type in requested)
            {
                if (TryGetScriptGuid(type, out string guid))
                {
                    guids[type] = guid;
                }
                else
                {
                    complete = false;
                }
            }

            return complete;
        }

        /// <summary>
        /// Finds the asset path of the <c>MonoScript</c> that binds <paramref name="type"/>.
        /// </summary>
        /// <param name="type">The type to resolve.</param>
        /// <param name="assetPath">Receives the script's asset path.</param>
        /// <returns><c>false</c> when no script asset binds the type.</returns>
        public static bool TryGetScriptPath(Type type, out string assetPath)
        {
            if (!TryGetScriptGuid(type, out string guid))
            {
                assetPath = null;
                return false;
            }

            string path;
            try
            {
                path = AssetDatabase.GUIDToAssetPath(guid);
            }
            catch (Exception)
            {
                assetPath = null;
                return false;
            }

            assetPath = path;
            return !string.IsNullOrWhiteSpace(path);
        }

        /// <summary>
        /// Finds the type a document's <c>m_Script</c> guid names.
        /// </summary>
        /// <param name="guid">The guid to resolve.</param>
        /// <param name="type">Receives the bound type.</param>
        /// <returns><c>false</c> when the guid resolves to no script, or to a script binding nothing.</returns>
        public static bool TryGetScriptType(string guid, out Type type)
        {
            if (string.IsNullOrWhiteSpace(guid))
            {
                type = null;
                return false;
            }

            if (GuidToType.TryGetValue(guid, out Type cached))
            {
                type = cached;
                return cached != null;
            }

            Type resolved;
            try
            {
                resolved = LoadScriptType(guid);
            }
            catch (Exception)
            {
                type = null;
                return false;
            }

            Remember(GuidToType, guid, resolved);
            type = resolved;
            return resolved != null;
        }

        /// <summary>
        /// Forgets everything resolved so far, so a scan after a script change sees the new state.
        /// </summary>
        public static void ClearCaches()
        {
            TypeToGuid.Clear();
            GuidToType.Clear();
            _fullIndexBuilt = false;
        }

        internal static void BuildFullIndex()
        {
            if (_fullIndexBuilt)
            {
                return;
            }

            string[] guids = AssetDatabase.FindAssets(EveryScript) ?? Array.Empty<string>();
            foreach (string guid in guids)
            {
                Type bound = BoundTypeOf(guid);
                if (bound == null)
                {
                    continue;
                }

                Remember(GuidToType, guid, bound);
                if (!TypeToGuid.TryGetValue(bound, out string existing) || existing == null)
                {
                    Remember(TypeToGuid, bound, guid);
                }
            }

            _fullIndexBuilt = true;
        }

        internal static void CacheScriptsNamedAfter(
            IReadOnlyCollection<Type> types,
            IReadOnlyList<string> searchFolders
        )
        {
            if (_fullIndexBuilt)
            {
                return;
            }

            HashSet<Type> pending = new();
            Dictionary<string, int> pendingNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (Type type in types.AsValueEnumerableRequired())
            {
                if (type == null || TypeToGuid.ContainsKey(type) || !pending.Add(type))
                {
                    continue;
                }

                string name = SearchNameOf(type);
                pendingNames[name] = pendingNames.TryGetValue(name, out int count) ? count + 1 : 1;
            }

            if (pending.Count == 0)
            {
                return;
            }

            string[] candidates = FindScriptsUnder(searchFolders);
            if (candidates == null)
            {
                return;
            }

            foreach (string guid in candidates)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string name = Path.GetFileNameWithoutExtension(path);
                if (
                    string.IsNullOrWhiteSpace(name)
                    || !pendingNames.TryGetValue(name, out int remaining)
                    || remaining <= 0
                )
                {
                    continue;
                }

                if (!GuidToType.TryGetValue(guid, out Type bound) || bound == null)
                {
                    bound = BoundTypeAt(path);
                    if (bound == null)
                    {
                        continue;
                    }
                    Remember(GuidToType, guid, bound);
                }

                if (!pending.Remove(bound))
                {
                    continue;
                }

                Remember(TypeToGuid, bound, guid);
                if (pending.Count == 0)
                {
                    return;
                }

                string boundName = SearchNameOf(bound);
                if (pendingNames.TryGetValue(boundName, out int count))
                {
                    pendingNames[boundName] = count - 1;
                }
            }
        }

        private static void Remember<TKey, TValue>(
            ConcurrentDictionary<TKey, TValue> cache,
            TKey key,
            TValue value
        )
        {
            // concurrent-overwrite: a script that was found replaces an earlier "not found".
            cache[key] = value;
        }

        private static string[] FindScriptsUnder(IReadOnlyList<string> searchFolders)
        {
            if (searchFolders == null || searchFolders.Count == 0)
            {
                return AssetDatabase.FindAssets(EveryScript);
            }

            List<string> existing = new(searchFolders.Count);
            foreach (string folder in searchFolders.AsValueEnumerableRequired())
            {
                if (string.IsNullOrWhiteSpace(folder))
                {
                    continue;
                }

                string normalized = folder.SanitizePath().TrimEnd('/');
                if (AssetDatabase.IsValidFolder(normalized))
                {
                    existing.Add(normalized);
                }
            }

            return existing.Count == 0
                ? Array.Empty<string>()
                : AssetDatabase.FindAssets(EveryScript, existing.ToArray());
        }

        private static string FindScriptGuid(Type type)
        {
            string narrowed = FindScriptGuidByName(type);
            if (narrowed != null)
            {
                return narrowed;
            }

            BuildFullIndex();
            return TypeToGuid.TryGetValue(type, out string indexed) ? indexed : null;
        }

        private static string FindScriptGuidByName(Type type)
        {
            string searchName = SearchNameOf(type);
            if (string.IsNullOrWhiteSpace(searchName))
            {
                return null;
            }

            string[] candidates = AssetDatabase.FindAssets($"{searchName} {EveryScript}");
            if (candidates == null)
            {
                return null;
            }

            foreach (string guid in candidates)
            {
                if (BoundTypeOf(guid) == type)
                {
                    return guid;
                }
            }

            return null;
        }

        private static Type LoadScriptType(string guid)
        {
            Type bound = BoundTypeOf(guid);
            if (bound != null)
            {
                return bound;
            }

            BuildFullIndex();
            return GuidToType.TryGetValue(guid, out Type indexed) ? indexed : null;
        }

        private static Type BoundTypeOf(string guid)
        {
            return BoundTypeAt(AssetDatabase.GUIDToAssetPath(guid));
        }

        private static Type BoundTypeAt(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            if (script == null)
            {
                return null;
            }

            return script.GetClass();
        }

        private static string SearchNameOf(Type type)
        {
            string name = type.Name;
            int arity = name.IndexOf('`');
            return arity <= 0 ? name : name.Substring(0, arity);
        }
    }
#endif
}
