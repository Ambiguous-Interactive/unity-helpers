// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Pins the <see cref="IWProtoFormatter{T}"/> lifecycle-hook contract against a hand-written
    /// formatter shaped exactly like the ones the generator will emit into consumer assemblies.
    /// </summary>
    /// <remarks>
    /// The formatter is a nested type of the contract it serializes. That is not decoration: it is
    /// how generated code reaches <b>private</b> hook methods and private backing fields without
    /// reflection, which is what makes the whole approach work under IL2CPP -- and it has to work
    /// for a game's own types, not just this package's, so the mechanism is exercised here through
    /// public API only.
    /// </remarks>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed partial class WProtoFormatterContractTests
    {
        [Test]
        public void SerializationHooksRunInOrderAndExactlyOnce()
        {
            HookedMessage message = new(7, "alpha");
            byte[] buffer = new byte[64];

            HookedMessage.Formatter formatter = new();
            int measured = formatter.Measure(message);
            WProtoWriter writer = new(buffer);
            Assert.IsTrue(formatter.Write(ref writer, message));

            Assert.AreEqual(
                measured,
                writer.Position,
                "Measure must predict Write exactly, or every enclosing message's length prefix lies."
            );
            CollectionAssert.AreEqual(
                new[] { "before-serialization", "after-serialization" },
                message.HookLog,
                "The before hook belongs to Measure and the after hook to Write, each once."
            );
        }

        [Test]
        public void DeserializationHooksRunInOrderAndRebuildIgnoredState()
        {
            HookedMessage source = new(7, "alpha");
            byte[] buffer = new byte[64];
            HookedMessage.Formatter formatter = new();
            int measured = formatter.Measure(source);
            WProtoWriter writer = new(buffer);
            Assert.IsTrue(formatter.Write(ref writer, source));

            WProtoReader reader = new(buffer.AsSpan(0, measured));
            Assert.IsTrue(formatter.TryRead(ref reader, out HookedMessage restored));

            CollectionAssert.AreEqual(
                new[] { "before-deserialization", "after-deserialization" },
                restored.HookLog
            );
            Assert.AreEqual(7, restored.Health);
            Assert.AreEqual("alpha", restored.Label);
            Assert.AreEqual(
                "ALPHA/7",
                restored.DerivedLabel,
                "State excluded with WProtoIgnore is only ever restored by the after hook, so an "
                    + "unfired hook shows up here as a half-built object."
            );
        }

        [Test]
        public void AFailedReadDoesNotRunTheAfterDeserializationHook()
        {
            // A tag for field 1 with no varint body behind it.
            byte[] truncated = { 0x08 };
            WProtoReader reader = new(truncated);
            HookedMessage.Formatter formatter = new();

            Assert.IsFalse(formatter.TryRead(ref reader, out HookedMessage value));
            Assert.IsTrue(
                value == null,
                "A failed read must not hand back a partially populated object."
            );
            Assert.IsTrue(reader.Malformed);

            /*
                Inspect the abandoned instance; null output alone cannot prove the deserialization hook stayed
                uncalled.
            */
            Assert.IsTrue(formatter.LastAttempted != null);
            CollectionAssert.AreEqual(
                new[] { "before-deserialization" },
                formatter.LastAttempted.HookLog,
                "After-deserialization must not run on a failed read -- rebuilding derived state "
                    + "from half-written members yields a plausible wrong object."
            );
            Assert.IsTrue(formatter.LastAttempted.DerivedLabel == null);
        }

        [Test]
        public void AFieldSentWithTheWrongWireTypeIsNotDecodedAsTheDeclaredType()
        {
            // Field 1 is declared int32 (varint); this sends it as a Fixed32.
            byte[] payload = { 0x0D, 0x05, 0x08, 0x07, 0x00 };
            WProtoReader reader = new(payload);
            HookedMessage.Formatter formatter = new();

            Assert.IsTrue(formatter.TryRead(ref reader, out HookedMessage value));
            Assert.AreEqual(
                0,
                value.Health,
                "A mismatched wire type must be skipped like any unknown field, never read as the "
                    + "declared type -- otherwise a wrong-typed payload decodes to a plausible value."
            );
        }

        [Test]
        public void AStringFieldCarryingInvalidUtf8RefusesTheWholeMessage()
        {
            // Valid framing with invalid UTF-8 isolates string validation from length rejection.
            byte[] payload = { 0x12, 0x01, 0xFF };
            WProtoReader reader = new(payload);
            HookedMessage.Formatter formatter = new();

            Assert.IsFalse(formatter.TryRead(ref reader, out HookedMessage restored));
            Assert.IsTrue(restored == null);
        }

        [Test]
        public void ExplicitMemberNamesAreCarriedOnTheContractRatherThanTheWire()
        {
            FieldInfo field = typeof(HookedMessage).GetField(
                HookedMessage.HealthFieldName,
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            Assert.IsTrue(field != null);
            WProtoMemberAttribute health = (WProtoMemberAttribute)
                Attribute.GetCustomAttribute(field, typeof(WProtoMemberAttribute));

            Assert.IsTrue(health != null);
            Assert.AreEqual(1, health.Tag);
            Assert.AreEqual(
                "health",
                health.Name,
                "Name is what keeps a schema stable when the C# member is renamed."
            );

            WProtoContractAttribute contract = (WProtoContractAttribute)
                Attribute.GetCustomAttribute(
                    typeof(HookedMessage),
                    typeof(WProtoContractAttribute)
                );
            Assert.IsTrue(contract != null);
            Assert.AreEqual("player_state", contract.Name);
        }

        [Test]
        public void AFormatterLeavingNestedPayloadUnreadIsRejected()
        {
            byte[] payload = { 0x01, 0x7F };
            WProtoReader reader = new(payload);

            Assert.IsFalse(
                reader.TryReadMessage(new LeavesPayloadUnreadFormatter(), out int value)
            );
            Assert.AreEqual(0, value);
            Assert.IsTrue(reader.Malformed);
        }

        [Test]
        public void AFormatterHidingAMalformedNestedReadIsRejected()
        {
            byte[] payload = { 0x01, 0x80 };
            WProtoReader reader = new(payload);

            Assert.IsFalse(reader.TryReadMessage(new HidesMalformedReadFormatter(), out int value));
            Assert.AreEqual(0, value);
            Assert.IsTrue(reader.Malformed);
        }

        [Test]
        public void AFormatterReplacingTheNestedReaderWithDefaultIsRejected()
        {
            byte[] payload = { 0x01, 0x7F };
            WProtoReader reader = new(payload);

            Assert.IsFalse(reader.TryReadMessage(new ResetsReaderFormatter(), out int value));
            Assert.AreEqual(0, value);
            Assert.IsTrue(reader.Malformed);
        }

        [Test]
        public void AnUnreadDetachedPayloadIsRejected()
        {
            WProtoReader reader = new(Array.Empty<byte>());

            Assert.IsFalse(
                reader.TryReadMessage(
                    new byte[] { 0x7F },
                    new LeavesPayloadUnreadFormatter(),
                    out int value
                )
            );
            Assert.AreEqual(0, value);
            Assert.IsTrue(reader.Malformed);
        }

        [Test]
        public void AnUnreadSeededMergePayloadIsRejected()
        {
            WProtoReader reader = new(Array.Empty<byte>());

            Assert.IsFalse(
                reader.TryReadMessage(
                    new byte[] { 0x7F },
                    new LeavesMergePayloadUnreadFormatter(),
                    19,
                    out int value
                )
            );
            Assert.AreEqual(0, value);
            Assert.IsTrue(reader.Malformed);
        }

        [Test]
        public void AFormatterConsumingTheWholeNestedPayloadSucceeds()
        {
            byte[] payload = { 0x01, 0x2A };
            WProtoReader reader = new(payload);

            Assert.IsTrue(reader.TryReadMessage(new ConsumesPayloadFormatter(), out int value));
            Assert.AreEqual(42, value);
            Assert.IsFalse(reader.Malformed);
            Assert.IsTrue(reader.End);
        }

        [Test]
        public void AFormatterSkippingAValidUnknownNestedFieldSucceeds()
        {
            byte[] payload = { 0x02, 0x08, 0x01 };
            WProtoReader reader = new(payload);

            Assert.IsTrue(reader.TryReadMessage(new SkipsPayloadFormatter(), out int value));
            Assert.AreEqual(1, value);
            Assert.IsFalse(reader.Malformed);
            Assert.IsTrue(reader.End);
        }

        [Test]
        public void CompletedReaderOverTheSameSliceSucceeds()
        {
            byte[] backing = { 0x09, 0x01, 65, 0x09 };
            ReadOnlySpan<byte> payload = backing.AsSpan(1, 2);
            WProtoReader expected = new WProtoReader(payload);
            WProtoReader reader = new WProtoReader(payload);

            Assert.IsTrue(reader.TryReadString(out string text));
            Assert.AreEqual("A", text);
            Assert.IsTrue(WProtoReader.ReadCompleted(true, in reader, in expected));
            Assert.IsFalse(WProtoReader.ReadCompleted(false, in reader, in expected));
        }

        [Test]
        public void CompletedReaderOverADifferentOffsetOfTheSameArrayIsRejected()
        {
            byte[] backing = { 0x01, 65, 0x01, 65 };
            WProtoReader expected = new WProtoReader(backing.AsSpan(0, 2));
            WProtoReader reader = new WProtoReader(backing.AsSpan(2, 2));

            Assert.IsTrue(reader.TryReadString(out string text));
            Assert.AreEqual("A", text);
            Assert.IsFalse(WProtoReader.ReadCompleted(true, in reader, in expected));
        }

        [Test]
        public void CompletedReaderOverADifferentArrayWithTheSameBytesIsRejected()
        {
            byte[] expectedBytes = { 0x01, 65 };
            byte[] readerBytes = { 0x01, 65 };
            WProtoReader expected = new WProtoReader(expectedBytes);
            WProtoReader reader = new WProtoReader(readerBytes);

            Assert.IsTrue(reader.TryReadString(out string text));
            Assert.AreEqual("A", text);
            Assert.IsFalse(WProtoReader.ReadCompleted(true, in reader, in expected));
        }

        [Test]
        public void CompletedReaderOverALongerSliceOfTheSameArrayIsRejected()
        {
            byte[] backing = { 0x01, 65, 0x00 };
            WProtoReader expected = new WProtoReader(backing.AsSpan(0, 2));
            WProtoReader reader = new WProtoReader(backing.AsSpan(0, 3));

            Assert.IsTrue(reader.TryReadString(out string text));
            Assert.AreEqual("A", text);
            Assert.IsTrue(reader.TryReadVarint64(out ulong tail));
            Assert.AreEqual(0UL, tail);
            Assert.IsFalse(WProtoReader.ReadCompleted(true, in reader, in expected));
        }

        [Test]
        public void CompletedReaderOverTheSameEmptySliceSucceeds()
        {
            byte[] backing = { 0x01, 0x02, 0x03 };
            ReadOnlySpan<byte> payload = backing.AsSpan(1, 0);
            WProtoReader expected = new WProtoReader(payload);
            WProtoReader reader = new WProtoReader(payload);

            Assert.IsTrue(WProtoReader.ReadCompleted(true, in reader, in expected));
        }

        [Test]
        public void CompletedReaderOverDifferentEmptyOffsetsIsRejected()
        {
            byte[] backing = { 0x01, 0x02, 0x03 };
            WProtoReader expected = new WProtoReader(backing.AsSpan(1, 0));
            WProtoReader reader = new WProtoReader(backing.AsSpan(2, 0));

            Assert.IsFalse(WProtoReader.ReadCompleted(true, in reader, in expected));
        }

        [Test]
        public void CompletedReaderOverAnEmptySliceOfADifferentArrayIsRejected()
        {
            byte[] expectedBytes = { 0x01, 0x02, 0x03 };
            byte[] readerBytes = { 0x01, 0x02, 0x03 };
            WProtoReader expected = new WProtoReader(expectedBytes.AsSpan(0, 0));
            WProtoReader reader = new WProtoReader(readerBytes.AsSpan(0, 0));

            Assert.IsFalse(WProtoReader.ReadCompleted(true, in reader, in expected));
        }

        [Test]
        public void CompletedReaderOverDefaultEmptyBuffersSucceeds()
        {
            WProtoReader expected = new WProtoReader(default(ReadOnlySpan<byte>));
            WProtoReader reader = new WProtoReader(default(ReadOnlySpan<byte>));

            Assert.IsTrue(WProtoReader.ReadCompleted(true, in reader, in expected));
        }

        [Test]
        public void CompletedReaderOverDefaultVersusEmptyArrayBuffersIsRejected()
        {
            WProtoReader expected = new WProtoReader(Array.Empty<byte>());
            WProtoReader reader = new WProtoReader(default(ReadOnlySpan<byte>));

            Assert.IsFalse(WProtoReader.ReadCompleted(true, in reader, in expected));
        }

        /// <summary>
        /// A consumer-shaped contract: private state, private hooks, and a nested formatter.
        /// </summary>
        /// <remarks>
        /// <c>partial</c> because <c>[WProtoContract]</c> means "generate a formatter for me", and
        /// the generator emits it nested so it can reach these private members. The hand-written
        /// <see cref="Formatter"/> below stays: it exposes <c>LastAttempted</c> so a test can inspect
        /// the instance an abandoned read built, which generated code has no reason to surface. The
        /// generated formatter is the one registered with <c>WProtoFormatterProvider</c>; nothing
        /// here resolves through it, and every test names the formatter it means.
        /// </remarks>
        [WProtoContract(Name = "player_state")]
        internal sealed partial class HookedMessage
        {
            /// <summary>The private member's name, so the test below carries no magic string.</summary>
            internal const string HealthFieldName = nameof(_health);

            internal int Health => _health;

            internal string Label => _label;

            internal string DerivedLabel => _derivedLabel;

            internal IReadOnlyList<string> HookLog => _hookLog;

            [WProtoMember(1, Name = "health")]
            private int _health;

            [WProtoMember(2, Name = "label")]
            private string _label;

            [WProtoIgnore]
            private string _derivedLabel;

            private readonly List<string> _hookLog = new();

            internal HookedMessage() { }

            internal HookedMessage(int health, string label)
            {
                _health = health;
                _label = label;
            }

            [WProtoBeforeSerialization]
            private void OnBeforeSerialization()
            {
                _hookLog.Add("before-serialization");
            }

            [WProtoAfterSerialization]
            private void OnAfterSerialization()
            {
                _hookLog.Add("after-serialization");
            }

            [WProtoBeforeDeserialization]
            private void OnBeforeDeserialization()
            {
                _hookLog.Add("before-deserialization");
                _derivedLabel = null;
            }

            [WProtoAfterDeserialization]
            private void OnAfterDeserialization()
            {
                _hookLog.Add("after-deserialization");
                _derivedLabel = $"{_label?.ToUpperInvariant()}/{_health}";
            }

            /// <summary>
            /// Hand-written stand-in for generated code, nested so it can reach private members.
            /// </summary>
            internal sealed class Formatter : IWProtoFormatter<HookedMessage>
            {
                /// <summary>
                /// The instance the last <see cref="TryRead"/> built, kept so a test can inspect an
                /// abandoned read. Generated formatters have no reason to expose this.
                /// </summary>
                internal HookedMessage LastAttempted { get; private set; }

                public int Measure(in HookedMessage value)
                {
                    if (value == null)
                    {
                        return 0;
                    }

                    value.OnBeforeSerialization();
                    return WProtoSizes.TagSize(1)
                        + WProtoSizes.Int32Size(value._health)
                        + WProtoSizes.TagSize(2)
                        + WProtoSizes.StringSize(value._label);
                }

                public bool Write(ref WProtoWriter writer, in HookedMessage value)
                {
                    if (value == null)
                    {
                        return true;
                    }

                    bool written =
                        writer.TryWriteTag(1, WProtoWireType.Varint)
                        && writer.TryWriteInt32(value._health)
                        && writer.TryWriteTag(2, WProtoWireType.LengthDelimited)
                        && writer.TryWriteString(value._label);

                    if (!written)
                    {
                        return false;
                    }

                    value.OnAfterSerialization();
                    return true;
                }

                public bool TryRead(ref WProtoReader reader, out HookedMessage value)
                {
                    HookedMessage result = new();
                    LastAttempted = result;
                    result.OnBeforeDeserialization();

                    while (reader.TryReadTag(out int fieldNumber, out int wireType))
                    {
                        /*
                            Check wire type before interpreting a known field number, or foreign encodings
                            become plausible values.
                        */
                        switch (fieldNumber)
                        {
                            case 1 when wireType == WProtoWireType.Varint:
                            {
                                if (!reader.TryReadInt32(out result._health))
                                {
                                    value = null;
                                    return false;
                                }

                                break;
                            }
                            case 2 when wireType == WProtoWireType.LengthDelimited:
                            {
                                if (!reader.TryReadString(out result._label))
                                {
                                    value = null;
                                    return false;
                                }

                                break;
                            }
                            default:
                            {
                                if (!reader.TrySkipField(fieldNumber, wireType))
                                {
                                    value = null;
                                    return false;
                                }

                                break;
                            }
                        }
                    }

                    if (reader.Malformed)
                    {
                        value = null;
                        return false;
                    }

                    result.OnAfterDeserialization();
                    value = result;
                    return true;
                }
            }
        }

        private sealed class LeavesPayloadUnreadFormatter : IWProtoFormatter<int>
        {
            int IWProtoFormatter<int>.Measure(in int value)
            {
                return 0;
            }

            bool IWProtoFormatter<int>.Write(ref WProtoWriter writer, in int value)
            {
                return true;
            }

            bool IWProtoFormatter<int>.TryRead(ref WProtoReader reader, out int value)
            {
                value = 17;
                return true;
            }
        }

        private sealed class HidesMalformedReadFormatter : IWProtoFormatter<int>
        {
            int IWProtoFormatter<int>.Measure(in int value)
            {
                return 0;
            }

            bool IWProtoFormatter<int>.Write(ref WProtoWriter writer, in int value)
            {
                return true;
            }

            bool IWProtoFormatter<int>.TryRead(ref WProtoReader reader, out int value)
            {
                _ = reader.TryReadVarint64(out ulong _);
                value = 23;
                return true;
            }
        }

        private sealed class ResetsReaderFormatter : IWProtoFormatter<int>
        {
            int IWProtoFormatter<int>.Measure(in int value)
            {
                return 0;
            }

            bool IWProtoFormatter<int>.Write(ref WProtoWriter writer, in int value)
            {
                return true;
            }

            bool IWProtoFormatter<int>.TryRead(ref WProtoReader reader, out int value)
            {
                reader = default;
                value = 31;
                return true;
            }
        }

        private sealed class LeavesMergePayloadUnreadFormatter
            : IWProtoFormatter<int>,
                IWProtoMergeFormatter<int>
        {
            int IWProtoFormatter<int>.Measure(in int value)
            {
                return 0;
            }

            bool IWProtoFormatter<int>.Write(ref WProtoWriter writer, in int value)
            {
                return true;
            }

            bool IWProtoFormatter<int>.TryRead(ref WProtoReader reader, out int value)
            {
                value = 37;
                return true;
            }

            bool IWProtoMergeFormatter<int>.TryReadInto(
                ref WProtoReader reader,
                in int seed,
                out int value
            )
            {
                value = seed;
                return true;
            }
        }

        private sealed class ConsumesPayloadFormatter : IWProtoFormatter<int>
        {
            int IWProtoFormatter<int>.Measure(in int value)
            {
                return WProtoSizes.Varint32Size((uint)value);
            }

            bool IWProtoFormatter<int>.Write(ref WProtoWriter writer, in int value)
            {
                return writer.TryWriteVarint32((uint)value);
            }

            bool IWProtoFormatter<int>.TryRead(ref WProtoReader reader, out int value)
            {
                if (reader.TryReadVarint32(out uint raw))
                {
                    value = (int)raw;
                    return true;
                }

                value = default;
                return false;
            }
        }

        private sealed class SkipsPayloadFormatter : IWProtoFormatter<int>
        {
            int IWProtoFormatter<int>.Measure(in int value)
            {
                return 0;
            }

            bool IWProtoFormatter<int>.Write(ref WProtoWriter writer, in int value)
            {
                return true;
            }

            bool IWProtoFormatter<int>.TryRead(ref WProtoReader reader, out int value)
            {
                value = 0;
                while (reader.TryReadTag(out int fieldNumber, out int wireType))
                {
                    if (!reader.TrySkipField(fieldNumber, wireType))
                    {
                        value = default;
                        return false;
                    }

                    ++value;
                }

                return !reader.Malformed;
            }
        }
    }
}
