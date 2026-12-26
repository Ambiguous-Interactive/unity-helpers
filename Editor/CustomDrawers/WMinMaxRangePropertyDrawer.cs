// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.CustomDrawers
{
#if UNITY_EDITOR
    using System;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers.Utils;

    /// <summary>
    /// Draws <see cref="WMinMaxRangeAttribute"/> fields on one line: label, lower end, slider, upper end.
    /// </summary>
    [CustomPropertyDrawer(typeof(WMinMaxRangeAttribute))]
    public sealed class WMinMaxRangePropertyDrawer : PropertyDrawer
    {
        internal const string WrongTypeMessage =
            "[WMinMaxRange] works on Vector2 and Vector2Int fields.";
        internal const string BoundsMessage = "The bounds of [WMinMaxRange] must be finite.";

        private const float NumberWidth = 50f;
        private const float MinSliderWidth = 30f;
        private const float Spacing = 4f;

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

        internal static bool HasUsableBounds(WMinMaxRangeAttribute range)
        {
            return WallMath.IsFinite(range.Min)
                && WallMath.IsFinite(range.Max)
                && WallMath.IsFinite((float)(range.Max - range.Min));
        }

        /// <summary>
        /// Moves a bound of the attribute to the nearest whole number inside the range for integer fields.
        /// </summary>
        internal static double GetBound(WMinMaxRangeAttribute range, bool whole, bool isLower)
        {
            if (!whole)
            {
                return isLower ? range.Min : range.Max;
            }

            double lower = ClampToInt(Math.Ceiling(range.Min));
            return isLower ? lower : Math.Max(lower, ClampToInt(Math.Floor(range.Max)));
        }

        /// <summary>
        /// Moves an edited value inside the bounds, to a whole number for integer fields.
        /// </summary>
        internal static double Limit(WMinMaxRangeAttribute range, bool whole, double value)
        {
            // Halves always go up. Math.Round would send them to the even number and change the length of a dragged range.
            double edited = whole ? Math.Floor(value + 0.5) : value;
            double lower = GetBound(range, whole, isLower: true);
            double upper = GetBound(range, whole, isLower: false);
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
            if (double.IsNaN(value))
            {
                return;
            }

            value = Limit(range, IsWhole(property), value);
            SerializedProperty other = GetEnd(property, !isLower);
            if (
                !other.hasMultipleDifferentValues
                && (!fromSlider || !GetEnd(property, isLower).hasMultipleDifferentValues)
            )
            {
                ApplyEnd(property, isLower, value, fromSlider);
                return;
            }

            // Each selected range has its own opposite endpoint and may be saved in reverse.
            SerializedObject selection = property.serializedObject;
            string path = property.propertyPath;
            selection.ApplyModifiedProperties();
            foreach (UnityEngine.Object target in selection.targetObjects)
            {
                if (target == null)
                {
                    continue;
                }

                using SerializedObject single = new(target);
                SerializedProperty rangeProperty = single.FindProperty(path);
                if (rangeProperty != null)
                {
                    ApplyEnd(rangeProperty, isLower, value, fromSlider);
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

        private static double ClampToInt(double value)
        {
            return Math.Max(int.MinValue, Math.Min(int.MaxValue, value));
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
            double edited =
                double.IsNaN(shown) ? EditorGUI.DelayedDoubleField(position, shown)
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
            double minimum = GetBound(range, whole, isLower: true);
            double maximum = GetBound(range, whole, isLower: false);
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
                The slider never takes the keyboard focus, so a number that is still being edited would overwrite the
                drag later. End that edit first. Unity commits its text after this event, so the press itself writes nothing.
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
            }

            EditorGUI.BeginChangeCheck();
            EditorGUI.MinMaxSlider(position, ref lower, ref upper, min, max);
            if (!EditorGUI.EndChangeCheck() || endsTextEdit)
            {
                return;
            }

            // Unity rebuilds the stationary handle from the slider width, which can introduce rounding drift.
            float noise = (max - min) * 1e-5f;
            double lowerValue = GetSliderValue(minimum, maximum, lower, whole);
            double upperValue = GetSliderValue(minimum, maximum, upper, whole);
            bool movedLower =
                noise < Mathf.Abs(lower - shownLower)
                && lowerValue != GetSliderValue(minimum, maximum, shownLower, whole);
            bool movedUpper =
                noise < Mathf.Abs(upper - shownUpper)
                && upperValue != GetSliderValue(minimum, maximum, shownUpper, whole);
            if (movedLower)
            {
                SetEnd(property, range, isLower: true, lowerValue, fromSlider: !movedUpper);
            }
            if (movedUpper)
            {
                SetEnd(property, range, isLower: false, upperValue, fromSlider: !movedLower);
            }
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

            return attribute is WMinMaxRangeAttribute range && HasUsableBounds(range)
                ? null
                : BoundsMessage;
        }
    }
#endif
}
