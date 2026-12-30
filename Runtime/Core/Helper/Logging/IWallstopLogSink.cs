// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper.Logging
{
    /// <summary>
    /// Receives warnings and errors before the package logger formats them or dispatches to Unity.
    /// </summary>
    /// <remarks>
    /// Assign <see cref="Extension.WallstopStudiosLogger.Sink"/> for a long-lived listener or
    /// call <see cref="Extension.WallstopStudiosLogger.PushSink"/> for temporary capture.
    /// Calls are synchronous and may overlap on different threads. Keep the callback short and
    /// avoid accessing Unity objects on a worker. A log issued inside the callback on the same
    /// thread bypasses the sink.
    /// </remarks>
    public interface IWallstopLogSink
    {
        /// <summary>Offers this sink one warning or error that passed the runtime filters.</summary>
        /// <param name="record">The original message, context, severity and optional exception.</param>
        /// <returns>
        /// Return <see langword="true"/> to handle the diagnostic without rendering or sending it
        /// to Unity. Return <see langword="false"/> to keep the normal Unity output. If the callback
        /// throws, the logger falls back to Unity so the original diagnostic is still reported.
        /// </returns>
        bool TryHandle(in WallstopLogRecord record);
    }
}
