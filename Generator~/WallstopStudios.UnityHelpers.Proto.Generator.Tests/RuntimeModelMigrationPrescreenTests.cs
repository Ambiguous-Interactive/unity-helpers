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

        private static IEnumerable<TestCaseData> AdversarialPrescreenCases()
        {
            const string usingList = "global::System.Collections.Generic.List<int>";
            yield return new TestCaseData(
                "ThisMemberWithLocalShadow",
                PlainTypes
                    + @"public class ThisConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure()
                           {
                               "
                    + usingList
                    + @" model = new "
                    + usingList
                    + @"();
                               model.Add(1);
                               this.model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ThisMemberWithLocalShadow");
            yield return new TestCaseData(
                "ThisMemberWithParameterShadow",
                PlainTypes
                    + @"public class ThisParameterConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure("
                    + usingList
                    + @" model)
                           {
                               model.Add(1);
                               this.model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ThisMemberWithParameterShadow");
            yield return new TestCaseData(
                "BaseMemberWithLocalShadow",
                PlainTypes
                    + @"public class BaseConfiguration
                       {
                           protected global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();
                       }

                       public class BaseConfigurationConsumer : BaseConfiguration
                       {
                           public void Configure()
                           {
                               "
                    + usingList
                    + @" model = new "
                    + usingList
                    + @"();
                               model.Add(1);
                               base.model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.BaseMemberWithLocalShadow");
            yield return new TestCaseData(
                "CrossTreeBaseMemberWithParameterShadow",
                PlainTypes
                    + @"public class CrossTreeBaseConsumer : CrossTreeBaseConfiguration
                       {
                           public void Configure("
                    + usingList
                    + @" model)
                           {
                               model.Add(1);
                               base.model.Add(typeof(Plain), false);
                           }
                       }",
                @"public class CrossTreeBaseConfiguration
                  {
                      protected ProtoBuf.Meta.RuntimeTypeModel model =
                          ProtoBuf.Meta.RuntimeTypeModel.Create();
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.CrossTreeBaseMemberWithParameterShadow");
            yield return new TestCaseData(
                "DeconstructionSameTree",
                PlainTypes
                    + @"public static class PairHelper
                       {
                           public static (
                               global::ProtoBuf.Meta.RuntimeTypeModel Model,
                               int Value
                           ) Make()
                           {
                               return (
                                   global::ProtoBuf.Meta.RuntimeTypeModel.Create(),
                                   0
                               );
                           }
                       }

                       public static class DeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, value) = PairHelper.Make();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.DeconstructionSameTree");
            yield return new TestCaseData(
                "DeconstructionCrossTree",
                PlainTypes
                    + @"public static class DeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, value) = ModelHelper.Make();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static (
                          ProtoBuf.Meta.RuntimeTypeModel Model,
                          int Value
                      ) Make()
                      {
                          return (
                              ProtoBuf.Meta.RuntimeTypeModel.Create(),
                              0
                          );
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.DeconstructionCrossTree");
            yield return new TestCaseData(
                "NestedParenthesizedDeconstruction",
                PlainTypes
                    + @"public static class NestedDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, (value, ignored)) = ModelHelper.MakeNested();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static (
                          ProtoBuf.Meta.RuntimeTypeModel Model,
                          (int Value, int Other) Nested
                      ) MakeNested()
                      {
                          return (
                              ProtoBuf.Meta.RuntimeTypeModel.Create(),
                              (0, 0)
                          );
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.NestedParenthesizedDeconstruction");
            yield return new TestCaseData(
                "TypedDeconstruction",
                PlainTypes
                    + @"public static class TypedDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               (
                                   ProtoBuf.Meta.RuntimeTypeModel model,
                                   int value
                               ) = ModelHelper.Make();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static (
                          ProtoBuf.Meta.RuntimeTypeModel Model,
                          int Value
                      ) Make()
                      {
                          return (
                              ProtoBuf.Meta.RuntimeTypeModel.Create(),
                              0
                          );
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.TypedDeconstruction");
            yield return new TestCaseData(
                "CustomDeconstructCrossTree",
                PlainTypes
                    + @"public static class CustomDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, value) = ModelHelper.MakePair();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"public sealed class ModelPair
                  {
                      public void Deconstruct(
                          out ProtoBuf.Meta.RuntimeTypeModel model,
                          out int value
                      )
                      {
                          model = ProtoBuf.Meta.RuntimeTypeModel.Create();
                          value = 0;
                      }
                  }

                  public static class ModelHelper
                  {
                      public static ModelPair MakePair()
                      {
                          return new ModelPair();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.CustomDeconstructCrossTree");
            yield return new TestCaseData(
                "DeconstructionPatternCrossTree",
                PlainTypes
                    + @"public static class DeconstructionPatternConfiguration
                       {
                           public static void Configure()
                           {
                               if (ModelHelper.Unwrap() is var (model, value))
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static (
                          ProtoBuf.Meta.RuntimeTypeModel Model,
                          int Value
                      ) Unwrap()
                      {
                          return (
                              ProtoBuf.Meta.RuntimeTypeModel.Create(),
                              0
                          );
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.DeconstructionPatternCrossTree");
            yield return new TestCaseData(
                "ForeachDeconstructionCrossTree",
                PlainTypes
                    + @"public static class ForeachDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               foreach (var (model, value) in ModelHelper.Models())
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static global::System.Collections.Generic.IEnumerable<(
                          ProtoBuf.Meta.RuntimeTypeModel Model,
                          int Value
                      )> Models()
                      {
                          yield return (
                              ProtoBuf.Meta.RuntimeTypeModel.Create(),
                              0
                          );
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ForeachDeconstructionCrossTree");
            yield return new TestCaseData(
                "OutVarHelperSameTree",
                PlainTypes
                    + @"public static class OutHelper
                       {
                           public static bool TryModel(
                               out global::ProtoBuf.Meta.RuntimeTypeModel model
                           )
                           {
                               model = global::ProtoBuf.Meta.RuntimeTypeModel.Create();
                               return true;
                           }
                       }

                       public static class OutConfiguration
                       {
                           public static void Configure()
                           {
                               if (OutHelper.TryModel(out var model))
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.OutVarHelperSameTree");
            yield return new TestCaseData(
                "OutVarHelperCrossTree",
                PlainTypes
                    + @"public static class OutConfiguration
                       {
                           public static void Configure()
                           {
                               if (ModelHelper.TryModel(out var model))
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static bool TryModel(
                          out ProtoBuf.Meta.RuntimeTypeModel model
                      )
                      {
                          model = ProtoBuf.Meta.RuntimeTypeModel.Create();
                          return true;
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.OutVarHelperCrossTree");
            yield return new TestCaseData(
                "OutVarConditionalCrossTree",
                PlainTypes
                    + @"public static class OutConditionalConfiguration
                       {
                           public static void Configure()
                           {
                               if (
                                   ModelHelper.TryModel(out var model)
                                   && model.Add(typeof(Plain), false) != null
                               )
                               {
                               }
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static bool TryModel(
                          out ProtoBuf.Meta.RuntimeTypeModel model
                      )
                      {
                          model = ProtoBuf.Meta.RuntimeTypeModel.Create();
                          return true;
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.OutVarConditionalCrossTree");
            yield return new TestCaseData(
                "VarPatternCrossTree",
                PlainTypes
                    + @"public static class VarPatternConfiguration
                       {
                           public static void Configure()
                           {
                               if (ModelHelper.GetModel() is var model)
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static ProtoBuf.Meta.RuntimeTypeModel GetModel()
                      {
                          return ProtoBuf.Meta.RuntimeTypeModel.Create();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.VarPatternCrossTree");
            yield return new TestCaseData(
                "UsingStatementCrossTree",
                PlainTypes
                    + @"public static class UsingStatementConfiguration
                       {
                           public static void Configure()
                           {
                               using (var scope = ModelHelper.GetScope())
                               {
                                   scope.Model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                @"public sealed class ModelScope : global::System.IDisposable
                  {
                      public ProtoBuf.Meta.RuntimeTypeModel Model { get; } =
                          ProtoBuf.Meta.RuntimeTypeModel.Create();

                      public void Dispose() { }
                  }

                  public static class ModelHelper
                  {
                      public static ModelScope GetScope()
                      {
                          return new ModelScope();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.UsingStatementCrossTree");
            yield return new TestCaseData(
                "UsingDeclarationCrossTree",
                PlainTypes
                    + @"public static class UsingDeclarationConfiguration
                       {
                           public static void Configure()
                           {
                               using var scope = ModelHelper.GetScope();
                               scope.Model.Add(typeof(Plain), false);
                           }
                       }",
                @"public sealed class ModelScope : global::System.IDisposable
                  {
                      public ProtoBuf.Meta.RuntimeTypeModel Model { get; } =
                          ProtoBuf.Meta.RuntimeTypeModel.Create();

                      public void Dispose() { }
                  }

                  public static class ModelHelper
                  {
                      public static ModelScope GetScope()
                      {
                          return new ModelScope();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.UsingDeclarationCrossTree");
            yield return new TestCaseData(
                "ForeachSimpleCrossTree",
                PlainTypes
                    + @"public static class ForeachSimpleConfiguration
                       {
                           public static void Configure()
                           {
                               foreach (var model in ModelHelper.Models())
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                @"public static class ModelHelper
                  {
                      public static global::System.Collections.Generic.IEnumerable<
                          ProtoBuf.Meta.RuntimeTypeModel
                      > Models()
                      {
                          yield return ProtoBuf.Meta.RuntimeTypeModel.Create();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ForeachSimpleCrossTree");
            yield return new TestCaseData(
                "BaseMemberBypassesDerivedMemberShadow",
                PlainTypes
                    + @"public class BaseConfiguration
                       {
                           protected global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();
                       }

                       public class DerivedMemberShadowConfiguration : BaseConfiguration
                       {
                           private global::System.Collections.Generic.List<int> model =
                               new global::System.Collections.Generic.List<int>();

                           public void Configure()
                           {
                               model.Add(1);
                               base.model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.BaseMemberBypassesDerivedMemberShadow");
            yield return new TestCaseData(
                "BasePropertyBypassesDerivedMemberShadow",
                PlainTypes
                    + @"public class BaseConfiguration
                       {
                           protected global::ProtoBuf.Meta.RuntimeTypeModel Model { get; } =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();
                       }

                       public class DerivedPropertyShadowConfiguration : BaseConfiguration
                       {
                           private global::System.Collections.Generic.List<int> Model =
                               new global::System.Collections.Generic.List<int>();

                           public void Configure()
                           {
                               Model.Add(1);
                               base.Model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.BasePropertyBypassesDerivedMemberShadow");
            yield return new TestCaseData(
                "ExtensionDeconstructSplitTree",
                PlainTypes
                    + @"public sealed class ModelPair { }

                       public static class ExtensionDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, value) = ModelHelper.MakePair();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"public static class PairExtensions
                  {
                      public static void Deconstruct(
                          this ModelPair pair,
                          out ProtoBuf.Meta.RuntimeTypeModel model,
                          out int value
                      )
                      {
                          model = ProtoBuf.Meta.RuntimeTypeModel.Create();
                          value = 0;
                      }
                  }

                  public static class ModelHelper
                  {
                      public static ModelPair MakePair()
                      {
                          return new ModelPair();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ExtensionDeconstructSplitTree");
            yield return new TestCaseData(
                "GenericExtensionDeconstructSplitTree",
                PlainTypes
                    + @"public sealed class ModelPair<T> { }

                       public static class GenericExtensionDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, value) = ModelHelper.MakePair();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"public static class PairExtensions
                  {
                      public static void Deconstruct<T>(
                          this ModelPair<T> pair,
                          out ProtoBuf.Meta.RuntimeTypeModel model,
                          out T value
                      )
                      {
                          model = ProtoBuf.Meta.RuntimeTypeModel.Create();
                          value = default(T);
                      }
                  }

                  public static class ModelHelper
                  {
                      public static ModelPair<int> MakePair()
                      {
                          return new ModelPair<int>();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.GenericExtensionDeconstructSplitTree");
            yield return new TestCaseData(
                "GlobalUsingAliasExtensionDeconstructSplitTree",
                PlainTypes
                    + @"public static class GlobalUsingExtensionDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, value) = ModelHelper.MakePair();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"global using ModelPairAlias = ModelPair;

                  public sealed class ModelPair { }

                  public static class PairExtensions
                  {
                      public static void Deconstruct(
                          this ModelPair pair,
                          out ProtoBuf.Meta.RuntimeTypeModel model,
                          out int value
                      )
                      {
                          model = ProtoBuf.Meta.RuntimeTypeModel.Create();
                          value = 0;
                      }
                  }

                  public static class ModelHelper
                  {
                      public static ModelPairAlias MakePair()
                      {
                          return new ModelPairAlias();
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName(
                "RuntimeModelMigrationPrescreen.GlobalUsingAliasExtensionDeconstructSplitTree"
            );
            yield return new TestCaseData(
                "GlobalUsingAliasOnExtensionReceiverExact",
                @"using ProtoBuf.Meta;
                  public class Plain { public int Value; }
                  public static class AliasReceiverDeconstructionConfiguration
                  {
                      public static void Configure()
                      {
                          var (model, value) = ModelHelper.MakePair();
                          model.Add(typeof(Plain), false);
                      }
                  }",
                @"global using ModelPairAlias = ModelPair;
                  using ProtoBuf.Meta;
                  public sealed class ModelPair
                  {
                      public RuntimeTypeModel Model;
                      public int Value;
                  }

                  public static class PairExtensions
                  {
                      public static void Deconstruct(
                          this ModelPairAlias pair,
                          out RuntimeTypeModel model,
                          out int value
                      )
                      {
                          model = pair.Model ?? RuntimeTypeModel.Create();
                          value = pair.Value;
                      }
                  }

                  public static class ModelHelper
                  {
                      public static ModelPair MakePair()
                      {
                          return new ModelPair
                          {
                              Model = RuntimeTypeModel.Create(),
                              Value = 0,
                          };
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.GlobalUsingAliasOnExtensionReceiverExact");
            yield return new TestCaseData(
                "FileUsingAliasOnExtensionReceiver",
                PlainTypes
                    + @"public static class FileAliasReceiverDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, value) = ModelHelper.MakePair();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"using ModelPairAlias = ModelPair;
                  using ProtoBuf.Meta;
                  public sealed class ModelPair
                  {
                      public RuntimeTypeModel Model;
                      public int Value;
                  }

                  public static class PairExtensions
                  {
                      public static void Deconstruct(
                          this ModelPairAlias pair,
                          out RuntimeTypeModel model,
                          out int value
                      )
                      {
                          model = pair.Model ?? RuntimeTypeModel.Create();
                          value = pair.Value;
                      }
                  }

                  public static class ModelHelper
                  {
                      public static ModelPair MakePair()
                      {
                          return new ModelPair
                          {
                              Model = RuntimeTypeModel.Create(),
                              Value = 0,
                          };
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.FileUsingAliasOnExtensionReceiver");
            yield return new TestCaseData(
                "ConstructedGenericAliasOnExtensionReceiver",
                PlainTypes
                    + @"public static class ConstructedAliasReceiverDeconstructionConfiguration
                       {
                           public static void Configure()
                           {
                               var (model, value) = ModelHelper.MakePair();
                               model.Add(typeof(Plain), false);
                           }
                       }",
                @"using ModelPairAlias = ModelPair<int>;
                  using ProtoBuf.Meta;
                  public sealed class ModelPair<T>
                  {
                      public RuntimeTypeModel Model;
                      public T Value;
                  }

                  public static class PairExtensions
                  {
                      public static void Deconstruct(
                          this ModelPairAlias pair,
                          out RuntimeTypeModel model,
                          out int value
                      )
                      {
                          model = pair.Model ?? RuntimeTypeModel.Create();
                          value = pair.Value;
                      }
                  }

                  public static class ModelHelper
                  {
                      public static ModelPair<int> MakePair()
                      {
                          return new ModelPair<int>
                          {
                              Model = RuntimeTypeModel.Create(),
                              Value = 0,
                          };
                      }
                  }",
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ConstructedGenericAliasOnExtensionReceiver");
            yield return new TestCaseData(
                "DelegateParameterDoesNotShadowField",
                PlainTypes
                    + @"public class DelegateParameterConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public delegate void Callback(
                               global::System.Collections.Generic.List<int> model
                           );

                           public void Configure()
                           {
                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.DelegateParameterDoesNotShadowField");
            yield return new TestCaseData(
                "ConversionOperatorParameterDoesNotShadowField",
                PlainTypes
                    + @"public class ConversionParameterConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public static explicit operator ConversionParameterConfiguration(
                               global::System.Collections.Generic.List<int> model
                           )
                           {
                               return null;
                           }

                           public void Configure()
                           {
                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName(
                "RuntimeModelMigrationPrescreen.ConversionOperatorParameterDoesNotShadowField"
            );
            yield return new TestCaseData(
                "SwitchArmPatternDoesNotShadowFallbackArm",
                PlainTypes
                    + @"public class SwitchArmConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public int Configure(object input)
                           {
                               return input switch
                               {
                                   global::System.Collections.Generic.List<int> model =>
                                       model.Count,
                                   _ => model.Add(typeof(Plain), false) != null ? 1 : 0,
                               };
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.SwitchArmPatternDoesNotShadowFallbackArm");
            yield return new TestCaseData(
                "DeconstructingForEachScope",
                PlainTypes
                    + @"public class ForeachDeconstructionScopeConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure(
                               (global::System.Collections.Generic.List<int> model, int count)[] pairs
                           )
                           {
                               foreach (
                                   (
                                       global::System.Collections.Generic.List<int> model,
                                       int count
                                   ) in pairs
                               )
                               {
                               }

                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.DeconstructingForEachScope");
            yield return new TestCaseData(
                "ImplicitSetterValueShadowsField",
                PlainTypes
                    + @"public class SetterValueConfiguration
                       {
                           private global::System.Collections.Generic.List<int> value =
                               new global::System.Collections.Generic.List<int>();

                           public global::ProtoBuf.Meta.RuntimeTypeModel Model
                           {
                               set
                               {
                                   value.Add(typeof(Plain), false);
                               }
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ImplicitSetterValueShadowsField");
            yield return new TestCaseData(
                "QueryVariableShadowsField",
                @"using System.Linq;"
                    + PlainTypes
                    + @"public class QueryVariableConfiguration
                       {
                           private global::System.Collections.Generic.List<int> model =
                               new global::System.Collections.Generic.List<int>();

                           private global::ProtoBuf.Meta.RuntimeTypeModel[] models =
                               new[] { global::ProtoBuf.Meta.RuntimeTypeModel.Create() };

                           public void Configure()
                           {
                               var registered =
                                   from model in models
                                   select model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.QueryVariableShadowsField");
            yield return new TestCaseData(
                "BaseGenericMemberBypassesDerivedField",
                PlainTypes
                    + @"public class GenericBaseConfiguration<T>
                       {
                           protected T model = default(T);
                       }

                       public class GenericDerivedConfiguration :
                           GenericBaseConfiguration<global::ProtoBuf.Meta.RuntimeTypeModel>
                       {
                           private global::System.Collections.Generic.List<int> model =
                               new global::System.Collections.Generic.List<int>();

                           public void Configure()
                           {
                               base.model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.BaseGenericMemberBypassesDerivedField");
            yield return new TestCaseData(
                "ThisNestedMemberIgnoresEnclosingField",
                PlainTypes
                    + @"public class EnclosingConfiguration
                       {
                           private global::System.Collections.Generic.List<int> model =
                               new global::System.Collections.Generic.List<int>();

                           public class NestedConfiguration : BaseRuntimeModelConfiguration
                           {
                               public void Configure()
                               {
                                   this.model.Add(typeof(Plain), false);
                               }
                           }
                       }

                       public class BaseRuntimeModelConfiguration
                       {
                           protected global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ThisNestedMemberIgnoresEnclosingField");
            yield return new TestCaseData(
                "NestedBareMemberIgnoresEnclosingField",
                PlainTypes
                    + @"public class BareEnclosingConfiguration
                       {
                           private global::System.Collections.Generic.List<int> model =
                               new global::System.Collections.Generic.List<int>();

                           public class NestedConfiguration : BareBaseConfiguration
                           {
                               public void Configure()
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }

                       public class BareBaseConfiguration
                       {
                           protected global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.NestedBareMemberIgnoresEnclosingField");
            yield return new TestCaseData(
                "WhilePatternDoesNotLeakPastLoop",
                PlainTypes
                    + @"public class WhilePatternConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure(object[] items)
                           {
                               int index = 0;
                               while (
                                   index < items.Length
                                   && items[index] is global::System.Collections.Generic.List<int> model
                               )
                               {
                                   index++;
                               }

                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.WhilePatternDoesNotLeakPastLoop");
            yield return new TestCaseData(
                "ForPatternDoesNotLeakPastLoop",
                PlainTypes
                    + @"public class ForPatternConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure(object input)
                           {
                               for (
                                   ;
                                   input is global::System.Collections.Generic.List<int> model;
                               )
                               {
                                   break;
                               }

                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.ForPatternDoesNotLeakPastLoop");
            yield return new TestCaseData(
                "DoPatternDoesNotLeakPastLoop",
                PlainTypes
                    + @"public class DoPatternConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure(object input)
                           {
                               do
                               {
                                   input = null;
                               } while (
                                   input is global::System.Collections.Generic.List<int> model
                               );

                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.DoPatternDoesNotLeakPastLoop");
            yield return new TestCaseData(
                "CatchFilterPatternDoesNotLeakPastCatch",
                PlainTypes
                    + @"public class CatchFilterPatternConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure(object input)
                           {
                               try
                               {
                               }
                               catch (global::System.Exception) when (
                                   input is global::System.Collections.Generic.List<int> model
                               )
                               {
                               }

                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.CatchFilterPatternDoesNotLeakPastCatch");
            yield return new TestCaseData(
                "DiscardLambdaParametersDoNotShadowField",
                PlainTypes
                    + @"public class DiscardLambdaConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel _ =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure()
                           {
                               global::System.Action<
                                   global::System.Collections.Generic.List<int>,
                                   global::System.Collections.Generic.List<int>
                               > register = (
                                   global::System.Collections.Generic.List<int> _,
                                   global::System.Collections.Generic.List<int> _
                               ) => _.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.DiscardLambdaParametersDoNotShadowField");
            yield return new TestCaseData(
                "MultiDeclaratorLocalEligibleInLaterInitializer",
                PlainTypes
                    + @"public class MultiDeclaratorConfiguration
                       {
                           private global::System.Collections.Generic.List<int> model =
                               new global::System.Collections.Generic.List<int>();

                           public void Configure()
                           {
                               global::ProtoBuf.Meta.RuntimeTypeModel model =
                                       global::ProtoBuf.Meta.RuntimeTypeModel.Create(),
                                   ignored =
                                       model.Add(typeof(Plain), false) == null ? null : model;
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName(
                "RuntimeModelMigrationPrescreen.MultiDeclaratorLocalEligibleInLaterInitializer"
            );
            yield return new TestCaseData(
                "InferredForeachArrayVariable",
                PlainTypes
                    + @"public class InferredForeachArrayConfiguration
                       {
                           public void Configure()
                           {
                               foreach (
                                   var model in new[]
                                   {
                                       global::ProtoBuf.Meta.RuntimeTypeModel.Create(),
                                   }
                               )
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.InferredForeachArrayVariable");
            yield return new TestCaseData(
                "InferredDeconstructedForeachArrayVariable",
                PlainTypes
                    + @"public class InferredDeconstructedForeachArrayConfiguration
                       {
                           public void Configure()
                           {
                               foreach (
                                   var (model, index) in new[]
                                   {
                                       (global::ProtoBuf.Meta.RuntimeTypeModel.Create(), 0),
                                   }
                               )
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.InferredDeconstructedForeachArrayVariable");
            yield return new TestCaseData(
                "QueryContinuationExcludesOuterRangeVariable",
                @"using System.Linq;"
                    + PlainTypes
                    + @"public class QueryContinuationConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel x =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure()
                           {
                               var query =
                                   from global::System.Collections.Generic.List<int> x in new[]
                                   {
                                       new global::System.Collections.Generic.List<int>(),
                                   }
                                   select x
                                   into g
                                   select x.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.QueryContinuationExcludesOuterRangeVariable");
            yield return new TestCaseData(
                "JoinVariableInEqualsRightExpression",
                @"using System.Linq;"
                    + PlainTypes
                    + @"public class JoinRightExpressionConfiguration
                       {
                           private global::System.Collections.Generic.List<int> model =
                               new global::System.Collections.Generic.List<int>();

                           public void Configure()
                           {
                               var query =
                                   from x in new[] { 1 }
                                   join model in new[]
                                   {
                                       global::ProtoBuf.Meta.RuntimeTypeModel.Create(),
                                   }
                                       on 0
                                       equals
                                           model.Add(typeof(Plain), false) != null ? 1 : 0
                                   select x;
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.JoinVariableInEqualsRightExpression");
            yield return new TestCaseData(
                "LocalDeconstructionArrayNotNonProtobuf",
                PlainTypes
                    + @"public static class ArrayModelExtensions
                       {
                           public static void Deconstruct(
                               this global::ProtoBuf.Meta.RuntimeTypeModel[] models,
                               out global::ProtoBuf.Meta.RuntimeTypeModel model,
                               out int value
                           )
                           {
                               model = models.Length == 0
                                   ? global::ProtoBuf.Meta.RuntimeTypeModel.Create()
                                   : models[0];
                               value = 0;
                           }
                       }

                       public class LocalDeconstructionConfiguration
                       {
                           public void Configure()
                           {
                               var (model, value) = new[]
                               {
                                   global::ProtoBuf.Meta.RuntimeTypeModel.Create(),
                               };
                               model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.LocalDeconstructionArrayNotNonProtobuf");
            yield return new TestCaseData(
                "ForEachHeaderLambdaDeclarationDoesNotScopeLoopBody",
                PlainTypes
                    + @"public class ForEachHeaderLambdaConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           private static bool Try(
                               out global::System.Collections.Generic.List<int> value
                           )
                           {
                               value = new global::System.Collections.Generic.List<int>();
                               return true;
                           }

                           private static (int a, int b)[] Make(
                               global::System.Func<int, bool> callback
                           )
                           {
                               callback(0);
                               return new[] { (0, 1) };
                           }

                           public void Configure()
                           {
                               foreach (
                                   var (a, b) in Make(
                                       ignored =>
                                           Try(
                                               out global::System.Collections.Generic.List<int> model
                                           )
                                   )
                               )
                               {
                                   model.Add(typeof(Plain), false);
                               }
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName(
                "RuntimeModelMigrationPrescreen.ForEachHeaderLambdaDeclarationDoesNotScopeLoopBody"
            );
            yield return new TestCaseData(
                "NestedQueryContinuationExcludesPreviousRangeVariable",
                @"using System.Linq;"
                    + PlainTypes
                    + @"public class NestedQueryContinuationConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel y =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure()
                           {
                               var query =
                                   from global::System.Collections.Generic.List<int> x in new[]
                                   {
                                       new global::System.Collections.Generic.List<int>(),
                                   }
                                   select x
                                   into g
                                   from global::System.Collections.Generic.List<int> y in new[]
                                   {
                                       new global::System.Collections.Generic.List<int>(),
                                   }
                                   select y
                                   into h
                                   select y.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName(
                "RuntimeModelMigrationPrescreen.NestedQueryContinuationExcludesPreviousRangeVariable"
            );
            yield return new TestCaseData(
                "JoinRangeVariableEndsAtGroupJoinInto",
                @"using System.Linq;"
                    + PlainTypes
                    + @"public class JoinIntoScopeConfiguration
                       {
                           private global::ProtoBuf.Meta.RuntimeTypeModel model =
                               global::ProtoBuf.Meta.RuntimeTypeModel.Create();

                           public void Configure()
                           {
                               var query =
                                   from x in new[] { 1 }
                                   join global::System.Collections.Generic.List<int> model in new[]
                                   {
                                       new global::System.Collections.Generic.List<int>(),
                                   }
                                       on 0 equals 0 into g
                                   select model.Add(typeof(Plain), false);
                           }
                       }",
                null,
                "RuntimeTypeModel.Add"
            ).SetName("RuntimeModelMigrationPrescreen.JoinRangeVariableEndsAtGroupJoinInto");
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

        private static void AssertRegistrationShape(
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
            string[] actualApis = new string[matches.Length];
            for (int index = 0; index < matches.Length; ++index)
            {
                string message = matches[index].GetMessage();
                int closingQuote = message.IndexOf('\'', 1);
                Assert.IsTrue(
                    message.StartsWith("'", StringComparison.Ordinal) && 1 < closingQuote,
                    label + ": unexpected diagnostic message " + message
                );
                actualApis[index] = message.Substring(1, closingQuote - 1);
            }

            string[] expectedNames = expected
                .Select(api => "ProtoBuf.Meta." + api)
                .OrderBy(api => api, StringComparer.Ordinal)
                .ToArray();
            Array.Sort(actualApis, StringComparer.Ordinal);
            CollectionAssert.AreEqual(
                expectedNames,
                actualApis,
                label
                    + ": expected "
                    + string.Join("|", expectedNames)
                    + " but got "
                    + string.Join("|", actualApis)
            );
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
        public void GlobalStaticImportDoesNotSelectOrdinaryAddTree()
        {
            CSharpCompilation compilation = Compile(
                @"global using static global::ProtoBuf.Meta.RuntimeTypeModel;" + OrdinaryTree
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

        [Test]
        public void ThisMemberHidingProtobufBaseDoesNotSelectTree()
        {
            const string source =
                @"public class BaseConfiguration
                  {
                      protected ProtoBuf.Meta.RuntimeTypeModel model =
                          ProtoBuf.Meta.RuntimeTypeModel.Create();
                  }

                  public class DerivedHidingConfiguration : BaseConfiguration
                  {
                      private global::System.Collections.Generic.List<int> model =
                          new global::System.Collections.Generic.List<int>();

                      public void Configure()
                      {
                          this.model.Add(1);
                      }
                  }";
            CSharpCompilation compilation = Compile(source);
            List<InvocationExpressionSyntax> registrations = FindRegistrations(compilation);
            Assert.IsNotEmpty(registrations);
            HashSet<SyntaxTree> selected = RuntimeModelRegistrationPrescreen.SelectTrees(
                compilation,
                registrations
            );
            Assert.IsEmpty(selected);
            ImmutableArray<Diagnostic> diagnostics = RunGenerator(source);
            Assert.IsEmpty(
                diagnostics.Where(diagnostic =>
                    string.Equals(diagnostic.Id, DiagnosticId, StringComparison.Ordinal)
                )
            );
        }

        [Test]
        public void UnknownTypedReceiversSelectTreeConservativelyWithoutDiagnostics()
        {
            string[] sources =
            {
                @"public sealed class UnknownCollection
                  {
                      public void Add(int value)
                      {
                      }

                      public void AddSubType(int tag, global::System.Type type)
                      {
                      }

                      public void SetSurrogate(global::System.Type type)
                      {
                      }
                  }

                  public static class Configuration
                  {
                      public static void Configure(UnknownCollection collection)
                      {
                          collection.Add(1);
                          collection.AddSubType(2, typeof(int));
                          collection.SetSurrogate(typeof(int));
                      }
                  }",
                @"public sealed class UnknownCollection
                  {
                      public void Add(int value)
                      {
                      }
                  }

                  public static class UnknownFactory
                  {
                      public static UnknownCollection Create()
                      {
                          return new UnknownCollection();
                      }
                  }

                  public static class Configuration
                  {
                      public static void Configure()
                      {
                          var unknown = UnknownFactory.Create();
                          unknown.Add(1);
                      }
                  }",
            };
            foreach (string source in sources)
            {
                CSharpCompilation compilation = Compile(source);
                List<InvocationExpressionSyntax> registrations = FindRegistrations(compilation);
                Assert.IsNotEmpty(registrations);
                HashSet<SyntaxTree> selected = RuntimeModelRegistrationPrescreen.SelectTrees(
                    compilation,
                    registrations
                );
                Assert.AreEqual(1, selected.Count);
                Assert.IsTrue(selected.Contains(compilation.SyntaxTrees.First()));
                ImmutableArray<Diagnostic> diagnostics = RunGenerator(source);
                Assert.IsEmpty(
                    diagnostics.Where(diagnostic =>
                        string.Equals(diagnostic.Id, DiagnosticId, StringComparison.Ordinal)
                    )
                );
            }
        }

        [TestCaseSource(nameof(RegistrationShapes))]
        public void RegistrationShapesAreSelectedAndDiagnosed(
            string label,
            string registrationSource,
            string supportSource,
            string expectedApis
        )
        {
            AssertRegistrationShape(label, registrationSource, supportSource, expectedApis);
        }

        [TestCaseSource(nameof(AdversarialPrescreenCases))]
        public void AdversarialPrescreenFormsAreSelectedAndDiagnosed(
            string label,
            string registrationSource,
            string supportSource,
            string expectedApis
        )
        {
            AssertRegistrationShape(label, registrationSource, supportSource, expectedApis);
        }
    }
}
