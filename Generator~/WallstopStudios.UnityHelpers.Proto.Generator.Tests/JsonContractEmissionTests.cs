// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Globalization;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;
    using NUnit.Framework;

    /// <summary>
    /// Pins which types get generated JSON code, and that every refusal says which member and why.
    /// </summary>
    [TestFixture]
    public sealed class JsonContractEmissionTests
    {
        private const string Registration =
            "WJsonCodecRegistry.TryRegister<global::Consumer.Save>(";

        private const string DiagnosticId = "WJSON001";

        private static IEnumerable<TestCaseData> Refusals()
        {
            (string Name, string Source, string Reason)[] cases =
            {
                (
                    "NotPartial",
                    "[WJsonContract] public class Save { public int A { get; set; } }",
                    "must be partial"
                ),
                (
                    "ContainerNotPartial",
                    "public class Outer { [WJsonContract] public partial class Save { } }",
                    "must be partial"
                ),
                (
                    "Private",
                    "public partial class Outer { [WJsonContract] private partial class Save { } }",
                    "cannot name 'Save'"
                ),
                (
                    "Generic",
                    "[WJsonContract] public partial class Save<T> { public T A { get; set; } }",
                    "generic types"
                ),
                (
                    "InsideGeneric",
                    "public partial class Outer<T> { [WJsonContract] public partial class Save { } }",
                    "generic types"
                ),
                (
                    "Record",
                    "[WJsonContract] public partial record Save { public int A { get; set; } }",
                    "records"
                ),
                (
                    "RecordStruct",
                    "[WJsonContract] public partial record struct Save { public int A { get; set; } }",
                    "records"
                ),
                (
                    "Abstract",
                    "[WJsonContract] public abstract partial class Save { }",
                    "static, abstract and ref"
                ),
                (
                    "Static",
                    "[WJsonContract] public static partial class Save { }",
                    "static, abstract and ref"
                ),
                (
                    "RefStruct",
                    "[WJsonContract] public ref partial struct Save { }",
                    "static, abstract and ref"
                ),
                (
                    "BaseClass",
                    "public class Root { public int R { get; set; } } [WJsonContract] public partial class Save : Root { }",
                    "base class"
                ),
                (
                    "NoConstructor",
                    "[WJsonContract] public partial class Save { public Save(int a) { } }",
                    "parameterless constructor"
                ),
                (
                    "PrivateConstructor",
                    "[WJsonContract] public partial class Save { private Save() { } }",
                    "parameterless constructor"
                ),
                (
                    "PrimaryConstructor",
                    "[WJsonContract] public partial class Save(int a) { public int A => a; }",
                    "parameterless constructor"
                ),
                (
                    "JsonConstructor",
                    "[WJsonContract] public partial class Save { public Save() { } [JsonConstructor] public Save(int a) { } }",
                    "[JsonConstructor]"
                ),
                (
                    "Collection",
                    "[WJsonContract] public partial class Save : IEnumerable<int> { public IEnumerator<int> GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }",
                    "is a collection"
                ),
                (
                    "Callback",
                    "[WJsonContract] public partial class Save : IJsonOnDeserialized { public void OnDeserialized() { } }",
                    "IJsonOnDeserialized callbacks"
                ),
                (
                    "Polymorphic",
                    "[WJsonContract] [JsonDerivedType(typeof(Save), \"s\")] public partial class Save { }",
                    "[JsonDerivedTypeAttribute]"
                ),
                (
                    "TypeConverter",
                    "[WJsonContract] [JsonConverter(typeof(JsonStringEnumConverter))] public partial class Save { }",
                    "[JsonConverterAttribute]"
                ),
                (
                    "TypeNumberHandling",
                    "[WJsonContract] [JsonNumberHandling(JsonNumberHandling.WriteAsString)] public partial struct Save { }",
                    "[JsonNumberHandlingAttribute]"
                ),
                (
                    "MemberConverter",
                    "[WJsonContract] public partial class Save { [JsonConverter(typeof(JsonStringEnumConverter))] public DayOfWeek Day { get; set; } }",
                    "[JsonConverterAttribute] on 'Day'"
                ),
                (
                    "MemberNumberHandling",
                    "[WJsonContract] public partial class Save { [JsonNumberHandling(JsonNumberHandling.WriteAsString)] public int A { get; set; } }",
                    "[JsonNumberHandlingAttribute] on 'A'"
                ),
                (
                    "ExtensionData",
                    "[WJsonContract] public partial class Save { [JsonExtensionData] public Dictionary<string, object> More { get; set; } }",
                    "[JsonExtensionDataAttribute] on 'More'"
                ),
                (
                    "JsonRequired",
                    "[WJsonContract] public partial class Save { [JsonRequired] public int A { get; set; } }",
                    "[JsonRequiredAttribute] on 'A'"
                ),
                (
                    "RequiredProperty",
                    "[WJsonContract] public partial class Save { public required int A { get; set; } }",
                    "'A' is required"
                ),
                (
                    "RequiredField",
                    "[WJsonContract] public partial class Save { public required int A, B; }",
                    "'A' is required"
                ),
                (
                    "ConditionalIgnore",
                    "[WJsonContract] public partial class Save { [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string A { get; set; } }",
                    "[JsonIgnoreAttribute] on 'A' is not supported with a condition"
                ),
                (
                    "NullName",
                    "[WJsonContract] public partial class Save { [JsonPropertyName(null)] public int A { get; set; } }",
                    "[JsonPropertyNameAttribute] on 'A'"
                ),
                (
                    "InitOnly",
                    "[WJsonContract] public partial class Save { public int A { get; init; } }",
                    "'A' is init-only"
                ),
                (
                    "SetOnly",
                    "[WJsonContract] public partial class Save { public int A { set { } } }",
                    "'A' has no getter"
                ),
                (
                    "PrivateGetter",
                    "[WJsonContract] public partial class Save { public int A { private get; set; } }",
                    "'A' has no getter"
                ),
                (
                    "RefReturn",
                    "[WJsonContract] public partial class Save { private int _a; public ref int A => ref _a; }",
                    "'A' returns by reference"
                ),
                (
                    "ObsoleteError",
                    "[WJsonContract] public partial class Save { [Obsolete(\"no\", true)] public int A { get; set; } }",
                    "'A' is marked obsolete as an error"
                ),
                (
                    "Dictionary",
                    "[WJsonContract] public partial class Save { public Dictionary<string, int> Map { get; set; } }",
                    "'Map' has the unsupported type System.Collections.Generic.Dictionary<string, int>"
                ),
                (
                    "Object",
                    "[WJsonContract] public partial class Save { public object Any; }",
                    "'Any' has the unsupported type object"
                ),
                (
                    "Interface",
                    "[WJsonContract] public partial class Save { public IList<int> Any { get; set; } }",
                    "'Any' has the unsupported type"
                ),
                (
                    "Rectangular",
                    "[WJsonContract] public partial class Save { public int[,] Grid { get; set; } }",
                    "'Grid' has the unsupported type"
                ),
                (
                    "NestedInList",
                    "[WJsonContract] public partial class Save { public List<object[]> Any { get; set; } }",
                    "'Any' has the unsupported type object"
                ),
                (
                    "PlainClass",
                    "public class Item { } [WJsonContract] public partial class Save { public Item Held { get; set; } }",
                    "'Held' has the unsupported type Consumer.Item"
                ),
                (
                    "RefusedClass",
                    "[WJsonContract] public class Item { } [WJsonContract] public partial class Save { public Item Held { get; set; } }",
                    "'Held' uses Consumer.Item, which has no generated code either"
                ),
                (
                    "ContainsItself",
                    "[WJsonContract] public partial class Save { public List<Save> Children { get; set; } }",
                    "'Children' lets the type contain itself"
                ),
                (
                    "ContainsItselfThroughAnother",
                    "[WJsonContract] public partial class Item { public Save[] Owners; } [WJsonContract] public partial class Save { public Item Held { get; set; } }",
                    "'Held' lets the type contain itself"
                ),
                (
                    "EnumConverter",
                    "[JsonConverter(typeof(JsonStringEnumConverter))] public enum Kind { A } [WJsonContract] public partial class Save { public Kind Kind { get; set; } }",
                    "'Kind' uses an enum that has its own JSON attribute"
                ),
                (
                    "IncludedBackingField",
                    "[WJsonContract] public partial class Save { [field: JsonInclude] public int Level { get; set; } }",
                    "'Level' has [JsonInclude] on its hidden field"
                ),
                (
                    "IncludedBackingFieldOfAnIgnoredProperty",
                    "[WJsonContract] public partial class Save { [field: JsonInclude, JsonPropertyName(\"level\")] [JsonIgnore] public int Level { get; set; } }",
                    "'Level' has [JsonInclude] on its hidden field"
                ),
                (
                    "IncludedEventField",
                    "[WJsonContract] public partial class Save { [field: JsonInclude] public event Action Changed; }",
                    "'Changed' has [JsonInclude] on its hidden field"
                ),
                (
                    "CodecTypeName",
                    "[WJsonContract] public partial class WJsonGeneratedCodec { public int Level { get; set; } }",
                    "WJsonGeneratedCodec"
                ),
                (
                    "DerivedTypeNameClash",
                    "[WJsonContract] public partial class Save { public int Score { get; set; } public abstract class WJsonGeneratedCodec : WJsonObjectCodec<Save> { } }",
                    "a member named WJsonGeneratedCodec"
                ),
                (
                    "NestedTypeNameClash",
                    "[WJsonContract] public partial class Save { public class WJsonGeneratedCodec { } }",
                    "a member named WJsonGeneratedCodec"
                ),
                (
                    "NameClash",
                    "[WJsonContract] public partial class Save { public int WJsonGeneratedCodec { get; set; } }",
                    "a member named WJsonGeneratedCodec"
                ),
            };
            foreach ((string name, string source, string reason) in cases)
            {
                yield return new TestCaseData(source, reason).SetName("Refuses" + name);
            }
        }

        private static JsonContractCompilation Run(string body, bool withSystemTextJson = true)
        {
            return JsonContractCompilation.Run(
                "namespace Consumer { " + body + " }",
                withSystemTextJson
            );
        }

        private static Diagnostic[] RefusalsIn(JsonContractCompilation result)
        {
            return result
                .Diagnostics.Where(diagnostic =>
                    string.Equals(diagnostic.Id, DiagnosticId, StringComparison.Ordinal)
                )
                .ToArray();
        }

        private static string[] RunAnalyzer(Compilation compilation)
        {
            return Messages(
                compilation
                    .WithAnalyzers(
                        ImmutableArray.Create<DiagnosticAnalyzer>(new JsonContractAnalyzer())
                    )
                    .GetAnalyzerDiagnosticsAsync()
                    .GetAwaiter()
                    .GetResult()
            );
        }

        private static string[] Errors(JsonContractCompilation result)
        {
            return Messages(
                result.Diagnostics.Where(diagnostic =>
                    diagnostic.Severity == DiagnosticSeverity.Error
                )
            );
        }

        private static string[] Messages(IEnumerable<Diagnostic> diagnostics)
        {
            return diagnostics.Select(diagnostic => diagnostic.ToString()).ToArray();
        }

        [Test]
        public void AnAnnotatedPartialTypeIsRegistered()
        {
            JsonContractCompilation result = Run(
                "[WJsonContract] public partial class Save { public int Level { get; set; } }"
            );

            CollectionAssert.IsEmpty(Messages(result.Diagnostics));
            StringAssert.Contains(Registration, result.GeneratedText);
        }

        [Test]
        public void AnAccessorCompilesBesideATypeNamedVar()
        {
            JsonContractCompilation result = Run(
                "public class @var { } [WJsonContract] public partial class Save { "
                    + "private int _value; public int Level { get => _value; set => _value = value; } }"
            );
            CollectionAssert.IsEmpty(Errors(result));
            StringAssert.Contains(Registration, result.GeneratedText);
            result.Load();
        }

        [Test]
        public void ATypeWithoutTheAttributeGetsNothing()
        {
            JsonContractCompilation result = Run(
                "public partial class Save { public object Level { get; set; } }"
            );

            CollectionAssert.IsEmpty(Messages(result.Diagnostics));
            Assert.AreEqual(string.Empty, result.GeneratedText);
        }

        [Test]
        public void OtherAttributesOnHiddenFieldsAreAccepted()
        {
            JsonContractCompilation result = Run(
                "[WJsonContract] public partial class Save { "
                    + "[field: NonSerialized] public int Level { get; set; } "
                    + "[field: NonSerialized] public event Action Changed; "
                    + "[field: JsonInclude] public static event Action Shared; "
                    + "[JsonInclude] public int Count { get; private set; } }"
            );

            CollectionAssert.IsEmpty(RefusalsIn(result));
            StringAssert.Contains(Registration, result.GeneratedText);
        }

        [TestCaseSource(nameof(Refusals))]
        public void RefusesWithAReasonAndNoCode(string source, string reason)
        {
            JsonContractCompilation result = Run(source);

            Diagnostic[] refusals = RefusalsIn(result);
            CollectionAssert.IsNotEmpty(refusals, string.Join("\n", Messages(result.Diagnostics)));
            Assert.IsTrue(
                refusals.Any(refusal =>
                    refusal.GetMessage(CultureInfo.InvariantCulture).Contains(reason)
                ),
                string.Join("\n", Messages(refusals))
            );
            Assert.IsTrue(refusals.All(refusal => refusal.Severity == DiagnosticSeverity.Warning));
            Assert.IsTrue(refusals.All(refusal => refusal.Location.IsInSource));
            StringAssert.DoesNotContain(Registration, result.GeneratedText);
            StringAssert.DoesNotContain("CS", string.Join("\n", Errors(result)));
            CollectionAssert.IsEmpty(RunAnalyzer(result.Updated));
        }

        [Test]
        public void ReportsWhenTheAssemblyDoesNotReferenceSystemTextJson()
        {
            JsonContractCompilation result = Run(
                "[WJsonContract] public partial class Save { public int Level { get; set; } }",
                withSystemTextJson: false
            );

            Assert.AreEqual(string.Empty, result.GeneratedText);
            Assert.IsTrue(
                RefusalsIn(result)
                    .Any(diagnostic =>
                        diagnostic
                            .GetMessage(CultureInfo.InvariantCulture)
                            .Contains("does not reference System.Text.Json")
                    )
            );
        }

        [Test]
        public void AwkwardDeclarationsCompile()
        {
            JsonContractCompilation result = Run(
                "public partial interface IOuter { public partial struct @struct { [WJsonContract] public partial class @class"
                    + " { public @class @new { get => null; } } } }"
                    + " public static partial class Holder { public partial record Row { [WJsonContract] internal partial struct Save"
                    + " { public Save(int a) { @event = a; Kind = default; Tags = null; When = default; }"
                    + " public int @event; internal enum Kinds : ulong { A = ulong.MaxValue, [Obsolete(\"x\", true)] B = 1 }"
                    + " [JsonInclude] internal Kinds Kind; public string[] Tags { readonly get; set; } public DateTime? When; } } }"
            );

            // The first type holds itself, so it is refused; the names still have to be spelled right.
            Assert.AreEqual(
                1,
                RefusalsIn(result).Length,
                string.Join("\n", Messages(result.Diagnostics))
            );
            CollectionAssert.IsEmpty(Errors(result), result.GeneratedText);
            StringAssert.Contains("Holder.Row.Save", result.GeneratedText);
        }

        [Test]
        public void EscapedNamesCompile()
        {
            JsonContractCompilation result = JsonContractCompilation.Run(
                "namespace @namespace.@int { public partial interface IOuter { public partial struct @struct {"
                    + " [WJsonContract] public partial class @class { public int @new { get; set; } public string @base; } } } }"
                    + " [WJsonContract] public partial struct Global { public int A { get; set; } }"
            );

            CollectionAssert.IsEmpty(Messages(result.Diagnostics), result.GeneratedText);
            result.Load();
        }

        [TestCase("public int Added { get; set; }", "it now also has 'Added'")]
        [TestCase("public object Added { get; set; }", "'Added' has the unsupported type object")]
        [TestCase("public int Added;", "it now also has 'Added'")]
        [TestCase("private int _added; public static int Shared { get; set; }", null)]
        public void AMemberFromAnotherGeneratorIsAnError(string member, string change)
        {
            JsonContractCompilation result = Run(
                "[WJsonContract] public partial class Save { public int Level { get; set; } }"
            );
            CollectionAssert.IsEmpty(RunAnalyzer(result.Updated));

            Compilation changed = result.Updated.AddSyntaxTrees(
                CSharpSyntaxTree.ParseText(
                    "namespace Consumer { partial class Save { " + member + " } }"
                )
            );

            string[] errors = RunAnalyzer(changed);
            if (change == null)
            {
                CollectionAssert.IsEmpty(errors);
                return;
            }

            StringAssert.Contains("error WJSON002", errors.Single());
            StringAssert.Contains(change, errors.Single());
        }

        [Test]
        public void PropertiesComeBeforeFields()
        {
            string generated = Run(
                "[WJsonContract] public partial class Save { public int Field; public int Property { get; set; } }"
            ).GeneratedText;

            int property = generated.IndexOf("WJsonMember(\"Property\"", StringComparison.Ordinal);
            int field = generated.IndexOf("WJsonMember(\"Field\"", StringComparison.Ordinal);
            Assert.IsTrue(0 <= property && property < field, generated);
        }

        [Test]
        public void AProtobufContractCanAlsoBeAJsonContract()
        {
            JsonContractCompilation result = JsonContractCompilation.Run(
                "namespace Consumer { [WJsonContract]"
                    + " [WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto.WProtoContract]"
                    + " public partial class Save {"
                    + " [WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto.WProtoMember(1)]"
                    + " public int Level { get; set; } } }"
            );

            CollectionAssert.IsEmpty(Messages(result.Diagnostics));
            CollectionAssert.IsEmpty(RunAnalyzer(result.Updated));
            StringAssert.Contains(Registration, result.GeneratedText);
            StringAssert.Contains("WProto", result.GeneratedText);
            result.Load();
        }

        [Test]
        public void AContractFromAnotherAssemblyIsUsed([Values] bool asReferenceAssembly)
        {
            JsonContractCompilation library = JsonContractCompilation.Run(
                "namespace Library { [WJsonContract] public partial class Item { public int A { get; set; } }"
                    + " [WJsonContract] public class Refused { } }"
            );
            library.Load();

            JsonContractCompilation result = JsonContractCompilation.Run(
                "namespace Consumer { [WJsonContract] public partial class Save { public Library.Item Held { get; set; } }"
                    + " [WJsonContract] public partial class Other { public Library.Refused Held { get; set; } } }",
                library: asReferenceAssembly
                    ? library.ToReferenceAssembly()
                    : library.Updated.ToMetadataReference()
            );

            StringAssert.Contains(Registration, result.GeneratedText);
            string refusal = Messages(result.Diagnostics).Single();
            StringAssert.Contains(
                "'Held' uses Library.Refused, which has no generated code either",
                refusal
            );
        }
    }
}
