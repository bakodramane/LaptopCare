using LaptopCare.Core.Activity;

namespace LaptopCare.Application.Models;

/// <summary>
/// Serialized activity log. Bounded and redacted by design: only these fields are written.
/// </summary>
public sealed class ActivityLogFile
{
    public int SchemaVersion { get; set; } = 1;

    public List<ActivityRecord> Entries { get; set; } = [];
}
