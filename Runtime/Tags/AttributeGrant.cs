// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>Owns one component's contribution to an effect, including its removal notifications.</summary>
    internal sealed class AttributeGrant
    {
        internal long Version { get; private set; }
        internal int Count { get; private set; }
        internal bool IsApplying { get; set; }
        internal int Capacity => _entries.Length;

        // Only set while detached, so a live stat cannot root a component through its grant.
        internal AttributesComponent PendingRecipient { get; set; }

        private Entry[] _entries = Array.Empty<Entry>();

        internal void Capture(List<AttributeModification> modifications, long version)
        {
            int count = modifications.Count;
            if (_entries.Length < count)
            {
                _entries = new Entry[count];
            }

            Version = version;
            Count = count;
            for (int i = 0; i < count; ++i)
            {
                _entries[i].modification = modifications[i];
            }
        }

        internal string GetFieldName(int index)
        {
            return _entries[index].modification.attribute;
        }

        internal bool HasTarget(int index)
        {
            return _entries[index].target != null;
        }

        internal void Apply(int index, Attribute target, EffectHandle handle)
        {
            // Keep this reference local. A notification can return and reuse the same array.
            ref Entry entry = ref _entries[index];
            entry.target = target;
            target.ApplyTemporaryModification(entry.modification, handle, this);
        }

        internal void Release(EffectHandle handle, bool recordChanges)
        {
            for (int i = 0; i < Count; ++i)
            {
                ref Entry entry = ref _entries[i];
                Attribute target = entry.target;
                if (target == null)
                {
                    continue;
                }

                if (recordChanges)
                {
                    entry.previous = target;
                }
                _ = target.RemoveTemporaryModifications(handle, this);
                if (recordChanges)
                {
                    entry.current = target;
                }
            }
        }

        internal bool TryGetChange(
            int index,
            out string field,
            out float previous,
            out float current
        )
        {
            ref readonly Entry entry = ref _entries[index];
            field = entry.modification.attribute;
            previous = entry.previous;
            current = entry.current;
            return entry.target != null;
        }

        internal void Clear()
        {
            Array.Clear(_entries, 0, Count);
            Count = 0;
            IsApplying = false;
            Version = 0;
            PendingRecipient = null;
        }

        private struct Entry : IEquatable<Entry>
        {
            internal AttributeModification modification;
            internal Attribute target;
            internal float previous;
            internal float current;

            public bool Equals(Entry other)
            {
                return modification.Equals(other.modification)
                    && ReferenceEquals(target, other.target)
                    && previous.Equals(other.previous)
                    && current.Equals(other.current);
            }

            public override bool Equals(object obj)
            {
                return obj is Entry other && Equals(other);
            }

            public override int GetHashCode()
            {
                return Objects.HashCode(
                    modification,
                    ReferenceIdentityComparer<Attribute>.Instance.GetHashCode(target),
                    previous,
                    current
                );
            }
        }
    }
}
