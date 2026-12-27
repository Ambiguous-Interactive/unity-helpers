// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;

    public static partial class ReflectionHelpers
    {
        /// <summary>Gets the closed interfaces that implement one generic interface definition.</summary>
        /// <remarks>
        /// Preserves the order and inheritance rules of <see cref="Type.GetInterfaces"/>. An interface
        /// does not implement itself. Open types, invalid definitions and unavailable metadata give
        /// an empty view. Runtime types are weak keys. Custom type projections are read on each call.
        /// </remarks>
        public static ReadOnlySpan<Type> GetImplementedGenericInterfaces(
            Type type,
            Type openGenericInterface
        )
        {
            return GetImplementedGenericInterfaces(type, openGenericInterface, includeOpen: false);
        }

        /// <summary>Tries to get the first matching interface in the runtime's interface order.</summary>
        public static bool TryGetImplementedGenericInterface(
            Type type,
            Type openGenericInterface,
            out Type implementedInterface
        )
        {
            ReadOnlySpan<Type> matches = GetImplementedGenericInterfaces(
                type,
                openGenericInterface
            );
            if (matches.IsEmpty)
            {
                implementedInterface = null;
                return false;
            }

            implementedInterface = matches[0];
            return true;
        }

        /// <summary>Tries to read a zero-based type argument from the first matching interface.</summary>
        public static bool TryGetImplementedGenericInterfaceArgument(
            Type type,
            Type openGenericInterface,
            int argumentIndex,
            out Type argument
        )
        {
            if (
                0 <= argumentIndex
                && TryGetImplementedGenericInterface(type, openGenericInterface, out Type match)
            )
            {
                ReadOnlySpan<Type> arguments = GetGenericArguments(match);
                if (argumentIndex < arguments.Length)
                {
                    argument = arguments[argumentIndex];
                    return true;
                }
            }

            argument = null;
            return false;
        }

        /// <summary>Gets a read-only view of <see cref="Type.GetGenericArguments"/>, including parameters on open types.</summary>
        /// <remarks>Returns an empty view for null, non-generic or unavailable metadata. Runtime type keys are weak.</remarks>
        public static ReadOnlySpan<Type> GetGenericArguments(Type type)
        {
            try
            {
                if (type == null || !type.IsGenericType)
                {
                    return default;
                }

                return GenericMetadata.CanCache(type)
                    ? GenericMetadata.Arguments.GetValue(type, static key =>
                        key.GetGenericArguments()
                    )
                    : type.GetGenericArguments();
            }
            catch
            {
                return default;
            }
        }

        internal static ReadOnlySpan<Type> GetImplementedGenericInterfaces(
            Type type,
            Type openGenericInterface,
            bool includeOpen
        )
        {
            try
            {
                if (
                    type == null
                    || openGenericInterface == null
                    || !openGenericInterface.IsGenericTypeDefinition
                    || !openGenericInterface.IsInterface
                )
                {
                    return default;
                }

                GenericInterfaceIndex index = GenericMetadata.CanCache(type)
                    ? GenericMetadata.Interfaces.GetValue(
                        type,
                        static key => new GenericInterfaceIndex(key)
                    )
                    : new GenericInterfaceIndex(type);
                if (
                    (includeOpen || !index.containsGenericParameters)
                    && index.groups.TryGetValue(openGenericInterface, out Type[] matches)
                )
                {
                    return matches;
                }
            }
            catch
            {
                // Retry incomplete metadata on a later lookup.
            }

            return default;
        }

        private static class GenericMetadata
        {
            internal static readonly ConditionalWeakTable<Type, GenericInterfaceIndex> Interfaces =
                new();
            internal static readonly ConditionalWeakTable<Type, Type[]> Arguments = new();
            private static readonly Type RuntimeType = ImplementationOf(typeof(object));

            internal static bool CanCache(Type type)
            {
                return ImplementationOf(type) == RuntimeType;
            }

            // Only the runtime's metadata implementation is immutable. Projections can change
            // even when they report the same underlying type or handle as a runtime type.
            private static Type ImplementationOf(object metadata)
            {
                return metadata.GetType();
            }
        }

        private sealed class GenericInterfaceIndex
        {
            internal readonly bool containsGenericParameters;
            internal readonly Dictionary<Type, Type[]> groups;

            internal GenericInterfaceIndex(Type type)
            {
                containsGenericParameters = type.ContainsGenericParameters;
                bool closedProjection =
                    !containsGenericParameters && !GenericMetadata.CanCache(type);
                Dictionary<Type, List<Type>> builders = new();
                foreach (Type candidate in type.GetInterfaces())
                {
                    if (
                        !candidate.IsGenericType
                        || (closedProjection && candidate.ContainsGenericParameters)
                    )
                    {
                        continue;
                    }

                    Type definition = candidate.GetGenericTypeDefinition();
                    if (!builders.TryGetValue(definition, out List<Type> matches))
                    {
                        matches = new List<Type>(1);
                        builders.Add(definition, matches);
                    }

                    matches.Add(candidate);
                }

                groups = new Dictionary<Type, Type[]>(builders.Count);
                foreach (KeyValuePair<Type, List<Type>> group in builders)
                {
                    groups.Add(group.Key, group.Value.ToArray());
                }
            }
        }
    }
}
