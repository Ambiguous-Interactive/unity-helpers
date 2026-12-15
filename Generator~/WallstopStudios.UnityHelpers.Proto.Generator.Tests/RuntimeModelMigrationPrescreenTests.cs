// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Proto.Generator;

    /// <summary>
    /// Pins the syntactic prescreen that bounds WPROTO048 semantic model retention.
    /// </summary>
    [TestFixture]
    public sealed class RuntimeModelMigrationPrescreenTests
    {
        private const string AddName = "Add";
        private const string AddSubTypeName = "AddSubType";
        private const string SetSurrogateName = "SetSurrogate";
        private const string DiagnosticId = "WPROTO048";
        private const string OrdinaryTree =
            @"namespace Consumer
              {
                  public static class OrdinaryCollection
                  {
                      public static void Run()
                      {
                          System.Collections.Generic.List<int> values =
                              new System.Collections.Generic.List<int>();
                          values.Add(1);
                      }
                  }
              }";
        private const string PlainTypes =
            @"public class Plain { public int Value; }
              public class Child : Plain { public int Other; }
              public struct Proxy { public int Value; }";

        private static IEnumerable<TestCaseData> RegistrationShapes()
        {
            yield return new TestCaseData(
                "Direct",
                PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure(global::ProtoBuf.Meta.RuntimeTypeModel model)
                           {
                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.Direct");
            yield return new TestCaseData(
                "UsingAlias",
                @"using Model = global::ProtoBuf.Meta.RuntimeTypeModel;"
                    + PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure(Model model)
                           {
                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.UsingAlias");
            yield return new TestCaseData(
                "NamespaceAlias",
                @"using PB = global::ProtoBuf;"
                    + PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure(PB.Meta.RuntimeTypeModel model)
                           {
                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.NamespaceAlias");
            yield return new TestCaseData(
                "StaticAlias",
                @"using static global::ProtoBuf.Meta.RuntimeTypeModel;"
                    + PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure()
                           {
                               Create().Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.StaticAlias");
            yield return new TestCaseData(
                "MetaTypeAlias",
                @"using Contract = global::ProtoBuf.Meta.MetaType;"
                    + PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure(Contract contract)
                           {
                               contract.AddSubType(100, typeof(Child));
                           }
                       }",
                null,
                "MetaType.AddSubType"
            ).SetName("RuntimeModelMigrationPrescreen.MetaTypeAlias");
            yield return new TestCaseData(
                "Chained",
                PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure(global::ProtoBuf.Meta.RuntimeTypeModel model)
                           {
                               model.Add(typeof(Plain), false)
                                   .Add(1, nameof(Plain.Value))
                                   .SetSurrogate(typeof(Proxy));
                           }
                       }",
                null,
                "RuntimeTypeModel.Add|MetaType.Add|MetaType.SetSurrogate"
            ).SetName("RuntimeModelMigrationPrescreen.Chained");
            yield return new TestCaseData(
                "ConditionalAccess",
                PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure(global::ProtoBuf.Meta.RuntimeTypeModel model)
                           {
                               model?.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ConditionalAccess");
            yield return new TestCaseData(
                "ImplicitLambdaParameter",
                PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure()
                           {
                               global::System.Action<global::ProtoBuf.Meta.RuntimeTypeModel> register =
                                   model => model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ImplicitLambdaParameter");
            yield return new TestCaseData(
                "IndirectHelper",
                PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure(global::ProtoBuf.Meta.RuntimeTypeModel model)
                           {
                               Register(model);
                           }

                           private static void Register(global::ProtoBuf.Meta.RuntimeTypeModel model)
                           {
                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.IndirectHelper");
            yield return new TestCaseData(
                "CrossTreeHelperReturn",
                PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure()
                           {
                               ModelFactory.Create().Add(typeof(Plain), false);
                           }
                       }",
                @"public static class ModelFactory
                  {
                      public static ProtoBuf.Meta.RuntimeTypeModel Create()
                      {
                          return ProtoBuf.Meta.RuntimeTypeModel.Create();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.CrossTreeHelperReturn");
            yield return new TestCaseData(
                "CrossTreePartialField",
                PlainTypes
                    + @"public partial class Configuration
                       {
                           public void Configure()
                           {
                               _model.Add(typeof(Plain), false);
                           }
                       }",
                @"using ProtoBuf.Meta;
                  public partial class Configuration
                  {
                      private RuntimeTypeModel _model = RuntimeTypeModel.Create();
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.CrossTreePartialField");
            yield return new TestCaseData(
                "GlobalUsingAlias",
                @"namespace Consumer
                  {
                      public static class Configuration
                      {
                          public static void Configure(Model model)
                          {
                              model.Add(typeof(Plain), false);
                          }
                      }

                      public class Plain { public int Value; }
                  }",
                "global using Model = global::ProtoBuf.Meta.RuntimeTypeModel;",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.GlobalUsingAlias");
#if !PROTOBUF_NET_ORACLE_V2
            yield return new TestCaseData(
                "Generic",
                PlainTypes
                    + @"public static class Configuration
                       {
                           public static void Configure(global::ProtoBuf.Meta.RuntimeTypeModel model)
                           {
                               model.Add<Plain>(false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.Generic");
#endif
        }

        private static List<InvocationExpressionSyntax> FindRegistrations(Compilation compilation)
        {
            List<InvocationExpressionSyntax> registrations = new List<InvocationExpressionSyntax>();
            foreach (SyntaxTree tree in compilation.SyntaxTrees)
            {
                foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
                {
                    if (!(node is InvocationExpressionSyntax invocation))
                    {
                        continue;
                    }

                    SimpleNameSyntax name = invocation.Expression as SimpleNameSyntax;
                    if (invocation.Expression is MemberAccessExpressionSyntax access)
                    {
                        name = access.Name;
                    }
                    else if (invocation.Expression is MemberBindingExpressionSyntax binding)
                    {
                        name = binding.Name;
                    }

                    if (name == null)
                    {
                        continue;
                    }

                    string invokedName = name.Identifier.ValueText;
                    if (
                        string.Equals(invokedName, AddName, StringComparison.Ordinal)
                        || string.Equals(invokedName, AddSubTypeName, StringComparison.Ordinal)
                        || string.Equals(invokedName, SetSurrogateName, StringComparison.Ordinal)
                    )
                    {
                        registrations.Add(invocation);
                    }
                }
            }

            return registrations;
        }

        private static CSharpCompilation Compile(params string[] sources)
        {
            CSharpParseOptions options = new CSharpParseOptions(LanguageVersion.Latest);
            SyntaxTree[] trees = new SyntaxTree[sources.Length];
            for (int index = 0; index < sources.Length; ++index)
            {
                trees[index] = CSharpSyntaxTree.ParseText(
                    sources[index],
                    options,
                    "Prescreen" + index + ".cs"
                );
            }

            return CSharpCompilation.Create(
                "PrescreenConsumer",
                trees,
                Array.Empty<MetadataReference>(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
        }

        private static ImmutableArray<Diagnostic> RunGenerator(params string[] sources)
        {
            List<MetadataReference> references = new List<MetadataReference>();
            HashSet<string> paths = new HashSet<string>(StringComparer.Ordinal);
            string protobufLocation = typeof(ProtoBuf.ProtoContractAttribute).Assembly.Location;
            string[] assemblyLocations = AppDomain
                .CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => assembly.Location)
                .Concat(new[] { protobufLocation })
                .ToArray();
            foreach (string location in assemblyLocations)
            {
                if (paths.Add(location))
                {
                    references.Add(MetadataReference.CreateFromFile(location));
                }
            }

            CSharpParseOptions options = new CSharpParseOptions(LanguageVersion.Latest);
            SyntaxTree[] trees = new SyntaxTree[sources.Length];
            for (int index = 0; index < sources.Length; ++index)
            {
                trees[index] = CSharpSyntaxTree.ParseText(
                    sources[index],
                    options,
                    "Consumer" + index + ".cs"
                );
            }

            CSharpCompilation compilation = CSharpCompilation.Create(
                "PrescreenGeneratorConsumer",
                trees,
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            CSharpGeneratorDriver
                .Create(new WProtoGenerator())
                .RunGeneratorsAndUpdateCompilation(
                    compilation,
                    out Compilation generated,
                    out ImmutableArray<Diagnostic> diagnostics
                );
            Assert.IsEmpty(
                generated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
            );
            return diagnostics;
        }

        [Test]
        public void OrdinaryCollectionAddTreesAreNotSelected()
        {
            CSharpCompilation compilation = Compile(
                OrdinaryTree,
                @"using ProtoBuf;
                  namespace Consumer
                  {
                      [ProtoContract]
                      public class AttributedConsumer
                      {
                          [ProtoMember(1)]
                          public int Value;

                          public void Run()
                          {
                              System.Collections.Generic.List<int> values =
                                  new System.Collections.Generic.List<int>();
                              values.Add(1);
                              System.Collections.Generic.Dictionary<string, int> map =
                                  new System.Collections.Generic.Dictionary<string, int>();
                              map.Add(""key"", 1);
                          }
                      }
                  }"
            );
            List<InvocationExpressionSyntax> registrations = FindRegistrations(compilation);
            Assert.IsNotEmpty(registrations);

            HashSet<SyntaxTree> selected = RuntimeModelRegistrationPrescreen.SelectTrees(
                compilation,
                registrations
            );

            Assert.IsEmpty(selected);
        }

        [Test]
        public void OrdinaryLocalNameCollisionIsNotSelected()
        {
            CSharpCompilation compilation = Compile(
                @"namespace Consumer
                  {
                      public class Registry
                      {
                          private ProtoBuf.Meta.RuntimeTypeModel model =
                              ProtoBuf.Meta.RuntimeTypeModel.Create();

                          public void Configure()
                          {
                              model.Add(typeof(Plain), false);
                          }
                      }

                      public class Plain { public int Value; }
                  }",
                @"using System.Collections.Generic;
                  namespace Consumer
                  {
                      public static class CollisionConsumer
                      {
                          public static void Run()
                          {
                              List<int> model = new List<int>();
                              model.Add(1);
                          }
                      }
                  }"
            );
            List<InvocationExpressionSyntax> registrations = FindRegistrations(compilation);
            Assert.IsNotEmpty(registrations);

            HashSet<SyntaxTree> selected = RuntimeModelRegistrationPrescreen.SelectTrees(
                compilation,
                registrations
            );

            Assert.AreEqual(1, selected.Count);
            Assert.IsTrue(selected.Contains(compilation.SyntaxTrees.First()));
            Assert.IsFalse(selected.Contains(compilation.SyntaxTrees.Last()));
        }

        [TestCaseSource(nameof(RegistrationShapes))]
        public void RegistrationShapesAreSelectedAndDiagnosed(
            string label,
            string registrationSource,
            string supportSource,
            string expectedApis
        )
        {
            List<string> sources = new List<string> { registrationSource };
            if (supportSource != null)
            {
                sources.Add(supportSource);
            }
            sources.Add(OrdinaryTree);
            CSharpCompilation prescreenCompilation = Compile(sources.ToArray());
            SyntaxTree registrationTree = prescreenCompilation.SyntaxTrees.First();
            SyntaxTree ordinaryTree = prescreenCompilation.SyntaxTrees.Last();
            List<InvocationExpressionSyntax> prescreenRegistrations = FindRegistrations(
                prescreenCompilation
            );
            Assert.IsNotEmpty(prescreenRegistrations, label);

            HashSet<SyntaxTree> selected = RuntimeModelRegistrationPrescreen.SelectTrees(
                prescreenCompilation,
                prescreenRegistrations
            );
            Assert.IsTrue(selected.Contains(registrationTree), label);
            Assert.IsFalse(selected.Contains(ordinaryTree), label);

            ImmutableArray<Diagnostic> diagnostics = RunGenerator(sources.ToArray());
            Diagnostic[] matches = diagnostics
                .Where(diagnostic =>
                    string.Equals(diagnostic.Id, DiagnosticId, StringComparison.Ordinal)
                )
                .OrderBy(diagnostic => diagnostic.Location.GetLineSpan().StartLinePosition.Line)
                .ThenBy(diagnostic => diagnostic.Location.SourceSpan.Start)
                .ToArray();
            string[] expected = expectedApis.Split('|');
            Assert.AreEqual(expected.Length, matches.Length, label);
            foreach (string api in expected)
            {
                Assert.IsTrue(
                    matches.Any(match => match.GetMessage().Contains(api)),
                    label
                        + ": "
                        + api
                        + " missing from "
                        + string.Join("; ", matches.Select(m => m.GetMessage()))
                );
            }
        }
    }
}
