# Analyzers (`WUH###`)

Unity Helpers ships a Roslyn analyzer that reports footguns in code that already compiles and, for
the most part, already works. It runs on your code as well as the package's, because the shapes it
finds are not specific to either.

Open `Tools > Wallstop Studios > Unity Helpers > Analyzer Policies`, or select **Configure Analyzer
Severities** in `Project Settings > Wallstop Studios > Unity Helpers`. Each diagnostic has a severity
selector: **Default**, **Off**, **Info**, **Warning**, **Error**, or **Hidden**. Default keeps the
analyzer's shipped behavior, including the opt-in policies. Enable All and Disable All still
apply Warning or Off across the catalog.

The compact UI Toolkit list supports searching by diagnostic ID, title, or description. Hover or
focus a policy to see its explanation and syntax-highlighted examples of reported and preferred
code. Click the policy or press Enter to pin the example card, use **Copy fix** for the preferred
snippet, and press Escape to dismiss it. Pinned examples stay visible while you search, change
severities, or use the toolbar; select another policy to replace the pinned example. **Unpin** lets
hovering or focusing another rule change the example again.

The window refreshes `Assets/Default.ruleset` while open and when it gains focus. A severity edit
re-reads the file before updating only the selected rule, preserving other diagnostics, unknown
rules, includes, and unrelated analyzer groups. Malformed XML and duplicate overrides for the
selected diagnostic are refused without changing the file. These project file writes are outside
Unity Undo; use version control to revert them. Avoid simultaneous writes from other tools.

Editor scripts can call `AnalyzerPolicyAPI.TrySetEnabled`, or `AnalyzerPolicyAPI.TrySetSeverity`
with a diagnostic ID and ruleset action (`Default`, `None`, `Info`, `Warning`, `Error`, or `Hidden`).
Both support an explicit `.ruleset` asset path for assembly-specific rulesets managed by Unity;
the window edits the project-wide default ruleset. Writes import the asset immediately.

Ruleset XML must have no namespace. Older policy files with an MSBuild namespace can stop script
compilation. The window reports these files as needing repair; choose **Enable All** or **Disable
All** to repair the namespace while keeping other rules and includes. API writes also repair the
namespace. Reading or refreshing a file does not change it.

For package development, `npm run verify:shipped-analyzers` compares all four shipped compiler-input DLLs with fresh
Release builds. `npm run verify:shipped-analyzers:fix` stages each replacement in a hidden directory
before publishing it. A failed copy or replacement leaves that DLL and its importer metadata intact
and returns failure. Earlier successful replacements in the same run remain published; retry the
command after resolving the failure. Temporary directories are excluded from Unity imports.

## Compiler work and measurements

Compiler analysis now reuses each analyzer's immutable diagnostic catalog instead of allocating an
array on every read. Unity random-state analysis checks candidate nested-type and alias names before
semantic binding; ordinary identifiers no longer need a symbol lookup for that rule. Global aliases,
file-scoped namespaces and nested-state aliases retain semantic coverage. Member-order analysis skips
trivia traversal when a type contains no directives.

WProto retains its stable sort for shallow hierarchies. Deep hierarchies use stable depth buckets and
cache shared base depths, preserving discovery order within a level. A bounded hierarchy probe picks
the path. Unconditional buckets were rejected: a 256-contract caller regressed even though isolated
ordering was faster. Odin migration scans declarations without descending through method expressions,
and avoids formatting names for unrelated attributes. The enum generator remains byte-identical to
the baseline after its name-check candidate failed qualification.

The excluded-source audit removes its LINQ queries, normalizes each subject once and streams manifest
paths while preserving first occurrence. The former membership term was `sources × subjects`; the
current nine subjects bound that factor, while larger sets expose the scaling problem. The accepted
path uses a bounded scan for at most 16 subjects and hash membership above that threshold. Its nine
required suffix anchors remain fixed. Large-set temporary storage scales with subjects, not sources.

The [qualification record](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/compiler-analysis-20261114.json) and
[3,714 raw observations](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/compiler-analysis-20261114.csv) include accepted and rejected variants,
payload hashes, source hashes, exact generated-source digests and reproducible probe sources.
Measurements use .NET 9 / Roslyn 5.9 on the host; they are not Unity editor or player build-time claims.
The analysis capture has known host API gaps, so its unchanged diagnostic set is a parity control,
not proof that those sources compile against every Unity API.

| Workload                                              | Observed result                                                                                                                                                                                                 |
| ----------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| All 28 analyzers, 865-source census                   | Final rerun median analysis 12.599 → 10.327 seconds; all 250 diagnostics retain the same digest. Three fresh processes per variant in ABBAAB order.                                                             |
| 100,000 diagnostic-catalog reads per analyzer         | Exactly 91,200,000 fewer allocated bytes per complete sweep; both variants retain the same 176-byte probe residual. Separate positive-control-backed policy tests measure zero getter allocations after warmup. |
| Audit membership, up to 16,384 sources / 512 subjects | Largest controls take about 1–3% of the former time. All measured cells stay within a 1.05 ratio. The hash path uses more temporary bytes for large slash-only subject sets; see the raw data.                  |
| WProto ordering, 512-contract chain                   | About 0.009 of the prior expression's time, with stable ordering. Shallow ordering stays close to the original path.                                                                                            |
| Odin generation, 16 / 64 / 256 types                  | Supported enum-key dictionaries: warm ratios 0.565 / 0.527 / 0.725, with identical fields, edits and accessors.                                                                                                 |
| WProto generation, 16 / 64 / 256 contracts            | Rerun warm ratios 0.978 / 0.944 / 0.969; first-execution ratios 1.081 / 1.130 / 0.885. Earlier small-control regressions remain in the data.                                                                    |
| Rejected enum name checks, 256 enums                  | About 5.5% slower warm and 31.8% slower on first execution. The original implementation and DLL are retained.                                                                                                   |

Generation captures warm each corpus for at least 1.5 seconds before seven observations in each of
three fresh processes. First-execution records follow validation of the input compilation and do not
measure an entire build. Shared semantic binding can move between analyzer telemetry callbacks;
per-rule timing reductions must not be read as whole-compiler savings. Earlier analysis traces that
overlap owned builds are retained locally and excluded from these results.

The rerun checks every measured result's diagnostics, tree count and sorted source digest after
stopping the timer and allocation counter. Odin additionally requires each owner, its supported
enum-key dictionary field, rewrite edits, and capture/restore accessors. The earlier int-key Odin
corpus did not exercise that path; its observations remain explicitly labeled as under-covered.
Earlier generation rounds checked counts alone and remain labeled as historical observations.

The earlier analyzer median ratio was 0.949; the first review rerun observed 0.749 and the final conversion-guard rerun observes 0.820. All three
captures remain in the data. The unchanged enum implementation also varies up to 9.8% warm and
21.3% on first execution in the rerun. These controls expose host variation; small ratios are not
proof of a causal improvement. Earlier WProto small-control regressions of 0.37 ms warm and 9.7%
on first execution remain disclosed alongside the rerun's first-execution regressions. One SDK
generated assembly-info revision changed before the rerun; its old and current hashes are recorded,
and both payloads used the same newly frozen 865-source census.

The timed payload snapshot is commit `3b733e5d`. Subsequent exceptional-dispatch corrections
retain all 250 diagnostic identities on the same frozen corpus and the positive-backed diagnostic
array allocation result; the timing comparison applies to the earlier snapshot. The JSON records their exact
payload hashes and the generated SDK source snapshots needed to restore the census. All 79 teardown
controls also pass on Roslyn 3.8.0.0, with a separate loaded-compiler identity control.

Correctness qualification passes 1,388 analyzer and 2,258 WProto/Odin cases, plus 70 enum cases with
one existing unsupported-boolean skip. Eight ordering controls cover both path boundaries, deep
chains, branching, reversed discovery order and preservation of the input list. Native Unity
qualification passes 25 profile and 57 analyzer-policy cases with clean raw exits and stable input
hashes. The broader compiler/tooling work in issue #1200 remains open.

| Id                                                                       | Reports                                                                   |
| ------------------------------------------------------------------------ | ------------------------------------------------------------------------- |
| [`WUH001`](#wuh001-a-lookup-factory-passed-as-a-method-group)            | A lookup factory passed as a method group                                 |
| [`WUH002`](#wuh002-a-field-shape-unity-does-not-serialize)               | A field shape Unity does not serialize                                    |
| [`WUH003`](#wuh003-null-propagation-on-a-unityengineobject)              | `?.` / `?[]` / `??` / `??=` / `is null` on a `UnityEngine.Object`         |
| [`WUH004`](#wuh004-a-null-assertion-that-passes-over-a-destroyed-object) | An NUnit null assertion that passes over a destroyed object               |
| [`WUH005`](#wuh005-unityenginerandom)                                    | `UnityEngine.Random`, which no test can replay in isolation               |
| [`WUH006`](#wuh006-a-discarded-effecthandle)                             | A discarded `EffectHandle`                                                |
| [`WUH007`](#wuh007-a-discarded-coroutine-handle)                         | A discarded coroutine handle                                              |
| [`WUH008`](#wuh008-a-tryxxx-out-value-read-without-testing-the-call)     | A `TryXxx` `out` value read without testing the call                      |
| [`WUH009`](#wuh009-a-teardowns-base-call-that-is-not-last)               | A teardown's `base` call that is not last                                 |
| [`WUH010`](#wuh010-a-dictionary-indexer-read-opt-in)                     | A dictionary indexer read (**off by default**)                            |
| [`WUH011`](#wuh011-changing-a-serialized-string-comparer-after-use)      | A comparer mode changed after collection construction                     |
| [`WUH012`](#wuh012-a-serialized-row-dereferenced-without-a-test)         | A serialized row dereferenced without a null test                         |
| [`WUH013`](#wuh013-a-counting-loop-that-could-be-a-foreach)              | A counting loop that could be a `foreach` (**off by default**)            |
| [`WUH014`](#wuh014-a-disposable-structs-dispose-that-assigns)            | A disposable `struct` whose `Dispose` assigns                             |
| [`WUH015`](#wuh015-an-invalid-unity-lifecycle-signature)                 | A Unity callback with an invalid signature                                |
| [`WUH016`](#wuh016-a-hidden-inherited-unity-callback)                    | A Unity callback hides an ancestor callback                               |
| [`WUH017`](#wuh017-a-getcomponent-compared-against-null)                 | A `GetComponent` null test or opt-in stored use                           |
| [`WUH018`](#wuh018-implicit-string-comparison-policy-opt-in)             | String comparison without an explicit policy (**off by default**)         |
| [`WUH019`](#wuh019-repeated-stable-loop-bound-opt-in)                    | A counting loop repeatedly reading a stable size (**off by default**)     |
| [`WUH020`](#wuh020-hard-stack-and-queue-reads)                           | A throwing stack or queue read with an available Try method               |
| [`WUH021`](#wuh021-repeated-collection-count-opt-in)                     | Repeated size observations (**off by default**)                           |
| [`WUH022`](#wuh022-boxing-a-disposable-value-type)                       | A disposable value type converted to a reference type                     |
| [`WUH023`](#wuh023-public-struct-equality-opt-in)                        | A public struct without typed equality (**off by default**)               |
| [`WUH024`](#wuh024-typed-enum-helpers-opt-in)                            | Enum operations with typed helpers (**off by default**)                   |
| [`WUH025`](#wuh025-unsupported-relational-field)                         | A relational field with an unsupported type                               |
| [`WUH026`](#wuh026-boolean-bitwise-operators)                            | Bitwise operators on boolean operands                                     |
| [`WUH027`](#wuh027-implicit-caller-names)                                | Explicit caller names the compiler can provide                            |
| [`WUH028`](#wuh028-fresh-pooled-collection-clears)                       | Redundant clears immediately after known Buffers rentals                  |
| [`WUH029`](#wuh029-member-declaration-order-opt-in)                      | Member order and nested-type placement (**off by default**)               |
| [`WUH030`](#wuh030-explicit-string-comparison-and-culture-opt-in)        | Explicit string comparison and culture (**off by default**)               |
| [`WUH031`](#wuh031-editor-only-namespace-imported-in-player-code)        | An editor-only namespace imported in player code                          |
| [`WUH032`](#wuh032-systemlinq-namespace-imported-opt-in)                 | A `System.Linq` import resolved in its lexical scope (**off by default**) |
| [`WUH033`](#wuh033-manual-copy-loop-opt-in)                              | A manual copy loop over exact arrays or lists (**off by default**)        |

These are a different family from the `WPROTO###` serialization diagnostics, and they follow a
different policy on purpose:

|                     | `WPROTO###`                                                  | `WUH###`                                                                                                                    |
| ------------------- | ------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------------- |
| Reports             | A serialization contract that cannot be honoured             | An allocation or footgun in correct code                                                                                    |
| Severity            | Error: the alternative is an exception from a shipped player | Warning by default; project overrides supported                                                                             |
| Can fail your build | Yes, and it should                                           | Only when explicitly promoted to Error                                                                                      |
| Default             | On                                                           | On, except `WUH010`, `WUH013`, `WUH018`, `WUH019`, `WUH021`, `WUH023`, `WUH024`, `WUH029`, `WUH030`, `WUH032`, and `WUH033` |

**A `WUH###` diagnostic defaults to a warning.** Taking a package upgrade does not promote it to
a build error; an explicit Error override does. If your project treats warnings as errors, see
[Turning one off](#turning-one-off). `WUH010`, `WUH013`, `WUH018`, `WUH019`, `WUH021`, `WUH023`, `WUH024`, `WUH029`, `WUH030`, `WUH032`, and `WUH033` go further and are off until you ask for them, because
their shapes are correct code far more often than they are defects.

The compact policy list offers a severity selector beside each diagnostic:

| Previous policy list                                                                  | Individual severity controls                                                              |
| ------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------- |
| ![Previous analyzer policy list](../images/editor-tools/analyzer-policies-before.png) | ![Analyzer policy severity selectors](../images/editor-tools/analyzer-policies-after.png) |

The example card shows the diagnostic and its preferred code together:

![Analyzer policy code examples](../images/editor-tools/analyzer-policies-examples.png)

## `WUH001`: a lookup factory passed as a method group

C# does not cache a method-group conversion until C# 11, and Unity pins C# 9 on every version this
package supports. So a method group written at a call site builds a **new delegate on every call**,
including the lookups that hit, which is the case the lookup exists to make cheap.

```csharp
// WUH001: a new Func<Type, Accessors> on every call, hits included.
return TypeAccessors.GetOrAdd(collectionType, CreateAccessors);

// No allocation on a hit: the delegate is built once.
private static readonly Func<Type, Accessors> AccessorFactory = CreateAccessors;
return TypeAccessors.GetOrAdd(collectionType, AccessorFactory);
```

Measured on Unity 6000.4.6f1 over 400,000 warm-cache hits, against a control that moved 30.6 MB:

| factory shape                                | bytes/call |
| -------------------------------------------- | ---------: |
| method group                                 |  **106.3** |
| lambda capturing a method parameter          |  **115.8** |
| `static` lambda plus a state-taking overload |        0.0 |
| cached `static readonly Func<...>` field     |        0.1 |

### Where it looks

- `ConcurrentDictionary<K, V>.GetOrAdd` and `.AddOrUpdate`
- `ConditionalWeakTable<K, V>.GetValue`
- **Every** delegate-taking member of this package's own
  [`DictionaryExtensions`](./utilities/math-and-extensions.md): `GetOrAdd`, `GetOrElse`,
  `AddOrUpdate`, `TryAdd`, `Merge`, `Difference` and `Reverse`, which extend `IDictionary` and
  `IReadOnlyDictionary`, so a plain `Dictionary<K, V>` is covered through them even though the BCL
  gives it no factory-taking member of its own.

That second bullet is matched by **parameter type, not by method name**. A name list was tried first
and was the wrong shape: it named three members and missed `TryAdd`, whose creator runs only when the
key is absent (exactly the defect), along with three more that take an optional `Func` creator.
Matching the delegate parameter means the next factory-taking extension is covered the day it is
written.

`GetOrElse` never adds anything, but it takes the same `Func<V>` and rebuilds it on every call that
finds the key. Same defect.

### What it deliberately does not report

- A `static` lambda, or a delegate held in a field, a local, or a parameter. Those are built once.
- Any method group on a compiler at C# 11 or newer, which caches the conversion. The analyzer checks
  the compilation's language version and stays silent above C# 10.
- A method named `GetOrAdd` on a type that is not in the list above. Your own cache type is yours.

## `WUH002`: a field shape Unity does not serialize

Unity's serializer handles a single-dimension array or a `List<T>` by flattening it into a repeated
field. It does not handle every shape a field can declare. Unity drops a nested collection, a
multi-dimensional array, a raw set, a delegate and a `Nullable<T>` entirely, without a runtime
error: the asset records nothing. A raw dictionary is dropped by Unity 6.5 and older; Unity 6.6
added `[SerializeField]` dictionary support, so the rule reports dictionaries only below that
version. Unity's own serialization analyzer can also report `UAC1009` for some of these shapes;
that warning does not restore the lost data.

```csharp
// WUH002: a nested collection; Unity will not flatten twice.
[SerializeField] private SerializableDictionary<string, List<Foo>> _byTier;

// WUH002: Unity does not serialize a multi-dimensional array.
[SerializeField] private int[,] _grid;

// WUH002: a raw set has no Unity-serialized backing. A raw dictionary is
// dropped before Unity 6.6; 6.6 serializes exactly Dictionary<TKey, TValue>.
[SerializeField] private Dictionary<string, Foo> _rawByName;
[SerializeField] private HashSet<Foo> _rawTags;

// WUH002: delegates and Nullable<T> are not serialized fields.
[SerializeField] private Action _onChanged;
[SerializeField] private int? _optionalCount;

// WUH002: a collection whose elements are unsupported is also unsupported.
[SerializeField] private int?[] _optionalCounts;
[SerializeField] private List<Action> _callbacks;
```

Use a shape Unity serializes:

```csharp
[SerializeField] private SerializableDictionary<string, SerializableList<Foo>> _byTier;
[SerializeField] private int[] _grid;
[SerializeField] private int _gridWidth;
[SerializeField] private int _gridHeight;
[SerializeField] private SerializableDictionary<string, Foo> _byName;
[SerializeField] private SerializableHashSet<Foo> _tags;
[SerializeField] private UnityEvent _onChanged;
[SerializeField] private int _count;
[SerializeField] private bool _hasCount;
```

Use a `UnityEvent` for a callback configured in the Inspector. A serialized identifier can also
stand in for a runtime delegate when the identifier is rebound after load.

[`SerializableList<T>`](./serialization/serialization-types.md) ships for the nested
collection case. `SerializableDictionary<TKey, TValue>` and `SerializableHashSet<T>` provide the
Unity-serialized backing a raw `Dictionary<TKey, TValue>`, `Hashtable` or `HashSet<T>` does not
on editors that predate Unity 6.6. WUH002 checks the `UNITY_6000_6_OR_NEWER` symbol: on 6.6+ it
stays quiet only for a field declared as exactly `Dictionary<TKey, TValue>`. An `IDictionary`
interface, `SortedDictionary`, `Hashtable`, a subclass of `Dictionary`, and a dictionary inside
an array or `List` are not that declaration and are still reported on every version. Unity 6.6 also
requires `[SerializeField]` and supported key and value types: an unattributed public dictionary, a
`Nullable<T>` or delegate value, a collection key, and a nested collection inside a supported
dictionary value are reported. Silence for an attributed exact dictionary means only that this rule
has no objection, not that Unity will serialize it. The rule also inspects
`[field: SerializeField]` auto-properties, because only their backing field is serialized: a
getter-only, static, abstract or `[field: NonSerialized]` property is not reported, an alias such as
`[field: SF]` resolves to `UnityEngine.SerializeField` itself, and a similarly named attribute does
not count. An explicitly attributed field or auto-property is reported once, at its own declaration;
a public field reached only through a serialized root is reported on that root instead. The package
adapters remain the portable choice. A flat array plus its width and height preserves a grid; map
`(x, y)` to `y * _gridWidth + x`.

### Why the declaration does not look nested

`SerializableDictionary<string, List<Foo>>` names one collection. The second appears only when its
backing `TValueCache[]` is substituted, two base classes further up. So the analyzer does not match
the declaration's syntax: it asks the symbol what Unity will actually serialize, walking the
serialized instance fields of the field's type and of theirs. That covers every adapter this package
ships, any it adds later, and a wrapper of your own, with no list to keep in sync.

### Where it looks

Any field Unity will serialize:

- one carrying `[SerializeField]`, wherever it appears, or
- a public instance field on a type deriving from `UnityEngine.Object`, or
- a public instance field of a `[Serializable]` type the walk reached from one of those. A DTO
  written the ordinary way (`[Serializable]`, public fields, no `[SerializeField]` anywhere) is
  exactly what a dictionary value usually is, and Unity serializes its public fields.

The walk reaches those nested public fields for every shape check, so a raw dictionary, delegate,
nullable or multi-dimensional array inside a `[Serializable]` DTO is reported on the outer field
with the member name in the message.

### What it deliberately does not report

- A public field on a plain class that has no `[SerializeField]`, where nothing has established
  that Unity serializes the containing type. It may never reach Unity's serializer at all, and an
  ordinary algorithm's `List<List<int>>` is not a serialization bug.
- Anything marked `[NonSerialized]`, `static`, or `const`.
- A collection of `UnityEngine.Object` references. Those are serialized as references to a separate
  asset, so the nesting never happens.
- The package's `SerializableDictionary<TKey, TValue>` and `SerializableHashSet<T>` fields are not
  reported by the raw-collection check: their backing arrays are the shape Unity serializes. They
  are still walked for nested collections, so a `SerializableDictionary<string, List<Foo>>` field
  is reported by the nested-collection check.

## `WUH003`: null-propagation on a `UnityEngine.Object`

`UnityEngine.Object` overloads `==` so that a **destroyed** object compares equal to null. The C#
null-conditional and null-coalescing operators do not use that overload -- they test CLR null. So on
a destroyed object `obj?.Foo()` runs the member access and `obj ?? fallback` hands back the
destroyed object, both silently, and both at exactly the moment the guard was written for.

Six spellings are reported: `?.`, the null-conditional **index** `?[]`, `??`, `??=`, `is null` and
`is not null`. The message quotes back whichever one you wrote, so `?[]` is never reported as `?.`.

A pattern is the same mistake in different syntax -- `row is null` is a CLR null test, so a destroyed
object reads as alive -- and it is easy to reach for precisely because it looks like a null check
rather than an operator.

A **type** pattern is deliberately **not** reported. `row is Sprite` is not a null test at all: a
destroyed object keeps its managed wrapper and still matches, so there is no null test to correct.
That is the same reason [`WUH012`](#wuh012-a-serialized-row-dereferenced-without-a-test) refuses to
accept one as a guard.

```csharp
// WUH003: a destroyed window still gets Close() called on it.
editorWindow?.Close();

// Goes through the overload, so a destroyed window is skipped.
if (editorWindow != null)
{
    editorWindow.Close();
}
```

The signal is the **receiver's type, not the operator**. `Vector2? p; p?.x` is correct and common --
a nullable value type is what `?.` is for -- so a regex over `?.` reports mostly false positives.
This asks the semantic model whether the operand is assignable to `UnityEngine.Object`, including
through a generic constraint.

[`Objects.NotNull`](./utilities/helper-utilities.md) and `Objects.Null` are the package's
own tests and go through the overload.

### What it deliberately does not report

- A nullable value type, a `string`, or any type not assignable to `UnityEngine.Object`.
- An unconstrained generic `T`, which may not be a Unity object at all.
- A receiver whose **static** type is not a Unity object even if it holds one -- the rule is the
  static type, because that is what decides which `==` the compiler emits.

## `WUH004`: a null assertion that passes over a destroyed object

This is the same overload, failing the other way: the assertion **passes** over an object that is
gone. `NUnit.Framework.Assert.IsNotNull(destroyed)` is green about a thing that no longer exists, and
`NUnit.Framework.Assert.IsNull(destroyed)` fails about one that does not exist either.

```csharp
// WUH004: passes over a destroyed component.
Assert.IsNotNull(component);

// Goes through the overload.
Assert.IsTrue(component != null);
```

Reported for `IsNotNull`, `IsNull`, `NotNull`, `Null`, and `AreEqual` / `AreNotEqual` against a null
literal on either side. `Assert.That(x, Is.Null)` is a constraint expression and is not reported.

### Where it looks

**`NUnit.Framework` and nothing else.** Within that namespace the match is on any type whose name
_ends in_ `Assert`, not on `Assert` alone, so `CollectionAssert` and `StringAssert` are covered by the
same rule and so is a same-named type NUnit adds later.

### Why Unity's own `Assert` is excluded

`UnityEngine.Assertions.Assert` is **already destroyed-aware**, so reporting it would be a false
positive on correct code. Measured in a Unity 6000.4.6f1 editor against a destroyed `GameObject`,
with `Assert.raiseExceptions = true` and an `IsNotNull((string)null)` control that did fail:

| call on a destroyed object                           | result     |
| ---------------------------------------------------- | ---------- |
| `UnityEngine.Assertions.Assert.IsNull(destroyed)`    | **passes** |
| `UnityEngine.Assertions.Assert.IsNotNull(destroyed)` | **fails**  |

Both are the destroyed-aware answers, and both are the opposite of what the same calls answer for a
live object. Its `IsNull<T>` / `IsNotNull<T>` forward to a `UnityEngine.Object` overload that
compares through the `==` operator, where `NUnit.Framework.Assert.IsNull(object)` has no such
overload and genuinely tests CLR null. This is recorded because it reads as an omission: do not add
the `UnityEngine.Assertions` namespace back.

## `WUH005`: `UnityEngine.Random`

`UnityEngine.Random` is one process-global generator that every caller shares. Its state is not
out of reach -- `InitState` and `state` are exactly the two members that set and read it -- but they
move every other caller along with them, so **no test can replay one system's draws in isolation**.
A spawn table, a scatter or a procedural layout built on it produces a bug report that says
"sometimes the fruit lands inside the wall" and no way to reproduce it.

```csharp
// WUH005: nothing can replay this.
float angle = UnityEngine.Random.Range(0f, 360f);

// Seedable, serializable, and a test can substitute its own.
float angle = PRNG.Instance.NextFloat(0f, 360f);
```

The package ships [~20 generators behind `IRandom`](./utilities/random-generators.md), all
seedable and serializable, plus `PRNG.Instance`. Taking an `IRandom` field is what lets a test seed
it. `System.Random` is a different mistake with a different fix and is deliberately out of scope.

Swapping afterwards changes every call site at once, which is why the rule is cheapest to adopt at
zero uses. Port a range with care: `UnityEngine.Random.Range(x, x)` returns `x`, while
`IRandom.NextFloat(min, max)` throws when `max` is not greater than `min`. For a spread that may
legitimately be zero, draw with
[`NextFloatInRange`](./utilities/random-generators.md#ranges-a-designer-authored).

### Where it looks

Any member of `UnityEngine.Random` -- method, property or field -- and its nested `State` type,
wherever that type is named. Resolution is through the semantic model rather than textual, because
both dodges are free: `using R = UnityEngine.Random;` leaves no `Random.` token to grep for, and
`using static UnityEngine.Random;` leaves no qualifier at all.

`UnityEngine.Random.State` reports under **this same id** rather than one of its own, and its half of
the message is a different one: a type annotation draws nothing, so `PRNG.Instance` is no fix for it.
What that snapshot ties you to is the engine's single generator, which is the only thing it can ever
be resumed into. Hold a `RandomState` instead -- every `IRandom` hands one out through
`InternalState`, the generators take one back through a constructor, and it serializes.

**A second id was built for it and backed out on purpose.** Splitting the declaration off would have
walked it out from under every `#pragma warning disable WUH005` a consumer had already written around
a deliberate engine save and restore -- a package upgrade re-raising a warning they had answered,
which is exactly what the `WUH###` contract forbids. Do not propose the split again.

### What it deliberately does not report

- Code inside `UnityEngine.Random` itself, and inside this package's own
  [`UnityRandom`](./utilities/random-generators.md) adapter, whose entire job is to call
  it. The exemption is scoped to that one type, so the twenty seedable generators beside it are
  still covered.
- `System.Random`, which is a different mistake with a different fix.

## `WUH006`: a discarded `EffectHandle`

`ApplyEffect` hands back the `EffectHandle` that removes the effect. Two members return one:
`EffectHandler.ApplyEffect(AttributeEffect)`, and the `AttributeUtilities.ApplyEffect(this Object,
AttributeEffect)` extension that finds or adds the handler for you. Both answer `EffectHandle?`.
Where the effect is `ModifierDurationType.Infinite` -- the default a designer lands on, because a
duration is a number somebody has to choose -- nothing else expires it, and **the object carrying the
effect routinely outlives whatever applied it**: a summoner, a trigger volume or a cutscene director
applies a hold to the player and then goes away.

```csharp
// WUH006: if this effect is ever re-authored to Infinite, it can never come off.
player.ApplyEffect(immobilize);

// The handle outlives the applier.
_immobilizeHandle = player.ApplyEffect(immobilize);
```

Duration is authored data the compiler cannot see, so the rule is deliberately **not** gated on it.

### Where it looks

A discarded call **named `ApplyEffect`** whose return type is `EffectHandle` or `EffectHandle?`. The
name gate is there because the return type alone is too wide: `Attribute.Add`, `Attribute.Subtract`
and `EnsureHandle` hand back an `EffectHandle` with no undo obligation attached.

`TagHandler` declares no `ApplyEffect` at all. Its `ForceApplyEffect(AttributeEffect)` returns
`void`, so it never reaches this rule -- that is the member to call for an instant effect nothing
will ever need to take off.

### A handle-less wrapper of your own needs a suppression

`ApplyEffectsNoAlloc` is a differently named member on a different type, not an overload of
`ApplyEffect` -- and it is **not** exempt. Its two handle-less overloads
(`ApplyEffectsNoAlloc(this Object, List<AttributeEffect>)` and the `IEnumerable<AttributeEffect>`
one) each loop over `effectHandler.ApplyEffect(...)` and drop the handle, so both carry an explicit
`#pragma warning disable WUH006` around the loop. Any wrapper you write in the same shape will need
the same suppression, with a reason.

Prefer the sibling overload where the handles matter:
`ApplyEffectsNoAlloc(this Object, List<AttributeEffect>, List<EffectHandle>)` fills a buffer you own,
and `ApplyEffects` returns the list.

## `WUH007`: a discarded coroutine handle

`StartCoroutine` returns the only thing that can stop the work, and the only thing that can answer
"is this already running". Drop it and `StopAllCoroutines` is the sole remaining lever -- which also
stops the coroutine doing the stopping.

The rule matches on the **return type**, not on a method name. Measured in the tree this came from,
the package's own periodic-job and delay helpers each outnumbered raw `StartCoroutine`, so a
name-only rule saw 9 of 44 call sites. Matching `UnityEngine.Coroutine` covers
`MonoBehaviour.StartCoroutine`, this package's `StartFunctionAsCoroutine`,
`ExecuteFunctionAfterDelay`, `ExecuteFunctionNextFrame` and `ExecuteFunctionAfterFrame`, and any
starter of your own, with no list to keep in sync.

Where one owner starts many, a `List<Coroutine>` the owner clears where its state ends is the answer,
not a bigger guard. A site that must outlive its starter should say so with a suppression carrying a
reason.

Reassigning a field over a live handle -- the shape that produces "it got faster every time I
re-triggered it" -- is a dataflow question and is **not** reported.

## `WUH008`: a `TryXxx` `out` value read without testing the call

```csharp
// WUH008: reads whatever the callee left in the slot on the path it failed.
_ = map.TryGetValue(key, out Thing thing);
thing.DoSomething();
```

The compiler already forces the callee to write every `out` before it returns, so the slot is never
_unwritten_ -- it is **unspecified**. The BCL happens to write `default` on failure. **Nothing
obliges anyone else's `TryXxx` to**, and this package ships plenty of them, so the same shape over
its own API reads whatever the callee left in the slot. The failure is quiet in the worst way: a
`default` struct or a `0` count is a plausible value, so the symptom is wrong behaviour rather than
a crash.

It is the mirror of the rule the package holds about writing an `out`: assign it immediately before
each `return`, never once at the top, because an up-front assignment disables the compiler's
definite-assignment check. Reading the `out` after `false` throws that away from the caller's side.

### What it deliberately does not report by default

- `out _`. A discard has nothing to read.
- A discarded call whose named `out` is never read afterward -- `_ = set.TryAdd(x, out Thing unused);`
  is a legitimate "add if absent". A stricter opt-in reports these; see below.
- `if (TryX(out v)) { ... }`, `if (!TryX(out v)) { return; }`, `while (TryX(out v))`, or any other
  shape where the `bool` reached a condition, a local, a field, an argument or a return. That is the
  overwhelming majority and reporting it would make the rule unusable.
- A read that precedes the call in source order but reaches it on a later loop iteration. Pairing is
  positional within one operation block rather than through a control-flow graph, which is sound for
  the shape the rule is about -- call, then read -- and refuses to guess about the rest.
- An `out` bound to another object's field (`TryFill(out other.Field)`). Only a local, a parameter,
  a `static` field or one reached through `this` names a single storage slot; the field _symbol_ is
  shared by every instance, so tracking `a.Field` and `b.Field` under it would pair a binding on one
  object with a read of another.

### Stricter opt-in: a named `out` that is never read

A discarded `TryXxx` call still names a local that nobody reads. The value is unused, so `out _`
states the intent and removes the dead slot. Enable the stricter shape per repository or project:

```ini
[*.cs]
unity_helpers_wuh008_stricter = true
```

The option reports only a named local, only when the call's `bool` was discarded, and only when no
read of the value the call wrote follows before a definite write ends the slot. A conditional or
short-circuit write does not end the slot, and a read captured by a lambda or local function counts.
A field or parameter target, a discard, and a tested call stay quiet. The default stays off because
`_ = set.TryAdd(x, out Thing unused);` is a legitimate "add if absent" whose `out` is incidental.

## `WUH009`: a teardown's `base` call that is not last

```csharp
protected override void OnDestroy()
{
    base.OnDestroy();   // drops the singleton registration, releases the messaging token
    Announce(...);      // now has nothing to announce through
}
```

There is a real asymmetry here, and it is why "always call base first" is wrong advice:

- **Setup chains base-first.** The base has to have registered before the body uses what it
  registered.
- **Teardown chains base-last.** The body has to finish using it before the base takes it away.

Reported in an `override` of `OnDestroy`, `OnDisable`, `OnApplicationQuit` or `Dispose()` when the
`base` call has executed statements after it. Top-level checks retain their statement ordering;
nested calls use control flow to follow reachable successors and `finally` cleanup. Work on another
branch, or after an early return that bypasses it, does not make a nested call report. Local function
bodies, empty statements and a bare `return;` do not count. There is deliberately **no** allow-list for a body that "only logs afterwards":
moving one line is cheaper than a suppression, and an exception list reads as permission.

WUH009 also follows a bare rethrow into an enclosing catch and its normal continuation, including
exceptional dispatch after a base call inside `finally`. Provably unrelated catch types are excluded;
unknown compatibility remains conservative. A catch that consumes the exception before the `finally`
does not dispatch it outside that statement. An intervening `finally` without a normal exit replaces
the original exception; its replacement is analyzed separately. Outer filters are evaluated before
the completed `finally`, so only the selected handler and its continuation count as following work.
A sibling catch cannot handle a rethrow from another handler in the same try statement.

Null constants dispatch `NullReferenceException`. Local and parameter references retain their
declared subtype plus the null alternative; catches consume the alternatives separately. Effectful throw operands stay conservative, including calls,
getters, user conversions, user constructors and constructor-argument evaluation. Direct parameterless
core exception constructions retain their known exception type.

This CFG policy follows explicit throw/rethrow edges and normal continuations. A call without an
explicit throw edge does not gain an inferred exception edge; analysis of exceptions raised inside
called methods or getters remains outside this qualification under issue #1200.

The message quotes the `base` call exactly as it was written, arguments included, rather than
reconstructing a parameterless one.

`Dispose` counts at the **parameterless arity only**. `Dispose(bool disposing)` is the BCL's own
disposal protocol -- `Stream`, `HttpContent`, `DbConnection` -- where chaining
`base.Dispose(disposing)` first is the documented convention rather than a mistake.

No mirror rule for setup exists, here or anywhere else in the package. Ordering `Awake` and
`OnEnable` base-first is still right; nothing checks it for you.

## `WUH010`: a dictionary indexer read (opt-in)

**This is the one member of the family that is off by default.** Reading a key you know is present
is correct and ubiquitous, so an on-by-default rule here would bury the other eleven on your first
build. Turn it on when you want the discipline:

```xml
<Rule Id="WUH010" Action="Warning" />
```

A key indexer has nothing to return for a key that is absent. `Dictionary<K, V>` throws
`KeyNotFoundException`; `TryGetValue` reports and hands you the value in the same lookup.

```csharp
// WUH010: throws for a key nobody guaranteed was there.
Thing thing = _byId[id];

// One lookup, and the absent key is handled where it happens.
if (!_byId.TryGetValue(id, out Thing thing))
{
    return;
}
```

`if (map.ContainsKey(k)) { Use(map[k]); }` is **still reported**, deliberately. Proving the guard
covers the read needs dataflow, and the shape it would exempt is a double lookup that `TryGetValue`
collapses into one — both point the same way.

### `match.Groups["name"]`, which is worse than throwing

`GroupCollection`'s string indexer does not throw. It returns a **non-participating** `Group` whose
`Value` is `""`. So a group name the pattern does not declare — a typo, or a rename of the named
group in the regex above — reads as an ordinary miss, forever, with nothing red. `TryGetValue`, or
testing `Group.Success`, makes it visible.

`GroupCollection` implements `IReadOnlyDictionary<string, Group>` only from .NET Core 3.0, and not
on the netstandard2.1 profile Unity compiles against — so the interface test alone would report this
in a modern unit test and nowhere a consumer builds. The analyzer matches the type by name as well,
which is why it fires where it matters.

### What it deliberately does not report

- A **write**: `map[key] = value` is add-or-update and has no better `Try` form. An interface-typed
  write and an object-initializer `["a"] = 1` are the same.
- A compound read-modify-write **is** reported (`map[key] += 1`, `map[key]++`, `map[key] ??= v`):
  the read half throws exactly as a bare read does. The counting idiom becomes
  `map[key] = map.TryGetValue(key, out int count) ? count + 1 : 1;`.
- An indexer on a `List<T>`, an array, a `string`, a `Span<T>`, or a `SortedList`'s `Values`.
- `match.Groups[0]`, which is an `int` index and always present.

### The package holds its own production code to it

`Generator~/CheckProjects.ruleset` enables `WUH010` for all **five** local check projects, where
warnings are errors: `TypeCheck` (`Runtime/`), `EditorCheck` (`Editor/`), `TestCheck`
(`Tests/Runtime/`), `EditorTestCheck` (`Tests/Editor/`) and `IntegrationCheck`
(`Runtime/Integrations/`).

The test trees were exempt until
[#653](https://github.com/Ambiguous-Interactive/unity-helpers/issues/653): 286 of the 346 sites the
rule first reported were in `Tests/`, dominated by fixtures whose subject _is_ the indexer, and
rewriting `Assert.AreEqual(1, map["a"])` in a dictionary's own test deletes what it tests. Ten such
fixtures now carry a file-level `#pragma warning disable WUH010` naming the subject; the rest read
through `Tests/Core/DictionaryAssertions.ValueFor`, which fails naming the key.

`Runtime/Integrations/` is the fifth and newest, added with the project that compiles it
([#687](https://github.com/Ambiguous-Interactive/unity-helpers/issues/687)) -- until then no check
project compiled that tree at all, so no `WUH###` rule had ever run there. It contributes zero
`WUH010` sites.

## `WUH011`: changing a serialized string comparer after use

`SerializedStringComparer` is mutable so Unity can serialize and author its `compareMode`. A
collection retains the comparer instance it receives. Changing the mode after construction changes
where future lookups search without moving keys already stored under the old hash, so a present key
can become unreachable.

```csharp
SerializedStringComparer comparer = new(
    SerializedStringComparer.StringCompareMode.OrdinalIgnoreCase
);
Dictionary<string, Item> items = new(comparer) { ["Alpha"] = item };

// WUH011: items already chose buckets with the previous mode.
comparer.compareMode = SerializedStringComparer.StringCompareMode.Ordinal;
```

Freeze the comparison rule when the collection takes ownership, or finish configuring it first:

```csharp
Dictionary<string, Item> items = new(comparer.Freeze()) { ["Alpha"] = item };
```

The rule follows a local, parameter, or directly referenced field through straight-line code in one
lexical block. It recognizes `Dictionary`, `HashSet`, and `ConcurrentDictionary`, resets when the
variable is rebound, and stays quiet before collection construction or after `Freeze()`. Keeping
the use and write in one block is deliberately conservative: it avoids claiming that mutually
exclusive branches both ran. Aliases, custom collections, and ownership passed between methods are
outside its local flow scope.

## `WUH012`: a serialized row dereferenced without a test

A serialized `List<T>` or `T[]` of references is **untrusted data**. Delete or rename the asset a
row names -- or take a component off a prefab, which is a far more ordinary edit -- and Unity leaves
the row behind, empty. No editing session has to have happened for "the list is authored correctly"
to stop being true.

<!-- doc-sample: compiles -->

```csharp
public sealed class KeycapDefinition : ScriptableObject
{
    public void Load() { }
}

[SerializeField]
private List<KeycapDefinition> _keycaps;

private void OnEnable()
{
    foreach (KeycapDefinition keycap in _keycaps)
    {
        // WUH012: one deleted keycap takes out everything after this loop in OnEnable.
        keycap.Load();
    }
}
```

Guarding the **list** is not guarding the **rows**: `if (_postProcessors != null)` still throws on
the first empty row. Test the row, or drop the null rows once and walk them forever after:

```csharp
private void Awake()
{
    _keycaps.RemoveAll(keycap => keycap == null);
}
```

Compaction counts as the guard on purpose. Where a list is walked more than once, testing each row
in each walk is the worse of the two repairs, and a rule that makes the code worse in order to be
satisfied is a rule people route around. A null test anywhere in the walk's body clears the rule
too: once the author has treated the row as an input, where the test belongs is theirs. `if (!row)`
counts, because `UnityEngine.Object`'s implicit `bool` conversion is the same native aliveness check
`==` performs.

The rule asks the symbol whether the element type derives from `UnityEngine.Object`, so an alias, a
constrained type parameter, or a base class of your own reaches it. It looks at `foreach` over a
field the Unity serializer accepts: a `[NonSerialized]` field, a private field with no
`[SerializeField]`, and a local copy are outside it.

### One hop through a method parameter

The same walk is reported when a serialized field is handed to a method that walks the parameter:

```csharp
private void OnEnable()
{
    Walk(_keycaps);
}

private void Walk(List<KeycapDefinition> keycaps)
{
    foreach (KeycapDefinition keycap in keycaps)
    {
        keycap.Load(); // WUH012: the caller passed a serialized field.
    }
}
```

The analyzer records a parameter as untrusted when a call passes a serialized field of the right
element type, then reports the unguarded walk in that method. A local list, a non-serialized field,
a caller or callee `RemoveAll`, and a row test all stay quiet. Propagation stops after one hop; a
method that forwards its parameter again is not followed.

## `WUH013`: a counting loop that could be a `foreach`

`foreach` over an **array** or a **`List<T>`** allocates nothing: the array form compiles to an
indexed loop, and `List<T>` returns a struct enumerator the JIT keeps on the stack. So a counting
loop over either, whose body only ever uses the index to reach into that same sequence, says less
than `foreach` does for no benefit. Other concrete collections also qualify when the compiler
binds a public `GetEnumerator()` returning a value type, and its element type matches the indexer.
The compiler checks `MoveNext` and `Current`, including inherited and hidden members; a method
called `GetEnumerator` alone is insufficient. Integer-keyed dictionaries do not qualify because
their indexer returns values while enumeration returns key/value pairs.
This rule proves the enumeration shape avoids boxing; it does not measure allocations inside
a custom collection's enumerator methods.

```csharp
// WUH013: the index is only ever used to index rows.
for (int index = 0; index < rows.Length; ++index)
{
    Process(rows[index]);
}

foreach (Row row in rows)
{
    Process(row);
}
```

**The counting loop is the right shape more often than not**, which is why this is off by default.
It is not reported when:

- the sequence is an **interface** -- `IReadOnlyList<T>` and `IList<T>` hand back
  `IEnumerator<T>`, which **boxes**, so the counting loop is the allocation-free one;
- the body uses the index for anything else -- reporting it, offsetting it, indexing a second
  collection with it;
- the walk is not the ordinary forward one: a non-zero start, a stride other than one, or backwards;
- the body writes to the sequence, replaces it, or directly mutates the iterated list, including
  in-place compaction through a different index;
- the body calls an unknown instance method on a custom collection, or exposes the sequence through
  a local, tuple, array, assignment, or argument that may permit mutation through an alias.

A bound cached in a single local declaration before the loop also qualifies, such as
`int count = rows.Count;`, even when unrelated statements sit between the declaration and the loop.
The rule keeps indexed traversal when the body changes that local, when an intervening statement
calls, awaits, reads a property, creates an alias, or writes the sequence or cache, or when the
cached expression covers only part of the sequence.

The discriminator is the sequence's **type**, which is why this cannot be a source linter: the loop
over `List<T>` and the identical loop over `IReadOnlyList<T>` are the same tokens and opposite
answers.

Turn it on with `<Rule Id="WUH013" Action="Warning" />` in `Assets/Default.ruleset`. It remains
**off by default for consumers**. The package enables it in all five local check projects after
[#671](https://github.com/Ambiguous-Interactive/unity-helpers/issues/671). The closing inventory
contained 306 sites: 187 in `Editor/`, 95 in `Tests/`, and 24 in `Runtime/` (22 in integrations).
A persistent audit found 12 additional sites in Editor files excluded from normal host compilation
for old Unity reference gaps, with three more pool loops in `SINGLE_THREADED`, bringing the complete inventory to 321. The audit checks all ten
excluded production files and requires a reporting control beside an unresolved API in the same
compilation. Its separate negative control proves those sources can fail the gate.
The custom-enumerator and cached-bound extension also covers NativeArray color scans,
TypeCache discovery, and pooled component collection. These traversals keep their element order;
no player throughput improvement is claimed.
Ordinary reads now use `foreach`; mutation-sensitive loops keep indexed traversal. If a callback
can mutate the sequence indirectly, keep the indexed loop with a narrowly scoped suppression
that explains the callback path. Negative controls require `WUH013` to fail every check tree.

## `WUH014`: a disposable `struct`'s `Dispose` that assigns

The same rule covers the actual `IAsyncDisposable.DisposeAsync` implementation, including explicit
implementations and assignments after an `await`. Classes, unrelated overloads, and deferred local
functions keep their existing behavior. The warning remains enabled by default and suppressible.

`readonly` on a disposable `struct` settles one half of copy safety and not the other. It stops a
struct tracking "have I been disposed?" in one of its own fields, where the flag is per **copy** and
a copy handed to a method cannot see that the original finished. It says nothing about a scope that
captures a global and restores it from its own field: every copy agrees about _what_ to put back and
none of them about _whether it already has_, so a second `Dispose` re-imposes a value the world has
moved past — which reads as "something else changed it back".

```csharp
// WUH014: readonly, and still wrong. Every copy re-applies this.
public readonly struct ActiveTextureScope : IDisposable
{
    private readonly RenderTexture _previous;

    public ActiveTextureScope(RenderTexture next)
    {
        _previous = RenderTexture.active;
        RenderTexture.active = next;
    }

    public void Dispose() => RenderTexture.active = _previous;
}

// No assignment: the scope hands an id back to the owner that issued it, and ids are never reused,
// so a stale copy's release is a no-op.
private static readonly RestorableGlobal<RenderTexture> ActiveTexture =
    new RestorableGlobal<RenderTexture>(
        () => RenderTexture.active,
        value => RenderTexture.active = value
    );

using (ActiveTexture.Borrow(next)) { /* ... */ }
```

[`RestorableGlobal<T>`](./utilities/helper-utilities.md#restorableglobalt) ships for
exactly this, at any nesting depth and in any disposal order.

### Where the line is drawn

The signal is an assignment inside a struct's actual `IDisposable.Dispose` or
`IAsyncDisposable.DisposeAsync` implementation. What decides it is the assignment's **target**:

| Target                                      | Reported | Why                                                     |
| ------------------------------------------- | -------- | ------------------------------------------------------- |
| One of the struct's own instance fields     | Yes      | Every copy carries its own, so every copy re-runs it.   |
| A `static` field or property, anywhere      | Yes      | It outlives every copy, and each copy re-imposes it.    |
| A local declared inside `Dispose`           | No       | Nothing outside the call can see it.                    |
| A member of an object the struct references | No       | That object is shared by every copy — where it belongs. |
| An array or indexer element                 | No       | Same: the array is the shared thing.                    |

That fourth row is the important one. A `struct` whose `Dispose` mutates something it holds a
**reference** to is the correct shape, and it is how every disposable this package ships works —
`SemaphoreLease`, `PooledResource<T>`, `IndentLevelScope`. Giving a claim back is a **call** to
whoever issued it, not an assignment.

### What it deliberately does not report

- A `class`. One instance, one `_disposed` flag, and the flag works.
- `Dispose(bool disposing)`, which is the BCL's own protocol and a class's shape.
- An assignment inside a lambda or a local function declared in `Dispose`, whose body runs somewhere
  else.
- A write through a `ref` local that aliases a field. Tracking that is a dataflow question, and a
  rule that guesses is a rule people route around.
- A scope that restores through a **captured delegate** rather than an assignment. The mechanical
  signal cannot see it; the fix is the same one.

It pairs with "a disposable struct is `readonly`" rather than replacing it — the project this was
measured on had the `readonly` half passing on all three offenders. On by default: measured across
this package's `Runtime/`, `Editor/` and `Tests/` at **five findings in three types**, which is far
from the "the rule is right and the shape is everywhere" bar that puts `WUH010` and `WUH013` behind
an opt-in ([#627](https://github.com/Ambiguous-Interactive/unity-helpers/issues/627)).

## `WUH015`: an invalid Unity lifecycle signature

Recognized Unity callback families include lifecycle, physics, rendering, animation, audio, input,
application, transform, legacy network, and editor-window messages. Ancestry and parameter types are
semantic: aliases, partial classes, generic bases, and separately compiled ancestors work without
source-text guesses. Each owning Unity type has its own callback set.

```csharp
private int Awake() => 1; // WUH015: use void.
private void OnCollisionEnter(Collider other) { } // WUH015: use Collision.
```

Accepted coroutine forms and optional collision arguments are preserved. A method's static/generic
shape, ref return, or wrong argument type is reported. Overrides and explicit interface
implementations remain governed by their declared contracts. Uncertain coroutine forms, including
`IEnumerator` returns on 2D collision and trigger messages, remain unreported to avoid unsupported
warnings based on missing documentation. This is conservative diagnostic coverage, not exhaustive
engine-contract validation or proof that a Unity version or configuration dispatches a callback.

## `WUH016`: a hidden inherited Unity callback

A derived callback with the same parameter signature as an ancestor callback is reported even when
the base callback is private or comes from another assembly. Use a virtual base callback and an
override with an explicit base call when both implementations must run. An actual override is
accepted; intentional hiding can be suppressed.

The [Unity Method Analyzer window](./editor-tools/unity-method-analyzer.md) now presents
these compiler diagnostics alongside the compiler's ordinary inheritance diagnostics. Its regex
source scanner is retired. Both rules are warnings, enabled by default and suppressible through
standard compiler controls or the package's existing test-only `SuppressAnalyzerAttribute`.

## `WUH017`: a `GetComponent` compared against null

A same-object `GetComponent<T>()` compared against null -- `GetComponent<T>() != null`,
`GetComponent(typeof(T)) == null`, `is null`, `is not null`, in either operand position -- asks
only whether one is present, and that is `TryGetComponent`'s question. Unity documents that
`GetComponent` allocates in the Editor when the component is absent and `TryGetComponent` does not:
a cost no player profiler run will ever show you, paid on every editor frame that takes the absent
branch. The comparison discards the component it found, so nothing is lost by switching.

```csharp
// WUH017: allocates on every absent frame, and the result is thrown away
if (GetComponent<SceneContext>() == null)
{
    gameObject.AddComponent<SceneContext>();
}

// the same question, without the allocation
if (!TryGetComponent(out SceneContext _))
{
    gameObject.AddComponent<SceneContext>();
}

// where only the answer is wanted, the package's own utility reads the same
Assert.IsTrue(gameObject.HasComponent<SpriteRenderer>());
```

The rule matches the **callee symbol**, not the name. Three different methods are spelled
`GetComponent`, and only the ones with a `Try` counterpart that means the same thing are reported:
the generic form and the `System.Type` form declared on `UnityEngine.Component` and
`UnityEngine.GameObject`. `GetComponentInChildren`/`GetComponentInParent` are not reported -- there
is no `TryGetComponentInChildren`, and the package's `HasComponent` forwards to
`TryGetComponent`, which searches one object -- and neither is `GetComponent(string)` nor the
package's own `Helpers.GetComponent<T>`, whose null comparison tests the _target_ (it returns
`default` for a target that is neither a `GameObject` nor a `Component`) rather than asking an
existence question. `GetComponentInChildren<T>() != null` stays as written; the fix this rule names
must exist where the diagnostic fires.

### Stricter opt-in: stored or used results

A result that is assigned, returned, passed or otherwise used still pays the Editor allocation on
the absent path. Enable the stricter shape per repository or project:

```ini
[*.cs]
unity_helpers_wuh017_stricter = true
```

It reports the same same-object searches as the default shape, including the `System.Type` form,
but only when the result is used. A null comparison keeps its single default report, and a discarded
call, a hierarchy search, `GetComponent(string)`, and the package's own `Helpers.GetComponent<T>` stay
quiet. The default stays off because a one-time `Awake` cache is a common, intentional use.

## `WUH018`: implicit string comparison policy (opt-in)

The string `==` and `!=` operators use ordinal, case-sensitive comparison. That behavior is often
correct, but the source does not show whether the choice is deliberate. Enable `WUH018` when a
project requires every non-null string comparison to state its policy:

```xml
<Rule Id="WUH018" Action="Warning" />
```

```csharp
// WUH018: the intended policy is not visible.
if (mode == "Deserialize") { }
if (mode.StartsWith("Deserialize")) { }

// The protocol token is ordinal and case-sensitive.
if (string.Equals(mode, "Deserialize", StringComparison.Ordinal)) { }
if (mode.StartsWith("Deserialize", StringComparison.Ordinal)) { }
```

The rule reports the `==` and `!=` operators when both operands resolve to `System.String`, and the
`string.Equals`, `string.Compare`, `StartsWith`, `EndsWith`, `IndexOf`, `LastIndexOf`, `ToLower()`
and `ToUpper()` methods when the selected overload states neither a `StringComparison` nor a
`CultureInfo`. It does not report null checks, pattern checks, `object.ReferenceEquals`, non-string
operands, user-defined equality operators, overloads that pass a policy or culture, `char` overloads,
or the `Invariant` methods. It is off by default because implicit equality is valid and common;
the diagnostic is an explicit-policy audit, not a claim that one policy is wrong.

The package enables this rule, together with `WUH010` and `WUH013`, in every package-owned .NET
project. Both analyzer implementations and their tooling self-host the shipped analyzer binaries;
the five Unity source gates cover Runtime, Editor, integrations, runtime tests, and editor tests.
All owned code therefore enforces these shared policies while the consumer defaults remain unchanged.

## `WUH019`: repeated stable loop bound (opt-in)

Cache a stable `Length`, `LongLength`, `Count`, `childCount`, `arraySize`, or array dimension
(`GetLength` / `GetLongLength` with a constant dimension) in a named local before
an indexed loop. This avoids repeated getters and makes a snapshot explicit. Keep `foreach` when
an allocation-free enumeration fits; `WUH013` still applies independently.

```xml
<Rule Id="WUH019" Action="Warning" />
```

```csharp
int rowCount = rows.Count;
for (int index = 0; index < rowCount; index++)
{
    output[index] = rows[index];
}
```

The semantic check covers arrays, strings, spans, memory, concrete standard-library collection
getters, borrowed interface `Count` getters, Unity `Transform.childCount`, and
`SerializedProperty.arraySize`. It checks `for` conditions, including arithmetic bounds. An
interface `Count` getter can execute user code, so cache the bound only when it is stable **and**
the getter is safe to read fewer times. A getter that increments a counter, logs, or mutates state
can return the same value every call and still change behavior when the calls disappear. Otherwise
keep a live `while (index < rows.Count)` loop. A backwards walk is not live unless it re-reads the
current bound and the removal contract permits it. It leaves unknown getters and receiver expressions alone.
It does not advise hoisting a conditionally evaluated bound ahead of a null guard, a receiver
replacement, direct collection mutation, an alias or unknown-code escape, callbacks over mutable
collections, aliases declared before traversal, concurrent collections, or traversal that yields
or awaits while a caller can mutate the collection. Mutable collection loops that invoke other code are conservative: standard collection calls can
invoke user equality code, and separate parameters can alias the same collection at runtime. The
analyzer does not prove a call graph pure. Callback-sensitive loops accept only known primitive
operation shapes; unknown constructions, implicit disposal or enumeration, dynamic access, custom
event accessors, interpolation, deconstruction, and user operators are left alone.
Unknown interface and callback-capable dictionary indexers also retain live bounds. Concrete
`List<T>` indexers have no callback dispatch. Field receivers used around unknown calls are
conservative because those calls can replace fields.
Array element writes are safe: they do not change the length. Known array dimensions are stable;
a changing dimension argument is not a cacheable bound.

Live bounds remain deliberate in pool purges, callback-driven collection walks, serialized-array
rows removed while traversal continues, iterators, and activation traversals whose Unity callbacks
can change the hierarchy. Do not cache these sizes without changing the traversal contract.
A suppression should name the changing state when a callback or alias is outside the analyzer's view.

### Mutable-bound opt-in

A forward loop whose body directly changes the collection it walks is the live-bound shape the
default rule leaves alone. Enable the review per repository or project:

```ini
[*.cs]
unity_helpers_wuh019_mutable_bound = true
```

It reports a direct count-changing call on the bound's receiver, such as `Add`, `AddRange`,
`Insert`, `InsertRange`, `Remove`, `RemoveAt`, `RemoveRange`, `RemoveAll`, `Clear`, `Push`, `Pop`,
`Enqueue`, `Dequeue`, or a set operation. A live `while` loop or a backwards walk is the usual
repair when the traversal contract permits it. A custom mutator, an alias, and a mutation inside a
lambda or local function stay quiet because the analyzer cannot prove the alias is the same slot.
A `ref` or `out` escape of the receiver is reported.

The policy is off by default. Production TypeCheck, EditorCheck, and IntegrationCheck enable it
through `Generator~/ProductionCheckProjects.ruleset`, which imports the shared policies. Test and
tooling projects keep the shared ruleset. WUH019 promotion is limited to those production projects: explicitly listing a diagnostic in
`WarningsAsErrors` enables it even when a shared ruleset says `None`.
The excluded-production-source audit runs WUH013, WUH019, and WUH021 and requires a reporting
control for each beside an unresolved API in the same compilation. Known host reference gaps
cannot silently bypass these collection-size rules in the nine audited production sources.

## `WUH020`: hard stack and queue reads

Use `Stack<T>.TryPop`, `Queue<T>.TryDequeue`, and their `TryPeek` methods when the target
framework exposes them. These methods make the empty case explicit without throwing.
Shared `Stack<T>` and `Queue<T>` still require synchronization between threads.

```csharp
// WUH020: an empty queue throws.
int item = queue.Dequeue();
Process(item);

// Handle the empty case through the boolean result.
if (queue.TryDequeue(out int item))
{
    Process(item);
}
```

The analyzer resolves the invoked method to the generic .NET stack or queue types. A custom
`Pop`, `Peek`, or `Dequeue` method, even on a class named `Stack`, stays outside the rule. A
method hidden by a derived custom type also stays outside it; an inherited .NET method remains
covered, including through a constrained generic type parameter. An alternative must be accessible,
return `bool`, and accept exactly one `out` parameter
matching the hard method's return type. Older target frameworks without these APIs are exempt.
Non-generic collections without Try methods are exempt as well. Concurrent stacks and queues
already expose Try methods for these operations, which produce no diagnostic.

A separate `Count` guard does not exempt a hard read: the rule requires the available Try API
even when a caller knows the collection is populated. A guard can also become stale if another
caller changes the collection. The diagnostic is on by default, suppressible, and a warning.
There is no automatic fix because choosing what happens when the collection is empty requires
caller policy. Checking the boolean result also avoids [`WUH008`](#wuh008-a-tryxxx-out-value-read-without-testing-the-call).

## `WUH021`: repeated collection Count (opt-in)

This policy covers repeated size observations: collection counts, known lengths, and LINQ counts.

Read `Count` once when a guard and later work require one snapshot:

```csharp
// WUH021: two observations for one capacity decision.
if (values.Count > 0)
{
    Reserve(values.Count);
}

int count = values.Count;
if (count > 0)
{
    Reserve(count);
}
```

The rule recognizes these semantic contracts when the target framework exposes them:

| Size member                 | Known types                                                                                                                               |
| --------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- |
| `Count` property            | .NET `ICollection<T>`, `IReadOnlyCollection<T>`, and non-generic `ICollection` implementations, including `List<T>` and `ArraySegment<T>` |
| `Length` and `LongLength`   | Arrays, including multidimensional arrays and receivers typed as `System.Array`                                                           |
| `Length`                    | `string`, `Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `ReadOnlyMemory<T>`, `StringBuilder`, `ImmutableArray<T>`, and `ReadOnlySequence<T>` |
| `Count()` and `LongCount()` | Non-predicate `System.Linq.Enumerable` overloads on one source                                                                            |

Collection contracts include inherited interfaces and constrained generic receivers. Standard
`List<T>` exposes `Count`, rather than `Length`. Custom members with these names outside the
known contracts are exempt. Missing optional framework types require no new reference.

```csharp
// WUH021: enumeration may execute twice.
if (items.Count() > 0)
{
    Reserve(items.Count());
}

int itemCount = items.Count();
if (itemCount > 0)
{
    Reserve(itemCount);
}
```

Both extension-call and static `Enumerable.Count(items)` forms identify the same constructed
method and source. Count and LongCount are distinct contracts: their result widths and overflow
behavior differ. A property Count and Enumerable.Count are also kept separate. Predicate counts,
`Queryable`, parallel LINQ, custom Count methods, different generic element contracts, and
factory/property receivers whose identity is unknown are exempt. The rule does not track aliases.
Enumeration can invoke callbacks, so a count call discards observations of other receivers;
a repeated count of the same source is still reported when one snapshot is intended.
It follows the same local, parameter, or field receiver along uninterrupted evaluation paths,
including guards, conditional expressions, and call arguments. Reference casts retain receiver
identity when the invoked member remains the same. Interface dispatch on an unsealed receiver
can select a different implementation, so it does not merge a class Count with an interface Count.
A sealed receiver can establish that mapping. Distinct explicit Count implementations remain
separate observations.

Calls, mutations, unknown getters, user operators, and constructors interrupt observations.
Unfamiliar operation shapes are opaque boundaries, including implicit coalesce conversions and
record clones. Static field access can run a type initializer and also interrupts earlier reads.
Constructors run before their initializers; nested functions start with independent state.
Loop and exception boundaries do not carry earlier observations into later paths.
This conservative analysis does not prove size observations pure or thread-safe. Interface getters
and enumeration can execute custom code; enumeration can be expensive, stateful, or one-shot.
Concurrent observations can differ even without a visible mutation.
A snapshot does not synchronize a collection. Suppress intentional repeated observations or
repeated enumerations when one snapshot would change the intended behavior. There is no automatic code fix.

This suppressible warning is off by default for consumers. Enable it with
`<Rule Id="WUH021" Action="Warning" />` in a project ruleset. Production TypeCheck,
EditorCheck, and IntegrationCheck enable and promote WUH021 alongside WUH019 through
`Generator~/ProductionCheckProjects.ruleset`; tests and tooling retain the shared opt-in policy.
Compiler controls require both production diagnostics and their absence in shared projects.
The existing excluded-source audit also enforces WUH021 in its nine production subjects and
requires a separate reporting control alongside known unresolved host APIs.

## Turning one off

Suppress a single call site whose lookup is genuinely cold:

```csharp
#pragma warning disable WUH001
return ColdCache.GetOrAdd(key, CreateOnce);
#pragma warning restore WUH001
```

Or turn the rule off for the whole project in `Assets/Default.ruleset`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<RuleSet Name="Project analyzer rules" ToolsVersion="15.0">
  <Rules AnalyzerId="WallstopStudios.UnityHelpers.Analyzers"
    RuleNamespace="WallstopStudios.UnityHelpers.Analyzers">
    <Rule Id="WUH001" Action="None" />
    <Rule Id="WUH002" Action="None" />
    <Rule Id="WUH003" Action="None" />
    <Rule Id="WUH010" Action="Warning" />
    <Rule Id="WUH011" Action="None" />
    <Rule Id="WUH012" Action="None" />
    <Rule Id="WUH013" Action="Warning" />
    <Rule Id="WUH014" Action="None" />
    <Rule Id="WUH018" Action="Warning" />
  </Rules>
</RuleSet>
```

An IDE or standalone .NET build can set `dotnet_diagnostic.WUH001.severity = none` in
`.editorconfig` instead.

## Related

- [Serialization diagnostics](./serialization/serialization.md): the `WPROTO###` family
- [Reflection performance](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/reflection-performance.md): where these caches are used most

## `WUH022`: boxing a disposable value type

A conversion from a disposable struct to `IDisposable`, `object`, `ValueType`, or another
implemented interface boxes a copy. Nullable disposable values box when present; a constrained
generic conversion can box its value-type instantiations; reference-type instantiations and empty
nullable inputs do not allocate a box. The warning reports the compiler's
boxing conversion, including arguments, returns, casts, and collection elements.

```csharp
// WUH022: the interface variable adds a boxed scope allocation.
using IDisposable scope = DisposableScope.Create(Cleanup);

// Retain the concrete value type.
using DisposableScope concreteScope = DisposableScope.Create(Cleanup);
```

A generic helper constrained to `IDisposable` can call `Dispose` without converting its parameter
to an interface variable. Concrete copies, direct `using`, class-to-interface conversions,
unboxing, and structs that do not implement `IDisposable` remain unreported. Intentional interface
boundaries can use a narrow suppression; for example, a nongeneric `IEnumerator.Current` must
return `object`. Explicit `IEnumerable.GetEnumerator` and `IDictionary.GetEnumerator` returns are excluded because
the interface protocol requires boxing a value enumerator. Ordinary public methods returning an
enumerator interface remain reportable. Generated code follows the analyzer family's exclusion policy.

This policy is a warning about allocation, not a proof of exclusive ownership. The package retains
its runtime copy-safe disposal guarantees when the analyzer is disabled or suppressed. C# defines
value copies on assignment and boxing in its [struct specification](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/structs),
and analyzers can be [suppressed by consumers](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/suppress-warnings).

### Why disposal bookkeeping remains at runtime

The [#924 investigation](https://github.com/Ambiguous-Interactive/unity-helpers/issues/924) found
that prohibiting source copies alone cannot preserve the current disposal contract. A single
uncopied local can call `Dispose` twice, or call it manually before the compiler-generated disposal
at the end of `using`. Already compiled callers do not run a new analyzer. Reflection, separately
compiled methods, generated code, closures, generic wrappers, and aliases also prevent a local
source warning from proving that every possible owner has surrendered its right to dispose.
`ref struct` limits escaping and boxing, but remains a value type that can be copied; its
[compiler restrictions](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/ref-struct)
do not provide move-only ownership.

The host compiler fixture [DisposalOwnershipCompilerTests](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Generator~/WallstopStudios.UnityHelpers.Analyzers.Tests/DisposalOwnershipCompilerTests.cs)
compiles the actual shipped `SemaphoreLease` and `DisposalLease` sources at C# 9, with and without
`SINGLE_THREADED`. Assignment, by-value calls, closure capture, static-field retention, repeated
`Dispose`, and manual disposal inside `using` compile without either disposal analyzer reporting a
warning. A separate positive control confirms interface boxing produces WUH022, then compiles the
same conversion with a local warning suppression and receives no analyzer diagnostic. These tests
pin the boundary between advisory source checks and runtime ownership; they do not measure Unity
player timing or allocation.

A C# 9 `readonly ref struct` wrapper also compiles local assignment, by-value calls, repeated
`Dispose`, and manual disposal inside `using` in both threading modes. The wrapper contains the
actual shipped semaphore lease; it restricts heap escape but still copies ownership. These eight
compiler controls show why a stack-only public lease cannot replace the runtime generation check.
Changing the public lease itself to a ref struct would also break its existing asynchronous and
interface-based APIs.

The runtime sweep identified `DisposableScope`, `DisposableScope<TPrevious>`, `SemaphoreLease`,
`PooledResource<T>`, and `PooledArray<T>` using shared `(slot, generation)` disposal leases.
`RestorableGlobal<T>` and editor global scopes use owner-issued borrow identifiers, which also
protect nested and out-of-order restoration. `PartitionPooled` deliberately keeps copies of the
consumer's lease so enumeration cleanup returns outstanding partitions without returning a live
renter's reused buffer. These are existing runtime behaviors that a blanket copy ban would forbid.

Removing a generation check from a shared disposal handle would require a separate ownership
contract enforced across every caller, including repeated disposal and all escapes. A suppressible
allocation analyzer cannot supply that contract. WUH022 instead removes an observable, avoidable allocation at the source
boundary while retaining stale-generation rejection, exactly one concurrent disposal winner,
warmed acquisition behavior, and safe copies. This investigation reports compiler conversion
evidence and ownership behavior, without claiming measured player allocation or timing improvements.

A private operation can instead keep the entire lifetime inside its own body without issuing a
handle. The four numeric `WallMath.Mean` list paths use internal `SystemArrayPool<T>`
private-owner rent/return helpers, backed by the same `ArrayPool<T>.Shared`, and return in `finally`.
Only the initialized logical prefix is read;
accumulation order, validation, source contents, and numeric clearing behavior stay unchanged.
Tests that observe slot generations verify that these paths do not acquire or claim disposal leases. This boundary does not rely on an analyzer and does not weaken public lease guarantees.
It demonstrates removal of lease work, not a measured timing improvement; it does not extend to
buffers that escape or whose disposal is shared with consumers.

The same internal helpers centralize existing private cache and serializer array rentals without
changing their lifetimes, clearing flags, or failure behavior. Serializer owner leases still use
their existing runtime checks; storing an array in its private owner does not issue another lease.

See [using pooled resources safely](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/ownership-audit.md) for lease lifetimes, safe returned results
and the choice between an array lease and a synchronous borrowed buffer.

## `WUH023`: public struct equality (opt-in)

Enable this warning to require each publicly accessible ordinary struct to implement
`System.IEquatable<T>` for its own type. Generic structs use their complete constructed self type.
An unrelated interface with the same name or `IEquatable<OtherType>` does not satisfy the rule.
Partial declarations produce one warning. Internal and private types and generated code are excluded.
Unity's supported C# version cannot use a `ref struct` as this interface's type argument, so ref
structs are excluded.

```xml
<Rule Id="WUH023" Action="Warning" />
```

Use **Tools > Wallstop Studios > Unity Helpers > Analyzer Policies** to configure the warning,
or add this rule to your analyzer ruleset. The package enables it in its production compile gates.

Package value records, configurations, surrogates, scopes, and enumerators provide typed equality
and matching object equality and hashes. Existing custom contracts keep their equality rules.
New implementations compare stored fields with their default typed comparers: strings use ordinal
value equality, floating point values use `Equals` (including NaN and signed zero), and arrays and
ordinary collections retain reference equality. Scope equality compares immutable lease identity;
comparison and hashing do not claim a lease, dispose a resource, or inspect mutable disposal state.
Enumerator equality compares stored state and does not advance either enumerator.

Typed equality avoids boxing the containing struct at generic equality call sites. A stored type
whose own default comparer uses object equality can still box internally. This warning checks the
interface contract; it does not prove allocation counts, equality laws, hash quality, deep collection
equality, or whether a mutable value is safe to change after use as a dictionary key. Keep hash codes
within the current process and avoid mutating dictionary keys.

## `WUH024`: typed enum helpers (opt-in)

Enable this rule when you want suggestions for enum checks and repeated enum names:

```xml
<Rule Id="WUH024" Action="Warning" />
```

Import `WallstopStudios.UnityHelpers.Core.Extension` to use the helpers:

```csharp
bool enabled = permissions.HasFlagNoAlloc(Permissions.Read);
string label = permissions.ToCachedName();
```

The rule recognizes `Enum.HasFlag` only when both arguments have the same concrete
enum type. It also recognizes all-bits comparisons such as
`(permissions & Permissions.ReadWrite) == Permissions.ReadWrite`, including zero masks.
Single-bit checks such as `(permissions & Permissions.Read) != 0` are also covered, including signed high bits. It leaves multi-bit any-match tests, variable-mask comparisons, mixed enum types, boxed `Enum`
values, constrained generic calls and expression trees unchanged.

Parameterless enum `ToString()` can use `ToCachedName()` for repeated names. Formatted
calls such as `ToString("D")` retain their formatting. Name caching retains entries for
previously unseen values; keep ordinary `ToString()` when values are numerous and rarely
repeated. The rule does not promise a speedup on every runtime and provides no automatic
rewrite. Suppress intentional calls with the normal analyzer policy controls.

For a source enum whose concrete call sites are hot, add `[WEnumHelpers]` to generate per-enum
overloads for the same methods. Concrete calls then bind to typed casts and literal name tables;
generic calls and enums from compiled assemblies keep using the generalized helpers. See
[Enum Helper Performance](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/enum-helpers-performance.md).

## `WUH025`: unsupported relational field

`ParentComponent`, `SiblingComponent`, and `ChildComponent` fields must use a component,
interface, component base type, or a vector array, `List<T>`, or `HashSet<T>` of those values.
The compiler reports multidimensional and nested collections and unrelated scalar or element types,
including private fields and attributes on auto-property backing fields.

```csharp
[ChildComponent] private Transform[,] invalid;
[ChildComponent] private Transform[] children;
```

Choose **Error** for WUH025 in **Analyzer Policies** to stop compilation, or add this rule
inside the Unity Helpers analyzer group in `Assets/Default.ruleset`:

```xml
<Rule Id="WUH025" Action="Error" />
```

The default is a suppressible warning. Package-owned compiler checks promote it to an error.
Generic fields whose concrete element type is not yet known still require runtime validation.
All interface contracts remain supported, including interfaces that also implement enumeration;
a component can implement these interfaces. The analyzer does not infer collection storage from
an interface name. Runtime guards remain necessary for older compiled assemblies and reflection.

## `WUH028`: fresh pooled collection clears

Known `Buffers` collections are empty when rented. The lease clears them on return, so an
immediate `Clear()` adds work without removing any entries:

```csharp
using WallstopStudios.UnityHelpers.Utils;

public class PooledListExample
{
    public void Process()
    {
        using var lease = Buffers<int>.List.Get(out var items);
        items.Add(1);
        items.Clear(); // This mid-use clear remains valid.
        items.Add(2);
    }
}
```

The analyzer recognizes direct list, set, queue, stack, linked-list, dictionary and StringBuilder
pools, the capacity helpers, and the comparer-specific set/dictionary pool factories. It uses
bound symbols rather than matching a variable's spelling. Both an out local and an immediate
`lease.Value.Clear()` are covered, with using declarations or using statements.

Only a clear that immediately follows the rental in the same statement list, or starts its
using body, is reported. The rule does not infer emptiness across intervening operations,
alias assignments, helper calls or control flow. Keep clears that reset a collection after use,
clear caller-owned collections, or implement the return callback of a custom pool.

`WUH028` is a suppressible warning by default. Package compiler checks promote it to an error;
the excluded-editor-source audit includes a reporting control. The Analyzer Policy window
provides compiled examples and the usual severity controls. The warning makes no claim about
performance margins for a caller's workload.

## `WUH029`: member declaration order (opt-in)

Enable this consumer rule through the Analyzer Policies window or a ruleset entry:

```xml
<Rule Id="WUH029" Action="Warning" />
```

It reports the package's member ordering in each class, struct, interface or record declaration:
constants, events, delegates, static properties, static fields, properties, fields, constructors,
static methods and methods. Within a tier, order public, protected, internal and private declarations;
declarations with no explicit access modifier follow them. Nested classes, structs, interfaces,
records and enums belong after ordinary members. Nested delegates retain their delegate tier.
Partial declarations are checked independently.

The analyzer checks the active compilation. Separate conditional branches retain separate member
ordering; directives wholly inside a method do not reset the surrounding order. Repository CI also
retains its source gate, which checks inactive conditional branches.

This is a suppressible warning and is off by default. It reports order without rewriting source.
Review static initializer dependencies and conditional compilation before moving any declaration;
changing textual initialization order can change program behavior.

The Analyzer Policy search exposes the new opt-in rule. These real offscreen Unity
6000.6.7f1 Editor captures use the same light skin and query before and after adding
the catalog entry; neither capture writes a project ruleset. Both native capture
cases pass without render errors.

| Before                                                                                | After                                                                                |
| ------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------ |
| ![No matching member-order policy](../images/analyzer-policy-member-order-before.png) | ![Member declaration order policy](../images/analyzer-policy-member-order-after.png) |

## `WUH027`: implicit caller names

A helper can capture its caller with an optional `[CallerMemberName] string caller = null`
parameter. Omit that argument instead of repeating the calling method's name:

```csharp
public class CallerExample
{
    private void RefreshView()
    {
        ReportStatus();
    }

    private void ReportStatus([System.Runtime.CompilerServices.CallerMemberName] string caller = null)
    {
        UnityEngine.Debug.Log(caller);
    }
}
```

`WUH027` reports explicit constants, including `nameof(RefreshView)`, whose value
matches an ordinary calling method and whose removal selects the same overload.
It does not rewrite code. Generated sources, local functions, implicit arguments,
forwarded caller variables, different labels, dependent caller-argument expressions,
later positional arguments, and changes to overload selection are excluded. Later named
arguments retain their parameter bindings. Properties and constructors are outside this rule's scope. Keep explicit
operation labels and member names used as data; they serve a different contract.

The diagnostic is a suppressible warning by default. The package promotes it to an
error in its own check projects. The Analyzer Policy window includes compiled
before-and-after examples.

## `WUH026`: boolean bitwise operators

Use `&&` and `||` to combine boolean values. `WUH026` reports `&`, `|`, `^`,
`&=`, `|=`, and `^=` when both operands resolve to `bool` or `bool?`, including
members declared in another file. Integer masks, enum flags, and user-defined
operators on other types are excluded. The warning is on by default and can be
suppressed like the other `WUH` rules.

Keep required calls in their original order. For example, this must visit every
atlas even after one changes:

```csharp
bool atlasChanged = GenerateAtlas(atlas);
changed = changed || atlasChanged;
```

When a call can also change the accumulator, save the old accumulator before
calling it. A direct `changed = changed || GenerateAtlas(atlas)` would skip the
call once `changed` becomes true. Compound assignments to properties or indexers
also require preserving receiver evaluation, getter order, and the original value.

For non-nullable booleans, use `left != right` for exclusive-or, or use an explicit
conditional toggle when accumulating a change. Nullable booleans need separate
null handling: `false & null` is `false`, `true | null` is `true`, and `null ^ false`
is `null`. `left != right` does not preserve nullable exclusive-or semantics.
There is no automatic fix because the analyzer cannot choose which evaluations
and null states the application needs.

## `WUH030`: explicit string comparison and culture (opt-in)

Enable this suppressible warning through Analyzer Policies or a ruleset:

```xml
<Rule Id="WUH030" Action="Warning" />
```

The rule reports `string.Equals`, `Compare`, `StartsWith`, `EndsWith`, string-based
`IndexOf` and `LastIndexOf`, and parameterless `ToLower` and `ToUpper` when the
selected overload has no `StringComparison` or `CultureInfo` parameter. A Boolean
ignore-case argument alone does not specify culture. Character-only searches,
`Equals(object)`, `CompareOrdinal`, and invariant casing are unchanged. Calls on
other types are excluded.

Choose a policy for the data. For identifiers, an ordinal comparison is often
appropriate; user-facing text may require the current culture. The analyzer
provides no automatic rewrite because changing culture can change behavior.

```csharp
bool startsWithPrefix = "prefix-value".StartsWith("prefix", System.StringComparison.Ordinal);
string lower = "TEXT".ToLower(System.Globalization.CultureInfo.CurrentCulture);
```

This is separate from `WUH018`, which covers string equality operators. Both are
off by default for consumers. Explicit arguments are accepted as the caller's
policy, including values selected at runtime.

The real Analyzer Policy UI exposes the opt-in string rule. Both native Unity
6000.6.7 light-skin captures pass without render errors or ruleset writes; the
[qualification record](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/analyzer-policy-string-policy-20261114.json) retains the
fixture, controller, image/source hashes and process receipts.

| Before                                                                           | After                                                                        |
| -------------------------------------------------------------------------------- | ---------------------------------------------------------------------------- |
| ![No matching string policy](../images/analyzer-policy-string-policy-before.png) | ![Explicit string policy](../images/analyzer-policy-string-policy-after.png) |

## `WUH031`: editor-only namespace imported in player code

A runtime file can import a namespace whose types exist only while `UNITY_EDITOR` is defined. The
editor compile accepts the import, every test runs, and only a player build fails because those
types are gone. The rule reports the import at its own location before that player build runs.

```csharp
// WUH031: no type in this namespace exists in a player build.
using WallstopStudios.UnityHelpers.Editor.Sprites;

public class Subject { }
```

Guard the import with the same condition that declares the types, or remove it:

```csharp
#if UNITY_EDITOR
using WallstopStudios.UnityHelpers.Editor.Sprites;
#endif

public class Subject { }
```

The current assembly is reparsed with editor-only symbols removed. The default set covers
`UNITY_EDITOR` and its `_32`, `_64`, `WIN`, `OSX`, `LINUX` and version variants. Name any additional
editor-only defines in `.editorconfig`:

```ini
[*.cs]
unity_helpers_editor_only_symbols = MY_EDITOR_ONLY, OTHER_TOOLS_ONLY
```

A referenced assembly cannot reparse another project's sources, so mark its editor-only types with
`EditorOnlyTypeAttribute`:

```csharp
[EditorOnlyType]
public static class EditorSpriteLookup { }
```

The marker is read from the editor build's metadata, so the analyzer does not need the source. A
namespace is reported only when every type and child namespace in it is editor-only. An unmarked
type or a declaration that exists only in the player suppresses the report rather than risk a false
positive. `using static` and `using Alias =` imports are covered too: the imported type must exist
in a player build, including a type nested inside a marked type.

Unity adds editor references to player-capable assemblies while compiling them for the editor, so a
`UnityEditor` reference does not identify an editor assembly. The analyzer reads the nearest
`.asmdef` instead: `includePlatforms: ["Editor"]` or a `UNITY_EDITOR` define constraint makes the
assembly editor-only. Projects without an asmdef use Unity's `Editor` folder rule. `UnityEditor`
itself is exempt because the engine's player reference assemblies declare it. Imports inside
`#if UNITY_EDITOR` are not active in the player reparse and are not reported.

This warning is on by default; suppress a deliberate import as described in
[Turning one off](#turning-one-off).

## `WUH032`: `System.Linq` namespace imported (opt-in)

A text scan keeps one file-wide alias map, so a namespace-level alias shadowed by a nested
namespace resolves every use in the file against the last declaration. The rule resolves each
`using` directive with the semantic model, against the aliases visible at that directive:

```csharp
namespace A
{
    using S = global::System;

    namespace Inner
    {
        using S::Linq;
    }
}
```

The inner directive imports `System.Linq` even though another namespace in the same file declares
`S` as `System.Collections`. Plain, `global::`-qualified, sub-namespace, `using static`, type-alias
and namespace-alias imports are reported the same way. An alias to a composite type such as an
array imports no namespace and reports nothing. Replace the import with explicit loops, or
suppress the warning where the import is intentional.

This warning is off by default; enable `WUH032` in your analyzer ruleset to use it.

## `WUH033`: manual copy loop (opt-in)

A forward `for` loop that copies every element of an exact array or `List<T>` into an exact array
with `destination[index] = source[index]`, or appends every element of an exact array to an exact
`List<T>` with `destination.Add(source[index])`, can use a bulk copy instead:

```csharp
Array.Copy(source, destination, source.Length);
source.CopyTo(destination);
destination.AddRange(source);
```

The rule only reports that shape. The bound must be the source's own `Length` or `Count`, the
body must be the single copy statement, and the element types must match exactly. A covariant
destination such as an `object[]` receiving `string` elements, an `IReadOnlyList<T>` or other
interface source whose getter may box, a transformed or computed value, a second statement, any
other use of the index, a `while` loop, a cached bound, and an indexed assignment into a
`List<T>` are not reported. No bulk operation overwrites a list in place without changing what
happens to any tail past the copied prefix, and a property or subclassed list source is excluded
for the same reason an interface source is. A list source appended into another list is also not
reported: the bound is re-evaluated each iteration, so when both symbols alias one list the loop
never terminates while `AddRange` would finish. Receivers reached through a cast other than an
identity cast, and elements passed through a user-defined conversion, are not reported either.

Every reported shape assumes the source and destination are non-null and, for an array
destination, that the destination is at least as long as the source. When that precondition does
not hold, a bulk copy throws a different exception than the loop, leaves a short destination
untouched where the loop overwrites its prefix first, and throws where the loop completes when
the source is empty and the destination is null.

This warning is off by default; enable `WUH033` in your analyzer ruleset to use it.
