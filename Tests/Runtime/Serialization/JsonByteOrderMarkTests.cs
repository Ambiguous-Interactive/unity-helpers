// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Serialization;

    /// <summary>Checks JSON text encodings and byte order marks at file and buffer boundaries.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class JsonByteOrderMarkTests
    {
        private const string Json = "{\"_keys\":[\"ada\"],\"_values\":[3]}";

        private string _path;

        private static IEnumerable<TestCaseData> FileTextCases()
        {
            const string original = "A\uFFFD\U0001F680\uFEFFB";
            foreach (
                (string name, Encoding encoding, byte[] damaged) in new (string, Encoding, byte[])[]
                {
                    ("Utf8", new UTF8Encoding(false), new byte[] { 0xFF }),
                    ("MarkedUtf8", new UTF8Encoding(true), new byte[] { 0xFF }),
                    ("Utf16LittleEndian", Encoding.Unicode, new byte[] { 0, 0xD8 }),
                    ("Utf16BigEndian", Encoding.BigEndianUnicode, new byte[] { 0xD8, 0 }),
                    ("Utf32LittleEndian", Encoding.UTF32, new byte[] { 0, 0, 0x11, 0 }),
                    ("Utf32BigEndian", new UTF32Encoding(true, true), new byte[] { 0, 0x11, 0, 0 }),
                }
            )
            {
                List<byte> bytes = new(encoding.GetPreamble());
                bytes.AddRange(encoding.GetBytes($"\"{original}\""));
                yield return new TestCaseData(bytes.ToArray(), null, original).SetName(
                    $"JsonFile.{name}.PreservesUnicode"
                );

                bytes.Add(0xC3);
                yield return new TestCaseData(
                    bytes.ToArray(),
                    typeof(DecoderFallbackException),
                    null
                ).SetName($"JsonFile.{name}.RejectsIncompleteTail");

                bytes.Clear();
                bytes.AddRange(encoding.GetPreamble());
                bytes.AddRange(encoding.GetBytes("\"A"));
                bytes.AddRange(damaged);
                bytes.AddRange(encoding.GetBytes("B\""));
                yield return new TestCaseData(
                    bytes.ToArray(),
                    typeof(DecoderFallbackException),
                    null
                ).SetName($"JsonFile.{name}.RejectsDamagedValue");
            }

            yield return new TestCaseData(Encoding.UTF8.GetBytes("null"), null, null).SetName(
                "JsonFile.AcceptsNull"
            );
            yield return new TestCaseData(
                Array.Empty<byte>(),
                typeof(SerializationInputException),
                null
            ).SetName("JsonFile.RejectsEmpty");
            yield return new TestCaseData(
                Encoding.UTF8.GetPreamble(),
                typeof(SerializationInputException),
                null
            ).SetName("JsonFile.RejectsBareMark");
            yield return new TestCaseData(
                Encoding.UTF8.GetBytes("\"open"),
                typeof(SerializationCorruptDataException),
                null
            ).SetName("JsonFile.RejectsIncompleteJson");
        }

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

        [TestCaseSource(nameof(FileTextCases))]
        public void TryReadValidatesTheWholeFile(byte[] bytes, Type expectedError, string expected)
        {
            File.WriteAllBytes(_path, bytes);

            bool read = Serializer.TryReadFromJsonFile(_path, out string value);
            Assert.AreEqual(expectedError == null, read);
            Assert.AreEqual(expected, value);

            bool detailed = Serializer.TryReadFromJsonFile(_path, out value, out Exception error);
            Assert.AreEqual(read, detailed);
            Assert.AreEqual(expected, value);
            Assert.AreEqual(expectedError, error?.GetType());
            if (error is SerializationFailureException failure)
            {
                Assert.AreEqual(SerializationFormat.Json, failure.Format);
                Assert.AreEqual(SerializationOperation.Deserialize, failure.Operation);
                Assert.AreEqual(typeof(string), failure.DeclaredType);
                if (failure is SerializationCorruptDataException)
                {
                    Assert.AreEqual(SerializationStage.Decode, failure.Stage);
                    Assert.IsTrue(failure.InnerException != null);
                }
            }
            bool captured = Serializer.TryReadFromJsonFile(
                _path,
                out value,
                out byte[] snapshot,
                out error
            );
            Assert.AreEqual(read, captured);
            Assert.AreEqual(expected, value);
            Assert.AreEqual(expectedError, error?.GetType());
            CollectionAssert.AreEqual(bytes, snapshot);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_path));
        }

        [TestCase("{\"_keys\":[\"a?a\"],\"_values\":[3]}", TestName = "JsonFile.RejectsDamagedKey")]
        [TestCase(
            "{\"?\":0,\"_keys\":[\"ada\"],\"_values\":[3]}",
            TestName = "JsonFile.RejectsDamagedPropertyName"
        )]
        [TestCase(
            "{\"more\":{\"label\":\"?\"},\"_keys\":[\"ada\"],\"_values\":[3]}",
            TestName = "JsonFile.RejectsDamagedSkippedValue"
        )]
        public void TryReadRejectsDamageAnywhereInAMap(string json)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            File.WriteAllBytes(_path, bytes);
            Assert.IsTrue(
                Serializer.TryReadFromJsonFile(
                    _path,
                    out SerializableDictionary<string, int> control
                )
            );
            Assert.AreEqual(1, control.Count);

            bytes[Array.IndexOf(bytes, (byte)'?')] = 0xFF;
            File.WriteAllBytes(_path, bytes);

            Assert.IsFalse(
                Serializer.TryReadFromJsonFile(_path, out SerializableDictionary<string, int> value)
            );
            Assert.IsTrue(value == null);
            Assert.IsFalse(Serializer.TryReadFromJsonFile(_path, out control, out Exception error));
            Assert.IsTrue(control == null);
            Assert.IsInstanceOf<DecoderFallbackException>(error);
            Assert.IsFalse(
                Serializer.TryReadFromJsonFile(_path, out value, out byte[] snapshot, out error)
            );
            Assert.IsTrue(value == null);
            Assert.IsInstanceOf<DecoderFallbackException>(error);
            CollectionAssert.AreEqual(bytes, snapshot);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_path));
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
            Assert.IsTrue(Serializer.TryReadFromJsonFile(_path, out restored, out Exception error));
            Assert.IsTrue(error == null);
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
