// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_6000_0_OR_NEWER
#define UNH_HAS_INSTANTIATE_PARAMETERS
#endif

namespace WallstopStudios.UnityHelpers.Core.Helper.Scenes
{
    using Extension;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using Object = UnityEngine.Object;
#if UNITY_EDITOR
    using UnityEditor.SceneManagement;
#endif

    /// <summary>
    /// Places runtime roots in their owner's scene without changing the active scene.
    /// </summary>
    public static class SceneOwnership
    {
        /// <summary>
        /// Clones a GameObject or Component as a root in a loaded scene before its Awake runs.
        /// </summary>
        /// <remarks>
        /// Call on the main thread in play mode. The clone keeps the original's local pose and
        /// <c>activeSelf</c> value. A scene can still be loading during its owner's Awake.
        /// When a temporary parent is needed, the clone stays inactive until it is detached.
        /// Editor preview scenes cannot supply or receive clones.
        /// If Awake calls <c>Object.Destroy</c>, Unity can defer destruction. This method can
        /// return the clone in that case. Check it again before using it in a later frame.
        /// </remarks>
        /// <returns>
        /// The clone, or null outside play mode, for an unavailable scene, or for a missing,
        /// destroyed or unsupported original. Also returns null if the clone is already gone
        /// when creation finishes, for example after <c>DestroyImmediate</c> in Awake.
        /// </returns>
        public static T InstantiateIn<T>(this Scene scene, T original)
            where T : Object
        {
            if (
                !Application.isPlaying
                || !IsLoaded(scene)
                || original == null
                || (original is not GameObject && original is not Component)
            )
            {
                return null;
            }

#if UNITY_EDITOR
            // A prefab asset can be a template without belonging to a loaded scene.
            if (EditorSceneManager.IsPreviewSceneObject(original))
            {
                return null;
            }
#endif

#if UNH_HAS_INSTANTIATE_PARAMETERS
            if (!scene.IsPersistentScene())
            {
                InstantiateParameters parameters = new() { scene = scene };
                try
                {
                    return Object.Instantiate(original, parameters);
                }
                catch (UnityException)
                {
                    // Unity reports a clone destroyed in Awake as an instantiation failure.
                    return null;
                }
            }
#endif

            // A temporary inactive parent defers Awake until the clone becomes a root.
            GameObject staging = new(nameof(SceneOwnership));
            try
            {
                staging.SetActive(false);
                if (!PlaceRoot(staging, scene))
                {
                    return null;
                }

                T clone;
                try
                {
                    clone = Object.Instantiate(original, staging.transform, false);
                }
                catch (UnityException)
                {
                    return null;
                }

                if (clone == null)
                {
                    return null;
                }

                GameObject root = clone is Component component
                    ? component.gameObject
                    : clone as GameObject;
                // Destroying a clone in Awake while SetParent is still running can crash Unity.
                bool activate = root.activeSelf;
                if (activate)
                {
                    root.SetActive(false);
                }
                root.transform.SetParent(null, false);
                if (activate && root != null)
                {
                    root.SetActive(true);
                }
                return clone == null ? null : clone;
            }
            finally
            {
                staging.Destroy();
            }
        }

        /// <summary>
        /// Tries to clone a GameObject or Component in a loaded scene before its Awake runs.
        /// </summary>
        /// <remarks>
        /// Uses the same play-mode and scene rules as <see cref="InstantiateIn{T}"/>.
        /// If Awake schedules destruction with <c>Object.Destroy</c>, this method can still
        /// return true. Check the clone again before using it in a later frame.
        /// </remarks>
        /// <param name="scene">The destination scene.</param>
        /// <param name="original">The GameObject or Component to clone.</param>
        /// <param name="clone">The clone on success, or null on failure.</param>
        /// <returns>True if the clone exists when this method returns.</returns>
        public static bool TryInstantiateIn<T>(this Scene scene, T original, out T clone)
            where T : Object
        {
            T instance = scene.InstantiateIn(original);
            if (instance != null)
            {
                clone = instance;
                return true;
            }

            clone = null;
            return false;
        }

        /// <summary>
        /// Moves a runtime root into its owner's loaded scene, including DontDestroyOnLoad.
        /// </summary>
        /// <remarks>
        /// Call on the main thread in play mode. Existing children stay with their parent.
        /// Roots cannot move into or out of Editor preview scenes.
        /// </remarks>
        /// <returns>
        /// True if the root already belonged to the scene or the move succeeded.
        /// </returns>
        public static bool KeepInSceneOf(this GameObject root, GameObject owner)
        {
            if (
                !Application.isPlaying
                || root == null
                || owner == null
                || root.transform.parent != null
                || !IsLoaded(root.scene)
            )
            {
                return false;
            }

            Scene destination = owner.scene;
            return IsLoaded(destination) && PlaceRoot(root, destination);
        }

        private static bool IsLoaded(Scene scene)
        {
            return scene.IsValidNonPreviewScene() && scene.isLoaded;
        }

        private static bool PlaceRoot(GameObject root, Scene destination)
        {
            if (root.scene == destination)
            {
                return true;
            }

            if (destination.IsPersistentScene())
            {
                Object.DontDestroyOnLoad(root);
            }
            else
            {
                SceneManager.MoveGameObjectToScene(root, destination);
            }

            return root != null && root.scene == destination;
        }
    }
}
