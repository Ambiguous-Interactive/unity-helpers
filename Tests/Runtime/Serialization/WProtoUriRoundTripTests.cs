// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Every <see cref="Uri"/> the writer can produce, the empty relative one included, reads back
    /// through WallstopProto and the hybrid <see cref="Serializer"/>, at a root and as a generated
    /// member (#1459).
    /// </summary>
    [TestFixture]
    [Category("Fast")]
    [Category("Serialization")]
    public sealed class WProtoUriRoundTripTests
    {
        /* OmittedValueVolume.uri is WProtoMember(23): key (23 << 3) | 2 = 0xBA 0x01. */
        private const string MemberKey = "BA01";

        private static IEnumerable<TestCaseData> Sources()
        {
            yield return new TestCaseData(string.Empty, UriKind.Relative);
            yield return new TestCaseData("relative/path", UriKind.Relative);
            yield return new TestCaseData("/", UriKind.RelativeOrAbsolute);
            yield return new TestCaseData("https://EXAMPLE.com/PaTh?q=1", UriKind.Absolute);
        }

        private static IEnumerable<TestCaseData> ReleasedEmptyPayloads()
        {
            yield return new TestCaseData("0A00", false).SetName(
                "Uri.ReleasedEmptyDecodes(root empty field 1)"
            );
            yield return new TestCaseData(MemberKey + "00", true).SetName(
                "Uri.ReleasedEmptyDecodes(empty generated member)"
            );
        }

        private static IEnumerable<TestCaseData> MalformedPayloads()
        {
            yield return new TestCaseData("0A02FFFE", false).SetName(
                "Uri.MalformedRefused(root invalid UTF-8)"
            );
            yield return new TestCaseData(MemberKey + "02FFFE", true).SetName(
                "Uri.MalformedRefused(member invalid UTF-8)"
            );
            yield return new TestCaseData("0A05", false).SetName(
                "Uri.MalformedRefused(root truncated region)"
            );
            yield return new TestCaseData(MemberKey + "05", true).SetName(
                "Uri.MalformedRefused(member truncated region)"
            );
            yield return new TestCaseData(
                "0A1868747470733A2F2F4558414D504C452E636F6D3AEFBFBD2F",
                false
            ).SetName("Uri.MalformedRefused(root text no constructor accepts)");
        }

        private static byte[] ParseHex(string hex)
        {
            Assert.AreEqual(0, hex.Length % 2, "Each test byte requires two hexadecimal digits.");
            byte[] bytes = new byte[hex.Length / 2];
            for (int index = 0; index < bytes.Length; ++index)
            {
                bytes[index] = byte.Parse(
                    hex.Substring(index * 2, 2),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture
                );
            }

            return bytes;
        }

        private static void AssertSameUri(Uri expected, Uri actual, string route)
        {
            Assert.IsTrue(actual != null, route + " restored null.");
            Assert.AreEqual(expected.OriginalString, actual.OriginalString, route);
            Assert.AreEqual(expected.IsAbsoluteUri, actual.IsAbsoluteUri, route);
        }

        private static void AssertEmptyRelative(Uri actual, string route)
        {
            AssertSameUri(new Uri(string.Empty, UriKind.Relative), actual, route);
        }

        [TestCase("0880", TestName = "Uri.MalformedReaderRefused(truncated varint)")]
        [TestCase(
            "08FFFFFFFFFFFFFFFFFFFF0141",
            TestName = "Uri.MalformedReaderRefused(overlong varint, bytes remain)"
        )]
        public void UriRegionOnAMalformedReaderIsRefused(string hex)
        {
            WProtoReader reader = new(ParseHex(hex));
            Assert.IsTrue(reader.TryReadTag(out _, out _));
            Assert.IsFalse(reader.TryReadVarint64(out _));
            Assert.IsTrue(reader.Malformed);
            int position = reader.Position;
            Assert.IsFalse(WProtoUriFormatter.Instance.TryRead(ref reader, out Uri value));
            Assert.IsTrue(value == null);
            Assert.IsTrue(reader.Malformed);
            Assert.AreEqual(position, reader.Position);
        }

        [TestCaseSource(nameof(Sources))]
        public void RootRoundTripsThroughWallstopProto(string text, UriKind kind)
        {
            Uri source = new(text, kind);
            Assert.IsTrue(WProtoFacade.TrySerialize(source, out byte[] bytes));
            Assert.IsTrue(
                WProtoFacade.TryDeserialize(bytes, out Uri restored),
                "WProtoFacade refused the root it wrote: " + BitConverter.ToString(bytes)
            );
            AssertSameUri(source, restored, "WallstopProto root");
        }

        [TestCaseSource(nameof(Sources))]
        public void RootRoundTripsThroughHybridSerializer(string text, UriKind kind)
        {
            Uri source = new(text, kind);
            byte[] bytes = Serializer.ProtoSerialize(source);
            AssertSameUri(source, Serializer.ProtoDeserialize<Uri>(bytes), "hybrid root");
        }

        [TestCaseSource(nameof(Sources))]
        public void GeneratedMemberRoundTripsThroughWallstopProto(string text, UriKind kind)
        {
            OmittedValueVolume source = new() { uri = new Uri(text, kind) };
            Assert.IsTrue(WProtoFacade.TrySerialize(source, out byte[] bytes));
            Assert.IsTrue(
                WProtoFacade.TryDeserialize(bytes, out OmittedValueVolume restored),
                "WProtoFacade refused the member it wrote: " + BitConverter.ToString(bytes)
            );
            AssertSameUri(source.uri, restored.uri, "WallstopProto member");
        }

        [TestCaseSource(nameof(Sources))]
        public void GeneratedMemberRoundTripsThroughHybridSerializer(string text, UriKind kind)
        {
            OmittedValueVolume source = new() { uri = new Uri(text, kind) };
            byte[] bytes = Serializer.ProtoSerialize(source);
            AssertSameUri(
                source.uri,
                Serializer.ProtoDeserialize<OmittedValueVolume>(bytes).uri,
                "hybrid member"
            );
        }

        [Test]
        public void EmptyRelativeUriWritesTheReleasedRootBytes()
        {
            byte[] expected = { 0x0A, 0x00 };
            CollectionAssert.AreEqual(
                expected,
                Serializer.ProtoSerialize(new Uri(string.Empty, UriKind.Relative))
            );
            Assert.IsTrue(
                WProtoFacade.TrySerialize(new Uri(string.Empty, UriKind.Relative), out byte[] bytes)
            );
            CollectionAssert.AreEqual(expected, bytes);
        }

        [TestCaseSource(nameof(ReleasedEmptyPayloads))]
        public void ReleasedEmptyRegionDecodesToAnEmptyRelativeUri(string hex, bool member)
        {
            byte[] bytes = ParseHex(hex);
            if (member)
            {
                Assert.IsTrue(WProtoFacade.TryDeserialize(bytes, out OmittedValueVolume volume));
                AssertEmptyRelative(volume.uri, "WallstopProto member");
                AssertEmptyRelative(
                    Serializer.ProtoDeserialize<OmittedValueVolume>(bytes).uri,
                    "hybrid member"
                );
                return;
            }

            Assert.IsTrue(WProtoFacade.TryDeserialize(bytes, out Uri root));
            AssertEmptyRelative(root, "WallstopProto root");
            AssertEmptyRelative(Serializer.ProtoDeserialize<Uri>(bytes), "hybrid root");
        }

        [Test]
        public void ZeroBytesStillDecodeToNull()
        {
            Assert.IsTrue(WProtoFacade.TryDeserialize(Array.Empty<byte>(), out Uri root));
            Assert.IsTrue(root == null);
            Assert.IsTrue(Serializer.ProtoDeserialize<Uri>(Array.Empty<byte>()) == null);
        }

        [TestCaseSource(nameof(MalformedPayloads))]
        public void MalformedUriRegionsAreStillRefused(string hex, bool member)
        {
            byte[] bytes = ParseHex(hex);
            if (member)
            {
                Assert.Throws<InvalidOperationException>(() =>
                    WProtoFacade.TryDeserialize(bytes, out OmittedValueVolume _)
                );
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.ProtoDeserialize<OmittedValueVolume>(bytes)
                );
                return;
            }

            Assert.Throws<InvalidOperationException>(() =>
                WProtoFacade.TryDeserialize(bytes, out Uri _)
            );
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.ProtoDeserialize<Uri>(bytes)
            );
        }
    }
}
