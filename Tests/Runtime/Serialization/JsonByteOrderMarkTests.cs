// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Serialization;

    /// <summary>Some text editors start a UTF-8 file with a byte order mark.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class JsonByteOrderMarkTests
    {
        private const string Json = "{\"_keys\":[\"ada\"],\"_values\":[3]}";

        private string _path;

        private static byte[] Encode(string json, bool withMark)
        {
            byte[] text = Encoding.UTF8.GetBytes(json);
            if (!withMark)
            {
                return text;
            }

            byte[] marked = new byte[text.Length + 3];
            marked[0] = 0xEF;
            marked[1] = 0xBB;
            marked[2] = 0xBF;
            text.CopyTo(marked, 3);
            return marked;
        }

        // A worker thread keeps the continuations away from the blocked main thread.
        private static T Wait<T>(Func<Task<T>> read)
        {
            return Task.Run(read).GetAwaiter().GetResult();
        }

        private static void Verify(SerializableDictionary<string, int> restored)
        {
            Assert.AreEqual(1, restored.Count);
            Assert.IsTrue(restored.TryGetValue("ada", out int score));
            Assert.AreEqual(3, score);
        }

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            File.Delete(_path);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EveryFileReaderAcceptsAByteOrderMark(bool withMark)
        {
            File.WriteAllBytes(_path, Encode(Json, withMark));

            Verify(Serializer.ReadFromJsonFile<SerializableDictionary<string, int>>(_path));
            Verify(
                Wait(() =>
                    Serializer.ReadFromJsonFileAsync<SerializableDictionary<string, int>>(_path)
                )
            );
            Verify(
                Wait(() =>
                    Serializer.ReadFromJsonFileAsync<SerializableDictionary<string, int>>(
                        _path,
                        CancellationToken.None
                    )
                )
            );
            Assert.IsTrue(
                Serializer.TryReadFromJsonFile(
                    _path,
                    out SerializableDictionary<string, int> restored
                )
            );
            Verify(restored);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EveryByteReaderAcceptsAByteOrderMark(bool withMark)
        {
            byte[] data = Encode(Json, withMark);

            Verify(Serializer.JsonDeserialize<SerializableDictionary<string, int>>(data));
            Verify(Serializer.JsonDeserializeFast<SerializableDictionary<string, int>>(data));
            Verify(
                Serializer.JsonDeserialize<SerializableDictionary<string, int>>(
                    data,
                    null,
                    null,
                    WJsonReadLimits.Default
                )
            );
            Verify(
                Serializer.Deserialize<SerializableDictionary<string, int>>(
                    data,
                    SerializationType.Json
                )
            );
        }

        [Test]
        public void AMarkWithoutJsonIsEmptyInput()
        {
            byte[] data = Encode(string.Empty, withMark: true);
            Assert.Throws<SerializationInputException>(() => Serializer.JsonDeserialize<int>(data));
            Assert.Throws<SerializationInputException>(() =>
                Serializer.JsonDeserializeFast<int>(data)
            );
        }

        [TestCase(new byte[] { 0xEF })]
        [TestCase(new byte[] { 0xEF, 0xBB })]
        [TestCase(new byte[] { 0xEF, 0xBB, (byte)'1' })]
        [TestCase(new byte[] { 0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, (byte)'1' })]
        public void OnlyOneWholeMarkIsSkipped(byte[] data)
        {
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<int>(data)
            );
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserializeFast<int>(data)
            );
        }
    }
}
