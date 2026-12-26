// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System.Collections.Generic;
    using System.Text.Json;

    internal sealed class WJsonArrayCodec<T> : WJsonCodec<T[]>
    {
        private readonly WJsonListCodec<T> _list;
        private readonly WJsonCodec<T> _element;
        private readonly int _maxDepth;

        internal WJsonArrayCodec(WJsonCodec<T> element, int maxDepth)
        {
            _list = new WJsonListCodec<T>(element, maxDepth);
            _element = element;
            _maxDepth = maxDepth;
        }

        /// <inheritdoc />
        public override T[] Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            List<T> elements = _list.Read(ref reader, options);
            return elements?.ToArray();
        }

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, T[] value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            WJsonCodecs.EnsureDepth(writer, _maxDepth);
            writer.WriteStartArray();
            foreach (T element in value)
            {
                _element.Write(writer, element, options);
            }

            writer.WriteEndArray();
        }
    }
}
