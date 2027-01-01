// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Buffers;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using DirectoryIdentity = System.ValueTuple<ulong, ulong, ulong>;

    internal sealed class DurableFileJournal : IDisposable
    {
        internal const string WorkspaceDirectoryName = ".wallstop-durable-journal";
        internal const string StagingDirectoryName = "stage";
        internal const string JournalDirectoryName = "active";
        internal const string RetiredDirectoryName = "retired";
        internal const string ManifestName = "manifest";
        internal const string CommitName = "committed";
        internal const int MaximumFiles = 64;

        private const string FormatDirectoryName = "format-v1";
        private const string ChecksumName = "checksum";
        private const string LockName = ".wallstop-durable-journal-lock";
        private const string ManifestVersion = "WallstopDurableFile 1";
        private const string Missing = "-";
        private const int ManifestFieldCount = 3;
        private const int MaximumNameLength = 96;
        private const int MaximumManifestBytes = 12 * 1024;
        private const int PayloadBufferSize = 64 * 1024;
        private const int MaximumPooledBytes = 4 * 1024 * 1024;

        /* A file worker exits when its queue drains and takes the buffers that ArrayPool.Shared keeps
           for that thread with it. This pool works across threads, and only the journal rents from it. */
        internal static readonly ArrayPool<byte> PayloadPool = ArrayPool<byte>.Create(
            MaximumPooledBytes,
            2
        );

        internal DirectoryIdentity Identity => _gate.identity;
        internal int PendingFileCount => _entries.Count;

        private readonly string _root;
        private readonly DurableFileSync _directory;
        private readonly FileStream _owner;
        private readonly RootGate _gate;
        private readonly string _workspace;
        private readonly string _staging;
        private readonly string _journal;
        private readonly string _retired;
        private readonly List<JournalEntry> _entries = new();
        private List<KeyValuePair<string, ArraySegment<byte>>> _files;
        private string _manifestDigest;
        private IncrementalHash _payloadHash;
        private bool _createOnly;
        private int _nextEntry;
        private Phase _phase = Phase.Idle;

        private DurableFileJournal(
            string root,
            DurableFileSync directory,
            FileStream owner,
            RootGate gate
        )
        {
            _root = root;
            _directory = directory;
            _owner = owner;
            _gate = gate;
            _workspace = Path.Combine(root, WorkspaceDirectoryName);
            _staging = Path.Combine(_workspace, StagingDirectoryName);
            _journal = Path.Combine(_workspace, JournalDirectoryName);
            _retired = Path.Combine(_workspace, RetiredDirectoryName);
        }

        internal static bool HasWorkspace(string root)
        {
            string workspace = Path.Combine(root, WorkspaceDirectoryName);
            return ExistsDirectory(workspace);
        }

        internal static DurableFileJournal Open(
            string root,
            DirectoryIdentity? expectedIdentity = null
        )
        {
            root = Path.GetFullPath(root);
            string lockPath = Path.Combine(root, LockName);
            RootGate gate = null;
            DurableFileSync directory = null;
            FileStream owner = null;
            DurableFileJournal journal = null;
            try
            {
                directory = DurableFileSync.OpenJournalDirectory(root, isRoot: true);
                DirectoryIdentity identity = directory.GetOwnershipKey();
                if (expectedIdentity.HasValue && !identity.Equals(expectedIdentity.Value))
                {
                    directory.Dispose();
                    return null;
                }
                gate = RootGate.Enter(identity);
                directory.Flush();
                owner = DurableFileOwnershipStream.Acquire(lockPath);
                journal = new DurableFileJournal(root, directory, owner, gate);
                journal.OpenWorkspace();
                journal.Recover();
                return journal;
            }
            catch
            {
                if (journal == null)
                {
                    Release(directory, owner, gate);
                }
                else
                {
                    journal.Dispose();
                }
                throw;
            }
        }

        internal static bool ValidName(string name)
        {
            if (
                string.IsNullOrWhiteSpace(name)
                || MaximumNameLength < name.Length
                || name[0] == '.'
                || name[name.Length - 1] == '.'
                || name.Contains("..", StringComparison.Ordinal)
            )
            {
                return false;
            }

            foreach (char character in name)
            {
                if (
                    character
                    is not (
                        >= 'A'
                        and <= 'Z'
                        or >= 'a'
                        and <= 'z'
                        or >= '0'
                        and <= '9'
                        or '.'
                        or '_'
                        or '-'
                    )
                )
                {
                    return false;
                }
            }

            return !PortableFileName.HasReservedDeviceStem(name);
        }

        private static void Release(DurableFileSync directory, FileStream owner, RootGate gate)
        {
            try
            {
                using (directory)
                {
                    owner?.Dispose();
                }
            }
            finally
            {
                gate?.Exit();
            }
        }

        private static void FlushDirectory(string path)
        {
            using DurableFileSync directory = DurableFileSync.OpenJournalDirectory(
                path,
                isRoot: false
            );
            directory.Flush();
        }

        private static string ContentPath(string directory, int index, bool restore)
        {
            return Path.Combine(
                directory,
                index.ToString(CultureInfo.InvariantCulture) + (restore ? ".before" : ".after")
            );
        }

        private static string DigestRecord(ReadOnlySpan<byte> payload)
        {
            Span<byte> digest = stackalloc byte[Sha256Digest.Size];
            Sha256Digest.Compute(payload, digest);
            return Convert.ToBase64String(digest);
        }

        /// <summary>Opens a regular file for journal recovery or verification.</summary>
        /// <remarks>Reject either a directory or a reparse point. Calling <c>HasFlagNoAlloc</c> with the combined mask would require both flags.</remarks>
        private static FileStream OpenJournalFile(string path)
        {
            if (
                (
                    File.GetAttributes(path)
                    & (FileAttributes.ReparsePoint | FileAttributes.Directory)
                ) != 0
            )
            {
                throw new IOException($"The transaction requires a regular file at '{path}'.");
            }
            return DurableFileOwnershipStream.OpenRegularSource(path, 1, false);
        }

        private static byte[] ReadRecord(string path, int maximumBytes = MaximumManifestBytes)
        {
            using FileStream stream = OpenJournalFile(path);
            long length = stream.Length;
            if (maximumBytes < length)
            {
                throw new InvalidDataException("Transaction file exceeds its byte limit.");
            }

            return ReadRecordContents(stream, (int)length);
        }

        private static byte[] ReadRecordContents(FileStream stream, int recordLength)
        {
            byte[] contents = new byte[recordLength];
            for (int offset = 0; offset < recordLength; )
            {
                int read = stream.Read(contents, offset, recordLength - offset);
                if (read == 0)
                {
                    throw new InvalidDataException("Transaction record was truncated.");
                }
                offset += read;
            }
            if (stream.ReadByte() != -1)
            {
                throw new InvalidDataException("Transaction record grew while it was read.");
            }
            return contents;
        }

        private static void WriteData(string path, ArraySegment<byte> contents)
        {
            using FileStream stream = DurableFile.OpenStagingStream(
                path,
                useAsync: false,
                bufferSize: 1
            );
            stream.Write(contents.Array, contents.Offset, contents.Count);
            DurableFileSync.FlushFileData(stream, requireMacFullSync: true);
        }

        private static bool ExistsDirectory(string path)
        {
            try
            {
                FileAttributes attributes = File.GetAttributes(path);
                if (
                    (attributes & FileAttributes.Directory) == 0
                    || (attributes & FileAttributes.ReparsePoint) != 0
                )
                {
                    throw new IOException(
                        "The transaction directory is occupied by an unexpected entry."
                    );
                }
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
        }

        private static void RemoveDirectory(string path)
        {
            if (ExistsDirectory(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }

        private static void VerifyDigest(string expected, string observed)
        {
            if (!string.Equals(expected, observed, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Transaction file contents do not match the record."
                );
            }
        }

        private static bool ValidDigest(string value)
        {
            if (string.Equals(value, Missing, StringComparison.Ordinal))
            {
                return true;
            }

            Span<byte> decoded = stackalloc byte[32];
            return value.Length == 44
                && Convert.TryFromBase64String(value, decoded, out int written)
                && written == decoded.Length;
        }

        public void Dispose()
        {
            if (_phase == Phase.Disposed)
            {
                return;
            }

            _phase = Phase.Disposed;
            try
            {
                _payloadHash?.Dispose();
            }
            finally
            {
                Release(_directory, _owner, _gate);
            }
        }

        internal (int Length, string Digest) ReadVersion(
            string name,
            int remainingBytes,
            bool readContents,
            out byte[] bytes
        )
        {
            FileStream stream;
            try
            {
                stream = OpenJournalFile(Path.Combine(_root, name));
            }
            catch (FileNotFoundException)
            {
                bytes = null;
                return (-1, Missing);
            }

            using (stream)
            {
                long length = stream.Length;
                if (remainingBytes < length)
                {
                    throw new InvalidDataException("Transaction file exceeds its byte limit.");
                }
                int size = (int)length;
                if (readContents)
                {
                    bytes = ReadRecordContents(stream, size);
                    return (size, DigestPayload(bytes));
                }
                bytes = null;
                return (size, DigestStream(stream, destination: null, expectedLength: size));
            }
        }

        internal (DurableFileSetOutcome Outcome, Exception Error) CompareExchange(
            Dictionary<string, (int Length, string Digest)> expected,
            Dictionary<string, ArraySegment<byte>> updates
        )
        {
            BeginWrite(new List<KeyValuePair<string, ArraySegment<byte>>>(updates), false);
            DurableFileSetOutcome outcome = DurableFileSetOutcome.RecoveryRequired;
            try
            {
                _phase = Phase.Failed;
                if (!Stage(expected))
                {
                    outcome = DurableFileSetOutcome.Conflict;
                    RemoveDirectory(_staging);
                    ResetBatch();
                    return (outcome, null);
                }

                while (Advance())
                {
                    if (_phase == Phase.Retire)
                    {
                        outcome = DurableFileSetOutcome.Committed;
                    }
                }
                return (outcome, null);
            }
            catch (Exception failure)
            {
                if (outcome != DurableFileSetOutcome.RecoveryRequired)
                {
                    return (outcome, failure);
                }
                return RecoverExchange(expected, failure);
            }
        }

        internal void BeginWrite(IReadOnlyDictionary<string, byte[]> files, bool createOnly = false)
        {
            List<KeyValuePair<string, ArraySegment<byte>>> entries = null;
            if (files != null)
            {
                entries = new List<KeyValuePair<string, ArraySegment<byte>>>(files.Count);
                foreach (KeyValuePair<string, byte[]> file in files)
                {
                    // A null array becomes a segment without an array, which removes the file.
                    entries.Add(new KeyValuePair<string, ArraySegment<byte>>(file.Key, file.Value));
                }
            }
            BeginWrite(entries, createOnly);
        }

        internal void RequirePendingCreation(int index, string name)
        {
            JournalEntry entry = _entries[index];
            if (
                !string.Equals(entry.Name, name, StringComparison.Ordinal)
                || !string.Equals(entry.Before, Missing, StringComparison.Ordinal)
                || string.Equals(entry.After, Missing, StringComparison.Ordinal)
            )
            {
                throw new InvalidDataException("Unexpected operation in the creation journal.");
            }
        }

        internal void Complete()
        {
            while (Advance())
            {
                // Advance performs one journal step per call and returns false when idle.
            }
        }

        internal bool Advance()
        {
            Phase current = _phase;
            if (current is Phase.Failed or Phase.Disposed)
            {
                throw new InvalidOperationException(
                    "Reopen this journal after an interrupted operation."
                );
            }

            _phase = Phase.Failed;
            switch (current)
            {
                case Phase.Idle:
                    _phase = Phase.Idle;
                    return false;
                case Phase.Stage:
                    Stage();
                    break;
                case Phase.WriteManifest:
                    WriteManifest();
                    _phase = Phase.Seal;
                    break;
                case Phase.Seal:
                    DurableFile.MoveExclusively(_staging, _journal, directory: true);
                    _phase = Phase.FlushJournal;
                    break;
                case Phase.FlushJournal:
                    FlushDirectory(_workspace);
                    _phase = Phase.Publish;
                    break;
                case Phase.Publish:
                    Apply(_entries[_nextEntry], _nextEntry, restore: false);
                    ++_nextEntry;
                    _phase = _nextEntry == _entries.Count ? Phase.FlushDestinations : Phase.Publish;
                    break;
                case Phase.FlushDestinations:
                    _directory.Flush();
                    _phase = Phase.Commit;
                    break;
                case Phase.Commit:
                    WriteCommit();
                    _phase = Phase.FlushCommit;
                    break;
                case Phase.FlushCommit:
                    FlushDirectory(_journal);
                    _phase = Phase.Retire;
                    break;
                case Phase.Restore:
                    Apply(_entries[_nextEntry], _nextEntry, restore: true);
                    ++_nextEntry;
                    _phase = _nextEntry == _entries.Count ? Phase.FlushRestoration : Phase.Restore;
                    break;
                case Phase.FlushRestoration:
                    VerifyDestinations(restore: true);
                    _directory.Flush();
                    _phase = Phase.Retire;
                    break;
                case Phase.Retire:
                    DurableFile.MoveExclusively(_journal, _retired, directory: true);
                    _phase = Phase.FlushRetirement;
                    break;
                case Phase.FlushRetirement:
                    FlushDirectory(_workspace);
                    _phase = Phase.Clean;
                    break;
                case Phase.Clean:
                    RemoveDirectory(_retired);
                    FlushDirectory(_workspace);
                    ResetBatch();
                    break;
                default:
                    throw new InvalidOperationException(
                        "Reopen this journal after an interrupted operation."
                    );
            }
            return _phase != Phase.Idle;
        }

        private void BeginWrite(
            List<KeyValuePair<string, ArraySegment<byte>>> files,
            bool createOnly
        )
        {
            if (_phase != Phase.Idle || files == null || files.Count is < 1 or > MaximumFiles)
            {
                throw new InvalidOperationException(
                    "Supply one idle journal and a bounded save set."
                );
            }

            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, ArraySegment<byte>> file in files)
            {
                if (createOnly && file.Value.Array == null)
                {
                    throw new ArgumentException("A new file needs contents.", nameof(files));
                }
                if (!ValidName(file.Key) || !names.Add(file.Key))
                {
                    throw new ArgumentException(
                        "Save files need distinct portable names.",
                        nameof(files)
                    );
                }
            }

            files.Sort((first, second) => StringComparer.Ordinal.Compare(first.Key, second.Key));
            _files = files;
            _createOnly = createOnly;
            _phase = Phase.Stage;
        }

        private (DurableFileSetOutcome Outcome, Exception Error) RecoverExchange(
            Dictionary<string, (int Length, string Digest)> expected,
            Exception failure
        )
        {
            DurableFileSetOutcome outcome = DurableFileSetOutcome.RecoveryRequired;
            try
            {
                // A failed copy may have left a partial digest. Reopen under the same owner.
                _payloadHash?.Dispose();
                _payloadHash = null;
                ResetBatch();
                OpenWorkspace();
                Recover();
                if (_phase == Phase.Retire)
                {
                    outcome = DurableFileSetOutcome.Committed;
                }
                Complete();
                if (outcome != DurableFileSetOutcome.Committed)
                {
                    foreach (KeyValuePair<string, (int Length, string Digest)> file in expected)
                    {
                        VerifyDigest(file.Value.Digest, ReadDigest(Path.Combine(_root, file.Key)));
                    }
                    outcome = DurableFileSetOutcome.RolledBack;
                }
                return (outcome, failure);
            }
            catch (Exception recoveryFailure)
            {
                _phase = Phase.Failed;
                return (outcome, new AggregateException(failure, recoveryFailure));
            }
        }

        private void ResetBatch()
        {
            _entries.Clear();
            _files = null;
            _manifestDigest = null;
            _nextEntry = 0;
            _phase = Phase.Idle;
        }

        private string CopyData(
            string from,
            string to,
            bool allowMissing,
            int? expectedLength = null
        )
        {
            FileStream source;
            try
            {
                source = OpenJournalFile(from);
            }
            catch (FileNotFoundException) when (allowMissing)
            {
                return Missing;
            }

            using (source)
            {
                if (expectedLength.HasValue && source.Length != expectedLength.Value)
                {
                    return null;
                }
                using FileStream destination = DurableFile.OpenStagingStream(
                    to,
                    useAsync: false,
                    bufferSize: 1
                );
                string digest = DigestStream(source, destination, expectedLength);
                DurableFileSync.FlushFileData(destination, requireMacFullSync: true);
                return digest;
            }
        }

        private string ReadDigest(string path)
        {
            try
            {
                using FileStream source = OpenJournalFile(path);
                return DigestStream(source, destination: null);
            }
            catch (FileNotFoundException)
            {
                return Missing;
            }
        }

        private string DigestStream(
            FileStream source,
            FileStream destination,
            int? expectedLength = null
        )
        {
            _payloadHash ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = PayloadPool.Rent(PayloadBufferSize);
            try
            {
                int remaining = expectedLength ?? 0;
                while (!expectedLength.HasValue || 0 < remaining)
                {
                    int count = expectedLength.HasValue
                        ? Math.Min(remaining, PayloadBufferSize)
                        : PayloadBufferSize;
                    int read = source.Read(buffer, 0, count);
                    if (read == 0)
                    {
                        if (0 < remaining)
                        {
                            throw new InvalidDataException("Transaction record was truncated.");
                        }
                        break;
                    }
                    destination?.Write(buffer, 0, read);
                    _payloadHash.AppendData(buffer, 0, read);
                    if (expectedLength.HasValue)
                    {
                        remaining -= read;
                    }
                }
                if (expectedLength.HasValue && source.ReadByte() != -1)
                {
                    throw new InvalidDataException("Transaction record grew while it was read.");
                }
            }
            finally
            {
                PayloadPool.Return(buffer);
            }
            return FinishPayloadDigest();
        }

        private string DigestPayload(ArraySegment<byte> payload)
        {
            _payloadHash ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            _payloadHash.AppendData(payload.Array, payload.Offset, payload.Count);
            return FinishPayloadDigest();
        }

        private string FinishPayloadDigest()
        {
            Span<byte> digest = stackalloc byte[Sha256Digest.Size];
            if (
                !_payloadHash.TryGetHashAndReset(digest, out int written)
                || written != digest.Length
            )
            {
                throw new IOException("The save payload digest could not be computed.");
            }
            return Convert.ToBase64String(digest);
        }

        private void OpenWorkspace()
        {
            if (!ExistsDirectory(_workspace))
            {
                Directory.CreateDirectory(_workspace);
            }

            string format = Path.Combine(_workspace, FormatDirectoryName);
            bool formatted = ExistsDirectory(format);
            bool transactionFound = false;
            foreach (string path in Directory.EnumerateFileSystemEntries(_workspace))
            {
                if (string.Equals(path, format, StringComparison.Ordinal))
                {
                    continue;
                }
                if (
                    !formatted
                    || transactionFound
                    || (
                        !string.Equals(path, _staging, StringComparison.Ordinal)
                        && !string.Equals(path, _journal, StringComparison.Ordinal)
                        && !string.Equals(path, _retired, StringComparison.Ordinal)
                    )
                )
                {
                    throw new InvalidDataException(
                        "The transaction workspace has unexpected entries."
                    );
                }
                transactionFound = true;
            }
            if (formatted)
            {
                return;
            }

            Directory.CreateDirectory(format);
            FlushDirectory(_workspace);
            _directory.Flush();
        }

        private void Recover()
        {
            RemoveDirectory(_staging);
            RemoveDirectory(_retired);
            FlushDirectory(_workspace);
            if (!ExistsDirectory(_journal))
            {
                return;
            }

            ReadManifest();
            string markerPath = Path.Combine(_journal, CommitName);
            byte[] marker;
            try
            {
                marker = ReadRecord(markerPath);
            }
            catch (FileNotFoundException)
            {
                marker = null;
            }

            if (marker != null)
            {
                VerifyDigest(_manifestDigest, Encoding.ASCII.GetString(marker));
                VerifyDestinations(restore: false);
                _phase = Phase.Retire;
                return;
            }

            for (int index = 0; index < _entries.Count; ++index)
            {
                JournalEntry entry = _entries[index];
                string original = ContentPath(_journal, index, restore: true);
                string digest = ReadDigest(original);
                VerifyDigest(entry.Before, digest);
                CheckDestination(entry, restore: true);
            }
            _phase = Phase.Restore;
        }

        private bool Stage(Dictionary<string, (int Length, string Digest)> expected = null)
        {
            Directory.CreateDirectory(_staging);
            for (int index = 0; index < _files.Count; ++index)
            {
                KeyValuePair<string, ArraySegment<byte>> file = _files[index];
                string name = file.Key;
                string destination = Path.Combine(_root, name);
                string before = Missing;
                if (_createOnly)
                {
                    if (File.Exists(destination) || Directory.Exists(destination))
                    {
                        throw new IOException($"A file already exists at '{destination}'.");
                    }
                }
                else
                {
                    string original = ContentPath(_staging, index, restore: true);
                    (int Length, string Digest) previous = default;
                    if (expected != null && !expected.TryGetValue(name, out previous))
                    {
                        return false;
                    }
                    before = CopyData(
                        destination,
                        original,
                        allowMissing: true,
                        expectedLength: expected == null ? null : previous.Length
                    );
                    if (
                        expected != null
                        && !string.Equals(before, previous.Digest, StringComparison.Ordinal)
                    )
                    {
                        return false;
                    }
                }
                ArraySegment<byte> bytes = file.Value;
                string after = bytes.Array == null ? Missing : DigestPayload(bytes);
                bool unchanged =
                    expected != null && string.Equals(before, after, StringComparison.Ordinal);
                if (bytes.Array != null && !unchanged)
                {
                    WriteData(ContentPath(_staging, index, restore: false), bytes);
                }

                _entries.Add(new JournalEntry(name, destination, before, after, unchanged));
            }
            _phase = Phase.WriteManifest;
            return true;
        }

        private void WriteManifest()
        {
            int length = ManifestVersion.Length + 1;
            foreach (JournalEntry entry in _entries)
            {
                length +=
                    entry.Name.Length
                    + entry.Before.Length
                    + entry.After.Length
                    + ManifestFieldCount;
            }

            if (MaximumManifestBytes < length)
            {
                throw new InvalidDataException("Transaction record exceeds its format limit.");
            }

            byte[] encodedManifest = new byte[length];
            int offset = 0;
            AppendField(ManifestVersion, '\n');
            foreach (JournalEntry entry in _entries)
            {
                AppendField(entry.Name, '\t');
                AppendField(entry.Before, '\t');
                AppendField(entry.After, '\n');
            }

            _manifestDigest = DigestRecord(encodedManifest);
            WriteData(Path.Combine(_staging, ManifestName), encodedManifest);
            WriteData(
                Path.Combine(_staging, ChecksumName),
                Encoding.ASCII.GetBytes(_manifestDigest)
            );
            FlushDirectory(_staging);
            FlushDirectory(_workspace);

            void AppendField(string value, char separator)
            {
                offset += Encoding.ASCII.GetBytes(value, 0, value.Length, encodedManifest, offset);
                encodedManifest[offset++] = (byte)separator;
            }
        }

        private void ReadManifest()
        {
            byte[] payload = ReadRecord(Path.Combine(_journal, ManifestName));
            _manifestDigest = DigestRecord(payload);
            VerifyDigest(
                _manifestDigest,
                Encoding.ASCII.GetString(ReadRecord(Path.Combine(_journal, ChecksumName)))
            );
            string[] lines = Encoding.ASCII.GetString(payload).Split('\n');
            if (
                lines.Length is < 3 or > MaximumFiles + 2
                || !string.Equals(lines[0], ManifestVersion, StringComparison.Ordinal)
                || lines[lines.Length - 1].Length != 0
            )
            {
                throw new InvalidDataException("Unsupported transaction manifest format.");
            }

            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            int lastLine = lines.Length - 1;
            for (int line = 1; line < lastLine; ++line)
            {
                string[] fields = lines[line].Split('\t');
                if (
                    fields.Length != ManifestFieldCount
                    || !ValidName(fields[0])
                    || !names.Add(fields[0])
                    || !ValidDigest(fields[1])
                    || !ValidDigest(fields[2])
                )
                {
                    throw new InvalidDataException("Invalid transaction manifest entry.");
                }

                string destination = Path.Combine(_root, fields[0]);
                _entries.Add(new JournalEntry(fields[0], destination, fields[1], fields[2]));
            }
        }

        private string CheckDestination(JournalEntry entry, bool restore)
        {
            string current = ReadDigest(entry.Destination);
            if (string.Equals(current, entry.Before, StringComparison.Ordinal))
            {
                return current;
            }

            // An interrupted Windows replacement can temporarily leave the name vacant.
            if (
                restore
                && (
                    string.Equals(current, entry.After, StringComparison.Ordinal)
                    || string.Equals(current, Missing, StringComparison.Ordinal)
                )
            )
            {
                return current;
            }
            throw new IOException($"The transaction destination changed at '{entry.Destination}'.");
        }

        private void Apply(JournalEntry entry, int index, bool restore)
        {
            if (!restore && entry.unchanged)
            {
                // Keep the original in the journal and recheck the live file under the same owner.
                CheckDestination(entry, restore: false);
                return;
            }
            string destination = entry.Destination;
            string expected = restore ? entry.Before : entry.After;
            if (string.Equals(expected, Missing, StringComparison.Ordinal))
            {
                string observed = CheckDestination(entry, restore);
                if (!string.Equals(observed, Missing, StringComparison.Ordinal))
                {
                    File.Delete(destination);
                }
                return;
            }

            string source = ContentPath(_journal, index, restore);
            if (restore)
            {
                if (
                    string.Equals(
                        expected,
                        CheckDestination(entry, restore),
                        StringComparison.Ordinal
                    )
                )
                {
                    return;
                }
                string scratch = Path.Combine(_journal, "publish");
                File.Delete(scratch);
                string copied = CopyData(source, scratch, allowMissing: false);
                VerifyDigest(expected, copied);
                source = scratch;
            }
            else
            {
                string digest = ReadDigest(source);
                VerifyDigest(expected, digest);
            }

            // Check after staging the bytes. An exclusive rename checks new names at publication.
            bool creating =
                !restore && string.Equals(entry.Before, Missing, StringComparison.Ordinal);
            string current = creating ? Missing : CheckDestination(entry, restore);
            bool absent = string.Equals(current, Missing, StringComparison.Ordinal);
            if (absent)
            {
                DurableFile.MoveStage(source, destination);
            }
            else
            {
                DurableFile.Swap(source, destination);
            }
        }

        private void WriteCommit()
        {
            VerifyDestinations(restore: false);
            string temporary = Path.Combine(_journal, "commit-stage");
            WriteData(temporary, Encoding.ASCII.GetBytes(_manifestDigest));
            DurableFile.MoveStage(temporary, Path.Combine(_journal, CommitName));
        }

        private void VerifyDestinations(bool restore)
        {
            foreach (JournalEntry entry in _entries)
            {
                VerifyDigest(restore ? entry.Before : entry.After, ReadDigest(entry.Destination));
            }
        }

        private enum Phase
        {
            [Obsolete("Choose an explicit journal phase.")]
            None = 0,
            Idle = 1,
            Stage = 2,
            WriteManifest = 3,
            Seal = 4,
            FlushJournal = 5,
            Publish = 6,
            FlushDestinations = 7,
            Commit = 8,
            FlushCommit = 9,
            Restore = 10,
            FlushRestoration = 11,
            Retire = 12,
            FlushRetirement = 13,
            Clean = 14,
            Failed = 15,
            Disposed = 16,
        }

        private readonly struct JournalEntry
        {
            internal readonly string Name;
            internal readonly string Destination;
            internal readonly string Before;
            internal readonly string After;
            internal readonly bool unchanged;

            internal JournalEntry(
                string name,
                string destination,
                string before,
                string after,
                bool unchanged = false
            )
            {
                Name = name;
                Destination = destination;
                Before = before;
                After = after;
                this.unchanged = unchanged;
            }
        }

        private sealed class RootGate
        {
            private static readonly Dictionary<DirectoryIdentity, RootGate> Gates = new();

            internal readonly DirectoryIdentity identity;
            private readonly SemaphoreSlim _semaphore = new(1, 1);
            private int _ownerThread;
            private int _users;

            private RootGate(DirectoryIdentity key)
            {
                identity = key;
            }

            internal static RootGate Enter(DirectoryIdentity key)
            {
                RootGate gate;
                lock (Gates)
                {
                    if (!Gates.TryGetValue(key, out gate))
                    {
                        gate = new RootGate(key);
                        Gates.Add(key, gate);
                    }
                    if (Volatile.Read(ref gate._ownerThread) == Environment.CurrentManagedThreadId)
                    {
                        throw new IOException(
                            "This thread already owns the transaction directory."
                        );
                    }
                    ++gate._users;
                }

                try
                {
                    gate._semaphore.Wait();
                    Volatile.Write(ref gate._ownerThread, Environment.CurrentManagedThreadId);
                    return gate;
                }
                catch
                {
                    gate.RemoveUser();
                    throw;
                }
            }

            internal void Exit()
            {
                try
                {
                    Volatile.Write(ref _ownerThread, 0);
                    _semaphore.Release();
                }
                finally
                {
                    RemoveUser();
                }
            }

            private void RemoveUser()
            {
                lock (Gates)
                {
                    if (--_users == 0)
                    {
                        Gates.Remove(identity);
                        _semaphore.Dispose();
                    }
                }
            }
        }
    }
}
