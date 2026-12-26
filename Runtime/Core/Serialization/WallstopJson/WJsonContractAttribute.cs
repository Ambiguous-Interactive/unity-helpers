// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
#if UNITY_5_3_OR_NEWER
    using UnityEngine.Scripting;
#endif

    /// <summary>
    /// Asks for generated JSON code, so <c>Serializer</c> reads and writes this type faster.
    /// </summary>
    /// <remarks>
    /// The JSON and the values stay the same as without the attribute. When JSON is broken or a value
    /// cannot be written, constructors and accessors can run twice. The type and every type that
    /// contains it must be <c>partial</c>. When the generator cannot reproduce a member it reports
    /// <c>WJSON001</c> with the reason, and the type keeps using reflection.
    /// </remarks>
#if UNITY_5_3_OR_NEWER
    [Preserve]
#endif
    [AttributeUsage(
        AttributeTargets.Class | AttributeTargets.Struct,
        AllowMultiple = false,
        Inherited = false
    )]
    public sealed class WJsonContractAttribute : Attribute { }
}
