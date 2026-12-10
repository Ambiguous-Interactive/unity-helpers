// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.CompilerServices;

    /// <summary>Provides value enumeration of properties carrying a given attribute.</summary>
    /// <remarks>
    /// Obtained from <see cref="ReflectionHelpers.GetPropertiesWithAttributeEnumerable{TAttribute}(Type, BindingFlags)"/>.
    /// A single-type view holds the property array captured when the factory was called; an all-loaded-types
    /// view holds the assembly array captured then and reads types and properties during enumeration, matching
    /// the yield-based query it replaces. The default value enumerates nothing.
    /// </remarks>
    public readonly struct AttributedPropertyEnumerable
        : global::System.IEquatable<AttributedPropertyEnumerable>
    {
        private readonly PropertyInfo[] _properties;
        private readonly Assembly[] _assemblies;
        private readonly Type _attributeType;
        private readonly BindingFlags _flags;

        internal AttributedPropertyEnumerable(PropertyInfo[] properties, Type attributeType)
        {
            _properties = properties;
            _assemblies = null;
            _attributeType = attributeType;
            _flags = default;
        }

        internal AttributedPropertyEnumerable(
            Assembly[] assemblies,
            Type attributeType,
            BindingFlags flags
        )
        {
            _properties = null;
            _assemblies = assemblies;
            _attributeType = attributeType;
            _flags = flags;
        }

        /// <summary>Acquires a value enumerator over the attributed properties.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public AttributedPropertyEnumerator GetEnumerator()
        {
            return new AttributedPropertyEnumerator(
                _properties,
                _assemblies,
                _attributeType,
                _flags
            );
        }

        /// <summary>Compares the stored fields with another value.</summary>
        public bool Equals(AttributedPropertyEnumerable other)
        {
            return EqualityComparer<PropertyInfo[]>.Default.Equals(_properties, other._properties)
                && EqualityComparer<Assembly[]>.Default.Equals(_assemblies, other._assemblies)
                && EqualityComparer<Type>.Default.Equals(_attributeType, other._attributeType)
                && _flags.Equals(other._flags);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is AttributedPropertyEnumerable other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Objects.HashCode(_properties, _assemblies, _attributeType, _flags);
        }
    }
}
