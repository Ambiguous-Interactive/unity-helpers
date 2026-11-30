// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// RS1035 bans file IO in analyzers for IDE responsiveness. Unity exposes no asmdef platform
// metadata to an analyzer, and a UnityEditor reference cannot distinguish an editor assembly
// because Unity adds it to player-capable editor compilations too. The nearest .asmdef is the only
// reliable signal, and each directory's answer is cached for the compilation.
#pragma warning disable RS1035

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.IO;
    using System.Text;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Diagnostics;

    /// <summary>
    /// Reports a player-assembly <c>using</c> of a namespace or type that exists only while editor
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
    /// editor-only only when every type and child namespace in it is accounted for; an unmarked
    /// type or a player-only declaration leaves it alone rather than risk a false positive.
    /// </para>
    /// <para>
    /// Unity adds editor references to player-capable assemblies while compiling them for the
    /// editor, so a reference cannot identify an editor assembly. The nearest <c>.asmdef</c> is read
    /// instead: <c>includePlatforms: ["Editor"]</c> or a <c>UNITY_EDITOR</c> define constraint makes
    /// the assembly editor-only. Legacy projects without an asmdef use Unity's <c>Editor</c> folder
    /// rule. A <c>using</c> that is not active in the player reparse is exempt, which is what makes
    /// an import inside <c>#if UNITY_EDITOR</c> correct.
    /// </para>
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class EditorOnlyNamespaceAnalyzer : DiagnosticAnalyzer
    {
        private const string UnityEditorNamespaceName = "UnityEditor";
        private const string EditorOnlyTypeAttributeName =
            "WallstopStudios.UnityHelpers.Core.Attributes.EditorOnlyTypeAttribute";
        private const string EditorOnlySymbolsOptionName = "unity_helpers_editor_only_symbols";
        private const string IncludePlatformsKey = "includePlatforms";
        private const string DefineConstraintsKey = "defineConstraints";
        private const string EditorPlatformName = "Editor";
        private const string EditorFolderName = "Editor";
        private const string TestAssemblyConstraint = "UNITY_INCLUDE_TESTS";
        private const string AsmdefExtension = "*.asmdef";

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
            ConcurrentDictionary<string, bool> directoryCache = new ConcurrentDictionary<
                string,
                bool
            >(StringComparer.Ordinal);
            PlayerView view = new PlayerView(context.Compilation, context.Options, directoryCache);
            context.RegisterSyntaxNodeAction(
                syntaxContext => AnalyzeUsing(syntaxContext, view),
                SyntaxKind.UsingDirective
            );
        }

        private static void AnalyzeUsing(SyntaxNodeAnalysisContext context, PlayerView view)
        {
            UsingDirectiveSyntax directive = (UsingDirectiveSyntax)context.Node;
            if (view.IsEditorOnlyTree(directive.SyntaxTree))
            {
                return;
            }

            SymbolInfo symbolInfo = context.SemanticModel.GetSymbolInfo(
                directive.Name,
                context.CancellationToken
            );
            string importedName;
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

        private static bool IsEditorOnlyTree(
            SyntaxTree tree,
            ConcurrentDictionary<string, bool> directoryCache,
            ImmutableHashSet<string> editorSymbols
        )
        {
            string filePath = tree.FilePath;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            string directory;
            try
            {
                directory = Path.GetDirectoryName(filePath);
            }
            catch (ArgumentException)
            {
                return false;
            }

            if (string.IsNullOrEmpty(directory))
            {
                return false;
            }

            bool verdict;
            string cacheKey = directory + "\n" + SymbolKey(editorSymbols);
            if (!directoryCache.TryGetValue(cacheKey, out verdict))
            {
                verdict = EvaluateDirectory(directory, editorSymbols);
                directoryCache.TryAdd(cacheKey, verdict);
            }

            return verdict;
        }

        private static string SymbolKey(ImmutableHashSet<string> symbols)
        {
            List<string> values = new List<string>(symbols);
            values.Sort(StringComparer.Ordinal);
            return string.Join(",", values);
        }

        private static bool EvaluateDirectory(
            string directory,
            ImmutableHashSet<string> editorSymbols
        )
        {
            string current = directory;
            for (int depth = 0; depth < 128 && !string.IsNullOrEmpty(current); ++depth)
            {
                string[] definitions;
                try
                {
                    definitions = Directory.GetFiles(
                        current,
                        AsmdefExtension,
                        SearchOption.TopDirectoryOnly
                    );
                }
                catch (DirectoryNotFoundException)
                {
                    break;
                }
                catch (IOException)
                {
                    return true;
                }
                catch (UnauthorizedAccessException)
                {
                    return true;
                }
                catch (ArgumentException)
                {
                    return true;
                }
                catch (NotSupportedException)
                {
                    return true;
                }

                if (definitions.Length != 0)
                {
                    foreach (string definition in definitions)
                    {
                        if (IsEditorOnlyAsmdef(definition, editorSymbols))
                        {
                            return true;
                        }
                    }

                    return false;
                }

                string parent;
                try
                {
                    parent = Path.GetDirectoryName(current);
                }
                catch (ArgumentException)
                {
                    break;
                }

                if (
                    string.IsNullOrEmpty(parent)
                    || string.Equals(parent, current, StringComparison.Ordinal)
                )
                {
                    break;
                }

                current = parent;
            }

            return HasEditorFolder(directory);
        }

        private static bool IsEditorOnlyAsmdef(string path, ImmutableHashSet<string> editorSymbols)
        {
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (IOException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
            catch (ArgumentException)
            {
                return true;
            }
            catch (NotSupportedException)
            {
                return true;
            }

            string includePlatforms = ArrayContents(text, IncludePlatformsKey);
            if (includePlatforms != null)
            {
                string normalized = NormalizeArray(includePlatforms);
                if (string.Equals(normalized, EditorPlatformName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            string constraints = ArrayContents(text, DefineConstraintsKey);
            if (constraints != null)
            {
                foreach (string constraint in constraints.Split(','))
                {
                    string trimmed = constraint.Trim().Trim('"').Trim();
                    if (
                        string.Equals(trimmed, TestAssemblyConstraint, StringComparison.Ordinal)
                        || editorSymbols.Contains(trimmed)
                    )
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static string ArrayContents(string text, string key)
        {
            int keyIndex = text.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (keyIndex < 0)
            {
                return null;
            }

            int open = text.IndexOf('[', keyIndex);
            if (open < 0)
            {
                return null;
            }

            int close = text.IndexOf(']', open + 1);
            if (close < 0)
            {
                return null;
            }

            return text.Substring(open + 1, close - open - 1);
        }

        private static string NormalizeArray(string array)
        {
            StringBuilder builder = new StringBuilder(array.Length);
            foreach (char character in array)
            {
                if (char.IsWhiteSpace(character) || character == '"')
                {
                    continue;
                }

                builder.Append(character);
            }

            return builder.ToString();
        }

        private static bool HasEditorFolder(string directory)
        {
            string[] parts = directory.Split(
                new[] { '/', '\\', Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries
            );
            foreach (string part in parts)
            {
                if (string.Equals(part, EditorFolderName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static ImmutableHashSet<string> ReadEditorOnlySymbols(
            AnalyzerOptions options,
            SyntaxTree tree
        )
        {
            ImmutableHashSet<string>.Builder builder = ImmutableHashSet.CreateBuilder<string>(
                StringComparer.Ordinal
            );
            builder.UnionWith(DefaultEditorOnlySymbols);
            if (options == null)
            {
                return builder.ToImmutable();
            }

            AddConfiguredSymbols(builder, options.AnalyzerConfigOptionsProvider.GlobalOptions);
            if (tree != null)
            {
                AddConfiguredSymbols(
                    builder,
                    options.AnalyzerConfigOptionsProvider.GetOptions(tree)
                );
            }

            return builder.ToImmutable();
        }

        private static void AddConfiguredSymbols(
            ImmutableHashSet<string>.Builder builder,
            AnalyzerConfigOptions options
        )
        {
            string configured;
            if (
                options == null
                || !options.TryGetValue(EditorOnlySymbolsOptionName, out configured)
                || string.IsNullOrWhiteSpace(configured)
            )
            {
                return;
            }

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

        private static string Combine(string prefix, string name)
        {
            return string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;
        }

        private static string StripVerbatim(string name)
        {
            return name.Replace("@", string.Empty);
        }

        private static int TypeArity(TypeDeclarationSyntax type)
        {
            return type.TypeParameterList == null ? 0 : type.TypeParameterList.Parameters.Count;
        }

        private static int DelegateArity(DelegateDeclarationSyntax type)
        {
            return type.TypeParameterList == null ? 0 : type.TypeParameterList.Parameters.Count;
        }

        private static string TypeKey(string name, int arity)
        {
            return arity == 0 ? name : name + "`" + arity;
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
            private readonly AnalyzerOptions _options;
            private readonly ConcurrentDictionary<string, bool> _directoryCache;
            private readonly ConcurrentDictionary<SyntaxTree, bool> _editorTrees = new();
            private readonly ConcurrentDictionary<SyntaxTree, PlayerTreeInfo> _playerTrees = new();
            private readonly ConcurrentDictionary<string, bool> _namespaceVerdicts = new();
            private readonly Func<SyntaxTree, PlayerTreeInfo> _parsePlayerTree;

            internal PlayerView(
                Compilation compilation,
                AnalyzerOptions options,
                ConcurrentDictionary<string, bool> directoryCache
            )
            {
                _compilation = compilation;
                _options = options;
                _directoryCache = directoryCache;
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
                IEnumerable<MemberDeclarationSyntax> members,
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
                            StripVerbatim(declaration.Name.ToString())
                        );
                        CollectUsings(declaration.Usings, info);
                        CollectMembers(declaration.Members, nestedNamespace, nestedNamespace, info);
                        continue;
                    }

                    if (
                        string.Equals(
                            member.Kind().ToString(),
                            "FileScopedNamespaceDeclaration",
                            StringComparison.Ordinal
                        )
                    )
                    {
                        string fileNamespace = null;
                        List<MemberDeclarationSyntax> fileMembers =
                            new List<MemberDeclarationSyntax>();
                        foreach (SyntaxNode child in member.ChildNodes())
                        {
                            UsingDirectiveSyntax fileUsing = child as UsingDirectiveSyntax;
                            if (fileUsing != null)
                            {
                                info.UsingStarts.Add(fileUsing.SpanStart);
                                continue;
                            }

                            NameSyntax name = child as NameSyntax;
                            if (name != null)
                            {
                                fileNamespace = StripVerbatim(name.ToString());
                                continue;
                            }

                            MemberDeclarationSyntax fileMember = child as MemberDeclarationSyntax;
                            if (fileMember != null)
                            {
                                fileMembers.Add(fileMember);
                            }
                        }

                        if (fileNamespace == null)
                        {
                            continue;
                        }

                        string fullNamespace = Combine(namespaceName, fileNamespace);
                        CollectMembers(fileMembers, fullNamespace, fullNamespace, info);
                        continue;
                    }

                    BaseTypeDeclarationSyntax type = member as BaseTypeDeclarationSyntax;
                    if (type != null)
                    {
                        int arity = 0;
                        TypeDeclarationSyntax withParameters = type as TypeDeclarationSyntax;
                        if (withParameters != null)
                        {
                            arity = TypeArity(withParameters);
                        }

                        string fullType = Combine(
                            typePrefix,
                            TypeKey(type.Identifier.ValueText, arity)
                        );
                        info.TypeFullNames.Add(fullType);
                        if (string.Equals(typePrefix, namespaceName, StringComparison.Ordinal))
                        {
                            info.AddDirectType(namespaceName, fullType);
                        }

                        if (withParameters != null)
                        {
                            CollectMembers(withParameters.Members, namespaceName, fullType, info);
                        }

                        continue;
                    }

                    DelegateDeclarationSyntax delegated = member as DelegateDeclarationSyntax;
                    if (delegated != null)
                    {
                        string fullType = Combine(
                            typePrefix,
                            TypeKey(delegated.Identifier.ValueText, DelegateArity(delegated))
                        );
                        info.TypeFullNames.Add(fullType);
                        if (string.Equals(typePrefix, namespaceName, StringComparison.Ordinal))
                        {
                            info.AddDirectType(namespaceName, fullType);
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
                    parts.Add(current.MetadataName);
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

            internal bool IsEditorOnlyTree(SyntaxTree tree)
            {
                bool verdict;
                if (_editorTrees.TryGetValue(tree, out verdict))
                {
                    return verdict;
                }

                ImmutableHashSet<string> symbols = ReadEditorOnlySymbols(_options, tree);
                verdict = EditorOnlyNamespaceAnalyzer.IsEditorOnlyTree(
                    tree,
                    _directoryCache,
                    symbols
                );
                _editorTrees.TryAdd(tree, verdict);
                return verdict;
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
                    string identifier = StripVerbatim(part);
                    INamespaceSymbol next = null;
                    foreach (INamespaceSymbol candidate in current.GetNamespaceMembers())
                    {
                        if (string.Equals(candidate.Name, identifier, StringComparison.Ordinal))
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

                bool verdict;
                if (_namespaceVerdicts.TryGetValue(name, out verdict))
                {
                    return verdict;
                }

                verdict = EvaluateNamespace(imported, name);
                _namespaceVerdicts.TryAdd(name, verdict);
                return verdict;
            }

            internal bool IsEditorOnlyType(INamedTypeSymbol type)
            {
                for (INamedTypeSymbol owner = type; owner != null; owner = owner.ContainingType)
                {
                    if (HasEditorOnlyMarker(owner))
                    {
                        return true;
                    }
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

            private bool EvaluateNamespace(INamespaceSymbol imported, string name)
            {
                bool hasAny = false;
                foreach (INamedTypeSymbol type in imported.GetTypeMembers())
                {
                    hasAny = true;
                    if (!IsEditorOnlyType(type))
                    {
                        return false;
                    }
                }

                foreach (INamespaceSymbol child in imported.GetNamespaceMembers())
                {
                    hasAny = true;
                    if (!IsEditorOnlyNamespace(child))
                    {
                        return false;
                    }
                }

                if (!hasAny)
                {
                    return false;
                }

                return !PlayerNamespaceHasPlayerOnlyType(name);
            }

            private bool PlayerNamespaceHasPlayerOnlyType(string prefix)
            {
                foreach (SyntaxTree tree in _compilation.SyntaxTrees)
                {
                    PlayerTreeInfo info = GetPlayerTree(tree);
                    foreach (KeyValuePair<string, HashSet<string>> pair in info.TypesByNamespace)
                    {
                        if (
                            !string.Equals(pair.Key, prefix, StringComparison.Ordinal)
                            && !pair.Key.StartsWith(prefix + ".", StringComparison.Ordinal)
                        )
                        {
                            continue;
                        }

                        foreach (string fullName in pair.Value)
                        {
                            INamedTypeSymbol editorType = _compilation.GetTypeByMetadataName(
                                fullName
                            );
                            if (editorType == null || !IsEditorOnlyType(editorType))
                            {
                                return true;
                            }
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

                ImmutableHashSet<string> editorOnlySymbols = ReadEditorOnlySymbols(_options, tree);
                List<string> symbols = new List<string>();
                foreach (string symbol in options.PreprocessorSymbolNames)
                {
                    if (!editorOnlySymbols.Contains(symbol))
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
