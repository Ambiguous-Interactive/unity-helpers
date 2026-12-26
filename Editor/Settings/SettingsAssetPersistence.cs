// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Settings
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using UnityEditor;
    using UnityEditorInternal;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Validation;
    using WallstopStudios.UnityHelpers.Utils;

    /*
        ScriptableSingleton.Save moves Unity's temp file over the live asset. On Windows, when a
        scanner holds that asset open past Unity's own retries, batch mode logs an error and an
        interactive editor stops responding. Serializing to a fresh staging path keeps Unity's
        move away from the live file. DurableFile reports contention to the caller.

        Settings are saved without a request from the user, so a save must not replace a file that
        Unity could not load (it then supplies defaults), or one that changed since it was loaded.
    */
    internal static class SettingsAssetPersistence
    {
        internal const string SessionKeyPrefix = "WallstopStudios.UnityHelpers.SettingsFile.";
        private const string NoFile = "none";
        private const string NotLoaded = "not loaded";
        private const string NotRead = "not read";
        private const string ConflictMarker = "\n<<<<<<< ";

        private static readonly Dictionary<string, string> LoggedFailures = new(
            StringComparer.Ordinal
        );

        private static readonly Dictionary<string, DateTime> ImportedFiles = new(
            StringComparer.Ordinal
        );

        /// <summary>Loads a settings asset. A file that Unity has not imported yet is imported first.</summary>
        /// <remarks>Version control can add a file between two refreshes. A file that does not load is imported again only after it changed.</remarks>
        internal static T LoadAsset<T>(string assetPath)
            where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            string filePath = AuthoredAssetPaths.ToFileSystemPath(assetPath);
            if (asset != null || !File.Exists(filePath))
            {
                return asset;
            }

            DateTime written = File.GetLastWriteTimeUtc(filePath);
            if (ImportedFiles.TryGetValue(assetPath, out DateTime imported) && imported == written)
            {
                return asset;
            }

            ImportedFiles[assetPath] = written;
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<T>(assetPath);
        }

        /// <summary>Remembers the file that settings were loaded from, which later saves protect.</summary>
        /// <remarks>Only the first call of an editor session counts: a domain reload keeps the settings in memory.</remarks>
        internal static void NoteLoaded(string path, bool readFromFile)
        {
            string key = SessionKeyPrefix + path;
            if (!string.IsNullOrWhiteSpace(SessionState.GetString(key, string.Empty)))
            {
                return;
            }

            string contents = NoFile;
            if (File.Exists(path))
            {
                contents = NotLoaded;
                if (readFromFile)
                {
                    if (!TryRead(path, out byte[] bytes, out _))
                    {
                        // Unity did load the file, so only a later change has to be protected.
                        contents = DescribeUnread(path);
                    }
                    // Unity may load the part of a file before a merge conflict.
                    else if (
                        Encoding
                            .UTF8.GetString(bytes)
                            .IndexOf(ConflictMarker, StringComparison.Ordinal) < 0
                    )
                    {
                        contents = Describe(bytes);
                    }
                }
            }

            SessionState.SetString(key, contents);
        }

        /// <summary>Whether a settings asset that did not load may be created, because no file is at its path.</summary>
        /// <remarks>Logs one error if there is a file, because creating the asset would replace it.</remarks>
        internal static bool CanCreate(string assetPath)
        {
            if (!File.Exists(AuthoredAssetPaths.ToFileSystemPath(assetPath)))
            {
                LoggedFailures.Remove(assetPath);
                return true;
            }

            LogFailure(
                null,
                assetPath,
                new InvalidOperationException(DescribeNotLoaded(assetPath))
            );
            return false;
        }

        /// <summary>Logs a failed save, once until the file can be saved again.</summary>
        internal static void LogFailure(UnityEngine.Object asset, string path, Exception error)
        {
            string failure = error?.Message ?? string.Empty;
            if (
                LoggedFailures.TryGetValue(path, out string logged)
                && string.Equals(logged, failure, StringComparison.Ordinal)
            )
            {
                return;
            }

            LoggedFailures[path] = failure;
            asset.LogError($"Could not write {path}.", error);
        }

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

            string key = SessionKeyPrefix + path;
            string loaded = SessionState.GetString(key, string.Empty);
            if (string.IsNullOrWhiteSpace(loaded))
            {
                return DurableFile.TryWriteAllBytes(path, serialized, out error);
            }

            string saved = Describe(serialized);
            if (File.Exists(path))
            {
                if (!TryRead(path, out byte[] bytes, out error))
                {
                    return false;
                }

                string current = Describe(bytes);
                if (string.Equals(current, saved, StringComparison.Ordinal))
                {
                    // Another editor of this project may have saved the same settings.
                    SessionState.SetString(key, saved);
                    LoggedFailures.Remove(path);
                    return true;
                }
                if (
                    !string.Equals(current, loaded, StringComparison.Ordinal)
                    && !string.Equals(DescribeUnread(path), loaded, StringComparison.Ordinal)
                )
                {
                    if (string.Equals(saved, loaded, StringComparison.Ordinal))
                    {
                        // There is no change in memory to save over the newer file.
                        return true;
                    }

                    error = new InvalidOperationException(
                        string.Equals(loaded, NotLoaded, StringComparison.Ordinal)
                            ? DescribeNotLoaded(path)
                            : $"'{path}' changed after Unity loaded it, so it was kept. Restart the editor to load the new file."
                    );
                    return false;
                }
            }

            if (!DurableFile.TryWriteAllBytes(path, serialized, out error))
            {
                return false;
            }

            SessionState.SetString(key, saved);
            LoggedFailures.Remove(path);
            return true;
        }

        private static string DescribeNotLoaded(string path)
        {
            return $"Unity could not load '{path}', so it was kept and default settings are in use. Repair or delete the file, then restart the editor.";
        }

        private static bool TryRead(string path, out byte[] bytes, out Exception error)
        {
            try
            {
                bytes = File.ReadAllBytes(path);
                error = null;
                return true;
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                bytes = null;
                error = exception;
                return false;
            }
        }

        // The write time of a file can be read while another program locks its contents.
        private static string DescribeUnread(string path)
        {
            return $"{NotRead} {File.GetLastWriteTimeUtc(path).Ticks}";
        }

        // Version control may change the line ends of a file, which changes no setting.
        private static string Describe(byte[] bytes)
        {
            int byteCount = bytes.Length;
            using PooledArray<byte> textLease = SystemArrayPool<byte>.Get(
                byteCount,
                out byte[] text
            );
            int length = 0;
            foreach (byte value in bytes)
            {
                if (value != (byte)'\r')
                {
                    text[length++] = value;
                }
            }

            using SHA256 hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(text, 0, length));
        }
    }
#endif
}
