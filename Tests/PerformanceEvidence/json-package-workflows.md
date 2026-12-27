# JSON costs in the editor and sample

The [route inventory](../InternalDocs/json-routes.md) explains which settings, reports and
samples the package reads. These measurements on 2026-12-26 compare the same serializer
with the original types and with their generated contracts. Each test uses the Unity Mono
runtime, compiler and engine assemblies from the indicated version, 2021.3.45f1 or
2022.3.45f1. The measurements cover managed code in a Linux process. They exclude disk I/O,
asset import, editor startup and IL2CPP compilation.

## Operations

- **Profile copy** runs the Normal write and read used by `SpriteSettingsApplierAPI.CloneProfile`.
  The test includes an escaped name, an enum, a pivot and import options. A save or load copies
  each profile. The **profile list** control builds a one-item list and writes it with Normal.
  That root still uses System.Text.Json.
- **Sheet write** serializes `SpriteSheetConfig` with Pretty options. **Sheet read** loads the
  document with Normal options. Both include the texture hash, pivot and cached detection.
- **Validation** calls `ValidationReport.ToJson` with a completed run containing 4 or 128
  findings and non-ASCII text. The table uses indented output.
- **Sample** saves and reloads the same value twice, first as Pretty text with a Normal read
  and then as Fast bytes. The baseline enables fields on its own reusable Fast options so both
  sides do the same work. The released default Fast example wrote an empty object. The baseline
  must include the fields to compare two successful saves.

## Repeated use

Each row reports the median elapsed time and the median number of managed bytes allocated
per operation in each arm. The ratio is the median of the paired time ratios. It can differ
from the ratio of the displayed medians. Wins count pairs in which the generated arm took
less elapsed time. The list row measures the control in the two assemblies.

| Unity  | Operation       | Original µs | Generated µs | Ratio |  Wins | Original B | Generated B |
| ------ | --------------- | ----------: | -----------: | ----: | ----: | ---------: | ----------: |
| 2021.3 | Profile copy    |       29.25 |         8.61 | 3.23x | 13/13 |       3792 |        1840 |
| 2021.3 | Profile list    |       12.12 |        11.75 | 1.01x |  7/13 |       3088 |        3088 |
| 2021.3 | Sheet write     |        6.70 |         3.05 | 2.22x | 13/13 |       1864 |        1024 |
| 2021.3 | Sheet read      |        7.57 |         1.97 | 3.81x | 13/13 |       1160 |         248 |
| 2021.3 | Validation, 4   |       20.94 |         9.47 | 2.27x | 13/13 |       5248 |        4432 |
| 2021.3 | Validation, 128 |      581.10 |       328.49 | 1.81x | 13/13 |     127312 |      123520 |
| 2021.3 | Sample          |       45.32 |        34.84 | 1.33x | 11/13 |       4312 |        3128 |
| 2022.3 | Profile copy    |       26.98 |         8.31 | 3.26x | 13/13 |       3792 |        1840 |
| 2022.3 | Profile list    |       11.81 |        11.92 | 0.98x |  5/13 |       3088 |        3088 |
| 2022.3 | Sheet write     |        6.51 |         3.03 | 2.12x | 13/13 |       1864 |        1024 |
| 2022.3 | Sheet read      |        7.35 |         1.89 | 3.90x | 13/13 |       1160 |         248 |
| 2022.3 | Validation, 4   |       20.16 |         8.96 | 2.25x | 13/13 |       5248 |        4432 |
| 2022.3 | Validation, 128 |      571.06 |       275.91 | 2.07x | 13/13 |     127312 |      123520 |
| 2022.3 | Sample          |       41.12 |        33.07 | 1.23x | 11/13 |       4312 |        3128 |

Each editor operation first runs 24 warm-up pairs. The sample runs 250. Each of the next
13 rounds uses four batches, alternating A B B A and B A A B. A is the original type. Each round
uses the mean of the two batches per arm. The batch sizes in table order are 110, 72, 208,
220, 80, 6 and 160. Both arms consume the results and check their work. The host measures
elapsed ticks with `Stopwatch` and allocations with `GC.GetAllocatedBytesForCurrentThread`.
The control measured zero allocated bytes with no work and 4,128 bytes for a 4 KiB array.

There is no consistent improvement on the list control. In a separate control, serializing the
same list type with and without registration allocated 3,088 bytes per operation on both versions.

## First use

Seven pairs of fresh processes alternate which arm runs first. Common options are initialized
before timing. Each generated arm pays for its own registration. The editor rows charge each
operation the entire cost of registering all six editor classes once, including its allocations.

| Unity  | Operation       | Original ms | Generated ms | Ratio | Wins | Original B | Generated B |
| ------ | --------------- | ----------: | -----------: | ----: | ---: | ---------: | ----------: |
| 2021.3 | Profile copy    |       89.16 |        64.17 | 1.37x |  7/7 |     322016 |      184272 |
| 2021.3 | Sheet write     |       52.62 |        40.77 | 1.27x |  7/7 |     168856 |      105736 |
| 2021.3 | Sheet read      |       57.39 |        37.19 | 1.44x |  7/7 |     158616 |       77576 |
| 2021.3 | Validation, 4   |       49.35 |        31.28 | 1.70x |  7/7 |     230048 |       90640 |
| 2021.3 | Validation, 128 |       54.15 |        30.98 | 1.75x |  7/7 |     448832 |      324512 |
| 2021.3 | Sample          |       99.19 |        47.92 | 2.17x |  7/7 |     216984 |       98568 |
| 2022.3 | Profile copy    |       86.15 |        62.01 | 1.39x |  7/7 |     322016 |      184272 |
| 2022.3 | Sheet write     |       52.07 |        39.37 | 1.32x |  7/7 |     168856 |      105736 |
| 2022.3 | Sheet read      |       58.21 |        34.74 | 1.69x |  7/7 |     158616 |       77576 |
| 2022.3 | Validation, 4   |       51.21 |        28.94 | 1.79x |  7/7 |     230048 |       90640 |
| 2022.3 | Validation, 128 |       49.64 |        30.15 | 1.65x |  7/7 |     450528 |      324512 |
| 2022.3 | Sample          |      111.04 |        56.65 | 1.98x |  7/7 |     216984 |       98568 |

## First use including serializer setup

A second trial starts seven new process pairs for each editor operation. It includes the first
initialization of the JSON options and the same registration charge. Most of this time is common
setup. In particular, the first profile copy was faster in only four of seven pairs on 2021.3.

| Unity  | Operation       | Original ms | Generated ms | Ratio | Wins | Original B | Generated B |
| ------ | --------------- | ----------: | -----------: | ----: | ---: | ---------: | ----------: |
| 2021.3 | Profile copy    |      250.17 |       236.51 | 1.06x |  4/7 |     708864 |      570816 |
| 2021.3 | Sheet write     |      220.07 |       179.27 | 1.11x |  7/7 |     555656 |      492280 |
| 2021.3 | Sheet read      |      221.48 |       175.97 | 1.23x |  7/7 |     545416 |      464120 |
| 2021.3 | Validation, 4   |      219.73 |       155.46 | 1.27x |  7/7 |     616896 |      477184 |
| 2021.3 | Validation, 128 |      183.13 |       163.57 | 1.17x |  6/7 |     835632 |      711056 |
| 2022.3 | Profile copy    |      225.96 |       185.74 | 1.20x |  7/7 |     707992 |      571736 |
| 2022.3 | Sheet write     |      184.25 |       173.06 | 1.08x |  6/7 |     558224 |      493200 |
| 2022.3 | Sheet read      |      185.83 |       159.41 | 1.15x |  7/7 |     546336 |      465040 |
| 2022.3 | Validation, 4   |      178.66 |       151.37 | 1.21x |  6/7 |     617768 |      478104 |
| 2022.3 | Validation, 128 |      173.51 |       152.54 | 1.12x |  6/7 |     838200 |      711976 |

## Build costs

Using the same Unity compiler and assembly name, compile the editor sources eight times per
version in A B B A then B A A B order. These builds include 330 editor files and omit the two
that depend on uGUI. Each pair compares consecutive builds of the two arms. The table shows the
median elapsed time of each arm and the median and range of paired percentage changes.

| Unity  | Original s | Generated s | Median change | Paired range     |
| ------ | ---------: | ----------: | ------------: | ---------------- |
| 2021.3 |       9.36 |        9.46 |         +2.3% | -16.9% to +18.5% |
| 2022.3 |      11.72 |       11.30 |         -1.7% | -25.5% to +5.8%  |

The timings vary too much to infer a consistent change in compile time. On both versions the
six contracts added 62,102 bytes of generated C# and 12,288 bytes to the managed editor
assembly, from 1,856,512 to 1,868,800 bytes. The updated sample, including the checks on the
loaded data, grew from 5,632 to 7,680 bytes in a separate build. Player size after stripping
and native code generation may differ.

## Interpreting the results

The profile copy, sheet write, sheet read and validation output improved on both runtimes.
The sample used 1,184 fewer bytes per operation and ran faster in 11 of 13 repeated rounds
on each version. Both sample arms initialized the same custom Fast options before timing.
The initial cost applies once per process. Large reports still need to build the output
document and strings, so their relative allocation reduction is smaller. These are results for
the measured operations and inputs. Measure your own workloads before adopting a contract.

[Generated JSON and custom converters](./json-codegen-performance.md) describes the separate
synthetic save comparison. [The JSON guide](../../docs/features/serialization/serialization.md#generated-json-code)
covers eligibility, options and fallback behavior.
