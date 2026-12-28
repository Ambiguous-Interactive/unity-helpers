// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Threading;

    /// <summary>
    /// A fixed-size queue of byte records for one consumer and one or more producers.
    /// </summary>
    /// <remarks>
    /// Records occupy contiguous bytes. A write that cannot fit leaves older records intact.
    /// The consumer reads records in reservation order. If the first producer
    /// is still copying, the consumer can try again later. The ring owns its storage and starts
    /// no threads. Reads and writes allocate no managed memory after construction.
    /// </remarks>
    public sealed class RecordRing
    {
        // Zero marks an uncommitted record. Most lengths fit in the publication byte.
        private const byte LargeRecord = byte.MaxValue;

        /// <summary>Gets the capacity in payload bytes, including any tail padding in use.</summary>
        public int CapacityBytes => _payload.Length;

        /// <summary>Gets the largest accepted record size in bytes.</summary>
        public int MaxRecordBytes { get; }

        /// <summary>Gets the number of refused writes, including invalid record sizes.</summary>
        public long DroppedRecords => Volatile.Read(ref _droppedRecords);

        /// <summary>Gets the sum of the payload lengths of all refused writes.</summary>
        public long DroppedBytes => Volatile.Read(ref _droppedBytes);

        private readonly byte[] _payload;
        private readonly byte[] _published;
        private readonly int[] _largeLengths;
        private readonly long _period;
        private readonly int _mask;
#if !SINGLE_THREADED
        private readonly bool _singleProducer;
#endif
        private long _reserved;
        private long _consumed;
        private long _droppedRecords;
        private long _droppedBytes;

        /// <summary>Allocates a bounded ring and its publication markers.</summary>
        /// <param name="capacityBytes">Positive payload capacity. The markers are separate.</param>
        /// <param name="maxRecordBytes">Maximum payload size from one byte through the capacity.</param>
        /// <param name="singleProducer">
        /// Set to true only if writes never overlap. This skips compare-exchange on the producer.
        /// A SINGLE_THREADED build always uses that path.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">The capacity or record limit is invalid.</exception>
        public RecordRing(int capacityBytes, int maxRecordBytes, bool singleProducer = false)
        {
            if (capacityBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacityBytes));
            }
            if (maxRecordBytes <= 0 || capacityBytes < maxRecordBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(maxRecordBytes));
            }

            _payload = new byte[capacityBytes];
            _published = new byte[capacityBytes];
            /* Two live records of at least 255 bytes cannot start in the same group of 255
               positions. Store a full length only for groups that can need one. */
            _largeLengths =
                maxRecordBytes < LargeRecord
                    ? Array.Empty<int>()
                    : new int[1 + (capacityBytes - 1) / LargeRecord];
            MaxRecordBytes = maxRecordBytes;
            _mask = (capacityBytes & (capacityBytes - 1)) == 0 ? capacityBytes - 1 : -1;
            // Wrapping at a multiple of capacity preserves physical positions for any size.
            _period = long.MaxValue - long.MaxValue % capacityBytes;
#if !SINGLE_THREADED
            _singleProducer = singleProducer;
#endif
        }

        /// <summary>Copies and publishes one complete record. The caller can then reuse the source.</summary>
        /// <param name="record">A nonempty payload that remains stable for this call.</param>
        /// <returns>
        /// False if empty, over the record limit or lacking contiguous space. Each refusal
        /// increments the drop counters once. No older record is overwritten.
        /// </returns>
        public bool TryWrite(ReadOnlySpan<byte> record)
        {
            int length = record.Length;
            if (length == 0 || MaxRecordBytes < length)
            {
                return Drop(length);
            }

            int marker;
            int start;
            while (true)
            {
                long write = Volatile.Read(ref _reserved);
                long read = Volatile.Read(ref _consumed);
                long used = write - read;
                if (used < 0)
                {
                    used += _period;
                }

                marker = Position(write);
                int remaining = CapacityBytes - marker;
                int padding = length <= remaining ? 0 : remaining;
                long required = (long)padding + length;
                bool wrapEmpty = used == 0 && padding != 0;
                if (!wrapEmpty && CapacityBytes - required < used)
                {
                    // Another producer may have moved the tail before we sampled the head.
                    if (write != Volatile.Read(ref _reserved))
                    {
                        continue;
                    }
                    return Drop(length);
                }

                if (!TryReserve(write, Advance(write, required)))
                {
                    continue;
                }

                start = padding == 0 ? marker : 0;
                if (wrapEmpty)
                {
                    /* An empty ring can always fit its largest record. Skip the unused tail
                       immediately, so the entire capacity remains available from position zero. */
                    marker = 0;
                    Volatile.Write(ref _consumed, Advance(write, padding));
                }
                break;
            }

            record.CopyTo(_payload.AsSpan(start, length));
            if (LargeRecord <= length)
            {
                _largeLengths[marker / LargeRecord] = length;
                Volatile.Write(ref _published[marker], LargeRecord);
            }
            else
            {
                Volatile.Write(ref _published[marker], (byte)length);
            }
            return true;
        }

        /// <summary>Copies the next committed record into caller-owned storage on the single consumer.</summary>
        /// <param name="destination">Receives the record only on success.</param>
        /// <param name="length">Bytes copied, bytes needed for a retry, or zero if nothing is ready.</param>
        /// <returns>False if the next record is unavailable or too large for the destination.</returns>
        public bool TryRead(Span<byte> destination, out int length)
        {
            while (true)
            {
                long read = Volatile.Read(ref _consumed);
                int marker = Position(read);
                int recordLength = Volatile.Read(ref _published[marker]);
                if (recordLength == 0)
                {
                    length = 0;
                    return false;
                }
                /* A writer can move an empty ring's head to zero. Its former position might
                   already hold a later record by the time the consumer observes this marker. */
                if (read != Volatile.Read(ref _consumed))
                {
                    continue;
                }

                if (recordLength == LargeRecord)
                {
                    recordLength = _largeLengths[marker / LargeRecord];
                }
                if (destination.Length < recordLength)
                {
                    length = recordLength;
                    return false;
                }

                int remaining = CapacityBytes - marker;
                int padding = recordLength <= remaining ? 0 : remaining;
                int start = padding == 0 ? marker : 0;
                _payload.AsSpan(start, recordLength).CopyTo(destination);
                // The next producer may only reuse these bytes after the copy and marker clear.
                Volatile.Write(ref _published[marker], (byte)0);
                Volatile.Write(ref _consumed, Advance(read, (long)padding + recordLength));
                length = recordLength;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryReserve(long expected, long next)
        {
#if !SINGLE_THREADED
            if (!_singleProducer)
            {
                return Interlocked.CompareExchange(ref _reserved, next, expected) == expected;
            }
#endif
            _reserved = next;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int Position(long cursor)
        {
            return _mask < 0 ? (int)(cursor % CapacityBytes) : unchecked((int)cursor) & _mask;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private long Advance(long cursor, long bytes)
        {
            long remaining = _period - cursor;
            return bytes < remaining ? cursor + bytes : bytes - remaining;
        }

        private bool Drop(int length)
        {
#if SINGLE_THREADED
            ++_droppedRecords;
            _droppedBytes += length;
#else
            Interlocked.Increment(ref _droppedRecords);
            Interlocked.Add(ref _droppedBytes, length);
#endif
            return false;
        }
    }
}
