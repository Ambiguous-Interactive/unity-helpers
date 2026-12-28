// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System;

    /// <summary>Identifies the writer of a saved byte deque or cyclic buffer.</summary>
    public enum ProtoByteCollectionEncoding
    {
        /// <summary>No writer identified. Migration refuses this value.</summary>
        [Obsolete("Specify the encoding used to write the save.")]
        Unknown = 0,

        /// <summary>The typed protobuf-net wrapper wrote a byte string.</summary>
        RawBytes = 1,

        /// <summary>The generated wrapper packed the values as variable-length integers.</summary>
        PackedVarints = 2,

        /// <summary>Protobuf-net wrote individual fields directly, as in version 3.3.0.</summary>
        IndividualVarints = 3,
    }
}
