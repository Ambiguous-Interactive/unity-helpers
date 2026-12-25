// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Editor.Sprites;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class PngTextChunkTests
    {
        private const string Name = "Example";

        // One opaque red pixel.
        private const string RedPixel =
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==";

        [TestCase("")]
        [TestCase("Assets/Sheets/Hero.png\n0,0,1,1")]
        [TestCase("Assets/\u30D2\u30FC\u30ED\u30FC.png")]
        public void ReadsBackWhatWasInserted(string text)
        {
            byte[] png = Convert.FromBase64String(RedPixel);

            byte[] stamped = PngTextChunk.Insert(png, Name, text);

            Assert.That(PngTextChunk.TryRead(stamped, Name, out string read), Is.True);
            Assert.That(read, Is.EqualTo(text));
            Assert.That(PngTextChunk.TryRead(png, Name, out _), Is.False);
            Assert.That(PngTextChunk.TryRead(stamped, "Exam", out _), Is.False);
            int added = stamped.Length - png.Length;
            byte[] rest = new byte[png.Length];
            Array.Copy(stamped, rest, 33);
            Array.Copy(stamped, 33 + added, rest, 33, png.Length - 33);
            Assert.That(rest, Is.EqualTo(png));
        }

        [Test]
        public void WritesTheChunkThatThePngFormatDefines()
        {
            // Built with Python's struct and zlib modules.
            const string Expected =
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAEGlUWHRFeGFtcGxlAAAAAABIZXJvp4GKTwAAAA1JREFUeNpj/M/A8B8ABQUCAF/I8dIAAAAASUVORK5CYII=";

            byte[] stamped = PngTextChunk.Insert(Convert.FromBase64String(RedPixel), Name, "Hero");

            Assert.That(Convert.ToBase64String(stamped), Is.EqualTo(Expected));
        }

        [Test]
        public void DamagedOrCutTextIsNotRead()
        {
            byte[] stamped = PngTextChunk.Insert(
                Convert.FromBase64String(RedPixel),
                Name,
                "Assets/Hero.png"
            );
            int textEnd = 33 + 12 + Name.Length + 5 + "Assets/Hero.png".Length;

            for (int i = 0; i < textEnd; ++i)
            {
                byte[] damaged = (byte[])stamped.Clone();
                damaged[i] ^= 0xFF;
                bool isHeader = 8 <= i && i < 33;
                Assert.That(
                    PngTextChunk.TryRead(damaged, Name, out _),
                    Is.EqualTo(isHeader),
                    $"Byte {i}"
                );
                Assert.That(
                    PngTextChunk.TryRead(stamped.AsSpan(0, i), Name, out _),
                    Is.False,
                    $"Length {i}"
                );
            }
        }

        [Test]
        public void OtherBytesAreReturnedUnchanged()
        {
            byte[] notPng = { 1, 2, 3 };

            Assert.That(PngTextChunk.Insert(notPng, Name, "text"), Is.SameAs(notPng));
            Assert.That(PngTextChunk.Insert(null, Name, "text"), Is.Null);
            Assert.That(PngTextChunk.TryRead(notPng, Name, out _), Is.False);
            Assert.That(PngTextChunk.TryRead(null, Name, out _), Is.False);
        }
    }
#endif
}
