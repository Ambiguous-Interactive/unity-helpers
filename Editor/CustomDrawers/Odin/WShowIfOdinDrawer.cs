// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.CustomDrawers
{
#if UNITY_EDITOR && WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
    using System;
    using System.Collections;
    using System.Reflection;
    using Sirenix.OdinInspector.Editor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers.Utils;

    /// <summary>
    /// Odin Inspector attribute drawer for <see cref="WShowIfAttribute"/>.
    /// Conditionally shows or hides properties based on the value of another field.
    /// </summary>
    /// <remarks>
    /// This drawer ensures WShowIf works correctly when Odin Inspector is installed
    /// and classes derive from SerializedMonoBehaviour or SerializedScriptableObject,
    /// where Unity's standard PropertyDrawer system is bypassed.
    /// </remarks>
    public sealed class WShowIfOdinDrawer : OdinAttributeDrawer<WShowIfAttribute>
    {
        private static readonly Func<object, string, object> ReadCondition = GetConditionValue;

        private WShowIfAttribute[] _conditions;

        /// <summary>
        /// Clears all cached state. Called during domain reload via
        /// <see cref="Internal.EditorCacheManager.ClearAllCaches"/>.
        /// </summary>
        internal static void ClearCache()
        {
            ShowIfConditionEvaluator.ClearCache();
        }

        internal static object GetConditionValue(object parent, string conditionField)
        {
            if (parent == null || string.IsNullOrWhiteSpace(conditionField))
            {
                return null;
            }

            MemberInfo member = ShowIfConditionEvaluator.ResolveMember(
                parent.GetType(),
                conditionField
            );
            return GetMemberValue(member, parent);
        }

        /// <summary>
        /// Gets every condition on the member that an Odin property path ends in.
        /// </summary>
        internal static WShowIfAttribute[] GetConditions(Type parentType, string propertyPath)
        {
            if (parentType == null || string.IsNullOrWhiteSpace(propertyPath))
            {
                return Array.Empty<WShowIfAttribute>();
            }

            string memberName = propertyPath.Substring(propertyPath.LastIndexOf('.') + 1);
            return ShowIfConditionEvaluator.GetConditions(
                ShowIfConditionEvaluator.ResolveMember(parentType, memberName)
            );
        }

        /// <summary>
        /// Whether the property shows: all of its conditions hold, or the drawer's own if it is alone.
        /// </summary>
        internal static bool ShouldShow(
            object parentValue,
            WShowIfAttribute own,
            WShowIfAttribute[] conditions,
            object root = null
        )
        {
            // A drawer between two conditions can end the chain, so each drawer checks them all.
            if (conditions.Length < 2)
            {
                return Holds(parentValue, root, own);
            }

            foreach (WShowIfAttribute condition in conditions)
            {
                if (!Holds(parentValue, root, condition))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Holds(object parentValue, object root, WShowIfAttribute condition)
        {
            object source = parentValue;
            if (
                root != null
                && !ReferenceEquals(parentValue, root)
                && ShowIfConditionEvaluator.ResolveMember(
                    parentValue.GetType(),
                    condition.conditionField
                ) == null
            )
            {
                source = root;
            }

            return ShowIfConditionEvaluator.EvaluateReflectedCondition(
                source,
                condition,
                ReadCondition
            );
        }

        private static object GetMemberValue(MemberInfo memberInfo, object target)
        {
            if (memberInfo is FieldInfo fieldInfo)
            {
                return fieldInfo.GetValue(target);
            }

            if (memberInfo is PropertyInfo propertyInfo)
            {
                return propertyInfo.GetValue(target);
            }

            if (memberInfo is MethodInfo methodInfo && methodInfo.ReturnType != typeof(void))
            {
                return methodInfo.Invoke(target, null);
            }

            return null;
        }

        protected override void DrawPropertyLayout(GUIContent label)
        {
            WShowIfAttribute showIf = Attribute;
            if (showIf == null)
            {
                CallNextDrawer(label);
                return;
            }

            object parentValue = Property.Parent?.ValueEntry?.WeakSmartValue;
            if (parentValue == null)
            {
                CallNextDrawer(label);
                return;
            }

            _conditions ??= GetConditions(parentValue.GetType(), Property.Path);
            IList roots = Property.Tree?.WeakTargets;
            object root = roots != null && 0 < roots.Count ? roots[0] : null;
            if (ShouldShow(parentValue, showIf, _conditions, root))
            {
                CallNextDrawer(label);
            }
        }
    }
#endif
}
