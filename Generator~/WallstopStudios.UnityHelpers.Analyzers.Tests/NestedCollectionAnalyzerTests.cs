// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.IO;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;
    using NUnit.Framework;

    /// <summary>
    /// Pins the nesting Unity drops without a message, and -- with more of the suite -- the far
    /// larger set of declarations that merely look like it and must stay quiet.
    /// </summary>
    /// <remarks>
    /// The negatives carry the weight. The whole point of resolving the nesting through the
    /// symbol's serialized fields rather than matching its syntax is that
    /// <c>SerializableDictionary&lt;string, SerializableList&lt;int&gt;&gt;</c> and
    /// <c>SerializableDictionary&lt;string, List&lt;int&gt;&gt;</c> differ by one identifier and by
    /// whether the asset saves anything at all (#548).
    /// </remarks>
    [TestFixture]
    public sealed class NestedCollectionAnalyzerTests
    {
        private const string DiagnosticId = "WUH002";

        /// <summary>
        /// Just enough of UnityEngine for the gate this analyzer applies, declared here so the
        /// fixtures are hermetic.
        /// </summary>
        private const string UnityStub =
            @"namespace UnityEngine
              {
                  using System;

                  [AttributeUsage(AttributeTargets.Field)]
                  public sealed class SerializeField : Attribute { }

                  public class Object { }
                  public class Component : Object { }
                  public class MonoBehaviour : Component { }
                  public class ScriptableObject : Object { }
                  public sealed class Sprite : Object { }
              }";

        /// <summary>
        /// The adapters, reduced to the fields Unity actually serializes.
        /// </summary>
        /// <remarks>
        /// The generic plumbing is reproduced exactly where it matters and nowhere else: the
        /// two-argument dictionary passes its value type through as the array element, which is the
        /// substitution that makes the nesting invisible at the declaration.
        /// <see cref="TheStubbedAdaptersMatchTheOnesThePackageShips"/> reads the real sources and
        /// fails when that stops being true.
        /// </remarks>
        private const string PackageAdapters =
            @"namespace WallstopStudios.UnityHelpers.Core.DataStructure.Adapters
              {
                  using System;
                  using System.Collections.Generic;
                  using UnityEngine;

                  [Serializable]
                  public abstract class SerializableDictionaryBase<TKey, TValue, TValueCache>
                  {
                      [SerializeField] protected internal TKey[] _keys;
                      [SerializeField] protected internal TValueCache[] _values;
                  }

                  [Serializable]
                  public class SerializableDictionary<TKey, TValue>
                      : SerializableDictionaryBase<TKey, TValue, TValue> { }

                  [Serializable]
                  public class SerializableHashSet<T>
                  {
                      [SerializeField] protected internal T[] _items;
                  }

                  [Serializable]
                  public sealed class SerializableList<T>
                  {
                      [SerializeField] private List<T> _items = new List<T>();
                  }
              }";

        private static string ReadShipped(string directory, string fileName)
        {
            string path = Path.Combine(directory, fileName);
            Assert.IsTrue(File.Exists(path), $"expected the shipped adapter at {path}");
            return File.ReadAllText(path);
        }

        private static string FindRepositoryRoot()
        {
            DirectoryInfo directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Runtime")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException(
                "Could not find the repository root above the test directory"
            );
        }

        private static Diagnostic Single(string body)
        {
            ImmutableArray<Diagnostic> reported = Analyze(body);
            Assert.AreEqual(1, reported.Length, "Expected exactly one diagnostic");
            return reported[0];
        }

        private static ImmutableArray<Diagnostic> Analyze(string body)
        {
            return Analyze(body, ReportDiagnostic.Default);
        }

        private static ImmutableArray<Diagnostic> Analyze(string body, ReportDiagnostic reportedAs)
        {
            return Analyze(body, reportedAs, "UnityEngine.MonoBehaviour");
        }

        private static ImmutableArray<Diagnostic> AnalyzeWithSymbols(
            string body,
            params string[] symbols
        )
        {
            return Analyze(body, ReportDiagnostic.Default, "UnityEngine.MonoBehaviour", symbols);
        }

        private static ImmutableArray<Diagnostic> AnalyzeInPlainClass(string body)
        {
            return Analyze(body, ReportDiagnostic.Default, null);
        }

        /// <summary>
        /// Compiles <paramref name="body"/> and runs the analyzer over it.
        /// </summary>
        /// <param name="body">Members of a class in namespace <c>Consumer</c>.</param>
        /// <param name="reportedAs">
        /// What the compilation says about the diagnostic -- <see cref="ReportDiagnostic.Default"/>
        /// for a consumer who configures nothing, or anything else for the ruleset /
        /// <c>.editorconfig</c> entry they would write.
        /// </param>
        /// <param name="baseType">Base of the containing class, or null for a plain class.</param>
        /// <returns>Everything the analyzer reported.</returns>
        private static ImmutableArray<Diagnostic> Analyze(
            string body,
            ReportDiagnostic reportedAs,
            string baseType,
            IEnumerable<string> preprocessorSymbols = null
        )
        {
            string declaration =
                baseType == null ? "public class Subject" : $"public class Subject : {baseType}";
            string source =
                "using System;\n"
                + "using System.Collections.Generic;\n"
                + "using UnityEngine;\n"
                + "using SF = UnityEngine.SerializeField;\n"
                + "using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;\n"
                + "namespace Consumer { "
                + declaration
                + " { "
                + body
                + " } }\n"
                + UnityStub
                + "\n"
                + PackageAdapters;

            List<MetadataReference> references = new List<MetadataReference>();
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                {
                    references.Add(MetadataReference.CreateFromFile(assembly.Location));
                }
            }

            CSharpCompilation compilation = CSharpCompilation.Create(
                "ConsumerAssembly",
                new[]
                {
                    CSharpSyntaxTree.ParseText(
                        source,
                        new CSharpParseOptions(
                            LanguageVersion.CSharp9,
                            preprocessorSymbols: preprocessorSymbols
                        )
                    ),
                },
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary
                ).WithSpecificDiagnosticOptions(
                    ImmutableDictionary<string, ReportDiagnostic>.Empty.Add(
                        DiagnosticId,
                        reportedAs
                    )
                )
            );

            ImmutableArray<Diagnostic> compileErrors = compilation
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToImmutableArray();
            Assert.IsEmpty(
                compileErrors.Select(diagnostic => diagnostic.ToString()).ToArray(),
                "The fixture must compile"
            );

            return compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new NestedCollectionAnalyzer())
                )
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
        }

        [Test]
        public void ADictionaryWithACollectionValueIsReported()
        {
            Diagnostic reported = Single(
                @"[SerializeField] private SerializableDictionary<string, List<int>> _map;"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
            string message = reported.GetMessage();
            StringAssert.Contains("_map", message);
            StringAssert.Contains("List<int>", message);
            StringAssert.Contains("SerializableList", message);
        }

        [TestCase("List<List<int>>", TestName = "AListOfLists")]
        [TestCase("int[][]", TestName = "AJaggedArray")]
        [TestCase("List<int>[]", TestName = "AnArrayOfLists")]
        [TestCase("List<int[]>", TestName = "AListOfArrays")]
        [TestCase("SerializableHashSet<List<int>>", TestName = "ASetOfLists")]
        [TestCase("SerializableList<int[]>", TestName = "AWrappedListOfArrays")]
        [TestCase(
            "SerializableDictionary<List<int>, string>",
            TestName = "ADictionaryWithACollectionKey"
        )]
        [TestCase(
            "SerializableDictionary<string, SerializableDictionary<string, List<int>>>",
            TestName = "NestingReachedThroughTwoAdapters"
        )]
        public void EveryShapeUnityFlattensIsReported(string declaredType)
        {
            Diagnostic reported = Single($"[SerializeField] private {declaredType} _field;");

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.Contains("_field", reported.GetMessage());
        }

        [TestCase("int[,] _grid;", "multi-dimensional array", TestName = "AMultiDimensionalArray")]
        [TestCase("Dictionary<string, int> _map;", "dictionary", TestName = "ARawDictionary")]
        [TestCase(
            "SortedDictionary<string, int> _map;",
            "dictionary",
            TestName = "ASortedDictionary"
        )]
        [TestCase(
            "IDictionary<string, int> _map;",
            "dictionary",
            TestName = "ADictionaryInterface"
        )]
        [TestCase("HashSet<int> _set;", "set", TestName = "ARawSet")]
        [TestCase("SortedSet<int> _set;", "set", TestName = "ASortedSet")]
        [TestCase("ISet<int> _set;", "set", TestName = "ASetInterface")]
        [TestCase("Action _callback;", "delegate", TestName = "ADelegate")]
        [TestCase("Func<int, int> _callback;", "delegate", TestName = "AGenericDelegate")]
        [TestCase("int? _optional;", "Nullable", TestName = "ANullable")]
        [TestCase("System.Collections.Hashtable _map;", "dictionary", TestName = "AHashtable")]
        [TestCase(
            "System.Collections.SortedList _map;",
            "dictionary",
            TestName = "ANonGenericSortedList"
        )]
        public void EveryShapeUnityDoesNotSerializeIsReported(string declaration, string reason)
        {
            Diagnostic reported = Single($"[SerializeField] private {declaration}");

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.Contains("_", reported.GetMessage());
            StringAssert.Contains(reason, reported.GetMessage());
        }

        [TestCase("int?[] _values;", "Nullable", TestName = "AnArrayOfNullable")]
        [TestCase("List<int?> _values;", "Nullable", TestName = "AListOfNullable")]
        [TestCase(
            "Dictionary<string, int>[] _maps;",
            "dictionary",
            TestName = "AnArrayOfDictionaries"
        )]
        [TestCase("List<Action> _callbacks;", "delegate", TestName = "AListOfDelegates")]
        [TestCase("List<int[,]> _grids;", "multi-dimensional array", TestName = "AListOfGrids")]
        public void UnsupportedShapesInsideACollectionAreReported(string declaration, string reason)
        {
            Diagnostic reported = Single($"[SerializeField] private {declaration}");

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.Contains(reason, reported.GetMessage());
        }

        [Test]
        public void ASerializableDictionarySubclassIsReported()
        {
            Assert.IsNotEmpty(
                Analyze(
                    @"[Serializable] public sealed class DictionaryWrapper : Dictionary<string, int> { }
                      [SerializeField] private DictionaryWrapper _map;"
                ),
                "a subclass is not the exact Dictionary<TKey, TValue> Unity 6.6 serializes"
            );
        }

        [Test]
        public void RawDictionariesAreVersionAware()
        {
            const string declaration = "[SerializeField] private Dictionary<string, int> _map;";
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(declaration, "UNITY_6000_5_OR_NEWER"),
                "Unity 6.5 and older drop a raw dictionary"
            );
            Assert.IsEmpty(
                AnalyzeWithSymbols(declaration, "UNITY_6000_6_OR_NEWER"),
                "Unity 6.6 serializes a raw dictionary behind [SerializeField]"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(declaration),
                "an uncompiled or pre-6.6 consumer still gets the warning"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private System.Collections.Generic.IDictionary<string, int> _map;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "Unity 6.6 serializes the exact Dictionary type, not the interface"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private SortedDictionary<string, int> _map;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "Unity 6.6 does not serialize SortedDictionary"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private List<Dictionary<string, int>> _maps;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "a dictionary inside a collection is still unsupported"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private Dictionary<string, int?> _values;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "Unity 6.6 rejects a Nullable<T> value"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private Dictionary<string, Action> _callbacks;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "Unity 6.6 rejects a delegate value"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private Dictionary<List<int>, int> _byList;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "Unity 6.6 rejects a collection key"
            );
            Assert.IsEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private Dictionary<string, List<int>> _lists;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "Unity 6.6 supports a List<T> value"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private Dictionary<string, List<List<int>>> _nested;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "a nested collection inside a supported dictionary value is still unsupported"
            );
            Assert.IsNotEmpty(
                AnalyzeWithSymbols("public Dictionary<string, int> Map;", "UNITY_6000_6_OR_NEWER"),
                "Unity 6.6 requires [SerializeField] on a dictionary, even a public field"
            );
            Assert.IsEmpty(
                AnalyzeWithSymbols(
                    "[SerializeField] private Dictionary<string, int> _map;",
                    "UNITY_6000_6_OR_NEWER"
                ),
                "an attributed exact dictionary is supported"
            );
        }

        [Test]
        public void RecursiveCollectionShapesTerminate()
        {
            Assert.IsEmpty(
                Analyze(
                    @"[Serializable] public sealed class RecursiveList : List<RecursiveList> { }
                      [SerializeField] private RecursiveList _items;"
                )
            );
        }

        [Test]
        public void UnsupportedShapesRespectTheUnitySerializationGate()
        {
            Assert.IsEmpty(
                Analyze("private Dictionary<string, int> _map;"),
                "a private field with no [SerializeField] never reaches Unity's serializer"
            );
            Assert.IsEmpty(
                Analyze("private int? _optional;"),
                "a private nullable field with no [SerializeField] is not serialized"
            );
            Assert.IsEmpty(
                Analyze("[SerializeField] private static Dictionary<string, int> Shared;"),
                "Unity serializes no static field"
            );
            Assert.IsEmpty(
                Analyze("[NonSerialized] public Dictionary<string, int> Map;"),
                "[NonSerialized] is the author saying so outright"
            );
            Assert.IsEmpty(
                AnalyzeInPlainClass("public Dictionary<string, int> Map;"),
                "a public field on a plain class may never reach Unity at all"
            );
            Assert.IsNotEmpty(
                Analyze("public Dictionary<string, int> Map;"),
                "a public field on a MonoBehaviour certainly does"
            );
        }

        /// <summary>
        /// The wrapper the package ships for exactly this, and the ordinary declarations that
        /// resemble the broken one closely enough to be worth pinning.
        /// </summary>
        [TestCase(
            "SerializableDictionary<string, SerializableList<int>> _map;",
            TestName = "TheWrapperThatFixesIt"
        )]
        [TestCase("SerializableDictionary<string, int> _map;", TestName = "AScalarValue")]
        [TestCase("SerializableHashSet<string> _set;", TestName = "ASetOfScalars")]
        [TestCase("List<int> _list;", TestName = "APlainList")]
        [TestCase("string[] _names;", TestName = "AnArrayOfStrings")]
        [TestCase("List<Sprite> _sprites;", TestName = "AListOfUnityObjects")]
        [TestCase(
            "SerializableDictionary<string, Sprite> _byName;",
            TestName = "ADictionaryOfUnityObjects"
        )]
        public void AnOrdinaryDeclarationIsNotReported(string declaration)
        {
            Assert.IsEmpty(Analyze($"[SerializeField] private {declaration}"));
        }

        /// <summary>
        /// The gate that keeps this off code Unity never serializes.
        /// </summary>
        /// <remarks>
        /// A plain algorithm's <c>List&lt;List&lt;int&gt;&gt;</c> is not a serialization bug, and
        /// reporting it would be simply wrong. Public is decisive only where Unity itself does the
        /// instantiating, which is why the positive here needs a <c>MonoBehaviour</c>.
        /// </remarks>
        [Test]
        public void OnlyFieldsUnityWillSerializeAreReported()
        {
            Assert.IsEmpty(
                Analyze("private List<List<int>> _grid;"),
                "a private field with no [SerializeField] never reaches Unity's serializer"
            );
            Assert.IsEmpty(
                Analyze("[SerializeField] private static List<List<int>> Shared;"),
                "Unity serializes no static field"
            );
            Assert.IsEmpty(
                Analyze("[NonSerialized] public List<List<int>> Grid;"),
                "[NonSerialized] is the author saying so outright"
            );
            Assert.IsEmpty(
                AnalyzeInPlainClass("public List<List<int>> Grid;"),
                "a public field on a plain class may never reach Unity at all"
            );
            Assert.IsNotEmpty(
                Analyze("public List<List<int>> Grid;"),
                "but a public field on a MonoBehaviour certainly does"
            );
        }

        /// <summary>
        /// A public field of a nested <c>[Serializable]</c> type is serialized, and must be walked.
        /// </summary>
        /// <remarks>
        /// A DTO written the ordinary way -- <c>[Serializable]</c> with public fields and no
        /// <c>[SerializeField]</c> anywhere -- is exactly what a dictionary value or a list element
        /// usually is. Gating public fields on "the containing type derives from UnityEngine.Object"
        /// is right at a top-level declaration and wrong one step in, where the walk has already
        /// established that Unity is serializing the type.
        /// </remarks>
        [Test]
        public void APublicFieldOfANestedSerializableTypeIsReported()
        {
            Diagnostic reported = Single(
                @"[Serializable] public sealed class Dto { public List<List<int>> rows; }
                  [SerializeField] private Dto _dto;"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.Contains("_dto", reported.GetMessage());
        }

        [TestCase(
            "SerializableDictionary<string, Dto> _byName;",
            TestName = "ThroughADictionaryValue"
        )]
        [TestCase("SerializableList<Dto> _all;", TestName = "ThroughTheListWrapper")]
        [TestCase("Dto[] _many;", TestName = "ThroughAnArray")]
        [TestCase("List<Dto> _list;", TestName = "ThroughAList")]
        public void NestingInsideAPublicFieldOfADtoIsFoundThroughEveryContainer(string declaration)
        {
            Diagnostic reported = Single(
                @"[Serializable] public sealed class Dto { public List<List<int>> rows; }
                  [SerializeField] private " + declaration
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
        }

        /// <summary>
        /// The relaxation must not leak back out to a top-level public field on a plain class.
        /// </summary>
        [Test]
        public void APublicFieldOfAPlainClassIsStillNotReported()
        {
            Assert.IsEmpty(
                AnalyzeInPlainClass("public List<List<int>> Grid;"),
                "a plain class's public field may never reach Unity's serializer"
            );
            Assert.IsEmpty(
                Analyze(
                    @"[Serializable] public sealed class Dto { public List<List<int>> rows; }
                      [NonSerialized] public Dto Skipped;"
                ),
                "and [NonSerialized] still wins, one level in or not"
            );
        }

        /// <summary>
        /// A type that contains itself must not send the walk round forever.
        /// </summary>
        [Test]
        public void ARecursiveTypeTerminates()
        {
            Assert.IsEmpty(
                Analyze(
                    @"[Serializable] public sealed class Node { [SerializeField] public List<Node> children; }
                      [SerializeField] private List<Node> _roots;"
                )
            );
            Assert.IsNotEmpty(
                Analyze(
                    @"[Serializable] public sealed class Bad { [SerializeField] public List<List<int>> rows; }
                      [SerializeField] private Bad _bad;"
                ),
                "and it must still find the nesting a recursive type reaches"
            );
        }

        /// <summary>
        /// The consumer contract: on by default, so a project that has taken on this package gets
        /// the safety without discovering it, but never able to fail their build.
        /// </summary>
        [Test]
        public void TheDiagnosticIsOnByDefaultSuppressibleAndNeverAboveAWarning()
        {
            DiagnosticDescriptor descriptor =
                new NestedCollectionAnalyzer().SupportedDiagnostics.Single(candidate =>
                    string.Equals(candidate.Id, DiagnosticId, System.StringComparison.Ordinal)
                );

            Assert.IsTrue(
                descriptor.IsEnabledByDefault,
                "a consumer using this package should get the safety without asking for it"
            );
            Assert.AreEqual(
                DiagnosticSeverity.Warning,
                descriptor.DefaultSeverity,
                "a warning is the ceiling; an error would fail a build on a package upgrade"
            );

            const string offending =
                "[SerializeField] private SerializableDictionary<string, List<int>> _map;";

            Assert.IsNotEmpty(
                Analyze(offending, ReportDiagnostic.Default),
                "a consumer who configures nothing must still be told"
            );
            Assert.IsEmpty(
                Analyze(offending, ReportDiagnostic.Suppress),
                "and one who does not want it must be able to turn it off"
            );
        }

        /// <summary>
        /// The stubs above stand in for real shipped code, so they have to keep standing for it.
        /// </summary>
        /// <remarks>
        /// Every positive here runs against the stub. If the shipped dictionary stopped passing its
        /// value type through to the serialized array, or the wrapper stopped holding a
        /// <c>List&lt;T&gt;</c>, this suite would keep passing while the analyzer covered nothing.
        /// </remarks>
        [Test]
        public void TheStubbedAdaptersMatchTheOnesThePackageShips()
        {
            string adapters = Path.Combine(
                FindRepositoryRoot(),
                "Runtime",
                "Core",
                "DataStructure",
                "Adapters"
            );

            string dictionary = ReadShipped(adapters, "SerializableDictionary.cs");
            StringAssert.Contains(
                "protected internal TKey[] _keys",
                dictionary,
                "the key array is what makes a collection-typed key nest"
            );
            StringAssert.Contains(
                "protected internal TValueCache[] _values",
                dictionary,
                "the value array is what makes a collection-typed value nest"
            );
            StringAssert.Contains(
                "SerializableDictionaryBase<TKey, TValue, TValue>",
                dictionary,
                "the two-argument form passing TValue through as the cache is the whole substitution"
            );

            StringAssert.Contains(
                "protected internal T[] _items",
                ReadShipped(adapters, "SerializableHashSet.cs"),
                "the set's element array is what makes a collection-typed element nest"
            );
            StringAssert.Contains(
                "private List<T> _items",
                ReadShipped(adapters, "SerializableList.cs"),
                "the wrapper's whole job is to hold the List the outer collection may not"
            );
        }

        [Test]
        public void AShapeInsideANestedSerializableTypeIsReported()
        {
            Diagnostic reported = Single(
                @"[Serializable] public sealed class Dto { public int? optional; }
                  [SerializeField] private Dto _dto;"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.Contains("_dto", reported.GetMessage());
            StringAssert.Contains("optional", reported.GetMessage());
        }

        [Test]
        public void AnAttributedDictionaryInsideANestedDtoIsQuietOnUnity66()
        {
            Assert.IsEmpty(
                AnalyzeWithSymbols(
                    @"[Serializable] public sealed class Dto
                      {
                          [SerializeField] private Dictionary<string, int> _map;
                      }
                      [SerializeField] private Dto _dto;",
                    "UNITY_6000_6_OR_NEWER"
                )
            );
        }

        [Test]
        public void AnUnattributedDictionaryInsideANestedDtoIsReportedOnUnity66()
        {
            Assert.IsNotEmpty(
                AnalyzeWithSymbols(
                    @"[Serializable] public sealed class Dto
                      {
                          public Dictionary<string, int> map;
                      }
                      [SerializeField] private Dto _dto;",
                    "UNITY_6000_6_OR_NEWER"
                )
            );
        }

        [Test]
        public void AShapeInsideASupportedDictionaryValueIsReportedOnUnity66()
        {
            ImmutableArray<Diagnostic> reported = AnalyzeWithSymbols(
                @"[Serializable] public sealed class Dto { public int? optional; }
                  [SerializeField] private Dictionary<string, Dto> _map;",
                "UNITY_6000_6_OR_NEWER"
            );

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
            StringAssert.Contains("optional", reported[0].GetMessage());
        }

        [Test]
        public void AReadonlyMemberInsideANestedSerializableTypeIsNotReported()
        {
            Assert.IsEmpty(
                Analyze(
                    @"[Serializable] public sealed class Dto
                      {
                          public readonly int? cache;
                          public int count;
                      }
                      [SerializeField] private Dto _dto;"
                )
            );
        }

        [Test]
        public void ANestedCollectionInsideASupportedDictionaryValueIsReportedOnUnity66()
        {
            ImmutableArray<Diagnostic> reported = AnalyzeWithSymbols(
                @"[Serializable] public sealed class Dto { public List<List<int>> rows; }
                  [SerializeField] private Dictionary<string, Dto> _map;",
                "UNITY_6000_6_OR_NEWER"
            );

            Assert.AreEqual(1, reported.Length);
            StringAssert.Contains("rows", reported[0].GetMessage());
        }

        [Test]
        public void SharedDtoSubgraphsAreWalkedOnce()
        {
            System.Text.StringBuilder source = new System.Text.StringBuilder();
            for (int level = 0; level < 6; ++level)
            {
                source.Append("[Serializable] public sealed class D").Append(level).Append(" { ");
                for (int field = 0; field < 20; ++field)
                {
                    source
                        .Append("public D")
                        .Append(level + 1)
                        .Append(" field")
                        .Append(field)
                        .Append("; ");
                }
                source.Append("} ");
            }
            source.Append("[Serializable] public sealed class D6 { public int value; } ");
            source.Append("[SerializeField] private D0 _root;");

            Assert.IsEmpty(Analyze(source.ToString()));
        }

        [Test]
        public void AnAttributedCollectionWithANestedDictionaryIsReportedOnUnity66()
        {
            ImmutableArray<Diagnostic> reported = AnalyzeWithSymbols(
                @"[Serializable] public sealed class Dto
                  {
                      public List<Dictionary<string, int>> maps;
                  }
                  [SerializeField] private Dto _dto;",
                "UNITY_6000_6_OR_NEWER"
            );

            Assert.AreEqual(1, reported.Length);
            StringAssert.Contains("maps", reported[0].GetMessage());
        }

        [Test]
        public void ANestedDictionaryInsideASupportedDictionaryValueIsReportedOnUnity66()
        {
            ImmutableArray<Diagnostic> reported = AnalyzeWithSymbols(
                @"[Serializable] public sealed class Dto
                  {
                      [SerializeField] private Dictionary<string, List<Dictionary<string, int>>> map;
                  }
                  [SerializeField] private Dto _dto;",
                "UNITY_6000_6_OR_NEWER"
            );

            Assert.IsNotEmpty(reported);
            StringAssert.Contains("map", reported[0].GetMessage());
        }

        [Test]
        public void ASerializedAutoPropertyBackingFieldIsReported()
        {
            Diagnostic reported = Single(
                @"[Serializable] public sealed class Dto
                  {
                      [field: SerializeField] public int? Optional { get; set; }
                  }
                  [SerializeField] private Dto _dto;"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.StartsWith("'Optional' is", reported.GetMessage());
        }

        [Test]
        public void ANestedCollectionInADeepMemberNamesTheInnerMember()
        {
            Diagnostic reported = Single(
                @"[Serializable] public sealed class Inner { public List<List<int>> rows; }
                  [Serializable] public sealed class Outer { public Inner child; }
                  [SerializeField] private Outer _outer;"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.Contains("rows", reported.GetMessage());
        }

        [Test]
        public void ASerializedAutoPropertyAliasIsReported()
        {
            Diagnostic reported = Single(
                @"[Serializable] public sealed class Dto
                  {
                      [field: SF] public int? Optional { get; set; }
                  }
                  [SerializeField] private Dto _dto;"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.Contains("Optional", reported.GetMessage());
        }

        [Test]
        public void AGetterOnlySerializedAutoPropertyIsNotReported()
        {
            Assert.IsEmpty(
                Analyze(
                    @"[Serializable] public sealed class Dto
                      {
                          [field: SerializeField] public int? Cache { get; }
                      }
                      [SerializeField] private Dto _dto;"
                )
            );
        }

        [Test]
        public void AStaticSerializedAutoPropertyIsNotReported()
        {
            Assert.IsEmpty(
                Analyze(
                    @"[Serializable] public sealed class Dto
                      {
                          [field: SerializeField] public static int? Cache { get; set; }
                      }
                      [SerializeField] private Dto _dto;"
                )
            );
        }

        [Test]
        public void ANonSerializedAutoPropertyIsNotReported()
        {
            Assert.IsEmpty(
                Analyze(
                    @"[Serializable] public sealed class Dto
                      {
                          [field: SerializeField]
                          [field: NonSerialized]
                          public int? Cache { get; set; }
                      }
                      [SerializeField] private Dto _dto;"
                )
            );
        }

        [Test]
        public void AnUnrelatedSerializeFieldLikeAttributeIsNotReported()
        {
            Assert.IsEmpty(
                Analyze(
                    @"[AttributeUsage(AttributeTargets.Field)] public sealed class MySerializeField : Attribute { }
                      [Serializable] public sealed class Dto
                      {
                          [field: MySerializeField] public int? Optional { get; set; }
                      }
                      [SerializeField] private Dto _dto;"
                )
            );
        }

        [Test]
        public void ATopLevelSerializedAutoPropertyWithANestedCollectionIsReported()
        {
            ImmutableArray<Diagnostic> reported = AnalyzeInPlainClass(
                @"[field: SerializeField] public List<List<int>> Rows { get; set; }"
            );

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
            StringAssert.StartsWith("'Rows' is", reported[0].GetMessage());
        }

        [Test]
        public void ATopLevelSerializedDictionaryAutoPropertyIsNotReportedOnUnity66()
        {
            Assert.IsEmpty(
                AnalyzeWithSymbols(
                    @"[field: SerializeField] public Dictionary<string, int> Map { get; set; }",
                    "UNITY_6000_6_OR_NEWER"
                )
            );
        }

        [Test]
        public void ATopLevelGetterOnlySerializedAutoPropertyIsNotReported()
        {
            Assert.IsEmpty(
                Analyze(@"[field: SerializeField] public List<List<int>> Rows { get; }")
            );
        }

        [Test]
        public void ATopLevelNonSerializedAutoPropertyIsNotReported()
        {
            Assert.IsEmpty(
                Analyze(
                    @"[field: SerializeField]
                      [field: NonSerialized]
                      public List<List<int>> Rows { get; set; }"
                )
            );
        }

        [Test]
        public void AnAbstractSerializedAutoPropertyIsNotReported()
        {
            Assert.IsEmpty(
                Analyze(
                    @"public abstract class BaseDto
                      {
                          [field: SerializeField]
                          public abstract List<List<int>> Rows { get; set; }
                      }"
                )
            );
        }

        [Test]
        public void ANestedExplicitlySerializedFieldIsReportedOnce()
        {
            ImmutableArray<Diagnostic> reported = Analyze(
                @"[Serializable] public sealed class Dto
                  {
                      [SerializeField] private int? optional;
                  }
                  [SerializeField] private Dto _dto;"
            );

            Assert.AreEqual(1, reported.Length);
            StringAssert.StartsWith("'optional' is", reported[0].GetMessage());
        }

        [Test]
        public void AnExplicitlySerializedAutoPropertyInAPlainClassIsStillReported()
        {
            Diagnostic reported = Single(
                @"[field: SerializeField] public List<List<int>> Rows { get; set; }"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
            StringAssert.StartsWith("'Rows' is", reported.GetMessage());
        }

        [Test]
        public void APublicAutoPropertyInAPlainClassIsNotReported()
        {
            Assert.IsEmpty(AnalyzeInPlainClass(@"public List<List<int>> Rows { get; set; }"));
        }
    }
}
