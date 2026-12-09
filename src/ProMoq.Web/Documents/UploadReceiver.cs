using System.Buffers;

namespace ProMoq.Web.Documents;

public enum UploadCheck
{
    Accepted,
    NotPdf,
    TooLarge,
    Unreadable,
}

/// <summary>
/// Streams an untrusted upload to a temp file, checking it on the way (S2.1.2, D6): the first bytes must be
/// <c>%PDF-</c>, whatever the name or declared content type, and the size is counted as it's read (never taken from
/// the caller), so reading stops one byte past the limit. Async reads only: Blazor's browser file stream doesn't
/// support synchronous reads. Anything but <see cref="UploadCheck.Accepted"/> leaves no file behind.
/// </summary>
public static class UploadReceiver
{
    private const int BufferSize = 81_920;

    private static ReadOnlySpan<byte> PdfHeader => "%PDF-"u8;

    /// <param name="source">The upload. Read once, forwards only; may be non-seekable.</param>
    /// <param name="destinationPath">A new file to create; it must not exist yet.</param>
    /// <param name="maxBytes">The largest accepted size, in bytes.</param>
    /// <param name="cancellationToken">Cancels the copy; the partial file is deleted and the exception propagates.</param>
    public static async Task<UploadCheck> SaveAsync(
        Stream source, string destinationPath, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(destinationPath);

        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        var keep = false;
        try
        {
            await using var target = new FileStream(
                destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.Asynchronous);

            var chunk = await ReadAtLeastAsync(source, buffer, PdfHeader.Length, cancellationToken);
            if (chunk is null)
            {
                return UploadCheck.Unreadable;
            }

            if (chunk < PdfHeader.Length || !buffer.AsSpan(0, PdfHeader.Length).SequenceEqual(PdfHeader))
            {
                return UploadCheck.NotPdf;
            }

            long total = 0;
            while (chunk > 0)
            {
                total += chunk.Value;
                if (total > maxBytes)
                {
                    return UploadCheck.TooLarge; // Stop here: the rest of the stream is never read.
                }

                await target.WriteAsync(buffer.AsMemory(0, chunk.Value), cancellationToken);

                chunk = await ReadAsync(source, buffer, cancellationToken);
                if (chunk is null)
                {
                    return UploadCheck.Unreadable;
                }
            }

            keep = true;
            return UploadCheck.Accepted;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            if (!keep)
            {
                TryDelete(destinationPath);
            }
        }
    }

    /// <summary>Deletes a file if it exists; never throws (a leftover temp file is purged at the next startup).</summary>
    public static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Reads until <paramref name="minimum"/> bytes or the end; null if the source failed.</summary>
    private static async Task<int?> ReadAtLeastAsync(Stream source, byte[] buffer, int minimum, CancellationToken cancellationToken)
    {
        var filled = 0;
        while (filled < minimum)
        {
            var read = await ReadAsync(source, buffer.AsMemory(filled), cancellationToken);
            if (read is null)
            {
                return null;
            }

            if (read == 0)
            {
                break;
            }

            filled += read.Value;
        }

        return filled;
    }

    private static Task<int?> ReadAsync(Stream source, byte[] buffer, CancellationToken cancellationToken) =>
        ReadAsync(source, buffer.AsMemory(), cancellationToken);

    /// <summary>One read; null if the source failed with an I/O error (a broken upload, not a bad file).</summary>
    private static async Task<int?> ReadAsync(Stream source, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            return await source.ReadAsync(buffer, cancellationToken);
        }
        catch (IOException)
        {
            return null;
        }
    }
}
