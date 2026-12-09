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

    /*
        ScriptableSingleton.Save moves Unity's temp file over the live asset. On Windows, when a
        scanner holds that asset open past Unity's own retries, batch mode logs an error and an
        interactive editor stops responding. Serializing to a fresh staging path keeps Unity's
        move away from the live file, so this code owns the bounded replacement retries.
    */
    internal static class SettingsAssetPersistence
    {
        internal const int WriteAttemptLimit = 10;
        internal const int WriteRetryDelayMilliseconds = 50;
        private const int ErrorSharingViolation = 32;
        private const int ErrorLockViolation = 33;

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

            for (int attempt = 1; ; ++attempt)
            {
                if (DurableFile.TryWriteAllBytes(path, serialized, out error))
                {
                    return true;
                }

                if (WriteAttemptLimit <= attempt || !IsTransient(error))
                {
                    return false;
                }

                Thread.Sleep(WriteRetryDelayMilliseconds * attempt);
            }
        }

        /*
            Measured on Windows: a held lock fails DurableFile's replace with IOException
            HResult 0x80070020 (sharing violation) whatever the holder's share mode, while a
            read-only target fails with UnauthorizedAccessException. Only sharing and lock
            violations can clear on their own; everything else fails at once.
        */
        private static bool IsTransient(Exception error)
        {
            if (error is not IOException)
            {
                return false;
            }

            int code = error.HResult & 0xFFFF;
            return code == ErrorSharingViolation || code == ErrorLockViolation;
        }
    }
#endif
}
