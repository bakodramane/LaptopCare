using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;

namespace LaptopCare.Application.Persistence;

/// <summary>
/// Bounded JSON activity log. Corrupt or unreadable files fall back to an empty log;
/// entries are kept newest-last and the oldest entries are dropped when the bound is reached.
/// </summary>
public sealed class JsonActivityStore : IActivityStore
{
    public const int DefaultMaxEntries = 200;
    public const int CurrentSchemaVersion = 1;

    private readonly string _filePath;
    private readonly int _maxEntries;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonActivityStore(string filePath, int maxEntries = DefaultMaxEntries)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A file path is required.", nameof(filePath));
        }

        if (maxEntries < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries));
        }

        _filePath = filePath;
        _maxEntries = maxEntries;
    }

    public async Task<IReadOnlyList<ActivityRecord>> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadEntriesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AppendAsync(ActivityRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await ReadEntriesAsync(cancellationToken).ConfigureAwait(false);
            var updated = entries.ToList();
            updated.Add(record);
            if (updated.Count > _maxEntries)
            {
                updated.RemoveRange(0, updated.Count - _maxEntries);
            }

            await AtomicJson.WriteAsync(
                _filePath,
                new ActivityLogFile { SchemaVersion = CurrentSchemaVersion, Entries = updated },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await AtomicJson.WriteAsync(
                _filePath,
                new ActivityLogFile { SchemaVersion = CurrentSchemaVersion, Entries = [] },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<ActivityRecord>> ReadEntriesAsync(CancellationToken cancellationToken)
    {
        var file = await AtomicJson.ReadAsync<ActivityLogFile>(_filePath, cancellationToken).ConfigureAwait(false);
        if (file is null || file.SchemaVersion != CurrentSchemaVersion || file.Entries is null)
        {
            return [];
        }

        return file.Entries
            .Where(IsWellFormed)
            .TakeLast(_maxEntries)
            .ToArray();
    }

    private static bool IsWellFormed(ActivityRecord? record) =>
        record is not null &&
        record.Id != Guid.Empty &&
        Enum.IsDefined(record.Action) &&
        Enum.IsDefined(record.Outcome) &&
        Enum.IsDefined(record.ErrorCategory);
}
