// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.IO;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;

    /// <summary>
    /// Runs the generator over one source text the way a consumer's build does.
    /// </summary>
    internal sealed class JsonContractCompilation
    {
        private const string Usings =
            "using System; using System.Collections.Generic; using System.Text.Json; using System.Text.Json.Serialization; using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;\n";

        private const string SystemTextJson = "System.Text.Json";

        internal Compilation Updated { get; }

        /// <summary>What the generator and the compiler reported, except hidden notes.</summary>
        internal ImmutableArray<Diagnostic> Diagnostics { get; }

        internal string GeneratedText { get; }

        private JsonContractCompilation(
            Compilation updated,
            ImmutableArray<Diagnostic> diagnostics,
            string generatedText
        )
        {
            Updated = updated;
            Diagnostics = diagnostics;
            GeneratedText = generatedText;
        }

        internal static JsonContractCompilation Run(
            string source,
            bool withSystemTextJson = true,
            MetadataReference library = null
        )
        {
            // Keeps the shipped assembly loaded, so that it is among the references below.
            _ = typeof(System.Text.Json.JsonSerializer).Assembly;
            List<MetadataReference> references = new List<MetadataReference>();
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                bool hidden =
                    !withSystemTextJson
                    && string.Equals(
                        assembly.GetName().Name,
                        SystemTextJson,
                        StringComparison.Ordinal
                    );
                if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location) && !hidden)
                {
                    references.Add(MetadataReference.CreateFromFile(assembly.Location));
                }
            }

            if (library != null)
            {
                references.Add(library);
            }

            string text = withSystemTextJson
                ? Usings + source
                : Usings.Replace(
                    "using System.Text.Json; using System.Text.Json.Serialization; ",
                    string.Empty
                ) + source;
            CSharpCompilation compilation = CSharpCompilation.Create(
                "JsonConsumer" + Guid.NewGuid().ToString("N"),
                new[] { CSharpSyntaxTree.ParseText(text) },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            int written = compilation.SyntaxTrees.Length;

            CSharpGeneratorDriver
                .Create(new WProtoGenerator())
                .RunGeneratorsAndUpdateCompilation(
                    compilation,
                    out Compilation updated,
                    out ImmutableArray<Diagnostic> reported
                );

            ImmutableArray<Diagnostic> diagnostics = reported
                .Concat(updated.GetDiagnostics())
                .Where(diagnostic => diagnostic.Severity != DiagnosticSeverity.Hidden)
                .ToImmutableArray();
            string generatedText = string.Join(
                "\n",
                updated.SyntaxTrees.Skip(written).Select(tree => tree.ToString())
            );
            return new JsonContractCompilation(updated, diagnostics, generatedText);
        }

        /// <summary>Compiles only the public surface, which is what Unity hands to dependents.</summary>
        internal MetadataReference ToReferenceAssembly()
        {
            using MemoryStream image = new MemoryStream();
            Microsoft.CodeAnalysis.Emit.EmitResult result = Updated.Emit(
                image,
                options: new Microsoft.CodeAnalysis.Emit.EmitOptions(
                    metadataOnly: true,
                    includePrivateMembers: false
                )
            );
            return result.Success
                ? MetadataReference.CreateFromImage(image.ToArray())
                : throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
        }

        /// <summary>Compiles the consumer with its generated code and loads the result.</summary>
        internal System.Reflection.Assembly Load()
        {
            using MemoryStream image = new MemoryStream();
            Microsoft.CodeAnalysis.Emit.EmitResult result = Updated.Emit(image);
            if (!result.Success)
            {
                throw new InvalidOperationException(
                    string.Join("\n", result.Diagnostics) + "\n" + GeneratedText
                );
            }

            return System.Reflection.Assembly.Load(image.ToArray());
        }
    }
}
