// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tags;
    using Attribute = WallstopStudios.UnityHelpers.Tags.Attribute;

    internal sealed partial class PresetJsonTypeInfoResolver
    {
        private static bool SupportsSave(Type type)
        {
            return type == typeof(Attribute)
                || type == typeof(AttributeModification)
                || type == typeof(RandomState)
                || (
                    typeof(AbstractRandom).IsAssignableFrom(type)
                    && Generators.Contracts.ContainsKey(type)
                );
        }

        private static JsonTypeInfo SaveInfo(Type type, JsonSerializerOptions options)
        {
            if (type == typeof(Attribute))
            {
                return SuppliedInfo<Attribute>(options) ?? CreateAttribute(options);
            }

            if (type == typeof(AttributeModification))
            {
                return SuppliedInfo<AttributeModification>(options) ?? CreateModification(options);
            }

            if (type == typeof(RandomState))
            {
                return SuppliedInfo<RandomState>(options) ?? CreateRandomState(options);
            }

            if (type == typeof(ModificationAction))
            {
                JsonTypeInfo<ModificationAction> custom = SuppliedInfo<ModificationAction>(options);
                if (custom != null)
                {
                    return custom;
                }

                JsonConverter converter = JsonMetadataServices.GetEnumConverter<ModificationAction>(
                    options
                );
                return JsonMetadataServices.CreateValueInfo<ModificationAction>(options, converter);
            }

            // System.Text.Json also requests the element contracts through the options.
            if (!JsonSerializer.IsReflectionEnabledByDefault && type == typeof(double))
            {
                return SuppliedInfo<double>(options)
                    ?? JsonMetadataServices.CreateValueInfo<double>(
                        options,
                        JsonMetadataServices.DoubleConverter
                    );
            }

            if (!JsonSerializer.IsReflectionEnabledByDefault && type == typeof(byte))
            {
                return SuppliedInfo<byte>(options)
                    ?? JsonMetadataServices.CreateValueInfo<byte>(
                        options,
                        JsonMetadataServices.ByteConverter
                    );
            }

            if (type == typeof(double?))
            {
                return SuppliedInfo<double?>(options) ?? CreateGaussian(options);
            }

            if (type == typeof(IReadOnlyList<byte>))
            {
                return SuppliedInfo<IReadOnlyList<byte>>(options) ?? CreatePayload(options);
            }

            return
                typeof(AbstractRandom).IsAssignableFrom(type)
                && Generators.Contracts.TryGetValue(
                    type,
                    out Func<JsonSerializerOptions, JsonTypeInfo> resolve
                )
                ? resolve(options)
                : null;
        }

        private static JsonParameterInfoValues Parameter<T>(
            string name,
            int position,
            bool optional = false,
            T fallback = default
        )
        {
            return new JsonParameterInfoValues
            {
                Name = name,
                Position = position,
                ParameterType = typeof(T),
#if !UNITY_6000_5_OR_NEWER
                IsNullable = default(T) == null,
#endif
                HasDefaultValue = optional,
                DefaultValue = optional ? fallback : null,
            };
        }

        private static JsonTypeInfo<Attribute> CreateAttribute(JsonSerializerOptions options)
        {
            Contract<Attribute> attribute = new(options);
            attribute.SavedProperty(nameof(Attribute.CurrentValue), static value =>
                value.CurrentValue
            );
            attribute.SavedProperty(nameof(Attribute.BaseValue), static value => value.BaseValue);
            return attribute.CreateSaveInfo(
                static args => new Attribute((float)args[0], (float)args[1]),
                static () =>
                    new[]
                    {
                        Parameter<float>(nameof(Attribute.BaseValue), 0),
                        Parameter<float>(nameof(Attribute.CurrentValue), 1),
                    }
            );
        }

        private static JsonTypeInfo<AttributeModification> CreateModification(
            JsonSerializerOptions options
        )
        {
            Contract<AttributeModification> modification = new(options);
            modification.MutableField(nameof(AttributeModification.attribute), static item =>
                item.attribute
            );
            modification.MutableField(nameof(AttributeModification.action), static item =>
                item.action
            );
            modification.MutableField(nameof(AttributeModification.value), static item =>
                item.value
            );
            return modification.CreateSaveInfo(
                static args => new AttributeModification(
                    (string)args[0],
                    (ModificationAction)args[1],
                    (float)args[2]
                ),
                static () =>
                    new[]
                    {
                        Parameter<string>(nameof(AttributeModification.attribute), 0),
                        Parameter<ModificationAction>(nameof(AttributeModification.action), 1),
                        Parameter<float>(nameof(AttributeModification.value), 2),
                    }
            );
        }

        private static JsonTypeInfo<T> ElementInfo<T>(
            JsonSerializerOptions options,
            JsonConverter converter
        )
        {
            if (options.TryGetTypeInfo(typeof(T), out JsonTypeInfo existing))
            {
                return (JsonTypeInfo<T>)existing;
            }

            return SuppliedInfo<T>(options)
                ?? JsonMetadataServices.CreateValueInfo<T>(options, converter);
        }

        private static JsonTypeInfo<double?> CreateGaussian(JsonSerializerOptions options)
        {
            JsonTypeInfo<double> element = ElementInfo<double>(
                options,
                JsonMetadataServices.DoubleConverter
            );
            // A reference converter already accepts a boxed double or null.
            JsonConverter converter = element.Converter.Type.IsValueType
                ? JsonMetadataServices.GetNullableConverter(element)
                : element.Converter;
            return JsonMetadataServices.CreateValueInfo<double?>(options, converter);
        }

        private static JsonTypeInfo<IReadOnlyList<byte>> CreatePayload(
            JsonSerializerOptions options
        )
        {
            // The declared list writes numbers. A byte[] contract would write a base64 string.
            JsonCollectionInfoValues<IReadOnlyList<byte>> list = new()
            {
                ElementInfo = ElementInfo<byte>(options, JsonMetadataServices.ByteConverter),
            };
            JsonTypeInfo<IReadOnlyList<byte>> info = JsonMetadataServices.CreateIEnumerableInfo<
                IReadOnlyList<byte>,
                byte
            >(options, list);
            info.NumberHandling = null;
            return info;
        }

        private static JsonTypeInfo<RandomState> CreateRandomState(JsonSerializerOptions options)
        {
            Contract<RandomState> state = new(options);
            state.SavedProperty(nameof(RandomState.State1), static item => item.State1);
            state.SavedProperty(nameof(RandomState.State2), static item => item.State2);
            state.SavedProperty(nameof(RandomState.Gaussian), static item => item.Gaussian);
            state.IgnoredProperty<IReadOnlyList<byte>>(nameof(RandomState.PayloadBytes));
            state.SavedProperty(
                nameof(RandomState.Payload),
                static item => item.Payload,
                nameof(RandomState.Payload)
            );
            state.SavedProperty(nameof(RandomState.BitBuffer), static item => item.BitBuffer);
            state.SavedProperty(nameof(RandomState.BitCount), static item => item.BitCount);
            state.SavedProperty(nameof(RandomState.ByteBuffer), static item => item.ByteBuffer);
            state.SavedProperty(nameof(RandomState.ByteCount), static item => item.ByteCount);
            /*
                The large constructor converter surfaced failures directly, including
                exceptions raised while copying a caller-supplied payload.
            */
            return state.CreateInfo(
                static args => new RandomState(
                    (ulong)args[0],
                    (ulong)args[1],
                    (double?)args[2],
                    (IReadOnlyList<byte>)args[3],
                    (uint)args[4],
                    (int)args[5],
                    (uint)args[6],
                    (int)args[7]
                ),
                static () =>
                    new[]
                    {
                        Parameter<ulong>(nameof(RandomState.State1), 0),
                        Parameter<ulong>(nameof(RandomState.State2), 1, optional: true),
                        Parameter<double?>(nameof(RandomState.Gaussian), 2, optional: true),
                        Parameter<IReadOnlyList<byte>>(
                            nameof(RandomState.Payload),
                            3,
                            optional: true
                        ),
                        Parameter<uint>(nameof(RandomState.BitBuffer), 4, optional: true),
                        Parameter<int>(nameof(RandomState.BitCount), 5, optional: true),
                        Parameter<uint>(nameof(RandomState.ByteBuffer), 6, optional: true),
                        Parameter<int>(nameof(RandomState.ByteCount), 7, optional: true),
                    }
            );
        }

        private static JsonTypeInfo<T> CreateGenerator<T>(
            JsonSerializerOptions options,
            Func<RandomState, T> create,
            Action<Contract<T>> additional
        )
            where T : AbstractRandom
        {
            JsonTypeInfo<T> custom = SuppliedInfo<T>(options);
            if (custom != null)
            {
                return custom;
            }

            Contract<T> generator = new(options);
            generator.SavedProperty(nameof(AbstractRandom.InternalState), static item =>
                item.InternalState
            );
            additional?.Invoke(generator);
            return generator.CreateSaveInfo(
                args => create((RandomState)args[0]),
                static () =>
                    new[] { Parameter<RandomState>(nameof(AbstractRandom.InternalState), 0) }
            );
        }

        private static JsonTypeInfo<DotNetRandom> CreateDotNetRandom(JsonSerializerOptions options)
        {
            Contract<DotNetRandom> generator = new(options);
            generator.SavedProperty(nameof(AbstractRandom.InternalState), static item =>
                item.InternalState
            );
            generator.IncludedProperty(
                nameof(DotNetRandom.SerializedState),
                static item => item.SerializedState,
                static (owner, snapshot) => ((DotNetRandom)owner).SerializedState = snapshot
            );

            /*
                A 3.8 Fast save only has SerializedState. Give missing InternalState a private
                identity so even an explicit empty object takes precedence over the legacy data.
            */
            byte[] missing = new byte[1];
            DotNetRandom Restore(object[] arguments)
            {
                RandomState state = (RandomState)arguments[0];
                return ReferenceEquals(state.PayloadBytes, missing)
                    ? new DotNetRandom(default, deferInitialization: true)
                    : new DotNetRandom(state);
            }

            JsonParameterInfoValues[] Parameters()
            {
                bool optional = true;
#if !UNITY_6000_5_OR_NEWER
                optional = !options.RespectRequiredConstructorParameters;
#endif
                return new[]
                {
                    Parameter(
                        nameof(AbstractRandom.InternalState),
                        0,
                        optional,
                        new RandomState(0, payload: missing)
                    ),
                };
            }

            /* SerializedState stays a property. Only invoke its converter after construction
               succeeds, preserving the order of validation and caller side effects. */
            JsonTypeInfo<DotNetRandom> info = generator.CreateSaveInfo(Restore, Parameters);
            info.OnDeserialized = static owner => ((DotNetRandom)owner).FinishJsonRestore();
            return info;
        }

        private static class Generators
        {
            internal static readonly Dictionary<
                Type,
                Func<JsonSerializerOptions, JsonTypeInfo>
            > Contracts = new();

            static Generators()
            {
                Register(static state => new BlastCircuitRandom(state));
                Contracts.Add(typeof(DotNetRandom), static options =>
                    SuppliedInfo<DotNetRandom>(options) ?? CreateDotNetRandom(options)
                );
                Register(static state => new FlurryBurstRandom(state));
                Register(static state => new IllusionFlow(state));
                Register(static state => new LinearCongruentialGenerator(state));
                Register(static state => new PcgRandom(state));
                Register(
                    static state => new Philox4x32(state),
                    static contract =>
                        contract.IgnoredProperty<ulong>(nameof(Philox4x32.NextWordIndex))
                );
                Register(static state => new PhotonSpinRandom(state));
                Register(static state => new RomuDuo(state));
                Register(static state => new Sfc64Random(state));
                Register(static state => new SplitMix64(state));
                Register(static state => new SquirrelRandom(state));
                Register(static state => new StormDropRandom(state));
                Register(static state => new SystemRandom(state));
                Register(static state => new UnityRandom(state));
                Register(static state => new WaveSplatRandom(state));
                Register(static state => new WDoomRandom(state));
                Register(static state => new WyRandom(state));
                Register(static state => new XorShiftRandom(state));
                Register(static state => new XoroShiroRandom(state));
                Register(static state => new Xoshiro128StarStar(state));
                Register(static state => new Xoshiro256StarStar(state));
            }

            private static void Register<T>(
                Func<RandomState, T> create,
                Action<Contract<T>> additional = null
            )
                where T : AbstractRandom
            {
                Contracts.Add(typeof(T), options => CreateGenerator(options, create, additional));
            }
        }
    }
}
