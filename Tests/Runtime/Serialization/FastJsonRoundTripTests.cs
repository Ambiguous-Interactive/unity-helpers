// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Text.Json.Serialization;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters;
    using WallstopStudios.UnityHelpers.Tags;
    using Attribute = WallstopStudios.UnityHelpers.Tags.Attribute;

    /// <summary>
    /// Fast JSON keeps read-only collections. A read-only scalar or field needs an explicit annotation.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class FastJsonRoundTripTests
    {
        private static readonly RestorableGlobal<UnityEngine.Random.State> EngineState = new(
            () => UnityEngine.Random.state,
            state => UnityEngine.Random.state = state
        );
        private static readonly Guid Seed = new("00010203-0405-0607-0809-0a0b0c0d0e0f");

        private static IEnumerable<TestCaseData> Generators()
        {
            List<TestCaseData> cases = new();

            void Register<T>(Func<T> create)
                where T : AbstractRandom
            {
                Action verify = () => VerifyGenerator(create());
                cases.Add(new TestCaseData(verify).SetName("FastJson.Resumes." + typeof(T).Name));
            }

            Register(() => new BlastCircuitRandom(Seed));
            Register(() => new DotNetRandom(Seed));
            Register(() => new FlurryBurstRandom(Seed));
            Register(() => new IllusionFlow(Seed));
            Register(() => new LinearCongruentialGenerator(Seed));
            Register(() => new PcgRandom(Seed));
            Register(() => new Philox4x32(Seed));
            Register(() => new PhotonSpinRandom(Seed));
            Register(() => new RomuDuo(Seed));
            Register(() => new Sfc64Random(Seed));
            Register(() => new SplitMix64(Seed));
            Register(() => new SquirrelRandom(42));
            Register(() => new StormDropRandom(Seed));
            Register(() => new SystemRandom(42));
            Register(() => new WaveSplatRandom(Seed));
            Register(() => new WDoomRandom(42));
            Register(() => new WyRandom(Seed));
            Register(() => new XorShiftRandom(42));
            Register(() => new XoroShiroRandom(Seed));
            Register(() => new Xoshiro128StarStar(Seed));
            Register(() => new Xoshiro256StarStar(Seed));
            return cases;
        }

        private static IEnumerable<TestCaseData> Values()
        {
            Vector3 low = new(-1f, 2f, 3.5f);
            Vector3 high = new(4f, 5f, 6f);
            yield return Value(new Line2D(new Vector2(1f, 2f), new Vector2(3f, 4f)));
            yield return Value(new Line3D(low, high));
            yield return Value(new Parabola(maxHeight: 3f, length: 8f));
            yield return Value(new Circle(new Vector2(1f, -2f), 3f));
            yield return Value(new Sphere(low, 2f));
            yield return Value(new BoundingBox3D(low, high));
            yield return Value(BoundingBox3D.Empty).SetName("FastJson.Keeps.EmptyBoundingBox3D");
            yield return Value(new BoundingBox3D(Vector3.zero, Vector3.zero))
                .SetName("FastJson.Keeps.FlatBoundingBox3DAtZero");
        }

        private static IEnumerable<TestCaseData> AttributeValues()
        {
            yield return Value(
                new AttributeModification("Health", ModificationAction.Multiplication, 1.5f)
            );
        }

        private static TestCaseData Value<T>(T value)
        {
            Action verify = () =>
                Assert.AreEqual(
                    value,
                    Serializer.JsonDeserializeFast<T>(Serializer.JsonSerializeFast(value))
                );
            return new TestCaseData(verify).SetName("FastJson.Keeps." + typeof(T).Name);
        }

        private static void VerifyGenerator<T>(T random)
            where T : AbstractRandom
        {
            random.NextByte();
            random.NextBool();
            random.NextGaussian();
            byte[] saved = Serializer.JsonSerializeFast(random);
            RandomState state = random.InternalState;
            T restored = Serializer.JsonDeserializeFast<T>(saved);
            Assert.AreEqual(state, restored.InternalState);
            Assert.AreEqual(
                state,
                Serializer.JsonDeserializeFast<RandomState>(Serializer.JsonSerializeFast(state))
            );

            uint[] expected = new uint[16];
            for (int index = 0; index < expected.Length; ++index)
            {
                expected[index] = random.NextUint();
            }

            restored = Serializer.JsonDeserializeFast<T>(saved);
            foreach (uint draw in expected)
            {
                Assert.AreEqual(draw, restored.NextUint());
            }
        }

        private static void CheckRegisteredNullConverter<T>()
        {
            // Only the test's private element type uses this closure. Reuse it across repeated runs.
            Type type = typeof(Deque<T>);
            if (!WJsonConverterRegistry.TryGet(type, out JsonConverter converter))
            {
                converter = new NullDequeConverter<T>();
                Assert.IsTrue(WJsonConverterRegistry.TryRegister(type, converter));
            }
            Assert.IsInstanceOf<NullDequeConverter<T>>(converter);
            AssertWrites<Deque<T>>(null, Serializer.CreateNormalJsonOptions(), "\"empty\"");
            byte[] bytes = Serializer.JsonSerializeFast<Deque<T>>(null);
            Assert.AreEqual("\"empty\"", Encoding.UTF8.GetString(bytes));
        }

        private static void AssertWrites<T>(T value, JsonSerializerOptions options, string expected)
        {
            Assert.AreEqual(expected, Serializer.JsonStringify(value, options));
            CollectionAssert.AreEqual(
                Encoding.UTF8.GetBytes(expected),
                Serializer.JsonSerialize(value, options)
            );
        }

        [TestCaseSource(nameof(Generators))]
        public void GeneratorsResumeTheirSequence(Action verify)
        {
            verify();
        }

        [Test]
        [Parallelizable(ParallelScope.None)]
        public void UnityRandomResumesItsSequence()
        {
            using RestorableGlobal<UnityEngine.Random.State>.Scope scope = EngineState.Borrow(
                UnityEngine.Random.state
            );
            UnityRandom random = new(42);
            VerifyGenerator(random);
        }

        [TestCaseSource(nameof(Values))]
        public void ValuesKeepTheirData(Action verify)
        {
            verify();
        }

        [TestCaseSource(nameof(AttributeValues))]
        public void AttributeModificationsKeepTheirData(Action verify)
        {
            verify();
        }

        [Test]
        public void AttributesKeepTheirValues()
        {
            Attribute health = new(baseValue: 100f, currentValue: 125f);
            Attribute restored = Serializer.JsonDeserializeFast<Attribute>(
                Serializer.JsonSerializeFast(health)
            );
            Assert.AreEqual(100f, restored.BaseValue);
            Assert.AreEqual(125f, restored.CurrentValue);
        }

        [Test]
        public void FastJsonWritesOnlyWhatALoadNeeds()
        {
            string json = Encoding.UTF8.GetString(
                Serializer.JsonSerializeFast(new Line2D(Vector2.zero, Vector2.one))
            );
            Assert.AreEqual("{\"from\":{\"x\":0,\"y\":0},\"to\":{\"x\":1,\"y\":1}}", json);
        }

        [Test]
        public void EmptyFastSavesFromOlderVersionsStillLoad()
        {
            byte[] empty = Encoding.UTF8.GetBytes("{}");
            Assert.AreEqual(
                new PcgRandom(default(RandomState)).InternalState,
                Serializer.JsonDeserializeFast<PcgRandom>(empty).InternalState
            );
            Assert.AreEqual(0f, Serializer.JsonDeserializeFast<Attribute>(empty).BaseValue);
        }

        [Test]
        public void EmptyGeometrySavesFromOlderVersionsLoadOnlyWhenTheDefaultIsValid()
        {
            byte[] empty = Encoding.UTF8.GetBytes("{}");
            Assert.AreEqual(default(Line2D), Serializer.JsonDeserializeFast<Line2D>(empty));
            Assert.AreEqual(default(Line3D), Serializer.JsonDeserializeFast<Line3D>(empty));
            Assert.AreEqual(default(Circle), Serializer.JsonDeserializeFast<Circle>(empty));
            Assert.AreEqual(default(Sphere), Serializer.JsonDeserializeFast<Sphere>(empty));
            Assert.AreEqual(
                BoundingBox3D.Empty,
                Serializer.JsonDeserializeFast<BoundingBox3D>(empty)
            );
            Assert.IsFalse(Serializer.TryJsonDeserializeFast(empty, out Parabola _));
        }

        [Test]
        public void MarkedMembersAreSavedWithoutAParameterlessConstructor()
        {
            string json = Encoding.UTF8.GetString(
                Serializer.JsonSerializeFast(new Checkpoint(level: 3, seed: 7))
            );
            Assert.AreEqual("{\"Level\":3,\"seed\":7}", json);
        }

        [Test]
        public void FastWritersKeepReadOnlyCollectionsAndConditionalValues()
        {
            ProgressSave value = new(new List<string> { "56" });
            const string Expected =
                "{\"Progress\":[\"56\"],\"Codes\":[\"a\"],\"Map\":{\"key\":\"b\"},\"Stage\":56}";
            AssertWrites(value, Serializer.CreateFastJsonOptions(), Expected);
            CollectionAssert.AreEqual(
                Encoding.UTF8.GetBytes(Expected),
                Serializer.JsonSerializeFast(value)
            );
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            options.Converters.Insert(0, new RejectArrayConverter());
            AssertWrites(value, options, Expected);
        }

        [Test]
        public void WritersKeepPrivateGettersAndIgnoredMembersOutOfSaves()
        {
            AccessSave value = new(56);
            const string Expected = "{\"Allowed\":56,\"Rank\":57,\"Included\":58}";
            AssertWrites(value, Serializer.CreateNormalJsonOptions(), Expected);
            AssertWrites(value, Serializer.CreateFastJsonOptions(), Expected);
#if !UNITY_6000_5_OR_NEWER
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();
            options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWriting;
            AssertWrites(value, options, Expected);
#endif
            CollectionAssert.AreEqual(
                Encoding.UTF8.GetBytes(Expected),
                Serializer.JsonSerializeFast(value)
            );
        }

        [Test]
        public void WritersKeepExplicitNamesAndApplyPoliciesOnlyToUnnamedMembers()
        {
            NamedSave value = new(56);
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.PropertyNamingPolicy = new PrefixNames();
            AssertWrites(
                value,
                options,
                "{\"GOLD_COUNT\":56,\"\":57,\"custom_Score\":58,\"BONUS\":59}"
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NullSavesUseTheConverterExactlyOncePerWrite(bool fast)
        {
            JsonSerializerOptions options = fast
                ? Serializer.CreateFastJsonOptions()
                : Serializer.CreateNormalJsonOptions();
            NullSaveConverter converter = new();
            options.Converters.Insert(0, converter);
            const string Missing = "\"missing\"";
            Assert.AreEqual(Missing, Serializer.JsonStringify<NamedSave>(null, options));
            Assert.AreEqual(1, converter.Writes);
            byte[] bytes = Serializer.JsonSerialize<NamedSave>(null, options);
            Assert.AreEqual(Missing, Encoding.UTF8.GetString(bytes));
            Assert.AreEqual(2, converter.Writes);
            byte[] buffer = { 17, 23 };
            int written = Serializer.JsonSerialize<NamedSave>(null, options, ref buffer);
            Assert.AreEqual(Missing, Encoding.UTF8.GetString(buffer, 0, written));
            Assert.AreEqual(3, converter.Writes);

            converter.Reject = true;
            byte[] previous = (byte[])buffer.Clone();
            SerializationCorruptDataException error =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonSerialize<NamedSave>(null, options, ref buffer)
                );
            Assert.IsInstanceOf<JsonException>(error.InnerException);
            Assert.AreEqual(4, converter.Writes);
            Assert.AreEqual(1, converter.Claims);
            CollectionAssert.AreEqual(previous, buffer);
            Assert.AreEqual(
                "null",
                Encoding.UTF8.GetString(Serializer.JsonSerialize<NamedSave>(null))
            );
            Assert.AreEqual(
                "null",
                Encoding.UTF8.GetString(Serializer.JsonSerializeFast<NamedSave>(null))
            );
        }

        [Test]
        public void ByteWriterLetsTheSerializerSelectTheNullConverterOnFirstUse()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            NullSaveConverter converter = new();
            options.Converters.Add(converter);
            byte[] bytes = Serializer.JsonSerialize<NamedSave>(null, options);
            Assert.AreEqual("\"missing\"", Encoding.UTF8.GetString(bytes));
            Assert.AreEqual(1, converter.Claims);
            Assert.AreEqual(1, converter.Writes);
            Assert.AreEqual("\"missing\"", Serializer.JsonStringify<NamedSave>(null, options));
            Assert.AreEqual(1, converter.Claims);
            Assert.AreEqual(2, converter.Writes);
        }

        [Test]
        public void RegisteredCollectionConverterCanRepresentNullSaves()
        {
            CheckRegisteredNullConverter<NamedSave>();
        }

        [Test]
        public void WritersRespectReadOnlyFieldRules()
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.IgnoreReadOnlyFields = true;
            AssertWrites(new FieldSave(56), options, "{\"Labels\":[\"a\"],\"Score\":56}");
            AssertWrites(new FieldSave(0), options, "{\"Labels\":[\"a\"]}");
        }

        [Test]
        public void WritersPropagateNamingPolicyFailuresAndKeepTheCallerBuffer()
        {
            NamedSave value = new(56);
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.PropertyNamingPolicy = new RefuseNames();
            byte[] buffer = { 1, 2, 3 };
            SerializationCorruptDataException text =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonStringify(value, options)
                );
            SerializationCorruptDataException bytes =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonSerialize(value, options, ref buffer)
                );
            Assert.IsInstanceOf<JsonException>(text.InnerException);
            Assert.IsInstanceOf<JsonException>(bytes.InnerException);
            AssertInvalidName(new Checkpoint(3, 7), nameof(Checkpoint.NextLevel));
            AssertInvalidName(new AccessSave(56), nameof(AccessSave.Hidden));
            AssertInvalidName(new AccessSave(56), nameof(AccessSave.Skipped));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, buffer);

            void AssertInvalidName<T>(T save, string name)
            {
                JsonSerializerOptions fast = Serializer.CreateFastJsonOptions();
                fast.PropertyNamingPolicy = new RejectName(name);
                Assert.Throws<InvalidOperationException>(() =>
                    Serializer.JsonStringify(save, fast)
                );
                Assert.Throws<InvalidOperationException>(() =>
                    Serializer.JsonSerialize(save, fast, ref buffer)
                );
            }
        }

        [Test]
        public void WritersRespectHiddenMembersAndPrivateBaseOptIns()
        {
            InheritedSave value = new(56);
            const string Expected = "{\"Gold\":56,\"PrivateScore\":57}";
            AssertWrites(value, Serializer.CreateNormalJsonOptions(), Expected);
            AssertWrites(value, Serializer.CreateFastJsonOptions(), Expected);
            CollectionAssert.AreEqual(
                Encoding.UTF8.GetBytes(Expected),
                Serializer.JsonSerializeFast(value)
            );
        }

        private class SaveBase
        {
            public int Gold { get; set; }
            public int Secret { get; set; } = 10;
            public virtual int Excluded => 11;

            [JsonInclude]
            private int PrivateScore { get; set; } = 57;
        }

        private sealed class InheritedSave : SaveBase
        {
            public new int Secret
            {
                private get => throw new InvalidOperationException();
                set { }
            }

            [JsonIgnore]
            public override int Excluded => throw new InvalidOperationException();

            private new int Gold { get; set; } = 12;

            public InheritedSave(int gold)
            {
                base.Gold = gold;
            }
        }

        private sealed class ProgressSave
        {
            public List<string> Progress { get; }
            public IReadOnlyList<string> Codes { get; } = new[] { "a" };
            public Dictionary<string, string> Map { get; } = new() { { "key", "b" } };

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
            public int Stage => 56;

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public string Hint => null;

            public int Calculated
            {
                get => throw new InvalidOperationException();
                private set { }
            }

            [JsonInclude]
            public string ReadOnly => throw new InvalidOperationException();

            public byte[] Binary => throw new InvalidOperationException();
            public JsonArray Array => throw new InvalidOperationException();
            public JsonObject Object => throw new InvalidOperationException();

            public ProgressSave(List<string> progress)
            {
                Progress = progress;
            }
        }

        private sealed class AccessSave
        {
            [JsonIgnore]
            public int Skipped => throw new InvalidOperationException();

            [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            public int Hidden
            {
                private get => throw new InvalidOperationException();
                set { }
            }

            public List<string> HiddenList
            {
                private get => throw new InvalidOperationException();
                set { }
            }

            [JsonInclude]
            public int Allowed { private get; set; }

            [JsonInclude]
            public int Rank { get; private set; }

#if !UNITY_6000_5_OR_NEWER
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
            public int Omitted { get; set; }
#endif

            [JsonInclude]
            private int Included { get; set; }

            public AccessSave(int allowed)
            {
                Allowed = allowed;
                Rank = allowed + 1;
                Included = allowed + 2;
            }
        }

        private sealed class NamedSave
        {
            [JsonPropertyName("GOLD_COUNT")]
            public int Gold { get; set; }

            [JsonPropertyName("")]
            public int Health { get; set; }

            public int Score { get; set; }

            [JsonPropertyName("BONUS")]
            public readonly int Bonus;

            public NamedSave(int gold)
            {
                Gold = gold;
                Health = gold + 1;
                Score = gold + 2;
                Bonus = gold + 3;
            }
        }

        private sealed class FieldSave
        {
            public readonly string[] Labels = { "a" };

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
            public readonly int Score;

            public readonly int Ordinary;

            public FieldSave(int score)
            {
                Score = score;
                Ordinary = score + 1;
            }
        }

        private sealed class PrefixNames : JsonNamingPolicy
        {
            public override string ConvertName(string name)
            {
                return "custom_" + name;
            }
        }

        private sealed class NullDequeConverter<T> : JsonConverter<Deque<T>>
        {
            public override bool HandleNull => true;

            public override Deque<T> Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }

            public override void Write(
                Utf8JsonWriter writer,
                Deque<T> value,
                JsonSerializerOptions options
            )
            {
                writer.WriteStringValue(value == null ? "empty" : "present");
            }
        }

        private sealed class NullSaveConverter : JsonConverter<NamedSave>
        {
            public override bool HandleNull => true;
            public int Claims { get; private set; }
            public int Writes { get; private set; }
            public bool Reject { get; set; }

            public override bool CanConvert(Type typeToConvert)
            {
                if (typeToConvert != typeof(NamedSave))
                {
                    return false;
                }

                ++Claims;
                return Claims == 1;
            }

            public override NamedSave Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }

            public override void Write(
                Utf8JsonWriter writer,
                NamedSave value,
                JsonSerializerOptions options
            )
            {
                ++Writes;
                if (Reject)
                {
                    throw new JsonException("A save is required.");
                }
                writer.WriteStringValue(value == null ? "missing" : "present");
            }
        }

        private sealed class RejectArrayConverter : JsonConverterFactory
        {
            public override bool CanConvert(Type typeToConvert)
            {
                return typeToConvert == typeof(string[]);
            }

            public override JsonConverter CreateConverter(
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                throw new InvalidOperationException();
            }
        }

        private sealed class RejectName : JsonNamingPolicy
        {
            private readonly string _rejected;

            public RejectName(string rejected)
            {
                _rejected = rejected;
            }

            public override string ConvertName(string name)
            {
                return string.Equals(name, _rejected, StringComparison.Ordinal) ? null : name;
            }
        }

        private sealed class RefuseNames : JsonNamingPolicy
        {
            public override string ConvertName(string name)
            {
                throw new JsonException();
            }
        }

        /* An IL2CPP player writes such a class with the package's own writer. */
        private sealed class Checkpoint
        {
            [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            public int Level { get; }

            public int NextLevel => Level + 1;

            [JsonInclude]
            public readonly int seed;

            public readonly int bonus;

            [JsonConstructor]
            public Checkpoint(int level, int seed)
            {
                Level = level;
                this.seed = seed;
                bonus = level * seed;
            }
        }
    }
}
