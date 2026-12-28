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
        private const float NarrowRowLabelWidth = 60f;

        // Unity gives a pair of components the width that it gives two of three.
        private const int ColumnsForPairs = 3;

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
        private static readonly GUIContent[] BoundsIntRows = { new("Position"), new("Size") };

        private static readonly Dictionary<Type, Layout> Layouts = new()
        {
            [typeof(Vector2)] = new Layout<Vector2>(
                Vector2.zero,
                2,
                static (vector, index) => vector[index],
                static (vector, index, component) =>
                {
                    vector[index] = (float)component;
                    return vector;
                }
            ),
            [typeof(Vector3)] = new Layout<Vector3>(
                Vector3.zero,
                3,
                static (vector, index) => vector[index],
                static (vector, index, component) =>
                {
                    vector[index] = (float)component;
                    return vector;
                }
            ),
            [typeof(Vector4)] = new Layout<Vector4>(
                Vector4.zero,
                4,
                static (vector, index) => vector[index],
                static (vector, index, component) =>
                {
                    vector[index] = (float)component;
                    return vector;
                }
            ),
            [typeof(Vector2Int)] = new Layout<Vector2Int>(
                Vector2Int.zero,
                2,
                static (vector, index) => vector[index],
                static (vector, index, component) =>
                {
                    vector[index] = (int)component;
                    return vector;
                }
            )
            {
                IsInteger = true,
            },
            [typeof(Vector3Int)] = new Layout<Vector3Int>(
                Vector3Int.zero,
                3,
                static (vector, index) => vector[index],
                static (vector, index, component) =>
                {
                    vector[index] = (int)component;
                    return vector;
                }
            )
            {
                IsInteger = true,
            },
            // Each target's rotation is normalized after an edit, as it is for a single selection.
            [typeof(Quaternion)] = new Layout<Quaternion>(
                Quaternion.identity,
                4,
                static (rotation, index) => rotation[index],
                static (rotation, index, component) =>
                {
                    rotation[index] = (float)component;
                    return rotation.normalized;
                }
            ),
            [typeof(Rect)] = new Layout<Rect>(
                new Rect(),
                2,
                static (rect, index) => ToVector(rect)[index],
                static (rect, index, component) =>
                {
                    Vector4 vector = ToVector(rect);
                    vector[index] = (float)component;
                    return new Rect(vector.x, vector.y, vector.z, vector.w);
                }
            )
            {
                Labels = RectLabels,
                Rows = 2,
            },
            [typeof(RectInt)] = new Layout<RectInt>(
                new RectInt(),
                2,
                static (rect, index) => index < 2 ? rect.position[index] : rect.size[index - 2],
                static (rect, index, component) =>
                {
                    Vector2Int position = rect.position;
                    Vector2Int size = rect.size;
                    if (index < 2)
                    {
                        position[index] = (int)component;
                    }
                    else
                    {
                        size[index - 2] = (int)component;
                    }

                    return new RectInt(position, size);
                }
            )
            {
                IsInteger = true,
                Labels = RectLabels,
                Rows = 2,
            },
            [typeof(Bounds)] = new Layout<Bounds>(
                new Bounds(),
                3,
                static (bounds, index) =>
                    index < 3 ? bounds.center[index] : bounds.extents[index - 3],
                static (bounds, index, component) =>
                {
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
            [typeof(BoundsInt)] = new Layout<BoundsInt>(
                new BoundsInt(),
                3,
                static (bounds, index) =>
                    index < 3 ? bounds.position[index] : bounds.size[index - 3],
                static (bounds, index, component) =>
                {
                    Vector3Int position = bounds.position;
                    Vector3Int size = bounds.size;
                    if (index < 3)
                    {
                        position[index] = (int)component;
                    }
                    else
                    {
                        size[index - 3] = (int)component;
                    }

                    return new BoundsInt(position, size);
                }
            )
            {
                IsInteger = true,
                RowLabels = BoundsIntRows,
                Rows = 2,
            },
        };

        internal static bool HasComponents(Type type)
        {
            return Layouts.ContainsKey(type);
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
            bool wideMode = EditorGUIUtility.wideMode;
            bool anyChanged = false;
            EditorGUI.showMixedValue = false;
            try
            {
                if (layout.RowLabels != null || !wideMode)
                {
                    EditorGUILayout.LabelField(label);
                    EditorGUI.indentLevel = incomingIndent + 1;
                }

                int rowIndent = EditorGUI.indentLevel;
                int rows = layout.Rows;
                for (int row = 0; row < rows; ++row)
                {
                    EditorGUI.indentLevel = rowIndent;
                    EditorGUIUtility.labelWidth = incomingLabelWidth;
                    EditorGUI.showMixedValue = false;
                    Rect fields = EditorGUILayout.GetControlRect();
                    if (layout.RowLabels != null)
                    {
                        if (!wideMode)
                        {
                            EditorGUIUtility.labelWidth =
                                EditorGUI.IndentedRect(fields).x - fields.x + NarrowRowLabelWidth;
                        }

                        fields = EditorGUI.PrefixLabel(fields, layout.RowLabels[row]);
                    }
                    else if (wideMode)
                    {
                        fields = EditorGUI.PrefixLabel(fields, row < 1 ? label : BlankLabel);
                    }
                    else
                    {
                        fields = EditorGUI.IndentedRect(fields);
                    }

                    EditorGUI.indentLevel = 0;
                    EditorGUIUtility.labelWidth = ComponentLabelWidth;
                    if (DrawRow(fields, row, layout, states, parameterIndex, elementIndex))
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
            return Layouts.TryGetValue(type, out Layout layout)
                && layout.TryRead(
                    states[0].Parameters[parameterIndex],
                    elementIndex,
                    component,
                    out double baseline
                )
                && IsMixed(states, parameterIndex, elementIndex, layout, component, baseline);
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
            if (Layouts.TryGetValue(type, out Layout layout))
            {
                Write(states, parameterIndex, elementIndex, layout, component, newComponent);
            }
        }

        private static bool DrawRow(
            Rect fields,
            int row,
            Layout layout,
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex
        )
        {
            bool anyChanged = false;
            int columns = layout.Columns;
            int widthColumns =
                columns < ColumnsForPairs && EditorGUIUtility.wideMode ? ColumnsForPairs : columns;
            float pitch = (fields.width + ComponentSpacing) / widthColumns;
            for (int column = 0; column < columns; ++column)
            {
                int component = row * columns + column;
                if (
                    !layout.TryRead(
                        states[0].Parameters[parameterIndex],
                        elementIndex,
                        component,
                        out double updated
                    )
                )
                {
                    break;
                }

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
                    layout,
                    component,
                    updated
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
                    Write(states, parameterIndex, elementIndex, layout, component, updated);
                    anyChanged = true;
                }
            }

            return anyChanged;
        }

        private static bool IsMixed(
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex,
            Layout layout,
            int component,
            double baseline
        )
        {
            int statesLength = states.Length;
            for (int index = 1; index < statesLength; ++index)
            {
                WButtonParameterState state = states[index].Parameters[parameterIndex];
                if (
                    layout.TryRead(state, elementIndex, component, out double value)
                    && !baseline.Equals(value)
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static void Write(
            WButtonMethodState[] states,
            int parameterIndex,
            int elementIndex,
            Layout layout,
            int component,
            double newComponent
        )
        {
            foreach (WButtonMethodState state in states)
            {
                layout.Write(
                    state.Parameters[parameterIndex],
                    elementIndex,
                    component,
                    newComponent
                );
            }
        }

        private static Vector4 ToVector(Rect rect)
        {
            return new Vector4(rect.x, rect.y, rect.width, rect.height);
        }

        private abstract class Layout
        {
            internal int Columns { get; }

            internal int Rows { get; set; } = 1;

            internal bool IsInteger { get; set; }

            internal GUIContent[] Labels { get; set; } = VectorLabels;

            internal GUIContent[] RowLabels { get; set; }

            protected Layout(int columns)
            {
                Columns = columns;
            }

            internal abstract bool TryRead(
                WButtonParameterState state,
                int elementIndex,
                int component,
                out double value
            );

            internal abstract void Write(
                WButtonParameterState state,
                int elementIndex,
                int component,
                double newComponent
            );
        }

        // Typed access keeps array elements unboxed, because every field reads them on every event.
        private sealed class Layout<T> : Layout
            where T : struct
        {
            private readonly T _defaultValue;
            private readonly Func<T, int, double> _read;
            private readonly Func<T, int, double, T> _write;

            internal Layout(
                T defaultValue,
                int columns,
                Func<T, int, double> read,
                Func<T, int, double, T> write
            )
                : base(columns)
            {
                _defaultValue = defaultValue;
                _read = read;
                _write = write;
            }

            internal override bool TryRead(
                WButtonParameterState state,
                int elementIndex,
                int component,
                out double value
            )
            {
                if (elementIndex < 0)
                {
                    value = _read(
                        state.CurrentValue is T current ? current : _defaultValue,
                        component
                    );
                    return true;
                }

                if (state.CurrentValue is T[] array && elementIndex < array.Length)
                {
                    value = _read(array[elementIndex], component);
                    return true;
                }

                value = 0d;
                return false;
            }

            internal override void Write(
                WButtonParameterState state,
                int elementIndex,
                int component,
                double newComponent
            )
            {
                if (elementIndex < 0)
                {
                    T current = state.CurrentValue is T value ? value : _defaultValue;
                    state.CurrentValue = _write(current, component, newComponent);
                }
                else if (state.CurrentValue is T[] array && elementIndex < array.Length)
                {
                    array[elementIndex] = _write(array[elementIndex], component, newComponent);
                }
            }
        }
    }
#endif
}
