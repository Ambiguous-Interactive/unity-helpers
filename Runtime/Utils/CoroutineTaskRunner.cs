// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using UnityEngine;

    /*
        Only Unity can tell when a YieldInstruction such as WaitForSeconds ends. This owner waits
        for them on behalf of tasks. CoroutineHandler is not used, because StopAllCoroutines on it would
        leave those tasks waiting forever.
    */
    internal sealed class CoroutineTaskRunner : RuntimeSingleton<CoroutineTaskRunner>
    {
        private readonly Dictionary<TaskCompletionSource<bool>, Coroutine> _waits = new();

        private bool _isDestroyed;

        /* Without a runner, for example while the application quits, this only waits for the next step. */
        internal static Task WaitFor(YieldInstruction instruction)
        {
            CoroutineTaskRunner runner = Instance;
            if (runner == null || runner._isDestroyed || !runner.gameObject.activeInHierarchy)
            {
                return YieldOnce();
            }

            /*
                The continuation runs inside Unity's coroutine step on purpose, so that code after
                WaitForEndOfFrame or WaitForFixedUpdate still runs in that part of the frame.
            */
            TaskCompletionSource<bool> wait = new();
            Coroutine coroutine = runner.StartCoroutine(runner.Wait(instruction, wait));
            if (!wait.Task.IsCompleted)
            {
                runner._waits.Add(wait, coroutine);
            }

            return wait.Task;
        }

        private static async Task YieldOnce()
        {
            await Task.Yield();
        }

        protected override void OnDestroy()
        {
            _isDestroyed = true;
            CancelWaits();
            base.OnDestroy();
        }

        /* Unity stops the coroutines of a deactivated object, but not those of a disabled component. */
        private void OnDisable()
        {
            if (!gameObject.activeInHierarchy)
            {
                CancelWaits();
            }
        }

        private void CancelWaits()
        {
            if (RuntimeSingletonRegistry.IsApplicationQuitting)
            {
                return;
            }

            using PooledResource<List<TaskCompletionSource<bool>>> lease = Buffers<
                TaskCompletionSource<bool>
            >.List.Get(out List<TaskCompletionSource<bool>> unfinished);
            unfinished.AddRange(_waits.Keys);
            _waits.Clear();
            foreach (TaskCompletionSource<bool> wait in unfinished)
            {
                wait.TrySetCanceled();
            }
        }

        private IEnumerator Wait(YieldInstruction instruction, TaskCompletionSource<bool> wait)
        {
            yield return instruction;
            _waits.Remove(wait);
            wait.TrySetResult(true);
        }
    }
}
