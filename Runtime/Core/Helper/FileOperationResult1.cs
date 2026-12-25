// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;

    /// <summary>Reports how one <see cref="FileOperationQueue"/> request ended and what it returned.</summary>
    /// <typeparam name="T">The type the operation returns.</typeparam>
    public sealed class FileOperationResult<T> : FileOperationResult
    {
        /// <summary>Gets what the operation returned, or the default value after a failure.</summary>
        public T Value { get; }

        internal FileOperationResult(T value, Exception error)
            : base(error)
        {
            Value = value;
        }
    }
}
