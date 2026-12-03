// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Random
{
#if UNITY_5_3_OR_NEWER
    using System;
    using System.Reflection;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;
    using UnityEngine;
    using EngineRandom = UnityEngine.Random;

    public sealed partial class UnityRandom
    {
        private sealed class StateConverter : JsonConverter<EngineRandom.State>
        {
            // Braces and separators plus four property names and signed Int32 values.
            private const int MaximumPayloadLength = 2 + 3 + 4 * (5 + 11);

            private static readonly FieldInfo[] StateFields = FindStateFields();

            private static readonly JsonTypeInfo<EngineRandom.State> StateType = CreateStateType();

            private StateConverter() { }

            internal static string Serialize(EngineRandom.State state)
            {
                return StateFields == null ? null : JsonSerializer.Serialize(state, StateType);
            }

            internal static bool TryDeserialize(string payload, out EngineRandom.State state)
            {
                if (
                    StateFields == null
                    || payload == null
                    || MaximumPayloadLength < payload.Length
                    || string.IsNullOrWhiteSpace(payload)
                )
                {
                    state = default;
                    return false;
                }

                try
                {
                    EngineRandom.State candidate = JsonSerializer.Deserialize(payload, StateType);
                    string canonical = JsonSerializer.Serialize(candidate, StateType);
                    if (!string.Equals(canonical, payload, StringComparison.Ordinal))
                    {
                        state = default;
                        return false;
                    }

                    state = candidate;
                    return true;
                }
                catch (JsonException)
                {
                    state = default;
                    return false;
                }
            }

            private static JsonTypeInfo<EngineRandom.State> CreateStateType()
            {
                // Explicit metadata lets stripped players use the codec without a reflection resolver.
                JsonSerializerOptions options = new()
                {
                    TypeInfoResolver = JsonTypeInfoResolver.Combine(),
                };
                StateConverter converter = new();
                return JsonMetadataServices.CreateValueInfo<EngineRandom.State>(options, converter);
            }

            private static FieldInfo[] FindStateFields()
            {
                const BindingFlags flags =
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                Type stateType = typeof(EngineRandom.State);
                // Keep the named Unity serialization fields in legacy wire order, independent of reflection order.
                FieldInfo[] fields =
                {
                    stateType.GetField("s0", flags),
                    stateType.GetField("s1", flags),
                    stateType.GetField("s2", flags),
                    stateType.GetField("s3", flags),
                };
                if (
                    stateType.GetFields(flags).Length != fields.Length
                    || Array.Exists(fields, static field =>
                        field == null || field.FieldType != typeof(int) || field.IsInitOnly
                    )
                )
                {
                    Debug.LogWarning(
                        "UnityRandom could not access the engine state fields on this Unity build. Snapshots cannot restore the engine position."
                    );
                    return null;
                }

                return fields;
            }

            public override EngineRandom.State Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                if (reader.TokenType != JsonTokenType.StartObject)
                {
                    throw new JsonException("Expected a Unity random state object.");
                }

                object boxed = default(EngineRandom.State);
                int nonzeroBits = 0;
                foreach (FieldInfo field in StateFields)
                {
                    if (
                        !reader.Read()
                        || reader.TokenType != JsonTokenType.PropertyName
                        || !reader.ValueTextEquals(field.Name)
                        || !reader.Read()
                        || reader.TokenType != JsonTokenType.Number
                        || !reader.TryGetInt32(out int word)
                    )
                    {
                        throw new JsonException(
                            "Expected the four signed Unity random state words in order."
                        );
                    }

                    field.SetValue(boxed, word);
                    nonzeroBits |= word;
                }

                if (
                    !reader.Read()
                    || reader.TokenType != JsonTokenType.EndObject
                    || nonzeroBits == 0
                )
                {
                    throw new JsonException("Expected the end of a nonzero Unity random state.");
                }

                return (EngineRandom.State)boxed;
            }

            public override void Write(
                Utf8JsonWriter writer,
                EngineRandom.State value,
                JsonSerializerOptions options
            )
            {
                object boxed = value;
                writer.WriteStartObject();
                foreach (FieldInfo field in StateFields)
                {
                    writer.WriteNumber(field.Name, (int)field.GetValue(boxed));
                }
                writer.WriteEndObject();
            }
        }
    }
#endif
}
