// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;
    using NUnit.Framework;
#if UNITY_EDITOR
    using WallstopStudios.UnityHelpers.Editor.Tools;
    using ThreadAllocationCounter = WallstopStudios.UnityHelpers.Tests.Core.ThreadAllocationCounter;
#endif

#if UNITY_EDITOR
    [TestFixture]
    public sealed class AnalyzerPolicyExampleSemanticTests
    {
        private const string BooleanBitwiseDiagnosticId = "WUH026";

        private const string Imports =
            @"using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Concurrent;
using NUnit.Framework;
using UnityEngine;
using WallstopStudios.UnityHelpers.Tags;
using WallstopStudios.UnityHelpers.Utils;
using WallstopStudios.UnityHelpers.Core.Random;";

        private const string Surroundings =
            @"
public class Item { public void Refresh() { } }
public class Value { }
[Serializable] public class SerializableDictionary<K, V> { public V[] values; }
[Serializable] public class SerializableList<T> { public List<T> values; }
namespace UnityEngine {
    public class Object {
        public static bool operator ==(Object a, Object b) { return ReferenceEquals(a, b); }
        public static bool operator !=(Object a, Object b) { return !ReferenceEquals(a, b); }
        public override bool Equals(object other) { return base.Equals(other); }
        public override int GetHashCode() { return base.GetHashCode(); }
    }
    public class GameObject : Object {
        public void SetActive(bool active) { }
        public WallstopStudios.UnityHelpers.Tags.EffectHandle? ApplyEffect(Item effect) { return null; }
    }
    public class Component : Object {
        public GameObject gameObject;
        public T GetComponent<T>() where T : Component { return null; }
        public bool TryGetComponent<T>(out T value) where T : Component { value = null; return false; }
        public bool HasComponent<T>() where T : Component { return false; }
    }
    public class MonoBehaviour : Component {
        protected virtual void OnDestroy() { }
        public Coroutine StartCoroutine(IEnumerator routine) { return null; }
    }
    public class SpriteRenderer : Component { }
    public class Coroutine { }
    public sealed class WaitForEndOfFrame { }
    public sealed class WaitForSeconds { public WaitForSeconds(float seconds) { } }
    public sealed class SerializeField : Attribute { }
    public static class Random { public static float Range(float min, float max) { return min; } }
}
namespace WallstopStudios.UnityHelpers.Tags { public struct EffectHandle { } }
namespace WallstopStudios.UnityHelpers.Utils {
    public readonly struct DisposableScope : IDisposable {
        public static DisposableScope Create(Action cleanup) { return default; }
        public void Dispose() { }
    }
    public sealed class SerializedStringComparer : IEqualityComparer<string> {
        public enum StringCompareMode { Ordinal, OrdinalIgnoreCase }
        public StringCompareMode compareMode;
        public bool Equals(string a, string b) { return string.Equals(a, b, StringComparison.Ordinal); }
        public int GetHashCode(string value) { return value.GetHashCode(); }
        public IEqualityComparer<string> Freeze() { return StringComparer.Ordinal; }
    }
}
namespace WallstopStudios.UnityHelpers.Core.Random {
    public interface IRandom { float NextFloat(float min, float max); }
    public sealed class PcgRandom : IRandom {
        public PcgRandom(long seed) { }
        public float NextFloat(float min, float max) { return min; }
    }
}";

        private static IEnumerable<TestCaseData> Cases()
        {
            for (int number = 1; number <= 38; ++number)
            {
                string id = $"WUH{number:000}";
                yield return new TestCaseData(id).SetName(id + "ExamplesMatchTheActualDiagnostic");
            }
        }

        private static DiagnosticAnalyzer AnalyzerFor(string id)
        {
            switch (id)
            {
                case "WUH001":
                    return new CacheFactoryAnalyzer();
                case "WUH002":
                    return new NestedCollectionAnalyzer();
                case "WUH003":
                case "WUH004":
                    return new UnityObjectNullAnalyzer();
                case "WUH005":
                    return new UnityRandomAnalyzer();
                case "WUH006":
                case "WUH007":
                case "WUH034":
                case "WUH035":
                    return new DiscardedHandleAnalyzer();
                case "WUH036":
                    return new IteratorPumpAnalyzer();
                case "WUH037":
                case "WUH038":
                    return new IteratorWaitAnalyzer();
                case "WUH008":
                    return new UntestedTryOutAnalyzer();
                case "WUH009":
                    return new TeardownBaseCallAnalyzer();
                case "WUH010":
                    return new DictionaryIndexerAnalyzer();
                case "WUH011":
                    return new SerializedStringComparerMutationAnalyzer();
                case "WUH012":
                    return new SerializedRowDereferenceAnalyzer();
                case "WUH013":
                    return new CountingLoopAnalyzer();
                case "WUH014":
                    return new DisposableStructAssignmentAnalyzer();
                case "WUH015":
                    return new UnityLifecycleAnalyzer();
                case "WUH016":
                    return new UnityMessageInheritanceAnalyzer();
                case "WUH017":
                    return new GetComponentNullComparisonAnalyzer();
                case "WUH018":
                    return new StringEqualityAnalyzer();
                case "WUH019":
                    return new LoopBoundAnalyzer();
                case "WUH020":
                    return new HardCollectionReadAnalyzer();
                case "WUH021":
                    return new RepeatedCollectionCountAnalyzer();
                case "WUH022":
                    return new DisposableStructBoxingAnalyzer();
                case "WUH023":
                    return new PublicStructEqualityAnalyzer();
                case BooleanBitwiseDiagnosticId:
                    return new BooleanBitwiseAnalyzer();
                case "WUH028":
                    return new RedundantPooledClearAnalyzer();
                case "WUH029":
                    return new MemberOrderAnalyzer();
                case "WUH030":
                    return new StringComparisonPolicyAnalyzer();
                case "WUH031":
                    return new EditorOnlyNamespaceAnalyzer();
                case "WUH032":
                    return new SystemLinqImportAnalyzer();
                case "WUH033":
                    return new ManualCopyLoopAnalyzer();
                case "WUH027":
                    return new RedundantCallerNameAnalyzer();
                case "WUH025":
                    return new RelationalFieldAnalyzer();
                case "WUH024":
                    return new EnumHelperAnalyzer();
                default:
                    Assert.Fail("Unmapped diagnostic " + id);
                    return null;
            }
        }

        private static string SourceFor(string id, string code)
        {
            if (string.Equals(id, "WUH031", StringComparison.Ordinal))
            {
                return code
                    + "\nnamespace WallstopStudios.UnityHelpers.Core.Attributes { public sealed class EditorOnlyTypeAttribute : System.Attribute { } }"
                    + " namespace WallstopStudios.UnityHelpers.Editor.Sprites { [WallstopStudios.UnityHelpers.Core.Attributes.EditorOnlyType] public static class AnimatedSpriteFrames { } }";
            }
            if (
                string.Equals(id, "WUH029", StringComparison.Ordinal)
                || string.Equals(id, "WUH032", StringComparison.Ordinal)
                || string.Equals(id, "WUH033", StringComparison.Ordinal)
            )
            {
                return code;
            }
            if (
                string.Equals(id, "WUH028", StringComparison.Ordinal)
                || string.Equals(id, "WUH034", StringComparison.Ordinal)
            )
            {
                return "using System.Collections.Generic; using WallstopStudios.UnityHelpers.Utils; public class Subject { public void Run() { "
                    + code
                    + " } } "
                    + RedundantPooledClearAnalyzerTests.PoolDeclarations;
            }
            if (string.Equals(id, "WUH027", StringComparison.Ordinal))
            {
                return "using System.Runtime.CompilerServices; public class Subject { private void Log(int value, [CallerMemberName] string caller = null) {} public void Run() { "
                    + code
                    + " } }";
            }
            if (string.Equals(id, "WUH023", StringComparison.Ordinal))
            {
                return "using System;\n" + code;
            }
            if (string.Equals(id, "WUH024", StringComparison.Ordinal))
            {
                return "using System; namespace WallstopStudios.UnityHelpers.Core.Extension { public static class EnumExtensions { public static bool HasFlagNoAlloc<T>(this T value, T flag) where T : unmanaged, Enum { return value.HasFlag(flag); } } } public class Subject { public void Run() { "
                    + code
                    + " } }";
            }
            if (string.Equals(id, "WUH025", StringComparison.Ordinal))
            {
                return "using UnityEngine; using WallstopStudios.UnityHelpers.Core.Attributes; namespace UnityEngine { public class Object {} public class Component : Object {} public class Transform : Component {} } namespace WallstopStudios.UnityHelpers.Core.Attributes { [System.AttributeUsage(System.AttributeTargets.Field)] public abstract class BaseRelationalComponentAttribute : System.Attribute {} public sealed class ChildComponentAttribute : BaseRelationalComponentAttribute {} } public class Subject { "
                    + code
                    + " }";
            }
            if (string.Equals(id, BooleanBitwiseDiagnosticId, StringComparison.Ordinal))
            {
                return "public class Subject { bool Touch() { return true; } public void Run() { "
                    + code
                    + " } }";
            }
            string fields = string.Empty;
            string members = string.Empty;
            string body = code;
            switch (id)
            {
                case "WUH001":
                    fields =
                        "private ConcurrentDictionary<string, Value> cache = new(); private string key; private static Value CreateValue(string key) { return new Value(); }";
                    if (code.StartsWith("private static", StringComparison.Ordinal))
                    {
                        int split = code.IndexOf(';');
                        members = code.Substring(0, split + 1);
                        body = code.Substring(split + 1);
                    }
                    body = "private Value Run() { " + body + " }";
                    break;
                case "WUH002":
                case "WUH009":
                case "WUH015":
                    members = code;
                    body = string.Empty;
                    break;
                case "WUH003":
                case "WUH004":
                    fields = "private Component component;";
                    break;
                case "WUH005":
                    if (code.StartsWith("private readonly", StringComparison.Ordinal))
                    {
                        int split = code.IndexOf(';');
                        members = code.Substring(0, split + 1);
                        body = code.Substring(split + 1);
                    }
                    break;
                case "WUH006":
                    fields =
                        "private GameObject player; private Item immobilize; private EffectHandle? immobilizeHandle;";
                    break;
                case "WUH007":
                case "WUH035":
                    fields =
                        "private Coroutine refreshRoutine; private IEnumerator RefreshRoutine() { yield break; }";
                    break;
                case "WUH036":
                case "WUH037":
                case "WUH038":
                    members =
                        "private IEnumerator RunRoutine(IEnumerator routine) { " + code + " }";
                    body = string.Empty;
                    break;
                case "WUH008":
                    fields = "private Dictionary<string, Item> map = new(); private string key;";
                    break;
                case "WUH010":
                    fields =
                        "private Dictionary<string, Item> items = new(); private string key; private void Use(Item item) { }";
                    break;
                case "WUH012":
                    int fieldEnd = code.IndexOf("\n\n", StringComparison.Ordinal);
                    members = code.Substring(0, fieldEnd);
                    body = code.Substring(fieldEnd + 2);
                    break;
                case "WUH013":
                    fields =
                        "private Item[] items = Array.Empty<Item>(); private void Use(Item item) { }";
                    break;
                case "WUH014":
                    return Imports + "\n" + code + "\n" + Surroundings;
                case "WUH016":
                    return Imports
                        + "\n"
                        + code.Replace(
                            "class Parent : MonoBehaviour\n{",
                            "class Parent : MonoBehaviour\n{\n    protected void Initialize() { }"
                        )
                        + "\n"
                        + Surroundings;
                case "WUH017":
                    fields = "private void Render() { }";
                    break;
                case "WUH018":
                    fields = "private string mode; private void Read() { }";
                    break;
                case "WUH020":
                    fields = "private Queue<int> queue = new(); private void Process(int item) { }";
                    break;
                case "WUH021":
                    fields =
                        "private ICollection<int> values = new List<int>(); private void Reserve(int count) { }";
                    break;
                case "WUH022":
                    fields = "private static void Cleanup() { }";
                    break;
                case "WUH019":
                    fields = "private int[] rows = new int[4]; private int[] output = new int[4];";
                    break;
            }
            if (!string.Equals(id, "WUH001", StringComparison.Ordinal))
            {
                body = "private void Run() { " + body + " }";
            }
            return Imports
                + "\npublic class Subject : MonoBehaviour { "
                + fields
                + " "
                + members
                + " private void ReleaseResources() { } private void Initialize() { } "
                + body
                + " }\n"
                + Surroundings;
        }

        private static ImmutableArray<Diagnostic> Analyze(string id, string code)
        {
            string source = SourceFor(id, code);
            List<MetadataReference> references = new();
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                {
                    references.Add(MetadataReference.CreateFromFile(assembly.Location));
                }
            }
            CSharpCompilation compilation = CSharpCompilation.Create(
                "PolicyExample",
                new[]
                {
                    CSharpSyntaxTree.ParseText(
                        source,
                        new CSharpParseOptions(LanguageVersion.CSharp9)
                    ),
                },
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary
                ).WithSpecificDiagnosticOptions(
                    new Dictionary<string, ReportDiagnostic> { [id] = ReportDiagnostic.Warn }
                )
            );
            Assert.IsEmpty(
                compilation
                    .GetDiagnostics()
                    .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray(),
                source
            );
            return compilation
                .WithAnalyzers(ImmutableArray.Create(AnalyzerFor(id)))
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
        }

        [TestCaseSource(nameof(Cases))]
        public void SupportedDiagnosticReadsAllocateNothingAfterWarmup(string id)
        {
            DiagnosticAnalyzer analyzer = AnalyzerFor(id);
            int observed = 0;
            for (int index = 0; index < 32; ++index)
            {
                observed += analyzer.SupportedDiagnostics.Length;
            }
            long controlStart = GC.GetAllocatedBytesForCurrentThread();
            byte[] control = new byte[1024];
            long controlBytes = GC.GetAllocatedBytesForCurrentThread() - controlStart;
            GC.KeepAlive(control);
            Assert.LessOrEqual(1024, controlBytes);
            long allocated = ThreadAllocationCounter.MinimumAllocatedBytes(() =>
            {
                for (int index = 0; index < 1000; ++index)
                {
                    observed += analyzer.SupportedDiagnostics.Length;
                }
            });
            Assert.AreEqual(0, allocated, id);
            Assert.Less(0, observed);
        }

        [TestCaseSource(nameof(Cases))]
        public void EveryExampleReportsItsPolicyAndItsCorrectionDoesNot(string id)
        {
            Assert.IsTrue(AnalyzerPolicyExamples.TryGet(id, out string bad, out string good));
            Assert.That(
                Analyze(id, bad)
                    .Count(diagnostic =>
                        string.Equals(diagnostic.Id, id, StringComparison.Ordinal)
                    ),
                Is.EqualTo(1),
                bad
            );
            Assert.IsEmpty(
                Analyze(id, good)
                    .Where(diagnostic => string.Equals(diagnostic.Id, id, StringComparison.Ordinal))
                    .Select(diagnostic => diagnostic.ToString())
                    .ToArray(),
                good
            );
        }
    }
#endif
}
