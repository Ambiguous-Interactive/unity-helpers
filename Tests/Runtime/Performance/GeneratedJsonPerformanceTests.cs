// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Performance
{
    using System;
    using System.Buffers;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Text;
    using System.Text.Json;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>
    /// Compares the generated code of a <c>[WJsonContract]</c> type with System.Text.Json's reflection.
    /// </summary>
    /// <remarks>
    /// Both sides use the same type and the package's own options. The reference calls
    /// <see cref="JsonSerializer"/> directly, so it does not pay for the checks and the buffer copy
    /// inside <see cref="Serializer"/>. This fixture reports; it does not gate.
    /// </remarks>
    [TestFixture]
    // The reflection baseline needs a List<int> converter missing on older IL2CPP players.
    [SkipUnderIL2CPP(RunsOnUnity2022 = true)]
    [Category("Performance")]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class GeneratedJsonPerformanceTests
    {
        private const int BenchmarkTimeoutMilliseconds = 600_000;
        private const int MeasurementBatches = 5;
        private const int SmallAbilityCount = 4;
        private const int LargeAbilityCount = 256;
        private const int SmallIterations = 20_000;
        private const int LargeIterations = 4_000;
        private const int AbilityStep = 7919;
        private const int AbilityIdBound = 4096;

        private static readonly int[] AbilityCounts = { SmallAbilityCount, LargeAbilityCount };

        private static readonly bool[] FastOptionChoices = { false, true };

        // Every measured loop writes it, so that no loop is dead code.
        private static int _sink;

        private static double Measure(Func<int> operation, int iterations)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            int accumulated = 0;
            for (int index = 0; index < iterations; ++index)
            {
                accumulated += operation();
            }

            stopwatch.Stop();
            _sink = accumulated;
            double seconds = stopwatch.Elapsed.TotalSeconds;
            return seconds <= 0 ? 0 : iterations / seconds;
        }

        private static void Report(
            string workload,
            Func<int> reference,
            Func<int> subject,
            int iterations
        )
        {
            // Neither side may pay for its first calls inside a measured slot.
            Measure(reference, iterations);
            Measure(subject, iterations);
            PairedMeasurement measurement = BenchmarkProtocol.MeasurePaired(
                () => Measure(reference, iterations),
                () => Measure(subject, iterations),
                MeasurementBatches
            );
            string stability = measurement.IsStable(BenchmarkProtocol.DefaultSpreadLimit)
                ? "stable"
                : "unstable";
            UnityEngine.Debug.Log(
                $"| {workload} | {measurement.Ratio:F2} | {measurement.ReferenceSpread:F4} | "
                    + $"{measurement.SubjectSpread:F4} | {stability} |"
            );
        }

        private static GeneratedJsonSave Create(int abilityCount)
        {
            List<int> abilities = new List<int>(abilityCount);
            for (int index = 0; index < abilityCount; ++index)
            {
                abilities.Add(index * AbilityStep % AbilityIdBound);
            }

            return new GeneratedJsonSave
            {
                Level = 47,
                Health = 82.5f,
                TutorialComplete = true,
                DisplayName = "Wanderer of the Ninth Vault",
                Day = DayOfWeek.Thursday,
                Position = new Vector3(128.25f, -14.5f, 903.125f),
                UnlockedAbilities = abilities,
                PlayTimeSeconds = 372_845L,
                Currency = 15_320,
                Equipped = new GeneratedJsonItem
                {
                    ItemId = "weapon.spear.frost",
                    Quantity = 1,
                    Durability = 0.734f,
                },
            };
        }

        private static void Compare(bool fast, int abilityCount)
        {
            JsonSerializerOptions options = fast
                ? Serializer.CreateFastJsonOptions()
                : Serializer.CreateNormalJsonOptions();
            GeneratedJsonSave save = Create(abilityCount);
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(save, options);
            Assert.IsTrue(Serializer.IsJsonGenerated<GeneratedJsonSave>(options));
            Assert.AreEqual(
                Encoding.UTF8.GetString(payload),
                Encoding.UTF8.GetString(
                    fast ? Serializer.JsonSerializeFast(save) : Serializer.JsonSerialize(save)
                )
            );

            ArrayBufferWriter<byte> output = new ArrayBufferWriter<byte>(payload.Length * 2);
            Utf8JsonWriter writer = new Utf8JsonWriter(output);
            byte[] buffer = new byte[payload.Length * 2];
            string label =
                (fast ? "Fast" : "Normal")
                + (abilityCount <= SmallAbilityCount ? " {0} small" : " {0} large");
            int iterations = abilityCount <= SmallAbilityCount ? SmallIterations : LargeIterations;

            Report(
                string.Format(label, "read"),
                () => JsonSerializer.Deserialize<GeneratedJsonSave>(payload, options).Level,
                fast
                    ? () => Serializer.JsonDeserializeFast<GeneratedJsonSave>(payload).Level
                    : () => Serializer.JsonDeserialize<GeneratedJsonSave>(payload).Level,
                iterations
            );
            Report(
                string.Format(label, "write"),
                () =>
                {
                    output.Clear();
                    writer.Reset();
                    JsonSerializer.Serialize(writer, save, options);
                    return output.WrittenCount;
                },
                fast
                    ? () => Serializer.JsonSerializeFast(save, ref buffer)
                    : () => Serializer.JsonSerialize(save, ref buffer),
                iterations
            );
            writer.Dispose();
        }

        [Test]
        [Timeout(BenchmarkTimeoutMilliseconds)]
        public void GeneratedCodeComparedAgainstReflection()
        {
            UnityEngine.Debug.Log(
                "| Workload | Ratio | Reference spread | Subject spread | Stability |"
            );
            foreach (bool fast in FastOptionChoices)
            {
                foreach (int abilityCount in AbilityCounts)
                {
                    Compare(fast, abilityCount);
                }
            }
        }
    }
}
