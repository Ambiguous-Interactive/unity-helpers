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

    /// <summary>Records the names, presence, lengths and digests of a set of files.</summary>
    /// <remarks>
    /// Capture this version before preparing an update. It retains no payload bytes.
    /// Versions are immutable and can be shared. The directory, storage and participation
    /// requirements of <see cref="DurableFileSet"/> apply to every operation.
    /// </remarks>
    public sealed class DurableFileSetVersion
    {
        private readonly string _root;
        private readonly DirectoryIdentity _identity;
        private readonly int _maximumBytes;
        private readonly Dictionary<string, (int Length, string Digest)> _files;

        internal DurableFileSetVersion(
            string root,
            DirectoryIdentity identity,
            int maximumBytes,
            Dictionary<string, (int Length, string Digest)> files
        )
        {
            _root = root;
            _identity = identity;
            _maximumBytes = maximumBytes;
            _files = files;
        }

        internal static string ResolveRoot(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Supply a file set directory.", nameof(directory));
            }
            return Path.GetFullPath(directory);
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
            return FileOperationQueue.EnqueueWorker(
                directory,
                ResolveRoot,
                cancellationToken,
                Prepare,
                static (result, error) =>
                    error == null ? result : (DurableFileSetOutcome.Rejected, error)
            );

            Func<(DurableFileSetOutcome, Exception)> Prepare(string root)
            {
                if (!string.Equals(_root, root, StringComparison.Ordinal))
                {
                    return static () => (DurableFileSetOutcome.Conflict, null);
                }
                // Keep the version and the copy without rooting the caller's buffers in this closure.
                DurableFileSetVersion version = this;
                Dictionary<string, ArraySegment<byte>> updates = CaptureReplacements(replacements);
                byte[] copy = CopyReplacements(updates);
                return () =>
                {
                    try
                    {
                        return version.Exchange(updates);
                    }
                    finally
                    {
                        // A request that never runs leaves its copy to the garbage collector.
                        DurableFileJournal.PayloadPool.Return(copy);
                    }
                };
            }
        }

        /// <summary>Synchronously replaces a matching version. Prefer <see cref="CompareExchangeAsync"/> on the main thread.</summary>
        /// <param name="directory">The same directory and path spelling supplied to <see cref="DurableFileSet.TryRead"/> or <see cref="DurableFileSet.TryReadVersion"/>.</param>
        /// <param name="replacements">One non-null array per selected name. Keep the arrays stable until this call returns.</param>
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
            Dictionary<string, ArraySegment<byte>> updates;
            try
            {
                string root = ResolveRoot(directory);
                if (!string.Equals(_root, root, StringComparison.Ordinal))
                {
                    error = null;
                    return DurableFileSetOutcome.Conflict;
                }

                updates = CaptureReplacements(replacements);
            }
            catch (Exception failure)
            {
                error = failure;
                return DurableFileSetOutcome.Rejected;
            }

            (DurableFileSetOutcome outcome, Exception problem) = Exchange(updates);
            error = problem;
            return outcome;
        }

        private (DurableFileSetOutcome Outcome, Exception Error) Exchange(
            Dictionary<string, ArraySegment<byte>> updates
        )
        {
            DurableFileSetOutcome outcome = DurableFileSetOutcome.RecoveryRequired;
            Exception problem = null;
            try
            {
                using DurableFileJournal journal = DurableFileJournal.Open(_root, _identity);
                if (journal == null)
                {
                    return (DurableFileSetOutcome.Conflict, null);
                }

                journal.Complete();
                (outcome, problem) = journal.CompareExchange(_files, updates);
            }
            catch (Exception failure)
            {
                problem = problem == null ? failure : new AggregateException(problem, failure);
            }

            return (outcome, problem);
        }

        private byte[] CopyReplacements(Dictionary<string, ArraySegment<byte>> updates)
        {
            int length = 0;
            foreach (KeyValuePair<string, ArraySegment<byte>> entry in updates)
            {
                length += entry.Value.Count;
            }

            byte[] copy = DurableFileJournal.PayloadPool.Rent(length);
            int offset = 0;
            foreach (string name in _files.Keys)
            {
                if (updates.TryGetValue(name, out ArraySegment<byte> value))
                {
                    Buffer.BlockCopy(value.Array, value.Offset, copy, offset, value.Count);
                    updates[name] = new ArraySegment<byte>(copy, offset, value.Count);
                    offset += value.Count;
                }
            }
            return copy;
        }

        private Dictionary<string, ArraySegment<byte>> CaptureReplacements(
            IReadOnlyDictionary<string, byte[]> replacements
        )
        {
            if (replacements == null || replacements.Count != _files.Count)
            {
                throw new ArgumentException(
                    "Supply one replacement per selected file.",
                    nameof(replacements)
                );
            }
            int remaining = _maximumBytes;
            Dictionary<string, ArraySegment<byte>> updates = new(
                _files.Count,
                StringComparer.Ordinal
            );
            foreach (KeyValuePair<string, byte[]> entry in replacements)
            {
                byte[] value = entry.Value;
                if (
                    value == null
                    || remaining < value.Length
                    || !_files.ContainsKey(entry.Key)
                    || updates.ContainsKey(entry.Key)
                )
                {
                    throw new ArgumentException(
                        "Supply distinct selected names and bounded non-null payloads.",
                        nameof(replacements)
                    );
                }
                updates.Add(entry.Key, new ArraySegment<byte>(value));
                remaining -= value.Length;
            }
            if (updates.Count != _files.Count)
            {
                throw new ArgumentException(
                    "Supply one replacement per selected file.",
                    nameof(replacements)
                );
            }
            return updates;
        }
    }
}
