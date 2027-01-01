// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using System.Collections.Generic;
    using Utils;

    /// <summary>Checks never-active handlers and stat recipients when Unity skips OnDestroy.</summary>
    internal static class PendingEffectCleanup
    {
        private const int PendingChecksPerFrame = 64;

        private static readonly Action CheckPending = PollPending;
#if UNITY_EDITOR
        private static readonly UnityEditor.EditorApplication.CallbackFunction CheckEditor =
            CheckInEditMode;
        private static bool _editorSubscribed;
#endif
        private static readonly LinkedList<Action> Pending = new();

        internal static void Watch(LinkedListNode<Action> check)
        {
            if (check.List != null)
            {
                return;
            }

            Pending.AddLast(check);
            if (Pending.Count == 1)
            {
                PoolMaintenanceRunner.OnBeforeMaintenance += CheckPending;
                PoolMaintenanceRunner.RequestPendingChecks();
#if UNITY_EDITOR
                // Play mode can end without a domain reload while a target is pending.
                if (!_editorSubscribed)
                {
                    UnityEditor.EditorApplication.update += CheckEditor;
                    _editorSubscribed = true;
                }
#endif
            }
        }

        internal static void Cancel(LinkedListNode<Action> check)
        {
            if (check?.List == null)
            {
                return;
            }

            Pending.Remove(check);
            if (Pending.Count == 0)
            {
                PoolMaintenanceRunner.OnBeforeMaintenance -= CheckPending;
            }
        }

#if UNITY_EDITOR
        private static void CheckInEditMode()
        {
            // Wait for the update before detaching to avoid rebuilding the editor delegate per hold.
            if (Pending.Count == 0)
            {
                UnityEditor.EditorApplication.update -= CheckEditor;
                _editorSubscribed = false;
            }
            else if (!UnityEngine.Application.isPlaying)
            {
                PollPending();
            }
        }
#endif

        private static void PollPending()
        {
            int remaining = Math.Min(PendingChecksPerFrame, Pending.Count);
            // Advance before notifying. Teardown can retire another owner or start a new one.
            while (0 < remaining-- && Pending.First is LinkedListNode<Action> node)
            {
                Pending.RemoveFirst();
                Pending.AddLast(node);
                node.Value();
            }
        }
    }
}
