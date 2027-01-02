// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using UnityEditor;
    using UnityEngine;

    /// <summary>Reports a one-shot importer failure on a fixture-owned PNG after publication.</summary>
    public sealed class SpriteCanvasImportFailure : AssetPostprocessor
    {
        internal static bool SawLargerImage { get; private set; }

        /// <summary>Registers pending Undo records during the failing import, as other import hooks can.</summary>
        internal static bool FlushUndo { get; set; }

        private static string _path;
        private static byte[] _replacement;

        internal static string Arm(string path, byte[] replacement)
        {
            _path = path;
            _replacement = replacement;
            SawLargerImage = false;
            return Message(path);
        }

        internal static void Reset()
        {
            _path = null;
            _replacement = null;
            SawLargerImage = false;
            FlushUndo = false;
        }

        private static string Message(string path)
        {
            return $"{path}.meta: Simulated import failure";
        }

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths
        )
        {
            string path = _path;
            if (path == null || Array.IndexOf(importedAssets, path) < 0)
            {
                return;
            }
            _path = null;
            // Only read the small fixture's PNG header. Loading an asset during import is unsafe.
            byte[] png = File.ReadAllBytes(path);
            SawLargerImage = png[19] == 68 && png[23] == 72;
            if (_replacement != null)
            {
                File.WriteAllBytes(path, _replacement);
            }
            if (FlushUndo)
            {
                Undo.FlushUndoRecordObjects();
            }
            Debug.LogError(Message(path));
        }
    }
#endif
}
