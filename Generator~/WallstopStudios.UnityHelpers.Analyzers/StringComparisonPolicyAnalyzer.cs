// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System;
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.Diagnostics;
    using Microsoft.CodeAnalysis.Operations;

    /// <summary>Reports string methods that leave their comparison or culture policy implicit.</summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class StringComparisonPolicyAnalyzer : DiagnosticAnalyzer
    {
        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(UnityHelpersDiagnostics.StringMethodHasImplicitComparison);

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        /// <summary>Whether a call to this string method states neither a comparison nor a culture.</summary>
        internal static bool HasImplicitPolicy(IMethodSymbol method)
        {
            if (method.ContainingType.SpecialType != SpecialType.System_String)
            {
                return false;
            }

            switch (method.Name)
            {
                case nameof(string.Equals):
                case nameof(string.Compare):
                case nameof(string.StartsWith):
                case nameof(string.EndsWith):
                case nameof(string.IndexOf):
                case nameof(string.LastIndexOf):
                case nameof(string.ToLower):
                case nameof(string.ToUpper):
                    break;
                default:
                    return false;
            }

            bool hasStringParameter = false;
            foreach (IParameterSymbol parameter in method.Parameters)
            {
                ITypeSymbol type = parameter.Type;
                if (type.SpecialType == SpecialType.System_String)
                {
                    hasStringParameter = true;
                }
                if (
                    (
                        string.Equals(type.Name, nameof(StringComparison), StringComparison.Ordinal)
                        && string.Equals(
                            type.ContainingNamespace.ToDisplayString(),
                            "System",
                            StringComparison.Ordinal
                        )
                    )
                    || (
                        string.Equals(
                            type.Name,
                            nameof(System.Globalization.CultureInfo),
                            StringComparison.Ordinal
                        )
                        && string.Equals(
                            type.ContainingNamespace.ToDisplayString(),
                            "System.Globalization",
                            StringComparison.Ordinal
                        )
                    )
                )
                {
                    return false;
                }
            }

            if (
                !hasStringParameter
                && !string.Equals(method.Name, nameof(string.ToLower), StringComparison.Ordinal)
                && !string.Equals(method.Name, nameof(string.ToUpper), StringComparison.Ordinal)
            )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Whether a rule leaves a call that both string rules know to the other one. The stricter setting at
        /// that place wins and WUH030 wins a tie, so the call is reported once and no setting loses weight.
        /// </summary>
        internal static bool IsLeftTo(
            DiagnosticDescriptor other,
            DiagnosticDescriptor rule,
            OperationAnalysisContext context
        )
        {
            DiagnosticSeverity? otherSeverity = GetSeverity(other, context);
            DiagnosticSeverity? severity = GetSeverity(rule, context);
            return otherSeverity.HasValue
                && (
                    !severity.HasValue
                    || severity.Value < otherSeverity.Value
                    || (
                        severity.Value == otherSeverity.Value
                        && ReferenceEquals(
                            other,
                            UnityHelpersDiagnostics.StringMethodHasImplicitComparison
                        )
                    )
                );
        }

        private static DiagnosticSeverity? GetSeverity(
            DiagnosticDescriptor rule,
            OperationAnalysisContext context
        )
        {
            SyntaxNode syntax = context.Operation.Syntax;
            CompilationOptions options = context.Compilation.Options;
            SyntaxTreeOptionsProvider files = options.SyntaxTreeOptionsProvider;
            /*
                Roslyn does not run a rule set to Default or Suppress, which its filter below does not consider.
                A setting for the file overrides a ruleset's Default in every version, but a global one only in
                newer ones.
            */
            if (
                files == null
                || !files.TryGetDiagnosticValue(
                    syntax.SyntaxTree,
                    rule.Id,
                    context.CancellationToken,
                    out ReportDiagnostic setting
                )
            )
            {
                bool isRulesetDefault =
                    options.SpecificDiagnosticOptions.TryGetValue(rule.Id, out setting)
                    && setting == ReportDiagnostic.Default;
                if (
                    !isRulesetDefault
                    && (
                        files == null
                        || !files.TryGetGlobalDiagnosticValue(
                            rule.Id,
                            context.CancellationToken,
                            out setting
                        )
                    )
                )
                {
                    setting = ReportDiagnostic.Warn;
                }
            }
            if (setting == ReportDiagnostic.Default || setting == ReportDiagnostic.Suppress)
            {
                return null;
            }

            // Roslyn versions rank a ruleset and an .editorconfig differently, so the running one decides.
            foreach (
                Diagnostic effective in CompilationWithAnalyzers.GetEffectiveDiagnostics(
                    ImmutableArray.Create(Diagnostic.Create(rule, syntax.GetLocation())),
                    context.Compilation
                )
            )
            {
                if (!effective.IsSuppressed)
                {
                    return effective.Severity;
                }
            }

            return null;
        }

        private static void AnalyzeInvocation(OperationAnalysisContext context)
        {
            IInvocationOperation invocation = (IInvocationOperation)context.Operation;
            IMethodSymbol method = invocation.TargetMethod;
            if (
                !HasImplicitPolicy(method)
                || (
                    StringEqualityAnalyzer.HasImplicitPolicy(invocation)
                    && IsLeftTo(
                        UnityHelpersDiagnostics.StringEqualityHasImplicitComparison,
                        UnityHelpersDiagnostics.StringMethodHasImplicitComparison,
                        context
                    )
                )
            )
            {
                return;
            }

            context.ReportDiagnostic(
                Diagnostic.Create(
                    UnityHelpersDiagnostics.StringMethodHasImplicitComparison,
                    invocation.Syntax.GetLocation(),
                    method.Name
                )
            );
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
        }
    }
}
