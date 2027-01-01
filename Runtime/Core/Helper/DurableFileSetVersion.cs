// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.IO;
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

        /// <summary>Replaces the complete selection only if it still matches this version.</summary>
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
            DurableFileSetOutcome outcome = DurableFileSetOutcome.Rejected;
            Exception problem = null;
            try
            {
                string root = ResolveRoot(directory);
                if (!string.Equals(_root, root, StringComparison.Ordinal))
                {
                    error = null;
                    return DurableFileSetOutcome.Conflict;
                }

                Dictionary<string, byte[]> updates = CaptureReplacements(replacements);
                outcome = DurableFileSetOutcome.RecoveryRequired;
                using DurableFileJournal journal = DurableFileJournal.Open(root, _identity);
                if (journal == null)
                {
                    error = null;
                    return DurableFileSetOutcome.Conflict;
                }

                journal.Complete();
                (outcome, problem) = journal.CompareExchange(_files, updates);
            }
            catch (Exception failure)
            {
                problem = problem == null ? failure : new AggregateException(problem, failure);
            }

            error = problem;
            return outcome;
        }

        private Dictionary<string, byte[]> CaptureReplacements(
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
            Dictionary<string, byte[]> updates = new(_files.Count, StringComparer.Ordinal);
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
                updates.Add(entry.Key, value);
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
