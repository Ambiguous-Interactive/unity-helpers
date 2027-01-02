// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using DirectoryIdentity = System.ValueTuple<ulong, ulong, ulong>;
    using FileContents = System.Collections.Generic.Dictionary<string, byte[]>;

    /// <summary>Captures one consistent set of small files for a conditional replacement.</summary>
    /// <remarks>
    /// All readers and writers must cooperate in a stable, private application directory.
    /// Restrict access to the directory and its new files. Replacement and rollback preserve
    /// contents without guaranteeing per-file permissions or other metadata. Direct access
    /// can see intermediate states. Synchronous calls can wait for another owner.
    /// Use the Async methods from a frame callback. They report
    /// <see cref="PlatformNotSupportedException"/> on Web players and SINGLE_THREADED builds.
    /// Require local desktop storage with supported flush operations. On Linux the caller
    /// must verify that the storage is local. Recovery covers process interruption.
    /// Physical power loss remains unverified.
    /// Keep inputs stable until the method returns. Async methods capture inputs before
    /// returning a task. Snapshots can be shared.
    /// </remarks>
    public sealed class DurableFileSet
    {
        /// <summary>Gets the version to keep for a later update without retaining the file contents.</summary>
        public DurableFileSetVersion Version { get; }

        private readonly FileContents _contents;

        private DurableFileSet(DurableFileSetVersion version, FileContents contents)
        {
            Version = version;
            _contents = contents;
        }

        /// <summary>Recovers the directory and reads all selected files on a worker.</summary>
        /// <param name="directory">An existing directory reserved for participating callers.</param>
        /// <param name="names">One to 64 distinct portable file names, copied before queueing.</param>
        /// <param name="maximumBytes">Maximum total payload bytes per generation.</param>
        /// <param name="cancellationToken">Checked before queueing and when the worker starts.</param>
        /// <returns>The complete snapshot or an error. Missing files are valid.</returns>
        /// <remarks>The recovery and storage rules of <see cref="TryRead"/> apply.</remarks>
        public static Task<FileOperationResult<DurableFileSet>> ReadAsync(
            string directory,
            IReadOnlyList<string> names,
            int maximumBytes,
            CancellationToken cancellationToken = default
        )
        {
            return FileOperationQueue.EnqueueWorker<DurableFileSet>(
                directory,
                DurableFileSetVersion.ResolveRoot,
                cancellationToken,
                root =>
                {
                    // Capture only the limit and the copy, so queued reads release the caller's list.
                    int limit = maximumBytes;
                    string[] selection = CaptureNames(names, limit);
                    return () =>
                    {
                        DurableFileSetVersion version = Capture(
                            root,
                            selection,
                            limit,
                            true,
                            out FileContents contents
                        );
                        return new DurableFileSet(version, contents);
                    };
                }
            );
        }

        /// <summary>Recovers and captures a version on a worker without retaining payloads.</summary>
        /// <param name="directory">An existing directory reserved for participating callers.</param>
        /// <param name="names">One to 64 distinct portable file names, copied before queueing.</param>
        /// <param name="maximumBytes">Maximum total payload bytes per generation.</param>
        /// <param name="cancellationToken">Checked before queueing and when the worker starts.</param>
        /// <returns>The selected version or an error. Missing files are valid.</returns>
        /// <remarks>Capture before preparing changes. Reuse <see cref="Version"/> after a full read.</remarks>
        public static Task<FileOperationResult<DurableFileSetVersion>> ReadVersionAsync(
            string directory,
            IReadOnlyList<string> names,
            int maximumBytes,
            CancellationToken cancellationToken = default
        )
        {
            return FileOperationQueue.EnqueueWorker<DurableFileSetVersion>(
                directory,
                DurableFileSetVersion.ResolveRoot,
                cancellationToken,
                root =>
                {
                    // Capture only the limit and the copy, so queued reads release the caller's list.
                    int limit = maximumBytes;
                    string[] selection = CaptureNames(names, limit);
                    return () => Capture(root, selection, limit, false, out _);
                }
            );
        }

        /// <summary>Synchronously recovers and reads the selection. Prefer <see cref="ReadAsync"/> on the main thread.</summary>
        /// <param name="directory">An existing directory reserved for participating callers.</param>
        /// <param name="names">One to 64 distinct portable file names without paths.</param>
        /// <param name="maximumBytes">Maximum total payload bytes per generation, including replacements.</param>
        /// <param name="snapshot">The complete selection on success, otherwise null.</param>
        /// <param name="error">The failure on error, otherwise null.</param>
        /// <returns>True only after recovery and all reads succeed. Missing files are valid.</returns>
        /// <remarks>
        /// A read can restore a prior generation, even when it exceeds <paramref name="maximumBytes"/>.
        /// The limit bounds the selected payloads in memory. Recovery streams the prior journal
        /// separately and needs disk space. The journal and lock entries belong to this protocol.
        /// On failure preserve the directory and retry this method after addressing the error.
        /// </remarks>
        public static bool TryRead(
            string directory,
            IReadOnlyList<string> names,
            int maximumBytes,
            out DurableFileSet snapshot,
            out Exception error
        )
        {
            if (
                !TryCapture(
                    directory,
                    names,
                    maximumBytes,
                    true,
                    out DurableFileSetVersion version,
                    out FileContents contents,
                    out error
                )
            )
            {
                snapshot = null;
                return false;
            }
            snapshot = new DurableFileSet(version, contents);
            return true;
        }

        /// <summary>Synchronously recovers and streams a version. Prefer <see cref="ReadVersionAsync"/> on the main thread.</summary>
        /// <param name="directory">An existing directory reserved for participating callers.</param>
        /// <param name="names">One to 64 distinct portable file names without paths.</param>
        /// <param name="maximumBytes">Maximum total payload bytes per generation.</param>
        /// <param name="version">The selected version on success, otherwise null.</param>
        /// <param name="error">The failure on error, otherwise null.</param>
        /// <returns>True only after recovery and all reads succeed. Missing files are valid.</returns>
        /// <remarks>Capture before preparing changes. Reuse <see cref="Version"/> if you already read the files.</remarks>
        public static bool TryReadVersion(
            string directory,
            IReadOnlyList<string> names,
            int maximumBytes,
            out DurableFileSetVersion version,
            out Exception error
        )
        {
            return TryCapture(directory, names, maximumBytes, false, out version, out _, out error);
        }

        private static bool TryCapture(
            string directory,
            IReadOnlyList<string> names,
            int maximumBytes,
            bool readContents,
            out DurableFileSetVersion version,
            out FileContents contents,
            out Exception error
        )
        {
            try
            {
                string root = DurableFileSetVersion.ResolveRoot(directory);
                string[] selection = CaptureNames(names, maximumBytes);
                version = Capture(root, selection, maximumBytes, readContents, out contents);
                error = null;
                return true;
            }
            catch (Exception failure)
            {
                version = null;
                contents = null;
                error = failure;
                return false;
            }
        }

        private static DurableFileSetVersion Capture(
            string root,
            string[] selection,
            int maximumBytes,
            bool readContents,
            out FileContents contents
        )
        {
            Dictionary<string, (int Length, string Digest)> files = new(
                selection.Length,
                StringComparer.Ordinal
            );
            FileContents captured = null;
            if (readContents)
            {
                captured = new FileContents(selection.Length, StringComparer.Ordinal);
            }
            DirectoryIdentity identity;
            using (DurableFileJournal journal = DurableFileJournal.Open(root))
            {
                journal.Complete();
                identity = journal.Identity;
                int remaining = maximumBytes;
                foreach (string name in selection)
                {
                    (int length, string digest) = journal.ReadVersion(
                        name,
                        remaining,
                        readContents,
                        out byte[] bytes
                    );
                    files.Add(name, (length, digest));
                    captured?.Add(name, bytes);
                    if (0 < length)
                    {
                        remaining -= length;
                    }
                }
            }

            DurableFileSetVersion version = new(root, identity, maximumBytes, files);
            contents = captured;
            return version;
        }

        private static string[] CaptureNames(IReadOnlyList<string> names, int maximumBytes)
        {
            if (maximumBytes < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumBytes));
            }
            int count = names?.Count ?? 0;
            if (count is < 1 or > DurableFileJournal.MaximumFiles)
            {
                throw new ArgumentException("Supply a bounded file set.", nameof(names));
            }
            string[] selection = new string[count];
            HashSet<string> unique = new(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < count; ++index)
            {
                string name = names[index];
                if (!DurableFileJournal.ValidName(name) || !unique.Add(name))
                {
                    throw new ArgumentException(
                        "Supply distinct portable file names.",
                        nameof(names)
                    );
                }
                selection[index] = name;
            }
            return selection;
        }

        /// <summary>Copies one selected file without accessing the directory again.</summary>
        /// <param name="name">The exact file name supplied to <see cref="TryRead"/>.</param>
        /// <param name="bytes">An owned copy, or null for a missing or unselected file.</param>
        /// <returns>True for a selected name, including when its file was missing.</returns>
        public bool TryGetBytes(string name, out byte[] bytes)
        {
            if (name == null || !_contents.TryGetValue(name, out byte[] value))
            {
                bytes = null;
                return false;
            }
            bytes = value == null ? null : (byte[])value.Clone();
            return true;
        }

        /// <summary>Replaces the selected files on a worker if the version still matches.</summary>
        /// <param name="directory">The same directory and path spelling used for the read.</param>
        /// <param name="replacements">One array per selected name. Contents are copied before queueing.</param>
        /// <param name="cancellationToken">Checked before queueing and when the worker starts.</param>
        /// <returns>The outcome and any warning or error. A committed exchange can carry a warning.</returns>
        /// <remarks>
        /// A cancelled request reports <see cref="DurableFileSetOutcome.Rejected"/> and
        /// <see cref="OperationCanceledException"/>. Once the worker starts the exchange, await its
        /// actual result. Reopen before further changes. Never blindly replay an uncertain result.
        /// </remarks>
        public Task<(DurableFileSetOutcome Outcome, Exception Error)> CompareExchangeAsync(
            string directory,
            IReadOnlyDictionary<string, byte[]> replacements,
            CancellationToken cancellationToken = default
        )
        {
            return Version.CompareExchangeAsync(directory, replacements, cancellationToken);
        }

        /// <summary>Synchronously replaces a matching snapshot. Prefer <see cref="CompareExchangeAsync"/> on the main thread.</summary>
        /// <param name="directory">The same directory and path spelling supplied to <see cref="TryRead"/>.</param>
        /// <param name="replacements">One non-null byte array for each exact selected name.</param>
        /// <param name="error">Report any failure or warning, including on commit or conflict.</param>
        /// <returns>The exchange outcome. Use this value to decide whether the update committed.</returns>
        /// <remarks>
        /// Comparison uses presence and content. Identical replacements are indistinguishable.
        /// Recovery can verify a commit even when flushing its directory failed. A warning
        /// does not reverse a commit. Read a fresh snapshot before further changes.
        /// Never blindly replay an uncertain result.
        /// </remarks>
        public DurableFileSetOutcome CompareExchange(
            string directory,
            IReadOnlyDictionary<string, byte[]> replacements,
            out Exception error
        )
        {
            return Version.CompareExchange(directory, replacements, out error);
        }
    }
}
