// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using ProtoBuf;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Stands in for <c>ReleasedCyclicBufferProtoWrapper&lt;T&gt;</c>, the layout before 3.4.0.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    [ProtoContract]
    [WProtoContract]
    public sealed partial class ReleasedBufferShape<T>
    {
        /// <summary>The buffer capacity.</summary>
        [ProtoMember(1)]
        [WProtoMember(1)]
        public int Capacity;

        /// <summary>The number of items.</summary>
        [ProtoMember(2)]
        [WProtoMember(2)]
        public int Count;

        /// <summary>The items, oldest first.</summary>
        [ProtoMember(3, OverwriteList = true)]
        [WProtoMember(3, OverwriteList = true)]
        public T[] Items;
    }
}
