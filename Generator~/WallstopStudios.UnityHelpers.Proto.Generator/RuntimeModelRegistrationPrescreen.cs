// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator
{
    using System;
    using System.Collections.Generic;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;

    internal static class RuntimeModelRegistrationPrescreen
    {
        private const string ProtoBufIdentifier = "ProtoBuf";
        private const string RuntimeTypeModelIdentifier = "RuntimeTypeModel";
        private const string MetaTypeIdentifier = "MetaType";
        private const string VarIdentifier = "var";
        private const string DeconstructMethodName = "Deconstruct";
        private const string AccessorValueIdentifier = "value";

        private static readonly HashSet<string> NonProtobufTypeNames = new HashSet<string>(
            StringComparer.Ordinal
        )
        {
            "ArrayList",
            "Collection",
            "ConcurrentBag",
            "ConcurrentDictionary",
            "Dictionary",
            "HashSet",
            "Hashtable",
            "ICollection",
            "IDictionary",
            "IList",
            "IReadOnlyCollection",
            "IReadOnlyDictionary",
            "IReadOnlyList",
            "ISet",
            "LinkedList",
            "List",
            "NameValueCollection",
            "ObservableCollection",
            "ReadOnlyCollection",
            "ReadOnlyObservableCollection",
            "SortedDictionary",
            "SortedList",
            "SortedSet",
        };

        internal static HashSet<SyntaxTree> SelectTrees(
            Compilation compilation,
            List<InvocationExpressionSyntax> registrations
        )
        {
            HashSet<SyntaxTree> selected = new HashSet<SyntaxTree>();
            if (compilation == null || registrations == null || registrations.Count == 0)
            {
                return selected;
            }

            PrescreenState state = BuildState(compilation);
            if (state.GlobalStaticImport)
            {
                foreach (InvocationExpressionSyntax registration in registrations)
                {
                    selected.Add(registration.SyntaxTree);
                }

                return selected;
            }

            foreach (InvocationExpressionSyntax registration in registrations)
            {
                SyntaxTree tree = registration.SyntaxTree;
                if (selected.Contains(tree))
                {
                    continue;
                }

                if (
                    state.StaticImportTrees.Contains(tree)
                    || IsPotentialRegistration(registration, state)
                )
                {
                    selected.Add(tree);
                }
            }

            return selected;
        }

        private static PrescreenState BuildState(Compilation compilation)
        {
            PrescreenState state = new PrescreenState();
            List<AliasInfo> aliases = new List<AliasInfo>();
            List<StaticImportInfo> staticImports = new List<StaticImportInfo>();
            List<SeedDeclaration> seedDeclarations = new List<SeedDeclaration>();
            List<TypeDeclarationSyntax> typeDeclarations = new List<TypeDeclarationSyntax>();

            foreach (SyntaxTree tree in compilation.SyntaxTrees)
            {
                if (tree == null)
                {
                    continue;
                }

                SyntaxNode root = tree.GetRoot();
                foreach (SyntaxNode node in root.DescendantNodes())
                {
                    if (node is UsingDirectiveSyntax usingDirective)
                    {
                        CollectUsingDirective(usingDirective, tree, aliases, staticImports);
                    }
                    else if (node is VariableDeclarationSyntax variableDeclaration)
                    {
                        CollectVariableDeclaration(variableDeclaration, tree, state.Declarations);
                    }
                    else if (node is ParameterSyntax parameter)
                    {
                        CollectParameter(parameter, tree, state.Declarations);
                    }
                    else if (node is AccessorDeclarationSyntax accessor)
                    {
                        CollectAccessorParameter(accessor, tree, state.Declarations);
                    }
                    else if (node is PropertyDeclarationSyntax property)
                    {
                        CollectProperty(property, tree, state.Declarations);
                    }
                    else if (node is FromClauseSyntax fromClause)
                    {
                        CollectQueryVariable(
                            fromClause.Identifier.ValueText,
                            fromClause.Type,
                            fromClause.Expression,
                            false,
                            fromClause,
                            fromClause.Span.End,
                            -1,
                            tree,
                            state.Declarations
                        );
                    }
                    else if (node is LetClauseSyntax letClause)
                    {
                        CollectQueryVariable(
                            letClause.Identifier.ValueText,
                            null,
                            letClause.Expression,
                            true,
                            letClause,
                            letClause.Span.End,
                            -1,
                            tree,
                            state.Declarations
                        );
                    }
                    else if (node is JoinClauseSyntax joinClause)
                    {
                        CollectQueryVariable(
                            joinClause.Identifier.ValueText,
                            joinClause.Type,
                            joinClause.InExpression,
                            false,
                            joinClause,
                            joinClause.RightExpression.SpanStart,
                            joinClause.Into == null ? -1 : joinClause.Into.SpanStart,
                            tree,
                            state.Declarations
                        );
                        if (joinClause.Into != null)
                        {
                            CollectQueryVariable(
                                joinClause.Into.Identifier.ValueText,
                                null,
                                null,
                                false,
                                joinClause,
                                joinClause.Into.Identifier.Span.End,
                                -1,
                                tree,
                                state.Declarations
                            );
                        }
                    }
                    else if (node is QueryContinuationSyntax continuation)
                    {
                        CollectQueryVariable(
                            continuation.Identifier.ValueText,
                            null,
                            null,
                            false,
                            continuation,
                            continuation.Identifier.Span.End,
                            -1,
                            tree,
                            state.Declarations
                        );
                    }
                    else if (node is MethodDeclarationSyntax method)
                    {
                        AddMethodSeeds(
                            seedDeclarations,
                            tree,
                            method.Identifier.ValueText,
                            method.ReturnType,
                            method.ParameterList,
                            true
                        );
                        if (
                            string.Equals(
                                method.Identifier.ValueText,
                                DeconstructMethodName,
                                StringComparison.Ordinal
                            )
                        )
                        {
                            AddDeclaringTypeSeeds(
                                seedDeclarations,
                                tree,
                                method,
                                method.ParameterList
                            );
                        }
                    }
                    else if (node is LocalFunctionStatementSyntax localFunction)
                    {
                        AddMethodSeeds(
                            seedDeclarations,
                            tree,
                            localFunction.Identifier.ValueText,
                            localFunction.ReturnType,
                            localFunction.ParameterList,
                            false
                        );
                    }
                    else if (node is DelegateDeclarationSyntax delegateDeclaration)
                    {
                        AddMethodSeeds(
                            seedDeclarations,
                            tree,
                            delegateDeclaration.Identifier.ValueText,
                            delegateDeclaration.ReturnType,
                            delegateDeclaration.ParameterList,
                            true
                        );
                    }
                    else if (node is ConstructorDeclarationSyntax constructor)
                    {
                        if (constructor.Parent is TypeDeclarationSyntax declaringType)
                        {
                            AddMethodSeeds(
                                seedDeclarations,
                                tree,
                                declaringType.Identifier.ValueText,
                                null,
                                constructor.ParameterList,
                                true
                            );
                        }
                    }
                    else if (node is TypeDeclarationSyntax typeDeclaration)
                    {
                        typeDeclarations.Add(typeDeclaration);
                    }
                    else if (node is ForEachStatementSyntax forEachStatement)
                    {
                        CollectForEach(forEachStatement, tree, state.Declarations);
                    }
                    else if (node is CatchDeclarationSyntax catchDeclaration)
                    {
                        CollectCatch(catchDeclaration, tree, state.Declarations);
                    }
                    else if (node is DeclarationExpressionSyntax declarationExpression)
                    {
                        CollectDeclarationExpression(
                            declarationExpression,
                            tree,
                            state.Declarations
                        );
                    }
                    else if (node is DeclarationPatternSyntax declarationPattern)
                    {
                        CollectDeclarationPattern(declarationPattern, tree, state.Declarations);
                    }
                    else if (node is VarPatternSyntax varPattern)
                    {
                        CollectVarPattern(varPattern, tree, state.Declarations);
                    }
                    else if (node is RecursivePatternSyntax recursivePattern)
                    {
                        CollectRecursivePattern(recursivePattern, tree, state.Declarations);
                    }
                }
            }

            state.Seeds.Add(ProtoBufIdentifier);
            state.Seeds.Add(RuntimeTypeModelIdentifier);
            state.Seeds.Add(MetaTypeIdentifier);

            bool propagationChanged = true;
            while (propagationChanged)
            {
                propagationChanged = false;
                if (ResolveAliasSeeds(aliases, state))
                {
                    propagationChanged = true;
                }

                if (ApplyStaticImports(staticImports, state))
                {
                    propagationChanged = true;
                }

                if (ResolveTypeBaseSeeds(typeDeclarations, state))
                {
                    propagationChanged = true;
                }

                if (ResolveSeedDeclarations(seedDeclarations, state))
                {
                    propagationChanged = true;
                }

                if (ResolveDeclarationSeeds(state))
                {
                    propagationChanged = true;
                }
            }

            foreach (DeclarationRecord declaration in state.Declarations)
            {
                declaration.DefinitelyNonProtobuf = IsDefinitelyNonProtobuf(
                    declaration.TypeNode,
                    declaration.Initializer,
                    declaration.InitializerIsDirect,
                    state,
                    declaration.Tree
                );
                if (declaration.Name.Length == 0)
                {
                    continue;
                }

                if (
                    !state.DeclarationsByTree.TryGetValue(
                        declaration.Tree,
                        out Dictionary<string, List<DeclarationRecord>> byName
                    )
                )
                {
                    byName = new Dictionary<string, List<DeclarationRecord>>(
                        StringComparer.Ordinal
                    );
                    state.DeclarationsByTree.Add(declaration.Tree, byName);
                }

                if (!byName.TryGetValue(declaration.Name, out List<DeclarationRecord> records))
                {
                    records = new List<DeclarationRecord>();
                    byName.Add(declaration.Name, records);
                }

                records.Add(declaration);
            }

            return state;
        }

        private static bool ResolveAliasSeeds(List<AliasInfo> aliases, PrescreenState state)
        {
            bool changed = false;
            bool progress = true;
            while (progress)
            {
                progress = false;
                foreach (AliasInfo alias in aliases)
                {
                    bool aliasIsSeed = state.Seeds.Contains(alias.Name);
                    if (!aliasIsSeed && ContainsAny(alias.Targets, state.Seeds))
                    {
                        state.Seeds.Add(alias.Name);
                        aliasIsSeed = true;
                        progress = true;
                        changed = true;
                    }

                    if (!aliasIsSeed)
                    {
                        continue;
                    }

                    foreach (string target in alias.Targets)
                    {
                        if (state.Seeds.Add(target))
                        {
                            progress = true;
                            changed = true;
                        }
                    }
                }
            }

            return changed;
        }

        private static bool ApplyStaticImports(
            List<StaticImportInfo> staticImports,
            PrescreenState state
        )
        {
            bool changed = false;
            foreach (StaticImportInfo staticImport in staticImports)
            {
                if (!ContainsAny(staticImport.Targets, state.Seeds))
                {
                    continue;
                }

                if (staticImport.IsGlobal)
                {
                    if (!state.GlobalStaticImport)
                    {
                        state.GlobalStaticImport = true;
                        changed = true;
                    }
                }
                else if (state.StaticImportTrees.Add(staticImport.Tree))
                {
                    changed = true;
                }
            }

            return changed;
        }

        private static bool ResolveTypeBaseSeeds(
            List<TypeDeclarationSyntax> typeDeclarations,
            PrescreenState state
        )
        {
            bool changed = false;
            bool progress = true;
            while (progress)
            {
                progress = false;
                foreach (TypeDeclarationSyntax typeDeclaration in typeDeclarations)
                {
                    if (
                        typeDeclaration.BaseList == null
                        || state.Seeds.Contains(typeDeclaration.Identifier.ValueText)
                        || !ContainsSeed(
                            typeDeclaration.BaseList,
                            state,
                            typeDeclaration.SyntaxTree
                        )
                    )
                    {
                        continue;
                    }

                    state.Seeds.Add(typeDeclaration.Identifier.ValueText);
                    progress = true;
                    changed = true;
                }
            }

            return changed;
        }

        private static bool ResolveSeedDeclarations(
            List<SeedDeclaration> seedDeclarations,
            PrescreenState state
        )
        {
            bool changed = false;
            bool progress = true;
            while (progress)
            {
                progress = false;
                foreach (SeedDeclaration seedDeclaration in seedDeclarations)
                {
                    if (seedDeclaration.TypeNode == null)
                    {
                        continue;
                    }

                    if (seedDeclaration.IsGlobal)
                    {
                        if (
                            ContainsSeed(seedDeclaration.TypeNode, state, seedDeclaration.Tree)
                            && state.Seeds.Add(seedDeclaration.Name)
                        )
                        {
                            progress = true;
                            changed = true;
                        }
                    }
                    else if (
                        ContainsSeed(seedDeclaration.TypeNode, state, seedDeclaration.Tree)
                        && AddTreeSeed(state, seedDeclaration.Tree, seedDeclaration.Name)
                    )
                    {
                        progress = true;
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private static bool ResolveDeclarationSeeds(PrescreenState state)
        {
            bool changed = false;
            bool progress = true;
            while (progress)
            {
                progress = false;
                foreach (DeclarationRecord declaration in state.Declarations)
                {
                    if (declaration.Name.Length == 0)
                    {
                        continue;
                    }

                    bool isSeed = false;
                    if (declaration.TypeNode != null)
                    {
                        isSeed = ContainsSeed(declaration.TypeNode, state, declaration.Tree);
                    }

                    if (
                        !isSeed
                        && declaration.Initializer != null
                        && (declaration.IsLocal || declaration.IsParameter)
                    )
                    {
                        isSeed = ContainsSeed(declaration.Initializer, state, declaration.Tree);
                    }

                    if (!isSeed)
                    {
                        continue;
                    }

                    if (declaration.IsMember)
                    {
                        if (state.Seeds.Add(declaration.Name))
                        {
                            progress = true;
                            changed = true;
                        }
                    }
                    else if (
                        (declaration.IsLocal || declaration.IsParameter)
                        && AddTreeSeed(state, declaration.Tree, declaration.Name)
                    )
                    {
                        progress = true;
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private static void CollectUsingDirective(
            UsingDirectiveSyntax usingDirective,
            SyntaxTree tree,
            List<AliasInfo> aliases,
            List<StaticImportInfo> staticImports
        )
        {
            if (usingDirective.Name == null)
            {
                return;
            }

            if (usingDirective.Alias != null && usingDirective.Alias.Name is NameSyntax aliasName)
            {
                string aliasIdentifier = GetRightmostIdentifier(aliasName);
                if (aliasIdentifier != null)
                {
                    aliases.Add(
                        new AliasInfo(aliasIdentifier, CollectIdentifierTokens(usingDirective.Name))
                    );
                }

                return;
            }

            if (usingDirective.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
            {
                bool isGlobal = usingDirective.GetFirstToken().IsKind(SyntaxKind.GlobalKeyword);
                staticImports.Add(
                    new StaticImportInfo(
                        tree,
                        isGlobal,
                        CollectIdentifierTokens(usingDirective.Name)
                    )
                );
            }
        }

        private static void CollectVariableDeclaration(
            VariableDeclarationSyntax variableDeclaration,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            bool isMember =
                variableDeclaration.Parent is FieldDeclarationSyntax
                || variableDeclaration.Parent is EventFieldDeclarationSyntax;
            SyntaxNode scope = isMember
                ? FindTypeScope(variableDeclaration)
                : FindVariableScope(variableDeclaration);
            int declarationEnd = isMember ? 0 : FindDeclarationEnd(variableDeclaration);
            foreach (VariableDeclaratorSyntax variable in variableDeclaration.Variables)
            {
                DeclarationRecord record = new DeclarationRecord
                {
                    Tree = tree,
                    Name = variable.Identifier.ValueText,
                    TypeNode = variableDeclaration.Type,
                    Initializer = variable.Initializer == null ? null : variable.Initializer.Value,
                    InitializerIsDirect = true,
                    Scope = scope,
                    DeclarationEnd = declarationEnd,
                    IsMember = isMember,
                    IsLocal = !isMember,
                };
                declarations.Add(record);
            }
        }

        private static void AddMethodSeeds(
            List<SeedDeclaration> seedDeclarations,
            SyntaxTree tree,
            string name,
            SyntaxNode returnType,
            ParameterListSyntax parameters,
            bool isGlobal
        )
        {
            seedDeclarations.Add(new SeedDeclaration(tree, name, returnType, isGlobal));
            foreach (ParameterSyntax parameter in parameters.Parameters)
            {
                if (parameter.Type != null)
                {
                    seedDeclarations.Add(new SeedDeclaration(tree, name, parameter.Type, isGlobal));
                }
            }
        }

        private static void CollectParameter(
            ParameterSyntax parameter,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            if (
                parameter.Parent is ParameterListSyntax parameterList
                && parameterList.Parent is DelegateDeclarationSyntax
            )
            {
                return;
            }

            declarations.Add(
                new DeclarationRecord
                {
                    Tree = tree,
                    Name = parameter.Identifier.ValueText,
                    TypeNode = parameter.Type,
                    Initializer =
                        parameter.Type == null ? FindImplicitParameterContext(parameter) : null,
                    Scope = FindParameterScope(parameter),
                    DeclarationEnd = 0,
                    IsParameter = true,
                }
            );
        }

        private static void CollectAccessorParameter(
            AccessorDeclarationSyntax accessor,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            if (
                !accessor.IsKind(SyntaxKind.SetAccessorDeclaration)
                && !accessor.IsKind(SyntaxKind.InitAccessorDeclaration)
            )
            {
                return;
            }

            SyntaxNode declaration = accessor.Parent == null ? null : accessor.Parent.Parent;
            SyntaxNode valueType = null;
            if (declaration is PropertyDeclarationSyntax property)
            {
                valueType = property.Type;
            }
            else if (declaration is IndexerDeclarationSyntax indexer)
            {
                valueType = indexer.Type;
            }

            if (valueType == null)
            {
                return;
            }

            declarations.Add(
                new DeclarationRecord
                {
                    Tree = tree,
                    Name = AccessorValueIdentifier,
                    TypeNode = valueType,
                    Scope = accessor,
                    DeclarationEnd = 0,
                    IsParameter = true,
                }
            );
        }

        private static void CollectQueryVariable(
            string name,
            SyntaxNode typeNode,
            SyntaxNode initializer,
            bool initializerIsDirect,
            SyntaxNode queryNode,
            int declarationEnd,
            int scopeEndLimit,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            if (name.Length == 0)
            {
                return;
            }

            SyntaxNode scope = FindQueryScope(queryNode, out int scopeStart, out int scopeEnd);
            if (0 <= scopeEndLimit && scopeEndLimit < scopeEnd)
            {
                scopeEnd = scopeEndLimit;
            }

            declarations.Add(
                new DeclarationRecord
                {
                    Tree = tree,
                    Name = name,
                    TypeNode = typeNode,
                    Initializer = initializer,
                    InitializerIsDirect = initializerIsDirect,
                    Scope = scope,
                    ScopeStart = scopeStart,
                    ScopeEnd = scopeEnd,
                    DeclarationEnd = declarationEnd,
                    IsLocal = true,
                }
            );
        }

        private static SyntaxNode FindQueryScope(
            SyntaxNode node,
            out int scopeStart,
            out int scopeEnd
        )
        {
            if (node is QueryContinuationSyntax continuationNode)
            {
                scopeStart = continuationNode.SpanStart;
                scopeEnd = QueryContinuationEnd(continuationNode);
                return continuationNode;
            }

            for (SyntaxNode current = node.Parent; current != null; current = current.Parent)
            {
                if (current is QueryContinuationSyntax continuation)
                {
                    scopeStart = continuation.SpanStart;
                    scopeEnd = QueryContinuationEnd(continuation);
                    return continuation;
                }

                if (current is QueryExpressionSyntax queryExpression)
                {
                    scopeStart = queryExpression.SpanStart;
                    QueryContinuationSyntax queryContinuation =
                        queryExpression.Body == null ? null : queryExpression.Body.Continuation;
                    scopeEnd =
                        queryContinuation == null
                            ? queryExpression.Span.End
                            : queryContinuation.SpanStart;
                    return queryExpression;
                }
            }

            scopeStart = node.SpanStart;
            scopeEnd = node.Span.End;
            return node;
        }

        private static int QueryContinuationEnd(QueryContinuationSyntax continuation)
        {
            QueryContinuationSyntax nested =
                continuation.Body == null ? null : continuation.Body.Continuation;
            return nested == null ? continuation.Span.End : nested.SpanStart;
        }

        private static SyntaxNode FindImplicitParameterContext(ParameterSyntax parameter)
        {
            SyntaxNode lambda = null;
            for (SyntaxNode current = parameter.Parent; current != null; current = current.Parent)
            {
                if (
                    current is SimpleLambdaExpressionSyntax
                    || current is ParenthesizedLambdaExpressionSyntax
                    || current is AnonymousMethodExpressionSyntax
                )
                {
                    lambda = current;
                    break;
                }
            }

            if (lambda == null)
            {
                return null;
            }

            for (SyntaxNode current = lambda.Parent; current != null; current = current.Parent)
            {
                if (current is StatementSyntax || current is MemberDeclarationSyntax)
                {
                    return current;
                }
            }

            return lambda.Parent;
        }

        private static void CollectProperty(
            PropertyDeclarationSyntax property,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            declarations.Add(
                new DeclarationRecord
                {
                    Tree = tree,
                    Name = property.Identifier.ValueText,
                    TypeNode = property.Type,
                    Initializer = property.Initializer == null ? null : property.Initializer.Value,
                    InitializerIsDirect = true,
                    Scope = FindTypeScope(property),
                    DeclarationEnd = 0,
                    IsMember = true,
                }
            );
        }

        private static void CollectForEach(
            ForEachStatementSyntax forEachStatement,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            declarations.Add(
                new DeclarationRecord
                {
                    Tree = tree,
                    Name = forEachStatement.Identifier.ValueText,
                    TypeNode = forEachStatement.Type,
                    Initializer = forEachStatement.Expression,
                    Scope = forEachStatement,
                    DeclarationEnd = forEachStatement.CloseParenToken.Span.End,
                    IsLocal = true,
                }
            );
        }

        private static void CollectCatch(
            CatchDeclarationSyntax catchDeclaration,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            if (catchDeclaration.Identifier.ValueText.Length == 0)
            {
                return;
            }

            declarations.Add(
                new DeclarationRecord
                {
                    Tree = tree,
                    Name = catchDeclaration.Identifier.ValueText,
                    TypeNode = catchDeclaration.Type,
                    Scope = catchDeclaration.Parent,
                    DeclarationEnd = catchDeclaration.Span.End,
                    IsLocal = true,
                }
            );
        }

        private static void CollectDeclarationExpression(
            DeclarationExpressionSyntax declarationExpression,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            List<string> names = new List<string>();
            CollectDesignationNames(declarationExpression.Designation, names);
            if (names.Count == 0)
            {
                return;
            }

            bool inferredType = IsVarType(declarationExpression.Type);
            SyntaxNode initializer = inferredType
                ? FindDeclarationExpressionContext(declarationExpression)
                : null;
            SyntaxNode scope = FindDeclarationExpressionScope(declarationExpression);
            int declarationEnd = declarationExpression.Span.End;
            bool initializerIsDirect =
                !(declarationExpression.Designation is ParenthesizedVariableDesignationSyntax)
                && !IsForEachVariableDeclaration(declarationExpression);
            foreach (string name in names)
            {
                declarations.Add(
                    new DeclarationRecord
                    {
                        Tree = tree,
                        Name = name,
                        TypeNode = declarationExpression.Type,
                        Initializer = initializer,
                        InitializerIsDirect = initializerIsDirect,
                        Scope = scope,
                        DeclarationEnd = declarationEnd,
                        IsLocal = true,
                    }
                );
            }
        }

        private static bool IsForEachVariableDeclaration(DeclarationExpressionSyntax declaration)
        {
            for (SyntaxNode current = declaration.Parent; current != null; current = current.Parent)
            {
                if (
                    current is ForEachVariableStatementSyntax forEachVariable
                    && forEachVariable.Variable.Span.Start <= declaration.SpanStart
                    && declaration.Span.End <= forEachVariable.Variable.Span.End
                )
                {
                    return true;
                }

                if (current is StatementSyntax || current is MemberDeclarationSyntax)
                {
                    return false;
                }
            }

            return false;
        }

        private static SyntaxNode FindDeclarationExpressionScope(
            DeclarationExpressionSyntax declaration
        )
        {
            for (SyntaxNode current = declaration.Parent; current != null; current = current.Parent)
            {
                if (
                    current is ForEachVariableStatementSyntax forEachVariable
                    && forEachVariable.Variable.Span.Start <= declaration.SpanStart
                    && declaration.Span.End <= forEachVariable.Variable.Span.End
                )
                {
                    return forEachVariable.Statement;
                }

                if (current is StatementSyntax || current is MemberDeclarationSyntax)
                {
                    break;
                }
            }

            return FindPatternScope(declaration);
        }

        private static void CollectDeclarationPattern(
            DeclarationPatternSyntax declarationPattern,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            CollectPatternDeclarations(
                declarationPattern.Designation,
                declarationPattern.Type,
                declarationPattern,
                tree,
                declarations
            );
        }

        private static void CollectVarPattern(
            VarPatternSyntax varPattern,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            CollectPatternDeclarations(
                varPattern.Designation,
                null,
                varPattern,
                tree,
                declarations
            );
        }

        private static void CollectRecursivePattern(
            RecursivePatternSyntax recursivePattern,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            CollectPatternDeclarations(
                recursivePattern.Designation,
                recursivePattern.Type,
                recursivePattern,
                tree,
                declarations
            );
        }

        private static void CollectPatternDeclarations(
            VariableDesignationSyntax designation,
            SyntaxNode typeNode,
            SyntaxNode pattern,
            SyntaxTree tree,
            List<DeclarationRecord> declarations
        )
        {
            List<string> names = new List<string>();
            CollectDesignationNames(designation, names);
            if (names.Count == 0)
            {
                return;
            }

            bool inferredType = typeNode == null || IsVarType(typeNode);
            SyntaxNode initializer = inferredType ? FindPatternContext(pattern) : null;
            SyntaxNode scope = FindPatternScope(pattern);
            int declarationEnd = pattern.Span.End;
            foreach (string name in names)
            {
                declarations.Add(
                    new DeclarationRecord
                    {
                        Tree = tree,
                        Name = name,
                        TypeNode = typeNode,
                        Initializer = initializer,
                        InitializerIsDirect = true,
                        Scope = scope,
                        DeclarationEnd = declarationEnd,
                        IsLocal = true,
                    }
                );
            }
        }

        private static void CollectDesignationNames(
            VariableDesignationSyntax designation,
            List<string> names
        )
        {
            if (designation == null)
            {
                return;
            }

            if (designation is SingleVariableDesignationSyntax single)
            {
                if (0 < single.Identifier.ValueText.Length)
                {
                    names.Add(single.Identifier.ValueText);
                }

                return;
            }

            if (designation is ParenthesizedVariableDesignationSyntax parenthesized)
            {
                foreach (VariableDesignationSyntax nested in parenthesized.Variables)
                {
                    CollectDesignationNames(nested, names);
                }
            }
        }

        private static void AddDeclaringTypeSeeds(
            List<SeedDeclaration> seedDeclarations,
            SyntaxTree tree,
            SyntaxNode member,
            ParameterListSyntax parameters
        )
        {
            TypeDeclarationSyntax declaringType = FindContainingType(member);
            if (declaringType == null)
            {
                return;
            }

            string typeName = declaringType.Identifier.ValueText;
            string extendedTypeName = null;
            foreach (ParameterSyntax parameter in parameters.Parameters)
            {
                if (IsExtensionReceiver(parameter) && parameter.Type != null)
                {
                    extendedTypeName = GetTypeSimpleName(parameter.Type);
                    break;
                }
            }

            foreach (ParameterSyntax parameter in parameters.Parameters)
            {
                if (parameter.Type == null)
                {
                    continue;
                }

                seedDeclarations.Add(new SeedDeclaration(tree, typeName, parameter.Type, true));
                if (extendedTypeName != null)
                {
                    seedDeclarations.Add(
                        new SeedDeclaration(tree, extendedTypeName, parameter.Type, true)
                    );
                }
            }
        }

        private static bool IsExtensionReceiver(ParameterSyntax parameter)
        {
            foreach (SyntaxToken modifier in parameter.Modifiers)
            {
                if (modifier.IsKind(SyntaxKind.ThisKeyword))
                {
                    return true;
                }
            }

            return false;
        }

        private static string GetTypeSimpleName(TypeSyntax type)
        {
            if (type is NullableTypeSyntax nullable)
            {
                return GetTypeSimpleName(nullable.ElementType);
            }

            if (type is ArrayTypeSyntax array)
            {
                return GetTypeSimpleName(array.ElementType);
            }

            if (type is NameSyntax name)
            {
                return GetRightmostIdentifier(name);
            }

            return null;
        }

        private static TypeDeclarationSyntax FindContainingType(SyntaxNode node)
        {
            for (SyntaxNode current = node.Parent; current != null; current = current.Parent)
            {
                if (current is TypeDeclarationSyntax typeDeclaration)
                {
                    return typeDeclaration;
                }
            }

            return null;
        }

        private static SyntaxNode FindVariableScope(VariableDeclarationSyntax declaration)
        {
            SyntaxNode parent = declaration.Parent;
            if (
                parent is ForStatementSyntax
                || parent is UsingStatementSyntax
                || parent is FixedStatementSyntax
            )
            {
                return parent;
            }

            if (parent is LocalDeclarationStatementSyntax localDeclaration)
            {
                return localDeclaration.Parent;
            }

            return parent;
        }

        private static int FindDeclarationEnd(VariableDeclarationSyntax declaration)
        {
            SyntaxNode parent = declaration.Parent;
            if (parent is LocalDeclarationStatementSyntax localDeclaration)
            {
                return localDeclaration.Span.End;
            }

            if (
                parent is ForStatementSyntax
                || parent is UsingStatementSyntax
                || parent is FixedStatementSyntax
            )
            {
                return declaration.Span.End;
            }

            return parent == null ? declaration.Span.End : parent.Span.End;
        }

        private static SyntaxNode FindTypeScope(SyntaxNode node)
        {
            for (SyntaxNode current = node.Parent; current != null; current = current.Parent)
            {
                if (current is TypeDeclarationSyntax)
                {
                    return current;
                }
            }

            return node.SyntaxTree == null ? null : node.SyntaxTree.GetRoot();
        }

        private static SyntaxNode FindParameterScope(ParameterSyntax parameter)
        {
            for (SyntaxNode current = parameter.Parent; current != null; current = current.Parent)
            {
                if (
                    current is MethodDeclarationSyntax
                    || current is ConstructorDeclarationSyntax
                    || current is LocalFunctionStatementSyntax
                    || current is AccessorDeclarationSyntax
                    || current is IndexerDeclarationSyntax
                    || current is OperatorDeclarationSyntax
                    || current is ConversionOperatorDeclarationSyntax
                    || current is SimpleLambdaExpressionSyntax
                    || current is ParenthesizedLambdaExpressionSyntax
                    || current is AnonymousMethodExpressionSyntax
                    || current is TypeDeclarationSyntax
                )
                {
                    return current;
                }
            }

            return parameter.SyntaxTree == null ? null : parameter.SyntaxTree.GetRoot();
        }

        private static SyntaxNode FindPatternScope(SyntaxNode node)
        {
            for (SyntaxNode current = node.Parent; current != null; current = current.Parent)
            {
                if (
                    current is BlockSyntax
                    || current is WhileStatementSyntax
                    || current is SwitchSectionSyntax
                    || current is SwitchExpressionArmSyntax
                    || current is SimpleLambdaExpressionSyntax
                    || current is ParenthesizedLambdaExpressionSyntax
                    || current is AnonymousMethodExpressionSyntax
                    || current is TypeDeclarationSyntax
                    || current is MemberDeclarationSyntax
                )
                {
                    return current;
                }
            }

            return node.SyntaxTree == null ? null : node.SyntaxTree.GetRoot();
        }

        private static SyntaxNode FindDeclarationExpressionContext(
            DeclarationExpressionSyntax declarationExpression
        )
        {
            for (
                SyntaxNode current = declarationExpression.Parent;
                current != null;
                current = current.Parent
            )
            {
                if (current is InvocationExpressionSyntax invocation)
                {
                    return invocation;
                }

                if (current is ObjectCreationExpressionSyntax creation)
                {
                    return creation;
                }

                if (current is ForEachVariableStatementSyntax forEachVariable)
                {
                    return forEachVariable.Expression;
                }

                if (current is ForEachStatementSyntax forEachStatement)
                {
                    return forEachStatement.Expression;
                }

                if (current is AssignmentExpressionSyntax assignment)
                {
                    return assignment.Left.Span.Contains(declarationExpression.Span)
                        ? assignment.Right
                        : assignment;
                }

                if (current is EqualsValueClauseSyntax equalsValue)
                {
                    return equalsValue.Value;
                }

                if (current is IsPatternExpressionSyntax isPattern)
                {
                    return isPattern.Expression;
                }

                if (current is SwitchStatementSyntax switchStatement)
                {
                    return switchStatement.Expression;
                }

                if (current is SwitchExpressionSyntax switchExpression)
                {
                    return switchExpression.GoverningExpression;
                }

                if (
                    current is UsingStatementSyntax usingStatement
                    && usingStatement.Expression != null
                )
                {
                    return usingStatement.Expression;
                }

                if (current is StatementSyntax || current is MemberDeclarationSyntax)
                {
                    break;
                }
            }

            return null;
        }

        private static SyntaxNode FindPatternContext(SyntaxNode pattern)
        {
            for (SyntaxNode current = pattern.Parent; current != null; current = current.Parent)
            {
                if (current is IsPatternExpressionSyntax isPattern)
                {
                    return isPattern.Expression;
                }

                if (current is SwitchExpressionArmSyntax arm)
                {
                    for (
                        SyntaxNode ancestor = arm.Parent;
                        ancestor != null;
                        ancestor = ancestor.Parent
                    )
                    {
                        if (ancestor is SwitchExpressionSyntax switchExpression)
                        {
                            return switchExpression.GoverningExpression;
                        }
                    }

                    return arm;
                }

                if (current is SwitchStatementSyntax switchStatement)
                {
                    return switchStatement.Expression;
                }

                if (current is StatementSyntax || current is MemberDeclarationSyntax)
                {
                    break;
                }
            }

            return null;
        }

        private static bool IsVarType(SyntaxNode typeNode)
        {
            return typeNode is IdentifierNameSyntax identifier
                && string.Equals(
                    identifier.Identifier.ValueText,
                    VarIdentifier,
                    StringComparison.Ordinal
                );
        }

        private static List<string> CollectIdentifierTokens(SyntaxNode node)
        {
            List<string> tokens = new List<string>();
            foreach (SyntaxToken token in node.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.IdentifierToken))
                {
                    tokens.Add(token.ValueText);
                }
            }

            return tokens;
        }

        private static bool ContainsAny(List<string> tokens, HashSet<string> seeds)
        {
            foreach (string token in tokens)
            {
                if (seeds.Contains(token))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsSeed(SyntaxNode node, PrescreenState state, SyntaxTree tree)
        {
            HashSet<string> treeSeeds = null;
            if (
                tree != null
                && state.TreeSeeds.TryGetValue(tree, out HashSet<string> foundTreeSeeds)
            )
            {
                treeSeeds = foundTreeSeeds;
            }

            foreach (SyntaxToken token in node.DescendantTokens())
            {
                if (!token.IsKind(SyntaxKind.IdentifierToken))
                {
                    continue;
                }

                string value = token.ValueText;
                if (state.Seeds.Contains(value))
                {
                    return true;
                }

                if (treeSeeds != null && treeSeeds.Contains(value))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool AddTreeSeed(PrescreenState state, SyntaxTree tree, string name)
        {
            if (tree == null || name.Length == 0)
            {
                return false;
            }

            if (!state.TreeSeeds.TryGetValue(tree, out HashSet<string> seeds))
            {
                seeds = new HashSet<string>(StringComparer.Ordinal);
                state.TreeSeeds.Add(tree, seeds);
            }

            return seeds.Add(name);
        }

        private static bool IsPotentialRegistration(
            InvocationExpressionSyntax invocation,
            PrescreenState state
        )
        {
            SyntaxTree tree = invocation.SyntaxTree;
            if (invocation.Expression is MemberAccessExpressionSyntax access)
            {
                ExpressionSyntax receiver = access.Expression;
                if (receiver is ThisExpressionSyntax || receiver is BaseExpressionSyntax)
                {
                    return true;
                }

                if (receiver is IdentifierNameSyntax identifier)
                {
                    string name = identifier.Identifier.ValueText;
                    if (ContainsName(state, tree, name))
                    {
                        return !IsShadowedByNonProtobufDeclaration(
                            invocation,
                            name,
                            state,
                            false,
                            FindContainingType(invocation)
                        );
                    }

                    return !IsConfidentlyNonProtobufReceiver(invocation, receiver, state);
                }

                if (
                    receiver is MemberAccessExpressionSyntax memberAccess
                    && IsThisOrBaseExpression(memberAccess.Expression)
                    && memberAccess.Name is IdentifierNameSyntax memberName
                )
                {
                    string name = memberName.Identifier.ValueText;
                    if (IsBaseExpression(memberAccess.Expression))
                    {
                        return true;
                    }

                    TypeDeclarationSyntax declaringType = FindContainingType(invocation);
                    if (ContainsName(state, tree, name))
                    {
                        return !IsShadowedByNonProtobufDeclaration(
                            invocation,
                            name,
                            state,
                            true,
                            declaringType
                        );
                    }

                    return !IsConfidentlyNonProtobufReceiver(invocation, receiver, state);
                }

                if (ContainsSeed(receiver, state, tree))
                {
                    return true;
                }

                return !IsConfidentlyNonProtobufReceiver(invocation, receiver, state);
            }

            if (invocation.Expression is MemberBindingExpressionSyntax)
            {
                ConditionalAccessExpressionSyntax conditional = FindConditionalAccess(invocation);
                if (conditional == null)
                {
                    return true;
                }

                if (ContainsSeed(conditional, state, tree))
                {
                    return true;
                }

                return !IsConfidentlyNonProtobufReceiver(invocation, conditional.Expression, state);
            }

            return true;
        }

        private static bool ContainsName(PrescreenState state, SyntaxTree tree, string name)
        {
            if (state.Seeds.Contains(name))
            {
                return true;
            }

            return tree != null
                && state.TreeSeeds.TryGetValue(tree, out HashSet<string> seeds)
                && seeds.Contains(name);
        }

        private static ConditionalAccessExpressionSyntax FindConditionalAccess(SyntaxNode node)
        {
            for (SyntaxNode current = node.Parent; current != null; current = current.Parent)
            {
                if (current is ConditionalAccessExpressionSyntax conditional)
                {
                    return conditional;
                }
            }

            return null;
        }

        private static bool IsThisOrBaseExpression(ExpressionSyntax expression)
        {
            ExpressionSyntax current = UnwrapParentheses(expression);
            return current is ThisExpressionSyntax || current is BaseExpressionSyntax;
        }

        private static bool IsBaseExpression(ExpressionSyntax expression)
        {
            return UnwrapParentheses(expression) is BaseExpressionSyntax;
        }

        private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expression)
        {
            ExpressionSyntax current = expression;
            while (current is ParenthesizedExpressionSyntax parenthesized)
            {
                current = parenthesized.Expression;
            }

            return current;
        }

        private static bool IsConfidentlyNonProtobufReceiver(
            InvocationExpressionSyntax invocation,
            ExpressionSyntax receiver,
            PrescreenState state
        )
        {
            ExpressionSyntax current = UnwrapParentheses(receiver);
            if (current is IdentifierNameSyntax identifier)
            {
                DeclarationRecord best = FindBestDeclaration(
                    invocation,
                    identifier.Identifier.ValueText,
                    state,
                    false,
                    FindContainingType(invocation)
                );
                return best != null && best.DefinitelyNonProtobuf;
            }

            if (
                current is MemberAccessExpressionSyntax memberAccess
                && IsThisOrBaseExpression(memberAccess.Expression)
                && memberAccess.Name is IdentifierNameSyntax memberName
            )
            {
                if (IsBaseExpression(memberAccess.Expression))
                {
                    return false;
                }

                DeclarationRecord best = FindBestDeclaration(
                    invocation,
                    memberName.Identifier.ValueText,
                    state,
                    true,
                    FindContainingType(invocation)
                );
                return best != null && best.DefinitelyNonProtobuf;
            }

            if (current is ObjectCreationExpressionSyntax creation)
            {
                return !ContainsSeed(creation.Type, state, invocation.SyntaxTree)
                    && IsWhitelistedType(creation.Type);
            }

            if (
                current is ArrayCreationExpressionSyntax
                || current is ImplicitArrayCreationExpressionSyntax
            )
            {
                return true;
            }

            return false;
        }

        private static bool IsShadowedByNonProtobufDeclaration(
            InvocationExpressionSyntax invocation,
            string name,
            PrescreenState state,
            bool membersOnly,
            TypeDeclarationSyntax memberOwner = null
        )
        {
            DeclarationRecord best = FindBestDeclaration(
                invocation,
                name,
                state,
                membersOnly,
                memberOwner
            );
            return best != null && best.DefinitelyNonProtobuf;
        }

        private static DeclarationRecord FindBestDeclaration(
            InvocationExpressionSyntax invocation,
            string name,
            PrescreenState state,
            bool membersOnly,
            TypeDeclarationSyntax memberOwner = null
        )
        {
            if (
                !state.DeclarationsByTree.TryGetValue(
                    invocation.SyntaxTree,
                    out Dictionary<string, List<DeclarationRecord>> byName
                ) || !byName.TryGetValue(name, out List<DeclarationRecord> records)
            )
            {
                return null;
            }

            DeclarationRecord best = null;
            bool bestLocal = false;
            int bestSpan = int.MaxValue;
            foreach (DeclarationRecord candidate in records)
            {
                if (membersOnly && !candidate.IsMember)
                {
                    continue;
                }

                if (
                    candidate.IsMember
                    && memberOwner != null
                    && !ReferenceEquals(candidate.Scope, memberOwner)
                )
                {
                    continue;
                }

                if (candidate.Scope == null)
                {
                    continue;
                }

                int candidateScopeStart =
                    0 <= candidate.ScopeStart ? candidate.ScopeStart : candidate.Scope.Span.Start;
                int candidateScopeEnd =
                    0 <= candidate.ScopeEnd ? candidate.ScopeEnd : candidate.Scope.Span.End;
                if (
                    invocation.SpanStart < candidateScopeStart
                    || candidateScopeEnd < invocation.Span.End
                )
                {
                    continue;
                }

                bool local = candidate.IsLocal || candidate.IsParameter;
                if (local && invocation.SpanStart < candidate.DeclarationEnd)
                {
                    continue;
                }

                if (best == null)
                {
                    best = candidate;
                    bestLocal = local;
                    bestSpan = candidateScopeEnd - candidateScopeStart;
                    continue;
                }

                if (local != bestLocal)
                {
                    if (local)
                    {
                        best = candidate;
                        bestLocal = true;
                        bestSpan = candidateScopeEnd - candidateScopeStart;
                    }

                    continue;
                }

                int span = candidateScopeEnd - candidateScopeStart;
                if (
                    span < bestSpan
                    || (span == bestSpan && best.DeclarationEnd < candidate.DeclarationEnd)
                )
                {
                    best = candidate;
                    bestSpan = span;
                }
            }

            return best;
        }

        private static bool IsDefinitelyNonProtobuf(
            SyntaxNode typeNode,
            SyntaxNode initializer,
            bool initializerIsDirect,
            PrescreenState state,
            SyntaxTree tree
        )
        {
            if (typeNode == null)
            {
                return false;
            }

            if (IsVarType(typeNode))
            {
                if (!initializerIsDirect)
                {
                    return false;
                }

                if (initializer is ObjectCreationExpressionSyntax creation)
                {
                    return !ContainsSeed(creation.Type, state, tree)
                        && IsWhitelistedType(creation.Type);
                }

                if (
                    initializer is ArrayCreationExpressionSyntax
                    || initializer is ImplicitArrayCreationExpressionSyntax
                )
                {
                    return true;
                }

                return false;
            }

            if (ContainsSeed(typeNode, state, tree))
            {
                return false;
            }

            if (typeNode is TypeSyntax typeSyntax)
            {
                return IsWhitelistedType(typeSyntax);
            }

            return false;
        }

        private static bool IsWhitelistedType(TypeSyntax typeSyntax)
        {
            if (typeSyntax is ArrayTypeSyntax || typeSyntax is PredefinedTypeSyntax)
            {
                return true;
            }

            if (typeSyntax is NullableTypeSyntax nullable)
            {
                return IsWhitelistedType(nullable.ElementType);
            }

            if (typeSyntax is NameSyntax name)
            {
                string simpleName = GetRightmostIdentifier(name);
                return simpleName != null && NonProtobufTypeNames.Contains(simpleName);
            }

            return false;
        }

        private static string GetRightmostIdentifier(NameSyntax name)
        {
            if (name is IdentifierNameSyntax identifier)
            {
                return identifier.Identifier.ValueText;
            }

            if (name is GenericNameSyntax generic)
            {
                return generic.Identifier.ValueText;
            }

            if (name is QualifiedNameSyntax qualified)
            {
                return GetRightmostIdentifier(qualified.Right);
            }

            if (name is AliasQualifiedNameSyntax aliasQualified)
            {
                return aliasQualified.Name.Identifier.ValueText;
            }

            return null;
        }

        private sealed class AliasInfo
        {
            internal string Name { get; }

            internal List<string> Targets { get; }

            internal AliasInfo(string name, List<string> targets)
            {
                Name = name;
                Targets = targets;
            }
        }

        private sealed class StaticImportInfo
        {
            internal SyntaxTree Tree { get; }

            internal bool IsGlobal { get; }

            internal List<string> Targets { get; }

            internal StaticImportInfo(SyntaxTree tree, bool isGlobal, List<string> targets)
            {
                Tree = tree;
                IsGlobal = isGlobal;
                Targets = targets;
            }
        }

        private sealed class SeedDeclaration
        {
            internal SyntaxTree Tree { get; }

            internal string Name { get; }

            internal SyntaxNode TypeNode { get; }

            internal bool IsGlobal { get; }

            internal SeedDeclaration(
                SyntaxTree tree,
                string name,
                SyntaxNode typeNode,
                bool isGlobal
            )
            {
                Tree = tree;
                Name = name;
                TypeNode = typeNode;
                IsGlobal = isGlobal;
            }
        }

        private sealed class DeclarationRecord
        {
            internal SyntaxTree Tree { get; set; }

            internal string Name { get; set; }

            internal SyntaxNode TypeNode { get; set; }

            internal SyntaxNode Initializer { get; set; }

            internal bool InitializerIsDirect { get; set; }

            internal SyntaxNode Scope { get; set; }

            internal int ScopeStart { get; set; } = -1;

            internal int ScopeEnd { get; set; } = -1;

            internal int DeclarationEnd { get; set; }

            internal bool IsMember { get; set; }

            internal bool IsLocal { get; set; }

            internal bool IsParameter { get; set; }

            internal bool DefinitelyNonProtobuf { get; set; }
        }

        private sealed class PrescreenState
        {
            internal HashSet<string> Seeds { get; } = new HashSet<string>(StringComparer.Ordinal);

            internal Dictionary<SyntaxTree, HashSet<string>> TreeSeeds { get; } =
                new Dictionary<SyntaxTree, HashSet<string>>();

            internal HashSet<SyntaxTree> StaticImportTrees { get; } = new HashSet<SyntaxTree>();

            internal bool GlobalStaticImport { get; set; }

            internal List<DeclarationRecord> Declarations { get; } = new List<DeclarationRecord>();

            internal Dictionary<
                SyntaxTree,
                Dictionary<string, List<DeclarationRecord>>
            > DeclarationsByTree { get; } =
                new Dictionary<SyntaxTree, Dictionary<string, List<DeclarationRecord>>>();
        }
    }
}
