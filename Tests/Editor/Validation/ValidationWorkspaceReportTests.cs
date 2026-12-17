// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Validation
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Xml;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.UIElements;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Validation.Continuous;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Object = UnityEngine.Object;

    [TestFixture]
    public sealed class ValidationWorkspaceReportTests : SynchronousEditorTestBase
    {
        private static ValidationFinding Finding(ValidationSeverity severity)
        {
            return new ValidationFinding(
                "project<&rule",
                severity,
                null,
                "guid",
                "Assets/A<&.asset",
                "field",
                "Message <tag> & \"quotes\""
            );
        }

        private static ValidationRun Run(params ValidationFinding[] findings)
        {
            ReportRule[] rules = new ReportRule[findings.Length];
            for (int index = 0; index < findings.Length; ++index)
            {
                rules[index] = new ReportRule(findings[index]);
            }
            ValidationRun run = new ValidationRun(
                rules,
                new[]
                {
                    new ValidationTarget("guid", "Assets/Test.asset", typeof(ScriptableObject)),
                }
            );
            while (!run.Step(double.MaxValue)) { }
            return run;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExportReportWritesRequestedFormatWithoutWindow(bool junit)
        {
            string path = Path.Combine(
                Application.temporaryCachePath,
                nameof(ExportReportWritesRequestedFormatWithoutWindow)
                    + Guid.NewGuid().ToString("N")
                    + (junit ? ".xml" : ".json")
            );
            try
            {
                ValidationRun run = Run(Finding(ValidationSeverity.Error));
                bool exported = junit
                    ? ValidationReportExportAPI.TryExportJUnit(
                        path,
                        run,
                        ValidationSuppressions.Empty,
                        ValidationSeverity.Error,
                        out string error
                    )
                    : ValidationReportExportAPI.TryExportJson(
                        path,
                        run,
                        ValidationSuppressions.Empty,
                        out error
                    );

                Assert.IsTrue(exported, error);
                string contents = File.ReadAllText(path);
                if (junit)
                {
                    XmlDocument document = new XmlDocument();
                    document.LoadXml(contents);
                    Assert.AreEqual("testsuite", document.DocumentElement.Name);
                    Assert.AreEqual("1", document.DocumentElement.GetAttribute("failures"));
                }
                else
                {
                    using JsonDocument document = JsonDocument.Parse(contents);
                    JsonElement root = document.RootElement;
                    Assert.AreEqual(
                        ValidationReport.SchemaVersion,
                        root.GetProperty(nameof(ValidationReport.Document.schemaVersion)).GetInt32()
                    );
                    JsonElement finding = root.GetProperty(
                        nameof(ValidationReport.Document.findings)
                    )[0];
                    Assert.AreEqual(
                        "Message <tag> & \"quotes\"",
                        finding
                            .GetProperty(nameof(ValidationReport.FindingRecord.message))
                            .GetString()
                    );
                }
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        [Test]
        public void ExportReportRejectsMissingRunWithoutChangingExistingFile()
        {
            string path = Path.Combine(
                Application.temporaryCachePath,
                nameof(ExportReportRejectsMissingRunWithoutChangingExistingFile)
                    + Guid.NewGuid().ToString("N")
            );
            try
            {
                File.WriteAllText(path, "existing report");
                Assert.IsFalse(
                    ValidationReportExportAPI.TryExportJson(
                        path,
                        null,
                        ValidationSuppressions.Empty,
                        out string error
                    )
                );
                StringAssert.Contains("validation run", error);
                Assert.AreEqual("existing report", File.ReadAllText(path));
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        [Test]
        public void ExportJUnitPreservesCancelledCoverage()
        {
            string path = Path.Combine(
                Application.temporaryCachePath,
                nameof(ExportJUnitPreservesCancelledCoverage) + Guid.NewGuid().ToString("N")
            );
            try
            {
                ValidationRun run = Run(Finding(ValidationSeverity.Error));
                run.Cancel();
                Assert.IsTrue(
                    ValidationReportExportAPI.TryExportJUnit(
                        path,
                        run,
                        ValidationSuppressions.Empty,
                        ValidationSeverity.Error,
                        out string error
                    ),
                    error
                );
                XmlDocument document = new XmlDocument();
                document.Load(path);
                Assert.AreEqual("1", document.DocumentElement.GetAttribute("errors"));
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        [Test]
        public void ExportReportRejectsEmptyAndInvalidPaths()
        {
            ValidationRun run = Run(Finding(ValidationSeverity.Error));
            Assert.IsFalse(
                ValidationReportExportAPI.TryExportJson(
                    " ",
                    run,
                    ValidationSuppressions.Empty,
                    out string emptyPathError
                )
            );
            StringAssert.Contains("path", emptyPathError);

            Assert.IsFalse(
                ValidationReportExportAPI.TryExportJUnit(
                    "\0",
                    run,
                    ValidationSuppressions.Empty,
                    ValidationSeverity.Error,
                    out string invalidPathError
                )
            );
            Assert.IsNotEmpty(invalidPathError);
        }

        [Test]
        public void SuppressingPreservesUnobservedEntriesAndComments()
        {
            string original = "# reviewed by team\nunknown|other|field\n";
            ValidationFinding finding = Finding(ValidationSeverity.Error);
            string changed = ValidationSuppressionFile.WithSuppression(original, finding, true);
            StringAssert.Contains(original, changed);
            ValidationSuppressions parsed = ValidationSuppressions.Parse(changed);
            Assert.AreEqual(2, parsed.Count);
            Assert.IsTrue(parsed.IsSuppressed(in finding));
            Assert.AreEqual(
                changed,
                ValidationSuppressionFile.WithSuppression(changed, finding, true)
            );
            string restored = ValidationSuppressionFile.WithSuppression(changed, finding, false);
            CollectionAssert.AreEqual(
                new[] { "unknown|other|field" },
                ValidationSuppressions.Parse(restored).Ids
            );
        }

        [Test]
        public void SuppressionRemovalOfMissingEntryPreservesText()
        {
            ValidationFinding finding = Finding(ValidationSeverity.Error);
            const string original = "unknown|other|field";
            Assert.AreEqual(
                original,
                ValidationSuppressionFile.WithSuppression(original, finding, false)
            );
            Assert.AreEqual(
                string.Empty,
                ValidationSuppressionFile.WithSuppression(string.Empty, finding, false)
            );
            Assert.AreEqual(
                string.Empty,
                ValidationSuppressionFile.WithSuppression(finding.Id + "\n", finding, false)
            );
        }

        [Test]
        public void SuppressionRemovalPreservesUnmatchedLineEndings()
        {
            ValidationFinding finding = Finding(ValidationSeverity.Error);
            const string crlf = "# comment\r\nunknown|other|field\r\n";
            Assert.AreEqual(crlf, ValidationSuppressionFile.WithSuppression(crlf, finding, false));
            Assert.AreEqual(
                "unknown|other|field\r\n",
                ValidationSuppressionFile.WithSuppression(
                    "unknown|other|field\r\n" + finding.Id + "\r\n",
                    finding,
                    false
                )
            );
            Assert.AreEqual(
                "unknown|other|field\r",
                ValidationSuppressionFile.WithSuppression(
                    finding.Id + "\nunknown|other|field\r",
                    finding,
                    false
                )
            );
        }

        [Test]
        public void SuppressionUnchangedTextAllocatesNothing()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            ValidationFinding finding = Finding(ValidationSeverity.Error);
            const string absentEntry = "unknown|other|field\n";
            string presentEntry = "# retained\n" + finding.Id + "\n";
            Action removeMissing = () =>
                ValidationSuppressionFile.WithSuppression(absentEntry, finding, false);
            Action keepPresent = () =>
                ValidationSuppressionFile.WithSuppression(presentEntry, finding, true);
            Assert.That(ThreadAllocationCounter.MinimumAllocatedBytes(removeMissing), Is.Zero);
            Assert.That(ThreadAllocationCounter.MinimumAllocatedBytes(keepPresent), Is.Zero);
        }

        [Test]
        public void SuppressionRemovalLeavesOtherEntriesAndTrailingNewline()
        {
            ValidationFinding finding = Finding(ValidationSeverity.Error);
            string original = "unknown|other|field\n" + finding.Id + "\n";
            Assert.AreEqual(
                "unknown|other|field\n",
                ValidationSuppressionFile.WithSuppression(original, finding, false)
            );
            Assert.AreEqual(
                "unknown|other|field\n",
                ValidationSuppressionFile.WithSuppression(
                    "unknown|other|field\n" + finding.Id,
                    finding,
                    false
                )
            );
        }

        [Test]
        public void SuppressionChangeFromAbsentFileUndoesByRemovingFile()
        {
            string directory = Path.Combine(
                Application.temporaryCachePath,
                nameof(SuppressionChangeFromAbsentFileUndoesByRemovingFile)
                    + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "ValidationSuppressions.txt");
            try
            {
                ValidationFinding finding = Finding(ValidationSeverity.Error);
                Assert.IsFalse(File.Exists(path));
                Assert.IsTrue(
                    ValidationSuppressionFile.TryChange(
                        path,
                        finding.Id,
                        finding,
                        true,
                        out Func<string> undo,
                        out string failure
                    ),
                    failure
                );
                Assert.IsTrue(File.Exists(path));
                Assert.IsTrue(undo != null);
                Assert.IsTrue(undo() == null);
                Assert.IsFalse(File.Exists(path));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void SuppressionChangeFromAbsentFileRejectsStaleUndo()
        {
            string directory = Path.Combine(
                Application.temporaryCachePath,
                nameof(SuppressionChangeFromAbsentFileRejectsStaleUndo)
                    + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "ValidationSuppressions.txt");
            try
            {
                ValidationFinding finding = Finding(ValidationSeverity.Error);
                Assert.IsTrue(
                    ValidationSuppressionFile.TryChange(
                        path,
                        finding.Id,
                        finding,
                        true,
                        out Func<string> undo,
                        out string failure
                    ),
                    failure
                );
                Assert.IsTrue(undo != null);
                File.WriteAllText(path, "newer-content\n");
                Assert.IsTrue(undo() != null);
                Assert.AreEqual("newer-content\n", File.ReadAllText(path));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void SuppressionRemovalOnAbsentFileLeavesAbsentAndPreservesExistingFile()
        {
            string directory = Path.Combine(
                Application.temporaryCachePath,
                nameof(SuppressionRemovalOnAbsentFileLeavesAbsentAndPreservesExistingFile)
                    + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "ValidationSuppressions.txt");
            try
            {
                ValidationFinding finding = Finding(ValidationSeverity.Error);
                Assert.IsTrue(
                    ValidationSuppressionFile.TryChange(
                        path,
                        finding.Id,
                        null,
                        false,
                        out Func<string> undo,
                        out string failure
                    ),
                    failure
                );
                Assert.IsTrue(undo == null);
                Assert.IsFalse(File.Exists(path));

                File.WriteAllText(path, "unknown|other|field");
                Assert.IsTrue(
                    ValidationSuppressionFile.TryChange(
                        path,
                        finding.Id,
                        null,
                        false,
                        out undo,
                        out failure
                    ),
                    failure
                );
                Assert.IsTrue(undo == null);
                Assert.AreEqual("unknown|other|field", File.ReadAllText(path));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void SuppressionCompareThenReplacePreservesBothWritersAndRejectsObservedStaleUndo()
        {
            string path = Path.Combine(
                Application.temporaryCachePath,
                nameof(SuppressionCompareThenReplacePreservesBothWritersAndRejectsObservedStaleUndo)
                    + Guid.NewGuid().ToString("N")
            );
            ValidationFinding first = Finding(ValidationSeverity.Error);
            ValidationFinding second = new ValidationFinding(
                "other rule",
                ValidationSeverity.Error,
                null,
                "other guid",
                "Assets/Other.asset",
                "other field",
                "Other message"
            );
            using ManualResetEventSlim firstRead = new ManualResetEventSlim(false);
            using ManualResetEventSlim secondSaved = new ManualResetEventSlim(false);
            try
            {
                Task<(bool applied, bool exchanged, Exception error)> staleWriter = Task.Run(() =>
                {
                    string snapshot = string.Empty;
                    firstRead.Set();
                    if (!secondSaved.Wait(TimeSpan.FromSeconds(10)))
                        return (false, false, new TimeoutException());
                    bool applied = DurableFile.TryCompareThenReplaceAllText(
                        path,
                        false,
                        snapshot,
                        ValidationSuppressionFile.WithSuppression(snapshot, first, true),
                        out bool exchanged,
                        out Exception error
                    );
                    return (applied, exchanged, error);
                });
                Assert.IsTrue(firstRead.Wait(TimeSpan.FromSeconds(10)));
                string secondSnapshot = string.Empty;
                string secondText = ValidationSuppressionFile.WithSuppression(
                    secondSnapshot,
                    second,
                    true
                );
                Assert.IsTrue(
                    DurableFile.TryCompareThenReplaceAllText(
                        path,
                        false,
                        secondSnapshot,
                        secondText,
                        out bool secondExchanged,
                        out Exception secondError
                    ),
                    secondError?.ToString()
                );
                Assert.IsTrue(secondExchanged);
                secondSaved.Set();
                Assert.IsTrue(staleWriter.Wait(TimeSpan.FromSeconds(10)));
                (bool applied, bool exchanged, Exception error) stale = staleWriter.Result;
                Assert.IsTrue(stale.applied, stale.error?.ToString());
                Assert.IsFalse(stale.exchanged);
                Assert.AreEqual(secondText, File.ReadAllText(path));

                string latest = File.ReadAllText(path);
                string combined = ValidationSuppressionFile.WithSuppression(latest, first, true);
                Assert.IsTrue(
                    DurableFile.TryCompareThenReplaceAllText(
                        path,
                        true,
                        latest,
                        combined,
                        out bool retried,
                        out Exception retryError
                    ),
                    retryError?.ToString()
                );
                Assert.IsTrue(retried);
                ValidationSuppressions parsed = ValidationSuppressions.Parse(
                    File.ReadAllText(path)
                );
                Assert.IsTrue(parsed.IsSuppressed(in first));
                Assert.IsTrue(parsed.IsSuppressed(in second));

                Assert.IsTrue(
                    DurableFile.TryCompareThenReplaceAllText(
                        path,
                        true,
                        secondText,
                        string.Empty,
                        out bool undone,
                        out Exception undoError
                    ),
                    undoError?.ToString()
                );
                Assert.IsFalse(undone);
                Assert.AreEqual(combined, File.ReadAllText(path));
            }
            finally
            {
                secondSaved.Set();
                File.Delete(path);
            }
        }

        [Test]
        public void SuppressionSaveAndUndoPreserveContentChangedByOtherWriters()
        {
            string directory = Path.Combine(
                Application.temporaryCachePath,
                Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "ValidationSuppressions.txt");
            string temporaryPath = path + DurableFile.TemporarySuffix;
            ValidationFinding finding = Finding(ValidationSeverity.Error);
            const string original = "unknown|other|field";
            try
            {
                File.WriteAllText(path, original);
                Assert.IsTrue(
                    DurableFile.TryOpenStagingOwnership(
                        temporaryPath,
                        out FileStream writer,
                        out Exception error
                    ),
                    error?.ToString()
                );
                using (writer)
                {
                    Assert.IsFalse(
                        ValidationSuppressionFile.TryChange(
                            path,
                            finding.Id,
                            finding,
                            true,
                            out Func<string> refusedUndo,
                            out string failure
                        )
                    );
                    Assert.IsTrue(refusedUndo == null);
                    StringAssert.Contains("Could not save suppression", failure);
                    Assert.AreEqual(original, File.ReadAllText(path));
                }

                Assert.IsTrue(
                    ValidationSuppressionFile.TryChange(
                        path,
                        finding.Id,
                        finding,
                        true,
                        out Func<string> undo,
                        out string applyError
                    ),
                    applyError
                );
                Assert.IsTrue(undo != null);
                string published = File.ReadAllText(path);
                ValidationSuppressions parsed = ValidationSuppressions.Parse(published);
                Assert.IsTrue(parsed.IsSuppressed(in finding));

                const string externalEdit = "another|rule|path";
                File.WriteAllText(path, externalEdit);
                StringAssert.Contains("The suppression file changed", undo());
                Assert.AreEqual(externalEdit, File.ReadAllText(path));

                File.WriteAllText(path, published);
                Assert.IsTrue(
                    DurableFile.TryOpenStagingOwnership(temporaryPath, out writer, out error),
                    error?.ToString()
                );
                using (writer)
                {
                    StringAssert.Contains("Could not undo suppression", undo());
                    Assert.AreEqual(published, File.ReadAllText(path));
                }

                Assert.IsTrue(undo() == null);
                Assert.AreEqual(original, File.ReadAllText(path));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void SuppressionWindowRetainsUndoAfterWriterContention()
        {
            string directory = Path.Combine(
                Application.temporaryCachePath,
                Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "ValidationSuppressions.txt");
            string temporaryPath = path + DurableFile.TemporarySuffix;
            const string original = "unknown|another|field";
            ValidationFinding finding = Finding(ValidationSeverity.Error);
            ValidationWindow window = Track(ScriptableObject.CreateInstance<ValidationWindow>());
            try
            {
                File.WriteAllText(path, original);
                Assert.IsTrue(
                    ValidationSuppressionFile.TryChange(
                        path,
                        finding.Id,
                        finding,
                        true,
                        out Func<string> undo,
                        out string applyError
                    ),
                    applyError
                );
                window.ShowSuppressionUndo("Issue suppressed.", undo);
                VisualElement toast = window.rootVisualElement.Q(className: "sentinel-toast");
                Assert.IsTrue(toast != null);
                Assert.AreEqual("Undo", toast.Q<Button>().text);
                string published = File.ReadAllText(path);
                Assert.IsTrue(
                    DurableFile.TryOpenStagingOwnership(
                        temporaryPath,
                        out FileStream writer,
                        out Exception error
                    ),
                    error?.ToString()
                );
                using (writer)
                {
                    window.UndoLastChange();
                    StringAssert.Contains("Could not undo suppression", window._status);
                    Assert.AreEqual("Undo", toast.Q<Button>().text);
                    Assert.AreEqual(published, File.ReadAllText(path));
                }

                window.UndoLastChange();
                Assert.AreEqual("Suppression change undone.", window._status);
                Assert.AreNotEqual("Undo", toast.Q<Button>().text);
                Assert.AreEqual(original, File.ReadAllText(path));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void JUnitEscapesDataAndKeepsSuppressedFindings()
        {
            ValidationFinding finding = Finding(ValidationSeverity.Error);
            ValidationRun run = Run(finding);
            XmlDocument document = new XmlDocument();
            document.LoadXml(
                ValidationWorkspaceReport.ToJUnit(
                    run,
                    ValidationSuppressions.Empty,
                    ValidationSeverity.Error
                )
            );
            Assert.AreEqual("1", document.DocumentElement.GetAttribute("failures"));
            Assert.AreEqual(
                finding.Message,
                document.SelectSingleNode("//failure").Attributes["message"].Value
            );
            document.LoadXml(
                ValidationWorkspaceReport.ToJUnit(
                    run,
                    ValidationSuppressions.Parse(finding.Id),
                    ValidationSeverity.Error
                )
            );
            Assert.AreEqual("0", document.DocumentElement.GetAttribute("failures"));
            Assert.AreEqual("1", document.DocumentElement.GetAttribute("skipped"));
            Assert.IsTrue(document.SelectSingleNode("//testcase/skipped") != null);
        }

        [Test]
        public void JUnitThresholdDoesNotTurnWarningsIntoErrors()
        {
            ValidationRun run = Run(Finding(ValidationSeverity.Warning));
            XmlDocument document = new XmlDocument();
            document.LoadXml(
                ValidationWorkspaceReport.ToJUnit(run, null, ValidationSeverity.Error)
            );
            Assert.AreEqual("0", document.DocumentElement.GetAttribute("failures"));
            document.LoadXml(
                ValidationWorkspaceReport.ToJUnit(run, null, ValidationSeverity.Warning)
            );
            Assert.AreEqual("1", document.DocumentElement.GetAttribute("failures"));
        }

        [Test]
        public void JUnitRefusesToRepresentUnexercisedRunAsSuccessfulCoverage()
        {
            ValidationRun run = new ValidationRun(new IValidationRule[0], new ValidationTarget[0]);
            XmlDocument document = new XmlDocument();
            document.LoadXml(
                ValidationWorkspaceReport.ToJUnit(run, null, ValidationSeverity.Error)
            );
            Assert.AreEqual("1", document.DocumentElement.GetAttribute("errors"));
            Assert.IsTrue(document.SelectSingleNode("//error") != null);
        }

        [Test]
        public void JUnitPreservesFindingOrder()
        {
            ValidationFinding first = new ValidationFinding(
                "first",
                ValidationSeverity.Info,
                null,
                "guid",
                "Assets/First.asset",
                "one",
                "First message"
            );
            ValidationFinding second = new ValidationFinding(
                "second",
                ValidationSeverity.Warning,
                null,
                "guid",
                "Assets/Second.asset",
                "two",
                "Second message"
            );
            XmlDocument document = new XmlDocument();

            document.LoadXml(
                ValidationWorkspaceReport.ToJUnit(
                    Run(first, second),
                    null,
                    ValidationSeverity.Error
                )
            );

            XmlNodeList cases = document.SelectNodes("//testcase");
            Assert.AreEqual(2, cases.Count);
            Assert.AreEqual("first", cases[0].Attributes["classname"].Value);
            Assert.AreEqual("second", cases[1].Attributes["classname"].Value);
        }

        private sealed class ReportRule : IValidationRule
        {
            public string RuleId => "test.report";
            public string DisplayName => "Report fixture";

            private readonly ValidationFinding _finding;

            internal ReportRule(ValidationFinding finding)
            {
                _finding = finding;
            }

            public bool AppliesTo(in ValidationTarget target)
            {
                return true;
            }

            public void Validate(
                in ValidationTarget target,
                Object asset,
                List<ValidationFinding> findings
            )
            {
                findings.Add(_finding);
            }
        }
    }
}
