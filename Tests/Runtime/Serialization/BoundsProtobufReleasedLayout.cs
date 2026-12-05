// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    [WProtoContract]
    internal sealed partial class BoundsProtobufReleasedLayout
    {
        [WProtoMember(1)]
        public float cx;

        [WProtoMember(2)]
        public float cy;

        [WProtoMember(3)]
        public float cz;

        [WProtoMember(4)]
        public float sx;

        [WProtoMember(5)]
        public float sy;

        [WProtoMember(6)]
        public float sz;
    }
}
