// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization;
#if !SINGLE_THREADED
    using System.Threading;
    using System.Threading.Tasks;
#endif

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class JsonWriterPoolingTests
    {
        private static readonly byte[] FirstNormalBytes = Encoding.UTF8.GetBytes(
            "{\"Id\":1,\"Name\":\"first\",\"Values\":[1,2,3]}"
        );

        private static void AssertBytesEqual(byte[] expected, byte[] actual, string message)
        {
            Assert.That(actual, Is.Not.Null, message);
            Assert.That(actual.Length, Is.EqualTo(expected.Length), message);
            CollectionAssert.AreEqual(expected, actual, message);
        }

        private static byte[] CopyPrefix(byte[] buffer, int length)
        {
            byte[] result = new byte[length];
            if (0 < length)
            {
                Buffer.BlockCopy(buffer, 0, result, 0, length);
            }
            return result;
        }

        [Test]
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
        public void RepeatedSerializationAcrossAllJsonWriterOverloadsIsByteStable()
        {
            Payload first = new Payload
            {
                Id = 1,
                Name = "first",
                Values = new List<int> { 1, 2, 3 },
            };
            Payload second = new Payload
            {
                Id = -7,
                Name = "second \"quoted\" \\ \n é 中文 😀",
                Values = null,
            };
            JsonSerializerOptions normalOptions = Serializer.CreateNormalJsonOptions();
            JsonSerializerOptions fastOptions = Serializer.CreateFastJsonOptions();
            byte[] expectedSecondNormal = Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(second, normalOptions)
            );
            byte[] expectedSecondFast = Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(second, fastOptions)
            );
            byte[] refBuffer = null;
            byte[] hintBuffer = new byte[2];
            for (int round = 0; round < 3; ++round)
            {
                AssertBytesEqual(FirstNormalBytes, Serializer.JsonSerialize(first), "normal");
                AssertBytesEqual(FirstNormalBytes, Serializer.JsonSerializeFast(first), "fast");
                int written = Serializer.JsonSerialize(first, ref refBuffer);
                Assert.That(written, Is.EqualTo(FirstNormalBytes.Length));
                AssertBytesEqual(FirstNormalBytes, CopyPrefix(refBuffer, written), "normal ref");
                written = Serializer.JsonSerializeFast(first, ref refBuffer);
                Assert.That(written, Is.EqualTo(FirstNormalBytes.Length));
                AssertBytesEqual(FirstNormalBytes, CopyPrefix(refBuffer, written), "fast ref");
                byte[] optionsBuffer = null;
                written = Serializer.JsonSerialize(first, normalOptions, ref optionsBuffer);
                Assert.That(written, Is.EqualTo(FirstNormalBytes.Length));
                AssertBytesEqual(
                    FirstNormalBytes,
                    CopyPrefix(optionsBuffer, written),
                    "options ref"
                );
                written = Serializer.JsonSerialize(first, normalOptions, 128, ref hintBuffer);
                Assert.That(written, Is.EqualTo(FirstNormalBytes.Length));
                AssertBytesEqual(FirstNormalBytes, CopyPrefix(hintBuffer, written), "size hint");
                written = Serializer.JsonSerialize(second, null, 1, ref hintBuffer);
                Assert.That(written, Is.EqualTo(expectedSecondNormal.Length));
                AssertBytesEqual(
                    expectedSecondNormal,
                    CopyPrefix(hintBuffer, written),
                    "second normal"
                );
                AssertBytesEqual(
                    expectedSecondNormal,
                    Serializer.JsonSerialize(second),
                    "second bytes"
                );
                AssertBytesEqual(
                    expectedSecondFast,
                    Serializer.JsonSerializeFast(second),
                    "second fast"
                );
                byte[] fastBuffer = null;
                written = Serializer.JsonSerializeFast(second, ref fastBuffer);
                Assert.That(written, Is.EqualTo(expectedSecondFast.Length));
                AssertBytesEqual(
                    expectedSecondFast,
                    CopyPrefix(fastBuffer, written),
                    "second fast ref"
                );
                AssertBytesEqual(
                    Encoding.UTF8.GetBytes("{}"),
                    Serializer.JsonSerialize<object>(null),
                    "null object root"
                );
                AssertBytesEqual(
                    FirstNormalBytes,
                    Serializer.JsonSerialize<object>(first),
                    "boxed root"
                );
            }
        }

        [Test]
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
        public void ConverterFailureReturnsWriterAndLeavesCallerBufferUntouched()
        {
            ThrowingPayload throwing = new ThrowingPayload { Name = "bad" };
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                Converters = { new ThrowingPayloadConverter() },
            };
            Payload healthy = new Payload
            {
                Id = 5,
                Name = "ok",
                Values = new List<int> { 4, 5 },
            };
            byte[] expected = Encoding.UTF8.GetBytes("{\"Id\":5,\"Name\":\"ok\",\"Values\":[4,5]}");
            for (int attempt = 0; attempt < 3; ++attempt)
            {
                InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                    Serializer.JsonSerialize(throwing, options)
                );
                Assert.That(error.Message, Is.EqualTo(ThrowingPayloadConverter.ErrorMessage));

                byte[] existing = { 1, 2, 3 };
                error = Assert.Throws<InvalidOperationException>(() =>
                    Serializer.JsonSerialize(throwing, options, ref existing)
                );
                Assert.That(error.Message, Is.EqualTo(ThrowingPayloadConverter.ErrorMessage));
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, existing);

                existing = new byte[] { 4, 5, 6 };
                error = Assert.Throws<InvalidOperationException>(() =>
                    Serializer.JsonSerialize(throwing, options, 32, ref existing)
                );
                Assert.That(error.Message, Is.EqualTo(ThrowingPayloadConverter.ErrorMessage));
                CollectionAssert.AreEqual(new byte[] { 4, 5, 6 }, existing);

                AssertBytesEqual(expected, Serializer.JsonSerialize(healthy), "recovered normal");
                AssertBytesEqual(expected, Serializer.JsonSerializeFast(healthy), "recovered fast");
                byte[] refBuffer = null;
                int written = Serializer.JsonSerialize(healthy, ref refBuffer);
                Assert.That(written, Is.EqualTo(expected.Length));
                AssertBytesEqual(expected, CopyPrefix(refBuffer, written), "recovered ref");
                written = Serializer.JsonSerialize(healthy, null, 64, ref refBuffer);
                Assert.That(written, Is.EqualTo(expected.Length));
                AssertBytesEqual(expected, CopyPrefix(refBuffer, written), "recovered size hint");
            }
        }

        [Test]
        public void ReflectionLightOptionShapesRemainIsolatedAcrossCalls()
        {
            ParameterizedPayload payload = new ParameterizedPayload(17, "aot \"é\"\n");
            JsonSerializerOptions indentedOptions = new JsonSerializerOptions
            {
                WriteIndented = true,
            };
            string compact = Serializer.JsonStringify(payload);
            string indented = Serializer.JsonStringify(payload, indentedOptions);
            for (int round = 0; round < 3; ++round)
            {
                Assert.That(
                    Serializer.JsonStringify(payload, indentedOptions),
                    Is.EqualTo(indented)
                );
                Assert.That(Serializer.JsonStringify(payload), Is.EqualTo(compact));
                Assert.That(
                    Encoding.UTF8.GetString(Serializer.JsonSerialize(payload)),
                    Is.EqualTo(compact)
                );
            }
        }

#if !SINGLE_THREADED
        [Test]
        [WallstopStudios.UnityHelpers.Tests.Core.SkipUnderIL2CPP]
        public void ConcurrentSerializationReturnsIndependentBytesAndRecoversAfterFailure()
        {
            const int workerCount = 4;
            const int iterations = 40;
            Payload[] payloads = new Payload[workerCount];
            string[] expectedNormal = new string[workerCount];
            string[] expectedFast = new string[workerCount];
            for (int i = 0; i < workerCount; ++i)
            {
                Payload payload = new Payload
                {
                    Id = i,
                    Name = "worker-" + i,
                    Values = new List<int> { i, i + 1, i + 2 },
                };
                payloads[i] = payload;
                expectedNormal[i] = Encoding.UTF8.GetString(Serializer.JsonSerialize(payload));
                expectedFast[i] = Encoding.UTF8.GetString(Serializer.JsonSerializeFast(payload));
            }
            ThrowingPayload throwing = new ThrowingPayload { Name = "fail" };
            JsonSerializerOptions throwingOptions = new JsonSerializerOptions
            {
                Converters = { new ThrowingPayloadConverter() },
            };
            Assert.Throws<InvalidOperationException>(() =>
                Serializer.JsonSerialize(throwing, throwingOptions)
            );
            Payload recovery = new Payload { Id = 99, Name = "recovery" };
            string expectedRecovery = Encoding.UTF8.GetString(Serializer.JsonSerialize(recovery));
            int[] mismatches = new int[workerCount];
            int[] unexpected = new int[workerCount];
            Barrier barrier = new Barrier(workerCount);
            Task[] tasks = new Task[workerCount];
            for (int worker = 0; worker < workerCount; ++worker)
            {
                int index = worker;
                tasks[worker] = Task.Run(() =>
                {
                    try
                    {
                        barrier.SignalAndWait();
                        byte[] buffer = new byte[8];
                        for (int iteration = 0; iteration < iterations; ++iteration)
                        {
                            int written = Serializer.JsonSerialize(payloads[index], ref buffer);
                            if (
                                !string.Equals(
                                    Encoding.UTF8.GetString(buffer, 0, written),
                                    expectedNormal[index],
                                    StringComparison.Ordinal
                                )
                            )
                            {
                                ++mismatches[index];
                            }
                            written = Serializer.JsonSerializeFast(payloads[index], ref buffer);
                            if (
                                !string.Equals(
                                    Encoding.UTF8.GetString(buffer, 0, written),
                                    expectedFast[index],
                                    StringComparison.Ordinal
                                )
                            )
                            {
                                ++mismatches[index];
                            }
                            if (iteration % 8 == 0)
                            {
                                try
                                {
                                    Serializer.JsonSerialize(throwing, throwingOptions);
                                    ++unexpected[index];
                                }
                                catch (InvalidOperationException error)
                                {
                                    if (
                                        !string.Equals(
                                            error.Message,
                                            ThrowingPayloadConverter.ErrorMessage,
                                            StringComparison.Ordinal
                                        )
                                    )
                                    {
                                        ++unexpected[index];
                                    }
                                }
                                string recovered = Encoding.UTF8.GetString(
                                    Serializer.JsonSerialize(recovery)
                                );
                                if (
                                    !string.Equals(
                                        recovered,
                                        expectedRecovery,
                                        StringComparison.Ordinal
                                    )
                                )
                                {
                                    ++mismatches[index];
                                }
                            }
                        }
                    }
                    catch
                    {
                        ++unexpected[index];
                    }
                });
            }
            Task.WaitAll(tasks);
            for (int worker = 0; worker < workerCount; ++worker)
            {
                Assert.That(mismatches[worker], Is.Zero, "worker " + worker + " mismatch");
                Assert.That(unexpected[worker], Is.Zero, "worker " + worker + " unexpected error");
            }
        }
#endif

        private sealed class Payload
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public List<int> Values { get; set; }
        }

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

        private sealed class ThrowingPayload
        {
            public string Name { get; set; }
        }

        private sealed class ThrowingPayloadConverter : JsonConverter<ThrowingPayload>
        {
            public const string ErrorMessage = "converter boom";

            public override ThrowingPayload Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return null;
            }

            public override void Write(
                Utf8JsonWriter writer,
                ThrowingPayload value,
                JsonSerializerOptions options
            )
            {
                writer.WriteStartObject();
                writer.WriteString("partial", value.Name);
                throw new InvalidOperationException(ErrorMessage);
            }
        }
    }
}
