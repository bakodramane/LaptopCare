using System.Runtime.InteropServices;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;

namespace LaptopCare.Windows;

/// <summary>
/// Shows one validated local file in File Explorer through the Shell API. The
/// discovered path is never passed to a shell command line or command interpreter.
/// Validation uses the same handle-based path and attribute checks as folder scans.
/// </summary>
public sealed class WindowsFolderPresenter : IFolderPresenter
{
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;

    public Task<LaunchResult> ShowInExplorerAsync(string path, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(LaunchResult.Failed(ErrorCategory.Cancelled));
        }

        if (!WindowsPath.TryNormalizeLocalPath(path, out var normalized) || WindowsPath.IsDriveRoot(normalized))
        {
            return Task.FromResult(LaunchResult.Blocked(ErrorCategory.InvalidRequest));
        }

        if (WindowsStoragePaths.IsProtectedLocation(normalized) || !WindowsStoragePaths.IsFixedDrivePath(normalized))
        {
            return Task.FromResult(LaunchResult.Blocked(ErrorCategory.InvalidRequest));
        }

        using var handle = WindowsStorageFileSystem.TryOpenValidatedRegularFile(
            normalized,
            out var openError,
            out var validationFailed);
        if (handle is null)
        {
            if (validationFailed)
            {
                return Task.FromResult(LaunchResult.Blocked(ErrorCategory.InvalidRequest));
            }

            return Task.FromResult(openError switch
            {
                ErrorFileNotFound or ErrorPathNotFound => LaunchResult.Unavailable(ErrorCategory.NotFound),
                ErrorAccessDenied => LaunchResult.Blocked(ErrorCategory.AccessDenied),
                _ => LaunchResult.Failed(ErrorCategory.LaunchFailed),
            });
        }

        try
        {
            var pidl = ILCreateFromPathW(normalized);
            if (pidl == IntPtr.Zero)
            {
                return Task.FromResult(LaunchResult.Failed(ErrorCategory.LaunchFailed));
            }

            try
            {
                var result = SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0);
                return Task.FromResult(result >= 0
                    ? LaunchResult.Opened()
                    : LaunchResult.Failed(ErrorCategory.LaunchFailed));
            }
            finally
            {
                ILFree(pidl);
            }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or InvalidOperationException or COMException)
        {
            return Task.FromResult(LaunchResult.Failed(ErrorCategory.LaunchFailed));
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr ILCreateFromPathW(string pszPath);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern void ILFree(IntPtr pidl);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHOpenFolderAndSelectItems(
        IntPtr pidlFolder,
        uint cidl,
        IntPtr apidl,
        uint dwFlags);
}
