// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using System.Linq;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class Ascii85Tests
    {
        [Test]
        public void EncodeNullReturnsNull()
        {
            Assert.IsTrue(Ascii85.Encode(null) == null, "Encode should return null for null input");
        }

        [Test]
        public void EncodeDecodeEmpty()
        {
            string encoded = Ascii85.Encode(Array.Empty<byte>());
            Assert.AreEqual(string.Empty, encoded);
            byte[] decoded = Ascii85.Decode(encoded);
            Assert.AreEqual(0, decoded.Length);
        }

        [Test]
        public void ZeroChunkUsesZShorthand()
        {
            byte[] bytes = new byte[4];
            string encoded = Ascii85.Encode(bytes);
            Assert.AreEqual("z", encoded);
            byte[] decoded = Ascii85.Decode(encoded);
            Assert.IsTrue(decoded.SequenceEqual(bytes));
        }

        [Test]
        public void RoundtripVariousLengths()
        {
            IRandom random = new PcgRandom(123);
            foreach (int length in new[] { 1, 2, 3, 4, 5, 7, 11, 16, 31 })
            {
                byte[] data = new byte[length];
                random.NextBytes(data);
                string encoded = Ascii85.Encode(data);
                byte[] decoded = Ascii85.Decode(encoded);
                Assert.AreEqual(data, decoded);
            }
        }

        [Test]
        public void IncompleteSaveDoesNotReturnTheFirstRecord()
        {
            byte[] first = { 1, 2, 3, 4 };
            byte[] both = { 1, 2, 3, 4, 5, 6 };
            string encoded = Ascii85.Encode(both);
            string complete = Ascii85.Encode(first);
            string unfinished = encoded.Substring(0, complete.Length + 1);

            Assert.IsFalse(Ascii85.TryDecode(unfinished, out byte[] partial));
            CollectionAssert.IsEmpty(partial);
            CollectionAssert.IsEmpty(Ascii85.Decode(unfinished));
            CollectionAssert.AreEqual(first, Ascii85.Decode(complete));
            CollectionAssert.AreEqual(both, Ascii85.Decode(encoded));
        }

        [TestCase("!", TestName = "Ascii85.SingleDigit")]
        [TestCase("z!", TestName = "Ascii85.DigitAfterZero")]
        [TestCase("!!z!!!!", TestName = "Ascii85.DanglingDigitAfterExpandedZero")]
        [TestCase("!!!!! !!", TestName = "Ascii85.SpaceInsideData")]
        [TestCase("z!v", TestName = "Ascii85.AboveLastDigit")]
        [TestCase("!\u0100", TestName = "Ascii85.NonAsciiDigit")]
        [TestCase("s8W-\"", TestName = "Ascii85.FirstValueAboveUInt32")]
        [TestCase("z!!!!!uuuuu", TestName = "Ascii85.OverflowAfterValidGroups")]
        [TestCase("uu", TestName = "Ascii85.OverflowInShortGroup")]
        public void InvalidTextReturnsNoBytes(string text)
        {
            Assert.IsFalse(Ascii85.TryDecode(text, out byte[] result));
            CollectionAssert.IsEmpty(result);
            CollectionAssert.IsEmpty(Ascii85.Decode(text));
        }

        [TestCase("rr", 1)]
        [TestCase("s8N", 2)]
        [TestCase("s8W*", 3)]
        [TestCase("s8W-!", 4)]
        public void MaximumBytesRoundTripAtEveryGroupLength(string encoded, int length)
        {
            byte[] expected = new byte[length];
            Array.Fill(expected, byte.MaxValue);

            Assert.AreEqual(encoded, Ascii85.Encode(expected));
            Assert.IsTrue(Ascii85.TryDecode(encoded, out byte[] decoded));
            CollectionAssert.AreEqual(expected, decoded);
            CollectionAssert.AreEqual(expected, Ascii85.Decode(encoded));
        }

        [TestCase(null, TestName = "Ascii85.Null")]
        [TestCase("", TestName = "Ascii85.Empty")]
        [TestCase(" \t\n", TestName = "Ascii85.Blank")]
        public void BlankTextSucceedsWithNoBytes(string text)
        {
            Assert.IsTrue(Ascii85.TryDecode(text, out byte[] decoded));
            CollectionAssert.IsEmpty(decoded);
            CollectionAssert.IsEmpty(Ascii85.Decode(text));
        }

        [Test]
        public void DecodeHandlesExpandedZ()
        {
            byte[] decoded = Ascii85.Decode("!!!!!");
            Assert.AreEqual(new byte[] { 0, 0, 0, 0 }, decoded);
        }

        [Test]
        public void DecodeHandlesZeroShorthandAcrossChunkBoundaries()
        {
            byte[] decoded = Ascii85.Decode("!!z");
            Assert.AreEqual(new byte[5], decoded);
        }

        [Test]
        public void TryDecodeReportsSuccessForValidAndEmptyInput()
        {
            Assert.IsTrue(Ascii85.TryDecode("!!z", out byte[] decoded));
            Assert.AreEqual(new byte[5], decoded);
            Assert.IsTrue(Ascii85.TryDecode(null, out byte[] empty));
            Assert.AreEqual(Array.Empty<byte>(), empty);
        }
    }
}
