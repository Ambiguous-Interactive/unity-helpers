// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.ExceptionServices;
    using Core.Attributes;
    using Core.Extension;
    using Core.Helper;
    using UnityEngine;
    using Utils;

    // ReSharper disable once GrammarMistakeInComment
    /// <summary>
    /// Manages the application and removal of AttributeEffects on a GameObject.
    /// Handles effect duration tracking, tag application, cosmetic effects, and attribute modifications.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The EffectHandler is the central component for the effect system. It:
    /// - Applies effects and creates handles for tracking
    /// - Manages effect durations and automatic expiration
    /// - Coordinates with TagHandler for tag-based effects
    /// - Manages cosmetic effect instantiation and cleanup
    /// - Distributes attribute modifications to AttributesComponents
    /// </para>
    /// <para>
    /// Example usage:
    /// <code>
    /// var effectHandler = gameObject.GetComponent&lt;EffectHandler&gt;();
    ///
    /// // Apply an effect
    /// AttributeEffect poisonEffect = ...;
    /// EffectHandle? handle = effectHandler.ApplyEffect(poisonEffect);
    ///
    /// // Remove a specific effect
    /// if (handle.HasValue)
    /// {
    ///     effectHandler.RemoveEffect(handle.Value);
    /// }
    ///
    /// // Remove all effects
    /// effectHandler.RemoveAllEffects();
    /// </code>
    /// </para>
    /// <para>
    /// Removal continues after a callback throws so that each attribute component, tag,
    /// cosmetic component and behaviour can release its state. The handler reports the first
    /// failure after cleanup. During application or ticking, the first exception ends that pass.
    /// The handler removes a newly issued handle on failure. A failed refresh releases its new
    /// grants and restores the prior deadline unless a callback removed the handle or renewed
    /// the timer. Instant effects can leave partial changes. Ticking resumes on the next frame.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TagHandler))]
    public sealed class EffectHandler : MonoBehaviour
    {
        private const int MaxPeriodicCatchUpTicksPerUpdate = 32;

        /// <summary>
        /// Invoked when an effect is successfully applied.
        /// </summary>
        public event Action<EffectHandle> OnEffectApplied;

        /// <summary>
        /// Invoked when an effect is removed (either manually or through expiration).
        /// </summary>
        public event Action<EffectHandle> OnEffectRemoved;

        // Both handlers can disappear while their original target survives.
        internal GameObject EffectTarget => MissingHandler ? _originalTarget : gameObject;

        private bool DestroyedBeforeAwake => !_initialized && this == null;

        private bool MissingHandler => (!_initialized || _retired) && this == null;

        private bool MissingTarget => MissingHandler && _originalTarget == null;

        /*
            A collection without readonly is null until an effect first needs it. Afterwards it is cleared but
            never replaced or set back to null, because a callback can run while an outer frame reads it.
        */

        // Defer pool returns until traversals finish so callbacks cannot clear or reuse an enumerated list.
        internal List<PooledResource<List<EffectBehavior>>> _deferredBehaviorLeases;
        internal List<PooledResource<List<PeriodicEffectRuntimeState>>> _deferredPeriodicLeases;
        internal List<PooledResource<List<EffectHandle>>> _deferredHandleLeases;
        internal List<PooledResource<List<CosmeticGrant>>> _deferredCosmeticLeases;

        internal Dictionary<
            EffectHandle,
            PooledResource<List<CosmeticGrant>>
        > _instancedCosmeticEffects;

        // An empty lease marks a started application without any shared templates.
        internal Dictionary<long, PooledResource<List<CosmeticGrant>>> _handlesWithAppliedCosmetics;

        // Iterating effect IDs is cheaper than iterating full handles.
        internal Dictionary<long, EffectTiming> _effectExpirations;

        // A script reload in the editor would otherwise carry this list over.
        [NonSerialized]
        internal List<long> _expiredEffectIds;

        internal Dictionary<
            long,
            PooledResource<List<PeriodicEffectRuntimeState>>
        > _periodicEffectStates;
        internal Dictionary<long, PooledResource<List<EffectBehavior>>> _behaviorsByHandleId;

        internal int _traversalDepth;

        [SiblingComponent]
#pragma warning disable CS0649
        private TagHandler _tagHandler;
#pragma warning restore CS0649

        [SiblingComponent(Optional = true)]
        private HashSet<AttributesComponent> _attributes;

        private readonly Dictionary<
            EffectStackKey,
            PooledResource<List<EffectHandle>>
        > _handlesByStackKey = new();

        private readonly Dictionary<
            long,
            (EffectHandle handle, EffectStackKey stackKey)
        > _activeEffectsById = new();
        private readonly List<EffectHandle> _appliedEffects = new();

        private bool _initialized;
        private bool _retired;
        private EffectLifetime _lifetime;

        [NonSerialized]
        private GameObject _originalTarget;

        private long _refreshVersion;

        internal static bool CanApply(AttributeEffect effect, float? durationSeconds)
        {
            return effect != null
                && effect.transientOwner?.IsRetired != true
                && (
                    !durationSeconds.HasValue
                    || (
                        effect.durationType == ModifierDurationType.Duration
                        && WallMath.IsFinite(durationSeconds.Value)
                        && 0f <= durationSeconds.Value
                    )
                );
        }

        private static bool HasExpired(EffectTiming timing, float currentTime)
        {
            return WallMath.IsFinite(timing.startTime) && WallMath.IsFinite(currentTime)
                ? CompensatedTime.HasElapsed(
                    timing.startTime,
                    currentTime,
                    timing.duration,
                    0d,
                    inclusive: true
                )
                : (float)((double)timing.startTime + timing.duration) <= currentTime;
        }

        private static PooledResource<List<EffectHandle>> RentHandleList(
            out List<EffectHandle> handles
        )
        {
            return Buffers<EffectHandle>.List.Get(out handles);
        }

        private static PooledResource<List<EffectBehavior>> RentBehaviorList(
            out List<EffectBehavior> behaviors
        )
        {
            return Buffers<EffectBehavior>.List.Get(out behaviors);
        }

        private static PooledResource<List<PeriodicEffectRuntimeState>> RentPeriodicStateList(
            out List<PeriodicEffectRuntimeState> states
        )
        {
            return Buffers<PeriodicEffectRuntimeState>.List.Get(out states);
        }

        private static PooledResource<List<CosmeticGrant>> RentCosmeticGrantList(
            out List<CosmeticGrant> grants
        )
        {
            return Buffers<CosmeticGrant>.List.Get(out grants);
        }

        private static void ClearAndDispose<T>(PooledResource<List<T>> lease)
        {
            List<T> list = lease.resource;
            list?.Clear();
            lease.Dispose();
        }

        private static void RecycleBehaviorList(PooledResource<List<EffectBehavior>> lease)
        {
            ClearAndDispose(lease);
        }

        private static void RecyclePeriodicStateList(
            PooledResource<List<PeriodicEffectRuntimeState>> lease
        )
        {
            ClearAndDispose(lease);
        }

        /// <summary>
        /// Creates a reusable runtime effect that this handler owns until destruction.
        /// </summary>
        /// <param name="name">The name of the in-memory definition.</param>
        /// <param name="durationType">The lifetime policy for applications.</param>
        /// <param name="tags">Tags to copy, or null for an empty list. Order and duplicates are preserved.</param>
        /// <param name="stackingMode">Use <see cref="EffectStackingMode.Stack"/> for independent holds.</param>
        /// <param name="maximumStacks">Stack cap. Zero allows unlimited stacks.</param>
        /// <param name="duration">Default seconds for a timed effect.</param>
        /// <param name="resetDurationOnReapplication">Whether a refresh can reset the timer.</param>
        /// <returns>
        /// One hidden, unsaved definition, or null for an invalid definition or an unavailable owner.
        /// The owner must have reached Awake in play mode.
        /// </returns>
        /// <remarks>
        /// Create on the main thread once per definition. Share it across targets and use
        /// <see cref="ApplyEffect(AttributeEffect,float)"/> for different durations.
        /// If enumerating the supplied tags throws, the exception propagates before any native
        /// definition is created.
        /// Target handlers must also have reached Awake before accepting a transient definition.
        /// Destroying the owner removes remaining handles on all targets before destroying the
        /// definition. Instant changes are permanent. Do not destroy the definition yourself.
        /// </remarks>
        public AttributeEffect CreateTransientEffect(
            string name,
            ModifierDurationType durationType,
            IEnumerable<string> tags,
            EffectStackingMode stackingMode = EffectStackingMode.Refresh,
            int maximumStacks = 0,
            float duration = 0f,
            bool resetDurationOnReapplication = false
        )
        {
            if (
                !_initialized
                || _retired
                || this == null
                || !Application.IsPlaying(this)
                || string.IsNullOrWhiteSpace(name)
                || durationType
                    is not (
                        ModifierDurationType.Instant
                        or ModifierDurationType.Duration
                        or ModifierDurationType.Infinite
                    )
                || stackingMode
                    is not (
                        EffectStackingMode.Refresh
                        or EffectStackingMode.Stack
                        or EffectStackingMode.Ignore
                        or EffectStackingMode.Replace
                    )
                || maximumStacks < 0
                || !WallMath.IsFinite(duration)
                || duration < 0f
            )
            {
                return null;
            }

            // Enumerating caller data can throw or destroy the owner. Allocate the native object afterwards.
            List<string> copiedTags = tags == null ? new List<string>() : new List<string>(tags);

            if (_retired || this == null)
            {
                return null;
            }

            _lifetime ??= CreateLifetime();
            AttributeEffect effect = ScriptableObject.CreateInstance<AttributeEffect>();
            _lifetime.Own(effect);
            effect.hideFlags = HideFlags.HideAndDontSave;
            effect.name = name;
            effect.durationType = durationType;
            effect.duration = duration;
            effect.effectTags = copiedTags;
            effect.stackingMode = stackingMode;
            effect.maximumStacks = maximumStacks;
            effect.resetDurationOnReapplication = resetDurationOnReapplication;
            return effect;
        }

        /// <summary>
        /// Applies an AttributeEffect to this GameObject, handling tags, cosmetic effects, and attribute modifications.
        /// </summary>
        /// <param name="effect">The effect to apply.</param>
        /// <returns>
        /// The new or reused handle for a Duration or Infinite effect. Returns null for a permanent
        /// instant change or a refusal, including when the handler is being destroyed or a Stack
        /// application cannot respect <see cref="AttributeEffect.maximumStacks"/>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Before the first activation, instant and tracked changes include stats attached
        /// before the modifier phase starts. Removal callbacks use the original GameObject
        /// while it survives, even if both handlers have been replaced.
        /// </para>
        /// <para>
        /// Reapplying to the same stack group respects the stacking mode. With Refresh and
        /// <see cref="AttributeEffect.resetDurationOnReapplication"/> enabled, this overload
        /// restarts the timer using the original definition's current duration.
        /// </para>
        /// <para>
        /// A <see cref="EffectStackingMode.Stack"/> application first evicts the oldest handles down
        /// to <see cref="AttributeEffect.maximumStacks"/>. When an <see cref="OnEffectRemoved"/>
        /// subscriber re-applies the same effect, an eviction can leave the stack no smaller than it
        /// started. The application then stops with a warning to keep the stack within its cap.
        /// If a callback fills the same group during <see cref="EffectStackingMode.Replace"/>,
        /// the callback's application survives and the interrupted request returns null.
        /// If an eviction callback changes the definition to Instant, eviction stops.
        /// The interrupted request creates no handle and applies no permanent changes.
        /// </para>
        /// <para>
        /// Application invokes user code -- <see cref="EffectBehavior.OnApply"/>,
        /// <see cref="CosmeticEffectComponent.OnApplyEffect"/>, attribute notifications and
        /// <see cref="OnEffectApplied"/> -- and a callback is free to remove the handle it was given.
        /// When one does, the remaining application steps are skipped so nothing is applied that
        /// teardown has already run past, and the returned handle is already inactive.
        /// If a callback throws while applying a new handle, the handler removes that handle
        /// before rethrowing the exception. A failed refresh releases only the grants it added
        /// and restores the previous deadline. A callback can still remove the handle, replace
        /// a grant or successfully refresh the timer.
        /// </para>
        /// </remarks>
        public EffectHandle? ApplyEffect(AttributeEffect effect)
        {
            return ApplyEffectAtTime(effect, Time.time);
        }

        /// <summary>Applies a timed effect for the specified seconds without changing the definition.</summary>
        /// <returns>The new or reused handle, or null for an invalid or refused application.</returns>
        /// <remarks>
        /// Requires <see cref="ModifierDurationType.Duration"/> and finite, nonnegative seconds.
        /// Zero expires on the next expiration pass. Use Stack for independent timers.
        /// Refresh replaces the timer only when the definition allows a reset.
        /// <see cref="RefreshEffect(EffectHandle)"/> reuses the last accepted override.
        /// </remarks>
        public EffectHandle? ApplyEffect(AttributeEffect effect, float durationSeconds)
        {
            return ApplyEffectAtTime(effect, Time.time, durationSeconds);
        }

        /// <summary>Applies a definition and distinguishes an instant change from a refusal.</summary>
        /// <param name="effect">The definition to apply.</param>
        /// <param name="handle">The new or reused handle, or the default value for an instant change or refusal.</param>
        /// <returns>True for an accepted application, including an instant change. False for a refusal.</returns>
        /// <remarks>
        /// Ignore returns the existing handle. A callback may remove a handle before this method
        /// returns. Check <see cref="EffectHandle.IsActive"/> to test the current state.
        /// </remarks>
        public bool TryApplyEffect(AttributeEffect effect, out EffectHandle handle)
        {
            return TryApplyEffectAtTime(effect, Time.time, null, out handle);
        }

        /// <summary>Tries to apply a timed effect using finite, nonnegative seconds for this application.</summary>
        /// <returns>True with a new or reused handle, or false with a default handle on refusal.</returns>
        public bool TryApplyEffect(
            AttributeEffect effect,
            float durationSeconds,
            out EffectHandle handle
        )
        {
            return TryApplyEffectAtTime(effect, Time.time, durationSeconds, out handle);
        }

        /// <summary>
        /// Removes a specific effect by its handle, cleaning up tags, cosmetic effects, and attribute modifications.
        /// </summary>
        /// <param name="handle">The handle of the effect to remove.</param>
        /// <remarks>
        /// <para>
        /// Removal is a two-phase transition. The handle is first detached: it leaves every index
        /// this handler keeps before a single line of user code runs. Only then are the teardown
        /// callbacks delivered. A callback therefore observes the handle as already inactive --
        /// <see cref="IsEffectActive"/> is <c>false</c>, <see cref="GetEffectStackCount"/> no longer
        /// counts it and <see cref="GetActiveEffects"/> no longer lists it -- and calling this
        /// method again for the same handle, or for one that was never applied, is a no-op rather
        /// than a recursion.
        /// </para>
        /// <para>
        /// Callbacks are delivered in a fixed order: attribute modifications are removed, then
        /// tags, then cosmetic effects, then <see cref="OnEffectRemoved"/>, then
        /// <see cref="EffectBehavior.OnRemove"/> on each cloned behaviour. Re-applying the effect
        /// from any of them produces an independent new handle.
        /// </para>
        /// <para>
        /// If a callback throws, the remaining phases still run and every pooled buffer, behaviour
        /// clone and cosmetic instance is still released; the first exception is rethrown once the
        /// handler's state is consistent. The handler tries to log later failures when the build
        /// and logging filters allow errors.
        /// </para>
        /// </remarks>
        public void RemoveEffect(EffectHandle handle)
        {
            RemoveEffectCore(handle)?.Throw();
        }

        /// <summary>
        /// Removes every effect currently active on this handler.
        /// </summary>
        /// <remarks>
        /// Each handle goes through the same transition as <see cref="RemoveEffect"/>, over a
        /// snapshot taken before teardown begins. An effect applied by a teardown callback is
        /// therefore left active rather than silently forgotten.
        /// For synchronous cleanup on a never-active GameObject, call this before destroying
        /// the handler or target. If Unity skips OnDestroy, pending owners are checked on
        /// subsequent updates. Polling checks at most 64 pending components per update.
        /// Activation can trigger additional cleanup. Removal callbacks need a surviving target.
        /// </remarks>
        public void RemoveAllEffects()
        {
            RemoveSelectedEffects(_appliedEffects);
        }

        /// <summary>
        /// Determines whether the specified effect is currently active on this handler.
        /// </summary>
        /// <param name="effect">The effect to check.</param>
        /// <returns><c>true</c> if at least one handle for the effect is active; otherwise, <c>false</c>.</returns>
        public bool IsEffectActive(AttributeEffect effect)
        {
            if (effect == null || DestroyedBeforeAwake)
            {
                return false;
            }

            foreach (EffectHandle handle in _appliedEffects)
            {
                if (handle.effect == effect)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Returns whether this handler still owns the individual application.</summary>
        public bool IsHandleActive(EffectHandle handle)
        {
            return Owns(handle) && _activeEffectsById.ContainsKey(handle.id);
        }

        /// <summary>
        /// Gets the number of active handles for the specified effect.
        /// </summary>
        /// <param name="effect">The effect to count.</param>
        /// <returns>The number of active handles associated with <paramref name="effect"/>.</returns>
        public int GetEffectStackCount(AttributeEffect effect)
        {
            if (effect == null || DestroyedBeforeAwake)
            {
                return 0;
            }

            int count = 0;
            foreach (EffectHandle handle in _appliedEffects)
            {
                if (handle.effect == effect)
                {
                    ++count;
                }
            }

            return count;
        }

        /// <summary>
        /// Copies all active effect handles into the provided buffer.
        /// </summary>
        /// <param name="buffer">
        /// Optional list to populate. When <c>null</c>, a new list is created. The buffer is cleared before population.
        /// </param>
        /// <returns>The populated buffer containing all currently active effect handles.</returns>
        public List<EffectHandle> GetActiveEffects(List<EffectHandle> buffer = null)
        {
            buffer ??= new List<EffectHandle>();
            buffer.Clear();
            if (!DestroyedBeforeAwake)
            {
                buffer.AddRange(_appliedEffects);
            }
            return buffer;
        }

        /// <summary>
        /// Attempts to retrieve the remaining duration for the specified effect handle.
        /// </summary>
        /// <param name="handle">The handle to inspect.</param>
        /// <param name="remainingDuration">When this method returns, contains the remaining time in seconds, or zero if unavailable.</param>
        /// <returns><c>true</c> if the handle has a tracked duration; otherwise, <c>false</c>.</returns>
        /// <remarks>Finite clock offsets remain significant beside large lifetimes; remaining time rounds to the nearest float. Infinite effects have no tracked duration.</remarks>
        public bool TryGetRemainingDuration(EffectHandle handle, out float remainingDuration)
        {
            return TryGetRemainingDuration(handle, Time.time, out remainingDuration);
        }

        /// <summary>
        /// Ensures an effect handle exists for the specified effect, optionally refreshing its duration if already active.
        /// </summary>
        /// <param name="effect">The effect to apply or refresh.</param>
        /// <returns>
        /// An active handle for the effect, or <c>null</c> when <see cref="ApplyEffect(AttributeEffect)"/> produces
        /// none.
        /// </returns>
        public EffectHandle? EnsureHandle(AttributeEffect effect)
        {
            return EnsureHandle(effect, refreshDuration: true);
        }

        /// <summary>
        /// Ensures an effect handle exists for the specified effect, optionally refreshing its duration if already active.
        /// </summary>
        /// <param name="effect">The effect to apply or refresh.</param>
        /// <param name="refreshDuration">
        /// When <c>true</c>, attempts to refresh the effect's duration when it is already active and supports reapplication.
        /// </param>
        /// <returns>
        /// An active handle for the effect, or <c>null</c> when <see cref="ApplyEffect(AttributeEffect)"/> produces
        /// none.
        /// </returns>
        public EffectHandle? EnsureHandle(AttributeEffect effect, bool refreshDuration)
        {
            return EnsureHandle(effect, refreshDuration, Time.time);
        }

        /// <summary>
        /// Attempts to refresh the duration of the specified effect handle, including during another effect's removal callback.
        /// </summary>
        /// <param name="handle">The handle to refresh.</param>
        /// <returns><c>true</c> if the duration was refreshed; otherwise, <c>false</c>.</returns>
        public bool RefreshEffect(EffectHandle handle)
        {
            return RefreshEffect(handle, ignoreReapplicationPolicy: false);
        }

        /// <summary>
        /// Attempts to refresh the duration of the specified effect handle, including during another effect's removal callback.
        /// </summary>
        /// <param name="handle">The handle to refresh.</param>
        /// <param name="ignoreReapplicationPolicy">
        /// When <c>true</c>, refreshes the duration even if <see cref="AttributeEffect.resetDurationOnReapplication"/> is <c>false</c>.
        /// </param>
        /// <returns><c>true</c> if the duration was refreshed; otherwise, <c>false</c>.</returns>
        public bool RefreshEffect(EffectHandle handle, bool ignoreReapplicationPolicy)
        {
            return RefreshEffect(handle, ignoreReapplicationPolicy, Time.time);
        }

        internal void RemoveSelectedEffects(List<EffectHandle> selection)
        {
            RemoveEffectsCore(selection)?.Throw();
        }

        internal void RemoveAndRecordFailure(EffectHandle handle, ref TeardownFailures failures)
        {
            try
            {
                RemoveEffectCore(handle, ref failures);
            }
            catch (Exception removalFailure)
            {
                failures.Record(this, removalFailure);
            }
        }

        /// <summary>
        /// Registers an AttributesComponent to receive effect modifications.
        /// Called automatically by AttributesComponent during Awake.
        /// </summary>
        /// <param name="attributesComponent">The component to register.</param>
        internal void Register(AttributesComponent attributesComponent)
        {
            _attributes ??= new HashSet<AttributesComponent>();
            _ = _attributes.Add(attributesComponent);
        }

        /// <summary>
        /// Unregisters an AttributesComponent from receiving effect modifications.
        /// Called automatically by AttributesComponent during OnDestroy.
        /// </summary>
        /// <param name="attributesComponent">The component to unregister.</param>
        internal void Remove(AttributesComponent attributesComponent)
        {
            _attributes?.Remove(attributesComponent);
        }

        internal EffectHandle? ApplyEffectAtTime(
            AttributeEffect effect,
            float currentTime,
            float? durationSeconds = null
        )
        {
            return
                TryApplyEffectAtTime(effect, currentTime, durationSeconds, out EffectHandle handle)
                && handle.Issuer != null
                ? handle
                : null;
        }

        internal bool TryGetRemainingDuration(
            EffectHandle handle,
            float currentTime,
            out float remainingDuration
        )
        {
            long handleId = handle.id;
            if (
                !Owns(handle)
                || _effectExpirations == null
                || !_effectExpirations.TryGetValue(handleId, out EffectTiming timing)
            )
            {
                remainingDuration = 0f;
                return false;
            }

            double timeRemaining =
                WallMath.IsFinite(timing.startTime) && WallMath.IsFinite(currentTime)
                    ? CompensatedTime.RemainingDuration(
                        timing.startTime,
                        timing.duration,
                        currentTime
                    )
                    : (float)((double)timing.startTime + timing.duration) - currentTime;
            if (timeRemaining < 0f)
            {
                timeRemaining = 0f;
            }

            remainingDuration = (float)timeRemaining;
            return true;
        }

        internal EffectHandle? EnsureHandle(
            AttributeEffect effect,
            bool refreshDuration,
            float currentTime
        )
        {
            if (_retired || this == null || !CanApply(effect, null))
            {
                return null;
            }

            foreach (EffectHandle handle in _appliedEffects)
            {
                if (handle.effect == effect)
                {
                    if (refreshDuration)
                    {
                        _ = RefreshEffect(
                            handle,
                            ignoreReapplicationPolicy: false,
                            currentTime: currentTime
                        );
                    }

                    return handle;
                }
            }

            return ApplyEffectAtTime(effect, currentTime);
        }

        internal bool RefreshEffect(
            EffectHandle handle,
            bool ignoreReapplicationPolicy,
            float currentTime
        )
        {
            AttributeEffect effect = handle.effect;
            if (effect == null)
            {
                return false;
            }

            if (effect.durationType != ModifierDurationType.Duration)
            {
                return false;
            }

            if (!ignoreReapplicationPolicy && !effect.resetDurationOnReapplication)
            {
                return false;
            }

            long handleId = handle.id;
            if (
                !Owns(handle)
                || _retired
                || effect.transientOwner?.IsRetired == true
                || _effectExpirations == null
                || !_effectExpirations.TryGetValue(handleId, out EffectTiming timing)
            )
            {
                return false;
            }

            _effectExpirations[handleId] = new EffectTiming(
                currentTime,
                timing.hasOverride ? timing.duration : effect.duration,
                timing.hasOverride,
                0
            );
            return true;
        }

        internal int ProcessBehaviorTicks(float deltaTime)
        {
            if (_behaviorsByHandleId == null || _behaviorsByHandleId.Count <= 0)
            {
                return 0;
            }

            int processedTicks = 0;
            ++_traversalDepth;
            try
            {
                using PooledResource<List<long>> behaviorHandleIdsResource = Buffers<long>.List.Get(
                    out List<long> behaviorHandleIdsBuffer
                );
                behaviorHandleIdsBuffer.AddRange(_behaviorsByHandleId.Keys);

                foreach (long handleId in behaviorHandleIdsBuffer)
                {
                    if (
                        !_activeEffectsById.TryGetValue(
                            handleId,
                            out (EffectHandle handle, EffectStackKey stackKey) active
                        )
                    )
                    {
                        continue;
                    }

                    if (
                        !_behaviorsByHandleId.TryGetValue(
                            handleId,
                            out PooledResource<List<EffectBehavior>> behaviorLease
                        )
                    )
                    {
                        continue;
                    }

                    List<EffectBehavior> behaviors = behaviorLease.resource;
                    EffectBehaviorContext context = new(this, active.handle, deltaTime);
                    foreach (EffectBehavior behavior in behaviors)
                    {
                        if (behavior == null)
                        {
                            continue;
                        }

                        behavior.OnTick(context);
                        ++processedTicks;
                        // OnTick can remove the handle and destroy every remaining clone.
                        if (!_activeEffectsById.ContainsKey(handleId))
                        {
                            break;
                        }
                    }
                }
            }
            finally
            {
                EndTraversal();
            }

            return processedTicks;
        }

        internal int ProcessPeriodicEffects(float currentTime, float deltaTime)
        {
            if (_periodicEffectStates == null || _periodicEffectStates.Count <= 0)
            {
                return 0;
            }

            int consumedTicks = 0;
            ++_traversalDepth;
            try
            {
                using PooledResource<List<long>> periodicRemovalResource = Buffers<long>.List.Get(
                    out List<long> periodicRemovalBuffer
                );
                using PooledResource<List<long>> periodHandleIdsResource = Buffers<long>.List.Get(
                    out List<long> periodicHandleIdsBuffer
                );
                periodicHandleIdsBuffer.AddRange(_periodicEffectStates.Keys);

                foreach (long handleId in periodicHandleIdsBuffer)
                {
                    if (
                        !_activeEffectsById.TryGetValue(
                            handleId,
                            out (EffectHandle handle, EffectStackKey stackKey) active
                        )
                    )
                    {
                        periodicRemovalBuffer.Add(handleId);
                        continue;
                    }

                    if (
                        !_periodicEffectStates.TryGetValue(
                            handleId,
                            out PooledResource<List<PeriodicEffectRuntimeState>> runtimesLease
                        )
                    )
                    {
                        continue;
                    }

                    List<PeriodicEffectRuntimeState> runtimes = runtimesLease.resource;
                    bool hasActive = false;
                    bool stillApplied = true;

                    foreach (PeriodicEffectRuntimeState runtimeState in runtimes)
                    {
                        if (runtimeState == null)
                        {
                            continue;
                        }

                        int consumedTicksThisUpdate = 0;
                        while (
                            consumedTicksThisUpdate < MaxPeriodicCatchUpTicksPerUpdate
                            && _activeEffectsById.ContainsKey(handleId)
                            && TryConsumePeriodicTick(handleId, runtimeState, currentTime)
                        )
                        {
                            ++consumedTicksThisUpdate;
                            ++consumedTicks;
                            ApplyPeriodicTick(active.handle, runtimeState, currentTime, deltaTime);
                        }

                        // A periodic callback can cancel the effect; remaining definitions must not tick afterward.
                        if (!_activeEffectsById.ContainsKey(handleId))
                        {
                            stillApplied = false;
                            break;
                        }

                        if (!runtimeState.IsComplete)
                        {
                            hasActive = true;
                        }
                    }

                    if (stillApplied && !hasActive)
                    {
                        periodicRemovalBuffer.Add(handleId);
                    }
                }

                foreach (long periodicHandleId in periodicRemovalBuffer)
                {
                    if (
                        _periodicEffectStates.Remove(
                            periodicHandleId,
                            out PooledResource<List<PeriodicEffectRuntimeState>> lease
                        )
                    )
                    {
                        ReleasePeriodicStateList(lease);
                    }
                }
            }
            finally
            {
                EndTraversal();
            }

            return consumedTicks;
        }

        internal void ProcessEffectExpirations(float currentTime, float deltaTime = 0f)
        {
            if (_effectExpirations == null || _effectExpirations.Count <= 0)
            {
                return;
            }

            _expiredEffectIds ??= new List<long>();
            _expiredEffectIds.Clear();
            foreach (KeyValuePair<long, EffectTiming> entry in _effectExpirations)
            {
                if (HasExpired(entry.Value, currentTime))
                {
                    _expiredEffectIds.Add(entry.Key);
                }
            }

            Exception teardownFailure = null;
            try
            {
                // Teardown callbacks can clear this list through OnDestroy; finish expirations before reporting failures.
#pragma warning disable WUH013 // Teardown callbacks can clear this list through OnDestroy.
                for (int i = 0; i < _expiredEffectIds.Count; ++i)
                {
                    if (
                        _activeEffectsById.TryGetValue(
                            _expiredEffectIds[i],
                            out (EffectHandle handle, EffectStackKey stackKey) expired
                        )
                        && _effectExpirations.TryGetValue(
                            expired.handle.id,
                            out EffectTiming timing
                        )
                        && HasExpired(timing, currentTime)
                    )
                    {
                        teardownFailure = RecordFailure(
                            teardownFailure,
                            RunLastPeriodicTicks(expired.handle, timing, currentTime, deltaTime)
                        );
                        // A last tick can refresh the duration.
                        if (
                            _effectExpirations.TryGetValue(expired.handle.id, out timing)
                            && HasExpired(timing, currentTime)
                        )
                        {
                            teardownFailure = RecordFailure(
                                teardownFailure,
                                RemoveEffectCore(expired.handle)?.SourceException
                            );
                        }
                    }
                }
#pragma warning restore WUH013
            }
            finally
            {
                _expiredEffectIds.Clear();
            }

            if (teardownFailure != null)
            {
                ExceptionDispatchInfo.Capture(teardownFailure).Throw();
            }
        }

        internal void ReleaseDestroyedOwner()
        {
            if (_retired)
            {
                return;
            }

            _retired = true;
            _lifetime?.Retire();

            // Destruction can interrupt OnTick; normal traversal unwinding preserves the deferred-release counter.
            ++_traversalDepth;
            try
            {
                Exception teardownFailure;
                try
                {
                    teardownFailure = RemoveEffectsCore(_appliedEffects)?.SourceException;
                }
                catch (Exception removalFailure)
                {
                    teardownFailure = removalFailure;
                }

                if (_lifetime != null)
                {
                    teardownFailure = _lifetime.Release(teardownFailure);
                }

                if (teardownFailure != null)
                {
                    TeardownFailures.Report(
                        this,
                        $"Effect teardown during destruction raised an exception.",
                        teardownFailure
                    );
                }

                if (0 < _handlesByStackKey.Count)
                {
                    using PooledResource<List<EffectStackKey>> stackKeysResource =
                        Buffers<EffectStackKey>.List.Get(out List<EffectStackKey> stackKeys);
                    stackKeys.AddRange(_handlesByStackKey.Keys);
                    foreach (EffectStackKey stackKey in stackKeys)
                    {
                        if (
                            _handlesByStackKey.TryGetValue(
                                stackKey,
                                out PooledResource<List<EffectHandle>> lease
                            )
                        )
                        {
                            ReleaseHandleList(lease);
                        }
                    }
                    _handlesByStackKey.Clear();
                }

                if (_instancedCosmeticEffects != null)
                {
                    foreach (
                        KeyValuePair<
                            EffectHandle,
                            PooledResource<List<CosmeticGrant>>
                        > cosmetic in _instancedCosmeticEffects
                    )
                    {
                        ReleaseCosmeticGrantList(cosmetic.Value);
                    }
                    _instancedCosmeticEffects.Clear();
                }

                if (_periodicEffectStates != null)
                {
                    foreach (
                        KeyValuePair<
                            long,
                            PooledResource<List<PeriodicEffectRuntimeState>>
                        > periodic in _periodicEffectStates
                    )
                    {
                        ReleasePeriodicStateList(periodic.Value);
                    }
                    _periodicEffectStates.Clear();
                }

                if (_behaviorsByHandleId != null)
                {
                    foreach (
                        KeyValuePair<
                            long,
                            PooledResource<List<EffectBehavior>>
                        > behavior in _behaviorsByHandleId
                    )
                    {
                        ReleaseBehaviorList(behavior.Value);
                    }
                    _behaviorsByHandleId.Clear();
                }

                _effectExpirations?.Clear();
                _activeEffectsById.Clear();
                if (_handlesWithAppliedCosmetics != null)
                {
                    foreach (
                        KeyValuePair<
                            long,
                            PooledResource<List<CosmeticGrant>>
                        > started in _handlesWithAppliedCosmetics
                    )
                    {
                        if (started.Value.resource != null)
                        {
                            ReleaseCosmeticGrantList(started.Value);
                        }
                    }
                    _handlesWithAppliedCosmetics.Clear();
                }
                _expiredEffectIds?.Clear();
                _appliedEffects.Clear();
            }
            finally
            {
                EndTraversal();
            }
        }

        private EffectLifetime CreateLifetime()
        {
            _originalTarget = gameObject;
            return new EffectLifetime(this);
        }

        private bool Owns(EffectHandle handle)
        {
            return !DestroyedBeforeAwake && WasIssuedHere(handle);
        }

        private bool WasIssuedHere(EffectHandle handle)
        {
            return _lifetime != null && ReferenceEquals(handle.Issuer, _lifetime);
        }

        private bool CanContinueApplication(long handleId)
        {
            // An activation callback can destroy an inactive target without running OnDestroy.
            return !DestroyedBeforeAwake && _activeEffectsById.ContainsKey(handleId);
        }

        private bool TryApplyEffectAtTime(
            AttributeEffect effect,
            float currentTime,
            float? durationSeconds,
            out EffectHandle handle
        )
        {
            if (
                _retired
                || this == null
                || !CanApply(effect, durationSeconds)
                || (effect.transientOwner != null && !_initialized)
            )
            {
                handle = default;
                return false;
            }

            if (effect.durationType == ModifierDurationType.Instant)
            {
                // Warn once per asset; the Inspector reports the same fixable configuration error.
                if (effect.ShouldReportInstantWithHandleData())
                {
                    this.LogWarn(
                        $"Effect {effect.name} defines periodic or behaviour data but is Instant. These features require a Duration or Infinite effect.",
                        stackTrace: false
                    );
                }

                InternalApplyEffect(effect);
                handle = default;
                return true;
            }

            EffectStackKey stackKey = effect.GetStackKey();
            List<EffectHandle> existingHandles = TryGetStackHandles(stackKey);

            switch (effect.stackingMode)
            {
                case EffectStackingMode.Ignore:
                case EffectStackingMode.Refresh:
                {
                    if (existingHandles is { Count: > 0 })
                    {
                        EffectHandle existing = existingHandles[0];
                        if (!CanApply(existing.effect, durationSeconds))
                        {
                            handle = default;
                            return false;
                        }

                        if (effect.stackingMode == EffectStackingMode.Refresh)
                        {
                            InternalApplyEffect(
                                existing,
                                currentTime,
                                durationSeconds,
                                refresh: true
                            );
                        }

                        handle = existing;
                        return true;
                    }

                    break;
                }
                case EffectStackingMode.Replace:
                {
                    if (existingHandles is { Count: > 0 })
                    {
                        using PooledResource<List<EffectHandle>> handleBufferResource =
                            Buffers<EffectHandle>.List.Get(out List<EffectHandle> handleBuffer);
                        handleBuffer.AddRange(existingHandles);
                        foreach (EffectHandle replaced in handleBuffer)
                        {
                            RemoveEffect(replaced);
                            if (!CanContinueEviction(effect, durationSeconds))
                            {
                                handle = default;
                                return false;
                            }
                        }

                        // Callbacks can repopulate this group or return the original list to the pool.
                        if (TryGetStackHandles(stackKey) is { Count: > 0 })
                        {
                            handle = default;
                            return false;
                        }
                    }

                    break;
                }
                case EffectStackingMode.Stack:
                {
                    if (
                        0 < effect.maximumStacks
                        && !TryEvictToStackCap(effect, stackKey, existingHandles, durationSeconds)
                    )
                    {
                        handle = default;
                        return false;
                    }

                    break;
                }
            }

            _lifetime ??= CreateLifetime();
            EffectHandle newHandle = EffectHandle.CreateInstance(effect, _lifetime, _initialized);
            RegisterActiveHandle(stackKey, newHandle);
            try
            {
                effect.transientOwner?.Track(newHandle);
                InternalApplyEffect(newHandle, currentTime, durationSeconds, refresh: false);
            }
            catch
            {
                // Unwind failed applications because no caller receives the handle; preserve the original exception.
                Exception rollbackFailure = RemoveEffectCore(newHandle)?.SourceException;
                if (rollbackFailure != null)
                {
                    TeardownFailures.Report(
                        this,
                        $"Rolling back a failed application of effect {newHandle.id} raised a second exception.",
                        rollbackFailure
                    );
                }

                throw;
            }

            handle = newHandle;
            return true;
        }

        private void Awake()
        {
            _lifetime?.StopWatching();
            BindSiblings();
            _initialized = true;
        }

        private void BindSiblings()
        {
            // Rebinding the sibling set drops components destroyed before the first activation.
            if (_attributes != null)
            {
                foreach (AttributesComponent recipient in _attributes)
                {
                    if (recipient == null && !ReferenceEquals(recipient, null))
                    {
                        recipient.ReleaseDestroyedGrants();
                    }
                }
            }
            this.AssignRelationalComponents();
        }

        private List<EffectHandle> TryGetStackHandles(EffectStackKey stackKey)
        {
            return _handlesByStackKey.TryGetValue(
                stackKey,
                out PooledResource<List<EffectHandle>> lease
            )
                ? lease.resource
                : null;
        }

        private void RegisterActiveHandle(EffectStackKey stackKey, EffectHandle handle)
        {
            _activeEffectsById[handle.id] = (handle, stackKey);

            List<EffectHandle> handles;
            if (
                !_handlesByStackKey.TryGetValue(
                    stackKey,
                    out PooledResource<List<EffectHandle>> handlesLease
                )
            )
            {
                handlesLease = RentHandleList(out handles);
                _handlesByStackKey.Add(stackKey, handlesLease);
            }
            else
            {
                handles = handlesLease.resource;
            }

            handles.Add(handle);
        }

        private bool CanContinueEviction(AttributeEffect effect, float? durationSeconds)
        {
            // A removal callback can change the definition after the instant branch ran.
            return !_retired
                && this != null
                && CanApply(effect, durationSeconds)
                && effect.durationType != ModifierDurationType.Instant;
        }

        private bool TryEvictToStackCap(
            AttributeEffect effect,
            EffectStackKey stackKey,
            List<EffectHandle> existingHandles,
            float? durationSeconds
        )
        {
            // Resolve again after callbacks because removal can return this list to the pool for immediate reuse.
            List<EffectHandle> stackHandles = existingHandles;
            while (stackHandles is { Count: > 0 } && effect.maximumStacks <= stackHandles.Count)
            {
                int handlesBeforeEviction = stackHandles.Count;
                RemoveEffect(stackHandles[0]);
                if (!CanContinueEviction(effect, durationSeconds))
                {
                    return false;
                }

                stackHandles = TryGetStackHandles(stackKey);
                if (stackHandles != null && handlesBeforeEviction <= stackHandles.Count)
                {
                    this.LogWarn(
                        $"Evicting a stack of {effect.name} made no progress because a removal callback re-applied it, so this application is refused rather than exceeding maximumStacks of {effect.maximumStacks}."
                    );
                    return false;
                }
            }

            return true;
        }

        private ExceptionDispatchInfo RemoveEffectsCore(List<EffectHandle> selection)
        {
            if (selection.Count == 0)
            {
                return null;
            }
            TeardownFailures failures = new(deferReports: true);
            if (selection.Count == 1)
            {
                RemoveAndRecordFailure(selection[0], ref failures);
                return failures.Finish();
            }

            // Renting a pooled list can invoke OnPurge and change the selection before the copy.
            using PooledArray<EffectHandle> pending = SystemArrayPool<EffectHandle>.Get(
                selection.Count
            );
            selection.CopyTo(pending.array);
            foreach (EffectHandle handle in pending.array.AsSpan(0, pending.length))
            {
                RemoveAndRecordFailure(handle, ref failures);
            }
            return failures.Finish();
        }

        private void OnDestroy()
        {
            ReleaseDestroyedOwner();
        }

        private PooledResource<List<EffectHandle>> DetachStackHandle(
            EffectStackKey stackKey,
            EffectHandle handle
        )
        {
            if (
                !_handlesByStackKey.TryGetValue(
                    stackKey,
                    out PooledResource<List<EffectHandle>> handlesLease
                )
            )
            {
                return default;
            }

            List<EffectHandle> handles = handlesLease.resource;
            _ = handles.Remove(handle);
            if (handles.Count != 0)
            {
                return default;
            }

            _ = _handlesByStackKey.Remove(stackKey);
            return handlesLease;
        }

        // Complete teardown before reporting the first callback failure; callers decide whether to propagate it.
        private ExceptionDispatchInfo RemoveEffectCore(EffectHandle handle)
        {
            TeardownFailures failures = default;
            RemoveEffectCore(handle, ref failures);
            return failures.Finish();
        }

        private void RemoveEffectCore(EffectHandle handle, ref TeardownFailures failures)
        {
            long handleId = handle.id;
            if (
                // Direct cleanup still works when Unity skipped OnDestroy before the first activation.
                !WasIssuedHere(handle)
                || !_activeEffectsById.Remove(
                    handleId,
                    out (EffectHandle handle, EffectStackKey stackKey) removed
                )
            )
            {
                // Unknown, or already detached by an outer frame of this same transition.
                return;
            }

            removed.handle.effect.transientOwner?.Forget(handle);
            _ = _effectExpirations?.Remove(handleId);
            _ = _appliedEffects.Remove(handle);
            if (!_initialized && _activeEffectsById.Count == 0)
            {
                _lifetime.StopWatching();
            }
            // Return both lists after cleanup because a purge callback can destroy this handler.
            PooledResource<List<EffectHandle>> stackLease = DetachStackHandle(
                removed.stackKey,
                handle
            );
            PooledResource<List<PeriodicEffectRuntimeState>> periodicLease = default;
            _ = _periodicEffectStates?.Remove(handleId, out periodicLease);
            try
            {
                ReleaseContributions(handle, default, ref failures);
            }
            finally
            {
                if (stackLease.resource != null)
                {
                    ReleaseHandleList(stackLease);
                }
                if (periodicLease.resource != null)
                {
                    ReleasePeriodicStateList(periodicLease);
                }
            }
        }

        private void ReleaseContributions(
            EffectHandle handle,
            in RefreshChanges changes,
            ref TeardownFailures failures
        )
        {
            long handleId = handle.id;
            bool removing = changes.version == 0;
            PooledResource<List<EffectBehavior>> behaviorLease = default;
            bool hasBehaviors =
                removing
                && _behaviorsByHandleId != null
                && _behaviorsByHandleId.Remove(handleId, out behaviorLease);
            PooledResource<List<CosmeticGrant>> cosmeticLease = default;
            PooledResource<List<CosmeticGrant>> sharedLease = default;
            if (removing || changes.startedCosmetics)
            {
                _ = _instancedCosmeticEffects?.Remove(handle, out cosmeticLease);
                _ = _handlesWithAppliedCosmetics?.Remove(handleId, out sharedLease);
            }

            ++_traversalDepth;
            try
            {
                if (removing)
                {
                    RunAttributeRemoval(handle, ref failures);
                    RunTagRemoval(handle, ref failures);
                }
                else
                {
                    TagHandler tags = _tagHandler;
                    PooledResource<List<string>> addedTags =
                        changes.tags.IsHeld && tags != null ? tags.DetachTags(handle) : default;
                    AttributesComponent.RollbackRefresh(
                        _attributes,
                        handle,
                        changes.version,
                        ref failures
                    );
                    if (addedTags.resource != null)
                    {
                        try
                        {
                            tags.RemoveTrackedTags(addedTags, ref failures);
                        }
                        catch (Exception tagFailure)
                        {
                            failures.Record(this, tagFailure);
                        }
                    }
                }
                if (cosmeticLease.resource != null)
                {
                    RemoveCosmeticEffects(
                        cosmeticLease.resource,
                        destroyInstances: true,
                        ref failures
                    );
                }
                if (sharedLease.resource != null)
                {
                    RemoveCosmeticEffects(
                        sharedLease.resource,
                        destroyInstances: false,
                        ref failures
                    );
                }
                if (removing && !MissingTarget)
                {
                    try
                    {
                        OnEffectRemoved?.Invoke(handle);
                    }
                    catch (Exception eventFailure)
                    {
                        failures.Record(this, eventFailure);
                    }
                }
                if (hasBehaviors)
                {
                    RunBehaviorRemoval(handle, behaviorLease.resource, ref failures);
                }
            }
            finally
            {
                if (hasBehaviors)
                {
                    ReleaseBehaviorList(behaviorLease);
                }

                if (cosmeticLease.resource != null)
                {
                    ReleaseCosmeticGrantList(cosmeticLease);
                }

                if (sharedLease.resource != null)
                {
                    ReleaseCosmeticGrantList(sharedLease);
                }

                EndTraversal();
            }
        }

        private void RunAttributeRemoval(EffectHandle handle, ref TeardownFailures failures)
        {
            if (_attributes == null)
            {
                return;
            }

            using PooledResource<List<AttributesComponent>> lease = SnapshotAttributes(
                out List<AttributesComponent> attributes
            );
            foreach (AttributesComponent attributesComponent in attributes)
            {
                if (attributesComponent == null)
                {
                    // A never-active component can miss OnDestroy. Touch only managed state.
                    if (!ReferenceEquals(attributesComponent, null))
                    {
                        attributesComponent.ReleaseDestroyedGrants();
                    }
                    continue;
                }

                try
                {
                    attributesComponent.RemoveTrackedAttributeModifications(handle, ref failures);
                }
                catch (Exception attributeFailure)
                {
                    failures.Record(this, attributeFailure);
                }
            }
        }

        // Snapshot before callbacks can mutate registration; callers must also skip destroyed snapshot entries.
        private PooledResource<List<AttributesComponent>> SnapshotAttributes(
            out List<AttributesComponent> attributes
        )
        {
            PooledResource<List<AttributesComponent>> lease = Buffers<AttributesComponent>.List.Get(
                out attributes
            );
            try
            {
                if (_attributes != null)
                {
                    attributes.AddRange(_attributes);
                }

                return lease;
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }

        // Remove attributes before tags so cosmetic callbacks can inspect the remaining tags.
        private void RunTagRemoval(EffectHandle handle, ref TeardownFailures failures)
        {
            if (!_initialized && _tagHandler == null && this != null)
            {
                this.AssignRelationalComponents();
            }

            if (_tagHandler == null)
            {
                if (!ReferenceEquals(_tagHandler, null))
                {
                    _tagHandler.ReleaseDestroyedTags();
                }
                return;
            }

            try
            {
                _ = _tagHandler.RemoveHandleTags(handle, ref failures);
            }
            catch (Exception tagFailure)
            {
                failures.Record(this, tagFailure);
            }
        }

        private void RunBehaviorRemoval(
            EffectHandle handle,
            List<EffectBehavior> behaviors,
            ref TeardownFailures failures
        )
        {
            EffectBehaviorContext context = new(this, handle, 0f);
            foreach (EffectBehavior behavior in behaviors)
            {
                if (behavior == null)
                {
                    continue;
                }

                try
                {
                    if (!MissingTarget)
                    {
                        behavior.OnRemove(context);
                    }
                }
                catch (Exception behaviorFailure)
                {
                    failures.Record(this, behaviorFailure);
                }

                // A pending handler can be retired by an editor update outside play mode.
                try
                {
                    behavior.SmartDestroy();
                }
                catch (Exception cleanupFailure)
                {
                    failures.Record(this, cleanupFailure);
                }
            }
        }

        private Exception RecordFailure(Exception firstFailure, Exception failure)
        {
            return TeardownFailures.KeepFirst(this, firstFailure, failure);
        }

        private void InternalApplyEffect(
            EffectHandle handle,
            float currentTime,
            float? durationSeconds,
            bool refresh
        )
        {
            RefreshChanges changes = default;
            if (refresh)
            {
                changes.version = ++_refreshVersion;
            }
            else
            {
                _appliedEffects.Add(handle);
            }

            long handleId = handle.id;
            AttributeEffect effect = handle.effect;
            EffectTiming? previous = null;
            if (
                effect.durationType == ModifierDurationType.Duration
                && (!refresh || effect.resetDurationOnReapplication)
            )
            {
                _effectExpirations ??= new Dictionary<long, EffectTiming>();
                if (refresh && _effectExpirations.TryGetValue(handleId, out EffectTiming prior))
                {
                    previous = prior;
                }

                _effectExpirations[handleId] = new EffectTiming(
                    currentTime,
                    durationSeconds ?? effect.duration,
                    durationSeconds.HasValue,
                    changes.version
                );
            }

            if (!refresh)
            {
                if (!_initialized)
                {
                    if (_tagHandler == null)
                    {
                        this.AssignRelationalComponents();
                    }
                    _lifetime.WatchUntilAwake(_tagHandler);
                }
                RegisterPeriodicRuntime(handle, currentTime);
                RegisterBehaviors(handle);
                // OnApply can remove this handle; applying further state would leave it without a removal path.
                if (!CanContinueApplication(handleId))
                {
                    return;
                }
            }

            try
            {
                if (!_initialized && _tagHandler == null)
                {
                    this.AssignRelationalComponents();
                }

                if (_tagHandler != null && effect.effectTags is { Count: > 0 })
                {
                    changes.tags = _tagHandler.ApplyHandleTags(handle);
                    if (!CanContinueApplication(handleId))
                    {
                        return;
                    }
                }

                if (effect.cosmeticEffects is { Count: > 0 })
                {
                    InternalApplyCosmeticEffects(handle, ref changes);
                    if (!CanContinueApplication(handleId))
                    {
                        return;
                    }
                }

                if (effect.modifications is not { Count: > 0 })
                {
                    OnEffectApplied?.Invoke(handle);
                    return;
                }

                // Inactive siblings added since the last lookup have not registered through Awake.
                if (!_initialized)
                {
                    BindSiblings();
                }
                using PooledResource<List<AttributesComponent>> lease = SnapshotAttributes(
                    out List<AttributesComponent> attributes
                );
                try
                {
                    foreach (AttributesComponent attributesComponent in attributes)
                    {
                        if (attributesComponent == null)
                        {
                            continue;
                        }

                        attributesComponent.ApplyTrackedModifications(handle, changes.version);
                        if (!CanContinueApplication(handleId))
                        {
                            return;
                        }
                    }

                    OnEffectApplied?.Invoke(handle);
                }
                finally
                {
                    // Rebinding during a callback can hide a destroyed recipient from rollback.
                    foreach (AttributesComponent recipient in attributes)
                    {
                        if (!ReferenceEquals(recipient, null))
                        {
                            recipient.CheckForDestruction();
                        }
                    }
                }
            }
            catch (Exception failure) when (refresh)
            {
                if (_activeEffectsById.ContainsKey(handleId))
                {
                    // A nested refresh can write exactly the same deadline and still own it.
                    if (
                        _effectExpirations != null
                        && _effectExpirations.TryGetValue(handleId, out EffectTiming current)
                        && current.refresh == changes.version
                    )
                    {
                        if (previous.HasValue)
                        {
                            _effectExpirations[handleId] = previous.Value;
                        }
                        else
                        {
                            _ = _effectExpirations.Remove(handleId);
                        }
                    }

                    TeardownFailures rollback = default;
                    rollback.Record(this, failure);
                    ReleaseContributions(handle, changes, ref rollback);
                }

                throw;
            }
        }

        private void InternalApplyEffect(AttributeEffect effect)
        {
            if (effect.effectTags is { Count: > 0 })
            {
                if (!_initialized && _tagHandler == null)
                {
                    this.AssignRelationalComponents();
                }

                if (_tagHandler != null)
                {
                    _tagHandler.ForceApplyEffect(effect);
                    if (MissingHandler)
                    {
                        return;
                    }
                }
            }

            if (effect.cosmeticEffects is { Count: > 0 })
            {
                InternalApplyCosmeticEffects(effect);
                if (MissingHandler)
                {
                    return;
                }
            }

            if (effect.modifications is { Count: > 0 })
            {
                if (!_initialized)
                {
                    BindSiblings();
                }
                using PooledResource<List<AttributesComponent>> lease = SnapshotAttributes(
                    out List<AttributesComponent> attributes
                );
                foreach (AttributesComponent attributesComponent in attributes)
                {
                    if (attributesComponent != null)
                    {
                        attributesComponent.ForceApplyAttributeModifications(effect);
                    }
                }
            }
        }

        private void RegisterPeriodicRuntime(EffectHandle handle, float startTime)
        {
            AttributeEffect effect = handle.effect;
            if (effect.periodicEffects is not { Count: > 0 })
            {
                return;
            }

            List<PeriodicEffectRuntimeState> runtimeStates = null;
            PooledResource<List<PeriodicEffectRuntimeState>> runtimeStatesLease = default;

            foreach (PeriodicEffectDefinition definition in effect.periodicEffects)
            {
                if (definition == null)
                {
                    continue;
                }

                if (runtimeStates == null)
                {
                    runtimeStatesLease = RentPeriodicStateList(out runtimeStates);
                }

                runtimeStates.Add(new PeriodicEffectRuntimeState(definition, startTime));
            }

            if (runtimeStates is { Count: > 0 })
            {
                _periodicEffectStates ??=
                    new Dictionary<long, PooledResource<List<PeriodicEffectRuntimeState>>>();
                _periodicEffectStates[handle.id] = runtimeStatesLease;
            }
            else if (runtimeStates != null)
            {
                RecyclePeriodicStateList(runtimeStatesLease);
            }
        }

        private void RegisterBehaviors(EffectHandle handle)
        {
            AttributeEffect effect = handle.effect;
            if (effect.behaviors is not { Count: > 0 })
            {
                return;
            }

            long handleId = handle.id;
            List<EffectBehavior> instances = null;
            PooledResource<List<EffectBehavior>> lease = default;
            bool registered = false;
            try
            {
                // A later clone's OnEnable can remove the handle before any OnApply has run.
                foreach (EffectBehavior behavior in effect.behaviors)
                {
                    if (behavior == null)
                    {
                        continue;
                    }

                    if (instances == null)
                    {
                        lease = RentBehaviorList(out instances);
                    }

                    EffectBehavior clone = Instantiate(behavior);
                    if (clone != null)
                    {
                        instances.Add(clone);
                    }

                    if (!IsHandleActive(handle))
                    {
                        return;
                    }
                }

                if (instances is not { Count: > 0 })
                {
                    return;
                }

                _behaviorsByHandleId ??=
                    new Dictionary<long, PooledResource<List<EffectBehavior>>>();
                _behaviorsByHandleId.Add(handleId, lease);
                registered = true;
            }
            finally
            {
                if (!registered && instances != null)
                {
                    foreach (EffectBehavior pending in instances)
                    {
                        pending.SmartDestroy();
                    }

                    RecycleBehaviorList(lease);
                }
            }

            EffectBehaviorContext context = new(this, handle, 0f);
            ++_traversalDepth;
            try
            {
                foreach (EffectBehavior instance in instances)
                {
                    if (instance == null)
                    {
                        continue;
                    }

                    instance.OnApply(context);
                    if (!CanContinueApplication(handleId))
                    {
                        break;
                    }
                }
            }
            finally
            {
                EndTraversal();
            }
        }

        private bool TryConsumePeriodicTick(
            long handleId,
            PeriodicEffectRuntimeState runtimeState,
            float currentTime
        )
        {
            if (!runtimeState.IsNextTickDue(currentTime))
            {
                return false;
            }

            // Read again for each tick, because a callback can refresh the duration.
            if (
                _effectExpirations != null
                && _effectExpirations.TryGetValue(handleId, out EffectTiming timing)
                && WallMath.IsFinite(timing.startTime)
                && WallMath.IsFinite(timing.duration)
                && WallMath.IsFinite(currentTime)
                && !runtimeState.IsNextTickWithin(timing.startTime, timing.duration)
            )
            {
                return false;
            }

            runtimeState.ConsumeTick();
            return true;
        }

        // Runs what was due before the effect ended. No later pass can catch up, so the limit per pass does not apply.
        private Exception RunLastPeriodicTicks(
            EffectHandle handle,
            EffectTiming timing,
            float currentTime,
            float deltaTime
        )
        {
            long handleId = handle.id;
            if (
                _periodicEffectStates == null
                || !_periodicEffectStates.TryGetValue(
                    handleId,
                    out PooledResource<List<PeriodicEffectRuntimeState>> runtimesLease
                )
            )
            {
                return null;
            }

            if (!WallMath.IsFinite(timing.startTime) || !WallMath.IsFinite(timing.duration))
            {
                return null;
            }

            Exception firstFailure = null;
            ++_traversalDepth;
            try
            {
                foreach (PeriodicEffectRuntimeState runtimeState in runtimesLease.resource)
                {
                    while (
                        _activeEffectsById.ContainsKey(handleId)
                        && !runtimeState.IsComplete
                        && runtimeState.IsNextTickWithin(timing.startTime, timing.duration)
                    )
                    {
                        runtimeState.ConsumeTick();
                        try
                        {
                            ApplyPeriodicTick(handle, runtimeState, currentTime, deltaTime);
                        }
                        catch (Exception tickFailure)
                        {
                            firstFailure = RecordFailure(firstFailure, tickFailure);
                        }
                    }
                }
            }
            finally
            {
                EndTraversal();
            }

            return firstFailure;
        }

        private void ApplyPeriodicTick(
            EffectHandle handle,
            PeriodicEffectRuntimeState runtimeState,
            float currentTime,
            float deltaTime
        )
        {
            PeriodicEffectDefinition definition = runtimeState.definition;
            if (_attributes is { Count: > 0 } && definition.modifications is { Count: > 0 })
            {
                using PooledResource<List<AttributesComponent>> lease = SnapshotAttributes(
                    out List<AttributesComponent> attributes
                );
                foreach (AttributesComponent attributesComponent in attributes)
                {
                    if (attributesComponent != null)
                    {
                        attributesComponent.ApplyPeriodicAttributeModifications(
                            definition.modifications,
                            handle
                        );
                        if (!IsHandleActive(handle))
                        {
                            return;
                        }
                    }
                }
            }

            if (
                _behaviorsByHandleId != null
                && _behaviorsByHandleId.TryGetValue(
                    handle.id,
                    out PooledResource<List<EffectBehavior>> behaviorLease
                )
            )
            {
                List<EffectBehavior> behaviors = behaviorLease.resource;
                if (behaviors.Count == 0)
                {
                    return;
                }

                EffectBehaviorContext context = new(this, handle, deltaTime);
                PeriodicEffectTickContext tickContext = new(
                    definition,
                    runtimeState.ExecutedTicks,
                    currentTime
                );

                long handleId = handle.id;
                foreach (EffectBehavior behavior in behaviors)
                {
                    if (behavior == null)
                    {
                        continue;
                    }

                    behavior.OnPeriodicTick(context, tickContext);
                    // A periodic callback can remove the handle and tear down every remaining clone.
                    if (!_activeEffectsById.ContainsKey(handleId))
                    {
                        break;
                    }
                }
            }
        }

        private void InternalApplyCosmeticEffects(EffectHandle handle, ref RefreshChanges changes)
        {
            if (_instancedCosmeticEffects != null && _instancedCosmeticEffects.ContainsKey(handle))
            {
                return;
            }

            long handleId = handle.id;
            AttributeEffect effect = handle.effect;
            List<CosmeticGrant> instancedGrants = null;
            List<CosmeticGrant> sharedGrants = null;
            _handlesWithAppliedCosmetics ??=
                new Dictionary<long, PooledResource<List<CosmeticGrant>>>();
            // Refresh must not apply shared cosmetics twice for one eventual removal.
            if (!_handlesWithAppliedCosmetics.TryAdd(handleId, default))
            {
                return;
            }

            changes.startedCosmetics = true;
            ++_traversalDepth;
            try
            {
                foreach (CosmeticEffectData cosmeticEffectData in effect.cosmeticEffects)
                {
                    CosmeticEffectData cosmeticEffect = cosmeticEffectData;
                    if (cosmeticEffect == null)
                    {
                        // Warn once per asset without a stack trace; this is an authoring error.
                        if (effect.ShouldReportUnassignedCosmeticEffect())
                        {
                            this.LogError(
                                $"Effect {effect.name} has an unassigned CosmeticEffectData entry, which cannot be instanced and is skipped.",
                                stackTrace: false
                            );
                        }

                        continue;
                    }

                    bool requiresInstance = cosmeticEffectData.RequiresInstancing;
                    if (!IsHandleActive(handle))
                    {
                        return;
                    }

                    if (requiresInstance)
                    {
                        if (instancedGrants == null)
                        {
                            _instancedCosmeticEffects ??=
                                new Dictionary<EffectHandle, PooledResource<List<CosmeticGrant>>>();
                            // Publish before instantiation so reentrant removal or failure can clean up partial instances.
                            PooledResource<List<CosmeticGrant>> instancedCosmeticLease =
                                RentCosmeticGrantList(out instancedGrants);
                            if (!_instancedCosmeticEffects.TryAdd(handle, instancedCosmeticLease))
                            {
                                ReleaseCosmeticGrantList(instancedCosmeticLease);
                                break;
                            }
                        }

                        cosmeticEffect = Instantiate(
                            cosmeticEffectData,
                            transform.position,
                            Quaternion.identity
                        );
                        // Both activation and parenting can remove this handle synchronously.
                        bool registered = false;
                        try
                        {
                            if (cosmeticEffect == null || !IsHandleActive(handle))
                            {
                                return;
                            }

                            cosmeticEffect.transform.SetParent(transform, true);
                            if (cosmeticEffect == null || !IsHandleActive(handle))
                            {
                                return;
                            }

                            instancedGrants.Add(new CosmeticGrant(cosmeticEffect.gameObject));
                            registered = true;
                        }
                        finally
                        {
                            if (!registered && cosmeticEffect != null)
                            {
                                cosmeticEffect.gameObject.SmartDestroy();
                            }
                        }
                    }
                    else if (sharedGrants == null)
                    {
                        _handlesWithAppliedCosmetics[handleId] = RentCosmeticGrantList(
                            out sharedGrants
                        );
                    }

                    List<CosmeticGrant> grants = requiresInstance ? instancedGrants : sharedGrants;
                    using PooledResource<List<CosmeticEffectComponent>> cosmeticEffectsResource =
                        Buffers<CosmeticEffectComponent>.List.Get(
                            out List<CosmeticEffectComponent> cosmeticEffectsBuffer
                        );
                    cosmeticEffect.GetComponents(cosmeticEffectsBuffer);
                    foreach (CosmeticEffectComponent cosmeticComponent in cosmeticEffectsBuffer)
                    {
                        // Callbacks can destroy later snapshot entries, including during EditMode teardown.
                        if (cosmeticComponent == null)
                        {
                            continue;
                        }

                        // A callback can remove this hold or throw before the next sibling starts.
                        grants.Add(new CosmeticGrant(cosmeticComponent));
                        cosmeticComponent.OnApplyEffect(gameObject);
                        if (!CanContinueApplication(handleId))
                        {
                            break;
                        }
                    }

                    if (!CanContinueApplication(handleId))
                    {
                        break;
                    }
                }
            }
            finally
            {
                EndTraversal();
            }
        }

        private void InternalApplyCosmeticEffects(AttributeEffect attributeEffect)
        {
            foreach (CosmeticEffectData cosmeticEffectData in attributeEffect.cosmeticEffects)
            {
                if (cosmeticEffectData == null)
                {
                    if (attributeEffect.ShouldReportUnassignedCosmeticEffect())
                    {
                        this.LogError(
                            $"Effect {attributeEffect.name} has an unassigned CosmeticEffectData entry, which cannot be instanced and is skipped.",
                            stackTrace: false
                        );
                    }

                    continue;
                }

                bool requiresInstance = cosmeticEffectData.RequiresInstancing;
                if (MissingHandler)
                {
                    return;
                }
                if (requiresInstance)
                {
                    this.LogError(
                        $"CosmeticEffectData requires instancing, but can't instance (no handle)."
                    );
                    continue;
                }

                using PooledResource<List<CosmeticEffectComponent>> cosmeticEffectsResource =
                    Buffers<CosmeticEffectComponent>.List.Get(
                        out List<CosmeticEffectComponent> cosmeticEffectsBuffer
                    );
                cosmeticEffectData.GetComponents(cosmeticEffectsBuffer);
                foreach (CosmeticEffectComponent cosmeticComponent in cosmeticEffectsBuffer)
                {
                    if (cosmeticComponent == null)
                    {
                        continue;
                    }

                    cosmeticComponent.OnApplyEffect(gameObject);
                    if (MissingHandler)
                    {
                        return;
                    }
                }
            }
        }

        private void RemoveCosmeticEffects(
            List<CosmeticGrant> grants,
            bool destroyInstances,
            ref TeardownFailures failures
        )
        {
            foreach (CosmeticGrant grant in grants)
            {
                CosmeticEffectComponent component = grant.Component;
                if (component == null)
                {
                    continue;
                }

                if (MissingTarget)
                {
                    component.ForgetDestroyedTargets();
                    continue;
                }

                try
                {
                    component.OnRemoveEffect(EffectTarget);
                }
                catch (Exception cosmeticFailure)
                {
                    failures.Record(this, cosmeticFailure);
                }
            }

            if (!destroyInstances)
            {
                return;
            }

            for (int index = 0; index < grants.Count; ++index)
            {
                GameObject instance = grants[index].Instance;
                if (instance == null)
                {
                    continue;
                }

                if (MissingTarget)
                {
                    DestroyCosmeticObject(instance, ref failures);
                }
                else
                {
                    DestroyCosmeticInstance(instance, grants, index + 1, ref failures);
                }
            }
        }

        private void DestroyCosmeticInstance(
            GameObject instance,
            List<CosmeticGrant> grants,
            int firstComponent,
            ref TeardownFailures failures
        )
        {
            bool shouldDestroyGameObject = true;
            for (int index = firstComponent; index < grants.Count; ++index)
            {
                CosmeticGrant grant = grants[index];
                if (grant.StartsInstance)
                {
                    break;
                }

                CosmeticEffectComponent component = grant.Component;
                if (component == null)
                {
                    continue;
                }

                try
                {
                    if (component.CleansUpSelf)
                    {
                        shouldDestroyGameObject = false;
                        continue;
                    }
                }
                catch (Exception cleanupFailure)
                {
                    // Only a successful claim can transfer responsibility for the clone.
                    failures.Record(this, cleanupFailure);
                }

                DestroyCosmeticObject(component, ref failures);
            }

            if (shouldDestroyGameObject)
            {
                DestroyCosmeticObject(instance, ref failures);
            }
        }

        private void DestroyCosmeticObject(UnityEngine.Object target, ref TeardownFailures failures)
        {
            try
            {
                target.SmartDestroy();
            }
            catch (Exception destroyFailure)
            {
                failures.Record(this, destroyFailure);
            }
        }

        private void ReleaseBehaviorList(PooledResource<List<EffectBehavior>> lease)
        {
            if (0 < _traversalDepth)
            {
                _deferredBehaviorLeases ??= new List<PooledResource<List<EffectBehavior>>>();
                _deferredBehaviorLeases.Add(lease);
                return;
            }

            RecycleBehaviorList(lease);
        }

        private void ReleasePeriodicStateList(
            PooledResource<List<PeriodicEffectRuntimeState>> lease
        )
        {
            if (0 < _traversalDepth)
            {
                _deferredPeriodicLeases ??=
                    new List<PooledResource<List<PeriodicEffectRuntimeState>>>();
                _deferredPeriodicLeases.Add(lease);
                return;
            }

            RecyclePeriodicStateList(lease);
        }

        private void ReleaseHandleList(PooledResource<List<EffectHandle>> lease)
        {
            if (0 < _traversalDepth)
            {
                _deferredHandleLeases ??= new List<PooledResource<List<EffectHandle>>>();
                _deferredHandleLeases.Add(lease);
                return;
            }

            ClearAndDispose(lease);
        }

        private void ReleaseCosmeticGrantList(PooledResource<List<CosmeticGrant>> lease)
        {
            if (0 < _traversalDepth)
            {
                _deferredCosmeticLeases ??= new List<PooledResource<List<CosmeticGrant>>>();
                _deferredCosmeticLeases.Add(lease);
                return;
            }

            ClearAndDispose(lease);
        }

        private void EndTraversal()
        {
            --_traversalDepth;
            if (0 < _traversalDepth)
            {
                return;
            }

            FlushDeferredReleases();
        }

        // Drain after outermost traversal; revisit queues because releasing one lease may enqueue another.
        private void FlushDeferredReleases()
        {
            while (
                _deferredBehaviorLeases is { Count: > 0 }
                || _deferredPeriodicLeases is { Count: > 0 }
                || _deferredHandleLeases is { Count: > 0 }
                || _deferredCosmeticLeases is { Count: > 0 }
            )
            {
                while (_deferredBehaviorLeases is { Count: > 0 })
                {
                    int lastIndex = _deferredBehaviorLeases.Count - 1;
                    PooledResource<List<EffectBehavior>> lease = _deferredBehaviorLeases[lastIndex];
                    _deferredBehaviorLeases.RemoveAt(lastIndex);
                    RecycleBehaviorList(lease);
                }

                while (_deferredPeriodicLeases is { Count: > 0 })
                {
                    int lastIndex = _deferredPeriodicLeases.Count - 1;
                    PooledResource<List<PeriodicEffectRuntimeState>> lease =
                        _deferredPeriodicLeases[lastIndex];
                    _deferredPeriodicLeases.RemoveAt(lastIndex);
                    RecyclePeriodicStateList(lease);
                }

                while (_deferredHandleLeases is { Count: > 0 })
                {
                    int lastIndex = _deferredHandleLeases.Count - 1;
                    PooledResource<List<EffectHandle>> lease = _deferredHandleLeases[lastIndex];
                    _deferredHandleLeases.RemoveAt(lastIndex);
                    ClearAndDispose(lease);
                }

                while (_deferredCosmeticLeases is { Count: > 0 })
                {
                    int lastIndex = _deferredCosmeticLeases.Count - 1;
                    PooledResource<List<CosmeticGrant>> lease = _deferredCosmeticLeases[lastIndex];
                    _deferredCosmeticLeases.RemoveAt(lastIndex);
                    ClearAndDispose(lease);
                }
            }
        }

        private void Update()
        {
            float currentTime = Time.time;
            float deltaTime = Time.deltaTime;
            ProcessEffectExpirations(currentTime, deltaTime);
            _ = ProcessBehaviorTicks(deltaTime);
            _ = ProcessPeriodicEffects(currentTime, deltaTime);
        }

        private ref struct RefreshChanges
        {
            internal long version;
            internal PooledResource<List<string>> tags;
            internal bool startedCosmetics;
        }
    }
}
