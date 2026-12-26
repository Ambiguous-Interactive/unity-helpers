// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System.Collections.Generic;
    using UnityEngine;

    /*
        Only Unity can tell when a YieldInstruction such as WaitForSeconds ends. This owner waits
        for them on behalf of tasks. CoroutineHandler is not used, because StopAllCoroutines on it would
        leave those tasks waiting forever.
    */
    internal sealed class CoroutineTaskRunner : RuntimeSingleton<CoroutineTaskRunner>
    {
        private readonly Dictionary<CoroutineTaskSource, Coroutine> _sources = new();

        private bool _isDestroyed;

        /* There is none, for example, while the application quits. */
        internal static bool TryGetActive(out CoroutineTaskRunner runner)
        {
            runner = Instance;
            return runner != null && !runner._isDestroyed && runner.gameObject.activeInHierarchy;
        }

        internal void Run(CoroutineTaskSource source)
        {
            _sources[source] = StartCoroutine(source);
        }

        internal void Forget(CoroutineTaskSource source)
        {
            _ = _sources.Remove(source);
        }

        protected override void OnDestroy()
        {
            _isDestroyed = true;
            StopSources();
            base.OnDestroy();
        }

        /* Unity stops the coroutines of a deactivated object, but not those of a disabled component. */
        private void OnDisable()
        {
            if (!gameObject.activeInHierarchy)
            {
                StopSources();
            }
        }

        private void StopSources()
        {
            if (RuntimeSingletonRegistry.IsApplicationQuitting)
            {
                return;
            }

            using PooledResource<List<CoroutineTaskSource>> lease =
                Buffers<CoroutineTaskSource>.List.Get(out List<CoroutineTaskSource> stopped);
            stopped.AddRange(_sources.Keys);
            _sources.Clear();
            foreach (CoroutineTaskSource source in stopped)
            {
                source.StopRunByUnity();
            }
        }
    }
}
