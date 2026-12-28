// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils.WButton
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters;

    internal static class WButtonValueUtility
    {
        internal static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = false,
            IncludeFields = true,
        };

        // Without converters, a Rect also lists values that undo an edit.
        private static readonly JsonSerializerOptions TextOptions = new(JsonOptions)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver
            {
                Modifiers = { HideMembersThatTextCannotSet },
            },
            Converters =
            {
                QuaternionConverter.Instance,
                RectConverter.Instance,
                RectIntConverter.Instance,
                BoundsConverter.Instance,
                BoundsIntConverter.Instance,
            },
        };

        private static readonly ConcurrentDictionary<Type, Func<object>> ParameterlessFactoryCache =
            new();
        private static readonly ConcurrentDictionary<Type, byte> UnsupportedFactoryTypes = new();

        internal static object CloneValue(object value)
        {
            switch (value)
            {
                case Array array:
                {
                    Array clone = (Array)array.Clone();
                    Type elementType = clone.GetType().GetElementType();
                    // Curves and inner arrays are shared by a plain clone, so a method could change the stored ones.
                    if (elementType == typeof(AnimationCurve) || elementType is { IsArray: true })
                    {
                        int cloneLength = clone.Length;
                        for (int index = 0; index < cloneLength; ++index)
                        {
                            clone.SetValue(CloneValue(clone.GetValue(index)), index);
                        }
                    }

                    return clone;
                }
                case AnimationCurve curve:
                {
                    AnimationCurve clone = new(curve.keys)
                    {
                        preWrapMode = curve.preWrapMode,
                        postWrapMode = curve.postWrapMode,
                    };
                    return clone;
                }
                default:
                    return value;
            }
        }

        internal static bool ValuesEqual(object left, object right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null)
            {
                return false;
            }

            if (left is not Array leftArray || right is not Array rightArray)
            {
                return left.Equals(right);
            }

            if (leftArray.Length != rightArray.Length)
            {
                return false;
            }

            int leftArrayLength = leftArray.Length;
            for (int index = 0; index < leftArrayLength; ++index)
            {
                object leftElement = leftArray.GetValue(index);
                object rightElement = rightArray.GetValue(index);
                if (!ValuesEqual(leftElement, rightElement))
                {
                    return false;
                }
            }

            return true;
        }

        // Blank text means the default value, but a space is also a character.
        internal static bool IsBlank(Type type, string text)
        {
            return (Nullable.GetUnderlyingType(type) ?? type) == typeof(char)
                ? string.IsNullOrEmpty(text)
                : string.IsNullOrWhiteSpace(text);
        }

        // Returns text that TryParse reads back, or no text when the value has none.
        internal static string ToText(object value)
        {
            if (value is null or '\0')
            {
                return string.Empty;
            }

            try
            {
                Type type = value.GetType();
                string json = JsonSerializer.Serialize(value, type, TextOptions);
                if (json[0] != '"')
                {
                    return json;
                }

                string unquoted = JsonSerializer.Deserialize<string>(json);
                return IsUnquotedText(type, unquoted) ? unquoted : json;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        internal static bool TryParse(
            Type targetType,
            string text,
            out object value,
            out string error
        )
        {
            bool parsed = TryDeserialize(
                targetType,
                text,
                out object parsedValue,
                out string parseError
            );
            if (!parsed && IsUnquotedText(targetType, text))
            {
                parsed = TryDeserialize(
                    targetType,
                    JsonSerializer.Serialize(text),
                    out parsedValue,
                    out _
                );
            }

            value = parsedValue;
            error = parsed ? null : parseError;
            return parsed;
        }

        // The method must receive what the field shows before anyone edits it.
        internal static object CreateUntouchedValue(Type type)
        {
            if (type == typeof(Color))
            {
                return Color.white;
            }

            if (type == typeof(Quaternion))
            {
                return Quaternion.identity;
            }

            if (type == typeof(AnimationCurve))
            {
                return AnimationCurve.Linear(0f, 0f, 1f, 1f);
            }

            // A ref struct such as Span cannot be boxed. The invoker reports it.
            if (!type.IsValueType || type.IsByRefLike || Nullable.GetUnderlyingType(type) != null)
            {
                return null;
            }

            return TryCreateInstance(type, out object created)
                ? created
                : Array.CreateInstance(type, 1).GetValue(0);
        }

        internal static bool TryCreateInstance(Type type, out object value)
        {
            if (type == null)
            {
                value = null;
                return false;
            }

            if (ParameterlessFactoryCache.TryGetValue(type, out Func<object> cached))
            {
                value = cached();
                return value != null;
            }

            if (UnsupportedFactoryTypes.ContainsKey(type))
            {
                value = null;
                return false;
            }

            try
            {
                Func<object> factory = ParameterlessFactoryCache.GetOrAdd(
                    type,
                    ReflectionHelpers.GetParameterlessConstructor(type)
                );
                value = factory();
                return value != null;
            }
            catch (ArgumentException)
            {
                UnsupportedFactoryTypes.TryAdd(type, 0);
                value = null;
                return false;
            }
        }

        private static void HideMembersThatTextCannotSet(JsonTypeInfo type)
        {
            if (type.Kind != JsonTypeInfoKind.Object)
            {
                return;
            }

            ParameterInfo[] parameters = GetJsonConstructorParameters(type.Type);
            foreach (JsonPropertyInfo property in type.Properties)
            {
                if (property.Set != null || IsSetByConstructor(property, parameters))
                {
                    continue;
                }

                if (IsFilledInPlace(property, type))
                {
                    // Text cannot create a missing value or add to a collection of a fixed size.
                    property.ShouldSerialize = static (_, value) =>
                        value
                            is not (
                                null
                                or IList { IsFixedSize: true }
                                or IDictionary { IsFixedSize: true }
                            );
                }
                else
                {
                    property.Get = null;
                }
            }
        }

        // Text goes into the list or the object that a read-only member already holds.
        private static bool IsFilledInPlace(JsonPropertyInfo property, JsonTypeInfo type)
        {
            JsonObjectCreationHandling? handling = property.ObjectCreationHandling
                ?? type.PreferredPropertyObjectCreationHandling;
            return handling == JsonObjectCreationHandling.Populate
                && CanFill(property.PropertyType, type.Options);
        }

        // System.Text.Json cannot fill an array, a type such as IReadOnlyList or one with its own converter.
        private static bool CanFill(Type type, JsonSerializerOptions options)
        {
            if (
                type.IsValueType
                || type.IsArray
                || type.IsDefined(typeof(JsonConverterAttribute), inherit: false)
            )
            {
                return false;
            }

            JsonTypeInfoKind kind = JsonTypeInfo.CreateJsonTypeInfo(type, options).Kind;
            if (kind is JsonTypeInfoKind.Object or JsonTypeInfoKind.None)
            {
                return kind == JsonTypeInfoKind.Object;
            }

            return typeof(ICollection).IsAssignableFrom(type)
                || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ICollection<>))
                || ReflectionHelpers.TryGetImplementedGenericInterface(
                    type,
                    typeof(ICollection<>),
                    out _
                );
        }

        // A constructor can set a read-only member, as in Circle.
        private static bool IsSetByConstructor(
            JsonPropertyInfo property,
            ParameterInfo[] parameters
        )
        {
            string name = (property.AttributeProvider as MemberInfo)?.Name;
            foreach (ParameterInfo parameter in parameters)
            {
                if (
                    parameter.ParameterType == property.PropertyType
                    && string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return true;
                }
            }

            return false;
        }

        // Follows the rules of System.Text.Json. Unity 6000.6 has version 8, which does not report its choice.
        private static ParameterInfo[] GetJsonConstructorParameters(Type type)
        {
            ConstructorInfo[] constructors = type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );
            ConstructorInfo chosen = null;
            int publicCount = 0;
            foreach (ConstructorInfo constructor in constructors)
            {
                if (constructor.IsDefined(typeof(JsonConstructorAttribute), inherit: false))
                {
                    return constructor.GetParameters();
                }

                if (constructor.IsPublic)
                {
                    chosen = constructor;
                    ++publicCount;
                }
            }

            bool usesOnlyConstructor =
                !type.IsValueType
                || (
                    type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
                );
            return usesOnlyConstructor && publicCount == 1
                ? chosen.GetParameters()
                : Array.Empty<ParameterInfo>();
        }

        /*
            JSON stores values such as Guid and DateTime as strings, but nobody types the quotes. Text that is valid JSON
            already has a meaning, so 7 is not a TimeSpan of seven days. A char is the exception: 7 is also a character.
        */
        private static bool IsUnquotedText(Type targetType, string text)
        {
            Type valueType = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (!valueType.IsValueType)
            {
                return false;
            }

            return valueType == typeof(char)
                || !TryDeserialize(typeof(JsonElement), text, out _, out _);
        }

        private static bool TryDeserialize(
            Type targetType,
            string json,
            out object value,
            out string error
        )
        {
            try
            {
                value = JsonSerializer.Deserialize(json, targetType, TextOptions);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                value = null;
                error = ex.Message;
                return false;
            }
        }
    }
#endif
}
