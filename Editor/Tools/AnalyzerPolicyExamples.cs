// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Tools
{
#if UNITY_EDITOR
    internal static class AnalyzerPolicyExamples
    {
        internal static bool TryGet(string diagnosticId, out string badCode, out string goodCode)
        {
            return TryGet(diagnosticId, out badCode, out goodCode, out _);
        }

        internal static bool TryGetExplanation(string diagnosticId, out string explanation)
        {
            return TryGet(diagnosticId, out _, out _, out explanation);
        }

        internal static bool TryGet(
            string diagnosticId,
            out string badCode,
            out string goodCode,
            out string explanation
        )
        {
            string selectedBadCode;
            string selectedGoodCode;
            string selectedExplanation;
            switch (diagnosticId)
            {
                case "WUH001":
                    selectedBadCode = "return cache.GetOrAdd(key, CreateValue);";
                    selectedGoodCode =
                        "private static readonly\n    Func<string, Value> Factory = CreateValue;\n\nreturn cache.GetOrAdd(key, Factory);";
                    selectedExplanation =
                        "Cache the factory delegate once; Unity's C# version allocates method-group delegates on each lookup.";
                    break;
                case "WUH002":
                    selectedBadCode =
                        "[SerializeField]\nprivate SerializableDictionary<\n    string,\n    List<Item>\n> items;";
                    selectedGoodCode =
                        "[SerializeField]\nprivate SerializableDictionary<\n    string,\n    SerializableList<Item>\n> items;";
                    selectedExplanation =
                        "Unity drops nested collections. A serializable wrapper preserves the inner list.";
                    break;
                case "WUH003":
                    selectedBadCode = "component?.gameObject.SetActive(true);";
                    selectedGoodCode =
                        "if (component != null)\n{\n    component.gameObject.SetActive(true);\n}";
                    selectedExplanation =
                        "Unity object equality also checks whether the native object was destroyed.";
                    break;
                case "WUH004":
                    selectedBadCode = "Assert.IsNotNull(component);";
                    selectedGoodCode = "Assert.IsTrue(component != null);";
                    selectedExplanation =
                        "NUnit null assertions test the managed wrapper; Unity equality checks the native object.";
                    break;
                case "WUH005":
                    selectedBadCode = "float angle = UnityEngine.Random.Range(0f, 360f);";
                    selectedGoodCode =
                        "private readonly IRandom random =\n    new PcgRandom(seed: 12345L);\n\nfloat angle = random.NextFloat(0f, 360f);";
                    selectedExplanation =
                        "Use an independent, seedable generator so a system's random draws can be replayed.";
                    break;
                case "WUH006":
                    selectedBadCode = "player.ApplyEffect(immobilize);";
                    selectedGoodCode = "immobilizeHandle = player.ApplyEffect(immobilize);";
                    selectedExplanation =
                        "Keep the returned handle so an infinite effect can be removed later.";
                    break;
                case "WUH007":
                    selectedBadCode = "StartCoroutine(RefreshRoutine());";
                    selectedGoodCode = "refreshRoutine = StartCoroutine(RefreshRoutine());";
                    selectedExplanation =
                        "Keep the coroutine handle to stop the routine without stopping unrelated work.";
                    break;
                case "WUH008":
                    selectedBadCode = "_ = map.TryGetValue(key, out Item item);\nitem.Refresh();";
                    selectedGoodCode =
                        "if (map.TryGetValue(key, out Item item))\n{\n    item.Refresh();\n}";
                    selectedExplanation =
                        "Read an out value only on the path where the Try call succeeds.";
                    break;
                case "WUH009":
                    selectedBadCode =
                        "protected override void OnDestroy()\n{\n    base.OnDestroy();\n    ReleaseResources();\n}";
                    selectedGoodCode =
                        "protected override void OnDestroy()\n{\n    ReleaseResources();\n    base.OnDestroy();\n}";
                    selectedExplanation =
                        "Finish teardown work before the base releases resources it may need.";
                    break;
                case "WUH010":
                    selectedBadCode = "Item item = items[key];";
                    selectedGoodCode =
                        "if (items.TryGetValue(key, out Item item))\n{\n    Use(item);\n}";
                    selectedExplanation =
                        "Handle missing keys with one lookup instead of a throwing indexer read.";
                    break;
                case "WUH011":
                    selectedBadCode =
                        "SerializedStringComparer comparer = new();\nDictionary<string, Item> items =\n    new(comparer);\ncomparer.compareMode =\n    SerializedStringComparer.StringCompareMode\n        .OrdinalIgnoreCase;";
                    selectedGoodCode =
                        "SerializedStringComparer comparer = new();\nDictionary<string, Item> items =\n    new(comparer.Freeze());\ncomparer.compareMode =\n    SerializedStringComparer.StringCompareMode\n        .OrdinalIgnoreCase;";
                    selectedExplanation =
                        "Freeze the comparer given to a collection so later edits cannot invalidate stored key hashes.";
                    break;
                case "WUH012":
                    selectedBadCode =
                        "[SerializeField]\nprivate List<GameObject> targets;\n\nforeach (GameObject target in targets)\n{\n    target.SetActive(true);\n}";
                    selectedGoodCode =
                        "[SerializeField]\nprivate List<GameObject> targets;\n\nforeach (GameObject target in targets)\n{\n    if (target != null)\n    {\n        target.SetActive(true);\n    }\n}";
                    selectedExplanation =
                        "A serialized list can retain empty rows after an asset or component is removed.";
                    break;
                case "WUH013":
                    selectedBadCode =
                        "for (int index = 0;\n    index < items.Length;\n    index++)\n{\n    Use(items[index]);\n}";
                    selectedGoodCode = "foreach (Item item in items)\n{\n    Use(item);\n}";
                    selectedExplanation =
                        "Enumerating an array or List<T> allocates nothing when the index is only used to read each item.";
                    break;
                case "WUH014":
                    selectedBadCode =
                        "public struct Lease : IDisposable\n{\n    private bool disposed;\n    public void Dispose() { disposed = true; }\n}";
                    selectedGoodCode =
                        "public sealed class Lease : IDisposable\n{\n    private bool disposed;\n    public void Dispose() { disposed = true; }\n}";
                    selectedExplanation =
                        "A disposable struct is copied by value; shared reference state makes disposal visible to every owner.";
                    break;
                case "WUH015":
                    selectedBadCode = "private int Awake()\n{\n    return 1;\n}";
                    selectedGoodCode = "private void Awake()\n{\n    Initialize();\n}";
                    selectedExplanation =
                        "Unity callbacks require the supported signature; Awake returns void.";
                    break;
                case "WUH016":
                    selectedBadCode =
                        "class Parent : MonoBehaviour\n{\n    protected virtual void Awake() { }\n}\nclass Child : Parent\n{\n    private void Awake() { Initialize(); }\n}";
                    selectedGoodCode =
                        "class Parent : MonoBehaviour\n{\n    protected virtual void Awake() { }\n}\nclass Child : Parent\n{\n    protected override void Awake()\n    {\n        base.Awake();\n        Initialize();\n    }\n}";
                    selectedExplanation =
                        "Override inherited callbacks and explicitly chain the base when both implementations must run.";
                    break;
                case "WUH017":
                    selectedBadCode =
                        "if (GetComponent<SpriteRenderer>() != null)\n{\n    Render();\n}";
                    selectedGoodCode = "if (HasComponent<SpriteRenderer>())\n{\n    Render();\n}";
                    selectedExplanation =
                        "The package's HasComponent extension asks the presence question without the Editor allocation. Use TryGetComponent(out SpriteRenderer value) when the component is used.";
                    break;
                case "WUH018":
                    selectedBadCode = "if (mode == \"Deserialize\")\n{\n    Read();\n}";
                    selectedGoodCode =
                        "if (string.Equals(\n    mode, \"Deserialize\",\n    StringComparison.Ordinal))\n{\n    Read();\n}";
                    selectedExplanation =
                        "State the intended comparison policy explicitly; string operator equality is ordinal and case-sensitive.";
                    break;
                case "WUH019":
                    selectedBadCode =
                        "for (int index = 0;\n    index < rows.Length;\n    index++)\n{\n    output[index] = rows[index];\n}";
                    selectedGoodCode =
                        "int rowCount = rows.Length;\nfor (int index = 0;\n    index < rowCount;\n    index++)\n{\n    output[index] = rows[index];\n}";
                    selectedExplanation =
                        "Cache a stable size for indexed traversal. Keep live bounds when callbacks can change the collection.";
                    break;
                case "WUH020":
                    selectedBadCode = "if (queue.Count != 0)\n{\n    Process(queue.Dequeue());\n}";
                    selectedGoodCode =
                        "if (queue.TryDequeue(out int value))\n{\n    Process(value);\n}";
                    selectedExplanation =
                        "Test retrieval success directly. A Count check can become stale before the next operation.";
                    break;
                case "WUH021":
                    selectedBadCode = "if (values.Count > 0)\n{\n    Reserve(values.Count);\n}";
                    selectedGoodCode =
                        "int count = values.Count;\nif (count > 0)\n{\n    Reserve(count);\n}";
                    selectedExplanation =
                        "Read the size once when one snapshot is intended. Count, known Length properties, and Enumerable counts are covered. Suppress intentional live observations; getters and enumeration may execute custom code and concurrent observations may differ.";
                    break;
                case "WUH022":
                    selectedBadCode = "using IDisposable scope = DisposableScope.Create(Cleanup);";
                    selectedGoodCode =
                        "using DisposableScope scope = DisposableScope.Create(Cleanup);";
                    selectedExplanation =
                        "Keep the concrete scope type to avoid boxing. Intentional interface boundaries can be suppressed; safe copying still depends on the runtime ownership contract.";
                    break;
                case "WUH023":
                    selectedBadCode = "public struct Point { public int X; }";
                    selectedGoodCode =
                        "public struct Point : IEquatable<Point>\n{\n    public int X;\n    public bool Equals(Point other) { return X == other.X; }\n    public override bool Equals(object value) { return value is Point other && Equals(other); }\n    public override int GetHashCode() { return X; }\n}";
                    selectedExplanation =
                        "Implement typed equality and matching object equality and hashing. Ref structs are excluded on Unity's C# version. Stored collection references keep reference equality unless the type documents content equality.";
                    break;
                case "WUH029":
                    selectedBadCode =
                        "public class Item { private int value; public int Value => value; }";
                    selectedGoodCode =
                        "public class Item { public int Value => value; private int value; }";
                    selectedExplanation =
                        "Keep properties before fields and nested types last. Review static initializer dependencies before moving declarations. This rule reports order; it does not rewrite code.";
                    break;
                case "WUH030":
                    selectedBadCode = "bool matches = \"text\".StartsWith(\"t\");";
                    selectedGoodCode =
                        "bool matches = \"text\".StartsWith(\"t\", StringComparison.Ordinal);";
                    selectedExplanation =
                        "Choose an explicit StringComparison or CultureInfo policy. Preserve culture-sensitive behavior when required; invariant casing is a separate deliberate choice. This rule is opt-in.";
                    break;
                case "WUH031":
                    selectedBadCode =
                        "using WallstopStudios.UnityHelpers.Editor.Sprites;\n\npublic class Subject { }";
                    selectedGoodCode =
                        "#if UNITY_EDITOR\nusing WallstopStudios.UnityHelpers.Editor.Sprites;\n#endif\n\npublic class Subject { }";
                    selectedExplanation =
                        "A player build removes editor-only types, so the import only compiles while UNITY_EDITOR is defined. Guard it with the same conditional, or remove it. Referenced assemblies mark their editor-only types with EditorOnlyTypeAttribute so the rule can see them.";
                    break;
                case "WUH032":
                    selectedBadCode = "using System.Linq;\n\npublic class Subject { }";
                    selectedGoodCode =
                        "using System.Collections.Generic;\n\npublic class Subject { }";
                    selectedExplanation =
                        "The import resolves through aliases in their lexical scope, so a shadowed alias cannot hide a System.Linq import. Replace it with explicit loops, or suppress the warning where the import is intentional. This rule is opt-in.";
                    break;
                case "WUH033":
                    selectedBadCode =
                        "using System;\n\npublic class Subject\n{\n    private int[] source;\n    private int[] destination;\n\n    public void Run()\n    {\n        for (int index = 0; index < source.Length; index++)\n        {\n            destination[index] = source[index];\n        }\n    }\n}";
                    selectedGoodCode =
                        "using System;\n\npublic class Subject\n{\n    private int[] source;\n    private int[] destination;\n\n    public void Run()\n    {\n        Array.Copy(source, destination, source.Length);\n    }\n}";
                    selectedExplanation =
                        "Both collections are exact arrays with matching element types, so a bulk copy replaces the manual loop when the source and destination are non-null and the destination is at least as long as the source; failure behavior can differ otherwise. This rule is opt-in.";
                    break;
                case "WUH034":
                    selectedBadCode = "Buffers<int>.List.Get(out List<int> items);\nitems.Add(1);";
                    selectedGoodCode =
                        "using PooledResource<List<int>> lease =\n    Buffers<int>.List.Get(out List<int> items);\nitems.Add(1);";
                    selectedExplanation =
                        "Dispose the lease after the last use. If a caller needs the list, pass the lease with it or return an independent copy.";
                    break;
                case "WUH035":
                    selectedBadCode = "RefreshRoutine();";
                    selectedGoodCode = "refreshRoutine = StartCoroutine(RefreshRoutine());";
                    selectedExplanation =
                        "An iterator body runs only when driven. Choose a host that stays alive for the operation, or yield the iterator to Unity.";
                    break;
                case "WUH036":
                    selectedBadCode = "while (routine.MoveNext())\n{\n    yield return null;\n}";
                    selectedGoodCode =
                        "while (routine.MoveNext())\n{\n    yield return routine.Current;\n}";
                    selectedExplanation =
                        "Yield Current so Unity can run a child iterator or honor a wait instruction. This rule is opt-in.";
                    break;
                case "WUH037":
                    selectedBadCode = "yield return new WaitForEndOfFrame();";
                    selectedGoodCode = "yield return null;";
                    selectedExplanation =
                        "A next-frame delay can resume without rendering. Keep the rendering wait for frame buffer capture or readback. This rule is opt-in.";
                    break;
                case "WUH038":
                    selectedBadCode =
                        "for (int tick = 0; tick < 3; ++tick)\n{\n    yield return new WaitForSeconds(1f);\n}";
                    selectedGoodCode =
                        "WaitForSeconds delay = new WaitForSeconds(1f);\nfor (int tick = 0; tick < 3; ++tick)\n{\n    yield return delay;\n}";
                    selectedExplanation =
                        "Reuse a fixed delay when it is safe. Keep separate instructions for changing durations or independent state. This rule is opt-in.";
                    break;
                case "WUH028":
                    selectedBadCode =
                        "using var lease = Buffers<int>.List.Get(out List<int> items);\nitems.Clear();";
                    selectedGoodCode =
                        "using var lease = Buffers<int>.List.Get(out List<int> items);";
                    selectedExplanation =
                        "Known Buffers rentals are already empty. Let the lease return and clear the collection. Keep intentional clears after use and cleanup for custom pools.";
                    break;
                case "WUH027":
                    selectedBadCode = "Log(1, nameof(Run));";
                    selectedGoodCode = "Log(1);";
                    selectedExplanation =
                        "Let CallerMemberName supply the current method name. Preserve forwarding, intentional labels, and overload selection.";
                    break;
                case "WUH026":
                    selectedBadCode = "bool changed = false;\nchanged |= Touch();";
                    selectedGoodCode =
                        "bool changed = false;\nbool touched = Touch();\nchanged = changed || touched;";
                    selectedExplanation =
                        "Use logical operators for boolean values. Evaluate required calls into named locals first. Nullable bool operands need explicit handling to preserve null results.";
                    break;
                case "WUH025":
                    selectedBadCode = "[ChildComponent] private Transform[,] children;";
                    selectedGoodCode = "[ChildComponent] private Transform[] children;";
                    selectedExplanation =
                        "Use a supported component contract or collection shape. Promote WUH025 to Error to stop compilation; runtime guards still protect older binaries and unresolved generic fields.";
                    break;
                case "WUH024":
                    selectedBadCode =
                        "bool enabled = System.Reflection.BindingFlags.Public.HasFlag(System.Reflection.BindingFlags.Public);";
                    selectedGoodCode =
                        "bool enabled = WallstopStudios.UnityHelpers.Core.Extension.EnumExtensions.HasFlagNoAlloc(System.Reflection.BindingFlags.Public, System.Reflection.BindingFlags.Public);";
                    selectedExplanation =
                        "Use typed flag checks for the same enum type. ToCachedName can reuse repeated names, but retains cached values. Multi-bit any-match tests, formatted strings and expression trees are excluded.";
                    break;
                default:
                    badCode = string.Empty;
                    goodCode = string.Empty;
                    explanation = string.Empty;
                    return false;
            }
            badCode = selectedBadCode;
            goodCode = selectedGoodCode;
            explanation = selectedExplanation;
            return true;
        }
    }
#endif
}
