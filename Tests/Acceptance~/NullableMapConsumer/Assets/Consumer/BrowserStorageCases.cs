// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace NestedOnlyConsumer
{
    using System;
    using System.Runtime.InteropServices;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>Exercises actual browser storage without seeding through the package API.</summary>
    public static class BrowserStorageCases
    {
        /// <summary>Verifies raw saves, existence results and blocked-backend preservation.</summary>
        public static void Run()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            string key = nameof(BrowserStorageCases) + Guid.NewGuid().ToString("N");
            const string retained = "retained 雪 😀";
            BrowserStorage raw = BrowserStorage.Unscoped;
            BrowserStorage scoped = new(key);
            ConsumerCases.Require(
                BrowserConsumerStorageSeedRaw(key, retained) == 1,
                "Could not seed raw browser key"
            );
            try
            {
                ConsumerCases.Require(
                    raw.TryHasKey(key, out bool present) && present,
                    "Raw browser key is missing"
                );
                ConsumerCases.Require(
                    raw.TryGetString(key, out string value) && value == retained,
                    "Raw browser save changed"
                );
                ConsumerCases.Require(
                    scoped.TryHasKey(key, out bool scopedPresent) && !scopedPresent,
                    "Scoped key aliases raw key"
                );
                ConsumerCases.Require(
                    BrowserConsumerStorageSetBlocked(1) == 1,
                    "Could not block browser storage"
                );
                try
                {
                    ConsumerCases.Require(
                        !raw.TryHasKey(key, out bool unavailable) && !unavailable,
                        "Blocked storage reported key presence"
                    );
                    ConsumerCases.Require(
                        !raw.TryGetString(key, out string missing) && missing == null,
                        "Blocked storage reported a value"
                    );
                    ConsumerCases.Require(
                        !BrowserStorageDocument.TryOpen(scoped, key, out _),
                        "Blocked storage opened an empty document"
                    );
                    ConsumerCases.Require(
                        !raw.TrySetString(key, "lost"),
                        "Blocked storage accepted a write"
                    );
                    ConsumerCases.Require(
                        !raw.TryDeleteKey(key),
                        "Blocked storage accepted a delete"
                    );
                }
                finally
                {
                    ConsumerCases.Require(
                        BrowserConsumerStorageSetBlocked(0) == 1,
                        "Could not restore browser storage"
                    );
                }
                ConsumerCases.Require(
                    raw.TryGetString(key, out value) && value == retained,
                    "Failed mutation lost the raw save"
                );
                ConsumerCases.Require(
                    raw.TrySetString(key, string.Empty),
                    "Could not write an empty raw value"
                );
                ConsumerCases.Require(
                    raw.TryHasKey(key, out present) && present,
                    "Empty raw value was treated as absent"
                );
                ConsumerCases.Require(
                    raw.TryGetString(key, out value) && value == string.Empty,
                    "Empty raw value changed"
                );
                ConsumerCases.Require(raw.TryDeleteKey(key), "Could not delete owned raw key");
                ConsumerCases.Require(
                    raw.TryHasKey(key, out present) && !present,
                    "Absent raw key was treated as present"
                );
                CheckDocument(raw, key);
            }
            finally
            {
                BrowserConsumerStorageSetBlocked(0);
                raw.TryDeleteKey(key);
                scoped.TryDeleteKey(key);
            }
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        private static void CheckDocument(BrowserStorage storage, string key)
        {
            const int refuseWrites = 2;
            const string latest = "new 雪 😀";
            ConsumerCases.Require(
                BrowserStorageDocument.TryOpen(storage, key, out BrowserStorageDocument document)
                    && document.TrySetString("list", "a")
                    && document.TryCommit(),
                "Could not seed a browser document"
            );
            ConsumerCases.Require(
                storage.TryGetString(key, out string original),
                "Could not read the saved document"
            );
            ConsumerCases.Require(
                BrowserConsumerStorageSetBlocked(refuseWrites) == 1,
                "Could not simulate a full browser store"
            );
            try
            {
                ConsumerCases.Require(
                    document.TryCommit()
                        && BrowserConsumerStorageRefusedWrites() == 0
                        && document.TrySetString("b", "first")
                        && document.TrySetString("list", "a,b")
                        && !document.TryCommit(out bool conflict)
                        && !conflict
                        && document.TrySetString("b", latest)
                        && !document.TryCommit()
                        && BrowserConsumerStorageRefusedWrites() == 2,
                    "A clean commit wrote or a dirty commit did not attempt exactly one write"
                );
                ConsumerCases.Require(
                    document.HasPendingChanges
                        && !document.TryGetString("b", out _)
                        && document.TryGetString("b", out string staged, includePending: true)
                        && staged == latest
                        && document.TryGetString("list", out string list, includePending: true)
                        && list == "a,b",
                    "A refused document lost or exposed pending edits"
                );
                ConsumerCases.Require(
                    storage.TryGetString(key, out string current)
                        && current == original
                        && BrowserStorageDocument.TryOpen(
                            storage,
                            key,
                            out BrowserStorageDocument saved
                        )
                        && saved.TryGetString("list", out string committed)
                        && committed == "a"
                        && !saved.TryGetString("b", out _),
                    "A refused document changed the prior save"
                );
            }
            finally
            {
                ConsumerCases.Require(
                    BrowserConsumerStorageSetBlocked(0) == 1,
                    "Could not restore browser writes"
                );
            }
            ConsumerCases.Require(
                document.TryCommit()
                    && !document.HasPendingChanges
                    && BrowserStorageDocument.TryOpen(
                        storage,
                        key,
                        out BrowserStorageDocument reopened
                    )
                    && reopened.TryGetString("list", out string names)
                    && names == "a,b"
                    && reopened.TryGetString("b", out string value)
                    && value == latest,
                "The document retry did not keep the latest related edits"
            );
            ConsumerCases.Require(
                document.TryDeleteKey("b")
                    && BrowserConsumerStorageSeedRaw(key, original) == 1
                    && !document.TryCommit(out bool changed)
                    && changed
                    && document.HasPendingChanges
                    && storage.TryGetString(key, out string kept)
                    && kept == original,
                "The document replaced an external edit"
            );
        }

        [DllImport("__Internal", ExactSpelling = true)]
        private static extern int BrowserConsumerStorageRefusedWrites();

        [DllImport("__Internal", ExactSpelling = true)]
        private static extern int BrowserConsumerStorageSeedRaw(string key, string value);

        [DllImport("__Internal", ExactSpelling = true)]
        private static extern int BrowserConsumerStorageSetBlocked(int blocked);
#endif
    }
}
