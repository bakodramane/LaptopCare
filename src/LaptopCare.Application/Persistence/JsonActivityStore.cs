using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Activity;

namespace LaptopCare.Application.Persistence;

/// <summary>
/// Bounded JSON activity log. Corrupt or unreadable files fall back to an empty log;
/// entries are kept newest-last, malformed records are discarded, age retention uses
/// the injected UTC clock, and the oldest entries are dropped when the record bound
/// is reached. Writes reuse the atomic JSON persistence.
/// </summary>
public sealed class JsonActivityStore : IActivityStore
{
    public const int DefaultMaxEntries = ActivityRetentionPolicy.DefaultMaxEntries;
    public const int CurrentSchemaVersion = 1;

    private readonly string _filePath;
    private readonly IClock _clock;
    private readonly int _maxEntries;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int? _retentionDays;

    public JsonActivityStore(
        string filePath,
        IClock? clock = null,
        int? retentionDays = null,
        int maxEntries = DefaultMaxEntries)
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
        _clock = clock ?? new SystemClock();
        _retentionDays = ActivityRetentionPolicy.NormalizeAgeDays(retentionDays);
        _maxEntries = maxEntries;
    }

    public async Task<IReadOnlyList<ActivityRecord>> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await ReadAllEntriesAsync(cancellationToken, forUpdate: false).ConfigureAwait(false);
            return ActivityRetentionPolicy.Apply(entries, _clock.UtcNow, _retentionDays, _maxEntries);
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
            var entries = await ReadAllEntriesAsync(cancellationToken, forUpdate: true).ConfigureAwait(false);
            var updated = entries.ToList();
            updated.Add(record);
            var retained = ActivityRetentionPolicy.Apply(
                updated,
                _clock.UtcNow,
                _retentionDays,
                _maxEntries);
            await WriteEntriesAsync(retained, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<ActivityRecord>> ApplyRetentionAsync(
        int? retentionDays,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var normalized = ActivityRetentionPolicy.NormalizeAgeDays(retentionDays);
            _retentionDays = normalized;
            var entries = await ReadAllEntriesAsync(cancellationToken, forUpdate: true).ConfigureAwait(false);
            var retained = ActivityRetentionPolicy.Apply(entries, _clock.UtcNow, normalized, _maxEntries);
            if (!SameSequence(entries, retained))
            {
                await WriteEntriesAsync(retained, cancellationToken).ConfigureAwait(false);
            }

            return retained;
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
            await WriteEntriesAsync([], cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<ActivityRecord>> ReadAllEntriesAsync(CancellationToken cancellationToken, bool forUpdate)
    {
        var read = await AtomicJson.ReadAsync<ActivityLogFile>(_filePath, CurrentSchemaVersion, cancellationToken)
            .ConfigureAwait(false);
        if (forUpdate)
        {
            read.EnsureWritable();
        }

        if (read.Value?.Entries is null)
        {
            return [];
        }

        return read.Value.Entries
            .Where(ActivityRetentionPolicy.IsWellFormed)
            .ToArray();
    }

    private Task WriteEntriesAsync(IReadOnlyList<ActivityRecord> entries, CancellationToken cancellationToken) =>
        AtomicJson.WriteAsync(
            _filePath,
            new ActivityLogFile { SchemaVersion = CurrentSchemaVersion, Entries = entries.ToList() },
            cancellationToken);

    private static bool SameSequence(IReadOnlyList<ActivityRecord> first, IReadOnlyList<ActivityRecord> second)
    {
        if (first.Count != second.Count)
        {
            return false;
        }

        for (var index = 0; index < first.Count; index++)
        {
            if (!Equals(first[index], second[index]))
            {
                return false;
            }
        }

        return true;
    }
}
