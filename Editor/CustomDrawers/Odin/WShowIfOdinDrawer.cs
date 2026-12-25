// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.CustomDrawers
{
#if UNITY_EDITOR && WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using Sirenix.OdinInspector.Editor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Helper;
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
        private static readonly Dictionary<(Type, string), MemberInfo> MemberCache = new();

        private WShowIfAttribute[] _conditions;

        /// <summary>
        /// Clears all cached state. Called during domain reload via
        /// <see cref="Internal.EditorCacheManager.ClearAllCaches"/>.
        /// </summary>
        internal static void ClearCache()
        {
            MemberCache.Clear();
        }

        internal static object GetConditionValue(object parent, string conditionField)
        {
            if (parent == null || string.IsNullOrWhiteSpace(conditionField))
            {
                return null;
            }

            Type parentType = parent.GetType();
            (Type, string) cacheKey = (parentType, conditionField);

            if (!MemberCache.TryGetValue(cacheKey, out MemberInfo memberInfo))
            {
                memberInfo = ResolveMember(parentType, conditionField);
                MemberCache[cacheKey] = memberInfo;
            }

            if (memberInfo == null)
            {
                return null;
            }

            return GetMemberValue(memberInfo, parent);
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
            return ShowIfConditionEvaluator.GetConditions(ResolveMember(parentType, memberName));
        }

        /// <summary>
        /// Whether the property shows: all of its conditions hold, or the drawer's own if it is alone.
        /// </summary>
        internal static bool ShouldShow(
            object parentValue,
            WShowIfAttribute own,
            WShowIfAttribute[] conditions
        )
        {
            // A drawer between two conditions can end the chain, so each drawer checks them all.
            if (conditions.Length < 2)
            {
                return Holds(parentValue, own);
            }

            foreach (WShowIfAttribute condition in conditions)
            {
                if (!Holds(parentValue, condition))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Holds(object parentValue, WShowIfAttribute condition)
        {
            object conditionValue = GetConditionValue(parentValue, condition.conditionField);
            return !ShowIfConditionEvaluator.TryEvaluateCondition(
                    conditionValue,
                    condition,
                    out bool shouldShow
                ) || shouldShow;
        }

        private static MemberInfo ResolveMember(Type type, string memberName)
        {
            FieldInfo field = type.GetField(
                memberName,
                ShowIfConditionEvaluator.MemberBindingFlags
            );
            if (field != null)
            {
                return field;
            }

            PropertyInfo property = type.GetProperty(
                memberName,
                ShowIfConditionEvaluator.MemberBindingFlags
            );
            if (property != null && property.CanRead)
            {
                return property;
            }

            MethodInfo method = type.GetMethod(
                memberName,
                ShowIfConditionEvaluator.MemberBindingFlags,
                null,
                Type.EmptyTypes,
                null
            );
            if (method != null && method.ReturnType != typeof(void))
            {
                return method;
            }

            // Serialized auto-properties store data in generated backing fields, despite being addressed by source name.
            string backingFieldName = SerializedMemberNames.BackingFieldFor(memberName);
            if (!string.Equals(backingFieldName, memberName, StringComparison.Ordinal))
            {
                field = type.GetField(
                    backingFieldName,
                    ShowIfConditionEvaluator.MemberBindingFlags
                );
                if (field != null)
                {
                    return field;
                }
            }

            // Reflection does not return the private members of a base class for the derived type.
            return type.BaseType == null ? null : ResolveMember(type.BaseType, memberName);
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

            if (memberInfo is MethodInfo methodInfo)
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
            if (ShouldShow(parentValue, showIf, _conditions))
            {
                CallNextDrawer(label);
            }
        }
    }
#endif
}
