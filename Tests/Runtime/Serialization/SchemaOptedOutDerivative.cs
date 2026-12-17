// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// A derived type that opts out of proto serialization. Used to pin that contract
    /// membership is declared per type rather than inherited from a base contract.
    /// </summary>
    [WProtoNotSerialized]
    internal sealed class SchemaOptedOutDerivative : SchemaSelfDeclaredRoot { }
}
