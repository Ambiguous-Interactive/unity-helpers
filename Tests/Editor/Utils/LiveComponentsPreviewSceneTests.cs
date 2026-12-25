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
        [TestCase(false)]
        [TestCase(true)]
        public void CopiesLeaveOutObjectsInPreviewScenes(bool search)
        {
            Light moved = Track(new GameObject("Moved")).AddComponent<Light>();
            List<Light> actual = new();
            LiveComponents<Light>.CopyTo(actual);
            Assert.IsTrue(actual.Contains(moved));
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                Light added = Track(new GameObject("Added")).AddComponent<Light>();
                SceneManager.MoveGameObjectToScene(moved.gameObject, preview);
                SceneManager.MoveGameObjectToScene(added.gameObject, preview);
                if (search)
                {
                    LiveComponents<Light>.CopyToAllocating(actual);
                }
                else
                {
                    LiveComponents<Light>.CopyTo(actual);
                }
                Assert.IsFalse(actual.Contains(moved));
                Assert.IsFalse(actual.Contains(added));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }
    }
}
