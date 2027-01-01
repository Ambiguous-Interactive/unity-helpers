// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using DirectoryIdentity = System.ValueTuple<ulong, ulong, ulong>;

    /// <summary>Captures one consistent set of small files for a conditional replacement.</summary>
    /// <remarks>
    /// All readers and writers must cooperate in a stable, private application directory.
    /// Restrict access to the directory and its new files. Replacement and rollback preserve
    /// contents without guaranteeing per-file permissions or other metadata. Direct access
    /// can see intermediate states. Calls are synchronous and can wait for another owner.
    /// Require local desktop storage with supported flush operations. On Linux the caller
    /// must verify that the storage is local. Recovery covers process interruption.
    /// Physical power loss remains unverified.
    /// Keep input collections and arrays stable during each call. Snapshots can be shared.
    /// </remarks>
    public sealed class DurableFileSet
    {
        private readonly string _root;
        private readonly DirectoryIdentity _identity;
        private readonly int _maximumBytes;
        private readonly Dictionary<string, byte[]> _contents;

        private DurableFileSet(
            string root,
            DirectoryIdentity identity,
            int maximumBytes,
            Dictionary<string, byte[]> contents
        )
        {
            _root = root;
            _identity = identity;
            _maximumBytes = maximumBytes;
            _contents = contents;
        }

        /// <summary>Recovers any interrupted exchange and reads every selected file under one owner.</summary>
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
            try
            {
                string root = ResolveRoot(directory);
                if (maximumBytes < 0)
                {
                    snapshot = null;
                    error = new ArgumentOutOfRangeException(nameof(maximumBytes));
                    return false;
                }
                string[] selection = CaptureNames(names);
                Dictionary<string, byte[]> contents = new(selection.Length, StringComparer.Ordinal);
                DirectoryIdentity identity;
                using (DurableFileJournal journal = DurableFileJournal.Open(root))
                {
                    journal.Complete();
                    identity = journal.Identity;
                    int remaining = maximumBytes;
                    foreach (string name in selection)
                    {
                        byte[] bytes = journal.ReadBytes(name, remaining);
                        contents.Add(name, bytes);
                        remaining -= bytes?.Length ?? 0;
                    }
                }

                snapshot = new DurableFileSet(root, identity, maximumBytes, contents);
                error = null;
                return true;
            }
            catch (Exception failure)
            {
                snapshot = null;
                error = failure;
                return false;
            }
        }

        private static string ResolveRoot(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Supply a file set directory.", nameof(directory));
            }
            return Path.GetFullPath(directory);
        }

        private static string[] CaptureNames(IReadOnlyList<string> names)
        {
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

        /// <summary>Replaces the complete selection only if it still matches this snapshot.</summary>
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
                (outcome, problem) = journal.CompareExchange(_contents, updates);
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
            if (replacements == null || replacements.Count != _contents.Count)
            {
                throw new ArgumentException(
                    "Supply one replacement per selected file.",
                    nameof(replacements)
                );
            }
            int remaining = _maximumBytes;
            Dictionary<string, byte[]> updates = new(_contents.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> entry in replacements)
            {
                byte[] value = entry.Value;
                if (
                    value == null
                    || remaining < value.Length
                    || !_contents.ContainsKey(entry.Key)
                    || updates.ContainsKey(entry.Key)
                )
                {
                    throw new ArgumentException(
                        "Supply distinct selected names and bounded non-null payloads.",
                        nameof(replacements)
                    );
                }
                updates.Add(entry.Key, (byte[])value.Clone());
                remaining -= value.Length;
            }
            if (updates.Count != _contents.Count)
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
