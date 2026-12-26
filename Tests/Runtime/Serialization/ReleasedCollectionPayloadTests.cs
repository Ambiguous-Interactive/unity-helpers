// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>
    /// Protobuf saves that released versions wrote must load with the same content.
    /// </summary>
    /// <remarks>
    /// The bytes were written by the released packages. Versions up to 3.3.0 share one layout, 3.4.0
    /// to 3.7.2 share the current layout without packing, and 3.8.0 packs the elements.
    /// </remarks>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class ReleasedCollectionPayloadTests
    {
        private static IEnumerable<TestCaseData> IntBufferPayloads()
        {
            int[] none = Array.Empty<int>();
            yield return Payload("3.0.0.Empty", "08 04", 4, none);
            yield return Payload("3.3.0.Empty", "08 04", 4, none);
            yield return Payload("3.4.0.Empty", "10 04", 4, none);
            yield return Payload("3.5.0.Empty", "10 04", 4, none);
            yield return Payload("3.8.0.Empty", "10 04", 4, none);

            int[] partial = { 1, 2 };
            yield return Payload("3.0.0.Partial", "08 04 10 02 18 01 18 02 20 02", 4, partial);
            yield return Payload("3.3.0.Partial", "08 04 10 02 18 01 18 02 20 02", 4, partial);
            yield return Payload("3.4.0.Partial", "08 01 08 02 10 04", 4, partial);
            yield return Payload("3.5.0.Partial", "08 01 08 02 10 04", 4, partial);
            yield return Payload("3.8.0.Partial", "0a 02 01 02 10 04", 4, partial);

            int[] full = { 1, 2, 3 };
            yield return Payload("3.0.0.Full", "08 03 10 03 18 01 18 02 18 03", 3, full);
            yield return Payload("3.3.0.Full", "08 03 10 03 18 01 18 02 18 03", 3, full);
            yield return Payload("3.4.0.Full", "08 01 08 02 08 03 10 03", 3, full);
            yield return Payload("3.5.0.Full", "08 01 08 02 08 03 10 03", 3, full);
            yield return Payload("3.8.0.Full", "0a 03 01 02 03 10 03", 3, full);

            int[] wrapped = { 3, 4, 5 };
            yield return Payload(
                "3.0.0.Wrapped",
                "08 03 10 03 18 03 18 04 18 05 20 02",
                3,
                wrapped
            );
            yield return Payload(
                "3.3.0.Wrapped",
                "08 03 10 03 18 03 18 04 18 05 20 02",
                3,
                wrapped
            );
            yield return Payload("3.4.0.Wrapped", "08 03 08 04 08 05 10 03", 3, wrapped);
            yield return Payload("3.5.0.Wrapped", "08 03 08 04 08 05 10 03", 3, wrapped);
            yield return Payload("3.8.0.Wrapped", "0a 03 03 04 05 10 03", 3, wrapped);

            int[] zeros = { 0, 0 };
            yield return Payload("3.3.0.Zeros", "08 03 10 02 18 00 18 00 20 02", 3, zeros);
            yield return Payload("3.4.0.Zeros", "08 00 08 00 10 03", 3, zeros);
            yield return Payload("3.8.0.Zeros", "0a 02 00 00 10 03", 3, zeros);
        }

        private static IEnumerable<TestCaseData> StringBufferPayloads()
        {
            string[] entries = { string.Empty, "c", "d" };
            yield return Payload(
                "3.0.0.Strings",
                "08 03 10 03 1a 00 1a 01 63 1a 01 64 20 01",
                3,
                entries
            );
            yield return Payload(
                "3.3.0.Strings",
                "08 03 10 03 1a 00 1a 01 63 1a 01 64 20 01",
                3,
                entries
            );
            yield return Payload("3.4.0.Strings", "0a 00 0a 01 63 0a 01 64 10 03", 3, entries);
            yield return Payload("3.8.0.Strings", "0a 00 0a 01 63 0a 01 64 10 03", 3, entries);
        }

        private static IEnumerable<TestCaseData> VectorBufferPayloads()
        {
            const string Released =
                "08 03 10 02 1a 0f 0d 00 00 80 3f 15 00 00 80 3f 1d 00 00 80 3f 1a 00 20 02";
            const string Current = "0a 0f 0d 00 00 80 3f 15 00 00 80 3f 1d 00 00 80 3f 0a 00 10 03";
            Vector3[] entries = { Vector3.one, Vector3.zero };
            yield return Payload("3.0.0.Vectors", Released, 3, entries);
            yield return Payload("3.3.0.Vectors", Released, 3, entries);
            yield return Payload("3.4.0.Vectors", Current, 3, entries);
            yield return Payload("3.5.0.Vectors", Current, 3, entries);
            yield return Payload("3.8.0.Vectors", Current, 3, entries);
        }

        private static IEnumerable<TestCaseData> SparseSetPayloads()
        {
            const string ReleasedEmpty =
                "08 00 08 00 08 00 08 00 08 00 08 00 08 00 08 00 08 00 08 00 "
                + "10 00 10 00 10 00 10 00 10 00 10 00 10 00 10 00 10 00 10 00";
            const string ReleasedPartial =
                "08 01 08 00 08 00 08 00 08 00 08 00 08 00 08 00 08 00 08 00 "
                + "10 05 10 00 10 05 10 00 10 00 10 00 10 00 10 00 10 00 10 00 18 02";
            const string ReleasedFull =
                "08 01 08 02 08 03 08 04 08 05 08 00 08 06 08 07 08 08 08 09 "
                + "10 05 10 00 10 01 10 02 10 03 10 04 10 06 10 07 10 08 10 09 18 0a";
            int[] none = Array.Empty<int>();
            yield return Payload("SparseSet.3.0.0.Empty", ReleasedEmpty, 10, none);
            yield return Payload("SparseSet.3.3.0.Empty", ReleasedEmpty, 10, none);
            yield return Payload("SparseSet.3.4.0.Empty", "10 0a", 10, none);
            yield return Payload("SparseSet.3.5.0.Empty", "10 0a", 10, none);
            yield return Payload("SparseSet.3.8.0.Empty", "10 0a", 10, none);

            int[] partial = { 5, 0 };
            yield return Payload("SparseSet.3.0.0.Partial", ReleasedPartial, 10, partial);
            yield return Payload("SparseSet.3.3.0.Partial", ReleasedPartial, 10, partial);
            yield return Payload("SparseSet.3.4.0.Partial", "08 05 08 00 10 0a", 10, partial);
            yield return Payload("SparseSet.3.5.0.Partial", "08 05 08 00 10 0a", 10, partial);
            yield return Payload("SparseSet.3.8.0.Partial", "0a 02 05 00 10 0a", 10, partial);

            int[] full = { 5, 0, 1, 2, 3, 4, 6, 7, 8, 9 };
            yield return Payload("SparseSet.3.0.0.Full", ReleasedFull, 10, full);
            yield return Payload("SparseSet.3.3.0.Full", ReleasedFull, 10, full);
            yield return Payload(
                "SparseSet.3.4.0.Full",
                "08 05 08 00 08 01 08 02 08 03 08 04 08 06 08 07 08 08 08 09 10 0a",
                10,
                full
            );
            yield return Payload(
                "SparseSet.3.8.0.Full",
                "0a 0a 05 00 01 02 03 04 06 07 08 09 10 0a",
                10,
                full
            );

            // A universe of one is the shortest released payload: one entry in each index array.
            yield return Payload("SparseSet.3.3.0.EmptyUniverseOfOne", "08 00 10 00", 1, none);
            yield return Payload(
                "SparseSet.3.3.0.FullUniverseOfOne",
                "08 00 10 00 18 01",
                1,
                new[] { 0 }
            );
            yield return Payload("SparseSet.3.4.0.EmptyUniverseOfOne", "10 01", 1, none);
            yield return Payload(
                "SparseSet.3.4.0.FullUniverseOfOne",
                "08 00 10 01",
                1,
                new[] { 0 }
            );
        }

        [TestCaseSource(nameof(IntBufferPayloads))]
        public void IntBuffersLoad(string payload, int capacity, int[] entries)
        {
            VerifyBuffer(payload, capacity, entries);
        }

        [TestCaseSource(nameof(StringBufferPayloads))]
        public void StringBuffersLoad(string payload, int capacity, string[] entries)
        {
            VerifyBuffer(payload, capacity, entries);
        }

        [TestCaseSource(nameof(VectorBufferPayloads))]
        [SkipUnderIL2CPP(RunsOnUnity2022 = true)]
        public void VectorBuffersLoad(string payload, int capacity, Vector3[] entries)
        {
            VerifyBuffer(payload, capacity, entries);
        }

        [TestCaseSource(nameof(SparseSetPayloads))]
        public void SparseSetsLoad(string payload, int capacity, int[] entries)
        {
            byte[] data = Decode(payload);
            VerifySparseSet(Serializer.ProtoDeserialize<SparseSet>(data), capacity, entries);
            VerifySparseSet(
                (SparseSet)Serializer.ProtoDeserialize<object>(data, typeof(SparseSet)),
                capacity,
                entries
            );
        }

        [TestCase("08 03 10 03 18 01 18 02", TestName = "ReleasedPayload.Buffer.MissingItem")]
        [TestCase("08 03 10 02 18 01 18 02 18 03", TestName = "ReleasedPayload.Buffer.ExtraItem")]
        [TestCase(
            "08 02 10 03 18 01 18 02 18 03",
            TestName = "ReleasedPayload.Buffer.OverCapacity"
        )]
        public void DamagedReleasedBuffersAreRefused(string payload)
        {
            byte[] data = Decode(payload);
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.ProtoDeserialize<CyclicBuffer<int>>(data)
            );
            Assert.IsFalse(Serializer.TryProtoDeserialize(data, out CyclicBuffer<int> _));
        }

        [TestCase("08 00 08 00 08 00 10 01 10 00", TestName = "ReleasedPayload.Sparse.CutShort")]
        [TestCase("08 00 08 00 10 01 10 00 18 03", TestName = "ReleasedPayload.Sparse.CountTooBig")]
        [TestCase(
            "08 00 08 00 10 01 10 00 18 ff ff ff ff ff ff ff ff ff 01",
            TestName = "ReleasedPayload.Sparse.NegativeCount"
        )]
        [TestCase("08 00 08 00 10 07 10 00 18 01", TestName = "ReleasedPayload.Sparse.Outside")]
        public void DamagedReleasedSparseSetsAreRefused(string payload)
        {
            byte[] data = Decode(payload);
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.ProtoDeserialize<SparseSet>(data)
            );
            Assert.IsFalse(Serializer.TryProtoDeserialize(data, out SparseSet _));
        }

        [Test]
        public void CurrentBuffersAreNotMistakenForReleasedOnes()
        {
            for (int capacity = 1; capacity <= 4; ++capacity)
            {
                for (int code = 0; code < 256; ++code)
                {
                    CyclicBuffer<int> buffer = new(capacity);
                    for (int rest = code; 0 < rest; rest /= 4)
                    {
                        buffer.Add(rest % 4);
                    }

                    AssertCurrentBuffer(buffer, Serializer.ProtoSerialize(buffer));
                }
            }
        }

        [Test]
        public void CurrentSparseSetsAreNotMistakenForReleasedOnes()
        {
            for (int capacity = 1; capacity <= 4; ++capacity)
            {
                for (int code = 0; code < 256; ++code)
                {
                    SparseSet set = new(capacity);
                    for (int rest = code; 0 < rest; rest /= 4)
                    {
                        set.TryAdd(rest % 4);
                    }

                    byte[] data = Serializer.ProtoSerialize(set);
                    Assert.IsFalse(ReleasedCollectionLayout.IsSparseSet(data));
                    VerifySparseSet(
                        Serializer.ProtoDeserialize<SparseSet>(data),
                        capacity,
                        set.ToArray()
                    );
                }
            }
        }

        [Test]
        public void ReleasedSparseSetCapacityIsBackedByItsBytes()
        {
            int previousLimit = SerializationCapacityLimits.MaximumRestoredCapacity;
            try
            {
                SerializationCapacityLimits.MaximumRestoredCapacity = 1;
                SparseSet restored = Serializer.ProtoDeserialize<SparseSet>(
                    Decode("08 00 08 01 08 00 10 00 10 01 10 00 18 02")
                );
                VerifySparseSet(restored, 3, new[] { 0, 1 });
            }
            finally
            {
                SerializationCapacityLimits.MaximumRestoredCapacity = previousLimit;
            }
        }

#if !WALLSTOP_PROTO_ONLY
        [Test]
        [SkipUnderIL2CPP]
        public void UnpackedCurrentLayoutsAreNotMistakenForReleasedOnes()
        {
            for (int count = 0; count <= 4; ++count)
            {
                CyclicBuffer<int> buffer = new(4);
                SparseSet set = new(4);
                for (int value = 0; value < count; ++value)
                {
                    buffer.Add(value);
                    set.TryAdd(value);
                }

                AssertCurrentBuffer(buffer, Serializer.SerializeCyclicBufferWrapper(buffer));
                byte[] data = Serializer.SerializeSparseSetWrapper(set);
                Assert.IsFalse(ReleasedCollectionLayout.IsSparseSet(data));
                VerifySparseSet(Serializer.DeserializeSparseSetWrapper(data), 4, set.ToArray());
            }
        }

        [Test]
        [SkipUnderIL2CPP]
        public void ProtobufNetReadersLoadReleasedLayouts()
        {
            foreach (TestCaseData testCase in IntBufferPayloads())
            {
                CyclicBuffer<int> buffer = Serializer.DeserializeCyclicBufferWrapper<int>(
                    Decode((string)testCase.Arguments[0])
                );
                Assert.AreEqual(testCase.Arguments[1], buffer.Capacity, testCase.TestName);
                CollectionAssert.AreEqual((int[])testCase.Arguments[2], buffer, testCase.TestName);
            }

            foreach (TestCaseData testCase in VectorBufferPayloads())
            {
                CyclicBuffer<Vector3> buffer = Serializer.DeserializeCyclicBufferWrapper<Vector3>(
                    Decode((string)testCase.Arguments[0])
                );
                Assert.AreEqual(testCase.Arguments[1], buffer.Capacity, testCase.TestName);
                CollectionAssert.AreEqual(
                    (Vector3[])testCase.Arguments[2],
                    buffer,
                    testCase.TestName
                );
            }

            foreach (TestCaseData testCase in SparseSetPayloads())
            {
                VerifySparseSet(
                    Serializer.DeserializeSparseSetWrapper(Decode((string)testCase.Arguments[0])),
                    (int)testCase.Arguments[1],
                    (int[])testCase.Arguments[2]
                );
            }
        }
#endif

        private static TestCaseData Payload<T>(
            string name,
            string payload,
            int capacity,
            T[] entries
        )
        {
            return new TestCaseData(payload, capacity, entries).SetName(
                "ReleasedPayload." + typeof(T).Name + "." + name
            );
        }

        private static void AssertCurrentBuffer(CyclicBuffer<int> buffer, byte[] data)
        {
            Assert.IsFalse(ReleasedCollectionLayout.IsCyclicBuffer(data));
            CyclicBuffer<int> restored = Serializer.ProtoDeserialize<CyclicBuffer<int>>(data);
            Assert.AreEqual(buffer.Capacity, restored.Capacity);
            CollectionAssert.AreEqual(buffer, restored);
        }

        private static void VerifyBuffer<T>(string payload, int capacity, T[] entries)
        {
            byte[] data = Decode(payload);
            CyclicBuffer<T> restored = Serializer.ProtoDeserialize<CyclicBuffer<T>>(data);
            Assert.AreEqual(capacity, restored.Capacity);
            CollectionAssert.AreEqual(entries, restored);

            CyclicBuffer<T> typed =
                (CyclicBuffer<T>)Serializer.ProtoDeserialize<object>(data, typeof(CyclicBuffer<T>));
            Assert.AreEqual(capacity, typed.Capacity);
            CollectionAssert.AreEqual(entries, typed);

            CyclicBuffer<T> savedAgain = Serializer.ProtoDeserialize<CyclicBuffer<T>>(
                Serializer.ProtoSerialize(restored)
            );
            Assert.AreEqual(capacity, savedAgain.Capacity);
            CollectionAssert.AreEqual(entries, savedAgain);
        }

        private static void VerifySparseSet(SparseSet restored, int capacity, int[] entries)
        {
            Assert.AreEqual(capacity, restored.Capacity);
            CollectionAssert.AreEqual(entries, restored.ToArray());
            foreach (int entry in entries)
            {
                Assert.IsTrue(restored.Contains(entry));
            }
        }

        private static byte[] Decode(string payload)
        {
            string[] tokens = payload.Split(' ');
            byte[] data = new byte[tokens.Length];
            for (int index = 0; index < data.Length; ++index)
            {
                data[index] = Convert.ToByte(tokens[index], 16);
            }

            return data;
        }
    }
}
