// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.Serialization;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using ProtoBuf;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using Serializer = WallstopStudios.UnityHelpers.Core.Serialization.Serializer;

    /// <summary>
    /// Regression tests covering the typed failures on reads and writes.
    /// In particular, null input must never reach <c>new MemoryStream(null)</c>.
    /// Codec rejections keep their original causes, and unrelated callback errors pass through.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SerializerExceptionContractTests
    {
        private static IEnumerable<TestCaseData> AllBadInputCases()
        {
            byte[][] badBytes =
            {
                null,
                Array.Empty<byte>(),
                new byte[] { 0xFF },
                new byte[] { 0xFF, 0xFE, 0xFD, 0xFC, 0xFB, 0xFA },
            };
            foreach (byte[] b in badBytes)
            {
                yield return new TestCaseData(b);
            }
        }

        private static IEnumerable<TestCaseData> UnserializableCases()
        {
            NotSerializable value = new();
#pragma warning disable CS0618
            yield return new TestCaseData(value, SerializationType.SystemBinary);
#pragma warning restore CS0618
            yield return new TestCaseData(value, SerializationType.Protobuf);
            yield return new TestCaseData(new Failing(), SerializationType.Json);
        }

        private static Link ExcessivelyDeepValue()
        {
            const int ExcessiveDepth = 70;
            Link root = new();
            Link current = root;
            for (int depth = 0; depth < ExcessiveDepth; ++depth)
            {
                current.Child = new Link();
                current = current.Child;
            }

            return root;
        }

        private static SerializationCorruptDataException AssertEncodeFailure<T, TCause>(
            SerializationFormat format,
            TestDelegate write
        )
            where TCause : Exception
        {
            SerializationCorruptDataException error =
                Assert.Throws<SerializationCorruptDataException>(write);
            Assert.AreEqual(format, error.Format);
            Assert.AreEqual(SerializationOperation.Serialize, error.Operation);
            Assert.AreEqual(SerializationStage.Encode, error.Stage);
            Assert.AreEqual(typeof(T), error.DeclaredType);
            Assert.IsInstanceOf<TCause>(error.InnerException);
            return error;
        }

        private static void AssertGetterFailure<T>(
            SerializationFormat format,
            Exception cause,
            TestDelegate write
        )
        {
#if ENABLE_IL2CPP || (UNITY_WEBGL && !UNITY_EDITOR)
            if (cause is SerializationFailureException)
            {
                Assert.AreSame(cause, Assert.Catch(write));
                return;
            }

            SerializationCorruptDataException error = AssertEncodeFailure<T, Exception>(
                format,
                write
            );
            Assert.AreSame(cause, error.InnerException);
#else
            // System.Text.Json can surface the getter through its own reflection wrapper.
            Assert.AreSame(cause, Assert.Catch(write).GetBaseException());
#endif
        }

        private static void AssertMissingProtobufContract<T>(T value, bool forceRuntimeType)
        {
            byte[] buffer = { 1, 2, 3 };
            byte[] original = buffer;
            AssertEncodeFailure<T, InvalidOperationException>(SerializationFormat.Protobuf, () =>
                Serializer.ProtoSerialize(value, forceRuntimeType)
            );
            AssertEncodeFailure<T, InvalidOperationException>(SerializationFormat.Protobuf, () =>
                Serializer.ProtoSerialize(value, ref buffer, forceRuntimeType)
            );
            Assert.AreSame(original, buffer);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, buffer);
        }

        private static void AssertOnlySerializationFailure(TestDelegate action)
        {
            try
            {
                action();
                // Successful decoding is allowed here; only leaked framework exceptions violate this contract.
            }
            catch (SerializationFailureException) { }
            catch (Exception other)
            {
                Assert.Fail(
                    "Serializer leaked a non-SerializationFailureException type: "
                        + other.GetType().FullName
                        + ": "
                        + other.Message
                );
            }
        }

        [Test]
        public void ProtoDeserializeNullBytesThrowsSerializationInputException()
        {
            SerializationInputException ex = Assert.Throws<SerializationInputException>(() =>
                Serializer.ProtoDeserialize<Sample>(null)
            );
            Assert.AreEqual(SerializationFormat.Protobuf, ex.Format);
            Assert.AreEqual(SerializationOperation.Deserialize, ex.Operation);
            Assert.AreEqual(SerializationStage.InputValidation, ex.Stage);
            Assert.AreEqual(typeof(Sample), ex.DeclaredType);
            Assert.IsTrue(ex.InnerException == null);
            StringAssert.Contains("Protobuf", ex.Message);
            StringAssert.Contains("null", ex.Message);
        }

        [Test]
        public void ProtoDeserializeWithTypeNullBytesThrowsSerializationInputException()
        {
            Assert.Throws<SerializationInputException>(() =>
                Serializer.ProtoDeserialize<object>(null, typeof(Sample))
            );
        }

        [Test]
        public void JsonDeserializeBytesNullBytesThrowsSerializationInputException()
        {
            SerializationInputException ex = Assert.Throws<SerializationInputException>(() =>
                Serializer.JsonDeserialize<Sample>((byte[])null)
            );
            Assert.AreEqual(SerializationFormat.Json, ex.Format);
            Assert.IsTrue(ex.InnerException == null);
        }

        [Test]
        public void JsonDeserializeStringNullStringThrowsSerializationInputException()
        {
            Assert.Throws<SerializationInputException>(() =>
                Serializer.JsonDeserialize<Sample>((string)null)
            );
        }

        [Test]
        public void JsonDeserializeFastNullBytesThrowsSerializationInputException()
        {
            SerializationInputException ex = Assert.Throws<SerializationInputException>(() =>
                Serializer.JsonDeserializeFast<Sample>(null)
            );
            Assert.AreEqual(SerializationFormat.JsonFast, ex.Format);
        }

        [Test]
        public void BinaryDeserializeNullBytesThrowsSerializationInputException()
        {
            SerializationInputException ex = Assert.Throws<SerializationInputException>(() =>
                Serializer.BinaryDeserialize<Sample>(null)
            );
            Assert.AreEqual(SerializationFormat.Binary, ex.Format);
        }

        [Test]
        public void DispatcherDeserializeNullBytesRoutesToInputException(
            [Values(SerializationType.Protobuf, SerializationType.Json)]
                SerializationType serializationType
        )
        {
            Assert.Throws<SerializationInputException>(() =>
                Serializer.Deserialize<Sample>(null, serializationType)
            );
        }

        [Test]
        public void ProtoDeserializeEmptyBytesReturnsTheAllDefaultsValue()
        {
            Sample value = Serializer.ProtoDeserialize<Sample>(Array.Empty<byte>());

            Assert.IsTrue(value != null);
            Assert.AreEqual(0, value.Id);
            Assert.IsTrue(value.Name == null);
        }

        [Test]
        public void JsonDeserializeBytesEmptyBytesThrowsSerializationInputException()
        {
            Assert.Throws<SerializationInputException>(() =>
                Serializer.JsonDeserialize<Sample>(Array.Empty<byte>())
            );
        }

        [Test]
        public void JsonDeserializeStringEmptyStringThrowsSerializationInputException()
        {
            Assert.Throws<SerializationInputException>(() =>
                Serializer.JsonDeserialize<Sample>(string.Empty)
            );
        }

        [Test]
        public void BinaryDeserializeEmptyBytesThrowsSerializationInputException()
        {
            Assert.Throws<SerializationInputException>(() =>
                Serializer.BinaryDeserialize<Sample>(Array.Empty<byte>())
            );
        }

        [Test]
        public void ProtoDeserializeGarbageBytesThrowsSerializationCorruptDataException()
        {
            byte[] garbage = { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
            SerializationCorruptDataException ex = Assert.Throws<SerializationCorruptDataException>(
                () =>
                    Serializer.ProtoDeserialize<Sample>(garbage)
            );
            Assert.AreEqual(SerializationFormat.Protobuf, ex.Format);
            Assert.AreEqual(SerializationStage.Decode, ex.Stage);
            Assert.AreEqual(typeof(Sample), ex.DeclaredType);
            Assert.IsTrue(
                ex.InnerException != null,
                "InnerException must preserve the underlying codec failure."
            );
            StringAssert.Contains("byte[" + garbage.Length, ex.Message);
        }

        [Test]
        public void JsonDeserializeBytesGarbageBytesThrowsSerializationCorruptDataException()
        {
            byte[] garbage = { 0xFF, 0xFE, 0xFD };
            SerializationCorruptDataException ex = Assert.Throws<SerializationCorruptDataException>(
                () =>
                    Serializer.JsonDeserialize<Sample>(garbage)
            );
            Assert.AreEqual(SerializationFormat.Json, ex.Format);
            Assert.IsTrue(ex.InnerException != null);
        }

        [Test]
        public void JsonDeserializeStringGarbageThrowsSerializationCorruptDataException()
        {
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserialize<Sample>("not json {{{")
            );
        }

        [Test]
        public void JsonDeserializeFastGarbageThrowsSerializationCorruptDataException()
        {
            byte[] garbage = { 0xFF };
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonDeserializeFast<Sample>(garbage)
            );
        }

        [Test]
        public void BinaryDeserializeGarbageThrowsSerializationCorruptDataException()
        {
            byte[] garbage = { 0x00, 0x01, 0x02, 0x03 };
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.BinaryDeserialize<Sample>(garbage)
            );
        }

        [Test]
        public void ProtoDeserializeUnresolvedInterfaceThrowsSerializationTypeException()
        {
            byte[] data = Serializer.ProtoSerialize<IUnregistered>(new Unregistered { X = 1 });
            SerializationTypeException ex = Assert.Throws<SerializationTypeException>(() =>
                Serializer.ProtoDeserialize<IUnregistered>(data)
            );
            Assert.AreEqual(SerializationFormat.Protobuf, ex.Format);
            Assert.AreEqual(SerializationStage.TypeResolution, ex.Stage);
            Assert.AreEqual(typeof(IUnregistered), ex.DeclaredType);
        }

        [Test]
        public void DeserializeUnknownSerializationTypeThrowsConfiguration()
        {
            byte[] data = { 0x00 };
            Assert.Throws<SerializationConfigurationException>(() =>
                Serializer.Deserialize<Sample>(data, (SerializationType)9999)
            );
        }

        [Test]
        public void SerializeUnknownSerializationTypeThrowsConfiguration()
        {
            Assert.Throws<SerializationConfigurationException>(() =>
                Serializer.Serialize(new Sample(), (SerializationType)9999)
            );
        }

        [TestCaseSource(nameof(UnserializableCases))]
        public void SerializeWrapsEveryFormatFailure(
            object value,
            SerializationType serializationType
        )
        {
            byte[] buffer = null;
            SerializationFailureException direct = Assert.Throws<SerializationCorruptDataException>(
                () =>
                    Serializer.Serialize(value, serializationType)
            );
            SerializationFailureException buffered =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.Serialize(value, serializationType, ref buffer)
                );

            foreach (SerializationFailureException failure in new[] { direct, buffered })
            {
                Assert.IsTrue(failure.InnerException != null);
                Assert.AreEqual(SerializationOperation.Serialize, failure.Operation);
                Assert.AreEqual(SerializationStage.Encode, failure.Stage);
            }
        }

        [Test]
        public void BinaryWritersPreserveTheFormatterFailure()
        {
            NotSerializable value = new();
            byte[] buffer = { 1, 2, 3 };
            AssertEncodeFailure<NotSerializable, SerializationException>(
                SerializationFormat.Binary,
                () => Serializer.BinarySerialize(value)
            );
            AssertEncodeFailure<NotSerializable, SerializationException>(
                SerializationFormat.Binary,
                () => Serializer.BinarySerialize(value, ref buffer)
            );
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, buffer);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProtobufWritersReportAMissingContract(bool forceRuntimeType)
        {
            AssertMissingProtobufContract(new NotSerializable(), forceRuntimeType);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProtobufWritersReportAMissingCollectionItemContract(bool forceRuntimeType)
        {
            NotSerializable[] items = { new NotSerializable() };
            AssertMissingProtobufContract(new Deque<NotSerializable>(items), forceRuntimeType);
            AssertMissingProtobufContract(
                new CyclicBuffer<NotSerializable>(4, items),
                forceRuntimeType
            );
        }

        [Test]
        public void ProtobufCollectionPreparationPreservesAnExistingFailure()
        {
            RefusingComparer comparer = new();
            SerializableHashSet<NotSerializable> set = new(comparer) { new NotSerializable() };
            set.OnBeforeSerialize();
            set.Add(new NotSerializable());
            comparer.Failure = new SerializationInputException(
                SerializationFormat.Protobuf,
                SerializationOperation.Serialize,
                typeof(NotSerializable),
                "item",
                "refused"
            );

            byte[] buffer = { 1, 2, 3 };
            Assert.AreSame(comparer.Failure, Assert.Catch(() => Serializer.ProtoSerialize(set)));
            Assert.AreSame(
                comparer.Failure,
                Assert.Catch(() => Serializer.ProtoSerialize(set, ref buffer))
            );
            Assert.AreSame(
                comparer.Failure,
                Assert.Catch(() => Serializer.Serialize(set, SerializationType.Protobuf))
            );
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, buffer);
        }

        [Test]
        public void JsonWritersReportExcessiveDepthAndLeaveTheBufferUntouched()
        {
            Link root = ExcessivelyDeepValue();
            byte[] buffer = { 1, 2, 3 };
            const SerializationFormat Format = SerializationFormat.Json;
            AssertEncodeFailure<Link, JsonException>(Format, () => Serializer.JsonSerialize(root));
            AssertEncodeFailure<Link, JsonException>(Format, () =>
                Serializer.JsonSerialize(root, ref buffer)
            );
            AssertEncodeFailure<Link, JsonException>(SerializationFormat.JsonFast, () =>
                Serializer.JsonSerializeFast(root)
            );
            AssertEncodeFailure<Link, JsonException>(SerializationFormat.JsonFast, () =>
                Serializer.JsonSerializeFast(root, ref buffer)
            );
            AssertEncodeFailure<Link, JsonException>(Format, () =>
                Serializer.JsonSerialize(root, Serializer.CreateFastJsonOptions())
            );
            AssertEncodeFailure<Link, JsonException>(Format, () => Serializer.JsonStringify(root));
            AssertEncodeFailure<Link, JsonException>(Format, () =>
                Serializer.JsonStringify(root, pretty: true)
            );
            AssertEncodeFailure<Link, JsonException>(Format, () =>
                Serializer.Serialize(root, SerializationType.Json)
            );
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, buffer);
        }

        [Test]
        public void ConstructorOnlyJsonWritersRejectIncompleteObjects()
        {
            JsonException cause = new();
            ConstructorSave save = new(cause);
            byte[] buffer = { 1, 2, 3 };
            byte[] original = buffer;
            const SerializationFormat Format = SerializationFormat.Json;
            AssertGetterFailure<ConstructorSave>(Format, cause, () =>
                Serializer.JsonStringify(save)
            );
            AssertGetterFailure<object>(Format, cause, () =>
                Serializer.JsonStringify<object>(save)
            );
            AssertGetterFailure<ConstructorSave>(Format, cause, () =>
                Serializer.JsonSerialize(save)
            );
            AssertGetterFailure<object>(Format, cause, () =>
                Serializer.JsonSerialize<object>(save, ref buffer)
            );
            AssertGetterFailure<ConstructorSave>(SerializationFormat.JsonFast, cause, () =>
                Serializer.JsonSerializeFast(save)
            );
            AssertGetterFailure<ConstructorSave>(SerializationFormat.JsonFast, cause, () =>
                Serializer.JsonSerializeFast(save, ref buffer)
            );
            Assert.AreSame(original, buffer);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, buffer);

            ConstructorSave valid = new(null);
            Assert.AreEqual(
                "{\"Gold\":50,\"Progress\":\"level10\"}",
                Serializer.JsonStringify(valid)
            );
            Assert.AreEqual(
                "{\"Progress\":\"level10\"}",
                Encoding.UTF8.GetString(Serializer.JsonSerializeFast(valid))
            );
        }

        [Test]
        public void ConstructorOnlyJsonWritersPreserveNestedGetterFailures()
        {
            Exception[] causes =
            {
                new InvalidOperationException(),
                new SerializationInputException(
                    SerializationFormat.Json,
                    SerializationOperation.Serialize,
                    typeof(ConstructorSave),
                    "progress",
                    "refused"
                ),
            };
            foreach (Exception cause in causes)
            {
                ConstructorLink root = new(new ConstructorSave(cause));
                AssertGetterFailure<ConstructorLink>(SerializationFormat.Json, cause, () =>
                    Serializer.JsonStringify(root)
                );
                AssertGetterFailure<ConstructorLink>(SerializationFormat.Json, cause, () =>
                    Serializer.Serialize(root, SerializationType.Json)
                );
                AssertGetterFailure<ConstructorLink>(SerializationFormat.JsonFast, cause, () =>
                    Serializer.JsonSerializeFast(root)
                );
            }
        }

        [Test]
        public void ConstructorOnlyJsonFileWritersKeepThePreviousSaveWhenAReadFails()
        {
            JsonException cause = new();
            ConstructorSave save = new(cause);
            const string Previous = "{\"Gold\":50,\"Progress\":\"level10\"}";
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, Previous);
                Assert.IsFalse(Serializer.TryWriteToJsonFile(save, path));
                Assert.AreEqual(Previous, File.ReadAllText(path));
                AssertGetterFailure<ConstructorSave>(SerializationFormat.Json, cause, () =>
                    Serializer.WriteToJsonFile(save, path)
                );
                Task write = Serializer.WriteToJsonFileAsync(save, path);
                Assert.IsTrue(write.IsFaulted);
                AssertGetterFailure<ConstructorSave>(SerializationFormat.Json, cause, () =>
                    write.GetAwaiter().GetResult()
                );
                Assert.AreEqual(Previous, File.ReadAllText(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(0, 64)]
        public void ConstructorOnlyJsonWritersEnforceTheObjectDepthLimit(int maximum, int limit)
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.MaxDepth = maximum;
            ConstructorLink boundary = new(null);
            for (int depth = 1; depth < limit; ++depth)
            {
                boundary = new ConstructorLink(boundary);
            }

            string text = Serializer.JsonStringify(boundary, options);
            Assert.AreEqual(limit, text.Split('{').Length - 1);
            CollectionAssert.AreEqual(
                Encoding.UTF8.GetBytes(text),
                Serializer.JsonSerialize(boundary, options)
            );

            ConstructorLink overflow = new(boundary);
            byte[] buffer = { 1, 2, 3 };
            const SerializationFormat Format = SerializationFormat.Json;
            AssertEncodeFailure<ConstructorLink, JsonException>(Format, () =>
                Serializer.JsonStringify(overflow, options)
            );
            AssertEncodeFailure<ConstructorLink, JsonException>(Format, () =>
                Serializer.JsonSerialize(overflow, options, ref buffer)
            );
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, buffer);
        }

        [Test]
        public void ConstructorOnlyJsonCyclesHonorReferenceHandling()
        {
            ConstructorLink cycle = new(null);
            cycle.Child = cycle;
            const string Expected = "{\"Child\":null}";
            Assert.AreEqual(Expected, Serializer.JsonStringify(cycle));
            Assert.AreEqual(Expected, Encoding.UTF8.GetString(Serializer.JsonSerialize(cycle)));
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.MaxDepth = 1;
            Assert.AreEqual(Expected, Serializer.JsonStringify(cycle, options));
            AssertEncodeFailure<ConstructorLink, JsonException>(SerializationFormat.JsonFast, () =>
                Serializer.JsonSerializeFast(cycle)
            );
        }

        [Test]
        public void JsonWritersReportAnUnsupportedValueWithCustomOptions()
        {
            JsonSerializerOptions options = new();
            options.Converters.Add(new RefusingConverter(new NotSupportedException()));
            byte[] buffer = { 1, 2, 3 };
            const SerializationFormat Format = SerializationFormat.Json;
            AssertEncodeFailure<int, NotSupportedException>(Format, () =>
                Serializer.JsonStringify(5, options)
            );
            AssertEncodeFailure<int, NotSupportedException>(Format, () =>
                Serializer.JsonSerialize(5, options)
            );
            AssertEncodeFailure<int, NotSupportedException>(Format, () =>
                Serializer.JsonSerialize(5, options, ref buffer)
            );
            AssertEncodeFailure<int, NotSupportedException>(Format, () =>
                Serializer.JsonSerialize(5, options, 32, ref buffer)
            );
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, buffer);
        }

        [Test]
        public void JsonFileWritersReportEncodeFailuresBeforeReplacingTheFile()
        {
            Link value = ExcessivelyDeepValue();
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            const string Previous = "previous save";
            const SerializationFormat Format = SerializationFormat.Json;
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, Previous);
                AssertEncodeFailure<Link, JsonException>(Format, () =>
                    Serializer.WriteToJsonFile(value, path)
                );
                AssertEncodeFailure<Link, JsonException>(Format, () =>
                    Serializer.WriteToJsonFile(value, path, options)
                );
                Assert.IsFalse(Serializer.TryWriteToJsonFile(value, path));

                Task[] writes =
                {
                    Serializer.WriteToJsonFileAsync(value, path),
                    Serializer.WriteToJsonFileAsync(value, path, options),
                    Serializer.WriteToJsonFileAsync(value, path, false, CancellationToken.None),
                };
                foreach (Task write in writes)
                {
                    Assert.IsTrue(write.IsFaulted);
                    AssertEncodeFailure<Link, JsonException>(Format, () =>
                        write.GetAwaiter().GetResult()
                    );
                }

                Assert.AreEqual(Previous, File.ReadAllText(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void DirectJsonWritersKeepExistingFailuresAndUnrelatedCallbackExceptions()
        {
            Exception[] errors =
            {
                new SerializationInputException(
                    SerializationFormat.Json,
                    SerializationOperation.Serialize,
                    typeof(int),
                    "input",
                    "refused"
                ),
                new InvalidOperationException(),
                new OperationCanceledException(),
            };
            foreach (Exception error in errors)
            {
                JsonSerializerOptions options = new();
                options.Converters.Add(new RefusingConverter(error));
                Assert.AreSame(error, Assert.Catch(() => Serializer.JsonStringify(5, options)));
                Assert.AreSame(error, Assert.Catch(() => Serializer.JsonSerialize(5, options)));
            }
        }

        [Test]
        public void SerializeNullAsBinaryThrowsSerializationInputException()
        {
            byte[] buffer = null;
#pragma warning disable CS0618
            Assert.Throws<SerializationInputException>(() =>
                Serializer.Serialize<string>(null, SerializationType.SystemBinary)
            );
            Assert.Throws<SerializationInputException>(() =>
                Serializer.Serialize<string>(null, SerializationType.SystemBinary, ref buffer)
            );
#pragma warning restore CS0618
        }

        [Test]
        public void SerializeWithBufferUnknownSerializationTypeThrowsConfiguration()
        {
            byte[] buffer = null;
            Assert.Throws<SerializationConfigurationException>(() =>
                Serializer.Serialize(new Sample(), (SerializationType)9999, ref buffer)
            );
        }

        [Test, Timeout(5000)]
        public void PooledArrayBufferWriterDisposedOperationsFailFast()
        {
            using WallstopStudios.UnityHelpers.Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter writer);
            writer.Dispose();

            Assert.Throws<ObjectDisposedException>(() => _ = writer.WrittenCount);
            Assert.Throws<ObjectDisposedException>(() => _ = writer.WrittenSpan);
            Assert.Throws<ObjectDisposedException>(() => writer.Advance(1));
            Assert.Throws<ObjectDisposedException>(() => writer.GetMemory(1));
            Assert.Throws<ObjectDisposedException>(() => writer.GetSpan(1));
            Assert.Throws<ObjectDisposedException>(() => writer.Preallocate(1));
            byte[] destination = null;
            Assert.Throws<ObjectDisposedException>(() => writer.ToArrayExact(ref destination));
        }

        [Test, Timeout(5000)]
        public void PooledArrayBufferWriterInvalidAdvanceLeavesStateUnchanged()
        {
            using WallstopStudios.UnityHelpers.Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter writer);
            int available = writer.GetSpan().Length;

            Assert.Throws<ArgumentOutOfRangeException>(() => writer.Advance(-1));
            Assert.AreEqual(0, writer.WrittenCount);
            Assert.Throws<ArgumentOutOfRangeException>(() => writer.Advance(available + 1));
            Assert.AreEqual(0, writer.WrittenCount);
        }

        [Test, Timeout(5000)]
        public void PooledArrayBufferWriterNegativeSizeHintsLeaveStateUnchanged()
        {
            using WallstopStudios.UnityHelpers.Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter writer);

            Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetMemory(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetSpan(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => writer.Preallocate(-1));
            Assert.AreEqual(0, writer.WrittenCount);
        }

        [Test, Timeout(5000)]
        public void PooledArrayBufferWriterCapacityOverflowLeavesStateUnchanged()
        {
            using WallstopStudios.UnityHelpers.Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter writer);
            int available = writer.GetSpan().Length;
            writer.Advance(available);

            Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetSpan(int.MaxValue));
            Assert.AreEqual(available, writer.WrittenCount);
        }

        [Test]
        public void ProtoDeserializeWithTypeNullTypeThrowsConfiguration()
        {
            byte[] data = Serializer.ProtoSerialize(new Sample { Id = 1 });
            Assert.Throws<SerializationConfigurationException>(() =>
                Serializer.ProtoDeserialize<object>(data, null)
            );
        }

        [TestCaseSource(nameof(AllBadInputCases))]
        public void EveryDeserializerBadInputThrowsOnlySerializationFailure(byte[] bad)
        {
            AssertOnlySerializationFailure(() => Serializer.ProtoDeserialize<Sample>(bad));
            AssertOnlySerializationFailure(() => Serializer.JsonDeserialize<Sample>(bad));
            AssertOnlySerializationFailure(() => Serializer.JsonDeserializeFast<Sample>(bad));
            AssertOnlySerializationFailure(() => Serializer.BinaryDeserialize<Sample>(bad));
            AssertOnlySerializationFailure(() =>
                Serializer.Deserialize<Sample>(bad, SerializationType.Protobuf)
            );
            AssertOnlySerializationFailure(() =>
                Serializer.Deserialize<Sample>(bad, SerializationType.Json)
            );
        }

        /*
            A null-payload pipeline must preserve the package failure type instead of leaking a MemoryStream
            argument exception.
        */

        [Test]
        public void ScreenshotRegressionNullPayloadInPipelineNeverLeaksMemoryStreamException()
        {
            byte[][] payloads = { null };
            foreach (byte[] payload in payloads)
            {
                try
                {
                    _ = Serializer.ProtoDeserialize<Sample>(payload);
                    Assert.Fail("Expected SerializationInputException to be thrown.");
                }
                catch (SerializationInputException) { }
                catch (ArgumentNullException ane)
                {
                    Assert.Fail(
                        "Regression: legacy MemoryStream(buffer:null) ArgumentNullException leaked: "
                            + ane.Message
                    );
                }
            }
        }

        [ProtoContract]
        private sealed class Sample
        {
            [ProtoMember(1)]
            public int Id { get; set; }

            [ProtoMember(2)]
            public string Name { get; set; }
        }

        private sealed class Link
        {
            public Link Child { get; set; }
        }

        private sealed class ConstructorSave
        {
            public int Gold => 50;

            [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            public string Progress => _failure == null ? "level10" : throw _failure;

            [JsonIgnore]
            public string Excluded => throw new InvalidOperationException();

            private readonly Exception _failure;

            public ConstructorSave(Exception failure)
            {
                _failure = failure;
            }
        }

        private sealed class ConstructorLink
        {
            public object Child { get; set; }

            public ConstructorLink(object child)
            {
                Child = child;
            }
        }

        private sealed class RefusingConverter : JsonConverter<int>
        {
            private readonly Exception _failure;

            public RefusingConverter(Exception failure)
            {
                _failure = failure;
            }

            public override int Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return reader.GetInt32();
            }

            public override void Write(
                Utf8JsonWriter writer,
                int value,
                JsonSerializerOptions options
            )
            {
                throw _failure;
            }
        }

        private sealed class RefusingComparer : IEqualityComparer<NotSerializable>
        {
            internal SerializationInputException Failure { get; set; }

            public bool Equals(NotSerializable left, NotSerializable right)
            {
                return ReferenceEquals(left, right);
            }

            public int GetHashCode(NotSerializable item)
            {
                if (Failure != null)
                {
                    throw Failure;
                }

                return item.Value;
            }
        }

        // The generated collection registrar needs to name this item even though it has no codec.
        internal sealed class NotSerializable
        {
            public int Value { get; set; } = 1;
        }

        private sealed class Failing
        {
            public int Value => throw new InvalidOperationException("A property refused.");
        }

        private interface IUnregistered { }

        [ProtoContract]
        private sealed class Unregistered : IUnregistered
        {
            [ProtoMember(1)]
            public int X { get; set; }
        }
    }
}
