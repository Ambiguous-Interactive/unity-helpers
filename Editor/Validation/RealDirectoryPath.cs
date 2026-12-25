// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation
{
#if UNITY_EDITOR
    using System;
    using System.ComponentModel;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using Microsoft.Win32.SafeHandles;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>Finds where a directory is stored after every link in its path is followed.</summary>
    internal static class RealDirectoryPath
    {
        private const string MacLibrary = "libSystem.B.dylib";
        private const int UnixPathCapacity = 4097;
        private const int WindowsPathCapacity = 32768;
        private const uint OpenDirectory = 0x02000000;

        // A drive letter is missing for some mounted volumes, but every volume has a device name.
        private const uint DeviceVolumeName = 0x2;

        private const int UnixNotFound = 2;
        private const int UnixPermissionDenied = 13;
        private const int UnixNotADirectory = 20;
        private const int LinuxLinkLoop = 40;
        private const int MacLinkLoop = 62;

        /// <summary>
        /// Whether a link to a directory is listed among the files when its target cannot be examined.
        /// </summary>
        internal static bool UnreadableLinksLookLikeFiles => !IsWindows;

        private static bool IsWindows => Path.DirectorySeparatorChar == '\\';

        private static bool IsMac => RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

        /// <summary>
        /// Resolves a path, or throws <see cref="IOException"/> with the system's reason.
        /// </summary>
        /// <remarks>
        /// Off Windows a path that leads to nothing throws <see cref="FileNotFoundException"/>. Windows
        /// gives the same code for a deleted folder and for a drive that is not connected.
        /// </remarks>
        internal static string Resolve(string directory)
        {
            string fullPath = Path.GetFullPath(directory);
            return IsWindows ? ResolveWindows(fullPath) : ResolveUnix(fullPath);
        }

        /// <summary>Whether a resolved path is the resolved directory or is stored somewhere below it.</summary>
        internal static bool IsSameOrBelow(string realPath, string realDirectory)
        {
            if (!realPath.StartsWith(realDirectory, StringComparison.Ordinal))
            {
                return false;
            }

            int length = realDirectory.Length;
            return realPath.Length == length
                || realDirectory[length - 1] == Path.DirectorySeparatorChar
                || realPath[length] == Path.DirectorySeparatorChar;
        }

        private static string ResolveUnix(string fullPath)
        {
            byte[] resolved = new byte[UnixPathCapacity];
            IntPtr result = IsMac
                ? RealPathMac(fullPath, resolved)
                : RealPathLinux(fullPath, resolved);
            if (result == IntPtr.Zero)
            {
                throw LastError();
            }

            int length = Array.IndexOf(resolved, (byte)0);
            return Encoding.UTF8.GetString(resolved, 0, length);
        }

        private static string ResolveWindows(string fullPath)
        {
            string nativePath = DurableFile.GetWindowsNativePath(fullPath);
            using SafeFileHandle handle = CreateFile(
                nativePath,
                0,
                FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero,
                FileMode.Open,
                OpenDirectory,
                IntPtr.Zero
            );
            if (handle.IsInvalid)
            {
                throw LastError();
            }

            StringBuilder resolved = new(WindowsPathCapacity);
            uint length = GetFinalPathName(handle, resolved, WindowsPathCapacity, DeviceVolumeName);
            if (length == 0 || WindowsPathCapacity <= length)
            {
                throw LastError();
            }

            return resolved.ToString();
        }

        private static IOException LastError()
        {
            int code = Marshal.GetLastWin32Error();
            string message =
                $"Its real location cannot be found. {ReasonOf(code)} (OS error {code}).";
            bool leadsToNothing =
                !IsWindows
                && (
                    code == UnixNotFound
                    || code == UnixNotADirectory
                    || code == (IsMac ? MacLinkLoop : LinuxLinkLoop)
                );
            return leadsToNothing ? new FileNotFoundException(message) : new IOException(message);
        }

        /// <remarks>Unity's Mono reads every code as a Windows code, so its text is wrong elsewhere.</remarks>
        private static string ReasonOf(int code)
        {
            if (IsWindows)
            {
                return new Win32Exception(code).Message;
            }

            return code == UnixPermissionDenied
                ? "Permission denied"
                : "The system could not follow it";
        }

        [DllImport("libc", EntryPoint = "realpath", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr RealPathLinux(string path, [Out] byte[] resolved);

        [DllImport(MacLibrary, EntryPoint = "realpath", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr RealPathMac(string path, [Out] byte[] resolved);

        [DllImport(
            "kernel32.dll",
            EntryPoint = "CreateFileW",
            CharSet = CharSet.Unicode,
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern SafeFileHandle CreateFile(
            string path,
            uint access,
            FileShare sharing,
            IntPtr security,
            FileMode disposition,
            uint flags,
            IntPtr template
        );

        [DllImport(
            "kernel32.dll",
            EntryPoint = "GetFinalPathNameByHandleW",
            CharSet = CharSet.Unicode,
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern uint GetFinalPathName(
            SafeFileHandle handle,
            StringBuilder path,
            uint capacity,
            uint flags
        );
    }
#endif
}
