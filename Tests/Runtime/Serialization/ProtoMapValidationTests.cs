// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    [TestFixture]
    [Category("Fast")]
    [Category("Serialization")]
    public sealed class ProtoMapValidationTests
    {
        private static byte[] Bytes(string hex)
        {
            byte[] bytes = new byte[hex.Length / 2];
            for (int index = 0; index < bytes.Length; ++index)
            {
                bytes[index] = Convert.ToByte(hex.Substring(index * 2, 2), 16);
            }
            return bytes;
        }

        [TestCase("0A050A01FF10010A050A01FE1002", TestName = "Reject.CollidingKeys")]
        [TestCase("0A070A03EFBFBD10010A050A01FE1002", TestName = "Reject.ValidThenDamaged")]
        [TestCase("0A060A01FF0A0161", TestName = "Reject.HiddenByLaterKey")]
        [TestCase("0A060A01610A01FF", TestName = "Reject.LastKey")]
        [TestCase("0A060A02C0AF1001", TestName = "Reject.Overlong")]
        [TestCase("0A060A02E2821001", TestName = "Reject.PartialCharacter")]
        [TestCase("0A070A03EDA0801001", TestName = "Reject.Surrogate")]
        [TestCase("0A080A04F49080801001", TestName = "Reject.OutsideUnicode")]
        [TestCase("0801", TestName = "Reject.WrongMapWire")]
        [TestCase("0B0A01610C", TestName = "Reject.GroupMap")]
        [TestCase("0A020B0C", TestName = "Reject.GroupKey")]
        [TestCase("0A020801", TestName = "Reject.NumberKey")]
        [TestCase("0A000A020A01", TestName = "Reject.KeyPastEntry")]
        [TestCase("0A000A01", TestName = "Reject.TruncatedEntry")]
        [TestCase("0A00FFFFFFFFFF01", TestName = "Reject.TagOverflow")]
        [TestCase("0AFFFFFFFF07", TestName = "Reject.HugeLength")]
        [TestCase("0A0100", TestName = "Reject.ZeroEntryTag")]
        [TestCase("0A0000", TestName = "Reject.ZeroRootTag")]
        [TestCase("0A000C", TestName = "Reject.UnmatchedEndGroup")]
        [TestCase("0A001B24", TestName = "Reject.MismatchedGroup")]
        [TestCase("0A001A03FF", TestName = "Reject.TruncatedUnknown")]
        [TestCase("0A021201", TestName = "Reject.TruncatedValue")]
        public void DamagedKeysAndFramingFailEvenWhenTheMapIsOptional(string hex)
        {
            byte[] payload = Bytes(hex);
            Assert.IsFalse(ProtoMapValidation.HasValidStringKeys(payload, 1));
            Assert.IsFalse(ProtoMapValidation.HasValidStringKeysAndValues(payload, 1));
            Assert.IsFalse(
                ProtoMapValidation.HasValidStringKeys(payload, 1, allowMissingMap: true)
            );
            Assert.IsFalse(
                ProtoMapValidation.HasValidStringKeysAndValues(payload, 1, allowMissingMap: true)
            );
            CollectionAssert.AreEqual(Bytes(hex), payload);
        }

        [TestCase("0A050A01611001", TestName = "Value.Number")]
        [TestCase("0A021314", TestName = "Value.Group")]
        [TestCase("0A090A01611201FF1A01FF", TestName = "Value.OpaqueBytes")]
        [TestCase("0A061201FF120161", TestName = "Value.InvalidThenValid")]
        [TestCase("0A061201611201FF", TestName = "Value.ValidThenInvalid")]
        [TestCase("0A041202C0AF", TestName = "Value.Overlong")]
        public void ValuesAreOpaqueUnlessTheCallerSelectsStringValues(string hex)
        {
            byte[] payload = Bytes(hex);
            Assert.IsTrue(ProtoMapValidation.HasValidStringKeys(payload, 1));
            Assert.IsFalse(ProtoMapValidation.HasValidStringKeysAndValues(payload, 1));
            CollectionAssert.AreEqual(Bytes(hex), payload);
        }

        [TestCase("0A00", TestName = "Accept.OmittedDefaults")]
        [TestCase("0A040A001200", TestName = "Accept.EmptyStrings")]
        [TestCase("0A061201760A016B", TestName = "Accept.ReversedOrder")]
        [TestCase("0A051A03FFFE80", TestName = "Accept.UnknownEntryBytes")]
        [TestCase("130A01FF140A051B0A01FF1C", TestName = "Accept.UnknownGroups")]
        [TestCase("0A0B0A03EFBFBD1204F09F8CB1", TestName = "Accept.ReplacementAndUnicode")]
        public void StandardEntriesAndUnknownFieldsPassBothChecks(string hex)
        {
            byte[] payload = Bytes(hex);
            Assert.IsTrue(ProtoMapValidation.HasValidStringKeys(payload, 1));
            Assert.IsTrue(ProtoMapValidation.HasValidStringKeysAndValues(payload, 1));
            CollectionAssert.AreEqual(Bytes(hex), payload);
        }

        [TestCase(int.MinValue)]
        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(19000)]
        [TestCase(19999)]
        [TestCase(WProtoWireType.MaxFieldNumber + 1)]
        [TestCase(int.MaxValue)]
        public void InvalidFieldNumbersFailEvenWhenTheMapIsOptional(int fieldNumber)
        {
            byte[] payload = Bytes("0A00");
            Assert.IsFalse(
                ProtoMapValidation.HasValidStringKeys(payload, fieldNumber, allowMissingMap: true)
            );
            Assert.IsFalse(
                ProtoMapValidation.HasValidStringKeysAndValues(
                    payload,
                    fieldNumber,
                    allowMissingMap: true
                )
            );
        }

        [TestCase(18999, "BAA30900")]
        [TestCase(20000, "82E20900")]
        [TestCase(WProtoWireType.MaxFieldNumber, "FAFFFFFF0F00")]
        public void ValidFieldNumberBoundariesMatchTheirTags(int fieldNumber, string hex)
        {
            byte[] payload = Bytes(hex);
            Assert.IsTrue(ProtoMapValidation.HasValidStringKeys(payload, fieldNumber));
            Assert.IsTrue(ProtoMapValidation.HasValidStringKeysAndValues(payload, fieldNumber));
        }

        [Test]
        public void MissingFieldsRequireExplicitPermissionAndNullInputAlwaysFails()
        {
            Assert.IsFalse(ProtoMapValidation.HasValidStringKeys(null, 1, allowMissingMap: true));
            Assert.IsFalse(
                ProtoMapValidation.HasValidStringKeysAndValues(null, 1, allowMissingMap: true)
            );
            byte[] twoMaps = Bytes("0A030A016112030A01FF");
            Assert.IsTrue(ProtoMapValidation.HasValidStringKeysAndValues(twoMaps, 1));
            Assert.IsFalse(ProtoMapValidation.HasValidStringKeys(twoMaps, 2));
            foreach (byte[] payload in new[] { Array.Empty<byte>(), twoMaps })
            {
                Assert.IsFalse(ProtoMapValidation.HasValidStringKeys(payload, 3));
                Assert.IsFalse(ProtoMapValidation.HasValidStringKeysAndValues(payload, 3));
                Assert.IsTrue(
                    ProtoMapValidation.HasValidStringKeys(payload, 3, allowMissingMap: true)
                );
                Assert.IsTrue(
                    ProtoMapValidation.HasValidStringKeysAndValues(
                        payload,
                        3,
                        allowMissingMap: true
                    )
                );
            }
        }

        [Test]
        public void EveryEntryIsCheckedAcrossLargeRepeatedMaps()
        {
            const int EntryCount = 10000;
            byte[] entry = Bytes("0A030A0161");
            byte[] payload = new byte[entry.Length * EntryCount];
            for (int offset = 0; offset < payload.Length; offset += entry.Length)
            {
                entry.CopyTo(payload, offset);
            }
            Assert.IsTrue(ProtoMapValidation.HasValidStringKeysAndValues(payload, 1));
            payload[payload.Length - 1] = 0xFF;
            Assert.IsFalse(ProtoMapValidation.HasValidStringKeys(payload, 1));
        }

        [Test]
        public void RepeatedValidKeysKeepTheLastValueOnBothPublicReads()
        {
            byte[] payload = Bytes("0A070A03EFBFBD10010A070A03EFBFBD1002");
            Assert.IsTrue(ProtoMapValidation.HasValidStringKeys(payload, 1));
            Assert.IsTrue(Serializer.TryProtoDeserialize(payload, out ProtoBenchmarkMap restored));
            ProtoBenchmarkMap direct = Serializer.ProtoDeserialize<ProtoBenchmarkMap>(payload);
            foreach (ProtoBenchmarkMap result in new[] { restored, direct })
            {
                Assert.AreEqual(1, result.Value.Count);
                Assert.IsTrue(result.Value.TryGetValue("\uFFFD", out int value));
                Assert.AreEqual(2, value);
            }
        }

#if !ENABLE_IL2CPP
        [Test]
        public void LegacyInterfaceAndConcreteWritersKeepTheirExistingLayout()
        {
            LegacyCatalog original = new()
            {
                Labels =
                {
                    { string.Empty, string.Empty },
                    { "\uFFFD", "valid" },
                    { "é", "e\u0301" },
                    { "e\u0301", "é" },
                    { "tea", "\U0001F331" },
                },
            };
            Assert.IsFalse(WProtoFormatterProvider.TryGet<LegacyCatalog>(out _));
            ICatalog erased = original;
            byte[] concrete = Serializer.ProtoSerialize(original);
            byte[][] writes =
            {
                concrete,
                Serializer.ProtoSerialize(erased),
                Serializer.ProtoSerialize(erased, forceRuntimeType: true),
            };
            foreach (byte[] bytes in writes)
            {
                Assert.IsTrue(ProtoMapValidation.HasValidStringKeysAndValues(bytes, 3));
                Assert.IsTrue(Serializer.TryProtoDeserialize(bytes, out LegacyCatalog restored));
                LegacyCatalog direct = Serializer.ProtoDeserialize<LegacyCatalog>(bytes);
                CollectionAssert.AreEquivalent(original.Labels, restored.Labels);
                CollectionAssert.AreEquivalent(original.Labels, direct.Labels);
                CollectionAssert.AreEqual(concrete, bytes);
            }
        }

        private interface ICatalog
        {
            Dictionary<string, string> Labels { get; }
        }

        [ProtoBuf.ProtoContract]
        private sealed class LegacyCatalog : ICatalog
        {
            public Dictionary<string, string> Labels => _labels;

            [ProtoBuf.ProtoMember(3)]
            private Dictionary<string, string> _labels = new();
        }
#endif
    }
}
