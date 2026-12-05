// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    [WProtoContract]
    internal sealed partial class BoundsProtobufSeededVolume
    {
        [WProtoMember(1)]
        public Bounds bounds = new(Vector3.zero, Vector3.zero)
        {
            extents = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue),
        };
    }
}
