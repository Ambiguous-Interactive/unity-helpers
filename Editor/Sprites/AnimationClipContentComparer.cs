// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;

    internal static class AnimationClipContentComparer
    {
        private const string AdditivePosePath =
            "m_AnimationClipSettings.m_AdditiveReferencePoseClip";

        private static readonly Comparison<EditorCurveBinding> BindingOrder = CompareBindings;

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
            if (
                sourceClip == null
                || destClip == null
                || !IsSame(sourceClip.frameRate, destClip.frameRate)
                || !IsSame(sourceClip.length, destClip.length)
                || sourceClip.wrapMode != destClip.wrapMode
                || sourceClip.isLooping != destClip.isLooping
                || sourceClip.legacy != destClip.legacy
                || !AreSettingsEqual(sourceClip, destClip)
                || !AreFloatCurvesEqual(sourceClip, destClip)
            )
            {
                return false;
            }

            bool eventsHoldNull = false;
            bool keyframesHoldNull = false;
            EditorCurveBinding[] sourceBindings = AnimationUtility.GetObjectReferenceCurveBindings(
                sourceClip
            );
            EditorCurveBinding[] destBindings = AnimationUtility.GetObjectReferenceCurveBindings(
                destClip
            );
            return AreEventsEqual(sourceClip, destClip, ref eventsHoldNull)
                && SortAndMatch(sourceBindings, destBindings)
                && AreObjectCurvesEqual(sourceClip, destClip, sourceBindings, ref keyframesHoldNull)
                && AreMissingReferencesEqual(
                    sourceClip,
                    destClip,
                    sourceBindings,
                    eventsHoldNull,
                    keyframesHoldNull
                );
        }

        private static bool AreSettingsEqual(AnimationClip sourceClip, AnimationClip destClip)
        {
            AnimationClipSettings a = AnimationUtility.GetAnimationClipSettings(sourceClip);
            AnimationClipSettings b = AnimationUtility.GetAnimationClipSettings(destClip);
            return a.loopTime == b.loopTime
                && a.loopBlend == b.loopBlend
                && a.loopBlendOrientation == b.loopBlendOrientation
                && a.loopBlendPositionXZ == b.loopBlendPositionXZ
                && a.loopBlendPositionY == b.loopBlendPositionY
                && a.keepOriginalOrientation == b.keepOriginalOrientation
                && a.keepOriginalPositionXZ == b.keepOriginalPositionXZ
                && a.keepOriginalPositionY == b.keepOriginalPositionY
                && a.heightFromFeet == b.heightFromFeet
                && a.mirror == b.mirror
                && a.hasAdditiveReferencePose == b.hasAdditiveReferencePose
                && IsSame(a.cycleOffset, b.cycleOffset)
                && IsSame(a.startTime, b.startTime)
                && IsSame(a.stopTime, b.stopTime)
                && IsSame(a.level, b.level)
                && IsSame(a.orientationOffsetY, b.orientationOffsetY)
                && IsSame(a.additiveReferencePoseTime, b.additiveReferencePoseTime)
                && IsSameReference(
                    sourceClip,
                    destClip,
                    a.additiveReferencePoseClip,
                    b.additiveReferencePoseClip
                );
        }

        private static bool AreEventsEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            ref bool holdsNull
        )
        {
            AnimationEvent[] source = AnimationUtility.GetAnimationEvents(sourceClip);
            AnimationEvent[] dest = AnimationUtility.GetAnimationEvents(destClip);
            int count = source.Length;
            if (count != dest.Length)
            {
                return false;
            }
            for (int i = 0; i < count; ++i)
            {
                AnimationEvent a = source[i];
                AnimationEvent b = dest[i];
                if (
                    !IsSame(a.time, b.time)
                    || !string.Equals(a.functionName, b.functionName, StringComparison.Ordinal)
                    || !IsSame(a.floatParameter, b.floatParameter)
                    || a.intParameter != b.intParameter
                    || a.messageOptions != b.messageOptions
                    || !string.Equals(
                        a.stringParameter,
                        b.stringParameter,
                        StringComparison.Ordinal
                    )
                    || !IsSameReference(
                        sourceClip,
                        destClip,
                        a.objectReferenceParameter,
                        b.objectReferenceParameter
                    )
                )
                {
                    return false;
                }
                holdsNull = holdsNull || a.objectReferenceParameter == null;
            }
            return true;
        }

        private static bool AreFloatCurvesEqual(AnimationClip sourceClip, AnimationClip destClip)
        {
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(sourceClip);
            if (!SortAndMatch(bindings, AnimationUtility.GetCurveBindings(destClip)))
            {
                return false;
            }
            foreach (EditorCurveBinding binding in bindings)
            {
                if (
                    !AreCurvesEqual(
                        AnimationUtility.GetEditorCurve(sourceClip, binding),
                        AnimationUtility.GetEditorCurve(destClip, binding)
                    )
                )
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreCurvesEqual(AnimationCurve source, AnimationCurve dest)
        {
            if (
                source == null
                || dest == null
                || source.preWrapMode != dest.preWrapMode
                || source.postWrapMode != dest.postWrapMode
            )
            {
                return false;
            }
            int count = source.length;
            if (count != dest.length)
            {
                return false;
            }
            for (int i = 0; i < count; ++i)
            {
                Keyframe a = source[i];
                Keyframe b = dest[i];
                if (
                    !IsSame(a.time, b.time)
                    || !IsSame(a.value, b.value)
                    || !IsSame(a.inTangent, b.inTangent)
                    || !IsSame(a.outTangent, b.outTangent)
                    || !IsSame(a.inWeight, b.inWeight)
                    || !IsSame(a.outWeight, b.outWeight)
                    || a.weightedMode != b.weightedMode
                )
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreObjectCurvesEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            EditorCurveBinding[] bindings,
            ref bool holdsNull
        )
        {
            foreach (EditorCurveBinding binding in bindings)
            {
                ObjectReferenceKeyframe[] source = AnimationUtility.GetObjectReferenceCurve(
                    sourceClip,
                    binding
                );
                ObjectReferenceKeyframe[] dest = AnimationUtility.GetObjectReferenceCurve(
                    destClip,
                    binding
                );
                if (source == null || dest == null)
                {
                    return false;
                }
                int count = source.Length;
                if (count != dest.Length)
                {
                    return false;
                }
                for (int i = 0; i < count; ++i)
                {
                    ObjectReferenceKeyframe a = source[i];
                    ObjectReferenceKeyframe b = dest[i];
                    if (
                        !IsSame(a.time, b.time)
                        || !IsSameReference(sourceClip, destClip, a.value, b.value)
                    )
                    {
                        return false;
                    }
                    holdsNull = holdsNull || a.value == null;
                }
            }
            return true;
        }

        /*
            Every missing asset loads as null, so only the stored identity tells two of them apart. The
            loaded references are equal here, so events and keyframes need a second look only when one of
            them is null.
        */
        private static bool AreMissingReferencesEqual(
            AnimationClip sourceClip,
            AnimationClip destClip,
            EditorCurveBinding[] bindings,
            bool eventsHoldNull,
            bool keyframesHoldNull
        )
        {
            using SerializedObject source = new(sourceClip);
            using SerializedObject dest = new(destClip);
            using SerializedProperty sourcePose = source.FindProperty(AdditivePosePath);
            using SerializedProperty destPose = dest.FindProperty(AdditivePosePath);
            using SerializedProperty sourceEvents = source.FindProperty("m_Events");
            using SerializedProperty destEvents = dest.FindProperty("m_Events");
            using SerializedProperty sourceCurves = source.FindProperty("m_PPtrCurves");
            using SerializedProperty destCurves = dest.FindProperty("m_PPtrCurves");
            if (
                sourcePose == null
                || destPose == null
                || sourceEvents == null
                || destEvents == null
                || sourceCurves == null
                || destCurves == null
            )
            {
                return false;
            }

            // A stored curve without a binding was not compared, so it may differ.
            int curveCount = bindings.Length;
            return sourceCurves.arraySize == curveCount
                && destCurves.arraySize == curveCount
                && GetMissingId(sourcePose) == GetMissingId(destPose)
                && (
                    !eventsHoldNull
                    || AreMissingIdsEqual(
                        sourceEvents,
                        destEvents,
                        "objectReferenceParameter",
                        true
                    )
                )
                && (
                    !keyframesHoldNull
                    || AreMissingKeyframesEqual(sourceCurves, destCurves, !SharesOwner(bindings))
                );
        }

        private static bool AreMissingKeyframesEqual(
            SerializedProperty sourceCurves,
            SerializedProperty destCurves,
            bool ownersAreUnique
        )
        {
            int count = sourceCurves.arraySize;
            for (int i = 0; i < count; ++i)
            {
                using SerializedProperty source = sourceCurves.GetArrayElementAtIndex(i);
                using SerializedProperty dest = destCurves.GetArrayElementAtIndex(i);
                using SerializedProperty sourceKeyframes = source.FindPropertyRelative("curve");
                using SerializedProperty destKeyframes = dest.FindPropertyRelative("curve");
                if (
                    !IsSameText(source, dest, "path")
                    || !IsSameText(source, dest, "attribute")
                    || !AreMissingIdsEqual(sourceKeyframes, destKeyframes, "value", ownersAreUnique)
                )
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreMissingIdsEqual(
            SerializedProperty source,
            SerializedProperty dest,
            string referenceName,
            bool ownerIsKnown
        )
        {
            int count = source.arraySize;
            if (count != dest.arraySize)
            {
                return false;
            }
            for (int i = 0; i < count; ++i)
            {
                ulong id = GetMissingId(source, i, referenceName);
                if (id != GetMissingId(dest, i, referenceName) || (id != 0 && !ownerIsKnown))
                {
                    return false;
                }
            }
            return true;
        }

        private static ulong GetMissingId(SerializedProperty array, int index, string referenceName)
        {
            using SerializedProperty element = array.GetArrayElementAtIndex(index);
            using SerializedProperty reference = element.FindPropertyRelative(referenceName);
            return GetMissingId(reference);
        }

        /// <summary>The stored identity of a reference whose asset is missing, or zero.</summary>
        private static ulong GetMissingId(SerializedProperty reference)
        {
            if (reference.objectReferenceValue != null)
            {
                return 0;
            }

#if UNITY_6000_4_OR_NEWER
            return EntityId.ToULong(reference.objectReferenceEntityIdValue);
#else
            return unchecked((ulong)reference.objectReferenceInstanceIDValue);
#endif
        }

        private static bool IsSameText(SerializedProperty a, SerializedProperty b, string name)
        {
            using SerializedProperty textA = a.FindPropertyRelative(name);
            using SerializedProperty textB = b.FindPropertyRelative(name);
            return string.Equals(textA.stringValue, textB.stringValue, StringComparison.Ordinal);
        }

        /*
            Sprites of one sheet share an asset path, and files in different folders share a name, so
            only object identity proves that two clips use the same reference. A copy of a clip that
            refers to itself refers to the copy, and a copy that refers to its source would lose that
            reference with the source.
        */
        private static bool IsSameReference(
            AnimationClip sourceClip,
            AnimationClip destClip,
            UnityEngine.Object a,
            UnityEngine.Object b
        )
        {
            return a == sourceClip ? b == destClip : a == b;
        }

        private static bool IsSame(float a, float b)
        {
            // Equals accepts identical infinities, such as the tangents of stepped keys.
            return a.Equals(b) || a.Approximately(b, 0f);
        }

        /// <summary>Sorts both arrays and reports whether they hold the same bindings, each one once.</summary>
        private static bool SortAndMatch(EditorCurveBinding[] source, EditorCurveBinding[] dest)
        {
            int count = source.Length;
            if (count != dest.Length)
            {
                return false;
            }
            Array.Sort(source, BindingOrder);
            Array.Sort(dest, BindingOrder);
            for (int i = 0; i < count; ++i)
            {
                // A binding names one curve, so a second curve with it was not compared.
                if (source[i] != dest[i] || (0 < i && source[i] == source[i - 1]))
                {
                    return false;
                }
            }
            return true;
        }

        /*
            Unity does not let a script read the component type of a stored curve, so two components of
            one object can share an owner. Nothing then shows which of them misses a reference.
        */
        private static bool SharesOwner(EditorCurveBinding[] sorted)
        {
            int count = sorted.Length;
            for (int i = 1; i < count; ++i)
            {
                if (CompareOwners(sorted[i - 1], sorted[i]) == 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static int CompareBindings(EditorCurveBinding a, EditorCurveBinding b)
        {
            int owners = CompareOwners(a, b);
            return owners != 0 ? owners : string.CompareOrdinal(a.type?.FullName, b.type?.FullName);
        }

        private static int CompareOwners(EditorCurveBinding a, EditorCurveBinding b)
        {
            int paths = string.CompareOrdinal(a.path, b.path);
            return paths != 0 ? paths : string.CompareOrdinal(a.propertyName, b.propertyName);
        }
    }
#endif
}
