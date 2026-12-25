// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>An entry whose identity is its name, so an equal entry can carry different data.</summary>
    [Serializable]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract]
#endif
    [WProtoContract]
    public sealed partial class SavedEntry : IEquatable<SavedEntry>, IComparable<SavedEntry>
    {
        /// <summary>The identity used by equality and ordering.</summary>
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1)]
#endif
        [WProtoMember(1)]
        public string Name;

        /// <summary>Data that equality and ordering ignore.</summary>
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2)]
#endif
        [WProtoMember(2)]
        public int Revision;

        /// <summary>Creates an entry.</summary>
        public static SavedEntry Create(string name, int revision)
        {
            return new SavedEntry { Name = name, Revision = revision };
        }

        /// <inheritdoc />
        public bool Equals(SavedEntry other)
        {
            return other != null && string.Equals(Name, other.Name, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return Equals(obj as SavedEntry);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name);
        }

        /// <inheritdoc />
        public int CompareTo(SavedEntry other)
        {
            return other == null ? 1 : string.CompareOrdinal(Name, other.Name);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{Name}#{Revision}";
        }
    }
}
