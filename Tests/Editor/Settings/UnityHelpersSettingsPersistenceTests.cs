// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Settings
{
#if UNITY_EDITOR
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Editor.Settings;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    public sealed class UnityHelpersSettingsPersistenceTests : CommonTestBase
    {
        private const int LockHoldMilliseconds = 1000;

        [Test]
        public void TryPersistRetriesPastABriefLockAndWritesTheAsset()
        {
            RequireWindowsFileSharing();

            string marker = $"SharedPersistenceProbe{Guid.NewGuid():N}";
            TextAsset asset = Track(new TextAsset(marker));
            string path = $"Temp/SettingsAssetPersistenceProbe{Guid.NewGuid():N}.asset";
            File.WriteAllText(path, "seed");
            Task release = null;

            try
            {
                FileStream holder = new(path, FileMode.Open, FileAccess.Read, FileShare.None);
                release = Task.Run(() =>
                {
                    Thread.Sleep(LockHoldMilliseconds);
                    holder.Dispose();
                });

                Stopwatch elapsed = Stopwatch.StartNew();
                bool persisted = SettingsAssetPersistence.TryPersist(
                    asset,
                    path,
                    out Exception error
                );
                elapsed.Stop();

                Assert.IsTrue(
                    persisted,
                    $"TryPersist failed after {elapsed.ElapsedMilliseconds} ms: {error}"
                );
                Assert.IsTrue(error == null, $"Unexpected error: {error}");
                Assert.That(
                    elapsed.ElapsedMilliseconds,
                    Is.GreaterThanOrEqualTo(LockHoldMilliseconds / 2)
                );
                StringAssert.Contains(marker, File.ReadAllText(path));
            }
            finally
            {
                release?.Wait();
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
                Is.LessThan(SettingsAssetPersistence.WriteRetryDelayMilliseconds * 20),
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
                    Is.LessThan(SettingsAssetPersistence.WriteRetryDelayMilliseconds * 20),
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
        public void SaveSettingsPersistsWithoutErrorWhenSettingsFileIsBrieflyLocked()
        {
            RequireWindowsFileSharing();

            UnityHelpersSettings settings = UnityHelpersSettings.instance;
            bool originalStartCollapsed = settings.WGroupFoldoutsStartCollapsed;
            string originalDirectory = settings._failedTestsOutputDirectory;
            string marker = $"LockedPersistenceProbe{Guid.NewGuid():N}";
            Task release = null;

            try
            {
                settings.SaveSettings();
                FileStream holder = new(
                    UnityHelpersSettings.ProjectSettingsPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.None
                );
                release = Task.Run(() =>
                {
                    Thread.Sleep(LockHoldMilliseconds);
                    holder.Dispose();
                });

                settings._failedTestsOutputDirectory = marker;
                settings.WGroupFoldoutsStartCollapsed = !originalStartCollapsed;

                Assert.That(
                    settings.WGroupFoldoutsStartCollapsed,
                    Is.EqualTo(!originalStartCollapsed)
                );
                release.Wait();
                StringAssert.Contains(
                    marker,
                    File.ReadAllText(UnityHelpersSettings.ProjectSettingsPath)
                );
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                if (release != null)
                {
                    release.Wait();
                }

                settings._failedTestsOutputDirectory = originalDirectory;
                settings.WGroupFoldoutsStartCollapsed = originalStartCollapsed;
                settings.SaveSettings();
            }
        }

        // Only Windows enforces FileShare.None against a rename over the locked file.
        private static void RequireWindowsFileSharing()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Assert.Ignore("Windows file-sharing locks are required.");
            }
        }
    }
#endif
}
