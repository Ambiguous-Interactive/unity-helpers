# Random Number Generator Performance Benchmarks

Use the tables below as historical measurements, then profile the random operations your game
actually calls. Throughput, statistical quality and replay compatibility answer different questions.
A fast raw integer draw does not establish the cost or behavior of a bounded or Gaussian sample.

## How the Speed column is measured

The ops/s columns measure generators sequentially on one machine. Machine load can change between
measurements, so use them as local throughput observations rather than a universal ranking.

The **Speed** column uses paired comparisons against `IllusionFlow`, with alternating measurement
order and repeated readings. When readings vary by more than 3%, the benchmark falls back to an
unpaired measurement and reports that limitation. Device, backend and workload differences still
matter even for a stable paired result.

<a id="two-batteries-because-they-ask-different-questions"></a>

## Statistical quality

**PractRand** tests a byte stream up to a reported depth, such as 8 GB. **TestU01 SmallCrush** runs
a smaller fixed set of statistical tests. Passing one does not imply passing the other, and neither
proves suitability for every use. The descriptions distinguish observed outcomes from unmeasured
claims.

On 2026-12-20, `Sfc64Random` reached 8 GB at each width without a PractRand 0.95 failure.
There were two intermediate unusual rows at 32 bits and one at 64 bits. The final summaries were
clean. Its 32-bit stream passed all 15 TestU01 1.2.3 SmallCrush statistics using the
[scheduled seed](../../scripts/random-quality/expected-outcomes.json). The
[candidate survey](../../Generator~/WallstopStudios.UnityHelpers.RandomSurvey/README.md)
records separate results for four experimental Blackman and Vigna generators.

Isolated SmallCrush p-values can occur by chance. The historical comparison used a failure
threshold below `1e-10`; weaker deviations were recorded separately. Do not interpret a single
passing statistical run as a cryptographic guarantee.

Whole-inventory SmallCrush, 2026-08-26, seed `00010203-0405-0607-0809-0a0b0c0d0e0f`, 908 MB and
6.3 s of CPU per generator:

- **Every generator rated `Good` or better passed.**
- Four recorded-weak generators failed decisively, most of their statistics at `eps`:
  `LinearCongruentialGenerator`, `WDoomRandom`, `WaveSplatRandom`, `XorShiftRandom`.
- Three recorded-weak generators passed: `DotNetRandom`, `SquirrelRandom`, `SystemRandom`.
  SmallCrush is the shallower instrument, so that is inconclusive rather than a contradiction of
  their rating.

> The `NextUlong`, `NextLong` and `NextDouble` columns below predate the one-advance-per-64-bit-draw
> change to `BlastCircuitRandom`, `RomuDuo`, `SplitMix64`, `WyRandom` and `Xoshiro256StarStar`, which
> is measured at 2.49x on Unity 6000.4.6f1 (Mono). They refresh the next time
> `RandomPerformanceTests.Benchmark` runs.

## Philox4x32 indexed replay

This 2026-12-20 comparison covers the .NET 9.0.22 Release host on an Intel Core Ultra 9 285K
Linux x64 VM. Unity player timings remain separate. The feature is random access by address.
A lookup costs ten rounds at every distance. The adapter evaluates one block for every four
consecutive 32-bit draws.

| Generator    | Quality   | Address space                 | Logical state                                                 | Streams      | Access                                      |
| ------------ | --------- | ----------------------------- | ------------------------------------------------------------- | ------------ | ------------------------------------------- |
| `Philox4x32` | Excellent | 2^64 words per adapter stream | 24 bytes plus a 16-byte derived block and shared base buffers | 2^64 per key | `Draw`, `DrawBlock` or sequential `IRandom` |

For seed `00010203-0405-0607-0809-0a0b0c0d0e0f` the bit-plane gate passed both widths.
PractRand 0.95 reached 8 GiB per width, with one unusual row at 32 bits and six at 64 bits,
and no failures. TestU01 1.2.3 SmallCrush passed all 15 statistics at 32 bits.
`XorShiftRandom` failed as expected in both batteries. See the
[manifest](../../scripts/random-quality/expected-outcomes.json) and
[reference stream procedure](../../Generator~/WallstopStudios.UnityHelpers.RandomQuality/README.md#philox-vector-provenance).

The local harness linked `Tests/Core/BenchmarkProtocol.cs` and cached `PRNG.Instance`
(`Xoshiro256StarStar`) as an `IRandom` reference. Each side warmed up and added returned
words to a checksum. Both dense and sparse Philox checksums had to agree with a seeded adapter
before measurement. Dense slots processed 20 million words per chunk. Sparse slots selected
every 64th word starting at index 63, for 1.25 million queries per chunk. The reference advanced
63 times before each selected draw. This compares access patterns across different streams.

Every run pinned the host to one CPU and disabled tiered compilation. Each comparison used
one `ABBABAAB` batch with a 3% maximum spread on each side. The first single-chunk run
exceeded that limit in all four comparisons. The second run repeated complete chunks for
at least 3.5 seconds per slot.

The sparse comparison still exceeded the spread limit at 3.5 seconds. A final batch increased
the sparse minimum to 12 seconds to test whether longer samples would absorb the variation.
Each throughput cell lists four slots in millions of requested words per second. The ratio
is the geometric mean of Philox throughput divided by the default. A ratio above 1 favors Philox.

| Access                | Minimum slot | Default                        | Philox                         | Default / Philox spread | Ratio        |
| --------------------- | ------------ | ------------------------------ | ------------------------------ | ----------------------- | ------------ |
| Adapter               | 1 chunk      | 268.47, 816.83, 834.75, 300.25 | 198.32, 105.76, 119, 126.31    | 210.92% / 87.51%        | Inconclusive |
| Single `Draw`         | 1 chunk      | 822.93, 918.21, 854.61, 813.55 | 64.95, 62.56, 92.47, 82.45     | 12.86% / 47.81%         | Inconclusive |
| All `DrawBlock` lanes | 1 chunk      | 837.31, 650.43, 937.84, 916.95 | 236.26, 410.74, 370.07, 377.1  | 44.19% / 73.85%         | Inconclusive |
| Every 64th word       | 1 chunk      | 8.92, 9.11, 13.37, 12.97       | 104.08, 111.03, 101.65, 105.31 | 49.80% / 9.23%          | Inconclusive |
| Adapter               | 3.5 s        | 916.89, 926.97, 930.07, 931.34 | 219.46, 218.97, 219.89, 220.03 | 1.58% / 0.48%           | 0.2371x      |
| Single `Draw`         | 3.5 s        | 926.38, 932.18, 932.04, 934.39 | 109.87, 110.22, 109.49, 109.77 | 0.86% / 0.67%           | 0.1179x      |
| All `DrawBlock` lanes | 3.5 s        | 931.48, 928.8, 932.35, 938.24  | 432.19, 429.06, 434.3, 436.34  | 1.02% / 1.70%           | 0.4642x      |
| Every 64th word       | 3.5 s        | 13.52, 13.19, 13.49, 12.95     | 102.17, 106.52, 109.98, 103.33 | 4.46% / 7.64%           | Inconclusive |
| Every 64th word       | 12 s         | 11.21, 11.33, 10.54, 11.51     | 104.58, 106.63, 97.15, 109.11  | 9.20% / 12.31%          | Inconclusive |

Each slot allocated zero managed bytes on the measured thread. The allocation control
reported 1,048 bytes for a 1,024-byte array. The sequential adapter missed the 90% throughput
threshold for a default replacement. Keep `PRNG.Instance` for general use.
The sparse run remained inconclusive. The benefit established for indexed replay is constant
work per address regardless of distance. These results cannot establish a sparse speedup.

### Reproduce the indexed replay comparison

Build the [isolated host](../../Generator~/WallstopStudios.UnityHelpers.PhiloxBench/Program.cs)
from the repository root. `--smoke` checks the allocation control, compares dense and sparse
checksums across the Philox entry points and exercises the default generator without timing.
The pinned C++ reference gives `D0446E08` for the dense chunk and `C46D6CD1` for the sparse
chunk when summing the requested words modulo 2^32. The thread-local default uses a fresh seed,
so its checksum varies between runs.

Each measured pair warms both arms for one full chunk before `BenchmarkProtocol.MeasurePaired`
settles the heap for each slot. The host prints every slot's checksum and managed allocation count.

```bash
project=Generator~/WallstopStudios.UnityHelpers.PhiloxBench
dotnet build "$project" -c Release
bench="$project/bin/Release/net9.0/WallstopStudios.UnityHelpers.PhiloxBench"
"$bench" --smoke
DOTNET_TieredCompilation=0 taskset -c 4 "$bench" --all 0
DOTNET_TieredCompilation=0 taskset -c 4 "$bench" --all 3.5
DOTNET_TieredCompilation=0 taskset -c 4 "$bench" --sparse 12
```

The commands above use Linux CPU 4. Select an available CPU on your machine. The numeric argument
sets minimum seconds per slot. Zero runs one chunk. `--dense` selects the adapter, `Draw` and
`DrawBlock` comparisons. `--sparse` selects the stride test. `--all` runs both groups in that order.

<!-- RANDOM_BENCHMARKS_START -->

## Summary (fastest first)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Random</th>
      <th align="right">NextUint (ops/s)</th>
      <th align="left">Speed</th>
      <th align="left">Quality</th>
      <th align="left">Notes</th>
    </tr>
  </thead>
  <tbody>
    <tr><td>LinearCongruentialGenerator</td><td align="right">1,238,600,000</td><td data-sort-value="6">Fastest</td><td data-sort-value="5">Poor</td><td>Numerical Recipes &#39;quick and dirty&#39; LCG (a=1664525, c=1013904223, m=2^32) returning the raw state, so bit k has period only 2^(k+1) -- measured linear complexity of bit k is 2^k+1, and bit 0 simply alternates. Cosmetic use only.</td></tr>
    <tr><td>WaveSplatRandom</td><td align="right">1,126,300,000</td><td data-sort-value="5">Very Fast</td><td data-sort-value="6">Experimental</td><td>Single-word chaotic generator; author notes period 2^64 but provides no formal test results—treat as experimental.</td></tr>
    <tr><td>XoroShiroRandom</td><td align="right">1,024,600,000</td><td data-sort-value="5">Very Fast</td><td data-sort-value="3">Good</td><td>xoroshiro128+, returning the high 32 bits -- the half its authors recommend. The discarded low half is linear (bit 0 has linear complexity exactly 128); no output bit of the returned half is. A 64-bit draw costs two state advances, because a + scrambler has no strong 64-bit word to return. <a href="https://prng.di.unimi.it/xoroshiro128plus.c">Blackman &amp; Vigna 2018</a></td></tr>
    <tr><td>BlastCircuitRandom</td><td align="right">1,023,900,000</td><td data-sort-value="5">Very Fast</td><td data-sort-value="3">Good</td><td>Chaotic ARX mixer rather than a proven statistically optimal generator. Verified here: PractRand 0.95 clean through 8GB, the depth at which SystemRandom fails.</td></tr>
    <tr><td>RomuDuo</td><td align="right">943,800,000</td><td data-sort-value="5">Very Fast</td><td data-sort-value="3">Good</td><td>Published romuDuo: the ROMU multiplier with the ROTL(y,36) + ROTL(y,15) - x update. NextUint returns the low 32 bits of the 64-bit word. <a href="https://arxiv.org/pdf/2002.11331">Overton 2020</a></td></tr>
    <tr><td>Sfc64Random</td><td align="right">941,700,000</td><td data-sort-value="5">Very Fast</td><td data-sort-value="2">Very Good</td><td>sfc64 (Small Fast Chaotic): three 64-bit words plus a draw counter, seeded by the canonical twelve-draw warm-up. NextUint returns the upper half of the output word, where every mixed bit arrives. <a href="https://gist.github.com/imneme/f1f7821f07cf76504a97f6537c818083">O&#39;Neill 2018 (Doty-Humphrey&#39;s SFC)</a></td></tr>
    <tr><td>SplitMix64</td><td align="right">912,200,000</td><td data-sort-value="4">Fast</td><td data-sort-value="2">Very Good</td><td>SplitMix64 mixer; Vigna reports passing TestU01 BigCrush. <a href="https://prng.di.unimi.it/splitmix64.c">Vigna 2015</a></td></tr>
    <tr><td>FlurryBurstRandom</td><td align="right">905,800,000</td><td data-sort-value="4">Fast</td><td data-sort-value="1">Excellent</td><td>Six-word ARX-style generator tuned for all-around use. Verified here: PractRand 0.95 clean through 8GB, the depth at which SystemRandom fails. The author reports TestU01 BigCrush passes; that run cannot be checked -- the upstream repository is offline.</td></tr>
    <tr><td>PcgRandom</td><td align="right">896,800,000</td><td data-sort-value="4">Fast</td><td data-sort-value="1">Excellent</td><td>PCG XSH RR 64/32 variant; passes TestU01 BigCrush and PractRand in published results. <a href="https://www.pcg-random.org/paper.html">O&#39;Neill 2014</a></td></tr>
    <tr><td>IllusionFlow</td><td align="right">871,600,000</td><td data-sort-value="4">Fast</td><td data-sort-value="1">Excellent</td><td>Five-word rotate/xor/add generator driven by a 32-bit Weyl counter. Verified here: PractRand 0.95 clean through 8GB, the depth at which SystemRandom fails. The author reports 64GB; that run cannot be checked -- the upstream repository is offline.</td></tr>
    <tr><td>XorShiftRandom</td><td align="right">862,300,000</td><td data-sort-value="4">Fast</td><td data-sort-value="4">Fair</td><td>Classic 32-bit xorshift; known to fail portions of TestU01 and PractRand, acceptable for lightweight effects only. <a href="https://doi.org/10.18637/jss.v008.i14">Marsaglia 2003</a></td></tr>
    <tr><td>StormDropRandom</td><td align="right">696,800,000</td><td data-sort-value="4">Fast</td><td data-sort-value="1">Excellent</td><td>Large-state ARX generator over a 1024-word (4 KB) ring buffer with two 32-bit control words. Verified here: PractRand 0.95 clean through 8GB, the depth at which SystemRandom fails. The author&#39;s own results cannot be checked -- the upstream repository is offline.</td></tr>
    <tr><td>Xoshiro256StarStar</td><td align="right">606,600,000</td><td data-sort-value="3">Moderate</td><td data-sort-value="1">Excellent</td><td>xoshiro256** 1.0; the ** scrambler leaves no weak bit, and the native 64-bit word means NextUlong costs one state advance instead of the two every other 64-bit generator here needs. <a href="https://prng.di.unimi.it/xoshiro256starstar.c">Blackman &amp; Vigna 2018</a></td></tr>
    <tr><td>Xoshiro128StarStar</td><td align="right">599,100,000</td><td data-sort-value="3">Moderate</td><td data-sort-value="1">Excellent</td><td>xoshiro128** 1.1; the ** scrambler leaves no weak bit, so NextBool and low-bit masks are as strong as the full word. Native 32-bit output, so NextUint discards nothing. <a href="https://prng.di.unimi.it/xoshiro128starstar.c">Blackman &amp; Vigna 2018</a></td></tr>
    <tr><td>WyRandom</td><td align="right">441,400,000</td><td data-sort-value="3">Moderate</td><td data-sort-value="2">Very Good</td><td>Wyhash v1 .NET port; raw 64-bit draws match cocowalla&#39;s WyRng for the same ulong seed. <a href="https://github.com/cocowalla/wyhash-dotnet">cocowalla 2019 (Wang Yi&#39;s wyrand)</a></td></tr>
    <tr><td>SquirrelRandom</td><td align="right">406,400,000</td><td data-sort-value="2">Slow</td><td data-sort-value="4">Fair</td><td>Hash-based generator built on Squirrel3. Measured: fails PractRand 0.95 FPF-14+6/16 at 1GB, reproducibly across four seeds. Good equidistribution for the table lookups it was designed for; not a general-purpose stream. <a href="https://youtu.be/LWFzPP8ZbdU?t=2673">Squirrel Eiserloh</a></td></tr>
    <tr><td>PhotonSpinRandom</td><td align="right">254,100,000</td><td data-sort-value="2">Slow</td><td data-sort-value="1">Excellent</td><td>SHISHUA-inspired generator. Verified here: PractRand 0.95 clean through 8GB, the depth at which SystemRandom fails. The author reports 128GB; that run cannot be checked -- the upstream repository is offline.</td></tr>
    <tr><td>WDoomRandom</td><td align="right">200,100,000</td><td data-sort-value="1">Very Slow</td><td data-sort-value="5">Poor</td><td>Index-into-array generator over a fixed 1024-entry table of 32-bit values. One entry serves one NextUint, so the period is exactly 1024 draws. Deterministic by design, not statistically random.</td></tr>
    <tr><td>UnityRandom</td><td align="right">131,000,000</td><td data-sort-value="1">Very Slow</td><td data-sort-value="4">Fair</td><td>Mirrors UnityEngine.Random, documented by Unity as Xorshift 128; suitable for legacy compatibility but not high-stakes simulation. <a href="https://docs.unity3d.com/ScriptReference/Random.html">UnityEngine.Random</a></td></tr>
    <tr><td>SystemRandom</td><td align="right">63,200,000</td><td data-sort-value="1">Very Slow</td><td data-sort-value="5">Poor</td><td>Reimplements the classic .NET System.Random algorithm (Knuth subtractive lagged-Fibonacci, mod 2^31-1) so its sequence is serializable and stable across runtimes. Fails modern statistical batteries. <a href="https://nullprogram.com/blog/2017/09/21/">System.Random considered harmful</a></td></tr>
    <tr><td>DotNetRandom</td><td align="right">58,700,000</td><td data-sort-value="1">Very Slow</td><td data-sort-value="5">Poor</td><td>Wraps System.Random, which on Mono and for seeded .NET Core is Knuth&#39;s subtractive lagged-Fibonacci generator (mod 2^31-1), not an LCG. The sequence is runtime-dependent, so do not rely on it for cross-platform determinism. <a href="https://nullprogram.com/blog/2017/09/21/">System.Random considered harmful</a></td></tr>
  </tbody>
</table>

## Detailed Metrics

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Random</th>
      <th align="right">NextBool</th>
      <th align="right">Next</th>
      <th align="right">NextUint</th>
      <th align="right">NextFloat</th>
      <th align="right">NextDouble</th>
      <th align="right">NextUint (Range)</th>
      <th align="right">NextInt (Range)</th>
    </tr>
  </thead>
  <tbody>
    <tr><td>LinearCongruentialGenerator</td><td align="right">777,900,000</td><td align="right">676,100,000</td><td align="right">1,238,600,000</td><td align="right">171,900,000</td><td align="right">369,900,000</td><td align="right">492,500,000</td><td align="right">391,400,000</td></tr>
    <tr><td>WaveSplatRandom</td><td align="right">773,400,000</td><td align="right">591,500,000</td><td align="right">1,126,300,000</td><td align="right">173,600,000</td><td align="right">380,000,000</td><td align="right">438,000,000</td><td align="right">399,500,000</td></tr>
    <tr><td>XoroShiroRandom</td><td align="right">767,000,000</td><td align="right">552,600,000</td><td align="right">1,024,600,000</td><td align="right">166,900,000</td><td align="right">347,400,000</td><td align="right">423,800,000</td><td align="right">363,900,000</td></tr>
    <tr><td>BlastCircuitRandom</td><td align="right">750,900,000</td><td align="right">525,800,000</td><td align="right">1,023,900,000</td><td align="right">166,700,000</td><td align="right">580,000,000</td><td align="right">410,100,000</td><td align="right">339,900,000</td></tr>
    <tr><td>RomuDuo</td><td align="right">778,700,000</td><td align="right">554,300,000</td><td align="right">943,800,000</td><td align="right">169,000,000</td><td align="right">580,800,000</td><td align="right">428,300,000</td><td align="right">389,100,000</td></tr>
    <tr><td>Sfc64Random</td><td align="right">742,800,000</td><td align="right">537,200,000</td><td align="right">941,700,000</td><td align="right">164,600,000</td><td align="right">566,700,000</td><td align="right">392,300,000</td><td align="right">352,200,000</td></tr>
    <tr><td>SplitMix64</td><td align="right">768,600,000</td><td align="right">571,400,000</td><td align="right">912,200,000</td><td align="right">164,300,000</td><td align="right">561,600,000</td><td align="right">411,700,000</td><td align="right">379,600,000</td></tr>
    <tr><td>FlurryBurstRandom</td><td align="right">749,300,000</td><td align="right">546,800,000</td><td align="right">905,800,000</td><td align="right">172,000,000</td><td align="right">293,200,000</td><td align="right">386,100,000</td><td align="right">340,300,000</td></tr>
    <tr><td>PcgRandom</td><td align="right">754,600,000</td><td align="right">545,900,000</td><td align="right">896,800,000</td><td align="right">165,600,000</td><td align="right">321,100,000</td><td align="right">376,200,000</td><td align="right">361,000,000</td></tr>
    <tr><td>IllusionFlow</td><td align="right">775,800,000</td><td align="right">521,800,000</td><td align="right">871,600,000</td><td align="right">165,700,000</td><td align="right">296,400,000</td><td align="right">371,900,000</td><td align="right">338,100,000</td></tr>
    <tr><td>XorShiftRandom</td><td align="right">756,400,000</td><td align="right">620,200,000</td><td align="right">862,300,000</td><td align="right">173,200,000</td><td align="right">364,300,000</td><td align="right">424,800,000</td><td align="right">365,900,000</td></tr>
    <tr><td>StormDropRandom</td><td align="right">744,600,000</td><td align="right">458,000,000</td><td align="right">696,800,000</td><td align="right">166,600,000</td><td align="right">253,600,000</td><td align="right">341,900,000</td><td align="right">309,800,000</td></tr>
    <tr><td>Xoshiro256StarStar</td><td align="right">738,900,000</td><td align="right">461,900,000</td><td align="right">606,600,000</td><td align="right">175,100,000</td><td align="right">539,700,000</td><td align="right">354,900,000</td><td align="right">320,200,000</td></tr>
    <tr><td>Xoshiro128StarStar</td><td align="right">760,000,000</td><td align="right">470,300,000</td><td align="right">599,100,000</td><td align="right">166,300,000</td><td align="right">264,900,000</td><td align="right">359,300,000</td><td align="right">324,800,000</td></tr>
    <tr><td>WyRandom</td><td align="right">744,200,000</td><td align="right">338,400,000</td><td align="right">441,400,000</td><td align="right">157,900,000</td><td align="right">360,200,000</td><td align="right">264,600,000</td><td align="right">228,100,000</td></tr>
    <tr><td>SquirrelRandom</td><td align="right">739,500,000</td><td align="right">391,400,000</td><td align="right">406,400,000</td><td align="right">162,400,000</td><td align="right">191,100,000</td><td align="right">302,800,000</td><td align="right">288,600,000</td></tr>
    <tr><td>PhotonSpinRandom</td><td align="right">688,600,000</td><td align="right">228,800,000</td><td align="right">254,100,000</td><td align="right">116,300,000</td><td align="right">112,800,000</td><td align="right">201,700,000</td><td align="right">184,000,000</td></tr>
    <tr><td>WDoomRandom</td><td align="right">698,400,000</td><td align="right">210,400,000</td><td align="right">200,100,000</td><td align="right">138,200,000</td><td align="right">105,900,000</td><td align="right">207,700,000</td><td align="right">200,600,000</td></tr>
    <tr><td>UnityRandom</td><td align="right">686,200,000</td><td align="right">122,000,000</td><td align="right">131,000,000</td><td align="right">78,500,000</td><td align="right">60,000,000</td><td align="right">117,800,000</td><td align="right">119,300,000</td></tr>
    <tr><td>SystemRandom</td><td align="right">138,300,000</td><td align="right">142,900,000</td><td align="right">63,200,000</td><td align="right">128,400,000</td><td align="right">131,100,000</td><td align="right">57,800,000</td><td align="right">56,800,000</td></tr>
    <tr><td>DotNetRandom</td><td align="right">531,500,000</td><td align="right">54,800,000</td><td align="right">58,700,000</td><td align="right">44,800,000</td><td align="right">27,400,000</td><td align="right">53,100,000</td><td align="right">44,600,000</td></tr>
  </tbody>
</table>
<!-- RANDOM_BENCHMARKS_END -->

<a id="generators-added-since-the-last-benchmark-run"></a>

## Choose a generator for your game

Use the tables to compare the measured operations, then read the
[random generator guide](../../docs/features/utilities/random-generators.md) for the current generator
choices and APIs. A generator added after the recorded benchmark run may be absent from these
tables. Absence is not a quality or speed rating.

The `NextUint` column measures raw 32-bit draws. Bounded integers, floating-point transforms,
weighted selection and Gaussian draws do different work. Compare the operation your game uses,
and profile it on your target device and scripting backend before changing generators for speed.

Statistical quality is separate from throughput. A clean finite test stream is not a guarantee
for every seed or workload. The quality descriptions above refer to the tested 32-bit streams;
a 64-bit draw can use a different part or ordering of a generator's state. These generators are
not cryptographic random sources.

## Raw-stream compatibility

A raw stream is the sequence returned by unbounded `NextUint()` or `NextUlong()` calls. It is
separate from bounded sampling, which can consume more than one raw draw when rejecting a value.
Changing the bounds, operation order or failure policy can therefore change later results even
when the underlying raw stream stays the same.

For deterministic gameplay, record the generator type, seed or saved state, package version and
call order. Save a snapshot when you need to resume partway through a stream: a seed alone does
not include cached Gaussian, bit or byte state. See
[saving and restoring random state](../../docs/features/utilities/random-generators.md#saving-and-restoring-a-generator)
for the snapshot APIs.

| Generator family           | Replay consideration                                                                                                   |
| -------------------------- | ---------------------------------------------------------------------------------------------------------------------- |
| Package-managed generators | Keep the generator and saved state format consistent; check retained replays when upgrading.                           |
| `NativePcgRandom`          | Value copies preserve its state, including partially consumed bit reservoirs; it has no `RandomState` or protobuf API. |
| `UnityRandom`              | Follows the running Unity engine; do not assume identical engine streams or snapshot payloads across Unity versions.   |
| `DotNetRandom`             | Wraps `System.Random`; its sequence depends on the runtime.                                                            |
| `WDoomRandom`              | Deliberately repeats a fixed table; use only when that deterministic behavior is intended.                             |

Raw-stream compatibility does not establish statistical quality, throughput or allocation cost.
Validate each property that your game depends on, including mixed sampling calls and retained
saves, on the backends you ship.

## Refreshing these numbers

The package publishes refreshed tables after its benchmark workflow completes. To measure your
own project, run `RandomPerformanceTests.Benchmark` in Unity's Test Runner with the package tests
enabled. Keep the Unity version, backend and device with your results so later comparisons use
the same environment.
