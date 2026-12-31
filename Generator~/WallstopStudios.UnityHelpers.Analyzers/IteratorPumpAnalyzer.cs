// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Threading;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Diagnostics;
    using Microsoft.CodeAnalysis.Operations;

    /// <summary>Reports manual steps without a read of the same iterator's Current after a successful advance.</summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class IteratorPumpAnalyzer : DiagnosticAnalyzer
    {
        private static readonly object RootReceiver = new();
        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(UnityHelpersDiagnostics.UnobservedCurrent);

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        private static void OnInvocation(OperationAnalysisContext context)
        {
            IInvocationOperation step = (IInvocationOperation)context.Operation;
            if (step.IsImplicit || !IsMoveNext(step, context.CancellationToken))
            {
                return;
            }
            if (
                !AdvancesDefensiveCopy(step, context)
                && (
                    ForwardsStep(step, context.ContainingSymbol, context.CancellationToken)
                    || ConsumesCurrent(step, context)
                )
            )
            {
                return;
            }

            context.ReportDiagnostic(
                Diagnostic.Create(
                    UnityHelpersDiagnostics.UnobservedCurrent,
                    step.Syntax.GetLocation(),
                    step.Syntax.ToString()
                )
            );
        }

        private static bool AdvancesDefensiveCopy(
            IInvocationOperation step,
            OperationAnalysisContext context
        )
        {
            if (step.TargetMethod.IsReadOnly)
            {
                return false;
            }

            // A readonly struct owner also makes its nested value-type fields readonly.
            IOperation receiver = Receiver(step.Instance);
            while (receiver?.Type?.IsValueType == true)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                // Conditional access unwraps a nullable struct into a temporary value.
                if (receiver.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                {
                    return true;
                }
                switch (receiver)
                {
                    case IFieldReferenceOperation field:
                        if (
                            field.Field.IsReadOnly
                            && !CanWriteField(field, context.ContainingSymbol)
                        )
                        {
                            return true;
                        }
                        receiver = Receiver(field.Instance);
                        break;
                    case IParameterReferenceOperation parameter:
                        return parameter.Parameter.RefKind == RefKind.In;
                    case ILocalReferenceOperation local:
                        return local.Local.RefKind == RefKind.RefReadOnly;
                    case IPropertyReferenceOperation property:
                        return property.Property.RefKind != RefKind.Ref;
                    case IInstanceReferenceOperation instance:
                        return instance.ReferenceKind
                                == InstanceReferenceKind.ContainingTypeInstance
                            && context.ContainingSymbol is IMethodSymbol { IsReadOnly: true };
                    default:
                        return false;
                }
            }
            return false;
        }

        private static bool CanWriteField(IFieldReferenceOperation field, ISymbol owner)
        {
            if (
                owner is not IMethodSymbol method
                || !SymbolEqualityComparer.Default.Equals(
                    method.ContainingType,
                    field.Field.ContainingType
                )
            )
            {
                return false;
            }
            // Nested functions do not inherit a constructor's permission to write readonly fields.
            for (IOperation parent = field.Parent; parent != null; parent = parent.Parent)
            {
                if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
                {
                    return false;
                }
            }
            return field.Field.IsStatic
                ? method.MethodKind == MethodKind.StaticConstructor
                : (method.MethodKind == MethodKind.Constructor || method.IsInitOnly)
                    && field.Instance
                        is IInstanceReferenceOperation
                        {
                            ReferenceKind: InstanceReferenceKind.ContainingTypeInstance
                        };
        }

        private static bool IsMoveNext(
            IInvocationOperation call,
            CancellationToken cancellationToken
        )
        {
            return HasStepSignature(call.TargetMethod)
                && IsEnumeratorMember(call.TargetMethod, call.Instance, cancellationToken);
        }

        private static bool HasStepSignature(IMethodSymbol method)
        {
            return method.Arity == 0
                && method.Parameters.IsEmpty
                && method.ReturnType.SpecialType == SpecialType.System_Boolean
                && method.RefKind == RefKind.None
                && !method.IsStatic
                && string.Equals(
                    method.Name,
                    nameof(IEnumerator.MoveNext),
                    StringComparison.Ordinal
                );
        }

        // A delegating enumerator exposes Current separately, after its caller observes MoveNext.
        private static bool ForwardsStep(
            IInvocationOperation step,
            ISymbol owner,
            CancellationToken cancellationToken
        )
        {
            if (
                owner is not IMethodSymbol method
                || Receiver(step.Instance)
                    is not IFieldReferenceOperation { Instance: IInstanceReferenceOperation }
                    && !(method.IsOverride && step.Instance?.Syntax is BaseExpressionSyntax)
            )
            {
                return false;
            }

            IOperation result = step;
            while (result.Parent is IOperation parent)
            {
                switch (parent)
                {
                    case IParenthesizedOperation:
                    case IConditionalOperation choice when choice.Condition != result:
                    case IBinaryOperation gate
                        when gate.OperatorKind == BinaryOperatorKind.ConditionalAnd
                            && gate.RightOperand == result:
                        result = parent;
                        break;
                    case IReturnOperation:
                        return !IsExcluded(result, null)
                            && ExposesCurrent(method, cancellationToken);
                    default:
                        return false;
                }
            }
            return false;
        }

        private static bool ExposesCurrent(
            IMethodSymbol method,
            CancellationToken cancellationToken
        )
        {
            if (method.ExplicitInterfaceImplementations.Length == 1)
            {
                method = method.ExplicitInterfaceImplementations[0];
            }
            if (!HasStepSignature(method))
            {
                return false;
            }
            if (IsEnumeratorMember(method, null, cancellationToken))
            {
                return true;
            }

            // C# also permits a foreach enumerator with public MoveNext and Current members.
            if (method.DeclaredAccessibility != Accessibility.Public)
            {
                return false;
            }
            foreach (
                ISymbol member in method.ContainingType.GetMembers(nameof(IEnumerator.Current))
            )
            {
                if (
                    member is IPropertySymbol
                    {
                        IsStatic: false,
                        IsIndexer: false,
                        GetMethod: { DeclaredAccessibility: Accessibility.Public },
                    }
                )
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsEnumeratorMember(
            ISymbol member,
            IOperation receiver,
            CancellationToken cancellationToken
        )
        {
            INamedTypeSymbol owner = receiver?.Type as INamedTypeSymbol ?? member.ContainingType;
            if (owner == null)
            {
                return false;
            }
            if (IsEnumerator(member.ContainingType))
            {
                return true;
            }

            foreach (INamedTypeSymbol contract in owner.AllInterfaces)
            {
                if (!IsEnumerator(contract))
                {
                    continue;
                }
                foreach (ISymbol candidate in contract.GetMembers(member.Name))
                {
                    // Roslyn may return the virtual base implementation for an overridden member.
                    ISymbol implementation = owner.FindImplementationForInterfaceMember(candidate);
                    for (ISymbol current = member; current != null && implementation != null; )
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (SymbolEqualityComparer.Default.Equals(implementation, current))
                        {
                            return true;
                        }
                        current = current switch
                        {
                            IMethodSymbol method => method.OverriddenMethod,
                            IPropertySymbol property => property.OverriddenProperty,
                            _ => null,
                        };
                    }
                }
            }
            return false;
        }

        private static bool IsEnumerator(INamedTypeSymbol type)
        {
            return type?.OriginalDefinition.SpecialType
                is SpecialType.System_Collections_IEnumerator
                    or SpecialType.System_Collections_Generic_IEnumerator_T;
        }

        private static bool ConsumesCurrent(
            IInvocationOperation step,
            OperationAnalysisContext context
        )
        {
            (IOperation scope, HashSet<IOperation> excluded) = StepScope(
                step,
                context.CancellationToken
            );
            IOperation body = scope;
            while (
                body.Parent is IOperation owner
                && owner is not (IAnonymousFunctionOperation or ILocalFunctionOperation)
            )
            {
                body = owner;
            }

            // Record the current object at each assignment so a later write cannot move an alias.
            Dictionary<object, Dictionary<ISymbol, object>> values = new();
            Dictionary<IArrayInitializerOperation, int> positions = null;
            Stack<(
                IOperation Boundary,
                IOperation Value,
                object Owner,
                ISymbol Symbol,
                bool Advances
            )> pendingWrites = null;
            // A step on a reference assignment uses the object produced when that write completes.
            IOperation receiver = Receiver(step.Instance);
            IFieldSymbol stepField = (receiver as IFieldReferenceOperation)?.Field;
            ISimpleAssignmentOperation assignedReceiver = receiver
                is ISimpleAssignmentOperation { Type: { IsReferenceType: true } } assignment
                ? assignment
                : null;
            IOperation nextBody =
                scope is IWhileLoopOperation loop
                && loop.Syntax is DoStatementSyntax
                && loop.Condition.Syntax.Span.Contains(step.Syntax.Span)
                    ? loop.Body
                    : null;
            IOperation nextCondition = null;
            if (scope is IForLoopOperation counted)
            {
                foreach (IOperation increment in counted.AtLoopBottom)
                {
                    if (increment.Syntax.Span.Contains(step.Syntax.Span))
                    {
                        nextCondition = counted.Condition;
                        nextBody = counted.Body;
                        break;
                    }
                }
            }

            // A struct copied after this step carries the item until that copy advances.
            HashSet<object> current = new();
            // A loop increment runs after the body and before the next condition.
            IOperation next = nextCondition ?? nextBody;
            for (IOperation scan = body; scan != null; scan = next)
            {
                if (scan != body)
                {
                    next = scan == nextCondition ? nextBody : null;
                    CompleteWrites(
                        null,
                        pendingWrites,
                        values,
                        current,
                        stepField,
                        context.CancellationToken
                    );
                }
                foreach (IOperation candidate in scan.DescendantsAndSelf())
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (
                        scope.Syntax.Span.End <= candidate.Syntax.SpanStart
                        || (
                            candidate.Parent is not IArrayInitializerOperation
                            && candidate
                                is not (
                                    IVariableDeclaratorOperation
                                    or ISimpleAssignmentOperation
                                    or IArgumentOperation
                                    {
                                        Parameter: { RefKind: RefKind.Out or RefKind.Ref }
                                    }
                                    or IPropertyReferenceOperation
                                    or IInvocationOperation
                                )
                        )
                        || IsExcluded(candidate, body, excluded)
                    )
                    {
                        continue;
                    }

                    CompleteWrites(
                        candidate,
                        pendingWrites,
                        values,
                        current,
                        stepField,
                        context.CancellationToken
                    );
                    // Snapshot each initializer value after its own side effects and before the
                    // next element can reassign it. Nested arrays have separate positions.
                    if (
                        candidate.Parent is IArrayInitializerOperation initializer
                        && initializer.Parent
                            is IArrayCreationOperation
                            {
                                Type: IArrayTypeSymbol { Rank: 1, BaseType: { } arrayType }
                            } array
                    )
                    {
                        positions ??= new();
                        int index = positions.TryGetValue(initializer, out int nextIndex)
                            ? nextIndex
                            : 0;
                        if (index + 1 == initializer.ElementValues.Length)
                        {
                            positions.Remove(initializer);
                        }
                        else
                        {
                            positions[initializer] = index + 1;
                        }
                        object slot = ArraySlot(array, arrayType, index, values);
                        pendingWrites ??= new();
                        pendingWrites.Push((candidate, candidate, slot, arrayType, false));
                    }
                    if (
                        candidate
                        is IVariableDeclaratorOperation
                            or ISimpleAssignmentOperation
                            or IArgumentOperation
                    )
                    {
                        (object writeOwner, ISymbol symbol) = AssignmentTarget(candidate, values);
                        bool advances = candidate == assignedReceiver;
                        if (writeOwner != null || advances)
                        {
                            pendingWrites ??= new();
                            // A callee can replace a ref or out argument after evaluating all arguments.
                            IOperation boundary =
                                candidate is IArgumentOperation ? candidate.Parent : candidate;
                            IOperation value = candidate switch
                            {
                                ISimpleAssignmentOperation simple => simple.Value,
                                IVariableDeclaratorOperation declaration => declaration
                                    .Initializer
                                    .Value,
                                _ => null,
                            };
                            pendingWrites.Push((boundary, value, writeOwner, symbol, advances));
                        }
                        continue;
                    }
                    if (candidate == step)
                    {
                        if (assignedReceiver == null)
                        {
                            current.Add(Identity(step.Instance, values));
                        }
                        continue;
                    }
                    if (
                        current.Count == 0
                        || step.Syntax.Span.Contains(candidate.Syntax.Span)
                        || !scope.Syntax.Span.Contains(candidate.Syntax.Span)
                    )
                    {
                        continue;
                    }

                    if (candidate is IInvocationOperation call)
                    {
                        if (
                            IsMoveNext(call, context.CancellationToken)
                            && current.Remove(Identity(call.Instance, values))
                            && current.Count == 0
                        )
                        {
                            return false;
                        }
                        continue;
                    }

                    if (
                        candidate is IPropertyReferenceOperation read
                        && string.Equals(
                            read.Property.Name,
                            nameof(IEnumerator.Current),
                            StringComparison.Ordinal
                        )
                        && IsEnumeratorMember(
                            read.Property,
                            read.Instance,
                            context.CancellationToken
                        )
                        && !(
                            read.Parent is ISimpleAssignmentOperation write && write.Target == read
                        )
                        && !DiscardedHandleAnalyzer.IsDiscarded(read)
                        && current.Contains(Identity(CurrentSource(read.Instance), values))
                    )
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static void CompleteWrites(
            IOperation next,
            Stack<(
                IOperation Boundary,
                IOperation Value,
                object Owner,
                ISymbol Symbol,
                bool Advances
            )> pending,
            Dictionary<object, Dictionary<ISymbol, object>> values,
            HashSet<object> current,
            IFieldSymbol stepField,
            CancellationToken cancellationToken
        )
        {
            while (pending != null && 0 < pending.Count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (
                    IOperation boundary,
                    IOperation value,
                    object owner,
                    ISymbol symbol,
                    bool advances
                ) = pending.Peek();
                // A constructor has finished writing its arguments before the initializer runs.
                if (
                    next != null
                    && boundary.Syntax.Span.Contains(next.Syntax.Span)
                    && !(
                        value == null
                        && boundary
                            is IObjectCreationOperation
                            {
                                Initializer: IObjectOrCollectionInitializerOperation initializer
                            }
                        && initializer.Syntax.Span.Contains(next.Syntax.Span)
                    )
                )
                {
                    break;
                }
                pending.Pop();
                object assigned = Copy(value, values, current, stepField);
                if (symbol != null)
                {
                    Slot(owner, symbol, values, assigned);
                }
                else if (owner != null)
                {
                    // A write through a variable index can replace any tracked element.
                    values.Remove(owner);
                }
                if (advances)
                {
                    current.Add(assigned);
                }
            }
        }

        private static (IOperation Scope, HashSet<IOperation> Excluded) StepScope(
            IInvocationOperation step,
            CancellationToken cancellationToken
        )
        {
            IOperation block = null;
            HashSet<IOperation> excluded = null;
            // Only a successful step has a Current to consume. Null means either branch can follow it.
            bool? onSuccess = true;
            bool negated = false;
            for (IOperation child = step; child.Parent is IOperation parent; child = parent)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
                {
                    break;
                }
                if (parent is ILoopOperation)
                {
                    if (
                        onSuccess == false
                        && (
                            parent is IWhileLoopOperation loop && loop.Condition == child
                            || parent is IForLoopOperation counted && counted.Condition == child
                        )
                    )
                    {
                        return (child, excluded);
                    }
                    return (parent, excluded);
                }
                if (parent is IConditionalOperation branch)
                {
                    // A step inside one arm cannot consume a read or a write from the other.
                    bool inCondition = branch.Condition == child;
                    bool? takeTrue = inCondition ? onSuccess : branch.WhenTrue == child;
                    if (takeTrue.HasValue)
                    {
                        Exclude(ref excluded, takeTrue.Value ? branch.WhenFalse : branch.WhenTrue);
                    }
                    if (!inCondition)
                    {
                        continue;
                    }
                    if (branch.Syntax is IfStatementSyntax)
                    {
                        bool then = onSuccess ?? !negated;
                        IOperation success = then ? branch.WhenTrue : branch.WhenFalse;
                        IOperation failure = then ? branch.WhenFalse : branch.WhenTrue;
                        if (success != null && (!Exits(failure) || Exits(success)))
                        {
                            return (branch, excluded);
                        }
                        continue;
                    }

                    // A conditional expression may itself supply an enclosing condition.
                    bool? whenTrue = BooleanConstant(branch.WhenTrue);
                    bool? whenFalse = BooleanConstant(branch.WhenFalse);
                    onSuccess = onSuccess switch
                    {
                        true => whenTrue,
                        false => whenFalse,
                        _ => whenTrue == whenFalse ? whenTrue : null,
                    };
                    if (onSuccess.HasValue)
                    {
                        negated = !onSuccess.Value;
                    }
                    continue;
                }
                if (parent is ICoalesceOperation coalesce)
                {
                    // A successful conditional access has a Boolean value, so ?? skips its fallback.
                    if (coalesce.Value == child && onSuccess.HasValue)
                    {
                        Exclude(ref excluded, coalesce.WhenNull);
                    }
                    continue;
                }
                if (parent is IBlockOperation)
                {
                    block ??= parent;
                    continue;
                }
                if (
                    parent is IBinaryOperation gate
                    && gate.OperatorMethod == null
                    && gate.OperatorKind
                        is BinaryOperatorKind.ConditionalAnd
                            or BinaryOperatorKind.ConditionalOr
                )
                {
                    // If the step ran in the right operand, the left one already let it run.
                    if (gate.LeftOperand == child)
                    {
                        bool shortCircuit = gate.OperatorKind == BinaryOperatorKind.ConditionalOr;
                        if (onSuccess == shortCircuit)
                        {
                            Exclude(ref excluded, gate.RightOperand);
                        }
                        else
                        {
                            bool? right = BooleanConstant(gate.RightOperand);
                            if (onSuccess.HasValue || right == shortCircuit)
                            {
                                onSuccess = right;
                            }
                        }
                    }
                    continue;
                }
                bool? test = TestWithTrueOperand(parent, child, cancellationToken);
                if (test == false)
                {
                    onSuccess = !onSuccess;
                    negated = !negated;
                }
                else if (!test.HasValue)
                {
                    onSuccess = null;
                }
            }
            return (block ?? step, excluded);
        }

        private static void Exclude(ref HashSet<IOperation> excluded, IOperation operation)
        {
            if (operation != null)
            {
                excluded ??= new();
                excluded.Add(operation);
            }
        }

        private static bool Exits(IOperation branch)
        {
            if (branch is IBlockOperation block && !block.Operations.IsEmpty)
            {
                branch = block.Operations[block.Operations.Length - 1];
            }
            return branch?.Kind
                    is OperationKind.Return
                        or OperationKind.YieldBreak
                        or OperationKind.Throw
                || branch
                    is IBranchOperation { BranchKind: BranchKind.Break or BranchKind.Continue };
        }

        private static bool? TestWithTrueOperand(
            IOperation test,
            IOperation operand,
            CancellationToken cancellationToken
        )
        {
            switch (test)
            {
                case IParenthesizedOperation:
                case ISimpleAssignmentOperation assignment when assignment.Value == operand:
                case IConversionOperation { OperatorMethod: null }:
                case IConditionalAccessOperation access when access.WhenNotNull == operand:
                    return true;
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null }:
                    return false;
                case IIsPatternOperation match:
                    IPatternOperation pattern = match.Pattern;
                    bool negated = false;
                    while (pattern is INegatedPatternOperation inverse)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        negated = !negated;
                        pattern = inverse.Pattern;
                    }
                    if (pattern is IConstantPatternOperation constant)
                    {
                        bool? expected = BooleanConstant(constant.Value);
                        return negated ? !expected : expected;
                    }
                    return null;
                case IBinaryOperation comparison
                    when comparison.OperatorMethod == null
                        && comparison.OperatorKind
                            is BinaryOperatorKind.Equals
                                or BinaryOperatorKind.NotEquals:
                    IOperation other =
                        comparison.LeftOperand == operand
                            ? comparison.RightOperand
                            : comparison.LeftOperand;
                    bool? value = BooleanConstant(other);
                    return comparison.OperatorKind == BinaryOperatorKind.Equals ? value : !value;
                default:
                    return null;
            }
        }

        private static bool? BooleanConstant(IOperation operation)
        {
            while (
                operation is IConversionOperation conversion && conversion.OperatorMethod == null
            )
            {
                operation = conversion.Operand;
            }
            return operation.ConstantValue.HasValue && operation.ConstantValue.Value is bool value
                ? value
                : null;
        }

        private static bool IsExcluded(
            IOperation operation,
            IOperation body,
            HashSet<IOperation> excluded = null
        )
        {
            for (IOperation owner = operation; owner != null && owner != body; owner = owner.Parent)
            {
                if (
                    owner
                        is IAnonymousFunctionOperation
                            or ILocalFunctionOperation
                            or INameOfOperation
                    || excluded != null && excluded.Contains(owner)
                )
                {
                    return true;
                }
            }
            return false;
        }

        private static (object Owner, ISymbol Symbol) AssignmentTarget(
            IOperation write,
            Dictionary<object, Dictionary<ISymbol, object>> values
        )
        {
            if (write is IVariableDeclaratorOperation declaration)
            {
                return declaration.Initializer == null
                    ? default
                    : (RootReceiver, declaration.Symbol);
            }
            IOperation target = write is IArgumentOperation argument
                ? argument.Value
                : ((ISimpleAssignmentOperation)write).Target;
            IOperation receiver = Receiver(target);
            if (receiver is IArrayElementReferenceOperation element)
            {
                object owner = Identity(element.ArrayReference, values);
                return ArrayLocation(element, owner, values);
            }
            return receiver switch
            {
                ILocalReferenceOperation local => (RootReceiver, local.Local),
                IParameterReferenceOperation parameter => (RootReceiver, parameter.Parameter),
                IMemberReferenceOperation member
                    when member.Member is not IPropertySymbol { IsIndexer: true } => (
                    Identity(member.Instance, values),
                    member.Member
                ),
                _ => default,
            };
        }

        private static IOperation CurrentSource(
            IOperation operation,
            bool assignmentCompleted = false
        )
        {
            IOperation source = Receiver(operation);
            if (source is ISimpleAssignmentOperation assignment)
            {
                source = Receiver(assignmentCompleted ? assignment.Target : assignment.Value);
            }
            // Boxing preserves an existing item, but a step on the box cannot advance its source.
            return
                source is IConversionOperation { OperatorMethod: null } conversion
                && conversion.Type?.IsReferenceType == true
                && conversion.Operand.Type?.IsValueType == true
                ? Receiver(conversion.Operand)
                : source;
        }

        private static object Copy(
            IOperation value,
            Dictionary<object, Dictionary<ISymbol, object>> values,
            HashSet<object> current,
            IFieldSymbol stepField
        )
        {
            IOperation source = CurrentSource(value, assignmentCompleted: true);
            if (source?.Type?.IsReferenceType != true)
            {
                object copy = new();
                if (source?.Type?.IsValueType != true)
                {
                    return copy;
                }
                if (0 < current.Count && current.Contains(Identity(source, values)))
                {
                    current.Add(copy);
                }
                // Track only the stepped field. Copies share references but advance values independently.
                if (
                    stepField != null
                    && !stepField.IsStatic
                    && SymbolEqualityComparer.Default.Equals(source.Type, stepField.ContainingType)
                )
                {
                    object field = Slot(Identity(source, values), stepField, values);
                    if (stepField.Type.IsReferenceType)
                    {
                        Slot(copy, stepField, values, field);
                    }
                    else if (current.Contains(field))
                    {
                        current.Add(Slot(copy, stepField, values));
                    }
                }
                return copy;
            }
            // A successful step on a reference proves that reference was not null.
            if (
                source is ICoalesceOperation fallback
                && fallback.ValueConversion.IsIdentity
                && 0 < current.Count
            )
            {
                object first = Identity(fallback.Value, values);
                if (current.Contains(first))
                {
                    return first;
                }
            }
            // A repeated call or construction can give the next iteration a different iterator.
            if (
                source
                is IInvocationOperation
                    or IObjectCreationOperation
                    or IArrayCreationOperation
            )
            {
                object instance = new();
                if (values.TryGetValue(source, out Dictionary<ISymbol, object> initialized))
                {
                    values.Remove(source);
                    values.Add(instance, initialized);
                }
                return instance;
            }
            return Identity(source, values);
        }

        private static object Slot(
            object owner,
            ISymbol symbol,
            Dictionary<object, Dictionary<ISymbol, object>> values,
            object replacement = null
        )
        {
            if (!values.TryGetValue(owner, out Dictionary<ISymbol, object> members))
            {
                members = new Dictionary<ISymbol, object>(SymbolEqualityComparer.Default);
                values.Add(owner, members);
            }
            if (replacement == null && members.TryGetValue(symbol, out object current))
            {
                return current;
            }

            object value = replacement ?? new object();
            members[symbol] = value;
            return value;
        }

        private static object Identity(
            IOperation operation,
            Dictionary<object, Dictionary<ISymbol, object>> values
        )
        {
            IOperation receiver = Receiver(operation);
            // The operation walk visits an assignment receiver before it records the write.
            if (
                receiver is ISimpleAssignmentOperation assignment
                && assignment.Type?.IsReferenceType == true
            )
            {
                receiver = Receiver(assignment.Value);
            }
            if (
                receiver is IPropertyReferenceOperation property
                && property.Property.Type.IsValueType
                && property.Property.RefKind == RefKind.None
            )
            {
                return receiver;
            }
            Stack<IOperation> path = null;
            while (receiver is IMemberReferenceOperation or IArrayElementReferenceOperation)
            {
                if (
                    receiver is IPropertyReferenceOperation propertyRead
                    && (
                        propertyRead.Property.IsIndexer
                        || CreatesFreshInstance(propertyRead.Property)
                    )
                )
                {
                    break;
                }
                path ??= new Stack<IOperation>();
                path.Push(receiver);
                receiver = receiver is IArrayElementReferenceOperation element
                    ? Receiver(element.ArrayReference)
                    : Receiver(((IMemberReferenceOperation)receiver).Instance);
            }

            object owner = receiver switch
            {
                null => RootReceiver,
                IInstanceReferenceOperation instance => InstanceOwner(instance),
                ILocalReferenceOperation local => Slot(RootReceiver, local.Local, values),
                IParameterReferenceOperation parameter => Slot(
                    RootReceiver,
                    parameter.Parameter,
                    values
                ),
                _ => receiver,
            };
            while (path != null && 0 < path.Count)
            {
                IOperation part = path.Pop();
                if (part is IArrayElementReferenceOperation element)
                {
                    (object array, ISymbol symbol) = ArrayLocation(element, owner, values);
                    owner = symbol == null ? element : Slot(array, symbol, values);
                }
                else
                {
                    owner = Slot(owner, ((IMemberReferenceOperation)part).Member, values);
                }
            }
            return owner;
        }

        private static (object Owner, ISymbol Symbol) ArrayLocation(
            IArrayElementReferenceOperation element,
            object owner,
            Dictionary<object, Dictionary<ISymbol, object>> values
        )
        {
            if (
                element.Indices.Length != 1
                || element.Indices[0].ConstantValue is not { HasValue: true, Value: int index }
                || element.ArrayReference.Type?.BaseType is not INamedTypeSymbol arrayType
            )
            {
                return (owner, null);
            }
            return (ArraySlot(owner, arrayType, index, values), arrayType);
        }

        private static object ArraySlot(
            object owner,
            INamedTypeSymbol arrayType,
            int index,
            Dictionary<object, Dictionary<ISymbol, object>> values
        )
        {
            // Array aliases share their element slots, including through a covariant conversion.
            return (Slot(owner, arrayType, values), index);
        }

        private static bool CreatesFreshInstance(IPropertySymbol property)
        {
            if (!property.Type.IsReferenceType || property.GetMethod == null)
            {
                return false;
            }
            foreach (SyntaxReference reference in property.GetMethod.DeclaringSyntaxReferences)
            {
                ExpressionSyntax expression = reference.GetSyntax() switch
                {
                    ArrowExpressionClauseSyntax arrow => arrow.Expression,
                    AccessorDeclarationSyntax { ExpressionBody: { } getter } => getter.Expression,
                    AccessorDeclarationSyntax { Body: { } body }
                        when body.Statements.Count == 1
                            && body.Statements[0] is ReturnStatementSyntax result =>
                        result.Expression,
                    _ => null,
                };
                while (expression is ParenthesizedExpressionSyntax group)
                {
                    expression = group.Expression;
                }
                if (
                    expression
                    is ArrayCreationExpressionSyntax
                        or ImplicitArrayCreationExpressionSyntax
                        or ObjectCreationExpressionSyntax
                        or ImplicitObjectCreationExpressionSyntax
                )
                {
                    return true;
                }
            }
            return false;
        }

        private static object InstanceOwner(IInstanceReferenceOperation instance)
        {
            if (instance.ReferenceKind == InstanceReferenceKind.ContainingTypeInstance)
            {
                return RootReceiver;
            }
            for (IOperation owner = instance.Parent; owner != null; owner = owner.Parent)
            {
                if (owner is IObjectOrCollectionInitializerOperation)
                {
                    return owner.Parent ?? instance;
                }
            }
            return instance;
        }

        private static IOperation ConditionalReceiver(IOperation instance)
        {
            // A nested access may use the outer receiver in its Operation arm.
            for (IOperation child = instance; child.Parent is IOperation owner; child = owner)
            {
                if (owner is IConditionalAccessOperation access && access.WhenNotNull == child)
                {
                    return access.Operation;
                }
            }
            return null;
        }

        private static IOperation Receiver(IOperation operation)
        {
            while (operation != null)
            {
                switch (operation)
                {
                    // Boxing a value-type enumerator gives the copy its own iteration state.
                    case IConversionOperation conversion
                        when conversion.Conversion.IsIdentity || conversion.Conversion.IsReference:
                        operation = conversion.Operand;
                        break;
                    case IParenthesizedOperation parentheses:
                        operation = parentheses.Operand;
                        break;
                    case IConditionalAccessInstanceOperation:
                        operation = ConditionalReceiver(operation);
                        break;
                    default:
                        return operation;
                }
            }
            return null;
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterOperationAction(OnInvocation, OperationKind.Invocation);
        }
    }
}
