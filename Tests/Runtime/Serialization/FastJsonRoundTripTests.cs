// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json.Serialization;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Attribute = WallstopStudios.UnityHelpers.Tags.Attribute;

    /// <summary>
    /// Fast JSON leaves out fields and read-only properties, so package types whose data lives in
    /// them have to ask for it.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class FastJsonRoundTripTests
    {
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

        [TestCaseSource(nameof(Generators))]
        [SkipUnderIL2CPP(RunsOnUnity2022 = true)]
        public void GeneratorsResumeTheirSequence(Action verify)
        {
            verify();
        }

        [Test]
        [SkipUnderIL2CPP(RunsOnUnity2022 = true)]
        public void UnityRandomResumesItsSequence()
        {
            UnityRandom random = new(42);
            VerifyGenerator(random);
        }

        [TestCaseSource(nameof(Values))]
        public void ValuesKeepTheirData(Action verify)
        {
            verify();
        }

        [TestCaseSource(nameof(AttributeValues))]
        [SkipUnderIL2CPP(RunsOnUnity2022 = true)]
        public void AttributeModificationsKeepTheirData(Action verify)
        {
            verify();
        }

        [Test]
        [SkipUnderIL2CPP(RunsOnUnity2022 = true)]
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
        [SkipUnderIL2CPP(RunsOnUnity2022 = true)]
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
