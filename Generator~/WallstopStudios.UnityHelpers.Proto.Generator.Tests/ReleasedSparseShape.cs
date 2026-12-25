// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using ProtoBuf;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Stands in for <c>ReleasedSparseSetProtoWrapper</c>, the layout before 3.4.0.
    /// </summary>
    [ProtoContract]
    [WProtoContract]
    public sealed partial class ReleasedSparseShape
    {
        /// <summary>The position of each value in <see cref="Dense"/>.</summary>
        [ProtoMember(1, OverwriteList = true)]
        [WProtoMember(1, OverwriteList = true)]
        public int[] Sparse;

        /// <summary>The stored values, followed by unused slots.</summary>
        [ProtoMember(2, OverwriteList = true)]
        [WProtoMember(2, OverwriteList = true)]
        public int[] Dense;

        /// <summary>The number of stored values.</summary>
        [ProtoMember(3)]
        [WProtoMember(3)]
        public int Count;
    }
}
