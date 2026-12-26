# Unity Main Thread Dispatcher

`UnityMainThreadDispatcher` provides thread-safe access to Unity's main thread from background workers, ensuring callbacks execute correctly and preventing common threading errors.

## Overview

| Component                   | Purpose                              | Usage Pattern                           |
| --------------------------- | ------------------------------------ | --------------------------------------- |
| `UnityMainThreadDispatcher` | **Dispatch** work to the main thread | `dispatcher.RunOnMainThread(() => ...)` |

<a id="unitymainthreadguard"></a>

The package's internal main-thread assertion helpers are not part of the public API. Consumer code should use `UnityMainThreadDispatcher`.

## UnityMainThreadDispatcher

`UnityMainThreadDispatcher` is the package-wide bridge for marshaling callbacks from worker threads back onto Unity's main thread. It is implemented as a `RuntimeSingleton<UnityMainThreadDispatcher>`, is marked `[ExecuteAlways]`, and runs both in Edit Mode and Play Mode so background logging, importers, and build scripts can all enqueue work safely.

Auto-creation is off by default. To use the dispatcher, either add a `UnityMainThreadDispatcher` component to a bootstrap GameObject or enable scoped auto-creation with `UnityMainThreadDispatcher.AutoCreationScope.Enabled(...)`. `Instance` returns an existing dispatcher or `null` when auto-creation is off and no component is present.

### Basic Usage

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Helper;

public class BackgroundProcessor
{
    private readonly UnityMainThreadDispatcher _dispatcher;

    public BackgroundProcessor(UnityMainThreadDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public void ProcessOnWorkerThread()
    {
        if (_dispatcher == null)
        {
            return;
        }

        // Queue work from any thread to execute on Unity's main thread
        _dispatcher.RunOnMainThread(() =>
        {
            // This code executes on the main thread during the next Update
            Debug.Log("Safe to call Unity APIs here");
            Object.FindObjectOfType<Player>().UpdateState();
        });
    }
}
```

Actions run in the order in which they were queued. When a running action queues another one, that one
runs in the following `Update`, so an action can queue itself again to run once per frame.

Resolve `UnityMainThreadDispatcher.Instance` on the main thread, such as in a bootstrap component's
`Start`, and pass the reference to worker code. Reading `Instance` on a worker thread throws
`InvalidOperationException` when auto-creation is enabled and no dispatcher is cached yet.

### API

```csharp
// Queue action to run on main thread (logs warning if queue is full)
UnityMainThreadDispatcher.Instance.RunOnMainThread(Action action);

// Queue action silently (returns false if queue is full, no warning)
bool queued = UnityMainThreadDispatcher.Instance.TryRunOnMainThread(Action action);

// Check current queue depth
int pending = UnityMainThreadDispatcher.Instance.PendingActionCount;

// Configure queue limit (0 = unlimited)
UnityMainThreadDispatcher.Instance.PendingActionLimit = 4096;
```

### Which Token Cancelled

`RunAsync(Func<CancellationToken, Task>, CancellationToken)` reports the token that actually
cancelled the work, so a caller racing its own timeout against an unrelated one can tell them apart:

| What cancelled                       | `OperationCanceledException.CancellationToken` |
| ------------------------------------ | ---------------------------------------------- |
| The caller's token, before the start | The caller's token                             |
| The caller's token, mid-flight       | The caller's token                             |
| The delegate, with its own token     | The delegate's token                           |
| The delegate, with no token          | `CancellationToken.None`                       |

Queue rejection is a fault, not a hang: when the dispatcher's queue is full the returned task
completes with an `InvalidOperationException` naming the limit.

### Dispatcher Lifetime

Destroying a dispatcher cancels its queued `RunAsync` and `Post<T>` tasks without executing their
callbacks. An asynchronous delegate that has already started completes normally, including its
original exception or cancellation token. Calls through a destroyed reference return canceled tasks;
`TryRunOnMainThread` returns false and plain `RunOnMainThread` drops the work without an overflow warning.

A dispatcher on a never-active GameObject cannot receive Unity's destruction callback. It rejects
submissions until `Awake` or `OnEnable` initializes it. After that, disabling it pauses execution but
still allows queuing. Re-enable it to resume work, or destroy it to cancel pending tasks. Keep a live
reference for the operation and handle `OperationCanceledException` when a scene transition retires
that dispatcher. Caller-owned tasks wrapped manually around plain `RunOnMainThread` callbacks are
outside this cancellation contract; use `RunAsync` or `Post<T>` for awaited work.

### Use Cases

The examples below assume a `UnityMainThreadDispatcher` component is present or auto-creation
is enabled. Resolve `Instance` once on the main thread before starting worker code, and pass that
reference to the worker; guard against `null` when auto-creation is disabled. A worker thread that
reads `Instance` while auto-creation is enabled and no dispatcher is cached throws
`InvalidOperationException`.

```csharp
// Async/await with Unity API access
public async Task<GameObject> LoadAssetAsync(string path)
{
    UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
    if (dispatcher == null)
    {
        return null;
    }
    GameObject asset = await LoadFromDiskAsync(path);

    // Marshal instantiation to main thread
    TaskCompletionSource<GameObject> tcs = new();
    dispatcher.RunOnMainThread(() =>
    {
        tcs.SetResult(Object.Instantiate(asset));
    });

    return await tcs.Task;
}

// Thread Pool work
UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
if (dispatcher != null)
{
    ThreadPool.QueueUserWorkItem(_ =>
    {
        ComputedData data = ProcessHeavyComputation();

        dispatcher.RunOnMainThread(() =>
        {
            ApplyToScene(data);  // Safe Unity API calls
        });
    });
}

// Task continuation
UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
if (dispatcher != null)
{
    Task.Run(() => ComputeData())
        .ContinueWith(task =>
        {
            dispatcher.RunOnMainThread(() =>
            {
                DisplayResults(task.Result);
            });
        });
}
```

## Default Bootstrapping Flow

Auto-creation is off by default. When auto-creation is enabled, package bootstraps handle the dispatcher lifecycle:

- In players, a `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]` bootstrap creates the dispatcher before your own runtime initialization callbacks run, so worker threads can enqueue diagnostics as soon as the game loads.
- In the editor, an `[InitializeOnLoadMethod]` bootstrap mirrors that behavior for Edit Mode tools. It skips while Play Mode is running so it does not duplicate a scene-side instance.
- Both entry points check that they are on the main thread before touching Unity APIs, so the dispatcher is created on the real main thread even when background code tries to force instantiation.

The bootstrapped GameObject is a normal scene object. Add the component yourself in a bootstrap scene when you want explicit setup.

## Opting In/Out of Auto-Creation

Use `UnityMainThreadDispatcher.AutoCreationScope` to enable or disable auto-creation for a bounded block of code, especially in tests where you want scenes to unload cleanly and Unity not to warn about objects surviving domain reloads:

### AutoCreationScope (scoped toggles)

`UnityMainThreadDispatcher.AutoCreationScope` wraps the toggle and cleanup pattern in an `IDisposable` so you cannot forget to restore the previous state:

<!-- doc-sample: compiles -->

```csharp
using UnityMainThreadDispatcher.AutoCreationScope scope =
    UnityMainThreadDispatcher.AutoCreationScope.Disabled(
        destroyExistingInstanceOnEnter: true,
        destroyInstancesOnDispose: true,
        destroyImmediate: true   // prefer true in tests, false in runtime code
    );

// Auto-creation is disabled inside the scope; manually enable or create instances as needed.
```

- `Disabled(...)` disables auto-creation and, by default, destroys existing dispatcher instances on enter and any dispatcher instances created inside the scope on dispose.
- `Enabled(...)` enables auto-creation. By default it leaves existing instances in place and does not destroy instances created inside the scope on dispose. Pass `destroyExistingInstanceOnEnter` or `destroyInstancesOnDispose` when both sides need cleanup.
- On dispose, the scope restores the previous auto-creation state and, when requested, destroys any dispatcher instances created during the scoped work so following tests inherit a clean slate.
- `destroyImmediate: true` is recommended in Edit Mode tests; runtime code can use `false`.
- Cleanup destroys scene instances only. It preserves loaded prefab assets and their dispatcher components.

## Test Bootstrap Workflow

Use `AutoCreationScope` to keep dispatcher lifetime predictable in automated suites. Create a scope in fixture setup and dispose it in teardown:

```csharp
using NUnit.Framework;
using WallstopStudios.UnityHelpers.Core.Helper;

public sealed class DispatcherAwareTests
{
    private UnityMainThreadDispatcher.AutoCreationScope _scope;

    [SetUp]
    public void SetUp()
    {
        _scope = UnityMainThreadDispatcher.AutoCreationScope.Enabled(
            destroyExistingInstanceOnEnter: true,
            destroyInstancesOnDispose: true,
            destroyImmediate: true);
    }

    [TearDown]
    public void TearDown()
    {
        _scope.Dispose();
        _scope = null;
    }

    [Test]
    public void DispatcherIsAvailableInTest()
    {
        UnityMainThreadDispatcher dispatcher = UnityMainThreadDispatcher.Instance;
        Assert.That(dispatcher != null);
    }
}
```

### Re-enabling per Test

Use the scope that matches what a test needs:

1. `AutoCreationScope.Enabled(...)` guarantees that accessing `Instance` creates a dispatcher on the main thread for the scope's lifetime.
2. `AutoCreationScope.Disabled(...)` lets a test verify behavior when no dispatcher exists; accessing `Instance` returns `null` unless the test creates one.
3. Dispose the scope in teardown so the previous auto-creation state returns and no test-created dispatcher survives.

For a suite-wide scope, create one scope in an NUnit `[SetUpFixture]` `[OneTimeSetUp]` and dispose it in `[OneTimeTearDown]`.

<a id="testing-patterns"></a>

Following this workflow keeps Unity from warning about leaked GameObjects during test teardown, prevents worker threads from instantiating the dispatcher off-thread, and documents exactly when auto-creation is in effect for your tests.
