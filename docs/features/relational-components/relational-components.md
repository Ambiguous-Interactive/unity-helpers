# Relational Component Attributes

Visual

![Relational Wiring](../../images/relational-components/relational-wiring.svg)

Auto-wire components in your hierarchy without `GetComponent` boilerplate. These attributes make common relationships explicit, consistent, and easy to maintain.

- `SiblingComponent`: same GameObject
- `ParentComponent`: up the transform hierarchy
- `ChildComponent`: down the transform hierarchy (breadth-first)

**Collection Type Support:** Each attribute works with:

- Single fields (e.g., `Transform`)
- Arrays (e.g., `Collider2D[]`)
- **Lists** (e.g., `List<Rigidbody2D>`)
- **HashSets** (e.g., `HashSet<Renderer>`)

All attributes support optional assignment, filters (tag/name), depth limits, max results, and interface/base-type resolution.

Having issues? Jump to Troubleshooting: see [Troubleshooting](#troubleshooting).

Related systems: For data‑driven gameplay effects (attributes, tags, cosmetics), see [Effects System](../effects/effects-system.md) and the [README section Effects, Attributes, and Tags](../../readme.md#effects-attributes-and-tags).

Curious how these attributes stack up against manual `GetComponent*` loops? Check the [Relational Component Performance Benchmarks](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/relational-components-performance.md) for operations-per-second and allocation snapshots.

## TL;DR: What Problem This Solves

- **⭐ Replace 20+ lines of repetitive GetComponent boilerplate with 3 attributes + 1 method call.**
- Self‑documenting, supports interfaces, filters, and validation.
- **Time saved: 10-20 minutes per script × hundreds of scripts = weeks of development time.**

### The Productivity Advantage

**Before (The Old Way):**

```csharp
void Awake()
{
    sprite = GetComponent<SpriteRenderer>();
    if (sprite == null) Debug.LogError("Missing SpriteRenderer!");

    rigidbody = GetComponentInParent<Rigidbody2D>();
    if (rigidbody == null) Debug.LogError("Missing Rigidbody2D in parent!");

    colliders = GetComponentsInChildren<Collider2D>();
    if (colliders.Length == 0) Debug.LogWarning("No colliders in children!");

    // Repeat for every component...
    // 15-30 lines of boilerplate per script
}
```

**After (Relational Components):**

<!-- doc-sample: compiles -->

```csharp
[SiblingComponent] private SpriteRenderer sprite;
[ParentComponent] private Rigidbody2D rigidbody;
[ChildComponent] private Collider2D[] colliders;

void Awake() => this.AssignRelationalComponents();
// That's it. 4 lines total, all wired automatically with validation.
```

Pick the right attribute

- Same GameObject? Use `SiblingComponent`.
- Search up the hierarchy? Use `ParentComponent`.
- Search down the hierarchy? Use `ChildComponent`.

One‑minute setup

<!-- doc-sample: compiles -->

```csharp
[SiblingComponent] private SpriteRenderer sprite;
[ParentComponent(OnlyAncestors = true)] private Rigidbody2D rb;
[ChildComponent(OnlyDescendants = true, MaxDepth = 1)] private Collider2D[] childColliders;

void Awake() => this.AssignRelationalComponents();
```

## Why Use These?

- Replace repetitive `GetComponent` and fragile manual wiring
- Make intent clear and local to the field that needs it
- Fail fast with useful errors (or opt-in to optional fields)
- Filter results precisely and control traversal cost
- Support interfaces for clean architecture

## Quick Start

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public class Player : MonoBehaviour
{
    // Same-GameObject
    [SiblingComponent] private SpriteRenderer sprite;

    // First matching ancestor (excluding self)
    [ParentComponent(OnlyAncestors = true)] private Rigidbody2D ancestorRb;

    // Immediate children only, collect many
    [ChildComponent(OnlyDescendants = true, MaxDepth = 1)]
    private Collider2D[] immediateChildColliders;

    private void Awake()
    {
        // Wires up all relational fields on this component
        this.AssignRelationalComponents();
    }
}
```

## How It Works

Decorate private (or public) fields on a `MonoBehaviour` with a relational attribute, then call one of:

- `this.AssignRelationalComponents()`: assign all three categories
- `this.AssignSiblingComponents()`: only siblings
- `this.AssignParentComponents()`: only parents
- `this.AssignChildComponents()`: only children

Assignments happen at runtime (e.g., `Awake`/`OnEnable`), not at edit-time serialization.

### Inheritance

A relational field declared on a base class is assigned on every subclass, whatever its
accessibility -- `private` included:

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public abstract class Actor : MonoBehaviour
{
    [SiblingComponent]
    private Rigidbody2D _body;

    protected Rigidbody2D Body => _body;

    protected virtual void Awake()
    {
        this.AssignRelationalComponents();
    }
}

public sealed class Enemy : Actor { }
```

Where a subclass hides a base field's name with `new`, only the most derived declaration is
assigned, matching C# name hiding.

Private fields with the same name on different classes remain independent. Each uses its own
attribute, declared component type, and collection element type. For example, a private
`Collider` field on a base class can bind a `SphereCollider` while a same-named private
`BoxCollider` field on its subclass binds a different component. This also applies to arrays,
`List<T>`, and `HashSet<T>` for sibling, parent, and child searches. A name collision or an
unresolved element type in the generated metadata cache does not replace either declaration's
live type.

### Visual Search Patterns

```text
ParentComponent (searches UP the hierarchy):

  Grandparent ←────────── (included unless OnlyAncestors = true)
      ↑
      │
    Parent ←────────────── (always included)
      ↑
      │
   [YOU] ←────────────────  Component with [ParentComponent]
      │
    Child
      │
   Grandchild


ChildComponent (searches DOWN the hierarchy, breadth-first):

  Grandparent
      │
    Parent
      │
   [YOU] ←─────────────────  Component with [ChildComponent]
      ↓
      ├─ Child 1 ←────────── (depth = 1)
      │    ├─ Grandchild 1  (depth = 2)
      │    └─ Grandchild 2  (depth = 2)
      │
      └─ Child 2 ←────────── (depth = 1)
           └─ Grandchild 3  (depth = 2)

  Breadth-first means all Children (depth 1) are checked
  before any Grandchildren (depth 2).


SiblingComponent (searches same GameObject):

  Parent
    │
    └─ [GameObject] ←────── All components on this GameObject
         ├─ [YOU] ←─────── Component with [SiblingComponent]
         ├─ Component A
         ├─ Component B
         └─ Component C
```

### Key Options

**OnlyAncestors / OnlyDescendants:**

- `OnlyAncestors = true` → Excludes self, searches only parents/grandparents
- `OnlyDescendants = true` → Excludes self, searches only children/grandchildren
- Default (false) → Includes self in search

**MaxDepth:**

- Limits how far up/down the hierarchy to search
- `MaxDepth = 1` with `OnlyDescendants = true` → immediate children only
- `MaxDepth = 2` → children + grandchildren (or parents + grandparents)
- Parent depth is measured from the owner at zero. `OnlyAncestors = false` includes the owner without reducing the ancestor search limit. `MaxDepth = 1` can therefore return the owner and its immediate parent.

---

> 💡 **Having Issues?** Components not being assigned? Fields staying null?
> Jump to [Troubleshooting](#troubleshooting) for solutions to common problems.

---

## Attribute Reference

### SiblingComponent

- Scope: Same `GameObject`
- Use for: Standard component composition patterns

Examples:

<!-- doc-sample: compiles -->

```csharp
[SiblingComponent] private Animator animator;                 // required by default
[SiblingComponent(Optional = true)] private Rigidbody2D rb;   // optional
[SiblingComponent(TagFilter = "Visual", NameFilter = "Sprite")] private Component[] visuals;
[SiblingComponent(MaxCount = 2)] private List<Collider2D> firstTwo;  // List<T> supported
[SiblingComponent] private HashSet<Renderer> allRenderers;     // HashSet<T> supported
```

> **Performance note:** Sibling lookups do not cache results between calls. In profiling we found these assignments typically run once per GameObject (e.g., during `Awake`), so the extra bookkeeping and invalidation cost of a cache outweighed the benefits. If you need updated references later, call `AssignSiblingComponents` again after the hierarchy changes.

### ParentComponent

- Scope: Up the transform chain (optionally excluding self)
- Controls: `OnlyAncestors`, `MaxDepth`

Collection queries walk from the nearest eligible ancestor outward. `MaxDepth` stops the
walk at the owner-relative depth, and `MaxCount` stops after enough filtered matches. Lists
and sets reuse temporary buffers; returned arrays still allocate. The query takes a snapshot
before rebuilding the destination, so a set comparer that changes the hierarchy cannot add
matches to the current assignment. Disabled components remain eligible; `IncludeInactive`
controls inactive GameObjects. See [measured costs and limits](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/relational-components-performance.md#bounded-parent-collections-2026-11-09).

Examples:

<!-- doc-sample: compiles -->

```csharp
public interface IHealth { }

// Immediate parent only
[ParentComponent(OnlyAncestors = true, MaxDepth = 1)] private Transform directParent;

// Up to 3 levels with a tag
[ParentComponent(OnlyAncestors = true, MaxDepth = 3, TagFilter = "Player")] private Collider2D playerAncestor;

// Interface/base-type resolution is supported by default
[ParentComponent] private IHealth healthProvider;
```

### ChildComponent

- Scope: Down the transform chain (breadth-first; optionally excluding self)
- Controls: `OnlyDescendants`, `MaxDepth`

Examples:

<!-- doc-sample: compiles -->

```csharp
// Immediate children only
[ChildComponent(OnlyDescendants = true, MaxDepth = 1)] private Transform[] immediateChildren;

// First matching descendant with a tag
[ChildComponent(OnlyDescendants = true, TagFilter = "Weapon")] private Collider2D weaponCollider;

// Gather into a List (preserves insertion order)
[ChildComponent(OnlyDescendants = true)] private List<MeshRenderer> childRenderers;

// Gather into a HashSet (unique results, no duplicates) and limit count
[ChildComponent(OnlyDescendants = true, MaxCount = 10)] private HashSet<Rigidbody2D> firstTenRigidbodies;
```

Single fields select the nearest eligible match by hierarchy level. Arrays and lists preserve breadth-first order; `MaxCount` takes the first eligible matches in that order. Hash sets select the same matches but do not promise enumeration order. Within a level, sibling order and component order determine which match comes first.

`MaxCount` limits results without reserving that many entries. New child lists and sets reserve
space for the collected matches, so a large limit on an empty or small hierarchy does not reserve a large buffer.
Existing lists and sets are reused and retain their existing capacity. Child collection queries
capture their matches before clearing or filling the destination. Changes made by a custom set
comparer affect later queries, including nested queries, rather than the current result.

Unbounded collections without filters or depth limits use a cached Unity query and restore breadth-first order. Single fields and bounded or filtered collections traverse the hierarchy directly.

## Common Options (All Attributes)

- `Optional` (default: false)
  - A failed search sets a single field to `null` or empties the collection.
  - A required field reports an error when the build includes error logging and the logger allows it.
    If a synchronous callback adds the missing component and runs assignment again, the field keeps
    the new reference. If the callback destroys the owner, assignment stops. Disabling the owner
    still lets later fields bind.
  - Set `Optional = true` to suppress the error.

- `IncludeInactive` (default: true)
  - If `true`, includes disabled components and inactive GameObjects
  - If `false`, only assigns enabled components on active-in-hierarchy objects

- `SkipIfAssigned` (default: false)
  - If `true`, preserves a live component reference (single) or a non-empty collection.
  - A destroyed single reference is searched again and cleared to null when no match exists.

- `MaxCount` (default: 0 = unlimited)
  - Applies to arrays, lists, and hash sets; ignored for single fields

Unlimited, unfiltered child queries for sealed component types such as `SpriteRenderer`
collect matches in breadth-first order before rebuilding the field's collection. Existing lists and sets are reused. Each query owns its temporary buffers,
so a set comparer may perform another assignment without replacing the outer query's results.
`MaxCount` applies after filtering and preserves the nearest-first prefix. Arrays still allocate
the returned array; warmed list and set assignments reuse their storage.

Relational fields support components, interfaces, and one-dimensional arrays, `List<T>`, or `HashSet<T>` of those values. Multidimensional arrays, nested collections, and unrelated value types are left unchanged with an authoring warning, so they cannot interrupt other bindings. Prewarming skips those fields too.

- `TagFilter`
  - Exact, case-sensitive tag-name match. Empty or undefined tags match nothing. Optional fields
    remain silent; required fields use the normal missing-component diagnostic. Invalid filters do
    not emit extra engine errors or stop other bindings.

- `NameFilter`
  - Case-sensitive substring match on the GameObject name

- `AllowInterfaces` (default: true)
  - If `true`, can assign by interface or base type. With `false`, the candidate's runtime type must
    exactly match the field's element type, even when that concrete type is not sealed. Derived
    components, interface fields, and abstract base fields do not match. This applies equally to
    single values, arrays, lists, and sets in every relation.
  - Fields with `AllowInterfaces = false` and a concrete, non-sealed element type bind exact
    matches. A field declared as `Component` does not accept derived components under this option;
    keep the default `true` for polymorphic binding.

### Choosing the Right Collection Type

**Use Arrays (`T[]`)** when:

- Collection size is fixed or rarely changes
- Need the smallest memory footprint
- Interoperating with APIs that require arrays

**Use Lists (`List<T>`)** when:

- Need insertion order preserved
- Plan to add/remove elements after assignment
- Want indexed access with `[]` operator
- Need compatibility with most LINQ operations

**Use HashSets (`HashSet<T>`)** when:

- Need guaranteed uniqueness (no duplicates)
- Performing frequent membership tests (`Contains()`)
- Order doesn't matter
- Want O(1) lookup performance

<!-- doc-sample: compiles -->

```csharp
// Arrays: Fixed size, minimal overhead
[ChildComponent] private Collider2D[] colliders;

// Lists: Dynamic, ordered, index-based access
[ChildComponent] private List<Renderer> renderers;

// HashSets: Unique, fast lookups, unordered
[ChildComponent] private HashSet<AudioSource> audioSources;
```

### Assignment throughput

Compare the two implementations within each row. Each operation assigns one field after warmup.
The manual version calls Unity's component lookup methods directly. The number of colliders and
the hierarchy vary by scenario, so these rows cannot tell you which collection is fastest.

Higher operations per second mean more assignments in the same time. **Rel/Manual** divides
relational throughput by manual throughput. A value below one favors the manual version.

<!-- BENCHMARK_TABLE_START: relational-assignment-throughput -->

Measured on 2026-12-23 UTC in Unity 6000.6.0f1 PlayMode on Windows (ELI-MACHINE).

| Scenario          | Relational Ops/s | Manual Ops/s | Rel/Manual |
| ----------------- | ---------------- | ------------ | ---------- |
| Parent - Single   | 737,282          | 6,476,329    | 0.11x      |
| Parent - Array    | 328,443          | 3,676,671    | 0.09x      |
| Parent - List     | 419,023          | 4,945,036    | 0.08x      |
| Parent - HashSet  | 356,351          | 2,194,481    | 0.16x      |
| Child - Single    | 457,856          | 3,947,921    | 0.12x      |
| Child - Array     | 257,263          | 1,961,274    | 0.13x      |
| Child - List      | 196,677          | 2,652,490    | 0.07x      |
| Child - HashSet   | 185,679          | 1,246,939    | 0.15x      |
| Sibling - Single  | 2,832,958        | 17,574,299   | 0.16x      |
| Sibling - Array   | 696,251          | 2,802,212    | 0.25x      |
| Sibling - List    | 761,926          | 3,511,755    | 0.22x      |
| Sibling - HashSet | 694,256          | 1,497,015    | 0.46x      |

<!-- BENCHMARK_TABLE_END: relational-assignment-throughput -->

The [current benchmark report](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/baseline-tests-performance.md#current-benchmark-measurements)
links to the source run and identifies the measured commit. Check that run for editor
exit warnings and profile your own scene on the target device before choosing an approach.

## Recipes

- UI hierarchy references

  ```csharp
  [ParentComponent(OnlyAncestors = true, MaxDepth = 2)] private Canvas canvas;
  [ChildComponent(OnlyDescendants = true, NameFilter = "Button")] private Button[] buttons;
  ```

- Sensors/components living on children

<!-- doc-sample: compiles -->

```csharp
[ChildComponent(OnlyDescendants = true, TagFilter = "Sensor")] private Collider[] sensors;
```

- Modular systems via interfaces

  <!-- doc-sample: compiles -->

  ```csharp
  public interface IInputProvider { Vector2 Move { get; } }
  [ParentComponent] private IInputProvider input; // PlayerInput, AIInput, etc.
  ```

## Best Practices

- Call in `Awake()` or `OnEnable()` so references exist early
- Prefer selective calls (`AssignSibling/Parent/Child`) when you only use one category
- Use `MaxDepth` to cap traversal cost in deep trees
- Binding and explicit prewarming use the live field declarations. An empty, partial, or stale serialized metadata cache cannot hide newly added fields or change their relation. Private base and derived fields remain separate even when they share a name.
- Use `MaxCount` to reduce allocations when you only need a subset. Assignment excludes missing-script and destroyed query entries before this limit in every collection shape, including parent and sibling searches for nonsealed base types such as `MonoBehaviour` without other filters.
- Mark non-critical references `Optional = true` to avoid noise

## Explicit Initialization (Prewarm)

Relational components build high‑performance reflection helpers on first use. To eliminate this lazy cost and avoid first‑frame stalls on large projects or IL2CPP builds, explicitly pre‑initialize caches at startup:

<!-- doc-sample: compiles -->

```csharp
// Call during bootstrap/loading
using WallstopStudios.UnityHelpers.Core.Attributes;

void Start()
{
    RelationalComponentInitializer.Initialize();
}
```

Notes:

- Warms the live declarations and the same cached accessors and collection factories used by assignment. Stale or incomplete serialized metadata cannot hide a field.
- Field access shares the initializer's cached delegates. On AOT platforms it uses reflection without creating a closed generic accessor for every consumer field type; private and inherited fields retain their declared types.
- Open generic types are visited but skipped without warnings or errors. Closed generic bases and concrete derived types still warm their inherited fields.
- Counts unsupported relational field declarations as warnings and skips them. An unexpected exception stops warming that type, counts as an error, and processing continues with the next type.
- The default scan visits every loaded Component type, including engine and third-party types. It can add substantial startup work in a large project; schedule it during loading and measure on each target backend.
- Scope the work by providing specific types: `RelationalComponentInitializer.Initialize(new[]{ typeof(MyComponent) });`
- To auto‑prewarm on app load, enable the toggle on the AttributeMetadataCache asset: “Prewarm Relational On Load”.

## Dependency Injection Integrations

**Stop choosing between DI and clean hierarchy references** - Unity Helpers provides integrations with Zenject/Extenject, VContainer, and Reflex that automatically wire up your relational component fields right after dependency injection completes.

### The DI Pain Point

Without these integrations, you're stuck writing `Awake()` methods full of `GetComponent` boilerplate **even when using a DI framework**:

```csharp
public class Enemy : MonoBehaviour
{
    [Inject] private IHealthSystem _health;  // ✅ DI handles this

    private Animator _animator;               // ❌ Still manual boilerplate
    private Rigidbody2D _rigidbody;          // ❌ Still manual boilerplate

    void Awake()
    {
        _animator = GetComponent<Animator>();
        _rigidbody = GetComponent<Rigidbody2D>();
        // ... 15 more lines of GetComponent hell
    }
}
```

### The Integration Solution

With the DI integrations, **everything just works**:

```csharp
public class Enemy : MonoBehaviour
{
    [Inject] private IHealthSystem _health;         // ✅ DI injection
    [SiblingComponent] private Animator _animator;  // ✅ Relational auto-wiring
    [SiblingComponent] private Rigidbody2D _rigidbody; // ✅ Relational auto-wiring

    // No Awake() needed! Both DI and hierarchy references wired automatically
}
```

### Why Use the DI Integrations

- **Zero boilerplate** - No `Awake()` method needed, no manual `GetComponent` calls, no validation code
- **Consistent behavior**: Works with constructor/property/field injection and runtime instantiation
- **Safe fallback** - Gracefully degrades to standard behavior if DI binding is missing
- **Risk-free adoption** - Use incrementally, mix DI and non-DI components freely

The shared assigner and the Zenject and VContainer scene entry points preserve their injected constructors for IL2CPP players, including builds with High managed stripping. The built-in registrations need no additional linker roots for these constructors.

### Supported Packages (Auto-detected)

Unity Helpers automatically detects these packages via UPM:

- **Zenject/Extenject**: `com.extenject.zenject`, `com.modesttree.zenject`, `com.svermeulen.extenject`
- **VContainer**: `jp.cysharp.vcontainer`, `jp.hadashikick.vcontainer`
- **Reflex**: `com.gustavopsantos.reflex`

> 💡 **UPM packages work out-of-the-box** - No scripting defines needed!

### Manual or Source Imports (Non-UPM)

If you import Zenject/VContainer/Reflex as source code, .unitypackage, or raw DLLs (not via UPM), you need to manually add scripting defines:

1. Open `Project Settings > Player > Other Settings > Scripting Define Symbols`
2. Add the appropriate define(s) for your target platforms:
   - `ZENJECT_PRESENT` - When using Zenject/Extenject
   - `VCONTAINER_PRESENT` - When using VContainer
   - `REFLEX_PRESENT` - When using Reflex
3. Unity will recompile and the optional DI integrations activate automatically

### VContainer at a Glance

- **Enable once per scope**

  ```csharp
  builder.RegisterRelationalComponents(
      new RelationalSceneAssignmentOptions(includeInactive: true, useSinglePassScan: true),
      enableAdditiveSceneListener: true
  );
  ```

- **Runtime helpers**
  - `_resolver.InstantiateComponentWithRelations(componentPrefab, parent)`
  - `_resolver.InstantiateGameObjectWithRelations(rootPrefab, parent, includeInactiveChildren: true)`
  - `_resolver.AssignRelationalHierarchy(existingRoot, includeInactiveChildren: true)`
  - `RelationalObjectPools.CreatePoolWithRelations(...)` + `pool.GetWithRelations(resolver)`

- **Full walkthrough**: Import the `DI - VContainer` sample from Package Manager

### Zenject at a Glance

- **Install once per scene**
  - Add `RelationalComponentsInstaller` to your `SceneContext`.
  - Toggles cover include-inactive scanning, single-pass strategy, and additive-scene listening.

- **Runtime helpers**
  - `_container.InstantiateComponentWithRelations(componentPrefab, parent)`
  - `_container.InstantiateGameObjectWithRelations(rootPrefab, parent, includeInactiveChildren: true)`
  - `_container.AssignRelationalHierarchy(existingRoot, includeInactiveChildren: true)`
  - Subclass `RelationalMemoryPool<T>` to hydrate pooled items on spawn.

- **Full walkthrough**: Import the `DI - Zenject` sample from Package Manager

### Reflex at a Glance

- **Install once per scene**
  - Reflex creates a `SceneScope` in each scene. Add `RelationalComponentsInstaller` to the same GameObject (or a child) to bind the relational assigner, run the initial scene scan, and optionally register the additive-scene listener.
  - Toggles mirror the runtime helpers: include inactive objects, choose the scan strategy, and enable additive listening.

- **Runtime helpers**
  - `_container.InjectWithRelations(existingComponent)` to inject DI fields and hydrate relational attributes on existing objects.
  - `_container.InstantiateComponentWithRelations(componentPrefab, parent)` for component prefabs.
  - `_container.InstantiateGameObjectWithRelations(rootPrefab, parent, includeInactiveChildren: true)` for full hierarchies.
  - `_container.AssignRelationalHierarchy(existingRoot, includeInactiveChildren: true)` to hydrate arbitrary hierarchies after manual instantiation.

- **Full walkthrough**: Import the `DI - Reflex` sample from Package Manager

- Reflex shares the same fallback behaviour: if the assigner is not bound, the helpers call `AssignRelationalComponents()` directly so you can adopt incrementally.

Notes

- Both integrations fall back to the built-in `component.AssignRelationalComponents()` call path if the DI container does not expose the assigner binding, so you can adopt them incrementally without breaking existing behaviour.

---

## Troubleshooting

- Fields remain null in the Inspector
  - Expected in Edit Mode. These attributes are assigned at runtime only and are not serialized. They are checked at runtime and log errors if they fail to find a match.

- Nothing assigned at runtime
  - Ensure you call `AssignRelationalComponents()` or the specific `Assign*Components()` in `Awake()` or `OnEnable()`.
  - Verify filters: `TagFilter` must match an existing tag; `NameFilter` is case-sensitive.
  - Check depth limits: `OnlyAncestors`/`OnlyDescendants` may exclude self; `MaxDepth` may be too small.
  - For interface/base type fields, confirm `AllowInterfaces = true` (default) or use a concrete type.

- Inactive or disabled components unexpectedly included
  - These are included by default. Set `IncludeInactive = false` to restrict to enabled components on active GameObjects.

- Too many results or large allocations
  - Cap with `MaxCount` and/or `MaxDepth`. Prefer `List<T>` or `HashSet<T>` when you plan to mutate the collection after assignment.

- Child search doesn’t find the nearest match you expect
  - Children are traversed breadth-first. If you want the nearest by hierarchy level, this is correct; if you need a custom order, gather a collection and sort manually.

- I only need one category (e.g., parents)
  - Call the specific helper (`AssignParentComponents` / `AssignChildComponents` / `AssignSiblingComponents`) instead of the all-in-one method for clarity and potentially less work.

## FAQ

Q: Does this run in Edit Mode or serialize values?

- No. Assignment occurs at runtime only; values are not serialized by Unity.

Q: Are interfaces supported?

- Yes, when `AllowInterfaces = true` (default). Set it to `false` to restrict to concrete types.

Q: What about performance?

- Work scales with the number of attributed fields and the search space. Use `MaxDepth`, `TagFilter`, `NameFilter`, and `MaxCount` to limit work. Sibling lookups are O(1) when no filters are applied.

---

For quick examples in context, see the README’s “Auto Component Discovery” section. For API docs, hover the attributes in your IDE for XML summaries and examples.

## DI Integrations: Testing and Edge Cases

Beginner-friendly overview

- Optional DI integrations compile only when symbols are present (`ZENJECT_PRESENT`, `VCONTAINER_PRESENT`). With UPM, these are added via asmdef `versionDefines`. Without UPM (manual import), add them in Project Settings → Player → Scripting Define Symbols.
- Both integrations register an assigner (`IRelationalComponentAssigner`) and provide a scene initializer/entry point to hydrate relational fields once the container is ready.

VContainer (1.16.x)

- Runtime usage (LifetimeScope): Call `builder.RegisterRelationalComponents()` in `LifetimeScope.Configure`. The entry point runs automatically after the container builds. You can enable an additive-scene listener and customize scan options:

  ```csharp
  using VContainer;
  using VContainer.Unity;
  using WallstopStudios.UnityHelpers.Integrations.VContainer;

  protected override void Configure(IContainerBuilder builder)
  {
      // Single-pass scan + additive scene listener
      var options = new RelationalSceneAssignmentOptions(includeInactive: true, useSinglePassScan: true);
      builder.RegisterRelationalComponents(options, enableAdditiveSceneListener: true);
  }
  ```

- Tests without LifetimeScope: Construct the entry point and call `Initialize()` yourself, and register your `AttributeMetadataCache` instance so the assigner uses it:

  ```csharp
  var cache = ScriptableObject.CreateInstance<AttributeMetadataCache>();
  // Populate metadata with cache.SetMetadata(...) in the editor.
  // Lookups rebuild on first use after metadata changes.
  var builder = new ContainerBuilder();
  builder.RegisterInstance(cache).AsSelf();
  builder.Register<RelationalComponentAssigner>(Lifetime.Singleton)
         .As<IRelationalComponentAssigner>()
         .AsSelf();
  var resolver = builder.Build();
  var entry = new RelationalComponentEntryPoint(
      resolver.Resolve<IRelationalComponentAssigner>(),
      cache,
      RelationalSceneAssignmentOptions.Default
  );
  entry.Initialize();
  ```

  - Inject vs BuildUp: Use `resolver.InjectWithRelations(component)` to inject + assign in one call, or `resolver.Inject(component)` then `resolver.AssignRelationalComponents(component)`.
  - Prefabs & GameObjects: `resolver.InstantiateComponentWithRelations(prefab, parent)` or `resolver.InstantiateGameObjectWithRelations(prefab, parent)`; to inject existing hierarchies use `resolver.InjectGameObjectWithRelations(root)`.

- EditMode reliability: In EditMode tests, prefer `[UnityTest]` and `yield return null` after creating objects and after initializing the entry point so Unity has a frame to register new objects before `FindObjectsOfType` runs and to allow assignments to complete.
- Active scene filter: Entry points operate on the active scene only. In EditMode, create a new scene with `SceneManager.CreateScene`, set it active, and move your test hierarchy into it before calling `Initialize()`.
- IncludeInactive: Control with `RelationalSceneAssignmentOptions(includeInactive: bool)`.

Zenject/Extenject

- Runtime usage: Add `RelationalComponentsInstaller` to your `SceneContext`. It binds `IRelationalComponentAssigner` and runs `RelationalComponentSceneInitializer` once the container is ready. The installer exposes toggles to assign on initialize and to listen for additive scenes.
- Tests: Bind a concrete `AttributeMetadataCache` instance and construct the assigner with that cache. Then resolve `IInitializable` and call `Initialize()`.
- EditMode reliability: As with VContainer, consider `[UnityTest]` with a `yield return null` after creating objects and after calling `Initialize()` to allow Unity to register objects and complete assignments.
- Active scene filter: Initial one-time scan operates on the active scene only. The additive-scene listener processes only newly loaded scenes (not all loaded scenes).
  - Prefabs & GameObjects: `container.InstantiateComponentWithRelations(...)`, `container.InstantiateGameObjectWithRelations(...)`, or `container.InjectGameObjectWithRelations(root)`; to inject + assign a single instance: `container.InjectWithRelations(component)`.

### Object Pools (DI-aware)

- Zenject: use `RelationalMemoryPool<T>` (or `<TParam, T>`) to assign relational fields in `OnSpawned` automatically.
- VContainer: create pools with `RelationalObjectPools.CreatePoolWithRelations(...)` and rent via `pool.GetWithRelations(resolver)` to inject + assign.

Common pitfalls and how to avoid them

- "No such registration … RelationalComponentEntryPoint": You're resolving in a plain container without `LifetimeScope`. Construct the entry point manually as shown above.
- Optional integrations don't compile: Ensure the scripting define symbols are present. UPM adds them automatically via `versionDefines`; manual imports require adding them in Player Settings.
- Fields remain null in tests: Create the required components on the expected hierarchy, then run the DI initialization entry point after that hierarchy is ready. An incomplete `AttributeMetadataCache` cannot hide live fields.

---

## 📚 Related Documentation

**Core Guides:**

- [Getting Started](../../overview/getting-started.md) - Your first 5 minutes with Unity Helpers
- [Main README](../../readme.md) - Complete feature overview
- [Feature Index](../../overview/index.md) - Alphabetical reference

**Related Features:**

- [Effects System](../effects/effects-system.md) - Data-driven buffs/debuffs with attributes and tags
- [Singletons](../utilities/singletons.md) - Runtime and ScriptableObject singleton patterns
- [Editor Tools](../editor-tools/editor-tools-guide.md) - Attribute Metadata Cache generator

**DI Integration Samples:**

- VContainer Integration - Import the `DI - VContainer` package sample
- Zenject Integration - Import the `DI - Zenject` package sample
- Reflex Integration - Import the `DI - Reflex` package sample

**Need help?** [Open an issue](https://github.com/wallstop/unity-helpers/issues) | [Troubleshooting](#troubleshooting)

### Validate field types during compilation

The `WUH025` analyzer reports unsupported relational field declarations, including multidimensional
arrays and nested collections. In **Analyzer Policies**, select **Error** for WUH025 to reject them
during compilation. See [relational analyzer configuration](../analyzers.md#wuh025-unsupported-relational-field).
Runtime checks still protect older assemblies and generic fields whose concrete type is unknown
at declaration time. Interface fields remain single-component contracts, including enumerable interfaces.
