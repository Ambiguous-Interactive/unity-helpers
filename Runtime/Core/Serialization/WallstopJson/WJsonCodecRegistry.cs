// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Collections.Concurrent;
    using System.ComponentModel;
    using System.Threading;

    /// <summary>
    /// Holds the generated JSON code of every <c>[WJsonContract]</c> type.
    /// </summary>
    /// <remarks>
    /// Only generated code should fill it, which happens at startup. The order does not matter: until a
    /// type is registered, its JSON goes through System.Text.Json with the same result.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static class WJsonCodecRegistry
    {
        /// <summary>The number of registered types.</summary>
        public static int Count => Volatile.Read(ref _count);

        private static readonly ConcurrentDictionary<Type, Func<WJsonCodec>> Factories = new();

        // ConcurrentDictionary.Count takes every lock, and this is read on each JSON call.
        private static int _count;

        /// <summary>Registers the generated code of <typeparamref name="T"/>.</summary>
        /// <returns><c>true</c> when nothing was registered for the type before.</returns>
        public static bool TryRegister<T>(Func<WJsonCodec<T>> factory)
        {
            if (factory == null || !Factories.TryAdd(typeof(T), factory))
            {
                return false;
            }

            Interlocked.Increment(ref _count);
            return true;
        }

        /// <summary>Whether generated code exists for <paramref name="type"/>.</summary>
        public static bool Contains(Type type)
        {
            return type != null && 0 < Count && Factories.ContainsKey(type);
        }

        internal static bool TryCreate(Type type, out WJsonCodec codec)
        {
            codec = Factories.TryGetValue(type, out Func<WJsonCodec> factory) ? factory() : null;
            return codec != null;
        }
    }
}
