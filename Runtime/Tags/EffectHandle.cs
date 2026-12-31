// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using System.Text.Json.Serialization;
    using System.Threading;
    using Core.Extension;
    using Utils;

    /// <summary>
    /// Opaque identifier for a specific effect application instance.
    /// Use to remove or refresh one instance without affecting others.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lifecycle: Handles are only created for <see cref="ModifierDurationType.Duration"/> and
    /// <see cref="ModifierDurationType.Infinite"/> effects. <see cref="ModifierDurationType.Instant"/> effects
    /// apply permanently and do not produce a handle.
    /// </para>
    /// <para>
    /// Problem solved: Distinguishes concurrent applications of the same <see cref="AttributeEffect"/>.
    /// You can remove a single stack while leaving others intact, and systems can track/refresh durations
    /// per instance using the handle ID.
    /// </para>
    /// <para>
    /// Equality and ordering use only <see cref="id"/>. Copies refer to the same application.
    /// On the main thread, remove a copy to end the application for every holder.
    /// A default handle or one made with <see cref="CreateInstance(AttributeEffect)"/> has no handler.
    /// Handles from direct attribute operations such as <see cref="Attribute.Add"/> have no handler either.
    /// To undo such a change, call <see cref="Attribute.RemoveAttributeModification"/> on the attribute.
    /// </para>
    /// <code>
    /// if (target.TryApplyEffect(slow, 2f, out EffectHandle hold))
    /// {
    ///     using (hold)
    ///     {
    ///         // Leave the scope to release this hold early.
    ///     }
    /// }
    /// </code>
    /// </remarks>
    [Serializable]
    public readonly struct EffectHandle
        : IEquatable<EffectHandle>,
            IComparable<EffectHandle>,
            IComparable,
            IDisposable
    {
        internal static long Id;

        /// <summary>Whether this application is still registered on its original handler.</summary>
        [JsonIgnore]
        public bool IsActive
        {
            get
            {
                EffectHandler handler = Issuer?.Handler;
                return handler != null && handler.IsHandleActive(this);
            }
        }

        internal EffectLifetime Issuer
        {
            get
            {
                if (_issuer is WeakReference<EffectLifetime> pending)
                {
                    if (!pending.TryGetTarget(out EffectLifetime lifetime))
                    {
                        return null;
                    }

                    return lifetime;
                }

                return (EffectLifetime)_issuer;
            }
        }

        /// <summary>
        /// The AttributeEffect associated with this handle.
        /// </summary>
        public readonly AttributeEffect effect;

        /// <summary>
        /// The unique identifier for this effect instance.
        /// This ID is globally unique and monotonically increasing.
        /// </summary>
        public readonly long id;

        // Early handles share a weak link to the managed lifetime, never to a Unity object.
        [NonSerialized]
        private readonly object _issuer;

        private EffectHandle(long id, AttributeEffect effect, EffectLifetime issuer, bool awakened)
        {
            this.id = id;
            this.effect = effect;
            _issuer = awakened || issuer == null ? issuer : issuer.PendingLink;
        }

        /// <summary>
        /// Creates a new EffectHandle instance with a unique ID for the specified effect.
        /// </summary>
        /// <param name="effect">The AttributeEffect to create a handle for.</param>
        /// <returns>A new EffectHandle with a unique ID.</returns>
        public static EffectHandle CreateInstance(AttributeEffect effect)
        {
            return CreateInstance(effect, null);
        }

        /// <summary>
        /// Clears a list of owned handles and removes each application from its original target.
        /// </summary>
        /// <param name="handles">Handles to release. A null or empty list does nothing.</param>
        /// <remarks>
        /// Call on the main thread. The list is empty before the first removal callback, so handles
        /// added by callbacks survive this call. Repeated, expired and unowned handles are harmless.
        /// The batch also releases pending grants if Unity removed the handler before Awake.
        /// If a callback throws, removal continues before the first failure is rethrown.
        /// The handler tries to log later failures when the build and logging filters allow errors.
        /// </remarks>
        public static void RemoveAllAndClear(List<EffectHandle> handles)
        {
            if (handles is not { Count: > 0 })
            {
                return;
            }
            if (handles.Count == 1)
            {
                EffectHandle handle = handles[0];
                handles.Clear();
                RemoveSnapshot(MemoryMarshal.CreateReadOnlySpan(ref handle, 1));
                return;
            }

            using PooledArray<EffectHandle> pending = SystemArrayPool<EffectHandle>.Get(
                handles.Count
            );
            handles.CopyTo(pending.array);
            handles.Clear();
            RemoveSnapshot(pending.array.AsSpan(0, pending.length));
        }

        /// <summary>
        /// Clears a dictionary of owned handles and removes each application from its original target.
        /// </summary>
        /// <typeparam name="TKey">The key used to track each application. Keys do not select targets.</typeparam>
        /// <param name="handles">Handles to release. A null or empty dictionary does nothing.</param>
        /// <remarks>
        /// Call on the main thread. The dictionary is empty before the first removal callback, so
        /// callbacks can reuse the same keys. Repeated, expired and unowned handles are harmless.
        /// The batch also releases pending grants if Unity removed the handler before Awake.
        /// If a callback throws, removal continues before the first failure is rethrown.
        /// The handler tries to log later failures when the build and logging filters allow errors.
        /// </remarks>
        public static void RemoveAllAndClear<TKey>(Dictionary<TKey, EffectHandle> handles)
        {
            if (handles is not { Count: > 0 })
            {
                return;
            }

            using PooledArray<EffectHandle> pending = SystemArrayPool<EffectHandle>.Get(
                handles.Count
            );
            handles.Values.CopyTo(pending.array, 0);
            handles.Clear();
            RemoveSnapshot(pending.array.AsSpan(0, pending.length));
        }

        internal static EffectHandle CreateInstance(
            AttributeEffect effect,
            EffectLifetime issuer,
            bool awakened = true
        )
        {
            long id = Interlocked.Increment(ref Id);
            return new EffectHandle(id, effect, issuer, awakened);
        }

        internal static EffectHandle CreateInstanceInternal()
        {
            return CreateInstance(null, null);
        }

        private static void RemoveSnapshot(ReadOnlySpan<EffectHandle> pending)
        {
            TeardownFailures failures = new(deferReports: true);
            foreach (EffectHandle handle in pending)
            {
                EffectHandler handler = handle.Issuer?.Handler;
                // A handler destroyed before Awake can still own grants on its surviving target.
                if (!ReferenceEquals(handler, null))
                {
                    handler.RemoveAndRecordFailure(handle, ref failures);
                }
            }
            failures.Finish()?.Throw();
        }

        /// <summary>Removes this application from its handler once, even if another copy also calls Remove.</summary>
        /// <remarks>
        /// Call on the main thread. Expired or unowned handles and destroyed targets are safe to ignore.
        /// A failing removal callback propagates after teardown, as in <see cref="EffectHandler.RemoveEffect"/>.
        /// </remarks>
        public void Remove()
        {
            EffectHandler handler = Issuer?.Handler;
            if (handler != null)
            {
                handler.RemoveEffect(this);
            }
        }

        /// <summary>Calls <see cref="Remove"/> at the end of a scope.</summary>
        public void Dispose()
        {
            Remove();
        }

        /// <summary>
        /// Compares this handle to another handle based on their IDs.
        /// </summary>
        /// <param name="other">The handle to compare with.</param>
        /// <returns>
        /// A value less than 0 if this handle's ID is less than <paramref name="other"/>;
        /// 0 if they are equal;
        /// a value greater than 0 if this handle's ID is greater than <paramref name="other"/>.
        /// </returns>
        public int CompareTo(EffectHandle other)
        {
            return id.CompareTo(other.id);
        }

        /// <summary>
        /// Compares this handle to an object.
        /// </summary>
        /// <param name="obj">The object to compare with.</param>
        /// <returns>
        /// The comparison result if <paramref name="obj"/> is an EffectHandle; otherwise, -1.
        /// </returns>
        public int CompareTo(object obj)
        {
            if (obj is EffectHandle other)
            {
                return CompareTo(other);
            }

            return obj == null ? 1 : -1;
        }

        /// <summary>
        /// Determines whether this handle equals the specified object.
        /// </summary>
        /// <param name="obj">The object to compare with.</param>
        /// <returns><c>true</c> if the object is an EffectHandle with the same ID; otherwise, <c>false</c>.</returns>
        public override bool Equals(object obj)
        {
            return obj is EffectHandle other && Equals(other);
        }

        /// <summary>
        /// Determines whether this handle equals another handle by comparing their IDs.
        /// </summary>
        /// <param name="other">The handle to compare with.</param>
        /// <returns><c>true</c> if the IDs are equal; otherwise, <c>false</c>.</returns>
        public bool Equals(EffectHandle other)
        {
            return id == other.id;
        }

        /// <summary>
        /// Returns the hash code for this handle based on its ID.
        /// </summary>
        /// <returns>The hash code of the ID.</returns>
        public override int GetHashCode()
        {
            return id.GetHashCode();
        }

        /// <summary>
        /// Converts this handle to a JSON string representation.
        /// </summary>
        /// <returns>A JSON string representing this handle.</returns>
        public override string ToString()
        {
            return this.ToJson();
        }
    }
}
