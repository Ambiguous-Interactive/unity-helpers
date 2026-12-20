# Blackman and Vigna generator survey

This .NET 9 experiment compares four candidates from [the generator survey](https://github.com/Ambiguous-Interactive/unity-helpers/issues/1598)
against the package's current random generators. The adapters live only in this host. They copy
their scalar state for in-memory replay and have no save format. They do not add a runtime type,
reserve a subtype number or change a saved stream.

## Candidate algorithms

| Upstream C source                                                   |    State | Native word | Published period | Reference jump distances |
| ------------------------------------------------------------------- | -------: | ----------: | ---------------- | ------------------------ |
| [xoshiro128++](https://prng.di.unimi.it/xoshiro128plusplus.c)       | 128 bits |     32 bits | 2^128 − 1        | 2^64 and 2^96            |
| [xoshiro256++](https://prng.di.unimi.it/xoshiro256plusplus.c)       | 256 bits |     64 bits | 2^256 − 1        | 2^128 and 2^192          |
| [xoroshiro128++](https://prng.di.unimi.it/xoroshiro128plusplus.c)   | 128 bits |     64 bits | 2^128 − 1        | 2^64 and 2^96            |
| [xoroshiro128\*\*](https://prng.di.unimi.it/xoroshiro128starstar.c) | 128 bits |     64 bits | 2^128 − 1        | 2^64 and 2^96            |

The [authors](https://prng.di.unimi.it/) give all four references a public-domain dedication
and explicit permission to use, copy, modify and distribute them. Each adapter implements the
version 1.0 transition and output function. Jump distances describe the reference algorithms.
These adapters expose sequential draws only. The authors report equidistribution in four
dimensions for xoshiro256\*\* and three for xoshiro256++.

The upstream source files used for the vectors had these SHA-256 digests.

```text
920282fcf60da413d5d823b4049b4962db16816de59d5cc63507d816f2938742  splitmix64.c
70987367096e126ca7dc6c04c2566eafe0d83287b3fd74b5e8527b3339f18931  xoroshiro128plusplus.c
8892306ab17ac05401952b42443f14f915e3ccdcc82403ee457626bfc4bebc35  xoroshiro128starstar.c
02ea46a9b9acb5474946a11dfad2c9ecbec7768f3feb05bfdbdd71af3b019982  xoshiro128plusplus.c
c60fa97279fea9da87b0ffa047eccb6f85d66102ce559aaed8bb5a7217809919  xoshiro256plusplus.c
```

## Reproduce the checks

From the repository root, build the host and verify both seeds, both output widths, mixed replay
and the [bit-plane rank test](../../Tests/Runtime/Random/GeneratorBitPlaneLinearityTests.cs).

```bash
survey=Generator~/WallstopStudios.UnityHelpers.RandomSurvey
host="$survey/bin/Release/net9.0/WallstopStudios.UnityHelpers.RandomSurvey"
dotnet build "$survey" -c Release
"$host" --verify
npm run test:random-quality-stream
```

[Known answers](./known-answers.json) contain eight consecutive 64-bit values per seed in
hexadecimal, most significant digit first. To reproduce them from the reference C sources,
set the static state array before calling `next()`. Split the .NET GUID byte array into two
little-endian 64-bit words A and B. The battery seed is `00010203-0405-0607-0809-0a0b0c0d0e0f`.
This gives A = `0607040500010203` and B = `0F0E0D0C0B0A0908`. The second seed is all zeros.

- **xoshiro128++** uses the high and low halves of A followed by the high and low halves of B.
  For an empty GUID, substitute `9E3779B9243F6A88` and `B7E1516285A308D3` before splitting.
  Combine two 32-bit results per vector, first word high.
- **xoshiro256++** uses A and B followed by the first [SplitMix64](https://prng.di.unimi.it/splitmix64.c)
  output seeded separately with A and with B.
- **Both xoroshiro variants** use A and B. For an empty GUID substitute `9E3779B97F4A7C15`
  and `D1B54A32D192ED03`.

Each 64-bit native generator returns its upper half for a 32-bit draw. The survey and scheduled
quality host share the [little-endian writer](../WallstopStudios.UnityHelpers.RandomQuality/RandomByteStream.cs).
The stream test compares its output with the C vectors, including a partial last word.

## Statistical batteries

Run the repository's [PractRand](../../scripts/random-quality/build-practrand.sh) and
[TestU01](../../scripts/random-quality/build-testu01.sh) builds with their weak controls.
Use the resulting binaries on `PATH` and a fresh report directory. The fixed SmallCrush sample
can close its input before the producer uses its full byte budget. Check the driver's status
and the parsed report for every candidate.

```bash
set -eu
reports="$(mktemp -d)"
mkdir "$reports/smallcrush" "$reports/32" "$reports/64"
for name in $("$host" --list)
do
  "$host" --stream "$name" 32 2000000000 |
    wallstop-testu01 SmallCrush > "$reports/smallcrush/$name.txt"
  for width in 32 64
  do
    "$host" --stream "$name" "$width" 8589934592 |
      RNG_test "stdin$width" -tlmin 1KB -tlmax 8GB -multithreaded > "$reports/$width/$name.txt"
  done
done
manifest="$survey/expected-outcomes.json"
python3 scripts/random-quality/testu01_report.py "$reports/smallcrush" "$manifest"
for width in 32 64
do
  python3 scripts/random-quality/evaluate_practrand.py --manifest "$manifest" \
    --reports "$reports/$width" --width "$width" --budget 8GB \
    --command "RNG_test stdin$width -tlmin 1KB -tlmax 8GB -multithreaded" \
    --seed 00010203-0405-0607-0809-0a0b0c0d0e0f
done
```

## Observations

The four candidates passed all 15 SmallCrush statistics on their 32-bit streams with
TestU01 1.2.3. Both widths reached 8 GB each (2^33 bytes per stream) in PractRand 0.95
on 2026-12-20. The table counts intermediate rows marked unusual. There were no
suspicious rows or failures. Every final summary was clean. The package's linearity gate
requires at least 160 independent rows out of 192 for every bit position.

| Candidate        | Lowest rank, 32-bit | Lowest rank, 64-bit | Unusual rows, 32-bit | Unusual rows, 64-bit |
| ---------------- | ------------------: | ------------------: | -------------------: | -------------------: |
| xoshiro128++     |                 190 |                 187 |                    0 |                    1 |
| xoshiro256++     |                 189 |                 188 |                    4 |                    2 |
| xoroshiro128++   |                 190 |                 189 |                    4 |                    1 |
| xoroshiro128\*\* |                 188 |                 188 |                    2 |                    4 |

The [survey manifest](./expected-outcomes.json) records the measured depth for each width.
`Unknown` means that these candidates have no package quality rating. The
[scheduled manifest](../../scripts/random-quality/expected-outcomes.json) covers the released inventory.

## Timing

```bash
DOTNET_TieredCompilation=0 taskset -c 5 "$host" --measure
```

The host caches `PRNG.Instance`, warms both draw loops, checks an allocating control and refuses
any allocation inside a timed draw loop. Each line records one [paired batch](../../Tests/Core/BenchmarkProtocol.cs)
of eight slots in `ABBABAAB` order. A slot repeats chunks of 20 million `IRandom.NextUint` or
`IRandom.NextUlong` calls until it has run for at least one second. The speed ratio is subject
throughput divided by default throughput. The Linux example pins the process to one available
logical CPU. Choose an available CPU on your host.

Require at least two of three batches to meet the protocol's 3% spread limit for each arm.
Use the median of stable ratios. A speed advantage must exceed 5% and agree across stable
batches. Check the default against itself before interpreting comparisons. Its stable ratios
must be within 5% of parity.

An initial run using one chunk per slot covered the four candidates and 13 existing generators.
Only six of 102 batches met the spread limit. Both widths of the self-comparison failed all three
times, so that run supplies no ranking. The one-second minimum tests whether short slots were the
source of the variation. The follow-up retains the default and three 128-bit state controls.

### Decision

On .NET 9.0.22 under Linux x64 on an Intel Core Ultra 9 285K, the sustained trial met the
spread limit in 22 of 48 batches. The control paired the cached default with a separately
seeded instance of the same `Xoshiro256StarStar` class. None of the three 32-bit batches
met the spread limit. The one stable 64-bit batch reported 1.389×, well outside the parity
bound. No timed draw loop allocated managed bytes. The speed comparison remains inconclusive
for all four candidates.

| Candidate        | Stable 32-bit batches | Stable 64-bit batches | Decision                                                                                |
| ---------------- | --------------------: | --------------------: | --------------------------------------------------------------------------------------- |
| xoshiro128++     |                3 of 3 |                0 of 3 | Keep xoshiro128\*\* for its matching period and state size.                             |
| xoshiro256++     |                3 of 3 |                1 of 3 | Keep the default for its matching period and higher dimension of equidistribution.      |
| xoroshiro128++   |                1 of 3 |                2 of 3 | Defer pending reliable evidence of an advantage over existing native 64-bit generators. |
| xoroshiro128\*\* |                3 of 3 |                0 of 3 | Defer for the same reason.                                                              |

Both xoroshiro candidates produce a full 64-bit word in one advance with 128 bits of state.
`XoroShiroRandom` takes two advances per 64-bit word, while `RomuDuo` already offers
one advance at that state size. The results do not establish a new quality, period or
speed advantage across the roster. A repeat should establish parity between separately
allocated instances of the same class before rating a candidate on the target Unity backend.
