// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.CustomEditors
{
#if UNITY_EDITOR
    using UnityEditor;
    using UnityEngine;
    using UnityHelpers.Utils;

    [CustomEditor(typeof(PolygonCollider2DOptimizer))]
    public sealed class PolygonCollider2DOptimizerEditor : Editor
    {
        private SerializedProperty _tolerance;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(_tolerance);
            bool toleranceChanged = EditorGUI.EndChangeCheck();
            if (GUILayout.Button("Optimize") || toleranceChanged)
            {
                ApplyInspectorProperties();
            }
        }

        internal void ApplyInspectorProperties()
        {
            PolygonCollider2DOptimizer optimizer = target as PolygonCollider2DOptimizer;
            if (optimizer == null)
            {
                return;
            }

            bool hasCollider = optimizer.TryGetComponent(out PolygonCollider2D collider);
            Object[] changedObjects = hasCollider
                ? new Object[] { optimizer, collider }
                : new Object[] { optimizer };
            Undo.RegisterCompleteObjectUndo(changedObjects, "Optimize Polygon Collider");
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
            optimizer.Refresh();
            foreach (Object changedObject in changedObjects)
            {
                EditorUtility.SetDirty(changedObject);
                PrefabUtility.RecordPrefabInstancePropertyModifications(changedObject);
            }
        }

        private void OnEnable()
        {
            _tolerance = serializedObject.FindProperty(
                nameof(PolygonCollider2DOptimizer.tolerance)
            );
        }
    }
#endif
}
