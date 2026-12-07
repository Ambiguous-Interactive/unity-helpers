// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;

    public enum OmittedValueBackend
    {
        [Obsolete("Name the serializer a row describes.")]
        Unknown = 0,
        Json = 1,
        ProtobufNet = 2,
        WallstopProto = 3,
        Hybrid = 4,
    }
}
