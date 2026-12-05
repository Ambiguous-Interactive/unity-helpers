// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System.Collections.Generic;
    using System.IO;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class BoundsProtobufTests
    {
        /* Hand-encoded released layout: center (1, 2, 3) at tags 1-3 and size (4, 5, 6) at tags 4-6. */
        private static readonly byte[] HistoricalSave =
        {
            0x0D,
            0x00,
            0x00,
            0x80,
            0x3F,
            0x15,
            0x00,
            0x00,
            0x00,
            0x40,
            0x1D,
            0x00,
            0x00,
            0x40,
            0x40,
            0x25,
            0x00,
            0x00,
            0x80,
            0x40,
            0x2D,
            0x00,
            0x00,
            0xA0,
            0x40,
            0x35,
            0x00,
            0x00,
            0xC0,
            0x40,
        };

        /*
            Hand-encoded current layout for center (1, 2, 3) and extents (float.MaxValue, 2, 3): the
            released size fields carry (+Infinity, 4, 6) and tag 7 carries the finite X extent.
        */
        private static readonly byte[] OverflowSave =
        {
            0x0D,
            0x00,
            0x00,
            0x80,
            0x3F,
            0x15,
            0x00,
            0x00,
            0x00,
            0x40,
            0x1D,
            0x00,
            0x00,
            0x40,
            0x40,
            0x25,
            0x00,
            0x00,
            0x80,
            0x7F,
            0x2D,
            0x00,
            0x00,
            0x80,
            0x40,
            0x35,
            0x00,
            0x00,
            0xC0,
            0x40,
            0x3D,
            0xFF,
            0xFF,
            0x7F,
            0x7F,
        };

        /* Tag 7 carrying float.MaxValue: valid only beside an infinite X size. */
        private static readonly byte[] StaleExtentTag = { 0x3D, 0xFF, 0xFF, 0x7F, 0x7F };

        /* Tag 7 carrying a quiet NaN: never a finite extent, so the infinite size must win. */
        private static readonly byte[] NaNExtentTag = { 0x3D, 0x00, 0x00, 0xC0, 0x7F };

        private static readonly Vector3 NaNTagExtents = new(float.PositiveInfinity, 2f, 3f);

        private static readonly Vector3 WitnessCenter = new(1f, 2f, 3f);

        private static readonly Vector3 WitnessExtents = new(float.MaxValue, 2f, 3f);

        private static readonly Vector3 OrdinaryExtents = new(2f, 2.5f, 3f);

        private static IEnumerable<TestCaseData> ExtentCases()
        {
            yield return new TestCaseData(WitnessCenter, WitnessExtents).SetName(
                "BoundsProtobuf.Extents.MaxValueWitness"
            );
            yield return new TestCaseData(
                new Vector3(-7f, 0.25f, 9f),
                new Vector3(-float.MaxValue, float.MaxValue, -float.MaxValue)
            ).SetName("BoundsProtobuf.Extents.SignedMaxValueOnEveryAxis");
            yield return new TestCaseData(
                Vector3.zero,
                new Vector3(float.MaxValue / 2f, 1e-45f, -1e-45f)
            ).SetName("BoundsProtobuf.Extents.LargestFiniteSizeAndSubnormals");
            yield return new TestCaseData(
                new Vector3(1f, 2f, 3f),
                new Vector3(2f, 2.5f, 3f)
            ).SetName("BoundsProtobuf.Extents.OrdinaryPositive");
            yield return new TestCaseData(Vector3.zero, Vector3.zero).SetName(
                "BoundsProtobuf.Extents.Zero"
            );
            yield return new TestCaseData(
                new Vector3(-1.5f, 4f, -8f),
                new Vector3(-4f, 0.5f, -1234.5f)
            ).SetName("BoundsProtobuf.Extents.Signed");
            yield return new TestCaseData(
                new Vector3(1f, -2f, 3f),
                new Vector3(float.PositiveInfinity, 1f, float.NegativeInfinity)
            ).SetName("BoundsProtobuf.Extents.IntentionallyInfinite");
        }

        private static Bounds CreateBounds(Vector3 center, Vector3 extents)
        {
            return new Bounds(center, Vector3.zero) { extents = extents };
        }

        private static void AssertBounds(
            Vector3 center,
            Vector3 extents,
            Bounds actual,
            string path
        )
        {
            Assert.AreEqual(center.x, actual.center.x, path + " center.x");
            Assert.AreEqual(center.y, actual.center.y, path + " center.y");
            Assert.AreEqual(center.z, actual.center.z, path + " center.z");
            Assert.AreEqual(extents.x, actual.extents.x, path + " extents.x");
            Assert.AreEqual(extents.y, actual.extents.y, path + " extents.y");
            Assert.AreEqual(extents.z, actual.extents.z, path + " extents.z");
        }

        private static byte[] ConcatenateOverflowThenOrdinaryVolumes()
        {
            BoundsProtobufVolume overflow = new()
            {
                bounds = CreateBounds(WitnessCenter, WitnessExtents),
            };
            BoundsProtobufVolume ordinary = new()
            {
                bounds = CreateBounds(WitnessCenter, OrdinaryExtents),
            };
            Assert.IsTrue(WProtoFacade.TrySerialize(overflow, out byte[] first));
            Assert.IsTrue(WProtoFacade.TrySerialize(ordinary, out byte[] second));
            return Concatenate(first, second);
        }

        private static byte[] Concatenate(byte[] first, byte[] second)
        {
            byte[] combined = new byte[first.Length + second.Length];
            System.Buffer.BlockCopy(first, 0, combined, 0, first.Length);
            System.Buffer.BlockCopy(second, 0, combined, first.Length, second.Length);
            return combined;
        }

        [TestCaseSource(nameof(ExtentCases))]
        public void ExtentsRoundTripThroughWProtoAndHybridRoots(Vector3 center, Vector3 extents)
        {
            Bounds value = CreateBounds(center, extents);
            Assert.IsTrue(WProtoFacade.TrySerialize(value, out byte[] bytes));
            Assert.IsTrue(WProtoFacade.TryDeserialize(bytes, out Bounds direct));
            AssertBounds(center, extents, direct, "WallstopProto root");

            byte[] hybridBytes = Serializer.ProtoSerialize(value);
            CollectionAssert.AreEqual(bytes, hybridBytes);
            AssertBounds(
                center,
                extents,
                Serializer.ProtoDeserialize<Bounds>(hybridBytes),
                "hybrid root"
            );
        }

        [TestCaseSource(nameof(ExtentCases))]
        public void ExtentsRoundTripInsideAGeneratedContract(Vector3 center, Vector3 extents)
        {
            BoundsProtobufVolume volume = new() { bounds = CreateBounds(center, extents) };
            Assert.IsTrue(WProtoFacade.TrySerialize(volume, out byte[] bytes));
            Assert.IsTrue(WProtoFacade.TryDeserialize(bytes, out BoundsProtobufVolume direct));
            AssertBounds(center, extents, direct.bounds, "WallstopProto member");

            byte[] hybridBytes = Serializer.ProtoSerialize(volume);
            CollectionAssert.AreEqual(bytes, hybridBytes);
            AssertBounds(
                center,
                extents,
                Serializer.ProtoDeserialize<BoundsProtobufVolume>(hybridBytes).bounds,
                "hybrid member"
            );
        }

        [TestCaseSource(nameof(ExtentCases))]
        [SkipUnderIL2CPP]
        public void ExtentsRoundTripThroughProtobufNetAndMatchWProto(
            Vector3 center,
            Vector3 extents
        )
        {
            ProtobufUnityModel.EnsureInitialized();
            Bounds value = CreateBounds(center, extents);
            using MemoryStream root = new();
            ProtoBuf.Serializer.Serialize(root, value);
            Assert.IsTrue(WProtoFacade.TrySerialize(value, out byte[] directBytes));
            CollectionAssert.AreEqual(root.ToArray(), directBytes);
            root.Position = 0;
            AssertBounds(
                center,
                extents,
                ProtoBuf.Serializer.Deserialize<Bounds>(root),
                "protobuf-net root"
            );

            ProtobufBoundsVolume volume = new() { bounds = value };
            using MemoryStream member = new();
            ProtoBuf.Serializer.Serialize(member, volume);
            member.Position = 0;
            AssertBounds(
                center,
                extents,
                ProtoBuf.Serializer.Deserialize<ProtobufBoundsVolume>(member).bounds,
                "protobuf-net member"
            );
        }

        [Test]
        public void CurrentWriterEmitsTheIndependentWireSamples()
        {
            Assert.IsTrue(
                WProtoFacade.TrySerialize(
                    CreateBounds(WitnessCenter, new Vector3(2f, 2.5f, 3f)),
                    out byte[] ordinary
                )
            );
            CollectionAssert.AreEqual(HistoricalSave, ordinary);
            Assert.IsTrue(
                WProtoFacade.TrySerialize(
                    CreateBounds(WitnessCenter, WitnessExtents),
                    out byte[] overflow
                )
            );
            CollectionAssert.AreEqual(OverflowSave, overflow);
        }

        [Test]
        public void HistoricalSaveRestoresThroughWProtoAndHybrid()
        {
            Vector3 extents = new(2f, 2.5f, 3f);
            Assert.IsTrue(WProtoFacade.TryDeserialize(HistoricalSave, out Bounds direct));
            AssertBounds(WitnessCenter, extents, direct, "WallstopProto");
            AssertBounds(
                WitnessCenter,
                extents,
                Serializer.ProtoDeserialize<Bounds>(HistoricalSave),
                "hybrid"
            );
        }

        [Test]
        public void OverflowSaveRestoresTheFiniteExtentThroughWProtoAndHybrid()
        {
            Assert.IsTrue(WProtoFacade.TryDeserialize(OverflowSave, out Bounds direct));
            AssertBounds(WitnessCenter, WitnessExtents, direct, "WallstopProto");
            AssertBounds(
                WitnessCenter,
                WitnessExtents,
                Serializer.ProtoDeserialize<Bounds>(OverflowSave),
                "hybrid"
            );
        }

        [Test]
        [SkipUnderIL2CPP]
        public void IndependentSamplesInteroperateWithProtobufNetAndTheReleasedLayout()
        {
            ProtobufUnityModel.EnsureInitialized();
            using MemoryStream historical = new(HistoricalSave);
            AssertBounds(
                WitnessCenter,
                new Vector3(2f, 2.5f, 3f),
                ProtoBuf.Serializer.Deserialize<Bounds>(historical),
                "protobuf-net historical"
            );
            using MemoryStream overflow = new(OverflowSave);
            AssertBounds(
                WitnessCenter,
                WitnessExtents,
                ProtoBuf.Serializer.Deserialize<Bounds>(overflow),
                "protobuf-net overflow"
            );

            using MemoryStream released = new(OverflowSave);
            ReleasedBounds legacy = ProtoBuf.Serializer.Deserialize<ReleasedBounds>(released);
            Assert.AreEqual(1f, legacy.cx);
            Assert.AreEqual(2f, legacy.cy);
            Assert.AreEqual(3f, legacy.cz);
            Assert.AreEqual(float.PositiveInfinity, legacy.sx);
            Assert.AreEqual(4f, legacy.sy);
            Assert.AreEqual(6f, legacy.sz);
        }

        [Test]
        public void OverflowSampleReadsAsTheReleasedLayoutThroughWProto()
        {
            Assert.IsTrue(
                WProtoFacade.TryDeserialize(OverflowSave, out BoundsProtobufReleasedLayout legacy)
            );
            Assert.AreEqual(1f, legacy.cx);
            Assert.AreEqual(2f, legacy.cy);
            Assert.AreEqual(3f, legacy.cz);
            Assert.AreEqual(float.PositiveInfinity, legacy.sx);
            Assert.AreEqual(4f, legacy.sy);
            Assert.AreEqual(6f, legacy.sz);
        }

        [Test]
        public void OrdinarySaveLoadsOverAnOverflowSeedThroughWProtoAndHybrid()
        {
            BoundsProtobufVolume saved = new()
            {
                bounds = CreateBounds(WitnessCenter, OrdinaryExtents),
            };
            Assert.IsTrue(WProtoFacade.TrySerialize(saved, out byte[] bytes));
            Assert.IsTrue(
                WProtoFacade.TryDeserialize(bytes, out BoundsProtobufSeededVolume direct)
            );
            AssertBounds(WitnessCenter, OrdinaryExtents, direct.bounds, "WallstopProto seed");
            AssertBounds(
                WitnessCenter,
                OrdinaryExtents,
                Serializer.ProtoDeserialize<BoundsProtobufSeededVolume>(bytes).bounds,
                "hybrid seed"
            );
        }

        [Test]
        public void ConcatenatedSavesMergeToTheLastBoundsThroughWProtoAndHybrid()
        {
            byte[] merged = ConcatenateOverflowThenOrdinaryVolumes();
            Assert.IsTrue(WProtoFacade.TryDeserialize(merged, out BoundsProtobufVolume direct));
            AssertBounds(WitnessCenter, OrdinaryExtents, direct.bounds, "WallstopProto merge");
            AssertBounds(
                WitnessCenter,
                OrdinaryExtents,
                Serializer.ProtoDeserialize<BoundsProtobufVolume>(merged).bounds,
                "hybrid merge"
            );
        }

        [Test]
        public void StaleExtentBesideAFiniteSizeYieldsToTheSizeThroughWProtoAndHybrid()
        {
            byte[] inconsistent = Concatenate(HistoricalSave, StaleExtentTag);
            Assert.IsTrue(WProtoFacade.TryDeserialize(inconsistent, out Bounds direct));
            AssertBounds(WitnessCenter, OrdinaryExtents, direct, "WallstopProto inconsistent");
            AssertBounds(
                WitnessCenter,
                OrdinaryExtents,
                Serializer.ProtoDeserialize<Bounds>(inconsistent),
                "hybrid inconsistent"
            );

            byte[] nanTag = Concatenate(OverflowSave, NaNExtentTag);
            Assert.IsTrue(WProtoFacade.TryDeserialize(nanTag, out Bounds nanDirect));
            AssertBounds(WitnessCenter, NaNTagExtents, nanDirect, "WallstopProto NaN tag");
            AssertBounds(
                WitnessCenter,
                NaNTagExtents,
                Serializer.ProtoDeserialize<Bounds>(nanTag),
                "hybrid NaN tag"
            );
        }

        [Test]
        [SkipUnderIL2CPP]
        public void MergedAndInconsistentPayloadsFollowTheSizeThroughProtobufNet()
        {
            ProtobufUnityModel.EnsureInitialized();
            using MemoryStream ordinary = new();
            ProtoBuf.Serializer.Serialize(
                ordinary,
                new ProtobufBoundsVolume { bounds = CreateBounds(WitnessCenter, OrdinaryExtents) }
            );
            ordinary.Position = 0;
            AssertBounds(
                WitnessCenter,
                OrdinaryExtents,
                ProtoBuf.Serializer.Deserialize<ProtobufSeededBoundsVolume>(ordinary).bounds,
                "protobuf-net seed"
            );

            using MemoryStream merged = new(ConcatenateOverflowThenOrdinaryVolumes());
            AssertBounds(
                WitnessCenter,
                OrdinaryExtents,
                ProtoBuf.Serializer.Deserialize<ProtobufBoundsVolume>(merged).bounds,
                "protobuf-net merge"
            );

            using MemoryStream inconsistent = new(Concatenate(HistoricalSave, StaleExtentTag));
            AssertBounds(
                WitnessCenter,
                OrdinaryExtents,
                ProtoBuf.Serializer.Deserialize<Bounds>(inconsistent),
                "protobuf-net inconsistent"
            );

            using MemoryStream nanTag = new(Concatenate(OverflowSave, NaNExtentTag));
            AssertBounds(
                WitnessCenter,
                NaNTagExtents,
                ProtoBuf.Serializer.Deserialize<Bounds>(nanTag),
                "protobuf-net NaN tag"
            );
        }

        [ProtoBuf.ProtoContract]
        private sealed class ReleasedBounds
        {
            [ProtoBuf.ProtoMember(1)]
            public float cx;

            [ProtoBuf.ProtoMember(2)]
            public float cy;

            [ProtoBuf.ProtoMember(3)]
            public float cz;

            [ProtoBuf.ProtoMember(4)]
            public float sx;

            [ProtoBuf.ProtoMember(5)]
            public float sy;

            [ProtoBuf.ProtoMember(6)]
            public float sz;
        }

        [ProtoBuf.ProtoContract]
        private sealed class ProtobufBoundsVolume
        {
            [ProtoBuf.ProtoMember(1)]
            public Bounds bounds;
        }

        [ProtoBuf.ProtoContract]
        private sealed class ProtobufSeededBoundsVolume
        {
            [ProtoBuf.ProtoMember(1)]
            public Bounds bounds = new(Vector3.zero, Vector3.zero)
            {
                extents = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue),
            };
        }
    }
}
