// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using ProtoBuf;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// One contract member per surrogated or provider-registered type, so a present-but-empty
    /// sub-message can be decoded through the generated and protobuf-net member paths as well as the
    /// root marshals. Provider-registered values, including every installed scalar, are WallstopProto
    /// members only.
    /// </summary>
    /// <remarks>
    /// Each member starts where a reader that skipped its field would leave it, apart from the value
    /// a decoded empty field restores. A surrogated sub-message merges into the member's seed in both
    /// protobuf-net and WallstopProto, so an empty one keeps any non-null seed; those members are
    /// nullable and start null, and decoding gives them a value. A base-class-library field replaces
    /// the member, so those members start at a non-default sentinel that decoding overwrites.
    /// </remarks>
    [ProtoContract]
    [WProtoContract]
    internal sealed partial class OmittedValueVolume
    {
        internal const decimal SentinelDecimal = 1m;

        internal static readonly TimeSpan SentinelTimeSpan = TimeSpan.FromDays(1);

        internal static readonly Guid SentinelGuid = new("6f1c2a5e-0b7d-4d39-9a52-1e8f3c4b7a90");

        [ProtoMember(1)]
        [WProtoMember(1)]
        public Vector2? vector2;

        [ProtoMember(2)]
        [WProtoMember(2)]
        public Vector3? vector3;

        [ProtoMember(3)]
        [WProtoMember(3)]
        public Vector4? vector4;

        [ProtoMember(4)]
        [WProtoMember(4)]
        public Matrix4x4? matrix4x4;

        [ProtoMember(5)]
        [WProtoMember(5)]
        public Keyframe? keyframe;

        [ProtoMember(6)]
        [WProtoMember(6)]
        public BoneWeight? boneWeight;

        [ProtoMember(7)]
        [WProtoMember(7)]
        public Quaternion? quaternion;

        [ProtoMember(8)]
        [WProtoMember(8)]
        public Color? color;

        [ProtoMember(9)]
        [WProtoMember(9)]
        public Color32? color32;

        [ProtoMember(10)]
        [WProtoMember(10)]
        public Rect? rect;

        [ProtoMember(11)]
        [WProtoMember(11)]
        public RectInt? rectInt;

        [ProtoMember(12)]
        [WProtoMember(12)]
        public Bounds? bounds;

        [ProtoMember(13)]
        [WProtoMember(13)]
        public BoundsInt? boundsInt;

        [ProtoMember(14)]
        [WProtoMember(14)]
        public Vector2Int? vector2Int;

        [ProtoMember(15)]
        [WProtoMember(15)]
        public Vector3Int? vector3Int;

        [ProtoMember(16)]
        [WProtoMember(16)]
        public Resolution? resolution;

        [ProtoMember(17)]
        [WProtoMember(17)]
        public Parabola? parabola;

        [ProtoMember(18)]
        [WProtoMember(18)]
        public ImmutableBitSet? immutableBitSet;

        [WProtoMember(19)]
        public DateTime dateTime;

        [WProtoMember(20)]
        public TimeSpan timeSpan = SentinelTimeSpan;

        [WProtoMember(21)]
        public Guid guid = SentinelGuid;

        [WProtoMember(22)]
        public decimal decimalValue = SentinelDecimal;

        [WProtoMember(23)]
        public Uri uri;
    }
}
