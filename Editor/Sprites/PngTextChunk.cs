// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Buffers.Binary;
    using System.Text;

    /// <summary>
    /// Keeps a named text in a PNG file, where image loaders ignore it.
    /// </summary>
    internal static class PngTextChunk
    {
        private const int SignatureLength = 8;
        private const int TypeOffset = 4;
        private const int TypeLength = 4;
        private const int DataOffset = 8;
        private const int Overhead = 12;
        private const int HeaderEnd = SignatureLength + Overhead + 13;

        // The end of the name, two bytes for "not compressed", and two empty names for the language.
        private const int NameEndLength = 5;

        private static readonly byte[] Signature =
        {
            0x89,
            0x50,
            0x4E,
            0x47,
            0x0D,
            0x0A,
            0x1A,
            0x0A,
        };

        private static readonly byte[] TextType = Encoding.ASCII.GetBytes("iTXt");
        private static readonly byte[] PixelsType = Encoding.ASCII.GetBytes("IDAT");

        /// <summary>Returns a copy of a PNG with the text, or the same bytes when they are not a PNG.</summary>
        internal static byte[] Insert(byte[] png, string name, string text)
        {
            if (!HasHeader(png))
            {
                return png;
            }

            byte[] nameBytes = Encoding.ASCII.GetBytes(name);
            byte[] textBytes = Encoding.UTF8.GetBytes(text);
            int pngLength = png.Length;
            int nameLength = nameBytes.Length;
            int textLength = textBytes.Length;
            int dataLength = nameLength + NameEndLength + textLength;
            byte[] result = new byte[pngLength + Overhead + dataLength];
            Buffer.BlockCopy(png, 0, result, 0, HeaderEnd);

            Span<byte> chunk = result.AsSpan(HeaderEnd, Overhead + dataLength);
            BinaryPrimitives.WriteInt32BigEndian(chunk, dataLength);
            TextType.AsSpan().CopyTo(chunk.Slice(TypeOffset));
            nameBytes.AsSpan().CopyTo(chunk.Slice(DataOffset));
            textBytes.AsSpan().CopyTo(chunk.Slice(DataOffset + nameLength + NameEndLength));
            BinaryPrimitives.WriteUInt32BigEndian(
                chunk.Slice(DataOffset + dataLength),
                Checksum(chunk.Slice(TypeOffset, TypeLength + dataLength))
            );

            int restStart = HeaderEnd + Overhead + dataLength;
            Buffer.BlockCopy(png, HeaderEnd, result, restStart, pngLength - HeaderEnd);
            return result;
        }

        /// <summary>Finds an undamaged text in the start of a PNG file, before its pixels.</summary>
        internal static bool TryRead(ReadOnlySpan<byte> png, string name, out string text)
        {
            if (HasHeader(png))
            {
                ReadOnlySpan<byte> nameBytes = Encoding.ASCII.GetBytes(name);
                ReadOnlySpan<byte> rest = png.Slice(HeaderEnd);
                while (Overhead <= rest.Length)
                {
                    int dataLength = BinaryPrimitives.ReadInt32BigEndian(rest);
                    if (dataLength < 0 || rest.Length - Overhead < dataLength)
                    {
                        break;
                    }

                    ReadOnlySpan<byte> type = rest.Slice(TypeOffset, TypeLength);
                    ReadOnlySpan<byte> data = rest.Slice(DataOffset, dataLength);
                    int textStart = nameBytes.Length + NameEndLength;
                    if (
                        type.SequenceEqual(TextType)
                        && textStart <= dataLength
                        && data.StartsWith(nameBytes)
                        && data[nameBytes.Length] == 0
                        && BinaryPrimitives.ReadUInt32BigEndian(rest.Slice(DataOffset + dataLength))
                            == Checksum(rest.Slice(TypeOffset, TypeLength + dataLength))
                    )
                    {
                        text = Encoding.UTF8.GetString(data.Slice(textStart));
                        return true;
                    }
                    if (type.SequenceEqual(PixelsType))
                    {
                        break;
                    }

                    rest = rest.Slice(Overhead + dataLength);
                }
            }

            text = null;
            return false;
        }

        private static bool HasHeader(ReadOnlySpan<byte> png)
        {
            return HeaderEnd <= png.Length && png.StartsWith(Signature);
        }

        /// <summary>Computes the CRC-32 that the PNG format stores after each chunk.</summary>
        private static uint Checksum(ReadOnlySpan<byte> bytes)
        {
            uint checksum = uint.MaxValue;
            foreach (byte value in bytes)
            {
                checksum ^= value;
                for (int bit = 0; bit < 8; ++bit)
                {
                    checksum = (checksum & 1) == 0 ? checksum >> 1 : (checksum >> 1) ^ 0xEDB88320u;
                }
            }

            return ~checksum;
        }
    }
#endif
}
