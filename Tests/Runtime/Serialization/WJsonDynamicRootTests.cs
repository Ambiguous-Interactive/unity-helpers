// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization;

    /// <summary>Registering one contract must not add converter probes to an unrelated save.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class WJsonDynamicRootTests
    {
        private static void AssertSelection<T>(T input, bool reuseBuffer)
        {
            JsonSerializerOptions options = new();
            ProbeFactory probe = new(options);
            options.Converters.Add(probe);
            Assert.AreEqual("\"AQID\"", Write(input, options, reuseBuffer));
            Assert.AreEqual(1, probe.ArrayProbes, typeof(T).FullName);
            Assert.AreEqual(1, probe.RootProbes, typeof(T).FullName);
            Assert.AreEqual("\"AQID\"", Write(input, options, reuseBuffer));
            Assert.AreEqual(1, probe.ArrayProbes, typeof(T).FullName);
            Assert.AreEqual(1, probe.RootProbes, typeof(T).FullName);
            Assert.IsTrue(options.IsReadOnly);
            int frozenProbes = probe.FrozenArrayProbes;
            Assert.Greater(frozenProbes, 0);
            Assert.AreEqual("\"AQID\"", Write(input, options, reuseBuffer));
            Assert.AreEqual(frozenProbes, probe.FrozenArrayProbes, typeof(T).FullName);
        }

        private static string Write<T>(T input, JsonSerializerOptions options, bool reuseBuffer)
        {
            if (!reuseBuffer)
            {
                return Encoding.UTF8.GetString(Serializer.JsonSerialize(input, options));
            }

            byte[] buffer = new byte[32];
            int count = Serializer.JsonSerialize(input, options, ref buffer);
            return Encoding.UTF8.GetString(buffer, 0, count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DynamicByteWritersSelectTheRuntimeTypeOnce(bool reuseBuffer)
        {
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonSampleSave>());
            byte[] bytes = { 1, 2, 3 };
            AssertSelection<object>(bytes, reuseBuffer);
            AssertSelection<Array>(bytes, reuseBuffer);
            AssertSelection<IList<byte>>(bytes, reuseBuffer);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DynamicByteWritersKeepTheSelectedBaseConverter(bool reuseBuffer)
        {
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonSampleSave>());
            JsonSerializerOptions options = new();
            ArrayConverter converter = new(options);
            options.Converters.Add(converter);
            object value = new byte[] { 1, 2, 3 };
            Assert.AreEqual("\"array\"", Write(value, options, reuseBuffer));
            Assert.AreEqual(1, converter.Selections);
            Assert.AreEqual(1, converter.Writes);
            Assert.AreEqual("\"array\"", Write(value, options, reuseBuffer));
            Assert.AreEqual(2, converter.Writes);
            Assert.AreEqual(1, converter.Selections);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SelectionFailurePreservesTheDeclaredRoot(bool reuseBuffer)
        {
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonSampleSave>());
            JsonSerializerOptions options = new();
            NotSupportedException error = new("Cannot select this array");
            ProbeFactory probe = new(options) { Failure = error };
            options.Converters.Add(probe);
            object value = new byte[] { 1, 2, 3 };
            SerializationCorruptDataException failure =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Write(value, options, reuseBuffer)
                );
            Assert.AreEqual(typeof(object), failure.DeclaredType);
            Assert.AreSame(error, failure.InnerException);
            Assert.AreEqual(1, probe.ArrayProbes);
        }

        private sealed class ProbeFactory : JsonConverterFactory
        {
            public int RootProbes { get; private set; }
            public int ArrayProbes { get; private set; }
            public int FrozenArrayProbes { get; private set; }
            public Exception Failure { get; set; }

            private readonly JsonSerializerOptions _options;

            public ProbeFactory(JsonSerializerOptions options)
            {
                _options = options;
            }

            public override bool CanConvert(Type typeToConvert)
            {
                // Count package type selection separately from frozen metadata lookups.
                if (_options.IsReadOnly && typeToConvert == typeof(byte[]))
                {
                    ++FrozenArrayProbes;
                }
                if (!_options.IsReadOnly && typeToConvert == typeof(byte[]))
                {
                    ++ArrayProbes;
                    if (Failure != null)
                    {
                        throw Failure;
                    }
                }
                if (!_options.IsReadOnly && typeToConvert == typeof(object))
                {
                    ++RootProbes;
                }
                return false;
            }

            public override JsonConverter CreateConverter(
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }
        }

        private sealed class ArrayConverter : JsonConverter<Array>
        {
            public int Selections { get; private set; }
            public int Writes { get; private set; }

            private readonly JsonSerializerOptions _options;

            public ArrayConverter(JsonSerializerOptions options)
            {
                _options = options;
            }

            public override bool CanConvert(Type typeToConvert)
            {
                if (typeToConvert != typeof(Array))
                {
                    return false;
                }
                if (!_options.IsReadOnly)
                {
                    ++Selections;
                }
                return true;
            }

            public override Array Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }

            public override void Write(
                Utf8JsonWriter writer,
                Array value,
                JsonSerializerOptions options
            )
            {
                ++Writes;
                writer.WriteStringValue("array");
            }
        }
    }
}
