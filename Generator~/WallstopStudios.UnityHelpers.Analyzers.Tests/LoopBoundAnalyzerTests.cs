// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;
    using NUnit.Framework;

    /// <summary>
    /// Pins stable bounds and live collection traversal.
    /// </summary>
    [TestFixture]
    public sealed class LoopBoundAnalyzerTests
    {
        private const string DiagnosticId = "WUH019";
        private const string MutableBoundOptionName = "unity_helpers_wuh019_mutable_bound";

        private static ImmutableArray<Diagnostic> Analyze(string body)
        {
            return Analyze(body, ReportDiagnostic.Warn);
        }

        private static ImmutableArray<Diagnostic> Analyze(
            string body,
            ReportDiagnostic reportedAs,
            string additionalSource = "",
            bool mutableBound = false,
            bool treeScoped = false,
            bool? treeOption = null
        )
        {
            string source =
                additionalSource
                + "namespace Consumer { public static class Subject { "
                + body
                + " } }";
            System.Reflection.Assembly binderAssembly =
                typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly;
            Assert.IsNotNull(binderAssembly);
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
                        new CSharpParseOptions(LanguageVersion.CSharp9)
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

            AnalyzerOptions analyzerOptions = new AnalyzerOptions(
                ImmutableArray<AdditionalText>.Empty,
                new TestAnalyzerConfigOptionsProvider(
                    MutableBoundOptionName,
                    mutableBound ? "true" : string.Empty,
                    treeOption.HasValue
                        ? treeOption.Value
                            ? "true"
                            : "false"
                        : treeScoped || mutableBound
                            ? "true"
                            : string.Empty
                )
            );

            return compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new LoopBoundAnalyzer()),
                    analyzerOptions
                )
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
        }

        [TestCase("int[] rows", "rows.Length")]
        [TestCase("string rows", "rows.Length")]
        [TestCase("System.Span<int> rows", "rows.Length")]
        [TestCase("System.ReadOnlySpan<int> rows", "rows.Length")]
        [TestCase("System.Collections.Generic.List<int> rows", "rows.Count")]
        public void StableBoundsAreReported(string parameter, string bound)
        {
            ImmutableArray<Diagnostic> diagnostics = Analyze(
                "public static int Sum("
                    + parameter
                    + ") { int total = 0; for (int index = 0; index < "
                    + bound
                    + "; index++) { total += index; } return total; }"
            );
            Assert.AreEqual(1, diagnostics.Length);
            Assert.AreEqual(DiagnosticId, diagnostics[0].Id);
            Assert.AreEqual(DiagnosticSeverity.Warning, diagnostics[0].Severity);
        }

        [TestCase("rows.Add(index);")]
        [TestCase("rows.RemoveAt(index);")]
        [TestCase("rows.Clear();")]
        [TestCase("rows = new System.Collections.Generic.List<int>();")]
        [TestCase("Mutate(rows);")]
        [TestCase("System.Collections.Generic.List<int> alias = rows; alias.Add(index);")]
        public void LiveCollectionBoundsAreRetained(string body)
        {
            Assert.IsEmpty(
                Analyze(
                    "private static void Mutate(System.Collections.Generic.List<int> rows) { rows.Clear(); } public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { "
                        + body
                        + " } }"
                )
            );
        }

        [TestCase("rows = new int[0];")]
        [TestCase("Replace(ref rows);")]
        public void ReplacingAnArrayRetainsItsLiveLength(string body)
        {
            Assert.IsEmpty(
                Analyze(
                    "private static void Replace(ref int[] rows) { rows = new int[0]; } public static void Walk(int[] rows) { for (int index = 0; index < rows.Length; index++) { "
                        + body
                        + " } }"
                )
            );
        }

        [Test]
        public void ArrayElementWritesDoNotChangeTheirLength()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(int[] rows) { for (int index = 0; index < rows.Length; index++) { rows[index] = index; } }"
                ).Length
            );
        }

        [TestCase("rows != null && index < rows.Length")]
        [TestCase("rows == null || index < rows.Length")]
        public void GuardedBoundsCannotBeHoistedBeforeTheirGuards(string condition)
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(int[] rows) { for (int index = 0; "
                        + condition
                        + "; index++) { System.Console.WriteLine(index); } }"
                )
            );
        }

        [Test]
        public void CallbackDrivenCollectionsRetainLiveCounts()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows, System.Action callback) { for (int index = 0; index < rows.Count; index++) { callback(); } }"
                )
            );
        }

        [Test]
        public void IteratorsRetainLiveCountsBetweenMoveNextCalls()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static System.Collections.Generic.IEnumerable<int> Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { yield return rows[index]; } }"
                )
            );
        }

        [Test]
        public void ALoopInitializerMayReplaceTheSequence()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(int[] rows) { for (rows = new int[0]; rows.Length > 0;) { } }"
                )
            );
        }

        [TestCase("rows = replacement;")]
        [TestCase("holder = replacementHolder;")]
        public void ReceiverReplacementRetainsLiveBounds(string body)
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Holder { public int[] rows; } public static void Walk(Holder holder, Holder replacementHolder, int[] replacement) { int[] rows = holder.rows; for (int index = 0; index < "
                        + (
                            body.StartsWith("holder", StringComparison.Ordinal)
                                ? "holder.rows.Length"
                                : "rows.Length"
                        )
                        + "; index++) { "
                        + body
                        + " } }"
                )
            );
        }

        [Test]
        public void UnknownCountGettersAreNotAssumedStable()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Counter { public int Count { get { return System.Environment.TickCount; } } } public static void Walk(Counter rows) { for (int index = 0; index < rows.Count; index++) { } }"
                )
            );
        }

        [Test]
        public void MutationInLoopIncrementRetainsLiveCounts()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; rows.RemoveAt(index)) { } }"
                )
            );
        }

        [Test]
        public void UnknownCallbacksCanMutateAnAliasedCollection()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Callback { public System.Collections.Generic.List<int> rows; public void Run() { rows.Clear(); } } public static void Walk(System.Collections.Generic.List<int> rows, Callback callback) { for (int index = 0; index < rows.Count; index++) { callback.Run(); } }"
                )
            );
        }

        [Test]
        public void FieldReceiversMayChangeInUnknownCalls()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static int[] rows; private static void Replace() { rows = new int[0]; } public static void Walk() { for (int index = 0; index < rows.Length; index++) { Replace(); } }"
                )
            );
        }

        [Test]
        public void AStableFieldWithoutUnknownCallsIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static int[] rows; public static void Walk() { for (int index = 0; index < rows.Length; index++) { rows[index] = index; } }"
                ).Length
            );
        }

        [Test]
        public void BoundsInsideArithmeticAreReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(int[] rows) { for (int index = 0; index < rows.Length - 1; index++) { rows[index] = index; } }"
                ).Length
            );
        }

        [Test]
        public void AliasesEstablishedBeforeTraversalRetainLiveBounds()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { System.Collections.Generic.List<int> alias = rows; for (int index = 0; index < rows.Count; index++) { alias.Add(index); } }"
                )
            );
        }

        [Test]
        public void AwaitCanChangeTheCollectionBetweenIterations()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static async System.Threading.Tasks.Task Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { await System.Threading.Tasks.Task.Yield(); } }"
                )
            );
        }

        [Test]
        public void ConcurrentCollectionsNeedTheirLiveCounts()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Concurrent.ConcurrentQueue<int> rows) { for (int index = 0; index < rows.Count; index++) { } }"
                )
            );
        }

        [Test]
        public void RefAliasesMayReplaceAnArray()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(int[] rows) { ref int[] alias = ref rows; for (int index = 0; index < rows.Length; index++) { alias = new int[0]; } }"
                )
            );
        }

        [TestCase("rows.GetLength(0)")]
        [TestCase("rows.GetLongLength(1)")]
        public void ArrayDimensionsAreStableBounds(string bound)
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(int[,] rows) { for (int index = 0; index < "
                        + bound
                        + "; index++) { rows[index, 0] = index; } }"
                ).Length
            );
        }

        [Test]
        public void ChangingDimensionArgumentsCannotBeHoisted()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(int[,] rows) { for (int index = 0; index < rows.GetLength(index); index++) { } }"
                )
            );
        }

        [Test]
        public void LocalFunctionCallbacksMayMutateAnAliasedCollection()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { void Append() { rows.Add(1); } for (int index = 0; index < rows.Count; index++) { Append(); } }"
                )
            );
        }

        [TestCase("System.Action change = () => rows = new int[1];", "change();")]
        [TestCase("void Change() { rows = new int[1]; }", "Change();")]
        public void CapturedArrayReceiversCanBeReplaced(string callback, string call)
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(int[] rows) { "
                        + callback
                        + " for (int index = 0; index < rows.Length; index++) { "
                        + call
                        + " } }"
                )
            );
        }

        [Test]
        public void VirtualSystemCallbacksCanMutateAnAliasedCollection()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.IList<int> rows, System.Collections.Generic.IComparer<int> comparer) { for (int index = 0; index < rows.Count; index++) { comparer.Compare(index, index); } }"
                )
            );
        }

        [TestCase("UnityEngine", "Transform", "childCount")]
        [TestCase("UnityEditor", "SerializedProperty", "arraySize")]
        public void StableUnitySizeGettersAreReported(
            string typeNamespace,
            string typeName,
            string sizeName
        )
        {
            string declaration =
                "namespace "
                + typeNamespace
                + " { public sealed class "
                + typeName
                + " { public int "
                + sizeName
                + " { get; set; } } }";
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk("
                        + typeNamespace
                        + "."
                        + typeName
                        + " rows) { for (int index = 0; index < rows."
                        + sizeName
                        + "; index++) { } }",
                    ReportDiagnostic.Warn,
                    declaration
                ).Length
            );
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk("
                        + typeNamespace
                        + "."
                        + typeName
                        + " rows) { for (int index = 0; index < rows."
                        + sizeName
                        + "; index++) { rows."
                        + sizeName
                        + "--; } }",
                    ReportDiagnostic.Warn,
                    declaration
                )
            );
        }

        [Test]
        public void AssignmentEstablishedAliasesRetainLiveBounds()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { System.Collections.Generic.List<int> alias; alias = rows; for (int index = 0; index < rows.Count; index++) { alias.Add(index); } }"
                )
            );
        }

        [Test]
        public void UnknownPropertyGettersCanMutateCollections()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Mutator { public System.Collections.Generic.List<int> rows; public int Value { get { rows.Clear(); return 1; } } } public static int Walk(System.Collections.Generic.List<int> rows, Mutator mutator) { int sum = 0; for (int index = 0; index < rows.Count; index++) { sum += mutator.Value; } return sum; }"
                )
            );
        }

        [Test]
        public void CustomCollectionSizeGettersAreNotAssumedStable()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Counter : System.Collections.Generic.List<int> { public new int Count { get { return System.Environment.TickCount; } } } public static void Walk(Counter rows) { for (int index = 0; index < rows.Count; index++) { } }"
                )
            );
        }

        [Test]
        public void SystemCollectionCallsCanInvokeUserEquality()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Item { public System.Collections.Generic.List<Item> owner; public override int GetHashCode() { owner.Clear(); return 0; } } public static void Walk(System.Collections.Generic.List<Item> rows, System.Collections.Generic.HashSet<Item> set) { for (int index = 0; index < rows.Count; index++) { set.Contains(rows[index]); } }"
                )
            );
        }

        [Test]
        public void SeparateCollectionParametersCanAliasAtRuntime()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows, System.Collections.Generic.List<int> output) { for (int index = 0; index < rows.Count; index++) { output.Add(rows[index]); } }"
                )
            );
        }

        [Test]
        public void CapturedReceiverReplacementCanHideBehindAnObjectMethod()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Trigger { public System.Action callback; public void Run() { callback(); } } public static void Walk(int[] rows) { Trigger trigger = new Trigger { callback = () => rows = new int[1] }; for (int index = 0; index < rows.Length; index++) { trigger.Run(); } }"
                )
            );
        }

        [Test]
        public void OverloadedOperatorsCanMutateTheirSourceCollection()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Item { public static System.Collections.Generic.List<Item> owner; public static Item operator +(Item left, Item right) { owner.Clear(); return left; } } public static void Walk(System.Collections.Generic.List<Item> rows) { Item total = new Item(); for (int index = 0; index < rows.Count; index++) { total = total + rows[index]; } }"
                )
            );
        }

        [Test]
        public void DictionaryIndexerGettersCanInvokeUserEquality()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static int Walk(System.Collections.Generic.List<int> rows, System.Collections.Generic.Dictionary<string, int> values) { int total = 0; for (int index = 0; index < rows.Count; index++) { total += values[System.String.Empty]; } return total; }"
                )
            );
        }

        [Test]
        public void InterfaceIndexerGettersAreUnknownCode()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static int Walk(System.Collections.Generic.IReadOnlyList<int> rows) { int total = 0; for (int index = 0; index < rows.Count; index++) { total += rows[index]; } return total; }"
                )
            );
        }

        [Test]
        public void ConcreteListIndexersCannotChangeTheirCount()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static int Walk(System.Collections.Generic.List<int> rows) { int total = 0; for (int index = 0; index < rows.Count; index++) { total += rows[index]; } return total; }"
                ).Length
            );
        }

        [TestCase("rows[index] = index;")]
        [TestCase("rows[index]++;")]
        public void ConcreteListElementWritesDoNotChangeTheirCount(string body)
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { "
                        + body
                        + " } }"
                ).Length
            );
        }

        [Test]
        public void FieldArrayReceiversCanChangeInsideDictionaryGetters()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static int[] rows; public static void Walk(System.Collections.Generic.Dictionary<string, int> values) { for (int index = 0; index < rows.Length; index++) { rows[index] = values[System.String.Empty]; } }"
                )
            );
        }

        [Test]
        public void FieldArrayReceiversCanChangeInsideOverloadedOperators()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static int[] rows; public sealed class Item { public static int operator +(Item left, Item right) { rows = new int[0]; return 0; } } public static void Walk(Item item) { for (int index = 0; index < rows.Length; index++) { rows[index] = item + item; } }"
                )
            );
        }

        [TestCase("System.Collections.Generic.IReadOnlyList<int>")]
        [TestCase("System.Collections.Generic.IList<int>")]
        [TestCase("System.Collections.Generic.ICollection<int>")]
        [TestCase("System.Collections.Generic.IReadOnlyCollection<int>")]
        public void InterfaceSizeGettersAreReported(string typeName)
        {
            Assert.IsNotEmpty(
                Analyze(
                    "public static int Walk("
                        + typeName
                        + " rows) { int total = 0; for (int index = 0; index < rows.Count; index++) { total += index; } return total; }"
                )
            );
        }

        [Test]
        public void ACountGetterThatCanShortenItsCollectionIsReported()
        {
            Assert.IsNotEmpty(
                Analyze(
                    "public sealed class View : System.Collections.Generic.IReadOnlyList<int> { public System.Collections.Generic.List<int> values; public int Count { get { if (values.Count > 0) { values.RemoveAt(values.Count - 1); } return values.Count; } } public int this[int index] { get { return values[index]; } } public System.Collections.Generic.IEnumerator<int> GetEnumerator() { return values.GetEnumerator(); } System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); } } public static int Walk(System.Collections.Generic.IReadOnlyList<int> rows) { int total = 0; for (int index = 0; index < rows.Count; index++) { total += index; } return total; }"
                )
            );
        }

        [TestCase("new Mutator();")]
        [TestCase("value.Changed += handler;")]
        [TestCase("value.Changed -= handler;")]
        [TestCase("target.Replace();")]
        [TestCase("rows[index] = target.Number;")]
        [TestCase("rows[index] = target[index];")]
        [TestCase("value++;")]
        [TestCase("value += 1;")]
        [TestCase("using (value) { rows[index] = index; }")]
        [TestCase("using Mutator lease = value;")]
        [TestCase("foreach (int item in value) { rows[index] = item; }")]
        [TestCase("string text = $\"{value}\";")]
        [TestCase("string text = System.String.Empty + value;")]
        [TestCase("(int left, int right) = value;")]
        public void ImplicitDispatchCanReplaceAFieldArray(string body)
        {
            string declarations =
                "public sealed class Mutator : System.IDisposable, System.Collections.Generic.IEnumerable<int> { public Mutator() { rows = new int[0]; } public void Replace() { rows = new int[0]; } public void Dispose() { rows = new int[0]; } public event System.Action Changed { add { rows = new int[0]; } remove { rows = new int[0]; } } public int Number { get { rows = new int[0]; return 0; } } public int this[int index] { get { rows = new int[0]; return 0; } } public System.Collections.Generic.IEnumerator<int> GetEnumerator() { rows = new int[0]; return ((System.Collections.Generic.IEnumerable<int>)new int[0]).GetEnumerator(); } System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); } public void Deconstruct(out int left, out int right) { rows = new int[0]; left = 0; right = 0; } public override string ToString() { rows = new int[0]; return System.String.Empty; } public static Mutator operator ++(Mutator value) { rows = new int[0]; return value; } public static implicit operator int(Mutator value) { rows = new int[0]; return 0; } public static implicit operator Mutator(int value) { rows = new int[0]; return null; } }";
            Assert.IsEmpty(
                Analyze(
                    "public static int[] rows; "
                        + declarations
                        + " public static void Walk(Mutator value, System.Action handler) { dynamic target = value; for (int index = 0; index < rows.Length; index++) { "
                        + body
                        + " } }"
                )
            );
        }

        [Test]
        public void CachedBoundsAreNotReported()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(int[] rows) { int count = rows.Length; for (int index = 0; index < count; index++) { rows[index] = index; } }"
                )
            );
        }

        [TestCase("rows.Add(index);")]
        [TestCase("rows.RemoveAt(index);")]
        [TestCase("rows.Clear();")]
        [TestCase("rows.RemoveRange(0, 1);")]
        public void ADirectMutationIsReportedWithTheMutableBoundOption(string mutation)
        {
            string body =
                "public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { "
                + mutation
                + " } }";

            Assert.IsEmpty(Analyze(body), "the default shape keeps live mutations quiet");
            ImmutableArray<Diagnostic> reported = Analyze(
                body,
                ReportDiagnostic.Warn,
                mutableBound: true
            );
            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [TestCase("rows.Contains(index);")]
        [TestCase("rows.IndexOf(index);")]
        public void ReadOnlyCallsStayQuietWithTheMutableBoundOption(string call)
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { "
                        + call
                        + " } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void ACustomCountWithANoopAddStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Bag { public int Count { get { return 0; } } public void Add(int value) { } } public static void Walk(Bag rows) { for (int index = 0; index < rows.Count; index++) { rows.Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AnImmutableListAddStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Immutable.ImmutableList<int> rows, System.Collections.Generic.List<System.Collections.Immutable.ImmutableList<int>> versions) { for (int index = 0; index < rows.Count; index++) { versions.Add(rows.Add(index)); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void APropertyCollectionReceiverIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public sealed class Holder { public System.Collections.Generic.List<int> Rows { get; set; } } public static void Walk(Holder holder) { for (int index = 0; index < holder.Rows.Count; index++) { holder.Rows.Clear(); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void ANonGenericQueueEnqueueIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(System.Collections.Queue rows) { for (int index = 0; index < rows.Count; index++) { rows.Enqueue(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void ANonGenericStackPushIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(System.Collections.Stack rows) { for (int index = 0; index < rows.Count; index++) { rows.Push(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void AUserDefinedConversionStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Source { public static implicit operator System.Collections.Generic.List<int>(Source source) { return new System.Collections.Generic.List<int>(); } } public static void Walk(Source source) { for (int index = 0; index < ((System.Collections.Generic.List<int>)source).Count; index++) { ((System.Collections.Generic.List<int>)source).Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AnExplicitCallInsideAnInitializerIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public sealed class Holder { public int Value; } public static void Walk(System.Collections.Generic.Stack<int> rows) { for (int index = 0; index < rows.Count; index++) { Holder holder = new Holder { Value = rows.Pop() }; } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void AnExplicitConversionStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(object source) { for (int index = 0; index < ((System.Collections.Generic.List<int>)source).Count; index++) { ((System.Collections.Generic.List<int>)source).Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AnInitializerReceiverInsideTheContainingInstanceStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Bag : System.Collections.Generic.List<int> { public void Walk() { for (int index = 0; index < Count; index++) { Bag other = new Bag { index }; } } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AConstructorArgumentMutationIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public sealed class Wrapper { public Wrapper(int value) { } } public static void Walk(System.Collections.Generic.Stack<int> rows) { for (int index = 0; index < rows.Count; index++) { Wrapper wrapper = new Wrapper(rows.Pop()); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void AnObjectInitializerStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Bag : System.Collections.Generic.List<int> { } public static void Walk(Bag rows) { for (int index = 0; index < rows.Count; index++) { Bag other = new Bag { index }; } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void ACollectionAddIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(System.Collections.ObjectModel.Collection<int> rows) { for (int index = 0; index < rows.Count; index++) { rows.Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void ASetRemoveWhereIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(System.Collections.Generic.HashSet<int> rows) { for (int index = 0; index < rows.Count; index++) { rows.RemoveWhere(value => value == index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void AnArrayListAddIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(System.Collections.ArrayList rows) { for (int index = 0; index < rows.Count; index++) { rows.Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [TestCase("TryPop")]
        [TestCase("TryDequeue")]
        [TestCase("TryAdd")]
        public void ACountChangingTryMethodIsReported(string method)
        {
            string type =
                string.Equals(method, "TryPop", StringComparison.Ordinal)
                    ? "System.Collections.Generic.Stack<int>"
                : string.Equals(method, "TryDequeue", StringComparison.Ordinal)
                    ? "System.Collections.Generic.Queue<int>"
                : "System.Collections.Generic.Dictionary<int, int>";
            string argument = string.Equals(method, "TryAdd", StringComparison.Ordinal)
                ? "index, index"
                : "out int item";
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk("
                        + type
                        + " rows) { for (int index = 0; index < rows.Count; index++) { rows."
                        + method
                        + "("
                        + argument
                        + "); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void AHiddenFieldOfAnotherTypeStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public class Base { public System.Collections.Generic.List<int> rows; } public sealed class Derived : Base { public new System.Collections.Generic.List<int> rows; public void Walk() { for (int index = 0; index < rows.Count; index++) { base.rows.Add(index); } } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AnIndexerOfAnotherElementStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Holder { public System.Collections.Generic.List<System.Collections.Generic.List<int>> lists; } public static void Walk(Holder holder) { for (int index = 0; index < holder.lists[0].Count; index++) { holder.lists[1].Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AFileScopedFalseOverridesAGlobalTrue()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { rows.Clear(); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true,
                    treeOption: false
                )
            );
        }

        [Test]
        public void AStaticFieldOfAnotherTypeStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static class Left { public static class Holder { public static System.Collections.Generic.List<int> rows; } } public static class Right { public static class Holder { public static System.Collections.Generic.List<int> rows; } } public static void Walk() { for (int index = 0; index < Left.Holder.rows.Count; index++) { Right.Holder.rows.Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AnotherFieldOnTheSameHolderStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Holder { public System.Collections.Generic.List<int> rows; public System.Collections.Generic.List<int> output; } public static void Walk(Holder holder) { for (int index = 0; index < holder.rows.Count; index++) { holder.output.Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AnotherObjectsFieldStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public sealed class Holder { public System.Collections.Generic.List<int> rows; } public static void Walk(Holder first, Holder second) { for (int index = 0; index < first.rows.Count; index++) { second.rows.Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AReceiverEscapeOfAnArrayIsReported()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "private static void Replace(ref int[] rows) { rows = new int[1]; } public static void Walk(int[] rows) { for (int index = 0; index < rows.Length; index++) { Replace(ref rows); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                ).Length
            );
        }

        [Test]
        public void AnotherCollectionsMutationStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows, System.Collections.Generic.List<int> output) { for (int index = 0; index < rows.Count; index++) { output.Add(rows[index]); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void ACustomMutatorStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "private static void Mutate(System.Collections.Generic.List<int> rows) { rows.Clear(); } public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { Mutate(rows); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void AMutationInADeferredLambdaStaysQuiet()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { System.Action change = () => rows.Add(index); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: true
                )
            );
        }

        [Test]
        public void TheMutableBoundOptionIsReadFromFileScopedSettings()
        {
            Assert.AreEqual(
                1,
                Analyze(
                    "public static void Walk(System.Collections.Generic.List<int> rows) { for (int index = 0; index < rows.Count; index++) { rows.Clear(); } }",
                    ReportDiagnostic.Warn,
                    mutableBound: false,
                    treeScoped: true
                ).Length
            );
        }

        [Test]
        public void ConsumerMustOptIn()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(int[] rows) { for (int index = 0; index < rows.Length; index++) { rows[index] = index; } }",
                    ReportDiagnostic.Default
                )
            );
        }

        [Test]
        public void SuppressionIsHonored()
        {
            Assert.IsEmpty(
                Analyze(
                    "public static void Walk(int[] rows) {\n#pragma warning disable WUH019\nfor (int index = 0; index < rows.Length; index++) { rows[index] = index; }\n#pragma warning restore WUH019\n}"
                )
            );
        }

        private sealed class TestAnalyzerConfigOptionsProvider : AnalyzerConfigOptionsProvider
        {
            public override AnalyzerConfigOptions GlobalOptions => _global;

            private readonly AnalyzerConfigOptions _global;
            private readonly AnalyzerConfigOptions _tree;

            internal TestAnalyzerConfigOptionsProvider(
                string key,
                string globalValue,
                string treeValue
            )
            {
                _global = new TestAnalyzerConfigOptions(key, globalValue);
                _tree = new TestAnalyzerConfigOptions(key, treeValue);
            }

            public override AnalyzerConfigOptions GetOptions(SyntaxTree tree)
            {
                return _tree;
            }

            public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
            {
                return _tree;
            }
        }

        private sealed class TestAnalyzerConfigOptions : AnalyzerConfigOptions
        {
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>(
                StringComparer.Ordinal
            );

            internal TestAnalyzerConfigOptions(string key, string value)
            {
                _values[key] = value;
            }

            public override bool TryGetValue(string key, out string value)
            {
                return _values.TryGetValue(key, out value);
            }
        }
    }
}
