// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System.Text.Json;

    internal sealed class WJsonNullableCodec<T> : WJsonCodec<T?>
        where T : struct
    {
        private readonly WJsonCodec<T> _element;

        internal WJsonNullableCodec(WJsonCodec<T> element)
        {
            _element = element;
        }

        /// <inheritdoc />
        public override T? Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            return _element.Read(ref reader, options);
        }

        internal override bool ChecksElementDepth(JsonSerializerOptions options)
        {
            return _element.ChecksElementDepth(options);
        }

        /// <inheritdoc />
        internal override void WriteValue(
            Utf8JsonWriter writer,
            T? value,
            JsonSerializerOptions options
        )
        {
            if (value.HasValue)
            {
                _element.WriteValue(writer, value.Value, options);
                return;
            }

            writer.WriteNullValue();
        }
    }
}
