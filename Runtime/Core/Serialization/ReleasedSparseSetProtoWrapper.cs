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
    /// The protobuf layout of a <see cref="SparseSet"/> root in versions before 3.4.0. Read only.
    /// </summary>
    /// <remarks>
    /// Both index arrays were written in full, so the capacity is the number of delivered entries.
    /// </remarks>
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract]
#endif
    [WProtoContract]
    internal sealed partial class ReleasedSparseSetProtoWrapper
    {
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1, OverwriteList = true)]
#endif
        [WProtoMember(1, OverwriteList = true)]
        public int[] Sparse;

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2, OverwriteList = true)]
#endif
        [WProtoMember(2, OverwriteList = true)]
        public int[] Dense;

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(3)]
#endif
        [WProtoMember(3)]
        public int Count;

        internal bool TryRestore(out SparseSet value)
        {
            int capacity = Sparse?.Length ?? 0;
            int denseLength = Dense?.Length ?? 0;
            if (capacity <= 0 || denseLength != capacity || Count < 0 || capacity < Count)
            {
                value = default;
                return false;
            }

            SparseSet restored = new SparseSet(capacity);
            for (int index = 0; index < Count; ++index)
            {
                if (!restored.TryAdd(Dense[index]))
                {
                    value = default;
                    return false;
                }
            }

            value = restored;
            return true;
        }
    }
}
