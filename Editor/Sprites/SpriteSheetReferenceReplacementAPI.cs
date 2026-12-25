// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
    using WallstopStudios.UnityHelpers.Core.Extension;
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text.RegularExpressions;
    using UnityEditor;
    using UnityEditor.SceneManagement;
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

        /// <summary>Gets the number of scenes skipped. References in scenes are never changed.</summary>
        public int SkippedScenes { get; internal set; }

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
        private const string PrefabExtension = ".prefab";
        private const string SceneExtension = ".unity";

        private static readonly Regex SpriteReferencePattern = new(
            @"fileID: (-?\d+),\s+guid: ([0-9a-f]{32})",
            RegexOptions.CultureInvariant
        );

        private static readonly string[] CandidateExtensions =
        {
            PrefabExtension,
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
        /// inherits is changed only in the prefab that sets it, and reported when that prefab is not in
        /// <paramref name="assetPaths"/> or is outside the Assets folder. Scenes are counted and skipped.
        /// Prefabs with missing scripts or missing managed types, and clips with missing references,
        /// are reported and left unchanged, because a save could delete that data. A scanned text file
        /// that still refers to a replaced sprite, in data that Unity cannot load, is reported too.
        /// Changes start after the whole scan, so canceling it changes nothing.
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

            using PooledResource<HashSet<string>> candidatesLease = SetBuffers<string>
                .GetHashSetPool(StringComparer.OrdinalIgnoreCase)
                .Get(out HashSet<string> candidates);
            foreach (string path in assetPaths.AsValueEnumerableRequired())
            {
                if (IsCandidate(path))
                {
                    candidates.Add(path);
                }
            }

            using PooledResource<HashSet<string>> seenLease = SetBuffers<string>
                .GetHashSetPool(StringComparer.OrdinalIgnoreCase)
                .Get(out HashSet<string> seen);
            using PooledResource<
                Dictionary<(string guid, long localId), string>
            > replacedSpritesLease = DictionaryBuffer<
                (string guid, long localId),
                string
            >.Dictionary.Get(out Dictionary<(string guid, long localId), string> replacedSprites);
            FindReplacedSprites(replacements, replacedSprites);
            using PooledResource<List<string>> pendingLease = Buffers<string>.List.Get(
                out List<string> pending
            );
            bool stopped = false;
            for (int i = 0; i < assetPaths.Count; ++i)
            {
                if (cancelRequested != null)
                {
                    try
                    {
                        if (cancelRequested(i, assetPaths.Count))
                        {
                            result.Canceled = true;
                            stopped = true;
                            break;
                        }
                    }
                    catch (Exception error)
                    {
                        result.AddError($"Progress callback failed: {error.Message}");
                        stopped = true;
                        break;
                    }
                }

                string path = assetPaths[i];
                if (!IsProjectAsset(path) || !seen.Add(path))
                {
                    continue;
                }

                if (path.EndsWith(SceneExtension, StringComparison.OrdinalIgnoreCase))
                {
                    ++result.SkippedScenes;
                }

                if (!candidates.Contains(path))
                {
                    continue;
                }

                try
                {
                    ScanAsset(
                        path,
                        candidates,
                        replacements,
                        replacedSprites,
                        result,
                        applyChanges ? pending : null
                    );
                }
                catch (Exception error)
                {
                    result.AddError($"Failed to scan '{path}': {error.Message}");
                }
            }

            if (!stopped)
            {
                ApplyChanges(pending, replacements, replacedSprites, result);
            }

            return result;
        }

        private static void ApplyChanges(
            List<string> pending,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            Dictionary<(string guid, long localId), string> replacedSprites,
            SpriteReferenceReplacementResult result
        )
        {
            /*
                A prefab is edited and saved before the prefabs it is built on. Those are still
                unchanged then, so Unity cannot record an old inherited sprite as an override. The
                imports that follow a save only reload prefabs that are already saved.
            */
            using PooledResource<Dictionary<string, int>> depthsLease = DictionaryBuffer<
                string,
                int
            >
                .GetDictionaryPool(StringComparer.Ordinal)
                .Get(out Dictionary<string, int> depths);
            pending.Sort(
                (left, right) =>
                    GetPrefabDepth(right, depths).CompareTo(GetPrefabDepth(left, depths))
            );
            foreach (string path in pending)
            {
                int previousErrors = result.Errors.Count;
                int previousMatches = result.MatchedReferences;
                try
                {
                    Object[] objects = AssetDatabase.LoadAllAssetsAtPath(path);
                    if (objects.Length == 0)
                    {
                        result.AddError($"'{path}' was moved or deleted before its change.");
                        continue;
                    }

                    Object changed = ProcessObjects(path, objects, replacements, true, result);
                    if (previousMatches == result.MatchedReferences)
                    {
                        continue;
                    }

                    ++result.ModifiedAssets;
                    SaveChanges(path, changed, replacements, result);
                    if (previousErrors == result.Errors.Count)
                    {
                        ReportRemainingReference(path, replacedSprites, result);
                    }
                }
                catch (Exception error)
                {
                    result.AddError($"Failed to change '{path}': {error.Message}");
                }
            }
        }

        private static void SaveChanges(
            string path,
            Object changed,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            SpriteReferenceReplacementResult result
        )
        {
            if (changed != null && EditorUtility.IsDirty(changed))
            {
                if (!ScopedAssetSave.TrySave(changed, out string saveError))
                {
                    result.AddError($"Failed to save changed assets: {saveError}");
                }

                return;
            }

            // Another tool saved the edit already, or reloaded the file without it.
            SpriteReferenceReplacementResult scan = new();
            Object[] objects = AssetDatabase.LoadAllAssetsAtPath(path);
            ProcessObjects(path, objects, replacements, false, scan);
            if (0 < scan.MatchedReferences)
            {
                result.AddError(
                    $"Failed to save changed assets: '{path}' lost its changes before the save."
                );
            }
        }

        // Skips sprites that are also a replacement, because a changed file may refer to those.
        private static void FindReplacedSprites(
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            Dictionary<(string guid, long localId), string> replacedSprites
        )
        {
            using PooledResource<HashSet<Sprite>> targetsLease = Buffers<Sprite>.HashSet.Get(
                out HashSet<Sprite> targets
            );
            foreach ((_, Sprite target) in replacements.AsValueDictionaryEnumerableRequired())
            {
                targets.Add(target);
            }

            foreach ((Sprite source, _) in replacements.AsValueDictionaryEnumerableRequired())
            {
                if (
                    !targets.Contains(source)
                    && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                        source,
                        out string guid,
                        out long localId
                    )
                )
                {
                    replacedSprites[(guid, localId)] = source.name;
                }
            }
        }

        // Finds data that Unity cannot load, such as a missing script, in files saved as text.
        private static void ReportRemainingReference(
            string path,
            Dictionary<(string guid, long localId), string> replacedSprites,
            SpriteReferenceReplacementResult result
        )
        {
            if (!File.Exists(path))
            {
                return;
            }

            using StreamReader reader = File.OpenText(path);
            string firstLine = reader.ReadLine();
            if (firstLine == null || !firstLine.StartsWith("%YAML", StringComparison.Ordinal))
            {
                return;
            }

            Match match = SpriteReferencePattern.Match(reader.ReadToEnd());
            for (; match.Success; match = match.NextMatch())
            {
                if (
                    long.TryParse(
                        match.Groups[1].Value,
                        NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture,
                        out long localId
                    )
                    && replacedSprites.TryGetValue(
                        (match.Groups[2].Value, localId),
                        out string spriteName
                    )
                )
                {
                    result.AddError(
                        $"'{path}' still refers to the original sprite '{spriteName}'. Unity may not have loaded the data that holds it."
                    );
                    return;
                }
            }
        }

        // A variant or a prefab with nested prefabs is always deeper than every prefab it is built on.
        private static int GetPrefabDepth(string path, Dictionary<string, int> depths)
        {
            if (depths.TryGetValue(path, out int depth))
            {
                return depth;
            }

            depths[path] = 0;
            GameObject prefab = AssetDatabase.LoadMainAssetAtPath(path) as GameObject;
            if (prefab != null)
            {
                using PooledResource<List<Transform>> transformLease = Buffers<Transform>.List.Get(
                    out List<Transform> transforms
                );
                prefab.GetComponentsInChildren(true, transforms);
                foreach (Transform transform in transforms)
                {
                    Transform source = PrefabUtility.GetCorrespondingObjectFromSource(transform);
                    if (source != null)
                    {
                        string sourcePath = AssetDatabase.GetAssetPath(source);
                        depth = Math.Max(depth, 1 + GetPrefabDepth(sourcePath, depths));
                    }
                }
            }

            depths[path] = depth;
            return depth;
        }

        private static bool IsProjectAsset(string path)
        {
            return !string.IsNullOrWhiteSpace(path)
                && path.StartsWith("Assets/", StringComparison.Ordinal);
        }

        private static bool IsCandidate(string path)
        {
            if (!IsProjectAsset(path))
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

        // Counts the matches when pending is null, and otherwise leaves that to the later change.
        private static void ScanAsset(
            string path,
            HashSet<string> candidates,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            Dictionary<(string guid, long localId), string> replacedSprites,
            SpriteReferenceReplacementResult result,
            List<string> pending
        )
        {
            Object[] objects = AssetDatabase.LoadAllAssetsAtPath(path);
            using PooledResource<HashSet<string>> inheritedLease = Buffers<string>.HashSet.Get(
                out HashSet<string> inheritedFrom
            );

            int previousErrors = result.Errors.Count;
            SpriteReferenceReplacementResult scan = new();
            ProcessObjects(path, objects, replacements, false, scan, inheritedFrom);
            foreach (string source in inheritedFrom)
            {
                if (!candidates.Contains(source))
                {
                    result.AddError(
                        $"'{path}' inherits a mapped sprite from '{source}', which this run cannot change."
                    );
                }
            }

            string problem = 0 < scan.MatchedReferences ? FindPrefabProblem(path) : null;
            if (problem != null)
            {
                result.AddError($"Skipped '{path}': {problem}");
                return;
            }

            if (pending != null && 0 < scan.MatchedReferences)
            {
                pending.Add(path);
                return;
            }

            result.MatchedReferences += scan.MatchedReferences;
            foreach (string error in scan.Errors.AsValueEnumerableRequired())
            {
                result.AddError(error);
            }

            if (0 < scan.MatchedReferences)
            {
                ++result.ModifiedAssets;
            }
            else if (previousErrors == result.Errors.Count)
            {
                ReportRemainingReference(path, replacedSprites, result);
            }
        }

        // Unity's inspector refuses to save these prefabs, or warns that the save deletes data.
        private static string FindPrefabProblem(string path)
        {
            if (!path.EndsWith(PrefabExtension, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            GameObject prefab = AssetDatabase.LoadMainAssetAtPath(path) as GameObject;
            if (prefab == null)
            {
                return "Unity could not load the prefab.";
            }

            // Prefab Mode can miss the change, and its next save would bring the old sprite back.
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && string.Equals(stage.assetPath, path, StringComparison.Ordinal))
            {
                return "the prefab is open in Prefab Mode.";
            }

            if (ValidationManagedReferences.HasMissingTypes(prefab))
            {
                return "the prefab has missing [SerializeReference] types, and a save would delete their data.";
            }

            using PooledResource<List<Transform>> transformLease = Buffers<Transform>.List.Get(
                out List<Transform> transforms
            );
            prefab.GetComponentsInChildren(true, transforms);
            foreach (Transform transform in transforms)
            {
                GameObject child = transform.gameObject;
                if (0 < GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child))
                {
                    return $"the prefab has a missing script on '{child.name}'.";
                }
            }

            return null;
        }

        // Returns one changed object, because one save writes the whole file.
        private static Object ProcessObjects(
            string path,
            Object[] objects,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            bool applyChanges,
            SpriteReferenceReplacementResult result,
            HashSet<string> inheritedFrom = null
        )
        {
            Object changed = null;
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
                        ProcessProperties(
                            target,
                            replacements,
                            applyChanges,
                            result,
                            inheritedFrom
                        );
                    }
                }
                catch (Exception error)
                {
                    result.AddError(
                        $"Failed to inspect '{path}' object '{(target != null ? target.name : null)}': {error.Message}"
                    );
                }

                if (applyChanges && targetMatches < result.MatchedReferences && target != null)
                {
                    EditorUtility.SetDirty(target);
                    Undo.FlushUndoRecordObjects();
                    changed = target;
                }
            }

            return changed;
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
            bool started = false;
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

                if (BeginClipChange(clip, curveMatches, applyChanges, result, ref started))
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

            if (BeginClipChange(clip, eventMatches, applyChanges, result, ref started))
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
            ref bool started
        )
        {
            if (matches == 0)
            {
                return false;
            }

            if (!started)
            {
                ThrowIfLocked(clip);
                ThrowIfReferencesAreMissing(clip);
                if (applyChanges)
                {
                    Undo.RegisterCompleteObjectUndo(clip, UndoName);
                }

                started = true;
            }

            result.MatchedReferences += matches;
            return applyChanges;
        }

        // Curves and events are written back whole, which would turn a missing reference into None.
        private static void ThrowIfReferencesAreMissing(AnimationClip clip)
        {
            using SerializedObject serialized = new(clip);
            using SerializedProperty curves = serialized.FindProperty("m_PPtrCurves");
            using SerializedProperty events = serialized.FindProperty("m_Events");
            if (curves == null || events == null)
            {
                throw new InvalidOperationException("Unity did not expose the clip's keyframes.");
            }

            bool missing = HasMissingReference(events, "objectReferenceParameter");
            int curveCount = curves.arraySize;
            for (int i = 0; i < curveCount && !missing; ++i)
            {
                using SerializedProperty curve = curves.GetArrayElementAtIndex(i);
                using SerializedProperty keyframes = curve.FindPropertyRelative("curve");
                missing = HasMissingReference(keyframes, "value");
            }

            if (missing)
            {
                throw new InvalidOperationException(
                    "The clip has a missing reference that a save would delete. Fix or remove it first."
                );
            }
        }

        private static bool HasMissingReference(SerializedProperty array, string referenceName)
        {
            int count = array.arraySize;
            for (int i = 0; i < count; ++i)
            {
                using SerializedProperty element = array.GetArrayElementAtIndex(i);
                using SerializedProperty reference = element.FindPropertyRelative(referenceName);
                if (
                    reference.objectReferenceValue == null
#if UNITY_6000_4_OR_NEWER
                    && EntityId.ToULong(reference.objectReferenceEntityIdValue) != 0
#else
                    && reference.objectReferenceInstanceIDValue != 0
#endif
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static void ProcessProperties(
            Object target,
            IReadOnlyDictionary<Sprite, Sprite> replacements,
            bool applyChanges,
            SpriteReferenceReplacementResult result,
            HashSet<string> inheritedFrom
        )
        {
            using SerializedObject serialized = new(target);
            using PooledResource<List<KeyValuePair<string, Sprite>>> matchLease = Buffers<
                KeyValuePair<string, Sprite>
            >.List.Get(out List<KeyValuePair<string, Sprite>> matches);
            FindMatches(serialized, IsInherited(target), replacements, matches, inheritedFrom);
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
            List<KeyValuePair<string, Sprite>> matches,
            HashSet<string> inheritedFrom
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
                    property.propertyType != SerializedPropertyType.ObjectReference
                    || IsUnityLink(property)
                    || !TryGetReplacement(
                        property.objectReferenceValue,
                        replacements,
                        out Sprite replacement
                    )
                )
                {
                    continue;
                }

                string propertyPath = property.propertyPath;
                Object target = serialized.targetObject;
                Object owner =
                    inherited && !property.prefabOverride
                        ? FindOwner(target, propertyPath)
                        : target;
                if (owner == target)
                {
                    matches.Add(new KeyValuePair<string, Sprite>(propertyPath, replacement));
                }
                else
                {
                    // The prefab that sets the sprite gets the edit instead.
                    inheritedFrom?.Add(AssetDatabase.GetAssetPath(owner));
                }
            }
        }

        // Returns the object that sets the value. A source that lacks the property cannot be it.
        private static Object FindOwner(Object target, string propertyPath)
        {
            Object owner = target;
            Object source = PrefabUtility.GetCorrespondingObjectFromSource(owner);
            while (source != null)
            {
                using SerializedObject serialized = new(source);
                using SerializedProperty property = serialized.FindProperty(propertyPath);
                if (property == null)
                {
                    break;
                }

                owner = source;
                source = property.prefabOverride
                    ? null
                    : PrefabUtility.GetCorrespondingObjectFromSource(owner);
            }

            return owner;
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
