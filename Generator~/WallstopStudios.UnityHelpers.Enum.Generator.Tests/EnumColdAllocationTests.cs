// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Enum.Generator.Tests
{
    using System;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.Emit;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>Measures first use on enums compiled for one test, because the caches live as long as the process.</summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class EnumColdAllocationTests
    {
        private const int LargeCount = 339;
        private const int BoxBytes = 24;

        private static string LargeEnum(string aliases)
        {
            StringBuilder members = new();
            for (int index = 0; index < LargeCount; ++index)
            {
                members.Append("K").Append(index).Append(" = ").Append(index * 3).Append(", ");
            }
            return "public enum E { "
                + members
                + aliases
                + " } public sealed class Bridge : WallstopStudios.UnityHelpers.Enum.Generator.Tests.IEnumBridge { public void Accept(WallstopStudios.UnityHelpers.Enum.Generator.Tests.IEnumProbe probe) { probe.Run<E>(null); } }";
        }

        private static Assembly Load(string source)
        {
            Compilation compilation = GeneratorContractTests.CreateCompilation(
                "ColdFixture",
                source
            );
            using MemoryStream stream = new();
            EmitResult emitted = compilation.Emit(stream);
            Assert.That(emitted.Success, Is.True, string.Join("\n", emitted.Diagnostics));
            return Assembly.Load(stream.ToArray());
        }

        private static long MeasureFirstName(string source)
        {
            FirstNameProbe probe = new();
            Type bridge = Load(source).GetType("Bridge", throwOnError: true);
            ((IEnumBridge)Activator.CreateInstance(bridge)).Accept(probe);
            return probe.Allocated;
        }

        [SetUp]
        public void VerifyAllocationCounter()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            byte[] control = new byte[65536];
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            GC.KeepAlive(control);
            Assert.That(allocated, Is.InRange(65536, 65536 + 64));
        }

        [TestCase("", TestName = "FirstNameBuildsOneSizedTable.Unique")]
        [TestCase("L4 = 12, M4 = 12, L9 = 27", TestName = "FirstNameBuildsOneSizedTable.Aliases")]
        public void FirstNameBuildsOneSizedTable(string aliases)
        {
            // Compiling the same generic path once keeps its one-time runtime work out of the result.
            MeasureFirstName(LargeEnum(aliases));
            long allocated = MeasureFirstName(LargeEnum(aliases));

            // One entry of a sized table takes 28 bytes and the declared names take 8 more.
            Assert.That(allocated, Is.LessThan(LargeCount * 48));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NamesByTypeBoxNothingUntilTheFirstParse(bool useTry)
        {
            Type warmup = Load(LargeEnum("L4 = 12")).GetType("E", throwOnError: true);
            Assert.That(EnumValues.TryGetNames(warmup, out _), Is.True);
            Assert.That(EnumValues.TryParse(warmup, "K7".AsSpan(), false, out _), Is.True);

            Type type = Load(LargeEnum("L4 = 12")).GetType("E", throwOnError: true);
            // The runtime keeps its own metadata after the first direct read.
            string[] expected = Enum.GetNames(type);
            Assert.That(Enum.GetValues(type).Length, Is.EqualTo(LargeCount + 1));

            long start = GC.GetAllocatedBytesForCurrentThread();
            ReadOnlySpan<string> names = default;
            bool found = !useTry || EnumValues.TryGetNames(type, out names);
            if (!useTry)
            {
                names = EnumValues.GetNames(type);
            }
            long namesOnly = GC.GetAllocatedBytesForCurrentThread() - start;

            start = GC.GetAllocatedBytesForCurrentThread();
            bool first = EnumValues.TryParse(type, "K7".AsSpan(), false, out object parsed);
            long firstParse = GC.GetAllocatedBytesForCurrentThread() - start;

            start = GC.GetAllocatedBytesForCurrentThread();
            bool second = EnumValues.TryParse(type, "K7".AsSpan(), false, out object again);
            bool stable = names == EnumValues.GetNames(type);
            long warm = GC.GetAllocatedBytesForCurrentThread() - start;

            Assert.That(found && first && second && stable, Is.True);
            CollectionAssert.AreEqual(expected, names.ToArray());
            Assert.That(again, Is.SameAs(parsed));
            Assert.That(parsed, Is.EqualTo(Enum.Parse(type, "K7")));
            Assert.That(namesOnly, Is.LessThan(LargeCount * BoxBytes));
            Assert.That(firstParse, Is.GreaterThan(LargeCount * BoxBytes));
            Assert.That(warm, Is.Zero);
        }

        private sealed class FirstNameProbe : IEnumProbe
        {
            public long Allocated { get; private set; }

            public void Run<T>(Type helpers)
                where T : unmanaged, Enum
            {
                // Reading the values first leaves only the name cache to build.
                T value = EnumValues<T>.Values[5];
                string expected = value.ToString("G");
                long before = GC.GetAllocatedBytesForCurrentThread();
                string name = value.ToCachedName();
                Allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.That(name, Is.EqualTo(expected));
            }
        }
    }
}
