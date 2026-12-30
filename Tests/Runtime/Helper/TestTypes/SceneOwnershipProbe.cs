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

        /// <summary>
        /// Gets whether the object was active in the hierarchy when its parent changed.
        /// </summary>
        public bool WasActiveDuringParentChange { get; private set; }

        [SerializeField]
        internal GameObject signalBeforeSelfDestruction;

        private void OnTransformParentChanged()
        {
            if (gameObject.activeInHierarchy)
            {
                WasActiveDuringParentChange = true;
            }
        }

        private void Awake()
        {
            if (signalBeforeSelfDestruction != null)
            {
                signalBeforeSelfDestruction.SetActive(false);
                // This fixture exercises the loss of the clone before Instantiate can return.
                DestroyImmediate(gameObject);
                return;
            }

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
