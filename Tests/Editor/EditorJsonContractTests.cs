// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Validation.Continuous;

    /// <summary>Checks the JSON copied, persisted and exported by the editor.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class EditorJsonContractTests
    {
        private static void CheckContract<T>(T value)
        {
            CheckContract(value, SerializerEncoding.NormalJsonOptions);
            CheckContract(value, SerializerEncoding.PrettyJsonOptions);
            CheckContract(value, SerializerEncoding.FastJsonOptions);
        }

        private static void CheckContract<T>(T value, JsonSerializerOptions options)
        {
            Assert.IsTrue(Serializer.IsJsonGenerated<T>(options), typeof(T).Name);
            Assert.IsTrue(WJsonCodecs.TryGetCodec(typeof(T), options, out WJsonCodec codec));
            Assert.IsInstanceOf<WJsonObjectCodec<T>>(codec);
            byte[] expected = JsonSerializer.SerializeToUtf8Bytes(value, options);
            string stored = Encoding.UTF8.GetString(expected);
            using MemoryStream buffer = new();
            // Explicit disposal keeps this assembly independent of Microsoft.Bcl.AsyncInterfaces.
            Utf8JsonWriter writer = new(
                buffer,
                new JsonWriterOptions { Indented = options.WriteIndented }
            );
            try
            {
                Assert.IsTrue(WJsonCodecs.TryWrite(writer, value, codec, options));
            }
            finally
            {
                writer.Dispose();
            }
            CollectionAssert.AreEqual(expected, buffer.ToArray());

            Assert.IsTrue(WJsonCodecs.TryReadText(stored, typeof(T), options, out T generated));
            CollectionAssert.AreEqual(
                expected,
                JsonSerializer.SerializeToUtf8Bytes(generated, options)
            );
            Assert.AreEqual(stored, Serializer.JsonStringify(value, options));
            // The byte overload keeps the compact writer even when Pretty indents text.
            JsonSerializerOptions compact = options.WriteIndented
                ? new JsonSerializerOptions(options) { WriteIndented = false }
                : options;
            byte[] expectedBytes = JsonSerializer.SerializeToUtf8Bytes(value, compact);
            byte[] bytes = Serializer.JsonSerialize(value, options);
            CollectionAssert.AreEqual(expectedBytes, bytes);
            T reference = JsonSerializer.Deserialize<T>(bytes, options);
            T restored = Serializer.JsonDeserialize<T>(expected, options: options);
            Assert.AreEqual(
                JsonSerializer.Serialize(reference, SerializerEncoding.NormalJsonOptions),
                JsonSerializer.Serialize(restored, SerializerEncoding.NormalJsonOptions)
            );
            CollectionAssert.AreEqual(expectedBytes, Serializer.JsonSerialize(restored, options));
        }

        [Test]
        public void ProfileCopiesUseTheGeneratedContractAndListsKeepTheirFallback()
        {
            SpriteSettings profile = new()
            {
                matchBy = SpriteSettings.MatchMode.PathContains,
                matchPattern = "Tiles/é & <floor>",
                priority = int.MinValue,
                applyPivot = true,
                pivot = new Vector2(0.25f, 0.75f),
                extrudeEdges = uint.MaxValue,
                name = null,
            };
            CheckContract(profile);
            string json = Serializer.JsonStringify(profile);
            SpriteSettings copy = Serializer.JsonDeserialize<SpriteSettings>(json);
            Assert.AreEqual(profile.priority, copy.priority);
            Assert.AreEqual(profile.matchPattern, copy.matchPattern);
            Assert.AreEqual(profile.pivot, copy.pivot);
            Assert.AreEqual(profile.extrudeEdges, copy.extrudeEdges);
            Assert.IsTrue(copy.name == null);
            Assert.AreEqual("{}", Encoding.UTF8.GetString(Serializer.JsonSerializeFast(profile)));

            List<SpriteSettings> profiles = new() { profile };
            Assert.IsFalse(Serializer.IsJsonGenerated<List<SpriteSettings>>());
            Assert.IsFalse(
                WJsonCodecs.TryGetCodec(
                    typeof(List<SpriteSettings>),
                    SerializerEncoding.NormalJsonOptions,
                    out _
                )
            );
            Assert.AreEqual("[" + json + "]", Serializer.JsonStringify(profiles));
        }

        [Test]
        public void SheetAndNestedResultMatchTheStoredSettings()
        {
            CachedAlgorithmResult result = new()
            {
                algorithm = 2,
                cellWidth = 16,
                cellHeight = 8,
                confidence = 0.875f,
            };
            SpriteSheetConfig sheet = new()
            {
                pivotMode = PivotMode.Custom,
                customPivot = new Vector2(0.125f, 0.75f),
                expectedSpriteCount = 12,
                textureContentHash = "abc",
                cachedAlgorithmResult = result,
                snapToTextureDivisor = false,
            };
            CheckContract(result);
            CheckContract(sheet);
            CheckContract(new SpriteSheetConfig());
            Assert.IsTrue(Serializer.JsonDeserialize<SpriteSheetConfig>("null") == null);
        }

        [Test]
        public void TheReleasedSheetKeepsItsWireFormat()
        {
            // Captured from the package byte serializer in 3.8.0 with Pretty options.
            const string Released =
                "{\"version\":3,\"pivotMode\":\"Custom\",\"customPivot\":{\"x\":0.25,\"y\":0.75},"
                + "\"algorithm\":2,\"expectedSpriteCount\":12,\"textureContentHash\":\""
                + "6a5d439ac42bebe4c102e8739c071eed3930056129a80fa788df0fa5af668390\","
                + "\"cachedAlgorithmResult\":{\"algorithm\":4,\"cellWidth\":64,"
                + "\"cellHeight\":128,\"confidence\":0.875},\"snapToTextureDivisor\":false}";
            SpriteSheetConfig sheet = Serializer.JsonDeserialize<SpriteSheetConfig>(Released);
            Assert.AreEqual(PivotMode.Custom, sheet.pivotMode);
            Assert.AreEqual(12, sheet.expectedSpriteCount);
            Assert.AreEqual(128, sheet.cachedAlgorithmResult.cellHeight);
            Assert.AreEqual(0.875f, sheet.cachedAlgorithmResult.confidence, 1e-6f);
            Assert.AreEqual(Released, Serializer.JsonStringify(sheet));
            CollectionAssert.AreEqual(
                Encoding.UTF8.GetBytes(Released),
                Serializer.JsonSerialize(sheet, SerializerEncoding.PrettyJsonOptions)
            );
        }

        [Test]
        public void InvalidPivotCannotReplaceThePreviousSheet()
        {
            string path = Path.GetTempFileName();
            try
            {
                SpriteSheetConfig settings = new() { expectedSpriteCount = 12 };
                Serializer.WriteToJsonFile(settings, path);
                byte[] previous = File.ReadAllBytes(path);
                settings.customPivot = new Vector2(float.NaN, 0.5f);
                Assert.Throws<ArgumentException>(() => Serializer.WriteToJsonFile(settings, path));
                CollectionAssert.AreEqual(previous, File.ReadAllBytes(path));
                Assert.AreEqual(
                    12,
                    Serializer.ReadFromJsonFile<SpriteSheetConfig>(path).expectedSpriteCount
                );
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestCase(1, true, TestName = "Sheet.VersionOne.ClearsDetection")]
        [TestCase(2, false, TestName = "Sheet.VersionTwo.KeepsDetection")]
        public void EarlierSheetsKeepTheirDefaultsUntilMigration(int version, bool resetDetection)
        {
            string stored =
                "{\"version\":"
                + version.ToString(CultureInfo.InvariantCulture)
                + ",\"algorithm\":2,\"PivotMode\":\"Custom\",\"expectedSpriteCount\":\"12\","
                + "\"cachedAlgorithmResult\":{\"cellWidth\":8},\"snapToTextureDivisor\":false,"
                + "\"extra\":[{}]}";
            SpriteSheetConfig sheet = Serializer.JsonDeserialize<SpriteSheetConfig>(stored);
            Assert.AreEqual(version, sheet.version);
            Assert.AreEqual((int)AutoDetectionAlgorithm.UniformGrid, sheet.algorithm);
            Assert.AreEqual(PivotMode.Custom, sheet.pivotMode);
            Assert.AreEqual(new Vector2(0.5f, 0.5f), sheet.customPivot);
            Assert.AreEqual(12, sheet.expectedSpriteCount);
            Assert.AreEqual(8, sheet.cachedAlgorithmResult.cellWidth);
            Assert.IsFalse(sheet.snapToTextureDivisor);

            SpriteSheetConfig.MigrateConfig(sheet);
            Assert.AreEqual(SpriteSheetConfig.CurrentVersion, sheet.version);
            Assert.AreEqual(
                resetDetection
                    ? (int)AutoDetectionAlgorithm.AutoBest
                    : (int)AutoDetectionAlgorithm.UniformGrid,
                sheet.algorithm
            );
            Assert.AreEqual(
                resetDetection ? (int?)null : 8,
                sheet.cachedAlgorithmResult?.cellWidth
            );
            Assert.IsTrue(sheet.snapToTextureDivisor);
        }

        [Test]
        public void ValidationExportAndNestedRecordsMatchBothLayouts()
        {
            ValidationReport.FindingRecord finding = new()
            {
                id = "rule|42",
                message = "a \"quote\"\n& <value>",
                suppressed = true,
            };
            ValidationReport.FailureRecord failure = new()
            {
                exception = "failure",
                loadFailure = true,
            };
            ValidationReport.Document document = new()
            {
                schemaVersion = ValidationReport.SchemaVersion,
                findings = { finding, null },
                failures = { failure },
                unusedSuppressions = { "old", null },
            };
            CheckContract(finding);
            CheckContract(failure);
            CheckContract(document);

            ValidationReport.Document empty = new()
            {
                schemaVersion = ValidationReport.SchemaVersion,
            };
            Assert.AreEqual(
                JsonSerializer.Serialize(empty, Serializer.CreatePrettyJsonOptions()),
                ValidationReport.ToJson(null, null)
            );
            Assert.AreEqual(
                JsonSerializer.Serialize(empty, Serializer.CreateNormalJsonOptions()),
                ValidationReport.ToJson(null, null, false)
            );
        }

        [TestCase("{\"version\":2147483648}", TestName = "Sheet.VersionOverflow.Rejected")]
        [TestCase("{\"pivotMode\":\"bad\"}", TestName = "Sheet.UnknownPivot.Rejected")]
        [TestCase(
            "{\"cachedAlgorithmResult\":{\"confidence\":{}}}",
            TestName = "Sheet.InvalidConfidence.Rejected"
        )]
        [TestCase("{\"cachedAlgorithmResult\":", TestName = "Sheet.Truncated.Rejected")]
        public void BrokenSheetsRemainDecodeFailures(string json)
        {
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            Assert.Throws<JsonException>(() =>
                JsonSerializer.Deserialize<SpriteSheetConfig>(json, options)
            );
            SerializationCorruptDataException error =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonDeserialize<SpriteSheetConfig>(json)
                );
            Assert.IsInstanceOf<JsonException>(error.InnerException);
            Assert.IsFalse(Serializer.TryJsonDeserialize(json, out SpriteSheetConfig _));
        }

        [Test]
        public void CustomProfileMetadataControlsTheRoot()
        {
            DefaultJsonTypeInfoResolver resolver = new();
            resolver.Modifiers.Add(info =>
            {
                if (info.Type == typeof(SpriteSettings))
                {
                    foreach (JsonPropertyInfo member in info.Properties)
                    {
                        member.Name = "profile_" + member.Name;
                    }
                }
            });
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.TypeInfoResolver = resolver;
            Assert.IsFalse(Serializer.IsJsonGenerated<SpriteSettings>(options));
            string json = Serializer.JsonStringify(new SpriteSettings { priority = 56 }, options);
            StringAssert.Contains("\"profile_priority\":56", json);
            Assert.AreEqual(
                56,
                Serializer.JsonDeserialize<SpriteSettings>(json, options: options).priority
            );
        }

        [Test]
        public void ACallerConverterOwnsTheNestedResultAndMayRejectAWrite()
        {
            ResultConverter converter = new();
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.Converters.Insert(0, converter);
            Assert.IsFalse(Serializer.IsJsonGenerated<SpriteSheetConfig>(options));
            SpriteSheetConfig sheet = new()
            {
                cachedAlgorithmResult = new CachedAlgorithmResult { cellWidth = 17 },
            };
            string path = Path.GetTempFileName();
            try
            {
                Serializer.WriteToJsonFile(sheet, path, options);
                Assert.AreEqual(1, converter.Writes);
                byte[] saved = File.ReadAllBytes(path);
                StringAssert.Contains(
                    "\"cachedAlgorithmResult\":17",
                    Encoding.UTF8.GetString(saved)
                );
                SpriteSheetConfig copy = Serializer.JsonDeserialize<SpriteSheetConfig>(
                    saved,
                    options: options
                );
                Assert.AreEqual(1, converter.Reads);
                Assert.AreEqual(17, copy.cachedAlgorithmResult.cellWidth);

                sheet.cachedAlgorithmResult.cellWidth = -1;
                SerializationCorruptDataException error =
                    Assert.Throws<SerializationCorruptDataException>(() =>
                        Serializer.WriteToJsonFile(sheet, path, options)
                    );
                Assert.IsInstanceOf<JsonException>(error.InnerException);
                Assert.AreEqual(2, converter.Writes);
                CollectionAssert.AreEqual(saved, File.ReadAllBytes(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        private sealed class ResultConverter : JsonConverter<CachedAlgorithmResult>
        {
            public int Reads { get; private set; }
            public int Writes { get; private set; }

            public override CachedAlgorithmResult Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                ++Reads;
                return new CachedAlgorithmResult { cellWidth = reader.GetInt32() };
            }

            public override void Write(
                Utf8JsonWriter writer,
                CachedAlgorithmResult value,
                JsonSerializerOptions options
            )
            {
                ++Writes;
                if (value.cellWidth < 0)
                {
                    throw new JsonException();
                }
                writer.WriteNumberValue(value.cellWidth);
            }
        }
    }
}
