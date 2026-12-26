// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System.IO;
    using NUnit.Framework;
    using ProtoBuf;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Serializer = WallstopStudios.UnityHelpers.Core.Serialization.Serializer;

    /// <summary>Collections with pooled scratch state must still work with BinaryFormatter.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    [SkipUnderIL2CPP]
    public sealed class LegacyBinaryCollectionTests
    {
        [TestCase(0)]
        [TestCase(3)]
        [TestCase(7)]
        public void DequeRoundTripsAndStaysUsable(int count)
        {
            Deque<int> deque = new(4);
            for (int index = 0; index < count; ++index)
            {
                deque.PushFront(index);
            }

            Deque<int> restored = Serializer.BinaryDeserialize<Deque<int>>(
                Serializer.BinarySerialize(deque)
            );
            CollectionAssert.AreEqual(deque, restored);
            restored.PushBack(100);
            deque.PushBack(100);
            CollectionAssert.AreEqual(deque, restored);
            CollectionAssert.AreEqual(
                deque,
                Serializer.ProtoDeserialize<Deque<int>>(Serializer.ProtoSerialize(restored))
            );
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(7)]
        public void CyclicBufferRoundTripsAndStaysUsable(int count)
        {
            CyclicBuffer<int> buffer = new(4);
            for (int index = 0; index < count; ++index)
            {
                buffer.Add(index);
            }

            CyclicBuffer<int> restored = Serializer.BinaryDeserialize<CyclicBuffer<int>>(
                Serializer.BinarySerialize(buffer)
            );
            Assert.AreEqual(buffer.Capacity, restored.Capacity);
            CollectionAssert.AreEqual(buffer, restored);
            restored.Add(100);
            buffer.Add(100);
            CollectionAssert.AreEqual(buffer, restored);
            CollectionAssert.AreEqual(
                buffer,
                Serializer.ProtoDeserialize<CyclicBuffer<int>>(Serializer.ProtoSerialize(restored))
            );
        }

#if !WALLSTOP_PROTO_ONLY
        [Test]
        public void RestoredCollectionsKeepTheirPooledProtobufScratch()
        {
            Deque<int> deque = new(4);
            deque.PushBack(5);
            CyclicBuffer<int> buffer = new(4);
            buffer.Add(6);
            deque = Serializer.BinaryDeserialize<Deque<int>>(Serializer.BinarySerialize(deque));
            buffer = Serializer.BinaryDeserialize<CyclicBuffer<int>>(
                Serializer.BinarySerialize(buffer)
            );
            CollectionHolder parent = new() { Deque = deque, Cyclic = buffer };

            for (int pass = 0; pass < 2; ++pass)
            {
                using MemoryStream stream = new();
                ProtoBuf.Serializer.Serialize(stream, parent);
                stream.Position = 0;
                CollectionHolder restored = ProtoBuf.Serializer.Deserialize<CollectionHolder>(
                    stream
                );
                CollectionAssert.AreEqual(deque, restored.Deque);
                CollectionAssert.AreEqual(buffer, restored.Cyclic);
            }
        }

        [ProtoContract]
        private sealed class CollectionHolder
        {
            [ProtoMember(1)]
            public Deque<int> Deque { get; set; }

            [ProtoMember(2)]
            public CyclicBuffer<int> Cyclic { get; set; }
        }
#endif
    }
}
