// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper.Logging
{
    using System;
    using UnityEngine;
    using Object = UnityEngine.Object;

    /// <summary>A warning or error before formatting and Unity dispatch.</summary>
    /// <remarks>
    /// The record borrows the original references. Read the fields you need during the callback.
    /// Holding a copy can keep the context, exception and message arguments alive. Equality compares
    /// severity and managed reference identity, including for a destroyed Unity object.
    /// </remarks>
    public readonly struct WallstopLogRecord : IEquatable<WallstopLogRecord>
    {
        /// <summary>Compares severity and managed reference identity.</summary>
        public static bool operator ==(WallstopLogRecord left, WallstopLogRecord right)
        {
            return left.Equals(right);
        }

        /// <summary>Checks whether severity or any managed reference differs.</summary>
        public static bool operator !=(WallstopLogRecord left, WallstopLogRecord right)
        {
            return !left.Equals(right);
        }

        /// <summary>Gets the Unity log level, either warning or error.</summary>
        public LogType Level { get; }

        /// <summary>Gets the optional Unity context. Only access its Unity properties on the main thread.</summary>
        public Object Context { get; }

        /// <summary>Gets the interpolated message, including its format and unformatted arguments.</summary>
        public FormattableString Message { get; }

        /// <summary>Gets the exception supplied by the caller, if any.</summary>
        public Exception Exception { get; }

        internal WallstopLogRecord(
            LogType level,
            Object context,
            FormattableString message,
            Exception exception
        )
        {
            Level = level;
            Context = context;
            Message = message;
            Exception = exception;
        }

        /// <inheritdoc />
        public bool Equals(WallstopLogRecord other)
        {
            return Level == other.Level
                && ReferenceEquals(Context, other.Context)
                && ReferenceEquals(Message, other.Message)
                && ReferenceEquals(Exception, other.Exception);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is WallstopLogRecord other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            ReferenceIdentityComparer<object> comparer = ReferenceIdentityComparer<object>.Instance;
            return Objects.HashCode(
                (int)Level,
                comparer.GetHashCode(Context),
                comparer.GetHashCode(Message),
                comparer.GetHashCode(Exception)
            );
        }
    }
}
