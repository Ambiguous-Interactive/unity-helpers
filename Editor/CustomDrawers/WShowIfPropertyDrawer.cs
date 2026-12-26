// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.CustomDrawers
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using Extensions;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers.Utils;
    using WallstopStudios.UnityHelpers.Utils;

    [CustomPropertyDrawer(typeof(WShowIfAttribute))]
    public sealed class WShowIfPropertyDrawer : PropertyDrawer
    {
        /// <summary>
        /// The standard property name for C# indexers ("Item").
        /// </summary>
        private const string IndexerPropertyName = "Item";

        /// <summary>
        /// Maximum number of types to cache accessor dictionaries for.
        /// This prevents unbounded memory growth in large projects with many types.
        /// </summary>
        private const int MaxCachedAccessorTypes = 500;

        /// <summary>
        /// Maximum number of accessors to cache per type.
        /// This prevents unbounded growth for types with many conditional fields.
        /// </summary>
        private const int MaxAccessorsPerType = 100;

        /// <summary>
        /// Maximum number of condition property cache entries.
        /// While this cache is cleared every frame, this limit prevents runaway growth
        /// within a single frame when many properties are evaluated.
        /// </summary>
        private const int MaxConditionPropertyCacheSize = 10000;

        private static readonly Func<object, string, object> ReadCondition = ReadConditionValue;
        private static readonly char[] MemberPathSeparators = { '.', '[' };
        private static readonly Dictionary<
            Type,
            Dictionary<string, Func<object, object>>
        > CachedAccessors = new();
        private static readonly object[] EmptyParameters = Array.Empty<object>();
        private static readonly Dictionary<
            (
                int serializedObjectHash,
                long instanceId,
                string propertyPath,
                Type ownerType,
                string conditionField
            ),
            (SerializedProperty property, bool onRoot)
        > ConditionPropertyCache = new();

        [ThreadStatic]
        private static object[] _singleIndexArgs;

        private static int _lastConditionCacheFrame = -1;

        /// <summary>
        /// Checks whether every [WShowIf] condition on a property allows it to be visible.
        /// This method should be called by custom editors before drawing properties
        /// to properly handle conditional visibility for arrays/lists.
        /// </summary>
        /// <param name="property">The serialized property to check.</param>
        /// <returns>True if the property should be shown, false if it should be hidden.</returns>
        public static bool ShouldShowProperty(SerializedProperty property)
        {
            if (property == null)
            {
                return true;
            }

            object owner = property.GetEnclosingObject(out FieldInfo fieldInfo);
            return EvaluateShowConditions(
                property,
                owner,
                ShowIfConditionEvaluator.GetConditions(fieldInfo)
            );
        }

        /// <summary>
        /// Clears all caches used by WShowIfPropertyDrawer.
        /// Called during domain reload to prevent stale references.
        /// </summary>
        internal static void ClearCache()
        {
            CachedAccessors.Clear();
            ConditionPropertyCache.Clear();
            ShowIfConditionEvaluator.ClearCache();
            _lastConditionCacheFrame = -1;
        }

        private static bool EvaluateShowConditions(
            SerializedProperty property,
            object owner,
            WShowIfAttribute[] conditions
        )
        {
            foreach (WShowIfAttribute condition in conditions)
            {
                if (!EvaluateShowCondition(property, owner, condition))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool EvaluateShowCondition(
            SerializedProperty property,
            object owner,
            WShowIfAttribute showIf
        )
        {
            (SerializedProperty serialized, bool onRoot) = GetConditionProperty(
                property,
                owner?.GetType(),
                showIf.conditionField
            );
            if (serialized != null)
            {
                return !TryEvaluateCondition(serialized, showIf, out bool result) || result;
            }

            object source = onRoot ? property.serializedObject.targetObject : owner;
            return source == null
                || ShowIfConditionEvaluator.EvaluateReflectedCondition(
                    source,
                    showIf,
                    ReadCondition
                );
        }

        private static object ReadConditionValue(object owner, string conditionField)
        {
            return GetAccessor(owner.GetType(), conditionField)(owner);
        }

        private static bool IsArrayElement(SerializedProperty property)
        {
            // A field inside an element, such as "items.Array.data[0].speed", decides for itself.
            string propertyPath = property?.propertyPath;
            return !string.IsNullOrWhiteSpace(propertyPath) && propertyPath[^1] == ']';
        }

        private static bool TryEvaluateCondition(
            SerializedProperty conditionProperty,
            WShowIfAttribute showIf,
            out bool shouldShow
        )
        {
            if (conditionProperty == null)
            {
                shouldShow = true;
                return false;
            }

            object conditionValue;
            if (conditionProperty.propertyType == SerializedPropertyType.Boolean)
            {
                conditionValue = conditionProperty.boolValue;
            }
            else
            {
                conditionValue = conditionProperty.GetTargetObjectWithField(out _);
            }

            return ShowIfConditionEvaluator.TryEvaluateCondition(
                conditionValue,
                showIf,
                out shouldShow
            );
        }

        /// <summary>
        /// Resolves a serialized-property path, accepting a property's source name where the data
        /// actually lives on its compiler-generated backing field.
        /// </summary>
        /// <remarks>
        /// The source name is tried first, so a real field named exactly like some other type's
        /// property still wins, and nothing that resolved before resolves differently now.
        /// </remarks>
        private static SerializedProperty FindPropertyOrBackingField(
            SerializedObject serializedObject,
            string path
        )
        {
            SerializedProperty resolved = serializedObject.FindProperty(path);
            if (resolved != null || string.IsNullOrWhiteSpace(path))
            {
                return resolved;
            }

            int separatorIndex = path.LastIndexOf('.');
            string leaf = separatorIndex < 0 ? path : path.Substring(separatorIndex + 1);
            string backingLeaf = SerializedMemberNames.BackingFieldFor(leaf);
            if (string.Equals(leaf, backingLeaf, StringComparison.Ordinal))
            {
                return null;
            }

            string backingPath =
                separatorIndex < 0
                    ? backingLeaf
                    : path.Substring(0, separatorIndex + 1) + backingLeaf;
            return serializedObject.FindProperty(backingPath);
        }

        private static (SerializedProperty property, bool onRoot) GetConditionProperty(
            SerializedProperty property,
            Type ownerType,
            string conditionField
        )
        {
            int currentFrame = Time.frameCount;
            if (_lastConditionCacheFrame != currentFrame)
            {
                ConditionPropertyCache.Clear();
                _lastConditionCacheFrame = currentFrame;
            }

            SerializedObject serializedObject = property.serializedObject;
            UnityEngine.Object target = serializedObject?.targetObject;
            int serializedObjectHash = serializedObject?.GetHashCode() ?? 0;
            long instanceId = target != null ? target.GetUnityObjectId() : 0;
            string propertyPath = property.propertyPath ?? string.Empty;
            (int, long, string, Type, string) cacheKey = (
                serializedObjectHash,
                instanceId,
                propertyPath,
                ownerType,
                conditionField
            );

            if (
                EditorCacheHelper.TryGetFromBoundedLRUCache(
                    ConditionPropertyCache,
                    cacheKey,
                    out (SerializedProperty property, bool onRoot) cached
                )
            )
            {
                return cached;
            }

            // For a collection element its attributes belong to the collection field.
            int fieldEnd = propertyPath.EndsWith("]", StringComparison.Ordinal)
                ? propertyPath.LastIndexOf(".Array.data[", StringComparison.Ordinal)
                : propertyPath.Length;
            int separator = fieldEnd <= 0 ? -1 : propertyPath.LastIndexOf('.', fieldEnd - 1);
            SerializedProperty found =
                separator < 0
                    ? null
                    : FindPropertyOrBackingField(
                        serializedObject,
                        propertyPath.Substring(0, separator + 1) + conditionField
                    );

            // A computed sibling takes precedence over a serialized field on the root.
            bool onRoot = separator < 0;
            if (found == null && !onRoot && ownerType != null)
            {
                int end = conditionField.IndexOfAny(MemberPathSeparators);
                string firstMember = end < 0 ? conditionField : conditionField.Substring(0, end);
                onRoot = ShowIfConditionEvaluator.ResolveMember(ownerType, firstMember) == null;
            }

            if (onRoot)
            {
                found = FindPropertyOrBackingField(serializedObject, conditionField);
            }

            EditorCacheHelper.AddToBoundedCache(
                ConditionPropertyCache,
                cacheKey,
                (found, onRoot),
                MaxConditionPropertyCacheSize
            );
            return (found, onRoot);
        }

        private static Func<object, object> GetAccessor(Type ownerType, string memberPath)
        {
            if (
                !CachedAccessors.TryGetValue(
                    ownerType,
                    out Dictionary<string, Func<object, object>> cachedForType
                )
            )
            {
                if (MaxCachedAccessorTypes <= CachedAccessors.Count)
                {
                    return BuildAccessor(ownerType, memberPath);
                }

                cachedForType = new Dictionary<string, Func<object, object>>(
                    StringComparer.Ordinal
                );
                CachedAccessors[ownerType] = cachedForType;
            }

            if (!cachedForType.TryGetValue(memberPath, out Func<object, object> accessor))
            {
                accessor = BuildAccessor(ownerType, memberPath);
                if (cachedForType.Count < MaxAccessorsPerType)
                {
                    cachedForType[memberPath] = accessor;
                }
            }

            return accessor;
        }

        private static Func<object, object> BuildAccessor(Type ownerType, string memberPath)
        {
            if (string.IsNullOrWhiteSpace(memberPath))
            {
                return static _ => null;
            }

            using PooledResource<List<MemberPathSegment>> segmentsLease =
                Buffers<MemberPathSegment>.GetList(4, out List<MemberPathSegment> segments);

            ParseMemberPath(memberPath, segments);
            int segmentsCount = segments.Count;
            if (segmentsCount == 0)
            {
                return static _ => null;
            }

            List<Func<object, object>> steps = new(segmentsCount);
            Type currentType = ownerType;

            for (int segmentIndex = 0; segmentIndex < segmentsCount; segmentIndex += 1)
            {
                MemberPathSegment segment = segments[segmentIndex];
                MemberAccessor memberAccessor = ResolveMemberAccessor(
                    currentType,
                    segment.MemberName
                );
                if (!memberAccessor.IsValid)
                {
                    Debug.LogError(
                        $"Failed to resolve conditional member '{segment.MemberName}' on {currentType.FullName} while evaluating '{memberPath}'."
                    );
                    return static _ => null;
                }

                steps.Add(memberAccessor.Getter);
                currentType = memberAccessor.ValueType ?? typeof(object);

                if (segment.Indices.Length == 0)
                {
                    continue;
                }

                int segmentIndicesLength = segment.Indices.Length;
                for (
                    int indexPosition = 0;
                    indexPosition < segmentIndicesLength;
                    indexPosition += 1
                )
                {
                    IndexAccessor indexAccessor = CreateIndexAccessor(
                        currentType,
                        segment.Indices[indexPosition]
                    );
                    if (!indexAccessor.IsValid)
                    {
                        Debug.LogError(
                            $"Failed to resolve index accessor for '{segment.MemberName}' on {currentType.FullName} while evaluating '{memberPath}'."
                        );
                        return static _ => null;
                    }

                    steps.Add(indexAccessor.Getter);
                    currentType = indexAccessor.ElementType ?? typeof(object);
                }
            }

            return instance =>
            {
                int stepsCount = steps.Count;
                object current = instance;
                for (int stepIndex = 0; stepIndex < stepsCount; stepIndex += 1)
                {
                    if (current == null)
                    {
                        return null;
                    }

                    current = steps[stepIndex](current);
                }

                return current;
            };
        }

        private static MemberAccessor ResolveMemberAccessor(Type type, string memberName)
        {
            MemberInfo memberInfo = ShowIfConditionEvaluator.ResolveMember(type, memberName);
            if (memberInfo == null)
            {
                return MemberAccessor.Invalid;
            }

            if (memberInfo is FieldInfo field)
            {
                return new MemberAccessor(ReflectionHelpers.GetFieldGetter(field), field.FieldType);
            }

            if (memberInfo is PropertyInfo propertyInfo && propertyInfo.CanRead)
            {
                return new MemberAccessor(
                    ReflectionHelpers.GetPropertyGetter(propertyInfo),
                    propertyInfo.PropertyType
                );
            }

            if (memberInfo is MethodInfo methodInfo)
            {
                if (methodInfo.ReturnType == typeof(void))
                {
                    Debug.LogWarning(
                        $"WShowIf member '{memberName}' on {type.FullName} returns void and cannot be used as a condition."
                    );
                    return MemberAccessor.Invalid;
                }

                Func<object, object[], object> invoker = ReflectionHelpers.GetMethodInvoker(
                    methodInfo
                );
                return new MemberAccessor(
                    instance => invoker(instance, EmptyParameters),
                    methodInfo.ReturnType
                );
            }

            return MemberAccessor.Invalid;
        }

        private static IndexAccessor CreateIndexAccessor(Type collectionType, int index)
        {
            if (collectionType == null)
            {
                return IndexAccessor.Invalid;
            }

            if (collectionType.IsArray)
            {
                Type elementType = collectionType.GetElementType() ?? typeof(object);
                return new IndexAccessor(
                    value =>
                    {
                        Array array = value as Array;
                        if (array == null || index < 0 || array.Length <= index)
                        {
                            return null;
                        }

                        return array.GetValue(index);
                    },
                    elementType
                );
            }

            if (typeof(IList).IsAssignableFrom(collectionType))
            {
                Type elementType = ResolveListElementType(collectionType);
                return new IndexAccessor(
                    value =>
                    {
                        IList list = value as IList;
                        if (list == null || index < 0 || list.Count <= index)
                        {
                            return null;
                        }

                        return list[index];
                    },
                    elementType
                );
            }

            Type readOnlyListInterface = GetGenericInterface(
                collectionType,
                typeof(IReadOnlyList<>)
            );
            if (readOnlyListInterface != null)
            {
                Type elementType = readOnlyListInterface.GetGenericArguments()[0];
                return new IndexAccessor(
                    value =>
                    {
                        if (value == null)
                        {
                            return null;
                        }

                        PropertyInfo indexer = readOnlyListInterface.GetProperty(
                            IndexerPropertyName
                        );
                        if (indexer == null)
                        {
                            return null;
                        }

                        try
                        {
                            _singleIndexArgs ??= new object[1];
                            _singleIndexArgs[0] = index;
                            return indexer.GetValue(value, _singleIndexArgs);
                        }
                        catch
                        {
                            return null;
                        }
                    },
                    elementType
                );
            }

            if (typeof(IEnumerable).IsAssignableFrom(collectionType))
            {
                Type elementType = ResolveEnumerableElementType(collectionType);
                return new IndexAccessor(
                    value =>
                    {
                        IEnumerable enumerable = value as IEnumerable;
                        if (enumerable == null)
                        {
                            return null;
                        }

                        int current = 0;
                        foreach (object item in enumerable)
                        {
                            if (current == index)
                            {
                                return item;
                            }

                            current += 1;
                        }

                        return null;
                    },
                    elementType
                );
            }

            return IndexAccessor.Invalid;
        }

        private static void ParseMemberPath(string memberPath, List<MemberPathSegment> segments)
        {
            if (segments == null)
            {
                throw new ArgumentNullException(nameof(segments));
            }

            segments.Clear();

            if (string.IsNullOrWhiteSpace(memberPath))
            {
                return;
            }

            string[] rawSegments = memberPath.Split('.');
            using PooledResource<List<int>> indicesLease = Buffers<int>.List.Get(
                out List<int> indices
            );

            int rawSegmentsLength = rawSegments.Length;
            for (int index = 0; index < rawSegmentsLength; index += 1)
            {
                string raw = rawSegments[index];
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string name = raw;
                indices.Clear();

                int bracket = raw.IndexOf('[');
                if (0 <= bracket)
                {
                    name = raw.Substring(0, bracket);
                    int rawLength = raw.Length;
                    int cursor = bracket;
                    while (cursor < rawLength && 0 <= (cursor = raw.IndexOf('[', cursor)))
                    {
                        int endBracket = raw.IndexOf(']', cursor + 1);
                        if (endBracket < 0)
                        {
                            break;
                        }

                        string slice = raw.Substring(cursor + 1, endBracket - cursor - 1);
                        if (int.TryParse(slice, out int parsedIndex))
                        {
                            indices.Add(parsedIndex);
                        }
                        cursor = endBracket + 1;
                    }
                }

                MemberPathSegment segment = new(
                    name,
                    0 < indices.Count ? indices.ToArray() : Array.Empty<int>()
                );
                segments.Add(segment);
            }
        }

        private static Type ResolveListElementType(Type type)
        {
            if (type.IsGenericType)
            {
                Type[] args = type.GetGenericArguments();
                if (args.Length == 1)
                {
                    return args[0];
                }
            }

            return typeof(object);
        }

        private static Type ResolveEnumerableElementType(Type type)
        {
            Type genericInterface = GetGenericInterface(type, typeof(IEnumerable<>));
            if (genericInterface != null)
            {
                Type[] args = genericInterface.GetGenericArguments();
                if (args.Length == 1)
                {
                    return args[0];
                }
            }

            return typeof(object);
        }

        private static Type GetGenericInterface(Type type, Type interfaceTemplate)
        {
            if (
                type.IsInterface
                && type.IsGenericType
                && type.GetGenericTypeDefinition() == interfaceTemplate
            )
            {
                return type;
            }

            Type[] interfaces = type.GetInterfaces();
            int interfacesLength = interfaces.Length;
            for (int index = 0; index < interfacesLength; index += 1)
            {
                Type candidate = interfaces[index];
                if (
                    candidate.IsGenericType
                    && candidate.GetGenericTypeDefinition() == interfaceTemplate
                )
                {
                    return candidate;
                }
            }

            return null;
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (!ShouldShowInternal(property))
            {
                return 0f;
            }

            return EditorGUI.GetPropertyHeight(property, label, true);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (ShouldShowInternal(property))
            {
                EditorGUI.PropertyField(position, property, label, true);
            }
        }

        internal bool ShouldShow(SerializedProperty property)
        {
            // Unity invokes collection drawers per element; hiding elements while the container remains visible corrupts layout.
            if (IsArrayElement(property))
            {
                return true;
            }

            // A drawer between two conditions, such as Range, ends the chain, so each drawer checks them all.
            object owner = property.GetEnclosingObject(out _);
            WShowIfAttribute[] conditions = ShowIfConditionEvaluator.GetConditions(fieldInfo);
            if (1 < conditions.Length)
            {
                return EvaluateShowConditions(property, owner, conditions);
            }

            return attribute is not WShowIfAttribute showIf
                || EvaluateShowCondition(property, owner, showIf);
        }

        private bool ShouldShowInternal(SerializedProperty property)
        {
            return ShouldShow(property);
        }

        private readonly struct MemberAccessor
        {
            public static readonly MemberAccessor Invalid = new(null, null);

            public Func<object, object> Getter { get; }

            public Type ValueType { get; }

            public bool IsValid => Getter != null;

            public MemberAccessor(Func<object, object> getter, Type valueType)
            {
                Getter = getter;
                ValueType = valueType;
            }
        }

        private readonly struct IndexAccessor
        {
            public static readonly IndexAccessor Invalid = new(null, null);

            public Func<object, object> Getter { get; }

            public Type ElementType { get; }

            public bool IsValid => Getter != null;

            public IndexAccessor(Func<object, object> getter, Type elementType)
            {
                Getter = getter;
                ElementType = elementType;
            }
        }

        private readonly struct MemberPathSegment
        {
            public string MemberName { get; }

            public int[] Indices { get; }

            public MemberPathSegment(string memberName, int[] indices)
            {
                MemberName = memberName;
                Indices = indices;
            }
        }
    }
#endif
}
