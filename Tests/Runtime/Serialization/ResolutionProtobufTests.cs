// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System.IO;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed partial class ResolutionProtobufTests
    {
        // Captured from the released protobuf-net writer for 1920x1080 at 144 Hz.
        private static readonly byte[] HistoricalSave =
        {
            0x08,
            0x80,
            0x0F,
            0x10,
            0xB8,
            0x08,
            0x18,
            0x90,
            0x01,
        };

        private static readonly byte[] ModernSave =
        {
            0x08,
            0x80,
            0x0F,
            0x10,
            0xB8,
            0x08,
            0x18,
            0x3C,
            0x20,
            0xE0,
            0xD4,
            0x03,
            0x28,
            0xE9,
            0x07,
        };

        private static Resolution CreateResolution(uint numerator, uint denominator, int wholeHertz)
        {
            Resolution resolution = new() { width = 1920, height = 1080 };
#if UNITY_2022_2_OR_NEWER
            resolution.refreshRateRatio = new RefreshRate
            {
                numerator = numerator,
                denominator = denominator,
            };
#else
            resolution.refreshRate = wholeHertz;
#endif
            return resolution;
        }

        private static void AssertResolution(
            Resolution resolution,
            uint numerator,
            uint denominator,
            int wholeHertz
        )
        {
            Assert.AreEqual(1920, resolution.width);
            Assert.AreEqual(1080, resolution.height);
#if UNITY_2022_2_OR_NEWER
            Assert.AreEqual(numerator, resolution.refreshRateRatio.numerator);
            Assert.AreEqual(denominator, resolution.refreshRateRatio.denominator);
#else
            Assert.AreEqual(wholeHertz, resolution.refreshRate);
#endif
        }

        [Test]
        public void HistoricalWholeHertzRestoresThroughWProtoAndHybrid()
        {
            Assert.IsTrue(WProtoFacade.TryDeserialize(HistoricalSave, out Resolution restored));
            AssertResolution(restored, 144, 1, 144);
            AssertResolution(Serializer.ProtoDeserialize<Resolution>(HistoricalSave), 144, 1, 144);
        }

        [Test]
        [SkipUnderIL2CPP]
        public void HistoricalWholeHertzRestoresThroughProtobufNet()
        {
            ProtobufUnityModel.EnsureInitialized();
            using MemoryStream stream = new(HistoricalSave);
            AssertResolution(ProtoBuf.Serializer.Deserialize<Resolution>(stream), 144, 1, 144);
        }

        [Test]
        public void ModernSaveRestoresOnEverySupportedUnityVersion()
        {
            Assert.IsTrue(WProtoFacade.TryDeserialize(ModernSave, out Resolution direct));
            AssertResolution(direct, 60000, 1001, 60);
            AssertResolution(Serializer.ProtoDeserialize<Resolution>(ModernSave), 60000, 1001, 60);
        }

        [TestCase(60000u, 1001u, 60, TestName = "ResolutionProtobuf.RoundTrip.Fractional")]
#if UNITY_2022_2_OR_NEWER
        [TestCase(0u, 1u, 0, TestName = "ResolutionProtobuf.RoundTrip.ZeroHertz")]
        [TestCase(1u, 3u, 0, TestName = "ResolutionProtobuf.RoundTrip.BelowHalfHertz")]
        [TestCase(7u, 0u, 0, TestName = "ResolutionProtobuf.RoundTrip.ZeroDenominator")]
        [TestCase(
            uint.MaxValue,
            1u,
            int.MaxValue,
            TestName = "ResolutionProtobuf.RoundTrip.Unsigned"
        )]
#endif
        public void CurrentRateRoundTripsThroughWProtoAndHybrid(
            uint numerator,
            uint denominator,
            int wholeHertz
        )
        {
            Resolution value = CreateResolution(numerator, denominator, wholeHertz);
            Assert.IsTrue(WProtoFacade.TrySerialize(value, out byte[] bytes));
            Assert.IsTrue(WProtoFacade.TryDeserialize(bytes, out Resolution direct));
            AssertResolution(direct, numerator, denominator, wholeHertz);
            byte[] hybridBytes = Serializer.ProtoSerialize(value);
            CollectionAssert.AreEqual(bytes, hybridBytes);
            AssertResolution(
                Serializer.ProtoDeserialize<Resolution>(hybridBytes),
                numerator,
                denominator,
                wholeHertz
            );
        }

        [Test]
        public void CurrentRateRoundTripsInsideAGeneratedContract()
        {
            DisplaySettings settings = new() { resolution = CreateResolution(60000, 1001, 60) };
            Assert.IsTrue(WProtoFacade.TrySerialize(settings, out byte[] bytes));
            Assert.IsTrue(WProtoFacade.TryDeserialize(bytes, out DisplaySettings restored));
            AssertResolution(restored.resolution, 60000, 1001, 60);
        }

        [Test]
        [SkipUnderIL2CPP]
        public void CurrentRateCrossReadsAndKeepsTheLegacyWholeHertzField()
        {
            ProtobufUnityModel.EnsureInitialized();
            Resolution value = CreateResolution(60000, 1001, 60);
            using MemoryStream proto = new();
            ProtoBuf.Serializer.Serialize(proto, value);
            Assert.IsTrue(WProtoFacade.TrySerialize(value, out byte[] directBytes));
            CollectionAssert.AreEqual(proto.ToArray(), directBytes);
#if UNITY_2022_2_OR_NEWER
            CollectionAssert.AreEqual(ModernSave, directBytes);
#endif

            proto.Position = 0;
            LegacyResolution legacy = ProtoBuf.Serializer.Deserialize<LegacyResolution>(proto);
            Assert.AreEqual(1920, legacy.width);
            Assert.AreEqual(1080, legacy.height);
            Assert.AreEqual(60, legacy.refreshRate);

            using MemoryStream direct = new(directBytes);
            AssertResolution(ProtoBuf.Serializer.Deserialize<Resolution>(direct), 60000, 1001, 60);
            Assert.IsTrue(WProtoFacade.TryDeserialize(proto.ToArray(), out Resolution restored));
            AssertResolution(restored, 60000, 1001, 60);
        }

        [WProtoContract]
        public sealed partial class DisplaySettings
        {
            [WProtoMember(1)]
            public Resolution resolution;
        }

        [ProtoBuf.ProtoContract]
        public sealed class LegacyResolution
        {
            [ProtoBuf.ProtoMember(1)]
            public int width;

            [ProtoBuf.ProtoMember(2)]
            public int height;

            [ProtoBuf.ProtoMember(3)]
            public int refreshRate;
        }
    }
}
