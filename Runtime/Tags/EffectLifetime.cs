// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using System.Collections.Generic;
    using Core.Helper;
    using Utils;

    /// <summary>Connects issued handles to their target and tracks uses of its runtime definitions.</summary>
    internal sealed class EffectLifetime
    {
        internal EffectHandler Handler { get; private set; }

        internal bool IsRetired { get; private set; }

        // Unity can skip OnDestroy for a target that never reached Awake.
        internal WeakReference<EffectLifetime> PendingLink =>
            _pendingLink ??= new WeakReference<EffectLifetime>(this);

        private WeakReference<EffectLifetime> _pendingLink;
        private LinkedListNode<Action> _pendingNode;
        private TagHandler _pendingTags;
        private List<AttributeEffect> _definitions;
        private HashSet<EffectHandle> _applications;

        internal EffectLifetime(EffectHandler handler)
        {
            Handler = handler;
        }

        internal void WatchUntilAwake(TagHandler tags)
        {
            if (_pendingNode?.List != null)
            {
                return;
            }

            _pendingNode ??= new LinkedListNode<Action>(CheckForDestruction);
            PendingEffectCleanup.Watch(_pendingNode);
            if (tags != null)
            {
                _pendingTags = tags;
                tags.OnActivating += _pendingNode.Value;
            }
        }

        internal void StopWatching()
        {
            if (_pendingNode?.List == null)
            {
                return;
            }

            PendingEffectCleanup.Cancel(_pendingNode);
            if (_pendingTags != null)
            {
                _pendingTags.OnActivating -= _pendingNode.Value;
            }
            _pendingTags = null;
        }

        internal void Own(AttributeEffect definition)
        {
            _definitions ??= new List<AttributeEffect>();
            _definitions.Add(definition);
            definition.transientOwner = this;
        }

        internal void Track(EffectHandle handle)
        {
            _applications ??= new HashSet<EffectHandle>();
            _ = _applications.Add(handle);
        }

        internal void Forget(EffectHandle handle)
        {
            _ = _applications?.Remove(handle);
        }

        internal void Retire()
        {
            IsRetired = true;
            StopWatching();
        }

        internal Exception Release(Exception failure)
        {
            if (_applications is { Count: > 0 })
            {
                // Removing a handle can remove others on this or another target.
                using PooledResource<List<EffectHandle>> lease = Buffers<EffectHandle>.List.Get(
                    out List<EffectHandle> pending
                );
                pending.AddRange(_applications);
                foreach (EffectHandle handle in pending)
                {
                    try
                    {
                        handle.Remove();
                    }
                    catch (Exception callbackFailure)
                    {
                        failure = TeardownFailures.KeepFirst(Handler, failure, callbackFailure);
                    }
                }
            }

            _applications = null;
            Handler = null;
            if (_definitions != null)
            {
                foreach (AttributeEffect definition in _definitions)
                {
                    if (definition != null)
                    {
                        definition.SmartDestroy();
                    }
                }

                _definitions = null;
            }

            return failure;
        }

        private void CheckForDestruction()
        {
            // The native object is gone but the managed owner still holds its grants.
            if (!IsRetired && Handler == null)
            {
                Handler.ReleaseDestroyedOwner();
            }
        }
    }
}
