// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if !WALLSTOP_PROTO_ONLY
namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System;
    using System.Collections.Concurrent;
#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
    using WallstopStudios.UnityHelpers.Core.DataStructure;
#endif

    /// <summary>
    /// Keeps legacy collection delegates separate so constructing a buffer does not initialize
    /// the serializer or its JSON settings. Older IL2CPP players need closed value-type calls.
    /// </summary>
    internal static class ProtobufCollectionCodecs
    {
        internal static readonly ConcurrentDictionary<Type, Func<object, byte[]>> Writers = new();
        internal static readonly ConcurrentDictionary<Type, Func<byte[], object>> Readers = new();

#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
        internal static void RegisterDeque<T>()
        {
            Writers.TryAdd(typeof(Deque<T>), static value =>
                Serializer.SerializeDequeWrapper((Deque<T>)value)
            );
            Readers.TryAdd(typeof(Deque<T>), static data =>
                Serializer.DeserializeDequeWrapper<T>(data)
            );
        }

        internal static void RegisterCyclicBuffer<T>()
        {
            Writers.TryAdd(typeof(CyclicBuffer<T>), static value =>
                Serializer.SerializeCyclicBufferWrapper((CyclicBuffer<T>)value)
            );
            Readers.TryAdd(typeof(CyclicBuffer<T>), static data =>
                Serializer.DeserializeCyclicBufferWrapper<T>(data)
            );
        }
#endif
    }
}
#endif
