// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Buffers;
    using System.Text;
    using System.Text.Json;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>
    /// Compares generated JSON code with System.Text.Json's reflection path.
    /// </summary>
    /// <remarks>
    /// Compare the values, bytes and failures, and count how often generated code answers.
    /// A shape too close to the write depth limit must decline before any getter runs.
    /// </remarks>
    [TestFixture]
    public sealed class JsonContractDifferentialTests
    {
        private const int Rounds = 500;

        private const int PayloadsPerRound = 8;

        private static readonly Type[] Shapes =
        {
            typeof(JsonScalars),
            typeof(JsonPoint),
            typeof(JsonLeaf),
            typeof(JsonContainers),
            typeof(JsonAccess),
            typeof(JsonNothing),
            typeof(JsonOrdered),
            typeof(JsonDeep),
        };

        private static byte[] Write(
            JsonSerializerOptions options,
            bool asText,
            Func<Utf8JsonWriter, bool> write
        )
        {
            ArrayBufferWriter<byte> buffer = new ArrayBufferWriter<byte>();
            using Utf8JsonWriter writer = new Utf8JsonWriter(
                buffer,
                new JsonWriterOptions
                {
                    SkipValidation = true,
                    Indented = asText && options.WriteIndented,
                    Encoder = asText ? options.Encoder : null,
                }
            );
            if (!write(writer))
            {
                return null;
            }

            writer.Flush();
            return buffer.WrittenSpan.ToArray();
        }

        private static bool IsUtf8(byte[] payload)
        {
            return payload
                .AsSpan()
                .SequenceEqual(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(payload)));
        }

        /// <summary>Returns the error of the reflection path, or <c>null</c>.</summary>
        private static Exception Reference(
            byte[] payload,
            Type type,
            JsonSerializerOptions options,
            out object value
        )
        {
            value = null;
            try
            {
                value = JsonSerializer.Deserialize(payload, type, options);
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        private static void AssertSameRead(
            byte[] payload,
            Type type,
            JsonSerializerOptions options,
            WJsonCodec codec,
            string context,
            ref int valid,
            ref int served
        )
        {
            Exception error = Reference(payload, type, options, out object expected);
            object actual;
            bool answered;
            try
            {
                answered = WJsonCodecs.TryRead(payload, codec, options, out actual);
            }
            catch (Exception generated)
            {
                Assert.IsTrue(
                    error != null,
                    "{0}: {1}\n{2}",
                    context,
                    generated,
                    Encoding.UTF8.GetString(payload)
                );
                Assert.AreEqual(error.GetType(), generated.GetType(), "{0}: {1}", context, error);
                if (!(error is JsonException))
                {
                    Assert.AreEqual(error.Message, generated.Message, context);
                }
                return;
            }
            if (error != null)
            {
                Assert.IsFalse(
                    answered,
                    "{0}: generated code accepted what reflection rejects with {1}\n{2}",
                    context,
                    error.Message,
                    Encoding.UTF8.GetString(payload)
                );
                return;
            }

            ++valid;
            if (!answered)
            {
                // Matching a name without regard to case is left to reflection when it is not UTF-8.
                Assert.IsFalse(
                    IsUtf8(payload),
                    "{0}: generated code refused a payload that it can read\n{1}",
                    context,
                    Encoding.UTF8.GetString(payload)
                );
                return;
            }

            ++served;
            Assert.AreEqual(
                JsonGraph.Describe(expected),
                JsonGraph.Describe(actual),
                "{0}\n{1}",
                context,
                Encoding.UTF8.GetString(payload)
            );
        }

        [Test]
        public void ReadOracleComparesThrowingSetters()
        {
            JsonSerializerOptions options = new JsonSerializerOptions();
            WJsonCodec codec = WJsonCodecs.Build(typeof(JsonOrdered), options);
            int valid = 0;
            int served = 0;
            AssertSameRead(
                Encoding.UTF8.GetBytes("{\"B\":13}"),
                typeof(JsonOrdered),
                options,
                codec,
                nameof(JsonOrdered),
                ref valid,
                ref served
            );
            Assert.AreEqual(0, valid);
            Assert.AreEqual(0, served);
        }

        [Test]
        public void ReadsMatchReflection([ValueSource(nameof(Shapes))] Type type)
        {
            int valid = 0;
            int served = 0;
            for (int round = 0; round < Rounds; ++round)
            {
                Random random = new Random(round);
                JsonSerializerOptions options = JsonOptionsVariants.Served(random);
                byte[] payload;
                try
                {
                    payload = JsonSerializer.SerializeToUtf8Bytes(
                        JsonGraph.Fill(Activator.CreateInstance(type), random),
                        type,
                        options
                    );
                }
                catch (Exception)
                {
                    // A depth limit or a non-finite number that these options do not write.
                    options.MakeReadOnly(populateMissingResolver: true);
                    payload = Encoding.UTF8.GetBytes("{}");
                }

                WJsonCodec codec = WJsonCodecs.Build(type, options);
                Assert.IsTrue(codec != null, "round {0}: no codec", round);
                string context = "round " + round;
                AssertSameRead(payload, type, options, codec, context, ref valid, ref served);
                using JsonDocument document = JsonDocument.Parse(payload);
                for (int index = 0; index < PayloadsPerRound; ++index)
                {
                    int rarity = 2 << (index % 6);
                    byte[] noisy = Encoding.UTF8.GetBytes(
                        JsonPayloadNoise.Rewrite(document.RootElement, random, rarity)
                    );
                    AssertSameRead(noisy, type, options, codec, context, ref valid, ref served);
                    byte[] corrupt = JsonPayloadNoise.Corrupt(noisy, random);
                    AssertSameRead(corrupt, type, options, codec, context, ref valid, ref served);
                }
            }

            TestContext.WriteLine("valid {0}, served {1}", valid, served);
            Assert.That(served, Is.GreaterThan(Rounds));
        }

        [Test]
        public void WritesMatchReflection([ValueSource(nameof(Shapes))] Type type)
        {
            int valid = 0;
            int served = 0;
            for (int round = 0; round < Rounds * 4; ++round)
            {
                Random random = new Random(round);
                JsonSerializerOptions options = JsonOptionsVariants.Served(random);
                object value = JsonGraph.Fill(Activator.CreateInstance(type), random);
                bool asText = random.Next(2) == 0;
                byte[] expected = null;
                Exception failure = null;
                try
                {
                    expected = Write(options, asText, writer =>
                    {
                        JsonSerializer.Serialize(writer, value, type, options);
                        return true;
                    });
                }
                catch (Exception error)
                {
                    failure = error;
                    options.MakeReadOnly(populateMissingResolver: true);
                }

                WJsonCodec codec = WJsonCodecs.Build(type, options);
                Assert.IsTrue(codec != null, "round {0}: no codec", round);
                byte[] actual;
                try
                {
                    actual = Write(options, asText, writer =>
                        WJsonCodecs.TryWrite(writer, value, codec, options)
                    );
                }
                catch (Exception error)
                {
                    Assert.IsTrue(failure != null, "round {0}: {1}", round, error);
                    Assert.AreEqual(failure.GetType(), error.GetType(), "round {0}", round);
                    continue;
                }
                if (expected == null)
                {
                    Assert.IsTrue(actual == null, "round {0}: reflection refuses the value", round);
                    continue;
                }

                ++valid;
                if (actual != null)
                {
                    ++served;
                    Assert.AreEqual(
                        Encoding.UTF8.GetString(expected),
                        Encoding.UTF8.GetString(actual),
                        "round {0}",
                        round
                    );
                }
            }

            TestContext.WriteLine("valid {0}, served {1}", valid, served);
            Assert.That(served, Is.GreaterThan(Rounds));
            Assert.That(served, Is.GreaterThan(valid * 9 / 10));
        }

        [Test]
        public void RefusedOptionsGetNoCodec([ValueSource(nameof(Shapes))] Type type)
        {
            for (int round = 0; round < Rounds / 10; ++round)
            {
                JsonSerializerOptions options = JsonOptionsVariants.Refused(new Random(round));
                Assert.IsTrue(WJsonCodecs.Build(type, options) == null, "round {0}", round);
            }
        }
    }
}
