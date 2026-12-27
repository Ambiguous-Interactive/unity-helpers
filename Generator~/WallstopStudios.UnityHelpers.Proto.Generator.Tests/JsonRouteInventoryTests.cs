// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Text;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>
    /// Detects changes to package JSON entry points, declarations and option profiles.
    /// </summary>
    /// <remarks>
    /// Tests/InternalDocs/json-routes.md describes ownership and dispatch. The runtime and
    /// editor workflows verify which codec ran. Source counts alone cannot prove dispatch.
    /// </remarks>
    [TestFixture]
    public sealed class JsonRouteInventoryTests
    {
        private const string DirectoryName = "WallstopStudios.UnityHelpers.Proto.Generator.Tests";
        private const string CatalogName = "JsonRoutes.txt";

        private static readonly HashSet<string> ConverterTargets = RegisteredConverterTargets();

        // Keep checking the public fields of nested models after opting them into generated JSON.
        private static readonly HashSet<string> IndirectModels = new(StringComparer.Ordinal)
        {
            "Editor/Sprites/AnimationCreatorConfig.cs",
            "Editor/Sprites/AnimationSpriteReference.cs",
            "Editor/Tools/UnityMethodAnalyzer/AssemblyReport.cs",
            "Editor/Tools/UnityMethodAnalyzer/MessageData.cs",
            "Editor/Tools/UnityMethodAnalyzer/ReportData.cs",
            "Runtime/Tags/PeriodicEffectDefinition.cs",
        };

        private static string StructSource(string path)
        {
            StructDeclarationSyntax type = CSharpSyntaxTree
                .ParseText(File.ReadAllText(path))
                .GetRoot()
                .DescendantNodes()
                .OfType<StructDeclarationSyntax>()
                .Single();
            return string.Join(
                " ",
                type.DescendantTokens()
                    .Select(token =>
                        string.Equals(
                            token.ValueText,
                            type.Identifier.ValueText,
                            StringComparison.Ordinal
                        )
                            ? "<self>"
                            : token.Text
                    )
            );
        }

        private static HashSet<string> RegisteredConverterTargets()
        {
            string path = Path.Combine(
                ContractMirrorTests.RepositoryRoot(),
                "Runtime",
                "Core",
                "Serialization",
                "JsonConverters",
                "WJsonConverterRegistrations.cs"
            );
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (
                AttributeSyntax attribute in CSharpSyntaxTree
                    .ParseText(File.ReadAllText(path))
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<AttributeSyntax>()
            )
            {
                if (
                    attribute.Name.ToString() is "WJsonConverter" or "WJsonConverterAttribute"
                    && attribute.ArgumentList?.Arguments.First().Expression
                        is TypeOfExpressionSyntax { Type: GenericNameSyntax target }
                )
                {
                    names.Add(target.Identifier.ValueText);
                }
            }
            return names;
        }

        private static string Inventory(string source, bool indirect = false)
        {
            bool mentionsJson = source.Contains("Json", StringComparison.Ordinal);
            if (
                !mentionsJson
                && !indirect
                && !source.Contains("SerializationType", StringComparison.Ordinal)
                && !source.Contains("Serializer", StringComparison.Ordinal)
                && !source.Contains("Converters", StringComparison.Ordinal)
                && !ConverterTargets.Any(name => source.Contains(name, StringComparison.Ordinal))
            )
            {
                return string.Empty;
            }

            /* Read every optional branch, including symbols that this host cannot define.
               Only real directives are removed. Text that resembles one inside a string survives. */
            CSharpParseOptions options = CSharpParseOptions.Default.WithDocumentationMode(
                DocumentationMode.None
            );
            SyntaxTree tree = CSharpSyntaxTree.ParseText(source, options);
            TextChange[] directives = tree.GetRoot()
                .DescendantTrivia()
                .Where(trivia => trivia.IsDirective)
                .Select(trivia => new TextChange(trivia.Span, " "))
                .ToArray();
            if (0 < directives.Length)
            {
                tree = CSharpSyntaxTree.ParseText(tree.GetText().WithChanges(directives), options);
            }

            SortedDictionary<string, int> counts = new(StringComparer.Ordinal);
            SyntaxNode root = tree.GetRoot();
            /* The source check above is only a cheap filter. Comments and literals must not
               make an unrelated binary Serialize call count as JSON. */
            mentionsJson = root.DescendantTokens(descendIntoTrivia: true)
                .Any(token =>
                    token.IsKind(SyntaxKind.IdentifierToken)
                    && token.ValueText.Contains("Json", StringComparison.Ordinal)
                );
            if (mentionsJson && source.Contains("Utf8Json", StringComparison.Ordinal))
            {
                RecordStreamCalls(root, counts);
            }
            if (indirect)
            {
                List<string> fields = new();
                foreach (
                    FieldDeclarationSyntax field in root.DescendantNodes()
                        .OfType<FieldDeclarationSyntax>()
                )
                {
                    if (
                        !field.Modifiers.Any(SyntaxKind.PublicKeyword)
                        || field.Modifiers.Any(SyntaxKind.ConstKeyword)
                        || field.Modifiers.Any(SyntaxKind.StaticKeyword)
                    )
                    {
                        continue;
                    }
                    string owner = ((TypeDeclarationSyntax)field.Parent).Identifier.ValueText;
                    foreach (VariableDeclaratorSyntax variable in field.Declaration.Variables)
                    {
                        fields.Add(
                            owner
                                + "."
                                + variable.Identifier.ValueText
                                + ":"
                                + Compact(field.Declaration.Type)
                        );
                    }
                }
                counts.Add("fields(" + string.Join(",", fields) + ")", 1);
            }
            foreach (
                MethodDeclarationSyntax method in root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
            )
            {
                if (
                    !string.Equals(
                        method.Identifier.ValueText,
                        "AddPackageConverters",
                        StringComparison.Ordinal
                    )
                )
                {
                    continue;
                }
                IEnumerable<string> registrations = method
                    .DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(call =>
                        string.Equals(
                            Compact(call.Expression),
                            "converters.Add",
                            StringComparison.Ordinal
                        )
                    )
                    .Select(call => Compact(call.ArgumentList.Arguments.Single()));
                counts.Add("preset(" + string.Join(",", registrations) + ")", 1);
            }
            foreach (
                ConstructorDeclarationSyntax constructor in root.DescendantNodes()
                    .OfType<ConstructorDeclarationSyntax>()
            )
            {
                if (!constructor.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    continue;
                }

                string[] overrides = constructor
                    .DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(call =>
                        Compact(call.Expression)
                            .EndsWith(".Converters.Insert", StringComparison.Ordinal)
                    )
                    .Select(Compact)
                    .ToArray();
                if (0 < overrides.Length)
                {
                    counts.Add("pinned(" + string.Join(",", overrides) + ")", 1);
                }
            }

            foreach (SyntaxToken token in root.DescendantTokens(descendIntoTrivia: true))
            {
                if (!token.IsKind(SyntaxKind.IdentifierToken))
                {
                    continue;
                }

                string name = token.ValueText;
                if (token.Parent is GenericNameSyntax target && ConverterTargets.Contains(name))
                {
                    /* Record syntax, including parameterized uses. Only the generator knows which
                       concrete types a given compilation can register. */
                    if (!target.IsUnboundGenericName)
                    {
                        string use = "uses(" + Compact(target) + ")";
                        Record(counts, use);
                    }
                    continue;
                }

                if (
                    name
                    is "Serialize"
                        or "Deserialize"
                        or "TryDeserialize"
                        or "SerializeToUtf8Bytes"
                        or "SerializeToDocument"
                        or "SerializeToElement"
                        or "SerializeToNode"
                        or "SerializeAsync"
                        or "DeserializeAsync"
                        or "DeserializeAsyncEnumerable"
                )
                {
                    if (token.Parent.Parent is MemberAccessExpressionSyntax access)
                    {
                        string receiver = Compact(access.Expression);
                        if (
                            receiver is not ("Serializer" or "JsonSerializer")
                            && !receiver.EndsWith(".JsonSerializer", StringComparison.Ordinal)
                            && !receiver.EndsWith(
                                ".UnityHelpers.Core.Serialization.Serializer",
                                StringComparison.Ordinal
                            )
                        )
                        {
                            continue;
                        }
                    }
                    else if (!mentionsJson)
                    {
                        continue;
                    }
                }
                else if (
                    name is not "SerializationType"
                    && !name.Contains("Json", StringComparison.Ordinal)
                )
                {
                    continue;
                }

                if (token.Parent is GenericNameSyntax generic)
                {
                    name = Compact(generic);
                }
                else if (
                    name is "WJsonContract" or "WJsonContractAttribute"
                    && token.Parent.FirstAncestorOrSelf<AttributeSyntax>() is { } attribute
                    && attribute.Name.GetLastToken() == token
                    && attribute.Parent?.Parent is TypeDeclarationSyntax owner
                )
                {
                    name += "(" + owner.Identifier.ValueText + ")";
                }
                else if (
                    name is "WJsonConverter" or "WJsonConverterAttribute" or "JsonConverter"
                    && token.Parent.FirstAncestorOrSelf<AttributeSyntax>()
                        is { ArgumentList: { } pair }
                )
                {
                    name += Compact(pair);
                }

                Record(counts, name);
            }

            return string.Join(
                " ",
                counts.Select(entry => entry.Value == 1 ? entry.Key : entry.Key + "*" + entry.Value)
            );
        }

        private static void Record(SortedDictionary<string, int> counts, string key)
        {
            counts[key] = counts.TryGetValue(key, out int previous) ? previous + 1 : 1;
        }

        private static bool IsStreamType(TypeSyntax type)
        {
            return type is not null
                && Compact(type)
                    is "Utf8JsonWriter"
                        or "Utf8JsonReader"
                        or "System.Text.Json.Utf8JsonWriter"
                        or "System.Text.Json.Utf8JsonReader";
        }

        // Look for explicitly typed streams in the same method. Some files also write XML.
        private static void RecordStreamCalls(SyntaxNode root, SortedDictionary<string, int> counts)
        {
            foreach (
                BaseMethodDeclarationSyntax method in root.DescendantNodes()
                    .OfType<BaseMethodDeclarationSyntax>()
            )
            {
                HashSet<string> streams = new(StringComparer.Ordinal);
                foreach (ParameterSyntax parameter in method.ParameterList.Parameters)
                {
                    if (IsStreamType(parameter.Type))
                    {
                        streams.Add(parameter.Identifier.ValueText);
                    }
                }

                foreach (SyntaxNode node in method.DescendantNodes())
                {
                    if (node is VariableDeclarationSyntax variables && IsStreamType(variables.Type))
                    {
                        foreach (VariableDeclaratorSyntax variable in variables.Variables)
                        {
                            streams.Add(variable.Identifier.ValueText);
                        }
                    }
                    else if (
                        node
                            is DeclarationExpressionSyntax
                            {
                                Designation: SingleVariableDesignationSyntax output
                            } declaration
                        && IsStreamType(declaration.Type)
                    )
                    {
                        streams.Add(output.Identifier.ValueText);
                    }
                    else if (
                        node
                            is InvocationExpressionSyntax
                            {
                                Expression: MemberAccessExpressionSyntax
                                {
                                    Expression: IdentifierNameSyntax receiver,
                                    Name: { } operation
                                }
                            }
                        && streams.Contains(receiver.Identifier.ValueText)
                    )
                    {
                        Record(counts, "stream." + Compact(operation));
                    }
                }
            }
        }

        private static string Compact(SyntaxNode node)
        {
            return string.Concat(node.DescendantTokens().Select(part => part.Text));
        }

        [Test]
        public void ProductionJsonPathsMatchTheReviewedInventory()
        {
            string root = ContractMirrorTests.RepositoryRoot();
            string catalog = Path.Combine(root, "Generator~", DirectoryName, CatalogName);
            string guide = Path.Combine(root, "Tests", "InternalDocs", "json-routes.md");
            HashSet<string> headings = new(File.ReadLines(guide), StringComparer.Ordinal);
            List<string> expected = new();
            string section = null;
            foreach (string line in File.ReadLines(catalog))
            {
                if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    Assert.That(headings, Does.Contain(line), "Missing review section in " + guide);
                    section = line;
                }
                else if (0 < line.Length)
                {
                    Assert.That(section, Is.Not.Null, "Each path needs a documented owner.");
                    expected.Add(line);
                }
            }

            List<string> actual = new();
            foreach (string directory in new[] { "Runtime", "Editor", "Samples~" })
            {
                foreach (
                    string path in Directory.EnumerateFiles(
                        Path.Combine(root, directory),
                        "*.cs",
                        SearchOption.AllDirectories
                    )
                )
                {
                    string relative = Path.GetRelativePath(root, path).SanitizePath();
                    string signals = Inventory(
                        File.ReadAllText(path),
                        IndirectModels.Contains(relative)
                    );
                    if (0 < signals.Length)
                    {
                        actual.Add(relative + " | " + signals);
                    }
                }
            }

            string[] additions = actual.Except(expected, StringComparer.Ordinal).Order().ToArray();
            string[] removals = expected.Except(actual, StringComparer.Ordinal).Order().ToArray();
            Assert.That(expected, Is.Unique, "Duplicate inventory entry");
            Assert.That(actual, Is.Not.Empty);
            Assert.That(
                additions.Length + removals.Length,
                Is.Zero,
                "Classify each change in Tests/InternalDocs/json-routes.md and "
                    + CatalogName
                    + "\nNew or changed\n"
                    + string.Join("\n", additions)
                    + "\nRemoved or replaced\n"
                    + string.Join("\n", removals)
            );
        }

        [Test]
        public void PlayerFixtureMatchesTheOptionalJsonSample()
        {
            string root = ContractMirrorTests.RepositoryRoot();
            string sample = Path.Combine(
                root,
                "Samples~",
                "Serialization - JSON",
                "Scripts",
                "JsonSerializationDemo.cs"
            );
            string player = Path.Combine(
                root,
                "Tests",
                "Runtime",
                "Serialization",
                "WJsonSampleSave.cs"
            );
            Assert.That(StructSource(player), Is.EqualTo(StructSource(sample)));
        }

        [Test]
        public void RepeatedCallsAndRemovedCallsChangeTheSameFile()
        {
            const string start = "class Save { void Write() { ";
            const string end = " } }";
            const string call = "Serializer.JsonSerialize(value);";
            Assert.That(Inventory(start + call + call + end), Is.EqualTo("JsonSerialize*2"));
            Assert.That(Inventory(start + call + end), Is.EqualTo("JsonSerialize"));
            Assert.That(Inventory(start + end), Is.Empty);
            const string imports = "using static System.Text.Json.JsonSerializer; ";
            const string bytes = "SerializeToUtf8Bytes(value);";
            Assert.That(
                Inventory(imports + start + bytes + bytes + end),
                Does.Contain("SerializeToUtf8Bytes*2")
            );
            const string tokens = """
                class Store
                {
                    void Write(Utf8JsonWriter writer)
                    {
                        writer.WriteString("a", x);
                        writer.WriteString("b", y);
                    }
                    void Read(ref Utf8JsonReader reader) { reader.Read(); }
                    void Xml(XmlWriter writer) { writer.WriteString(text); }
                }
                """;
            Assert.That(
                Inventory(tokens),
                Is.EqualTo("Utf8JsonReader Utf8JsonWriter stream.Read stream.WriteString*2")
            );
        }

        [Test]
        public void OptionalPathsAndGenericRootsSurviveConditionalCompilation()
        {
            const string source = """
                #if UNITY_EDITOR
                #if SOME_UNLISTED_OPTION
                class EditorState { void Save() => Serializer.JsonStringify(data); }
                #endif
                #else
                class PlayerState { void Load() => JsonSerializer.Deserialize<List<Save>>(json); }
                #endif
                """;
            Assert.That(
                Inventory(source),
                Is.EqualTo("Deserialize<List<Save>> JsonSerializer JsonStringify")
            );
        }

        [Test]
        public void CommentsAndStringsNeverCreateRoutes()
        {
            const string source = """
                /// <see cref="Serializer.JsonStringify"/>
                class Empty
                {
                    // JsonUtility.FromJson
                    string example = "Serializer.JsonDeserialize(value)";
                    /* [WJsonContract] JsonSerializer.Serialize(value) */
                }
                """;
            Assert.That(Inventory(source), Is.Empty);
            const string binary = "class Wire { void Send() => PbSerializer.Serialize(value); }";
            Assert.That(Inventory(binary), Is.Empty);
            Assert.That(Inventory(source + binary), Is.Empty);
            Assert.That(Inventory(binary + " // Json"), Is.Empty);
            const string mixed = """
                class Mixed
                {
                    void Write()
                    {
                        JsonSerializer.Serialize(value);
                        ProtoBuf.Serializer.NonGeneric.Serialize(stream, value);
                        binaryFormatter.Serialize(stream, value);
                        PbSerializer.Serialize(value);
                    }
                }
                """;
            Assert.That(Inventory(mixed), Is.EqualTo("JsonSerializer Serialize"));
        }

        [Test]
        public void GeneratedTypesAndConverterPairsAreNamed()
        {
            Assert.That(
                Inventory("class WJsonContractAttribute : Attribute { }"),
                Is.EqualTo("WJsonContractAttribute")
            );
            Assert.That(
                Inventory("class Save { Type Field = typeof(WJsonContractAttribute); }"),
                Is.EqualTo("WJsonContractAttribute")
            );
            Assert.That(
                Inventory("[Contracts.WJsonContractAttribute] class Save { }"),
                Is.EqualTo("WJsonContractAttribute(Save)")
            );
            const string source = """
                [assembly: WJsonConverter(typeof(Box<>), typeof(BoxConverter<>))]
                [WJsonContract] public partial class First { }
                [WJsonContract] public partial class Second { }
                """;
            Assert.That(
                Inventory(source),
                Is.EqualTo(
                    "WJsonContract(First) WJsonContract(Second) WJsonConverter(typeof(Box<>),typeof(BoxConverter<>))"
                )
            );
        }

        [Test]
        public void GenericConverterCandidatesAreVisibleWithoutASerializerCall()
        {
            const string source = """
                class Palette : SerializableDictionary<string, Color> { }
                class Values { SerializableNullable<int> value; }
                """;
            Assert.That(
                Inventory(source),
                Is.EqualTo(
                    "uses(SerializableDictionary<string,Color>) uses(SerializableNullable<int>)"
                )
            );
            Assert.That(Inventory("class Data { Dictionary<string, Color> colors; }"), Is.Empty);
        }

        [Test]
        public void IndirectRecordsAndPresetOrderAreTracked()
        {
            const string source = """
                class Data
                {
                    public int count;
                    static Data()
                    {
                        Fast.Converters.Insert(0, new NumberConverter<WrapMode>());
                    }
                    void AddPackageConverters()
                    {
                        converters.Add(Second.Instance);
                        converters.Add(First.Instance);
                    }
                }
                """;
            Assert.That(
                Inventory(source, true),
                Is.EqualTo(
                    "fields(Data.count:int) pinned(Fast.Converters.Insert(0,newNumberConverter<WrapMode>())) preset(Second.Instance,First.Instance)"
                )
            );
        }
    }
}
