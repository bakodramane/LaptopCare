namespace LaptopCare.Application.Models;

public sealed class StorageScanInProgressException : Exception
{
    public StorageScanInProgressException()
        : base("A folder scan is already running.")
    {
    }
}
