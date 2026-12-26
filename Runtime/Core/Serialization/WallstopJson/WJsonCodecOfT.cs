// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.ComponentModel;
    using System.Text.Json;

    /// <summary>
    /// Reads and writes one JSON value of type <typeparamref name="T"/> without reflection.
    /// </summary>
    /// <remarks>
    /// After the codec starts reading or writing a value, failures propagate without a retry.
    /// </remarks>
    /// <typeparam name="T">The type of the value.</typeparam>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public abstract class WJsonCodec<T> : WJsonCodec
    {
        private protected WJsonCodec() { }

        /// <summary>Reads the value at the reader's current token.</summary>
        public abstract T Read(ref Utf8JsonReader reader, JsonSerializerOptions options);

        /// <summary>Writes a member after its getter has run exactly once.</summary>
        public void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            // A null property does not enter its converter in System.Text.Json.
            if (value != null)
            {
                WJsonCodecs.CheckDepth(writer, options);
            }
            WriteValue(writer, value, options);
        }

        internal abstract void WriteValue(
            Utf8JsonWriter writer,
            T value,
            JsonSerializerOptions options
        );

        internal sealed override object ReadObject(
            ref Utf8JsonReader reader,
            JsonSerializerOptions options
        )
        {
            return Read(ref reader, options);
        }

        internal sealed override void WriteObject(
            Utf8JsonWriter writer,
            object value,
            JsonSerializerOptions options
        )
        {
            Write(writer, (T)value, options);
        }
    }
}
