namespace LaptopCare.Application.Models;

/// <summary>
/// An installed-software inventory request is already running.
/// </summary>
public sealed class InstalledSoftwareInProgressException : InvalidOperationException
{
    public InstalledSoftwareInProgressException()
        : base("An installed-software inventory is already running.")
    {
    }
}
