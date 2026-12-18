// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Globalization;
    using System.Text;
    using System.Text.Encodings.Web;
    using System.Text.Json;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Utils;
#if !SINGLE_THREADED
    using System.Threading;
    using System.Threading.Tasks;
#endif

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class JsonWriterPoolContractTests
    {
        private static byte[] WriteObject(bool indented, JavaScriptEncoder encoder, string value)
        {
            using PooledResource<PooledArrayBufferWriter> bufferLease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter buffer);
            using PooledResource<Utf8JsonWriter> writerLease = Serializer.RentJsonWriter(
                indented,
                encoder,
                out Utf8JsonWriter writer
            );
            writer.Reset(buffer);
            writer.WriteStartObject();
            writer.WriteString("Name", value);
            writer.WriteEndObject();
            writer.Flush();
            return buffer.WrittenSpan.ToArray();
        }

        private static string IndentedObject(string property, string value)
        {
            return "{"
                + Environment.NewLine
                + "  \""
                + property
                + "\": "
                + value
                + Environment.NewLine
                + "}";
        }

        private static void AssertJson(byte[] bytes, string expected)
        {
            Assert.That(Encoding.UTF8.GetString(bytes), Is.EqualTo(expected));
        }

        private static void AssertFailureReturnsWriter(
            bool indented,
            JavaScriptEncoder encoder,
            string expected
        )
        {
            using (
                PooledResource<PooledArrayBufferWriter> bufferLease = PooledArrayBufferWriter.Rent(
                    out PooledArrayBufferWriter buffer
                )
            )
            {
                Assert.Throws<InvalidOperationException>(() =>
                {
                    using PooledResource<Utf8JsonWriter> writerLease = Serializer.RentJsonWriter(
                        indented,
                        encoder,
                        out Utf8JsonWriter writer
                    );
                    writer.Reset(buffer);
                    writer.WriteStartObject();
                    writer.WriteString("Partial", "x");
                    writer.Flush();
                    throw new InvalidOperationException("writer failure");
                });
            }
            AssertJson(WriteObject(indented, encoder, "ok"), expected);
        }

        [Test]
        public void RentJsonWriterHonorsShapeOutputAndBoundsPools()
        {
            AssertJson(WriteObject(false, null, "é"), "{\"Name\":\"\\u00E9\"}");
            AssertJson(WriteObject(true, null, "é"), IndentedObject("Name", "\"\\u00E9\""));
            AssertJson(
                WriteObject(false, JavaScriptEncoder.UnsafeRelaxedJsonEscaping, "é"),
                "{\"Name\":\"é\"}"
            );
            AssertJson(
                WriteObject(true, JavaScriptEncoder.UnsafeRelaxedJsonEscaping, "é"),
                IndentedObject("Name", "\"é\"")
            );
            AssertJson(
                WriteObject(false, JavaScriptEncoder.Default, "é"),
                "{\"Name\":\"\\u00E9\"}"
            );
            AssertJson(
                WriteObject(true, JavaScriptEncoder.Default, "é"),
                IndentedObject("Name", "\"\\u00E9\"")
            );
            Assert.That(
                Serializer.CustomJsonWriterPools.Count,
                Is.EqualTo(Serializer.MaxCustomJsonWriterOptionShapes)
            );
        }

        [Test]
        public void FailedWritesReturnWritersForDefaultAndCustomShapes()
        {
            AssertFailureReturnsWriter(false, null, "{\"Name\":\"ok\"}");
            AssertFailureReturnsWriter(
                true,
                JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                IndentedObject("Name", "\"ok\"")
            );
        }

        [Test]
        public void ParameterizedPayloadUsesExpectedJsonAcrossBackends()
        {
            ParameterizedPayload payload = new(17, "é");
            Assert.That(
                Serializer.JsonStringify(payload),
                Is.EqualTo("{\"Id\":17,\"Name\":\"\\u00E9\"}")
            );
            Assert.That(
                Serializer.JsonStringify(
                    payload,
                    new JsonSerializerOptions { WriteIndented = true }
                ),
                Is.EqualTo(
                    "{"
                        + Environment.NewLine
                        + "  \"Id\": 17,"
                        + Environment.NewLine
                        + "  \"Name\": \"\\u00E9\""
                        + Environment.NewLine
                        + "}"
                )
            );
            Assert.That(
                Serializer.JsonStringify(
                    payload,
                    new JsonSerializerOptions
                    {
                        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                    }
                ),
                Is.EqualTo("{\"Id\":17,\"Name\":\"é\"}")
            );
            AssertJson(Serializer.JsonSerialize(payload), "{\"Id\":17,\"Name\":\"\\u00E9\"}");
        }

#if !SINGLE_THREADED
        [Test]
        public void ConcurrentWriterRentsKeepShapesIsolated()
        {
            const int workerCount = 4;
            const int iterations = 25;
            int[] failures = new int[workerCount];
            Barrier barrier = new(workerCount);
            Task[] tasks = new Task[workerCount];
            for (int worker = 0; worker < workerCount; ++worker)
            {
                int index = worker;
                tasks[worker] = Task.Run(() =>
                {
                    try
                    {
                        barrier.SignalAndWait();
                        for (int iteration = 0; iteration < iterations; ++iteration)
                        {
                            bool indented = (index + iteration) % 2 == 0;
                            JavaScriptEncoder encoder =
                                (index + iteration) % 3 == 0
                                    ? null
                                    : (
                                        indented
                                            ? JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                                            : JavaScriptEncoder.Default
                                    );
                            string value =
                                "value-" + iteration.ToString(CultureInfo.InvariantCulture);
                            string expected = indented
                                ? "{"
                                    + Environment.NewLine
                                    + "  \"Name\": \""
                                    + value
                                    + "\""
                                    + Environment.NewLine
                                    + "}"
                                : "{\"Name\":\"" + value + "\"}";
                            if (
                                !string.Equals(
                                    Encoding.UTF8.GetString(WriteObject(indented, encoder, value)),
                                    expected,
                                    StringComparison.Ordinal
                                )
                            )
                            {
                                ++failures[index];
                            }
                        }
                    }
                    catch
                    {
                        ++failures[index];
                    }
                });
            }
            Task.WaitAll(tasks);
            for (int worker = 0; worker < workerCount; ++worker)
            {
                Assert.That(failures[worker], Is.Zero, "worker " + worker + " mismatches");
            }
        }
#endif

        private sealed class ParameterizedPayload
        {
            public int Id { get; }
            public string Name { get; }

            public ParameterizedPayload(int id, string name)
            {
                Id = id;
                Name = name;
            }
        }
    }
}
