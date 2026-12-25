// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;

    /// <summary>Reports how one <see cref="FileOperationQueue"/> request ended.</summary>
    public class FileOperationResult
    {
        internal static readonly FileOperationResult Success = new(null);

        /// <summary>Gets whether the operation ran and returned without throwing.</summary>
        public bool Succeeded => Error == null;

        /// <summary>Gets why the request was refused or what its operation threw, or null on success.</summary>
        public Exception Error { get; }

        internal FileOperationResult(Exception error)
        {
            Error = error;
        }
    }
}
