# Serialization Guide

Use Unity Helpers to save game state, load configuration and exchange typed messages.
Choose the format for the data your players and tools need to read:

| Your task                                                         | Start here                                                                                                                                         |
| ----------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------- |
| Editable settings, mod files or readable save data                | [JSON examples](#json-examples-unity-aware)                                                                                                        |
| Compact saves or messages with generated IL2CPP-compatible models | [Adopt WallstopProto](./wallstop-proto-public-survey.md)                                                                                           |
| Keep an existing protobuf-net save system working                 | [Protobuf examples](#protobuf-examples) and the [migration checklist](./wallstop-proto-public-survey.md#move-an-existing-protobuf-net-save-system) |
| Show dictionaries, nullable values or IDs in the Unity Inspector  | [Serializable wrappers](./serialization-types.md)                                                                                                  |
| Preserve the last good save if a write fails                      | [Durable file writes](#staged-json-file-writes)                                                                                                    |

Start with the examples, then use the sections below as an API reference. Keep a
copy of released saves when changing a model or serializer. A successful round trip
of a new object does not prove that old player data can be upgraded or rolled back.

![Serialization Flow](../../images/serialization/serialization-flow.svg)

`WallstopStudios.UnityHelpers.Core.Serialization.Serializer` provides the JSON,
legacy protobuf-net and format-dispatch APIs. `WProtoFacade` is the generated
WallstopProto API. Their failure and fallback behavior differs; use the matching
read and write pair for your chosen format.

## Formats Provided

### Json

Human-readable; ideal for settings, debug, modding, and Git diffs.

- Includes converters for Unity types (ignores cycles, includes fields by default, case-insensitive by default; enums as strings in Normal/Pretty):
  - Vector2, Vector3, Vector4, Vector2Int, Vector3Int
  - Color, Color32, ColorBlock
  - Quaternion, Matrix4x4, Pose, Plane, SphericalHarmonicsL2
  - Bounds, BoundsInt, Rect, RectInt, RectOffset, RangeInt
  - Ray, Ray2D, RaycastHit, BoundingSphere
  - Resolution, RenderTextureDescriptor, LayerMask, Hash128, Scene
  - AnimationCurve, Gradient, Touch, GameObject
  - ParticleSystem.MinMaxCurve, ParticleSystem.MinMaxGradient
  - System.Type (type metadata)
- Profiles: Normal, Pretty, Fast, FastPOCO (see below)

Normal and Pretty JSON write and read `"Infinity"` and `"-Infinity"` in `Vector2`, `Vector3`, and
`Vector4` components, including those in `Bounds`. A `Rect` can use either sign for its width
or height. Its origin must be finite. Finite values are JSON numbers. These fields reject
`"NaN"` and quoted numbers. Fast JSON requires finite numbers in these fields. Custom options
can allow signed infinity by setting `JsonNumberHandling.AllowNamedFloatingPointLiterals`.

Animation curve keyframe tangents are JSON numbers, except the infinite tangents of stepped
segments, which are the strings `"Infinity"` and `"-Infinity"`. Nested curves in
`ParticleSystem.MinMaxCurve` use the same tangent format.

On Unity 2022.2 and later, gradients, including those in `ParticleSystem.MinMaxGradient`,
carry a `Gradient.colorSpace` other than `Uninitialized` in Normal, Pretty, and Fast JSON. A gradient without the field
loads with Unity's default color space. Unity 2021.3 accepts the field for otherwise
supported gradients and keeps its own gradient behavior.

On Unity 2022.2 and later, a display `Resolution` carries its exact refresh rate as a
`refreshRateRatio` numerator and denominator in Normal, Pretty, and Fast JSON. A payload with
only a positive integer `refreshRate` loads as that whole-hertz value. Unity 2021.3 reads the
rounded integer rate.

A JSON load fills an omitted Unity field with the value Unity itself starts from: zero for
`Ray` and `Ray2D` directions, `Pose` and `Quaternion` components, `Color` and `Color32` alpha,
every `ColorBlock` field, and the particle curve `multiplier`. A particle curve or gradient
payload with only `constant` or `color` keeps that value.

### WProto-only builds

Add `WALLSTOP_PROTO_ONLY` to the scripting define symbols for each player target when all
protobuf models have moved to WallstopProto. Package protobuf-net attributes, reflection-model
initialization and fallback serialization are excluded. The two protobuf-net plugins are disabled
by their import constraints, and their linker entries allow those assemblies to be absent.
JSON and trusted legacy SystemBinary APIs behave the same with or without the symbol.
Remove or conditionally exclude consumer `ProtoBuf` imports, attributes and explicit assembly
references before enabling the symbol. A legacy consumer script still requires its backend even
when the package has generated formatters for every shipped model.

`Serializer.ProtoSerialize` and both `ProtoDeserialize` shapes use registered generated
formatters in this mode. Missing formatters report `SerializationTypeException`; a rejected
payload reports the typed serialization failure. Runtime `RegisterProtobufRoot` is unavailable
and reports `SerializationConfigurationException`. Declare generated roots with
`WProtoDeclaredRootAttribute` instead. Turning this mode on does not migrate schemas or convert
existing saves. Verify every retained model and wire contract before removing its legacy backend.

Before enabling the define for a release, build and run your save/load flows on each
supported player target. Include retained saves and any custom formatters. An Editor
round trip alone does not exercise stripping or player-specific behavior.

`WProtoFacade.Serialize(value, IBufferWriter<byte>)` appends a measured payload to a writer
without allocating an intermediate payload array. Its `TrySerialize` overload returns a byte
count through `out` and reports typed failures as `false`. Encoding finishes before the writer's
`Advance` call. Empty payloads do not request or advance a destination span. A failed formatter
can modify uncommitted span memory; a writer that fails while advancing controls its own state.
The package cannot roll back arbitrary external writers. WProto-only proto equality and hashing
use pooled writers rather than the reflection backend.

### Collection serialization cleanup

The bundled protobuf-net serializers return `Deque<T>` and `CyclicBuffer<T>` scratch
buffers when a write succeeds or throws, including direct protobuf-net calls and legacy
facade fallback. Nested serialization of the same instance restores the outer write
scratch state. Consumer callbacks retain protobuf-net's original success and exception behavior;
cleanup does not turn a failed write into an after-serialization callback. Cleanup does
not affect field numbers, item order, or serialized bytes.

These collections are not thread safe, and serialization does not provide an immutable
snapshot against consumer mutations. The ownership scope does not remove protobuf-net's
existing standalone `Compile()` restrictions on private fields and callbacks.

### Collection saves from before 3.4.0

Version 3.4.0 changed the field numbers of `CyclicBuffer<T>` and `SparseSet` when they are the
root of a protobuf save. Both layouts load, and new saves use the current one. Versions 3.4.0 to
3.8.0 read the older layout wrong, so load such a file with a later version and save it again.

Unity 2021.3 IL2CPP players can load both layouts for `CyclicBuffer<Vector3>` and the ordered
`Deque<Vector3>` wrapper. When protobuf-net handles a buffer of structs, the package supplies
the array reader and writer for the element type. Custom structs still need a working protobuf
contract in the player.

With `WALLSTOP_PROTO_ONLY`, generic wrappers can also read and write `Vector3` elements.
The built-in member codec uses the same surrogate as a concrete vector field. A custom
root marshal still applies only when the vector itself is the root.

For vectors, a deque or cyclic buffer saved through `object` or an interface uses the same
layout as a typed write. Older vector deque files that stored the capacity separately from the
head still load with their spare capacity, subject to
`SerializationCapacityLimits.MaximumRestoredCapacity`. A null root deque or cyclic buffer
writes an empty payload.

A save in the older layout whose item count does not match its items is refused. A save that was cut
short cannot always be recognized, so it can load with missing items.

### Migrate byte collection saves

**Keep the original file and identify its writer before converting it.** The same root
message `0A 02 80 01 10 03` can mean two bytes `[128, 1]` or one byte `[128]`, both
with capacity three. A successful decode cannot tell you which interpretation is right.
Identify the collection and writer from the save version, original build and call site.
The value of `forceRuntimeType` alone cannot identify the encoding. If the source is
unknown, retain the backup and verify the contents with the original build.

`ProtoByteCollectionMigration` (unreleased) reads these three `CyclicBuffer<byte>` and
`Deque<byte>` root layouts in regular and `WALLSTOP_PROTO_ONLY` builds. It leaves the
existing `Serializer` readers and writers unchanged. Pass the `ProtoByteCollectionEncoding`
that matches the original save.

| Writer                                                                                              | Encoding            |
| --------------------------------------------------------------------------------------------------- | ------------------- |
| Typed protobuf-net wrapper with a byte string in field 1                                            | `RawBytes`          |
| Generated wrapper with packed field 1, including registered writes through `object` or an interface | `PackedVarints`     |
| Direct protobuf-net fields, including fallback through `object` or an interface                     | `IndividualVarints` |

Version 3.3.0 also wrote individual fields for typed byte collections. Use
`IndividualVarints` for those files. The typed wrapper reader can reject them.
Pass only the written portion of a reusable buffer, such as `storage.AsSpan(0, written)`.

The example limits input to 64 KiB and 16,384 items. Choose limits for your save format.
Naming these concrete types in your code can register their generated writers in the
new build. Test the new writer before converting any saves.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.DataStructure;
using WallstopStudios.UnityHelpers.Core.Serialization;
using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

public static class ByteSaveRecovery
{
    private static readonly WProtoReadLimits Limits =
        new WProtoReadLimits(maximumMessageBytes: 65536).WithCollectionElementCount(16384);

    public static CyclicBuffer<byte> ReadHistory(
        ReadOnlySpan<byte> payload, ProtoByteCollectionEncoding source, int? expectedCount)
    {
        return ProtoByteCollectionMigration.TryReadCyclicBuffer(
            payload, source, out byte[] items, out int capacity, expectedCount, Limits)
            ? new CyclicBuffer<byte>(capacity, items)
            : null;
    }

    public static Deque<byte> ReadQueue(
        ReadOnlySpan<byte> payload, ProtoByteCollectionEncoding source, int? expectedCount)
    {
        if (!ProtoByteCollectionMigration.TryReadDeque(
            payload, source, out byte[] items, out int capacity, expectedCount, Limits))
        {
            return null;
        }

        Deque<byte> deque = new Deque<byte>(capacity);
        foreach (byte item in items)
        {
            deque.PushBack(item);
        }
        return deque;
    }
}
```

The methods return the bytes in logical order, even after wrapping. A deque's spare capacity
is subject to `SerializationCapacityLimits.MaximumRestoredCapacity`. A cyclic buffer retains
its logical capacity and grows storage as items arrive. A typed wrapper always gets room
for every delivered item. Individual fields must agree with their saved count and capacity.
Each item consumes one collection element and one decoded byte from the optional limits.

A failed read returns `false`, null items and zero capacity. Empty input can mean either
a null root or a zero-capacity cyclic buffer, so migration refuses it. An individual-field
cyclic buffer cut off after its capacity looks like a valid empty buffer. Supply an
independent `expectedCount` when available, otherwise pass `null`.

Check any checksum and the recovered values. Write a separate file with the concrete
collection type and record the new encoding. Read it with the target build and verify its
capacity, order and contents before replacing the original.

### Protobuf equality and hashing

Use `ProtoEquals` or `GetProtoComparer<T>()` when equality should follow your protobuf
representation. This can differ from C# field equality: omitted defaults, dictionary
iteration order, custom serializers and the selected backend can affect the encoding.

Keep the same serializer configuration when comparing values. Comparer hashes are not
hashes of the save-file envelope produced by `Serializer.ProtoSerialize`, and are not
portable between protobuf-net majors or between default and WProto-only builds. Do not
store them as permanent save identifiers, cross-version cache keys or network signatures.
Use an explicit versioned encoding and hash policy for those jobs.

### Nullable map presence

Legacy protobuf map writes distinguish a missing key, a null value, a present default value,
and a nondefault value. Nullable primitive, enum and contract values keep their presence;
nullable keys keep a present default key where the dictionary type permits it. The owned
sorted dictionaries retain their `IComparable<TKey>` constraint, which excludes nullable keys.
Consumer-supplied nullable serializers retain precedence over underlying-value serializers.

Present nullable defaults require a value field. For a root `Dictionary<int, int?>` containing
key `3` with value `0`, the bytes are `0A 04 08 03 10 00`; a null value retains
`0A 02 08 03`. A present default contract struct uses an empty message, such as
`0A 04 08 03 12 00`. Presence tracking does not affect field numbers, nonnullable default omission, or explicitly
wrapped reference encodings.

Public root calls for `SerializableDictionary<TKey, TValue>` and
`SerializableSortedDictionary<TKey, TValue>` use parallel-array wrappers. Null-free values
retain their existing wrapper bytes. When nullable values contain null slots, field 1 keeps
the keys, field 2 contains only present values, and field 3 carries one presence bit per key.
For keys `2, 3, 4` with values `null, 0, 7`, the legacy wrapper bytes are
`08 02 08 03 08 04 10 00 10 07 1A 01 06`. Reads validate the bitmap and dense values before
restoring their alignment. If field 3 repeats, its final occurrence supplies the bitmap.
The presence encoding also supports ordered indexed collections, including lists and read-only
lists. Reads require a valid delivered slot count before reconstruction; unchanged collections need
no replacement array. This does not add a new list or set wire format.
Wrapper payloads without field 3 remain readable. A reader that does not read field 3 misreads a
wrapper containing null slots; upgrade every reader before writing those payloads.

A payload that omits a nullable value decodes it as null, because it carries no presence to
reconstruct. Writes record null and present-default values distinctly, so a legacy comparer hash
for a nullable map that holds a null or default value can differ from one computed over a
payload without presence. Use the save
API for retained data rather than persisting comparer hashes. Generated map members also support
nullable keys and values; nullable repeated collection elements remain unsupported.

### Protobuf (protobuf-net)

**⭐ Killer Feature: Schema Evolution**: Players can load saves from older game versions without breaking! Add new fields, remove old ones, rename types, all while maintaining compatibility.

- Small and fast; best for networking and large save payloads.
- Forward/backward compatible message evolution (see the Schema Evolution guide below).

### SystemBinary (BinaryFormatter)

Only for legacy or trusted, same-version, local data. Avoid for long-term persistence or untrusted input.

- ⚠️ **Cannot handle version changes** - a single field addition breaks all existing saves.

## When To Use What

Use this decision flowchart to pick the right serialization format:

```text
START: What are you serializing?
  │
  ├─ Game settings / Config files
  │   │
  │   ├─ Need human-readable / Git-friendly?
  │   │   → JSON (Normal or Pretty) ✓
  │   │
  │   └─ Performance critical (large files)?
  │       → JSON (Fast or FastPOCO) ✓
  │
  ├─ Save game data
  │   │
  │   ├─ First save system / Need debugging?
  │   │   → JSON (Pretty) ✓
  │   │
  │   ├─ Mobile / Size matters?
  │   │   → Protobuf ✓
  │   │
  │   └─ Need cross-version compatibility?
  │       → Protobuf ✓
  │
  ├─ Network messages (multiplayer)
  │   │
  │   └─ Bandwidth is critical
  │       → Protobuf ✓
  │
  ├─ Editor-only / Temporary cache (trusted environment)
  │   │
  │   └─ Same Unity version, local only
  │       → SystemBinary (⚠️ legacy, consider JSON Fast)
  │
  └─ Hot path / Per-frame serialization
      │
      ├─ Pure C# objects (no Unity types)?
      │   → JSON (FastPOCO) ✓
      │
      └─ Mixed with Unity types?
          → JSON (Fast) ✓
```

### Quick Reference

- **Use JSON for:**
  - Player/tool settings, human-readable saves, serverless workflows, text diffs
  - Quick iteration and debugging
  - First-time save system implementation

- **Use Protobuf for:**
  - Network payloads and large, bandwidth-sensitive saves
  - Cases where schema evolves across versions
  - Mobile games where save file size matters

- **Use SystemBinary only for:**
  - Transient caches in trusted environments with exact version match
  - ⚠️ Consider JSON Fast instead - SystemBinary is legacy

## JSON Examples (Unity-aware)

- Serialize/deserialize and write/read files

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Extension;
using WallstopStudios.UnityHelpers.Core.Serialization;

public class SaveData
{
    public Vector3 position;
    public Color playerColor;
    public List<GameObject> inventory;
}

var data = new SaveData
{
    position = new Vector3(1, 2, 3),
    playerColor = Color.cyan,
    inventory = new List<GameObject>()
};

// Serialize to UTF-8 JSON bytes (Unity types supported)
byte[] jsonBytes = Serializer.JsonSerialize(data);

// Pretty stringify for human readability
string jsonText = Serializer.JsonStringify(data, pretty: true);

// Parse from string (convert to bytes first)
byte[] textBytes = jsonText.GetBytes();
SaveData fromText = Serializer.JsonDeserialize<SaveData>(textBytes);

// File helpers
Serializer.WriteToJsonFile(data, path: "save.json", pretty: true);
SaveData fromFile = Serializer.ReadFromJsonFile<SaveData>("save.json");

// Generic entry points (choose format at runtime)
byte[] bytes = Serializer.Serialize(data, SerializationType.Json);
SaveData loaded = Serializer.Deserialize<SaveData>(bytes, SerializationType.Json);
```

## Advanced JSON APIs

Unity Helpers provides several advanced APIs for fast, reliable file operations.

### Staged JSON File Writes

Every `WriteToJsonFile` and `WriteToJsonFileAsync` overload uses
[`DurableFile`](../utilities/helper-utilities.md#durable-writes-for-player-data) to stage and flush a
complete document before replacing the destination. A staging failure leaves the previous file
intact. Windows replacement errors can report the path to a retained backup. Power loss can still
roll back the directory update. The write creates missing directories and throws on failure.

### Async File Operations

For non-blocking file I/O (useful in loading screens or background saves):

```csharp
using WallstopStudios.UnityHelpers.Core.Serialization;

// Async read from file
SaveData data = await Serializer.ReadFromJsonFileAsync<SaveData>("save.json");

// Async write to file
await Serializer.WriteToJsonFileAsync(data, "save.json", pretty: true);

// With cancellation token (for interruptible operations)
var cts = new CancellationTokenSource();
SaveData data = await Serializer.ReadFromJsonFileAsync<SaveData>("save.json", cts.Token);
await Serializer.WriteToJsonFileAsync(data, "save.json", pretty: true, cts.Token);
```

The cancellation-aware reader rents its file scratch buffer and decodes the valid bytes in its
pooled stream directly. It does not allocate an exact-sized copy of the complete file before JSON
decoding, removing one payload-sized managed allocation and copy from large-save loads.

**When to use async:**

- Loading screens where you don't want to block the main thread
- Auto-save systems running in the background
- Large save files that may take noticeable time

### Safe Try-Pattern APIs

`TryReadFromJsonFile` accepts UTF-8 with or without a byte order mark. It also reads older
UTF-16 and UTF-32 files marked in either byte order. An invalid byte sequence anywhere in the file,
even in a field you ignore, causes the method to return `false` and set the output to its default.
A correctly encoded replacement character (U+FFFD) is valid text.

This synchronous call reads a [single file snapshot](../utilities/durable-file-guarantees.md).
It can wait for an in-progress `DurableFile` write to the same path. Use a file name with at least
one visible character. On Windows, avoid names ending in a space or period.

A missing file and an unreadable save both return `false`. Keep the original file available for
recovery. A JSON `null` can load successfully into a reference type, so check the value too if the
game needs a save object.

```csharp
using WallstopStudios.UnityHelpers.Core.Serialization;

if (!Serializer.TryReadFromJsonFile<SaveData>("save.json", out SaveData data) || data == null)
{
    ShowLoadErrorDialog();
    return;
}

LoadGame(data);
```

When the player saves, check the write result separately.

```csharp
if (!Serializer.TryWriteToJsonFile(data, "save.json"))
{
    Debug.LogError("Failed to save game!");
    ShowSaveErrorDialog();
}
```

**When to use Try-pattern:**

- Loading saves that may not exist (new players)
- Handling corrupted save files gracefully
- Writing to paths that may not be writable

### Failure diagnostics

New `SerializationFailureException` instances and their derived exceptions use `operation failed`
when a supplied reason is null, empty, or whitespace-only, including Unicode whitespace. A nonblank
reason keeps its exact text, including padding and line breaks. `InputDescriptor` remains literal
metadata and is not trimmed or treated as human-facing reason text. Legacy binary restoration
preserves a stored reason rather than rewriting historical diagnostic content.

Every `Deserialize` method and `Serializer.Serialize` report a failure as a
`SerializationFailureException`. `InnerException` holds the original exception when there is one.
For example, a null input has none.

If you catch a codec error from a direct writer, catch `SerializationCorruptDataException` and
check its `InnerException`. The following errors now use that wrapper, including when a custom
converter or callback sends the same error to the writer. `Operation` is `Serialize` and `Stage`
is `Encode`.

| Direct writer                                                              | Errors in `InnerException`                                             |
| -------------------------------------------------------------------------- | ---------------------------------------------------------------------- |
| `JsonSerialize`, `JsonSerializeFast`, `JsonStringify` and JSON file writes | `JsonException`, `NotSupportedException`                               |
| `ProtoSerialize` with protobuf-net                                         | `ProtoException`, `InvalidOperationException`, `NotSupportedException` |
| `BinarySerialize`                                                          | `SerializationException`, `NotSupportedException`                      |

`JsonSerializeFast` reports the format as `JsonFast`, just like `JsonDeserializeFast`.
Passing Fast options to `JsonSerialize` or `JsonStringify` keeps the format `Json`.

A writer rethrows a `SerializationFailureException` it receives directly, including one from
a collection's `OnBeforeSerialize`. For `Deque<T>` and `CyclicBuffer<T>`, the legacy writer
also removes its own reflection wrapper around the protobuf errors above. A callback failure
may still be inside a `TargetInvocationException` created by protobuf-net or the callback itself.

Direct writers can still throw other exceptions. For example, a JSON converter can throw
`InvalidOperationException`, and Fast JSON rejects non-finite numbers with `ArgumentException`.
JSON file methods also pass on file system errors and cancellation. A write encodes the full
document before it replaces a file.

On IL2CPP and WebGL, the package can write classes without a public parameterless constructor
by reading their members directly. If it cannot read an included property or field, it throws
`SerializationCorruptDataException` with the original cause in `InnerException`. An existing
`SerializationFailureException` passes through unchanged. The writer skips `[JsonIgnore]`
getters without calling them. With System.Text.Json 10, applying
`[JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]` to a member omits its value
but can still run its getter. Setting `DefaultIgnoreCondition` to `WhenWriting` has no
effect on output.

A custom naming policy must return valid names even for members the writer skips.
A policy that throws or returns `null` fails the write so a save remains readable.

The writer keeps a collection member's declared interface. For example, an
`IReadOnlyList<byte>` backed by a byte array still writes a JSON array of numbers.
A converter registered only for the backing array does not apply to the member.

If a member uses `[JsonConverter]`, `[JsonExtensionData]` or `[JsonNumberHandling]`,
System.Text.Json writes the whole object to honor those settings. In Unity 2021.3 IL2CPP players,
this can fail when the player lacks code for a constructor or collection converter. Test the
save in a player and see [IL2CPP guidance](#generic-containers-get-their-converters-generated)
for alternatives.

The writer respects `JsonSerializerOptions.MaxDepth`, including the default limit of 64 levels.
If encoding fails, caller buffers and existing files keep their contents and
`TryWriteToJsonFile` returns `false`.

JSON readers skip one UTF-8 byte order mark at the start of a file or byte array.

### Reading Untrusted JSON

A save file, a downloaded payload, and anything that crossed a network are all input nobody in
your team wrote. Two guarantees hold for them:

- `Serializer.JsonDeserialize` reports every failure as a `SerializationFailureException`, and
  `Serializer.TryJsonDeserialize` returns `false` instead of throwing at all.
- The Unity-aware converters report a payload they cannot read as `JsonException`, which is the
  contract System.Text.Json defines. This matters when you call `JsonSerializer.Deserialize`
  yourself with `Serializer.CreateNormalJsonOptions()` rather than going through `Serializer`.

Two converters are deliberately **write-only**, because what they write is a diagnostic record and
not a value that can be rebuilt: `GameObject` (name, type and instance id) and `Touch` (owned by the
platform). Reading either reports `NotSupportedException`.

```csharp
// A grid that came from a downloaded level pack.
if (!Serializer.TryJsonDeserialize(downloaded, out LevelPack pack))
{
    UseBuiltInLevels();
    return;
}
```

Malformed structure-aware mutations of a readable converter's own output -- wrong token kinds,
out-of-range numbers, dropped and duplicated members, truncations and oversized repeated
members -- surface as `JsonException` (or `NotSupportedException` for unsupported types), not
another framework exception, and every value the converter writes reads back unchanged. Write-only
converters do not make that round-trip claim.

Both guarantees above are about **reporting** a bad document. Size is the other hazard: nesting
costs a payload three bytes per level and an element run two bytes per element, while the objects a
decoder builds from them cost far more, so `[1,` repeated three hundred thousand times is a
900 KB document that asks for a great deal more than 900 KB. `WJsonReadLimits` bounds that, and the
overloads that take it refuse an over-budget document before any of it is decoded:

```csharp
WJsonReadLimits limits = new WJsonReadLimits(
    maximumElementCount: 4096,
    maximumTextLength: 64 * 1024,
    maximumNestingDepth: 16
);

if (!Serializer.TryJsonDeserialize(downloaded, out LevelPack pack, null, null, limits))
{
    UseBuiltInLevels();
    return;
}
```

Construct the limits once and reuse them: they are immutable and safe to share across threads. The
public parameterless constructor creates the default profile and supports generic `new()` factories,
and passing `null` for `limits` selects that same profile. Element counts are **per container** --
one array's elements, one object's members -- and text lengths are counted in encoded UTF-8 bytes,
for a string value and a property name alike. Negative values become zero, and a zero element count
still admits an empty array or object, because the root value belongs to no container. A requested
nesting depth above `WJsonReadLimits.MaximumSupportedNestingDepth` (64) stays capped there, because
nesting is stack depth and a stack overflow cannot be caught.

The gate walks the encoded bytes and materializes nothing -- no string, no collection, no boxed
element -- so an over-budget document is refused rather than truncated:
`Serializer.JsonDeserialize` raises `SerializationCorruptDataException` whose `Reason` names the
limit that refused it, and `Serializer.TryJsonDeserialize` returns `false`. A **malformed** document
is still System.Text.Json's to report, in its own words. These are **encoded-document limits**, not
a cumulative decoded-object or retained-memory budget, and custom converters remain responsible for
their own allocations. The overloads without a `limits` argument are unchanged and keep
System.Text.Json's own bounds, so nothing an existing save file loads with starts failing.

### Fast Serialization (Hot Paths)

For performance-critical scenarios where you serialize/deserialize frequently:

```csharp
using WallstopStudios.UnityHelpers.Core.Serialization;

// Fast serialize - stricter options, Unity converters, minimal validation
byte[] fastBytes = Serializer.JsonSerializeFast(networkMessage);

// Fast deserialize
NetworkMessage msg = Serializer.JsonDeserializeFast<NetworkMessage>(fastBytes);

// Fast serialize with buffer reuse (zero-allocation after warmup)
byte[] buffer = null;
int length = Serializer.JsonSerializeFast(networkMessage, ref buffer);
// Use buffer[0..length], buffer is reused on subsequent calls
```

**Fast options differences:**

| Setting               | Normal/Pretty | Fast     |
| --------------------- | ------------- | -------- |
| Case-insensitive      | ✅            | ❌       |
| Comments allowed      | ✅            | ❌       |
| Trailing commas       | ✅            | ❌       |
| Include fields        | ✅            | ❌       |
| Read-only scalars     | ✅            | ❌       |
| Reference handling    | Safe          | Disabled |
| Unity type converters | ✅            | ✅       |

### Keeping Unity fields in JSON saves

For a plain save class, `[SerializeField]` tells Unity to persist a field. Add `[JsonInclude]`
to include a private or internal field in the default JSON contract. Without it, `Serializer`
skips the value when loading an old save and omits it on the next write. Normal and Pretty
include public fields by default. Fast and FastPOCO need `[JsonInclude]` even on public fields.

To move a public `level` field to a private `_currentLevel` field, keep the old JSON key with
`[SerializeField, JsonInclude, JsonPropertyName("level")] private int _currentLevel;`.
Import `System.Text.Json.Serialization` for the JSON attributes. If Unity assets also store
the old name, add `[FormerlySerializedAs("level")]` from `UnityEngine.Serialization` too.
For a field you want to keep out of JSON, use `[JsonIgnore]`.

Check a copy of an old save before overwriting it. Load `{"level":95}`, verify the value
is 95, increment it and check that the next save contains `"level":96`. For a stripped player,
preserve members used through reflection and run this check in the player. If a previous write
already dropped the key, recover the value from a backup.

### Read-Only Data in Fast Mode

Fast mode saves properties with a public getter and setter. It also saves read-only collections
such as lists, arrays and dictionaries. The collection rule excludes strings, `byte[]` and
`JsonNode` types, which use their own converters. Use `[JsonInclude]` to allow a private getter
or setter. For a getter-only scalar, use an explicit `[JsonIgnore]` condition such as `Never`
or `WhenWritingDefault`.

An explicit `[JsonPropertyName]` takes precedence over the naming policy, even for an empty
name. If a naming policy throws or returns null, the write fails.

The Normal, Pretty and Fast presets preserve the state of each built-in managed random
generator. `RandomState` keeps partially consumed bits and bytes, the cached Gaussian sample
and a numeric array named `Payload`. The name stays the same under a custom naming policy.
An empty array and a null payload remain distinct.

For `Attribute`, both the base value and the current value survive a save. Active modifications
are omitted. Call `ClearCache()` after loading if you intend to recalculate the current value.
For `AttributeModification`, Normal and Pretty use action names and Fast uses numbers.

With its Normal, Pretty and Fast presets, `Serializer` provides contracts for `BoundingBox3D`, `Circle`, `Sphere`,
`Line2D`, `Line3D` and `Parabola`. Normal and Pretty keep the calculated properties. Fast saves the
fields. A converter you add for one of these types takes precedence.

With these presets, two corners at exactly zero load as `BoundingBox3D.Empty`.
The corners decide even if the file includes `IsEmpty`. A missing corner defaults to zero, so
setting `IgnoreReadOnlyFields` to `true` omits both corners and loses the box. For any other
pair of corners, the constructor still adds thickness to flat axes. A box constructed at the
origin keeps that thickness when loaded.

The options from `CreateNormalJsonOptions`, `CreatePrettyJsonOptions` and `CreateFastJsonOptions`
start with an empty resolver chain. Pass them to `Serializer` while they are still mutable to use
the preset contracts. You can change member names with `PropertyNamingPolicy` and add converters
before the first call. For a concrete save type, a converter that opts into `HandleNull`
receives null saves from both the text and UTF-8 writers. It can write a sentinel or reject
the save with a `JsonException`. On failure the caller's byte buffer stays unchanged.

```csharp
using System.Text.Json;
using WallstopStudios.UnityHelpers.Core.Serialization;

JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
string text = Serializer.JsonStringify(myBox, options);
```

If you supply a custom resolver, `Serializer` uses its contracts for both the root and nested
values, including classes that have only a parameterized constructor on IL2CPP. This includes
resolvers added to `TypeInfoResolverChain`, combined with `JsonTypeInfoResolver.Combine` or wrapped
with `WithAddedModifier`. Existing saves keep the names your resolver assigns. A resolver that
allows only certain types continues to reject the others. In an IL2CPP player, supply contracts
that can run without generating code at runtime.

For concrete roots, the resolver must accept the declared type even for a null value. If you
declare the root as an interface, an abstract class or `object`, the package preserves its
existing behavior. It uses the runtime type or a base type with a matching converter for a
non-null value and writes `{}` for null. Register the actual types you plan to save.

For a non-null dynamic root, both byte writers reuse the selected type if a generated codec
declines the call. Registering an unrelated contract no longer repeats that selection.
System.Text.Json can still query your converter when it builds metadata.

On System.Text.Json 8, wrap the resolver **before** adding it to the chain. Assigning a wrapper
around the live chain back to the same options makes the chain call itself and overflow the stack.
For example, use `options.TypeInfoResolverChain.Add(myResolver.WithAddedModifier(rename))`.

Calling `System.Text.Json.JsonSerializer` directly or freezing the options first also keeps the
metadata System.Text.Json chose. With its reflection contracts, an empty box loads with thickness
at the origin and Unity 2021.3 IL2CPP players can still lack code for the constructors. When
replacing every preset enum converter, customize the original factory result. A copy made with
`new JsonSerializerOptions(options)` relies on those converters to identify the preset.

If you disable `System.Text.Json.JsonSerializer.IsReflectionEnabledByDefault`, `Serializer` still
supports these six geometry types, the concrete managed generators, `RandomState`, `Attribute`
and `AttributeModification`. A class containing one of these values needs its own contract.
For roots without metadata, a fresh preset stays mutable on failure so you can supply a resolver
and retry. Writes with those options still throw `InvalidOperationException`. With the shared
defaults or options already using the preset resolver,
writes without a contract throw `SerializationCorruptDataException` with an inner
`NotSupportedException`. Reads throw `SerializationCorruptDataException` with the
corresponding inner exception, and the `TryJsonDeserialize` methods still return `false`.

To save a read-only member of your own type, put
`[JsonIgnore(Condition = JsonIgnoreCondition.Never)]` on a property or `[JsonInclude]` on a field.
A custom generator that derives from `AbstractRandom` needs the first attribute on its `InternalState`
override. `SerializableValueTuple` stores its values in fields, so use the normal options for it.

A property marked this way is written even when it is null and `DefaultIgnoreCondition` would skip
it. The geometry types need the Unity converters. The FastPOCO options and a plain
`JsonSerializerOptions` do not have them, so writing any of these types except `Parabola` throws.

Older Fast saves containing only `{}` load with default constructor arguments. The original
values cannot be recovered. `Parabola` still refuses such a save. Fast saves from 3.8.0 can
also contain just the `Payload` array of a `RandomState` or a
[`DotNetRandom` snapshot](../utilities/random-generators.md#saving-and-restoring-a-generator).
The presets restore the data present in those saves.

The [JSON sample](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Samples~/Serialization%20-%20JSON/README.md)
shows how to opt four Unity fields in with `[JsonInclude]`. The example checks each value
after both the indented text and Fast byte round trips. When reading its populated bytes
with an older, unannotated copy of `SampleSave`, use the Normal preset or enable
`IncludeFields` on a fresh copy of the Fast options.

### Creating Custom Options

Create your own options based on the Fast presets:

```csharp
using WallstopStudios.UnityHelpers.Core.Serialization;
using System.Text.Json;

// Get a copy of Fast options to customize
JsonSerializerOptions myOptions = Serializer.CreateFastJsonOptions();
myOptions.WriteIndented = true;  // Add pretty-printing

// FastPOCO - for pure C# objects with NO Unity types
JsonSerializerOptions pocoOptions = Serializer.CreateFastPocoJsonOptions();

// Use with any serialize method
byte[] bytes = Serializer.JsonSerialize(data, myOptions);
Serializer.WriteToJsonFile(data, "file.json", myOptions);
```

**Option profiles:**

- `CreateFastJsonOptions()`: Fast parsing + Unity type converters (Vector3, Color, etc.)
- `CreateFastPocoJsonOptions()`: No converters, pure C# objects only

### Generated JSON Code

Add `[WJsonContract]` to a type, make it `partial`, and `Serializer` reads and writes its JSON with
generated code instead of reflection. You get the same JSON and the same values, so
you can add or remove the attribute without touching a save file. A type or an option that generated
code cannot match keeps using reflection.

Once generated code starts a read or write, it reports failures without running constructors,
getters or setters again. A decode failure still raises `SerializationFailureException`. For malformed
input the inner `JsonException` reports a byte offset and retains the reader error. Its message can
differ from the path that reflection supplies.

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Serialization;
using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

[WJsonContract]
public partial class SaveSlot
{
    public int Level { get; set; }
    public Vector3 Position { get; set; }
    public List<SaveItem> Items { get; set; }
}

[WJsonContract]
public partial struct SaveItem
{
    public string Name;
    public int Count;
}

public static class SaveSlots
{
    public static SaveSlot Load(byte[] json)
    {
        return Serializer.JsonDeserialize<SaveSlot>(json);
    }
}
```

Generated code serves every `Serializer` call that has the type at the root of the document:
`JsonDeserialize`, `JsonSerialize`, `JsonStringify`, the `Fast` and `Try` forms, and the file methods.
A list of saves at the root, or a direct call to `JsonSerializer`, still uses reflection. See the
[measurements](https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/Tests/PerformanceEvidence/json-codegen-performance.md) for the gain to expect.

#### Members that work

- `bool`, `char`, `string`, every integer type, `float`, `double`, `decimal`, `byte[]`, enums, `Guid`,
  `DateTime`, `DateTimeOffset` and `TimeSpan`.
- Unity types that the package converts, such as `Vector3`, `Quaternion`, `Color`, `Rect`, `Bounds`,
  `LayerMask` and `AnimationCurve`, and the package's `WGuid`, `FastVector2Int` and `FastVector3Int`.
- Other `[WJsonContract]` types.
- `T?`, `T[]` and `List<T>` of all of these.
- `[JsonPropertyName]`, `[JsonPropertyOrder]`, `[JsonInclude]` and `[JsonIgnore]` without a condition.

**Shapes that keep using reflection:** generic, abstract and record types, types with a base class or
that can contain themselves, `init` and `required` members, `Dictionary`, interface and `object`
members, JSON callbacks, polymorphism, extension data, `[JsonConstructor]`, `[JsonConverter]` and
`[field: JsonInclude]`. The type must have a public parameterless constructor and must not be private.
The build warns with `WJSON001`, which names the member and the reason, and the JSON of the type stays
as it was.

If another source generator adds a member to the type, the build fails with `WJSON002`, because
generated JSON code cannot see that member. Declare the member yourself or remove the attribute.

#### Check that it is used

`Serializer.IsJsonGenerated<SaveSlot>()` tells you whether generated code supports the type with the
package's default options, and `Serializer.IsJsonGenerated<SaveSlot>(options)` with your own. A test is
a good place to call it.

It answers `false`, and calls use reflection, when the options need something that generated code does
not do, such as a `DefaultIgnoreCondition`, `IgnoreNullValues`, `ReferenceHandler.Preserve`,
`UnmappedMemberHandling.Disallow`, `WriteAsString` numbers, a custom naming policy, a custom
`TypeInfoResolver`, or a converter or encoder implemented in your assembly. Built-in encoders
such as `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` work with generated code.

When it answers `true`, the usual reflection path can still handle these calls.

- The first two calls with options of your own. Keep the instance and reuse it.
- Calls with a ninth options instance of your own while eight others are in use.
- `JsonStringify` and `WriteToJsonFile` with your own `IndentCharacter`, `IndentSize` or `NewLine`.

Generated writes check `MaxDepth` against the values they encounter. A null member, an omitted
field or an empty collection does not require metadata for a deeper write.

If System.Text.Json disables default reflection, generated code binds supported caller options on
the first call. Mutable settings are checked again on each call. Unserved types, unsupported
settings and converters that ask System.Text.Json for more metadata still need that metadata.

`JsonSerialize` keeps the compact UTF-8 format and default escaping of its buffer writer. Use
`JsonStringify` for text with your chosen indentation and encoder.

<a id="protobuf-examples"></a>

## Protobuf Examples (Compact + Evolvable)

- Basic usage

```csharp
using ProtoBuf; // protobuf-net
using WallstopStudios.UnityHelpers.Core.Serialization;

[ProtoContract]
public class PlayerInfo
{
    [ProtoMember(1)] public int id;
    [ProtoMember(2)] public string name;
}

var info = new PlayerInfo { id = 1, name = "Hero" };
byte[] buf = Serializer.ProtoSerialize(info);
PlayerInfo again = Serializer.ProtoDeserialize<PlayerInfo>(buf);

// Generic entry points
byte[] buf2 = Serializer.Serialize(info, SerializationType.Protobuf);
PlayerInfo again2 = Serializer.Deserialize<PlayerInfo>(buf2, SerializationType.Protobuf);

// Buffer reuse (reduce GC in hot paths)
byte[] buffer = null;
int len = Serializer.Serialize(info, SerializationType.Protobuf, ref buffer);
PlayerInfo sliced = Serializer.Deserialize<PlayerInfo>(buffer.AsSpan(0, len).ToArray(), SerializationType.Protobuf);
```

- Unity types with Protobuf: built-in surrogates

```csharp
// This package registers protobuf-net surrogates at startup so Unity structs just work in protobuf models.
// The following Unity types are protobuf-compatible out of the box:
// - Vector2, Vector3, Vector4, Vector2Int, Vector3Int
// - Quaternion
// - Color, Color32
// - Rect, RectInt
// - Bounds, BoundsInt
// - Resolution, Matrix4x4, Keyframe, BoneWeight
// Example: use Vector3 directly in a protobuf-annotated model
using ProtoBuf;              // protobuf-net
using UnityEngine;           // Unity types
using WallstopStudios.UnityHelpers.Core.Serialization;

[ProtoContract]
public class NetworkMessage
{
    [ProtoMember(1)] public int playerId;
    [ProtoMember(2)] public Vector3 position;   // Works via registered surrogates
    [ProtoMember(3)] public Quaternion facing;  // Works via registered surrogates
}

// Serialize/deserialize as usual
var msg = new NetworkMessage { playerId = 7, position = new Vector3(1,2,3), facing = Quaternion.identity };
byte[] bytes = Serializer.ProtoSerialize(msg);
NetworkMessage again = Serializer.ProtoDeserialize<NetworkMessage>(bytes);
```

Notes

- Surrogates are registered in the Serializer static initializer; you don't need to call anything.
- If you define your own DTOs, they will continue to work; surrogates simply make Unity structs first-class.
- Keep using [ProtoContract]/[ProtoMember] and stable field numbers for your own types.

`Parabola` protobuf reads restore the stored dimensions and coefficients without running its public
constructor. This preserves default payloads and older curves whose coefficients underflowed to
zero. New public construction requires representable nonzero coefficients; loading an older payload
does not make its curve valid for evaluation. Wire encoding still follows protobuf's default-value
rules, including omission of zero fields.

### Unity surrogate layouts

`Vector4`, `Matrix4x4`, `Keyframe` and `BoneWeight` work as roots and contract members
on both protobuf routes. Matrix elements use tags 1–16 in column order (`m00`, `m10`,
`m20`, `m30`, then the next column). Keyframes carry time, value, both tangents, both
weights and `weightedMode` at tags 1–7; obsolete editor tangent modes are outside this
wire shape. Bone weights carry weights 0–3 at tags 1–4 and bone indices 0–3 at tags 5–8.
These layouts match both protobuf-net majors. As with the existing float surrogates,
protobuf omits zero components, so a negative zero reads as positive zero. Nonzero
float bit patterns, including NaN payloads and infinities, retain their bits.

`Resolution` uses tags 1 and 2 for dimensions and tag 3 for rounded whole hertz.
Unity 2022.2 and later also write the exact unsigned numerator and denominator at
tags 4 and 5. When those fields are absent, readers on Unity 2022.2 and later treat
a positive tag 3 as a ratio with denominator 1. On Unity 2021.3, readers use the
whole-hertz value from tag 3.

`Bounds` uses tags 1–3 for the center and tags 4–6 for the size. Unity derives the
size by doubling the extents, so a finite extent above half of `float.MaxValue`
writes an infinite size. In that case only, writers also store the exact extent at
tag 7, 8 or 9 for X, Y or Z; every other `Bounds` payload uses only tags 1–6.
Readers use an extent tag only when that axis's size is infinite, and otherwise
halve the size, so a stale tag kept by a merge cannot override a finite size.
Readers from package 3.7.2 and earlier do not recognize tags 7–9 and read the
infinite size.

### Checking the surrogates took effect

protobuf-net's type model is process-global, and it freezes a type the first time anything
serializes one. If another package (or your own code calling `ProtoBuf.Serializer` directly)
reaches `Vector3` before this package's `Serializer` is first touched, the surrogate for it can no
longer be applied. The type still serializes. It just writes a different byte layout, with no
exception, which is exactly the failure a save file cannot survive.

Ask before you write the first save:

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Core.Serialization;

if (!Serializer.ProtobufSurrogatesReady(out IReadOnlyList<string> refused))
{
    // Write JSON this session rather than protobuf bytes a later build reads differently.
    Debug.LogError($"Protobuf surrogates missing for: {string.Join(", ", refused)}");
}
```

- The method wakes the registration itself, so it is safe to call first thing.
- A refusal **cannot be repaired**: protobuf-net will not re-bind a frozen type. Fix the order
  instead: touch `Serializer` during startup, before anything else serializes.
- `ProtoSerialize` does **not** refuse for an affected type. Refusing would break a game whose
  bytes are self-consistent within one build, and would break every IL2CPP game outright. The
  method reports so you can choose; it never changes the model.
- Under IL2CPP it always reports ready. protobuf-net builds its serializers by reflection, which an
  AOT compiler cannot emit, so these types are encoded by [WallstopProto](#wallstopproto-the-reflection-free-wire-layer-preview)
  there and a refused registration changes nothing you can observe.

### ⚠️ IL2CPP and Code Stripping Warning

**Critical for IL2CPP builds (WebGL, iOS, Android, Consoles):**

Protobuf uses reflection internally to serialize/deserialize types. Unity's IL2CPP managed code stripping may remove types or fields that are only accessed via reflection, causing **silent data loss or runtime crashes** in release builds.

**Common symptoms:**

- `NullReferenceException` or `TypeLoadException` during Protobuf deserialization
- Fields mysteriously have default values after loading (data appears to be lost)
- Works perfectly in Editor/Development builds, fails in Release/IL2CPP builds
- "Type not found" or "Method not found" errors at runtime

### Solution: Create a link.xml file

Unity Helpers supplies its own linker descriptor during player builds when installed through
UPM. The editor build callback resolves the installed package's absolute location and submits
the existing `link.xml`; it creates no project assets. Assets-based installations use Unity's
normal descriptor discovery. A UPM installation with a missing descriptor
stops the build with a reinstall diagnostic.

The descriptor preserves `WallstopStudios.UnityHelpers`, `System.Text.Json`,
`System.Collections.Immutable`, and the two optional protobuf-net assemblies. This retains
private serialization fields and callbacks, and can increase player size. Preservation does
not generate missing closed generic AOT methods or establish support for arbitrary runtime
models. Test the exact collection types and configured models in a stripped Release player.
Consumer contracts in other assemblies still need their own preservation rules. Unity does
not automatically consume package-contained descriptors; see the
[Unity managed stripping manual](https://docs.unity3d.com/2021.3/Documentation/Manual/ManagedCodeStripping.html).

In your `Assets` folder (or any subfolder), create `link.xml` to preserve your Protobuf types:

```xml
<linker>
  <!-- Preserve all your Protobuf-serialized types -->
  <assembly fullname="Assembly-CSharp">
    <!-- Preserve specific types -->
    <type fullname="MyGame.PlayerSave" preserve="all"/>
    <type fullname="MyGame.InventoryData" preserve="all"/>
    <type fullname="MyGame.NetworkMessage" preserve="all"/>

    <!-- Or preserve entire namespace -->
    <namespace fullname="MyGame.SaveData" preserve="all"/>
  </assembly>

  <!-- If using Protobuf types across assemblies -->
  <assembly fullname="MyGame.Shared">
    <namespace fullname="MyGame.Shared.Protocol" preserve="all"/>
  </assembly>

</linker>
```

**Testing checklist (CRITICAL):**

- ✅ **Test every IL2CPP build** - Development builds don't strip code, so issues only appear in Release
- ✅ **Test on actual devices** - WebGL/Mobile stripping can differ from standalone builds
- ✅ **Test full save/load cycle** - Save in one session, load in another to verify persistence
- ✅ **Update link.xml when adding new types** - Every `[ProtoContract]` type needs preservation
- ✅ **Check build logs for stripping warnings** - Unity logs which types/methods are stripped
- ✅ **Test after Unity upgrades** - Stripping behavior can change between Unity versions

**When you might not need link.xml:**

- Only using JSON serialization (source-generated, no reflection)
- Already preserving entire assembly with `preserve="all"`
- Using a custom IL2CPP link file that preserves everything

### Advanced: Preserve only what's needed

Instead of `preserve="all"`, you can be more selective:

```xml
<type fullname="MyGame.PlayerSave">
  <method signature="System.Void .ctor()" preserve="all"/>
  <field name="playerId" />
  <field name="level" />
  <field name="inventory" />
</type>
```

However, this is error-prone. **Start with `preserve="all"` and optimize later if build size is critical.**

**Related documentation:**

- [Unity Manual: Managed Code Stripping](https://docs.unity3d.com/Manual/managed-code-stripping.html)
- [protobuf-net documentation](https://protobuf-net.github.io/protobuf-net/)
- [Unity Discussions: link.xml best practices](https://discussions.unity.com/)

<a id="protobuf-schema-evolution-the-killer-feature"></a>

## Protobuf Schema Evolution: The Killer Feature

**The Problem Protobuf Solves:**

You ship your game with this save format:

<!-- doc-sample: compiles -->

```csharp
using ProtoBuf;

[ProtoContract]
public class PlayerSave
{
    [ProtoMember(1)] public int level;
    [ProtoMember(2)] public string name;
}
```

A month later, you want to add a new feature and change the format:

<!-- doc-sample: compiles -->

```csharp
using ProtoBuf;

[ProtoContract]
public class PlayerSave
{
    [ProtoMember(1)] public int level;
    [ProtoMember(2)] public string name;
    [ProtoMember(3)] public int gold;        // NEW FIELD
    [ProtoMember(4)] public bool isPremium;  // NEW FIELD
}
```

**With JSON or BinaryFormatter:** Players' existing saves break. You must write migration code or wipe their progress.

**With Protobuf:** It just works! Old saves load perfectly with `gold = 0` and `isPremium = false` defaults.

### Real-World Save Game Evolution Example 🟡 Intermediate

**Version 1.0 (Launch):**

```csharp
[ProtoContract]
public class PlayerSave
{
    [ProtoMember(1)] public string playerId;
    [ProtoMember(2)] public int level;
    [ProtoMember(3)] public Vector3DTO position;
}
```

**Version 1.5 (Inventory System Added):**

```csharp
[ProtoContract]
public class PlayerSave
{
    [ProtoMember(1)] public string playerId;
    [ProtoMember(2)] public int level;
    [ProtoMember(3)] public Vector3DTO position;
    [ProtoMember(4)] public List<string> inventory = new();  // NEW: defaults to empty
}
```

**Version 2.0 (Stats Overhaul - level renamed to xp):**

```csharp
[ProtoContract]
public class PlayerSave
{
    [ProtoMember(1)] public string playerId;
    // [ProtoMember(2)] int level - REMOVED, but tag 2 is NEVER reused
    [ProtoMember(3)] public Vector3DTO position;
    [ProtoMember(4)] public List<string> inventory = new();
    [ProtoMember(5)] public int xp;              // NEW: experience points
    [ProtoMember(6)] public int skillPoints;     // NEW: unspent skill points
}
```

**Result:** Players who saved in v1.0 can load their save in v2.0:

- Old `level` value (tag 2) is ignored
- New `xp` and `skillPoints` default to 0
- All existing data (`playerId`, `position`, `inventory`) loads correctly
- **Zero migration code required!**

### Schema Evolution Rules

**✅ Safe Changes (Always Compatible):**

- Add new fields with new tag numbers
- Remove fields (but never reuse their tag numbers)
- Change field names (tags are what matter, not names)
- Add new message types
- Change default values (only affects new saves)

**⚠️ Requires Care:**

- Changing field types (e.g., `int` → `long` works, `int` → `string` doesn't)
- Changing `repeated` to singular or vice versa (usually breaks)
- Renumbering existing tags (breaks everything!)

**❌ Never Do This:**

- Reuse deleted field tag numbers
- Change the meaning of an existing tag
- Remove required fields (avoid `required` entirely - use validation instead)

### Multi-Version Compatibility Pattern 🔴 Advanced

Handle breaking changes across major versions gracefully:

```csharp
[ProtoContract]
public class SaveFile
{
    [ProtoMember(1)] public int version = 3;  // Track your save version

    // Version 1-3 fields
    [ProtoMember(2)] public string playerId;
    [ProtoMember(3)] public Vector3DTO position;

    // Version 2+ fields
    [ProtoMember(10)] public List<string> inventory;

    // Version 3+ fields
    [ProtoMember(20)] public PlayerStats stats;

    public void PostDeserialize()
    {
        if (version < 2)
        {
            // Migrate v1 saves: initialize empty inventory
            inventory ??= new List<string>();
        }

        if (version < 3)
        {
            // Migrate v2 saves: create default stats
            stats ??= new PlayerStats { xp = 0, level = 1 };
        }

        version = 3; // Update to current version
    }
}
```

> ⚠️ **Common Mistake:** Don't put migration logic in the constructor. Use `PostDeserialize()`
> or a dedicated method called after loading. Constructors don't run during deserialization.

### Testing Schema Evolution 🟢 Beginner

**Recommended Testing Pattern:**

```csharp
// 1. Save a file with version N:
var oldSave = new PlayerSave { level = 10, name = "Hero" };
byte[] bytes = Serializer.ProtoSerialize(oldSave);
File.WriteAllBytes("test_v1.save", bytes);

// 2. Update your schema (add new fields)

// 3. Load the old file with new schema:
byte[] oldBytes = File.ReadAllBytes("test_v1.save");
var loaded = Serializer.ProtoDeserialize<PlayerSave>(oldBytes);

// New fields have defaults, old fields are preserved
Assert.AreEqual(10, loaded.level);
Assert.AreEqual("Hero", loaded.name);
Assert.AreEqual(0, loaded.gold);  // New field defaults to 0
```

**Best Practice:** Keep regression test files. Store save files from each version in your test suite.

### Common Save System Patterns

**Pattern 1: Version-Aware Loading** 🟡 Intermediate

```csharp
public SaveFile LoadSave(string path)
{
    byte[] bytes = File.ReadAllBytes(path);
    SaveFile save = Serializer.ProtoDeserialize<SaveFile>(bytes);

    // Perform any version-specific migrations
    save.PostDeserialize();

    return save;
}
```

**Pattern 2: Gradual Migration (preserve old format for rollback)** 🔴 Advanced

```csharp
public class SaveManager
{
    public void SaveGame(PlayerData data)
    {
        var protobuf = ConvertToProtobuf(data);
        byte[] bytes = Serializer.ProtoSerialize(protobuf);

        // Write both formats during transition period
        File.WriteAllBytes("save.dat", bytes);
        Serializer.WriteToJsonFile(data, "save.json.backup");
    }
}
```

**Pattern 3: Automatic Backup Before Save** 🟡 Intermediate

```csharp
public void SaveGame(SaveFile save)
{
    string path = "player.save";
    string backup = $"player.save.backup_{DateTime.Now:yyyyMMdd_HHmmss}";

    // Backup existing save before overwriting
    if (File.Exists(path))
    {
        File.Copy(path, backup);
    }

    byte[] bytes = Serializer.ProtoSerialize(save);
    File.WriteAllBytes(path, bytes);

    // Keep only last 3 backups
    CleanupOldBackups("player.save.backup_*", keepCount: 3);
}
```

### Why This Matters for Live Games

**Without schema evolution (JSON/BinaryFormatter):**

- ❌ Every update risks breaking player saves
- ❌ Must write complex migration code for every version
- ❌ Players lose progress if migration fails
- ❌ Can't roll back broken updates (saves are corrupted)
- ❌ Hotfixes that change save format are terrifying

**With Protobuf schema evolution:**

- ✅ Add features freely without breaking existing saves
- ✅ Graceful degradation (old clients ignore new fields)
- ✅ Can roll back game versions without data loss
- ✅ Hotfixes are safe (just add new optional fields)
- ✅ Reduces QA burden (less migration testing needed)

### Protobuf Compatibility Tips

- Add fields with new numbers; old clients ignore unknown fields; new clients default missing fields.
- Never reuse or renumber existing field tags; reserve removed numbers if needed.
- Avoid changing scalar types on the same number.
- Prefer optional/repeated instead of required.
- Use sensible defaults to minimize payloads.
- **Group field numbers by version** (e.g., v1: 1-10, v2: 11-20, v3: 21-30) for clarity.

---

## Protobuf Polymorphism (Inheritance + Interfaces)

- Abstract base with [ProtoInclude] (recommended)
  - Protobuf-net does not infer subtype graphs unless you tell it. The recommended pattern is to put `[ProtoContract]` on an abstract base and list all concrete subtypes with `[ProtoInclude(tag, typeof(Subtype))]`.
  - Declare your fields/properties as the abstract base so protobuf can deserialize to the correct subtype.

```csharp
using ProtoBuf;

[ProtoContract]
public abstract class Message { }

[ProtoContract]
public sealed class Ping : Message { [ProtoMember(1)] public int id; }

[ProtoContract]
[ProtoInclude(100, typeof(Ping))]
public abstract class MessageBase : Message { }

[ProtoContract]
public sealed class Envelope { [ProtoMember(1)] public MessageBase payload; }

// round-trip works: Envelope.payload will be Ping at runtime
byte[] bytes = Serializer.ProtoSerialize(new Envelope { payload = new Ping { id = 7 } });
Envelope again = Serializer.ProtoDeserialize<Envelope>(bytes);
```

- **Interfaces require a root mapping**: Protobuf cannot deserialize directly to an interface because it needs a concrete root. You have three options:

1. Use an abstract base with `[ProtoInclude]` and declare fields as that base (preferred).

2. Register a mapping from the interface to a concrete root type at startup:

   ```csharp
   Serializer.RegisterProtobufRoot<IMsg, Ping>();
   IMsg msg = Serializer.ProtoDeserialize<IMsg>(bytes);
   ```

3. Specify the concrete type with the overload:

   ```csharp
   IMsg msg = Serializer.ProtoDeserialize<IMsg>(bytes, typeof(Ping));
   ```

### Random System Example

All PRNGs derive from `AbstractRandom`. Each generator declares its own place in that hierarchy with
[`[WProtoSubtype]`](#declaring-the-subtype-from-the-subtype), so adding one never edits the base.
`AbstractRandom` still carries the
matching `[ProtoInclude]` list because protobuf-net resolves a subtype only from the base's own
attributes. Use this pattern in your models:

```csharp
[ProtoContract]
public class RNGHolder { [ProtoMember(1)] public AbstractRandom rng; }

// Serialize any implementation without surprises
RNGHolder holder = new RNGHolder { rng = new PcgRandom(seed: 123) };
byte[] buf = Serializer.ProtoSerialize(holder);
RNGHolder rt = Serializer.ProtoDeserialize<RNGHolder>(buf);
```

- If you truly need an `IRandom` field, register a root or pass the concrete type when deserializing:

```csharp
Serializer.RegisterProtobufRoot<IRandom, PcgRandom>();
IRandom r = Serializer.ProtoDeserialize<IRandom>(bytes);
// or
IRandom r2 = Serializer.ProtoDeserialize<IRandom>(bytes, typeof(PcgRandom));
```

### Tag Numbers Are API Surface

Tags in `[ProtoInclude(tag, ...)]` and `[ProtoMember(tag)]` are part of your schema. Add new numbers for new types/fields; never reuse or renumber existing tags once shipped.

## SystemBinary Examples (Legacy/Trusted Only)

```csharp
using WallstopStudios.UnityHelpers.Core.Serialization;

var obj = new SomeSerializableType();
byte[] bin = Serializer.BinarySerialize(obj);
SomeSerializableType roundtrip = Serializer.BinaryDeserialize<SomeSerializableType>(bin);

// Generic
byte[] bin2 = Serializer.Serialize(obj, SerializationType.SystemBinary);
var round2 = Serializer.Deserialize<SomeSerializableType>(bin2, SerializationType.SystemBinary);
```

Watch-outs

- BinaryFormatter is obsolete for modern .NET and unsafe for untrusted input.
- Version changes often break BinaryFormatter payloads; restrict to same-version caches.

Features

- Unity converters for JSON: Vector2/3/4, Color, Matrix4x4, GameObject, Type
- Protobuf (protobuf-net) integration
- LZMA compression utilities
- Pooled buffers/writers to reduce allocations

## Migration

- Replace direct `System.Text.Json.JsonSerializer` calls in app code with `Serializer.JsonSerialize/JsonDeserialize/JsonStringify`, or with `Serializer.Serialize/Deserialize` + `SerializationType.Json` to centralize options and Unity converters.
- Replace any custom protobuf helpers with `Serializer.ProtoSerialize/ProtoDeserialize` or the generic `Serializer.Serialize/Deserialize` APIs. Ensure models are annotated with `[ProtoContract]` and stable `[ProtoMember(n)]` tags.
- For existing binary saves using BinaryFormatter, prefer migrating to Json or Protobuf. If you must keep BinaryFormatter, scope it to trusted, same-version caches only.

## SystemBinary status

- BinaryFormatter (`SerializationType.SystemBinary`) is deprecated but remains functional for trusted/legacy scenarios. Prefer:
  - `SerializationType.Json` (System.Text.Json with Unity-aware converters) for readable, diffable content.
  - `SerializationType.Protobuf` (protobuf-net) for compact, high-performance binary payloads.

## IL2CPP / AOT guidance

System.Text.Json can require extra care under AOT (e.g., IL2CPP):

- Prefer explicit `JsonSerializerOptions` and concrete generic APIs over `object`-based serialization to reduce reflection.
- For your own save and message types, add [`[WJsonContract]`](#generated-json-code), so that `Serializer` reads and writes them without reflection.
- If you rely on many custom converters, ensure they are referenced by code so the linker doesn't strip them. The UnityHelpers converters are referenced via options by default.
- Avoid deserializing `System.Type` from untrusted input (see `TypeConverter`); this is intended for trusted configs/tools.

JSON `Type` values can recover a stored constructed generic name after an assembly move when each
component type still has one matching full name in loaded assemblies. Missing or ambiguous
components resolve to null. Saving the recovered value writes its current assembly-qualified name.

### Generic containers get their converters generated

A `JsonConverterFactory` builds the converter for a generic type reflectively:

```csharp
Type closed = typeof(SomeConverter<,>).MakeGenericType(arguments);
return (JsonConverter)Activator.CreateInstance(closed);
```

IL2CPP compiles a generic closure only when something references it, and reference types share one
compiled body while **value types do not**. So `Deque<TheirStruct>` in a player has no
`DequeConverter<TheirStruct>` to construct, and the first save throws:

```text
System.ExecutionEngineException : Attempting to call method
'...DequeConverter`1[[TheirStruct]]::.ctor' for which no ahead of time (AOT) code was generated.
```

Nothing is required of you. The source generator finds every closed construction your assemblies
write, constructs the matching converter there, and hands it to `WJsonConverterRegistry`; each
factory asks that registry before it reaches for reflection. `Deque<TheirStruct>`,
`SerializableDictionary<string, TheirEnum>` and `Range<float>` all work in a player. Define
`WALLSTOP_DISABLE_GENERATED_JSON_CONVERTERS` to turn the declarations off if your build never
serializes one of these to JSON and you would rather not compile the closures.

Three boundaries are worth knowing:

- **An assembly that does not reference `System.Text.Json` gets no registrations.** The registration
  names a `JsonConverter`, so emitting one there would be `CS0012` in generated code. This is the
  default for a Unity assembly definition using `overrideReferences`, where every precompiled DLL is
  listed by hand; add `System.Text.Json.dll` to that assembly's `precompiledReferences` if it
  serializes package generics to JSON in a player.
- **This covers the package's own generic types, not System.Text.Json's reflective handling of
  yours.** A plain `struct` of your own with no converter still reaches
  `ObjectDefaultConverter<T>`, which System.Text.Json also builds with `MakeGenericType`. Give such a
  type [`[WJsonContract]`](#generated-json-code) or its own converter, or serialize it with
  WallstopProto, which generates a formatter per closure for exactly this reason.
- **In Unity 2021.3 IL2CPP players, keep the [preset contracts](#read-only-data-in-fast-mode).**
  `Serializer` provides constructor and member metadata for geometry, the built-in managed
  generators, `RandomState`, `Attribute` and `AttributeModification`. A custom resolver or
  direct call to System.Text.Json can still require constructor converters that the player
  did not compile.

Registering the container's converter is necessary but not sufficient on its own. A converter that
delegates to `JsonSerializer.Deserialize<List<T>>` makes System.Text.Json resolve that list through
its own factory, which throws on `ListOfTConverter<List<sbyte>, sbyte>::.ctor` in a 2021.3 IL2CPP
standalone player. The package's collection converters read and write elements one at a time, which
asks only for `T`'s converter: a built-in for every primitive and enum, and a registered instance for
anything declared. Custom collection converters should follow the same pattern.

## WallstopProto: the reflection-free wire layer (preview)

Enum scalar formatters use bounded value copies and validate their underlying width and signedness
before use. These checks do not affect the protobuf bytes of any of the eight integer underlyings,
including undefined enum values and negative values. Reads and writes do not use unchecked memory-access helpers.

`WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto` is a protobuf implementation
that does no runtime reflection, so it AOT-compiles cleanly under IL2CPP where
protobuf-net's model builder cannot. `Serializer` routes through it **per annotated type** when
`WALLSTOP_PROTO` is defined (see [Serving through `Serializer`](#serving-through-serializer)) and the
wire layer is public and usable today either way. It is public **for your code, not just this
package's**: a game annotates its own types and gets the same treatment.

The reader and writer are `ref struct`s over spans. Caller-owned output can avoid allocations after
registration and buffer setup; deserialization still allocates returned strings and object graphs.
Finite shared read limits also allocate accounting state. Checked wire operations report success;
malformed input and insufficient output latch the reader or writer so later operations refuse to
continue. All `TryReadMessage` formatter overloads also latch the parent reader and clear their
output if the nested formatter throws, then rethrow the original exception. Catching that exception
inside an outer formatter cannot turn the failed message into a successful facade read; merge
formatters and the fallback for formatters without merge support follow the same rule.
A clean end of input from `TryReadTag` is not malformed:

```csharp
using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

byte[] buffer = new byte[64];
WProtoWriter writer = new(buffer);
writer.TryWriteTag(1, WProtoWireType.Varint);
writer.TryWriteInt32(health);
writer.TryWriteTag(2, WProtoWireType.LengthDelimited);
writer.TryWriteString(playerName);

if (writer.Faulted)
{
    // A write was refused: out of room, or a bad field number. Nothing partial was
    // emitted, and every later write is refused too.
}

WProtoReader reader = new(writer.Written);
while (reader.TryReadTag(out int fieldNumber, out int wireType))
{
    switch (fieldNumber)
    {
        case 1:
            reader.TryReadInt32(out health);
            break;
        case 2:
            reader.TryReadString(out playerName);
            break;
        default:
            // Fields a newer build wrote are stepped over exactly, not guessed at.
            reader.TrySkipField(fieldNumber, wireType);
            break;
    }
}
```

Sub-messages are length-prefixed, so their size has to be known before the payload is written.
`WProtoSizes` measures without allocating a scratch buffer:

```csharp
int payloadSize =
    WProtoSizes.TagSize(1) + WProtoSizes.Int32Size(health) + WProtoSizes.StringSize(playerName);
```

### Annotating your own contracts

> **`[ProtoContract]` is not read.** WallstopProto has its own attributes and only its own attributes.
> A type annotated for protobuf-net keeps being served by protobuf-net; it does **not** get a
> generated formatter, and it will not be AOT-safe under IL2CPP. Moving a contract across means
> adding `[WProtoContract]` beside `[ProtoContract]` and `[WProtoMember(n)]` beside each
> `[ProtoMember(n)]`, with the same field numbers.
>
> This is deliberate. Reusing protobuf-net's attributes would have made the two serializers
> indistinguishable at the declaration, so a feature protobuf-net supports and this one does not
> (`AsReference`, `DynamicType`, `DataFormat`) would read as supported and silently mean something
> else. Separate attributes make the set of things that round-trip explicit.

Annotate a type and a formatter is generated for it, in your assembly, at your build. Field numbers
are the wire contract; `Name` is not written to the wire at all, and exists so a schema, a
diagnostic, or a payload dump does not change meaning when you rename a C# member:

<!-- doc-sample: compiles -->

```csharp
[WProtoContract(Name = "player_state")]
public sealed partial class PlayerState
{
    [WProtoMember(1, Name = "health")]
    private int _health;

    [WProtoMember(2, Name = "display_name")]
    private string _displayName;

    [WProtoIgnore]
    private Dictionary<string, int> _index;

    [WProtoAfterDeserialization]
    private void RebuildIndex() { /* restore what was not serialized */ }
}
```

Four lifecycle hooks are supported: `[WProtoBeforeSerialization]`, `[WProtoAfterSerialization]`,
`[WProtoBeforeDeserialization]` and `[WProtoAfterDeserialization]`. They may be private: generated
formatters are emitted as a nested type of the contract, which is why the contract must be `partial`.
`[WProtoAfterDeserialization]` runs only after a **successful** read, so a corrupt payload reports
failure instead of handing back an object whose derived state was rebuilt from half-written members.

### The generator

For a plain `netstandard2.1` consumer, the generator supplies `ModuleInitializerAttribute` if the
target framework does not expose an accessible definition. An internal polyfill in another library
does not prevent generation of a local one. Existing source, public, and friend-assembly definitions
are reused. The generated registrar therefore compiles without a consumer polyfill.
A test double derived from a `[WProtoContract]` base can carry
`[WProtoNotSerialized]` when it never reaches the serializer. `WPROTO001` and `WPROTO011`
point inherited-only subclasses to this opt-out; see
[A subclass that is not serialized](#a-subclass-that-is-not-serialized).

A plain `netstandard2.1` project with the needed platform-neutral dependencies can link
`Core/Random/*.cs`, `Core/Serialization/WallstopProto/*.cs`, and
`ProtobufUnitySurrogates.cs` without Unity-only shims.
Outside Unity, `UnityRandom` and the Unity bootstrap are absent. The Unity noise-map method on
`IRandom` and `AbstractRandom` is absent because its signature uses `UnityEngine.Vector2`;
`PerlinNoise` itself remains available. The surrogate source keeps its platform-neutral
FastVector, Parabola, ImmutableBitSet, and collection wrappers, while Unity type surrogates and
registrations are present only when `UNITY_5_3_OR_NEWER` is defined. Unity builds keep the
`UnityRandom` subtype tag at 105 and the same startup registration. A source project that also
links other Unity-dependent helpers, `Serializer.cs`, or Unity JSON converters still needs Unity
assemblies or its own compatibility types for those APIs.

The package ships a Roslyn source generator as a `RoslynAnalyzer`-labelled asset, so it runs on
**your** assemblies as well as its own, including `Assembly-CSharp`. Nothing needs installing and
nothing needs registering: a `[WProtoContract]` in your code gets a nested `WProtoFormatter` and an
entry in a generated registrar that runs at `RuntimeInitializeLoadType.BeforeSceneLoad`.

Supported member types include scalar values, enums, nested contracts, nullable values, collections,
maps, surrogates, and a generic contract's closed type parameters. An unsupported shape is a **build
error naming the type, the member and the remedy**, never a silent skip: a contract that quietly got
no formatter would surface as an exception from the first save in a shipped player:

| Code        | Meaning                                                                                 |
| ----------- | --------------------------------------------------------------------------------------- |
| `WPROTO001` | The contract, or a type enclosing it, is not `partial`                                  |
| `WPROTO002` | Two members claim the same field number                                                 |
| `WPROTO003` | A member's type is not supported yet                                                    |
| `WPROTO004` | A field number is outside 1-536,870,911, or inside the reserved 19000-19999             |
| `WPROTO005` | A lifecycle hook sits on a type with no `[WProtoContract]`, so nothing calls it         |
| `WPROTO006` | Two methods carry the same lifecycle attribute                                          |
| `WPROTO008` | A lifecycle hook is static, or takes parameters                                         |
| `WPROTO009` | A contract is nested inside a generic type and cannot be registered                     |
| `WPROTO010` | A hook sits on a struct contract, where `in` copies the value and discards mutations    |
| `WPROTO011` | A mutable class without `SkipConstructor` lacks an accessible parameterless constructor |
| `WPROTO050` | A generated constructor cannot call an accessible base constructor without arguments    |

Readonly fields and get-only properties use [immutable construction](#immutable-contracts), with
its construction and inheritance limits.

`WPROTO028` is a **warning** that reports a skip rather than a refusal. It fires when a
closed construction found in your source cannot be named by the generated registrar, most often a
generic contract or a marshalled collection closed over a `private` nested type. Naming one from the
registrar would be `CS0122` in your own build, so it is skipped instead; the warning is there because
the skip is otherwise invisible until that type is serialized in a shipped player. Widen the offending
type to `internal`, or register the formatter yourself from code that can name it.

Automatic built-in tuple discovery skips inaccessible two- and three-element `ValueTuple` closures
used only as local implementation details. Such tuples still report `WPROTO028` when they are
serialized members or roots passed to the protobuf serialization APIs. The scan also follows exact
source method calls, generic substitutions, explicit `typeof(...)` concrete deserialization operands,
and parameters captured by nested local functions or
lambdas, including transitive source wrappers. It tracks the serialized type and value parameters;
unused parameters do not make an unrelated private tuple a serialization root. This is bounded source
provenance: it does not inspect opaque external method bodies, follow object-typed local aliases, or
resolve virtual dispatch and arbitrary delegate invocation. Tuple discovery does not affect
the diagnostics for explicit root-marshal registrations, custom formatters, or JSON converter
registrations.

`WPROTO033` warns when a contract declaring `SkipConstructor` has a field that is initialized where
it is declared and is not a `[WProtoMember]` (**including one inherited from a base type**), because
an uninitialized allocation zeroes the whole object rather than just the contract's own half. `SkipConstructor` asks protobuf-net to allocate the
instance **uninitialized**: no constructor runs, so no field initializer runs either, and a field the
wire does not carry cannot be restored; it arrives at its type's default on every deserialized
instance. A scratch buffer is the usual case, and the usual fix is to allocate it where it is used
rather than where it is declared. Putting it on the wire works too. A
`[WProtoAfterDeserialization]` hook works only when every reader runs it, which is what `WPROTO034`
is about. Suppress `WPROTO033` at the declaration when the default really is a valid value.

An inherited field is reported against every contract that declares `SkipConstructor` under it, and
names the declaring type (`Machinery._scratch` rather than `_scratch`) so the one field is
findable from each. That multiplicity is not noise: each of those contracts really does hand back an
instance whose buffer is `null`, and allocating it where it is used fixes all of them at once.

`WPROTO034` warns when a lifecycle hook is declared on a **subtype** of a polymorphic chain,
however that chain was declared.
A reader invokes the callbacks of the type that owns the wire shape (the root), and the three
readers this package has to satisfy do not agree beyond that point:

| Hook placement           | WallstopProto               | protobuf-net 2.4.9          | protobuf-net 3.2.56 |
| ------------------------ | --------------------------- | --------------------------- | ------------------- |
| On the root of the chain | runs once                   | runs once                   | runs once           |
| On a subtype             | runs, innermost level first | runs, outermost level first | **never runs**      |
| On a type with no chain  | runs once                   | runs once                   | runs once           |

So a hook on a subtype is silently dead wherever protobuf-net 3 serves the type (a
`WALLSTOP_PROTO`-off build, or anything `Serializer` reaches reflectively), and where it does run,
it runs in the opposite order under the two readers that run it. Declare the hook on the root and
have it call a `protected virtual` method the subtype overrides; that runs once, in one order,
everywhere. `AbstractRandom` is the worked example: the after-deserialization work `DotNetRandom`
needs is declared on `AbstractRandom` and dispatched through `OnAfterDeserialization`. Suppress
`WPROTO034` at the declaration when the hook only repeats work every other path already does.

`WPROTO043` fires when a member takes a field number, or a name, that the contract reserved, and
`WPROTO046` is the same refusal for an **enum member** taking a value or a name the enum reserved.
See [Retiring a member](#retiring-a-member) and
[Retiring an enum member](#retiring-an-enum-member).

`WPROTO044` fires when an implicit subclass derives from a contract in **another assembly** whose
formatter has no generated extension body. Rebuild that assembly with the current generator;
immutable bases still require composition. An intermediate `[WProtoNotSerialized]` stops this
ancestor lookup, so its unannotated descendants do not receive `WPROTO044`, including across
assembly boundaries. Explicit contradictory declarations still report `WPROTO045`. See
[Extending a hierarchy across assemblies](#extending-a-hierarchy-across-assemblies).
`WPROTO045` fires when the `[WProtoNotSerialized]` opt-out sits beside a declaration that says the
opposite; and `WPROTO047` **warns** when a type inherits its contract and declares `[WProtoMember]`
of its own without saying so. See
[A subclass that is not serialized](#a-subclass-that-is-not-serialized).

`WPROTO039`, `WPROTO040`, `WPROTO041` and `WPROTO042` are specific to declaring a subtype **from
the subtype** with `[WProtoSubtype]`. `WPROTO039` fires when two subtypes of one base claim
the same field number, whichever end each was declared from, and names both types and the number.
`WPROTO040` fires when a declaration cannot be honoured at all: it names a base that is not the
annotated type's immediate serialized base, a generic type, an external base whose formatter cannot
supply a complete replacement chain, or a field number outside the legal range or already spent
by the base. `WPROTO041` fires when a declaration omits its field number and the
assembly's manifest has no entry for it, and it is **the one diagnostic whose severity depends on
the compilation**: a warning where `UNITY_EDITOR` is defined, an error where it is not.
`WPROTO042` fires when a manifest entry cannot be read -- two numbers for one subtype, one number
for two subtypes, a number that is retired, or one outside the legal range. All four are described
with the feature under [Polymorphism](#polymorphism).

`WPROTO041`'s split severity is what makes the numberless form work at all. The assignment tool
finds declarations through `TypeCache`, which only indexes types in assemblies that **compiled**, so
an error in the editor would fail the assembly, make the new type exist nowhere, and hide it from
the one tool that can number it. As a
warning the assembly compiles, the editor assigns the number on the next reload, and the number
that reaches a player is still never a guess: a compilation without `UNITY_EDITOR` gets the error,
and `WProtoSubtypeTagBuildGate` refuses the player build separately, naming the types.

`WPROTO031` warns when two assemblies declare different roots for the same type. It reports both
roots and both assemblies, including conflicts that exist entirely between referenced packages.
Generated registrars run in Unity's unordered startup phase, so leaving the conflict unresolved
makes assembly load order choose the adapter and wire shape. Remove one declaration. A
`Serializer.RegisterProtobufRoot` claim fixes protobuf-net's root choice but cannot repair which
WallstopProto adapter an unordered registrar replaced.

There are also two **informational migration diagnostics**. `WPROTO030` marks a protobuf-net contract
that has no `[WProtoContract]`, because that type has no generated formatter and, unless served
another way, follows the reflective fallback path that does not work under IL2CPP. It is
informational so upgrading the package does not break an existing consumer or a warnings-as-errors
build.

It recognizes three contract shapes, and its message always names the one that matched, so a
consumer who disagrees knows exactly what to suppress and why:

| Shape                                             | Also requires                                                                                      |
| ------------------------------------------------- | -------------------------------------------------------------------------------------------------- |
| `[ProtoBuf.ProtoContract]`                        | Nothing. It is protobuf-net's own attribute.                                                       |
| A `ProtoContractAttribute` in any other namespace | That same namespace declares an attribute named `ProtoMemberAttribute`.                            |
| `[DataContract]`                                  | At least one `[DataMember(Order = n)]` member **and** a protobuf-net reference on the compilation. |

The second row is protobuf-net vendored under a renamed namespace, which is what a project does when
it has to avoid an assembly conflict. A rename moves the namespace and keeps the whole vocabulary, so
the attribute pair is the evidence; a lone type that happens to share the name is not.

The third row is deliberately conservative, because `[DataContract]` is equally
`DataContractSerializer`'s, `DataContractJsonSerializer`'s and WCF's attribute. Both discriminators
must hold before it counts: protobuf-net requires an explicit `Order` because that is the field
number, while WCF does not use it for wire identity and most WCF contracts omit it. A project that
uses `[DataContract]` for WCF and never references protobuf-net stays silent.

In Unity, promote it to a warning in `Assets/Default.ruleset` when you want a migration worklist:

```xml
<?xml version="1.0" encoding="utf-8"?>
<RuleSet Name="Project analyzer rules" ToolsVersion="15.0">
  <Rules AnalyzerId="WallstopStudios.UnityHelpers.Proto.Generator"
    RuleNamespace="WallstopStudios.UnityHelpers.Proto.Generator">
    <Rule Id="WPROTO030" Action="Warning" />
    <Rule Id="WPROTO048" Action="Warning" />
  </Rules>
</RuleSet>
```

An IDE or standalone .NET build can set
`dotnet_diagnostic.WPROTO030.severity = warning` in `.editorconfig` instead. Add `[WProtoContract]`
and matching `[WProtoMember]` field numbers to port the type. If a contract is deliberately served
through a surrogate, root marshal, or hand-written formatter, suppress `WPROTO030` around its
declaration -- the `[ProtoContract]`, the vendored equivalent, or the `[DataContract]`, whichever the
message named.

#### Migrating runtime model registrations

`WPROTO048` identifies calls to protobuf-net's `RuntimeTypeModel.Add`, `MetaType.Add`,
`MetaType.AddSubType` and `MetaType.SetSurrogate`. Runtime model changes configure protobuf-net;
they do not configure generated WallstopProto formatters. A contract registered only through such
calls has no attribute for `WPROTO030` to find, so this diagnostic reports the registration call
instead. It names the resolved API and available static type references by role: registered type,
subtype, surrogate, or types referenced by a member registration. It recognizes direct `typeof`
arguments and generic `RuntimeTypeModel.Add<T>` type arguments. Aliases, chained calls, conditional
access and model variables are recognized through their resolved symbols;
unrelated methods with the same names remain silent.

| Runtime registration    | Compile-time declaration                                                |
| ----------------------- | ----------------------------------------------------------------------- |
| `RuntimeTypeModel.Add`  | `[WProtoContract]` and numbered `[WProtoMember]` declarations           |
| `MetaType.Add`          | `[WProtoMember]` with the existing field number on the named member     |
| `MetaType.AddSubType`   | `[WProtoInclude]` or `[WProtoSubtype]` with the existing subtype number |
| `MetaType.SetSurrogate` | `[assembly: WProtoSurrogate]` with the same real and surrogate types    |

Carry every existing field number and encoding option across, then verify old payloads and bytes
against the protobuf-net model, including default-value omission. For example, a model built with
`Add(type, false).Add(5, memberName)` can write an `int` at zero because its member has no configured
default to omit. A plain `[WProtoMember(5)]` omits that zero; `[WProtoMember(5, IsRequired = true)]`
preserves the original write behavior. Matching field numbers alone does not prove byte compatibility.

A call that discovers its target at runtime is still reported,
but the diagnostic cannot list types supplied by reflection, configuration or another assembly.
Inventory those targets separately and declare each supported shape at compilation. This check
covers the four APIs above in source compiled with the generator; it does not inspect precompiled
registration code or other protobuf-net configuration APIs.

Like `WPROTO030`, `WPROTO048` is informational during the hybrid rollout, so upgrading does not
break a consumer build. Promote it using the ruleset above or
`dotnet_diagnostic.WPROTO048.severity = warning` in `.editorconfig`. Suppress it at an intentional
protobuf-net registration only after the matching WallstopProto shape has been declared separately.
A suppression records that decision; it does not prove that the registered types migrated.

#### Consumer migration acceptance

Before removing your old serializer, record every model your game saves:

- Closed generic types, including every supported identifier or settings-selected type.
- Field numbers, subtype numbers, packing and configured defaults.
- Surrogate pairs, construction behavior and save/load callbacks.
- Readers that must continue to understand new saves during rollback or mixed-client play.

Read real old saves with the new formatter and compare the values that matter to the
game. Write new saves and read them with the old reader where rollback is required.
Include null versus empty strings, nullable zero, missing defaults, repeated subtypes
and custom surrogates. A round trip using only the new writer and reader cannot detect
a contract that changed in the same way on both sides.

Build a release IL2CPP player with your normal managed stripping settings. Check startup
registration and save/load flows in the consumer assembly that owns the models. Editor
success does not establish that your legacy reflection-based registrations survive stripping.

| Model surface                                                                                                 | Migration status                                                                                                                                                                                                                                                                                 |
| ------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Fixed registrations, closed generic targets, numbered members, subtype tags, static surrogate pairs           | Declare these at compile time and verify both required read directions with retained saves.                                                                                                                                                                                                      |
| A finite list of settings-selected identifier types                                                           | Feasible: declare and reference every supported closure in the consumer build. Test each closure; testing `int` does not establish another identifier's encoding.                                                                                                                                |
| Unset scalar defaults and explicit zero defaults                                                              | Preserve the original distinction with `IsRequired` and ordinary omission, respectively. Required nullable/reference members still cannot invent a null value.                                                                                                                                   |
| Custom scalar `ValueMember.DefaultValue` omission policies                                                    | Carry them as `[System.ComponentModel.DefaultValue]` on the matching numbered member. Numeric, boolean, character, string, enum, nullable scalar, decimal, DateTime, TimeSpan, and Guid defaults are supported; verify conversion and omission against your released writer and reader versions. |
| Runtime configuration in a referenced precompiled assembly                                                    | Feasible if its complete model is inventoried and equivalent static declarations or formatters are supplied. `WPROTO048` cannot inspect that assembly's registration code.                                                                                                                       |
| Unbounded types discovered only after the player is built, or field/subtype layouts mutated after compilation | Incompatible with static AOT generation unless the application restricts them to a declared build-time set. Keeping reflection-based model discovery does not supply IL2CPP with the missing generated code.                                                                                     |

`[DefaultValue]` configures write omission. A value equal to that explicit default is absent;
a different value, including zero, is written. Absent fields retain constructor state, so a field
with `[DefaultValue(5)]` and no initializer reads an absent value as zero, just as protobuf-net does.
`IsRequired` overrides omission; null references and nullable values remain absent.

The `(Type, string)` constructor first converts through the declared scalar type at compilation,
then applies protobuf-net's conversion to the member type. This matters for rounding and hexadecimal
integer defaults. Generated writers use resolved constants and value constructors, without runtime
parsing or reflection. Zoned timestamp defaults keep their UTC instant and convert it to the player's
local time zone; fractional ticks and the original conversion policy remain intact. Zoned dates converted
to string defaults initialize once in the player, so serialization does not allocate a formatted string
on each call. A local timestamp outside the representable UTC range reports `WPROTO049`. Enum names, numeric values, and flags combinations are supported. Enum
names used as string defaults require unique enum values; ambiguous aliases, names that differ only in case, and custom enum type
converters report `WPROTO049`. Collections, arbitrary object defaults, invalid conversions, and
unresolved generic omission defaults also report that error instead of silently changing saved bytes.

An explicit NaN omission default reports `WPROTO049` unless `IsRequired` disables omission.
Ordinary NaN payload values remain supported, as do infinity defaults. Keep the consumer's
original route or a formatter with the established policy for that incompatible model, rather than
choosing an oracle backend silently.

#### Contracts that hold other contracts

A `[WProtoMember]` whose type is another contract is written as a nested message, and a contract may
refer to itself, so a linked list or a tree serializes without a hand-written formatter:

```csharp
[WProtoContract]
public sealed partial class Inventory
{
    [WProtoMember(1)]
    public int Gold;

    [WProtoMember(2)]
    public Loadout Equipped;   // another [WProtoContract]
}
```

Five behaviors are worth knowing, because two of them are the opposite of the rule for scalars:

- **A null sub-message is omitted; a present-but-empty one is written** as a key and a zero length,
  the same distinction an empty `string` draws.
- **Repeated sub-message fragments must each contain complete wire fields.** Incomplete fragments cannot repair each other across their boundaries.
- **A sub-message field merges into what the member already holds**, as protobuf requires and
  protobuf-net does. Two occurrences combine (`12 02 08 01` followed by `12 02 10 02` sets both
  members rather than only the second), and so does the **first** occurrence and whatever your
  constructor gave the member: a member seeded to `{A = 9}` plus a payload setting only `B` reads
  back as `{A = 9, B = 2}`. The merge is recursive, reaches a `struct` sub-message, a `Nullable<T>`
  one and one behind a surrogate, and a non-repeated **scalar** carried twice is still last-wins.
  A contract declaring `SkipConstructor` has no seed to merge into **when the formatter created the
  instance itself**: protobuf-net's is never constructed, so its members hold nothing. One a
  parent's constructor supplied is a real instance the oracle holds too, and its members do merge.
- **A struct sub-message is always written**, even when every member equals its default. protobuf-net
  does the same, and matching it is what keeps saved data readable.
- **Every lifecycle hook still runs exactly once per serialization**, however deep the value sits, so
  a `[WProtoBeforeSerialization]` hook that rents pooled scratch releases it exactly once.
- **The measure pass carries each nested payload size into the write pass.** The writer reserves the
  final varint-prefix width before writing a large sub-message, so it does not move that payload once
  per enclosing level. A directly constructed `WProtoWriter` has no size plan and keeps the canonical
  back-patch path. Closing always recomputes the actual length, so a size hint can change cost but not
  wire bytes.
- **`IsRequired` does not make a null appear.** It forces a value equal to its default onto the wire:
  a `0` int, a `default` struct sub-message, but a `null` string, `byte[]` or message reference is
  still absent, which is what protobuf-net does.

Nesting is bounded at `WProtoReader.MaxNestingDepth` (64) when writing and measuring as well as when
reading. A graph deeper than that (in practice, one containing a cycle) throws an
`InvalidOperationException` naming the type, because a cyclic message has no finite encoded size and
the alternative is a stack overflow, which cannot be caught.

#### Collections

A `[WProtoMember]` may be an array or a collection, and it becomes a **repeated field**: a run of
same-numbered fields on the wire rather than one value:

```csharp
[WProtoContract]
public sealed partial class Inventory
{
    [WProtoMember(1)]
    public int[] ItemIds;

    [WProtoMember(2)]
    public List<string> Tags;

    [WProtoMember(3)]
    public HashSet<int> UnlockedRecipes;

    [WProtoMember(4, OverwriteList = true)]
    public List<Loadout> Loadouts;   // replaced on read instead of appended to
}
```

**What is accepted.** A single-dimension array; the standard-library collections in the table below;
or any type that implements `ICollection<T>` exactly once, has a public parameterless constructor,
and has a public `Add(T)`: `List<T>`, `HashSet<T>`, `SortedSet<T>`, `Collection<T>`,
`ObservableCollection<T>` and your own types. The element may be any scalar shape, an enum, a
`byte[]`, `DateTime`, `TimeSpan`, `Guid`, `decimal`, or another `[WProtoContract]`.

| Declared member type                                                                         | Notes                                                                     |
| -------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------- |
| `T[]`, `List<T>`, `HashSet<T>`, `SortedSet<T>`, `Collection<T>`, your own                    | Filled in place through `Add`                                             |
| `LinkedList<T>`                                                                              | Filled through `AddLast`; its `ICollection<T>.Add` is explicit            |
| `Queue<T>`                                                                                   | Filled through `Enqueue`; front-to-back order round-trips                 |
| `Stack<T>`                                                                                   | Written top-first and pushed back in reverse, so a round trip is faithful |
| `ReadOnlyCollection<T>`                                                                      | Accumulated into a list and constructed once                              |
| `IList<T>`, `ICollection<T>`, `IEnumerable<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>` | Read back as a `List<T>`                                                  |
| `ISet<T>`, `IReadOnlySet<T>`                                                                 | Read back as a `HashSet<T>`                                               |

**Which type an interface member holds afterwards is part of the contract**, not an implementation
detail: your code runs against whatever is there after a load. The choices above are protobuf-net's,
so a contract migrating from it keeps working unchanged.

**Your own collection interface is refused**, with a build error naming the member. There is no
implementation the generator could pick; protobuf-net guesses `List<T>` and throws
`InvalidCastException` when it hands the result back. Declare the member as a concrete type.

**Nested and jagged collections work**: `int[][]`, `List<int[]>`, `List<List<int>>`, `int[][][]`,
`HashSet<int>[]`, `List<Dictionary<string, int>>` and
`Dictionary<string, List<int>>` all serialize, nested as deeply as the reader can read them back
(64 levels; see below). `repeated repeated` has no protobuf spelling, so each
inner collection is encoded as a wrapper message holding it at field 1, exactly the
`message Wrapper { repeated T values = 1; }` idiom `protoc` generates for the equivalent schema.
Nothing is asked of you: declare the member and it works.

> **These members do not round-trip through protobuf-net.** It refuses every nested shape at write,
> on both 2.4.9 and 3.2.56 (`Nested or jagged lists, arrays and maps are not supported`), so no
> payload of this shape exists anywhere for either side to read. This is the one place WallstopProto
> is deliberately a superset rather than a match. If a contract must stay readable by protobuf-net,
> wrap the inner collection in a `[WProtoContract]` of its own and make the member a collection of
> that instead.

`byte[][]` and `List<byte[]>` are not nested collections and never were: a `byte[]` is a single
length-delimited value rather than a repeated field, so they are ordinary repeated members and their
bytes are unchanged.

**Rectangular arrays work too**: `int[,]`, `int[,,]`, `string[,]`, a grid of contracts, and a
rectangular array in any position a collection can occupy (`List<int[,]>`,
`Dictionary<string, int[,]>`, `int[][,]`, `int[,][]`). This one needs more than a wrapper around its
run, because its elements cannot say what shape they came from: six values are a two-by-three or a
three-by-two, and nothing in a repeated field distinguishes them. So the wrapper carries a dimension
header beside them:
`message Rect { repeated int32 dims = 1; repeated T values = 2; }`, with the elements in row-major
order. `new int[0, 5]` keeps its shape, which is why the header is written even when the run is
empty.

> **A payload whose header disagrees with its elements is refused, not repaired.** Dimensions are a
> capacity claim rather than a length prefix: `[46341, 46341]` costs six bytes and would ask for
> 8 GB. The product of the dimensions must equal the number of elements actually delivered, so an
> allocation is always backed one-for-one by data the sender paid for in bytes. A rank the member
> does not have, a negative dimension, or a run that outruns its header is refused the same way.

One refusal remains, and it is not a nested-collection gap: a chain of collections nested more than
**64** deep is a build error (`WPROTO032`). Each level is a real sub-message, and the reader refuses
to read past 64 levels of nesting, so a deeper member could be written and never read back.

An array created with `Array.CreateInstance` and a non-zero lower bound is refused when written. The
header carries lengths, reading rebuilds the array with `new T[a, b]`, and every index would come
back shifted; a refusal beats handing your data back under different indices.

**An empty inner collection survives a round trip; an empty outer one does not.** That looks like an
inconsistency and is the opposite. A top-level repeated field that is absent and one that is empty
are the same bytes, so an empty outer collection cannot be told from a missing one, but an inner
collection has a wrapper message on the wire saying it was there, so `{{1}, {}, {2}}` comes back
with its empty middle intact.

A `null` inner collection follows the rule for its position, which differs. As a repeated **element**
it is refused: a run has no encoding for an absent value, exactly as for any null element. As a map
**value** it is omitted and reads back as `null`, exactly as a null message value does, because a map
entry has a field to leave out.

**A collection may be a `struct`.** Nothing about `ICollection<T>` requires a class, and an inline or
pooled buffer is a good reason to make one a value type. A struct collection is never null-checked
and is assigned back to its member after reading, because everything in between operated on a copy.
Iteration binds to your concrete enumerator, so a struct collection is not boxed on the write path.

**Five behaviors are worth knowing.** All five are protobuf-net's, and three of them are the
opposite of the rule for a plain member:

- **Every element is written**, including one equal to its type's default. A member holding `0` is
  omitted; an element holding `0` is not, because dropping it would shorten the collection.
- **Null and empty are the same bytes**; both write nothing. So an empty collection with no
  constructor value behind it **reads back as `null`**. This is a silent data change and it is
  reproduced deliberately, because the alternative is data protobuf-net cannot read.
- **A null element is refused**, with an `InvalidOperationException` naming the contract and the
  member. There is no encoding for an absent value inside a run; writing one would either invent an
  empty value or silently shorten the collection. protobuf-net raises on the same input.
- **Reading appends** to whatever the constructor left in the member. `OverwriteList = true` replaces
  it instead. An **absent** field leaves the constructor's value alone either way; there is nothing
  for an overwrite to be triggered by. For a `Stack<T>` "appends" means the first decoded element
  ends up on top, which is what makes writing top-first and pushing back in reverse round-trip.
- **A run of packable scalars is written packed by default**: one key and one length for the whole
  run instead of a key per element, which roughly halves a repeated `int`. Set
  `[WProtoMember(2, IsPacked = false)]` on an array or collection to write one field key per element,
  matching protobuf-net's default repeated encoding. This also applies to generic scalar runs and
  enum runs. Readers accept packed, unpacked, and mixed runs regardless of the write setting, so
  existing payloads remain readable. The generated proto3 schema includes `[packed = false]` for
  eligible members with the opt-out. Strings, messages, and chars retain their existing unpacked
  encoding; scalar members, maps, and the contents of nested collection wrappers are unaffected.

For example, an `int[]` member at field 2 containing `{3, 1, 4, 0, 2}` writes
`12 05 03 01 04 00 02` by default and `10 03 10 01 10 04 10 00 10 02` with `IsPacked = false`.
The values are identical after reading; byte hashes differ between these encodings. Select the
write policy when matching a legacy payload's repeated-field bytes matters.

**Reading a packed run allocates the collection once.** The run's length prefix already says how
many elements follow, so the generated reader sizes its destination up front instead of doubling it
and leaving each previous buffer to the collector. An **unpacked** run, which is what
protobuf-net writes, is a sequence of separate fields whose length
is not knowable until it ends, so its destination grows as it reads.

Polymorphic collection members wait until the final subtype is known before appending constructor
values. When that destination is a `List<T>` with no seed, or `OverwriteList` replaces the seed,
the reader transfers its decoded list directly instead of allocating and filling another list.
Concrete `List<T>` constructor members retain their identity and entries; appending reserves space once for
the observed elements. Include tags may arrive before or after the collection. Absent fields retain
constructor values, while present empty packed runs still produce an empty replacement list.

**A capacity is not sized from the payload at all.** The wrappers for `Deque`, `SparseSet` and the
bit sets carry a capacity, and a capacity, unlike a length prefix, has nothing behind it: six
bytes can claim `int.MaxValue`, which would ask for 8 GB. `SerializationCapacityLimits` bounds it,
clamping where the structure grows on demand and refusing where the capacity decides behavior.
The ceiling is the larger of `SerializationCapacityLimits.MaximumRestoredCapacity` (1,048,576 by
default) and the number of elements actually delivered. Raise the configured limit once at startup
if your saves need a larger capacity than either permits.

`SparseSet` binary restoration validates every stored element before allocating the set. Negative
IDs, `int.MaxValue`, and IDs outside a stated positive capacity refuse the whole payload instead
of silently dropping elements. When capacity is omitted or nonpositive, restoration infers the
smallest universe containing the elements, subject to the capacity budget. Duplicate IDs keep
their first occurrence without enlarging the universe. Generated and legacy binary paths use
the same validation; `TryProtoDeserialize` returns false on refusal.

The explicit-type `ProtoDeserialize` overload uses the same wrapper rules for serializable sets
and dictionaries, `Deque`, `CyclicBuffer`, and `SparseSet`. Keep the collection's concrete type as
the generic argument for generated IL2CPP reads. Requests returning `object` use the legacy
runtime-type path for generic collections; `SparseSet` also supports that request through its
generated reader.

The same three pieces are public, for a formatter you write yourself:
`WProtoReader.CountPackedElements(wireType)` returns the exact element count of a packed run without
consuming it, `WProtoArrayBuilder<T>` collects into an exactly-sized array, and
`WProtoRepeated.Reserve(list, additional)` sizes a `List<T>` in one allocation. All three are hints:
a run with no count behaves exactly as it did.

#### Maps

A dictionary member is written as a protobuf **map**: a repeated _entry message_ with the key at
field 1 and the value at field 2. That is a different shape from a repeated value, which is why a
dictionary does not simply ride the collection path.

| Declared member type                                                                                 | Notes                            |
| ---------------------------------------------------------------------------------------------------- | -------------------------------- |
| `Dictionary<K,V>`, `SortedDictionary<K,V>`, `SortedList<K,V>`, `ConcurrentDictionary<K,V>`, your own | Filled in place                  |
| `IDictionary<K,V>`, `IReadOnlyDictionary<K,V>`                                                       | Read back as a `Dictionary<K,V>` |
| `ReadOnlyDictionary<K,V>`                                                                            | Accumulated and constructed once |

A key may be any integral type, `bool`, `string`, a floating-point type, an enum, or a supported
value-type message. Nullable keys and values use their underlying wire type and retain presence.
A `byte[]` or reference-type message key is refused because it lacks stable round-trip identity.

Map entries follow protobuf-net 3.2.56. Zero enum keys and empty string keys are written.
Default numeric keys, including `float` and `double`, and default `bool` keys are omitted.
A zero `int` or `double` value is omitted, so `{"a": 0}` carries only its key.
Nullable halves use `HasValue` rather than default omission: a present zero is written, and a
null value is absent. For an entry at field 1, key `3` with nullable value `0` writes
`0A 04 08 03 10 00`; a null value writes `0A 02 08 03`. A present default struct value
writes an empty message. Nullable keys must be present; a keyless nullable entry is refused.
Writes also refuse a null key supplied by a custom map implementation.

A missing key or value decodes to that type's protobuf default. A missing string is `""`,
which can serve as a dictionary key. Historical keyless enum entries and explicit zero numeric
keys remain readable. Repeated keys are last-wins, applied through the indexer rather than `Add`.
Repeated message-valued field 2 occurrences inside one entry merge: an occurrence containing
`X` followed by one containing `Y` restores both members, and an empty occurrence preserves
members read earlier. Later scalar fields within that message win. A separate entry with the same
key replaces the earlier message value instead of merging into it. Each value is decoded once per
entry, so its deserialization hooks run once. Both the entry and its value count toward the
reader's nesting limit; malformed values are refused.
Rewriting an older payload can change its bytes and hash while preserving its map contents.

Both protobuf-net majors retain zero enum keys. For enum-keyed maps with `double` values,
2.4.9 writes a zero value that 3.2.56 omits. WallstopProto writes the 3.2.56 form and reads both.

**A dictionary may be a `struct`**, on the same terms a collection may: it is never null-checked, and
it is assigned back to its member after reading because everything in between operated on a copy.

##### Protect string keys in saved maps

The legacy protobuf-net reader can decode two damaged keys as the same replacement character
(`U+FFFD`). A read can then succeed with only the last value. Saving that result can overwrite
the only copy of the missing entry.

For an existing model, check the saved bytes **before** calling either protobuf read method.
Use the map field number from the version that wrote the save. Keep the bytes private and
unchanged until the read finishes. If either step fails, preserve the original file.

<!-- doc-sample: compiles -->

```csharp
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Core.Serialization;

[ProtoBuf.ProtoContract]
public sealed class LegacyInventory
{
    private const int CountsField = 1;

    [ProtoBuf.ProtoMember(CountsField)]
    public Dictionary<string, int> Counts;

    public static bool TryRead(byte[] saved, out LegacyInventory value)
    {
        if (!ProtoMapValidation.HasValidStringKeys(saved, CountsField))
        {
            value = null;
            return false;
        }

        return Serializer.TryProtoDeserialize(saved, out value);
    }
}
```

- `HasValidStringKeys` checks every encoded key, including repeated keys. Values stay opaque.
  For a `Dictionary<string, string>`, use
  `ProtoMapValidation.HasValidStringKeysAndValues(saved, fieldNumber: 1)` to check both.
- Both checks require the map field by default. An empty map can be absent on the wire.
  Pass `allowMissingMap: true` only if the saved schema allows that. This also accepts a
  zero-byte message. A null array always fails. Distinguish a missing or unreadable file from
  an empty message before decoding.
- Each call scans one root message for one map. It expects length-delimited entries with key
  field 1 and value field 2. A missing string inside an entry keeps its empty default.
  Group-encoded entries, invalid framing and malformed UTF-8 in selected text fail the check.
  Other fields can carry binary data. The check cannot verify the field choice, nested messages,
  file completeness or game state. The selected reader must still support the model on the target.

Before changing readers, verify the wire layout used by each released writer. Run the map
check above on the same bytes you will read. A generated reader can skip a group-encoded map
as an unknown field. If a key uses the wrong wire type, it can skip the key and use the empty
string instead. Either read can succeed with missing or changed data.

Once the layout matches, make the model `partial` and add the WallstopProto attributes.
Keep every field number and type. This example keeps the protobuf-net attributes for a
[build with both readers](#serving-through-serializer).

<!-- doc-sample: compiles -->

```csharp
using System;
using System.Collections.Generic;
using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

[ProtoBuf.ProtoContract]
[WProtoContract]
public sealed partial class Inventory
{
    [ProtoBuf.ProtoMember(1)]
    [WProtoMember(1)]
    public Dictionary<string, int> Counts;

    public static Inventory Read(ReadOnlySpan<byte> bytes)
    {
        return WProtoFacade.Deserialize<Inventory>(bytes);
    }
}
```

Check that the file read succeeded before turning a byte array into a span. A null array
becomes an empty span. `Inventory.Read` requires a registered formatter. A missing reader throws
`SerializationTypeException`. Invalid UTF-8 in a recognized string key makes this generated
reader throw `SerializationCorruptDataException`. In either case, keep the original file and
stop. Retrying a failed read with the legacy reader can hide the damage.

1. Check each target with the package version, scripting backend and stripping settings you
   plan to ship. After `BeforeSceneLoad`, check `WProtoFormatterProvider.TryGet<Inventory>(out _)`.
   A custom formatter can replace the generated one, so test the actual load path too.
2. Put these two damaged entries in a `byte[]` named `sample`, using the hex bytes
   `0A 05 0A 01 FF 10 01 0A 05 0A 01 FE 10 02`. The legacy example must reject them
   before decoding. With the generated reader,
   `Serializer.TryProtoDeserialize(sample, out Inventory value)` must return `false` and set
   `value` to `null`. A valid `U+FFFD` key (`EF BF BD`) must survive. A repeated valid key keeps
   the last value. Check UTF-8 only in text fields. Byte arrays and unknown fields can carry
   binary data.
3. Load copies of saves from each supported writer version. Check the expected keys and values.
   Write to a temporary file and reopen it with every reader that must still work. If a reader
   cannot load the copy or any required data changes, keep the original and defer migration.

#### Polymorphism

A member typed as a base round-trips as the concrete subtype once the relationship is declared. It
may be declared from either end -- `[WProtoInclude(tag, typeof(Subtype))]` on the base, or
[`[WProtoSubtype(typeof(Base), tag)]`](#declaring-the-subtype-from-the-subtype) on the subtype -- and
the two produce identical bytes:

```csharp
[WProtoContract]
[WProtoInclude(100, typeof(Melee))]
[WProtoInclude(101, typeof(Ranged))]
public abstract partial class Weapon
{
    [WProtoMember(1)]
    public int Durability;
}

[WProtoContract]
public partial class Melee : Weapon
{
    [WProtoMember(1)]     // the subtype has its own tag space
    public int Reach;
}
```

Dispatch is a chain of type tests over the declared subtypes; static code IL2CPP compiles like any
other, with no reflection and no `MakeGenericType`.

**Four things are worth knowing, and the first is the one that surprises:**

- **The include is written first, before the base's own members**, whatever its tag number. Every
  other member obeys ascending field order; includes do not.
- **An include names a _direct_ subtype.** A grandchild is declared on the type it actually derives
  from, not on the root; protobuf-net refuses the other arrangement outright. Each level writes its
  own include and then its own members, so a three-level hierarchy nests naturally.
- **An all-default subtype still writes its include** (a tag and a zero length). Dropping it because
  the payload is empty would read the value back as its base type.
- **A subtype nothing declares is refused**, naming the type and both fixes, rather than written
  under its nearest declared ancestor's tag and silently downgraded on read. An unrecognized include
  tag in a _payload_ is the opposite case and is skipped as an ordinary unknown field, so a save from
  a newer build still loads.

An abstract contract must declare at least one subtype (reading it could otherwise never produce an
instance), and a payload for one that names no subtype is malformed rather than an empty base.

**A subtype is written as its base writes it**, whichever type you name at the call site.
`ProtoSerialize<Melee>(melee)` and `ProtoSerialize<Weapon>(melee)` produce the same bytes: the
include holding `Melee`'s members, then `Weapon`'s. That is what protobuf-net does, so payloads move
between the two serializers unchanged.

**Deriving from a contract is the declaration.** A subclass joins its base's chain because it is a
subclass; nothing has to be written down:

<!-- doc-sample: compiles -->

```csharp
[WProtoContract]
public partial class Weapon { [WProtoMember(1)] public int Damage; }

public partial class PlasmaCutter : Weapon { [WProtoMember(1)] public float Charge; }
```

That round-trips as a `PlasmaCutter` through a `Weapon`-typed member, collection or root. The one
thing it needs is a **field number**, because a number is the only type identity protobuf has, and
the editor commits one on the next reload -- see
[Numbering a subtype](#declaring-the-subtype-from-the-subtype). `partial` is required because the
generated formatter is nested inside the type, which is how it reaches private members without
reflection.

An attribute you can forget to write should not decide whether a save works, so a subclass needs
no attribute on the subclass itself. Its subtype number is still required, recorded as an
assembly-level `WProtoSubtypeTag` entry.

##### A subclass that is not serialized

Deriving from a serializable base without wanting the subclass on the wire is an ordinary thing to
do -- a presentation-only variant, a test double, an editor-only subclass. Say so:

```csharp
[WProtoNotSerialized]                       // never reaches the serializer
public sealed class PreviewWeapon : Weapon { public float Charge; }
```

It is a statement about **that type alone**, and it stops the walk: a subclass of an opted-out type
has no serialized ancestor between it and the contract either, so nothing writes it as the contract
and nothing generates for it. Writing it beside a `[WProtoContract]` or a `[WProtoSubtype]` is
`WPROTO045`, because those say the opposite and whichever the generator read first would otherwise
decide.

The opt-out is a promise, not an enforcement. A contract that is neither sealed nor a value type
ends its dispatch chain in a guard refusing any runtime type it does not declare, so if such a value
does reach the serializer it throws rather than being written as its base -- which would lose a
level of type identity from saved data with nothing to report it.

##### Saying it out loud

A subclass that inherits its contract **and declares `[WProtoMember]` of its own** gets `WPROTO047`,
a warning:

> `'PlasmaCutter'` declares `[WProtoMember]` on `'Charge'`, so it has a wire contract of its own, but
> carries no `[WProtoContract]`. This works ... Add `[WProtoContract]` to `'PlasmaCutter'` anyway, so
> a reader can see that its members are on the wire without opening `'Weapon'`.

The code works -- nothing on the wire depends on the attribute -- so this is a warning about
legibility, and it is suppressible. It is gated on the type declaring a member because a subclass
that adds only behaviour is the ordinary reason to derive from anything, and asking every one of
those for an attribute would be noise.

##### Inheritance shapes that still require a change

- **An external base without a generated extension body** is `WPROTO044` for an implicit subtype.
  Rebuild its assembly with the current generator. Immutable bases still require composition;
  explicit declarations receive `WPROTO040` when the external hierarchy cannot supply a complete
  replacement chain. See
  [Extending a hierarchy across assemblies](#extending-a-hierarchy-across-assemblies).
- **A generic base** is left alone entirely. One field number cannot identify a type that is really
  as many types as it has closures, so `WPROTO040` refuses a declaration naming one and no implicit
  include is synthesized. `SerializableDictionary.Cache<T>` is that shape, and every consumer of a
  cache-boxed dictionary writes one.

##### Declaring the subtype from the subtype

`[WProtoSubtype(typeof(Base), tag)]` says the same thing from the other end, so a base does not have
to know its own subtypes and does not have to be edited when one is added:

<!-- doc-sample: compiles -->

```csharp
[WProtoContract]
public abstract partial class Weapon        // no list of subtypes here
{
    [WProtoMember(1)]
    public int Durability;
}

[WProtoContract]
[WProtoSubtype(typeof(Weapon), 100)]
public partial class Melee : Weapon
{
    [WProtoMember(1)]     // the subtype still has its own tag space
    public int Reach;
}

[WProtoContract]
[WProtoSubtype(typeof(Weapon), 101)]
public partial class Ranged : Weapon
{
    [WProtoMember(1)]
    public int Range;
}
```

**This is the same declaration written the other way round, and the bytes are identical.**
`[WProtoSubtype(typeof(Weapon), 100)]` on `Melee` produces exactly what
`[WProtoInclude(100, typeof(Melee))]` on `Weapon` produces, so the form is a source-level choice and
switching one to the other does not touch a saved payload. Everything above applies unchanged: the
include still goes first, an all-default subtype still writes it, and dispatch is still a chain of
static type tests.

**The field number is permanent.** A payload names a subtype by that number and nothing else, so
renumbering one silently deserializes a saved value as a different type. Choose it once, and treat it
the way you treat a `[WProtoMember]` number.

Both forms may be **mixed on one base** -- there is one field-number space per base, whichever end
each entry was declared from, and two subtypes claiming the same number is a build error
(`WPROTO039`) naming both. That is what lets a base that already ships includes take on a new
self-declaring subtype without moving any tag that has already shipped.

##### Letting the tool pick the number

Writing the number still means knowing which numbers the siblings took. Omit it and a committed
manifest supplies it:

```csharp
[WProtoContract]
[WProtoSubtype(typeof(Weapon))]        // no number anywhere in the source
public partial class Thrown : Weapon
{
    [WProtoMember(1)]
    public int Weight;
}
```

The number lives in one committed file per assembly, `WProtoSubtypeTags.cs`:

```csharp
[assembly: WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto.WProtoSubtypeTag(
    "Game.Thrown",
    typeof(Game.Weapon),
    3
)]
```

**You do not have to run anything.** The editor writes that entry itself, after the assembly reload
that first sees a declaration with no number. Adding a subtype is one attribute and a recompile: the
base is not edited, no sibling is read, and nothing is renumbered. In the window before the entry
exists the declaration is `WPROTO041`, a **warning** in the editor -- the assembly still compiles,
which is what lets the tool see the new type at all -- and nothing is written under a guessed number
in the meantime, because serializing an undeclared subtype throws rather than writing it as its base.

The automatic pass is idempotent: a reload with nothing to do writes no file and triggers no
reimport. It runs only where a number is actually **missing**, never to tidy drift, and never while
the editor is compiling, playing or building. **Tools > Wallstop Studios > Unity Helpers > Assign
WallstopProto Subtype Tags Automatically** toggles it; turning it off leaves the warning, the menu
item and the build gate, so an unnumbered subtype still cannot ship.

**The automatic pass never retires anything.** It discovers declarations through `TypeCache`, which
answers for the editor's own compilation, so a subtype behind `#if !UNITY_EDITOR`, behind a platform
define, or in an assembly that failed to compile is simply absent from it -- and absent looks exactly
like deleted. An entry whose declaration it cannot see therefore **keeps its number**: nothing else
can be handed that number, and the type that still exists in the player keeps its entry. Turning one
into a retirement is the menu item's job, where a human reads the diff before committing it.

Two gates stand between an unnumbered subtype and a player, and neither depends on anybody
remembering the tool. A compilation without `UNITY_EDITOR` -- which is every assembly Unity compiles
into a player -- gets `WPROTO041` as an **error**, and `WProtoSubtypeTagBuildGate`, an
`IPreprocessBuildWithReport`, refuses the build outright and names the types.

**Commit the manifest.** It is the wire contract, exactly as a `[WProtoMember]` number is, and it has
to survive a clean checkout and a different machine. If staging fails, the previous manifest stays
intact. Unsupported `File.Replace` also refuses replacement and preserves the previous manifest. The tool
does not rewrite a manifest with entries that the compiled assembly lacks, for example right after a pull,
or with text that is not an entry, for example a merge conflict marker. It logs an error instead: repair the
file if needed, let Unity compile it, then assign again. A merge can also leave two entries with one
number or two numbers for one subtype. For `WPROTO042`, follow the
[merge recovery steps](#recover-conflicting-subtype-tags) before compiling. In particular, restore
any explicit tag to the value shipped for that base and subtype. Only a subtype with no shipped
assignment for that base can receive a new tag.

The tool enforces these rules when adding, removing and re-adding types.

- **A number is never reassigned.** An entry already in the file keeps its number even when a smaller
  one is free.
- **A removed subtype's number is retired, not freed.** The tool moves it to a
  `[assembly: WProtoRetiredSubtypeTag("Game.Thrown", typeof(Game.Weapon), 3)]` entry. Nothing else may
  take that number, so a payload saved before the deletion cannot come back as some later type.
- **Re-adding the type restores its own number.** The retired entry is matched by name and turned
  back into an assignment.
- **A number you wrote by hand is recorded too.** `[WProtoSubtype(typeof(Weapon), 3)]` gets an
  entry beside the assigned ones, because the declaration is otherwise the only record that 3
  was ever spent -- and it is deleted along with the type that carries it. With the entry, the
  deletion is seen and 3 is retired; without it, the next subtype added is handed 3 and every
  payload written by an older build reads that field back as the wrong type. `[WProtoInclude]`
  is the same declaration written on the base and is covered the same way.

**The subtype half of an entry is a string, not a `typeof`, and that is what makes retirement
possible.** A `typeof` stops compiling the moment the subtype is deleted, and the only cheap repair
-- deleting the line -- silently frees the number for the next subtype added, which is precisely the
reuse retirement exists to forbid. A string keeps the assembly compiling with an entry that names
nothing, so the tool sees the orphan and retires it. The base stays a `typeof` because the base is
never the half that disappears. Names are compared as ordinal strings, so a rename reads as a delete plus
add: it retires the old number and assigns a new one, and shows up as a manifest diff in review
rather than as silent data loss.

The numbers handed out are the smallest free ones, so a tag stays inside protobuf's one- or two-byte
range.

<a id="recover-conflicting-subtype-tags"></a>

**Recover conflicting subtype tags.** The assignment tool reads the last compiled assembly.
Resolve conflicting declarations and manifest entries before asking Unity to compile again.

1. Recover the manifests and explicit declarations from released builds, including player-only
   types. Compare each base, subtype and number with the merged files and existing saves. If
   ownership is uncertain or conflicting mappings both shipped, stop and reconcile the releases
   and saved data before changing the contract.
2. **Restore the released entries in each assembly's manifest before compiling.** Include
   missing entries, even when a subtype has no explicit tag in source. Preserve all retired
   numbers and keep one copy of each assignment. If `Base/A/5` shipped but the merge left
   only an unshipped `Base/A/7`, replace that entry with `Base/A/5`. Leaving A unnumbered
   lets the tool choose a different number on reload.
3. Remove conflicting assignments only if they never shipped. Remove a retirement only when
   it blocks a shipped mapping and you have confirmed that the retired subtype never shipped
   with that number on this base. For example, if `Base/A/5` shipped and a branch retired
   `Base/B/5` before any release used it for B, restore A's 5 and remove the retirement for B's 5.
4. Make explicit `[WProtoSubtype]` and `[WProtoInclude]` tags agree with the restored manifest.
   In the first example, change A's explicit 7 back to 5 if present. Only a subtype that never
   shipped on that base can take a new number. Check every active and retired number on the
   base, including other new declarations. If a new B also claims A's 5, give B an unused,
   unreserved number. Give player-only types explicit tags and record them in the manifest
   before the editor assigns numbers to other types.
5. Let Unity compile. For editor-visible types you can then run **Tools > Wallstop Studios >
   Unity Helpers > Assign WallstopProto Subtype Tags**. Review the diff for accidental
   retirements of types hidden from the editor. Restore their active entries before committing.
   Verify all shipped mappings, compile each affected player configuration and load existing
   saves before writing new ones. Commit the corrected declarations and manifests together.

Manifest ownership lookup refuses null, empty, and whitespace-only directory inputs. It preserves
literal spaces in nonblank folder names and ignores blank assembly-definition paths.

Each assembly gets its own manifest, beside its `.asmdef`. Unity's four predefined assemblies have no
`.asmdef` to sit beside and are compiled from four disjoint directory sets, so each gets the one path
that compiles into it -- `Assembly-CSharp` to `Assets/`, `Assembly-CSharp-Editor` to `Assets/Editor/`,
`Assembly-CSharp-firstpass` to `Assets/Plugins/`, and `Assembly-CSharp-Editor-firstpass` to
`Assets/Plugins/Editor/`. An assembly with neither an `.asmdef` nor a predefined home fails loudly
and says so, because a manifest written anywhere else compiles into a different assembly and its
entries are simply never read.

Those four paths are only the right paths while **no `.asmdef` sits at or above them**. Unity binds a
script to its nearest ancestor `.asmdef` and falls back to a predefined assembly only when there is
none, so an `.asmdef` in `Assets/Editor/` -- or anywhere above it -- would take the manifest into its
own assembly, where `Assembly-CSharp-Editor` never sees the entries, `WPROTO041` keeps firing, and
every later pass reads the on-disk file as already current. The tool refuses to write in that case
and names the `.asmdef` that took the directory, so the situation stays recoverable: move that
`.asmdef`, give the unnumbered types an `.asmdef` of their own, or add the entries by hand.

Running the tool twice produces the same file byte for byte, and it never renumbers or reuses. For CI
and for a project that prefers the explicit act, the same work runs from the menu item or headless:

```text
Unity -batchmode -projectPath <project> \
  -executeMethod WallstopStudios.UnityHelpers.Editor.Tools.WProtoSubtypeTagAssigner.AssignFromCommandLine
```

`WProtoSubtypeTagAssigner.VerifyFromCommandLine` is the drift gate: it writes nothing and exits
non-zero when a manifest is out of date.

**Writing the number yourself still works and still wins.** `[WProtoSubtype(typeof(Weapon), 100)]`
overrides any manifest entry for that pair, which is what everything already published uses. The two
forms are the same declaration and produce identical bytes.

A `[WProtoSubtype]` must name the annotated type's **immediate** serialized base, with a free
field number. Neither type may be generic: one field number cannot identify every closure of a
generic definition. Invalid declarations fail compilation with `WPROTO040`.

##### Extending a hierarchy across assemblies

A consumer can derive from a package contract built with the current generator. Declare the
relationship normally, or let the editor commit a tag for an implicit subtype:

```csharp
[WProtoContract]
[WProtoSubtype(typeof(Weapon), 200)]
public sealed partial class PlasmaCutter : Weapon
{
    [WProtoMember(1)]
    public float ChargeSeconds;
}
```

The consumer assembly emits a complete replacement for `Weapon`'s subtype chain, including the
package's existing subtypes. Its dispatch consists of static type tests and formatter calls. The
base's generated body still accesses its own private members and lifecycle hooks, so an already
compiled `Weapon` member or `List<Weapon>` can preserve `PlasmaCutter` and its inherited fields.
Direct serialization of `PlasmaCutter` also uses the full root wire shape. Extending a previously
mergeable base preserves constructor seeds, including when a payload promotes that seed to a subtype.

The upstream formatter publishes every spent number, including private members and implicit
subtypes. A consumer collision names the owner and fails compilation. Reserved and retired numbers
remain unavailable. Tagless declarations use the **consumer assembly's** committed manifest; the
editor accounts for the upstream numbers when choosing a free tag.

**All extensions of a given base must belong to one assembly.** A compiler refuses a second owner
it can see in its references. The project assigner surveys all assemblies and refuses conflicting
owners before writing manifests; the player build gate applies the same check to shipped assemblies.
If independently compiled siblings still reach a player, the second replacement registration throws
a deterministic startup error and permanently refuses both chains. Startup ordering cannot silently
choose a winner. Re-registering the same generated owner is safe when Unity repeats startup phases.

A base built with an older generator must be rebuilt before it can be extended. Immutable bases and
bases with inaccessible upstream subtypes cannot supply a complete replacement chain, so `WPROTO040`
refuses them. Composition remains available: put a `Weapon` in a `[WProtoMember]` on a separate
contract. There are no reserved extension ranges; numbers come from explicit declarations or
committed manifests.

#### Retiring a member

A field number is a durable wire contract, and the declaration that spends one is deleted along with
the member it sits on. `WPROTO002` refuses two members claiming one number at the same **time**, so
it cannot see a number a deletion freed: delete `Health`, add something else at 3, and every payload
written by an older build reads that field back as the wrong thing, with no diagnostic anywhere.

Record the removal where the next author is already reading:

<!-- doc-sample: compiles -->

```csharp
[WProtoContract]
[WProtoReserved(3)]                   // Health, removed
[WProtoReserved(7, 9)]                // several at once
[WProtoReserved("Health")]            // and the name it went by
public partial class Player
{
    [WProtoMember(1)]
    public string Name;
}
```

A member that takes a reserved number or a reserved name is `WPROTO043`. **Names are reserved as
well as numbers**, for the reason protobuf reserves both: a re-added `Health` at a _different_ number
still breaks anything matching by name -- a JSON projection, a generated `.proto` consumer, a schema
registry -- while carrying data that means something else. The check reads the name a consumer
actually sees, so `[WProtoMember(9, Name = "Health")]` is refused whatever the C# member is
called, and a C# `Health` presenting itself as something else is not.

A reservation is a record, not a permanent ban. If the removed member really is coming back
unchanged, delete the matching `[WProtoReserved]` in the same commit; `WPROTO043`'s message says so,
because from the compiler's side "a new member took a dead number" and "a reservation contradicts a
live member" are the same state and nothing there can tell them apart.

A reservation binds **subtype discriminators too**, not only members. A base's `[WProtoInclude]` and
`[WProtoSubtype]` numbers share one space with its members, so a rule covering half of it would be
one you step around by writing the number on the other half. **Assign WallstopProto Subtype Tags**
knows this as well, and assigns around reserved numbers rather than handing out one the next compile
would reject.

#### Enum formatter registration

Generated registrars supply each enum's underlying width and signedness to
`WProtoScalarFormatters.Enum<T>(size, signed)`. Manual registrations must supply the same shape.
The factory rejects non-enum types, including structs containing references, and mismatched widths
or signedness with `ArgumentException` before a formatter can read or write values. Unsupported
widths throw `ArgumentOutOfRangeException`. Valid registrations preserve aliases, flag combinations,
undefined values, and the enum's signed or unsigned wire encoding.

#### Retiring an enum member

An enum member's numeric value is on the wire: WallstopProto writes an enum as a varint of its
underlying value. So the hazard above has a second shape, one field-number reservations do not
cover:

```csharp
public enum Status
{
    None = 0,
    Poisoned = 3,   // removed
}

public enum Status
{
    None = 0,
    Frozen = 3,     // every older save now reads back as Frozen
}
```

`[WProtoReserved]` may be written on an enum, and means there what it means on a contract:

<!-- doc-sample: compiles -->

```csharp
[WProtoReserved(3)]                   // Poisoned, removed
[WProtoReserved("Poisoned")]          // and the name it went by
public enum Status
{
    None = 0,
    Burning = 1,
}
```

A member taking a reserved value or a reserved name is `WPROTO046`. Two differences from
`WPROTO043` are worth knowing:

- **Every member is checked**, not an annotated subset. An enum has no per-member declaration to opt
  one in, and its value reaches the wire whichever member carries it -- aliases included, so two
  members sharing a reserved value are both refused.
- **The value range is any `int32`**, not a field number's 1-536,870,911. Reserving `0` is legal and
  is often the one worth pinning; a negative value is legal too.

For enums with an exported `enum` declaration, the `.proto` carries the reservation inside that block, so a consumer's own toolchain
refuses the reuse as well rather than permitting one build system over exactly what this refuses
here.

Reservations are per contract. A base's reservation does not bind its subtypes' OWN members: those
numbers live in a different space, so inheriting one would refuse a member for a collision that
cannot happen.

The [schema exporter](#exporting-a-proto3-schema) writes them out as proto3 `reserved` lines. Without
that, the exported schema would permit, in a consumer's own toolchain, exactly the reuse this
refuses.

#### Surrogates

Unity's `Vector3`, `Color` and `Bounds` cannot carry `[WProtoContract]`; they are not yours to
annotate. A **surrogate** gives them a wire shape:

```csharp
[assembly: WProtoSurrogate(typeof(Vector3), typeof(Vector3Surrogate))]

[WProtoContract]
public partial struct Vector3Surrogate
{
    [WProtoMember(1)] public float x;
    [WProtoMember(2)] public float y;
    [WProtoMember(3)] public float z;

    public static implicit operator Vector3(Vector3Surrogate v) => new(v.x, v.y, v.z);
    public static implicit operator Vector3Surrogate(Vector3 v) => new() { x = v.x, y = v.y, z = v.z };
}
```

Any member of the real type (plain, repeated, or a map key or value) is then written as the surrogate,
byte-for-byte, and converted back on read. The surrogate's field numbers alone define the bytes.

**A surrogate covers members, not the root.** The formatter the generator emits is
`IWProtoFormatter<Vector3Surrogate>`, never `IWProtoFormatter<Vector3>`, so
`Serializer.ProtoSerialize(aVector3)` finds nothing registered for `Vector3` itself and falls through
to protobuf-net -- the path that cannot run under IL2CPP. This package ships a
[root marshal](#root-marshals-the-collections-with-two-encodings) for every type it surrogates, so
its Unity types serialize at the root as well as inside a contract. A surrogate you declare yourself
needs the same treatment if a value of that type is ever the root of a serialization.

**The attribute goes on the assembly**, not on either type. The real type usually lives somewhere
that cannot reference this package, and an assembly attribute is the one thing the generator can
enumerate cheaply across every reference, which is what lets a **consumer's** build find the
surrogates this package ships. The compilation's own declarations are searched first, so you can
override a surrogate for a type you also use.

Both conversions must exist, implicit or explicit. A default surrogated **struct** is still written
(a tag and a zero length), following the same rule as any struct sub-message.

An open generic pair covers every closed construction the consumer names:

```csharp
[assembly: WProtoSurrogate(typeof(ValueTuple<,>), typeof(SerializableValueTuple<,>))]
```

Both sides must be open and have the same arity. The surrogate's generic constraints may be no
stricter than the real type's: an unconstrained `Real<T>` cannot pair with a surrogate requiring
`T : unmanaged` or `T : IComparable<T>`, because some valid real closures could not close the
surrogate. `WPROTO038` reports a mismatched shape or constraint at the assembly attribute. The
generator closes valid pairs over the real member's type arguments and checks both conversions
before it emits a formatter.

The package ships this pair for two- and three-component `ValueTuple`, so tuple members and tuple
map keys work without an attribute in your assembly. Define
`WALLSTOP_DISABLE_VALUE_TUPLE_SERIALIZATION` to omit both these member surrogates and the matching
root marshals when code size matters more than tuple support.

#### Generic contracts

A `[WProtoContract]` may be generic, and its members may be typed as its own parameters:

<!-- doc-sample: compiles -->

```csharp
[WProtoContract]
public partial class Box<T>
{
    [WProtoMember(1)] public T Value;
    [WProtoMember(2)] public T[] Many;
}
```

**Each closure gets its own encoding, because it must.** The field key itself changes with `T`:
`Box<int>.Value` is `08 01` (varint), `Box<double>` is `09 …` (fixed64), `Box<string>` is `0A …`
(length-delimited). The generated code asks `WProtoGeneric<T>` rather than carrying a constant, and
that is a closed generic IL2CPP compiles ahead of time like any other.

**The closures you use must appear in source.** A registrar cannot register an open generic, and
constructing one at runtime would need `MakeGenericType`, the exact call IL2CPP cannot compile. The
generator registers every closed construction it can see in the compilation, which is what makes a
consumer's own `Box<TheirStruct>` work without any manual registration. This includes inferred
factory results: `Save(CreateBox(7))` registers `Box<int>` when `CreateBox<T>(T value)` returns
`Box<T>`, even if no declaration spells `Box<int>`. Discovery also follows array elements,
nested generic arguments in returned collections, and arguments on a returned nested type's owner.
Contracts declared in another assembly, root
marshals and JSON converters use the same discovered types.

A closure hidden entirely inside a generic method body or selected through runtime reflection still
needs a source reference to its concrete type; a `static` field of that type is enough.

The generator resolves source type uses once per compilation and shares those results across generic
contracts, surrogates, referenced contracts, root marshals and JSON converters. Each registration path
keeps its own accessibility and constraint checks, and diagnostics retain their source locations.
Adding a generic contract therefore does not repeat semantic resolution of the entire source tree.

**A member typed as the parameter follows the closure's rules, not the field's.** The merge that a
sub-message field gets when a payload carries it twice applies here too, and only when the closure is
message-shaped: `Box<Child>` merges the two occurrences, while `Box<string>` (length-delimited on
the wire in exactly the same way) stays last-wins, because concatenating two strings is not a merge.
The decision is `WProtoGeneric<T>.IsMessage`, asked at run time because the closure is the only thing
that knows the answer.

A contract **nested inside** a generic type is still refused (`WPROTO009`): it is not itself generic,
so there is no construction of it to discover, and its formatter would be emitted and never
registered. Move it out, or make it generic itself.

#### Immutable contracts

A contract may keep its `readonly` fields and get-only properties:

<!-- doc-sample: compiles -->

```csharp
[WProtoContract]
public readonly partial struct Coordinate
{
    [WProtoMember(1)] public readonly int X;
    [WProtoMember(2)] public readonly int Y;
}
```

C# permits a `readonly` field to be assigned only by a constructor of its declaring type; a nested
formatter is not enough. But the generator reopens the contract as `partial`, so it emits a **private
constructor there**, and the formatter builds the value once every member has been read. Your type
keeps the immutability you chose and gains no public surface.

Explicit-type reads such as `Serializer.ProtoDeserialize<object>(bytes, typeof(Save))` use the
registered generated reader when the concrete type is assignable to the declared type. Registered
contract and declared-root rules still take precedence.

Generic readonly structs use the same construction path. A closed consumer value such as
`SavedValue<int>` or `SavedValue<string>` can retain readonly identifier and sequence fields, including
full `Int64` limits. Use the ordinary `Serializer.ProtoSerialize` and `ProtoDeserialize` overloads;
caller-owned buffers and explicit concrete read types use the same generated contract.

An immutable class also needs a base constructor callable without arguments. A protected
parameterless constructor is sufficient; accessible optional or `params` constructors work when
C# resolves the zero-argument call unambiguously. If the base requires arguments or its constructor
is inaccessible, `WPROTO050` names the contract and base and withholds the invalid generated
constructor and formatter. This also applies to a readonly collection on a subtype. The generator
cannot infer base arguments from the payload. Add a suitable base constructor, use writable
serialized members with your own parameterless constructor that initializes the base, or supply a
hand-written formatter. `SkipConstructor` does not bypass construction for readonly fields and
get-only properties. A mutable class using `SkipConstructor` also needs an accessible base
constructor callable without arguments: its generated constructor runs that base call, so it reports
`WPROTO050` under the same conditions.

The generated constructor takes a `WProtoConstruct` marker as its first parameter purely so it cannot
collide with one you wrote yourself: a two-field type very plausibly has its own `(int, int)`
constructor, and both continue to exist.

Declaring that constructor would normally remove the parameterless one C# gives a type that declares
none, so the generator emits that back as well; `new Coordinate()` keeps compiling in your own code,
and protobuf-net, which refuses a type it cannot construct, keeps reading it.

Your constructor still seeds the value. A member the payload does not carry comes back holding
whatever your parameterless constructor left on it, a sub-message merges into it, a collection appends
to it and a map merges by key, the same rules an assignable contract follows:

<!-- doc-sample: compiles -->

```csharp
[WProtoContract]
public sealed partial class Loadout
{
    [WProtoMember(1)] public readonly List<int> Slots;

    public Loadout() => Slots = new List<int> { 1 };
}

// A payload carrying only slot 7 reads back as { 1, 7 }, and one carrying nothing as { 1 }.
```

Reading such a contract therefore **runs your parameterless constructor**, once, before the read
loop, the same thing protobuf-net does and the reason the two agree. The generator only does it
when construction could set something: a contract whose parameterless constructor has an empty body
and whose members have no initializers is provably all-default, so it is built once at the end of the
read and not before.

Three consequences worth knowing:

- **A `[WProtoBeforeDeserialization]` hook runs after construction**, because for a type whose members
  _are_ its construction there is no earlier moment. Nothing is assigned after it, since nothing can
  be.
- **Immutable members and subtypes cannot be combined** (`WPROTO015`). One needs the instance
  built once the last member is read; the other replaces the instance when an include tag arrives.
  The generator refuses rather than picking.
- **A contract with only parameterized constructors is not seeded.** There is no way to build one to
  take a seed from without inventing a public constructor you did not write, and protobuf-net refuses
  such a type outright, so every member starts at its type's default. `SkipConstructor` likewise
  removes the seed, because it asks for an instance no constructor ever touched.

#### Reading without running your constructor

Some types cannot be read into a freshly constructed instance, because the constructor does work the
payload is meant to replace. A pseudo-random generator is the canonical case: its constructor seeds a
live generator, and the hook that rebuilds one from a saved seed sensibly does nothing when a
generator already exists, so constructing first hands back a generator on a **different stream** than
the one you saved, with nothing to report it.

`SkipConstructor` says not to:

```csharp
[WProtoContract(SkipConstructor = true)]
public sealed partial class Generator
{
    [WProtoMember(1)]
    private int _seed;

    private State _state;

    public Generator() => _state = State.From(Guid.NewGuid());   // never runs on read

    [WProtoAfterDeserialization]
    private void Rebuild() => _state ??= State.From(_seed);
}
```

This mirrors protobuf-net's flag of the same name, and produces the same bytes. It differs in **how**:
protobuf-net allocates the object uninitialized through reflection, which is exactly what does not
survive IL2CPP, so the generator emits a private constructor into your type's `partial` declaration
instead. The consequence is that C# field initializers and base constructors still run, where under
protobuf-net they do not: the object is more initialized, never less.

That asymmetry is a trap worth naming, because it points the wrong way: a buffer your type needs but
does not serialize (a scratch array, a cached hash) is guaranteed by a field initializer under this
generator and **not** guaranteed under protobuf-net, which reads the same bytes. If the same contract
can ever be read by protobuf-net, allocate such a buffer where you use it or rebuild it from a
`[WProtoAfterDeserialization]` hook, rather than relying on the initializer.

**No constructor is emitted into a type that declares none of its own.** There is nothing to skip
there, and emitting one would delete the implicit parameterless constructor and stop `new Yours()`
from compiling in your own code. The flag still governs seeding on such a type: a member of an
instance the formatter created keeps nothing from its field initializers, because the instance
protobuf-net reads into has none, while a member of an instance handed in by a parent's constructor
seeds normally, since that one exists on both sides.

### Exporting a proto3 schema

A save your game reads back with WallstopProto is protobuf on the wire, so anyone downstream -- a
companion tool, a server, an analytics pipeline -- can read it with any protobuf toolchain, if they
have the schema. **Tools > Wallstop Studios > Unity Helpers > Proto Schema Exporter** writes that
schema.

Every contract is listed by full type name under the assembly that owns it, with a search box and a
tick per type, so you export exactly what a downstream consumer is allowed to see. Deselections
survive a recompile, and a contract you add later arrives ticked rather than silently missing from
the next export. **Proto Package** writes an optional proto3 `package` clause; a value that is not
dot-separated identifiers blocks the export instead of writing a file `protoc` refuses.

**File Layout** decides how the selection is distributed. Every file is self-contained: a schema
carries the dependencies its messages reach, so a downstream project can take one file and compile
it alone.

That also means a message two groups both reach is written into both files. **The files one export
produces are alternatives to choose between, not a set to hand `protoc` together** -- it rejects
the second definition of a name it has already seen. Pick the layout whose files each go to a
different consumer, or use **Single File** when one consumer needs everything.

| Layout            | Writes                                                   |
| ----------------- | -------------------------------------------------------- |
| **Single File**   | one `.proto` holding every selected contract             |
| **Per Assembly**  | one `.proto` per assembly, named after the assembly      |
| **Per Namespace** | one `.proto` per namespace, named after the namespace    |
| **Per Type**      | one `.proto` per selected contract, named after the type |

```text
// [WProtoContract] members keep their C# names, at the same field numbers the wire carries:
message PlayerState {
  int32 Level = 1;
  repeated int32 UnlockedLevels = 2;
}
```

The export mirrors the wire exactly: jagged collections become the wrapper messages the generator
synthesizes, rectangular arrays become the `dims`/`values` wrapper, maps become proto3 `map` fields,
and included subtypes use separate payload messages containing their declared members. Inherited
members stay at their own level of the include chain. A member type
nothing can express is skipped and reported in the export window rather than silently missing. From code, `WProtoSchemaText.TryWriteSchema(contracts, packageName, surrogates,
out string schema, out IReadOnlyList<string> diagnostics)` renders the same text.

An included subtype's public root and member schema uses its declared contract name and the full
outermost envelope. Its include payload uses the contract name followed by `Payload`. For example,
a `Warrior` included by `Actor` at tag 7 has these two entry points:

```protobuf
message Actor {
  int32 id = 1;
  WarriorPayload warrior = 7;
}
message Warrior {
  int32 id = 1;
  WarriorPayload warrior = 7;
}
message WarriorPayload {
  int32 armor = 10;
}
```

Exporting either root, both roots, or a contract with a `Warrior` member describes the same wire
envelope. Deeper includes nest their payloads at each level. Regenerate external bindings after
exporting: include payload message names use the `Payload` suffix.
Include field names stay the same unless they collide with a member name; the exporter reports
each renamed field in its diagnostics. Serializer bytes and contract tags stay the same.

Native maps render as `map<key, value>` without a `repeated` label. Keys that need message
encodings retain explicit repeated entry messages. URI members, repeated URI elements and URI
map values use `string`, matching the original UTF-8 text with no inner message tag. Explicit
surrogate mappings take precedence over native scalar, nullable, binary, BCL and array shapes.

Enums backed by `uint`, `long`, or `ulong` use `uint32`, `int64`, or `uint64` fields. Proto3
enum declarations only accept signed 32-bit values, so numeric fields preserve the full CLR range
and unnamed values. This also applies inside nullable values, collections, wrappers and maps.
These numeric schema fields have no enum member names or enum reservations; keep the original
C# enum reservations to prevent reuse in your game. Other enum widths keep their enum declarations.
Serializer bytes are unchanged, including the accepted alternate varints for unsigned enum values.

Editor scripts can also write schemas without opening the window. `ProtoSchemaExporter.Export`
accepts the exact contract types, destination, layout, optional package name, and optional surrogate
map. `ExportProject` discovers concrete, directly attributed project contracts and loaded assembly
surrogates. Both return an `ExportResult`
with `Success`, a readable `Message`, `WrittenPaths`, and schema `Diagnostics`. A relative destination
is resolved from the Unity project root and must stay inside it; an absolute destination may be
outside the project. An invalid package or path is refused before any file is written.
When `surrogates` is null, `Export` discovers the registered surrogates in loaded assemblies; pass a
map to replace that set explicitly. A discovery failure stops the export before writing.
Each schema file is staged before replacement, so a staging failure leaves the previous file intact.
Unsupported `File.Replace` refuses replacement and preserves the previous file.
In a multi-file export, earlier files may already have been replaced when a later write fails;
`WrittenPaths` names those completed files.

```csharp
using WallstopStudios.UnityHelpers.Editor.Tools;

ProtoSchemaExporter.ExportResult result = ProtoSchemaExporter.Export(
    new[] { typeof(PlayerState) },
    "Assets/Schemas/player.proto",
    ProtoSchemaExporter.ExportLayout.SingleFile,
    "game.save"
);
if (!result.Success)
{
    UnityEngine.Debug.LogError(result.Message);
}
```

The API does not show an overwrite prompt or refresh the Asset Database. Callers that need those
Editor actions must perform them after export. File output is outside Unity Undo: an error during
a directory export may leave paths listed in `WrittenPaths`, and overwritten files cannot be restored
through Unity Undo.

### Small integer reads

WProto refuses decoded values outside the range of `byte`, `sbyte`, `short`, `ushort`, and
`char`, matching protobuf-net. For example, a byte field containing 256 fails instead of becoming
zero. The same checks apply to nullable fields, collection elements, map keys and values, and
signed small integers using ZigZag encoding. The checks do not affect the wire bytes of valid values.

Custom formatters can use `WProtoReader.TryReadByte`, `TryReadSByte`, `TryReadInt16`,
`TryReadUInt16`, `TryReadChar`, `TryReadZigZagSByte`, and `TryReadZigZagInt16`. Each returns
`false`, clears its output, and marks the reader malformed on overflow. The encoded value has
already been consumed; later reads refuse to continue. These checks apply the
32-bit varint truncation and sign-extension rules first, then check the smaller destination.
Enum reads accept undefined values.

Generated member reads apply these checks; a precompiled formatter applies them once regenerated. A served corrupt
payload still fails through the existing serialization error path; it does not retry with
protobuf-net.

### Resolving a formatter

`WProtoFormatterProvider` maps a message type to its `IWProtoFormatter<T>`. The lookup is a static
field on a closed generic type, so it costs a field read and IL2CPP compiles it ahead of time like any
other generic call; there is no dictionary keyed by `Type` and no `MakeGenericType`:

Registration is automatic. The package registers its own formatters at
`RuntimeInitializeLoadType.SubsystemRegistration`, the earliest phase Unity runs, and generated
registrars run at `BeforeSceneLoad`, so a formatter you register yourself, from any later phase,
always wins. `Register<T>` is last-wins, and that ordering is the guarantee that makes it useful.

```csharp
// Nothing to call: the package's formatters and every generated one are already registered.
// Outside a Unity runtime (a plain dotnet test harness, say), call WProtoBuiltInFormatters.RegisterAll().

WProtoFormatterProvider.Register(new MyHandWrittenFormatter());   // overrides whatever was there

IWProtoFormatter<PlayerState> formatter = WProtoFormatterProvider.Get<PlayerState>();
int size = formatter.Measure(state);
WProtoWriter writer = new(new byte[size]);
formatter.Write(ref writer, state);
```

`TryGet<T>()` reports a missing registration without throwing. `Get<T>()` throws an
`InvalidOperationException` that names the type and how to annotate it, which is the whole point: the
alternative under IL2CPP is an `ExecutionEngineException` from inside the runtime that names nothing.

Hand-written formatters ship for `FastVector2Int`, `FastVector3Int`, `WGuid`, `RandomState`,
`DateTime`, `TimeSpan`, `Guid`, `decimal` and `Uri`; everything else this package serializes through
WallstopProto is generated from its annotations.

The base-class-library values use protobuf-net's representation from both protobuf-net 2.4.9 and
3.2.56. They are available as roots, ordinary and nullable members,
collection elements, map keys and values, and generic contract closures. Their default-member and repeated
field behavior also follows protobuf-net: `DateTime.MinValue` is written, default `TimeSpan`, empty
`Guid`, and zero `decimal` members are omitted, and duplicate scalar occurrences take the last
value.

Two further standard-library types are served on the same terms:

- **`char`**: a plain varint of the UTF-16 code unit. A member at `'\0'` is omitted exactly like a
  zero integer; a root always writes the key, so the zero still travels as two bytes.
- **`Uri`**: the UTF-8 bytes of `Uri.OriginalString` under one length prefix,
  identical form at a member and at a root. Because the bytes carry the original spelling (letter
  case, escapes, no invented trailing slash), reading is byte-portable across runtimes: relative and
  absolute forms survive as constructed, and malformed text refuses rather than decoding into some
  other value. An empty region reads as `new Uri("", UriKind.Relative)`, the value that writes it;
  protobuf-net reads the same bytes as `null`.

The rest of the standard library stays refused deliberately, each with its reason recorded here:

| Type                | Why it is refused                                                                                                                                              |
| ------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `DateTimeOffset`    | Neither protobuf-net major provides any wire shape for it                                                                                                      |
| `IntPtr`, `UIntPtr` | protobuf-net 2.x has no serializer for them, the width differs by platform, and the value names nothing once its process ends                                  |
| `Type`              | The oracle writes a runtime-bound assembly-qualified name whose assembly name and version differ per runtime, so one machine's bytes do not resolve on another |

If you genuinely need one of these, write the formatter yourself and register it with
`WProtoFormatterProvider.Register<T>`; the refusal is about which bytes this package will stand
behind, not what a consumer may implement.

#### Derived members are not carried

`FastVector2Int` and `FastVector3Int` cache their hash. That cache is a pure function of the
components, and both encoders recompute it on read, so it is **not** written. A well-distributed
32-bit hash is a negative `int` half the time, and a negative `int32` varint sign-extends to ten
bytes.

Compatibility runs one way. A payload that carries the hash as field 3: both encoders skip it as
an unknown field and recompute, so **existing saves read correctly**. The reverse does not hold:
a reader expecting field 3 reads a zero cache when a payload omits it. For the same reason
`FastVector3Int` keeps `z` on tag 4 rather than moving it onto the vacated 3: a payload's hash
would otherwise be read as `z`.

#### DataFormat: what a negative number costs

Protobuf's default `int32` encodes a negative value by sign-extending it to 64 bits, so `-1` costs
**ten bytes** where `1` costs one. `sint32` (ZigZag) maps `-1` onto `1` and `-2` onto `3`, so the
width follows the value's distance from zero rather than which side of zero it sits on. Ask for it
per member:

<!-- doc-sample: compiles -->

```csharp
[WProtoContract]
public sealed partial class Cell
{
    [WProtoMember(1, DataFormat = WProtoDataFormat.ZigZag)]
    public int X;

    [WProtoMember(2, DataFormat = WProtoDataFormat.ZigZag)]
    public int Y;
}
```

It is available on `sbyte`, `short`, `int` and `long`, including as a `Nullable<T>`. Anywhere else (an
unsigned integer, a `float`, a `string`, a message, a collection) protobuf has no such encoding
and the annotation is a build error (`WPROTO037`) rather than an annotation that quietly does
nothing. `ProtoBuf.DataFormat.ZigZag` is the protobuf-net spelling of the same thing, and the two
produce identical bytes.

**It is a wire break, not a hint.** A varint written as `int32` and read as `sint32` is a _different
number_, not a failure, so changing an existing member's `DataFormat` silently rewrites every value
already saved. Give the member a new field number and keep reading the old one instead, which is
what `FastVector2Int` and `FastVector3Int` do below.

**It is a trade, not a free win.** ZigZag spends the low bit on the sign, so a large positive value
can cost one byte more: a component in `8192..16383` is three bytes as `sint32` and two as `int32`.
That is the price of nine bytes saved on every negative one.

#### Grid coordinates ride on ZigZag

`FastVector2Int` and `FastVector3Int` write their components as `sint32`, on fields 5, 6 and 7.
With `int32`, a grid centered on the origin encodes larger than one anchored at the origin for
the same magnitudes, because half its coordinates are negative and sign-extend. With `sint32`
the two encode at generally the same width — a specific magnitude can differ by a byte, as
`-64` (one byte) and `64` (two bytes) do — which is the property being bought.

The `int32` fields 1, 2 and 4 are **still read**, so a grid saved with those fields loads
unchanged. They are never written; the components moved to new field numbers precisely so that
such a payload is decoded rather than reinterpreted. Fields 5 through 7 are one-byte keys just as
1 and 2 are, so the compatibility costs nothing on the wire.

### Serving through `Serializer`

`Serializer.ProtoSerialize` / `ProtoDeserialize` ask WallstopProto first when the `WALLSTOP_PROTO`
define is set, and fall back to protobuf-net when it declines. That makes the swap **opt-in per
type**: annotating a contract moves it, and everything unannotated keeps working exactly as before,
so contracts can be ported and verified one at a time.

Both allocating and reusable-buffer writes fall back when a registered runtime formatter
declines an interface or object root. Encoding failures keep their typed exceptions.

WallstopProto answers when a formatter is registered for the declared type, **and** the value's
runtime type is one that formatter writes:

```csharp
AbstractRandom rng = new PcgRandom(seed);

// Served: AbstractRandom has a formatter, and PcgRandom is one of the subtypes it declares
// with [WProtoInclude]. The bytes are the include holding PcgRandom's members followed by
// AbstractRandom's: what protobuf-net writes for the same value.
byte[] bytes = Serializer.ProtoSerialize(rng);

// Comes back as PcgRandom. The payload's include tag names the subtype; the reader narrows to it.
AbstractRandom restored = Serializer.ProtoDeserialize<AbstractRandom>(bytes);
```

Three rules decide the rest:

- **A subtype nothing declares falls back to protobuf-net.** It has no encoding here (written under
  its nearest declared ancestor's tag it would read back _as_ that ancestor), so the request is
  declined rather than failed, and protobuf-net's runtime model answers it.
- **`forceRuntimeType` does not turn the swap off.** A generated formatter already dispatches on the
  runtime type, which is what that flag asks for.
- **Interface and `object` writes can use the registered concrete contract.** After declared-type
  dispatch declines, `Serializer.ProtoSerialize` selects the runtime writer when the legacy facade
  would select a runtime type. Generated registration supplies that writer without reflection or
  manual registration. The allocating and reusable-buffer overloads use the same route, including
  `WALLSTOP_PROTO_ONLY` builds. Unrelated concrete save types can share one application interface.
  Read those bytes through the concrete save type or name it explicitly with
  `ProtoDeserialize<object>(bytes, typeof(Save))`. Writing a runtime value does not add a discriminator
  to its payload. Interface reads without an explicit concrete type still need
  [a declared root](#declared-roots-serving-an-interface). Direct `WProtoFacade` writes retain their
  declared-type contract; `DeserializeAs<T>` accepts an assignable explicit type when no declared
  contract or root owns the request.

Closed one-dimensional arrays (except scalar `byte[]`), `List<T>`, and `Dictionary<TKey, TValue>`
also receive generated root codecs when their supported element types appear in source. Their root
encoding uses tag 1, with unpacked scalar elements matching protobuf-net's legacy output. These
registrations also serve `object` and collection-interface writes through `Serializer`, including
reused buffers and `WALLSTOP_PROTO_ONLY`. Read through the concrete collection type. Empty root
payloads restore empty collections. Unsupported elements are refused or fall back to protobuf-net as
they are without a root registration; registering a collection root does not alter collection members inside contracts.

Two consequences on the read side are worth knowing:

- **An empty payload is a value, not a failure.** A contract whose members all equal their defaults
  encodes to zero bytes, so `ProtoDeserialize` returns an all-defaults instance. Refusing it would
  mean refusing to read back something this serializer wrote (`Vector3.zero`, `Color.clear` and
  `Quaternion(0, 0, 0, 0)` all encode to nothing. This holds whichever serializer answers, and for the
  `Serializable*` collections when they are empty. A `null` payload is still an input failure: that is
  a distinction the wire format can make and an empty one is not.
- **A refused payload is reported as corrupt data, not as "not mine".** WallstopProto does not hand a
  payload its own formatter rejected on to protobuf-net for a second, differently-implemented decode,
  so a truncated or malformed buffer raises `SerializationCorruptDataException`, which means
  `TryProtoDeserialize` still returns `false` rather than throwing.

The runtime assembly enables `WALLSTOP_PROTO` for every supported Unity version, so this hybrid
dispatch is the default for UPM, `.unitypackage`, and source installs. A type WallstopProto cannot
serve still follows the existing protobuf-net path; `WPROTO030` identifies protobuf-net contracts
that have not gained a generated formatter.

### Root marshals: the collections with two encodings

`SerializableHashSet`, `SerializableSortedSet`, `SerializableDictionary`,
`SerializableSortedDictionary`, `Deque`, `CyclicBuffer` and `SparseSet` are never handed to
protobuf-net as themselves. Each is copied into a wrapper of items-plus-capacity (or parallel
key/value arrays), because protobuf-net's repeated provider ignores `IgnoreListHandling`. So these
types have **two** encodings, chosen by position: the wrapper's when the collection is the root of a
serialization, and an ordinary repeated field when it is a member of another contract. Both are in
save files that already exist, and WallstopProto reproduces both.

The root case is a **root marshal**, declared once at assembly level:

```csharp
[assembly: WProtoRootMarshal(typeof(Deque<>), typeof(DequeMarshalFormatter<>))]
```

It is deliberately not a surrogate. A surrogate substitutes a type _everywhere_; a marshal applies to
the root only, and lives in `WProtoRootMarshalProvider` rather than `WProtoFormatterProvider` so a
member-position lookup cannot reach it. Consumer types work the same way: name your own type and your
own `IWProtoFormatter<T>` implementation, and the generator registers one per closed construction it
finds, `Deque<YourStruct>` included, which is why the pair is an assembly attribute rather than
something this package hard-codes.

The same mechanism serves the structs this package routes through a protobuf surrogate --
`Vector2`, `Vector3`, `Quaternion`, `Color`, `Color32`, `Rect`, `RectInt`, `Bounds`, `BoundsInt`,
`Vector2Int`, `Vector3Int`, `Resolution`, `Parabola` and `ImmutableBitSet`. Those marshals add no
encoding of their own: each hands the value to the surrogate's generated formatter, the one the
member path already runs, so a root and a member cannot disagree. `FastVector2Int` and
`FastVector3Int` need no marshal, because a hand-written formatter already serves them at the root.

A marshal **declines** when its element type has no WallstopProto formatter, so the collection falls
back to protobuf-net rather than failing. A **generic contract** carries
more information: the generator follows its closed member graph and registers every nameable
surrogate contract, nested generic contract, and enum scalar that graph needs. It still declines an
unsupported or unnameable argument, and that decision propagates through nested closures. A `null`
root of one of these collections encodes to an empty payload and reads back as an empty
collection.

Root marshals do not change how your own contracts encode members. A member typed as one of these
collections is written as a map for the dictionaries and a repeated field for the sets, and the three
that implement neither `ICollection<T>` nor `IDictionary<,>` are refused as members with `WPROTO003`.

### Declared roots: serving an interface

A generator is almost never held as its concrete type. `IRandom` is the declared type this package's
own documentation recommends, and an interface has no members to encode, so nothing about it says
which contract should read a payload written for it. A **declared root** is that missing sentence,
written once at assembly level:

```csharp
[assembly: WProtoDeclaredRoot(typeof(IRandom), typeof(AbstractRandom))]
```

That pair ships, so `IRandom` needs nothing from you:

```csharp
IRandom rng = new PcgRandom(seed);

// Served through AbstractRandom's include chain: byte-for-byte what protobuf-net writes, because
// its own root resolution already picks AbstractRandom for IRandom.
byte[] bytes = Serializer.ProtoSerialize(rng);
IRandom restored = Serializer.ProtoDeserialize<IRandom>(bytes); // comes back a PcgRandom
```

Declare your own the same way, naming any interface (or any abstract type that carries no
`[WProtoContract]`) and the `[WProtoContract]` that serves it. The generator emits the registration
into the declaring assembly and reports the pairs that cannot work: a root that is not assignable to
the declared type (`WPROTO023`), a type named as its own root (`WPROTO024`), a declared type that is
already a contract (`WPROTO025`), an open generic (`WPROTO026`), two roots for one declared type
inside one assembly (`WPROTO027`), a declared type that is neither an interface nor abstract
(`WPROTO029`), and conflicting roots across assemblies (`WPROTO031`).

Like a root marshal, a declared root applies **at the root only**, though for a different reason. A
marshal hides from the member path because its types have two encodings chosen by position; a
declared root hides because a member has no encoding for it at all. An interface-typed
`[WProtoMember]` is a `WPROTO003` build error, and the only member positions that could reach the
adapter are a generic contract's type argument and a marshalled collection's element
(`Deque<IRandom>`), where writing the root contract's message would be a shape protobuf-net has no
counterpart for. Those decline and fall back exactly as they did before the pair existed.

**Declaring a root asserts that this contract owns the declared type**, exactly as
`Serializer.RegisterProtobufRoot` does, and with the same consequence, because a payload does not
name the contract that wrote it. What the two serializers do about that is identical, and worth
stating precisely:

- **Writing** a value whose runtime type is outside the root's chain is declined, and protobuf-net
  writes it as its own type. Your own `IRandom` implementation keeps working.
- **Reading** into the declared type has no such information, so those bytes come back as the root.
  With `AbstractRandom` that fails loudly, because an abstract root's payload must carry an include
  tag; with a **concrete** root it is a plausible wrong object. That is what naming a root means, not
  a WallstopProto behaviour: `RegisterProtobufRoot<IEvent, PlayerJoined>()` decodes any `IEvent`
  payload as a `PlayerJoined` too. Name the concrete type explicitly, as in
  `ProtoDeserialize<IThing>(bytes, typeof(TheirThing))`, when more than one implementation writes.

Your own root still wins over a declaration. `Serializer.RegisterProtobufRoot<IRandom, YourRandom>()`
says this program has a different answer, and WallstopProto stops answering for that declared type on
both sides, whichever registration ran first; releasing it restores the declared pair. Declaring a
**second** `[assembly: WProtoDeclaredRoot]` for a type another package already declares is not the
way to override one: both registrars run in the same unordered Unity phase, so which wins is the load
order. `WPROTO031` reports that conflict even when it exists between two referenced packages. Remove
one declaration; a runtime claim alone cannot make the generated-adapter registration deterministic.

### Hostile payloads

Short varints use checked paths for one, two, or three bytes. Longer values continue from the
already checked prefix, including sign-extended negative integers. Every path retains overflow,
truncation, and packed-element limit checks and keeps a failed reader malformed.

Use reusable `WProtoReadLimits` to bound untrusted input:

```csharp
WProtoReadLimits limits = new WProtoReadLimits(
    maximumMessageBytes: 64 * 1024,
    maximumLengthDelimitedBytes: 16 * 1024,
    maximumFieldCount: 1024,
    maximumNestingDepth: 16,
    maximumPackedElementCount: 4096
);
limits = limits.WithTotalFieldCount(4096);
limits = limits.WithMessageMergeCopyBytes(128 * 1024);
limits = limits.WithDecodedPayloadBytes(64 * 1024);
limits = limits.WithCollectionElementCount(4096);
limits = limits.WithContractConstructionCount(2048);
WProtoReader reader = new WProtoReader(bytes, limits);
```

These factories return new limits with the other settings preserved and the requested allowance
replaced. The original limits remain unchanged; their order gives the same settings.

| Limit                    | Scope                                                                                                      |
| ------------------------ | ---------------------------------------------------------------------------------------------------------- |
| Message bytes            | Each reader region                                                                                         |
| Length-delimited bytes   | Each field, checked before copying or decoding                                                             |
| Field count              | Tags per region, including duplicate, unknown, and skipped-group tags                                      |
| Total field count        | Tags across the root, nested readers, groups, and reader copies; checked before consuming the next tag     |
| Nesting depth            | Combined sub-message and group depth; maximum 64                                                           |
| Packed elements          | All packed runs and nested messages in one root read, checked before reserving packed capacity             |
| Message-merge copy bytes | Actual bytes copied by parent-aware duplicate-message accumulators across a root read                      |
| Decoded payload bytes    | UTF-8 input bytes decoded as strings or URIs, plus bytes materialized as byte arrays across a root read    |
| Collection elements      | Repeated element and map-entry occurrences across the root, descendants and reader copies                  |
| Contract constructions   | Explicit generated reference-contract construction attempts across the root, descendants and reader copies |

Defaults leave byte and count limits unrestricted, with depth capped at 64. Negative limits become
zero. The message-merge copy and decoded payload allowances default to `long.MaxValue`, which disables their caps.
These limits do not bound total decoded memory. Independent root
readers created by custom formatters do not share an existing root's allowances. The limits do not
configure protobuf-net fallback or [JSON reads](#reading-untrusted-json).

Generated codecs use `WProtoMessageAccumulator.TryAdd(payload, ref parent)` to validate duplicate
message boundaries with the parent's shared tag allowance and remaining depth before allocating or
growing a merge buffer. Final decoding spends tag allowance again. The first occurrence remains
borrowed; a refused duplicate keeps the bytes already accepted. `TryAdd(payload)` accepts a first
occurrence unchecked; the formatter validates it when it decodes. When a duplicate arrives, that
overload checks each occurrence's boundaries independently, without cumulative boundary-scan
accounting, so a precompiled codec that calls it gains that accounting only when regenerated. Regenerate with the generator and runtime from the same package version.

`WithMessageMergeCopyBytes(long)` limits cumulative copying by these parent-aware accumulators.
The first borrowed occurrence costs zero. Consolidation and buffer growth charge the existing
accepted bytes plus the incoming bytes; an append within existing capacity charges only the
incoming bytes. For five two-byte occurrences, cumulative charges are 0, 4, 10, 12, and 22 bytes.
The allowance is checked before allocation or copying. A refused reservation leaves the accepted
payload and remaining copy allowance intact and marks the supplied reader malformed; boundary
scans may already have spent tag allowance. Successful reservations are not refunded if allocation
later throws. Descendants, reader copies, and sibling accumulators share the allowance.

A finite copy allowance adds one accounting object per root reader. Default readers allocate no
copy-accounting state. This cap excludes buffer capacity, ordinary string and byte-array reads,
decoded object graphs, and the legacy accumulator overload without a parent. It is not a total
allocation or retained-memory limit.

#### Limiting decoded payloads

`WithDecodedPayloadBytes(long)` bounds cumulative delivered payload lengths before built-in string,
byte-array, and URI materialization. String and URI charges count UTF-8 input bytes, not UTF-16
storage: decoded characters can occupy up to twice that byte count before object overhead. Byte
arrays charge their payload length. Empty strings and arrays cost zero. Repeated fields, map keys
and values, nested messages, reader copies, and parent-aware custom readers share one allowance.
Independent root readers have separate allowances.

A refused charge marks the reader malformed and clears the result; the encoded field has already
been consumed. Accepted charges are not refunded if UTF-8 validation, URI construction, or later
work fails. Truncated payloads that were never delivered do not spend this allowance. Borrowed
`TryReadBytes` spans and skipped unknown fields cost zero. Custom formatters can use
`TryReadByteArray` to charge before copying, or remain responsible for allocations they perform
from borrowed spans.

Regenerate precompiled byte-array member codecs with the generator and runtime from the same
package version. Older generated codecs copy borrowed spans directly and cannot enforce this
allowance for those members. A finite allowance creates one shared accounting object per root;
default readers create none. The cap excludes collection capacity, object headers, URI object
storage, custom allocations, and decoded object graphs. It is not a total memory limit. The
message-merge copy allowance remains separate.

#### Limiting collection elements

`WithCollectionElementCount(int)` adds a shared allowance for generated collection reads. The
`int.MaxValue` default disables it; negative values become zero. A finite allowance creates one
accounting object per root. Disabled allowances create none. It does not change constructors or wire
encodings.

Each repeated element costs one, including empty strings and duplicate set entries. Each map entry
costs one, including repeated keys and entries with omitted keys or values. A nested collection costs
one for its outer occurrence plus its inner elements: `[[1, 2], [3]]` costs five. Rectangular array
values count individually; their dimension metadata does not. Ordinary scalar strings and byte arrays
cost no elements; a repeated byte-array value costs one element plus its separate decoded-byte charge.

A recognized unpacked element or map entry reserves its allowance before decoding the value or
seeding the collection. Packed runs reserve their element count from the delivered bytes before
collection seeding or capacity reservation. This is separate from the packed-element allowance,
which also covers packed metadata. Malformed values can still fail after a reservation; accepted
charges are not refunded. Refusal faults the reader and generated reads clear their partial output.
A refused charge itself does not spend remaining allowance. Reader copies replay already charged
occurrences against the same allowance. Descendants and parent-aware custom readers share it;
independent roots do not.

Regenerate precompiled collection codecs with the generator and runtime from the same package
version. Older generated repeated/map reads do not perform these charges. Custom formatters can use
`TryChargeCollectionElements(count)` before their own decoding and reservation, or
`TryReadPackedCollection(wireType, out packed)` to reserve an entire packed run. Do not charge that
run again during scalar reads. Ordinary `TryReadPackedRun` remains available for packed metadata
and custom formats; it does not apply collection accounting automatically.

Constructor seeds, collection capacity, object headers and other custom work are excluded. Unknown
fields cost no elements. This is not an object, total-memory or general work limit. Existing
unsupported models, including nullable repeated elements, remain unsupported; limits do not change
formatter availability or the facade's dispatch/data-error contracts.

#### Limiting contract construction

`WithContractConstructionCount(int)` limits how many reference-contract instances generated reads
can construct. Use it with decoded-byte, collection-element and wire limits when reading untrusted
saves or messages. The `int.MaxValue` default disables this allowance; negative values become zero.
Finite allowances add one shared accounting object per root reader. Disabled allowances add none.
It does not change public constructors or wire encodings.

Each explicit generated class construction costs one, checked before its constructor or field
initializers run. This includes generated `SkipConstructor` constructors. Immutable reads that
create a temporary instance to obtain constructor defaults and then a final instance cost two.
An immutable read that needs only its final instance costs one. A concrete polymorphic base and
its concrete subtype each cost one when both are constructed. An abstract base costs none;
delegating root and formatter wrappers do not charge again. Struct values cost no constructions.

Supplied merge seeds are reused without a construction charge. Instances created inside a user
constructor or field initializer belong to that user code, even when a later generated read merges
into them. Duplicate message occurrences that are accumulated and decoded once construct one
child. Replaying a construction through a reader copy spends the shared allowance again.

A refused charge faults the reader and clears the generated read's output before that constructor
runs. Earlier accepted work and side effects are not reversed. Successful charges are not refunded
when a later field, constructor or hook fails. Copies, descendants and parent-aware readers share
one allowance; independent roots remain independent. Generated contract reads also refuse readers
that are already malformed before invoking constructors, setters or hooks.

Regenerate precompiled formatters with the generator and runtime from the same package version.
Older generated constructors do not perform these charges. Custom formatters can call
`TryChargeContractConstructions(count)` before constructing their own contract instances.

This allowance counts explicit generated contract construction attempts, not every managed object.
Collection, string, array and URI storage, constructor and hook allocations, custom formatter work,
surrogate conversions and pool internals remain outside it. It does not bound total allocation,
retained capacity or general parsing work, and it does not configure protobuf-net fallback or JSON.

Unknown fields are skipped and are not retained for rewriting, including fields inside known
nested messages. An older model can read a newer save successfully, then drop those fields when
it writes the save again. Keep the original payload for rollback; successful decoding alone does
not prove a lossless rewrite.

`WProtoFacade.TryDeserialize(bytes, limits, out T value)` and `TryDeserializeAs` also accept limits.
They throw `InvalidOperationException` for malformed or over-budget handled payloads; `false` means
an unhandled type. Reader methods return `false` and latch `Malformed`. Invalid UTF-8 is refused.

For WProto-only callers, `WProtoFacade.Serialize(value)` returns an exactly sized `byte[]`,
and `WProtoFacade.Deserialize<T>(bytes)` returns the decoded value. These methods require a
registered formatter: an unsupported declared type, runtime subtype, or concrete-type request
throws `SerializationTypeException`. Codec failures throw `SerializationCorruptDataException`,
with the original error retained in the exception chain; neither method falls back to protobuf-net.
Formatter errors already derived from `SerializationFailureException` propagate unchanged.

`Deserialize<T>(bytes, limits)`, `DeserializeAs<T>(bytes, concreteType)`, and
`DeserializeAs<T>(bytes, concreteType, limits)` offer the same behavior with explicit limits or
concrete-type dispatch. A null concrete type selects the declared type. Empty spans remain valid
for empty contracts; spans do not distinguish a null byte array from an empty one.

The existing `TrySerialize`, `TryDeserialize`, `TryDeserializeAs`, and reusable-buffer
`Serialize(value, ref buffer)` remain dispatch APIs. An unserved request returns `false` or an
unserved `WProtoWriteResult`; a handled codec failure throws. Use them when selecting a fallback
serializer, and use the value-returning methods when a missing formatter must fail explicitly.

Custom formatters must consume the complete payload. Use `TryReadMessage` or
`new WProtoReader(payload, in reader)` to preserve parent limits. For packed fields, use
`TryReadPackedRun(wireType, out reader)` before allocating and decode with that wire type.
Reader copies share the packed and total-field allowances. Reading tags again through a copy spends
additional total-field allowance because it repeats parsing work; ending exactly at the limit is
valid. Copies of an accepted typed packed run replay its prepaid bytes.
Call `reader.MarkMalformed()` when nested decoding or semantic validation fails before returning
`false`, and set the output to `default`. Readers generated by this package version and built-in formatters latch read
failures, including invalid temporal or decimal values, invalid URI text, collection restoration,
map entries, packed readers, subtype dispatch, and formatter forwarding. An unavailable formatter
still makes the facade decline the request before decoding. Failure state belongs to the reader instance;
existing reader copies retain their own state while sharing the work allowances.
Custom allocations remain the formatter's responsibility.

`IWProtoFormatter` implementations must report failure with `false` rather than throw.
If a formatter throws inside `TryWriteMessage`, the writer latches `Faulted`, unwinds its own
nesting frame and propagates the original exception. An enclosing formatter cannot
catch that exception and complete the write successfully. Compound writes may already have
written a tag, reserved prefix or partial payload; discard that output after failure.

Close each token from `TryBeginLengthDelimited` exactly once in reverse opening order, using
the writer session that opened it. A default, foreign, reused, or out-of-order token faults
the writer without changing its bytes or depth. Packed runs also require closing, although
they do not consume nesting depth. Facade and nested message writes reject unclosed fields
and newly constructed replacement writers. A rejected buffer-writer call does not advance the destination;
discard any partial bytes in its writable span. Valid writes keep their existing wire bytes.

`WProtoWriter.TryWriteBytes` accepts input spans that overlap its destination. It copies the
payload before writing its length prefix and uses no temporary storage. This preserves the
input as it exists when the method is called; earlier writes must still leave future input
bytes available. A refused write leaves the buffer and position unchanged and latches a fault.

### Wire compatibility

protobuf-net v2's compiled nullable-byte-enum reader can lose present-zero values even when its
writer matches generated bytes, so do not rely on v2 to read every generated map correctly.

Protobuf has [no canonical byte representation](https://protobuf.dev/programming-guides/serialization-not-canonical/).
Two payloads can decode to the same values without having identical bytes. Decide whether
your game needs value compatibility, byte identity, or both before changing serializers.

| Requirement                             | What to keep stable                                                                                  |
| --------------------------------------- | ---------------------------------------------------------------------------------------------------- |
| Read old player saves                   | Field numbers, wire types, defaults, subtype tags and root/surrogate layouts.                        |
| Let an older client read new data       | Its supported fields and types, unknown-field behavior and required defaults.                        |
| Compare serialized hashes or signatures | Packing, map ordering, omission rules, backend version and complete root encoding.                   |
| Move away from reflection in IL2CPP     | Explicit model declarations, supported closed types and startup registration in the stripped player. |

WallstopProto writes packed repeated scalars by default. Use `IsPacked = false` when
you need to preserve an older unpacked writer. Accepting both forms on read does not
make their bytes or hashes equal.

Pay particular attention to these edge cases when migrating:

- An empty, non-null string or byte array is distinct from null. Test both.
- Default-value omission can turn floating-point negative zero into positive zero.
- A writer may emit members in ascending field-number order rather than declaration order.
- protobuf-net versions differ in omission and reading of some default and nullable map
  values. Identical bytes do not establish that every reader version preserves those values.
- Nullable repeated elements remain unsupported; use a contract that explicitly represents
  the optional element instead of silently dropping it.

Keep a small set of representative released save files as compatibility tests in your
own project. Include every version and reader direction your release policy promises,
plus corrupted and truncated files. Run those tests on the actual player targets before
rolling out a new writer. Preserve the original files when a read or upgrade fails.
