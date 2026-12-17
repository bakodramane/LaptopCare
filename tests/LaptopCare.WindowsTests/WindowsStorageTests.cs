using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;
using LaptopCare.Windows;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace LaptopCare.WindowsTests;

public sealed class WindowsStorageTests
{
    [Fact]
    public async Task ScanFixture_JunctionLoopIsSkippedAndRejectedAsRoot()
    {
        using var fixture = new TempFixture();
        var sub = WindowsPath.Combine(fixture.Root, "Sub");
        var junction = WindowsPath.Combine(fixture.Root, "Loop");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(sub));
        File.WriteAllBytes(WindowsPath.ToExtendedPath(WindowsPath.Combine(sub, "inside.txt")), new byte[64]);
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(junction));
        TestNative.CreateJunction(junction, fixture.Root);

        var fileSystem = new WindowsStorageFileSystem();
        var scopeService = new FolderScopeService(fileSystem);
        var rootValidation = await scopeService.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(rootValidation.IsValid);

        var junctionValidation = await scopeService.ValidateAsync(junction, [], CancellationToken.None);
        Assert.False(junctionValidation.IsValid);
        Assert.Equal(FolderScopeRejectionReason.ReparsePoint, junctionValidation.Reason);

        var service = new StorageAnalysisService(fileSystem, new SystemClock());
        var result = await service.ScanAsync(
            new StorageScanRequest(rootValidation.NormalizedPath, rootValidation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        var file = Assert.Single(result.Files);
        Assert.Equal("inside.txt", file.Name);
        Assert.NotNull(file.Identity);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ReparsePoint]);
        Assert.Contains(result.SkippedItems, item => item.FullPath == junction && item.IsDirectory && item.Reason == StorageSkipReason.ReparsePoint);
        Assert.Equal(2, result.Totals.DirectoryCount);
    }

    [Fact]
    public async Task ScanFixture_HardLinksAreDeduplicatedByVolumeAndFileId()
    {
        using var fixture = new TempFixture();
        var original = WindowsPath.Combine(fixture.Root, "original.bin");
        var link = WindowsPath.Combine(fixture.Root, "hardlink.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(original), new byte[1234]);
        TestNative.CreateHardLink(link, original);

        var fileSystem = new WindowsStorageFileSystem();
        var scopeService = new FolderScopeService(fileSystem);
        var validation = await scopeService.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        var file = Assert.Single(result.Files);
        Assert.NotNull(file.Identity);
        Assert.Equal(1234, file.LogicalBytes);
        Assert.Equal(1234, result.Totals.LogicalBytes);
        Assert.Equal(1, result.Totals.DeduplicatedFileCount);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.DuplicateIdentity]);
    }

    [Fact]
    public async Task ScanFixture_HandlesUnicodeNamesAndLongPaths()
    {
        using var fixture = new TempFixture();
        var unicodeFolder = WindowsPath.Combine(fixture.Root, "café-日本語-😀");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(unicodeFolder));
        File.WriteAllBytes(
            WindowsPath.ToExtendedPath(WindowsPath.Combine(unicodeFolder, "résumé-数据.txt")),
            new byte[12]);

        var longFolder = fixture.Root;
        for (var index = 0; index < 5; index++)
        {
            longFolder = WindowsPath.Combine(longFolder, $"long-segment-{index}-{new string('x', 48)}");
            Directory.CreateDirectory(WindowsPath.ToExtendedPath(longFolder));
        }

        var longFile = WindowsPath.Combine(longFolder, "long-file.txt");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(longFile), new byte[20]);
        Assert.True(longFile.Length > 260);

        var fileSystem = new WindowsStorageFileSystem();
        var scopeService = new FolderScopeService(fileSystem);
        var validation = await scopeService.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Equal(2, result.Files.Count);
        Assert.Contains(result.Files, file => file.Name == "résumé-数据.txt" && file.LogicalBytes == 12);
        var longEntry = Assert.Single(result.Files, file => file.Name == "long-file.txt");
        Assert.True(longEntry.FullPath.Length > 260);
        Assert.NotEmpty(longEntry.RelativePath);
        Assert.Equal(32, result.Totals.LogicalBytes);
    }

    [Fact]
    public async Task ScanFixture_ReportsSparseLogicalAndAllocatedSizesSeparately()
    {
        using var fixture = new TempFixture();
        var sparsePath = WindowsPath.Combine(fixture.Root, "sparse.bin");
        using (var stream = new FileStream(
                   WindowsPath.ToExtendedPath(sparsePath),
                   FileMode.CreateNew,
                   FileAccess.Write,
                   FileShare.None))
        {
            TestNative.SetSparse(stream.SafeFileHandle);
            stream.SetLength(1024 * 1024);
            stream.WriteByte(7);
            stream.Flush(flushToDisk: true);
        }

        var fileSystem = new WindowsStorageFileSystem();
        var scopeService = new FolderScopeService(fileSystem);
        var validation = await scopeService.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        var file = Assert.Single(result.Files);
        Assert.Equal(1024 * 1024, file.LogicalBytes);
        Assert.NotNull(file.AllocatedBytes);
        Assert.True(file.AllocatedBytes!.Value < file.LogicalBytes);
        Assert.Equal(file.LogicalBytes, result.Totals.LogicalBytes);
        Assert.Equal(file.AllocatedBytes, result.Totals.AllocatedBytes);
    }

    [Fact]
    public void ReadFileMetadata_DetectsAFileChangedAfterEnumeration()
    {
        using var fixture = new TempFixture();
        var path = WindowsPath.Combine(fixture.Root, "changing.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(path), new byte[10]);
        var fileSystem = new WindowsStorageFileSystem();
        var entry = new StorageEntry(
            path,
            "changing.bin",
            StorageEntryKind.File,
            IsReparsePoint: false,
            IsOfflinePlaceholder: false,
            SizeHint: 5,
            LastWriteTimeHintUtc: null);

        Assert.Throws<StorageFileChangedException>(
            () => fileSystem.ReadFileMetadata(entry, CancellationToken.None));
    }

    [Fact]
    public void PlaceholderAttributes_AreClassifiedWithoutOpeningUserCloudFiles()
    {
        Assert.True(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes(FileAttributes.Offline));
        Assert.True(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes((FileAttributes)0x00040000));
        Assert.True(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes((FileAttributes)0x00400000));
        Assert.False(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes(FileAttributes.Normal));
        Assert.False(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes(FileAttributes.ReparsePoint));
        Assert.True(WindowsStorageFileSystem.IsReparsePointAttributes(FileAttributes.ReparsePoint));
        Assert.False(WindowsStorageFileSystem.IsReparsePointAttributes(FileAttributes.Normal));

        using var fixture = new TempFixture();
        var path = WindowsPath.Combine(fixture.Root, "plain.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(path), [1, 2, 3]);
        var fileSystem = new WindowsStorageFileSystem();
        var entry = Assert.Single(fileSystem.Enumerate(fixture.Root, CancellationToken.None));
        Assert.False(entry.IsOfflinePlaceholder);
        Assert.False(entry.IsReparsePoint);

        var metadata = fileSystem.ReadFileMetadata(entry, CancellationToken.None);
        Assert.Equal(3, metadata.LogicalBytes);
        Assert.NotNull(metadata.Identity);
    }

    [Fact]
    public async Task Scope_RejectsProtectedSystemDirectory()
    {
        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.True(WindowsPath.TryNormalizeLocalPath(windowsDirectory, out var normalized));
        var service = new FolderScopeService(new WindowsStorageFileSystem());

        var validation = await service.ValidateAsync(normalized, [], CancellationToken.None);

        Assert.False(validation.IsValid);
        Assert.Equal(FolderScopeRejectionReason.ProtectedLocation, validation.Reason);
    }

    [Fact]
    public async Task FolderPresenter_RejectsUntrustedAndMissingPathsWithoutOpeningExplorer()
    {
        var presenter = new WindowsFolderPresenter();

        var network = await presenter.ShowInExplorerAsync("\\\\server\\share\\file.txt", CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, network.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, network.ErrorCategory);

        var relative = await presenter.ShowInExplorerAsync("relative\\file.txt", CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, relative.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, relative.ErrorCategory);

        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var protectedPath = Path.Combine(windowsDirectory, "win.ini");
        var protectedResult = await presenter.ShowInExplorerAsync(protectedPath, CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, protectedResult.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, protectedResult.ErrorCategory);

        using var fixture = new TempFixture();
        var directoryPath = WindowsPath.Combine(fixture.Root, "Folder");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(directoryPath));
        var directoryResult = await presenter.ShowInExplorerAsync(directoryPath, CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, directoryResult.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, directoryResult.ErrorCategory);

        var missingPath = WindowsPath.Combine(fixture.Root, "missing.txt");
        var missing = await presenter.ShowInExplorerAsync(missingPath, CancellationToken.None);
        Assert.Equal(LaunchStatus.Unavailable, missing.Status);
        Assert.Equal(ErrorCategory.NotFound, missing.ErrorCategory);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = await presenter.ShowInExplorerAsync(missingPath, cts.Token);
        Assert.Equal(LaunchStatus.Failed, cancelled.Status);
        Assert.Equal(ErrorCategory.Cancelled, cancelled.ErrorCategory);
    }

    private sealed class TempFixture : IDisposable
    {
        public TempFixture()
        {
            var rawRoot = Path.Combine(Path.GetTempPath(), "LaptopCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rawRoot);
            if (!WindowsPath.TryNormalizeLocalPath(rawRoot, out var normalized))
            {
                throw new InvalidOperationException("The test temp path is not a local drive path.");
            }

            Root = normalized;
        }

        public string Root { get; }

        public void Dispose()
        {
            var extended = WindowsPath.ToExtendedPath(Root);
            if (!Directory.Exists(extended))
            {
                return;
            }

            DeleteContents(Root);
            Directory.Delete(extended, recursive: false);
        }

        private static void DeleteContents(string normalizedDirectory)
        {
            var extendedDirectory = WindowsPath.ToExtendedPath(normalizedDirectory);
            foreach (var rawEntry in Directory.EnumerateFileSystemEntries(extendedDirectory))
            {
                var entry = WindowsPath.StripExtendedPrefix(rawEntry);
                var attributes = File.GetAttributes(rawEntry);
                var isDirectory = (attributes & FileAttributes.Directory) != 0;
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    if (isDirectory)
                    {
                        TestNative.RemoveDirectory(entry);
                    }
                    else
                    {
                        File.Delete(rawEntry);
                    }

                    continue;
                }

                if (isDirectory)
                {
                    DeleteContents(entry);
                    Directory.Delete(WindowsPath.ToExtendedPath(entry), recursive: false);
                }
                else
                {
                    File.SetAttributes(rawEntry, FileAttributes.Normal);
                    File.Delete(rawEntry);
                }
            }
        }
    }

    private static class TestNative
    {
        private const uint GenericWrite = 0x40000000;
        private const uint FileShareReadWriteDelete = 0x7;
        private const uint OpenExisting = 3;
        private const uint FileFlagBackupSemantics = 0x02000000;
        private const uint FileFlagOpenReparsePoint = 0x00200000;
        private const uint FsctlSetReparsePoint = 0x000900A4;
        private const uint FsctlSetSparse = 0x000900C4;
        private const uint IoReparseTagMountPoint = 0xA0000003;

        public static void CreateJunction(string junctionPath, string targetPath)
        {
            var junction = WindowsPath.TryNormalizeLocalPath(junctionPath, out var normalizedJunction)
                ? normalizedJunction
                : junctionPath;
            var target = WindowsPath.TryNormalizeLocalPath(targetPath, out var normalizedTarget)
                ? normalizedTarget
                : targetPath;

            using var handle = CreateFileW(
                WindowsPath.ToExtendedPath(junction),
                GenericWrite,
                FileShareReadWriteDelete,
                IntPtr.Zero,
                OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
            var print = Encoding.Unicode.GetBytes(target);
            var reparseDataLength = 8 + substitute.Length + 2 + print.Length + 2;
            var totalLength = 8 + reparseDataLength;
            var buffer = Marshal.AllocHGlobal(totalLength);
            try
            {
                Marshal.Copy(new byte[totalLength], 0, buffer, totalLength);
                Marshal.WriteInt32(buffer, 0, unchecked((int)IoReparseTagMountPoint));
                Marshal.WriteInt16(buffer, 4, (short)reparseDataLength);
                Marshal.WriteInt16(buffer, 6, 0);
                Marshal.WriteInt16(buffer, 8, 0);
                Marshal.WriteInt16(buffer, 10, (short)substitute.Length);
                Marshal.WriteInt16(buffer, 12, (short)(substitute.Length + 2));
                Marshal.WriteInt16(buffer, 14, (short)print.Length);
                Marshal.Copy(substitute, 0, IntPtr.Add(buffer, 16), substitute.Length);
                Marshal.Copy(print, 0, IntPtr.Add(buffer, 16 + substitute.Length + 2), print.Length);

                if (!DeviceIoControl(
                        handle,
                        FsctlSetReparsePoint,
                        buffer,
                        (uint)totalLength,
                        IntPtr.Zero,
                        0,
                        out _,
                        IntPtr.Zero))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public static void CreateHardLink(string linkPath, string existingPath)
        {
            if (!CreateHardLinkW(linkPath, existingPath, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        public static void RemoveDirectory(string normalizedPath)
        {
            if (!RemoveDirectoryW(WindowsPath.ToExtendedPath(normalizedPath)))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        public static void SetSparse(SafeFileHandle handle)
        {
            if (!DeviceIoControl(
                    handle,
                    FsctlSetSparse,
                    IntPtr.Zero,
                    0,
                    IntPtr.Zero,
                    0,
                    out _,
                    IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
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
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveDirectoryW(string lpPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(
            SafeFileHandle hDevice,
            uint dwIoControlCode,
            IntPtr lpInBuffer,
            uint nInBufferSize,
            IntPtr lpOutBuffer,
            uint nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLinkW(
            string lpFileName,
            string lpExistingFileName,
            IntPtr lpSecurityAttributes);
    }
}
