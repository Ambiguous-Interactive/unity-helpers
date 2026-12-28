// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils.WButton
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;

    internal static class WButtonParameterDrawer
    {
        private static readonly Dictionary<string, GUIContent> ParameterLabelCache = new(
            StringComparer.Ordinal
        );
        private static readonly Dictionary<string, GUIContent> NullableLabelCache = new(
            StringComparer.Ordinal
        );
        private static readonly Dictionary<int, GUIContent> ElementLabelCache = new();
        private static readonly GUIContent SizeContent = new("Size");

        internal static bool DrawParameters(WButtonMethodState[] states)
        {
            if (states == null || states.Length == 0)
            {
                return false;
            }

            WButtonParameterState[] primaryParameters = states[0].Parameters;
            if (primaryParameters == null || primaryParameters.Length == 0)
            {
                return false;
            }

            bool anyChanged = false;
            bool incomingMixedValue = EditorGUI.showMixedValue;
            try
            {
                int primaryParametersLength = primaryParameters.Length;
                for (
                    int parameterIndex = 0;
                    parameterIndex < primaryParametersLength;
                    ++parameterIndex
                )
                {
                    WButtonParameterMetadata metadata = primaryParameters[parameterIndex].Metadata;
                    if (metadata.IsCancellationToken)
                    {
                        continue;
                    }

                    if (DrawParameter(metadata, states, parameterIndex))
                    {
                        anyChanged = true;
                    }
                }
            }
            finally
            {
                EditorGUI.showMixedValue = incomingMixedValue;
            }

            return anyChanged;
        }

        internal static bool IsMixedValue(WButtonMethodState[] states, int parameterIndex)
        {
            WButtonParameterState baseline = states[0].Parameters[parameterIndex];
            string baselineDraft = baseline.JsonFallback ?? string.Empty;
            int statesLength = states.Length;
            for (int index = 1; index < statesLength; ++index)
            {
                WButtonParameterState state = states[index].Parameters[parameterIndex];
                string draft = state.JsonFallback ?? string.Empty;
                // The same text passes the same value, whatever it replaces.
                if (
                    !string.Equals(baselineDraft, draft, StringComparison.Ordinal)
                    || (
                        draft.Length == 0
                        && !WButtonValueUtility.ValuesEqual(
                            GetPassedValue(baseline, state),
                            GetPassedValue(state, baseline)
                        )
                    )
                )
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool IsMixedElement(
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex
        )
        {
            WButtonParameterState baselineState = states[0].Parameters[parameterIndex];
            if (baselineState.CurrentValue is not Array baseline)
            {
                return false;
            }

            string baselineDraft = baselineState.GetElementDraft(elementIndex) ?? string.Empty;
            int statesLength = states.Length;
            for (int index = 1; index < statesLength; ++index)
            {
                WButtonParameterState state = states[index].Parameters[parameterIndex];
                if (state.CurrentValue is not Array array || array.Length <= elementIndex)
                {
                    continue;
                }

                string draft = state.GetElementDraft(elementIndex) ?? string.Empty;
                if (
                    !string.Equals(baselineDraft, draft, StringComparison.Ordinal)
                    || (draft.Length == 0 && !ElementsEqual(baseline, array, elementIndex))
                )
                {
                    return true;
                }
            }

            return false;
        }

        internal static void ApplyNewDraft(
            WButtonMethodState[] states,
            int parameterIndex,
            string newDraft
        )
        {
            foreach (WButtonMethodState inputState in states)
            {
                WButtonParameterState state = inputState.Parameters[parameterIndex];
                // Blank text means the default value, so the field shows that value again.
                state.JsonFallback = WButtonValueUtility.IsBlank(
                    state.Metadata.ParameterType,
                    newDraft
                )
                    ? null
                    : newDraft;
            }
        }

        internal static void ApplyNewElementText(
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex,
            Type elementType,
            string text
        )
        {
            if (elementType.IsAssignableFrom(typeof(string)))
            {
                ApplyNewElement(states, parameterIndex, elementIndex, text);
                return;
            }

            // The text is parsed when the button is clicked, so an unfinished number is never passed as a shorter one.
            foreach (WButtonMethodState inputState in states)
            {
                WButtonParameterState state = inputState.Parameters[parameterIndex];
                if (state.CurrentValue is Array array && elementIndex < array.Length)
                {
                    string[] drafts = state.ElementDrafts;
                    Array.Resize(ref drafts, array.Length);
                    drafts[elementIndex] = WButtonValueUtility.IsBlank(elementType, text)
                        ? null
                        : text;
                    state.ElementDrafts = drafts;
                }
            }
        }

        internal static void ResizeArrays(
            WButtonMethodState[] states,
            int parameterIndex,
            Type elementType,
            int newLength
        )
        {
            foreach (WButtonMethodState inputState in states)
            {
                WButtonParameterState state = inputState.Parameters[parameterIndex];
                Array existing = state.CurrentValue as Array;
                if (existing != null && existing.Length == newLength)
                {
                    continue;
                }

                Array resized = Array.CreateInstance(elementType, newLength);
                int keptLength = 0;
                if (existing != null)
                {
                    keptLength = Math.Min(existing.Length, newLength);
                    Array.Copy(existing, resized, keptLength);
                }

                if (elementType == typeof(AnimationCurve))
                {
                    // The field of a null curve shows a line, so store the line that it shows.
                    for (int index = keptLength; index < newLength; ++index)
                    {
                        object curve = WButtonValueUtility.CreateUntouchedValue(elementType);
                        resized.SetValue(curve, index);
                    }
                }

                string[] drafts = state.ElementDrafts;
                if (drafts != null)
                {
                    Array.Resize(ref drafts, newLength);
                    state.ElementDrafts = drafts;
                }

                state.CurrentValue = resized;
            }
        }

        // An untouched struct has no stored value yet, but the method receives its default.
        private static object GetPassedValue(
            WButtonParameterState state,
            WButtonParameterState other
        )
        {
            Type type = state.Metadata.ParameterType;
            return state.CurrentValue == null && other.CurrentValue != null && type.IsValueType
                ? WButtonValueUtility.CreateUntouchedValue(type)
                : state.CurrentValue;
        }

        private static bool DrawParameter(
            WButtonParameterMetadata metadata,
            WButtonMethodState[] states,
            int parameterIndex
        )
        {
            GUIContent label = GetParameterLabel(metadata);
            WButtonParameterState primaryState = states[0].Parameters[parameterIndex];
            object currentValue = primaryState.CurrentValue;
            Type parameterType = metadata.ParameterType;
            Type nullableUnderlying = Nullable.GetUnderlyingType(parameterType);
            Type effectiveType = nullableUnderlying ?? parameterType;
            bool nullableEnabled = false;

            if (nullableUnderlying != null)
            {
                bool isNull = currentValue == null;
                bool mixedNull = IsMixedNull(states, parameterIndex);
                if (DrawNullToggle(label, isNull, mixedNull, out bool nullRequested))
                {
                    if (nullRequested)
                    {
                        ApplyNewValue(states, parameterIndex, null);
                        ApplyNewDraft(states, parameterIndex, null);
                        return true;
                    }

                    nullableEnabled = true;
                    currentValue = CreateEnabledValue(metadata, effectiveType);
                }
                else if (isNull && !mixedNull)
                {
                    return false;
                }
            }

            if (effectiveType.IsArray)
            {
                return DrawArrayField(label, effectiveType, states, parameterIndex);
            }

            if (1 < states.Length && WButtonComponentDrawer.HasComponents(effectiveType))
            {
                if (nullableEnabled)
                {
                    ReplaceNullValues(states, parameterIndex, currentValue);
                }

                bool componentChanged = WButtonComponentDrawer.Draw(
                    label,
                    effectiveType,
                    states,
                    parameterIndex,
                    WButtonComponentDrawer.WholeValue
                );
                return componentChanged || nullableEnabled;
            }

            object newValue;
            string newDraft = null;
            bool changed;
            EditorGUI.showMixedValue = IsMixedValue(states, parameterIndex);
            EditorGUI.BeginChangeCheck();
            try
            {
                if (!TryDrawControl(label, effectiveType, currentValue, out newValue))
                {
                    newDraft = EditorGUILayout.TextField(label, primaryState.GetText());
                }
            }
            finally
            {
                changed = EditorGUI.EndChangeCheck();
            }

            // Text typed for a mixed nullable must also enable the targets that were null.
            if (nullableEnabled || (changed && nullableUnderlying != null && newDraft != null))
            {
                object enabledValue =
                    newDraft == null ? newValue : CreateEnabledValue(metadata, effectiveType);
                ReplaceNullValues(states, parameterIndex, enabledValue);
            }

            if (changed)
            {
                if (newDraft != null)
                {
                    ApplyNewDraft(states, parameterIndex, newDraft);
                }
                else
                {
                    ApplyNewValue(states, parameterIndex, newValue);
                }
            }

            return changed || nullableEnabled;
        }

        private static object CreateEnabledValue(
            WButtonParameterMetadata metadata,
            Type effectiveType
        )
        {
            return metadata.DefaultValue ?? WButtonValueUtility.CreateUntouchedValue(effectiveType);
        }

        private static bool DrawNullToggle(
            GUIContent label,
            bool isNull,
            bool mixedNull,
            out bool nullRequested
        )
        {
            string nullKey = label.text;
            // Captured cache factories allocate on every repaint, including hits; plain main-thread lookup avoids that cost.
            if (!NullableLabelCache.TryGetValue(nullKey, out GUIContent nullLabel))
            {
                nullLabel = new GUIContent($"{label.text} (Null)", label.tooltip);
                NullableLabelCache[nullKey] = nullLabel;
            }

            bool requested;
            bool changed;
            EditorGUI.showMixedValue = mixedNull;
            EditorGUI.BeginChangeCheck();
            try
            {
                requested = EditorGUILayout.Toggle(nullLabel, isNull);
            }
            finally
            {
                changed = EditorGUI.EndChangeCheck();
            }

            nullRequested = requested;
            return changed;
        }

        private static bool TryDrawControl(
            GUIContent label,
            Type effectiveType,
            object currentValue,
            out object newValue
        )
        {
            if (effectiveType == typeof(bool))
            {
                bool value = currentValue is true;
                bool updated = EditorGUILayout.Toggle(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(int))
            {
                int value = currentValue is int integer ? integer : 0;
                int updated = EditorGUILayout.IntField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(long))
            {
                long value = currentValue is long longValue ? longValue : 0L;
                long updated = EditorGUILayout.LongField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(float))
            {
                float value = currentValue is float floatValue ? floatValue : 0f;
                float updated = EditorGUILayout.FloatField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(double))
            {
                double value = currentValue is double doubleValue ? doubleValue : 0d;
                double updated = EditorGUILayout.DoubleField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(string))
            {
                string value = currentValue as string ?? string.Empty;
                string updated = EditorGUILayout.TextField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType.IsEnum)
            {
                Enum enumValue = currentValue as Enum;
                if (enumValue == null && currentValue != null)
                {
                    enumValue = (Enum)Enum.ToObject(effectiveType, currentValue);
                }
                Enum updated = EditorGUILayout.EnumPopup(
                    label,
                    enumValue ?? (Enum)Enum.ToObject(effectiveType, 0)
                );
                newValue = updated;
                return true;
            }

            if (typeof(UnityEngine.Object).IsAssignableFrom(effectiveType))
            {
                UnityEngine.Object value = currentValue as UnityEngine.Object;
                UnityEngine.Object updated = EditorGUILayout.ObjectField(
                    label,
                    value,
                    effectiveType,
                    true
                );
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Vector2))
            {
                Vector2 value = currentValue is Vector2 vector ? vector : Vector2.zero;
                Vector2 updated = EditorGUILayout.Vector2Field(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Vector3))
            {
                Vector3 value = currentValue is Vector3 vector ? vector : Vector3.zero;
                Vector3 updated = EditorGUILayout.Vector3Field(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Vector4))
            {
                Vector4 value = currentValue is Vector4 vector ? vector : Vector4.zero;
                Vector4 updated = EditorGUILayout.Vector4Field(label.text, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Vector2Int))
            {
                Vector2Int value = currentValue is Vector2Int vector ? vector : Vector2Int.zero;
                Vector2Int updated = EditorGUILayout.Vector2IntField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Vector3Int))
            {
                Vector3Int value = currentValue is Vector3Int vector ? vector : Vector3Int.zero;
                Vector3Int updated = EditorGUILayout.Vector3IntField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Color))
            {
                Color value = currentValue is Color color ? color : Color.white;
                Color updated = EditorGUILayout.ColorField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(AnimationCurve))
            {
                AnimationCurve value =
                    currentValue as AnimationCurve ?? AnimationCurve.Linear(0f, 0f, 1f, 1f);
                AnimationCurve updated = EditorGUILayout.CurveField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Rect))
            {
                Rect value = currentValue is Rect rect ? rect : new Rect();
                Rect updated = EditorGUILayout.RectField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(RectInt))
            {
                RectInt value = currentValue is RectInt rect ? rect : new RectInt();
                RectInt updated = EditorGUILayout.RectIntField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Bounds))
            {
                Bounds value = currentValue is Bounds bounds ? bounds : new Bounds();
                Bounds updated = EditorGUILayout.BoundsField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(BoundsInt))
            {
                BoundsInt value = currentValue is BoundsInt bounds ? bounds : new BoundsInt();
                BoundsInt updated = EditorGUILayout.BoundsIntField(label, value);
                newValue = updated;
                return true;
            }

            if (effectiveType == typeof(Quaternion))
            {
                Quaternion value = currentValue is Quaternion quaternion
                    ? quaternion
                    : Quaternion.identity;
                Vector4 vector = new(value.x, value.y, value.z, value.w);
                Vector4 updated = EditorGUILayout.Vector4Field(label.text, vector);
                Quaternion converted = new(updated.x, updated.y, updated.z, updated.w);
                newValue = converted.normalized;
                return true;
            }

            newValue = currentValue;
            return false;
        }

        /*
            The first target decides which rows are shown. An element edit reaches only targets that have that
            index. A resize gives every target the new length and keeps the elements that still fit.
        */
        private static bool DrawArrayField(
            GUIContent label,
            Type arrayType,
            WButtonMethodState[] states,
            int parameterIndex
        )
        {
            Type elementType = arrayType.GetElementType() ?? typeof(object);
            WButtonParameterState primaryState = states[0].Parameters[parameterIndex];
            Array value = primaryState.CurrentValue as Array;
            int currentLength = value?.Length ?? 0;
            bool mixedLength = IsMixedLength(states, parameterIndex);

            EditorGUI.showMixedValue = false;
            EditorGUILayout.LabelField(label, WButtonStyles.ArrayHeaderStyle);

            // Element fields open object pickers, and Unity unwinds those with GUIUtility.ExitGUI().
            using IndentLevelScope indentScope = IndentLevelScope.Indent();

            int updatedLength;
            bool anyChanged;
            EditorGUI.showMixedValue = mixedLength;
            EditorGUI.BeginChangeCheck();
            try
            {
                updatedLength = EditorGUILayout.IntField(SizeContent, currentLength);
            }
            finally
            {
                anyChanged = EditorGUI.EndChangeCheck();
            }

            updatedLength = Math.Max(0, updatedLength);
            if (anyChanged && (mixedLength || updatedLength != currentLength))
            {
                ResizeArrays(states, parameterIndex, elementType, updatedLength);
                value = primaryState.CurrentValue as Array;
            }

            if (value == null)
            {
                return anyChanged;
            }

            bool drawComponents =
                1 < states.Length && WButtonComponentDrawer.HasComponents(elementType);
            int valueLength = value.Length;
            for (int elementIndex = 0; elementIndex < valueLength; ++elementIndex)
            {
                GUIContent elementLabel = ElementLabelCache.GetOrAdd(
                    elementIndex,
                    static idx => new GUIContent($"Element {idx}")
                );
                if (drawComponents)
                {
                    if (
                        WButtonComponentDrawer.Draw(
                            elementLabel,
                            elementType,
                            states,
                            parameterIndex,
                            elementIndex
                        )
                    )
                    {
                        anyChanged = true;
                    }

                    continue;
                }

                object elementValue = value.GetValue(elementIndex);
                object updatedElement;
                string updatedText = null;
                bool elementChanged;
                EditorGUI.showMixedValue = IsMixedElement(states, parameterIndex, elementIndex);
                EditorGUI.BeginChangeCheck();
                try
                {
                    if (
                        !TryDrawControl(elementLabel, elementType, elementValue, out updatedElement)
                    )
                    {
                        updatedText = EditorGUILayout.TextField(
                            elementLabel,
                            primaryState.GetElementText(elementIndex)
                        );
                    }
                }
                finally
                {
                    elementChanged = EditorGUI.EndChangeCheck();
                }

                if (!elementChanged)
                {
                    continue;
                }

                anyChanged = true;
                if (updatedText != null)
                {
                    ApplyNewElementText(
                        states,
                        parameterIndex,
                        elementIndex,
                        elementType,
                        updatedText
                    );
                }
                else
                {
                    ApplyNewElement(states, parameterIndex, elementIndex, updatedElement);
                }
            }

            return anyChanged;
        }

        private static void ApplyNewValue(
            WButtonMethodState[] states,
            int parameterIndex,
            object newValue
        )
        {
            foreach (WButtonMethodState inputState in states)
            {
                WButtonParameterState state = inputState.Parameters[parameterIndex];
                state.CurrentValue = WButtonValueUtility.CloneValue(newValue);
            }
        }

        private static void ReplaceNullValues(
            WButtonMethodState[] states,
            int parameterIndex,
            object newValue
        )
        {
            foreach (WButtonMethodState inputState in states)
            {
                WButtonParameterState state = inputState.Parameters[parameterIndex];
                if (state.CurrentValue == null)
                {
                    state.CurrentValue = WButtonValueUtility.CloneValue(newValue);
                }
            }
        }

        private static void ApplyNewElement(
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex,
            object newElement
        )
        {
            foreach (WButtonMethodState inputState in states)
            {
                WButtonParameterState state = inputState.Parameters[parameterIndex];
                if (state.CurrentValue is Array array && elementIndex < array.Length)
                {
                    object element = WButtonValueUtility.CloneValue(newElement);
                    array.SetValue(element, elementIndex);
                }
            }
        }

        private static bool IsMixedNull(WButtonMethodState[] states, int parameterIndex)
        {
            bool baseline = states[0].Parameters[parameterIndex].CurrentValue == null;
            int statesLength = states.Length;
            for (int index = 1; index < statesLength; ++index)
            {
                if (baseline != (states[index].Parameters[parameterIndex].CurrentValue == null))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsMixedLength(WButtonMethodState[] states, int parameterIndex)
        {
            // A null array reaches the method as null, so it differs from an empty one.
            int? baseline = (states[0].Parameters[parameterIndex].CurrentValue as Array)?.Length;
            int statesLength = states.Length;
            for (int index = 1; index < statesLength; ++index)
            {
                int? length = (
                    states[index].Parameters[parameterIndex].CurrentValue as Array
                )?.Length;
                if (baseline != length)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ElementsEqual(Array left, Array right, int elementIndex)
        {
            // Array.GetValue boxes numbers, which would allocate for each element on every repaint.
            if (left is int[] leftInts && right is int[] rightInts)
            {
                return leftInts[elementIndex] == rightInts[elementIndex];
            }

            if (left is float[] leftFloats && right is float[] rightFloats)
            {
                return leftFloats[elementIndex].Equals(rightFloats[elementIndex]);
            }

            object leftElement = left.GetValue(elementIndex);
            object rightElement = right.GetValue(elementIndex);
            return WButtonValueUtility.ValuesEqual(leftElement, rightElement);
        }

        private static GUIContent GetParameterLabel(WButtonParameterMetadata metadata)
        {
            string cacheKey = metadata.Name;
            if (ParameterLabelCache.TryGetValue(cacheKey, out GUIContent cached))
            {
                return cached;
            }

            string nicified = ObjectNames.NicifyVariableName(metadata.Name);
            string tooltip = metadata.ParameterType.Name;
            GUIContent label = new(nicified, tooltip);
            ParameterLabelCache[cacheKey] = label;
            return label;
        }
    }
#endif
}
