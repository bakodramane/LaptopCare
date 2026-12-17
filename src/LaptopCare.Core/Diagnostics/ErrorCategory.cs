namespace LaptopCare.Core.Diagnostics;

public enum ErrorCategory
{
    None = 0,
    Unavailable,
    AccessDenied,
    NotFound,
    LaunchFailed,
    Blocked,
    Cancelled,
    InvalidRequest,
    ProviderUnavailable,
    ProviderFailed,
    Unknown,
}
