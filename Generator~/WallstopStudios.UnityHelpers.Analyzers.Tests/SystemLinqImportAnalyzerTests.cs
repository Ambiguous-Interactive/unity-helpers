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
    /// Pins scope-correct LINQ import reporting: a file-wide alias map resolves a shadowed alias
    /// against its last declaration, so the shadowed directive escapes a text scan.
    /// </summary>
    [TestFixture]
    public sealed class SystemLinqImportAnalyzerTests
    {
        private const string DiagnosticId = "WUH032";

        private static ImmutableArray<Diagnostic> Analyze(
            string source,
            bool requireCleanCompile = true,
            ReportDiagnostic reporting = ReportDiagnostic.Warn
        )
        {
            List<MetadataReference> references = FrameworkReferences();
            CSharpCompilation compilation = CSharpCompilation.Create(
                "ConsumerAssembly",
                new[] { CSharpSyntaxTree.ParseText(source) },
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary
                ).WithSpecificDiagnosticOptions(
                    ImmutableDictionary<string, ReportDiagnostic>.Empty.Add(DiagnosticId, reporting)
                )
            );
            if (requireCleanCompile)
            {
                Assert.IsEmpty(
                    compilation
                        .GetDiagnostics()
                        .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                        .Select(diagnostic => diagnostic.ToString())
                        .ToArray(),
                    "The fixture must compile"
                );
            }

            return compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new SystemLinqImportAnalyzer())
                )
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
        }

        private static List<MetadataReference> FrameworkReferences()
        {
            List<MetadataReference> references = new List<MetadataReference>();
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                {
                    references.Add(MetadataReference.CreateFromFile(assembly.Location));
                }
            }

            return references;
        }

        private static void AssertReported(string source, string expectedName)
        {
            ImmutableArray<Diagnostic> diagnostics = Analyze(source);
            Assert.AreEqual(
                1,
                diagnostics.Length,
                string.Join(";", diagnostics.Select(d => d.ToString()))
            );
            Assert.AreEqual(DiagnosticId, diagnostics[0].Id);
            StringAssert.Contains(expectedName, diagnostics[0].GetMessage());
        }

        private static void AssertNotReported(string source)
        {
            ImmutableArray<Diagnostic> diagnostics = Analyze(source);
            Assert.IsEmpty(diagnostics, string.Join(";", diagnostics.Select(d => d.ToString())));
        }

        [Test]
        public void APlainLinqImportIsReported()
        {
            AssertReported("using System.Linq;\npublic class Subject { }", "System.Linq");
        }

        [Test]
        public void AGlobalQualifiedLinqImportIsReported()
        {
            AssertReported("using global::System.Linq;\npublic class Subject { }", "System.Linq");
        }

        [Test]
        public void ALinqSubNamespaceImportIsReported()
        {
            AssertReported(
                "using System.Linq.Expressions;\npublic class Subject { }",
                "System.Linq.Expressions"
            );
        }

        [Test]
        public void AShadowedAliasResolvesInItsOwnScope()
        {
            string source =
                "namespace A { using S = global::System; namespace Inner { using S::Linq; } }\n"
                + "namespace B { using S = global::System.Collections; namespace Inner { using S::Generic; } }";
            ImmutableArray<Diagnostic> diagnostics = Analyze(source);
            Assert.AreEqual(
                1,
                diagnostics.Length,
                string.Join(";", diagnostics.Select(d => d.ToString()))
            );
            Assert.AreEqual(DiagnosticId, diagnostics[0].Id);
            StringAssert.Contains("System.Linq", diagnostics[0].GetMessage());
        }

        [Test]
        public void AScopedNonLinqAliasIsNotReported()
        {
            AssertNotReported(
                "namespace B { using S = global::System.Collections; namespace Inner { using S::Generic; } }"
            );
        }

        [Test]
        public void AGlobalAliasImportIsReported()
        {
            AssertReported(
                "namespace Outer { using S = global::System; namespace Inner { using S::Linq; } }",
                "System.Linq"
            );
        }

        [Test]
        public void ACombiningMarkAliasImportIsReported()
        {
            string alias = "S\u0301";
            AssertReported(
                "namespace Outer { using "
                    + alias
                    + " = global::System; namespace Inner { using "
                    + alias
                    + "::Linq; } }",
                "System.Linq"
            );
        }

        [Test]
        public void ATypeAliasToLinqIsReported()
        {
            AssertReported(
                "using Enumerable = System.Linq.Enumerable;\npublic class Subject { }",
                "System.Linq.Enumerable"
            );
        }

        [Test]
        public void AStaticLinqImportIsReported()
        {
            AssertReported(
                "using static System.Linq.Enumerable;\npublic class Subject { }",
                "System.Linq.Enumerable"
            );
        }

        [Test]
        public void ANamespaceAliasImportIsReported()
        {
            AssertReported("using Linq = System.Linq;\npublic class Subject { }", "System.Linq");
        }

        [Test]
        public void NonLinqImportsAreNotReported()
        {
            AssertNotReported(
                "using System;\nusing System.Collections.Generic;\nusing System.Text;\npublic class Subject { }"
            );
        }

        [Test]
        public void ASystemAliasImportIsNotReported()
        {
            AssertNotReported(
                "namespace Outer { using S = global::System; namespace Inner { using S::Collections.Generic; } }"
            );
        }

        [Test]
        public void ACompositeTypeAliasIsNotReportedOrAllowedToCrash()
        {
            AssertNotReported("using A = int[];\npublic class Subject { }");
            AssertNotReported("using B = (int, string);\npublic class Subject { }");
            AssertNotReported("using C = System.Guid?;\npublic class Subject { }");
            AssertNotReported(
                "using D = System.Linq.IOrderedEnumerable<int>[];\npublic class Subject { }"
            );
        }

        [Test]
        public void TheRuleIsOffByDefault()
        {
            ImmutableArray<Diagnostic> diagnostics = Analyze(
                "using System.Linq;\npublic class Subject { }",
                reporting: ReportDiagnostic.Default
            );
            Assert.IsEmpty(diagnostics, string.Join(";", diagnostics.Select(d => d.ToString())));
        }

        [Test]
        public void AnUnresolvedImportIsNotReportedOrAllowedToCrash()
        {
            ImmutableArray<Diagnostic> diagnostics = Analyze(
                "using Totally.Made.Up;\npublic class Subject { }",
                requireCleanCompile: false
            );
            Assert.IsEmpty(diagnostics, string.Join(";", diagnostics.Select(d => d.ToString())));
        }
    }
}
