# Generated JSON and Custom Converter Performance

`[WJsonContract]` makes `Serializer` read and write a type with generated code instead of reflection,
and keeps its JSON the same. See the
[guide](../../docs/features/serialization/serialization.md#generated-json-code) for the types it
supports. A hand-written `JsonConverter<T>` is the alternative for a type it does not support, and it
makes you responsible for the JSON contract: missing fields, unknown properties, nulls, enums and
nested values.

## Generated code

Each figure says how many times faster the call was with `[WJsonContract]` than without it. It is the
median of many rounds, and the range in brackets holds the middle half of them. The type is a save with
ten members: numbers, a bool, a string, an enum, a `Vector3`, a list of integers and a nested object.
The small save holds 4 integers and the large one 256.

| Call                    |          Mono, run 1 |          Mono, run 2 |               .NET 9 |
| ----------------------- | -------------------: | -------------------: | -------------------: |
| Normal read, small      | 5.16x (3.83 to 7.15) | 4.77x (3.08 to 7.61) | 1.63x (1.39 to 1.86) |
| Normal read text, small | 5.59x (4.21 to 6.50) | 4.02x (3.09 to 5.85) | 1.58x (1.37 to 1.70) |
| Normal write, small     | 3.53x (3.09 to 3.92) | 3.42x (2.59 to 4.25) | 1.42x (1.20 to 1.68) |
| Fast read, small        | 4.95x (4.34 to 6.01) | 4.32x (3.07 to 5.69) | 1.67x (1.48 to 1.77) |
| Fast write, small       | 2.99x (2.52 to 3.34) | 2.74x (2.04 to 3.54) | 1.40x (1.30 to 1.49) |
| Normal read, large      | 1.73x (1.55 to 2.14) | 2.08x (1.39 to 3.02) | 1.15x (1.05 to 1.23) |
| Normal read text, large | 2.00x (1.69 to 2.27) | 1.79x (1.30 to 2.66) | 1.21x (1.08 to 1.34) |
| Normal write, large     | 1.89x (1.59 to 2.00) | 1.82x (1.38 to 2.32) | 1.49x (1.20 to 1.70) |
| Fast read, large        | 2.11x (1.82 to 2.50) | 2.07x (1.54 to 2.78) | 1.32x (1.22 to 1.39) |
| Fast write, large       | 1.85x (1.67 to 2.04) | 1.85x (1.45 to 2.66) | 1.30x (1.12 to 1.47) |

The gain is largest for small documents. Generated code removes the search for members and converters,
not the work of parsing numbers, so a document that is mostly one long list gains less.

How it was measured, on 2026-12-25:

- Both sides call the same `Serializer` method with the package's Normal or Fast options, on two copies
  of the type that differ only in the attribute. The test checked first that both write the same bytes.
- Mono is the runtime of Unity 2021.3.45f1, run outside the Editor. Mono and .NET both used the
  System.Text.Json that the package ships.
- Each round times the two sides in the order A B B A or B A A B and gives one ratio. Mono ran 20 long
  rounds and then 200 short ones, .NET 30 long ones.
- The machine was busy, so times are processor time of the thread, not wall time, and the ranges are
  wide. Treat the figures as a guide to the size of the gain.

There is no IL2CPP result yet. `GeneratedJsonPerformanceTests` measures the same shape inside Unity;
run it on your target before you count on a number.

## Register a converter

Create options once, add your converter before first use, then reuse those options for the same
contract. `Serializer.CreateNormalJsonOptions()` returns an options instance you can customize.
Insert your converter first when it must take precedence over an existing converter.

<!-- doc-sample: compiles -->

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;
using WallstopStudios.UnityHelpers.Core.Serialization;

public static class JsonSaveSettings
{
    public static JsonSerializerOptions Create<T>(JsonConverter<T> converter)
    {
        JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
        if (converter != null)
        {
            options.Converters.Insert(0, converter);
        }
        return options;
    }
}
```

Pass the returned options to the package's JSON operations, such as
`Serializer.JsonSerialize(value, options)`. Configure the options before the first serialization
or deserialization; do not modify an options instance already in use. Keep the cached instance
with the code that owns the contract.

Before adopting a converter, test both read directions with retained data: the new reader must
load old JSON, and any older reader you still support must load new output. A converter that is
faster because it drops fields or changes defaults is a format change.

<a id="the-measurement"></a>
<a id="why-these-are-lower-bounds"></a>

## Hand-written converter, historical comparison

These measurements are for a hand-written converter, not for `[WJsonContract]`. They were taken on
**Unity 6000.4.6f1, Editor Mono, 2026-08-29**. The model had ten members: integers, a float, a bool,
a string, an enum, a `Vector3`, a list and a nested object. The small and large cases used lists of 4
and 256 integers respectively.

The reference used the package's normal or fast JSON options. The custom converter used cached
UTF-8 property names and explicit member reads and writes. Both paths produced identical bytes
and read each other's payloads into equal values before timing. Timings alternated the two paths
and retained repeated samples. A ratio above one favors the custom converter.

The three recorded runs were:

| Workload                |   Run 1 |   Run 2 |   Run 3 | Worst spread seen |
| ----------------------- | ------: | ------: | ------: | ----------------: |
| Normal serialize, 4     | 2.0900x | 2.1168x | 2.0814x |              6.4% |
| Normal deserialize, 4   | 3.0124x | 3.0559x |   3.00x |              3.8% |
| Normal serialize, 256   | 1.5643x | 1.5477x | 1.5372x |              4.7% |
| Normal deserialize, 256 | 1.6889x | 1.6499x | 1.6614x |             11.5% |
| Fast serialize, 4       | 2.0027x | 2.0028x | 2.0026x |              6.0% |
| Fast deserialize, 4     | 3.0161x | 3.0054x |   3.00x |              4.2% |
| Fast serialize, 256     | 1.4040x | 1.4100x |   1.41x |              4.6% |
| Fast deserialize, 256   | 1.6676x | 1.6676x |   1.64x |              7.1% |

Most workloads exceeded the measurement's 3% within-run spread limit in at least one run.
The similar ratios across runs do not remove that instability. The following four rows met that
limit in the third run:

| Workload                 | Ratio | Reference Spread | Subject Spread |
| ------------------------ | ----: | ---------------: | -------------: |
| Normal deserialize small |  3.00 |           0.0218 |         0.0181 |
| Fast deserialize small   |  3.00 |           0.0228 |         0.0280 |
| Fast serialize large     |  1.41 |           0.0269 |         0.0215 |
| Fast deserialize large   |  1.64 |           0.0290 |         0.0223 |

These are historical observations for one model and environment. They do not establish a lower
bound, an upper bound, or a guaranteed speedup for another converter, model or backend. There is
no current IL2CPP or WebGL result on this page.

<a id="reading-the-result"></a>
<a id="practical-rules"></a>
<a id="caveats"></a>

## Decide what to change

- **Your own save and message types:** try `[WJsonContract]` first. The JSON does not change, so you
  can remove it again.
- **Occasional saves:** do not write a converter unless profiling shows a visible delay.
  Maintaining one may cost more than it saves.
- **Frequent messages or replay frames:** measure serialization and deserialization separately.
  Model size and shape can move the benefit substantially.
- **Options:** choose normal or fast settings for their supported behavior. Fast settings change
  parsing and member policies; they are not a substitute for a custom converter.
- **Allocation:** reuse the options and measure the complete call. These timing ratios do not
  establish allocation or retained-memory savings.
- **Players:** verify converter registration, stripping and round trips in each target backend.
  A working Editor converter does not establish AOT availability.

See [JSON options](../../docs/features/serialization/serialization.md#creating-custom-options) for package
presets and [reading performance measurements](./baseline-tests-performance.md) for comparison limits.
