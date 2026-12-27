# Random Number Generators

<!-- cspell:ignore PRD Prd -->

**TL;DR:** Use `PRNG.Instance` for faster random generation than `UnityEngine.Random`, with a rich API for vectors, colors, weighted selection, and more.

---

## Overview

Unity Helpers provides 20+ high-performance pseudo-random number generators (PRNGs) through a unified `IRandom` interface. Each generator carries a `[RandomGeneratorMetadata]` quality rating spanning fast-but-weak toys through generators that clear BigCrush. Check the rating before choosing; the table below summarizes.

### Key Features

- **Faster** than `UnityEngine.Random` (see [benchmarks](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md))
- **Thread-safe** access via `PRNG.Instance` (thread-local)
- **Rich API**: vectors, colors, Gaussian distributions, weighted selection, subset sampling
- **Feel-good randomness**: exact-average PRD, pity timers, and weighted shuffle bags
- **Seedable**: reproducible results for replays and testing
- **IL2CPP compatible**: no reflection, AOT-safe

---

## Quick Start (60 Seconds)

```csharp
using WallstopStudios.UnityHelpers.Core.Random;

// Use the thread-local default (fastest)
IRandom random = PRNG.Instance;

// Basic generation
int number = random.Next(0, 100);           // [0, 100)
float value = random.NextFloat();            // [0.0, 1.0)
bool coinFlip = random.NextBool();
uint bits = random.NextUint();

// Unity vectors
Vector2 point2D = random.NextVector2(-10f, 10f);

// Colors
Color randomColor = random.NextColor();

// Weighted selection
string[] items = { "Common", "Rare", "Epic" };
float[] weights = { 70f, 25f, 5f };
string selected = random.NextWeighted(items.Zip(weights, (x, y) => (x, y)));

// Gaussian distribution
float normalValue = random.NextGaussian(mean: 0f, stdDev: 1f);
```

---

## Choosing a Generator

| Use Case                    | Recommended Generator | Why                                                    |
| --------------------------- | --------------------- | ------------------------------------------------------ |
| **General gameplay**        | `PRNG.Instance`       | Thread-local default, excellent quality                |
| **Procedural generation**   | `PcgRandom`           | Reproducible, excellent statistical properties         |
| **PCG in jobs**             | `NativePcgRandom`     | A value type that can resume a managed PCG stream      |
| **Indexed replay**          | `Philox4x32`          | Fetch one word without advancing through earlier draws |
| **High-throughput effects** | `SplitMix64`          | Fastest with good quality                              |
| **Cryptographic seeding**   | N/A                   | Use `System.Security.Cryptography` instead             |
| **Legacy compatibility**    | `UnityRandom`         | Matches `UnityEngine.Random` behavior                  |

### Replaying indexed draws

Use `Philox4x32.Draw(key, stream, index)` when, for example, each terrain tile needs the same
random word regardless of which worker builds it first. Choose a world seed as the key, a stable
tile ID as the stream and an index for each decision. Repeating an address always repeats the word.
Static draws share no mutable state. Give each consumer its own adapter for sequential `IRandom` calls.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Random;

public static class IndexedReplayExample
{
    public static bool TileRollMatches(ulong worldSeed, ulong tileId)
    {
        const ulong rockCountIndex = 37;
        uint direct = Philox4x32.Draw(worldSeed, tileId, rockCountIndex);
        IRandom sequential = new Philox4x32(worldSeed, tileId, rockCountIndex);
        return direct == sequential.NextUint();
    }
}
```

Philox4x32-10 transforms a 128-bit counter in ten rounds. `DrawBlock(key, stream, blockIndex)`
accepts a full 64-bit block index in the low half and a 64-bit stream ID in the high half. It
returns four 32-bit words in Random123 order. `Draw` selects block `index / 4` and word `index % 4`.
Each lookup costs one block. The adapter caches the other words for sequential calls.
`PRNG.Instance` remains the default for ordinary sequential draws.

The adapter's 64-bit `NextWordIndex` wraps to zero within the same stream after `ulong.MaxValue`.
`NextUlong()` consumes two words, first word in the upper half. A GUID seed supplies the key and
stream from the two little-endian halves of `Guid.ToByteArray()`. Zero is valid in every field.

The key, stream and next word index use 24 bytes of logical state. A snapshot keeps the word index
and stream in `State1` and `State2`, with the key in an eight-byte little-endian payload. Restoring
recomputes any partially consumed 16-byte block.
Save `InternalState` to preserve pending bits, bytes and Gaussian samples as well. Older package
versions cannot read the new protobuf subtype (121).

#### Replay the same words in Rust

The [Rust crate](https://github.com/Ambiguous-Interactive/unity-helpers/tree/main/Generator~/philox4x32)
has no dependencies and lives outside the Unity package. For a checkout beside your Rust project,
add this path to your Cargo manifest.

```toml
[dependencies]
unity-helpers-philox = { path = "../unity-helpers/Generator~/philox4x32" }
```

Use the same key, stream and next word index on both sides. A 64-bit draw advances the index by two.

```rust
use unity_helpers_philox::Philox4x32;

fn main() {
    let mut replay = Philox4x32::new(42, 7, 123);
    assert_eq!(replay.next_u32(), Philox4x32::draw(42, 7, 123));
    let pair = replay.next_u64();
    let block = Philox4x32::draw_block(42, 7, 31);
    assert_eq!(pair, (u64::from(block[0]) << 32) | u64::from(block[1]));
    assert_eq!(replay.next_word_index(), 126);
}
```

For a GUID seed, pass the 16 bytes from `Guid.ToByteArray()` to `Philox4x32::from_guid_bytes`.
The first three GUID fields use a different byte order in the printed string.
Replay covers raw `NextUint()` and `NextUlong()` draws. Keep the full C# snapshot if you also need
cached bits, bytes or Gaussian samples.

### Saving and restoring a generator

Managed generators expose `InternalState` as a `RandomState` snapshot and accept a snapshot in
their constructors. Save the snapshot with the package's JSON or protobuf serializer. Restore it
with the same generator type. For IL2CPP players, use WallstopProto or the
[Normal, Pretty or Fast JSON preset](../serialization/serialization.md#read-only-data-in-fast-mode).

Fast JSON saves from 3.8.0 can contain only the `SerializedState` of a `DotNetRandom`.
On a runtime that supports this snapshot, loading it resumes the raw `NextUint()` sequence.
The old file omitted the seed, draw count, partial bit and byte buffers and cached Gaussian
sample, so those start at their defaults. A save that includes `InternalState` always uses
that state, even if `SerializedState` appears first. Without a usable snapshot,
`DotNetRandom` refuses to replay more than 1,000,000 draws from the seed.

Generators that implement value comparison use their full replay state. Two copies can have the same
next raw word and different next coin flips if one has consumed more cached bits. Sets and dictionaries
keep those copies distinct. Sorted collections compare generator types before their replay state.
`PcgRandom` compares the stream increment first, then the state and cached draws. If you use a
generator as a key, store a copy and leave it unchanged while it is in the collection.

On managed runtimes with reflection, .NET's `DataContractSerializer` can also save a concrete
generator or a `RandomState` snapshot. Use the same type when reading the XML. The data contract
includes the current position, partly consumed bits and bytes, and the exact bits of any cached
Gaussian sample. Saving or loading a `UnityRandom` requires a readable engine position. If the
Unity version uses an unsupported state layout, the XML operation fails. On runtimes without
access to the underlying `System.Random` state, `DotNetRandom` can replay up to 1,000,000 draws
from its seed. An XML save beyond that limit fails when no state snapshot is available.
`DataContractSerializer` also saves the position and buffered bits of a `NativePcgRandom` struct.

Versions through 3.8.0 wrote empty XML elements. Reading one now throws `SerializationException`.
The missing position cannot be recovered from that XML. Restore another save or replay the original
draws from the seed. Older readers ignore the new XML fields and can silently reset the sequence.
Use the package's JSON or protobuf snapshots if older versions must read your saves.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Random;

public static class RandomReplayExample
{
    public static bool RestoredDrawMatches()
    {
        PcgRandom original = new(1234);
        original.NextUint();
        RandomState saved = original.InternalState;
        PcgRandom restored = new(saved);
        return original.NextUint() == restored.NextUint();
    }
}
```

`FlurryBurstRandom`, `PhotonSpinRandom` and `StormDropRandom` copy their logical payload directly
into an independent saved array. The payload layout, cached Gaussian samples and partly consumed
bool and byte reservoirs are compatible with payloads saved by earlier versions.

For managed generators, `Copy()`, snapshot construction, and protobuf restoration retain
pending Gaussian samples and partly consumed bool and byte reservoirs. Mixed draws continue with
the same values and state, whether those caches are empty or primed. In 3.5.1 and earlier,
`WyRandom.Copy()` dropped these caches, so a copy made after a mixed draw changed the continuation.

When deriving from `AbstractRandom`, call `base(source)` in your copy constructor to retain
pending draws and get a separate GUID buffer. Copy your own generator state as well, including
the contents of any mutable arrays. Each copy should be able to advance independently.

`UnityRandom` resumes too, and it is worth knowing how. Its position belongs to
`UnityEngine.Random`'s engine globals rather than to the object, so the snapshot carries that position
and restoring one **writes `UnityEngine.Random.state` back**. Anything else drawing from
`UnityEngine.Random` is moved with it, which is the same global that `new UnityRandom(seed)` already
resets through `InitState`. A snapshot written before 3.6 carries no position; restoring one of those
leaves the engine exactly where it is, and so does a payload that is not an engine position at all;
assigning one would leave `UnityEngine.Random` stuck returning a single value for the rest of the run.
A snapshot from 3.6 or later stores the engine position as a serialized `UnityEngine.Random.State`, so it resumes
the same stream when loaded on the same Unity version.

`UnityRandom` snapshots and `Copy()` retain cached Gaussian samples, including zero, alongside the
bit and byte reservoirs. Saving a `RandomState` through JSON or protobuf preserves those reservoirs
as well. Copies share the engine's global stream; they do not become independent generators.
The snapshot's second state word distinguishes seeded and unseeded snapshots, and the Gaussian
field holds the actual cached sample. Snapshots written by 3.5.1 or earlier used that field as a
seed marker: loading one preserves the seed metadata and available engine position, but clears
the marker instead of returning a fabricated Gaussian zero. A cached Gaussian that such a snapshot
discarded cannot be recovered.

### Sharing a PCG stream with a job

Give `NativePcgRandom` the same `long` seed as `PcgRandom` to start the same stream without allocating
a generator object. With the same call order, `NextUint()`, `NextUlong()`, `NextFloat()`,
`NextDouble()` and `NextBool()` return identical values. Existing `int` and `Guid` seeds keep their streams.

To switch generators midstream, use `InternalState`. The snapshot keeps the position, increment
and unused coin flips. For example, the second flip below uses a bit saved by the first flip.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Random;

public static class PcgReplayExample
{
    public static bool SecondFlipMatches()
    {
        const long seed = 0x1234_5678_9ABC_DEF0L;
        PcgRandom managed = new(seed);
        managed.NextBool();
        NativePcgRandom copy = new(random: managed.InternalState);

        NativePcgRandom native = new(seed: seed);
        native.NextBool();
        RandomState saved = native.InternalState;
        PcgRandom restored = new(saved);
        return copy.NextBool() == restored.NextBool();
    }
}
```

`NativePcgRandom` discards pending bytes and Gaussian samples. Keep the original managed snapshot
if you need to replay those draws. Save the snapshot for JSON or protobuf storage.
Read and restore snapshots in managed code because `RandomState` can contain a managed array.
Pass the `NativePcgRandom` struct to the job. Each copy advances independently.

---

## Available Generators

The generators in this table implement the `IRandom` interface. `NativePcgRandom` has a smaller API.

| Generator                     | Speed     | Quality      | Period                                                                                      | Best For                                                                                   |
| ----------------------------- | --------- | ------------ | ------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------ |
| `LinearCongruentialGenerator` | Fastest   | Poor         | 2^32; bit k only 2^(k+1)                                                                    | Non-critical effects only                                                                  |
| `WaveSplatRandom`             | Very Fast | Experimental | 2^64 (author's claim, unverified)                                                           | Throwaway effects; no formal test results published                                        |
| `SplitMix64`                  | Fast      | Very Good    | 2^64 (published)                                                                            | High-throughput generation                                                                 |
| `BlastCircuitRandom`          | Fast      | Good         | unpublished; 251/256 state bits live (measured)                                             | Bulk effects, chaotic mixing                                                               |
| `PcgRandom`                   | Fast      | Excellent    | 2^64 (published)                                                                            | General purpose, seeded generation                                                         |
| `FlurryBurstRandom`           | Fast      | Excellent    | unpublished; 192/192 state bits live (measured)                                             | All-around alternative to PCG                                                              |
| `IllusionFlow`                | Moderate  | Excellent    | unpublished; 108/160 state bits live (measured)                                             | Balanced speed and quality                                                                 |
| `XoroShiroRandom`             | Fast      | Good         | 2^128-1 (published)                                                                         | Bulk placement, shuffles, procedural noise                                                 |
| `RomuDuo`                     | Fast      | Good         | no guaranteed period (Romu is non-linear); 128/128 state bits live (measured)               | Alternative to PCG                                                                         |
| `Sfc64Random`                 | Moderate  | Very Good    | unpublished; counter forbids a repeat before 2^64 draws; 204/256 state bits live (measured) | Published-pedigree general purpose; one advance per 64 bits                                |
| `Philox4x32`                  | Varies    | Excellent    | 2^64 words per stream (64-bit word index)                                                   | Out-of-order draws and parallel generation by stable addresses                             |
| `Xoshiro128StarStar`          | Moderate  | Excellent    | 2^128-1 (published)                                                                         | `NextBool`/low-bit masks; WebGL and other 32-bit targets                                   |
| `Xoshiro256StarStar`          | Moderate  | Excellent    | 2^256-1 (published)                                                                         | `NextDouble`/`NextUlong`-heavy work (one advance per 64 bits); the `PRNG.Instance` default |
| `StormDropRandom`             | Moderate  | Excellent    | unpublished; 28,407 state bits live (measured)                                              | Long streams from a large 1024-word state                                                  |
| `XorShiftRandom`              | Fast      | Fair         | 2^32-1 (published)                                                                          | Legacy compatibility                                                                       |
| `WyRandom`                    | Slow      | Very Good    | 2^64 (published)                                                                            | Hash-based scenarios                                                                       |
| `SquirrelRandom`              | Slow      | Fair         | 2^32 (32-bit position counter)                                                              | Noise-based generation                                                                     |
| `PhotonSpinRandom`            | Slow      | Excellent    | unpublished; 734 state bits live (measured)                                                 | Maximum quality needed                                                                     |
| `UnityRandom`                 | Very Slow | Fair         | 2^128-1 (Unity documents Xorshift 128)                                                      | Match Unity behavior                                                                       |
| `SystemRandom`                | Very Slow | Poor         | unpublished; 1,717 state bits live (measured)                                               | .NET compatibility                                                                         |
| `DotNetRandom`                | Very Slow | Poor         | runtime-dependent (System.Random); not fixed                                                | Bridging `System.Random` code to `IRandom`                                                 |
| `WDoomRandom`                 | Very Slow | Poor         | 1024 draws (measured: 10 state bits live)                                                   | Retro feel, deterministic replays                                                          |

Use `PRNG.Instance` for ordinary sequential draws. Choose `Philox4x32` when you need to replay
a decision by its address. Fetch a whole block with `DrawBlock` when you need all four words.
See the [performance evidence](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md#philox4x32-indexed-replay)
for the sequential, indexed and block access measurements.

`WyRandom` preserves the raw 64-bit draws of cocowalla's wyhash v1 .NET port for the same `ulong`
seed. Wang Yi's wyhash 4.3 `wyrand` uses different constants and returns different values. Keep the package
version pinned when replaying saved `WyRandom` state.

### Reading the Period column

A period of 2^128 cannot be observed, so every value in that column is a claim and the column says
whose. `(published)` quotes the algorithm's specification. `(author's claim, unverified)` is a
number the upstream author states that nothing here has checked. And where nothing is published at
all, the value reports a measurement instead: `state bits live (measured)` is the count of
state bits observed to change over 3,000 `NextUint()` draws, out of the generator's declared state
width.

Read a live-state count as a **lower bound on state width, not a period**. Bits that did not move
in 3,000 draws may still be live, and a wide state does not by itself guarantee a long cycle. It is
there because it is the strongest honest statement available for a generator whose author published
no period. Four `Excellent` ratings in this roster come from repositories that are offline, so a
quoted period with no source is exactly the failure this column is meant to avoid.

Each generator declares its own value through `[RandomGeneratorMetadata(period: "...")]`, readable
at run time as `RandomGeneratorMetadataRegistry.Snapshot(type).Period`. The package
validates this table against those annotations and requires every generator to declare metadata.

Both `**` generators are rated `Excellent`: the scrambler leaves no weak output bit, so unlike the
`+` scramblers they are safe for `NextBool` and low-bit masks.

### One state advance per 64-bit draw

The shared base class builds a 64-bit value out of two 32-bit draws, so `NextUlong()`, and
therefore `NextLong()`, `NextDouble()` and `NextUlong(max)`, costs **two** state advances by default.
`BlastCircuitRandom`, `RomuDuo`, `Sfc64Random`, `SplitMix64`, `WyRandom` and `Xoshiro256StarStar`
each compute a whole 64-bit word internally, so they answer a 64-bit draw with one advance and
return that word directly, which halves the state work per 64-bit draw.

`XoroShiroRandom` deliberately does not: xoroshiro128+ is a `+` scrambler with no strong 64-bit word
to hand back, so it keeps composing a 64-bit draw out of two strong halves.

Every sealed generator also overrides `NextUlong()` and `NextDouble()`, so a caller that holds the
generator as `IRandom` lands in the concrete type and the draws can be inlined instead of crossing
the base class's virtual calls. These overrides do not change the returned stream: generators
that compose a 64-bit draw use the base formula, and the one-advance generators return their native
64-bit word.

A generator that answers 64-bit draws in one advance produces a **different sequence** for the same
seed than 3.5.1 did. See [Seeded streams that moved](#seeded-streams-that-moved).

For detailed benchmarks, see [Random Performance](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md).

---

## Creating Seeded Generators

For reproducible sequences (replays, procedural generation, testing):

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Random;

// Create with specific seed
PcgRandom seeded = new PcgRandom(seed: 12345);

// Generate reproducible sequence
for (int i = 0; i < 10; i++)
{
    Debug.Log(seeded.Next(0, 100)); // Same values every run
}

// Different seed = different sequence
PcgRandom different = new PcgRandom(seed: 67890);
```

### Keyed seed derivation

Use `RandomSeeds.Derive` when each gameplay decision or parallel job needs its own reproducible
stream. Changing one decision then leaves unrelated streams unchanged, and scheduling jobs in a
different order does not move their results.

<!-- doc-sample: compiles -->

```csharp
using WallstopStudios.UnityHelpers.Core.Random;

const ulong worldSeed = 12345UL;
ulong roomIndex = 7UL;
ulong attemptIndex = 2UL;
ulong roomSeed = RandomSeeds.Derive(worldSeed, roomIndex, attemptIndex);
IRandom roomRandom = new SplitMix64(roomSeed);

ulong lootSeed = RandomSeeds.Derive(worldSeed, "loot");
```

Numeric keys are folded in order, so `(room, attempt)` differs from `(attempt, room)`. Domain text
is hashed as UTF-8 and remains stable across processes; a null domain is the empty domain.
`RandomSeeds.Mix64` exposes the SplitMix64 finalizer for callers that already have their own
key-composition scheme; the finalizer is a bijection over 64-bit values. These helpers are
deterministic mixers, not cryptographic hashes.

### Seeded streams that moved

Reproducibility is a promise about a _given version_. Several changes in 3.6.0 alter what some
generators return for a given seed, so a replay, a saved procedural world or a golden test recorded
under 3.5.1 or earlier does not reproduce on 3.6.0 or later:

| generator                                                 | what moved                                                                                                          | why                                                                                                                                                                                                                                                                                         |
| --------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `XoroShiroRandom`                                         | **every** draw                                                                                                      | It returns the strong high half of its word; 3.5.1 and earlier returned the linear low half.                                                                                                                                                                                                |
| `BlastCircuitRandom`, `RomuDuo`, `SplitMix64`, `WyRandom` | `NextUlong`, `NextLong`, `NextDouble`, `NextUlong(max)`                                                             | One state advance per 64-bit draw instead of two. `NextUint`, `NextBool` and `NextFloat` are **unchanged** in a sequence with no 64-bit draws; after a 64-bit draw, later values shift.                                                                                                     |
| `NativePcgRandom`                                         | **every** draw method; only raw `NextUint` from an odd-increment `Guid` seed, drawn in the same order, is unchanged | Integer-seed construction draws differently, the state step forces an odd increment (3.5.1 and earlier built a shortened-period stream from an even one), `NextFloat` uses an exact `2^-24` scale, and `NextBool`, `NextUlong`, `NextLong`, `NextUint(max)` and `Next(max)` were rewritten. |
| `Xoshiro256StarStar`                                      | nothing                                                                                                             | Added in 3.6.0, so no earlier stream exists.                                                                                                                                                                                                                                                |

For `IRandom` generators that existed in 3.5.1, `NextLong()` also returns different values for a given seed,
and so does `Next()` on every generator except `SystemRandom`, which keeps its own `Next()`.
3.6.0 keeps both inside `[0, max)`. In 3.7.0 and later, the shared `Next()` and `NextLong()`
return 0 in the rare case that their rejection limit is exhausted. Outside the table, raw `NextUint` and `NextUlong`
streams and saved generator state are unchanged. If you need the old stream, pin the package version that
produced it; a save format that must survive a generator change should record the drawn values, or
the generator's `InternalState`, rather than a seed.

---

## API Reference

### Basic Generation

<!-- doc-sample: compiles -->

```csharp
IRandom random = PRNG.Instance;

// Integers
int value = random.Next();                    // [0, int.MaxValue)
int bounded = random.Next(100);               // [0, 100)
int ranged = random.Next(10, 50);             // [10, 50)

// Unsigned integers
uint bits = random.NextUint();
uint boundedUint = random.NextUint(1000u);

// Floating point
float f = random.NextFloat();                 // [0.0, 1.0)
float rangedF = random.NextFloat(-1f, 1f);    // [-1.0, 1.0)
double d = random.NextDouble();               // [0.0, 1.0)

// Boolean
bool b = random.NextBool();                   // 50% true/false
bool weighted = random.NextBool(0.75f);       // 75% true
```

Finite `NextFloat` and `NextDouble` ranges exclude the upper bound. When scaling, adding the
lower bound or converting to `float` would round onto that endpoint, the ordinary methods
return the representable value immediately below it. For adjacent bounds this leaves only the
lower bound. Earlier versions could return the excluded endpoint. The correction consumes no
extra draws and preserves every in-range answer. Replays that depend on a previously rounded
endpoint should record the package version. For an explicit failure on rounding, use
`TryNextDouble`.

Infinite float and double bounds select finite representable bit patterns, rather than a uniform
real-number distribution over an unbounded interval. `NextFloat(float.PositiveInfinity)` and
`NextDouble(double.PositiveInfinity)` use that same rule as their two-bound overloads. The interval
from negative infinity to the most negative finite value has only negative infinity below its
exclusive maximum: the legacy overload returns that value without consuming entropy, while
`TryNextDouble` returns `false` with a default output because no finite candidate exists.
An infinite range ending at either sign of zero excludes both zero encodings; its largest allowed
value is the smallest negative subnormal (`-float.Epsilon` or `-double.Epsilon`).

Infinite-bound handling does not alter finite-bound draws. Calls with infinite bounds can
consume different draws and produce different values on 3.6.0 and later than on 3.5.1 or earlier;
replay files using those calls should record their package version.

### Subset sampling

`random.NextSubset(items, count)` draws without replacement. A zero count returns an empty
sequence without enumerating `items`, so it also works with a lazy or unbounded source. A positive
count requires a finite source; the method materializes sources that are not read-only lists before
sampling them. Queues, stacks, hash sets, and linked lists take one direct snapshot. Other sources grow from the items
they deliver, so a collection's reported size cannot force a large allocation. Null sources and
negative counts raise argument exceptions.

### Exact sampling and stalled sources

`AbstractRandom.TryNextUint`, `TryNextUlong`, `TryNextDouble` and `TryNextGaussian` return
`false` and write `default` for invalid inputs, exhausted rejection sampling, or a floating-point
result that cannot satisfy the requested contract. Always check the boolean before using the output.
Infinite-range double sampling stops as soon as its bounded integer sampler fails. Finite-range
`TryNextDouble` rejects a result rounded to its exclusive maximum; `TryNextGaussian` rejects an
overflow to infinity. Neither reports a substitute as success. These methods are on
`AbstractRandom`; `IRandom` does not declare them.

```csharp
AbstractRandom random = new PcgRandom(1234);
if (random.TryNextDouble(1.0, double.PositiveInfinity, out double sample))
{
    UnityEngine.Debug.Log(sample);
}
```

Ordinary sampling methods complete without throwing when a valid request exhausts rejection.
Their emergency results are deliberately biased: signed integers return zero; bounded unsigned
integers use the last multiply-high result; infinite-range doubles return the lowest finite value
in range; and Gaussian sampling returns the requested mean without caching a partner. Full-range
doubles clear the high exponent bit of the last non-finite draw. Infinite-range floats retain the
bounded integer fallback. These results preserve the requested range, but cannot restore entropy
to a stuck source. Use `Try...` when a substituted value is unacceptable. Invalid bounds throw
argument exceptions, and successful draws use the normal sampling formulas.

A bounded integer request permits an initial draw followed by 65,536 retries for 32 bits or
1,048,576 retries for 64 bits. Signed integer sampling uses the same draw limits when rejecting its
exclusive maximum. Gaussian sampling accepts up to 1,048,576 candidate pairs; an unsuccessful
request consumes one final pair to detect exhaustion. Neither surface draws extra entropy or
caches a partner after exhaustion. Failed requests consume entropy and cannot be rolled back.

Exhaustion handling does not alter raw `NextUint()` and `NextUlong()` streams, power-of-two
reductions, saved state formats, or accepted draws and their order. A failed request can consume
fewer draws on 3.6.0 and later than on 3.5.1 or earlier, so later results after that failure can
differ. Keep the package
version and sampling call order with deterministic replays. These generators are not cryptographic
random sources.

Choose the failure policy at the call site:

| Your requirement                           | Use                                                  | Handle failure by                                                 |
| ------------------------------------------ | ---------------------------------------------------- | ----------------------------------------------------------------- |
| An exact sample, with no substituted value | The corresponding `AbstractRandom.TryNext...` method | Checking `false` and selecting an explicit application policy.    |
| Existing `IRandom` integration             | Ordinary sampling methods                            | Accepting the documented biased fallback if a source stalls.      |
| Reproducible gameplay or saved simulations | A seeded generator and saved continuation state      | Keeping the generator, package version and draw order consistent. |

A failed `Try` call has consumed entropy. Retrying it is not a rollback, and immediately retrying
a stuck custom source can block your game loop. Validate inputs first, then report the failure or
use a fallback your game explicitly permits. Do not treat the default output as a successful draw.

Statistical quality, exact bounded sampling and replay compatibility are separate properties.
A fast generator or a passing quality test does not establish the other two. See
[random performance](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md) for the scope of the published measurements.

### Ranges a Designer Authored

`Next(min, max)` and `NextFloat(min, max)` throw when `max <= min`, which is the right contract for a
computed range. It is the wrong one for two `[SerializeField]` floats: collapsing both ends onto the
same value is the obvious way to ask for _no_ spread, so an inspector's most natural "turn this off"
gesture is exactly the input those overloads reject. And these draws usually sit inside a coroutine
or a periodic tick, where an exception ends the loop **permanently**; the system it drove just stops
existing, with one line in the console.

```csharp
[SerializeField] private float _minSpawnDelay = 3f;
[SerializeField] private float _maxSpawnDelay = 3f;   // authored equal: no spread

// Throws, and the coroutine never runs again.
yield return new WaitForSeconds(random.NextFloat(_minSpawnDelay, _maxSpawnDelay));

// Answers 3f, and the spawner keeps spawning.
yield return new WaitForSeconds(random.NextFloatInRange(_minSpawnDelay, _maxSpawnDelay));
```

Every ranged draw has one, and they all answer the low bound:

| Strict (throws on an empty range) | Non-throwing sibling           |
| --------------------------------- | ------------------------------ |
| `Next(min, max)`                  | `NextIntInRange(low, high)`    |
| `NextUint(min, max)`              | `NextUintInRange(low, high)`   |
| `NextShort(min, max)`             | `NextShortInRange(low, high)`  |
| `NextByte(min, max)`              | `NextByteInRange(low, high)`   |
| `NextLong(min, max)`              | `NextLongInRange(low, high)`   |
| `NextUlong(min, max)`             | `NextUlongInRange(low, high)`  |
| `NextFloat(min, max)`             | `NextFloatInRange(low, high)`  |
| `NextDouble(min, max)`            | `NextDoubleInRange(low, high)` |

`NextIntSkewed(min, max, target, iterations)` draws an integer toward a preferred value. It
averages the requested number of uniform draws with two copies of `target`, truncates the mean, and
clamps the result to `[min, max]`. The default is three uniform draws. Zero iterations returns the
clamped target without drawing. The public `MaxSkewedIterations` limit is 1,024 draws. A null
generator, empty, inverted or float-indistinguishable bounds, an iteration count outside the
supported range, or a `NaN` target returns `min` without drawing.

```csharp
int moves = random.NextIntSkewed(minMoves, maxMoves, targetMoves);
```

The float and double siblings also answer the low bound when either bound is `NaN`. The strict
`NextFloat` and `NextDouble` overloads reject `NaN` bounds with `ArgumentException` before drawing.
Infinite two-bound ranges remain supported; exhausted rejection sampling returns the documented biased fallback.

#### Repeated weighted draws and continuous distributions

Build a `WeightedIndexTable` once when a distribution stays fixed. `TryCreate` copies a
`ReadOnlySpan<float>` or `ReadOnlySpan<double>` and rejects empty inputs, nonfinite weights, and inputs without a positive
weight. Finite negative weights and zero disable their slots. The table owns its data, so changing
the source later is safe. Construction allocates and the float overload uses pooled conversion storage; subsequent draws allocate no managed storage.

`Next(random)` consumes one `NextDouble()` draw. It scans tables of up to 16 slots and uses binary
search for larger tables. Weights are scaled before summation so even several `double.MaxValue`
weights remain usable. A positive weight too small to affect the cumulative sum can have no
representable interval. Use `NextByRace(random)` when that distinction matters: it compares
logarithmic clocks and consumes one double per original slot, including disabled slots. Equal
clocks choose the first positive slot. Both methods return `-1` for a null generator or a sample
outside `[0, 1)`; race sampling stops on the first invalid sample.

`NextBoolSparing(p)` consumes no draw for `p <= 0` or `p >= 1`. It returns false for NaN or a null
generator. Values inside `(0, 1)` consume one double draw. These stream rules differ from
`NextBool(float)`; changing between the APIs changes later seeded results.

`NextExponential(rate)` uses `-log(1-u)/rate` for a single double `u` in `[0, 1)`.
A nonpositive or nonfinite rate returns NaN without drawing. A zero sample produces zero; tiny
rates can produce infinity. `NextGumbel()` uses `-log(-log(u))`, replacing a zero sample with
`2^-53` to keep the result finite. Both return NaN for a null generator or an invalid sample.
The formulas and draw counts are fixed, and the logarithm is evaluated deterministically, so identical seeds produce identical bits on every platform.

#### Weighted span selection

Weighted selection rejects `NaN` and infinite weights before drawing. Array and tuple overloads also
reject negative weights and totals that overflow `float`; the `IReadOnlyList<float>` overload
continues treating finite negative weights as zero and sums in `double`. `NextBool(probability)`
requires a probability in `[0, 1]`, including rejection of `NaN`.

For large or highly skewed tables, `TryNextWeightedIndex(ReadOnlySpan<double>, out int)` normalizes
before summing so finite weights near `double.MaxValue` remain usable. The `ByRace` index overloads
consume one random draw per slot and give each slot an independent exponential clock. Changing one
weight therefore leaves every other slot's clock stable, which is useful for seeded procedural
content. The subset overload returns the earliest clocks without replacement:

```csharp
ReadOnlySpan<double> weights = stackalloc double[] { 1d, 3d, 8d };
Span<int> selected = stackalloc int[2];
Span<double> scratch = stackalloc double[2];
if (random.TryNextWeightedSubsetByRace(weights, selected, scratch))
{
    // selected contains two unique indices, ordered by their clocks.
}
```

All `Try` weighted methods reject a null generator and any non-finite weight before drawing. A
selection requiring a winner also rejects empty or wholly non-positive input; a zero-winner subset
succeeds without inspecting weights or drawing. Non-positive slots still consume a race draw after
validation so adding weight to an existing slot does not shift the other slots' seeded clocks. The
weights and destination spans must not overlap for either subset overload, including differently
typed views over shared bytes. The explicit scratch overload is allocation-free and additionally
requires its scratch span not to overlap either input. The convenience subset overload uses bounded
stack scratch for up to 1,024 winners and a pooled buffer above that.

Exact clock ties resolve to the lower index. The race uses a deterministic logarithm, so identical
seeds and weights resolve identical indices across Mono, IL2CPP, and WebGL.

`NextNoiseMap` requires positive finite scale, persistence, lacunarity and octave offset range,
and a finite base offset. Sphere surface sampling returns its center for nonfinite radius,
matching the volume sampling helpers.

**They answer the low bound, not zero.** These are a _range_, not a scatter: an author who writes
`3 .. 3` means three seconds. A symmetric `[-s, s]` whose collapse genuinely is zero is a different
shape and keeps its own guard. A `null` generator answers the low bound too, so a field that has not
been wired up yet degrades to the authored minimum rather than throwing.

Use the throwing overloads for a range your code computed; use these for one a human typed.

### Vector Generation

```csharp
// 2D vectors
Vector2 v2 = random.NextVector2();                      // Each component [0, 1)
Vector2 ranged2 = random.NextVector2(-10f, 10f);        // Each component [-10, 10)

// 3D vectors
Vector3 v3 = random.NextVector3();
Vector3 ranged3 = random.NextVector3(-5f, 5f);
```

### Color Generation

```csharp
// Random colors
Color c = random.NextColor();                           // Random RGBA
```

### Distributions

```csharp
// Gaussian (normal) distribution
float gaussian = random.NextGaussian(mean: 0f, stdDev: 1f);

// Weighted selection
string[] items = { "Common", "Rare", "Epic", "Legendary" };
float[] weights = { 60f, 25f, 12f, 3f };
string drop = random.NextWeighted(items.Zip(weights, (x, y) => (x, y)));
```

### Feel-Good Randomness

Use these helpers when independent rolls are mathematically fair but feel bad to players because they create long streaks or clumps.

```csharp
// Exact-average pseudo-random distribution:
// long-run success rate remains 25%, but failure streaks increase the next chance.
if (ExactAveragePrd.TryCreate(0.25f, out ExactAveragePrd critChance))
{
    bool criticalHit = critChance.Roll(random);
}

// Bad-luck protection / pity timer:
// starts at 10%, adds 5% after each failure, and guarantees success after 10 failures.
if (BadLuckProtection.TryCreate(0.10f, 0.05f, 10, out BadLuckProtection rareDrop))
{
    bool dropped = rareDrop.Roll(random);
}

// Weighted shuffle bag:
// each three-draw cycle contains exactly two common tickets and one rare ticket.
WeightedShuffleBag<string> bag = new();
bag.TryAdd("Common", 2);
bag.TryAdd("Rare", 1);
if (bag.TryNext(random, out string reward))
{
    UnityEngine.Debug.Log(reward);
}
```

`WeightedShuffleBag<T>.TryNext` uses exact sampling for `AbstractRandom` sources, so an ordinary
sampling fallback never consumes a ticket. It returns `false` with a default output if sampling fails or a
custom generator returns an invalid index. A failed draw removes no ticket and does not start a
new cycle. Retry with a working source; do not use the default output as a reward.

`ExactAveragePrd` intentionally rejects very small non-zero targets below
`ExactAveragePrd.MinimumPositiveTargetChance`; use `BadLuckProtection` or a
`WeightedShuffleBag<T>` for ultra-rare rewards. The stateful helpers expose restore
APIs (`TrySetFailuresSinceSuccess`, `TryRestoreRemaining`, and copy helpers for bag
tickets) so save/load systems can persist pity and deck state explicitly.

Choose the helper by design goal:

| Goal                                                  | Helper                  | Behavior                                                                  |
| ----------------------------------------------------- | ----------------------- | ------------------------------------------------------------------------- |
| Preserve exact long-run chance while reducing streaks | `ExactAveragePrd`       | Chance rises after failures by a solved coefficient and resets on success |
| Guarantee eventual success after a dry streak         | `BadLuckProtection`     | Chance ramps by a fixed amount and can force a success after N failures   |
| Avoid repeated clumps in finite weighted sets         | `WeightedShuffleBag<T>` | Draws without replacement until every weighted ticket has appeared        |

### Collection Operations

```csharp
// Shuffle in place
myList.Shuffle(random);

// Random element
T element = random.NextOf(array);
T element2 = random.NextOf(list);

// Random index
int index = random.Next(collection.Count);
```

Use `NextEnumExcept` with an array when the exclusions are determined at runtime. Import
`WallstopStudios.UnityHelpers.Core.Random`; the extension works on both `IRandom` and concrete
generators without adding a member to the interface.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Random;

IRandom random = new PcgRandom(42);
DayOfWeek[] excludedDays = { DayOfWeek.Saturday, DayOfWeek.Sunday };
DayOfWeek weekday = random.NextEnumExcept(excludedDays);
```

A null or empty array excludes nothing. Duplicate and undefined exclusions follow the generator's
own rules; the built-in generators ignore them and throw `InvalidOperationException` when
no enum value remains. An existing array is passed through without copying or modifying it. A
null generator returns the default enum value. Calls listing individual exclusions bind to the
interface overloads: one through four exclusions create no params array, while more than four
allocate a tail array. Calling the extension explicitly as
`RandomUtilities.NextEnumExcept(random, ...)` with individual values can create a params array.

---

## Thread Safety

`PRNG.Instance` provides thread-local instances, making it safe for multithreaded code without locks. When `SINGLE_THREADED` is defined, it provides one static instance instead:

<!-- doc-sample: compiles -->

```csharp
// Safe when SINGLE_THREADED is not defined - each thread gets its own instance
Parallel.For(0, 1000, i =>
{
    int value = PRNG.Instance.Next(0, 100);
    // No race conditions (without SINGLE_THREADED)
});
```

For explicit thread-local control:

```csharp
using WallstopStudios.UnityHelpers.Core.Random;

// Create thread-local wrapper around any generator
ThreadLocalRandom<PcgRandom> threadLocal = new();
IRandom random = threadLocal.Value; // Per-thread instance
```

---

## Perlin Noise

For procedural generation, use the seedable Perlin noise generator:

```csharp
using WallstopStudios.UnityHelpers.Core.Random;

PerlinNoise noise = new PerlinNoise(seed: 42);

// 2D noise (terrain, textures)
float value2D = noise.Noise(x, y);

// Octave noise for more detail
float octaves = noise.OctaveNoise(x, y, octaves: 4, persistence: 0.5f);
```

---

## Best Practices

1. **Use `PRNG.Instance`** for most cases: it's fast, thread-safe, and well-tested
2. **Seed generators explicitly** when reproducibility matters (replays, tests)
3. **Avoid `new` in hot paths**: cache generator instances
4. **Don't use for security**: these are PRNGs, not CSPRNGs

```csharp
// ✅ Good - cache the reference
private IRandom _random = PRNG.Instance;

void Update()
{
    float value = _random.NextFloat();
}

// ❌ Bad - creates new instance every frame
void Update()
{
    PcgRandom random = new PcgRandom(); // Allocation!
    float value = random.NextFloat();
}
```

---

## See Also

- [Random Performance Benchmarks](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/random-performance.md)
- [Math & Extensions](./math-and-extensions.md)
- [README - Random Generators](../../readme.md#random-number-generators)
