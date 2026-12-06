// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System.Collections.Generic;
    using System.Text;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.Rendering;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Serialization;

    /// <summary>
    /// A JSON field the payload omits takes the type's construction default, and a payload in the
    /// released field names decodes to the value it always did, in the Normal, Pretty and Fast
    /// profiles (#1457).
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class OmittedJsonFieldTests
    {
        private const string HashText = "0123456789abcdef0123456789abcdef";

        private static readonly string[] ProfileNames = { "Normal", "Pretty", "Fast" };

        private static T[] ReadEveryProfile<T>(string json)
        {
            return new[]
            {
                Serializer.JsonDeserialize<T>(json),
                Serializer.JsonDeserialize<T>(json, null, Serializer.CreatePrettyJsonOptions()),
                Serializer.JsonDeserializeFast<T>(Encoding.UTF8.GetBytes(json)),
            };
        }

        private static void AssertEveryProfileRefuses<T>(string json)
        {
            Assert.Throws<SerializationCorruptDataException>(
                () => Serializer.JsonDeserialize<T>(json),
                ProfileNames[0]
            );
            Assert.Throws<SerializationCorruptDataException>(
                () =>
                    Serializer.JsonDeserialize<T>(json, null, Serializer.CreatePrettyJsonOptions()),
                ProfileNames[1]
            );
            Assert.Throws<SerializationCorruptDataException>(
                () => Serializer.JsonDeserializeFast<T>(Encoding.UTF8.GetBytes(json)),
                ProfileNames[2]
            );
        }

        private static void AssertEveryProfileReads<T>(string json, T expected)
        {
            T[] restored = ReadEveryProfile<T>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Assert.That(restored[profile], Is.EqualTo(expected), ProfileNames[profile]);
            }
        }

        private static Matrix4x4 MatrixFrom(params (int index, float value)[] elements)
        {
            Matrix4x4 matrix = default;
            foreach ((int index, float value) in elements)
            {
                matrix[index / 4, index % 4] = value;
            }

            return matrix;
        }

        private static Matrix4x4 SequentialMatrix()
        {
            Matrix4x4 matrix = default;
            for (int row = 0; row < 4; ++row)
            {
                for (int column = 0; column < 4; ++column)
                {
                    matrix[row, column] = row * 4 + column + 1;
                }
            }

            return matrix;
        }

        private static SphericalHarmonicsL2 SequentialHarmonics()
        {
            SphericalHarmonicsL2 harmonics = default;
            int index = 0;
            for (int channel = 0; channel < 3; ++channel)
            {
                for (int coefficient = 0; coefficient < 9; ++coefficient)
                {
                    harmonics[channel, coefficient] = ++index;
                }
            }

            return harmonics;
        }

        private static string SequentialCoefficients(int count)
        {
            StringBuilder builder = new("{\"coefficients\":[");
            for (int index = 1; index <= count; ++index)
            {
                if (1 < index)
                {
                    builder.Append(',');
                }

                builder.Append(index);
            }

            return builder.Append("]}").ToString();
        }

        private static ImmutableBitSet BitsFrom(int capacity, params int[] indices)
        {
            BitSet bits = new(capacity);
            foreach (int index in indices)
            {
                Assert.IsTrue(bits.TrySet(index), $"index {index} fits capacity {capacity}");
            }

            return bits.ToImmutable();
        }

        /* The order Unity's setters ran in before #1457, so a full payload rebuilds exactly that. */
        private static RenderTextureDescriptor ReleasedDescriptor(
            bool sRGB,
            GraphicsFormat graphicsFormat
        )
        {
            return new RenderTextureDescriptor(256, 128)
            {
                msaaSamples = 2,
                volumeDepth = 1,
                mipCount = 3,
                sRGB = sRGB,
                useMipMap = true,
                autoGenerateMips = false,
                enableRandomWrite = true,
                bindMS = false,
                useDynamicScale = true,
                dimension = TextureDimension.Tex2D,
                shadowSamplingMode = ShadowSamplingMode.None,
                vrUsage = VRTextureUsage.None,
                memoryless = RenderTextureMemoryless.None,
                graphicsFormat = graphicsFormat,
#if UNITY_2020_1_OR_NEWER
                depthStencilFormat = GraphicsFormat.D24_UNorm_S8_UInt,
#endif
            };
        }

        private static string ReleasedDescriptorPayload(
            string sRGB,
            string dimension,
            string shadowSamplingMode,
            string vrUsage,
            string memoryless,
            string graphicsFormat,
            string depthStencilFormat
        )
        {
            return "{\"width\":256,\"height\":128,\"msaaSamples\":2,\"volumeDepth\":1,\"mipCount\":3,"
                + "\"sRGB\":"
                + sRGB
                + ",\"useMipMap\":true,\"autoGenerateMips\":false,"
                + "\"enableRandomWrite\":true,\"bindMS\":false,\"useDynamicScale\":true,"
                + "\"dimension\":"
                + dimension
                + ",\"shadowSamplingMode\":"
                + shadowSamplingMode
                + ",\"vrUsage\":"
                + vrUsage
                + ",\"memoryless\":"
                + memoryless
                + ",\"graphicsFormat\":"
                + graphicsFormat
#if UNITY_2020_1_OR_NEWER
                + ",\"depthStencilFormat\":"
                + depthStencilFormat
#endif
                + "}";
        }

        private static string Quoted(string name)
        {
            return "\"" + name + "\"";
        }

        private static void AssertSameDescriptor(
            RenderTextureDescriptor expected,
            RenderTextureDescriptor actual,
            string profile
        )
        {
            Assert.That(actual.width, Is.EqualTo(expected.width), profile + " width");
            Assert.That(actual.height, Is.EqualTo(expected.height), profile + " height");
            Assert.That(actual.msaaSamples, Is.EqualTo(expected.msaaSamples), profile + " msaa");
            Assert.That(actual.volumeDepth, Is.EqualTo(expected.volumeDepth), profile + " depth");
            Assert.That(actual.mipCount, Is.EqualTo(expected.mipCount), profile + " mipCount");
            Assert.That(actual.sRGB, Is.EqualTo(expected.sRGB), profile + " sRGB");
            Assert.That(actual.useMipMap, Is.EqualTo(expected.useMipMap), profile + " useMipMap");
            Assert.That(
                actual.autoGenerateMips,
                Is.EqualTo(expected.autoGenerateMips),
                profile + " autoGenerateMips"
            );
            Assert.That(
                actual.enableRandomWrite,
                Is.EqualTo(expected.enableRandomWrite),
                profile + " enableRandomWrite"
            );
            Assert.That(actual.bindMS, Is.EqualTo(expected.bindMS), profile + " bindMS");
            Assert.That(
                actual.useDynamicScale,
                Is.EqualTo(expected.useDynamicScale),
                profile + " useDynamicScale"
            );
            Assert.That(actual.dimension, Is.EqualTo(expected.dimension), profile + " dimension");
            Assert.That(
                actual.shadowSamplingMode,
                Is.EqualTo(expected.shadowSamplingMode),
                profile + " shadowSamplingMode"
            );
            Assert.That(actual.vrUsage, Is.EqualTo(expected.vrUsage), profile + " vrUsage");
            Assert.That(
                actual.memoryless,
                Is.EqualTo(expected.memoryless),
                profile + " memoryless"
            );
            Assert.That(
                actual.graphicsFormat,
                Is.EqualTo(expected.graphicsFormat),
                profile + " graphicsFormat"
            );
#if UNITY_2020_1_OR_NEWER
            Assert.That(
                actual.depthStencilFormat,
                Is.EqualTo(expected.depthStencilFormat),
                profile + " depthStencilFormat"
            );
#endif
            Assert.That(actual, Is.EqualTo(expected), profile + " every field");
        }

        private static IEnumerable<TestCaseData> MatrixPayloads()
        {
            yield return new TestCaseData("{}", default(Matrix4x4)).SetName("Matrix4x4.Empty");
            yield return new TestCaseData("{\"m23\":-7.5}", MatrixFrom((11, -7.5f))).SetName(
                "Matrix4x4.Partial.OneElement"
            );
            yield return new TestCaseData(
                "{\"m00\":1,\"m11\":2,\"m22\":3,\"m33\":4}",
                MatrixFrom((0, 1f), (5, 2f), (10, 3f), (15, 4f))
            ).SetName("Matrix4x4.Partial.Diagonal");
            yield return new TestCaseData("{\"m00\":1,\"m00\":9}", MatrixFrom((0, 9f))).SetName(
                "Matrix4x4.Partial.DuplicateLastWins"
            );
            yield return new TestCaseData(
                "{\"m00\":1,\"m01\":2,\"m02\":3,\"m03\":4,\"m10\":5,\"m11\":6,\"m12\":7,\"m13\":8,"
                    + "\"m20\":9,\"m21\":10,\"m22\":11,\"m23\":12,\"m30\":13,\"m31\":14,\"m32\":15,\"m33\":16}",
                SequentialMatrix()
            ).SetName("Matrix4x4.Full.ReleasedFieldNames");
        }

        private static IEnumerable<TestCaseData> MatrixMalformedPayloads()
        {
            yield return new TestCaseData("{\"m00\":\"one\"}").SetName(
                "Matrix4x4.Malformed.String"
            );
            yield return new TestCaseData("{\"m00\":true}").SetName("Matrix4x4.Malformed.Boolean");
            yield return new TestCaseData("{\"m00\":null}").SetName("Matrix4x4.Malformed.Null");
            yield return new TestCaseData("{\"m00\":{}}").SetName("Matrix4x4.Malformed.Object");
            yield return new TestCaseData("{\"m44\":1}").SetName(
                "Matrix4x4.Malformed.UnknownField"
            );
            yield return new TestCaseData("[]").SetName("Matrix4x4.Malformed.Array");
        }

        private static IEnumerable<TestCaseData> HashPayloads()
        {
            yield return new TestCaseData("{}", default(Hash128)).SetName("Hash128.Empty");
            yield return new TestCaseData(
                "{\"value\":\"" + HashText + "\"}",
                Hash128.Parse(HashText)
            ).SetName("Hash128.Full.ObjectShape");
            yield return new TestCaseData("\"" + HashText + "\"", Hash128.Parse(HashText)).SetName(
                "Hash128.Full.ReleasedStringShape"
            );
        }

        private static IEnumerable<TestCaseData> HashMalformedPayloads()
        {
            yield return new TestCaseData("{\"value\":5}").SetName("Hash128.Malformed.Number");
            yield return new TestCaseData("{\"value\":true}").SetName("Hash128.Malformed.Boolean");
            yield return new TestCaseData("{\"value\":null}").SetName("Hash128.Malformed.Null");
            yield return new TestCaseData("{\"value\":\"\"}").SetName(
                "Hash128.Malformed.EmptyString"
            );
            yield return new TestCaseData("{\"hash\":\"" + HashText + "\"}").SetName(
                "Hash128.Malformed.UnknownField"
            );
            yield return new TestCaseData("5").SetName("Hash128.Malformed.BareNumber");
        }

        private static IEnumerable<TestCaseData> HarmonicsPayloads()
        {
            yield return new TestCaseData("{}", default(SphericalHarmonicsL2)).SetName(
                "SphericalHarmonicsL2.Empty"
            );
            yield return new TestCaseData(
                SequentialCoefficients(27),
                SequentialHarmonics()
            ).SetName("SphericalHarmonicsL2.Full.ReleasedFieldNames");
        }

        private static IEnumerable<TestCaseData> HarmonicsMalformedPayloads()
        {
            yield return new TestCaseData(SequentialCoefficients(26)).SetName(
                "SphericalHarmonicsL2.Malformed.TooFewCoefficients"
            );
            yield return new TestCaseData(SequentialCoefficients(28)).SetName(
                "SphericalHarmonicsL2.Malformed.TooManyCoefficients"
            );
            yield return new TestCaseData("{\"coefficients\":[]}").SetName(
                "SphericalHarmonicsL2.Malformed.EmptyArray"
            );
            yield return new TestCaseData("{\"coefficients\":5}").SetName(
                "SphericalHarmonicsL2.Malformed.NotAnArray"
            );
            yield return new TestCaseData("{\"coefficients\":[\"one\"]}").SetName(
                "SphericalHarmonicsL2.Malformed.StringCoefficient"
            );
            yield return new TestCaseData("{\"bands\":[]}").SetName(
                "SphericalHarmonicsL2.Malformed.UnknownField"
            );
        }

        private static IEnumerable<TestCaseData> DescriptorPayloads()
        {
            yield return new TestCaseData("{}", new RenderTextureDescriptor(0, 0)).SetName(
                "RenderTextureDescriptor.Empty"
            );
            yield return new TestCaseData(
                "{\"width\":256,\"height\":128}",
                new RenderTextureDescriptor(256, 128)
            ).SetName("RenderTextureDescriptor.Partial.SizeOnly");
            yield return new TestCaseData(
                "{\"volumeDepth\":6}",
                new RenderTextureDescriptor(0, 0) { volumeDepth = 6 }
            ).SetName("RenderTextureDescriptor.Partial.VolumeDepthOnly");
            yield return new TestCaseData(
                "{\"width\":64,\"height\":32,\"msaaSamples\":4,\"useMipMap\":true,\"autoGenerateMips\":false}",
                new RenderTextureDescriptor(64, 32)
                {
                    msaaSamples = 4,
                    useMipMap = true,
                    autoGenerateMips = false,
                }
            ).SetName("RenderTextureDescriptor.Partial.SizeAndFlags");
            yield return new TestCaseData(
                ReleasedDescriptorPayload(
                    "false",
                    ((int)TextureDimension.Tex2D).ToString(),
                    ((int)ShadowSamplingMode.None).ToString(),
                    ((int)VRTextureUsage.None).ToString(),
                    ((int)RenderTextureMemoryless.None).ToString(),
                    ((int)GraphicsFormat.R16G16B16A16_SFloat).ToString(),
                    ((int)GraphicsFormat.D24_UNorm_S8_UInt).ToString()
                ),
                ReleasedDescriptor(false, GraphicsFormat.R16G16B16A16_SFloat)
            ).SetName("RenderTextureDescriptor.Full.ReleasedFastShape");
            yield return new TestCaseData(
                ReleasedDescriptorPayload(
                    "true",
                    ((int)TextureDimension.Tex2D).ToString(),
                    ((int)ShadowSamplingMode.None).ToString(),
                    ((int)VRTextureUsage.None).ToString(),
                    ((int)RenderTextureMemoryless.None).ToString(),
                    ((int)GraphicsFormat.R8G8B8A8_SRGB).ToString(),
                    ((int)GraphicsFormat.D24_UNorm_S8_UInt).ToString()
                ),
                ReleasedDescriptor(true, GraphicsFormat.R8G8B8A8_SRGB)
            ).SetName("RenderTextureDescriptor.Full.ReleasedSrgbShape");
        }

        private static IEnumerable<TestCaseData> DescriptorMalformedPayloads()
        {
            yield return new TestCaseData("{\"width\":\"wide\"}").SetName(
                "RenderTextureDescriptor.Malformed.StringWidth"
            );
            yield return new TestCaseData("{\"msaaSamples\":1.5}").SetName(
                "RenderTextureDescriptor.Malformed.FractionalSamples"
            );
            yield return new TestCaseData("{\"sRGB\":1}").SetName(
                "RenderTextureDescriptor.Malformed.NumericFlag"
            );
            yield return new TestCaseData("{\"useMipMap\":null}").SetName(
                "RenderTextureDescriptor.Malformed.NullFlag"
            );
            yield return new TestCaseData("{\"dimension\":\"NotADimension\"}").SetName(
                "RenderTextureDescriptor.Malformed.UnknownEnumName"
            );
            yield return new TestCaseData("{\"depthBufferBits\":24}").SetName(
                "RenderTextureDescriptor.Malformed.UnknownField"
            );
        }

        private static IEnumerable<TestCaseData> BitSetPayloads()
        {
            yield return new TestCaseData("{}", default(ImmutableBitSet)).SetName(
                "ImmutableBitSet.Empty"
            );
            yield return new TestCaseData(
                "{\"capacity\":0,\"setIndices\":[]}",
                default(ImmutableBitSet)
            ).SetName("ImmutableBitSet.Full.DefaultSetAsWritten");
            yield return new TestCaseData("{\"capacity\":10}", BitsFrom(10)).SetName(
                "ImmutableBitSet.Partial.CapacityOnly"
            );
            yield return new TestCaseData("{\"setIndices\":[1,5]}", BitsFrom(6, 1, 5)).SetName(
                "ImmutableBitSet.Partial.IndicesOnly"
            );
            yield return new TestCaseData(
                "{\"capacity\":70,\"setIndices\":[0,63,69]}",
                BitsFrom(70, 0, 63, 69)
            ).SetName("ImmutableBitSet.Full.ReleasedFieldNames");
            yield return new TestCaseData("{\"capacity\":3,\"capacity\":9}", BitsFrom(9)).SetName(
                "ImmutableBitSet.Partial.DuplicateLastWins"
            );
            yield return new TestCaseData(
                "{\"capacity\":0,\"setIndices\":[3]}",
                BitsFrom(4, 3)
            ).SetName("ImmutableBitSet.Partial.ZeroCapacityGrowsToIndices");
            yield return new TestCaseData(
                "{\"capacity\":0,\"setIndices\":[-1]}",
                default(ImmutableBitSet)
            ).SetName("ImmutableBitSet.Partial.NegativeIndexOnlyIsDefault");
        }

        private static IEnumerable<TestCaseData> BitSetMalformedPayloads()
        {
            yield return new TestCaseData("{\"capacity\":\"ten\"}").SetName(
                "ImmutableBitSet.Malformed.StringCapacity"
            );
            yield return new TestCaseData("{\"setIndices\":5}").SetName(
                "ImmutableBitSet.Malformed.IndicesNotAnArray"
            );
            yield return new TestCaseData("{\"setIndices\":[\"one\"]}").SetName(
                "ImmutableBitSet.Malformed.StringIndex"
            );
            yield return new TestCaseData("{\"bits\":[]}").SetName(
                "ImmutableBitSet.Malformed.UnknownField"
            );
            yield return new TestCaseData("{\"setIndices\":[2147483647]}").SetName(
                "ImmutableBitSet.Malformed.IndexBeyondRestorableCapacity"
            );
        }

        [TestCaseSource(nameof(MatrixPayloads))]
        public void Matrix4x4ReadsOmittedElementsAsZero(string json, Matrix4x4 expected)
        {
            AssertEveryProfileReads(json, expected);
        }

        [TestCaseSource(nameof(MatrixMalformedPayloads))]
        public void Matrix4x4RefusesMalformedPayload(string json)
        {
            AssertEveryProfileRefuses<Matrix4x4>(json);
        }

        [TestCaseSource(nameof(HashPayloads))]
        public void Hash128ReadsOmittedValueAsZero(string json, Hash128 expected)
        {
            AssertEveryProfileReads(json, expected);
        }

        [TestCaseSource(nameof(HashMalformedPayloads))]
        public void Hash128RefusesMalformedPayload(string json)
        {
            AssertEveryProfileRefuses<Hash128>(json);
        }

        [TestCaseSource(nameof(HarmonicsPayloads))]
        public void SphericalHarmonicsL2ReadsOmittedCoefficientsAsZero(
            string json,
            SphericalHarmonicsL2 expected
        )
        {
            AssertEveryProfileReads(json, expected);
        }

        [TestCaseSource(nameof(HarmonicsMalformedPayloads))]
        public void SphericalHarmonicsL2RefusesMalformedPayload(string json)
        {
            AssertEveryProfileRefuses<SphericalHarmonicsL2>(json);
        }

        [TestCaseSource(nameof(DescriptorPayloads))]
        public void RenderTextureDescriptorReadsOmittedFieldsAsConstructorValues(
            string json,
            RenderTextureDescriptor expected
        )
        {
            RenderTextureDescriptor[] restored = ReadEveryProfile<RenderTextureDescriptor>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                AssertSameDescriptor(expected, restored[profile], ProfileNames[profile]);
            }
        }

        [Test]
        public void RenderTextureDescriptorReadsReleasedNamedEnumShape()
        {
            string json = ReleasedDescriptorPayload(
                "false",
                Quoted(nameof(TextureDimension.Tex2D)),
                Quoted(nameof(ShadowSamplingMode.None)),
                Quoted(nameof(VRTextureUsage.None)),
                Quoted(nameof(RenderTextureMemoryless.None)),
                Quoted(nameof(GraphicsFormat.R16G16B16A16_SFloat)),
                Quoted(nameof(GraphicsFormat.D24_UNorm_S8_UInt))
            );
            RenderTextureDescriptor expected = ReleasedDescriptor(
                false,
                GraphicsFormat.R16G16B16A16_SFloat
            );
            AssertSameDescriptor(
                expected,
                Serializer.JsonDeserialize<RenderTextureDescriptor>(json),
                ProfileNames[0]
            );
            AssertSameDescriptor(
                expected,
                Serializer.JsonDeserialize<RenderTextureDescriptor>(
                    json,
                    null,
                    Serializer.CreatePrettyJsonOptions()
                ),
                ProfileNames[1]
            );
        }

        /*
         * Wire order would apply sRGB last and turn R8G8B8A8_UNorm into its sRGB variant; the
         * released order applies sRGB first, so the stated graphicsFormat survives.
         */
        [Test]
        public void RenderTextureDescriptorAppliesFieldsInReleasedOrderNotWireOrder()
        {
            string json =
                "{\"graphicsFormat\":"
                + ((int)GraphicsFormat.R8G8B8A8_UNorm).ToString()
                + ",\"sRGB\":true}";
            RenderTextureDescriptor expected = new RenderTextureDescriptor(0, 0)
            {
                sRGB = true,
                graphicsFormat = GraphicsFormat.R8G8B8A8_UNorm,
            };
            RenderTextureDescriptor[] restored = ReadEveryProfile<RenderTextureDescriptor>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Assert.That(
                    restored[profile].graphicsFormat,
                    Is.EqualTo(GraphicsFormat.R8G8B8A8_UNorm),
                    ProfileNames[profile]
                );
                AssertSameDescriptor(expected, restored[profile], ProfileNames[profile]);
            }
        }

        [TestCaseSource(nameof(DescriptorMalformedPayloads))]
        public void RenderTextureDescriptorRefusesMalformedPayload(string json)
        {
            AssertEveryProfileRefuses<RenderTextureDescriptor>(json);
        }

        [TestCaseSource(nameof(BitSetPayloads))]
        public void ImmutableBitSetReadsOmittedFieldsAsDefault(
            string json,
            ImmutableBitSet expected
        )
        {
            ImmutableBitSet[] restored = ReadEveryProfile<ImmutableBitSet>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Assert.That(
                    restored[profile].Capacity,
                    Is.EqualTo(expected.Capacity),
                    ProfileNames[profile] + " capacity"
                );
                Assert.That(
                    restored[profile].CountSetBits(),
                    Is.EqualTo(expected.CountSetBits()),
                    ProfileNames[profile] + " set bits"
                );
                Assert.That(restored[profile], Is.EqualTo(expected), ProfileNames[profile]);
            }
        }

        [TestCaseSource(nameof(BitSetMalformedPayloads))]
        public void ImmutableBitSetRefusesMalformedPayload(string json)
        {
            AssertEveryProfileRefuses<ImmutableBitSet>(json);
        }

        [Test]
        public void ImmutableBitSetCapsAStatedCapacityAtTheRestorableMaximum()
        {
            ImmutableBitSet[] restored = ReadEveryProfile<ImmutableBitSet>(
                "{\"capacity\":2147483647}"
            );
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Assert.That(
                    restored[profile].Capacity,
                    Is.EqualTo(SerializationCapacityLimits.MaximumRestoredCapacity),
                    ProfileNames[profile]
                );
                Assert.That(restored[profile].CountSetBits(), Is.Zero, ProfileNames[profile]);
            }
        }

        [Test]
        public void DefaultImmutableBitSetRoundTripsInEveryProfile()
        {
            ImmutableBitSet[] restored =
            {
                Serializer.JsonDeserialize<ImmutableBitSet>(
                    Serializer.JsonStringify(default(ImmutableBitSet))
                ),
                Serializer.JsonDeserialize<ImmutableBitSet>(
                    Serializer.JsonStringify(default(ImmutableBitSet), pretty: true),
                    null,
                    Serializer.CreatePrettyJsonOptions()
                ),
                Serializer.JsonDeserializeFast<ImmutableBitSet>(
                    Serializer.JsonSerializeFast(default(ImmutableBitSet))
                ),
            };
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Assert.That(
                    restored[profile],
                    Is.EqualTo(default(ImmutableBitSet)),
                    ProfileNames[profile]
                );
            }
        }
    }
}
