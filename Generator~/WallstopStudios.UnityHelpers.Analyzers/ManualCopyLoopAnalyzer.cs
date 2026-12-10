// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;
    using Microsoft.CodeAnalysis.Operations;

    /// <summary>
    /// Reports a manual element-by-element copy loop whose source and destination are exact
    /// arrays or <c>List&lt;T&gt;</c> values a bulk copy can replace.
    /// </summary>
    /// <remarks>
    /// The claimed shapes are narrow on purpose. The loop must be a forward <c>for</c> over the
    /// source's own <c>Length</c> or <c>Count</c>, its body must be the single copy statement,
    /// and the element types must match exactly, so a covariant destination such as an
    /// <c>object[]</c> receiving <c>string</c> elements is never reported. An interface source
    /// such as <c>IReadOnlyList&lt;T&gt;</c> is excluded because its indexer goes through an
    /// interface getter. An indexed assignment into a <c>List&lt;T&gt;</c> is excluded because no
    /// bulk operation overwrites a list in place without changing what happens to any tail past
    /// the copied prefix. A <c>List&lt;T&gt;</c> source copying into another list with
    /// <c>Add</c> is excluded because the bound is re-evaluated each iteration: when both
    /// symbols alias one list the loop never terminates, while <c>AddRange</c> would. Receivers
    /// are unwrapped only through identity conversions and values only through built-in
    /// conversions, so a user-defined conversion on the bound, an index or an element is never
    /// reported. Every reported shape also assumes the precondition in the diagnostic message: a
    /// bulk copy throws different exceptions than the loop when a destination is null or too
    /// short.
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class ManualCopyLoopAnalyzer : DiagnosticAnalyzer
    {
        private const string ListMetadataName = "System.Collections.Generic.List`1";
        private const string AddMethodName = nameof(List<int>.Add);
        private const string CountPropertyName = nameof(List<int>.Count);
        private const string LengthPropertyName = nameof(string.Length);

        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(UnityHelpersDiagnostics.ManualCopyLoop);

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        private static void OnCompilationStart(CompilationStartAnalysisContext context)
        {
            INamedTypeSymbol list = context.Compilation.GetTypeByMetadataName(ListMetadataName);
            context.RegisterOperationAction(
                (OperationAnalysisContext operationContext) => AnalyzeLoop(operationContext, list),
                OperationKind.Loop
            );
        }

        private static void AnalyzeLoop(OperationAnalysisContext context, INamedTypeSymbol list)
        {
            if (
                list == null
                || !(context.Operation is IForLoopOperation loop)
                || !TryGetSingleIndex(loop, out ILocalSymbol index)
                || !IsSimpleForwardWalk(
                    loop,
                    index,
                    out ISymbol boundSequence,
                    out ISymbol boundReceiver,
                    out ITypeSymbol boundType,
                    out string boundPropertyName
                )
                || !TryGetSingleBodyOperation(loop.Body, out IOperation body)
            )
            {
                return;
            }

            string suggestion;
            ISymbol source;
            ISymbol sourceReceiver;
            string sourceText;
            ISymbol destination;
            string destinationText;
            if (body is ISimpleAssignmentOperation assignment)
            {
                if (
                    assignment.Kind != OperationKind.SimpleAssignment
                    || !TryGetIndexedElement(
                        assignment.Value,
                        index,
                        out source,
                        out sourceReceiver,
                        out string sourceElementText,
                        out ITypeSymbol sourceType,
                        out ITypeSymbol sourceElementType
                    )
                    || !TryGetIndexedElement(
                        assignment.Target,
                        index,
                        out destination,
                        out ISymbol destinationReceiver,
                        out string destinationElementText,
                        out ITypeSymbol destinationType,
                        out ITypeSymbol destinationElementType
                    )
                    || !IsExactArray(destinationType)
                    || !IsExactArrayOrList(sourceType, list, out bool sourceIsArray)
                    || !NamesSameSequence(
                        boundSequence,
                        boundReceiver,
                        boundType,
                        source,
                        sourceReceiver,
                        sourceType
                    )
                    || !BoundMatchesSourceKind(boundPropertyName, sourceIsArray)
                    || SameSequence(source, sourceReceiver, destination, destinationReceiver)
                    || !SymbolEqualityComparer.Default.Equals(
                        sourceElementType,
                        destinationElementType
                    )
                )
                {
                    return;
                }

                sourceText = sourceElementText;
                destinationText = destinationElementText;
                suggestion = sourceIsArray
                    ? "Array.Copy("
                        + sourceText
                        + ", "
                        + destinationText
                        + ", "
                        + sourceText
                        + ".Length)"
                    : sourceText + ".CopyTo(" + destinationText + ")";
            }
            else if (body is IInvocationOperation invocation)
            {
                if (
                    !IsListAdd(invocation, list)
                    || invocation.Arguments.Length != 1
                    || !TryGetSequence(
                        invocation.Instance,
                        out destination,
                        out ISymbol destinationReceiver,
                        out string destinationSequenceText,
                        out ITypeSymbol destinationType
                    )
                    || !IsExactList(destinationType, list)
                    || !TryGetIndexedElement(
                        invocation.Arguments[0].Value,
                        index,
                        out source,
                        out sourceReceiver,
                        out string sourceElementText,
                        out ITypeSymbol sourceType,
                        out ITypeSymbol sourceElementType
                    )
                    || !IsExactArrayOrList(sourceType, list, out bool sourceIsArray)
                    || !sourceIsArray
                    || !NamesSameSequence(
                        boundSequence,
                        boundReceiver,
                        boundType,
                        source,
                        sourceReceiver,
                        sourceType
                    )
                    || !BoundMatchesSourceKind(boundPropertyName, sourceIsArray)
                    || SameSequence(source, sourceReceiver, destination, destinationReceiver)
                    || !SymbolEqualityComparer.Default.Equals(
                        sourceElementType,
                        GetElementType(destinationType, list)
                    )
                )
                {
                    return;
                }

                sourceText = sourceElementText;
                destinationText = destinationSequenceText;
                suggestion = destinationText + ".AddRange(" + sourceText + ")";
            }
            else
            {
                return;
            }

            context.ReportDiagnostic(
                Diagnostic.Create(
                    UnityHelpersDiagnostics.ManualCopyLoop,
                    loop.Syntax.GetLocation(),
                    sourceText,
                    destinationText,
                    suggestion
                )
            );
        }

        private static bool TryGetSingleIndex(IForLoopOperation loop, out ILocalSymbol index)
        {
            List<ILocalSymbol> declared = new List<ILocalSymbol>();
            foreach (IOperation before in loop.Before)
            {
                if (!(before is IVariableDeclarationGroupOperation group))
                {
                    continue;
                }

                foreach (IVariableDeclarationOperation declaration in group.Declarations)
                {
                    foreach (IVariableDeclaratorOperation declarator in declaration.Declarators)
                    {
                        if (
                            declarator.Symbol == null
                            || declarator.Symbol.Type.SpecialType != SpecialType.System_Int32
                            || !IsZero(declarator.Initializer?.Value)
                        )
                        {
                            index = null;
                            return false;
                        }

                        declared.Add(declarator.Symbol);
                    }
                }
            }

            if (declared.Count != 1)
            {
                index = null;
                return false;
            }

            index = declared[0];
            return true;
        }

        private static bool IsSimpleForwardWalk(
            IForLoopOperation loop,
            ILocalSymbol index,
            out ISymbol boundSequence,
            out ISymbol boundReceiver,
            out ITypeSymbol boundType,
            out string boundPropertyName
        )
        {
            boundSequence = null;
            boundReceiver = null;
            boundType = null;
            boundPropertyName = null;
            if (
                !(loop.Condition is IBinaryOperation condition)
                || condition.OperatorKind != BinaryOperatorKind.LessThan
                || !IsLocal(condition.LeftOperand, index)
                || !(condition.RightOperand is IPropertyReferenceOperation bound)
                || (
                    !string.Equals(
                        bound.Property.Name,
                        LengthPropertyName,
                        System.StringComparison.Ordinal
                    )
                    && !string.Equals(
                        bound.Property.Name,
                        CountPropertyName,
                        System.StringComparison.Ordinal
                    )
                )
                || !TryGetSequence(
                    bound.Instance,
                    out boundSequence,
                    out boundReceiver,
                    out _,
                    out boundType
                )
            )
            {
                return false;
            }

            boundPropertyName = bound.Property.Name;
            if (loop.AtLoopBottom.Length != 1)
            {
                return false;
            }

            IOperation step = loop.AtLoopBottom[0];
            if (step is IExpressionStatementOperation statement)
            {
                step = statement.Operation;
            }

            return step is IIncrementOrDecrementOperation increment
                && increment.Kind == OperationKind.Increment
                && IsLocal(increment.Target, index);
        }

        private static bool TryGetSingleBodyOperation(IOperation body, out IOperation operation)
        {
            operation = body;
            if (operation is IBlockOperation block)
            {
                if (block.Operations.Length != 1)
                {
                    operation = null;
                    return false;
                }

                operation = block.Operations[0];
            }

            if (operation is IExpressionStatementOperation statement)
            {
                operation = statement.Operation;
            }

            return operation != null;
        }

        private static bool TryGetIndexedElement(
            IOperation operation,
            ILocalSymbol index,
            out ISymbol sequence,
            out ISymbol receiver,
            out string sequenceText,
            out ITypeSymbol sequenceType,
            out ITypeSymbol elementType
        )
        {
            sequence = null;
            receiver = null;
            sequenceText = null;
            sequenceType = null;
            elementType = null;
            IOperation unwrapped = UnwrapConversions(operation);
            switch (unwrapped)
            {
                case IArrayElementReferenceOperation array:
                    if (array.Indices.Length != 1 || !IsLocal(array.Indices[0], index))
                    {
                        return false;
                    }

                    if (
                        !TryGetSequence(
                            array.ArrayReference,
                            out sequence,
                            out receiver,
                            out sequenceText,
                            out sequenceType
                        ) || !(sequenceType is IArrayTypeSymbol arrayType)
                    )
                    {
                        return false;
                    }

                    elementType = arrayType.ElementType;
                    return true;
                case IPropertyReferenceOperation property
                    when property.Property.IsIndexer
                        && property.Arguments.Length == 1
                        && IsLocal(property.Arguments[0].Value, index):
                    if (
                        !TryGetSequence(
                            property.Instance,
                            out sequence,
                            out receiver,
                            out sequenceText,
                            out sequenceType
                        )
                    )
                    {
                        return false;
                    }

                    elementType = property.Type;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryGetSequence(
            IOperation instance,
            out ISymbol sequence,
            out ISymbol receiver,
            out string sequenceText,
            out ITypeSymbol sequenceType
        )
        {
            sequence = null;
            receiver = null;
            sequenceText = null;
            sequenceType = null;
            IOperation unwrapped = UnwrapIdentityConversions(instance);
            if (unwrapped != null)
            {
                sequenceText = unwrapped.Syntax.ToString();
            }

            switch (unwrapped)
            {
                case ILocalReferenceOperation local:
                    sequence = local.Local;
                    sequenceType = local.Type;
                    return true;
                case IParameterReferenceOperation parameter:
                    sequence = parameter.Parameter;
                    sequenceType = parameter.Type;
                    return true;
                case IFieldReferenceOperation field:
                    if (!TryGetReceiver(field.Instance, out receiver))
                    {
                        return false;
                    }

                    sequence = field.Field;
                    sequenceType = field.Type;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryGetReceiver(IOperation instance, out ISymbol receiver)
        {
            receiver = null;
            switch (instance)
            {
                case null:
                case IInstanceReferenceOperation _:
                    return true;
                case IFieldReferenceOperation field:
                    if (field.Instance != null && !(field.Instance is IInstanceReferenceOperation))
                    {
                        return false;
                    }

                    receiver = field.Field;
                    return true;
                case ILocalReferenceOperation local:
                    receiver = local.Local;
                    return true;
                case IParameterReferenceOperation parameter:
                    receiver = parameter.Parameter;
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsListAdd(IInvocationOperation invocation, INamedTypeSymbol list)
        {
            IMethodSymbol method = invocation.TargetMethod;
            return method != null
                && string.Equals(method.Name, AddMethodName, System.StringComparison.Ordinal)
                && method.Parameters.Length == 1
                && method.ReturnType.SpecialType == SpecialType.System_Void
                && method.ContainingType != null
                && SymbolEqualityComparer.Default.Equals(
                    method.ContainingType.OriginalDefinition,
                    list
                );
        }

        private static bool IsExactArray(ITypeSymbol type)
        {
            return type is IArrayTypeSymbol array && array.Rank == 1;
        }

        private static bool IsExactList(ITypeSymbol type, INamedTypeSymbol list)
        {
            return list != null
                && type is INamedTypeSymbol named
                && named.IsGenericType
                && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, list);
        }

        private static bool IsExactArrayOrList(
            ITypeSymbol type,
            INamedTypeSymbol list,
            out bool isArray
        )
        {
            isArray = IsExactArray(type);
            return isArray || IsExactList(type, list);
        }

        private static ITypeSymbol GetElementType(ITypeSymbol type, INamedTypeSymbol list)
        {
            if (IsExactArray(type))
            {
                return ((IArrayTypeSymbol)type).ElementType;
            }

            if (IsExactList(type, list))
            {
                return ((INamedTypeSymbol)type).TypeArguments[0];
            }

            return null;
        }

        private static bool BoundMatchesSourceKind(string boundPropertyName, bool sourceIsArray)
        {
            return string.Equals(
                boundPropertyName,
                sourceIsArray ? LengthPropertyName : CountPropertyName,
                System.StringComparison.Ordinal
            );
        }

        private static bool NamesSameSequence(
            ISymbol boundSequence,
            ISymbol boundReceiver,
            ITypeSymbol boundType,
            ISymbol sequence,
            ISymbol receiver,
            ITypeSymbol sequenceType
        )
        {
            return SameSequence(boundSequence, boundReceiver, sequence, receiver)
                && SymbolEqualityComparer.Default.Equals(boundType, sequenceType);
        }

        private static bool SameSequence(
            ISymbol first,
            ISymbol firstReceiver,
            ISymbol second,
            ISymbol secondReceiver
        )
        {
            return SymbolEqualityComparer.Default.Equals(first, second)
                && SymbolEqualityComparer.Default.Equals(firstReceiver, secondReceiver);
        }

        private static IOperation UnwrapConversions(IOperation operation)
        {
            while (
                operation is IConversionOperation conversion
                && conversion.Conversion.MethodSymbol == null
            )
            {
                operation = conversion.Operand;
            }

            return operation;
        }

        private static IOperation UnwrapIdentityConversions(IOperation operation)
        {
            while (operation is IConversionOperation conversion && conversion.Conversion.IsIdentity)
            {
                operation = conversion.Operand;
            }

            return operation;
        }

        private static bool IsLocal(IOperation operation, ILocalSymbol index)
        {
            return UnwrapConversions(operation) is ILocalReferenceOperation local
                && SymbolEqualityComparer.Default.Equals(local.Local, index);
        }

        private static bool IsZero(IOperation operation)
        {
            return operation != null
                && operation.ConstantValue.HasValue
                && operation.ConstantValue.Value is int value
                && value == 0;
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
