// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Settings
{
#if UNITY_EDITOR
    using System.Text.RegularExpressions;
    using UnityEditor;

    /// <summary>Provides test-side control of the settings files that saves protect.</summary>
    internal static class SettingsAssetPersistenceTestAccess
    {
        /// <summary>Forgets which file the settings were loaded from, as a new editor session does.</summary>
        internal static void ForgetLoaded(string path)
        {
            SessionState.EraseString(SettingsAssetPersistence.SessionKeyPrefix + path);
        }

        /// <summary>Accepts the file on disk as the loaded one, after a test restored it.</summary>
        internal static void NoteRestored(string path)
        {
            ForgetLoaded(path);
            SettingsAssetPersistence.NoteLoaded(path, true);
        }

        /// <summary>Returns settings with merge conflict markers, before everything or around one field.</summary>
        internal static string AddConflict(string settings, string field)
        {
            if (field == null)
            {
                return settings.Replace("MonoBehaviour:\n", "MonoBehaviour:\n<<<<<<< HEAD\n");
            }

            return Regex.Replace(
                settings,
                $"^(  {field}:.*)\n",
                "<<<<<<< HEAD\n$1\n=======\n${1}9\n>>>>>>> other\n",
                RegexOptions.Multiline
            );
        }
    }
#endif
}
