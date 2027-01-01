// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_EDITOR || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || !UNITY_5_3_OR_NEWER
#define DURABLE_FILE_DESKTOP_OWNERSHIP
#endif
#if ENABLE_IL2CPP && !UNITY_EDITOR && (UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX)
#define DURABLE_FILE_NATIVE_UNIX_HANDLES
#endif

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;
#if DURABLE_FILE_NATIVE_UNIX_HANDLES
    using Microsoft.Win32.SafeHandles;
#endif

    internal sealed class DurableFileOwnershipStream : FileStream
    {
#if DURABLE_FILE_DESKTOP_OWNERSHIP
        private const int LockExclusive = 2;
        private const int LockNonBlocking = 4;
        private const int FileNotFound = 2;
        private const int NotDirectory = 20;
        private const int LinuxCurrentDirectory = -100;
        private const int LinuxNonblockingCloseOnExec = 0x80800;
        private const int MacNonblockingCloseOnExec = 0x1000004;
        private const string MacLibrary = "libSystem.B.dylib";
        private const int FileTypeMask = 0xf000;
        private const int RegularFile = 0x8000;
        private const uint LinuxStatType = 1;
        private const int LinuxEmptyPath = 0x1000;
        private const int LinuxSymlinkNoFollow = 0x100;
        private const uint LinuxStatInode = 0x100;
        private const int LinuxOperationNotPermitted = 1;
        private const int LinuxOperationUnavailable = 38;
        private const int LinuxX64StatVersion = 1;

#if DURABLE_FILE_NATIVE_UNIX_HANDLES
        private const int WriteOnly = 1;
        private const int ReadWrite = 2;
        private const int LinuxCreate = 0x40;
        private const int LinuxExclusive = 0x80;
        private const int LinuxNoFollow = 0x20000;
        private const int LinuxNameTooLong = 36;
        private const int MacCreate = 0x200;
        private const int MacExclusive = 0x800;
        private const int MacNoFollow = 0x100;
        private const int MacNameTooLong = 63;
        private const ushort OwnerReadWrite = 0x180;
        private const ushort DefaultFilePermissions = 0x1B6;
        private const int MacModeProperty = 4;

        /// <summary>Gets the original file path.</summary>
        public override string Name { get; }

        private readonly UnixFileHandle _nativeFile;
#endif
        private bool _ownsName;
#endif

#if DURABLE_FILE_NATIVE_UNIX_HANDLES
        private DurableFileOwnershipStream(
            string path,
            UnixFileHandle nativeFile,
            string pinnedPath,
            FileMode mode,
            FileAccess access,
            FileShare share,
            int bufferSize,
            bool useAsync
        )
            : base(pinnedPath, mode, access, share, bufferSize, useAsync)
        {
            Name = path;
            _nativeFile = nativeFile;
        }
#else
        private DurableFileOwnershipStream(string lockPath, FileMode mode)
            : base(
                lockPath,
                mode,
                FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1
            ) { }
#endif

        internal static FileStream Acquire(string lockPath)
        {
#if DURABLE_FILE_DESKTOP_OWNERSHIP
            bool isMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            if (isMac || RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                return AcquireUnix(lockPath, isMac);
            }
#endif
            // A valid Windows destination can need an extended path for the longer lock name.
            lockPath = DurableFile.GetWindowsNativePath(lockPath);
            try
            {
                return new FileStream(
                    lockPath,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.Read,
                    bufferSize: 1,
                    FileOptions.DeleteOnClose
                );
            }
            catch (IOException) when (File.Exists(lockPath))
            {
                RejectLockReparsePoint(lockPath);
                /*
                    An existing entry can hold an older writer, a stale lock, or unrelated data.
                    A handle that did not create the entry must never delete it on close.
                */
                FileStream existing = new(
                    lockPath,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.Read,
                    bufferSize: 1
                );
                try
                {
                    RequireEmptyLock(existing, lockPath);
                    return existing;
                }
                catch
                {
                    existing.Dispose();
                    throw;
                }
            }
        }

        internal static FileStream OpenWriter(
            string path,
            FileMode mode,
            int bufferSize,
            bool useAsync
        )
        {
            FileShare share = mode == FileMode.Append ? FileShare.Read : FileShare.None;
#if DURABLE_FILE_NATIVE_UNIX_HANDLES
            return OpenUnixWriter(path, mode, share, bufferSize, useAsync);
#else
            return new FileStream(path, mode, FileAccess.Write, share, bufferSize, useAsync);
#endif
        }

        internal static SafeHandle GetUnixHandle(FileStream stream)
        {
#if DURABLE_FILE_NATIVE_UNIX_HANDLES
            return ((DurableFileOwnershipStream)stream)._nativeFile;
#else
            return stream.SafeFileHandle;
#endif
        }

        internal static FileStream OpenRegularSource(
            string path,
            int bufferSize,
            bool useAsync,
            bool allowReplacement = false
        )
        {
#if DURABLE_FILE_DESKTOP_OWNERSHIP
            bool mac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            if (mac || RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                return OpenUnixRegularSource(path, bufferSize, useAsync, mac);
            }
#endif
            return new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                allowReplacement && RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                    ? FileShare.Read | FileShare.Delete
                    : FileShare.Read,
                bufferSize,
                useAsync
            );
        }

        internal static (ulong Volume, ulong High, ulong Low) GetDirectoryOwnershipKey(
            int descriptor,
            string path,
            bool mac
        )
        {
#if DURABLE_FILE_DESKTOP_OWNERSHIP
            if (mac)
            {
                if (StatMacDescriptor(descriptor, out MacFileIdentity identity) != 0)
                {
                    throw MetadataError(path, Marshal.GetLastWin32Error());
                }
                return (unchecked((uint)identity.Device), 0, identity.Inode);
            }

            if (!TryReadLinuxIdentity(descriptor, path, out LinuxFileIdentity opened))
            {
                LegacyLinuxFileIdentity legacy = ReadLegacyLinuxIdentity(descriptor, path);
                return (legacy.Device, 0, legacy.Inode);
            }

            if ((opened.Mask & LinuxStatInode) == 0)
            {
                throw new IOException($"No inode for directory '{path}'.");
            }
            return (((ulong)opened.DeviceMajor << 32) | opened.DeviceMinor, 0, opened.Inode);
#else
            throw new PlatformNotSupportedException(
                "Unix directory identity requires a desktop runtime."
            );
#endif
        }

        private static void RejectLockReparsePoint(string lockPath)
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(lockPath);
            }
            catch (FileNotFoundException)
            {
                return;
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException(
                    $"The writer lock path is a symbolic link or reparse point: '{lockPath}'."
                );
            }
        }

        private static void RequireEmptyLock(FileStream stream, string lockPath)
        {
            if (stream.Length != 0)
            {
                throw new IOException($"The writer lock path contains data: '{lockPath}'.");
            }
        }

#if DURABLE_FILE_DESKTOP_OWNERSHIP
        private static FileStream OpenUnixRegularSource(
            string path,
            int bufferSize,
            bool useAsync,
            bool mac
        )
        {
            int descriptor = mac
                ? OpenSourceMac(path, MacNonblockingCloseOnExec)
                : OpenSourceLinux(path, LinuxNonblockingCloseOnExec);
            if (descriptor < 0)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == FileNotFound)
                {
                    throw new FileNotFoundException("The source file does not exist.", path);
                }
                if (error == NotDirectory)
                {
                    throw new DirectoryNotFoundException(
                        $"A parent of '{path}' is not a directory."
                    );
                }
                throw new IOException($"Could not open '{path}' (OS error {error}).");
            }

            try
            {
                if (RegularFile != (UnixFileType(descriptor, path, mac) & FileTypeMask))
                {
                    throw new IOException($"The source must be a regular file: '{path}'.");
                }

                /*
                    Mono only registers handles it opens itself. Reopen the pinned file to keep
                    managed sharing checks without reopening a pathname that could now be a pipe.
                */
                string pinnedPath = GetDescriptorPath(descriptor, mac);
                return new FileStream(
                    pinnedPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    bufferSize,
                    useAsync
                );
            }
            catch (IOException failure)
                when (failure is FileNotFoundException or DirectoryNotFoundException)
            {
                throw ReopenError(path, failure);
            }
            finally
            {
                if (mac)
                {
                    CloseMac(descriptor);
                }
                else
                {
                    CloseLinux(descriptor);
                }
            }
        }

        private static IOException ReopenError(string path, Exception failure)
        {
            // A missing descriptor path says nothing about the original file or its parent.
            return new IOException($"Could not reopen the file descriptor for '{path}'.", failure);
        }

        private static string GetDescriptorPath(int descriptor, bool mac)
        {
            string root = mac ? "/dev/fd/" : "/proc/self/fd/";
            return root + descriptor.ToString(CultureInfo.InvariantCulture);
        }

#if DURABLE_FILE_NATIVE_UNIX_HANDLES
        /*
            IL2CPP represents a managed file handle with an opaque pointer. Own the descriptor
            used by flock and fsync, then open that exact file for managed sharing and async I/O.
        */
        private static DurableFileOwnershipStream OpenUnixWriter(
            string path,
            FileMode mode,
            FileShare share,
            int bufferSize,
            bool useAsync
        )
        {
            bool mac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            bool ownership = mode == FileMode.OpenOrCreate;
            UnixFileHandle handle = new(path, mode, mac);
            int descriptor = handle.DangerousGetHandle().ToInt32();
            try
            {
                int type = UnixFileType(descriptor, path, mac);
                if ((type & FileTypeMask) != RegularFile)
                {
                    throw new IOException($"The writer requires a regular file: '{path}'.");
                }
                string pinned = GetDescriptorPath(descriptor, mac);
                FileMode openMode = mode == FileMode.Append ? FileMode.Append : FileMode.Open;
                FileAccess access = ownership ? FileAccess.ReadWrite : FileAccess.Write;
                return new DurableFileOwnershipStream(
                    path,
                    handle,
                    pinned,
                    openMode,
                    access,
                    share,
                    bufferSize,
                    useAsync
                );
            }
            catch (Exception failure)
            {
                if (mode == FileMode.CreateNew)
                {
                    DiscardOwnedName(descriptor, path, mac);
                }
                handle.Dispose();
                if (failure is FileNotFoundException or DirectoryNotFoundException)
                {
                    throw ReopenError(path, failure);
                }
                throw;
            }
        }

        private static int OpenUnixDescriptor(string path, FileMode mode, bool mac)
        {
            bool ownership = mode == FileMode.OpenOrCreate;
            int flags = mac
                ? MacNonblockingCloseOnExec | MacCreate
                : LinuxNonblockingCloseOnExec | LinuxCreate;
            flags |= ownership ? ReadWrite : WriteOnly;
            if (ownership)
            {
                flags |= mac ? MacNoFollow : LinuxNoFollow;
            }
            if (mode == FileMode.CreateNew)
            {
                flags |= mac ? MacExclusive : LinuxExclusive;
            }
            ushort permissions = ownership ? OwnerReadWrite : DefaultFilePermissions;
            IntPtr settings = IntPtr.Zero;
            try
            {
                if (mac)
                {
                    // Use a fixed signature. Darwin ARM64 passes open's variadic mode on the stack.
                    settings = CreateMacFileSettings();
                    if (
                        settings == IntPtr.Zero
                        || SetMacFileMode(settings, MacModeProperty, ref permissions) != 0
                    )
                    {
                        int error = Marshal.GetLastWin32Error();
                        throw new IOException(
                            $"Could not set permissions for '{path}' (OS error {error})."
                        );
                    }
                }
                int descriptor = mac
                    ? OpenWriterMac(path, flags, settings)
                    : OpenWriterLinux(path, flags, permissions);
                if (0 <= descriptor)
                {
                    return descriptor;
                }
                int openError = Marshal.GetLastWin32Error();
                if (openError == (mac ? MacNameTooLong : LinuxNameTooLong))
                {
                    // Initialization can still publish exclusively with a compact stage name.
                    throw new PathTooLongException($"The file path is too long: '{path}'.");
                }
                if (openError == FileNotFound || openError == NotDirectory)
                {
                    throw new DirectoryNotFoundException($"Cannot open parent of '{path}'.");
                }
                throw new IOException($"Could not open '{path}' (OS error {openError}).");
            }
            finally
            {
                if (settings != IntPtr.Zero)
                {
                    FreeMacFileSettings(settings);
                }
            }
        }

        private static void DiscardOwnedName(int descriptor, string path, bool mac)
        {
            try
            {
                if (MatchesIdentity(descriptor, path, mac))
                {
                    DurableFile.DiscardStagedFile(path);
                }
            }
            catch (Exception)
            {
                // Cleanup must preserve unverified entries and the original failure.
            }
        }

        [DllImport("libc", EntryPoint = "open", ExactSpelling = true, SetLastError = true)]
        private static extern int OpenWriterLinux(string path, int flags, int permissions);

        [DllImport(MacLibrary, EntryPoint = "openx_np", ExactSpelling = true, SetLastError = true)]
        private static extern int OpenWriterMac(string path, int flags, IntPtr settings);

        [DllImport(
            MacLibrary,
            EntryPoint = "filesec_init",
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern IntPtr CreateMacFileSettings();

        [DllImport(
            MacLibrary,
            EntryPoint = "filesec_set_property",
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern int SetMacFileMode(
            IntPtr settings,
            int property,
            ref ushort permissions
        );

        [DllImport(MacLibrary, EntryPoint = "filesec_free", ExactSpelling = true)]
        private static extern void FreeMacFileSettings(IntPtr settings);
#endif

        private static int UnixFileType(int descriptor, string path, bool mac)
        {
            if (mac)
            {
                MacFileIdentity identity;
                int result =
                    RuntimeInformation.ProcessArchitecture == Architecture.X64
                        ? StatIntelMacDescriptor(descriptor, out identity)
                        : StatMacDescriptor(descriptor, out identity);
                if (result == 0)
                {
                    return identity.Mode;
                }
                throw MetadataError(path, Marshal.GetLastWin32Error());
            }

            bool x64 = RuntimeInformation.ProcessArchitecture == Architecture.X64;
            try
            {
                if (
                    StatLinux(
                        descriptor,
                        string.Empty,
                        LinuxEmptyPath,
                        LinuxStatType,
                        out LinuxFileIdentity identity
                    ) == 0
                )
                {
                    return (identity.Mask & LinuxStatType) != 0 ? identity.Mode : 0;
                }

                int error = Marshal.GetLastWin32Error();
                if (
                    !x64
                    || (error is not LinuxOperationUnavailable and not LinuxOperationNotPermitted)
                )
                {
                    throw MetadataError(path, error);
                }
            }
            catch (EntryPointNotFoundException) when (x64) { }

            if (
                StatLegacyLinuxDescriptor(
                    LinuxX64StatVersion,
                    descriptor,
                    out LegacyLinuxFileIdentity legacy
                ) != 0
            )
            {
                throw MetadataError(path, Marshal.GetLastWin32Error());
            }

            return (int)legacy.Mode;
        }

        [DllImport("libc", EntryPoint = "open", ExactSpelling = true, SetLastError = true)]
        private static extern int OpenSourceLinux(string path, int flags);

        [DllImport(MacLibrary, EntryPoint = "open", ExactSpelling = true, SetLastError = true)]
        private static extern int OpenSourceMac(string path, int flags);

        [DllImport("libc", EntryPoint = "close", ExactSpelling = true)]
        private static extern int CloseLinux(int descriptor);

        [DllImport(MacLibrary, EntryPoint = "close", ExactSpelling = true)]
        private static extern int CloseMac(int descriptor);

        private static FileStream AcquireUnix(string lockPath, bool isMac)
        {
#if DURABLE_FILE_NATIVE_UNIX_HANDLES
            DurableFileOwnershipStream stream = OpenUnixWriter(
                lockPath,
                FileMode.OpenOrCreate,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1,
                useAsync: false
            );
#else
            DurableFileOwnershipStream stream;
            bool created;
            try
            {
                stream = new DurableFileOwnershipStream(lockPath, FileMode.CreateNew);
                created = true;
            }
            catch (IOException) when (File.Exists(lockPath))
            {
                RejectLockReparsePoint(lockPath);
                stream = new DurableFileOwnershipStream(lockPath, FileMode.Open);
                created = false;
            }
#endif

            try
            {
                SafeHandle handle = GetUnixHandle(stream);
                int descriptor = handle.DangerousGetHandle().ToInt32();
                int operation = LockExclusive | LockNonBlocking;
                int result;
                if (isMac)
                {
                    result = LockMac(descriptor, operation);
                }
                else
                {
                    result = LockLinux(descriptor, operation);
                }

                if (result != 0)
                {
                    int nativeError = Marshal.GetLastWin32Error();
                    throw new IOException(
                        $"Could not acquire writer ownership at '{lockPath}' (OS error {nativeError})."
                    );
                }

                bool matches = MatchesIdentity(descriptor, lockPath, isMac);
                if (!matches)
                {
                    throw new IOException(
                        $"Writer ownership changed at '{lockPath}'. Retry the operation."
                    );
                }
#if DURABLE_FILE_NATIVE_UNIX_HANDLES
                RequireEmptyLock(stream, lockPath);
#else
                if (!created)
                {
                    RequireEmptyLock(stream, lockPath);
                }
#endif
                stream._ownsName = true;
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        private static bool TryReadLinuxIdentity(
            int descriptor,
            string lockPath,
            out LinuxFileIdentity opened
        )
        {
            try
            {
                int result = StatLinux(
                    descriptor,
                    string.Empty,
                    LinuxEmptyPath,
                    LinuxStatInode,
                    out opened
                );
                if (result != 0)
                {
                    int nativeError = Marshal.GetLastWin32Error();
                    if (
                        RuntimeInformation.ProcessArchitecture == Architecture.X64
                        && nativeError is LinuxOperationNotPermitted or LinuxOperationUnavailable
                    )
                    {
                        return false;
                    }
                    throw MetadataError(lockPath, nativeError);
                }
                return true;
            }
            catch (EntryPointNotFoundException)
                when (RuntimeInformation.ProcessArchitecture == Architecture.X64)
            {
                opened = default;
                return false;
            }
        }

        private static bool MatchesIdentity(int descriptor, string path, bool mac)
        {
            return mac
                ? MatchesMacIdentity(descriptor, path)
                : MatchesLinuxIdentity(descriptor, path);
        }

        private static bool MatchesLinuxIdentity(int descriptor, string lockPath)
        {
            if (!TryReadLinuxIdentity(descriptor, lockPath, out LinuxFileIdentity opened))
            {
                return MatchesLegacyLinuxIdentity(descriptor, lockPath);
            }

            if (
                StatLinux(
                    LinuxCurrentDirectory,
                    lockPath,
                    LinuxSymlinkNoFollow,
                    LinuxStatInode,
                    out LinuxFileIdentity named
                ) != 0
            )
            {
                int nativeError = Marshal.GetLastWin32Error();
                throw MetadataError(lockPath, nativeError);
            }

            return (opened.Mask & LinuxStatInode) != 0
                && (named.Mask & LinuxStatInode) != 0
                && opened.Inode == named.Inode
                && opened.DeviceMajor == named.DeviceMajor
                && opened.DeviceMinor == named.DeviceMinor;
        }

        private static LegacyLinuxFileIdentity ReadLegacyLinuxIdentity(
            int descriptor,
            string lockPath
        )
        {
            int descriptorResult = StatLegacyLinuxDescriptor(
                LinuxX64StatVersion,
                descriptor,
                out LegacyLinuxFileIdentity opened
            );
            if (descriptorResult != 0)
            {
                int nativeError = Marshal.GetLastWin32Error();
                throw MetadataError(lockPath, nativeError);
            }

            return opened;
        }

        private static bool MatchesLegacyLinuxIdentity(int descriptor, string lockPath)
        {
            LegacyLinuxFileIdentity opened = ReadLegacyLinuxIdentity(descriptor, lockPath);
            int pathResult = StatLegacyLinuxPath(
                LinuxX64StatVersion,
                lockPath,
                out LegacyLinuxFileIdentity named
            );
            if (pathResult != 0)
            {
                int nativeError = Marshal.GetLastWin32Error();
                throw MetadataError(lockPath, nativeError);
            }
            return opened.Device == named.Device && opened.Inode == named.Inode;
        }

        private static bool MatchesMacIdentity(int descriptor, string lockPath)
        {
            MacFileIdentity opened;
            MacFileIdentity named;
            if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
            {
                if (
                    StatIntelMacDescriptor(descriptor, out opened) != 0
                    || StatIntelMacPath(lockPath, out named) != 0
                )
                {
                    int nativeError = Marshal.GetLastWin32Error();
                    throw MetadataError(lockPath, nativeError);
                }
            }
            else if (
                StatMacDescriptor(descriptor, out opened) != 0
                || StatMacPath(lockPath, out named) != 0
            )
            {
                int nativeError = Marshal.GetLastWin32Error();
                throw MetadataError(lockPath, nativeError);
            }

            return opened.Device == named.Device && opened.Inode == named.Inode;
        }

        private static IOException MetadataError(string path, int nativeError)
        {
            return new IOException(
                $"Could not inspect filesystem metadata for '{path}' (OS error {nativeError})."
            );
        }

        [DllImport("libc", EntryPoint = "flock", ExactSpelling = true, SetLastError = true)]
        private static extern int LockLinux(int descriptor, int operation);

        [DllImport(MacLibrary, EntryPoint = "flock", ExactSpelling = true, SetLastError = true)]
        private static extern int LockMac(int descriptor, int operation);

        [DllImport("libc", EntryPoint = "statx", ExactSpelling = true, SetLastError = true)]
        private static extern int StatLinux(
            int directory,
            string path,
            int flags,
            uint mask,
            out LinuxFileIdentity identity
        );

        [DllImport("libc", EntryPoint = "__fxstat", ExactSpelling = true, SetLastError = true)]
        private static extern int StatLegacyLinuxDescriptor(
            int version,
            int descriptor,
            out LegacyLinuxFileIdentity identity
        );

        [DllImport("libc", EntryPoint = "__lxstat", ExactSpelling = true, SetLastError = true)]
        private static extern int StatLegacyLinuxPath(
            int version,
            string path,
            out LegacyLinuxFileIdentity identity
        );

        [DllImport(
            MacLibrary,
            EntryPoint = "fstat$INODE64",
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern int StatIntelMacDescriptor(
            int descriptor,
            out MacFileIdentity identity
        );

        [DllImport(
            MacLibrary,
            EntryPoint = "lstat$INODE64",
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern int StatIntelMacPath(string path, out MacFileIdentity identity);

        [DllImport(MacLibrary, EntryPoint = "fstat", ExactSpelling = true, SetLastError = true)]
        private static extern int StatMacDescriptor(int descriptor, out MacFileIdentity identity);

        [DllImport(MacLibrary, EntryPoint = "lstat", ExactSpelling = true, SetLastError = true)]
        private static extern int StatMacPath(string path, out MacFileIdentity identity);

        protected override void Dispose(bool disposing)
        {
            if (disposing && _ownsName)
            {
                // Unlink under ownership. An opener paused before flock will then fail the identity check.
                _ownsName = false;
#if DURABLE_FILE_NATIVE_UNIX_HANDLES
                int descriptor = _nativeFile.DangerousGetHandle().ToInt32();
                DiscardOwnedName(descriptor, Name, _nativeFile.IsMac);
#else
                DurableFile.DiscardStagedFile(Name);
#endif
            }

#if DURABLE_FILE_NATIVE_UNIX_HANDLES
            try
            {
                base.Dispose(disposing);
            }
            finally
            {
                if (disposing)
                {
                    _nativeFile?.Dispose();
                }
            }
#else
            base.Dispose(disposing);
#endif
        }

#if DURABLE_FILE_NATIVE_UNIX_HANDLES
        private sealed class UnixFileHandle : SafeHandleMinusOneIsInvalid
        {
            internal bool IsMac { get; }

            internal UnixFileHandle(string path, FileMode mode, bool mac)
                : base(ownsHandle: true)
            {
                IsMac = mac;
                int descriptor = OpenUnixDescriptor(path, mode, mac);
                SetHandle(new IntPtr(descriptor));
            }

            protected override bool ReleaseHandle()
            {
                int descriptor = handle.ToInt32();
                return (IsMac ? CloseMac(descriptor) : CloseLinux(descriptor)) == 0;
            }
        }
#endif

        [StructLayout(LayoutKind.Explicit, Size = 256)]
        private struct LinuxFileIdentity
        {
            [FieldOffset(0)]
            internal uint Mask;

            [FieldOffset(28)]
            internal ushort Mode;

            [FieldOffset(32)]
            internal ulong Inode;

            [FieldOffset(136)]
            internal uint DeviceMajor;

            [FieldOffset(140)]
            internal uint DeviceMinor;
        }

        [StructLayout(LayoutKind.Explicit, Size = 144)]
        private struct LegacyLinuxFileIdentity
        {
            [FieldOffset(0)]
            internal ulong Device;

            [FieldOffset(8)]
            internal ulong Inode;

            [FieldOffset(24)]
            internal uint Mode;
        }

        [StructLayout(LayoutKind.Explicit, Size = 144)]
        private struct MacFileIdentity
        {
            [FieldOffset(0)]
            internal int Device;

            [FieldOffset(4)]
            internal ushort Mode;

            [FieldOffset(8)]
            internal ulong Inode;
        }
#endif
    }
}
