# Durable File Guarantees

Choose `DurableFile` for individual files and `DurableFileSet` for a set that must recover together.

## Contents

- [Scope](./durable-file-guarantees.md#scope)
- [Definitions](./durable-file-guarantees.md#definitions)
- [Current guarantees](./durable-file-guarantees.md#current-guarantees)
- [Platform matrix](./durable-file-guarantees.md#platform-matrix)
- [Recover a set of files](./durable-file-guarantees.md#recover-a-set-of-files)
- [Odin migration backups](./durable-file-guarantees.md#odin-migration-backups)
- [Failure model](./durable-file-guarantees.md#failure-model)

## Scope

`DurableFile` stages a complete file in the destination directory, forces the staged bytes toward
storage, and publishes the staged file with a replacement primitive. It also owns a per-path
cooperating-writer lock. It does not own the destination format, the caller's schema, or writers
that bypass its API.

Use it for a file that must keep its previous contents if a write fails. The guarantee has
exceptions: a failed directory barrier can leave the new file live, and a failed Windows
restoration can leave the destination absent. See the
[failure model](./durable-file-guarantees.md#failure-model). It does not make a multi-file update
atomic or replace your save format.

## Definitions

- **Atomicity** means a reader observes either the old state or the new state, never a torn or
  partially published state.
- **Consistency** means the published state satisfies the caller's schema and digest rules. A
  complete file is not automatically a valid document.
- **Isolation** means concurrent cooperating operations do not observe each other's staged state.
  Isolation is not protection from tools that write the same path directly.
- **Durability** means a completed operation survives a process crash and, where the platform
  supports it, a power loss. File-data and directory-entry durability are separate barriers.

For a single file, a successful publication is atomic on supported local file systems, with optional
directory-entry durability. A failed Windows restoration can leave the destination absent with only
the named backup, so a failure is not an old-or-new atomic outcome. The group move methods on `DurableFile` order the
moves. To publish several related files together, use a
[participating file set](./durable-file-guarantees.md#recover-a-set-of-files).

## Current guarantees

These guarantees apply to `TryWriteAllText`, `TryWriteAllBytes`, `TryCopy`, `TryReadAllText`,
`TryReadAllLines`, `TryReadAllBytes`, `TryReadAllBytesOwned`, `TryAppendAllText`, `TryDelete`,
`TryCompareExchangeBytes`, `TryMoveWithSidecars` and `TryMoveGroupForRecovery`.

- Whole-file writes and copies stage unique sibling files and publish complete contents.
- A supported replacement preserves the previous destination until the new file is ready.
- [Whole-file reads](./helper-utilities.md#read-text-lines-and-bytes) use one open handle and
  serialize with same-process `DurableFile` writes to the same path until the handle closes.
  A detected length change fails the read. Text decoding runs after the handle closes.
- On Windows, read and copy source handles permit replacement while retaining the original file
  for the reader. They deny in-place writes. Comparisons and journal ownership keep stricter sharing.
- On Windows, generated paths use extended path syntax when the extra suffix would exceed the
  ordinary limit. A filename too long for the lock suffix uses a short lock derived from its
  case-normalized name. The requested destination must itself be valid on the host.
- On Windows, a sharing violation or error `1175` leaves the previous save in place. The caller
  receives the original error on the first failed replacement. Submit a fresh save after the
  competing handle closes. The helper releases staging and ownership without sleeping.
- On Windows, a failed replacement can retain a named backup and identify its path in the error.
- A failed staging cleanup can leave a sibling stage file. Public write and copy errors do not carry
  that stage path; identify it by `DurableFile.TemporarySuffix` in the destination directory.
- Cooperating writes, copies, appends, deletes and compare-and-exchange operations serialize per
  destination in the process.
- On local Windows, macOS and Linux file systems that support the required locks, cooperating
  processes share the same destination lock. A competing owner reports failure and can retry.
- `TryCompareExchangeBytes(..., syncParentDirectory: true)` waits for the directory update on
  supported Linux file systems and local Windows NTFS. If that directory barrier fails after the
  value was exchanged, the method returns `false` while `restored` is `true` and the new file stays
  live. Read the current state before retrying; the failed barrier does not reverse publication.
- Ordinary writes on macOS request a hardware file flush where the volume supports it.
- Unsupported replacement reports failure and leaves the existing destination in place. An absent
  destination on desktop is published by exclusive rename or by a hard link to the already flushed
  stage. Both operations expose the complete file at once. If neither is available, publication fails
  without copying bytes into the destination.
- `TryMoveGroupForRecovery` does not overwrite a file. It accepts a group whose database is missing,
  and it succeeds without a move when the group has no files. After a failed move it restores the
  database last, and only when every original name in the group is free at the last check. Otherwise
  it returns restored journals to their recovery names where it can. `DisplacedPaths` lists the
  files at recovery names. See the
  [recovery example](./helper-utilities.md#durable-writes-for-player-data).

It does not provide:

- Atomicity across several paths. `TryMoveWithSidecars` and `TryMoveGroupForRecovery` move the
  database first and each present sidecar afterward. A process or power interruption between moves
  can still split the group
  ([#1354](https://github.com/Ambiguous-Interactive/unity-helpers/issues/1354)).
- Protection from a program that ignores the locks. It can create a journal between the last check
  and the rename that restores the database.
- A durable directory entry by default. A power loss can lose the rename even when the file data
  reached storage.
- Isolation from non-cooperating writers, network file systems, tools that replace the lock file, or
  writers that resolve the same path differently.
- Atomic append. An interrupted append can leave a partial final record.
- A browser storage contract. WebGL uses the browser's file-system shim, whose replacement and
  quota behavior is outside the desktop matrix.

## Platform matrix

The first four capability columns describe `DurableFile`. The last column describes where
callers can opt into [coordinated recovery](./durable-file-guarantees.md#recover-a-set-of-files)
with `DurableFileSet`. Ordinary writes to several files remain independent.

`Supported` means the behavior is verified on that platform and file system. `Best effort` means the
API reports failure rather than claiming the guarantee, but the path is not verified on every
runtime and file system. `Unqualified` means the path is untested.

| Platform                                    | Single-file replace                                                                                     | File-data barrier                                       | Directory barrier                                        | Cross-process lock              | File set recovery           |
| ------------------------------------------- | ------------------------------------------------------------------------------------------------------- | ------------------------------------------------------- | -------------------------------------------------------- | ------------------------------- | --------------------------- |
| Windows Editor/Standalone (local NTFS/ReFS) | Supported, with backup and immediate contention reporting                                               | Supported                                               | Supported with `syncParentDirectory: true` on local NTFS | Supported on local file systems | Fixed local NTFS            |
| Linux Editor/Standalone (ext4/XFS/Btrfs)    | Supported with `File.Replace` for existing files and `renameat2(RENAME_NOREPLACE)` for exclusive create | Supported                                               | Supported with `syncParentDirectory: true`               | Supported on local file systems | Local storage only          |
| macOS Editor/Standalone (APFS/HFS+)         | Supported with `File.Replace` for existing files and `renamex_np(RENAME_EXCL)` for exclusive create     | Supported with a hardware flush where the volume allows | Unqualified with `syncParentDirectory` unavailable       | Supported on local file systems | Local APFS on Apple Silicon |
| Android (ext4/F2FS)                         | Best effort with Unix rename semantics                                                                  | Best effort                                             | Unqualified                                              | Unqualified                     | Not provided                |
| iOS (APFS)                                  | Best effort with Unix rename semantics                                                                  | Best effort                                             | Unqualified                                              | Unqualified                     | Not provided                |
| WebGL (browser file-system shim)            | Best effort where replacement is supported                                                              | Best effort                                             | Unqualified                                              | Not applicable                  | Not provided                |

On macOS the matrix covers the Editor and Mono players. **macOS IL2CPP is unqualified.**
IL2CPP players need access to `/proc/self/fd` on Linux and `/dev/fd` on macOS. This lets the
managed stream use the same file as the native lock or flush, even if the file moves.
If your sandbox blocks that access, the operation reports a failure.

The matrix intentionally separates file-data and directory-entry durability. A successful
`Flush(true)` does not prove that the directory entry survived a power loss. Only a platform and
file system that honor both barriers can make that claim.

## Recover a set of files

Use `DurableFileSet` when several small files must agree after a process exits unexpectedly.
Participating readers see the complete old set or the complete committed set. If recovery or a
read fails, they get no snapshot. Existing files keep their names and byte formats.

### Keep disk access off the frame loop

On supported desktop storage, await `ReadAsync`, `ReadVersionAsync` and `CompareExchangeAsync`.
They run recovery, file reads and writes, and directory flushes on a worker. Each result reports
any error. Check the exchange outcome even when an error is present. Await completion before
closing the player. A queued operation can be lost on exit.

The methods use [FileOperationQueue](./helper-utilities.md#keep-every-file-operation-in-order) with the directory
as the queue key. Never block a queued operation on a later task for that directory. Cancellation
is checked at submission and when the worker takes the request. A cancelled read reports
`OperationCanceledException`. A cancelled save returns `Rejected` with the same error. Once the
worker starts the operation, cancellation cannot interrupt recovery or hide a commit.

Web players and `SINGLE_THREADED` builds report `PlatformNotSupportedException` before file
access. A worker does not expand the [platform matrix](#platform-matrix). The synchronous
`TryRead`, `TryReadVersion` and `CompareExchange` methods can block the caller.

### Adopt the directory together

1. Choose an existing, stable, writable directory with access restricted to the application.
   Even without an interrupted update, the first read can create the journal workspace
   `.wallstop-durable-journal` and the lock file `.wallstop-durable-journal-lock`. Reserve both
   names. Keep the directory and its parents in place. Make sure the process and directory
   permissions protect new files, including staged copies. A replacement or rollback can
   create a file with different permissions. Avoid this API when per-file permissions,
   access control lists, ownership, timestamps or other metadata must survive. Make a backup
   and check existing files before switching callers.
   The first snapshot accepts existing bytes as they are, including any earlier inconsistencies.
2. Move every reader and writer to this protocol. During recovery even a read can write files.
   Opening a path directly can expose a partial update. Single-file helpers use separate locks.
   Keep directory scans, older builds and other tools out until a successful recovery and all
   participating operations have stopped. Enumerate only your own data names.
3. Await `ReadAsync` once for the complete selection. Use that snapshot for every related read,
   including later reads for the same decision. Validate the data before using it.
4. Prepare every replacement before calling `CompareExchangeAsync`. Supply the original directory
   and every selected name with the same spelling. A changed path, directory identity, file
   presence or content can cause a conflict. Comparison uses content digests, so replacing a
   file with identical bytes is indistinguishable from leaving it alone.
5. Check the outcome and report any error, including a warning on a commit or a conflict.
   Reopen through `ReadAsync` before making another decision. If the process stops without
   a result, inspect a fresh snapshot before retrying.

If a save needs only a conflict check, await `DurableFileSet.ReadVersionAsync` before preparing
the update. It streams the selected files and returns a `DurableFileSetVersion` with their
names, presence, lengths and digests. Await `CompareExchangeAsync` on that version. If you already
loaded a snapshot, keep its `Version` for the same check and release the snapshot when you
finish reading it. Capturing a new version after editing can hide intervening changes.

The following example gives the caller both previous values to validate before saving.
It obtains the replacements after approval. `CompareExchangeAsync` copies them before it returns its task.
`TryGetBytes` returns true for a selected name, with null for an absent file and an owned array
for a present one. A zero-length array represents an empty file. An unselected name returns
false. Mutating a returned array cannot change the snapshot.

<!-- doc-sample: compiles -->

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WallstopStudios.UnityHelpers.Core.Helper;

public static class SettingsPair
{
    public static async Task<string> SaveAsync(
        string directory,
        Func<byte[], byte[], bool> approve,
        Func<(byte[] Display, byte[] Controls)> prepare
    )
    {
        const string Display = "display.bin";
        const string Controls = "controls.bin";
        string[] names = { Display, Controls };
        FileOperationResult<DurableFileSet> read = await DurableFileSet.ReadAsync(directory, names, 65536);
        if (!read.Succeeded)
        {
            return $"Could not open settings. {read.Error.Message}";
        }

        DurableFileSet files = read.Value;
        if (!files.TryGetBytes(Display, out byte[] oldDisplay)
            || !files.TryGetBytes(Controls, out byte[] oldControls)
            || !approve(oldDisplay, oldControls))
        {
            return "Update cancelled.";
        }

        (byte[] display, byte[] controls) = prepare();
        Dictionary<string, byte[]> changes = new()
        {
            { Display, display },
            { Controls, controls }
        };
        (DurableFileSetOutcome outcome, Exception error) =
            await files.CompareExchangeAsync(directory, changes);
        string message = outcome switch
        {
            DurableFileSetOutcome.Committed when error == null => "Saved.",
            DurableFileSetOutcome.Committed => "Saved. Check the warning and reopen before continuing.",
            DurableFileSetOutcome.Conflict => "Reopen and review the changed settings.",
            DurableFileSetOutcome.Rejected => "Check the proposed update.",
            DurableFileSetOutcome.RolledBack => "Original settings restored.",
            _ => "Keep the directory intact and retry recovery."
        };
        return error == null ? message : $"{message} {error.Message}";
    }
}
```

### Interpret the outcome

| Result             | What to do                                                                                                                                      |
| ------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------- |
| `Committed`        | The new set committed. Report any warning and reopen. Never repeat the update because of a warning.                                             |
| `Conflict`         | This exchange published nothing. Read again and reconsider the change.                                                                          |
| `Rejected`         | The exchange did not start. Check the error for cancellation, invalid input or an unavailable worker.                                           |
| `RolledBack`       | Recovery verified the original bytes and absences. Address the failure before proposing a new update.                                           |
| `RecoveryRequired` | A lock, storage failure or damaged journal prevented a safe decision. Preserve the directory and retry `ReadAsync` after resolving the problem. |

If flushing the directory fails after publication of the commit marker, recovery can verify
the marker and all new file contents and return `Committed` with the error. A failure to remove
staged files after detecting a stale snapshot can return `Conflict` with the error. Neither
warning authorizes another write.

If recovery finds conflicting data, keep the journal for inspection. Deleting it can discard
the only copy of an original file. A later successful read can include another writer's update.

### Limits and costs

- Choose 1 to 64 distinct names of up to 96 ASCII characters each. Use letters, digits,
  underscores, hyphens and single interior periods. Avoid device names such as `CON.txt`
  and names differing only by case. Subdirectories and links are outside the contract.
- `maximumBytes` bounds the sum of selected payload lengths per generation. The caller supplies
  non-null arrays for every replacement. Omitted files and null values cause rejection.
  Keep collections and arrays stable during each call. Before returning a task, asynchronous
  methods copy the names and `CompareExchangeAsync` also copies every replacement byte on the
  caller's thread. Await each save before queueing more. The next save of a similar size then reuses
  the copy's buffer instead of allocating one. Up to two buffers of each size stay in memory for reuse,
  16 MiB in total at most, and none larger than 4 MiB. The synchronous writer borrows the arrays
  until it returns. Allow memory for the snapshot and the independent copies returned by
  `TryGetBytes`. Capturing only a version avoids retaining the old payloads.
- An unchanged file still gets a recovery copy and participates in conflict checks.
  The writer skips staging a second copy and replacing the live file.
- Recovery can restore a larger previous generation before a smaller read limit rejects it.
  Budget disk space for copies of both generations, the journal records and a temporary file
  as large as the largest original. Repeated flushes and verification reads can be slow.
  Use the worker methods to keep this disk work off time-sensitive frames.
- Cooperating threads serialize on directory identity. A nested call by the owning thread
  fails. A competing process can receive an ownership error and must reopen later.
- Use local Linux storage, a fixed NTFS drive on Windows or local APFS on Apple Silicon.
  File and directory flushes must succeed. On Apple Silicon both require `F_FULLFSYNC`.
  On Linux the caller must verify that storage is local. The helper does not detect network
  mounts. Keep network volumes, Intel Mac, mobile and browser storage outside this protocol.
  Physical power loss remains unverified.

## Odin migration backups

The [Odin migration tool](../../guides/odin-migration-guide.md#backup-publication-and-recovery)
uses an internal rollback journal for small backup sets on local Linux storage, fixed NTFS drives
on Windows, and local APFS volumes on Apple Silicon. The volume must support file and directory
flushes. On Apple Silicon both require `F_FULLFSYNC`. Keep the backup directory and its parents
in place until the operation ends.

Both transactions and individual backup writes require unused filenames. During rollback the
journal checks all destinations before removing any files and rechecks each file before removal.
Unexpected contents stop recovery and leave the journal available for inspection. The checks
compare bytes, so they cannot distinguish a replacement containing identical bytes. Keep other
writers out of the folder. Another process can still change a file between a check and removal.

Other readers can see files before commit. Use `OdinMigrationTool.TryRestoreBackup` to resolve an interrupted publication before
reading the set. Recovery covers process interruption. Physical power loss, mobile devices
and browser storage remain unverified. The public `DurableFile` methods still operate on
individual files or ordered moves.

## Failure model

The following table covers `DurableFile`. For `DurableFileSet`, follow the
[exchange outcomes](./durable-file-guarantees.md#interpret-the-outcome).

| Boundary                                | Observed or possible state                                                                                                                | Reader behavior                                                                                                           | Recovery                                                                                   |
| --------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------ |
| Before staging                          | Destination is unchanged                                                                                                                  | Old document                                                                                                              | Retry                                                                                      |
| During staging                          | A unique sibling stage exists; destination is unchanged                                                                                   | Old document                                                                                                              | Remove the stage on retry; best-effort cleanup                                             |
| After staging flush, before replace     | Stage is complete; destination is unchanged                                                                                               | Old document                                                                                                              | Retry publication or discard the stage                                                     |
| During replace                          | The platform either preserves the old name or leaves a named backup. On Windows, restoration can fail after the old name was moved aside. | Old or new document; on an unreported restoration failure the destination can be absent and only the named backup remains | Retry; inspect the backup path on Windows                                                  |
| After replace, before directory barrier | New document is visible; the directory entry may be lost on power failure                                                                 | New document                                                                                                              | Use `syncParentDirectory` where supported                                                  |
| During a multi-file group move          | A caught failure can leave some paths moved; a process crash has no automatic recovery                                                    | Mixed group after a crash                                                                                                 | Caught failures get best-effort `RestoreSidecarMoves`; a crash needs caller reconciliation |
| During a recovery group move            | A caught failure restores every file or lists those left at recovery names in `DisplacedPaths`; a crash has no automatic recovery         | Mixed group after a crash                                                                                                 | Open nothing while `DisplacedPaths` has entries; a crash needs caller reconciliation       |
| Browser quota or persistence failure    | Publication may fail after the stage is written                                                                                           | Old document or a reported failure                                                                                        | Report failure; do not claim durability                                                    |

A `DurableFile` operation that cannot establish the promised state returns `false` or an exception
object and keeps the previous destination where possible. A Windows replacement failure can name
a retained backup. A staging cleanup failure can leave a sibling stage without a path in the
returned error. Reconcile all paths after a failed group move.
