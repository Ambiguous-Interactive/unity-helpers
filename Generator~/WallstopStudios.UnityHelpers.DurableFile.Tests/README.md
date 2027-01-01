# DurableFile regression tests

This pure .NET NUnit project compiles the repository's actual
[DurableFile](../../Runtime/Core/Helper/DurableFile.cs),
[FileHelper](../../Runtime/Core/Helper/FileHelper.cs),
[SemaphoreLease](../../Runtime/Core/Threading/SemaphoreLease.cs), and
[DisposalLease](../../Runtime/Utils/DisposalLease.cs) sources through project links. It does not copy,
rewrite, or inject test hooks into those production files.

The project-local `File` type occupies the helper namespace only in this test assembly. It forwards
filesystem calls to `System.IO.File` and simulates specific replacement and move failures.
The test-local `RuntimeInformation` forwards platform queries to the host by default. The Windows
failure cases select the Windows branch and model the on-disk outcomes that Microsoft documents
for replacement errors 1176 and 1177. The test-local `Thread` and `ThreadPool` forward to the host
and can refuse a queued file operation. Tests perform real staging writes,
flushes, ownership acquisition, cleanup, supported replacement, and creation on the host filesystem.
The Linux cross-mount test checks that a stage cannot become a direct copy at the destination.
The journal tests also refuse managed file moves while publishing a new save, rolling back a deletion
and publishing the commit marker. These capability failures are controlled simulations, not evidence that a Unity player or native
filesystem rejects atomic replacement.

`MathDependency` supplies only the integer `PositiveMod` dependency needed to choose a semaphore gate.
Its arithmetic body follows [WallMath](../../Runtime/Core/Helper/WallMath.cs); it is a test dependency,
not the production math library under test. The real production semaphore and disposal leases remain
linked. No Unity objects or Unity APIs are involved.

The nonparallel fixture exercises eight public publication paths: text, encoded text, whole and
ranged bytes, copy, async text, async bytes, and async copy. It checks both unsupported exception forms, whether a later
move would succeed or fail, supported existing-file replacement, first creation, and a fresh operation
following a rejected replacement. It asserts exact previous bytes, returned errors, absence of
fallback deletion, staged-file cleanup, and release of staging ownership. The Windows controls
check that a failed replacement leaves the old file in place, restores the backup, or retains the
backup when a competing destination blocks restoration. They also check that another write
leaves the retained backup intact.

Sharing, locking and replacement refusal cases also cover conditional writes. Each call must
stop on the first replacement error. The Windows controls hold a reader open until the call
returns and replace a copy source during publication. The optional latency probe uses actual
4 KiB staging writes with a controlled replacement failure. Run it separately in Release mode.

```bash
npm run test:durable-file -- --filter FullyQualifiedName~MeasureWriteLatency --logger "console;verbosity=normal"
```

On Windows, the linked backup fixture holds an image mapping on a disposable PE file.
It checks that subsequent writes preserve the new bytes, honor delete-sharing restrictions,
and reclaim the verified backup after the handle closes. It also checks that a different
file placed at the same backup path survives.

The conditional text tests create a competing file immediately after the real absence read.
They check that late creation reports a conflict and preserves the competing bytes, and that
publication succeeds with a clean staging directory when the destination stays absent. They cover
the host publication path, including exclusive rename on supporting Unix filesystems, and the
Windows branch through the platform selector. The success controls also cover destination names
that fit on disk but would overflow the filename limit if used as a staging-name prefix.

`FileHelperInitializationTests` starts the same assembly as an isolated executable on 64-bit Linux.
Its child lowers its own `RLIMIT_FSIZE` and ignores `SIGXFSZ` before calling the actual source-linked
initializer. Both buffered 128-byte writes and direct 65,536-byte writes exceed limits of zero, one,
and 63 bytes. The parent verifies failure leaves the destination absent and no staging files, then
retries without a limit and checks exact contents. These are real kernel write/flush refusals rather
than injected failure branches; the parent process and other tests retain their original limits.
Null initialization, an existing file, and a directory collision are also covered. These host results
remain distinct from Unity player qualification.

Run from the repository root:

```bash
dotnet test Generator~/WallstopStudios.UnityHelpers.DurableFile.Tests/WallstopStudios.UnityHelpers.DurableFile.Tests.csproj -c Release --nologo
```

Native Unity tests retain responsibility for Unity-runtime and player-platform behavior. This project
covers the deterministic exception path without claiming native platform qualification.

`FileOperationQueueTests` runs here on .NET as well as in Unity. Its check that finished operations are
released needs a precise garbage collector, so it compiles only outside Unity.

## Rollback journal

Run the public file set and internal v1 journal tests on Linux, local Windows NTFS or local Apple Silicon APFS
with a writable temporary directory on that file system.

```bash
npm run test:durable-file -- --filter "FullyQualifiedName~DurableFileJournalTests|FullyQualifiedName~DurableFileSet"
```

Each writer and recovery checkpoint uses a separate process. Termination tests check that reopening
recovers a complete old or committed set and that another interruption during rollback is safe.
They do not simulate loss of power. Keep the owned root and its ancestors stable throughout a
transaction. The process gate uses the open directory's file identity, so alternate spellings of
the same root wait together. Other processes still contend on the writer file.

The public file set tests reopen interrupted journals through the snapshot API. They check
the original bytes after a failed publication, the committed bytes after a cleanup failure,
blocked recovery when another writer changed a file, and competing writers sharing one snapshot.
Writer versions check length and content across the streaming buffer boundary, including
absent and empty files. An unchanged file keeps its recovery copy and participates in
conflict checks even when the writer skips its replacement.
The host fixture forces read failures at specific publication and cleanup steps. It also
uses the platform shim to refuse opening the directory for synchronization after the commit
marker appears. Recovery must verify the marker and all published data before reporting a
commit with a warning. A conflict can also carry a warning if removing its staged files fails.
These simulations complement the real process and file size controls.

The Apple Silicon journal requires a local APFS mount and a successful hardware flush
(`F_FULLFSYNC`) on files and directories. A rejected root barrier stops opening before publication.
An error after publication can require recovery. Reopen under the same ownership protocol before
reading the set. Ordinary writes retain their file flush fallback. Public single-file operations
still refuse `syncParentDirectory` on macOS. No mobile, browser or Intel Mac journal support is implied.

The macOS workflow mounts a disposable 64 MiB APFS image and points
`WALLSTOP_JOURNAL_TEST_VOLUME` at its root. Leave this variable unset for ordinary local tests.
The two capacity cases deliberately fill the image, check for a disk-full error during writing
or recovery, release space and reopen twice. The workflow detaches the image on exit.

### Measure publication and recovery

Run the explicit measurement on the file system used for temporary files.

```bash
npm run test:durable-file -- --filter Name~MeasurePublicationAndRecovery --logger "console;verbosity=detailed"
```

The fixture compares direct writes with journal publication and rollback after all destinations
have changed. It reports elapsed time, managed bytes allocated on the calling thread and total
staged file lengths. Each case warms up twice and records seven samples. It checks the resulting
bytes and workspace cleanup outside each timed operation.

Use the same runtime, temporary path and storage for both builds. Alternate build order and retain
all samples. A memory file system can help isolate CPU and allocation costs. Use separate measurements
on the target storage to assess flush latency.
