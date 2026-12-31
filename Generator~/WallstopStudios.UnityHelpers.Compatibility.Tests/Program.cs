// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Compatibility.Tests
{
    using System;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    internal static class Program
    {
        private const int DrawPairs = 256;

        private static void Main()
        {
            WProtoBuiltInFormatters.RegisterAll();
            PcgRandom random = new PcgRandom(31873L);
            random.NextBool(); // Leave cached bits in the saved stream.
            IWProtoFormatter<PcgRandom> formatter = WProtoFormatterProvider.Get<PcgRandom>();
            int size = formatter.Measure(random);
            byte[] state = new byte[size];
            WProtoWriter writer = new WProtoWriter(state);
            if (
                !formatter.Write(ref writer, random)
                || writer.Written.Length != size
                || size == 0
                || writer.Faulted
            )
            {
                throw new InvalidOperationException(
                    "The generator state did not fill its measured size."
                );
            }

            Deque<(bool, uint)> expected = new Deque<(bool, uint)>(DrawPairs);
            for (int index = 0; index < DrawPairs; ++index)
            {
                expected.PushBack((random.NextBool(), random.NextUint()));
            }

            WProtoReader reader = new WProtoReader(state);
            if (
                !formatter.TryRead(ref reader, out PcgRandom replay)
                || replay == null
                || !reader.End
                || reader.Malformed
            )
            {
                throw new InvalidOperationException("The serialized generator lost state.");
            }
            for (int index = 0; index < DrawPairs; ++index)
            {
                if (
                    !expected.TryPopFront(out (bool, uint) pair)
                    || pair != (replay.NextBool(), replay.NextUint())
                )
                {
                    throw new InvalidOperationException($"Replay changed at draw {index}.");
                }
            }
            Console.WriteLine($"Replayed {DrawPairs} draw pairs from {state.Length} bytes.");
        }
    }
}
