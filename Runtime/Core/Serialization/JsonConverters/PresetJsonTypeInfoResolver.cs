// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Builds preset contracts without reflected constructor converters.</summary>
    internal sealed partial class PresetJsonTypeInfoResolver : IJsonTypeInfoResolver
    {
        internal static readonly PresetJsonTypeInfoResolver Default = new();

        private readonly DefaultJsonTypeInfoResolver _fallback =
            JsonSerializer.IsReflectionEnabledByDefault ? new DefaultJsonTypeInfoResolver() : null;

        private PresetJsonTypeInfoResolver() { }

        /// <summary>Identifies roots for which the preset supplies a complete contract.</summary>
        internal static bool SupportsWithoutReflection(Type type)
        {
            return type == typeof(BoundingBox3D)
                || type == typeof(Circle)
                || type == typeof(Sphere)
                || type == typeof(Line2D)
                || type == typeof(Line3D)
                || type == typeof(Parabola)
                || SupportsSave(type);
        }

        private static JsonTypeInfo<T> SuppliedInfo<T>(JsonSerializerOptions options)
        {
            foreach (JsonConverter converter in options.Converters)
            {
                if (converter.CanConvert(typeof(T)))
                {
                    JsonConverter selected = converter is JsonConverterFactory factory
                        ? factory.CreateConverter(typeof(T), options)
                        : converter;
                    if (
                        selected == null
                        || selected is JsonConverterFactory
                        || !CompatibleConverterTypes(typeof(T), selected.Type)
                    )
                    {
                        throw new InvalidOperationException(
                            $"The JSON converter for {typeof(T).Name} is incompatible."
                        );
                    }

                    return JsonMetadataServices.CreateValueInfo<T>(options, selected);
                }
            }

            return null;
        }

        private static bool CompatibleConverterTypes(Type declared, Type converter)
        {
            // A factory can target a concrete implementation of a declared interface.
            if (declared.IsValueType && converter.IsValueType)
            {
                return declared == converter;
            }

            return Accepts(declared, converter) || Accepts(converter, declared);
        }

        private static bool Accepts(Type target, Type source)
        {
            // A non-null nullable value is boxed as its underlying type.
            if (target.IsInterface)
            {
                source = Nullable.GetUnderlyingType(source) ?? source;
            }

            return target.IsAssignableFrom(source);
        }

        private static BoundingBox3D ReadBox(Vector3 min, Vector3 max)
        {
            // Unity's approximate == would also erase a real box close to the origin.
            return min.Equals(Vector3.zero) && max.Equals(Vector3.zero)
                ? BoundingBox3D.Empty
                : new BoundingBox3D(min, max);
        }

        private static JsonTypeInfo<(float, float)> PairInfo(
            JsonSerializerOptions options,
            Contract<Parabola> owner
        )
        {
            // A caller's resolver may supply a converter for just these tuple properties.
            if (
                options.TypeInfoResolver != null
                && !ReferenceEquals(options.TypeInfoResolver, Default)
                && options.TryGetTypeInfo(typeof((float, float)), out JsonTypeInfo supplied)
            )
            {
                return (JsonTypeInfo<(float, float)>)supplied;
            }

            JsonTypeInfo<(float, float)> custom = SuppliedInfo<(float, float)>(options);
            if (custom != null)
            {
                return custom;
            }

            /* Parabola's two read-only properties expose mutable tuple fields. IL2CPP also
               needs a closed converter for that tuple, even though it is never read back. */
            Contract<(float, float)> pair = new(options);
            if (options.IncludeFields)
            {
                JsonTypeInfo<float> scalar = owner.GeneratedMemberInfo<float>();
                pair.Property(
                    nameof(ValueTuple<float, float>.Item1),
                    static value => value.Item1,
                    scalar
                );
                pair.Property(
                    nameof(ValueTuple<float, float>.Item2),
                    static value => value.Item2,
                    scalar
                );
            }

            return pair.CreateInfo();
        }

        private static JsonTypeInfo<BoundingBox3D> CreateBoundingBox3D(
            JsonSerializerOptions options
        )
        {
            Contract<BoundingBox3D> box = new(options);
            box.Property(nameof(BoundingBox3D.Center), static value => value.Center);
            box.Property(nameof(BoundingBox3D.Size), static value => value.Size);
            box.Property(nameof(BoundingBox3D.Volume), static value => value.Volume);
            box.Property(nameof(BoundingBox3D.IsEmpty), static value => value.IsEmpty);
            box.Field(nameof(BoundingBox3D.min), static value => value.min);
            box.Field(nameof(BoundingBox3D.max), static value => value.max);
            return box.Build<Vector3, Vector3>(
                nameof(BoundingBox3D.min),
                nameof(BoundingBox3D.max),
                ReadBox
            );
        }

        private static JsonTypeInfo<Circle> CreateCircle(JsonSerializerOptions options)
        {
            Contract<Circle> circle = new(options);
            circle.Field(nameof(Circle.center), static value => value.center);
            circle.Field(nameof(Circle.radius), static value => value.radius);
            return circle.Build<Vector2, float>(
                nameof(Circle.center),
                nameof(Circle.radius),
                static (center, radius) => new Circle(center, radius)
            );
        }

        private static JsonTypeInfo<Sphere> CreateSphere(JsonSerializerOptions options)
        {
            Contract<Sphere> sphere = new(options);
            sphere.Field(nameof(Sphere.center), static value => value.center);
            sphere.Field(nameof(Sphere.radius), static value => value.radius);
            return sphere.Build<Vector3, float>(
                nameof(Sphere.center),
                nameof(Sphere.radius),
                static (center, radius) => new Sphere(center, radius)
            );
        }

        private static JsonTypeInfo<Line2D> CreateLine2D(JsonSerializerOptions options)
        {
            Contract<Line2D> line = new(options);
            line.Property(nameof(Line2D.Length), static value => value.Length);
            line.Property(nameof(Line2D.LengthSquared), static value => value.LengthSquared);
            line.Property(nameof(Line2D.Direction), static value => value.Direction);
            line.Property(nameof(Line2D.NormalizedDirection), static value =>
                value.NormalizedDirection
            );
            line.Field(nameof(Line2D.from), static value => value.from);
            line.Field(nameof(Line2D.to), static value => value.to);
            return line.Build<Vector2, Vector2>(
                nameof(Line2D.from),
                nameof(Line2D.to),
                static (from, to) => new Line2D(from, to)
            );
        }

        private static JsonTypeInfo<Line3D> CreateLine3D(JsonSerializerOptions options)
        {
            Contract<Line3D> line = new(options);
            line.Property(nameof(Line3D.Length), static value => value.Length);
            line.Property(nameof(Line3D.LengthSquared), static value => value.LengthSquared);
            line.Property(nameof(Line3D.Direction), static value => value.Direction);
            line.Property(nameof(Line3D.NormalizedDirection), static value =>
                value.NormalizedDirection
            );
            line.Field(nameof(Line3D.from), static value => value.from);
            line.Field(nameof(Line3D.to), static value => value.to);
            return line.Build<Vector3, Vector3>(
                nameof(Line3D.from),
                nameof(Line3D.to),
                static (from, to) => new Line3D(from, to)
            );
        }

        private static JsonTypeInfo<Parabola> CreateParabola(JsonSerializerOptions options)
        {
            Contract<Parabola> parabola = new(options);
            JsonTypeInfo<(float, float)> pair = PairInfo(options, parabola);
            parabola.Property(nameof(Parabola.VertexX), static value => value.VertexX);
            parabola.Property(nameof(Parabola.Vertex), static value => value.Vertex, pair);
            parabola.Property(nameof(Parabola.XRange), static value => value.XRange, pair);
            parabola.Field(nameof(Parabola.Length), static value => value.Length);
            parabola.Field(nameof(Parabola.A), static value => value.A);
            parabola.Field(nameof(Parabola.B), static value => value.B);
            parabola.Field(nameof(Parabola.MaxHeight), static value => value.MaxHeight);
            return parabola.Build<float, float>(
                nameof(Parabola.MaxHeight),
                nameof(Parabola.Length),
                static (height, length) => new Parabola(height, length)
            );
        }

        /// <inheritdoc />
        public JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            if (type == typeof(BoundingBox3D))
            {
                return SuppliedInfo<BoundingBox3D>(options) ?? CreateBoundingBox3D(options);
            }

            if (type == typeof(Circle))
            {
                return SuppliedInfo<Circle>(options) ?? CreateCircle(options);
            }

            if (type == typeof(Sphere))
            {
                return SuppliedInfo<Sphere>(options) ?? CreateSphere(options);
            }

            if (type == typeof(Line2D))
            {
                return SuppliedInfo<Line2D>(options) ?? CreateLine2D(options);
            }

            if (type == typeof(Line3D))
            {
                return SuppliedInfo<Line3D>(options) ?? CreateLine3D(options);
            }

            if (type == typeof(Parabola))
            {
                return SuppliedInfo<Parabola>(options) ?? CreateParabola(options);
            }

            return SaveInfo(type, options) ?? _fallback?.GetTypeInfo(type, options);
        }

        /* Use the typed metadata entry points that System.Text.Json's generator calls.
           Unity 2021.3 cannot compile the constructor converters created by reflection. */
        private sealed class Contract<T>
        {
            private readonly JsonSerializerOptions _options;
            private readonly List<JsonPropertyInfo> _members = new();
            private Dictionary<Type, JsonTypeInfo> _omittedTypes;

            internal Contract(JsonSerializerOptions options)
            {
                _options = options;
            }

            private static JsonConverter ScalarConverter(Type type)
            {
                if (type == typeof(float))
                {
                    return JsonMetadataServices.SingleConverter;
                }

                if (type == typeof(bool))
                {
                    return JsonMetadataServices.BooleanConverter;
                }

                if (type == typeof(string))
                {
                    return JsonMetadataServices.StringConverter;
                }

                if (type == typeof(ulong))
                {
                    return JsonMetadataServices.UInt64Converter;
                }

                if (type == typeof(uint))
                {
                    return JsonMetadataServices.UInt32Converter;
                }

                if (type == typeof(int))
                {
                    return JsonMetadataServices.Int32Converter;
                }

                return type == typeof(byte[]) ? JsonMetadataServices.ByteArrayConverter : null;
            }

            internal void Property<TValue>(
                string name,
                Func<T, TValue> getter,
                JsonTypeInfo<TValue> info = null
            )
            {
                AddMember(name, getter, info, isField: false);
            }

            internal void SavedProperty<TValue>(
                string name,
                Func<T, TValue> getter,
                string jsonName = null
            )
            {
                AddMember(
                    name,
                    getter,
                    null,
                    isField: false,
                    ignore: JsonIgnoreCondition.Never,
                    jsonName: jsonName
                );
            }

            internal void IncludedProperty<TValue>(
                string name,
                Func<T, TValue> getter,
                Action<object, TValue> setter
            )
            {
                AddMember(name, getter, null, isField: false, setter: setter);
            }

            internal void IgnoredProperty<TValue>(string name)
            {
                AddMember<TValue>(
                    name,
                    null,
                    null,
                    isField: false,
                    ignore: JsonIgnoreCondition.Always
                );
            }

            internal void MutableField<TValue>(string name, Func<T, TValue> getter)
            {
                /*
                    Constructor binding consumes the field value. Without a setter System.Text.Json
                    would mistake these mutable fields for readonly ones and omit them on write.
                */
                JsonIgnoreCondition? ignore = null;
                if (_options.IgnoreReadOnlyFields)
                {
                    ignore = JsonIgnoreCondition.Never;
                    if (_options.DefaultIgnoreCondition == JsonIgnoreCondition.WhenWritingDefault)
                    {
                        ignore = JsonIgnoreCondition.WhenWritingDefault;
                    }
                    else if (
                        default(TValue) == null
                        && (
                            _options.DefaultIgnoreCondition == JsonIgnoreCondition.WhenWritingNull
                            || WJsonCodecs.IgnoresNulls(_options)
                        )
                    )
                    {
                        ignore = JsonIgnoreCondition.WhenWritingNull;
                    }
                }

                AddMember(name, getter, null, isField: true, ignore: ignore);
            }

            internal void Field<TValue>(string name, Func<T, TValue> getter)
            {
                AddMember(name, getter, null, isField: true);
            }

            internal JsonTypeInfo<T> Build<TFirst, TSecond>(
                string first,
                string second,
                Func<TFirst, TSecond, T> create
            )
            {
                T Construct(object[] arguments)
                {
                    try
                    {
                        return create((TFirst)arguments[0], (TSecond)arguments[1]);
                    }
                    catch (ArgumentException error)
                    {
                        throw new JsonException($"Invalid {typeof(T).Name} dimensions.", error);
                    }
                }

                JsonParameterInfoValues[] Parameters()
                {
                    return new JsonParameterInfoValues[]
                    {
                        new()
                        {
                            Name = first,
                            ParameterType = typeof(TFirst),
                            Position = 0,
                        },
                        new()
                        {
                            Name = second,
                            ParameterType = typeof(TSecond),
                            Position = 1,
                        },
                    };
                }

                return CreateInfo(Construct, Parameters);
            }

            internal JsonTypeInfo<T> CreateSaveInfo(
                Func<object[], T> create,
                Func<JsonParameterInfoValues[]> parameters
            )
            {
#if NET5_0_OR_GREATER
                return CreateInfo(create, parameters);
#else
                T Construct(object[] args)
                {
                    try
                    {
                        return create(args);
                    }
                    catch (Exception error)
                    {
                        // Keep the exception boundary of the .NET Standard short constructor converter.
                        throw new System.Reflection.TargetInvocationException(error);
                    }
                }

                return CreateInfo(Construct, parameters);
#endif
            }

            internal JsonTypeInfo<T> CreateInfo(
                Func<object[], T> create = null,
                Func<JsonParameterInfoValues[]> parameters = null
            )
            {
                JsonObjectInfoValues<T> contract = new()
                {
                    ObjectWithParameterizedConstructorCreator = create,
                    ConstructorParameterMetadataInitializer = parameters,
                    PropertyMetadataInitializer = _ => _members.ToArray(),
                };
                JsonTypeInfo<T> info = JsonMetadataServices.CreateObjectInfo(_options, contract);
                // The metadata default is Strict. Null inherits the caller's number handling.
                info.NumberHandling = null;
                return info;
            }

            internal JsonTypeInfo<TValue> GeneratedMemberInfo<TValue>()
            {
                /* A generated context can register a contract without its nested types.
                   Use the caller's converters for any members it omitted. */
                if (
                    (
                        JsonSerializer.IsReflectionEnabledByDefault
                        && _options.TypeInfoResolver is not JsonSerializerContext
                    ) || _options.TryGetTypeInfo(typeof(TValue), out _)
                )
                {
                    return null;
                }

                /* Resolve omitted types once while building this contract. A factory can
                   change its answer between the first property and the last field. */
                _omittedTypes ??= new Dictionary<Type, JsonTypeInfo>();
                if (!_omittedTypes.TryGetValue(typeof(TValue), out JsonTypeInfo info))
                {
                    info = CreateMemberInfo<TValue>();
                    _omittedTypes.Add(typeof(TValue), info);
                }

                return (JsonTypeInfo<TValue>)info;
            }

            private void AddMember<TValue>(
                string name,
                Func<T, TValue> getter,
                JsonTypeInfo<TValue> info,
                bool isField,
                JsonIgnoreCondition? ignore = null,
                string jsonName = null,
                Action<object, TValue> setter = null
            )
            {
                JsonPropertyInfoValues<TValue> member = new()
                {
                    DeclaringType = typeof(T),
                    PropertyName = name,
                    JsonPropertyName = jsonName,
                    IsPublic = true,
                    IsProperty = !isField,
                    HasJsonInclude = isField || setter != null,
                    IgnoreCondition = ignore,
                    Getter = getter == null ? null : source => getter((T)source),
                    Setter = setter,
                    PropertyTypeInfo = info ?? GeneratedMemberInfo<TValue>(),
                };
                JsonPropertyInfo property = JsonMetadataServices.CreatePropertyInfo(
                    _options,
                    member
                );
                _members.Add(property);
            }

            private JsonTypeInfo<TValue> CreateMemberInfo<TValue>()
            {
                JsonTypeInfo<TValue> supplied = (JsonTypeInfo<TValue>)
                    SaveInfo(typeof(TValue), _options)
                    ?? SuppliedInfo<TValue>(_options);
                if (supplied != null)
                {
                    return supplied;
                }

                JsonConverter scalar = ScalarConverter(typeof(TValue));
                return scalar == null
                    ? null
                    : JsonMetadataServices.CreateValueInfo<TValue>(_options, scalar);
            }
        }
    }
}
