// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using Encoding = WallstopStudios.UnityHelpers.Core.Serialization.ProtoByteCollectionEncoding;

    [TestFixture]
    [Category("Fast")]
    [Category("Serialization")]
    public sealed class ProtoByteCollectionMigrationTests
    {
        private const Encoding Raw = Encoding.RawBytes;
        private const Encoding Packed = Encoding.PackedVarints;
        private const Encoding Individual = Encoding.IndividualVarints;

        private static byte[] Read(
            bool cyclic,
            ReadOnlySpan<byte> wire,
            Encoding source,
            int expectedCapacity,
            int? expectedCount = null,
            WProtoReadLimits limits = null
        )
        {
            bool accepted = cyclic
                ? ProtoByteCollectionMigration.TryReadCyclicBuffer(
                    wire,
                    source,
                    out byte[] items,
                    out int capacity,
                    expectedCount,
                    limits
                )
                : ProtoByteCollectionMigration.TryReadDeque(
                    wire,
                    source,
                    out items,
                    out capacity,
                    expectedCount,
                    limits
                );
            Assert.AreEqual(0 < expectedCapacity, accepted);
            Assert.AreEqual(expectedCapacity, capacity);
            Assert.AreEqual(accepted, items != null);
            return items;
        }

        private static void Refuse(
            bool cyclic,
            ReadOnlySpan<byte> wire,
            Encoding source,
            int? expectedCount = null,
            WProtoReadLimits limits = null
        )
        {
            Read(cyclic, wire, source, 0, expectedCount, limits);
        }

        private static void AssertWrites<T>(T value, byte[] expected, bool force)
        {
            CollectionAssert.AreEqual(expected, Serializer.ProtoSerialize(value, force));
            byte[] storage = new byte[expected.Length + 8];
            byte[] original = storage;
            int written = Serializer.ProtoSerialize(value, ref storage, force);
            Assert.AreSame(original, storage);
            Assert.IsTrue(storage.AsSpan(0, written).SequenceEqual(expected));
            storage = Array.Empty<byte>();
            written = Serializer.ProtoSerialize(value, ref storage, force);
            Assert.IsTrue(storage.AsSpan(0, written).SequenceEqual(expected));
        }

        private static void AssertRoundTrip<T>(T value, byte[] wire)
            where T : IEnumerable<byte>
        {
            Assert.IsTrue(WProtoRootMarshalProvider.IsRegistered<T>());
            CollectionAssert.AreEqual(wire, WProtoFacade.Serialize(value));
            CollectionAssert.AreEqual(value, Serializer.ProtoDeserialize<T>(wire));
            Assert.IsTrue(Serializer.TryProtoDeserialize(wire, out T restored));
            CollectionAssert.AreEqual(value, restored);
            foreach (bool force in new[] { false, true })
            {
                AssertWrites(value, wire, force);
                AssertWrites<object>(value, wire, force);
                AssertWrites<IEnumerable<byte>>(value, wire, force);
            }
        }

        private static IEnumerable<TestCaseData> SavedRoots()
        {
            yield return new TestCaseData(
                true,
                Raw,
                new byte[] { 10, 3, 128, 1, 255, 16, 3 },
                2
            ).SetName("Bounds.Raw.CyclicBuffer");
            yield return new TestCaseData(
                false,
                Packed,
                new byte[] { 10, 5, 128, 1, 1, 255, 1, 16, 3 },
                2
            ).SetName("Bounds.Packed.Deque");
            yield return new TestCaseData(
                true,
                Individual,
                new byte[] { 8, 3, 16, 3, 24, 128, 1, 24, 1, 24, 255, 1 },
                5
            ).SetName("Bounds.Individual.CyclicBuffer");
            yield return new TestCaseData(
                false,
                Individual,
                new byte[] { 8, 128, 1, 8, 1, 8, 255, 1, 32, 3, 40, 3 },
                5
            ).SetName("Bounds.Individual.Deque");
        }

#if UNITY_EDITOR && !WALLSTOP_PROTO_ONLY
        private static void AssertBeforeRegistration<T>(T value, byte[] erased)
            where T : IEnumerable<byte>
        {
            Assert.IsTrue(WProtoRootMarshalProvider.TryGet(out IWProtoFormatter<T> root));
            try
            {
                WProtoRootMarshalProvider.Register<T>(null);
                byte[] typed = { 10, 3, 128, 1, 255, 16, 3 };
                foreach (bool force in new[] { false, true })
                {
                    AssertWrites(value, typed, force);
                    AssertWrites<object>(value, erased, force);
                    AssertWrites<IEnumerable<byte>>(value, erased, force);
                }
                CollectionAssert.AreEqual(value, Serializer.ProtoDeserialize<T>(typed));
            }
            finally
            {
                WProtoRootMarshalProvider.Register(root);
            }
        }

        [Test]
        [Parallelizable(ParallelScope.None)]
        public void LegacyWritersStillProduceTheWrappedSourceMessages()
        {
            CyclicBuffer<byte> buffer = new(3, new byte[] { 42, 128, 1, 255 });
            Deque<byte> deque = new(3);
            deque.PushBack(42);
            Assert.IsTrue(deque.TryPopFront(out _));
            deque.PushBack(128);
            deque.PushBack(1);
            deque.PushBack(255);
            AssertBeforeRegistration(
                buffer,
                new byte[] { 8, 3, 16, 3, 24, 128, 1, 24, 1, 24, 255, 1, 32, 1 }
            );
            AssertBeforeRegistration(
                deque,
                new byte[] { 8, 128, 1, 8, 1, 8, 255, 1, 16, 1, 24, 1, 32, 3, 40, 3 }
            );
        }
#endif

        [TestCase(true, TestName = "Ambiguous.CyclicBuffer.NeedsWriter")]
        [TestCase(false, TestName = "Ambiguous.Deque.NeedsWriter")]
        public void SameBytesDecodeOnlyWithTheSpecifiedWriter(bool cyclic)
        {
            byte[] wire = { 10, 2, 128, 1, 16, 3 };
            byte[] raw = Read(cyclic, wire, Raw, 3);
            CollectionAssert.AreEqual(new byte[] { 128, 1 }, raw);
            byte[] erased = cyclic
                ? new byte[] { 8, 3, 16, 2, 24, 128, 1, 24, 1, 32, 2 }
                : new byte[] { 8, 128, 1, 8, 1, 24, 2, 32, 2, 40, 3 };
            CollectionAssert.AreEqual(raw, Read(cyclic, erased, Individual, 3, 2));
            raw[0] = 0;
            CollectionAssert.AreEqual(new byte[] { 128 }, Read(cyclic, wire, Packed, 3));
            Refuse(cyclic, wire, default);
            Refuse(cyclic, wire, (Encoding)99);
            Refuse(cyclic, wire, Individual);
            Refuse(cyclic, wire, Raw, 1);
            Refuse(cyclic, wire, Packed, 2);
            Refuse(cyclic, wire, Raw, -1);
            CollectionAssert.AreEqual(new byte[] { 10, 2, 128, 1, 16, 3 }, wire);
        }

        [TestCase(true, TestName = "Migrate.CyclicBuffer.Wrapped")]
        [TestCase(false, TestName = "Migrate.Deque.Wrapped")]
        public void WrappedSavesMigrateToVerifiedGeneratedRoots(bool cyclic)
        {
            byte[] raw = { 10, 3, 128, 1, 255, 16, 3 };
            byte[] packed = { 10, 5, 128, 1, 1, 255, 1, 16, 3 };
            byte[] erased = cyclic
                ? new byte[] { 8, 3, 16, 3, 24, 128, 1, 24, 1, 24, 255, 1, 32, 1 }
                : new byte[] { 8, 128, 1, 8, 1, 8, 255, 1, 16, 1, 24, 1, 32, 3, 40, 3 };
            byte[] items = Read(cyclic, erased, Individual, 3, 3);
            CollectionAssert.AreEqual(new byte[] { 128, 1, 255 }, items);
            CollectionAssert.AreEqual(items, Read(cyclic, raw, Raw, 3, 3));
            CollectionAssert.AreEqual(items, Read(cyclic, packed, Packed, 3, 3));
            Refuse(!cyclic, erased, Individual);
            Refuse(cyclic, erased, Individual, 2);
            Refuse(cyclic, erased, Individual, 4);
            Refuse(cyclic, erased, Raw);
            Refuse(cyclic, erased, Packed);
            if (cyclic)
            {
                AssertRoundTrip(new CyclicBuffer<byte>(3, items), packed);
            }
            else
            {
                Deque<byte> deque = new(3);
                foreach (byte item in items)
                {
                    deque.PushBack(item);
                }
                AssertRoundTrip(deque, packed);
            }
        }

        [Test]
        public void PreservesEmptyAndReconcilesTypedCapacities()
        {
            CollectionAssert.IsEmpty(Read(true, new byte[] { 8, 3 }, Individual, 3));
            CollectionAssert.IsEmpty(Read(false, new byte[] { 40, 3 }, Individual, 3));
            CollectionAssert.IsEmpty(Read(false, new byte[] { 10, 0, 16, 3 }, Raw, 3));
            CollectionAssert.IsEmpty(Read(true, new byte[] { 16, 3 }, Packed, 3));
            byte[] small = { 10, 2, 1, 2, 16, 1 };
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, Read(true, small, Raw, 2));
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, Read(false, small, Packed, 2));
            byte[] large = { 16, 255, 255, 255, 255, 7 };
            CollectionAssert.IsEmpty(Read(true, large, Raw, int.MaxValue));
            CollectionAssert.IsEmpty(
                Read(false, large, Packed, SerializationCapacityLimits.MaximumRestoredCapacity)
            );
        }

        [TestCaseSource(nameof(SavedRoots))]
        public void RejectsTruncationAndLimitsBeforePublishingItems(
            bool cyclic,
            Encoding source,
            byte[] wire,
            int tags
        )
        {
            for (int length = 0; length < wire.Length; ++length)
            {
                Refuse(cyclic, wire.AsSpan(0, length), source, 3);
            }

            int size = source == Individual ? 0 : wire.Length - 4;
            int packed = source == Packed ? 3 : 0;
            WProtoReadLimits exact = new WProtoReadLimits(wire.Length, size, tags, 0, packed)
                .WithCollectionElementCount(3)
                .WithDecodedPayloadBytes(3)
                .WithTotalFieldCount(tags);
            CollectionAssert.AreEqual(
                new byte[] { 128, 1, 255 },
                Read(cyclic, wire, source, 3, 3, exact)
            );
            Refuse(
                cyclic,
                wire,
                source,
                limits: new WProtoReadLimits(maximumMessageBytes: wire.Length - 1)
            );
            Refuse(cyclic, wire, source, limits: new WProtoReadLimits(maximumFieldCount: tags - 1));
            Refuse(cyclic, wire, source, limits: exact.WithTotalFieldCount(tags - 1));
            Refuse(cyclic, wire, source, limits: exact.WithDecodedPayloadBytes(2));
            Refuse(cyclic, wire, source, limits: exact.WithCollectionElementCount(2));
            if (source != Individual)
            {
                Refuse(
                    cyclic,
                    wire,
                    source,
                    limits: new WProtoReadLimits(maximumLengthDelimitedBytes: size - 1)
                );
            }
            if (source == Packed)
            {
                Refuse(
                    cyclic,
                    wire,
                    source,
                    limits: new WProtoReadLimits(maximumPackedElementCount: 2)
                );
            }
        }

        [Test]
        public void RejectsInvalidWrapperFieldsAndOverflows()
        {
            Refuse(false, default, Packed);
            Refuse(true, default, Raw);
            Refuse(false, new byte[] { 16, 0 }, Packed);
            Refuse(true, new byte[] { 16, 1, 16, 2 }, Raw);
            Refuse(false, new byte[] { 16, 1, 0 }, Raw);
            Refuse(true, new byte[] { 16, 128, 128, 128, 128, 8 }, Packed);
            Refuse(false, new byte[] { 16, 129, 128, 128, 128, 16 }, Raw);
            Refuse(true, new byte[] { 10, 128, 128, 128, 128, 16, 16, 3 }, Raw);
            Refuse(false, new byte[] { 10, 1, 128, 16, 1 }, Packed);
            Refuse(true, new byte[] { 10, 2, 128, 2, 16, 1 }, Packed);
            Refuse(false, new byte[] { 10, 5, 129, 128, 128, 128, 16, 16, 1 }, Packed);
        }

        [Test]
        public void RejectsInvalidIndividualCountsCursorsAndValues()
        {
            Refuse(true, new byte[] { 8, 3, 16, 2, 24, 1 }, Individual);
            Refuse(false, new byte[] { 8, 1, 24, 2, 32, 2, 40, 3 }, Individual);
            Refuse(true, new byte[] { 8, 1, 16, 2, 24, 1, 24, 2 }, Individual);
            Refuse(false, new byte[] { 8, 1, 32, 1, 40, 3 }, Individual);
            Refuse(true, new byte[] { 8, 1, 32, 1 }, Individual);
            Refuse(true, new byte[] { 8, 3, 32, 1 }, Individual);
            Refuse(false, new byte[] { 8, 1, 32, 1, 40, 1, 40, 2 }, Individual);
            Refuse(true, new byte[] { 8, 3, 16, 1, 24, 128, 2 }, Individual);
            Refuse(false, new byte[] { 8, 129, 128, 128, 128, 16, 32, 1, 40, 1 }, Individual);
            Refuse(true, new byte[] { 8, 3, 16, 255, 255, 255, 255, 7 }, Individual);
            Refuse(false, new byte[] { 40, 3, 48, 1 }, Individual);
            Refuse(true, new byte[] { 8, 3, 0 }, Individual);
        }
    }
}
