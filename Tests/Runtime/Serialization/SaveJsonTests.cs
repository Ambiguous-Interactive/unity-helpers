// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.Serialization;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.Serialization;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Runtime.Serialization;
    using Attribute = WallstopStudios.UnityHelpers.Tags.Attribute;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class SaveJsonTests
    {
        // Published 3.8.0 Normal saves. Fast now writes the same data, with numbered enum values.
        private const string State =
            "{\"State1\":1,\"State2\":2,\"Gaussian\":0.25,\"Payload\":[0,1,2,255],\"BitBuffer\":3,\"BitCount\":4,\"ByteBuffer\":5,\"ByteCount\":6}";
        private const string Generator =
            "{\"InternalState\":{\"State1\":16793676526816368725,\"State2\":1084818905618843913,\"Gaussian\":-1.853839333556873,\"Payload\":null,\"BitBuffer\":1776688997,\"BitCount\":31,\"ByteBuffer\":12640432,\"ByteCount\":3}}";
        private const string Health = "{\"CurrentValue\":125,\"BaseValue\":100}";
        private const string Boost =
            "{\"attribute\":\"Health\",\"action\":\"Multiplication\",\"value\":1.5}";
        private const string FastBoost = "{\"attribute\":\"Health\",\"action\":1,\"value\":1.5}";

        // 3.8.0 Fast wrote only this property after one byte, one coin flip and one Gaussian.
        private const string Snapshot =
            "\"SerializedState\":\"OAAAAAwAAAAhAAAAAAAAAGbmZzgKKYk0XBTYT7p7rVaDYDMlUlMDMXzn3T+q9W0ZTiBvS8Ojg1NGrj0KlPvzN+n9hABNsfVDz5wfQpq3bRtRUDJe6dRBSP28nACcsi1W9/K8QDhQeRMP0kg7SRBhEDHGUjpZxksVVESfKY+IThPt3cQLiZSzB6jYLyBXQ5wP8FqANjs9UEVvAR9XlI+rWLsmI3pR2khehKIufzj+lyaPB2QL4/N8OszC8UiWkbpCPUevOXKZrjCYGClhW6QbB9V0cl6xmkQzdhUcFqNqrkCaRzsx7y8hOJzNfU4=\"";

        private static void AssertSave<T>(string text, JsonSerializerOptions options)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            T loaded = Serializer.JsonDeserialize<T>(text, options: options);
            CollectionAssert.AreEqual(bytes, Serializer.JsonSerialize(loaded, options));
            T decoded = Serializer.JsonDeserialize<T>(bytes, options: options);
            string written = Serializer.JsonStringify(decoded, options);
            if (options.WriteIndented)
            {
                using JsonDocument document = JsonDocument.Parse(text);
                using MemoryStream stream = new();
                Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true });
                try
                {
                    document.WriteTo(writer);
                }
                finally
                {
                    writer.Dispose();
                }

                text = Encoding.UTF8.GetString(stream.ToArray());
            }

            Assert.AreEqual(text, written);
            Assert.IsFalse(Serializer.IsJsonGenerated<T>(options));
            Assert.IsFalse(WJsonCodecs.TryRead(bytes, typeof(T), options, out T _));
            Assert.AreSame(PresetJsonTypeInfoResolver.Default, options.TypeInfoResolver);
            JsonTypeInfo contract = options.GetTypeInfo(typeof(T));
            Assert.AreEqual(JsonTypeInfoKind.Object, contract.Kind);
            Assert.IsTrue(contract.Properties[0].AttributeProvider == null);
        }

        [Test]
        public void PresetsKeepReleasedSaveShapesAndGeneratedDispatchForOtherRoots()
        {
            foreach (
                JsonSerializerOptions options in new[]
                {
                    SerializerEncoding.NormalJsonOptions,
                    SerializerEncoding.PrettyJsonOptions,
                    SerializerEncoding.FastJsonOptions,
                }
            )
            {
                AssertSave<RandomState>(State, options);
                AssertSave<PcgRandom>(Generator, options);
                AssertSave<Attribute>(Health, options);
                AssertSave<AttributeModification>(
                    options.IncludeFields ? Boost : FastBoost,
                    options
                );
                Assert.IsTrue(Serializer.IsJsonGenerated<WJsonSampleSave>(options));
                byte[] bytes = Serializer.JsonSerialize(default(WJsonSampleSave), options);
                Assert.IsTrue(
                    WJsonCodecs.TryGetCodec(typeof(WJsonSampleSave), options, out WJsonCodec codec)
                );
                using MemoryStream stream = new();
                Utf8JsonWriter writer = new(stream);
                try
                {
                    Assert.IsTrue(
                        WJsonCodecs.TryWrite(writer, default(WJsonSampleSave), codec, options)
                    );
                }
                finally
                {
                    writer.Dispose();
                }

                CollectionAssert.AreEqual(bytes, stream.ToArray());
                Assert.IsTrue(
                    WJsonCodecs.TryRead(
                        bytes,
                        typeof(WJsonSampleSave),
                        options,
                        out WJsonSampleSave generated
                    )
                );
                Assert.AreEqual(default(WJsonSampleSave), generated);
            }
        }

        [TestCase("Normal", true, TestName = "UnityFields.Normal")]
        [TestCase("Pretty", true, TestName = "UnityFields.Pretty")]
        [TestCase("Fast", false, TestName = "UnityFields.Fast")]
        [TestCase("FastPoco", false, TestName = "UnityFields.FastPoco")]
        public void NonPublicUnityFieldsRequireJsonInclude(string preset, bool includesPublicFields)
        {
            JsonSerializerOptions options = preset switch
            {
                "Normal" => Serializer.CreateNormalJsonOptions(),
                "Pretty" => Serializer.CreatePrettyJsonOptions(),
                "Fast" => Serializer.CreateFastJsonOptions(),
                "FastPoco" => Serializer.CreateFastPocoJsonOptions(),
                _ => throw new ArgumentOutOfRangeException(nameof(preset)),
            };
            const string Released =
                "{\"level\":95,\"wins\":7,\"score\":21,\"_coins\":12,\"lives\":3}";
            PlayerSave save = Serializer.JsonDeserialize<PlayerSave>(Released, options: options);
            Assert.AreEqual(95, save.Level);
            Assert.AreEqual(7, save.wins);
            Assert.AreEqual(0, save.score);
            Assert.AreEqual(0, save.Coins);
            Assert.AreEqual(includesPublicFields ? 3 : 0, save.lives);

            PlayerSave next = new()
            {
                Level = save.Level + 1,
                wins = save.wins + 1,
                score = 13,
                Coins = 11,
                lives = 4,
            };
            string text = Serializer.JsonStringify(next, options);
            using JsonDocument file = JsonDocument.Parse(text);
            JsonElement root = file.RootElement;
            Assert.AreEqual(96, root.GetProperty("level").GetInt32());
            Assert.AreEqual(8, root.GetProperty("wins").GetInt32());
            Assert.IsFalse(root.TryGetProperty("_currentLevel", out _));
            Assert.IsFalse(root.TryGetProperty("score", out _));
            Assert.IsFalse(root.TryGetProperty("_coins", out _));
            Assert.AreEqual(includesPublicFields, root.TryGetProperty("lives", out _));

            PlayerSave restored = Serializer.JsonDeserialize<PlayerSave>(text, options: options);
            Assert.AreEqual(96, restored.Level);
            Assert.AreEqual(8, restored.wins);
            Assert.AreEqual(includesPublicFields ? 4 : 0, restored.lives);
        }

        [Test]
        public void PartialFastSavesKeepThePayloadAndDefaultOmittedValues()
        {
            byte[] bytes = Encoding.UTF8.GetBytes("{\"Payload\":[0,1,2,255]}");
            Assert.AreEqual(
                new RandomState(0, payload: new byte[] { 0, 1, 2, 255 }),
                Serializer.JsonDeserializeFast<RandomState>(bytes)
            );
            Assert.AreEqual(
                default(AttributeModification),
                Serializer.JsonDeserializeFast<AttributeModification>(Encoding.UTF8.GetBytes("{}"))
            );
        }

        [Test]
        public void ReleasedFastSnapshotResumesTheStoredRandomWords()
        {
            DotNetRandom original = new(new Guid("00010203-0405-0607-0809-0a0b0c0d0e0f"));
            original.NextByte();
            original.NextBool();
            original.NextGaussian();
            const string Save = "{" + Snapshot + "}";
            DotNetRandom fast = Serializer.JsonDeserializeFast<DotNetRandom>(
                Encoding.UTF8.GetBytes(Save)
            );
            DotNetRandom normal = Serializer.JsonDeserialize<DotNetRandom>(Save);
            DotNetRandom savedAgain = Serializer.JsonDeserializeFast<DotNetRandom>(
                Serializer.JsonSerializeFast(fast)
            );

            for (int index = 0; index < 64; ++index)
            {
                uint expected = original.NextUint();
                Assert.AreEqual(expected, fast.NextUint());
                Assert.AreEqual(expected, normal.NextUint());
                Assert.AreEqual(expected, savedAgain.NextUint());
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ExplicitStateOutranksAConflictingSnapshotInEitherOrder(bool first)
        {
            const string Explicit = "\"InternalState\":{}";
            string text = first
                ? "{" + Explicit + "," + Snapshot + "}"
                : "{" + Snapshot + "," + Explicit + "}";
            DotNetRandom restored = Serializer.JsonDeserialize<DotNetRandom>(text);
            Assert.AreEqual(new DotNetRandom(default(RandomState)).NextUint(), restored.NextUint());
        }

        [Test]
        public void LegacySnapshotCannotBypassTheReplayLimit()
        {
            const string Invalid = "{\"InternalState\":{\"State2\":1000001}," + Snapshot + "}";
            SerializationCorruptDataException failure =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonDeserialize<DotNetRandom>(Invalid)
                );
#if !NET5_0_OR_GREATER
            Assert.IsInstanceOf<System.Reflection.TargetInvocationException>(
                failure.InnerException
            );
#endif
            Assert.IsInstanceOf<SerializationException>(failure.GetBaseException());
            Assert.IsFalse(
                Serializer.TryJsonDeserializeFast(
                    Encoding.UTF8.GetBytes(Invalid),
                    out DotNetRandom _
                )
            );
        }

        [Test]
        public void SnapshotConverterRunsOnlyAfterValidConstruction()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            SnapshotConverter converter = new();
            options.Converters.Insert(0, converter);
            const string Invalid = "{" + Snapshot + ",\"InternalState\":{\"State2\":1000001}}";
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(Invalid, out DotNetRandom _, options: options)
            );
            Assert.AreEqual(0, converter.Reads);

            DotNetRandom restored = Serializer.JsonDeserialize<DotNetRandom>(
                "{" + Snapshot + "}",
                options: options
            );
            Assert.AreEqual(1, converter.Reads);
            Assert.AreEqual(993312940U, restored.NextUint());
        }

        [TestCase("{\"InternalState\":null}")]
        [TestCase("{\"InternalState\":{\"State1\":-1}}")]
        [TestCase("{\"InternalState\":{\"Payload\":\"AQI=\"}}")]
        [TestCase("{\"InternalState\":{\"Payload\":[256]}}")]
        public void MalformedGeneratorStateFailsBothPublicReaders(string text)
        {
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<PcgRandom>(text)
            );
            Assert.IsFalse(
                Serializer.TryJsonDeserializeFast(Encoding.UTF8.GetBytes(text), out PcgRandom _)
            );
        }

        [TestCase(
            JsonIgnoreCondition.Never,
            "{\"attribute\":null,\"action\":\"Addition\",\"value\":0}"
        )]
        [TestCase(JsonIgnoreCondition.WhenWritingDefault, "{}")]
        [TestCase(JsonIgnoreCondition.WhenWritingNull, "{\"action\":\"Addition\",\"value\":0}")]
#if !UNITY_6000_5_OR_NEWER
        [TestCase(
            JsonIgnoreCondition.WhenWriting,
            "{\"attribute\":null,\"action\":\"Addition\",\"value\":0}"
        )]
        [TestCase(
            JsonIgnoreCondition.WhenReading,
            "{\"attribute\":null,\"action\":\"Addition\",\"value\":0}"
        )]
#endif
        public void MutableFieldsRespectIgnoreConditions(
            JsonIgnoreCondition ignore,
            string expected
        )
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.IgnoreReadOnlyFields = true;
            options.DefaultIgnoreCondition = ignore;
            Assert.AreEqual(
                expected,
                Serializer.JsonStringify(default(AttributeModification), options)
            );
            Assert.AreEqual(
                Boost,
                Serializer.JsonStringify(
                    new AttributeModification("Health", ModificationAction.Multiplication, 1.5f),
                    options
                )
            );
        }

        [Test]
        public void CustomNamesKeepTheFixedNumericPayloadField()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseUpper;
            options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            options.NumberHandling |= JsonNumberHandling.WriteAsString;
            RandomState value = new(1, 2, 0.25, new byte[] { 0, 255 }, 3, 4, 5, 6);
            string text = Serializer.JsonStringify(value, options);
            StringAssert.Contains("\"BIT_BUFFER\":\"3\"", text);
            StringAssert.Contains("\"Payload\":[\"0\",\"255\"]", text);
            Assert.AreEqual(value, Serializer.JsonDeserialize<RandomState>(text, options: options));
            Assert.IsTrue(
                Serializer.TryJsonDeserialize(
                    "{\"PAYLOAD_BYTES\":[]}",
                    out RandomState _,
                    options: options
                )
            );
            Assert.IsFalse(
                Serializer.TryJsonDeserialize("{\"EXTRA\":[]}", out RandomState _, options: options)
            );
        }

        [Test]
        public void CallerConverterControlsRootAndNestedStateWithoutRetry()
        {
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            StateConverter converter = new();
            options.Converters.Insert(0, converter);
            PcgRandom random = new(42);
            converter.State = random.InternalState;
            Assert.AreEqual("7", Serializer.JsonStringify(random.InternalState, options));
            const string Text = "{\"InternalState\":7}";
            Assert.AreEqual(Text, Serializer.JsonStringify(random, options));
            PcgRandom restored = Serializer.JsonDeserialize<PcgRandom>(Text, options: options);
            Assert.AreEqual(random.InternalState, restored.InternalState);
            Assert.AreEqual(2, converter.Writes);
            Assert.AreEqual(1, converter.Reads);
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(
                    "{\"InternalState\":8}",
                    out PcgRandom _,
                    options: options
                )
            );
            Assert.AreEqual(2, converter.Reads);
        }

        [Test]
        public void PayloadFactoryCanUseTheByteArrayConverter()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.Converters.Insert(0, new PayloadFactory());
            RandomState value = new(5, 7, 1.25, new byte[] { 0, 1, 255 });
            string text = Serializer.JsonStringify(value, options);
            StringAssert.Contains("\"Payload\":\"AAH/\"", text);
            Assert.AreEqual(value, Serializer.JsonDeserialize<RandomState>(text, options: options));
            RandomState restored = Serializer.JsonDeserialize<RandomState>(
                "{\"Payload\":\"AAH/\"}",
                options: options
            );
            CollectionAssert.AreEqual(value.Payload, restored.Payload);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InterfaceConverterCanHandleANullableGaussian(bool claimNullable)
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            Type claim = claimNullable ? typeof(double?) : typeof(double);
            options.Converters.Insert(0, new GaussianConverter(claim));
            RandomState value = new(5, 7, 1.25);
            string text = Serializer.JsonStringify(value, options);
            StringAssert.Contains("\"Gaussian\":\"sample\"", text);
            Assert.AreEqual(value, Serializer.JsonDeserialize<RandomState>(text, options: options));
        }

        [Test]
        public void PayloadEnumerationErrorsKeepTheirOriginalException()
        {
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            InvalidPayload converter = new();
            options.Converters.Insert(0, converter);
            const string Text = "{\"Payload\":[1]}";
            SerializationCorruptDataException error =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonDeserialize<RandomState>(Text, options: options)
                );
            Assert.AreSame(converter.Failure, error.InnerException);
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(Text, out RandomState _, options: options)
            );
        }

        [Test]
        public void CallerResolverCanRenameNestedMembers()
        {
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            options.TypeInfoResolver = PresetJsonTypeInfoResolver.Default.WithAddedModifier(info =>
            {
                if (info.Type == typeof(RandomState))
                {
                    info.Properties[0].Name = "position";
                }
            });
            PcgRandom original = new(42);
            string text = Serializer.JsonStringify(original, options);
            StringAssert.Contains("\"position\":", text);
            Assert.AreEqual(
                original.InternalState,
                Serializer.JsonDeserialize<PcgRandom>(text, options: options).InternalState
            );
            Assert.IsFalse(Serializer.IsJsonGenerated<WJsonSampleSave>(options));
            Assert.IsFalse(
                WJsonCodecs.TryRead(
                    Encoding.UTF8.GetBytes("{}"),
                    typeof(WJsonSampleSave),
                    options,
                    out WJsonSampleSave _
                )
            );
        }

#if !UNITY_6000_5_OR_NEWER
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void NullableChecksKeepOptionalSaveValuesAndRejectNullNumbers(
            bool allowOutOfOrder,
            bool requireConstructorArguments
        )
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.RespectNullableAnnotations = true;
            options.AllowOutOfOrderMetadataProperties = allowOutOfOrder;
            options.RespectRequiredConstructorParameters = requireConstructorArguments;

            PcgRandom original = new(1);
            byte[] bytes = Serializer.JsonSerialize(original, options);
            PcgRandom loaded = Serializer.JsonDeserialize<PcgRandom>(bytes, options: options);
            Assert.AreEqual(original.InternalState, loaded.InternalState);
            Assert.AreEqual(original.NextUint(), loaded.NextUint());

            const string WithPayload = "{\"Gaussian\":null,\"Payload\":[1,2],\"State1\":42}";
            Assert.IsTrue(
                Serializer.TryJsonDeserialize(WithPayload, out RandomState first, options: options)
            );
            Assert.AreEqual(new RandomState(42, payload: new byte[] { 1, 2 }), first);
            const string WithGaussian = "{\"Payload\":null,\"State1\":7,\"Gaussian\":0.25}";
            Assert.AreEqual(
                new RandomState(7, gaussian: 0.25),
                Serializer.JsonDeserialize<RandomState>(WithGaussian, options: options)
            );

            AttributeModification unnamed = new(null, ModificationAction.Override, 1.25f);
            Assert.IsTrue(
                Serializer.TryJsonDeserialize(
                    Serializer.JsonSerialize(unnamed, options),
                    out AttributeModification restored,
                    options: options
                )
            );
            Assert.IsTrue(restored.attribute == null);
            Assert.AreEqual(unnamed.action, restored.action);
            Assert.AreEqual(unnamed.value, restored.value);

            const string Invalid = "{\"State1\":null}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<RandomState>(Invalid, options: options)
            );
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(Invalid, out RandomState _, options: options)
            );
        }

        [Test]
        public void RequiredConstructorsStillDistinguishOptionalStateArguments()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.RespectRequiredConstructorParameters = true;
            Assert.IsTrue(
                Serializer.TryJsonDeserialize(
                    "{\"State1\":42}",
                    out RandomState state,
                    options: options
                )
            );
            Assert.AreEqual(new RandomState(42), state);
            Assert.IsFalse(
                Serializer.TryJsonDeserialize("{}", out RandomState _, options: options)
            );
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(
                    "{" + Snapshot + "}",
                    out DotNetRandom _,
                    options: options
                )
            );
            Assert.IsTrue(
                Serializer.TryJsonDeserialize(
                    "{\"InternalState\":{\"State1\":0}}",
                    out DotNetRandom _,
                    options: options
                )
            );
        }
#endif

        [Serializable]
        private sealed class PlayerSave
        {
            internal int Level
            {
                get => _currentLevel;
                set => _currentLevel = value;
            }

            internal int Coins
            {
                get => _coins;
                set => _coins = value;
            }

            public int lives;

            [SerializeField]
            internal int score;

            [SerializeField, JsonInclude]
            internal int wins;

            [SerializeField]
            private int _coins;

            [FormerlySerializedAs("level")]
            [SerializeField, JsonInclude, JsonPropertyName("level")]
            private int _currentLevel;
        }

        private sealed class PayloadFactory : JsonConverterFactory
        {
            public override bool CanConvert(Type typeToConvert)
            {
                return typeToConvert == typeof(IReadOnlyList<byte>);
            }

            public override JsonConverter CreateConverter(
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return JsonMetadataServices.ByteArrayConverter;
            }
        }

        private sealed class GaussianConverter : JsonConverter<IFormattable>
        {
            private readonly Type _claim;

            internal GaussianConverter(Type claim)
            {
                _claim = claim;
            }

            public override bool CanConvert(Type typeToConvert)
            {
                return typeToConvert == _claim;
            }

            public override IFormattable Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                Assert.AreEqual("sample", reader.GetString());
                return 1.25;
            }

            public override void Write(
                Utf8JsonWriter writer,
                IFormattable value,
                JsonSerializerOptions options
            )
            {
                Assert.AreEqual(1.25, value);
                writer.WriteStringValue("sample");
            }
        }

        private sealed class InvalidPayload
            : JsonConverter<IReadOnlyList<byte>>,
                IReadOnlyList<byte>
        {
            public int Count => 1;
            public byte this[int index] => throw Failure;

            internal readonly InvalidOperationException Failure = new("Cannot read the payload.");

            public override IReadOnlyList<byte> Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                reader.Skip();
                return this;
            }

            public override void Write(
                Utf8JsonWriter writer,
                IReadOnlyList<byte> value,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }

            public IEnumerator<byte> GetEnumerator()
            {
                throw Failure;
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }

        private sealed class SnapshotConverter : JsonConverter<byte[]>
        {
            internal int Reads;

            public override byte[] Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                ++Reads;
                return reader.GetBytesFromBase64();
            }

            public override void Write(
                Utf8JsonWriter writer,
                byte[] value,
                JsonSerializerOptions options
            )
            {
                writer.WriteBase64StringValue(value);
            }
        }

        private sealed class StateConverter : JsonConverter<RandomState>
        {
            internal RandomState State;
            internal int Reads;
            internal int Writes;

            public override RandomState Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                ++Reads;
                if (reader.GetInt32() != 7)
                {
                    throw new JsonException();
                }

                return State;
            }

            public override void Write(
                Utf8JsonWriter writer,
                RandomState value,
                JsonSerializerOptions options
            )
            {
                ++Writes;
                writer.WriteNumberValue(7);
            }
        }
    }
}
