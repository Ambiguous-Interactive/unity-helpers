// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System;
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.Diagnostics;
    using Microsoft.CodeAnalysis.Operations;

    /// <summary>
    /// Reports string equality operators and comparison methods that do not state their policy.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class StringEqualityAnalyzer : DiagnosticAnalyzer
    {
        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(UnityHelpersDiagnostics.StringEqualityHasImplicitComparison);

        private static readonly ImmutableHashSet<string> PolicyMethods = ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "Equals",
            "Compare",
            "StartsWith",
            "EndsWith",
            "IndexOf",
            "LastIndexOf",
            "ToLower",
            "ToUpper"
        );

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        /// <summary>Whether a call to a string method states neither a comparison nor a culture.</summary>
        internal static bool HasImplicitPolicy(IInvocationOperation invocation)
        {
            IMethodSymbol method = invocation.TargetMethod;
            if (
                method == null
                || method.ContainingType == null
                || method.ContainingType.SpecialType != SpecialType.System_String
                || !PolicyMethods.Contains(method.Name)
            )
            {
                return false;
            }

            if (
                string.Equals(method.Name, "ToLower", StringComparison.Ordinal)
                || string.Equals(method.Name, "ToUpper", StringComparison.Ordinal)
            )
            {
                return method.Parameters.Length == 0;
            }

            if (string.Equals(method.Name, "Equals", StringComparison.Ordinal))
            {
                // Equals(object) is reference semantics, and Equals(value, null) is a null check.
                if (
                    method.Parameters.Length == 1
                    && method.Parameters[0].Type.SpecialType != SpecialType.System_String
                )
                {
                    return false;
                }

                foreach (IArgumentOperation argument in invocation.Arguments)
                {
                    if (IsNull(argument.Value))
                    {
                        return false;
                    }
                }
            }

            // char overloads are ordinal by definition.
            if (
                method.Parameters.Length != 0
                && method.Parameters[0].Type.SpecialType == SpecialType.System_Char
            )
            {
                return false;
            }

            foreach (IParameterSymbol parameter in method.Parameters)
            {
                if (IsComparisonOrCulture(parameter.Type))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsNull(IOperation operation)
        {
            Optional<object> constant = operation.ConstantValue;
            return constant.HasValue && constant.Value == null;
        }

        private static bool IsComparisonOrCulture(ITypeSymbol type)
        {
            if (!(type is INamedTypeSymbol named))
            {
                return false;
            }

            string containingNamespace = named.ContainingNamespace?.ToDisplayString();
            if (string.Equals(named.Name, "StringComparison", StringComparison.Ordinal))
            {
                return string.Equals(containingNamespace, "System", StringComparison.Ordinal);
            }

            return string.Equals(named.Name, "CultureInfo", StringComparison.Ordinal)
                && string.Equals(
                    containingNamespace,
                    "System.Globalization",
                    StringComparison.Ordinal
                );
        }

        private static void OnBinaryOperator(OperationAnalysisContext context)
        {
            IBinaryOperation binary = (IBinaryOperation)context.Operation;
            if (
                binary.OperatorKind != BinaryOperatorKind.Equals
                && binary.OperatorKind != BinaryOperatorKind.NotEquals
            )
            {
                return;
            }

            if (IsNull(binary.LeftOperand) || IsNull(binary.RightOperand))
            {
                return;
            }

            if (
                binary.LeftOperand.Type == null
                || binary.RightOperand.Type == null
                || binary.LeftOperand.Type.SpecialType != SpecialType.System_String
                || binary.RightOperand.Type.SpecialType != SpecialType.System_String
            )
            {
                return;
            }

            context.ReportDiagnostic(
                Diagnostic.Create(
                    UnityHelpersDiagnostics.StringEqualityHasImplicitComparison,
                    binary.Syntax.GetLocation(),
                    binary.OperatorKind == BinaryOperatorKind.Equals ? "==" : "!="
                )
            );
        }

        private static void OnInvocation(OperationAnalysisContext context)
        {
            IInvocationOperation invocation = (IInvocationOperation)context.Operation;
            if (
                !HasImplicitPolicy(invocation)
                || (
                    StringComparisonPolicyAnalyzer.HasImplicitPolicy(invocation.TargetMethod)
                    && StringComparisonPolicyAnalyzer.IsLeftTo(
                        UnityHelpersDiagnostics.StringMethodHasImplicitComparison,
                        UnityHelpersDiagnostics.StringEqualityHasImplicitComparison,
                        context
                    )
                )
            )
            {
                return;
            }

            context.ReportDiagnostic(
                Diagnostic.Create(
                    UnityHelpersDiagnostics.StringEqualityHasImplicitComparison,
                    invocation.Syntax.GetLocation(),
                    invocation.Syntax.ToString()
                )
            );
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterOperationAction(OnBinaryOperator, OperationKind.BinaryOperator);
            context.RegisterOperationAction(OnInvocation, OperationKind.Invocation);
        }
    }
}
