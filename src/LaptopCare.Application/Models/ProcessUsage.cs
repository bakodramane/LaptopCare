namespace LaptopCare.Application.Abstractions;

/// <summary>
/// One process measurement. Working set values are not additive across processes.
/// </summary>
public sealed record ProcessUsage(string ProcessName, int ProcessId, long? WorkingSetBytes);
