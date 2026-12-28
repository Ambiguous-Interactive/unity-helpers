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
            int primaryParametersLength = primaryParameters.Length;
            for (int parameterIndex = 0; parameterIndex < primaryParametersLength; ++parameterIndex)
            {
                WButtonParameterState primaryState = primaryParameters[parameterIndex];
                WButtonParameterMetadata metadata = primaryState.Metadata;
                if (metadata.IsCancellationToken)
                {
                    continue;
                }

                GUIContent label = GetParameterLabel(metadata);
                if (1 < states.Length && DrawsCompositeComponents(metadata.ParameterType))
                {
                    if (DrawCompositeComponents(states, parameterIndex, label))
                    {
                        anyChanged = true;
                    }

                    continue;
                }

                bool mixedValue = IsMixedValue(states, parameterIndex);

                EditorGUI.showMixedValue = mixedValue;
                EditorGUI.BeginChangeCheck();
                object newValue = DrawParameterField(label, metadata, states, parameterIndex);
                bool changed = EditorGUI.EndChangeCheck();
                EditorGUI.showMixedValue = false;

                if (changed)
                {
                    ApplyNewValue(states, parameterIndex, newValue);
                    anyChanged = true;
                }
            }

            return anyChanged;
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

        private static object DrawParameterField(
            GUIContent label,
            WButtonParameterMetadata metadata,
            WButtonMethodState[] states,
            int parameterIndex
        )
        {
            WButtonParameterState primaryState = states[0].Parameters[parameterIndex];
            object currentValue = primaryState.CurrentValue;
            Type parameterType = metadata.ParameterType;
            Type nullableUnderlying = Nullable.GetUnderlyingType(parameterType);
            bool isNullable = nullableUnderlying != null;
            Type effectiveType = nullableUnderlying ?? parameterType;

            if (isNullable)
            {
                bool isNull = currentValue == null;
                string nullKey = label.text;
                // Captured cache factories allocate on every repaint, including hits; plain main-thread lookup avoids that cost.
                if (!NullableLabelCache.TryGetValue(nullKey, out GUIContent nullLabel))
                {
                    nullLabel = new GUIContent($"{label.text} (Null)", label.tooltip);
                    NullableLabelCache[nullKey] = nullLabel;
                }
                bool newIsNull = EditorGUILayout.Toggle(nullLabel, isNull);
                if (newIsNull)
                {
                    SetNull(states, parameterIndex);
                    return null;
                }

                if (
                    currentValue == null
                    && WButtonValueUtility.TryCreateInstance(effectiveType, out object createdValue)
                )
                {
                    currentValue = createdValue;
                }
            }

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

            if (effectiveType.IsArray)
            {
                return DrawArrayField(label, effectiveType, states, parameterIndex);
            }

            return DrawJsonField(label, states, parameterIndex, currentValue);
        }

        private static object DrawArrayField(
            GUIContent label,
            Type arrayType,
            WButtonMethodState[] states,
            int parameterIndex
        )
        {
            WButtonParameterState primaryState = states[0].Parameters[parameterIndex];
            Array value = primaryState.CurrentValue as Array;
            Type elementType = arrayType.GetElementType() ?? typeof(object);
            int currentLength = value?.Length ?? 0;

            EditorGUILayout.LabelField(label, WButtonStyles.ArrayHeaderStyle);

            // Element fields open object pickers, and Unity unwinds those with GUIUtility.ExitGUI().
            using IndentLevelScope indentScope = IndentLevelScope.Indent();

            int updatedLength = EditorGUILayout.IntField(
                SizeContent,
                currentLength < 0 ? 0 : currentLength
            );
            if (updatedLength < 0)
            {
                updatedLength = 0;
            }

            if (updatedLength != currentLength)
            {
                value = Array.CreateInstance(elementType, updatedLength);
                primaryState.CurrentValue = value;
                int statesLength = states.Length;
                for (int targetIndex = 1; targetIndex < statesLength; ++targetIndex)
                {
                    WButtonParameterState targetState = states[targetIndex].Parameters[
                        parameterIndex
                    ];
                    targetState.CurrentValue = Array.CreateInstance(elementType, updatedLength);
                }
            }

            if (value != null)
            {
                int valueLength = value.Length;
                for (int elementIndex = 0; elementIndex < valueLength; ++elementIndex)
                {
                    object elementValue = value.GetValue(elementIndex);
                    GUIContent elementLabel = ElementLabelCache.GetOrAdd(
                        elementIndex,
                        static idx => new GUIContent($"Element {idx}")
                    );
                    EditorGUI.BeginChangeCheck();
                    object updatedElement = DrawElementField(
                        elementLabel,
                        elementType,
                        elementValue
                    );
                    if (EditorGUI.EndChangeCheck())
                    {
                        value.SetValue(updatedElement, elementIndex);
                        int statesLength2 = states.Length;
                        for (int targetIndex = 1; targetIndex < statesLength2; ++targetIndex)
                        {
                            WButtonParameterState targetState = states[targetIndex].Parameters[
                                parameterIndex
                            ];
                            if (
                                targetState.CurrentValue is not Array targetArray
                                || targetArray.Length != value.Length
                            )
                            {
                                targetArray = Array.CreateInstance(elementType, value.Length);
                                targetState.CurrentValue = targetArray;
                            }
                            targetArray.SetValue(
                                WButtonValueUtility.CloneValue(updatedElement),
                                elementIndex
                            );
                        }
                    }
                }
            }

            return primaryState.CurrentValue;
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

        private static object DrawJsonField(
            GUIContent label,
            WButtonMethodState[] states,
            int parameterIndex,
            object currentValue
        )
        {
            string fallback = states[0].Parameters[parameterIndex].JsonFallback ?? string.Empty;
            string updated = EditorGUILayout.TextField(label, fallback);
            foreach (WButtonMethodState state in states)
            {
                WButtonParameterState parameterState = state.Parameters[parameterIndex];
                parameterState.JsonFallback = updated;
            }

            return currentValue;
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

        private static void SetNull(WButtonMethodState[] states, int parameterIndex)
        {
            foreach (WButtonMethodState inputState in states)
            {
                WButtonParameterState state = inputState.Parameters[parameterIndex];
                state.CurrentValue = null;
            }
        }

        private static bool IsMixedValue(WButtonMethodState[] states, int parameterIndex)
        {
            if (states.Length <= 1)
            {
                return false;
            }

            object baseline = states[0].Parameters[parameterIndex].CurrentValue;
            int statesLength = states.Length;
            for (int index = 1; index < statesLength; ++index)
            {
                object value = states[index].Parameters[parameterIndex].CurrentValue;
                if (!WButtonValueUtility.ValuesEqual(baseline, value))
                {
                    return true;
                }
            }

            return false;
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
