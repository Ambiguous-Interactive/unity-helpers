// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;

    internal static class AnimationClipContentComparer
    {
        private const float ContentEqualityTolerance = 0f;

        /// <summary>
        /// Compares two loaded clips, including their curves, events, settings, and referenced assets,
        /// without changing either clip.
        /// </summary>
        /// <param name="sourceClip">The source animation clip (may be null).</param>
        /// <param name="destClip">The destination animation clip (may be null).</param>
        /// <returns>True if the animation clips have identical content, false otherwise.</returns>
        internal static bool AreAnimationClipsContentEqual(
            AnimationClip sourceClip,
            AnimationClip destClip
        )
        {
            if (sourceClip == null || destClip == null)
            {
                return false;
            }

            if (!sourceClip.frameRate.Approximately(destClip.frameRate, ContentEqualityTolerance))
            {
                return false;
            }
            if (!sourceClip.length.Approximately(destClip.length, ContentEqualityTolerance))
            {
                return false;
            }
            if (sourceClip.wrapMode != destClip.wrapMode)
            {
                return false;
            }
            if (sourceClip.isLooping != destClip.isLooping)
            {
                return false;
            }
            if (sourceClip.legacy != destClip.legacy)
            {
                return false;
            }

            AnimationClipSettings sourceSettings = AnimationUtility.GetAnimationClipSettings(
                sourceClip
            );
            AnimationClipSettings destSettings = AnimationUtility.GetAnimationClipSettings(
                destClip
            );
            if (!AreAnimationClipSettingsEqual(sourceClip, destClip, sourceSettings, destSettings))
            {
                return false;
            }

            AnimationEvent[] sourceEvents = AnimationUtility.GetAnimationEvents(sourceClip);
            AnimationEvent[] destEvents = AnimationUtility.GetAnimationEvents(destClip);
            if (!AreAnimationEventsEqual(sourceClip, destClip, sourceEvents, destEvents))
            {
                return false;
            }

            EditorCurveBinding[] sourceFloatBindings = AnimationUtility.GetCurveBindings(
                sourceClip
            );
            EditorCurveBinding[] destFloatBindings = AnimationUtility.GetCurveBindings(destClip);
            if (
                !AreCurveBindingsEqual(sourceClip, destClip, sourceFloatBindings, destFloatBindings)
            )
            {
                return false;
            }

            EditorCurveBinding[] sourceObjBindings =
                AnimationUtility.GetObjectReferenceCurveBindings(sourceClip);
            EditorCurveBinding[] destObjBindings = AnimationUtility.GetObjectReferenceCurveBindings(
                destClip
            );
            if (
                !AreObjectReferenceCurveBindingsEqual(
                    sourceClip,
                    destClip,
                    sourceObjBindings,
                    destObjBindings
                )
            )
            {
                return false;
            }

            return AreMissingReferencesEqual(sourceClip, destClip);
        }

        private static bool AreAnimationClipSettingsEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            AnimationClipSettings a,
            AnimationClipSettings b
        )
        {
            if (a.loopTime != b.loopTime)
            {
                return false;
            }
            if (a.loopBlend != b.loopBlend)
            {
                return false;
            }
            if (!a.cycleOffset.Approximately(b.cycleOffset, ContentEqualityTolerance))
            {
                return false;
            }
            if (a.keepOriginalOrientation != b.keepOriginalOrientation)
            {
                return false;
            }
            if (a.keepOriginalPositionXZ != b.keepOriginalPositionXZ)
            {
                return false;
            }
            if (a.keepOriginalPositionY != b.keepOriginalPositionY)
            {
                return false;
            }
            if (a.heightFromFeet != b.heightFromFeet)
            {
                return false;
            }
            if (a.mirror != b.mirror)
            {
                return false;
            }
            if (!a.startTime.Approximately(b.startTime, ContentEqualityTolerance))
            {
                return false;
            }
            if (!a.stopTime.Approximately(b.stopTime, ContentEqualityTolerance))
            {
                return false;
            }
            if (a.loopBlendOrientation != b.loopBlendOrientation)
            {
                return false;
            }
            if (a.loopBlendPositionXZ != b.loopBlendPositionXZ)
            {
                return false;
            }
            if (a.loopBlendPositionY != b.loopBlendPositionY)
            {
                return false;
            }
            if (!a.level.Approximately(b.level, ContentEqualityTolerance))
            {
                return false;
            }
            if (!a.orientationOffsetY.Approximately(b.orientationOffsetY, ContentEqualityTolerance))
            {
                return false;
            }
            if (a.hasAdditiveReferencePose != b.hasAdditiveReferencePose)
            {
                return false;
            }
            if (
                !a.additiveReferencePoseTime.Approximately(
                    b.additiveReferencePoseTime,
                    ContentEqualityTolerance
                )
            )
            {
                return false;
            }
            return AreObjectReferencesEqual(
                sourceClip,
                destClip,
                a.additiveReferencePoseClip,
                b.additiveReferencePoseClip
            );
        }

        private static bool AreAnimationEventsEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            AnimationEvent[] a,
            AnimationEvent[] b
        )
        {
            if (a == null && b == null)
            {
                return true;
            }
            if (a == null || b == null)
            {
                return false;
            }
            if (a.Length != b.Length)
            {
                return false;
            }
            int aLength = a.Length;
            for (int i = 0; i < aLength; ++i)
            {
                AnimationEvent evtA = a[i];
                AnimationEvent evtB = b[i];
                if (!evtA.time.Approximately(evtB.time, ContentEqualityTolerance))
                {
                    return false;
                }
                if (!string.Equals(evtA.functionName, evtB.functionName, StringComparison.Ordinal))
                {
                    return false;
                }
                if (
                    !evtA.floatParameter.Approximately(
                        evtB.floatParameter,
                        ContentEqualityTolerance
                    )
                )
                {
                    return false;
                }
                if (evtA.intParameter != evtB.intParameter)
                {
                    return false;
                }
                if (evtA.messageOptions != evtB.messageOptions)
                {
                    return false;
                }
                if (
                    !string.Equals(
                        evtA.stringParameter,
                        evtB.stringParameter,
                        StringComparison.Ordinal
                    )
                )
                {
                    return false;
                }
                if (
                    !AreObjectReferencesEqual(
                        sourceClip,
                        destClip,
                        evtA.objectReferenceParameter,
                        evtB.objectReferenceParameter
                    )
                )
                {
                    return false;
                }
            }
            return true;
        }

        /*
            Sprites of one sheet share an asset path, and files in different folders share a name, so
            only object identity proves that two clips use the same reference. A copy of a clip that
            refers to itself refers to the copy, and a copy that refers to its source would lose that
            reference with the source.
        */
        private static bool AreObjectReferencesEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            UnityEngine.Object a,
            UnityEngine.Object b
        )
        {
            return a == sourceClip ? b == destClip : a == b;
        }

        // Every missing asset loads as null, so only the stored identity tells two of them apart.
        private static bool AreMissingReferencesEqual(
            AnimationClip sourceClip,
            AnimationClip destClip
        )
        {
            List<string> source = new();
            List<string> dest = new();
            if (
                !TryFindMissingReferences(sourceClip, source)
                || !TryFindMissingReferences(destClip, dest)
            )
            {
                return false;
            }

            int count = source.Count;
            if (count != dest.Count)
            {
                return false;
            }
            for (int i = 0; i < count; ++i)
            {
                if (!string.Equals(source[i], dest[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool TryFindMissingReferences(AnimationClip clip, List<string> missing)
        {
            using SerializedObject serialized = new(clip);
            using SerializedProperty events = serialized.FindProperty("m_Events");
            using SerializedProperty curves = serialized.FindProperty("m_PPtrCurves");
            using SerializedProperty additivePose = serialized.FindProperty(
                "m_AnimationClipSettings.m_AdditiveReferencePoseClip"
            );
            if (events == null || curves == null || additivePose == null)
            {
                return false;
            }

            AddIfMissing(additivePose, "pose", 0, missing);
            AddMissingElements(events, "objectReferenceParameter", "event", missing);
            HashSet<string> owners = new(StringComparer.Ordinal);
            bool ownersAreUnique = true;
            int curveCount = curves.arraySize;
            for (int i = 0; i < curveCount; ++i)
            {
                using SerializedProperty curve = curves.GetArrayElementAtIndex(i);
                using SerializedProperty path = curve.FindPropertyRelative("path");
                using SerializedProperty attribute = curve.FindPropertyRelative("attribute");
                using SerializedProperty keyframes = curve.FindPropertyRelative("curve");
                string owner = $"{path.stringValue}|{attribute.stringValue}";
                ownersAreUnique = owners.Add(owner) && ownersAreUnique;
                AddMissingElements(keyframes, "value", owner, missing);
            }
            /*
                Unity does not let a script read the component type of a curve here, so two components of
                one object can share an owner. Nothing then shows which of them misses a reference.
            */
            return ownersAreUnique || missing.Count == 0;
        }

        private static void AddMissingElements(
            SerializedProperty array,
            string referenceName,
            string owner,
            List<string> missing
        )
        {
            int count = array.arraySize;
            for (int i = 0; i < count; ++i)
            {
                using SerializedProperty element = array.GetArrayElementAtIndex(i);
                using SerializedProperty reference = element.FindPropertyRelative(referenceName);
                AddIfMissing(reference, owner, i, missing);
            }
        }

        private static void AddIfMissing(
            SerializedProperty reference,
            string owner,
            int index,
            List<string> missing
        )
        {
            if (reference.objectReferenceValue != null)
            {
                return;
            }

#if UNITY_6000_4_OR_NEWER
            ulong storedId = EntityId.ToULong(reference.objectReferenceEntityIdValue);
#else
            int storedId = reference.objectReferenceInstanceIDValue;
#endif
            if (storedId != 0)
            {
                missing.Add($"{owner}|{index}|{storedId}");
            }
        }

        private static bool AreCurveBindingsEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            EditorCurveBinding[] sourceBindings,
            EditorCurveBinding[] destBindings
        )
        {
            if (sourceBindings == null && destBindings == null)
            {
                return true;
            }
            if (sourceBindings == null || destBindings == null)
            {
                return false;
            }
            if (sourceBindings.Length != destBindings.Length)
            {
                return false;
            }

            Array.Sort(sourceBindings, CompareEditorCurveBinding);
            Array.Sort(destBindings, CompareEditorCurveBinding);

            int sourceBindingsLength = sourceBindings.Length;
            for (int i = 0; i < sourceBindingsLength; ++i)
            {
                EditorCurveBinding srcBinding = sourceBindings[i];
                EditorCurveBinding dstBinding = destBindings[i];

                if (!AreBindingsEqual(srcBinding, dstBinding))
                {
                    return false;
                }

                AnimationCurve srcCurve = AnimationUtility.GetEditorCurve(sourceClip, srcBinding);
                AnimationCurve dstCurve = AnimationUtility.GetEditorCurve(destClip, dstBinding);

                if (!AreAnimationCurvesEqual(srcCurve, dstCurve))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreObjectReferenceCurveBindingsEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            EditorCurveBinding[] sourceBindings,
            EditorCurveBinding[] destBindings
        )
        {
            if (sourceBindings == null && destBindings == null)
            {
                return true;
            }
            if (sourceBindings == null || destBindings == null)
            {
                return false;
            }
            if (sourceBindings.Length != destBindings.Length)
            {
                return false;
            }

            Array.Sort(sourceBindings, CompareEditorCurveBinding);
            Array.Sort(destBindings, CompareEditorCurveBinding);

            int sourceBindingsLength = sourceBindings.Length;
            for (int i = 0; i < sourceBindingsLength; ++i)
            {
                EditorCurveBinding srcBinding = sourceBindings[i];
                EditorCurveBinding dstBinding = destBindings[i];

                if (!AreBindingsEqual(srcBinding, dstBinding))
                {
                    return false;
                }

                ObjectReferenceKeyframe[] srcKeyframes = AnimationUtility.GetObjectReferenceCurve(
                    sourceClip,
                    srcBinding
                );
                ObjectReferenceKeyframe[] dstKeyframes = AnimationUtility.GetObjectReferenceCurve(
                    destClip,
                    dstBinding
                );

                if (
                    !AreObjectReferenceKeyframesEqual(
                        sourceClip,
                        destClip,
                        srcKeyframes,
                        dstKeyframes
                    )
                )
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreBindingsEqual(EditorCurveBinding a, EditorCurveBinding b)
        {
            if (!string.Equals(a.path, b.path, StringComparison.Ordinal))
            {
                return false;
            }
            if (!string.Equals(a.propertyName, b.propertyName, StringComparison.Ordinal))
            {
                return false;
            }
            if (a.type != b.type)
            {
                return false;
            }
            return true;
        }

        private static int CompareEditorCurveBinding(EditorCurveBinding a, EditorCurveBinding b)
        {
            int pathCompare = string.Compare(a.path, b.path, StringComparison.Ordinal);
            if (pathCompare != 0)
            {
                return pathCompare;
            }
            int propCompare = string.Compare(
                a.propertyName,
                b.propertyName,
                StringComparison.Ordinal
            );
            if (propCompare != 0)
            {
                return propCompare;
            }
            return string.Compare(
                a.type?.FullName ?? "",
                b.type?.FullName ?? "",
                StringComparison.Ordinal
            );
        }

        private static bool AreAnimationCurvesEqual(AnimationCurve a, AnimationCurve b)
        {
            if (a == null && b == null)
            {
                return true;
            }
            if (a == null || b == null)
            {
                return false;
            }
            if (a.preWrapMode != b.preWrapMode)
            {
                return false;
            }
            if (a.postWrapMode != b.postWrapMode)
            {
                return false;
            }
            if (a.length != b.length)
            {
                return false;
            }

            Keyframe[] keysA = a.keys;
            Keyframe[] keysB = b.keys;
            if (keysA.Length != keysB.Length)
            {
                return false;
            }

            int keysALength = keysA.Length;
            for (int i = 0; i < keysALength; ++i)
            {
                Keyframe kA = keysA[i];
                Keyframe kB = keysB[i];
                if (!kA.time.Approximately(kB.time, ContentEqualityTolerance))
                {
                    return false;
                }
                if (!kA.value.Approximately(kB.value, ContentEqualityTolerance))
                {
                    return false;
                }
                if (!kA.inTangent.Approximately(kB.inTangent, ContentEqualityTolerance))
                {
                    return false;
                }
                if (!kA.outTangent.Approximately(kB.outTangent, ContentEqualityTolerance))
                {
                    return false;
                }
                if (!kA.inWeight.Approximately(kB.inWeight, ContentEqualityTolerance))
                {
                    return false;
                }
                if (!kA.outWeight.Approximately(kB.outWeight, ContentEqualityTolerance))
                {
                    return false;
                }
                if (kA.weightedMode != kB.weightedMode)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreObjectReferenceKeyframesEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            ObjectReferenceKeyframe[] a,
            ObjectReferenceKeyframe[] b
        )
        {
            if (a == null && b == null)
            {
                return true;
            }
            if (a == null || b == null)
            {
                return false;
            }
            if (a.Length != b.Length)
            {
                return false;
            }

            int aLength = a.Length;
            for (int i = 0; i < aLength; ++i)
            {
                ObjectReferenceKeyframe kA = a[i];
                ObjectReferenceKeyframe kB = b[i];
                if (!kA.time.Approximately(kB.time, ContentEqualityTolerance))
                {
                    return false;
                }
                if (!AreObjectReferencesEqual(sourceClip, destClip, kA.value, kB.value))
                {
                    return false;
                }
            }
            return true;
        }
    }
#endif
}
