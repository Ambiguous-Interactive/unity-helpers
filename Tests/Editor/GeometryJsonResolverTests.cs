// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization.Metadata;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Serialization;

    /// <summary>Checks existing saves that replace package metadata with reflection contracts.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class GeometryJsonResolverTests
    {
        private static void CheckSavedNames(
            Action<JsonSerializerOptions, IJsonTypeInfoResolver> install,
            bool useExtension = false,
            bool copyAndPrepend = false
        )
        {
            int callbacks = 0;
            void Rename(JsonTypeInfo info)
            {
                if (
                    info.Type != typeof(Circle)
                    && info.Type != typeof(BoundingBox3D)
                    && info.Type != typeof(Save)
                )
                {
                    return;
                }

                ++callbacks;
                Assert.AreEqual(JsonTypeInfoKind.Object, info.Kind);
                Assert.IsNotEmpty(info.Properties);
                foreach (JsonPropertyInfo property in info.Properties)
                {
                    property.Name = "saved_" + property.Name;
                }
            }

            DefaultJsonTypeInfoResolver resolver = new();
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            if (useExtension)
            {
                install(options, resolver.WithAddedModifier(Rename));
            }
            else
            {
                resolver.Modifiers.Add(Rename);
                install(options, resolver);
            }

            if (copyAndPrepend)
            {
                options = new JsonSerializerOptions(options);
                options.TypeInfoResolverChain.Insert(0, new DatesOnly());
            }

            const string SavedGame = "{\"saved_Gold\":45}";
            Assert.IsTrue(
                Serializer.TryJsonDeserialize(SavedGame, out Save game, options: options)
            );
            Assert.AreEqual(45, game.Gold);
            Assert.AreEqual(SavedGame, Serializer.JsonStringify(game, options));

            const string SavedCircle = "{\"saved_center\":{\"x\":1,\"y\":2},\"saved_radius\":3}";
            Circle expected = new(new Vector2(1f, 2f), 3f);
            Assert.IsTrue(
                Serializer.TryJsonDeserialize(SavedCircle, out Circle circle, options: options)
            );
            Assert.AreEqual(expected, circle);
            Assert.AreEqual(SavedCircle, Serializer.JsonStringify(expected, options));

            const string SavedBox =
                "{\"saved_min\":{\"x\":0,\"y\":0,\"z\":0},\"saved_max\":{\"x\":1,\"y\":1,\"z\":1}}";
            BoundingBox3D box = new(Vector3.zero, Vector3.one);
            byte[] bytes = Encoding.UTF8.GetBytes(SavedBox);
            Assert.AreEqual(
                box,
                Serializer.JsonDeserialize<BoundingBox3D>(bytes, options: options)
            );
            CollectionAssert.AreEqual(bytes, Serializer.JsonSerialize(box, options));
            Assert.AreEqual(3, callbacks);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AReplacementResolverSeesBothObjectContractsOnce(bool useExtension)
        {
            CheckSavedNames(
                static (options, resolver) => options.TypeInfoResolver = resolver,
                useExtension
            );
        }

        [Test]
        public void AWrapperStillSeesTheSavedMembers()
        {
            CheckSavedNames(
                static (options, resolver) => options.TypeInfoResolver = new Wrapper(resolver)
            );
        }

        [Test]
        public void CombinedResolversStillSeeTheSavedMembers()
        {
            CheckSavedNames(
                static (options, resolver) =>
                    options.TypeInfoResolver = JsonTypeInfoResolver.Combine(
                        resolver,
                        new DefaultJsonTypeInfoResolver()
                    )
            );
        }

        [Test]
        public void AppendingAResolverStillGivesItPriority()
        {
            CheckSavedNames(
                static (options, resolver) => options.TypeInfoResolverChain.Add(resolver)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PrependingAndAppendingKeepTheSavedNames(bool prependFirst)
        {
            CheckSavedNames(
                (options, resolver) =>
                {
                    if (prependFirst)
                    {
                        options.TypeInfoResolverChain.Insert(0, new DatesOnly());
                        options.TypeInfoResolverChain.Add(resolver);
                    }
                    else
                    {
                        options.TypeInfoResolverChain.Add(resolver);
                        options.TypeInfoResolverChain.Insert(0, new DatesOnly());
                    }
                }
            );
        }

        [Test]
        public void ACopyKeepsTheResolverWhenAnotherIsPrepended()
        {
            CheckSavedNames(
                static (options, resolver) => options.TypeInfoResolverChain.Add(resolver),
                copyAndPrepend: true
            );
        }

        [Test]
        public void WrappingAnAppendedResolverKeepsTheSavedNames()
        {
            CheckSavedNames(
                static (options, resolver) =>
                {
                    // System.Text.Json 8 mutates an existing chain when its resolver is replaced.
                    // Wrapping that live chain on the same options would make it call itself.
                    JsonSerializerOptions source = Serializer.CreateFastJsonOptions();
                    source.TypeInfoResolverChain.Add(resolver);
                    options.TypeInfoResolver = source.TypeInfoResolver.WithAddedModifier(static _ =>
                    { });
                }
            );
        }

        [Test]
        public void AResolverInsideNestedChainsKeepsTheSavedNames()
        {
            CheckSavedNames(
                static (options, resolver) =>
                    options.TypeInfoResolver = JsonTypeInfoResolver.Combine(
                        new DatesOnly(),
                        JsonTypeInfoResolver
                            .Combine(options.TypeInfoResolver, resolver)
                            .WithAddedModifier(static _ => { })
                    )
            );
        }

        [Test]
        public void AResolverInstalledOnlyWhenMissingKeepsTheSavedNames()
        {
            CheckSavedNames(static (options, resolver) => options.TypeInfoResolver ??= resolver);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClosedResolversStillRefuseUnregisteredTypes(bool combine)
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            if (combine)
            {
                options.TypeInfoResolver = JsonTypeInfoResolver.Combine(
                    new DatesOnly(),
                    options.TypeInfoResolver
                );
            }
            else
            {
                options.TypeInfoResolverChain.Insert(0, new DatesOnly());
            }

            Assert.IsFalse(Serializer.TryJsonDeserialize("{}", out Save game, options: options));
            Assert.IsTrue(game == null);
            SerializationCorruptDataException failure =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonStringify(new Save(45), options)
                );
            Assert.IsInstanceOf<NotSupportedException>(failure.InnerException);
        }

        [Test]
        public void OptionsAlreadyFrozenBySystemTextJsonKeepTheirMetadata()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            const string Text = "{\"min\":{},\"max\":{}}";
            BoundingBox3D expected = JsonSerializer.Deserialize<BoundingBox3D>(Text, options);
            IJsonTypeInfoResolver resolver = options.TypeInfoResolver;
            Assert.IsTrue(options.IsReadOnly);
            Assert.AreEqual(
                expected,
                Serializer.JsonDeserialize<BoundingBox3D>(Text, options: options)
            );
            Assert.AreSame(resolver, options.TypeInfoResolver);
        }

        private sealed class Save
        {
            public int Gold { get; set; }

            public Save(int gold)
            {
                Gold = gold;
            }
        }

        private sealed class DatesOnly : IJsonTypeInfoResolver
        {
            public JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
            {
                return type == typeof(DateTime)
                    ? new DefaultJsonTypeInfoResolver().GetTypeInfo(type, options)
                    : null;
            }
        }

        private sealed class Wrapper : IJsonTypeInfoResolver
        {
            private readonly IJsonTypeInfoResolver _inner;

            internal Wrapper(IJsonTypeInfoResolver inner)
            {
                _inner = inner;
            }

            public JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
            {
                return _inner.GetTypeInfo(type, options);
            }
        }
    }
}
