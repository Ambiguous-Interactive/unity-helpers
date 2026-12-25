// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Enum.Generator.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Emit;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Extension;

    [TestFixture]
    public sealed class EnumNameParityTests
    {
        private const string BridgeSource =
            " public sealed class Bridge : WallstopStudios.UnityHelpers.Enum.Generator.Tests.IEnumBridge { public void Accept(WallstopStudios.UnityHelpers.Enum.Generator.Tests.IEnumProbe probe) { probe.Run<E>(typeof(EWEnumHelpers)); } }";

        private const string AliasedFlags =
            "None = 0, [EnumDisplayName(\"Go\")] Walk = 1, [EnumDisplayName(\"Sprint\")] Run = 1, Wait = 4";

        private const string ReversedAliasedFlags =
            "Wait = 4, [EnumDisplayName(\"Sprint\")] Run = 1, [EnumDisplayName(\"Go\")] Walk = 1, None = 0";

        private const string PartlyLabelledFlags =
            "None = 0, Walk = 1, [EnumDisplayName(\"Sprint\")] Run = 1, Wait = 4";

        private const string ZeroAliasedFlags = "None = 0, No = 0, A = 1, B = 2";

        private delegate bool DeclaredLookup<T>(T value, out string name);

        private static IEnumerable<TestCaseData> Shapes()
        {
            yield return Shape("OrdinarySmall", "enum E { None = 0, First = 1, Second = 2 }");
            yield return Shape("OrdinaryWide", "enum E { None = 0, First = 1, Second = 512 }");
            yield return Shape(
                "OrdinarySmallAliases",
                "enum E { None = 0, Key0 = 1, Key1 = 1, Key2 = 2, Key3 = 3 }"
            );
            yield return Shape(
                "OrdinaryWideAliases",
                "enum E { None = 0, Key0 = 1, Key1 = 1, Key2 = 2, Key3 = 3, Extra = 512 }"
            );
            yield return Shape("OrdinaryZeroAliases", "enum E { None = 0, No = 0, A = 1, B = 2 }");
            yield return Shape("OrdinaryManyMembers", "enum E { " + Members(40, 1) + " }");
            yield return Shape("OrdinaryManySparseMembers", "enum E { " + Members(40, 1000) + " }");
            yield return Shape(
                "NegativeAliases",
                "enum E : sbyte { Low = -2, Minus = -1, Negative = -1, None = 0, One = 1 }"
            );
            yield return Shape(
                "NegativeWideAliases",
                "enum E { Low = int.MinValue, Minus = -1, Negative = -1, None = 0, One = 1 }"
            );
            yield return Shape("FlagsSmall", "[Flags] enum E { None = 0, A = 1, B = 2, C = 4 }");
            yield return Shape("FlagsWide", "[Flags] enum E { None = 0, A = 1, B = 2, C = 512 }");
            yield return Shape(
                "FlagsSparseEightBits",
                "[Flags] enum E { None = 0, A = 1, B = 2, C = 4, D = 32, E1 = 64, F = 128, G = 256, H = 512, Other = 512 }"
            );
            yield return Shape(
                "FlagsSparseSigned",
                "[Flags] enum E : short { None = 0, No = 0, A = 1, B = 1024, Sign = short.MinValue }"
            );
            yield return Shape(
                "FlagsSparseComposites",
                "[Flags] enum E { Low = 5, High = 5120, Both = 1029 }"
            );
            yield return Shape("FlagsWithoutZero", "[Flags] enum E { A = 1, B = 2, C = 8 }");
            yield return Shape(
                "FlagsSmallAliases",
                "[Flags] enum E { None = 0, Key0 = 1, Key1 = 1, Key2 = 2 }"
            );
            yield return Shape(
                "FlagsWideAliases",
                "[Flags] enum E { None = 0, Key0 = 1, Key1 = 1, Key2 = 2, Extra = 512 }"
            );
            yield return Shape("FlagsZeroAliases", "[Flags] enum E { " + ZeroAliasedFlags + " }");
            yield return Shape(
                "FlagsWideZeroAliases",
                "[Flags] enum E { " + ZeroAliasedFlags + ", More = 512 }"
            );
            yield return Shape(
                "FlagsZeroAliasesWithLabels",
                "[Flags] enum E { None = 0, No = 0, [EnumDisplayName(\"Alpha\")] A = 1, B = 2 }"
            );
            yield return Shape("FlagsLabelledAliases", "[Flags] enum E { " + AliasedFlags + " }");
            yield return Shape(
                "FlagsComposites",
                "[Flags] enum E { None = 0, A = 1, B = 2, AB = 3, C = 4, BC = 6, All = 7, Every = 7 }"
            );
            yield return Shape("FlagsOverlap", "[Flags] enum E { None = 0, Low = 3, High = 6 }");
            yield return Shape(
                "FlagsSignedByte",
                "[Flags] enum E : sbyte { None = 0, A = 1, Sign = -128, Top = -128, All = -1 }"
            );
            yield return Shape(
                "FlagsSignedLong",
                "[Flags] enum E : long { None = 0, A = 1, Least = long.MinValue, Low = long.MinValue }"
            );
            yield return Shape(
                "FlagsUnsignedLong",
                "[Flags] enum E : ulong { None = 0, A = 1, High = 1UL << 63, Top = 1UL << 63, All = ulong.MaxValue }"
            );
            yield return Shape("FlagsManyMembers", "[Flags] enum E { " + Members(40, 1) + " }");
            yield return Shape("EveryMemberAliased", "enum E { A = 1, B = 1, C = 1 }");
            yield return Shape("EveryFlagAliased", "[Flags] enum E { A = 1, B = 1, C = 2, D = 2 }");
            yield return Shape("EveryMemberZero", "[Flags] enum E { A = 0, B = 0 }");
            yield return Shape(
                "NullAndEmptyLabels",
                "enum E { [EnumDisplayName(null)] A = 0, [EnumDisplayName(\"\")] B = 1, C = 2 }"
            );
            yield return Shape("Empty", "enum E { }");
            yield return Shape("EmptyFlags", "[Flags] enum E { }");
        }

        private static TestCaseData Shape(string name, string declaration)
        {
            return new TestCaseData(declaration).SetArgDisplayNames(name);
        }

        private static string Members(int count, int step)
        {
            StringBuilder members = new();
            for (int index = 0; index < count; ++index)
            {
                members.Append("V").Append(index).Append(" = ").Append(index / 3 * step);
                members.Append(", U").Append(index).Append(" = ").Append((index + 100) * step);
                members.Append(", ");
            }
            return members.ToString();
        }

        private static byte[] Compile(string declaration)
        {
            string source =
                "namespace Fixture { using System; using WallstopStudios.UnityHelpers.Core.Attributes; [WEnumHelpers] "
                + declaration.Replace("enum E", "public enum E", StringComparison.Ordinal)
                + BridgeSource
                + " }";
            CSharpCompilation compilation = GeneratorContractTests.CreateCompilation(
                "ParityFixture",
                source
            );
            CSharpGeneratorDriver
                .Create(
                    new[] { new EnumHelpersGenerator() },
                    parseOptions: new CSharpParseOptions(LanguageVersion.CSharp9)
                )
                .RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out _);
            using MemoryStream stream = new();
            EmitResult emitted = updated.Emit(stream);
            Assert.That(emitted.Success, Is.True, string.Join("\n", emitted.Diagnostics));
            return stream.ToArray();
        }

        private static void Run(byte[] image, IEnumProbe probe)
        {
            // Each load is a separate assembly, so the caches start cold for every call order.
            Type bridge = Assembly.Load(image).GetType("Fixture.Bridge", throwOnError: true);
            ((IEnumBridge)Activator.CreateInstance(bridge)).Accept(probe);
        }

        private static Func<T, string> Bind<T>(Type helpers, string method)
        {
            return (Func<T, string>)
                helpers.GetMethod(method).CreateDelegate(typeof(Func<T, string>));
        }

        private static DeclaredLookup<T> BindDeclaredLookup<T>(Type helpers)
        {
            return (DeclaredLookup<T>)
                helpers
                    .GetMethod("TryGetDeclaredDisplayName")
                    .CreateDelegate(typeof(DeclaredLookup<T>));
        }

        private static void VerifyDeclared<T>(
            DeclaredLookup<T>[] lookups,
            Dictionary<T, string> labels,
            T value
        )
        {
            bool declared = labels.TryGetValue(value, out string expected);
            foreach (DeclaredLookup<T> lookup in lookups)
            {
                Assert.That(lookup(value, out string name), Is.EqualTo(declared), value.ToString());
                Assert.That(name, Is.EqualTo(expected), value.ToString());
            }
        }

        private static T FromBits<T>(ulong bits)
            where T : unmanaged, Enum
        {
            return (T)Enum.ToObject(typeof(T), bits);
        }

        private static List<T> Samples<T>()
            where T : unmanaged, Enum
        {
            HashSet<ulong> bits = new() { 0, 1, 3, 5, 7, 64, 100, 1UL << 40, ulong.MaxValue };
            T[] declared = (T[])Enum.GetValues(typeof(T));
            foreach (T value in declared)
            {
                Assert.That(value.TryConvertToUInt64(out ulong key), Is.True);
                bits.Add(key);
                bits.Add(unchecked(key + 1));
                bits.Add(unchecked(key - 1));
                bits.Add(key | 64);
                foreach (T other in declared)
                {
                    Assert.That(other.TryConvertToUInt64(out ulong otherKey), Is.True);
                    bits.Add(key | otherKey);
                }
            }

            HashSet<T> samples = new();
            foreach (ulong pattern in bits)
            {
                samples.Add(FromBits<T>(pattern));
            }
            return new List<T>(samples);
        }

        private static Dictionary<T, string> DeclaredLabels<T>()
            where T : unmanaged, Enum
        {
            Dictionary<T, string> labels = new();
            FieldInfo[] fields = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static);
            Array.Sort(fields, (left, right) => left.MetadataToken.CompareTo(right.MetadataToken));
            foreach (FieldInfo field in fields)
            {
                string label = field.GetCustomAttribute<EnumDisplayNameAttribute>()?.DisplayName;
                if (label != null)
                {
                    labels.TryAdd((T)field.GetValue(null), label);
                }
            }
            foreach (FieldInfo field in fields)
            {
                labels.TryAdd((T)field.GetValue(null), field.Name);
            }
            return labels;
        }

        private static void VerifyParity<T>(Type helpers, bool generatedFirst, bool reversed)
            where T : unmanaged, Enum
        {
            Func<T, string> generatedName = Bind<T>(helpers, "ToCachedName");
            Func<T, string> generatedDisplay = Bind<T>(helpers, "ToDisplayName");
            Func<T, string>[] names = { generatedName, EnumNameCache<T>.ToCachedName };
            Func<T, string>[] displays =
            {
                generatedDisplay,
                EnumDisplayNameCache<T>.ToDisplayName,
            };
            DeclaredLookup<T>[] lookups =
            {
                BindDeclaredLookup<T>(helpers),
                EnumExtensions.TryGetDeclaredDisplayName,
            };
            if (!generatedFirst)
            {
                Array.Reverse(lookups);
                Array.Reverse(names);
                Array.Reverse(displays);
            }

            Dictionary<T, string> labels = DeclaredLabels<T>();
            List<T> samples = Samples<T>();
            if (reversed)
            {
                samples.Reverse();
            }

            for (int pass = 0; pass < 2; ++pass)
            {
                foreach (T value in samples)
                {
                    string runtime = value.ToString("G");
                    foreach (Func<T, string> name in names)
                    {
                        Assert.That(name(value), Is.EqualTo(runtime), "name of " + runtime);
                    }
                    Assert.That(
                        EnumNameCache<T>.TryParseWithFallback(runtime.AsSpan(), out T restored),
                        Is.True,
                        runtime
                    );
                    Assert.That(restored, Is.EqualTo(value), runtime);

                    // The second lookup follows a call that may have cached a composed label.
                    VerifyDeclared(lookups, labels, value);
                    string display = displays[0](value);
                    VerifyDeclared(lookups, labels, value);
                    Assert.That(displays[1](value), Is.EqualTo(display), "label of " + runtime);
                    if (labels.TryGetValue(value, out string label))
                    {
                        Assert.That(display, Is.EqualTo(label), "declared label of " + runtime);
                    }
                    else if (!typeof(T).IsDefined(typeof(FlagsAttribute), false))
                    {
                        Assert.That(display, Is.EqualTo(runtime));
                    }
                }
            }

            foreach (string name in Enum.GetNames(typeof(T)))
            {
                Assert.That(EnumNameCache<T>.TryParse(name.AsSpan(), out T parsed), Is.True, name);
                Assert.That(parsed, Is.EqualTo((T)Enum.Parse(typeof(T), name)), name);
            }
        }

        private static void VerifyDisplay<T>(Type helpers, ulong bits, string expected)
            where T : unmanaged, Enum
        {
            T value = FromBits<T>(bits);
            Assert.That(EnumDisplayNameCache<T>.ToDisplayName(value), Is.EqualTo(expected));
            Assert.That(Bind<T>(helpers, "ToDisplayName")(value), Is.EqualTo(expected));
        }

        private static void CollectDisplays<T>(Type helpers, List<string> displays)
            where T : unmanaged, Enum
        {
            Func<T, string> generated = Bind<T>(helpers, "ToDisplayName");
            for (ulong bits = 0; bits < 8; ++bits)
            {
                displays.Add(EnumDisplayNameCache<T>.ToDisplayName(FromBits<T>(bits)));
                displays.Add(generated(FromBits<T>(bits)));
            }
        }

        [TestCaseSource(nameof(Shapes))]
        public void GenericGeneratedAndRuntimeResultsAgree(string declaration)
        {
            byte[] image = Compile(declaration);
            Run(image, new ParityProbe(generatedFirst: true, reversed: false));
            Run(image, new ParityProbe(generatedFirst: true, reversed: true));
            Run(image, new ParityProbe(generatedFirst: false, reversed: false));
            Run(image, new ParityProbe(generatedFirst: false, reversed: true));
        }

        [TestCase("None = 0, Low = 3, High = 6", 7UL, "Low, High")]
        [TestCase("None = 0, Use = 2, Walk = 1", 3UL, "Use, Walk")]
        [TestCase("None = 0, [EnumDisplayName(\"Use\")] Use = 2, Walk = 1", 3UL, "Use, Walk")]
        [TestCase("None = 0, A = 1, B = 2, ABC = 7, D = 8, CD = 12", 15UL, "ABC, D")]
        [TestCase("None = 0, A = 1, B = 2, AB = 3", 3UL, "AB")]
        [TestCase("None = 0, A = 1, B = 2", 0UL, "None")]
        [TestCase("A = 1, B = 2", 0UL, "0")]
        [TestCase("None = 0, A = 1, B = 2", 5UL, "5")]
        [TestCase(ZeroAliasedFlags, 0UL, "None")]
        [TestCase(ZeroAliasedFlags, 1UL, "A")]
        [TestCase(ZeroAliasedFlags, 3UL, "A, B")]
        [TestCase(ZeroAliasedFlags + ", More = 512", 513UL, "A, More")]
        [TestCase(AliasedFlags, 1UL, "Go")]
        [TestCase(AliasedFlags, 5UL, "Go, Wait")]
        [TestCase(AliasedFlags + ", Another = 512", 1UL, "Go")]
        [TestCase(AliasedFlags + ", Another = 512", 5UL, "Go, Wait")]
        [TestCase(ReversedAliasedFlags, 1UL, "Sprint")]
        [TestCase(ReversedAliasedFlags, 5UL, "Wait, Sprint")]
        [TestCase(ReversedAliasedFlags + ", Another = 512", 5UL, "Wait, Sprint")]
        [TestCase(PartlyLabelledFlags, 5UL, "Sprint, Wait")]
        [TestCase(PartlyLabelledFlags + ", Another = 512", 5UL, "Sprint, Wait")]
        public void FlagsLabelsUseExactMembersThenDeclaredCovers(
            string members,
            ulong value,
            string expected
        )
        {
            Run(Compile("[Flags] enum E { " + members + " }"), new DisplayProbe(value, expected));
        }

        [TestCase("Old = 1, [EnumDisplayName(\"Nice\")] New = 1", 1UL, "Nice")]
        [TestCase("[EnumDisplayName(\"Nice\")] New = 1, Old = 1", 1UL, "Nice")]
        [TestCase("Old = 1, New = 1", 1UL, "Old")]
        [TestCase("New = 1, Old = 1", 1UL, "New")]
        [TestCase(
            "Old = 1, [EnumDisplayName(\"Go\")] Walk = 1, [EnumDisplayName(\"Sprint\")] Run = 1",
            1UL,
            "Go"
        )]
        [TestCase(
            "[EnumDisplayName(\"Sprint\")] Run = 1, [EnumDisplayName(\"Go\")] Walk = 1, Old = 1",
            1UL,
            "Sprint"
        )]
        [TestCase(
            "[EnumDisplayName(null)] Old = 1, [EnumDisplayName(\"Nice\")] New = 1",
            1UL,
            "Nice"
        )]
        [TestCase("[EnumDisplayName(null)] Old = 1, New = 1", 1UL, "Old")]
        [TestCase("Old = 1, [EnumDisplayName(null)] New = 1", 1UL, "Old")]
        [TestCase("Old = 1, [EnumDisplayName(\"\")] New = 1", 1UL, "")]
        [TestCase("Off = 0, [EnumDisplayName(\"Nothing\")] Zero = 0, New = 1", 0UL, "Nothing")]
        public void AnAuthoredLabelWinsOverUnlabelledAliases(
            string members,
            ulong value,
            string expected
        )
        {
            foreach (string prefix in new[] { "enum E { ", "[Flags] enum E { " })
            {
                foreach (string suffix in new[] { ", Wait = 4 }", ", Wait = 4, Far = 512 }" })
                {
                    byte[] image = Compile(prefix + members + suffix);
                    Run(image, new DisplayProbe(value, expected));
                    if (prefix.StartsWith("[Flags]", StringComparison.Ordinal) && value != 0)
                    {
                        Run(image, new DisplayProbe(value | 4, expected + ", Wait"));
                    }
                }
            }
        }

        [TestCase(AliasedFlags, "int", "int")]
        [TestCase(ReversedAliasedFlags, "int", "int")]
        [TestCase(PartlyLabelledFlags, "int", "int")]
        [TestCase(ZeroAliasedFlags, "int", "int")]
        [TestCase(AliasedFlags, "sbyte", "short")]
        [TestCase(ReversedAliasedFlags, "long", "long")]
        [TestCase(PartlyLabelledFlags, "ulong", "ulong")]
        public void AnUnrelatedMemberDoesNotChangeLabels(
            string members,
            string smallType,
            string wideType
        )
        {
            List<string> small = new();
            List<string> wide = new();
            Run(
                Compile("[Flags] enum E : " + smallType + " { " + members + " }"),
                new CollectProbe(small)
            );
            Run(
                Compile("[Flags] enum E : " + wideType + " { " + members + ", Another = 512 }"),
                new CollectProbe(wide)
            );
            Assert.That(small, Is.Not.Empty);
            Assert.That(wide, Is.EqualTo(small));
        }

        private sealed class ParityProbe : IEnumProbe
        {
            private readonly bool _generatedFirst;
            private readonly bool _reversed;

            public ParityProbe(bool generatedFirst, bool reversed)
            {
                _generatedFirst = generatedFirst;
                _reversed = reversed;
            }

            public void Run<T>(Type helpers)
                where T : unmanaged, Enum
            {
                VerifyParity<T>(helpers, _generatedFirst, _reversed);
            }
        }

        private sealed class DisplayProbe : IEnumProbe
        {
            private readonly ulong _bits;
            private readonly string _expected;

            public DisplayProbe(ulong bits, string expected)
            {
                _bits = bits;
                _expected = expected;
            }

            public void Run<T>(Type helpers)
                where T : unmanaged, Enum
            {
                VerifyDisplay<T>(helpers, _bits, _expected);
            }
        }

        private sealed class CollectProbe : IEnumProbe
        {
            private readonly List<string> _displays;

            public CollectProbe(List<string> displays)
            {
                _displays = displays;
            }

            public void Run<T>(Type helpers)
                where T : unmanaged, Enum
            {
                CollectDisplays<T>(helpers, _displays);
            }
        }
    }
}
