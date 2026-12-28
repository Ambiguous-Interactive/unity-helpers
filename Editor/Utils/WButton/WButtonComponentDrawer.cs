// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils.WButton
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEditor;
    using UnityEngine;

    /*
        Draws a vector-like argument of several targets with one field per component, because Unity's own
        fields report only that something changed. An edit writes that component and keeps the others.
    */
    internal static class WButtonComponentDrawer
    {
        internal const int WholeValue = -1;

        private const float ComponentLabelWidth = 13f;
        private const float ComponentSpacing = 4f;

        private static readonly GUIContent BlankLabel = new(" ");
        private static readonly GUIContent[] VectorLabels =
        {
            new("X"),
            new("Y"),
            new("Z"),
            new("W"),
        };
        private static readonly GUIContent[] RectLabels =
        {
            new("X"),
            new("Y"),
            new("W"),
            new("H"),
        };
        private static readonly GUIContent[] BoundsRows = { new("Center"), new("Extents") };

        private static readonly Dictionary<Type, Layout> Layouts = new()
        {
            [typeof(Vector2)] = new Layout(
                Vector2.zero,
                2,
                static (value, index) => ((Vector2)value)[index],
                static (value, index, component) =>
                {
                    Vector2 vector = (Vector2)value;
                    vector[index] = (float)component;
                    return vector;
                }
            ),
            [typeof(Vector3)] = new Layout(
                Vector3.zero,
                3,
                static (value, index) => ((Vector3)value)[index],
                static (value, index, component) =>
                {
                    Vector3 vector = (Vector3)value;
                    vector[index] = (float)component;
                    return vector;
                }
            ),
            [typeof(Vector4)] = new Layout(
                Vector4.zero,
                4,
                static (value, index) => ((Vector4)value)[index],
                static (value, index, component) =>
                {
                    Vector4 vector = (Vector4)value;
                    vector[index] = (float)component;
                    return vector;
                }
            ),
            [typeof(Vector2Int)] = new Layout(
                Vector2Int.zero,
                2,
                static (value, index) => ((Vector2Int)value)[index],
                static (value, index, component) =>
                {
                    Vector2Int vector = (Vector2Int)value;
                    vector[index] = (int)component;
                    return vector;
                }
            )
            {
                IsInteger = true,
            },
            [typeof(Vector3Int)] = new Layout(
                Vector3Int.zero,
                3,
                static (value, index) => ((Vector3Int)value)[index],
                static (value, index, component) =>
                {
                    Vector3Int vector = (Vector3Int)value;
                    vector[index] = (int)component;
                    return vector;
                }
            )
            {
                IsInteger = true,
            },
            // Each target's rotation is normalized after an edit, as it is for a single selection.
            [typeof(Quaternion)] = new Layout(
                Quaternion.identity,
                4,
                static (value, index) => ((Quaternion)value)[index],
                static (value, index, component) =>
                {
                    Quaternion rotation = (Quaternion)value;
                    rotation[index] = (float)component;
                    return rotation.normalized;
                }
            ),
            [typeof(Rect)] = new Layout(
                new Rect(),
                2,
                static (value, index) => ToVector((Rect)value)[index],
                static (value, index, component) =>
                {
                    Vector4 vector = ToVector((Rect)value);
                    vector[index] = (float)component;
                    return new Rect(vector.x, vector.y, vector.z, vector.w);
                }
            )
            {
                Labels = RectLabels,
                Rows = 2,
            },
            [typeof(Bounds)] = new Layout(
                new Bounds(),
                3,
                static (value, index) =>
                {
                    Bounds bounds = (Bounds)value;
                    return index < 3 ? bounds.center[index] : bounds.extents[index - 3];
                },
                static (value, index, component) =>
                {
                    Bounds bounds = (Bounds)value;
                    Vector3 center = bounds.center;
                    Vector3 extents = bounds.extents;
                    if (index < 3)
                    {
                        center[index] = (float)component;
                    }
                    else
                    {
                        extents[index - 3] = (float)component;
                    }

                    return new Bounds { center = center, extents = extents };
                }
            )
            {
                RowLabels = BoundsRows,
                Rows = 2,
            },
        };

        internal static bool TryGetDefault(Type type, out object defaultValue)
        {
            if (Layouts.TryGetValue(type, out Layout layout))
            {
                defaultValue = layout.DefaultValue;
                return true;
            }

            defaultValue = null;
            return false;
        }

        internal static bool Draw(
            GUIContent label,
            Type type,
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex
        )
        {
            if (!Layouts.TryGetValue(type, out Layout layout))
            {
                return false;
            }

            int incomingIndent = EditorGUI.indentLevel;
            float incomingLabelWidth = EditorGUIUtility.labelWidth;
            bool anyChanged = false;
            EditorGUI.showMixedValue = false;
            try
            {
                if (layout.RowLabels != null)
                {
                    EditorGUILayout.LabelField(label);
                    EditorGUI.indentLevel = incomingIndent + 1;
                }

                int rowIndent = EditorGUI.indentLevel;
                int rows = layout.Rows;
                for (int row = 0; row < rows; ++row)
                {
                    GUIContent rowLabel =
                        layout.RowLabels != null ? layout.RowLabels[row]
                        : row < 1 ? label
                        : BlankLabel;
                    EditorGUI.indentLevel = rowIndent;
                    EditorGUIUtility.labelWidth = incomingLabelWidth;
                    EditorGUI.showMixedValue = false;
                    Rect fields = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), rowLabel);
                    EditorGUI.indentLevel = 0;
                    EditorGUIUtility.labelWidth = ComponentLabelWidth;
                    if (DrawRow(fields, row, type, layout, states, parameterIndex, elementIndex))
                    {
                        anyChanged = true;
                    }
                }
            }
            finally
            {
                EditorGUI.indentLevel = incomingIndent;
                EditorGUIUtility.labelWidth = incomingLabelWidth;
            }

            return anyChanged;
        }

        internal static bool IsMixed(
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex,
            Type type,
            int component
        )
        {
            if (
                !Layouts.TryGetValue(type, out Layout layout)
                || !TryRead(states[0], parameterIndex, elementIndex, layout, out object primary)
            )
            {
                return false;
            }

            double baseline = layout.Read(primary, component);
            int statesLength = states.Length;
            for (int index = 1; index < statesLength; ++index)
            {
                if (
                    TryRead(states[index], parameterIndex, elementIndex, layout, out object value)
                    && !baseline.Equals(layout.Read(value, component))
                )
                {
                    return true;
                }
            }

            return false;
        }

        internal static void ApplyNewComponent(
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex,
            Type type,
            int component,
            double newComponent
        )
        {
            if (!Layouts.TryGetValue(type, out Layout layout))
            {
                return;
            }

            foreach (WButtonMethodState state in states)
            {
                if (!TryRead(state, parameterIndex, elementIndex, layout, out object value))
                {
                    continue;
                }

                WButtonParameterState parameter = state.Parameters[parameterIndex];
                object updated = layout.Write(value, component, newComponent);
                if (elementIndex < 0)
                {
                    parameter.CurrentValue = updated;
                }
                else if (parameter.CurrentValue is Array array)
                {
                    array.SetValue(updated, elementIndex);
                }
            }
        }

        private static bool DrawRow(
            Rect fields,
            int row,
            Type type,
            Layout layout,
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex
        )
        {
            bool anyChanged = false;
            int columns = layout.Columns;
            float pitch = (fields.width + ComponentSpacing) / columns;
            for (int column = 0; column < columns; ++column)
            {
                int component = row * columns + column;
                if (!TryRead(states[0], parameterIndex, elementIndex, layout, out object primary))
                {
                    break;
                }

                double updated = layout.Read(primary, component);
                Rect field = new(
                    fields.x + pitch * column,
                    fields.y,
                    pitch - ComponentSpacing,
                    fields.height
                );
                GUIContent label = layout.Labels[layout.RowLabels != null ? column : component];
                bool changed;
                EditorGUI.showMixedValue = IsMixed(
                    states,
                    parameterIndex,
                    elementIndex,
                    type,
                    component
                );
                EditorGUI.BeginChangeCheck();
                try
                {
                    updated = layout.IsInteger
                        ? (double)EditorGUI.IntField(field, label, (int)updated)
                        : EditorGUI.FloatField(field, label, (float)updated);
                }
                finally
                {
                    changed = EditorGUI.EndChangeCheck();
                }

                if (changed)
                {
                    ApplyNewComponent(
                        states,
                        parameterIndex,
                        elementIndex,
                        type,
                        component,
                        updated
                    );
                    anyChanged = true;
                }
            }

            return anyChanged;
        }

        private static bool TryRead(
            WButtonMethodState state,
            int parameterIndex,
            int elementIndex,
            Layout layout,
            out object value
        )
        {
            object current = state.Parameters[parameterIndex].CurrentValue;
            if (elementIndex < 0)
            {
                value = current ?? layout.DefaultValue;
                return true;
            }

            if (current is Array array && elementIndex < array.Length)
            {
                value = array.GetValue(elementIndex);
                return true;
            }

            value = null;
            return false;
        }

        private static Vector4 ToVector(Rect rect)
        {
            return new Vector4(rect.x, rect.y, rect.width, rect.height);
        }

        private sealed class Layout
        {
            internal object DefaultValue { get; }

            internal int Columns { get; }

            internal int Rows { get; set; } = 1;

            internal bool IsInteger { get; set; }

            internal GUIContent[] Labels { get; set; } = VectorLabels;

            internal GUIContent[] RowLabels { get; set; }

            internal Func<object, int, double> Read { get; }

            internal Func<object, int, double, object> Write { get; }

            internal Layout(
                object defaultValue,
                int columns,
                Func<object, int, double> read,
                Func<object, int, double, object> write
            )
            {
                DefaultValue = defaultValue;
                Columns = columns;
                Read = read;
                Write = write;
            }
        }
    }
#endif
}
