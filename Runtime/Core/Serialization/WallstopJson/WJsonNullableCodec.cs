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
            ContainerDepth = element.ContainerDepth;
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

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, T? value, JsonSerializerOptions options)
        {
            if (value.HasValue)
            {
                _element.Write(writer, value.Value, options);
                return;
            }

            writer.WriteNullValue();
        }
    }
}
