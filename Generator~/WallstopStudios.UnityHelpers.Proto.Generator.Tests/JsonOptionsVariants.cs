// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Text.Encodings.Web;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;

    /// <summary>
    /// Random <see cref="JsonSerializerOptions"/>, some of which generated code has to refuse.
    /// </summary>
    internal static class JsonOptionsVariants
    {
        /// <summary>Options that generated code serves.</summary>
        internal static JsonSerializerOptions Served(Random random)
        {
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                IncludeFields = random.Next(2) == 0,
                IgnoreReadOnlyFields = random.Next(3) == 0,
                IgnoreReadOnlyProperties = random.Next(3) == 0,
                PropertyNameCaseInsensitive = random.Next(2) == 0,
                NumberHandling =
                    (
                        random.Next(2) == 0
                            ? JsonNumberHandling.AllowReadingFromString
                            : JsonNumberHandling.Strict
                    )
                    | (
                        random.Next(3) != 0
                            ? JsonNumberHandling.AllowNamedFloatingPointLiterals
                            : JsonNumberHandling.Strict
                    ),
                ReadCommentHandling =
                    random.Next(2) == 0 ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
                AllowTrailingCommas = random.Next(2) == 0,
                MaxDepth = random.Next(4) == 0 ? 1 + random.Next(8) : 0,
                WriteIndented = random.Next(3) == 0,
                ReferenceHandler = random.Next(2) == 0 ? ReferenceHandler.IgnoreCycles : null,
                Encoder = random.Next(3) == 0 ? JavaScriptEncoder.UnsafeRelaxedJsonEscaping : null,
                PropertyNamingPolicy = random.Next(6) switch
                {
                    0 => JsonNamingPolicy.CamelCase,
                    1 => JsonNamingPolicy.SnakeCaseUpper,
                    2 => JsonNamingPolicy.KebabCaseLower,
                    _ => null,
                },
            };
            switch (random.Next(6))
            {
                case 0:
                    options.Converters.Add(new JsonStringEnumConverter());
                    break;
                case 1:
                    options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
                    break;
                case 2:
                    options.Converters.Add(
                        new JsonStringEnumConverter(null, allowIntegerValues: false)
                    );
                    break;
                case 3:
                    options.Converters.Add(new JsonStringEnumConverter<JsonMood>());
                    options.Converters.Add(new JsonNumberEnumConverter<JsonRights>());
                    break;
            }

            return options;
        }

        /// <summary>The same kind of options with one setting that generated code refuses.</summary>
        internal static JsonSerializerOptions Refused(Random random)
        {
            JsonSerializerOptions options = Served(random);
            switch (random.Next(12))
            {
                case 0:
                    options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                    break;
                case 1:
                    options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault;
                    break;
                case 2:
                    options.ReferenceHandler = ReferenceHandler.Preserve;
                    break;
                case 3:
                    options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
                    break;
                case 4:
                    options.NumberHandling |= JsonNumberHandling.WriteAsString;
                    break;
                case 5:
                    options.PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate;
                    break;
                case 6:
                    options.AllowDuplicateProperties = false;
                    break;
                case 7:
                    options.RespectNullableAnnotations = true;
                    break;
                case 8:
                    options.RespectRequiredConstructorParameters = true;
                    break;
                case 9:
#pragma warning disable SYSLIB0020 // Obsolete, and still honored by System.Text.Json.
                    options.IgnoreNullValues = true;
#pragma warning restore SYSLIB0020
                    break;
                case 10:
                    options.TypeInfoResolver = new DefaultJsonTypeInfoResolver
                    {
                        Modifiers = { _ => { } },
                    };
                    break;
                default:
                    options.TypeInfoResolver = JsonTypeInfoResolver.Combine(
                        new DefaultJsonTypeInfoResolver(),
                        new DefaultJsonTypeInfoResolver { Modifiers = { _ => { } } }
                    );
                    break;
            }

            return options;
        }
    }
}
