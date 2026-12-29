// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.AssetProcessors;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [Category("Integration")]
    [Category("Slow")]
    public sealed class UnityObjectNameComparerAssetTests : CommonTestBase
    {
        [TearDown]
        public void RemoveTestAsset()
        {
            CleanupTrackedFoldersAndAssets();
            AssetPostprocessorDeferralTestAccess.Flush();
        }

        [Test]
        public void UnloadedAssetSortsBeforeItsLiveReplacement()
        {
            string path = "Assets/NameOrder-" + Guid.NewGuid().ToString("N") + ".asset";
            TrackAssetPath(path);
            DummyAsset original = CreateScriptableObject<DummyAsset>();
            ExecuteWithImmediateImport(
                () => AssetDatabase.CreateAsset(original, path),
                refreshBefore: false
            );
            AssetPostprocessorDeferralTestAccess.Flush();
            Resources.UnloadAsset(original);
            DummyAsset reloaded = Track(AssetDatabase.LoadAssetAtPath<DummyAsset>(path));

            Assert.IsTrue(original == null);
            Assert.IsTrue(reloaded != null);
            UnityObjectNameComparer<DummyAsset> comparer =
                UnityObjectNameComparer<DummyAsset>.Instance;
            Assert.AreEqual(0, comparer.Compare(original, null));
            Assert.Less(comparer.Compare(null, reloaded), 0);
            Assert.Less(comparer.Compare(original, reloaded), 0);
            Assert.Greater(comparer.Compare(reloaded, original), 0);
        }
    }
}
