// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator
{
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;

    /// <summary>
    /// Finds JSON code that another source generator made wrong.
    /// </summary>
    /// <remarks>
    /// Source generators do not see each other's output. A property that another generator adds to a
    /// <c>[WJsonContract]</c> type is one that reflection would write and the generated code does not.
    /// An analyzer sees the finished compilation, so it can work the code out again and compare.
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class JsonContractAnalyzer : DiagnosticAnalyzer
    {
        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
            ImmutableArray.Create(WJsonDiagnostics.ChangedByAnotherGenerator);

        private static void Analyze(SymbolAnalysisContext context)
        {
            INamedTypeSymbol contract = (INamedTypeSymbol)context.Symbol;
            string change = JsonContracts.FindChange(contract, context.Compilation);
            if (change != null)
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        WJsonDiagnostics.ChangedByAnotherGenerator,
                        contract.Locations.Length == 0 ? Location.None : contract.Locations[0],
                        TypeNaming.Display(contract),
                        change
                    )
                );
            }
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(
                GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics
            );
            context.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
        }
    }
}
