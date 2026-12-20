// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Tools.OdinMigration
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;

    internal static class OdinMigrationEncodedSource
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly UTF8Encoding Utf8Bom = new UTF8Encoding(true, true);
        private static readonly UnicodeEncoding Utf16LittleEndian = new UnicodeEncoding(
            false,
            true,
            true
        );
        private static readonly UnicodeEncoding Utf16BigEndian = new UnicodeEncoding(
            true,
            true,
            true
        );
        private static readonly UTF32Encoding Utf32LittleEndian = new UTF32Encoding(
            false,
            true,
            true
        );
        private static readonly UTF32Encoding Utf32BigEndian = new UTF32Encoding(true, true, true);

        internal static bool TryDecode(
            byte[] bytes,
            out OdinMigrationDecodedSource decoded,
            out string failure
        )
        {
            if (bytes == null)
            {
                decoded = default;
                failure = "Source bytes are null.";
                return false;
            }

            Encoding encoding = Utf8;
            int preambleLength = 0;
            if (StartsWith(bytes, Utf32LittleEndian.GetPreamble()))
            {
                encoding = Utf32LittleEndian;
                preambleLength = 4;
            }
            else if (StartsWith(bytes, Utf32BigEndian.GetPreamble()))
            {
                encoding = Utf32BigEndian;
                preambleLength = 4;
            }
            else if (StartsWith(bytes, Utf8Bom.GetPreamble()))
            {
                encoding = Utf8Bom;
                preambleLength = 3;
            }
            else if (StartsWith(bytes, Utf16LittleEndian.GetPreamble()))
            {
                encoding = Utf16LittleEndian;
                preambleLength = 2;
            }
            else if (StartsWith(bytes, Utf16BigEndian.GetPreamble()))
            {
                encoding = Utf16BigEndian;
                preambleLength = 2;
            }

            try
            {
                string source = encoding.GetString(
                    bytes,
                    preambleLength,
                    bytes.Length - preambleLength
                );
                decoded = new OdinMigrationDecodedSource(source, encoding, preambleLength);
                failure = null;
                return true;
            }
            catch (DecoderFallbackException exception)
            {
                decoded = default;
                failure = $"Unsupported or invalid source encoding: {exception.Message}";
                return false;
            }
        }

        internal static byte[] Encode(OdinMigrationDecodedSource decoded, string source)
        {
            byte[] content = decoded.Encoding.GetBytes(source);
            if (decoded.PreambleLength == 0)
            {
                return content;
            }

            byte[] preamble = decoded.Encoding.GetPreamble();
            byte[] result = new byte[preamble.Length + content.Length];
            Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
            Buffer.BlockCopy(content, 0, result, preamble.Length, content.Length);
            return result;
        }

        private static bool StartsWith(byte[] bytes, byte[] prefix)
        {
            int prefixLength = prefix.Length;
            if (prefixLength == 0 || bytes.Length < prefixLength)
            {
                return false;
            }
            for (int index = 0; index < prefixLength; ++index)
            {
                if (bytes[index] != prefix[index])
                {
                    return false;
                }
            }
            return true;
        }
    }

    internal static class OdinMigrationFileTransaction
    {
        internal static bool TryApply(
            IReadOnlyList<OdinMigrationFilePlan> plans,
            string backupRoot,
            IOdinMigrationFileStore store,
            out string failure,
            Action backupsCompleted = null
        )
        {
            List<OdinMigrationFilePlan> writesStarted = new List<OdinMigrationFilePlan>();
            try
            {
                foreach (OdinMigrationFilePlan plan in plans.AsValueEnumerableRequired())
                {
                    RequireUnchanged(plan, store);
                }
                OdinMigrationBackupReceipt.Publish(plans, backupRoot, store);
                backupsCompleted?.Invoke();
                foreach (OdinMigrationFilePlan plan in plans.AsValueEnumerableRequired())
                {
                    RequireUnchanged(plan, store);
                    if (BytesEqual(plan.OriginalBytes, plan.UpgradedBytes))
                    {
                        continue;
                    }
                    writesStarted.Add(plan);
                    store.WriteTarget(plan.FullPath, plan.UpgradedBytes);
                }
                failure = null;
                return true;
            }
            catch (Exception exception)
            {
                List<string> rollbackFailures = new List<string>();
                for (int index = writesStarted.Count - 1; 0 <= index; index--)
                {
                    OdinMigrationFilePlan plan = writesStarted[index];
                    try
                    {
                        byte[] current = store.ReadAllBytes(plan.FullPath);
                        if (BytesEqual(current, plan.OriginalBytes))
                        {
                            continue;
                        }
                        if (!BytesEqual(current, plan.UpgradedBytes))
                        {
                            throw new IOException(
                                $"Rollback refused because '{plan.AssetPath}' changed after it was written."
                            );
                        }
                        store.RestoreTarget(plan.FullPath, plan.OriginalBytes);
                    }
                    catch (Exception rollbackException)
                    {
                        rollbackFailures.Add($"{plan.AssetPath}: {rollbackException.Message}");
                    }
                }

                string failureMessage = exception.Message;
                if (0 < rollbackFailures.Count)
                {
                    failureMessage += $" Rollback failures: {string.Join("; ", rollbackFailures)}";
                }
                failure = failureMessage;
                return false;
            }
        }

        internal static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }
            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }
            int leftLength = left.Length;
            for (int index = 0; index < leftLength; ++index)
            {
                if (left[index] != right[index])
                {
                    return false;
                }
            }
            return true;
        }

        private static void RequireUnchanged(
            OdinMigrationFilePlan plan,
            IOdinMigrationFileStore store
        )
        {
            byte[] current = store.ReadAllBytes(plan.FullPath);
            if (!BytesEqual(current, plan.OriginalBytes))
            {
                throw new IOException(
                    $"'{plan.AssetPath}' changed after preview. No further files were written."
                );
            }
        }
    }

    internal sealed class PhysicalOdinMigrationFileStore : IOdinMigrationFileStore
    {
        private static void WriteDurably(string path, byte[] bytes)
        {
            if (!DurableFile.TryWriteAllBytes(path, bytes, out Exception error))
            {
                throw new IOException($"Could not write '{path}': {error?.Message}", error);
            }
        }

        public DurableFileJournal BeginBackups(string root, int fileCount)
        {
            Directory.CreateDirectory(root);
            OdinMigrationTool.GetValidatedBackupRoot(root);
            using (
                IEnumerator<string> entries = Directory
                    .EnumerateFileSystemEntries(root)
                    .GetEnumerator()
            )
            {
                if (entries.MoveNext())
                {
                    throw new IOException("A migration backup location must be empty.");
                }
            }
            if (DurableFileJournal.MaximumFiles < fileCount)
            {
                return null;
            }
            try
            {
                return DurableFileJournal.Open(root);
            }
            catch (PlatformNotSupportedException) when (!DurableFileJournal.HasWorkspace(root))
            {
                return null;
            }
        }

        public byte[] ReadAllBytes(string path)
        {
            return File.ReadAllBytes(path);
        }

        public void RestoreTarget(string path, byte[] bytes)
        {
            WriteDurably(path, bytes);
        }

        public void WriteBackup(string path, byte[] bytes)
        {
            if (!DurableFile.TryWriteNewBytes(path, bytes, out Exception error))
            {
                throw new IOException($"Could not create backup '{path}'. {error?.Message}", error);
            }
        }

        public void VerifyBackup(string path, byte[] bytes)
        {
            DurableFile.VerifyCreatedContents(path, bytes);
        }

        public void WriteTarget(string path, byte[] bytes)
        {
            WriteDurably(path, bytes);
        }
    }

    internal interface IOdinMigrationFileStore
    {
        DurableFileJournal BeginBackups(string root, int fileCount);

        byte[] ReadAllBytes(string path);

        void RestoreTarget(string path, byte[] bytes);

        void VerifyBackup(string path, byte[] bytes);

        void WriteBackup(string path, byte[] bytes);

        void WriteTarget(string path, byte[] bytes);
    }

    internal readonly struct OdinMigrationDecodedSource
    {
        internal readonly string Source;
        internal readonly Encoding Encoding;
        internal readonly int PreambleLength;

        internal OdinMigrationDecodedSource(string source, Encoding encoding, int preambleLength)
        {
            Source = source;
            Encoding = encoding;
            PreambleLength = preambleLength;
        }
    }

    internal sealed class OdinMigrationFilePlan
    {
        internal string AssetPath { get; }

        internal string FullPath { get; }

        internal byte[] OriginalBytes { get; }

        internal byte[] UpgradedBytes { get; }

        internal OdinMigrationAnalysis Analysis { get; }

        internal OdinMigrationFilePlan(
            string assetPath,
            string fullPath,
            byte[] originalBytes,
            byte[] upgradedBytes,
            OdinMigrationAnalysis analysis
        )
        {
            AssetPath = assetPath;
            FullPath = fullPath;
            OriginalBytes = originalBytes;
            UpgradedBytes = upgradedBytes;
            Analysis = analysis;
        }
    }
}
