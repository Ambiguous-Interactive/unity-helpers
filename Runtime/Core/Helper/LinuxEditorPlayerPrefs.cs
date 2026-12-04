// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
#if UNITY_EDITOR_LINUX
    using System.IO;
    using System.Runtime.InteropServices;
    using UnityEngine;

    internal static class LinuxEditorPlayerPrefs
    {
        private const int FileNotFound = 2;
        private const int OpenNonBlocking = 0x800;
        private const int OpenCloseOnExec = 0x80000;

        internal static bool CanQuery()
        {
            string directory = Application.persistentDataPath;
            if (!Path.IsPathRooted(directory))
            {
                return false;
            }

            // Open read-only without waiting on a special file or passing a descriptor to a child.
            int descriptor = Open(
                Path.Combine(directory, "prefs"),
                OpenNonBlocking | OpenCloseOnExec
            );
            if (!(descriptor < 0))
            {
                return Close(descriptor) == 0;
            }

            return Marshal.GetLastWin32Error() == FileNotFound;
        }

        [DllImport("libc", EntryPoint = "open", ExactSpelling = true, SetLastError = true)]
        private static extern int Open(string path, int flags);

        [DllImport("libc", EntryPoint = "close", ExactSpelling = true)]
        private static extern int Close(int descriptor);
    }
#endif
}
