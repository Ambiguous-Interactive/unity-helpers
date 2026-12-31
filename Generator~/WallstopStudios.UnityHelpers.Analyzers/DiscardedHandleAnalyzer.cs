// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System;
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.Diagnostics;
    using Microsoft.CodeAnalysis.Operations;

    /// <summary>Reports discarded handles, pool leases and iterators.</summary>
    /// <remarks>
    /// Any starter returning <c>UnityEngine.Coroutine</c> can lose the handle needed to stop it.
    /// For effects, the rule checks <c>ApplyEffect</c> by name because methods such as
    /// <c>EnsureHandle</c> also return <c>EffectHandle</c> without applying an effect.
    /// Only the two <c>WallstopGenericPool&lt;T&gt;.Get</c> overloads are checked for lost leases.
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class DiscardedHandleAnalyzer : DiagnosticAnalyzer
    {
        private const string CoroutineMetadataName = "UnityEngine.Coroutine";
        private const string EffectHandleMetadataName =
            "WallstopStudios.UnityHelpers.Tags.EffectHandle";
        private const string ApplyEffectMethodName = "ApplyEffect";
        private const string PoolMetadataName =
            "WallstopStudios.UnityHelpers.Utils.WallstopGenericPool`1";
        private const string LeaseMetadataName =
            "WallstopStudios.UnityHelpers.Utils.PooledResource`1";
        private const string GetMethodName = "Get";

        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(
                UnityHelpersDiagnostics.DiscardedEffectHandle,
                UnityHelpersDiagnostics.DiscardedCoroutineHandle,
                UnityHelpersDiagnostics.DiscardedPoolLease,
                UnityHelpersDiagnostics.DiscardedIterator
            );

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        /// <summary>Follows the result because a discard assignment can still yield a value.</summary>
        internal static bool IsDiscarded(IOperation operation)
        {
            while (operation.Parent is IOperation parent)
            {
                switch (parent)
                {
                    case IParenthesizedOperation:
                    case IConversionOperation conversion when !conversion.Conversion.IsUserDefined:
                    case IConditionalAccessOperation access when access.WhenNotNull == operation:
                    case ISimpleAssignmentOperation assignment
                        when assignment.Target is IDiscardOperation
                            && assignment.Value == operation:
                        operation = parent;
                        break;
                    default:
                        return parent is IExpressionStatementOperation
                            || parent is IIsPatternOperation { Pattern: IDiscardPatternOperation };
                }
            }

            return false;
        }

        private static void OnCompilationStart(CompilationStartAnalysisContext context)
        {
            Compilation compilation = context.Compilation;
            INamedTypeSymbol coroutine = compilation.GetTypeByMetadataName(CoroutineMetadataName);
            INamedTypeSymbol effectHandle = compilation.GetTypeByMetadataName(
                EffectHandleMetadataName
            );
            ImmutableHashSet<IMethodSymbol> rentals = FindPoolRentals(compilation);

            context.RegisterOperationAction(
                operationContext =>
                    OnInvocation(operationContext, coroutine, effectHandle, rentals),
                OperationKind.Invocation
            );
        }

        private static ImmutableHashSet<IMethodSymbol> FindPoolRentals(Compilation compilation)
        {
            ImmutableHashSet<IMethodSymbol>.Builder rentals =
                ImmutableHashSet.CreateBuilder<IMethodSymbol>(SymbolEqualityComparer.Default);
            AddPoolRentals(compilation.Assembly, rentals);
            // Compilation.GetTypeByMetadataName skips references visible only through extern aliases.
            foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                AddPoolRentals(assembly, rentals);
            }
            return rentals.ToImmutable();
        }

        private static void AddPoolRentals(
            IAssemblySymbol assembly,
            ImmutableHashSet<IMethodSymbol>.Builder rentals
        )
        {
            INamedTypeSymbol pool = assembly.GetTypeByMetadataName(PoolMetadataName);
            if (pool == null || pool.Arity != 1)
            {
                return;
            }

            INamedTypeSymbol lease = assembly.GetTypeByMetadataName(LeaseMetadataName);
            if (lease == null || lease.Arity != 1)
            {
                return;
            }

            ITypeParameterSymbol item = pool.TypeParameters[0];
            INamedTypeSymbol expectedReturn = lease.Construct(item);
            SymbolEqualityComparer comparer = SymbolEqualityComparer.Default;
            foreach (ISymbol member in pool.GetMembers(GetMethodName))
            {
                if (
                    member is IMethodSymbol method
                    && !method.IsStatic
                    && method.Arity == 0
                    && method.RefKind == RefKind.None
                    && comparer.Equals(method.ReturnType, expectedReturn)
                    && (
                        method.Parameters.Length == 0
                        || (
                            method.Parameters.Length == 1
                            && method.Parameters[0].RefKind == RefKind.Out
                            && comparer.Equals(method.Parameters[0].Type, item)
                        )
                    )
                )
                {
                    rentals.Add(method);
                }
            }
        }

        private static void OnInvocation(
            OperationAnalysisContext context,
            INamedTypeSymbol coroutine,
            INamedTypeSymbol effectHandle,
            ImmutableHashSet<IMethodSymbol> rentals
        )
        {
            IInvocationOperation invocation = (IInvocationOperation)context.Operation;
            IMethodSymbol target = invocation.TargetMethod;
            if (target == null || target.ReturnsVoid || !IsDiscarded(invocation))
            {
                return;
            }

            DiagnosticDescriptor rule;
            ITypeSymbol returnType = target.ReturnType;
            if (
                returnType.OriginalDefinition.SpecialType
                is SpecialType.System_Collections_IEnumerator
                    or SpecialType.System_Collections_Generic_IEnumerator_T
            )
            {
                rule = UnityHelpersDiagnostics.DiscardedIterator;
            }
            else if (
                coroutine != null
                && SymbolEqualityComparer.Default.Equals(returnType, coroutine)
            )
            {
                rule = UnityHelpersDiagnostics.DiscardedCoroutineHandle;
            }
            else if (
                effectHandle != null
                && string.Equals(target.Name, ApplyEffectMethodName, StringComparison.Ordinal)
            )
            {
                ITypeSymbol handle = UnwrapNullable(returnType);
                if (!SymbolEqualityComparer.Default.Equals(handle, effectHandle))
                {
                    return;
                }
                rule = UnityHelpersDiagnostics.DiscardedEffectHandle;
            }
            else if (
                string.Equals(target.Name, GetMethodName, StringComparison.Ordinal)
                && rentals.Contains(target.OriginalDefinition)
            )
            {
                rule = UnityHelpersDiagnostics.DiscardedPoolLease;
            }
            else
            {
                return;
            }

            Location location = invocation.Syntax.GetLocation();
            string name =
                rule == UnityHelpersDiagnostics.DiscardedIterator
                    ? target.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)
                    : target.Name;
            Diagnostic diagnostic = Diagnostic.Create(rule, location, name);
            context.ReportDiagnostic(diagnostic);
        }

        private static ITypeSymbol UnwrapNullable(ITypeSymbol type)
        {
            if (
                type is INamedTypeSymbol named
                && named.OriginalDefinition?.SpecialType == SpecialType.System_Nullable_T
                && named.TypeArguments.Length == 1
            )
            {
                return named.TypeArguments[0];
            }

            return type;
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
