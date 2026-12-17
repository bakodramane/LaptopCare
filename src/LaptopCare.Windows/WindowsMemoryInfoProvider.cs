using System.Runtime.InteropServices;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;

namespace LaptopCare.Windows;

/// <summary>
/// Read-only physical memory measurement using GlobalMemoryStatusEx.
/// </summary>
public sealed class WindowsMemoryInfoProvider : IMemoryInfoProvider
{
    public Task<MemoryMeasurement> GetMemoryAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            throw new ProviderException(ErrorCategory.ProviderFailed, "Error.ProviderFailed");
        }

        var total = status.TotalPhys;
        var available = Math.Min(status.AvailPhys, total);
        var measurement = total > 0
            ? new MemoryMeasurement((long)total, (long)available)
            : new MemoryMeasurement(null, null);

        return Task.FromResult(measurement);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
