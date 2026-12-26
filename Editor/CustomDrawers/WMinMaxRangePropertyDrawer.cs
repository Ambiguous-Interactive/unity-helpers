// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.CustomDrawers
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers.Utils;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Draws <see cref="WMinMaxRangeAttribute"/> fields on one line: label, lower end, slider, upper end.
    /// </summary>
    [CustomPropertyDrawer(typeof(WMinMaxRangeAttribute))]
    public sealed class WMinMaxRangePropertyDrawer : PropertyDrawer
    {
        internal const string WrongTypeMessage =
            "[WMinMaxRange] works on Vector2 and Vector2Int fields.";
        internal const string BoundsMessage =
            "The bounds and span of [WMinMaxRange] must be finite.";
        internal const string WholeBoundsMessage =
            "For Vector2Int, [WMinMaxRange] needs finite bounds that include a 32-bit integer.";

        private const float NumberWidth = 50f;
        private const float MinSliderWidth = 30f;
        private const float Spacing = 4f;

        // A drawer may serve multiple fields. Only the slider that captured the press owns this origin.
        private int _dragControl;
        private (float position, double value) _dragStart;

        /// <summary>
        /// Width of each number field. Without room for a slider the two fields share the line.
        /// </summary>
        internal static float GetNumberWidth(float lineWidth)
        {
            float withSlider = 2f * (NumberWidth + Spacing) + MinSliderWidth;
            return withSlider <= lineWidth
                ? NumberWidth
                : Mathf.Max(0f, (lineWidth - Spacing) * 0.5f);
        }

        /// <summary>
        /// Intersects the attribute bounds with the values the field can store.
        /// </summary>
        internal static bool TryGetBounds(
            WMinMaxRangeAttribute range,
            bool whole,
            out double lower,
            out double upper
        )
        {
            if (!WallMath.IsFinite(range.Min) || !WallMath.IsFinite(range.Max))
            {
                lower = default;
                upper = default;
                return false;
            }

            lower = whole ? Math.Max(int.MinValue, Math.Ceiling(range.Min)) : range.Min;
            upper = whole ? Math.Min(int.MaxValue, Math.Floor(range.Max)) : range.Max;
            return lower <= upper && WallMath.IsFinite((float)(upper - lower));
        }

        /// <summary>
        /// Moves an edit inside the bounds, or returns NaN when the field has no usable range.
        /// </summary>
        internal static double Limit(WMinMaxRangeAttribute range, bool whole, double value)
        {
            if (!TryGetBounds(range, whole, out double lower, out double upper))
            {
                return double.NaN;
            }
            // Halves always go up. Math.Round would send them to the even number and change the length of a dragged range.
            double edited = whole ? Math.Floor(value + 0.5) : value;
            return Math.Max(lower, Math.Min(upper, edited));
        }

        /// <summary>
        /// Where the slider draws a saved value: inside its bounds, or at <paramref name="missing"/> for NaN.
        /// </summary>
        internal static float GetShown(double value, float min, float max, float missing)
        {
            return double.IsNaN(value) ? missing : Mathf.Clamp((float)value, min, max);
        }

        /// <summary>
        /// Unity changes a slider handle by adding its movement to a float. Work near zero
        /// so a narrow range far from zero can still move without rounding the other handle.
        /// </summary>
        internal static double GetSliderOrigin(double min, double max)
        {
            return 0d < min ? min
                : max < 0d ? max
                : 0d;
        }

        /// <summary>
        /// Returns the value that would be saved at this slider position.
        /// </summary>
        internal static double GetSliderValue(double min, double max, float position, bool whole)
        {
            double origin = GetSliderOrigin(min, max);
            // The slider returns the upper handle as lower + width, which can round short of a bound.
            float tolerance = (float)(max - min) * 2.5e-7f;
            if (position - (float)(min - origin) <= tolerance)
            {
                return min;
            }
            if ((float)(max - origin) - position <= tolerance)
            {
                return max;
            }

            double value = origin + position;
            return whole ? Math.Floor(value + 0.5d) : (float)value;
        }

        /// <summary>
        /// Writes one end as an edit does: inside the bounds, and the other end follows when the edit passes it.
        /// </summary>
        internal static void SetEnd(
            SerializedProperty property,
            WMinMaxRangeAttribute range,
            bool isLower,
            double value,
            bool fromSlider = false
        )
        {
            value = Limit(range, IsWhole(property), value);
            if (double.IsNaN(value))
            {
                return;
            }

            SerializedProperty other = GetEnd(property, !isLower);
            if (
                !other.hasMultipleDifferentValues
                && (!fromSlider || !GetEnd(property, isLower).hasMultipleDifferentValues)
            )
            {
                ApplyEnd(property, isLower, value, fromSlider);
                return;
            }

            ApplyToEach(property, (isLower, value, fromSlider), static (item, edit) =>
                ApplyEnd(item, edit.isLower, edit.value, edit.fromSlider)
            );
        }

        internal static void ApplySliderChange(
            SerializedProperty property,
            WMinMaxRangeAttribute range,
            (float lower, float upper) shown,
            (float lower, float upper) edited,
            (float position, double value)? dragStart = null
        )
        {
            bool whole = IsWhole(property);
            if (!TryGetBounds(range, whole, out double minimum, out double maximum))
            {
                return;
            }

            // Unity rebuilds the stationary handle from the slider width, which can introduce rounding drift.
            float noise = (float)(maximum - minimum) * 1e-5f;
            float lowerDelta = edited.lower - shown.lower;
            float upperDelta = edited.upper - shown.upper;
            double lowerValue = GetSliderValue(minimum, maximum, edited.lower, whole);
            double upperValue = GetSliderValue(minimum, maximum, edited.upper, whole);

            // Detect a drag between the handles before rounding can make just one end appear to move.
            float reconstructionError = (float)(maximum - minimum) * 1e-6f;
            if (Mathf.Abs(lowerDelta - upperDelta) <= reconstructionError)
            {
                if (noise < Mathf.Abs(lowerDelta))
                {
                    // Compute integer movement from the press. The float handle can lose low bits at each step.
                    double delta = (double)edited.lower - (dragStart?.position ?? shown.lower);
                    MoveRange(
                        property,
                        (minimum, maximum),
                        (lowerValue, upperValue),
                        whole ? Math.Floor(delta + 0.5d) : delta,
                        dragStart?.value
                    );
                }
                return;
            }

            bool movedLower =
                noise < Mathf.Abs(lowerDelta)
                && lowerValue != GetSliderValue(minimum, maximum, shown.lower, whole);
            bool movedUpper =
                noise < Mathf.Abs(upperDelta)
                && upperValue != GetSliderValue(minimum, maximum, shown.upper, whole);
            if (movedLower)
            {
                SetEnd(property, range, isLower: true, lowerValue, fromSlider: !movedUpper);
            }
            if (movedUpper)
            {
                SetEnd(property, range, isLower: false, upperValue, fromSlider: !movedLower);
            }
        }

        // Each selected range can have a different width or be saved in reverse.
        private static void ApplyToEach<T>(
            SerializedProperty property,
            T edit,
            Action<SerializedProperty, T> apply,
            Func<UnityEngine.Object[], string, T, T> constrain = null
        )
        {
            SerializedObject selection = property.serializedObject;
            string path = property.propertyPath;
            selection.ApplyModifiedProperties();
            UnityEngine.Object[] targets = selection.targetObjects;
            if (constrain != null)
            {
                edit = constrain(targets, path, edit);
            }

            foreach (UnityEngine.Object target in targets)
            {
                if (target == null)
                {
                    continue;
                }

                using SerializedObject single = new(target);
                SerializedProperty rangeProperty = single.FindProperty(path);
                if (rangeProperty != null)
                {
                    apply(rangeProperty, edit);
                    single.ApplyModifiedProperties();
                }
            }
            selection.Update();
        }

        private static void ApplyEnd(
            SerializedProperty property,
            bool isLower,
            double value,
            bool fromSlider
        )
        {
            SerializedProperty edited = GetEnd(property, isLower);
            SerializedProperty other = GetEnd(property, !isLower);
            double opposite = Read(other);
            if (fromSlider)
            {
                // The slider shows the ends in order, even when x is greater than y.
                double current = Read(edited);
                if (isLower ? opposite < current : current < opposite)
                {
                    opposite = current;
                    Write(other, opposite);
                }
            }
            Write(edited, value);
            if (isLower ? opposite < value : value < opposite)
            {
                Write(other, value);
            }
        }

        private static void MoveRange(
            SerializedProperty property,
            (double minimum, double maximum) bounds,
            (double lower, double upper) edited,
            double shift,
            double? originalStart
        )
        {
            (double minimum, double maximum) = bounds;
            (double start, double end) = VisibleRange(property, minimum, maximum);
            // Always reach an exact stop, even when the slider lost a unit of width.
            if (originalStart.HasValue && shift == 0d)
            {
                shift = originalStart.Value - start;
            }
            else if (edited.upper == maximum)
            {
                shift = maximum - end;
            }
            else if (edited.lower == minimum)
            {
                shift = minimum - start;
            }
            else if (originalStart.HasValue)
            {
                shift += originalStart.Value - start;
            }
            if (shift == 0d)
            {
                return;
            }

            if (!property.serializedObject.isEditingMultipleObjects)
            {
                shift = ConstrainShift(property, minimum, maximum, shift, (start, end));
                Shift(property, minimum, maximum, shift, (start, end));
                return;
            }

            ApplyToEach(
                property,
                (minimum, maximum, shift),
                static (item, edit) =>
                    Shift(
                        item,
                        edit.minimum,
                        edit.maximum,
                        edit.shift,
                        VisibleRange(item, edit.minimum, edit.maximum)
                    ),
                ConstrainSelection
            );
        }

        private static (double minimum, double maximum, double shift) ConstrainSelection(
            UnityEngine.Object[] targets,
            string path,
            (double minimum, double maximum, double shift) edit
        )
        {
            // Keep just the visible values while finding the common displacement.
            using PooledResource<List<(double start, double end)>> lease = Buffers<(
                double start,
                double end
            )>.GetList(targets.Length, out List<(double start, double end)> ranges);
            bool whole = false;
            foreach (UnityEngine.Object target in targets)
            {
                if (target == null)
                {
                    continue;
                }

                using SerializedObject single = new(target);
                SerializedProperty item = single.FindProperty(path);
                if (item == null)
                {
                    continue;
                }

                whole = IsWhole(item);
                (double start, double end) visible = VisibleRange(item, edit.minimum, edit.maximum);
                ranges.Add(visible);
                edit.shift = ConstrainShift(item, edit.minimum, edit.maximum, edit.shift, visible);
            }

            // A later object's bounds or precision can invalidate a step accepted by an earlier one.
            for (int index = 0; index < ranges.Count; ++index)
            {
                if (
                    !TryShift(
                        ranges[index],
                        edit.minimum,
                        edit.maximum,
                        edit.shift,
                        whole,
                        out _,
                        out _
                    )
                )
                {
                    edit.shift = 0d;
                    break;
                }
            }
            return edit;
        }

        private static (double start, double end) VisibleRange(
            SerializedProperty property,
            double minimum,
            double maximum
        )
        {
            // Read the original endpoints. A float cannot hold every integer beyond 2^24.
            double x = Read(GetEnd(property, isLower: true));
            double y = Read(GetEnd(property, isLower: false));
            x = double.IsNaN(x) ? minimum : Math.Max(minimum, Math.Min(maximum, x));
            y = double.IsNaN(y) ? maximum : Math.Max(minimum, Math.Min(maximum, y));
            return x <= y ? (x, y) : (y, x);
        }

        private static double ConstrainShift(
            SerializedProperty property,
            double minimum,
            double maximum,
            double shift,
            (double start, double end) visible
        )
        {
            double left = minimum - visible.start;
            double right = maximum - visible.end;
            shift = Math.Max(left, Math.Min(right, shift));
            if (!IsWhole(property) && shift != left && shift != right)
            {
                // Both endpoints must be able to move by the same step, even across a power of two.
                shift = (float)(visible.start + shift) - visible.start;
                shift = (float)(visible.end + shift) - visible.end;
                shift = Math.Max(left, Math.Min(right, shift));
            }
            return shift;
        }

        private static bool TryShift(
            (double start, double end) visible,
            double minimum,
            double maximum,
            double shift,
            bool whole,
            out double start,
            out double end
        )
        {
            // Use the exact stops even when adding a large offset would lose the smaller bound.
            start = shift == minimum - visible.start ? minimum : visible.start + shift;
            end = shift == maximum - visible.end ? maximum : visible.end + shift;
            if (!whole)
            {
                start = (float)start;
                end = (float)end;
            }
            // Rounding the second handle can invalidate the first. Validate both before writing either one.
            return minimum <= start
                && end <= maximum
                && start - visible.start == shift
                && end - visible.end == shift
                && end - start == visible.end - visible.start;
        }

        private static void Shift(
            SerializedProperty property,
            double minimum,
            double maximum,
            double shift,
            (double start, double end) visible
        )
        {
            if (
                shift != 0d
                && TryShift(
                    visible,
                    minimum,
                    maximum,
                    shift,
                    IsWhole(property),
                    out double start,
                    out double end
                )
            )
            {
                Write(GetEnd(property, isLower: true), start);
                Write(GetEnd(property, isLower: false), end);
            }
        }

        private static bool IsWhole(SerializedProperty property)
        {
            return property.propertyType == SerializedPropertyType.Vector2Int;
        }

        private static SerializedProperty GetEnd(SerializedProperty property, bool isLower)
        {
            return property.FindPropertyRelative(isLower ? nameof(Vector2.x) : nameof(Vector2.y));
        }

        private static double Read(SerializedProperty end)
        {
            return end.propertyType == SerializedPropertyType.Integer
                ? (double)end.intValue
                : end.floatValue;
        }

        private static void Write(SerializedProperty end, double value)
        {
            if (end.propertyType == SerializedPropertyType.Integer)
            {
                end.intValue = (int)value;
            }
            else
            {
                end.floatValue = (float)value;
            }
        }

        /// <inheritdoc />
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            string problem = GetProblem(property);
            if (problem == null)
            {
                return EditorGUIUtility.singleLineHeight;
            }

            return ValidationShared.GetHelpBoxHeight(problem)
                + EditorGUIUtility.standardVerticalSpacing
                + EditorGUI.GetPropertyHeight(property, label, true);
        }

        /// <inheritdoc />
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            string problem = GetProblem(property);
            if (problem != null)
            {
                Rect help = position;
                help.height = ValidationShared.GetHelpBoxHeight(problem);
                EditorGUI.HelpBox(help, problem, MessageType.Warning);
                position.yMin = help.yMax + EditorGUIUtility.standardVerticalSpacing;
                EditorGUI.PropertyField(position, property, label, true);
                return;
            }

            GUIContent content = EditorGUI.BeginProperty(position, label, property);
            int indent = EditorGUI.indentLevel;
            try
            {
                Rect line = EditorGUI.PrefixLabel(position, content);
                EditorGUI.indentLevel = 0;

                float numberWidth = GetNumberWidth(line.width);
                Rect number = line;
                number.width = numberWidth;
                DrawEnd(number, property, isLower: true);

                Rect slider = line;
                slider.xMin += numberWidth + Spacing;
                slider.xMax -= numberWidth + Spacing;
                if (MinSliderWidth <= slider.width)
                {
                    DrawSlider(slider, property);
                }

                number.x = line.xMax - numberWidth;
                DrawEnd(number, property, isLower: false);
            }
            finally
            {
                EditorGUI.indentLevel = indent;
                EditorGUI.EndProperty();
            }
        }

        private void DrawEnd(Rect position, SerializedProperty property, bool isLower)
        {
            SerializedProperty end = GetEnd(property, isLower);
            EditorGUI.BeginProperty(position, GUIContent.none, end);
            // Unity drops a typed number that equals the shown one. NaN equals none, so with mixed values each number counts.
            double shown = end.hasMultipleDifferentValues ? double.NaN : Read(end);

            // Delayed: the first digit of a longer number must not already push the other end.
            EditorGUI.BeginChangeCheck();
            // The unlabeled double overload passes null to Unity's prefix renderer on repaint.
            double edited =
                double.IsNaN(shown) ? EditorGUI.DelayedDoubleField(position, GUIContent.none, shown)
                : IsWhole(property) ? (double)EditorGUI.DelayedIntField(position, (int)shown)
                : EditorGUI.DelayedFloatField(position, (float)shown);
            if (EditorGUI.EndChangeCheck() && edited != shown)
            {
                SetEnd(property, (WMinMaxRangeAttribute)attribute, isLower, edited);
            }
            EditorGUI.EndProperty();
        }

        private void DrawSlider(Rect position, SerializedProperty property)
        {
            WMinMaxRangeAttribute range = (WMinMaxRangeAttribute)attribute;
            bool whole = IsWhole(property);
            if (!TryGetBounds(range, whole, out double minimum, out double maximum))
            {
                return;
            }
            double origin = GetSliderOrigin(minimum, maximum);
            float min = (float)(minimum - origin);
            float max = (float)(maximum - origin);
            if (max <= min)
            {
                return;
            }

            // MinMaxSlider moves both ends when it gets a value outside its bounds.
            float x = GetShown(
                Read(GetEnd(property, isLower: true)) - origin,
                min,
                max,
                missing: min
            );
            float y = GetShown(
                Read(GetEnd(property, isLower: false)) - origin,
                min,
                max,
                missing: max
            );
            bool reversed = y < x;
            float shownLower = reversed ? y : x;
            float shownUpper = reversed ? x : y;
            float lower = shownLower;
            float upper = shownUpper;

            /*
                Unity commits delayed text after this event. Consume the press before the slider
                captures the old endpoints for a drag, but still let it allocate its control ID.
            */
            Event current = Event.current;
            bool endsTextEdit =
                current.type == EventType.MouseDown
                && current.button == 0
                && position.Contains(current.mousePosition)
                && EditorGUIUtility.editingTextField;
            if (endsTextEdit)
            {
                EditorGUIUtility.editingTextField = false;
                GUIUtility.keyboardControl = 0;
                current.Use();
            }

            EventType input = current.type;
            int previousControl = GUIUtility.hotControl;
            EditorGUI.BeginChangeCheck();
            EditorGUI.MinMaxSlider(position, ref lower, ref upper, min, max);
            bool changed = EditorGUI.EndChangeCheck();
            if (
                whole
                && input == EventType.MouseDown
                && previousControl == 0
                && GUIUtility.hotControl != 0
            )
            {
                _dragControl = GUIUtility.hotControl;
                _dragStart = (shownLower, VisibleRange(property, minimum, maximum).start);
            }
            if (GUIUtility.hotControl == 0)
            {
                _dragControl = 0;
            }
            if (!changed || endsTextEdit)
            {
                return;
            }

            bool dragging =
                whole
                && input == EventType.MouseDrag
                && _dragControl != 0
                && _dragControl == GUIUtility.hotControl;
            ApplySliderChange(
                property,
                range,
                (shownLower, shownUpper),
                (lower, upper),
                dragging ? _dragStart : null
            );
        }

        private string GetProblem(SerializedProperty property)
        {
            if (
                property.propertyType != SerializedPropertyType.Vector2
                && property.propertyType != SerializedPropertyType.Vector2Int
            )
            {
                return WrongTypeMessage;
            }

            bool whole = IsWhole(property);
            if (
                attribute is WMinMaxRangeAttribute range
                && TryGetBounds(range, whole, out _, out _)
            )
            {
                return null;
            }
            return whole ? WholeBoundsMessage : BoundsMessage;
        }
    }
#endif
}
