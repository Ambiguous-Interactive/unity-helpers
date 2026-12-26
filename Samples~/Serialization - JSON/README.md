# Serialization – JSON converters

Add `JsonSerializationDemo` to a GameObject and press Play. The Console prints the
indented save, then confirms that both reads restored the position, rotation, HDR
color and screen rectangle. A failed comparison logs an error.

## Saving all four fields

`SampleSave` is a partial struct marked with `[WJsonContract]`. Each of its four fields
has `[JsonInclude]`. The Fast preset skips ordinary public fields, so removing those
attributes could turn a populated save into `{}`. An old empty object still loads
with default values. It contains no data from which to recover the originals.

- `Serializer.JsonStringify(save, pretty: true)` and `Serializer.JsonDeserialize<SampleSave>(json)`
  produce and read human-readable text.
- `Serializer.JsonSerializeFast(save)` and `Serializer.JsonDeserializeFast<SampleSave>(bytes)`
  use the shared Fast preset and UTF-8 bytes. The package generator supplies the codec
  when the sample compiles with the analyzer. The field attributes also work on the
  System.Text.Json fallback.

Older readers with the original unannotated struct can read the populated bytes with
the normal preset. For a custom Fast reader using that struct, set `IncludeFields = true`
on a fresh `Serializer.CreateFastJsonOptions()` before its first use.
