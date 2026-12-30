// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper.Logging
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Extension;

    /// <summary>Owns one temporary registration from <see cref="WallstopStudiosLogger.PushSink"/>.</summary>
    /// <remarks>
    /// Copies share the same registration. Dispose any copy on any thread to end it.
    /// The scope itself holds no reference to the listener.
    /// </remarks>
    public readonly struct LogSinkScope : IDisposable, IEquatable<LogSinkScope>
    {
        private readonly long _registrationId;

        internal LogSinkScope(long registrationId)
        {
            _registrationId = registrationId;
        }

        /// <summary>Ends only this registration, once, even if another scope covers it.</summary>
        public void Dispose()
        {
            WallstopStudiosLogger.ReleaseSink(_registrationId);
        }

        /// <inheritdoc />
        public bool Equals(LogSinkScope other)
        {
            return _registrationId == other._registrationId;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is LogSinkScope other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return _registrationId.GetHashCode();
        }
    }
}
