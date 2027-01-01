// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using UnityEngine.LowLevel;

    /// <summary>Describes a callback to install next to a Unity player loop system.</summary>
    public readonly struct LoopEntry : IEquatable<LoopEntry>
    {
        /// <summary>Compares two callback requests.</summary>
        public static bool operator ==(LoopEntry left, LoopEntry right)
        {
            return left.Equals(right);
        }

        /// <summary>Checks whether two callback requests differ.</summary>
        public static bool operator !=(LoopEntry left, LoopEntry right)
        {
            return !left.Equals(right);
        }

        internal readonly Type anchor;
        internal readonly Type marker;
        internal readonly PlayerLoopSystem.UpdateFunction callback;
        internal readonly bool after;

        private LoopEntry(
            Type anchor,
            Type marker,
            PlayerLoopSystem.UpdateFunction callback,
            bool after
        )
        {
            this.anchor = anchor;
            this.marker = marker;
            this.callback = callback;
            this.after = after;
        }

        /// <summary>Requests a callback before the system identified by <typeparamref name="TAnchor"/>.</summary>
        /// <typeparam name="TAnchor">The existing system's type.</typeparam>
        /// <typeparam name="TMarker">A unique type for the new entry.</typeparam>
        /// <param name="callback">The function to run each time the loop reaches the entry.</param>
        /// <returns>A request for <see cref="PlayerLoopRegistration.TryInstall"/>.</returns>
        public static LoopEntry Before<TAnchor, TMarker>(PlayerLoopSystem.UpdateFunction callback)
        {
            return new LoopEntry(typeof(TAnchor), typeof(TMarker), callback, after: false);
        }

        /// <summary>Requests a callback after the system identified by <typeparamref name="TAnchor"/>.</summary>
        /// <typeparam name="TAnchor">The existing system's type.</typeparam>
        /// <typeparam name="TMarker">A unique type for the new entry.</typeparam>
        /// <param name="callback">The function to run each time the loop reaches the entry.</param>
        /// <returns>A request for <see cref="PlayerLoopRegistration.TryInstall"/>.</returns>
        public static LoopEntry After<TAnchor, TMarker>(PlayerLoopSystem.UpdateFunction callback)
        {
            return new LoopEntry(typeof(TAnchor), typeof(TMarker), callback, after: true);
        }

        /// <summary>Compares the anchor, marker, position and callback.</summary>
        public bool Equals(LoopEntry other)
        {
            return anchor == other.anchor
                && marker == other.marker
                && after == other.after
                && callback == other.callback;
        }

        /// <summary>Checks whether a boxed request equals this one.</summary>
        public override bool Equals(object obj)
        {
            return obj is LoopEntry other && Equals(other);
        }

        /// <summary>Hashes the requested placement and callback.</summary>
        public override int GetHashCode()
        {
            return Objects.HashCode(anchor, marker, after, callback);
        }
    }
}
