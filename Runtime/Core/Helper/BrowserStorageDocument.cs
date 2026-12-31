// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.Encodings.Web;
    using System.Text.Json;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>Saves a small group of related strings under one dedicated storage key.</summary>
    /// <remarks>
    /// Use one writer on Unity's main thread. Each commit rewrites the whole document.
    /// Pending edits live only in this instance and are lost when the page closes.
    /// </remarks>
    public sealed class BrowserStorageDocument
    {
        private const int FormatVersion = 1;

        /// <summary>Whether any staged values or deletions differ from the committed document.</summary>
        public bool HasPendingChanges => _pending.Count != 0;

        private readonly BrowserStorage _storage;
        private readonly string _key;
        private readonly Dictionary<string, string> _committed = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _pending = new(StringComparer.Ordinal);
        private string _snapshot;

        private BrowserStorageDocument(BrowserStorage storage, string key, string snapshot)
        {
            _storage = storage;
            _key = key;
            _snapshot = snapshot;
        }

        /// <summary>Opens a saved document or starts an empty one if the key is absent.</summary>
        /// <remarks>Returns false without writing if the value is unreadable, damaged or unsupported.</remarks>
        public static bool TryOpen(
            BrowserStorage storage,
            string key,
            out BrowserStorageDocument document
        )
        {
            if (storage != null && TryRead(storage, key, out string snapshot))
            {
                BrowserStorageDocument opened = new(storage, key, snapshot);
                if (snapshot == null || opened.TryDecode(snapshot))
                {
                    document = opened;
                    return true;
                }
            }

            document = null;
            return false;
        }

        private static bool TryRead(BrowserStorage storage, string key, out string snapshot)
        {
            if (storage.TryGetString(key, out string stored))
            {
                snapshot = stored;
                return true;
            }

            bool missing = storage.TryHasKey(key, out bool exists) && !exists;
            snapshot = null;
            return missing;
        }

        /// <summary>Reads a committed string, optionally including staged edits and deletions.</summary>
        public bool TryGetString(string key, out string value, bool includePending = false)
        {
            if (!BrowserStorage.IsSupportedKey(key))
            {
                value = null;
                return false;
            }
            if (includePending && _pending.TryGetValue(key, out string pending))
            {
                value = pending;
                return pending != null;
            }
            return _committed.TryGetValue(key, out value);
        }

        /// <summary>Stages a string, replacing any earlier edit for this key.</summary>
        public bool TrySetString(string key, string value)
        {
            return BrowserStorage.IsSupportedText(value) && TryStage(key, value);
        }

        /// <summary>Stages a deletion or cancels a new entry that has yet to be saved.</summary>
        public bool TryDeleteKey(string key)
        {
            return TryStage(key, null);
        }

        /// <summary>Discards all staged edits and keeps the last committed view.</summary>
        public void Discard()
        {
            _pending.Clear();
        }

        /// <summary>Commits all edits in one write and keeps them pending on failure.</summary>
        public bool TryCommit()
        {
            return TryCommit(out _);
        }

        /// <summary>Commits all edits and reports a change to the stored text as a conflict.</summary>
        /// <remarks>
        /// A clean document succeeds without touching storage. The check cannot lock other tabs.
        /// On failure, keep this instance to retry or discard its edits. Reopen to see external changes.
        /// </remarks>
        public bool TryCommit(out bool conflict)
        {
            if (!HasPendingChanges)
            {
                conflict = false;
                return true;
            }

            if (!TryEncode(out string encoded) || !TryRead(_storage, _key, out string current))
            {
                conflict = false;
                return false;
            }
            if (!string.Equals(current, _snapshot, StringComparison.Ordinal))
            {
                conflict = true;
                return false;
            }
            if (!_storage.TrySetString(_key, encoded))
            {
                conflict = false;
                return false;
            }

            foreach (KeyValuePair<string, string> edit in _pending)
            {
                if (edit.Value == null)
                {
                    _committed.Remove(edit.Key);
                }
                else
                {
                    _committed[edit.Key] = edit.Value;
                }
            }
            _snapshot = encoded;
            _pending.Clear();
            conflict = false;
            return true;
        }

        private bool TryStage(string key, string value)
        {
            if (!BrowserStorage.IsSupportedKey(key))
            {
                return false;
            }

            bool unchanged = _committed.TryGetValue(key, out string original)
                ? string.Equals(original, value, StringComparison.Ordinal)
                : value == null;
            if (unchanged)
            {
                _pending.Remove(key);
            }
            else
            {
                _pending[key] = value;
            }
            return true;
        }

        private bool TryEncode(out string encoded)
        {
            try
            {
                using PooledResource<PooledArrayBufferWriter> lease = PooledArrayBufferWriter.Rent(
                    out PooledArrayBufferWriter buffer
                );
                // This string goes straight to storage. Avoid expanding nested JSON quotes
                // and encoded save data into six-character escapes.
                using Utf8JsonWriter writer = new(
                    buffer,
                    new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }
                );
                writer.WriteStartArray();
                writer.WriteNumberValue(FormatVersion);
                writer.WriteStartObject();
                foreach (KeyValuePair<string, string> entry in _committed)
                {
                    if (!_pending.ContainsKey(entry.Key))
                    {
                        writer.WriteString(entry.Key, entry.Value);
                    }
                }
                foreach (KeyValuePair<string, string> edit in _pending)
                {
                    if (edit.Value != null)
                    {
                        writer.WriteString(edit.Key, edit.Value);
                    }
                }
                writer.WriteEndObject();
                writer.WriteEndArray();
                writer.Flush();
                encoded = Encoding.UTF8.GetString(buffer.WrittenSpan);
                return true;
            }
            catch (Exception)
            {
                encoded = null;
                return false;
            }
        }

        private bool TryDecode(string snapshot)
        {
            try
            {
                using JsonDocument parsed = JsonDocument.Parse(
                    snapshot,
                    new JsonDocumentOptions { MaxDepth = 2 }
                );
                JsonElement root = parsed.RootElement;
                if (
                    root.ValueKind != JsonValueKind.Array
                    || root.GetArrayLength() != 2
                    || root[0].ValueKind != JsonValueKind.Number
                    || !root[0].TryGetInt32(out int version)
                    || version != FormatVersion
                    || root[1].ValueKind != JsonValueKind.Object
                )
                {
                    return false;
                }

                foreach (JsonProperty entry in root[1].EnumerateObject())
                {
                    string key = entry.Name;
                    if (
                        !BrowserStorage.IsSupportedKey(key)
                        || entry.Value.ValueKind != JsonValueKind.String
                    )
                    {
                        return false;
                    }
                    string value = entry.Value.GetString();
                    if (!BrowserStorage.IsSupportedText(value) || !_committed.TryAdd(key, value))
                    {
                        return false;
                    }
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
