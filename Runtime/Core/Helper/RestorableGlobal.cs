// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using UnityEngine;

    /// <summary>
    /// A single piece of global state that can be borrowed for the life of a <c>using</c> block and
    /// handed back to this owner exactly once, however many copies of the scope exist.
    /// </summary>
    /// <typeparam name="T">The type of the value the global holds.</typeparam>
    /// <remarks>
    /// <para>
    /// <b>Why this exists.</b> The obvious scope captures the previous value in one of its own
    /// fields and restores from that field:
    /// <code><![CDATA[
    /// public readonly struct ActiveTextureScope : IDisposable
    /// {
    ///     private readonly RenderTexture _previous;
    ///     public void Dispose() => RenderTexture.active = _previous;
    /// }
    /// ]]></code>
    /// Making it <c>readonly</c> fixes the half of the problem that a mutable "have I been disposed"
    /// flag gets wrong -- but it does not fix this half. Every copy agrees about <i>what</i> to put
    /// back and none of them agree about <i>whether it already has</i>, so a second
    /// <see cref="IDisposable.Dispose"/> re-imposes a value the world has moved past, which reads
    /// as "something else changed it back".
    /// </para>
    /// <para>
    /// <b>Giving a claim back is a call to whoever issued it, not an assignment.</b> A
    /// <see cref="Scope"/> holds only an identifier, and the state every copy has to agree on lives
    /// here, in the owner. Identifiers are never reused, so a stale copy's release is a no-op rather
    /// than a re-imposition.
    /// </para>
    /// <para>
    /// <b>Nesting and out-of-order disposal.</b> Nesting is the ordinary case -- a batch that sets a
    /// flag, containing a step that sets it again -- so the rule is stated for any depth and any
    /// order:
    /// <list type="bullet">
    /// <item><description>
    /// The global always holds the value the newest live borrow asked for. Releasing an OLDER borrow
    /// therefore writes nothing: the newer borrow is still live and is still entitled to the value
    /// it asked for.
    /// </description></item>
    /// <item><description>
    /// The released borrow's restore value is inherited by the borrow directly above it, so nothing
    /// is lost. When the last borrow is released the global returns to the value it held before the
    /// outermost borrow was taken, whatever order the releases happened in.
    /// </description></item>
    /// <item><description>
    /// The inheritance is conditional: the borrow above only takes over the restore value when what
    /// it captured is still the value the released borrow applied. Where something else has written
    /// to the global in between, that write is what the newer borrow captured and it is what gets
    /// restored.
    /// </description></item>
    /// </list>
    /// The alternative -- having an out-of-order release unwind every newer borrow with it -- was
    /// rejected because it takes a value away from a scope that is still running, which is the same
    /// class of surprise this type exists to remove.
    /// </para>
    /// <para>
    /// <b>The values must keep their contents.</b> The owner stores what the getter returned and the
    /// value you borrowed with, and uses both later. A read-only wrapper over live storage is not a
    /// copy: when the setter clears that storage, the value to restore is lost. For a collection,
    /// return a copy from the getter and pass a comparer that compares contents. Without that
    /// comparer, two equal copies look like a write by someone else when an older borrow is released
    /// first, and the global ends at the older borrow's value.
    /// </para>
    /// <para>
    /// <b>Nothing here throws.</b> Disposing a <c>default</c> scope, disposing twice, disposing
    /// after <see cref="ReleaseAll"/>, and a getter, setter or comparer that throws are all handled:
    /// the failure is logged and the bookkeeping stays consistent. <see cref="Scope.Dispose"/> in
    /// particular runs from a <c>finally</c>, so a throw there would replace whatever exception the
    /// caller was already unwinding with.
    /// </para>
    /// <para>
    /// <b>The delegates and the comparer can use this owner.</b> Every borrow they see is complete, so
    /// <see cref="Depth"/> and <see cref="Scope.IsHeld"/> agree. The setter must finish its own write
    /// before it borrows, releases or notifies code that might, because a later assignment would
    /// overwrite the newer value. The getter must read the global after any such call. A borrow released
    /// below a newer one is still held when the comparer starts, and the comparer can end it early.
    /// </para>
    /// <para>
    /// <b>A setter that fails during a release can leave the global at another value.</b> The owner can
    /// then call the getter and the comparer again, so that an older borrow can still restore the
    /// original value. A write that other code made before the failed release can be lost.
    /// </para>
    /// <para>
    /// <b>A comparer that throws is not trusted for the rest of that release.</b> The same reference,
    /// or <see cref="EqualityComparer{T}.Default"/>, decides instead. If that fails too, the newer
    /// borrow keeps the value it captured, because other code may have written it.
    /// </para>
    /// <para>
    /// <b>Cost.</b> A borrow allocates nothing once the slot table has grown to the deepest nesting
    /// ever reached: <see cref="Scope"/> is a <c>readonly struct</c> and <c>using</c> over it calls
    /// <see cref="Scope.Dispose"/> directly rather than through a boxed interface. Construction
    /// allocates the owner and its table. The delegates are supplied once, at construction, rather
    /// than per borrow. A getter that copies a collection allocates that copy on every borrow.
    /// </para>
    /// <para>
    /// <b>Threading.</b> Every public member is guarded by a per-instance monitor, so concurrent
    /// borrows and releases cannot corrupt the table. That guarantee is about this type's own
    /// bookkeeping, not about the global: a process-wide cell has one value, so two threads
    /// borrowing at once still last-writer-wins on the thing itself, and most globals worth
    /// borrowing (Unity's among them) are main-thread only regardless. The getter, setter and
    /// comparer are invoked while the monitor is held, which makes a borrow atomic against another
    /// thread's; a monitor is reentrant, so a delegate that borrows again on the same thread is safe.
    /// Under <c>SINGLE_THREADED</c> the monitor is compiled out entirely.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code><![CDATA[
    /// private static readonly RestorableGlobal<RenderTexture> ActiveTexture =
    ///     new RestorableGlobal<RenderTexture>(
    ///         () => RenderTexture.active,
    ///         value => RenderTexture.active = value
    ///     );
    ///
    /// public static void BlitInto(RenderTexture target)
    /// {
    ///     using (ActiveTexture.Borrow(target))
    ///     {
    ///         GL.Clear(true, true, Color.clear);
    ///     }
    /// }
    /// ]]></code>
    /// </example>
    public sealed class RestorableGlobal<T>
    {
        private const int InitialCapacity = 4;
        private const int MaxReplacedNeighbors = 8;
        private const int MaxExtraPasses = 8;
        private const int NoSlot = -1;

        private readonly Func<T> _read;
        private readonly Action<T> _write;
        private readonly IEqualityComparer<T> _comparer;

#if !SINGLE_THREADED
        private readonly object _gate = new object();
#endif

        /// <summary>
        /// How many borrows are currently live.
        /// </summary>
        public int Depth
        {
            get
            {
#if SINGLE_THREADED
                return DepthCore();
#else
                lock (_gate)
                {
                    return DepthCore();
                }
#endif
            }
        }

        private Entry[] _entries;
        private long _nextIdentifier;
        private int _slotsCreated;
        private int _freeHead = NoSlot;
        private int _newest = NoSlot;
        private bool _skipRestoreRecovery;

        /// <summary>
        /// Creates an owner over the global that <paramref name="read"/> and
        /// <paramref name="write"/> address.
        /// </summary>
        /// <param name="read">
        /// Reads the global's current value. The result must keep its contents until it is restored, so
        /// return a copy when the global exposes a view of its own storage.
        /// </param>
        /// <param name="write">
        /// Writes the global's value. It must finish that write before it uses this owner again.
        /// </param>
        public RestorableGlobal(Func<T> read, Action<T> write)
            : this(read, write, null) { }

        /// <summary>
        /// Creates an owner that decides with <paramref name="comparer"/> whether a released
        /// borrow's restore value is still the one an outer borrow should inherit.
        /// </summary>
        /// <param name="read">
        /// Reads the global's current value. The result must keep its contents until it is restored, so
        /// return a copy when the global exposes a view of its own storage.
        /// </param>
        /// <param name="write">
        /// Writes the global's value. It must finish that write before it uses this owner again.
        /// </param>
        /// <param name="comparer">
        /// Compares two values of the global. Null selects <see cref="EqualityComparer{T}.Default"/>.
        /// Compare contents when <paramref name="read"/> returns a new copy each time.
        /// </param>
        public RestorableGlobal(Func<T> read, Action<T> write, IEqualityComparer<T> comparer)
        {
            _read = read;
            _write = write;
            _comparer = comparer ?? EqualityComparer<T>.Default;
            _entries = new Entry[InitialCapacity];
            for (int index = 0; index < InitialCapacity; ++index)
            {
                ref Entry entry = ref _entries[index];
                entry.freeNext = NoSlot;
                entry.older = NoSlot;
                entry.newer = NoSlot;
            }

            if (read == null || write == null)
            {
                Debug.LogWarning(
                    $"[{nameof(RestorableGlobal<T>)}] Constructed without a "
                        + $"{(read == null ? nameof(read) : nameof(write))} delegate, so every borrow "
                        + "will be a no-op that changes nothing."
                );
            }
        }

        private static bool IsSameByDefault(T left, T right)
        {
            if (!typeof(T).IsValueType && ReferenceEquals(left, right))
            {
                return true;
            }

            try
            {
                return EqualityComparer<T>.Default.Equals(left, right);
            }
            catch (Exception)
            {
                // Unknown counts as different, which keeps a value that other code may have written.
                return false;
            }
        }

        private static void LogFailure(string what, Exception failure)
        {
            string details;
            try
            {
                details = failure.ToString();
            }
            catch (Exception)
            {
                details = failure.GetType().FullName;
            }

            LogProblem($"{what}: {details}");
        }

        private static void LogProblem(string problem)
        {
            try
            {
                Debug.LogWarning($"[{nameof(RestorableGlobal<T>)}] {problem}");
            }
            catch (Exception)
            {
                // A log handler that throws must not replace the exception a caller is unwinding with.
            }
        }

        /// <summary>
        /// Applies <paramref name="value"/> to the global until the returned scope is disposed.
        /// </summary>
        /// <param name="value">The value the global holds for the life of the scope.</param>
        /// <returns>A scope that gives the borrow back exactly once.</returns>
        public Scope Borrow(T value)
        {
            Scope scope;
#if SINGLE_THREADED
            BorrowCore(value, out scope);
            return scope;
#else
            lock (_gate)
            {
                BorrowCore(value, out scope);
            }

            return scope;
#endif
        }

        /// <summary>
        /// Applies <paramref name="value"/> to the global, reporting whether the global could
        /// actually be read and written.
        /// </summary>
        /// <param name="value">The value the global holds for the life of the scope.</param>
        /// <param name="scope">
        /// The scope to dispose. Always safe to dispose, including when this returns false.
        /// </param>
        /// <returns>
        /// True when the global was read and written without a delegate failing. A setter that calls
        /// <see cref="ReleaseAll"/> can still leave the returned scope released, so check
        /// <see cref="Scope.IsHeld"/> when yours does.
        /// </returns>
        public bool TryBorrow(T value, out Scope scope)
        {
#if SINGLE_THREADED
            return BorrowCore(value, out scope);
#else
            lock (_gate)
            {
                return BorrowCore(value, out scope);
            }
#endif
        }

        /// <summary>
        /// Releases every live borrow, leaving the global at the value it held before the oldest of
        /// them was taken.
        /// </summary>
        /// <remarks>
        /// Every scope already handed out becomes stale, and disposing one afterwards is a no-op
        /// rather than a re-imposition, because identifiers are never reused. A borrow that the setter
        /// takes while this runs is released too. If the setter, or a listener it calls, borrows every
        /// time the original value returns, this never returns, so stop that listener first.
        /// </remarks>
        public void ReleaseAll()
        {
#if SINGLE_THREADED
            ReleaseAllCore();
#else
            lock (_gate)
            {
                ReleaseAllCore();
            }
#endif
        }

        private int DepthCore()
        {
            int depth = 0;
            for (int slot = _newest; 0 <= slot; slot = _entries[slot].older)
            {
                ++depth;
            }

            return depth;
        }

        private bool BorrowCore(T value, out Scope scope)
        {
            if (_read == null || _write == null)
            {
                scope = default;
                return false;
            }

            T restore;
            try
            {
                restore = _read();
            }
            catch (Exception readFailure)
            {
                LogFailure(
                    "The getter threw, so nothing was borrowed and the global was left alone",
                    readFailure
                );
                scope = default;
                return false;
            }

            int slot = TakeSlot();
            long identifier = ++_nextIdentifier;
            // Take the reference after TakeSlot, which can replace the backing array.
            ref Entry entry = ref _entries[slot];
            entry.applied = value;
            entry.restore = restore;
            entry.identifier = identifier;
            entry.live = true;
            entry.older = _newest;
            entry.newer = NoSlot;
            if (0 <= _newest)
            {
                _entries[_newest].newer = slot;
            }

            _newest = slot;

            // Link before writing: a borrow taken inside the setter has to land above this one.
            bool applied = TryWrite(value, out Exception writeFailure);
            if (!applied)
            {
                RecoverFromFailedBorrow(slot, identifier, writeFailure);
            }

            scope = new Scope(this, slot, identifier);
            return applied;
        }

        private void ReleaseAllCore()
        {
            /*
                Recovery from a setter that throws runs the caller's code, which can take another borrow each
                time. Stop recovering when the passes outnumber the borrows held at the start, so this ends.
            */
            bool previous = _skipRestoreRecovery;
            int recoveringPasses = DepthCore() + MaxExtraPasses;
            try
            {
                while (0 <= _newest)
                {
                    if (0 < recoveringPasses)
                    {
                        --recoveringPasses;
                    }
                    else
                    {
                        _skipRestoreRecovery = true;
                    }

                    ReleaseCore(_newest, _entries[_newest].identifier);
                }
            }
            finally
            {
                _skipRestoreRecovery = previous;
            }
        }

        private bool Holds(int slot, long identifier)
        {
#if SINGLE_THREADED
            return HoldsCore(slot, identifier);
#else
            lock (_gate)
            {
                return HoldsCore(slot, identifier);
            }
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool HoldsCore(int slot, long identifier)
        {
            return 0 <= slot
                && slot < _slotsCreated
                && _entries[slot].live
                && _entries[slot].identifier == identifier;
        }

        private void Release(int slot, long identifier)
        {
#if SINGLE_THREADED
            ReleaseCore(slot, identifier);
#else
            lock (_gate)
            {
                ReleaseCore(slot, identifier);
            }
#endif
        }

        private void ReleaseCore(int slot, long identifier)
        {
            if (!HoldsCore(slot, identifier))
            {
                return;
            }

            if (_newest != slot && !TryPassRestoreToNewer(slot, identifier))
            {
                return;
            }

            bool wasNewest = _newest == slot;
            T applied = _entries[slot].applied;
            T restore = Retire(slot);
            if (!wasNewest)
            {
                return;
            }

            int older = _newest;
            long olderIdentifier = older < 0 ? 0 : _entries[older].identifier;
            if (!TryWrite(restore, out Exception writeFailure))
            {
                RecoverFromFailedRestore(older, olderIdentifier, applied, restore, writeFailure);
            }
        }

        private void RecoverFromFailedBorrow(int slot, long identifier, Exception writeFailure)
        {
            // Every refused borrow needs this, also one that a comparison took. Only the getter runs here.
            bool previous = _skipRestoreRecovery;
            _skipRestoreRecovery = true;
            try
            {
                if (TryReadForNewest(slot, identifier, out T current))
                {
                    _entries[slot].applied = current;
                }
            }
            finally
            {
                _skipRestoreRecovery = previous;
            }

            LogFailure("The setter threw while taking a borrow", writeFailure);
        }

        /// <summary>
        /// Keeps the restore value of the older borrow in <paramref name="slot"/> reachable when the global
        /// still holds the value of the borrow that was just released.
        /// </summary>
        private void RecoverFromFailedRestore(
            int slot,
            long identifier,
            T released,
            T restore,
            Exception writeFailure
        )
        {
            /*
                The getter and the comparer run here, and both can use this owner. A release that they start
                does not come back here, so a setter that keeps throwing cannot nest these recoveries.
            */
            if (!_skipRestoreRecovery)
            {
                _skipRestoreRecovery = true;
                try
                {
                    if (
                        TryReadForNewest(slot, identifier, out T current)
                        && IsStillReleasedValue(current, released, restore)
                        && HoldsCore(slot, identifier)
                    )
                    {
                        _entries[slot].applied = current;
                    }
                }
                finally
                {
                    _skipRestoreRecovery = false;
                }
            }

            LogFailure("The setter threw while giving a borrow back", writeFailure);
        }

        /// <summary>
        /// Tells the value of the borrow that was just released from a value that was restored before the
        /// setter threw, and from a value that other code wrote.
        /// </summary>
        private bool IsStillReleasedValue(T current, T released, T restore)
        {
            if (IsSameByDefault(current, restore))
            {
                return false;
            }

            if (IsSameByDefault(current, released))
            {
                return true;
            }

            // Default equality calls copies with equal contents different, so ask the caller's comparer too.
            bool comparerFailed = false;
            return !ReferenceEquals(_comparer, EqualityComparer<T>.Default)
                && IsSameValue(current, released, ref comparerFailed)
                && !IsSameValue(current, restore, ref comparerFailed);
        }

        /// <summary>
        /// Lets the borrow above inherit the restore value. The borrow stays linked while the comparer
        /// runs, so a comparer that uses this owner always sees a complete table.
        /// </summary>
        /// <returns>False when another call has released, or is releasing, this borrow.</returns>
        private bool TryPassRestoreToNewer(int slot, long identifier)
        {
            if (_entries[slot].releasing)
            {
                return false;
            }

            _entries[slot].releasing = true;
            bool comparerFailed = false;
            int replacedNeighbors = 0;
            while (HoldsCore(slot, identifier))
            {
                int newer = _entries[slot].newer;
                if (newer < 0)
                {
                    return true;
                }

                // Read both again each time: a setter that threw in the comparer can change them.
                long newerIdentifier = _entries[newer].identifier;
                T applied = _entries[slot].applied;
                T captured = _entries[newer].restore;
                bool inherits =
                    replacedNeighbors <= MaxReplacedNeighbors
                    && IsSameValue(captured, applied, ref comparerFailed);

                // User code just ran. Only identifiers prove that the slots still mean the same borrows.
                if (
                    HoldsCore(slot, identifier)
                    && _entries[slot].newer == newer
                    && _entries[newer].identifier == newerIdentifier
                )
                {
                    if (inherits)
                    {
                        _entries[newer].restore = _entries[slot].restore;
                    }

                    return true;
                }

                ++replacedNeighbors;
                if (replacedNeighbors == MaxReplacedNeighbors && !comparerFailed)
                {
                    comparerFailed = true;
                    LogProblem(
                        "The comparer released the newer borrow every time it ran, so default "
                            + "equality decides instead"
                    );
                }
            }

            return false;
        }

        private bool IsSameValue(T captured, T applied, ref bool comparerFailed)
        {
            if (!comparerFailed)
            {
                try
                {
                    return _comparer.Equals(captured, applied);
                }
                catch (Exception comparisonFailure)
                {
                    comparerFailed = true;
                    LogFailure(
                        "The comparer threw while giving a borrow back, so default equality "
                            + "decides instead",
                        comparisonFailure
                    );
                }
            }

            return IsSameByDefault(captured, applied);
        }

        private T Retire(int slot)
        {
            ref Entry released = ref _entries[slot];
            int older = released.older;
            int newer = released.newer;
            if (0 <= older)
            {
                _entries[older].newer = newer;
            }

            if (0 <= newer)
            {
                _entries[newer].older = older;
            }
            else
            {
                _newest = older;
            }

            T restore = released.restore;
            released = default;
            released.older = NoSlot;
            released.newer = NoSlot;
            released.freeNext = _freeHead;
            _freeHead = slot;
            return restore;
        }

        private bool TryWrite(T value, out Exception failure)
        {
            try
            {
                _write(value);
                failure = null;
                return true;
            }
            catch (Exception writeFailure)
            {
                failure = writeFailure;
                return false;
            }
        }

        /// <summary>
        /// Reads what the global holds after the setter threw. A later borrow captures that value, so
        /// the newest borrow has to record it, or the restore value below it is lost. Callers do this
        /// before they log, because a log handler can borrow.
        /// </summary>
        /// <returns>False when the borrow was not the newest or has ended, or the getter threw.</returns>
        private bool TryReadForNewest(int slot, long identifier, out T current)
        {
            if (_newest != slot || !HoldsCore(slot, identifier))
            {
                current = default;
                return false;
            }

            T read = default;
            bool finished = false;
            try
            {
                read = _read();
                finished = true;
            }
            catch (Exception)
            {
                // The caller logs the setter's failure. The requested value stays the best guess.
            }

            if (!HoldsCore(slot, identifier))
            {
                current = default;
                return false;
            }

            // A borrow that the getter took and kept has captured what the global held before it.
            int newer = _entries[slot].newer;
            bool captured = 0 <= newer;
            current = captured ? _entries[newer].restore : read;
            return captured || finished;
        }

        private int TakeSlot()
        {
            if (0 <= _freeHead)
            {
                int recycled = _freeHead;
                _freeHead = _entries[recycled].freeNext;
                return recycled;
            }

            int created = _slotsCreated;
            ++_slotsCreated;
            int previousCapacity = _entries.Length;
            if (previousCapacity <= created)
            {
                int capacity = previousCapacity * 2;
                Array.Resize(ref _entries, capacity);
                for (int index = previousCapacity; index < capacity; ++index)
                {
                    ref Entry entry = ref _entries[index];
                    entry.freeNext = NoSlot;
                    entry.older = NoSlot;
                    entry.newer = NoSlot;
                }
            }

            return created;
        }

        /// <summary>
        /// One live borrow, held by the owner rather than by the scope so every copy of the scope
        /// reads the same answer.
        /// </summary>
        private struct Entry
        {
            public T applied;
            public T restore;
            public long identifier;
            public int older;
            public int newer;
            public int freeNext;
            public bool live;
            public bool releasing;
        }

        /// <summary>
        /// A live borrow of the global, given back to its owner when disposed.
        /// </summary>
        /// <remarks>
        /// Copy it, pass it by value, capture it: every copy names the same borrow, exactly one
        /// release happens, and a copy disposed after that release does nothing at all.
        /// </remarks>
        public readonly struct Scope : IDisposable, global::System.IEquatable<Scope>
        {
            /// <summary>
            /// True while this borrow is still live, on every copy of the scope at once.
            /// </summary>
            public bool IsHeld => _owner != null && _owner.Holds(_slot, _identifier);

            private readonly RestorableGlobal<T> _owner;
            private readonly int _slot;
            private readonly long _identifier;

            internal Scope(RestorableGlobal<T> owner, int slot, long identifier)
            {
                _owner = owner;
                _slot = slot;
                _identifier = identifier;
            }

            /// <summary>
            /// Gives the borrow back. Safe to call any number of times, on any number of copies.
            /// </summary>
            public void Dispose()
            {
                if (_owner == null)
                {
                    return;
                }

                _owner.Release(_slot, _identifier);
            }

            /// <summary>Compares the stored fields with another value.</summary>
            public bool Equals(Scope other)
            {
                return EqualityComparer<RestorableGlobal<T>>.Default.Equals(_owner, other._owner)
                    && _slot.Equals(other._slot)
                    && _identifier.Equals(other._identifier);
            }

            /// <inheritdoc />
            public override bool Equals(object obj)
            {
                return obj is Scope other && Equals(other);
            }

            /// <inheritdoc />
            public override int GetHashCode()
            {
                return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                    _owner,
                    _slot,
                    _identifier
                );
            }
        }
    }
}
