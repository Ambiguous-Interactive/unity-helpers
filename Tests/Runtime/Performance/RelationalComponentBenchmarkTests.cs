// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Performance
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [Category("Performance")]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class RelationalComponentBenchmarkTests : CommonTestBase
    {
        private const int NumIterations = 10_000;

        private const string DocumentPath =
            "Tests/PerformanceEvidence/relational-components-performance.md";
        private const string SectionPrefix = "RELATIONAL_COMPONENTS_";

        // Provide ample room for the per-scenario 1s timers plus GC/setup overhead.
        private const int BenchmarkTimeoutMilliseconds = 120_000;

        private static readonly TimeSpan BenchmarkDuration = TimeSpan.FromSeconds(1);

        private static readonly Func<
            RelationalComponentBenchmarkTests,
            ScenarioResult
        >[] ScenarioFactories =
        {
            test => test.RunParentSingleScenario(),
            test => test.RunParentArrayScenario(),
            test => test.RunParentListScenario(),
            test => test.RunParentHashSetScenario(),
            test => test.RunChildSingleScenario(),
            test => test.RunChildArrayScenario(),
            test => test.RunChildListScenario(),
            test => test.RunChildHashSetScenario(),
            test => test.RunSiblingSingleScenario(),
            test => test.RunSiblingArrayScenario(),
            test => test.RunSiblingListScenario(),
            test => test.RunSiblingHashSetScenario(),
        };

        private static ScenarioResult ExecuteScenario(
            string label,
            Action relationalAction,
            Action manualAction
        )
        {
            if (relationalAction == null)
            {
                throw new ArgumentNullException(nameof(relationalAction));
            }

            if (manualAction == null)
            {
                throw new ArgumentNullException(nameof(manualAction));
            }

            Prewarm(relationalAction);
            Prewarm(manualAction);

            BenchmarkMetrics relationalMetrics = Measure(relationalAction);
            BenchmarkMetrics manualMetrics = Measure(manualAction);

            return new ScenarioResult(label, relationalMetrics, manualMetrics);
        }

        private static void Prewarm(Action action)
        {
            for (int i = 0; i < 10; ++i)
            {
                action();
            }
        }

        private static BenchmarkMetrics Measure(Action action)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Stopwatch stopwatch = Stopwatch.StartNew();

            int iterations = 0;
            do
            {
                for (int i = 0; i < NumIterations; ++i)
                {
                    action();
                    ++iterations;
                }
            } while (stopwatch.Elapsed < BenchmarkDuration);

            stopwatch.Stop();
            double opsPerSecond = iterations / stopwatch.Elapsed.TotalSeconds;
            return new BenchmarkMetrics(opsPerSecond, iterations, stopwatch.Elapsed);
        }

        private static string FormatOpsRow(ScenarioResult result)
        {
            string ratio =
                0d < result.Manual.OpsPerSecond
                    ? (result.Relational.OpsPerSecond / result.Manual.OpsPerSecond).ToString(
                        "0.00",
                        CultureInfo.InvariantCulture
                    ) + "x"
                    : "n/a";

            return "    <tr><td align=\"left\">"
                + result.Label
                + "</td><td align=\"right\">"
                + FormatOps(result.Relational.OpsPerSecond)
                + "</td><td align=\"right\">"
                + FormatOps(result.Manual.OpsPerSecond)
                + "</td><td align=\"right\">"
                + ratio
                + "</td><td align=\"right\">"
                + result.Relational.Iterations.ToString("N0", CultureInfo.InvariantCulture)
                + "</td></tr>";
        }

        private static string FormatOps(double value)
        {
            if (1000d <= value)
            {
                return value.ToString("N0", CultureInfo.InvariantCulture);
            }

            if (100d <= value)
            {
                return value.ToString("N1", CultureInfo.InvariantCulture);
            }

            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static void AddSiblingColliders(GameObject host, int count)
        {
            for (int i = 0; i < count; ++i)
            {
                host.AddComponent<BoxCollider>();
            }
        }

        private static string GetOperatingSystemToken()
        {
            RuntimePlatform platform = Application.platform;
            switch (platform)
            {
                case RuntimePlatform.WindowsEditor:
                case RuntimePlatform.WindowsPlayer:
                case RuntimePlatform.WindowsServer:
                    return "WINDOWS";
                case RuntimePlatform.OSXEditor:
                case RuntimePlatform.OSXPlayer:
                    return "MACOS";
                case RuntimePlatform.LinuxEditor:
                case RuntimePlatform.LinuxPlayer:
                case RuntimePlatform.LinuxServer:
                    return "LINUX";
                default:
                    return "OTHER";
            }
        }

        [Test]
        [Timeout(BenchmarkTimeoutMilliseconds)]
        public void Benchmark()
        {
            List<ScenarioResult> results = new();
            foreach (
                Func<RelationalComponentBenchmarkTests, ScenarioResult> factory in ScenarioFactories
            )
            {
                ScenarioResult result = factory(this);
                results.Add(result);
            }

            string opsHeader =
                "| Scenario | Relational Ops/s | Manual Ops/s | Rel/Manual | Iterations |";
            string opsDivider = "| --- | ---: | ---: | ---: | ---: |";

            UnityEngine.Debug.Log("### Relational Component Assignment Benchmarks");
            UnityEngine.Debug.Log(opsHeader);
            UnityEngine.Debug.Log(opsDivider);

            List<string> sectionLines = new()
            {
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Last updated {0:yyyy-MM-dd HH:mm} UTC on {1}.",
                    DateTime.UtcNow,
                    SystemInfo.operatingSystem
                ),
                string.Empty,
                "Numbers capture repeated `Assign*Components` calls for one second per scenario.",
                "Higher operations per second are better.",
                string.Empty,
                "### Operations per second (higher is better)",
                "<table data-sortable>",
                "  <thead>",
                "    <tr>",
                "      <th align=\"left\">Scenario</th>",
                "      <th align=\"right\">Relational Ops/s</th>",
                "      <th align=\"right\">Manual Ops/s</th>",
                "      <th align=\"right\">Rel/Manual</th>",
                "      <th align=\"right\">Iterations</th>",
                "    </tr>",
                "  </thead>",
                "  <tbody>",
            };

            foreach (ScenarioResult result in results)
            {
                string opsRow = FormatOpsRow(result);
                UnityEngine.Debug.Log(opsRow);
                sectionLines.Add(opsRow);
            }

            sectionLines.Add("  </tbody>");
            sectionLines.Add("</table>");
            sectionLines.Add(string.Empty);

            string sectionName = SectionPrefix + GetOperatingSystemToken();
            BenchmarkReadmeUpdater.UpdateSection(sectionName, sectionLines, DocumentPath);
        }

        private ScenarioResult RunParentSingleScenario()
        {
            GameObject root = CreateGameObject("ParentSingleRoot");
            root.AddComponent<BoxCollider>();

            GameObject child = CreateGameObject("ParentSingleChild");
            child.transform.SetParent(root.transform, false);

            ParentSingleRelational relational = child.AddComponent<ParentSingleRelational>();
            ParentSingleManual manual = child.AddComponent<ParentSingleManual>();

            ScenarioResult result = ExecuteScenario(
                "Parent - Single",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunParentArrayScenario()
        {
            GameObject grandParent = CreateGameObject("ParentArrayGrand");
            grandParent.AddComponent<BoxCollider>();

            GameObject parent = CreateGameObject("ParentArrayParent");
            parent.transform.SetParent(grandParent.transform, false);
            parent.AddComponent<BoxCollider>();

            GameObject child = CreateGameObject("ParentArrayChild");
            child.transform.SetParent(parent.transform, false);

            ParentArrayRelational relational = child.AddComponent<ParentArrayRelational>();
            ParentArrayManual manual = child.AddComponent<ParentArrayManual>();

            ScenarioResult result = ExecuteScenario(
                "Parent - Array",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunParentListScenario()
        {
            GameObject grandParent = CreateGameObject("ParentListGrand");
            grandParent.AddComponent<BoxCollider>();

            GameObject parent = CreateGameObject("ParentListParent");
            parent.transform.SetParent(grandParent.transform, false);
            parent.AddComponent<BoxCollider>();

            GameObject child = CreateGameObject("ParentListChild");
            child.transform.SetParent(parent.transform, false);

            ParentListRelational relational = child.AddComponent<ParentListRelational>();
            ParentListManual manual = child.AddComponent<ParentListManual>();

            ScenarioResult result = ExecuteScenario(
                "Parent - List",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunParentHashSetScenario()
        {
            GameObject grandParent = CreateGameObject("ParentHashGrand");
            grandParent.AddComponent<BoxCollider>();

            GameObject parent = CreateGameObject("ParentHashParent");
            parent.transform.SetParent(grandParent.transform, false);
            parent.AddComponent<BoxCollider>();

            GameObject child = CreateGameObject("ParentHashChild");
            child.transform.SetParent(parent.transform, false);

            ParentHashSetRelational relational = child.AddComponent<ParentHashSetRelational>();
            ParentHashSetManual manual = child.AddComponent<ParentHashSetManual>();

            ScenarioResult result = ExecuteScenario(
                "Parent - HashSet",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunChildSingleScenario()
        {
            GameObject parent = CreateGameObject("ChildSingleParent");

            ChildSingleRelational relational = parent.AddComponent<ChildSingleRelational>();
            ChildSingleManual manual = parent.AddComponent<ChildSingleManual>();

            GameObject child = CreateGameObject("ChildSingleChild");
            child.AddComponent<BoxCollider>();
            child.transform.SetParent(parent.transform, false);

            ScenarioResult result = ExecuteScenario(
                "Child - Single",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunChildArrayScenario()
        {
            GameObject parent = CreateGameObject("ChildArrayParent");

            ChildArrayRelational relational = parent.AddComponent<ChildArrayRelational>();
            ChildArrayManual manual = parent.AddComponent<ChildArrayManual>();

            CreateChildColliders(parent, 6);

            ScenarioResult result = ExecuteScenario(
                "Child - Array",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunChildListScenario()
        {
            GameObject parent = CreateGameObject("ChildListParent");

            ChildListRelational relational = parent.AddComponent<ChildListRelational>();
            ChildListManual manual = parent.AddComponent<ChildListManual>();

            CreateChildColliders(parent, 8);

            ScenarioResult result = ExecuteScenario(
                "Child - List",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunChildHashSetScenario()
        {
            GameObject parent = CreateGameObject("ChildHashParent");

            ChildHashSetRelational relational = parent.AddComponent<ChildHashSetRelational>();
            ChildHashSetManual manual = parent.AddComponent<ChildHashSetManual>();

            CreateChildColliders(parent, 8);

            ScenarioResult result = ExecuteScenario(
                "Child - HashSet",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunSiblingSingleScenario()
        {
            GameObject host = CreateGameObject("SiblingSingleHost");

            SiblingSingleRelational relational = host.AddComponent<SiblingSingleRelational>();
            SiblingSingleManual manual = host.AddComponent<SiblingSingleManual>();

            host.AddComponent<BoxCollider>();

            ScenarioResult result = ExecuteScenario(
                "Sibling - Single",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunSiblingArrayScenario()
        {
            GameObject host = CreateGameObject("SiblingArrayHost");

            SiblingArrayRelational relational = host.AddComponent<SiblingArrayRelational>();
            SiblingArrayManual manual = host.AddComponent<SiblingArrayManual>();

            AddSiblingColliders(host, 6);

            ScenarioResult result = ExecuteScenario(
                "Sibling - Array",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunSiblingListScenario()
        {
            GameObject host = CreateGameObject("SiblingListHost");

            SiblingListRelational relational = host.AddComponent<SiblingListRelational>();
            SiblingListManual manual = host.AddComponent<SiblingListManual>();

            AddSiblingColliders(host, 8);

            ScenarioResult result = ExecuteScenario(
                "Sibling - List",
                () => relational.Assign(),
                () => manual.Assign()
            );

            return result;
        }

        private ScenarioResult RunSiblingHashSetScenario()
        {
            GameObject host = CreateGameObject("SiblingHashHost");

            SiblingHashSetRelational relational = host.AddComponent<SiblingHashSetRelational>();
            SiblingHashSetManual manual = host.AddComponent<SiblingHashSetManual>();

            AddSiblingColliders(host, 8);

            ScenarioResult result = ExecuteScenario(
                "Sibling - HashSet",
                () => relational.Assign(),
                () => manual.Assign()
            );
            return result;
        }

        private GameObject CreateGameObject(string name)
        {
            return Track(new GameObject(name));
        }

        private void CreateChildColliders(GameObject parent, int count)
        {
            for (int i = 0; i < count; ++i)
            {
                GameObject child = CreateGameObject($"Child_{i}");
                child.AddComponent<BoxCollider>();
                child.transform.SetParent(parent.transform, false);
            }
        }

        private readonly struct ScenarioResult
        {
            public string Label { get; }

            public BenchmarkMetrics Relational { get; }

            public BenchmarkMetrics Manual { get; }

            public ScenarioResult(
                string label,
                BenchmarkMetrics relational,
                BenchmarkMetrics manual
            )
            {
                Label = label;
                Relational = relational;
                Manual = manual;
            }
        }

        private readonly struct BenchmarkMetrics
        {
            public double OpsPerSecond { get; }

            public int Iterations { get; }

            public TimeSpan Elapsed { get; }

            public BenchmarkMetrics(double opsPerSecond, int iterations, TimeSpan elapsed)
            {
                OpsPerSecond = opsPerSecond;
                Iterations = iterations;
                Elapsed = elapsed;
            }
        }
    }
}
