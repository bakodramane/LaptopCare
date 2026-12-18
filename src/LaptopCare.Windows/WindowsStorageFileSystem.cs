using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Storage;
using Microsoft.Win32.SafeHandles;

namespace LaptopCare.Windows;

/// <summary>
/// Read-only Windows file-system adapter. Validation opens each path component
/// without following reparse points, enumeration runs on a validated directory
/// handle, and metadata comes from a validated file handle. Reparse points and
/// offline/cloud placeholders are classified without opening or hydrating them.
/// </summary>
public sealed class WindowsStorageFileSystem : IStorageFileSystem, IStorageContentReader
{
    private const int FileAttributeRecallOnOpen = 0x00040000;
    private const int FileAttributeRecallOnDataAccess = 0x00400000;
    private const int FileIdBothDirectoryInfoHeaderSize = 104;
    private const uint FileListDirectory = 0x1;
    private const uint FileReadData = 0x1;
    private const uint FileReadAttributes = 0x80;
    private const uint Synchronize = 0x00100000;
    private const uint FileShareRead = 0x1;
    private const uint FileShareReadWrite = 0x3;
    private const uint FileShareReadWriteDelete = 0x7;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagSequentialScan = 0x08000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileFlagOpenNoRecall = 0x00100000;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;
    private const int ErrorNoMoreFiles = 18;

    public StorageRootProbe InspectRoot(string normalizedPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!WindowsPath.TryNormalizeLocalPath(normalizedPath, out var normalized))
        {
            return new StorageRootProbe(false, false, StorageLocationKind.Missing, false, false, true);
        }

        var kind = GetLocationKind(normalized);
        var isProtected = WindowsStoragePaths.IsProtectedLocation(normalized);
        if (kind != StorageLocationKind.FixedDrive)
        {
            return new StorageRootProbe(false, false, kind, false, false, isProtected);
        }

        var segments = normalized[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = WindowsPath.GetDriveRoot(normalized);

        for (var index = -1; index < segments.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index >= 0)
            {
                current = WindowsPath.Combine(current, segments[index]);
            }

            using var handle = TryOpenPathHandle(current, FileReadAttributes, FileShareReadWriteDelete, out var error);
            if (handle is null)
            {
                if (error == ErrorAccessDenied)
                {
                    throw new UnauthorizedAccessException();
                }

                if (error is ErrorFileNotFound or ErrorPathNotFound)
                {
                    return new StorageRootProbe(false, false, kind, false, false, isProtected);
                }

                throw new IOException("The folder path could not be opened safely.", new Win32Exception(error));
            }

            if (!TryGetHandleAttributes(handle, out var attributes))
            {
                return new StorageRootProbe(true, false, kind, false, false, isProtected, IsTraversalVerified: false);
            }

            var isDirectory = (attributes & FileAttributes.Directory) != 0;
            var isReparsePoint = IsReparsePointAttributes(attributes);
            var isOfflinePlaceholder = IsOfflinePlaceholderAttributes(attributes);
            if (!isDirectory || isReparsePoint || isOfflinePlaceholder)
            {
                return new StorageRootProbe(
                    true,
                    isDirectory,
                    kind,
                    isReparsePoint,
                    isOfflinePlaceholder,
                    isProtected);
            }

            if (!FinalPathMatches(current, handle))
            {
                return new StorageRootProbe(true, true, kind, false, false, isProtected, IsTraversalVerified: false);
            }
        }

        return new StorageRootProbe(true, true, kind, false, false, isProtected);
    }

    public IEnumerable<StorageEntry> Enumerate(string normalizedDirectory, CancellationToken cancellationToken)
    {
        if (!WindowsPath.TryNormalizeLocalPath(normalizedDirectory, out var normalized))
        {
            throw new IOException("The directory path is not valid.");
        }

        using var handle = OpenDirectoryForEnumeration(normalized, cancellationToken);
        var buffer = new byte[64 * 1024];
        var restart = true;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ok = GetFileInformationByHandleExDirectory(
                handle,
                restart
                    ? FileInfoByHandleClass.FileIdBothDirectoryRestartInfo
                    : FileInfoByHandleClass.FileIdBothDirectoryInfo,
                buffer,
                (uint)buffer.Length);

            if (!ok)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorNoMoreFiles)
                {
                    break;
                }

                throw new IOException("The directory could not be enumerated.", new Win32Exception(error));
            }

            var offset = 0;
            while (offset <= buffer.Length - FileIdBothDirectoryInfoHeaderSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fileNameLength = ReadUInt32(buffer, offset + 60);
                var fileNameOffset = offset + FileIdBothDirectoryInfoHeaderSize;
                if (fileNameLength > (uint)(buffer.Length - fileNameOffset))
                {
                    break;
                }

                var name = Encoding.Unicode.GetString(buffer, fileNameOffset, (int)fileNameLength);
                var nextOffset = ReadUInt32(buffer, offset);
                if (name.Length > 0 && name is not ("." or ".."))
                {
                    var attributes = (FileAttributes)ReadUInt32(buffer, offset + 56);
                    var isDirectory = (attributes & FileAttributes.Directory) != 0;
                    var lastWriteFileTime = ReadInt64(buffer, offset + 24);
                    var endOfFile = ReadInt64(buffer, offset + 40);
                    DateTimeOffset? lastWrite = null;
                    if (!isDirectory && lastWriteFileTime >= 0)
                    {
                        lastWrite = new DateTimeOffset(DateTime.FromFileTimeUtc(lastWriteFileTime), TimeSpan.Zero);
                    }

                    yield return new StorageEntry(
                        WindowsPath.Combine(normalized, name),
                        name,
                        isDirectory ? StorageEntryKind.Directory : StorageEntryKind.File,
                        IsReparsePointAttributes(attributes),
                        IsOfflinePlaceholderAttributes(attributes),
                        isDirectory ? null : endOfFile,
                        lastWrite);
                }

                if (nextOffset == 0)
                {
                    break;
                }

                if (nextOffset < FileIdBothDirectoryInfoHeaderSize ||
                    nextOffset > (uint)(buffer.Length - offset))
                {
                    break;
                }

                offset += (int)nextOffset;
            }

            restart = false;
        }
    }

    public StorageFileMetadata ReadFileMetadata(StorageEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!WindowsPath.TryNormalizeLocalPath(entry.FullPath, out var normalized))
        {
            throw new IOException("The file path is not valid.");
        }

        var handle = TryOpenPathHandle(normalized, FileReadAttributes, FileShareReadWriteDelete, out var openError);
        if (handle is null)
        {
            throw CreateFileError(openError);
        }

        using (handle)
        {
            if (!GetFileInformationByHandle(handle, out var basicInfo))
            {
                throw CreateFileError(Marshal.GetLastWin32Error());
            }

            var attributes = (FileAttributes)basicInfo.FileAttributes;
            if ((attributes & FileAttributes.Directory) != 0 ||
                IsReparsePointAttributes(attributes) ||
                IsOfflinePlaceholderAttributes(attributes) ||
                !FinalPathMatches(normalized, handle))
            {
                throw new StorageFileChangedException();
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

            var logicalBytes = standardInfo.EndOfFile;
            var allocatedBytes = standardInfo.AllocationSize >= 0 ? standardInfo.AllocationSize : (long?)null;
            var lastModifiedUtc = ReadLastWriteTime(basicInfo);

            if (entry.SizeHint is { } sizeHint && sizeHint != logicalBytes)
            {
                throw new StorageFileChangedException();
            }

            if (entry.LastWriteTimeHintUtc is { } timeHint && timeHint != lastModifiedUtc)
            {
                throw new StorageFileChangedException();
            }

            var identity = ReadIdentity(handle, basicInfo);
            return new StorageFileMetadata(logicalBytes, allocatedBytes, lastModifiedUtc, identity);
        }
    }

    public IStorageContentStream OpenContent(
        ScannedFile expectedFile,
        string rootPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (expectedFile.Identity is null)
        {
            throw new StorageFileContentRejectedException(
                StorageSkipReason.IdentityUnknown,
                "The file has no identity, so a copy cannot be distinguished from a hard link.");
        }

        if (!WindowsPath.TryNormalizeLocalPath(expectedFile.FullPath, out var normalized) ||
            !WindowsPath.TryNormalizeLocalPath(rootPath, out var normalizedRoot) ||
            !WindowsPath.IsUnderOrEqual(normalized, normalizedRoot) ||
            WindowsPath.IsSamePath(normalized, normalizedRoot))
        {
            throw new StorageFileContentRejectedException(
                StorageSkipReason.InvalidEntry,
                "The file path is outside the selected scope.");
        }

        if (WindowsStoragePaths.IsProtectedLocation(normalized))
        {
            throw new StorageFileContentRejectedException(
                StorageSkipReason.ProtectedLocation,
                "The file is in a protected system location.");
        }

        if (GetLocationKind(normalized) != StorageLocationKind.FixedDrive ||
            GetLocationKind(normalizedRoot) != StorageLocationKind.FixedDrive)
        {
            throw new StorageFileContentRejectedException(
                StorageSkipReason.InvalidEntry,
                "The file is not on a local fixed drive.");
        }

        ValidateAncestorsForContent(normalized, cancellationToken);

        var handle = TryOpenContentHandle(normalized, out var openError);
        if (handle is null)
        {
            throw CreateFileError(openError);
        }

        var ownershipTransferred = false;
        try
        {
            if (!GetFileInformationByHandle(handle, out var basicInfo))
            {
                throw CreateFileError(Marshal.GetLastWin32Error());
            }

            var attributes = (FileAttributes)basicInfo.FileAttributes;
            if (IsReparsePointAttributes(attributes))
            {
                throw new StorageFileContentRejectedException(
                    StorageSkipReason.ReparsePoint,
                    "The file was replaced by a reparse point.");
            }

            if (IsOfflinePlaceholderAttributes(attributes))
            {
                throw new StorageFileContentRejectedException(
                    StorageSkipReason.OfflinePlaceholder,
                    "The file is an offline or cloud-only placeholder.");
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                throw new StorageFileContentRejectedException(
                    StorageSkipReason.ChangedDuringScan,
                    "The file was replaced by a directory.");
            }

            if (!FinalPathMatches(normalized, handle))
            {
                throw new StorageFileContentRejectedException(
                    StorageSkipReason.ChangedDuringScan,
                    "The opened file path could not be verified safely.");
            }

            if (!GetFileInformationByHandleExStandard(
                    handle,
                    FileInfoByHandleClass.FileStandardInfo,
                    out var standardInfo,
                    (uint)Marshal.SizeOf<FileStandardInfo>()))
            {
                ThrowForLastError();
            }

            var lastModifiedUtc = ReadLastWriteTime(basicInfo);
            var identity = ReadIdentity(handle, basicInfo);
            if (identity != expectedFile.Identity.Value ||
                standardInfo.EndOfFile != expectedFile.LogicalBytes ||
                lastModifiedUtc != expectedFile.LastModifiedUtc)
            {
                throw new StorageFileChangedException();
            }

            cancellationToken.ThrowIfCancellationRequested();
            var stream = new FileStream(handle, FileAccess.Read, 4096, isAsync: false);
            ownershipTransferred = true;
            return new WindowsContentStream(
                stream,
                normalized,
                identity,
                expectedFile.LogicalBytes,
                lastModifiedUtc);
        }
        finally
        {
            if (!ownershipTransferred)
            {
                handle.Dispose();
            }
        }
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

    internal static SafeFileHandle? TryOpenValidatedRegularFile(
        string normalizedPath,
        out int openError,
        out bool validationFailed)
    {
        openError = 0;
        validationFailed = false;
        var handle = TryOpenPathHandle(normalizedPath, FileReadAttributes, FileShareReadWrite, out openError);
        if (handle is null)
        {
            return null;
        }

        try
        {
            if (!TryGetHandleAttributes(handle, out var attributes) ||
                (attributes & FileAttributes.Directory) != 0 ||
                IsReparsePointAttributes(attributes) ||
                IsOfflinePlaceholderAttributes(attributes) ||
                !FinalPathMatches(normalizedPath, handle))
            {
                validationFailed = true;
                handle.Dispose();
                return null;
            }

            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static StorageLocationKind GetLocationKind(string normalized)
    {
        try
        {
            var drive = new DriveInfo(WindowsPath.GetDriveRoot(normalized));
            return drive.DriveType switch
            {
                DriveType.Fixed => StorageLocationKind.FixedDrive,
                DriveType.Network => StorageLocationKind.Network,
                DriveType.Removable => StorageLocationKind.Removable,
                _ => StorageLocationKind.Other,
            };
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return StorageLocationKind.Missing;
        }
    }

    private static void ValidateAncestorsForContent(string normalizedFile, CancellationToken cancellationToken)
    {
        var segments = normalizedFile[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = WindowsPath.GetDriveRoot(normalizedFile);
        for (var index = -1; index < segments.Length - 1; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index >= 0)
            {
                current = WindowsPath.Combine(current, segments[index]);
            }

            using var handle = TryOpenPathHandle(current, FileReadAttributes, FileShareReadWriteDelete, out var error);
            if (handle is null)
            {
                if (error == ErrorAccessDenied)
                {
                    throw new UnauthorizedAccessException();
                }

                if (error is ErrorFileNotFound or ErrorPathNotFound)
                {
                    throw new FileNotFoundException("The folder in the file path disappeared.");
                }

                throw new IOException("The file path could not be opened safely.", new Win32Exception(error));
            }

            if (!TryGetHandleAttributes(handle, out var attributes))
            {
                throw new StorageFileContentRejectedException(
                    StorageSkipReason.ChangedDuringScan,
                    "The folder in the file path could not be verified.");
            }

            if (IsReparsePointAttributes(attributes))
            {
                throw new StorageFileContentRejectedException(
                    StorageSkipReason.ReparsePoint,
                    "A folder in the file path is a junction, symbolic link or other reparse point.");
            }

            if (IsOfflinePlaceholderAttributes(attributes))
            {
                throw new StorageFileContentRejectedException(
                    StorageSkipReason.OfflinePlaceholder,
                    "A folder in the file path is an offline placeholder.");
            }

            if ((attributes & FileAttributes.Directory) == 0 || !FinalPathMatches(current, handle))
            {
                throw new StorageFileContentRejectedException(
                    StorageSkipReason.ChangedDuringScan,
                    "The folder in the file path changed or could not be verified.");
            }
        }
    }

    private static SafeFileHandle? TryOpenContentHandle(string normalizedPath, out int error)
    {
        error = 0;
        var handle = CreateFileW(
            WindowsPath.ToExtendedPath(normalizedPath),
            FileReadData | FileReadAttributes | Synchronize,
            FileShareRead,
            IntPtr.Zero,
            OpenExisting,
            FileFlagSequentialScan | FileFlagOpenReparsePoint | FileFlagOpenNoRecall,
            IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        error = Marshal.GetLastWin32Error();
        handle.Dispose();
        return null;
    }

    private static FileIdentity ReadIdentity(SafeFileHandle handle, ByHandleFileInformation basicInfo)
    {
        if (GetFileInformationByHandleExIdInfo(
                handle,
                FileInfoByHandleClass.FileIdInfo,
                out var idInfo,
                (uint)Marshal.SizeOf<FileIdInfo>()))
        {
            return new FileIdentity(idInfo.VolumeSerialNumber, idInfo.FileIdHigh, idInfo.FileIdLow);
        }

        var fileIndex = ((ulong)basicInfo.FileIndexHigh << 32) | basicInfo.FileIndexLow;
        return new FileIdentity(basicInfo.VolumeSerialNumber, 0, fileIndex);
    }

    private static DateTimeOffset ReadLastWriteTime(ByHandleFileInformation basicInfo)
    {
        var fileTime = ((long)basicInfo.LastWriteTime.HighDateTime << 32) | basicInfo.LastWriteTime.LowDateTime;
        if (fileTime < 0)
        {
            throw new IOException("The file timestamp is not valid.");
        }

        return new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime), TimeSpan.Zero);
    }

    private static SafeFileHandle OpenDirectoryForEnumeration(string normalized, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var handle = TryOpenPathHandle(
            normalized,
            FileListDirectory | FileReadAttributes,
            FileShareReadWriteDelete,
            out var error);
        if (handle is null)
        {
            throw CreateFileError(error);
        }

        try
        {
            if (!GetFileInformationByHandle(handle, out var info))
            {
                throw CreateFileError(Marshal.GetLastWin32Error());
            }

            var attributes = (FileAttributes)info.FileAttributes;
            if (IsReparsePointAttributes(attributes))
            {
                throw new StorageDirectoryRejectedException(
                    StorageSkipReason.ReparsePoint,
                    FolderScopeRejectionReason.ReparsePoint,
                    "The directory was replaced by a reparse point.");
            }

            if (IsOfflinePlaceholderAttributes(attributes))
            {
                throw new StorageDirectoryRejectedException(
                    StorageSkipReason.OfflinePlaceholder,
                    FolderScopeRejectionReason.OfflinePlaceholder,
                    "The directory is an offline placeholder.");
            }

            if ((attributes & FileAttributes.Directory) == 0)
            {
                throw new StorageDirectoryRejectedException(
                    StorageSkipReason.ChangedDuringScan,
                    FolderScopeRejectionReason.NotDirectory,
                    "The directory was replaced by a non-directory entry.");
            }

            if (!FinalPathMatches(normalized, handle))
            {
                throw new StorageDirectoryRejectedException(
                    StorageSkipReason.ReparsePoint,
                    FolderScopeRejectionReason.TraversalNotVerified,
                    "The directory path could not be verified safely.");
            }

            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static SafeFileHandle? TryOpenPathHandle(
        string normalizedPath,
        uint desiredAccess,
        uint shareMode,
        out int error)
    {
        error = 0;
        var handle = CreateFileW(
            WindowsPath.ToExtendedPath(normalizedPath),
            desiredAccess,
            shareMode,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint | FileFlagOpenNoRecall,
            IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        error = Marshal.GetLastWin32Error();
        handle.Dispose();
        return null;
    }

    private static bool TryGetHandleAttributes(SafeFileHandle handle, out FileAttributes attributes)
    {
        attributes = default;
        try
        {
            if (!GetFileInformationByHandle(handle, out var info))
            {
                return false;
            }

            attributes = (FileAttributes)info.FileAttributes;
            return true;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }

    private static bool FinalPathMatches(string expectedNormalizedPath, SafeFileHandle handle)
    {
        if (!TryGetFinalPathName(handle, out var finalPath))
        {
            return false;
        }

        if (WindowsPath.IsSamePath(finalPath, expectedNormalizedPath))
        {
            return true;
        }

        if (TryGetLongPathName(expectedNormalizedPath, out var longExpected) &&
            WindowsPath.IsSamePath(finalPath, longExpected))
        {
            return true;
        }

        return TryGetLongPathName(finalPath, out var longFinal) &&
            WindowsPath.IsSamePath(expectedNormalizedPath, longFinal);
    }

    private static bool TryGetFinalPathName(SafeFileHandle handle, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        try
        {
            var capacity = 512u;
            var builder = new StringBuilder((int)capacity);
            while (true)
            {
                var length = GetFinalPathNameByHandleW(handle, builder, capacity, 0);
                if (length == 0)
                {
                    return false;
                }

                if (length < capacity)
                {
                    var path = builder.ToString();
                    if (path.Length == 0)
                    {
                        return false;
                    }

                    normalizedPath = WindowsPath.StripExtendedPrefix(path);
                    return true;
                }

                capacity = length + 1;
                builder = new StringBuilder((int)capacity);
            }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }

    private static bool TryGetLongPathName(string path, out string longPath)
    {
        if (path.Length >= 240)
        {
            var cut = path.LastIndexOf('\\', Math.Min(path.Length - 1, 240));
            if (cut > 2)
            {
                var prefix = path[..cut];
                var tail = path[cut..];
                if (TryGetLongPathName(prefix, out var longPrefix))
                {
                    longPath = longPrefix + tail;
                    return true;
                }
            }
        }

        longPath = path;
        foreach (var candidate in new[] { path, WindowsPath.ToExtendedPath(path) })
        {
            try
            {
                var capacity = 512u;
                var builder = new StringBuilder((int)capacity);
                while (true)
                {
                    var length = GetLongPathNameW(candidate, builder, capacity);
                    if (length == 0)
                    {
                        break;
                    }

                    if (length < capacity)
                    {
                        var value = WindowsPath.StripExtendedPrefix(builder.ToString());
                        if (value.Length > 0)
                        {
                            longPath = value;
                            return true;
                        }

                        break;
                    }

                    capacity = length + 1;
                    builder = new StringBuilder((int)capacity);
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
                return false;
            }
        }

        return false;
    }

    private static uint ReadUInt32(byte[] buffer, int offset) =>
        BitConverter.ToUInt32(buffer, offset);

    private static long ReadInt64(byte[] buffer, int offset) =>
        BitConverter.ToInt64(buffer, offset);

    private static Exception CreateFileError(int error)
    {
        return error switch
        {
            ErrorFileNotFound or ErrorPathNotFound => new FileNotFoundException("The file disappeared during scanning."),
            ErrorAccessDenied => new UnauthorizedAccessException(),
            _ => new IOException("The file metadata could not be read.", new Win32Exception(error)),
        };
    }

    private static void ThrowForLastError()
    {
        throw CreateFileError(Marshal.GetLastWin32Error());
    }

    private sealed class WindowsContentStream : IStorageContentStream
    {
        private readonly FileStream _stream;
        private readonly string _path;
        private readonly FileIdentity _identity;
        private readonly long _length;
        private readonly DateTimeOffset _lastWriteUtc;

        public WindowsContentStream(
            FileStream stream,
            string path,
            FileIdentity identity,
            long length,
            DateTimeOffset lastWriteUtc)
        {
            _stream = stream;
            _path = path;
            _identity = identity;
            _length = length;
            _lastWriteUtc = lastWriteUtc;
        }

        public Stream Content => _stream;

        public void VerifyUnchanged()
        {
            var handle = _stream.SafeFileHandle;
            if (!GetFileInformationByHandle(handle, out var basicInfo))
            {
                ThrowForLastError();
            }

            var attributes = (FileAttributes)basicInfo.FileAttributes;
            if ((attributes & FileAttributes.Directory) != 0 ||
                IsReparsePointAttributes(attributes) ||
                IsOfflinePlaceholderAttributes(attributes) ||
                !FinalPathMatches(_path, handle))
            {
                throw new StorageFileChangedException();
            }

            if (!GetFileInformationByHandleExStandard(
                    handle,
                    FileInfoByHandleClass.FileStandardInfo,
                    out var standardInfo,
                    (uint)Marshal.SizeOf<FileStandardInfo>()))
            {
                ThrowForLastError();
            }

            if (standardInfo.EndOfFile != _length ||
                ReadLastWriteTime(basicInfo) != _lastWriteUtc ||
                ReadIdentity(handle, basicInfo) != _identity)
            {
                throw new StorageFileChangedException();
            }
        }

        public void Dispose()
        {
            _stream.Dispose();
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(
        SafeFileHandle hFile,
        StringBuilder lpszFilePath,
        uint cchFilePath,
        uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetLongPathNameW(
        string lpszShortPath,
        StringBuilder lpszLongPath,
        uint cchBuffer);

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

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleExDirectory(
        SafeFileHandle hFile,
        FileInfoByHandleClass fileInformationClass,
        [Out] byte[] lpFileInformation,
        uint dwBufferSize);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(
        SafeFileHandle hFile,
        out ByHandleFileInformation fileInformation);

    private enum FileInfoByHandleClass
    {
        FileStandardInfo = 1,
        FileIdBothDirectoryInfo = 10,
        FileIdBothDirectoryRestartInfo = 11,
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
