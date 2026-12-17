namespace LaptopCare.Core.Diagnostics;

/// <summary>
/// Structured error. <paramref name="Code"/> is a resource key or short stable code,
/// never a raw exception message shown to users.
/// </summary>
public sealed record ProviderError(ErrorCategory Category, string Code)
{
    public static ProviderError Unavailable(string code = "Error.ProviderUnavailable") =>
        new(ErrorCategory.Unavailable, code);

    public static ProviderError Failed(string code = "Error.ProviderFailed") =>
        new(ErrorCategory.ProviderFailed, code);

    public static ProviderError Cancelled() =>
        new(ErrorCategory.Cancelled, "Error.Cancelled");
}
