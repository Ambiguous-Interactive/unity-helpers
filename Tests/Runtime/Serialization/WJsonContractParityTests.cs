// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Encodings.Web;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>
    /// Holds the JSON, the objects and the errors of <c>[WJsonContract]</c> types to what
    /// System.Text.Json makes of the same types.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [SkipUnderIL2CPP]
    public sealed class WJsonContractParityTests
    {
        private static string Text(byte[] utf8)
        {
            return Encoding.UTF8.GetString(utf8);
        }

        [TearDown]
        public void ForgetTheSetter()
        {
            WJsonContractProbe.Setter = null;
        }

        [Test]
        public void TheStoredTextIsWhatSystemTextJsonWrites()
        {
            WJsonContractSave save = WJsonContractSamples.Create(withUnityClasses: false);

            Assert.AreEqual(
                JsonSerializer.Serialize(save, Serializer.CreateNormalJsonOptions()),
                WJsonContractSamples.NormalJson
            );
            Assert.AreEqual(
                JsonSerializer.Serialize(save, Serializer.CreateFastJsonOptions()),
                WJsonContractSamples.FastJson
            );
        }

        [Test]
        public void CachedOptionsPreserveEachWritersEscapingAndLayout()
        {
            WJsonContractProbe probe = new WJsonContractProbe { Getter = () => "<&+" };
            JsonSerializerOptions options = Serializer.CreatePrettyJsonOptions();
            options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonContractProbe>(options));

            // The buffer overload has always supplied a compact writer with the default encoder.
            JsonSerializerOptions bufferOptions = new(options)
            {
                WriteIndented = false,
                Encoder = JavaScriptEncoder.Default,
            };
            string expectedBuffer = JsonSerializer.Serialize(probe, bufferOptions);
            string expectedText = JsonSerializer.Serialize(probe, options);
            StringAssert.Contains(@"\u003C", expectedBuffer);
            StringAssert.Contains("<&+", expectedText);
            const int CallsThroughWarmCache = 3;
            for (int i = 0; i < CallsThroughWarmCache; ++i)
            {
                Assert.AreEqual(expectedBuffer, Text(Serializer.JsonSerialize(probe, options)));
                Assert.AreEqual(expectedText, Serializer.JsonStringify(probe, options));
            }
        }

        [Test]
        public void OptionsThatGeneratedCodeDoesNotServeStillWork()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            WJsonContractSave save = WJsonContractSamples.Create(withUnityClasses: true);

            Assert.IsFalse(Serializer.IsJsonGenerated<WJsonContractSave>(options));
            string json = Serializer.JsonStringify(save, options);

            Assert.AreEqual(JsonSerializer.Serialize(save, options), json);
            StringAssert.DoesNotContain("\"Note\"", json);
        }

        [Test]
        public void WritesWhatSystemTextJsonWrites(
            [Values("Normal", "Pretty", "Fast")] string preset
        )
        {
            JsonSerializerOptions options = WJsonContractSamples.Options(preset);
            WJsonContractSave save = WJsonContractSamples.Create(withUnityClasses: true);
            string expected = JsonSerializer.Serialize(save, options);

            // The first calls only make the options known, so a few of them cover both paths.
            for (int call = 0; call < 4; ++call)
            {
                Assert.AreEqual(expected, Serializer.JsonStringify(save, options));
                Assert.AreEqual(expected, Serializer.JsonStringify<object>(save, options));
            }
        }

        [Test]
        public void EveryEntryPointWritesWhatSystemTextJsonWrites()
        {
            WJsonContractSave save = WJsonContractSamples.Create(withUnityClasses: true);
            string normal = JsonSerializer.Serialize(save, Serializer.CreateNormalJsonOptions());
            string fast = JsonSerializer.Serialize(save, Serializer.CreateFastJsonOptions());
            byte[] buffer = null;

            Assert.AreEqual(normal, Text(Serializer.JsonSerialize(save)));
            Assert.AreEqual(normal, Serializer.JsonStringify(save));
            Assert.AreEqual(
                Encoding.UTF8.GetByteCount(normal),
                Serializer.JsonSerialize(save, ref buffer)
            );
            Assert.AreEqual(normal, Text(buffer));
            Assert.AreEqual(fast, Text(Serializer.JsonSerializeFast(save)));
            Assert.AreEqual("null", Serializer.JsonStringify<WJsonContractSave>(null));
        }

        [Test]
        public void ReadsWhatSystemTextJsonReads([Values("Normal", "Pretty", "Fast")] string preset)
        {
            JsonSerializerOptions options = WJsonContractSamples.Options(preset);
            string json = JsonSerializer.Serialize(
                WJsonContractSamples.Create(withUnityClasses: true),
                options
            );
            string expected = JsonSerializer.Serialize(
                JsonSerializer.Deserialize<WJsonContractSave>(json, options),
                options
            );

            for (int call = 0; call < 4; ++call)
            {
                WJsonContractSave fromText = Serializer.JsonDeserialize<WJsonContractSave>(
                    json,
                    null,
                    options
                );
                WJsonContractSave fromBytes = Serializer.JsonDeserialize<WJsonContractSave>(
                    Encoding.UTF8.GetBytes(json),
                    null,
                    options
                );
                Assert.AreEqual(expected, JsonSerializer.Serialize(fromText, options));
                Assert.AreEqual(expected, JsonSerializer.Serialize(fromBytes, options));
            }
        }

        [Test]
        public void ReadsTheDefaultOptionsLeniently()
        {
            const string Json =
                "{ // comment\n \"LEVEL\": \"12\", \"unknown\": [{\"$id\": 1}], \"health\": \"NaN\","
                + " \"\\u004eote\": \"n\", \"BagSize\": 44, \"_version\": 8, \"Bag\": null, }";

            WJsonContractSave save = Serializer.JsonDeserialize<WJsonContractSave>(Json);

            Assert.AreEqual(12, save.Level);
            Assert.IsTrue(float.IsNaN(save.Health));
            Assert.AreEqual("n", save.Note);
            Assert.AreEqual(8, save.ReadVersion());
            Assert.IsTrue(save.Bag == null);
            Assert.AreEqual(0, save.BagSize);
        }

        [TestCase("{\"Level\":")]
        [TestCase("{\"Level\":null}")]
        [TestCase("{\"Level\":1.5}")]
        [TestCase("{\"Level\":99999999999}")]
        [TestCase("{\"Kind\":\"Nothing\"}")]
        [TestCase("{\"Bag\":[{\"Count\":[]}]}")]
        [TestCase("{\"Bag\":[null]}")]
        [TestCase("{\"Thumbnail\":\"*\"}")]
        [TestCase("{} {}")]
        [TestCase("[]")]
        public void ABrokenPayloadFailsLikeBefore(string json)
        {
            Exception expected = Assert.Catch(() =>
                JsonSerializer.Deserialize<WJsonContractSave>(
                    json,
                    Serializer.CreateNormalJsonOptions()
                )
            );

            SerializationFailureException actual = Assert.Catch<SerializationFailureException>(() =>
                Serializer.JsonDeserialize<WJsonContractSave>(json)
            );

            Assert.AreEqual(expected.GetType(), actual.InnerException.GetType());
            StringAssert.Contains("byte ", actual.InnerException.Message);
            Assert.IsTrue(actual.InnerException.InnerException != null);
            Assert.IsFalse(Serializer.TryJsonDeserialize(json, out WJsonContractSave _));
        }

        [Test]
        public void FailedWritesDoNotRepeatEarlierGetters([Values] bool buffer)
        {
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            int gets = 0;
            WJsonContractProbe probe = new WJsonContractProbe
            {
                Getter = () =>
                {
                    ++gets;
                    return "v";
                },
                After = double.NaN,
            };
            const int CallsThroughWarmCache = 4;
            for (int i = 0; i < CallsThroughWarmCache; ++i)
            {
                if (buffer)
                {
                    Assert.Catch<ArgumentException>(() => Serializer.JsonSerialize(probe, options));
                }
                else
                {
                    Assert.Catch<ArgumentException>(() => Serializer.JsonStringify(probe, options));
                }

                Assert.AreEqual(i + 1, gets);
            }
        }

        [Test]
        public void AnAccessorCanCallTheSerializer()
        {
            WJsonContractItem inner = new WJsonContractItem { Count = 4 };
            WJsonContractProbe probe = new WJsonContractProbe
            {
                Getter = () => Serializer.JsonStringify(inner),
            };
            string expected = JsonSerializer.Serialize(probe, Serializer.CreateNormalJsonOptions());
            Assert.AreEqual(expected, Serializer.JsonStringify(probe));
            Assert.AreEqual(expected, Text(Serializer.JsonSerialize(probe)));

            int read = 0;
            WJsonContractProbe.Setter = value =>
                read += Serializer.JsonDeserialize<WJsonContractItem>(value).Count;
            Serializer.JsonDeserialize<WJsonContractProbe>(expected);

            Assert.AreEqual(4, read);
        }

        [Test]
        public void AGetterThatThrowsLeavesNothingBehind()
        {
            WJsonContractProbe probe = new WJsonContractProbe
            {
                Getter = () => throw new InvalidOperationException("probe"),
            };
            Exception failure = Assert.Catch(() => Serializer.JsonSerialize(probe));
            while (failure.InnerException != null)
            {
                failure = failure.InnerException;
            }

            Assert.AreEqual("probe", failure.Message);

            int calls = 0;
            probe.Getter = () =>
                calls++ % 2 == 0 ? throw new InvalidOperationException("probe") : "second";
            const string Expected = "{\"Before\":1,\"Value\":\"second\",\"After\":2}";
            Assert.Catch(() => Serializer.JsonSerialize(probe));
            Assert.AreEqual(1, calls);
            Assert.AreEqual(Expected, Text(Serializer.JsonSerialize(probe)));
            Assert.Catch(() => Serializer.JsonStringify(probe));
            Assert.AreEqual(3, calls);
            Assert.AreEqual(Expected, Serializer.JsonStringify(probe));
            Assert.Catch(() => Serializer.JsonSerializeFast(probe));
            Assert.AreEqual(5, calls);
            Assert.AreEqual(Expected, Text(Serializer.JsonSerializeFast(probe)));
        }

        [Test]
        public void AThrowingSetterCannotSucceedOnRetry()
        {
            int calls = 0;
            WJsonContractProbe.Setter = _ =>
            {
                if (++calls == 1)
                {
                    throw new ArgumentException("probe");
                }
            };
            const string Json = "{\"Value\":\"v\"}";
            Assert.IsFalse(Serializer.TryJsonDeserialize(Json, out WJsonContractProbe _));
            Assert.AreEqual(1, calls);
            Assert.IsTrue(Serializer.TryJsonDeserialize(Json, out WJsonContractProbe _));
            Assert.AreEqual(2, calls);
        }

        [Test]
        public void FastOptionsHonorAnAppendedWrapModeConverter()
        {
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            options.Converters.Add(new JsonStringEnumConverter<UnityEngine.WrapMode>());
            Assert.AreEqual(
                "\"PingPong\"",
                Serializer.JsonStringify(UnityEngine.WrapMode.PingPong, options)
            );
            Assert.AreEqual(
                UnityEngine.WrapMode.PingPong,
                Serializer.JsonDeserialize<UnityEngine.WrapMode>("\"PingPong\"", null, options)
            );
            Assert.IsFalse(Serializer.IsJsonGenerated<WJsonContractSave>(options));
        }

        [Test]
        public void ACustomConverterForANestedValueKeepsControl()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            ThrowOnceConverter converter = new ThrowOnceConverter();
            options.Converters.Insert(0, converter);
            WJsonContractSave save = WJsonContractSamples.Create(withUnityClasses: true);
            string expected = Serializer.JsonStringify(save, options);
            Assert.AreEqual(expected, Serializer.JsonStringify(save, options));
            converter.ThrowOnWrite = true;
            Assert.Catch(() => Serializer.JsonStringify(save, options));
            Assert.IsFalse(converter.ThrowOnWrite);
            Assert.AreEqual(expected, Serializer.JsonStringify(save, options));
            Assert.IsFalse(Serializer.IsJsonGenerated<WJsonContractSave>(options));
        }

        [TestCase(2)]
        [TestCase(3)]
        public void AConverterCannotWritePastTheTextDepthLimit(int maxDepth)
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.MaxDepth = maxDepth;
            WJsonContractSave save = WJsonContractSamples.Create(withUnityClasses: true);
            Exception expected = Assert.Catch(() => JsonSerializer.Serialize(save, options));
            for (int attempt = 0; attempt < 4; ++attempt)
            {
                SerializationCorruptDataException failure =
                    Assert.Throws<SerializationCorruptDataException>(() =>
                        Serializer.JsonStringify(save, options)
                    );
                Assert.AreEqual(SerializationFormat.Json, failure.Format);
                Assert.AreEqual(SerializationOperation.Serialize, failure.Operation);
                Assert.AreEqual(SerializationStage.Encode, failure.Stage);
                Assert.AreEqual(expected.GetType(), failure.InnerException.GetType());
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NumericEnumsWriteAtTheCollectionDepthLimit(bool bytes)
        {
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            options.MaxDepth = 2;
            WJsonContractCollections save = new()
            {
                Kinds = new[] { WJsonContractKind.Frost, WJsonContractKind.Cursed },
                History = new List<WJsonContractKind> { WJsonContractKind.Cursed },
            };
            string expected = JsonSerializer.Serialize(save, new JsonSerializerOptions(options));
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonContractCollections>(options));
            for (int attempt = 0; attempt < 4; ++attempt)
            {
                string actual = bytes
                    ? Text(Serializer.JsonSerialize(save, options))
                    : Serializer.JsonStringify(save, options);
                Assert.AreEqual(expected, actual);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AGetterMayClearItsContainingListWhileWriting(bool bytes)
        {
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            List<WJsonContractProbe> items = new();
            int calls = 0;
            WJsonContractProbe item = new()
            {
                Getter = () =>
                {
                    ++calls;
                    items.Clear();
                    return "one";
                },
            };
            int removedCalls = 0;
            WJsonContractProbe removed = new()
            {
                Getter = () =>
                {
                    ++removedCalls;
                    return "two";
                },
            };
            WJsonContractCollections save = new() { Items = items };
            items.Add(item);
            items.Add(removed);
            string expected = JsonSerializer.Serialize(save, new JsonSerializerOptions(options));
            Assert.AreEqual(1, calls);
            Assert.AreEqual(0, removedCalls);
            Assert.IsEmpty(items);
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonContractCollections>(options));
            for (int attempt = 0; attempt < 4; ++attempt)
            {
                items.Add(item);
                items.Add(removed);
                calls = 0;
                string actual = bytes
                    ? Text(Serializer.JsonSerialize(save, options))
                    : Serializer.JsonStringify(save, options);
                Assert.AreEqual(expected, actual);
                Assert.AreEqual(1, calls);
                Assert.AreEqual(0, removedCalls);
                Assert.IsEmpty(items);
            }
        }

        [Test]
        public void ASetterThatThrowsIsReportedLikeBefore()
        {
            const string Json = "{\"Value\":\"v\"}";
            WJsonContractProbe.Setter = _ => throw new InvalidOperationException("probe");
            Exception expected = Assert.Catch(() =>
                JsonSerializer.Deserialize<WJsonContractProbe>(
                    Json,
                    Serializer.CreateNormalJsonOptions()
                )
            );

            SerializationFailureException actual = Assert.Catch<SerializationFailureException>(() =>
                Serializer.JsonDeserialize<WJsonContractProbe>(Json)
            );

            Assert.AreEqual(expected.GetType(), actual.InnerException.GetType());
            Assert.AreEqual(expected.Message, actual.InnerException.Message);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ObjectWritesHonorAConverterAddedAfterAGeneratedWrite(bool bytes)
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.TypeInfoResolver = new DefaultJsonTypeInfoResolver();
            object value = new WJsonContractProbe();
            string Write()
            {
                return bytes
                    ? Text(Serializer.JsonSerialize(value, options))
                    : Serializer.JsonStringify(value, options);
            }

            StringAssert.Contains(nameof(WJsonContractProbe.Before), Write());
            // Reflection freezes the options. Generated writes can leave them mutable.
            if (options.IsReadOnly)
            {
                options = new JsonSerializerOptions(options);
            }
            options.Converters.Add(new ObjectConverter());
            Assert.AreEqual("\"base\"", Write());
        }

        private sealed class ObjectConverter : JsonConverter<object>
        {
            public override object Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return reader.GetString();
            }

            public override void Write(
                Utf8JsonWriter writer,
                object value,
                JsonSerializerOptions options
            )
            {
                writer.WriteStringValue("base");
            }
        }

        private sealed class ThrowOnceConverter : JsonConverter<UnityEngine.WrapMode>
        {
            internal bool ThrowOnWrite { get; set; }

            public override UnityEngine.WrapMode Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return (UnityEngine.WrapMode)reader.GetInt32();
            }

            public override void Write(
                Utf8JsonWriter writer,
                UnityEngine.WrapMode value,
                JsonSerializerOptions options
            )
            {
                if (ThrowOnWrite)
                {
                    ThrowOnWrite = false;
                    throw new InvalidOperationException("probe");
                }

                writer.WriteNumberValue((int)value);
            }
        }
    }
}
