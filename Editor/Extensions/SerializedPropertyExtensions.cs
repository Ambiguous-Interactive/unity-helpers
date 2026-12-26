// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Extensions
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using UnityEditor;
    using WallstopStudios.UnityHelpers.Editor.Core.Helper;

    /// <summary>
    /// Editor-only extension methods for working with SerializedProperty objects.
    /// </summary>
    public static class SerializedPropertyExtensions
    {
        private const int MaxFieldCacheSize = 2000;

        private static readonly Dictionary<(Type type, string name), FieldInfo> FieldCache = new();
        private static readonly Dictionary<string, string[]> PathSplitCache = new(
            StringComparer.Ordinal
        );
        private static readonly char[] PathSeparator = { '.' };

        private static readonly Dictionary<string, int> ArrayIndexCache = new(
            StringComparer.Ordinal
        );

        /// <summary>
        /// Appends a new default element to the end of an array/list property and returns it.
        /// Unlike InsertArrayElementAtIndex, this works even when the array is empty and avoids duplicating the last entry.
        /// </summary>
        /// <param name="arrayProperty">Serialized array/list property.</param>
        /// <returns>The SerializedProperty representing the newly added element.</returns>
        /// <exception cref="ArgumentNullException">Thrown if arrayProperty is null.</exception>
        public static SerializedProperty AppendArrayElement(this SerializedProperty arrayProperty)
        {
            if (arrayProperty == null)
            {
                throw new ArgumentNullException(nameof(arrayProperty));
            }

            if (!arrayProperty.isArray)
            {
                throw new InvalidOperationException(
                    $"SerializedProperty '{arrayProperty.propertyPath}' is not an array."
                );
            }

            int newIndex = arrayProperty.arraySize;
            arrayProperty.arraySize = newIndex + 1;
            return arrayProperty.GetArrayElementAtIndex(newIndex);
        }

        /// <summary>
        /// Gets the instance object that contains (encloses) the given SerializedProperty, along with the field's metadata.
        /// </summary>
        /// <param name="property">The SerializedProperty to reflect upon.</param>
        /// <param name="fieldInfo">Outputs the FieldInfo of the field represented by this property.</param>
        /// <returns>The instance object that owns the field, or null if the property or its target is null.</returns>
        /// <remarks>
        /// This method walks the property path to find the parent object that contains the field.
        /// It handles nested objects, arrays, and collections properly.
        /// Useful for implementing custom property drawers that need access to the containing object.
        /// Null handling: Returns null if the property or its target object is null.
        /// Thread-safe: No. Must be called from the main Unity thread.
        /// Performance: Uses reflection to traverse the property path. Cache results if called frequently.
        /// For an array or list element, the field metadata describes the collection field.
        /// </remarks>
        public static object GetEnclosingObject(
            this SerializedProperty property,
            out FieldInfo fieldInfo
        )
        {
            return ResolveProperty(property, returnOwner: true, out fieldInfo);
        }

        /// <summary>
        /// Gets the final target object and its FieldInfo for a given SerializedProperty.
        /// </summary>
        /// <param name="property">The SerializedProperty to reflect upon.</param>
        /// <param name="fieldInfo">Outputs the FieldInfo of the field represented by this property.</param>
        /// <returns>The instance value of the field itself, or null if the property or its target is null.</returns>
        /// <remarks>
        /// Unlike GetEnclosingObject, this method returns the value of the field itself, not its parent.
        /// This walks the full property path including the final field, retrieving the actual value.
        /// Handles arrays and nested objects properly.
        /// Null handling: Returns null if the property, its target object, or any intermediate field is null.
        /// Thread-safe: No. Must be called from the main Unity thread.
        /// Performance: Uses reflection to traverse the property path. Cache results if called frequently.
        /// For an array or list element, the field metadata describes the collection field.
        /// </remarks>
        public static object GetTargetObjectWithField(
            this SerializedProperty property,
            out FieldInfo fieldInfo
        )
        {
            return ResolveProperty(property, returnOwner: false, out fieldInfo);
        }

        internal static void ClearCache()
        {
            FieldCache.Clear();
            PathSplitCache.Clear();
            ArrayIndexCache.Clear();
        }

        private static object ResolveProperty(
            SerializedProperty property,
            bool returnOwner,
            out FieldInfo fieldInfo
        )
        {
            UnityEngine.Object target = property?.serializedObject?.targetObject;
            string path = target == null ? null : property.propertyPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                fieldInfo = null;
                return null;
            }

            object current = target;
            object owner = null;
            FieldInfo field = null;
            string[] parts = GetCachedPathParts(path);
            int partCount = parts.Length;
            for (int i = 0; i < partCount; ++i)
            {
                if (current == null)
                {
                    fieldInfo = null;
                    return null;
                }

                // An index selects a value without introducing another field or changing its owner.
                if (
                    current is IList list
                    && string.Equals(parts[i], "Array", StringComparison.Ordinal)
                )
                {
                    ++i;
                    if (
                        partCount <= i
                        || !TryParseArrayIndex(parts[i], out int index)
                        || list.Count <= index
                    )
                    {
                        fieldInfo = null;
                        return null;
                    }

                    current = list[index];
                    continue;
                }

                owner = current;
                field = GetCachedField(owner.GetType(), parts[i]);
                if (field == null)
                {
                    fieldInfo = null;
                    return null;
                }

                if (returnOwner && i == partCount - 1)
                {
                    break;
                }

                current = field.GetValue(owner);
            }

            fieldInfo = field;
            return returnOwner ? owner : current;
        }

        private static FieldInfo GetCachedField(Type type, string name)
        {
            (Type, string) key = (type, name);
            if (EditorCacheHelper.TryGetFromBoundedLRUCache(FieldCache, key, out FieldInfo field))
            {
                return field;
            }

            // GetField on a derived type omits private fields declared on its base classes.
            const BindingFlags flags =
                BindingFlags.Instance
                | BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly;
            for (Type current = type; current != null; current = current.BaseType)
            {
                field = current.GetField(name, flags);
                if (field != null)
                {
                    break;
                }
            }

            EditorCacheHelper.AddToBoundedCache(FieldCache, key, field, MaxFieldCacheSize);
            return field;
        }

        private static string[] GetCachedPathParts(string propertyPath)
        {
            if (PathSplitCache.TryGetValue(propertyPath, out string[] cached))
            {
                return cached;
            }

            string[] parts = propertyPath.Split(PathSeparator);
            PathSplitCache[propertyPath] = parts;
            return parts;
        }

        private static bool TryParseArrayIndex(string dataField, out int index)
        {
            if (ArrayIndexCache.TryGetValue(dataField, out int cachedIndex))
            {
                index = cachedIndex;
                return 0 <= cachedIndex;
            }

            if (
                dataField.StartsWith("data[", StringComparison.Ordinal)
                && dataField.EndsWith("]", StringComparison.Ordinal)
            )
            {
                ReadOnlySpan<char> span = dataField.AsSpan(5, dataField.Length - 6);
                if (int.TryParse(span, out int parsedIndex) && 0 <= parsedIndex)
                {
                    ArrayIndexCache[dataField] = parsedIndex;
                    index = parsedIndex;
                    return true;
                }
            }

            ArrayIndexCache[dataField] = -1;
            index = -1;
            return false;
        }
    }
#endif
}
