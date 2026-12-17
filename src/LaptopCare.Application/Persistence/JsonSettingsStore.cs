using LaptopCare.Application.Abstractions;

namespace LaptopCare.Application.Persistence;

/// <summary>
/// Versioned JSON settings under the current user's local app data folder. Missing,
/// invalid or unsupported files fall back to defaults.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonSettingsStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A file path is required.", nameof(filePath));
        }

        _filePath = filePath;
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stored = await AtomicJson.ReadAsync<AppSettings>(_filePath, cancellationToken).ConfigureAwait(false);
            if (stored is null || stored.SchemaVersion != AppSettings.CurrentSchemaVersion)
            {
                return AppSettings.Default;
            }

            return stored.Normalized();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Preserve an unreadable existing file for inspection before replacing it.
            if (File.Exists(_filePath) &&
                await AtomicJson.ReadAsync<AppSettings>(_filePath, cancellationToken).ConfigureAwait(false) is null)
            {
                TryBackupCorruptFile();
            }

            await AtomicJson.WriteAsync(_filePath, settings.Normalized(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            File.Copy(_filePath, _filePath + ".corrupt", overwrite: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
