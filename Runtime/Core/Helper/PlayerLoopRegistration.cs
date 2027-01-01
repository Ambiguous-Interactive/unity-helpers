// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using UnityEngine;
    using UnityEngine.LowLevel;

    /// <summary>Installs a group of callbacks together and removes just those callbacks from the current player loop.</summary>
    /// <remarks>Install and dispose on Unity's main thread. Dispose when the owner is disabled.</remarks>
    public sealed class PlayerLoopRegistration : IDisposable
    {
        private OwnedEntry[] _entries;

        private PlayerLoopRegistration(OwnedEntry[] entries)
        {
            _entries = entries;
        }

        /// <summary>Installs all requested callbacks or leaves the loop unchanged.</summary>
        /// <remarks>
        /// Each anchor must identify one child in the current loop. Use distinct, unused marker types
        /// and non-null callbacks. Requests on the same side of one anchor run in request order.
        /// </remarks>
        /// <param name="registration">The owner of the installed callbacks, or null on failure.</param>
        /// <param name="entries">One or more placements in the current loop.</param>
        /// <returns>False for invalid requests, before main thread initialization or from a worker.</returns>
        public static bool TryInstall(
            out PlayerLoopRegistration registration,
            params LoopEntry[] entries
        )
        {
            if (!UnityMainThreadGuard.IsInitialized || !UnityMainThreadGuard.IsMainThread)
            {
                registration = null;
                return false;
            }

            PlayerLoopRegistration installed = null;
            try
            {
                PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
                if (!TryInsert(ref loop, entries, out installed))
                {
                    registration = null;
                    return false;
                }

                PlayerLoop.SetPlayerLoop(loop);
                registration = installed;
                return true;
            }
            catch (Exception exception)
            {
                installed?.Mute();
                Debug.LogException(exception);
                registration = null;
                return false;
            }
        }

        internal static bool TryInsert(
            ref PlayerLoopSystem loop,
            LoopEntry[] entries,
            out PlayerLoopRegistration registration
        )
        {
            if (entries == null || entries.Length == 0)
            {
                registration = null;
                return false;
            }

            int count = entries.Length;
            OwnedEntry[] owned = new OwnedEntry[count];
            for (int index = 0; index < count; ++index)
            {
                LoopEntry entry = entries[index];
                bool found = false;
                if (entry.callback == null || !Validate(loop, entry, ref found) || !found)
                {
                    registration = null;
                    return false;
                }

                for (int prior = 0; prior < index; ++prior)
                {
                    if (entry.marker == owned[prior].marker)
                    {
                        registration = null;
                        return false;
                    }
                }
                owned[index] = new OwnedEntry(entry);
            }

            PlayerLoopRegistration candidate = new(owned);
            candidate.Rewrite(ref loop, installing: true);
            registration = candidate;
            return true;
        }

        private static bool Validate(PlayerLoopSystem parent, LoopEntry request, ref bool found)
        {
            if (parent.type == request.marker)
            {
                return false;
            }

            if (parent.subSystemList != null)
            {
                foreach (PlayerLoopSystem child in parent.subSystemList)
                {
                    if (child.type == request.anchor)
                    {
                        if (found)
                        {
                            return false;
                        }
                        found = true;
                    }

                    if (!Validate(child, request, ref found))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>Removes surviving entries without restoring an earlier loop.</summary>
        /// <remarks>
        /// Safe to call again or after another system resets the loop. A call from a worker
        /// leaves the registration active for a later call on Unity's main thread.
        /// If Unity rejects removal, callbacks stop and a later call can retry removal.
        /// </remarks>
        public void Dispose()
        {
            if (_entries == null)
            {
                return;
            }

            if (!UnityMainThreadGuard.IsInitialized || !UnityMainThreadGuard.IsMainThread)
            {
                Debug.LogWarning(
                    $"{nameof(PlayerLoopRegistration)} must be disposed on Unity's main thread."
                );
                return;
            }

            // The old loop can still finish this frame, even if Unity rejects removal.
            Mute();
            try
            {
                PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
                if (Remove(ref loop))
                {
                    PlayerLoop.SetPlayerLoop(loop);
                }
                _entries = null;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        internal bool Remove(ref PlayerLoopSystem loop)
        {
            return _entries != null && Rewrite(ref loop, installing: false);
        }

        private void Mute()
        {
            foreach (OwnedEntry entry in _entries)
            {
                entry.callback = null;
            }
        }

        private bool Rewrite(ref PlayerLoopSystem parent, bool installing)
        {
            PlayerLoopSystem[] original = parent.subSystemList;
            if (original == null || original.Length == 0)
            {
                return false;
            }

            // A shared pool could invoke callbacks whose loop edits this rewrite would overwrite.
            PlayerLoopSystem[] children = original;
            int count = original.Length;
            int length = count;
            bool changeLevel = false;
            for (int index = 0; index < count; ++index)
            {
                PlayerLoopSystem child = original[index];
                if (Rewrite(ref child, installing))
                {
                    if (ReferenceEquals(original, children))
                    {
                        children = (PlayerLoopSystem[])original.Clone();
                    }
                    children[index] = child;
                }

                if (installing)
                {
                    foreach (OwnedEntry entry in _entries)
                    {
                        if (child.type == entry.anchor)
                        {
                            ++length;
                            changeLevel = true;
                        }
                    }
                }
                else if (Owns(child))
                {
                    // Preserve systems added under this marker by another owner.
                    length += (child.subSystemList?.Length ?? 0) - 1;
                    changeLevel = true;
                }
            }

            if (!changeLevel)
            {
                parent.subSystemList = children;
                return !ReferenceEquals(original, children);
            }

            PlayerLoopSystem[] result = new PlayerLoopSystem[length];
            int next = 0;
            foreach (PlayerLoopSystem child in children)
            {
                if (installing)
                {
                    AppendCallbacks(result, ref next, child.type, after: false);
                    result[next++] = child;
                    AppendCallbacks(result, ref next, child.type, after: true);
                }
                else if (!Owns(child))
                {
                    result[next++] = child;
                }
                else if (child.subSystemList != null)
                {
                    int promoted = child.subSystemList.Length;
                    Array.Copy(child.subSystemList, 0, result, next, promoted);
                    next += promoted;
                }
            }

            parent.subSystemList = result;
            return true;
        }

        private bool Owns(PlayerLoopSystem system)
        {
            foreach (OwnedEntry entry in _entries)
            {
                if (system.type == entry.marker && system.updateDelegate == entry.dispatch)
                {
                    return true;
                }
            }
            return false;
        }

        private void AppendCallbacks(
            PlayerLoopSystem[] destination,
            ref int next,
            Type anchor,
            bool after
        )
        {
            foreach (OwnedEntry entry in _entries)
            {
                if (entry.anchor == anchor && entry.after == after)
                {
                    destination[next++] = new PlayerLoopSystem
                    {
                        type = entry.marker,
                        updateDelegate = entry.dispatch,
                    };
                }
            }
        }

        private sealed class OwnedEntry
        {
            internal readonly PlayerLoopSystem.UpdateFunction dispatch;
            internal readonly Type anchor;
            internal readonly Type marker;
            internal readonly bool after;
            internal PlayerLoopSystem.UpdateFunction callback;

            internal OwnedEntry(LoopEntry request)
            {
                anchor = request.anchor;
                marker = request.marker;
                after = request.after;
                callback = request.callback;
                dispatch = Invoke;
            }

            private void Invoke()
            {
                callback?.Invoke();
            }
        }
    }
}
