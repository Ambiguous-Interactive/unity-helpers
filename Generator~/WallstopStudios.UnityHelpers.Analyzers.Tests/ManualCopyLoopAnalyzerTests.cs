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
    /// Pins which manual copy loops can use a bulk copy and which must stay element by element.
    /// </summary>
    /// <remarks>
    /// A bulk copy is only the same operation when the source and destination are exact arrays or
    /// exact <c>List&lt;T&gt;</c> values with exactly matching element types. A covariant array, an
    /// interface source, a transformed value, or any second use of the index changes the operation.
    /// </remarks>
    [TestFixture]
    public sealed class ManualCopyLoopAnalyzerTests
    {
        private const string DiagnosticId = "WUH033";

        private static ImmutableArray<Diagnostic> Analyze(string body)
        {
            return Analyze(body, ReportDiagnostic.Warn);
        }

        private static ImmutableArray<Diagnostic> Analyze(string body, ReportDiagnostic reportedAs)
        {
            string source = "namespace Consumer { public static class Subject { " + body + " } }";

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

            return compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new ManualCopyLoopAnalyzer())
                )
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
        }

        private static void AssertReported(string body, string expectedSuggestion)
        {
            ImmutableArray<Diagnostic> reported = Analyze(body);
            Assert.AreEqual(
                1,
                reported.Length,
                string.Join(";", reported.Select(diagnostic => diagnostic.ToString()))
            );
            Assert.AreEqual(DiagnosticId, reported[0].Id);
            Assert.AreEqual(DiagnosticSeverity.Warning, reported[0].Severity);
            StringAssert.StartsWith(
                "for",
                reported[0]
                    .Location.SourceTree.GetText()
                    .GetSubText(reported[0].Location.SourceSpan)
                    .ToString()
            );
            StringAssert.Contains(expectedSuggestion, reported[0].GetMessage());
        }

        private static void AssertNotReported(string body)
        {
            ImmutableArray<Diagnostic> reported = Analyze(body);
            Assert.IsEmpty(
                reported,
                string.Join(";", reported.Select(diagnostic => diagnostic.ToString()))
            );
        }

        private static long MeasureAllocatedBytes(Action copy)
        {
            copy();
            copy();
            long minimum = long.MaxValue;
            for (int trial = 0; trial < 8; ++trial)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                copy();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated < minimum)
                {
                    minimum = allocated;
                }
            }

            return minimum;
        }

        private static void CopyByLoop(int[] source, int[] destination)
        {
            for (int index = 0; index < source.Length; ++index)
            {
                destination[index] = source[index];
            }
        }

        private static void CopyInBulk(int[] source, int[] destination)
        {
            Array.Copy(source, destination, source.Length);
        }

        [Test]
        public void AnArrayToArrayIndexedCopyIsReported()
        {
            AssertReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index]; } }",
                "Array.Copy(source, destination, source.Length)"
            );
        }

        [Test]
        public void AListToArrayIndexedCopyIsReported()
        {
            AssertReported(
                "public static void Copy(System.Collections.Generic.List<int> source, int[] destination) { for (int index = 0; index < source.Count; ++index) { destination[index] = source[index]; } }",
                "source.CopyTo(destination)"
            );
        }

        [Test]
        public void AnArrayToListAddCopyIsReported()
        {
            AssertReported(
                "public static void Copy(int[] source, System.Collections.Generic.List<int> destination) { for (int index = 0; index < source.Length; ++index) { destination.Add(source[index]); } }",
                "destination.AddRange(source)"
            );
        }

        [Test]
        public void AListToListAddCopyIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(System.Collections.Generic.List<int> source, System.Collections.Generic.List<int> destination) { for (int index = 0; index < source.Count; index++) { destination.Add(source[index]); } }"
            );
        }

        [Test]
        public void AnInterfaceCastSourceIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(System.Collections.Generic.List<int> source, int[] destination) { for (int index = 0; index < ((System.Collections.Generic.IList<int>)source).Count; ++index) { destination[index] = ((System.Collections.Generic.IList<int>)source)[index]; } }"
            );
        }

        [Test]
        public void AUserDefinedConversionElementIsNotReported()
        {
            AssertNotReported(
                "public struct Box { public int Value; public static explicit operator int(Box box) { return box.Value + 1000; } public static implicit operator Box(int value) { Box box = new Box(); box.Value = value; return box; } } public static void Copy(Box[] source, Box[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = (Box)(int)source[index]; } }"
            );
        }

        [Test]
        public void ANarrowingValueConversionIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = (byte)source[index]; } }"
            );
        }

        [Test]
        public void ANarrowingIndexConversionIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[(byte)index] = source[index]; } }"
            );
        }

        [Test]
        public void AUserDefinedConversionReceiverIsNotReported()
        {
            AssertNotReported(
                "public sealed class Wrapper { private readonly System.Collections.Generic.List<int> items = new System.Collections.Generic.List<int>(); public int Count { get { return items.Count + 100; } } public int this[int index] { get { return items[index] + 7; } } public static implicit operator Wrapper(System.Collections.Generic.List<int> list) { Wrapper wrapper = new Wrapper(); wrapper.items.AddRange(list); return wrapper; } } public static void Copy(System.Collections.Generic.List<int> source, int[] destination) { for (int index = 0; index < ((Wrapper)source).Count; ++index) { destination[index] = ((Wrapper)source)[index]; } }"
            );
        }

        [Test]
        public void AFieldToFieldIndexedCopyIsReported()
        {
            AssertReported(
                "public static int[] Source; public static int[] Destination; public static void Copy() { for (int index = 0; index < Source.Length; ++index) { Destination[index] = Source[index]; } }",
                "Array.Copy(Source, Destination, Source.Length)"
            );
        }

        [Test]
        public void AQualifiedFieldCopyIsReported()
        {
            AssertReported(
                "public sealed class Holder { public int[] Source; } public static void Copy(Holder holder, int[] destination) { for (int index = 0; index < holder.Source.Length; ++index) { destination[index] = holder.Source[index]; } }",
                "Array.Copy(holder.Source, destination, holder.Source.Length)"
            );
        }

        [Test]
        public void ACopyWithoutBracesIsReported()
        {
            AssertReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) destination[index] = source[index]; }",
                "Array.Copy(source, destination, source.Length)"
            );
        }

        [Test]
        public void AStringArrayCopyIsReported()
        {
            AssertReported(
                "public static void Copy(string[] source, string[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index]; } }",
                "Array.Copy(source, destination, source.Length)"
            );
        }

        [Test]
        public void ACovariantDestinationArrayIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(string[] source, object[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index]; } }"
            );
        }

        [TestCase("System.Collections.Generic.IReadOnlyList<int>")]
        [TestCase("System.Collections.Generic.IList<int>")]
        public void AnInterfaceSourceIsNotReported(string sourceType)
        {
            AssertNotReported(
                "public static void Copy("
                    + sourceType
                    + " source, int[] destination) { for (int index = 0; index < source.Count; ++index) { destination[index] = source[index]; } }"
            );
        }

        [Test]
        public void AnInterfaceSourceAddCopyIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(System.Collections.Generic.IReadOnlyList<int> source, System.Collections.Generic.List<int> destination) { for (int index = 0; index < source.Count; ++index) { destination.Add(source[index]); } }"
            );
        }

        [Test]
        public void ATransformedWriteIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index] * 2; } }"
            );
        }

        [Test]
        public void ATransformedAddIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, System.Collections.Generic.List<int> destination) { for (int index = 0; index < source.Length; ++index) { destination.Add(source[index] + 1); } }"
            );
        }

        [Test]
        public void AComputedCopyValueIsNotReported()
        {
            AssertNotReported(
                "private static int CopyValue(int value) { return value; } public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = CopyValue(source[index]); } }"
            );
        }

        [Test]
        public void ASecondStatementInTheBodyIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index]; System.Console.WriteLine(index); } }"
            );
        }

        [Test]
        public void AnIndexUsedForAnythingElseIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index] + index; } }"
            );
        }

        [Test]
        public void AnOffsetSourceIndexIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index + 1]; } }"
            );
        }

        [Test]
        public void AnOffsetDestinationIndexIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index + 1] = source[index]; } }"
            );
        }

        [Test]
        public void ABoundOnTheDestinationIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < destination.Length; ++index) { destination[index] = source[index]; } }"
            );
        }

        [TestCase("for (int index = 1; index < source.Length; ++index)")]
        [TestCase("for (int index = source.Length - 1; 0 <= index; --index)")]
        [TestCase("for (int index = 0; index < source.Length; index += 2)")]
        [TestCase("for (int index = 0; index <= source.Length; ++index)")]
        public void ALoopThatIsNotTheOrdinaryForwardOneIsNotReported(string header)
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { "
                    + header
                    + " { destination[index] = source[index]; } }"
            );
        }

        [Test]
        public void AWhileLoopCopyIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { int index = 0; while (index < source.Length) { destination[index] = source[index]; ++index; } }"
            );
        }

        [Test]
        public void ACachedBoundCopyIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, int[] destination) { int count = source.Length; for (int index = 0; index < count; ++index) { destination[index] = source[index]; } }"
            );
        }

        [Test]
        public void AListDestinationIndexedCopyIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, System.Collections.Generic.List<int> destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index]; } }"
            );
        }

        [Test]
        public void ASelfCopyIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] values) { for (int index = 0; index < values.Length; ++index) { values[index] = values[index]; } }"
            );
        }

        [Test]
        public void AConvertingCopyIsNotReported()
        {
            AssertNotReported(
                "public static void Copy(int[] source, long[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index]; } }"
            );
        }

        [Test]
        public void APropertySourceIsNotReported()
        {
            AssertNotReported(
                "public sealed class Holder { public int[] Source { get; set; } } public static void Copy(Holder holder, int[] destination) { for (int index = 0; index < holder.Source.Length; ++index) { destination[index] = holder.Source[index]; } }"
            );
        }

        [Test]
        public void ASubclassedListSourceIsNotReported()
        {
            AssertNotReported(
                "public sealed class Numbers : System.Collections.Generic.List<int> { } public static void Copy(Numbers source, int[] destination) { for (int index = 0; index < source.Count; ++index) { destination[index] = source[index]; } }"
            );
        }

        [Test]
        public void TheRuleIsOffByDefault()
        {
            ImmutableArray<Diagnostic> reported = Analyze(
                "public static void Copy(int[] source, int[] destination) { for (int index = 0; index < source.Length; ++index) { destination[index] = source[index]; } }",
                ReportDiagnostic.Default
            );
            Assert.IsEmpty(reported);
        }

        [Test]
        public void BulkArrayCopyAllocatesNoMoreThanAnElementLoop()
        {
            int[] source = new int[1024];
            int[] loopDestination = new int[source.Length];
            int[] bulkDestination = new int[source.Length];
            for (int index = 0; index < source.Length; ++index)
            {
                source[index] = index;
            }

            CopyByLoop(source, loopDestination);
            CopyInBulk(source, bulkDestination);
            long loopBytes = MeasureAllocatedBytes(() => CopyByLoop(source, loopDestination));
            long bulkBytes = MeasureAllocatedBytes(() => CopyInBulk(source, bulkDestination));
            Assert.AreEqual(loopDestination, bulkDestination);
            Assert.LessOrEqual(bulkBytes, loopBytes);
        }
    }
}
