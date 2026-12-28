// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.CustomDrawers
{
#if UNITY_EDITOR
    using System;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Editor.Utils;

    /// <summary>Draws the spring settings and the scalar response to a sampled unit step.</summary>
    [CustomPropertyDrawer(typeof(SecondOrderSettings))]
    internal sealed class SecondOrderSettingsDrawer : PropertyDrawer
    {
        private const float PreviewLines = 5f;
        private const float FullLabelWidth = 130f;
        private const float Padding = 6f;
        private const float AxisWidth = 35f;

        private static readonly GUIContent ShortFrequency = new(
            "Hz",
            "Natural frequency in hertz."
        );
        private static readonly GUIContent ShortDamping = new("D", "Damping ratio.");
        private static readonly GUIContent ShortResponse = new("R", "Response to target velocity.");
        private static readonly GUIContent Mixed = new(
            "\u2014 Mixed settings",
            "Select springs with the same settings to preview a single curve."
        );
        private static readonly GUIContent Missing = new("No settings assigned");
        private static readonly GUIContent Step = new("Step  0 → 1");
        private static readonly GUIContent LimitedStep = new("Step  0 → 1 *");
        private static readonly GUIContent Start = new("0 s");
        private static readonly GUIContent Explanation = new(
            string.Empty,
            "The target moves from 0 to 1 during the first of "
                + SecondOrderStepPreview.Intervals
                + " equal steps. The gold line marks 1. An asterisk means runtime limits or defaults apply."
        );

        internal SecondOrderStepPreview Preview { get; private set; }

        private SecondOrderStepPreview _cachedPreview;

        internal static Rect GetPlotRect(Rect frame)
        {
            float line = EditorGUIUtility.singleLineHeight;
            float left = FullLabelWidth <= frame.width ? AxisWidth : Padding;
            return new Rect(
                frame.x + left,
                frame.y + 0.5f * line,
                frame.width - left - Padding,
                frame.height - 2f * line
            );
        }

        private static bool IsAvailable(SerializedProperty property)
        {
            if (property == null)
            {
                return false;
            }
            try
            {
                return property.serializedObject != null
                    && property.serializedObject.targetObject != null
                    && property.propertyType
                        is SerializedPropertyType.Generic
                            or SerializedPropertyType.ManagedReference
                    && !property.isArray;
            }
            catch (Exception)
            {
                // A disposed native handle raises different exceptions across Unity versions.
                return false;
            }
        }

        private static void DrawGuides(Rect plot, SecondOrderStepPreview preview, bool dark)
        {
            Color grid = dark ? new Color(1f, 1f, 1f, 0.12f) : new Color(0f, 0f, 0f, 0.12f);
            for (int column = 0; column <= 4; ++column)
            {
                float x = plot.x + plot.width * column / 4f;
                Rect tick = new(x, plot.y, 1f, plot.height);
                EditorGUI.DrawRect(tick, grid);
            }
            float zero = preview.GetY(plot, 0f);
            Rect baseline = new(plot.x, zero, plot.width, 1f);
            EditorGUI.DrawRect(baseline, grid);
            float one = preview.GetY(plot, 1f);
            Rect target = new(plot.x, one, plot.width, 1f);
            Color gold = dark ? new Color(0.98f, 0.71f, 0.27f) : new Color(0.69f, 0.39f, 0.03f);
            EditorGUI.DrawRect(target, gold);
        }

        private static void DrawLabels(Rect frame, Rect plot, SecondOrderStepPreview preview)
        {
            float line = EditorGUIUtility.singleLineHeight;
            GUIStyle style = EditorStyles.miniLabel;
            if (FullLabelWidth <= frame.width)
            {
                Rect axis = new(frame.x + Padding, frame.y, AxisWidth - Padding, line);
                GUI.Label(axis, preview.MaximumLabel, style);
                axis.y = plot.yMax - 0.5f * line;
                GUI.Label(axis, preview.MinimumLabel, style);
            }
            float width = style.CalcSize(preview.DurationLabel).x;
            Rect time = new(plot.xMax - width, frame.yMax - line, width, line);
            if (frame.x <= time.x)
            {
                GUI.Label(time, preview.DurationLabel, style);
            }
            GUIContent title = preview.Limited ? LimitedStep : Step;
            GUIStyle heading = EditorStyles.miniBoldLabel;
            float titleWidth = heading.CalcSize(title).x;
            Rect caption = new(frame.center.x - titleWidth * 0.5f, time.y, titleWidth, line);
            if (caption.xMax + Padding <= time.x)
            {
                GUI.Label(caption, title, heading);
                Rect start = new(frame.x + Padding, time.y, AxisWidth, line);
                GUI.Label(start, Start, style);
            }
            GUI.Label(frame, Explanation, GUIStyle.none);
        }

        /// <inheritdoc />
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float line = EditorGUIUtility.singleLineHeight;
            if (!IsAvailable(property) || !property.isExpanded || !property.hasVisibleChildren)
            {
                return line;
            }
            return 4f * (line + EditorGUIUtility.standardVerticalSpacing) + PreviewLines * line;
        }

        /// <inheritdoc />
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            Preview = null;
            if (!IsAvailable(property) || position.width <= 0f)
            {
                return;
            }

            bool previousMixed = EditorGUI.showMixedValue;
            GUIContent content = EditorGUI.BeginProperty(position, label, property);
            try
            {
                EditorGUI.showMixedValue = false;
                float line = EditorGUIUtility.singleLineHeight;
                Rect row = new(position.x, position.y, position.width, line);
                if (!property.hasVisibleChildren)
                {
                    GUIContent value = property.hasMultipleDifferentValues ? Mixed : Missing;
                    EditorGUI.LabelField(row, content, value);
                    return;
                }

                bool expanded = EditorGUI.Foldout(row, property.isExpanded, content, true);
                if (expanded != property.isExpanded)
                {
                    property.isExpanded = expanded;
                    return;
                }
                if (expanded)
                {
                    DrawSettings(position, property);
                }
            }
            finally
            {
                try
                {
                    EditorGUI.EndProperty();
                }
                finally
                {
                    EditorGUI.showMixedValue = previousMixed;
                }
            }
        }

        private void DrawSettings(Rect position, SerializedProperty property)
        {
            using SerializedProperty frequency = property.FindPropertyRelative(
                SecondOrderSettings.FrequencyFieldName
            );
            using SerializedProperty damping = property.FindPropertyRelative(
                SecondOrderSettings.DampingFieldName
            );
            using SerializedProperty response = property.FindPropertyRelative(
                SecondOrderSettings.ResponseFieldName
            );
            if (frequency == null || damping == null || response == null)
            {
                return;
            }

            using IndentLevelScope childScope = IndentLevelScope.Indent();
            Rect body = EditorGUI.IndentedRect(position);
            body.xMin = Mathf.Min(body.xMin, position.x + position.width * 0.25f);
            using IndentLevelScope flatScope = IndentLevelScope.AtLevel(0);
            bool compact = body.width < FullLabelWidth;
            float preferred = EditorGUIUtility.labelWidth - (body.x - position.x);
            float labelWidth = compact
                ? Mathf.Min(26f, body.width * 0.4f)
                : Mathf.Clamp(preferred, 78f, body.width - 50f);
            using RestorableGlobal<float>.Scope labelScope = EditorGlobalScopes.LabelWidth.Borrow(
                labelWidth
            );
            float line = EditorGUIUtility.singleLineHeight;
            float stride = line + EditorGUIUtility.standardVerticalSpacing;
            Rect row = new(body.x, body.y + stride, body.width, line);
            EditorGUI.PropertyField(row, frequency, compact ? ShortFrequency : null);
            row.y += stride;
            EditorGUI.PropertyField(row, damping, compact ? ShortDamping : null);
            row.y += stride;
            EditorGUI.PropertyField(row, response, compact ? ShortResponse : null);
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            Rect frame = new(body.x, body.y + 4f * stride, body.width, PreviewLines * line);
            if (frame.width <= 2f * Padding || position.yMax < frame.yMax)
            {
                return;
            }
            Color background = new(0f, 0f, 0f, 0.14f);
            EditorGUI.DrawRect(frame, background);
            if (
                frequency.hasMultipleDifferentValues
                || damping.hasMultipleDifferentValues
                || response.hasMultipleDifferentValues
            )
            {
                GUI.Label(frame, Mixed, EditorStyles.centeredGreyMiniLabel);
                return;
            }

            _cachedPreview ??= new SecondOrderStepPreview();
            Preview = _cachedPreview;
            Preview.Sample(frequency.floatValue, damping.floatValue, response.floatValue);
            Rect plot = GetPlotRect(frame);
            bool dark = EditorGUIUtility.isProSkin;
            DrawGuides(plot, Preview, dark);
            DrawLabels(frame, plot, Preview);
            Vector3[] points = Preview.Project(plot);
            Color curve = dark ? new Color(0.25f, 0.88f, 0.92f) : new Color(0f, 0.32f, 0.48f);
            using Handles.DrawingScope scope = new(curve, Matrix4x4.identity);
            Handles.DrawAAPolyLine(2.5f, points);
        }
    }
#endif
}
