using System.Runtime.InteropServices;

namespace LaptopCare.MeasurementTool;

public sealed record PhysicalMemoryReading(long TotalPhysicalMemoryBytes, long AvailablePhysicalMemoryBytes);

public static class RunnerEnvironment
{
    public static EnvironmentInfo Capture(
        string privilegeContext,
        bool administratorRoleInToken,
        bool tokenElevated,
        bool interactiveSession)
    {
        var memory = TryReadPhysicalMemory();
        return new EnvironmentInfo
        {
            OsVersion = RuntimeInformation.OSDescription,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeVersion = System.Environment.Version.ToString(),
            LogicalProcessorCount = System.Environment.ProcessorCount,
            TotalPhysicalMemoryBytes = memory?.TotalPhysicalMemoryBytes,
            AvailablePhysicalMemoryBytesAtStart = memory?.AvailablePhysicalMemoryBytes,
            AvailablePhysicalMemoryBytesAtEnd = null,
            PrivilegeContext = privilegeContext,
            AdministratorRoleInToken = administratorRoleInToken,
            TokenElevated = tokenElevated,
            InteractiveSession = interactiveSession
        };
    }

    public static PhysicalMemoryReading? TryReadPhysicalMemory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var status = new MemoryStatusEx
            {
                Length = (uint)Marshal.SizeOf<MemoryStatusEx>()
            };
            if (!GlobalMemoryStatusEx(ref status))
            {
                return null;
            }

            if (status.TotalPhys <= 0)
            {
                return null;
            }

            return new PhysicalMemoryReading(
                checked((long)Math.Min(status.TotalPhys, (ulong)long.MaxValue)),
                checked((long)Math.Min(status.AvailPhys, (ulong)long.MaxValue)));
        }
        catch (Exception)
        {
            return null;
        }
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
