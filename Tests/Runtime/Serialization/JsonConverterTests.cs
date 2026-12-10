// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Text;
    using System.Text.Json;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.SceneManagement;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class JsonConverterTests : CommonTestBase
    {
        private static readonly string[] JsonProfileNames = { "Normal", "Pretty", "Fast" };

        private static void AssertNamedVectorRoundTrip<T>(T value, string literal)
        {
            string normal = Serializer.JsonStringify(value);
            string pretty = Serializer.JsonStringify(value, pretty: true);
            Assert.That(normal, Does.Contain(literal));
            Assert.That(pretty, Does.Contain(literal));
            Assert.That(Serializer.JsonDeserialize<T>(normal), Is.EqualTo(value));
            Assert.That(Serializer.JsonDeserialize<T>(pretty), Is.EqualTo(value));
            Assert.Throws<ArgumentException>(() => Serializer.JsonSerializeFast(value));
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserializeFast<T>(Encoding.UTF8.GetBytes(normal))
            );
        }

        private static T[] ReadEveryJsonProfile<T>(string json)
        {
            return new[]
            {
                Serializer.JsonDeserialize<T>(json),
                Serializer.JsonDeserialize<T>(json, null, Serializer.CreatePrettyJsonOptions()),
                Serializer.JsonDeserializeFast<T>(Encoding.UTF8.GetBytes(json)),
            };
        }

        private static T[] RoundTripEveryJsonProfile<T>(T value)
        {
            string normal = Serializer.JsonStringify(value);
            string pretty = Serializer.JsonStringify(value, pretty: true);
            byte[] fast = Serializer.JsonSerializeFast(value);
            return new[]
            {
                Serializer.JsonDeserialize<T>(normal),
                Serializer.JsonDeserialize<T>(pretty),
                Serializer.JsonDeserializeFast<T>(fast),
            };
        }

#if UNITY_2022_2_OR_NEWER
        private static Gradient CreatePerceptualGradient(ColorSpace colorSpace)
        {
            Gradient gradient = new()
            {
                mode = GradientMode.PerceptualBlend,
                colorSpace = colorSpace,
            };
            GradientColorKey[] colorKeys = { new(Color.black, 0f), new(Color.white, 1f) };
            GradientAlphaKey[] alphaKeys = { new(0.25f, 0f), new(0.75f, 1f) };
            gradient.SetKeys(colorKeys, alphaKeys);
            return gradient;
        }

        private static void AssertPerceptualGradientMatches(Gradient original, Gradient restored)
        {
            Assert.That(restored.mode, Is.EqualTo(original.mode));
            Assert.That(restored.colorSpace, Is.EqualTo(original.colorSpace));
            Assert.That(restored.Evaluate(0.25f), Is.EqualTo(original.Evaluate(0.25f)));
            Assert.That(restored.Evaluate(0.5f), Is.EqualTo(original.Evaluate(0.5f)));
            Assert.That(restored.Evaluate(0.75f), Is.EqualTo(original.Evaluate(0.75f)));
        }
#endif

        [TestCase(true, TestName = "VectorJson.PositiveInfinity.PreservesSentinels")]
        [TestCase(false, TestName = "VectorJson.NegativeInfinity.PreservesSentinels")]
        public void VectorJsonPreservesUnityInfinityConstants(bool positive)
        {
            string literal = positive ? "\"Infinity\"" : "\"-Infinity\"";
            AssertNamedVectorRoundTrip(
                positive ? Vector2.positiveInfinity : Vector2.negativeInfinity,
                literal
            );
            AssertNamedVectorRoundTrip(
                positive ? Vector3.positiveInfinity : Vector3.negativeInfinity,
                literal
            );
            AssertNamedVectorRoundTrip(
                positive ? Vector4.positiveInfinity : Vector4.negativeInfinity,
                literal
            );
        }

        [Test]
        public void VectorJsonKeepsFiniteComponentsNumeric()
        {
            Vector4 value = new(float.PositiveInfinity, -2.25f, float.NegativeInfinity, 4f);
            const string json = "{\"x\":\"Infinity\",\"y\":-2.25,\"z\":\"-Infinity\",\"w\":4}";
            Assert.That(Serializer.JsonStringify(value), Is.EqualTo(json));
            Assert.That(Serializer.JsonDeserialize<Vector4>(json), Is.EqualTo(value));

            Vector2 finite = new(1.5f, -2.25f);
            const string finiteJson = "{\"x\":1.5,\"y\":-2.25}";
            byte[] fast = Serializer.JsonSerializeFast(finite);
            Assert.That(Encoding.UTF8.GetString(fast), Is.EqualTo(finiteJson));
            Assert.That(Serializer.JsonDeserializeFast<Vector2>(fast), Is.EqualTo(finite));
            Assert.That(Serializer.JsonDeserialize<Vector2>(finiteJson), Is.EqualTo(finite));
        }

        [TestCase("\"NaN\"", TestName = "VectorJson.NaN.RejectsComponent")]
        [TestCase("\"infinity\"", TestName = "VectorJson.WrongCase.RejectsComponent")]
        [TestCase("\"1\"", TestName = "VectorJson.QuotedNumber.RejectsComponent")]
        [TestCase("1e40", TestName = "VectorJson.Overflow.RejectsComponent")]
        public void VectorJsonRefusesUnsupportedComponents(string token)
        {
            string payload = $"{{\"x\":{token},\"y\":0}}";
            Assert.That(Serializer.TryJsonDeserialize<Vector2>(payload, out _), Is.False);
        }

        [Test]
        public void VectorJsonRefusesNaNOnWrite()
        {
            Assert.Throws<ArgumentException>(() =>
                Serializer.JsonStringify(new Vector3(1f, float.NaN, 2f))
            );
        }

        [Test]
        public void VectorJsonPreservesFiniteBitPatterns()
        {
            float[] components =
            {
                0f,
                1f,
                -1f,
                float.Epsilon,
                -float.Epsilon,
                BitConverter.Int32BitsToSingle(0x00000001),
                BitConverter.Int32BitsToSingle(0x007FFFFF),
                float.MaxValue,
                float.MinValue,
                3.14159f,
                1e-30f,
            };
            for (int index = 0; index < components.Length; ++index)
            {
                float component = components[index];
                Vector3 value = new(component, component, component);
                Vector3 restored = Serializer.JsonDeserialize<Vector3>(
                    Serializer.JsonStringify(value)
                );
                Assert.AreEqual(
                    BitConverter.SingleToInt32Bits(component),
                    BitConverter.SingleToInt32Bits(restored.x),
                    $"component index {index} x must round-trip bit-exact."
                );
                Assert.AreEqual(
                    BitConverter.SingleToInt32Bits(component),
                    BitConverter.SingleToInt32Bits(restored.y),
                    $"component index {index} y must round-trip bit-exact."
                );
                Assert.AreEqual(
                    BitConverter.SingleToInt32Bits(component),
                    BitConverter.SingleToInt32Bits(restored.z),
                    $"component index {index} z must round-trip bit-exact."
                );

                Vector3 fastRestored = Serializer.JsonDeserializeFast<Vector3>(
                    Serializer.JsonSerializeFast(value)
                );
                Assert.AreEqual(
                    BitConverter.SingleToInt32Bits(component),
                    BitConverter.SingleToInt32Bits(fastRestored.x),
                    $"component index {index} x must round-trip bit-exact through the fast profile."
                );
            }

            Vector3 zeroRestored = Serializer.JsonDeserialize<Vector3>(
                Serializer.JsonStringify(new Vector3(-0f, -0f, -0f))
            );
            Assert.AreEqual(0f, zeroRestored.x);
        }

        [TestCase(true, TestName = "RectJson.PositiveWidth.PreservesContainment")]
        [TestCase(false, TestName = "RectJson.NegativeHeight.PreservesContainment")]
        public void RectJsonPreservesUnboundedContainment(bool positive)
        {
            Rect value = positive
                ? new Rect(1f, 2f, float.PositiveInfinity, 4f)
                : new Rect(1f, 2f, 4f, float.NegativeInfinity);
            Vector3 point = positive ? new Vector3(1000000f, 3f) : new Vector3(2f, -1000000f);
            string expected = positive
                ? "{\"x\":1,\"y\":2,\"width\":\"Infinity\",\"height\":4}"
                : "{\"x\":1,\"y\":2,\"width\":4,\"height\":\"-Infinity\"}";
            Assert.That(value.Contains(point, allowInverse: true), Is.True);
            string normal = Serializer.JsonStringify(value);
            Assert.That(normal, Is.EqualTo(expected));
            Rect restored = Serializer.JsonDeserialize<Rect>(normal);
            Assert.That(restored, Is.EqualTo(value));
            Assert.That(restored.Contains(point, allowInverse: true), Is.True);
            Assert.That(
                Serializer.JsonDeserialize<Rect>(Serializer.JsonStringify(value, pretty: true)),
                Is.EqualTo(value)
            );
            Assert.Throws<ArgumentException>(() => Serializer.JsonSerializeFast(value));
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserializeFast<Rect>(Encoding.UTF8.GetBytes(normal))
            );
        }

        [Test]
        public void RectJsonKeepsZeroDimensionsNumeric()
        {
            Rect value = new(1f, 2f, 0f, 0f);
            const string json = "{\"x\":1,\"y\":2,\"width\":0,\"height\":0}";
            Assert.That(Serializer.JsonStringify(value), Is.EqualTo(json));
            Assert.That(Serializer.JsonDeserialize<Rect>(json), Is.EqualTo(value));
            byte[] fast = Serializer.JsonSerializeFast(value);
            Assert.That(Encoding.UTF8.GetString(fast), Is.EqualTo(json));
            Assert.That(Serializer.JsonDeserializeFast<Rect>(fast), Is.EqualTo(value));
        }

        [TestCase("x", "Infinity", TestName = "RectJson.InfiniteOrigin.RejectsValue")]
        [TestCase("width", "NaN", TestName = "RectJson.NaN.RejectsDimension")]
        public void RectJsonRefusesUnsupportedFields(string field, string literal)
        {
            string payload = $"{{\"{field}\":\"{literal}\"}}";
            Assert.That(Serializer.TryJsonDeserialize<Rect>(payload, out _), Is.False);
        }

        [Test]
        public void RectJsonRefusesInfiniteOriginAndNaNDimensionOnWrite()
        {
            Assert.Throws<ArgumentException>(() =>
                Serializer.JsonStringify(new Rect(float.PositiveInfinity, 2f, 3f, 4f))
            );
            Assert.Throws<ArgumentException>(() =>
                Serializer.JsonStringify(new Rect(1f, 2f, float.NaN, 4f))
            );
        }

        [Test]
        public void BoundsJsonPreservesUnboundedContainment()
        {
            Bounds value = new(
                new Vector3(1f, 2f, 3f),
                new Vector3(float.PositiveInfinity, 4f, 6f)
            );
            Vector3 point = new(1000000f, 3f, 4f);
            Assert.That(value.Contains(point), Is.True);
            string json = Serializer.JsonStringify(value);
            Assert.That(json, Does.Contain("\"size\":{\"x\":\"Infinity\",\"y\":4,\"z\":6}"));
            Bounds restored = Serializer.JsonDeserialize<Bounds>(json);
            Assert.That(restored, Is.EqualTo(value));
            Assert.That(restored.Contains(point), Is.True);
            Assert.Throws<ArgumentException>(() => Serializer.JsonSerializeFast(value));
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserializeFast<Bounds>(Encoding.UTF8.GetBytes(json))
            );
            const string incompleteSize = "{\"size\":{\"x\":\"Infinity\",\"y\":4}}";
            Assert.That(Serializer.TryJsonDeserialize<Bounds>(incompleteSize, out _), Is.False);
        }

        [TestCase(0, 2e38f, TestName = "BoundsJson.OverflowingX.RejectsSize")]
        [TestCase(1, -2e38f, TestName = "BoundsJson.OverflowingY.RejectsSize")]
        [TestCase(2, 2e38f, TestName = "BoundsJson.OverflowingZ.RejectsSize")]
        public void BoundsJsonRefusesOverflowedSizeAlongsideGenuineInfinity(int axis, float extent)
        {
            Vector3 extents = Vector3.positiveInfinity;
            extents[axis] = extent;
            Bounds value = new(Vector3.zero, Vector3.one) { extents = extents };

            Assert.That(float.IsInfinity(value.extents[axis]), Is.False);
            Assert.That(float.IsInfinity(value.size[axis]), Is.True);
            Assert.Throws<ArgumentException>(() => Serializer.JsonStringify(value));
        }

        [Test]
        public void QuaternionConverterSerializeAndDeserializeSuccess()
        {
            Quaternion original = new(0.1f, 0.2f, 0.3f, 0.9f);
            string json = Serializer.JsonStringify(original);
            Quaternion deserialized = Serializer.JsonDeserialize<Quaternion>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
            Assert.AreEqual(original.z, deserialized.z);
            Assert.AreEqual(original.w, deserialized.w);
        }

        [Test]
        public void QuaternionConverterOmittedWUsesUnityDefault()
        {
            string json = "{\"x\":0.0,\"y\":0.0,\"z\":0.0}";
            Quaternion deserialized = Serializer.JsonDeserialize<Quaternion>(json);

            Assert.AreEqual(0f, deserialized.x);
            Assert.AreEqual(0f, deserialized.y);
            Assert.AreEqual(0f, deserialized.z);
            Assert.AreEqual(0f, deserialized.w);
        }

        [Test]
        public void QuaternionConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Quaternion>(invalidJson)
            );
        }

        [Test]
        public void QuaternionConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"x\":0,\"y\":0,\"z\":0,\"w\":1,\"extra\":0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Quaternion>(invalidJson)
            );
        }

        [Test]
        public void QuaternionConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"x\":0.0,\"y\":0.0";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Quaternion>(incompleteJson)
            );
        }

        [Test]
        public void Color32ConverterSerializeAndDeserializeSuccess()
        {
            Color32 original = new(10, 20, 30, 40);
            string json = Serializer.JsonStringify(original);
            Color32 deserialized = Serializer.JsonDeserialize<Color32>(json);

            Assert.AreEqual(original.r, deserialized.r);
            Assert.AreEqual(original.g, deserialized.g);
            Assert.AreEqual(original.b, deserialized.b);
            Assert.AreEqual(original.a, deserialized.a);
        }

        [Test]
        public void Color32ConverterBoundaryValuesSuccess()
        {
            Color32 original = new(0, 255, 0, 255);
            string json = Serializer.JsonStringify(original);
            Color32 deserialized = Serializer.JsonDeserialize<Color32>(json);

            Assert.AreEqual(0, deserialized.r);
            Assert.AreEqual(255, deserialized.g);
            Assert.AreEqual(0, deserialized.b);
            Assert.AreEqual(255, deserialized.a);
        }

        [Test]
        public void Color32ConverterOmittedAlphaUsesUnityDefault()
        {
            string json = "{\"r\":128,\"g\":64,\"b\":32}";
            Color32 deserialized = Serializer.JsonDeserialize<Color32>(json);

            Assert.AreEqual(128, deserialized.r);
            Assert.AreEqual(64, deserialized.g);
            Assert.AreEqual(32, deserialized.b);
            Assert.AreEqual(0, deserialized.a);
        }

        [Test]
        public void Color32ConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Color32>(invalidJson)
            );
        }

        [Test]
        public void Color32ConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"r\":1,\"g\":2,\"b\":3,\"a\":4,\"x\":5}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Color32>(invalidJson)
            );
        }

        [Test]
        public void Color32ConverterChannelOutOfRangeThrowsException()
        {
            string invalidJson = "{\"r\":-1,\"g\":0,\"b\":0,\"a\":0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Color32>(invalidJson)
            );
        }

        [Test]
        public void Color32ConverterChannelAboveRangeThrowsException()
        {
            string invalidJson = "{\"r\":256,\"g\":0,\"b\":0,\"a\":0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Color32>(invalidJson)
            );
        }

        [Test]
        public void Vector2IntConverterSerializeAndDeserializeSuccess()
        {
            Vector2Int original = new(5, -7);
            string json = Serializer.JsonStringify(original);
            Vector2Int deserialized = Serializer.JsonDeserialize<Vector2Int>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
        }

        [Test]
        public void Vector2IntConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector2Int>(invalidJson)
            );
        }

        [Test]
        public void Vector2IntConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"x\":1,\"y\":2,\"z\":3}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector2Int>(invalidJson)
            );
        }

        [Test]
        public void Vector2IntConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"x\":1";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector2Int>(incompleteJson)
            );
        }

        [Test]
        public void Vector3IntConverterSerializeAndDeserializeSuccess()
        {
            Vector3Int original = new(1, -2, 3);
            string json = Serializer.JsonStringify(original);
            Vector3Int deserialized = Serializer.JsonDeserialize<Vector3Int>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
            Assert.AreEqual(original.z, deserialized.z);
        }

        [Test]
        public void Vector3IntConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector3Int>(invalidJson)
            );
        }

        [Test]
        public void Vector3IntConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"x\":1,\"y\":2,\"z\":3,\"w\":4}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector3Int>(invalidJson)
            );
        }

        [Test]
        public void Vector3IntConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"x\":1,\"y\":2";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector3Int>(incompleteJson)
            );
        }

        [Test]
        public void RectConverterSerializeAndDeserializeSuccess()
        {
            Rect original = new(1.5f, 2.5f, 10.0f, 20.0f);
            string json = Serializer.JsonStringify(original);
            Rect deserialized = Serializer.JsonDeserialize<Rect>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
            Assert.AreEqual(original.width, deserialized.width);
            Assert.AreEqual(original.height, deserialized.height);
        }

        [Test]
        public void RectConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Rect>(invalidJson)
            );
        }

        [Test]
        public void RectConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"x\":0,\"y\":0,\"width\":1,\"height\":1,\"extra\":0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Rect>(invalidJson)
            );
        }

        [Test]
        public void RectConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"x\":0,\"y\":0";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Rect>(incompleteJson)
            );
        }

        [Test]
        public void RectConverterDefaultsWhenMissingWidthHeight()
        {
            string json = "{\"x\":1.0,\"y\":2.0}";
            Rect deserialized = Serializer.JsonDeserialize<Rect>(json);
            Assert.AreEqual(1.0f, deserialized.x);
            Assert.AreEqual(2.0f, deserialized.y);
            Assert.AreEqual(0.0f, deserialized.width);
            Assert.AreEqual(0.0f, deserialized.height);
        }

        [Test]
        public void RectIntConverterSerializeAndDeserializeSuccess()
        {
            RectInt original = new(1, 2, 3, 4);
            string json = Serializer.JsonStringify(original);
            RectInt deserialized = Serializer.JsonDeserialize<RectInt>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
            Assert.AreEqual(original.width, deserialized.width);
            Assert.AreEqual(original.height, deserialized.height);
        }

        [Test]
        public void RectIntConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<RectInt>(invalidJson)
            );
        }

        [Test]
        public void RectIntConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"x\":0,\"y\":0,\"width\":1,\"height\":1,\"extra\":0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<RectInt>(invalidJson)
            );
        }

        [Test]
        public void RectIntConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"x\":0,\"y\":0";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<RectInt>(incompleteJson)
            );
        }

        [Test]
        public void BoundsConverterSerializeAndDeserializeSuccess()
        {
            Bounds original = new(new Vector3(1, 2, 3), new Vector3(4, 5, 6));
            string json = Serializer.JsonStringify(original);
            Bounds deserialized = Serializer.JsonDeserialize<Bounds>(json);

            Assert.AreEqual(original.center, deserialized.center);
            Assert.AreEqual(original.size, deserialized.size);
        }

        [Test]
        public void BoundsConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Bounds>(invalidJson)
            );
        }

        [Test]
        public void BoundsConverterUnknownPropertyThrowsException()
        {
            string invalidJson =
                "{\"center\":{\"x\":0,\"y\":0,\"z\":0},\"size\":{\"x\":1,\"y\":1,\"z\":1},\"extra\":1}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Bounds>(invalidJson)
            );
        }

        [Test]
        public void BoundsConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"center\":{\"x\":0}}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Bounds>(incompleteJson)
            );
        }

        [Test]
        public void BoundsConverterDefaultsWhenMissingSize()
        {
            string json = "{\"center\":{\"x\":1,\"y\":2,\"z\":3}}";
            Bounds deserialized = Serializer.JsonDeserialize<Bounds>(json);
            Assert.AreEqual(new Vector3(1, 2, 3), deserialized.center);
            Assert.AreEqual(Vector3.zero, deserialized.size);
        }

        [Test]
        public void BoundsIntConverterSerializeAndDeserializeSuccess()
        {
            BoundsInt original = new(new Vector3Int(1, 2, 3), new Vector3Int(4, 5, 6));
            string json = Serializer.JsonStringify(original);
            BoundsInt deserialized = Serializer.JsonDeserialize<BoundsInt>(json);

            Assert.AreEqual(original.position, deserialized.position);
            Assert.AreEqual(original.size, deserialized.size);
        }

        [Test]
        public void BoundsIntConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<BoundsInt>(invalidJson)
            );
        }

        [Test]
        public void BoundsIntConverterUnknownPropertyThrowsException()
        {
            string invalidJson =
                "{\"position\":{\"x\":0,\"y\":0,\"z\":0},\"size\":{\"x\":1,\"y\":1,\"z\":1},\"extra\":1}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<BoundsInt>(invalidJson)
            );
        }

        [Test]
        public void BoundsIntConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"position\":{\"x\":0}}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<BoundsInt>(incompleteJson)
            );
        }

        [Test]
        public void BoundsIntConverterDefaultsWhenMissingSize()
        {
            string json = "{\"position\":{\"x\":1,\"y\":2,\"z\":3}}";
            BoundsInt deserialized = Serializer.JsonDeserialize<BoundsInt>(json);
            Assert.AreEqual(new Vector3Int(1, 2, 3), deserialized.position);
            Assert.AreEqual(Vector3Int.zero, deserialized.size);
        }

        [Test]
        public void Vector2ConverterSerializeAndDeserializeSuccess()
        {
            Vector2 original = new(1.5f, 2.5f);
            string json = Serializer.JsonStringify(original);
            Vector2 deserialized = Serializer.JsonDeserialize<Vector2>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
        }

        [Test]
        public void Vector2ConverterZeroVectorSuccess()
        {
            Vector2 original = Vector2.zero;
            string json = Serializer.JsonStringify(original);
            Vector2 deserialized = Serializer.JsonDeserialize<Vector2>(json);

            Assert.AreEqual(original, deserialized);
        }

        [Test]
        public void Vector2ConverterNegativeValuesSuccess()
        {
            Vector2 original = new(-10.5f, -20.3f);
            string json = Serializer.JsonStringify(original);
            Vector2 deserialized = Serializer.JsonDeserialize<Vector2>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
        }

        [Test]
        public void Vector2ConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector2>(invalidJson)
            );
        }

        [Test]
        public void Vector2ConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"x\":1.0,\"y\":2.0,\"z\":3.0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector2>(invalidJson)
            );
        }

        [Test]
        public void Vector2ConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"x\":1.0";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector2>(incompleteJson)
            );
        }

        [Test]
        public void Vector3ConverterSerializeAndDeserializeSuccess()
        {
            Vector3 original = new(1.5f, 2.5f, 3.5f);
            string json = Serializer.JsonStringify(original);
            Vector3 deserialized = Serializer.JsonDeserialize<Vector3>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
            Assert.AreEqual(original.z, deserialized.z);
        }

        [Test]
        public void Vector3ConverterZeroVectorSuccess()
        {
            Vector3 original = Vector3.zero;
            string json = Serializer.JsonStringify(original);
            Vector3 deserialized = Serializer.JsonDeserialize<Vector3>(json);

            Assert.AreEqual(original, deserialized);
        }

        [Test]
        public void Vector3ConverterNegativeValuesSuccess()
        {
            Vector3 original = new(-10.5f, -20.3f, -30.7f);
            string json = Serializer.JsonStringify(original);
            Vector3 deserialized = Serializer.JsonDeserialize<Vector3>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
            Assert.AreEqual(original.z, deserialized.z);
        }

        [Test]
        public void Vector3ConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector3>(invalidJson)
            );
        }

        [Test]
        public void Vector3ConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"x\":1.0,\"y\":2.0,\"z\":3.0,\"w\":4.0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector3>(invalidJson)
            );
        }

        [Test]
        public void Vector3ConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"x\":1.0,\"y\":2.0";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector3>(incompleteJson)
            );
        }

        [Test]
        public void Vector4ConverterSerializeAndDeserializeSuccess()
        {
            Vector4 original = new(1.5f, 2.5f, 3.5f, 4.5f);
            string json = Serializer.JsonStringify(original);
            Vector4 deserialized = Serializer.JsonDeserialize<Vector4>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
            Assert.AreEqual(original.z, deserialized.z);
            Assert.AreEqual(original.w, deserialized.w);
        }

        [Test]
        public void Vector4ConverterZeroVectorSuccess()
        {
            Vector4 original = Vector4.zero;
            string json = Serializer.JsonStringify(original);
            Vector4 deserialized = Serializer.JsonDeserialize<Vector4>(json);

            Assert.AreEqual(original, deserialized);
        }

        [Test]
        public void Vector4ConverterNegativeValuesSuccess()
        {
            Vector4 original = new(-10.5f, -20.3f, -30.7f, -40.1f);
            string json = Serializer.JsonStringify(original);
            Vector4 deserialized = Serializer.JsonDeserialize<Vector4>(json);

            Assert.AreEqual(original.x, deserialized.x);
            Assert.AreEqual(original.y, deserialized.y);
            Assert.AreEqual(original.z, deserialized.z);
            Assert.AreEqual(original.w, deserialized.w);
        }

        [Test]
        public void Vector4ConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector4>(invalidJson)
            );
        }

        [Test]
        public void Vector4ConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"x\":1.0,\"y\":2.0,\"z\":3.0,\"w\":4.0,\"extra\":5.0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector4>(invalidJson)
            );
        }

        [Test]
        public void Vector4ConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"x\":1.0,\"y\":2.0,\"z\":3.0";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Vector4>(incompleteJson)
            );
        }

        [Test]
        public void ColorConverterSerializeAndDeserializeSuccess()
        {
            Color original = new(0.1f, 0.2f, 0.3f, 0.4f);
            string json = Serializer.JsonStringify(original);
            Color deserialized = Serializer.JsonDeserialize<Color>(json);

            Assert.AreEqual(original.r, deserialized.r);
            Assert.AreEqual(original.g, deserialized.g);
            Assert.AreEqual(original.b, deserialized.b);
            Assert.AreEqual(original.a, deserialized.a);
        }

        [Test]
        public void ColorConverterBlackColorSuccess()
        {
            Color original = Color.black;
            string json = Serializer.JsonStringify(original);
            Color deserialized = Serializer.JsonDeserialize<Color>(json);

            Assert.AreEqual(original.r, deserialized.r);
            Assert.AreEqual(original.g, deserialized.g);
            Assert.AreEqual(original.b, deserialized.b);
            Assert.AreEqual(original.a, deserialized.a);
        }

        [Test]
        public void ColorConverterWhiteColorSuccess()
        {
            Color original = Color.white;
            string json = Serializer.JsonStringify(original);
            Color deserialized = Serializer.JsonDeserialize<Color>(json);

            Assert.AreEqual(original.r, deserialized.r);
            Assert.AreEqual(original.g, deserialized.g);
            Assert.AreEqual(original.b, deserialized.b);
            Assert.AreEqual(original.a, deserialized.a);
        }

        [Test]
        public void ColorConverterDefaultAlphaValueSuccess()
        {
            Color original = new(0.5f, 0.6f, 0.7f);
            string json = Serializer.JsonStringify(original);
            Color deserialized = Serializer.JsonDeserialize<Color>(json);

            Assert.AreEqual(original.r, deserialized.r);
            Assert.AreEqual(original.g, deserialized.g);
            Assert.AreEqual(original.b, deserialized.b);
            Assert.AreEqual(original.a, deserialized.a);
        }

        [Test]
        public void ColorConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Color>(invalidJson)
            );
        }

        [Test]
        public void ColorConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"r\":0.5,\"g\":0.5,\"b\":0.5,\"a\":1.0,\"extra\":0.0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Color>(invalidJson)
            );
        }

        [Test]
        public void ColorConverterIncompleteJsonThrowsException()
        {
            string incompleteJson = "{\"r\":0.5,\"g\":0.5";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Color>(incompleteJson)
            );
        }

        [Test]
        public void Matrix4X4ConverterSerializeAndDeserializeSuccess()
        {
            Matrix4x4 original = Matrix4x4.identity;
            string json = Serializer.JsonStringify(original);
            Matrix4x4 deserialized = Serializer.JsonDeserialize<Matrix4x4>(json);

            Assert.AreEqual(original, deserialized);
        }

        [Test]
        public void Matrix4X4ConverterCustomMatrixSuccess()
        {
            Matrix4x4 original = new();
            for (int row = 0; row < 4; ++row)
            {
                for (int col = 0; col < 4; ++col)
                {
                    original[row, col] = row * 4 + col;
                }
            }

            string json = Serializer.JsonStringify(original);
            Matrix4x4 deserialized = Serializer.JsonDeserialize<Matrix4x4>(json);

            for (int row = 0; row < 4; ++row)
            {
                for (int col = 0; col < 4; ++col)
                {
                    Assert.AreEqual(original[row, col], deserialized[row, col]);
                }
            }
        }

        [Test]
        public void Matrix4X4ConverterZeroMatrixSuccess()
        {
            Matrix4x4 original = Matrix4x4.zero;
            string json = Serializer.JsonStringify(original);
            Matrix4x4 deserialized = Serializer.JsonDeserialize<Matrix4x4>(json);

            Assert.AreEqual(original, deserialized);
        }

        [Test]
        public void Matrix4X4ConverterTranslationMatrixSuccess()
        {
            Matrix4x4 original = Matrix4x4.Translate(new Vector3(1, 2, 3));
            string json = Serializer.JsonStringify(original);
            Matrix4x4 deserialized = Serializer.JsonDeserialize<Matrix4x4>(json);

            for (int row = 0; row < 4; ++row)
            {
                for (int col = 0; col < 4; ++col)
                {
                    Assert.AreEqual(original[row, col], deserialized[row, col], 0.0001f);
                }
            }
        }

        [Test]
        public void Matrix4X4ConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "\"not an object\"";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Matrix4x4>(invalidJson)
            );
        }

        [Test]
        public void Matrix4X4ConverterInvalidPropertyValueThrowsException()
        {
            string invalidJson =
                "{\"m00\":\"invalid\",\"m01\":0.0,\"m02\":0.0,\"m03\":0.0,\"m10\":0.0,\"m11\":1.0,\"m12\":0.0,\"m13\":0.0,\"m20\":0.0,\"m21\":0.0,\"m22\":1.0,\"m23\":0.0,\"m30\":0.0,\"m31\":0.0,\"m32\":0.0,\"m33\":1.0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Matrix4x4>(invalidJson)
            );
        }

        [Test]
        public void TypeConverterWithinObjectSuccess()
        {
            TypeContainerForTest original = new()
            {
                TypeProperty = typeof(string),
                TypeList = new System.Collections.Generic.List<Type>
                {
                    typeof(int),
                    typeof(JsonConverterTests),
                    typeof(System.Collections.Generic.List<int>),
                },
            };

            string json = Serializer.JsonStringify(original);
            TypeContainerForTest deserialized = Serializer.JsonDeserialize<TypeContainerForTest>(
                json
            );

            Assert.AreEqual(original.TypeProperty, deserialized.TypeProperty);
            Assert.That(original.TypeList, Is.EquivalentTo(deserialized.TypeList));
        }

        [Test]
        public void TypeConverterNullTypeInObjectSuccess()
        {
            TypeContainerForTest original = new() { TypeProperty = null, TypeList = null };

            string json = Serializer.JsonStringify(original);
            TypeContainerForTest deserialized = Serializer.JsonDeserialize<TypeContainerForTest>(
                json
            );

            Assert.IsTrue(
                deserialized.TypeProperty == null,
                "TypeProperty should be null after round-trip of null"
            );
            Assert.IsTrue(
                deserialized.TypeList == null,
                "TypeList should be null after round-trip of null"
            );
        }

        [Test]
        public void TypeConverterEmptyStringReturnsNull()
        {
            string json = "\"\"";
            Type deserialized = Serializer.JsonDeserialize<Type>(json);

            Assert.IsTrue(deserialized == null, "Empty string should deserialize to null Type");
        }

        [Test]
        public void TypeConverterWhitespaceStringReturnsNull()
        {
            string json = "\"   \"";
            Type deserialized = Serializer.JsonDeserialize<Type>(json);

            Assert.IsTrue(
                deserialized == null,
                "Whitespace-only string should deserialize to null Type"
            );
        }

        [Test]
        public void TypeConverterInvalidTypeNameReturnsNull()
        {
            string json = "\"NonExistent.Type.Name\"";
            Type deserialized = Serializer.JsonDeserialize<Type>(json);

            Assert.IsTrue(
                deserialized == null,
                "Invalid type name should deserialize to null Type"
            );
        }

        [Test]
        public void GameObjectConverterSerializeValidGameObjectSuccess()
        {
            GameObject original = Track(new GameObject("TestObject"));
            string json = Serializer.JsonStringify(original);

            Assert.IsFalse(string.IsNullOrWhiteSpace(json));
            Assert.IsTrue(json.Contains("TestObject"));
            Assert.IsTrue(json.Contains("UnityEngine.GameObject"));
        }

        [Test]
        public void GameObjectConverterSerializeNullGameObjectSuccess()
        {
            GameObject original = null;
            string json = Serializer.JsonStringify(original);

            Assert.AreEqual("null", json);
        }

        [Test]
        public void GameObjectConverterSerializeDestroyedGameObjectReturnsEmptyObject()
        {
            GameObject original = Track(new GameObject("TestObject"));
            UnityEngine.Object.DestroyImmediate(original); // UNH-SUPPRESS: Test verifies serialization of destroyed object

            string json = Serializer.JsonStringify(original);
            Assert.IsFalse(string.IsNullOrWhiteSpace(json));
        }

        [Test]
        public void GameObjectConverterReadWrapsNotSupportedAsCorruptData()
        {
            string json = "{\"name\":\"Test\"}";

            /*
                GameObjectConverter is write-only, which it reports as NotSupportedException; the Serializer
                wraps that codec failure, preserving the original as inner.
            */
            SerializationCorruptDataException ex = Assert.Throws<SerializationCorruptDataException>(
                () =>
                    Serializer.JsonDeserialize<GameObject>(json)
            );
            Assert.IsTrue(ex.InnerException is NotSupportedException);
        }

        [Test]
        public void LayerMaskConverterSerializeAndDeserializeSuccess()
        {
            LayerMask original =
                1 << LayerMask.NameToLayer("Default") | 1 << LayerMask.NameToLayer("UI");
            string json = Serializer.JsonStringify(original);
            LayerMask deserialized = Serializer.JsonDeserialize<LayerMask>(json);
            Assert.AreEqual(original.value, deserialized.value);
        }

        [Test]
        public void LayerMaskConverterAcceptsValueProperty()
        {
            int mask = (1 << LayerMask.NameToLayer("Default"));
            string json = $"{{\"value\":{mask}}}";
            LayerMask deserialized = Serializer.JsonDeserialize<LayerMask>(json);
            Assert.AreEqual(mask, deserialized.value);
        }

        [Test]
        public void LayerMaskConverterAcceptsLayersByName()
        {
            string json = "{\"layers\":[\"Default\",\"UI\"]}";
            LayerMask deserialized = Serializer.JsonDeserialize<LayerMask>(json);
            Assert.IsTrue((deserialized.value & (1 << LayerMask.NameToLayer("Default"))) != 0);
            Assert.IsTrue((deserialized.value & (1 << LayerMask.NameToLayer("UI"))) != 0);
        }

        [Test]
        public void LayerMaskConverterInvalidTokenTypeThrowsException()
        {
            string invalidJson = "{\"layers\":\"not array\"}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<LayerMask>(invalidJson)
            );
        }

        [Test]
        public void PoseConverterSerializeAndDeserializeSuccess()
        {
            Pose original = new(new Vector3(1, 2, 3), new Quaternion(0, 0, 0, 1));
            string json = Serializer.JsonStringify(original);
            Pose deserialized = Serializer.JsonDeserialize<Pose>(json);
            Assert.AreEqual(original.position, deserialized.position);
            Assert.AreEqual(original.rotation, deserialized.rotation);
        }

        [Test]
        public void PoseConverterUnknownPropertyThrowsException()
        {
            string invalidJson = "{\"position\":{\"x\":0,\"y\":0,\"z\":0},\"extra\":0}";
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Pose>(invalidJson)
            );
        }

        [Test]
        public void PlaneConverterSerializeAndDeserializeSuccess()
        {
            Plane original = new(new Vector3(0, 1, 0), 5f);
            string json = Serializer.JsonStringify(original);
            Plane deserialized = Serializer.JsonDeserialize<Plane>(json);
            Assert.AreEqual(original.normal, deserialized.normal);
            Assert.AreEqual(original.distance, deserialized.distance);
        }

        [TestCase(2f, -4f, true, TestName = "PlaneJson.ScaledNormal.RoundTripsAllProfiles")]
        [TestCase(-2f, 4f, false, TestName = "PlaneJson.NegativeNormal.RoundTripsAllProfiles")]
        [TestCase(0f, 0f, false, TestName = "PlaneJson.DefaultPlane.RoundTripsAllProfiles")]
        public void PlaneJsonRoundTripsSavedGeometry(float normalY, float distance, bool side)
        {
            Plane original = new() { normal = new Vector3(0f, normalY, 0f), distance = distance };
            Vector3 point = new(0f, 3f, 0f);
            Assert.That(original.GetSide(point), Is.EqualTo(side));

            string normal = Serializer.JsonStringify(original);
            string pretty = Serializer.JsonStringify(original, pretty: true);
            byte[] fast = Serializer.JsonSerializeFast(original);
            Plane[] restored =
            {
                Serializer.JsonDeserialize<Plane>(normal),
                Serializer.JsonDeserialize<Plane>(pretty),
                Serializer.JsonDeserializeFast<Plane>(fast),
            };

            foreach (Plane plane in restored)
            {
                Assert.That(plane.normal, Is.EqualTo(original.normal));
                Assert.That(plane.distance, Is.EqualTo(original.distance));
                Assert.That(plane.GetSide(point), Is.EqualTo(side));
            }
        }

        [TestCase(
            "{\"normal\":{\"x\":0,\"y\":2,\"z\":0},\"distance\":-4}",
            2f,
            -4f,
            TestName = "PlaneJson.Historical.ReadsSavedNormalAndDistance"
        )]
        [TestCase(
            "{\"normal\":{\"x\":0,\"y\":2,\"z\":0}}",
            2f,
            0f,
            TestName = "PlaneJson.OmittedDistance.KeepsZero"
        )]
        [TestCase(
            "{\"distance\":-4}",
            0f,
            -4f,
            TestName = "PlaneJson.OmittedNormal.UsesUnityDefault"
        )]
        [TestCase("{}", 0f, 0f, TestName = "PlaneJson.OmittedProperties.UseUnityDefaults")]
        public void PlaneJsonReadsExistingSavedPayload(string json, float normalY, float distance)
        {
            Plane plane = Serializer.JsonDeserialize<Plane>(json);
            Vector3 expectedNormal = new(0f, normalY, 0f);
            Assert.That(plane.normal, Is.EqualTo(expectedNormal));
            Assert.That(plane.distance, Is.EqualTo(distance));
        }

        [TestCase("{}", 0f, 0f, 0f, 0f, TestName = "RayJson.OmittedProperties.UseUnityDefaults")]
        [TestCase(
            "{\"origin\":{\"x\":1,\"y\":2,\"z\":3}}",
            1f,
            0f,
            0f,
            0f,
            TestName = "RayJson.OmittedDirection.UsesUnityDefault"
        )]
        [TestCase(
            "{\"direction\":{\"x\":0,\"y\":1,\"z\":0}}",
            0f,
            0f,
            1f,
            0f,
            TestName = "RayJson.OmittedOrigin.UsesUnityDefault"
        )]
        [TestCase(
            "{\"origin\":{\"x\":0,\"y\":0,\"z\":0},\"direction\":{\"x\":0,\"y\":0,\"z\":0}}",
            0f,
            0f,
            0f,
            0f,
            TestName = "RayJson.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"origin\":{\"x\":1,\"y\":2,\"z\":3},\"direction\":{\"x\":0,\"y\":1,\"z\":0}}",
            1f,
            0f,
            1f,
            0f,
            TestName = "RayJson.Historical.ReadsSavedOriginAndDirection"
        )]
        public void RayJsonReadsExistingSavedPayload(
            string json,
            float originScale,
            float directionX,
            float directionY,
            float directionZ
        )
        {
            Vector3 expectedOrigin = new Vector3(1f, 2f, 3f) * originScale;
            Vector3 expectedDirection = new(directionX, directionY, directionZ);
            Ray[] restored = ReadEveryJsonProfile<Ray>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Ray ray = restored[profile];
                Assert.That(ray.origin, Is.EqualTo(expectedOrigin), JsonProfileNames[profile]);
                Assert.That(
                    ray.direction,
                    Is.EqualTo(expectedDirection),
                    JsonProfileNames[profile]
                );
            }
        }

        [TestCase(0f, 0f, 1f, TestName = "RayJson.Forward.RoundTripsAllProfiles")]
        [TestCase(-1f, 0f, 0f, TestName = "RayJson.NegativeAxis.RoundTripsAllProfiles")]
        [TestCase(0.6f, -0.8f, 0f, TestName = "RayJson.Diagonal.RoundTripsAllProfiles")]
        [TestCase(0f, 0f, 0f, TestName = "RayJson.DefaultRay.RoundTripsAllProfiles")]
        public void RayJsonRoundTripsSavedRay(float directionX, float directionY, float directionZ)
        {
            Ray original = new(
                new Vector3(1f, -2f, 3f),
                new Vector3(directionX, directionY, directionZ)
            );
            Ray[] restored = RoundTripEveryJsonProfile(original);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Ray ray = restored[profile];
                Assert.That(ray.origin, Is.EqualTo(original.origin), JsonProfileNames[profile]);
                Assert.That(
                    ray.direction,
                    Is.EqualTo(original.direction),
                    JsonProfileNames[profile]
                );
            }
        }

        [TestCase("{}", 0f, 0f, 0f, TestName = "Ray2DJson.OmittedProperties.UseUnityDefaults")]
        [TestCase(
            "{\"origin\":{\"x\":1,\"y\":2}}",
            1f,
            0f,
            0f,
            TestName = "Ray2DJson.OmittedDirection.UsesUnityDefault"
        )]
        [TestCase(
            "{\"direction\":{\"x\":0,\"y\":1}}",
            0f,
            0f,
            1f,
            TestName = "Ray2DJson.OmittedOrigin.UsesUnityDefault"
        )]
        [TestCase(
            "{\"origin\":{\"x\":0,\"y\":0},\"direction\":{\"x\":0,\"y\":0}}",
            0f,
            0f,
            0f,
            TestName = "Ray2DJson.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"origin\":{\"x\":1,\"y\":2},\"direction\":{\"x\":0,\"y\":1}}",
            1f,
            0f,
            1f,
            TestName = "Ray2DJson.Historical.ReadsSavedOriginAndDirection"
        )]
        public void Ray2DJsonReadsExistingSavedPayload(
            string json,
            float originScale,
            float directionX,
            float directionY
        )
        {
            Vector2 expectedOrigin = new Vector2(1f, 2f) * originScale;
            Vector2 expectedDirection = new(directionX, directionY);
            Ray2D[] restored = ReadEveryJsonProfile<Ray2D>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Ray2D ray = restored[profile];
                Assert.That(ray.origin, Is.EqualTo(expectedOrigin), JsonProfileNames[profile]);
                Assert.That(
                    ray.direction,
                    Is.EqualTo(expectedDirection),
                    JsonProfileNames[profile]
                );
            }
        }

        [TestCase(1f, 0f, TestName = "Ray2DJson.Right.RoundTripsAllProfiles")]
        [TestCase(0f, -1f, TestName = "Ray2DJson.NegativeAxis.RoundTripsAllProfiles")]
        [TestCase(0.6f, -0.8f, TestName = "Ray2DJson.Diagonal.RoundTripsAllProfiles")]
        [TestCase(0f, 0f, TestName = "Ray2DJson.DefaultRay.RoundTripsAllProfiles")]
        public void Ray2DJsonRoundTripsSavedRay(float directionX, float directionY)
        {
            Ray2D original = new(new Vector2(1f, -2f), new Vector2(directionX, directionY));
            Ray2D[] restored = RoundTripEveryJsonProfile(original);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Ray2D ray = restored[profile];
                Assert.That(ray.origin, Is.EqualTo(original.origin), JsonProfileNames[profile]);
                Assert.That(
                    ray.direction,
                    Is.EqualTo(original.direction),
                    JsonProfileNames[profile]
                );
            }
        }

        [TestCase("{}", 0f, 0f, 0f, TestName = "PoseJson.OmittedProperties.UseUnityDefaults")]
        [TestCase(
            "{\"position\":{\"x\":1,\"y\":2,\"z\":3}}",
            1f,
            0f,
            0f,
            TestName = "PoseJson.OmittedRotation.UsesUnityDefault"
        )]
        [TestCase(
            "{\"rotation\":{\"x\":0,\"y\":1,\"z\":0,\"w\":0}}",
            0f,
            1f,
            0f,
            TestName = "PoseJson.OmittedPosition.UsesUnityDefault"
        )]
        [TestCase(
            "{\"rotation\":{\"y\":1}}",
            0f,
            1f,
            0f,
            TestName = "PoseJson.PartialRotation.UsesUnityDefaults"
        )]
        [TestCase(
            "{\"position\":{\"x\":0,\"y\":0,\"z\":0},\"rotation\":{\"x\":0,\"y\":0,\"z\":0,\"w\":0}}",
            0f,
            0f,
            0f,
            TestName = "PoseJson.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"position\":{\"x\":1,\"y\":2,\"z\":3},\"rotation\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1}}",
            1f,
            0f,
            1f,
            TestName = "PoseJson.Historical.ReadsSavedPositionAndRotation"
        )]
        public void PoseJsonReadsExistingSavedPayload(
            string json,
            float positionScale,
            float rotationY,
            float rotationW
        )
        {
            Vector3 expectedPosition = new Vector3(1f, 2f, 3f) * positionScale;
            Quaternion expectedRotation = new(0f, rotationY, 0f, rotationW);
            Pose[] restored = ReadEveryJsonProfile<Pose>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Pose pose = restored[profile];
                Assert.That(pose.position, Is.EqualTo(expectedPosition), JsonProfileNames[profile]);
                Assert.That(pose.rotation, Is.EqualTo(expectedRotation), JsonProfileNames[profile]);
            }
        }

        [TestCase(0f, 0f, 0f, 1f, TestName = "PoseJson.Identity.RoundTripsAllProfiles")]
        [TestCase(0f, 0.6f, 0f, 0.8f, TestName = "PoseJson.Rotated.RoundTripsAllProfiles")]
        [TestCase(0f, 0f, 0f, 0f, TestName = "PoseJson.DefaultPose.RoundTripsAllProfiles")]
        public void PoseJsonRoundTripsSavedPose(float x, float y, float z, float w)
        {
            Pose original = new(new Vector3(1f, -2f, 3f), new Quaternion(x, y, z, w));
            Pose[] restored = RoundTripEveryJsonProfile(original);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Pose pose = restored[profile];
                Assert.That(
                    pose.position,
                    Is.EqualTo(original.position),
                    JsonProfileNames[profile]
                );
                Assert.That(
                    pose.rotation,
                    Is.EqualTo(original.rotation),
                    JsonProfileNames[profile]
                );
            }
        }

        [TestCase(
            "{}",
            0f,
            0f,
            0f,
            0f,
            TestName = "QuaternionJson.OmittedProperties.UseUnityDefaults"
        )]
        [TestCase(
            "{\"y\":1}",
            0f,
            1f,
            0f,
            0f,
            TestName = "QuaternionJson.OmittedComponents.UseUnityDefaults"
        )]
        [TestCase(
            "{\"x\":0,\"y\":0,\"z\":0,\"w\":0}",
            0f,
            0f,
            0f,
            0f,
            TestName = "QuaternionJson.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"x\":0,\"y\":0,\"z\":0,\"w\":1}",
            0f,
            0f,
            0f,
            1f,
            TestName = "QuaternionJson.Historical.ReadsSavedIdentity"
        )]
        public void QuaternionJsonReadsExistingSavedPayload(
            string json,
            float x,
            float y,
            float z,
            float w
        )
        {
            Quaternion expected = new(x, y, z, w);
            Quaternion[] restored = ReadEveryJsonProfile<Quaternion>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Quaternion rotation = restored[profile];
                Assert.That(rotation, Is.EqualTo(expected), JsonProfileNames[profile]);
            }
        }

        [TestCase("{}", 0f, 0f, TestName = "ColorJson.OmittedProperties.UseUnityDefaults")]
        [TestCase(
            "{\"r\":1,\"g\":0.5,\"b\":0.25}",
            1f,
            0f,
            TestName = "ColorJson.OmittedAlpha.UsesUnityDefault"
        )]
        [TestCase(
            "{\"r\":0,\"g\":0,\"b\":0,\"a\":0}",
            0f,
            0f,
            TestName = "ColorJson.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"r\":1,\"g\":0.5,\"b\":0.25,\"a\":0.75}",
            1f,
            0.75f,
            TestName = "ColorJson.Historical.ReadsSavedChannels"
        )]
        public void ColorJsonReadsExistingSavedPayload(string json, float colorScale, float alpha)
        {
            Color expected = new(1f * colorScale, 0.5f * colorScale, 0.25f * colorScale, alpha);
            Color[] restored = ReadEveryJsonProfile<Color>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Color color = restored[profile];
                Assert.That(color, Is.EqualTo(expected), JsonProfileNames[profile]);
            }
        }

        [TestCase("{}", 0, 0, TestName = "Color32Json.OmittedProperties.UseUnityDefaults")]
        [TestCase(
            "{\"r\":1,\"g\":2,\"b\":3}",
            1,
            0,
            TestName = "Color32Json.OmittedAlpha.UsesUnityDefault"
        )]
        [TestCase(
            "{\"r\":0,\"g\":0,\"b\":0,\"a\":0}",
            0,
            0,
            TestName = "Color32Json.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"r\":1,\"g\":2,\"b\":3,\"a\":4}",
            1,
            4,
            TestName = "Color32Json.Historical.ReadsSavedChannels"
        )]
        public void Color32JsonReadsExistingSavedPayload(string json, int colorScale, int alpha)
        {
            Color32[] restored = ReadEveryJsonProfile<Color32>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                Color32 color = restored[profile];
                Assert.That(color.r, Is.EqualTo(1 * colorScale), JsonProfileNames[profile]);
                Assert.That(color.g, Is.EqualTo(2 * colorScale), JsonProfileNames[profile]);
                Assert.That(color.b, Is.EqualTo(3 * colorScale), JsonProfileNames[profile]);
                Assert.That(color.a, Is.EqualTo(alpha), JsonProfileNames[profile]);
            }
        }

        [TestCase(
            "{}",
            0f,
            0f,
            0f,
            0f,
            TestName = "ColorBlockJson.OmittedProperties.UseUnityDefaults"
        )]
        [TestCase(
            "{\"colorMultiplier\":2}",
            0f,
            0f,
            2f,
            0f,
            TestName = "ColorBlockJson.OmittedColors.UseUnityDefaults"
        )]
        [TestCase(
            "{\"normalColor\":{\"r\":1,\"g\":1,\"b\":1}}",
            1f,
            0f,
            0f,
            0f,
            TestName = "ColorBlockJson.PartialNormalColor.UsesUnityDefaults"
        )]
        [TestCase(
            "{\"normalColor\":{\"r\":0,\"g\":0,\"b\":0,\"a\":0},\"colorMultiplier\":0,\"fadeDuration\":0}",
            0f,
            0f,
            0f,
            0f,
            TestName = "ColorBlockJson.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"normalColor\":{\"r\":1,\"g\":1,\"b\":1,\"a\":1},"
                + "\"highlightedColor\":{\"r\":0.960784316,\"g\":0.960784316,\"b\":0.960784316,\"a\":1},"
                + "\"pressedColor\":{\"r\":0.784313738,\"g\":0.784313738,\"b\":0.784313738,\"a\":1},"
                + "\"selectedColor\":{\"r\":0.960784316,\"g\":0.960784316,\"b\":0.960784316,\"a\":1},"
                + "\"disabledColor\":{\"r\":0.784313738,\"g\":0.784313738,\"b\":0.784313738,\"a\":0.501960814},"
                + "\"colorMultiplier\":1,\"fadeDuration\":0.100000001}",
            1f,
            1f,
            1f,
            0.1f,
            TestName = "ColorBlockJson.Historical.ReadsSavedDefaultColorBlock"
        )]
        public void ColorBlockJsonReadsExistingSavedPayload(
            string json,
            float normalRed,
            float stateAlpha,
            float colorMultiplier,
            float fadeDuration
        )
        {
            UnityEngine.UI.ColorBlock[] restored = ReadEveryJsonProfile<UnityEngine.UI.ColorBlock>(
                json
            );
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                UnityEngine.UI.ColorBlock block = restored[profile];
                Assert.That(block.normalColor.r, Is.EqualTo(normalRed), JsonProfileNames[profile]);
                Assert.That(block.normalColor.a, Is.EqualTo(stateAlpha), JsonProfileNames[profile]);
                Assert.That(
                    block.highlightedColor.a,
                    Is.EqualTo(stateAlpha),
                    JsonProfileNames[profile]
                );
                Assert.That(
                    block.colorMultiplier,
                    Is.EqualTo(colorMultiplier),
                    JsonProfileNames[profile]
                );
                Assert.That(
                    block.fadeDuration,
                    Is.EqualTo(fadeDuration),
                    JsonProfileNames[profile]
                );
            }
        }

        [TestCase(true, TestName = "ColorBlockJson.DefaultColorBlock.RoundTripsAllProfiles")]
        [TestCase(false, TestName = "ColorBlockJson.ZeroColorBlock.RoundTripsAllProfiles")]
        public void ColorBlockJsonRoundTripsSavedColorBlock(bool useDefaultColorBlock)
        {
            UnityEngine.UI.ColorBlock original = useDefaultColorBlock
                ? UnityEngine.UI.ColorBlock.defaultColorBlock
                : default;
            UnityEngine.UI.ColorBlock[] restored = RoundTripEveryJsonProfile(original);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                UnityEngine.UI.ColorBlock block = restored[profile];
                Assert.That(block, Is.EqualTo(original), JsonProfileNames[profile]);
            }
        }

        [TestCase(
            "{}",
            0f,
            0f,
            0f,
            TestName = "MinMaxCurveJson.OmittedProperties.UseUnityDefaults"
        )]
        [TestCase(
            "{\"constant\":5}",
            0f,
            5f,
            0f,
            TestName = "MinMaxCurveJson.ConstantOnly.KeepsConstant"
        )]
        [TestCase(
            "{\"constantMax\":5}",
            0f,
            5f,
            0f,
            TestName = "MinMaxCurveJson.ConstantMaxOnly.KeepsConstant"
        )]
        [TestCase(
            "{\"mode\":3,\"constantMin\":0,\"constantMax\":0,\"multiplier\":0}",
            0f,
            0f,
            0f,
            TestName = "MinMaxCurveJson.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"mode\":3,\"constant\":3,\"constantMin\":1,\"constantMax\":3,"
                + "\"curve\":null,\"curveMin\":null,\"curveMax\":null,\"multiplier\":2}",
            1f,
            3f,
            2f,
            TestName = "MinMaxCurveJson.Historical.ReadsSavedConstants"
        )]
        public void MinMaxCurveJsonReadsExistingSavedPayload(
            string json,
            float constantMin,
            float constantMax,
            float multiplier
        )
        {
            ParticleSystem.MinMaxCurve[] restored =
                ReadEveryJsonProfile<ParticleSystem.MinMaxCurve>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                ParticleSystem.MinMaxCurve curve = restored[profile];
                Assert.That(curve.constantMin, Is.EqualTo(constantMin), JsonProfileNames[profile]);
                Assert.That(curve.constantMax, Is.EqualTo(constantMax), JsonProfileNames[profile]);
                Assert.That(curve.constant, Is.EqualTo(constantMax), JsonProfileNames[profile]);
                Assert.That(
                    curve.curveMultiplier,
                    Is.EqualTo(multiplier),
                    JsonProfileNames[profile]
                );
            }
        }

        [SkipUnderIL2CPP]
        [TestCase(0f, TestName = "MinMaxCurveJson.ZeroMultiplier.RoundTripsAllProfiles")]
        [TestCase(2.5f, TestName = "MinMaxCurveJson.ScaledCurve.RoundTripsAllProfiles")]
        public void MinMaxCurveJsonRoundTripsSavedCurve(float multiplier)
        {
            ParticleSystem.MinMaxCurve original = new(
                multiplier,
                AnimationCurve.Linear(0f, 0f, 1f, 1f)
            );
            ParticleSystem.MinMaxCurve[] restored = RoundTripEveryJsonProfile(original);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                ParticleSystem.MinMaxCurve curve = restored[profile];
                Assert.That(curve.mode, Is.EqualTo(original.mode), JsonProfileNames[profile]);
                Assert.That(
                    curve.curveMultiplier,
                    Is.EqualTo(original.curveMultiplier),
                    JsonProfileNames[profile]
                );
                Assert.That(
                    curve.curve.Evaluate(0.5f),
                    Is.EqualTo(original.curve.Evaluate(0.5f)),
                    JsonProfileNames[profile]
                );
            }
        }

        [TestCase("{}", 0f, 0f, TestName = "MinMaxGradientJson.OmittedProperties.UseUnityDefaults")]
        [TestCase(
            "{\"color\":{\"r\":1,\"g\":0,\"b\":0,\"a\":1}}",
            0f,
            1f,
            TestName = "MinMaxGradientJson.ColorOnly.KeepsColor"
        )]
        [TestCase(
            "{\"colorMax\":{\"r\":1,\"g\":0,\"b\":0,\"a\":1}}",
            0f,
            1f,
            TestName = "MinMaxGradientJson.ColorMaxOnly.KeepsColor"
        )]
        [TestCase(
            "{\"mode\":2,\"color\":{\"r\":0,\"g\":0,\"b\":0,\"a\":0},"
                + "\"colorMin\":{\"r\":0,\"g\":0,\"b\":0,\"a\":0},\"colorMax\":{\"r\":0,\"g\":0,\"b\":0,\"a\":0}}",
            0f,
            0f,
            TestName = "MinMaxGradientJson.ExplicitZero.KeepsZero"
        )]
        [TestCase(
            "{\"mode\":2,\"color\":{\"r\":1,\"g\":0,\"b\":0,\"a\":1},"
                + "\"colorMin\":{\"r\":1,\"g\":0,\"b\":0,\"a\":1},\"colorMax\":{\"r\":1,\"g\":0,\"b\":0,\"a\":1},"
                + "\"gradient\":null,\"gradientMin\":null,\"gradientMax\":null}",
            1f,
            1f,
            TestName = "MinMaxGradientJson.Historical.ReadsSavedColors"
        )]
        public void MinMaxGradientJsonReadsExistingSavedPayload(
            string json,
            float colorMinRed,
            float colorMaxRed
        )
        {
            ParticleSystem.MinMaxGradient[] restored =
                ReadEveryJsonProfile<ParticleSystem.MinMaxGradient>(json);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                ParticleSystem.MinMaxGradient gradient = restored[profile];
                Assert.That(
                    gradient.colorMin.r,
                    Is.EqualTo(colorMinRed),
                    JsonProfileNames[profile]
                );
                Assert.That(
                    gradient.colorMax.r,
                    Is.EqualTo(colorMaxRed),
                    JsonProfileNames[profile]
                );
                Assert.That(
                    gradient.color,
                    Is.EqualTo(gradient.colorMax),
                    JsonProfileNames[profile]
                );
            }
        }

        [TestCase(true, TestName = "MinMaxGradientJson.TwoColors.RoundTripsAllProfiles")]
        [TestCase(false, TestName = "MinMaxGradientJson.DefaultGradient.RoundTripsAllProfiles")]
        public void MinMaxGradientJsonRoundTripsSavedGradient(bool twoColors)
        {
            ParticleSystem.MinMaxGradient original = twoColors
                ? new ParticleSystem.MinMaxGradient(Color.red, Color.blue)
                : default;
            ParticleSystem.MinMaxGradient[] restored = RoundTripEveryJsonProfile(original);
            for (int profile = 0; profile < restored.Length; ++profile)
            {
                ParticleSystem.MinMaxGradient gradient = restored[profile];
                Assert.That(gradient.mode, Is.EqualTo(original.mode), JsonProfileNames[profile]);
                Assert.That(
                    gradient.colorMin,
                    Is.EqualTo(original.colorMin),
                    JsonProfileNames[profile]
                );
                Assert.That(
                    gradient.colorMax,
                    Is.EqualTo(original.colorMax),
                    JsonProfileNames[profile]
                );
            }
        }

        [Test]
        public void RayConverterSerializeAndDeserializeSuccess()
        {
            Ray original = new(new Vector3(1, 2, 3), new Vector3(0, 0, 1));
            string json = Serializer.JsonStringify(original);
            Ray deserialized = Serializer.JsonDeserialize<Ray>(json);
            Assert.AreEqual(original.origin, deserialized.origin);
            Assert.AreEqual(original.direction, deserialized.direction);
        }

        [Test]
        public void Ray2DConverterSerializeAndDeserializeSuccess()
        {
            Ray2D original = new(new Vector2(4, 5), new Vector2(1, 0));
            string json = Serializer.JsonStringify(original);
            Ray2D deserialized = Serializer.JsonDeserialize<Ray2D>(json);
            Assert.AreEqual(original.origin, deserialized.origin);
            Assert.AreEqual(original.direction, deserialized.direction);
        }

        [Test]
        public void RectOffsetConverterSerializeAndDeserializeSuccess()
        {
            RectOffset original = new(1, 2, 3, 4);
            string json = Serializer.JsonStringify(original);
            RectOffset deserialized = Serializer.JsonDeserialize<RectOffset>(json);
            Assert.AreEqual(original.left, deserialized.left);
            Assert.AreEqual(original.right, deserialized.right);
            Assert.AreEqual(original.top, deserialized.top);
            Assert.AreEqual(original.bottom, deserialized.bottom);
        }

        [Test]
        public void RangeIntConverterSerializeAndDeserializeSuccess()
        {
            RangeInt original = new(10, 5);
            string json = Serializer.JsonStringify(original);
            RangeInt deserialized = Serializer.JsonDeserialize<RangeInt>(json);
            Assert.AreEqual(original.start, deserialized.start);
            Assert.AreEqual(original.length, deserialized.length);
        }

        [Test]
        public void Hash128ConverterSerializeAndDeserializeSuccess()
        {
            Hash128 original = Hash128.Parse("0123456789abcdef0123456789abcdef");
            string json = Serializer.JsonStringify(original);
            Hash128 deserialized = Serializer.JsonDeserialize<Hash128>(json);
            Assert.AreEqual(original, deserialized);
        }

        [Test]
        public void Hash128ConverterObjectShapeSuccess()
        {
            Hash128 original = Hash128.Parse("fedcba9876543210fedcba9876543210");
            string json = $"{{\"value\":\"{original}\"}}";
            Hash128 deserialized = Serializer.JsonDeserialize<Hash128>(json);
            Assert.AreEqual(original, deserialized);
        }

        [Test]
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
        public void AnimationCurveConverterSerializeAndDeserializeSuccess()
        {
            AnimationCurve original = new(
                new Keyframe(0f, 0f, 0f, 1f),
                new Keyframe(1f, 1f, 1f, 0f)
            )
            {
                preWrapMode = WrapMode.ClampForever,
                postWrapMode = WrapMode.Once,
            };
            string json = Serializer.JsonStringify(original);
            AnimationCurve deserialized = Serializer.JsonDeserialize<AnimationCurve>(json);
            Assert.AreEqual(original.preWrapMode, deserialized.preWrapMode);
            Assert.AreEqual(original.postWrapMode, deserialized.postWrapMode);
            Assert.AreEqual(original.keys.Length, deserialized.keys.Length);
            Assert.AreEqual(original.keys[0].time, deserialized.keys[0].time);
            Assert.AreEqual(original.keys[0].value, deserialized.keys[0].value);
        }

        [TestCase(
            float.PositiveInfinity,
            "Infinity",
            TestName = "AnimationCurveJson.PositiveInfinity.PreservesStep"
        )]
        [TestCase(
            float.NegativeInfinity,
            "-Infinity",
            TestName = "AnimationCurveJson.NegativeInfinity.PreservesStep"
        )]
        [SkipUnderIL2CPP]
        public void AnimationCurveJsonPreservesSteppedKeys(float tangent, string literal)
        {
            AnimationCurve original = new(
                new Keyframe(0f, 2f, 0f, tangent),
                new Keyframe(1f, 7f, tangent, 0f)
            );

            string json = Serializer.JsonStringify(original);
            AnimationCurve restored = Serializer.JsonDeserialize<AnimationCurve>(json);

            Assert.That(json, Does.Contain($"\"outTangent\":\"{literal}\""));
            Assert.That(json, Does.Contain($"\"inTangent\":\"{literal}\""));
            Assert.That(restored[0].outTangent, Is.EqualTo(tangent));
            Assert.That(restored[1].inTangent, Is.EqualTo(tangent));
            Assert.That(restored.Evaluate(0f), Is.EqualTo(original.Evaluate(0f)));
            Assert.That(restored.Evaluate(0.5f), Is.EqualTo(original.Evaluate(0.5f)));
            Assert.That(restored.Evaluate(1f), Is.EqualTo(original.Evaluate(1f)));
        }

        [Test]
        [SkipUnderIL2CPP]
        public void AnimationCurveJsonPreservesLegacyNumericTangents()
        {
            const string legacy =
                "{\"keys\":[{\"time\":0,\"value\":2,\"inTangent\":-1.25,\"outTangent\":0.5}]}";

            AnimationCurve curve = Serializer.JsonDeserialize<AnimationCurve>(legacy);
            using JsonDocument written = JsonDocument.Parse(Serializer.JsonStringify(curve));
            JsonElement key = written.RootElement.GetProperty("keys")[0];

            Assert.That(curve[0].inTangent, Is.EqualTo(-1.25f));
            Assert.That(curve[0].outTangent, Is.EqualTo(0.5f));
            Assert.That(key.GetProperty("inTangent").GetSingle(), Is.EqualTo(-1.25f));
            Assert.That(key.GetProperty("outTangent").GetSingle(), Is.EqualTo(0.5f));
        }

        [TestCase("NaN", TestName = "AnimationCurveJson.NaN.RejectsTangent")]
        [TestCase("1", TestName = "AnimationCurveJson.QuotedNumber.RejectsTangent")]
        [SkipUnderIL2CPP]
        public void AnimationCurveJsonRefusesUnsupportedTangentStrings(string literal)
        {
            string json = $"{{\"keys\":[{{\"outTangent\":\"{literal}\"}}]}}";

            Assert.That(Serializer.TryJsonDeserialize(json, out AnimationCurve result), Is.False);
            Assert.That(result == null, Is.True);
        }

        [Test]
        public void GradientConverterSerializeAndDeserializeSuccess()
        {
            Gradient original = new()
            {
                mode = GradientMode.Blend,
                colorKeys = new[]
                {
                    new GradientColorKey(Color.red, 0f),
                    new GradientColorKey(Color.blue, 1f),
                },
                alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) },
            };
            string json = Serializer.JsonStringify(original);
            Gradient deserialized = Serializer.JsonDeserialize<Gradient>(json);
            Assert.AreEqual(original.mode, deserialized.mode);
            Assert.AreEqual(original.colorKeys.Length, deserialized.colorKeys.Length);
            Assert.AreEqual(original.alphaKeys.Length, deserialized.alphaKeys.Length);
            Assert.AreEqual(original.colorKeys[0].color, deserialized.colorKeys[0].color);
            Assert.AreEqual(original.colorKeys[0].time, deserialized.colorKeys[0].time);
        }

        [Test]
        public void GradientJsonKeepsLegacyDefaultAndWireShape()
        {
            const string legacy =
                "{\"mode\":0,\"colorKeys\":[{\"color\":{\"r\":0,\"g\":0,\"b\":0,\"a\":1},\"time\":0},{\"color\":{\"r\":1,\"g\":1,\"b\":1,\"a\":1},\"time\":1}],\"alphaKeys\":[{\"alpha\":0.25,\"time\":0},{\"alpha\":0.75,\"time\":1}]}";

            Gradient restored = Serializer.JsonDeserializeFast<Gradient>(
                Encoding.UTF8.GetBytes(legacy)
            );

            Assert.That(restored.mode, Is.EqualTo(GradientMode.Blend));
            Assert.That(restored.Evaluate(0.5f).a, Is.EqualTo(0.5f).Within(0.001f));
#if UNITY_2022_2_OR_NEWER
            Assert.That(restored.colorSpace, Is.EqualTo(new Gradient().colorSpace));
#endif
            Assert.That(
                Encoding.UTF8.GetString(Serializer.JsonSerializeFast(restored)),
                Is.EqualTo(legacy)
            );
        }

        [TestCase(false, TestName = "GradientJson.Fast.ReadsColorSpaceMetadata")]
        [TestCase(true, TestName = "GradientJson.Normal.ReadsColorSpaceMetadata")]
        public void GradientJsonReadsColorSpaceMetadataOnEverySupportedEditor(bool useNames)
        {
            const string numeric = "{\"mode\":0,\"colorSpace\":1}";
            const string named = "{\"mode\":\"Blend\",\"colorSpace\":\"Linear\"}";
            byte[] numericBytes = Encoding.UTF8.GetBytes(numeric);
            Gradient gradient = useNames
                ? Serializer.JsonDeserialize<Gradient>(named)
                : Serializer.JsonDeserializeFast<Gradient>(numericBytes);

            Assert.That(gradient.mode, Is.EqualTo(GradientMode.Blend));
#if UNITY_2022_2_OR_NEWER
            Assert.That(gradient.colorSpace, Is.EqualTo(ColorSpace.Linear));
#endif
        }

        [TestCase("12", TestName = "GradientJson.InvalidColorSpace.RejectsUndefinedValue")]
        [TestCase("true", TestName = "GradientJson.InvalidColorSpace.RejectsBoolean")]
        public void GradientJsonRejectsInvalidColorSpace(string token)
        {
            string payload = $"{{\"colorSpace\":{token}}}";
            byte[] bytes = Encoding.UTF8.GetBytes(payload);

            Assert.That(Serializer.TryJsonDeserializeFast(bytes, out Gradient gradient), Is.False);
            Assert.That(gradient == null, Is.True);
        }

#if UNITY_2022_2_OR_NEWER
        [TestCase(ColorSpace.Linear, TestName = "GradientJson.Linear.PreservesColorSpace")]
        [TestCase(ColorSpace.Gamma, TestName = "GradientJson.Gamma.PreservesColorSpace")]
        public void GradientJsonPreservesPerceptualColorSpace(ColorSpace colorSpace)
        {
            Gradient original = CreatePerceptualGradient(colorSpace);
            byte[] json = Serializer.JsonSerializeFast(original);
            Gradient restored = Serializer.JsonDeserializeFast<Gradient>(json);

            AssertPerceptualGradientMatches(original, restored);

            ParticleSystem.MinMaxGradient particles = new(original);
            byte[] particleJson = Serializer.JsonSerializeFast(particles);
            ParticleSystem.MinMaxGradient restoredParticles =
                Serializer.JsonDeserializeFast<ParticleSystem.MinMaxGradient>(particleJson);

            Assert.That(restoredParticles.mode, Is.EqualTo(ParticleSystemGradientMode.Gradient));
            AssertPerceptualGradientMatches(original, restoredParticles.gradient);
        }

        [TestCase(false, TestName = "GradientJson.Normal.PreservesColorSpace")]
        [TestCase(true, TestName = "GradientJson.Pretty.PreservesColorSpace")]
        public void GradientJsonTextProfilesPreservePerceptualColorSpace(bool pretty)
        {
            Gradient original = CreatePerceptualGradient(ColorSpace.Linear);
            string json = Serializer.JsonStringify(original, pretty: pretty);

            Assert.That(json, Does.Contain("\"Linear\""));
            AssertPerceptualGradientMatches(original, Serializer.JsonDeserialize<Gradient>(json));

            ParticleSystem.MinMaxGradient particles = new(original);
            string particleJson = Serializer.JsonStringify(particles, pretty: pretty);
            ParticleSystem.MinMaxGradient restoredParticles =
                Serializer.JsonDeserialize<ParticleSystem.MinMaxGradient>(particleJson);

            Assert.That(restoredParticles.mode, Is.EqualTo(ParticleSystemGradientMode.Gradient));
            AssertPerceptualGradientMatches(original, restoredParticles.gradient);
        }
#endif

        [Test]
        public void SphericalHarmonicsL2ConverterSerializeAndDeserializeSuccess()
        {
            SphericalHarmonicsL2 sh = new();
            int index = 0;
            for (int ch = 0; ch < 3; ++ch)
            {
                for (int c = 0; c < 9; ++c)
                {
                    sh[ch, c] = index++;
                }
            }
            string json = Serializer.JsonStringify(sh);
            SphericalHarmonicsL2 deserialized = Serializer.JsonDeserialize<SphericalHarmonicsL2>(
                json
            );
            for (int ch = 0; ch < 3; ++ch)
            {
                for (int c = 0; c < 9; ++c)
                {
                    Assert.AreEqual(sh[ch, c], deserialized[ch, c]);
                }
            }
        }

#if UNITY_2022_2_OR_NEWER
        [TestCase(60000u, 1001u, 60, TestName = "ResolutionJson.Fractional.RoundTripsAllProfiles")]
        [TestCase(
            uint.MaxValue,
            1u,
            int.MaxValue,
            TestName = "ResolutionJson.WideNumerator.RoundTripsAllProfiles"
        )]
        [TestCase(
            uint.MaxValue,
            uint.MaxValue,
            1,
            TestName = "ResolutionJson.WideDenominator.RoundTripsAllProfiles"
        )]
        [TestCase(0u, 0u, 0, TestName = "ResolutionJson.DefaultRatio.RoundTripsAllProfiles")]
        [TestCase(1u, 0u, 0, TestName = "ResolutionJson.ZeroDenominator.RoundTripsAllProfiles")]
        public void ResolutionJsonRoundTripsAllProfiles(
            uint numerator,
            uint denominator,
            int roundedHertz
        )
        {
            Resolution original = new()
            {
                width = 1920,
                height = 1080,
                refreshRateRatio = new RefreshRate
                {
                    numerator = numerator,
                    denominator = denominator,
                },
            };

            string normal = Serializer.JsonStringify(original);
            string pretty = Serializer.JsonStringify(original, pretty: true);
            byte[] fast = Serializer.JsonSerializeFast(original);

            string expected = FormattableString.Invariant(
                $"{{\"width\":1920,\"height\":1080,\"refreshRate\":{roundedHertz},\"refreshRateRatio\":{{\"numerator\":{numerator},\"denominator\":{denominator}}}}}"
            );
            Assert.That(normal, Is.EqualTo(expected));
            Assert.That(Encoding.UTF8.GetString(fast), Is.EqualTo(expected));

            Resolution[] restored =
            {
                Serializer.JsonDeserialize<Resolution>(normal),
                Serializer.JsonDeserialize<Resolution>(pretty),
                Serializer.JsonDeserializeFast<Resolution>(fast),
            };
            foreach (Resolution resolution in restored)
            {
                Assert.That(resolution.width, Is.EqualTo(original.width));
                Assert.That(resolution.height, Is.EqualTo(original.height));
                Assert.That(resolution.refreshRateRatio.numerator, Is.EqualTo(numerator));
                Assert.That(resolution.refreshRateRatio.denominator, Is.EqualTo(denominator));
            }
        }
#else
        [Test]
        public void ResolutionJsonKeepsLegacyIntegerOutput()
        {
            Resolution resolution = new()
            {
                width = 1920,
                height = 1080,
                refreshRate = 144,
            };
            const string expected = "{\"width\":1920,\"height\":1080,\"refreshRate\":144}";
            Assert.That(Serializer.JsonStringify(resolution), Is.EqualTo(expected));
            byte[] fast = Serializer.JsonSerializeFast(resolution);
            Assert.That(Encoding.UTF8.GetString(fast), Is.EqualTo(expected));
            Assert.That(
                Serializer.JsonDeserializeFast<Resolution>(fast).refreshRate,
                Is.EqualTo(144)
            );
        }
#endif

        [TestCase(
            "\"refreshRate\":144",
            144,
            144u,
            1u,
            TestName = "ResolutionJson.Legacy.ReadsWholeHertz"
        )]
        [TestCase(
            "\"refreshRateRatio\":{\"denominator\":1001,\"value\":59.94,\"numerator\":60000},\"refreshRate\":75",
            75,
            60000u,
            1001u,
            TestName = "ResolutionJson.Modern.ReadsVersionAppropriateRate"
        )]
        [TestCase(
            "\"refreshRateRatio\":{\"numerator\":60000,\"denominator\":1001}",
            60,
            60000u,
            1001u,
            TestName = "ResolutionJson.RatioOnly.ReadsVersionAppropriateRate"
        )]
        [TestCase(
            "\"refreshRate\":144,\"refreshRateRatio\":{\"numerator\":60000}",
            144,
            144u,
            1u,
            TestName = "ResolutionJson.PartialRatio.UsesLegacyHertz"
        )]
        [TestCase("\"width\":800", 0, 0u, 0u, TestName = "ResolutionJson.OmittedRate.KeepsDefault")]
        public void ResolutionJsonReadsSavedRefreshRate(
            string fields,
            int expectedHertz,
            uint expectedNumerator,
            uint expectedDenominator
        )
        {
            string json = "{" + fields + "}";
            Resolution resolution = Serializer.JsonDeserialize<Resolution>(json);
#if UNITY_2022_2_OR_NEWER
            Assert.That(resolution.refreshRateRatio.numerator, Is.EqualTo(expectedNumerator));
            Assert.That(resolution.refreshRateRatio.denominator, Is.EqualTo(expectedDenominator));
#else
            Assert.That(resolution.refreshRate, Is.EqualTo(expectedHertz));
#endif
        }

        [TestCase("true", TestName = "ResolutionJson.BooleanRatio.RejectsInvalidRatio")]
        [TestCase(
            "{\"numerator\":-1,\"denominator\":1}",
            TestName = "ResolutionJson.NegativeNumerator.RejectsInvalidRatio"
        )]
        [TestCase(
            "{\"numerator\":1,\"denominator\":4294967296}",
            TestName = "ResolutionJson.WideDenominator.RejectsInvalidRatio"
        )]
        public void ResolutionJsonRejectsMalformedRatio(string ratio)
        {
            string json = "{\"refreshRateRatio\":" + ratio + "}";
            Assert.That(Serializer.TryJsonDeserialize(json, out Resolution _), Is.False);
        }

        [Test]
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
        public void RenderTextureDescriptorConverterSerializeAndDeserializeSuccess()
        {
            RenderTextureDescriptor original = new(256, 128)
            {
                msaaSamples = 1,
                volumeDepth = 1,
                mipCount = 1,
                sRGB = true,
                useMipMap = false,
                autoGenerateMips = false,
                enableRandomWrite = false,
                bindMS = false,
                useDynamicScale = false,
            };
            string json = Serializer.JsonStringify(original);
            RenderTextureDescriptor deserialized =
                Serializer.JsonDeserialize<RenderTextureDescriptor>(json);
            Assert.AreEqual(original.width, deserialized.width);
            Assert.AreEqual(original.height, deserialized.height);
            Assert.AreEqual(original.msaaSamples, deserialized.msaaSamples);
        }

        [Test]
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
        public void MinMaxCurveConverterSerializeAndDeserializeSuccess()
        {
            ParticleSystem.MinMaxCurve original = new(2f)
            {
                mode = ParticleSystemCurveMode.TwoConstants,
                constant = 3f,
                constantMin = 1f,
                constantMax = 5f,
                curve = new AnimationCurve(new Keyframe(0, 0), new Keyframe(1, 1)),
            };
            string json = Serializer.JsonStringify(original);
            ParticleSystem.MinMaxCurve deserialized =
                Serializer.JsonDeserialize<ParticleSystem.MinMaxCurve>(json);
            Assert.AreEqual(original.mode, deserialized.mode);
            Assert.AreEqual(original.constant, deserialized.constant);
            Assert.AreEqual(original.constantMin, deserialized.constantMin);
            Assert.AreEqual(original.constantMax, deserialized.constantMax);
        }

        [Test]
        [SkipUnderIL2CPP]
        public void MinMaxCurveJsonPreservesNestedSteppedCurve()
        {
            AnimationCurve stepped = new(
                new Keyframe(0f, 2f, 0f, float.PositiveInfinity),
                new Keyframe(1f, 7f, float.PositiveInfinity, 0f)
            );
            ParticleSystem.MinMaxCurve original = new(3f, stepped);
            JsonSerializerOptions options = Serializer.CreateFastJsonOptions();

            string json = Serializer.JsonStringify(original, options);
            ParticleSystem.MinMaxCurve restored =
                Serializer.JsonDeserialize<ParticleSystem.MinMaxCurve>(json, options: options);

            Assert.That(restored.mode, Is.EqualTo(ParticleSystemCurveMode.Curve));
            Assert.That(restored.curveMultiplier, Is.EqualTo(3f));
            Assert.That(restored.Evaluate(0.5f), Is.EqualTo(6f));
            Assert.That(restored.Evaluate(1f), Is.EqualTo(21f));
        }

        [Test]
        [SkipUnderIL2CPP]
        public void MinMaxCurveJsonRestoresMultiplierForTwoFiniteCurves()
        {
            ParticleSystem.MinMaxCurve original = new(
                2f,
                AnimationCurve.Linear(0f, 1f, 1f, 3f),
                AnimationCurve.Linear(0f, 5f, 1f, 7f)
            );

            string json = Serializer.JsonStringify(original);
            ParticleSystem.MinMaxCurve restored =
                Serializer.JsonDeserialize<ParticleSystem.MinMaxCurve>(json);

            Assert.That(restored.mode, Is.EqualTo(ParticleSystemCurveMode.TwoCurves));
            Assert.That(restored.curveMultiplier, Is.EqualTo(2f));
            Assert.That(restored.Evaluate(0.5f, 0f), Is.EqualTo(4f));
            Assert.That(restored.Evaluate(0.5f, 1f), Is.EqualTo(12f));
        }

        [Test]
        public void MinMaxGradientConverterSerializeAndDeserializeSuccess()
        {
            ParticleSystem.MinMaxGradient original = new(Color.green)
            {
                mode = ParticleSystemGradientMode.TwoColors,
                color = Color.green,
                colorMin = Color.red,
                colorMax = Color.blue,
                gradient = new Gradient(),
            };
            string json = Serializer.JsonStringify(original);
            ParticleSystem.MinMaxGradient deserialized =
                Serializer.JsonDeserialize<ParticleSystem.MinMaxGradient>(json);
            Assert.AreEqual(original.mode, deserialized.mode);
            Assert.AreEqual(original.color, deserialized.color);
            Assert.AreEqual(original.colorMin, deserialized.colorMin);
            Assert.AreEqual(original.colorMax, deserialized.colorMax);
        }

        [Test]
        public void BoundingSphereConverterSerializeAndDeserializeSuccess()
        {
            BoundingSphere original = new(new Vector3(1, 2, 3), 4f);
            string json = Serializer.JsonStringify(original);
            BoundingSphere deserialized = Serializer.JsonDeserialize<BoundingSphere>(json);
            Assert.AreEqual(original.position, deserialized.position);
            Assert.AreEqual(original.radius, deserialized.radius);
        }

        [Test]
        public void RaycastHitConverterSerializeAndDeserializeSuccess()
        {
            RaycastHit original = new()
            {
                point = new Vector3(1, 2, 3),
                normal = Vector3.up,
                distance = 5f,
            };
            string json = Serializer.JsonStringify(original);
            RaycastHit deserialized = Serializer.JsonDeserialize<RaycastHit>(json);
            Assert.AreEqual(original.point, deserialized.point);
            Assert.AreEqual(original.normal, deserialized.normal);
            Assert.AreEqual(original.distance, deserialized.distance);
        }

        [Test]
        public void TouchConverterReadWrapsNotSupportedAsCorruptData()
        {
            string json = "{}";
            /*
                TouchConverter is write-only, which it reports as NotSupportedException; the Serializer wraps it
                with the original preserved as inner.
            */
            SerializationCorruptDataException ex = Assert.Throws<SerializationCorruptDataException>(
                () =>
                    Serializer.JsonDeserialize<Touch>(json)
            );
            Assert.IsTrue(ex.InnerException is NotSupportedException);
        }

        [Test]
        public void SceneConverterSerializeAndDeserializeSuccess()
        {
            Scene scene = SceneManager.GetActiveScene();
            string json = Serializer.JsonStringify(scene);
            Scene deserialized = Serializer.JsonDeserialize<Scene>(json);
            Assert.IsTrue(deserialized.IsValid());
            Assert.AreEqual(scene.name, deserialized.name);
        }

        [Test]
        public void ColorBlockConverterSerializeAndDeserializeSuccess()
        {
            UnityEngine.UI.ColorBlock original = UnityEngine.UI.ColorBlock.defaultColorBlock;
            original.normalColor = Color.cyan;
            original.highlightedColor = Color.yellow;
            original.pressedColor = Color.gray;
            original.selectedColor = Color.white;
            original.disabledColor = Color.black;
            original.colorMultiplier = 1.5f;
            original.fadeDuration = 0.2f;
            string json = Serializer.JsonStringify(original);
            UnityEngine.UI.ColorBlock deserialized =
                Serializer.JsonDeserialize<UnityEngine.UI.ColorBlock>(json);
            Assert.AreEqual(original.normalColor, deserialized.normalColor);
            Assert.AreEqual(original.highlightedColor, deserialized.highlightedColor);
            Assert.AreEqual(original.pressedColor, deserialized.pressedColor);
            Assert.AreEqual(original.selectedColor, deserialized.selectedColor);
            Assert.AreEqual(original.disabledColor, deserialized.disabledColor);
            Assert.AreEqual(original.colorMultiplier, deserialized.colorMultiplier);
            Assert.AreEqual(original.fadeDuration, deserialized.fadeDuration);
        }

        [Test]
        public void ADuplicatedJsonPropertyIsLastWinsForAHandWrittenConverter()
        {
            /*
                Match System.Text.Json last-wins duplicate-name behavior so package converters agree with
                ordinary JSON readers.
            */
            Vector2 decoded = Serializer.JsonDeserialize<Vector2>("{\"x\":4,\"x\":5,\"y\":6}");

            Assert.AreEqual(5f, decoded.x);
            Assert.AreEqual(6f, decoded.y);
        }

        [Test]
        public void ADuplicatedJsonPropertyIsLastWinsForAPlainObject()
        {
            // The framework-only path controls agreement with package converters.
            DuplicatePropertyPoco decoded = Serializer.JsonDeserialize<DuplicatePropertyPoco>(
                "{\"x\":4,\"x\":5,\"y\":6}"
            );

            Assert.AreEqual(5, decoded.X);
            Assert.AreEqual(6, decoded.Y);
        }

        private sealed class DuplicatePropertyPoco
        {
            [System.Text.Json.Serialization.JsonPropertyName("x")]
            public int X { get; set; }

            [System.Text.Json.Serialization.JsonPropertyName("y")]
            public int Y { get; set; }
        }

        private class TypeContainerForTest
        {
            public Type TypeProperty { get; set; }
            public System.Collections.Generic.List<Type> TypeList { get; set; }
        }
    }
}
