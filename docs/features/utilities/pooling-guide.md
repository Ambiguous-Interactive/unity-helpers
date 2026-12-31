# Intelligent Pooling System

## TL;DR: Why Use This

- Automatic memory management with intelligent purging that adapts to usage patterns.
- Avoid GC spikes by spreading purges across frames and responding to memory pressure.
- Type-specific policies for different object lifetimes (short-lived lists vs long-lived audio sources).
- Zero-configuration defaults that "just work" with opt-in customization.

---

## Contents

- [Overview](#overview)
- [Quick Start](#quick-start)
- [Single-owner Pools](#single-owner-pools)
- [PoolOptions Configuration](#pooloptions-configuration)
- [Global Settings (PoolPurgeSettings)](#global-settings-poolpurgesettings)
- [Eviction Policies](#eviction-policies)
- [Memory Pressure Detection](#memory-pressure-detection)
- [Size-Aware Policies](#size-aware-policies)
- [Access Frequency Tracking](#access-frequency-tracking)
- [Application Lifecycle Hooks](#application-lifecycle-hooks)
- [Global Pool Registry](#global-pool-registry)
- [Pooling IDisposable Objects](#pooling-idisposable-objects)
- [Renting an Array](#renting-an-array)
- [Borrowing a Buffer for One Operation](#borrowing-a-buffer-for-one-operation)
- [Keeping a Grow-Only Scratch Array](#keeping-a-grow-only-scratch-array)
- [Best Practices](#best-practices)

---

## Overview

The intelligent pooling system provides automatic memory management for `WallstopGenericPool<T>` instances. Instead of pools growing unbounded or requiring manual purge calls, the system:

1. **Tracks usage patterns** - Monitors high-water marks and access frequency
2. **Purges intelligently** - Only removes items unlikely to be needed soon
3. **Spreads work** - Limits purges per operation to avoid GC spikes
4. **Responds to pressure** - Aggressive cleanup when memory is low
5. **Respects object size** - Large objects get stricter policies

```mermaid
flowchart TB
    subgraph "Intelligent Purging Flow"
        Access[Pool Access] --> Track[Track Usage]
        Track --> Check{Purge Trigger?}
        Check -->|Yes| Eligible{Items Eligible?}
        Eligible -->|Idle Timeout Exceeded| Purge[Purge Items]
        Eligible -->|No| Skip[Skip Purge]
        Purge --> Limit{Max Purges/Op?}
        Limit -->|Reached| Pending[Mark Pending]
        Limit -->|Not Reached| Continue[Continue]
    end
```

---

## Quick Start

### Basic Usage (Zero Configuration)

Intelligent purging is **enabled** with conservative defaults in both the Editor and players.
Players need no Editor settings asset. A hidden runtime maintenance component checks registered
pools every 30 seconds of real time by default, including when no code rents from an idle pool.
`GlobalPoolRegistry.BudgetEnforcementIntervalSeconds` sets this interval; changing it takes effect
against the previous maintenance check. Each pool
keeps its own purge interval, idle timeout, retention floor, and gradual purge limit. Maintenance
runs on the main thread while Unity produces frames, even when the time scale is zero.

Lease returns also check the global 50,000-item budget at most once every 30 seconds. Budget
cleanup respects each pool's absolute retention floor, so configured floors can exceed the budget.
Callbacks run outside the registry and storage locks.

A maintenance pass does not allocate because more pools were registered since the last one. Purging
idle items can allocate a small buffer, which later purges on the same thread reuse. A pool
registered during a pass waits for the next one; a pool that is unregistered and registered again
counts as new.

Call `PoolPurgeSettings.DisableGlobally()` before creating pools to opt out of intelligent
purging, or set `UseIntelligentPurging = false` for a pool. The global opt-out also suppresses
the automatic idle timeout, including built-in timeouts for types such as `StringBuilder`.
Setting a size limit alone leaves this opt-out in place. Idle timeouts you supply still apply.
For example, a list that inherits its timeout uses the value you set on
`PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds`.
A built-in timeout on another type stays off. Project Settings supplies a global value when
you apply it, even if the value matches the default.

Set `IdleTimeoutSeconds = 0` on a pool to disable idle cleanup, or omit
`PurgeTrigger.Periodic` to opt out of runtime periodic
maintenance. Set `GlobalPoolRegistry.BudgetEnforcementEnabled = false` to disable automatic
budget checks. Explicit capacity limits take priority over warm retention and spike hysteresis.
Purges with an explicit reason retain the absolute minimum; parameterless `Purge()` keeps the
active warm target.

Basic use needs no configuration:

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Utils;

// Pools automatically use intelligent purging
WallstopGenericPool<List<int>> pool = new(
    producer: () => new List<int>(),
    onGet: list => list.Clear()
);

// Disposing the lease returns the list and may trigger purging.
using PooledResource<List<int>> lease = pool.Get(out List<int> list);
list.Add(1);
list.Add(2);
```

Keep the lease until the last use of `list`. If another caller needs the list, pass the lease
along with it or return a copy of the data. [`WUH034`](../analyzers.md#wuh034-a-discarded-pool-lease)
warns when you discard the lease from either `WallstopGenericPool<T>.Get` overload.

A failed producer or `onGet` callback does not leave an active rental. If `onGet` fails after
an item is created or removed from storage, the pool retires that item through `onDisposal`
and propagates the original failure. Failed prewarming retires every item created before the
failure, including the item whose initialization failed. Acquisition callbacks run outside the
storage lock, so they can query pool state from another thread. Rental counters record attempts;
a failed attempt is removed from the active rental count.

Disposing `PooledResource<T>` runs the configured release callback before parking the item. If that
callback disposes the pool, the returning item is sent to the disposal callback exactly once and is
never added back to the disposed pool. The same guarantee holds when a lease return races
`WallstopGenericPool<T>.Dispose()` in the thread-safe build.

A purge removes its complete selected batch before running `OnPurge` and `onDisposal`, including
in `SINGLE_THREADED` builds. Those callbacks may rent, dispose or purge the same pool: the original
batch still receives each cleanup notification once, and a callback cannot rent an entry selected
for retirement. Nested purges act on the remaining pool; budget limits and minimum retention apply
when each batch is selected.

Purge and disposal snapshots use independent reusable buffers. Each thread and snapshot element
type retains at most four empty buffers, each with capacity at most 4,096 entries. Nested callbacks
hold distinct buffers until their batches finish; returning a buffer clears its item references.
Cold growth, deeper nesting and larger batches can still allocate, and oversized buffers are
discarded after cleanup.

Internal snapshot leases return each buffer once, even if the lease is copied or disposed again
after that buffer has a new owner. Cleanup runs when the owning scope exits, including early
returns and exceptions. Automatic purges acquire their snapshots only when they select an item.

A directly constructed `PooledResource<T>` with a null return callback is an inert wrapper. It
keeps the supplied resource accessible and reserves no disposal slot, even if it is never disposed.
Disposing or copying it has no effect on the resource. Wrappers with a return callback retain their
copy-safe, at-most-once release guarantee.

### Choose When Maintenance Runs

Turn the automatic pass off and empty the pools where a pause does not matter, such as a load
screen:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

public static class LoadScreenMaintenance
{
    public static void Configure()
    {
        GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
    }

    public static void OnLoadScreenShown()
    {
        PoolPurgeSettings.PurgeAllPools();
    }
}
```

`PoolPurgeSettings.PurgeAllPools()` empties every registered pool down to its `MinRetainCount` in one
call. It also removes items that are not idle yet, and items in pools that opted out of automatic
purging. It skips a pool that is still in the quiet period after a usage spike; pass
`respectHysteresis: false` with a reason to include those.

`GlobalPoolRegistry.RunMaintenance()` runs the smaller, gradual pass that the automatic runner would
have run:

- A pool takes part only when its `PurgeIntervalSeconds` (60 by default) has elapsed.
- It then purges at most `MaxPurgesPerOperation` expired items (10 by default). A pool with 100
  expired items keeps 90, and a second call at once removes nothing more. Critical memory pressure
  lifts this limit.
- To let one pass remove every expired item and keep the fresh ones, set `MaxPurgesPerOperation = 0`
  on the pool, or `PoolPurgeSettings.DefaultGlobalMaxPurgesPerOperation = 0` before you create pools.
- It checks the global budget only when the interval has elapsed. Call
  `GlobalPoolRegistry.EnforceBudget()` to apply the budget at once.

While the automatic pass is off, pools with the `Periodic` trigger still purge when code rents from
or returns to them, and lease returns still check the budget. The low-memory, app-background and
scene-unload purges still run. A pool that no code uses keeps its idle items and stops reacting to
`MemoryPressureMonitor` until you run a pass or purge it.

Both calls work on any thread unless the build defines `SINGLE_THREADED`, and purge and disposal
callbacks run on the calling thread. `GlobalPoolRegistry.ResetBudgetSettings()` turns the automatic
pass back on; `PoolPurgeSettings.ResetToDefaults()` does not.

### Disable Globally (One-Liner Opt-Out)

<!-- doc-sample: compiles -->

```csharp
// Disable all intelligent purging
PoolPurgeSettings.DisableGlobally();
```

### Per-Type Configuration

Each pool captures its settings when you construct it. Configure shared pools before their first
use. For example, set a limit on `List<>` before accessing any member of `Buffers<T>` for the
element type. Changing the policy later affects newly constructed pools.

Apply `[PoolPurgePolicy]` to a type for a default policy, or use the configuration methods below
for an explicit override. The package preserves the policy attribute for runtime lookup in stripped
players. Your own pooled type must also remain available to the player.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

public sealed class ExpensiveObject { }

public sealed class CriticalResource { }

// Configure specific type behavior
PoolPurgeSettings.Configure<ExpensiveObject>(options =>
{
    options.IdleTimeoutSeconds = 600f;  // 10 minutes
    options.MinRetainCount = 5;         // Always keep 5
    options.WarmRetainCount = 10;       // Keep 10 when active
});

// Configure all List<T> variants
PoolPurgeSettings.ConfigureGeneric(typeof(List<>), options =>
{
    options.MaxPoolSize = 16;          // Keep up to 16 returned lists per pool
    options.IdleTimeoutSeconds = 120f;  // 2 minutes
    options.BufferMultiplier = 1.5f;    // 50% buffer
});

// Disable purging for specific types
PoolPurgeSettings.Disable<CriticalResource>();
```

---

## Single-owner Pools

`LocalPool<T>` provides a bounded stack of managed objects for a solver, frame owner, or other
caller with exclusive access. Plain `Rent()` and `Return(T)` perform no locking, clock reads,
purge checks, or usage tracking. The default idle limit is 64 objects. Nonpositive limits disable
retention. `Clear()` drops idle references and leaves outstanding rentals usable.

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Utils;

LocalPool<List<int>> pool = new(
    static () => new List<int>(),
    static list => list.Clear(),
    maxRetained: 16
);
List<int> first = pool.Rent();
List<int> second = pool.Rent();
first.Add(42);
pool.Return(second);
pool.Return(first);

using PooledResource<List<int>> lease = pool.Get(out List<int> scoped);
scoped.Add(7);
```

Return every rental exactly once to its original pool. Do not use an item after returning it,
and do not manually return an item managed by a lease. The producer must create an independently
owned object. This pool does not detect foreign or duplicate returns. Use `TrackedObjectPool<T>`
for Unity object lifecycle and checked ownership. A return callback runs even when the idle limit
is full. Callback failures are logged and the affected object is discarded; recursive operations
from callbacks are refused. A missing producer or failed production returns null.

`Get(out T)` uses the existing copy-safe `PooledResource<T>` lease. Its disposal tracking has the
same shared synchronization costs as other leases; use plain rent and return when that overhead
matters. Pool storage itself remains single-owner, including when disposing a lease.

`ThreadLocalArrayPool<T>` owns a separate stack on each calling thread and rents one exact array
length. All elements are cleared on valid returns, including arrays dropped at the idle limit.
The default idle limit is 64 arrays per thread. No dictionary of lengths grows as requests vary:
create one owner for each fixed length, and use `SystemArrayPool<T>` for variable lengths.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

using ThreadLocalArrayPool<int> arrays = new(length: 64, maxRetainedPerThread: 8);
int[] board = arrays.Rent();
board[0] = 42;
arrays.Return(board);
using PooledResource<int[]> lease = arrays.Get(out int[] scratch);
scratch[0] = 7;
```

Plain returns and lease disposal transfer the array to the returning thread. Wrong-length and null
returns are ignored. Nonpositive lengths use `Array.Empty<T>()`; nonpositive retention limits
still clear arrays but keep none. `ClearCurrentThread()` releases only that thread's idle storage.
Dispose the owner after every user has stopped; simultaneous disposal and pool operations are
unsupported. Disposed owners return null from rent and ignore returns. Neither pool disposes its
managed items or destroys Unity objects. The [local measurements](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/local-pools.md)
compare plain returns with both lease paths and describe their scope.

## PoolOptions Configuration

### Bounded pools

Use `Bounded` to trim excess items on return and check for idle items periodically. This example
keeps up to four returned lists with a base idle timeout of 60 seconds. A fifth simultaneous
rental can still succeed.

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Utils;

using WallstopGenericPool<List<int>> pool = new(
    producer: () => new List<int>(),
    onRelease: list => list.Clear(),
    options: PoolOptions<List<int>>.Bounded(4, 60f)
);
using PooledResource<List<int>> lease = pool.Get(out List<int> values);
values.Add(1);
```

Both arguments must be positive and the timeout must be finite. The optional third argument
`onPurge` receives the item and its `PurgeReason`. Use the pool constructor's `onDisposal` to
release resources on every permanent removal, including pool disposal. The preset disables
intelligent purging, sets both retention floors to zero and enables `OnReturn | Periodic`.
The existing [frequency adjustment](#access-frequency-tracking) can halve the base timeout
to 30 seconds. Actual removal still depends on the periodic interval and gradual purge limit.

### Per-pool overrides

Omitted size, retention and idle options inherit the effective policy, including settings from
Project Settings, type policies and built-in defaults. Assign `MaxPoolSize = 0` for no size limit,
`MinRetainCount = 0` to remove the absolute floor, or `IdleTimeoutSeconds = 0` to disable idle
cleanup. An unset `MinRetainCount` reads as zero on the options object. Read the constructed
pool's properties to see the values it uses.

A positive inherited size limit enables return checks alongside periodic maintenance. Assign
`Triggers` explicitly to choose another schedule. A size set directly in `PoolOptions<T>` keeps
the periodic default unless you include `OnReturn`. The absolute minimum takes priority if it
exceeds the size limit. A higher warm target does not override the limit. Prewarming can create
more items than the limit before cleanup runs.

```csharp
using WallstopStudios.UnityHelpers.Utils;

var options = new PoolOptions<MyObject>
{
    // Size limits
    MaxPoolSize = 100,           // Limit on returned items
    MinRetainCount = 0,          // Absolute minimum to keep
    WarmRetainCount = 2,         // Keep 2 when active

    // Timing
    IdleTimeoutSeconds = 300f,   // 5 minutes before eligible
    PurgeIntervalSeconds = 60f,  // Periodic check interval

    // Intelligent purging
    UseIntelligentPurging = true,
    BufferMultiplier = 2.0f,     // 2x peak usage buffer
    RollingWindowSeconds = 300f, // 5 minute window
    HysteresisSeconds = 120f,    // 2 minute spike cooldown
    SpikeThresholdMultiplier = 2.5f, // 2.5x average = spike
    MaxPurgesPerOperation = 10,  // Spread large purges

    // Triggers
    Triggers = PurgeTrigger.OnRent | PurgeTrigger.OnReturn,

    // Callbacks
    OnPurge = (item, reason) => Debug.Log($"Purged: {reason}")
};

var pool = new WallstopGenericPool<MyObject>(
    producer: () => new MyObject(),
    options: options
);
```

### PurgeTrigger Flags

| Trigger    | Description                                  |
| ---------- | -------------------------------------------- |
| `OnRent`   | Check when item is rented (lazy cleanup)     |
| `OnReturn` | Check when item is returned                  |
| `Periodic` | Timer-based checks at `PurgeIntervalSeconds` |
| `Explicit` | Only purge when `Purge()` is called manually |

### PurgeReason Values

| Reason             | Description                                    |
| ------------------ | ---------------------------------------------- |
| `IdleTimeout`      | Item was idle longer than `IdleTimeoutSeconds` |
| `CapacityExceeded` | Pool exceeded `MaxPoolSize`                    |
| `MemoryPressure`   | System memory pressure detected                |
| `AppBackgrounded`  | Application went to background                 |
| `SceneUnloaded`    | Scene was unloaded                             |
| `Explicit`         | Manual `Purge()` call                          |
| `BudgetExceeded`   | Global pool budget exceeded                    |

---

## Global Settings (PoolPurgeSettings)

Configure system-wide defaults:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Enable/disable globally
PoolPurgeSettings.GlobalEnabled = true;

// Configure defaults
PoolPurgeSettings.DefaultGlobalMaxPoolSize = 0;
PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds = 300f;
PoolPurgeSettings.DefaultGlobalMinRetainCount = 0;
PoolPurgeSettings.DefaultGlobalWarmRetainCount = 2;
PoolPurgeSettings.DefaultGlobalBufferMultiplier = 2.0f;
PoolPurgeSettings.DefaultGlobalRollingWindowSeconds = 300f;
PoolPurgeSettings.DefaultGlobalHysteresisSeconds = 120f;
PoolPurgeSettings.DefaultGlobalSpikeThresholdMultiplier = 2.5f;
PoolPurgeSettings.DefaultGlobalMaxPurgesPerOperation = 10;

// Lifecycle hooks
PoolPurgeSettings.PurgeOnLowMemory = true;       // Application.lowMemory
PoolPurgeSettings.PurgeOnAppBackground = true;   // Application.focusChanged
PoolPurgeSettings.PurgeOnSceneUnload = true;     // SceneManager.sceneUnloaded
```

### What Usage Tracking Costs

Every rental records the pool's concurrent-rental count so purging can size the pool from how it is
actually used. Those samples go into a fixed ring of 66 time buckets, 64 of which cover `RollingWindowSeconds`
and two of which are the margin that makes expiry late rather than early. The first rent allocates
the ring, so a pool nobody rents from does not pay for it. After that, recording is O(1), never
allocates, and costs the same 2 KB whether a pool is rented twice or ten million times. To pay at a
load screen instead, construct the pool with a `preWarmCount` above zero, or rent from it once and
return the item.

Peak and average are exact over the samples still inside the window; a sample leaves the window up to
two bucket durations late, never early, so a shorter `RollingWindowSeconds` also buys finer expiry.

### Retention Model

The system uses a two-tier retention model:

- **MinRetainCount**: Absolute floor. Pool never purges below this, even when completely idle.
- **WarmRetainCount** keeps items ready for pools with a rental within `IdleTimeoutSeconds`. Prewarming alone does not activate this floor.

```text
Effective Floor = max(MinRetainCount, isActive ? WarmRetainCount : 0)
```

**Example:**

- `MinRetainCount = 0`, `WarmRetainCount = 2`
- Active pool: keeps at least 2 items warm
- Idle pool (no access for IdleTimeoutSeconds): can purge to 0

---

## Eviction Policies

### Comfortable Size Calculation

The "comfortable size" determines when purging is needed:

```text
ComfortableSize = max(EffectiveMinRetain, RollingHighWaterMark * BufferMultiplier)
```

Items that have been idle longer than `IdleTimeoutSeconds` are purged regardless of comfortable size. The comfortable size primarily influences the target retention during non-idle purges and memory pressure events.

### Hysteresis Protection

After a usage spike, purging is suppressed for `HysteresisSeconds` to prevent purge-allocate cycles:

```mermaid
sequenceDiagram
    participant App as Application
    participant Pool as Pool

    Note over App,Pool: Normal usage period
    App->>Pool: Get items (low volume)
    Pool->>Pool: Track high-water mark

    Note over App,Pool: Usage spike detected
    App->>Pool: Get many items rapidly
    Pool->>Pool: Spike! Start hysteresis

    Note over App,Pool: Hysteresis period (2 min default)
    Pool->>Pool: Purging suppressed

    Note over App,Pool: After hysteresis
    Pool->>Pool: Resume normal purging
```

### Gradual Purging

Large purge operations are spread across multiple calls:

```csharp
// Configure max items purged per operation
options.MaxPurgesPerOperation = 10;

// Pool tracks pending purges
if (pool.HasPendingPurges)
{
    // More items to purge on next trigger
}

// Force immediate full purge (bypasses limit)
pool.ForceFullPurge();
```

---

## Memory Pressure Detection

The system monitors memory pressure and adjusts purging aggressiveness:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Check current pressure level
MemoryPressureLevel level = MemoryPressureMonitor.CurrentPressure;

switch (level)
{
    case MemoryPressureLevel.None:
        // Normal operation
        break;
    case MemoryPressureLevel.Low:
        // Minor pressure, slightly more aggressive
        break;
    case MemoryPressureLevel.Medium:
        // Moderate pressure, reduced buffers
        break;
    case MemoryPressureLevel.High:
        // Significant pressure, aggressive purging
        break;
    case MemoryPressureLevel.Critical:
        // Emergency cleanup, bypass limits
        break;
}
```

### Pressure Detection Sources

| Metric                | Threshold                        |
| --------------------- | -------------------------------- |
| Absolute Memory       | Managed heap exceeds threshold   |
| GC Collection Rate    | Frequent GC collections detected |
| Memory Growth Rate    | Rapid memory increase            |
| Application.lowMemory | Unity's low memory callback      |

---

## Size-Aware Policies

Large objects (allocated on the Large Object Heap) get stricter policies:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Enable size-aware policies
PoolPurgeSettings.SizeAwarePoliciesEnabled = true;

// Configure thresholds
PoolPurgeSettings.LargeObjectThresholdBytes = 85000;  // .NET LOH threshold
PoolPurgeSettings.LargeObjectBufferMultiplier = 1.0f; // No buffer (vs 2.0x)
PoolPurgeSettings.LargeObjectIdleTimeoutMultiplier = 0.5f; // 50% shorter
PoolPurgeSettings.LargeObjectWarmRetainCount = 1;     // Keep 1 (vs 2)
```

### PoolSizeEstimator

Estimate object sizes for policy decisions. Value types use marshalled sizes when available and field-based estimates otherwise; managed layout and backend overhead can differ. These are policy estimates, not allocation measurements:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

public sealed class MyLargeObject { }

// Estimate single item size
long size = PoolSizeEstimator.EstimateItemSizeBytes<MyLargeObject>();

// Estimate array size
long arraySize = PoolSizeEstimator.EstimateArraySizeBytes<byte>(length: 100000);

// Check if on LOH
bool isLargeObject = size >= PoolPurgeSettings.LargeObjectThresholdBytes;
```

---

## Access Frequency Tracking

Pools track how often items are rented. When the measured rate is positive and at most one
rental per minute, idle cleanup uses half the base timeout. This adjustment also applies when
intelligent purging is off. A positive timeout stays positive even if scaling by frequency
or object size would round to zero. Set the large-object timeout multiplier to zero to
disable idle expiry for those objects.

Reading the statistics updates the measured rate. An idle pool with a previous rental can
report low frequency at zero rentals per minute, where the base timeout still applies.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

using WallstopGenericPool<object> pool = new(() => new object());
PoolStatistics stats = pool.GetStatistics();

// Access metrics
float rentalsPerMinute = stats.RentalsPerMinute;
float avgInterRentalTime = stats.AverageInterRentalTimeSeconds;
float lastAccess = stats.LastAccessTime;

// Helper properties
bool isHighFrequency = stats.IsHighFrequency;  // At least 10 rentals/min
bool isLowFrequency = stats.IsLowFrequency;    // At most 1 rental/min after first use
bool isUnused = stats.IsUnused;                // No recent access
```

---

## Application Lifecycle Hooks

The system responds to application lifecycle events:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Configure lifecycle responses
PoolPurgeSettings.PurgeOnLowMemory = true;     // Application.lowMemory
PoolPurgeSettings.PurgeOnAppBackground = true; // Application loses focus
PoolPurgeSettings.PurgeOnSceneUnload = true;   // Scene unloaded
```

When Unity signals low memory, each generic pool keeps `MinRetainCount` idle items if available.
It skips the temporary list when no items can leave or no purge or disposal callbacks are set.
Otherwise, the pool removes the whole batch before it calls your callbacks, newest item first.
Active leases remain valid.

### Mobile Considerations

On mobile platforms:

- **App backgrounded**: Aggressive purge to reduce memory footprint
- **Low memory**: Emergency purge, bypasses gradual limits
- **Scene unload**: Clean up scene-specific pools

---

## Global Pool Registry

Automatic budget checking is immediately eligible after initialization or
`GlobalPoolRegistry.ResetBudgetSettings()`. Later checks use
`BudgetEnforcementIntervalSeconds` to limit scanning work. Disabled enforcement or a
nonpositive global limit does not consume that first check. Eligibility does not
force a purge when retained items already fit the budget.

Track and manage all pools system-wide:

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Configure global budget
GlobalPoolRegistry.GlobalMaxPooledItems = 50000;

// Get global statistics
GlobalPoolStatistics globalStats = GlobalPoolRegistry.GetStatistics();
long totalPooled = globalStats.TotalPooledItems;
float budgetUtilization = globalStats.BudgetUtilization;
int registeredPools = globalStats.LivePoolCount;

// Force budget enforcement
GlobalPoolRegistry.EnforceBudget();

// Try non-blocking budget check
int purged = GlobalPoolRegistry.TryEnforceBudgetIfNeeded();
if (0 < purged)
{
    // Budget was over, items purged
}
```

### LRU Cross-Pool Eviction

When the global budget is exceeded, the registry evicts items from the least recently used pools first. By default, every item type uses the same clock to record its last rent. When two rents overlap, including a rent from a purge callback, the pool keeps the later timestamp even if the older request finishes last.

If you supply a custom `TimeProvider`, use the same time origin and units (seconds) across pools so the registry can compare their access times. The provider can reset between independent rents. If it returns `NaN` or infinity, the pool uses its last accepted finite reading, or zero until the first one. A delayed clock callback that returns an older time after a nested rent cannot replace that rent's timestamp or the fallback for a later invalid reading.

### Comparer-Keyed Pools

`SetBuffers<T>.GetHashSetPool`, `GetSortedSetPool`, `DictionaryBuffer<TKey, TValue>.GetDictionaryPool`
and `GetSortedDictionaryPool` cache one pool per comparer **instance**. Two comparers that compare
equal still have separate pools. Use the same reference to rent, check for or destroy a pool. For a
struct comparer, keep it in an `IComparer<T>` or `IEqualityComparer<T>` variable to reuse the same box.

Each cached entry holds a strong reference to its comparer. A Unity comparer is often a
`MonoBehaviour`, a `ScriptableObject`, or a closure capturing one. The cache evicts the least
recently used comparer once it reaches its limit. Losing a cached pool costs one pool construction the
next time that comparer is used.

```csharp
using WallstopStudios.UnityHelpers.Utils;

// Default 256. Set to 0 or less to remove the bound.
Buffers.ComparerPoolMaxDistinctEntries = 128;
```

Raise it only if your game genuinely uses more than the default number of distinct comparers at once.
Changing it resizes every live closed-generic comparer cache immediately; lowering the value evicts
least-recently-used pools, while 0 or less removes the bound. All four caches use the shared
`Cache<TKey, TValue>` implementation.
`DestroyHashSetPool`, `DestroySortedSetPool`, `DestroyDictionaryPool` and `DestroySortedDictionaryPool`
remain available to drop and dispose one pool explicitly.

Cache eviction intentionally stops tracking a comparer-keyed pool without disposing it. Callers
receive and may retain that pool directly, so the cache cannot know when disposal is safe. Use the
matching `Destroy*Pool` method when the caller owns the pool lifetime and can prove no borrower
still uses it.

`PoolTypeResolver` uses the same shared cache for simplified type-name parsing. Set
`PoolTypeResolver.MaxCachedTypeNames` to tune its live default-512 bound; lowering it evicts
least-recently-used spellings immediately, and 0 or less removes the bound.
Stored constructed generic names also resolve after a component assembly moves if each component
still has one matching full name in loaded assemblies. Missing or ambiguous components do not
resolve. Direct names, built-in aliases, and simplified names such as `List<int>` keep their
existing syntax.

### Pooling IDisposable Objects

Disposing is decided by the drop **path**, never by the type. A lease's `Dispose()` returns the
instance to its pool so it can be handed out again -- it does not call `Dispose()` on the instance.
The pool's `onDisposal` callback is the hook for that: it fires on every path an instance leaves
the pool forever (pool `Dispose`, budget purge, memory-pressure purge, idle-timeout purge, or a
return into an already-disposed pool). Pool an `IDisposable` without passing `onDisposal` and every
one of those paths drops it unreleased:

```csharp
using WallstopStudios.UnityHelpers.Utils;

var pool = new WallstopGenericPool<MyExportHandle>(
    producer: () => MyExportHandle.Create(),
    onRelease: handle => handle.Reset(),
    onDisposal: handle => handle.Dispose()
);
```

Do not type-check `is IDisposable` inside a pool and dispose on clear: eviction and purge paths
also drop objects that are merely cached for reuse -- the comparer-keyed caches above store pools
of pools, and their `WallstopGenericPool` values are themselves `IDisposable` that callers hold
directly. Ownership belongs to whoever dropped the instance from the pool, which is exactly what
`onDisposal` expresses. Global budget enforcement snapshots its work before it invokes callbacks,
so a callback can query or update the global registry without running under the registry lock. A
callback may still re-enter from `onRelease`, so keep it short and non-throwing.

---

## Best Practices

### Configuration Hierarchy

Settings are resolved in priority order:

1. **Per-instance PoolOptions** (highest priority)
2. **Programmatic type configuration** (`PoolPurgeSettings.Configure<T>`)
3. **Generic type pattern** (`PoolPurgeSettings.ConfigureGeneric`)
4. **Attribute-based** (`[PoolPurgePolicy]` on type)
5. **Settings asset configuration**
6. **Built-in type defaults**
7. **Global defaults** (lowest priority)

### Type-Specific Recommendations

<!-- doc-sample: compiles -->

```csharp
// Short-lived temporary collections
PoolPurgeSettings.Configure<List<int>>(o =>
{
    o.IdleTimeoutSeconds = 60f;
    o.WarmRetainCount = 5;
});

// Long-lived expensive objects
PoolPurgeSettings.Configure<AudioSource>(o =>
{
    o.IdleTimeoutSeconds = 600f;
    o.MinRetainCount = 2;
    o.WarmRetainCount = 4;
});

// Large buffers (be aggressive)
PoolPurgeSettings.Configure<byte[]>(o =>
{
    o.IdleTimeoutSeconds = 30f;
    o.BufferMultiplier = 1.0f;
    o.WarmRetainCount = 1;
});
```

## Renting an Array

Source-based builds can include `SystemArrayPool<T>`, `PooledArray<T>`, and their clear-policy
support separately from the coroutine buffer declarations. The types keep the same namespace,
API and disposal behavior in either layout. They need their ordinary helper dependencies; this
is not a complete standalone core source set.

`SystemArrayPool<T>.Get` rents from the process-wide `ArrayPool<T>.Shared`. Two consequences follow,
and they pull in opposite directions.

**A rented array is longer than you asked for.** The shared pool rounds a request up to its bucket
size: a minimum of sixteen, then powers of two. Use `PooledArray<T>.length`, never
`array.Length`, and never hand the raw array to an API that reads all of it.

**A rented array is not zeroed.** Returning one never leaves a managed reference rooted: the
package clears on return whenever `T` is, or contains, a reference, but nothing zeroes blittable
data, and the shared pool hands out arrays that code outside this package returned. So every slot
you read must be one you wrote:

```csharp
// Wrong: `seen` may arrive holding another renter's flags.
using PooledArray<bool> lease = SystemArrayPool<bool>.Get(count, out bool[] seen);
if (!seen[index]) { /* ... */ }

// Right: ask for the clear when the algorithm reads before it writes.
using PooledArray<bool> lease = SystemArrayPool<bool>.Get(count, clearArray: true, out bool[] seen);
if (!seen[index]) { /* ... */ }
```

Counters, visited flags and running sums all need `clearArray: true`. An algorithm that fills the
array before reading it (a sort's scratch buffer, a copy destination) should not pay for it.

For an exactly-sized array whose size comes from a small, known set, use `WallstopArrayPool<T>`,
which is always zeroed on return. Do not use it for a size derived from a collection count: it
creates a permanent bucket per distinct size.

## Keeping a Grow-Only Scratch Array

Use `GrowOnlyBuffers` when one owner keeps scratch storage across frames and the logical size
changes. It keeps the same array for equal or smaller requests. A larger request preserves all
existing elements and initializes the new slots. This storage belongs to the caller and is not pooled.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Utils;

int[] scratch = null;
int count = 8;
bool grew = GrowOnlyBuffers.EnsureCapacity(ref scratch, count);
GrowOnlyBuffers.Clear(scratch, count);
ReadOnlySpan<int> live = GrowOnlyBuffers.AsSpan(scratch, count);
```

Keep the logical count separately. `Clear` and `AsSpan` clamp that count to the existing capacity;
null buffers and nonpositive counts produce no work or an empty span. Neither helper grows storage.
`EnsureCapacity` initializes a null buffer to an empty array for nonpositive requests. Growth
retains data; call `Clear` explicitly when previous contents should be discarded.

Size storage from trusted application bounds. Do not pass unchecked sizes from a save or network
payload. Use exact-size storage when passing arrays to APIs such as `Texture2D.SetPixels32`, which
require the array length to match the texture dimensions.

### Per-depth scratch for recursion

`DepthScratchArray<T>` keeps one grow-only array per recursion depth. `Get(depth, length)` returns a span
over that depth's array and grows it only when the request is longer. One frame per depth is live at
a time, so a depth-first search can stop renting and returning a pooled array at every node.

A zero length returns an empty span. Growth preserves existing contents; a shorter request exposes
the stale prefix, so write every slot before reading it. The arrays belong to the instance and are
not pooled. One instance belongs to one search or thread. Negative depths and depths above `MaximumDepth` return an empty span.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Utils;

int start = 0;
DepthScratchArray<int> scratch = new();
Span<int> path = scratch.Get(depth: 3, length: 8);
path[0] = start;
```

## Borrowing a Buffer for One Operation

`SystemArrayPool<T>.TryWithBuffer` owns the rental while a synchronous callback receives a
`Span<T>` of exactly the requested logical length. It issues no disposable lease. Use this when
the buffer is needed only during that callback; keep `Get` for lifetimes that extend beyond one
operation. Existing `Get` leases retain their copy-safe disposal checks.

Both overloads take `length`, explicit `state`, `callback`, `out Exception error`, and optional
`clearArray`. The action overload accepts `BufferAction<T, TState>`. The result overload accepts
`BufferFunc<T, TState, TResult>` and adds `out TResult result` before `error`. Static callbacks can
use the state parameter without capturing local variables.

<!-- doc-sample: compiles -->

```csharp
using System;
using UnityEngine;
using WallstopStudios.UnityHelpers.Utils;

bool success = SystemArrayPool<int>.TryWithBuffer<int, int>(
    4,
    3,
    static (buffer, multiplier) =>
    {
        int total = 0;
        int count = buffer.Length;
        for (int index = 0; index < count; ++index)
        {
            buffer[index] = multiplier * (index + 1);
            total += buffer[index];
        }
        return total;
    },
    out int sum,
    out Exception error
);

if (success)
{
    Debug.Log(sum); // 30
}
else
{
    Debug.LogException(error);
}
```

A zero length invokes the callback once with an empty span and performs no rent or return.
Negative lengths and null callbacks report failure before renting. Reference-bearing elements,
including structs with reference fields, always have their logical prefix cleared before the
callback. This prevents stale elements from exposing the backing array through a reference stored
inside it. These types also request clearing of the full physical array on return. For types
without references, input clearing is optional; use `clearArray: true` when reading before writing.
Otherwise, initialize each element before reading it.

Rent, callback, and return failures produce `false` with an observable `error`; a failed result
resets to `default`. Callback exceptions remain available through `error`, and simultaneous callback
and cleanup failures are both reported. After a successful rent, `finally` makes one return attempt.
A return failure does not guarantee successful release and is not retried. Changes to caller state
or other callback side effects are not rolled back on failure. Fatal runtime failures remain outside
ordinary error recovery.

The borrowed span cannot be stored on the heap, captured, boxed, returned as `TResult`, or retained
by an async callback. State, objects stored in elements, and owned copies such as `buffer.ToArray()`
may outlive the callback; this API does not grant deep ownership of those objects. The storage
contract assumes ordinary span operations and compliant underlying pool use. Low-level escape tools
such as `Unsafe`, `MemoryMarshal.CreateSpan`, reflection, and native interop are outside that
contract; disabling unsafe blocks alone does not exclude those tools.

Reference clearing and callback invocation still perform runtime work. Removing disposal-lease work
does not establish a timing or allocation improvement for a particular workload.

Choose between a lease and a borrowed callback by the buffer's lifetime. Keep a lease when several
helpers must share the same rental, or when work continues beyond the callback. Use a borrowed
callback when all span access ends before the callback returns. For either form, profile the complete
operation, including input clearing and callback creation, in your target player.

For examples of safe copies, returned results and interface boxing, see
[using pooled resources safely](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/ownership-audit.md).

---

### Performance Tips

1. **Use gradual purging** - Default `MaxPurgesPerOperation = 10` prevents GC spikes
2. **Size buffers appropriately** - 2x buffer is conservative, 1.5x for memory-constrained
3. **Monitor frequency stats** - Use `FrequencyStatistics` to tune per-type settings
4. **Enable size-aware policies** - Large objects need stricter handling
5. **Use lifecycle hooks** - Let the system handle mobile backgrounding

### Debugging

Log purge events:

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Utils;

public sealed class LoggedItem { }

PoolOptions<LoggedItem> options = new PoolOptions<LoggedItem>
{
    OnPurge = (item, reason) =>
    {
        Debug.Log($"[Pool] Purged {nameof(LoggedItem)}: {reason}");
    },
};
```

Show the global totals on screen:

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Utils;

public sealed class PoolStatisticsOverlay : MonoBehaviour
{
    private void OnGUI()
    {
        GlobalPoolStatistics stats = GlobalPoolRegistry.GetStatistics();
        GUILayout.Label($"Pools: {stats.LivePoolCount}");
        GUILayout.Label($"Items: {stats.TotalPooledItems}/{stats.GlobalMaxPooledItems}");
        GUILayout.Label($"Budget: {stats.BudgetUtilization:P0}");
    }
}
```

---

## Related Documentation

- [Data Structures](./data-structures.md) - Cache and other collections
- [Helper Utilities](./helper-utilities.md) - Coroutine wait pools (Buffers)
- [Editor Tools Guide](../editor-tools/editor-tools-guide.md) - Project settings
