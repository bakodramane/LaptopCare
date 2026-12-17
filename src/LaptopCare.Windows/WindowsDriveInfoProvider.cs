using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;

namespace LaptopCare.Windows;

/// <summary>
/// Read-only fixed drive measurements. Each drive is read independently: one
/// inaccessible drive leaves the others visible with unknown values.
/// </summary>
public sealed class WindowsDriveInfoProvider : IDriveInfoProvider
{
    public Task<IReadOnlyList<DriveMeasurement>> GetDrivesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var drives = new List<DriveMeasurement>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (drive.DriveType != DriveType.Fixed)
                {
                    continue;
                }

                drives.Add(ReadDrive(drive));
            }

            return Task.FromResult<IReadOnlyList<DriveMeasurement>>(drives);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProviderException(ErrorCategory.Unavailable, "Error.ProviderUnavailable");
        }
    }

    private static DriveMeasurement ReadDrive(DriveInfo drive)
    {
        var name = drive.Name;
        string? label = null;
        string? fileSystem = null;
        long? total = null;
        long? free = null;

        try
        {
            if (drive.IsReady)
            {
                try
                {
                    label = drive.VolumeLabel;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }

                try
                {
                    fileSystem = drive.DriveFormat;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }

                try
                {
                    var size = drive.TotalSize;
                    var available = drive.AvailableFreeSpace;
                    if (size > 0 && available >= 0)
                    {
                        total = size;
                        free = Math.Min(available, size);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The drive remains listed with unknown capacity.
        }

        return new DriveMeasurement(name, label, fileSystem, total, free);
    }
}
