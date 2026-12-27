using System.ComponentModel;
using System.Diagnostics;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Diagnostics;

namespace LaptopCare.Windows;

/// <summary>
/// Lists the largest processes by working set without elevation. Inaccessible or
/// exited processes are skipped. Working set values are not additive.
/// </summary>
public sealed class WindowsProcessUsageProvider : IProcessUsageProvider
{
    public const int MaximumCountLimit = 50;

    public Task<IReadOnlyList<ProcessUsage>> GetTopProcessesAsync(int maximumCount, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var limit = Math.Clamp(maximumCount, 1, MaximumCountLimit);

        try
        {
            var results = new List<ProcessUsage>();
            var processes = Process.GetProcesses();
            try
            {
                foreach (var process in processes)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        var name = process.ProcessName;
                        var id = process.Id;
                        var workingSet = process.WorkingSet64;
                        results.Add(new ProcessUsage(name, id, workingSet > 0 ? workingSet : null));
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                    {
                        // The process exited or cannot be read without elevation.
                    }
                }
            }
            finally
            {
                // Enumeration returns the entire array, including processes we never reached.
                foreach (var process in processes)
                {
                    process.Dispose();
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var top = results
                .OrderByDescending(item => item.WorkingSetBytes ?? 0)
                .ThenBy(item => item.ProcessName, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .ToArray();

            return Task.FromResult<IReadOnlyList<ProcessUsage>>(top);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            throw new ProviderException(ErrorCategory.ProviderFailed, "Error.ProviderFailed");
        }
    }
}
