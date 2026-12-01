// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Diagnostics;

    /// <summary>
    /// Reports a Unity-serialized field whose declared shape Unity does not serialize: a
    /// collection of collections, a multi-dimensional array, a raw dictionary or set, a delegate,
    /// or a <c>Nullable&lt;T&gt;</c>.
    /// </summary>
    /// <remarks>
    /// The nesting is deliberately not matched syntactically. Almost none of the declarations that
    /// hit this look nested: <c>SerializableDictionary&lt;string, List&lt;Foo&gt;&gt;</c> is one
    /// collection on the page and becomes <c>List&lt;Foo&gt;[]</c> only after its backing
    /// <c>TValueCache[]</c> is substituted, two base classes up. So the walk asks the symbol what
    /// Unity will actually serialize -- the serialized instance fields of the field's own type, and
    /// of theirs -- which covers every adapter this package ships, every adapter it ever adds, and a
    /// consumer's own wrapper, with no table to keep in sync (#548).
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class NestedCollectionAnalyzer : DiagnosticAnalyzer
    {
        /// <summary>
        /// Unity refuses to serialize past seven levels of nesting for a non-<c>UnityEngine.Object</c>
        /// type, so a walk deeper than that is describing something Unity already discarded.
        /// </summary>
        private const int MaxSerializationDepth = 8;

        private const string ListMetadataName = "System.Collections.Generic.List`1";
        private const string NullableMetadataName = "System.Nullable`1";
        private const string SerializedDictionaryMetadataName =
            "System.Collections.Generic.Dictionary`2";
        private const string DelegateMetadataName = "System.Delegate";
        private const string MulticastDelegateMetadataName = "System.MulticastDelegate";
        private const string SerializeFieldAttribute = "UnityEngine.SerializeField";
        private const string NonSerializedAttribute = "System.NonSerializedAttribute";
        private const string SerializableAttribute = "System.SerializableAttribute";
        private const string UnityObject = "UnityEngine.Object";

        private static readonly ImmutableHashSet<string> DictionaryMetadataNames =
            ImmutableHashSet.Create(
                System.StringComparer.Ordinal,
                "System.Collections.Generic.Dictionary`2",
                "System.Collections.Generic.IDictionary`2",
                "System.Collections.Generic.IReadOnlyDictionary`2",
                "System.Collections.Generic.SortedDictionary`2",
                "System.Collections.Generic.SortedList`2",
                "System.Collections.Concurrent.ConcurrentDictionary`2",
                "System.Collections.IDictionary",
                "System.Collections.Hashtable",
                "System.Collections.SortedList"
            );

        private static readonly ImmutableHashSet<string> SetMetadataNames = ImmutableHashSet.Create(
            System.StringComparer.Ordinal,
            "System.Collections.Generic.HashSet`1",
            "System.Collections.Generic.ISet`1",
            "System.Collections.Generic.IReadOnlySet`1",
            "System.Collections.Generic.SortedSet`1"
        );

        private static readonly ImmutableArray<DiagnosticDescriptor> SupportedRules =
            ImmutableArray.Create(UnityHelpersDiagnostics.NestedCollectionIsNotSerialized);

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SupportedRules;

        private static void AnalyzeField(
            SymbolAnalysisContext context,
            bool dictionariesAreSerialized
        )
        {
            IFieldSymbol field = (IFieldSymbol)context.Symbol;
            if (!IsUnitySerializedField(field, containerIsSerialized: false))
            {
                return;
            }

            bool dictionarySerializationSupported =
                dictionariesAreSerialized && HasSerializeFieldAttribute(field);
            if (
                TryDescribeUnsupportedShape(
                    field.Type,
                    dictionarySerializationSupported,
                    insideCollection: false,
                    depth: 0,
                    out string reason,
                    out string fix
                )
            )
            {
                Report(context, field, reason, fix);
                return;
            }

            HashSet<ITypeSymbol> memberVisiting = new HashSet<ITypeSymbol>(
                SymbolEqualityComparer.Default
            );
            Dictionary<ITypeSymbol, int> memberCompleted = new Dictionary<ITypeSymbol, int>(
                SymbolEqualityComparer.Default
            );
            Dictionary<ITypeSymbol, int> nestingCompleted = new Dictionary<ITypeSymbol, int>(
                SymbolEqualityComparer.Default
            );
            if (
                TryFindUnsupportedMember(
                    field.Type,
                    dictionariesAreSerialized,
                    insideCollection: false,
                    memberVisiting,
                    memberCompleted,
                    nestingCompleted,
                    0,
                    out string memberReason,
                    out string memberFix
                )
            )
            {
                Report(context, field, memberReason, memberFix);
                return;
            }

            HashSet<ITypeSymbol> visiting = new HashSet<ITypeSymbol>(
                SymbolEqualityComparer.Default
            );
            Dictionary<ITypeSymbol, int> completed = new Dictionary<ITypeSymbol, int>(
                SymbolEqualityComparer.Default
            );
            if (
                !TryFindNesting(
                    field.Type,
                    visiting,
                    completed,
                    0,
                    out ITypeSymbol outerSequence,
                    out ITypeSymbol innerSequence
                )
            )
            {
                return;
            }

            Report(
                context,
                field,
                "a nested collection: '"
                    + outerSequence.ToDisplayString()
                    + "' elements are themselves '"
                    + innerSequence.ToDisplayString()
                    + "'",
                "Wrap the inner collection in a serializable class -- 'SerializableList<T>' ships for exactly this -- so the outer collection holds a class rather than another collection."
            );
        }

        private static bool HasSerializeFieldAttribute(IFieldSymbol field)
        {
            if (HasSerializeFieldAttribute(field.GetAttributes()))
            {
                return true;
            }

            return field.AssociatedSymbol is IPropertySymbol property
                && HasSerializeFieldAttribute(property.GetAttributes());
        }

        private static bool HasSerializeFieldAttribute(
            System.Collections.Immutable.ImmutableArray<AttributeData> attributes
        )
        {
            foreach (AttributeData attribute in attributes)
            {
                if (
                    string.Equals(
                        attribute.AttributeClass?.ToDisplayString(),
                        SerializeFieldAttribute,
                        System.StringComparison.Ordinal
                    )
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasFieldTargetedSerializeField(IPropertySymbol property)
        {
            foreach (SyntaxReference reference in property.DeclaringSyntaxReferences)
            {
                if (!(reference.GetSyntax() is PropertyDeclarationSyntax syntax))
                {
                    continue;
                }

                foreach (AttributeListSyntax list in syntax.AttributeLists)
                {
                    if (
                        list.Target == null
                        || !string.Equals(
                            list.Target.Identifier.ValueText,
                            "field",
                            System.StringComparison.Ordinal
                        )
                    )
                    {
                        continue;
                    }

                    foreach (AttributeSyntax attribute in list.Attributes)
                    {
                        if (
                            attribute
                                .Name.ToString()
                                .EndsWith("SerializeField", System.StringComparison.Ordinal)
                        )
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static bool TryFindUnsupportedMember(
            ITypeSymbol type,
            bool dictionariesAreSerialized,
            bool insideCollection,
            HashSet<ITypeSymbol> visiting,
            Dictionary<ITypeSymbol, int> completed,
            Dictionary<ITypeSymbol, int> nestingCompleted,
            int depth,
            out string reason,
            out string fix
        )
        {
            reason = null;
            fix = null;
            if (type == null || MaxSerializationDepth <= depth)
            {
                return false;
            }

            if (
                dictionariesAreSerialized
                && type is INamedTypeSymbol dictionary
                && dictionary.TypeArguments.Length == 2
                && string.Equals(
                    FullMetadataName(dictionary.OriginalDefinition),
                    SerializedDictionaryMetadataName,
                    System.StringComparison.Ordinal
                )
            )
            {
                if (insideCollection)
                {
                    reason = "a raw dictionary";
                    fix =
                        "Use 'SerializableDictionary<TKey, TValue>' or a serializable backing field instead.";
                    return true;
                }

                if (
                    TryFindUnsupportedMember(
                        dictionary.TypeArguments[1],
                        dictionariesAreSerialized,
                        insideCollection: true,
                        visiting,
                        completed,
                        nestingCompleted,
                        depth + 1,
                        out reason,
                        out fix
                    )
                    || TryFindUnsupportedMember(
                        dictionary.TypeArguments[0],
                        dictionariesAreSerialized,
                        insideCollection: true,
                        visiting,
                        completed,
                        nestingCompleted,
                        depth + 1,
                        out reason,
                        out fix
                    )
                )
                {
                    return true;
                }

                return false;
            }

            ITypeSymbol element = SequenceElement(type);
            if (element != null)
            {
                return TryFindUnsupportedMember(
                    element,
                    dictionariesAreSerialized,
                    insideCollection: true,
                    visiting,
                    completed,
                    nestingCompleted,
                    depth + 1,
                    out reason,
                    out fix
                );
            }

            if (!(type is INamedTypeSymbol named) || !IsWalkableSerializableType(named))
            {
                return false;
            }

            int remainingDepth = MaxSerializationDepth - depth;
            if (
                completed.TryGetValue(named, out int exploredDepth)
                && remainingDepth <= exploredDepth
            )
            {
                return false;
            }

            if (!visiting.Add(named))
            {
                return false;
            }

            try
            {
                for (
                    INamedTypeSymbol current = named;
                    current != null && !IsFrameworkType(current);
                    current = current.BaseType
                )
                {
                    foreach (ISymbol member in current.GetMembers())
                    {
                        if (
                            !(member is IFieldSymbol candidate)
                            || !IsUnitySerializedField(candidate, containerIsSerialized: true)
                        )
                        {
                            continue;
                        }

                        bool dictionarySupported =
                            dictionariesAreSerialized
                            && HasSerializeFieldAttribute(candidate)
                            && candidate.Type is INamedTypeSymbol memberType
                            && string.Equals(
                                FullMetadataName(memberType.OriginalDefinition),
                                SerializedDictionaryMetadataName,
                                System.StringComparison.Ordinal
                            );
                        if (
                            TryDescribeUnsupportedShape(
                                candidate.Type,
                                dictionarySupported,
                                insideCollection: false,
                                depth: depth + 1,
                                out string memberReason,
                                out string memberFix
                            )
                        )
                        {
                            reason =
                                "a serialized member '"
                                + candidate.Name
                                + "' that is "
                                + memberReason;
                            fix = memberFix;
                            return true;
                        }

                        if (
                            TryFindUnsupportedMember(
                                candidate.Type,
                                dictionariesAreSerialized,
                                insideCollection: false,
                                visiting,
                                completed,
                                nestingCompleted,
                                depth + 1,
                                out string nestedReason,
                                out string nestedFix
                            )
                        )
                        {
                            reason =
                                "a serialized member '"
                                + candidate.Name
                                + "' that has "
                                + nestedReason;
                            fix = nestedFix;
                            return true;
                        }
                        if (
                            TryFindNesting(
                                candidate.Type,
                                new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),
                                nestingCompleted,
                                depth + 1,
                                out ITypeSymbol outerSequence,
                                out ITypeSymbol innerSequence
                            )
                        )
                        {
                            reason =
                                "a serialized member '"
                                + candidate.Name
                                + "' that is a nested collection: '"
                                + outerSequence.ToDisplayString()
                                + "' elements are themselves '"
                                + innerSequence.ToDisplayString()
                                + "'";
                            fix =
                                "Wrap the inner collection in a serializable class -- 'SerializableList<T>' ships for exactly this -- so the outer collection holds a class rather than another collection.";
                            return true;
                        }
                    }

                    foreach (ISymbol member in current.GetMembers())
                    {
                        if (
                            !(member is IPropertySymbol property)
                            || !HasFieldTargetedSerializeField(property)
                        )
                        {
                            continue;
                        }

                        if (
                            TryDescribeUnsupportedShape(
                                property.Type,
                                dictionariesAreSerialized,
                                insideCollection: false,
                                depth: depth + 1,
                                out string propertyReason,
                                out string propertyFix
                            )
                        )
                        {
                            reason =
                                "a serialized member '"
                                + property.Name
                                + "' that is "
                                + propertyReason;
                            fix = propertyFix;
                            return true;
                        }

                        if (
                            TryFindNesting(
                                property.Type,
                                new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),
                                nestingCompleted,
                                depth + 1,
                                out ITypeSymbol propertyOuter,
                                out ITypeSymbol propertyInner
                            )
                        )
                        {
                            reason =
                                "a serialized member '"
                                + property.Name
                                + "' that is a nested collection: '"
                                + propertyOuter.ToDisplayString()
                                + "' elements are themselves '"
                                + propertyInner.ToDisplayString()
                                + "'";
                            fix =
                                "Wrap the inner collection in a serializable class -- 'SerializableList<T>' ships for exactly this -- so the outer collection holds a class rather than another collection.";
                            return true;
                        }

                        if (
                            TryFindUnsupportedMember(
                                property.Type,
                                dictionariesAreSerialized,
                                insideCollection: false,
                                visiting,
                                completed,
                                nestingCompleted,
                                depth + 1,
                                out string propertyNestedReason,
                                out string propertyNestedFix
                            )
                        )
                        {
                            reason =
                                "a serialized member '"
                                + property.Name
                                + "' that has "
                                + propertyNestedReason;
                            fix = propertyNestedFix;
                            return true;
                        }
                    }
                }
            }
            finally
            {
                visiting.Remove(named);
            }

            completed[named] = remainingDepth;
            return false;
        }

        private static void Report(
            SymbolAnalysisContext context,
            IFieldSymbol field,
            string reason,
            string fix
        )
        {
            foreach (Location location in field.Locations)
            {
                if (!location.IsInSource)
                {
                    continue;
                }

                context.ReportDiagnostic(
                    Diagnostic.Create(
                        UnityHelpersDiagnostics.NestedCollectionIsNotSerialized,
                        location,
                        field.Name,
                        reason,
                        fix
                    )
                );
            }
        }

        /// <summary>
        /// Describes a field shape Unity does not serialize, other than a nested collection.
        /// </summary>
        private static bool TryDescribeUnsupportedShape(
            ITypeSymbol type,
            bool dictionarySerializationSupported,
            bool insideCollection,
            int depth,
            out string reason,
            out string fix
        )
        {
            reason = null;
            fix = null;
            if (MaxSerializationDepth <= depth)
            {
                return false;
            }
            if (type is IArrayTypeSymbol array && 1 < array.Rank)
            {
                reason = "a multi-dimensional array";
                fix = "Use a single-dimension array or a serializable wrapper instead.";
                return true;
            }

            if (type.TypeKind == TypeKind.Delegate)
            {
                reason = "a delegate";
                fix = "Persist an identifier or a serializable target instead.";
                return true;
            }

            ITypeSymbol element = SequenceElement(type);
            if (element != null && insideCollection && SequenceElement(element) != null)
            {
                reason = "a nested collection";
                fix =
                    "Wrap the inner collection in a serializable class -- 'SerializableList<T>' ships for exactly this -- so the outer collection holds a class rather than another collection.";
                return true;
            }

            if (
                element != null
                && TryDescribeUnsupportedShape(
                    element,
                    dictionarySerializationSupported,
                    insideCollection: true,
                    depth: depth + 1,
                    out string elementReason,
                    out string elementFix
                )
            )
            {
                reason = "a collection of " + elementReason;
                fix = elementFix;
                return true;
            }

            if (!(type is INamedTypeSymbol named))
            {
                return false;
            }

            bool walkable = IsWalkableSerializableType(named);
            if (
                !insideCollection
                && dictionarySerializationSupported
                && string.Equals(
                    FullMetadataName(named.OriginalDefinition),
                    SerializedDictionaryMetadataName,
                    System.StringComparison.Ordinal
                )
            )
            {
                if (named.TypeArguments.Length != 2)
                {
                    return false;
                }

                ITypeSymbol key = named.TypeArguments[0];
                ITypeSymbol value = named.TypeArguments[1];
                if (SequenceElement(key) != null)
                {
                    reason = "a dictionary key that is a collection";
                    fix = "Use a serializable primitive or Unity value type as the key.";
                    return true;
                }

                if (
                    TryDescribeUnsupportedShape(
                        key,
                        dictionarySerializationSupported,
                        insideCollection: true,
                        depth: depth + 1,
                        out string keyReason,
                        out string keyFix
                    )
                )
                {
                    reason = "a dictionary key that is " + keyReason;
                    fix = keyFix;
                    return true;
                }

                if (
                    TryDescribeUnsupportedShape(
                        value,
                        dictionarySerializationSupported,
                        insideCollection: true,
                        depth: depth + 1,
                        out string valueReason,
                        out string valueFix
                    )
                )
                {
                    reason = "a dictionary value that is " + valueReason;
                    fix = valueFix;
                    return true;
                }

                return false;
            }

            for (INamedTypeSymbol current = named; current != null; current = current.BaseType)
            {
                string metadataName = FullMetadataName(current.OriginalDefinition);
                if (
                    string.Equals(
                        metadataName,
                        NullableMetadataName,
                        System.StringComparison.Ordinal
                    )
                )
                {
                    reason = "a Nullable<T>";
                    fix = "Use a plain value plus a separate has-value flag instead.";
                    return true;
                }

                if (
                    string.Equals(
                        metadataName,
                        DelegateMetadataName,
                        System.StringComparison.Ordinal
                    )
                    || string.Equals(
                        metadataName,
                        MulticastDelegateMetadataName,
                        System.StringComparison.Ordinal
                    )
                )
                {
                    reason = "a delegate";
                    fix = "Persist an identifier or a serializable target instead.";
                    return true;
                }

                if (DictionaryMetadataNames.Contains(metadataName))
                {
                    reason = "a raw dictionary";
                    fix =
                        "Use 'SerializableDictionary<TKey, TValue>' or a serializable backing field instead.";
                    return true;
                }

                if (SetMetadataNames.Contains(metadataName))
                {
                    reason = "a raw set";
                    fix = "Use 'SerializableHashSet<T>' or a serializable backing field instead.";
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether Unity will attempt to serialize this field at all.
        /// </summary>
        /// <remarks>
        /// An explicit <c>[SerializeField]</c> is decisive wherever it appears. A public field is
        /// decisive only once Unity is known to be serializing the type that holds it, because a
        /// public field on a plain class may never reach Unity's serializer -- and a diagnostic
        /// that fires on an ordinary algorithm's <c>public List&lt;List&lt;int&gt;&gt; grid</c>
        /// would be simply wrong.
        /// <para>
        /// <paramref name="containerIsSerialized"/> is what carries that knowledge down the walk.
        /// At a top-level declaration it is false and the containing type must derive from
        /// <c>UnityEngine.Object</c>; once the walk has stepped into a <c>[Serializable]</c> type
        /// reached from a serialized field, Unity serializes that type's public fields too and the
        /// flag says so. Without it the analyzer silently skipped every public field of a nested
        /// DTO, which is the ordinary way to write one.
        /// </para>
        /// </remarks>
        private static bool IsUnitySerializedField(IFieldSymbol field, bool containerIsSerialized)
        {
            if (field.IsStatic || field.IsConst || field.IsReadOnly || field.IsImplicitlyDeclared)
            {
                return false;
            }

            bool hasSerializeField = false;
            foreach (AttributeData attribute in field.GetAttributes())
            {
                string name = attribute.AttributeClass?.ToDisplayString();
                if (string.Equals(name, NonSerializedAttribute, System.StringComparison.Ordinal))
                {
                    return false;
                }

                if (string.Equals(name, SerializeFieldAttribute, System.StringComparison.Ordinal))
                {
                    hasSerializeField = true;
                }
            }

            if (hasSerializeField)
            {
                return true;
            }

            if (field.DeclaredAccessibility != Accessibility.Public)
            {
                return false;
            }

            // Nested serializable types inherit serialization eligibility from the enclosing field walk.
            return containerIsSerialized || DerivesFromUnityObject(field.ContainingType);
        }

        /// <summary>
        /// Finds the first place where a collection's elements are themselves a collection.
        /// </summary>
        private static bool TryFindNesting(
            ITypeSymbol type,
            HashSet<ITypeSymbol> visiting,
            Dictionary<ITypeSymbol, int> completed,
            int depth,
            out ITypeSymbol outerSequence,
            out ITypeSymbol innerSequence
        )
        {
            outerSequence = null;
            innerSequence = null;
            if (type == null || MaxSerializationDepth <= depth)
            {
                return false;
            }

            ITypeSymbol element = SequenceElement(type);
            if (element != null)
            {
                if (SequenceElement(element) != null)
                {
                    outerSequence = type;
                    innerSequence = element;
                    return true;
                }

                return TryFindNesting(
                    element,
                    visiting,
                    completed,
                    depth + 1,
                    out outerSequence,
                    out innerSequence
                );
            }

            if (!(type is INamedTypeSymbol named) || !IsWalkableSerializableType(named))
            {
                return false;
            }

            int remainingDepth = MaxSerializationDepth - depth;
            if (
                completed.TryGetValue(named, out int exploredDepth)
                && remainingDepth <= exploredDepth
            )
            {
                return false;
            }

            if (!visiting.Add(named))
            {
                return false;
            }

            try
            {
                for (
                    INamedTypeSymbol current = named;
                    current != null && !IsFrameworkType(current);
                    current = current.BaseType
                )
                {
                    foreach (ISymbol member in current.GetMembers())
                    {
                        if (
                            !(member is IFieldSymbol candidate)
                            || !IsUnitySerializedField(candidate, containerIsSerialized: true)
                        )
                        {
                            continue;
                        }

                        if (
                            TryFindNesting(
                                candidate.Type,
                                visiting,
                                completed,
                                depth + 1,
                                out outerSequence,
                                out innerSequence
                            )
                        )
                        {
                            return true;
                        }
                    }
                }
            }
            finally
            {
                visiting.Remove(named);
            }

            completed[named] = remainingDepth;
            return false;
        }

        /// <summary>
        /// The element type when <paramref name="type"/> is a shape Unity flattens into a repeated
        /// field: a single-dimension array, or a <see cref="List{T}"/>.
        /// </summary>
        /// <remarks>
        /// A multi-dimensional array is excluded on purpose. Unity does not serialize one at any
        /// nesting, so reporting it here would attribute the loss to the wrong cause, and
        /// <c>int[,]</c> has no inner collection to wrap.
        /// </remarks>
        private static ITypeSymbol SequenceElement(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol array)
            {
                return array.Rank == 1 ? array.ElementType : null;
            }

            if (
                type is INamedTypeSymbol named
                && named.IsGenericType
                && named.TypeArguments.Length == 1
                && string.Equals(
                    FullMetadataName(named),
                    ListMetadataName,
                    System.StringComparison.Ordinal
                )
            )
            {
                return named.TypeArguments[0];
            }

            return null;
        }

        /// <summary>
        /// Namespace-qualified metadata name, so arity is part of the match and a consumer type
        /// that happens to be called <c>List</c> is not mistaken for the BCL one.
        /// </summary>
        private static string FullMetadataName(INamedTypeSymbol type)
        {
            INamespaceSymbol containing = type.ContainingNamespace;
            if (containing == null || containing.IsGlobalNamespace)
            {
                return type.MetadataName;
            }

            return containing.ToDisplayString() + "." + type.MetadataName;
        }

        /// <summary>
        /// Whether Unity will inline this type's own fields into the containing asset.
        /// </summary>
        private static bool IsWalkableSerializableType(INamedTypeSymbol type)
        {
            if (
                type.TypeKind != TypeKind.Class && type.TypeKind != TypeKind.Struct
                || type.SpecialType != SpecialType.None
                || IsFrameworkType(type)
            )
            {
                return false;
            }

            // UnityEngine.Object fields reference separately serialized assets rather than inline values.
            if (DerivesFromUnityObject(type))
            {
                return false;
            }

            foreach (AttributeData attribute in type.GetAttributes())
            {
                if (
                    string.Equals(
                        attribute.AttributeClass?.ToDisplayString(),
                        SerializableAttribute,
                        System.StringComparison.Ordinal
                    )
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static bool DerivesFromUnityObject(INamedTypeSymbol type)
        {
            for (INamedTypeSymbol current = type; current != null; current = current.BaseType)
            {
                if (
                    string.Equals(
                        current.ToDisplayString(),
                        UnityObject,
                        System.StringComparison.Ordinal
                    )
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsFrameworkType(INamedTypeSymbol type)
        {
            string ns = type.ContainingNamespace?.ToDisplayString();
            if (string.IsNullOrEmpty(ns))
            {
                return false;
            }

            return string.Equals(ns, "System", System.StringComparison.Ordinal)
                || ns.StartsWith("System.", System.StringComparison.Ordinal)
                || string.Equals(ns, "Microsoft", System.StringComparison.Ordinal)
                || ns.StartsWith("Microsoft.", System.StringComparison.Ordinal);
        }

        private static void OnCompilationStart(CompilationStartAnalysisContext context)
        {
            bool dictionariesAreSerialized = HasPreprocessorSymbol(
                context.Compilation,
                "UNITY_6000_6_OR_NEWER"
            );
            context.RegisterSymbolAction(
                symbolContext => AnalyzeField(symbolContext, dictionariesAreSerialized),
                SymbolKind.Field
            );
        }

        private static bool HasPreprocessorSymbol(Compilation compilation, string symbol)
        {
            foreach (SyntaxTree tree in compilation.SyntaxTrees)
            {
                if (!(tree.Options is CSharpParseOptions options))
                {
                    continue;
                }

                foreach (string defined in options.PreprocessorSymbolNames)
                {
                    if (string.Equals(defined, symbol, System.StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(OnCompilationStart);
        }
    }
}
