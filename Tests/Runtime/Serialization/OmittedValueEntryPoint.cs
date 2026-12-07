// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;

    /// <summary>A public decode path and the call that feeds it the empty payload.</summary>
    internal sealed class OmittedValueEntryPoint
    {
        internal string Name { get; }

        internal Func<object> Decode { get; }

        /// <summary>A public <c>Serializer</c> API, which reports every refusal as a <c>SerializationFailureException</c>.</summary>
        internal bool ThroughSerializer { get; }

        internal OmittedValueEntryPoint(string name, Func<object> decode, bool throughSerializer)
        {
            Name = name;
            Decode = decode;
            ThroughSerializer = throughSerializer;
        }
    }
}
