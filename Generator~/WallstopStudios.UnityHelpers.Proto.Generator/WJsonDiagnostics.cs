// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator
{
    using Microsoft.CodeAnalysis;

    /// <summary>
    /// What the generator reports about <c>[WJsonContract]</c> types.
    /// </summary>
    internal static class WJsonDiagnostics
    {
        /// <summary>The type has no generated JSON code; System.Text.Json serves it as before.</summary>
        internal static readonly DiagnosticDescriptor NotGenerated = new DiagnosticDescriptor(
            "WJSON001",
            "JSON code was not generated",
            "No JSON code was generated for '{0}': {1}. Its JSON stays the same and still uses reflection.",
            "WallstopJson",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        /// <summary>The generated JSON code of a type misses what another generator added to it.</summary>
        internal static readonly DiagnosticDescriptor ChangedByAnotherGenerator =
            new DiagnosticDescriptor(
                "WJSON002",
                "Another source generator changed a JSON contract",
                "The JSON code of '{0}' is not right, because another source generator changed the type: {1}. Write that part of the type yourself, or remove [WJsonContract].",
                "WallstopJson",
                DiagnosticSeverity.Error,
                isEnabledByDefault: true
            );
    }
}
