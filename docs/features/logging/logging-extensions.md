# Unity Logging Extensions & Tag Formatter

Bring structured, color-coded logs to any Unity project without sprinkling `Debug.Log` everywhere. `WallstopStudiosLogger` adds extension methods (`this.Log`, `this.LogWarn`, `this.LogError`, `this.LogDebug`) that automatically capture component metadata, thread info, timestamps, and user-defined tags rendered by `UnityLogTagFormatter`.

- **Thread-safe:** Logs from background workers are marshaled back to the Unity main thread when a dispatcher or Unity's captured main-thread context is available.
- Pretty mode prefixes messages formatted on the main thread with `time|GameObject[Component]`, including messages dispatched there by a worker.
- **Tag formatter:** Apply rich text decorations inline (`$"{name:b,color=cyan}"`) without string concatenation. Tags deduplicate automatically and can be stacked in any order.

> Supported tags and decoration APIs are listed below. The package sample demonstrates the default formatter, runtime toggles, and custom decorations.

---

## Sample Scene

- Import the `Logging – Tag Formatter` package sample and open `Scenes/LoggingDemo.unity`.
- Press Play to use the on-screen toggles (global logging, component logging, pretty output) and emit Info/Warn/Error logs that showcase the decorators.
- Review `LoggingDemoBootstrap` (decorator registration) and `LoggingDemoController` (runtime toggles + `this.Log*` usage) to copy the patterns into your project.

---

## Quick Start

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Extension;

public sealed class EnemyHUD : MonoBehaviour
{
    private void Start()
    {
        string mode = Application.isEditor ? "Test" : "Live";
        int hp = 42;

        this.Log(
            $"Player {"Rogue-17":b,color=orange} :: HP {hp:color=#FF4444} ({mode:italic})"
        );
    }
}
```

- Pass interpolated strings directly; the formatter applies tags before Unity renders the message.
- Use `pretty: false` to keep the decorated text and omit the timestamp and context prefix.
- Call `this.LogWarn`, `this.LogError`, or `this.LogDebug` for severity-specific output; all overloads accept `Exception e` to append stack traces.
- Diagnostic catch blocks log the full exception with their operation context, so the Console keeps its type, inner exceptions, and original stack trace.

### Enabling logging in builds

The extension methods and the four `WithContext` methods are active wherever Unity defines `UNITY_EDITOR`, `DEVELOPMENT_BUILD` or `DEBUG`. To keep those methods in a release build, define `ENABLE_UBERLOGGING` or individual severities (`DEBUG_LOGGING`, `WARN_LOGGING`, `ERROR_LOGGING`) in **Player Settings → Scripting Define Symbols**. For individual diagnostics that must survive every build, use [`LogWarnAlways` or `LogErrorAlways`](#static-calls-and-release-diagnostics).

The compiler checks [conditional attributes](https://learn.microsoft.com/dotnet/api/system.diagnostics.conditionalattribute) against the symbols of the **calling assembly**. Set symbols project-wide to enable every caller. If no applicable symbol is present, the compiler removes the entire call.

```csharp
// Logging off: this whole line is removed, so Instance is never read and no
// FormattableString is built. The singleton is not created.
CoroutineHandler.Instance.Log($"Finished unloading {scene.name}.");
```

The same applies to `Helpers.LogNotAssigned` and `ValidateAssignments`, whose only observable effect is a log; with logging off, `ValidateAssignments` does not perform its reflection walk. Use `AreAnyAssignmentsInvalid` when you need the answer in every build configuration.

---

## Static calls and release diagnostics

Use a static call when the code reporting a problem has no Unity receiver. Pass a context to make the Console entry select that object and honor its `DisableLogging()` setting. Omitting the context gives the pretty label `NO_NAME[NO_TYPE]`.

`DisableLogging` and `EnableLogging` ignore a managed null reference. Call `WallstopStudiosLogger.SetGlobalLoggingEnabled(false)` to mute messages with or without a context. Turning logging back on preserves per-object filters.

To end a temporary mute, call `EnableLogging` with the same object. This also removes the filter if you still have the managed reference after Unity destroys the object.

The main thread periodically removes filters for destroyed objects while logging. Worker messages do not count toward that interval. As filters accumulate, a main-thread call to `DisableLogging` can also remove stale filters, even if global logging is off or the compiler stripped the log calls. The logger can keep those references while idle or when only workers call it.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Extension;

public static class SaveDiagnostics
{
    public static void Started(int slot)
    {
        WallstopStudiosLogger.LogWithContext($"Saving slot {slot}");
    }

    public static void Failed(int slot, Exception cause, UnityEngine.Object owner)
    {
        WallstopStudiosLogger.LogErrorAlways(
            $"Could not save slot {slot}",
            context: owner,
            e: cause
        );
    }
}
```

| Static entry points                         | When the compiler keeps the call                                           |
| ------------------------------------------- | -------------------------------------------------------------------------- |
| `LogWithContext`, `LogDebugWithContext`     | Same symbols as `component.Log` and `component.LogDebug`                   |
| `LogWarnWithContext`, `LogErrorWithContext` | Same symbols as `component.LogWarn` and `component.LogError`, respectively |
| `LogWarnAlways`, `LogErrorAlways`           | Every build, including a release player with no logging symbols            |

All six take `FormattableString message` followed by optional `context`, `e`, `pretty` and `stackTrace`. The distinct names preserve existing calls such as `WallstopStudiosLogger.Log(null, null)`. The two `Always` methods still respect runtime filters. Their arguments are evaluated before those filters run, so interpolation can allocate a message, an argument array and boxed values even if the log is disabled.

## Structured warnings and errors

Install an `IWallstopLogSink` to receive each enabled warning or error before formatting and Unity dispatch. This works for extension calls, conditional static calls and release diagnostics. A stripped call never reaches the sink. Informational messages, direct calls to `UnityLogTagFormatter` and Unity's own messages bypass it.

<!-- doc-sample: compiles -->

```csharp
using System.Threading;
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Extension;
using WallstopStudios.UnityHelpers.Core.Helper.Logging;

public sealed class ErrorCounter : IWallstopLogSink
{
    private int _errors;

    public int Count => Volatile.Read(ref _errors);

    public void Install()
    {
        WallstopStudiosLogger.Sink = this;
    }

    public bool Uninstall()
    {
        return WallstopStudiosLogger.TryClearSink(this);
    }

    public bool TryHandle(in WallstopLogRecord record)
    {
        if (record.Level == LogType.Error)
        {
            Interlocked.Increment(ref _errors);
        }
        return false;
    }
}
```

- Return `false` to keep Unity output, including tags, the click target and stack trace settings. Return `true` to consume the record and skip both formatting and dispatch. If the sink throws, the original message continues to Unity. A log issued inside the callback on that thread bypasses the sink.
- Read `record.Message.Format` and `record.Message.GetArgument(index)` for the template and raw arguments. `Context` and `Exception` are the caller's original references. Copy just the data you need. Retaining a record can keep objects alive, and its arguments may change.
- The callback runs synchronously on the logging thread and can overlap calls from other threads. Keep it short. On a worker, avoid Unity properties such as `record.Context.name` and formatting arguments that could touch Unity.
- Register after subsystem initialization, for example in `Awake`. The logger clears all registrations at the start of each play session, including when domain reload is disabled.

### Temporary capture

Use `PushSink` to capture warnings and errors while a tool runs. The `using` block ends the registration even if validation throws.

<!-- doc-sample: compiles -->

```csharp
using System;
using WallstopStudios.UnityHelpers.Core.Extension;
using WallstopStudios.UnityHelpers.Core.Helper.Logging;

public static class LevelValidation
{
    public static void Run(IWallstopLogSink report, Action validateLevel)
    {
        using (WallstopStudiosLogger.PushSink(report))
        {
            validateLevel();
        }
    }
}
```

Capture is **process-wide**. Only the newest active listener receives each enabled warning or error, including unrelated calls on workers. If it declines or throws, the message goes to Unity without visiting earlier listeners.

- Dispose a `LogSinkScope` on any thread to end just that registration. Scopes may end in any order. The newest remaining listener resumes, and an expired listener never returns. Copies share ownership, so disposing another copy has no effect. Passing `null` to `PushSink` does nothing.
- Assigning `WallstopStudiosLogger.Sink` clears all previous registrations, even when assigning the same instance or `null`. Saving the property and assigning it back can overwrite a newer listener.
- `TryClearSink(listener)` removes **every** registration of that exact instance, including ones hidden under another scope. It preserves all other listeners and returns whether it removed anything. If several callers share one listener, dispose each caller's scope separately.

A call that already selected a listener may start or finish its callback after removal. Coordinate with workers before destroying resources used by the callback.

The logger reuses storage after reaching a given number of simultaneous registrations. Keep the scope as its concrete value type and reuse a class listener to avoid boxing. Constructing messages and formatting arguments can still allocate.

A listener can return `false` to keep Unity output. If a [custom decoration](#custom-decorations) then ends the capture or removes itself, Unity still receives the formatted value. The next message uses the remaining listener and tags.

### Worker delivery and shutdown

An active dispatcher sends the message to Unity's main thread. If no dispatcher accepts it, the logger tries the captured synchronization context. During startup or shutdown, a failed post, a callback on the wrong thread or a discarded queue entry falls back to one offline message with a `[WallstopMainThreadLogger:Type]` prefix. Even if a synchronization context keeps a completed callback, the logger releases its captured message, context and exception. A late callback cannot deliver that record twice.

Offline output goes directly to Unity's logger with no click target or tag decoration. A tagged number, date or enum appears as its plain value. It uses Unity's stack trace settings and its own prefix regardless of `pretty` or `stackTrace`. Unity object arguments appear as managed type labels such as `[GameObject]`, because a worker cannot safely read their names. Pass plain data for other arguments and exceptions so their formatting is safe on the calling thread. A null message becomes an empty template, which lets an accompanying exception reach the log.

---

## Default Tag Reference

| Tag syntax                              | Effect                          | Notes                                                              |
| --------------------------------------- | ------------------------------- | ------------------------------------------------------------------ |
| `:b`, `:bold`, `:!`                     | Wraps value in `<b>`            | Editor-only (uses Unity rich text)                                 |
| `:i`, `:italic`, `:_`                   | Wraps value in `<i>`            | Editor-only                                                        |
| `:json`                                 | Serializes value via `ToJson()` | Writes `"[unavailable]"` on failure                                |
| `:#color`, `:color=name`, `:color=#hex` | Wraps with `<color=...>`        | Editor-only. Named colors resolve to `UnityEngine.Color` constants |
| `:42`, `:size=42`                       | Wraps with `<size=42>`          | Editor-only. Integers 1–100 (or any positive int)                  |

- Combine tags using commas: `$"{stats:json,b,color=yellow}"` emits bold, colored JSON.
- If a getter throws or an IL2CPP player lacks a converter, `:json` writes the JSON string `"[unavailable]"`. It skips `ToString()` so the fallback cannot throw or insert unescaped text. Other arguments still appear. This fallback applies only to the log tag. Direct calls to `ToJson()` still report serialization errors.
- Tags are applied in priority order and deduplicate automatically, so repeating `:b` has no effect.
- Players drop editor-only tags and print the plain value, so `$"{42:color=red}"` logs `42`. A custom tag registered with `editorOnly: true` behaves the same way, even if its name is also a number format such as `x`.
- Number formats that resemble a color or size tag, such as `$"{score:#,##0}"` and `$"{id:000}"`, still format numbers in players. The Editor treats them as tags.

---

## Custom Decorations

Register project-specific tags at startup (for example, in an `InitializeOnLoad` editor script or a runtime bootstrapper):

```csharp
using WallstopStudios.UnityHelpers.Core.Extension;
using WallstopStudios.UnityHelpers.Core.Helper.Logging;

[InitializeOnLoad]
internal static class LoggingBootstrap
{
    static LoggingBootstrap()
    {
        UnityLogTagFormatter formatter = WallstopStudiosLogger.LogInstance;

        formatter.AddDecoration(
            predicate: tag => tag.StartsWith("stat:", StringComparison.OrdinalIgnoreCase),
            format: (tag, value) =>
            {
                string label = tag.Substring("stat:".Length);
                return $"<color=#7AD7FF>[{label}]</color> {value}";
            },
            tag: "StatLabel",
            priority: -10 // run before built-ins
        );
    }
}
```

Key APIs:

- `AddDecoration(string match, Func<object,string> format, string tag = null, int priority = 0, bool editorOnly = false, bool force = false)`
- `AddDecoration(Func<string,bool> predicate, Func<string,object,string> format, string tag, int priority = 0, bool editorOnly = false, bool force = false)`
- `RemoveDecoration(string tag, out DecorationEntry decoration)` to swap or disable decorators at runtime.
- `UnityLogTagFormatter.Separator (',')` controls how stacked tags are parsed.

A tag's predicate can run on a worker thread when no dispatcher accepts the message, so avoid Unity calls in it.

For each tag, matching decorations run in ascending priority order. At the same priority they run in registration order. Setting `force: true` replaces an existing tag in place or moves it to the end of the requested priority group.

If you call `Format` directly from multiple threads, serialize calls on the same formatter instance.

A call to `Format` uses one set of registrations for the whole value, including stacked tags. A predicate or formatter can add, remove or replace a tag. A nested call sees the change immediately, as does the next call. For example, a tag can remove itself and still finish decorating the current value.

`MatchingDecorations` shows the formatter's live priority groups. Treat these groups as read-only. Inspect them and the tag names in `Decorations` only while registrations are stable. Each formatter owns its lists. If you keep a group and remove its last tag, that group stays empty. Registering a tag at the same priority creates a new group. You can discard a formatter without removing its tags first.

---

## Extension Method Cheat Sheet

| API                                                                                                      | Description                                                                                       |
| -------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| `component.Log(FormattableString, Exception e = null, bool pretty = true, bool stackTrace = true)`       | Sends an info log through the formatter. `[Conditional]` on `ENABLE_UBERLOGGING`/`DEBUG_LOGGING`. |
| `component.LogWarn(...)`, `component.LogError(...)`, `component.LogDebug(...)`                           | Severity-specific variants with the same signature.                                               |
| `component.GenericToString()`                                                                            | Serializes all public fields/properties into JSON (used by the formatter when you pass `:json`).  |
| `component.EnableLogging()` / `component.DisableLogging()`                                               | Per-object toggle checked before sink delivery and text formatting.                               |
| `component.GlobalEnableLogging()` / `component.GlobalDisableLogging()` / `SetGlobalLoggingEnabled(bool)` | Global kill switch suitable for in-game consoles or dev toggles.                                  |
| `WallstopStudiosLogger.IsGlobalLoggingEnabled()`                                                         | Query current state (useful for tooling UIs).                                                     |

Additional behavior:

- [Worker delivery and shutdown](#worker-delivery-and-shutdown) covers main-thread routing and offline output.
- The optional `|thread|` label identifies the thread that formats the message. A worker message delivered on the main thread uses the main thread layout. To capture the caller's thread, record it inside the sink.
- **Context awareness:** Unity context objects are forwarded to `Debug.Log*`, preserving click-to-focus navigation even when logs originate from pooled helper classes.
- **`stackTrace: false` for a diagnostic that repeats:** Unity captures a managed stack trace for every log whose type is configured `ScriptOnly`, which is the default for all three severities. Pass `stackTrace: false` for anything logged once per object at load or once per frame; the message, its context and its click-to-focus survive. Keep the default everywhere else: a one-off error is worth a stack.

---

## Best Practices

1. **Register tags once**: Use static constructors or `[RuntimeInitializeOnLoadMethod]` to register project-wide tags. Avoid allocating per-frame delegates.
2. **Prefer interpolation**: `$"{health:json}"` keeps minimal formatting allocations compared to `string.Format`.
3. **Use `stackTrace: false` for repeated diagnostics**: A message that already names its component, field and type gains nothing from a stack trace that repeats the same internal path on every call.
4. **Use `pretty: false` for exporters**: When writing to files or parsing logs, disable prefixes to simplify downstream tooling.
5. Reserve `LogWarnAlways` and `LogErrorAlways` for release diagnostics. Use the conditional methods for high-volume traces and keep their symbols off in release builds.
6. **Verify custom decorations**: Cover custom tags and their priority order in a scene or test so new decorations cannot change the output of existing log calls.

---

## Related Topics

- [Unity Main Thread Dispatcher](./unity-main-thread-dispatcher.md): Ensures background logs can find the main thread safely.
- [Helper Utilities Overview](../utilities/helper-utilities.md): Highlights other runtime helpers.
