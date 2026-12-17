namespace LaptopCare.Core.Diagnostics;

public enum ProviderState
{
    Available,
    Unavailable,
    Failed,
    Cancelled,
}

/// <summary>
/// Result of one read-only measurement provider. States are kept distinct so the UI
/// never presents unknown, unavailable, cancelled or failed data as zero.
/// </summary>
public sealed record ProviderResult<T>(ProviderState State, T? Value, ProviderError? Error)
    where T : class
{
    public bool IsAvailable => State == ProviderState.Available && Value is not null;

    public static ProviderResult<T> Available(T value) =>
        new(ProviderState.Available, value, null);

    public static ProviderResult<T> Unavailable(ProviderError error) =>
        new(ProviderState.Unavailable, null, error);

    public static ProviderResult<T> Failed(ProviderError error) =>
        new(ProviderState.Failed, null, error);

    public static ProviderResult<T> Cancelled(ProviderError? error = null) =>
        new(ProviderState.Cancelled, null, error ?? ProviderError.Cancelled());
}
