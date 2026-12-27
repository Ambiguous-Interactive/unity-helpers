// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Attributes
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Helper;

    // Compare a possibly lazy provider against the last public result in one pass.
    // This builder lives only for the duration of a single enumeration.
    internal ref struct DropDownSnapshot<T>
    {
        private const int InitialCapacity = 4;
        private static readonly bool CompareByValue = typeof(T).IsPrimitive || typeof(T).IsEnum;
        private readonly T[] _previous;
        private readonly Type _valueType;
        private T[] _changed;
        private int _count;

        internal DropDownSnapshot(T[] previous, Type valueType)
        {
            _previous = previous;
            _valueType = valueType;
            _changed = null;
            _count = 0;
        }

        private static bool Matches(T value, T prior, Type valueType)
        {
            // Typed providers should not box a pair of numbers for each unchanged option.
            if (ObjectsTypeTraits<T>.IsValueType)
            {
                if (typeof(T) == typeof(float))
                {
                    return BitConverter.SingleToInt32Bits((float)(object)value)
                        == BitConverter.SingleToInt32Bits((float)(object)prior);
                }
                if (typeof(T) == typeof(double))
                {
                    return BitConverter.DoubleToInt64Bits((double)(object)value)
                        == BitConverter.DoubleToInt64Bits((double)(object)prior);
                }
                return CompareByValue && EqualityComparer<T>.Default.Equals(value, prior);
            }
            return MatchesBoxed(value, prior, valueType);
        }

        private static bool MatchesBoxed(object value, object prior, Type valueType)
        {
            if (ReferenceEquals(value, prior))
            {
                return true;
            }

            // Only compare known scalar types by value. Custom equality can ignore fields.
            // Signed zero and distinct NaN payloads can be visible to option consumers.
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
                int previousLength = _previous.Length;
                if (_count < previousLength && Matches(value, _previous[_count], _valueType))
                {
                    ++_count;
                    return;
                }

                // A same-length edit needs only the replacement array. Never mutate a published result.
                int capacity = _count < previousLength ? previousLength : NextCapacity(_count);
                _changed = new T[capacity];
                Array.Copy(_previous, _changed, _count);
            }
            else if (_count == _changed.Length)
            {
                int capacity = NextCapacity(_count);
                Array.Resize(ref _changed, capacity);
            }
            _changed[_count] = value;
            ++_count;
        }

        private static int NextCapacity(int count)
        {
            return count == 0 ? InitialCapacity : (int)Math.Min(int.MaxValue, 2L * count);
        }

        internal T[] Finish()
        {
            if (_changed != null)
            {
                if (_count != _changed.Length)
                {
                    Array.Resize(ref _changed, _count);
                }
                return _changed;
            }
            if (_count == _previous.Length)
            {
                return _previous;
            }
            if (_count == 0)
            {
                return Array.Empty<T>();
            }

            T[] shorter = new T[_count];
            Array.Copy(_previous, shorter, _count);
            return shorter;
        }
    }
}
