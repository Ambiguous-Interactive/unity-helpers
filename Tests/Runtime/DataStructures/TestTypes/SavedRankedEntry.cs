// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>An entry whose ordering disagrees with its equality, as a sorted set permits.</summary>
    [Serializable]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract]
#endif
    [WProtoContract]
    public sealed partial class SavedRankedEntry
        : IEquatable<SavedRankedEntry>,
            IComparable<SavedRankedEntry>
    {
        /// <summary>The identity used by equality alone.</summary>
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1)]
#endif
        [WProtoMember(1)]
        public string Name;

        /// <summary>The identity used by ordering alone.</summary>
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2)]
#endif
        [WProtoMember(2)]
        public int Rank;

        /// <summary>Creates an entry.</summary>
        public static SavedRankedEntry Create(string name, int rank)
        {
            return new SavedRankedEntry { Name = name, Rank = rank };
        }

        /// <inheritdoc />
        public bool Equals(SavedRankedEntry other)
        {
            return other != null && string.Equals(Name, other.Name, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return Equals(obj as SavedRankedEntry);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name);
        }

        /// <inheritdoc />
        public int CompareTo(SavedRankedEntry other)
        {
            return other == null ? 1 : Rank.CompareTo(other.Rank);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{Name}@{Rank}";
        }
    }
}
