// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Settings
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using System.Threading;
    using UnityEditor;
    using UnityEditorInternal;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /* ScriptableSingleton.Save moves Unity's temp file over the live asset. On Windows, when a
       scanner holds that asset open past Unity's own retries, batch mode logs an error and an
       interactive editor stops responding. Serializing to a fresh staging path keeps Unity's
       move away from the live file, so this code owns the bounded replacement retries. */
    internal static class SettingsAssetPersistence
    {
        internal const int WriteAttemptLimit = 10;
        internal const int WriteRetryDelayMilliseconds = 50;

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

            error = null;
            for (int attempt = 1; attempt <= WriteAttemptLimit; ++attempt)
            {
                if (DurableFile.TryWriteAllBytes(path, serialized, out error))
                {
                    return true;
                }

                if (!IsTransient(error) || attempt == WriteAttemptLimit)
                {
                    return false;
                }

                Thread.Sleep(WriteRetryDelayMilliseconds * attempt);
            }

            return false;
        }

        /* A sharing violation surfaces as IOException or, for some replace paths on Windows, as
           UnauthorizedAccessException. Bad arguments and missing directories never clear. */
        private static bool IsTransient(Exception error)
        {
            return error is UnauthorizedAccessException
                || (
                    error is IOException
                    && error is not DirectoryNotFoundException
                    && error is not PathTooLongException
                    && error is not DriveNotFoundException
                );
        }
    }
#endif
}
