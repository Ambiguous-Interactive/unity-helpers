// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Text;
    using System.Text.Json.Serialization;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>
    /// Holds <see cref="OmittedValueInventory"/> to the shipped registrations and to what each
    /// public entry point restores from an empty payload.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [NUnit.Framework.Category("Serialization")]
    public sealed class OmittedValueContractTests
    {
        private const string DefectIgnorePrefix = "#1436 defect: ";

        /* System.Text.Json's own enum converters: their behaviour is not this package's contract. */
        private static readonly Type[] NotOurConverterFamilies =
        {
            typeof(JsonStringEnumConverter),
            typeof(JsonStringEnumConverter<>),
            typeof(JsonNumberEnumConverter<>),
        };

        private static IEnumerable<TestCaseData> RowCases(OmittedValueBackend backend)
        {
            foreach (OmittedValueRow row in OmittedValueInventory.Rows)
            {
                if (row.Backend != backend)
                {
                    continue;
                }

                TestCaseData data = new TestCaseData(row.Name).SetName(row.Name);
                if (row.Disposition == OmittedValueDisposition.Defect)
                {
                    data = data.Ignore(DefectIgnorePrefix + row.Reason);
                }

                yield return data;
            }
        }

        private static IEnumerable<TestCaseData> MemberCases(OmittedValueBackend backend)
        {
            foreach (OmittedValueRow row in OmittedValueInventory.Rows)
            {
                if (
                    row.Backend == backend
                    && row.Member != null
                    && row.Disposition != OmittedValueDisposition.Defect
                )
                {
                    yield return new TestCaseData(row.Name).SetName(row.Name + ".SkippedField");
                }
            }
        }

        private static IEnumerable<TestCaseData> ProtobufNetMemberCases()
        {
            return MemberCases(OmittedValueBackend.ProtobufNet);
        }

        private static IEnumerable<TestCaseData> WallstopProtoMemberCases()
        {
            return MemberCases(OmittedValueBackend.WallstopProto);
        }

        private static IEnumerable<TestCaseData> HybridMemberCases()
        {
            return MemberCases(OmittedValueBackend.Hybrid);
        }

        private static IEnumerable<TestCaseData> JsonRows()
        {
            return RowCases(OmittedValueBackend.Json);
        }

        private static IEnumerable<TestCaseData> ProtobufNetRows()
        {
            return RowCases(OmittedValueBackend.ProtobufNet);
        }

        private static IEnumerable<TestCaseData> WallstopProtoRows()
        {
            return RowCases(OmittedValueBackend.WallstopProto);
        }

        private static IEnumerable<TestCaseData> HybridRows()
        {
            return RowCases(OmittedValueBackend.Hybrid);
        }

        private static OmittedValueRow FindRow(string rowName)
        {
            foreach (OmittedValueRow row in OmittedValueInventory.Rows)
            {
                if (string.Equals(row.Name, rowName, StringComparison.Ordinal))
                {
                    return row;
                }
            }

            Assert.Fail($"No inventory row is named {rowName}.");
            return null;
        }

        private static bool HasRow(Type type, OmittedValueBackend backend, string variant = null)
        {
            Type family = OmittedValueInventory.FamilyOf(type);
            foreach (OmittedValueRow row in OmittedValueInventory.Rows)
            {
                if (
                    row.Backend == backend
                    && OmittedValueInventory.FamilyOf(row.ValueType) == family
                    && (
                        variant == null
                        || string.Equals(row.Variant, variant, StringComparison.Ordinal)
                    )
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsNotOurConverter(JsonConverter converter)
        {
            Type family = OmittedValueInventory.FamilyOf(converter.GetType());
            foreach (Type notOurs in NotOurConverterFamilies)
            {
                if (notOurs == family)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<Type> WProtoSurrogateFamilies()
        {
            List<Type> families = new();
            foreach (
                object attribute in typeof(Serializer).Assembly.GetCustomAttributes(
                    typeof(WProtoSurrogateAttribute),
                    false
                )
            )
            {
                families.Add(
                    OmittedValueInventory.FamilyOf(((WProtoSurrogateAttribute)attribute).RealType)
                );
            }

            return families;
        }

        private static List<Type> WProtoRootMarshalFamilies()
        {
            List<Type> families = new();
            foreach (
                object attribute in typeof(Serializer).Assembly.GetCustomAttributes(
                    typeof(WProtoRootMarshalAttribute),
                    false
                )
            )
            {
                families.Add(
                    OmittedValueInventory.FamilyOf(((WProtoRootMarshalAttribute)attribute).RealType)
                );
            }

            return families;
        }

        private static List<Type> WProtoRegisteredFamilies()
        {
            List<Type> families = WProtoSurrogateFamilies();
            families.AddRange(WProtoRootMarshalFamilies());
            return families;
        }

        private static OmittedValueRegistrationRecorder ProviderRegistrations()
        {
            OmittedValueRegistrationRecorder recorder = new();
            WProtoBuiltInFormatters.Install(recorder);
            WProtoScalarFormatters.Install(recorder);
            return recorder;
        }

        private static List<string> LiveRegistrationFailures(
            OmittedValueRegistrationRecorder recorder
        )
        {
            List<string> failures = new();
            foreach (KeyValuePair<string, Func<bool>> probe in recorder.LiveProbes)
            {
                if (!probe.Value())
                {
                    failures.Add($"The live provider lacks the installed {probe.Key}.");
                }
            }

            return failures;
        }

        private static bool ProtobufNetSurrogates(Type type)
        {
            ProtobufUnityModel.EnsureInitialized();
            foreach (Type surrogated in ProtobufUnityModel.Surrogated)
            {
                if (surrogated == type)
                {
                    return true;
                }
            }

            return false;
        }

        private static string Join(IReadOnlyList<string> failures)
        {
            StringBuilder builder = new();
            for (int i = 0; i < failures.Count; ++i)
            {
                builder.AppendLine(failures[i]);
            }

            return builder.ToString();
        }

        private static void RequireWProtoAndHybridRows(
            IReadOnlyList<Type> types,
            string registration,
            List<string> failures,
            string variant = null
        )
        {
            foreach (Type type in types)
            {
                if (!HasRow(type, OmittedValueBackend.WallstopProto, variant))
                {
                    failures.Add($"{type.Name} has a WallstopProto {registration} but no row.");
                }

                if (!HasRow(type, OmittedValueBackend.Hybrid, variant))
                {
                    failures.Add(
                        $"{type.Name} has a WallstopProto {registration} served by the hybrid Serializer but no row."
                    );
                }
            }
        }

        private static void AssertRow(string rowName)
        {
            OmittedValueRow row = FindRow(rowName);
            List<string> failures = new();
            object expected = row.RefusesEmptyPayload ? null : row.Expected();
            foreach (OmittedValueEntryPoint entryPoint in row.EntryPoints)
            {
                object actual;
                try
                {
                    actual = entryPoint.Decode();
                }
                catch (Exception error)
                {
                    if (!row.RefusesEmptyPayload)
                    {
                        failures.Add(
                            $"{entryPoint.Name}: expected {OmittedValueInventory.Describe(expected)} but threw {error.GetType().Name}: {error.Message}"
                        );
                    }
                    else if (
                        entryPoint.ThroughSerializer && !(error is SerializationFailureException)
                    )
                    {
                        failures.Add(
                            $"{entryPoint.Name}: refused with {error.GetType().Name}, not a {nameof(SerializationFailureException)}: {error.Message}"
                        );
                    }
                    else if (!entryPoint.ThroughSerializer && !(error is InvalidOperationException))
                    {
                        /* protobuf-net refuses a type with no contract, and the WallstopProto helper reports a declined payload, both as InvalidOperationException. */
                        failures.Add(
                            $"{entryPoint.Name}: refused with {error.GetType().Name}, not an {nameof(InvalidOperationException)}: {error.Message}"
                        );
                    }

                    continue;
                }

                if (row.RefusesEmptyPayload)
                {
                    failures.Add(
                        $"{entryPoint.Name}: expected a refusal but restored {OmittedValueInventory.Describe(actual)}"
                    );
                }
                else if (!row.Equivalent(expected, actual))
                {
                    failures.Add(
                        $"{entryPoint.Name}: expected {OmittedValueInventory.Describe(expected)} but restored {OmittedValueInventory.Describe(actual)}"
                    );
                }
            }

            Assert.That(
                failures,
                Is.Empty,
                row.Name + " (" + row.EmptyPayload + ")\n" + Join(failures)
            );
        }

        /* A skipping reader leaves the member as constructed; the row's expected value must differ from that. */
        private static void AssertMemberCaseRejectsASkippedField(string rowName)
        {
            OmittedValueRow row = FindRow(rowName);
            OmittedValueVolume volume = row.SkippedFieldVolume();
            Assert.That(
                volume,
                Is.Not.Null,
                row.Name + ": the payload without the field decoded no volume."
            );
            object skipped;
            try
            {
                skipped = row.Member(volume);
            }
            catch (InvalidOperationException)
            {
                /* A nullable member a skipping reader leaves null has no value to read. */
                return;
            }

            object expected = row.Expected();
            Assert.That(
                row.Equivalent(expected, skipped),
                Is.False,
                row.Name
                    + ": a reader that skipped the field restores "
                    + OmittedValueInventory.Describe(skipped)
                    + ", which the member case cannot tell from the expected "
                    + OmittedValueInventory.Describe(expected)
            );
        }

        [TestCaseSource(nameof(ProtobufNetMemberCases))]
        [SkipUnderIL2CPP]
        public void ProtobufNetMemberCaseRejectsASkippedField(string rowName)
        {
            AssertMemberCaseRejectsASkippedField(rowName);
        }

        [TestCaseSource(nameof(WallstopProtoMemberCases))]
        public void WallstopProtoMemberCaseRejectsASkippedField(string rowName)
        {
            AssertMemberCaseRejectsASkippedField(rowName);
        }

        [TestCaseSource(nameof(HybridMemberCases))]
        public void HybridMemberCaseRejectsASkippedField(string rowName)
        {
            AssertMemberCaseRejectsASkippedField(rowName);
        }

        [TestCaseSource(nameof(JsonRows))]
        public void JsonEmptyPayloadRestoresTheRecordedValue(string rowName)
        {
            AssertRow(rowName);
        }

        [TestCaseSource(nameof(ProtobufNetRows))]
        [SkipUnderIL2CPP]
        public void ProtobufNetEmptyMessageRestoresTheRecordedValue(string rowName)
        {
            AssertRow(rowName);
        }

        [TestCaseSource(nameof(WallstopProtoRows))]
        public void WallstopProtoEmptyMessageRestoresTheRecordedValue(string rowName)
        {
            AssertRow(rowName);
        }

        [TestCaseSource(nameof(HybridRows))]
        public void HybridEmptyMessageRestoresTheRecordedValue(string rowName)
        {
            AssertRow(rowName);
        }

        /* The inventory's char row feeds the zero-byte root; this pins the explicit-zero varint a writer may emit. */
        [TestCase(new byte[] { }, TestName = "CharRoot.ZeroBytes.RestoresU0000")]
        [TestCase(
            new byte[] { 0x08, 0x00 },
            TestName = "CharRoot.ExplicitZeroVarint.RestoresU0000"
        )]
        public void CharRootRestoresU0000(byte[] payload)
        {
            Assert.That(WProtoFacade.TryDeserialize(payload, out char decoded), Is.True);
            Assert.That(decoded, Is.EqualTo(default(char)));
            Assert.That(Serializer.ProtoDeserialize<char>(payload), Is.EqualTo(default(char)));
        }

        [Test]
        public void WallstopProtoSupportGapDeclinesTheEmptyPayload()
        {
            foreach (OmittedValueRow row in OmittedValueInventory.Rows)
            {
                if (
                    row.Backend == OmittedValueBackend.WallstopProto
                    && row.Disposition == OmittedValueDisposition.SupportGap
                )
                {
                    Assert.That(
                        row.ValueType,
                        Is.EqualTo(typeof(Plane)),
                        row.Name + " is a WallstopProto support gap this test does not decode."
                    );
                }
            }

            bool served = WProtoFacade.TryDeserialize(Array.Empty<byte>(), out Plane _);
            Assert.That(served, Is.False);
        }

        [Test]
        public void EveryInventoryRowIsClassifiedAndExplained()
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            List<string> failures = new();
            foreach (OmittedValueRow row in OmittedValueInventory.Rows)
            {
                if (!names.Add(row.Name))
                {
                    failures.Add($"{row.Name} appears twice.");
                }

#pragma warning disable CS0618 // Unknown is the unclassified sentinel this check refuses.
                if (row.Backend == OmittedValueBackend.Unknown)
                {
                    failures.Add($"{row.Name} names no backend.");
                }

                if (row.Disposition == OmittedValueDisposition.Unknown)
                {
                    failures.Add($"{row.Name} has no disposition.");
                }
#pragma warning restore CS0618

                if (
                    string.IsNullOrWhiteSpace(row.ConstructionDefault)
                    || string.IsNullOrWhiteSpace(row.EmptyPayloadResult)
                    || string.IsNullOrWhiteSpace(row.WireDefault)
                    || string.IsNullOrWhiteSpace(row.SupportLimits)
                    || string.IsNullOrWhiteSpace(row.Reason)
                    || row.EntryPoints.Count == 0
                )
                {
                    failures.Add($"{row.Name} leaves an inventory column empty.");
                }

                bool matches = row.Disposition == OmittedValueDisposition.Matches;
                if (
                    matches
                    != (
                        string.Equals(
                            row.Reason,
                            OmittedValueInventory.MatchesReason,
                            StringComparison.Ordinal
                        )
                    )
                )
                {
                    failures.Add(
                        $"{row.Name}: only a matching row may use the matching reason, and every other row needs its own."
                    );
                }

                if (matches && row.RefusesEmptyPayload)
                {
                    failures.Add($"{row.Name}: a refusal cannot match a construction default.");
                }

                if (
                    row.Disposition == OmittedValueDisposition.SupportGap
                    && !row.RefusesEmptyPayload
                )
                {
                    failures.Add($"{row.Name}: a support gap must be witnessed by a refusal.");
                }

                if (!row.RefusesEmptyPayload && row.Expected == null)
                {
                    failures.Add($"{row.Name} records no expected value.");
                }
            }

            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void EveryRegisteredJsonConverterHasAnInventoryRow()
        {
            List<string> failures = new();
            int ours = 0;
            bool sawVector3 = false;
            foreach (JsonConverter converter in Serializer.CreateNormalJsonOptions().Converters)
            {
                if (converter == null || IsNotOurConverter(converter))
                {
                    continue;
                }

                ++ours;
                sawVector3 = sawVector3 || converter is Vector3Converter;

                bool claimed = false;
                foreach (OmittedValueRow row in OmittedValueInventory.Rows)
                {
                    if (
                        row.Backend == OmittedValueBackend.Json
                        && converter.CanConvert(row.ValueType)
                    )
                    {
                        claimed = true;
                        break;
                    }
                }

                if (!claimed)
                {
                    failures.Add(
                        $"{converter.GetType().Name} is a shipped JSON converter with no {nameof(OmittedValueInventory)} row."
                    );
                }
            }

            Assert.That(
                ours,
                Is.GreaterThan(0),
                "The shipped JSON options carry none of our converters."
            );
            Assert.That(
                sawVector3,
                Is.True,
                $"The shipped JSON options no longer carry {nameof(Vector3Converter)}; discovery is looking at the wrong list."
            );
            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        [SkipUnderIL2CPP]
        public void EveryTypeLevelJsonConverterHasAnInventoryRow()
        {
            List<Type> runtimeTypes = new();
            try
            {
                runtimeTypes.AddRange(typeof(Serializer).Assembly.GetTypes());
            }
            catch (ReflectionTypeLoadException loadFailure)
            {
                StringBuilder loaderErrors = new();
                foreach (Exception loaderError in loadFailure.LoaderExceptions)
                {
                    if (loaderError != null)
                    {
                        loaderErrors.AppendLine(loaderError.Message);
                    }
                }

                Assert.Fail(
                    "The runtime assembly did not load every type, so type-level discovery would be partial:\n"
                        + loaderErrors
                );
            }

            List<string> failures = new();
            List<Type> attributed = new();
            foreach (Type type in runtimeTypes)
            {
                if (type == null || !type.IsDefined(typeof(JsonConverterAttribute), inherit: false))
                {
                    continue;
                }

                attributed.Add(type);
                if (!HasRow(type, OmittedValueBackend.Json))
                {
                    failures.Add(
                        $"{type.Name} carries [{nameof(JsonConverterAttribute)}] but has no JSON inventory row."
                    );
                }
            }

            Assert.That(
                attributed,
                Does.Contain(typeof(SerializableList<>)),
                $"No [{nameof(JsonConverterAttribute)}] type was found on {nameof(SerializableList<int>)}; discovery is looking at the wrong assembly."
            );

            List<Type> generated = new();

            foreach (
                object attribute in typeof(Serializer).Assembly.GetCustomAttributes(
                    typeof(WJsonConverterAttribute),
                    false
                )
            )
            {
                Type serialized = ((WJsonConverterAttribute)attribute).SerializedType;
                generated.Add(OmittedValueInventory.FamilyOf(serialized));
                if (!HasRow(serialized, OmittedValueBackend.Json))
                {
                    failures.Add(
                        $"{serialized.Name} has a generated JSON converter registration but no JSON inventory row."
                    );
                }
            }

#if WALLSTOP_DISABLE_GENERATED_JSON_CONVERTERS
            Assert.That(
                generated,
                Is.Empty,
                "WALLSTOP_DISABLE_GENERATED_JSON_CONVERTERS is defined but generated registrations remain."
            );
#else
            Assert.That(
                generated,
                Does.Contain(typeof(Range<>)),
                $"No generated JSON registration was found for {nameof(Range<int>)}; discovery is looking at the wrong assembly."
            );
#endif
            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void EveryProtobufSurrogateHasAnInventoryRowPerBackend()
        {
            ProtobufUnityModel.EnsureInitialized();
            List<string> failures = new();
            Assert.That(
                ProtobufUnityModel.Surrogated,
                Does.Contain(typeof(Vector3)),
                "The protobuf-net model surrogates no Vector3; discovery is looking at the wrong list."
            );
            foreach (Type surrogated in ProtobufUnityModel.Surrogated)
            {
                if (!HasRow(surrogated, OmittedValueBackend.ProtobufNet))
                {
                    failures.Add($"{surrogated.Name} has a protobuf-net surrogate but no row.");
                }

                if (!HasRow(surrogated, OmittedValueBackend.WallstopProto))
                {
                    failures.Add(
                        $"{surrogated.Name} shares its surrogate with WallstopProto but has no row."
                    );
                }

                if (!HasRow(surrogated, OmittedValueBackend.Hybrid))
                {
                    failures.Add(
                        $"{surrogated.Name} is served by the hybrid Serializer but has no row."
                    );
                }
            }

            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void EveryWallstopProtoSurrogateHasAnInventoryRowPerBackend()
        {
            List<Type> families = WProtoSurrogateFamilies();
            Assert.That(
                families,
                Does.Contain(typeof(Vector3)),
                $"No [{nameof(WProtoSurrogateAttribute)}] was found for Vector3; discovery is looking at the wrong assembly."
            );
            List<string> failures = new();
            RequireWProtoAndHybridRows(families, "surrogate", failures);
            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void EveryWallstopProtoRootMarshalAttributeHasAnInventoryRowPerBackend()
        {
            List<Type> families = WProtoRootMarshalFamilies();
            Assert.That(
                families,
                Does.Contain(typeof(Vector3)),
                $"No [{nameof(WProtoRootMarshalAttribute)}] was found for Vector3; discovery is looking at the wrong assembly."
            );
            List<string> failures = new();
            RequireWProtoAndHybridRows(families, "root marshal attribute", failures);
            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void EveryWallstopProtoProviderFormatterHasAnInventoryRowPerBackend()
        {
            List<Type> formatters = ProviderRegistrations().Formatters;
            Assert.That(
                formatters,
                Does.Contain(typeof(WGuid)),
                $"{nameof(WProtoBuiltInFormatters)} installs no WGuid formatter; the recorder is not reaching the startup registrations."
            );
            List<string> failures = new();
            RequireWProtoAndHybridRows(formatters, "provider formatter", failures);
            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void ProviderFormatterCheckReportsAnInstalledTypeWithoutARow()
        {
            OmittedValueRegistrationRecorder recorder = ProviderRegistrations();
            recorder.RegisterFormatter<BoundingSphere>(null);
            List<string> failures = new();
            RequireWProtoAndHybridRows(recorder.Formatters, "provider formatter", failures);
            Assert.That(
                failures,
                Has.Count.EqualTo(2).And.All.Contains(nameof(BoundingSphere)),
                Join(failures)
            );
        }

        [Test]
        public void EveryRecordedRegistrationIsLiveInTheProviders()
        {
            WProtoBuiltInFormatters.RegisterAll();
            WProtoScalarFormatters.RegisterAll();
            OmittedValueRegistrationRecorder recorder = ProviderRegistrations();
            Assert.That(recorder.LiveProbes, Is.Not.Empty);
            List<string> failures = LiveRegistrationFailures(recorder);
            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void LiveRegistrationCheckReportsAFormatterTheProviderLacks()
        {
            WProtoBuiltInFormatters.RegisterAll();
            OmittedValueRegistrationRecorder recorder = new();
            recorder.RegisterFormatter<BoundingSphere>(new UnregisteredFormatter());
            List<string> failures = LiveRegistrationFailures(recorder);
            Assert.That(
                failures,
                Has.Count.EqualTo(1).And.All.Contains(nameof(BoundingSphere)),
                Join(failures)
            );
        }

        [Test]
        public void EveryWallstopProtoProviderRootMarshalHasAnInventoryRowPerBackend()
        {
            List<Type> rootMarshals = ProviderRegistrations().RootMarshals;
            Assert.That(
                rootMarshals,
                Does.Contain(typeof(DateTime)),
                $"{nameof(WProtoBuiltInFormatters)} installs no DateTime root marshal; the recorder is not reaching the startup registrations."
            );
            List<string> failures = new();
            RequireWProtoAndHybridRows(rootMarshals, "provider root marshal", failures);
            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void EveryWallstopProtoScalarFormatterHasAnInventoryRowPerBackend()
        {
            List<Type> scalars = ProviderRegistrations().Scalars;
            Assert.That(
                scalars,
                Does.Contain(typeof(int)),
                $"{nameof(WProtoScalarFormatters)} installs no Int32 scalar formatter; the recorder is not reaching the startup registrations."
            );
            List<string> failures = new();
            RequireWProtoAndHybridRows(scalars, "scalar formatter", failures, "ScalarRoot");
            Assert.That(failures, Is.Empty, Join(failures));
        }

        [Test]
        public void ScalarRegistrationCheckReportsAnInstalledTypeWithoutARow()
        {
            OmittedValueRegistrationRecorder recorder = ProviderRegistrations();
            recorder.RegisterScalar<UninventoriedScalar>(new UninventoriedScalarFormatter());
            List<string> failures = new();
            RequireWProtoAndHybridRows(recorder.Scalars, "scalar formatter", failures);
            Assert.That(
                failures,
                Has.Count.EqualTo(2).And.All.Contains(nameof(UninventoriedScalar)),
                Join(failures)
            );
        }

        [Test]
        public void EveryInventoryRowNamesAShippedRegistration()
        {
            List<JsonConverter> converters = new();
            foreach (JsonConverter converter in Serializer.CreateNormalJsonOptions().Converters)
            {
                if (converter != null)
                {
                    converters.Add(converter);
                }
            }

            List<Type> wprotoFamilies = WProtoRegisteredFamilies();
            OmittedValueRegistrationRecorder providers = ProviderRegistrations();
            List<Type> providerFormatters = providers.Formatters;
            List<Type> providerRootMarshals = providers.RootMarshals;
            List<Type> scalars = providers.Scalars;
            List<string> failures = new();
            foreach (OmittedValueRow row in OmittedValueInventory.Rows)
            {
                bool registered;
                switch (row.Backend)
                {
                    case OmittedValueBackend.Json:
                        registered =
                            row.ValueType.IsDefined(typeof(JsonConverterAttribute), false)
                            || OmittedValueInventory
                                .FamilyOf(row.ValueType)
                                .IsDefined(typeof(JsonConverterAttribute), false);
                        for (int i = 0; i < converters.Count && !registered; ++i)
                        {
                            registered =
                                !IsNotOurConverter(converters[i])
                                && converters[i].CanConvert(row.ValueType);
                        }

                        break;
                    case OmittedValueBackend.ProtobufNet:
                        registered = ProtobufNetSurrogates(row.ValueType);
                        break;
                    default:
                        registered =
                            wprotoFamilies.Contains(OmittedValueInventory.FamilyOf(row.ValueType))
                            || providerFormatters.Contains(row.ValueType)
                            || providerRootMarshals.Contains(row.ValueType)
                            || scalars.Contains(row.ValueType)
                            || ProtobufNetSurrogates(row.ValueType);
                        break;
                }

                bool gap = row.Disposition == OmittedValueDisposition.SupportGap;
                if (registered == gap)
                {
                    failures.Add(
                        gap
                            ? $"{row.Name} is recorded as a support gap but the backend now registers it; record its real defaults."
                            : $"{row.Name} names a type the backend does not register."
                    );
                }
            }

            Assert.That(failures, Is.Empty, Join(failures));
        }

        private sealed class UnregisteredFormatter : IWProtoFormatter<BoundingSphere>
        {
            int IWProtoFormatter<BoundingSphere>.Measure(in BoundingSphere value)
            {
                return 0;
            }

            bool IWProtoFormatter<BoundingSphere>.Write(
                ref WProtoWriter writer,
                in BoundingSphere value
            )
            {
                return true;
            }

            bool IWProtoFormatter<BoundingSphere>.TryRead(
                ref WProtoReader reader,
                out BoundingSphere value
            )
            {
                value = default;
                return true;
            }
        }

        private readonly struct UninventoriedScalar { }

        private sealed class UninventoriedScalarFormatter
            : IWProtoScalarFormatter<UninventoriedScalar>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in UninventoriedScalar value)
            {
                return true;
            }

            public int MeasureValue(in UninventoriedScalar value)
            {
                return 0;
            }

            public bool WriteValue(ref WProtoWriter writer, in UninventoriedScalar value)
            {
                return true;
            }

            public bool TryReadValue(ref WProtoReader reader, out UninventoriedScalar value)
            {
                value = default;
                return true;
            }
        }
    }
}
