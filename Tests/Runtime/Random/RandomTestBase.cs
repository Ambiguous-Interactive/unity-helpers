// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Random
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Runtime.CompilerServices;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization;

    public enum TestValues
    {
        Value0,
        Value1,
        Value2,
        Value3,
        Value4,
        Value5,
        Value6,
        Value7,
        Value8,
        Value9,
    }

    public abstract class RandomTestBase
    {
        protected const uint DeterministicSeed32 = 0xC0FFEE11U;
        protected const ulong DeterministicSeed64 = 0x0123456789ABCDEFUL;
        protected const ulong DeterministicSeed64B = 0xF0E1D2C3B4A59687UL;
        protected const int DeterministicSeedInt = 0x1BADC0DE;

        private const int HistogramLength = 1_000;
        private const int NumGeneratorChecks = 1_000;
        private const int NormalIterations = 1_000;
        private const int DefaultFastNoiseMapIterations = 6;
        private const int NoiseMapExclusiveMaxDimension = 75;
        private const string RandomSampleCountEnvironmentVariable = "UH_RANDOM_SAMPLE_COUNT";
        private const string NoiseMapIterationsEnvironmentVariable =
            "UH_RANDOM_NOISE_MAP_ITERATIONS";

        /*
            Reduced default sample counts keep ordinary correctness runs bounded; benchmark lane overrides
            restore broader statistical coverage.
        */
        private const int DefaultFastSampleCount = 250_000;

        // A sigma-based floor prevents reduced-sample variance from exceeding a fixed relative tolerance.
        private const double DeviationSigmaFloor = 5.5;

        protected static readonly Guid DeterministicGuid = new(
            "11223344-5566-7788-99AA-BBCCDDEEFF00"
        );
        private static readonly int SampleCount = ResolvePositiveIntEnvironmentVariable(
            RandomSampleCountEnvironmentVariable,
            DefaultFastSampleCount
        );
        private static readonly int NoiseMapIterationCount = ResolvePositiveIntEnvironmentVariable(
            NoiseMapIterationsEnvironmentVariable,
            DefaultFastNoiseMapIterations
        );
        private static readonly (int Width, int Height)[] FastNoiseMapDimensions =
        {
            (1, 1),
            (1, NoiseMapExclusiveMaxDimension - 1),
            (NoiseMapExclusiveMaxDimension - 1, 1),
            (8, 8),
            (17, 31),
            (NoiseMapExclusiveMaxDimension - 1, NoiseMapExclusiveMaxDimension - 1),
        };

        private static bool CheckApproximateNormality(IEnumerable<double> data)
        {
            IReadOnlyList<double> input = data as IReadOnlyList<double> ?? data.ToArray();
            int n = input.Count;
            if (n < 3)
            {
                return true;
            }

            double mean = input.Average();
            double variance = input.Sum(x => Math.Pow(x - mean, 2)) / n;
            double stdDev = Math.Sqrt(variance);

            double skewness = input.Sum(x => Math.Pow((x - mean) / stdDev, 3)) / n;
            double kurtosis = input.Sum(x => Math.Pow((x - mean) / stdDev, 4)) / n - 3;

            const double skewnessThreshold = 0.5;
            const double kurtosisThreshold = 1.0;

            return Math.Abs(skewness) < skewnessThreshold && Math.Abs(kurtosis) < kurtosisThreshold;
        }

        private static int ResolvePositiveIntEnvironmentVariable(
            string variableName,
            int defaultValue
        )
        {
            string raw = Environment.GetEnvironmentVariable(variableName);
            if (!string.IsNullOrWhiteSpace(raw) && int.TryParse(raw, out int parsed) && 0 < parsed)
            {
                return parsed;
            }

            return defaultValue;
        }

        private static IEnumerable<(int Width, int Height)> EnumerateNoiseMapDimensions(
            IRandom random
        )
        {
            if (NoiseMapIterationCount <= FastNoiseMapDimensions.Length)
            {
                for (int i = 0; i < NoiseMapIterationCount; ++i)
                {
                    yield return FastNoiseMapDimensions[i];
                }

                yield break;
            }

            for (int i = 0; i < NoiseMapIterationCount; ++i)
            {
                yield return (
                    random.Next(1, NoiseMapExclusiveMaxDimension),
                    random.Next(1, NoiseMapExclusiveMaxDimension)
                );
            }
        }

        [TearDown]
        public virtual void Teardown() { }

        [Test]
        [Parallelizable]
        public void Bool()
        {
            TestAndVerify(
                random => Math.Min(HistogramLength - 1, Convert.ToInt32(random.NextBool())),
                maxLength: Math.Min(2, HistogramLength)
            );
        }

        [Test]
        [Parallelizable]
        public void Int()
        {
            TestAndVerify(random => random.Next(0, HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void IntRaw()
        {
            int sampleLength = GetSampleLength();
            TestAndVerify(random =>
                (int)((1.0 * random.Next()) / (1.0 * int.MaxValue) * sampleLength)
            );
        }

        [Test]
        [Parallelizable]
        public void IntRange()
        {
            TestAndVerify(random => random.Next(HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void IntDistribution()
        {
            TestAndVerify(random =>
                (int)(random.Next() / ((1.0 * int.MaxValue) / HistogramLength))
            );
        }

        [Test]
        [Parallelizable]
        public void IntMaxRange()
        {
            TestAndVerify(random =>
                (int)(
                    (random.Next(int.MinValue, int.MaxValue) + (-1.0 * int.MinValue))
                    / (1.0 * int.MaxValue - int.MinValue)
                    * HistogramLength
                )
            );
        }

        [Test]
        [Parallelizable]
        public void Uint()
        {
            TestAndVerify(random => (int)random.NextUint(0, (uint)HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void UintRange()
        {
            TestAndVerify(random => (int)random.NextUint((uint)HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void UintDistribution()
        {
            TestAndVerify(random =>
                (int)(random.NextUint() / ((1.0 * uint.MaxValue) / HistogramLength))
            );
        }

        [Test]
        [Parallelizable]
        public void UintMaxRange()
        {
            TestAndVerify(random =>
                (int)(
                    (random.NextUint(uint.MinValue, uint.MaxValue) + (1.0 * uint.MinValue))
                    / (1.0 * uint.MaxValue)
                    * HistogramLength
                )
            );
        }

        [Test]
        [Parallelizable]
        public void Short()
        {
            TestAndVerify(
                random => random.NextShort(0, (short)HistogramLength),
                maxLength: (short.MaxValue - short.MinValue)
            );
        }

        [Test]
        [Parallelizable]
        public void ShortRaw()
        {
            int sampleLength = GetSampleLength(short.MaxValue);
            TestAndVerify(
                random => (int)((1.0 * random.NextShort()) / (1.0 * short.MaxValue) * sampleLength),
                maxLength: short.MaxValue
            );
        }

        [Test]
        [Parallelizable]
        public void ShortRange()
        {
            TestAndVerify(
                random => random.NextShort((short)HistogramLength),
                maxLength: (short.MaxValue - short.MinValue)
            );
        }

        [Test]
        [Parallelizable]
        public void ShortMaxRange()
        {
            TestAndVerify(random =>
                (int)(
                    (random.NextShort(short.MinValue, short.MaxValue) + (-1.0 * short.MinValue))
                    / (1.0 * short.MaxValue - short.MinValue)
                    * HistogramLength
                )
            );
        }

        [Test]
        [Parallelizable]
        public void Byte()
        {
            byte maximum = (byte)GetSampleLength(byte.MaxValue);
            TestAndVerify(random => random.NextByte(0, maximum), maximum);
        }

        [Test]
        [Parallelizable]
        public void ByteRaw()
        {
            int sampleLength = GetSampleLength(byte.MaxValue);
            TestAndVerify(
                random => (int)((1.0 * random.NextByte()) / (1.0 * byte.MaxValue) * sampleLength),
                maxLength: byte.MaxValue
            );
        }

        [Test]
        [Parallelizable]
        public void ByteRange()
        {
            byte maximum = (byte)GetSampleLength(byte.MaxValue);
            TestAndVerify(random => random.NextByte(maximum), maximum);
        }

        [Test]
        [Parallelizable]
        public void ByteMaxRange()
        {
            int sampleCount = Math.Min((byte.MaxValue - byte.MinValue), HistogramLength);
            TestAndVerify(
                random =>
                    Math.Clamp(
                        (int)(
                            (random.NextByte(byte.MinValue, byte.MaxValue) + (-1.0 * byte.MinValue))
                            / (1.0 * byte.MaxValue - byte.MinValue)
                            * sampleCount
                        ),
                        0,
                        sampleCount - 1
                    ),
                maxLength: sampleCount
            );
        }

        [Test]
        [Parallelizable]
        public void Float()
        {
            TestAndVerify(random =>
                Math.Clamp(
                    (int)Math.Floor(random.NextFloat(0, HistogramLength)),
                    0,
                    HistogramLength - 1
                )
            );
        }

        [Test]
        [Parallelizable]
        public void FloatRange()
        {
            TestAndVerify(random =>
                Math.Clamp(
                    (int)Math.Floor(random.NextFloat(HistogramLength)),
                    0,
                    HistogramLength - 1
                )
            );
        }

        [Test]
        [Parallelizable]
        public void FloatDistribution()
        {
            TestAndVerify(random => (int)(random.NextFloat() * HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void FloatMaxRange()
        {
            TestAndVerify(random =>
                Math.Clamp(
                    (int)(
                        (random.NextFloat(float.MinValue, float.MaxValue) + (-1.0 * float.MinValue))
                        / (1.0 * float.MaxValue - float.MinValue)
                        * HistogramLength
                    ),
                    0,
                    HistogramLength - 1
                )
            );
        }

        [Test]
        [Parallelizable]
        public void Double()
        {
            TestAndVerify(random =>
                Math.Clamp(
                    (int)Math.Floor(random.NextDouble(0, HistogramLength)),
                    0,
                    HistogramLength - 1
                )
            );
        }

        [Test]
        [Parallelizable]
        public void DoubleRange()
        {
            TestAndVerify(random =>
                Math.Clamp(
                    (int)Math.Floor(random.NextDouble(HistogramLength)),
                    0,
                    HistogramLength - 1
                )
            );
        }

        [Test]
        [Parallelizable]
        public void DoubleDistribution()
        {
            TestAndVerify(random => (int)(random.NextDouble() * HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void DoubleMaxRange()
        {
            IRandom random = NewRandom();
            int invalidIndex = -1;
            double invalidValue = 0;
            for (int i = 0; i < SampleCount; ++i)
            {
                double value = random.NextDouble(double.MinValue, double.MaxValue);
                if (invalidIndex < 0 && (double.IsNaN(value) || double.IsInfinity(value)))
                {
                    invalidIndex = i;
                    invalidValue = value;
                }
            }

            Assert.AreEqual(
                -1,
                invalidIndex,
                $"Sample {invalidIndex} was not finite: {invalidValue}."
            );
        }

        [Test]
        [Parallelizable]
        public void Long()
        {
            TestAndVerify(random => (int)random.NextLong(0, HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void LongRaw()
        {
            int sampleLength = GetSampleLength();
            TestAndVerify(random =>
                (int)(1.0 * random.NextLong() / (1.0 * long.MaxValue) * sampleLength)
            );
        }

        [Test]
        [Parallelizable]
        public void LongRange()
        {
            TestAndVerify(random => (int)random.NextLong(HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void LongMaxRange()
        {
            TestAndVerify(random =>
                (int)(
                    (random.NextLong(long.MinValue, long.MaxValue) + (-1.0 * long.MinValue))
                    / (1.0 * long.MaxValue - long.MinValue)
                    * HistogramLength
                )
            );
        }

        [Test]
        [Parallelizable]
        public void Ulong()
        {
            TestAndVerify(random => (int)random.NextUlong(0, (ulong)HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void UlongRaw()
        {
            int sampleLength = GetSampleLength();
            TestAndVerify(random =>
                (int)(1.0 * random.NextUlong() / (1.0 * ulong.MaxValue) * sampleLength)
            );
        }

        [Test]
        [Parallelizable]
        public void UlongRange()
        {
            TestAndVerify(random => (int)random.NextUlong((ulong)HistogramLength));
        }

        [Test]
        [Parallelizable]
        public void UlongMaxRange()
        {
            TestAndVerify(random =>
                (int)(
                    (random.NextUlong(ulong.MinValue, ulong.MaxValue) + (-1.0 * ulong.MinValue))
                    / (1.0 * ulong.MaxValue - ulong.MinValue)
                    * HistogramLength
                )
            );
        }

        [Test]
        [Parallelizable]
        public void NextBytes()
        {
            IRandom random = NewRandom();
            HashSet<byte> seen = new();
            int total = 0;
            for (int i = 0; i < NormalIterations; ++i)
            {
                int size = random.Next(1, 40);
                total += size;
                byte[] buffer = new byte[size];
                random.NextBytes(buffer);
                foreach (byte value in buffer)
                {
                    seen.Add(value);
                }
            }

            double seenTargetMin = Math.Min(total, byte.MaxValue) * 0.9;
            double seenTargetMax = Math.Min(total, byte.MaxValue) * 1.1;
            Assert.LessOrEqual(seenTargetMin, seen.Count);
            Assert.GreaterOrEqual(seenTargetMax, seen.Count);
        }

        [Test]
        [Parallelizable]
        public void NextGaussian()
        {
            IRandom random = NewRandom();
            List<double> values = new();
            for (int i = 0; i < NormalIterations; ++i)
            {
                double value = random.NextGaussian();
                values.Add(value);
            }

            Assert.IsTrue(CheckApproximateNormality(values));
        }

        [Test]
        [Parallelizable]
        public void NextGuid()
        {
            IRandom random = NewRandom();

            HashSet<Guid> seen = new();
            for (int i = 0; i < NormalIterations; ++i)
            {
                Guid value = random.NextGuid();
                seen.Add(value);
            }

            Assert.LessOrEqual(NormalIterations * 0.9, seen.Count);
        }

        [Test]
        [Parallelizable]
        public void NextWGuid()
        {
            IRandom random = NewRandom();

            HashSet<WGuid> seen = new();
            for (int i = 0; i < NormalIterations; ++i)
            {
                WGuid value = random.NextWGuid();
                seen.Add(value);
            }

            Assert.LessOrEqual(NormalIterations * 0.9, seen.Count);
        }

        [Test]
        [Parallelizable]
        public void Copy()
        {
            IRandom random1 = NewRandom();
            IRandom random2 = random1.Copy();
            Assert.AreEqual(random1.InternalState, random2.InternalState);
            // UnityRandom has shared state, the below test is not possible for it. We did all we could.
            if (NewRandom() is not UnityRandom)
            {
                for (int i = 0; i < NumGeneratorChecks; ++i)
                {
                    Assert.AreEqual(random1.Next(), random2.Next());
                    Assert.AreEqual(random1.InternalState, random2.InternalState);
                }
            }

            Assert.AreEqual(random1.InternalState, random2.InternalState);
            IRandom random3 = random1.Copy();
            Assert.AreEqual(random1.InternalState, random3.InternalState);
            if (NewRandom() is not UnityRandom)
            {
                for (int i = 0; i < NumGeneratorChecks; ++i)
                {
                    Assert.AreEqual(random1.Next(), random3.Next());
                    Assert.AreEqual(random1.InternalState, random3.InternalState);
                }
            }
        }

        [Test]
        [Parallelizable]
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
        public void JsonSerialization()
        {
            IRandom random = NewRandom();
            string json = random.ToJson();
            IRandom deserialized = Serializer.JsonDeserialize<IRandom>(json, random.GetType());
            Assert.AreEqual(random.InternalState, deserialized.InternalState);

            if (random is not UnityRandom)
            {
                for (int i = 0; i < NumGeneratorChecks; ++i)
                {
                    Assert.AreEqual(random.Next(), deserialized.Next(), "Iteration: " + i);
                    Assert.AreEqual(
                        random.InternalState,
                        deserialized.InternalState,
                        "Iteration: " + i
                    );
                }
            }
        }

        [Test]
        [Parallelizable]
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
        public void JsonSerializationWithMix()
        {
            for (int preMix = 1; preMix < 10; ++preMix)
            {
                IRandom random = NewRandom();
                for (int j = 0; j < preMix; ++j)
                {
                    _ = random.Next();
                }

                string json = random.ToJson();
                IRandom deserialized = Serializer.JsonDeserialize<IRandom>(json, random.GetType());
                Assert.AreEqual(random.InternalState, deserialized.InternalState);

                if (random is not UnityRandom)
                {
                    for (int i = 0; i < NumGeneratorChecks; ++i)
                    {
                        Assert.AreEqual(random.Next(), deserialized.Next(), "Iteration: " + i);
                        Assert.AreEqual(
                            random.InternalState,
                            deserialized.InternalState,
                            "Iteration: " + i
                        );
                    }
                }
            }
        }

        [Test]
        [Parallelizable]
#if !WALLSTOP_PROTO
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
#endif
        public void ProtobufSerialization()
        {
            IRandom random = NewRandom();
            byte[] serialized = Serializer.ProtoSerialize(random);
            IRandom deserialized = Serializer.ProtoDeserialize<IRandom>(serialized);
            Assert.AreEqual(random.InternalState, deserialized.InternalState);

            if (random is not UnityRandom)
            {
                for (int i = 0; i < NumGeneratorChecks; ++i)
                {
                    Assert.AreEqual(random.Next(), deserialized.Next());
                    Assert.AreEqual(random.InternalState, deserialized.InternalState);
                }
            }
        }

        [Test]
        [Parallelizable]
#if !WALLSTOP_PROTO
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
#endif
        public void ProtobufSerializationWithMix()
        {
            for (int preMix = 1; preMix < 10; ++preMix)
            {
                IRandom random = NewRandom();
                for (int j = 0; j < preMix; ++j)
                {
                    _ = random.Next();
                }

                byte[] serialized = Serializer.ProtoSerialize(random);
                IRandom deserialized = Serializer.ProtoDeserialize<IRandom>(serialized);
                Assert.AreEqual(random.InternalState, deserialized.InternalState);

                if (random is not UnityRandom)
                {
                    for (int i = 0; i < NumGeneratorChecks; ++i)
                    {
                        Assert.AreEqual(random.Next(), deserialized.Next(), "Iteration: " + i);
                        Assert.AreEqual(
                            random.InternalState,
                            deserialized.InternalState,
                            "Iteration: " + i
                        );
                    }
                }
            }
        }

        [Test]
        [Parallelizable]
        public void NextEnumerable()
        {
            IRandom random = NewRandom();
            for (int i = 0; i < NormalIterations; ++i)
            {
                HashSet<TestValues> selected = Enum.GetValues(typeof(TestValues))
                    .OfType<TestValues>()
                    .Shuffled(random)
                    .Skip(3)
                    .ToHashSet();

                TestValues value = random.NextOf(selected.Shuffled(random));
                Assert.IsTrue(selected.Contains(value));
            }
        }

        [Test]
        [Parallelizable]
        public void NextEnumerableExcept()
        {
            IRandom random = NewRandom();
            for (int i = 0; i < NormalIterations; ++i)
            {
                TestValues exception = random.NextEnum<TestValues>();
                HashSet<TestValues> selected = Enum.GetValues(typeof(TestValues))
                    .OfType<TestValues>()
                    .Shuffled(random)
                    .Skip(3)
                    .ToHashSet();

                TestValues value = random.NextOfExcept(selected.Shuffled(random), exception);
                Assert.IsTrue(selected.Contains(value));
                Assert.AreNotEqual(value, exception);
            }
        }

        [Test]
        [Parallelizable]
        public void NextArray()
        {
            IRandom random = NewRandom();
            for (int i = 0; i < NormalIterations; ++i)
            {
                TestValues[] values = Enum.GetValues(typeof(TestValues))
                    .OfType<TestValues>()
                    .Shuffled(random)
                    .Skip(3)
                    .ToArray();

                TestValues value = random.NextOf(values);
                Assert.IsTrue(values.Contains(value));
            }
        }

        [Test]
        [Parallelizable]
        public void NextList()
        {
            IRandom random = NewRandom();
            for (int i = 0; i < NormalIterations; ++i)
            {
                List<TestValues> values = Enum.GetValues(typeof(TestValues))
                    .OfType<TestValues>()
                    .Shuffled(random)
                    .Skip(3)
                    .ToList();

                TestValues value = random.NextOf(values);
                Assert.IsTrue(values.Contains(value));
            }
        }

        [Test]
        [Parallelizable]
        public void NextHashSet()
        {
            IRandom random = NewRandom();
            for (int i = 0; i < NormalIterations; ++i)
            {
                HashSet<TestValues> values = Enum.GetValues(typeof(TestValues))
                    .OfType<TestValues>()
                    .Shuffled(random)
                    .Skip(3)
                    .ToHashSet();

                TestValues value = random.NextOf(values);
                Assert.IsTrue(values.Contains(value));
            }
        }

        [Test]
        [Parallelizable]
        public void NextLinkedList()
        {
            IRandom random = NewRandom();
            for (int i = 0; i < NormalIterations; ++i)
            {
                LinkedList<TestValues> values = Enum.GetValues(typeof(TestValues))
                    .OfType<TestValues>()
                    .Shuffled(random)
                    .Skip(3)
                    .ToLinkedList();

                TestValues value = random.NextOf(values);
                Assert.IsTrue(values.Contains(value));
            }
        }

        [Test]
        [Parallelizable]
        public void NextEnum()
        {
            IRandom random = NewRandom();
            HashSet<TestValues> seenEnums = new();
            for (int i = 0; i < NormalIterations; ++i)
            {
                TestValues value = random.NextEnum<TestValues>();
                _ = seenEnums.Add(value);
            }

            Assert.AreEqual(Enum.GetValues(typeof(TestValues)).Length, seenEnums.Count);
        }

        [Test]
        [Parallelizable]
        public void NextEnumExcept()
        {
            IRandom random = NewRandom();
            HashSet<TestValues> seenEnums = new();
            for (int i = 0; i < NormalIterations; ++i)
            {
                TestValues value = random.NextEnumExcept(TestValues.Value8, TestValues.Value9);
                _ = seenEnums.Add(value);
            }

            Assert.AreEqual(Enum.GetValues(typeof(TestValues)).Length - 2, seenEnums.Count);
            Assert.IsFalse(seenEnums.Contains(TestValues.Value8));
            Assert.IsFalse(seenEnums.Contains(TestValues.Value9));
        }

        [Test]
        [Parallelizable]
        public void NextNoiseMap()
        {
            IRandom random = NewRandom();
            int iteration = 0;
            foreach ((int width, int height) in EnumerateNoiseMapDimensions(random))
            {
                float[,] noise = new float[width, height];
                random.NextNoiseMap(noise);
                foreach (float value in noise)
                {
                    Assert.GreaterOrEqual(
                        value,
                        0f,
                        $"Noise value underflow at iteration {iteration}, size {width}x{height}."
                    );
                    Assert.LessOrEqual(
                        value,
                        1f,
                        $"Noise value overflow at iteration {iteration}, size {width}x{height}."
                    );
                }
                ++iteration;
            }
        }

        protected abstract IRandom NewRandom();

        protected virtual double GetDeviationFor(string caller)
        {
            return 0.0625;
        }

        protected int GetSampleLength(int? sampleLength = null)
        {
            return Math.Min(HistogramLength, sampleLength ?? HistogramLength);
        }

        private void TestAndVerify(
            Func<IRandom, int> sample,
            int? maxLength = null,
            [CallerMemberName] string caller = ""
        )
        {
            IRandom random = NewRandom();
            int[] samples = new int[HistogramLength];
            int sampleLength = samples.Length;
            for (int i = 0; i < SampleCount; ++i)
            {
                int index = sample(random);
                if (index < 0 || sampleLength < index)
                {
                    Assert.Fail("Index {0} out of range", index);
                }
                else
                {
                    ++samples[Math.Min(sampleLength - 1, index)];
                }
            }

            sampleLength = GetSampleLength(maxLength);
            double average = SampleCount * 1.0 / sampleLength;
            /*
                Use the looser relative or sigma-based tolerance so smaller sample counts remain statistically
                valid.
            */
            double deviationAllowed = Math.Max(
                average * GetDeviationFor(caller),
                DeviationSigmaFloor * Math.Sqrt(average)
            );
            List<int> zeroCountIndexes = new();
            List<int> outsideRange = new();
            for (int i = 0; i < sampleLength; ++i)
            {
                int count = samples[i];
                if (count == 0)
                {
                    zeroCountIndexes.Add(i);
                }

                if (deviationAllowed < Math.Abs(count - average))
                {
                    outsideRange.Add(i);
                }
            }

            Assert.AreEqual(
                0,
                zeroCountIndexes.Count,
                "No samples at {0} indices: [{1}]",
                zeroCountIndexes.Count,
                string.Join(",", zeroCountIndexes)
            );
            Assert.AreEqual(
                0,
                outsideRange.Count,
                "{0} indexes outside of dev {1:0.00}. Expected: {2:0.00}. Found: [{3}]",
                outsideRange.Count,
                deviationAllowed,
                average,
                string.Join(",", outsideRange.Select(index => samples[index]))
            );
        }
    }
}
