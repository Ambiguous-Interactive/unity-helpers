// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class GeometryJsonTests
    {
        private static IEnumerable<TestCaseData> SavedValues()
        {
            yield return Saved(
                    BoundingBox3D.Empty,
                    "{\"Center\":{\"x\":0,\"y\":0,\"z\":0},\"Size\":{\"x\":0,\"y\":0,\"z\":0},\"Volume\":0,\"IsEmpty\":true,\"min\":{\"x\":0,\"y\":0,\"z\":0},\"max\":{\"x\":0,\"y\":0,\"z\":0}}",
                    "{\"min\":{\"x\":0,\"y\":0,\"z\":0},\"max\":{\"x\":0,\"y\":0,\"z\":0}}"
                )
                .SetName("GeometryJson.Keeps.Empty");
            yield return Saved(
                new BoundingBox3D(new Vector3(-1f, 2f, 3.5f), new Vector3(4f, 5f, 6f)),
                "{\"Center\":{\"x\":1.5,\"y\":3.5,\"z\":4.75},\"Size\":{\"x\":5,\"y\":3,\"z\":2.5},\"Volume\":37.5,\"IsEmpty\":false,\"min\":{\"x\":-1,\"y\":2,\"z\":3.5},\"max\":{\"x\":4,\"y\":5,\"z\":6}}",
                "{\"min\":{\"x\":-1,\"y\":2,\"z\":3.5},\"max\":{\"x\":4,\"y\":5,\"z\":6}}"
            );
            yield return Saved(
                new Line2D(Vector2.zero, new Vector2(0f, 2f)),
                "{\"Length\":2,\"LengthSquared\":4,\"Direction\":{\"x\":0,\"y\":2},\"NormalizedDirection\":{\"x\":0,\"y\":1},\"from\":{\"x\":0,\"y\":0},\"to\":{\"x\":0,\"y\":2}}",
                "{\"from\":{\"x\":0,\"y\":0},\"to\":{\"x\":0,\"y\":2}}"
            );
            yield return Saved(
                new Line3D(Vector3.zero, new Vector3(0f, 0f, -1f)),
                "{\"Length\":1,\"LengthSquared\":1,\"Direction\":{\"x\":0,\"y\":0,\"z\":-1},\"NormalizedDirection\":{\"x\":0,\"y\":0,\"z\":-1},\"from\":{\"x\":0,\"y\":0,\"z\":0},\"to\":{\"x\":0,\"y\":0,\"z\":-1}}",
                "{\"from\":{\"x\":0,\"y\":0,\"z\":0},\"to\":{\"x\":0,\"y\":0,\"z\":-1}}"
            );
            yield return Saved(
                new Circle(new Vector2(-2f, 1f), 3f),
                "{\"center\":{\"x\":-2,\"y\":1},\"radius\":3}"
            );
            yield return Saved(
                new Sphere(new Vector3(1f, 2f, 3f), 5f),
                "{\"center\":{\"x\":1,\"y\":2,\"z\":3},\"radius\":5}"
            );
            yield return Saved(
                new Parabola(maxHeight: 3f, length: 8f),
                "{\"VertexX\":4,\"Vertex\":{\"Item1\":4,\"Item2\":3},\"XRange\":{\"Item1\":0,\"Item2\":8},\"Length\":8,\"A\":-0.1875,\"B\":1.5,\"MaxHeight\":3}",
                "{\"Length\":8,\"A\":-0.1875,\"B\":1.5,\"MaxHeight\":3}"
            );
        }

        private static TestCaseData Saved<T>(T value, string normal, string fast = null)
        {
            Action verify = () =>
            {
                Assert.AreEqual(normal, Serializer.JsonStringify(value));
                Assert.AreEqual(value, Serializer.JsonDeserialize<T>(normal));
                byte[] bytes = Encoding.UTF8.GetBytes(fast ?? normal);
                CollectionAssert.AreEqual(bytes, Serializer.JsonSerializeFast(value));
                Assert.AreEqual(value, Serializer.JsonDeserializeFast<T>(bytes));
            };
            return new TestCaseData(verify).SetName("GeometryJson.Keeps." + typeof(T).Name);
        }

        [TestCaseSource(nameof(SavedValues))]
        public void TheSavedTextStillReadsAndWrites(Action verify)
        {
            verify();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EmptyDoesNotAcquireAnIntersectionAtTheOrigin(bool pretty)
        {
            string text = Serializer.JsonStringify(BoundingBox3D.Empty, pretty);
            BoundingBox3D restored = Serializer.JsonDeserialize<BoundingBox3D>(text);
            Assert.AreEqual(BoundingBox3D.Empty, restored);
            Assert.IsTrue(restored.IsEmpty);
            Assert.IsFalse(restored.Contains(Vector3.zero));
            Line3D crossing = new(Vector3.left, Vector3.right);
            Assert.IsFalse(crossing.Intersects(restored));
        }

        [TestCase(0f)]
        [TestCase(1e-8f)]
        [TestCase(-2f)]
        public void AConstructedFlatBoxKeepsItsThickness(float coordinate)
        {
            Vector3 corner = Vector3.one * coordinate;
            BoundingBox3D box = new(corner, corner);
            Assert.IsFalse(box.IsEmpty);
            Assert.AreEqual(
                box,
                Serializer.JsonDeserialize<BoundingBox3D>(Serializer.JsonStringify(box))
            );
            Assert.AreEqual(
                box,
                Serializer.JsonDeserializeFast<BoundingBox3D>(Serializer.JsonSerializeFast(box))
            );
        }

        [Test]
        public void OnlyExactZeroCornersRepresentEmpty()
        {
            const string Flat = "{\"min\":{\"x\":1E-8},\"max\":{\"x\":1E-8},\"IsEmpty\":true}";
            Vector3 corner = new(1e-8f, 0f, 0f);
            BoundingBox3D expected = new(corner, corner);
            Assert.AreEqual(expected, Serializer.JsonDeserialize<BoundingBox3D>(Flat));
            Assert.AreEqual(
                expected,
                Serializer.JsonDeserializeFast<BoundingBox3D>(Encoding.UTF8.GetBytes(Flat))
            );
            const string Tiny = "{\"max\":{\"x\":1E-8,\"y\":1E-9,\"z\":1E-10}}";
            BoundingBox3D tiny = Serializer.JsonDeserialize<BoundingBox3D>(Tiny);
            Assert.IsFalse(tiny.IsEmpty);
            Assert.IsTrue(tiny.max.Equals(new Vector3(1e-8f, 1e-9f, 1e-10f)));
        }

        [TestCase("null")]
        [TestCase("[]")]
        [TestCase("{\"max\":")]
        [TestCase("{\"min\":null}")]
        [TestCase("{\"min\":{\"x\":1},\"max\":{\"x\":0}}")]
        [TestCase("{\"max\":{\"x\":\"NaN\"}}")]
        public void InvalidBoxDoesNotBecomeEmpty(string json)
        {
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<BoundingBox3D>(json)
            );
            Assert.IsFalse(Serializer.TryJsonDeserialize(json, out BoundingBox3D _));
            Assert.IsFalse(
                Serializer.TryJsonDeserializeFast(Encoding.UTF8.GetBytes(json), out BoundingBox3D _)
            );
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void PresetsKeepTheResolverOpenUntilFirstUse(bool copy, bool useBytes)
        {
            const string Text = "{\"min\":{},\"max\":{}}";
            byte[] bytes = Encoding.UTF8.GetBytes(Text);
            foreach (
                JsonSerializerOptions source in new[]
                {
                    Serializer.CreateNormalJsonOptions(),
                    Serializer.CreatePrettyJsonOptions(),
                    Serializer.CreateFastJsonOptions(),
                }
            )
            {
                JsonSerializerOptions options = copy ? new JsonSerializerOptions(source) : source;
                Assert.IsEmpty(options.TypeInfoResolverChain);
                Assert.IsTrue(options.TypeInfoResolver == null);
                Assert.IsFalse(options.IsReadOnly);

                BoundingBox3D empty = useBytes
                    ? Serializer.JsonDeserialize<BoundingBox3D>(bytes, options: options)
                    : Serializer.JsonDeserialize<BoundingBox3D>(Text, options: options);
                Assert.IsTrue(empty.IsEmpty);
                Assert.IsTrue(options.IsReadOnly);
                if (copy)
                {
                    Assert.IsTrue(source.TypeInfoResolver == null);
                    Assert.IsFalse(source.IsReadOnly);
                }
            }
        }

        [Test]
        public void RemovingEnumFactoriesKeepsGeometrySupport()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            for (int index = options.Converters.Count - 1; 0 <= index; --index)
            {
                if (options.Converters[index] is JsonConverterFactory)
                {
                    options.Converters.RemoveAt(index);
                }
            }

            string text = Serializer.JsonStringify(BoundingBox3D.Empty, options);
            Assert.IsTrue(
                Serializer.JsonDeserialize<BoundingBox3D>(text, options: options).IsEmpty
            );
        }

        [Test]
        public void ConstructorInputsControlTheResult()
        {
            const string Box =
                "{\"IsEmpty\":false,\"Volume\":16,\"future\":[{\"max\":1}],\"min\":{},\"max\":{}}";
            Assert.IsTrue(Serializer.JsonDeserialize<BoundingBox3D>(Box).IsEmpty);
            JsonSerializerOptions strict = Serializer.CreateNormalJsonOptions();
            strict.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(Box, out BoundingBox3D _, options: strict)
            );
            const string Curve =
                "{\"length\":\"8\",\"MAXHEIGHT\":3,\"A\":4,\"B\":100,\"Vertex\":[]}";
            Assert.AreEqual(
                new Parabola(3f, 8f),
                Serializer.JsonDeserialize<Parabola>(Curve, options: strict)
            );
            Assert.IsFalse(
                Serializer.TryJsonDeserialize("{\"Length\":-1,\"MaxHeight\":3}", out Parabola _)
            );
            Assert.IsTrue(
                Serializer.JsonDeserialize<Circle>("{\"radius\":-2}").Contains(Vector2.right)
            );
            Assert.IsTrue(
                Serializer.JsonDeserialize<Sphere>("{\"radius\":2}").Contains(Vector3.right)
            );
        }

        [Test]
        public void CustomNamesNumbersAndIgnoreRulesApplyToTheSameMembers()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseUpper;
            options.NumberHandling |= JsonNumberHandling.WriteAsString;
            options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault;
            string text = Serializer.JsonStringify(BoundingBox3D.Empty, options);
            Assert.AreEqual("{\"IS_EMPTY\":true}", text);
            Assert.IsTrue(
                Serializer.JsonDeserialize<BoundingBox3D>(text, options: options).IsEmpty
            );
            Parabola curve = new(3f, 8f);
            text = Serializer.JsonStringify(curve, options);
            Assert.AreEqual(
                "{\"VERTEX_X\":\"4\",\"VERTEX\":{\"ITEM1\":\"4\",\"ITEM2\":\"3\"},\"X_RANGE\":{\"ITEM2\":\"8\"},\"LENGTH\":\"8\",\"A\":\"-0.1875\",\"B\":\"1.5\",\"MAX_HEIGHT\":\"3\"}",
                text
            );
            Assert.AreEqual(curve, Serializer.JsonDeserialize<Parabola>(text, options: options));

            JsonSerializerOptions noFields = Serializer.CreateNormalJsonOptions();
            noFields.IgnoreReadOnlyFields = true;
            Assert.AreEqual(
                "{\"VertexX\":4,\"Vertex\":{\"Item1\":4,\"Item2\":3},\"XRange\":{\"Item1\":0,\"Item2\":8}}",
                Serializer.JsonStringify(curve, noFields)
            );
        }

        [Test]
        public void CallerConvertersStillWinForBoxesAndTheirCorners()
        {
            BoundingBox3D box = new(Vector3.zero, Vector3.one);
            JsonSerializerOptions corners = Serializer.CreateFastJsonOptions();
            corners.Converters.Insert(0, new CornerConverter());
            const string Text = "{\"min\":0,\"max\":1}";
            Assert.AreEqual(Text, Serializer.JsonStringify(box, corners));
            Assert.AreEqual(box, Serializer.JsonDeserialize<BoundingBox3D>(Text, options: corners));

            JsonSerializerOptions boxes = Serializer.CreateNormalJsonOptions();
            BoxConverter converter = new();
            boxes.Converters.Add(converter);
            Assert.AreEqual("1", Serializer.JsonStringify(box, boxes));
            Assert.AreEqual(box, Serializer.JsonDeserialize<BoundingBox3D>("1", options: boxes));
            Assert.AreEqual(1, converter.ClaimCount);
        }

        [Test]
        public void InvalidConverterFactoriesKeepTheirConfigurationError()
        {
            foreach (
                JsonConverter invalid in new JsonConverter[]
                {
                    null,
                    new CornerConverter(),
                    new BoxFactory(null),
                }
            )
            {
                JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
                options.Converters.Add(new BoxFactory(invalid));
                Assert.Throws<InvalidOperationException>(() =>
                    Serializer.JsonStringify(BoundingBox3D.Empty, options)
                );
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CallerConverterWritesBothTupleProperties(bool useResolver)
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            if (useResolver)
            {
                options.TypeInfoResolver = JsonTypeInfoResolver.Combine(
                    new TupleResolver(),
                    GeometryJsonTypeInfoResolver.Default
                );
            }
            else
            {
                options.Converters.Add(new SecondValueConverter());
            }

            Parabola curve = new(3f, 8f);
            string text = Serializer.JsonStringify(curve, options);
            Assert.AreEqual(
                "{\"VertexX\":4,\"Vertex\":3,\"XRange\":8,\"Length\":8,\"A\":-0.1875,\"B\":1.5,\"MaxHeight\":3}",
                text
            );
            Assert.AreEqual(curve, Serializer.JsonDeserialize<Parabola>(text, options: options));
        }

        [Test]
        public void FastSaveReloadsConstructorBoundProgressAndExplicitNames()
        {
            PlayerSave save = new(new List<string> { "56" })
            {
                Gold = 56,
                Area = new Circle(new Vector2(1f, 2f), 3f),
            };
            const string Saved =
                "{\"Progress\":[\"56\"],\"GOLD_COUNT\":56,\"Area\":{\"center\":{\"x\":1,\"y\":2},\"radius\":3}}";
            byte[] bytes = Serializer.JsonSerializeFast(save);
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(Saved), bytes);
            PlayerSave loaded = Serializer.JsonDeserializeFast<PlayerSave>(bytes);
            CollectionAssert.AreEqual(save.Progress, loaded.Progress);
            Assert.AreEqual(56, loaded.Gold);
            Assert.AreEqual(save.Area, loaded.Area);
        }

        [Test]
        public void ModifiersApplyToTheConstructorBoundSaveAndItsCircle()
        {
            PlayerSave save = new(new List<string> { "56" })
            {
                Gold = 56,
                Area = new Circle(new Vector2(1f, 2f), 3f),
            };
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            int callbacks = 0;
            options.TypeInfoResolver = GeometryJsonTypeInfoResolver.Default.WithAddedModifier(
                info =>
                {
                    if (info.Type == typeof(PlayerSave) || info.Type == typeof(Circle))
                    {
                        ++callbacks;
                        foreach (JsonPropertyInfo property in info.Properties)
                        {
                            property.Name = "saved_" + property.Name;
                        }
                    }
                }
            );
            const string Saved =
                "{\"saved_Progress\":[\"56\"],\"saved_GOLD_COUNT\":56,\"saved_Area\":{\"saved_center\":{\"x\":1,\"y\":2},\"saved_radius\":3}}";
            string text = Serializer.JsonStringify(save, options);
            Assert.AreEqual(Saved, text);
            Assert.IsTrue(
                Serializer.TryJsonDeserialize(text, out PlayerSave loaded, options: options)
            );
            CollectionAssert.AreEqual(save.Progress, loaded.Progress);
            Assert.AreEqual(56, loaded.Gold);
            Assert.AreEqual(save.Area, loaded.Area);
            byte[] bytes = Serializer.JsonSerialize(save, options);
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(Saved), bytes);
            loaded = Serializer.JsonDeserialize<PlayerSave>(bytes, options: options);
            CollectionAssert.AreEqual(save.Progress, loaded.Progress);
            Assert.AreEqual(56, loaded.Gold);
            Assert.AreEqual(save.Area, loaded.Area);
            Assert.AreEqual(2, callbacks);
        }

        [Test]
        public void MetadataModifiersKeepExistingCornerNames()
        {
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            int callbacks = 0;
            options.TypeInfoResolver = GeometryJsonTypeInfoResolver.Default.WithAddedModifier(
                info =>
                {
                    if (info.Type == typeof(BoundingBox3D))
                    {
                        ++callbacks;
                        Assert.AreEqual(JsonTypeInfoKind.Object, info.Kind);
                        foreach (JsonPropertyInfo property in info.Properties)
                        {
                            property.Name = "saved_" + property.Name;
                        }
                    }
                }
            );
            BoundingBox3D box = new(Vector3.zero, Vector3.one);
            const string Text =
                "{\"saved_min\":{\"x\":0,\"y\":0,\"z\":0},\"saved_max\":{\"x\":1,\"y\":1,\"z\":1}}";
            Assert.AreEqual(Text, Serializer.JsonStringify(box, options));
            Assert.AreEqual(box, Serializer.JsonDeserialize<BoundingBox3D>(Text, options: options));
            byte[] empty = Serializer.JsonSerialize(BoundingBox3D.Empty, options);
            Assert.IsTrue(
                Serializer.JsonDeserialize<BoundingBox3D>(empty, options: options).IsEmpty
            );
            Assert.AreEqual(1, callbacks);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CombinedPresetResolvesSavedNamesOnce(bool fast)
        {
            JsonSerializerOptions options = fast
                ? Serializer.CreateFastJsonOptions()
                : Serializer.CreateNormalJsonOptions();
            int callbacks = 0;
            IJsonTypeInfoResolver preset = GeometryJsonTypeInfoResolver.Default.WithAddedModifier(
                info =>
                {
                    if (info.Type == typeof(Circle))
                    {
                        ++callbacks;
                        Assert.AreEqual(2, info.Properties.Count);
                        info.Properties[0].Name = "saved_center";
                        info.Properties[1].Name = "saved_radius";
                    }
                }
            );
            options.TypeInfoResolver = JsonTypeInfoResolver.Combine(new TupleResolver(), preset);
            const string Save = "{\"saved_center\":{\"x\":1,\"y\":2},\"saved_radius\":3}";
            Circle expected = new(new Vector2(1f, 2f), 3f);
            Assert.IsTrue(Serializer.TryJsonDeserialize(Save, out Circle value, options: options));
            Assert.AreEqual(expected, value);
            Assert.AreEqual(Save, Serializer.JsonStringify(expected, options));
            Assert.AreEqual(1, callbacks);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClosedContextRejectsAnUnregisteredContainer(bool writeNull)
        {
            BoxOnlyContext context = new(Serializer.CreateNormalJsonOptions());
            BoxSave save = writeNull ? null : new BoxSave(BoundingBox3D.Empty);
            SerializationCorruptDataException text =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonStringify(save, context.Options)
                );
            Assert.IsInstanceOf<NotSupportedException>(text.InnerException);
            SerializationCorruptDataException bytes =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonSerialize(save, context.Options)
                );
            Assert.IsInstanceOf<NotSupportedException>(bytes.InnerException);
            byte[] buffer = { 17, 23 };
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonSerialize(save, context.Options, ref buffer)
            );
            CollectionAssert.AreEqual(new byte[] { 17, 23 }, buffer);
        }

        [Test]
        public void ContextThatRegistersOnlyTheBoxKeepsCallerConverters()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.Converters.Insert(0, new CornerConverter());
            BoxOnlyContext context = new(options);
            string text = JsonSerializer.Serialize(BoundingBox3D.Empty, context.Options);
            Assert.AreEqual(
                "{\"Center\":0,\"Size\":0,\"Volume\":0,\"IsEmpty\":true,\"min\":0,\"max\":0}",
                text
            );
            Assert.IsTrue(JsonSerializer.Deserialize<BoundingBox3D>(text, context.Options).IsEmpty);
        }

        [Test]
        public void ClosedBoxContextSelectsOneConverterForAllFourVectors()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            FirstCornerFactory factory = new();
            options.Converters.Insert(0, factory);
            BoxOnlyContext context = new(options);
            BoundingBox3D box = new(Vector3.one, Vector3.one * 3f);
            const string Expected =
                "{\"Center\":2,\"Size\":2,\"Volume\":8,\"IsEmpty\":false,\"min\":1,\"max\":3}";
            Assert.AreEqual(Expected, Serializer.JsonStringify(box, context.Options));
            Assert.AreEqual(
                box,
                Serializer.JsonDeserialize<BoundingBox3D>(Expected, options: context.Options)
            );
            Assert.AreEqual(1, factory.Probes);
        }

#if !UNITY_6000_5_OR_NEWER
        // These opt-in checks were added after the System.Text.Json 8 shipped by Unity 6.5.
        [Test]
        public void StrictOptionsRejectDuplicatesAndMissingConstructorArguments()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.AllowDuplicateProperties = false;
            options.RespectRequiredConstructorParameters = true;
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(
                    "{\"min\":{},\"min\":{},\"max\":{}}",
                    out BoundingBox3D _,
                    options: options
                )
            );
            Assert.IsFalse(
                Serializer.TryJsonDeserialize("{\"max\":{}}", out BoundingBox3D _, options: options)
            );
            Assert.IsTrue(
                Serializer
                    .JsonDeserialize<BoundingBox3D>("{\"min\":{},\"max\":{}}", options: options)
                    .IsEmpty
            );
        }
#endif

        private sealed class PlayerSave
        {
            public List<string> Progress { get; }

            [JsonPropertyName("GOLD_COUNT")]
            public int Gold { get; set; }

            public Circle Area { get; set; }

            public PlayerSave(List<string> progress)
            {
                Progress = progress;
            }
        }

        private sealed class BoxSave
        {
            public BoundingBox3D Box { get; set; }

            public BoxSave(BoundingBox3D box)
            {
                Box = box;
            }
        }

        // The caller can register a box contract without its nested types.
        private sealed class BoxOnlyContext : JsonSerializerContext
        {
            protected override JsonSerializerOptions GeneratedSerializerOptions => null;

            internal BoxOnlyContext(JsonSerializerOptions options)
                : base(options) { }

            public override JsonTypeInfo GetTypeInfo(Type type)
            {
                if (type != typeof(BoundingBox3D))
                {
                    return null;
                }

                return GeometryJsonTypeInfoResolver.Default.GetTypeInfo(type, Options);
            }
        }

        private sealed class TupleResolver : IJsonTypeInfoResolver
        {
            public JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
            {
                return type == typeof((float, float))
                    ? JsonMetadataServices.CreateValueInfo<(float, float)>(
                        options,
                        new SecondValueConverter()
                    )
                    : null;
            }
        }

        private sealed class SecondValueConverter : JsonConverter<(float, float)>
        {
            public override (float, float) Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }

            public override void Write(
                Utf8JsonWriter writer,
                (float, float) value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value.Item2);
            }
        }

        private sealed class CornerConverter : JsonConverter<Vector3>
        {
            public override Vector3 Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return Vector3.one * reader.GetSingle();
            }

            public override void Write(
                Utf8JsonWriter writer,
                Vector3 value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value.x);
            }
        }

        private sealed class FirstCornerFactory : JsonConverterFactory
        {
            internal int Probes { get; private set; }

            public override bool CanConvert(Type typeToConvert)
            {
                return typeToConvert == typeof(Vector3) && ++Probes == 1;
            }

            public override JsonConverter CreateConverter(
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return new CornerConverter();
            }
        }

        private sealed class BoxFactory : JsonConverterFactory
        {
            private readonly JsonConverter _result;

            internal BoxFactory(JsonConverter result)
            {
                _result = result;
            }

            public override bool CanConvert(Type typeToConvert)
            {
                return typeToConvert == typeof(BoundingBox3D);
            }

            public override JsonConverter CreateConverter(
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return _result;
            }
        }

        private sealed class BoxConverter : JsonConverter<BoundingBox3D>
        {
            internal int ClaimCount { get; private set; }

            public override bool CanConvert(Type typeToConvert)
            {
                if (typeToConvert != typeof(BoundingBox3D))
                {
                    return false;
                }

                ++ClaimCount;
                return ClaimCount == 1;
            }

            public override BoundingBox3D Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return new BoundingBox3D(Vector3.zero, Vector3.one * reader.GetSingle());
            }

            public override void Write(
                Utf8JsonWriter writer,
                BoundingBox3D value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value.max.x);
            }
        }
    }
}
