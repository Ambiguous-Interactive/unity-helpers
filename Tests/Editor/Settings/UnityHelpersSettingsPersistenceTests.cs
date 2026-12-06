// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Settings
{
#if UNITY_EDITOR
    using System;
    using System.IO;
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
        [UnityPlatform(RuntimePlatform.WindowsEditor)]
        public void SaveSettingsPersistsWithoutErrorWhenSettingsFileIsBrieflyLocked()
        {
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
    }
#endif
}
