// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Diagnostics;
    using Microsoft.CodeAnalysis.Operations;

    /// <summary>
    /// Reports a read of a <c>TryXxx</c> <c>out</c> variable that was bound by a call whose
    /// <c>bool</c> result nobody looked at.
    /// </summary>
    /// <remarks>
    /// The signal is the READ, not the discard. <c>_ = set.TryAdd(x, out Thing unused);</c> is a
    /// legitimate fire-and-forget, and matching the discard alone would report every one of those
    /// in the tree and make the rule unusable (#629).
    /// <para>
    /// Precision limitation: the pairing of a read to the binding that reaches it is done by SOURCE
    /// POSITION within one operation block, not by a control-flow graph. A read is reported only
    /// when the nearest binding of that symbol at or before it in source order is an untested
    /// <c>TryXxx</c> call, so an intervening ordinary assignment or a tested rebinding silences it.
    /// The approximation is sound for straight-line code and deliberately conservative elsewhere: a
    /// read inside a loop that PRECEDES the untested call in source order reaches that call on the
    /// second iteration, and is not reported. Reporting it would need a CFG, and the shape the
    /// issue is about -- call, then read, in order -- does not need one.
    /// </para>
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class UntestedTryOutAnalyzer : DiagnosticAnalyzer
    {
        internal const string StricterOptionName = "unity_helpers_wuh008_stricter";

        private const string TryPrefix = "Try";

        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(UnityHelpersDiagnostics.UntestedTryOutValueIsRead);

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        private static bool IsStricterEnabled(AnalyzerOptions options, SyntaxTree tree)
        {
            if (options == null)
            {
                return false;
            }

            AnalyzerConfigOptions treeOptions = options.AnalyzerConfigOptionsProvider.GetOptions(
                tree
            );
            if (
                treeOptions.TryGetValue(StricterOptionName, out string treeValue)
                && bool.TryParse(treeValue, out bool treeEnabled)
            )
            {
                return treeEnabled;
            }

            return options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(
                    StricterOptionName,
                    out string value
                )
                && bool.TryParse(value, out bool enabled)
                && enabled;
        }

        private static void OnOperationBlockStart(OperationBlockStartAnalysisContext context)
        {
            SyntaxTree tree =
                context.OperationBlocks.Length == 0
                    ? null
                    : context.OperationBlocks[0].Syntax.SyntaxTree;
            BlockState state = new BlockState(IsStricterEnabled(context.Options, tree));
            context.RegisterOperationAction(state.OnInvocation, OperationKind.Invocation);
            context.RegisterOperationAction(
                state.OnSimpleAssignment,
                OperationKind.SimpleAssignment
            );
            context.RegisterOperationAction(
                state.OnVariableDeclarator,
                OperationKind.VariableDeclarator
            );
            context.RegisterOperationAction(
                state.OnReference,
                OperationKind.LocalReference,
                OperationKind.ParameterReference,
                OperationKind.FieldReference
            );
            context.RegisterOperationBlockEndAction(state.Flush);
        }

        /// <summary>
        /// The <c>TryXxx</c> contract itself, with no type allow-list: a <c>bool</c> return, a
        /// <c>Try</c> name and an <c>out</c> to fill covers the BCL, this package and a consumer's
        /// own API alike.
        /// </summary>
        private static bool IsTryWithOutParameter(IMethodSymbol method)
        {
            if (method == null || method.ReturnType == null)
            {
                return false;
            }

            if (method.ReturnType.SpecialType != SpecialType.System_Boolean)
            {
                return false;
            }

            if (!method.Name.StartsWith(TryPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            foreach (IParameterSymbol parameter in method.Parameters)
            {
                if (parameter.RefKind == RefKind.Out)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ResultIsDiscarded(IInvocationOperation invocation)
        {
            IOperation current = invocation;
            IOperation parent = current.Parent;
            while (parent is IConversionOperation)
            {
                current = parent;
                parent = current.Parent;
            }

            if (parent is IExpressionStatementOperation)
            {
                return true;
            }

            return parent is ISimpleAssignmentOperation assignment
                && assignment.Target is IDiscardOperation
                && assignment.Value == current;
        }

        /// <summary>
        /// The local, parameter or field <paramref name="operation"/> names, when that symbol
        /// identifies one storage slot on its own.
        /// </summary>
        /// <remarks>
        /// A field qualifies only when it is static or reached through <c>this</c>. The field SYMBOL
        /// is shared by every instance, so tracking <c>a.Field</c> and <c>b.Field</c> under it pairs
        /// a binding on one object with a read of another -- <c>TryFill(out a.Field); return
        /// b.Field;</c> reported a value nothing had touched.
        /// </remarks>
        private static bool TryGetTrackedSymbol(IOperation operation, out ISymbol symbol)
        {
            symbol = null;
            IOperation current = operation;
            while (current is IConversionOperation conversion)
            {
                current = conversion.Operand;
            }

            if (current is IDeclarationExpressionOperation declaration)
            {
                current = declaration.Expression;
            }

            if (current is ILocalReferenceOperation local)
            {
                symbol = local.Local;
            }
            else if (current is IParameterReferenceOperation parameter)
            {
                symbol = parameter.Parameter;
            }
            else if (current is IFieldReferenceOperation field)
            {
                if (field.Instance != null && !(field.Instance is IInstanceReferenceOperation))
                {
                    return false;
                }

                symbol = field.Field;
            }

            return symbol != null;
        }

        /// <summary>
        /// Whether <paramref name="reference"/> is being written rather than read.
        /// </summary>
        /// <remarks>
        /// A <c>ref</c> argument counts as a write here even though the callee may also read it,
        /// because <see cref="BlockState.OnInvocation"/> has already recorded that same position as
        /// a BINDING. Counting it as a read too would double-count one token and land the
        /// diagnostic on the rebinding call instead of on the use that consumes the value.
        /// </remarks>
        private static bool IsWriteTarget(IOperation reference)
        {
            IOperation current = reference;
            IOperation parent = current.Parent;

            // An out-variable declaration adds a declaration-expression wrapper around the reference.
            if (parent is IDeclarationExpressionOperation)
            {
                current = parent;
                parent = current.Parent;
            }

            if (parent is ISimpleAssignmentOperation assignment && assignment.Target == current)
            {
                return true;
            }

            return parent is IArgumentOperation argument
                && argument.Parameter != null
                && (
                    argument.Parameter.RefKind == RefKind.Out
                    || argument.Parameter.RefKind == RefKind.Ref
                );
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterOperationBlockStartAction(OnOperationBlockStart);
        }

        /// <summary>
        /// A write to a tracked symbol, recorded at the source position by which it has happened.
        /// </summary>
        private sealed class Binding
        {
            /// <summary>The local, parameter or field this write binds.</summary>
            public ISymbol Symbol { get; }

            /// <summary>End of the syntax that performs the write.</summary>
            public int WrittenAt { get; }

            /// <summary>
            /// The called method's name when this binding came from an untested <c>TryXxx</c>, and
            /// <c>null</c> for every other kind of write.
            /// </summary>
            public string UntestedTryMethodName { get; }

            /// <summary>
            /// One mistake is one warning: the first read this binding reaches sets this, so the
            /// remaining reads of the same value stay quiet.
            /// </summary>
            public bool Reported { get; set; }

            /// <summary>The call site, when this binding came from an untested <c>TryXxx</c>.</summary>
            public Location Location { get; }

            /// <summary>Whether this write runs on every path that reaches it.</summary>
            public bool Definite { get; }

            public Binding(
                ISymbol symbol,
                int writtenAt,
                string untestedTryMethodName,
                Location location = null,
                bool definite = true
            )
            {
                Symbol = symbol;
                WrittenAt = writtenAt;
                UntestedTryMethodName = untestedTryMethodName;
                Location = location;
                Definite = definite;
            }
        }

        /// <summary>
        /// A read of a tracked symbol, and the location the diagnostic is reported at.
        /// </summary>
        private sealed class ReadSite
        {
            /// <summary>The local, parameter or field being read.</summary>
            public ISymbol Symbol { get; }

            /// <summary>Start of the syntax that performs the read.</summary>
            public int ReadAt { get; }

            /// <summary>Where the diagnostic is reported.</summary>
            public Location Location { get; }

            public ReadSite(ISymbol symbol, int readAt, Location location)
            {
                Symbol = symbol;
                ReadAt = readAt;
                Location = location;
            }
        }

        /// <summary>
        /// Everything one operation block contributes, collected as the block is walked and
        /// resolved once at its end.
        /// </summary>
        private sealed class BlockState
        {
            private readonly object _gate = new object();
            private readonly bool _stricter;
            private readonly List<Binding> _bindings = new List<Binding>();
            private readonly List<ReadSite> _reads = new List<ReadSite>();
            private readonly List<ReadSite> _refUses = new List<ReadSite>();

            internal BlockState(bool stricter)
            {
                _stricter = stricter;
            }

            private static IEnumerable<IOperation> Descendants(IOperation operation)
            {
                if (operation == null)
                {
                    yield break;
                }

                Stack<IOperation> pending = new Stack<IOperation>();
                pending.Push(operation);
                while (pending.Count != 0)
                {
                    IOperation current = pending.Pop();
                    yield return current;
                    foreach (IOperation child in current.Children)
                    {
                        pending.Push(child);
                    }
                }
            }

            private static bool IsDeclaredInside(ISymbol symbol, IOperation nestedFunction)
            {
                foreach (SyntaxReference reference in symbol.DeclaringSyntaxReferences)
                {
                    if (nestedFunction.Syntax.Span.Contains(reference.Span))
                    {
                        return true;
                    }
                }

                return false;
            }

            private static bool CanReachLaterIteration(ReadSite read, Binding binding)
            {
                if (
                    read.Location.SourceTree == null
                    || binding.Location == null
                    || binding.Location.SourceTree != read.Location.SourceTree
                )
                {
                    return false;
                }

                SyntaxNode node = read
                    .Location.SourceTree.GetRoot()
                    .FindNode(read.Location.SourceSpan);
                for (SyntaxNode current = node; current != null; current = current.Parent)
                {
                    if (
                        current is ForStatementSyntax
                        || current is WhileStatementSyntax
                        || current is CommonForEachStatementSyntax
                        || current is DoStatementSyntax
                    )
                    {
                        if (current.Span.Contains(binding.Location.SourceSpan))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            private static bool IsDefinite(IOperation operation)
            {
                for (
                    IOperation current = operation.Parent;
                    current != null;
                    current = current.Parent
                )
                {
                    if (
                        current is IConditionalOperation
                        || current is ILoopOperation
                        || current is ITryOperation
                        || current is ICoalesceOperation
                        || current is IConditionalAccessOperation
                        || current is ISwitchOperation
                        || current is ICatchClauseOperation
                        || current is IAnonymousFunctionOperation
                        || current is ILocalFunctionOperation
                        || current is IBinaryOperation binary
                            && (
                                binary.OperatorKind == BinaryOperatorKind.ConditionalAnd
                                || binary.OperatorKind == BinaryOperatorKind.ConditionalOr
                            )
                    )
                    {
                        return false;
                    }
                }

                return true;
            }

            public void OnInvocation(OperationAnalysisContext context)
            {
                IInvocationOperation invocation = (IInvocationOperation)context.Operation;
                IMethodSymbol target = invocation.TargetMethod;
                bool untested = IsTryWithOutParameter(target) && ResultIsDiscarded(invocation);
                int writtenAt = invocation.Syntax.Span.End;

                foreach (IArgumentOperation argument in invocation.Arguments)
                {
                    RefKind refKind =
                        argument.Parameter == null ? RefKind.None : argument.Parameter.RefKind;
                    if (refKind != RefKind.Out && refKind != RefKind.Ref)
                    {
                        continue;
                    }

                    if (!TryGetTrackedSymbol(argument.Value, out ISymbol symbol))
                    {
                        continue;
                    }

                    string methodName = untested && refKind == RefKind.Out ? target.Name : null;
                    Add(
                        new Binding(
                            symbol,
                            writtenAt,
                            methodName,
                            methodName == null ? null : invocation.Syntax.GetLocation(),
                            definite: IsDefinite(invocation)
                        )
                    );
                    if (refKind == RefKind.Ref)
                    {
                        AddRefUse(
                            new ReadSite(
                                symbol,
                                argument.Syntax.Span.Start,
                                argument.Syntax.GetLocation()
                            )
                        );
                    }
                }
            }

            public void OnSimpleAssignment(OperationAnalysisContext context)
            {
                ISimpleAssignmentOperation assignment = (ISimpleAssignmentOperation)
                    context.Operation;
                if (TryGetTrackedSymbol(assignment.Target, out ISymbol symbol))
                {
                    Add(
                        new Binding(
                            symbol,
                            assignment.Syntax.Span.End,
                            null,
                            definite: IsDefinite(assignment)
                        )
                    );
                }
            }

            public void OnVariableDeclarator(OperationAnalysisContext context)
            {
                IVariableDeclaratorOperation declarator = (IVariableDeclaratorOperation)
                    context.Operation;
                if (declarator.Initializer == null || declarator.Symbol == null)
                {
                    return;
                }

                Add(
                    new Binding(
                        declarator.Symbol,
                        declarator.Syntax.Span.End,
                        null,
                        definite: IsDefinite(declarator)
                    )
                );
            }

            public void OnReference(OperationAnalysisContext context)
            {
                IOperation reference = context.Operation;
                if (reference is ILocalReferenceOperation local && local.IsDeclaration)
                {
                    return;
                }

                if (!TryGetTrackedSymbol(reference, out ISymbol symbol))
                {
                    return;
                }

                if (IsWriteTarget(reference))
                {
                    return;
                }

                lock (_gate)
                {
                    _reads.Add(
                        new ReadSite(
                            symbol,
                            reference.Syntax.Span.Start,
                            reference.Syntax.GetLocation()
                        )
                    );
                }
            }

            public void Flush(OperationBlockAnalysisContext context)
            {
                List<Binding> written;
                List<ReadSite> ordered;
                List<ReadSite> refUses;
                lock (_gate)
                {
                    written = new List<Binding>(_bindings);
                    ordered = new List<ReadSite>(_reads);
                    refUses = new List<ReadSite>(_refUses);
                }

                bool anyUntested = false;
                foreach (Binding binding in written)
                {
                    if (binding.UntestedTryMethodName != null)
                    {
                        anyUntested = true;
                        break;
                    }
                }

                if (!anyUntested || (!_stricter && ordered.Count == 0))
                {
                    return;
                }

                Dictionary<ISymbol, List<Binding>> bySymbol = new Dictionary<
                    ISymbol,
                    List<Binding>
                >(SymbolEqualityComparer.Default);
                foreach (Binding binding in written)
                {
                    if (!bySymbol.TryGetValue(binding.Symbol, out List<Binding> forSymbol))
                    {
                        forSymbol = new List<Binding>();
                        bySymbol.Add(binding.Symbol, forSymbol);
                    }

                    forSymbol.Add(binding);
                }

                foreach (List<Binding> forSymbol in bySymbol.Values)
                {
                    forSymbol.Sort((left, right) => left.WrittenAt.CompareTo(right.WrittenAt));
                }

                ordered.Sort((left, right) => left.ReadAt.CompareTo(right.ReadAt));

                if (_stricter)
                {
                    HashSet<ISymbol> captured = new HashSet<ISymbol>(
                        SymbolEqualityComparer.Default
                    );
                    foreach (IOperation block in context.OperationBlocks)
                    {
                        foreach (IOperation operation in Descendants(block))
                        {
                            if (
                                !(operation is IAnonymousFunctionOperation)
                                && !(operation is ILocalFunctionOperation)
                            )
                            {
                                continue;
                            }

                            foreach (IOperation nested in Descendants(operation))
                            {
                                if (
                                    nested is ILocalReferenceOperation local
                                    && !IsDeclaredInside(local.Local, operation)
                                )
                                {
                                    captured.Add(local.Local);
                                }
                            }
                        }
                    }

                    foreach (Binding binding in written)
                    {
                        if (
                            binding.UntestedTryMethodName == null
                            || binding.Reported
                            || binding.Location == null
                            || !(binding.Symbol is ILocalSymbol)
                            || captured.Contains(binding.Symbol)
                        )
                        {
                            continue;
                        }

                        if (!bySymbol.TryGetValue(binding.Symbol, out List<Binding> forSymbol))
                        {
                            continue;
                        }

                        int bindingIndex = forSymbol.IndexOf(binding);
                        int nextWrite = int.MaxValue;
                        for (int index = bindingIndex + 1; index < forSymbol.Count; ++index)
                        {
                            if (forSymbol[index].Definite)
                            {
                                nextWrite = forSymbol[index].WrittenAt;
                                break;
                            }
                        }
                        bool used = false;
                        foreach (ReadSite read in ordered)
                        {
                            if (!SymbolEqualityComparer.Default.Equals(read.Symbol, binding.Symbol))
                            {
                                continue;
                            }

                            if (binding.WrittenAt <= read.ReadAt && read.ReadAt < nextWrite)
                            {
                                used = true;
                                break;
                            }

                            if (
                                read.ReadAt < binding.WrittenAt
                                && CanReachLaterIteration(read, binding)
                            )
                            {
                                used = true;
                                break;
                            }
                        }

                        if (!used)
                        {
                            foreach (ReadSite use in refUses)
                            {
                                if (
                                    !SymbolEqualityComparer.Default.Equals(
                                        use.Symbol,
                                        binding.Symbol
                                    )
                                )
                                {
                                    continue;
                                }

                                if (binding.WrittenAt <= use.ReadAt && use.ReadAt < nextWrite)
                                {
                                    used = true;
                                    break;
                                }

                                if (
                                    use.ReadAt < binding.WrittenAt
                                    && CanReachLaterIteration(use, binding)
                                )
                                {
                                    used = true;
                                    break;
                                }
                            }
                        }

                        if (used)
                        {
                            continue;
                        }

                        binding.Reported = true;
                        context.ReportDiagnostic(
                            Diagnostic.Create(
                                UnityHelpersDiagnostics.UntestedTryOutValueIsRead,
                                binding.Location,
                                binding.UntestedTryMethodName,
                                binding.Symbol.Name
                            )
                        );
                    }
                }

                foreach (ReadSite read in ordered)
                {
                    if (!bySymbol.TryGetValue(read.Symbol, out List<Binding> forSymbol))
                    {
                        continue;
                    }

                    Binding nearest = null;
                    foreach (Binding binding in forSymbol)
                    {
                        if (binding.WrittenAt <= read.ReadAt)
                        {
                            nearest = binding;
                            continue;
                        }

                        break;
                    }

                    if (
                        nearest == null
                        || nearest.UntestedTryMethodName == null
                        || nearest.Reported
                    )
                    {
                        continue;
                    }

                    nearest.Reported = true;
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            UnityHelpersDiagnostics.UntestedTryOutValueIsRead,
                            read.Location,
                            nearest.UntestedTryMethodName,
                            read.Symbol.Name
                        )
                    );
                }
            }

            private void AddRefUse(ReadSite use)
            {
                lock (_gate)
                {
                    _refUses.Add(use);
                }
            }

            private void Add(Binding binding)
            {
                lock (_gate)
                {
                    _bindings.Add(binding);
                }
            }
        }
    }
}
