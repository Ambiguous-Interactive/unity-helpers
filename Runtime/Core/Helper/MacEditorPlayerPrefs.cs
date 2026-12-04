// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
#if UNITY_EDITOR_OSX
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using UnityEngine;

    internal static class MacEditorPlayerPrefs
    {
        private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
        private const int FileNotFound = 2;
        private const int OpenNonBlocking = 0x4;
        private const int OpenCloseOnExec = 0x1000000;

        internal static bool CanQuery()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string name = string.Concat(
                Application.companyName,
                ".",
                Application.productName,
                ".plist"
            );
            if (!Path.IsPathRooted(home) || name.Contains('/') || name.Contains('\0'))
            {
                return false;
            }

            string directory = Path.Combine(home, "Library", "Preferences");
            // Unity uses the unity. prefix in current Editors and documents the com. prefix.
            bool readable = CanRead(Path.Combine(directory, "unity." + name), out bool missing);
            if (!missing)
            {
                return readable;
            }

            return CanRead(Path.Combine(directory, "com." + name), out missing) || missing;
        }

        private static bool CanRead(string path, out bool missing)
        {
            // This opens the existing store read-only and cannot wait on a named pipe.
            int descriptor = Open(path, OpenNonBlocking | OpenCloseOnExec);
            if (descriptor < 0)
            {
                missing = Marshal.GetLastWin32Error() == FileNotFound;
                return false;
            }

            missing = false;
            return Close(descriptor) == 0;
        }

        [DllImport(SystemLibrary, EntryPoint = "open", ExactSpelling = true, SetLastError = true)]
        private static extern int Open(string path, int flags);

        [DllImport(SystemLibrary, EntryPoint = "close", ExactSpelling = true)]
        private static extern int Close(int descriptor);
    }
#endif
}
