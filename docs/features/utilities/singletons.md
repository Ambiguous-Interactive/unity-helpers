# Singleton Utilities (Runtime + ScriptableObject)

Visual

![Singletons Lifecycle](../../images/utilities/singletons/singletons-lifecycle.svg)

This package includes two lightweight, production‑ready singleton helpers that make global access patterns safe, consistent, and testable:

- `RuntimeSingleton<T>`: a component singleton that ensures one instance exists in play mode, optionally persists across scenes, and self‑initializes when first accessed.
- `ScriptableObjectSingleton<T>`: a configuration/data singleton backed by a single asset under `Resources/`, with an editor auto‑creator to keep assets present and correctly placed.

> Odin compatibility: when Odin Inspector is installed as the `odininspector` package, the singleton bases inherit from Odin's serialized base types. With `WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES` defined, or without Odin, they compile against Unity's `MonoBehaviour` / `ScriptableObject` base types. Consumer assemblies do not inherit this package's `WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR` symbol; use a project-local asmdef version define for your own conditional Odin code.

## TL;DR: What Problem This Solves

- Stop hand‑rolling global access. Get a single, safe instance you can call from anywhere.
- Choose between a scene‑resident component or a project asset for settings/data.
- No manual setup: instances auto‑create on first use; ScriptableObject assets auto‑create/move under `Resources/` in the Editor.

## Auto-loading singletons

- Add `[AutoLoadSingleton]` to any `RuntimeSingleton<T>` or `ScriptableObjectSingleton<T>` to have it instantiated automatically.
- The editor’s Attribute Metadata generator discovers those attributes (via `TypeCache`) and serializes the type name + load phase into `AttributeMetadataCache`. No manual registration or code-generation is required.
- At runtime (play mode only), `SingletonAutoLoader` reads the serialized entries and uses reflection to touch each singleton’s `Instance` during the configured `RuntimeInitializeLoadType` (default `BeforeSplashScreen`).
- If the first scene contains an active copy of a `RuntimeSingleton<T>`, that copy becomes `Instance`, also for objects that awake before it, and the instance that was created before the scene loaded is destroyed. Values authored in the first scene therefore win.
- A copy that awakes later, for example in the second scene, is destroyed as a duplicate if another instance remains assigned. In 3.8.0 it stayed if nothing had read `Instance` before.
- `HasInstance` is already `true` while the first scene loads, unless the load phase is `AfterSceneLoad`.
- Do not keep a reference to an auto-loaded `RuntimeSingleton<T>` from before the first scene if that scene has a copy or creates one while it awakes; read `Instance` again.
- Prefer auto-loading only for global services/data that every scene requires; optional or level-specific systems should still call `Instance` manually.
- Example:

<!-- doc-sample: compiles -->

```csharp
[AutoLoadSingleton(RuntimeInitializeLoadType.BeforeSceneLoad)]
public sealed class GlobalAudioSettings : ScriptableObjectSingleton<GlobalAudioSettings>
{
    public float masterVolume = 0.8f;
}
```

Quick decision guide

- Need a behaviour that runs (Update, events, coroutines) and may persist across scenes? Use `RuntimeSingleton<T>`.
- Need global config/data you edit in the Inspector and load from any scene? Use `ScriptableObjectSingleton<T>`.

## Quick Start (1 minute)

RuntimeSingleton

```csharp
public sealed class GameServices : RuntimeSingleton<GameServices>
{
    // Optional: keep across scene loads
    protected override bool Preserve => true;
}

// Use anywhere
GameServices.Instance.DoThing();
```

ScriptableObjectSingleton

<!-- doc-sample: compiles -->

```csharp
[CreateAssetMenu(menuName = "Game/Audio Settings")]
[ScriptableSingletonPath("Settings/Audio")] // Assets/Resources/Settings/Audio/AudioSettings.asset
public sealed class AudioSettings : ScriptableObjectSingleton<AudioSettings>
{
    public float masterVolume = 0.8f;
}

// Use anywhere (asset auto‑created/moved by the editor tool)
float vol = AudioSettings.Instance.masterVolume;
```

Contents

- Odin Compatibility
- When To Use / Not To Use
- RuntimeSingleton<T>
  - Lifecycle diagram, examples, pitfalls
- ScriptableObjectSingleton<T>
  - Lookup + auto‑creator diagrams, examples, tips
- Scenarios & Guidance
- Troubleshooting

<a id="odin-compatibility"></a>

## Odin Compatibility

- With Odin installed as the `odininspector` package, `RuntimeSingleton<T>` inherits from Odin's `SerializedMonoBehaviour`, and `ScriptableObjectSingleton<T>` inherits from Odin's `SerializedScriptableObject`.
- Without Odin, those same public types compile through Unity's `MonoBehaviour` and `ScriptableObject` base classes, so registry installs do not need Sirenix assemblies.
- Add `WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES` to **Player Settings > Other Settings > Scripting Define Symbols** for each target to use Unity bases for both singleton families and `AttributeEffect` while Odin is installed. This project-wide setting keeps Odin drawers and other integrations enabled and works in Odin compatibility builds. It is a compile-time choice; an attribute or runtime setting cannot change a C# base class.
- Changing the base removes Odin serialization from singleton fields. Migrate any Odin-only saved fields before switching; the symbol does not convert saved data.
- Odin editor integrations for Odin serialized targets are enabled by the same package-owned define.
- Consumer assemblies do not inherit this package's `WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR` symbol. If your own code conditionally references Odin types, define a project-local asmdef version define for `odininspector`.

<a id="when-to-use"></a>

## When To Use

- `RuntimeSingleton<T>`
  - Cross‑scene services (thread dispatcher, audio router, global managers).
  - Utility components that should always be available via `T.Instance`.
  - Creating the instance on demand when not found in the scene.

- `ScriptableObjectSingleton<T>`
  - Global settings/configuration (graphics, audio, feature flags).
  - Data that should be edited as an asset and loaded via `Resources`.
  - Consistent project setup for teams (auto‑created asset on editor load).

<a id="when-not-to-use"></a>

## When Not To Use

- Prefer DI/service locators for heavily decoupled architectures requiring multiple implementations per environment, or for test seams where global state is undesirable.
- Avoid `RuntimeSingleton<T>` for ephemeral, per‑scene logic or objects that should be duplicated in additive scenes.
- Avoid `ScriptableObjectSingleton<T>` for save data or level‑specific data that should not live in Resources or should have multiple instances.

<a id="runtime-singleton"></a>

## `RuntimeSingleton<T>` Overview

- Access via `T.Instance` (creates a new `GameObject` named `"<Type>-Singleton"` and adds `T` if none exists; otherwise finds an existing active instance).
- `HasInstance` lets you check for an existing instance without creating one.
- `TryGetInstance(out T instance)` returns the assigned live instance in one call. It returns
  `false` and a managed `null` when the cache is empty, destroyed, or pending destruction. It
  never creates a GameObject or enters the main-thread creation guard. Only the main thread searches
  for a scene-authored replacement while the first scene loads.
- A worker can read a cached instance. Each call takes its own snapshot, so the cache can change
  between `HasInstance` and `Instance`. A cache miss on a worker makes `Instance` throw
  `InvalidOperationException`. Use `TryGetInstance` for a single lookup. A snapshot does not keep
  the component alive. Check it again on the main thread before using Unity APIs.
- `Preserve` (virtual, default `true`) controls `DontDestroyOnLoad`.
- `CreationPolicy` reports whether on-demand creation is allowed; see [Controlling on-demand creation](#controlling-on-demand-creation).
- Handles duplicate detection and cleans up the instance reference on destroy. When play mode starts, the
  static cache resets without destroying live components. The reset runs before the first auto-loaded
  singleton is created, also when domain reload is disabled. A copy in the first scene replaces an
  instance that was created before that scene loaded, so scene-authored values remain available.

`ClearInstance()` runs on the main thread and destroys the current snapshot of active and inactive
instances. It stops their coroutines before requesting destruction and resets the cache even when
cleanup fails. Unity dispatches and logs exceptions from `OnDisable` and `OnDestroy`.

In EditMode, destruction invokes those callbacks immediately. A callback's clear request for another
singleton type waits until the current type finishes, including when the objects share a GameObject
or have a parent/child relationship. Repeated requests for a pending or clearing type are ignored.
The outermost clear finishes all queued requests before returning. In PlayMode, Unity defers
object destruction normally; startup cache-only resets preserve authored objects.

Singleton components on a GameObject pending destruction, including inactive children and other
singleton types, immediately stop reporting `HasInstance` and are excluded from discovery. Once
`ClearInstance()` returns, a same-frame `Instance` access can therefore create a fresh instance
without reviving the one Unity is about to destroy. `NeverCreate` returns `null` until a new authored
instance appears. The same exclusion applies when `Start()` destroys a duplicate singleton's
GameObject, and survives cache-only resets before the frame ends. Pending state belongs to the
component, so there is no static collection retaining destroyed GameObjects. If a creation callback
calls `ClearInstance()` or immediately destroys its own singleton, that `Instance` access returns
`null` without retrying creation; a later access can try again. Registering an authored instance also invalidates an earlier same-frame
`NeverCreate` miss, so a surviving duplicate remains discoverable after the primary is cleared.

While an explicit clear is running synchronously, callbacks can still resolve unaffected live
instances but cannot create missing ones. Deferred PlayMode callbacks run after the clear returns
and follow the normal lookup policy; the application-shutdown guard prevents creation while
Unity is quitting.

`Start()` rechecks the owner after reporting a duplicate. If a callback cleared the owner, an
active copy can take over. Cleanup detaches a surviving child before destroying the duplicate
GameObject. If both must share a hierarchy, cleanup removes only the duplicate component.
Unity can refuse removal when another component requires it. Use `TryGetInstance` to find the
owner even if `GetComponent` still returns the duplicate. An explicit `ClearInstance()` destroys
the duplicate GameObject if its singleton component is still attached.

Example: Simple service

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Utils;

public sealed class GameServices : RuntimeSingleton<GameServices>
{
    // Disable cross‑scene persistence if desired
    protected override bool Preserve => false;

    public void Log(string message)
    {
        Debug.Log($"[GameServices] {message}");
    }
}

// Usage from anywhere
GameServices.Instance.Log("Hello world");
```

Odin note: `RuntimeSingleton<T>` uses Odin's `SerializedMonoBehaviour` when Odin is installed and both base opt-outs are absent, and Unity's `MonoBehaviour` otherwise. Consumer assemblies that reference Odin types directly still need their own asmdef version define.

Common pitfalls:

- If an inactive instance exists in the scene, `Instance` won’t find it (search excludes inactive objects) and will create a new one.
- When `Preserve` is `true`, `Awake()` detaches the live instance with Unity’s `worldPositionStays` behavior and marks it `DontDestroyOnLoad`, retaining its world position and rotation. Unity cannot preserve shear from a rotated child under a nonuniformly scaled parent when detaching.

Lifecycle diagram:

```text
T.Instance ─┬─ Has _instance? ──▶ return
            │
            ├─ Find active T in scene? ──▶ set _instance, return
            │
            └─ Create GameObject("T-Singleton") + Add T
                 └─ Awake() registers a live instance and applies Preserve
                         └─ Start() reports duplicates and rechecks the assigned instance before cleanup
```

Notes:

- To avoid creation during a sensitive frame, place a pre‑made instance in your bootstrap scene.
- For scene‑local managers, override `Preserve => false`.

<a id="controlling-on-demand-creation"></a>

### Controlling on-demand creation

On-demand creation is what makes `T.Instance` work from anywhere, and it is right for a singleton that
holds no authored state (a coroutine host, a dispatcher). It is wrong for one that does.

A created instance is a bare component: every `[SerializeField]` is left at its default. So a manager
you authored in a boot scene, loaded from the wrong scene, hands back a stand-in with no settings that
behaves like the real thing right up until it writes something. Annotate those:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Attributes;
using WallstopStudios.UnityHelpers.Core.Helper;
using WallstopStudios.UnityHelpers.Utils;

public sealed class SaveSettings : ScriptableObject { }

[SingletonCreation(SingletonCreationPolicy.NeverCreate)]
public sealed class SaveManager : RuntimeSingleton<SaveManager>
{
    [SerializeField]
    private SaveSettings _settings;
}
```

`SaveManager.Instance` returns the instance in the scene when there is one and `null` when there
is not, logging one warning naming the type instead of substituting an empty stand-in. The policy
governs _creation_ only; an instance you authored is still found and still served.

| Policy                                   | `Instance` with no instance in any loaded scene            |
| ---------------------------------------- | ---------------------------------------------------------- |
| `CreateOnDemand` (default, no attribute) | Creates `"<Type>-Singleton"` and returns the new component |
| `NeverCreate`                            | Returns `null` and logs one warning per type               |

Notes:

- The decision is read from the type rather than from a virtual property, because there is no instance
  to ask when the question is whether to make one.
- The warning is logged once per type and re-armed by `ClearInstance()`, so a per-frame access cannot
  flood the console. In play mode the refused lookup is remembered too, so `if (X.Instance != null)`
  in `Update()` costs nothing after the first miss.
- **`ClearInstance()` is not a reset for these.** It destroys every live instance, and a `NeverCreate`
  type will not build a replacement; `Instance` stays `null` until something else creates one. Use it
  in tests and in editor tooling that is about to reload the scene, not as a runtime reset.
- It is a development diagnostic: release players skip it entirely.
- Once Unity begins application shutdown, neither singleton family creates or loads a missing
  instance. A live instance already found remains available so teardown code can finish against it.
- Write every runtime singleton as `sealed class X : RuntimeSingleton<X>`. If a sibling inherits
  `RuntimeSingleton<X>` with a different runtime type, its `Awake` is rejected and logged rather than
  entering `X`'s cache.
- `ScriptableObjectSingleton<T>` needs no policy. It never creates an asset at runtime: a missing one
  already returns `null` with a warning. The editor's opt-out for asset creation is
  `[ExcludeFromSingletonCreation]`.
- Pairing `NeverCreate` with `[AutoLoadSingleton]` at any phase before `AfterSceneLoad` is reported in
  the editor: the auto-load runs before any scene exists, so it can only ever find nothing.

<a id="scriptableobject-singleton"></a>

## `ScriptableObjectSingleton<T>` Overview

- `T.Instance` loads on first access. An asset at the path recorded in singleton metadata takes priority.
- If a fallback search finds several assets, it warns and picks the first live asset in natural name
  order (`Entry2` before `Entry10`). Each Unity object counts once. Distinct assets with equal settings
  still count separately, even if their `Equals` methods say they match.
- If a warning handler destroys some candidates, selection continues with the survivors. If it
  destroys them all, `Instance` returns `null` and the next main-thread read can retry.
- If a load callback reads the same singleton, the nested `Instance` read returns `null`. This also
  applies when loading one asset requests another that reads the first. Let the first load finish
  before using its result. A completed lookup that found no asset remains cached.
- `HasInstance` indicates whether the lazy value exists and is not null.
- `TryGetInstance(out T instance)` returns an already loaded live asset, or `false` and a
  managed `null`. It never evaluates an unloaded or faulted lazy loader, searches Resources,
  repairs a destroyed cache, or creates an asset. Both singleton families allow this cache
  lookup from a worker thread; use the returned object only with Unity's usual thread rules.
- Optional `[ScriptableSingletonPath("Sub/Folder")]` to control the `Resources` subfolder. Blank subfolders, including whitespace wrapped in slashes, fall back to the type name in the Resources root. Spaces inside a nonblank folder name are preserved.
- Editor utility auto‑creates and relocates assets: see the “ScriptableObject Singleton Creator” in the Editor Tools Guide.

Example: Settings asset

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;
using WallstopStudios.UnityHelpers.Core.Attributes;

[ScriptableSingletonPath("Settings/Audio")]
public sealed class AudioSettings : ScriptableObjectSingleton<AudioSettings>
{
    public float musicVolume = 0.8f;
    public bool enableSpatialAudio = true;
}

// Usage at runtime
float vol = AudioSettings.Instance.musicVolume;
```

Odin note: `ScriptableObjectSingleton<T>` uses Odin's `SerializedScriptableObject` when Odin is installed and both base opt-outs are absent, and Unity's `ScriptableObject` otherwise. Keep any additional Odin-only consumer code behind a consumer-owned define.

Cache reset callbacks run on the main thread before the old asset reference is released. Override
`OnInstanceCleared()` to release derived caches. Reading `Instance` inside that callback still returns
the live asset being cleared. If cleanup destroys that asset, `Instance` returns null until the
reset finishes. A nested reset of the same singleton is ignored, including a reset reached through
another singleton's callback. During the global scene-load reset, live cached assets remain
available, but uncached or destroyed assets cannot load until all callbacks finish. Recursive
global resets are ignored, so each callback runs at most once per pass. A load invalidated by a
synchronous reset returns null. The same applies if all candidates are destroyed during the load.
A later lookup can try again. Callback exceptions are logged once. The reset still replaces the lazy
loader and rearms metadata lookup. The reset itself does not destroy the asset or
schedule destruction as `RuntimeSingleton<T>.ClearInstance()` does. `HasInstance`
becomes false until the next lookup, which can return the same live asset even in the same frame.
Once Unity has actually destroyed an asset, `HasInstance` excludes it through Unity's native null
check, and the next main-thread lookup repairs that stale cache. During shutdown, that lookup
drops the destroyed cached reference and leaves the replacement loader unevaluated. Pending-destruction tracking for runtime GameObjects therefore does
not apply to this cache-only reset.

| State when reset starts                | Callback behavior                                 | Result after reset                      |
| -------------------------------------- | ------------------------------------------------- | --------------------------------------- |
| Never loaded, missing, or failed load  | No callback                                       | Fresh lazy loader and metadata lookup   |
| Live cached asset                      | Invoke once with the old instance still available | Cache empty; asset remains alive        |
| Destroyed cached asset                 | No callback                                       | Fresh lazy loader and metadata lookup   |
| Callback resets the same type          | Ignore nested reset                               | Outer reset completes once              |
| Callback destroys its asset            | Refuse reload until reset finishes                | Next access can load a surviving asset  |
| Global callback requests another reset | Ignore recursive global reset                     | Each callback runs once per pass        |
| Callback throws                        | Log the exception                                 | Cache empty; next access may load again |

Asset management tips:

- Place the asset under `Assets/Resources/` (or under the path from `[ScriptableSingletonPath]`).
- The Editor’s “ScriptableObject Singleton Creator” runs on load to create missing assets and move misplaced ones. Automatic creation respects editor suppression, asset-import workers, and compilation or import activity.

An unexpected error releases the creation guard so a later attempt can run. The active asset batch
still disposes before the guard releases. Created or moved assets remain in place after a failure.
When an asset body is missing but its GUID remains, stale-artifact cleanup requests a synchronous
import before replacement creation. Creation and synchronous import run with batching temporarily
paused before the created asset is checked; the surrounding batch resumes afterward.

Lookup order diagram:

```text
First lookup
  [1] Try the path in metadata, then the recorded Resources folder.
  [2] If none, try the configured path and type name. The Editor also checks asset paths.
  [3] If none, check loaded objects of the singleton type.
  [4] If none, search all Resources for that type.
  [5] If several distinct objects match, warn and choose the first live one by name.
```

Auto‑creator flow (Editor):

```text
On editor load:
  - Scan all ScriptableObjectSingleton<T> types
  - For each non-abstract type:
      - Determine Resources path (attribute or type name)
      - Ensure folder under Assets/Resources
      - If asset exists elsewhere: move to target path
      - Else: create new asset at target path
  - Save & Refresh if changes
```

Asset structure diagram:

```text
Default (no attribute):
Assets/
  Resources/
    AudioSettings.asset         // type name

With [ScriptableSingletonPath("Settings/Audio")]:
Assets/
  Resources/
    Settings/
      Audio/
        AudioSettings.asset
```

<a id="scenarios"></a>

## Scenarios & Guidance

- Global dispatcher: See `UnityMainThreadDispatcher` which derives from `RuntimeSingleton<UnityMainThreadDispatcher>`.
- Global data caches or registries: Use `ScriptableObjectSingleton<T>` so data lives in a single editable asset and loads fast.
- Cross‑scene managers: Keep `Preserve = true` to avoid duplicates across scene loads.

### Data Registries & Lookups (Single Source of Truth)

ScriptableObject singletons excel as in‑project “databases” for content/config:

- Centralize definitions (items, abilities, buffs, NPCs, localization) in one asset.
- Build fast lookup indices (by ID/tag/category) at load or validation time.
- Keep workflows simple: edit in Inspector, no runtime bootstrapping needed.

Example: Items DB with indices

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using UnityEngine;
using WallstopStudios.UnityHelpers.Utils;

[CreateAssetMenu(menuName = "Game/Items DB")]
[ScriptableSingletonPath("DB")] // Assets/Resources/DB/ItemsDb.asset
public sealed class ItemsDb : ScriptableObjectSingleton<ItemsDb>
{
    [System.Serializable]
    public sealed class ItemDef { public int id; public string name; public Sprite icon; }

    public List<ItemDef> items = new();

    // Non-serialized runtime indices
    private readonly Dictionary<int, ItemDef> _byId = new();
    private readonly Dictionary<string, List<ItemDef>> _byName = new();

    private void OnEnable() => RebuildIndices();
    private void OnValidate() => RebuildIndices();

    private void RebuildIndices()
    {
        _byId.Clear();
        _byName.Clear();
        foreach (var it in items)
        {
            if (it == null) continue;
            _byId[it.id] = it;
            (_byName.TryGetValue(it.name, out var list) ? list : (_byName[it.name] = new())).Add(it);
        }
    }

    public static bool TryGetById(int id, out ItemDef def) => Instance._byId.TryGetValue(id, out def);
}

// Usage
if (ItemsDb.TryGetById(42, out var sword)) { /* equip sword */ }
```

Tips

- The auto-creator records each singleton's `Resources` path and GUID in `Assets/Resources/Wallstop Studios/Unity Helpers/ScriptableObjectSingletonMetadata.asset`. Keep this metadata current so a direct lookup can avoid a wider search.
- Keep serialized lists as your source of truth; build dictionaries at load/validate.
- Use `[ScriptableSingletonPath]` to place the asset predictably under `Resources/`.
- Split huge DBs into themed sub‑assets and cross‑reference via indices.
- Consider GUIDs or string IDs for modding; validate uniqueness in `OnValidate`.

#### Example: Content DB with tags, categories, GUIDs (Addressables)

```csharp
using System.Collections.Generic;
using UnityEngine;
using WallstopStudios.UnityHelpers.Utils;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
#endif
using UnityEngine.AddressableAssets;

public enum ContentCategory { Weapon, Armor, Consumable, Quest }

[CreateAssetMenu(menuName = "Game/Content DB")]
[ScriptableSingletonPath("DB")] // Assets/Resources/DB/ContentDb.asset
public sealed class ContentDb : ScriptableObjectSingleton<ContentDb>
{
    [System.Serializable]
    public sealed class ContentDef
    {
        public string guid;                 // stable ID for saves/mods
        public string displayName;
        public ContentCategory category;
        public string[] tags;               // e.g., "fire", "ranged"
        public AssetReferenceGameObject prefab; // addressable ref (optional)
    }

    public List<ContentDef> entries = new();

    // Indices (runtime only)
    private readonly Dictionary<string, ContentDef> _byGuid = new();
    private readonly Dictionary<ContentCategory, List<ContentDef>> _byCategory = new();
    private readonly Dictionary<string, List<ContentDef>> _byTag = new();

    private void OnEnable() => RebuildIndices();
    private void OnValidate() { RebuildIndices(); ValidateEditor(); }

    private void RebuildIndices()
    {
        _byGuid.Clear(); _byCategory.Clear(); _byTag.Clear();
        foreach (var e in entries)
        {
            if (e == null || string.IsNullOrEmpty(e.guid)) continue;
            _byGuid[e.guid] = e;
            (_byCategory.TryGetValue(e.category, out var listCat) ? listCat : (_byCategory[e.category] = new())).Add(e);
            if (e.tags != null)
                foreach (var t in e.tags)
                    if (!string.IsNullOrEmpty(t))
                        (_byTag.TryGetValue(t, out var listTag) ? listTag : (_byTag[t] = new())).Add(e);
        }
    }

    public static bool TryGetByGuid(string guid, out ContentDef def) => Instance._byGuid.TryGetValue(guid, out def);
    public static IReadOnlyList<ContentDef> GetByCategory(ContentCategory cat) =>
        Instance._byCategory.TryGetValue(cat, out var list) ? list : (IReadOnlyList<ContentDef>)System.Array.Empty<ContentDef>();
    public static IReadOnlyList<ContentDef> GetByTag(string tag) =>
        Instance._byTag.TryGetValue(tag, out var list) ? list : (IReadOnlyList<ContentDef>)System.Array.Empty<ContentDef>();

#if UNITY_EDITOR
    private void ValidateEditor()
    {
        // Validate GUID uniqueness
        var seen = new HashSet<string>();
        foreach (var e in entries)
        {
            if (e == null) continue;
            if (string.IsNullOrEmpty(e.guid))
                Debug.LogWarning($"[ContentDb] Entry '{e?.displayName}' has empty GUID", this);
            else if (!seen.Add(e.guid))
                Debug.LogError($"[ContentDb] Duplicate GUID '{e.guid}' detected", this);
        }

        // Validate Addressables (if package installed and editor context)
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        if (settings != null)
        {
            foreach (var e in entries)
            {
                if (e?.prefab == null) continue;
                var guid = e.prefab.AssetGUID;
                if (string.IsNullOrEmpty(guid) || settings.FindAssetEntry(guid) == null)
                    Debug.LogWarning($"[ContentDb] Prefab for '{e.displayName}' is not marked Addressable", this);
            }
        }
    }
#endif
}
```

Why this works well

- One authoritative asset; code reads through stable APIs.
- Deterministic load path via Resources; Addressables used only for content references.
- Indices rebuilt automatically to keep lookups fast and in sync while editing.

### When Not To Use ScriptableObject Singletons as DBs

Use alternatives when one or more of these apply:

- Very large datasets (tens of thousands of records or >10–20 MB serialized)
  - Prefer Addressables catalogs, binary blobs, streaming assets, or an external store; load by page or on demand.
- Frequent live updates/patches without app updates
  - External data sources (remote JSON/Protobuf), Addressables content updates, or platform DBs are better suited.
- Strong need for async/background loading or partial paging
  - Addressables + async APIs give finer loading control versus a monolithic Resources asset.
- Cross‑team/content pipelines that generate data at build time
  - Import raw data into Addressables or assets at build; consider codegen for IDs and indices.
- Complex versioning/migrations of data formats
  - Store version tags and migrate on load, or keep data outside Resources where migrations are simpler to stage.
- Sensitive/untrusted inputs
  - Don’t deserialize untrusted data into SOs; use validated formats and sandboxed loaders.
- Save data
  - Keep save/progression separate from the content DB; reference content by GUID/ID in saves.

### Choosing a Data Distribution Strategy

Use this chart to pick an approach based on constraints:

![Data Distribution Strategy](../../images/utilities/singletons/data-distribution-decision.svg)

<a id="testing-patterns"></a>

## Testing Patterns

### Testing with `RuntimeSingleton<T>`

Runtime singletons require special handling in tests to avoid leaked GameObjects and unpredictable state across test runs. Add `WallstopStudios.UnityHelpers.TestSupport` to your test assembly's references: its `UnityObjectTrackingTestBase` destroys transient objects and tracked disposables after each test. Pair it with `UnityMainThreadDispatcher.AutoCreationScope` when the dispatcher is part of the test.

#### Pattern 1: Extend UnityObjectTrackingTestBase

```csharp
using NUnit.Framework;
using WallstopStudios.UnityHelpers.TestSupport;

public sealed class MyServiceTests : UnityObjectTrackingTestBase
{
    [Test]
    public void MyServiceInitializesCorrectly()
    {
        MyService service = MyService.Instance;
        // UnityObjectTrackingTestBase destroys tracked objects after each test.
        Track(service.gameObject);
        Assert.That(service != null);
    }
}
```

#### Pattern 2: Manual Scope Management

For tests that need finer control over singleton lifecycle:

```csharp
using UnityMainThreadDispatcher = WallstopStudios.UnityHelpers.Core.Helper.UnityMainThreadDispatcher;

public sealed class CustomSingletonTests
{
    private UnityMainThreadDispatcher.AutoCreationScope _scope;

    [SetUp]
    public void SetUp()
    {
        // Enable scoped auto-creation and clean up instances on entry and exit
        _scope = UnityMainThreadDispatcher.AutoCreationScope.Enabled(
            destroyExistingInstanceOnEnter: true,
            destroyInstancesOnDispose: true,
            destroyImmediate: true);
    }

    [TearDown]
    public void TearDown()
    {
        // Restores previous auto-creation state and destroys test-created instances
        _scope?.Dispose();
        _scope = null;
    }

    [Test]
    public void DispatcherIsAvailableInTest()
    {
        var dispatcher = UnityMainThreadDispatcher.Instance;
        Assert.That(dispatcher != null);
    }
}
```

#### Pattern 3: Temporarily Disable Auto-Creation

For specific tests that need to verify behavior when the singleton doesn't exist:

```csharp
[Test]
public void CodeHandlesMissingDispatcherGracefully()
{
    using (UnityMainThreadDispatcher.AutoCreationScope.Disabled(
        destroyExistingInstanceOnEnter: true,
        destroyInstancesOnDispose: true,
        destroyImmediate: true))
    {
        // Inside this scope, accessing Instance won't auto-create
        bool hasInstance = UnityMainThreadDispatcher.HasInstance;
        Assert.That(hasInstance, Is.False);
    }
    // Auto-creation restored after scope exits
}
```

### Testing with `ScriptableObjectSingleton<T>`

ScriptableObject singletons load from `Resources/` and are typically tested in Editor tests where asset manipulation is possible.

#### Pattern 1: Use Editor Test Fixtures

```csharp
using NUnit.Framework;
using WallstopStudios.UnityHelpers.TestSupport;

public sealed class AudioSettingsTests : UnityObjectTrackingTestBase
{
    [Test]
    public void AudioSettingsLoadsFromResources()
    {
        // ScriptableObjectSingleton loads lazily from Resources
        AudioSettings settings = AudioSettings.Instance;
        Assert.That(settings != null);
        Assert.That(settings.masterVolume, Is.InRange(0f, 1f));
    }
}
```

#### Pattern 2: Create Test-Specific Assets

For tests that need controlled data:

```csharp
#if UNITY_EDITOR
[Test]
public void SettingsWithCustomValuesWork()
{
    // Create a test instance (tracked by UnityObjectTrackingTestBase for cleanup)
    AudioSettings testSettings = CreateScriptableObject<AudioSettings>();
    testSettings.masterVolume = 0.5f;

    // Test logic using the instance directly (not via Instance property)
    Assert.That(testSettings.masterVolume, Is.EqualTo(0.5f));
}
#endif
```

### Key Testing Guidelines

1. **Inherit from `UnityObjectTrackingTestBase`**: It cleans up GameObjects, ScriptableObjects and disposables registered through its tracking helpers (`Track<T>()`, `TrackDisposable<T>()`, and related helpers). Track every object you create in a test; untracked objects are not cleaned up.

2. **Use `AutoCreationScope` for dispatcher**: Configure real scoped auto-creation and dispatcher instance cleanup with `Enabled` or `Disabled`; keep fixture helpers in the test assembly. This scope does not clean up arbitrary GameObjects.

3. **Prefer `destroyImmediate: true` in EditMode**: EditMode tests should use `DestroyImmediate` to ensure synchronous cleanup without Unity's delayed destruction.

4. **Track created objects**: Use `Track<T>()` or `TrackDisposable<T>()` to ensure objects are cleaned up after tests.

5. **Clear singleton state between tests**: Domain reloads clear singleton instances, but within a test run you may need explicit cleanup.

<a id="troubleshooting"></a>

## Troubleshooting

## Best Practices

- Prefer placing a pre-made runtime singleton in a bootstrap scene when construction order matters; avoid first-access implicit creation during critical frames.
- For scene-local managers, override `Preserve => false` to prevent cross-scene persistence.
- Keep exactly one singleton asset under `Resources/` for each `ScriptableObjectSingleton<T>`; let the auto-creator relocate any strays.
- Use `[ScriptableSingletonPath]` to group related settings; avoid deep nesting that hurts discoverability.
- With Odin installed, take advantage of `Serialized*` bases for complex serialized fields; without Odin, keep fields Unity-serializable.

- If a fallback search finds multiple ScriptableObject assets, it warns and selects the first live one by name. Keep only the intended asset in Resources.
- `Instance` returns null for ScriptableObject: Ensure the asset exists under `Resources/` and the type name or custom path matches.
- Domain reloads: Both singletons clear cached instances when play mode starts, before anything is auto-loaded, so disabled domain reload works too.
- Leaked GameObjects in tests: Use `UnityObjectTrackingTestBase` and register each created object with its tracking helpers; `AutoCreationScope.Disabled()` only controls dispatcher instances and does not clean up arbitrary GameObjects.

## Related Docs

- Editor tool: [ScriptableObject Singleton Creator](../editor-tools/editor-tools-guide.md#scriptableobject-singleton-creator).
- Test support helpers: [Testing Patterns](../../contributing/testing-patterns.md#reuse-the-packaged-test-helpers).
- Dispatcher testing: [Unity Main Thread Dispatcher Guide](../logging/unity-main-thread-dispatcher.md#test-bootstrap-workflow).
