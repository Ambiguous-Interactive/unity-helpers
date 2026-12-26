// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using UnityEngine;
    using UnityEngine.SceneManagement;

    internal sealed class SceneOwnershipProbe : MonoBehaviour
    {
        public Scene SceneInAwake { get; private set; }
        public Scene ActiveSceneInAwake { get; private set; }
        public Scene SceneWhenEnabled { get; private set; }
        public bool WasRootInAwake { get; private set; }

        private void Awake()
        {
            SceneInAwake = gameObject.scene;
            ActiveSceneInAwake = SceneManager.GetActiveScene();
            WasRootInAwake = transform.parent == null;
        }

        private void OnEnable()
        {
            SceneWhenEnabled = gameObject.scene;
        }
    }
}
