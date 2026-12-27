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
    using WallstopStudios.UnityHelpers.Core.Animation;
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
        public void AnimationSidecarKeepsSparseFramesAndWeightedTangents()
        {
            AnimationSpriteReference sprite = new()
            {
                guid = "00112233445566778899aabbccddeeff",
                localFileId = long.MinValue,
            };
            AnimationCreatorConfig.CurveKeyframe key = new()
            {
                time = 0.25f,
                value = 12f,
                inTangent = float.NegativeInfinity,
                outTangent = float.PositiveInfinity,
                inWeight = 0.125f,
                outWeight = 0.75f,
                weightedMode = WeightedMode.Both,
            };
            AnimationCreatorConfig.AnimationDataEntry clip = new()
            {
                animationName = "épisode <雪>",
                framePaths = { "Assets/Run.png", null, "Assets/Run.png" },
                frameReferences = { sprite, null, sprite },
                framerateMode = FramerateMode.Curve,
                curveKeyframes = { key },
                curvePreWrapMode = WrapMode.PingPong,
                curvePostWrapMode = WrapMode.ClampForever,
            };
            AnimationCreatorConfig config = new() { animationEntries = { clip } };
            CheckContract(sprite);
            CheckContract(key);
            CheckContract(clip);
            CheckContract(config);
            string text = Serializer.JsonStringify(config, pretty: true);
            AnimationCreatorConfig saved = Serializer.JsonDeserialize<AnimationCreatorConfig>(text);
            AnimationCreatorConfig.AnimationDataEntry restored = saved.animationEntries[0];
            Assert.AreEqual(long.MinValue, restored.frameReferences[2].localFileId);
            Assert.IsTrue(restored.frameReferences[1] == null);
            Assert.AreEqual(WrapMode.PingPong, restored.curvePreWrapMode);
            Assert.AreEqual(WrapMode.ClampForever, restored.curvePostWrapMode);
            Assert.AreEqual(WeightedMode.Both, restored.curveKeyframes[0].weightedMode);
            Assert.IsTrue(float.IsNegativeInfinity(restored.curveKeyframes[0].inTangent));
            Assert.IsTrue(float.IsPositiveInfinity(restored.curveKeyframes[0].outTangent));
            Assert.AreEqual("{}", Encoding.UTF8.GetString(Serializer.JsonSerializeFast(config)));
        }

        [Test]
        public void EarlyAnimationSidecarsRetainDefaultsUntilMigration()
        {
            const string Text =
                "{\"version\":0,\"AnimationEntries\":[{\"framePaths\":[\"Assets/Walk.png\"],"
                + "\"curvePostWrapMode\":\"Loop\",\"unknown\":[{}]}]}";
            AnimationCreatorConfig config = Serializer.JsonDeserialize<AnimationCreatorConfig>(
                Text
            );
            Assert.AreEqual(0, config.version);
            Assert.AreEqual(".*", config.spriteNameRegex);
            Assert.IsTrue(config.autoRefresh);
            Assert.IsTrue(config.resolveDuplicateAnimationNames);
            AnimationCreatorConfig.AnimationDataEntry clip = config.animationEntries[0];
            Assert.AreEqual("Assets/Walk.png", clip.framePaths[0]);
            Assert.IsEmpty(clip.frameReferences);
            Assert.IsEmpty(clip.curveKeyframes);
            Assert.AreEqual(AnimationData.DefaultFramesPerSecond, clip.framesPerSecond);
            Assert.AreEqual(WrapMode.Clamp, clip.curvePreWrapMode);
            Assert.AreEqual(WrapMode.Loop, clip.curvePostWrapMode);
            AnimationCreatorConfig.MigrateConfig(config);
            Assert.AreEqual(AnimationCreatorConfig.CurrentVersion, config.version);
            Assert.AreEqual("Assets/Walk.png", clip.framePaths[0]);
        }

        [Test]
        public void AnimationReferenceConverterKeepsControlOfBothDirections()
        {
            SpriteReferenceConverter converter = new();
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            options.Converters.Insert(0, converter);
            Assert.IsFalse(Serializer.IsJsonGenerated<AnimationCreatorConfig>(options));
            AnimationCreatorConfig config = new()
            {
                animationEntries =
                {
                    new()
                    {
                        frameReferences = { new AnimationSpriteReference { localFileId = 17 } },
                    },
                },
            };
            string text = Serializer.JsonStringify(config, options);
            StringAssert.Contains("\"frameReferences\":[17]", text);
            AnimationCreatorConfig restored = Serializer.JsonDeserialize<AnimationCreatorConfig>(
                text,
                options: options
            );
            Assert.AreEqual(17, restored.animationEntries[0].frameReferences[0].localFileId);
            Assert.AreEqual(1, converter.Reads);
            Assert.AreEqual(1, converter.Writes);
            converter.Reject = true;
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(text, out AnimationCreatorConfig _, options: options)
            );
            Assert.AreEqual(2, converter.Reads);
            Assert.Throws<SerializationCorruptDataException>(() =>
                Serializer.JsonStringify(config, options)
            );
            Assert.AreEqual(2, converter.Writes);
        }

        [Test]
        public void ReleasedAnimationSidecarKeepsItsWireFormat()
        {
            // Captured from the package byte serializer in 3.8.0 with Pretty options.
            const string Released =
                "{\"version\":1,\"spriteNameRegex\":\"^walk[0-9]\\u002B_(?\\u003Cframe\\u003E[0-9]\\u002B)$\","
                + "\"autoRefresh\":false,\"groupingCaseInsensitive\":false,\"includeFolderNameInAnimName\":true,"
                + "\"includeFullFolderPathInAnimName\":true,\"autoParseNamePrefix\":\"\\u00E9pisode/\\u96EA\","
                + "\"autoParseNameSuffix\":\"_\\u0022A\\u0022\",\"useCustomGroupRegex\":true,"
                + "\"customGroupRegex\":\"^(?\\u003Cbase\\u003E.\\u002B)_(?\\u003Cindex\\u003E[0-9]\\u002B)$\","
                + "\"customGroupRegexIgnoreCase\":false,\"resolveDuplicateAnimationNames\":false,"
                + "\"strictNumericOrdering\":true,\"animationEntries\":[{\"animationName\":\"Rune_0_\\u96EA\","
                + "\"framePaths\":[\"Assets/Sheets/Run_0.png\"],"
                + "\"frameReferences\":[{\"guid\":\"00000000000000000000000000000011\","
                + "\"localFileId\":9223372036854775807}],\"framesPerSecond\":11.5,\"isCreatedFromAutoParse\":true,"
                + "\"loop\":true,\"framerateMode\":\"Curve\",\"curveKeyframes\":[{\"time\":0,\"value\":6,"
                + "\"inTangent\":-1.5,\"outTangent\":0.25,\"inWeight\":0.125,\"outWeight\":0.75,"
                + "\"weightedMode\":\"None\"}],\"curvePreWrapMode\":\"PingPong\",\"curvePostWrapMode\":\"ClampForever\","
                + "\"cycleOffset\":0.125}]}";
            AnimationCreatorConfig config = Serializer.JsonDeserialize<AnimationCreatorConfig>(
                Released
            );
            Assert.IsFalse(config.autoRefresh);
            AnimationCreatorConfig.AnimationDataEntry entry = config.animationEntries[0];
            Assert.AreEqual("Rune_0_雪", entry.animationName);
            Assert.AreEqual(long.MaxValue, entry.frameReferences[0].localFileId);
            Assert.AreEqual(FramerateMode.Curve, entry.framerateMode);
            Assert.AreEqual(0.75f, entry.curveKeyframes[0].outWeight);
            Assert.AreEqual(Released, Serializer.JsonStringify(config));
            CollectionAssert.AreEqual(
                Encoding.UTF8.GetBytes(Released),
                Serializer.JsonSerialize(config, SerializerEncoding.PrettyJsonOptions)
            );
        }

        [TestCase(
            "{\"frameReferences\":[{\"localFileId\":9223372036854775808}]}",
            TestName = "AnimationSidecar.InvalidSpriteId.Rejected"
        )]
        [TestCase(
            "{\"curveKeyframes\":[{\"weightedMode\":\"missing\"}]}",
            TestName = "AnimationSidecar.InvalidWeight.Rejected"
        )]
        [TestCase(
            "{\"framerateMode\":\"missing\"}",
            TestName = "AnimationSidecar.InvalidFrameMode.Rejected"
        )]
        public void MalformedAnimationFieldsReportDecodeFailures(string entry)
        {
            string text = "{\"animationEntries\":[" + entry + "]}";
            Assert.Throws<JsonException>(() =>
                JsonSerializer.Deserialize<AnimationCreatorConfig>(
                    text,
                    Serializer.CreateNormalJsonOptions()
                )
            );
            SerializationCorruptDataException error =
                Assert.Throws<SerializationCorruptDataException>(() =>
                    Serializer.JsonDeserialize<AnimationCreatorConfig>(text)
                );
            Assert.AreEqual(SerializationStage.Decode, error.Stage);
            Assert.AreEqual(typeof(AnimationCreatorConfig), error.DeclaredType);
            Assert.IsInstanceOf<JsonException>(error.InnerException);
            Assert.IsTrue(error.InnerException.InnerException != null);
            Assert.IsFalse(Serializer.TryJsonDeserialize(text, out AnimationCreatorConfig _));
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

        private sealed class SpriteReferenceConverter : JsonConverter<AnimationSpriteReference>
        {
            internal bool Reject;
            internal int Reads;
            internal int Writes;

            public override AnimationSpriteReference Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                ++Reads;
                if (Reject)
                {
                    throw new JsonException();
                }

                return new AnimationSpriteReference { localFileId = reader.GetInt64() };
            }

            public override void Write(
                Utf8JsonWriter writer,
                AnimationSpriteReference value,
                JsonSerializerOptions options
            )
            {
                ++Writes;
                if (Reject)
                {
                    throw new JsonException();
                }

                writer.WriteNumberValue(value.localFileId);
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
