// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || !UNITY_5_3_OR_NEWER
#define DURABLE_FILE_WINDOWS_BACKUP_CLEANUP
#endif

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Buffers;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.CompilerServices;
    using System.Runtime.ExceptionServices;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using WallstopStudios.UnityHelpers.Core.Threading;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Stages complete writes for player-owned data such as saves, settings and ledgers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="File.WriteAllText(string, string)"/> truncates the destination before writing a
    /// single byte, so an interrupted write replaces a valid document with a partial one. A
    /// whole-file write here stages the new contents in a sibling file, forces them out of the page cache, and
    /// only then swaps the staged file over the destination.
    /// </para>
    /// <para>
    /// Each replacement publishes complete contents. Directory updates can still be lost on power
    /// failure. Unsupported replacement reports failure and preserves the existing destination.
    /// On Windows, a replacement uses a temporary backup of the previous file. If Windows
    /// moves the previous file aside and then refuses publication, this helper tries to restore it.
    /// If restoration fails, the returned error identifies the backup path.
    /// If cleanup is blocked after a successful replacement, the write still succeeds.
    /// A later whole-file write or copy through the regular swap retries tracked backups for that path.
    /// Each publication attempts replacement once. A sharing violation or a refusal to remove
    /// the previous file returns the original error without sleeping or replaying the write.
    /// Cooperating writes, appends, and deletes serialize per destination in this process.
    /// On supported local Windows, macOS, and Linux filesystems, processes using the same ownership
    /// protocol refuse concurrent ownership. A stopped process releases its lock even if the
    /// sibling lock file remains. IL2CPP players need access to <c>/proc/self/fd</c> on Linux
    /// and <c>/dev/fd</c> on macOS to lock and flush the same files as the managed streams.
    /// </para>
    /// <para>
    /// <see cref="TryAppendAllText"/> leaves previous bytes in place. An interrupted append can
    /// leave an incomplete final record.
    /// </para>
    /// <para>
    /// Calls are safe from any thread. This type has no <c>UnityEngine</c> dependency.
    /// The synchronous Try methods can block the caller. Prefer the worker read methods from
    /// a frame callback. They report <see cref="PlatformNotSupportedException"/> on Web players
    /// and SINGLE_THREADED builds. Each idle path starts a thread, so read hundreds of files
    /// inside one <see cref="FileOperationQueue"/> operation.
    /// </para>
    /// </remarks>
    public static class DurableFile
    {
        /// <summary>
        /// Suffix used by sibling staging files.
        /// </summary>
        /// <remarks>
        /// Public so consumers can recognize and ignore a leftover staged file, which is what an
        /// interrupted write leaves behind.
        /// </remarks>
        public const string TemporarySuffix = ".tmp";

        internal const string PreservedStagingPathDataKey = nameof(PreservedStagingPathDataKey);
        internal const string OwnershipSuffix = ".lock";

        private const int UnixOperationNotPermitted = 1;
        private const int UnixNameAlreadyExists = 17;
        private const int UnixInvalidArgument = 22;
        private const int LinuxCurrentDirectory = -100;
        private const int LinuxOperationUnavailable = 38;
        private const int LinuxOperationUnsupported = 95;
        private const int MacOperationUnsupported = 45;
        private const int MacOperationUnavailable = 78;
        private const int MacOperationNotSupportedOnSocket = 102;
        private const uint LinuxRenameNoReplace = 1;
        private const uint MacRenameExclusive = 4;
        private const int DefaultBufferSize = 4096;

        // FileMode.Append does not provide atomic append; bounded per-path gates prevent writer overlap.
        private const int GateCount = 32;
        private const int UnableToMoveReplacementAfterBackupHResult = unchecked((int)0x80070499);

        private delegate bool ReadFile<T>(string path, out T value, out Exception error);

        private static readonly SemaphoreSlim[] Gates = CreateGates();
        private static readonly Action<string, string> ExclusiveMove = (source, destination) =>
            MoveExclusively(source, destination, directory: false);

        private static readonly char[] InvalidSidecarCharacters = Path.GetInvalidFileNameChars();

        private static readonly UTF8Encoding Utf8NoByteOrderMark = new(
            encoderShouldEmitUTF8Identifier: false
        );

        /// <summary>
        /// Replaces a file's entire contents, staging and flushing before the swap.
        /// </summary>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">Text to write. Null is treated as empty.</param>
        /// <param name="error">The failure when this returns false; null otherwise.</param>
        /// <returns>True when the destination holds the new contents.</returns>
        public static bool TryWriteAllText(string path, string contents, out Exception error)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                return false;
            }

            if (!TryNormalizePath(path, out path, out error))
            {
                return false;
            }

            string temporaryPath = path + TemporarySuffix;
            using (EnterGate(path))
            {
                try
                {
                    byte[] bytes = Utf8NoByteOrderMark.GetBytes(contents ?? string.Empty);
                    return TryWriteStagedBytes(
                        path,
                        temporaryPath,
                        bytes,
                        0,
                        bytes.Length,
                        createOnly: false,
                        out error
                    );
                }
                catch (Exception e)
                {
                    error = e;
                    return false;
                }
            }
        }

        /// <summary>
        /// Replaces a file's text using the requested encoding, including its byte order mark.
        /// </summary>
        /// <remarks>
        /// Carries the same durability limits as <see cref="TryWriteAllText(string, string, out Exception)"/>.
        /// Use the overload without an encoding for UTF-8 without a byte order mark.
        /// </remarks>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">Text to write. Null is treated as empty.</param>
        /// <param name="encoding">Encoding whose preamble and text bytes are written.</param>
        /// <param name="error">The failure when this returns false; null otherwise.</param>
        /// <returns>True when the destination holds the encoded contents.</returns>
        public static bool TryWriteAllText(
            string path,
            string contents,
            Encoding encoding,
            out Exception error
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                return false;
            }

            if (encoding == null)
            {
                error = new ArgumentNullException(nameof(encoding));
                return false;
            }

            try
            {
                string text = contents ?? string.Empty;
                byte[] preamble = encoding.GetPreamble();
                int textByteCount = encoding.GetByteCount(text);
                byte[] bytes = new byte[checked(preamble.Length + textByteCount)];
                Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
                int written = encoding.GetBytes(text, 0, text.Length, bytes, preamble.Length);
                if (written != textByteCount)
                {
                    error = new InvalidOperationException("The encoding changed its byte count.");
                    return false;
                }

                return TryWriteAllBytes(path, bytes, out error);
            }
            catch (Exception e)
            {
                error = e;
                return false;
            }
        }

        /// <summary>
        /// Replaces a file's bytes, staging and flushing before the swap.
        /// </summary>
        /// <remarks>
        /// Carries the same durability guarantees as <see cref="TryWriteAllText(string, string, out Exception)"/>.
        /// The array is written directly; do not modify it until this call returns.
        /// </remarks>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">Bytes to write. Null is treated as empty.</param>
        /// <param name="error">The failure when this returns false; null otherwise.</param>
        /// <returns>True when the destination holds the new contents.</returns>
        /// <example>
        /// <code>
        /// bool saved = DurableFile.TryWriteAllBytes(savePath, serializedBytes, out Exception error);
        /// </code>
        /// </example>
        public static bool TryWriteAllBytes(string path, byte[] contents, out Exception error)
        {
            int count = contents?.Length ?? 0;
            return TryWriteAllBytes(path, contents, 0, count, out error);
        }

        /// <summary>Replaces a file with a range from an existing byte array.</summary>
        /// <remarks>Staging and publication use the same guarantees as a full-array write. Keep the range unchanged until this call returns.</remarks>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">The source array. Null is treated as empty.</param>
        /// <param name="offset">The first byte to write.</param>
        /// <param name="count">The number of bytes to write.</param>
        /// <param name="error">The failure when this returns false; null otherwise.</param>
        /// <returns>True when the destination holds the selected range.</returns>
        public static bool TryWriteAllBytes(
            string path,
            byte[] contents,
            int offset,
            int count,
            out Exception error
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                return false;
            }
            byte[] bytes = contents ?? Array.Empty<byte>();
            if (offset < 0 || bytes.Length < offset)
            {
                error = new ArgumentOutOfRangeException(nameof(offset));
                return false;
            }
            if (count < 0 || bytes.Length - offset < count)
            {
                error = new ArgumentOutOfRangeException(nameof(count));
                return false;
            }

            return TryWriteByteRange(path, bytes, offset, count, createOnly: false, out error);
        }

        /// <summary>Applies a single-file change only when the current bytes match.</summary>
        /// <remarks>
        /// Cooperating DurableFile writers share OS-backed ownership on supported local filesystems.
        /// A missing file and an empty file are distinct. Matching is by value, so a file that
        /// returns to its original bytes can match again. External writes that bypass the owner
        /// can race the operation. An absent-file creation still uses exclusive OS publication.
        /// </remarks>
        /// <param name="path">The file to change.</param>
        /// <param name="expected">The expected bytes, or null to expect absence.</param>
        /// <param name="replacement">The bytes to publish, or null to delete a matching file.</param>
        /// <param name="exchanged">True when the change was applied or the expected absence was confirmed.</param>
        /// <param name="error">The failure on an I/O error.</param>
        /// <returns>True when evaluated, including a mismatch. False on failure.</returns>
        public static bool TryCompareExchangeBytes(
            string path,
            byte[] expected,
            byte[] replacement,
            out bool exchanged,
            out Exception error
        )
        {
            return TryCompareExchangeBytes(
                path,
                expected,
                replacement,
                syncParentDirectory: false,
                out exchanged,
                out error
            );
        }

        /// <summary>Applies a byte comparison and can synchronize publication to disk.</summary>
        /// <remarks>
        /// Directory synchronization requires an existing parent on a supported local filesystem.
        /// Use the resolved directory path. An error after publication still sets
        /// <paramref name="exchanged"/> to true, so callers can reconcile against the live file.
        /// Keep both arrays unchanged for the duration of the call.
        /// </remarks>
        /// <param name="path">The file to change.</param>
        /// <param name="expected">The expected bytes, or null to expect absence.</param>
        /// <param name="replacement">The bytes to publish, or null to delete a matching file.</param>
        /// <param name="syncParentDirectory">True to wait for the directory update to reach storage.</param>
        /// <param name="exchanged">True when published or when the expected absence was confirmed.</param>
        /// <param name="error">The failure, including a requested synchronization failure after publication.</param>
        /// <returns>True when comparison and any requested publication and synchronization succeeded.</returns>
        public static bool TryCompareExchangeBytes(
            string path,
            byte[] expected,
            byte[] replacement,
            bool syncParentDirectory,
            out bool exchanged,
            out Exception error
        )
        {
            return TryCompareExchangeBytesCore(
                path,
                expected,
                replacement,
                requireExisting: false,
                syncParentDirectory,
                out exchanged,
                out error
            );
        }

        /// <summary>Reads UTF-8 text on a worker. A byte order mark takes precedence.</summary>
        /// <param name="path">The path of a file with a known length that fits in a byte array.</param>
        /// <param name="cancellationToken">Checked before queueing and when the worker starts.</param>
        /// <returns>The value or an error, including cancellation or lack of worker threads.</returns>
        public static Task<FileOperationResult<string>> ReadAllTextAsync(
            string path,
            CancellationToken cancellationToken = default
        )
        {
            return ReadAsync<string>(path, TryReadAllText, cancellationToken);
        }

        /// <summary>Reads lines without line endings on a worker. A byte order mark takes precedence over UTF-8.</summary>
        /// <param name="path">The path of a file with a known length that fits in a byte array.</param>
        /// <param name="cancellationToken">Checked before queueing and when the worker starts.</param>
        /// <returns>The value or an error, including cancellation or lack of worker threads.</returns>
        public static Task<FileOperationResult<string[]>> ReadAllLinesAsync(
            string path,
            CancellationToken cancellationToken = default
        )
        {
            return ReadAsync<string[]>(path, TryReadAllLines, cancellationToken);
        }

        /// <summary>Reads a file on a worker into an exact-length array that the caller keeps.</summary>
        /// <param name="path">The path of a file with a known length that fits in a byte array.</param>
        /// <param name="cancellationToken">Checked before queueing and when the worker starts.</param>
        /// <returns>The value or an error, including cancellation or lack of worker threads.</returns>
        public static Task<FileOperationResult<byte[]>> ReadAllBytesOwnedAsync(
            string path,
            CancellationToken cancellationToken = default
        )
        {
            return ReadAsync<byte[]>(path, TryReadAllBytesOwned, cancellationToken);
        }

        /// <summary>Reads a whole file synchronously as UTF-8 unless it has a byte order mark.</summary>
        /// <remarks>Uses the platform's <see cref="StreamReader"/> behavior for malformed text.</remarks>
        /// <param name="path">The path of a file with a known length that fits in a byte array.</param>
        /// <param name="text">The file's text, empty for an empty file or null on failure.</param>
        /// <param name="error">The failure when this returns false, otherwise null.</param>
        /// <returns>True when the whole file was read and decoded.</returns>
        public static bool TryReadAllText(string path, out string text, out Exception error)
        {
            return TryReadAllText(path, Encoding.UTF8, out text, out error);
        }

        /// <summary>Reads a whole file synchronously with the specified fallback encoding.</summary>
        /// <remarks>
        /// A byte order mark recognized by <see cref="StreamReader"/> takes precedence.
        /// When the reader retains a strict <see cref="UTF8Encoding"/>, <see cref="UnicodeEncoding"/>
        /// or <see cref="UTF32Encoding"/>, an incomplete final character fails the read.
        /// Custom encodings use the reader's streaming decoder.
        /// Decoding runs after the file closes and the path gate is released.
        /// </remarks>
        /// <param name="path">The path of a file with a known length that fits in a byte array.</param>
        /// <param name="encoding">The encoding for unmarked text. Null fails the read.</param>
        /// <param name="text">The file's text, empty for an empty file or null on failure.</param>
        /// <param name="error">The failure when this returns false, otherwise null.</param>
        /// <returns>True when the whole file was read and decoded.</returns>
        public static bool TryReadAllText(
            string path,
            Encoding encoding,
            out string text,
            out Exception error
        )
        {
            return TryReadEncoded(
                path,
                encoding,
                static reader => reader.ReadToEnd(),
                out text,
                out error
            );
        }

        /// <summary>Reads a file synchronously into lines without their line endings.</summary>
        /// <remarks>
        /// Uses UTF-8 unless a byte order mark specifies another encoding.
        /// Malformed text follows the platform's <see cref="StreamReader"/> behavior.
        /// A final line ending does not add an extra line.
        /// </remarks>
        /// <param name="path">The path of a file with a known length that fits in a byte array.</param>
        /// <param name="lines">The lines, an empty array for an empty file or null on failure.</param>
        /// <param name="error">The failure when this returns false, otherwise null.</param>
        /// <returns>True when the whole file was read and decoded.</returns>
        public static bool TryReadAllLines(string path, out string[] lines, out Exception error)
        {
            return TryReadEncoded(
                path,
                Encoding.UTF8,
                static reader =>
                {
                    List<string> result = new();
                    while (reader.ReadLine() is string line)
                    {
                        result.Add(line);
                    }
                    return result.ToArray();
                },
                out lines,
                out error
            );
        }

        /// <summary>Reads a file synchronously into an exact-length array that the caller keeps.</summary>
        /// <remarks>
        /// A detected length change fails the read. Use <see cref="TryReadAllBytes(string, out PooledArray{byte}, out Exception)"/>
        /// when the caller can return the buffer after use.
        /// </remarks>
        /// <param name="path">The path of a file with a known length that fits in a byte array.</param>
        /// <param name="bytes">The file bytes, an empty array for an empty file or null on failure.</param>
        /// <param name="error">The failure when this returns false, otherwise null.</param>
        /// <returns>True when the whole file was read.</returns>
        public static bool TryReadAllBytesOwned(string path, out byte[] bytes, out Exception error)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                bytes = null;
                error = new ArgumentException("A source path is required.", nameof(path));
                return false;
            }

            try
            {
                byte[] buffer = null;
                Exception failure = ReadFileSnapshot(path, pool: null, ref buffer).Failure;
                bytes = failure == null ? buffer ?? Array.Empty<byte>() : null;
                error = failure;
                return failure == null;
            }
            catch (Exception failure)
            {
                bytes = null;
                error = failure;
                return false;
            }
        }

        /// <summary>Reports a missing file, missing parent or directory passed as a file.</summary>
        /// <param name="path">The source path from the failed read.</param>
        /// <param name="error">The error returned by that read.</param>
        /// <returns>True for a file or directory not found error, or if the path currently names a directory.</returns>
        public static bool IsMissing(string path, Exception error)
        {
            return error is FileNotFoundException or DirectoryNotFoundException
                || Directory.Exists(path);
        }

        /// <summary>Reads a file synchronously into a disposable pooled byte buffer.</summary>
        /// <remarks>
        /// Reads one open file handle. DurableFile writers on the same path wait for it to close.
        /// The initial file length must fit in a byte array. A detected length change reports
        /// failure. External in-place writers can still change
        /// bytes while the stream is open on platforms that permit them. Read only the logical
        /// <see cref="PooledArray{T}.length"/> bytes and dispose the lease after use.
        /// The shared pool may allocate on every read, as observed above 1 MiB on Linux Mono.
        /// Supply a bounded pool to control retention across repeated large reads.
        /// </remarks>
        /// <param name="path">The path of a file with a known length.</param>
        /// <param name="contents">The owned buffer on success; default on failure.</param>
        /// <param name="error">The failure when this returns false; null otherwise.</param>
        /// <returns>True when the complete file was read.</returns>
        public static bool TryReadAllBytes(
            string path,
            out PooledArray<byte> contents,
            out Exception error
        )
        {
            return TryReadAllBytes(path, ArrayPool<byte>.Shared, out contents, out error);
        }

        /// <summary>Reads a file synchronously into a buffer rented from the caller's pool.</summary>
        /// <remarks>
        /// Reads one open handle and fails on a detected length change. An empty file needs no rent.
        /// Reuse a pool created with <see cref="ArrayPool{T}.Create(int, int)"/> to bound retention.
        /// The pool controls retention. Rent runs under the path gate and must
        /// not reenter DurableFile. A failed read attempts to return its buffer once.
        /// </remarks>
        /// <param name="path">The path of a file with a known length that fits in a byte array.</param>
        /// <param name="pool">The pool to rent from and return to. Must remain usable until disposal.</param>
        /// <param name="contents">On success, read only <see cref="PooledArray{T}.length"/> bytes and dispose the lease. Default on failure.</param>
        /// <param name="error">The failure when this returns false; null otherwise.</param>
        /// <returns>True when the complete file was read.</returns>
        public static bool TryReadAllBytes(
            string path,
            ArrayPool<byte> pool,
            out PooledArray<byte> contents,
            out Exception error
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                contents = default;
                error = new ArgumentException("A source path is required.", nameof(path));
                return false;
            }
            if (pool == null)
            {
                contents = default;
                error = new ArgumentNullException(nameof(pool));
                return false;
            }

            byte[] rented = null;
            Exception failure = null;
            try
            {
                int length;
                (length, failure) = ReadFileSnapshot(path, pool, ref rented);
                if (failure == null)
                {
                    Action<byte[]> returnBuffer = null;
                    if (rented != null && pool != ArrayPool<byte>.Shared)
                    {
                        ArrayPool<byte> owner = pool;
                        returnBuffer = array => owner.Return(array);
                    }
                    byte[] buffer = rented ?? Array.Empty<byte>();
                    PooledArray<byte> result = new(buffer, length, returnBuffer);
                    rented = null;
                    contents = result;
                    error = null;
                    return true;
                }
            }
            catch (Exception readFailure)
            {
                failure = readFailure;
            }
            finally
            {
                if (rented != null)
                {
                    try
                    {
                        pool.Return(rented);
                    }
                    catch (Exception returnFailure)
                    {
                        failure = new AggregateException(failure, returnFailure);
                    }
                }
            }

            contents = default;
            error = failure;
            return false;
        }

        /// <summary>
        /// Asynchronously replaces a file's entire contents, staging and flushing before the swap.
        /// </summary>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">Text to write. Null is treated as empty.</param>
        /// <param name="cancellationToken">Cancellation is checked immediately before publication; cancellation after that check may still publish.</param>
        /// <returns>Null on success, otherwise the failure.</returns>
        public static ValueTask<Exception> WriteAllTextAsync(
            string path,
            string contents,
            CancellationToken cancellationToken = default
        )
        {
            return WriteStagedAsync(path, contents, null, cancellationToken);
        }

        /// <summary>
        /// Asynchronously replaces a file's bytes, staging and flushing before the swap.
        /// </summary>
        /// <remarks>
        /// Carries the same durability guarantees as <see cref="TryWriteAllBytes(string, byte[], out Exception)"/>.
        /// Keep the array unchanged until this call completes.
        /// </remarks>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">Bytes to write. Null is treated as empty.</param>
        /// <param name="cancellationToken">Cancellation is checked immediately before publication; cancellation after that check may still publish.</param>
        /// <returns>Null on success, otherwise the failure.</returns>
        /// <example>
        /// <code>
        /// Exception error = await DurableFile.WriteAllBytesAsync(savePath, serializedBytes, cancellationToken);
        /// </code>
        /// </example>
        public static ValueTask<Exception> WriteAllBytesAsync(
            string path,
            byte[] contents,
            CancellationToken cancellationToken = default
        )
        {
            return WriteStagedAsync(path, null, contents, cancellationToken);
        }

        /// <summary>
        /// Appends text to a file, flushing before returning.
        /// </summary>
        /// <remarks>
        /// An append never rewrites bytes that are already on disk, so it cannot damage an earlier
        /// record. Concurrent appends from this process interleave whole records; an append from
        /// another process while one is in flight fails rather than corrupting the file. Appends also
        /// share the staging ownership used by this type's writes, creates, and deletes. Empty or null
        /// <paramref name="contents"/> is a no-op success and does not create the file.
        /// </remarks>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">Text to append.</param>
        /// <param name="error">The failure when this returns false; null otherwise.</param>
        /// <returns>True when the text reached the file, or when there was nothing to append.</returns>
        public static bool TryAppendAllText(string path, string contents, out Exception error)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                return false;
            }

            if (string.IsNullOrEmpty(contents))
            {
                error = null;
                return true;
            }

            if (!TryNormalizePath(path, out path, out error))
            {
                return false;
            }

            using (EnterGate(path))
            {
                FileStream ownership = null;
                try
                {
                    EnsureDirectory(path);
                    if (!TryOpenStagingOwnership(path + TemporarySuffix, out ownership, out error))
                    {
                        return false;
                    }
                    byte[] bytes = Utf8NoByteOrderMark.GetBytes(contents);
                    using FileStream stream = OpenAppendStream(path, useAsync: false);
                    stream.Write(bytes, 0, bytes.Length);
                    DurableFileSync.FlushFileData(stream);
                    error = null;
                    return true;
                }
                catch (Exception e)
                {
                    error = e;
                    return false;
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>
        /// Asynchronously appends text to a file, flushing before returning.
        /// </summary>
        /// <remarks>
        /// Carries the same guarantees as <see cref="TryAppendAllText"/>.
        /// </remarks>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">Text to append.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>Null on success, otherwise the failure.</returns>
        public static async ValueTask<Exception> AppendAllTextAsync(
            string path,
            string contents,
            CancellationToken cancellationToken = default
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return new ArgumentException("A destination path is required.", nameof(path));
            }

            if (string.IsNullOrEmpty(contents))
            {
                return null;
            }

            SemaphoreLease gate;
            try
            {
                path = NormalizePath(path);
                gate = await EnterGateAsync(path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                return e;
            }

            using (gate)
            {
                FileStream ownership = null;
                try
                {
                    EnsureDirectory(path);
                    if (
                        !TryOpenStagingOwnership(
                            path + TemporarySuffix,
                            out ownership,
                            out Exception ownershipError
                        )
                    )
                    {
                        return ownershipError;
                    }
                    byte[] bytes = Utf8NoByteOrderMark.GetBytes(contents);
                    using FileStream stream = OpenAppendStream(path, useAsync: true);
                    await stream
                        .WriteAsync(bytes, 0, bytes.Length, cancellationToken)
                        .ConfigureAwait(false);
                    DurableFileSync.FlushFileData(stream);
                    return null;
                }
                catch (Exception e)
                {
                    return e;
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>Moves a file and its existing sidecars without overwriting any destination.</summary>
        /// <param name="sourcePath">The file to move. Close any database that owns this file first.</param>
        /// <param name="destinationPath">The new path in an existing directory.</param>
        /// <param name="sidecarSuffixes">Unique filename suffixes appended to both paths in order.</param>
        /// <param name="error">The move failure, or an aggregate with that failure followed by restoration failures.</param>
        /// <remarks>
        /// Failed moves restore completed moves in reverse order. Every group path holds
        /// cooperating writer ownership before the first move. Moves use exclusive native rename
        /// on supported local filesystems on Linux, macOS, and Windows Editor or standalone builds.
        /// Both paths must be on one filesystem. Use directory paths with symbolic
        /// links or other reparse points resolved. A process interruption can leave a partly moved
        /// group, and clients that do not use DurableFile need caller coordination.
        /// </remarks>
        /// <returns>True when the file and all present sidecars moved, or false on failure.</returns>
        public static bool TryMoveWithSidecars(
            string sourcePath,
            string destinationPath,
            ReadOnlySpan<string> sidecarSuffixes,
            out Exception error
        )
        {
            return TryMoveWithSidecars(
                sourcePath,
                destinationPath,
                sidecarSuffixes,
                ExclusiveMove,
                out error
            );
        }

        /// <summary>Moves whichever files of a save group exist to recovery names, even when the save is missing.</summary>
        /// <param name="sourcePath">The save's original path. The save itself can be absent. Close any database that owns it first.</param>
        /// <param name="destinationPath">The save's recovery path. Its directory must exist unless the group is empty.</param>
        /// <param name="sidecarSuffixes">Unique filename suffixes appended to both paths in order.</param>
        /// <param name="result">How many files moved, whether the group was empty, and every path left away from its original name by a failure.</param>
        /// <param name="error">The move failure, or an aggregate with that failure followed by the rollback failures.</param>
        /// <remarks>
        /// <para>
        /// A group with no files succeeds, whatever is at the recovery names, and sets
        /// <see cref="DurableFileRecoveryMove.GroupWasEmpty"/>. A move does not overwrite an existing file.
        /// </para>
        /// <para>
        /// After a failed move the save goes back last, and only when every original name in the group is
        /// free at the last check. A program that ignores the locks can still create a journal after that
        /// check. If the save cannot go back, files already restored move to their recovery names again. A
        /// file that cannot move again stays at its original name, which leaves the group split.
        /// </para>
        /// <para>
        /// Open neither database while <see cref="DurableFileRecoveryMove.DisplacedPaths"/> has entries. It
        /// lists the files at recovery names after a failure. Path rules, locks, and platform limits
        /// otherwise match
        /// <see cref="TryMoveWithSidecars(string, string, ReadOnlySpan{string}, out Exception)"/>.
        /// A process or power interruption can also split the group.
        /// </para>
        /// </remarks>
        /// <returns>True when every file present moved or the group was empty, or false on failure.</returns>
        public static bool TryMoveGroupForRecovery(
            string sourcePath,
            string destinationPath,
            ReadOnlySpan<string> sidecarSuffixes,
            out DurableFileRecoveryMove result,
            out Exception error
        )
        {
            return TryMoveGroupForRecovery(
                sourcePath,
                destinationPath,
                sidecarSuffixes,
                ExclusiveMove,
                out result,
                out error
            );
        }

        /// <summary>
        /// Replaces a file with another file's contents, staging and flushing before the swap.
        /// </summary>
        /// <param name="sourcePath">File to copy from.</param>
        /// <param name="destinationPath">File to replace. Missing directories are created.</param>
        /// <param name="error">The failure when this returns false; null otherwise.</param>
        /// <returns>True when the destination holds the source's contents.</returns>
        public static bool TryCopy(string sourcePath, string destinationPath, out Exception error)
        {
            Exception validation = NormalizeCopyPaths(ref sourcePath, ref destinationPath);
            if (validation != null)
            {
                error = validation;
                return false;
            }

            string temporaryPath = destinationPath + TemporarySuffix;
            using (EnterGate(destinationPath))
            {
                FileStream source;
                FileStream ownership = null;
                FileStream staging;
                string stagedPath;
                try
                {
                    // Open the source before creating destination directories so failed reads leave no new folders.
                    source = OpenCopySourceStream(sourcePath, destinationPath, useAsync: false);
                }
                catch (Exception e)
                {
                    error = e;
                    return false;
                }

                try
                {
                    if (!TryOpenStagingOwnership(temporaryPath, out ownership, out error))
                    {
                        ReleaseFileStream(source);
                        return false;
                    }
                    staging = OpenUniqueStagingStream(destinationPath, false, out stagedPath);
                }
                catch (Exception e)
                {
                    ReleaseFileStream(source);
                    ReleaseStagingOwnership(ownership);
                    error = e;
                    return false;
                }

                try
                {
                    using (source)
                    {
                        using (staging)
                        {
                            source.CopyTo(staging, DefaultBufferSize);
                            DurableFileSync.FlushFileData(staging);
                        }

                        Swap(stagedPath, destinationPath);
                    }

                    error = null;
                    return true;
                }
                catch (Exception e)
                {
                    DiscardStagedFile(stagedPath);
                    error = e;
                    return false;
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>
        /// Asynchronously replaces a file with another file's contents, staging and flushing before
        /// the swap.
        /// </summary>
        /// <param name="sourcePath">File to copy from.</param>
        /// <param name="destinationPath">File to replace. Missing directories are created.</param>
        /// <param name="cancellationToken">Cancellation is checked immediately before publication; cancellation after that check may still publish.</param>
        /// <returns>Null on success, otherwise the failure.</returns>
        public static ValueTask<Exception> CopyAsync(
            string sourcePath,
            string destinationPath,
            CancellationToken cancellationToken = default
        )
        {
            return CopyAsync(sourcePath, destinationPath, DefaultBufferSize, cancellationToken);
        }

        /// <summary>
        /// Deletes a file, reporting failure rather than throwing. An absent file is successful;
        /// another process can create the path after deletion completes. A competing operation using
        /// this type reports failure while another operation owns the destination.
        /// </summary>
        /// <param name="path">File to delete.</param>
        /// <returns>True if the file was deleted or its parent directory is absent.</returns>
        public static bool TryDelete(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            if (!TryNormalizePath(path, out path, out _))
            {
                return false;
            }

            using (EnterGate(path))
            {
                FileStream ownership = null;
                try
                {
                    string parent = Path.GetDirectoryName(Path.GetFullPath(path));
                    if (string.IsNullOrWhiteSpace(parent))
                    {
                        return false;
                    }

                    if (
                        !TryOpenStagingOwnership(
                            path + TemporarySuffix,
                            out ownership,
                            out Exception ownershipError
                        )
                    )
                    {
                        return ownershipError is DirectoryNotFoundException;
                    }
                    File.Delete(path);
                    return true;
                }
                catch (DirectoryNotFoundException)
                {
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>Stages new contents without replacing a file that appears during publication.</summary>
        internal static bool TryWriteNewBytes(string path, byte[] contents, out Exception error)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                return false;
            }
            if (contents == null)
            {
                error = new ArgumentNullException(nameof(contents));
                return false;
            }
            return TryWriteByteRange(
                path,
                contents,
                0,
                contents.Length,
                createOnly: true,
                out error
            );
        }

        internal static bool TryMoveWithSidecars(
            string sourcePath,
            string destinationPath,
            ReadOnlySpan<string> sidecarSuffixes,
            Action<string, string> moveFile,
            out Exception error
        )
        {
            Exception validation = NormalizeCopyPaths(ref sourcePath, ref destinationPath);
            if (validation != null)
            {
                error = validation;
                return false;
            }

            try
            {
                int count = checked(sidecarSuffixes.Length + 1);
                using PooledArray<(
                    string Source,
                    string Destination,
                    bool Present,
                    bool Moved
                )> entries = SystemArrayPool<(
                    string Source,
                    string Destination,
                    bool Present,
                    bool Moved
                )>.Get(
                    count,
                    out (string Source, string Destination, bool Present, bool Moved)[] moves
                );
                Span<(string Source, string Destination, bool Present, bool Moved)> plan =
                    moves.AsSpan(0, count);
                uint gates = PlanSidecarMove(
                    sourcePath,
                    destinationPath,
                    sidecarSuffixes,
                    plan,
                    recovery: false
                );
                Exception failure = MoveSidecarGroup(plan, gates, moveFile, recovery: false);
                if (failure != null)
                {
                    error = failure;
                    return false;
                }

                error = null;
                return true;
            }
            catch (Exception failure)
            {
                error = failure;
                return false;
            }
        }

        internal static bool TryMoveGroupForRecovery(
            string sourcePath,
            string destinationPath,
            ReadOnlySpan<string> sidecarSuffixes,
            Action<string, string> moveFile,
            out DurableFileRecoveryMove result,
            out Exception error
        )
        {
            Exception validation = NormalizeCopyPaths(ref sourcePath, ref destinationPath);
            if (validation != null)
            {
                result = default;
                error = validation;
                return false;
            }

            try
            {
                int count = checked(sidecarSuffixes.Length + 1);
                using PooledArray<(
                    string Source,
                    string Destination,
                    bool Present,
                    bool Moved
                )> entries = SystemArrayPool<(
                    string Source,
                    string Destination,
                    bool Present,
                    bool Moved
                )>.Get(
                    count,
                    out (string Source, string Destination, bool Present, bool Moved)[] moves
                );
                Span<(string Source, string Destination, bool Present, bool Moved)> plan =
                    moves.AsSpan(0, count);
                uint gates = PlanSidecarMove(
                    sourcePath,
                    destinationPath,
                    sidecarSuffixes,
                    plan,
                    recovery: true
                );
                // No gates means the source directory is absent, so there is nothing to lock or move.
                Exception failure =
                    gates == 0 ? null : MoveSidecarGroup(plan, gates, moveFile, recovery: true);
                result = DescribeRecoveryMove(plan, failed: failure != null);
                error = failure;
                return failure == null;
            }
            catch (Exception failure)
            {
                result = default;
                error = failure;
                return false;
            }
        }

        /// <summary>Initializes absent data without leaving a partial destination after failure.</summary>
        internal static bool TryInitializeAllBytes(string path, byte[] contents)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            if (!TryNormalizePath(path, out path, out _))
            {
                return false;
            }

            using (EnterGate(path))
            {
                string temporaryPath = null;
                FileStream ownership = null;
                bool ownsTemporary = false;
                try
                {
                    string destinationPath = Path.GetFullPath(path);
                    string directory = Path.GetDirectoryName(destinationPath);
                    string filename = Path.GetFileName(destinationPath);
                    if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(filename))
                    {
                        return false;
                    }
                    Directory.CreateDirectory(directory);
                    if (File.Exists(destinationPath) || Directory.Exists(destinationPath))
                    {
                        return false;
                    }
                    /*
                        A legal maximum-length destination can leave no room for a lock suffix.
                        Exclusive name publication still prevents those initializers from overwriting.
                    */
                    if (
                        !TryOpenStagingOwnership(
                            destinationPath + TemporarySuffix,
                            out ownership,
                            out Exception lockError
                        )
                        && (
                            lockError is not PathTooLongException
                            || Path.DirectorySeparatorChar == '\\'
                        )
                    )
                    {
                        return false;
                    }

                    using (
                        FileStream staging = OpenUniqueStagingStream(
                            destinationPath,
                            false,
                            out temporaryPath,
                            hasOwnership: ownership != null
                        )
                    )
                    {
                        ownsTemporary = true;
                        contents ??= Array.Empty<byte>();
                        staging.Write(contents, 0, contents.Length);
                        DurableFileSync.FlushFileData(staging);
                    }
                    if (
                        !TryPublishStagedFileWithoutOverwrite(
                            temporaryPath,
                            destinationPath,
                            out bool leavesStaged,
                            preferExclusiveRename: true
                        )
                    )
                    {
                        return false;
                    }
                    ownsTemporary = leavesStaged;
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
                finally
                {
                    if (ownsTemporary)
                    {
                        DiscardStagedFile(temporaryPath);
                    }
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>Creates a file from flushed bytes only while its destination is absent.</summary>
        /// <remarks>
        /// Unix publication requires a filesystem that supports hard links. On Unix the staged
        /// name is removed after publication and verification; if that cleanup fails, the
        /// destination remains in place and this method reports a failure for inspection.
        /// A noncooperating writer can replace the staged name before cleanup, so that cleanup
        /// does not provide exclusive ownership against external writers. Public DurableFile write,
        /// append, and delete operations cannot mutate the destination while this create owns it.
        /// </remarks>
        /// <param name="path">Destination file path. Missing directories are created.</param>
        /// <param name="contents">Bytes to write.</param>
        /// <param name="error">
        /// The failure when this returns false; null otherwise. If staged bytes could not be
        /// published, <see cref="PreservedStagingPathDataKey"/> identifies their path in Data.
        /// </param>
        /// <returns>True when the new file was published without replacing another file.</returns>
        internal static bool TryCreateAllBytes(string path, byte[] contents, out Exception error)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                return false;
            }

            if (contents == null)
            {
                error = new ArgumentNullException(nameof(contents));
                return false;
            }

            if (!TryNormalizePath(path, out path, out error))
            {
                return false;
            }

            using (EnterGate(path))
            {
                string temporaryPath = null;
                FileStream ownership = null;
                bool ownsTemporary = false;
                bool moved = false;
                try
                {
                    EnsureDirectory(path);
                    if (!TryOpenStagingOwnership(path + TemporarySuffix, out ownership, out error))
                    {
                        return false;
                    }
                    using (
                        FileStream staging = OpenUniqueStagingStream(path, false, out temporaryPath)
                    )
                    {
                        ownsTemporary = true;
                        staging.Write(contents, 0, contents.Length);
                        DurableFileSync.FlushFileData(staging);
                    }

                    if (
                        !TryPublishStagedFileWithoutOverwrite(
                            temporaryPath,
                            path,
                            out bool leavesStaged
                        )
                    )
                    {
                        throw new IOException($"A file already exists at {path}.");
                    }
                    ownsTemporary = leavesStaged;
                    moved = true;
                    VerifyCreatedContents(path, contents);
                    if (leavesStaged)
                    {
                        File.Delete(temporaryPath);
                        ownsTemporary = false;
                    }
                    error = null;
                    return true;
                }
                catch (Exception exception)
                {
                    Exception failure = moved
                        ? new IOException(
                            $"Created file at {path}, but could not verify its contents; inspect it before retrying.",
                            exception
                        )
                        : exception;
                    if (ownsTemporary)
                    {
                        failure.Data[PreservedStagingPathDataKey] = temporaryPath;
                    }
                    error = failure;
                    return false;
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>
        /// Publishes a staged file only if the destination has no directory entry.
        /// </summary>
        /// <remarks>
        /// A successful hard link leaves the staged name behind for the caller to remove.
        /// A successful rename consumes the staged name. A collision keeps it on every platform.
        /// </remarks>
        /// <returns>True if published, false if the destination was already occupied.</returns>
        /// <exception cref="PlatformNotSupportedException">The platform has no supported publication operation.</exception>
        internal static bool TryPublishStagedFileWithoutOverwrite(
            string stagedPath,
            string destinationPath,
            out bool leavesStaged,
            bool preferExclusiveRename = false
        )
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                try
                {
#if DURABLE_FILE_WINDOWS_BACKUP_CLEANUP
                    if (Path.DirectorySeparatorChar == '\\')
                    {
                        MoveExclusively(stagedPath, destinationPath, directory: false);
                    }
                    else
#endif
                    {
                        File.Move(stagedPath, destinationPath);
                    }
                    leavesStaged = false;
                    return true;
                }
                catch (IOException) when (File.Exists(destinationPath))
                {
                    leavesStaged = true;
                    return false;
                }
            }

            bool isMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            if (!isMac && !RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                throw new PlatformNotSupportedException(
                    "Exclusive file publication is unavailable on this platform."
                );
            }
            if (
                preferExclusiveRename
                && TryRenameUnixWithoutOverwrite(
                    stagedPath,
                    destinationPath,
                    isMac,
                    out bool renamed
                )
            )
            {
                leavesStaged = !renamed;
                return renamed;
            }

            int result;
            if (isMac)
            {
                result = CreateHardLinkMac(stagedPath, destinationPath);
            }
            else
            {
                result = CreateHardLinkLinux(stagedPath, destinationPath);
            }

            if (result == 0)
            {
                leavesStaged = true;
                return true;
            }

            int nativeError = Marshal.GetLastWin32Error();
            if (nativeError == UnixNameAlreadyExists)
            {
                leavesStaged = true;
                return false;
            }

            throw new IOException(
                $"Could not publish '{destinationPath}' with a hard link (OS error {nativeError}). Check that the output filesystem supports hard links and allows writing."
            );
        }

        /// <summary>Publishes an editor stage while owning the destination.</summary>
        internal static bool TryPublishOwnedStagedFileWithoutOverwrite(
            string stagedPath,
            string destinationPath,
            out bool leavesStaged
        )
        {
            Exception invalid = NormalizeCopyPaths(ref stagedPath, ref destinationPath);
            if (invalid != null)
            {
                throw invalid;
            }

            using (EnterGate(destinationPath))
            {
                if (
                    !TryOpenStagingOwnership(
                        destinationPath + TemporarySuffix,
                        out FileStream ownership,
                        out Exception error
                    )
                )
                {
                    throw error;
                }

                try
                {
                    return TryPublishStagedFileWithoutOverwrite(
                        stagedPath,
                        destinationPath,
                        out leavesStaged
                    );
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>Compares current bytes, then stages and replaces the file.</summary>
        /// <remarks>
        /// Cooperating DurableFile writers share destination ownership through the read, staging,
        /// and replacement. An external writer can change the destination after the read.
        /// </remarks>
        internal static bool TryCompareThenReplaceBytes(
            string path,
            byte[] expected,
            byte[] replacement,
            out Exception error
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                return false;
            }

            if (expected == null || replacement == null)
            {
                error = new ArgumentNullException(
                    expected == null ? nameof(expected) : nameof(replacement)
                );
                return false;
            }

            if (
                !TryCompareExchangeBytesCore(
                    path,
                    expected,
                    replacement,
                    requireExisting: true,
                    syncParentDirectory: false,
                    out bool exchanged,
                    out error
                )
            )
            {
                return false;
            }

            if (!exchanged)
            {
                error = new InvalidOperationException("The file changed since it was read.");
                return false;
            }

            return true;
        }

        /// <summary>Compares current text, then stages and replaces the file.</summary>
        /// <remarks>
        /// Cooperating DurableFile writers share destination ownership from comparison through
        /// publication. An external writer can change an existing file between those steps.
        /// When the comparison expects absence, publication refuses to overwrite any intervening creation.
        /// </remarks>
        internal static bool TryCompareThenReplaceAllText(
            string path,
            bool expectedExists,
            string expectedContents,
            string replacementContents,
            out bool exchanged,
            out Exception error
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                exchanged = false;
                return false;
            }

            if (!TryNormalizePath(path, out path, out error))
            {
                exchanged = false;
                return false;
            }

            string temporaryPath = path + TemporarySuffix;
            string stagedPath = null;
            using (EnterGate(path))
            {
                FileStream ownership = null;
                FileStream staging = null;
                bool ownsStaging = false;
                try
                {
                    EnsureDirectory(path);
                    if (!TryOpenStagingOwnership(temporaryPath, out ownership, out error))
                    {
                        exchanged = false;
                        return false;
                    }
                    if (!TryReadExistingText(path, out bool exists, out string current, out error))
                    {
                        exchanged = false;
                        return false;
                    }

                    if (
                        exists != expectedExists
                        || !string.Equals(current, expectedContents, StringComparison.Ordinal)
                    )
                    {
                        error = null;
                        exchanged = false;
                        return true;
                    }

                    staging = OpenUniqueStagingStream(path, false, out stagedPath);
                    ownsStaging = true;
                    byte[] bytes = Utf8NoByteOrderMark.GetBytes(
                        replacementContents ?? string.Empty
                    );
                    staging.Write(bytes, 0, bytes.Length);
                    DurableFileSync.FlushFileData(staging);
                    staging.Dispose();
                    staging = null;
                    bool published;
                    if (expectedExists)
                    {
                        Swap(stagedPath, path);
                        ownsStaging = false;
                        published = true;
                    }
                    else
                    {
                        published = TryPublishStagedFileWithoutOverwrite(
                            stagedPath,
                            path,
                            out bool leavesStaged,
                            preferExclusiveRename: true
                        );
                        ownsStaging = leavesStaged;
                    }
                    error = null;
                    exchanged = published;
                    return true;
                }
                catch (Exception failure)
                {
                    error = failure;
                    exchanged = false;
                    return false;
                }
                finally
                {
                    ReleaseFileStream(staging);
                    if (ownsStaging)
                        DiscardStagedFile(stagedPath);
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>Compares current text, then deletes the file.</summary>
        /// <remarks>
        /// Cooperating DurableFile writers share destination ownership from comparison through
        /// deletion. An external writer can change an existing file between those steps.
        /// </remarks>
        internal static bool TryCompareThenDeleteAllText(
            string path,
            bool expectedExists,
            string expectedContents,
            out bool deleted,
            out Exception error
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = new ArgumentException("A destination path is required.", nameof(path));
                deleted = false;
                return false;
            }

            if (!TryNormalizePath(path, out path, out error))
            {
                deleted = false;
                return false;
            }

            using (EnterGate(path))
            {
                FileStream ownership = null;
                try
                {
                    if (!TryOpenStagingOwnership(path + TemporarySuffix, out ownership, out error))
                    {
                        if (error is DirectoryNotFoundException)
                        {
                            deleted =
                                !expectedExists
                                && string.Equals(
                                    expectedContents,
                                    string.Empty,
                                    StringComparison.Ordinal
                                );
                            error = null;
                            return true;
                        }
                        deleted = false;
                        return false;
                    }
                    if (!TryReadExistingText(path, out bool exists, out string current, out error))
                    {
                        deleted = false;
                        return false;
                    }

                    if (
                        exists != expectedExists
                        || !string.Equals(current, expectedContents, StringComparison.Ordinal)
                    )
                    {
                        error = null;
                        deleted = false;
                        return true;
                    }

                    if (exists)
                    {
                        File.Delete(path);
                    }
                    error = null;
                    deleted = true;
                    return true;
                }
                catch (Exception failure)
                {
                    error = failure;
                    deleted = false;
                    return false;
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        internal static async ValueTask<Exception> CopyAsync(
            string sourcePath,
            string destinationPath,
            int bufferSize,
            CancellationToken cancellationToken
        )
        {
            if (bufferSize <= 0)
            {
                return new ArgumentOutOfRangeException(nameof(bufferSize));
            }

            Exception invalid = NormalizeCopyPaths(ref sourcePath, ref destinationPath);
            if (invalid != null)
            {
                return invalid;
            }

            string temporaryPath = destinationPath + TemporarySuffix;
            SemaphoreLease gate;
            try
            {
                gate = await EnterGateAsync(destinationPath, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception e)
            {
                return e;
            }

            using (gate)
            {
                FileStream source;
                FileStream ownership = null;
                FileStream staging;
                string stagedPath;
                try
                {
                    // Source first, for the reason recorded in TryCopy.
                    source = OpenCopySourceStream(sourcePath, destinationPath, useAsync: true);
                }
                catch (Exception e)
                {
                    return e;
                }

                try
                {
                    if (
                        !TryOpenStagingOwnership(
                            temporaryPath,
                            out ownership,
                            out Exception ownershipError
                        )
                    )
                    {
                        ReleaseFileStream(source);
                        return ownershipError;
                    }
                    staging = OpenUniqueStagingStream(destinationPath, true, out stagedPath);
                }
                catch (Exception e)
                {
                    ReleaseFileStream(source);
                    ReleaseStagingOwnership(ownership);
                    return e;
                }

                try
                {
                    using (source)
                    {
                        using (staging)
                        {
                            await source
                                .CopyToAsync(staging, bufferSize, cancellationToken)
                                .ConfigureAwait(false);

                            DurableFileSync.FlushFileData(staging);
                        }

                        PublishStagedFile(stagedPath, destinationPath, cancellationToken);
                    }

                    return null;
                }
                catch (Exception e)
                {
                    DiscardStagedFile(stagedPath);
                    return e;
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        /// <summary>Verifies a newly published document before its staged name is removed.</summary>
        internal static void VerifyCreatedContents(string path, byte[] contents)
        {
            (bool matches, IOException failure) = CompareFileBytes(
                path,
                contents ?? Array.Empty<byte>(),
                requireExisting: true
            );
            if (failure != null)
            {
                throw failure;
            }

            if (!matches)
            {
                throw new IOException(
                    $"Created file at {path}, but its contents differ; inspect it before retrying."
                );
            }
        }

        // Keep the original handle across a Windows rename without allowing in-place writes.
        internal static FileStream OpenReadSnapshot(string sourcePath, bool useAsync)
        {
            return DurableFileOwnershipStream.OpenRegularSource(
                sourcePath,
                DefaultBufferSize,
                useAsync,
                allowReplacement: true
            );
        }

        internal static T DecodeSnapshot<T>(
            PooledArray<byte> bytes,
            Encoding encoding,
            Func<StreamReader, T> decode
        )
        {
            using MemoryStream source = new(bytes.array, 0, bytes.length, writable: false);
            using StreamReader reader = new(
                source,
                encoding,
                detectEncodingFromByteOrderMarks: true
            );
            T result = decode(reader);
            if (
                encoding.DecoderFallback is not DecoderExceptionFallback
                || !ReferenceEquals(reader.CurrentEncoding, encoding)
            )
            {
                return result;
            }

            Type type = encoding.GetType();
            if (
                type == typeof(UTF8Encoding)
                || type == typeof(UnicodeEncoding)
                || type == typeof(UTF32Encoding)
            )
            {
                // Mono's StreamReader can drop an incomplete final character without flushing its decoder.
                encoding.GetCharCount(bytes.array, 0, bytes.length);
            }
            return result;
        }

        // Only a successful exclusive staging open establishes cleanup ownership; failed opens may name another writer.
        /// <summary>Creates a new staging file exclusively for writing.</summary>
        internal static FileStream OpenStagingStream(
            string temporaryPath,
            bool useAsync,
            int bufferSize = DefaultBufferSize
        )
        {
            return DurableFileOwnershipStream.OpenWriter(
                temporaryPath,
                FileMode.CreateNew,
                bufferSize,
                useAsync
            );
        }

        // Isolate expected sharing failures from IL2CPP callers and async state machines.
        /// <summary>Acquires cooperating-writer ownership until the returned stream is disposed.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryOpenStagingOwnership(
            string temporaryPath,
            out FileStream ownership,
            out Exception error
        )
        {
            try
            {
                string ownershipPath = GetOwnershipPath(temporaryPath);
                ownership = DurableFileOwnershipStream.Acquire(ownershipPath);
                error = null;
                return true;
            }
            catch (IOException e)
            {
                ownership = null;
                error = e;
                return false;
            }
            catch (Exception e)
            {
                ownership = null;
                error = e;
                return false;
            }
        }

        /// <summary>Removes an owned staging file without masking the original failure.</summary>
        internal static void DiscardStagedFile(string temporaryPath)
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception) { }
        }

        /// <summary>Publishes completed staging contents unless cancellation was requested.</summary>
        internal static void PublishStagedFile(
            string temporaryPath,
            string path,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            Swap(temporaryPath, path);
        }

        // The destination can change after the probe. Switch primitives once if it appears.
        /// <summary>Publishes a staging file over an absent or existing destination.</summary>
        internal static void Swap(string temporaryPath, string path)
        {
#if DURABLE_FILE_WINDOWS_BACKUP_CLEANUP
            DurableFileWindowsBackup.RetryPending(path);
#endif
            if (File.Exists(path))
            {
                Replace(temporaryPath, path);
                return;
            }

            try
            {
                MoveStage(temporaryPath, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                Replace(temporaryPath, path);
            }
        }

        /// <summary>Renames an entry without replacing another entry or copying file data.</summary>
        internal static void MoveExclusively(string source, string destination, bool directory)
        {
#if DURABLE_FILE_WINDOWS_BACKUP_CLEANUP
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                // Zero flags forbid both replacement and the cross-volume copy/delete fallback.
                if (
                    MoveFileExWindows(
                        GetWindowsNativePath(source),
                        GetWindowsNativePath(destination),
                        0
                    )
                )
                {
                    return;
                }

                int error = Marshal.GetLastWin32Error();
                throw new IOException(
                    $"Could not rename '{source}' to '{destination}' (OS error {error}).",
                    unchecked((int)0x80070000) | (error & 0xFFFF)
                );
            }

#endif
            bool isMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            if (
                (isMac || RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                && TryRenameUnixWithoutOverwrite(source, destination, isMac, out bool renamed)
            )
            {
                if (renamed)
                {
                    return;
                }

                throw new IOException($"The destination already exists at '{destination}'.");
            }

            if (directory)
            {
                // Older Unix hosts can move directories in the owned workspace without copying.
                Directory.Move(source, destination);
                return;
            }

            throw new PlatformNotSupportedException(
                $"The filesystem cannot exclusively rename '{source}' to '{destination}'."
            );
        }

        /// <summary>Publishes a flushed stage without copying into the final name on desktop.</summary>
        internal static void MoveStage(string source, string destination)
        {
#if UNITY_EDITOR || UNITY_STANDALONE || !UNITY_5_3_OR_NEWER
            if (
                RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                || RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            )
            {
                // File.Move can copy directly into the destination after a refused Unix rename.
                if (
                    !TryPublishStagedFileWithoutOverwrite(
                        source,
                        destination,
                        out bool leavesStaged,
                        preferExclusiveRename: true
                    )
                )
                {
                    throw new IOException($"The destination already exists at '{destination}'.");
                }
                if (leavesStaged)
                {
                    DiscardStagedFile(source);
                }
                return;
            }
#endif
            File.Move(source, destination);
        }

        internal static string GetWindowsNativePath(string fullPath)
        {
            if (
                fullPath.Length < 260
                || Path.DirectorySeparatorChar != '\\'
                || fullPath.StartsWith(@"\\?\", StringComparison.Ordinal)
                || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal)
            )
            {
                return fullPath;
            }

            return fullPath.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + fullPath.Substring(2)
                : @"\\?\" + fullPath;
        }

        private static string GetOwnershipPath(string temporaryPath)
        {
            const int maximumWindowsComponentLength = 255;
            int maximumTemporaryLength = maximumWindowsComponentLength - OwnershipSuffix.Length;
            if (
                Path.DirectorySeparatorChar == '\\'
                && maximumTemporaryLength < temporaryPath.Length
            )
            {
                string filename = Path.GetFileName(temporaryPath);
                if (maximumTemporaryLength < filename.Length)
                {
                    // Extended paths lift the total path limit, but NTFS still limits each name.
                    byte[] digest = new byte[Sha256Digest.Size];
                    Sha256Digest.Compute(
                        Encoding.Unicode.GetBytes(filename.ToUpperInvariant()),
                        digest
                    );
                    return Path.Combine(
                        Path.GetDirectoryName(temporaryPath),
                        "." + BitConverter.ToString(digest) + TemporarySuffix + OwnershipSuffix
                    );
                }
            }
            return temporaryPath + OwnershipSuffix;
        }

        private static DurableFileSync OpenDirectoryForSync(string path)
        {
            string parent = Path.GetDirectoryName(Path.GetFullPath(path));
            RequireUnaliasedDirectory(parent);
            return DurableFileSync.Open(parent);
        }

        private static FileStream OpenUniqueStagingStream(
            string path,
            bool useAsync,
            out string stagedPath,
            bool hasOwnership = true
        )
        {
            string filename = Path.GetFileName(path);
            Guid identifier = Guid.NewGuid();
            string name;
            if (hasOwnership)
            {
                // The sibling lock already fits. Keep the stage within that length.
                int maximumStemLength = filename.Length + OwnershipSuffix.Length;
                const string prefix = ".create.";
                string hex = identifier.ToString("N");
                int hexLength = hex.Length;
                string stem =
                    maximumStemLength < prefix.Length + hexLength
                        ? hex.Substring(0, Math.Min(maximumStemLength, hexLength))
                        : prefix + hex;
                name = stem + TemporarySuffix;
            }
            else
            {
                name = SelectCompactStagingName(path, filename, identifier);
            }
            if (string.Equals(name, filename, StringComparison.OrdinalIgnoreCase))
            {
                name = (name[0] == '_' ? "-" : "_") + name.Substring(1);
            }

            // CreateNew is the ownership check. Never probe, reuse or delete a colliding name.
            string candidate = GetWindowsNativePath(
                Path.Combine(Path.GetDirectoryName(path), name)
            );
            FileStream stream = OpenStagingStream(candidate, useAsync);
            stagedPath = candidate;
            return stream;
        }

        // Only a Unix initializer whose lock exceeds the path limit needs a compact name.
        private static string SelectCompactStagingName(
            string path,
            string filename,
            Guid identifier
        )
        {
            byte[] bytes = identifier.ToByteArray();
            string compact = Convert
                .ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
            if (compact.Length <= filename.Length)
            {
                return compact;
            }

            /*
                The parent can leave just one byte. Exclude siblings in one directory pass.
                Reserve both spellings of the destination even on case-folding mounts.
                Only CreateNew grants ownership, even if the directory changes during the scan.
            */
            string available = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_+~";
            string suffix = compact.Substring(1, filename.Length - 1);
            if (filename.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                available = available.Replace(
                    filename.Substring(0, 1),
                    string.Empty,
                    StringComparison.OrdinalIgnoreCase
                );
            }
            StringComparison comparison = RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            try
            {
                foreach (
                    string sibling in Directory.EnumerateFileSystemEntries(
                        Path.GetDirectoryName(path)
                    )
                )
                {
                    string name = Path.GetFileName(sibling);
                    if (name.Length == filename.Length && name.EndsWith(suffix, comparison))
                    {
                        available = available.Replace(
                            name.Substring(0, 1),
                            string.Empty,
                            comparison
                        );
                        if (available.Length == 0)
                        {
                            throw new IOException("No compact staging name is available.");
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                // A write-only parent can still permit exclusive creation.
            }
            return available[bytes[0] % available.Length] + suffix;
        }

        // A hard link is also exclusive and covers volumes that reject the rename flag.
        private static bool TryRenameUnixWithoutOverwrite(
            string stagedPath,
            string destinationPath,
            bool isMac,
            out bool renamed
        )
        {
            int result;
            try
            {
                if (isMac)
                {
                    result = RenameExclusiveMac(stagedPath, destinationPath, MacRenameExclusive);
                }
                else
                {
                    result = RenameExclusiveLinux(
                        LinuxCurrentDirectory,
                        stagedPath,
                        LinuxCurrentDirectory,
                        destinationPath,
                        LinuxRenameNoReplace
                    );
                }
            }
            catch (EntryPointNotFoundException)
            {
                renamed = false;
                return false;
            }
            if (result == 0)
            {
                renamed = true;
                return true;
            }

            int error = Marshal.GetLastWin32Error();
            if (error == UnixNameAlreadyExists)
            {
                renamed = false;
                return true;
            }
            bool unavailable;
            if (isMac)
            {
                unavailable =
                    error
                        is MacOperationUnsupported
                            or MacOperationUnavailable
                            or MacOperationNotSupportedOnSocket;
            }
            else
            {
                unavailable = error is LinuxOperationUnavailable or LinuxOperationUnsupported;
            }

            if (unavailable || error is UnixOperationNotPermitted or UnixInvalidArgument)
            {
                renamed = false;
                return false;
            }
            throw new IOException(
                $"Could not publish '{destinationPath}' with an exclusive rename (OS error {error})."
            );
        }

        [DllImport("libc", EntryPoint = "link", ExactSpelling = true, SetLastError = true)]
        private static extern int CreateHardLinkLinux(string stagedPath, string destinationPath);

        [DllImport("libc", EntryPoint = "renameat2", ExactSpelling = true, SetLastError = true)]
        private static extern int RenameExclusiveLinux(
            int sourceDirectory,
            string stagedPath,
            int destinationDirectory,
            string destinationPath,
            uint flags
        );

        [DllImport(
            "libSystem.B.dylib",
            EntryPoint = "link",
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern int CreateHardLinkMac(string stagedPath, string destinationPath);

        [DllImport(
            "libSystem.B.dylib",
            EntryPoint = "renamex_np",
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern int RenameExclusiveMac(
            string stagedPath,
            string destinationPath,
            uint flags
        );

        private static Task<FileOperationResult<T>> ReadAsync<T>(
            string path,
            ReadFile<T> read,
            CancellationToken cancellationToken
        )
        {
            return FileOperationQueue.EnqueueWorker<T>(
                path,
                ResolveSource,
                cancellationToken,
                fullPath =>
                    () =>
                    {
                        if (!read(fullPath, out T value, out Exception error))
                        {
                            ExceptionDispatchInfo.Capture(error).Throw();
                        }
                        return value;
                    }
            );
        }

        private static string ResolveSource(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("A source path is required.", nameof(path));
            }
            return Path.GetFullPath(path);
        }

        private static async ValueTask<Exception> WriteStagedAsync(
            string path,
            string textContents,
            byte[] byteContents,
            CancellationToken cancellationToken
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return new ArgumentException("A destination path is required.", nameof(path));
            }

            SemaphoreLease gate;
            try
            {
                path = NormalizePath(path);
                gate = await EnterGateAsync(path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                return e;
            }

            string temporaryPath = path + TemporarySuffix;
            using (gate)
            {
                FileStream ownership = null;
                FileStream staging;
                string stagedPath;
                byte[] bytes;
                try
                {
                    bytes = byteContents
                        ?? (
                            textContents == null
                                ? Array.Empty<byte>()
                                : Utf8NoByteOrderMark.GetBytes(textContents)
                        );
                    EnsureDirectory(path);
                    if (
                        !TryOpenStagingOwnership(
                            temporaryPath,
                            out ownership,
                            out Exception ownershipError
                        )
                    )
                    {
                        return ownershipError;
                    }
                    staging = OpenUniqueStagingStream(path, true, out stagedPath);
                }
                catch (Exception e)
                {
                    ReleaseStagingOwnership(ownership);
                    return e;
                }

                try
                {
                    using (staging)
                    {
                        await staging
                            .WriteAsync(bytes, 0, bytes.Length, cancellationToken)
                            .ConfigureAwait(false);
                        DurableFileSync.FlushFileData(staging);
                    }

                    PublishStagedFile(stagedPath, path, cancellationToken);

                    return null;
                }
                catch (Exception e)
                {
                    DiscardStagedFile(stagedPath);
                    return e;
                }
                finally
                {
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        private static bool TryWriteByteRange(
            string path,
            byte[] bytes,
            int offset,
            int count,
            bool createOnly,
            out Exception error
        )
        {
            if (!TryNormalizePath(path, out path, out error))
            {
                return false;
            }

            string temporaryPath = path + TemporarySuffix;
            using (EnterGate(path))
            {
                return TryWriteStagedBytes(
                    path,
                    temporaryPath,
                    bytes,
                    offset,
                    count,
                    createOnly,
                    out error
                );
            }
        }

        private static bool TryWriteStagedBytes(
            string path,
            string temporaryPath,
            byte[] contents,
            int offset,
            int count,
            bool createOnly,
            out Exception error
        )
        {
            FileStream ownership = null;
            FileStream staging;
            string stagedPath;
            try
            {
                EnsureDirectory(path);
                if (!TryOpenStagingOwnership(temporaryPath, out ownership, out error))
                {
                    return false;
                }
                staging = OpenUniqueStagingStream(path, false, out stagedPath);
            }
            catch (Exception e)
            {
                ReleaseStagingOwnership(ownership);
                error = e;
                return false;
            }

            try
            {
                using (staging)
                {
                    staging.Write(contents, offset, count);
                    DurableFileSync.FlushFileData(staging);
                }

                if (createOnly)
                {
                    MoveStage(stagedPath, path);
                }
                else
                {
                    Swap(stagedPath, path);
                }

                error = null;
                return true;
            }
            catch (Exception e)
            {
                DiscardStagedFile(stagedPath);
                error = e;
                return false;
            }
            finally
            {
                ReleaseStagingOwnership(ownership);
            }
        }

        private static bool TryCompareExchangeBytesCore(
            string path,
            byte[] expected,
            byte[] replacement,
            bool requireExisting,
            bool syncParentDirectory,
            out bool exchanged,
            out Exception error
        )
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                exchanged = false;
                error = new ArgumentException("A destination path is required.", nameof(path));
                return false;
            }

            if (!TryNormalizePath(path, out path, out error))
            {
                exchanged = false;
                return false;
            }

            using (EnterGate(path))
            {
                string temporaryPath = path + TemporarySuffix;
                string stagedPath = null;
                FileStream ownership = null;
                bool ownsStaging = false;
                bool published = false;
                try
                {
                    if (expected == null && replacement != null && !syncParentDirectory)
                    {
                        EnsureDirectory(path);
                    }

                    if (
                        !TryOpenStagingOwnership(
                            temporaryPath,
                            out ownership,
                            out Exception lockError
                        )
                    )
                    {
                        if (
                            !requireExisting
                            && lockError is DirectoryNotFoundException
                            && (expected != null || replacement == null)
                        )
                        {
                            exchanged = expected == null;
                            error = null;
                            return true;
                        }

                        exchanged = false;
                        error = lockError;
                        return false;
                    }

                    (bool matches, IOException comparisonFailure) = CompareFileBytes(
                        path,
                        expected,
                        requireExisting
                    );
                    if (comparisonFailure != null)
                    {
                        exchanged = false;
                        error = comparisonFailure;
                        return false;
                    }

                    if (!matches)
                    {
                        exchanged = false;
                        error = null;
                        return true;
                    }

                    if (expected == null && replacement == null)
                    {
                        exchanged = true;
                        error = null;
                        return true;
                    }

                    using DurableFileSync directory = syncParentDirectory
                        ? OpenDirectoryForSync(path)
                        : null;
                    if (replacement == null)
                    {
                        if (directory == null)
                        {
                            File.Delete(path);
                        }
                        else
                        {
                            Exception deleteFailure = directory.Delete(path);
                            if (deleteFailure != null)
                            {
                                exchanged = false;
                                error = deleteFailure;
                                return false;
                            }
                        }

                        published = true;
                        directory?.Flush();
                        exchanged = true;
                        error = null;
                        return true;
                    }

                    bool create = expected == null;
                    using (FileStream stage = OpenUniqueStagingStream(path, false, out stagedPath))
                    {
                        ownsStaging = true;
                        stage.Write(replacement, 0, replacement.Length);
                        DurableFileSync.FlushFileData(stage);
                    }

                    if (create)
                    {
                        published = TryPublishStagedFileWithoutOverwrite(
                            stagedPath,
                            path,
                            out bool leavesStaged,
                            preferExclusiveRename: true
                        );
                        ownsStaging = leavesStaged;
                    }
                    else
                    {
                        Swap(stagedPath, path);
                        ownsStaging = false;
                        published = true;
                    }

                    if (published && directory != null)
                    {
                        if (ownsStaging)
                        {
                            DiscardStagedFile(stagedPath);
                            ownsStaging = false;
                        }

                        directory.Flush();
                    }

                    exchanged = published;
                    error = null;
                    return true;
                }
                catch (Exception failure)
                {
                    exchanged = published;
                    error = failure;
                    return false;
                }
                finally
                {
                    if (ownsStaging)
                    {
                        DiscardStagedFile(stagedPath);
                    }
                    ReleaseStagingOwnership(ownership);
                }
            }
        }

        // Isolate expected file-open failures from IL2CPP callers.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (bool Matches, IOException Failure) CompareFileBytes(
            string path,
            byte[] expected,
            bool requireExisting
        )
        {
            FileStream stream;
            try
            {
                FileAttributes attributes = File.GetAttributes(path);
                if (expected == null)
                {
                    return (false, null);
                }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return (
                        false,
                        new IOException($"Use the resolved file path in place of '{path}'.")
                    );
                }

                stream = OpenSourceStream(path, useAsync: false);
            }
            catch (IOException failure)
            {
                if (
                    !requireExisting
                    && failure is FileNotFoundException or DirectoryNotFoundException
                )
                {
                    return (expected == null, null);
                }

                return (false, failure);
            }

            using (stream)
            {
                if (stream.Length != expected.Length)
                {
                    return (false, null);
                }

                if (expected.Length == 0)
                {
                    return (stream.ReadByte() < 0, null);
                }

                using PooledArray<byte> lease = SystemArrayPool<byte>.Get(
                    Math.Min(expected.Length, DefaultBufferSize),
                    out byte[] buffer
                );
                int offset = 0;
                while (offset < expected.Length)
                {
                    int read = stream.Read(
                        buffer,
                        0,
                        Math.Min(expected.Length - offset, DefaultBufferSize)
                    );
                    if (
                        read == 0
                        || !buffer.AsSpan(0, read).SequenceEqual(expected.AsSpan(offset, read))
                    )
                    {
                        return (false, null);
                    }

                    offset += read;
                }

                return (stream.ReadByte() < 0, null);
            }
        }

        private static uint PlanSidecarMove(
            string sourcePath,
            string destinationPath,
            ReadOnlySpan<string> sidecarSuffixes,
            Span<(string Source, string Destination, bool Present, bool Moved)> moves,
            bool recovery
        )
        {
            string source = NormalizeMovePath(sourcePath, nameof(sourcePath));
            string destination = NormalizeMovePath(destinationPath, nameof(destinationPath));
            string sourceParent = Path.GetDirectoryName(source);
            string destinationParent = Path.GetDirectoryName(destination);
            bool canHoldFiles = !recovery || ReadMoveAttributes(sourceParent).HasValue;
            if (canHoldFiles)
            {
                RequireUnaliasedDirectory(sourceParent);
            }
            // Recovery checks the destination directory later, once it has found a file to move.
            if (
                !recovery
                && !string.Equals(sourceParent, destinationParent, StringComparison.Ordinal)
            )
            {
                RequireUnaliasedDirectory(destinationParent);
            }

            moves[0] = (source, destination, false, false);
            int next = 1;
            foreach (string suffix in sidecarSuffixes)
            {
                if (
                    string.IsNullOrWhiteSpace(suffix)
                    || 0 <= suffix.IndexOf('/')
                    || 0 <= suffix.IndexOf('\\')
                    || 0 <= suffix.IndexOfAny(InvalidSidecarCharacters)
                )
                {
                    throw new ArgumentException(
                        "A sidecar suffix must extend the filename.",
                        nameof(sidecarSuffixes)
                    );
                }

                moves[next] = (
                    NormalizeMovePath(source + suffix, nameof(sidecarSuffixes)),
                    NormalizeMovePath(destination + suffix, nameof(sidecarSuffixes)),
                    false,
                    false
                );
                ++next;
            }

            int pathCount = checked(moves.Length * 2);
            using PooledArray<string> pathLease = SystemArrayPool<string>.Get(
                pathCount,
                out string[] paths
            );
            next = 0;
            uint gateMask = 0;
            foreach ((string from, string to, bool _, bool _) in moves)
            {
                paths[next++] = from;
                paths[next++] = to;
                gateMask |= (1u << GateIndexFor(from)) | (1u << GateIndexFor(to));
            }

            Array.Sort(paths, 0, pathCount, StringComparer.OrdinalIgnoreCase);
            for (int index = 1; index < pathCount; ++index)
            {
                if (
                    string.Equals(
                        paths[index - 1],
                        paths[index],
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw new ArgumentException(
                        "A file or sidecar appears more than once in the move."
                    );
                }
            }

            for (int index = 0; index < pathCount; ++index)
            {
                string ownershipPath = GetOwnershipPath(paths[index] + TemporarySuffix);
                if (
                    0
                    <= Array.BinarySearch(
                        paths,
                        0,
                        pathCount,
                        ownershipPath,
                        StringComparer.OrdinalIgnoreCase
                    )
                )
                {
                    throw new ArgumentException(
                        "A group member conflicts with a writer lock path."
                    );
                }
            }

            return canHoldFiles ? gateMask : 0;
        }

        private static string NormalizeMovePath(string path, string parameter)
        {
            string fullPath = Path.GetFullPath(path);
            string filename = Path.GetFileName(fullPath);
            if (
                string.IsNullOrWhiteSpace(filename)
                || (
                    Path.DirectorySeparatorChar == '\\'
                    && (
                        filename.EndsWith(".", StringComparison.Ordinal)
                        || filename.EndsWith(" ", StringComparison.Ordinal)
                    )
                )
            )
            {
                throw new ArgumentException(
                    "The move requires an unambiguous filename.",
                    parameter
                );
            }

            return fullPath;
        }

        private static void RequireUnaliasedDirectory(string parent)
        {
            for (string directory = parent; !string.IsNullOrWhiteSpace(directory); )
            {
                string ancestor = Path.GetDirectoryName(directory);
                if (ancestor == null)
                {
                    break;
                }

                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException(
                        $"Use the resolved directory path in place of '{directory}'."
                    );
                }

                directory = ancestor;
            }
        }

        private static Exception MoveSidecarGroup(
            Span<(string Source, string Destination, bool Present, bool Moved)> moves,
            uint gateMask,
            Action<string, string> moveFile,
            bool recovery
        )
        {
            using PooledArray<SemaphoreLease> gateLease = SystemArrayPool<SemaphoreLease>.Get(
                GateCount,
                out SemaphoreLease[] heldGates
            );
            using PooledArray<FileStream> ownershipLease = SystemArrayPool<FileStream>.Get(
                checked(moves.Length * 2),
                out FileStream[] heldOwnership
            );
            int ownershipCount = 0;
            int heldCount = 0;
            try
            {
                // Acquire each bucket once, in the same order for every move group.
                for (int index = 0; index < GateCount; ++index)
                {
                    if ((gateMask & (1u << index)) != 0)
                    {
                        heldGates[heldCount] = Gates[index].Acquire();
                        ++heldCount;
                    }
                }

                foreach ((string source, string destination, bool _, bool _) in moves)
                {
                    HoldMoveOwnership(source, heldOwnership, ref ownershipCount);
                    if (!recovery)
                    {
                        HoldMoveOwnership(destination, heldOwnership, ref ownershipCount);
                    }
                }

                if (!recovery)
                {
                    ValidateSidecarMoveEntries(moves);
                }
                else if (!TryPrepareRecoveryMoves(moves, heldOwnership, ref ownershipCount))
                {
                    return null;
                }
                foreach (
                    ref (string Source, string Destination, bool Present, bool Moved) move in moves
                )
                {
                    if (move.Present)
                    {
                        moveFile(move.Source, move.Destination);
                        move.Moved = true;
                    }
                }

                return null;
            }
            catch (Exception failure)
            {
                return recovery
                    ? RestoreRecoveryGroup(moves, moveFile, failure)
                    : RestoreSidecarMoves(moves, moveFile, failure);
            }
            finally
            {
                for (int index = ownershipCount - 1; 0 <= index; --index)
                {
                    ReleaseStagingOwnership(heldOwnership[index]);
                }
                for (int index = heldCount - 1; 0 <= index; --index)
                {
                    heldGates[index].Dispose();
                }
            }
        }

        private static void HoldMoveOwnership(string path, FileStream[] held, ref int count)
        {
            held[count] = DurableFileOwnershipStream.Acquire(
                GetOwnershipPath(path + TemporarySuffix)
            );
            ++count;
        }

        private static void ValidateSidecarMoveEntries(
            Span<(string Source, string Destination, bool Present, bool Moved)> moves
        )
        {
            int count = moves.Length;
            for (int index = 0; index < count; ++index)
            {
                ref (string Source, string Destination, bool Present, bool Moved) move = ref moves[
                    index
                ];
                move.Present = IsMovableFile(move.Source);
                if (!move.Present && index == 0)
                {
                    throw new FileNotFoundException(
                        "The file to move does not exist.",
                        move.Source
                    );
                }

                RequireFreeMoveDestination(move.Destination);
            }
        }

        /// <summary>Checks and locks the recovery names, or returns false when the group has no files.</summary>
        private static bool TryPrepareRecoveryMoves(
            Span<(string Source, string Destination, bool Present, bool Moved)> moves,
            FileStream[] heldOwnership,
            ref int ownershipCount
        )
        {
            bool hasFiles = false;
            foreach (
                ref (string Source, string Destination, bool Present, bool Moved) move in moves
            )
            {
                move.Present = IsMovableFile(move.Source);
                hasFiles = hasFiles || move.Present;
            }
            if (!hasFiles)
            {
                return false;
            }

            RequireUnaliasedDirectory(Path.GetDirectoryName(moves[0].Destination));
            foreach ((string _, string destination, bool _, bool _) in moves)
            {
                HoldMoveOwnership(destination, heldOwnership, ref ownershipCount);
            }
            foreach ((string _, string destination, bool _, bool _) in moves)
            {
                RequireFreeMoveDestination(destination);
            }

            return true;
        }

        private static bool IsMovableFile(string path)
        {
            FileAttributes? attributes = ReadMoveAttributes(path);
            if (attributes.HasValue && (attributes.Value & FileAttributes.Directory) != 0)
            {
                throw new IOException($"Cannot move a directory as a file: '{path}'.");
            }

            return attributes.HasValue;
        }

        private static void RequireFreeMoveDestination(string path)
        {
            if (ReadMoveAttributes(path).HasValue)
            {
                throw new IOException($"The destination already exists at '{path}'.");
            }
        }

#if DURABLE_FILE_WINDOWS_BACKUP_CLEANUP
        [DllImport(
            "kernel32.dll",
            EntryPoint = "MoveFileExW",
            CharSet = CharSet.Unicode,
            ExactSpelling = true,
            SetLastError = true
        )]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileExWindows(string source, string destination, uint flags);
#endif

        private static FileAttributes? ReadMoveAttributes(string path)
        {
            try
            {
                return File.GetAttributes(path);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }

        private static Exception RestoreSidecarMoves(
            ReadOnlySpan<(string Source, string Destination, bool Present, bool Moved)> moves,
            Action<string, string> moveFile,
            Exception failure
        )
        {
            List<Exception> failures = null;
            for (int index = moves.Length - 1; 0 <= index; --index)
            {
                (string source, string destination, bool _, bool moved) = moves[index];
                if (!moved)
                {
                    continue;
                }

                try
                {
                    moveFile(destination, source);
                }
                catch (Exception restoreFailure)
                {
                    failures ??= new List<Exception> { failure };
                    failures.Add(
                        new IOException(
                            $"Could not restore '{source}' from '{destination}'.",
                            restoreFailure
                        )
                    );
                }
            }

            return failures == null
                ? failure
                : new AggregateException(
                    "The move failed and some files could not be restored.",
                    failures
                );
        }

        /// <summary>Puts a whole recovery group back, or returns what it can to the recovery names.</summary>
        private static Exception RestoreRecoveryGroup(
            Span<(string Source, string Destination, bool Present, bool Moved)> moves,
            Action<string, string> moveFile,
            Exception failure
        )
        {
            int end = moves.Length;
            while (0 < end && !moves[end - 1].Moved)
            {
                --end;
            }
            if (end == 0)
            {
                return failure;
            }

            List<Exception> failures = new() { failure };
            AddUnavailableOriginals(moves, failures);
            int restored = end;
            for (int index = end - 1; 0 < index && failures.Count == 1; --index)
            {
                if (
                    moves[index].Moved
                    && TryRollBackMember(ref moves[index], moveFile, forward: false, failures)
                )
                {
                    restored = index;
                }
            }

            // The save returns last, so look again for a journal that appeared in the meantime.
            if (failures.Count == 1)
            {
                AddUnavailableOriginals(moves, failures);
            }
            if (
                failures.Count == 1
                && (
                    !moves[0].Moved
                    || TryRollBackMember(ref moves[0], moveFile, forward: false, failures)
                )
            )
            {
                return failure;
            }

            for (int index = restored; index < end; ++index)
            {
                if (moves[index].Present && !moves[index].Moved)
                {
                    TryRollBackMember(ref moves[index], moveFile, forward: true, failures);
                }
            }

            return new AggregateException(
                "The recovery move failed and the group could not return to its original names.",
                failures
            );
        }

        /// <summary>Records each original name that should be free but is taken or cannot be checked.</summary>
        private static void AddUnavailableOriginals(
            ReadOnlySpan<(string Source, string Destination, bool Present, bool Moved)> moves,
            List<Exception> failures
        )
        {
            foreach ((string source, string _, bool present, bool moved) in moves)
            {
                if (present && !moved)
                {
                    continue;
                }

                try
                {
                    if (ReadMoveAttributes(source).HasValue)
                    {
                        failures.Add(new IOException($"Another file now exists at '{source}'."));
                    }
                }
                catch (Exception checkFailure)
                {
                    failures.Add(
                        new IOException($"Could not check for a file at '{source}'.", checkFailure)
                    );
                }
            }
        }

        private static bool TryRollBackMember(
            ref (string Source, string Destination, bool Present, bool Moved) move,
            Action<string, string> moveFile,
            bool forward,
            List<Exception> failures
        )
        {
            string from = forward ? move.Source : move.Destination;
            string to = forward ? move.Destination : move.Source;
            try
            {
                moveFile(from, to);
                move.Moved = forward;
                return true;
            }
            catch (Exception rollbackFailure)
            {
                failures.Add(
                    new IOException(
                        $"Could not move '{from}' to '{to}' during rollback.",
                        rollbackFailure
                    )
                );
                return false;
            }
        }

        private static DurableFileRecoveryMove DescribeRecoveryMove(
            ReadOnlySpan<(string Source, string Destination, bool Present, bool Moved)> moves,
            bool failed
        )
        {
            int movedCount = 0;
            foreach ((string _, string _, bool _, bool moved) in moves)
            {
                if (moved)
                {
                    ++movedCount;
                }
            }
            if (!failed || movedCount == 0)
            {
                return new DurableFileRecoveryMove(movedCount, !failed && movedCount == 0);
            }

            string[] displaced = new string[movedCount];
            int next = 0;
            foreach ((string _, string destination, bool _, bool moved) in moves)
            {
                if (moved)
                {
                    displaced[next] = destination;
                    ++next;
                }
            }

            return new DurableFileRecoveryMove(movedCount, false, displaced);
        }

        private static Exception NormalizeCopyPaths(
            ref string sourcePath,
            ref string destinationPath
        )
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                return new ArgumentException("A source path is required.", nameof(sourcePath));
            }

            if (string.IsNullOrWhiteSpace(destinationPath))
            {
                return new ArgumentException(
                    "A destination path is required.",
                    nameof(destinationPath)
                );
            }

            try
            {
                if (
                    Path.IsPathFullyQualified(sourcePath)
                    && Path.IsPathFullyQualified(destinationPath)
                )
                {
                    sourcePath = NormalizePath(sourcePath);
                    destinationPath = NormalizePath(destinationPath);
                }
                else
                {
                    string basePath = Environment.CurrentDirectory;
                    sourcePath = NormalizePath(Path.GetFullPath(sourcePath, basePath));
                    destinationPath = NormalizePath(Path.GetFullPath(destinationPath, basePath));
                }

                return null;
            }
            catch (Exception failure)
            {
                return failure;
            }
        }

        private static bool TryReadExistingText(
            string path,
            out bool exists,
            out string contents,
            out Exception error
        )
        {
            bool present;
            try
            {
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    exists = false;
                    contents = string.Empty;
                    error = new IOException($"Use the resolved file path in place of '{path}'.");
                    return false;
                }
                present = true;
            }
            catch (FileNotFoundException)
            {
                exists = false;
                contents = string.Empty;
                error = null;
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                exists = false;
                contents = string.Empty;
                error = null;
                return true;
            }
            catch (Exception failure)
            {
                exists = false;
                contents = string.Empty;
                error = failure;
                return false;
            }

            try
            {
                using FileStream source = OpenSourceStream(path, useAsync: false);
                using StreamReader reader = new(source);
                string current = reader.ReadToEnd();
                exists = present;
                contents = current;
                error = null;
                return true;
            }
            catch (FileNotFoundException)
            {
                exists = false;
                contents = string.Empty;
                error = null;
                return true;
            }
            catch (Exception failure)
            {
                exists = present;
                contents = string.Empty;
                error = failure;
                return false;
            }
        }

        private static bool TryNormalizePath(
            string path,
            out string normalized,
            out Exception error
        )
        {
            try
            {
                normalized = NormalizePath(path);
                error = null;
                return true;
            }
            catch (Exception failure)
            {
                normalized = null;
                error = failure;
                return false;
            }
        }

        private static string NormalizePath(string path)
        {
            string normalized = Path.GetFullPath(path);
            if (Path.DirectorySeparatorChar == '\\')
            {
                string filename = Path.GetFileName(normalized);
                if (
                    filename.EndsWith(".", StringComparison.Ordinal)
                    || filename.EndsWith(" ", StringComparison.Ordinal)
                )
                {
                    throw new ArgumentException("Use an unambiguous filename.", nameof(path));
                }
            }

            return normalized;
        }

        private static SemaphoreSlim[] CreateGates()
        {
            SemaphoreSlim[] gates = new SemaphoreSlim[GateCount];
            int gatesLength = gates.Length;
            for (int i = 0; i < gatesLength; ++i)
            {
                gates[i] = new SemaphoreSlim(1, 1);
            }

            return gates;
        }

        private static SemaphoreLease EnterGate(string path)
        {
            return GateFor(path).Acquire();
        }

        private static ValueTask<SemaphoreLease> EnterGateAsync(
            string path,
            CancellationToken cancellationToken
        )
        {
            return GateFor(path).AcquireAsync(cancellationToken);
        }

        private static SemaphoreSlim GateFor(string path)
        {
            return Gates[GateIndexFor(path)];
        }

        private static int GateIndexFor(string path)
        {
            int hash = StringComparer.OrdinalIgnoreCase.GetHashCode(path);
            return hash.PositiveMod(GateCount);
        }

        private static bool TryReadEncoded<T>(
            string path,
            Encoding encoding,
            Func<StreamReader, T> decode,
            out T contents,
            out Exception error
        )
            where T : class
        {
            if (encoding == null)
            {
                contents = null;
                error = new ArgumentNullException(nameof(encoding));
                return false;
            }
            if (!TryReadAllBytes(path, out PooledArray<byte> bytes, out Exception readFailure))
            {
                contents = null;
                error = readFailure;
                return false;
            }

            try
            {
                using (bytes)
                {
                    contents = DecodeSnapshot(bytes, encoding, decode);
                    error = null;
                    return true;
                }
            }
            catch (Exception failure)
            {
                contents = null;
                error = failure;
                return false;
            }
        }

        private static (int Length, Exception Failure) ReadFileSnapshot(
            string path,
            ArrayPool<byte> pool,
            ref byte[] buffer
        )
        {
            path = NormalizePath(path);
            using (EnterGate(path))
            {
                using FileStream stream = OpenReadSnapshot(path, useAsync: false);
                long fileLength = stream.Length;
                if (int.MaxValue < fileLength)
                {
                    return (0, new IOException("The file is too large for a byte array."));
                }

                int length = (int)fileLength;
                if (0 < length)
                {
                    buffer = pool == null ? new byte[length] : pool.Rent(length);
                }
                Exception failure = ReadSnapshotBytes(stream, buffer, length);
                return (length, failure);
            }
        }

        private static Exception ReadSnapshotBytes(FileStream stream, byte[] buffer, int length)
        {
            int offset = 0;
            while (offset < length)
            {
                int read = stream.Read(buffer, offset, length - offset);
                if (read == 0)
                {
                    return new EndOfStreamException("The file ended before its original length.");
                }
                offset += read;
            }
            int nextByte = stream.ReadByte();
            return 0 <= nextByte ? new IOException("The file grew while it was being read.") : null;
        }

        private static FileStream OpenCopySourceStream(
            string sourcePath,
            string destinationPath,
            bool useAsync
        )
        {
            FileStream source = OpenReadSnapshot(sourcePath, useAsync);
            try
            {
                EnsureDirectory(destinationPath);
                return source;
            }
            catch
            {
                source.Dispose();
                throw;
            }
        }

        private static FileStream OpenSourceStream(string sourcePath, bool useAsync)
        {
            return DurableFileOwnershipStream.OpenRegularSource(
                sourcePath,
                DefaultBufferSize,
                useAsync
            );
        }

        private static void ReleaseStagingOwnership(FileStream ownership)
        {
            ReleaseFileStream(ownership);
        }

        private static void ReleaseFileStream(FileStream stream)
        {
            try
            {
                stream?.Dispose();
            }
            catch (Exception)
            {
                // A close failure must not escape a Try API or mask its original file error.
            }
        }

        private static FileStream OpenAppendStream(string path, bool useAsync)
        {
            // FileShare.Read rejects other writers so cross-process appends fail rather than overwrite records.
            return DurableFileOwnershipStream.OpenWriter(
                path,
                FileMode.Append,
                DefaultBufferSize,
                useAsync
            );
        }

        private static void EnsureDirectory(string path)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        private static void Replace(string temporaryPath, string path)
        {
            string backupPath = null;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                // ReplaceFileW can remove the destination on error 1176 when no backup is requested.
                path = Path.GetFullPath(path);
                string directory = Path.GetDirectoryName(path) ?? string.Empty;
                string backupName = $".{Guid.NewGuid():N}.bak";
                backupPath = GetWindowsNativePath(Path.Combine(directory, backupName));
            }

            try
            {
#if DURABLE_FILE_WINDOWS_BACKUP_CLEANUP
                if (backupPath != null)
                {
                    DurableFileWindowsBackup.ReplaceOnce(temporaryPath, path, backupPath);
                    return;
                }
#endif
                File.Replace(temporaryPath, path, backupPath);
                if (backupPath != null)
                {
                    DiscardStagedFile(backupPath);
                }
            }
            catch (IOException failure)
                when (backupPath != null
                    && failure.HResult == UnableToMoveReplacementAfterBackupHResult
                )
            {
                try
                {
                    File.Move(backupPath, path);
                }
                catch (Exception restoreFailure)
                {
                    AggregateException details = new(failure, restoreFailure);
                    throw new IOException(
                        $"Could not restore the previous file from '{backupPath}'.",
                        details
                    );
                }
                throw;
            }
            catch (FileNotFoundException)
            {
                MoveStage(temporaryPath, path);
            }
        }
    }
}
