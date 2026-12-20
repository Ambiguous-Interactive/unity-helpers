// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.RandomQuality
{
    using System;
    using System.IO;
    using WallstopStudios.UnityHelpers.Core.Random;

    internal static class RandomByteStream
    {
        private const int OutputBufferSize = 64 * 1024;

        /*
         * Some generators expose raw bits only through their 64-bit APIs; stdin32 quality tests cannot cover
         * those bits.
         */
        internal static void Write(
            IRandom random,
            long byteCount,
            bool sixtyFourBit,
            Stream destination
        )
        {
            byte[] buffer = new byte[OutputBufferSize];
            int sampleWidth = sixtyFourBit ? sizeof(ulong) : sizeof(uint);
            long remaining = byteCount;
            while (0 < remaining)
            {
                int count = (int)Math.Min(buffer.Length, remaining);
                int offset = 0;
                while (offset < count)
                {
                    ulong sample = sixtyFourBit ? random.NextUlong() : random.NextUint();
                    int sampleBytes = Math.Min(sampleWidth, count - offset);
                    for (int index = 0; index < sampleBytes; ++index)
                    {
                        buffer[offset + index] = (byte)(sample >> (index * 8));
                    }

                    offset += sampleBytes;
                }

                destination.Write(buffer, 0, count);
                remaining -= count;
            }
        }
    }
}
