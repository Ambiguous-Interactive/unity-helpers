// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
    using WallstopStudios.UnityHelpers.Core.Extension;
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Editor.Validation.Continuous;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;

    /// <summary>
    /// Reports sprite reference matches and changed assets.
    /// </summary>
    public sealed class SpriteReferenceReplacementResult
    {
        /// <summary>Gets the number of assets changed or that would change.</summary>
        public int ModifiedAssets { get; internal set; }

        /// <summary>Gets the number of sprite references found.</summary>
        public int MatchedReferences { get; internal set; }

        /// <summary>Gets whether a progress callback canceled the scan.</summary>
        public bool Canceled { get; internal set; }

        /// <summary>Gets errors encountered while scanning or saving.</summary>
        public IReadOnlyList<string> Errors => _errors;

        private readonly List<string> _errors = new();

        internal void AddError(string error)
        {
            _errors.Add(error);
        }
    }

    /// <summary>
    /// Previews or replaces sprite references in explicit project assets.
    /// </summary>
    public static class SpriteSheetReferenceReplacementAPI
    {
        private const string UndoName = "Replace sprite references";

        private static readonly string[] CandidateExtensions =
        {
            ".prefab",
            ".asset",
            ".mat",
            ".anim",
            ".overrideController",
        };

        /// <summary>
        /// Scans explicit asset paths and optionally replaces mapped sprite references.
        /// </summary>
        /// <remarks>
        /// Every serialized reference counts, including those in lists, nested types, animation clip
        /// keyframes and animation event parameters. A sprite that a prefab variant or nested prefab
        /// inherits is changed only in the prefab that sets it. Scenes are skipped.
        /// </remarks>
        public static SpriteReferenceReplacementResult Run(
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            IReadOnlyList<string> assetPaths,
            bool applyChanges = false,
            Func<int, int, bool> cancelRequested = null
        )
        {
            SpriteReferenceReplacementResult result = new();
            if (replacements == null || assetPaths == null)
            {
                result.AddError("Sprite mappings and asset paths are required.");
                return result;
            }

            foreach (
                KeyValuePair<
                    Sprite,
                    Sprite
                > pair in replacements.AsValueDictionaryEnumerableRequired()
            )
            {
                if (
                    pair.Key == null
                    || pair.Value == null
                    || string.IsNullOrWhiteSpace(AssetDatabase.GetAssetPath(pair.Key))
                    || string.IsNullOrWhiteSpace(AssetDatabase.GetAssetPath(pair.Value))
                )
                {
                    result.AddError(
                        "Sprite mappings must contain persistent source and replacement assets."
                    );
                    return result;
                }
            }

            if (replacements.Count == 0 || assetPaths.Count == 0)
            {
                return result;
            }

            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<int, Object>> changedObjects = new();
            AssetDatabaseBatchScope batch = default;
            bool batchStarted = false;
            try
            {
                if (applyChanges)
                {
                    batch = AssetDatabaseBatchHelper.BeginBatch(refreshOnDispose: false);
                    batchStarted = true;
                }

                for (int i = 0; i < assetPaths.Count; ++i)
                {
                    if (cancelRequested != null)
                    {
                        try
                        {
                            if (cancelRequested(i, assetPaths.Count))
                            {
                                result.Canceled = true;
                                break;
                            }
                        }
                        catch (Exception error)
                        {
                            result.AddError($"Progress callback failed: {error.Message}");
                            break;
                        }
                    }

                    string path = assetPaths[i];
                    if (!IsCandidate(path) || !seen.Add(path))
                    {
                        continue;
                    }

                    try
                    {
                        if (ProcessAsset(path, replacements, applyChanges, result, changedObjects))
                        {
                            ++result.ModifiedAssets;
                        }
                    }
                    catch (Exception error)
                    {
                        result.AddError($"Failed to scan '{path}': {error.Message}");
                    }
                }
            }
            catch (Exception error)
            {
                result.AddError($"Failed to start or finish asset batch: {error.Message}");
            }
            finally
            {
                if (batchStarted)
                {
                    batch.Dispose();
                }
            }

            /*
                Saving a prefab imports it again and reloads the prefabs built on it, which can drop
                their unsaved edits. Those have more dependencies, so they are saved first.
            */
            changedObjects.Sort(static (left, right) => right.Key.CompareTo(left.Key));
            foreach ((_, Object changedObject) in changedObjects)
            {
                if (!ScopedAssetSave.TrySave(changedObject, out string saveError))
                {
                    result.AddError($"Failed to save changed assets: {saveError}");
                }
            }

            return result;
        }

        private static bool IsCandidate(string path)
        {
            if (
                string.IsNullOrWhiteSpace(path)
                || !path.StartsWith("Assets/", StringComparison.Ordinal)
            )
            {
                return false;
            }

            foreach (string extension in CandidateExtensions)
            {
                if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /*
            Loading a prefab can also return Unity's hidden prefab instance records. Editing one of
            those may crash the editor, so only types that can own a sprite field are opened.
        */
        private static bool CanOwnSpriteReferences(Object target)
        {
            return target != null
                && target is not Transform
                && target is Component or ScriptableObject or AnimationClip;
        }

        private static bool ProcessAsset(
            string path,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            bool applyChanges,
            SpriteReferenceReplacementResult result,
            List<KeyValuePair<int, Object>> changedObjects
        )
        {
            int assetMatches = result.MatchedReferences;
            Component changedComponent = null;
            Object changedSubAsset = null;
            Object[] objects = AssetDatabase.LoadAllAssetsAtPath(path);
            foreach (Object target in objects)
            {
                if (!CanOwnSpriteReferences(target))
                {
                    continue;
                }

                int targetMatches = result.MatchedReferences;
                try
                {
                    if (target is AnimationClip clip)
                    {
                        ProcessClip(clip, replacements, applyChanges, result);
                    }
                    else
                    {
                        ProcessProperties(target, replacements, applyChanges, result);
                    }
                }
                catch (Exception error)
                {
                    result.AddError(
                        $"Failed to inspect '{path}' object '{(target != null ? target.name : null)}': {error.Message}"
                    );
                }

                if (!applyChanges || result.MatchedReferences == targetMatches || target == null)
                {
                    continue;
                }

                EditorUtility.SetDirty(target);
                Undo.FlushUndoRecordObjects();
                if (target is not Component component)
                {
                    changedSubAsset = target;
                }
                else if (changedComponent == null || IsInherited(component))
                {
                    changedComponent = component;
                }
            }

            if (result.MatchedReferences == assetMatches)
            {
                return false;
            }

            if (applyChanges)
            {
                // One save writes the whole file.
                string[] dependencies = AssetDatabase.GetDependencies(path, recursive: true);
                foreach (Object changed in new[] { changedComponent, changedSubAsset })
                {
                    if (changed != null)
                    {
                        changedObjects.Add(new(dependencies.Length, changed));
                    }
                }
            }

            return true;
        }

        private static bool IsInherited(Object target)
        {
            return target is Component
                && PrefabUtility.GetCorrespondingObjectFromSource(target) != null;
        }

        private static void ThrowIfLocked(Object target)
        {
            if ((target.hideFlags & HideFlags.NotEditable) != 0)
            {
                throw new InvalidOperationException("The object is marked as not editable.");
            }
        }

        // Writing a clip through SerializedObject changes a derived table and keeps the old keyframes.
        private static void ProcessClip(
            AnimationClip clip,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            bool applyChanges,
            SpriteReferenceReplacementResult result
        )
        {
            bool undoRegistered = false;
            foreach (
                EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(clip)
            )
            {
                ObjectReferenceKeyframe[] keyframes = AnimationUtility.GetObjectReferenceCurve(
                    clip,
                    binding
                );
                int curveMatches = 0;
                int keyframeCount = keyframes.Length;
                for (int i = 0; i < keyframeCount; ++i)
                {
                    if (TryGetReplacement(keyframes[i].value, replacements, out Sprite replacement))
                    {
                        ++curveMatches;
                        keyframes[i].value = replacement;
                    }
                }

                if (BeginClipChange(clip, curveMatches, applyChanges, result, ref undoRegistered))
                {
                    AnimationUtility.SetObjectReferenceCurve(clip, binding, keyframes);
                }
            }

            AnimationEvent[] events = AnimationUtility.GetAnimationEvents(clip);
            int eventMatches = 0;
            foreach (AnimationEvent animationEvent in events)
            {
                if (
                    TryGetReplacement(
                        animationEvent.objectReferenceParameter,
                        replacements,
                        out Sprite replacement
                    )
                )
                {
                    ++eventMatches;
                    animationEvent.objectReferenceParameter = replacement;
                }
            }

            if (BeginClipChange(clip, eventMatches, applyChanges, result, ref undoRegistered))
            {
                AnimationUtility.SetAnimationEvents(clip, events);
            }
        }

        // Counts before the write, so a clip is still saved when a later write to it throws.
        private static bool BeginClipChange(
            AnimationClip clip,
            int matches,
            bool applyChanges,
            SpriteReferenceReplacementResult result,
            ref bool undoRegistered
        )
        {
            if (matches == 0)
            {
                return false;
            }

            ThrowIfLocked(clip);
            result.MatchedReferences += matches;
            if (applyChanges && !undoRegistered)
            {
                Undo.RegisterCompleteObjectUndo(clip, UndoName);
                undoRegistered = true;
            }

            return applyChanges;
        }

        private static void ProcessProperties(
            Object target,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            bool applyChanges,
            SpriteReferenceReplacementResult result
        )
        {
            using SerializedObject serialized = new(target);
            using PooledResource<List<KeyValuePair<string, Sprite>>> matchLease = Buffers<
                KeyValuePair<string, Sprite>
            >.List.Get(out List<KeyValuePair<string, Sprite>> matches);
            FindMatches(serialized, IsInherited(target), replacements, matches);
            if (matches.Count == 0)
            {
                return;
            }

            ThrowIfLocked(target);
            if (applyChanges)
            {
                foreach ((string propertyPath, Sprite replacement) in matches)
                {
                    using SerializedProperty property = serialized.FindProperty(propertyPath);
                    if (property == null)
                    {
                        throw new InvalidOperationException(
                            $"Unity could not find property '{propertyPath}' again."
                        );
                    }

                    property.objectReferenceValue = replacement;
                }

                if (!serialized.ApplyModifiedProperties())
                {
                    throw new InvalidOperationException("Unity did not apply the new sprites.");
                }

                Undo.SetCurrentGroupName(UndoName);
            }

            result.MatchedReferences += matches.Count;
        }

        private static void FindMatches(
            SerializedObject serialized,
            bool inherited,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            List<KeyValuePair<string, Sprite>> matches
        )
        {
            using PooledResource<HashSet<long>> visitedLease = Buffers<long>.HashSet.Get(
                out HashSet<long> visitedReferences
            );
            using SerializedProperty property = serialized.GetIterator();
            bool enterChildren = true;
            while (property.Next(enterChildren))
            {
                enterChildren = ShouldEnter(property, visitedReferences);
                if (
                    property.propertyType == SerializedPropertyType.ObjectReference
                    && !IsUnityLink(property)
                    && TryGetReplacement(
                        property.objectReferenceValue,
                        replacements,
                        out Sprite replacement
                    )
                    // The prefab that sets an inherited sprite gets the edit instead.
                    && (!inherited || property.prefabOverride)
                )
                {
                    matches.Add(
                        new KeyValuePair<string, Sprite>(property.propertyPath, replacement)
                    );
                }
            }
        }

        private static bool IsUnityLink(SerializedProperty property)
        {
            return property.depth == 0
                && property.name
                    is "m_CorrespondingSourceObject"
                        or "m_PrefabInstance"
                        or "m_PrefabAsset"
                        or "m_GameObject"
                        or "m_Script";
        }

        private static bool ShouldEnter(
            SerializedProperty property,
            HashSet<long> visitedReferences
        )
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Generic:
                    return !property.isArray
                        || (0 < property.arraySize && ElementsMayHoldReferences(property));
                case SerializedPropertyType.ExposedReference:
                    return true;
                case SerializedPropertyType.ManagedReference:
                    // Managed references can form a cycle, so each instance is entered once.
                    long referenceId = ValidationManagedReferences.GetId(property);
                    return 0 <= referenceId && visitedReferences.Add(referenceId);
                default:
                    return false;
            }
        }

        // Skips large number arrays. Elements share one layout, except for nested arrays.
        private static bool ElementsMayHoldReferences(SerializedProperty array)
        {
            using SerializedProperty element = array.GetArrayElementAtIndex(0);
            if (element == null)
            {
                return true;
            }

            int elementDepth = element.depth;
            bool enterChildren;
            do
            {
                enterChildren = element.propertyType == SerializedPropertyType.Generic;
                if (
                    enterChildren && element.isArray
                    || element.propertyType
                        is SerializedPropertyType.ObjectReference
                            or SerializedPropertyType.ExposedReference
                            or SerializedPropertyType.ManagedReference
                )
                {
                    return true;
                }
            } while (element.Next(enterChildren) && elementDepth < element.depth);

            return false;
        }

        private static bool TryGetReplacement(
            Object value,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            out Sprite replacement
        )
        {
            Sprite source = value as Sprite;
            if (
                source != null
                && replacements.TryGetValue(source, out replacement)
                && replacement != source
            )
            {
                return true;
            }

            replacement = null;
            return false;
        }
    }
#endif
}
