// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;

    /// <summary>Enumerates properties carrying a given attribute without a state-machine allocation.</summary>
    /// <remarks>Current is meaningful only after a successful MoveNext.</remarks>
    public struct AttributedPropertyEnumerator
        : IDisposable,
            global::System.IEquatable<AttributedPropertyEnumerator>
    {
        /// <summary>Gets the current property.</summary>
        public PropertyInfo Current
        {
            get { return _current; }
        }

        private readonly PropertyInfo[] _properties;
        private readonly Assembly[] _assemblies;
        private readonly Type _attributeType;
        private readonly BindingFlags _flags;
        private Type[] _currentTypes;
        private PropertyInfo[] _currentProperties;
        private int _assemblyIndex;
        private int _typeIndex;
        private int _propertyIndex;
        private PropertyInfo _current;

        internal AttributedPropertyEnumerator(
            PropertyInfo[] properties,
            Assembly[] assemblies,
            Type attributeType,
            BindingFlags flags
        )
        {
            _properties = properties;
            _assemblies = assemblies;
            _attributeType = attributeType;
            _flags = flags;
            _currentTypes = null;
            _currentProperties = null;
            _assemblyIndex = -1;
            _typeIndex = -1;
            _propertyIndex = -1;
            _current = null;
        }

        /// <summary>Advances to the next attributed property.</summary>
        public bool MoveNext()
        {
            while (true)
            {
                if (_properties != null)
                {
                    ++_propertyIndex;
                    while (_propertyIndex < _properties.Length)
                    {
                        PropertyInfo property = _properties[_propertyIndex];
                        if (
                            property != null
                            && ReflectionHelpers.HasAttributeSafe(property, _attributeType)
                        )
                        {
                            _current = property;
                            return true;
                        }

                        ++_propertyIndex;
                    }

                    _current = null;
                    return false;
                }

                if (_currentProperties != null)
                {
                    ++_propertyIndex;
                    while (_propertyIndex < _currentProperties.Length)
                    {
                        PropertyInfo property = _currentProperties[_propertyIndex];
                        if (
                            property != null
                            && ReflectionHelpers.HasAttributeSafe(property, _attributeType)
                        )
                        {
                            _current = property;
                            return true;
                        }

                        ++_propertyIndex;
                    }

                    _currentProperties = null;
                }

                if (_currentTypes != null)
                {
                    ++_typeIndex;
                    while (_typeIndex < _currentTypes.Length)
                    {
                        Type type = _currentTypes[_typeIndex];
                        if (type != null)
                        {
                            _currentProperties = ReflectionHelpers.SafeGetProperties(type, _flags);
                            _propertyIndex = -1;
                            break;
                        }

                        ++_typeIndex;
                    }

                    if (_currentProperties != null)
                    {
                        continue;
                    }

                    _currentTypes = null;
                }

                if (_assemblies == null)
                {
                    _current = null;
                    return false;
                }

                ++_assemblyIndex;
                while (_assemblyIndex < _assemblies.Length)
                {
                    Assembly assembly = _assemblies[_assemblyIndex];
                    if (assembly != null && !assembly.IsDynamic)
                    {
                        _currentTypes = ReflectionHelpers.GetTypesFromAssembly(assembly);
                        _typeIndex = -1;
                        break;
                    }

                    ++_assemblyIndex;
                }

                if (_currentTypes == null)
                {
                    _current = null;
                    return false;
                }
            }
        }

        /// <summary>
        /// Releases nothing, because the enumerator owns no disposable resource; a copy made before
        /// disposal keeps its own cursor.
        /// </summary>
        public void Dispose() { }

        /// <summary>Compares the stored fields with another value.</summary>
        public bool Equals(AttributedPropertyEnumerator other)
        {
            return EqualityComparer<PropertyInfo[]>.Default.Equals(_properties, other._properties)
                && EqualityComparer<Assembly[]>.Default.Equals(_assemblies, other._assemblies)
                && EqualityComparer<Type>.Default.Equals(_attributeType, other._attributeType)
                && _flags.Equals(other._flags)
                && EqualityComparer<Type[]>.Default.Equals(_currentTypes, other._currentTypes)
                && EqualityComparer<PropertyInfo[]>.Default.Equals(
                    _currentProperties,
                    other._currentProperties
                )
                && _assemblyIndex.Equals(other._assemblyIndex)
                && _typeIndex.Equals(other._typeIndex)
                && _propertyIndex.Equals(other._propertyIndex)
                && EqualityComparer<PropertyInfo>.Default.Equals(_current, other._current);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is AttributedPropertyEnumerator other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Objects.HashCode(
                _properties,
                _assemblies,
                _attributeType,
                _flags,
                _currentTypes,
                _currentProperties,
                _assemblyIndex,
                _typeIndex,
                _propertyIndex,
                _current
            );
        }
    }
}
