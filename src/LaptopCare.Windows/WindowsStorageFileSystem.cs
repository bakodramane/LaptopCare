using System.ComponentModel;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Storage;
using Microsoft.Win32.SafeHandles;

namespace LaptopCare.Windows;

/// <summary>
/// Read-only Windows file-system adapter. Enumeration uses cached find data only,
/// so reparse points and offline/cloud placeholders are classified without being
/// opened or hydrated. File identity and allocation come from the opened handle.
/// </summary>
public sealed class WindowsStorageFileSystem : IStorageFileSystem
{
    private const int FileAttributeRecallOnOpen = 0x00040000;
    private const int FileAttributeRecallOnDataAccess = 0x00400000;
    private const uint InvalidFileAttributes = 0xFFFFFFFF;
    private const uint FileReadAttributes = 0x80;
    private const uint FileShareReadWriteDelete = 0x7;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;

    public StorageRootProbe InspectRoot(string normalizedPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!WindowsPath.TryNormalizeLocalPath(normalizedPath, out var normalized))
        {
            return new StorageRootProbe(false, false, StorageLocationKind.Missing, false, false, true);
        }

        StorageLocationKind kind;
        try
        {
            var drive = new DriveInfo(WindowsPath.GetDriveRoot(normalized));
            kind = drive.DriveType switch
            {
                DriveType.Fixed => StorageLocationKind.FixedDrive,
                DriveType.Network => StorageLocationKind.Network,
                DriveType.Removable => StorageLocationKind.Removable,
                _ => StorageLocationKind.Other,
            };
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            kind = StorageLocationKind.Missing;
        }

        uint rawAttributes;
        try
        {
            rawAttributes = GetFileAttributesW(WindowsPath.ToExtendedPath(normalized));
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return new StorageRootProbe(false, false, StorageLocationKind.Missing, false, false, true);
        }

        if (rawAttributes == InvalidFileAttributes)
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorAccessDenied)
            {
                throw new UnauthorizedAccessException();
            }

            if (error is ErrorFileNotFound or ErrorPathNotFound)
            {
                return new StorageRootProbe(false, false, kind, false, false, WindowsStoragePaths.IsProtectedLocation(normalized));
            }

            throw new IOException("The folder attributes could not be read.", new Win32Exception(error));
        }

        var attributes = (FileAttributes)rawAttributes;
        return new StorageRootProbe(
            Exists: true,
            IsDirectory: (rawAttributes & (uint)FileAttributes.Directory) != 0,
            LocationKind: kind,
            IsReparsePoint: (rawAttributes & (uint)FileAttributes.ReparsePoint) != 0,
            IsOfflinePlaceholder: IsOfflinePlaceholderAttributes(attributes),
            IsProtectedLocation: WindowsStoragePaths.IsProtectedLocation(normalized));
    }

    public IEnumerable<StorageEntry> Enumerate(string normalizedDirectory, CancellationToken cancellationToken)
    {
        if (!WindowsPath.TryNormalizeLocalPath(normalizedDirectory, out var normalized))
        {
            throw new IOException("The directory path is not valid.");
        }

        var extended = WindowsPath.ToExtendedPath(normalized);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = false,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
            MatchType = MatchType.Simple,
        };

        var enumerable = new FileSystemEnumerable<StorageEntry>(
            extended,
            (ref FileSystemEntry entry) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fullPath = WindowsPath.StripExtendedPrefix(entry.ToFullPath());
                var attributes = entry.Attributes;
                var isDirectory = (attributes & FileAttributes.Directory) != 0;
                return new StorageEntry(
                    fullPath,
                    entry.FileName.ToString(),
                    isDirectory ? StorageEntryKind.Directory : StorageEntryKind.File,
                    IsReparsePointAttributes(attributes),
                    IsOfflinePlaceholderAttributes(attributes),
                    isDirectory ? null : entry.Length,
                    isDirectory ? null : entry.LastWriteTimeUtc);
            },
            options);

        foreach (var entry in enumerable)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return entry;
        }
    }

    public StorageFileMetadata ReadFileMetadata(StorageEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!WindowsPath.TryNormalizeLocalPath(entry.FullPath, out var normalized))
        {
            throw new IOException("The file path is not valid.");
        }

        var extended = WindowsPath.ToExtendedPath(normalized);
        using var handle = CreateFileW(
            extended,
            FileReadAttributes,
            FileShareReadWriteDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            ThrowForLastError();
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!GetFileInformationByHandleExStandard(
                handle,
                FileInfoByHandleClass.FileStandardInfo,
                out var standardInfo,
                (uint)Marshal.SizeOf<FileStandardInfo>()))
        {
            ThrowForLastError();
        }

        if (!GetFileInformationByHandle(handle, out var basicInfo))
        {
            ThrowForLastError();
        }

        var logicalBytes = standardInfo.EndOfFile;
        var allocatedBytes = standardInfo.AllocationSize >= 0 ? standardInfo.AllocationSize : (long?)null;
        var fileTime = ((long)basicInfo.LastWriteTime.HighDateTime << 32) | basicInfo.LastWriteTime.LowDateTime;
        if (fileTime < 0)
        {
            throw new IOException("The file timestamp is not valid.");
        }

        var lastModifiedUtc = new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime), TimeSpan.Zero);

        if (entry.SizeHint is { } sizeHint && sizeHint != logicalBytes)
        {
            throw new StorageFileChangedException();
        }

        if (entry.LastWriteTimeHintUtc is { } timeHint && timeHint != lastModifiedUtc)
        {
            throw new StorageFileChangedException();
        }

        FileIdentity? identity = null;
        if (GetFileInformationByHandleExIdInfo(
                handle,
                FileInfoByHandleClass.FileIdInfo,
                out var idInfo,
                (uint)Marshal.SizeOf<FileIdInfo>()))
        {
            identity = new FileIdentity(idInfo.VolumeSerialNumber, idInfo.FileIdHigh, idInfo.FileIdLow);
        }
        else
        {
            var fileIndex = ((ulong)basicInfo.FileIndexHigh << 32) | basicInfo.FileIndexLow;
            identity = new FileIdentity(basicInfo.VolumeSerialNumber, 0, fileIndex);
        }

        return new StorageFileMetadata(logicalBytes, allocatedBytes, lastModifiedUtc, identity);
    }

    public bool IsProtectedLocation(string normalizedPath) =>
        WindowsStoragePaths.IsProtectedLocation(normalizedPath);

    internal static bool IsReparsePointAttributes(FileAttributes attributes) =>
        (attributes & FileAttributes.ReparsePoint) != 0;

    internal static bool IsOfflinePlaceholderAttributes(FileAttributes attributes)
    {
        if ((attributes & FileAttributes.Offline) != 0)
        {
            return true;
        }

        var raw = (int)attributes;
        return (raw & (FileAttributeRecallOnOpen | FileAttributeRecallOnDataAccess)) != 0;
    }

    internal static uint GetFileAttributes(string normalizedPath)
    {
        var raw = GetFileAttributesW(WindowsPath.ToExtendedPath(normalizedPath));
        if (raw == InvalidFileAttributes)
        {
            var error = Marshal.GetLastWin32Error();
            throw new Win32Exception(error);
        }

        return raw;
    }

    private static void ThrowForLastError()
    {
        var error = Marshal.GetLastWin32Error();
        switch (error)
        {
            case ErrorFileNotFound:
            case ErrorPathNotFound:
                throw new FileNotFoundException("The file disappeared during scanning.");
            case ErrorAccessDenied:
                throw new UnauthorizedAccessException();
            default:
                throw new IOException("The file metadata could not be read.", new Win32Exception(error));
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFileAttributesW(string lpFileName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleExStandard(
        SafeFileHandle hFile,
        FileInfoByHandleClass fileInformationClass,
        out FileStandardInfo fileInformation,
        uint dwBufferSize);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleExIdInfo(
        SafeFileHandle hFile,
        FileInfoByHandleClass fileInformationClass,
        out FileIdInfo fileInformation,
        uint dwBufferSize);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(
        SafeFileHandle hFile,
        out ByHandleFileInformation fileInformation);


    private enum FileInfoByHandleClass
    {
        FileStandardInfo = 1,
        FileIdInfo = 18,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInfo
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public FileTime CreationTime;
        public FileTime LastAccessTime;
        public FileTime LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }
}
