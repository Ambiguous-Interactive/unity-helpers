// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using Microsoft.Win32.SafeHandles;
    using HostRuntimeInformation = System.Runtime.InteropServices.RuntimeInformation;

    internal sealed class DurableFileSync : IDisposable
    {
        internal string MacOwnershipKey { get; }

#if UNITY_EDITOR || UNITY_STANDALONE || !UNITY_5_3_OR_NEWER
        private const int Interrupted = 4;
        private const int MacInvalidArgument = 22;
        private const int MacInappropriateIoctl = 25;
        private const int MacOperationUnsupported = 45;
        private const int MacFullSync = 51;
        private const int MacOpenDirectoryNoFollowCloseOnExec = 0x01100100;
        private const uint MacLocalMount = 0x1000;
        private const uint MacApfsTypeName = 0x73667061;
        private const string MacLibrary = "libSystem.B.dylib";
        private const int MacOperationNotSupportedOnSocket = 102;
        private const uint FixedDrive = 3;
        private const uint GenericWrite = 0x40000000;
        private const uint DeleteAccess = 0x00010000;
        private const uint OpenReparsePoint = 0x00200000;
        private const int FileDispositionInfoEx = 21;
        private const uint DeleteWithPosixSemantics = 3;
        private const uint BackupSemantics = 0x02000000;

        private readonly SafeFileHandle _windowsHandle;
        private readonly LinuxDirectoryHandle _linuxDirectory;
        private readonly MacDirectoryHandle _macDirectory;
        private readonly int _linuxDescriptor;
        private readonly string _path;

        private DurableFileSync(string path, SafeFileHandle handle)
        {
            _path = path;
            _windowsHandle = handle;
        }

        private DurableFileSync(string path, LinuxDirectoryHandle directory, int descriptor)
        {
            _path = path;
            _linuxDirectory = directory;
            _linuxDescriptor = descriptor;
        }

        private DurableFileSync(string path, MacDirectoryHandle directory, string ownershipKey)
        {
            _path = path;
            _macDirectory = directory;
            MacOwnershipKey = ownershipKey;
        }

        internal static DurableFileSync Open(string path)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return OpenWindows(path);
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                return OpenLinux(path);
            }

            if (
                RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                && RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            )
            {
                return OpenMac(path);
            }

            throw DirectorySyncUnavailable();
        }

        internal static void FlushFileData(FileStream stream, bool requireMacFullSync = false)
        {
            bool linux = HostRuntimeInformation.IsOSPlatform(OSPlatform.Linux);
            bool mac = HostRuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            bool windows = HostRuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            if (linux || mac || windows)
            {
                // Drain the managed buffer, then check the OS barrier result on this exact handle.
                stream.Flush();
                SafeFileHandle handle = stream.SafeFileHandle;
                if (windows)
                {
                    FlushWindowsHandle(handle, stream.Name);
                    return;
                }

                bool acquired = false;
                try
                {
                    handle.DangerousAddRef(ref acquired);
                    int descriptor = handle.DangerousGetHandle().ToInt32();
                    FlushUnixDescriptor(descriptor, stream.Name, mac, requireMacFullSync);
                }
                finally
                {
                    if (acquired)
                    {
                        handle.DangerousRelease();
                    }
                }
                return;
            }
            stream.Flush(flushToDisk: true);
        }

        private static DurableFileSync OpenLinux(string path)
        {
            IntPtr opened = OpenDirectory(path);
            if (opened == IntPtr.Zero)
            {
                throw NativeFailure("open", path, Marshal.GetLastWin32Error());
            }

            LinuxDirectoryHandle directory = new(opened);
            try
            {
                int descriptor = GetDirectoryDescriptor(opened);
                if (descriptor < 0)
                {
                    throw NativeFailure("open", path, Marshal.GetLastWin32Error());
                }

                return new DurableFileSync(path, directory, descriptor);
            }
            catch
            {
                directory.Dispose();
                throw;
            }
        }

        private static DurableFileSync OpenMac(string path)
        {
            int descriptor = OpenMacDirectoryEntry(path, MacOpenDirectoryNoFollowCloseOnExec);
            if (descriptor < 0)
            {
                throw NativeFailure("open", path, Marshal.GetLastWin32Error());
            }

            MacDirectoryHandle directory = new(descriptor);
            try
            {
                if (ReadMacMount(descriptor, out MacFilesystem filesystem) != 0)
                {
                    throw NativeFailure(
                        "identify the filesystem for",
                        path,
                        Marshal.GetLastWin32Error()
                    );
                }

                if (
                    (filesystem.Flags & MacLocalMount) == 0
                    || filesystem.TypeName != MacApfsTypeName
                    || filesystem.TypeNameTerminator != 0
                )
                {
                    throw new PlatformNotSupportedException(
                        $"Parent directory synchronization requires local APFS: '{path}'."
                    );
                }

                string ownershipKey = DurableFileOwnershipStream.GetArm64MacDirectoryOwnershipKey(
                    descriptor,
                    path
                );
                return new DurableFileSync(path, directory, ownershipKey);
            }
            catch
            {
                directory.Dispose();
                throw;
            }
        }

        private static void FlushWindowsHandle(SafeFileHandle handle, string path)
        {
            if (!FlushFileBuffers(handle))
            {
                throw NativeFailure("synchronize", path, Marshal.GetLastWin32Error());
            }
        }

        private static void FlushUnixDescriptor(
            int descriptor,
            string path,
            bool mac,
            bool requireMacFullSync = false
        )
        {
            if (mac)
            {
                while (FullSyncMac(descriptor, MacFullSync) != 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (
                        !requireMacFullSync
                        && error
                            is MacInvalidArgument
                                or MacInappropriateIoctl
                                or MacOperationUnsupported
                                or MacOperationNotSupportedOnSocket
                    )
                    {
                        // Some volumes accept fsync but do not support the Apple hardware flush.
                        while (SyncMac(descriptor) != 0)
                        {
                            error = Marshal.GetLastWin32Error();
                            if (error != Interrupted)
                            {
                                throw NativeFailure("synchronize", path, error);
                            }
                        }
                        return;
                    }

                    if (error != Interrupted)
                    {
                        throw NativeFailure("synchronize", path, error);
                    }
                }

                return;
            }

            while (SyncLinux(descriptor) != 0)
            {
                int error = Marshal.GetLastWin32Error();
                if (error != Interrupted)
                {
                    throw NativeFailure("synchronize", path, error);
                }
            }
        }

        private static DurableFileSync OpenWindows(string path)
        {
            if (GetDriveType(Path.GetPathRoot(path)) != FixedDrive)
            {
                throw new PlatformNotSupportedException(
                    "Parent directory synchronization requires a local fixed NTFS drive on Windows."
                );
            }

            SafeFileHandle handle = OpenWindowsEntry(
                DurableFile.GetWindowsNativePath(path),
                GenericWrite,
                FileShare.Read | FileShare.Write | FileShare.Delete,
                IntPtr.Zero,
                FileMode.Open,
                BackupSemantics,
                IntPtr.Zero
            );
            try
            {
                if (handle.IsInvalid)
                {
                    throw NativeFailure("open", path, Marshal.GetLastWin32Error());
                }

                StringBuilder filesystem = new(32);
                if (
                    !GetVolumeInformation(
                        handle,
                        IntPtr.Zero,
                        0,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        filesystem,
                        (uint)filesystem.Capacity
                    )
                )
                {
                    throw NativeFailure(
                        "identify the filesystem for",
                        path,
                        Marshal.GetLastWin32Error()
                    );
                }

                // Microsoft's file-system protocol, section 2.1.5.7, specifies a directory persistence effect on NTFS.
                if (
                    !string.Equals(
                        filesystem.ToString(),
                        "NTFS",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw new PlatformNotSupportedException(
                        $"Parent directory synchronization requires NTFS: '{path}'."
                    );
                }

                return new DurableFileSync(path, handle);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        private static IOException NativeFailure(string action, string path, int error)
        {
            return new IOException($"Could not {action} '{path}' (OS error {error}).");
        }

        [DllImport(MacLibrary, EntryPoint = "open", ExactSpelling = true, SetLastError = true)]
        private static extern int OpenMacDirectoryEntry(string path, int flags);

        [DllImport(MacLibrary, EntryPoint = "fstatfs", ExactSpelling = true, SetLastError = true)]
        private static extern int ReadMacMount(int descriptor, out MacFilesystem filesystem);

        [DllImport(MacLibrary, EntryPoint = "close", ExactSpelling = true)]
        private static extern int CloseMacDirectory(int descriptor);

        [DllImport("libc", EntryPoint = "opendir", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr OpenDirectory(string path);

        [DllImport("libc", EntryPoint = "dirfd", ExactSpelling = true, SetLastError = true)]
        private static extern int GetDirectoryDescriptor(IntPtr directory);

        [DllImport("libc", EntryPoint = "fsync", ExactSpelling = true, SetLastError = true)]
        private static extern int SyncLinux(int descriptor);

        [DllImport(
            "libSystem.B.dylib",
            EntryPoint = "fsync",
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern int SyncMac(int descriptor);

        [DllImport(
            "libSystem.B.dylib",
            EntryPoint = "fcntl",
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern int FullSyncMac(int descriptor, int command);

        [DllImport("libc", EntryPoint = "closedir", ExactSpelling = true)]
        private static extern int CloseDirectory(IntPtr directory);

        [DllImport(
            "kernel32.dll",
            EntryPoint = "GetDriveTypeW",
            CharSet = CharSet.Unicode,
            ExactSpelling = true
        )]
        private static extern uint GetDriveType(string root);

        [DllImport(
            "kernel32.dll",
            EntryPoint = "CreateFileW",
            CharSet = CharSet.Unicode,
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern SafeFileHandle OpenWindowsEntry(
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
            EntryPoint = "GetVolumeInformationByHandleW",
            CharSet = CharSet.Unicode,
            ExactSpelling = true,
            SetLastError = true
        )]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVolumeInformation(
            SafeFileHandle handle,
            IntPtr volume,
            uint volumeLength,
            IntPtr serial,
            IntPtr maxComponentLength,
            IntPtr flags,
            StringBuilder filesystem,
            uint filesystemLength
        );

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(
            SafeFileHandle handle,
            int informationClass,
            ref uint value,
            uint size
        );

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlushFileBuffers(SafeFileHandle handle);

        public void Dispose()
        {
            _windowsHandle?.Dispose();
            _linuxDirectory?.Dispose();
            _macDirectory?.Dispose();
        }

        internal void Flush()
        {
            if (_windowsHandle != null)
            {
                FlushWindowsHandle(_windowsHandle, _path);
            }
            else if (_macDirectory != null)
            {
                bool acquired = false;
                try
                {
                    _macDirectory.DangerousAddRef(ref acquired);
                    FlushUnixDescriptor(
                        _macDirectory.DangerousGetHandle().ToInt32(),
                        _path,
                        mac: true,
                        requireMacFullSync: true
                    );
                }
                finally
                {
                    if (acquired)
                    {
                        _macDirectory.DangerousRelease();
                    }
                }
            }
            else
            {
                bool acquired = false;
                try
                {
                    _linuxDirectory.DangerousAddRef(ref acquired);
                    FlushUnixDescriptor(_linuxDescriptor, _path, mac: false);
                }
                finally
                {
                    if (acquired)
                    {
                        _linuxDirectory.DangerousRelease();
                    }
                }
            }
        }

        internal Exception Delete(string path)
        {
            if (_windowsHandle == null)
            {
                File.Delete(path);
                return null;
            }

            using SafeFileHandle file = OpenWindowsEntry(
                DurableFile.GetWindowsNativePath(path),
                DeleteAccess,
                FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero,
                FileMode.Open,
                OpenReparsePoint,
                IntPtr.Zero
            );
            if (file.IsInvalid)
            {
                return new IOException(
                    $"Could not open '{path}' for deletion (OS error {Marshal.GetLastWin32Error()})."
                );
            }

            /*
                Remove the name when this handle closes, even if delete-sharing readers remain.
                The subsequent parent flush must see the unlink rather than a deferred deletion.
            */
            uint flags = DeleteWithPosixSemantics;
            if (!SetFileInformationByHandle(file, FileDispositionInfoEx, ref flags, sizeof(uint)))
            {
                return new IOException(
                    $"Could not unlink '{path}' (OS error {Marshal.GetLastWin32Error()})."
                );
            }

            return null;
        }
#else
        internal static DurableFileSync Open(string path)
        {
            throw DirectorySyncUnavailable();
        }

        internal static void FlushFileData(FileStream stream, bool requireMacFullSync = false)
        {
            stream.Flush(flushToDisk: true);
        }

        public void Dispose() { }

        internal void Flush()
        {
            throw DirectorySyncUnavailable();
        }

        internal Exception Delete(string path)
        {
            return DirectorySyncUnavailable();
        }
#endif

        private static PlatformNotSupportedException DirectorySyncUnavailable()
        {
            return new PlatformNotSupportedException(
                "Parent directory synchronization is supported on Linux and local Windows NTFS."
            );
        }

#if UNITY_EDITOR || UNITY_STANDALONE || !UNITY_5_3_OR_NEWER
        // Darwin's ARM64 struct statfs from sys/mount.h.
        [StructLayout(LayoutKind.Explicit, Size = 2168)]
        private struct MacFilesystem
        {
            [FieldOffset(64)]
            internal uint Flags;

            [FieldOffset(72)]
            internal uint TypeName;

            [FieldOffset(76)]
            internal byte TypeNameTerminator;
        }

        private sealed class MacDirectoryHandle : SafeHandleMinusOneIsInvalid
        {
            internal MacDirectoryHandle(int descriptor)
                : base(ownsHandle: true)
            {
                SetHandle(new IntPtr(descriptor));
            }

            protected override bool ReleaseHandle()
            {
                return CloseMacDirectory(handle.ToInt32()) == 0;
            }
        }

        private sealed class LinuxDirectoryHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            internal LinuxDirectoryHandle(IntPtr directory)
                : base(ownsHandle: true)
            {
                SetHandle(directory);
            }

            protected override bool ReleaseHandle()
            {
                return CloseDirectory(handle) == 0;
            }
        }
#endif
    }
}
