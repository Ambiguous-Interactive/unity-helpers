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
    using Microsoft.CodeAnalysis.Text;
    using NUnit.Framework;

    /// <summary>
    /// Pins the player-build failure the editor compile cannot see: a runtime import of a namespace
    /// whose types exist only while editor symbols are defined.
    /// </summary>
    /// <remarks>
    /// The negatives carry the rule here. A naive implementation that reported every import with no
    /// player type would report imports already guarded by <c>#if UNITY_EDITOR</c>, editor
    /// assemblies, and namespaces that declare a player-only type beside an editor-only one.
    /// </remarks>
    [TestFixture]
    public sealed class EditorOnlyNamespaceAnalyzerTests
    {
        private const string DiagnosticId = "WUH031";

        private const string MarkerAttributeSource =
            @"namespace WallstopStudios.UnityHelpers.Core.Attributes
              {
                  using System;

                  [AttributeUsage(AttributeTargets.All, Inherited = false)]
                  public sealed class EditorOnlyTypeAttribute : Attribute { }
              }";

        private static ImmutableArray<Diagnostic> Analyze(
            string source,
            string[] symbols = null,
            MetadataReference[] extraReferences = null,
            string configuredSymbols = null,
            string filePath = null,
            LanguageVersion languageVersion = LanguageVersion.CSharp9
        )
        {
            return AnalyzeCompilation(
                "ConsumerAssembly",
                source,
                symbols,
                extraReferences,
                configuredSymbols,
                filePath,
                languageVersion
            );
        }

        private static ImmutableArray<Diagnostic> AnalyzeCompilation(
            string assemblyName,
            string source,
            string[] symbols,
            MetadataReference[] extraReferences,
            string configuredSymbols,
            string filePath,
            LanguageVersion languageVersion
        )
        {
            List<MetadataReference> references = FrameworkReferences();
            if (extraReferences != null)
            {
                references.AddRange(extraReferences);
            }

            CSharpCompilation compilation = CSharpCompilation.Create(
                assemblyName,
                new[] { Parse(source, symbols, filePath, languageVersion) },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            Assert.IsEmpty(
                compilation
                    .GetDiagnostics()
                    .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray(),
                "The fixture must compile"
            );

            AnalyzerOptions options =
                configuredSymbols == null
                    ? new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty)
                    : new AnalyzerOptions(
                        ImmutableArray<AdditionalText>.Empty,
                        new TestAnalyzerConfigOptionsProvider(
                            "unity_helpers_editor_only_symbols",
                            configuredSymbols
                        )
                    );
            return compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new EditorOnlyNamespaceAnalyzer()),
                    options
                )
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
        }

        private static SyntaxTree Parse(
            string source,
            string[] symbols,
            string filePath = null,
            LanguageVersion languageVersion = LanguageVersion.CSharp9
        )
        {
            return CSharpSyntaxTree.ParseText(
                source,
                new CSharpParseOptions(
                    languageVersion,
                    preprocessorSymbols: symbols ?? Array.Empty<string>()
                ),
                filePath
            );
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

        private static MetadataReference CreateReference(
            string assemblyName,
            string source,
            string[] symbols
        )
        {
            CSharpCompilation compilation = CSharpCompilation.Create(
                assemblyName,
                new[] { Parse(source, symbols) },
                FrameworkReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            Assert.IsEmpty(
                compilation
                    .GetDiagnostics()
                    .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray(),
                "The reference fixture must compile"
            );
            return compilation.ToMetadataReference();
        }

        private static string WithEditorOnlyNamespace(bool markType)
        {
            string marker = markType
                ? "[WallstopStudios.UnityHelpers.Core.Attributes.EditorOnlyType]"
                : string.Empty;
            return MarkerAttributeSource
                + "\nnamespace Package.EditorOnly\n{\n"
                + "    "
                + marker
                + " public static class Helper { }\n"
                + "}";
        }

        private static string CreateAsmdefDirectory(string fields)
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "wuh031-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "Consumer.asmdef"),
                "{ \"name\": \"Consumer\", " + fields + " }"
            );
            return directory;
        }

        [Test]
        public void AnEditorOnlyNamespaceInTheSameAssemblyIsReported()
        {
            string source =
                "using Package.EditorOnly;\n"
                + "public class Subject { }\n"
                + "#if UNITY_EDITOR\n"
                + "namespace Package.EditorOnly { public static class Helper { } }\n"
                + "#endif";

            ImmutableArray<Diagnostic> reported = Analyze(source, new[] { "UNITY_EDITOR" });

            Assert.AreEqual(1, reported.Length, "Expected exactly one diagnostic");
            Assert.AreEqual(DiagnosticId, reported[0].Id);
            StringAssert.Contains("Package.EditorOnly", reported[0].GetMessage());
            Assert.AreEqual(
                "using Package.EditorOnly;",
                reported[0].Location.SourceTree.GetText().ToString(reported[0].Location.SourceSpan)
            );
        }

        [Test]
        public void AnImportInsideAnEditorConditionalIsNotReported()
        {
            string source =
                "#if UNITY_EDITOR\n"
                + "using Package.EditorOnly;\n"
                + "#endif\n"
                + "public class Subject { }\n"
                + "#if UNITY_EDITOR\n"
                + "namespace Package.EditorOnly { public static class Helper { } }\n"
                + "#endif";

            Assert.IsEmpty(
                Analyze(source, new[] { "UNITY_EDITOR" })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void AnImportInsideAnEditorPlatformConditionalIsNotReported()
        {
            string source =
                "#if UNITY_EDITOR_WIN\n"
                + "using Package.EditorOnly;\n"
                + "#endif\n"
                + "public class Subject { }\n"
                + "#if UNITY_EDITOR_WIN\n"
                + "namespace Package.EditorOnly { public static class Helper { } }\n"
                + "#endif";

            Assert.IsEmpty(
                Analyze(source, new[] { "UNITY_EDITOR_WIN" })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void AnEditorAssemblyIsNotReported()
        {
            string directory = CreateAsmdefDirectory("\"includePlatforms\": [\"Editor\"]");
            try
            {
                string source =
                    "using Package.EditorOnly;\n"
                    + "public class Subject { }\n"
                    + "#if UNITY_EDITOR\n"
                    + "namespace Package.EditorOnly { public static class Helper { } }\n"
                    + "#endif";

                Assert.IsEmpty(
                    Analyze(
                            source,
                            new[] { "UNITY_EDITOR" },
                            filePath: Path.Combine(directory, "Consumer.cs")
                        )
                        .Select(diagnostic => diagnostic.ToString())
                        .ToArray()
                );
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void APlayerAssemblyWithAnAsmdefIsReported()
        {
            string directory = CreateAsmdefDirectory("\"includePlatforms\": []");
            try
            {
                string source =
                    "using Package.EditorOnly;\n"
                    + "public class Subject { }\n"
                    + "#if UNITY_EDITOR\n"
                    + "namespace Package.EditorOnly { public static class Helper { } }\n"
                    + "#endif";

                ImmutableArray<Diagnostic> reported = Analyze(
                    source,
                    new[] { "UNITY_EDITOR" },
                    filePath: Path.Combine(directory, "Consumer.cs")
                );
                Assert.AreEqual(1, reported.Length);
                Assert.AreEqual(DiagnosticId, reported[0].Id);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void AnEditorDefineConstraintMakesTheAssemblyEditorOnly()
        {
            string directory = CreateAsmdefDirectory(
                "\"includePlatforms\": [], \"defineConstraints\": [\"UNITY_EDITOR\"]"
            );
            try
            {
                string source =
                    "using Package.EditorOnly;\n"
                    + "public class Subject { }\n"
                    + "#if UNITY_EDITOR\n"
                    + "namespace Package.EditorOnly { public static class Helper { } }\n"
                    + "#endif";

                Assert.IsEmpty(
                    Analyze(
                            source,
                            new[] { "UNITY_EDITOR" },
                            filePath: Path.Combine(directory, "Consumer.cs")
                        )
                        .Select(diagnostic => diagnostic.ToString())
                        .ToArray()
                );
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void ACustomEditorPrefixDoesNotMakeTheAssemblyEditorOnly()
        {
            string directory = CreateAsmdefDirectory(
                "\"includePlatforms\": [], \"defineConstraints\": [\"UNITY_EDITOR_TOOLS\"]"
            );
            try
            {
                string source =
                    "using Package.EditorOnly;\n"
                    + "public class Subject { }\n"
                    + "#if UNITY_EDITOR\n"
                    + "namespace Package.EditorOnly { public static class Helper { } }\n"
                    + "#endif";

                ImmutableArray<Diagnostic> reported = Analyze(
                    source,
                    new[] { "UNITY_EDITOR" },
                    filePath: Path.Combine(directory, "Consumer.cs")
                );
                Assert.AreEqual(1, reported.Length);
                Assert.AreEqual(DiagnosticId, reported[0].Id);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void AConfiguredEditorDefineConstraintMakesTheAssemblyEditorOnly()
        {
            string directory = CreateAsmdefDirectory(
                "\"includePlatforms\": [], \"defineConstraints\": [\"TOOLS_ONLY\"]"
            );
            try
            {
                string source =
                    "using Package.EditorOnly;\n"
                    + "public class Subject { }\n"
                    + "#if UNITY_EDITOR\n"
                    + "namespace Package.EditorOnly { public static class Helper { } }\n"
                    + "#endif";

                Assert.IsEmpty(
                    Analyze(
                            source,
                            new[] { "UNITY_EDITOR" },
                            configuredSymbols: "TOOLS_ONLY",
                            filePath: Path.Combine(directory, "Consumer.cs")
                        )
                        .Select(diagnostic => diagnostic.ToString())
                        .ToArray()
                );
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void AnEditorConstraintWinsOverAPlayerPlatform()
        {
            string directory = CreateAsmdefDirectory(
                "\"includePlatforms\": [\"Editor\", \"LinuxStandalone64\"], \"defineConstraints\": [\"UNITY_EDITOR\"]"
            );
            try
            {
                string source =
                    "using Package.EditorOnly;\n"
                    + "public class Subject { }\n"
                    + "#if UNITY_EDITOR\n"
                    + "namespace Package.EditorOnly { public static class Helper { } }\n"
                    + "#endif";

                Assert.IsEmpty(
                    Analyze(
                            source,
                            new[] { "UNITY_EDITOR" },
                            filePath: Path.Combine(directory, "Consumer.cs")
                        )
                        .Select(diagnostic => diagnostic.ToString())
                        .ToArray()
                );
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void ATestAssemblyConstraintIsExcluded()
        {
            string directory = CreateAsmdefDirectory(
                "\"includePlatforms\": [], \"defineConstraints\": [\"UNITY_INCLUDE_TESTS\"]"
            );
            try
            {
                string source =
                    "using Package.EditorOnly;\n"
                    + "public class Subject { }\n"
                    + "#if UNITY_EDITOR\n"
                    + "namespace Package.EditorOnly { public static class Helper { } }\n"
                    + "#endif";

                Assert.IsEmpty(
                    Analyze(
                            source,
                            new[] { "UNITY_EDITOR" },
                            filePath: Path.Combine(directory, "Consumer.cs")
                        )
                        .Select(diagnostic => diagnostic.ToString())
                        .ToArray()
                );
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void APartialTypeWithAPlayerDeclarationIsNotEditorOnly()
        {
            string source =
                "using Package.Partial;\n"
                + "#if UNITY_EDITOR\n"
                + "namespace Package.Partial { public partial class Helper { } }\n"
                + "#endif\n"
                + "namespace Package.Partial { public partial class Helper { } }";

            Assert.IsEmpty(
                Analyze(source, new[] { "UNITY_EDITOR" })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void UnityEditorItselfIsNotReported()
        {
            string source =
                "using UnityEditor;\n"
                + "public class Subject { }\n"
                + "#if UNITY_EDITOR\n"
                + "namespace UnityEditor { public class EditorWindow { } }\n"
                + "#endif";

            Assert.IsEmpty(
                Analyze(source, new[] { "UNITY_EDITOR" })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void APlayerOnlyTypeInTheSameNamespaceIsNotReported()
        {
            string source =
                "using Package.Mixed;\n"
                + "public class Subject { }\n"
                + "namespace Package.Mixed\n"
                + "{\n"
                + "#if UNITY_EDITOR\n"
                + "    [WallstopStudios.UnityHelpers.Core.Attributes.EditorOnlyType]\n"
                + "    public static class EditorHelper { }\n"
                + "#else\n"
                + "    public static class PlayerHelper { }\n"
                + "#endif\n"
                + "}\n"
                + MarkerAttributeSource;

            Assert.IsEmpty(
                Analyze(source, new[] { "UNITY_EDITOR" })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void AMarkedReferenceNamespaceIsReported()
        {
            MetadataReference reference = CreateReference(
                "PackageAssembly",
                WithEditorOnlyNamespace(markType: true),
                null
            );

            ImmutableArray<Diagnostic> reported = Analyze(
                "using Package.EditorOnly;\npublic class Subject { }",
                null,
                new[] { reference }
            );

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [Test]
        public void AnUnmarkedReferenceNamespaceIsNotReported()
        {
            MetadataReference reference = CreateReference(
                "PackageAssembly",
                WithEditorOnlyNamespace(markType: false),
                null
            );

            Assert.IsEmpty(
                Analyze(
                        "using Package.EditorOnly;\npublic class Subject { }",
                        null,
                        new[] { reference }
                    )
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void AReferenceNamespaceWithAnUnmarkedTypeIsNotReported()
        {
            MetadataReference reference = CreateReference(
                "PackageAssembly",
                MarkerAttributeSource
                    + "\nnamespace Package.Mixed\n{\n"
                    + "    [WallstopStudios.UnityHelpers.Core.Attributes.EditorOnlyType]\n"
                    + "    public static class EditorHelper { }\n"
                    + "    public static class BothHelper { }\n"
                    + "}",
                null
            );

            Assert.IsEmpty(
                Analyze("using Package.Mixed;\npublic class Subject { }", null, new[] { reference })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void AStaticImportOfAnEditorOnlyTypeIsReported()
        {
            string source =
                "using static Package.EditorOnly.Helper;\n"
                + "public class Subject { }\n"
                + "#if UNITY_EDITOR\n"
                + "namespace Package.EditorOnly { public static class Helper { public static void Run() { } } }\n"
                + "#endif";

            ImmutableArray<Diagnostic> reported = Analyze(source, new[] { "UNITY_EDITOR" });

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [Test]
        public void AnAliasOfAnEditorOnlyTypeIsReported()
        {
            string source =
                "using HelperAlias = Package.EditorOnly.Helper;\n"
                + "public class Subject { }\n"
                + "#if UNITY_EDITOR\n"
                + "namespace Package.EditorOnly { public static class Helper { } }\n"
                + "#endif";

            ImmutableArray<Diagnostic> reported = Analyze(source, new[] { "UNITY_EDITOR" });

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [Test]
        public void AConfiguredEditorOnlySymbolMakesTheNamespaceEditorOnly()
        {
            string source =
                "using Package.EditorOnly;\n"
                + "public class Subject { }\n"
                + "#if TOOLS_ONLY\n"
                + "namespace Package.EditorOnly { public static class Helper { } }\n"
                + "#endif";

            Assert.IsEmpty(
                Analyze(source, new[] { "TOOLS_ONLY" })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
            ImmutableArray<Diagnostic> reported = Analyze(
                source,
                new[] { "TOOLS_ONLY" },
                configuredSymbols: "TOOLS_ONLY"
            );
            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [Test]
        public void AParentNamespaceWithOnlyEditorOnlyChildrenIsReported()
        {
            string source =
                "using Package;\n"
                + "public class Subject { }\n"
                + "#if UNITY_EDITOR\n"
                + "namespace Package.EditorOnly { public static class Helper { } }\n"
                + "#endif";

            ImmutableArray<Diagnostic> reported = Analyze(source, new[] { "UNITY_EDITOR" });

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [Test]
        public void AParentNamespaceWithAPlayerChildIsNotReported()
        {
            string source =
                "using Package;\n"
                + "public class Subject { }\n"
                + "namespace Package.Runtime { public static class Tool { } }\n"
                + "#if UNITY_EDITOR\n"
                + "namespace Package.EditorOnly { public static class Helper { } }\n"
                + "#endif";

            Assert.IsEmpty(
                Analyze(source, new[] { "UNITY_EDITOR" })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void AnImportIsResolvedFromItsEnclosingNamespace()
        {
            string source =
                "namespace App\n{\n"
                + "    using Tools;\n"
                + "    public class Subject { }\n"
                + "}\n"
                + "#if UNITY_EDITOR\n"
                + "namespace App.Tools { public static class Helper { } }\n"
                + "#endif";

            ImmutableArray<Diagnostic> reported = Analyze(source, new[] { "UNITY_EDITOR" });

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [Test]
        public void APlayerOnlyTypeInAFileScopedNamespaceIsNotReported()
        {
            string source =
                "using Package.Mixed;\n"
                + "namespace Package.Mixed;\n"
                + "#if UNITY_EDITOR\n"
                + "public static class EditorHelper { }\n"
                + "#else\n"
                + "public static class PlayerHelper { }\n"
                + "#endif";

            Assert.IsEmpty(
                Analyze(source, new[] { "UNITY_EDITOR" }, languageVersion: LanguageVersion.CSharp10)
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void AFileScopedEditorOnlyNamespaceIsReported()
        {
            string source =
                "using Package.EditorOnly;\n"
                + "namespace Package.EditorOnly;\n"
                + "#if UNITY_EDITOR\n"
                + "public static class Helper { }\n"
                + "#endif";

            ImmutableArray<Diagnostic> reported = Analyze(
                source,
                new[] { "UNITY_EDITOR" },
                languageVersion: LanguageVersion.CSharp10
            );

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [Test]
        public void AVerbatimNamespaceIdentifierIsIndexedByItsValue()
        {
            string source =
                "using Tools;\n"
                + "namespace @Tools\n{\n"
                + "#if UNITY_EDITOR\n"
                + "    public static class EditorHelper { }\n"
                + "#else\n"
                + "    public static class PlayerHelper { }\n"
                + "#endif\n"
                + "}";

            Assert.IsEmpty(
                Analyze(source, new[] { "UNITY_EDITOR" })
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray()
            );
        }

        [Test]
        public void AGenericTypeImportUsesArityInItsIdentity()
        {
            string source =
                "using Alias = Tools.Handler<int>;\n"
                + "#if UNITY_EDITOR\n"
                + "namespace Tools { public class Handler<T> { } }\n"
                + "#else\n"
                + "namespace Tools { public class Handler { } }\n"
                + "#endif";

            ImmutableArray<Diagnostic> reported = Analyze(source, new[] { "UNITY_EDITOR" });

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        [Test]
        public void ANestedTypeOfAMarkedReferenceTypeIsReported()
        {
            MetadataReference reference = CreateReference(
                "PackageAssembly",
                MarkerAttributeSource
                    + "\nnamespace Tools\n{\n"
                    + "    [WallstopStudios.UnityHelpers.Core.Attributes.EditorOnlyType]\n"
                    + "    public class EditorTool { public class Options { } }\n"
                    + "}",
                null
            );

            ImmutableArray<Diagnostic> reported = Analyze(
                "using OptionsAlias = Tools.EditorTool.Options;\npublic class Subject { }",
                null,
                new[] { reference }
            );

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        private sealed class TestAnalyzerConfigOptionsProvider : AnalyzerConfigOptionsProvider
        {
            private static readonly AnalyzerConfigOptions NoOptions =
                new TestAnalyzerConfigOptions();

            public override AnalyzerConfigOptions GlobalOptions => NoOptions;
            private readonly AnalyzerConfigOptions _global;

            internal TestAnalyzerConfigOptionsProvider(string key, string value)
            {
                _global = new TestAnalyzerConfigOptions(key, value);
            }

            public override AnalyzerConfigOptions GetOptions(SyntaxTree tree)
            {
                return _global;
            }

            public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
            {
                return NoOptions;
            }
        }

        private sealed class TestAnalyzerConfigOptions : AnalyzerConfigOptions
        {
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>(
                StringComparer.Ordinal
            );

            internal TestAnalyzerConfigOptions() { }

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
