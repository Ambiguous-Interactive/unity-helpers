# Durable File Guarantees

This page defines what `DurableFile` promises and what it does not promise.

## Contents

- [Scope](./durable-file-guarantees.md#scope)
- [Definitions](./durable-file-guarantees.md#definitions)
- [Current guarantees](./durable-file-guarantees.md#current-guarantees)
- [Platform matrix](./durable-file-guarantees.md#platform-matrix)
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
the named backup, so a failure is not an old-or-new atomic outcome. For several files, the current
API provides ordered moves, not atomicity.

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

`Supported` means the behavior is verified on that platform and file system. `Best effort` means the
API reports failure rather than claiming the guarantee, but the path is not verified on every
runtime and file system. `Unqualified` means the path is untested.

| Platform                                    | Single-file replace                                                                              | File-data barrier                                       | Directory barrier                                        | Cross-process lock              | Multi-file transaction |
| ------------------------------------------- | ------------------------------------------------------------------------------------------------ | ------------------------------------------------------- | -------------------------------------------------------- | ------------------------------- | ---------------------- |
| Windows Editor/Standalone (local NTFS/ReFS) | Supported, with backup and immediate contention reporting                                        | Supported                                               | Supported with `syncParentDirectory: true` on local NTFS | Supported on local file systems | Not provided           |
| Linux Editor/Standalone (ext4/XFS/Btrfs)    | Supported; `File.Replace` for existing files, `renameat2(RENAME_NOREPLACE)` for exclusive create | Supported                                               | Supported with `syncParentDirectory: true`               | Supported on local file systems | Not provided           |
| macOS Editor/Standalone (APFS/HFS+)         | Supported; `File.Replace` for existing files, `renamex_np(RENAME_EXCL)` for exclusive create     | Supported with a hardware flush where the volume allows | Unqualified; `syncParentDirectory` is unavailable        | Supported on local file systems | Not provided           |
| Android (ext4/F2FS)                         | Best effort; Unix rename semantics                                                               | Best effort                                             | Unqualified                                              | Unqualified                     | Not provided           |
| iOS (APFS)                                  | Best effort; Unix rename semantics                                                               | Best effort                                             | Unqualified                                              | Unqualified                     | Not provided           |
| WebGL (browser file-system shim)            | Best effort; replacement may be unsupported                                                      | Best effort                                             | Unqualified                                              | Not applicable                  | Not provided           |

The matrix intentionally separates file-data and directory-entry durability. A successful
`Flush(true)` does not prove that the directory entry survived a power loss. Only a platform and
file system that honor both barriers can make that claim.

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

The supported failure model is fail-closed: an operation that cannot establish the promised state
returns `false` or an exception object and keeps the previous destination where possible. A Windows
replacement failure can name a retained backup; a staging cleanup failure can leave a sibling stage
without a path in the returned error. A caller must treat a failed multi-file operation as a
reconciliation problem, not as an automatic rollback.
