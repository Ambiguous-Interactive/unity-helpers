// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Diagnostics;
    using Microsoft.CodeAnalysis.Operations;

    /// <summary>Checks rendering waits and allocations on iterator loops when enabled.</summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class IteratorWaitAnalyzer : DiagnosticAnalyzer
    {
        private const string EndOfFrameType = "UnityEngine.WaitForEndOfFrame";
        private const string BuffersType = "WallstopStudios.UnityHelpers.Utils.Buffers";

        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(
                UnityHelpersDiagnostics.EndOfFrameWait,
                UnityHelpersDiagnostics.LoopYieldAllocation
            );

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        private static void OnCompilationStart(CompilationStartAnalysisContext context)
        {
            Compilation compilation = context.Compilation;
            INamedTypeSymbol endOfFrame = compilation.GetTypeByMetadataName(EndOfFrameType);
            INamedTypeSymbol seconds = compilation.GetTypeByMetadataName(
                "UnityEngine.WaitForSeconds"
            );
            INamedTypeSymbol realTime = compilation.GetTypeByMetadataName(
                "UnityEngine.WaitForSecondsRealtime"
            );
            INamedTypeSymbol fixedUpdate = compilation.GetTypeByMetadataName(
                "UnityEngine.WaitForFixedUpdate"
            );
            if (endOfFrame == null && seconds == null && realTime == null && fixedUpdate == null)
            {
                return;
            }

            if (endOfFrame != null)
            {
                INamedTypeSymbol buffers = compilation.GetTypeByMetadataName(BuffersType);
                context.RegisterOperationAction(
                    operation => OnFrameSource(operation, endOfFrame, buffers),
                    OperationKind.ObjectCreation,
                    OperationKind.FieldReference
                );
            }
            context.RegisterOperationAction(
                operation => OnYield(operation, endOfFrame, seconds, realTime, fixedUpdate),
                OperationKind.YieldReturn
            );
        }

        private static void OnFrameSource(
            OperationAnalysisContext context,
            INamedTypeSymbol endOfFrame,
            INamedTypeSymbol buffers
        )
        {
            IOperation source = context.Operation;
            if (
                !SymbolEqualityComparer.Default.Equals(source.Type, endOfFrame)
                || source is IFieldReferenceOperation field
                    && !SymbolEqualityComparer.Default.Equals(field.Field.ContainingType, buffers)
            )
            {
                return;
            }

            // Direct yields are handled by OnYield, including cached locals and parameters.
            IOperation owner = source;
            while (
                owner.Parent is IOperation parent
                && parent is not (ILocalFunctionOperation or IAnonymousFunctionOperation)
            )
            {
                if (parent is INameOfOperation)
                {
                    return;
                }
                if (
                    parent.Kind == OperationKind.YieldReturn
                    && SymbolEqualityComparer.Default.Equals(
                        Operand((IReturnOperation)parent)?.Type,
                        endOfFrame
                    )
                )
                {
                    return;
                }
                owner = parent;
            }
            foreach (
                SyntaxNode node in owner.Syntax.DescendantNodes(static child =>
                    child is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)
                )
            )
            {
                if (node is YieldStatementSyntax)
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            UnityHelpersDiagnostics.EndOfFrameWait,
                            source.Syntax.GetLocation()
                        )
                    );
                    return;
                }
            }
        }

        private static IOperation Operand(IReturnOperation statement)
        {
            IOperation value = statement.ReturnedValue;
            while (
                value is IConversionOperation conversion
                && conversion.OperatorMethod == null
                && conversion.Conversion.IsImplicit
            )
            {
                value = conversion.Operand;
            }
            return value;
        }

        private static void OnYield(
            OperationAnalysisContext context,
            INamedTypeSymbol endOfFrame,
            INamedTypeSymbol seconds,
            INamedTypeSymbol realTime,
            INamedTypeSymbol fixedUpdate
        )
        {
            IOperation value = Operand((IReturnOperation)context.Operation);
            if (
                value?.Type == null
                || value.ConstantValue.HasValue && value.ConstantValue.Value == null
            )
            {
                return;
            }
            ITypeSymbol type = value.Type;
            bool frame = SymbolEqualityComparer.Default.Equals(type, endOfFrame);
            if (frame)
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        UnityHelpersDiagnostics.EndOfFrameWait,
                        value.Syntax.GetLocation()
                    )
                );
            }
            if (
                value is not IObjectCreationOperation
                || !(
                    frame
                    || SymbolEqualityComparer.Default.Equals(type, seconds)
                    || SymbolEqualityComparer.Default.Equals(type, realTime)
                    || SymbolEqualityComparer.Default.Equals(type, fixedUpdate)
                )
            )
            {
                return;
            }

            for (IOperation parent = value.Parent; parent != null; parent = parent.Parent)
            {
                if (parent is ILocalFunctionOperation or IAnonymousFunctionOperation)
                {
                    return;
                }
                if (parent is ILoopOperation)
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            UnityHelpersDiagnostics.LoopYieldAllocation,
                            value.Syntax.GetLocation(),
                            type.Name
                        )
                    );
                    return;
                }
            }
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterCompilationStartAction(OnCompilationStart);
        }
    }
}
