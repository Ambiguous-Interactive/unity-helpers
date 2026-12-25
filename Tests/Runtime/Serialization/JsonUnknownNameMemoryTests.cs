// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    // Unity 6000.5 and newer use the editor's own System.Text.Json, which this package cannot update.
#if !UNITY_6000_5_OR_NEWER
    using System;
    using System.Text;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>
    /// Pins that long names of unknown properties do not stay in memory after a read.
    /// </summary>
    /// <remarks>
    /// System.Text.Json remembers up to 64 property names per type for as long as its options live.
    /// Up to 10.0.15 it did so for unknown names of any length, so a hostile document could fill
    /// memory for good (CVE-2026-136570).
    /// </remarks>
    [TestFixture]
    [SkipUnderIL2CPP]
    [NUnit.Framework.Category("Fast")]
    public sealed class JsonUnknownNameMemoryTests
    {
        private const int Documents = 48;
        private const int NameLength = 1024 * 1024;

        [Test]
        public void LongUnknownNamesDoNotStayInMemory()
        {
            byte[] document = Encoding.UTF8.GetBytes(
                "{\"" + new string('n', NameLength) + "\":1,\"Level\":7}"
            );
            Serializer.JsonDeserialize<Save>(Encoding.UTF8.GetBytes("{\"Level\":7}"));

            long before = GC.GetTotalMemory(forceFullCollection: true);
            for (int index = 0; index < Documents; ++index)
            {
                document[2] = (byte)('0' + index / 10);
                document[3] = (byte)('0' + index % 10);
                Assert.AreEqual(7, Serializer.JsonDeserialize<Save>(document).Level);
            }

            long kept = GC.GetTotalMemory(forceFullCollection: true) - before;
            GC.KeepAlive(document);
            const long AllNames = (long)Documents * NameLength;
            Assert.Less(kept, AllNames / 4, "Of {0} bytes of names", AllNames);
        }

        private sealed class Save
        {
            public int Level { get; set; }
        }
    }
#endif
}
