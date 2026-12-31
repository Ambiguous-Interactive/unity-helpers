// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// Enable the reflection-light writer only on AOT, where parameterized-constructor JSON converters cannot JIT.

#if !((UNITY_WEBGL && !UNITY_EDITOR) || ENABLE_IL2CPP)
#define SERIALIZER_SUPPORTS_JIT
#endif

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System;
    using System.Buffers;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.IO;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Runtime.ExceptionServices;
    using System.Runtime.Serialization;
    using System.Runtime.Serialization.Formatters.Binary;
    using System.Text;
    using System.Text.Encodings.Web;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Text.Json.Serialization;
    using System.Threading.Tasks;
    using JsonConverters;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;
    using WallstopStudios.UnityHelpers.Utils;
    using TypeConverter = JsonConverters.TypeConverter;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    internal static class SerializerEncoding
    {
        public static readonly Encoding Encoding;

        /// <summary>
        /// The encoder JSON text is validated through before its bytes are judged and decoded.
        /// </summary>
        /// <remarks>
        /// The BCL's <see cref="Encoding.UTF8"/> replaces an unpaired surrogate with U+FFFD instead
        /// of reporting it, which would let text no honest writer could have produced decode under
        /// limits while the same text throws from the overloads that hand it to System.Text.Json
        /// directly. This encoder throws on the first invalid sequence, so both spellings refuse.
        /// </remarks>
        public static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(
            encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true
        );

        public static readonly JsonSerializerOptions NormalJsonOptions;
        public static readonly JsonSerializerOptions PrettyJsonOptions;
        public static readonly JsonSerializerOptions FastJsonOptions;
        public static readonly JsonSerializerOptions FastPocoJsonOptions;

        // Only these immutable factories are known to contain no caller-supplied naming policy.
        private static readonly JsonStringEnumConverter<GradientMode> GradientNames = new();
        private static readonly JsonStringEnumConverter<ColorSpace> ColorSpaceNames = new();
        private static readonly JsonStringEnumConverter<ParticleSystemGradientMode> ParticleGradientNames =
            new();
        private static readonly JsonNumberEnumConverter<GradientMode> GradientNumbers = new();
        private static readonly JsonNumberEnumConverter<ColorSpace> ColorSpaceNumbers = new();
        private static readonly JsonNumberEnumConverter<ParticleSystemGradientMode> ParticleGradientNumbers =
            new();
        private static readonly JsonStringEnumConverter EnumNames = new();
        private static readonly object MetadataGate = new();
        private static readonly ConditionalWeakTable<
            JsonSerializerOptions,
            PresetJsonTypeInfoResolver
        > PresetResolvers = new();

        static SerializerEncoding()
        {
            Encoding = Encoding.UTF8;
            NormalJsonOptions = GetNormalJsonOptions();
            PrettyJsonOptions = GetPrettyJsonOptions();
            FastJsonOptions = GetFastJsonOptions();
            FastPocoJsonOptions = GetFastPocoJsonOptions();
            NormalJsonOptions.TypeInfoResolver = PresetJsonTypeInfoResolver.Default;
            PrettyJsonOptions.TypeInfoResolver = PresetJsonTypeInfoResolver.Default;
            FastJsonOptions.TypeInfoResolver = PresetJsonTypeInfoResolver.Default;
            /* Compile the closed curve enum converters on Unity 2021.3 IL2CPP. Keep the public
               options unchanged so a caller can still append a WrapMode converter in Fast mode. */
            NormalJsonOptions.Converters.Insert(0, new JsonStringEnumConverter<WrapMode>());
            PrettyJsonOptions.Converters.Insert(0, new JsonStringEnumConverter<WrapMode>());
            FastJsonOptions.Converters.Insert(0, new JsonNumberEnumConverter<WrapMode>());
            WJsonOptionsPlan.Pin(NormalJsonOptions);
            WJsonOptionsPlan.Pin(PrettyJsonOptions);
            WJsonOptionsPlan.Pin(FastJsonOptions);
        }

        public static JsonSerializerOptions GetNormalJsonOptions()
        {
            JsonSerializerOptions options = new()
            {
                IgnoreReadOnlyFields = false,
                IgnoreReadOnlyProperties = false,
                ReferenceHandler = ReferenceHandler.IgnoreCycles,
                IncludeFields = true,
                PropertyNameCaseInsensitive = true,
                NumberHandling =
                    JsonNumberHandling.AllowNamedFloatingPointLiterals
                    | JsonNumberHandling.AllowReadingFromString,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            };
            AddPackageConverters(options, stringEnums: true);
            return options;
        }

        public static JsonSerializerOptions GetPrettyJsonOptions()
        {
            JsonSerializerOptions options = new()
            {
                IgnoreReadOnlyFields = false,
                IgnoreReadOnlyProperties = false,
                ReferenceHandler = ReferenceHandler.IgnoreCycles,
                PropertyNameCaseInsensitive = true,
                IncludeFields = true,
                NumberHandling =
                    JsonNumberHandling.AllowNamedFloatingPointLiterals
                    | JsonNumberHandling.AllowReadingFromString,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                WriteIndented = true,
            };
            AddPackageConverters(options, stringEnums: true);
            return options;
        }

        public static JsonSerializerOptions GetFastJsonOptions()
        {
            JsonSerializerOptions options = new()
            {
                IgnoreReadOnlyFields = false,
                IgnoreReadOnlyProperties = true,
                ReferenceHandler = null,
                PropertyNameCaseInsensitive = false,
                IncludeFields = false,
                NumberHandling = JsonNumberHandling.Strict,
                ReadCommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
            };
            AddPackageConverters(options, stringEnums: false);
            return options;
        }

        public static JsonSerializerOptions GetFastPocoJsonOptions()
        {
            return new JsonSerializerOptions
            {
                IgnoreReadOnlyFields = false,
                IgnoreReadOnlyProperties = false,
                ReferenceHandler = null,
                PropertyNameCaseInsensitive = false,
                IncludeFields = false,
                NumberHandling = JsonNumberHandling.Strict,
                ReadCommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
            };
        }

        /// <summary>Applies preset metadata only when System.Text.Json will freeze the options.</summary>
        internal static JsonSerializerOptions ForSystemTextJson(
            JsonSerializerOptions options,
            Type type
        )
        {
            /* The public factories have always returned an empty resolver chain. Adding a
               fallback earlier can hide the caller's save contracts inside a composed resolver. */
            if (options.IsReadOnly || options.TypeInfoResolver != null)
            {
                return options;
            }

            // Leave options mutable so the caller can add a missing root contract and retry.
            if (
                !JsonSerializer.IsReflectionEnabledByDefault
                && !PresetJsonTypeInfoResolver.SupportsWithoutReflection(type)
            )
            {
                return options;
            }

            if (!PresetResolvers.TryGetValue(options, out PresetJsonTypeInfoResolver resolver))
            {
                if (!HasPresetConverters(options))
                {
                    return options;
                }

                resolver = PresetJsonTypeInfoResolver.Default;
            }

            // Concurrent first reads and writes share one setup. Run no user code under the lock.
            lock (MetadataGate)
            {
                if (!options.IsReadOnly && options.TypeInfoResolver == null)
                {
                    options.TypeInfoResolver = resolver;
                }
            }

            return options;
        }

        private static bool HasPresetConverters(JsonSerializerOptions options)
        {
            // Copying options preserves the identity of the package's private enum factories.
            IList<JsonConverter> converters = options.Converters;
            for (int index = 0; index < converters.Count; ++index)
            {
                JsonConverter converter = converters[index];
                if (
                    ReferenceEquals(converter, GradientNames)
                    || ReferenceEquals(converter, GradientNumbers)
                    || ReferenceEquals(converter, ColorSpaceNames)
                    || ReferenceEquals(converter, ColorSpaceNumbers)
                    || ReferenceEquals(converter, ParticleGradientNames)
                    || ReferenceEquals(converter, ParticleGradientNumbers)
                    || ReferenceEquals(converter, EnumNames)
                )
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Registers every converter this package ships, in the order the shipped options have
        /// always registered them.
        /// </summary>
        /// <remarks>
        /// One list, not one per configuration. The normal, pretty and fast builders each carried a
        /// verbatim copy of the same forty-six entries, so a forty-seventh converter added to one and
        /// missed on another would silently change what a value round-trips through based only on
        /// which options the caller reached for -- and nothing compared the three.
        ///
        /// Order is part of the contract: System.Text.Json consults converters in registration order
        /// and takes the first that claims the type.
        /// </remarks>
        /// <param name="options">Options to register into.</param>
        /// <param name="stringEnums">
        /// Whether to register <see cref="JsonStringEnumConverter"/>, which writes an enum as its
        /// name. The fast configuration leaves it off and writes the underlying number.
        /// </param>
        private static void AddPackageConverters(JsonSerializerOptions options, bool stringEnums)
        {
            // The caller can replace every enum converter without opting out of preset metadata.
            PresetResolvers.Add(options, PresetJsonTypeInfoResolver.Default);
            IList<JsonConverter> converters = options.Converters;
            converters.Add(WGuidConverter.Instance);
            converters.Add(RangeConverterFactory.Instance);
            converters.Add(FastVector2IntConverter.Instance);
            converters.Add(FastVector3IntConverter.Instance);
            // Name the closed gradient enum converters so Unity 2021.3 IL2CPP can compile them.
            if (stringEnums)
            {
                converters.Add(GradientNames);
                converters.Add(ColorSpaceNames);
                converters.Add(ParticleGradientNames);
                converters.Add(EnumNames);
            }
            else
            {
                converters.Add(GradientNumbers);
                converters.Add(ColorSpaceNumbers);
                converters.Add(ParticleGradientNumbers);
            }

            converters.Add(Vector3Converter.Instance);
            converters.Add(Vector2Converter.Instance);
            converters.Add(Vector4Converter.Instance);
            converters.Add(Vector2IntConverter.Instance);
            converters.Add(Vector3IntConverter.Instance);
            converters.Add(Matrix4x4Converter.Instance);
            converters.Add(QuaternionConverter.Instance);
            converters.Add(LayerMaskConverter.Instance);
            converters.Add(ResolutionConverter.Instance);
            converters.Add(RenderTextureDescriptorConverter.Instance);
            converters.Add(MinMaxCurveConverter.Instance);
            converters.Add(MinMaxGradientConverter.Instance);
            converters.Add(ColorBlockConverter.Instance);
            converters.Add(BoundingSphereConverter.Instance);
            converters.Add(RaycastHitConverter.Instance);
            converters.Add(TouchConverter.Instance);
            converters.Add(SceneConverter.Instance);
            converters.Add(PoseConverter.Instance);
            converters.Add(PlaneConverter.Instance);
            converters.Add(RayConverter.Instance);
            converters.Add(Ray2DConverter.Instance);
            converters.Add(RectOffsetConverter.Instance);
            converters.Add(RangeIntConverter.Instance);
            converters.Add(Hash128Converter.Instance);
            converters.Add(AnimationCurveConverter.Instance);
            converters.Add(GradientConverter.Instance);
            converters.Add(SphericalHarmonicsL2Converter.Instance);
            converters.Add(TypeConverter.Instance);
            converters.Add(GameObjectConverter.Instance);
            converters.Add(ColorConverter.Instance);
            converters.Add(Color32Converter.Instance);
            converters.Add(RectConverter.Instance);
            converters.Add(RectIntConverter.Instance);
            converters.Add(BoundsConverter.Instance);
            converters.Add(BoundsIntConverter.Instance);
            converters.Add(BitSetConverter.Instance);
            converters.Add(ImmutableBitSetConverter.Instance);
            converters.Add(DequeConverterFactory.Instance);
            converters.Add(CyclicBufferConverterFactory.Instance);
            converters.Add(SerializableSetConverterFactory.Instance);
            converters.Add(SerializableDictionaryConverterFactory.Instance);
            converters.Add(SerializableSortedDictionaryConverterFactory.Instance);
        }
    }

    /// <summary>
    /// Selects the wire format used by <see cref="Serializer"/>.
    /// </summary>
    /// <remarks>
    /// Choose a format based on your requirements:
    /// <list type="bullet">
    /// <item>
    /// <description>
    /// <see cref="Json"/> — Human‑readable and diff‑friendly. Uses System.Text.Json with Unity‑aware
    /// converters for common types (e.g., Vector2/3/4, Matrix4x4, Color, Type).
    /// Prefer for save files, configs, and tooling.
    /// </description>
    /// </item>
    /// <item>
    /// <description>
    /// <see cref="Protobuf"/> — Compact binary with great performance using protobuf‑net.
    /// Prefer for networking, large payloads, and memory‑sensitive scenarios.
    /// Requires opt‑in attributes like [ProtoContract]/[ProtoMember] or runtime models.
    /// </description>
    /// </item>
    /// <item>
    /// <description>
    /// <see cref="SystemBinary"/> — .NET BinaryFormatter. Legacy and trusted‑only. Not
    /// cross‑version/portable and unsafe for untrusted input. Use only for ephemeral/dev data.
    /// </description>
    /// </item>
    /// </list>
    /// </remarks>
    public enum SerializationType
    {
        /// <summary>Unspecified format; not valid for read/write.</summary>
        [Obsolete("Please use a valid enum value")]
        None = 0,

        /// <summary>Legacy .NET BinaryFormatter. Trusted/ephemeral data only.</summary>
        [Obsolete(
            "BinaryFormatter is obsolete and unsafe for untrusted data. "
                + "Prefer Json or Protobuf for new code."
        )]
        SystemBinary = 1,

        /// <summary>protobuf-net compact binary. Best for networking and high-performance.</summary>
        Protobuf = 2,

        /// <summary>System.Text.Json text. Human-readable and diff-friendly.</summary>
        Json = 3,
    }

    /// <summary>
    /// Unified serialization helpers for JSON, generated or legacy protobuf, and BinaryFormatter.
    /// </summary>
    /// <remarks>
    /// Highlights
    /// <list type="bullet">
    /// <item><description>JSON: Uses pooled writers and Unity‑aware converters; supports pretty printing.</description></item>
    /// <item><description>Protobuf: Compact binary via protobuf‑net; supports interface/abstract types via root resolution or <see cref="RegisterProtobufRoot(Type, Type)"/>.</description></item>
    /// <item><description>Binary: Convenience for legacy only; do not feed untrusted data.</description></item>
    /// <item><description>Minimal allocations with ArrayPool-backed streams to reduce GC pressure.</description></item>
    /// </list>
    /// When to use what
    /// <list type="bullet">
    /// <item><description>Prefer <see cref="SerializationType.Json"/> for save systems, settings, and tools.</description></item>
    /// <item><description>Prefer <see cref="SerializationType.Protobuf"/> for networking, large or frequent messages.</description></item>
    /// <item><description>Reserve <see cref="SerializationType.SystemBinary"/> for trusted legacy scenarios only.</description></item>
    /// </list>
    /// </remarks>
    /// <example>
    /// JSON save/config
    /// <code>
    /// var save = new SaveData { Level = 3 };
    /// // To string
    /// string text = Serializer.JsonStringify(save, pretty: true);
    /// // File IO
    /// Serializer.WriteToJsonFile(save, "save.json", pretty: true);
    /// var loaded = Serializer.ReadFromJsonFile&lt;SaveData&gt;("save.json");
    /// </code>
    /// Protobuf networking
    /// <code>
    /// [ProtoContract]
    /// class NetworkMessage { [ProtoMember(1)] public int Id { get; set; } }
    /// byte[] bytes = Serializer.ProtoSerialize(new NetworkMessage { Id = 42 });
    /// NetworkMessage msg = Serializer.ProtoDeserialize&lt;NetworkMessage&gt;(bytes);
    /// </code>
    /// Legacy BinaryFormatter (trusted only)
    /// <code>
    /// byte[] blob = Serializer.BinarySerialize(obj);
    /// var roundtrip = Serializer.BinaryDeserialize&lt;SomeType&gt;(blob);
    /// </code>
    /// </example>
    public static class Serializer
    {
        internal const int MaxCustomJsonWriterOptionShapes = 4;

        // Small payloads use protobuf-net buffer access; larger reads avoid repeated stream allocation.
#if !WALLSTOP_PROTO_ONLY
        private const int ProtobufMemoryStreamThreshold = 4096;
#endif

        internal static readonly ConcurrentDictionary<
            (bool Indented, JavaScriptEncoder Encoder, int MaxDepth),
            Utils.WallstopGenericPool<Utf8JsonWriter>
        > CustomJsonWriterPools = new();

#if !WALLSTOP_PROTO_ONLY
        internal static readonly ConcurrentDictionary<Type, Type> ProtobufRootCache = new();
        internal static readonly ConcurrentDictionary<Type, Type> ExplicitProtobufRootCache = new();

        private static readonly MethodInfo ProtoDeserializeTypeFromROM;
        private static readonly MethodInfo ProtoDeserializeTypeFromROS;
        private static readonly Func<
            Type,
            ReadOnlyMemory<byte>,
            object
        > ProtoDeserializeTypeFromROMFast;
        private static readonly Func<
            Type,
            ReadOnlySequence<byte>,
            object
        > ProtoDeserializeTypeFromROSFast;
        private static readonly Type NoRootMarker = typeof(void);

        private static readonly MethodInfo SerializeDequeWrapperMethod =
            typeof(Serializer).GetMethod(
                nameof(SerializeDequeWrapper),
                BindingFlags.NonPublic | BindingFlags.Static
            );
        private static readonly MethodInfo DeserializeDequeWrapperMethod =
            typeof(Serializer).GetMethod(
                nameof(DeserializeDequeWrapper),
                BindingFlags.NonPublic | BindingFlags.Static
            );
        private static readonly MethodInfo SerializeCyclicBufferWrapperMethod =
            typeof(Serializer).GetMethod(
                nameof(SerializeCyclicBufferWrapper),
                BindingFlags.NonPublic | BindingFlags.Static
            );
        private static readonly MethodInfo DeserializeCyclicBufferWrapperMethod =
            typeof(Serializer).GetMethod(
                nameof(DeserializeCyclicBufferWrapper),
                BindingFlags.NonPublic | BindingFlags.Static
            );

        // Cache method-group delegates because C# 9 allocates the conversion on every call.
        private static readonly Func<
            Type,
            Func<object, byte[]>
        > SpecialCollectionSerializerFactory = BuildSpecialCollectionSerializer;
        private static readonly Func<
            Type,
            Func<byte[], object>
        > SpecialCollectionDeserializerFactory = BuildSpecialCollectionDeserializer;

#endif
#pragma warning disable UAC0023 // Intentional legacy, trusted-only compatibility API; see SystemBinary docs.
        private static readonly Utils.WallstopGenericPool<BinaryFormatter> BinaryFormatterPool =
            new(() => new BinaryFormatter());
#pragma warning restore UAC0023

        private static readonly Utils.WallstopGenericPool<Utf8JsonWriter> JsonWriterPool =
            CreateJsonWriterPool(indented: false, encoder: null);
        private static readonly Action<Utf8JsonWriter> DisposeJsonWriterLease = DisposeJsonWriter;

        // The UTF-32 little-endian mark begins with the entire UTF-16 little-endian mark.
        private static readonly Encoding[] MarkedFileEncodings =
        {
            new UTF32Encoding(false, true, true),
            new UTF32Encoding(true, true, true),
            new UnicodeEncoding(false, true, true),
            new UnicodeEncoding(true, true, true),
        };

        /// <summary>
        /// Runtime types resolved for read-only options. Generated writes can leave the options
        /// mutable, so a later call must see any converters the caller added or removed. The
        /// table holds options weakly so per-call instances can be collected.
        /// </summary>
        private static readonly ConditionalWeakTable<
            JsonSerializerOptions,
            ConcurrentDictionary<Type, Type>
        > RuntimeWriteTypeCache = new();

        private static readonly ConditionalWeakTable<
            Type,
            ReflectionLightContract
        > PropertyContracts = new();
        private static readonly ConditionalWeakTable<Type, ReflectionLightContract> FieldContracts =
            new();

        static Serializer()
        {
#if !WALLSTOP_PROTO_ONLY
            // Serialization initialization must not depend on accessing JSON options first.
            ProtobufUnityModel.EnsureInitialized();
            try
            {
                MethodInfo[] methods = typeof(ProtoBuf.Serializer).GetMethods(
                    BindingFlags.Public | BindingFlags.Static
                );
                foreach (MethodInfo mi in methods)
                {
                    if (!string.Equals(mi.Name, "Deserialize", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    ParameterInfo[] pars = mi.GetParameters();
                    if (pars.Length != 2)
                    {
                        continue;
                    }

                    if (pars[0].ParameterType != typeof(Type))
                    {
                        continue;
                    }

                    Type p1 = pars[1].ParameterType;
                    switch (p1.IsGenericType)
                    {
                        case true when p1.GetGenericTypeDefinition() == typeof(ReadOnlyMemory<>):
                        {
                            Type genArg = p1.GetGenericArguments()[0];
                            if (genArg == typeof(byte))
                            {
                                ProtoDeserializeTypeFromROM ??= mi;
                                try
                                {
                                    ProtoDeserializeTypeFromROMFast =
                                        ReflectionHelpers.GetStaticMethodInvoker<
                                            Type,
                                            ReadOnlyMemory<byte>,
                                            object
                                        >(mi);
                                }
                                catch { }
                            }

                            break;
                        }
                        case true when p1.GetGenericTypeDefinition() == typeof(ReadOnlySequence<>):
                        {
                            Type genArg = p1.GetGenericArguments()[0];
                            if (genArg == typeof(byte))
                            {
                                ProtoDeserializeTypeFromROS ??= mi;
                                try
                                {
                                    ProtoDeserializeTypeFromROSFast =
                                        ReflectionHelpers.GetStaticMethodInvoker<
                                            Type,
                                            ReadOnlySequence<byte>,
                                            object
                                        >(mi);
                                }
                                catch { }
                            }

                            break;
                        }
                    }
                }
            }
            catch { }
#endif
        }

        /// <summary>
        /// Returns a copy of the package's Normal JSON options. The returned instance is independent
        /// of internal defaults, so modifying it won't affect global behavior. Cache and reuse the
        /// returned instance across calls to benefit from System.Text.Json metadata caches.
        /// </summary>
        public static JsonSerializerOptions CreateNormalJsonOptions()
        {
            return SerializerEncoding.GetNormalJsonOptions();
        }

        /// <summary>
        /// Returns a copy of the package's Pretty (indented) JSON options.
        /// </summary>
        public static JsonSerializerOptions CreatePrettyJsonOptions()
        {
            return SerializerEncoding.GetPrettyJsonOptions();
        }

        /// <summary>
        /// Returns a copy of the package's Fast JSON options, tuned for hot paths with reduced validation
        /// and features to minimize allocations and branching. See docs for trade-offs.
        /// </summary>
        public static JsonSerializerOptions CreateFastJsonOptions()
        {
            return SerializerEncoding.GetFastJsonOptions();
        }

        /// <summary>
        /// Returns a copy of the package's Fast POCO JSON options.
        /// Strict, minimal, and with no Unity-specific converters.
        /// Use for pure POCO graphs when you want the fastest possible serialization/deserialization.
        /// Notes:
        /// - Case-sensitive property names (faster matching)
        /// - No comments/trailing commas; strict numbers only
        /// - IncludeFields = false (prefer properties for performance)
        /// - Returns a new instance each call; cache and reuse within your app to leverage STJ metadata caches
        /// </summary>
        public static JsonSerializerOptions CreateFastPocoJsonOptions()
        {
            return new(SerializerEncoding.FastPocoJsonOptions);
        }

        /// <summary>
        /// Reports whether the code that <c>[WJsonContract]</c> generated supports <typeparamref name="T"/> with these options.
        /// </summary>
        /// <typeparam name="T">The type at the root of the JSON document.</typeparam>
        /// <param name="options">The options to check, or <c>null</c> for the package defaults.</param>
        /// <returns>
        /// <c>false</c> when the type has no generated code or the options need something it does not do.
        /// Calls then use reflection, with the same result.
        /// </returns>
        /// <remarks>
        /// <c>true</c> does not promise that each call uses generated code. Reflection still serves the first
        /// two calls with options of your own, a ninth options instance while eight others are in use, and
        /// writes near the depth limit or with custom indentation. With reflection disabled,
        /// supported caller options bind immediately, without caching mutable settings. Made for tests and
        /// startup checks: every call works the answer out again.
        /// </remarks>
        public static bool IsJsonGenerated<T>(JsonSerializerOptions options = null)
        {
            return WJsonCodecs.Serves(typeof(T), options ?? SerializerEncoding.NormalJsonOptions);
        }

        /// <summary>
        /// Reports whether protobuf serialization will write the byte layout this package documents.
        /// </summary>
        /// <param name="refusedTypes">
        /// The names of the types whose surrogate was refused. Empty when the method returns true.
        /// </param>
        /// <returns>True when every surrogate this package declares is in effect.</returns>
        /// <remarks>
        /// <para>
        /// <c>ProtoBuf.Meta.RuntimeTypeModel.Default</c> is process-global and freezes a type the
        /// first time anything serializes one. If another package -- or your own code calling
        /// <c>ProtoBuf.Serializer</c> directly -- reaches a type such as <see cref="UnityEngine.Vector3"/>
        /// before this package's <see cref="Serializer"/> is first touched, the surrogate for it can
        /// no longer be applied. The type still serializes, with a different byte layout and no
        /// exception, which is why a game that stores protobuf saves wants to ask this before it
        /// writes its first one.
        /// </para>
        /// <para>
        /// A refusal cannot be repaired: protobuf-net will not re-bind a frozen type. Fix the order
        /// instead -- touch <see cref="Serializer"/> during startup, before anything else
        /// serializes -- or fall back to JSON for that session. This method reports; it never
        /// changes the model.
        /// </para>
        /// <para>
        /// Under IL2CPP or WALLSTOP_PROTO_ONLY this always reports ready. protobuf-net builds its serializers by
        /// reflection, which an AOT compiler cannot emit, so these types are encoded by
        /// WallstopProto there and a refused registration changes nothing you can observe.
        /// </para>
        /// Null handling: <paramref name="refusedTypes"/> is never null.
        /// Thread-safety: safe to call from any thread once initialization has completed.
        /// </remarks>
        /// <example>
        /// <code><![CDATA[
        /// if (!Serializer.ProtobufSurrogatesReady(out IReadOnlyList<string> refused))
        /// {
        ///     Debug.LogError($"Refusing to autosave: {string.Join(", ", refused)} would encode wrongly.");
        ///     return;
        /// }
        /// ]]></code>
        /// </example>
        public static bool ProtobufSurrogatesReady(out IReadOnlyList<string> refusedTypes)
        {
            // Wake the registering static constructor before reporting its failures.
#if !WALLSTOP_PROTO_ONLY
            ProtobufUnityModel.EnsureInitialized();
#endif
#if ENABLE_IL2CPP || WALLSTOP_PROTO_ONLY
            refusedTypes = Array.Empty<string>();
            return true;
#else
            refusedTypes = ProtobufUnityModel.Refused;
            return refusedTypes.Count == 0;
#endif
        }

        /// <summary>
        /// Registers a legacy protobuf root unless WALLSTOP_PROTO_ONLY disables that backend.
        /// The root must be assignable to <paramref name="declared"/> and annotated with [ProtoContract].
        /// Subsequent deserializations to the declared type will use the registered root.
        /// </summary>
        /// <remarks>
        /// Use this when deserializing to an interface/abstract/object and you want deterministic root selection
        /// instead of relying on reflection inference.
        /// </remarks>
        /// <example>
        /// <code>
        /// // Given an interface and concrete implementation
        /// [ProtoContract] class PlayerJoined : IEvent { [ProtoMember(1)] public string Name { get; set; } }
        /// Serializer.RegisterProtobufRoot(typeof(IEvent), typeof(PlayerJoined));
        /// var evt = Serializer.ProtoDeserialize&lt;IEvent&gt;(bytes);
        /// </code>
        /// </example>
        /// <exception cref="ArgumentNullException">If declared or root is null.</exception>
        /// <exception cref="ArgumentException">If root is not assignable to declared or missing [ProtoContract].</exception>
        /// <exception cref="InvalidOperationException">If a conflicting root is already registered.</exception>
        /// <exception cref="SerializationConfigurationException">WALLSTOP_PROTO_ONLY disables legacy root registration.</exception>
        public static void RegisterProtobufRoot(Type declared, Type root)
        {
#if WALLSTOP_PROTO_ONLY
            SerializationFailureException.ThrowConfiguration<object>(
                SerializationFormat.Protobuf,
                SerializationOperation.Deserialize,
                "Legacy root registration is disabled by WALLSTOP_PROTO_ONLY. Use WProtoDeclaredRootAttribute for generated root dispatch."
            );
#else
            if (declared == null)
            {
                throw new ArgumentNullException(nameof(declared));
            }
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }
            if (!declared.IsAssignableFrom(root))
            {
                throw new ArgumentException(
                    $"Type {root.FullName} is not assignable to {declared.FullName}",
                    nameof(root)
                );
            }
            if (!ReflectionHelpers.HasAttributeSafe<ProtoContractAttribute>(root))
            {
                throw new ArgumentException(
                    $"Type {root.FullName} must be annotated with [ProtoContract]",
                    nameof(root)
                );
            }

            // Atomic publication gives every concurrent registrant the same winning root.
            Type existing = ExplicitProtobufRootCache.GetOrAdd(declared, root);
            if (existing != root)
            {
                throw new InvalidOperationException(
                    $"A different root {existing.FullName} is already registered for {declared.FullName}"
                );
            }

            ProtobufRootCache[declared] = root; // concurrent-overwrite: registration beats inference

            // Both serializers must agree on the declared root; payload bytes do not identify their contract.
            WallstopProto.WProtoDeclaredRootProvider.Claim(declared, root);
#endif
        }

        /// <summary>
        /// Generic convenience overload for registering a protobuf root type.
        /// </summary>
        /// <remarks>
        /// Useful for polymorphic APIs: map <typeparamref name="TDeclared"/> to <typeparamref name="TRoot"/> once,
        /// then call <see cref="ProtoDeserialize{T}(byte[])"/> for the declared type.
        /// </remarks>
        /// <example>
        /// <code>
        /// Serializer.RegisterProtobufRoot&lt;IEvent, PlayerJoined&gt;();
        /// IEvent evt = Serializer.ProtoDeserialize&lt;IEvent&gt;(bytes);
        /// </code>
        /// </example>
        public static void RegisterProtobufRoot<TDeclared, TRoot>()
            where TRoot : TDeclared
        {
            RegisterProtobufRoot(typeof(TDeclared), typeof(TRoot));
        }

        /// <summary>
        /// Deserializes a payload that was serialized with the specified <paramref name="serializationType"/>.
        /// </summary>
        /// <typeparam name="T">The target type.</typeparam>
        /// <param name="serialized">Payload bytes to decode.</param>
        /// <param name="serializationType">The format the payload is encoded with.</param>
        /// <returns>The decoded instance.</returns>
        /// <example>
        /// JSON
        /// <code>
        /// byte[] data = Serializer.JsonSerialize(save);
        /// SaveData loaded = Serializer.Deserialize&lt;SaveData&gt;(data, SerializationType.Json);
        /// </code>
        /// Protobuf
        /// <code>
        /// byte[] msg = Serializer.ProtoSerialize(message);
        /// NetworkMessage decoded = Serializer.Deserialize&lt;NetworkMessage&gt;(msg, SerializationType.Protobuf);
        /// </code>
        /// </example>
        public static T Deserialize<T>(byte[] serialized, SerializationType serializationType)
        {
            switch (serializationType)
            {
#pragma warning disable CS0618
                case SerializationType.SystemBinary:
#pragma warning restore CS0618
                {
                    return BinaryDeserialize<T>(serialized);
                }
                case SerializationType.Protobuf:
                {
                    return ProtoDeserialize<T>(serialized);
                }
                case SerializationType.Json:
                {
                    return JsonDeserialize<T>(serialized);
                }
                default:
                {
                    SerializationFailureException.ThrowConfiguration<T>(
                        SerializationFormat.Dispatcher,
                        SerializationOperation.Deserialize,
                        $"Unknown SerializationType '{(int)serializationType}'."
                    );
                    return default;
                }
            }
        }

        /// <summary>
        /// Attempts to deserialize bytes using <paramref name="serializationType"/>. Returns <see langword="false"/>
        /// and sets <paramref name="value"/> to <see langword="default"/> if the payload is null/empty or the
        /// codec rejects it. Programmer errors (unknown <see cref="SerializationType"/>, unresolved polymorphic
        /// root) still throw <see cref="SerializationFailureException"/>.
        /// </summary>
        public static bool TryDeserialize<T>(
            byte[] serialized,
            SerializationType serializationType,
            out T value
        )
        {
            try
            {
                value = Deserialize<T>(serialized, serializationType);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Serializes an instance into bytes using the specified <paramref name="serializationType"/>.
        /// </summary>
        /// <typeparam name="T">The instance type.</typeparam>
        /// <param name="instance">The instance to encode.</param>
        /// <param name="serializationType">The target wire format.</param>
        /// <returns>Serialized bytes.</returns>
        /// <example>
        /// <code>
        /// // As bytes
        /// byte[] data = Serializer.Serialize(save, SerializationType.Json);
        /// // Later
        /// SaveData loaded = Serializer.Deserialize&lt;SaveData&gt;(data, SerializationType.Json);
        /// </code>
        /// </example>
        public static byte[] Serialize<T>(T instance, SerializationType serializationType)
        {
            try
            {
                switch (serializationType)
                {
#pragma warning disable CS0618
                    case SerializationType.SystemBinary:
#pragma warning restore CS0618
                    {
                        if (instance == null)
                        {
                            SerializationFailureException.ThrowNullInput<T>(
                                SerializationFormat.Binary,
                                SerializationOperation.Serialize
                            );
                        }

                        return BinarySerialize(instance);
                    }
                    case SerializationType.Protobuf:
                    {
                        return ProtoSerialize(instance);
                    }
                    case SerializationType.Json:
                    {
                        return JsonSerialize(instance);
                    }
                    default:
                    {
                        SerializationFailureException.ThrowConfiguration<T>(
                            SerializationFormat.Dispatcher,
                            SerializationOperation.Serialize,
                            $"Unknown SerializationType '{(int)serializationType}'."
                        );
                        return default;
                    }
                }
            }
            catch (Exception exception) when (exception is not SerializationFailureException)
            {
                ThrowSerializeFailure<T>(serializationType, exception);
                return default;
            }
        }

        /// <summary>
        /// Serializes into a caller-provided buffer to avoid an extra allocation.
        /// </summary>
        /// <typeparam name="T">The instance type.</typeparam>
        /// <param name="instance">The instance to encode.</param>
        /// <param name="serializationType">The target wire format.</param>
        /// <param name="buffer">Destination buffer reference. Resized if too small.</param>
        /// <returns>The number of valid bytes written to <paramref name="buffer"/>.</returns>
        public static int Serialize<T>(
            T instance,
            SerializationType serializationType,
            ref byte[] buffer
        )
        {
            try
            {
                switch (serializationType)
                {
#pragma warning disable CS0618
                    case SerializationType.SystemBinary:
#pragma warning restore CS0618
                    {
                        if (instance == null)
                        {
                            SerializationFailureException.ThrowNullInput<T>(
                                SerializationFormat.Binary,
                                SerializationOperation.Serialize
                            );
                        }

                        return BinarySerialize(instance, ref buffer);
                    }
                    case SerializationType.Protobuf:
                    {
                        return ProtoSerialize(instance, ref buffer);
                    }
                    case SerializationType.Json:
                    {
                        return JsonSerialize(instance, ref buffer);
                    }
                    default:
                    {
                        SerializationFailureException.ThrowConfiguration<T>(
                            SerializationFormat.Dispatcher,
                            SerializationOperation.Serialize,
                            $"Unknown SerializationType '{(int)serializationType}'."
                        );
                        return 0;
                    }
                }
            }
            catch (Exception exception) when (exception is not SerializationFailureException)
            {
                ThrowSerializeFailure<T>(serializationType, exception);
                return 0;
            }
        }

        /// <summary>
        /// Deserializes bytes using legacy <c>BinaryFormatter</c>.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="data">Serialized bytes.</param>
        /// <remarks>
        /// Security: Never deserialize untrusted data with BinaryFormatter. It is obsolete and unsafe.
        /// Portability: Fragile across versions/platforms; avoid for long‑lived data.
        /// Prefer <see cref="JsonDeserialize{T}(string, System.Type, System.Text.Json.JsonSerializerOptions)"/> or <see cref="ProtoDeserialize{T}(byte[])"/> in production.
        /// </remarks>
        public static T BinaryDeserialize<T>(byte[] data)
        {
            if (data == null)
            {
                SerializationFailureException.ThrowNullInput<T>(
                    SerializationFormat.Binary,
                    SerializationOperation.Deserialize
                );
            }
            if (data.Length == 0)
            {
                SerializationFailureException.ThrowEmptyInput<T>(
                    SerializationFormat.Binary,
                    SerializationOperation.Deserialize
                );
            }

            try
            {
                using Utils.PooledResource<PooledReadOnlyMemoryStream> lease =
                    PooledReadOnlyMemoryStream.Rent(out PooledReadOnlyMemoryStream stream);
                stream.SetBuffer(data);
                using Utils.PooledResource<BinaryFormatter> fmtLease = BinaryFormatterPool.Get(
                    out BinaryFormatter binaryFormatter
                );
#pragma warning disable UAC0023 // Intentional legacy, trusted-only compatibility API.
                return (T)binaryFormatter.Deserialize(stream);
#pragma warning restore UAC0023
            }
            catch (SerializationFailureException)
            {
                throw;
            }
            catch (Exception e)
            {
                SerializationFailureException.ThrowCorrupt<T>(
                    SerializationFormat.Binary,
                    SerializationOperation.Deserialize,
                    data.Length,
                    SerializationStage.Decode,
                    e,
                    "BinaryFormatter rejected the payload."
                );
                return default;
            }
        }

        /// <summary>
        /// Attempts to deserialize bytes with <c>BinaryFormatter</c>. Returns <see langword="false"/>
        /// for null/empty/corrupt payloads.
        /// </summary>
        public static bool TryBinaryDeserialize<T>(byte[] data, out T value)
        {
            try
            {
                value = BinaryDeserialize<T>(data);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Serializes an object using legacy <c>BinaryFormatter</c>.
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">Object to serialize.</param>
        /// <returns>Serialized bytes.</returns>
        /// <remarks>
        /// Use for trusted, temporary data only. Not safe for untrusted input. Prefer JSON or protobuf.
        /// </remarks>
        /// <exception cref="SerializationCorruptDataException">The binary formatter refused the value.</exception>
        public static byte[] BinarySerialize<T>(T input)
        {
            byte[] buffer = null;
            BinarySerialize(input, ref buffer);
            return buffer;
        }

        /// <summary>
        /// Serializes to a caller buffer using <c>BinaryFormatter</c>.
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">Object to serialize.</param>
        /// <param name="buffer">Destination buffer reference. Resized if necessary.</param>
        /// <returns>Number of bytes written.</returns>
        /// <exception cref="SerializationCorruptDataException">The binary formatter refused the value.</exception>
        public static int BinarySerialize<T>(T input, ref byte[] buffer)
        {
            using Utils.PooledResource<PooledBufferStream> lease = PooledBufferStream.Rent(
                out PooledBufferStream stream
            );
            using Utils.PooledResource<BinaryFormatter> fmtLease = BinaryFormatterPool.Get(
                out BinaryFormatter binaryFormatter
            );
            try
            {
#pragma warning disable UAC0023 // Intentional legacy, trusted-only compatibility API.
                binaryFormatter.Serialize(stream, input);
#pragma warning restore UAC0023
            }
            catch (Exception exception)
                when (exception is SerializationException or NotSupportedException)
            {
                ThrowSerializeFailure<T>(SerializationFormat.Binary, exception);
                return 0;
            }
            return stream.ToArrayExact(ref buffer);
        }

        /// <summary>
        /// Deserializes protobuf‑net bytes to <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="data">Encoded protobuf payload.</param>
        /// <returns>The decoded instance.</returns>
        /// <remarks>
        /// Polymorphism and interfaces:
        /// - If <typeparamref name="T"/> is an interface, abstract type, or <see cref="object"/>, deserialization
        ///   requires a concrete root type. We resolve this by either using an abstract base that is marked with
        ///   <c>[ProtoContract]</c> and <c>[ProtoInclude]</c> for all subtypes (e.g.,
        ///   <c>AbstractRandom</c> in the random package) or by a previously registered mapping via
        ///   <see cref="RegisterProtobufRoot{TDeclared, TRoot}()"/>. If no unique root is found, a
        ///   <c>ProtoBuf.ProtoException</c> is thrown to avoid ambiguous heuristics.
        ///
        /// Examples
        /// <code><![CDATA[
        /// // 1) Using an abstract base with [ProtoInclude]s
        /// [ProtoContract]
        /// abstract class Message { }
        /// [ProtoContract] class Ping : Message { [ProtoMember(1)] public int Id { get; set; } }
        /// // Deserialize to the abstract base; protobuf-net resolves to Ping
        /// Message m = Serializer.ProtoDeserialize<Message>(bytes);
        ///
        /// // 2) Using an interface by registering a root
        /// interface IEvent { }
        /// [ProtoContract] class PlayerJoined : IEvent { [ProtoMember(1)] public string Name { get; set; } }
        /// Serializer.RegisterProtobufRoot<IEvent, PlayerJoined>();
        /// IEvent evt = Serializer.ProtoDeserialize<IEvent>(bytes);
        ///
        /// // 3) Overload that specifies the concrete type explicitly
        /// IEvent evt2 = Serializer.ProtoDeserialize<IEvent>(bytes, typeof(PlayerJoined));
        /// ]]></code>
        /// </remarks>
        public static T ProtoDeserialize<T>(byte[] data)
        {
#if WALLSTOP_PROTO || WALLSTOP_PROTO_ONLY
            if (data != null && TryWallstopProtoDeserialize(data, typeof(T), out T wproto))
            {
                return wproto;
            }
#endif

            if (data == null)
            {
                SerializationFailureException.ThrowNullInput<T>(
                    SerializationFormat.Protobuf,
                    SerializationOperation.Deserialize
                );
            }

#if WALLSTOP_PROTO_ONLY
            SerializationFailureException.ThrowTypeResolution<T>(
                SerializationFormat.Protobuf,
                SerializationOperation.Deserialize,
                "No generated formatter serves this request. Legacy protobuf-net fallback is disabled by WALLSTOP_PROTO_ONLY."
            );
            return default;
#else
            // Handle wrappers before empty-input checks: an empty collection legitimately encodes to zero bytes.
            Type declared = typeof(T);
            if (CollectionShape<T>.IsSerializableCollection)
            {
                try
                {
                    return DeserializeCollectionFromWrapper<T>(data);
                }
                catch (SerializationFailureException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    SerializationFailureException.ThrowCorrupt<T>(
                        SerializationFormat.Protobuf,
                        SerializationOperation.Deserialize,
                        data.Length,
                        SerializationStage.PostProcess,
                        e,
                        "Failed to unpack protobuf collection wrapper."
                    );
                    return default;
                }
            }

            // Special collection wrappers also accept zero-byte empty payloads.
            if (CollectionShape<T>.IsSpecialCollection)
            {
                try
                {
                    return DeserializeSpecialCollection<T>(data);
                }
                catch (SerializationFailureException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    SerializationFailureException.ThrowCorrupt<T>(
                        SerializationFormat.Protobuf,
                        SerializationOperation.Deserialize,
                        data.Length,
                        SerializationStage.PostProcess,
                        e,
                        "Failed to unpack protobuf collection wrapper."
                    );
                    return default;
                }
            }

            // An empty SerializableList also encodes to zero bytes.
            if (data.Length == 0 && CollectionShape<T>.IsSerializableList)
            {
                return Activator.CreateInstance<T>();
            }

            // Zero bytes encode an all-default message; rejecting them would reject this serializer's own output.

            try
            {
                if (ProtoDeserializeTypeFromROMFast != null)
                {
                    ReadOnlyMemory<byte> rom = new(data);
                    if (
                        ShouldUseRuntimeTypeForProtobuf<T>(
                            declared,
                            default,
                            forceRuntimeType: false
                        )
                    )
                    {
                        Type root = ResolveProtobufRootType(declared);
                        if (root != null)
                        {
                            return (T)ProtoDeserializeTypeFromROMFast(root, rom);
                        }

                        SerializationFailureException.ThrowTypeResolution<T>(
                            SerializationFormat.Protobuf,
                            SerializationOperation.Deserialize,
                            $"Unable to resolve a unique protobuf root for declared type {declared.FullName}. Register a root via RegisterProtobufRoot or annotate a shared abstract base with [ProtoInclude]s."
                        );
                    }

                    return (T)ProtoDeserializeTypeFromROMFast(declared, rom);
                }

                if (ProtoDeserializeTypeFromROSFast != null)
                {
                    ReadOnlySequence<byte> ros = new(data);
                    if (
                        ShouldUseRuntimeTypeForProtobuf<T>(
                            declared,
                            default,
                            forceRuntimeType: false
                        )
                    )
                    {
                        Type root = ResolveProtobufRootType(declared);
                        if (root != null)
                        {
                            return (T)ProtoDeserializeTypeFromROSFast(root, ros);
                        }

                        SerializationFailureException.ThrowTypeResolution<T>(
                            SerializationFormat.Protobuf,
                            SerializationOperation.Deserialize,
                            $"Unable to resolve a unique protobuf root for declared type {declared.FullName}. Register a root via RegisterProtobufRoot or annotate a shared abstract base with [ProtoInclude]s."
                        );
                    }

                    return (T)ProtoDeserializeTypeFromROSFast(declared, ros);
                }

                if (data.Length <= ProtobufMemoryStreamThreshold)
                {
                    using MemoryStream ms = new(data, writable: false);
                    if (
                        ShouldUseRuntimeTypeForProtobuf<T>(
                            declared,
                            default,
                            forceRuntimeType: false
                        )
                    )
                    {
                        Type root = ResolveProtobufRootType(declared);
                        if (root != null)
                        {
                            return (T)ProtoBuf.Serializer.Deserialize(root, ms);
                        }

                        SerializationFailureException.ThrowTypeResolution<T>(
                            SerializationFormat.Protobuf,
                            SerializationOperation.Deserialize,
                            $"Unable to resolve a unique protobuf root for declared type {declared.FullName}. Register a root via RegisterProtobufRoot or annotate a shared abstract base with [ProtoInclude]s."
                        );
                    }

                    return ProtoBuf.Serializer.Deserialize<T>(ms);
                }

                using Utils.PooledResource<PooledReadOnlyMemoryStream> lease =
                    PooledReadOnlyMemoryStream.Rent(out PooledReadOnlyMemoryStream stream);
                stream.SetBuffer(data);

                Type declaredLarge = typeof(T);
                if (
                    ShouldUseRuntimeTypeForProtobuf<T>(
                        declaredLarge,
                        default,
                        forceRuntimeType: false
                    )
                )
                {
                    Type root = ResolveProtobufRootType(declaredLarge);
                    if (root != null)
                    {
                        return (T)ProtoBuf.Serializer.Deserialize(root, stream);
                    }

                    SerializationFailureException.ThrowTypeResolution<T>(
                        SerializationFormat.Protobuf,
                        SerializationOperation.Deserialize,
                        $"Unable to resolve a unique protobuf root for declared type {declaredLarge.FullName}. Register a root via RegisterProtobufRoot or annotate a shared abstract base with [ProtoInclude]s."
                    );
                }

                return ProtoBuf.Serializer.Deserialize<T>(stream);
            }
            catch (SerializationFailureException)
            {
                throw;
            }
            catch (Exception e)
            {
                SerializationFailureException.ThrowCorrupt<T>(
                    SerializationFormat.Protobuf,
                    SerializationOperation.Deserialize,
                    data.Length,
                    SerializationStage.Decode,
                    e,
                    "protobuf-net rejected the payload."
                );
                return default;
            }
#endif
        }

        internal static bool ShouldUseRuntimeTypeForProtobuf<T>(
            Type declared,
            T instance,
            bool forceRuntimeType
        )
        {
            if (forceRuntimeType)
            {
                return true;
            }

            if (declared == null)
            {
                return true;
            }

            if (declared.IsInterface || declared.IsAbstract || declared == typeof(object))
            {
                return true;
            }

            // A different runtime type can need its own root contract to avoid subtype errors.
            if (!declared.IsValueType && instance != null && instance.GetType() != declared)
            {
                return true;
            }

            return false;
        }

#if !WALLSTOP_PROTO_ONLY
        /// <summary>
        /// Serializes a serializable collection to a protobuf wrapper and then to bytes.
        /// Uses cached reflection accessors for performance.
        /// </summary>
        internal static byte[] SerializeCollectionWithWrapper<T>(T input)
        {
            byte[] buffer = null;
            SerializeCollectionWithWrapper(input, ref buffer);
            return buffer;
        }

        /// <summary>
        /// Serializes a serializable collection into <paramref name="buffer"/>, growing it only when
        /// the payload does not fit, and returns the number of bytes written. The caller-buffer
        /// overload of <see cref="ProtoSerialize{T}(T, ref byte[], bool)"/> exists so a per-frame
        /// serialize allocates nothing; routing it through the array-returning overload above and
        /// copying meant one full-payload allocation plus one full-payload copy on every call.
        /// </summary>
        internal static int SerializeCollectionWithWrapper<T>(T input, ref byte[] buffer)
        {
            using Utils.PooledResource<PooledBufferStream> lease = PooledBufferStream.Rent(
                out PooledBufferStream stream
            );
            if (ProtoBuf.Meta.RuntimeTypeModel.Default.TrySerializeCollectionWrapper(stream, input))
            {
                return stream.ToArrayExact(ref buffer);
            }
            object wrapper = BuildCollectionWrapper(input);
            ProtoBuf.Serializer.NonGeneric.Serialize(stream, wrapper);
            return stream.ToArrayExact(ref buffer);
        }

        /// <summary>
        /// Deserializes a protobuf wrapper and constructs the serializable collection.
        /// Uses cached reflection accessors for performance.
        /// </summary>
        internal static T DeserializeCollectionFromWrapper<T>(byte[] data)
        {
            return (T)DeserializeCollectionFromWrapper(data, typeof(T));
        }

        internal static byte[] SerializeSpecialCollection<T>(T input)
        {
            if (input == null)
            {
                return Array.Empty<byte>();
            }

            Func<object, byte[]> serializer = ProtobufCollectionCodecs.Writers.GetOrAdd(
                input.GetType(),
                SpecialCollectionSerializerFactory
            );
            return serializer(input);
        }

        internal static T DeserializeSpecialCollection<T>(byte[] data)
        {
            return (T)DeserializeSpecialCollection(data, typeof(T));
        }

        internal static byte[] SerializeDequeWrapper<T>(Deque<T> input)
        {
#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
            LegacySequenceItems<T>.EnsureInitialized();
#endif
            DequeProtoWrapper<T> wrapper = new()
            {
                Items = input.ToArray(),
                Capacity = input.Capacity,
            };
            return SerializeWrapperObject(wrapper);
        }

        internal static Deque<T> DeserializeDequeWrapper<T>(byte[] data)
        {
#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
            LegacySequenceItems<T>.EnsureInitialized();
#endif
            using MemoryStream ms = new(data, writable: false);
            DequeProtoWrapper<T> wrapper =
                (DequeProtoWrapper<T>)
                    ProtoBuf.Serializer.NonGeneric.Deserialize(typeof(DequeProtoWrapper<T>), ms);

            int itemCount = wrapper.Items?.Length ?? 0;
            // Match Deque capacity reconciliation without allocating from a bare payload claim.
            Deque<T> result = new(wrapper.GetRestoredCapacity());
            for (int i = 0; i < itemCount; ++i)
            {
                result.PushBack(wrapper.Items[i]);
            }
            return result;
        }

        internal static byte[] SerializeCyclicBufferWrapper<T>(CyclicBuffer<T> input)
        {
#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
            LegacySequenceItems<T>.EnsureInitialized();
#endif
            T[] items = null;
            int count = input.Count;
            if (0 < count)
            {
                items = new T[count];
                for (int i = 0; i < count; ++i)
                {
                    items[i] = input[i];
                }
            }

            CyclicBufferProtoWrapper<T> wrapper = new()
            {
                Items = items,
                Capacity = input.Capacity,
            };
            return SerializeWrapperObject(wrapper);
        }

        internal static CyclicBuffer<T> DeserializeCyclicBufferWrapper<T>(byte[] data)
        {
#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
            LegacySequenceItems<T>.EnsureInitialized();
#endif
            using MemoryStream ms = new(data, writable: false);
            if (ReleasedCollectionLayout.IsCyclicBuffer(data))
            {
                ReleasedCyclicBufferProtoWrapper<T> released =
                    (ReleasedCyclicBufferProtoWrapper<T>)
                        ProtoBuf.Serializer.NonGeneric.Deserialize(
                            typeof(ReleasedCyclicBufferProtoWrapper<T>),
                            ms
                        );
                if (!released.TryRestore(out CyclicBuffer<T> restored))
                {
                    throw new InvalidOperationException(
                        "CyclicBuffer payload from before 3.4.0 is incomplete."
                    );
                }

                return restored;
            }

            CyclicBufferProtoWrapper<T> wrapper =
                (CyclicBufferProtoWrapper<T>)
                    ProtoBuf.Serializer.NonGeneric.Deserialize(
                        typeof(CyclicBufferProtoWrapper<T>),
                        ms
                    );

            int itemCount = wrapper.Items?.Length ?? 0;

            // CyclicBuffer allocates only as items arrive, so its capacity hint does not amplify memory use.
            int capacity = wrapper.Capacity < itemCount ? itemCount : wrapper.Capacity;

            return new CyclicBuffer<T>(capacity, wrapper.Items);
        }

        internal static byte[] SerializeSparseSetWrapper(SparseSet input)
        {
            SparseSetProtoWrapper wrapper = new()
            {
                Elements = input.ToArray(),
                Capacity = input.Capacity,
            };
            return SerializeWrapperObject(wrapper);
        }

        internal static SparseSet DeserializeSparseSetWrapper(byte[] data)
        {
            using MemoryStream ms = new(data, writable: false);
            if (ReleasedCollectionLayout.IsSparseSet(data))
            {
                ReleasedSparseSetProtoWrapper released = (ReleasedSparseSetProtoWrapper)
                    ProtoBuf.Serializer.NonGeneric.Deserialize(
                        typeof(ReleasedSparseSetProtoWrapper),
                        ms
                    );
                if (!released.TryRestore(out SparseSet restored))
                {
                    throw new InvalidOperationException(
                        "SparseSet payload from before 3.4.0 is incomplete or invalid."
                    );
                }

                return restored;
            }

            SparseSetProtoWrapper wrapper = (SparseSetProtoWrapper)
                ProtoBuf.Serializer.NonGeneric.Deserialize(typeof(SparseSetProtoWrapper), ms);

            if (!wrapper.TryRestore(out SparseSet result))
            {
                throw new InvalidOperationException(
                    "SparseSet payload contains invalid elements or an unsupported capacity."
                );
            }
            return result;
        }

        /// <summary>
        /// Checks if the type is a serializable collection type that needs wrapper-based protobuf serialization.
        /// Returns true for SerializableHashSet, SerializableSortedSet, SerializableDictionary, SerializableSortedDictionary.
        /// </summary>
        private static bool IsSerializableCollectionType(Type type)
        {
            if (type == null || !type.IsGenericType)
            {
                return false;
            }

            Type genericDef = type.GetGenericTypeDefinition();
            return genericDef == typeof(SerializableHashSet<>)
                || genericDef == typeof(SerializableSortedSet<>)
                || genericDef == typeof(SerializableDictionary<,>)
                || genericDef == typeof(SerializableSortedDictionary<,>);
        }

        /// <summary>
        /// Identifies <see cref="SerializableList{T}"/>, which shares the collections' zero-byte
        /// empty encoding but none of their wrapper machinery.
        /// </summary>
        /// <remarks>
        /// Its single <c>[ProtoMember]</c> is a repeated field with no scalar beside it, so an
        /// empty instance encodes to zero bytes -- exactly the case the empty-payload guard below
        /// exists to reject for ordinary messages. Unlike the set and dictionary types it needs no
        /// wrapper: its backing list is a direct member rather than an array synchronized through
        /// <c>OnAfterDeserialize</c>, so a default instance already is the correct empty list.
        /// </remarks>
        private static bool IsSerializableListType(Type type)
        {
            return type != null
                && type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(SerializableList<>);
        }

        private static Type ResolveCollectionWrapperType(Type type)
        {
            if (!type.IsGenericType)
            {
                return null;
            }

            Type genericDef = type.GetGenericTypeDefinition();
            Type[] arguments = type.GetGenericArguments();

            if (genericDef == typeof(SerializableHashSet<>))
            {
                return typeof(SerializableHashSetProtoWrapper<>).MakeGenericType(arguments);
            }

            if (genericDef == typeof(SerializableSortedSet<>))
            {
                return typeof(SerializableSortedSetProtoWrapper<>).MakeGenericType(arguments);
            }

            if (genericDef == typeof(SerializableDictionary<,>))
            {
                return typeof(SerializableDictionaryProtoWrapper<,>).MakeGenericType(arguments);
            }

            if (genericDef == typeof(SerializableSortedDictionary<,>))
            {
                return typeof(SerializableSortedDictionaryProtoWrapper<,>).MakeGenericType(
                    arguments
                );
            }

            return null;
        }

        private static object BuildCollectionWrapper<T>(T input)
        {
            Type type = typeof(T);
            Type wrapperType = CollectionShape<T>.WrapperType;
            if (wrapperType == null)
            {
                throw new InvalidOperationException(
                    $"Type {type} is not a supported serializable collection type."
                );
            }

            Type genericDef = type.GetGenericTypeDefinition();
            bool isSet =
                genericDef == typeof(SerializableHashSet<>)
                || genericDef == typeof(SerializableSortedSet<>);

            (
                Func<object, object> getItems,
                Action<object, object> _,
                Func<object, object> getKeys,
                Action<object, object> __,
                Func<object, object> getValues,
                Action<object, object> ___,
                Action<object, object> ____,
                Action<object> onBeforeSerialize,
                Action<object> _____
            ) = CollectionProtoAccessors.GetAccessors(type);

            (
                Func<object, object> _______,
                Action<object, object> setWrapperItems,
                Func<object, object> ________,
                Action<object, object> setWrapperKeys,
                Func<object, object> _________,
                Action<object, object> setWrapperValues
            ) = CollectionProtoAccessors.GetWrapperAccessors(wrapperType, isSet);

            onBeforeSerialize?.Invoke(input);

            object wrapper = CollectionShape<T>.WrapperFactory();
            if (isSet)
            {
                object items = getItems?.Invoke(input);
                setWrapperItems?.Invoke(wrapper, items);
            }
            else
            {
                object keys = getKeys?.Invoke(input);
                object values = getValues?.Invoke(input);
                setWrapperKeys?.Invoke(wrapper, keys);
                setWrapperValues?.Invoke(wrapper, values);
            }

            if (wrapper is INullableCollectionWrapper nullableWrapper)
            {
                nullableWrapper.PrepareNullableItems();
            }
            return wrapper;
        }

        private static object DeserializeCollectionFromWrapper(byte[] data, Type type)
        {
            using MemoryStream typedStream = new(data, writable: false);
            if (
                ProtoBuf.Meta.RuntimeTypeModel.Default.TryDeserializeCollectionWrapper(
                    type,
                    typedStream,
                    out object typedCollection
                )
            )
            {
                return typedCollection;
            }
            Type genericDef = type.GetGenericTypeDefinition();
            bool isSet =
                genericDef == typeof(SerializableHashSet<>)
                || genericDef == typeof(SerializableSortedSet<>);

            (
                Func<object, object> _,
                Action<object, object> setItems,
                Func<object, object> __,
                Action<object, object> setKeys,
                Func<object, object> ___,
                Action<object, object> setValues,
                Action<object, object> setPreserve,
                Action<object> ____,
                Action<object> onAfterDeserialize
            ) = CollectionProtoAccessors.GetAccessors(type);

            Type wrapperType;
            if (genericDef == typeof(SerializableHashSet<>))
            {
                wrapperType = typeof(SerializableHashSetProtoWrapper<>).MakeGenericType(
                    type.GetGenericArguments()
                );
            }
            else if (genericDef == typeof(SerializableSortedSet<>))
            {
                wrapperType = typeof(SerializableSortedSetProtoWrapper<>).MakeGenericType(
                    type.GetGenericArguments()
                );
            }
            else if (genericDef == typeof(SerializableDictionary<,>))
            {
                wrapperType = typeof(SerializableDictionaryProtoWrapper<,>).MakeGenericType(
                    type.GetGenericArguments()
                );
            }
            else if (genericDef == typeof(SerializableSortedDictionary<,>))
            {
                wrapperType = typeof(SerializableSortedDictionaryProtoWrapper<,>).MakeGenericType(
                    type.GetGenericArguments()
                );
            }
            else
            {
                throw new InvalidOperationException(
                    $"Type {type} is not a supported serializable collection type."
                );
            }

            (
                Func<object, object> getWrapperItems,
                Action<object, object> _____,
                Func<object, object> getWrapperKeys,
                Action<object, object> ______,
                Func<object, object> getWrapperValues,
                Action<object, object> _______
            ) = CollectionProtoAccessors.GetWrapperAccessors(wrapperType, isSet);

            using MemoryStream ms = new(data, writable: false);
            object wrapper = ProtoBuf.Serializer.NonGeneric.Deserialize(wrapperType, ms);
            if (
                wrapper is INullableCollectionWrapper nullableWrapper
                && !nullableWrapper.TryRestoreNullableItems()
            )
            {
                throw new InvalidDataException(
                    "Nullable dictionary presence bitmap does not match its arrays."
                );
            }

            object result = Activator.CreateInstance(type);
            if (isSet)
            {
                object items = getWrapperItems?.Invoke(wrapper);
                setItems?.Invoke(result, items);
            }
            else
            {
                object keys = getWrapperKeys?.Invoke(wrapper);
                object values = getWrapperValues?.Invoke(wrapper);
                setKeys?.Invoke(result, keys);
                setValues?.Invoke(result, values);
            }

            // Set preserve flag to prevent clearing during OnAfterDeserialize
            setPreserve?.Invoke(result, true);

            onAfterDeserialize?.Invoke(result);

            return result;
        }

        /// <summary>
        /// Checks if the type is one of our [ProtoContract] data structures whose per-type protobuf
        /// model build trips IL2CPP's unsupported GetTypeModifiers icall. These are routed through
        /// plain array/scalar wrapper POCOs in <see cref="SerializeSpecialCollection{T}"/> /
        /// <see cref="DeserializeSpecialCollection{T}"/> so protobuf-net never builds the original
        /// type's model. Covers Deque&lt;T&gt;, CyclicBuffer&lt;T&gt;, and the non-generic SparseSet.
        /// </summary>
        private static bool IsSpecialCollectionType(Type type)
        {
            if (type == null)
            {
                return false;
            }

            if (type == typeof(SparseSet))
            {
                return true;
            }

            if (!type.IsGenericType)
            {
                return false;
            }

            Type genericDef = type.GetGenericTypeDefinition();
            return genericDef == typeof(Deque<>) || genericDef == typeof(CyclicBuffer<>);
        }

        private static object DeserializeSpecialCollection(byte[] data, Type type)
        {
            Func<byte[], object> deserializer = ProtobufCollectionCodecs.Readers.GetOrAdd(
                type,
                SpecialCollectionDeserializerFactory
            );
            return deserializer(data);
        }

        private static Func<object, byte[]> BuildSpecialCollectionSerializer(Type type)
        {
            if (type == typeof(SparseSet))
            {
                return input => SerializeSparseSetWrapper((SparseSet)input);
            }

            Type genericDef = type.GetGenericTypeDefinition();
            Type elementType = type.GetGenericArguments()[0];
            MethodInfo open =
                genericDef == typeof(Deque<>)
                    ? SerializeDequeWrapperMethod
                    : SerializeCyclicBufferWrapperMethod;
            MethodInfo closed = open.MakeGenericMethod(elementType);
            return input =>
                (byte[])InvokeCollectionWriteMethod(
                    closed,
                    null,
                    new[] { input },
                    writesPayload: true
                );
        }

        private static object InvokeCollectionWriteMethod(
            MethodInfo method,
            object target,
            object[] arguments,
            bool writesPayload
        )
        {
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException exception)
                when (exception.InnerException is SerializationFailureException
                    || (writesPayload && IsLegacyProtobufFailure(exception.InnerException))
                )
            {
                /* Only this invocation belongs to us. Comparers in OnBeforeSerialize run before
                   encoding, and a deeper invocation exception could come from user code. */
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        private static Func<byte[], object> BuildSpecialCollectionDeserializer(Type type)
        {
            if (type == typeof(SparseSet))
            {
                return data => DeserializeSparseSetWrapper(data);
            }

#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
            // A save may arrive before the first instance, including through a runtime Type.
            RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            if (ProtobufCollectionCodecs.Readers.TryGetValue(type, out Func<byte[], object> read))
            {
                return read;
            }
#endif

            Type genericDef = type.GetGenericTypeDefinition();
            Type elementType = type.GetGenericArguments()[0];
            MethodInfo open =
                genericDef == typeof(Deque<>)
                    ? DeserializeDequeWrapperMethod
                    : DeserializeCyclicBufferWrapperMethod;
            MethodInfo closed = open.MakeGenericMethod(elementType);
            return data => closed.Invoke(null, new object[] { data });
        }

        private static byte[] SerializeWrapperObject(object wrapper)
        {
            using Utils.PooledResource<PooledBufferStream> lease = PooledBufferStream.Rent(
                out PooledBufferStream stream
            );
            ProtoBuf.Serializer.NonGeneric.Serialize(stream, wrapper);
            byte[] buffer = null;
            stream.ToArrayExact(ref buffer);
            return buffer;
        }
#endif

        /// <summary>
        /// Attempts to deserialize a protobuf payload. Returns <see langword="false"/> and sets
        /// <paramref name="value"/> to <see langword="default"/> for null or corrupt input.
        /// Polymorphic-root resolution failures still throw (programmer error).
        /// </summary>
        /// <remarks>
        /// An <b>empty</b> payload is not an input failure, whichever serializer answers: a contract
        /// whose members all equal their defaults encodes to zero bytes, so rejecting it would refuse
        /// to read back something this serializer wrote. Such a call returns <see langword="true"/>
        /// with an all-defaults instance. That includes <c>Vector3.zero</c>, <c>Color.clear</c> and
        /// every <c>Serializable*</c> collection when it is empty.
        /// </remarks>
        public static bool TryProtoDeserialize<T>(byte[] data, out T value)
        {
            try
            {
                value = ProtoDeserialize<T>(data);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Deserializes generated or legacy protobuf into the provided <paramref name="type"/>.
        /// </summary>
        /// <typeparam name="T">Expected return type after cast.</typeparam>
        /// <param name="data">Encoded protobuf payload.</param>
        /// <param name="type">Concrete type to deserialize to.</param>
        /// <returns>The decoded instance cast to <typeparamref name="T"/>.</returns>
        public static T ProtoDeserialize<T>(byte[] data, Type type)
        {
#if !WALLSTOP_PROTO_ONLY
            if (
                type == typeof(T)
                && (IsSerializableCollectionType(type) || IsSpecialCollectionType(type))
            )
            {
                return ProtoDeserialize<T>(data);
            }

#endif
#if WALLSTOP_PROTO || WALLSTOP_PROTO_ONLY
            // Accept a requested runtime type only when the registered formatter declares that contract or subtype.
            if (
                data != null
                && type != null
                && TryWallstopProtoDeserialize(data, type, out T wproto)
            )
            {
                return wproto;
            }
#endif

            if (data == null)
            {
                SerializationFailureException.ThrowNullInput<T>(
                    SerializationFormat.Protobuf,
                    SerializationOperation.Deserialize
                );
            }

            if (type == null)
            {
                SerializationFailureException.ThrowConfiguration<T>(
                    SerializationFormat.Protobuf,
                    SerializationOperation.Deserialize,
                    "Target Type argument is null."
                );
            }

#if WALLSTOP_PROTO_ONLY
            SerializationFailureException.ThrowTypeResolution<T>(
                SerializationFormat.Protobuf,
                SerializationOperation.Deserialize,
                "No generated formatter serves this request. Legacy protobuf-net fallback is disabled by WALLSTOP_PROTO_ONLY."
            );
            return default;
#else
            try
            {
                if (type == typeof(SparseSet))
                {
                    return (T)(object)ProtoDeserialize<SparseSet>(data);
                }

                if (IsSerializableCollectionType(type))
                {
                    return (T)DeserializeCollectionFromWrapper(data, type);
                }
                if (IsSpecialCollectionType(type))
                {
                    return (T)DeserializeSpecialCollection(data, type);
                }

                if (ProtoDeserializeTypeFromROMFast != null)
                {
                    ReadOnlyMemory<byte> rom = new(data);
                    return (T)ProtoDeserializeTypeFromROMFast(type, rom);
                }
                if (ProtoDeserializeTypeFromROSFast != null)
                {
                    ReadOnlySequence<byte> ros = new(data);
                    return (T)ProtoDeserializeTypeFromROSFast(type, ros);
                }

                if (data.Length <= ProtobufMemoryStreamThreshold)
                {
                    using MemoryStream ms = new(data, writable: false);
                    return (T)ProtoBuf.Serializer.Deserialize(type, ms);
                }

                using Utils.PooledResource<PooledReadOnlyMemoryStream> lease =
                    PooledReadOnlyMemoryStream.Rent(out PooledReadOnlyMemoryStream stream);
                stream.SetBuffer(data);
                return (T)ProtoBuf.Serializer.Deserialize(type, stream);
            }
            catch (SerializationFailureException)
            {
                throw;
            }
            catch (Exception e)
            {
                SerializationFailureException.ThrowCorrupt<T>(
                    SerializationFormat.Protobuf,
                    SerializationOperation.Deserialize,
                    data.Length,
                    SerializationStage.Decode,
                    e,
                    "protobuf-net rejected the payload."
                );
                return default;
            }
#endif
        }

        /// <summary>
        /// Attempts to deserialize a protobuf payload into the supplied <paramref name="type"/>.
        /// Returns <see langword="false"/> on null/empty/corrupt input. A null
        /// <paramref name="type"/> still throws (programmer error).
        /// </summary>
        public static bool TryProtoDeserialize<T>(byte[] data, Type type, out T value)
        {
            try
            {
                value = ProtoDeserialize<T>(data, type);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Serializes an instance using generated protobuf with optional legacy fallback.
        /// </summary>
        /// <typeparam name="T">Declared type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="forceRuntimeType">When true, always serialize as the runtime type; otherwise uses declared type unless it is interface/abstract/object.</param>
        /// <returns>Serialized bytes.</returns>
        /// <remarks>
        /// With <c>WALLSTOP_PROTO</c> defined, a type carrying <c>[WProtoContract]</c> is served by
        /// WallstopProto instead, including a value held as a base type it is declared a subtype
        /// of. The bytes are the same either way.
        /// <paramref name="forceRuntimeType"/> does not disable that: a generated formatter already
        /// dispatches on the runtime type.
        /// When declared dispatch declines and legacy routing selects a runtime type, a registered
        /// concrete writer also serves interface and object roots without reflection.
        /// Legacy map writes preserve present nullable defaults instead of omitting their fields.
        /// Older payloads that omitted those fields still decode the nullable value as null.
        /// Root dictionary wrappers preserve null slots with presence data that older readers do not support.
        /// </remarks>
        /// <example>
        /// <code>
        /// [ProtoContract]
        /// class NetworkMessage { [ProtoMember(1)] public int Id { get; set; } }
        /// var bytes = Serializer.ProtoSerialize(new NetworkMessage { Id = 5 });
        /// var msg = Serializer.ProtoDeserialize&lt;NetworkMessage&gt;(bytes);
        /// </code>
        /// </example>
        /// <exception cref="SerializationCorruptDataException">The protobuf writer refused the value.</exception>
        public static byte[] ProtoSerialize<T>(T input, bool forceRuntimeType = false)
        {
#if WALLSTOP_PROTO_ONLY
            if (TrySerializeGenerated(input, forceRuntimeType, out byte[] generated))
            {
                return generated;
            }
            return WallstopProto.WProtoFacade.Serialize(input);
#else

#if WALLSTOP_PROTO || WALLSTOP_PROTO_ONLY
            // Generated formatters already dispatch runtime subtypes; forceRuntimeType must not divert AOT calls to reflection.
            if (TrySerializeGenerated(input, forceRuntimeType, out byte[] wproto))
            {
                return wproto;
            }
#endif

            byte[] buffer = null;
            SerializeLegacyProtobuf(input, ref buffer, forceRuntimeType);
            return buffer;

#endif
        }

        /// <summary>
        /// Serializes generated or legacy protobuf into a caller-provided buffer.
        /// </summary>
        /// <typeparam name="T">Declared type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="buffer">Destination buffer reference. Resized if necessary.</param>
        /// <param name="forceRuntimeType">When true, always serialize as the runtime type.</param>
        /// <returns>Number of bytes written.</returns>
        /// <exception cref="SerializationCorruptDataException">The protobuf writer refused the value.</exception>
        public static int ProtoSerialize<T>(
            T input,
            ref byte[] buffer,
            bool forceRuntimeType = false
        )
        {
#if WALLSTOP_PROTO_ONLY
            try
            {
                WallstopProto.WProtoWriteResult result = SerializeGenerated(
                    input,
                    ref buffer,
                    forceRuntimeType
                );
                if (result.Served)
                {
                    return result.Length;
                }
                SerializationFailureException.ThrowTypeResolution<T>(
                    SerializationFormat.Protobuf,
                    SerializationOperation.Serialize,
                    "No generated formatter serves this request. Legacy protobuf-net fallback is disabled by WALLSTOP_PROTO_ONLY."
                );
                return 0;
            }
            catch (Exception exception) when (exception is not SerializationFailureException)
            {
                ThrowSerializeFailure<T>(SerializationFormat.Protobuf, exception);
                return 0;
            }
#else

#if WALLSTOP_PROTO || WALLSTOP_PROTO_ONLY
            // The caller-buffer overload must use the same generated formatter dispatch as the allocating overload.
            WallstopProto.WProtoWriteResult wproto = SerializeGenerated(
                input,
                ref buffer,
                forceRuntimeType
            );
            if (wproto.Served)
            {
                return wproto.Length;
            }
#endif

            return SerializeLegacyProtobuf(input, ref buffer, forceRuntimeType);

#endif
        }

        /// <summary>
        /// Deserializes JSON text to <typeparamref name="T"/> using Unity‑aware converters.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="data">JSON string.</param>
        /// <param name="type">Optional concrete target type (defaults to <typeparamref name="T"/>).</param>
        /// <param name="options">Serializer options; defaults include converters for Unity types and ReferenceHandler.IgnoreCycles.</param>
        /// <returns>The decoded instance.</returns>
        public static T JsonDeserialize<T>(
            string data,
            Type type = null,
            JsonSerializerOptions options = null
        )
        {
            if (data == null)
            {
                SerializationFailureException.ThrowNullInput<T>(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize
                );
            }
            if (data.Length == 0)
            {
                SerializationFailureException.ThrowEmptyInput<T>(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize
                );
            }

            try
            {
                Type resolvedType = type ?? typeof(T);
                JsonSerializerOptions resolvedOptions = options
                    ?? SerializerEncoding.NormalJsonOptions;
                if (WJsonCodecs.TryReadText(data, resolvedType, resolvedOptions, out T generated))
                {
                    return generated;
                }

                return (T)
                    JsonSerializer.Deserialize(
                        data,
                        resolvedType,
                        SerializerEncoding.ForSystemTextJson(resolvedOptions, resolvedType)
                    );
            }
            catch (SerializationFailureException)
            {
                throw;
            }
            catch (Exception e)
            {
                SerializationFailureException.ThrowCorrupt<T>(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize,
                    data.Length,
                    SerializationStage.Decode,
                    e,
                    "System.Text.Json rejected the payload."
                );
                return default;
            }
        }

        /// <summary>
        /// Deserializes JSON text under package-owned read limits, refusing an over-budget document
        /// before any of it is decoded.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="data">JSON string.</param>
        /// <param name="type">Concrete target type, or <see langword="null"/> for <typeparamref name="T"/>.</param>
        /// <param name="options">Serializer options, or <see langword="null"/> for the Unity-aware defaults.</param>
        /// <param name="limits">Immutable per-container limits; <see langword="null"/> uses the default limits.</param>
        /// <returns>The decoded instance.</returns>
        /// <remarks>
        /// The limits are held before the decode rather than during it, so a hostile document is
        /// refused instead of truncated. Existing overloads keep System.Text.Json's own bounds.
        /// </remarks>
        public static T JsonDeserialize<T>(
            string data,
            Type type,
            JsonSerializerOptions options,
            WJsonReadLimits limits
        )
        {
            if (data == null)
            {
                SerializationFailureException.ThrowNullInput<T>(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize
                );
            }
            if (data.Length == 0)
            {
                SerializationFailureException.ThrowEmptyInput<T>(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize
                );
            }

            /*
                Encode once and both judge and decode those bytes: transcoding inside System.Text.Json
                would repeat the work the gate already paid for. The encoder is strict, because the
                overloads without limits hand text this corrupt to System.Text.Json directly, which
                refuses it -- substituting U+FFFD here would make the limit-taking spelling decode
                what the plain spelling rejects.
            */
            int maximumByteCount = SerializerEncoding.Encoding.GetMaxByteCount(data.Length);
            using PooledArray<byte> lease = SystemArrayPool<byte>.Get(
                maximumByteCount,
                out byte[] utf8
            );
            int byteCount;
            try
            {
                byteCount = SerializerEncoding.StrictUtf8.GetBytes(data, 0, data.Length, utf8, 0);
            }
            catch (EncoderFallbackException exception)
            {
                throw new SerializationCorruptDataException(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize,
                    type ?? typeof(T),
                    SerializationFailureException.DescribeString(data.Length),
                    SerializationStage.Decode,
                    "The JSON text is not valid UTF-16 (it carries an unpaired surrogate or "
                        + "otherwise unencodable scalar), so it cannot be judged or decoded as "
                        + "written. Refused rather than re-encoded with replacement characters, "
                        + "which would silently change the value.",
                    exception
                );
            }

            return JsonDeserializeUtf8Slice<T>(
                utf8,
                byteCount,
                type,
                options,
                limits ?? WJsonReadLimits.Default
            );
        }

        /// <summary>
        /// Attempts to deserialize a JSON string. Returns <see langword="false"/> for null/empty/corrupt input.
        /// </summary>
        public static bool TryJsonDeserialize<T>(
            string data,
            out T value,
            Type type = null,
            JsonSerializerOptions options = null
        )
        {
            try
            {
                value = JsonDeserialize<T>(data, type, options);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Attempts to deserialize a JSON string under read limits. Returns <see langword="false"/>
        /// for null, empty, corrupt, or over-budget input.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="data">JSON string.</param>
        /// <param name="value">Receives the decoded instance, or <c>default</c> on failure.</param>
        /// <param name="type">Concrete target type, or <see langword="null"/> for <typeparamref name="T"/>.</param>
        /// <param name="options">Serializer options, or <see langword="null"/> for the Unity-aware defaults.</param>
        /// <param name="limits">Immutable per-container limits; <see langword="null"/> uses the default limits.</param>
        /// <returns><see langword="false"/> when the document was refused.</returns>
        public static bool TryJsonDeserialize<T>(
            string data,
            out T value,
            Type type,
            JsonSerializerOptions options,
            WJsonReadLimits limits
        )
        {
            try
            {
                value = JsonDeserialize<T>(data, type, options, limits);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Deserializes JSON bytes (UTF-8) to <typeparamref name="T"/> using Unity-aware converters.
        /// Avoids intermediate string allocation by using span-based System.Text.Json APIs.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="data">UTF-8 JSON bytes.</param>
        /// <param name="type">Optional concrete target type (defaults to <typeparamref name="T"/>).</param>
        /// <param name="options">Serializer options; defaults include Unity converters.</param>
        /// <returns>The decoded instance.</returns>
        public static T JsonDeserialize<T>(
            byte[] data,
            Type type = null,
            JsonSerializerOptions options = null
        )
        {
            return JsonDeserializeUtf8Slice<T>(data, data?.Length ?? 0, type, options);
        }

        /// <summary>
        /// Deserializes JSON bytes under package-owned read limits, refusing an over-budget
        /// document before any of it is decoded.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="data">UTF-8 JSON bytes.</param>
        /// <param name="type">Concrete target type, or <see langword="null"/> for <typeparamref name="T"/>.</param>
        /// <param name="options">Serializer options, or <see langword="null"/> for the Unity-aware defaults.</param>
        /// <param name="limits">Immutable per-container limits; <see langword="null"/> uses the default limits.</param>
        /// <returns>The decoded instance.</returns>
        public static T JsonDeserialize<T>(
            byte[] data,
            Type type,
            JsonSerializerOptions options,
            WJsonReadLimits limits
        )
        {
            return JsonDeserializeUtf8Slice<T>(
                data,
                data?.Length ?? 0,
                type,
                options,
                limits ?? WJsonReadLimits.Default
            );
        }

        /// <summary>
        /// Attempts to deserialize JSON bytes. Returns <see langword="false"/> for null/empty/corrupt input.
        /// </summary>
        public static bool TryJsonDeserialize<T>(
            byte[] data,
            out T value,
            Type type = null,
            JsonSerializerOptions options = null
        )
        {
            try
            {
                value = JsonDeserialize<T>(data, type, options);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Attempts to deserialize JSON bytes under read limits. Returns <see langword="false"/>
        /// for null, empty, corrupt, or over-budget input.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="data">UTF-8 JSON bytes.</param>
        /// <param name="value">Receives the decoded instance, or <c>default</c> on failure.</param>
        /// <param name="type">Concrete target type, or <see langword="null"/> for <typeparamref name="T"/>.</param>
        /// <param name="options">Serializer options, or <see langword="null"/> for the Unity-aware defaults.</param>
        /// <param name="limits">Immutable per-container limits; <see langword="null"/> uses the default limits.</param>
        /// <returns><see langword="false"/> when the document was refused.</returns>
        public static bool TryJsonDeserialize<T>(
            byte[] data,
            out T value,
            Type type,
            JsonSerializerOptions options,
            WJsonReadLimits limits
        )
        {
            try
            {
                value = JsonDeserialize<T>(data, type, options, limits);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Fast-path JSON deserialize using strict, allocation-lean options.
        /// </summary>
        public static T JsonDeserializeFast<T>(byte[] data)
        {
            if (data == null)
            {
                SerializationFailureException.ThrowNullInput<T>(
                    SerializationFormat.JsonFast,
                    SerializationOperation.Deserialize
                );
            }

            ReadOnlySpan<byte> span = SkipByteOrderMark(data);
            if (span.IsEmpty)
            {
                SerializationFailureException.ThrowEmptyInput<T>(
                    SerializationFormat.JsonFast,
                    SerializationOperation.Deserialize
                );
            }

            try
            {
                JsonSerializerOptions options = SerializerEncoding.FastJsonOptions;
                if (WJsonCodecs.TryRead(span, typeof(T), options, out T generated))
                {
                    return generated;
                }

                return JsonSerializer.Deserialize<T>(span, options);
            }
            catch (SerializationFailureException)
            {
                throw;
            }
            catch (Exception e)
            {
                SerializationFailureException.ThrowCorrupt<T>(
                    SerializationFormat.JsonFast,
                    SerializationOperation.Deserialize,
                    data.Length,
                    SerializationStage.Decode,
                    e,
                    "System.Text.Json (fast options) rejected the payload."
                );
                return default;
            }
        }

        /// <summary>
        /// Attempts a fast-path JSON deserialize. Returns <see langword="false"/> for null/empty/corrupt input.
        /// </summary>
        public static bool TryJsonDeserializeFast<T>(byte[] data, out T value)
        {
            try
            {
                value = JsonDeserializeFast<T>(data);
                return true;
            }
            catch (SerializationInputException)
            {
                value = default;
                return false;
            }
            catch (SerializationCorruptDataException)
            {
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Serializes an instance to JSON bytes (UTF‑8) using Unity‑aware converters.
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <returns>UTF‑8 JSON bytes.</returns>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static byte[] JsonSerialize<T>(T input)
        {
            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            WriteJsonToBuffer(input, SerializerEncoding.NormalJsonOptions, bufferWriter);
            byte[] buffer = null;
            bufferWriter.ToArrayExact(ref buffer);
            return buffer;
        }

        /// <summary>
        /// Serializes an instance to JSON bytes (UTF-8) using caller-provided options.
        /// Tip: Reuse the same options instance across calls to benefit from metadata caches.
        /// </summary>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static byte[] JsonSerialize<T>(T input, JsonSerializerOptions options)
        {
            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            WriteJsonToBuffer(input, options ?? SerializerEncoding.NormalJsonOptions, bufferWriter);
            byte[] buffer = null;
            bufferWriter.ToArrayExact(ref buffer);
            return buffer;
        }

        /// <summary>
        /// Serializes an instance to JSON bytes (UTF‑8) into a caller-provided buffer.
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="buffer">Destination buffer reference. Resized if necessary.</param>
        /// <returns>Number of bytes written.</returns>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static int JsonSerialize<T>(T input, ref byte[] buffer)
        {
            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            WriteJsonToBuffer(input, SerializerEncoding.NormalJsonOptions, bufferWriter);
            return bufferWriter.ToArrayExact(ref buffer);
        }

        /// <summary>
        /// Serializes into a caller-provided buffer using caller options.
        /// Reuses the provided buffer when large enough to avoid allocations; resizes if necessary.
        /// </summary>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static int JsonSerialize<T>(
            T input,
            JsonSerializerOptions options,
            ref byte[] buffer
        )
        {
            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            WriteJsonToBuffer(input, options ?? SerializerEncoding.NormalJsonOptions, bufferWriter);
            return bufferWriter.ToArrayExact(ref buffer);
        }

        /// <summary>
        /// Serializes into a caller-provided buffer using caller options and a size hint to reduce growth copies.
        /// Provide an approximate size of the final payload to minimize buffer growth/copy churn for large outputs.
        /// Example: for large int[] payloads, estimate (count * 12) + overhead.
        /// </summary>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static int JsonSerialize<T>(
            T input,
            JsonSerializerOptions options,
            int sizeHint,
            ref byte[] buffer
        )
        {
            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            if (0 < sizeHint)
            {
                bufferWriter.Preallocate(sizeHint);
            }
            WriteJsonToBuffer(input, options ?? SerializerEncoding.NormalJsonOptions, bufferWriter);
            return bufferWriter.ToArrayExact(ref buffer);
        }

        /// <summary>
        /// Fast-path JSON serialize using strict, allocation-lean options.
        /// </summary>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static byte[] JsonSerializeFast<T>(T input)
        {
            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            WriteJsonToBuffer(
                input,
                SerializerEncoding.FastJsonOptions,
                bufferWriter,
                SerializationFormat.JsonFast
            );
            byte[] buffer = null;
            bufferWriter.ToArrayExact(ref buffer);
            return buffer;
        }

        /// <summary>
        /// Fast-path JSON serialize into a caller-provided buffer.
        /// </summary>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static int JsonSerializeFast<T>(T input, ref byte[] buffer)
        {
            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            WriteJsonToBuffer(
                input,
                SerializerEncoding.FastJsonOptions,
                bufferWriter,
                SerializationFormat.JsonFast
            );
            return bufferWriter.ToArrayExact(ref buffer);
        }

        /// <summary>
        /// Serializes an instance to a JSON string.
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="pretty">Write indented output when true.</param>
        /// <returns>JSON text.</returns>
        /// <example>
        /// <code>
        /// var json = Serializer.JsonStringify(save, pretty: true);
        /// var roundtrip = Serializer.JsonDeserialize&lt;SaveData&gt;(json);
        /// </code>
        /// </example>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static string JsonStringify<T>(T input, bool pretty = false)
        {
            JsonSerializerOptions options = pretty
                ? SerializerEncoding.PrettyJsonOptions
                : SerializerEncoding.NormalJsonOptions;

            return JsonStringify(input, options);
        }

        /// <summary>
        /// Serializes an instance to a JSON string using the provided <paramref name="options"/>.
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="options">Serializer options.</param>
        /// <returns>JSON text.</returns>
        /// <exception cref="SerializationCorruptDataException">The JSON writer reported <see cref="JsonException"/> or <see cref="NotSupportedException"/>, or the AOT writer could not read an included member.</exception>
        public static string JsonStringify<T>(T input, JsonSerializerOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            try
            {
                Type parameterType = typeof(T);
                if (
                    parameterType.IsAbstract
                    || parameterType.IsInterface
                    || parameterType == typeof(object)
                )
                {
                    object data = input;
                    if (data == null)
                    {
                        return "{}";
                    }

                    return SerializeValueAotSafe(data, parameterType, options);
                }

                return SerializeValueAotSafe(input, parameterType, options);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException)
            {
                ThrowSerializeFailure<T>(SerializationFormat.Json, exception);
                return default;
            }
        }

        /// <summary>
        /// Reads JSON text from a file (UTF‑8) and deserializes to <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="path">File path.</param>
        /// <returns>Decoded instance.</returns>
        public static T ReadFromJsonFile<T>(string path)
        {
            byte[] settingsAsBytes = File.ReadAllBytes(path);
            return JsonDeserialize<T>(settingsAsBytes);
        }

        /// <summary>
        /// Asynchronously reads JSON text from a file (UTF‑8) and deserializes to <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">Target type.</typeparam>
        /// <param name="path">File path.</param>
        /// <returns>Decoded instance.</returns>
        public static async Task<T> ReadFromJsonFileAsync<T>(string path)
        {
            byte[] settingsAsBytes = await File.ReadAllBytesAsync(path);
            return JsonDeserialize<T>(settingsAsBytes);
        }

        /// <summary>
        /// Asynchronously reads JSON with cancellation.
        /// </summary>
        public static async Task<T> ReadFromJsonFileAsync<T>(
            string path,
            System.Threading.CancellationToken cancellationToken
        )
        {
            using FileStream fs = new(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                4096,
                useAsync: true
            );
            return await ReadJsonStreamAsync<T>(fs, cancellationToken);
        }

        /// <summary>
        /// Writes an instance to a JSON file (UTF‑8).
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="path">Destination file path.</param>
        /// <param name="pretty">Write indented output when true.</param>
        /// <remarks>
        /// The write is staged and swapped by <see cref="DurableFile"/>, so an interrupted write
        /// leaves the previous document intact instead of truncating it.
        /// </remarks>
        /// <exception cref="SerializationCorruptDataException">The JSON writer refused the value before writing the file.</exception>
        public static void WriteToJsonFile<T>(T input, string path, bool pretty = true)
        {
            string jsonAsText = JsonStringify(input, pretty);
            WriteTextDurably(path, jsonAsText);
        }

        /// <summary>
        /// Asynchronously writes an instance to a JSON file (UTF‑8).
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="path">Destination file path.</param>
        /// <param name="pretty">Write indented output when true.</param>
        /// <exception cref="SerializationCorruptDataException">The JSON writer refused the value before writing the file.</exception>
        public static async Task WriteToJsonFileAsync<T>(T input, string path, bool pretty = true)
        {
            string jsonAsText = JsonStringify(input, pretty);
            await WriteTextDurablyAsync(path, jsonAsText, System.Threading.CancellationToken.None);
        }

        /// <summary>
        /// Asynchronously writes an instance to a JSON file (UTF‑8) with cancellation.
        /// </summary>
        /// <exception cref="SerializationCorruptDataException">The JSON writer refused the value before writing the file.</exception>
        public static async Task WriteToJsonFileAsync<T>(
            T input,
            string path,
            bool pretty,
            System.Threading.CancellationToken cancellationToken
        )
        {
            string jsonAsText = JsonStringify(input, pretty);
            await WriteTextDurablyAsync(path, jsonAsText, cancellationToken);
        }

        /// <summary>
        /// Writes an instance to a JSON file (UTF‑8) using the provided <paramref name="options"/>.
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="path">Destination file path.</param>
        /// <param name="options">Serializer options.</param>
        /// <exception cref="SerializationCorruptDataException">The JSON writer refused the value before writing the file.</exception>
        public static void WriteToJsonFile<T>(T input, string path, JsonSerializerOptions options)
        {
            string jsonAsText = JsonStringify(input, options);
            WriteTextDurably(path, jsonAsText);
        }

        /// <summary>
        /// Asynchronously writes an instance to a JSON file (UTF‑8) using the provided <paramref name="options"/>.
        /// </summary>
        /// <typeparam name="T">Instance type.</typeparam>
        /// <param name="input">The instance to serialize.</param>
        /// <param name="path">Destination file path.</param>
        /// <param name="options">Serializer options.</param>
        /// <exception cref="SerializationCorruptDataException">The JSON writer refused the value before writing the file.</exception>
        public static async Task WriteToJsonFileAsync<T>(
            T input,
            string path,
            JsonSerializerOptions options
        )
        {
            string jsonAsText = JsonStringify(input, options);
            await WriteTextDurablyAsync(path, jsonAsText, System.Threading.CancellationToken.None);
        }

        /// <summary>
        /// Reads a JSON file as UTF-8 or as UTF-16 or UTF-32 with a byte order mark.
        /// </summary>
        /// <typeparam name="T">Type to deserialize.</typeparam>
        /// <param name="path">File to read.</param>
        /// <param name="value">The decoded value on success, or the type's default on failure.</param>
        /// <returns>False if the file cannot be read, its text encoding is damaged or the JSON cannot be decoded.</returns>
        public static bool TryReadFromJsonFile<T>(string path, out T value)
        {
            return TryReadFromJsonFile(path, out value, out _);
        }

        /// <summary>Reads a JSON file and reports the cause of a failed read.</summary>
        /// <remarks>
        /// Reads the file once as UTF-8 or as UTF-16 or UTF-32 with a byte order mark.
        /// Invalid text returns a <see cref="DecoderFallbackException"/>. JSON failures
        /// return a <see cref="SerializationFailureException"/>. File errors pass through
        /// from <see cref="DurableFile"/> unchanged.
        /// </remarks>
        /// <typeparam name="T">Type to deserialize.</typeparam>
        /// <param name="path">File to read.</param>
        /// <param name="value">The decoded value on success, or the type's default on failure.</param>
        /// <param name="error">The original failure, or null on success.</param>
        /// <returns>True if the file was read and decoded, including a valid null result.</returns>
        public static bool TryReadFromJsonFile<T>(string path, out T value, out Exception error)
        {
            if (
                !DurableFile.TryReadAllBytes(
                    path,
                    out PooledArray<byte> bytes,
                    out Exception readFailure
                )
            )
            {
                value = default;
                error = readFailure;
                return false;
            }

            try
            {
                string json;
                using (bytes)
                {
                    ReadOnlySpan<byte> data = bytes.array.AsSpan(0, bytes.length);
                    json = DecodeFileText(data);
                }
                value = JsonDeserialize<T>(json);
                error = null;
                return true;
            }
            catch (Exception failure)
            {
                value = default;
                error = failure;
                return false;
            }
        }

        /// <summary>Reads a JSON file and keeps the exact bytes used to decode it.</summary>
        /// <remarks>
        /// Reads once with the same encoding checks as
        /// <see cref="TryReadFromJsonFile{T}(string, out T, out Exception)"/>.
        /// The snapshot includes any byte order mark. Keep it unchanged to compare against
        /// the current file with
        /// <see cref="DurableFile.TryCompareExchangeBytes(string, byte[], byte[], out bool, out Exception)"/>.
        /// A null snapshot means the read failed. It does not establish that the file is absent.
        /// </remarks>
        /// <typeparam name="T">Type to deserialize.</typeparam>
        /// <param name="path">File to read.</param>
        /// <param name="value">The decoded value on success, or the type's default on failure.</param>
        /// <param name="snapshot">The caller's own bytes after a complete read, even if decoding fails, or null on a file error.</param>
        /// <param name="error">The original failure, or null on success.</param>
        /// <returns>True if the file was read and decoded, including a valid null result.</returns>
        public static bool TryReadFromJsonFile<T>(
            string path,
            out T value,
            out byte[] snapshot,
            out Exception error
        )
        {
            if (
                !DurableFile.TryReadAllBytesOwned(path, out byte[] bytes, out Exception readFailure)
            )
            {
                value = default;
                snapshot = null;
                error = readFailure;
                return false;
            }

            try
            {
                string json = DecodeFileText(bytes);
                value = JsonDeserialize<T>(json);
                snapshot = bytes;
                error = null;
                return true;
            }
            catch (Exception failure)
            {
                value = default;
                snapshot = bytes;
                error = failure;
                return false;
            }
        }

        /// <summary>
        /// Attempts to write JSON to a file, returns false on failure.
        /// </summary>
        public static bool TryWriteToJsonFile<T>(T input, string path, bool pretty = true)
        {
            try
            {
                WriteToJsonFile(input, path, pretty);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Deserializes the valid prefix of a UTF-8 buffer without copying it into an exact-sized
        /// array. The caller must keep the buffer alive and exclusively owned until this method
        /// returns.
        /// </summary>
        internal static T JsonDeserializeUtf8Slice<T>(
            byte[] data,
            int length,
            Type type = null,
            JsonSerializerOptions options = null
        )
        {
            return JsonDeserializeUtf8Slice<T>(data, length, type, options, null);
        }

        /// <summary>
        /// Deserializes the valid prefix of a UTF-8 buffer, holding <paramref name="limits"/> when
        /// the caller asked for them.
        /// </summary>
        /// <remarks>
        /// Null limits mean no gate at all rather than the default profile, because the overloads
        /// that predate them must not start paying for a pre-decode walk they never asked for. The
        /// public limit-taking overloads resolve null to <c>WJsonReadLimits.Default</c> first.
        /// </remarks>
        internal static T JsonDeserializeUtf8Slice<T>(
            byte[] data,
            int length,
            Type type,
            JsonSerializerOptions options,
            WJsonReadLimits limits
        )
        {
            if (data == null)
            {
                SerializationFailureException.ThrowNullInput<T>(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize
                );
            }
            ReadOnlySpan<byte> span = SkipByteOrderMark(new ReadOnlySpan<byte>(data, 0, length));
            if (span.IsEmpty)
            {
                SerializationFailureException.ThrowEmptyInput<T>(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize
                );
            }

            try
            {
                Type resolvedType = type ?? typeof(T);
                JsonSerializerOptions resolvedOptions = options
                    ?? SerializerEncoding.NormalJsonOptions;
                if (limits != null)
                {
                    WJsonReadBudget.Enforce(span, length, resolvedType, limits, resolvedOptions);
                }

                if (WJsonCodecs.TryRead(span, resolvedType, resolvedOptions, out T generated))
                {
                    return generated;
                }

                return (T)
                    JsonSerializer.Deserialize(
                        span,
                        resolvedType,
                        SerializerEncoding.ForSystemTextJson(resolvedOptions, resolvedType)
                    );
            }
            catch (SerializationFailureException)
            {
                throw;
            }
            catch (Exception e)
            {
                SerializationFailureException.ThrowCorrupt<T>(
                    SerializationFormat.Json,
                    SerializationOperation.Deserialize,
                    length,
                    SerializationStage.Decode,
                    e,
                    "System.Text.Json rejected the payload."
                );
                return default;
            }
        }

        /// <summary>
        /// Reads one UTF-8 JSON document from <paramref name="input"/> without materializing an
        /// exact-sized copy of the pooled stream before decoding it.
        /// </summary>
        internal static async Task<T> ReadJsonStreamAsync<T>(
            Stream input,
            System.Threading.CancellationToken cancellationToken
        )
        {
            using Utils.PooledResource<PooledBufferStream> lease = PooledBufferStream.Rent(
                out PooledBufferStream stream
            );
            using (
                PooledArray<byte> bufferLease = SystemArrayPool<byte>.Get(8192, out byte[] buffer)
            )
            {
                int read;
                while (
                    0
                    < (
                        read = await input.ReadAsync(
                            buffer,
                            0,
                            bufferLease.length,
                            cancellationToken
                        )
                    )
                )
                {
                    stream.Write(buffer, 0, read);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            ArraySegment<byte> seg = stream.GetWrittenSegment();
            return JsonDeserializeUtf8Slice<T>(seg.Array, seg.Count);
        }

        internal static Utils.PooledResource<Utf8JsonWriter> RentJsonWriter(
            bool indented,
            JavaScriptEncoder encoder,
            out Utf8JsonWriter writer,
            int maxDepth = 0
        )
        {
            if (!indented && encoder == null && maxDepth == 0)
            {
                return JsonWriterPool.Get(out writer);
            }

            (bool Indented, JavaScriptEncoder Encoder, int MaxDepth) shape = (
                indented,
                encoder,
                maxDepth
            );
            if (
                !CustomJsonWriterPools.TryGetValue(
                    shape,
                    out Utils.WallstopGenericPool<Utf8JsonWriter> pool
                )
            )
            {
                lock (CustomJsonWriterPools)
                {
                    if (!CustomJsonWriterPools.TryGetValue(shape, out pool))
                    {
                        if (CustomJsonWriterPools.Count < MaxCustomJsonWriterOptionShapes)
                        {
                            pool = CreateJsonWriterPool(indented, encoder, maxDepth);
                            CustomJsonWriterPools.TryAdd(shape, pool);
                        }
                    }
                }
            }

            if (pool != null)
            {
                return pool.Get(out writer);
            }

            writer = CreateJsonWriter(indented, encoder, maxDepth);
            return new Utils.PooledResource<Utf8JsonWriter>(writer, DisposeJsonWriterLease);
        }

#if !WALLSTOP_PROTO_ONLY
        private static bool IsLegacyProtobufFailure(Exception exception)
        {
            return exception
                is ProtoException
                    or InvalidOperationException
                    or NotSupportedException;
        }

        private static int SerializeLegacyProtobuf<T>(
            T input,
            ref byte[] buffer,
            bool forceRuntimeType
        )
        {
            try
            {
                Type declared = typeof(T);

                // Bypass protobuf-net collection detection that ignores IgnoreListHandling.
                if (CollectionShape<T>.IsSerializableCollection)
                {
                    return SerializeCollectionWithWrapper(input, ref buffer);
                }

                bool useRuntime = ShouldUseRuntimeTypeForProtobuf(
                    declared,
                    input,
                    forceRuntimeType
                );
                if (
                    CollectionShape<T>.IsSpecialCollection
                    || (
                        useRuntime
                        && input != null
                        && IsSpecialCollectionType(input.GetType())
                        // Preserve the backed sparse arrays and individually encoded byte values.
                        && input is not SparseSet
                        && input is not IReadOnlyList<byte>
                    )
                )
                {
                    byte[] result = SerializeSpecialCollection(input);
                    int length = result.Length;
                    if (buffer == null || buffer.Length < length)
                    {
                        buffer = result;
                    }
                    else
                    {
                        Array.Copy(result, buffer, length);
                    }
                    return length;
                }

                using Utils.PooledResource<PooledBufferStream> lease = PooledBufferStream.Rent(
                    out PooledBufferStream stream
                );
                if (useRuntime)
                {
                    ProtoBuf.Serializer.NonGeneric.Serialize(stream, input);
                }
                else
                {
                    ProtoBuf.Serializer.Serialize(stream, input);
                }
                return stream.ToArrayExact(ref buffer);
            }
            catch (Exception exception) when (IsLegacyProtobufFailure(exception))
            {
                ThrowSerializeFailure<T>(SerializationFormat.Protobuf, exception);
                return 0;
            }
        }
#endif

        private static void ThrowSerializeFailure<T>(
            SerializationType serializationType,
            Exception exception
        )
        {
            SerializationFormat format = serializationType switch
            {
                SerializationType.Protobuf => SerializationFormat.Protobuf,
                SerializationType.Json => SerializationFormat.Json,
                _ => SerializationFormat.Binary,
            };
            ThrowSerializeFailure<T>(format, exception);
        }

        private static void ThrowSerializeFailure<T>(
            SerializationFormat format,
            Exception exception
        )
        {
            SerializationFailureException.ThrowCorrupt<T>(
                format,
                SerializationOperation.Serialize,
                -1,
                SerializationStage.Encode,
                exception
            );
        }

        private static string DecodeFileText(ReadOnlySpan<byte> data)
        {
            foreach (Encoding encoding in MarkedFileEncodings)
            {
                ReadOnlySpan<byte> mark = encoding.Preamble;
                if (data.StartsWith(mark))
                {
                    return encoding.GetString(data.Slice(mark.Length));
                }
            }

            return SerializerEncoding.StrictUtf8.GetString(SkipByteOrderMark(data));
        }

        /// <summary>
        /// Skips the byte order mark that some editors write at the start of a UTF-8 file.
        /// </summary>
        private static ReadOnlySpan<byte> SkipByteOrderMark(ReadOnlySpan<byte> utf8)
        {
            return 3 <= utf8.Length && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF
                ? utf8.Slice(3)
                : utf8;
        }

#if WALLSTOP_PROTO || WALLSTOP_PROTO_ONLY
        private static bool TrySerializeGenerated<T>(
            T input,
            bool forceRuntimeType,
            out byte[] bytes
        )
        {
            try
            {
                if (WallstopProto.WProtoFacade.TrySerialize(input, out byte[] generated))
                {
                    bytes = generated;
                    return true;
                }
                if (
                    ShouldUseRuntimeTypeForProtobuf(typeof(T), input, forceRuntimeType)
                    && WallstopProto.WProtoFormatterProvider.TryGetRuntimeCodec(
                        input,
                        out WallstopProto.IWProtoRuntimeCodec writer
                    )
                    && writer.TrySerialize(input, out byte[] runtimeBytes)
                )
                {
                    bytes = runtimeBytes;
                    return true;
                }
                bytes = null;
                return false;
            }
            catch (Exception exception) when (exception is not SerializationFailureException)
            {
                ThrowSerializeFailure<T>(SerializationFormat.Protobuf, exception);
                bytes = null;
                return false;
            }
        }

        private static WallstopProto.WProtoWriteResult SerializeGenerated<T>(
            T input,
            ref byte[] buffer,
            bool forceRuntimeType
        )
        {
            try
            {
                WallstopProto.WProtoWriteResult generated = WallstopProto.WProtoFacade.Serialize(
                    input,
                    ref buffer
                );
                if (generated.Served)
                {
                    return generated;
                }
                if (
                    ShouldUseRuntimeTypeForProtobuf(typeof(T), input, forceRuntimeType)
                    && WallstopProto.WProtoFormatterProvider.TryGetRuntimeCodec(
                        input,
                        out WallstopProto.IWProtoRuntimeCodec writer
                    )
                )
                {
                    return writer.Serialize(input, ref buffer);
                }
                return generated;
            }
            catch (Exception exception) when (exception is not SerializationFailureException)
            {
                ThrowSerializeFailure<T>(SerializationFormat.Protobuf, exception);
                return default;
            }
        }
#endif

        // Require an explicit root when the declared contract and its includes cannot identify one unambiguously.
#if WALLSTOP_PROTO || WALLSTOP_PROTO_ONLY
        /// <summary>
        /// Asks WallstopProto for <paramref name="data"/>, reporting a refusal as this package's own
        /// corrupt-data failure rather than as the facade's.
        /// </summary>
        /// <typeparam name="T">The declared type.</typeparam>
        /// <param name="data">The payload.</param>
        /// <param name="concrete">The type the caller named, or <typeparamref name="T"/>.</param>
        /// <param name="value">Receives the value when WallstopProto served the request.</param>
        /// <returns><c>true</c> when WallstopProto served it; <c>false</c> when it is not its type.</returns>
        /// <remarks>
        /// <para>
        /// The facade throws <see cref="InvalidOperationException"/> for a payload its formatter
        /// refused, deliberately: "no formatter for this type" and "this type's formatter rejected
        /// these bytes" are different answers, and passing the second on to protobuf-net would give a
        /// rejected payload a second, differently-implemented decode.
        /// </para>
        /// <para>
        /// This is the boundary where that becomes the wrong exception. <see cref="TryProtoDeserialize
        /// {T}(byte[], out T)"/> promises <c>false</c> for a corrupt payload and catches only
        /// <see cref="SerializationFailureException"/>s, so an <see cref="InvalidOperationException"/>
        /// escaping here turns a Try API into a throwing one -- and a caller handling the documented
        /// exceptions would miss the failure entirely.
        /// </para>
        /// </remarks>
        private static bool TryWallstopProtoDeserialize<T>(byte[] data, Type concrete, out T value)
        {
            try
            {
                return WallstopProto.WProtoFacade.TryDeserializeAs(data, concrete, out value);
            }
            catch (InvalidOperationException e)
            {
                SerializationFailureException.ThrowCorrupt<T>(
                    SerializationFormat.Protobuf,
                    SerializationOperation.Deserialize,
                    data.Length,
                    SerializationStage.Decode,
                    e,
                    "WallstopProto rejected the payload."
                );
                value = default;
                return false;
            }
        }
#endif

#if !WALLSTOP_PROTO_ONLY
        private static Type ResolveProtobufRootType(Type declared)
        {
            if (declared == null)
            {
                return null;
            }

            if (!declared.IsInterface && !declared.IsAbstract && declared != typeof(object))
            {
                return declared;
            }

            if (ExplicitProtobufRootCache.TryGetValue(declared, out Type explicitRoot))
            {
                return explicitRoot;
            }

            // Root inference is deterministic; publish one winning result for concurrent callers.
            Type resolved = ProtobufRootCache.GetOrAdd(declared, static declaredType =>
                ComputeProtobufRootType(declaredType)
            );
            return resolved == NoRootMarker ? null : resolved;
        }

        private static Type ComputeProtobufRootType(Type declared)
        {
            // An abstract contract without includes cannot construct a root; require registration.
            if (
                declared.IsAbstract
                && ReflectionHelpers.HasAttributeSafe<ProtoContractAttribute>(declared)
                && ReflectionHelpers.HasAttributeSafe<ProtoIncludeAttribute>(declared)
            )
            {
                return declared;
            }

            // Keep inference within the declaring assembly to avoid load-order-dependent root selection.
            if (declared.IsInterface && declared != typeof(object))
            {
                try
                {
                    Type[] types = ReflectionHelpers.GetTypesFromAssembly(declared.Assembly);
                    using PooledResource<List<Type>> candidatesLease = Buffers<Type>.List.Get(
                        out List<Type> candidates
                    );
                    foreach (Type t in types)
                    {
                        if (
                            t.IsClass
                            && t.IsAbstract
                            && declared.IsAssignableFrom(t)
                            && ReflectionHelpers.HasAttributeSafe<ProtoContractAttribute>(t)
                            && ReflectionHelpers.HasAttributeSafe<ProtoIncludeAttribute>(t)
                        )
                        {
                            candidates.Add(t);
                        }
                    }

                    switch (candidates.Count)
                    {
                        case 1:
                        {
                            return candidates[0];
                        }
                        case > 1:
                        {
                            using PooledResource<List<Type>> includeCandidatesLease =
                                Buffers<Type>.List.Get(out List<Type> includeCandidates);
                            foreach (Type t in candidates)
                            {
                                if (ReflectionHelpers.HasAttributeSafe<ProtoIncludeAttribute>(t))
                                {
                                    includeCandidates.Add(t);
                                }
                            }

                            if (includeCandidates.Count == 1)
                            {
                                return includeCandidates[0];
                            }

                            break;
                        }
                    }
                }
                catch { }
            }

            return NoRootMarker;
        }
#endif

        private static void WriteJsonToStream<T>(
            T input,
            JsonSerializerOptions options,
            Stream stream
        )
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            using (JsonWriterPool.Get(out Utf8JsonWriter writer))
            {
                writer.Reset(stream);
                Type parameterType = typeof(T);
                (Type, SerializationFormat) root = (parameterType, SerializationFormat.Json);
                if (
                    parameterType.IsAbstract
                    || parameterType.IsInterface
                    || parameterType == typeof(object)
                )
                {
                    object data = input;
                    if (data == null)
                    {
                        writer.WriteStartObject();
                        writer.WriteEndObject();
                        writer.Flush();
                        return;
                    }

                    // Defer runtime type selection so a registered base-type converter can claim the value.
                    WriteValueAotSafe(writer, data, null, options, root);
                }
                else
                {
                    WriteValueAotSafe(writer, input, parameterType, options, root);
                }
                writer.Flush();
            }
        }

        // On AOT, write readable members directly when System.Text.Json cannot JIT a parameterized-constructor converter.
        private static bool RequiresReflectionLightObjectWriter(
            Type type,
            JsonSerializerOptions options
        )
        {
#if SERIALIZER_SUPPORTS_JIT

            return false;
#else
            // Without reflection the root needs its own contract, even if all children have one.
            if (type == null || !JsonSerializer.IsReflectionEnabledByDefault)
            {
                return false;
            }

            if (
                type.IsPrimitive
                || type.IsEnum
                || type == typeof(string)
                || type == typeof(decimal)
                || type == typeof(Guid)
                || type == typeof(DateTime)
                || type == typeof(DateTimeOffset)
                || type == typeof(TimeSpan)
            )
            {
                return false;
            }

            // Value types have an implicit runtime constructor and do not need the failing reference-type converter.
            if (!type.IsClass)
            {
                return false;
            }

            if (typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
            {
                return false;
            }

            // A custom contract can rename, exclude or reject the root as well as its children.
            if (options != null && !WJsonCodecs.UsesDefaultMetadata(options.TypeInfoResolver))
            {
                return false;
            }

            return !HasExplicitJsonConverter(type, options)
                && type.GetConstructor(Type.EmptyTypes) == null
                && GetReflectionLightContract(type, options).Members != null;
#endif
        }

        private static ReflectionLightContract GetReflectionLightContract(
            Type type,
            JsonSerializerOptions options
        )
        {
            return options.IncludeFields
                ? FieldContracts.GetValue(type, static key => new ReflectionLightContract(
                    key,
                    includeFields: true
                ))
                : PropertyContracts.GetValue(type, static key => new ReflectionLightContract(
                    key,
                    includeFields: false
                ));
        }

        private static bool HasExplicitJsonConverter(Type type, JsonSerializerOptions options)
        {
            // Explicit converters own the output contract and bypass metadata serialization.
            if (type.IsDefined(typeof(JsonConverterAttribute), inherit: false))
            {
                return true;
            }

            if (options != null)
            {
                IList<JsonConverter> converters = options.Converters;
                for (int i = 0; i < converters.Count; ++i)
                {
                    JsonConverter converter = converters[i];
                    if (converter != null && converter.CanConvert(type))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool CanWriteNullDirectly(Type type, JsonSerializerOptions options)
        {
            if (!JsonSerializer.IsReflectionEnabledByDefault)
            {
                return WJsonCodecs.TryGetCodec(type, options, out _);
            }

            // Keep the AOT shortcut without probing a caller's CanConvert outside its metadata cache.
            return WJsonCodecs.UsesDefaultMetadata(options.TypeInfoResolver)
                && (type == null || !type.IsDefined(typeof(JsonConverterAttribute), inherit: false))
                && !WJsonConverterRegistry.TryGet(type, out _)
                && (
                    ReferenceEquals(options, SerializerEncoding.NormalJsonOptions)
                    || ReferenceEquals(options, SerializerEncoding.PrettyJsonOptions)
                    || ReferenceEquals(options, SerializerEncoding.FastJsonOptions)
                    || WJsonCodecs.UsesKnownConverters(options)
                );
        }

        private static void WriteValueAotSafe(
            Utf8JsonWriter writer,
            object value,
            Type type,
            JsonSerializerOptions options,
            (Type DeclaredType, SerializationFormat Format) root,
            HashSet<object> visited = null,
            Type resolvedType = null
        )
        {
            if (value == null)
            {
                if (CanWriteNullDirectly(type, options))
                {
                    writer.WriteNullValue();
                }
                else
                {
                    // A converter can handle null and a closed resolver can reject the declared type.
                    Type declared = type ?? typeof(object);
                    JsonSerializer.Serialize(
                        writer,
                        value,
                        declared,
                        SerializerEncoding.ForSystemTextJson(options, declared)
                    );
                }
                return;
            }

            Type effectiveType = resolvedType ?? EffectiveWriteType(value, type, options);

            if (!RequiresReflectionLightObjectWriter(effectiveType, options))
            {
                JsonSerializer.Serialize(
                    writer,
                    value,
                    effectiveType,
                    SerializerEncoding.ForSystemTextJson(options, effectiveType)
                );
                return;
            }

            WriteObjectPropertiesReflectionLight(
                writer,
                value,
                effectiveType,
                options,
                root,
                visited
            );
        }

        private static void WriteObjectPropertiesReflectionLight(
            Utf8JsonWriter writer,
            object value,
            Type type,
            JsonSerializerOptions options,
            (Type DeclaredType, SerializationFormat Format) root,
            HashSet<object> visited
        )
        {
            // Mirror IgnoreCycles by emitting null on reentry instead of overflowing the stack.
            bool tracksCycles =
                options != null && options.ReferenceHandler == ReferenceHandler.IgnoreCycles;
            if (tracksCycles)
            {
                visited ??= new HashSet<object>(ReferenceIdentityComparer<object>.Instance);
                if (!visited.Add(value))
                {
                    writer.WriteNullValue();
                    return;
                }
            }

            try
            {
                int maxDepth = WJsonCodecContext.EffectiveMaxDepth(options);
                if (maxDepth <= writer.CurrentDepth)
                {
                    throw new JsonException(
                        $"The JSON object exceeds the maximum depth of {maxDepth}."
                    );
                }

                writer.WriteStartObject();

                HashSet<string> mappedNames =
                    options.PropertyNamingPolicy == null
                        ? null
                        : new HashSet<string>(
                            options.PropertyNameCaseInsensitive
                                ? StringComparer.OrdinalIgnoreCase
                                : StringComparer.Ordinal
                        );
                ReflectionLightContract contract = GetReflectionLightContract(type, options);
                // Validate omitted names without reading the values. Only ignored names may collide.
                if (mappedNames != null && contract.NamesOnly != null)
                {
                    foreach ((MemberInfo member, bool ignored) in contract.NamesOnly)
                    {
                        GetReflectionLightMemberName(member, options, ignored ? null : mappedNames);
                    }
                }

                foreach (MemberInfo member in contract.Members)
                {
                    WriteReflectionLightMember(
                        writer,
                        value,
                        member,
                        options,
                        root,
                        visited,
                        mappedNames
                    );
                }

                writer.WriteEndObject();
            }
            finally
            {
                if (tracksCycles)
                {
                    visited.Remove(value);
                }
            }
        }

        private static void WriteReflectionLightMember(
            Utf8JsonWriter writer,
            object value,
            MemberInfo member,
            JsonSerializerOptions options,
            (Type DeclaredType, SerializationFormat Format) root,
            HashSet<object> visited,
            HashSet<string> mappedNames
        )
        {
            bool ignoreReadOnly;
            Type memberType;
            if (member is PropertyInfo property)
            {
                MethodInfo setter = property.SetMethod;
                ignoreReadOnly =
                    options.IgnoreReadOnlyProperties
                    && (
                        setter == null
                        || (
                            !setter.IsPublic
                            && !property.IsDefined(typeof(JsonIncludeAttribute), inherit: false)
                        )
                    );
                memberType = property.PropertyType;
            }
            else
            {
                FieldInfo field = (FieldInfo)member;
                ignoreReadOnly = options.IgnoreReadOnlyFields && field.IsInitOnly;
                memberType = field.FieldType;
            }

            string name = GetReflectionLightMemberName(member, options, mappedNames);

            JsonIgnoreAttribute ignore = member.GetCustomAttribute<JsonIgnoreAttribute>(
                inherit: false
            );
            // Explicit conditions and collection converters override the read-only setting.
            if (
                ignoreReadOnly
                && ignore == null
                && !IsReflectionLightCollection(member, memberType, options)
            )
            {
                return;
            }

            if (
                ignore?.Condition == JsonIgnoreCondition.WhenWritingNull
                && memberType.IsValueType
                && !IsNullableValueType(memberType)
            )
            {
                throw new InvalidOperationException($"JSON member {member.Name} cannot be null.");
            }

            object memberValue = ReadReflectionLightMember(member, value, root);
            if (ShouldSkipReflectionLightMember(memberValue, memberType, ignore, options))
            {
                return;
            }

            writer.WritePropertyName(name);
            // A byte array held as IReadOnlyList<byte> must remain an array, even on AOT.
            if (
                memberType.IsInterface
                && typeof(System.Collections.IEnumerable).IsAssignableFrom(memberType)
            )
            {
                JsonSerializer.Serialize(
                    writer,
                    memberValue,
                    memberType,
                    SerializerEncoding.ForSystemTextJson(options, memberType)
                );
                return;
            }

            WriteValueAotSafe(writer, memberValue, memberType, options, root, visited);
        }

        private static bool IsReflectionLightCollection(
            MemberInfo member,
            Type type,
            JsonSerializerOptions options
        )
        {
            // Strings, base64 byte arrays and JSON nodes have their own value converters.
            return type != typeof(string)
                && type != typeof(byte[])
                && !typeof(JsonNode).IsAssignableFrom(type)
                && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)
                && !member.IsDefined(typeof(JsonConverterAttribute), inherit: false)
                && !HasExplicitJsonConverter(type, options);
        }

        private static string GetReflectionLightMemberName(
            MemberInfo member,
            JsonSerializerOptions options,
            HashSet<string> mappedNames
        )
        {
            JsonPropertyNameAttribute explicitName =
                member.GetCustomAttribute<JsonPropertyNameAttribute>(inherit: false);
            JsonNamingPolicy policy = options.PropertyNamingPolicy;
            string name =
                explicitName != null ? explicitName.Name
                : policy == null ? member.Name
                : policy.ConvertName(member.Name);
            if (name == null)
            {
                throw new InvalidOperationException(
                    $"The JSON name for {member.Name} cannot be null."
                );
            }
            if (mappedNames != null && !mappedNames.Add(name))
            {
                throw new InvalidOperationException($"Duplicate JSON property name '{name}'.");
            }

            return name;
        }

        private static object ReadReflectionLightMember(
            MemberInfo member,
            object value,
            (Type DeclaredType, SerializationFormat Format) root
        )
        {
            try
            {
                return member is PropertyInfo property
                    ? property.GetValue(value)
                    : ((FieldInfo)member).GetValue(value);
            }
            catch (Exception error)
            {
                // Only unwrap the invocation performed here. A getter may carry its own exception chain.
                Exception cause = error is TargetInvocationException { InnerException: { } inner }
                    ? inner
                    : error;
                if (cause is SerializationFailureException)
                {
                    ExceptionDispatchInfo.Capture(cause).Throw();
                }

                throw new SerializationCorruptDataException(
                    root.Format,
                    SerializationOperation.Serialize,
                    root.DeclaredType,
                    SerializationFailureException.DescribeBytes(-1),
                    SerializationStage.Encode,
                    $"Could not read JSON member {member.Name}.",
                    cause
                );
            }
        }

        private static bool ShouldSkipReflectionLightMember(
            object memberValue,
            Type memberType,
            JsonIgnoreAttribute ignore,
            JsonSerializerOptions options
        )
        {
#if !UNITY_6000_5_OR_NEWER
            // WhenWriting suppresses a member only as an attribute, after evaluating its getter.
            if (ignore?.Condition == JsonIgnoreCondition.WhenWriting)
            {
                return true;
            }
#endif
            if (ignore == null && memberValue == null && WJsonCodecs.IgnoresNulls(options))
            {
                return true;
            }

            switch (ignore?.Condition ?? options.DefaultIgnoreCondition)
            {
                case JsonIgnoreCondition.WhenWritingNull:
                    return memberValue == null;
                case JsonIgnoreCondition.WhenWritingDefault:
                    return IsDefaultValue(memberValue, memberType);
                default:
                    return false;
            }
        }

        private static bool IsDefaultValue(object memberValue, Type memberType)
        {
            if (memberValue == null)
            {
                return true;
            }

            if (memberType != null && memberType.IsValueType && !IsNullableValueType(memberType))
            {
                object defaultInstance;
                try
                {
                    defaultInstance = Activator.CreateInstance(memberType);
                }
                catch
                {
                    return false;
                }

                return memberValue.Equals(defaultInstance);
            }

            return false;
        }

        private static bool IsNullableValueType(Type type)
        {
            return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>);
        }

        /// <summary>
        /// Chooses the type a value is written as when its declaration is <see cref="object"/>, an
        /// interface, or abstract.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Substituting the runtime type is what makes a polymorphic member serialize as what it
        /// actually holds, but the runtime type can be one no converter claims. Every
        /// <see cref="Type"/> obtained from <c>typeof</c> is the internal <c>System.RuntimeType</c>,
        /// which System.Text.Json refuses outright -- so a <see cref="Type"/> at the root of a graph,
        /// or behind an <see cref="object"/> member, failed even though this package registers a
        /// converter for <see cref="Type"/>. A registered converter that claims a base type is a
        /// statement that the base is the wire shape, so the nearest such base wins.
        /// </para>
        /// <para>
        /// The rule is deliberately not narrowed to non-public runtime types. That was tried, to
        /// avoid the search below, and it made this summary false: <c>TypeDelegator</c> is a
        /// <b>public</b> subclass of <see cref="Type"/>, so it would have skipped the walk and
        /// reached the reflection-light writer, which throws <see cref="NullReferenceException"/>
        /// walking it. The cost is answered by the cache instead, because
        /// <c>WriteValueAotSafe</c> calls this once per property and per field.
        /// </para>
        /// </remarks>
        private static Type ResolveRuntimeWriteType(Type runtimeType, JsonSerializerOptions options)
        {
            IList<JsonConverter> converters = options?.Converters;
            int converterCount = converters?.Count ?? 0;
            if (converterCount == 0)
            {
                return runtimeType;
            }

            if (!options.IsReadOnly)
            {
                return ComputeRuntimeWriteType(runtimeType, converters);
            }

            ConcurrentDictionary<Type, Type> resolved = RuntimeWriteTypeCache.GetValue(
                options,
                static _ => new ConcurrentDictionary<Type, Type>()
            );

            return resolved.GetOrAdd(
                runtimeType,
                static (type, converterList) => ComputeRuntimeWriteType(type, converterList),
                converters
            );
        }

        private static Type ComputeRuntimeWriteType(
            Type runtimeType,
            IList<JsonConverter> converters
        )
        {
            int converterCount = converters.Count;
            for (Type candidate = runtimeType; candidate != null; candidate = candidate.BaseType)
            {
                for (int index = 0; index < converterCount; ++index)
                {
                    if (converters[index].CanConvert(candidate))
                    {
                        return candidate;
                    }
                }
            }

            return runtimeType;
        }

        private static Type EffectiveWriteType(
            object value,
            Type type,
            JsonSerializerOptions options
        )
        {
            return type == null || type == typeof(object) || type.IsAbstract || type.IsInterface
                ? ResolveRuntimeWriteType(value.GetType(), options)
                : type;
        }

        private static bool TryStringifyGenerated(
            object value,
            Type type,
            JsonSerializerOptions options,
            out string json
        )
        {
            if (
                !WJsonCodecs.TryGetCodec(type, options, out WJsonCodec codec)
                || !WJsonCodecs.UsesDefaultLayout(options)
            )
            {
                json = null;
                return false;
            }

            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            int maxDepth = WJsonCodecContext.EffectiveMaxDepth(options);
            using Utils.PooledResource<Utf8JsonWriter> writerLease = RentJsonWriter(
                options.WriteIndented,
                options.Encoder,
                out Utf8JsonWriter writer,
                maxDepth
            );
            writer.Reset(bufferWriter);
            if (!WJsonCodecs.TryWrite(writer, value, codec, options))
            {
                json = null;
                return false;
            }

            json = SerializerEncoding.Encoding.GetString(bufferWriter.WrittenSpan);
            return true;
        }

        private static string SerializeValueAotSafe(
            object value,
            Type type,
            JsonSerializerOptions options
        )
        {
            if (value == null)
            {
                return WJsonCodecs.TryGetCodec(type, options, out _)
                    ? "null"
                    : JsonSerializer.Serialize(
                        value,
                        type ?? typeof(object),
                        SerializerEncoding.ForSystemTextJson(options, type ?? typeof(object))
                    );
            }

            Type effectiveType = EffectiveWriteType(value, type, options);
            if (TryStringifyGenerated(value, effectiveType, options, out string generated))
            {
                return generated;
            }

            if (!RequiresReflectionLightObjectWriter(effectiveType, options))
            {
                return JsonSerializer.Serialize(
                    value,
                    effectiveType,
                    SerializerEncoding.ForSystemTextJson(options, effectiveType)
                );
            }

            using Utils.PooledResource<PooledArrayBufferWriter> lease =
                PooledArrayBufferWriter.Rent(out PooledArrayBufferWriter bufferWriter);
            using (
                Utils.PooledResource<Utf8JsonWriter> writerLease = RentJsonWriter(
                    options is { WriteIndented: true },
                    options?.Encoder,
                    out Utf8JsonWriter writer
                )
            )
            {
                writer.Reset(bufferWriter);
                WriteObjectPropertiesReflectionLight(
                    writer,
                    value,
                    effectiveType,
                    options,
                    (type, SerializationFormat.Json),
                    visited: null
                );
                writer.Flush();
            }

            // Decode the contiguous writer buffer directly; its own UTF-8 output needs no duplicate payload array.
            return SerializerEncoding.Encoding.GetString(bufferWriter.WrittenSpan);
        }

        private static void WriteJsonToBuffer<T>(
            T input,
            JsonSerializerOptions options,
            PooledArrayBufferWriter buffer,
            SerializationFormat format = SerializationFormat.Json
        )
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            try
            {
                using (JsonWriterPool.Get(out Utf8JsonWriter writer))
                {
                    writer.Reset(buffer);
                    object data = input;
                    Type parameterType = typeof(T);
                    if (
                        data == null
                        && (
                            parameterType.IsAbstract
                            || parameterType.IsInterface
                            || parameterType == typeof(object)
                        )
                    )
                    {
                        writer.WriteStartObject();
                        writer.WriteEndObject();
                        writer.Flush();
                        return;
                    }

                    Type resolvedType = null;
                    if (data != null && 0 < WJsonCodecRegistry.Count)
                    {
                        resolvedType = EffectiveWriteType(data, parameterType, options);
                        if (
                            WJsonCodecs.TryGetCodec(resolvedType, options, out WJsonCodec codec)
                            && WJsonCodecs.TryWrite(writer, data, codec, options)
                        )
                        {
                            return;
                        }
                    }

                    // Probing an unrelated codec must not select the caller's base converter twice.
                    WriteValueAotSafe(
                        writer,
                        data,
                        parameterType,
                        options,
                        (parameterType, format),
                        resolvedType: resolvedType
                    );
                    writer.Flush();
                }
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException)
            {
                ThrowSerializeFailure<T>(format, exception);
            }
        }

        private static Utf8JsonWriter CreateJsonWriter(
            bool indented,
            JavaScriptEncoder encoder,
            int maxDepth
        )
        {
            return new Utf8JsonWriter(
                JsonWriterNullBuffer.Instance,
                new JsonWriterOptions
                {
                    SkipValidation = true,
                    Indented = indented,
                    Encoder = encoder,
                    MaxDepth = maxDepth,
                }
            );
        }

        private static Utils.WallstopGenericPool<Utf8JsonWriter> CreateJsonWriterPool(
            bool indented,
            JavaScriptEncoder encoder,
            int maxDepth = 0
        )
        {
            return new Utils.WallstopGenericPool<Utf8JsonWriter>(
                () => CreateJsonWriter(indented, encoder, maxDepth),
                onRelease: writer =>
                {
                    writer.Reset(JsonWriterNullBuffer.Instance);
                },
                onDisposal: writer => writer.Dispose()
            );
        }

        private static void DisposeJsonWriter(Utf8JsonWriter writer)
        {
            writer.Dispose();
        }

        // Preserve the public throwing contract and original I/O stack while staging non-destructive writes.
        private static void WriteTextDurably(string path, string contents)
        {
            if (!DurableFile.TryWriteAllText(path, contents, out Exception error))
            {
                ExceptionDispatchInfo.Capture(error).Throw();
            }
        }

        private static async Task WriteTextDurablyAsync(
            string path,
            string contents,
            System.Threading.CancellationToken cancellationToken
        )
        {
            Exception error = await DurableFile.WriteAllTextAsync(
                path,
                contents,
                cancellationToken
            );
            if (error != null)
            {
                ExceptionDispatchInfo.Capture(error).Throw();
            }
        }

        private sealed class ReflectionLightContract
        {
            // A null list delegates the whole object to System.Text.Json before any getter runs.
            internal readonly List<MemberInfo> Members;
            internal readonly List<(MemberInfo Member, bool Ignored)> NamesOnly;

            internal ReflectionLightContract(Type type, bool includeFields)
            {
                const BindingFlags DeclaredMembers =
                    BindingFlags.DeclaredOnly
                    | BindingFlags.Instance
                    | BindingFlags.Public
                    | BindingFlags.NonPublic;
                List<MemberInfo> selected = new();
                List<(MemberInfo Member, bool Ignored)> namesOnly = null;
                Dictionary<string, string> visible = new(StringComparer.Ordinal);
                HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
                for (
                    Type current = type;
                    current != null && current != typeof(object);
                    current = current.BaseType
                )
                {
                    // Inspect each declaration so an inaccessible getter cannot hide a usable base member.
                    foreach (PropertyInfo property in current.GetProperties(DeclaredMembers))
                    {
                        if (property.GetIndexParameters().Length != 0)
                        {
                            continue;
                        }

                        MethodInfo getter = property.GetMethod;
                        bool readable =
                            getter != null
                            && (
                                getter.IsPublic
                                || property.IsDefined(typeof(JsonIncludeAttribute), inherit: false)
                            );
                        // A public setter hides the base property even when the getter is private.
                        if (
                            (readable || property.SetMethod?.IsPublic == true)
                            && !TryAdd(property, readable)
                        )
                        {
                            return;
                        }
                    }

                    foreach (FieldInfo field in current.GetFields(DeclaredMembers))
                    {
                        if (
                            !(field.IsPublic && includeFields)
                            && !field.IsDefined(typeof(JsonIncludeAttribute), inherit: false)
                        )
                        {
                            continue;
                        }

                        if (!TryAdd(field, readable: true))
                        {
                            return;
                        }
                    }
                }

                Members = selected;
                NamesOnly = namesOnly;

                bool TryAdd(MemberInfo member, bool readable)
                {
                    if (
                        member.GetCustomAttribute<JsonIgnoreAttribute>(inherit: false)?.Condition
                        == JsonIgnoreCondition.Always
                    )
                    {
                        (namesOnly ??= new()).Add((member, true));
                        // Reading the base property would dispatch to the ignored override.
                        if (
                            member is PropertyInfo property
                            && property.GetMethod?.IsVirtual == true
                            && (property.GetMethod.Attributes & MethodAttributes.NewSlot) == 0
                        )
                        {
                            visible.TryAdd(member.Name, member.Name);
                        }
                        return true;
                    }

                    string name = member
                        .GetCustomAttribute<JsonPropertyNameAttribute>(inherit: false)
                        ?.Name
                        ?? member.Name;
                    if (visible.TryGetValue(member.Name, out string priorName))
                    {
                        // A derived declaration wins unless the two names need constructor binding.
                        return string.Equals(priorName, name, StringComparison.Ordinal);
                    }

                    if (
                        !names.Add(name)
                        || member.IsDefined(typeof(JsonConverterAttribute), inherit: false)
                        || member.IsDefined(typeof(JsonExtensionDataAttribute), inherit: false)
                        || member.IsDefined(typeof(JsonNumberHandlingAttribute), inherit: false)
                    )
                    {
                        return false;
                    }

                    visible.Add(member.Name, name);
                    if (readable)
                    {
                        selected.Add(member);
                    }
                    else
                    {
                        (namesOnly ??= new()).Add((member, false));
                    }
                    return true;
                }
            }
        }

#if !WALLSTOP_PROTO_ONLY
        /// <summary>
        /// The collection-shape answers for one closed <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The declared type being serialized.</typeparam>
        /// <remarks>
        /// Each predicate is a pure function of the type, and the callers ask on the path this file
        /// annotates as the one a caller serializing every frame uses. Reaching <c>typeof(T)</c>
        /// inside a generic method is not free for a reference-type closure -- those share one
        /// canonical instantiation, so the handle is looked up per call, measured at 18ns against
        /// 2ns for this field read on Unity 6000.4 -- so the answers resolve once per closure.
        /// </remarks>
        private static class CollectionShape<T>
        {
            // Wrapper construction depends only on T; cache it instead of repeating generic reflection per call.
            internal static Type WrapperType => LegacyCollectionWrapper<T>.WrapperType;

            internal static Func<object> WrapperFactory =>
                LegacyCollectionWrapper<T>.WrapperFactory;

            internal static readonly bool IsSerializableCollection = IsSerializableCollectionType(
                typeof(T)
            );
            internal static readonly bool IsSpecialCollection = IsSpecialCollectionType(typeof(T));
            internal static readonly bool IsSerializableList = IsSerializableListType(typeof(T));
        }

#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
        private static class LegacySequenceItems<T>
        {
            static LegacySequenceItems()
            {
                // Both wrapper layouts store T[]. protobuf-net handles byte[] as a single blob.
                if (typeof(T).IsValueType && typeof(T) != typeof(byte))
                {
                    ProtoBuf.Meta.RuntimeTypeModel.RegisterRepeatedSerializer(
                        ProtoBuf.Serializers.RepeatedSerializer.CreateVector<T>()
                    );
                }
            }

            internal static void EnsureInitialized() { }
        }
#endif

        private static class LegacyCollectionWrapper<T>
        {
            internal static readonly Type WrapperType = IsSerializableCollectionType(typeof(T))
                ? ResolveCollectionWrapperType(typeof(T))
                : null;

            internal static readonly Func<object> WrapperFactory =
                WrapperType == null
                    ? null
                    : ReflectionHelpers.GetParameterlessConstructor(WrapperType);

            static LegacyCollectionWrapper() { }
        }

        /// <summary>
        /// Cached reflection accessors for protobuf collection wrapper serialization.
        /// Uses ReflectionHelpers for cached delegate generation and nameof() for compile-time safety.
        /// </summary>
        private static class CollectionProtoAccessors
        {
            internal const string ItemsFieldName = SerializableHashSetSerializedPropertyNames.Items;
            internal const string KeysFieldName =
                SerializableDictionarySerializedPropertyNames.Keys;
            internal const string ValuesFieldName =
                SerializableDictionarySerializedPropertyNames.Values;

            internal const string PreserveSerializedEntriesFieldName = nameof(
                SerializableHashSet<int>._preserveSerializedEntries
            );
            internal const string OnBeforeSerializeMethodName = nameof(
                SerializableHashSet<int>.OnBeforeSerialize
            );
            internal const string OnAfterDeserializeMethodName = nameof(
                SerializableHashSet<int>.OnAfterDeserialize
            );

            internal const string WrapperItemsFieldName = nameof(
                SerializableHashSetProtoWrapper<int>.Items
            );
            internal const string WrapperKeysFieldName = nameof(
                SerializableDictionaryProtoWrapper<int, int>.Keys
            );
            internal const string WrapperValuesFieldName = nameof(
                SerializableDictionaryProtoWrapper<int, int>.Values
            );

            private const BindingFlags InstanceFieldFlags =
                BindingFlags.NonPublic
                | BindingFlags.Public
                | BindingFlags.Instance
                | BindingFlags.FlattenHierarchy;
            private const BindingFlags InstanceMethodFlags =
                BindingFlags.Public | BindingFlags.Instance;

            private static readonly ConcurrentDictionary<
                Type,
                (
                    Func<object, object> GetItems,
                    Action<object, object> SetItems,
                    Func<object, object> GetKeys,
                    Action<object, object> SetKeys,
                    Func<object, object> GetValues,
                    Action<object, object> SetValues,
                    Action<object, object> SetPreserve,
                    Action<object> OnBeforeSerialize,
                    Action<object> OnAfterDeserialize
                )
            > TypeAccessors = new();

            // Cache method-group delegates because C# 9 allocates the conversion on every call.
            private static readonly Func<
                Type,
                (
                    Func<object, object> GetItems,
                    Action<object, object> SetItems,
                    Func<object, object> GetKeys,
                    Action<object, object> SetKeys,
                    Func<object, object> GetValues,
                    Action<object, object> SetValues,
                    Action<object, object> SetPreserve,
                    Action<object> OnBeforeSerialize,
                    Action<object> OnAfterDeserialize
                )
            > CreateAccessorsFactory = CreateAccessors;

            /// <summary>
            /// Gets cached accessors for protobuf wrapper types.
            /// </summary>
            private static readonly ConcurrentDictionary<
                Type,
                (
                    Func<object, object> GetItems,
                    Action<object, object> SetItems,
                    Func<object, object> GetKeys,
                    Action<object, object> SetKeys,
                    Func<object, object> GetValues,
                    Action<object, object> SetValues
                )
            > WrapperAccessors = new();

            /// <summary>
            /// Gets or creates cached accessors for the specified collection type.
            /// </summary>
            internal static (
                Func<object, object> GetItems,
                Action<object, object> SetItems,
                Func<object, object> GetKeys,
                Action<object, object> SetKeys,
                Func<object, object> GetValues,
                Action<object, object> SetValues,
                Action<object, object> SetPreserve,
                Action<object> OnBeforeSerialize,
                Action<object> OnAfterDeserialize
            ) GetAccessors(Type collectionType)
            {
                return TypeAccessors.GetOrAdd(collectionType, CreateAccessorsFactory);
            }

            internal static (
                Func<object, object> GetItems,
                Action<object, object> SetItems,
                Func<object, object> GetKeys,
                Action<object, object> SetKeys,
                Func<object, object> GetValues,
                Action<object, object> SetValues
            ) GetWrapperAccessors(Type wrapperType, bool isSet)
            {
                return WrapperAccessors.GetOrAdd(
                    wrapperType,
                    static (type, forSet) => CreateWrapperAccessors(type, forSet),
                    isSet
                );
            }

            private static (
                Func<object, object> GetItems,
                Action<object, object> SetItems,
                Func<object, object> GetKeys,
                Action<object, object> SetKeys,
                Func<object, object> GetValues,
                Action<object, object> SetValues,
                Action<object, object> SetPreserve,
                Action<object> OnBeforeSerialize,
                Action<object> OnAfterDeserialize
            ) CreateAccessors(Type type)
            {
                Type genericDef = type.GetGenericTypeDefinition();
                bool isSet =
                    genericDef == typeof(SerializableHashSet<>)
                    || genericDef == typeof(SerializableSortedSet<>);

                Func<object, object> getItems = null;
                Action<object, object> setItems = null;
                if (isSet)
                {
                    FieldInfo itemsField = type.GetField(ItemsFieldName, InstanceFieldFlags);
                    if (itemsField != null)
                    {
                        getItems = ReflectionHelpers.GetFieldGetter(itemsField);
                        setItems = ReflectionHelpers.GetFieldSetter(itemsField);
                    }
                }

                Func<object, object> getKeys = null;
                Action<object, object> setKeys = null;
                Func<object, object> getValues = null;
                Action<object, object> setValues = null;
                if (!isSet)
                {
                    FieldInfo keysField = type.GetField(KeysFieldName, InstanceFieldFlags);
                    FieldInfo valuesField = type.GetField(ValuesFieldName, InstanceFieldFlags);
                    if (keysField != null)
                    {
                        getKeys = ReflectionHelpers.GetFieldGetter(keysField);
                        setKeys = ReflectionHelpers.GetFieldSetter(keysField);
                    }
                    if (valuesField != null)
                    {
                        getValues = ReflectionHelpers.GetFieldGetter(valuesField);
                        setValues = ReflectionHelpers.GetFieldSetter(valuesField);
                    }
                }

                Action<object, object> setPreserve = null;
                FieldInfo preserveField = type.GetField(
                    PreserveSerializedEntriesFieldName,
                    InstanceFieldFlags
                );
                if (preserveField != null)
                {
                    setPreserve = ReflectionHelpers.GetFieldSetter(preserveField);
                }

                Action<object> onBeforeSerialize = null;
                Action<object> onAfterDeserialize = null;

                MethodInfo beforeMethod = type.GetMethod(
                    OnBeforeSerializeMethodName,
                    InstanceMethodFlags
                );
                if (beforeMethod != null)
                {
                    onBeforeSerialize = obj =>
                        InvokeCollectionWriteMethod(beforeMethod, obj, null, writesPayload: false);
                }

                MethodInfo afterMethod = type.GetMethod(
                    OnAfterDeserializeMethodName,
                    InstanceMethodFlags
                );
                if (afterMethod != null)
                {
                    onAfterDeserialize = obj => afterMethod.Invoke(obj, null);
                }

                return (
                    getItems,
                    setItems,
                    getKeys,
                    setKeys,
                    getValues,
                    setValues,
                    setPreserve,
                    onBeforeSerialize,
                    onAfterDeserialize
                );
            }

            private static (
                Func<object, object> GetItems,
                Action<object, object> SetItems,
                Func<object, object> GetKeys,
                Action<object, object> SetKeys,
                Func<object, object> GetValues,
                Action<object, object> SetValues
            ) CreateWrapperAccessors(Type wrapperType, bool isSet)
            {
                Func<object, object> getItems = null;
                Action<object, object> setItems = null;
                Func<object, object> getKeys = null;
                Action<object, object> setKeys = null;
                Func<object, object> getValues = null;
                Action<object, object> setValues = null;

                if (isSet)
                {
                    FieldInfo itemsField = wrapperType.GetField(WrapperItemsFieldName);
                    if (itemsField != null)
                    {
                        getItems = ReflectionHelpers.GetFieldGetter(itemsField);
                        setItems = ReflectionHelpers.GetFieldSetter(itemsField);
                    }
                }
                else
                {
                    FieldInfo keysField = wrapperType.GetField(WrapperKeysFieldName);
                    FieldInfo valuesField = wrapperType.GetField(WrapperValuesFieldName);
                    if (keysField != null)
                    {
                        getKeys = ReflectionHelpers.GetFieldGetter(keysField);
                        setKeys = ReflectionHelpers.GetFieldSetter(keysField);
                    }
                    if (valuesField != null)
                    {
                        getValues = ReflectionHelpers.GetFieldGetter(valuesField);
                        setValues = ReflectionHelpers.GetFieldSetter(valuesField);
                    }
                }

                return (getItems, setItems, getKeys, setKeys, getValues, setValues);
            }
        }
#endif
    }

    internal sealed class PooledBufferStream : Stream
    {
        private const int DefaultInitialCapacity = 256;

        private static readonly Utils.WallstopGenericPool<PooledBufferStream> Pool = new(
            producer: () => new PooledBufferStream(),
            onRelease: stream => stream.ResetForReuse(),
            onDisposal: stream => stream.Dispose()
        );

        public override bool CanRead => false;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set => Seek(value, SeekOrigin.Begin);
        }

        private byte[] _buffer;
        private int _length;
        private int _position;
        private bool _disposed;

        private PooledBufferStream(int initialCapacity = DefaultInitialCapacity)
        {
            if (initialCapacity < 1)
            {
                initialCapacity = DefaultInitialCapacity;
            }

            _buffer = SystemArrayPool<byte>.RentForPrivateOwner(initialCapacity);
            _length = 0;
            _position = 0;
        }

        public static Utils.PooledResource<PooledBufferStream> Rent(out PooledBufferStream stream)
        {
            return Pool.Get(out stream);
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            int basePos = origin switch
            {
                SeekOrigin.Begin => 0,
                SeekOrigin.Current => _position,
                SeekOrigin.End => _length,
                _ => 0,
            };
            long newPos = basePos + offset;
            if (newPos is < 0 or > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }
            _position = (int)newPos;
            return _position;
        }

        public override void SetLength(long value)
        {
            if (value is < 0 or > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            int newLen = (int)value;
            EnsureCapacity(newLen);
            _length = newLen;
            if (_length < _position)
            {
                _position = _length;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            int endPos = _position + count;
            EnsureCapacity(endPos);
            Array.Copy(buffer, offset, _buffer, _position, count);
            _position = endPos;
            if (_length < endPos)
            {
                _length = endPos;
            }
        }

        public override void WriteByte(byte value)
        {
            int endPos = _position + 1;
            EnsureCapacity(endPos);
            _buffer[_position] = value;
            _position = endPos;
            if (_length < endPos)
            {
                _length = endPos;
            }
        }

        public int ToArrayExact(ref byte[] buffer)
        {
            if (buffer == null || buffer.Length < _length)
            {
                buffer = new byte[_length];
            }

            if (0 < _length)
            {
                Array.Copy(_buffer, buffer, _length);
            }

            return _length;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            int count = buffer.Length;
            int endPos = _position + count;
            EnsureCapacity(endPos);
            buffer.CopyTo(new Span<byte>(_buffer, _position, count));
            _position = endPos;
            if (_length < endPos)
            {
                _length = endPos;
            }
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> source,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            Write(source.Span);
            return new ValueTask();
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (_buffer != null)
                {
                    SystemArrayPool<byte>.ReturnForPrivateOwner(_buffer, clearArray: false);
                    _buffer = Array.Empty<byte>();
                }
                _length = 0;
                _position = 0;
                _disposed = true;
            }
            base.Dispose(disposing);
        }

        internal ArraySegment<byte> GetWrittenSegment()
        {
            return new ArraySegment<byte>(_buffer, 0, _length);
        }

        private void ResetForReuse()
        {
            _length = 0;
            _position = 0;
            _disposed = false;
        }

        private void EnsureCapacity(int required)
        {
            if (required <= _buffer.Length)
            {
                return;
            }

            int newSize = _buffer.Length;
            if (newSize < DefaultInitialCapacity)
            {
                newSize = DefaultInitialCapacity;
            }

            while (newSize < required)
            {
                newSize = newSize < 1024 ? newSize * 2 : newSize + (newSize >> 1);
            }
            byte[] newBuf = SystemArrayPool<byte>.RentForPrivateOwner(newSize);
            if (0 < _length)
            {
                Array.Copy(_buffer, newBuf, _length);
            }
            SystemArrayPool<byte>.ReturnForPrivateOwner(_buffer, clearArray: false);
            _buffer = newBuf;
        }
    }

    internal sealed class PooledArrayBufferWriter : IBufferWriter<byte>, IDisposable
    {
        private const int DefaultInitialCapacity = 256;

        private static readonly Utils.WallstopGenericPool<PooledArrayBufferWriter> Pool = new(
            producer: () => new PooledArrayBufferWriter(),
            onRelease: w =>
            {
                w.Reset();
            },
            onDisposal: w => w.Dispose()
        );

        public int WrittenCount
        {
            get
            {
                ThrowIfDisposed();
                return _written;
            }
        }

        /// <summary>
        /// The bytes written so far, without copying them out. Valid until the lease is returned.
        /// </summary>
        public ReadOnlySpan<byte> WrittenSpan
        {
            get
            {
                ThrowIfDisposed();
                return _buffer.AsSpan(0, _written);
            }
        }
        private byte[] _buffer;
        private int _written;
        private bool _disposed;

        private PooledArrayBufferWriter(int initialCapacity = DefaultInitialCapacity)
        {
            _buffer = SystemArrayPool<byte>.RentForPrivateOwner(initialCapacity);
            _written = 0;
        }

        public static Utils.PooledResource<PooledArrayBufferWriter> Rent(
            out PooledArrayBufferWriter writer
        )
        {
            return Pool.Get(out writer);
        }

        public void Advance(int count)
        {
            ThrowIfDisposed();
            if (count < 0 || _buffer.Length - _written < count)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            _written += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            ThrowIfDisposed();
            EnsureCapacity(sizeHint);
            return _buffer.AsMemory(_written);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            ThrowIfDisposed();
            EnsureCapacity(sizeHint);
            return _buffer.AsSpan(_written);
        }

        /// <summary>Forgets what was written and keeps the rented buffer.</summary>
        public void Clear()
        {
            ThrowIfDisposed();
            _written = 0;
        }

        public void Preallocate(int sizeHint)
        {
            ThrowIfDisposed();
            EnsureCapacity(sizeHint);
        }

        public int ToArrayExact(ref byte[] buffer)
        {
            ThrowIfDisposed();
            if (buffer == null || buffer.Length < _written)
            {
                buffer = new byte[_written];
            }
            if (0 < _written)
            {
                Buffer.BlockCopy(_buffer, 0, buffer, 0, _written);
            }
            return _written;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                if (_buffer != null)
                {
                    SystemArrayPool<byte>.ReturnForPrivateOwner(_buffer, clearArray: false);
                }
                _buffer = Array.Empty<byte>();
                _written = 0;
                _disposed = true;
            }
        }

        private void EnsureCapacity(int sizeHint)
        {
            if (sizeHint < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sizeHint));
            }
            if (sizeHint == 0)
            {
                sizeHint = 1;
            }
            if (int.MaxValue - _written < sizeHint)
            {
                throw new ArgumentOutOfRangeException(nameof(sizeHint));
            }
            int required = _written + sizeHint;
            if (required <= _buffer.Length)
            {
                return;
            }

            int newSize = _buffer.Length;
            while (newSize < required)
            {
                int growth = newSize < 1024 ? newSize : newSize >> 1;
                if (int.MaxValue - newSize < growth)
                {
                    newSize = required;
                    break;
                }
                newSize += growth;
            }

            byte[] newBuf = SystemArrayPool<byte>.RentForPrivateOwner(newSize);
            if (0 < _written)
            {
                Buffer.BlockCopy(_buffer, 0, newBuf, 0, _written);
            }
            SystemArrayPool<byte>.ReturnForPrivateOwner(_buffer, clearArray: false);
            _buffer = newBuf;
        }

        private void Reset()
        {
            // Keep the rented buffer to avoid churn; just reset write cursor.
            if (_buffer == null || _buffer.Length == 0)
            {
                _buffer = SystemArrayPool<byte>.RentForPrivateOwner(DefaultInitialCapacity);
            }
            _written = 0;
            _disposed = false;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(PooledArrayBufferWriter));
            }
        }
    }

    internal sealed class PooledReadOnlyMemoryStream : Stream
    {
        private static readonly Utils.WallstopGenericPool<PooledReadOnlyMemoryStream> Pool = new(
            producer: () => new PooledReadOnlyMemoryStream(),
            onRelease: s =>
            {
                s.ResetForReuse();
            }
        );

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set
            {
                if (value is < 0 or > int.MaxValue)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                _position = (int)value;
            }
        }

        private byte[] _buffer = Array.Empty<byte>();
        private int _position;
        private int _length;

        public static Utils.PooledResource<PooledReadOnlyMemoryStream> Rent(
            out PooledReadOnlyMemoryStream stream
        )
        {
            return Pool.Get(out stream);
        }

        public void SetBuffer(byte[] buffer)
        {
            _buffer = buffer ?? Array.Empty<byte>();
            _position = 0;
            _length = _buffer.Length;
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            int bufferLength = buffer.Length;
            if (bufferLength < (uint)offset || bufferLength - offset < (uint)count)
            {
                throw new ArgumentOutOfRangeException();
            }
            int remaining = _length - _position;
            if (remaining <= 0)
            {
                return 0;
            }
            if (remaining < count)
            {
                count = remaining;
            }

            Array.Copy(_buffer, _position, buffer, offset, count);
            _position += count;
            return count;
        }

        public override int Read(Span<byte> destination)
        {
            int remaining = _length - _position;
            if (remaining <= 0)
            {
                return 0;
            }

            int toCopy = destination.Length;
            if (remaining < toCopy)
            {
                toCopy = remaining;
            }

            new ReadOnlySpan<byte>(_buffer, _position, toCopy).CopyTo(destination);
            _position += toCopy;
            return toCopy;
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> destination,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            // This in-memory stream completes synchronously.
            int read = Read(destination.Span);
            return new ValueTask<int>(read);
        }

        public override int ReadByte()
        {
            if (_length <= _position)
            {
                return -1;
            }

            return _buffer[_position++];
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            int basePos = origin switch
            {
                SeekOrigin.Begin => 0,
                SeekOrigin.Current => _position,
                SeekOrigin.End => _length,
                _ => 0,
            };
            long newPos = basePos + offset;
            if (newPos is < 0 or > int.MaxValue)
            {
                throw new IOException("Attempted to seek outside the stream bounds.");
            }
            _position = (int)newPos;
            return _position;
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override void WriteByte(byte value)
        {
            throw new NotSupportedException();
        }

        private void ResetForReuse()
        {
            SetBuffer(Array.Empty<byte>());
        }
    }
}
