// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#undef TYPED_RANDOM_STATE_ACCESS
#if !((UNITY_WEBGL && !UNITY_EDITOR) || ENABLE_IL2CPP)
#define TYPED_RANDOM_STATE_ACCESS
#endif

namespace WallstopStudios.UnityHelpers.Core.Random
{
#if UNITY_5_3_OR_NEWER
    using System;
    using System.Reflection;
    using System.Text;
    using System.Text.Json;
    using UnityEngine;
#if TYPED_RANDOM_STATE_ACCESS
    using WallstopStudios.UnityHelpers.Core.Helper;
#pragma warning disable WUH005 // This alias is only used by the UnityRandom adapter.
    using StateStorage = UnityEngine.Random.State;
#pragma warning restore WUH005
#else
    using StateStorage = System.Object;
#endif
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Utils;
    using EngineRandom = UnityEngine.Random;

    public sealed partial class UnityRandom
    {
        private static class StateConverter
        {
            private const int StateWordCount = 4;
            private const int PropertyPrefixLength = 5;

            // Braces and separators plus four property prefixes and signed Int32 values.
            private const int MaximumPayloadLength =
                2 + 3 + StateWordCount * (PropertyPrefixLength + 11);

            private static readonly StateField[] StateFields = FindStateFields();

            internal static string Serialize(EngineRandom.State state)
            {
                if (StateFields == null)
                {
                    return null;
                }

                StateStorage storage = state;
                using PooledResource<PooledArrayBufferWriter> lease = PooledArrayBufferWriter.Rent(
                    out PooledArrayBufferWriter buffer
                );
                using Utf8JsonWriter writer = new(buffer);
                writer.WriteStartObject();
                foreach (StateField field in StateFields)
                {
                    int value = field.Get(storage);
                    writer.WriteNumber(field.Name, value);
                }
                writer.WriteEndObject();
                writer.Flush();
                return Encoding.UTF8.GetString(buffer.WrittenSpan);
            }

            internal static bool TryDeserialize(string payload, out EngineRandom.State state)
            {
                int payloadLength = payload?.Length ?? 0;
                if (
                    StateFields == null
                    || payloadLength == 0
                    || MaximumPayloadLength < payloadLength
                    || string.IsNullOrWhiteSpace(payload)
                )
                {
                    state = default;
                    return false;
                }

                Span<byte> bytes = stackalloc byte[MaximumPayloadLength];
                for (int index = 0; index < payloadLength; ++index)
                {
                    char character = payload[index];
                    if ('\x7f' < character)
                    {
                        state = default;
                        return false;
                    }
                    bytes[index] = (byte)character;
                }

                try
                {
                    ReadOnlySpan<byte> json = bytes[..payloadLength];
                    if (TryReadState(json, out EngineRandom.State candidate))
                    {
                        state = candidate;
                        return true;
                    }
                }
                catch (JsonException) { }

                state = default;
                return false;
            }

            private static StateField[] FindStateFields()
            {
                const BindingFlags flags =
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                Type stateType = typeof(EngineRandom.State);
                // Keep the named Unity serialization fields in legacy wire order.
                FieldInfo[] fields =
                {
                    stateType.GetField("s0", flags),
                    stateType.GetField("s1", flags),
                    stateType.GetField("s2", flags),
                    stateType.GetField("s3", flags),
                };
                if (
                    stateType.GetFields(flags).Length != StateWordCount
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

                StateField[] accessors = new StateField[StateWordCount];
                for (int index = 0; index < StateWordCount; ++index)
                {
                    accessors[index] = new StateField(fields[index]);
                }
                return accessors;
            }

            private static bool TryReadState(ReadOnlySpan<byte> json, out EngineRandom.State state)
            {
                Utf8JsonReader reader = new(json);
                if (
                    !reader.Read()
                    || reader.TokenType != JsonTokenType.StartObject
                    || reader.TokenStartIndex != 0
                )
                {
                    state = default;
                    return false;
                }

                // Check token starts to preserve the exact compact legacy format without writing it again.
                long fieldOffset = reader.BytesConsumed;
                int nonzeroBits = 0;
                StateStorage storage = default(EngineRandom.State);
                foreach (StateField field in StateFields)
                {
                    if (
                        !reader.Read()
                        || reader.TokenType != JsonTokenType.PropertyName
                        || reader.TokenStartIndex != fieldOffset
                        || !reader.ValueSpan.SequenceEqual(field.Name.EncodedUtf8Bytes)
                        || !reader.Read()
                        || reader.TokenType != JsonTokenType.Number
                        || reader.TokenStartIndex != fieldOffset + PropertyPrefixLength
                        || !reader.TryGetInt32(out int word)
                        || (word == 0 && reader.ValueSpan.Length != 1)
                    )
                    {
                        state = default;
                        return false;
                    }

                    field.Set(ref storage, word);
                    nonzeroBits |= word;
                    fieldOffset = reader.BytesConsumed + 1;
                }

                if (
                    nonzeroBits == 0
                    || !reader.Read()
                    || reader.TokenType != JsonTokenType.EndObject
                    || reader.TokenStartIndex != fieldOffset - 1
                    || reader.BytesConsumed != json.Length
                )
                {
                    state = default;
                    return false;
                }

                state = (EngineRandom.State)storage;
                return true;
            }

            private readonly struct StateField
            {
                internal readonly JsonEncodedText Name;
#if TYPED_RANDOM_STATE_ACCESS
                private readonly Func<EngineRandom.State, int> _get;
                private readonly FieldSetter<EngineRandom.State, int> _set;
#else
                private readonly FieldInfo _field;
#endif

                internal StateField(FieldInfo field)
                {
                    Name = JsonEncodedText.Encode(field.Name);
#if TYPED_RANDOM_STATE_ACCESS
                    _get = ReflectionHelpers.GetFieldGetter<EngineRandom.State, int>(field);
                    _set = ReflectionHelpers.GetFieldSetter<EngineRandom.State, int>(field);
#else
                    // One box per snapshot on AOT. The typed reflection fallback boxes per field.
                    _field = field;
#endif
                }

                internal int Get(StateStorage storage)
                {
#if TYPED_RANDOM_STATE_ACCESS
                    return _get(storage);
#else
                    return (int)_field.GetValue(storage);
#endif
                }

                internal void Set(ref StateStorage storage, int value)
                {
#if TYPED_RANDOM_STATE_ACCESS
                    _set(ref storage, value);
#else
                    _field.SetValue(storage, value);
#endif
                }
            }
        }
    }
#endif
}
