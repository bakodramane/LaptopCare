using System.Text.Json;
using System.Text.Json.Serialization;

namespace LaptopCare.Application.Persistence;

internal enum JsonFileState { Missing, Current, Corrupt, Unsupported, Unreadable }

internal readonly record struct JsonFileRead<T>(JsonFileState State, T? Value = null) where T : class
{
    public void EnsureWritable()
    {
        if (State is JsonFileState.Unsupported or JsonFileState.Unreadable)
        {
            throw new IOException("Cannot safely update the existing file.");
        }
    }
}

internal static class AtomicJson
{
    // A normal 200-entry activity file is well below this limit.
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxJsonDepth = 64;

    private static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        MaxDepth = MaxJsonDepth,
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<JsonFileRead<T>> ReadAsync<T>(
        string filePath, int currentVersion, CancellationToken cancellationToken) where T : class
    {
        try
        {
            await using var stream = new FileStream(
                filePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);
            long length = stream.Length;
            if (length > MaxFileBytes)
            {
                return new(JsonFileState.Unreadable);
            }

            var bytes = new byte[(int)length];
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return ReadSnapshot<T>(bytes, currentVersion);
        }
        catch (FileNotFoundException)
        {
            return new(JsonFileState.Missing);
        }
        catch (DirectoryNotFoundException)
        {
            return new(JsonFileState.Missing);
        }
        catch (JsonException)
        {
            return new(JsonFileState.Corrupt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new(JsonFileState.Unreadable);
        }
    }

    private static JsonFileRead<T> ReadSnapshot<T>(ReadOnlySpan<byte> json, int currentVersion) where T : class
    {
        // Stream deserialisation accepts a UTF-8 BOM. Span-based readers expect it removed.
        if (json.StartsWith("\uFEFF"u8))
        {
            json = json[3..];
        }

        // Inspect only top-level version properties. Keep depth exhaustion distinct from malformed JSON.
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = MaxJsonDepth + 1 });
        while (reader.Read())
        {
            if (reader.CurrentDepth == MaxJsonDepth && reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject)
            {
                return new(JsonFileState.Unreadable);
            }

            if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            try
            {
                if (!string.Equals(reader.GetString(), "schemaVersion", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }
            catch (InvalidOperationException)
            {
                // Invalid UTF-8 or an unpaired escaped surrogate prevents decoding this key.
                return new(JsonFileState.Unreadable);
            }

            reader.Read();
            if (reader.TokenType != JsonTokenType.Number ||
                !reader.TryGetInt32(out int version) || version != currentVersion)
            {
                return new(JsonFileState.Unsupported);
            }
        }

        var value = JsonSerializer.Deserialize<T>(json, Options);
        return value is null ? new(JsonFileState.Corrupt) : new(JsonFileState.Current, value);
    }

    /// <summary>
    /// Writes to a temporary file in the same folder and moves it over the target,
    /// so a reader never observes a half-written file.
    /// </summary>
    public static async Task WriteAsync<T>(string filePath, T value, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, value, Options, cancellationToken).ConfigureAwait(false);
                if (stream.Length > MaxFileBytes)
                {
                    throw new IOException("The file exceeds the supported size.");
                }

                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, filePath, overwrite: true);
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
