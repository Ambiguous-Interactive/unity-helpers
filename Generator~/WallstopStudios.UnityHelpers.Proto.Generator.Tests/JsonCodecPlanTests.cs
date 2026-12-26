// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Buffers;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Text.Encodings.Web;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>
    /// Pins when generated JSON code serves a call, and that one set of options never affects another.
    /// </summary>
    [TestFixture]
    public sealed class JsonCodecPlanTests
    {
        private const int CollectionAttempts = 10;

        private static readonly string OtherNewLine = string.Equals(
            Environment.NewLine,
            "\n",
            StringComparison.Ordinal
        )
            ? "\r\n"
            : "\n";

        /// <summary>
        /// Every option with a value that is not its default, and whether generated code serves it.
        /// </summary>
        private static readonly Dictionary<string, (object Value, bool Served)> Settings =
            new Dictionary<string, (object Value, bool Served)>
            {
                ["AllowDuplicateProperties"] = (false, false),
                ["AllowOutOfOrderMetadataProperties"] = (true, true),
                ["AllowTrailingCommas"] = (true, true),
                ["DefaultBufferSize"] = (64, true),
                ["DefaultIgnoreCondition"] = (JsonIgnoreCondition.WhenWritingNull, false),
                ["DictionaryKeyPolicy"] = (JsonNamingPolicy.CamelCase, true),
                ["Encoder"] = (JavaScriptEncoder.UnsafeRelaxedJsonEscaping, true),
                ["IgnoreNullValues"] = (true, false),
                ["IgnoreReadOnlyFields"] = (true, true),
                ["IgnoreReadOnlyProperties"] = (true, true),
                ["IncludeFields"] = (true, true),
                ["IndentCharacter"] = ('\t', true),
                ["IndentSize"] = (3, true),
                ["MaxDepth"] = (7, true),
                ["NewLine"] = (OtherNewLine, true),
                ["NumberHandling"] = (JsonNumberHandling.AllowReadingFromString, true),
                ["PreferredObjectCreationHandling"] = (JsonObjectCreationHandling.Populate, false),
                ["PropertyNameCaseInsensitive"] = (true, true),
                ["PropertyNamingPolicy"] = (JsonNamingPolicy.SnakeCaseUpper, true),
                ["ReadCommentHandling"] = (JsonCommentHandling.Skip, true),
                ["ReferenceHandler"] = (ReferenceHandler.IgnoreCycles, true),
                ["RespectNullableAnnotations"] = (true, false),
                ["RespectRequiredConstructorParameters"] = (true, false),
                ["TypeInfoResolver"] = (JsonTypeInfoResolver.Combine(), false),
                ["UnknownTypeHandling"] = (JsonUnknownTypeHandling.JsonNode, true),
                ["UnmappedMemberHandling"] = (JsonUnmappedMemberHandling.Disallow, false),
                ["WriteIndented"] = (true, true),
            };

        private static JsonSerializerOptions ReadOnly(JsonNamingPolicy policy = null)
        {
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = policy,
            };
            options.MakeReadOnly(populateMissingResolver: true);
            return options;
        }

        private static bool Serves(JsonSerializerOptions options)
        {
            return WJsonCodecs.TryGetCodec(typeof(JsonOrdered), options, out _);
        }

        // Kept out of line so that no caller's stack slot holds the options.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference UseAndDrop()
        {
            JsonSerializerOptions options = ReadOnly();
            Serves(options);
            Serves(options);
            return new WeakReference(options);
        }

        private static void Collect(params WeakReference[] references)
        {
            for (
                int attempt = 0;
                attempt < CollectionAttempts && references.Any(reference => reference.IsAlive);
                ++attempt
            )
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.IsFalse(references.Any(reference => reference.IsAlive), "Options were kept.");
        }

        private static string Write(object value, JsonSerializerOptions options)
        {
            Assert.IsTrue(
                WJsonCodecs.TryGetCodec(value.GetType(), options, out WJsonCodec codec),
                "No codec."
            );
            return Write(writer =>
                Assert.IsTrue(WJsonCodecs.TryWrite(writer, value, codec, options))
            );
        }

        private static string Write(Action<Utf8JsonWriter> write)
        {
            ArrayBufferWriter<byte> buffer = new ArrayBufferWriter<byte>();
            using Utf8JsonWriter writer = new Utf8JsonWriter(buffer);
            write(writer);
            writer.Flush();
            return Encoding.UTF8.GetString(buffer.WrittenSpan.ToArray());
        }

        [SetUp]
        public void MakeRoom()
        {
            // The table is shared, so the options of an earlier test have to be gone.
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        [Test]
        public void DepthLimitAppliesOnlyToWrittenMembers()
        {
            JsonSerializerOptions options = new JsonSerializerOptions { MaxDepth = 2 };
            options.MakeReadOnly(populateMissingResolver: true);
            Assert.IsFalse(Serves(options), "The first call remembers these options.");
            JsonContainers value = new JsonContainers
            {
                Leaf = new JsonLeaf(),
                Leaves = new List<JsonLeaf>(),
                Ints = new[] { 1, 2 },
                Points = Array.Empty<JsonPoint>(),
            };
            Assert.AreEqual(JsonSerializer.Serialize(value, options), Write(value, options));

            // Numeric collections with nonstandard number handling use the converter
            // for each element, which checks depth even for a scalar.
            JsonSerializerOptions named = new JsonSerializerOptions(options)
            {
                NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            };
            Assert.Throws<JsonException>(() => JsonSerializer.Serialize(value, named));
            Assert.IsFalse(Serves(named), "The first call remembers the numeric settings.");
            Assert.Throws<JsonException>(() => Write(value, named));

            // A value at the limit can have a null member and an excluded field.
            value.Leaf.Name = "over the limit";
            Assert.Throws<JsonException>(() => JsonSerializer.Serialize(value, options));
            Assert.Throws<JsonException>(() => Write(value, options));

            value.Leaf = null;
            value.Leaves.Add(new JsonLeaf());
            Assert.Throws<JsonException>(() => JsonSerializer.Serialize(value, options));
            Assert.Throws<JsonException>(() => Write(value, options));
        }

        [Test]
        public void OptionsThatCanStillChangeAreNotServed()
        {
            JsonSerializerOptions options = new JsonSerializerOptions();

            Assert.IsFalse(Serves(options));
            Assert.IsFalse(Serves(options));

            options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.MakeReadOnly(populateMissingResolver: true);
            Assert.IsFalse(Serves(options), "The first call only remembers the options.");
            Assert.IsTrue(Serves(options));
            StringAssert.Contains("\"log\":", Write(new JsonOrdered(), options));
            Collect(UseAndDrop());
        }

        [Test]
        public void APolicyThatChangesCannotRenameAnExistingSave()
        {
            PrefixPolicy policy = new PrefixPolicy();
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = policy,
            };
            JsonLeaf leaf = new JsonLeaf { Name = "saved" };
            string json = JsonSerializer.Serialize(leaf, options);
            Assert.IsFalse(WJsonCodecs.TryGetCodec(typeof(JsonLeaf), options, out _));
            policy.Prefix = "changed";
            Assert.AreEqual(json, JsonSerializer.Serialize(leaf, options));
            Assert.AreEqual(leaf.Name, JsonSerializer.Deserialize<JsonLeaf>(json, options).Name);
            Assert.IsFalse(WJsonCodecs.TryGetCodec(typeof(JsonLeaf), options, out _));
            Assert.IsFalse(WJsonCodecs.Serves(typeof(JsonLeaf), options));
        }

        [Test]
        public void CallerEnumPoliciesKeepControl([Values(false, true)] bool typed)
        {
            PrefixPolicy policy = new PrefixPolicy();
            JsonSerializerOptions options = new JsonSerializerOptions();
            options.Converters.Add(
                typed
                    ? new JsonStringEnumConverter<JsonMood>(policy)
                    : new JsonStringEnumConverter(policy)
            );
            JsonContainers value = new JsonContainers { Moods = new[] { JsonMood.Grim } };
            string saved = JsonSerializer.Serialize(value, options);
            WJsonCodecs.TryGetCodec(typeof(JsonContainers), options, out _);
            policy.Prefix = "changed";
            Assert.AreEqual(saved, JsonSerializer.Serialize(value, options));
            Assert.IsFalse(WJsonCodecs.Serves(typeof(JsonContainers), options));
            Assert.IsFalse(WJsonCodecs.TryGetCodec(typeof(JsonContainers), options, out _));
        }

        [Test]
        public void ThrowingSetterIsNotTreatedAsARequestToRetry()
        {
            JsonSerializerOptions options = ReadOnly();
            WJsonCodecs.TryGetCodec(typeof(JsonOrdered), options, out _);
            Assert.IsTrue(WJsonCodecs.TryGetCodec(typeof(JsonOrdered), options, out _));
            const string Json = "{\"B\":13}";
            InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
                WJsonCodecs.TryReadText(Json, typeof(JsonOrdered), options, out JsonOrdered _)
            );
            Assert.AreEqual("13", failure.Message);
        }

        [Test]
        public void EachOptionsInstanceKeepsItsOwnNames()
        {
            JsonSerializerOptions plain = ReadOnly();
            JsonSerializerOptions snake = ReadOnly(JsonNamingPolicy.SnakeCaseUpper);
            JsonLeaf leaf = new JsonLeaf { Name = "n" };
            foreach (JsonSerializerOptions options in new[] { plain, snake, plain, snake })
            {
                WJsonCodecs.TryGetCodec(typeof(JsonLeaf), options, out _);
            }

            Assert.AreEqual("{\"Name\":\"n\"}", Write(leaf, plain));
            Assert.AreEqual("{\"NAME\":\"n\"}", Write(leaf, snake));
            Assert.AreEqual("{\"Name\":\"n\"}", Write(leaf, plain));
        }

        [Test]
        public void DroppedOptionsAreCollectedAndMakeRoom()
        {
            WeakReference[] dropped = Enumerable
                .Range(0, WJsonOptionsPlan.MaxCallerOptions * 2)
                .Select(_ => UseAndDrop())
                .ToArray();
            Collect(dropped);

            JsonSerializerOptions[] kept = Enumerable
                .Range(0, WJsonOptionsPlan.MaxCallerOptions)
                .Select(_ => ReadOnly())
                .ToArray();
            foreach (JsonSerializerOptions options in kept)
            {
                Serves(options);
            }

            Assert.IsTrue(kept.All(Serves), "Collected options still took a place.");
            JsonSerializerOptions late = ReadOnly();
            Serves(late);
            Assert.IsFalse(Serves(late), "The table grew past its limit.");
            GC.KeepAlive(kept);
        }

        [Test]
        public void ARefusalIsForgottenWhenTheMissingTypeIsRegistered()
        {
            JsonSerializerOptions options = ReadOnly();
            Assert.IsTrue(WJsonCodecRegistry.TryRegister(() => new LateRootCodec()));
            WJsonCodecs.TryGetCodec(typeof(LateRoot), options, out _);
            Assert.IsFalse(WJsonCodecs.TryGetCodec(typeof(LateRoot), options, out _));

            Assert.IsTrue(WJsonCodecRegistry.TryRegister(() => new LateLeafCodec()));
            Assert.IsFalse(WJsonCodecRegistry.TryRegister(() => new LateLeafCodec()));

            LateRoot root = new LateRoot { Leaf = new LateLeaf() };
            Assert.AreEqual(JsonSerializer.Serialize(root, options), Write(root, options));
        }

        [Test]
        public void AConverterOfTheCallerWins()
        {
            JsonSerializerOptions root = new JsonSerializerOptions();
            root.Converters.Add(new Claim<JsonLeaf>());
            JsonSerializerOptions scalar = new JsonSerializerOptions();
            scalar.Converters.Add(new Claim<string>());
            JsonSerializerOptions list = new JsonSerializerOptions();
            list.Converters.Add(new Claim<List<JsonLeaf>>());
            JsonSerializerOptions unrelated = new JsonSerializerOptions();
            unrelated.Converters.Add(new Claim<Version>());

            Assert.IsTrue(WJsonCodecs.Build(typeof(JsonLeaf), root) == null);
            Assert.IsTrue(WJsonCodecs.Build(typeof(JsonContainers), root) == null);
            Assert.IsTrue(WJsonCodecs.Build(typeof(JsonLeaf), scalar) == null);
            Assert.IsTrue(WJsonCodecs.Build(typeof(JsonContainers), list) == null);
            // A package converter can delegate to a caller converter for a nested value.
            Assert.IsTrue(WJsonCodecs.Build(typeof(JsonLeaf), list) == null);
            Assert.IsTrue(WJsonCodecs.Build(typeof(JsonLeaf), unrelated) == null);
        }

        [TestCase("same", TestName = "NamesThatCollideAreRefused")]
        [TestCase("bad \uFFFD", TestName = "NamesWithAReplacementCharacterAreRefused")]
        [TestCase(null, TestName = "ANullNameIsRefused")]
        [TestCase("throw", TestName = "ANamingPolicyThatThrowsIsRefused")]
        public void UnusableNamesAreRefused(string name)
        {
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = new FixedName(name),
            };

            Assert.IsTrue(WJsonCodecs.Build(typeof(JsonOrdered), options) == null);
        }

        [Test]
        public void NamesThatDifferOnlyByCaseAreRefusedWhenCaseIsIgnored()
        {
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            };

            Assert.IsTrue(WJsonCodecs.Build(typeof(JsonTwins), options) == null);
            Assert.IsTrue(
                WJsonCodecs.Build(typeof(JsonTwins), new JsonSerializerOptions()) != null
            );
        }

        [Test]
        public void EveryOptionIsServedLikeReflectionOrRefusedOnPurpose()
        {
            JsonContainers value = new JsonContainers
            {
                Moods = new[] { JsonMood.Calm, (JsonMood)5 },
                Leaves = new List<JsonLeaf>
                {
                    new JsonLeaf { Name = "<é>" },
                    null,
                },
            };
            PropertyInfo[] settable = typeof(JsonSerializerOptions)
                .GetProperties()
                .Where(property => property.GetSetMethod() != null)
                .ToArray();
            foreach (PropertyInfo property in settable)
            {
                if (!Settings.TryGetValue(property.Name, out (object Value, bool Served) known))
                {
                    Assert.Fail("Decide whether generated code serves " + property.Name);
                    return;
                }

                JsonSerializerOptions options = new JsonSerializerOptions();
                Assert.AreNotEqual(property.GetValue(options), known.Value, property.Name);
                property.SetValue(options, known.Value);
                WJsonCodec codec = WJsonCodecs.Build(typeof(JsonContainers), options);
                Assert.AreEqual(known.Served, codec != null, property.Name);
                if (!known.Served)
                {
                    continue;
                }

                string expected = Write(writer => JsonSerializer.Serialize(writer, value, options));
                Assert.AreEqual(
                    expected,
                    Write(writer =>
                        Assert.IsTrue(WJsonCodecs.TryWrite(writer, value, codec, options))
                    ),
                    property.Name
                );
                Assert.IsTrue(
                    WJsonCodecs.TryRead(
                        Encoding.UTF8.GetBytes(expected),
                        codec,
                        options,
                        out JsonContainers read
                    ),
                    property.Name
                );
                Assert.AreEqual(
                    JsonGraph.Describe(
                        JsonSerializer.Deserialize<JsonContainers>(expected, options)
                    ),
                    JsonGraph.Describe(read),
                    property.Name
                );
            }
        }

        [Test]
        public void NamedNumbersHonorTheWritersDepthLimit([Values(63, 64, 65, 99)] int depth)
        {
            const int Limit = 100;
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                MaxDepth = Limit,
                NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            };
            WJsonCodecContext context = new WJsonCodecContext(options);

            string AtDepth(bool generated)
            {
                ArrayBufferWriter<byte> buffer = new ArrayBufferWriter<byte>();
                using Utf8JsonWriter writer = new Utf8JsonWriter(
                    buffer,
                    new JsonWriterOptions { MaxDepth = Limit }
                );
                for (int i = 0; i < depth; ++i)
                {
                    writer.WriteStartArray();
                }

                if (generated)
                {
                    context.Scalar<double>().Write(writer, double.NaN, options);
                    context.Scalar<float>().Write(writer, float.NegativeInfinity, options);
                }
                else
                {
                    JsonSerializer.Serialize(writer, double.NaN, options);
                    JsonSerializer.Serialize(writer, float.NegativeInfinity, options);
                }

                for (int i = 0; i < depth; ++i)
                {
                    writer.WriteEndArray();
                }

                writer.Flush();
                return Encoding.UTF8.GetString(buffer.WrittenSpan);
            }

            Assert.AreEqual(AtDepth(false), AtDepth(true));
        }

        [Test]
        public void ManyThreadsShareAPlan()
        {
            JsonSerializerOptions options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            options.Converters.Add(JsonOptionsVariants.EnumNames);
            JsonContainers value = new JsonContainers
            {
                Moods = new[] { JsonMood.Calm, JsonMood.Vivid, (JsonMood)5 },
                Leaves = new List<JsonLeaf> { new JsonLeaf { Name = "leaf" } },
            };
            string expected = JsonSerializer.Serialize(value, options);
            WJsonCodecs.TryGetCodec(typeof(JsonContainers), options, out _);

            Parallel.For(0, 2000, _ =>
            {
                Assert.AreEqual(expected, Write(value, options));
                Assert.IsTrue(
                    WJsonCodecs.TryReadText(
                        expected,
                        typeof(JsonContainers),
                        options,
                        out JsonContainers read
                    )
                );
                Assert.AreEqual(expected, JsonSerializer.Serialize(read, options));
            });
        }

        [Test]
        public void TextIsReadLikeBytes([Values(0, 1, 300_000)] int padding)
        {
            JsonSerializerOptions options = ReadOnly();
            WJsonCodecs.TryGetCodec(typeof(JsonLeaf), options, out _);
            string name = "é漢😀" + new string('ü', padding);
            string json = JsonSerializer.Serialize(new JsonLeaf { Name = name }, options);
            string raw = "{\"Name\":\"" + name + "\"}";
            foreach (string text in new[] { json, raw })
            {
                Assert.IsTrue(
                    WJsonCodecs.TryReadText(text, typeof(JsonLeaf), options, out JsonLeaf leaf)
                );
                Assert.AreEqual(name, leaf.Name);
            }

            Assert.IsFalse(
                WJsonCodecs.TryReadText<JsonLeaf>(
                    "{\"Name\":\"\uD800\"}",
                    typeof(JsonLeaf),
                    options,
                    out _
                ),
                "An unpaired surrogate is an error that System.Text.Json reports."
            );
        }

        [Test]
        public void TextThatCannotBeEncodedDoesNotStayInThePool()
        {
            JsonSerializerOptions options = ReadOnly();
            WJsonCodecs.TryGetCodec(typeof(JsonLeaf), options, out _);
            string text = "{\"Name\":\"" + new string('s', 500) + "\uD800\"}";

            Assert.IsFalse(
                WJsonCodecs.TryReadText<JsonLeaf>(text, typeof(JsonLeaf), options, out _)
            );

            // The pool hands this thread the buffer that it returned last.
            byte[] buffer = ArrayPool<byte>.Shared.Rent(text.Length * 3);
            bool clean = buffer.All(value => value == 0);
            ArrayPool<byte>.Shared.Return(buffer);
            Assert.IsTrue(clean, "The text of the caller stayed in a shared buffer.");
        }

        [Test]
        public void AReadIntoAnotherTypeIsLeftToReflection()
        {
            JsonSerializerOptions options = ReadOnly();
            WJsonCodecs.TryGetCodec(typeof(JsonLeaf), options, out _);
            byte[] payload = Encoding.UTF8.GetBytes("{\"Name\":\"n\"}");

            Assert.IsTrue(WJsonCodecs.TryRead(payload, typeof(JsonLeaf), options, out object leaf));
            Assert.AreEqual("n", ((JsonLeaf)leaf).Name);
            Assert.IsFalse(
                WJsonCodecs.TryRead<Version>(payload, typeof(JsonLeaf), options, out _),
                "The cast fails, and System.Text.Json has to say so."
            );
        }

        private sealed class LateLeaf
        {
            public int Value { get; set; } = 3;
        }

        private sealed class LateRoot
        {
            public LateLeaf Leaf { get; set; }
        }

        private sealed class LateLeafCodec : WJsonObjectCodec<LateLeaf>
        {
            private WJsonCodec<int> _value;

            protected override WJsonMember[] DescribeMembers()
            {
                return new[]
                {
                    new WJsonMember(nameof(LateLeaf.Value), null, 0, WJsonMemberTraits.None),
                };
            }

            protected override void BindMembers(WJsonCodecContext context)
            {
                _value = context.Scalar<int>();
            }

            protected override LateLeaf Create()
            {
                return new LateLeaf();
            }

            protected override void ReadMember(
                int member,
                ref LateLeaf value,
                ref Utf8JsonReader reader,
                JsonSerializerOptions options
            )
            {
                value.Value = _value.Read(ref reader, options);
            }

            protected override void WriteMember(
                int member,
                ref LateLeaf value,
                Utf8JsonWriter writer,
                JsonSerializerOptions options
            )
            {
                _value.Write(writer, value.Value, options);
            }
        }

        private sealed class LateRootCodec : WJsonObjectCodec<LateRoot>
        {
            private WJsonCodec<LateLeaf> _leaf;

            protected override WJsonMember[] DescribeMembers()
            {
                return new[]
                {
                    new WJsonMember(nameof(LateRoot.Leaf), null, 0, WJsonMemberTraits.None),
                };
            }

            protected override void BindMembers(WJsonCodecContext context)
            {
                _leaf = context.Contract<LateLeaf>();
            }

            protected override LateRoot Create()
            {
                return new LateRoot();
            }

            protected override void ReadMember(
                int member,
                ref LateRoot value,
                ref Utf8JsonReader reader,
                JsonSerializerOptions options
            )
            {
                value.Leaf = _leaf.Read(ref reader, options);
            }

            protected override void WriteMember(
                int member,
                ref LateRoot value,
                Utf8JsonWriter writer,
                JsonSerializerOptions options
            )
            {
                _leaf.Write(writer, value.Leaf, options);
            }
        }

        private sealed class Claim<T> : JsonConverter<T>
        {
            public override T Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }

            public override void Write(
                Utf8JsonWriter writer,
                T value,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }
        }

        private sealed class PrefixPolicy : JsonNamingPolicy
        {
            internal string Prefix { get; set; } = string.Empty;

            public override string ConvertName(string name)
            {
                return Prefix + name;
            }
        }

        private sealed class FixedName : JsonNamingPolicy
        {
            private readonly string _name;

            internal FixedName(string name)
            {
                _name = name;
            }

            public override string ConvertName(string name)
            {
                return string.Equals(_name, "throw", StringComparison.Ordinal)
                    ? throw new InvalidOperationException(name)
                    : _name;
            }
        }
    }
}
