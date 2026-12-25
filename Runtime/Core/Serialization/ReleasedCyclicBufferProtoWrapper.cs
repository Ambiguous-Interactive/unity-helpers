// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// The protobuf layout of a <see cref="CyclicBuffer{T}"/> root in versions before 3.4.0. Read only.
    /// </summary>
    /// <remarks>
    /// Field 4 held the write position. Items were always written oldest to newest, so it is ignored.
    /// </remarks>
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract]
#endif
    [WProtoContract]
    internal sealed partial class ReleasedCyclicBufferProtoWrapper<T>
    {
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1)]
#endif
        [WProtoMember(1)]
        public int Capacity;

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2)]
#endif
        [WProtoMember(2)]
        public int Count;

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(3, OverwriteList = true)]
#endif
        [WProtoMember(3, OverwriteList = true)]
        public T[] Items;

        internal bool TryRestore(out CyclicBuffer<T> value)
        {
            int itemCount = Items?.Length ?? 0;
            if (Count != itemCount || Capacity < itemCount)
            {
                value = default;
                return false;
            }

            value = new CyclicBuffer<T>(Capacity, Items);
            return true;
        }
    }
}
