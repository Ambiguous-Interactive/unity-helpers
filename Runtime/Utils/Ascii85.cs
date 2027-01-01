// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Text;
    using System.Threading;

    /// <summary>
    /// Provides <see href="https://en.wikipedia.org/wiki/Ascii85">Ascii85</see> encoding and decoding
    /// helpers backed by thread-local buffers to minimize allocations when converting binary data to
    /// printable ASCII representations.
    /// </summary>
    public static class Ascii85
    {
        private static readonly ThreadLocal<StringBuilder> StringBuilderCache = new(() =>
            new StringBuilder()
        );

        private static readonly ThreadLocal<byte[]> ChunkCache = new(() => new byte[4]);
        private static readonly ThreadLocal<char[]> EncodedCache = new(() => new char[5]);

        private static readonly uint[] Pow85 = { 85 * 85 * 85 * 85, 85 * 85 * 85, 85 * 85, 85, 1 };

        /// <summary>
        /// Encodes the supplied binary <paramref name="data"/> into its Ascii85 string
        /// representation. The method reuses thread-local buffers to avoid GC spikes during
        /// frequent conversions.
        /// </summary>
        /// <param name="data">Binary payload to convert.</param>
        /// <returns>Ascii85 encoded string or <c>null</c> when <paramref name="data"/> is null.</returns>
        public static string Encode(byte[] data)
        {
            if (data == null)
            {
                return null;
            }

            StringBuilder stringBuilder = StringBuilderCache.Value;
            stringBuilder.Clear();
            int index = 0;

            byte[] chunk = ChunkCache.Value;
            char[] encoded = EncodedCache.Value;
            int dataLength = data.Length;
            while (index < dataLength)
            {
                Array.Clear(chunk, 0, chunk.Length);
                int chunkLength = 0;

                for (int i = 0; i < 4 && index < dataLength; ++i)
                {
                    chunk[i] = data[index++];
                    ++chunkLength;
                }

                uint val =
                    ((uint)chunk[0] << 24)
                    | ((uint)chunk[1] << 16)
                    | ((uint)chunk[2] << 8)
                    | chunk[3];

                if (val == 0 && chunkLength == 4)
                {
                    stringBuilder.Append('z');
                    continue;
                }

                Array.Clear(encoded, 0, encoded.Length);
                int encodedLength = encoded.Length;
                for (int i = 0; i < encodedLength; ++i)
                {
                    encoded[i] = (char)(val / Pow85[i] + '!');
                    val %= Pow85[i];
                }

                for (int i = 0; i < chunkLength + 1; ++i)
                {
                    stringBuilder.Append(encoded[i]);
                }
            }
            return stringBuilder.ToString();
        }

        /// <summary>
        /// Decodes Ascii85 <paramref name="encoded"/> text back into its binary representation.
        /// </summary>
        /// <param name="encoded">Ascii85 encoded text. Blank strings yield an empty byte array.</param>
        /// <returns>The decoded bytes, or an empty array for blank or invalid text.</returns>
        /// <remarks>
        /// Use <see cref="TryDecode"/> to distinguish invalid input from an empty payload.
        /// A shorter string can still encode valid bytes. Check the expected length or record
        /// fields before replacing a save.
        /// </remarks>
        public static byte[] Decode(string encoded)
        {
            if (!TryDecode(encoded, out byte[] decoded))
            {
                return Array.Empty<byte>();
            }
            return decoded;
        }

        /// <summary>
        /// Decodes all of the supplied Ascii85 text or returns no bytes.
        /// </summary>
        /// <param name="encoded">Ascii85 encoded text. Blank strings succeed with an empty byte array.</param>
        /// <param name="decoded">The decoded bytes, or an empty array on failure.</param>
        /// <returns>
        /// <c>false</c> for an invalid digit, a group larger than four bytes, a single
        /// trailing digit, or an expanded length above <see cref="int.MaxValue"/>.
        /// Null, blank and valid inputs return <c>true</c>.
        /// </returns>
        /// <remarks>
        /// Each <c>z</c> still expands to five zero digits, even across group boundaries.
        /// Groups use digits from <c>!</c> through <c>u</c>. The last group can have two,
        /// three or four digits to represent one, two or three bytes.
        /// </remarks>
        public static bool TryDecode(string encoded, out byte[] decoded)
        {
            if (string.IsNullOrWhiteSpace(encoded))
            {
                decoded = Array.Empty<byte>();
                return true;
            }

            int encodedLength = encoded.Length;
            long expandedLength = encodedLength;
            for (int i = 0; i < encodedLength; ++i)
            {
                char digit = encoded[i];
                if (digit == 'z')
                {
                    expandedLength += 4;
                }
                else if (digit < '!' || 'u' < digit)
                {
                    decoded = Array.Empty<byte>();
                    return false;
                }
            }
            if (int.MaxValue < expandedLength)
            {
                decoded = Array.Empty<byte>();
                return false;
            }

            int logicalLength = (int)expandedLength;
            int remainder = logicalLength % 5;
            if (remainder == 1)
            {
                // A single digit cannot encode a byte. Never return just the preceding groups.
                decoded = Array.Empty<byte>();
                return false;
            }

            int outputLength = logicalLength / 5 * 4;
            if (1 < remainder)
            {
                outputLength += remainder - 1;
            }

            byte[] result = new byte[outputLength];
            int sourceIndex = 0;
            int repeatZ = 0;
            int outputIndex = 0;
            int index = 0;
            char[] chunk = EncodedCache.Value;
            while (index < logicalLength)
            {
                Array.Fill(chunk, 'u');
                int chunkLen = 0;

                for (int i = 0; i < 5 && index < logicalLength; ++i)
                {
                    char character;
                    if (0 < repeatZ)
                    {
                        character = '!';
                        --repeatZ;
                    }
                    else
                    {
                        character = encoded[sourceIndex++];
                        if (character == 'z')
                        {
                            character = '!';
                            repeatZ = 4;
                        }
                    }
                    chunk[i] = character;
                    ++chunkLen;
                    ++index;
                }

                // Five base-85 digits can represent more than a 32-bit word.
                ulong value = 0;
                for (int i = 0; i < 5; ++i)
                {
                    value += (ulong)(chunk[i] - '!') * Pow85[i];
                }
                if (uint.MaxValue < value)
                {
                    decoded = Array.Empty<byte>();
                    return false;
                }

                int bytesToWrite = chunkLen - 1;
                for (int i = 0; i < bytesToWrite; ++i)
                {
                    int shift = (3 - i) * 8;
                    result[outputIndex++] = (byte)((value >> shift) & byte.MaxValue);
                }
            }
            decoded = result;
            return true;
        }
    }
}
