using System.ComponentModel;
using System.Diagnostics;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;

namespace LaptopCare.Windows;

/// <summary>
/// Launches only the fixed targets in <see cref="LaunchTarget"/>. Settings use
/// documented ms-settings URIs through shell activation; tools and folders use
/// fixed executable names resolved from trusted Windows directories. No command
/// interpreter is used and no caller-supplied text reaches Process.Start.
/// </summary>
public sealed class TrustedPlatformLauncher : IPlatformLauncher
{
    private const int ErrorCancelled = 1223;
    private const int ErrorAccessDenied = 5;
    private const int ErrorElevationRequired = 740;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;

    public Task<LaunchResult> LaunchAsync(LaunchTarget target, CancellationToken cancellationToken)
    {
        if (!LaunchPolicy.IsDefinedTarget(target))
        {
            return Task.FromResult(LaunchResult.Blocked(ErrorCategory.InvalidRequest));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(LaunchResult.Failed(ErrorCategory.Cancelled));
        }

        try
        {
            var settingsUri = TrustedTargets.SettingsUri(target);
            if (settingsUri is not null)
            {
                return Task.FromResult(Start(settingsUri, arguments: null));
            }

            if (target == LaunchTarget.RecycleBin)
            {
                var explorer = TrustedTargets.ResolveExplorerExecutable();
                return Task.FromResult(explorer is null
                    ? LaunchResult.Unavailable(ErrorCategory.NotFound)
                    : Start(explorer, TrustedTargets.RecycleBinShellArgument));
            }

            var executable = TrustedTargets.ResolveSystemExecutable(target);
            return Task.FromResult(executable is null
                ? LaunchResult.Unavailable(ErrorCategory.NotFound)
                : Start(executable, arguments: null));
        }
        catch (Win32Exception ex)
        {
            return Task.FromResult(FromWin32Error(ex.NativeErrorCode));
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ObjectDisposedException)
        {
            return Task.FromResult(LaunchResult.Failed(ErrorCategory.LaunchFailed));
        }
    }

    private static LaunchResult Start(string fileName, string? arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments ?? string.Empty,
            UseShellExecute = true,
        };

        using var process = Process.Start(startInfo);
        return process is null
            ? LaunchResult.Failed(ErrorCategory.LaunchFailed)
            : LaunchResult.Opened();
    }

    private static LaunchResult FromWin32Error(int nativeErrorCode) => nativeErrorCode switch
    {
        ErrorCancelled => LaunchResult.Failed(ErrorCategory.Cancelled),
        ErrorAccessDenied or ErrorElevationRequired => LaunchResult.Blocked(ErrorCategory.AccessDenied),
        ErrorFileNotFound or ErrorPathNotFound => LaunchResult.Unavailable(ErrorCategory.NotFound),
        _ => LaunchResult.Failed(ErrorCategory.LaunchFailed),
    };
}
