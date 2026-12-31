# Getting Started with Unity Helpers

**This guide introduces key features that can help reduce repetitive coding patterns.**

Unity Helpers is a toolkit used in commercial games that reduces common boilerplate patterns in Unity development. This guide covers the top features and basic usage patterns, whether you're a beginner or a senior engineer.

## Core Features

**Three core principles:**

### 1. 🎯 Reduced Boilerplate

**Common APIs:**

- Random selection with weights? → `random.NextWeightedIndex(weights)`
- Auto-wire components? → `[SiblingComponent] private Animator animator;`
- Gaussian distribution? Perlin noise? → Built-in, one method call

**Self-documenting code:**

<!-- doc-sample: compiles -->

```csharp
[SiblingComponent] private Animator animator;                      // Clear intent
[ParentComponent(OnlyAncestors = true)] private Rigidbody2D rb;  // Explicit search
[ChildComponent(MaxDepth = 1)] private Collider2D[] colliders;   // Limited scope
```

**Error messages:**

- Missing components? → Full GameObject path + component type
- Invalid queries? → Explanation of what went wrong + how to fix it
- Schema issues? → Specific guidance for your serialization problem

### 2. ⚡ Performance Characteristics

Use the feature guides to choose an API, then profile the complete operation in your target player:

- [Random generators](../features/utilities/random-generators.md) offer explicit seeds, saved state
  and several sampling operations. The [benchmark tables](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md)
  describe particular workloads and environments.
- [Spatial queries](../features/spatial/spatial-trees-2d-guide.md) index a fixed data set to reduce
  repeated full scans. Query cost still depends on the data distribution and number of results.
- [Pooling](../features/utilities/pooling-guide.md) reuses storage. Cold rents, growth, captured
  callbacks and returned copies can still allocate.
- [Reflection helpers](../features/utilities/reflection-helpers.md) cache repeated member access;
  their available strategies differ between Editor, Mono and AOT players.

### 3. ✅ Testing & Compatibility

The package has **23,000+ automated tests** and supports Unity 2021.3 and later. Test the features
you use in your actual player configuration, especially reflection, stripping, optional integrations
and platform storage. An Editor pass does not establish every backend's behavior.

For saved data, follow the [serialization guide](../features/serialization/wallstop-proto-public-survey.md).
Keep field identities stable and test old saves before adopting a new model or package version.
Schema evolution provides tools for compatibility; arbitrary model changes can still lose data.

---

## Choose Your Path

### 🎯 Path 1: "I Have a Specific Problem"

Jump directly to the solution you need:

**Performance Issues?**

- Slow random number generation → [Random Generators](#example-1-random-generation-beginner)
- Too many objects to search → [Spatial Queries](#example-3-spatial-queries-intermediate)
- Frame drops from allocations → [Buffering Pattern](../readme.md#buffering-pattern)

**Workflow Issues?**

- Writing too much GetComponent → [Auto Component Wiring](#example-2-component-wiring-beginner)
- Manual sprite animation setup → [Editor Tools](../features/editor-tools/editor-tools-guide.md)
- Prefab validation problems → [Prefab Checker](../features/editor-tools/editor-tools-guide.md#prefab-checker)

**Architecture Issues?**

- Need global settings → [Singletons](../features/utilities/singletons.md)
- Need buff/debuff system → [Effects System](../features/effects/effects-system.md)
- Need save/load system → [Serialization](../features/serialization/serialization.md)
- Migrating from Odin Inspector → [Odin Migration Guide](../guides/odin-migration-guide.md)

### 📚 Path 2: "I Want to Understand the Full Picture"

Full documentation overview (best for team leads and senior developers):

1. Read [Main Documentation](../readme.md) - Full feature overview
2. Review [Features Documentation](./index.md) - Detailed API documentation
3. Explore category-specific guides as needed

### 💡 Path 3: "I Learn Best from Examples"

See it working first, understand the theory later:

1. Follow the [3 Quick Examples](#three-quick-examples) below
2. Import the package samples in Package Manager (each sample has a README) for DI integration examples
3. Modify examples for your specific needs
4. Read the detailed guides when you need to go deeper

---

## Installation

See the [Installation section](../readme.md#installation) in the main README for detailed installation instructions using:

- **OpenUPM** (Recommended): Easy version management via Package Manager or CLI
- **Git URL**: Direct from GitHub, great for CI/CD pipelines
- **NPM Registry**: For teams already using NPM scoped registries
- **Source**: Import `.unitypackage` from releases, or clone the repository

After installation, verify the package appears in **Window → Package Manager** under "My Registries" or "In Project".

### Compatibility source import

External C# 9 `netstandard2.1` projects that already supply Unity compatibility shims can
import the package's source list in their `.csproj`. Adjust the path to your package's
`Runtime` directory.

```xml
<Import Project="../Packages/com.wallstop-studios.unity-helpers/Runtime/UnityHelpers.Compatibility.props" />
```

The import supplies the random generators, WallstopProto runtime, and supporting helper sources
used by this compatibility profile. It resolves the source paths from the installed package.
Keep `UnityHelpers.Enums.props` next to `UnityHelpers.Compatibility.props`. The compatibility
import includes the enum source list automatically, including the [runtime enum APIs](../features/utilities/math-and-extensions.md#runtime-type-parsing-and-coercion).

Remove your matching package `Compile` entries, including any manual entries for `Deque.cs`,
`SerializationScratchScope.cs` and `SerializationScratchFrame.cs`. The import already includes
these files for protobuf support. For the default build, reference both `protobuf-net.dll` and
`protobuf-net.Core.dll` from the same package's `Runtime/Protobuf-Net` directory. The package
includes patches that `Deque<T>` uses during serialization.

Keep your other references, the WallstopProto analyzer and your compatibility types for Unity
APIs, buffers and serialization. If you're upgrading older buffer
shims, check that they provide `Buffers.GetStringBuilder(int, out StringBuilder)` for string
operations and `SetBuffers<T>.GetHashSetPool(IEqualityComparer<T>)` for dictionary comparisons.
The rented set must use the supplied key comparer.

The installed package version controls which files the import selects. Call
`WProtoBuiltInFormatters.RegisterAll()` during .NET startup when you use the built-in
WallstopProto formatters.

---

## Three Quick Examples

### Example 1: Random Generation (Beginner)

**Problem:** You need weighted loot selection and a random generator with explicit saved state.

**Solution:**

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Random;
using WallstopStudios.UnityHelpers.Core.Extension;

public class LootDrop : MonoBehaviour
{
    void Start()
    {
        IRandom rng = new PcgRandom(1234);

        // Basic usage
        int damage = rng.Next(10, 20);
        float chance = rng.NextFloat();

        // Weighted random selection
        string[] loot = { "Common", "Rare", "Epic", "Legendary" };
        float[] weights = { 0.6f, 0.25f, 0.10f, 0.05f };
        int index = rng.NextWeightedIndex(weights);
        Debug.Log($"Dropped: {loot[index]}");
    }
}
```

`UnityEngine.Random` can also be seeded through `InitState`, but it owns a global stream.
The example uses a separate `PcgRandom` instance. Keep that instance between draws in your game;
recreating it with the same seed restarts the sequence. Use a saved snapshot to resume mid-stream.

**Learn More:** [Random Performance](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md)

---

### Example 2: Component Wiring (Beginner)

**Problem:** Writing `GetComponent` calls everywhere is tedious and error-prone.

**Solution:**

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Attributes;

public class Player : MonoBehaviour
{
    // Auto-finds SpriteRenderer on same GameObject
    [SiblingComponent]
    private SpriteRenderer spriteRenderer;

    // Auto-finds Rigidbody2D in parent hierarchy
    [ParentComponent]
    private Rigidbody2D rigidbody;

    // Auto-finds all Collider2D in immediate children only
    [ChildComponent(OnlyDescendants = true, MaxDepth = 1)]
    private Collider2D[] childColliders;

    void Awake()
    {
        // One call wires all attributed components
        this.AssignRelationalComponents();

        // Now use them
        spriteRenderer.color = Color.red;
        rigidbody.velocity = Vector2.up * 5f;
        Debug.Log($"Found {childColliders.Length} child colliders");
    }
}
```

> ⚠️ **Common Mistake:** Don't call `AssignRelationalComponents()` in `Update()` -
> it should only run once during initialization (Awake/Start).

**Learn More:** [Relational Components](../features/relational-components/relational-components.md)

---

#### Using With DI Containers (VContainer/Zenject/Reflex)

- If you use dependency injection, you can auto-populate relational fields right after DI injection.
- Quick setup:
  - VContainer: in `LifetimeScope.Configure`, call `builder.RegisterRelationalComponents()`.
  - Zenject/Extenject: add `RelationalComponentsInstaller` to your `SceneContext` and (optionally) enable the scene scan on initialize.
  - Reflex: attach `RelationalComponentsInstaller` alongside your `SceneScope`. The installer binds the assigner, hydrates the active scene, and can listen for additive scenes. Use `ContainerRelationalExtensions` helpers (`InjectWithRelations`, `InstantiateGameObjectWithRelations`, etc.) when spawning objects through the container.
- Samples: Import the VContainer, Zenject, and Reflex integration samples from Package Manager
- Full guide with scenarios and testing tips: [Dependency Injection Integrations](../features/relational-components/relational-components.md#dependency-injection-integrations)

### Example 3: Spatial Queries (Intermediate)

**Problem:** Finding nearby objects with `FindObjectsOfType` and distance checks is O(n) and slow.

**Solution:**

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.DataStructure;
using UnityEngine;
using System.Collections.Generic;

public sealed class Enemy : MonoBehaviour { }

public class EnemyManager : MonoBehaviour
{
    private QuadTree2D<Enemy> enemyTree;
    private List<Enemy> nearbyBuffer = new(64); // Reusable buffer

    void Start()
    {
        // Build tree once (O(n log n))
        Enemy[] enemies = FindObjectsOfType<Enemy>();
        enemyTree = new QuadTree2D<Enemy>(enemies, e => e.transform.position);
    }

    public List<Enemy> GetEnemiesNearPlayer(Vector2 playerPos, float radius)
    {
        nearbyBuffer.Clear();

        // Reuse the buffer; cost also depends on the number of results.
        enemyTree.GetElementsInRange(playerPos, radius, nearbyBuffer);

        return nearbyBuffer;
    }
}
```

> ⚠️ **Common Mistake:** Spatial trees are **immutable** - you must rebuild the tree
> when enemy positions change. For frequently moving objects, use `SpatialHash2D` instead.

**Learn More:**

- [2D Spatial Trees Guide](../features/spatial/spatial-trees-2d-guide.md)
- [Performance Benchmarks](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/spatial-tree-2d-performance.md)

---

## What Should I Learn Next?

Based on your needs:

### For Gameplay Programmers

1. **Master the Effects System** - Data-driven buffs/debuffs
   - Start: [Effects System TL;DR](../features/effects/effects-system.md#tldr-what-problem-this-solves)
   - Why: Build status effects without writing repetitive code

2. **Use Spatial Trees for AI** - Efficient awareness systems
   - Start: [Spatial Trees 2D Guide](../features/spatial/spatial-trees-2d-guide.md)
   - Why: Make enemy AI scale to hundreds of units

3. **Learn Serialization** - Save systems and networking
   - Start: [Serialization Guide](../features/serialization/serialization.md)
   - Why: Save/load with Unity types supported

### For Tools/Editor Programmers

1. **Explore Editor Tools** - Automate your asset pipeline
   - Start: [Editor Tools Guide](../features/editor-tools/editor-tools-guide.md)
   - Why: 30+ tools for sprites, animations, validation, and more

2. **Use ScriptableObject Singletons** - Global settings management
   - Start: [Singletons Guide](../features/utilities/singletons.md)
   - Why: Auto-created, Odin-compatible config assets

3. **Master Property Drawers** - Better inspector workflows
   - Start: [Property Drawers](../features/editor-tools/editor-tools-guide.md#property-drawers--attributes)
   - Why: Conditional fields, dropdowns, validation

### For Performance-Focused Developers

1. **Study Data Structures** - Choose the right container
   - Start: [Data Structures Guide](../features/utilities/data-structures.md)
   - Why: Heaps, tries, sparse sets, and more with clear trade-offs

2. **Use Math Helpers** - Avoid common pitfalls
   - Start: [Math & Extensions](../features/utilities/math-and-extensions.md)
   - Why: Modulo, geometry, color averaging, and more

3. **Adopt the Buffering Pattern** - Zero-allocation queries
   - Start: [Buffering Pattern](../readme.md#buffering-pattern)
   - Why: Stable GC even under load

---

## Common Questions

### "Is this production-ready?"

Yes! Unity Helpers is:

- ✅ Used in shipped commercial games
- ✅ 23,000+ automated test cases
- ✅ Compatible with Unity 2022, 2023, and Unity 6
- ✅ Zero external dependencies: protobuf-net is bundled
- ✅ **Fully WebGL/IL2CPP compatible** with optimized SINGLE_THREADED hot paths
- ✅ **Multiplatform support** - Desktop, Mobile, Web, and Consoles
- ⚠️ Requires .NET Standard 2.1

### "Will this conflict with my existing code?"

No! Unity Helpers:

- ✅ Uses namespaces (`WallstopStudios.UnityHelpers.*`)
- ✅ Doesn't modify Unity types or global state
- ✅ Opt-in design - use what you need

### "How do I get help?"

1. Check the [Troubleshooting section](../features/relational-components/relational-components.md#troubleshooting)
   in the relevant guide
2. Search the [GitHub Issues](https://github.com/wallstop/unity-helpers/issues)
3. Open a new issue with code examples and error messages

### "Can I use this in commercial projects?"

Yes! Unity Helpers is released under the [MIT License](../project/license.md) -
use it freely in commercial projects.

---

## Next Steps

Pick one feature that solves your immediate problem:

| Your Need             | Start Here                                                                                                                             | Time to Learn |
| --------------------- | -------------------------------------------------------------------------------------------------------------------------------------- | ------------- |
| Faster random numbers | [Random Performance](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md) | ~5 min        |
| Auto-wire components  | [Relational Components](../features/relational-components/relational-components.md)                                                    | ~10 min       |
| Spatial queries       | [2D Spatial Trees](../features/spatial/spatial-trees-2d-guide.md)                                                                      | ~15 min       |
| Buff/debuff system    | [Effects System](../features/effects/effects-system.md)                                                                                | ~20 min       |
| Save/load data        | [Serialization](../features/serialization/serialization.md)                                                                            | ~20 min       |
| Editor automation     | [Editor Tools](../features/editor-tools/editor-tools-guide.md)                                                                         | ~30 min       |
| Global settings       | [Singletons](../features/utilities/singletons.md)                                                                                      | ~10 min       |

---

**Ready to dive deeper?** Return to the [main README](../readme.md) for the complete feature list.

**Building something cool?** We'd love to hear about it! Share your experience by opening an
[issue](https://github.com/wallstop/unity-helpers/issues).

---

## 📚 Related Documentation

**Core Guides:**

- [Main README](../readme.md) - Complete feature overview
- [Feature Index](./index.md) - Alphabetical reference
- [Glossary](./glossary.md) - Term definitions
- [Odin Migration Guide](../guides/odin-migration-guide.md) - Migrate from Odin Inspector

**Deep Dives:**

- [Relational Components](../features/relational-components/relational-components.md) - Auto-wiring guide
- [Effects System](../features/effects/effects-system.md) - Buff/debuff system
- [Spatial Trees 2D](../features/spatial/spatial-trees-2d-guide.md) - Fast spatial queries
- [Serialization](../features/serialization/serialization.md) - Save systems and networking
- [Editor Tools](../features/editor-tools/editor-tools-guide.md) - Asset pipeline automation

**DI Integration:**

- VContainer Sample - VContainer integration guide (import the sample from Package Manager)
- Zenject Sample - Zenject integration guide (import the sample from Package Manager)

**Need help?** [Open an issue](https://github.com/wallstop/unity-helpers/issues) or check [Troubleshooting](../features/relational-components/relational-components.md#troubleshooting)
