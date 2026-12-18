namespace LaptopCare.Application.Services;

/// <summary>
/// Reads content in fixed-size comparison chunks. Each chunk fills up to the
/// requested size or end of stream, so legal partial reads from two equal
/// streams produce the same chunk boundaries.
/// </summary>
internal static class BoundedContentReader
{
    public static async Task<int> ReadChunkAsync(
        Stream stream,
        byte[] buffer,
        int count,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await stream
                .ReadAsync(buffer.AsMemory(total, count - total), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
