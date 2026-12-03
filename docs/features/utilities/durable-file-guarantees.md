# Durable File Guarantees

This page defines what `DurableFile` promises today, what it does not promise, and the design
options for a stronger multi-file transaction API. It is the design record for
[#1354](https://github.com/Ambiguous-Interactive/unity-helpers/issues/1354).

## Contents

- [Scope](./durable-file-guarantees.md#scope)
- [Definitions](./durable-file-guarantees.md#definitions)
- [Current guarantees](./durable-file-guarantees.md#current-guarantees)
- [Platform matrix](./durable-file-guarantees.md#platform-matrix)
- [Failure model](./durable-file-guarantees.md#failure-model)
- [Design options](./durable-file-guarantees.md#design-options)
- [Recommendation](./durable-file-guarantees.md#recommendation)
- [Prototype plan](./durable-file-guarantees.md#prototype-plan)
- [Prototype evidence](./durable-file-guarantees.md#prototype-evidence)
- [Remaining acceptance](./durable-file-guarantees.md#remaining-acceptance)

## Scope

`DurableFile` stages a complete file in the destination directory, forces the staged bytes toward
storage, and publishes the staged file with a replacement primitive. It also owns a per-path
cooperating-writer lock. It does not own the destination format, the caller's schema, or writers
that bypass its API.

The design question is whether an opt-in API can give package-owned data stronger guarantees for
one file and for a group of files while keeping existing saves and readers compatible.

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

The existing API (`TryWriteAllText`, `TryWriteAllBytes`, `TryCopy`, `TryReadAllBytes`,
`TryAppendAllText`, `TryDelete`, `TryCompareExchangeBytes`, `TryMoveWithSidecars`) provides:

- Whole-file writes and copies stage unique sibling files and publish complete contents.
- A supported replacement preserves the previous destination until the new file is ready.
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
  destination is created with an exclusive move.

It does not provide:

- Atomicity across several paths. `TryMoveWithSidecars` moves the database first and each present
  sidecar afterward; a crash between moves can leave a mixed group.
- A durable directory entry by default. A power loss can lose the rename even when the file data
  reached storage.
- Isolation from non-cooperating writers, network file systems, tools that replace the lock file, or
  writers that resolve the same path differently.
- Atomic append. An interrupted append can leave a partial final record.
- A browser storage contract. WebGL uses the browser's file-system shim, whose replacement and
  quota behavior is outside the desktop matrix.

## Platform matrix

`Supported` means the repository exercises the behavior in its platform controls. `Best effort`
means the API reports failure rather than claiming the guarantee, but the repository has not
qualified every runtime and file system. `Unqualified` means the path is untested here.

| Platform                                    | Single-file replace                                                                              | File-data barrier                                       | Directory barrier                                        | Cross-process lock              | Multi-file transaction |
| ------------------------------------------- | ------------------------------------------------------------------------------------------------ | ------------------------------------------------------- | -------------------------------------------------------- | ------------------------------- | ---------------------- |
| Windows Editor/Standalone (local NTFS/ReFS) | Supported, with backup and sharing retries                                                       | Supported                                               | Supported with `syncParentDirectory: true` on local NTFS | Supported on local file systems | Not provided           |
| Linux Editor/Standalone (ext4/XFS/Btrfs)    | Supported; `File.Replace` for existing files, `renameat2(RENAME_NOREPLACE)` for exclusive create | Supported                                               | Supported with `syncParentDirectory: true`               | Supported on local file systems | Not provided           |
| macOS Editor/Standalone (APFS/HFS+)         | Supported; `File.Replace` for existing files, `renamex_np(RENAME_EXCL)` for exclusive create     | Supported with a hardware flush where the volume allows | Unqualified; `syncParentDirectory` is unavailable        | Supported on local file systems | Not provided           |
| Android (ext4/F2FS)                         | Best effort; Unix rename semantics                                                               | Best effort                                             | Unqualified                                              | Unqualified                     | Not provided           |
| iOS (APFS)                                  | Best effort; Unix rename semantics                                                               | Best effort                                             | Unqualified                                              | Unqualified                     | Not provided           |
| WebGL (browser file-system shim)            | Best effort; replacement may be unsupported                                                      | Best effort                                             | Unqualified                                              | Not applicable                  | Not provided           |

The matrix intentionally separates file-data and directory-entry durability. A successful
`Flush(true)` does not prove that the directory entry survived a power loss. Only a platform and
file system that honor both barriers can make that claim.

## Failure model

| Boundary                                | Observed or possible state                                                                                                                | Reader behavior                                                                                                           | Recovery                                                                                   |
| --------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------ |
| Before staging                          | Destination is unchanged                                                                                                                  | Old document                                                                                                              | Retry                                                                                      |
| During staging                          | A unique sibling stage exists; destination is unchanged                                                                                   | Old document                                                                                                              | Remove the stage on retry; best-effort cleanup                                             |
| After staging flush, before replace     | Stage is complete; destination is unchanged                                                                                               | Old document                                                                                                              | Retry publication or discard the stage                                                     |
| During replace                          | The platform either preserves the old name or leaves a named backup. On Windows, restoration can fail after the old name was moved aside. | Old or new document; on an unreported restoration failure the destination can be absent and only the named backup remains | Retry; inspect the backup path on Windows                                                  |
| After replace, before directory barrier | New document is visible; the directory entry may be lost on power failure                                                                 | New document                                                                                                              | Use `syncParentDirectory` where supported                                                  |
| During a multi-file group move          | A caught failure can leave some paths moved; a process crash has no automatic recovery                                                    | Mixed group after a crash                                                                                                 | Caught failures get best-effort `RestoreSidecarMoves`; a crash needs caller reconciliation |
| Browser quota or persistence failure    | Publication may fail after the stage is written                                                                                           | Old document or a reported failure                                                                                        | Report failure; do not claim durability                                                    |

The supported failure model is fail-closed: an operation that cannot establish the promised state
returns `false` or an exception object and keeps the previous destination where possible. A Windows
replacement failure can name a retained backup; a staging cleanup failure can leave a sibling stage
without a path in the returned error. A caller must treat a failed multi-file operation as a
reconciliation problem, not as an automatic rollback.

## Design options

### 1. Current native primitives

Keep the single-file stage, flush and replace path. Add only documentation and narrower helpers.

**Strengths:** no format change, lowest latency and space, proven by the existing controls.

**Limits:** no group atomicity; recovery after a crash between group moves is the caller's job.

### 2. Rollback journal with before-images

A journal that records only paths and operations cannot restore an overwritten file. The
transaction must preserve a before-image for every destination before it changes that destination.

For each path, record whether the destination exists. If it exists, **copy** it to a unique,
durably flushed undo file in the same directory and record that undo path; leave the destination
untouched until the journal is durable. Do not move the destination before the journal is durable:
a crash between the move and the journal write would leave no recoverable record. A hard link may
substitute for the copy only when the file system supports it and the source is not modified in
place. If the destination does not exist, record the absence so recovery can delete a partially
published file. Write the versioned journal, including the intended operations, the undo paths, the
existence flags and a digest of the group, then flush the journal and its directory entry. Only
after that barrier may the transaction change a destination.

Apply the replacements, flush each new destination's file data and its parent directory entry, then
flush the commit record. Retain the undo files until the commit record is durable. If a platform
cannot flush the directory entry, the transaction reports a weaker durability outcome rather than
claiming the stronger guarantee. Recovery reads the journal. With no commit record, it restores each
undo file over its destination, deletes a destination that was recorded absent, verifies the digest,
and removes the journal. With a commit record, it verifies the new files and removes the undo data.
If committed data is unexpected, it preserves the evidence and reports a failure. Recovery is
idempotent, so a crash during recovery can rerun the same steps. An orphan undo file is identified by
its transaction id and cleaned on a later open.

**Strengths:** works with existing file formats; bounded extra writes; restores the previous group
after a crash; portable to desktop file systems; recovery can be idempotent and retried.

**Limits:** staging space is the sum of the before-images, new payloads, and journal overhead.
Recovery can also hold one temporary copy of the file it is restoring. Direct filesystem readers
can observe intermediate files. Participating readers use the transaction API to read the full set.

### 3. Immutable generations with a commit record

Write each new file under a generation-qualified name, flush them, then atomically replace one small
commit record. Readers resolve the current generation from the commit record. The previous
generation remains readable until the new one is committed.

**Strengths:** readers see a complete old or new generation; recovery is a matter of reading the
commit record; no in-place rollback of data files.

**Limits:** roughly doubles space for the live set; requires readers to resolve a manifest; cleanup
of old generations must tolerate crashes; the commit record still needs a directory barrier for
durability.

### 4. SQLite

Use SQLite's rollback journal or WAL for callers that can adopt a managed database format.

**Strengths:** mature ACID implementation, concurrent readers, proven crash recovery, single-file
storage.

**Limits:** a native dependency with IL2CPP and WebGL complications; a format migration for existing
saves; larger binary and memory cost; unsuitable for callers that must keep their existing files.

## Recommendation

Proceed with **option 2 (rollback journal with before-images)** for an opt-in multi-file
transaction API, starting on Windows, Linux and macOS. Keep every existing single-file API and on-disk format unchanged. Use the
journal only when a caller explicitly opens a transaction.

Use option 3 later if measured read-mostly workloads show that generation files are cheaper or
simpler to recover than a journal. Keep option 4 consumer-owned: support SQLite users through
`TryMoveWithSidecars` and a documented reconciliation step, but do not add a SQLite dependency to
the package.

For WebGL, expose only the existing single-file API and report quota or persistence failures. Do not
claim multi-file atomicity in the browser.

## Prototype plan

1. Implement the transaction engine as real internal production code. The test assembly reaches it
   through the existing `InternalsVisibleTo` declaration. The prototype has no public API, and no
   member exists solely for tests; production code owns the behavior.
2. Record a versioned journal with a stable schema name, a digest of the intended operations, each
   destination, each stage path, each before-image path, each destination's prior existence, and a
   commit marker. Flush the journal and its directory entry before changing any destination.
3. Kill the process at each boundary: after the before-images are flushed, after journal write,
   after the first file replace, after all replaces but before destination durability, after
   destination durability but before the commit marker, after the commit marker, and during journal
   deletion.
4. On the next open, recover idempotently: restore each uncommitted destination from its before-image
   (or delete it when it was absent), verify the digest, then remove the journal and undo files.
   Repeat recovery after a crash during recovery.
5. Add upgrade and rollback fixtures for the journal format. An unknown version must be refused
   without touching destination files.
6. Measure latency, write count, space and recovery time on representative saves, including a
   many-small-files case and a one-large-file case.

## Prototype evidence

The internal prototype gives one cooperating reader or writer at a time ownership of one
existing local directory. A transaction can replace, create, or delete up to 64 direct child
files with distinct portable names. It reserves a versioned journal workspace beside those
files. Callers keep their existing save formats. The prototype restores bytes and file presence.
ACLs, ownership, timestamps, and other filesystem metadata need separate qualification.

The journal stays active through destination synchronization and commit. Recovery verifies all
before-images before rolling back an uncommitted transaction. A committed record keeps the
complete new contents after verifying their digests. If the record or data is invalid, recovery
preserves the evidence and reports a failure. The prototype synchronizes the workspace after it
moves the active journal to the retired name. Only then can it delete undo data. An interruption
during cleanup leaves a retired journal that can be removed on the next open.

The host fixture checks abrupt process termination across staging, publication, commit, and
cleanup. It also interrupts recovery, checks isolation between participating threads and processes,
and uses a Linux kernel file-size limit to refuse a real journal write. Digest and version controls
refuse invalid records before modifying save files. These results cover process termination.
Power-loss testing remains open. Direct filesystem readers can observe intermediate states, and
every writer in the directory needs to cooperate.

The prototype requires a directory barrier from `DurableFileSync`. It is exercised on Linux and
the Windows path requires a local fixed NTFS drive. The prototype refuses to open on macOS because
its directory barrier is unavailable in this implementation. Android, iOS, and WebGL are outside
the prototype boundary. Existing single-file APIs still use their current platform behavior.

### Storage measurements

Release .NET 9 on a Linux overlay filesystem, with seven recorded samples following one warmup.
The baseline measured independent writes through the existing `TryWriteAllBytes` API.
The journal sample replaced all files. Recovery measured reopening and restoring the full prior
set after interruption before the commit marker.

| Save set          | Direct median | Journal median | Recovery median | Staged bytes |
| ----------------- | ------------: | -------------: | --------------: | -----------: |
| 48 files of 4 KiB |      88.43 ms |      229.01 ms |        99.05 ms |      398,216 |
| One file of 8 MiB |       8.81 ms |       52.53 ms |        31.58 ms |   16,777,384 |

Managed allocation medians compare the original prototype with the current build on the same
host and save sets. The current build reuses a payload hash, hashes while copying, and reuses pooled
buffers. Record digests use the package's span-based SHA-256 helper. File-system timings varied
between runs.

| Save set          | Publication before | Publication current | Recovery before | Recovery current |
| ----------------- | -----------------: | ------------------: | --------------: | ---------------: |
| 48 files of 4 KiB |          331,712 B |           261,968 B |       373,064 B |        278,272 B |
| One file of 8 MiB |           32,640 B |            31,144 B |        27,520 B |         16,864 B |

For a successful replacement of `N` files in these samples, the prototype writes `N` new files,
`N` before-images, the manifest, its checksum, and the commit marker. It moves staged payloads
into place without copying them again. Rollback writes a copy for each changed file that had a
before-image. These counts describe logical file writes. Filesystem write amplification and
power-loss recovery time have separate evidence requirements. Direct writes were faster for both
save sets, with a larger relative cost for the single-file journal workload.

Reproduce the focused Linux crash and lock suite with
`npm run test:durable-file -- --filter FullyQualifiedName~DurableFileJournalTests`.
On Linux, set `TMPDIR` to an existing writable directory on the filesystem you want to measure.
The fixture creates its test directories under `Path.GetTempPath()`.

```bash
TMPDIR=/path/to/existing/temp npm run test:durable-file -- \
  --filter Name~MeasurePublicationAndRecovery --logger "console;verbosity=detailed"
```

## Remaining acceptance

- [x] Publish the guarantee matrix, failure model and recommendation (this page).
- [x] Build the internal journal prototype and its kill-process controls.
- [x] State the unsupported macOS, Android, iOS and WebGL boundary for this prototype.
- [x] Measure transaction cost and recovery time on representative save sets.
- [ ] Review the public API shape before promoting the journal.
