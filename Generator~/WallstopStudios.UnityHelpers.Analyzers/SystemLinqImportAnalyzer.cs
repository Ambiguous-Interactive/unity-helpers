// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System;
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Diagnostics;

    /// <summary>
    /// Reports a <c>using</c> directive that imports the <c>System.Linq</c> namespace family after
    /// resolving aliases in their lexical scope.
    /// </summary>
    /// <remarks>
    /// A text scan keeps one file-wide alias map, so a namespace-level alias shadowed by a nested
    /// namespace resolves every use in the file against the last declaration. The semantic model
    /// resolves each directive against the aliases visible at that directive, which is the
    /// resolution the compiler applies.
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class SystemLinqImportAnalyzer : DiagnosticAnalyzer
    {
        private const string LinqNamespaceName = "System.Linq";
        private const string LinqNamespacePrefix = "System.Linq.";

        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(UnityHelpersDiagnostics.SystemLinqNamespaceImported);

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        private static void Analyze(SyntaxNodeAnalysisContext context)
        {
            UsingDirectiveSyntax directive = (UsingDirectiveSyntax)context.Node;
            if (directive.Name is not NameSyntax)
            {
                return;
            }

            SymbolInfo symbolInfo = context.SemanticModel.GetSymbolInfo(
                directive.Name,
                context.CancellationToken
            );
            string importedName = null;
            if (symbolInfo.Symbol is INamespaceSymbol importedNamespace)
            {
                importedName = importedNamespace.ToDisplayString();
            }
            else if (symbolInfo.Symbol is INamedTypeSymbol importedType)
            {
                INamespaceSymbol containingNamespace = importedType.ContainingNamespace;
                importedName =
                    containingNamespace == null || containingNamespace.IsGlobalNamespace
                        ? string.Empty
                        : containingNamespace.ToDisplayString();
                if (IsLinqNamespace(importedName))
                {
                    importedName = importedType.ToDisplayString();
                }
            }

            if (!IsLinqNamespace(importedName))
            {
                return;
            }

            context.ReportDiagnostic(
                Diagnostic.Create(
                    UnityHelpersDiagnostics.SystemLinqNamespaceImported,
                    directive.GetLocation(),
                    importedName
                )
            );
        }

        private static bool IsLinqNamespace(string name)
        {
            return string.Equals(name, LinqNamespaceName, StringComparison.Ordinal)
                || (name != null && name.StartsWith(LinqNamespacePrefix, StringComparison.Ordinal));
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.UsingDirective);
        }
    }
}
