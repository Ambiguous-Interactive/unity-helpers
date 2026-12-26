// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Settings
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Editor.Settings;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    public sealed class UnityHelpersSettingsPersistenceTests : CommonTestBase
    {
        private const int ImmediateFailureLimitMilliseconds = 1000;

        // Only Windows enforces FileShare.None against a rename over the locked file.
        private static void RequireWindowsFileSharing()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Assert.Ignore("Windows file-sharing locks are required.");
            }
        }

        private static IEnumerator WaitForDeferredSave(UnityHelpersSettings settings)
        {
            Stopwatch wait = Stopwatch.StartNew();
            while (settings.HasDeferredSave && wait.Elapsed.TotalSeconds < 5)
            {
                yield return null;
            }
            Assert.IsFalse(settings.HasDeferredSave);
        }

        private static UnityHelpersSettings LoadAsNewSession()
        {
            SettingsAssetPersistenceTestAccess.ForgetLoaded(
                UnityHelpersSettings.ProjectSettingsPath
            );
            UnityHelpersSettingsTestAccess.ClearCachedSerializedObject();
            UnityEngine.Object.DestroyImmediate(UnityHelpersSettings.instance); // UNH-SUPPRESS UNH001: Unity loads the singleton again from its file.
            return UnityHelpersSettings.instance;
        }

        [TestCase(null)]
        [TestCase(nameof(UnityHelpersSettings._failedTestsOutputDirectory))]
        public void SettingsFileThatDoesNotLoadIsKept(string conflictedField)
        {
            const string path = UnityHelpersSettings.ProjectSettingsPath;
            UnityHelpersSettings.instance.SaveSettings();
            string saved = File.ReadAllText(path);
            string broken = SettingsAssetPersistenceTestAccess.AddConflict(saved, conflictedField);
            Assert.AreNotEqual(saved, broken);
            // Unity reports the file it cannot parse as well.
            LogAssert.ignoreFailingMessages = true;
            try
            {
                File.WriteAllText(path, broken);
                UnityHelpersSettings settings = LoadAsNewSession();
                using (EditorLogScope logs = new())
                {
                    settings.SaveAfterLoad(false);
                    settings.SaveSettings();
                    Assert.AreEqual(
                        1,
                        logs.Errors.Count(record => record.Condition.Contains(path))
                    );
                }
                Assert.AreEqual(broken, File.ReadAllText(path));
            }
            finally
            {
                File.WriteAllText(path, saved);
                LoadAsNewSession();
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test]
        public void SettingsFileThatLoadsIsSavedAgain()
        {
            const string path = UnityHelpersSettings.ProjectSettingsPath;
            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            string original = settings._failedTestsOutputDirectory;
            string marker = $"Loaded{Guid.NewGuid():N}";
            settings.SaveSettings();
            try
            {
                settings = LoadAsNewSession();
                settings._failedTestsOutputDirectory = marker;
                settings.SaveSettings();

                StringAssert.Contains(marker, File.ReadAllText(path));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                settings._failedTestsOutputDirectory = original;
                settings.SaveSettings();
            }
        }

        [Test]
        public void SettingsFileWithOtherLineEndsIsSavedAgain()
        {
            const string path = UnityHelpersSettings.ProjectSettingsPath;
            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            string original = settings._failedTestsOutputDirectory;
            string marker = $"LineEnds{Guid.NewGuid():N}";
            settings.SaveSettings();
            try
            {
                File.WriteAllText(path, File.ReadAllText(path).Replace("\n", "\r\n"));
                settings._failedTestsOutputDirectory = marker;
                settings.SaveSettings();

                StringAssert.Contains(marker, File.ReadAllText(path));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                settings._failedTestsOutputDirectory = original;
                settings.SaveSettings();
            }
        }

        [Test]
        public void SettingsFileThatAnotherEditorSavedAlikeIsNotAConflict()
        {
            const string path = UnityHelpersSettings.ProjectSettingsPath;
            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            string original = settings._failedTestsOutputDirectory;
            settings.SaveSettings();
            string before = File.ReadAllText(path);
            try
            {
                settings._failedTestsOutputDirectory = $"Shared{Guid.NewGuid():N}";
                settings.SaveSettings();
                string after = File.ReadAllText(path);
                Assert.AreNotEqual(before, after);

                File.WriteAllText(path, before);
                SettingsAssetPersistenceTestAccess.NoteRestored(path);
                File.WriteAllText(path, after);
                settings.SaveSettings();
                Assert.AreEqual(after, File.ReadAllText(path));

                settings._failedTestsOutputDirectory = original;
                settings.SaveSettings();
                Assert.AreEqual(before, File.ReadAllText(path));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                File.WriteAllText(path, before);
                SettingsAssetPersistenceTestAccess.NoteRestored(path);
                settings._failedTestsOutputDirectory = original;
            }
        }

        [Test]
        public void SettingsFileChangedAfterLoadIsKept()
        {
            const string path = UnityHelpersSettings.ProjectSettingsPath;
            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            string original = settings._failedTestsOutputDirectory;
            settings.SaveSettings();
            string saved = File.ReadAllText(path);
            string newer = saved + "# newer\n";
            try
            {
                File.WriteAllText(path, newer);
                settings._failedTestsOutputDirectory = $"Older{Guid.NewGuid():N}";
                LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(path)));
                settings.SaveSettings();
                settings.SaveSettings();

                Assert.AreEqual(newer, File.ReadAllText(path));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                File.WriteAllText(path, saved);
                settings._failedTestsOutputDirectory = original;
                settings.SaveSettings();
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SettingsFileThatWasLockedAfterLoadIsKeptWhenItChanged(bool changed)
        {
            RequireWindowsFileSharing();
            const string path = UnityHelpersSettings.ProjectSettingsPath;
            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            string original = settings._failedTestsOutputDirectory;
            settings.SaveSettings();
            string saved = File.ReadAllText(path);
            string newer = saved + "# newer\n";
            string marker = $"Locked{Guid.NewGuid():N}";
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    SettingsAssetPersistenceTestAccess.NoteRestored(path);
                }
                if (changed)
                {
                    File.WriteAllText(path, newer);
                    File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
                    LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(path)));
                }
                settings._failedTestsOutputDirectory = marker;
                settings.SaveSettings();

                string kept = File.ReadAllText(path);
                Assert.AreEqual(changed, string.Equals(newer, kept, StringComparison.Ordinal));
                Assert.AreEqual(!changed, kept.Contains(marker));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                File.WriteAllText(path, saved);
                SettingsAssetPersistenceTestAccess.NoteRestored(path);
                settings._failedTestsOutputDirectory = original;
                settings.SaveSettings();
            }
        }

        [Test]
        public void TryPersistReportsContentionBeforeReleaseAndAllowsTheNextSave()
        {
            RequireWindowsFileSharing();

            string marker = $"SharedPersistenceProbe{Guid.NewGuid():N}";
            TextAsset asset = Track(new TextAsset(marker));
            string path = $"Temp/SettingsAssetPersistenceProbe{Guid.NewGuid():N}.asset";
            File.WriteAllText(path, "seed");

            try
            {
                using (
                    FileStream holder = new(path, FileMode.Open, FileAccess.Read, FileShare.None)
                )
                {
                    Stopwatch elapsed = Stopwatch.StartNew();
                    bool persisted = SettingsAssetPersistence.TryPersist(
                        asset,
                        path,
                        out Exception error
                    );
                    elapsed.Stop();
                    Assert.IsFalse(persisted);
                    Assert.IsInstanceOf<IOException>(error);
                    Assert.That(
                        elapsed.ElapsedMilliseconds,
                        Is.LessThan(ImmediateFailureLimitMilliseconds)
                    );
                }
                Assert.AreEqual("seed", File.ReadAllText(path));
                Assert.IsTrue(
                    SettingsAssetPersistence.TryPersist(asset, path, out Exception failure),
                    failure?.ToString()
                );
                StringAssert.Contains(marker, File.ReadAllText(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void TryPersistFailsWithoutRetryingANonTransientError()
        {
            TextAsset asset = Track(new TextAsset("probe"));

            Stopwatch elapsed = Stopwatch.StartNew();
            bool persisted = SettingsAssetPersistence.TryPersist(
                asset,
                "Temp/bad\0name.asset",
                out Exception error
            );
            elapsed.Stop();

            Assert.IsFalse(persisted);
            Assert.IsTrue(error != null);
            Assert.That(
                elapsed.ElapsedMilliseconds,
                Is.LessThan(ImmediateFailureLimitMilliseconds),
                $"Non-transient {error?.GetType().Name} was retried."
            );
        }

        [Test]
        public void TryPersistFailsWithoutRetryingAReadOnlyAsset()
        {
            RequireWindowsFileSharing();

            TextAsset asset = Track(new TextAsset("probe"));
            string path = $"Temp/SettingsAssetPersistenceReadOnly{Guid.NewGuid():N}.asset";
            File.WriteAllText(path, "seed");
            File.SetAttributes(path, FileAttributes.ReadOnly);

            try
            {
                Stopwatch elapsed = Stopwatch.StartNew();
                bool persisted = SettingsAssetPersistence.TryPersist(
                    asset,
                    path,
                    out Exception error
                );
                elapsed.Stop();

                Assert.IsFalse(persisted, "A read-only asset was overwritten.");
                Assert.IsTrue(error != null);
                Assert.That(
                    elapsed.ElapsedMilliseconds,
                    Is.LessThan(ImmediateFailureLimitMilliseconds),
                    $"Read-only {error?.GetType().Name} was retried."
                );
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }

        [Test]
        public void SaveSettingsWritesInMemoryValuesToProjectSettingsFile()
        {
            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            string originalDirectory = settings._failedTestsOutputDirectory;
            string marker = $"PersistenceProbe{Guid.NewGuid():N}";

            try
            {
                settings._failedTestsOutputDirectory = marker;
                settings.SaveSettings();

                string persisted = File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath);
                StringAssert.Contains(marker, persisted);
            }
            finally
            {
                settings._failedTestsOutputDirectory = originalDirectory;
                settings.SaveSettings();
            }
        }

        [Test]
        public void FreshSaveSupersedesDeferredSettings()
        {
            RequireWindowsFileSharing();
            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            string original = settings._failedTestsOutputDirectory;
            string marker = $"Latest{Guid.NewGuid():N}";
            try
            {
                settings.SaveSettings();
                using (
                    FileStream holder = new(
                        UnityHelpersSettings.ProjectSettingsPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.None
                    )
                )
                {
                    settings._failedTestsOutputDirectory = $"Earlier{Guid.NewGuid():N}";
                    settings.SaveSettings();
                    Assert.IsTrue(settings.HasDeferredSave);
                }
                settings._failedTestsOutputDirectory = marker;
                settings.SaveSettings();
                Assert.IsFalse(settings.HasDeferredSave);
                StringAssert.Contains(
                    marker,
                    File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath)
                );
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                settings._failedTestsOutputDirectory = original;
                settings.SaveSettings();
            }
        }

        [UnityTest]
        public IEnumerator PersistentLockLogsOnceAndLeavesNoDeferredSave()
        {
            RequireWindowsFileSharing();
            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            string original = settings._failedTestsOutputDirectory;
            string marker = $"Contended{Guid.NewGuid():N}";
            try
            {
                settings.SaveSettings();
                string previous = File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath);
                using (
                    FileStream holder = new(
                        UnityHelpersSettings.ProjectSettingsPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.None
                    )
                )
                {
                    settings._failedTestsOutputDirectory = marker;
                    settings.SaveSettings();
                    Assert.IsTrue(settings.HasDeferredSave);
                    LogAssert.Expect(
                        LogType.Error,
                        new Regex("Could not write .*UnityHelpersSettings")
                    );
                    yield return WaitForDeferredSave(settings);
                }
                Assert.AreEqual(
                    previous,
                    File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath)
                );
                settings.SaveSettings();
                Assert.IsFalse(settings.HasDeferredSave);
                StringAssert.Contains(
                    marker,
                    File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath)
                );
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                settings._failedTestsOutputDirectory = original;
                settings.SaveSettings();
            }
        }

        [UnityTest]
        public IEnumerator SaveSettingsAppliesImmediatelyAndPublishesAfterABriefLock()
        {
            RequireWindowsFileSharing();

            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            bool originalStartCollapsed = settings.WGroupFoldoutsStartCollapsed;
            string originalDirectory = settings._failedTestsOutputDirectory;
            string marker = $"LockedPersistenceProbe{Guid.NewGuid():N}";

            try
            {
                settings.SaveSettings();
                string previous = File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath);
                using (
                    FileStream holder = new(
                        UnityHelpersSettings.ProjectSettingsPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.None
                    )
                )
                {
                    settings._failedTestsOutputDirectory = $"First{Guid.NewGuid():N}";
                    Stopwatch elapsed = Stopwatch.StartNew();
                    settings.WGroupFoldoutsStartCollapsed = !originalStartCollapsed;
                    elapsed.Stop();
                    Assert.That(
                        elapsed.ElapsedMilliseconds,
                        Is.LessThan(ImmediateFailureLimitMilliseconds)
                    );
                    Assert.AreEqual(!originalStartCollapsed, settings.WGroupFoldoutsStartCollapsed);
                }
                Assert.AreEqual(
                    previous,
                    File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath)
                );
                Assert.IsTrue(settings.HasDeferredSave);
                settings._failedTestsOutputDirectory = marker;
                yield return WaitForDeferredSave(settings);
                StringAssert.Contains(
                    marker,
                    File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath)
                );
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                settings._failedTestsOutputDirectory = originalDirectory;
                settings.WGroupFoldoutsStartCollapsed = originalStartCollapsed;
                settings.SaveSettings();
            }
        }
    }
#endif
}
