// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System.IO;
    using System.Text;
    using System.Text.Json;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Exercises the optional JSON demo shape in the stripped player.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class WJsonSampleSaveTests
    {
        private const string Stored =
            "{\"position\":{\"x\":1,\"y\":2,\"z\":3},\"rotation\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},"
            + "\"color\":{\"r\":2,\"g\":0.5,\"b\":0.25,\"a\":1},"
            + "\"screenRect\":{\"x\":10,\"y\":20,\"width\":1920,\"height\":1080}}";

        [Test]
        public void DemoFastBytesKeepEveryFieldOfTheStoredSave()
        {
            WJsonSampleSave value = new()
            {
                position = new Vector3(1f, 2f, 3f),
                rotation = new Quaternion(0f, 0f, 0f, 1f),
                color = new Color(2f, 0.5f, 0.25f, 1f),
                screenRect = new Rect(10f, 20f, 1920f, 1080f),
            };
            JsonSerializerOptions fast = SerializerEncoding.FastJsonOptions;
            Assert.IsFalse(fast.IncludeFields);
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonSampleSave>(fast));
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonSampleSave>());
            Assert.IsTrue(
                Serializer.IsJsonGenerated<WJsonSampleSave>(SerializerEncoding.PrettyJsonOptions)
            );

            byte[] bytes = Serializer.JsonSerializeFast(value);
            Assert.AreEqual(Stored, Encoding.UTF8.GetString(bytes));
            Assert.AreEqual(Stored, Serializer.JsonStringify(value));
            Assert.AreEqual(value, Serializer.JsonDeserializeFast<WJsonSampleSave>(bytes));
            Assert.AreEqual(value, Serializer.JsonDeserialize<WJsonSampleSave>(Stored));
            string pretty = Serializer.JsonStringify(value, pretty: true);
            Assert.AreEqual(
                value,
                Serializer.JsonDeserializeFast<WJsonSampleSave>(Encoding.UTF8.GetBytes(pretty))
            );
            Assert.IsTrue(
                WJsonCodecs.TryRead(
                    bytes,
                    typeof(WJsonSampleSave),
                    fast,
                    out WJsonSampleSave generated
                )
            );
            Assert.AreEqual(value, generated);
        }

        [Test]
        public void DemoEulerRotationAndHdrColorRoundTripInBothFormats()
        {
            WJsonSampleSave save = new()
            {
                position = new Vector3(1f, 2f, 3f),
                rotation = Quaternion.Euler(10f, 20f, 30f),
                color = new Color(1.2f, 0.5f, 0.3f, 1f),
                screenRect = new Rect(10f, 20f, 1920f, 1080f),
            };
            string pretty = Serializer.JsonStringify(save, pretty: true);
            byte[] fast = Serializer.JsonSerializeFast(save);
            Assert.AreEqual(save, Serializer.JsonDeserialize<WJsonSampleSave>(pretty));
            Assert.AreEqual(save, Serializer.JsonDeserializeFast<WJsonSampleSave>(fast));
        }

        [Test]
        public void DemoGeneratedWriterMatchesTheFastPreset()
        {
            JsonSerializerOptions fast = SerializerEncoding.FastJsonOptions;
            Assert.IsTrue(
                WJsonCodecs.TryGetCodec(typeof(WJsonSampleSave), fast, out WJsonCodec codec)
            );
            Assert.IsInstanceOf<WJsonObjectCodec<WJsonSampleSave>>(codec);
            WJsonSampleSave value = Serializer.JsonDeserialize<WJsonSampleSave>(Stored);
            using MemoryStream buffer = new();
            Utf8JsonWriter writer = new(buffer);
            try
            {
                Assert.IsTrue(WJsonCodecs.TryWrite(writer, value, codec, fast));
            }
            finally
            {
                writer.Dispose();
            }

            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(Stored), buffer.ToArray());
            Assert.IsFalse(Serializer.IsJsonGenerated<WJsonSampleSave[]>(fast));
            Assert.IsFalse(WJsonCodecs.TryGetCodec(typeof(WJsonSampleSave[]), fast, out _));
        }

        [Test]
        public void DemoEmptySaveKeepsDefaultsAndInvalidInputIsRejected()
        {
            Assert.AreEqual(
                default(WJsonSampleSave),
                Serializer.JsonDeserializeFast<WJsonSampleSave>(Encoding.UTF8.GetBytes("{}"))
            );
            byte[] malformed = Encoding.UTF8.GetBytes("{\"position\":");
            Assert.IsFalse(
                Serializer.TryJsonDeserializeFast(malformed, out WJsonSampleSave decoded)
            );
            Assert.AreEqual(default(WJsonSampleSave), decoded);
        }
    }
}
