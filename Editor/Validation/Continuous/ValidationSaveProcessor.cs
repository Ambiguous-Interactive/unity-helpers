// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation.Continuous
{
#if UNITY_EDITOR
    using System.Collections.Generic;
    using UnityEditor;

    internal sealed class ValidationSaveProcessor : AssetModificationProcessor
    {
        internal static void QueueSaved(string[] paths)
        {
            if (!ValidationAutoRun.IsActive || paths == null)
                return;
            List<string> guids = new List<string>();
            foreach (string path in paths)
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (!string.IsNullOrWhiteSpace(guid))
                    guids.Add(guid);
            }
            ValidationAutoRun.Queue(guids, false, 1);
        }

        private static string[] OnWillSaveAssets(string[] paths)
        {
            QueueSaved(paths);
            return paths;
        }
    }
#endif
}
