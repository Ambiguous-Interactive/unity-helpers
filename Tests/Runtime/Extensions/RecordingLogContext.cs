// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Threading;

    /// <summary>Simulates contexts that invoke work on the posting thread or fail after accepting it.</summary>
    internal sealed class RecordingLogContext : SynchronizationContext
    {
        internal bool Defer { get; set; }
        internal bool RejectAfterAccepting { get; set; }
        internal Action Pending { get; private set; }
        internal Exception CallbackFailure { get; private set; }
        internal int Posts { get; private set; }

        public override void Post(SendOrPostCallback callback, object state)
        {
            ++Posts;
            if (Defer || RejectAfterAccepting)
            {
                Pending += () => callback(state);
                if (RejectAfterAccepting)
                {
                    throw new InvalidOperationException("Context closed while posting");
                }
                return;
            }
            try
            {
                callback(state);
            }
            catch (Exception error)
            {
                CallbackFailure = error;
            }
        }
    }
}
