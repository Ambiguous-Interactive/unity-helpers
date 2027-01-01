// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Threading;
    using HostThreadPool = System.Threading.ThreadPool;

    internal static class ThreadPool
    {
        // Return false or throw to model the two ways the pool can refuse work.
        internal static Func<bool> AcceptsWork { get; set; }

        internal static bool QueueUserWorkItem(WaitCallback callback)
        {
            return HostThreadPool.QueueUserWorkItem(callback);
        }

        internal static bool UnsafeQueueUserWorkItem(WaitCallback callback, object state)
        {
            return (AcceptsWork == null || AcceptsWork())
                && HostThreadPool.UnsafeQueueUserWorkItem(callback, state);
        }
    }
}
