namespace LaptopCare.Application.Models;

public sealed class StorageScanInProgressException : Exception
{
    public StorageScanInProgressException()
        : base("A folder scan is already running.")
    {
    }
}

public sealed class DuplicateDiscoveryInProgressException : Exception
{
    public DuplicateDiscoveryInProgressException()
        : base("A duplicate search is already running.")
    {
    }
}

public sealed class DuplicateProposalRevalidationInProgressException : Exception
{
    public DuplicateProposalRevalidationInProgressException()
        : base("A folder scan, duplicate search or proposal check is already running.")
    {
    }
}
