// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Text;

    /// <summary>
    /// Emits the JSON codec of every <c>[WJsonContract]</c> type, or says why it cannot.
    /// </summary>
    /// <remarks>
    /// The shape of the JSON belongs to System.Text.Json. A type gets a codec only when each of its
    /// members is one that the codec reads and writes exactly as System.Text.Json does; one member
    /// that is not leaves the whole type to System.Text.Json and reports <c>WJSON001</c>.
    /// </remarks>
    internal static class JsonContracts
    {
        internal const string AttributeName =
            "WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson.WJsonContractAttribute";

        private const string Runtime =
            "global::WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson";

        private const string Json = "global::System.Text.Json";

        private const string Codec = "WJsonGeneratedCodec";

        private const string Annotations = "System.Text.Json.Serialization.";

        // A longer name table is slower to scan than the dictionary inside System.Text.Json.
        private const int MaxEnumNames = 32;

        /// <summary>The types that a converter in the package's own options writes.</summary>
        private static readonly HashSet<string> ConvertedTypes = new HashSet<string>(
            StringComparer.Ordinal
        )
        {
            "UnityEngine.AnimationCurve",
            "UnityEngine.BoundingSphere",
            "UnityEngine.Bounds",
            "UnityEngine.BoundsInt",
            "UnityEngine.Color",
            "UnityEngine.Color32",
            "UnityEngine.Gradient",
            "UnityEngine.Hash128",
            "UnityEngine.LayerMask",
            "UnityEngine.Matrix4x4",
            "UnityEngine.Plane",
            "UnityEngine.Pose",
            "UnityEngine.Quaternion",
            "UnityEngine.RangeInt",
            "UnityEngine.Ray",
            "UnityEngine.Ray2D",
            "UnityEngine.Rect",
            "UnityEngine.RectInt",
            "UnityEngine.RectOffset",
            "UnityEngine.Resolution",
            "UnityEngine.Vector2",
            "UnityEngine.Vector2Int",
            "UnityEngine.Vector3",
            "UnityEngine.Vector3Int",
            "UnityEngine.Vector4",
            "WallstopStudios.UnityHelpers.Core.DataStructure.Adapters.FastVector2Int",
            "WallstopStudios.UnityHelpers.Core.DataStructure.Adapters.FastVector3Int",
            "WallstopStudios.UnityHelpers.Core.DataStructure.Adapters.WGuid",
        };

        private static readonly HashSet<string> SystemScalars = new HashSet<string>(
            StringComparer.Ordinal
        )
        {
            "System.DateTimeOffset",
            "System.Guid",
            "System.TimeSpan",
        };

        private static readonly HashSet<string> CallbackInterfaces = new HashSet<string>(
            StringComparer.Ordinal
        )
        {
            Annotations + "IJsonOnDeserialized",
            Annotations + "IJsonOnDeserializing",
            Annotations + "IJsonOnSerialized",
            Annotations + "IJsonOnSerializing",
        };

        /// <summary>
        /// Adds the codecs to the compilation.
        /// </summary>
        /// <returns>The registration call of each type that has one.</returns>
        internal static List<string> Emit(
            GeneratorExecutionContext context,
            List<INamedTypeSymbol> contracts,
            Func<INamedTypeSymbol, string, string> hintName
        )
        {
            Dictionary<INamedTypeSymbol, Model> models = new Dictionary<INamedTypeSymbol, Model>(
                SymbolEqualityComparer.Default
            );
            List<Model> ordered = new List<Model>();
            foreach (INamedTypeSymbol contract in contracts)
            {
                Model model = Model.Create(contract, context.Compilation);
                ordered.Add(model);
                models.Add(contract, model);
            }

            RefuseUnservedReferences(ordered, models);

            List<string> registrations = new List<string>();
            foreach (Model model in ordered)
            {
                INamedTypeSymbol contract = model.Contract;
                if (model.Refusal != null)
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            WJsonDiagnostics.NotGenerated,
                            model.RefusedAt,
                            TypeNaming.Display(contract),
                            model.Refusal
                        )
                    );
                    continue;
                }

                context.AddSource(
                    hintName(contract, Codec),
                    SourceText.From(EmitCodec(model), Encoding.UTF8)
                );
                string name = Name(contract);
                registrations.Add(
                    Runtime
                        + ".WJsonCodecRegistry.TryRegister<"
                        + name
                        + ">(() => new "
                        + name
                        + "."
                        + Codec
                        + "())"
                );
            }

            return registrations;
        }

        /// <summary>
        /// Says what is different about a contract since its codec was generated.
        /// </summary>
        /// <returns><c>null</c> when nothing is, or when the type has no codec.</returns>
        internal static string FindChange(INamedTypeSymbol contract, Compilation compilation)
        {
            if (FindAttribute(contract, AttributeName) == null)
            {
                return null;
            }

            SyntaxReference codec = contract
                .GetTypeMembers(Codec)
                .FirstOrDefault()
                ?.DeclaringSyntaxReferences.FirstOrDefault();
            if (codec == null)
            {
                return null;
            }

            Model model = Model.Create(contract, compilation, hasCodec: true);
            if (model.Refusal != null)
            {
                return model.Refusal;
            }

            string generated = codec.SyntaxTree.ToString();
            if (string.Equals(generated, EmitCodec(model), StringComparison.Ordinal))
            {
                return null;
            }

            Member added = model.Members.FirstOrDefault(member =>
                generated.IndexOf(
                    "WJsonMember(" + Text(member.Name) + ",",
                    StringComparison.Ordinal
                ) < 0
            );
            return added == null
                ? "its members are not the same any more"
                : "it now also has '" + added.Name + "'";
        }

        /// <summary>
        /// Refuses each contract that can contain itself, and each one that holds a refused contract.
        /// </summary>
        private static void RefuseUnservedReferences(
            List<Model> ordered,
            Dictionary<INamedTypeSymbol, Model> models
        )
        {
            foreach (Model model in ordered)
            {
                foreach (KeyValuePair<INamedTypeSymbol, ISymbol> reference in model.References)
                {
                    if (Reaches(reference.Key, model.Contract, models))
                    {
                        model.Refuse(
                            reference.Value,
                            "'"
                                + reference.Value.Name
                                + "' lets the type contain itself, which generated code does not support"
                        );
                        break;
                    }
                }
            }

            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (Model model in ordered)
                {
                    if (model.Refusal != null)
                    {
                        continue;
                    }

                    foreach (KeyValuePair<INamedTypeSymbol, ISymbol> reference in model.References)
                    {
                        bool served = models.TryGetValue(reference.Key, out Model target)
                            ? target.Refusal == null
                            : 0 < reference.Key.GetTypeMembers(Codec).Length;
                        if (!served)
                        {
                            model.Refuse(
                                reference.Value,
                                "'"
                                    + reference.Value.Name
                                    + "' uses "
                                    + TypeNaming.Display(reference.Key)
                                    + ", which has no generated code either"
                            );
                            changed = true;
                            break;
                        }
                    }
                }
            }
        }

        private static bool Reaches(
            INamedTypeSymbol start,
            INamedTypeSymbol target,
            Dictionary<INamedTypeSymbol, Model> models
        )
        {
            HashSet<INamedTypeSymbol> visited = new HashSet<INamedTypeSymbol>(
                SymbolEqualityComparer.Default
            );
            Stack<INamedTypeSymbol> pending = new Stack<INamedTypeSymbol>();
            pending.Push(start);
            while (0 < pending.Count)
            {
                INamedTypeSymbol current = pending.Pop();
                if (SymbolEqualityComparer.Default.Equals(current, target))
                {
                    return true;
                }

                if (visited.Add(current) && models.TryGetValue(current, out Model model))
                {
                    foreach (INamedTypeSymbol next in model.References.Keys)
                    {
                        pending.Push(next);
                    }
                }
            }

            return false;
        }

        private static string Name(ITypeSymbol type)
        {
            return type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        }

        private static string Text(string value)
        {
            return value == null ? "null" : SymbolDisplay.FormatLiteral(value, quote: true);
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string EmitCodec(Model model)
        {
            INamedTypeSymbol contract = model.Contract;
            string name = Name(contract);
            Writer writer = new Writer();
            writer.Line("// <auto-generated />");
            writer.Line("#pragma warning disable");

            int depth = 0;
            if (!contract.ContainingNamespace.IsGlobalNamespace)
            {
                string space = contract.ContainingNamespace.ToDisplayString(
                    SymbolDisplayFormat.FullyQualifiedFormat
                );
                Open(writer, "namespace " + space.Substring("global::".Length), ref depth);
            }

            Stack<INamedTypeSymbol> chain = new Stack<INamedTypeSymbol>();
            for (
                INamedTypeSymbol current = contract;
                current != null;
                current = current.ContainingType
            )
            {
                chain.Push(current);
            }

            foreach (INamedTypeSymbol type in chain)
            {
                Open(writer, "partial " + KeywordOf(type) + " @" + type.Name, ref depth);
            }

            writer.Line("/// <summary>Reads and writes the JSON of this type.</summary>");
            writer.Line(
                "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]"
            );
            Open(
                writer,
                "internal sealed class "
                    + Codec
                    + " : "
                    + Runtime
                    + ".WJsonObjectCodec<"
                    + name
                    + ">",
                ref depth
            );

            List<string> codecTypes = new List<string>();
            List<string> codecSources = new List<string>();
            List<INamedTypeSymbol> enums = new List<INamedTypeSymbol>();
            List<int> codecOf = new List<int>();
            foreach (Member member in model.Members)
            {
                if (member.Ignored)
                {
                    codecOf.Add(-1);
                    continue;
                }

                string type = Name(member.Type);
                int index = codecTypes.IndexOf(type);
                if (index < 0)
                {
                    index = codecTypes.Count;
                    codecTypes.Add(type);
                    codecSources.Add(CodecSource(member.Type, enums));
                }

                codecOf.Add(index);
            }

            for (int index = 0; index < codecTypes.Count; ++index)
            {
                writer.Line(
                    "private " + Runtime + ".WJsonCodec<",
                    codecTypes[index],
                    "> _codec",
                    Number(index),
                    ";"
                );
            }

            writer.Blank();
            EmitTable(writer, model, ref depth);
            Open(
                writer,
                "protected override void BindMembers(" + Runtime + ".WJsonCodecContext context)",
                ref depth
            );
            for (int index = 0; index < codecSources.Count; ++index)
            {
                writer.Line("_codec", Number(index), " = ", codecSources[index], ";");
            }

            Close(writer, ref depth);
            Open(writer, "protected override " + name + " Create()", ref depth);
            writer.Line("return new ", name, "();");
            Close(writer, ref depth);

            Open(
                writer,
                "protected override void ReadMember(int member, ref "
                    + name
                    + " value, ref "
                    + Json
                    + ".Utf8JsonReader reader, "
                    + Json
                    + ".JsonSerializerOptions options)",
                ref depth
            );
            Open(writer, "switch (member)", ref depth);
            for (int index = 0; index < model.Members.Count; ++index)
            {
                Member member = model.Members[index];
                if (!member.Ignored && !member.ReadOnly)
                {
                    writer.Line("case " + Number(index) + ":");
                    writer.Line(
                        "    value.@",
                        member.Name,
                        " = _codec",
                        Number(codecOf[index]),
                        ".Read(ref reader, options);"
                    );
                    writer.Line("    break;");
                }
            }

            Close(writer, ref depth, blank: false);
            Close(writer, ref depth);

            Open(
                writer,
                "protected override void WriteMember(int member, ref "
                    + name
                    + " value, "
                    + Json
                    + ".Utf8JsonWriter writer, "
                    + Json
                    + ".JsonSerializerOptions options)",
                ref depth
            );
            Open(writer, "switch (member)", ref depth);
            for (int index = 0; index < model.Members.Count; ++index)
            {
                Member member = model.Members[index];
                if (!member.Ignored)
                {
                    writer.Line("case " + Number(index) + ":");
                    writer.Line(
                        "    _codec",
                        Number(codecOf[index]),
                        ".Write(writer, value.@",
                        member.Name,
                        ", options);"
                    );
                    writer.Line("    break;");
                }
            }

            Close(writer, ref depth, blank: false);
            Close(writer, ref depth, blank: 0 < enums.Count);

            for (int index = 0; index < enums.Count; ++index)
            {
                EmitEnumIndex(writer, enums[index], index, ref depth);
            }

            while (0 < depth)
            {
                Close(writer, ref depth, blank: false);
            }

            return writer.ToString();
        }

        private static void EmitTable(Writer writer, Model model, ref int depth)
        {
            Open(
                writer,
                "protected override " + Runtime + ".WJsonMember[] DescribeMembers()",
                ref depth
            );
            writer.Line("return new " + Runtime + ".WJsonMember[]\n{");
            foreach (Member member in model.Members)
            {
                List<string> traits = new List<string>();
                if (member.IsField)
                {
                    traits.Add("Field");
                }

                if (member.ReadOnly)
                {
                    traits.Add("ReadOnly");
                }

                if (member.IsCollection)
                {
                    traits.Add("Collection");
                }

                if (member.Included)
                {
                    traits.Add("Included");
                }

                if (member.Ignored)
                {
                    traits.Add("Ignored");
                }

                if (traits.Count == 0)
                {
                    traits.Add("None");
                }

                writer.Line(
                    "    new "
                        + Runtime
                        + ".WJsonMember("
                        + Text(member.Name)
                        + ", "
                        + Text(member.JsonName)
                        + ", "
                        + Number(member.Order)
                        + ", "
                        + string.Join(
                            " | ",
                            traits.Select(trait => Runtime + ".WJsonMemberTraits." + trait)
                        )
                        + "),"
                );
            }

            writer.Line("};");
            Close(writer, ref depth);
        }

        private static void EmitEnumIndex(
            Writer writer,
            INamedTypeSymbol enumeration,
            int index,
            ref int depth
        )
        {
            Open(
                writer,
                "private static int IndexOf" + Number(index) + "(" + Name(enumeration) + " value)",
                ref depth
            );
            Open(writer, "switch (value)", ref depth);
            List<string> values = EnumValues(enumeration);
            for (int position = 0; position < values.Count; ++position)
            {
                writer.Line("case ", values[position], ": return ", Number(position), ";");
            }

            writer.Line("default: return -1;");
            Close(writer, ref depth, blank: false);
            Close(writer, ref depth, blank: false);
        }

        /// <summary>
        /// The first distinct values of an enum, as casts, because a name can be obsolete.
        /// </summary>
        private static List<string> EnumValues(INamedTypeSymbol enumeration)
        {
            List<string> values = new List<string>();
            foreach (IFieldSymbol field in enumeration.GetMembers().OfType<IFieldSymbol>())
            {
                if (!field.HasConstantValue)
                {
                    continue;
                }

                string constant = Convert.ToString(
                    field.ConstantValue,
                    CultureInfo.InvariantCulture
                );
                string suffix = field.ConstantValue switch
                {
                    ulong _ => "UL",
                    long _ => "L",
                    _ => string.Empty,
                };
                // The literal 9223372036854775808L does not exist, so the negated form does not either.
                string value = field.ConstantValue is long.MinValue
                    ? "long.MinValue"
                    : constant + suffix;
                string cast = "unchecked((" + Name(enumeration) + ")(" + value + "))";
                if (!values.Contains(cast))
                {
                    values.Add(cast);
                }

                if (values.Count == MaxEnumNames)
                {
                    break;
                }
            }

            return values;
        }

        private static string CodecSource(ITypeSymbol type, List<INamedTypeSymbol> enums)
        {
            switch (Classify(type, out ITypeSymbol element))
            {
                case Kind.Scalar:
                    return "context.Scalar<" + Name(type) + ">()";
                case Kind.Converted:
                    return "context.Converted<" + Name(type) + ">()";
                case Kind.Contract:
                    return "context.Contract<" + Name(type) + ">()";
                case Kind.Nullable:
                    return "context.Nullable(" + CodecSource(element, enums) + ")";
                case Kind.Array:
                    return "context.Array(" + CodecSource(element, enums) + ")";
                case Kind.List:
                    return "context.List(" + CodecSource(element, enums) + ")";
                case Kind.Enum:
                    INamedTypeSymbol enumeration = (INamedTypeSymbol)type;
                    int index = enums.FindIndex(known =>
                        SymbolEqualityComparer.Default.Equals(known, enumeration)
                    );
                    if (index < 0)
                    {
                        index = enums.Count;
                        enums.Add(enumeration);
                    }

                    return "context.Enumeration(new "
                        + Name(type)
                        + "[] { "
                        + string.Join(", ", EnumValues(enumeration))
                        + " }, IndexOf"
                        + Number(index)
                        + ")";
                default:
                    throw new InvalidOperationException(Name(type));
            }
        }

        private static Kind Classify(ITypeSymbol type, out ITypeSymbol element)
        {
            element = null;
            switch (type.SpecialType)
            {
                case SpecialType.System_Boolean:
                case SpecialType.System_Byte:
                case SpecialType.System_SByte:
                case SpecialType.System_Int16:
                case SpecialType.System_UInt16:
                case SpecialType.System_Int32:
                case SpecialType.System_UInt32:
                case SpecialType.System_Int64:
                case SpecialType.System_UInt64:
                case SpecialType.System_Single:
                case SpecialType.System_Double:
                case SpecialType.System_Decimal:
                case SpecialType.System_Char:
                case SpecialType.System_String:
                case SpecialType.System_DateTime:
                    return Kind.Scalar;
            }

            if (type is IArrayTypeSymbol array)
            {
                element = array.ElementType;
                if (array.Rank != 1)
                {
                    return Kind.Unsupported;
                }

                return element.SpecialType == SpecialType.System_Byte ? Kind.Scalar : Kind.Array;
            }

            if (!(type is INamedTypeSymbol named) || type.TypeKind == TypeKind.Error)
            {
                return Kind.Unsupported;
            }

            if (named.TypeKind == TypeKind.Enum)
            {
                return Kind.Enum;
            }

            if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            {
                element = named.TypeArguments[0];
                return Kind.Nullable;
            }

            string name = named.OriginalDefinition.ToDisplayString();
            if (string.Equals(name, "System.Collections.Generic.List<T>", StringComparison.Ordinal))
            {
                element = named.TypeArguments[0];
                return Kind.List;
            }

            if (FindAttribute(named, AttributeName) != null)
            {
                return Kind.Contract;
            }

            return SystemScalars.Contains(name) ? Kind.Scalar
                : ConvertedTypes.Contains(name) ? Kind.Converted
                : Kind.Unsupported;
        }

        private static string KeywordOf(INamedTypeSymbol type)
        {
            if (type.TypeKind == TypeKind.Interface)
            {
                return "interface";
            }

            string kind = type.IsValueType ? "struct" : "class";
            return !IsRecord(type) ? kind
                : type.IsValueType ? "record struct"
                : "record";
        }

        private static bool IsRecord(INamedTypeSymbol type)
        {
            return type.DeclaringSyntaxReferences.Any(reference =>
                reference.GetSyntax() is RecordDeclarationSyntax
            );
        }

        private static AttributeData FindAttribute(ISymbol symbol, string fullName)
        {
            return symbol
                .GetAttributes()
                .FirstOrDefault(attribute =>
                    string.Equals(
                        attribute.AttributeClass?.ToDisplayString(),
                        fullName,
                        StringComparison.Ordinal
                    )
                );
        }

        private static bool IsJsonAttribute(AttributeData attribute)
        {
            for (
                INamedTypeSymbol current = attribute.AttributeClass;
                current != null;
                current = current.BaseType
            )
            {
                if (
                    string.Equals(
                        current.ToDisplayString(),
                        Annotations + "JsonAttribute",
                        StringComparison.Ordinal
                    )
                )
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether naming the symbol is an error that generated code cannot suppress.</summary>
        private static bool IsObsoleteError(ISymbol symbol)
        {
            AttributeData obsolete = FindAttribute(symbol, "System.ObsoleteAttribute");
            return obsolete != null
                && obsolete.ConstructorArguments.Any(argument => argument.Value is true);
        }

        private static void Open(Writer writer, string header, ref int depth)
        {
            writer.Line(header + Writer.Open);
            writer.Indent();
            ++depth;
        }

        private static void Close(Writer writer, ref int depth, bool blank = true)
        {
            writer.Outdent();
            writer.Line("}");
            --depth;
            if (blank)
            {
                writer.Blank();
            }
        }

        private enum Kind
        {
            Unsupported = 0,
            Scalar = 1,
            Converted = 2,
            Contract = 3,
            Nullable = 4,
            Array = 5,
            List = 6,
            Enum = 7,
        }

        private sealed class Member
        {
            internal string Name { get; set; }

            internal string JsonName { get; set; }

            internal int Order { get; set; }

            internal ITypeSymbol Type { get; set; }

            internal bool IsField { get; set; }

            internal bool IsCollection { get; set; }

            internal bool ReadOnly { get; set; }

            internal bool Included { get; set; }

            internal bool Ignored { get; set; }
        }

        private sealed class Model
        {
            internal INamedTypeSymbol Contract { get; }

            internal List<Member> Members { get; } = new List<Member>();

            /// <summary>The contracts this one holds, each with the member that holds it.</summary>
            internal Dictionary<INamedTypeSymbol, ISymbol> References { get; } =
                new Dictionary<INamedTypeSymbol, ISymbol>(SymbolEqualityComparer.Default);

            /// <summary>Why the type gets no codec, or <c>null</c> when it gets one.</summary>
            internal string Refusal { get; private set; }

            internal Location RefusedAt { get; private set; }

            private readonly Compilation _compilation;

            private Model(INamedTypeSymbol contract, Compilation compilation)
            {
                Contract = contract;
                _compilation = compilation;
            }

            internal static Model Create(
                INamedTypeSymbol contract,
                Compilation compilation,
                bool hasCodec = false
            )
            {
                Model model = new Model(contract, compilation);
                string refusal = model.RefuseType()
                    ?? (
                        hasCodec || contract.GetMembers(Codec).IsEmpty
                            ? null
                            : "it declares a member named " + Codec
                    );
                if (refusal != null)
                {
                    model.Refuse(contract, refusal);
                    return model;
                }

                foreach (ISymbol symbol in contract.GetMembers())
                {
                    if (symbol is IPropertySymbol property)
                    {
                        model.Add(property);
                    }
                }

                foreach (ISymbol symbol in contract.GetMembers())
                {
                    if (symbol is IFieldSymbol field)
                    {
                        model.Add(field);
                    }
                    else if (symbol is IEventSymbol declared && model.IncludesHiddenField(declared))
                    {
                        model.RefuseHiddenField(declared);
                    }
                }

                return model;
            }

            private static bool TryApply(AttributeData attribute, Member member)
            {
                switch (attribute.AttributeClass.ToDisplayString())
                {
                    case Annotations + "JsonIncludeAttribute":
                        return true;
                    case Annotations + "JsonPropertyNameAttribute":
                        member.JsonName = attribute.ConstructorArguments[0].Value as string;
                        return member.JsonName != null;
                    case Annotations + "JsonPropertyOrderAttribute":
                        member.Order = attribute.ConstructorArguments[0].Value is int order
                            ? order
                            : 0;
                        return true;
                    case Annotations + "JsonIgnoreAttribute":
                        const int Always = 1;
                        member.Ignored = true;
                        return attribute.NamedArguments.All(argument =>
                            argument.Value.Value is int condition && condition == Always
                        );
                    default:
                        return false;
                }
            }

            private static bool IsRequired(ISymbol symbol)
            {
                foreach (SyntaxReference reference in symbol.DeclaringSyntaxReferences)
                {
                    // A field's own syntax is its declarator, two levels below the modifiers.
                    MemberDeclarationSyntax declaration = reference
                        .GetSyntax()
                        .FirstAncestorOrSelf<MemberDeclarationSyntax>();
                    if (
                        declaration != null
                        && declaration.Modifiers.Any(modifier =>
                            string.Equals(modifier.ValueText, "required", StringComparison.Ordinal)
                        )
                    )
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>Keeps the first reason, which is the first one to fix.</summary>
            internal void Refuse(ISymbol at, string reason)
            {
                if (Refusal != null)
                {
                    return;
                }

                Refusal = reason;
                Location location = at.Locations.FirstOrDefault(candidate => candidate.IsInSource);
                RefusedAt = location ?? Contract.Locations.FirstOrDefault() ?? Location.None;
            }

            private string RefuseType()
            {
                if (_compilation.GetTypeByMetadataName(Annotations + "JsonConverter") == null)
                {
                    return "its assembly does not reference System.Text.Json";
                }

                for (
                    INamedTypeSymbol current = Contract;
                    current != null;
                    current = current.ContainingType
                )
                {
                    if (0 < current.TypeParameters.Length)
                    {
                        return "generic types are not supported";
                    }

                    if (IsObsoleteError(current))
                    {
                        return "'" + current.Name + "' is marked obsolete as an error";
                    }
                }

                if (TypeNaming.TryFindUnnameable(Contract, _compilation, out ITypeSymbol hidden))
                {
                    return "startup code cannot name '"
                        + hidden.Name
                        + "', so make it internal or public";
                }

                if (!WProtoGenerator.IsPartialEverywhere(Contract))
                {
                    return "it and every type that contains it must be partial";
                }

                if (IsRecord(Contract))
                {
                    return "records are not supported";
                }

                if (Contract.IsStatic || Contract.IsAbstract || Contract.IsRefLikeType)
                {
                    return "static, abstract and ref types are not supported";
                }

                if (
                    !Contract.IsValueType
                    && Contract.BaseType?.SpecialType != SpecialType.System_Object
                )
                {
                    return "it has a base class, and inherited members are not supported";
                }

                foreach (INamedTypeSymbol implemented in Contract.AllInterfaces)
                {
                    string name = implemented.OriginalDefinition.ToDisplayString();
                    if (CallbackInterfaces.Contains(name))
                    {
                        return implemented.Name + " callbacks are not supported";
                    }

                    if (
                        implemented.SpecialType == SpecialType.System_Collections_IEnumerable
                        || name.StartsWith(
                            "System.Collections.Generic.IAsyncEnumerable<",
                            StringComparison.Ordinal
                        )
                    )
                    {
                        return "it is a collection, which System.Text.Json writes as an array";
                    }
                }

                foreach (AttributeData attribute in Contract.GetAttributes())
                {
                    if (IsJsonAttribute(attribute))
                    {
                        return "[" + attribute.AttributeClass.Name + "] is not supported";
                    }
                }

                return RefuseConstructors();
            }

            private string RefuseConstructors()
            {
                bool usable = Contract.IsValueType;
                foreach (IMethodSymbol constructor in Contract.InstanceConstructors)
                {
                    if (constructor.GetAttributes().Any(IsJsonAttribute))
                    {
                        return "[JsonConstructor] is not supported";
                    }

                    if (0 < constructor.Parameters.Length)
                    {
                        continue;
                    }

                    if (IsObsoleteError(constructor))
                    {
                        return "its parameterless constructor is marked obsolete as an error";
                    }

                    usable = usable || constructor.DeclaredAccessibility == Accessibility.Public;
                }

                return usable ? null : "it has no public parameterless constructor";
            }

            private void Add(IPropertySymbol property)
            {
                if (property.IsStatic || property.IsIndexer)
                {
                    return;
                }

                bool included =
                    FindAttribute(property, Annotations + "JsonIncludeAttribute") != null;
                bool canRead =
                    property.GetMethod != null
                    && (
                        included || property.GetMethod.DeclaredAccessibility == Accessibility.Public
                    );
                bool canWrite =
                    property.SetMethod != null
                    && (
                        included || property.SetMethod.DeclaredAccessibility == Accessibility.Public
                    );
                Member member = Describe(property, property.Type, included, canRead || canWrite);
                if (member == null)
                {
                    return;
                }

                member.ReadOnly = !canWrite;
                if (!member.Ignored)
                {
                    string refusal =
                        0 < property.ExplicitInterfaceImplementations.Length
                            ? "implements an interface explicitly"
                        : !canRead ? "has no getter that System.Text.Json would call"
                        : canWrite && property.SetMethod.IsInitOnly ? "is init-only"
                        : property.RefKind != RefKind.None ? "returns by reference"
                        : IsObsoleteError(property.GetMethod)
                        || (canWrite && IsObsoleteError(property.SetMethod))
                            ? "is marked obsolete as an error"
                        : null;
                    if (refusal != null)
                    {
                        Refuse(property, "'" + property.Name + "' " + refusal);
                        return;
                    }
                }

                Members.Add(member);
            }

            private void Add(IFieldSymbol field)
            {
                if (field.IsStatic || field.IsConst)
                {
                    return;
                }

                bool included = FindAttribute(field, Annotations + "JsonIncludeAttribute") != null;
                if (field.IsImplicitlyDeclared)
                {
                    if (included)
                    {
                        RefuseHiddenField(field.AssociatedSymbol ?? field);
                    }

                    return;
                }

                bool visible = included || field.DeclaredAccessibility == Accessibility.Public;
                Member member = Describe(field, field.Type, included, visible);
                if (member != null)
                {
                    member.IsField = true;
                    member.ReadOnly = field.IsReadOnly;
                    Members.Add(member);
                }
            }

            /// <summary>
            /// Refuses the field that the compiler makes for a member, because System.Text.Json writes it
            /// under the name that the compiler gave it.
            /// </summary>
            private void RefuseHiddenField(ISymbol owner)
            {
                Refuse(owner, "'" + owner.Name + "' has [JsonInclude] on its hidden field");
            }

            /// <summary>
            /// Whether <c>[field: JsonInclude]</c> is on an event. Roslyn keeps the attributes of that
            /// field out of the public symbols, so this reads the syntax.
            /// </summary>
            private bool IncludesHiddenField(IEventSymbol declared)
            {
                if (declared.IsStatic)
                {
                    return false;
                }

                foreach (SyntaxReference reference in declared.DeclaringSyntaxReferences)
                {
                    SyntaxNode syntax = reference.GetSyntax();
                    EventFieldDeclarationSyntax declaration =
                        syntax.FirstAncestorOrSelf<EventFieldDeclarationSyntax>();
                    if (declaration == null)
                    {
                        continue;
                    }

                    foreach (AttributeListSyntax list in declaration.AttributeLists)
                    {
                        if (
                            list.Target != null
                            && list.Target.Identifier.IsKind(SyntaxKind.FieldKeyword)
                            && list.Attributes.Any(IsJsonInclude)
                        )
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            private bool IsJsonInclude(AttributeSyntax attribute)
            {
                return string.Equals(
                    _compilation
                        .GetSemanticModel(attribute.SyntaxTree)
                        .GetTypeInfo(attribute)
                        .Type?.ToDisplayString(),
                    Annotations + "JsonIncludeAttribute",
                    StringComparison.Ordinal
                );
            }

            /// <summary>
            /// Reads what is common to properties and fields.
            /// </summary>
            /// <returns><c>null</c> when the member has no JSON or the type was refused.</returns>
            private Member Describe(ISymbol symbol, ITypeSymbol type, bool included, bool visible)
            {
                if (IsRequired(symbol))
                {
                    Refuse(symbol, "'" + symbol.Name + "' is required");
                    return null;
                }

                if (!visible)
                {
                    return null;
                }

                Member member = new Member
                {
                    Name = symbol.Name,
                    Type = type,
                    Included = included,
                };
                foreach (AttributeData attribute in symbol.GetAttributes().Where(IsJsonAttribute))
                {
                    if (!TryApply(attribute, member))
                    {
                        Refuse(
                            symbol,
                            "["
                                + attribute.AttributeClass.Name
                                + "] on '"
                                + symbol.Name
                                + "' is not supported"
                                + (member.Ignored ? " with a condition" : string.Empty)
                        );
                        return null;
                    }
                }

                if (member.Ignored)
                {
                    return member;
                }

                if (IsObsoleteError(symbol))
                {
                    Refuse(symbol, "'" + symbol.Name + "' is marked obsolete as an error");
                    return null;
                }

                Kind kind = Classify(type, out _);
                member.IsCollection = kind == Kind.Array || kind == Kind.List;
                return Accept(symbol, type) ? member : null;
            }

            /// <summary>Refuses the contract when a part of a member's type has no codec.</summary>
            private bool Accept(ISymbol symbol, ITypeSymbol type)
            {
                Kind kind = Classify(type, out ITypeSymbol element);
                string reason = null;
                if (kind == Kind.Unsupported)
                {
                    reason = "has the unsupported type ";
                }
                else if (IsObsoleteError(type))
                {
                    reason = "uses a type that is marked obsolete as an error: ";
                }
                else if (type.MetadataName.StartsWith("<", StringComparison.Ordinal))
                {
                    reason = "uses a type that only its own file can name: ";
                }
                else if (kind == Kind.Enum && type.GetAttributes().Any(IsJsonAttribute))
                {
                    reason = "uses an enum that has its own JSON attribute: ";
                }

                if (reason != null)
                {
                    Refuse(symbol, "'" + symbol.Name + "' " + reason + TypeNaming.Display(type));
                    return false;
                }

                if (kind == Kind.Contract)
                {
                    INamedTypeSymbol reference = (INamedTypeSymbol)type;
                    if (!References.ContainsKey(reference))
                    {
                        References.Add(reference, symbol);
                    }
                }

                return element == null || kind == Kind.Scalar || Accept(symbol, element);
            }
        }
    }
}
