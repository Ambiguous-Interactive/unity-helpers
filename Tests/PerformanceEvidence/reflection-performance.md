# Reflection Performance Benchmarks

Use this page to compare repeated member access after setup. For choosing an overload and handling
stripped players, start with the [Reflection Helpers guide](../../docs/features/utilities/reflection-helpers.md).

## Read the results

- **Boxed access** accepts or returns `object`. Value types may box; method calls may need argument arrays.
- **Typed access** uses known receiver, parameter and return types. Direct delegates can avoid
  those costs, but reflection fallback paths can still box or allocate.
- **Speedup vs Reflection** compares the helper with the reflection operation in that row.
  A ratio below `1x` means the helper was slower.
- **Speedup vs Delegate** compares typed helpers with an ordinary delegate. It does not compare
  with direct field access or prove a benefit for a complete game system.

The historical Windows report below was generated on the displayed date. It does not record a
Unity version, scripting backend, CPU identity, uncertainty interval or allocation result here.
Treat its values as examples of how costs vary, not as current cross-platform guarantees.
For example, the default boxed instance property getter reports `0.20x` reflection throughput;
the default typed instance field getter reports `0.87x` ordinary delegate throughput.

## Choose for your target

Editor and Mono builds can use dynamic IL or compiled expressions. Member-specific strategy order
varies, and unsupported paths fall back. IL2CPP and player WebGL disable runtime IL emission and
expression compilation; compatible methods can still bind directly to delegates, while other
operations use reflection wrappers. A heading such as “Reflection Fallback” does not imply that
every typed method in that section uses `MethodInfo.Invoke`.

Measure member discovery, delegate setup and warmed invocation separately. Then measure the whole
consumer operation on your actual backend with your shipping stripping level. Preserve reflected
members and verify lookup before interpreting timings. See
[Reading Performance Measurements](./baseline-tests-performance.md) for comparison limits.

## Why ReflectionHelpers keeps its discovery path

`ReflectionHelpers` keeps its existing type and member discovery implementation. Discovery runs
once per type-list request, outside per-frame and per-access hot paths; warm member requests use the
existing field and accessor caches, and hot callers materialize the deferred sequence once and cache that collection instead of asking again
on every update. The file's single `System.Linq` import is `System.Linq.Expressions`, which builds
the compiled-accessor fallback on platforms that allow expression compilation. The production LINQ
gate records that import as an explicit, counted exception rather than forcing a handwritten
expression builder that would have to match the BCL implementation.

Sections with `_No benchmark data generated yet._` provide no measurements for that operating
system. An operating-system heading alone does not establish Mono or IL2CPP coverage.

### Attributed-property query: yield versus struct enumerable

`GetPropertiesWithAttributeEnumerable` is an additive struct-enumerable alternative to
`GetPropertiesWithAttribute`. The existing `IEnumerable<PropertyInfo>` methods are unchanged.
Measured outside Unity (Release build, .NET 10.0.14 on Debian 12, `GC.GetAllocatedBytesForCurrentThread`
delta, 5,000 warm iterations per cell, control allocation of `byte[64]` reported 88 bytes). The
single-type rows replicate the production `FilterAttributedMembers` plus `SafeGetProperties` shape
with the production `ValueEnumerable<T>` linked in. The all-loaded row measures the production shapes
end to end over a one-assembly snapshot: the legacy nested-iterator chain
(`EnumerateLoadedTypes` over `FilterLoadedAssemblies`) against the production
`AttributedPropertyEnumerator` assembly mode.

| Query                                          | Yield path (bytes/call) | Struct enumerable (bytes/call) | Saving |
| ---------------------------------------------- | ----------------------: | -----------------------------: | -----: |
| Single type, 2 properties (1 marked)           |                   176.3 |                           40.3 |  136.0 |
| Single type, 12 properties (3 marked)          |                   257.6 |                          121.6 |  136.0 |
| Single type, BCL `StringBuilder` (none marked) |                   200.6 |                           64.6 |  136.0 |
| All loaded types, one-assembly snapshot        |                   898.2 |                          610.2 |  288.0 |

Cold results (first call per type in a fresh process, JIT warmed on a dummy type) show the same
136-byte delta on the single-type rows, with the first-call totals dominated by the identical first
`GetProperties` metadata read on both paths (1,680 bytes for the 2-property type, 8,144 for the
12-property type). Warm, the single-type struct path allocates exactly what `SafeGetProperties`
alone allocates: the `PropertyInfo[]` array; the all-loaded struct path additionally allocates the
per-assembly `Type[]` and `PropertyInfo[]` arrays, as the yield path does. The struct removes only
the yield state-machine allocations; it introduces no cache, so a failed metadata read still returns
an empty result for that call and is never retained.
These are CoreCLR host figures, not Unity Mono or IL2CPP measurements; verify both backends before
treating the saving as a player figure.

## Windows

<!-- REFLECTION_PERFORMANCE_WINDOWS_START -->

Generated on 2026-09-14 05:37:47 UTC

### Strategy: Default (auto)

#### Boxed Access (object)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Scenario</th>
      <th align="right">Helper (ops/sec)</th>
      <th align="right">System.Reflection (ops/sec)</th>
      <th align="right">Speedup vs Reflection</th>
    </tr>
  </thead>
  <tbody>
    <tr><td align="left">Instance Field Get (boxed)</td><td align="right">26.97M</td><td align="right">4.87M</td><td align="right">5.54x</td></tr>
    <tr><td align="left">Instance Field Set (boxed)</td><td align="right">17.97M</td><td align="right">5.68M</td><td align="right">3.17x</td></tr>
    <tr><td align="left">Static Field Get (boxed)</td><td align="right">9.15M</td><td align="right">2.73M</td><td align="right">3.36x</td></tr>
    <tr><td align="left">Static Field Set (boxed)</td><td align="right">3.31M</td><td align="right">964.1K</td><td align="right">3.44x</td></tr>
    <tr><td align="left">Instance Property Get (boxed)</td><td align="right">5.27M</td><td align="right">26.16M</td><td align="right">0.20x</td></tr>
    <tr><td align="left">Instance Property Set (boxed)</td><td align="right">10.02M</td><td align="right">1.89M</td><td align="right">5.31x</td></tr>
    <tr><td align="left">Static Property Get (boxed)</td><td align="right">19.60M</td><td align="right">12.95M</td><td align="right">1.51x</td></tr>
    <tr><td align="left">Static Property Set (boxed)</td><td align="right">19.59M</td><td align="right">1.61M</td><td align="right">12.14x</td></tr>
    <tr><td align="left">Instance Method Invoke (boxed)</td><td align="right">25.20M</td><td align="right">1.84M</td><td align="right">13.71x</td></tr>
    <tr><td align="left">Static Method Invoke (boxed)</td><td align="right">7.41M</td><td align="right">2.61M</td><td align="right">2.84x</td></tr>
    <tr><td align="left">Constructor Invoke (boxed)</td><td align="right">23.17M</td><td align="right">1.00M</td><td align="right">23.09x</td></tr>
  </tbody>
</table>

#### Typed Access (no boxing)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Scenario</th>
      <th align="right">Helper (ops/sec)</th>
      <th align="right">Baseline Delegate (ops/sec)</th>
      <th align="right">System.Reflection (ops/sec)</th>
      <th align="right">Speedup vs Delegate</th>
      <th align="right">Speedup vs Reflection</th>
    </tr>
  </thead>
  <tbody>
    <tr><td align="left">Instance Field Get (typed)</td><td align="right">580.66M</td><td align="right">670.86M</td><td align="right">4.87M</td><td align="right">0.87x</td><td align="right">119.20x</td></tr>
    <tr><td align="left">Instance Field Set (typed)</td><td align="right">597.19M</td><td align="right">644.34M</td><td align="right">5.68M</td><td align="right">0.93x</td><td align="right">105.23x</td></tr>
    <tr><td align="left">Static Field Get (typed)</td><td align="right">618.28M</td><td align="right">709.36M</td><td align="right">2.73M</td><td align="right">0.87x</td><td align="right">226.87x</td></tr>
    <tr><td align="left">Static Field Set (typed)</td><td align="right">620.63M</td><td align="right">672.68M</td><td align="right">964.1K</td><td align="right">0.92x</td><td align="right">643.71x</td></tr>
    <tr><td align="left">Instance Property Get (typed)</td><td align="right">564.40M</td><td align="right">684.63M</td><td align="right">26.16M</td><td align="right">0.82x</td><td align="right">21.58x</td></tr>
    <tr><td align="left">Instance Property Set (typed)</td><td align="right">626.94M</td><td align="right">701.72M</td><td align="right">1.89M</td><td align="right">0.89x</td><td align="right">332.22x</td></tr>
    <tr><td align="left">Static Property Get (typed)</td><td align="right">618.67M</td><td align="right">683.45M</td><td align="right">12.95M</td><td align="right">0.91x</td><td align="right">47.76x</td></tr>
    <tr><td align="left">Static Property Set (typed)</td><td align="right">597.69M</td><td align="right">662.32M</td><td align="right">1.61M</td><td align="right">0.90x</td><td align="right">370.17x</td></tr>
    <tr><td align="left">Instance Method Invoke (typed)</td><td align="right">623.14M</td><td align="right">667.81M</td><td align="right">1.84M</td><td align="right">0.93x</td><td align="right">339.00x</td></tr>
    <tr><td align="left">Static Method Invoke (typed)</td><td align="right">577.86M</td><td align="right">657.41M</td><td align="right">2.61M</td><td align="right">0.88x</td><td align="right">221.54x</td></tr>
  </tbody>
</table>

### Strategy: Expressions

#### Boxed Access (object)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Scenario</th>
      <th align="right">Helper (ops/sec)</th>
      <th align="right">System.Reflection (ops/sec)</th>
      <th align="right">Speedup vs Reflection</th>
    </tr>
  </thead>
  <tbody>
    <tr><td align="left">Instance Field Get (boxed)</td><td align="right">26.82M</td><td align="right">4.68M</td><td align="right">5.73x</td></tr>
    <tr><td align="left">Instance Field Set (boxed)</td><td align="right">17.02M</td><td align="right">5.42M</td><td align="right">3.14x</td></tr>
    <tr><td align="left">Static Field Get (boxed)</td><td align="right">10.74M</td><td align="right">7.70M</td><td align="right">1.39x</td></tr>
    <tr><td align="left">Static Field Set (boxed)</td><td align="right">23.06M</td><td align="right">3.14M</td><td align="right">7.35x</td></tr>
    <tr><td align="left">Instance Property Get (boxed)</td><td align="right">27.42M</td><td align="right">10.48M</td><td align="right">2.62x</td></tr>
    <tr><td align="left">Instance Property Set (boxed)</td><td align="right">23.17M</td><td align="right">1.09M</td><td align="right">21.26x</td></tr>
    <tr><td align="left">Static Property Get (boxed)</td><td align="right">27.50M</td><td align="right">8.67M</td><td align="right">3.17x</td></tr>
    <tr><td align="left">Static Property Set (boxed)</td><td align="right">25.82M</td><td align="right">1.18M</td><td align="right">21.93x</td></tr>
    <tr><td align="left">Instance Method Invoke (boxed)</td><td align="right">25.81M</td><td align="right">1.84M</td><td align="right">14.04x</td></tr>
    <tr><td align="left">Static Method Invoke (boxed)</td><td align="right">7.47M</td><td align="right">2.49M</td><td align="right">3.00x</td></tr>
    <tr><td align="left">Constructor Invoke (boxed)</td><td align="right">23.42M</td><td align="right">1.11M</td><td align="right">21.01x</td></tr>
  </tbody>
</table>

#### Typed Access (no boxing)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Scenario</th>
      <th align="right">Helper (ops/sec)</th>
      <th align="right">Baseline Delegate (ops/sec)</th>
      <th align="right">System.Reflection (ops/sec)</th>
      <th align="right">Speedup vs Delegate</th>
      <th align="right">Speedup vs Reflection</th>
    </tr>
  </thead>
  <tbody>
    <tr><td align="left">Instance Field Get (typed)</td><td align="right">587.94M</td><td align="right">654.83M</td><td align="right">4.68M</td><td align="right">0.90x</td><td align="right">125.63x</td></tr>
    <tr><td align="left">Instance Field Set (typed)</td><td align="right">631.27M</td><td align="right">665.34M</td><td align="right">5.42M</td><td align="right">0.95x</td><td align="right">116.55x</td></tr>
    <tr><td align="left">Static Field Get (typed)</td><td align="right">598.87M</td><td align="right">697.71M</td><td align="right">7.70M</td><td align="right">0.86x</td><td align="right">77.75x</td></tr>
    <tr><td align="left">Static Field Set (typed)</td><td align="right">604.51M</td><td align="right">658.34M</td><td align="right">3.14M</td><td align="right">0.92x</td><td align="right">192.69x</td></tr>
    <tr><td align="left">Instance Property Get (typed)</td><td align="right">548.18M</td><td align="right">688.82M</td><td align="right">10.48M</td><td align="right">0.80x</td><td align="right">52.30x</td></tr>
    <tr><td align="left">Instance Property Set (typed)</td><td align="right">627.09M</td><td align="right">701.69M</td><td align="right">1.09M</td><td align="right">0.89x</td><td align="right">575.56x</td></tr>
    <tr><td align="left">Static Property Get (typed)</td><td align="right">608.80M</td><td align="right">683.92M</td><td align="right">8.67M</td><td align="right">0.89x</td><td align="right">70.19x</td></tr>
    <tr><td align="left">Static Property Set (typed)</td><td align="right">624.94M</td><td align="right">643.74M</td><td align="right">1.18M</td><td align="right">0.97x</td><td align="right">530.79x</td></tr>
    <tr><td align="left">Instance Method Invoke (typed)</td><td align="right">612.01M</td><td align="right">678.22M</td><td align="right">1.84M</td><td align="right">0.90x</td><td align="right">332.79x</td></tr>
    <tr><td align="left">Static Method Invoke (typed)</td><td align="right">586.74M</td><td align="right">652.85M</td><td align="right">2.49M</td><td align="right">0.90x</td><td align="right">235.86x</td></tr>
  </tbody>
</table>

### Strategy: Dynamic IL

#### Boxed Access (object)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Scenario</th>
      <th align="right">Helper (ops/sec)</th>
      <th align="right">System.Reflection (ops/sec)</th>
      <th align="right">Speedup vs Reflection</th>
    </tr>
  </thead>
  <tbody>
    <tr><td align="left">Instance Field Get (boxed)</td><td align="right">26.53M</td><td align="right">4.88M</td><td align="right">5.44x</td></tr>
    <tr><td align="left">Instance Field Set (boxed)</td><td align="right">17.71M</td><td align="right">5.41M</td><td align="right">3.27x</td></tr>
    <tr><td align="left">Static Field Get (boxed)</td><td align="right">10.73M</td><td align="right">8.12M</td><td align="right">1.32x</td></tr>
    <tr><td align="left">Static Field Set (boxed)</td><td align="right">22.09M</td><td align="right">3.34M</td><td align="right">6.62x</td></tr>
    <tr><td align="left">Instance Property Get (boxed)</td><td align="right">26.94M</td><td align="right">10.61M</td><td align="right">2.54x</td></tr>
    <tr><td align="left">Instance Property Set (boxed)</td><td align="right">23.35M</td><td align="right">872.4K</td><td align="right">26.76x</td></tr>
    <tr><td align="left">Static Property Get (boxed)</td><td align="right">27.34M</td><td align="right">4.01M</td><td align="right">6.81x</td></tr>
    <tr><td align="left">Static Property Set (boxed)</td><td align="right">4.04M</td><td align="right">671.3K</td><td align="right">6.01x</td></tr>
    <tr><td align="left">Instance Method Invoke (boxed)</td><td align="right">1.66M</td><td align="right">1.15M</td><td align="right">1.44x</td></tr>
    <tr><td align="left">Static Method Invoke (boxed)</td><td align="right">26.87M</td><td align="right">2.62M</td><td align="right">10.27x</td></tr>
    <tr><td align="left">Constructor Invoke (boxed)</td><td align="right">9.88M</td><td align="right">2.50M</td><td align="right">3.96x</td></tr>
  </tbody>
</table>

#### Typed Access (no boxing)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Scenario</th>
      <th align="right">Helper (ops/sec)</th>
      <th align="right">Baseline Delegate (ops/sec)</th>
      <th align="right">System.Reflection (ops/sec)</th>
      <th align="right">Speedup vs Delegate</th>
      <th align="right">Speedup vs Reflection</th>
    </tr>
  </thead>
  <tbody>
    <tr><td align="left">Instance Field Get (typed)</td><td align="right">596.30M</td><td align="right">702.60M</td><td align="right">4.88M</td><td align="right">0.85x</td><td align="right">122.21x</td></tr>
    <tr><td align="left">Instance Field Set (typed)</td><td align="right">602.42M</td><td align="right">653.76M</td><td align="right">5.41M</td><td align="right">0.92x</td><td align="right">111.31x</td></tr>
    <tr><td align="left">Static Field Get (typed)</td><td align="right">617.94M</td><td align="right">680.06M</td><td align="right">8.12M</td><td align="right">0.91x</td><td align="right">76.06x</td></tr>
    <tr><td align="left">Static Field Set (typed)</td><td align="right">621.50M</td><td align="right">646.50M</td><td align="right">3.34M</td><td align="right">0.96x</td><td align="right">186.31x</td></tr>
    <tr><td align="left">Instance Property Get (typed)</td><td align="right">558.13M</td><td align="right">676.35M</td><td align="right">10.61M</td><td align="right">0.83x</td><td align="right">52.58x</td></tr>
    <tr><td align="left">Instance Property Set (typed)</td><td align="right">610.32M</td><td align="right">699.18M</td><td align="right">872.4K</td><td align="right">0.87x</td><td align="right">699.61x</td></tr>
    <tr><td align="left">Static Property Get (typed)</td><td align="right">629.81M</td><td align="right">667.66M</td><td align="right">4.01M</td><td align="right">0.94x</td><td align="right">156.91x</td></tr>
    <tr><td align="left">Static Property Set (typed)</td><td align="right">596.33M</td><td align="right">633.30M</td><td align="right">671.3K</td><td align="right">0.94x</td><td align="right">888.31x</td></tr>
    <tr><td align="left">Instance Method Invoke (typed)</td><td align="right">601.44M</td><td align="right">678.52M</td><td align="right">1.15M</td><td align="right">0.89x</td><td align="right">523.14x</td></tr>
    <tr><td align="left">Static Method Invoke (typed)</td><td align="right">601.74M</td><td align="right">682.07M</td><td align="right">2.62M</td><td align="right">0.88x</td><td align="right">230.04x</td></tr>
  </tbody>
</table>

### Strategy: Reflection Fallback

#### Boxed Access (object)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Scenario</th>
      <th align="right">Helper (ops/sec)</th>
      <th align="right">System.Reflection (ops/sec)</th>
      <th align="right">Speedup vs Reflection</th>
    </tr>
  </thead>
  <tbody>
    <tr><td align="left">Instance Field Get (boxed)</td><td align="right">6.99M</td><td align="right">6.94M</td><td align="right">1.01x</td></tr>
    <tr><td align="left">Instance Field Set (boxed)</td><td align="right">5.65M</td><td align="right">2.22M</td><td align="right">2.55x</td></tr>
    <tr><td align="left">Static Field Get (boxed)</td><td align="right">7.79M</td><td align="right">7.94M</td><td align="right">0.98x</td></tr>
    <tr><td align="left">Static Field Set (boxed)</td><td align="right">6.40M</td><td align="right">6.33M</td><td align="right">1.01x</td></tr>
    <tr><td align="left">Instance Property Get (boxed)</td><td align="right">9.76M</td><td align="right">24.66M</td><td align="right">0.40x</td></tr>
    <tr><td align="left">Instance Property Set (boxed)</td><td align="right">1.17M</td><td align="right">2.02M</td><td align="right">0.58x</td></tr>
    <tr><td align="left">Static Property Get (boxed)</td><td align="right">23.87M</td><td align="right">6.23M</td><td align="right">3.83x</td></tr>
    <tr><td align="left">Static Property Set (boxed)</td><td align="right">2.77M</td><td align="right">2.80M</td><td align="right">0.99x</td></tr>
    <tr><td align="left">Instance Method Invoke (boxed)</td><td align="right">1.86M</td><td align="right">1.83M</td><td align="right">1.02x</td></tr>
    <tr><td align="left">Static Method Invoke (boxed)</td><td align="right">2.57M</td><td align="right">2.52M</td><td align="right">1.02x</td></tr>
    <tr><td align="left">Constructor Invoke (boxed)</td><td align="right">2.42M</td><td align="right">2.35M</td><td align="right">1.03x</td></tr>
  </tbody>
</table>

#### Typed Access (no boxing)

<table data-sortable>
  <thead>
    <tr>
      <th align="left">Scenario</th>
      <th align="right">Helper (ops/sec)</th>
      <th align="right">Baseline Delegate (ops/sec)</th>
      <th align="right">System.Reflection (ops/sec)</th>
      <th align="right">Speedup vs Delegate</th>
      <th align="right">Speedup vs Reflection</th>
    </tr>
  </thead>
  <tbody>
    <tr><td align="left">Instance Field Get (typed)</td><td align="right">2.19M</td><td align="right">687.76M</td><td align="right">6.94M</td><td align="right">0.00x</td><td align="right">0.32x</td></tr>
    <tr><td align="left">Instance Field Set (typed)</td><td align="right">5.56M</td><td align="right">663.47M</td><td align="right">2.22M</td><td align="right">0.01x</td><td align="right">2.51x</td></tr>
    <tr><td align="left">Static Field Get (typed)</td><td align="right">7.94M</td><td align="right">692.45M</td><td align="right">7.94M</td><td align="right">0.01x</td><td align="right">1.00x</td></tr>
    <tr><td align="left">Static Field Set (typed)</td><td align="right">6.14M</td><td align="right">658.82M</td><td align="right">6.33M</td><td align="right">0.01x</td><td align="right">0.97x</td></tr>
    <tr><td align="left">Instance Property Get (typed)</td><td align="right">552.52M</td><td align="right">696.34M</td><td align="right">24.66M</td><td align="right">0.79x</td><td align="right">22.40x</td></tr>
    <tr><td align="left">Instance Property Set (typed)</td><td align="right">603.84M</td><td align="right">690.68M</td><td align="right">2.02M</td><td align="right">0.87x</td><td align="right">299.17x</td></tr>
    <tr><td align="left">Static Property Get (typed)</td><td align="right">611.56M</td><td align="right">660.91M</td><td align="right">6.23M</td><td align="right">0.93x</td><td align="right">98.18x</td></tr>
    <tr><td align="left">Static Property Set (typed)</td><td align="right">603.81M</td><td align="right">643.88M</td><td align="right">2.80M</td><td align="right">0.94x</td><td align="right">215.53x</td></tr>
    <tr><td align="left">Instance Method Invoke (typed)</td><td align="right">598.18M</td><td align="right">684.02M</td><td align="right">1.83M</td><td align="right">0.87x</td><td align="right">326.27x</td></tr>
    <tr><td align="left">Static Method Invoke (typed)</td><td align="right">579.89M</td><td align="right">659.73M</td><td align="right">2.52M</td><td align="right">0.88x</td><td align="right">230.09x</td></tr>
  </tbody>
</table>

<!-- REFLECTION_PERFORMANCE_WINDOWS_END -->

## macOS

<!-- REFLECTION_PERFORMANCE_MACOS_START -->

_No benchmark data generated yet._

<!-- REFLECTION_PERFORMANCE_MACOS_END -->

## Linux

<!-- REFLECTION_PERFORMANCE_LINUX_START -->

_No benchmark data generated yet._

<!-- REFLECTION_PERFORMANCE_LINUX_END -->

## Unknown / Other

<!-- REFLECTION_PERFORMANCE_UNKNOWN_START -->

_No benchmark data generated yet._

<!-- REFLECTION_PERFORMANCE_UNKNOWN_END -->
