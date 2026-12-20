// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tools.OdinMigration
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Tools.OdinMigration;

    [TestFixture]
    [Category("MigrationIsolation")]
    [Category("Fast")]
    public sealed class OdinMigrationBackupRecoveryTests
    {
        private string _assetFolder;
        private string _fullFolder;
        private string _backup;
        private OdinMigrationFilePlan[] _plans;

        private static void RewriteChecksum(string record)
        {
            string[] lines = File.ReadAllText(record).Split('\n');
            string content = string.Join("\n", lines, 0, lines.Length - 2) + "\n";
            using (SHA256 hash = SHA256.Create())
            {
                lines[lines.Length - 2] =
                    "sha256\t"
                    + BitConverter
                        .ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(content)))
                        .Replace("-", string.Empty)
                        .ToLowerInvariant();
            }
            File.WriteAllText(record, string.Join("\n", lines), new UTF8Encoding(false));
        }

        [SetUp]
        public void CreateSourceAndSavedData()
        {
            string name = Guid.NewGuid().ToString("N");
            _assetFolder = "Assets/.OdinMigrationRecovery-" + name;
            _fullFolder = OdinMigrationTool.GetValidatedAssetPath(_assetFolder);
            Directory.CreateDirectory(_fullFolder);
            _backup = Path.Combine(
                Directory.GetParent(Application.dataPath).FullName,
                "Library",
                "WallstopOdinMigrationBackups",
                "recovery-" + name
            );
            _plans = new[] { CreatePlan("source.cs"), CreatePlan("data.asset") };
        }

        [UnitySetUp]
        public IEnumerator WaitForEditorReady()
        {
            yield return null;
            double deadline = UnityEditor.EditorApplication.timeSinceStartup + 60;
            while (
                (
                    UnityEditor.EditorApplication.isCompiling
                    || UnityEditor.EditorApplication.isUpdating
                )
                && UnityEditor.EditorApplication.timeSinceStartup < deadline
            )
            {
                yield return null;
            }
            Assert.IsFalse(UnityEditor.EditorApplication.isCompiling);
            Assert.IsFalse(UnityEditor.EditorApplication.isUpdating);
        }

        [TearDown]
        public void DeleteRecoveryFiles()
        {
            if (AssetDatabase.IsValidFolder(_assetFolder))
            {
                if (!AssetDatabase.DeleteAsset(_assetFolder) && Directory.Exists(_fullFolder))
                {
                    Directory.Delete(_fullFolder, true);
                }
            }
            else if (Directory.Exists(_fullFolder))
            {
                Directory.Delete(_fullFolder, true);
            }

            string meta = _fullFolder + ".meta";
            if (!Directory.Exists(_fullFolder) && File.Exists(meta))
            {
                File.Delete(meta);
            }
            if (Directory.Exists(_backup))
            {
                Directory.Delete(_backup, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RecoveryReadsDurableRecordAndPreservesMetadataAndEncoding(bool legacy)
        {
            byte[] metadata = File.ReadAllBytes(_plans[0].FullPath + ".meta");
            Assert.IsTrue(
                OdinMigrationBackupReceipt.TryApply(_plans, _backup, out string failure),
                failure
            );
            if (legacy)
            {
                ConvertBackupToLegacyLayout();
            }
            int index = 0;
            foreach (OdinMigrationFilePlan plan in _plans)
            {
                CollectionAssert.AreEqual(plan.UpgradedBytes, File.ReadAllBytes(plan.FullPath));
                CollectionAssert.AreEqual(
                    plan.OriginalBytes,
                    File.ReadAllBytes(
                        legacy
                            ? Path.Combine(_backup, plan.AssetPath)
                            : OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, index)
                    )
                );
                CollectionAssert.AreEqual(
                    File.ReadAllBytes(plan.FullPath + ".meta"),
                    File.ReadAllBytes(
                        legacy
                            ? Path.Combine(_backup, plan.AssetPath + ".meta")
                            : OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, index + 1)
                    )
                );
                index += 2;
            }
            Assert.IsTrue(OdinMigrationTool.TryRestoreBackup(_backup, out failure), failure);
            foreach (OdinMigrationFilePlan plan in _plans)
            {
                CollectionAssert.AreEqual(plan.OriginalBytes, File.ReadAllBytes(plan.FullPath));
            }
            CollectionAssert.AreEqual(metadata, File.ReadAllBytes(_plans[0].FullPath + ".meta"));
            Assert.IsTrue(OdinMigrationTool.TryRestoreBackup(_backup, out failure), failure);
            Assert.IsTrue(
                File.Exists(Path.Combine(_backup, OdinMigrationBackupReceipt.ReceiptName))
            );
        }

        [Test]
        public void LongAssetPathsUseShortBackupNamesAndRestoreExactBytes()
        {
            int filenameLength = 240 - _fullFolder.Length - 1;
            Assert.That(filenameLength, Is.InRange(4, 250));
            OdinMigrationFilePlan plan = CreatePlan(new string('a', filenameLength - 3) + ".cs");
            byte[] metadata = File.ReadAllBytes(plan.FullPath + ".meta");
            Assert.AreEqual(240, plan.FullPath.Length);
            Assert.That(Path.Combine(_backup, plan.AssetPath).Length, Is.GreaterThan(260));
            Assert.IsTrue(
                OdinMigrationBackupReceipt.TryApply(new[] { plan }, _backup, out string failure),
                failure
            );
            CollectionAssert.AreEqual(plan.UpgradedBytes, File.ReadAllBytes(plan.FullPath));
            CollectionAssert.AreEqual(
                plan.OriginalBytes,
                File.ReadAllBytes(OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, 0))
            );
            CollectionAssert.AreEqual(
                metadata,
                File.ReadAllBytes(OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, 1))
            );
            Assert.IsTrue(OdinMigrationTool.TryRestoreBackup(_backup, out failure), failure);
            CollectionAssert.AreEqual(plan.OriginalBytes, File.ReadAllBytes(plan.FullPath));
            CollectionAssert.AreEqual(metadata, File.ReadAllBytes(plan.FullPath + ".meta"));
        }

        [TestCase(0, TestName = "Recovery.ChangedTarget.RefusesWholeBatch")]
        [TestCase(1, TestName = "Recovery.ChangedMetadata.RefusesWholeBatch")]
        [TestCase(2, TestName = "Recovery.ChangedBackup.RefusesWholeBatch")]
        [TestCase(3, TestName = "Recovery.MissingBackup.RefusesWholeBatch")]
        [TestCase(4, TestName = "Recovery.TruncatedRecord.RefusesWholeBatch")]
        [TestCase(5, TestName = "Recovery.TraversalRecord.RefusesWholeBatch")]
        [TestCase(6, TestName = "Recovery.DuplicateRecord.RefusesWholeBatch")]
        [TestCase(7, TestName = "Recovery.MissingMetadataRecord.RefusesWholeBatch")]
        [TestCase(8, TestName = "Recovery.ForeignProjectRecord.RefusesWholeBatch")]
        [TestCase(9, TestName = "Recovery.InvalidVersion.RefusesWholeBatch")]
        [TestCase(10, TestName = "Recovery.InvalidHash.RefusesWholeBatch")]
        [TestCase(11, TestName = "Recovery.MissingRecord.RefusesWholeBatch")]
        [TestCase(12, TestName = "Recovery.EmptyAssetSelection.RefusesWholeBatch")]
        [TestCase(13, TestName = "Recovery.OversizedRecord.RefusesWholeBatch")]
        public void InvalidRecoveryPreservesEveryCurrentFile(int damage)
        {
            Assert.IsTrue(
                OdinMigrationBackupReceipt.TryApply(_plans, _backup, out string failure),
                failure
            );
            string record = Path.Combine(_backup, OdinMigrationBackupReceipt.ReceiptName);
            string[] lines = File.ReadAllText(record).Split('\n');
            switch (damage)
            {
                case 0:
                    File.WriteAllText(_plans[1].FullPath, "concurrent edit");
                    break;
                case 1:
                    File.WriteAllText(_plans[1].FullPath + ".meta", "changed identity");
                    break;
                case 2:
                    File.WriteAllText(
                        OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, 2),
                        "changed backup"
                    );
                    break;
                case 3:
                    File.Delete(OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, 2));
                    break;
                case 4:
                    File.WriteAllText(record, File.ReadAllText(record).TrimEnd('\n'));
                    break;
                case 5:
                    lines[2] = lines[2].Replace(_plans[0].AssetPath, "Assets/../escaped.cs");
                    File.WriteAllText(record, string.Join("\n", lines));
                    break;
                case 6:
                    lines[4] = lines[2];
                    File.WriteAllText(record, string.Join("\n", lines));
                    break;
                case 7:
                    List<string> missing = new List<string>(lines);
                    missing.RemoveAt(3);
                    File.WriteAllText(record, string.Join("\n", missing));
                    break;
                case 8:
                    lines[1] = new string('0', 64);
                    File.WriteAllText(record, string.Join("\n", lines));
                    break;
                case 9:
                    lines[0] = "WallstopOdinMigrationBackup:999";
                    File.WriteAllText(record, string.Join("\n", lines));
                    break;
                case 10:
                    lines[2] = lines[2].Replace(lines[2].Split('\t')[1], new string('g', 64));
                    File.WriteAllText(record, string.Join("\n", lines));
                    break;
                case 11:
                    File.Delete(record);
                    break;
                case 12:
                    File.WriteAllText(
                        record,
                        string.Join(
                            "\n",
                            new[] { lines[0], lines[1], lines[3], lines[5], lines[6], "" }
                        )
                    );
                    break;
                case 13:
                    using (
                        FileStream stream = new FileStream(record, FileMode.Open, FileAccess.Write)
                    )
                    {
                        stream.SetLength(4 * 1024 * 1024 + 1);
                    }
                    break;
            }
            if (5 <= damage && damage <= 10 || damage == 12)
            {
                RewriteChecksum(record);
            }
            List<byte[]> current = new List<byte[]>();
            foreach (OdinMigrationFilePlan plan in _plans)
            {
                current.Add(File.ReadAllBytes(plan.FullPath));
                current.Add(File.ReadAllBytes(plan.FullPath + ".meta"));
            }
            Assert.IsFalse(OdinMigrationTool.TryRestoreBackup(_backup, out failure));
            Assert.IsFalse(string.IsNullOrWhiteSpace(failure));
            int index = 0;
            foreach (OdinMigrationFilePlan plan in _plans)
            {
                CollectionAssert.AreEqual(current[index], File.ReadAllBytes(plan.FullPath));
                ++index;
                CollectionAssert.AreEqual(
                    current[index],
                    File.ReadAllBytes(plan.FullPath + ".meta")
                );
                ++index;
            }
        }

        [TestCase(0, TestName = "Backup.MissingMetadata.WritesNoTargets")]
        [TestCase(1, TestName = "Backup.DuplicateTarget.WritesNoTargets")]
        [TestCase(2, TestName = "Backup.StaleTarget.WritesNoTargets")]
        [TestCase(3, TestName = "Backup.ExistingDestination.WritesNoTargets")]
        [TestCase(4, TestName = "Backup.InvalidFullPath.WritesNoTargets")]
        [TestCase(5, TestName = "Backup.OversizedTarget.WritesNoTargets")]
        [TestCase(6, TestName = "Backup.CanonicalPathAlias.WritesNoTargets")]
        public void InvalidBatchDoesNotStartWritingTargets(int invalid)
        {
            IReadOnlyList<OdinMigrationFilePlan> plans = _plans;
            switch (invalid)
            {
                case 0:
                    File.Delete(_plans[1].FullPath + ".meta");
                    break;
                case 1:
                    plans = new[] { _plans[0], _plans[0] };
                    break;
                case 2:
                    File.WriteAllText(_plans[1].FullPath, "concurrent edit");
                    break;
                case 3:
                    Directory.CreateDirectory(_backup);
                    break;
                case 4:
                    plans = new[]
                    {
                        new OdinMigrationFilePlan(
                            _plans[0].AssetPath,
                            _plans[1].FullPath,
                            _plans[0].OriginalBytes,
                            _plans[0].UpgradedBytes,
                            null
                        ),
                    };
                    break;
                case 5:
                    plans = new[]
                    {
                        new OdinMigrationFilePlan(
                            _plans[0].AssetPath,
                            _plans[0].FullPath,
                            _plans[0].OriginalBytes,
                            new byte[OdinMigrationBackupReceipt.MaximumFileBytes + 1],
                            null
                        ),
                    };
                    break;
                case 6:
                    plans = new[]
                    {
                        _plans[0],
                        new OdinMigrationFilePlan(
                            _plans[0].AssetPath,
                            Path.GetFullPath(_plans[0].FullPath),
                            _plans[0].OriginalBytes,
                            _plans[0].UpgradedBytes,
                            null
                        ),
                    };
                    break;
            }
            byte[] first = File.ReadAllBytes(_plans[0].FullPath);
            byte[] second = File.ReadAllBytes(_plans[1].FullPath);
            Assert.IsFalse(OdinMigrationBackupReceipt.TryApply(plans, _backup, out string failure));
            Assert.IsFalse(string.IsNullOrWhiteSpace(failure));
            CollectionAssert.AreEqual(first, File.ReadAllBytes(_plans[0].FullPath));
            CollectionAssert.AreEqual(second, File.ReadAllBytes(_plans[1].FullPath));
            Assert.IsFalse(
                File.Exists(Path.Combine(_backup, OdinMigrationBackupReceipt.ReceiptName))
            );
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        [TestCase("Library/WallstopOdinMigrationBackups/relative")]
        [TestCase("Assets/../escaped")]
        public void InvalidBackupPathsFailWithoutWrites(string backup)
        {
            Assert.IsFalse(OdinMigrationTool.TryRestoreBackup(backup, out string failure));
            Assert.IsFalse(string.IsNullOrWhiteSpace(failure));
            Assert.IsFalse(OdinMigrationBackupReceipt.TryApply(_plans, backup, out failure));
            CollectionAssert.AreEqual(
                _plans[0].OriginalBytes,
                File.ReadAllBytes(_plans[0].FullPath)
            );
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void AbsolutePathsOutsideMigrationBackupChildrenAreRefused(int location)
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            string path =
                location == 0 ? Path.Combine(root, "Assets", "backup")
                : location == 1 ? Path.GetDirectoryName(_backup)
                : Path.Combine(_backup, "nested");
            Assert.IsFalse(OdinMigrationTool.TryRestoreBackup(path, out string failure));
            Assert.IsFalse(string.IsNullOrWhiteSpace(failure));
            Assert.IsFalse(OdinMigrationBackupReceipt.TryApply(_plans, path, out failure));
            CollectionAssert.AreEqual(
                _plans[0].OriginalBytes,
                File.ReadAllBytes(_plans[0].FullPath)
            );
        }

        [TestCase(1, TestName = "Backup.OneAsset.VerifiesReceiptBeforeAnyTargetWrite")]
        [TestCase(31, TestName = "Backup.LastJournalBatch.VerifiesReceiptBeforeAnyTargetWrite")]
        [TestCase(32, TestName = "Backup.FirstLargerBatch.VerifiesReceiptBeforeAnyTargetWrite")]
        public void BackupBatchIsCompleteBeforeTheApplyCallback(int count)
        {
            OdinMigrationFilePlan[] plans = new OdinMigrationFilePlan[count];
            for (int index = 0; index < count; ++index)
            {
                plans[index] = CreatePlan("part" + index + ".asset");
            }
            bool journaled = count <= 31 && SupportsJournal();
            int callbacks = 0;
            bool applied = OdinMigrationBackupReceipt.TryApply(
                plans,
                _backup,
                out string failure,
                () =>
                {
                    ++callbacks;
                    string workspace = Path.Combine(
                        _backup,
                        DurableFileJournal.WorkspaceDirectoryName
                    );
                    Assert.AreEqual(journaled, Directory.Exists(workspace), "journal selection");
                    Assert.IsFalse(
                        Directory.Exists(
                            Path.Combine(workspace, DurableFileJournal.JournalDirectoryName)
                        )
                    );
                    string record = Path.Combine(_backup, OdinMigrationBackupReceipt.ReceiptName);
                    string[] lines = File.ReadAllText(record).Split('\n');
                    Assert.AreEqual("WallstopOdinMigrationBackup:2", lines[0]);
                    Assert.AreEqual(count * 2 + 4, lines.Length);
                    int index = 0;
                    foreach (OdinMigrationFilePlan plan in plans)
                    {
                        CollectionAssert.AreEqual(
                            plan.OriginalBytes,
                            File.ReadAllBytes(plan.FullPath)
                        );
                        string original = OdinMigrationBackupReceipt.GetNumberedBackupPath(
                            _backup,
                            index
                        );
                        string meta = OdinMigrationBackupReceipt.GetNumberedBackupPath(
                            _backup,
                            index + 1
                        );
                        CollectionAssert.AreEqual(plan.OriginalBytes, File.ReadAllBytes(original));
                        CollectionAssert.AreEqual(
                            File.ReadAllBytes(plan.FullPath + ".meta"),
                            File.ReadAllBytes(meta)
                        );
                        Assert.AreEqual(plan.AssetPath, lines[index + 2].Split('\t')[0]);
                        Assert.AreEqual(plan.AssetPath + ".meta", lines[index + 3].Split('\t')[0]);
                        index += 2;
                    }
                }
            );
            Assert.IsTrue(applied, failure);
            Assert.AreEqual(1, callbacks);
            foreach (OdinMigrationFilePlan plan in plans)
            {
                CollectionAssert.AreEqual(plan.UpgradedBytes, File.ReadAllBytes(plan.FullPath));
            }
            Assert.IsTrue(OdinMigrationTool.TryRestoreBackup(_backup, out failure), failure);
            foreach (OdinMigrationFilePlan plan in plans)
            {
                CollectionAssert.AreEqual(plan.OriginalBytes, File.ReadAllBytes(plan.FullPath));
            }
        }

        [TestCase(false, false, TestName = "Recovery.UncommittedReceipt.RollsBackBeforeRead")]
        [TestCase(true, false, TestName = "Recovery.CommittedReceipt.KeepsCompleteSet")]
        [TestCase(true, true, TestName = "Recovery.DamagedCommit.RefusesVisibleReceipt")]
        public void RecoveryResolvesJournalBeforeTrustingVisibleReceipt(
            bool committed,
            bool damaged
        )
        {
            Dictionary<string, byte[]> bundle = CaptureRecoverySet();
            string active = InterruptPublication(bundle, committed);
            string marker = Path.Combine(active, DurableFileJournal.CommitName);
            bool supported = SupportsJournal();
            if (damaged)
            {
                File.WriteAllText(marker, "invalid commit");
            }
            bool callback = false;
            Assert.IsFalse(
                OdinMigrationBackupReceipt.TryApply(_plans, _backup, out string failure, () =>
                    callback = true
                )
            );
            Assert.IsFalse(callback);
            Assert.IsFalse(string.IsNullOrWhiteSpace(failure));
            Assert.IsTrue(Directory.Exists(active));
            OdinMigrationFilePlan target = _plans[0];
            CollectionAssert.AreEqual(target.OriginalBytes, File.ReadAllBytes(target.FullPath));

            File.WriteAllBytes(target.FullPath, target.UpgradedBytes);
            bool canRestore = supported && committed && !damaged;
            for (int attempt = 0; attempt < 2; ++attempt)
            {
                Assert.AreEqual(
                    canRestore,
                    OdinMigrationTool.TryRestoreBackup(_backup, out failure),
                    failure
                );
                Assert.AreEqual(canRestore, string.IsNullOrWhiteSpace(failure));
                CollectionAssert.AreEqual(
                    canRestore ? target.OriginalBytes : target.UpgradedBytes,
                    File.ReadAllBytes(target.FullPath)
                );
                Assert.AreEqual(!supported || damaged, Directory.Exists(active));
                foreach (KeyValuePair<string, byte[]> file in bundle)
                {
                    string path = Path.Combine(_backup, file.Key);
                    Assert.AreEqual(!supported || committed, File.Exists(path), path);
                    if (!supported || committed)
                    {
                        CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(path), path);
                    }
                }
            }
        }

        [TestCase(false, TestName = "Recovery.UnknownWorkspace.RefusesVisibleReceipt")]
        [TestCase(true, TestName = "Recovery.OccupiedWorkspace.RefusesVisibleReceipt")]
        public void RecoveryFailsClosedOnUnexpectedJournalEntry(bool ordinaryFile)
        {
            Assert.IsTrue(
                OdinMigrationBackupReceipt.TryApply(_plans, _backup, out string failure),
                failure
            );
            string workspace = Path.Combine(_backup, DurableFileJournal.WorkspaceDirectoryName);
            if (Directory.Exists(workspace))
            {
                Directory.Delete(workspace, true);
            }
            if (!ordinaryFile)
            {
                Directory.CreateDirectory(workspace);
            }
            string evidence = ordinaryFile ? workspace : Path.Combine(workspace, "unknown");
            File.WriteAllText(evidence, "keep");
            Assert.IsFalse(OdinMigrationTool.TryRestoreBackup(_backup, out failure));
            Assert.IsFalse(string.IsNullOrWhiteSpace(failure));
            Assert.AreEqual("keep", File.ReadAllText(evidence));
            foreach (OdinMigrationFilePlan plan in _plans)
            {
                CollectionAssert.AreEqual(plan.UpgradedBytes, File.ReadAllBytes(plan.FullPath));
            }
        }

        [TestCase(0, TestName = "Recovery.SiblingRecord.PreservesForeignJournal")]
        [TestCase(1, TestName = "Recovery.Replacement.PreservesForeignJournal")]
        [TestCase(2, TestName = "Recovery.MissingPair.PreservesForeignJournal")]
        [TestCase(3, TestName = "Recovery.ReplacedPayload.RefusesEveryDeletion")]
        [TestCase(4, TestName = "Recovery.ReplacedReceipt.RefusesEveryDeletion")]
        [TestCase(5, TestName = "Recovery.RenamedWorkspace.RefusesUncommittedReceipt")]
        public void RecoveryOnlyRollsBackFreshBackupCreations(int shape)
        {
            Dictionary<string, byte[]> bundle = CaptureRecoverySet();
            if (shape == 1)
            {
                File.WriteAllText(
                    OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, 0),
                    "prior"
                );
            }
            else if (shape < 3)
            {
                bundle.Remove("0000.bin");
                if (shape == 0)
                {
                    bundle.Add(OdinMigrationApplyRecord.FileName, new byte[] { 17 });
                }
            }
            string active = InterruptPublication(bundle, committed: false);
            if (shape == 3 || shape == 4)
            {
                string name = shape == 3 ? "0000.bin" : OdinMigrationBackupReceipt.ReceiptName;
                byte[] changed = { 47 };
                bundle[name] = changed;
                File.WriteAllBytes(Path.Combine(_backup, name), changed);
            }
            if (shape == 5)
            {
                string renamed = active + "-renamed";
                Directory.Move(active, renamed);
                active = renamed;
            }
            OdinMigrationFilePlan target = _plans[0];
            File.WriteAllBytes(target.FullPath, target.UpgradedBytes);
            Assert.IsFalse(OdinMigrationTool.TryRestoreBackup(_backup, out string failure));
            Assert.IsFalse(string.IsNullOrWhiteSpace(failure));
            foreach (KeyValuePair<string, byte[]> file in bundle)
            {
                string path = Path.Combine(_backup, file.Key);
                CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(path), path);
            }
            Assert.IsTrue(Directory.Exists(active));
            CollectionAssert.AreEqual(target.UpgradedBytes, File.ReadAllBytes(target.FullPath));
        }

        private string InterruptPublication(Dictionary<string, byte[]> bundle, bool committed)
        {
            string workspace = Path.Combine(_backup, DurableFileJournal.WorkspaceDirectoryName);
            string active = Path.Combine(workspace, DurableFileJournal.JournalDirectoryName);
            string marker = Path.Combine(active, DurableFileJournal.CommitName);
            string receipt = Path.Combine(_backup, OdinMigrationBackupReceipt.ReceiptName);
            if (SupportsJournal())
            {
                using DurableFileJournal writer = DurableFileJournal.Open(_backup);
                writer.BeginWrite(bundle);
                while (!File.Exists(committed ? marker : receipt))
                {
                    Assert.IsTrue(writer.Advance(), "Writer skipped the interruption point.");
                }
            }
            else
            {
                // A journal brought from another volume must block ordinary recovery here.
                Directory.CreateDirectory(active);
                if (committed)
                {
                    File.WriteAllText(marker, "foreign commit");
                }
                foreach (KeyValuePair<string, byte[]> file in bundle)
                {
                    File.WriteAllBytes(Path.Combine(_backup, file.Key), file.Value);
                }
            }
            Assert.AreEqual(committed, File.Exists(marker));
            foreach (KeyValuePair<string, byte[]> file in bundle)
            {
                CollectionAssert.AreEqual(
                    file.Value,
                    File.ReadAllBytes(Path.Combine(_backup, file.Key))
                );
            }
            return active;
        }

        private bool SupportsJournal()
        {
            string parent = Path.GetDirectoryName(_backup);
            Directory.CreateDirectory(parent);
            try
            {
                using DurableFileSync directory = DurableFileSync.OpenJournalDirectory(
                    parent,
                    isRoot: true
                );
                return true;
            }
            catch (PlatformNotSupportedException)
            {
                return false;
            }
        }

        private Dictionary<string, byte[]> CaptureRecoverySet()
        {
            Assert.IsTrue(
                OdinMigrationBackupReceipt.TryApply(_plans, _backup, out string failure),
                failure
            );
            Dictionary<string, byte[]> bundle = new Dictionary<string, byte[]>(
                StringComparer.Ordinal
            );
            string receipt = OdinMigrationBackupReceipt.ReceiptName;
            bundle.Add(receipt, File.ReadAllBytes(Path.Combine(_backup, receipt)));
            for (int index = 0; index < _plans.Length * 2; ++index)
            {
                string path = OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, index);
                bundle.Add(Path.GetFileName(path), File.ReadAllBytes(path));
            }
            Assert.IsTrue(OdinMigrationTool.TryRestoreBackup(_backup, out failure), failure);
            Directory.Delete(_backup, true);
            Directory.CreateDirectory(_backup);
            return bundle;
        }

        private void ConvertBackupToLegacyLayout()
        {
            string record = Path.Combine(_backup, OdinMigrationBackupReceipt.ReceiptName);
            string[] lines = File.ReadAllText(record).Split('\n');
            lines[0] = "WallstopOdinMigrationBackup:1";
            for (int index = 2; index < lines.Length - 2; ++index)
            {
                string assetPath = lines[index].Split('\t')[0];
                string destination = Path.Combine(_backup, assetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Move(
                    OdinMigrationBackupReceipt.GetNumberedBackupPath(_backup, index - 2),
                    destination
                );
            }
            File.WriteAllText(record, string.Join("\n", lines), new UTF8Encoding(false));
            RewriteChecksum(record);
        }

        private OdinMigrationFilePlan CreatePlan(string name)
        {
            string assetPath = _assetFolder + "/" + name;
            string fullPath = OdinMigrationTool.GetValidatedAssetPath(assetPath);
            byte[] original = { 0xFF, 0xFE, 65, 0, 13, 0, 10, 0 };
            byte[] proposed = { 0xFF, 0xFE, 66, 0, 13, 0, 10, 0 };
            File.WriteAllBytes(fullPath, original);
            File.WriteAllText(
                fullPath + ".meta",
                "fileFormatVersion: 2\nguid: " + Guid.NewGuid().ToString("N") + "\n"
            );
            return new OdinMigrationFilePlan(assetPath, fullPath, original, proposed, null);
        }
    }
}
