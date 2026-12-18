// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System;
    using System.Buffers;

    internal sealed class JsonWriterNullBuffer : IBufferWriter<byte>
    {
        internal static readonly JsonWriterNullBuffer Instance = new();

        private JsonWriterNullBuffer() { }

        public void Advance(int count) { }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            return Memory<byte>.Empty;
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            return Span<byte>.Empty;
        }
    }
}
