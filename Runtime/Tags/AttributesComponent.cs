// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.ExceptionServices;
    using Core.Attributes;
    using UnityEngine;
    using Utils;
    using WallstopStudios.UnityHelpers.Core.Extension;

    /// <summary>
    /// Abstract base class for components that contain Attribute fields to be modified by effects.
    /// Subclasses should define public or private Attribute fields that can be dynamically modified.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This component automatically:
    /// - Discovers all Attribute fields via reflection (optimized with caching)
    /// - Registers with the EffectHandler to receive attribute modifications
    /// - Applies and removes modifications based on effect handles
    /// - Notifies listeners when attributes change
    /// </para>
    /// <para>
    /// Example usage:
    /// <code>
    /// public class CharacterStats : AttributesComponent
    /// {
    ///     public Attribute Health = new Attribute(100f);
    ///     public Attribute Speed = new Attribute(5f);
    ///     public Attribute Damage = new Attribute(10f);
    ///
    ///     protected override void Awake()
    ///     {
    ///         base.Awake();
    ///         OnAttributeModified += (attrName, oldVal, newVal) =>
    ///         {
    ///             Debug.Log($"{attrName} changed from {oldVal} to {newVal}");
    ///         };
    ///     }
    /// }
    /// </code>
    /// </para>
    /// </remarks>
    [RequireComponent(typeof(TagHandler))]
    [RequireComponent(typeof(EffectHandler))]
    public abstract class AttributesComponent : MonoBehaviour
    {
        private const int MaxRetainedGrants = 128;
        private const int MaxRetainedModifiersPerGrant = 512;

        /// <summary>
        /// Invoked when an attribute's value changes due to an effect being applied or removed.
        /// Provides the attribute name, old value, and new value.
        /// </summary>
        public event Action<string, float, float> OnAttributeModified;

        [SiblingComponent]
        protected TagHandler _tagHandler;

        [SiblingComponent]
        protected EffectHandler _effectHandler;

        private Dictionary<string, Func<object, Attribute>> _attributeFieldGetters;
        private readonly Dictionary<EffectHandle, AttributeGrant> _grants;
        private LocalPool<AttributeGrant> _grantPool;
        private long _directGrantVersion;
        private bool _awakened;
        private LinkedListNode<Action> _pendingGrants;

        /// <summary>
        /// Initializes the AttributesComponent by discovering all Attribute fields in the derived class.
        /// </summary>
        protected AttributesComponent()
        {
            _grants = new Dictionary<EffectHandle, AttributeGrant>();
        }

        internal static void RollbackRefresh(
            HashSet<AttributesComponent> recipients,
            EffectHandle handle,
            long refresh,
            Exception failure
        )
        {
            if (recipients == null || recipients.Count == 0)
            {
                return;
            }

            using PooledResource<List<AttributeGrant>> lease = Buffers<AttributeGrant>.List.Get(
                out List<AttributeGrant> removed
            );
            // A removal callback can retry the refresh. Detach all failed grants first.
            foreach (AttributesComponent component in recipients)
            {
                if (component == null)
                {
                    if (!ReferenceEquals(component, null))
                    {
                        component.ReleaseDestroyedGrants();
                    }
                    continue;
                }
                if (
                    component._grants.TryGetValue(handle, out AttributeGrant grant)
                    && grant.Version == refresh
                )
                {
                    _ = component._grants.Remove(handle);
                    grant.Release(handle, recordChanges: true);
                    grant.PendingRecipient = component;
                    removed.Add(grant);
                }
            }

            foreach (AttributeGrant grant in removed)
            {
                AttributesComponent recipient = grant.PendingRecipient;
                if (recipient != null)
                {
                    _ = recipient.NotifyRemoval(grant, failure);
                }
                else
                {
                    grant.Clear();
                }
            }
        }

        /// <summary>
        /// Applies a collection of attribute modifications, either instantly or with an effect handle.
        /// </summary>
        /// <param name="attributeModifications">The modifications to apply.</param>
        /// <param name="handle">Optional effect handle for tracking. If null, modifications are permanent.</param>
        public void ApplyAttributeModifications(
            IEnumerable<AttributeModification> attributeModifications,
            EffectHandle? handle
        )
        {
            if (handle.HasValue)
            {
                ForceApplyAttributeModifications(handle.Value);
                return;
            }

            InternalApplyAttributeModifications(attributeModifications);
        }

        /// <summary>
        /// Removes all attribute modifications associated with the specified effect handle.
        /// Called automatically by the EffectHandler when an effect is removed.
        /// </summary>
        /// <param name="handle">The effect handle whose modifications should be removed.</param>
        /// <remarks>
        /// Each grant is removed from the original Attribute even if its field or effect definition changes.
        /// The handle is detached and every modification is removed before notifications run.
        /// Repeated or recursive removal is a no-op; reapplication from a notification remains intact.
        /// Subscriber failures are reported after the remaining notifications on the live recipient.
        /// Destroying that recipient stops further field notifications.
        /// </remarks>
        public void ForceRemoveAttributeModifications(EffectHandle handle)
        {
            InternalRemoveAttributeModifications(handle);
        }

        /// <summary>
        /// Applies all attribute modifications from an effect handle.
        /// The EffectHandler uses the same tracking when it applies an effect.
        /// </summary>
        /// <param name="handle">The effect handle containing modifications to apply.</param>
        /// <remarks>
        /// The component snapshots this grant's modifications before notifying subscribers.
        /// Cancelling the grant from a notification stops the rest of that application.
        /// Each component reuses up to 128 idle snapshots of up to 512 modifiers each.
        /// Larger bursts and definitions still apply in full and can allocate again on repeated use.
        /// </remarks>
        public void ForceApplyAttributeModifications(EffectHandle handle)
        {
            ApplyTrackedModifications(handle, 0);
        }

        /// <summary>
        /// Applies the modifiers that had no target when this component first received a bonus.
        /// </summary>
        /// <param name="handle">An active effect previously applied to this component.</param>
        /// <returns>The number of modifiers applied by this call, including repeated modifiers.</returns>
        /// <remarks>
        /// Call on the main thread after initializing missing stats. The original grant supplies
        /// each modifier and field name. Replacing a stat that already received a modifier
        /// does not transfer its bonus.
        /// This operation does not refresh the timer. An inactive handle, an absent grant or a nested
        /// call on the same grant does nothing. If a subscriber throws, bonuses already applied remain
        /// tracked. A retry skips them. Removal still releases each bonus from the stat that received it.
        /// </remarks>
        public int ApplyMissingAttributeModifications(EffectHandle handle)
        {
            if (
                !_grants.TryGetValue(handle, out AttributeGrant grant)
                || grant.IsApplying
                || (!_awakened && this == null)
                || !handle.IsActive
            )
            {
                return 0;
            }

            int applied = 0;
            try
            {
                ApplyGrantEntries(handle, grant, onlyMissing: true, ref applied);
                return applied;
            }
            finally
            {
                if (!_awakened)
                {
                    CheckForDestruction();
                }
            }
        }

        /// <summary>
        /// Applies all attribute modifications from an effect without tracking a handle.
        /// Used for instant effects.
        /// </summary>
        /// <param name="effect">The effect containing modifications to apply.</param>
        public void ForceApplyAttributeModifications(AttributeEffect effect)
        {
            if (effect == null || effect.modifications is not { Count: > 0 })
            {
                return;
            }

            foreach (AttributeModification modification in effect.modifications)
            {
                if (!TryApplyPermanentModification(modification, null))
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Initializes sibling components and registers with the EffectHandler.
        /// Override this method in derived classes, but always call base.Awake().
        /// </summary>
        protected virtual void Awake()
        {
            _awakened = true;
            if (_pendingGrants != null)
            {
                PendingEffectCleanup.Cancel(_pendingGrants);
            }
            EnsureAttributeFieldGettersInitialized();
            this.AssignSiblingComponents();
            _effectHandler.Register(this);
        }

        /// <summary>
        /// Unregisters from the EffectHandler and releases outstanding grants without notifying
        /// subscribers on the destroyed component.
        /// Override this method in derived classes, but always call base.OnDestroy().
        /// </summary>
        protected virtual void OnDestroy()
        {
            _awakened = false;
            if (_effectHandler != null)
            {
                _effectHandler.Remove(this);
            }

            ReleaseDestroyedGrants();
        }

        /// <summary>
        /// Returns false for a missing name, an unknown field or a field whose current value is null.
        /// </summary>
        // ReSharper disable once MemberCanBePrivate.Global
        protected bool TryGetAttribute(string attributeName, out Attribute attribute)
        {
            EnsureAttributeFieldGettersInitialized();
            if (
                string.IsNullOrEmpty(attributeName)
                || !_attributeFieldGetters.TryGetValue(
                    attributeName,
                    out Func<object, Attribute> getter
                )
            )
            {
                attribute = default;
                return false;
            }

            attribute = getter(this);
            return attribute != null;
        }

        // ReSharper disable once MemberCanBePrivate.Global
        protected void EnsureAttributeFieldGettersInitialized()
        {
            if (_attributeFieldGetters != null)
            {
                return;
            }

            _attributeFieldGetters = AttributeUtilities.GetOptimizedAttributeFields(GetType());
        }

        internal void ApplyTrackedModifications(EffectHandle handle, long refresh)
        {
            AttributeEffect effect = handle.effect;
            // Default handles and unloaded effect assets must both be rejected before dereferencing.
            if (effect == null || effect.modifications is not { Count: > 0 })
            {
                return;
            }

            if (_grants.ContainsKey(handle) || (!_awakened && this == null))
            {
                return;
            }

            AttributeGrant grant = RentGrant(effect.modifications.Count);
            // A direct replacement must never reuse a handler's positive refresh identity.
            long version = refresh == 0 ? --_directGrantVersion : refresh;
            bool registered = false;
            int applied = 0;
            try
            {
                // A custom getter can remove or replace the grant even on the first lookup.
                grant.Capture(effect.modifications, version);
                _grants.Add(handle, grant);
                registered = true;
                if (!_awakened)
                {
                    _pendingGrants ??= new LinkedListNode<Action>(CheckForDestruction);
                    PendingEffectCleanup.Watch(_pendingGrants);
                }
                ApplyGrantEntries(handle, grant, onlyMissing: false, ref applied);
            }
            finally
            {
                // Keep empty grants retryable without disturbing a replacement.
                if (
                    !registered
                    || (applied == 0 && grant.Version == version && _grants.Remove(handle))
                )
                {
                    ReturnGrant(grant);
                }

                if (!_awakened)
                {
                    CheckForDestruction();
                }
            }
        }

        internal void ReleaseDestroyedGrants()
        {
            if (_pendingGrants != null)
            {
                PendingEffectCleanup.Cancel(_pendingGrants);
            }
            // The handler no longer visits this component. External references to its stats may survive.
            foreach (KeyValuePair<EffectHandle, AttributeGrant> entry in _grants)
            {
                entry.Value.Release(entry.Key, recordChanges: false);
                ReturnGrant(entry.Value);
            }
            _grants.Clear();
            _grantPool?.Clear();
        }

        internal void ApplyPeriodicAttributeModifications(
            IEnumerable<AttributeModification> attributeModifications,
            EffectHandle sourceHandle
        )
        {
            InternalApplyAttributeModifications(attributeModifications, sourceHandle);
        }

        internal void CheckForDestruction()
        {
            if (!_awakened && this == null)
            {
                ReleaseDestroyedGrants();
            }
        }

        private void ApplyGrantEntries(
            EffectHandle handle,
            AttributeGrant grant,
            bool onlyMissing,
            ref int applied
        )
        {
            long version = grant.Version;
            bool wasApplying = grant.IsApplying;
            grant.IsApplying = true;
            try
            {
                int count = grant.Count;
                for (int i = 0; i < count; ++i)
                {
                    if (onlyMissing && grant.HasTarget(i))
                    {
                        continue;
                    }

                    string field = grant.GetFieldName(i);
                    bool found = TryGetAttribute(field, out Attribute attribute);
                    if (
                        grant.Version != version
                        || (!_awakened && this == null)
                        || (onlyMissing && !handle.IsActive)
                    )
                    {
                        return;
                    }

                    if (!found)
                    {
                        continue;
                    }

                    ++applied;
                    float oldValue = attribute;
                    grant.Apply(i, attribute, handle);
                    float currentValue = attribute;
                    OnAttributeModified?.Invoke(field, oldValue, currentValue);

                    // The callback may reapply the same handle with this exact pooled object.
                    if (
                        grant.Version != version
                        || (!_awakened && this == null)
                        || (onlyMissing && !handle.IsActive)
                    )
                    {
                        return;
                    }
                }
            }
            finally
            {
                // Removal may have returned the snapshot to the pool and issued it again.
                if (grant.Version == version)
                {
                    grant.IsApplying = wasApplying;
                }
            }
        }

        private AttributeGrant RentGrant(int count)
        {
            _grantPool ??= new LocalPool<AttributeGrant>(
                () => new AttributeGrant(),
                grant => grant.Clear(),
                maxRetained: MaxRetainedGrants
            );
            // Large definitions get exact storage without growing a reusable snapshot.
            if (MaxRetainedModifiersPerGrant < count)
            {
                return new AttributeGrant();
            }

            return _grantPool.Rent();
        }

        private void ReturnGrant(AttributeGrant grant)
        {
            if (_pendingGrants != null && _grants.Count == 0)
            {
                PendingEffectCleanup.Cancel(_pendingGrants);
            }
            if (MaxRetainedModifiersPerGrant < grant.Capacity)
            {
                grant.Clear();
                return;
            }

            _grantPool.Return(grant);
        }

        private void InternalApplyAttributeModifications(
            IEnumerable<AttributeModification> attributeModifications,
            EffectHandle? sourceHandle = null
        )
        {
            if (attributeModifications is AttributeModification[] modifications)
            {
                foreach (AttributeModification modification in modifications)
                {
                    if (!TryApplyPermanentModification(modification, sourceHandle))
                    {
                        return;
                    }
                }

                return;
            }

            if (attributeModifications is IReadOnlyList<AttributeModification> readonlyList)
            {
                for (int i = 0; i < readonlyList.Count; ++i)
                {
                    if (!TryApplyPermanentModification(readonlyList[i], sourceHandle))
                    {
                        return;
                    }
                }

                return;
            }

            foreach (
                AttributeModification modification in attributeModifications.AsValueEnumerableRequired()
            )
            {
                if (!TryApplyPermanentModification(modification, sourceHandle))
                {
                    return;
                }
            }
        }

        private bool CanApplyPermanentModification(EffectHandle? sourceHandle)
        {
            if (!_awakened && this == null)
            {
                return false;
            }

            return !sourceHandle.HasValue
                || (_effectHandler != null && _effectHandler.IsHandleActive(sourceHandle.Value));
        }

        private bool TryApplyPermanentModification(
            AttributeModification modification,
            EffectHandle? sourceHandle
        )
        {
            if (!CanApplyPermanentModification(sourceHandle))
            {
                return false;
            }

            if (!TryGetAttribute(modification.attribute, out Attribute attribute))
            {
                return true;
            }

            // A caller-supplied field getter can cancel the tick before this write.
            if (!CanApplyPermanentModification(sourceHandle))
            {
                return false;
            }

            float oldValue = attribute;
            attribute.ApplyAttributeModification(modification);
            float currentValue = attribute;
            OnAttributeModified?.Invoke(modification.attribute, oldValue, currentValue);
            return true;
        }

        private void InternalRemoveAttributeModifications(EffectHandle handle)
        {
            if (!_grants.Remove(handle, out AttributeGrant grant))
            {
                return;
            }

            grant.Release(handle, recordChanges: true);
            Exception firstFailure = NotifyRemoval(grant, null);
            if (firstFailure != null)
            {
                ExceptionDispatchInfo.Capture(firstFailure).Throw();
            }
        }

        private Exception NotifyRemoval(AttributeGrant grant, Exception firstFailure)
        {
            try
            {
                for (int i = 0; i < grant.Count; ++i)
                {
                    // The previous notification can destroy this recipient after the grant detached.
                    if (!_awakened && this == null)
                    {
                        break;
                    }

                    if (
                        !grant.TryGetChange(
                            i,
                            out string field,
                            out float previous,
                            out float current
                        )
                    )
                    {
                        continue;
                    }
                    try
                    {
                        OnAttributeModified?.Invoke(field, previous, current);
                    }
                    catch (Exception notificationFailure)
                    {
                        firstFailure = TeardownFailures.KeepFirst(
                            this,
                            firstFailure,
                            notificationFailure
                        );
                    }
                }
            }
            finally
            {
                ReturnGrant(grant);
            }

            return firstFailure;
        }
    }
}
