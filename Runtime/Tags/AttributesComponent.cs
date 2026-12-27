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
    using GrantList = System.Collections.Generic.List<(
        AttributeModification modification,
        Attribute target,
        float previous,
        float current
    )>;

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
        private const int MaxRetainedGrantLists = 128;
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
        private readonly Dictionary<EffectHandle, (GrantList entries, long version)> _grants;
        private LocalPool<GrantList> _grantPool;
        private long _grantVersion;

        /// <summary>
        /// Initializes the AttributesComponent by discovering all Attribute fields in the derived class.
        /// </summary>
        protected AttributesComponent()
        {
            _grants = new Dictionary<EffectHandle, (GrantList entries, long version)>();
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
        /// Subscriber failures are reported after all notifications have run.
        /// </remarks>
        public void ForceRemoveAttributeModifications(EffectHandle handle)
        {
            InternalRemoveAttributeModifications(handle);
        }

        /// <summary>
        /// Applies all attribute modifications from an effect handle.
        /// Called automatically by the EffectHandler when an effect is applied.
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
            AttributeEffect effect = handle.effect;
            // Default handles and unloaded effect assets must both be rejected before dereferencing.
            if (effect == null || effect.modifications is not { Count: > 0 })
            {
                return;
            }

            if (_grants.ContainsKey(handle))
            {
                return;
            }

            GrantList grants = RentGrantList(effect.modifications.Count);
            long version = ++_grantVersion;
            bool registered = false;
            try
            {
                // An apply notification can edit the definition. Only fill in targets as we reach them.
                foreach (AttributeModification modification in effect.modifications)
                {
                    grants.Add((modification, null, 0f, 0f));
                }

                int count = grants.Count;
                for (int i = 0; i < count; ++i)
                {
                    AttributeModification modification = grants[i].modification;
                    if (!TryGetAttribute(modification.attribute, out Attribute attribute))
                    {
                        continue;
                    }

                    if (!registered)
                    {
                        _grants.Add(handle, (grants, version));
                        registered = true;
                    }

                    grants[i] = (modification, attribute, 0f, 0f);
                    float oldValue = attribute;
                    // Siblings can share both this attribute and this handle. The snapshot
                    // identifies our contribution until every entry is removed and the list returns.
                    attribute.ApplyTemporaryModification(modification, handle, grants);
                    float currentValue = attribute;
                    OnAttributeModified?.Invoke(modification.attribute, oldValue, currentValue);

                    // A subscriber can remove and reapply the same handle, even reusing the same list.
                    if (
                        i + 1 < count
                        && (
                            !_grants.TryGetValue(
                                handle,
                                out (GrantList entries, long version) current
                            )
                            || current.version != version
                        )
                    )
                    {
                        return;
                    }
                }
            }
            finally
            {
                if (!registered)
                {
                    ReturnGrantList(grants);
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
                if (!TryGetAttribute(modification.attribute, out Attribute attribute))
                {
                    continue;
                }

                float oldValue = attribute;
                attribute.ApplyAttributeModification(modification);
                float currentValue = attribute;
                OnAttributeModified?.Invoke(modification.attribute, oldValue, currentValue);
            }
        }

        /// <summary>
        /// Initializes sibling components and registers with the EffectHandler.
        /// Override this method in derived classes, but always call base.Awake().
        /// </summary>
        protected virtual void Awake()
        {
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
            if (_effectHandler != null)
            {
                _effectHandler.Remove(this);
            }

            // The handler no longer visits this component. External references to its stats may survive.
            foreach (KeyValuePair<EffectHandle, (GrantList entries, long version)> entry in _grants)
            {
                foreach ((_, Attribute target, _, _) in entry.Value.entries)
                {
                    target?.RemoveTemporaryModifications(entry.Key, entry.Value.entries);
                }
                ReturnGrantList(entry.Value.entries);
            }
            _grants.Clear();
            _grantPool?.Clear();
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

        internal void ApplyPeriodicAttributeModifications(
            IEnumerable<AttributeModification> attributeModifications,
            EffectHandle sourceHandle
        )
        {
            InternalApplyAttributeModifications(attributeModifications, sourceHandle);
        }

        private GrantList RentGrantList(int count)
        {
            _grantPool ??= new LocalPool<GrantList>(
                () => new GrantList(),
                list => list.Clear(),
                maxRetained: MaxRetainedGrantLists
            );
            // A large definition gets exact storage without enlarging an ordinary pooled list.
            if (count > MaxRetainedModifiersPerGrant)
            {
                return new GrantList(count);
            }

            GrantList entries = _grantPool.Rent();
            if (entries.Capacity < count)
            {
                entries.Capacity = count;
            }
            return entries;
        }

        private void ReturnGrantList(GrantList entries)
        {
            if (entries.Capacity > MaxRetainedModifiersPerGrant)
            {
                entries.Clear();
                return;
            }

            _grantPool.Return(entries);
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

        private bool TryApplyPermanentModification(
            AttributeModification modification,
            EffectHandle? sourceHandle
        )
        {
            if (
                sourceHandle.HasValue
                && (
                    this == null
                    || _effectHandler == null
                    || !_effectHandler.IsHandleActive(sourceHandle.Value)
                )
            )
            {
                return false;
            }

            if (!TryGetAttribute(modification.attribute, out Attribute attribute))
            {
                return true;
            }

            float oldValue = attribute;
            attribute.ApplyAttributeModification(modification);
            float currentValue = attribute;
            OnAttributeModified?.Invoke(modification.attribute, oldValue, currentValue);
            return true;
        }

        private void InternalRemoveAttributeModifications(EffectHandle handle)
        {
            if (!_grants.Remove(handle, out (GrantList entries, long version) grant))
            {
                return;
            }

            Exception firstFailure = null;
            try
            {
                // Reuse the detached snapshot for notifications so every grant is gone before callbacks.
                GrantList entries = grant.entries;
                for (int i = 0; i < entries.Count; ++i)
                {
                    (AttributeModification modification, Attribute target, _, _) = entries[i];
                    if (target == null)
                    {
                        continue;
                    }
                    float previous = target;
                    _ = target.RemoveTemporaryModifications(handle, entries);
                    entries[i] = (modification, target, previous, target);
                }

                foreach (
                    (
                        AttributeModification modification,
                        Attribute target,
                        float previous,
                        float current
                    ) in entries
                )
                {
                    if (target == null)
                    {
                        continue;
                    }
                    try
                    {
                        OnAttributeModified?.Invoke(modification.attribute, previous, current);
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
                ReturnGrantList(grant.entries);
            }

            if (firstFailure != null)
            {
                ExceptionDispatchInfo.Capture(firstFailure).Throw();
            }
        }
    }
}
