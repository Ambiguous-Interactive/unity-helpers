# Random quality byte stream

This host turns a package `IRandom` implementation into deterministic little-endian `uint` bytes for
PractRand, TestU01 adapters, or another external statistical battery. It is test infrastructure under
`Generator~`; Unity ignores it and it is not included in the package.

```bash
dotnet run --project Generator~/WallstopStudios.UnityHelpers.RandomQuality \
  -c Release -- \
  --generator PcgRandom \
  --seed 00010203-0405-0607-0809-0a0b0c0d0e0f \
  --bytes 1073741824 \
  | RNG_test stdin32
```

`--width 64` emits `NextUlong()` draws for `RNG_test stdin64` instead of `NextUint()` draws for
`stdin32`. It exists because `NextUlong` is not `NextUint` rearranged on every generator:
`BlastCircuitRandom`, `RomuDuo`, `Sfc64Random`, `SplitMix64`, `WyRandom` and `Xoshiro256StarStar` answer it from one
raw 64-bit word, so half of that word reaches a caller only through `NextDouble` and `NextLong` and
appears in no 32-bit stream. The scheduled workflow and
[`expected-outcomes.json`](../../scripts/random-quality/expected-outcomes.json) cover both widths in
PractRand. TestU01 consumes the 32-bit stream.

Pass each option once, with a space before its value. The host rejects missing values, unknown
options and duplicates before writing any bytes.

Use `--list` by itself for the explicit generator inventory. `UnityRandom` is deliberately absent because its
state belongs to a live Unity player; the standalone host cannot reproduce that engine-owned stream.
`NativePcgRandom` is deliberately absent because it is a Unity-native value type rather than an
`IRandom` implementation. Unity runtime tests cover its numeric behavior; this host exposes managed
streams that external batteries can consume without Unity collections.
The weak generators remain in the inventory as expected-failure controls.

## Philox vector provenance

The `Philox4x32` entries in
[`raw-stream-vectors.json`](../../scripts/random-quality/raw-stream-vectors.json) come from the
[pinned C++ Random123 implementation](https://github.com/DEShawResearch/random123/blob/9545ff6413f258be2f04c1d319d99aaef7521150/include/Random123/philox.h).
To reproduce each 1 MiB stream, read the seed's `Guid.ToByteArray()` as four little-endian
32-bit integers. Use the first pair as the key. For block numbers 0 through 65,535, call
`r123::Philox4x32()` with counter `{block, 0, seed[2], seed[3]}` and that key.
Write each block's words little-endian in order 0, 1, 2, 3 for width 32 and 1, 0, 3, 2 for
width 64. The latter order follows from putting the first word in the high half of each
`NextUlong()` result before emitting its low byte first.

## Replay a Philox stream in Rust

The [Rust crate](../philox4x32/Cargo.toml) uses no external crates. To verify parity, install
stable Rust with Cargo and the .NET 9 SDK. From the repository root, run the following command.
Cargo works offline. The first .NET build can still need NuGet access.

```bash
cargo test --manifest-path Generator~/philox4x32/Cargo.toml --locked --offline
```

The test checks the [Random123 vectors](https://github.com/DEShawResearch/random123/blob/9545ff6413f258be2f04c1d319d99aaef7521150/tests/kat_vectors)
and compares both raw widths against the C# host. It changes one word in each stream and
checks that the comparison reports the exact position.

For `--generator Philox4x32`, add `--word-index` with an unsigned decimal index to start the host
at any 32-bit word. Index zero is the default. With `--width 64`, the first draw uses that word
as its upper half and the next word as its lower half, even when the index wraps.

## Scheduled battery runs

[`.github/workflows/random-quality.yml`](../../.github/workflows/random-quality.yml) runs this host
against PractRand on a weekly schedule and on manual dispatch. It is never a pull-request gate: a
statistical battery takes minutes per generator and its verdict is a judgement, so the fast
deterministic guard is the per-PR bit-plane linearity test in
`Tests/Runtime/Random/GeneratorBitPlaneLinearityTests.cs` instead.

The workflow pins PractRand by archive URL and SHA-256, builds it from source, caches the build, runs
every name from `--list` for a dispatch-selectable byte budget, records the exact command and seed
next to each report, and uploads the complete per-generator output as an artifact. It then compares
every outcome against
[`scripts/random-quality/expected-outcomes.json`](../../scripts/random-quality/expected-outcomes.json)
and opens or updates a GitHub issue when they disagree.

That manifest is the source of truth for what each generator is expected to do. It records, per
generator, whether it should pass or fail, why, and -- for the expected-failure controls -- `failsBy`,
the smallest length at which a definitive `FAIL` was actually measured. Every generator expected to
pass carries the mirror of that, `cleanThrough`: the largest length at which a clean run was actually
observed. **A pass is only evidence at a depth where something worse would have been caught**, and
`SystemRandom` -- rated `Poor` here -- is clean through 4GB, so the contract test refuses a
`cleanThrough` shallower than the deepest control's `failsBy`. That is currently 8GB, which is also
the workflow's default budget. The threshold matters: a
control that passes is only evidence of a broken harness when the run was long enough to have reached
the length where its failure is known to appear. `SystemRandom`, for instance, survives 4GB and only
fails at 8GB, so a 1GB run reports it as inconclusive rather than as a fault. `DotNetRandom` carries a
null `failsBy` because it reflects into the host `System.Random` and has never been caught inside
16GB, so it is never asserted at all.

The [contract test](../../scripts/tests/test_random_quality_outcomes.py) covers the manifest and
report parser. Run it with `npm run test:random-quality-outcomes`.
