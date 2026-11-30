// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Text;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Diagnostics;

    /// <summary>
    /// Reports a player-assembly <c>using</c> of a namespace whose types exist only while editor
    /// symbols are defined.
    /// </summary>
    /// <remarks>
    /// An editor compile defines <c>UNITY_EDITOR</c>, so a runtime file that imports an editor-only
    /// namespace compiles, tests pass and every pre-push gate stays green; only a player build
    /// removes the types and fails. Two sources of truth cover the two ways a namespace becomes
    /// editor-only:
    /// <para>
    /// The current assembly is reparsed with the configured editor-only symbols removed, and a type
    /// that disappears from that player view is editor-only. This covers the repository's own
    /// <c>#if UNITY_EDITOR</c> declarations, including <c>#if</c> expressions that combine editor
    /// symbols with anything else.
    /// </para>
    /// <para>
    /// A referenced assembly cannot reparse another project's sources, so its editor-only types
    /// carry <c>EditorOnlyTypeAttribute</c> in the editor build's metadata. A namespace counts as
    /// editor-only only when every direct type in it is accounted for; an unmarked type or a
    /// sub-namespace leaves it alone rather than risk a false positive.
    /// </para>
    /// <para>
    /// Assemblies that reference <c>UnityEditor</c> are editor assemblies and are not analyzed.
    /// <c>UnityEditor</c> itself is exempt because the engine's player reference assemblies declare
    /// it. A <c>using</c> that is not active in the player reparse is exempt as well, which is what
    /// makes an import inside <c>#if UNITY_EDITOR</c> correct.
    /// </para>
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class EditorOnlyNamespaceAnalyzer : DiagnosticAnalyzer
    {
        private const string UnityEditorNamespaceName = "UnityEditor";
        private const string UnityEditorAssemblyName = "UnityEditor";
        private const string EditorOnlyTypeAttributeName =
            "WallstopStudios.UnityHelpers.Core.Attributes.EditorOnlyTypeAttribute";
        private const string EditorOnlySymbolsOptionName = "unity_helpers_editor_only_symbols";

        private static readonly ImmutableHashSet<string> DefaultEditorOnlySymbols =
            ImmutableHashSet.Create(
                StringComparer.Ordinal,
                "UNITY_EDITOR",
                "UNITY_EDITOR_32",
                "UNITY_EDITOR_64",
                "UNITY_EDITOR_WIN",
                "UNITY_EDITOR_OSX",
                "UNITY_EDITOR_LINUX",
                "UNITY_EDITOR_VERSION"
            );

        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(UnityHelpersDiagnostics.EditorOnlyNamespaceImported);

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        private static void OnCompilationStart(CompilationStartAnalysisContext context)
        {
            if (ReferencesAssembly(context.Compilation, UnityEditorAssemblyName))
            {
                return;
            }

            PlayerView view = new PlayerView(
                context.Compilation,
                ReadEditorOnlySymbols(context.Options)
            );
            context.RegisterSyntaxNodeAction(
                syntaxContext => AnalyzeUsing(syntaxContext, view),
                SyntaxKind.UsingDirective
            );
        }

        private static void AnalyzeUsing(SyntaxNodeAnalysisContext context, PlayerView view)
        {
            UsingDirectiveSyntax directive = (UsingDirectiveSyntax)context.Node;
            string importedName;
            if (
                directive.Alias == null
                && !directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
            )
            {
                importedName = NormalizeName(directive.Name.ToString());
                if (importedName == null)
                {
                    return;
                }

                INamespaceSymbol imported = view.ResolveNamespace(importedName);
                if (imported == null || !view.IsEditorOnlyNamespace(imported))
                {
                    return;
                }
            }
            else
            {
                SymbolInfo symbolInfo = context.SemanticModel.GetSymbolInfo(
                    directive.Name,
                    context.CancellationToken
                );
                if (symbolInfo.Symbol is INamespaceSymbol importedNamespace)
                {
                    importedName = importedNamespace.ToDisplayString();
                    INamespaceSymbol merged = view.ResolveNamespace(importedName);
                    if (merged == null || !view.IsEditorOnlyNamespace(merged))
                    {
                        return;
                    }
                }
                else if (symbolInfo.Symbol is INamedTypeSymbol importedType)
                {
                    importedName = importedType.ToDisplayString();
                    if (!view.IsEditorOnlyType(importedType))
                    {
                        return;
                    }
                }
                else
                {
                    return;
                }
            }

            if (!view.IsPlayerActive(directive))
            {
                return;
            }

            context.ReportDiagnostic(
                Diagnostic.Create(
                    UnityHelpersDiagnostics.EditorOnlyNamespaceImported,
                    directive.GetLocation(),
                    importedName
                )
            );
        }

        private static bool ReferencesAssembly(Compilation compilation, string assemblyName)
        {
            foreach (AssemblyIdentity identity in compilation.ReferencedAssemblyNames)
            {
                if (string.Equals(identity.Name, assemblyName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static ImmutableHashSet<string> ReadEditorOnlySymbols(AnalyzerOptions options)
        {
            ImmutableHashSet<string>.Builder builder = ImmutableHashSet.CreateBuilder<string>(
                StringComparer.Ordinal
            );
            builder.UnionWith(DefaultEditorOnlySymbols);
            if (
                options != null
                && options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(
                    EditorOnlySymbolsOptionName,
                    out string configured
                )
                && !string.IsNullOrWhiteSpace(configured)
            )
            {
                foreach (
                    string symbol in configured.Split(
                        new[] { ',', ';', ' ' },
                        StringSplitOptions.RemoveEmptyEntries
                    )
                )
                {
                    builder.Add(symbol.Trim());
                }
            }

            return builder.ToImmutable();
        }

        private static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            string normalized = name.Trim();
            const string GlobalPrefix = "global::";
            return normalized.StartsWith(GlobalPrefix, StringComparison.Ordinal)
                ? normalized.Substring(GlobalPrefix.Length)
                : normalized;
        }

        private static string Combine(string prefix, string name)
        {
            return string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterCompilationStartAction(OnCompilationStart);
        }

        /// <summary>The player view of one reparse plus the clues a using directive needs.</summary>
        private sealed class PlayerView
        {
            private readonly Compilation _compilation;
            private readonly ImmutableHashSet<string> _editorOnlySymbols;
            private readonly ConcurrentDictionary<SyntaxTree, PlayerTreeInfo> _playerTrees = new();
            private readonly Func<SyntaxTree, PlayerTreeInfo> _parsePlayerTree;

            internal PlayerView(Compilation compilation, ImmutableHashSet<string> editorOnlySymbols)
            {
                _compilation = compilation;
                _editorOnlySymbols = editorOnlySymbols;
                _parsePlayerTree = ParsePlayerTree;
            }

            private static void CollectUsings(
                SyntaxList<UsingDirectiveSyntax> usings,
                PlayerTreeInfo info
            )
            {
                foreach (UsingDirectiveSyntax directive in usings)
                {
                    info.UsingStarts.Add(directive.SpanStart);
                }
            }

            private static void CollectMembers(
                SyntaxList<MemberDeclarationSyntax> members,
                string namespaceName,
                string typePrefix,
                PlayerTreeInfo info
            )
            {
                foreach (MemberDeclarationSyntax member in members)
                {
                    NamespaceDeclarationSyntax declaration = member as NamespaceDeclarationSyntax;
                    if (declaration != null)
                    {
                        string nestedNamespace = Combine(
                            namespaceName,
                            declaration.Name.ToString()
                        );
                        CollectUsings(declaration.Usings, info);
                        CollectMembers(declaration.Members, nestedNamespace, nestedNamespace, info);
                        continue;
                    }

                    BaseTypeDeclarationSyntax type = member as BaseTypeDeclarationSyntax;
                    if (type != null)
                    {
                        string fullType = Combine(typePrefix, type.Identifier.ValueText);
                        info.TypeFullNames.Add(fullType);
                        if (string.Equals(typePrefix, namespaceName, StringComparison.Ordinal))
                        {
                            info.AddDirectType(namespaceName, fullType);
                        }

                        TypeDeclarationSyntax withMembers = type as TypeDeclarationSyntax;
                        if (withMembers != null)
                        {
                            CollectMembers(withMembers.Members, namespaceName, fullType, info);
                        }

                        continue;
                    }

                    DelegateDeclarationSyntax delegated = member as DelegateDeclarationSyntax;
                    if (delegated != null)
                    {
                        info.TypeFullNames.Add(Combine(typePrefix, delegated.Identifier.ValueText));
                        if (string.Equals(typePrefix, namespaceName, StringComparison.Ordinal))
                        {
                            info.AddDirectType(
                                namespaceName,
                                Combine(typePrefix, delegated.Identifier.ValueText)
                            );
                        }
                    }
                }
            }

            private static bool HasEditorOnlyMarker(INamedTypeSymbol type)
            {
                foreach (AttributeData attribute in type.GetAttributes())
                {
                    if (
                        attribute.AttributeClass != null
                        && string.Equals(
                            attribute.AttributeClass.ToDisplayString(),
                            EditorOnlyTypeAttributeName,
                            StringComparison.Ordinal
                        )
                    )
                    {
                        return true;
                    }
                }

                return false;
            }

            private static string FullTypeName(INamedTypeSymbol type)
            {
                List<string> parts = new List<string>();
                for (
                    INamedTypeSymbol current = type;
                    current != null;
                    current = current.ContainingType
                )
                {
                    parts.Add(current.Name);
                }

                StringBuilder builder = new StringBuilder();
                if (!type.ContainingNamespace.IsGlobalNamespace)
                {
                    builder.Append(type.ContainingNamespace.ToDisplayString()).Append('.');
                }

                for (int index = parts.Count - 1; 0 <= index; --index)
                {
                    if (index != parts.Count - 1)
                    {
                        builder.Append('.');
                    }

                    builder.Append(parts[index]);
                }

                return builder.ToString();
            }

            internal bool IsPlayerActive(UsingDirectiveSyntax directive)
            {
                return GetPlayerTree(directive.SyntaxTree)
                    .UsingStarts.Contains(directive.SpanStart);
            }

            internal INamespaceSymbol ResolveNamespace(string name)
            {
                INamespaceSymbol current = _compilation.GlobalNamespace;
                foreach (string part in name.Split('.'))
                {
                    INamespaceSymbol next = null;
                    foreach (INamespaceSymbol candidate in current.GetNamespaceMembers())
                    {
                        if (string.Equals(candidate.Name, part, StringComparison.Ordinal))
                        {
                            next = candidate;
                            break;
                        }
                    }

                    if (next == null)
                    {
                        return null;
                    }

                    current = next;
                }

                return current;
            }

            internal bool IsEditorOnlyNamespace(INamespaceSymbol imported)
            {
                if (imported == null || imported.IsGlobalNamespace)
                {
                    return false;
                }

                string name = imported.ToDisplayString();
                if (
                    string.Equals(name, UnityEditorNamespaceName, StringComparison.Ordinal)
                    || name.StartsWith(UnityEditorNamespaceName + ".", StringComparison.Ordinal)
                )
                {
                    return false;
                }

                using (
                    IEnumerator<INamespaceSymbol> subNamespaces = imported
                        .GetNamespaceMembers()
                        .GetEnumerator()
                )
                {
                    if (subNamespaces.MoveNext())
                    {
                        return false;
                    }
                }

                ImmutableArray<INamedTypeSymbol> types = imported.GetTypeMembers();
                if (types.Length == 0)
                {
                    return false;
                }

                foreach (INamedTypeSymbol type in types)
                {
                    if (!IsEditorOnlyType(type))
                    {
                        return false;
                    }
                }

                return !PlayerNamespaceHasPlayerOnlyType(name);
            }

            internal bool IsEditorOnlyType(INamedTypeSymbol type)
            {
                if (HasEditorOnlyMarker(type))
                {
                    return true;
                }

                if (
                    type.ContainingAssembly == null
                    || !SymbolEqualityComparer.Default.Equals(
                        type.ContainingAssembly,
                        _compilation.Assembly
                    )
                )
                {
                    return false;
                }

                ImmutableArray<SyntaxReference> declarations = type.DeclaringSyntaxReferences;
                if (declarations.Length == 0)
                {
                    return false;
                }

                string fullName = FullTypeName(type);
                foreach (SyntaxReference declaration in declarations)
                {
                    if (GetPlayerTree(declaration.SyntaxTree).TypeFullNames.Contains(fullName))
                    {
                        return false;
                    }
                }

                return true;
            }

            private bool PlayerNamespaceHasPlayerOnlyType(string name)
            {
                foreach (SyntaxTree tree in _compilation.SyntaxTrees)
                {
                    HashSet<string> directTypes;
                    if (!GetPlayerTree(tree).TypesByNamespace.TryGetValue(name, out directTypes))
                    {
                        continue;
                    }

                    foreach (string fullName in directTypes)
                    {
                        INamedTypeSymbol editorType = _compilation.GetTypeByMetadataName(fullName);
                        if (editorType == null || !IsEditorOnlyType(editorType))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            private PlayerTreeInfo GetPlayerTree(SyntaxTree tree)
            {
                return _playerTrees.GetOrAdd(tree, _parsePlayerTree);
            }

            private PlayerTreeInfo ParsePlayerTree(SyntaxTree tree)
            {
                CSharpParseOptions options = tree.Options as CSharpParseOptions;
                if (options == null)
                {
                    options = CSharpParseOptions.Default;
                }

                List<string> symbols = new List<string>();
                foreach (string symbol in options.PreprocessorSymbolNames)
                {
                    if (!_editorOnlySymbols.Contains(symbol))
                    {
                        symbols.Add(symbol);
                    }
                }

                SyntaxTree playerTree = CSharpSyntaxTree.ParseText(
                    tree.GetText().ToString(),
                    options.WithPreprocessorSymbols(symbols),
                    tree.FilePath,
                    tree.Encoding
                );
                PlayerTreeInfo info = new PlayerTreeInfo();
                CompilationUnitSyntax unit = playerTree.GetRoot() as CompilationUnitSyntax;
                if (unit != null)
                {
                    CollectUsings(unit.Usings, info);
                    CollectMembers(unit.Members, string.Empty, string.Empty, info);
                }

                return info;
            }
        }

        private sealed class PlayerTreeInfo
        {
            internal HashSet<int> UsingStarts { get; } = new HashSet<int>();

            internal HashSet<string> TypeFullNames { get; } =
                new HashSet<string>(StringComparer.Ordinal);

            internal Dictionary<string, HashSet<string>> TypesByNamespace { get; } =
                new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            internal void AddDirectType(string namespaceName, string fullType)
            {
                HashSet<string> types;
                if (!TypesByNamespace.TryGetValue(namespaceName, out types))
                {
                    types = new HashSet<string>(StringComparer.Ordinal);
                    TypesByNamespace.Add(namespaceName, types);
                }

                types.Add(fullType);
            }
        }
    }
}
