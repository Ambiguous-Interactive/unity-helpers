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

        private static readonly GUIContent[] Vector2ComponentLabels = CreateComponentLabels(
            "X",
            "Y"
        );
        private static readonly GUIContent[] Vector3ComponentLabels = CreateComponentLabels(
            "X",
            "Y",
            "Z"
        );
        private static readonly GUIContent[] Vector4ComponentLabels = CreateComponentLabels(
            "X",
            "Y",
            "Z",
            "W"
        );
        private static readonly GUIContent[] RectComponentLabels = CreateComponentLabels(
            "X",
            "Y",
            "Width",
            "Height"
        );
        private static readonly GUIContent[] BoundsComponentLabels = CreateComponentLabels(
            "Center X",
            "Center Y",
            "Center Z",
            "Extents X",
            "Extents Y",
            "Extents Z"
        );
        private static readonly GUIContent[] QuaternionComponentLabels = CreateComponentLabels(
            "X",
            "Y",
            "Z",
            "W"
        );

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

                    if (1 < states.Length && DrawsCompositeComponents(metadata.ParameterType))
                    {
                        if (
                            DrawCompositeComponents(
                                states,
                                parameterIndex,
                                GetParameterLabel(metadata)
                            )
                        )
                        {
                            anyChanged = true;
                        }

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
                if (
                    !string.Equals(baselineDraft, draft, StringComparison.Ordinal)
                    || !WButtonValueUtility.ValuesEqual(baseline.CurrentValue, state.CurrentValue)
                )
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool ComponentsDiffer(
            WButtonParameterState[] parameterStates,
            int component
        )
        {
            int statesLength = parameterStates.Length;
            if (statesLength <= 1)
            {
                return false;
            }

            Func<object, int, float> readComponent = ResolveComponentReader(
                parameterStates[0].Metadata.ParameterType
            );
            float baseline = readComponent(parameterStates[0].CurrentValue, component);
            for (int index = 1; index < statesLength; ++index)
            {
                if (readComponent(parameterStates[index].CurrentValue, component) != baseline)
                {
                    return true;
                }
            }

            return false;
        }

        internal static void ApplyComponentEdit(
            WButtonParameterState[] parameterStates,
            int component,
            float value
        )
        {
            Func<object, int, float, object> writeComponent = ResolveComponentWriter(
                parameterStates[0].Metadata.ParameterType
            );
            int statesLength = parameterStates.Length;
            for (int index = 0; index < statesLength; ++index)
            {
                WButtonParameterState parameterState = parameterStates[index];
                parameterState.CurrentValue = writeComponent(
                    parameterState.CurrentValue,
                    component,
                    value
                );
            }
        }

        internal static void ApplyNewDraft(
            WButtonMethodState[] states,
            int parameterIndex,
            string newDraft
        )
        {
            foreach (WButtonMethodState inputState in states)
            {
                inputState.Parameters[parameterIndex].JsonFallback = newDraft;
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
                if (existing != null)
                {
                    int keptLength = Math.Min(existing.Length, newLength);
                    Array.Copy(existing, resized, keptLength);
                }

                state.CurrentValue = resized;
            }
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
                        return true;
                    }

                    nullableEnabled = true;
                    currentValue = WButtonValueUtility.TryCreateInstance(
                        effectiveType,
                        out object createdValue
                    )
                        ? createdValue
                        : null;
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

            object newValue;
            string newDraft = null;
            bool changed;
            EditorGUI.showMixedValue = IsMixedValue(states, parameterIndex);
            EditorGUI.BeginChangeCheck();
            try
            {
                newValue = DrawValueField(
                    label,
                    effectiveType,
                    currentValue,
                    primaryState.JsonFallback,
                    ref newDraft
                );
            }
            finally
            {
                changed = EditorGUI.EndChangeCheck();
            }

            if (nullableEnabled)
            {
                ReplaceNullValues(states, parameterIndex, newValue);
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

        private static object DrawValueField(
            GUIContent label,
            Type effectiveType,
            object currentValue,
            string currentDraft,
            ref string newDraft
        )
        {
            if (effectiveType == typeof(bool))
            {
                bool value = currentValue is true;
                bool updated = EditorGUILayout.Toggle(label, value);
                return updated;
            }

            if (effectiveType == typeof(int))
            {
                int value = currentValue is int integer ? integer : 0;
                int updated = EditorGUILayout.IntField(label, value);
                return updated;
            }

            if (effectiveType == typeof(long))
            {
                long value = currentValue is long longValue ? longValue : 0L;
                long updated = EditorGUILayout.LongField(label, value);
                return updated;
            }

            if (effectiveType == typeof(float))
            {
                float value = currentValue is float floatValue ? floatValue : 0f;
                float updated = EditorGUILayout.FloatField(label, value);
                return updated;
            }

            if (effectiveType == typeof(double))
            {
                double value = currentValue is double doubleValue ? doubleValue : 0d;
                double updated = EditorGUILayout.DoubleField(label, value);
                return updated;
            }

            if (effectiveType == typeof(string))
            {
                string value = currentValue as string ?? string.Empty;
                string updated = EditorGUILayout.TextField(label, value);
                return updated;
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
                return updated;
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
                return updated;
            }

            if (effectiveType == typeof(Vector2))
            {
                Vector2 value = currentValue is Vector2 vector ? vector : Vector2.zero;
                Vector2 updated = EditorGUILayout.Vector2Field(label, value);
                return updated;
            }

            if (effectiveType == typeof(Vector3))
            {
                Vector3 value = currentValue is Vector3 vector ? vector : Vector3.zero;
                Vector3 updated = EditorGUILayout.Vector3Field(label, value);
                return updated;
            }

            if (effectiveType == typeof(Vector4))
            {
                Vector4 value = currentValue is Vector4 vector ? vector : Vector4.zero;
                Vector4 updated = EditorGUILayout.Vector4Field(label.text, value);
                return updated;
            }

            if (effectiveType == typeof(Vector2Int))
            {
                Vector2Int value = currentValue is Vector2Int vector ? vector : Vector2Int.zero;
                Vector2Int updated = EditorGUILayout.Vector2IntField(label, value);
                return updated;
            }

            if (effectiveType == typeof(Vector3Int))
            {
                Vector3Int value = currentValue is Vector3Int vector ? vector : Vector3Int.zero;
                Vector3Int updated = EditorGUILayout.Vector3IntField(label, value);
                return updated;
            }

            if (effectiveType == typeof(Color))
            {
                Color value = currentValue is Color color ? color : Color.white;
                Color updated = EditorGUILayout.ColorField(label, value);
                return updated;
            }

            if (effectiveType == typeof(AnimationCurve))
            {
                AnimationCurve value =
                    currentValue as AnimationCurve ?? AnimationCurve.Linear(0f, 0f, 1f, 1f);
                AnimationCurve updated = EditorGUILayout.CurveField(label, value);
                return updated;
            }

            if (effectiveType == typeof(Rect))
            {
                Rect value = currentValue is Rect rect ? rect : new Rect();
                Rect updated = EditorGUILayout.RectField(label, value);
                return updated;
            }

            if (effectiveType == typeof(Bounds))
            {
                Bounds value = currentValue is Bounds bounds ? bounds : new Bounds();
                Bounds updated = EditorGUILayout.BoundsField(label, value);
                return updated;
            }

            if (effectiveType == typeof(Quaternion))
            {
                Quaternion value = currentValue is Quaternion quaternion
                    ? quaternion
                    : Quaternion.identity;
                Vector4 vector = new(value.x, value.y, value.z, value.w);
                Vector4 updated = EditorGUILayout.Vector4Field(label.text, vector);
                Quaternion converted = new(updated.x, updated.y, updated.z, updated.w);
                return converted.normalized;
            }

            newDraft = EditorGUILayout.TextField(label, currentDraft ?? string.Empty);
            return currentValue;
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

            int valueLength = value.Length;
            for (int elementIndex = 0; elementIndex < valueLength; ++elementIndex)
            {
                object elementValue = value.GetValue(elementIndex);
                GUIContent elementLabel = ElementLabelCache.GetOrAdd(
                    elementIndex,
                    static idx => new GUIContent($"Element {idx}")
                );
                object updatedElement;
                bool elementChanged;
                EditorGUI.showMixedValue = IsMixedElement(states, parameterIndex, elementIndex);
                EditorGUI.BeginChangeCheck();
                try
                {
                    updatedElement = DrawElementField(elementLabel, elementType, elementValue);
                }
                finally
                {
                    elementChanged = EditorGUI.EndChangeCheck();
                }

                if (elementChanged)
                {
                    ApplyNewElement(states, parameterIndex, elementIndex, updatedElement);
                    anyChanged = true;
                }
            }

            return anyChanged;
        }

        private static object DrawElementField(
            GUIContent label,
            Type elementType,
            object elementValue
        )
        {
            if (elementType == typeof(int))
            {
                int value = elementValue is int integer ? integer : 0;
                return EditorGUILayout.IntField(label, value);
            }

            if (elementType == typeof(float))
            {
                float value = elementValue is float single ? single : 0f;
                return EditorGUILayout.FloatField(label, value);
            }

            if (elementType == typeof(string))
            {
                string value = elementValue as string ?? string.Empty;
                return EditorGUILayout.TextField(label, value);
            }

            if (elementType.IsEnum)
            {
                Enum enumValue = elementValue as Enum;
                return EditorGUILayout.EnumPopup(
                    label,
                    enumValue ?? (Enum)Enum.ToObject(elementType, 0)
                );
            }

            if (typeof(UnityEngine.Object).IsAssignableFrom(elementType))
            {
                UnityEngine.Object value = elementValue as UnityEngine.Object;
                return EditorGUILayout.ObjectField(label, value, elementType, true);
            }

            return EditorGUILayout.TextField(
                label,
                elementValue != null ? elementValue.ToString() : string.Empty
            );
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

        private static bool IsMixedElement(
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex
        )
        {
            if (states[0].Parameters[parameterIndex].CurrentValue is not Array baseline)
            {
                return false;
            }

            int statesLength = states.Length;
            for (int index = 1; index < statesLength; ++index)
            {
                if (
                    states[index].Parameters[parameterIndex].CurrentValue is Array array
                    && elementIndex < array.Length
                    && !ElementsEqual(baseline, array, elementIndex)
                )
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

        private static bool DrawsCompositeComponents(Type parameterType)
        {
            return parameterType == typeof(Vector2)
                || parameterType == typeof(Vector3)
                || parameterType == typeof(Vector4)
                || parameterType == typeof(Rect)
                || parameterType == typeof(Bounds)
                || parameterType == typeof(Quaternion);
        }

        private static bool DrawCompositeComponents(
            WButtonMethodState[] states,
            int parameterIndex,
            GUIContent label
        )
        {
            WButtonParameterState[] parameterStates = CollectParameterStates(
                states,
                parameterIndex
            );
            Type parameterType = parameterStates[0].Metadata.ParameterType;
            EditorGUILayout.PrefixLabel(label);
            GUIContent[] componentLabels = ResolveComponentLabels(parameterType);
            Func<object, int, float> readComponent = ResolveComponentReader(parameterType);
            bool anyChanged = false;
            for (int component = 0; component < componentLabels.Length; ++component)
            {
                float value = readComponent(parameterStates[0].CurrentValue, component);
                EditorGUI.showMixedValue = ComponentsDiffer(parameterStates, component);
                EditorGUI.BeginChangeCheck();
                float updated = EditorGUILayout.FloatField(componentLabels[component], value);
                bool changed = EditorGUI.EndChangeCheck();
                EditorGUI.showMixedValue = false;
                if (!changed)
                {
                    continue;
                }

                ApplyComponentEdit(parameterStates, component, updated);
                anyChanged = true;
            }

            return anyChanged;
        }

        private static WButtonParameterState[] CollectParameterStates(
            WButtonMethodState[] states,
            int parameterIndex
        )
        {
            WButtonParameterState[] parameterStates = new WButtonParameterState[states.Length];
            for (int index = 0; index < states.Length; ++index)
            {
                parameterStates[index] = states[index].Parameters[parameterIndex];
            }

            return parameterStates;
        }

        private static GUIContent[] CreateComponentLabels(params string[] labels)
        {
            GUIContent[] created = new GUIContent[labels.Length];
            for (int index = 0; index < labels.Length; ++index)
            {
                created[index] = new GUIContent(labels[index]);
            }

            return created;
        }

        private static GUIContent[] ResolveComponentLabels(Type parameterType)
        {
            if (parameterType == typeof(Vector2))
            {
                return Vector2ComponentLabels;
            }

            if (parameterType == typeof(Vector3))
            {
                return Vector3ComponentLabels;
            }

            if (parameterType == typeof(Vector4))
            {
                return Vector4ComponentLabels;
            }

            if (parameterType == typeof(Rect))
            {
                return RectComponentLabels;
            }

            if (parameterType == typeof(Bounds))
            {
                return BoundsComponentLabels;
            }

            return QuaternionComponentLabels;
        }

        private static Func<object, int, float> ResolveComponentReader(Type parameterType)
        {
            if (parameterType == typeof(Vector2))
            {
                return ReadVector2Component;
            }

            if (parameterType == typeof(Vector3))
            {
                return ReadVector3Component;
            }

            if (parameterType == typeof(Vector4))
            {
                return ReadVector4Component;
            }

            if (parameterType == typeof(Rect))
            {
                return ReadRectComponent;
            }

            if (parameterType == typeof(Bounds))
            {
                return ReadBoundsComponent;
            }

            return ReadQuaternionComponent;
        }

        private static Func<object, int, float, object> ResolveComponentWriter(Type parameterType)
        {
            if (parameterType == typeof(Vector2))
            {
                return WriteVector2Component;
            }

            if (parameterType == typeof(Vector3))
            {
                return WriteVector3Component;
            }

            if (parameterType == typeof(Vector4))
            {
                return WriteVector4Component;
            }

            if (parameterType == typeof(Rect))
            {
                return WriteRectComponent;
            }

            if (parameterType == typeof(Bounds))
            {
                return WriteBoundsComponent;
            }

            return WriteQuaternionComponent;
        }

        private static float ReadVector2Component(object value, int component)
        {
            Vector2 vector = value is Vector2 read ? read : Vector2.zero;
            if (component == 0)
            {
                return vector.x;
            }

            return vector.y;
        }

        private static object WriteVector2Component(object value, int component, float updated)
        {
            Vector2 vector = value is Vector2 read ? read : Vector2.zero;
            if (component == 0)
            {
                vector.x = updated;
            }
            else
            {
                vector.y = updated;
            }

            return vector;
        }

        private static float ReadVector3Component(object value, int component)
        {
            Vector3 vector = value is Vector3 read ? read : Vector3.zero;
            return ReadAxis(vector, component);
        }

        private static object WriteVector3Component(object value, int component, float updated)
        {
            Vector3 vector = value is Vector3 read ? read : Vector3.zero;
            WriteAxis(ref vector, component, updated);
            return vector;
        }

        private static float ReadVector4Component(object value, int component)
        {
            Vector4 vector = value is Vector4 read ? read : Vector4.zero;
            if (component == 0)
            {
                return vector.x;
            }

            if (component == 1)
            {
                return vector.y;
            }

            if (component == 2)
            {
                return vector.z;
            }

            return vector.w;
        }

        private static object WriteVector4Component(object value, int component, float updated)
        {
            Vector4 vector = value is Vector4 read ? read : Vector4.zero;
            if (component == 0)
            {
                vector.x = updated;
            }
            else if (component == 1)
            {
                vector.y = updated;
            }
            else if (component == 2)
            {
                vector.z = updated;
            }
            else
            {
                vector.w = updated;
            }

            return vector;
        }

        private static float ReadRectComponent(object value, int component)
        {
            Rect rect = value is Rect read ? read : new Rect();
            if (component == 0)
            {
                return rect.x;
            }

            if (component == 1)
            {
                return rect.y;
            }

            if (component == 2)
            {
                return rect.width;
            }

            return rect.height;
        }

        private static object WriteRectComponent(object value, int component, float updated)
        {
            Rect rect = value is Rect read ? read : new Rect();
            if (component == 0)
            {
                rect.x = updated;
            }
            else if (component == 1)
            {
                rect.y = updated;
            }
            else if (component == 2)
            {
                rect.width = updated;
            }
            else
            {
                rect.height = updated;
            }

            return rect;
        }

        private static float ReadBoundsComponent(object value, int component)
        {
            Bounds bounds = value is Bounds read ? read : new Bounds();
            return ReadAxis(
                component < 3 ? bounds.center : bounds.extents,
                component < 3 ? component : component - 3
            );
        }

        private static object WriteBoundsComponent(object value, int component, float updated)
        {
            Bounds bounds = value is Bounds read ? read : new Bounds();
            Vector3 axis = component < 3 ? bounds.center : bounds.extents;
            WriteAxis(ref axis, component < 3 ? component : component - 3, updated);
            if (component < 3)
            {
                bounds.center = axis;
            }
            else
            {
                bounds.extents = axis;
            }

            return bounds;
        }

        private static float ReadQuaternionComponent(object value, int component)
        {
            Quaternion quaternion = value is Quaternion read ? read : Quaternion.identity;
            if (component == 0)
            {
                return quaternion.x;
            }

            if (component == 1)
            {
                return quaternion.y;
            }

            if (component == 2)
            {
                return quaternion.z;
            }

            return quaternion.w;
        }

        private static object WriteQuaternionComponent(object value, int component, float updated)
        {
            Quaternion quaternion = value is Quaternion read ? read : Quaternion.identity;
            if (component == 0)
            {
                quaternion.x = updated;
            }
            else if (component == 1)
            {
                quaternion.y = updated;
            }
            else if (component == 2)
            {
                quaternion.z = updated;
            }
            else
            {
                quaternion.w = updated;
            }

            // Components are edited independently, so each write normalizes to keep the value a valid rotation.
            return quaternion.normalized;
        }

        private static float ReadAxis(Vector3 vector, int component)
        {
            if (component == 0)
            {
                return vector.x;
            }

            if (component == 1)
            {
                return vector.y;
            }

            return vector.z;
        }

        private static void WriteAxis(ref Vector3 vector, int component, float updated)
        {
            if (component == 0)
            {
                vector.x = updated;
            }
            else if (component == 1)
            {
                vector.y = updated;
            }
            else
            {
                vector.z = updated;
            }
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
