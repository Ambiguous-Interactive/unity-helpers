// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Threading;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;

    internal sealed class RecordingLogSink : IWallstopLogSink
    {
        internal WallstopLogRecord Last { get; private set; }
        internal int Calls { get; private set; }
        internal int Formats { get; private set; }
        internal int Caller { get; private set; }
        internal bool Consume { get; set; } = true;
        internal Action Callback { get; set; }

        public bool TryHandle(in WallstopLogRecord record)
        {
            if (!record.Message.Format.StartsWith("Structured", StringComparison.Ordinal))
            {
                return false;
            }
            ++Calls;
            Last = record;
            Caller = Thread.CurrentThread.ManagedThreadId;
            Callback?.Invoke();
            return Consume;
        }

        // An interpolated argument with observable formatting.
        public override string ToString()
        {
            ++Formats;
            return "rendered";
        }

        internal void InstallDirectly(LogSinkScope registration)
        {
            registration.Dispose();
            Assert.That(
                WallstopStudiosLogger.Sink,
                Is.Null,
                "Replacing the process-wide listener requires an isolated test."
            );
            WallstopStudiosLogger.Sink = this;
        }
    }
}
