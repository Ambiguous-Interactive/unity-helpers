// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
#if UNITY_EDITOR
    using UnityEditor;
    using UnityEngine;

    [CustomPropertyDrawer(typeof(DrawProbeAttribute))]
    internal sealed class DrawProbeDrawer : PropertyDrawer
    {
        internal const float Height = 31f;

        internal static int Repaints { get; set; }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return Height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (Event.current.type == EventType.Repaint)
            {
                ++Repaints;
            }

            EditorGUI.PropertyField(position, property, label, true);
        }
    }
#endif
}
