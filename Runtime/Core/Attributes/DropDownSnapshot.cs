// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Attributes
{
    using System;
    using System.Collections.Generic;

    // Compare a possibly lazy provider against the last public result in one pass.
    internal struct DropDownSnapshot<T>
    {
        private readonly T[] _previous;
        private readonly Type _valueType;
        private List<T> _changed;
        private int _matched;

        internal DropDownSnapshot(T[] previous, Type valueType)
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
                if (_matched < _previous.Length && Matches(value, _previous[_matched], _valueType))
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
