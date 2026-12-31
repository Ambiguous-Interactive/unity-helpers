// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
#if !SINGLE_THREADED
    using System.Threading;
#endif

    public sealed partial class WallstopGenericPool<T>
    {
        /*
         * A low-memory notification visits even unused pools in each Buffers<T> family.
         * Only callbacks need a private copy of the removed items, in newest-first order.
         */
        private int PurgeNewest(PurgeReason reason, bool clearPending, int? budget = null)
        {
            int minimum = Math.Max(0, MinRetainCount);
            int purged;
            List<PooledEntry> notifications = null;
            PurgeBufferLease<PooledEntry> lease = default;
            try
            {
#if !SINGLE_THREADED
                lock (_lock)
#endif
                {
                    int size = _pool.Count;
                    purged = Math.Min(size - minimum, budget ?? int.MaxValue);
                    if (0 < purged)
                    {
                        int start = size - purged;
                        if (_onDispose != null || OnPurge != null)
                        {
                            lease = PurgeBuffer<PooledEntry>.Get(out notifications);
                            for (int i = size - 1; start <= i; --i)
                            {
                                notifications.Add(_pool[i]);
                            }
                        }
                        _pool.RemoveRange(start, purged);
                    }
                }

                if (clearPending)
                {
#if SINGLE_THREADED
                    _hasPendingPurges = false;
#else
                    Volatile.Write(ref _hasPendingPurges, 0);
#endif
                }
                if (purged <= 0)
                {
                    return 0;
                }

#if SINGLE_THREADED
                _purgeCount += purged;
                if (!budget.HasValue)
                {
                    ++_fullPurgeOperations;
                }
#else
                Interlocked.Add(ref _purgeCount, purged);
                if (!budget.HasValue)
                {
                    Interlocked.Increment(ref _fullPurgeOperations);
                }
#endif

                if (notifications != null)
                {
                    foreach (PooledEntry entry in notifications)
                    {
                        InvokeOnPurge(entry.Value, reason);
                        InvokeOnDispose(entry.Value);
                    }
                }
                return purged;
            }
            finally
            {
                if (notifications != null)
                {
                    lease.Dispose();
                }
            }
        }

        private struct PooledEntry
        {
            public T Value;
            public float ReturnTime;
        }
    }
}
