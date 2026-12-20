using LaptopCare.MeasurementTool;
using LaptopCare.Windows;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("SCAN_MEASUREMENT_ERROR: UnsupportedOperatingSystem");
    return 2;
}

return ScanMeasurementProgram.Run(
    args,
    static () => new WindowsStorageFileSystem(),
    new PhysicalScanFixtureFactory());
