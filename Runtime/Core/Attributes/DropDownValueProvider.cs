// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Attributes
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;

    internal static class DropDownValueProvider<T>
    {
        private static readonly Func<T[]> EmptyFactory = () => Array.Empty<T>();

        public static Func<T[]> FromList(T[] values)
        {
            if (values == null)
            {
                return EmptyFactory;
            }

            return () => values;
        }

        public static Func<T[]> FromMethod(
            Type providerType,
            string methodName,
            string attributeName
        )
        {
            if (providerType == null)
            {
                Debug.LogWarning($"{attributeName}: Provider type cannot be null.");
                return EmptyFactory;
            }

            if (string.IsNullOrWhiteSpace(methodName))
            {
                Debug.LogWarning($"{attributeName}: Method name cannot be null or empty.");
                return EmptyFactory;
            }

            MethodInfo resolved = ResolveProviderMethod(providerType, methodName);
            if (resolved == null)
            {
                Debug.LogWarning(
                    $"{attributeName}: Could not locate a parameterless static method named '{methodName}' on {providerType.FullName} that returns {typeof(T).Name} values."
                );
                return EmptyFactory;
            }

            T[] previous = Array.Empty<T>();
            return DropDownValueProvider.CreateMethodFactory<T>(
                resolved,
                providerType,
                attributeName,
                Read
            );

            T[] Read(object result)
            {
                if (result == null)
                {
                    previous = Array.Empty<T>();
                    return previous;
                }

                if (result is not IEnumerable<T> enumerable)
                {
                    Debug.LogWarning(
                        $"{attributeName}: Method '{providerType.FullName}.{methodName}' returned incompatible type '{result.GetType().FullName}'. Expected {typeof(T).Name}[] or IEnumerable<{typeof(T).Name}>."
                    );
                    previous = Array.Empty<T>();
                    return previous;
                }

                Snapshot snapshot = new(previous, typeof(T));
                foreach (T entry in enumerable.AsValueEnumerableRequired())
                {
                    snapshot.Add(entry);
                }
                previous = snapshot.Finish();
                return previous;
            }
        }

        // A caller can edit the last projection even when its backing options are unchanged.
        internal static T[] Project(object[] options, T[] previous, Func<object, T> convert)
        {
            int count = options.Length;
            T[] result = previous?.Length == count ? previous : new T[count];
            for (int i = 0; i < count; ++i)
            {
                T value = convert(options[i]);
                if (ReferenceEquals(previous, result))
                {
                    bool unchanged =
                        typeof(T) == typeof(int)
                            ? EqualityComparer<T>.Default.Equals(value, previous[i])
                            : ReferenceEquals(value, previous[i]);
                    if (unchanged)
                    {
                        continue;
                    }
                    result = new T[count];
                    Array.Copy(previous, result, i);
                }
                result[i] = value;
            }
            return result;
        }

        private static MethodInfo ResolveProviderMethod(
            Type providerType,
            string methodName,
            bool requireEnumerable = true
        )
        {
            MethodInfo[] methods = providerType.GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            );

            int methodsLength = methods.Length;
            for (int index = 0; index < methodsLength; index += 1)
            {
                MethodInfo candidate = methods[index];
                if (!string.Equals(candidate.Name, methodName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (candidate.GetParameters().Length != 0)
                {
                    continue;
                }

                ParameterInfo returnParameter = candidate.ReturnParameter;
                if (returnParameter == null)
                {
                    continue;
                }

                Type returnType = returnParameter.ParameterType;
                if (returnType == typeof(T[]))
                {
                    return candidate;
                }

                if (typeof(IEnumerable<T>).IsAssignableFrom(returnType))
                {
                    return candidate;
                }
            }

            return null;
        }

        // Compare a possibly lazy provider against the last public result in one pass.
        internal struct Snapshot
        {
            private readonly T[] _previous;
            private readonly Type _valueType;
            private List<T> _changed;
            private int _matched;

            internal Snapshot(T[] previous, Type valueType)
            {
                _previous = previous;
                _valueType = valueType;
                _changed = null;
                _matched = 0;
            }

            private static bool Matches(object value, object prior, Type valueType)
            {
                if (ReferenceEquals(value, prior))
                {
                    return true;
                }

                // Only compare known scalar types by value. Custom equality can ignore fields.
                if (valueType == typeof(float))
                {
                    return value is float single
                        && prior is float oldSingle
                        && BitConverter.SingleToInt32Bits(single)
                            == BitConverter.SingleToInt32Bits(oldSingle);
                }
                if (valueType == typeof(double))
                {
                    return value is double number
                        && prior is double oldNumber
                        && BitConverter.DoubleToInt64Bits(number)
                            == BitConverter.DoubleToInt64Bits(oldNumber);
                }
                return (valueType.IsPrimitive || valueType.IsEnum) && Equals(value, prior);
            }

            internal void Add(T value)
            {
                if (_changed == null)
                {
                    if (
                        _matched < _previous.Length
                        && Matches(value, _previous[_matched], _valueType)
                    )
                    {
                        ++_matched;
                        return;
                    }

                    _changed = new List<T>(_previous.Length);
                    for (int i = 0; i < _matched; ++i)
                    {
                        _changed.Add(_previous[i]);
                    }
                }
                _changed.Add(value);
            }

            internal T[] Finish()
            {
                if (_changed != null)
                {
                    return _changed.ToArray();
                }
                if (_matched == _previous.Length)
                {
                    return _previous;
                }
                if (_matched == 0)
                {
                    return Array.Empty<T>();
                }

                T[] shorter = new T[_matched];
                Array.Copy(_previous, shorter, _matched);
                return shorter;
            }
        }
    }

    internal static class DropDownValueProvider
    {
        private static readonly Func<object[]> EmptyFactory = () => Array.Empty<object>();

        public static Func<object[]> FromList(Type valueType, object[] values, string attributeName)
        {
            if (valueType == null)
            {
                Debug.LogWarning($"{attributeName}: Value type cannot be null.");
                return EmptyFactory;
            }

            if (values == null || values.Length == 0)
            {
                return EmptyFactory;
            }

            Normalizer normalizer = new(valueType, attributeName);
            normalizer.Read(values);
            return () => normalizer.Read(values);
        }

        public static Func<object[]> FromMethod(
            Type providerType,
            string methodName,
            Type valueType,
            string attributeName,
            bool logErrorIfNotFound = true
        )
        {
            if (valueType == null)
            {
                Debug.LogWarning($"{attributeName}: Value type cannot be null.");
                return logErrorIfNotFound ? EmptyFactory : null;
            }

            if (providerType == null)
            {
                Debug.LogWarning($"{attributeName}: Provider type cannot be null.");
                return logErrorIfNotFound ? EmptyFactory : null;
            }

            if (string.IsNullOrWhiteSpace(methodName))
            {
                Debug.LogWarning($"{attributeName}: Method name cannot be null or empty.");
                return logErrorIfNotFound ? EmptyFactory : null;
            }

            MethodInfo resolved = ResolveProviderMethod(providerType, methodName);
            if (resolved == null)
            {
                if (logErrorIfNotFound)
                {
                    Debug.LogWarning(
                        $"{attributeName}: Could not locate a parameterless static method named '{methodName}' on {providerType.FullName} that returns enumerable values."
                    );
                    return EmptyFactory;
                }
                return null;
            }

            return CreateMethodFactory(resolved, providerType, valueType, attributeName);
        }

        public static Func<object[]> FromMethod(
            Type providerType,
            string methodName,
            string attributeName,
            out Type resolvedValueType,
            bool logErrorIfNotFound = true
        )
        {
            if (providerType == null)
            {
                Debug.LogWarning($"{attributeName}: Provider type cannot be null.");
                resolvedValueType = typeof(object);
                return logErrorIfNotFound ? EmptyFactory : null;
            }

            if (string.IsNullOrWhiteSpace(methodName))
            {
                Debug.LogWarning($"{attributeName}: Method name cannot be null or empty.");
                resolvedValueType = typeof(object);
                return logErrorIfNotFound ? EmptyFactory : null;
            }

            MethodInfo resolved = ResolveProviderMethod(
                providerType,
                methodName,
                requireEnumerable: false
            );
            if (resolved == null)
            {
                if (logErrorIfNotFound)
                {
                    Debug.LogWarning(
                        $"{attributeName}: Could not locate a parameterless static method named '{methodName}' on {providerType.FullName} that returns enumerable values."
                    );
                    resolvedValueType = typeof(object);
                    return EmptyFactory;
                }
                resolvedValueType = typeof(object);
                return null;
            }

            if (!TryGetElementType(resolved.ReturnType, out Type elementType))
            {
                if (logErrorIfNotFound)
                {
                    Debug.LogWarning(
                        $"{attributeName}: Method '{providerType.FullName}.{methodName}' must return an array or IEnumerable<T>."
                    );
                    resolvedValueType = typeof(object);
                    return EmptyFactory;
                }
                resolvedValueType = typeof(object);
                return null;
            }

            resolvedValueType = elementType ?? typeof(object);
            return CreateMethodFactory(resolved, providerType, resolvedValueType, attributeName);
        }

        internal static Func<T[]> CreateMethodFactory<T>(
            MethodInfo method,
            Type providerType,
            string attributeName,
            Func<object, T[]> read
        )
        {
            Func<object[], object> invoke = null;
            return () =>
            {
                try
                {
                    invoke ??= ReflectionHelpers.GetStaticMethodInvoker(method);
                    // A lazy provider can throw at any point through enumerator disposal.
                    return read(invoke(Array.Empty<object>()));
                }
                catch (Exception error)
                {
                    LogProviderFailure(error, providerType, method, attributeName);
                    return read(null);
                }
            };
        }

        internal static void LogProviderFailure(
            Exception error,
            Type providerType,
            MethodInfo method,
            string attributeName
        )
        {
            // Reflection fallback wraps provider exceptions. Report the original exception.
            Exception thrown = error is TargetInvocationException { InnerException: { } inner }
                ? inner
                : error;
            Debug.LogWarning(
                $"{attributeName}: Invocation of '{providerType.FullName}.{method.Name}' threw {thrown.GetType().Name}."
            );
        }

        // Compare primitive and string entries before boxing to avoid allocations on repaint.
        internal static object[] BoxOptions<T>(IList<T> values, object[] previous)
        {
            int count = values.Count;
            if (count == 0)
            {
                return Array.Empty<object>();
            }

            bool sameLength = previous.Length == count;
            object[] result = sameLength ? previous : new object[count];
            for (int i = 0; i < count; ++i)
            {
                T value = values[i];
                if (sameLength && MatchesBoxed(value, previous[i]))
                {
                    continue;
                }

                if (ReferenceEquals(result, previous))
                {
                    result = (object[])previous.Clone();
                }
                result[i] = value;
            }
            return result;
        }

        internal static bool TryGetElementType(Type returnType, out Type elementType)
        {
            if (returnType == null || returnType == typeof(void) || returnType == typeof(string))
            {
                elementType = null;
                return false;
            }

            if (returnType.IsArray)
            {
                elementType = returnType.GetElementType();
                return elementType != null;
            }

            if (!typeof(IEnumerable).IsAssignableFrom(returnType))
            {
                elementType = null;
                return false;
            }

            ReadOnlySpan<Type> arguments = ReflectionHelpers.GetGenericArguments(returnType);
            if (arguments.Length == 1)
            {
                elementType = arguments[0];
                return true;
            }

            ReadOnlySpan<Type> matches = ReflectionHelpers.GetImplementedGenericInterfaces(
                returnType,
                typeof(IEnumerable<>),
                includeOpen: true
            );
            if (!matches.IsEmpty)
            {
                ReadOnlySpan<Type> itemTypes = ReflectionHelpers.GetGenericArguments(matches[0]);
                if (itemTypes.Length == 1)
                {
                    elementType = itemTypes[0];
                    return true;
                }
            }

            elementType = typeof(object);
            return true;
        }

        private static Func<object[]> CreateMethodFactory(
            MethodInfo resolved,
            Type providerType,
            Type valueType,
            string attributeName
        )
        {
            Normalizer normalizer = new(valueType, attributeName);
            return CreateMethodFactory<object>(
                resolved,
                providerType,
                attributeName,
                normalizer.Read
            );
        }

        private static bool MatchesBoxed<T>(T value, object previous)
        {
            if (typeof(T) == typeof(string))
            {
                return ReferenceEquals(value, previous);
            }
            if (typeof(T) == typeof(float))
            {
                return previous is float single
                    && BitConverter.SingleToInt32Bits((float)(object)value)
                        == BitConverter.SingleToInt32Bits(single);
            }
            if (typeof(T) == typeof(double))
            {
                return previous is double number
                    && BitConverter.DoubleToInt64Bits((double)(object)value)
                        == BitConverter.DoubleToInt64Bits(number);
            }
            return previous is T prior && EqualityComparer<T>.Default.Equals(value, prior);
        }

        private static MethodInfo ResolveProviderMethod(
            Type providerType,
            string methodName,
            bool requireEnumerable = true
        )
        {
            MethodInfo[] methods = providerType.GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            );

            int methodsLength = methods.Length;
            for (int index = 0; index < methodsLength; index += 1)
            {
                MethodInfo candidate = methods[index];
                if (!string.Equals(candidate.Name, methodName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (candidate.GetParameters().Length != 0)
                {
                    continue;
                }

                ParameterInfo returnParameter = candidate.ReturnParameter;
                if (returnParameter == null)
                {
                    continue;
                }

                Type returnType = returnParameter.ParameterType;
                if (returnType == typeof(void))
                {
                    continue;
                }

                bool isEnumerable =
                    returnType.IsArray
                    || (
                        returnType != typeof(string)
                        && typeof(IEnumerable).IsAssignableFrom(returnType)
                    );

                if (requireEnumerable)
                {
                    if (isEnumerable)
                    {
                        return candidate;
                    }

                    continue;
                }

                if (returnType == typeof(string))
                {
                    continue;
                }

                if (isEnumerable)
                {
                    return candidate;
                }

                return candidate;
            }

            return null;
        }

        private static bool TryConvertValue(object value, Type targetType, out object converted)
        {
            if (value == null)
            {
                if (targetType.IsValueType && Nullable.GetUnderlyingType(targetType) == null)
                {
                    converted = null;
                    return false;
                }

                converted = null;
                return true;
            }

            if (targetType.IsInstanceOfType(value))
            {
                converted = value;
                return true;
            }

            try
            {
                if (targetType.IsEnum)
                {
                    return TryConvertEnum(value, targetType, out converted);
                }

                Type underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
                converted = Convert.ChangeType(
                    value,
                    underlying,
                    System.Globalization.CultureInfo.InvariantCulture
                );
                return true;
            }
            catch (Exception)
            {
                converted = null;
                return false;
            }
        }

        private static bool TryConvertEnum(object value, Type targetType, out object converted)
        {
            try
            {
                if (value is string stringValue)
                {
                    converted = Enum.Parse(targetType, stringValue, true);
                    return true;
                }

                Type underlying = Enum.GetUnderlyingType(targetType);
                object numeric = Convert.ChangeType(
                    value,
                    underlying,
                    System.Globalization.CultureInfo.InvariantCulture
                );
                converted = Enum.ToObject(targetType, numeric);
                return true;
            }
            catch (Exception)
            {
                converted = null;
                return false;
            }
        }

        private sealed class Normalizer
        {
            private readonly Type _valueType;
            private readonly string _attributeName;
            private object[] _previous = Array.Empty<object>();
            private HashSet<int> _invalidIndices;
            private int _lastCount;

            internal Normalizer(Type valueType, string attributeName)
            {
                _valueType = valueType;
                _attributeName = attributeName;
            }

            internal object[] Read(object result)
            {
                if (result == null)
                {
                    _invalidIndices?.Clear();
                    _lastCount = 0;
                    _previous = Array.Empty<object>();
                    return _previous;
                }

                // Only index exact built-in types. A List<T> subclass can change enumeration order.
                Type sourceType = result.GetType();
                if (
                    _valueType == typeof(string)
                    && (sourceType == typeof(string[]) || sourceType == typeof(List<string>))
                )
                {
                    _invalidIndices?.Clear();
                    _previous = BoxOptions((IList<string>)result, _previous);
                }
                else if (
                    _valueType == typeof(int)
                    && (sourceType == typeof(int[]) || sourceType == typeof(List<int>))
                )
                {
                    _invalidIndices?.Clear();
                    _previous = BoxOptions((IList<int>)result, _previous);
                }
                else
                {
                    _previous = ReadConverted(result);
                }
                return _previous;
            }

            private object[] ReadConverted(object result)
            {
                DropDownValueProvider<object>.Snapshot snapshot = new(_previous, _valueType);
                int index = 0;
                if (result is Array array)
                {
                    foreach (object current in new ValueArrayEnumerable(array))
                    {
                        AppendValue(ref snapshot, current, index);
                        ++index;
                    }
                }
                else if (result is IEnumerable enumerable)
                {
                    foreach (object current in enumerable)
                    {
                        AppendValue(ref snapshot, current, index);
                        ++index;
                    }
                }
                else
                {
                    Debug.LogWarning(
                        $"{_attributeName}: Provider returned incompatible type '{result.GetType().FullName}'. Expected an array or IEnumerable."
                    );
                }

                if (_invalidIndices != null && index < _lastCount)
                {
                    ForgetRemovedIndices(index);
                }
                _lastCount = index;
                return snapshot.Finish();
            }

            private void AppendValue(
                ref DropDownValueProvider<object>.Snapshot snapshot,
                object current,
                int index
            )
            {
                if (TryConvertValue(current, _valueType, out object converted))
                {
                    _invalidIndices?.Remove(index);
                    snapshot.Add(converted);
                    return;
                }

                // Keep retrying failed conversions, but do not log the same bad slot every repaint.
                _invalidIndices ??= new HashSet<int>();
                if (_invalidIndices.Add(index))
                {
                    Debug.LogWarning(
                        $"{_attributeName}: Unable to convert value at index {index} to {_valueType.FullName}."
                    );
                }
            }

            private void ForgetRemovedIndices(int count)
            {
                _invalidIndices.RemoveWhere(index => count <= index);
            }
        }
    }
}
