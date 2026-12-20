// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Settings
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using UnityEditor;
    using UnityEditorInternal;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /*
        ScriptableSingleton.Save moves Unity's temp file over the live asset. On Windows, when a
        scanner holds that asset open past Unity's own retries, batch mode logs an error and an
        interactive editor stops responding. Serializing to a fresh staging path keeps Unity's
        move away from the live file. DurableFile reports contention to the caller.
    */
    internal static class SettingsAssetPersistence
    {
        internal static bool TryPersist(UnityEngine.Object asset, string path, out Exception error)
        {
            string stagingPath = FileUtil.GetUniqueTempPathInProject();
            byte[] serialized;
            try
            {
                InternalEditorUtility.SaveToSerializedFileAndForget(
                    new UnityEngine.Object[] { asset },
                    stagingPath,
                    true
                );
                serialized = File.ReadAllBytes(stagingPath);
            }
            catch (Exception exception)
            {
                error = exception;
                return false;
            }
            finally
            {
                try
                {
                    File.Delete(stagingPath);
                }
                catch (Exception) { }
            }

            return DurableFile.TryWriteAllBytes(path, serialized, out error);
        }
    }
#endif
}
