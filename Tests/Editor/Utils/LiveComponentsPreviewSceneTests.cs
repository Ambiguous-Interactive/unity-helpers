// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class LiveComponentsPreviewSceneTests : CommonTestBase
    {
        private static bool Copies(bool search, Light expected)
        {
            List<Light> actual = new();
            if (search)
            {
                LiveComponents<Light>.CopyToAllocating(actual);
            }
            else
            {
                LiveComponents<Light>.CopyTo(actual);
            }
            return actual.Contains(expected);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CopiesLeaveOutObjectsInPreviewScenes(bool search)
        {
            Light moved = Track(new GameObject("Moved")).AddComponent<Light>();
            Scene main = moved.gameObject.scene;
            Assert.IsTrue(Copies(false, moved));
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                Light added = Track(new GameObject("Added")).AddComponent<Light>();
                SceneManager.MoveGameObjectToScene(moved.gameObject, preview);
                SceneManager.MoveGameObjectToScene(added.gameObject, preview);
                Assert.IsFalse(Copies(search, moved));
                Assert.IsFalse(Copies(search, added));
                SceneManager.MoveGameObjectToScene(moved.gameObject, main);
                Assert.IsTrue(Copies(search, moved));
                Assert.IsTrue(Copies(!search, moved));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }
    }
}
