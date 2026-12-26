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
    /// Any exception from a codec means "not this way": <c>Serializer</c> then runs the ordinary
    /// System.Text.Json path from the start, which decides the result or the error.
    /// </remarks>
    /// <typeparam name="T">The type of the value.</typeparam>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public abstract class WJsonCodec<T> : WJsonCodec
    {
        internal sealed override Type SerializedType => typeof(T);

        private protected WJsonCodec() { }

        /// <summary>Reads the value at the reader's current token.</summary>
        public abstract T Read(ref Utf8JsonReader reader, JsonSerializerOptions options);

        /// <summary>Writes one complete value.</summary>
        public abstract void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options);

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
