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

        internal OmittedValueEntryPoint(string name, Func<object> decode)
        {
            Name = name;
            Decode = decode;
        }
    }
}
